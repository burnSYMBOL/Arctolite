using System.Globalization;

namespace Arctolite.Core.Apps.Weather;

/// <summary>
/// A forecaster-style paragraph for one day, written offline from that day's hours: "Cloudy in the morning becoming
/// partly sunny by afternoon. High 38°F, low 24°F. Light snow likely after 7 pm with 1–2 inches possible; winds NW
/// 10–15 mph gusting to 25. Feels like 18°F tonight." Sky from the weather codes, precipitation type, timing, chance
/// and amount from the hourly values, wind as a range with gusts, feels-like when it differs, and UV when it's high.
/// </summary>
public static class DayStory
{
    enum Sky { Clear, Partly, Cloudy, Fog }
    enum Wet { None, Drizzle, Rain, Freezing, Snow, Thunder }

    /// <summary>"7 pm", "noon", "midnight" (12-hour) or "19:00".</summary>
    public static string Clock(DateTime t, bool clock24)
    {
        if (clock24) return t.ToString("HH:mm", CultureInfo.InvariantCulture);
        if (t.Minute == 0 && t.Hour == 12) return "noon";
        if (t.Minute == 0 && t.Hour == 0) return "midnight";
        int h = t.Hour % 12 == 0 ? 12 : t.Hour % 12;
        return (t.Minute == 0 ? h.ToString(CultureInfo.InvariantCulture) : $"{h}:{t.Minute:00}") + (t.Hour < 12 ? " am" : " pm");
    }

    /// <summary>
    /// The paragraph for <paramref name="day"/> from <paramref name="hours"/> (all of the forecast's hours, or just the
    /// day's; the next morning's are used for "tonight" when given) (metric values; written in
    /// <paramref name="u"/>). With <paramref name="now"/> on that day, only the hours still to come count ("tonight").
    /// </summary>
    public static string Describe(DayPoint day, IReadOnlyList<HourPoint> hours, Units u, bool clock24, DateTime? now = null)
    {
        bool isToday = now is { } n0 && n0.Date == day.Date;
        var hrs = hours.Where(h => h.Time.Date == day.Date).OrderBy(h => h.Time).ToList();
        if (isToday)
        {
            var hourStart = new DateTime(now!.Value.Year, now.Value.Month, now.Value.Day, now.Value.Hour, 0, 0);
            hrs = hrs.Where(h => h.Time >= hourStart).ToList();
        }
        var parts = new List<string>();
        // Late today, "tonight" runs on to the early morning (the overnight low), when those hours were passed in.
        var tonight = hrs.Concat(hours.Where(h => h.Time.Date == day.Date.AddDays(1) && h.Time.Hour < 7)).OrderBy(h => h.Time).ToList();

        // Sky.
        var sky = SkySentence(hrs, day, isToday);
        if (sky.Length > 0) parts.Add(sky);

        // Temperatures.
        bool daytimeLeft = !isToday || hrs.Any(h => h.Time.Hour < 17);
        if (double.IsFinite(day.High) && double.IsFinite(day.Low))
            parts.Add(daytimeLeft ? $"High {TempU(u, day.High)}, low {TempU(u, day.Low)}." : $"Low {TempU(u, TonightLow(tonight, day.Low))} tonight.");
        else if (double.IsFinite(day.High)) parts.Add($"High {TempU(u, day.High)}.");

        // Precipitation, then wind (joined to it like a forecaster would).
        var wet = PrecipSentence(hrs, u, clock24, isToday);
        var wind = WindPhrase(hrs, day, u);
        if (wet.Length > 0 && wind.Length > 0) parts.Add(wet + "; " + wind + ".");
        else if (wet.Length > 0) parts.Add(wet + ".");
        else if (wind.Length > 0) parts.Add(Cap(wind) + ".");
        if (wet.Length > 0 && hrs.Any(h => Kind(h) == Wet.Thunder) && !wet.Contains("thunder", StringComparison.Ordinal))
            parts.Add("Thunderstorms possible.");

        // Feels like.
        var feels = FeelsSentence(isToday ? tonight : hrs, u, isToday);
        if (feels.Length > 0) parts.Add(feels);

        // UV.
        if (daytimeLeft && double.IsFinite(day.UvMax) && day.UvMax >= 6 && hrs.Any(h => h.Time.Hour is >= 10 and <= 15))
            parts.Add($"UV index up to {Math.Round(day.UvMax):0} ({WeatherText.UvLevel(day.UvMax).ToLowerInvariant()}) around midday.");

        if (parts.Count == 0) return "No details are available for this day.";
        return string.Join(" ", parts);
    }

