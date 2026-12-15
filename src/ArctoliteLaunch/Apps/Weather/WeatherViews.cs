using System.Globalization;
using System.Net.Http;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Arctolite.Core.Apps.Weather;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Weather;

/// <summary>Colours and moving effects behind a location's page, by sky and time of day.</summary>
static class WeatherBackdrop
{
    /// <summary>Top and bottom colours of the page gradient.</summary>
    public static (Color top, Color bottom) Colors(int code, bool day)
    {
        var sky = WeatherService.Kind(code);
        static Color C(uint rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        return (sky, day) switch
        {
            (WeatherService.Sky.Clear, true) => (C(0x2F7FD6), C(0x78BDF2)),
            (WeatherService.Sky.Clear, false) => (C(0x070B1E), C(0x26335E)),
            (WeatherService.Sky.PartlyCloudy, true) => (C(0x467FBE), C(0x8DB2D8)),
            (WeatherService.Sky.PartlyCloudy, false) => (C(0x111A33), C(0x354262)),
            (WeatherService.Sky.Cloudy, true) => (C(0x5F7189), C(0x96A5B7)),
            (WeatherService.Sky.Cloudy, false) => (C(0x1B212C), C(0x3A4352)),
            (WeatherService.Sky.Fog, true) => (C(0x7F8C99), C(0xB2BCC6)),
            (WeatherService.Sky.Fog, false) => (C(0x2A2F36), C(0x4B525C)),
            (WeatherService.Sky.Drizzle or WeatherService.Sky.Rain, true) => (C(0x3C4B5E), C(0x667789)),
            (WeatherService.Sky.Drizzle or WeatherService.Sky.Rain, false) => (C(0x141922), C(0x323B48)),
            (WeatherService.Sky.Snow, true) => (C(0x7F94AB), C(0xC4D2E0)),
            (WeatherService.Sky.Snow, false) => (C(0x262E3B), C(0x4E5A6B)),
            (WeatherService.Sky.Storm, _) => (C(0x1C1F27), C(0x474C5A)),
            _ => (C(0x3B6EA8), C(0x7FA6CF)),
        };
    }

    public static LinearGradientBrush Brush(int code, bool day)
    {
        var (top, bottom) = Colors(code, day);
        var b = new LinearGradientBrush(top, bottom, 90);
        b.Freeze();
        return b;
    }

    /// <summary>Stops a layer's endless animations (they'd keep ticking after it's removed otherwise).</summary>
    public static void Stop(UIElement layer)
    {
        if (layer is not Panel p) return;
        foreach (UIElement e in p.Children)
        {
            e.BeginAnimation(UIElement.OpacityProperty, null);
            var transforms = e.RenderTransform is TransformGroup g ? g.Children.ToList() : new List<Transform> { e.RenderTransform };
            foreach (var t in transforms.OfType<TranslateTransform>())
            {
                t.BeginAnimation(TranslateTransform.XProperty, null);
                t.BeginAnimation(TranslateTransform.YProperty, null);
            }
        }
    }
}

/// <summary>The building blocks of a location's page (white text on the sky gradient, translucent cards).</summary>
static class WeatherCards
{
    public static readonly SolidColorBrush Fg = Frozen(new SolidColorBrush(Colors.White));
    public static readonly SolidColorBrush Sub = Frozen(new SolidColorBrush(Color.FromArgb(0xB8, 0xFF, 0xFF, 0xFF)));
    /// <summary>
    /// The cards' translucent fill over the sky: Weather's own brush (never a Theme one, never frozen), darker over a
    /// bright sky so the white text reads (<see cref="SetCardAlpha"/>; UI thread only).
    /// </summary>
    public static readonly SolidColorBrush CardFill = new(Color.FromArgb(0x30, 0x0A, 0x14, 0x28));
    static readonly object CardTag = new();

    /// <summary>Sets the cards' fill opacity (0–1) for the sky behind them.</summary>
    public static void SetCardAlpha(double alpha)
    {
        byte a = (byte)Math.Round(Math.Clamp(alpha, 0, 1) * 255);
        var c = CardFill.Color;
        if (c.A != a) CardFill.Color = Color.FromArgb(a, c.R, c.G, c.B);
    }

