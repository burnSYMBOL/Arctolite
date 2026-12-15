using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Arctolite.Core.Apps.AI.Tools;

// ==================================================================================================== location search

public sealed partial class PlaceTool : WebTool
{
    public override string Key => "place";
    public override string Name => "Location search";
    public override string Category => "Places";
    public override string Description => "Finds a place, address or landmark on OpenStreetMap (Nominatim): where it is, its coordinates, and the distance between two places.";
    public override string Example => "how far is Paris from Berlin";
    public override string? AsQuestion(string input) => input.Length == 0 ? null : Regex.Match(input, @"^(.+?)\s+(?:to|and|-|–)\s+(.+)$") is { Success: true } d ? $"distance between {d.Groups[1].Value} and {d.Groups[2].Value}" : "find the place " + input;
    public override string Busy => "Searching the map…";

    [GeneratedRegex(@"^(?:where\s+(?:is|are)\s+(?:the\s+)?(?<p>.+?)(?:\s+located)?|(?:gps\s+)?coordinates\s+(?:of|for)\s+(?<p>.+)|(?:latitude|lat)\s+(?:and|&|,)?\s*(?:longitude|long|lon)\s+(?:of|for)\s+(?<p>.+)|(?:find|show|locate)\s+(?<p>.+?)\s+on\s+(?:a|the)\s+map|(?:what\s+is\s+the\s+)?address\s+of\s+(?:the\s+)?(?<p>.+)|(?:find|look\s+up|search\s+for)\s+(?:the\s+)?(?:place|address|location)\s+(?<p>.+))$", RegexOptions.IgnoreCase)] private static partial Regex Where();
    [GeneratedRegex(@"^(?:how\s+far\s+is\s+(?:it\s+)?(?:from\s+)?(?<a>.+?)\s+(?:from|to)\s+(?<b>.+)|(?:what\s+is\s+the\s+)?distance\s+(?:between|from)\s+(?<a>.+?)\s+(?:and|to)\s+(?<b>.+))$", RegexOptions.IgnoreCase)] private static partial Regex Distance();
    [GeneratedRegex(@"\b(?:my|your|i|me|nearest|closest|near\s+me|around\s+here|wally|waldo|the\s+remote|the\s+bathroom|the\s+toilet|the\s+moon|the\s+sun|mars|jupiter|heaven|god|he|she|they|it|this|that)\b|\bearth\b", RegexOptions.IgnoreCase)] private static partial Regex NotAPlace();

    static string Clean(string q) => Regex.Replace(q.Trim().TrimEnd('?', '.', '!'), @"\s+", " ");

    public override double Match(string question)
    {
        var q = Clean(question);
        if (q.Length > 140) return 0;
        var d = Distance().Match(q);
        if (d.Success) return NotAPlace().IsMatch(d.Groups["a"].Value) || NotAPlace().IsMatch(d.Groups["b"].Value) ? 0 : 0.88;
        var w = Where().Match(q);
        if (!w.Success || NotAPlace().IsMatch(w.Groups["p"].Value)) return 0;
        return q.StartsWith("where", StringComparison.OrdinalIgnoreCase) ? 0.75 : 0.9;
    }

    public static double Km(double lat1, double lon1, double lat2, double lon2)
    {
        double R = 6371.0088, dLat = (lat2 - lat1) * Math.PI / 180, dLon = (lon2 - lon1) * Math.PI / 180;
        double a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) + Math.Cos(lat1 * Math.PI / 180) * Math.Cos(lat2 * Math.PI / 180) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return 2 * R * Math.Asin(Math.Min(1, Math.Sqrt(a)));
    }

    static string Osm(double lat, double lon) => $"https://www.openstreetmap.org/?mlat={I(lat, "0.#####")}&mlon={I(lon, "0.#####")}#map=12/{I(lat, "0.####")}/{I(lon, "0.####")}";

    public override async Task<ToolOutput?> RunAsync(string question, ToolContext ctx, CancellationToken ct)
    {
        var q = Clean(question);
        if (q.Length > 300) return null; // forced ("/place …") with long text: the patterns backtrack badly
        var d = Distance().Match(q);
        if (d.Success)
        {
            var a = await Places.GeocodeAsync(d.Groups["a"].Value, ctx, ct).ConfigureAwait(false);
            var b = await Places.GeocodeAsync(d.Groups["b"].Value, ctx, ct).ConfigureAwait(false);
            if (a is null || b is null) return null;
            double km = Km(a.Latitude, a.Longitude, b.Latitude, b.Longitude);
            var text = $"Straight-line (great-circle) distance from {a.Label} to {b.Label}: {km:#,0} km ({km / 1.609344:#,0} miles). Road distance is longer.";
            var md = $"**{km:#,0} km** ({km / 1.609344:#,0} mi) as the crow flies\n\n{a.Label} → {b.Label}\n\nRoad or rail distance is longer.";
            return Source("Distance", text, md, $"https://www.openstreetmap.org/directions?route={I(a.Latitude)}%2C{I(a.Longitude)}%3B{I(b.Latitude)}%2C{I(b.Longitude)}");
        }
        var w = Where().Match(q);
        if (!w.Success) return null;
        var list = await Places.NominatimAsync(w.Groups["p"].Value, 3, ctx, ct).ConfigureAwait(false);
        return list is { Count: > 0 } ? Build(list) : null;
    }

    public ToolOutput Build(List<Places.NominatimPlace> list)
    {
        var p = list[0];
        var text = new StringBuilder($"{p.Name} ({p.Type}): {p.Address}. Coordinates {I(p.Latitude, "0.#####")}, {I(p.Longitude, "0.#####")}.");
        if (list.Count > 1) text.Append(" Other matches: " + string.Join("; ", list.Skip(1).Select(x => x.Address)) + ".");
        var md = $"📍 **{p.Name}**{(p.Type.Length > 0 ? " · " + p.Type : "")}\n\n{p.Address}\n\n`{I(p.Latitude, "0.#####")}, {I(p.Longitude, "0.#####")}`\n\n© OpenStreetMap contributors";
        return Source(p.Name + " — map", text.ToString(), md, Osm(p.Latitude, p.Longitude));
    }
}

