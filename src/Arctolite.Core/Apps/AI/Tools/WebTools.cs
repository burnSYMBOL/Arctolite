using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Arctolite.Core.Apps.Calculator;
using Arctolite.Core.Apps.Weather;
using WUnits = Arctolite.Core.Apps.Weather.Units;

namespace Arctolite.Core.Apps.AI.Tools;

/// <summary>A tool that needs the internet.</summary>
public abstract class WebTool : AITool
{
    /// <summary>
    /// For place-based tools (weather, air, sun): with no place named and no home place set, the score drops below 0.5,
    /// so the suite's "myweather" tool (Arctolite Weather's saved place) answers instead and there's one card, not two.
    /// </summary>
    public double Match(string question, AISettings settings, IReadOnlyList<AIDocument>? documents)
    {
        var score = Match(question);
        if (score > 0 && string.IsNullOrWhiteSpace(settings.HomePlace) && Places.PlaceIn(question) is null) return Math.Min(score, 0.45);
        return score;
    }

    public override bool UsesInternet => true;
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    protected static string I(double v, string format = "0.####") => v.ToString(format, Inv);
    /// <summary>"Explaining" questions (how/why does X work) want the model, not data.</summary>
    protected static readonly Regex Explaining = new(@"^\s*(?:why|how\s+(?:does|do|did|is|are|can|to)|what\s+(?:causes|caused|makes|is\s+the\s+difference)|explain\s+(?:how|why|the\s+difference))\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
}

// ==================================================================================================== weather

public sealed partial class WeatherTool : WebTool, IContextMatch
{
    public override string Key => "weather";
    public override string Name => "Weather";
    public override string Category => "Weather";
    public override string Description => "Current weather and the forecast for any place (Open-Meteo); your home place when none is named.";
    public override string Example => "will it rain in Paris tomorrow";
    public override string? AsQuestion(string input) => Places.ForcedPlace(input) is { } p ? "weather in " + input : "weather " + input;
    public override string Busy => "Checking the weather…";

    [GeneratedRegex(@"\b(?:weather|forecast|forecasts)\b", RegexOptions.IgnoreCase)] private static partial Regex Strong();
    [GeneratedRegex(@"\b(?:will|is|does|did)\s+it\s+(?:be\s+)?(?:going\s+to\s+)?(?:rain|raining|snow|snowing|storm|hail|sunny|cloudy|windy|freezing|hot|cold|warm)\b|\b(?:is\s+it|it's|how)\s+(?:hot|cold|warm|chilly|humid|windy)\s+(?:outside|out|today|tonight|tomorrow|in|right\s+now)\b|\bhow\s+(?:hot|cold|warm)\s+is\s+it\b|\b(?:temperature|temp)\s+(?:outside|today|tonight|tomorrow|right\s+now|in|at|for)\b|\bdo\s+i\s+need\s+(?:an?\s+)?(?:umbrella|coat|jacket|sunscreen)\b|\bshould\s+i\s+(?:bring|take|wear)\s+(?:an?\s+)?(?:umbrella|coat|jacket|raincoat)\b|\b(?:chance|probability)\s+of\s+(?:rain|snow|precipitation)\b|\b(?:humidity|wind\s+speed|uv\s+index)\s+(?:in|today|tomorrow|now|outside)\b", RegexOptions.IgnoreCase)] private static partial Regex Intent();
    [GeneratedRegex(@"\b(?:climate\s+change|under\s+the\s+weather|weather\s+the\s+storm|weather\s+(?:app|station|balloon|vane|channel|map\s+symbols)|forecasting\s+(?:model|method)|sales\s+forecast|revenue\s+forecast|financial\s+forecast|weather\s+report\s+in\s+(?:french|spanish|german)|whether)\b", RegexOptions.IgnoreCase)] private static partial Regex NotWeather();

    public override double Match(string question)
    {
        if (question.Length > 200 || NotWeather().IsMatch(question) || Explaining.IsMatch(question)) return 0;
        if (Strong().IsMatch(question)) return 0.92;
        return Intent().IsMatch(question) ? 0.88 : 0;
    }

    public static WUnits UnitsFor(string culture) => culture.EndsWith("-US", StringComparison.OrdinalIgnoreCase) || culture is "en-LR" or "my-MM" ? WUnits.Imperial : WUnits.Metric;

