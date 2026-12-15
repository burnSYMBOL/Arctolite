using Arctolite.Core.Apps.Weather;
using SkiaSharp;

namespace Arctolite.UI.Apps.Weather;

/// <summary>
/// Draws a <see cref="SkyFrame"/> with Skia (CPU raster): the gradient, every shape, the lightning flash and the
/// scrim behind the header. Clouds (<see cref="ShapeKind.GroupStart"/> groups) are drawn once into sprites and then
/// just moved, which keeps a full-window sky cheap enough for 60 frames a second at a reduced resolution. Radial
/// gradients are cached by colour. No WPF here: tools/SkyPreview links this file, so its PNGs are exactly what the
/// app draws. Not thread-safe: one renderer per sky, used by one thread at a time.
/// </summary>
public sealed class SkySkiaRenderer : IDisposable
{
    /// <summary>The photographic Moon: premultiplied BGRA, <c>Size</c>×<c>Size</c>, or null while it's being made.</summary>
    public delegate (byte[] Bgra, int Size)? MoonSource(int pixels, double illumination, double limbAngle);

    public MoonSource? Moon { get; set; }

    readonly Dictionary<long, (SKImage Image, int Seen)> _sprites = new();
    readonly Dictionary<ulong, SKShader> _radials = new();
    readonly SKPaint _fill = new() { IsAntialias = true, Style = SKPaintStyle.Fill };
    readonly SKPaint _stroke = new() { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round };
    readonly SKPaint _plain = new();
    static readonly SKSamplingOptions Linear = new(SKFilterMode.Linear, SKMipmapMode.None), Nearest = new(SKFilterMode.Nearest, SKMipmapMode.None);
    float _spriteScale = -1;
    int _frame;
    SKImage? _moon;
    (int, int, int) _moonKey;
    SKShader? _sky;
    (uint, uint, uint, int) _skyKey;

    /// <summary>Sprites made in the last frame (0 once the clouds are cached).</summary>
    public int SpritesMade { get; private set; }

    /// <summary>
    /// Draws <paramref name="f"/> onto <paramref name="cv"/>: the scene is <paramref name="width"/>×<paramref name="height"/>
    /// view units, drawn at <paramref name="scale"/> pixels per unit.
    /// </summary>
    public void Render(SKCanvas cv, SkyFrame f, float width, float height, float scale)
    {
        _frame++;
        SpritesMade = 0;
        if (Math.Abs(scale - _spriteScale) > 0.001f) { ClearSprites(); _spriteScale = scale; }
        cv.Save();
        cv.Scale(scale);

        // The gradient: drawn here, or as part of the backdrop sprite when the frame starts with one.
        bool backdrop = f.Shapes.Count > 0 && f.Shapes[0] is { Kind: ShapeKind.GroupStart, Y2: 1 };
        if (!backdrop) DrawGradient(cv, f, width, height);

        var shapes = f.Shapes;
        for (int i = 0; i < shapes.Count; i++)
        {
            var s = shapes[i];
            if (s.Kind == ShapeKind.GroupStart)
            {
                int end = i + 1;
                while (end < shapes.Count && shapes[end].Kind != ShapeKind.GroupEnd) end++;
                DrawGroup(cv, f, i, end, scale);
                i = end;
                continue;
            }
            if (s.Kind != ShapeKind.GroupEnd) DrawShape(cv, f, s, scale);
        }

        if (f.Flash > 0.004)
        {
            _fill.Color = new SKColor(0xF0, 0xF0, 0xFF, (byte)Math.Clamp(f.Flash * 255, 0, 255));
            cv.DrawRect(0, 0, width, height, _fill);
        }
        // The scrim keeps the white header text (and the title bar) readable on a bright sky: a light band across the
        // top, and most of it in a soft pool behind the centred header, so the Sun off to the side keeps its glow.
        if (f.Scrim > 0.004 && f.ScrimHeight > 1)
        {
            float sh = (float)f.ScrimHeight;
            using (var band = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(0, sh * 0.6f),
                new[] { new SKColor(0, 0, 0, (byte)Math.Clamp(f.Scrim * 0.6 * 255, 0, 255)), new SKColor(0, 0, 0, 0) }, SKShaderTileMode.Clamp))
            {
                _fill.Color = SKColors.White;
                _fill.Shader = band;
                cv.DrawRect(0, 0, width, sh * 0.6f, _fill);
            }
            // A smooth (smoothstep-like) falloff, so the pool has no visible edge.
            var stops = new[] { 0f, 0.2f, 0.4f, 0.6f, 0.8f, 1f };
            var cols = stops.Select(t => new SKColor(0, 0, 0, (byte)Math.Clamp(f.Scrim * 0.8 * 255 * (1 - t * t * (3 - 2 * t)), 0, 255))).ToArray();
            using (var pool = SKShader.CreateRadialGradient(new SKPoint(0, 0), 1, cols, stops, SKShaderTileMode.Clamp))
            {
                _fill.Color = SKColors.White;
                _fill.Shader = pool;
                _fill.IsDither = true;
                cv.Save();
                cv.Translate(width / 2, sh * 0.42f);
                cv.Scale(Math.Min(width * 0.42f, 560), sh * 0.62f);
                cv.DrawCircle(0, 0, 1, _fill);
                cv.Restore();
            }
            _fill.Shader = null;
            _fill.IsDither = false;
        }
        cv.Restore();

