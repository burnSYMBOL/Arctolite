using System.Globalization;
using Arctolite.Core.Apps.Photos;
using SkiaSharp;

namespace Arctolite.UI.Photos;

/// <summary>Draws what was drawn and written on a photo (<see cref="PhotoDrawing"/>) onto the finished picture, at any size.</summary>
public static class Markup
{
    static readonly Lazy<SKTypeface> Face = new(() => SKTypeface.FromFamilyName(".AppleSystemUIFont", SKFontStyle.Bold) ?? SKTypeface.Default);

    /// <param name="w">The original's size in the pixels the picture was made from (before turning and cropping).</param>
    public static unsafe Pixels Draw(Pixels p, EditRecipe r, int w, int h)
    {
        if (r.Drawing is null) return p; var all = PhotoDrawing.List(r.Drawing); if (all.Count == 0) return p; var (ow, oh) = r.OutputSize(w, h); var m = PhotoDrawing.ToPicture(r, w, h); double kx = (double)p.W / ow, ky = (double)p.H / oh;
        SKColorSpace? space = null; try { if (p.Profile is { Length: > 0 } icc) space = SKColorSpace.CreateIcc(icc); } catch (ArgumentException) { }   // (red stays red in a picture with more colours than the web's)
        var px = (byte[])p.Data.Clone(); fixed (byte* at = px)
        {
            using var s = SKSurface.Create(new SKImageInfo(p.W, p.H, SKColorType.Bgra8888, p.Opaque ? SKAlphaType.Opaque : SKAlphaType.Premul, space), (nint)at, p.W * 4); if (s is null) return p; var c = s.Canvas;
            SKPoint To((double X, double Y) a) => new((float)((m.A * a.X + m.C * a.Y + m.E) * kx), (float)((m.B * a.X + m.D * a.Y + m.F) * ky)); foreach (var i in all) One(c, i, i.Points.Select(To).ToArray(), (float)(i.Size * Math.Max(w, h) * (kx + ky) / 2)); c.Flush();
        }
        space?.Dispose(); return new Pixels { Data = px, W = p.W, H = p.H, Opaque = p.Opaque, Profile = p.Profile };
    }

    static void One(SKCanvas c, Ink i, SKPoint[] p, float thick)
    {
        var colour = new SKColor((uint)i.Colour | (i.Kind == InkKind.Marker ? 0x66000000u : 0xFF000000u)); using var paint = new SKPaint { Color = colour, IsAntialias = true, IsStroke = i.Kind != InkKind.Text, StrokeWidth = Math.Max(0.5f, thick), StrokeCap = i.Kind == InkKind.Marker ? SKStrokeCap.Butt : SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round };
        switch (i.Kind)
        {
            case InkKind.Pen or InkKind.Marker:
            {
                if (p.Length == 1) { paint.IsStroke = false; c.DrawCircle(p[0], thick / 2, paint); return; } using var b = new SKPath(); b.MoveTo(p[0]); for (int k = 1; k < p.Length - 1; k++) b.QuadTo(p[k], new SKPoint((p[k].X + p[k + 1].X) / 2, (p[k].Y + p[k + 1].Y) / 2)); b.LineTo(p[^1]); c.DrawPath(b, paint); return;
            }
            case InkKind.Line: c.DrawLine(p[0], p[1], paint); return;
            case InkKind.Arrow:
            {
                var (a, b) = (p[0], p[1]); float dx = b.X - a.X, dy = b.Y - a.Y, l = MathF.Sqrt(dx * dx + dy * dy); if (l < 0.5f) return; dx /= l; dy /= l; float head = Math.Min(l * 0.7f, thick * 4.2f), side = head * 0.5f; var neck = new SKPoint(b.X - dx * head, b.Y - dy * head);
                c.DrawLine(a, new SKPoint(b.X - dx * head * 0.8f, b.Y - dy * head * 0.8f), paint); using var t = new SKPath(); t.MoveTo(b); t.LineTo(neck.X - dy * side, neck.Y + dx * side); t.LineTo(neck.X + dy * side, neck.Y - dx * side); t.Close(); paint.Style = SKPaintStyle.StrokeAndFill; paint.StrokeWidth = thick * 0.25f; c.DrawPath(t, paint); return;
            }
            case InkKind.Box: { using var b = new SKPath(); b.AddPoly(p, true); c.DrawPath(b, paint); return; }
            case InkKind.Oval: { using var b = new SKPath(); b.AddOval(new SKRect(0, 0, 1, 1)); var m = new SKMatrix(p[1].X - p[0].X, p[3].X - p[0].X, p[0].X, p[1].Y - p[0].Y, p[3].Y - p[0].Y, p[0].Y, 0, 0, 1); b.Transform(m); c.DrawPath(b, paint); return; }
            case InkKind.Text:
            {
                const float Em = 100; c.Save(); c.Concat(new SKMatrix((p[1].X - p[0].X) / Em, (p[2].X - p[0].X) / Em, p[0].X, (p[1].Y - p[0].Y) / Em, (p[2].Y - p[0].Y) / Em, p[0].Y, 0, 0, 1)); float y = Em;
                foreach (var line in i.Text.Split('\n')) { float x = 0; foreach (var (run, face) in Runs(line)) { using var f = new SKFont(face, Em) { Subpixel = true, Hinting = SKFontHinting.None }; c.DrawText(run, x, y, SKTextAlign.Left, f, paint); x += f.MeasureText(run); } y += Em * 1.25f; } c.Restore(); return;
            }
        }
    }
    /// <summary>The line in parts that one font can write each (emoji, other scripts).</summary>
    static IEnumerable<(string, SKTypeface)> Runs(string s)
    {
        var e = StringInfo.GetTextElementEnumerator(s); string run = ""; SKTypeface? face = null;
        while (e.MoveNext()) { var t = e.GetTextElement(); int cp = char.ConvertToUtf32(t, 0) is var x ? x : 0; var f = Face.Value.ContainsGlyph(cp) && !t.Contains('\uFE0F') ? Face.Value : SKFontManager.Default.MatchCharacter(null, SKFontStyle.Bold, null, cp) ?? Face.Value; if (face is not null && f.Handle != face.Handle) { yield return (run, face); run = ""; } run += t; face = f; }
        if (face is not null) yield return (run, face);
    }
}
