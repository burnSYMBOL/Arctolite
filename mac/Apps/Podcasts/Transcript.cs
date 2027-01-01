using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Arctolite.Core.Apps.Podcasts;

namespace Arctolite.UI.Apps.Podcasts;

/// <summary>A piece of what's said: from, to, who (if known) and the words. From is -1 when the text has no times.</summary>
public sealed record Cue(double From, double To, string? Who, string Text);

/// <summary>Reads the transcripts shows offer: WebVTT, SRT, Podcasting 2.0's JSON, HTML and plain text; and writes them as text or SRT.</summary>
public static partial class Transcript
{
    [GeneratedRegex(@"(?:(\d{1,3}):)?(\d{1,2}):(\d{2})(?:[.,](\d{1,3}))?")] private static partial Regex Time();
    [GeneratedRegex(@"^\s*(?:\d{1,3}:)?\d{1,2}:\d{2}[.,]\d{1,3}\s*-->\s*(?:\d{1,3}:)?\d{1,2}:\d{2}[.,]\d{1,3}")] private static partial Regex Arrow();
    [GeneratedRegex(@"<v(?:\.[^ >]*)?\s+([^>]+)>")] private static partial Regex Voice();
    [GeneratedRegex(@"<[^>]+>")] private static partial Regex Tag();
    [GeneratedRegex(@"^\s*(?:>>\s*)?([\p{Lu}][\p{L}\p{M}.'’\- ]{0,38}[\p{L}\d]):\s+(?=\S)")] private static partial Regex Name();
    [GeneratedRegex(@"\s+")] private static partial Regex Space();

    static double Secs(Match m) => (m.Groups[1].Success ? int.Parse(m.Groups[1].Value) * 3600 : 0) + int.Parse(m.Groups[2].Value) * 60 + int.Parse(m.Groups[3].Value) + (m.Groups[4].Success ? int.Parse(m.Groups[4].Value.PadRight(3, '0')) / 1000.0 : 0);
    static string Clean(string s) => Space().Replace(System.Net.WebUtility.HtmlDecode(Tag().Replace(s, " ")), " ").Trim();

    public static List<Cue> Parse(string text, string? type, string url = "")
    {
        text = text.TrimStart('\uFEFF').Replace("\r\n", "\n").Replace('\r', '\n'); var t = (type ?? "").ToLowerInvariant(); var head = text.AsSpan().TrimStart();
        List<Cue> raw = t.Contains("json") || head.StartsWith("{") && !t.Contains("html") ? Json(text) : head.StartsWith("WEBVTT") || text.Contains("-->") && !t.Contains("html") ? Timed(text) : t.Contains("html") || head.StartsWith("<") ? Html(text) : Plain(text);
        return Join(raw);
    }

