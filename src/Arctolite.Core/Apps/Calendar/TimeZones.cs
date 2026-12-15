using System.Collections.Concurrent;
using System.Globalization;

namespace Arctolite.Core.Apps.Calendar;

/// <summary>Reading iCalendar dates ("20261204", "20261204T090000", "20261204T090000Z") and durations ("-PT15M").</summary>
public static class IcsDate
{
    public static bool TryParse(string? s, out DateTime value, out bool isDate, out bool isUtc)
    {
        value = default; isDate = false; isUtc = false;
        if (string.IsNullOrWhiteSpace(s)) return false;
        s = s.Trim();
        if (s.EndsWith('Z') || s.EndsWith('z')) { isUtc = true; s = s[..^1]; }
        if (s.Length == 8 && DateTime.TryParseExact(s, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out value))
        {
            isDate = true; isUtc = false;
            return true;
        }
        string[] formats = { "yyyyMMdd'T'HHmmss", "yyyyMMdd'T'HHmm", "yyyy-MM-dd'T'HH:mm:ss", "yyyyMMdd'T'HHmmss.fff" };
        if (DateTime.TryParseExact(s, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out value))
        {
            value = DateTime.SpecifyKind(value, isUtc ? DateTimeKind.Utc : DateTimeKind.Unspecified);
            return true;
        }
        return false;
    }

    /// <summary>"P1D", "-PT15M", "PT1H30M", "P2W": a signed time span.</summary>
    public static bool TryParseDuration(string? s, out TimeSpan span)
    {
        span = TimeSpan.Zero;
        if (string.IsNullOrWhiteSpace(s)) return false;
        s = s.Trim().ToUpperInvariant();
        int sign = 1, i = 0;
        if (s[0] is '+' or '-') { if (s[0] == '-') sign = -1; i = 1; }
        if (i >= s.Length || s[i] != 'P') return false;
        i++;
        bool time = false;
        long seconds = 0;
        int num = -1;
        for (; i < s.Length; i++)
        {
            char c = s[i];
            if (c == 'T') { time = true; continue; }
            if (char.IsDigit(c)) { num = (num < 0 ? 0 : num) * 10 + (c - '0'); continue; }
            if (num < 0) return false;
            seconds += c switch
            {
                'W' => num * 7L * 86400,
                'D' => num * 86400L,
                'H' when time => num * 3600L,
                'M' when time => num * 60L,
                'S' when time => num,
                _ => 0,
            };
            num = -1;
        }
        span = TimeSpan.FromSeconds(sign * seconds);
        return true;
    }

    public static string FormatDuration(TimeSpan t)
    {
        var sign = t < TimeSpan.Zero ? "-" : "";
        t = t.Duration();
        if (t.Ticks % TimeSpan.TicksPerDay == 0) return $"{sign}P{(int)t.TotalDays}D";
        var s = $"{sign}P";
        if (t.Days > 0) s += t.Days + "D";
        s += "T";
        if (t.Hours > 0) s += t.Hours + "H";
        if (t.Minutes > 0) s += t.Minutes + "M";
        if (t.Seconds > 0 || s.EndsWith('T')) s += t.Seconds + "S";
        return s;
    }
}

/// <summary>
/// Finds a time zone from whatever a calendar file calls it: an IANA name ("Europe/Berlin"), a Windows name
/// ("W. Europe Standard Time"), Outlook's display names ("(UTC+01:00) Amsterdam, Berlin..."), prefixed names
/// ("/mozilla.org/20050126_1/Europe/Berlin") or a time zone saved by this app. Results are cached.
/// </summary>
public static class TimeZoneMap
{
    static readonly ConcurrentDictionary<string, TimeZoneInfo?> Cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The time zone, or null when the name means nothing here (callers then fall back to local time).</summary>
    public static TimeZoneInfo? Find(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        return Cache.GetOrAdd(id.Trim().Trim('"'), Resolve);
    }

    static TimeZoneInfo? Resolve(string id)
    {
        if (id is "UTC" or "Z" or "GMT" or "Etc/UTC" or "Etc/GMT" or "Coordinated Universal Time" || id.Equals("utc", StringComparison.OrdinalIgnoreCase)) return TimeZoneInfo.Utc;
        // A zone this app saved (TimeZoneInfo.ToSerializedString): "Id;offset;name;...".
        if (id.Contains(';'))
        {
            try { return TimeZoneInfo.FromSerializedString(id); } catch { }
        }
        if (TryId(id) is { } direct) return direct;
        // "/mozilla.org/20050126_1/Europe/Berlin", "/softwarestudio.org/Tzfile/Europe/Berlin": try shorter tails.
        if (id.Contains('/'))
        {
            var parts = id.Split('/', StringSplitOptions.RemoveEmptyEntries);
            for (int i = 1; i < parts.Length - 1; i++)
                if (TryId(string.Join('/', parts.Skip(i))) is { } tail) return tail;
        }
        // Outlook display names: "(UTC+01:00) Amsterdam, Berlin, Bern, Rome, Stockholm, Vienna".
        try
        {
            foreach (var z in TimeZoneInfo.GetSystemTimeZones())
                if (string.Equals(z.DisplayName, id, StringComparison.OrdinalIgnoreCase) || string.Equals(z.StandardName, id, StringComparison.OrdinalIgnoreCase))
                    return z;
        }
        catch { }
        if (OutlookNames.TryGetValue(StripOffsetPrefix(id), out var win) && TryId(win) is { } outlook) return outlook;
        return null;
    }

    static string StripOffsetPrefix(string id)
    {
        int close = id.IndexOf(')');
        return id.StartsWith("(UTC", StringComparison.OrdinalIgnoreCase) || id.StartsWith("(GMT", StringComparison.OrdinalIgnoreCase)
            ? (close >= 0 ? id[(close + 1)..].Trim() : id) : id;
    }

