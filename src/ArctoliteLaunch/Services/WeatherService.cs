using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.Json;
using Arctolite.Core.Settings;

namespace Arctolite.Services;

/// <summary>A problem with a friendly message that can be shown as is.</summary>
public sealed class WeatherException(string message) : Exception(message);

/// <summary>
/// Weather for the Home widget, from Open-Meteo (free, no account or key). Where you are comes from one of three
/// places, your choice: your internet connection (Wi-Fi / network, roughly the city), Windows location (precise,
/// needs Location turned on for desktop apps), or a city you enter. Only coordinates or the city name are sent.
/// </summary>
public static class WeatherService
{
    public sealed record Day(DateTime Date, int Code, double High, double Low);
    public sealed record Report(string Place, double Temp, double FeelsLike, int Code, bool IsDay, double High, double Low, IReadOnlyList<Day> Days, bool Fahrenheit, DateTime Fetched);
    public sealed record Place(string Name, string Detail, double Lat, double Lon);

    static readonly HttpClient Http = new(new SocketsHttpHandler
    {
        ConnectCallback = ConnectAnyWorkingAddress,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        AutomaticDecompression = DecompressionMethods.All, // 3.18: gzip/brotli (forecast JSON shrinks ~5×)
    }) { Timeout = TimeSpan.FromSeconds(15) };

    /// <summary>
    /// Connects to the first address that answers, IPv4 first. Some networks hand out IPv6 that doesn't actually work:
    /// browsers quietly fall back, but .NET would wait on it until the request times out ("check your connection").
    /// </summary>
    static async ValueTask<Stream> ConnectAnyWorkingAddress(SocketsHttpConnectionContext ctx, CancellationToken ct)
    {
        var addresses = await Dns.GetHostAddressesAsync(ctx.DnsEndPoint.Host, ct);
        Exception? last = null;
        foreach (var a in addresses.OrderBy(a => a.AddressFamily == AddressFamily.InterNetwork ? 0 : 1))
        {
            var socket = new Socket(a.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            using var attempt = CancellationTokenSource.CreateLinkedTokenSource(ct);
            attempt.CancelAfter(TimeSpan.FromSeconds(4));
            try
            {
                await socket.ConnectAsync(new IPEndPoint(a, ctx.DnsEndPoint.Port), attempt.Token);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch (Exception ex)
            {
                socket.Dispose();
                if (ct.IsCancellationRequested) throw;
                last = ex is OperationCanceledException ? new TimeoutException("the connection took too long") : ex;
            }
        }
        throw last ?? new SocketException((int)SocketError.HostNotFound);
    }
    /// <summary>The plain .NET connection (system proxy, normal address choice).</summary>
    static readonly HttpClient Standard = new(new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        AutomaticDecompression = DecompressionMethods.All,
    }) { Timeout = TimeSpan.FromSeconds(12) };

    /// <summary>3.18: last bodies with their ETag/Last-Modified, so an unchanged answer comes back as a tiny 304.</summary>
    static readonly Arctolite.Core.Power.ConditionalCache Validators = new(capacity: 48);

    /// <summary>GET with If-None-Match / If-Modified-Since from <see cref="Validators"/>; a 304 returns the cached body.</summary>
    static async Task<string> GetConditional(HttpClient client, string url, CancellationToken ct)
    {
        using (var req = new HttpRequestMessage(HttpMethod.Get, url))
        {
            foreach (var (k, v) in Validators.Validators(url)) req.Headers.TryAddWithoutValidation(k, v);
            using var resp = await client.SendAsync(req, HttpCompletionOption.ResponseContentRead, ct);
            if (resp.StatusCode == HttpStatusCode.NotModified)
            {
                if (Validators.Resolve(url, 304, resp.Headers.ETag?.ToString(), resp.Content.Headers.LastModified?.ToString("R"), null) is { } cached) return cached;
            }
            else
            {
                resp.EnsureSuccessStatusCode();
                var body = await resp.Content.ReadAsStringAsync(ct);
                return Validators.Resolve(url, (int)resp.StatusCode, resp.Headers.ETag?.ToString(), resp.Content.Headers.LastModified?.ToString("R"), body) ?? body;
            }
        }
        // 304 for a body we no longer have: ask again without validators.
        Validators.Forget(url);
        return await client.GetStringAsync(url, ct);
    }

    static WeatherService()
    {
        Http.DefaultRequestHeaders.UserAgent.ParseAdd("Arctolite-Weather/1.0");
        Standard.DefaultRequestHeaders.UserAgent.ParseAdd("Arctolite-Weather/1.0");
    }

    public const string BlockedMessage =
        $"Windows or a security app (firewall, antivirus or VPN) is blocking {Brand.Name} from going online. " +
        $"Allow {Brand.Name} in it (Windows Security › Firewall & network protection › Allow an app through firewall), then tap Refresh.";

    static volatile int _working; // the way of connecting that worked last time is tried first

    /// <summary>
    /// Downloads text, trying three ways of connecting: .NET's standard one, an IPv4-first one (for networks with
    /// broken IPv6), and Windows' own web stack (the one Store apps use, with the system's proxy and VPN settings).
    /// A real answer from the server (like "not found") is final; only connection failures move on to the next way.
    /// </summary>
    static async Task<string> Get(string url, CancellationToken ct)
    {
        var ways = new Func<Task<string>>[]
        {
            () => GetConditional(Standard, url, ct),
            () => GetConditional(Http, url, ct),
            () => WindowsStack(url, ct),
        };
        var errors = new List<Exception>();
        int start = _working;
        for (int n = 0; n < ways.Length; n++)
        {
            int i = (start + n) % ways.Length;
            try
            {
                var text = await ways[i]();
                _working = i;
                return text;
            }
            catch (HttpRequestException h) when (h.StatusCode is not null) { throw; } // the server answered
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                errors.Add(ex);
                Log.Note($"Weather connection {i} to {new Uri(url).Host}: {ex.GetType().Name}: {ex.Message}");
            }
        }
        if (errors.Any(IsBlocked)) throw new WeatherException(BlockedMessage);
        throw errors[0];
    }

