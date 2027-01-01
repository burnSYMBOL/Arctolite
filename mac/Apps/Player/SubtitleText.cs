using System.Globalization;
using System.Text;
using System.Buffers.Binary;
using System.IO.Compression;
using System.Text.RegularExpressions;

namespace Arctolite.UI.Player;

internal sealed record Cue(long From, long To, string Text);
/// <summary>Subtitles as text, for the second line: a file, or a track inside an MKV, WebM or MP4.</summary>
internal sealed record WordTrack(string Name, Func<List<Cue>> Read) { public string Key { get; init; } = ""; }

/// <summary>Reads subtitles as words (VLC shows one kind at a time and draws it itself; the second is drawn by the player).</summary>
internal static partial class SubtitleText
{
    public static readonly string[] Files = [".srt", ".vtt", ".ass", ".ssa"];

    public static List<Cue> Read(string file)
    {
        var info = new FileInfo(file); if (info.Length > 20_000_000) throw new IOException("That's too large for subtitles."); var b = File.ReadAllBytes(file); string t;
        if (b.Length > 1 && (b[0] == 0xFF && b[1] == 0xFE || b[0] == 0xFE && b[1] == 0xFF)) t = (b[0] == 0xFF ? Encoding.Unicode : Encoding.BigEndianUnicode).GetString(b); else try { t = new UTF8Encoding(false, true).GetString(b); } catch (DecoderFallbackException) { t = Encoding.Latin1.GetString(b); }
        return Parse(t.TrimStart('\uFEFF'), Path.GetExtension(file));
    }
    public static List<Cue> Parse(string text, string ext)
    {
        var all = new List<Cue>(); var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        if (ext.ToLowerInvariant() is ".ass" or ".ssa")
        {
            int from = 1, to = 2, words = 9; bool events = false;
            foreach (var l in lines)
            {
                if (l.StartsWith('[')) events = l.StartsWith("[Events]", StringComparison.OrdinalIgnoreCase); if (!events) continue;
                if (l.StartsWith("Format:", StringComparison.OrdinalIgnoreCase)) { var f = l[7..].Split(',').Select(x => x.Trim().ToLowerInvariant()).ToList(); from = f.IndexOf("start"); to = f.IndexOf("end"); words = f.IndexOf("text"); if (from < 0 || to < 0 || words < 0) return all; }
                else if (l.StartsWith("Dialogue:", StringComparison.OrdinalIgnoreCase)) { var p = l[9..].Split(',', words + 1); if (p.Length > words && Stamp(p[from]) is { } a && Stamp(p[to]) is { } z && Plain(p[words]) is { Length: > 0 } t) all.Add(new(a, z, t)); }
            }
        }
        else for (int i = 0; i < lines.Length; i++)
        {
            int at = lines[i].IndexOf("-->", StringComparison.Ordinal); if (at < 0 || Stamp(lines[i][..at]) is not { } a || Stamp(lines[i][(at + 3)..].Trim().Split(' ', '\t')[0]) is not { } z) continue;
            var s = new List<string>(); while (++i < lines.Length && lines[i].Trim().Length > 0) s.Add(lines[i]); if (Plain(string.Join('\n', s)) is { Length: > 0 } t) all.Add(new(a, z, t));
        }
        return Tidy(all);
    }
    static List<Cue> Tidy(List<Cue> all) { all.Sort((a, b) => a.From.CompareTo(b.From)); return all; }
    static long? Stamp(string s) { double t = 0; var p = s.Trim().Replace(',', '.').Split(':'); if (p.Length is < 2 or > 3) return null; foreach (var x in p) { if (!double.TryParse(x, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n)) return null; t = t * 60 + n; } return (long)Math.Round(t * 1000); }
    static string Plain(string s) => System.Net.WebUtility.HtmlDecode(Tags().Replace(s.Replace("\\N", "\n").Replace("\\n", "\n").Replace("\\h", " "), "")).Trim();
    [GeneratedRegex(@"<[^>\n]{1,80}>|\{\\?[^}\n]*\}")] private static partial Regex Tags();