// ==================================================================================================== countries

public sealed partial class CountryTool : WebTool
{
    public override string Key => "country";
    public override string Name => "Country facts";
    public override string Category => "Places";
    public override string Description => "Capital, population, area, languages, currency, calling code, leaders and more about a country (Wikidata).";
    public override string Example => "what currency does Japan use";
    public override string? AsQuestion(string input) => input.Length == 0 ? null : "facts about " + input;
    public override string Busy => "Looking up the country…";

    [GeneratedRegex(@"\b(?:capital|population|currency|currencies|languages?|spoken|area|size|how\s+big|calling\s+code|dialing\s+code|dial(?:l)?ing\s+code|country\s+code|phone\s+code|continent|demonym|people\s+called|drive\s+on|driving\s+side|top-level\s+domain|tld|facts?\s+about|info(?:rmation)?\s+(?:about|on)|president|prime\s+minister|head\s+of\s+(?:state|government)|leader|king|queen|monarch)\b", RegexOptions.IgnoreCase)] private static partial Regex Facts();

    public override double Match(string question)
    {
        if (question.Length > 160 || Places.FindCountry(question) is null || Explaining.IsMatch(question)) return 0;
        return Facts().IsMatch(question) ? 0.9 : 0;
    }

    /// <summary>One SPARQL query on the Wikidata Query Service (keyless) for a country by its ISO code.</summary>
    public static string Url(string code)
    {
        var q = "SELECT ?countryLabel ?capitalLabel ?population ?area ?currencyLabel ?currencyCode ?languageLabel ?callingCode ?tldLabel ?continentLabel ?drivingSideLabel ?headOfStateLabel ?headOfGovLabel ?demonym ?country WHERE { " +
            $"?country wdt:P297 \"{code.ToUpperInvariant()}\". " +
            "OPTIONAL { ?country wdt:P36 ?capital. } OPTIONAL { ?country wdt:P1082 ?population. } OPTIONAL { ?country wdt:P2046 ?area. } " +
            "OPTIONAL { ?country wdt:P38 ?currency. OPTIONAL { ?currency wdt:P498 ?currencyCode. } } OPTIONAL { ?country wdt:P37 ?language. } " +
            "OPTIONAL { ?country wdt:P474 ?callingCode. } OPTIONAL { ?country wdt:P78 ?tld. } OPTIONAL { ?country wdt:P30 ?continent. } " +
            "OPTIONAL { ?country wdt:P1622 ?drivingSide. } OPTIONAL { ?country wdt:P35 ?headOfState. } OPTIONAL { ?country wdt:P6 ?headOfGov. } " +
            "OPTIONAL { ?country wdt:P1549 ?demonym. FILTER(LANG(?demonym) = \"en\") } " +
            "SERVICE wikibase:label { bd:serviceParam wikibase:language \"en\". } } LIMIT 300";
        return "https://query.wikidata.org/sparql?format=json&query=" + Uri.EscapeDataString(q);
    }

    public override async Task<ToolOutput?> RunAsync(string question, ToolContext ctx, CancellationToken ct)
    {
        if (Places.FindCountry(question) is not { } c) return null;
        var json = await ToolCache.GetAsync("country:" + c.Code, TimeSpan.FromDays(7), () => ToolHttp.GetStringAsync(ctx, Url(c.Code), ct, "application/sparql-results+json")).ConfigureAwait(false);
        return json is null ? null : Build(json, c.Code);
    }

    public ToolOutput? Build(string json, string code)
    {
        using var doc = JsonDocument.Parse(json);
        var rows = doc.RootElement.Prop("results").Items("bindings").ToList();
        if (rows.Count == 0) return null;
        List<string> All(string k) => rows.Select(r => r.Prop(k).Str("value")).Where(v => !string.IsNullOrEmpty(v) && !v!.StartsWith("http", StringComparison.Ordinal) && !Regex.IsMatch(v, @"^Q\d+$")).Select(v => v!).Distinct().ToList();
        double Max(string k) => rows.Select(r => double.TryParse(r.Prop(k).Str("value"), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : double.NaN).Where(double.IsFinite).DefaultIfEmpty(double.NaN).Max();
        var name = All("countryLabel").FirstOrDefault() ?? Places.CountryName(code);
        double pop = Max("population"), area = Max("area");
        var currencies = rows.Select(r => (Name: r.Prop("currencyLabel").Str("value"), Code: r.Prop("currencyCode").Str("value"))).Where(x => x.Name is not null).Distinct()
            .Select(x => x.Code is null ? x.Name! : $"{x.Name} ({x.Code})").Distinct().ToList();
        var facts = new List<(string, string)>
        {
            ("Capital", string.Join(", ", All("capitalLabel"))), ("Population", double.IsFinite(pop) ? pop.ToString("#,0", CultureInfo.InvariantCulture) : ""),
            ("Area", double.IsFinite(area) ? $"{area:#,0} km² ({area / 2.589988:#,0} sq mi)" : ""), ("Continent", string.Join(", ", All("continentLabel"))),
            ("Official languages", string.Join(", ", All("languageLabel").Take(8))), ("Currency", string.Join(", ", currencies)),
            ("Head of state", string.Join(", ", All("headOfStateLabel"))), ("Head of government", string.Join(", ", All("headOfGovLabel"))),
            ("Calling code", string.Join(", ", All("callingCode"))), ("Internet domain", string.Join(", ", All("tldLabel"))),
            ("Drives on the", string.Join(", ", All("drivingSideLabel")).Replace("left-hand traffic", "left").Replace("right-hand traffic", "right")),
            ("People", string.Join(", ", All("demonym").Take(2))),
        };
        facts.RemoveAll(x => string.IsNullOrWhiteSpace(x.Item2));
        var flag = string.Concat(code.ToUpperInvariant().Select(ch => char.ConvertFromUtf32(0x1F1E6 + ch - 'A')));
        var entity = rows[0].Prop("country").Str("value") ?? "https://www.wikidata.org/";
        var md = $"{flag} **{name}**\n\n" + ToolText.Table(facts, "", "") + "\n\nData: Wikidata (figures can lag official statistics)";
        return Source(name + " — country facts", $"{name}:\n" + ToolText.Lines(facts), md, entity.Replace("http://", "https://"));
    }
}

// ==================================================================================================== public holidays

public sealed partial class HolidayTool : WebTool
{
    public override string Key => "holiday";
    public override string Name => "Public holidays";
    public override string Category => "Time";
    public override string Description => "Public holidays of a country for a year, the next ones, and whether a day is a holiday (Nager.Date).";
    public override string Example => "public holidays in Germany 2027";
    public override string? AsQuestion(string input) => input.Length == 0 ? "public holidays" : Regex.IsMatch(input, @"^\d{4}$") ? "public holidays " + input : "public holidays in " + input;
    public override string Busy => "Checking the holidays…";

