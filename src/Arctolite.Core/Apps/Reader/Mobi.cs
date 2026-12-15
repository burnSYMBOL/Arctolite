using System.Buffers.Binary;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Arctolite.Core.Apps.Reader;

// NO UI here: compiled into the tests.

/// <summary>The book is copy-protected (DRM) or in a Kindle format that can't be read; the message says which.</summary>
public sealed class MobiUnsupportedException : Exception
{
    public bool Drm { get; }
    public MobiUnsupportedException(string message, bool drm) : base(message) => Drm = drm;
}

/// <summary>
/// Kindle books without DRM: MOBI / PRC (Mobipocket, "MOBI 6"), AZW3 (KF8) and the combined files Amazon's tools
/// make (MOBI 6 followed by KF8). Reads the Palm database, decompresses the text (PalmDOC LZ77 or HUFF/CDIC),
/// takes the title, author and cover from the EXTH header and turns the text into HTML parts with their pictures.
/// <para>
/// MOBI 6 text is split at its page breaks, its "filepos" links become anchors and "recindex" pictures become files.
/// KF8 text is split into its files at each &lt;html&gt; skeleton; the fragments that follow a skeleton are kept in
/// order inside its body (an approximation of KF8's skeleton/fragment index: a fragment can lose the wrapper element
/// it belonged in, but no text is lost), "kindle:embed" pictures and "kindle:flow" style sheets are resolved.
/// </para>
/// DRM is detected (the encryption field) and reported; Topaz and KFX files are recognised and refused with a reason.
/// </summary>
public sealed class MobiBook
{
    static MobiBook() { try { Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); } catch { } }

    public const string DrmMessage = "This book is protected by DRM (copy protection) from the store it came from, so Arctolite Reader can't open it. Books bought from Kindle are usually protected; read it in the Kindle app, or use a DRM-free copy (many shops and Project Gutenberg sell or give DRM-free ePub and MOBI).";

    public string Title { get; private set; } = "";
    public string Author { get; private set; } = "";
    public string Language { get; private set; } = "";
    public bool IsKf8 { get; private set; }
    public List<BookPart> Parts { get; } = new();
    public List<BookHeading> Headings { get; } = new();
    /// <summary>Files the parts refer to (pictures "img/0003.jpg", style sheets "flow/0001.css").</summary>
    public Dictionary<string, byte[]> Files { get; } = new(StringComparer.Ordinal);
    /// <summary>The cover picture's file in <see cref="Files"/>.</summary>
    public string? Cover { get; private set; }
    /// <summary>Style sheets every part links to (KF8).</summary>
    public List<string> StyleSheets { get; } = new();

    // ───────── Palm database ─────────

    sealed class Pdb
    {
        public string Type = "", Creator = "", Name = "";
        public List<(int Start, int End)> Records = new();
        public byte[] Data = Array.Empty<byte>();
        public ReadOnlySpan<byte> Record(int i) => i < 0 || i >= Records.Count ? ReadOnlySpan<byte>.Empty : Data.AsSpan(Records[i].Start, Records[i].End - Records[i].Start);
    }

    static Pdb ReadPdb(byte[] data)
    {
        if (data.Length < 78) throw new InvalidDataException("This file is too short to be a MOBI book.");
        var pdb = new Pdb { Data = data };
        pdb.Name = Encoding.ASCII.GetString(data, 0, 32).TrimEnd('\0');
        pdb.Type = Encoding.ASCII.GetString(data, 60, 4);
        pdb.Creator = Encoding.ASCII.GetString(data, 64, 4);
        int n = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(76));
        if (78 + n * 8 > data.Length) throw new InvalidDataException("This MOBI book is damaged (its record list is cut off).");
        var offsets = new int[n];
        for (int i = 0; i < n; i++) offsets[i] = (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(78 + i * 8));
        for (int i = 0; i < n; i++)
        {
            int s = Math.Clamp(offsets[i], 0, data.Length), e = i + 1 < n ? Math.Clamp(offsets[i + 1], s, data.Length) : data.Length;
            pdb.Records.Add((s, e));
        }
        return pdb;
    }

    sealed class Header
    {
        public int Index; // record number of this header (0, or the KF8 one)
        public int Compression, TextLength, TextRecords, Encryption, Version, Encoding = 1252, HeaderLength;
        public int FirstImage = -1, HuffRecord, HuffCount, ExtraFlags, Fdst = -1, FirstNonBook;
        public string FullName = "";
        public Dictionary<int, List<byte[]>> Exth = new();
        public string ExthString(int type, Encoding enc) => Exth.TryGetValue(type, out var l) && l.Count > 0 ? enc.GetString(l[0]).Trim() : "";
        public int ExthInt(int type) => Exth.TryGetValue(type, out var l) && l.Count > 0 && l[0].Length >= 4 ? (int)BinaryPrimitives.ReadUInt32BigEndian(l[0]) : -1;
    }

    static Header ReadHeader(Pdb pdb, int index)
    {
        var rec0 = pdb.Record(index).ToArray();
        ReadOnlySpan<byte> r = rec0;
        if (r.Length < 16) throw new InvalidDataException("This MOBI book has no header.");
        var h = new Header
        {
            Index = index,
            Compression = BinaryPrimitives.ReadUInt16BigEndian(r),
            TextLength = (int)BinaryPrimitives.ReadUInt32BigEndian(r[4..]),
            TextRecords = BinaryPrimitives.ReadUInt16BigEndian(r[8..]),
            Encryption = BinaryPrimitives.ReadUInt16BigEndian(r[12..]),
        };
        if (r.Length >= 24 && r[16..20].SequenceEqual("MOBI"u8))
        {
            int U(int at) => at + 4 <= rec0.Length ? (int)BinaryPrimitives.ReadUInt32BigEndian(rec0.AsSpan(at)) : 0;
            h.HeaderLength = U(20);
            h.Encoding = U(28);
            h.Version = U(36);
            h.FirstNonBook = U(80);
            int nameOff = U(84), nameLen = U(88);
            h.FirstImage = U(108);
            h.HuffRecord = U(112);
            h.HuffCount = U(116);
            int exthFlags = U(128);
            if (h.HeaderLength >= 0xE4 && 0xF4 <= r.Length) h.ExtraFlags = BinaryPrimitives.ReadUInt16BigEndian(r[0xF2..]);
            if (h.Version >= 8 && h.HeaderLength >= 0xB4) h.Fdst = U(0xC0);
            var enc = TextEncoding(h.Encoding);
            if (nameOff > 0 && nameLen > 0 && nameOff + nameLen <= r.Length) h.FullName = enc.GetString(r.Slice(nameOff, nameLen)).Trim('\0', ' ');
            if ((exthFlags & 0x40) != 0)
            {
                int at = 16 + h.HeaderLength;
                if (at + 12 <= r.Length && r[at..(at + 4)].SequenceEqual("EXTH"u8))
                {
                    int count = (int)BinaryPrimitives.ReadUInt32BigEndian(r[(at + 8)..]);
                    int p = at + 12;
                    for (int i = 0; i < count && p + 8 <= r.Length; i++)
                    {
                        int type = (int)BinaryPrimitives.ReadUInt32BigEndian(r[p..]), len = (int)BinaryPrimitives.ReadUInt32BigEndian(r[(p + 4)..]);
                        if (len < 8 || p + len > r.Length) break;
                        if (!h.Exth.TryGetValue(type, out var list)) h.Exth[type] = list = new();
                        list.Add(r.Slice(p + 8, len - 8).ToArray());
                        p += len;
                    }
                }
            }
        }
        return h;
    }

    static Encoding TextEncoding(int code) => code == 65001 ? new UTF8Encoding(false) : SafeEncoding(1252);

    static Encoding SafeEncoding(int cp)
    {
        try { return Encoding.GetEncoding(cp); }
        catch { return Encoding.Latin1; }
    }

    // ───────── reading ─────────

    public static MobiBook Open(string path) => Read(File.ReadAllBytes(path));

    /// <summary>Checks the file (DRM, format) and reads the title, author and cover only (for the shelf).</summary>
    public static MobiBook ReadInfo(byte[] data) => Read(data, infoOnly: true);

    public static MobiBook Read(byte[] data) => Read(data, infoOnly: false);

    static MobiBook Read(byte[] data, bool infoOnly)
    {
        if (data.Length >= 4 && data.AsSpan(0, 4).SequenceEqual("TPZ0"u8) || data.Length >= 3 && data.AsSpan(0, 3).SequenceEqual("TPZ"u8))
            throw new MobiUnsupportedException("This is a Kindle Topaz book (an old scanned-text format with DRM), which Arctolite Reader can't open.", true);
        if (data.Length >= 8 && data[0] == 0xEA && data.AsSpan(1, 6).SequenceEqual("DRMION"u8))
            throw new MobiUnsupportedException("This is a Kindle KFX book with DRM, which Arctolite Reader can't open.", true);
        if (data.Length >= 8 && data.AsSpan(0, 8).SequenceEqual("CONT\x02\x00\x01\x00"u8) || data.Length >= 4 && data.AsSpan(0, 4).SequenceEqual("CONT"u8))
            throw new MobiUnsupportedException("This is a Kindle KFX book, a format Arctolite Reader can't open. Convert it to ePub (for example with Calibre) if it isn't copy-protected.", false);
        var pdb = ReadPdb(data);
        bool mobi = pdb.Type == "BOOK" && pdb.Creator == "MOBI";
        bool palmDoc = pdb.Type == "TEXt" && pdb.Creator == "REAd";
        if (!mobi && !palmDoc) throw new InvalidDataException($"This isn't a MOBI or AZW3 book (it's a Palm \"{pdb.Type}/{pdb.Creator}\" file).");
        var h0 = ReadHeader(pdb, 0);
        if (h0.Encryption != 0) throw new MobiUnsupportedException(DrmMessage, true);

        var book = new MobiBook();
        var enc = TextEncoding(h0.Encoding);
        book.Title = h0.ExthString(503, enc) is { Length: > 0 } t ? t : h0.FullName.Length > 0 ? h0.FullName : pdb.Name.Replace('_', ' ');
        book.Author = string.Join(", ", h0.Exth.TryGetValue(100, out var authors) ? authors.Select(a => enc.GetString(a).Trim()).Where(a => a.Length > 0) : Enumerable.Empty<string>());
        book.Language = h0.ExthString(524, enc);

        // A KF8 part: the whole book (version 8, AZW3) or after the boundary record (combined files).
        Header? kf8 = null;
        if (h0.Version >= 8) kf8 = h0;
        else if (h0.ExthInt(121) is int boundary and > 0 && boundary < pdb.Records.Count)
        {
            try
            {
                var hk = ReadHeader(pdb, boundary);
                if (hk.Version >= 8) kf8 = hk;
            }
            catch { }
        }

        // The cover: EXTH 201 is an offset from the first picture record.
        int coverOffset = h0.ExthInt(201);
        if (coverOffset >= 0 && h0.FirstImage > 0 && h0.FirstImage + coverOffset < pdb.Records.Count)
        {
            var rec = pdb.Record(h0.FirstImage + coverOffset);
            if (ImageExtension(rec) is { } ext) { var name = "img/cover" + ext; book.Files[name] = rec.ToArray(); book.Cover = name; }
        }
        if (infoOnly) return book;

        // Prefer MOBI 6 text in combined files (its structure is read exactly); KF8 when it's all there is.
        var useKf8 = h0.Version >= 8;
        var h = useKf8 ? kf8! : h0;
        if (h.Encryption != 0) throw new MobiUnsupportedException(DrmMessage, true);
        var raw = Text(pdb, h);
        book.IsKf8 = useKf8;
        if (useKf8) book.ReadKf8(pdb, h, raw);
        else book.ReadMobi6(pdb, h, raw, enc);
        if (book.Parts.Count == 0) book.Parts.Add(new BookPart(book.Title, "<p></p>"));
        if (book.Title.Length == 0) book.Title = "Untitled";
        return book;
    }

    /// <summary>The book's text: every text record without its trailing entries, decompressed.</summary>
    static byte[] Text(Pdb pdb, Header h)
    {
        HuffCdic? huff = null;
        if (h.Compression == 17480)
        {
            var recs = new List<byte[]>();
            for (int i = 0; i < h.HuffCount; i++) recs.Add(pdb.Record(h.Index + h.HuffRecord + i).ToArray());
            huff = new HuffCdic(recs);
        }
        else if (h.Compression is not (1 or 2)) throw new InvalidDataException($"This MOBI book uses a compression Arctolite Reader doesn't know ({h.Compression}).");
        using var outp = new MemoryStream(Math.Max(16, h.TextLength));
        for (int i = 1; i <= h.TextRecords; i++)
        {
            var rec = pdb.Record(h.Index + i);
            int size = rec.Length - TrailingSize(rec, h.ExtraFlags);
            if (size <= 0) continue;
            var body = rec[..size];
            if (h.Compression == 1) outp.Write(body);
            else if (h.Compression == 2) outp.Write(PalmDoc.Decompress(body));
            else outp.Write(huff!.Unpack(body.ToArray()));
        }
        var all = outp.ToArray();
        return h.TextLength > 0 && h.TextLength < all.Length ? all[..h.TextLength] : all;
    }

    /// <summary>How many bytes at the end of a text record are trailing entries (not text).</summary>
    public static int TrailingSize(ReadOnlySpan<byte> rec, int flags)
    {
        int num = 0, size = rec.Length;
        for (int test = flags >> 1; test != 0; test >>= 1)
        {
            if ((test & 1) == 0) continue;
            int end = size - num, result = 0, bitpos = 0;
            while (end > 0)
            {
                byte v = rec[end - 1];
                result |= (v & 0x7F) << bitpos;
                bitpos += 7;
                end--;
                if ((v & 0x80) != 0 || bitpos >= 28) break;
            }
            num += result;
        }
        if ((flags & 1) != 0 && size - num - 1 >= 0) num += (rec[size - num - 1] & 0x3) + 1;
        return Math.Clamp(num, 0, size);
    }

    public static string? ImageExtension(ReadOnlySpan<byte> b)
    {
        if (b.Length > 3 && b[0] == 0xFF && b[1] == 0xD8) return ".jpg";
        if (b.Length > 8 && b[0] == 0x89 && b[1] == 'P' && b[2] == 'N' && b[3] == 'G') return ".png";
        if (b.Length > 6 && b[0] == 'G' && b[1] == 'I' && b[2] == 'F') return ".gif";
        if (b.Length > 2 && b[0] == 'B' && b[1] == 'M') return ".bmp";
        if (b.Length > 12 && b[0] == 'R' && b[1] == 'I' && b[2] == 'F' && b[3] == 'F' && b[8] == 'W' && b[9] == 'E') return ".webp";
        return null;
    }

    // ───────── MOBI 6 ─────────

    void ReadMobi6(Pdb pdb, Header h, byte[] raw, Encoding enc)
    {
        // Anchors where "filepos" links point (byte positions in the text), placed before any tag they'd land in.
        var targets = new SortedSet<int>();
        var latin = Encoding.Latin1.GetString(raw); // one char per byte, for byte positions
        foreach (Match m in Regex.Matches(latin, @"filepos\s*=\s*[""']?0*(\d+)", RegexOptions.IgnoreCase))
            if (int.TryParse(m.Groups[1].Value, out var pos) && pos >= 0 && pos < raw.Length) targets.Add(pos);
        var sb = new StringBuilder(latin.Length + targets.Count * 24);
        int last = 0;
        foreach (var pos in targets)
        {
            int at = pos;
            // Inside a tag: move to its start.
            int lt = latin.LastIndexOf('<', Math.Max(0, at - 1)), gt = latin.LastIndexOf('>', Math.Max(0, at - 1));
            if (at > 0 && lt > gt) at = lt;
            if (at < last) at = last;
            sb.Append(latin, last, at - last).Append("<a id=\"filepos").Append(pos).Append("\"></a>");
            last = at;
        }
        sb.Append(latin, last, latin.Length - last);
        // Back to real text in the book's encoding.
        var text = enc.GetString(Encoding.Latin1.GetBytes(sb.ToString()));
        text = Regex.Replace(text, @"<a\s([^>]*?)filepos\s*=\s*[""']?0*(\d+)[""']?", m => $"<a {m.Groups[1].Value}href=\"#filepos{m.Groups[2].Value}\"", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"<img\s([^>]*?)recindex\s*=\s*[""']?(\d+)[""']?", m =>
        {
            int idx = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            var name = Picture(pdb, h.FirstImage + idx - 1);
            return name is null ? "<img " + m.Groups[1].Value : $"<img {m.Groups[1].Value}src=\"{name}\"";
        }, RegexOptions.IgnoreCase);
        // The book's own <html>, <head> (its <guide>) and <body> tags go; parts get their own.
        text = Regex.Replace(text, @"<head\b[\s\S]*?</head\s*>", "", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"</?(html|body)\b[^>]*>", "", RegexOptions.IgnoreCase);
        var pieces = Regex.Split(text, @"<mbp:pagebreak\s*/?>(?:\s*</mbp:pagebreak>)?", RegexOptions.IgnoreCase);
        // Very short pieces (a page break right after another) join the next one.
        var parts = new List<string>();
        var carry = new StringBuilder();
        foreach (var p in pieces)
        {
            carry.Append(p);
            if (Regex.Replace(carry.ToString(), "<[^>]+>", "").Trim().Length < 2 && !carry.ToString().Contains("<img", StringComparison.OrdinalIgnoreCase)) continue;
            parts.Add(carry.ToString());
            carry.Clear();
        }
        if (carry.Length > 0) { if (parts.Count > 0) parts[^1] += carry.ToString(); else parts.Add(carry.ToString()); }
        // Very long parts are split at a paragraph near 120,000 characters so a chapter page stays quick.
        foreach (var p in parts) foreach (var piece in SplitLong(p, 120_000)) AddPart(piece);
    }

    static IEnumerable<string> SplitLong(string html, int max)
    {
        int start = 0;
        while (html.Length - start > max)
        {
            int cut = html.IndexOf("<p", start + max / 2, StringComparison.OrdinalIgnoreCase);
            if (cut < 0 || cut - start > max * 2) break;
            yield return html[start..cut];
            start = cut;
        }
        yield return html[start..];
    }

    string? Picture(Pdb pdb, int record)
    {
        if (record < 0 || record >= pdb.Records.Count) return null;
        var rec = pdb.Record(record);
        if (ImageExtension(rec) is not { } ext) return null;
        var name = "img/" + record.ToString("0000", CultureInfo.InvariantCulture) + ext;
        Files.TryAdd(name, rec.ToArray());
        return name;
    }

    /// <summary>A part, with its h1–h3 headings given ids and added to the contents.</summary>
    void AddPart(string html)
    {
        int part = Parts.Count, n = 0;
        string? first = null;
        html = Regex.Replace(html, @"<h([1-3])\b([^>]*)>([\s\S]*?)</h\1\s*>", m =>
        {
            var title = Regex.Replace(WebUtility.HtmlDecode(Regex.Replace(m.Groups[3].Value, "<[^>]+>", " ")), @"\s+", " ").Trim();
            if (title.Length == 0) return m.Value;
            var id = $"mh{part}-{++n}";
            first ??= title;
            Headings.Add(new BookHeading(title, int.Parse(m.Groups[1].Value) - 1, part, id));
            var attrs = Regex.Replace(m.Groups[2].Value, @"\sid\s*=\s*(""[^""]*""|'[^']*'|\S+)", "");
            return $"<h{m.Groups[1].Value} id=\"{id}\"{attrs}>{m.Groups[3].Value}</h{m.Groups[1].Value}>";
        }, RegexOptions.IgnoreCase);
        Parts.Add(new BookPart(first ?? $"Part {part + 1}", html));
    }

    // ───────── KF8 (AZW3) ─────────

    void ReadKf8(Pdb pdb, Header h, byte[] raw)
    {
        // Flows: 0 is the text, the others style sheets and SVG pictures.
        var flows = new List<byte[]> { raw };
        if (h.Fdst > 0 && h.Fdst != -1 && h.Index + h.Fdst < pdb.Records.Count)
        {
            var f = pdb.Record(h.Index + h.Fdst);
            if (f.Length >= 12 && f[..4].SequenceEqual("FDST"u8))
            {
                int count = (int)BinaryPrimitives.ReadUInt32BigEndian(f[8..]);
                var list = new List<byte[]>();
                for (int i = 0; i < count && 12 + i * 8 + 8 <= f.Length; i++)
                {
                    int s = (int)BinaryPrimitives.ReadUInt32BigEndian(f[(12 + i * 8)..]), e = (int)BinaryPrimitives.ReadUInt32BigEndian(f[(16 + i * 8)..]);
                    s = Math.Clamp(s, 0, raw.Length); e = Math.Clamp(e, s, raw.Length);
                    list.Add(raw[s..e]);
                }
                if (list.Count > 0) flows = list;
            }
        }
        var utf8 = new UTF8Encoding(false);
        for (int i = 1; i < flows.Count; i++)
        {
            var t = utf8.GetString(flows[i]);
            var name = "flow/" + i.ToString("0000", CultureInfo.InvariantCulture) + (t.TrimStart().StartsWith("<svg", StringComparison.OrdinalIgnoreCase) || t.Contains("<svg", StringComparison.OrdinalIgnoreCase) ? ".svg" : ".css");
            Files[name] = utf8.GetBytes(Resolve(pdb, h, t, "../"));
        }
        var text = utf8.GetString(flows[0]);
        // Files start at each "<?xml" or "<html" (the skeletons); their fragments follow them.
        var starts = new List<int>();
        Match? prev = null;
        foreach (Match m in Regex.Matches(text, @"<\?xml|<html[\s>]", RegexOptions.IgnoreCase))
        {
            // "<html" straight after its "<?xml" is the same file.
            bool sameFile = prev is not null && prev.Value.StartsWith("<?", StringComparison.Ordinal) && m.Value.StartsWith("<html", StringComparison.OrdinalIgnoreCase) && m.Index - prev.Index < 400;
            prev = m;
            if (!sameFile) starts.Add(m.Index);
        }
        if (starts.Count == 0 || starts[0] > 0) starts.Insert(0, 0);
        starts = starts.Distinct().ToList();
        for (int i = 0; i < starts.Count; i++)
        {
            var file = text[starts[i]..(i + 1 < starts.Count ? starts[i + 1] : text.Length)];
            if (file.Trim().Length == 0) continue;
            // The skeleton's closing body/html tags move to the end, after its fragments.
            file = Regex.Replace(file, @"<\?xml[^>]*\?>", "");
            var head = Regex.Match(file, @"<head\b[^>]*>([\s\S]*?)</head\s*>", RegexOptions.IgnoreCase);
            foreach (Match link in Regex.Matches(head.Success ? head.Groups[1].Value : "", @"kindle:flow:([0-9A-V]{4})\?mime=text/css", RegexOptions.IgnoreCase))
            {
                int flow = Base32(link.Groups[1].Value);
                var name = "flow/" + flow.ToString("0000", CultureInfo.InvariantCulture) + ".css";
                if (Files.ContainsKey(name) && !StyleSheets.Contains(name)) StyleSheets.Add(name);
            }
            var body = Regex.Replace(file, @"<head\b[\s\S]*?</head\s*>", "", RegexOptions.IgnoreCase);
            body = Regex.Replace(body, @"</?(html|body)\b[^>]*>", "", RegexOptions.IgnoreCase);
            body = Resolve(pdb, h, body, "");
            foreach (var piece in SplitLong(body, 120_000)) AddPart(piece);
        }
    }

    /// <summary>"kindle:embed:000A?mime=…" → the picture's file; "kindle:flow:0002?mime=…" → the flow's file; "kindle:pos:…" links are dropped.</summary>
    string Resolve(Pdb pdb, Header h, string html, string up)
    {
        html = Regex.Replace(html, @"kindle:embed:([0-9A-V]{4})(\?mime=[\w/+.-]+)?", m =>
        {
            int idx = Base32(m.Groups[1].Value);
            var name = Picture(pdb, h.Index + h.FirstImage + idx - 1) ?? Picture(pdb, h.FirstImage + idx - 1);
            return name is null ? "" : up + name;
        }, RegexOptions.IgnoreCase);
        html = Regex.Replace(html, @"kindle:flow:([0-9A-V]{4})\?mime=([\w/+.-]+)", m =>
        {
            int flow = Base32(m.Groups[1].Value);
            var ext = m.Groups[2].Value.Contains("svg", StringComparison.OrdinalIgnoreCase) ? ".svg" : ".css";
            return up + "flow/" + flow.ToString("0000", CultureInfo.InvariantCulture) + ext;
        }, RegexOptions.IgnoreCase);
        html = Regex.Replace(html, @"href\s*=\s*[""']kindle:pos:[^""']*[""']", "href=\"#\"", RegexOptions.IgnoreCase);
        return html;
    }

    /// <summary>Kindle's base 32 ("0"–"9", "A"–"V").</summary>
    public static int Base32(string s)
    {
        int v = 0;
        foreach (var c in s.ToUpperInvariant()) v = v * 32 + (c <= '9' ? c - '0' : c - 'A' + 10);
        return v;
    }
}

