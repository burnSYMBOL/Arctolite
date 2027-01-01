using Arctolite.Services;

namespace Arctolite.UI.Apps.Music;

/// <summary>Building blocks shared by the apps: taps, a segmented control, pills, a list that only builds what's on screen, cached pictures.</summary>
public static class Kit
{
    /// <summary>A click runs <paramref name="tap"/>; a right-click runs <paramref name="hold"/>. Enter and Space work too. The control gets a hover colour when it's a Border and <paramref name="pressed"/> is given.</summary>
    public static void Pressable(Control e, Action tap, Action? hold = null, IBrush? pressed = null)
    {
        e.Cursor = Cursors.Hand; e.Focusable = true; IBrush? rest = null; bool over = false; Point? down = null;
        if (e is Border b && pressed is not null) { e.PointerEntered += (_, _) => { if (!over) { over = true; rest = b.Background; b.Background = pressed; } }; e.PointerExited += (_, _) => { if (over) { over = false; if (ReferenceEquals(b.Background, pressed)) b.Background = rest; } }; }
        e.PointerPressed += (_, a) => { if (a.GetCurrentPoint(e).Properties.IsLeftButtonPressed) down = a.GetPosition(e); };
        e.PointerReleased += (_, a) =>
        {
            if (a.Handled) { down = null; return; } var p = a.GetPosition(e);
            if (a.InitialPressMouseButton == MouseButton.Right && hold is not null) { a.Handled = true; hold(); return; }
            if (a.InitialPressMouseButton != MouseButton.Left || down is not { } d) return; down = null; if (Math.Abs(p.X - d.X) > 10 || Math.Abs(p.Y - d.Y) > 10) return; a.Handled = true; if (hold is not null && a.KeyModifiers.HasFlag(KeyModifiers.Control)) hold(); else tap();
        };
        e.KeyDown += (_, a) => { if (a.Handled || a.Source != e) return; if (a.Key is Key.Enter or Key.Space) { a.Handled = true; tap(); } else if (hold is not null && (a.Key == Key.Apps || a.Key == Key.F10 && a.KeyModifiers == KeyModifiers.Shift)) { a.Handled = true; hold(); } };
    }
    public static Border Segmented(AppPalette p, IReadOnlyList<string> options, int selected, Action<int> changed, double height = 32)
    {
        var row = new UniformGrid { Rows = 1 }; var pills = new List<Border>();
        void Paint(int s) { for (int i = 0; i < pills.Count; i++) { bool on = i == s; pills[i].Background = on ? p.IsLight ? Brushes.White : new SolidColorBrush(Color.FromArgb(0x55, 0x80, 0x80, 0x88)) : Brushes.Transparent; ((TextBlock)pills[i].Child!).FontWeight = on ? FontWeight.SemiBold : FontWeight.Normal; AutomationProperties.SetItemStatus(pills[i], on ? "Selected" : ""); } }
        for (int i = 0; i < options.Count; i++) { int n = i; var t = Ui.Text(options[i], 13, p.Text); t.HorizontalAlignment = HorizontalAlignment.Center; var pill = new Border { CornerRadius = new CornerRadius((height - 6) / 2), Child = t, Margin = new Thickness(2), Padding = new Thickness(10, 0) }; AutomationProperties.SetName(pill, options[i]); Pressable(pill, () => { Paint(n); changed(n); }); pills.Add(pill); row.Children.Add(pill); }
        Paint(selected); return new Border { Child = row, Height = height, CornerRadius = new CornerRadius(height / 2), Padding = new Thickness(1), Background = new SolidColorBrush(p.IsLight ? Color.FromArgb(0x18, 0, 0, 0) : Color.FromArgb(0x30, 0x76, 0x76, 0x80)) };
    }
    public static GlassButton Pill(AppPalette p, string glyph, string text, Color accent, Action click, bool filled = false, IBrush? onAccent = null)
    {
        bool shared = accent == Skin.Accent; IBrush fg = filled ? onAccent ?? (shared ? Skin.OnAccent : Brushes.White) : shared ? p.AccentInk : new SolidColorBrush(accent); var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; row.Children.Add(Ui.Icon(glyph, 13, fg)); var l = Ui.Text(text, 14, fg, FontWeight.SemiBold); l.Margin = new Thickness(7, 0, 0, 0); row.Children.Add(l);
        var b = new GlassButton(null, accent: filled && shared) { Child = row, Height = 38, MinWidth = 116, CornerRadius = new CornerRadius(12), Padding = new Thickness(16, 0) }; b.SetRest(filled ? shared ? Skin.AccentBrush : new SolidColorBrush(accent) : p.Card); AutomationProperties.SetName(b, text); b.Click += click; return b;
    }
    public static void NoBounce(ScrollViewer sv) { }
    public static ScrollViewer Scroller(Control content) => new() { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    public static Border ArtBox(AppPalette p, double radius, string glyph, double glyphSize) { var g = new Grid(); var i = Ui.Icon(glyph, glyphSize, p.SubText); i.Opacity = 0.7; g.Children.Add(i); return new Border { CornerRadius = new CornerRadius(radius), ClipToBounds = true, Child = g, Background = new SolidColorBrush(p.IsLight ? Color.FromRgb(0xE3, 0xE3, 0xE8) : Color.FromRgb(0x2C, 0x2C, 0x30)) }; }
    public static async void SetArt(Border box, string? path, int px, byte[]? bytes = null) { var img = path is null && bytes is null ? null : await Images.LoadAsync(path, px, bytes); if (img is null) return; var i = new Image { Source = img, Stretch = Stretch.UniformToFill }; RenderOptions2.HighQuality(i); if (box.Child is Grid g) { g.Children.Clear(); g.Children.Add(i); } else box.Child = i; }
}

/// <summary>Decodes pictures off the UI thread at the size they're shown and keeps recent ones.</summary>
public static class Images
{
    static readonly Dictionary<string, Bitmap> Cache = new(); static readonly LinkedList<string> Order = new(); const int Max = 400;
    public static async Task<Bitmap?> LoadAsync(string? path, int px, byte[]? bytes = null)
    {
        var key = (path ?? "bytes:" + (bytes is null ? "" : Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes), 0, 16))) + "|" + px; if (Cache.TryGetValue(key, out var hit)) return hit;
        var b = await Task.Run(() => bytes is not null ? Ui.Decode(bytes, px) : Ui.Decode(path!, px)); if (b is null) return null; if (Cache.TryAdd(key, b)) Order.AddLast(key); while (Order.Count > Max) { Cache.Remove(Order.First!.Value); Order.RemoveFirst(); } return b;
    }
    /// <summary>A picture's main colour (colourful pixels count more), for backgrounds behind artwork.</summary>
    public static Color MainColor(Bitmap src)
    {
        try
        {
            using var s = src.CreateScaledBitmap(new PixelSize(24, 24)); var px = new byte[24 * 24 * 4]; unsafe { fixed (byte* p = px) s.CopyPixels(new PixelRect(0, 0, 24, 24), (nint)p, px.Length, 24 * 4); } bool rgba = s.Format == Avalonia.Platform.PixelFormat.Rgba8888; double r = 0, g = 0, b = 0, n = 0;
            for (int i = 0; i < px.Length; i += 4) { double x = px[i], y = px[i + 1], z = px[i + 2]; if (rgba) (x, z) = (z, x); double w = 0.2 + (Math.Max(x, Math.Max(y, z)) - Math.Min(x, Math.Min(y, z))) / 255; b += x * w; g += y * w; r += z * w; n += w; } return Color.FromRgb((byte)(r / n), (byte)(g / n), (byte)(b / n));
        }
        catch (Exception e) when (e is InvalidOperationException or NotSupportedException or ArgumentException) { return Color.FromRgb(0x30, 0x30, 0x38); }
    }
}

