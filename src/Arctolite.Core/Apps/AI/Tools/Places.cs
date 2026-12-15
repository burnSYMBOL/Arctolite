using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Arctolite.Core.Apps.AI.Tools;

/// <summary>A place found by name.</summary>
public sealed record GeoPlace(string Name, string Detail, double Latitude, double Longitude, string? TimeZone, string? CountryCode)
{
    public string Label => Detail.Length > 0 ? Name + ", " + Detail : Name;

    /// <summary>Which lookup found it ("open-meteo", "nominatim"), for the credit their licences ask for; null when typed as coordinates.</summary>
    public string? Lookup { get; init; }

    /// <summary>The credit for the place lookup, as Markdown ("" when no lookup was used).</summary>
    public string LookupCredit => Lookup switch
    {
        "open-meteo" => "Place lookup: [Open-Meteo.com](https://open-meteo.com/) geocoding (GeoNames, CC BY 4.0)",
        "nominatim" => "Place lookup: Nominatim · © [OpenStreetMap contributors](https://www.openstreetmap.org/copyright)",
        "geonames" => "Place lookup: offline places pack, [GeoNames](https://www.geonames.org/) (CC BY 4.0)",
        "timezone" => "Place: your PC's time zone — set a home place in Arctolite AI's settings for your exact location",
        _ => "",
    };
}

/// <summary>
/// Countries and big cities known offline (so matching needs no internet), and place search: Open-Meteo's geocoder
/// (keyless) first, Nominatim (OpenStreetMap; at most one request a second, cached, with our User-Agent) after.
/// </summary>
public static partial class Places
{
    // ---------------------------------------------------------------- countries