    public static string Describe(int code) => code switch
    {
        0 => "clear sky", 1 => "mainly clear", 2 => "partly cloudy", 3 => "overcast", 45 or 48 => "fog", 51 => "light drizzle", 53 => "drizzle", 55 => "heavy drizzle",
        56 or 57 => "freezing drizzle", 61 => "light rain", 63 => "rain", 65 => "heavy rain", 66 or 67 => "freezing rain", 71 => "light snow", 73 => "snow", 75 => "heavy snow",
        77 => "snow grains", 80 => "light showers", 81 => "showers", 82 => "violent showers", 85 => "light snow showers", 86 => "heavy snow showers",
        95 => "thunderstorm", 96 or 99 => "thunderstorm with hail", _ => "unknown",
    };

    public static string Icon(int code, bool day = true) => code switch
    {
        0 => day ? "☀️" : "🌙", 1 => day ? "🌤️" : "🌙", 2 => "⛅", 3 => "☁️", 45 or 48 => "🌫️", >= 51 and <= 67 => "🌧️", >= 71 and <= 77 => "🌨️", >= 80 and <= 82 => "🌦️", 85 or 86 => "🌨️", >= 95 => "⛈️", _ => "🌡️",
    };

    /// <summary>Which forecast days the question is about (indexes into <see cref="Forecast.Days"/>).</summary>
    public static (int From, int Count) DaysAsked(string q, DateTime localToday)
    {
        var s = q.ToLowerInvariant();
        if (Regex.IsMatch(s, @"\b(?:week|7\s+days|next\s+few\s+days|coming\s+days|10\s+days|ten\s+days)\b")) return (0, 7);
        if (s.Contains("day after tomorrow")) return (2, 1);
        if (Regex.IsMatch(s, @"\btomorrow\b")) return (1, 1);
        if (Regex.IsMatch(s, @"\bweekend\b"))
        {
            int sat = ((int)DayOfWeek.Saturday - (int)localToday.DayOfWeek + 7) % 7;
            if (localToday.DayOfWeek == DayOfWeek.Sunday) return (0, 1);
            return (sat, 2);
        }
        var wd = Regex.Match(s, @"\b(monday|tuesday|wednesday|thursday|friday|saturday|sunday)\b");
        if (wd.Success)
        {
            var target = Enum.Parse<DayOfWeek>(wd.Value, true);
            return (((int)target - (int)localToday.DayOfWeek + 7) % 7, 1);
        }
        if (Regex.IsMatch(s, @"\b(?:today|tonight|now|right now|currently|outside)\b")) return (0, 1);
        return (0, 3);
    }

    public override async Task<ToolOutput?> RunAsync(string question, ToolContext ctx, CancellationToken ct)
    {
        var place = await Places.PlaceOrHomeAsync(Places.PlaceIn(question), ctx, ct).ConfigureAwait(false);
        if (place is null) return null;
        var json = await ToolHttp.GetStringAsync(ctx, ForecastParser.ForecastUrl(place.Latitude, place.Longitude), ct).ConfigureAwait(false);
        if (json is null) return null;
        var f = ForecastParser.Parse(json, ctx.Now.UtcDateTime);
        return Build(question, place, f, UnitsFor(ctx.Culture));
    }

