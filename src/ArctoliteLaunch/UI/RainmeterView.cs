using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Arctolite.Core.Rainmeter;
using Arctolite.Services;

namespace Arctolite.UI;

/// <summary>
/// Draws a Rainmeter skin: String, Image, Bar, Roundline, Rotator and Shape meters with their positions (X/Y with
/// r/R), sizes, colours, fonts and alignment. Measures update on the skin's own interval while it's on screen, from
/// the background system sampler. A click on a meter with a LeftMouseUpAction opens the file or address it names.
/// Anything this renderer doesn't know is skipped.
/// </summary>
public sealed class RainmeterView : FrameworkElement
{
    readonly RainmeterSkin _skin;
    readonly ISkinHost _host = new SystemSampler.SkinHost();
    // 3.18: shared ticker, the skin's exact update rate on its wall-clock boundary (a 1 s skin flips with the second).
    readonly Ticker _timer = new(Arctolite.Core.Power.TickKind.Clock) { Snap = false };
    readonly List<Action<DrawingContext>> _ops = new();
    readonly List<(Rect rect, string action)> _clicks = new();
    readonly Dictionary<string, (double x, double y, double w, double h)> _boxes = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, ImageSource?> _images = new(StringComparer.OrdinalIgnoreCase);
    Size _size = new(10, 10);
    double _dpi = 1;

    public RainmeterView(RainmeterSkin skin)
    {
        _skin = skin;
        _timer.Interval = TimeSpan.FromMilliseconds(skin.UpdateMs <= 0 ? 1000 : Math.Max(100, skin.UpdateMs));
        _timer.Tick += (_, _) => { if (IsVisible) Tick(); };
        // 3.17: loaded, visible and its window can be seen (not minimised, covered, on another desktop …); catches up at once.
        Seen.PresenceWatch.Attach(this, seen => { if (seen) { if (_skin.UpdateMs > 0) _timer.Start(); Tick(); } else _timer.Stop(); });
        Cursor = Cursors.Arrow;
        SystemSampler.Touch();
        Tick();
    }

    /// <summary>The skin's own size (it's scaled to fit the widget).</summary>
    public Size SkinSize => _size;

    void Tick()
    {
        SystemSampler.Touch();
        try { _skin.Update(_host); }
        catch (Exception ex) { Log.Info("Rainmeter measure: " + ex.Message); }
        try { Layout(); }
        catch (Exception ex) { Log.Info("Rainmeter layout: " + ex.Message); }
        InvalidateMeasure();
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size availableSize) => _size;
    protected override void OnRender(DrawingContext dc) { foreach (var op in _ops) op(dc); }