    const string CountryData =
        "Afghanistan:AF;Albania:AL;Algeria:DZ;Andorra:AD;Angola:AO;Antigua and Barbuda:AG;Argentina:AR;Armenia:AM;Australia:AU;Austria:AT;Azerbaijan:AZ;" +
        "Bahamas:BS;Bahrain:BH;Bangladesh:BD;Barbados:BB;Belarus:BY;Belgium:BE;Belize:BZ;Benin:BJ;Bhutan:BT;Bolivia:BO;Bosnia and Herzegovina:BA;Botswana:BW;" +
        "Brazil:BR;Brunei:BN;Bulgaria:BG;Burkina Faso:BF;Burundi:BI;Cambodia:KH;Cameroon:CM;Canada:CA;Cape Verde:CV;Central African Republic:CF;Chad:TD;" +
        "Chile:CL;China:CN;Colombia:CO;Comoros:KM;Congo:CG;Democratic Republic of the Congo:CD;Costa Rica:CR;Croatia:HR;Cuba:CU;Cyprus:CY;Czechia:CZ;" +
        "Czech Republic:CZ;Denmark:DK;Djibouti:DJ;Dominica:DM;Dominican Republic:DO;Ecuador:EC;Egypt:EG;El Salvador:SV;Equatorial Guinea:GQ;Eritrea:ER;" +
        "Estonia:EE;Eswatini:SZ;Ethiopia:ET;Fiji:FJ;Finland:FI;France:FR;Gabon:GA;Gambia:GM;Georgia:GE;Germany:DE;Ghana:GH;Greece:GR;Grenada:GD;Guatemala:GT;" +
        "Guinea:GN;Guinea-Bissau:GW;Guyana:GY;Haiti:HT;Honduras:HN;Hong Kong:HK;Hungary:HU;Iceland:IS;India:IN;Indonesia:ID;Iran:IR;Iraq:IQ;Ireland:IE;Israel:IL;" +
        "Italy:IT;Ivory Coast:CI;Jamaica:JM;Japan:JP;Jordan:JO;Kazakhstan:KZ;Kenya:KE;Kiribati:KI;Kosovo:XK;Kuwait:KW;Kyrgyzstan:KG;Laos:LA;Latvia:LV;Lebanon:LB;" +
        "Lesotho:LS;Liberia:LR;Libya:LY;Liechtenstein:LI;Lithuania:LT;Luxembourg:LU;Madagascar:MG;Malawi:MW;Malaysia:MY;Maldives:MV;Mali:ML;Malta:MT;" +
        "Marshall Islands:MH;Mauritania:MR;Mauritius:MU;Mexico:MX;Micronesia:FM;Moldova:MD;Monaco:MC;Mongolia:MN;Montenegro:ME;Morocco:MA;Mozambique:MZ;" +
        "Myanmar:MM;Namibia:NA;Nauru:NR;Nepal:NP;Netherlands:NL;New Zealand:NZ;Nicaragua:NI;Niger:NE;Nigeria:NG;North Korea:KP;North Macedonia:MK;Norway:NO;" +
        "Oman:OM;Pakistan:PK;Palau:PW;Palestine:PS;Panama:PA;Papua New Guinea:PG;Paraguay:PY;Peru:PE;Philippines:PH;Poland:PL;Portugal:PT;Puerto Rico:PR;Qatar:QA;" +
        "Romania:RO;Russia:RU;Rwanda:RW;Saint Lucia:LC;Samoa:WS;San Marino:SM;Saudi Arabia:SA;Senegal:SN;Serbia:RS;Seychelles:SC;Sierra Leone:SL;Singapore:SG;" +
        "Slovakia:SK;Slovenia:SI;Solomon Islands:SB;Somalia:SO;South Africa:ZA;South Korea:KR;South Sudan:SS;Spain:ES;Sri Lanka:LK;Sudan:SD;Suriname:SR;" +
        "Sweden:SE;Switzerland:CH;Syria:SY;Taiwan:TW;Tajikistan:TJ;Tanzania:TZ;Thailand:TH;Timor-Leste:TL;Togo:TG;Tonga:TO;Trinidad and Tobago:TT;Tunisia:TN;" +
        "Turkey:TR;Turkiye:TR;Turkmenistan:TM;Tuvalu:TV;Uganda:UG;Ukraine:UA;United Arab Emirates:AE;United Kingdom:GB;United States:US;Uruguay:UY;Uzbekistan:UZ;" +
        "Vanuatu:VU;Vatican City:VA;Venezuela:VE;Vietnam:VN;Yemen:YE;Zambia:ZM;Zimbabwe:ZW;Greenland:GL;" +
        // Everyday names.
        "USA:US;U.S.:US;US:US;U.S.A.:US;America:US;United States of America:US;the US:US;the USA:US;UK:GB;U.K.:GB;Britain:GB;Great Britain:GB;England:GB;" +
        "Scotland:GB;Wales:GB;Holland:NL;the Netherlands:NL;UAE:AE;Korea:KR;Côte d'Ivoire:CI;Burma:MM;Persia:IR;Swaziland:SZ;Macedonia:MK;DRC:CD;" +
        "the Philippines:PH;Czech:CZ;Viet Nam:VN;East Timor:TL";

    /// <summary>Lower-case country name → ISO 3166 alpha-2 code.</summary>
    public static readonly IReadOnlyDictionary<string, string> Countries = CountryData.Split(';')
        .Select(p => p.Split(':')).GroupBy(p => p[0].ToLowerInvariant()).ToDictionary(g => g.Key, g => g.First()[1]);

    /// <summary>Code → the usual English name.</summary>
    public static readonly IReadOnlyDictionary<string, string> CountryNames = CountryData.Split(';')
        .Select(p => p.Split(':')).GroupBy(p => p[1]).ToDictionary(g => g.Key, g => g.First()[0]);