    /// <summary>"An attempt was made to access a socket in a way forbidden by its access permissions" (WSAEACCES).</summary>
    static bool IsBlocked(Exception ex)
    {
        for (Exception? e = ex; e is not null; e = e.InnerException)
        {
            if (e is SocketException { SocketErrorCode: SocketError.AccessDenied } or SocketException { NativeErrorCode: 10013 }) return true;
            if (e.Message.Contains("forbidden by its access permissions", StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    static async Task<string> WindowsStack(string url, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(12));
        using var client = new Windows.Web.Http.HttpClient();
        client.DefaultRequestHeaders.UserAgent.TryParseAdd("Arctolite-Weather/1.0");
        using var response = await client.GetAsync(new Uri(url)).AsTask(timeout.Token);
        if (!response.IsSuccessStatusCode) throw new HttpRequestException($"The service answered {(int)response.StatusCode}", null, (HttpStatusCode)(int)response.StatusCode);
        return await response.Content.ReadAsStringAsync().AsTask(timeout.Token);
    }

    static string Inv(double v) => v.ToString("0.####", CultureInfo.InvariantCulture);

    // ───────── for Arctolite Weather (same connection fallbacks, user agent and messages as the widget) ─────────

    /// <summary>Downloads text with the widget's robust connection logic (Arctolite Weather uses it for forecasts, air quality and radar).</summary>
    public static Task<string> GetTextAsync(string url, CancellationToken ct = default) => Get(url, ct);

    /// <summary>Where this PC is: Windows location when <paramref name="precise"/> (needs permission), else the internet connection's rough city.</summary>
    public static async Task<(string Name, double Lat, double Lon)> CurrentLocationAsync(bool precise, CancellationToken ct = default) =>
        precise ? await FromWindowsLocation(ct) : await FromNetwork(ct);

    /// <summary>The launcher's widget location (so Arctolite Weather can start with the same place).</summary>
    public static async Task<(string Name, double Lat, double Lon)> WidgetLocationAsync(WidgetSettings w, CancellationToken ct = default) => await LocateAsync(w, ct);

    public static bool UseFahrenheit(TemperatureUnit u) => u switch
    {
        TemperatureUnit.Fahrenheit => true,
        TemperatureUnit.Celsius => false,
        _ => !RegionInfo.CurrentRegion.IsMetric,
    };

    /// <summary>Gets the weather for the configured location. Throws with a readable message when it can't.</summary>
    public static async Task<Report> GetAsync(WidgetSettings w, CancellationToken ct = default)
    {
        var (name, lat, lon) = await LocateAsync(w, ct);
        bool f = UseFahrenheit(w.Unit);
        var url = $"https://api.open-meteo.com/v1/forecast?latitude={Inv(lat)}&longitude={Inv(lon)}" +
                  "&current=temperature_2m,apparent_temperature,weather_code,is_day" +
                  "&daily=weather_code,temperature_2m_max,temperature_2m_min&timezone=auto&forecast_days=6" +
                  (f ? "&temperature_unit=fahrenheit" : "");
        using var doc = JsonDocument.Parse(await Get(url, ct));
        var cur = doc.RootElement.GetProperty("current");
        var daily = doc.RootElement.GetProperty("daily");
        var dates = daily.GetProperty("time").EnumerateArray().Select(e => DateTime.Parse(e.GetString()!, CultureInfo.InvariantCulture)).ToList();
        var codes = daily.GetProperty("weather_code").EnumerateArray().Select(e => e.ValueKind == JsonValueKind.Number ? e.GetInt32() : 0).ToList();
        var highs = daily.GetProperty("temperature_2m_max").EnumerateArray().Select(e => e.ValueKind == JsonValueKind.Number ? e.GetDouble() : double.NaN).ToList();
        var lows = daily.GetProperty("temperature_2m_min").EnumerateArray().Select(e => e.ValueKind == JsonValueKind.Number ? e.GetDouble() : double.NaN).ToList();
        var days = dates.Select((d, i) => new Day(d, codes[i], highs[i], lows[i])).ToList();
        double Num(string k) => cur.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : double.NaN;
        return new Report(name,
            Num("temperature_2m"),
            Num("apparent_temperature"),
            double.IsFinite(Num("weather_code")) ? (int)Num("weather_code") : 3,
            Num("is_day") != 0,
            days.Count > 0 ? days[0].High : double.NaN,
            days.Count > 0 ? days[0].Low : double.NaN,
            days, f, DateTime.Now);
    }

    static async Task<(string name, double lat, double lon)> LocateAsync(WidgetSettings w, CancellationToken ct)
    {
        switch (w.WeatherMode)
        {
            case WeatherLocationMode.Manual:
                if (w.Latitude is { } la && w.Longitude is { } lo) return (w.City ?? "", la, lo);
                throw new WeatherException("Tap to choose a city.");
            case WeatherLocationMode.Device:
                return await FromWindowsLocation(ct);
            default:
                return await FromNetwork(ct);
        }
    }

    /// <summary>Roughly where your internet connection is (city level), from its public address.</summary>
    static async Task<(string, double, double)> FromNetwork(CancellationToken ct)
    {
        try
        {
            using var doc = JsonDocument.Parse(await Get("https://ipwho.is/?fields=success,city,region,latitude,longitude", ct));
            var r = doc.RootElement;
            if (r.TryGetProperty("success", out var ok) && ok.ValueKind == JsonValueKind.True)
                return (r.GetProperty("city").GetString() ?? "", r.GetProperty("latitude").GetDouble(), r.GetProperty("longitude").GetDouble());
        }
        catch (Exception ex) when (!ct.IsCancellationRequested) { Log.Info("Network location (ipwho.is): " + ex.Message); }
        try
        {
            using var doc = JsonDocument.Parse(await Get("https://ipapi.co/json/", ct));
            var r = doc.RootElement;
            return (r.GetProperty("city").GetString() ?? "", r.GetProperty("latitude").GetDouble(), r.GetProperty("longitude").GetDouble());
        }
        catch (WeatherException) { throw; } // blocked: say so
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            Log.Info("Network location (ipapi.co): " + ex.Message);
            throw new WeatherException("Couldn't tell where you are from your connection. Tap to enter a city.");
        }
    }

    /// <summary>Windows location (GPS, Wi-Fi positioning): precise, needs permission.</summary>
    static async Task<(string, double, double)> FromWindowsLocation(CancellationToken ct)
    {
        Windows.Devices.Geolocation.Geoposition pos;
        try
        {
            var access = await Windows.Devices.Geolocation.Geolocator.RequestAccessAsync();
            if (access != Windows.Devices.Geolocation.GeolocationAccessStatus.Allowed)
                throw new WeatherException("Location is off for desktop apps. Turn it on in Settings › Privacy › Location, or tap to pick another way.");
            var loc = new Windows.Devices.Geolocation.Geolocator { DesiredAccuracy = Windows.Devices.Geolocation.PositionAccuracy.Default };
            pos = await loc.GetGeopositionAsync(TimeSpan.FromMinutes(30), TimeSpan.FromSeconds(10)).AsTask(ct);
        }
        catch (WeatherException) { throw; }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            Log.Info("Windows location: " + ex.Message);
            throw new WeatherException("Windows couldn't find your location. Tap to pick another way.");
        }
        double lat = pos.Coordinate.Point.Position.Latitude, lon = pos.Coordinate.Point.Position.Longitude;
        return (await PlaceName(lat, lon, ct), lat, lon);
    }

    /// <summary>A town name for coordinates (free reverse lookup; blank if it fails).</summary>
    static async Task<string> PlaceName(double lat, double lon, CancellationToken ct)
    {
        try
        {
            using var doc = JsonDocument.Parse(await Get($"https://api.bigdatacloud.net/data/reverse-geocode-client?latitude={Inv(lat)}&longitude={Inv(lon)}&localityLanguage=en", ct));
            var r = doc.RootElement;
            foreach (var key in new[] { "city", "locality", "principalSubdivision" })
                if (r.TryGetProperty(key, out var v) && v.GetString() is { Length: > 0 } s) return s;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested) { Log.Info("Place name: " + ex.Message); }
        return "";
    }

    /// <summary>
    /// Cities matching what was typed: "Austin", "Austin, Texas", "Austin, TX" or "Paris, France". Uses Open-Meteo's
    /// place search and narrows it by the state or country after the comma; falls back to OpenStreetMap's search.
    /// </summary>
    public static async Task<List<Place>> SearchCity(string text)
    {
        text = text.Trim();
        int comma = text.IndexOf(',');
        string city = (comma >= 0 ? text[..comma] : text).Trim();
        string region = comma >= 0 ? text[(comma + 1)..].Trim() : "";
        Exception? first = null;
        List<Place>? openMeteo = null;
        try
        {
            openMeteo = await OpenMeteoSearch(city, region.Length > 0 ? 30 : 10);
            if (region.Length > 0)
            {
                var narrowed = openMeteo.Where(p => MatchesRegion(p, region)).ToList();
                if (narrowed.Count > 0) return narrowed.Take(10).ToList();
            }
            else if (openMeteo.Count > 0) return openMeteo;
        }
        catch (Exception ex) { first = ex; Log.Note("City search (Open-Meteo): " + ex.Message); }
        // Nothing matched (or the first service failed): ask OpenStreetMap, which understands "City, State" itself.
        try
        {
            var osm = await OsmSearch(text);
            if (osm.Count > 0 || openMeteo is null) return osm;
        }
        catch (Exception ex)
        {
            Log.Note("City search (OpenStreetMap): " + ex.Message);
            if (openMeteo is null)
            {
                if ((first ?? ex) is WeatherException blocked) throw blocked;
                throw new WeatherException("Couldn't reach the city search (" + Short(first ?? ex) + $"). If you use a VPN or firewall, allow {Brand.Name}, then try again.");
            }
        }
        // The first service answered: show its places even if the state/country part didn't match exactly.
        return openMeteo.Take(10).ToList();
    }

    static string Short(Exception ex) => ex switch
    {
        WeatherException w => w.Message,
        TaskCanceledException or TimeoutException => "it took too long to answer",
        HttpRequestException h when h.StatusCode is { } code => $"the service answered {(int)code}",
        HttpRequestException { InnerException: OperationCanceledException or TimeoutException } => "it took too long to answer",
        HttpRequestException h => h.InnerException?.Message ?? h.Message,
        _ => ex.Message,
    };

    static readonly Dictionary<Place, (string admin1, string country, string code)> Regions = new();

    static async Task<List<Place>> OpenMeteoSearch(string city, int count)
    {
        using var doc = JsonDocument.Parse(await Get($"https://geocoding-api.open-meteo.com/v1/search?count={count}&language=en&format=json&name=" + Uri.EscapeDataString(city), default));
        var list = new List<Place>();
        if (!doc.RootElement.TryGetProperty("results", out var results)) return list;
        foreach (var r in results.EnumerateArray())
        {
            string S(string k) => r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
            if (!r.TryGetProperty("latitude", out var la) || !r.TryGetProperty("longitude", out var lo)) continue;
            var detail = string.Join(", ", new[] { S("admin1"), S("country") }.Where(x => x.Length > 0));
            var place = new Place(S("name"), detail, la.GetDouble(), lo.GetDouble());
            lock (Regions) Regions[place] = (S("admin1"), S("country"), S("country_code"));
            list.Add(place);
        }
        return list;
    }

    static bool MatchesRegion(Place p, string region)
    {
        (string admin1, string country, string code) r;
        lock (Regions) if (!Regions.TryGetValue(p, out r)) return false;
        bool Is(string a, string b) => a.Length > 0 && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        if (Is(r.admin1, region) || Is(r.country, region) || Is(r.code, region)) return true;
        if (UsStates.TryGetValue(region.ToUpperInvariant(), out var state) && Is(r.admin1, state)) return true;
        if (region.Equals("USA", StringComparison.OrdinalIgnoreCase) || region.Equals("UK", StringComparison.OrdinalIgnoreCase))
            return Is(r.code, region.Equals("UK", StringComparison.OrdinalIgnoreCase) ? "GB" : "US");
        return r.admin1.StartsWith(region, StringComparison.OrdinalIgnoreCase) || r.country.StartsWith(region, StringComparison.OrdinalIgnoreCase);
    }

    static async Task<List<Place>> OsmSearch(string text)
    {
        using var doc = JsonDocument.Parse(await Get("https://nominatim.openstreetmap.org/search?format=jsonv2&limit=8&addressdetails=1&accept-language=en&q=" + Uri.EscapeDataString(text), default));
        var list = new List<Place>();
        foreach (var r in doc.RootElement.EnumerateArray())
        {
            if (!double.TryParse(r.GetProperty("lat").GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var la) ||
                !double.TryParse(r.GetProperty("lon").GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var lo)) continue;
            string name = r.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() ?? "" : "";
            string detail = "";
            if (r.TryGetProperty("address", out var addr))
            {
                string A(string k) => addr.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
                detail = string.Join(", ", new[] { A("state"), A("country") }.Where(x => x.Length > 0));
            }
            if (name.Length == 0) name = text;
            list.Add(new Place(name, detail, la, lo));
        }
        return list;
    }

    static readonly Dictionary<string, string> UsStates = new()
    {
        ["AL"] = "Alabama", ["AK"] = "Alaska", ["AZ"] = "Arizona", ["AR"] = "Arkansas", ["CA"] = "California", ["CO"] = "Colorado", ["CT"] = "Connecticut",
        ["DE"] = "Delaware", ["FL"] = "Florida", ["GA"] = "Georgia", ["HI"] = "Hawaii", ["ID"] = "Idaho", ["IL"] = "Illinois", ["IN"] = "Indiana", ["IA"] = "Iowa",
        ["KS"] = "Kansas", ["KY"] = "Kentucky", ["LA"] = "Louisiana", ["ME"] = "Maine", ["MD"] = "Maryland", ["MA"] = "Massachusetts", ["MI"] = "Michigan",
        ["MN"] = "Minnesota", ["MS"] = "Mississippi", ["MO"] = "Missouri", ["MT"] = "Montana", ["NE"] = "Nebraska", ["NV"] = "Nevada", ["NH"] = "New Hampshire",
        ["NJ"] = "New Jersey", ["NM"] = "New Mexico", ["NY"] = "New York", ["NC"] = "North Carolina", ["ND"] = "North Dakota", ["OH"] = "Ohio", ["OK"] = "Oklahoma",
        ["OR"] = "Oregon", ["PA"] = "Pennsylvania", ["RI"] = "Rhode Island", ["SC"] = "South Carolina", ["SD"] = "South Dakota", ["TN"] = "Tennessee", ["TX"] = "Texas",
        ["UT"] = "Utah", ["VT"] = "Vermont", ["VA"] = "Virginia", ["WA"] = "Washington", ["WV"] = "West Virginia", ["WI"] = "Wisconsin", ["WY"] = "Wyoming",
        ["DC"] = "District of Columbia", ["PR"] = "Puerto Rico",
    };

    // ───────── WMO weather codes ─────────

    public enum Sky { Clear, PartlyCloudy, Cloudy, Fog, Drizzle, Rain, Snow, Storm }

    public static Sky Kind(int code) => code switch
    {
        0 or 1 => Sky.Clear,
        2 => Sky.PartlyCloudy,
        3 => Sky.Cloudy,
        45 or 48 => Sky.Fog,
        51 or 53 or 55 or 56 or 57 => Sky.Drizzle,
        61 or 63 or 65 or 66 or 67 or 80 or 81 or 82 => Sky.Rain,
        71 or 73 or 75 or 77 or 85 or 86 => Sky.Snow,
        95 or 96 or 99 => Sky.Storm,
        _ => Sky.Cloudy,
    };

    public static string Describe(int code, bool day) => code switch
    {
        0 => day ? "Sunny" : "Clear",
        1 => day ? "Mostly sunny" : "Mostly clear",
        2 => "Partly cloudy",
        3 => "Cloudy",
        45 or 48 => "Fog",
        51 or 53 or 55 => "Drizzle",
        56 or 57 => "Freezing drizzle",
        61 => "Light rain",
        63 => "Rain",
        65 => "Heavy rain",
        66 or 67 => "Freezing rain",
        71 => "Light snow",
        73 => "Snow",
        75 => "Heavy snow",
        77 => "Snow grains",
        80 or 81 => "Showers",
        82 => "Heavy showers",
        85 or 86 => "Snow showers",
        95 => "Thunderstorms",
        96 or 99 => "Thunderstorms with hail",
        _ => "Cloudy",
    };
}