    /// <summary>The text tracks inside a film (pictures of text, as on DVDs and Blu-rays, aren't among them). Reads only what it needs.</summary>
    public static List<WordTrack> Inside(string file)
    {
        try { return Path.GetExtension(file).ToLowerInvariant() switch { ".mkv" or ".webm" or ".mka" => Mkv.Tracks(file), ".mp4" or ".m4v" or ".mov" => Mp4.Tracks(file), _ => [] }; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or OverflowException or ArgumentException or InvalidOperationException) { return []; }
    }
    static string Called(string name, string lang, int n) { var l = lang.Length > 0 && lang != "und" ? PlayerWindow.LanguageName(lang) : ""; return name.Length > 0 && l.Length > 0 && !name.Contains(l, StringComparison.OrdinalIgnoreCase) ? $"{l} · {name}" : name.Length > 0 ? name : l.Length > 0 ? l : "Track " + n; }

    static class Mkv
    {
        sealed class T { public long Number, Type; public string Codec = "", Lang = "eng", Name = ""; public int Pack = -1; public byte[] Strip = []; }
        sealed class In(string file) : IDisposable
        {
            readonly FileStream _f = new(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16); public long Length => _f.Length; public long At { get => _f.Position; set => _f.Position = Math.Min(value, _f.Length); } public void Dispose() => _f.Dispose();
            public bool Next(long end, out uint id, out long size)
            {
                id = 0; size = 0; if (At >= end) return false; int b = _f.ReadByte(); if (b <= 0) return false; int n = System.Numerics.BitOperations.LeadingZeroCount((uint)b) - 24; if (n > 3) return false; id = (uint)b; while (n-- > 0) id = id << 8 | (uint)_f.ReadByte();
                b = _f.ReadByte(); if (b <= 0) return false; n = System.Numerics.BitOperations.LeadingZeroCount((uint)b) - 24; long v = b & 0x7F >> n; bool open = v == 0x7F >> n; for (int i = 0; i < n; i++) { int c = _f.ReadByte(); if (c < 0) return false; if (c != 0xFF) open = false; v = v << 8 | (long)c; } size = open ? -1 : v; return true;
            }
            public byte[] Bytes(long n) { if (n is < 0 or > 4_000_000) throw new IOException(); var b = new byte[n]; _f.ReadExactly(b); return b; }
            public long Number(long n) { long v = 0; foreach (var b in Bytes(Math.Min(n, 8))) v = v << 8 | b; return v; } public string Text(long n) => Encoding.UTF8.GetString(Bytes(n)).TrimEnd('\0'); public int Byte() => _f.ReadByte();
        }
        static (List<T> Tracks, double Scale) Head(In f, Action<long>? cluster)
        {
            var all = new List<T>(); double scale = 1; long end = f.Length;
            while (f.Next(end, out var id, out var size))
            {
                long stop = size < 0 ? end : f.At + size; if (id == 0x18538067) continue; // (the segment: straight in)
                if (id == 0x1549A966) { while (f.Next(stop, out var i, out var n)) { long z = f.At + n; if (i == 0x2AD7B1) scale = f.Number(n) / 1e6; f.At = z; } }
                else if (id == 0x1654AE6B) while (f.Next(stop, out var i, out var n)) { long z = f.At + n; if (i == 0xAE) all.Add(Track(f, z)); f.At = z; }
                else if (id == 0x1F43B675) { if (cluster is null) return (all, scale); cluster(stop); }
                f.At = stop;
            }
            return (all, scale);
        }
        static T Track(In f, long end)
        {
            var t = new T(); while (f.Next(end, out var id, out var n))
            {
                long z = f.At + n; switch (id) { case 0xD7: t.Number = f.Number(n); break; case 0x83: t.Type = f.Number(n); break; case 0x86: t.Codec = f.Text(n); break; case 0x22B59C or 0x22B59D: t.Lang = f.Text(n); break; case 0x536E: t.Name = f.Text(n); break; case 0x6D80: Pack(f, z, t); break; } f.At = z;
            }
            return t;
        }
        static void Pack(In f, long end, T t) { while (f.Next(end, out var id, out var n)) { long z = f.At + n; if (id is 0x6240 or 0x5034) { if (id == 0x5034 && t.Pack < 0) t.Pack = 0; Pack(f, z, t); } else if (id == 0x4254) t.Pack = (int)f.Number(n); else if (id == 0x4255) t.Strip = f.Bytes(n); f.At = z; } }

