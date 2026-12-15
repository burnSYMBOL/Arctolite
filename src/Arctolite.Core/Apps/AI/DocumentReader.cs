using System.IO.Compression;
using System.Text;
using System.Xml;

namespace Arctolite.Core.Apps.AI;

/// <summary>
/// Reads a document the user attaches into plain text for <see cref="AskOptions.Documents"/>: .txt, .md, .csv/.tsv,
/// .json/.xml/.log and other text, .html, .pdf (PdfPig), and Word .docx / Excel .xlsx read straight from their
/// OOXML parts with a streaming XmlReader (no Office library).
/// </summary>
public static class DocumentReader
{
    public static readonly string[] Extensions = { ".txt", ".md", ".markdown", ".csv", ".tsv", ".json", ".xml", ".log", ".ini", ".yaml", ".yml", ".html", ".htm", ".xhtml", ".pdf", ".docx", ".xlsx", ".pptx", ".odt", ".epub", ".eml", ".rtf" };

    /// <summary>Most bytes read out of one part of a zip-based document (.docx, .pptx, .epub…): a "zip bomb" stops there.</summary>
    public const long MaxPartBytes = 64L * 1024 * 1024;
    /// <summary>Most bytes read out of all the parts of one zip-based document together.</summary>
    public const long MaxZipBytes = 256L * 1024 * 1024;
    /// <summary>Most parts (slides, chapters) read from one document.</summary>
    public const int MaxParts = 2000;

    /// <summary>Longest text kept per document (the question's best passages are picked from it).</summary>
    public const int MaxChars = 2_000_000;

    /// <summary>Bigger files aren't read (they would take too long and too much memory in the shared Launch process).</summary>
    public const long MaxFileBytes = 50L * 1024 * 1024;

    public static bool CanRead(string path) => Extensions.Contains(Path.GetExtension(path).ToLowerInvariant());

    /// <summary>
    /// Source code and config files: read as plain text when attached to a question (not indexed by "Search my
    /// files", which stays with documents). The answer cites them like any other attached document.
    /// </summary>
    public static readonly string[] CodeExtensions =
    {
        ".cs", ".csx", ".vb", ".fs", ".py", ".pyw", ".ipynb", ".js", ".mjs", ".cjs", ".ts", ".tsx", ".jsx", ".java", ".kt", ".kts", ".scala", ".groovy",
        ".c", ".h", ".cpp", ".cc", ".cxx", ".hpp", ".hh", ".m", ".mm", ".swift", ".go", ".rs", ".rb", ".php", ".pl", ".pm", ".lua", ".r", ".jl", ".dart",
        ".sh", ".bash", ".zsh", ".ps1", ".psm1", ".bat", ".cmd", ".sql", ".css", ".scss", ".less", ".vue", ".svelte", ".toml", ".cfg", ".conf",
        ".props", ".targets", ".csproj", ".sln", ".slnx", ".gradle", ".dockerfile", ".tex", ".rst", ".diff", ".patch", ".srt", ".vtt",
    };

    /// <summary>Everything that can be attached to a question: the documents plus source code.</summary>
    public static readonly string[] AttachExtensions = Extensions.Concat(CodeExtensions).Distinct().ToArray();

    public static bool IsCode(string path) => CodeExtensions.Contains(Path.GetExtension(path).ToLowerInvariant());

    /// <summary>True for any file a question can have attached (documents and source code).</summary>
    public static bool CanAttach(string path) => AttachExtensions.Contains(Path.GetExtension(path).ToLowerInvariant());

    /// <summary>The Markdown fence language for a code file (".py" → "python"), or the extension without its dot.</summary>
    public static string CodeLanguage(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".cs" or ".csx" => "csharp", ".py" or ".pyw" => "python", ".js" or ".mjs" or ".cjs" or ".jsx" => "javascript", ".ts" or ".tsx" => "typescript",
        ".rb" => "ruby", ".rs" => "rust", ".kt" or ".kts" => "kotlin", ".sh" or ".bash" or ".zsh" => "bash", ".ps1" or ".psm1" => "powershell",
        ".bat" or ".cmd" => "batch", ".h" or ".c" => "c", ".cpp" or ".cc" or ".cxx" or ".hpp" or ".hh" => "cpp", ".md" => "markdown",
        var e => e.TrimStart('.'),
    };

    public static Task<AIDocument?> ReadAsync(string path, CancellationToken ct = default) => Task.Run(() => Read(path), ct);

