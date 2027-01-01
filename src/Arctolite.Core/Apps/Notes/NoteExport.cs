using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using W = DocumentFormat.OpenXml.Wordprocessing;
using A = DocumentFormat.OpenXml.Drawing;
using DW = DocumentFormat.OpenXml.Drawing.Wordprocessing;
using PIC = DocumentFormat.OpenXml.Drawing.Pictures;

namespace Arctolite.Core.Apps.Notes;

/// <summary>A piece of formatted text inside a block.</summary>
public sealed record NoteRun(string Text, bool Bold = false, bool Italic = false, bool Code = false, bool Strike = false, string? Link = null);

public enum NoteBlockKind { Heading, Paragraph, Bullet, Numbered, Task, Quote, Code, Rule }

/// <summary>One block of a note (a heading, a paragraph, a list item, a quote, a code block or a rule).</summary>
public sealed record NoteBlock(NoteBlockKind Kind, IReadOnlyList<NoteRun> Runs, int Level = 0, int Number = 0, bool Checked = false, IReadOnlyList<string>? Lines = null);

/// <summary>A picture for the Word document: PNG or JPEG, with its size in pixels.</summary>
public sealed record NotePicture(byte[] Data, bool Jpeg, int Width, int Height);

/// <summary>
/// Exports a note: Markdown (the everyday parts — headings, paragraphs, bold/italic/strike/code, links, bullet, numbered
/// and task lists, quotes, code blocks, rules) is read into blocks, then written as HTML (for the PDF, printed by
/// WebView2) or as a Word document (Open XML SDK). A note that isn't Markdown is exported as plain lines (code as a code block).
/// </summary>
public static class NoteExport
{
    // ───────── reading ─────────

    public static IReadOnlyList<NoteBlock> ParseMarkdown(string md)
    {
        var blocks = new List<NoteBlock>();
        var lines = md.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var para = new List<string>();
        var quote = new List<string>();
        List<string>? code = null;
        void FlushPara() { if (para.Count > 0) { blocks.Add(new NoteBlock(NoteBlockKind.Paragraph, Inline(string.Join(" ", para)))); para.Clear(); } }
        void FlushQuote() { if (quote.Count > 0) { blocks.Add(new NoteBlock(NoteBlockKind.Quote, Inline(string.Join(" ", quote)))); quote.Clear(); } }
        foreach (var raw in lines)
        {
            if (raw.TrimStart().StartsWith("```", StringComparison.Ordinal) || raw.TrimStart().StartsWith("~~~", StringComparison.Ordinal))
            {
                if (code is null) { FlushPara(); FlushQuote(); code = new List<string>(); }
                else { blocks.Add(new NoteBlock(NoteBlockKind.Code, Array.Empty<NoteRun>(), Lines: code)); code = null; }
                continue;
            }
            if (code is not null) { code.Add(raw); continue; }
            var line = raw.TrimEnd();
            if (line.Trim().Length == 0) { FlushPara(); FlushQuote(); continue; }
            var h = Regex.Match(line, @"^\s{0,3}(#{1,6})\s+(.*?)\s*#*\s*$");
            if (h.Success) { FlushPara(); FlushQuote(); blocks.Add(new NoteBlock(NoteBlockKind.Heading, Inline(h.Groups[2].Value), h.Groups[1].Length)); continue; }
            if (Regex.IsMatch(line, @"^\s{0,3}([-*_])(\s*\1){2,}\s*$")) { FlushPara(); FlushQuote(); blocks.Add(new NoteBlock(NoteBlockKind.Rule, Array.Empty<NoteRun>())); continue; }
            if (line.TrimStart().StartsWith('>')) { FlushPara(); quote.Add(line.TrimStart().TrimStart('>').Trim()); continue; }
            var indent = line.Length - line.TrimStart().Length;
            int level = Math.Min(5, indent / 2);
            var task = Regex.Match(line, @"^\s*[-*+]\s+\[([ xX])\]\s*(.*)$");
            if (task.Success) { FlushPara(); FlushQuote(); blocks.Add(new NoteBlock(NoteBlockKind.Task, Inline(task.Groups[2].Value), level, Checked: task.Groups[1].Value != " ")); continue; }
            var ul = Regex.Match(line, @"^\s*[-*+]\s+(.*)$");
            if (ul.Success) { FlushPara(); FlushQuote(); blocks.Add(new NoteBlock(NoteBlockKind.Bullet, Inline(ul.Groups[1].Value), level)); continue; }
            var ol = Regex.Match(line, @"^\s*(\d{1,9})[.)]\s+(.*)$");
            if (ol.Success) { FlushPara(); FlushQuote(); blocks.Add(new NoteBlock(NoteBlockKind.Numbered, Inline(ol.Groups[2].Value), level, int.Parse(ol.Groups[1].Value))); continue; }
            FlushQuote();
            para.Add(line.Trim());
        }
        FlushPara(); FlushQuote();
        if (code is not null) blocks.Add(new NoteBlock(NoteBlockKind.Code, Array.Empty<NoteRun>(), Lines: code));
        return blocks;
    }