        // Forget clouds that left the sky.
        if (_frame % 30 == 0 && _sprites.Count > 0)
            foreach (var id in _sprites.Where(p => p.Value.Seen < _frame - 30).Select(p => p.Key).ToList())
            {
                _sprites[id].Image.Dispose();
                _sprites.Remove(id);
            }
        if (_radials.Count > 3000) { foreach (var r in _radials.Values) r.Dispose(); _radials.Clear(); }
    }

    void DrawGradient(SKCanvas cv, SkyFrame f, float width, float height)
    {
        var key = (f.Top, f.Mid, f.Bottom, (int)height);
        if (_sky is null || _skyKey != key)
        {
            _sky?.Dispose();
            _sky = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(0, height), new[] { C(f.Top), C(f.Mid), C(f.Bottom) }, new[] { 0f, 0.55f, 1f }, SKShaderTileMode.Clamp);
            _skyKey = key;
        }
        _fill.Color = SKColors.White;
        _fill.Shader = _sky;
        cv.DrawRect(0, 0, width, height, _fill);
        _fill.Shader = null;
    }

    void DrawGroup(SKCanvas cv, SkyFrame f, int start, int end, float scale)
    {
        var g = f.Shapes[start];
        bool backdrop = g.Y2 == 1;
        var dest = new SKRect((float)(g.X - g.R1), (float)(g.Y - g.R2), (float)(g.X + g.R1), (float)(g.Y + g.R2));
        long id = (long)g.X2;
        // The backdrop is opaque and pixel-aligned: a straight copy.
        _plain.BlendMode = backdrop ? SKBlendMode.Src : SKBlendMode.SrcOver;
        _plain.Color = SKColors.White;
        if (_sprites.TryGetValue(id, out var sp))
        {
            _sprites[id] = (sp.Image, _frame);
            Blit(cv, sp.Image, dest, scale);
            _plain.BlendMode = SKBlendMode.SrcOver;
            return;
        }
        if (backdrop)
        {
            // Not cached yet (or too big): the gradient, then its shapes.
            int bw = (int)Math.Ceiling(g.R1 * 2 * scale), bh = (int)Math.Ceiling(g.R2 * 2 * scale);
            if (bw < 1 || bh < 1 || (long)bw * bh > 16_000_000)
            {
                _plain.BlendMode = SKBlendMode.SrcOver;
                DrawGradient(cv, f, (float)(g.R1 * 2), (float)(g.R2 * 2));
                for (int i = start + 1; i < end; i++) DrawShape(cv, f, f.Shapes[i], scale);
                return;
            }
        }
        int pw = (int)Math.Ceiling(g.R1 * 2 * scale), ph = (int)Math.Ceiling(g.R2 * 2 * scale);
        if (pw < 1 || ph < 1 || (long)pw * ph > 16_000_000)
        {
            _plain.BlendMode = SKBlendMode.SrcOver;
            for (int i = start + 1; i < end; i++) DrawShape(cv, f, f.Shapes[i], scale);
            return;
        }
        using (var surface = SKSurface.Create(new SKImageInfo(pw, ph, SKColorType.Bgra8888, SKAlphaType.Premul)))
        {
            if (surface is null)
            {
                _plain.BlendMode = SKBlendMode.SrcOver;
                if (backdrop) DrawGradient(cv, f, (float)(g.R1 * 2), (float)(g.R2 * 2));
                for (int i = start + 1; i < end; i++) DrawShape(cv, f, f.Shapes[i], scale);
                return;
            }
            var c = surface.Canvas;
            c.Clear(SKColors.Transparent);
            c.Scale(pw / (float)(g.R1 * 2), ph / (float)(g.R2 * 2));
            c.Translate(-dest.Left, -dest.Top);
            if (backdrop) DrawGradient(c, f, (float)(g.R1 * 2), (float)(g.R2 * 2));
            for (int i = start + 1; i < end; i++) DrawShape(c, f, f.Shapes[i], scale);
            var img = surface.Snapshot();
            _sprites[id] = (img, _frame);
            SpritesMade++;
            Blit(cv, img, dest, scale);
            _plain.BlendMode = SKBlendMode.SrcOver;
        }
    }

    /// <summary>
    /// Draws a sprite made at this scale: snapped to whole pixels and copied without filtering (several times cheaper
    /// than a filtered draw; soft clouds don't show the snapping).
    /// </summary>
    void Blit(SKCanvas cv, SKImage img, SKRect dest, float scale)
    {
        float px = MathF.Round(dest.Left * scale), py = MathF.Round(dest.Top * scale);
        if (Math.Abs(img.Width - dest.Width * scale) < 1.5f && Math.Abs(img.Height - dest.Height * scale) < 1.5f)
        {
            cv.Save();
            cv.ResetMatrix();
            cv.DrawImage(img, px, py, Nearest, _plain);
            cv.Restore();
        }
        else cv.DrawImage(img, dest, Linear, _plain);
    }

    void DrawShape(SKCanvas cv, SkyFrame f, in Shape s, float scale)
    {
        float x = (float)s.X, y = (float)s.Y;
        switch (s.Kind)
        {
            case ShapeKind.Blob or ShapeKind.Puff:
            {
                if (s.R1 <= 0 || s.R2 <= 0) return;
                _fill.Color = SKColors.White;
                _fill.Shader = Radial(s.Argb, s.Kind == ShapeKind.Puff);
                // Big faint glows band into rings without dithering (it costs, so only for those).
                _fill.IsDither = s.R1 * scale > 120;
                cv.Save();
                cv.Translate(x, y);
                cv.Scale((float)s.R1, (float)s.R2);
                cv.DrawCircle(0, 0, 1, _fill);
                cv.Restore();
                _fill.Shader = null;
                _fill.IsDither = false;
                break;
            }
            case ShapeKind.Disc:
                _fill.Color = C(s.Argb);
                cv.DrawCircle(x, y, (float)s.R1, _fill);
                break;
            case ShapeKind.Line:
                _stroke.Color = C(s.Argb);
                _stroke.StrokeWidth = (float)s.R1;
                cv.DrawLine(x, y, (float)s.X2, (float)s.Y2, _stroke);
                break;
            case ShapeKind.Ring:
                _stroke.Color = C(s.Argb);
                _stroke.StrokeWidth = 1;
                cv.DrawOval(x, y, (float)s.R1, (float)s.R2, _stroke);
                break;
            case ShapeKind.Streak:
            {
                double dx = s.X2 - s.X, dy = s.Y2 - s.Y, len = Math.Sqrt(dx * dx + dy * dy);
                var col = C(s.Argb);
                _stroke.StrokeWidth = (float)s.R1;
                if (len < 90)
                {
                    // A short streak (a raindrop): a faint tail half and a bright head half.
                    float mx = (float)(s.X + dx * 0.5), my = (float)(s.Y + dy * 0.5);
                    _stroke.Color = col.WithAlpha((byte)(col.Alpha * 0.35));
                    cv.DrawLine(x, y, mx, my, _stroke);
                    _stroke.Color = col;
                    cv.DrawLine(mx, my, (float)s.X2, (float)s.Y2, _stroke);
                }
                else
                {
                    using var sh = SKShader.CreateLinearGradient(new SKPoint(x, y), new SKPoint((float)s.X2, (float)s.Y2), new[] { col.WithAlpha(0), col }, SKShaderTileMode.Clamp);
                    _stroke.Color = SKColors.White;
                    _stroke.Shader = sh;
                    cv.DrawLine(x, y, (float)s.X2, (float)s.Y2, _stroke);
                    _stroke.Shader = null;
                }
                break;
            }
            case ShapeKind.Ray:
            {
                var col = C(s.Argb);
                cv.Save();
                cv.Translate(x, y);
                cv.RotateDegrees((float)s.X2);
                using var pb = new SKPathBuilder();
                pb.MoveTo(0, -2); pb.LineTo((float)s.R1, -(float)s.R2); pb.LineTo((float)s.R1, (float)s.R2); pb.LineTo(0, 2); pb.Close();
                using var path = pb.Detach();
                using var sh = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint((float)s.R1, 0), new[] { col, col.WithAlpha(0) }, SKShaderTileMode.Clamp);
                _fill.Color = SKColors.White;
                _fill.Shader = sh;
                cv.DrawPath(path, _fill);
                _fill.Shader = null;
                cv.Restore();
                break;
            }
            case ShapeKind.Bolt:
            {
                var pts = s.R2 < 0.5 ? f.Bolt : (int)s.R2 - 1 < f.Branches.Count ? f.Branches[(int)s.R2 - 1] : null;
                if (pts is null || pts.Count < 2) return;
                using var pb = new SKPathBuilder();
                pb.MoveTo((float)pts[0].X, (float)pts[0].Y);
                for (int i = 1; i < pts.Count; i++) pb.LineTo((float)pts[i].X, (float)pts[i].Y);
                using var path = pb.Detach();
                var col = C(s.Argb);
                using (var blur = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 7))
                {
                    _stroke.MaskFilter = blur;
                    _stroke.Color = new SKColor(0xC8, 0xC8, 0xFF, (byte)(col.Alpha * 0.45));
                    _stroke.StrokeWidth = (float)s.R1 * 6;
                    cv.DrawPath(path, _stroke);
                    _stroke.MaskFilter = null;
                }
                _stroke.Color = new SKColor(0xE0, 0xE0, 0xFF, (byte)(col.Alpha * 0.4));
                _stroke.StrokeWidth = (float)s.R1 * 2.5f;
                cv.DrawPath(path, _stroke);
                _stroke.Color = col;
                _stroke.StrokeWidth = (float)s.R1;
                cv.DrawPath(path, _stroke);
                break;
            }
            case ShapeKind.Moon:
            {
                int px = Math.Max(8, (int)Math.Round(s.R1 * 2 * scale));
                var mk = (px, (int)Math.Round(s.X2 * 100), (int)Math.Round(s.Y2));
                if (_moon is null || _moonKey != mk)
                {
                    var got = Moon?.Invoke(px, s.X2, s.Y2);
                    if (got is { } m && m.Size > 0 && m.Bgra.Length >= m.Size * m.Size * 4)
                    {
                        _moon?.Dispose();
                        var info = new SKImageInfo(m.Size, m.Size, SKColorType.Bgra8888, SKAlphaType.Premul);
                        _moon = SKImage.FromPixelCopy(info, m.Bgra, m.Size * 4);
                        _moonKey = mk;
                    }
                }
                byte a = (byte)(s.Argb >> 24);
                if (_moon is not null && _moonKey == mk)
                {
                    float side = _moon.Width / scale;
                    _plain.Color = new SKColor(255, 255, 255, a);
                    cv.DrawImage(_moon, new SKRect(x - side / 2, y - side / 2, x + side / 2, y + side / 2), Linear, _plain);
                }
                else
                {
                    _fill.Color = new SKColor(0xE8, 0xE6, 0xDE, (byte)(a * 0.9));
                    cv.DrawCircle(x, y, (float)s.R1, _fill);
                }
                break;
            }
        }
    }

    /// <summary>A unit radial gradient (radius 1 at the origin) in this colour; drawn scaled to the shape's radii.</summary>
    SKShader Radial(uint argb, bool puff)
    {
        argb = Quant(argb);
        ulong k = ((ulong)argb << 1) | (puff ? 1UL : 0UL);
        if (_radials.TryGetValue(k, out var sh)) return sh;
        var stops = puff ? SkyFrame.PuffStops : SkyFrame.BlobStops;
        var col = C(argb);
        sh = SKShader.CreateRadialGradient(new SKPoint(0, 0), 1, stops.Select(t => col.WithAlpha((byte)Math.Round(col.Alpha * t.Alpha))).ToArray(),
            stops.Select(t => (float)t.Offset).ToArray(), SKShaderTileMode.Clamp);
        _radials[k] = sh;
        return sh;
    }

    /// <summary>Alpha in steps of 4 (64 levels): plenty for soft shapes, and it keeps the cache small.</summary>
    static uint Quant(uint argb) => (argb & 0x00FFFFFF) | ((uint)Math.Min(255, ((argb >> 24) + 2) / 4 * 4) << 24);

    static SKColor C(uint argb) => new((byte)(argb >> 16), (byte)(argb >> 8), (byte)argb, (byte)(argb >> 24));

    void ClearSprites()
    {
        foreach (var s in _sprites.Values) s.Image.Dispose();
        _sprites.Clear();
    }

    public void Dispose()
    {
        ClearSprites();
        foreach (var r in _radials.Values) r.Dispose();
        _radials.Clear();
        _moon?.Dispose();
        _moon = null;
        _sky?.Dispose();
        _sky = null;
        _fill.Dispose();
        _stroke.Dispose();
        _plain.Dispose();
    }
}