/// <summary>A list or grid that only builds the rows on screen, so a library of 20,000 songs scrolls smoothly.</summary>
public sealed class VirtualGrid : ScrollViewer
{
    protected override Type StyleKeyOverride => typeof(ScrollViewer);
    readonly Canvas _canvas = new() { VerticalAlignment = VerticalAlignment.Top }; readonly Dictionary<int, Control> _live = new(); Control? _header; int _count, _cols = 1; Func<int, Control> _build = _ => new Border(); Func<double, double> _height = _ => 48; double _minWidth, _gap, _cellW, _rowH, _headerH;
    public Thickness Pad { get; set; } = new(24, 4, 24, 130);
    public VirtualGrid() { Content = _canvas; VerticalScrollBarVisibility = ScrollBarVisibility.Auto; HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled; Background = Brushes.Transparent; SizeChanged += (_, _) => Relayout(); ScrollChanged += (_, _) => Realize(); }
    public Control? Header { get => _header; set { if (_header is not null) { _canvas.Children.Remove(_header); _header.SizeChanged -= Sized; } _header = value; if (value is not null) { _canvas.Children.Add(value); value.SizeChanged += Sized; } Relayout(); } }
    void Sized(object? s, SizeChangedEventArgs e) { if (Math.Abs(e.NewSize.Height - _headerH) > 0.5) Relayout(); }
    public void Set(int count, Func<int, Control> build, Func<double, double> height, double minWidth = 0, double gap = 0) { _count = count; _build = build; _height = height; _minWidth = minWidth; _gap = gap; Clear(); Relayout(); }
    public void Refresh() { Clear(); Realize(); }
    void Clear() { foreach (var e in _live.Values.Concat(_heads.Values)) _canvas.Children.Remove(e); _live.Clear(); _heads.Clear(); }
    IReadOnlyList<int> _starts = []; Func<int, Control>? _head; double _headH; double[] _tops = []; readonly Dictionary<int, Control> _heads = [];
    /// <summary>Groups with a line above each: where each starts (the first at 0), what is built above it, and how high that is. Set before <see cref="Set"/>; none: as always.</summary>
    public void Groups(IReadOnlyList<int> starts, Func<int, Control>? head = null, double high = 0) { _starts = _across ? [] : starts; _head = head; _headH = high; }
    double Step => _rowH + (_cols > 1 ? _gap : 0); int End(int g) => g + 1 < _starts.Count ? _starts[g + 1] : _count; int Rows(int g) => (End(g) - _starts[g] + _cols - 1) / _cols;
    int GroupAt(int i) { int lo = 0, hi = _starts.Count - 1; while (lo < hi) { int m = (lo + hi + 1) / 2; if (_starts[m] <= i) lo = m; else hi = m - 1; } return lo; }
    /// <summary>What is right below (1) or above (−1) something, across groups; −1 or the count when there is nothing.</summary>
    public int Beside(int i, int by)
    {
        if (_starts.Count == 0) { int to = i + by * _cols; return by > 0 && to >= _count && i / _cols < (_count - 1) / _cols ? _count - 1 : to < 0 ? -1 : Math.Min(to, _count); } int g = GroupAt(i), k = i - _starts[g], n = End(g) - _starts[g];
        if (by > 0) { if (k + _cols < n) return i + _cols; if (k / _cols < (n - 1) / _cols) return End(g) - 1; return g + 1 < _starts.Count ? Math.Min(_starts[g + 1] + k % _cols, End(g + 1) - 1) : _count; }
        if (k >= _cols) return i - _cols; if (g == 0) return -1; int m = End(g - 1) - _starts[g - 1]; return _starts[g - 1] + Math.Min((m - 1) / _cols * _cols + k % _cols, m - 1);
    }
    bool _across;
    /// <summary>One row that goes on to the right (a strip of pictures): each as wide as the least width, as high as there is room.</summary>
    public bool Across { get => _across; set { _across = value; VerticalScrollBarVisibility = value ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto; HorizontalScrollBarVisibility = value ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled; if (value) AddHandler(PointerWheelChangedEvent, (_, e) => { if (Math.Abs(e.Delta.Y) > Math.Abs(e.Delta.X)) { e.Handled = true; Offset = new Vector(Math.Clamp(Offset.X - e.Delta.Y * 60, 0, Math.Max(0, Extent.Width - Viewport.Width)), 0); } }, Avalonia.Interactivity.RoutingStrategies.Tunnel); Relayout(); } }
    void Relayout()
    {
        if (_across) { double high = Bounds.Height - Pad.Top - Pad.Bottom; if (high <= 0) return; if (Math.Abs(high - _rowH) > 0.5) Clear(); _cellW = _minWidth; _rowH = high; _canvas.Height = Bounds.Height; _canvas.Width = Pad.Left + _count * (_cellW + _gap) + Pad.Right; Realize(); return; }
        double w = Bounds.Width; if (w <= 0) return; double avail = Math.Max(50, w - Pad.Left - Pad.Right); int cols = _minWidth <= 0 ? 1 : Math.Max(1, (int)((avail + _gap) / (_minWidth + _gap))); double cw = cols == 1 ? avail : (avail - _gap * (cols - 1)) / cols, rh = _height(cw); if (cols != _cols || Math.Abs(cw - _cellW) > 0.5 || Math.Abs(rh - _rowH) > 0.5) Clear(); _cols = cols; _cellW = cw; _rowH = rh;
        if (_header is not null) { _header.Width = avail; _header.Measure(new Size(avail, double.PositiveInfinity)); _headerH = _header.DesiredSize.Height; Canvas.SetLeft(_header, Pad.Left); Canvas.SetTop(_header, Pad.Top); } else _headerH = 0; int rows = (_count + _cols - 1) / _cols; if (_starts.Count > 0) { _tops = new double[_starts.Count]; double y = Pad.Top + _headerH; for (int g = 0; g < _tops.Length; g++) { _tops[g] = y; y += _headH + Rows(g) * Step; } _canvas.Width = w; _canvas.Height = y + Pad.Bottom; Realize(); return; } _canvas.Width = w; _canvas.Height = Pad.Top + _headerH + rows * (_rowH + (_cols > 1 ? _gap : 0)) + Pad.Bottom; Realize();
    }
    void Realize()
    {
        if (_rowH <= 0 || Bounds.Width <= 0) return;
        if (_across)
        {
            double wide = _cellW + _gap; if (wide <= 0) return; int a = Math.Max(0, (int)((Offset.X - Pad.Left) / wide) - 2), z = Math.Min(_count - 1, (int)((Offset.X + Bounds.Width) / wide) + 2); foreach (var k in _live.Keys.Where(k => k < a || k > z).ToList()) { _canvas.Children.Remove(_live[k]); _live.Remove(k); }
            for (int i = a; i <= z; i++) { if (_live.ContainsKey(i)) continue; var c = _build(i); c.Width = _cellW; c.Height = _rowH; Canvas.SetLeft(c, Pad.Left + i * wide); Canvas.SetTop(c, Pad.Top); _canvas.Children.Add(c); _live[i] = c; } return;
        }
        if (_starts.Count > 0)
        {
            double from = Offset.Y - 2 * Step, to = Offset.Y + Math.Max(Viewport.Height, Bounds.Height) + 2 * Step; int g0 = Array.BinarySearch(_tops, from); if (g0 < 0) g0 = Math.Max(0, ~g0 - 1); var want = new HashSet<int>(); int gs = g0;
            for (; gs < _tops.Length && _tops[gs] < to; gs++) { double y = _tops[gs] + _headH; int a = Math.Max(0, (int)((from - y) / Step)) * _cols, z = Math.Min(End(gs) - _starts[gs], ((int)Math.Max(0, (to - y) / Step) + 1) * _cols); for (int k = a; k < z; k++) want.Add(_starts[gs] + k); }
            foreach (var k in _live.Keys.Where(k => !want.Contains(k)).ToList()) { _canvas.Children.Remove(_live[k]); _live.Remove(k); } foreach (var k in _heads.Keys.Where(k => k < g0 || k >= gs).ToList()) { _canvas.Children.Remove(_heads[k]); _heads.Remove(k); }
            for (int g = g0; g < gs; g++) if (!_heads.ContainsKey(g) && _head is not null) { var h = _head(g); h.Width = Math.Max(50, Bounds.Width - Pad.Left - Pad.Right); h.Height = _headH; Canvas.SetLeft(h, Pad.Left); Canvas.SetTop(h, _tops[g]); _canvas.Children.Add(h); _heads[g] = h; }
            foreach (var i in want) { if (_live.ContainsKey(i)) continue; Control c; try { c = _build(i); } catch (Exception e) { Log.Warn("List row: " + e.Message); continue; } c.Width = _cellW; c.Height = _rowH; Canvas.SetLeft(c, Pad.Left + (i - _starts[GroupAt(i)]) % _cols * (_cellW + _gap)); Canvas.SetTop(c, RowTop(i)); _canvas.Children.Add(c); _live[i] = c; } return;
        } double step = _rowH + (_cols > 1 ? _gap : 0), top = Pad.Top + _headerH; int first = Math.Max(0, (int)((Offset.Y - top) / step) - 2) * _cols, last = Math.Min(_count - 1, ((int)((Offset.Y + Math.Max(Viewport.Height, Bounds.Height) - top) / step) + 3) * _cols - 1);
        foreach (var k in _live.Keys.Where(k => k < first || k > last).ToList()) { _canvas.Children.Remove(_live[k]); _live.Remove(k); }
        for (int i = first; i <= last; i++) { if (_live.ContainsKey(i)) continue; Control c; try { c = _build(i); } catch (Exception e) { Log.Warn("List row: " + e.Message); continue; } c.Width = _cellW; c.Height = _rowH; Canvas.SetLeft(c, Pad.Left + i % _cols * (_cellW + _gap)); Canvas.SetTop(c, top + i / _cols * step); _canvas.Children.Add(c); _live[i] = c; }
    }
    /// <summary>The first item that isn't scrolled past completely, and showing one at the top (<paramref name="by"/>: this much of it scrolled away).</summary>
    public int TopIndex => _rowH <= 0 ? 0 : Math.Clamp((int)((Offset.Y - Pad.Top - _headerH) / (_rowH + (_cols > 1 ? _gap : 0))) * _cols, 0, Math.Max(0, _count - 1));
    /// <summary>How many stand side by side now.</summary>
    public int Columns => _cols;
    public double RowTop(int index) => _starts.Count > 0 && _tops.Length == _starts.Count ? GroupAt(index) is var g ? _tops[g] + _headH + (index - _starts[g]) / _cols * Step : 0 : Pad.Top + _headerH + index / Math.Max(1, _cols) * (_rowH + (_cols > 1 ? _gap : 0));
    public void ScrollToRow(int index, double by = 0) { if (_rowH > 0) Offset = new Vector(Offset.X, Math.Clamp(RowTop(index) + by, 0, Math.Max(0, _canvas.Height - Viewport.Height))); }
    public void ScrollToItem(int index) { if (_rowH <= 0) return; if (_across) { double x = Pad.Left + index * (_cellW + _gap); if (x < Offset.X + 8 || x + _cellW > Offset.X + Viewport.Width - 8) Offset = new Vector(Math.Clamp(x + _cellW / 2 - Viewport.Width / 2, 0, Math.Max(0, _canvas.Width - Viewport.Width)), 0); return; } this.ScrollToVerticalOffset(RowTop(index) - Viewport.Height / 3); }
    /// <summary>How high a row is, with the gap below it.</summary>
    public double RowStep => Step;
}