    static readonly Regex CountryRegex = new(@"(?<![\p{L}])(" + string.Join("|", Countries.Keys.OrderByDescending(k => k.Length).Select(Regex.Escape)) + @")(?![\p{L}])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>The first country named in the text (code and the name as written), or null. "US" must be upper case.</summary>
    public static (string Code, string Name)? FindCountry(string text)
    {
        foreach (Match m in CountryRegex.Matches(text))
        {
            var v = m.Value;
            // "us", "uk" in lower case are mostly words ("tell us").
            if (v.Length <= 3 && v != v.ToUpperInvariant()) continue;
            if (Countries.TryGetValue(v.ToLowerInvariant(), out var code)) return (code, v);
        }
        return null;
    }

    public static string CountryName(string code) => CountryNames.TryGetValue(code.ToUpperInvariant(), out var n) ? n : code.ToUpperInvariant();

    // ---------------------------------------------------------------- cities → time zones

    const string CityData =
        "london:Europe/London;paris:Europe/Paris;berlin:Europe/Berlin;madrid:Europe/Madrid;barcelona:Europe/Madrid;rome:Europe/Rome;milan:Europe/Rome;" +
        "amsterdam:Europe/Amsterdam;brussels:Europe/Brussels;vienna:Europe/Vienna;zurich:Europe/Zurich;geneva:Europe/Zurich;stockholm:Europe/Stockholm;" +
        "oslo:Europe/Oslo;copenhagen:Europe/Copenhagen;helsinki:Europe/Helsinki;dublin:Europe/Dublin;lisbon:Europe/Lisbon;prague:Europe/Prague;" +
        "warsaw:Europe/Warsaw;budapest:Europe/Budapest;athens:Europe/Athens;istanbul:Europe/Istanbul;moscow:Europe/Moscow;kyiv:Europe/Kyiv;kiev:Europe/Kyiv;" +
        "bucharest:Europe/Bucharest;sofia:Europe/Sofia;belgrade:Europe/Belgrade;edinburgh:Europe/London;manchester:Europe/London;munich:Europe/Berlin;" +
        "frankfurt:Europe/Berlin;hamburg:Europe/Berlin;reykjavik:Atlantic/Reykjavik;" +
        "new york:America/New_York;nyc:America/New_York;boston:America/New_York;washington:America/New_York;washington dc:America/New_York;" +
        "miami:America/New_York;atlanta:America/New_York;philadelphia:America/New_York;detroit:America/Detroit;toronto:America/Toronto;" +
        "montreal:America/Toronto;ottawa:America/Toronto;chicago:America/Chicago;dallas:America/Chicago;houston:America/Chicago;austin:America/Chicago;" +
        "new orleans:America/Chicago;minneapolis:America/Chicago;mexico city:America/Mexico_City;denver:America/Denver;phoenix:America/Phoenix;" +
        "salt lake city:America/Denver;calgary:America/Edmonton;edmonton:America/Edmonton;los angeles:America/Los_Angeles;la:America/Los_Angeles;" +
        "san francisco:America/Los_Angeles;seattle:America/Los_Angeles;portland:America/Los_Angeles;las vegas:America/Los_Angeles;san diego:America/Los_Angeles;" +
        "vancouver:America/Vancouver;anchorage:America/Anchorage;honolulu:Pacific/Honolulu;hawaii:Pacific/Honolulu;halifax:America/Halifax;" +
        "st. john's:America/St_Johns;sao paulo:America/Sao_Paulo;são paulo:America/Sao_Paulo;rio de janeiro:America/Sao_Paulo;rio:America/Sao_Paulo;" +
        "buenos aires:America/Argentina/Buenos_Aires;santiago:America/Santiago;lima:America/Lima;bogota:America/Bogota;bogotá:America/Bogota;" +
        "caracas:America/Caracas;havana:America/Havana;panama city:America/Panama;" +
        "tokyo:Asia/Tokyo;osaka:Asia/Tokyo;kyoto:Asia/Tokyo;seoul:Asia/Seoul;beijing:Asia/Shanghai;shanghai:Asia/Shanghai;shenzhen:Asia/Shanghai;" +
        "guangzhou:Asia/Shanghai;hong kong:Asia/Hong_Kong;taipei:Asia/Taipei;singapore:Asia/Singapore;kuala lumpur:Asia/Kuala_Lumpur;bangkok:Asia/Bangkok;" +
        "jakarta:Asia/Jakarta;bali:Asia/Makassar;manila:Asia/Manila;hanoi:Asia/Bangkok;ho chi minh city:Asia/Ho_Chi_Minh;saigon:Asia/Ho_Chi_Minh;" +
        "delhi:Asia/Kolkata;new delhi:Asia/Kolkata;mumbai:Asia/Kolkata;bangalore:Asia/Kolkata;bengaluru:Asia/Kolkata;kolkata:Asia/Kolkata;chennai:Asia/Kolkata;" +
        "hyderabad:Asia/Kolkata;karachi:Asia/Karachi;lahore:Asia/Karachi;islamabad:Asia/Karachi;dhaka:Asia/Dhaka;kathmandu:Asia/Kathmandu;colombo:Asia/Colombo;" +
        "dubai:Asia/Dubai;abu dhabi:Asia/Dubai;doha:Asia/Qatar;riyadh:Asia/Riyadh;mecca:Asia/Riyadh;tehran:Asia/Tehran;baghdad:Asia/Baghdad;" +
        "jerusalem:Asia/Jerusalem;tel aviv:Asia/Jerusalem;beirut:Asia/Beirut;amman:Asia/Amman;kabul:Asia/Kabul;tashkent:Asia/Tashkent;almaty:Asia/Almaty;" +
        "ulaanbaatar:Asia/Ulaanbaatar;vladivostok:Asia/Vladivostok;" +
        "sydney:Australia/Sydney;melbourne:Australia/Melbourne;brisbane:Australia/Brisbane;perth:Australia/Perth;adelaide:Australia/Adelaide;" +
        "darwin:Australia/Darwin;canberra:Australia/Sydney;auckland:Pacific/Auckland;wellington:Pacific/Auckland;fiji:Pacific/Fiji;" +
        "cairo:Africa/Cairo;johannesburg:Africa/Johannesburg;cape town:Africa/Johannesburg;lagos:Africa/Lagos;nairobi:Africa/Nairobi;" +
        "casablanca:Africa/Casablanca;accra:Africa/Accra;addis ababa:Africa/Addis_Ababa;kinshasa:Africa/Kinshasa;tunis:Africa/Tunis;algiers:Africa/Algiers;" +
        // Zone abbreviations people type.
        "utc:UTC;gmt:UTC;est:America/New_York;edt:America/New_York;eastern:America/New_York;cst:America/Chicago;cdt:America/Chicago;central:America/Chicago;" +
        "mst:America/Denver;mdt:America/Denver;mountain:America/Denver;pst:America/Los_Angeles;pdt:America/Los_Angeles;pacific:America/Los_Angeles;" +
        "cet:Europe/Paris;cest:Europe/Paris;bst:Europe/London;ist:Asia/Kolkata;jst:Asia/Tokyo;kst:Asia/Seoul;aest:Australia/Sydney;aedt:Australia/Sydney;" +
        "nzst:Pacific/Auckland;eet:Europe/Athens;wet:Europe/Lisbon;msk:Europe/Moscow;hkt:Asia/Hong_Kong;sgt:Asia/Singapore;akst:America/Anchorage;hst:Pacific/Honolulu";

    /// <summary>Lower-case city (or zone abbreviation) → IANA time zone.</summary>
    public static readonly IReadOnlyDictionary<string, string> CityZones = CityData.Split(';').Select(p => p.Split(':')).ToDictionary(p => p[0], p => p[1]);

    /// <summary>Countries with a single time zone (for "what time is it in Japan").</summary>
    public static readonly IReadOnlyDictionary<string, string> CountryZones = new Dictionary<string, string>
    {
        ["JP"] = "Asia/Tokyo", ["KR"] = "Asia/Seoul", ["CN"] = "Asia/Shanghai", ["IN"] = "Asia/Kolkata", ["GB"] = "Europe/London", ["FR"] = "Europe/Paris",
        ["DE"] = "Europe/Berlin", ["IT"] = "Europe/Rome", ["ES"] = "Europe/Madrid", ["NL"] = "Europe/Amsterdam", ["BE"] = "Europe/Brussels", ["CH"] = "Europe/Zurich",
        ["AT"] = "Europe/Vienna", ["SE"] = "Europe/Stockholm", ["NO"] = "Europe/Oslo", ["DK"] = "Europe/Copenhagen", ["FI"] = "Europe/Helsinki", ["IE"] = "Europe/Dublin",
        ["PL"] = "Europe/Warsaw", ["CZ"] = "Europe/Prague", ["HU"] = "Europe/Budapest", ["GR"] = "Europe/Athens", ["TR"] = "Europe/Istanbul", ["UA"] = "Europe/Kyiv",
        ["RO"] = "Europe/Bucharest", ["PT"] = "Europe/Lisbon", ["IS"] = "Atlantic/Reykjavik", ["IL"] = "Asia/Jerusalem", ["EG"] = "Africa/Cairo", ["ZA"] = "Africa/Johannesburg",
        ["NG"] = "Africa/Lagos", ["KE"] = "Africa/Nairobi", ["AE"] = "Asia/Dubai", ["SA"] = "Asia/Riyadh", ["QA"] = "Asia/Qatar", ["IR"] = "Asia/Tehran",
        ["PK"] = "Asia/Karachi", ["BD"] = "Asia/Dhaka", ["NP"] = "Asia/Kathmandu", ["LK"] = "Asia/Colombo", ["TH"] = "Asia/Bangkok", ["VN"] = "Asia/Ho_Chi_Minh",
        ["SG"] = "Asia/Singapore", ["MY"] = "Asia/Kuala_Lumpur", ["PH"] = "Asia/Manila", ["TW"] = "Asia/Taipei", ["HK"] = "Asia/Hong_Kong", ["NZ"] = "Pacific/Auckland",
        ["AR"] = "America/Argentina/Buenos_Aires", ["CO"] = "America/Bogota", ["PE"] = "America/Lima", ["VE"] = "America/Caracas", ["CU"] = "America/Havana",
        ["CL"] = "America/Santiago", ["MA"] = "Africa/Casablanca", ["ET"] = "Africa/Addis_Ababa", ["GH"] = "Africa/Accra",
    };

    /// <summary>The time zone for a city, abbreviation or single-zone country typed by the user (offline), or null.</summary>
    public static TimeZoneInfo? ZoneFor(string place, out string label)
    {
        label = place.Trim();
        var key = label.ToLowerInvariant().Trim('.', ',', ' ');
        if (CityZones.TryGetValue(key, out var iana) || key.StartsWith("the ") && CityZones.TryGetValue(key[4..], out iana))
        {
            label = key.Length <= 4 ? key.ToUpperInvariant() : CultureInfo.InvariantCulture.TextInfo.ToTitleCase(key);
            return Calendar.TimeZoneMap.Find(iana);
        }
        if (Countries.TryGetValue(key, out var code) && CountryZones.TryGetValue(code, out iana))
        {
            label = CountryName(code);
            return Calendar.TimeZoneMap.Find(iana);
        }
        // "UTC+5", "GMT-3:30".
        var m = OffsetRegex().Match(key);
        if (m.Success)
        {
            int h = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture), min = m.Groups[3].Success ? int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture) : 0;
            var off = new TimeSpan(h, min, 0);
            if (m.Groups[1].Value == "-") off = -off;
            if (off.Duration() <= TimeSpan.FromHours(14))
            {
                label = "UTC" + (off < TimeSpan.Zero ? "−" : "+") + off.Duration().ToString(off.Minutes == 0 ? "%h" : @"h\:mm", CultureInfo.InvariantCulture);
                return TimeZoneInfo.CreateCustomTimeZone(label, off, label, label);
            }
        }
        // An IANA name typed as is ("Europe/Berlin").
        if (key.Contains('/')) return Calendar.TimeZoneMap.Find(label);
        return null;
    }

    [GeneratedRegex(@"^(?:utc|gmt)\s*([+-])\s*(\d{1,2})(?::?(\d{2}))?$")] private static partial Regex OffsetRegex();

    // ---------------------------------------------------------------- geocoding

    /// <summary>
    /// Finds a place by name. States, provinces and countries come from the built-in <see cref="Gazetteer"/> (so "Ohio"
    /// is the state, not a town called Ohio); other places from Open-Meteo's geocoder (with time zone), then Nominatim —
    /// or, offline or when those fail, from the gazetteer (and its downloadable places pack). Cached for the session.
    /// </summary>
    public static Task<GeoPlace?> GeocodeAsync(string name, ToolContext ctx, CancellationToken ct)
    {
        name = name.Trim().Trim(',', '.', '?');
        if (name.Length == 0) return Task.FromResult<GeoPlace?>(null);
        if (TryCoordinates(name) is { } direct) return Task.FromResult<GeoPlace?>(direct);
        var offline = Gazetteer.Find(name, ctx.OfflineFolder, ctx.Culture);
        if (offline is { Lookup: "offline" } && (offline.Label.Contains("(capital of", StringComparison.Ordinal) || IsRegion(offline)))
            return Task.FromResult<GeoPlace?>(offline);
        if (ctx.Settings.Offline) return Task.FromResult(offline);
        return ToolCache.GetAsync("geo:" + name.ToLowerInvariant(), TimeSpan.FromDays(1), async () =>
        {
            GeoPlace? p = null;
            try { p = await OpenMeteoAsync(name, ctx, ct).ConfigureAwait(false); }
            catch (Exception) when (!ct.IsCancellationRequested) { }
            if (p is null)
                try { p = await NominatimFirstAsync(name, ctx, ct).ConfigureAwait(false); }
                catch (Exception) when (!ct.IsCancellationRequested && offline is not null) { }
            return p ?? offline;
        });
    }

    /// <summary>A state, province or nation from the built-in list (its detail is just the country).</summary>
    static bool IsRegion(GeoPlace p) => p.Lookup == "offline" && p.CountryCode is { } cc && p.Detail == CountryName(cc) && !Gazetteer.IsCity(p.Name);

    /// <summary>"48.85, 2.35" or "Paris|48.85|2.35" (a saved place).</summary>
    public static GeoPlace? TryCoordinates(string s)
    {
        var parts = s.Split('|');
        if (parts.Length == 3 && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var la1) && double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var lo1))
            return new GeoPlace(parts[0].Trim(), "", la1, lo1, null, null);
        var m = CoordRegex().Match(s);
        if (m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var la) && double.TryParse(m.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var lo)
            && Math.Abs(la) <= 90 && Math.Abs(lo) <= 180)
            return new GeoPlace(s.Trim(), "", la, lo, null, null);
        return null;
    }

    [GeneratedRegex(@"^\s*(-?\d{1,2}(?:\.\d+)?)\s*,\s*(-?\d{1,3}(?:\.\d+)?)\s*$")] private static partial Regex CoordRegex();

    public static string OpenMeteoUrl(string name, string lang) =>
        "https://geocoding-api.open-meteo.com/v1/search?name=" + ToolHttp.Q(name) + "&count=10&language=" + lang + "&format=json";

    static async Task<GeoPlace?> OpenMeteoAsync(string name, ToolContext ctx, CancellationToken ct)
    {
        // The geocoder matches a place name only: "Paris, France" → search "Paris", prefer results in France.
        var comma = name.IndexOf(',');
        var head = comma > 0 ? name[..comma].Trim() : name;
        var hint = comma > 0 ? name[(comma + 1)..].Trim() : "";
        var json = await ToolHttp.GetStringAsync(ctx, OpenMeteoUrl(head, ToolText.Language(ctx.Culture)), ct).ConfigureAwait(false);
        return json is null ? null : ParseOpenMeteo(json, hint);
    }

    public static GeoPlace? ParseOpenMeteo(string json, string hint = "")
    {
        using var doc = JsonDocument.Parse(json);
        var all = new List<GeoPlace>();
        foreach (var r in doc.RootElement.Items("results"))
        {
            double la = r.Dbl("latitude"), lo = r.Dbl("longitude");
            if (!double.IsFinite(la) || !double.IsFinite(lo)) continue;
            var detail = string.Join(", ", new[] { r.Str("admin1"), r.Str("country") }.Where(x => !string.IsNullOrEmpty(x)));
            all.Add(new GeoPlace(r.Str("name") ?? "", detail, la, lo, r.Str("timezone"), r.Str("country_code")) { Lookup = "open-meteo" });
        }
        if (all.Count == 0) return null;
        if (hint.Length > 0)
        {
            var code = FindCountry(hint)?.Code ?? (hint.Length == 2 ? hint.ToUpperInvariant() : null);
            var best = all.FirstOrDefault(p => code is not null && string.Equals(p.CountryCode, code, StringComparison.OrdinalIgnoreCase))
                ?? all.FirstOrDefault(p => p.Detail.Contains(hint, StringComparison.OrdinalIgnoreCase));
            if (best is not null) return best;
        }
        return all[0];
    }

    // Nominatim's usage policy: at most one request per second, a real User-Agent, cache results.
    static readonly SemaphoreSlim NominatimGate = new(1, 1);
    static DateTimeOffset _lastNominatim = DateTimeOffset.MinValue;

    public static string NominatimUrl(string q, string lang, int limit) =>
        "https://nominatim.openstreetmap.org/search?format=jsonv2&addressdetails=1&limit=" + limit + "&accept-language=" + lang + "&q=" + ToolHttp.Q(q);

    /// <summary>Nominatim search results (cached; throttled to one request a second across the app).</summary>
    public static Task<List<NominatimPlace>?> NominatimAsync(string q, int limit, ToolContext ctx, CancellationToken ct) =>
        ToolCache.GetAsync("nom:" + limit + ":" + q.ToLowerInvariant(), TimeSpan.FromDays(1), async () =>
        {
            await NominatimGate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var wait = _lastNominatim + TimeSpan.FromSeconds(1.05) - DateTimeOffset.UtcNow;
                if (wait > TimeSpan.Zero) await Task.Delay(wait, ct).ConfigureAwait(false);
                try
                {
                    var json = await ToolHttp.GetStringAsync(ctx, NominatimUrl(q, ToolText.Language(ctx.Culture), limit), ct).ConfigureAwait(false);
                    return json is null ? null : ParseNominatim(json);
                }
                finally { _lastNominatim = DateTimeOffset.UtcNow; } // a second from the end of one request to the start of the next
            }
            finally { NominatimGate.Release(); }
        });

    static async Task<GeoPlace?> NominatimFirstAsync(string q, ToolContext ctx, CancellationToken ct)
    {
        var list = await NominatimAsync(q, 1, ctx, ct).ConfigureAwait(false);
        if (list is not { Count: > 0 }) return null;
        var p = list[0];
        return new GeoPlace(p.Name, p.Address, p.Latitude, p.Longitude, null, p.CountryCode) { Lookup = "nominatim" };
    }

    public sealed record NominatimPlace(string Name, string Address, double Latitude, double Longitude, string Type, string? CountryCode, long OsmId, string OsmType);

    public static List<NominatimPlace> ParseNominatim(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var list = new List<NominatimPlace>();
        foreach (var r in doc.RootElement.Items())
        {
            double la = r.Dbl("lat"), lo = r.Dbl("lon");
            if (!double.IsFinite(la) || !double.IsFinite(lo)) continue;
            var display = r.Str("display_name") ?? "";
            var name = r.Str("name");
            if (string.IsNullOrEmpty(name)) name = display.Split(',')[0];
            var type = (r.Str("addresstype") ?? r.Str("type") ?? "").Replace('_', ' ');
            long.TryParse(r.Str("osm_id"), out var id);
            list.Add(new NominatimPlace(name!, display, la, lo, type, r.Prop("address").Str("country_code")?.ToUpperInvariant(), id, r.Str("osm_type") ?? ""));
        }
        return list;
    }

    /// <summary>The place the user means for weather-like questions: the named one, or the home place from settings.</summary>
    public static async Task<GeoPlace?> PlaceOrHomeAsync(string? named, ToolContext ctx, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(named)) return await GeocodeAsync(named, ctx, ct).ConfigureAwait(false);
        var home = ctx.Settings.HomePlace?.Trim();
        return string.IsNullOrEmpty(home) ? null : await GeocodeAsync(home, ctx, ct).ConfigureAwait(false);
    }

    // ---------------------------------------------------------------- reading places out of questions

    [GeneratedRegex(@"\b(?:in|for|at|near|around|of)\s+(?<p>(?!(?:the\s+)?(?:morning|afternoon|evening|night|weekend|week|moment|future|past|summer|winter|spring|autumn|fall)\b)[\p{L}\p{M}][\p{L}\p{M}0-9 .,'’-]{0,60}?)\s*(?=$|[?!]|\.(?:\s|$)|\s+(?:today|tonight|tomorrow|now|right now|this|next|on|over|during|later|currently|at the moment|in the|for the|and|vs|versus|or|please|like|be|is|will|was|in \d)\b)", RegexOptions.IgnoreCase)]
    private static partial Regex PlaceAfterPreposition();

    static readonly HashSet<string> NotPlaces = new(StringComparer.OrdinalIgnoreCase)
    {
        "the", "a", "an", "me", "my area", "here", "my location", "my city", "the area", "the city", "town", "today", "tomorrow", "general", "celsius", "fahrenheit",
        "c", "f", "the world", "the moment", "detail", "details", "short", "english", "a week", "the week", "hours", "days", "the next few days",
    };

    /// <summary>The place in a bare forced input ("Paris tomorrow" → "Paris"); null when it's only time words ("tomorrow").</summary>
    public static string? ForcedPlace(string input)
    {
        var p = Regex.Replace(input, @"\b(?:today|tonight|tomorrow|now|right\s+now|this\s+(?:week|weekend|morning|afternoon|evening)|next\s+\w+|on\s+\w+day|the\s+day\s+after\s+tomorrow|forecast|weather|week)\b", " ", RegexOptions.IgnoreCase);
        p = Regex.Replace(p, @"\s+", " ").Trim(' ', ',', '.', '?');
        return p.Length >= 2 && p.Any(char.IsLetter) ? p : null;
    }

    /// <summary>"weather in Paris tomorrow" → "Paris". Null when no place is named.</summary>
    public static string? PlaceIn(string question)
    {
        if (question.Length > 500) return null; // a pasted page isn't "weather in X" (and the pattern is slow on long text)
        foreach (Match m in PlaceAfterPreposition().Matches(question))
        {
            var p = m.Groups["p"].Value.Trim().TrimEnd(',', '.', '\'', '’');
            if (p.EndsWith("'s", StringComparison.Ordinal)) p = p[..^2];
            if (p.Length < 2 || NotPlaces.Contains(p) || char.IsDigit(p[0])) continue;
            if (p.StartsWith("the next ", StringComparison.OrdinalIgnoreCase) || p.StartsWith("the coming", StringComparison.OrdinalIgnoreCase)) continue;
            return p;
        }
        return null;
    }
}