    public ToolOutput? Build(string question, GeoPlace place, Forecast f, WUnits u)
    {
        if (f.Days.Count == 0 && !double.IsFinite(f.Temp)) return null;
        var (from, count) = DaysAsked(question, f.LocalNow.Date);
        var days = f.Days.Skip(from).Take(count).ToList();
        if (days.Count == 0) days = f.Days.Take(3).ToList();
        var text = new StringBuilder();
        var md = new StringBuilder();
        text.Append($"Weather for {place.Label} (local time {f.LocalNow.ToString("ddd d MMM HH:mm", CultureInfo.InvariantCulture)}, {u.WindLabel}, °{(u.Temp == TempUnit.Fahrenheit ? "F" : "C")}).\n");
        if (from == 0 && double.IsFinite(f.Temp))
        {
            text.Append($"Now: {Describe(f.Code)}, {u.Deg(f.Temp)} (feels like {u.Deg(f.FeelsLike)}), humidity {I(f.Humidity, "0")}%, wind {u.WindText(f.WindSpeed)} {WeatherText.Compass(f.WindDirection)}");
            if (double.IsFinite(f.WindGusts)) text.Append($" gusting {u.WindText(f.WindGusts)}");
            if (f.PrecipNow > 0) text.Append($", precipitation {u.PrecipText(f.PrecipNow)}");
            text.Append(".\n");
            md.Append($"{Icon(f.Code, f.IsDay)} **{place.Label}** · now **{u.Deg(f.Temp)}**, {Describe(f.Code)}\n\n");
            md.Append($"Feels like {u.Deg(f.FeelsLike)} · humidity {I(f.Humidity, "0")}% · wind {u.WindText(f.WindSpeed)} {WeatherText.Compass(f.WindDirection)}");
            if (double.IsFinite(f.Uv)) md.Append($" · UV {I(f.Uv, "0")}");
            md.Append("\n\n");
            // The next hours of rain, if any.
            var wet = f.Hours.Take(12).Where(h => h.PrecipChance >= 50).ToList();
            if (wet.Count > 0) text.Append($"Rain likely in the next 12 hours from {wet[0].Time:HH:mm} ({I(wet.Max(h => h.PrecipChance), "0")}% chance).\n");
            else if (f.Hours.Count > 0) text.Append("No rain expected in the next 12 hours.\n");
        }
        else md.Append($"**{place.Label}**\n\n");
        md.Append("| Day | | High / Low | Rain | Wind |\n|---|---|---|---|---|\n");
        foreach (var d in days)
        {
            var name = d.Date == f.LocalNow.Date ? "Today" : d.Date == f.LocalNow.Date.AddDays(1) ? "Tomorrow" : d.Date.ToString("ddd d MMM", CultureInfo.InvariantCulture);
            text.Append($"{name}: {Describe(d.Code)}, high {u.Deg(d.High)}, low {u.Deg(d.Low)}, {I(d.PrecipChance, "0")}% chance of precipitation ({u.PrecipText(d.PrecipSum)}), wind up to {u.WindText(d.WindMax)}, UV {I(d.UvMax, "0")}");
            if (d.Sunrise is { } sr && d.Sunset is { } ss) text.Append($", sunrise {sr:HH:mm}, sunset {ss:HH:mm}");
            text.Append(".\n");
            md.Append($"| {name} | {Icon(d.Code)} {Describe(d.Code)} | {u.Deg(d.High)} / {u.Deg(d.Low)} | {I(d.PrecipChance, "0")}% · {u.PrecipText(d.PrecipSum)} | {u.WindText(d.WindMax)} |\n");
        }
        md.Append("\n" + ForecastParser.AttributionMarkdown);
        var url = $"https://open-meteo.com/en/docs#latitude={I(place.Latitude)}&longitude={I(place.Longitude)}";
        return Source("Weather in " + place.Name, text.ToString(), md.ToString(), url);
    }
}

// ==================================================================================================== air quality

public sealed partial class AirQualityTool : WebTool, IContextMatch
{
    public override string Key => "air";
    public override string Name => "Air quality";
    public override string Category => "Weather";
    public override string Description => "Air quality index, PM2.5, PM10, ozone and NO₂ right now (Open-Meteo air-quality API).";
    public override string Example => "air quality in Delhi";
    public override string? AsQuestion(string input) => Places.ForcedPlace(input) is { } p ? "air quality in " + input : "air quality " + input;
    public override string Busy => "Checking the air quality…";

    [GeneratedRegex(@"\b(?:air\s+quality|aqi|air\s+pollution|pollution\s+(?:level|index|today|in|now)|pm\s?2\.?5|pm\s?10|smog\s+(?:level|in|today)|is\s+the\s+air\s+(?:safe|clean|bad|good))\b", RegexOptions.IgnoreCase)] private static partial Regex Words();

    public override double Match(string question) => question.Length < 200 && !Explaining.IsMatch(question) && Words().IsMatch(question) ? 0.92 : 0;

    public override async Task<ToolOutput?> RunAsync(string question, ToolContext ctx, CancellationToken ct)
    {
        var place = await Places.PlaceOrHomeAsync(Places.PlaceIn(question), ctx, ct).ConfigureAwait(false);
        if (place is null) return null;
        var json = await ToolHttp.GetStringAsync(ctx, ForecastParser.AirQualityUrl(place.Latitude, place.Longitude), ct).ConfigureAwait(false);
        return json is null ? null : Build(place, ForecastParser.ParseAirQuality(json));
    }