        public static List<WordTrack> Tracks(string file)
        {
            using var f = new In(file); var (all, _) = Head(f, null); int n = 0;
            return all.Where(t => t.Type == 17).Select(t => (t, n: ++n)).Where(x => x.t.Codec.StartsWith("S_TEXT/")).Select(x => new WordTrack(Called(x.t.Name, x.t.Lang, x.n), () => Cues(file, x.t.Number)) { Key = "in:" + x.t.Number }).ToList();
        }
        static List<Cue> Cues(string file, long number)
        {
            using var f = new In(file); var found = new List<(long At, long For, byte[] Data)>(); long now = 0;
            void Block(long end, long lasts) { int b = f.Byte(); long track = b; if ((b & 0x80) != 0) track = b & 0x7F; else if ((b & 0x40) != 0) track = (b & 0x3F) << 8 | f.Byte(); if (track != number) return; int hi = f.Byte(), lo = f.Byte(); f.Byte(); found.Add((now + (short)(hi << 8 | lo), lasts, f.Bytes(end - f.At))); }
            var (all, scale) = Head(f, stop =>
            {
                while (f.Next(stop, out var id, out var n))
                {
                    long z = f.At + n; if (id is 0x1F43B675 or 0x1C53BB6B) { f.At = z; continue; } if (id == 0xE7) now = f.Number(n); else if (id == 0xA3) Block(z, -1);
                    else if (id == 0xA0) { int had = found.Count; long lasts = -1; while (f.Next(z, out var i, out var m)) { long y = f.At + m; if (i == 0xA1) Block(y, -1); else if (i == 0x9B) lasts = f.Number(m); f.At = y; } if (found.Count > had && lasts >= 0) found[^1] = found[^1] with { For = lasts }; } f.At = z;
                }
            });
            var t = all.First(x => x.Number == number); bool ass = t.Codec is "S_TEXT/ASS" or "S_TEXT/SSA"; var cues = new List<Cue>();
            foreach (var (at, lasts, raw) in found)
            {
                var d = raw; if (t.Pack == 0) { using var z = new ZLibStream(new MemoryStream(raw), CompressionMode.Decompress); using var o = new MemoryStream(); z.CopyTo(o); d = o.ToArray(); } else if (t.Pack == 3) d = [.. t.Strip, .. raw];
                var s = Encoding.UTF8.GetString(d).TrimEnd('\0'); if (ass) { var p = s.Split(',', 9); if (p.Length < 9) continue; s = p[8]; } s = Plain(s); if (s.Length > 0) cues.Add(new((long)(at * scale), (long)((at + (lasts < 0 ? 3000 / scale : lasts)) * scale), s));
            }
            return Tidy(cues);
        }
    }

    static class Mp4
    {
        sealed record Box(string Kind, long At, long End);
        static IEnumerable<Box> Boxes(FileStream f, long at, long end)
        {
            var h = new byte[16]; while (at + 8 <= end)
            {
                f.Position = at; f.ReadExactly(h, 0, 8); long n = BinaryPrimitives.ReadUInt32BigEndian(h); int skip = 8; if (n == 1) { f.ReadExactly(h, 8, 8); n = BinaryPrimitives.ReadInt64BigEndian(h.AsSpan(8)); skip = 16; } else if (n == 0) n = end - at; if (n < skip || at + n > end) yield break;
                yield return new(Encoding.Latin1.GetString(h, 4, 4), at + skip, at + n); at += n;
            }
        }
        static Box? Find(FileStream f, Box b, params string[] path) { Box? x = b; foreach (var p in path) { x = Boxes(f, x.At, x.End).FirstOrDefault(y => y.Kind == p); if (x is null) return null; } return x; }
        static byte[] Data(FileStream f, Box? b) { if (b is null || b.End - b.At > 50_000_000) return []; var d = new byte[b.End - b.At]; f.Position = b.At; f.ReadExactly(d); return d; }
        static uint U(byte[] d, int i) => BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(i));

