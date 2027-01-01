using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Arctolite.Core.Apps.Translate;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Translate;

/// <summary>A document taken apart: its paragraphs (each made of pieces that look different), and how it is put together again. Nothing of the look is touched.</summary>
sealed class OpenDoc
{
    public readonly List<string[]> Paras = new(); /// <summary>Pieces that stay as they are (code, addresses).</summary>
    public Func<int, int, bool> Keep = (_, _) => false; public string What = "paragraphs", Type = "", Ext = "";
    /// <summary>The translated pieces of every paragraph, in the translation's order, and the language → the new file.</summary>
    public required Func<IReadOnlyList<List<(int Run, string Text)>>, string, byte[]> Save;
}

/// <summary>Text, Markdown, subtitles, PowerPoint, Excel, EPUB (and Word, through Core).</summary>
static class FilesWork
{
    public static readonly string[] Kinds = ["pdf", "docx", "pptx", "xlsx", "epub", "txt", "md", "srt", "vtt"];
    public static OpenDoc Open(string ext, byte[] b) => ext switch { "docx" => Word(b), "pptx" => Office(b, "PowerPoint presentation", "pptx", "text boxes", @"^ppt/(slides|notesSlides|diagrams)/[^/]+\.xml$", "p", "r"), "xlsx" => Office(b, "Excel workbook", "xlsx", "cells", @"^xl/(sharedStrings|worksheets/[^/]+)\.xml$", "si", "r"), "epub" => Epub(b), "srt" or "vtt" => Subtitles(b, ext), "md" => Markdown(b), _ => Plain(b) };

