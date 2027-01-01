using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;

namespace Arctolite.Core.Apps.Memos;

/// <summary>One recording: its file, title, length and (when deleted) when it went to Recently Deleted.</summary>
public sealed class Memo
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];
    /// <summary>The audio file's name in the recordings folder (or a full path for a recording kept elsewhere).</summary>
    public string File { get; set; } = "";
    public string Title { get; set; } = "";
    public DateTimeOffset Created { get; set; } = DateTimeOffset.Now;
    /// <summary>Length in seconds.</summary>
    public double Duration { get; set; }
    public bool Favorite { get; set; }
    /// <summary>When it was deleted (null: not deleted). Removed for good after <see cref="RecentlyDeleted.Days"/> days.</summary>
    public DateTimeOffset? Deleted { get; set; }
    /// <summary>The text from "Transcribe" (null until transcribed).</summary>
    public string? Transcript { get; set; }
    /// <summary>Play with "Enhance" on (a cleaned-up copy is made and kept in the cache).</summary>
    public bool Enhance { get; set; }
    /// <summary>Jump over quiet parts while playing.</summary>
    public bool SkipSilence { get; set; }
    /// <summary>Playback speed for this recording.</summary>
    public double Speed { get; set; } = 1;
    /// <summary>The folder it's in (null: none).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Folder { get; set; }
    /// <summary>The language spoken in it (null: the one in Settings).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Language { get; set; }
    /// <summary>Marked places, in order.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<MemoMarker>? Markers { get; set; }
}

/// <summary>A marked place in a recording.</summary>
public sealed class MemoMarker { public double At { get; set; } public string Name { get; set; } = ""; }

/// <summary>The memos list and the settings (memos.json in the app's data folder).</summary>
public sealed class MemoData
{
    public List<Memo> Memos { get; set; } = new();
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<string>? Folders { get; set; }
}

/// <summary>Names: the default title (date and time, never a place) and safe, unique file names.</summary>
public static class MemoNames
{
    /// <summary>"5 December 2026 at 15:42" in the region's format (the year left out for this year).</summary>
    public static string DefaultTitle(DateTime when, DateTime now, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        var dtf = culture.DateTimeFormat;
        // MonthDayPattern ("MMMM d" / "d MMMM") for this year, LongDatePattern without the weekday otherwise.
        string date = when.Year == now.Year ? when.ToString(dtf.MonthDayPattern, culture) : when.ToString(LongDateNoWeekday(dtf), culture);
        return date + " " + When(culture) + " " + when.ToString(dtf.ShortTimePattern, culture);
    }

    static string When(CultureInfo c) => c.TwoLetterISOLanguageName switch
    {
        "de" => "um", "fr" => "à", "es" => "a las", "it" => "alle", "nl" => "om", "pt" => "às", _ => "at",
    };

    static string LongDateNoWeekday(DateTimeFormatInfo dtf)
    {
        var p = dtf.LongDatePattern;
        // Drop "dddd, " / ", dddd" style weekday parts.
        p = System.Text.RegularExpressions.Regex.Replace(p, @"dddd[,.]?\s*|\s*,?\s*dddd", "").Trim(' ', ',');
        return p.Length == 0 ? "d MMMM yyyy" : p;
    }

    /// <summary>"Recording 2026-12-05 15.42.10.m4a", with " 2", " 3"… when the name is taken.</summary>
    public static string FileName(DateTime when, string extension, Func<string, bool> exists)
    {
        var baseName = $"Recording {when:yyyy-MM-dd HH.mm.ss}";
        var name = baseName + extension;
        for (int i = 2; exists(name); i++) name = $"{baseName} {i}{extension}";
        return name;
    }

    /// <summary>A title made safe as a file name (for "Save a copy as…" and sharing).</summary>
    public static string SafeFileName(string title)
    {
        var bad = new HashSet<char>("<>:\"/\\|?*");
        var sb = new StringBuilder();
        foreach (var c in title) sb.Append(c < 32 || bad.Contains(c) ? '-' : c);
        var s = sb.ToString().Trim().TrimEnd('.');
        if (s.Length > 100) s = s[..100].TrimEnd();
        return s.Length == 0 ? "Recording" : s;
    }

    /// <summary>"Copy" title for Duplicate: "Title copy", "Title copy 2"…</summary>
    public static string CopyTitle(string title, IEnumerable<string> taken)
    {
        var set = new HashSet<string>(taken, StringComparer.CurrentCultureIgnoreCase);
        var t = title + " copy";
        for (int i = 2; set.Contains(t); i++) t = $"{title} copy {i}";
        return t;
    }
}

/// <summary>Recently Deleted: deleted recordings stay 30 days, then they're removed for good.</summary>
public static class RecentlyDeleted
{
    public const int Days = 30;

    public static bool IsExpired(Memo m, DateTimeOffset now) => m.Deleted is { } d && now - d >= TimeSpan.FromDays(Days);

    /// <summary>Whole days left before removal (at least 0).</summary>
    public static int DaysLeft(Memo m, DateTimeOffset now)
    {
        if (m.Deleted is not { } d) return Days;
        var left = d.AddDays(Days) - now;
        return left <= TimeSpan.Zero ? 0 : (int)Math.Ceiling(left.TotalDays);
    }

    /// <summary>"29 days", "1 day", "Today".</summary>
    public static string Label(Memo m, DateTimeOffset now)
    {
        int d = DaysLeft(m, now);
        return d <= 0 ? "Today" : d == 1 ? "1 day" : $"{d} days";
    }

    /// <summary>The expired ones (to delete their files), removed from <paramref name="memos"/>.</summary>
    public static List<Memo> Purge(List<Memo> memos, DateTimeOffset now)
    {
        var gone = memos.Where(m => IsExpired(m, now)).ToList();
        memos.RemoveAll(m => IsExpired(m, now));
        return gone;
    }
}

/// <summary>Times shown in Voice Memos.</summary>
public static class MemoTime
{
    /// <summary>The recording timer: "00:42.37", "1:02:03.50".</summary>
    public static string Timer(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds < 0) seconds = 0;
        var t = TimeSpan.FromSeconds(seconds);
        int cs = (int)(t.Milliseconds / 10);
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}.{cs:00}" : $"{(int)t.TotalMinutes:00}:{t.Seconds:00}.{cs:00}";
    }

    /// <summary>Lists and the scrubber: "0:42", "12:03", "1:02:03".</summary>
    public static string Clock(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds < 0) seconds = 0;
        var t = TimeSpan.FromSeconds(Math.Floor(seconds + 0.0001));
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{(int)t.TotalMinutes}:{t.Seconds:00}";
    }

    /// <summary>The date column: the time today, "Yesterday", the weekday this week, else the short date.</summary>
    public static string ListDate(DateTime when, DateTime now, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        if (when.Date == now.Date) return when.ToString(culture.DateTimeFormat.ShortTimePattern, culture);
        if (when.Date == now.Date.AddDays(-1)) return "Yesterday";
        if (when.Date > now.Date.AddDays(-7) && when.Date < now.Date) return when.ToString("dddd", culture);
        return when.ToString(culture.DateTimeFormat.ShortDatePattern, culture);
    }
}