        public static List<WordTrack> Tracks(string file)
        {
            using var f = File.OpenRead(file); if (Boxes(f, 0, f.Length).FirstOrDefault(b => b.Kind == "moov") is not { } moov) return []; var all = new List<WordTrack>(); int n = 0, i = -1;
            foreach (var t in Boxes(f, moov.At, moov.End).Where(b => b.Kind == "trak").ToList())
            {
                i++; if (Find(f, t, "mdia", "minf", "stbl") is not { } stbl || Find(f, t, "mdia", "hdlr") is not { } hd) continue; var h = Data(f, hd); if (h.Length < 12 || Encoding.Latin1.GetString(h, 8, 4) is not ("sbtl" or "text" or "subt")) continue; var sd = Data(f, Find(f, stbl, "stsd")); if (sd.Length < 16 || Encoding.Latin1.GetString(sd, 12, 4) is not ("tx3g" or "text")) continue; n++;
                var md = Data(f, Find(f, t, "mdia", "mdhd")); int o = md[0] == 1 ? 32 : 20; int l = md[o] << 8 | md[o + 1]; var lang = l is > 0 and < 0x7FFF && l > 0x400 ? new string([(char)((l >> 10 & 31) + 0x60), (char)((l >> 5 & 31) + 0x60), (char)((l & 31) + 0x60)]) : ""; int which = i; all.Add(new(Called("", lang, n), () => Cues(file, which)) { Key = "in:" + which });
            }
            return all;
        }
        static List<Cue> Cues(string file, int which)
        {
            using var f = File.OpenRead(file); var moov = Boxes(f, 0, f.Length).First(b => b.Kind == "moov"); var t = Boxes(f, moov.At, moov.End).Where(b => b.Kind == "trak").ElementAt(which); var stbl = Find(f, t, "mdia", "minf", "stbl")!; var md = Data(f, Find(f, t, "mdia", "mdhd")); double scale = U(md, md[0] == 1 ? 20 : 12) / 1000.0;
            var tt = Data(f, Find(f, stbl, "stts")); var sz = Data(f, Find(f, stbl, "stsz")); var sc = Data(f, Find(f, stbl, "stsc")); var co = Data(f, Find(f, stbl, "stco")); bool wide = co.Length == 0; if (wide) co = Data(f, Find(f, stbl, "co64")); int count = (int)U(sz, 8), same = (int)U(sz, 4), chunks = (int)U(co, 4), runs = (int)U(sc, 4);
            var lasts = new List<uint>(); for (int i = 0; i < U(tt, 4); i++) for (uint k = 0, n = U(tt, 8 + i * 8); k < n && lasts.Count < count; k++) lasts.Add(U(tt, 12 + i * 8)); long now = 0; int s = 0; var cues = new List<Cue>();
            for (int c = 0, run = 0; c < chunks && s < count; c++)
            {
                while (run + 1 < runs && U(sc, 8 + (run + 1) * 12) <= c + 1) run++; long at = wide ? BinaryPrimitives.ReadInt64BigEndian(co.AsSpan(8 + c * 8)) : U(co, 8 + c * 4);
                for (uint k = 0, per = U(sc, 12 + run * 12); k < per && s < count; k++, s++)
                {
                    int n = same > 0 ? same : (int)U(sz, 12 + s * 4); long d = s < lasts.Count ? lasts[s] : 0; if (n is > 2 and < 100_000) { var b = new byte[n]; f.Position = at; f.ReadExactly(b); int len = Math.Min(b[0] << 8 | b[1], n - 2); if (len > 0 && Plain(Encoding.UTF8.GetString(b, 2, len)) is { Length: > 0 } words) cues.Add(new((long)(now / scale), (long)((now + d) / scale), words)); } at += n; now += d;
                }
            }
            return Tidy(cues);
        }
    }
}