    [GeneratedRegex(@"\b(?:public|bank|national|federal|official|statutory)\s+holidays?\b|\bholidays?\s+in\s+(?:the\s+)?[A-Z\p{Lu}]|\bis\s+(?:it\s+|today|tomorrow|monday|friday|.{3,30}?)\s*(?:a\s+)?(?:public\s+|bank\s+|national\s+)?holiday\b|\bnext\s+(?:public\s+|bank\s+|long\s+)?(?:holiday|long\s+weekend)\b|\blong\s+weekends?\s+in\b", RegexOptions.IgnoreCase)] private static partial Regex Words();
    [GeneratedRegex(@"\b(?:holiday\s+(?:ideas|destinations|packages|deals|gifts?|cards?|season\s+recipes)|summer\s+holiday|holiday\s+inn|vacation)\b", RegexOptions.IgnoreCase)] private static partial Regex NotThis();

    public override double Match(string question) =>
        question.Length < 160 && Words().IsMatch(question) && !NotThis().IsMatch(question) && !Explaining.IsMatch(question) ? 0.92 : 0;

    static string CountryFor(string question, string culture)
    {
        if (Places.FindCountry(question) is { } c) return c.Code;
        try { var region = new RegionInfo(culture); return region.TwoLetterISORegionName; } catch (ArgumentException) { return "US"; }
    }

    public override async Task<ToolOutput?> RunAsync(string question, ToolContext ctx, CancellationToken ct)
    {
        var code = CountryFor(question, ctx.Culture);
        int year = Regex.Match(question, @"\b(19[5-9]\d|20\d\d|21\d\d)\b") is { Success: true } y ? int.Parse(y.Value, CultureInfo.InvariantCulture) : ctx.Now.Year;
        var today = ctx.Now.Date;
        bool upcoming = !Regex.IsMatch(question, @"\b(19[5-9]\d|20\d\d|21\d\d)\b");
        var json = await ToolCache.GetAsync($"hol:{code}:{year}", TimeSpan.FromDays(1), () => ToolHttp.GetStringAsync(ctx, $"https://date.nager.at/api/v3/PublicHolidays/{year}/{code}", ct)).ConfigureAwait(false);
        if (json is null) return null;
        var list = Parse(json);
        if (upcoming && list.Count(h => h.Date >= today) < 3)
        {
            var next = await ToolCache.GetAsync($"hol:{code}:{year + 1}", TimeSpan.FromDays(1), () => ToolHttp.GetStringAsync(ctx, $"https://date.nager.at/api/v3/PublicHolidays/{year + 1}/{code}", ct)).ConfigureAwait(false);
            if (next is not null) list.AddRange(Parse(next));
        }
        DateTime? asked = null;
        var isQ = Regex.Match(question, @"\bis\s+(.+?)\s+(?:a\s+)?(?:public\s+|bank\s+|national\s+)?holiday", RegexOptions.IgnoreCase);
        if (isQ.Success) asked = DateWords.Parse(Regex.Replace(isQ.Groups[1].Value, @"^(?:it|there)\s*", "", RegexOptions.IgnoreCase) is { Length: > 0 } w ? w : "today", today, ctx.Culture);
        if (isQ.Success && asked is null && Regex.IsMatch(isQ.Groups[1].Value, @"^it$", RegexOptions.IgnoreCase)) asked = today;
        return Build(list, code, year, today, upcoming, asked);
    }

    public sealed record Holiday(DateTime Date, string Name, string LocalName, bool Global);

