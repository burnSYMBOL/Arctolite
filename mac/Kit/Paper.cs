using Arctolite.Services;
using SkiaSharp;

namespace Arctolite.UI;

/// <summary>
/// Simple pages of text for printing and sharing as PDF: headings, lines with a box to tick or a dot, small grey
/// details. Long lines wrap and pages break by themselves. Everything is made on this Mac.
/// </summary>
public sealed class Paper
{
    enum What { Title, Heading, Line, Small, Gap, Rule }
    readonly List<(What What, string Text, string Mark, uint Color, int Indent)> _all = new();
    public Paper Title(string t) { _all.Add((What.Title, t, "", 0xFF000000, 0)); return this; }
    public Paper Heading(string t, uint color = 0xFF000000) { _all.Add((What.Heading, t, "", color, 0)); return this; }
    /// <param name="mark">"" nothing, "box" to tick, "done" ticked, "dot".</param>
    public Paper Line(string t, string mark = "", int indent = 0, uint color = 0xFF000000) { _all.Add((What.Line, t, mark, color, indent)); return this; }
    public Paper Small(string t, int indent = 0) { _all.Add((What.Small, t, "", 0xFF666666, indent)); return this; }
    public Paper Gap() { _all.Add((What.Gap, "", "", 0, 0)); return this; }
    public Paper Rule() { _all.Add((What.Rule, "", "", 0xFFBBBBBB, 0)); return this; }
    public int Pages { get; private set; }

    static readonly SKTypeface Plain = SKTypeface.FromFamilyName("Helvetica Neue") ?? SKTypeface.Default, Bold = SKTypeface.FromFamilyName("Helvetica Neue", SKFontStyle.Bold) ?? SKTypeface.Default;
    /// <summary>A4, or US Letter where that is usual.</summary>
    static (float W, float H) Size() { try { return System.Globalization.RegionInfo.CurrentRegion.TwoLetterISORegionName is "US" or "CA" or "MX" ? (612, 792) : (595, 842); } catch (ArgumentException) { return (595, 842); } }

    public byte[] Pdf(string title)
    {
        using var ms = new MemoryStream(); var (w, h) = Size(); const float M = 54; Pages = 0;
        using (var doc = SKDocument.CreatePdf(ms, new SKDocumentPdfMetadata { EncodingQuality = 92, RasterDpi = 72, Title = title, Creator = MacApp.Info.Name }))
        {
            SKCanvas? c = null; float y = 0; void Page() { if (c is not null) { Foot(c); doc.EndPage(); } c = doc.BeginPage(w, h); Pages++; y = M; }
            void Foot(SKCanvas k) { using var f = new SKFont(Plain, 9); using var p = new SKPaint { Color = new SKColor(0xFF888888), IsAntialias = true }; k.DrawText(Pages.ToString(), w / 2, h - 28, SKTextAlign.Center, f, p); }
            Page();
            foreach (var (what, text, mark, color, indent) in _all)
            {
                if (what == What.Gap) { y += 10; continue; } if (what == What.Rule) { using var r = new SKPaint { Color = new SKColor(color), StrokeWidth = 0.7f }; if (y > h - M - 10) Page(); c!.DrawLine(M, y + 4, w - M, y + 4, r); y += 10; continue; }
                float size = what switch { What.Title => 22, What.Heading => 14, What.Line => 11.5f, _ => 9.5f }; var main = what is What.Title or What.Heading ? Bold : Plain; using var paint = new SKPaint { Color = new SKColor(color), IsAntialias = true }; using var font = new SKFont(main, size);
                float left = M + indent * 18 + (mark != "" ? 18 : 0), step = size * 1.38f; if (what == What.Heading) y += 10; bool first = true;
                foreach (var line in Wrap(text, font, w - M - left))
                {
                    if (y + step > h - M) Page(); float x = left; float b = y + size;
                    if (first && mark != "") Mark(c!, mark, M + indent * 18, y, size); first = false;
                    foreach (var (run, face) in Runs(line, main)) { using var f = new SKFont(face, size); c!.DrawText(run, x, b, SKTextAlign.Left, f, paint); x += f.MeasureText(run); }
                    y += step;
                }
                y += what is What.Title ? 8 : what is What.Heading ? 3 : what is What.Line ? 3 : 1;
            }
            Foot(c!); doc.EndPage(); doc.Close();
        }
        return ms.ToArray();
    }
    static void Mark(SKCanvas c, string mark, float x, float y, float size)
    {
        using var p = new SKPaint { Color = new SKColor(0xFF555555), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1 }; if (mark == "dot") { p.Style = SKPaintStyle.Fill; c.DrawCircle(x + 5, y + size * 0.68f, 2, p); return; }
        var r = SKRect.Create(x, y + 1.5f, 10, 10); c.DrawRoundRect(r, 2.5f, 2.5f, p); if (mark == "done") { c.DrawLine(r.Left + 2, r.MidY, r.MidX - 0.5f, r.Bottom - 2.5f, p); c.DrawLine(r.MidX - 0.5f, r.Bottom - 2.5f, r.Right - 1.5f, r.Top + 2, p); }
    }
    static IEnumerable<string> Wrap(string text, SKFont f, float width)
    {
        foreach (var part in text.Replace("\r", "").Split('\n'))
        {
            var line = ""; foreach (var word in part.Split(' ')) { var next = line.Length == 0 ? word : line + " " + word; if (f.MeasureText(next) <= width) { line = next; continue; } if (line.Length > 0) yield return line; line = word; while (f.MeasureText(line) > width && line.Length > 1) { int n = line.Length - 1; while (n > 1 && f.MeasureText(line[..n]) > width) n--; if (char.IsHighSurrogate(line[n - 1]) && n > 1) n--; yield return line[..n]; line = line[n..]; } }
            yield return line;
        }
    }
    /// <summary>Splits a line where another font has to help (emoji, Japanese…).</summary>
    static IEnumerable<(string, SKTypeface)> Runs(string s, SKTypeface main)
    {
        int from = 0; SKTypeface now = main; var i = 0;
        while (i < s.Length) { int cp = char.IsHighSurrogate(s[i]) && i + 1 < s.Length ? char.ConvertToUtf32(s[i], s[i + 1]) : s[i], n = cp > 0xFFFF ? 2 : 1; var face = main.ContainsGlyph(cp) || cp is 0x200D or 0xFE0F ? (cp is 0x200D or 0xFE0F ? now : main) : SKFontManager.Default.MatchCharacter(cp) ?? main; if (face.FamilyName != now.FamilyName) { if (i > from) yield return (s[from..i], now); from = i; now = face; } i += n; }
        if (s.Length > from) yield return (s[from..], now);
    }
}
