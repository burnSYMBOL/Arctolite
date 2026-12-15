using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Arctolite.Services;

/// <summary>
/// iOS-style icons: every app icon becomes a filled squircle with no transparency.
///  • Icons with transparent edges are placed on a squircle filled with the colour that appears most in the icon
///    (made a little lighter or darker when the icon is basically one colour, so it stays visible).
///  • Icons that already have their own square background are clipped to the squircle.
///  • Store-app icons that Windows drew on an accent-coloured plate lose the plate first, so no icon ends up in the
///    Windows accent colour by accident.
/// Runs on a background (STA) thread; the result is frozen.
/// </summary>
public static class IconStyler
{
    public const int Size = 256;
    static readonly Geometry Shape = BuildSquircle(Size);

    /// <summary>A superellipse ("squircle") like iOS app icons, filling a size × size square.</summary>
    public static Geometry BuildSquircle(double size, double n = 5)
    {
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            double a = size / 2;
            const int steps = 180;
            for (int i = 0; i < steps; i++)
            {
                double t = i * 2 * Math.PI / steps;
                double c = Math.Cos(t), s = Math.Sin(t);
                var p = new Point(a + Math.Sign(c) * Math.Pow(Math.Abs(c), 2 / n) * a, a + Math.Sign(s) * Math.Pow(Math.Abs(s), 2 / n) * a);
                if (i == 0) ctx.BeginFigure(p, true, true); else ctx.LineTo(p, true, true);
            }
        }
        g.Freeze();
        return g;
    }

    /// <param name="glass">0 = solid colour, up to 0.8 = see-through tinted glass (the glyph itself stays solid).</param>
    /// <param name="symbol">How much of the squircle a cut-out symbol fills (0.4 – 0.9).</param>
    /// <param name="clear">Clear glass: no colour fill at all, just a faint frost (the wallpaper shows through).</param>
    public static BitmapSource Squircle(BitmapSource source, Color? windowsAccent, double glass = 0, double symbol = 0.64, bool clear = false, bool flat = false)
    {
        // Flat look: a solid tile, no see-through glass, sheen or rim.
        _flat = flat;
        if (flat) glass = 0;
        _glass = Math.Clamp(glass, 0, 0.8);
        _symbol = Math.Clamp(symbol, 0.4, 0.9);
        _clear = clear;
        var src = To256(source);
        var px = new byte[Size * Size * 4];
        src.CopyPixels(px, Size * 4, 0);

        var box = Bounds(px, 16);
        if (box.IsEmpty) return Render(Colors.SlateGray, null, Rect.Empty, false);

        // Does the icon bring its own square background?
        var (edge, uniform) = EdgeColor(px, box);
        bool fullBleed = OpaqueShare(px, box) > 0.88;
        // An accent-colour plate always goes; with glass on, any flat background plate becomes tinted glass instead.
        bool accentPlate = windowsAccent is { } acc && Dist(edge, acc) < 42;
        if (fullBleed && uniform && (accentPlate || _glass > 0.05 || _clear))
        {
            var plateColor = edge;
            // Windows drew this Store icon on the accent colour: take that plate away and treat it like a cut-out icon.
            FloodClear(px, box, edge, 40);
            box = Bounds(px, 16);
            fullBleed = false;
            if (box.IsEmpty) return Render(edge, null, Rect.Empty, false);
            if (!accentPlate)
            {
                // Keep the app's own colour as the glass tint (it was its background).
                var plated = BitmapSource.Create(Size, Size, 96, 96, PixelFormats.Pbgra32, null, px, Size * 4);
                plated.Freeze();
                return Render(plateColor, plated, box, fill: false);
            }
        }

        var cleaned = BitmapSource.Create(Size, Size, 96, 96, PixelFormats.Pbgra32, null, px, Size * 4);
        cleaned.Freeze();
        if (fullBleed) return Render(edge, cleaned, box, fill: true);

        var (dominant, share) = Dominant(px);
        var bg = dominant;
        if (share > 0.6)
        {
            // Mostly one colour (a white glyph, a single-colour logo): same colour family, but far enough away to see it.
            bg = Luma(dominant) > 0.6 ? Mix(dominant, Color.FromRgb(0x1E, 0x23, 0x2E), 0.8) : Mix(dominant, Colors.White, 0.86);
        }
        return Render(bg, cleaned, box, fill: false);
    }

    /// <summary>
    /// For the other icon shapes (Native, plate, rounded): a Store-app icon that Windows drew on the accent-colour plate
    /// gets the plate taken away, leaving the app's own symbol. Anything else comes back unchanged.
    /// </summary>
    public static BitmapSource StripAccentPlate(BitmapSource source, IReadOnlyList<Color> accents)
    {
        var src = To256(source);
        var px = new byte[Size * Size * 4];
        src.CopyPixels(px, Size * 4, 0);
        var box = Bounds(px, 16);
        if (box.IsEmpty) return source;
        var (edge, uniform) = EdgeColor(px, box);
        if (!(OpaqueShare(px, box) > 0.85 && uniform && accents.Any(a => Dist(edge, a) < 30))) return source;
        FloodClear(px, box, edge, 40);
        if (Bounds(px, 16).IsEmpty) return source; // nothing but plate: keep it rather than show nothing
        var cleaned = BitmapSource.Create(Size, Size, 96, 96, PixelFormats.Pbgra32, null, px, Size * 4);
        cleaned.Freeze();
        // A white symbol alone would vanish on light wallpapers: it gets a plain gray square instead of the accent one.
        double luma = 0; int n = 0;
        for (int i = 0; i < px.Length; i += 16) if (px[i + 3] > 128) { luma += (0.0722 * px[i] + 0.7152 * px[i + 1] + 0.2126 * px[i + 2]) / 255.0; n++; }
        if (n == 0 || luma / n < 0.7) return cleaned;
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            double r = Math.Min(box.Width, box.Height) * 0.22;
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(0x3A, 0x3A, 0x3C)), null, box, r, r);
            dc.DrawImage(cleaned, new Rect(0, 0, Size, Size));
        }
        var rtb = new RenderTargetBitmap(Size, Size, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        rtb.Freeze();
        return rtb;
    }

    /// <summary>The same colourful hue (a lighter or darker shade of it).</summary>
    static bool SameHue(Color a, Color b)
    {
        static (double h, double s) Hs(Color c)
        {
            double r = c.R / 255.0, g = c.G / 255.0, bl = c.B / 255.0, max = Math.Max(r, Math.Max(g, bl)), min = Math.Min(r, Math.Min(g, bl)), d = max - min;
            if (d < 1e-6) return (0, 0);
            double h = max == r ? (g - bl) / d % 6 : max == g ? (bl - r) / d + 2 : (r - g) / d + 4;
            return ((h * 60 + 360) % 360, max == 0 ? 0 : d / max);
        }
        var (ha, sa) = Hs(a); var (hb, sb) = Hs(b);
        if (sa < 0.35 || sb < 0.35) return false;
        double dh = Math.Abs(ha - hb);
        return Math.Min(dh, 360 - dh) < 14;
    }

    static BitmapSource To256(BitmapSource s)
    {
        BitmapSource b = s.Format == PixelFormats.Pbgra32 ? s : new FormatConvertedBitmap(s, PixelFormats.Pbgra32, null, 0);
        if (b.PixelWidth != Size || b.PixelHeight != Size)
        {
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                RenderOptions.SetBitmapScalingMode(dv, BitmapScalingMode.HighQuality);
                // Keep the picture's shape: fit it in the square, centred.
                double k = Size / (double)Math.Max(b.PixelWidth, b.PixelHeight);
                double w = b.PixelWidth * k, h = b.PixelHeight * k;
                dc.DrawImage(b, new Rect((Size - w) / 2, (Size - h) / 2, w, h));
            }
            var rtb = new RenderTargetBitmap(Size, Size, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            b = rtb;
        }
        return b;
    }

    static Rect Bounds(byte[] px, int alphaMin)
    {
        int minX = Size, minY = Size, maxX = -1, maxY = -1;
        for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
                if (px[(y * Size + x) * 4 + 3] > alphaMin)
                {
                    if (x < minX) minX = x; if (x > maxX) maxX = x;
                    if (y < minY) minY = y; if (y > maxY) maxY = y;
                }
        return maxX < 0 ? Rect.Empty : new Rect(minX, minY, maxX - minX + 1, maxY - minY + 1);
    }

    static Color At(byte[] px, int x, int y)
    {
        int i = (y * Size + x) * 4;
        byte a = px[i + 3];
        if (a == 0) return Colors.Transparent;
        // Pixels are premultiplied: undo that to get the real colour.
        return Color.FromArgb(a, (byte)Math.Min(255, px[i + 2] * 255 / a), (byte)Math.Min(255, px[i + 1] * 255 / a), (byte)Math.Min(255, px[i] * 255 / a));
    }

    /// <summary>Share of the content box that is solid.</summary>
    static double OpaqueShare(byte[] px, Rect box)
    {
        int solid = 0, all = 0;
        for (int y = (int)box.Top; y < (int)box.Bottom; y += 2)
            for (int x = (int)box.Left; x < (int)box.Right; x += 2) { all++; if (px[(y * Size + x) * 4 + 3] > 220) solid++; }
        return all == 0 ? 0 : solid / (double)all;
    }

    /// <summary>Average colour of a ring just inside the content box (skipping rounded corners), and whether it's one flat colour.</summary>
    static (Color color, bool uniform) EdgeColor(byte[] px, Rect box)
    {
        var samples = new List<Color>();
        int inset = Math.Max(2, (int)(box.Width * 0.04));
        int l = (int)box.Left + inset, r = (int)box.Right - 1 - inset, t = (int)box.Top + inset, b = (int)box.Bottom - 1 - inset;
        if (r <= l || b <= t) return (Colors.Gray, false);
        int skip = (int)(box.Width * 0.2); // corners may be rounded
        for (int x = l + skip; x <= r - skip; x += 3) { samples.Add(At(px, x, t)); samples.Add(At(px, x, b)); }
        for (int y = t + skip; y <= b - skip; y += 3) { samples.Add(At(px, l, y)); samples.Add(At(px, r, y)); }
        samples.RemoveAll(c => c.A < 200);
        if (samples.Count < 8) return (Colors.Gray, false);
        var avg = Color.FromRgb((byte)samples.Average(c => c.R), (byte)samples.Average(c => c.G), (byte)samples.Average(c => c.B));
        double near = samples.Count(c => Dist(c, avg) < 30) / (double)samples.Count;
        return (avg, near > 0.9);
    }

    /// <summary>Clears the background plate: everything connected to the box edge that's close to the plate colour.</summary>
    static void FloodClear(byte[] px, Rect box, Color plate, double tolerance)
    {
        var seen = new bool[Size * Size];
        var q = new Queue<int>();
        void Seed(int x, int y) { int i = y * Size + x; if (!seen[i]) { seen[i] = true; q.Enqueue(i); } }
        for (int x = (int)box.Left; x < (int)box.Right; x++) { Seed(x, (int)box.Top); Seed(x, (int)box.Bottom - 1); }
        for (int y = (int)box.Top; y < (int)box.Bottom; y++) { Seed((int)box.Left, y); Seed((int)box.Right - 1, y); }
        while (q.Count > 0)
        {
            int i = q.Dequeue();
            int x = i % Size, y = i / Size;
            var c = At(px, x, y);
            if (c.A > 8 && Dist(c, plate) > tolerance) continue; // reached the glyph
            px[i * 4] = px[i * 4 + 1] = px[i * 4 + 2] = px[i * 4 + 3] = 0;
            if (x > 0) Seed(x - 1, y);
            if (x < Size - 1) Seed(x + 1, y);
            if (y > 0) Seed(x, y - 1);
            if (y < Size - 1) Seed(x, y + 1);
        }
    }

    /// <summary>The colour that appears most (grouped into similar shades), and how much of the icon is that colour.</summary>
    static (Color color, double share) Dominant(byte[] px)
    {
        var count = new int[4096];
        var sumR = new long[4096]; var sumG = new long[4096]; var sumB = new long[4096];
        int total = 0;
        for (int y = 0; y < Size; y += 2)
            for (int x = 0; x < Size; x += 2)
            {
                var c = At(px, x, y);
                if (c.A < 128) continue;
                int k = (c.R >> 4) << 8 | (c.G >> 4) << 4 | (c.B >> 4);
                count[k]++; sumR[k] += c.R; sumG[k] += c.G; sumB[k] += c.B; total++;
            }
        if (total == 0) return (Colors.SlateGray, 0);
        int best = 0;
        for (int k = 1; k < 4096; k++) if (count[k] > count[best]) best = k;
        var dom = Color.FromRgb((byte)(sumR[best] / count[best]), (byte)(sumG[best] / count[best]), (byte)(sumB[best] / count[best]));
        int near = 0;
        for (int k = 0; k < 4096; k++)
        {
            if (count[k] == 0) continue;
            var c = Color.FromRgb((byte)(sumR[k] / count[k]), (byte)(sumG[k] / count[k]), (byte)(sumB[k] / count[k]));
            if (Dist(c, dom) < 60) near += count[k];
        }
        return (dom, near / (double)total);
    }

    [ThreadStatic] static double _glass, _symbol;
    [ThreadStatic] static bool _clear, _flat;

    static BitmapSource Render(Color bg, BitmapSource? icon, Rect box, bool fill)
    {
        // Glass: the fill lets the (blurred) wallpaper through; full-bleed artwork stays solid.
        byte alpha = (byte)Math.Round(255 * (fill ? 1 : 1 - _glass));
        if (_clear && !fill) { bg = Colors.White; alpha = (byte)Math.Round(0x26 * Math.Clamp(_glass / 0.3, 0, 1)); } // clear glass: a faint white frost (none at Glass 0)
        bool plain = _flat || _glass < 0.05; // Glass at 0: a plain tile, no sheen or rim
        if (_clear && !fill && _flat) { bg = Color.FromRgb(0x48, 0x48, 0x4E); alpha = 0xFF; } // flat: a plain neutral tile
        var dv = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(dv, BitmapScalingMode.HighQuality);
        using (var dc = dv.RenderOpen())
        {
            dc.PushClip(Shape);
            dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(alpha, bg.R, bg.G, bg.B)), null, new Rect(0, 0, Size, Size));
            if (icon is not null && !box.IsEmpty)
            {
                Rect target;
                if (fill)
                {
                    // Its own background: fill the whole squircle (a touch larger so its corners never show).
                    double s = Size * 1.06 / Math.Max(box.Width, box.Height);
                    target = new Rect((Size - Size * 1.06 * box.Width / Math.Max(box.Width, box.Height)) / 2, (Size - Size * 1.06 * box.Height / Math.Max(box.Width, box.Height)) / 2, box.Width * s, box.Height * s);
                }
                else
                {
                    // A cut-out icon: centred, about two-thirds of the squircle.
                    double s = Size * (_symbol > 0 ? _symbol : 0.64) / Math.Max(box.Width, box.Height);
                    target = new Rect((Size - box.Width * s) / 2, (Size - box.Height * s) / 2, box.Width * s, box.Height * s);
                }
                var crop = new CroppedBitmap(icon, new Int32Rect((int)box.X, (int)box.Y, (int)box.Width, (int)box.Height));
                dc.DrawImage(crop, target);
            }
            // Liquid glass: a soft light from the top, a little depth at the bottom, and a bright rim (not when flat).
            if (!plain) dc.DrawRectangle(new LinearGradientBrush(Color.FromArgb((byte)(0x40 + 0x30 * _glass), 0xFF, 0xFF, 0xFF), Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 90), null, new Rect(0, 0, Size, Size * 0.5));
            if (!plain) dc.DrawRectangle(new LinearGradientBrush(Color.FromArgb(0x00, 0, 0, 0), Color.FromArgb(0x22, 0, 0, 0), 90), null, new Rect(0, Size * 0.6, Size, Size * 0.4));
            if (_glass > 0.05 && !_flat)
            {
                // A curved specular highlight across the top, like light on a glass button.
                dc.DrawEllipse(new RadialGradientBrush(Color.FromArgb(0x50, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF)), null, new Point(Size * 0.5, Size * 0.05), Size * 0.62, Size * 0.3);
            }
            dc.Pop();
            if (!plain) dc.DrawGeometry(null, new Pen(new LinearGradientBrush(Color.FromArgb((byte)(0x90 + 0x50 * _glass), 0xFF, 0xFF, 0xFF), Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF), 90), 3 + 2 * _glass), Shape);
        }
        var rtb = new RenderTargetBitmap(Size, Size, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        rtb.Freeze();
        return rtb;
    }

    /// <summary>A gradient squircle with initials (apps and websites without an icon).</summary>
    public static BitmapSource Monogram(string letters, Color a, Color b)
    {
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawGeometry(new LinearGradientBrush(a, b, 45), null, Shape);
            dc.PushClip(Shape);
            dc.DrawRectangle(new LinearGradientBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 90), null, new Rect(0, 0, Size, Size * 0.5));
            dc.Pop();
            var ft = new FormattedText(letters, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(UI.Theme.DisplayFont, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
                letters.Length > 1 ? 100 : 124, Brushes.White, 1.0);
            dc.DrawText(ft, new Point((Size - ft.Width) / 2, (Size - ft.Height) / 2));
            dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb(0x60, 0xFF, 0xFF, 0xFF)), 3), Shape);
        }
        var rtb = new RenderTargetBitmap(Size, Size, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        rtb.Freeze();
        return rtb;
    }

    static double Dist(Color a, Color b) => Math.Sqrt((a.R - b.R) * (a.R - b.R) + (a.G - b.G) * (a.G - b.G) + (a.B - b.B) * (a.B - b.B));
    static double Luma(Color c) => (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255.0;
    static Color Mix(Color a, Color b, double t) => Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
}