    /// <summary>A note that isn't Markdown: each line a paragraph (plain text), or the whole text as one code block.</summary>
    public static IReadOnlyList<NoteBlock> ParsePlain(string text, bool asCode)
    {
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        if (asCode) return new[] { new NoteBlock(NoteBlockKind.Code, Array.Empty<NoteRun>(), Lines: lines) };
        return lines.Select(l => new NoteBlock(NoteBlockKind.Paragraph, new[] { new NoteRun(l) })).ToList();
    }

    static readonly Regex InlineToken = new(
        @"(?<code>`(?<ct>[^`]+)`)|(?<link>\[(?<lt>[^\]]+)\]\((?<lu>[^)\s]+)(?:\s+""[^""]*"")?\))|(?<bold>(?<bm>\*\*|__)(?<bt>.+?)\k<bm>)|(?<strike>~~(?<st>.+?)~~)|(?<italic>(?<![\w*])\*(?!\s)(?<i1>.+?)(?<!\s)\*(?![\w*])|(?<![\w_])_(?!\s)(?<i2>.+?)(?<!\s)_(?![\w_]))",
        RegexOptions.Compiled);

    /// <summary>Bold, italic, strike, inline code and links (bold and italic can hold each other).</summary>
    public static IReadOnlyList<NoteRun> Inline(string s, bool bold = false, bool italic = false, bool strike = false)
    {
        var runs = new List<NoteRun>();
        int at = 0;
        foreach (Match m in InlineToken.Matches(s))
        {
            if (m.Index > at) runs.Add(new NoteRun(s[at..m.Index], bold, italic, Strike: strike));
            if (m.Groups["code"].Success) runs.Add(new NoteRun(m.Groups["ct"].Value, bold, italic, Code: true, Strike: strike));
            else if (m.Groups["link"].Success) runs.AddRange(Inline(m.Groups["lt"].Value, bold, italic, strike).Select(r => r with { Link = m.Groups["lu"].Value }));
            else if (m.Groups["bold"].Success) runs.AddRange(Inline(m.Groups["bt"].Value, true, italic, strike));
            else if (m.Groups["strike"].Success) runs.AddRange(Inline(m.Groups["st"].Value, bold, italic, true));
            else
            {
                var inner = m.Groups["i1"].Success ? m.Groups["i1"].Value : m.Groups["i2"].Value;
                runs.AddRange(Inline(inner, bold, true, strike));
            }
            at = m.Index + m.Length;
        }
        if (at < s.Length) runs.Add(new NoteRun(s[at..], bold, italic, Strike: strike));
        return runs;
    }

    // ───────── HTML (for the PDF) ─────────

