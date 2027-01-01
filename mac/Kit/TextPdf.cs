using SkiaSharp;

namespace Arctolite.UI;

/// <summary>Plain pages of text as a PDF (A4 or Letter, whichever the Mac's region uses), to save or to hand to <see cref="Pdf.Print(byte[], string, Window)"/>.</summary>
public static class TextPdf
{
    /// <param name="Right">Stands at the right edge of the same line (an answer, a time).</param>
    public sealed record Line(string Text, string? Right = null, bool Bold = false, double Size = 11, double Indent = 0, bool Code = false);

    /// <param name="face">The letters, when not the usual ones (a serif for reading).</param>
    public static byte[] Make(string title, IEnumerable<Line> lines, string? face = null)
    {
        bool letter = System.Globalization.RegionInfo.CurrentRegion.TwoLetterISORegionName is "US" or "CA" or "MX" or "CO" or "CL" or "PH"; float w = letter ? 612 : 595, h = letter ? 792 : 842, m = 56;
        using var stream = new MemoryStream(); using (var doc = SKDocument.CreatePdf(stream, new SKDocumentPdfMetadata { EncodingQuality = 92, RasterDpi = 72, Title = title, Creator = "Arctolite" }))
        {
            using var ink = new SKPaint { Color = SKColors.Black, IsAntialias = true }; var faces = new Dictionary<(bool, bool), SKTypeface>(); SKCanvas? page = null; float y = 0;
            SKTypeface Face(bool bold, bool code) => faces.TryGetValue((bold, code), out var f) ? f : faces[(bold, code)] = SKTypeface.FromFamilyName(code ? "Menlo" : face ?? "Helvetica Neue", bold ? SKFontStyle.Bold : SKFontStyle.Normal);
            void Room(float need) { if (page is not null && y + need <= h - m) return; if (page is not null) doc.EndPage(); page = doc.BeginPage(w, h); y = m; }
            foreach (var l in lines)
            {
                using var font = new SKFont(Face(l.Bold, l.Code), (float)l.Size) { Subpixel = true }; float step = (float)l.Size * 1.45f, left = m + (float)l.Indent, right = l.Right is null ? 0 : Math.Min((w - 2 * m) * 0.6f, Width(font, l.Right)) + 16, room = Math.Max(60, w - m - left - right); bool first = true;
                foreach (var part in Wrap(font, l.Text, room)) { Room(step); y += step; Draw(page!, font, ink, part, left, y); if (first && l.Right is { } r) Draw(page!, font, ink, r, w - m - Width(font, r), y); first = false; }
            }
            if (page is null) page = doc.BeginPage(w, h); doc.EndPage(); doc.Close(); foreach (var f in faces.Values) f.Dispose();
        }
        return stream.ToArray();
    }
    /// <summary>Runs of characters with the font that has them (Apple's others for signs, emoji and scripts this one lacks).</summary>
    static IEnumerable<(string Text, SKFont Font, bool Own)> Runs(SKFont font, string s)
    {
        int from = 0; SKTypeface? now = null; SKFont Make(SKTypeface? t) => t is null ? font : new SKFont(t, font.Size) { Subpixel = true };
        for (int i = 0; i < s.Length;) { int code = char.ConvertToUtf32(s, i) is var c ? c : 0, n = char.IsSurrogatePair(s, i) ? 2 : 1; var want = font.ContainsGlyph(code) || code is ' ' or '\t' or 0x200D or 0xFE0F ? null : SKFontManager.Default.MatchCharacter(code); if (want?.FamilyName != now?.FamilyName && i > from) { yield return (s[from..i], Make(now), now is not null); from = i; } now = want; i += n; }
        if (from < s.Length) yield return (s[from..], Make(now), now is not null);
    }
    static string Clean(string s) { var b = new System.Text.StringBuilder(s.Length); for (int i = 0; i < s.Length; i++) if (char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) { b.Append(s[i]).Append(s[++i]); } else if (s[i] == '\t') b.Append("    "); else if (!char.IsSurrogate(s[i]) && !char.IsControl(s[i])) b.Append(s[i]); return b.ToString(); }
    static float Width(SKFont font, string s) { float w = 0; foreach (var (t, f, own) in Runs(font, Clean(s))) { w += f.MeasureText(t); if (own) f.Dispose(); } return w; }
    static void Draw(SKCanvas c, SKFont font, SKPaint ink, string s, float x, float y) { foreach (var (t, f, own) in Runs(font, Clean(s))) { c.DrawText(t, x, y, f, ink); x += f.MeasureText(t); if (own) f.Dispose(); } }
    static IEnumerable<string> Wrap(SKFont font, string s, float room)
    {
        if (s.Length == 0 || Width(font, s) <= room) { yield return s; yield break; } var line = "";
        foreach (var word in s.Split(' '))
        {
            var next = line.Length == 0 ? word : line + " " + word; if (Width(font, next) <= room) { line = next; continue; } if (line.Length > 0) yield return line; line = word;
            while (Width(font, line) > room && line.Length > 1) { int n = line.Length; while (n > 1 && Width(font, line[..n]) > room) n = Math.Max(1, n * 7 / 8); if (n < line.Length && char.IsLowSurrogate(line[n])) n--; if (n < 1) break; yield return line[..n]; line = line[n..]; }
        }
        yield return line;
    }
}