    /// <summary>The cards on a page (for the rain that lands on their top edges).</summary>
    public static IEnumerable<Border> CardsIn(DependencyObject root)
    {
        var stack = new Stack<DependencyObject>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var d = stack.Pop();
            if (d is Border { Tag: var t } b && ReferenceEquals(t, CardTag)) { yield return b; continue; }
            if (d is not Visual) continue;
            int n = VisualTreeHelper.GetChildrenCount(d);
            for (int i = 0; i < n; i++) stack.Push(VisualTreeHelper.GetChild(d, i));
        }
    }
    public static readonly SolidColorBrush CardLine = Frozen(new SolidColorBrush(Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF)));
    public static readonly SolidColorBrush Track = Frozen(new SolidColorBrush(Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF)));

    static SolidColorBrush Frozen(SolidColorBrush b) { b.Freeze(); return b; }

    public static TextBlock T(string text, double size, bool sub = false, FontWeight? weight = null, bool wrap = false)
    {
        var t = Ui.Text(text, size, sub ? Sub : Fg, weight, wrap);
        return t;
    }

    /// <summary>A rounded translucent card with a small caps header ("UV INDEX").</summary>
    public static Border Card(string header, UIElement content, string? glyph = null)
    {
        var s = new StackPanel();
        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        if (glyph is not null)
        {
            var i = Ui.Icon(glyph, 12, Sub);
            i.Margin = new Thickness(0, 0, 6, 0);
            head.Children.Add(i);
        }
        head.Children.Add(T(header.ToUpperInvariant(), 12, sub: true, weight: FontWeights.SemiBold));
        s.Children.Add(head);
        s.Children.Add(content);
        var b = new Border { Background = CardFill, BorderBrush = CardLine, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(20), Padding = new Thickness(16, 12, 16, 14), Margin = new Thickness(6), Child = s, Tag = CardTag };
        AutomationProperties.SetName(b, header);
        return b;
    }

    /// <summary>A small square card: big value, a line under it, and an optional drawing.</summary>
    public static Border Tile(string header, string value, string? detail, string? glyph = null, UIElement? drawing = null, string? note = null)
    {
        var s = new StackPanel();
        s.Children.Add(T(value, 30, weight: FontWeights.SemiBold));
        if (detail is not null) s.Children.Add(T(detail, 15, weight: FontWeights.SemiBold));
        if (drawing is not null) { if (drawing is FrameworkElement fe) fe.Margin = new Thickness(0, 10, 0, 6); s.Children.Add(drawing); }
        if (note is { Length: > 0 }) { var n = T(note, 13, sub: false, wrap: true); n.Margin = new Thickness(0, 6, 0, 0); s.Children.Add(n); }
        var card = Card(header, s, glyph);
        card.MinHeight = 170;
        AutomationProperties.SetName(card, $"{header}: {value}{(detail is null ? "" : ", " + detail)}{(note is null ? "" : ". " + note)}");
        return card;
    }

    static Color Lerp(Color a, Color b, double t) => Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    /// <summary>Colour for a temperature in °C (purple cold … red hot), like iOS's range bars.</summary>
    public static Color TempColor(double c)
    {
        (double t, uint rgb)[] stops = { (-15, 0x8E7CFF), (0, 0x5AC8FA), (10, 0x34C759), (20, 0xFFD60A), (28, 0xFF9F0A), (38, 0xFF453A) };
        static Color C(uint rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        if (!double.IsFinite(c)) return C(0x8E8E93);
        if (c <= stops[0].t) return C(stops[0].rgb);
        for (int i = 1; i < stops.Length; i++)
            if (c <= stops[i].t) return Lerp(C(stops[i - 1].rgb), C(stops[i].rgb), (c - stops[i - 1].t) / (stops[i].t - stops[i - 1].t));
        return C(stops[^1].rgb);
    }

    /// <summary>A day's low–high bar within the 10-day range, with a dot for "now" on today's row.</summary>
    public static FrameworkElement RangeBar(double lo, double hi, double min, double max, double? now)
    {
        var g = new Grid { Height = 6, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 12, 0) };
        g.Children.Add(new Border { Background = Track, CornerRadius = new CornerRadius(3) });
        if (!double.IsFinite(lo) || !double.IsFinite(hi) || max - min < 0.1) return g;
        var fill = new Border
        {
            CornerRadius = new CornerRadius(3),
            Background = new LinearGradientBrush(TempColor(lo), TempColor(hi), 0),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        g.Children.Add(fill);
        Ellipse? dot = now is { } n && double.IsFinite(n) ? new Ellipse { Width = 8, Height = 8, Fill = Brushes.White, Stroke = new SolidColorBrush(Color.FromArgb(0x80, 0, 0, 0)), StrokeThickness = 1.2, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, -1, 0, -1) } : null;
        if (dot is not null) g.Children.Add(dot);
        g.SizeChanged += (_, e) =>
        {
            double w = e.NewSize.Width;
            double x0 = (lo - min) / (max - min) * w, x1 = (hi - min) / (max - min) * w;
            fill.Margin = new Thickness(x0, 0, 0, 0);
            fill.Width = Math.Max(6, x1 - x0);
            if (dot is not null && now is { } nn) dot.Margin = new Thickness(Math.Clamp((nn - min) / (max - min) * w - 4, 0, Math.Max(0, w - 8)), -1, 0, -1);
        };
        return g;
    }

    /// <summary>A coloured scale (green→purple) with a marker at <paramref name="fraction"/>.</summary>
    public static FrameworkElement Scale(double fraction, params uint[] colors)
    {
        var g = new Grid { Height = 6 };
        var stops = new GradientStopCollection();
        for (int i = 0; i < colors.Length; i++) stops.Add(new GradientStop(Color.FromRgb((byte)(colors[i] >> 16), (byte)(colors[i] >> 8), (byte)colors[i]), i / (double)Math.Max(1, colors.Length - 1)));
        g.Children.Add(new Border { CornerRadius = new CornerRadius(3), Background = new LinearGradientBrush(stops, 0) });
        if (double.IsFinite(fraction))
        {
            var dot = new Ellipse { Width = 10, Height = 10, Fill = Brushes.White, Stroke = new SolidColorBrush(Color.FromArgb(0x90, 0, 0, 0)), StrokeThickness = 1.5, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, -2, 0, -2) };
            g.Children.Add(dot);
            g.SizeChanged += (_, e) => dot.Margin = new Thickness(Math.Clamp(fraction, 0, 1) * Math.Max(0, e.NewSize.Width - 10), -2, 0, -2);
        }
        return g;
    }

    /// <summary>The sun's path today: an arc from sunrise to sunset above the horizon, with a dot where the sun is.</summary>
    public static FrameworkElement SunArc(DateTime? rise, DateTime? set, DateTime now)
    {
        const double W = 160, H = 54, Horizon = H * 0.72, Left = W * 0.12, Right = W * 0.88;
        var c = new Canvas { Width = W, Height = H, HorizontalAlignment = HorizontalAlignment.Left };
        // t = 0 at sunrise, 1 at sunset; the curve dips below the horizon on both sides.
        static double Y(double t) => Horizon - Math.Sin(t * Math.PI) * H * 0.62;
        double X(double t) => Left + t * (Right - Left);
        var pts = new PointCollection();
        for (int i = 0; i <= 40; i++) { double t = -0.14 + i / 40.0 * 1.28; pts.Add(new Point(X(t), Y(t))); }
        c.Children.Add(new Polyline { Points = pts, Stroke = Track, StrokeThickness = 2 });
        c.Children.Add(new Line { X1 = 0, X2 = W, Y1 = Horizon, Y2 = Horizon, Stroke = Sub, StrokeThickness = 1, Opacity = 0.7 });
        if (rise is { } r && set is { } s && s > r)
        {
            double t = Math.Clamp((now - r).TotalMinutes / (s - r).TotalMinutes, -0.14, 1.14);
            bool up = t is >= 0 and <= 1;
            var dot = new Ellipse { Width = 10, Height = 10, Fill = up ? new SolidColorBrush(Color.FromRgb(0xFF, 0xD6, 0x0A)) : Brushes.White, Opacity = up ? 1 : 0.6 };
            Canvas.SetLeft(dot, X(t) - 5);
            Canvas.SetTop(dot, Y(t) - 5);
            c.Children.Add(dot);
        }
        return c;
    }

    /// <summary>A compass ring with an arrow showing where the wind blows to.</summary>
    public static FrameworkElement Compass(double fromDegrees, string speed)
    {
        var g = new Grid { Width = 104, Height = 104, HorizontalAlignment = HorizontalAlignment.Center };
        g.Children.Add(new Ellipse { Stroke = Track, StrokeThickness = 2 });
        foreach (var (label, angle) in new[] { ("N", 0.0), ("E", 90.0), ("S", 180.0), ("W", 270.0) })
        {
            var t = T(label, 11, sub: true, weight: FontWeights.SemiBold);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            t.VerticalAlignment = VerticalAlignment.Center;
            double rad = angle * Math.PI / 180;
            t.RenderTransform = new TranslateTransform(Math.Sin(rad) * 40, -Math.Cos(rad) * 40);
            g.Children.Add(t);
        }
        if (double.IsFinite(fromDegrees))
        {
            var arrow = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M 52,10 L 58,24 L 53.5,22 L 53.5,94 L 50.5,94 L 50.5,22 L 46,24 Z"),
                Fill = Brushes.White, Width = 104, Height = 104, Stretch = Stretch.None,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = new RotateTransform(fromDegrees + 180),
            };
            g.Children.Add(arrow);
        }
        var center = new Border { Width = 46, Height = 46, CornerRadius = new CornerRadius(23), Background = new SolidColorBrush(Color.FromArgb(0x60, 0x10, 0x18, 0x28)), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var st = T(speed, 12, weight: FontWeights.SemiBold);
        st.HorizontalAlignment = HorizontalAlignment.Center;
        st.TextAlignment = TextAlignment.Center;
        st.TextWrapping = TextWrapping.Wrap;
        center.Child = st;
        g.Children.Add(center);
        return g;
    }
}