    public static string ToHtml(IReadOnlyList<NoteBlock> blocks, string title)
    {
        var sb = new StringBuilder();
        sb.Append("<!doctype html><html><head><meta charset=\"utf-8\"><title>").Append(WebUtility.HtmlEncode(title)).Append("</title><style>")
          .Append("@page{margin:18mm 16mm}body{font-family:'Segoe UI',system-ui,sans-serif;font-size:11pt;line-height:1.5;color:#1d1d1f;margin:0}")
          .Append("h1{font-size:22pt;margin:0 0 8pt}h2{font-size:16pt;margin:14pt 0 6pt}h3{font-size:13pt;margin:12pt 0 4pt}h4,h5,h6{font-size:11pt;margin:10pt 0 4pt}")
          .Append("p{margin:0 0 7pt}ul,ol{margin:0 0 7pt;padding-left:20pt}li{margin:2pt 0}li.task{list-style:none;margin-left:-16pt}")
          .Append("blockquote{margin:0 0 8pt;padding:2pt 10pt;border-left:3pt solid #c7c7cc;color:#555}")
          .Append("pre{font-family:'Cascadia Mono',Consolas,monospace;font-size:9.5pt;background:#f4f4f6;padding:8pt;border-radius:4pt;white-space:pre-wrap;word-wrap:break-word}")
          .Append("code{font-family:'Cascadia Mono',Consolas,monospace;font-size:9.5pt;background:#f0f0f2;padding:0 2pt;border-radius:2pt}")
          .Append("hr{border:none;border-top:1pt solid #d1d1d6;margin:10pt 0}a{color:#0a64d6}")
          .Append("</style></head><body>\n");
        string? openList = null;
        void Close() { if (openList is not null) { sb.Append("</").Append(openList).Append(">\n"); openList = null; } }
        void Open(string kind) { if (openList != kind) { Close(); sb.Append('<').Append(kind).Append(">\n"); openList = kind; } }
        foreach (var b in blocks)
        {
            switch (b.Kind)
            {
                case NoteBlockKind.Bullet: Open("ul"); sb.Append("<li").Append(b.Level > 0 ? $" style=\"margin-left:{b.Level * 16}pt\"" : "").Append('>').Append(Html(b.Runs)).Append("</li>\n"); continue;
                case NoteBlockKind.Task: Open("ul"); sb.Append("<li class=\"task\"").Append(b.Level > 0 ? $" style=\"margin-left:{b.Level * 16 - 16}pt\"" : "").Append('>').Append(b.Checked ? "☑ " : "☐ ").Append(Html(b.Runs)).Append("</li>\n"); continue;
                case NoteBlockKind.Numbered: Open("ol"); sb.Append("<li value=\"").Append(b.Number).Append('"').Append(b.Level > 0 ? $" style=\"margin-left:{b.Level * 16}pt\"" : "").Append('>').Append(Html(b.Runs)).Append("</li>\n"); continue;
            }
            Close();
            switch (b.Kind)
            {
                case NoteBlockKind.Heading: sb.Append($"<h{b.Level}>").Append(Html(b.Runs)).Append($"</h{b.Level}>\n"); break;
                case NoteBlockKind.Quote: sb.Append("<blockquote>").Append(Html(b.Runs)).Append("</blockquote>\n"); break;
                case NoteBlockKind.Code: sb.Append("<pre>").Append(WebUtility.HtmlEncode(string.Join("\n", b.Lines ?? Array.Empty<string>()))).Append("</pre>\n"); break;
                case NoteBlockKind.Rule: sb.Append("<hr/>\n"); break;
                default: sb.Append("<p>").Append(b.Runs.Count == 0 || b.Runs.All(r => r.Text.Length == 0) ? "&nbsp;" : Html(b.Runs)).Append("</p>\n"); break;
            }
        }
        Close();
        sb.Append("</body></html>");
        return sb.ToString();
    }