    /// <summary>The coolest of the hours still to come (the day's low may have been this morning).</summary>
    static double TonightLow(List<HourPoint> hrs, double dayLow)
    {
        var left = hrs.Where(h => double.IsFinite(h.Temp)).Select(h => h.Temp).ToList();
        return left.Count > 0 ? left.Min() : dayLow;
    }

    // ───────── sky ─────────

    static Sky SkyOf(int code) => code switch { 0 or 1 => Sky.Clear, 2 => Sky.Partly, 45 or 48 => Sky.Fog, _ => Sky.Cloudy };

    static string DayWord(Sky s) => s switch { Sky.Clear => "sunny", Sky.Partly => "partly sunny", Sky.Fog => "foggy", _ => "cloudy" };
    static string NightWord(Sky s) => s switch { Sky.Clear => "clear", Sky.Partly => "partly cloudy", Sky.Fog => "foggy", _ => "cloudy" };

    static Sky? Dominant(IEnumerable<HourPoint> hours)
    {
        var list = hours.ToList();
        if (list.Count == 0) return null;
        var dry = list.Where(h => Kind(h) == Wet.None).ToList();
        if (dry.Count == 0) return Sky.Cloudy; // wet all through: clouds
        return dry.GroupBy(h => SkyOf(h.Code)).OrderByDescending(g => g.Count()).ThenByDescending(g => (int)g.Key).First().Key;
    }

    static string SkySentence(List<HourPoint> hrs, DayPoint day, bool isToday)
    {
        if (hrs.Count == 0) return Cap(DayWord(SkyOf(day.Code))) + ".";
        var morning = Dominant(hrs.Where(h => h.Time.Hour is >= 6 and < 12));
        var afternoon = Dominant(hrs.Where(h => h.Time.Hour is >= 12 and < 18));
        var evening = Dominant(hrs.Where(h => h.Time.Hour >= 18));
        if (morning is { } m && afternoon is { } a)
            return m == a ? Cap(DayWord(m)) + "." : $"{Cap(DayWord(m))} in the morning becoming {DayWord(a)} by afternoon.";
        if (afternoon is { } a2) return $"{Cap(DayWord(a2))} {(isToday ? "this afternoon" : "in the afternoon")}.";
        if (morning is { } m2) return $"{Cap(DayWord(m2))} in the morning.";
        if (evening is { } e) return $"{Cap(NightWord(e))} {(isToday ? "tonight" : "in the evening")}.";
        var night = Dominant(hrs);
        return night is { } nn ? $"{Cap(NightWord(nn))} overnight." : "";
    }

    // ───────── precipitation ─────────

    static Wet Kind(HourPoint h)
    {
        var byCode = h.Code switch
        {
            51 or 53 or 55 => Wet.Drizzle,
            56 or 57 or 66 or 67 => Wet.Freezing,
            61 or 63 or 65 or 80 or 81 or 82 => Wet.Rain,
            71 or 73 or 75 or 77 or 85 or 86 => Wet.Snow,
            95 or 96 or 99 => Wet.Thunder,
            _ => Wet.None,
        };
        if (byCode != Wet.None) return byCode;
        if (double.IsFinite(h.Snow) && h.Snow >= 0.1) return Wet.Snow;
        if (double.IsFinite(h.Precip) && h.Precip >= 0.3) return Wet.Rain;
        return Wet.None;
    }

    static bool IsWetHour(HourPoint h)
    {
        var k = Kind(h);
        if (k == Wet.None) return false;
        // A wet code with a low chance (the model's "maybe") doesn't count; an unknown chance does.
        return !double.IsFinite(h.PrecipChance) || h.PrecipChance >= 30 || (double.IsFinite(h.Precip) && h.Precip >= 0.3) || (double.IsFinite(h.Snow) && h.Snow >= 0.2);
    }

