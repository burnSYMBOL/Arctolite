using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Arctolite.UI.Apps.Music;

/// <summary>One line of synced lyrics: when it starts and what's sung.</summary>
public sealed record LrcLine(TimeSpan Time, string Text);

/// <summary>
/// Lyrics files: ".lrc" next to the song ("[01:23.45] words"), or lyrics stored in the song itself. Plain-text plain
/// lyrics (no timestamps) are shown as they are, without the karaoke highlight.
/// </summary>
public static class Lyrics
{
    static readonly Regex Stamp = new(@"\[(\d{1,3}):(\d{1,2})(?:[.:](\d{1,3}))?\]", RegexOptions.Compiled);
    static readonly Regex Offset = new(@"^\s*\[offset:\s*([+-]?\d+)\s*\]", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Multiline);

    /// <summary>True when the text has at least one "[mm:ss]" timestamp at the start of a line.</summary>
    public static bool LooksSynced(string? text) =>
        !string.IsNullOrWhiteSpace(text) && text.Split('\n').Any(l => Stamp.Match(l.TrimStart()) is { Success: true, Index: 0 });

    /// <summary>
    /// Reads LRC: several timestamps on one line repeat it, "[offset:+500]" shifts everything (positive = earlier,
    /// as the format says), tags like "[ar:Artist]" are skipped. Lines come back in time order.
    /// </summary>
    public static List<LrcLine> ParseLrc(string text)
    {
        var lines = new List<LrcLine>();
        double offsetMs = 0;
        if (Offset.Match(text) is { Success: true } om && double.TryParse(om.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var o)) offsetMs = o;
        foreach (var raw in text.Replace("\r", "").Split('\n'))
        {
            var line = raw.Trim();
            var stamps = new List<TimeSpan>();
            int pos = 0;
            while (true)
            {
                var m = Stamp.Match(line, pos);
                if (!m.Success || m.Index != pos) break;
                int min = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                int sec = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                double frac = 0;
                if (m.Groups[3].Success)
                {
                    var f = m.Groups[3].Value;
                    frac = int.Parse(f, CultureInfo.InvariantCulture) / Math.Pow(10, f.Length);
                }
                var t = TimeSpan.FromSeconds(min * 60 + sec + frac) - TimeSpan.FromMilliseconds(offsetMs);
                stamps.Add(t < TimeSpan.Zero ? TimeSpan.Zero : t);
                pos = m.Index + m.Length;
                while (pos < line.Length && line[pos] == ' ' && pos + 1 < line.Length && line[pos + 1] == '[') pos++;
            }
            if (stamps.Count == 0) continue;
            // Enhanced LRC puts word timings inside the line ("<00:12.34>"): drop them.
            var words = Regex.Replace(line[pos..], @"<\d{1,3}:\d{1,2}(?:[.:]\d{1,3})?>", "").Trim();
            foreach (var s in stamps) lines.Add(new LrcLine(s, words));
        }
        return lines.OrderBy(l => l.Time).ToList();
    }

    /// <summary>The line being sung at <paramref name="t"/> (-1 before the first line).</summary>
    public static int IndexAt(IReadOnlyList<LrcLine> lines, TimeSpan t)
    {
        int lo = 0, hi = lines.Count - 1, found = -1;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            if (lines[mid].Time <= t) { found = mid; lo = mid + 1; }
            else hi = mid - 1;
        }
        return found;
    }
}

/// <summary>One entry in a playlist file.</summary>
public sealed record M3uEntry(string Path, string? Title, double? Seconds);