    public static List<Holiday> Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var list = new List<Holiday>();
        foreach (var h in doc.RootElement.Items())
            if (DateTime.TryParse(h.Str("date"), CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
                list.Add(new Holiday(d, h.Str("name") ?? "", h.Str("localName") ?? "", h.Str("global") != "false"));
        return list;
    }

    public ToolOutput? Build(List<Holiday> all, string code, int year, DateTime today, bool upcoming, DateTime? asked)
    {
        if (all.Count == 0) return null;
        var country = Places.CountryName(code);
        var sb = new StringBuilder();
        var md = new StringBuilder();
        if (asked is { } day)
        {
            var hit = all.Where(h => h.Date == day.Date).ToList();
            var verdict = hit.Count > 0 ? $"Yes — {day:dddd d MMMM yyyy} is {string.Join(" / ", hit.Select(h => h.Name))} in {country}{(hit.All(h => h.Global) ? "" : " (in some regions)")}."
                : $"No — {day:dddd d MMMM yyyy} isn't a public holiday in {country}.";
            sb.Append(verdict).Append('\n');
            md.Append("**").Append(verdict).Append("**\n\n");
        }
        var shown = upcoming ? all.Where(h => h.Date >= today).OrderBy(h => h.Date).Take(10).ToList() : all.Where(h => h.Date.Year == year).OrderBy(h => h.Date).ToList();
        var title = upcoming ? $"Upcoming public holidays in {country}" : $"Public holidays in {country}, {year}";
        sb.Append(title).Append(":\n");
        md.Append($"**{title}**\n\n| Date | Holiday |\n|---|---|\n");
        foreach (var h in shown.DistinctBy(h => (h.Date, h.Name)))
        {
            var regional = h.Global ? "" : " (regional)";
            var local = h.LocalName.Length > 0 && h.LocalName != h.Name ? $" ({h.LocalName})" : "";
            sb.Append($"{h.Date:ddd d MMM yyyy}: {h.Name}{local}{regional}\n");
            md.Append($"| {h.Date:ddd d MMM yyyy} | {ToolText.Cell(h.Name + local + regional)} |\n");
        }
        md.Append("\nData: Nager.Date");
        return Source(title, sb.ToString(), md.ToString(), $"https://date.nager.at/PublicHoliday/Country/{code}/{year}");
    }
}

// ==================================================================================================== economic data

public sealed partial class EconomyTool : WebTool
{
    public override string Key => "econ";
    public override string Name => "Economic data";
    public override string Category => "Data";
    public override string Description => "Latest official figures: US series from FRED (unemployment, inflation, GDP, interest rates…) and any country's from the World Bank.";
    public override string Example => "US unemployment rate";
    public override string? AsQuestion(string input) => input.Length == 0 ? null : "latest " + (Places.FindCountry(input) is null ? "US " : "") + input;
    public override string Busy => "Fetching economic data…";

    public sealed record Series(string Id, string Name, string Unit, bool YearOverYear = false);

    // FRED (US) series by topic.
    static readonly (Regex Pattern, Series Series)[] Fred =
    {
        (new(@"\bunemployment|jobless\s+rate\b", RegexOptions.IgnoreCase), new("UNRATE", "Unemployment rate", "%")),
        (new(@"\b(?:inflation|cpi|consumer\s+price)", RegexOptions.IgnoreCase), new("CPIAUCSL", "Inflation (CPI, year over year)", "%", true)),
        (new(@"\bcore\s+inflation|core\s+cpi\b", RegexOptions.IgnoreCase), new("CPILFESL", "Core inflation (CPI less food and energy, year over year)", "%", true)),
        (new(@"\breal\s+gdp\b", RegexOptions.IgnoreCase), new("GDPC1", "Real GDP (chained 2017 dollars, annual rate)", "billion $")),
        (new(@"\bgdp\b|gross\s+domestic\s+product", RegexOptions.IgnoreCase), new("GDP", "GDP (nominal, seasonally adjusted annual rate)", "billion $")),
        (new(@"\bfed(?:eral)?\s+funds|\bfed\s+rate|\binterest\s+rates?\b|\bfed\s+interest", RegexOptions.IgnoreCase), new("FEDFUNDS", "Effective federal funds rate", "%")),
        (new(@"\b(?:10|ten)[-\s]?year\s+(?:treasury|bond|yield|note)", RegexOptions.IgnoreCase), new("DGS10", "10-year Treasury yield", "%")),
        (new(@"\bmortgage\s+rates?\b", RegexOptions.IgnoreCase), new("MORTGAGE30US", "30-year fixed mortgage rate", "%")),
        (new(@"\b(?:nonfarm\s+)?payrolls?|jobs\s+report\b", RegexOptions.IgnoreCase), new("PAYEMS", "Nonfarm payroll employment", "thousand")),
        (new(@"\bnational\s+debt|federal\s+debt\b", RegexOptions.IgnoreCase), new("GFDEBTN", "Federal debt, total public", "million $")),
        (new(@"\bmedian\s+(?:household\s+)?income\b", RegexOptions.IgnoreCase), new("MEHOINUSA672N", "Real median household income", "$")),
    };

    // World Bank indicators by topic.
    static readonly (Regex Pattern, Series Series)[] WorldBank =
    {
        (new(@"\bgdp\s+per\s+(?:capita|person|head)\b", RegexOptions.IgnoreCase), new("NY.GDP.PCAP.CD", "GDP per capita (current US$)", "$")),
        (new(@"\bgdp\s+growth|economic\s+growth\b", RegexOptions.IgnoreCase), new("NY.GDP.MKTP.KD.ZG", "GDP growth (annual)", "%")),
        (new(@"\bgdp\b|gross\s+domestic\s+product|size\s+of\s+(?:the\s+)?economy", RegexOptions.IgnoreCase), new("NY.GDP.MKTP.CD", "GDP (current US$)", "$")),
        (new(@"\binflation|cpi\b", RegexOptions.IgnoreCase), new("FP.CPI.TOTL.ZG", "Inflation, consumer prices (annual)", "%")),
        (new(@"\bunemployment|jobless", RegexOptions.IgnoreCase), new("SL.UEM.TOTL.ZS", "Unemployment (% of labour force, ILO estimate)", "%")),
        (new(@"\blife\s+expectancy\b", RegexOptions.IgnoreCase), new("SP.DYN.LE00.IN", "Life expectancy at birth", "years")),
        (new(@"\bpopulation\s+growth\b", RegexOptions.IgnoreCase), new("SP.POP.GROW", "Population growth (annual)", "%")),
        (new(@"\bco2|carbon\s+emissions\b", RegexOptions.IgnoreCase), new("EN.GHG.CO2.PC.CE.AR5", "CO₂ emissions per person", "t CO₂e")),
        (new(@"\bexports?\b", RegexOptions.IgnoreCase), new("NE.EXP.GNFS.ZS", "Exports of goods and services (% of GDP)", "%")),
        (new(@"\bdebt\b", RegexOptions.IgnoreCase), new("GC.DOD.TOTL.GD.ZS", "Central government debt (% of GDP)", "%")),
        (new(@"\bliteracy\b", RegexOptions.IgnoreCase), new("SE.ADT.LITR.ZS", "Adult literacy rate", "%")),
        (new(@"\binternet\s+users?\b", RegexOptions.IgnoreCase), new("IT.NET.USER.ZS", "Internet users (% of population)", "%")),
    };