    public ToolOutput? Build(GeoPlace place, AirQuality a)
    {
        if (!double.IsFinite(a.UsAqi) && !double.IsFinite(a.EuropeanAqi)) return null;
        var rows = new List<(string, string)>
        {
            ("US AQI", $"{I(a.UsAqi, "0")} ({WeatherText.AqiLevel(a.UsAqi)})"), ("European AQI", I(a.EuropeanAqi, "0")), ("PM2.5", $"{I(a.Pm25, "0.#")} µg/m³"),
            ("PM10", $"{I(a.Pm10, "0.#")} µg/m³"), ("Ozone (O₃)", $"{I(a.Ozone, "0")} µg/m³"), ("Nitrogen dioxide (NO₂)", $"{I(a.No2, "0.#")} µg/m³"),
        };
        var advice = WeatherText.AqiAdvice(a.UsAqi);
        var text = $"Air quality in {place.Label} now:\n" + ToolText.Lines(rows) + (advice.Length > 0 ? "\nAdvice: " + advice : "");
        var md = $"**{place.Label}** · US AQI **{I(a.UsAqi, "0")}** — {WeatherText.AqiLevel(a.UsAqi)}\n\n" + ToolText.Table(rows, "Pollutant", "Now") + (advice.Length > 0 ? "\n\n" + advice : "") + "\n\nAir-quality data (CAMS) by [Open-Meteo.com](https://open-meteo.com/) (CC BY 4.0)";
        return Source("Air quality in " + place.Name, text, md, $"https://open-meteo.com/en/docs/air-quality-api#latitude={I(place.Latitude)}&longitude={I(place.Longitude)}");
    }
}

// ==================================================================================================== currency

public sealed partial class CurrencyTool : WebTool
{
    public override string Key => "currency";
    public override string Name => "Currency converter";
    public override string Category => "Money";
    public override string Description => "Converts between currencies with the European Central Bank's daily reference rates (Frankfurter), other currencies from open.er-api.com.";
    public override string Example => "100 USD to EUR";
    public override string? AsQuestion(string input) => Regex.Match(input, @"^(.*?\S)\s+(?:to\s+|in\s+)?([A-Za-z]{3}|[$€£¥₹])$") is { Success: true } m ? m.Groups[1].Value + " to " + m.Groups[2].Value : null;
    public override string Busy => "Getting exchange rates…";

    static readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["dollar"] = "USD", ["dollars"] = "USD", ["us dollars"] = "USD", ["us dollar"] = "USD", ["usd"] = "USD", ["bucks"] = "USD", ["$"] = "USD", ["us$"] = "USD",
        ["euro"] = "EUR", ["euros"] = "EUR", ["€"] = "EUR", ["pound"] = "GBP", ["pounds"] = "GBP", ["pounds sterling"] = "GBP", ["sterling"] = "GBP", ["british pounds"] = "GBP", ["quid"] = "GBP", ["£"] = "GBP",
        ["yen"] = "JPY", ["japanese yen"] = "JPY", ["¥"] = "JPY", ["yuan"] = "CNY", ["renminbi"] = "CNY", ["rmb"] = "CNY", ["rupee"] = "INR", ["rupees"] = "INR", ["indian rupees"] = "INR", ["₹"] = "INR",
        ["canadian dollar"] = "CAD", ["canadian dollars"] = "CAD", ["australian dollar"] = "AUD", ["australian dollars"] = "AUD", ["aussie dollars"] = "AUD", ["new zealand dollars"] = "NZD",
        ["swiss franc"] = "CHF", ["swiss francs"] = "CHF", ["francs"] = "CHF", ["mexican peso"] = "MXN", ["mexican pesos"] = "MXN", ["pesos"] = "MXN", ["won"] = "KRW", ["korean won"] = "KRW",
        ["real"] = "BRL", ["reais"] = "BRL", ["brazilian real"] = "BRL", ["rand"] = "ZAR", ["krona"] = "SEK", ["kronor"] = "SEK", ["swedish krona"] = "SEK", ["norwegian krone"] = "NOK", ["danish krone"] = "DKK",
        ["zloty"] = "PLN", ["zlotys"] = "PLN", ["ruble"] = "RUB", ["rubles"] = "RUB", ["roubles"] = "RUB", ["lira"] = "TRY", ["turkish lira"] = "TRY", ["baht"] = "THB", ["dirham"] = "AED", ["dirhams"] = "AED",
        ["shekel"] = "ILS", ["shekels"] = "ILS", ["forint"] = "HUF", ["hong kong dollars"] = "HKD", ["singapore dollars"] = "SGD", ["ringgit"] = "MYR", ["rupiah"] = "IDR", ["dong"] = "VND", ["naira"] = "NGN",
        ["philippine pesos"] = "PHP", ["koruna"] = "CZK", ["czech koruna"] = "CZK", ["riyal"] = "SAR", ["hryvnia"] = "UAH", ["leu"] = "RON", ["lei"] = "RON",
    };

    static readonly HashSet<string> Codes = new(StringComparer.OrdinalIgnoreCase)
    {
        "USD", "EUR", "GBP", "JPY", "CNY", "CAD", "AUD", "CHF", "INR", "MXN", "BRL", "KRW", "SEK", "NOK", "DKK", "PLN", "NZD", "SGD", "HKD", "ZAR", "TRY", "RUB", "AED", "SAR", "THB", "IDR",
        "MYR", "PHP", "VND", "CZK", "HUF", "ILS", "ARS", "CLP", "COP", "EGP", "NGN", "PKR", "TWD", "UAH", "RON", "ISK", "KES", "MAD", "PEN", "QAR", "KWD", "BGN", "BDT", "LKR", "NPR", "BTC",
    };

    const string Cur = @"(?<c>[a-zA-Z]{3}|[$€£¥₹]|[a-zA-Z]+(?:\s+[a-zA-Z]+){0,2})";
    [GeneratedRegex(@"^(?:convert\s+|how\s+much\s+is\s+|what\s+is\s+|what's\s+)?(?<s1>[$€£¥₹])?\s*(?<n>\d[\d,]*(?:\.\d+)?)\s*(?<k>k|m)?\s*(?<from>[a-zA-Z]{3}|[a-zA-Z]+(?:\s+[a-zA-Z]+){0,2})?\s+(?:to|in|into|=|in\s+to)\s+(?<to>[a-zA-Z]{3}|[$€£¥₹]|[a-zA-Z]+(?:\s+[a-zA-Z]+){0,2})$", RegexOptions.IgnoreCase)] private static partial Regex Amount();
    [GeneratedRegex(@"^(?:what(?:'s|\s+is)\s+the\s+|current\s+)?(?:exchange\s+rate|rate|conversion\s+rate)\s+(?:of\s+|for\s+|from\s+|between\s+)?(?<from>[a-zA-Z]{3}|[a-zA-Z]+(?:\s+[a-zA-Z]+){0,2})\s+(?:to|and|vs|against|in)\s+(?<to>[a-zA-Z]{3}|[a-zA-Z]+(?:\s+[a-zA-Z]+){0,2})(?:\s+(?:exchange\s+)?rate)?(?:\s+today|\s+now)?$|^(?<from>[a-zA-Z]{3})\s*(?:/|to)\s*(?<to>[a-zA-Z]{3})(?:\s+(?:exchange\s+)?rate)?$", RegexOptions.IgnoreCase)] private static partial Regex Rate();

    public static string? Code(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = s.Trim();
        if (Names.TryGetValue(s, out var c)) return c;
        if (s.Length == 3 && Codes.Contains(s)) return s.ToUpperInvariant();
        return null;
    }

    record Ask(decimal Amount, string From, string To);

    static Ask? Parse(string question)
    {
        var s = Regex.Replace(question.Trim().TrimEnd('?', '.', '!'), @"\s+", " ");
        var m = Amount().Match(s);
        if (m.Success)
        {
            var from = m.Groups["s1"].Success ? Code(m.Groups["s1"].Value) : Code(m.Groups["from"].Value);
            var to = Code(m.Groups["to"].Value);
            if (from is null || to is null || from == to) return null;
            if (!decimal.TryParse(Amounts.Invariant(m.Groups["n"].Value), NumberStyles.Number, CultureInfo.InvariantCulture, out var n)) return null;
            if (m.Groups["k"].Value.Equals("k", StringComparison.OrdinalIgnoreCase)) n *= 1000;
            if (m.Groups["k"].Value.Equals("m", StringComparison.OrdinalIgnoreCase)) n *= 1_000_000;
            return new Ask(n, from, to);
        }
        m = Rate().Match(s);
        if (m.Success && Code(m.Groups["from"].Value) is { } f && Code(m.Groups["to"].Value) is { } t && f != t) return new Ask(1, f, t);
        return null;
    }

    public override double Match(string question) => question.Length < 120 && Parse(question) is not null ? 0.94 : 0;

    public const string FrankfurterUrl = "https://api.frankfurter.app/latest?from=USD";

    static Task<CurrencyRates?> RatesAsync(ToolContext ctx, string url, CancellationToken ct) =>
        ToolCache.GetAsync("fx:" + url, TimeSpan.FromHours(1), async () =>
        {
            var json = await ToolHttp.GetStringAsync(ctx, url, ct).ConfigureAwait(false);
            return json is null ? null : CurrencyRates.Parse(json);
        });

    public override async Task<ToolOutput?> RunAsync(string question, ToolContext ctx, CancellationToken ct)
    {
        if (Parse(question) is not { } a) return null;
        string source = "European Central Bank via Frankfurter", url = "https://www.frankfurter.app/";
        CurrencyRates? rates = null;
        try { rates = await RatesAsync(ctx, FrankfurterUrl, ct).ConfigureAwait(false); }
        catch (Exception) when (!ct.IsCancellationRequested) { }
        if (rates is null || !rates.Has(a.From) || !rates.Has(a.To))
        {
            rates = await RatesAsync(ctx, CurrencyRates.Url, ct).ConfigureAwait(false);
            source = "open.er-api.com"; url = "https://www.exchangerate-api.com/";
        }
        if (rates is null || !rates.Has(a.From) || !rates.Has(a.To)) return null;
        return Build(a.Amount, a.From, a.To, rates, source, url);
    }

    public ToolOutput Build(decimal amount, string from, string to, CurrencyRates rates, string source, string url)
    {
        var r = rates.Convert(CalcValue.Exact(amount), from, to);
        var one = rates.Convert(CalcValue.One, from, to);
        var inv = rates.Convert(CalcValue.One, to, from);
        string F(CalcValue v) => v.ToDecimal() is { } d ? Amounts.Show(d, Math.Abs(d) < 1 ? 6 : 2) : CalcFormat.Format(v);
        var date = rates.Updated.ToString("d MMM yyyy", CultureInfo.InvariantCulture);
        var text = $"{Amounts.Show(amount, 4)} {from} = {F(r)} {to} (1 {from} = {F(one)} {to}; 1 {to} = {F(inv)} {from}). Reference rate of {date} from {source}; banks and card providers add a margin.";
        var md = $"{Amounts.Show(amount, 4)} {CurrencyRates.Name(from)} =\n\n**{F(r)} {to}**\n\n1 {from} = {F(one)} {to} · 1 {to} = {F(inv)} {from}\n\nRate of {date} ({source}); your bank's rate will differ slightly.";
        return Instant("Currency conversion", text, md, url);
    }
}

// ==================================================================================================== Wikipedia

public sealed partial class WikipediaTool : WebTool
{
    public override string Key => "wiki";
    public override string Name => "Wikipedia";
    public override string Category => "Reference";
    public override string Description => "The introduction of the best-matching Wikipedia article, in your language.";
    public override string Example => "wikipedia Ada Lovelace";
    public override string? AsQuestion(string input) => input.Length == 0 ? null : "wikipedia " + input;
    public override string Busy => "Looking it up on Wikipedia…";