/// <summary>
/// A small precipitation radar picture for the page: map tiles (OpenStreetMap data, CARTO style) under RainViewer's
/// latest radar frame, drawn in WPF so it scrolls with the page. Tapping it opens the animated map.
/// </summary>
static class RadarPreview
{
    static readonly HttpClient Http = CreateHttp();
    static readonly Dictionary<string, BitmapSource?> Tiles = new();
    static (DateTime at, string host, string path)? _latest;

    static HttpClient CreateHttp()
    {
        var h = new HttpClient(new SocketsHttpHandler { AutomaticDecompression = System.Net.DecompressionMethods.All, PooledConnectionLifetime = TimeSpan.FromMinutes(5) }) { Timeout = TimeSpan.FromSeconds(15) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("Arctolite-Weather/1.0");
        return h;
    }

    public const string Attribution = "Map data © OpenStreetMap contributors, © CARTO · Radar © RainViewer";

    /// <summary>The newest radar frame (cached for five minutes).</summary>
    public static async Task<(string host, string path)?> Latest()
    {
        if (_latest is { } l && (DateTime.UtcNow - l.at).TotalMinutes < 5) return (l.host, l.path);
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(await WeatherService.GetTextAsync("https://api.rainviewer.com/public/weather-maps.json"));
            var r = doc.RootElement;
            var host = r.GetProperty("host").GetString() ?? "https://tilecache.rainviewer.com";
            var past = r.GetProperty("radar").GetProperty("past");
            if (past.GetArrayLength() == 0) return null;
            var path = past[past.GetArrayLength() - 1].GetProperty("path").GetString() ?? "";
            _latest = (DateTime.UtcNow, host, path);
            return (host, path);
        }
        catch (Exception ex) { Log.Info("Radar frames: " + ex.Message); return null; }
    }

