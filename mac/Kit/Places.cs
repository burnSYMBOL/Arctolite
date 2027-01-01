using System.Globalization;
using System.Net;
using System.Text.Json;

namespace Arctolite.Services;

public sealed class WeatherException(string message) : Exception(message);

/// <summary>Finds towns by name (Open-Meteo, then OpenStreetMap) and, only when asked, a rough place from the connection.</summary>
public static class WeatherService
{
    public sealed record Place(string Name, string Detail, double Lat, double Lon)
    {
        /// <summary>Its time zone ("Europe/Paris"), when the service says it.</summary>
        public string? Zone { get; init; }
    }
    static readonly HttpClient Http = new(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All, PooledConnectionLifetime = TimeSpan.FromMinutes(5) }) { Timeout = TimeSpan.FromSeconds(15), DefaultRequestHeaders = { { "User-Agent", "Arctolite-Mac/1.0" } } };
    static Task<string> Get(string url, CancellationToken ct) => Pretend is { } p ? p(url) : Http.GetStringAsync(url, ct);
    /// <summary>For the checks: answers instead of the internet.</summary>
    internal static Func<string, Task<string>>? Pretend { get; set; }
    /// <summary>A page's text. Only for what the person asked for (the checks never reach the internet).</summary>
    public static Task<string> GetTextAsync(string url, CancellationToken ct = default) => Mac.Quiet && Pretend is null ? Task.FromException<string>(new HttpRequestException("offline")) : Get(url, ct);
    /// <summary>Roughly where the connection is (the town). Runs only from a button that says so.</summary>
    public static async Task<(string Name, double Lat, double Lon)> CurrentLocationAsync(bool precise = false, CancellationToken ct = default) => await FromNetwork(ct);

    static async Task<(string, double, double)> FromNetwork(CancellationToken ct)
    {
        try
        {
            using var doc = JsonDocument.Parse(await Get("https://ipwho.is/?fields=success,city,region,country,latitude,longitude", ct));
            var r = doc.RootElement;
            if (r.TryGetProperty("success", out var ok) && ok.ValueKind == JsonValueKind.True)
            {
                string Of(string k) => r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : ""; ConnectionArea = (Of("region"), Of("country"));
                return (r.GetProperty("city").GetString() ?? "", r.GetProperty("latitude").GetDouble(), r.GetProperty("longitude").GetDouble());
            }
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
            throw new WeatherException("Couldn't tell where you are from your connection. Type a city instead.");
        }
    }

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
            var place = new Place(S("name"), detail, la.GetDouble(), lo.GetDouble()) { Zone = S("timezone") is { Length: > 0 } z ? z : null };
            lock (Regions) { Regions[place] = (S("admin1"), S("country"), S("country_code")); Areas[place] = [.. new[] { S("name"), S("admin1"), S("admin2"), S("admin3"), S("admin4") }.Where(x => x.Length > 0).Distinct()]; }
            list.Add(place);
        }
        return list;
    }

    static readonly Dictionary<Place, string[]> Areas = new();
    /// <summary>The names of what a found place lies in (the place itself, municipality, district, region), smallest knowledge last; empty if unknown.</summary>
    public static IReadOnlyList<string> AreasOf(Place p) { lock (Regions) return Areas.TryGetValue(p, out var a) ? a : []; }
    /// <summary>Region and country the last "from my connection" answer named ("", "" if it did not).</summary>
    public static (string Region, string Country) ConnectionArea { get; private set; } = ("", "");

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

}