    [GeneratedRegex(@"\b(?:wikipedia|wiki)\b", RegexOptions.IgnoreCase)] private static partial Regex Explicit();
    [GeneratedRegex(@"^(?:(?i:who\s+(?:is|was|were|are))\s+(?<t>(?:[A-Z\p{Lu}][\p{L}.'’-]*\s*){1,5}))$")] private static partial Regex Who();
    [GeneratedRegex(@"^(?:what\s+(?:is|are|was|were)\s+(?:an?\s+|the\s+)?|tell\s+me\s+(?:about|more\s+about)\s+(?:an?\s+|the\s+)?|(?:a\s+)?(?:brief\s+)?history\s+of\s+(?:the\s+)?|explain\s+(?:what\s+)?(?:an?\s+|the\s+)?|define\s+the\s+concept\s+of\s+|overview\s+of\s+(?:the\s+)?)(?<t>[\p{L}0-9][\p{L}\p{M}0-9 .,'’&()-]{1,60})$", RegexOptions.IgnoreCase)] private static partial Regex WhatIs();
    [GeneratedRegex(@"\b(?:i|me|my|mine|you|your|we|our|us|should|could|would|best|better|cheapest|recommend|today|tomorrow|now|latest|current|price|cost|weather|time|meaning|difference|vs|versus|how|why|good|bad|worth|near|this|that|it|these|those|happening|going\s+on|wrong|up)\b", RegexOptions.IgnoreCase)] private static partial Regex Personal();