/// <summary>PalmDOC compression (a simple LZ77 used by MOBI books).</summary>
public static class PalmDoc
{
    public static byte[] Decompress(ReadOnlySpan<byte> src)
    {
        var o = new List<byte>(src.Length * 2);
        int i = 0;
        while (i < src.Length)
        {
            int c = src[i++];
            if (c >= 1 && c <= 8)
            {
                for (int k = 0; k < c && i < src.Length; k++) o.Add(src[i++]);
            }
            else if (c < 0x80) o.Add((byte)c);
            else if (c >= 0xC0)
            {
                o.Add((byte)' ');
                o.Add((byte)(c ^ 0x80));
            }
            else
            {
                if (i >= src.Length) break;
                int v = ((c << 8) | src[i++]) & 0x3FFF;
                int dist = v >> 3, len = (v & 7) + 3;
                if (dist <= 0 || dist > o.Count) continue;
                int from = o.Count - dist;
                for (int k = 0; k < len; k++) o.Add(o[from + k]);
            }
        }
        return o.ToArray();
    }

    /// <summary>A simple compressor (literals, space pairs and back references), for tests and round trips.</summary>
    public static byte[] Compress(ReadOnlySpan<byte> src)
    {
        var o = new List<byte>();
        int i = 0;
        while (i < src.Length)
        {
            // A back reference of 3–10 bytes within the last 2047.
            int bestLen = 0, bestDist = 0;
            for (int d = 1; d <= Math.Min(2047, i); d++)
            {
                int l = 0;
                while (l < 10 && i + l < src.Length && src[i - d + l] == src[i + l]) l++;
                if (l > bestLen) { bestLen = l; bestDist = d; }
            }
            if (bestLen >= 3)
            {
                int v = 0x8000 | (bestDist << 3) | (bestLen - 3);
                o.Add((byte)(v >> 8));
                o.Add((byte)v);
                i += bestLen;
                continue;
            }
            byte c = src[i];
            if (c == ' ' && i + 1 < src.Length && src[i + 1] >= 0x40 && src[i + 1] <= 0x7F) { o.Add((byte)(src[i + 1] ^ 0x80)); i += 2; continue; }
            if (c == 0 || (c >= 0x09 && c <= 0x7F)) { o.Add(c); i++; continue; }
            o.Add(1);
            o.Add(c);
            i++;
        }
        return o.ToArray();
    }
}

