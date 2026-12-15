using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Arctolite.Core.Apps.Podcasts;

/// <summary>
/// Episode chapters: Podcasting 2.0 JSON chapter files (podcast:chapters) and ID3v2 CHAP frames inside MP3 files
/// (read from the first bytes of a download or a stream).
/// </summary>
public static class Chapters
{
    /// <summary>A JSON chapters file ("chapters": [{"startTime", "title", "img", "url", "endTime", "toc"}]).</summary>
    public static List<Chapter> ParseJson(string json)
    {
        var list = new List<Chapter>();
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        if (!doc.RootElement.TryGetProperty("chapters", out var arr) || arr.ValueKind != JsonValueKind.Array) return list;
        foreach (var c in arr.EnumerateArray())
        {
            if (c.ValueKind != JsonValueKind.Object) continue;
            // toc: false marks a chapter that only changes the artwork (not listed).
            if (c.TryGetProperty("toc", out var toc) && toc.ValueKind == JsonValueKind.False) continue;
            var start = Num(c, "startTime");
            if (start is null || start < 0) continue;
            var title = c.TryGetProperty("title", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString()?.Trim() : null;
            list.Add(new Chapter(start.Value, string.IsNullOrEmpty(title) ? $"Chapter {list.Count + 1}" : title, Str(c, "img"), Str(c, "url"), Num(c, "endTime")));
        }
        return Normalise(list);
    }

    /// <summary>Sorted by start, duplicates of the same start removed.</summary>
    public static List<Chapter> Normalise(List<Chapter> list) =>
        list.OrderBy(c => c.Start).GroupBy(c => Math.Round(c.Start, 2)).Select(g => g.First()).ToList();

    /// <summary>The chapter playing at <paramref name="position"/> seconds (-1 before the first one or with none).</summary>
    public static int IndexAt(IReadOnlyList<Chapter> chapters, double position)
    {
        int found = -1;
        for (int i = 0; i < chapters.Count; i++)
        {
            if (chapters[i].Start <= position + 0.25) found = i;
            else break;
        }
        return found;
    }

    /// <summary>
    /// CHAP frames from the start of an MP3 (ID3v2.3 or 2.4): each chapter's start time and its TIT2 title. Returns an
    /// empty list when there's no tag, no chapters or the tag is cut off.
    /// </summary>
    public static List<Chapter> ParseId3(ReadOnlySpan<byte> data)
    {
        var list = new List<Chapter>();
        if (data.Length < 10 || data[0] != (byte)'I' || data[1] != (byte)'D' || data[2] != (byte)'3') return list;
        int major = data[3];
        if (major is not (3 or 4)) return list;
        byte flags = data[5];
        int size = SyncSafe(data.Slice(6, 4));
        int end = Math.Min(data.Length, 10 + size);
        int pos = 10;
        if ((flags & 0x40) != 0 && pos + 4 <= end)
        {
            // Extended header: v2.3 size excludes its own 4 bytes, v2.4 is syncsafe and includes them.
            int ext = major == 3 ? BigEndian(data.Slice(pos, 4)) + 4 : SyncSafe(data.Slice(pos, 4));
            pos += Math.Max(4, ext);
        }
        while (pos + 10 <= end)
        {
            var id = data.Slice(pos, 4);
            if (id[0] == 0) break; // padding
            int frameSize = major == 4 ? SyncSafe(data.Slice(pos + 4, 4)) : BigEndian(data.Slice(pos + 4, 4));
            int body = pos + 10;
            if (frameSize <= 0 || body + frameSize > end) break;
            if (id[0] == 'C' && id[1] == 'H' && id[2] == 'A' && id[3] == 'P')
            {
                var c = ParseChap(data.Slice(body, frameSize), major);
                if (c is not null) list.Add(c);
            }
            pos = body + frameSize;
        }
        return Normalise(list);
    }

    static Chapter? ParseChap(ReadOnlySpan<byte> f, int major)
    {
        int z = f.IndexOf((byte)0);
        if (z < 0 || z + 1 + 16 > f.Length) return null;
        int p = z + 1;
        uint startMs = (uint)BigEndian(f.Slice(p, 4));
        uint endMs = (uint)BigEndian(f.Slice(p + 4, 4));
        p += 16;
        string? title = null, url = null;
        while (p + 10 <= f.Length)
        {
            var sid = Encoding.ASCII.GetString(f.Slice(p, 4));
            int ss = major == 4 ? SyncSafe(f.Slice(p + 4, 4)) : BigEndian(f.Slice(p + 4, 4));
            int b = p + 10;
            if (ss <= 0 || b + ss > f.Length) break;
            var sub = f.Slice(b, ss);
            if (sid == "TIT2" && sub.Length > 1) title = Text(sub[0], sub[1..]);
            else if (sid == "WXXX" && sub.Length > 1)
            {
                // encoding, description (terminated), then a Latin-1 URL
                int enc = sub[0];
                var rest = sub[1..];
                int term = enc is 1 or 2 ? IndexOfDoubleZero(rest) : rest.IndexOf((byte)0);
                if (term >= 0)
                {
                    var u = rest[(term + (enc is 1 or 2 ? 2 : 1))..];
                    url = Encoding.Latin1.GetString(u).TrimEnd('\0').Trim();
                }
            }
            p = b + ss;
        }
        return new Chapter(startMs / 1000.0, string.IsNullOrWhiteSpace(title) ? "Chapter" : title!, null, string.IsNullOrEmpty(url) ? null : url,
            endMs == uint.MaxValue || endMs == 0 ? null : endMs / 1000.0);
    }

    static int IndexOfDoubleZero(ReadOnlySpan<byte> s)
    {
        for (int i = 0; i + 1 < s.Length; i += 2) if (s[i] == 0 && s[i + 1] == 0) return i;
        return -1;
    }

    static string Text(byte encoding, ReadOnlySpan<byte> b)
    {
        string s = encoding switch
        {
            1 => b.Length >= 2 && b[0] == 0xFE && b[1] == 0xFF ? Encoding.BigEndianUnicode.GetString(b[2..]) : b.Length >= 2 && b[0] == 0xFF && b[1] == 0xFE ? Encoding.Unicode.GetString(b[2..]) : Encoding.Unicode.GetString(b),
            2 => Encoding.BigEndianUnicode.GetString(b),
            3 => Encoding.UTF8.GetString(b),
            _ => Encoding.Latin1.GetString(b),
        };
        return s.TrimEnd('\0').Trim();
    }

    /// <summary>The ID3v2 tag's total length from its 10-byte header (0 when there's no tag): how much to download for chapters.</summary>
    public static int Id3Length(ReadOnlySpan<byte> header) =>
        header.Length >= 10 && header[0] == 'I' && header[1] == 'D' && header[2] == '3' ? 10 + SyncSafe(header.Slice(6, 4)) : 0;

    static int SyncSafe(ReadOnlySpan<byte> b) => (b[0] & 0x7F) << 21 | (b[1] & 0x7F) << 14 | (b[2] & 0x7F) << 7 | (b[3] & 0x7F);
    static int BigEndian(ReadOnlySpan<byte> b) => b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3];

    static double? Num(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v)) return null;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d)) return d;
        if (v.ValueKind == JsonValueKind.String)
        {
            var s = v.GetString();
            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var x)) return x;
            var p = PodcastFeed.ParseDuration(s);
            if (p > 0) return p;
        }
        return null;
    }

    static string? Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;
}