    /// <summary>WebVTT and SRT: a line with an arrow, then the words until an empty line.</summary>
    static List<Cue> Timed(string text)
    {
        var all = new List<Cue>(); var lines = text.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            if (!Arrow().IsMatch(lines[i])) continue; var m = Time().Matches(lines[i]); if (m.Count < 2) continue; double a = Secs(m[0]), b = Secs(m[1]); var words = new StringBuilder(); string? who = null;
            for (i++; i < lines.Length && lines[i].Trim().Length > 0; i++) { if (Arrow().IsMatch(lines[i])) { i--; break; } if (Voice().Match(lines[i]) is { Success: true } v) who = v.Groups[1].Value.Trim(); words.Append(Clean(lines[i])).Append(' '); }
            Add(all, a, b, who, words.ToString());
        }
        return all;
    }
    static void Add(List<Cue> all, double a, double b, string? who, string words)
    {
        words = words.Trim(); if (words.StartsWith(">>")) words = words[2..].Trim(); if (who is null && Name().Match(words) is { Success: true } n) { who = n.Groups[1].Value; words = words[n.Length..]; }
        if (words.Length == 0) return; if (all.Count > 0 && all[^1].Text == words && all[^1].From >= a - 0.01) return; all.Add(new(a, Math.Max(a, b), who, words));
    }
    static List<Cue> Json(string text)
    {
        var all = new List<Cue>(); using var d = JsonDocument.Parse(text); if (d.RootElement.ValueKind != JsonValueKind.Object || !d.RootElement.TryGetProperty("segments", out var segs) || segs.ValueKind != JsonValueKind.Array) return all;
        static double Num(JsonElement e, string k) => e.TryGetProperty(k, out var v) ? v.ValueKind == JsonValueKind.Number ? v.GetDouble() : double.TryParse(v.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ? x : -1 : -1;
        foreach (var s in segs.EnumerateArray()) { if (s.ValueKind != JsonValueKind.Object) continue; var body = s.TryGetProperty("body", out var b) || s.TryGetProperty("text", out b) ? b.ToString() : ""; double a = Num(s, "startTime"), z = Num(s, "endTime"); if (a < 0) a = Num(s, "start"); if (z < 0) z = Num(s, "end"); Add(all, a, Math.Max(a, z), s.TryGetProperty("speaker", out var w) && w.ToString() is { Length: > 0 } n ? n : null, Clean(body)); }
        return all;
    }
    /// <summary>HTML as the podcast standard has it: a name, a time and paragraphs. Only its words are taken.</summary>
    static List<Cue> Html(string text)
    {
        var all = new List<Cue>(); text = Regex.Replace(text, @"<(script|style|head)\b.*?</\1\s*>", " ", RegexOptions.Singleline | RegexOptions.IgnoreCase); string? who = null; double at = -1;
        foreach (Match m in Regex.Matches(text, @"<(cite|time|p|h[1-6]|li|blockquote|div)\b[^>]*>(.*?)(?=</\1\s*>|<(?:p|cite|time|h[1-6]|li|div)\b)", RegexOptions.Singleline | RegexOptions.IgnoreCase))
        {
            var words = Clean(m.Groups[2].Value); if (words.Length == 0) continue; var tag = m.Groups[1].Value.ToLowerInvariant();
            if (tag == "cite") { who = words.TrimEnd(':'); continue; } if (tag == "time") { if (Time().Match(words) is { Success: true } t) at = Secs(t); continue; }
            if (Time().Match(words) is { Success: true, Index: < 2 } lead && words.Length > lead.Length + 2) { at = Secs(lead); words = words[(lead.Index + lead.Length)..].TrimStart(' ', ']', ')', '-', '–', ':'); }
            Add(all, at, at, who, words); who = null;
        }
        return all.Count > 0 ? Ends(all) : Plain(Clean(text.Replace("<br", "\n<br")));
    }
    static List<Cue> Plain(string text)
    {
        var all = new List<Cue>(); double at = -1; foreach (var p in text.Split('\n')) { var words = p.Trim(); if (Time().Match(words) is { Success: true, Index: < 2 } t) { at = Secs(t); words = words[(t.Index + t.Length)..].TrimStart(' ', ']', ')', '-', '–', ':'); } Add(all, at, at, null, words); } return Ends(all);
    }
    static List<Cue> Ends(List<Cue> l) { for (int i = 0; i < l.Count; i++) if (l[i].From >= 0) { double to = l[i].From; for (int k = i + 1; k < l.Count; k++) if (l[k].From > to) { to = l[k].From; break; } l[i] = l[i] with { To = to }; } return l; }

    /// <summary>Short pieces become paragraphs people can read: the same person, a pause or a sentence's end, not too long.</summary>
    static List<Cue> Join(List<Cue> raw)
    {
        var all = new List<Cue>();
        foreach (var c in raw)
        {
            if (all.Count > 0 && all[^1] is var l && l.From >= 0 == c.From >= 0 && c.From >= 0 && (c.Who is null || c.Who == l.Who) && c.From - l.To < 2.5 && l.Text.Length + c.Text.Length < 420 && !(l.Text.Length > 170 && l.Text[^1] is '.' or '?' or '!' or '…' or '。')) all[^1] = l with { To = Math.Max(l.To, c.To), Text = l.Text + " " + c.Text };
            else all.Add(c);
        }
        for (int i = all.Count - 1; i > 0; i--) if (all[i].Who is not null && all[i].Who == all[i - 1].Who) all[i] = all[i] with { Who = null }; // the name once is enough
        return all;
    }

    /// <summary>The piece being said at a moment (-1: none yet, or no times).</summary>
    public static int At(IReadOnlyList<Cue> cues, double t) { int f = -1; for (int i = 0; i < cues.Count && (cues[i].From <= t + 0.05 || cues[i].From < 0); i++) if (cues[i].From >= 0) f = i; return f; }
    public static string ToText(IEnumerable<Cue> cues) => string.Join("\n\n", cues.Select(c => (c.From >= 0 ? "[" + Playback.Clock(c.From) + "] " : "") + (c.Who is { } w ? w + ": " : "") + c.Text)) + "\n";
    public static string ToSrt(IEnumerable<Cue> cues) { static string T(double s) => TimeSpan.FromSeconds(Math.Max(0, s)).ToString(@"hh\:mm\:ss\,fff"); return string.Join("\n", cues.Select((c, i) => $"{i + 1}\n{T(c.From)} --> {T(c.To)}\n{(c.Who is { } w ? w + ": " : "")}{c.Text}\n")); }
}

/// <summary>An episode Apple's directory found.</summary>
public sealed record FoundEpisode(string Title, string Show, long ShowId, string FeedUrl, string Guid, string Url, string? Type, DateTimeOffset Published, double Seconds, string? Artwork, string Text)
{
    public static List<FoundEpisode> Parse(string json)
    {
        var all = new List<FoundEpisode>(); using var d = JsonDocument.Parse(json); if (!d.RootElement.TryGetProperty("results", out var rs) || rs.ValueKind != JsonValueKind.Array) return all;
        static string S(JsonElement e, string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : ""; static double N(JsonElement e, string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;
        foreach (var r in rs.EnumerateArray())
        {
            string url = S(r, "episodeUrl"), feed = S(r, "feedUrl"); if (url.Length == 0 || feed.Length == 0) continue; var kind = S(r, "episodeContentType"); var ext = S(r, "episodeFileExtension"); DateTimeOffset.TryParse(S(r, "releaseDate"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var when);
            all.Add(new(S(r, "trackName"), S(r, "collectionName"), (long)N(r, "collectionId"), feed, S(r, "episodeGuid"), url, kind == "video" ? "video/mp4" : ext == "mp3" ? "audio/mpeg" : ext == "m4a" ? "audio/mp4" : null, when, N(r, "trackTimeMillis") / 1000, S(r, "artworkUrl600") is { Length: > 0 } a ? a : S(r, "artworkUrl160"), S(r, "description")));
        }
        return all;
    }
}