/// <summary>Playlist files (.m3u / .m3u8): read with relative paths and file:// links, written as UTF-8 extended M3U.</summary>
public static class M3u
{
    public static List<M3uEntry> Parse(string text, string baseDir)
    {
        var list = new List<M3uEntry>();
        string? title = null;
        double? secs = null;
        foreach (var raw in text.Replace("\r", "").Split('\n'))
        {
            var line = raw.Trim().TrimStart('﻿');
            if (line.Length == 0) continue;
            if (line.StartsWith("#EXTINF:", StringComparison.OrdinalIgnoreCase))
            {
                var body = line[8..];
                int comma = body.IndexOf(',');
                var num = comma >= 0 ? body[..comma] : body;
                // "#EXTINF:123 tvg-id=...,Title": the duration is the first number.
                var first = num.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
                secs = double.TryParse(first, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && d >= 0 ? d : null;
                title = comma >= 0 ? body[(comma + 1)..].Trim() : null;
                continue;
            }
            if (line.StartsWith('#')) continue;
            string path = line;
            if (path.StartsWith("file:", StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(path, UriKind.Absolute, out var uri)) path = uri.LocalPath;
            else if (path.Contains("://")) { title = null; secs = null; continue; } // web streams aren't songs in the library
            path = path.Replace('/', System.IO.Path.DirectorySeparatorChar).Replace('\\', System.IO.Path.DirectorySeparatorChar);
            if (IsDriveRelative(path)) path = System.IO.Path.Combine(System.IO.Path.GetPathRoot(baseDir) ?? "", path.TrimStart(System.IO.Path.DirectorySeparatorChar));
            else if (!System.IO.Path.IsPathRooted(path)) path = System.IO.Path.GetFullPath(System.IO.Path.Combine(baseDir, path));
            list.Add(new M3uEntry(path, string.IsNullOrEmpty(title) ? null : title, secs));
            title = null; secs = null;
        }
        return list;
    }

    static bool IsDriveRelative(string p) => p.Length >= 1 && p[0] == System.IO.Path.DirectorySeparatorChar && OperatingSystem.IsWindows() && !p.StartsWith(@"\\", StringComparison.Ordinal);

    public static string Write(IEnumerable<M3uEntry> entries)
    {
        var sb = new StringBuilder("#EXTM3U\n");
        foreach (var e in entries)
        {
            sb.Append("#EXTINF:").Append(((int)Math.Round(e.Seconds ?? -1)).ToString(CultureInfo.InvariantCulture)).Append(',').Append(e.Title ?? System.IO.Path.GetFileNameWithoutExtension(e.Path)).Append('\n');
            sb.Append(e.Path).Append('\n');
        }
        return sb.ToString();
    }
}

/// <summary>Repeat: off, the whole queue, or the song playing.</summary>
public enum RepeatMode { Off, All, One }

/// <summary>Queue arithmetic (kept apart from the player so it can be tested).</summary>
public static class QueueMath
{
    /// <summary>
    /// What plays after <paramref name="current"/>. When a song ends by itself "repeat one" plays it again; pressing
    /// Next (<paramref name="userSkip"/>) always moves on. Null means the queue is over.
    /// </summary>
    public static int? Next(int current, int count, RepeatMode mode, bool userSkip)
    {
        if (count <= 0) return null;
        if (mode == RepeatMode.One && !userSkip) return Math.Clamp(current, 0, count - 1);
        if (current + 1 < count) return current + 1;
        return mode == RepeatMode.Off ? null : 0;
    }

    /// <summary>Previous song (wraps round only with repeat on; otherwise stays on the first).</summary>
    public static int Previous(int current, int count, RepeatMode mode)
    {
        if (count <= 0) return 0;
        if (current > 0) return current - 1;
        return mode == RepeatMode.Off ? 0 : count - 1;
    }

    /// <summary>A shuffled order of 0..count-1 with <paramref name="first"/> at the front (the song you tapped plays first).</summary>
    public static List<int> ShuffleOrder(int count, int first, Random rng)
    {
        var order = Enumerable.Range(0, count).Where(i => i != first).ToList();
        for (int i = order.Count - 1; i > 0; i--)
        {
            int j = rng.Next(i + 1);
            (order[i], order[j]) = (order[j], order[i]);
        }
        if (first >= 0 && first < count) order.Insert(0, first);
        return order;
    }

    /// <summary>Sort key that ignores "The " and "A " in front, like Apple Music ("The Beatles" sorts under B).</summary>
    public static string SortKey(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "￿";
        var t = s.Trim();
        foreach (var p in new[] { "the ", "a ", "an " })
            if (t.Length > p.Length && t.StartsWith(p, StringComparison.OrdinalIgnoreCase)) { t = t[p.Length..]; break; }
        return t.ToUpperInvariant();
    }

    /// <summary>"3:07" or "1:02:03".</summary>
    public static string Time(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{(int)t.TotalMinutes}:{t.Seconds:00}";
    }
}