    [GeneratedRegex(@"\b(?:rate|figure|data|level|number|latest|current|today|now|what\s+is|what's|how\s+(?:high|much|big)|statistics?|stats|of|in|for)\b", RegexOptions.IgnoreCase)] private static partial Regex Ask();

    static bool IsUs(string q, (string Code, string Name)? c) => c?.Code == "US" || c is null && Regex.IsMatch(q, @"\b(?:fed|federal|treasury|nonfarm|payrolls?|american|u\.?s\.?)\b", RegexOptions.IgnoreCase);

    (string Source, Series Series, string Country)? Pick(string q)
    {
        var c = Places.FindCountry(q);
        if (IsUs(q, c) || c is null && Regex.IsMatch(q, @"\b(?:fed(?:eral)?\s+funds|mortgage\s+rates?|treasury|payrolls?)\b", RegexOptions.IgnoreCase))
        {
            foreach (var (p, s) in Fred)
                if (p.IsMatch(q) && !(s.Id == "GDP" && Regex.IsMatch(q, @"per\s+(?:capita|person|head)|growth", RegexOptions.IgnoreCase))) return ("fred", s, "US");
        }
        if (c is { } cc)
            foreach (var (p, s) in WorldBank)
                if (p.IsMatch(q)) return ("wb", s, cc.Code);
        return null;
    }

    public override double Match(string question)
    {
        if (question.Length > 160 || Explaining.IsMatch(question) || Regex.IsMatch(question, @"\b(?:define|meaning|explain|what\s+is\s+(?:a|an)\b|causes?|effects?|history)\b", RegexOptions.IgnoreCase)) return 0;
        return Pick(question) is not null && Ask().IsMatch(question) ? 0.88 : 0;
    }

    public override async Task<ToolOutput?> RunAsync(string question, ToolContext ctx, CancellationToken ct)
    {
        if (Pick(question) is not { } p) return null;
        if (p.Source == "fred")
        {
            var csv = await ToolCache.GetAsync("fred:" + p.Series.Id, TimeSpan.FromHours(6), () => ToolHttp.GetStringAsync(ctx, "https://fred.stlouisfed.org/graph/fredgraph.csv?id=" + p.Series.Id, ct, "text/csv")).ConfigureAwait(false);
            return csv is null ? null : BuildFred(csv, p.Series);
        }
        var json = await ToolCache.GetAsync($"wb:{p.Country}:{p.Series.Id}", TimeSpan.FromHours(12), () => ToolHttp.GetStringAsync(ctx, $"https://api.worldbank.org/v2/country/{p.Country}/indicator/{p.Series.Id}?format=json&mrnev=6&per_page=6", ct)).ConfigureAwait(false);
        return json is null ? null : BuildWorldBank(json, p.Series, p.Country);
    }

    public static List<(DateTime Date, double Value)> ParseFred(string csv)
    {
        var list = new List<(DateTime, double)>();
        foreach (var line in csv.Split('\n').Skip(1))
        {
            var parts = line.Trim().Split(',');
            if (parts.Length >= 2 && DateTime.TryParse(parts[0], CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var v))
                list.Add((d, v));
        }
        return list;
    }

    public ToolOutput? BuildFred(string csv, Series s)
    {
        var obs = ParseFred(csv);
        if (obs.Count == 0) return null;
        var points = new List<(DateTime Date, double Value)>();
        if (s.YearOverYear)
        {
            for (int i = 12; i < obs.Count; i++)
                if (obs[i - 12].Value > 0 && obs[i].Date.Year == obs[i - 12].Date.Year + 1) points.Add((obs[i].Date, (obs[i].Value / obs[i - 12].Value - 1) * 100));
        }
        else points = obs;
        if (points.Count == 0) return null;
        var recent = points.TakeLast(6).Reverse().ToList();
        string F((DateTime Date, double Value) p) => s.Unit == "%" ? $"{p.Value:0.0#}%" : $"{p.Value.ToString("#,0.#", CultureInfo.InvariantCulture)} {s.Unit}";
        string D(DateTime d) => s.Id switch
        {
            "GDP" or "GDPC1" or "GFDEBTN" => $"Q{(d.Month - 1) / 3 + 1} {d.Year}",
            "DGS10" or "MORTGAGE30US" => d.ToString("d MMM yyyy", CultureInfo.InvariantCulture),
            var id when id.StartsWith("MEHO", StringComparison.Ordinal) => d.Year.ToString(CultureInfo.InvariantCulture),
            _ => d.ToString("MMMM yyyy", CultureInfo.InvariantCulture),
        };
        var latest = recent[0];
        var text = $"United States — {s.Name}: {F(latest)} ({D(latest.Date)}). Earlier: " + string.Join("; ", recent.Skip(1).Select(p => $"{D(p.Date)} {F(p)}")) + ". Source: FRED, Federal Reserve Bank of St. Louis.";
        var md = $"**{s.Name}** (US)\n\n**{F(latest)}** — {D(latest.Date)}\n\n| Period | Value |\n|---|---|\n" + string.Join("\n", recent.Select(p => $"| {D(p.Date)} | {F(p)} |")) + "\n\nSource: FRED (St. Louis Fed)";
        return Source(s.Name + " (US)", text, md, "https://fred.stlouisfed.org/series/" + s.Id);
    }