    static string PrecipSentence(List<HourPoint> hrs, Units u, bool clock24, bool isToday)
    {
        var wet = hrs.Where(IsWetHour).ToList();
        if (wet.Count == 0) return "";
        var kinds = wet.Select(Kind).ToList();
        bool snow = kinds.Contains(Wet.Snow);
        bool liquid = kinds.Any(k => k is Wet.Rain or Wet.Drizzle);
        bool freezing = kinds.Contains(Wet.Freezing);
        bool thunder = kinds.Contains(Wet.Thunder);
        double snowTotal = wet.Sum(h => double.IsFinite(h.Snow) ? h.Snow : 0);
        double rainTotal = wet.Sum(h => double.IsFinite(h.Precip) ? h.Precip : 0);
        double snowRate = wet.Select(h => double.IsFinite(h.Snow) ? h.Snow : 0).DefaultIfEmpty(0).Max();
        double rainRate = wet.Select(h => double.IsFinite(h.Precip) ? h.Precip : 0).DefaultIfEmpty(0).Max();

        string noun;
        if (thunder && !snow) noun = "showers and thunderstorms";
        else if (freezing) noun = snow ? "freezing rain and snow" : "freezing rain";
        else if (snow && liquid) noun = "rain and snow";
        else if (snow) noun = (snowRate < 1 ? "light " : snowRate > 2.5 ? "heavy " : "") + "snow";
        else if (kinds.All(k => k == Wet.Drizzle)) noun = "drizzle";
        else noun = (rainRate < 1 ? "light " : rainRate > 4 ? "heavy " : "") + "rain";

        // Timing within the hours being described.
        var first = wet[0].Time;
        var lastEnd = wet[^1].Time.AddHours(1);
        var windowStart = hrs[0].Time;
        var windowEnd = hrs[^1].Time.AddHours(1);
        bool fromStart = first <= windowStart;
        bool toEnd = lastEnd >= windowEnd;
        string when = fromStart && toEnd ? (!isToday ? "throughout the day" : windowStart.Hour >= 17 ? "through tonight" : "through the rest of the day")
            : fromStart ? "before " + Clock(lastEnd, clock24)
            : toEnd ? "after " + Clock(first, clock24)
            : $"between {Clock(first, clock24)} and {Clock(lastEnd, clock24)}";

        double chance = wet.Select(h => h.PrecipChance).Where(double.IsFinite).DefaultIfEmpty(double.NaN).Max();
        string sentence = !double.IsFinite(chance) || chance >= 80 ? $"{Cap(noun)} {when}"
            : chance >= 60 ? $"{Cap(noun)} likely {when}"
            : $"A chance of {noun} {when}";

        if (snow && snowTotal >= 0.3) sentence += " with " + SnowAmount(snowTotal, u) + " possible";
        else if (!snow && rainTotal >= 1) sentence += " with " + RainAmount(rainTotal, u) + " possible";
        return sentence;
    }

    /// <summary>"1–2 inches", "less than an inch", "3–5 cm".</summary>
    public static string SnowAmount(double cm, Units u)
    {
        if (u.Precip == PrecipUnit.Inch)
        {
            double inch = cm / 2.54;
            if (inch < 1) return "up to an inch";
            int lo = (int)Math.Floor(inch), hi = (int)Math.Ceiling(inch);
            if (hi == lo) hi = lo + 1;
            if (inch >= 6) { lo = (int)Math.Floor(inch / 2) * 2; hi = lo + 2 + (inch >= 12 ? 2 : 0); }
            return $"{lo}–{hi} inches";
        }
        if (cm < 1) return "up to 1 cm";
        int l = (int)Math.Floor(cm), h = (int)Math.Ceiling(cm);
        if (h == l) h = l + 1;
        if (cm >= 10) { l = (int)Math.Floor(cm / 5) * 5; h = l + 5; }
        return $"{l}–{h} cm";
    }

