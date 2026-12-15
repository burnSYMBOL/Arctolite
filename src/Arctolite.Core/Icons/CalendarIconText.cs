using System.Globalization;

namespace Arctolite.Core.Icons;

// NO UI here: compiled into the tests.

/// <summary>What the live Calendar icon shows for one day: the weekday as iOS writes it ("MON") and the day ("7").</summary>
public sealed record CalendarIconFace(DateOnly Date, string Weekday, string Day, string Spoken);

/// <summary>
/// The text on the Calendar app's live icon (3.11), drawn for today's local date like iOS's Calendar icon: the weekday
/// abbreviated in capitals on top ("MON"), the day of the month big below ("7"). In the person's language, as Windows
/// formats dates. When to draw it again: at the next local midnight, and after sleep or a time-zone change.
/// </summary>
public static class CalendarIconText
{
    /// <summary>The longest weekday that still fits at full size; longer ones are drawn smaller.</summary>
    public const int FitsAtFullSize = 4;

    public static CalendarIconFace For(DateTime local, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        var date = DateOnly.FromDateTime(local);
        var fmt = culture.DateTimeFormat;
        // "Mon" → "MON"; some languages end abbreviations with a full stop ("lun.") that iOS leaves out.
        var abbr = fmt.GetAbbreviatedDayName(local.DayOfWeek).Trim().TrimEnd('.').Trim();
        if (abbr.Length == 0) abbr = fmt.GetDayName(local.DayOfWeek);
        var weekday = abbr.ToUpper(culture);
        // The day as a plain number in the culture's own calendar (Gregorian for nearly everyone).
        var day = fmt.Calendar.GetDayOfMonth(local).ToString(CultureInfo.InvariantCulture);
        var spoken = local.ToString("dddd d MMMM", culture);
        return new CalendarIconFace(date, weekday, day, spoken);
    }

    /// <summary>How much smaller to draw a weekday longer than <see cref="FitsAtFullSize"/> letters (1 = full size).</summary>
    public static double WeekdayScale(string weekday) =>
        weekday.Length <= FitsAtFullSize ? 1 : Math.Max(0.5, (double)FitsAtFullSize / weekday.Length);

    /// <summary>The next local midnight after <paramref name="local"/> (when the icon turns to the next day).</summary>
    public static DateTime NextMidnight(DateTime local) => local.Date.AddDays(1);

    /// <summary>
    /// How long to wait before checking the date again: until just after the next midnight, but at most an hour (a
    /// timer can drift or be held up by sleep; resume and time-zone changes are also caught by their own events).
    /// </summary>
    public static TimeSpan UntilNextCheck(DateTime local)
    {
        var wait = NextMidnight(local) - local + TimeSpan.FromSeconds(1);
        return wait > TimeSpan.FromHours(1) ? TimeSpan.FromHours(1) : wait < TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : wait;
    }

    /// <summary>The icon drawn for <paramref name="shown"/> is out of date at <paramref name="local"/>.</summary>
    public static bool IsStale(DateOnly shown, DateTime local) => shown != DateOnly.FromDateTime(local);
}