    public ToolOutput? BuildWorldBank(string json, Series s, string code)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() < 2) return null;
        var rows = doc.RootElement[1].Items().Select(e => (Year: e.Str("date") ?? "", Value: e.Dbl("value"), Country: e.Prop("country").Str("value") ?? Places.CountryName(code)))
            .Where(r => double.IsFinite(r.Value)).ToList();
        if (rows.Count == 0) return null;
        string F(double v) => s.Unit switch
        {
            "%" => $"{v:0.0#}%",
            "$" when v >= 1e12 => $"${v / 1e12:0.00} trillion",
            "$" when v >= 1e9 => $"${v / 1e9:0.0} billion",
            "$" => $"${v.ToString("#,0", CultureInfo.InvariantCulture)}",
            _ => $"{v.ToString("#,0.#", CultureInfo.InvariantCulture)} {s.Unit}",
        };
        var country = rows[0].Country;
        var text = $"{country} — {s.Name}: {F(rows[0].Value)} ({rows[0].Year}). Earlier: " + string.Join("; ", rows.Skip(1).Select(r => $"{r.Year} {F(r.Value)}")) + ". Source: World Bank.";
        var md = $"**{s.Name}** — {country}\n\n**{F(rows[0].Value)}** ({rows[0].Year})\n\n| Year | Value |\n|---|---|\n" + string.Join("\n", rows.Select(r => $"| {r.Year} | {F(r.Value)} |")) + "\n\nSource: World Bank Open Data";
        return Source($"{s.Name} — {country}", text, md, $"https://data.worldbank.org/indicator/{s.Id}?locations={code}");
    }
}

// ==================================================================================================== market quotes (optional)

public sealed partial class StockTool : WebTool
{
    public override string Key => "stocks";
    public override string Name => "Market quotes";
    public override string Category => "Money";
    public override string Description => "Delayed stock and index quotes from Yahoo Finance's public chart data (no key). Information only, not investment advice. Off until you turn it on.";
    public override string Example => "stock price of AAPL";
    public override string? AsQuestion(string input) => input.Length == 0 ? null : Regex.IsMatch(input, @"^\^?[A-Za-z]{1,5}(?:[.-][A-Za-z]{1,3})?$") ? "$" + input.ToUpperInvariant() : "stock price of " + input;
    public override string Busy => "Getting the quote…";
    public override bool OnByDefault => false;

    static readonly Dictionary<string, string> Companies = new(StringComparer.OrdinalIgnoreCase)
    {
        ["apple"] = "AAPL", ["microsoft"] = "MSFT", ["google"] = "GOOGL", ["alphabet"] = "GOOGL", ["amazon"] = "AMZN", ["tesla"] = "TSLA", ["nvidia"] = "NVDA", ["meta"] = "META",
        ["facebook"] = "META", ["netflix"] = "NFLX", ["intel"] = "INTC", ["amd"] = "AMD", ["ibm"] = "IBM", ["disney"] = "DIS", ["coca-cola"] = "KO", ["coca cola"] = "KO", ["pepsi"] = "PEP",
        ["walmart"] = "WMT", ["boeing"] = "BA", ["nike"] = "NKE", ["mcdonald's"] = "MCD", ["mcdonalds"] = "MCD", ["starbucks"] = "SBUX", ["visa"] = "V", ["mastercard"] = "MA",
        ["jpmorgan"] = "JPM", ["berkshire"] = "BRK-B", ["oracle"] = "ORCL", ["salesforce"] = "CRM", ["adobe"] = "ADBE", ["paypal"] = "PYPL", ["uber"] = "UBER", ["spotify"] = "SPOT",
        ["s&p 500"] = "^GSPC", ["s&p"] = "^GSPC", ["sp500"] = "^GSPC", ["dow jones"] = "^DJI", ["dow"] = "^DJI", ["nasdaq"] = "^IXIC", ["ftse"] = "^FTSE", ["ftse 100"] = "^FTSE",
        ["dax"] = "^GDAXI", ["nikkei"] = "^N225", ["bitcoin"] = "BTC-USD", ["ethereum"] = "ETH-USD",
    };

    [GeneratedRegex(@"\b(?:stock|stocks|share|shares|quote|ticker|trading\s+at|market\s+price|stock\s+market|index)\b", RegexOptions.IgnoreCase)] private static partial Regex Words();
    [GeneratedRegex(@"\$(?<t>[A-Z]{1,5}(?:[.-][A-Z]{1,2})?)\b|\b(?<t>[A-Z]{1,5})\b(?=\s+(?:stock|share|shares|quote|price|ticker))|(?:quote|ticker|price\s+of|stock\s+price\s+(?:of|for)|share\s+price\s+(?:of|for))\s+(?<t>[A-Z]{1,5})\b")] private static partial Regex Ticker();
    [GeneratedRegex(@"(?:(?:stock|share)\s+price\s+(?:of|for)|quote\s+(?:of|for)|how\s+is|how's)\s+(?<n>[\p{L}][\p{L}0-9 .&'-]{1,40}?)(?:\s+(?:stock|shares?|doing|today|now))?$|^(?<n>[\p{L}][\p{L}0-9 .&'-]{1,40}?)\s+(?:stock|share)\s+price(?:\s+today|\s+now)?$", RegexOptions.IgnoreCase)] private static partial Regex CompanyName();

    /// <summary>The symbol for a known company / index, or a ticker typed as one ($TSLA, "AAPL stock").</summary>
    public static string? Symbol(string q)
    {
        foreach (var (name, sym) in Companies.OrderByDescending(k => k.Key.Length))
            if (Regex.IsMatch(q, @"(?<![\w])" + Regex.Escape(name) + @"(?![\w])", RegexOptions.IgnoreCase)) return sym;
        var m = Ticker().Match(q);
        return m.Success ? m.Groups["t"].Value : null;
    }

