using System.Globalization;

namespace Arctolite.Core.Apps.Messages;

/// <summary>Timestamps: reading Phone Link's numbers, and the Apple Messages ways of showing them.</summary>
public static class MessageTimes
{
    static readonly DateTime UnixEpoch = new(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    static readonly DateTime AppleEpoch = new(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// A stored timestamp to UTC, whatever unit it's in. Phone Link uses Windows FILETIME (100 ns ticks since 1601);
    /// the phone's own values are Unix milliseconds; other versions might use seconds, microseconds or .NET ticks.
    /// The size of the number tells them apart (every unit lands in a different range for dates 1990–2100).
    /// </summary>
    public static DateTime FromRaw(long v)
    {
        try
        {
            if (v <= 0) return DateTime.MinValue;
            // Apple's nanoseconds since 2001 (7.6e17 for 2025: an iPhone's own clock). .NET ticks only get that big after 2124.
            if (v >= 670_000_000_000_000_000) return AppleEpoch.AddTicks(v / 100);
            if (v >= 500_000_000_000_000_000) return new DateTime(v, DateTimeKind.Utc);          // .NET ticks (6.3e17 for 2024)
            if (v >= 100_000_000_000_000_000) return DateTime.FromFileTimeUtc(v);                // FILETIME (1.3e17)
            if (v >= 100_000_000_000_000) return UnixEpoch.AddTicks(v * 10);                     // Unix µs (1.7e15)
            if (v >= 100_000_000_000) return UnixEpoch.AddMilliseconds(v);                       // Unix ms (1.7e12)
            return UnixEpoch.AddSeconds(v);                                                      // Unix s (1.7e9)
        }
        catch (ArgumentOutOfRangeException) { return DateTime.MinValue; }
    }

    /// <summary>A database value (number, numeric text or a date string) to UTC.</summary>
    public static DateTime FromValue(object? value) => value switch
    {
        null or DBNull => DateTime.MinValue,
        long l => FromRaw(l),
        int i => FromRaw(i),
        double d => FromRaw((long)d),
        string s when long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) => FromRaw(n),
        string s when DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var t) => t,
        DateTime t => t.Kind == DateTimeKind.Local ? t.ToUniversalTime() : DateTime.SpecifyKind(t, DateTimeKind.Utc),
        _ => DateTime.MinValue,
    };

    /// <summary>"9:41 AM" or "09:41".</summary>
    public static string Clock(DateTime local, bool use24h, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        if (use24h) return local.ToString("HH:mm", culture);
        var am = string.IsNullOrEmpty(culture.DateTimeFormat.AMDesignator) ? CultureInfo.InvariantCulture : culture;
        return local.ToString("h:mm tt", am);
    }

    /// <summary>
    /// The time at the right of a conversation in the list (like iOS): today the clock time, then "Yesterday", a
    /// weekday name within the last week, otherwise the short date.
    /// </summary>
    public static string ListTime(DateTime local, DateTime now, bool use24h, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        var days = (now.Date - local.Date).Days;
        if (days <= 0) return Clock(local, use24h, culture);
        if (days == 1) return "Yesterday";
        if (days < 7) return culture.DateTimeFormat.GetDayName(local.DayOfWeek);
        return local.ToString("d", culture);
    }

    /// <summary>
    /// The centred heading between messages: "Today 9:41 AM", "Yesterday 9:41 AM", "Tuesday 9:41 AM", "Sat, Nov 29
    /// at 9:41 AM", and with the year once it's another year.
    /// </summary>
    public static string Heading(DateTime local, DateTime now, bool use24h, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        var clock = Clock(local, use24h, culture);
        var days = (now.Date - local.Date).Days;
        if (days <= 0) return "Today " + clock;
        if (days == 1) return "Yesterday " + clock;
        if (days < 7) return culture.DateTimeFormat.GetDayName(local.DayOfWeek) + " " + clock;
        if (local.Year == now.Year) return local.ToString("ddd, MMM d", culture) + " at " + clock;
        return local.ToString("MMM d, yyyy", culture) + " at " + clock;
    }

    /// <summary>The exact time shown when a bubble is tapped: "Delivered · Tue, Dec 3, 9:41 AM".</summary>
    public static string Exact(DateTime local, bool use24h, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        return local.ToString("ddd, MMM d, yyyy", culture) + ", " + Clock(local, use24h, culture);
    }
}