    /// <summary>The topic to look up, and how sure we are that an encyclopedia article fits.</summary>
    public static (string Topic, double Score)? Topic(string question)
    {
        var q = Regex.Replace(question.Trim().TrimEnd('?', '.', '!').Trim(), @"\s+", " ");
        if (q.Length > 120 || q.Length < 3) return null;
        if (Explicit().IsMatch(Regex.Replace(q, @"\S+\.(?:org|com|net)\S*", " ")))
        {
            var t = Regex.Replace(q, @"\b(?:search\s+)?(?:on\s+|in\s+|from\s+)?(?:the\s+)?(?:wikipedia|wiki)(?:\s+(?:article|page|entry))?\s*(?:for|on|about|of)?\b\s*:?", " ", RegexOptions.IgnoreCase);
            t = Regex.Replace(t, @"^(?:what\s+does\s+|look\s+up\s+|search\s+|find\s+|show\s+me\s+|tell\s+me\s+about\s+|what\s+is\s+|who\s+is\s+)", "", RegexOptions.IgnoreCase);
            t = Regex.Replace(t, @"\s+(?:say|says)\s+about\s+", " ", RegexOptions.IgnoreCase).Trim(' ', ',', ':', '\'', '"');
            t = Regex.Replace(t, @"^(?:what\s+does\s+)?(?:say\s+)?about\s+", "", RegexOptions.IgnoreCase).Trim();
            return t.Length >= 2 ? (t, 0.95) : null;
        }
        var w = Who().Match(q);
        if (w.Success) return (w.Groups["t"].Value.Trim(), 0.6);
        var m = WhatIs().Match(q);
        if (m.Success)
        {
            var t = m.Groups["t"].Value.Trim();
            int words = t.Split(' ').Length;
            if (words > 5 || Personal().IsMatch(t) || Regex.IsMatch(t, @"\d+\s*[+\-*/^%]\s*\d+|^\d")) return null;
            return (t, q.StartsWith("explain", StringComparison.OrdinalIgnoreCase) ? 0.5 : 0.55);
        }
        return null;
    }