    static TimeZoneInfo? TryId(string id)
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById(id); } catch { }
        try
        {
            if (TimeZoneInfo.TryConvertIanaIdToWindowsId(id, out var win)) return TimeZoneInfo.FindSystemTimeZoneById(win);
            if (TimeZoneInfo.TryConvertWindowsIdToIanaId(id, out var iana)) return TimeZoneInfo.FindSystemTimeZoneById(iana);
        }
        catch { }
        return null;
    }

    /// <summary>The IANA name to write into exported files ("Europe/Berlin" for "W. Europe Standard Time").</summary>
    public static string? IanaName(TimeZoneInfo tz)
    {
        if (tz == TimeZoneInfo.Utc || tz.Id is "UTC" or "Etc/UTC") return "UTC";
        if (tz.HasIanaId) return tz.Id;
        return TimeZoneInfo.TryConvertWindowsIdToIanaId(tz.Id, out var iana) ? iana : null;
    }

    /// <summary>A stable name to save with an event: the zone's id, or its serialized form when it's a custom zone.</summary>
    public static string Key(TimeZoneInfo tz)
    {
        if (tz == TimeZoneInfo.Utc) return "UTC";
        try { TimeZoneInfo.FindSystemTimeZoneById(tz.Id); return tz.Id; } catch { }
        return tz.ToSerializedString();
    }

    /// <summary>
    /// Converts a wall-clock time in <paramref name="from"/> (null = floating, already the viewer's time) to
    /// <paramref name="to"/>. Times that don't exist (the hour skipped when clocks go forward) move an hour on.
    /// </summary>
    public static DateTime Convert(DateTime wall, TimeZoneInfo? from, TimeZoneInfo to)
    {
        if (from is null || ReferenceEquals(from, to) || from.Id == to.Id && from.BaseUtcOffset == to.BaseUtcOffset) return DateTime.SpecifyKind(wall, DateTimeKind.Unspecified);
        var w = DateTime.SpecifyKind(wall, DateTimeKind.Unspecified);
        if (from.IsInvalidTime(w)) w = w.AddHours(1);
        try { return DateTime.SpecifyKind(TimeZoneInfo.ConvertTime(w, from, to), DateTimeKind.Unspecified); }
        catch (ArgumentException) { return w; }
    }

    public static DateTime ToUtc(DateTime wall, TimeZoneInfo? from) => DateTime.SpecifyKind(Convert(wall, from ?? TimeZoneInfo.Local, TimeZoneInfo.Utc), DateTimeKind.Utc);

    /// <summary>Common Outlook / Exchange display names (without the "(UTC+hh:mm)" part) mapped to Windows ids.</summary>
    static readonly Dictionary<string, string> OutlookNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Eastern Time (US & Canada)"] = "Eastern Standard Time",
        ["Central Time (US & Canada)"] = "Central Standard Time",
        ["Mountain Time (US & Canada)"] = "Mountain Standard Time",
        ["Pacific Time (US & Canada)"] = "Pacific Standard Time",
        ["Alaska"] = "Alaskan Standard Time",
        ["Hawaii"] = "Hawaiian Standard Time",
        ["Arizona"] = "US Mountain Standard Time",
        ["Atlantic Time (Canada)"] = "Atlantic Standard Time",
        ["Dublin, Edinburgh, Lisbon, London"] = "GMT Standard Time",
        ["Amsterdam, Berlin, Bern, Rome, Stockholm, Vienna"] = "W. Europe Standard Time",
        ["Brussels, Copenhagen, Madrid, Paris"] = "Romance Standard Time",
        ["Belgrade, Bratislava, Budapest, Ljubljana, Prague"] = "Central Europe Standard Time",
        ["Sarajevo, Skopje, Warsaw, Zagreb"] = "Central European Standard Time",
        ["Athens, Bucharest"] = "GTB Standard Time",
        ["Helsinki, Kyiv, Riga, Sofia, Tallinn, Vilnius"] = "FLE Standard Time",
        ["Moscow, St. Petersburg"] = "Russian Standard Time",
        ["Istanbul"] = "Turkey Standard Time",
        ["Jerusalem"] = "Israel Standard Time",
        ["Abu Dhabi, Muscat"] = "Arabian Standard Time",
        ["Chennai, Kolkata, Mumbai, New Delhi"] = "India Standard Time",
        ["Beijing, Chongqing, Hong Kong, Urumqi"] = "China Standard Time",
        ["Kuala Lumpur, Singapore"] = "Singapore Standard Time",
        ["Osaka, Sapporo, Tokyo"] = "Tokyo Standard Time",
        ["Seoul"] = "Korea Standard Time",
        ["Canberra, Melbourne, Sydney"] = "AUS Eastern Standard Time",
        ["Brisbane"] = "E. Australia Standard Time",
        ["Auckland, Wellington"] = "New Zealand Standard Time",
        ["Brasilia"] = "E. South America Standard Time",
        ["Buenos Aires"] = "Argentina Standard Time",
        ["Guadalajara, Mexico City, Monterrey"] = "Central Standard Time (Mexico)",
        ["Coordinated Universal Time"] = "UTC",
        ["Johannesburg"] = "South Africa Standard Time",
        ["Harare, Pretoria"] = "South Africa Standard Time",
        ["Cairo"] = "Egypt Standard Time",
        ["Nairobi"] = "E. Africa Standard Time",
        ["Bangkok, Hanoi, Jakarta"] = "SE Asia Standard Time",
        ["Perth"] = "W. Australia Standard Time",
        ["Adelaide"] = "Cen. Australia Standard Time",
    };
}