    public override double Match(string question)
    {
        if (question.Length > 120 || Explaining.IsMatch(question) || Regex.IsMatch(question, @"\b(?:should\s+i|buy|sell|invest|predict|forecast|will)\b", RegexOptions.IgnoreCase)) return 0;
        if (Regex.IsMatch(question, @"\$[A-Z]{1,5}\b")) return 0.9;
        if (!Words().IsMatch(question)) return 0;
        return Symbol(question) is not null ? 0.9 : CompanyName().IsMatch(question.Trim().TrimEnd('?', '.')) ? 0.8 : 0;
    }

    static readonly string[] Hosts = { "query1.finance.yahoo.com", "query2.finance.yahoo.com" };

    public static string ChartUrl(string host, string symbol) => $"https://{host}/v8/finance/chart/{Uri.EscapeDataString(symbol)}?range=5d&interval=1d";

    /// <summary>Yahoo's answer from the first host that gives one; null on any failure (429/401 back the host off).</summary>
    static async Task<string?> GetAsync(ToolContext ctx, Func<string, string> url, CancellationToken ct)
    {
        foreach (var host in Hosts)
        {
            if (ToolHttp.CoolingDown(host, DateTimeOffset.UtcNow)) continue;
            try
            {
                var body = await ToolHttp.GetStringAsync(ctx, url(host), ct).ConfigureAwait(false);
                if (body is not null) return body;
            }
            catch (ToolBackoffException) { }
            catch (HttpRequestException ex) when (!ct.IsCancellationRequested)
            {
                if (ex.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) ToolHttp.BackOff(host, TimeSpan.FromMinutes(10));
            }
        }
        return null;
    }

    public override async Task<ToolOutput?> RunAsync(string question, ToolContext ctx, CancellationToken ct)
    {
        try
        {
            var sym = Symbol(question);
            if (sym is null && CompanyName().Match(question.Trim().TrimEnd('?', '.')) is { Success: true } n)
            {
                var search = await ToolCache.GetAsync("ysearch:" + n.Groups["n"].Value.ToLowerInvariant(), TimeSpan.FromDays(1),
                    () => GetAsync(ctx, h => $"https://{h}/v1/finance/search?quotesCount=3&newsCount=0&q={ToolHttp.Q(n.Groups["n"].Value)}", ct)).ConfigureAwait(false);
                sym = search is null ? null : SymbolFromSearch(search);
            }
            if (sym is null) return null;
            var json = await GetAsync(ctx, h => ChartUrl(h, sym), ct).ConfigureAwait(false);
            return json is null ? null : Build(json);
        }
        catch (Exception ex) when (ex is JsonException or HttpRequestException && !ct.IsCancellationRequested) { return null; }
    }

    /// <summary>The first equity, ETF, index or crypto symbol in a search answer.</summary>
    public static string? SymbolFromSearch(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Items("quotes").Where(q => q.Str("quoteType") is "EQUITY" or "ETF" or "INDEX" or "CRYPTOCURRENCY" or "MUTUALFUND").Select(q => q.Str("symbol")).FirstOrDefault(s => s is not null);
    }

    public ToolOutput? Build(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var result = doc.RootElement.Prop("chart").Items("result").FirstOrDefault();
        var meta = result.Prop("meta");
        var sym = meta.Str("symbol");
        double price = meta.Dbl("regularMarketPrice");
        if (sym is null || !double.IsFinite(price)) return null;
        var currency = meta.Str("currency") ?? "";
        // The day's change: Yahoo's own figure, else against the previous close, else the last two daily closes.
        double change = meta.Dbl("regularMarketChangePercent");
        double prev = meta.Dbl("previousClose");
        if (!double.IsFinite(prev))
        {
            var closes = result.Prop("indicators").Items("quote").FirstOrDefault().Items("close").Where(c => c.ValueKind == JsonValueKind.Number).Select(c => c.GetDouble()).ToList();
            if (closes.Count >= 2) prev = closes[^2];
        }
        if (!double.IsFinite(change) && double.IsFinite(prev) && prev > 0) change = (price - prev) / prev * 100;
        var time = double.IsFinite(meta.Dbl("regularMarketTime")) ? DateTimeOffset.FromUnixTimeSeconds((long)meta.Dbl("regularMarketTime")) : (DateTimeOffset?)null;
        var offset = TimeSpan.FromSeconds(double.IsFinite(meta.Dbl("gmtoffset")) ? meta.Dbl("gmtoffset") : 0);
        string P(double v) => double.IsFinite(v) ? v.ToString(v < 1 ? "#,0.0000" : "#,0.00", CultureInfo.InvariantCulture) : "";
        var name = meta.Str("longName") ?? meta.Str("shortName") ?? sym;
        var rows = new List<(string, string)>
        {
            ("Price", $"{P(price)} {currency}".Trim()), ("Change", double.IsFinite(change) ? $"{(change >= 0 ? "+" : "")}{change:0.00}% today" : ""),
            ("Previous close", P(prev)), ("Day range", double.IsFinite(meta.Dbl("regularMarketDayLow")) ? $"{P(meta.Dbl("regularMarketDayLow"))}–{P(meta.Dbl("regularMarketDayHigh"))}" : ""),
            ("52-week range", double.IsFinite(meta.Dbl("fiftyTwoWeekLow")) ? $"{P(meta.Dbl("fiftyTwoWeekLow"))}–{P(meta.Dbl("fiftyTwoWeekHigh"))}" : ""),
            ("Volume", double.IsFinite(meta.Dbl("regularMarketVolume")) ? meta.Dbl("regularMarketVolume").ToString("#,0", CultureInfo.InvariantCulture) : ""),
            ("Exchange", meta.Str("fullExchangeName") ?? meta.Str("exchangeName") ?? ""),
            ("As of", time is { } t ? (t.ToOffset(offset)).ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture) + $" exchange time ({meta.Str("timezone")}), delayed" : ""),
        };
        rows.RemoveAll(r => r.Item2.Length == 0);
        var md = $"**{name}** ({sym}) {P(price)} {currency}" + (double.IsFinite(change) ? $" ({(change >= 0 ? "▲ +" : "▼ ")}{change:0.00}%)" : "") + "\n\n" + ToolText.Table(rows, "", "")
            + "\n\nDelayed quote (Yahoo Finance). For information only — not investment advice.";
        return Instant($"{sym} quote", $"{name} ({sym}): " + ToolText.Lines(rows) + "\n(delayed quote; not investment advice)", md, $"https://finance.yahoo.com/quote/{Uri.EscapeDataString(sym)}");
    }
}