    public override double Match(string question) => Topic(question)?.Score ?? 0;

    public static string Url(string lang, string topic) =>
        $"https://{lang}.wikipedia.org/w/api.php?action=query&format=json&formatversion=2&redirects=1&generator=search&gsrlimit=1&gsrsearch={ToolHttp.Q(topic)}&prop=extracts|info|pageimages&inprop=url&exintro=1&explaintext=1&piprop=thumbnail&pithumbsize=320";

    public override async Task<ToolOutput?> RunAsync(string question, ToolContext ctx, CancellationToken ct)
    {
        if (Topic(question) is not { } t) return null;
        var lang = ToolText.Language(ctx.Culture);
        var json = await ToolHttp.GetStringAsync(ctx, Url(lang, t.Topic), ct).ConfigureAwait(false);
        var r = json is null ? null : Parse(json);
        if (r is null && lang != "en")
        {
            json = await ToolHttp.GetStringAsync(ctx, Url("en", t.Topic), ct).ConfigureAwait(false);
            r = json is null ? null : Parse(json);
        }
        return r;
    }

    public ToolOutput? Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var page = doc.RootElement.Prop("query").Items("pages").FirstOrDefault();
        if (page.ValueKind != JsonValueKind.Object || page.Prop("missing").ValueKind == JsonValueKind.True) return null;
        var title = page.Str("title") ?? "";
        var extract = page.Str("extract") ?? "";
        var url = page.Str("fullurl") ?? page.Str("canonicalurl");
        if (extract.Length < 20 || url is null) return null;
        if (extract.Contains("may refer to:", StringComparison.Ordinal) && extract.Length < 400) return null; // a disambiguation page
        var paragraphs = extract.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(p => p.Length > 0).ToList();
        var intro = ToolText.Clip(string.Join("\n\n", paragraphs), ToolText.MaxChars - 80);
        var thumb = page.Prop("thumbnail").Str("source");
        var cardText = ToolText.Clip(paragraphs.FirstOrDefault() ?? "", 700);
        var md = $"**{title}** — Wikipedia\n\n{cardText}" + (thumb is not null ? $"\n\n![{title}]({thumb})" : "")
            + "\n\n_Text from Wikipedia, [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/)_";
        return Source(title + " — Wikipedia", $"Wikipedia: {title}\n{intro}", md, url);
    }
}

// ==================================================================================================== dictionary

public sealed partial class DictionaryTool : WebTool
{
    public override string Key => "define";
    public override string Name => "Dictionary";
    public override string Category => "Reference";
    public override string Description => "Definitions, pronunciation, examples, synonyms and antonyms of English words (Free Dictionary API).";
    public override string Example => "define serendipity";
    public override string? AsQuestion(string input) => input.Length == 0 ? null : "define " + input;
    public override string Busy => "Looking up the word…";

    const string W = @"(?<w>[a-zA-Z][a-zA-Z'-]{0,30}(?:\s[a-zA-Z][a-zA-Z'-]{0,20})?)";
    [GeneratedRegex(@"^(?:please\s+)?(?:define|definition\s+of|meaning\s+of|dictionary|synonyms?\s+(?:of|for)|antonyms?\s+(?:of|for)|another\s+word\s+for|what\s+is\s+the\s+(?:definition|meaning)\s+of|how\s+(?:do\s+you|to)\s+pronounce|pronunciation\s+of|look\s+up\s+the\s+word|what\s+is\s+(?:a\s+)?synonym\s+for)\s+(?:the\s+word\s+)?[""']?" + W + @"[""']?$", RegexOptions.IgnoreCase)] private static partial Regex Strong();
    [GeneratedRegex(@"^what\s+does\s+(?:the\s+word\s+)?[""']?(?<w>[a-zA-Z][a-zA-Z'-]{1,30})[""']?\s+mean$|^(?:what\s+is\s+the\s+meaning\s+of\s+)?[""']?(?<w>[a-zA-Z][a-zA-Z'-]{1,30})[""']?\s+(?:meaning|definition)$", RegexOptions.IgnoreCase)] private static partial Regex Weak();