    // ── text
    internal static (string Text, Encoding Code) Read(byte[] b)
    {
        if (b.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF])) return (Encoding.UTF8.GetString(b, 3, b.Length - 3), new UTF8Encoding(true)); if (b.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE])) return (Encoding.Unicode.GetString(b, 2, b.Length - 2), Encoding.Unicode); if (b.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF])) return (Encoding.BigEndianUnicode.GetString(b, 2, b.Length - 2), Encoding.BigEndianUnicode);
        string s; try { s = new UTF8Encoding(false, true).GetString(b); } catch (DecoderFallbackException) { s = Encoding.Latin1.GetString(b); } if (s.Contains('\0')) throw new TranslateEngineException("That isn't a text file."); return (s, new UTF8Encoding(false));
    }
    static byte[] Bytes(string s, Encoding e) => [.. e.GetPreamble(), .. e.GetBytes(s)]; static string All(List<(int Run, string Text)> p) => string.Concat(p.Select(x => x.Text)).Trim(); static bool Words(string s) => s.Any(char.IsLetter);
    static OpenDoc Plain(byte[] b)
    {
        var (text, code) = Read(b); bool crlf = text.Contains("\r\n"); var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'); var parts = new List<(string Before, int Para, string After)>(); OpenDoc d = null!; d = new() { Type = "Text", Ext = "txt", What = "lines", Save = (t, _) => { var s = new StringBuilder(); foreach (var (x, p, y) in parts) s.Append(x).Append(p < 0 ? "" : All(t[p])).Append(y); return Bytes(crlf ? s.Replace("\n", "\r\n").ToString() : s.ToString(), code); } };
        for (int i = 0; i < lines.Length; i++)
        {
            // Lines broken by hand in the middle of a sentence belong together.
            var l = lines[i]; var before = l[..(l.Length - l.TrimStart().Length)]; var w = new StringBuilder(l.Trim()); while (i + 1 < lines.Length && lines[i].TrimEnd().Length is > 45 and < 100 && lines[i + 1].Length > 0 && char.IsLower(lines[i + 1][0])) w.Append(' ').Append(lines[++i].Trim());
            var end = i < lines.Length - 1 ? "\n" : ""; if (!Words(w.ToString())) { parts.Add((before + w, -1, end)); continue; } parts.Add((before, d.Paras.Count, end)); d.Paras.Add([w.ToString()]);
        }
        return d;
    }
    static readonly Regex Lead = new(@"^(\s*(?:(?:>|#{1,6}|[-*+]|\d{1,9}[.)]|\[[ xX]\]|\|)\s+)*(?:\|\s*)?)(.*?)(\s*\|?\s*)$", RegexOptions.Singleline), Inline = new(@"(?<code>`+[^`]+`+|https?://\S+|<[^<>\s][^<>]*>|!\[[^\]]*\]\([^)]*\)|\$[^$\s][^$]*\$)|\[(?<link>[^\]]+)\](?<to>\([^)]*\)|\[[^\]]*\])|(?<m>\*\*|__|~~|\*|(?<![\p{L}\p{N}])_|_(?![\p{L}\p{N}]))(?=\S)(?<in>[^*_~`]+?)(?<=\S)\k<m>");
    static OpenDoc Markdown(byte[] b)
    {
        var (text, code) = Read(b); var lines = text.Replace("\r\n", "\n").Split('\n'); bool crlf = text.Contains("\r\n"); var parts = new List<(string Before, int Para, string After)>(); var marks = new List<(string Open, string Close, bool Keep)[]>(); bool fence = false, front = lines[0].Trim() == "---";
        OpenDoc d = null!; d = new() { Type = "Markdown", Ext = "md", What = "lines", Keep = (p, r) => marks[p][r].Keep, Save = (t, _) => { var s = new StringBuilder(); foreach (var (x, p, y) in parts) { s.Append(x); if (p >= 0) { foreach (var (r, w) in t[p]) { var m = marks[p][r]; var c = w.Trim(); if (m.Open.Length + m.Close.Length == 0 || c.Length == 0) s.Append(w); else s.Append(w[..(w.Length - w.TrimStart().Length)]).Append(m.Open).Append(c).Append(m.Close).Append(w[w.TrimEnd().Length..]); } foreach (var (m, r) in marks[p].Select((m, r) => (m, r))) if (m.Keep && t[p].All(z => z.Run != r)) s.Append(' ').Append(d.Paras[p][r]); } s.Append(y); } return Bytes(crlf ? s.Replace("\n", "\r\n").ToString() : s.ToString(), code); } };
        for (int i = 0; i < lines.Length; i++)
        {
            var l = lines[i]; var end = i < lines.Length - 1 ? "\n" : ""; var tl = l.TrimStart(); if (front) { parts.Add((l, -1, end)); if (i > 0 && l.Trim() is "---" or "...") { if (i > 0) front = false; } continue; } if (tl.StartsWith("```") || tl.StartsWith("~~~")) { fence = !fence; parts.Add((l, -1, end)); continue; }
            if (fence || !Words(l) || (l.StartsWith("    ") || l.StartsWith('\t')) && (i == 0 || lines[i - 1].Trim().Length == 0) && !Regex.IsMatch(tl, @"^([-*+]|\d+[.)])\s") || Regex.IsMatch(tl, @"^\[[^\]]+\]:\s")) { parts.Add((l, -1, end)); continue; }
            // A table's cells are each a text of their own.
            if (tl.StartsWith('|') && tl.TrimEnd().EndsWith('|')) { var cells = l.Split('|'); for (int c = 0; c < cells.Length; c++) Add(cells[c], c < cells.Length - 1 ? "|" : end); continue; }
            Add(l, end);
        }
        return d;
        void Add(string l, string end)
        {
            if (!Words(l)) { parts.Add((l, -1, end)); return; } var m = Lead.Match(l); var body = m.Groups[2].Value; if (!Words(body)) { parts.Add((l, -1, end)); return; } var runs = new List<string>(); var ms = new List<(string, string, bool)>(); int at = 0; void Put(string t, string o = "", string c = "", bool keep = false) { if (t.Length == 0) return; runs.Add(t); ms.Add((o, c, keep)); }
            foreach (Match x in Inline.Matches(body)) { Put(body[at..x.Index]); at = x.Index + x.Length; if (x.Groups["code"].Success) Put(x.Value, keep: true); else if (x.Groups["link"].Success) Put(x.Groups["link"].Value, "[", "]" + x.Groups["to"].Value); else Put(x.Groups["in"].Value, x.Groups["m"].Value, x.Groups["m"].Value); } Put(body[at..]);
            parts.Add((m.Groups[1].Value, d.Paras.Count, m.Groups[3].Value + end)); d.Paras.Add([.. runs]); marks.Add([.. ms]);
        }
    }
    static OpenDoc Subtitles(byte[] b, string ext)
    {
        var (text, code) = Read(b); var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'); bool crlf = text.Contains("\r\n"); var parts = new List<(string Before, int Para, int Lines, string Open, string Close, string After)>(); OpenDoc d = null!; d = new() { Type = "Subtitles", Ext = ext, What = "subtitles", Save = (t, _) => { var s = new StringBuilder(); foreach (var (x, p, n, o, c, y) in parts) s.Append(x).Append(p < 0 ? "" : o + Balance(All(t[p]), n) + c).Append(y); return Bytes(crlf ? s.Replace("\n", "\r\n").ToString() : s.ToString(), code); } };
        bool cue = false; int cues = 0; for (int i = 0; i < lines.Length; i++)
        {
            var end = i < lines.Length - 1 ? "\n" : ""; if (lines[i].Contains("-->")) { cue = true; cues++; parts.Add((lines[i], -1, 0, "", "", end)); continue; } if (lines[i].Trim().Length == 0) cue = false; if (!cue) { parts.Add((lines[i], -1, 0, "", "", end)); continue; }
            var l = new List<string>(); while (i < lines.Length && lines[i].Trim().Length > 0) l.Add(lines[i++].Trim()); i--; end = i < lines.Length - 1 ? "\n" : ""; bool talk = l.Count > 1 && l.All(x => x.StartsWith('-') || x.StartsWith('–')); // two people: a line each
            foreach (var (one, k) in (talk ? l : [string.Join(' ', l)]).Select((x, k) => (x, k))) { var e = talk && k < l.Count - 1 ? "\n" : end; var m = Regex.Match(one, @"^((?:<[^<>]+>|\{\\[^}]*\})*[-–]?\s*(?:<[^<>]+>)*)(.*?)((?:</[^<>]+>)*)$", RegexOptions.Singleline); var w = Regex.Replace(m.Groups[2].Value, "<[^<>]+>", ""); if (!Words(w)) { parts.Add((one, -1, 0, "", "", e)); continue; } parts.Add(("", d.Paras.Count, talk ? 1 : l.Count, m.Groups[1].Value, m.Groups[3].Value, e)); d.Paras.Add([w]); }
        }
        if (cues == 0) throw new TranslateEngineException("There are no subtitles in this file."); return d;
    }
    /// <summary>A subtitle in as many lines as it had (two when it grew long), about equally long.</summary>
    internal static string Balance(string s, int lines) { if (lines < 2 && s.Length > 44) lines = 2; if (lines < 2 || s.Length < 24 || !s.Contains(' ')) return s; var o = new List<string>(); while (lines > 1 && s.Contains(' ')) { int want = s.Length / lines, best = -1; for (int i = 1; i < s.Length - 1; i++) if (s[i] == ' ' && (best < 0 || Math.Abs(i - want) < Math.Abs(best - want))) best = i; if (best < 0) break; o.Add(s[..best]); s = s[(best + 1)..]; lines--; } o.Add(s); return string.Join('\n', o); }

    // ── Word
    static OpenDoc Word(byte[] b)
    {
        var (doc, ms, paras) = DocxTranslate.Open(b); var d = new OpenDoc { Type = "Word document", Ext = "docx", Save = (t, _) => { for (int i = 0; i < paras.Count; i++) { var o = Pieces.InOrder(t[i], Runs(paras[i])); for (int r = 0; r < o.Length; r++) { var x = paras[i].Runs[r]; x[0].Text = o[r]; x[0].Space = DocumentFormat.OpenXml.SpaceProcessingModeValues.Preserve; for (int k = 1; k < x.Count; k++) x[k].Remove(); } } return DocxTranslate.Save(doc, ms); } }; foreach (var p in paras) d.Paras.Add(Runs(p)); return d; static string[] Runs(DocxTranslate.Para p) => p.Runs.Select(r => string.Concat(r.Select(t => t.Text))).ToArray();
    }

    // ── zipped XML
    static readonly XmlReaderSettings Safe = new() { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, MaxCharactersFromEntities = 1000 };
    static XDocument Xml(string s) { using var r = XmlReader.Create(new StringReader(s.TrimStart('\uFEFF')), Safe); return XDocument.Load(r, LoadOptions.PreserveWhitespace); }
    static string Text(ZipArchiveEntry e) { if (e.Length > 200_000_000) throw new TranslateEngineException("This document is too large."); using var r = new StreamReader(e.Open(), Encoding.UTF8); return r.ReadToEnd(); }
    static ZipArchive Zip(byte[] b) { try { return new(new MemoryStream(b), ZipArchiveMode.Read); } catch (InvalidDataException) { throw new TranslateEngineException("The file is damaged, or it has a password."); } }
    /// <summary>The same archive with some of its files changed (and the first one stored plainly, as EPUB wants its “mimetype”).</summary>
    static byte[] Pack(byte[] b, Dictionary<string, string> changed)
    {
        using var z = Zip(b); var m = new MemoryStream(); using (var o = new ZipArchive(m, ZipArchiveMode.Create, true)) foreach (var e in z.Entries) { var n = o.CreateEntry(e.FullName, e.FullName == "mimetype" ? CompressionLevel.NoCompression : CompressionLevel.Optimal); n.LastWriteTime = e.LastWriteTime; using var w = n.Open(); if (changed.TryGetValue(e.FullName, out var s)) w.Write(new UTF8Encoding(false).GetBytes(s)); else { using var r = e.Open(); r.CopyTo(w); } } return m.ToArray();
    }
    static readonly XNamespace X = XNamespace.Xml;
    static OpenDoc Office(byte[] b, string type, string ext, string what, string files, string para, string run)
    {
        using var z = Zip(b); var docs = new List<(string Name, XDocument Doc)>(); var paras = new List<XElement[]>(); foreach (var e in z.Entries.Where(e => Regex.IsMatch(e.FullName, files)).OrderBy(e => e.FullName.Length).ThenBy(e => e.FullName, StringComparer.Ordinal))
        {
            var x = Xml(Text(e)); int had = paras.Count; foreach (var p in x.Descendants().Where(n => n.Name.LocalName == para || ext == "xlsx" && n.Name.LocalName == "is")) { var t = p.Descendants().Where(n => n.Name.LocalName == "t" && n.Ancestors().TakeWhile(a => a != p).All(a => a.Name.LocalName is not ("rPh" or "p" or "fld"))).ToArray(); if (t.Length > 0 && Words(string.Concat(t.Select(n => n.Value)))) paras.Add(t); } if (paras.Count > had) docs.Add((e.FullName, x));
        }
        if (z.Entries.All(e => !e.FullName.StartsWith(ext == "pptx" ? "ppt/" : "xl/"))) throw new TranslateEngineException($"That isn't a {type}.");
        var d = new OpenDoc { Type = type, Ext = ext, What = what, Save = (t, _) => { for (int i = 0; i < paras.Count; i++) { var o = Pieces.InOrder(t[i], paras[i].Select(n => n.Value).ToArray()); for (int r = 0; r < o.Length; r++) { paras[i][r].Value = o[r]; if (ext == "xlsx") paras[i][r].SetAttributeValue(X + "space", "preserve"); } } return Pack(b, docs.ToDictionary(x => x.Name, x => Whole(x.Doc))); } }; foreach (var p in paras) d.Paras.Add(p.Select(n => n.Value).ToArray()); return d;
    }
    static string Whole(XDocument d) => "<?xml version=\"1.0\" encoding=\"UTF-8\"" + (d.Declaration?.Standalone is { } s ? $" standalone=\"{s}\"" : "") + "?>\n" + d.Root!.ToString(SaveOptions.DisableFormatting);
    static readonly HashSet<string> InText = ["a", "abbr", "b", "bdi", "bdo", "big", "cite", "code", "data", "del", "dfn", "em", "font", "i", "img", "ins", "kbd", "mark", "q", "s", "samp", "small", "span", "strong", "sub", "sup", "time", "tt", "u", "var", "wbr", "br"], Not = ["script", "style", "pre", "svg", "math", "rt", "rp"];
    static OpenDoc Epub(byte[] b)
    {
        using var z = Zip(b); if (z.GetEntry("META-INF/encryption.xml") is { } lockd && Regex.IsMatch(Text(lockd), @"URI=""[^""]+\.x?html?""", RegexOptions.IgnoreCase)) throw new TranslateEngineException("This book is protected against copying, so it can't be read here."); if (z.GetEntry("META-INF/container.xml") is null) throw new TranslateEngineException("That isn't an EPUB book.");
        var docs = new List<(string Name, string Head, XDocument Doc)>(); var paras = new List<XText[]>(); string? opf = null, opfText = null;
        foreach (var e in z.Entries)
        {
            var n = e.FullName.ToLowerInvariant(); if (n.EndsWith(".opf")) { opf = e.FullName; opfText = Text(e); continue; } bool ncx = n.EndsWith(".ncx"); if (!ncx && !Regex.IsMatch(n, @"\.x?html?$")) continue; var s = Regex.Replace(Text(e), @"&([a-zA-Z][a-zA-Z0-9]*);", m => m.Groups[1].Value is "amp" or "lt" or "gt" or "quot" or "apos" ? m.Value : System.Net.WebUtility.HtmlDecode(m.Value)); XDocument x; try { x = Xml(s); } catch (XmlException) { continue; } // (a broken page stays as it is)
            int had = paras.Count; if (ncx) foreach (var t in x.Descendants().Where(t => t.Name.LocalName == "text")) { var l = t.Nodes().OfType<XText>().ToArray(); if (l.Length > 0 && Words(t.Value)) paras.Add(l); } else if (x.Root!.Elements().FirstOrDefault(y => y.Name.LocalName == "body") is { } body) Walk(body);
            if (paras.Count > had) docs.Add((e.FullName, Regex.Match(s, @"<!DOCTYPE[^>\[]*>", RegexOptions.IgnoreCase).Value, x));
        }
        var d = new OpenDoc { Type = "EPUB book", Ext = "epub", Save = (t, to) => { for (int i = 0; i < paras.Count; i++) { var o = Pieces.InOrder(t[i], paras[i].Select(n => n.Value).ToArray()); for (int r = 0; r < o.Length; r++) paras[i][r].Value = o[r]; } var c = docs.ToDictionary(x => x.Name, x => { if (x.Doc.Root!.Name.LocalName == "html") { x.Doc.Root.SetAttributeValue("lang", to); x.Doc.Root.SetAttributeValue(X + "lang", to); if (to is "ar" or "fa" or "he" or "ur") x.Doc.Root.SetAttributeValue("dir", "rtl"); } return "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" + (x.Head.Length > 0 ? x.Head + "\n" : "") + x.Doc.Root.ToString(SaveOptions.DisableFormatting); }); if (opf is not null) c[opf] = Regex.Replace(opfText!, @"(<dc:language[^>]*>)[^<]*(</dc:language>)", m => m.Groups[1].Value + to + m.Groups[2].Value); return Pack(b, c); } };
        foreach (var p in paras) d.Paras.Add(p.Select(n => n.Value).ToArray()); return d;
        // Words that stand together (with the bold and linked ones among them) are one paragraph; every other element ends it.
        void Walk(XElement e)
        {
            var run = new List<XText>(); void End() { if (run.Count > 0 && Words(string.Concat(run.Select(t => t.Value)))) paras.Add([.. run]); run.Clear(); } void In(XElement p) { foreach (var n in p.Nodes()) { if (n is XText t) { if (t.Value.Length > 0) run.Add(t); } else if (n is XElement x) { var name = x.Name.LocalName; if (Not.Contains(name)) { if (name is not ("rt" or "rp")) End(); } else if (name == "br") End(); else if (InText.Contains(name) || name is "ruby" or "rb") In(x); else { End(); In(x); End(); } } } } In(e); End();
        }
    }

    // ── scanned PDFs
    /// <summary>The words of pages that are only pictures, read by macOS, where they stand. Not on the UI thread.</summary>
    public static List<PdfTextBlock> ReadScans(string path, HashSet<int> have, string? language, Action<int, int> at, CancellationToken ct)
    {
        using var pdf = Pdf.Open(path) ?? throw new TranslateEngineException("The PDF can't be opened."); if (pdf.Locked) throw new TranslateEngineException("This PDF has a password. Save a copy without it (Arctolite Reader or Preview can), then translate that."); var all = new List<PdfTextBlock>(); int n = pdf.Count;
        for (int i = 0; i < n; i++)
        {
            ct.ThrowIfCancellationRequested(); if (have.Contains(i + 1)) continue; at(i + 1, n); var size = pdf.SizeOf(i); if (size.Width <= 0) continue; using var pic = pdf.Render(i, Math.Min(200.0 / 72, 4000 / Math.Max(size.Width, size.Height))); if (pic is null) continue; int w = pic.PixelSize.Width, h = pic.PixelSize.Height; using var m = new MemoryStream(); pic.Save(m, new PngBitmapEncoderOptions());
            var (lines, tight) = TranslateOcr.Read(m.ToArray(), w, h, language); double k = size.Width / w; foreach (var b in OcrLayout.Group(lines, tight)) if (Words(b.Text)) all.Add(new PdfTextBlock(i + 1, b.Text, b.X * k, size.Height - (b.Y + b.H) * k, b.W * k, b.H * k, Math.Max(5, b.H * k / Math.Max(1, b.Lines) * 0.82), b.Lines));
        }
        return all;
    }
}