// ==================================================================================================== IP lookup (optional)

public sealed partial class IpTool : WebTool
{
    public override string Key => "ip";
    public override string Name => "IP address lookup";
    public override string Category => "Developer";
    public override string Description => "Your public IP address (ipify) and where an IP address is registered (ipwho.is). Off until you turn it on, since it tells those services your address.";
    public override string Example => "what is my ip";
    public override string Busy => "Looking up the IP address…";
    public override bool OnByDefault => false;

    [GeneratedRegex(@"\b(?:what(?:'s|\s+is)\s+my\s+(?:public\s+|external\s+)?ip(?:\s+address)?|my\s+(?:public\s+|external\s+)?ip(?:\s+address)?|(?:ip\s+(?:address\s+)?(?:lookup|info|information|location|details)|(?:look\s*up|locate|where\s+is|who\s+owns|whois|trace)\s+(?:the\s+)?ip(?:\s+address)?))\b", RegexOptions.IgnoreCase)] private static partial Regex Words();
    [GeneratedRegex(@"\b(?:(?:25[0-5]|2[0-4]\d|1?\d?\d)\.){3}(?:25[0-5]|2[0-4]\d|1?\d?\d)\b", RegexOptions.IgnoreCase)] private static partial Regex Address4();
    // IPv6, compressed forms too ("2001:db8::1", "::1", "fe80::1%2" without the zone); checked with IPAddress.TryParse.
    [GeneratedRegex(@"(?<![\w:.])(?:[0-9a-f]{0,4}:){2,7}(?:[0-9a-f]{1,4}|(?:\d{1,3}\.){3}\d{1,3})?(?![\w:])", RegexOptions.IgnoreCase)] private static partial Regex Address6();

    /// <summary>The first IPv4 or IPv6 address written in the text (compressed IPv6 included), or null.</summary>
    public static string? FindAddress(string text)
    {
        if (Address4().Match(text) is { Success: true } v4) return v4.Value;
        foreach (Match m in Address6().Matches(text))
            if (m.Value.Contains("::", StringComparison.Ordinal) || m.Value.Count(c => c == ':') >= 7 || m.Value.Contains('.'))
                if (IPAddress.TryParse(m.Value, out var a) && a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6) return m.Value;
        return null;
    }

    public override double Match(string question)
    {
        if (question.Length > 120 || Explaining.IsMatch(question)) return 0;
        if (Words().IsMatch(question)) return 0.93;
        return FindAddress(question) is not null && Regex.IsMatch(question, @"\b(?:ip|where|who|location|lookup|owner|isp)\b", RegexOptions.IgnoreCase) ? 0.9 : 0;
    }

    public override async Task<ToolOutput?> RunAsync(string question, ToolContext ctx, CancellationToken ct)
    {
        string? ip = FindAddress(question);
        bool mine = ip is null;
        if (ip is not null && IPAddress.TryParse(ip, out var addr) && NetGuard.IsBlocked(addr))
            return Instant("IP address", $"{ip} is a private, local or reserved address: it isn't on the public internet, so it has no public owner or location.");
        if (mine)
        {
            using var doc = await ToolHttp.GetJsonAsync(ctx, "https://api.ipify.org?format=json", ct).ConfigureAwait(false);
            ip = doc?.RootElement.Str("ip");
            if (ip is null) return null;
        }
        var json = await ToolHttp.GetStringAsync(ctx, "https://ipwho.is/" + Uri.EscapeDataString(ip!), ct).ConfigureAwait(false);
        return Build(ip!, json, mine);
    }

    public ToolOutput Build(string ip, string? json, bool mine)
    {
        var rows = new List<(string, string)> { ("IP address", ip) };
        if (json is not null)
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            if (r.Str("success") != "false")
            {
                rows.Add(("Type", r.Str("type") ?? ""));
                rows.Add(("Location", string.Join(", ", new[] { r.Str("city"), r.Str("region"), r.Str("country") }.Where(x => !string.IsNullOrEmpty(x)))));
                rows.Add(("Network", string.Join(" · ", new[] { r.Prop("connection").Str("isp"), r.Prop("connection").Str("org"), r.Prop("connection").Str("asn") is { } asn ? "AS" + asn : null }.Where(x => !string.IsNullOrEmpty(x)).Distinct())));
                rows.Add(("Time zone", r.Prop("timezone").Str("id") ?? ""));
                rows.Add(("Approximate coordinates", double.IsFinite(r.Dbl("latitude")) ? $"{I(r.Dbl("latitude"), "0.##")}, {I(r.Dbl("longitude"), "0.##")}" : ""));
            }
        }
        rows.RemoveAll(x => x.Item2.Length == 0);
        var head = mine ? $"Your public IP address is **{ip}**" : $"**{ip}**";
        return Instant("IP address", (mine ? "Your public IP address. " : "") + ToolText.Lines(rows), head + "\n\n" + ToolText.Table(rows, "", "") + "\n\nLocation is the network's registration, often only city-level or less. Data: ipify, ipwho.is", "https://ipwho.is/" + ip);
    }
}