    public static (string Word, bool Synonyms)? Parse(string question)
    {
        var q = Regex.Replace(question.Trim().TrimEnd('?', '.', '!'), @"\s+", " ");
        if (q.Length > 80) return null;
        var m = Strong().Match(q);
        if (!m.Success) m = Weak().Match(q);
        if (!m.Success || Regex.IsMatch(m.Groups["w"].Value, @"^(?:life|it|this|that|love|happiness)$", RegexOptions.IgnoreCase)) return null;
        return (m.Groups["w"].Value.ToLowerInvariant(), Regex.IsMatch(q, @"\b(?:synonym|antonym|another\s+word)", RegexOptions.IgnoreCase));
    }

    public override double Match(string question)
    {
        var q = question.Trim();
        if (Parse(q) is null) return 0;
        return Strong().IsMatch(Regex.Replace(q.TrimEnd('?', '.', '!'), @"\s+", " ")) ? 0.93 : 0.85;
    }

    public override async Task<ToolOutput?> RunAsync(string question, ToolContext ctx, CancellationToken ct)
    {
        if (Parse(question) is not { } p) return null;
        var json = await ToolCache.GetAsync("dict:" + p.Word, TimeSpan.FromDays(1), () => ToolHttp.GetStringAsync(ctx, "https://api.dictionaryapi.dev/api/v2/entries/en/" + Uri.EscapeDataString(p.Word), ct)).ConfigureAwait(false);
        return json is null ? null : Build(json, p.Synonyms);
    }

    public ToolOutput? Build(string json, bool synonymsFirst = false)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;
        var entries = doc.RootElement.Items().ToList();
        if (entries.Count == 0) return null;
        var word = entries[0].Str("word") ?? "";
        var phonetic = entries.Select(e => e.Str("phonetic")).FirstOrDefault(x => !string.IsNullOrEmpty(x))
            ?? entries.SelectMany(e => e.Items("phonetics")).Select(p => p.Str("text")).FirstOrDefault(x => !string.IsNullOrEmpty(x));
        var text = new StringBuilder($"{word}{(phonetic is null ? "" : " " + phonetic)}\n");
        var md = new StringBuilder($"**{word}**{(phonetic is null ? "" : " · " + phonetic)}\n");
        var syn = new List<string>(); var ant = new List<string>();
        foreach (var meaning in entries.SelectMany(e => e.Items("meanings")).Take(4))
        {
            var pos = meaning.Str("partOfSpeech") ?? "";
            md.Append($"\n*{pos}*\n");
            int i = 0;
            foreach (var d in meaning.Items("definitions").Take(3))
            {
                i++;
                var def = d.Str("definition") ?? "";
                var ex = d.Str("example");
                text.Append($"({pos}) {def}{(ex is null ? "" : " Example: \"" + ex + "\"")}\n");
                md.Append($"{i}. {def}{(ex is null ? "" : $" — *\"{ex}\"*")}\n");
                syn.AddRange(d.Items("synonyms").Select(x => x.GetString() ?? ""));
                ant.AddRange(d.Items("antonyms").Select(x => x.GetString() ?? ""));
            }
            syn.AddRange(meaning.Items("synonyms").Select(x => x.GetString() ?? ""));
            ant.AddRange(meaning.Items("antonyms").Select(x => x.GetString() ?? ""));
        }
        syn = syn.Where(x => x.Length > 0).Distinct().Take(12).ToList();
        ant = ant.Where(x => x.Length > 0).Distinct().Take(8).ToList();
        if (syn.Count > 0) { text.Append("Synonyms: " + string.Join(", ", syn) + "\n"); md.Append("\n**Synonyms:** " + string.Join(", ", syn)); }
        if (ant.Count > 0) { text.Append("Antonyms: " + string.Join(", ", ant) + "\n"); md.Append("\n\n**Antonyms:** " + string.Join(", ", ant)); }
        if (synonymsFirst && syn.Count == 0) text.Append("No synonyms listed.\n");
        var url = entries[0].Items("sourceUrls").Select(x => x.GetString()).FirstOrDefault() ?? $"https://en.wiktionary.org/wiki/{Uri.EscapeDataString(word)}";
        md.Append($"\n\n_From [Wiktionary]({url}) via the Free Dictionary API, [CC BY-SA](https://creativecommons.org/licenses/by-sa/3.0/)_");
        return Source(word + " — dictionary", text.ToString(), md.ToString(), url);
    }
}