/// <summary>Mobipocket's HUFF/CDIC compression (a Huffman code over a phrase dictionary).</summary>
public sealed class HuffCdic
{
    readonly (int Len, bool Term, ulong Max)[] _dict1 = new (int, bool, ulong)[256];
    readonly ulong[] _min = new ulong[33], _max = new ulong[33];
    readonly List<(byte[]? Data, bool Done)> _dict = new();

    public HuffCdic(IReadOnlyList<byte[]> records)
    {
        if (records.Count == 0) throw new InvalidDataException("This MOBI book's dictionary is missing.");
        var huff = records[0];
        if (huff.Length < 24 || !huff.AsSpan(0, 8).SequenceEqual("HUFF\0\0\0\x18"u8)) throw new InvalidDataException("This MOBI book's dictionary is damaged.");
        int off1 = (int)BinaryPrimitives.ReadUInt32BigEndian(huff.AsSpan(8)), off2 = (int)BinaryPrimitives.ReadUInt32BigEndian(huff.AsSpan(12));
        for (int i = 0; i < 256; i++)
        {
            uint v = BinaryPrimitives.ReadUInt32BigEndian(huff.AsSpan(off1 + i * 4));
            int len = (int)(v & 0x1F);
            bool term = (v & 0x80) != 0;
            ulong max = (((ulong)(v >> 8) + 1) << (32 - len)) - 1;
            _dict1[i] = (len, term, max);
        }
        for (int len = 1; len <= 32; len++)
        {
            ulong lo = BinaryPrimitives.ReadUInt32BigEndian(huff.AsSpan(off2 + (len - 1) * 8));
            ulong hi = BinaryPrimitives.ReadUInt32BigEndian(huff.AsSpan(off2 + (len - 1) * 8 + 4));
            _min[len] = lo << (32 - len);
            _max[len] = ((hi + 1) << (32 - len)) - 1;
        }
        foreach (var cdic in records.Skip(1))
        {
            if (cdic.Length < 16 || !cdic.AsSpan(0, 8).SequenceEqual("CDIC\0\0\0\x10"u8)) throw new InvalidDataException("This MOBI book's dictionary is damaged.");
            int phrases = (int)BinaryPrimitives.ReadUInt32BigEndian(cdic.AsSpan(8)), bits = (int)BinaryPrimitives.ReadUInt32BigEndian(cdic.AsSpan(12));
            int n = Math.Min(1 << bits, phrases - _dict.Count);
            for (int i = 0; i < n; i++)
            {
                int off = BinaryPrimitives.ReadUInt16BigEndian(cdic.AsSpan(16 + i * 2));
                int blen = BinaryPrimitives.ReadUInt16BigEndian(cdic.AsSpan(16 + off));
                _dict.Add((cdic.AsSpan(18 + off, blen & 0x7FFF).ToArray(), (blen & 0x8000) != 0));
            }
        }
    }

