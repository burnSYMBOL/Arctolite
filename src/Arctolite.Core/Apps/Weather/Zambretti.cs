namespace Arctolite.Core.Apps.Weather;

/// <summary>Which way the pressure is going over the last three hours.</summary>
public enum PressureTrend { Falling, Steady, Rising }

/// <summary>A Zambretti forecast: the dial letter (A–Z), its words, and whether the pressure was off the dial.</summary>
public sealed record ZambrettiForecast(char Letter, string Text, bool Exceptional, PressureTrend Trend, double SeaLevelHpa);

/// <summary>
/// The Zambretti forecaster (Negretti &amp; Zambra, 1915): a 12-hour local forecast from the sea-level pressure, its
/// 3-hour trend, the season and, optionally, the wind direction. About 90% right in temperate places in its own
/// trials; best in the mid-latitudes, less useful in the tropics. Works entirely offline.
/// This follows the widely used dial reading (beteljuice.com's JavaScript, after the original instrument).
/// </summary>
public static class Zambretti
{
    /// <summary>The dial's range in hPa.</summary>
    public const double Top = 1050, Bottom = 950;
    /// <summary>A change of at least this much in three hours counts as rising or falling (0.05 inHg).</summary>
    public const double TrendThreshold = 1.6;

    static readonly string[] Texts =
    {
        "Settled fine", "Fine weather", "Becoming fine", "Fine, becoming less settled", "Fine, possible showers",
        "Fairly fine, improving", "Fairly fine, possible showers early", "Fairly fine, showery later", "Showery early, improving",
        "Changeable, mending", "Fairly fine, showers likely", "Rather unsettled, clearing later", "Unsettled, probably improving",
        "Showery, bright intervals", "Showery, becoming less settled", "Changeable, some rain", "Unsettled, short fine intervals",
        "Unsettled, rain later", "Unsettled, some rain", "Mostly very unsettled", "Occasional rain, worsening",
        "Rain at times, very unsettled", "Rain at frequent intervals", "Rain, very unsettled", "Stormy, may improve", "Stormy, much rain",
    };

    // For each of the 22 bands of the dial (low to high pressure), the forecast (index into Texts) by trend.
    static readonly int[] Rising = { 25, 25, 25, 24, 24, 19, 16, 12, 11, 9, 8, 6, 5, 2, 1, 1, 0, 0, 0, 0, 0, 0 };
    static readonly int[] Steady = { 25, 25, 25, 25, 25, 25, 23, 23, 22, 18, 15, 13, 10, 4, 1, 1, 0, 0, 0, 0, 0, 0 };
    static readonly int[] Falling = { 25, 25, 25, 25, 25, 25, 25, 25, 23, 23, 21, 20, 17, 14, 7, 3, 1, 1, 1, 0, 0, 0 };

    // Wind corrections (% of the dial range) for the 16 compass points N, NNE, … NNW, northern hemisphere.
    static readonly double[] WindNorth = { 6, 5, 5, 2, -0.5, -2, -5, -8.5, -12, -10, -6, -4.5, -3, -0.5, 1.5, 3 };

    public static string TextFor(char letter) => Texts[Math.Clamp(letter - 'A', 0, 25)];

    /// <summary>Rising, falling or steady from the change in hPa over (about) three hours.</summary>
    public static PressureTrend TrendOf(double changeHpaIn3h) =>
        changeHpaIn3h >= TrendThreshold ? PressureTrend.Rising : changeHpaIn3h <= -TrendThreshold ? PressureTrend.Falling : PressureTrend.Steady;

    /// <summary>
    /// The trend from a pressure history (time, hPa): the newest reading against the one nearest three hours before
    /// it (at least 2 hours back). Null when there isn't enough history yet.
    /// </summary>
    public static (PressureTrend Trend, double Change)? TrendFrom(IReadOnlyList<(DateTime Utc, double Hpa)> history)
    {
        if (history.Count < 2) return null;
        var last = history.MaxBy(h => h.Utc);
        var target = last.Utc.AddHours(-3);
        var old = history.Where(h => h.Utc <= last.Utc.AddHours(-2) && h.Utc >= last.Utc.AddHours(-4.5)).OrderBy(h => Math.Abs((h.Utc - target).TotalMinutes)).FirstOrDefault();
        if (old.Utc == default) return null;
        double change = (last.Hpa - old.Hpa) * 3 / Math.Max(2, (last.Utc - old.Utc).TotalHours);
        return (TrendOf(change), change);
    }

    /// <summary>
    /// Station pressure (what a barometer on your desk reads) to sea-level pressure, which the dial needs
    /// (the barometric formula with the temperature; 15 °C when unknown).
    /// </summary>
    public static double SeaLevel(double stationHpa, double elevationM, double tempC = 15)
    {
        if (!double.IsFinite(elevationM) || Math.Abs(elevationM) < 0.5) return stationHpa;
        double t = (double.IsFinite(tempC) ? tempC : 15) + 273.15;
        return stationHpa * Math.Pow(1 - 0.0065 * elevationM / (t + 0.0065 * elevationM), -5.257);
    }

    /// <summary>
    /// The forecast. <paramref name="seaLevelHpa"/>: pressure reduced to sea level; <paramref name="month"/>: 1–12;
    /// <paramref name="windFromDegrees"/>: where the wind blows from (null when unknown); <paramref name="northern"/>:
    /// the hemisphere (the seasons and winds swap in the south).
    /// </summary>
    public static ZambrettiForecast Forecast(double seaLevelHpa, PressureTrend trend, int month, double? windFromDegrees = null, bool northern = true)
    {
        double range = Top - Bottom, p = seaLevelHpa;
        if (windFromDegrees is { } w && double.IsFinite(w))
        {
            int point = (int)Math.Round(((w % 360) + 360) % 360 / 22.5) % 16;
            // In the south the corrections are mirrored: a southerly there acts like a northerly here.
            if (!northern) point = (point + 8) % 16;
            p += WindNorth[point] / 100 * range;
        }
        bool summer = month is >= 4 and <= 9;
        if (summer == northern)
        {
            if (trend == PressureTrend.Rising) p += 7.0 / 100 * range;
            else if (trend == PressureTrend.Falling) p -= 7.0 / 100 * range;
        }
        if (p >= Top) p = Top - 1;
        int option = (int)Math.Floor((p - Bottom) / (range / 22));
        bool exceptional = false;
        if (option < 0) { option = 0; exceptional = true; }
        if (option > 21) { option = 21; exceptional = true; }
        int idx = (trend switch { PressureTrend.Rising => Rising, PressureTrend.Falling => Falling, _ => Steady })[option];
        return new ZambrettiForecast((char)('A' + idx), Texts[idx], exceptional, trend, seaLevelHpa);
    }
}