    /// <summary>The RainViewer frame list as JSON (for the full map).</summary>
    public static Task<string> FramesJson() => WeatherService.GetTextAsync("https://api.rainviewer.com/public/weather-maps.json");

    static async Task<BitmapSource?> Tile(string url)
    {
        lock (Tiles) if (Tiles.TryGetValue(url, out var hit)) return hit;
        BitmapSource? bmp = null;
        try
        {
            var bytes = await Http.GetByteArrayAsync(url);
            bmp = await Task.Run(() =>
            {
                var b = new BitmapImage();
                b.BeginInit();
                b.CacheOption = BitmapCacheOption.OnLoad;
                b.StreamSource = new MemoryStream(bytes);
                b.EndInit();
                b.Freeze();
                return (BitmapSource)b;
            });
        }
        catch (Exception ex) { Log.Info("Map tile: " + ex.Message); }
        if (bmp is not null) lock (Tiles) { if (Tiles.Count > 400) Tiles.Clear(); Tiles[url] = bmp; } // failures are tried again next time
        return bmp;
    }

    /// <summary>A map picture centred on the place, <paramref name="height"/> tall, filling its width.</summary>
    public static FrameworkElement Create(double lat, double lon, double height, bool dark)
    {
        const int Z = 6; // RainViewer's free tiles go up to zoom 7
        var host = new Grid { Height = height, ClipToBounds = true, Background = new SolidColorBrush(Color.FromArgb(0x30, 0, 0, 0)) };
        var canvas = new Canvas();
        host.Children.Add(canvas);
        var pin = new Ellipse { Width = 14, Height = 14, Fill = Brushes.White, Stroke = new SolidColorBrush(Color.FromRgb(0x0A, 0x84, 0xFF)), StrokeThickness = 4, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        host.Children.Add(pin);
        double n = Math.Pow(2, Z);
        double fx = (lon + 180) / 360 * n;
        double latRad = lat * Math.PI / 180;
        double fy = (1 - Math.Log(Math.Tan(latRad) + 1 / Math.Cos(latRad)) / Math.PI) / 2 * n;
        int cx = (int)Math.Floor(fx), cy = (int)Math.Floor(fy);
        var images = new List<(Image img, int dx, int dy)>();
        var radar = new List<(Image img, int dx, int dy)>();
        for (int dy = -2; dy <= 2; dy++)
            for (int dx = -3; dx <= 3; dx++)
            {
                var img = new Image { Width = 256, Height = 256, Stretch = Stretch.Fill };
                var rimg = new Image { Width = 256, Height = 256, Stretch = Stretch.Fill, Opacity = 0.85 };
                canvas.Children.Add(img);
                images.Add((img, dx, dy));
                radar.Add((rimg, dx, dy));
            }
        foreach (var r in radar) canvas.Children.Add(r.img);
        void Place(double w, double h)
        {
            // The place sits in the middle: tile (cx, cy) starts at centre minus the fraction.
            double ox = w / 2 - (fx - cx) * 256, oy = h / 2 - (fy - cy) * 256;
            foreach (var (img, dx, dy) in images.Concat(radar)) { Canvas.SetLeft(img, ox + dx * 256); Canvas.SetTop(img, oy + dy * 256); }
        }
        host.SizeChanged += (_, e) => Place(e.NewSize.Width, e.NewSize.Height);
        string style = dark ? "dark_all" : "rastertiles/voyager";
        foreach (var (img, dx, dy) in images)
        {
            int tx = (int)((cx + dx) % n + n) % (int)n, ty = cy + dy;
            if (ty < 0 || ty >= n) continue;
            string sub = "abcd"[(tx + ty) & 3].ToString();
            _ = Fill(img, $"https://{sub}.basemaps.cartocdn.com/{style}/{Z}/{tx}/{ty}.png");
        }
        _ = LoadRadar();
        async Task LoadRadar()
        {
            var latest = await Latest();
            if (latest is not { } l) return;
            foreach (var (img, dx, dy) in radar)
            {
                int tx = (int)((cx + dx) % n + n) % (int)n, ty = cy + dy;
                if (ty < 0 || ty >= n) continue;
                _ = Fill(img, $"{l.host}{l.path}/256/{Z}/{tx}/{ty}/2/1_1.png");
            }
        }
        return host;
    }

    static async Task Fill(Image img, string url)
    {
        var bmp = await Tile(url);
        if (bmp is not null) img.Source = bmp;
    }
}