    public byte[] Unpack(byte[] data, int depth = 0)
    {
        if (depth > 32) return Array.Empty<byte>();
        long bitsLeft = data.Length * 8L;
        var padded = new byte[data.Length + 8];
        data.CopyTo(padded, 0);
        int pos = 0;
        ulong x = BinaryPrimitives.ReadUInt64BigEndian(padded.AsSpan(pos));
        int n = 32;
        var o = new List<byte>(data.Length * 3);
        while (true)
        {
            if (n <= 0)
            {
                pos += 4;
                if (pos + 8 > padded.Length) break;
                x = BinaryPrimitives.ReadUInt64BigEndian(padded.AsSpan(pos));
                n += 32;
            }
            ulong code = (x >> n) & 0xFFFFFFFFUL;
            var (len, term, max) = _dict1[code >> 24];
            if (len == 0) break;
            if (!term)
            {
                while (len < 32 && code < _min[len]) len++;
                max = _max[len];
            }
            n -= len;
            bitsLeft -= len;
            if (bitsLeft < 0) break;
            int r = (int)((max - code) >> (32 - len));
            if (r < 0 || r >= _dict.Count) break;
            var (slice, done) = _dict[r];
            if (slice is null) break;
            if (!done)
            {
                _dict[r] = (null, false);
                slice = Unpack(slice, depth + 1);
                _dict[r] = (slice, true);
            }
            o.AddRange(slice);
        }
        return o.ToArray();
    }
}