    /// <summary>"around 0.3 in", "around 6 mm".</summary>
    public static string RainAmount(double mm, Units u)
    {
        if (u.Precip == PrecipUnit.Inch)
        {
            double inch = mm / 25.4;
            return inch < 0.1 ? "under a tenth of an inch" : "around " + inch.ToString(inch < 1 ? "0.0#" : "0.#", CultureInfo.InvariantCulture) + " in";
        }
        return "around " + Math.Round(mm).ToString("0", CultureInfo.InvariantCulture) + " mm";
    }

    // ───────── wind ─────────

    static readonly string[] Points8 = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };

    /// <summary>"winds NW 10–15 mph gusting to 25" (lower case: it may follow the precipitation), or "" when light.</summary>
    static string WindPhrase(List<HourPoint> hrs, DayPoint day, Units u)
    {
        var winds = hrs.Where(h => double.IsFinite(h.Wind)).ToList();
        double max = winds.Count > 0 ? winds.Max(h => h.Wind) : day.WindMax;
        if (!double.IsFinite(max) || max < 15) return "";
        var speeds = winds.Select(h => h.Wind).OrderBy(x => x).ToList();
        double typical = speeds.Count > 0 ? speeds[speeds.Count / 2] : max * 0.6;

        string dir = "";
        double sx = 0, sy = 0;
        foreach (var h in winds.Where(h => double.IsFinite(h.WindDir)))
        {
            double r = h.WindDir * Math.PI / 180;
            sx += Math.Sin(r) * h.Wind; sy += Math.Cos(r) * h.Wind;
        }
        if (sx != 0 || sy != 0)
        {
            double deg = (Math.Atan2(sx, sy) * 180 / Math.PI + 360) % 360;
            dir = Points8[(int)Math.Round(deg / 45) % 8];
        }
        else if (double.IsFinite(day.WindDir)) dir = Points8[(int)Math.Round(((day.WindDir % 360) + 360) % 360 / 45) % 8];

        double step = u.Wind == WindUnit.Ms ? 1 : 5;
        double R(double kmh) => Math.Max(step, Math.Round(u.ToWind(kmh) / step) * step);
        double lo = R(typical), hi = R(max);
        string range = lo >= hi ? $"around {hi:0}" : $"{lo:0}–{hi:0}";
        string s = "winds " + (dir.Length > 0 ? dir + " " : "") + range + " " + u.WindLabel;

        double gust = hrs.Where(h => double.IsFinite(h.Gusts)).Select(h => h.Gusts).DefaultIfEmpty(day.GustMax).Max();
        if (double.IsFinite(gust) && gust >= 30 && gust >= max + 10) s += $" gusting to {R(gust):0}";
        return s;
    }

    // ───────── feels like ─────────

    static string FeelsSentence(List<HourPoint> hrs, Units u, bool isToday)
    {
        if (hrs.Count == 0) return "";
        var late = hrs.Where(h => (h.Time.Hour >= 18 || h.Time.Date > hrs[0].Time.Date) && double.IsFinite(h.FeelsLike) && double.IsFinite(h.Temp)).ToList();
        if (late.Count > 0)
        {
            double feels = late.Min(h => h.FeelsLike), temp = late.Min(h => h.Temp);
            if (feels <= temp - 2) return $"Feels like {TempU(u, feels)} {(isToday ? "tonight" : "in the evening")}.";
        }
        var warm = hrs.Where(h => h.Time.Date == hrs[0].Time.Date && h.Time.Hour is >= 11 and < 18 && double.IsFinite(h.FeelsLike) && double.IsFinite(h.Temp)).ToList();
        if (warm.Count > 0)
        {
            double feels = warm.Max(h => h.FeelsLike), temp = warm.Max(h => h.Temp);
            if (feels >= 27 && feels >= temp + 2) return $"Feels like {TempU(u, feels)} in the afternoon.";
            double cold = warm.Min(h => h.FeelsLike), t2 = warm.Min(h => h.Temp);
            if (cold <= t2 - 4) return $"Wind chill near {TempU(u, cold)} during the day.";
        }
        return "";
    }

    static string TempU(Units u, double c) =>
        (Math.Round(u.ToTemp(c)) + 0.0).ToString("0", CultureInfo.CurrentCulture) + (u.Temp == TempUnit.Fahrenheit ? "°F" : "°C");

    static string Cap(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
}