    static string Html(IReadOnlyList<NoteRun> runs)
    {
        var sb = new StringBuilder();
        foreach (var r in runs)
        {
            var t = WebUtility.HtmlEncode(r.Text);
            if (r.Code) t = "<code>" + t + "</code>";
            if (r.Italic) t = "<em>" + t + "</em>";
            if (r.Bold) t = "<strong>" + t + "</strong>";
            if (r.Strike) t = "<s>" + t + "</s>";
            if (r.Link is { } url && (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)))
                t = "<a href=\"" + WebUtility.HtmlEncode(url) + "\">" + t + "</a>";
            sb.Append(t);
        }
        return sb.ToString();
    }

    // ───────── Word ─────────

    /// <summary>Writes a Word document (.docx) with real heading styles (Word's navigation pane shows them).</summary>
    /// <param name="picture">Gives the picture a link goes to ("![name](file.png)"); without it pictures stay links.</param>
    public static void ToDocx(IReadOnlyList<NoteBlock> blocks, Stream output, string title, Func<string, NotePicture?>? picture = null)
    {
        using var doc = WordprocessingDocument.Create(output, WordprocessingDocumentType.Document);
        var main = doc.AddMainDocumentPart();
        var styles = main.AddNewPart<StyleDefinitionsPart>();
        styles.Styles = Styles();
        doc.PackageProperties.Title = title;
        doc.PackageProperties.Creator = "Arctolite Notes";
        var body = new W.Body();
        uint pictures = 0;
        foreach (var b in blocks)
        {
            switch (b.Kind)
            {
                case NoteBlockKind.Heading: body.Append(Para(b.Runs, "Heading" + Math.Clamp(b.Level, 1, 6))); break;
                case NoteBlockKind.Quote: body.Append(Para(b.Runs, "Quote")); break;
                case NoteBlockKind.Rule:
                    body.Append(new W.Paragraph(new W.ParagraphProperties(new W.ParagraphBorders(new W.BottomBorder { Val = W.BorderValues.Single, Size = 6, Space = 1, Color = "C7C7CC" }))));
                    break;
                case NoteBlockKind.Code:
                    foreach (var line in b.Lines ?? Array.Empty<string>()) body.Append(Para(new[] { new NoteRun(line) }, "CodeBlock"));
                    break;
                case NoteBlockKind.Bullet: body.Append(Para(Prefix("•\t", b.Runs), "ListItem", b.Level)); break;
                case NoteBlockKind.Numbered: body.Append(Para(Prefix(b.Number + ".\t", b.Runs), "ListItem", b.Level)); break;
                case NoteBlockKind.Task: body.Append(Para(Prefix((b.Checked ? "☑" : "☐") + "\t", b.Runs), "ListItem", b.Level)); break;
                default:
                    if (picture is null) { body.Append(Para(b.Runs, null)); break; }
                    // Pictures get a paragraph of their own between the words around them.
                    var some = new List<NoteRun>();
                    void Flush() { if (some.Any(r => r.Text.Trim().Length > 0)) body.Append(Para(some, null)); some = new List<NoteRun>(); }
                    for (int i = 0; i < b.Runs.Count; i++)
                    {
                        var r = b.Runs[i];
                        if (r.Link is null && r.Text.EndsWith('!') && i + 1 < b.Runs.Count && b.Runs[i + 1].Link is { } link && picture(link) is { } pic)
                        {
                            some.Add(r with { Text = r.Text[..^1] }); Flush();
                            body.Append(Picture(main, pic, ++pictures, b.Runs[i + 1].Text)); i++;
                        }
                        else some.Add(r);
                    }
                    Flush();
                    break;
            }
        }
        body.Append(new W.SectionProperties(new W.PageMargin { Top = 1134, Bottom = 1134, Left = 1134, Right = 1134 }));
        main.Document = new W.Document(body);
        main.Document.Save();
    }

    static W.Paragraph Picture(MainDocumentPart main, NotePicture p, uint id, string name)
    {
        var part = main.AddImagePart(p.Jpeg ? ImagePartType.Jpeg : ImagePartType.Png);
        using (var m = new MemoryStream(p.Data)) part.FeedData(m);
        // At most 16 cm wide and 20 cm tall; 9,525 units to a pixel.
        double k = Math.Min(1, Math.Min(5_760_000.0 / (p.Width * 9525.0), 7_200_000.0 / (p.Height * 9525.0)));
        long w = (long)(p.Width * 9525 * k), h = (long)(p.Height * 9525 * k);
        name = Clean(name.Length > 0 ? name : "Picture");
        return new W.Paragraph(new W.Run(new W.Drawing(new DW.Inline(
            new DW.Extent { Cx = w, Cy = h }, new DW.EffectExtent { LeftEdge = 0, TopEdge = 0, RightEdge = 0, BottomEdge = 0 }, new DW.DocProperties { Id = id, Name = "Picture " + id, Description = name },
            new DW.NonVisualGraphicFrameDrawingProperties(new A.GraphicFrameLocks { NoChangeAspect = true }),
            new A.Graphic(new A.GraphicData(new PIC.Picture(
                new PIC.NonVisualPictureProperties(new PIC.NonVisualDrawingProperties { Id = id, Name = name }, new PIC.NonVisualPictureDrawingProperties()),
                new PIC.BlipFill(new A.Blip { Embed = main.GetIdOfPart(part) }, new A.Stretch(new A.FillRectangle())),
                new PIC.ShapeProperties(new A.Transform2D(new A.Offset { X = 0, Y = 0 }, new A.Extents { Cx = w, Cy = h }), new A.PresetGeometry(new A.AdjustValueList()) { Preset = A.ShapeTypeValues.Rectangle }))) { Uri = "http://schemas.openxmlformats.org/drawingml/2006/picture" }))
        { DistanceFromTop = 0, DistanceFromBottom = 0, DistanceFromLeft = 0, DistanceFromRight = 0 })));
    }

    static IReadOnlyList<NoteRun> Prefix(string p, IReadOnlyList<NoteRun> runs) => new[] { new NoteRun(p) }.Concat(runs).ToList();

    static W.Paragraph Para(IReadOnlyList<NoteRun> runs, string? style, int level = 0)
    {
        var p = new W.Paragraph();
        var props = new W.ParagraphProperties();
        if (style is not null) props.Append(new W.ParagraphStyleId { Val = style });
        if (level > 0) props.Append(new W.Indentation { Left = (360 + level * 360).ToString(), Hanging = "360" });
        if (props.HasChildren) p.Append(props);
        foreach (var r in runs)
        {
            if (r.Text.Length == 0) continue;
            var rp = new W.RunProperties();
            if (r.Bold) rp.Append(new W.Bold());
            if (r.Italic) rp.Append(new W.Italic());
            if (r.Strike) rp.Append(new W.Strike());
            if (r.Code) rp.Append(new W.RunFonts { Ascii = "Consolas", HighAnsi = "Consolas", ComplexScript = "Consolas" });
            if (r.Link is not null) { rp.Append(new W.Color { Val = "0A64D6" }); rp.Append(new W.Underline { Val = W.UnderlineValues.Single }); }
            var run = new W.Run();
            if (rp.HasChildren) run.Append(rp);
            // Tabs and text (Word wants tabs as their own element).
            var parts = r.Text.Split('\t');
            for (int i = 0; i < parts.Length; i++)
            {
                if (i > 0) run.Append(new W.TabChar());
                if (parts[i].Length > 0) run.Append(new W.Text(Clean(parts[i])) { Space = SpaceProcessingModeValues.Preserve });
            }
            p.Append(run);
        }
        return p;
    }

    /// <summary>Characters XML can't hold are dropped.</summary>
    static string Clean(string s)
    {
        if (s.All(XmlOk)) return s;
        return new string(s.Where(XmlOk).ToArray());
        static bool XmlOk(char c) => c is '\t' or '\n' or '\r' || (c >= 0x20 && c != 0xFFFE && c != 0xFFFF);
    }

    static W.Styles Styles()
    {
        var styles = new W.Styles(
            new W.DocDefaults(
                new W.RunPropertiesDefault(new W.RunPropertiesBaseStyle(new W.RunFonts { Ascii = "Calibri", HighAnsi = "Calibri", ComplexScript = "Calibri", EastAsia = "Calibri" }, new W.FontSize { Val = "22" })),
                new W.ParagraphPropertiesDefault(new W.SpacingBetweenLines { After = "120", Line = "276", LineRule = W.LineSpacingRuleValues.Auto })));
        styles.Append(new W.Style(new W.StyleName { Val = "Normal" }, new W.PrimaryStyle()) { Type = W.StyleValues.Paragraph, StyleId = "Normal", Default = true });
        int[] sizes = { 40, 32, 28, 24, 22, 22 };
        for (int i = 1; i <= 6; i++)
            styles.Append(new W.Style(
                new W.StyleName { Val = "heading " + i }, new W.BasedOn { Val = "Normal" }, new W.NextParagraphStyle { Val = "Normal" }, new W.PrimaryStyle(),
                new W.StyleParagraphProperties(new W.KeepNext(), new W.SpacingBetweenLines { Before = i == 1 ? "120" : "240", After = "80" }, new W.OutlineLevel { Val = i - 1 }),
                new W.StyleRunProperties(new W.Bold(), new W.FontSize { Val = sizes[i - 1].ToString() }))
            { Type = W.StyleValues.Paragraph, StyleId = "Heading" + i });
        styles.Append(new W.Style(new W.StyleName { Val = "Quote" }, new W.BasedOn { Val = "Normal" },
            new W.StyleParagraphProperties(new W.Indentation { Left = "567" }, new W.ParagraphBorders(new W.LeftBorder { Val = W.BorderValues.Single, Size = 18, Space = 8, Color = "C7C7CC" })),
            new W.StyleRunProperties(new W.Italic(), new W.Color { Val = "555555" }))
        { Type = W.StyleValues.Paragraph, StyleId = "Quote" });
        styles.Append(new W.Style(new W.StyleName { Val = "Code Block" }, new W.BasedOn { Val = "Normal" },
            new W.StyleParagraphProperties(new W.SpacingBetweenLines { After = "0", Line = "240", LineRule = W.LineSpacingRuleValues.Auto }, new W.Shading { Val = W.ShadingPatternValues.Clear, Fill = "F4F4F6" }),
            new W.StyleRunProperties(new W.RunFonts { Ascii = "Consolas", HighAnsi = "Consolas", ComplexScript = "Consolas" }, new W.FontSize { Val = "19" }))
        { Type = W.StyleValues.Paragraph, StyleId = "CodeBlock" });
        styles.Append(new W.Style(new W.StyleName { Val = "List Item" }, new W.BasedOn { Val = "Normal" },
            new W.StyleParagraphProperties(new W.Indentation { Left = "360", Hanging = "360" }, new W.SpacingBetweenLines { After = "40" }))
        { Type = W.StyleValues.Paragraph, StyleId = "ListItem" });
        return styles;
    }

    // ───────── Markdown ─────────

    /// <summary>The note as a Markdown file: Markdown as it is; anything else in a fenced code block (or plain, for plain text).</summary>
    public static string ToMarkdown(string text, string title, bool isMarkdown, string? language)
    {
        if (isMarkdown) return text;
        if (language is null or "Plain Text") return text;
        var fence = text.Contains("```") ? "~~~~" : "```";
        return "# " + title + "\n\n" + fence + (language ?? "").ToLowerInvariant().Replace(" ", "") + "\n" + text.Replace("\r\n", "\n") + "\n" + fence + "\n";
    }
}