    /// <summary>The document's text, or null when it can't be read (missing, locked, damaged, encrypted). Synchronous and possibly slow: call it on a worker thread.</summary>
    public static AIDocument? Read(string path)
    {
        try { return ReadOrThrow(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or System.Xml.XmlException or ArgumentException or NotSupportedException or UriFormatException)
        {
            return null;
        }
    }

    /// <summary>Like <see cref="Read"/> but throws on a file that can't be read.</summary>
    public static AIDocument ReadOrThrow(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        var title = Path.GetFileNameWithoutExtension(path);
        var size = new FileInfo(path).Length;
        if (size > MaxFileBytes) throw new InvalidDataException($"{Path.GetFileName(path)} is too big to read ({size / 1048576} MB; the limit is {MaxFileBytes / 1048576} MB)");
        string text;
        switch (ext)
        {
            case ".docx":
                (text, var t) = ReadDocx(File.OpenRead(path));
                if (!string.IsNullOrWhiteSpace(t)) title = t!;
                break;
            case ".xlsx":
                text = ReadXlsx(File.OpenRead(path));
                break;
            case ".pdf":
                var pdf = PageReader.FromPdf(path, File.ReadAllBytes(path), maxPages: 500, maxChars: MaxChars, inflateLimit: 512L * 1024 * 1024, timeLimit: TimeSpan.FromSeconds(60));
                text = pdf?.Text ?? "";
                if (pdf is not null && !string.IsNullOrWhiteSpace(pdf.Title) && pdf.Title != Path.GetFileName(path)) title = pdf.Title;
                break;
            case ".pptx":
                (text, var pt) = ReadPptx(File.OpenRead(path));
                if (!string.IsNullOrWhiteSpace(pt)) title = pt!;
                break;
            case ".odt":
                (text, var ot) = ReadOdt(File.OpenRead(path));
                if (!string.IsNullOrWhiteSpace(ot)) title = ot!;
                break;
            case ".epub":
                (text, var et) = ReadEpub(File.OpenRead(path));
                if (!string.IsNullOrWhiteSpace(et)) title = et!;
                break;
            case ".eml":
                (text, var mt) = ReadEml(File.OpenRead(path));
                if (!string.IsNullOrWhiteSpace(mt)) title = mt!;
                break;
            case ".html" or ".htm" or ".xhtml":
                var x = ContentExtractor.Extract(ReadText(path), new Uri(Path.GetFullPath(path)), MaxChars);
                text = x.Text;
                if (!string.IsNullOrWhiteSpace(x.Title)) title = x.Title;
                break;
            case ".rtf":
                text = StripRtf(ReadText(path));
                break;
            case ".ipynb":
                text = ReadNotebook(ReadText(path));
                break;
            default:
                text = ReadText(path);
                break;
        }
        // Code keeps its indentation (Python means it); documents are tidied.
        text = CodeExtensions.Contains(ext) ? text.Replace("\r\n", "\n").Replace('\r', '\n').Trim('\n') : AIText.Tidy(text);
        if (text.Length > MaxChars) text = text[..MaxChars];
        return new AIDocument(Path.GetFullPath(path), title, text);
    }

    /// <summary>A Jupyter notebook's cells (code and Markdown), outputs left out.</summary>
    public static string ReadNotebook(string json)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json, new System.Text.Json.JsonDocumentOptions { MaxDepth = 64 });
            if (!doc.RootElement.TryGetProperty("cells", out var cells) || cells.ValueKind != System.Text.Json.JsonValueKind.Array) return json;
            var sb = new StringBuilder();
            int n = 0;
            foreach (var c in cells.EnumerateArray())
            {
                var kind = c.TryGetProperty("cell_type", out var k) ? k.GetString() : null;
                string src = !c.TryGetProperty("source", out var s) ? ""
                    : s.ValueKind == System.Text.Json.JsonValueKind.Array ? string.Concat(s.EnumerateArray().Select(x => x.GetString()))
                    : s.GetString() ?? "";
                if (src.Trim().Length == 0) continue;
                n++;
                if (kind == "code") sb.Append("In [").Append(n).Append("]:\n").Append(src.TrimEnd()).Append("\n\n");
                else sb.Append(src.TrimEnd()).Append("\n\n");
            }
            return sb.ToString();
        }
        catch (System.Text.Json.JsonException) { return json; }
    }

    static string ReadText(string path)
    {
        // Enough bytes for MaxChars characters in any encoding; the rest isn't read.
        using var fs = File.OpenRead(path);
        var bytes = new byte[(int)Math.Min(fs.Length, MaxChars * 4L)];
        int n = 0, r;
        while (n < bytes.Length && (r = fs.Read(bytes, n, bytes.Length - n)) > 0) n += r;
        return PageReader.Decode(bytes.AsSpan(0, n), null);
    }

    const string W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    const string S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    const string R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    // MaxCharactersInDocument bounds a decompression bomb (a tiny .docx whose XML inflates to gigabytes).
    static XmlReader Xml(Stream s) => XmlReader.Create(s, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true, IgnoreWhitespace = false, MaxCharactersInDocument = 200_000_000 });

    /// <summary>A Word document's text: paragraphs on their own lines, table cells separated by " | ", plus its title.</summary>
    public static (string Text, string? Title) ReadDocx(Stream stream)
    {
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        var sb = new StringBuilder();
        var main = zip.GetEntry("word/document.xml") ?? throw new InvalidDataException("Not a Word document");
        using (var s = main.Open())
        using (var r = Xml(s))
        {
            r.Read();
            while (!r.EOF && sb.Length < MaxChars)
            {
                if (r.NodeType == XmlNodeType.Element && r.NamespaceURI == W)
                {
                    switch (r.LocalName)
                    {
                        case "t": sb.Append(r.ReadElementContentAsString()); continue; // already moved past </w:t>
                        case "tab": sb.Append('\t'); break;
                        case "br" or "cr": sb.Append('\n'); break;
                    }
                }
                else if (r.NodeType == XmlNodeType.EndElement && r.NamespaceURI == W)
                {
                    switch (r.LocalName)
                    {
                        case "p": sb.Append('\n'); break;
                        case "tc": if (sb.Length > 0 && sb[^1] == '\n') sb.Length--; sb.Append(" | "); break;
                        case "tr": sb.Append('\n'); break;
                    }
                }
                r.Read();
            }
        }
        string? title = null;
        if (zip.GetEntry("docProps/core.xml") is { } core)
        {
            using var s = core.Open();
            using var r = Xml(s);
            while (r.Read())
                if (r.NodeType == XmlNodeType.Element && r.LocalName == "title") { title = r.ReadElementContentAsString().Trim(); break; }
        }
        return (sb.ToString(), string.IsNullOrEmpty(title) ? null : title);
    }

    /// <summary>An Excel workbook's text: "## Sheet name" then one line per row, cells separated by " | ".</summary>
    public static string ReadXlsx(Stream stream, int maxRows = 20_000)
    {
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        var shared = new List<string>();
        if (zip.GetEntry("xl/sharedStrings.xml") is { } ss)
        {
            using var s = ss.Open();
            using var r = Xml(s);
            StringBuilder? cur = null;
            int depthRph = 0;
            long sharedChars = 0;
            r.Read();
            while (!r.EOF && sharedChars < MaxChars)
            {
                if (r.NodeType == XmlNodeType.Element && r.NamespaceURI == S)
                {
                    if (r.LocalName == "si") { if (r.IsEmptyElement) shared.Add(""); else cur = new StringBuilder(); }
                    else if (r.LocalName == "rPh" && !r.IsEmptyElement) depthRph++; // phonetic hints aren't text
                    else if (r.LocalName == "t")
                    {
                        var t = r.ReadElementContentAsString();
                        if (cur is not null && depthRph == 0) cur.Append(t);
                        continue;
                    }
                }
                else if (r.NodeType == XmlNodeType.EndElement && r.NamespaceURI == S)
                {
                    if (r.LocalName == "rPh") depthRph--;
                    else if (r.LocalName == "si" && cur is not null) { shared.Add(cur.ToString()); sharedChars += cur.Length; cur = null; }
                }
                r.Read();
            }
        }

        // Sheet names and their parts.
        var rels = new Dictionary<string, string>();
        if (zip.GetEntry("xl/_rels/workbook.xml.rels") is { } relEntry)
        {
            using var s = relEntry.Open();
            using var r = Xml(s);
            while (r.Read())
                if (r.NodeType == XmlNodeType.Element && r.LocalName == "Relationship" && r.GetAttribute("Id") is { } id && r.GetAttribute("Target") is { } target)
                    rels[id] = target.StartsWith('/') ? target.TrimStart('/') : "xl/" + target;
        }
        var sheets = new List<(string Name, string Part)>();
        if (zip.GetEntry("xl/workbook.xml") is { } wb)
        {
            using var s = wb.Open();
            using var r = Xml(s);
            while (r.Read())
                if (r.NodeType == XmlNodeType.Element && r.LocalName == "sheet" && r.NamespaceURI == S)
                {
                    var name = r.GetAttribute("name") ?? "Sheet";
                    var rid = r.GetAttribute("id", R);
                    if (rid is not null && rels.TryGetValue(rid, out var part)) sheets.Add((name, part));
                }
        }
        if (sheets.Count == 0)
            sheets = zip.Entries.Where(e => e.FullName.StartsWith("xl/worksheets/sheet", StringComparison.Ordinal) && e.FullName.EndsWith(".xml", StringComparison.Ordinal))
                .OrderBy(e => e.FullName.Length).ThenBy(e => e.FullName).Select((e, i) => ($"Sheet{i + 1}", e.FullName)).ToList();

        var sb = new StringBuilder();
        int rows = 0;
        foreach (var (name, part) in sheets)
        {
            if (sb.Length >= MaxChars) break;
            var entry = zip.GetEntry(part);
            if (entry is null) continue;
            sb.Append("## ").Append(name).Append('\n');
            using var s = entry.Open();
            using var r = Xml(s);
            var cells = new List<string>();
            string? type = null;
            string? value = null;
            r.Read();
            while (!r.EOF && rows < maxRows && sb.Length < MaxChars)
            {
                if (r.NodeType == XmlNodeType.Element && r.NamespaceURI == S)
                {
                    if (r.LocalName == "row") cells.Clear();
                    else if (r.LocalName == "c")
                    {
                        type = r.GetAttribute("t"); value = null;
                        if (r.IsEmptyElement) cells.Add("");
                    }
                    else if (r.LocalName == "v" || (r.LocalName == "t" && type == "inlineStr"))
                    {
                        value = (value ?? "") + r.ReadElementContentAsString();
                        continue;
                    }
                }
                else if (r.NodeType == XmlNodeType.EndElement && r.NamespaceURI == S)
                {
                    if (r.LocalName == "c")
                    {
                        string v = value ?? "";
                        if (type == "s" && int.TryParse(v, out var idx) && idx >= 0 && idx < shared.Count) v = shared[idx];
                        else if (type == "b") v = v == "1" ? "TRUE" : "FALSE";
                        cells.Add(v.Trim());
                        type = null; value = null;
                    }
                    else if (r.LocalName == "row")
                    {
                        while (cells.Count > 0 && cells[^1].Length == 0) cells.RemoveAt(cells.Count - 1);
                        if (cells.Count > 0) { sb.Append(string.Join(" | ", cells)).Append('\n'); rows++; }
                    }
                }
                r.Read();
            }
            sb.Append('\n');
        }
        return sb.ToString();
    }

    /// <summary>Very small RTF-to-text: drops control words and groups like \fonttbl, keeps the text.</summary>
    public static string StripRtf(string rtf)
    {
        var sb = new StringBuilder();
        int depth = 0, skipDepth = -1;
        for (int i = 0; i < rtf.Length; i++)
        {
            char c = rtf[i];
            if (c == '{') { depth++; continue; }
            if (c == '}') { if (depth == skipDepth) skipDepth = -1; depth--; continue; }
            if (c == '\\')
            {
                int j = i + 1;
                if (j < rtf.Length && (rtf[j] is '\\' or '{' or '}')) { if (skipDepth < 0) sb.Append(rtf[j]); i = j; continue; }
                if (j < rtf.Length && rtf[j] == '\'' && j + 2 < rtf.Length)
                {
                    if (skipDepth < 0 && int.TryParse(rtf.AsSpan(j + 1, 2), System.Globalization.NumberStyles.HexNumber, null, out var code)) sb.Append((char)code);
                    i = j + 2; continue;
                }
                while (j < rtf.Length && char.IsLetter(rtf[j])) j++;
                var word = rtf[(i + 1)..j];
                while (j < rtf.Length && (char.IsDigit(rtf[j]) || rtf[j] == '-')) j++;
                if (j < rtf.Length && rtf[j] == ' ') j++;
                if (word is "fonttbl" or "colortbl" or "stylesheet" or "info" or "pict" or "object" or "header" or "footer" or "*") { if (skipDepth < 0) skipDepth = depth; }
                else if (skipDepth < 0 && word is "par" or "line") sb.Append('\n');
                else if (skipDepth < 0 && word == "tab") sb.Append('\t');
                i = j - 1;
                continue;
            }
            if (skipDepth >= 0 || c == '\r' || c == '\n') continue;
            sb.Append(c);
        }
        return sb.ToString();
    }

    // ---------------------------------------------------------------- zip parts, bounded

    /// <summary>A zip archive whose parts are only ever read through <see cref="Part"/> (bounded per part and in total).</summary>
    sealed class BoundedZip(Stream stream) : IDisposable
    {
        public readonly ZipArchive Zip = new(stream, ZipArchiveMode.Read);
        long _total;
        public void Dispose() => Zip.Dispose();

        public ZipArchiveEntry? Entry(string name)
        {
            name = name.Replace('\\', '/').TrimStart('/');
            return Zip.GetEntry(name) ?? Zip.Entries.FirstOrDefault(e => string.Equals(e.FullName, name, StringComparison.OrdinalIgnoreCase));
        }

        public Stream Part(ZipArchiveEntry e)
        {
            if (e.Length > MaxPartBytes) throw new InvalidDataException($"{e.FullName} is too big");
            return new LimitedStream(e.Open(), MaxPartBytes, n =>
            {
                _total += n;
                if (_total > MaxZipBytes) throw new InvalidDataException("The document inflates to too much data");
            });
        }

        public XmlReader XmlPart(ZipArchiveEntry e) => XmlReader.Create(Part(e), new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, IgnoreComments = true, MaxCharactersInDocument = 100_000_000, CloseInput = true });

        public string TextPart(ZipArchiveEntry e)
        {
            using var s = Part(e);
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            return PageReader.Decode(ms.GetBuffer().AsSpan(0, (int)ms.Length), null);
        }
    }

    /// <summary>Reads at most <c>max</c> bytes (whatever the entry claims its size is), reporting each read.</summary>
    sealed class LimitedStream(Stream inner, long max, Action<int> onRead) : Stream
    {
        long _read;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => _read; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override int Read(byte[] buffer, int offset, int count)
        {
            int n = inner.Read(buffer, offset, count);
            _read += n;
            if (_read > max) throw new InvalidDataException("A part of the document inflates to too much data");
            onRead(n);
            return n;
        }
        protected override void Dispose(bool disposing) { if (disposing) inner.Dispose(); base.Dispose(disposing); }
    }

    // ---------------------------------------------------------------- PowerPoint

    const string A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    const string P = "http://schemas.openxmlformats.org/presentationml/2006/main";
    const string PkgRels = "http://schemas.openxmlformats.org/package/2006/relationships";

    /// <summary>A presentation's text: "## Slide n" then the slide's text, then its speaker notes; plus its title.</summary>
    public static (string Text, string? Title) ReadPptx(Stream stream)
    {
        using var z = new BoundedZip(stream);
        var pres = z.Entry("ppt/presentation.xml") ?? throw new InvalidDataException("Not a PowerPoint presentation");
        var rels = ReadRels(z, "ppt/_rels/presentation.xml.rels", "ppt/");
        var slides = new List<string>();
        using (var r = z.XmlPart(pres))
            while (r.Read())
                if (r.NodeType == XmlNodeType.Element && r.LocalName == "sldId" && r.NamespaceURI == P && r.GetAttribute("id", R) is { } rid && rels.TryGetValue(rid, out var part))
                    slides.Add(part);
        if (slides.Count == 0)
            slides = z.Zip.Entries.Where(e => System.Text.RegularExpressions.Regex.IsMatch(e.FullName, @"^ppt/slides/slide\d+\.xml$"))
                .OrderBy(e => e.FullName.Length).ThenBy(e => e.FullName, StringComparer.Ordinal).Select(e => e.FullName).ToList(); // number order (any length)
        var sb = new StringBuilder();
        int n = 0;
        foreach (var part in slides.Take(MaxParts))
        {
            if (sb.Length >= MaxChars) break;
            var entry = z.Entry(part);
            if (entry is null) continue;
            n++;
            sb.Append("## Slide ").Append(n).Append('\n');
            sb.Append(DrawingText(z, entry)).Append('\n');
            // Speaker notes: the slide's relationship to its notesSlide.
            var dir = part[..(part.LastIndexOf('/') + 1)];
            var slideRels = ReadRels(z, dir + "_rels/" + part[(part.LastIndexOf('/') + 1)..] + ".rels", dir);
            var notes = slideRels.Values.FirstOrDefault(v => v.Contains("notesSlide", StringComparison.OrdinalIgnoreCase));
            if (notes is not null && z.Entry(notes) is { } ne)
            {
                var t = DrawingText(z, ne, skipPlaceholders: true).Trim();
                if (t.Length > 0) sb.Append("Notes: ").Append(t).Append('\n');
            }
            sb.Append('\n');
        }
        return (sb.ToString(), CoreTitle(z));
    }

    /// <summary>The text in a slide's (or notes page's) shapes: one line per paragraph.</summary>
    static string DrawingText(BoundedZip z, ZipArchiveEntry entry, bool skipPlaceholders = false)
    {
        var sb = new StringBuilder();
        using var r = z.XmlPart(entry);
        int skipDepth = -1;
        r.Read();
        while (!r.EOF && sb.Length < MaxChars)
        {
            if (r.NodeType == XmlNodeType.Element)
            {
                // Notes pages repeat the slide image and its number: only the body placeholder holds the notes.
                if (skipPlaceholders && skipDepth < 0 && r.LocalName == "ph" && r.NamespaceURI == P && r.GetAttribute("type") is "sldImg" or "sldNum" or "hdr" or "ftr" or "dt")
                    skipDepth = 1;
                if (r.LocalName == "t" && r.NamespaceURI == A)
                {
                    var t = r.ReadElementContentAsString();
                    if (skipDepth < 0) sb.Append(t);
                    continue;
                }
                if (r.LocalName == "br" && r.NamespaceURI == A) sb.Append('\n');
            }
            else if (r.NodeType == XmlNodeType.EndElement)
            {
                if (r.LocalName == "p" && r.NamespaceURI == A && sb.Length > 0 && sb[^1] != '\n') sb.Append('\n');
                if (r.LocalName == "sp" && r.NamespaceURI == P) skipDepth = -1;
            }
            r.Read();
        }
        return sb.ToString();
    }

    /// <summary>A part's relationships: id → part name (resolved against <paramref name="baseDir"/>).</summary>
    static Dictionary<string, string> ReadRels(BoundedZip z, string relsPart, string baseDir)
    {
        var map = new Dictionary<string, string>();
        if (z.Entry(relsPart) is not { } e) return map;
        using var r = z.XmlPart(e);
        while (r.Read())
            if (r.NodeType == XmlNodeType.Element && r.LocalName == "Relationship" && r.GetAttribute("Id") is { } id && r.GetAttribute("Target") is { } target && r.GetAttribute("TargetMode") != "External")
                map[id] = ResolvePart(baseDir, target);
        return map;
    }

    /// <summary>"ppt/slides/" + "../notesSlides/n1.xml" → "ppt/notesSlides/n1.xml".</summary>
    static string ResolvePart(string baseDir, string target)
    {
        target = Uri.UnescapeDataString(target.Split('#')[0]);
        if (target.StartsWith('/')) return target.TrimStart('/');
        var parts = (baseDir + target).Split('/').ToList();
        var stack = new List<string>();
        foreach (var p in parts)
        {
            if (p == "..") { if (stack.Count > 0) stack.RemoveAt(stack.Count - 1); }
            else if (p != "." && p.Length > 0) stack.Add(p);
        }
        return string.Join('/', stack);
    }

    static string? CoreTitle(BoundedZip z)
    {
        if (z.Entry("docProps/core.xml") is not { } core) return null;
        using var r = z.XmlPart(core);
        while (r.Read())
            if (r.NodeType == XmlNodeType.Element && r.LocalName == "title") { var t = r.ReadElementContentAsString().Trim(); return t.Length == 0 ? null : t; }
        return null;
    }

    // ---------------------------------------------------------------- OpenDocument text

    const string OdfText = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";

    /// <summary>An OpenDocument text's (.odt) paragraphs and headings, one per line; plus its title.</summary>
    public static (string Text, string? Title) ReadOdt(Stream stream)
    {
        using var z = new BoundedZip(stream);
        var content = z.Entry("content.xml") ?? throw new InvalidDataException("Not an OpenDocument file");
        var sb = new StringBuilder();
        int inPara = 0;
        using (var r = z.XmlPart(content))
        {
            r.Read();
            while (!r.EOF && sb.Length < MaxChars)
            {
                if (r.NodeType == XmlNodeType.Element && r.NamespaceURI == OdfText)
                {
                    if (r.LocalName is "p" or "h") { if (r.IsEmptyElement) sb.Append('\n'); else inPara++; }
                    switch (r.LocalName)
                    {
                        case "tab": sb.Append('\t'); break;
                        case "line-break": sb.Append('\n'); break;
                        case "s": sb.Append(' ', Math.Clamp(int.TryParse(r.GetAttribute("c", OdfText), out var c) ? c : 1, 1, 100)); break;
                        case "note-citation": r.Skip(); continue;
                        case "h": if (sb.Length > 0 && sb[^1] != '\n') sb.Append('\n'); sb.Append("## "); break;
                        case "list-item": if (sb.Length > 0 && sb[^1] != '\n') sb.Append('\n'); sb.Append("- "); break;
                    }
                }
                else if (r.NodeType is XmlNodeType.Text or XmlNodeType.SignificantWhitespace || (r.NodeType == XmlNodeType.Whitespace && inPara > 0))
                {
                    if (inPara > 0) sb.Append(r.Value);
                }
                else if (r.NodeType == XmlNodeType.EndElement && r.NamespaceURI == OdfText && r.LocalName is "p" or "h")
                {
                    inPara--;
                    sb.Append('\n');
                }
                else if (r.NodeType == XmlNodeType.EndElement && r.LocalName == "table-cell")
                {
                    if (sb.Length > 0 && sb[^1] == '\n') sb.Length--;
                    sb.Append(" | ");
                }
                else if (r.NodeType == XmlNodeType.EndElement && r.LocalName == "table-row") sb.Append('\n');
                r.Read();
            }
        }
        string? title = null;
        if (z.Entry("meta.xml") is { } meta)
        {
            using var r = z.XmlPart(meta);
            while (r.Read())
                if (r.NodeType == XmlNodeType.Element && r.LocalName == "title") { title = r.ReadElementContentAsString().Trim(); break; }
        }
        return (sb.ToString().Replace("- \n", "- "), string.IsNullOrEmpty(title) ? null : title);
    }

    // ---------------------------------------------------------------- EPUB

    /// <summary>An e-book's chapters in reading (spine) order as text; plus its title.</summary>
    public static (string Text, string? Title) ReadEpub(Stream stream)
    {
        using var z = new BoundedZip(stream);
        string? opfPath = null;
        if (z.Entry("META-INF/container.xml") is { } container)
        {
            using var r = z.XmlPart(container);
            while (r.Read())
                if (r.NodeType == XmlNodeType.Element && r.LocalName == "rootfile" && r.GetAttribute("full-path") is { Length: > 0 } fp) { opfPath = fp; break; }
        }
        opfPath ??= z.Zip.Entries.FirstOrDefault(e => e.FullName.EndsWith(".opf", StringComparison.OrdinalIgnoreCase))?.FullName;
        if (opfPath is null || z.Entry(opfPath) is not { } opf) throw new InvalidDataException("Not an EPUB book");
        var baseDir = opfPath.Contains('/') ? opfPath[..(opfPath.LastIndexOf('/') + 1)] : "";
        var manifest = new Dictionary<string, (string Href, string Type)>();
        var spine = new List<string>();
        string? title = null;
        using (var r = z.XmlPart(opf))
        {
            while (r.Read())
            {
                if (r.NodeType != XmlNodeType.Element) continue;
                if (r.LocalName == "item" && r.GetAttribute("id") is { } id && r.GetAttribute("href") is { } href)
                    manifest[id] = (ResolvePart(baseDir, href), r.GetAttribute("media-type") ?? "");
                else if (r.LocalName == "itemref" && r.GetAttribute("idref") is { } idref && r.GetAttribute("linear") != "no") spine.Add(idref);
                else if (r.LocalName == "title" && title is null) title = r.ReadElementContentAsString().Trim();
            }
        }
        var sb = new StringBuilder();
        foreach (var idref in spine.Take(MaxParts))
        {
            if (sb.Length >= MaxChars) break;
            if (!manifest.TryGetValue(idref, out var item) || !(item.Type.Contains("html", StringComparison.OrdinalIgnoreCase) || item.Href.EndsWith("html", StringComparison.OrdinalIgnoreCase) || item.Href.EndsWith(".htm", StringComparison.OrdinalIgnoreCase))) continue;
            if (z.Entry(item.Href) is not { } e) continue;
            var text = ContentExtractor.PlainText(z.TextPart(e), MaxChars - sb.Length);
            if (text.Length > 0) sb.Append(text).Append("\n\n");
        }
        return (sb.ToString(), string.IsNullOrEmpty(title) ? null : title);
    }

    // ---------------------------------------------------------------- e-mail (.eml)

    /// <summary>An e-mail's From/To/Date/Subject and its text (the plain part, else the HTML part as text; attachments' names listed); plus its subject.</summary>
    public static (string Text, string? Subject) ReadEml(Stream stream)
    {
        using var ms = new MemoryStream();
        var buf = new byte[81920];
        int r;
        while ((r = stream.Read(buf, 0, buf.Length)) > 0 && ms.Length < MaxFileBytes) ms.Write(buf, 0, r);
        stream.Dispose();
        var raw = Encoding.Latin1.GetString(ms.GetBuffer(), 0, (int)ms.Length);
        var msg = MimePart.Parse(raw, 0);
        var sb = new StringBuilder();
        foreach (var h in new[] { "From", "To", "Cc", "Date", "Subject" })
            if (msg.Header(h) is { Length: > 0 } v) sb.Append(h).Append(": ").Append(v).Append('\n');
        sb.Append('\n');
        var attachments = new List<string>();
        var body = msg.BodyText(attachments);
        sb.Append(body.Trim()).Append('\n');
        if (attachments.Count > 0) sb.Append("\nAttachments: ").Append(string.Join(", ", attachments)).Append('\n');
        return (sb.ToString(), msg.Header("Subject"));
    }

    /// <summary>A small MIME reader (headers, RFC 2047 words, multipart, quoted-printable and base64) — enough to read a saved e-mail.</summary>
    sealed class MimePart
    {
        readonly List<(string Name, string Value)> _headers = new();
        string _body = "";
        readonly List<MimePart> _parts = new();

        public string? Header(string name) => _headers.FirstOrDefault(h => string.Equals(h.Name, name, StringComparison.OrdinalIgnoreCase)).Value is { } v ? DecodeWords(v) : null;
        string? RawHeader(string name) => _headers.FirstOrDefault(h => string.Equals(h.Name, name, StringComparison.OrdinalIgnoreCase)).Value;

        public static MimePart Parse(string raw, int depth)
        {
            var p = new MimePart();
            raw = raw.Replace("\r\n", "\n");
            int split = raw.IndexOf("\n\n", StringComparison.Ordinal);
            var head = split < 0 ? raw : raw[..split];
            p._body = split < 0 ? "" : raw[(split + 2)..];
            foreach (var line in head.Split('\n'))
            {
                if (line.Length > 0 && (line[0] == ' ' || line[0] == '\t') && p._headers.Count > 0)
                {
                    var (n, v) = p._headers[^1];
                    p._headers[^1] = (n, v + " " + line.Trim());
                }
                else if (line.IndexOf(':') is int c && c > 0)
                    p._headers.Add((line[..c].Trim(), line[(c + 1)..].Trim()));
            }
            var type = p.RawHeader("Content-Type") ?? "text/plain";
            if (depth < 8 && type.StartsWith("multipart/", StringComparison.OrdinalIgnoreCase) && Param(type, "boundary") is { Length: > 0 } boundary)
            {
                var marker = "--" + boundary;
                var chunks = p._body.Split(marker);
                foreach (var chunk in chunks.Skip(1).Take(200))
                {
                    if (chunk.StartsWith("--", StringComparison.Ordinal)) break;
                    p._parts.Add(Parse(chunk.TrimStart('\n'), depth + 1));
                }
            }
            return p;
        }

        static string? Param(string header, string name)
        {
            var m = System.Text.RegularExpressions.Regex.Match(header, name + @"\s*=\s*(""([^""]*)""|([^;\s]+))", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            return m.Success ? (m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value) : null;
        }

        string MediaType => (RawHeader("Content-Type") ?? "text/plain").Split(';')[0].Trim().ToLowerInvariant();
        bool IsAttachment => (RawHeader("Content-Disposition") ?? "").StartsWith("attachment", StringComparison.OrdinalIgnoreCase);
        string? FileName => (Param(RawHeader("Content-Disposition") ?? "", "filename") ?? Param(RawHeader("Content-Type") ?? "", "name")) is { } f ? DecodeWords(f) : null;

        /// <summary>The readable text: text/plain preferred over text/html in an alternative; nested parts in order.</summary>
        public string BodyText(List<string> attachments)
        {
            if (_parts.Count > 0)
            {
                if (MediaType == "multipart/alternative")
                {
                    var plain = _parts.FirstOrDefault(x => x.MediaType == "text/plain");
                    var best = plain ?? _parts.FirstOrDefault(x => x.MediaType == "text/html") ?? _parts[0];
                    return best.BodyText(attachments);
                }
                var sb = new StringBuilder();
                foreach (var part in _parts)
                {
                    var t = part.BodyText(attachments);
                    if (t.Length > 0) sb.Append(t.Trim()).Append("\n\n");
                }
                return sb.ToString();
            }
            if (IsAttachment || !MediaType.StartsWith("text/", StringComparison.Ordinal))
            {
                if (FileName is { } name) attachments.Add(name);
                return "";
            }
            var bytes = DecodeTransfer(_body, RawHeader("Content-Transfer-Encoding"));
            var text = CharsetDecode(bytes, Param(RawHeader("Content-Type") ?? "", "charset"));
            return MediaType == "text/html" ? ContentExtractor.PlainText(text) : text;
        }

        static byte[] DecodeTransfer(string body, string? encoding)
        {
            var enc = (encoding ?? "").Trim().ToLowerInvariant();
            if (enc == "base64")
            {
                var clean = new string(body.Where(c => char.IsLetterOrDigit(c) || c is '+' or '/' or '=').ToArray());
                clean = clean.TrimEnd('=');
                clean = clean.PadRight(clean.Length + (4 - clean.Length % 4) % 4, '=');
                try { return Convert.FromBase64String(clean); } catch (FormatException) { return Encoding.Latin1.GetBytes(body); }
            }
            if (enc == "quoted-printable") return QuotedPrintable(body, header: false);
            return Encoding.Latin1.GetBytes(body);
        }

        static byte[] QuotedPrintable(string s, bool header)
        {
            var bytes = new List<byte>(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '=' && i + 1 < s.Length && s[i + 1] == '\n') { i++; continue; } // soft line break
                if (c == '=' && i + 2 < s.Length && Uri.IsHexDigit(s[i + 1]) && Uri.IsHexDigit(s[i + 2]))
                {
                    bytes.Add(Convert.ToByte(s.Substring(i + 1, 2), 16));
                    i += 2;
                    continue;
                }
                bytes.Add(header && c == '_' ? (byte)' ' : (byte)c);
            }
            return bytes.ToArray();
        }

        static string CharsetDecode(byte[] bytes, string? charset)
        {
            if (string.IsNullOrWhiteSpace(charset)) return PageReader.Decode(bytes, "utf-8");
            return PageReader.Decode(bytes, charset);
        }

        /// <summary>RFC 2047: "=?utf-8?B?…?=" and "=?iso-8859-1?Q?…?=" words; the raw header bytes are read as UTF-8 otherwise.</summary>
        public static string DecodeWords(string value)
        {
            var asUtf8 = Encoding.UTF8.GetString(Encoding.Latin1.GetBytes(value));
            if (!asUtf8.Contains("=?", StringComparison.Ordinal)) return asUtf8;
            var joined = System.Text.RegularExpressions.Regex.Replace(asUtf8, @"\?=\s+=\?", "?==?");
            return System.Text.RegularExpressions.Regex.Replace(joined, @"=\?([^?]+)\?([bBqQ])\?([^?]*)\?=", m =>
            {
                try
                {
                    var data = m.Groups[2].Value is "B" or "b" ? Convert.FromBase64String(m.Groups[3].Value.PadRight(m.Groups[3].Value.Length + (4 - m.Groups[3].Value.Length % 4) % 4, '=')) : QuotedPrintable(m.Groups[3].Value, header: true);
                    return PageReader.Decode(data, m.Groups[1].Value.Split('*')[0]);
                }
                catch (FormatException) { return m.Value; }
            });
        }
    }
}