    static Brush B(uint argb) { var b = new SolidColorBrush(Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb)); b.Freeze(); return b; }

    /// <summary>[Meter:X], [Meter:Y], [Meter:W], [Meter:H] of meters laid out so far.</summary>
    string? MeterVar(string inner)
    {
        int colon = inner.IndexOf(':');
        if (colon < 0 || !_boxes.TryGetValue(inner[..colon], out var b)) return null;
        return inner[(colon + 1)..].ToUpperInvariant() switch
        {
            "X" => b.x.ToString(CultureInfo.InvariantCulture),
            "Y" => b.y.ToString(CultureInfo.InvariantCulture),
            "W" => b.w.ToString(CultureInfo.InvariantCulture),
            "H" => b.h.ToString(CultureInfo.InvariantCulture),
            _ => null,
        };
    }

    void Layout()
    {
        _ops.Clear();
        _clicks.Clear();
        _boxes.Clear();
        _dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        double prevX = 0, prevY = 0, prevW = 0, prevH = 0, maxX = 1, maxY = 1;
        foreach (var m in _skin.Meters)
        {
            if (_skin.Option(m, "Hidden", MeterVar) == "1") continue;
            var px = _skin.Position(m, "X", MeterVar);
            var py = _skin.Position(m, "Y", MeterVar);
            double x = px.Relative switch { 'r' => prevX + px.Value, 'R' => prevX + prevW + px.Value, _ => px.Value };
            double y = py.Relative switch { 'r' => prevY + py.Value, 'R' => prevY + prevH + py.Value, _ => py.Value };
            double w = _skin.Number(m, "W", -1, MeterVar), h = _skin.Number(m, "H", -1, MeterVar);
            Rect box;
            try { box = DrawMeter(m, x, y, w, h); }
            catch (Exception ex) { Log.Info($"Rainmeter meter {m.Name}: {ex.Message}"); box = new Rect(x, y, Math.Max(0, w), Math.Max(0, h)); }
            if (_skin.Option(m, "LeftMouseUpAction", MeterVar) is { Length: > 0 } act) _clicks.Add((box, act));
            _boxes[m.Name] = (box.X, box.Y, box.Width, box.Height);
            prevX = box.X; prevY = box.Y; prevW = box.Width; prevH = box.Height;
            maxX = Math.Max(maxX, box.Right); maxY = Math.Max(maxY, box.Bottom);
        }
        _size = new Size(Math.Min(4000, maxX), Math.Min(4000, maxY));
        if (_skin.Background is { } bg) _ops.Insert(0, dc => dc.DrawRectangle(B(bg), null, new Rect(_size)));
    }

    Rect DrawMeter(SkinMeter m, double x, double y, double w, double h)
    {
        // A meter's SolidColor fills its box behind it.
        uint? solid = _skin.Color(m, "SolidColor", MeterVar);
        switch (m.Type.ToLowerInvariant())
        {
            case "string": return DrawString(m, x, y, w, h, solid);
            case "image": return DrawImage(m, x, y, w, h, solid);
            case "bar": return DrawBar(m, x, y, w, h, solid);
            case "roundline": return DrawRoundline(m, x, y, w, h, solid);
            case "rotator": return DrawRotator(m, x, y, w, h, solid);
            case "shape": return DrawShapes(m, x, y);
        }
        return new Rect(x, y, 0, 0);
    }

    void Background(Rect r, uint? solid)
    {
        if (solid is { } c && (c >> 24) > 0 && r.Width > 0 && r.Height > 0) _ops.Add(dc => dc.DrawRectangle(B(c), null, r));
    }

    // ───────── String ─────────

    Rect DrawString(SkinMeter m, double x, double y, double w, double h, uint? solid)
    {
        var text = _skin.MeterText(m, MeterVar);
        double size = Math.Clamp(_skin.Number(m, "FontSize", 10, MeterVar), 1, 400) * 96 / 72; // points to pixels
        var face = _skin.Option(m, "FontFace", MeterVar) ?? "Arial";
        var style = (_skin.Option(m, "StringStyle", MeterVar) ?? "").ToUpperInvariant();
        var typeface = new Typeface(Font(face), style.Contains("ITALIC") ? FontStyles.Italic : FontStyles.Normal,
            style.Contains("BOLD") ? FontWeights.Bold : FontWeight.FromOpenTypeWeight((int)Math.Clamp(_skin.Number(m, "FontWeight", 400, MeterVar), 1, 999)), FontStretches.Normal);
        var color = B(_skin.Color(m, "FontColor", MeterVar) ?? 0xFF000000);
        var ft = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, size, color, _dpi);
        bool clip = _skin.Option(m, "ClipString", MeterVar) is "1" or "2";
        if (w > 0 && clip) { ft.MaxTextWidth = w; ft.Trimming = TextTrimming.CharacterEllipsis; if (h > 0) ft.MaxTextHeight = h; }
        var align = (_skin.Option(m, "StringAlign", MeterVar) ?? "Left").ToUpperInvariant();
        double tw = w > 0 && clip ? w : ft.WidthIncludingTrailingWhitespace, th = ft.Height;
        if (w > 0 && clip) { ft.TextAlignment = align.StartsWith("CENTER") ? TextAlignment.Center : align.StartsWith("RIGHT") ? TextAlignment.Right : TextAlignment.Left; }
        double left = x, top = y;
        if (!(w > 0 && clip))
        {
            if (align.StartsWith("CENTER")) left = x - tw / 2;
            else if (align.StartsWith("RIGHT")) left = x - tw;
        }
        if (align.EndsWith("CENTER") && align.Length > 6) top = y - th / 2;
        else if (align.EndsWith("BOTTOM")) top = y - th;
        var box = new Rect(left, top, w > 0 ? Math.Max(w, 0) : tw, h > 0 ? h : th);
        if (w > 0 && !clip && align.StartsWith("CENTER")) box.X = x - w / 2;
        else if (w > 0 && !clip && align.StartsWith("RIGHT")) box.X = x - w;
        Background(box, solid);
        var effect = (_skin.Option(m, "StringEffect", MeterVar) ?? "").ToUpperInvariant();
        if (effect is "SHADOW" or "BORDER")
        {
            var ec = B(_skin.Color(m, "FontEffectColor", MeterVar) ?? 0xFF000000);
            var shadow = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, size, ec, _dpi) { TextAlignment = ft.TextAlignment };
            if (w > 0 && clip) { shadow.MaxTextWidth = w; shadow.Trimming = TextTrimming.CharacterEllipsis; }
            var offsets = effect == "SHADOW" ? new[] { new Vector(1, 1) } : new[] { new Vector(-1, 0), new Vector(1, 0), new Vector(0, -1), new Vector(0, 1) };
            foreach (var o in offsets) { var at = new Point(left + o.X, top + o.Y); _ops.Add(dc => dc.DrawText(shadow, at)); }
        }
        var p = new Point(left, top);
        double angle = _skin.Number(m, "Angle", 0, MeterVar);
        if (Math.Abs(angle) > 0.0001)
        {
            var center = new Point(left + tw / 2, top + th / 2);
            _ops.Add(dc => { dc.PushTransform(new RotateTransform(angle * 180 / Math.PI, center.X, center.Y)); dc.DrawText(ft, p); dc.Pop(); });
        }
        else _ops.Add(dc => dc.DrawText(ft, p));
        return box;
    }

    FontFamily Font(string face)
    {
        // Fonts that come with the skin (@Resources\Fonts), then installed ones.
        var dir = _skin.Resources is null ? null : Path.Combine(_skin.Resources, "Fonts");
        if (dir is not null && Directory.Exists(dir))
        {
            try { return new FontFamily(new Uri(dir + Path.DirectorySeparatorChar), "./#" + face + ", " + face + ", Segoe UI"); } catch { }
        }
        return new FontFamily(face + ", Segoe UI");
    }

    // ───────── Image ─────────

    ImageSource? LoadImage(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var path = name.Trim().Trim('"');
        if (!Path.IsPathRooted(path) && _skin.Folder is not null) path = Path.Combine(_skin.Folder, path);
        if (!Path.HasExtension(path)) path += ".png";
        if (_images.TryGetValue(path, out var cached)) return cached;
        ImageSource? img = null;
        try
        {
            if (File.Exists(path))
            {
                var bi = new BitmapImage();
                bi.BeginInit();
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                bi.UriSource = new Uri(path);
                bi.EndInit();
                bi.Freeze();
                img = bi;
            }
        }
        catch (Exception ex) { Log.Info("Rainmeter image: " + ex.Message); }
        if (_images.Count > 200) _images.Clear();
        return _images[path] = img;
    }

    Rect DrawImage(SkinMeter m, double x, double y, double w, double h, uint? solid)
    {
        var name = _skin.Option(m, "ImageName", MeterVar);
        if (string.IsNullOrWhiteSpace(name) && _skin.MeterMeasures(m) is { Count: > 0 } ms) name = ms[0].Text;
        if (_skin.Option(m, "ImagePath", MeterVar) is { Length: > 0 } ip && name is not null && !Path.IsPathRooted(name)) name = Path.Combine(ip, name);
        var img = LoadImage(name);
        double iw = img?.Width ?? 0, ih = img?.Height ?? 0;
        if (img is BitmapSource bs) { iw = bs.PixelWidth; ih = bs.PixelHeight; }
        if (w <= 0 && h <= 0) { w = iw; h = ih; }
        else if (w <= 0) w = ih > 0 ? iw * h / ih : h;
        else if (h <= 0) h = iw > 0 ? ih * w / iw : w;
        var box = new Rect(x, y, Math.Max(0, w), Math.Max(0, h));
        Background(box, solid);
        if (img is null || w <= 0 || h <= 0) return box;
        var target = box;
        if (_skin.Option(m, "PreserveAspectRatio", MeterVar) == "1" && iw > 0 && ih > 0)
        {
            double s = Math.Min(w / iw, h / ih);
            target = new Rect(x + (w - iw * s) / 2, y + (h - ih * s) / 2, iw * s, ih * s);
        }
        double alpha = Math.Clamp(_skin.Number(m, "ImageAlpha", 255, MeterVar), 0, 255) / 255;
        _ops.Add(dc => { if (alpha < 1) dc.PushOpacity(alpha); dc.DrawImage(img, target); if (alpha < 1) dc.Pop(); });
        return box;
    }

    // ───────── Bar ─────────

    Rect DrawBar(SkinMeter m, double x, double y, double w, double h, uint? solid)
    {
        w = Math.Max(0, w); h = Math.Max(0, h);
        var box = new Rect(x, y, w, h);
        Background(box, solid);
        var ms = _skin.MeterMeasures(m);
        double v = ms.Count > 0 ? ms[0].Percent : 0;
        bool vertical = (_skin.Option(m, "BarOrientation", MeterVar) ?? "").Equals("Vertical", StringComparison.OrdinalIgnoreCase);
        bool flip = _skin.Option(m, "Flip", MeterVar) == "1";
        Rect fill = vertical
            ? (flip ? new Rect(x, y, w, h * v) : new Rect(x, y + h * (1 - v), w, h * v))
            : (flip ? new Rect(x + w * (1 - v), y, w * v, h) : new Rect(x, y, w * v, h));
        var img = LoadImage(_skin.Option(m, "BarImage", MeterVar));
        if (img is not null)
        {
            var clip = new RectangleGeometry(fill);
            _ops.Add(dc => { dc.PushClip(clip); dc.DrawImage(img, box); dc.Pop(); });
        }
        else
        {
            var c = B(_skin.Color(m, "BarColor", MeterVar) ?? 0xFF00FF00);
            _ops.Add(dc => dc.DrawRectangle(c, null, fill));
        }
        return box;
    }

    // ───────── Roundline and rotator ─────────

    double Fraction(SkinMeter m)
    {
        var ms = _skin.MeterMeasures(m);
        if (ms.Count == 0) return 0;
        double rem = _skin.Number(m, "ValueRemainder", 0, MeterVar);
        if (rem > 0) return (ms[0].Value % rem + rem) % rem / rem;
        return ms[0].Percent;
    }

    Rect DrawRoundline(SkinMeter m, double x, double y, double w, double h, uint? solid)
    {
        double len = _skin.Number(m, "LineLength", 20, MeterVar);
        if (w <= 0) w = len * 2;
        if (h <= 0) h = len * 2;
        var box = new Rect(x, y, w, h);
        Background(box, solid);
        double start = _skin.Number(m, "StartAngle", 0, MeterVar), rot = _skin.Number(m, "RotationAngle", Math.PI * 2, MeterVar);
        double inner = _skin.Number(m, "LineStart", 0, MeterVar), width = Math.Max(0.5, _skin.Number(m, "LineWidth", 1, MeterVar));
        double f = Fraction(m);
        var color = B(_skin.Color(m, "LineColor", MeterVar) ?? 0xFF000000);
        var c = new Point(x + w / 2, y + h / 2);
        Point At(double r, double a) => new(c.X + r * Math.Cos(a), c.Y + r * Math.Sin(a));
        double end = start + rot * f;
        if (_skin.Option(m, "Solid", MeterVar) == "1")
        {
            if (Math.Abs(rot * f) < 0.0001) return box;
            double sweep = Math.Min(Math.Abs(rot * f), Math.PI * 2 - 0.0001) * Math.Sign(rot * f);
            var dir = sweep > 0 ? SweepDirection.Clockwise : SweepDirection.Counterclockwise;
            bool large = Math.Abs(sweep) > Math.PI;
            var fig = new PathFigure { StartPoint = At(len, start), IsClosed = true, IsFilled = true };
            fig.Segments.Add(new ArcSegment(At(len, start + sweep), new Size(len, len), 0, large, dir, true));
            if (inner > 0)
            {
                fig.Segments.Add(new LineSegment(At(inner, start + sweep), true));
                fig.Segments.Add(new ArcSegment(At(inner, start), new Size(inner, inner), 0, large, dir == SweepDirection.Clockwise ? SweepDirection.Counterclockwise : SweepDirection.Clockwise, true));
            }
            else fig.Segments.Add(new LineSegment(c, true));
            var geo = new PathGeometry(new[] { fig });
            geo.Freeze();
            _ops.Add(dc => dc.DrawGeometry(color, null, geo));
        }
        else
        {
            var pen = new Pen(color, width) { StartLineCap = PenLineCap.Flat, EndLineCap = PenLineCap.Flat };
            pen.Freeze();
            var a = At(inner, end); var b = At(len, end);
            _ops.Add(dc => dc.DrawLine(pen, a, b));
        }
        return box;
    }

    Rect DrawRotator(SkinMeter m, double x, double y, double w, double h, uint? solid)
    {
        var img = LoadImage(_skin.Option(m, "ImageName", MeterVar));
        if (img is null) return new Rect(x, y, Math.Max(0, w), Math.Max(0, h));
        double iw = img is BitmapSource bs ? bs.PixelWidth : img.Width, ih = img is BitmapSource bs2 ? bs2.PixelHeight : img.Height;
        if (w <= 0) w = iw;
        if (h <= 0) h = ih;
        var box = new Rect(x, y, w, h);
        Background(box, solid);
        double ox = _skin.Number(m, "OffsetX", 0, MeterVar), oy = _skin.Number(m, "OffsetY", 0, MeterVar);
        double angle = _skin.Number(m, "StartAngle", 0, MeterVar) + _skin.Number(m, "RotationAngle", Math.PI * 2, MeterVar) * Fraction(m);
        var c = new Point(x + w / 2, y + h / 2);
        var target = new Rect(c.X - ox, c.Y - oy, iw, ih);
        _ops.Add(dc => { dc.PushTransform(new RotateTransform(angle * 180 / Math.PI, c.X, c.Y)); dc.DrawImage(img, target); dc.Pop(); });
        return box;
    }

    // ───────── Shape ─────────

    Rect DrawShapes(SkinMeter m, double x, double y)
    {
        var bounds = Rect.Empty;
        foreach (var s in _skin.Shapes(m, MeterVar))
        {
            var a = s.Args;
            Geometry? g = s.Kind switch
            {
                "rectangle" when a.Length >= 4 => new RectangleGeometry(new Rect(x + a[0], y + a[1], Math.Max(0, a[2]), Math.Max(0, a[3])), a.Length > 4 ? a[4] : 0, a.Length > 5 ? a[5] : a.Length > 4 ? a[4] : 0),
                "ellipse" when a.Length >= 3 => new EllipseGeometry(new Point(x + a[0], y + a[1]), a[2], a.Length > 3 ? a[3] : a[2]),
                "line" when a.Length >= 4 => new LineGeometry(new Point(x + a[0], y + a[1]), new Point(x + a[2], y + a[3])),
                _ => null,
            };
            if (g is null) continue;
            g.Freeze();
            var fill = s.Kind == "line" || s.Fill is null ? null : B(s.Fill.Value);
            Pen? pen = s.StrokeWidth > 0 && s.Stroke is { } sc ? new Pen(B(sc), s.StrokeWidth) : null;
            pen?.Freeze();
            _ops.Add(dc => dc.DrawGeometry(fill, pen, g));
            var b = g.Bounds;
            if (pen is not null) b.Inflate(s.StrokeWidth / 2, s.StrokeWidth / 2);
            bounds.Union(b);
        }
        return bounds.IsEmpty ? new Rect(x, y, 0, 0) : bounds;
    }

    // ───────── clicks ─────────

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        var p = e.GetPosition(this);
        for (int i = _clicks.Count - 1; i >= 0; i--)
        {
            if (!_clicks[i].rect.Contains(p)) continue;
            foreach (var target in RainmeterValues.LaunchTargets(_clicks[i].action))
            {
                var t = target;
                if (!t.Contains("://") && !Path.IsPathRooted(t) && _skin.Folder is not null && File.Exists(Path.Combine(_skin.Folder, t))) t = Path.Combine(_skin.Folder, t);
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(t) { UseShellExecute = true }); }
                catch (Exception ex) { Log.Info("Rainmeter action: " + ex.Message); }
            }
            e.Handled = true;
            return;
        }
    }

    protected override HitTestResult HitTestCore(PointHitTestParameters p) => new Rect(_size).Contains(p.HitPoint) ? new PointHitTestResult(this, p.HitPoint) : null!;
}
