using System.Globalization;

namespace Arctolite.Core.Settings;

// Saved enums: only append (their numbers are on users' disks).

/// <summary>12 or 24 hours on the Home clock, or whatever Windows' region settings say.</summary>
public enum ClockHours { FollowWindows, H12, H24 }
/// <summary>The Home date's look. Custom uses <see cref="TopClockSettings.CustomDate"/>.</summary>
public enum ClockDateStyle { Long, Short, DayMonthYear, MonthDayYear, Iso, Custom }
/// <summary>Where the date sits next to the time.</summary>
public enum ClockDateOrder { Below, Above, Beside }
public enum ClockWeight { Light, Regular, SemiBold, Bold }
/// <summary>The clock's colour: the look's text colour, the (live) accent, one picked colour, or an animated palette.</summary>
public enum ClockColorMode { Follow, Accent, Custom, Animated }
/// <summary>In the top bar's row where it was dragged, or centred across the bar.</summary>
public enum ClockPlacement { Row, Centre }

/// <summary>
/// 3.12: how the Home top bar's clock and date look (right-click or touch and hold the clock, or Settings › Layout ›
/// Home › Clock). Whether the time and the date show at all stays in <see cref="LayoutSettings.ShowClock"/> /
/// <see cref="LayoutSettings.ShowDate"/> (the edit-mode switches use them too).
/// </summary>
public sealed class TopClockSettings
{
    public const double DefaultSize = 34, MinSize = 16, MaxSize = 96;

    public ClockHours Hours { get; set; } = ClockHours.FollowWindows;
    public bool Seconds { get; set; }
    /// <summary>Long ("Monday, December 7") is what every version before 3.12 showed.</summary>
    public ClockDateStyle DateStyle { get; set; } = ClockDateStyle.Long;
    /// <summary>A .NET date pattern ("ddd d MMM yyyy"); only used with <see cref="ClockDateStyle.Custom"/>.</summary>
    public string CustomDate { get; set; } = "ddd d MMM yyyy";
    public ClockDateOrder Order { get; set; } = ClockDateOrder.Below;
    /// <summary>A font family name, or null for Arctolite's display font (San Francisco / Inter).</summary>
    public string? Font { get; set; }
    public ClockWeight Weight { get; set; } = ClockWeight.SemiBold;
    /// <summary>The time's size in px (before Arctolite's text scale); the date is sized from it.</summary>
    public double Size { get; set; } = DefaultSize;
    public ClockColorMode ColorMode { get; set; } = ClockColorMode.Follow;
    public string CustomColor { get; set; } = "#FFFFFFFF";
    public AccentPalette Palette { get; set; } = AccentPalette.Gemini;
    public bool Shadow { get; set; }
    public ClockPlacement Placement { get; set; } = ClockPlacement.Row;
}

/// <summary>
/// The Home clock's rules (no WPF, unit-tested): the time and date patterns for each choice, checking a custom
/// pattern while it's typed, the date's size, where the clock can go, and repairing saved values.
/// </summary>
public static class TopClock
{
    public const int MaxPattern = 64;

    /// <summary>The date presets, in the order the sheet shows them (Custom last).</summary>
    public static readonly ClockDateStyle[] Presets =
        { ClockDateStyle.Short, ClockDateStyle.Long, ClockDateStyle.DayMonthYear, ClockDateStyle.MonthDayYear, ClockDateStyle.Iso, ClockDateStyle.Custom };

    /// <summary>
    /// The time pattern. Follow Windows uses the region's short time (long time with seconds); 12 h / 24 h keep the
    /// region's separator and AM/PM words but force the hour style.
    /// </summary>
    public static string TimePattern(ClockHours hours, bool seconds, CultureInfo culture)
    {
        var dtf = culture.DateTimeFormat;
        if (hours == ClockHours.FollowWindows)
        {
            var p = seconds ? dtf.LongTimePattern : dtf.ShortTimePattern;
            if (string.IsNullOrWhiteSpace(p)) p = seconds ? "HH:mm:ss" : "HH:mm";
            // Some regions' long time has no seconds (or short time has them): make it match the switch.
            if (seconds && !p.Contains('s')) p = Uses12(dtf.ShortTimePattern) ? "h:mm:ss tt" : "HH:mm:ss";
            if (!seconds && p.Contains('s')) p = Uses12(p) ? "h:mm tt" : "HH:mm";
            return p;
        }
        if (hours == ClockHours.H24) return seconds ? "HH:mm:ss" : "HH:mm";
        // 12 h: AM/PM after, unless the region has no AM/PM words (then the plain 12-hour time).
        bool ampm = !string.IsNullOrEmpty(dtf.AMDesignator);
        return (seconds ? "h:mm:ss" : "h:mm") + (ampm ? " tt" : "");
    }

    /// <summary>True when a time pattern shows a 12-hour clock.</summary>
    public static bool Uses12(string? pattern) => !string.IsNullOrEmpty(pattern) && pattern.Contains('h') && !pattern.Contains('H');

    /// <summary>The date pattern for a preset (Custom: the custom pattern when it's valid, otherwise Long).</summary>
    public static string DatePattern(ClockDateStyle style, string? custom) => style switch
    {
        ClockDateStyle.Short => "ddd d MMM",
        ClockDateStyle.DayMonthYear => "dd'/'MM'/'yyyy", // a real slash, not the region's date separator
        ClockDateStyle.MonthDayYear => "MM'/'dd'/'yyyy",
        ClockDateStyle.Iso => "yyyy'-'MM'-'dd",
        ClockDateStyle.Custom when Validate(custom) is null => custom!.Trim(),
        _ => "dddd, MMMM d",
    };

    /// <summary>
    /// Checks a custom date pattern: null when it's fine, otherwise a short reason to show under the box. It must
    /// format (balanced quotes, no lone '%' or '\'), be short, and show at least one part of the date.
    /// </summary>
    public static string? Validate(string? pattern)
    {
        if (string.IsNullOrWhiteSpace(pattern)) return "Type a pattern, for example ddd d MMM yyyy.";
        var p = pattern.Trim();
        if (p.Length > MaxPattern) return $"Keep it under {MaxPattern} characters.";
        if (p.Any(char.IsControl)) return "Line breaks and tabs can't be used.";
        if (!HasDatePart(p)) return "Add a day (d), month (M) or year (y).";
        try
        {
            // A single letter is a standard format ("d" = short date) — fine, but some single letters aren't.
            _ = new DateTime(2026, 12, 7, 9, 41, 5).ToString(p, CultureInfo.InvariantCulture);
            _ = new DateTime(2026, 12, 7, 9, 41, 5).ToString(p, CultureInfo.CurrentCulture);
        }
        catch (FormatException) { return "That pattern can't be read. Check quotes ('text') and % or \\ signs."; }
        return null;
    }

    /// <summary>Whether a pattern has an unquoted d, M or y (a pattern of only literals would be a fixed text).</summary>
    public static bool HasDatePart(string p)
    {
        bool quoted = false; char q = '\0';
        for (int i = 0; i < p.Length; i++)
        {
            char c = p[i];
            if (quoted) { if (c == q) quoted = false; continue; }
            if (c is '\'' or '"') { quoted = true; q = c; continue; }
            if (c == '\\') { i++; continue; }
            if (c is 'd' or 'M' or 'y') return true;
        }
        return false;
    }

    /// <summary>Formats safely: a pattern that throws falls back to the long date.</summary>
    public static string Format(DateTime t, string pattern, CultureInfo culture)
    {
        try { return t.ToString(pattern, culture); }
        catch (FormatException) { return t.ToString("dddd, MMMM d", culture); }
    }

    public static string Time(DateTime t, TopClockSettings s, CultureInfo culture) => Format(t, TimePattern(s.Hours, s.Seconds, culture), culture);
    public static string Date(DateTime t, TopClockSettings s, CultureInfo culture) => Format(t, DatePattern(s.DateStyle, s.CustomDate), culture);

    /// <summary>The date's size for a time size (15 px with the usual 34 px time, never below 11 px).</summary>
    public static double DateSize(double timeSize) => Math.Max(11, Math.Round(timeSize * 15 / 34 * 2) / 2);

    /// <summary>
    /// Centred only works while the middle of the bar is free: with the search bar in the top bar (it sits there) or
    /// while editing (the clock is a movable item in the row), it stays in its row.
    /// </summary>
    public static bool Centred(ClockPlacement p, bool searchInTopBar, bool editing) => p == ClockPlacement.Centre && !searchInTopBar && !editing;

    /// <summary>Moves the clock to the start of the left group (left) or the end of the right group (right).</summary>
    public static void MoveTo(List<string> left, List<string> right, bool toRight)
    {
        left.RemoveAll(k => k == TopBarKeys.Clock);
        right.RemoveAll(k => k == TopBarKeys.Clock);
        if (toRight) right.Add(TopBarKeys.Clock);
        else left.Insert(0, TopBarKeys.Clock);
    }

    /// <summary>Repairs a loaded or imported value (never null, every enum known, size in range, valid colour).</summary>
    public static TopClockSettings Sanitize(TopClockSettings? s)
    {
        s ??= new TopClockSettings();
        static T E<T>(T v, T fallback) where T : struct, Enum => Enum.IsDefined(v) ? v : fallback;
        s.Hours = E(s.Hours, ClockHours.FollowWindows);
        s.DateStyle = E(s.DateStyle, ClockDateStyle.Long);
        s.Order = E(s.Order, ClockDateOrder.Below);
        s.Weight = E(s.Weight, ClockWeight.SemiBold);
        s.ColorMode = E(s.ColorMode, ClockColorMode.Follow);
        s.Palette = E(s.Palette, AccentPalette.Gemini);
        s.Placement = E(s.Placement, ClockPlacement.Row);
        s.Size = double.IsFinite(s.Size) ? Math.Clamp(s.Size, TopClockSettings.MinSize, TopClockSettings.MaxSize) : TopClockSettings.DefaultSize;
        s.CustomColor = SettingsSanitizer.IsColor(s.CustomColor) ? s.CustomColor.ToUpperInvariant() : "#FFFFFFFF";
        s.CustomDate = (s.CustomDate ?? "").Trim();
        if (s.CustomDate.Length > MaxPattern) s.CustomDate = s.CustomDate[..MaxPattern];
        if (s.DateStyle == ClockDateStyle.Custom && Validate(s.CustomDate) is not null) s.DateStyle = ClockDateStyle.Long;
        if (string.IsNullOrWhiteSpace(s.CustomDate)) s.CustomDate = "ddd d MMM yyyy";
        s.Font = string.IsNullOrWhiteSpace(s.Font) ? null : s.Font.Trim();
        if (s.Font is { Length: > 100 } || s.Font?.Any(char.IsControl) == true) s.Font = null;
        return s;
    }
}
