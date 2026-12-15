using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Music;

/// <summary>Segoe Fluent Icons used by Arctolite Music, Reader and Camera.</summary>
public static class G
{
    public const string Play = "\uE768", Pause = "\uE769", Next = "\uE893", Prev = "\uE892", Shuffle = "\uE8B1", Repeat = "\uE8EE", RepeatOne = "\uE8ED",
        Volume = "\uE767", Mute = "\uE74F", VolumeLow = "\uE993", Note = "\uE8D6", Album = "\uE93C", Artist = "\uE77B", List = "\uE8FD", Lyrics = "\uE8BD",
        Down = "\uE70D", Up = "\uE70E", More = "\uE712", Add = "\uE710", Search = "\uE721", Settings = "\uE713", Folder = "\uE8B7", Refresh = "\uE72C",
        Delete = "\uE74D", Tag = "\uE8EC", MoveUp = "\uE74A", MoveDown = "\uE74B", Import = "\uE8B5", Share = "\uE72D", Save = "\uE74E", Back = "\uE72B",
        Library = "\uE8F1", Open = "\uE8E5", Rename = "\uE8AC", Queue = "\uE90B", Close = "\uE711", Clock = "\uE823", Camera = "\uE722", Video = "\uE714",
        Flash = "\uE945", FlashOff = "\uEA1F", SwitchCam = "\uE89E", Grid = "\uE80A", Qr = "\uED14", Copy = "\uE8C8", Link = "\uE71B", Globe = "\uE774",
        Book = "\uE82D", Bookmark = "\uE8A4", Bookmarks = "\uE8A4", FontSize = "\uE8E9", ZoomIn = "\uE8A3", ZoomOut = "\uE71F", Page = "\uE7C3",
        Brightness = "\uE706", Text = "\uE8D2", Info = "\uE946", Check = "\uE73E", Fit = "\uE9A6", Scroll = "\uE8CB", Mirror = "\uE8AB", Stop = "\uE71A",
        Contents = "\uE14C", Picture = "\uE91B";
}

/// <summary>
/// Small building blocks shared by Arctolite Music, Reader and Camera: tap and long-press handling, a segmented
/// control in the app's colours, a virtualized grid/list for big libraries and a cached picture loader.
/// </summary>
public static class Kit
{
    /// <summary>
    /// Makes an element tappable: a click or tap runs <paramref name="tap"/> (not when the finger moved to scroll);
    /// right-click, a long press (half a second) or the context-menu key runs <paramref name="hold"/>. Enter and
    /// Space tap when it has keyboard focus.
    /// </summary>
    public static void Pressable(FrameworkElement e, Action tap, Action? hold = null, Brush? pressed = null)
    {
        Point down = default;
        bool armed = false, held = false;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(520) };
        Brush? rest = null;
        void SetPressed(bool on)
        {
            if (e is not Border b || pressed is null) return;
            if (on) { rest = b.Background; b.Background = pressed; }
            else if (rest is not null) { b.Background = rest; rest = null; }
        }
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (!armed || hold is null) return;
            armed = false;
            held = true;
            SetPressed(false);
            hold();
        };
        e.Cursor = Cursors.Hand;
        e.Focusable = true;
        e.FocusVisualStyle = null;
        e.PreviewMouseLeftButtonDown += (_, a) =>
        {
            down = a.GetPosition(e);
            armed = true;
            held = false;
            SetPressed(true);
            timer.Stop();
            if (hold is not null) timer.Start();
        };
        e.PreviewMouseMove += (_, a) =>
        {
            if (!armed) return;
            var p = a.GetPosition(e);
            if (Math.Abs(p.X - down.X) > 10 || Math.Abs(p.Y - down.Y) > 10) { armed = false; timer.Stop(); SetPressed(false); }
        };
        e.MouseLeave += (_, _) => { if (armed && Mouse.LeftButton != MouseButtonState.Pressed) { armed = false; timer.Stop(); } SetPressed(false); };
        // A child button may handle the release itself: the long-press must not fire afterwards.
        e.PreviewMouseLeftButtonUp += (_, _) => timer.Stop();
        e.MouseLeftButtonUp += (_, a) =>
        {
            timer.Stop();
            SetPressed(false);
            if (held) { held = false; a.Handled = true; return; }
            if (!armed) return;
            armed = false;
            a.Handled = true;
            tap();
        };
        e.PreviewTouchMove += (_, a) =>
        {
            if (!armed) return;
            var p = a.GetTouchPoint(e).Position;
            if (Math.Abs(p.X - down.X) > 12 || Math.Abs(p.Y - down.Y) > 12) { armed = false; timer.Stop(); SetPressed(false); }
        };
        if (hold is not null)
        {
            e.MouseRightButtonUp += (_, a) => { a.Handled = true; armed = false; timer.Stop(); hold(); };
        }
        e.KeyDown += (_, a) =>
        {
            if (a.Key is Key.Enter or Key.Space) { a.Handled = true; tap(); }
            else if (hold is not null && (a.Key == Key.Apps || (a.Key == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift))) { a.Handled = true; hold(); }
        };
    }

    /// <summary>An iOS segmented control in the app's colours (Albums · Artists · Songs …).</summary>
    public static Border Segmented(AppPalette p, IReadOnlyList<string> options, int selected, Action<int> changed, double height = 40)
    {
        var row = new UniformGrid { Rows = 1 };
        var pills = new List<Border>();
        void Paint(int sel)
        {
            for (int i = 0; i < pills.Count; i++)
            {
                bool on = i == sel;
                pills[i].Background = on ? (p.IsLight ? Brushes.White : new SolidColorBrush(Color.FromArgb(0x55, 0x80, 0x80, 0x88))) : Brushes.Transparent;
                ((TextBlock)pills[i].Child).FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
                AutomationProperties.SetItemStatus(pills[i], on ? "Selected" : "");
            }
        }
        for (int i = 0; i < options.Count; i++)
        {
            int idx = i;
            var t = Ui.Text(options[i], 14, p.Text);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            var pill = new Border { CornerRadius = new CornerRadius((height - 6) / 2), Child = t, Margin = new Thickness(2), Padding = new Thickness(10, 0, 10, 0) };
            AutomationProperties.SetName(pill, options[i]);
            Pressable(pill, () => { Paint(idx); changed(idx); });
            pills.Add(pill);
            row.Children.Add(pill);
        }
        Paint(selected);
        return new Border
        {
            Child = row, Height = height, CornerRadius = new CornerRadius(height / 2), Padding = new Thickness(1),
            Background = p.IsLight ? new SolidColorBrush(Color.FromArgb(0x18, 0, 0, 0)) : new SolidColorBrush(Color.FromArgb(0x30, 0x76, 0x76, 0x80)),
        };
    }

    /// <summary>A text pill button (accent colour) — "Play", "Shuffle".</summary>
    /// <param name="onAccent">The text colour on a filled pill (white when null).</param>
    public static Border Pill(AppPalette p, string glyph, string text, Color accent, Action click, bool filled = false, Brush? onAccent = null)
    {
        // The shared accent (as most apps pass it): use the live brushes, so a changed or animated accent shows at once.
        bool shared = accent == Theme.Accent;
        // Outline pills use the readable accent ink (a black accent's text would vanish on a dark card).
        Brush fg = filled ? onAccent ?? (shared ? Theme.OnAccent : Brushes.White) : shared ? p.AccentInk : new SolidColorBrush(accent);
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(Ui.Icon(glyph, 15, fg));
        var label = Ui.Text(text, 16, fg, FontWeights.SemiBold);
        label.Margin = new Thickness(8, 0, 0, 0);
        row.Children.Add(label);
        var b = new Border
        {
            Child = row, Height = 50, MinWidth = 140, CornerRadius = new CornerRadius(14), Padding = new Thickness(18, 0, 18, 0),
            Background = filled ? (shared ? Theme.AccentBrush : new SolidColorBrush(accent)) : p.Card,
        };
        AutomationProperties.SetName(b, text);
        Pressable(b, click, pressed: p.CardHover);
        return b;
    }

    /// <summary>Stops the window from wobbling when a touch scroll hits the end of a list.</summary>
    public static void NoBounce(ScrollViewer sv) => sv.ManipulationBoundaryFeedback += (_, e) => e.Handled = true;

    /// <summary>A plain vertical scroller made for touch.</summary>
    public static ScrollViewer Scroller(UIElement content)
    {
        var sv = new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, PanningMode = PanningMode.VerticalOnly, Focusable = false };
        NoBounce(sv);
        return sv;
    }

    /// <summary>A rounded picture placeholder with a glyph, shown until (or instead of) artwork.</summary>
    public static Border ArtBox(AppPalette p, double radius, string glyph, double glyphSize)
    {
        var g = new Grid();
        var icon = Ui.Icon(glyph, glyphSize, p.SubText);
        icon.Opacity = 0.7;
        g.Children.Add(icon);
        return new Border
        {
            CornerRadius = new CornerRadius(radius), ClipToBounds = true, Child = g,
            Background = p.IsLight ? new SolidColorBrush(Color.FromRgb(0xE3, 0xE3, 0xE8)) : new SolidColorBrush(Color.FromRgb(0x2C, 0x2C, 0x30)),
        };
    }

    /// <summary>Loads a picture into an <see cref="ArtBox"/> (rounded corners kept with a clip that follows its size).</summary>
    public static async void SetArt(Border box, string? path, int px, byte[]? bytes = null)
    {
        var img = path is null && bytes is null ? null : await Images.LoadAsync(path, px, bytes);
        if (img is null) return;
        var image = new Image { Source = img, Stretch = Stretch.UniformToFill };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        if (box.Child is Grid g) { g.Children.Clear(); g.Children.Add(image); }
        else box.Child = image;
        void Clip() => box.Clip = new RectangleGeometry(new Rect(0, 0, box.ActualWidth, box.ActualHeight), box.CornerRadius.TopLeft, box.CornerRadius.TopLeft);
        Clip();
        box.SizeChanged += (_, _) => Clip();
    }
}

/// <summary>Decodes pictures off the UI thread at the size they're shown, and keeps recent ones in memory.</summary>
public static class Images
{
    static readonly Dictionary<string, BitmapSource> Cache = new();
    static readonly LinkedList<string> Order = new();
    const int Max = 400;

    public static async Task<BitmapSource?> LoadAsync(string? path, int px, byte[]? bytes = null)
    {
        var key = (path ?? "bytes:" + bytes?.Length + ":" + (bytes is { Length: > 16 } ? BitConverter.ToString(bytes, bytes.Length / 2, 8) : "")) + "|" + px;
        if (Cache.TryGetValue(key, out var hit)) return hit;
        BitmapSource? bmp = null;
        try
        {
            bmp = await Task.Run(() =>
            {
                Stream s = bytes is not null ? new MemoryStream(bytes) : File.OpenRead(path!);
                using (s)
                {
                    var bi = new BitmapImage();
                    bi.BeginInit();
                    bi.CacheOption = BitmapCacheOption.OnLoad;
                    bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                    if (px > 0) bi.DecodePixelWidth = px;
                    bi.StreamSource = s;
                    bi.EndInit();
                    bi.Freeze();
                    return (BitmapSource)bi;
                }
            });
        }
        catch (Exception ex) { Log.Warn("Picture " + path + ": " + ex.Message); }
        if (bmp is null) return null;
        Cache[key] = bmp;
        Order.AddLast(key);
        while (Order.Count > Max) { Cache.Remove(Order.First!.Value); Order.RemoveFirst(); }
        return bmp;
    }

    /// <summary>A picture's main colour (the average, made a little richer), for backgrounds behind artwork.</summary>
    public static Color MainColor(BitmapSource src)
    {
        try
        {
            var small = new TransformedBitmap(src, new ScaleTransform(24.0 / Math.Max(1, src.PixelWidth), 24.0 / Math.Max(1, src.PixelHeight)));
            var conv = new FormatConvertedBitmap(small, PixelFormats.Bgra32, null, 0);
            int w = conv.PixelWidth, h = conv.PixelHeight;
            var px = new byte[w * h * 4];
            conv.CopyPixels(px, w * 4, 0);
            double r = 0, g = 0, b = 0, wsum = 0;
            for (int i = 0; i < px.Length; i += 4)
            {
                double pb = px[i], pg = px[i + 1], pr = px[i + 2];
                double max = Math.Max(pr, Math.Max(pg, pb)), min = Math.Min(pr, Math.Min(pg, pb));
                double weight = 0.2 + (max - min) / 255.0; // colourful pixels count more than grey ones
                r += pr * weight; g += pg * weight; b += pb * weight; wsum += weight;
            }
            if (wsum <= 0) return Color.FromRgb(0x30, 0x30, 0x38);
            return Color.FromRgb((byte)(r / wsum), (byte)(g / wsum), (byte)(b / wsum));
        }
        catch { return Color.FromRgb(0x30, 0x30, 0x38); }
    }
}

/// <summary>
/// A scrolling list or grid that only creates the rows on screen, so a library of 20,000 songs scrolls smoothly.
/// An optional header scrolls with the content. Items are laid out in as many columns as fit
/// <see cref="Set"/>'s minimum width (one column for lists).
/// </summary>
public sealed class VirtualGrid : ScrollViewer
{
    readonly Canvas _canvas = new();
    readonly Dictionary<int, FrameworkElement> _live = new();
    FrameworkElement? _header;
    int _count;
    Func<int, FrameworkElement> _build = _ => new Border();
    Func<double, double> _height = _ => 56;
    double _minWidth, _gap;
    int _cols = 1;
    double _cellW, _rowH, _headerH;
    public Thickness Pad { get; set; } = new(24, 4, 24, 170);

    public VirtualGrid()
    {
        Content = _canvas;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        PanningMode = PanningMode.VerticalOnly;
        Focusable = false;
        Background = Brushes.Transparent;
        Kit.NoBounce(this);
        SizeChanged += (_, _) => Relayout();
        ScrollChanged += (_, _) => Realize();
    }

    public FrameworkElement? Header
    {
        get => _header;
        set
        {
            if (_header is not null) { _canvas.Children.Remove(_header); _header.SizeChanged -= HeaderSized; }
            _header = value;
            if (value is not null) { _canvas.Children.Add(value); value.SizeChanged += HeaderSized; }
            Relayout();
        }
    }

    void HeaderSized(object? s, SizeChangedEventArgs e) { if (Math.Abs(e.NewSize.Height - _headerH) > 0.5) Relayout(); }

    /// <param name="height">Row height for a given cell width (album tiles grow with their width).</param>
    /// <param name="minWidth">Minimum cell width for a grid; 0 for a one-column list.</param>
    public void Set(int count, Func<int, FrameworkElement> build, Func<double, double> height, double minWidth = 0, double gap = 0)
    {
        _count = count; _build = build; _height = height; _minWidth = minWidth; _gap = gap;
        Clear();
        Relayout();
    }

    /// <summary>Rebuilds the rows on screen (after the data or colours changed).</summary>
    public void Refresh() { Clear(); Realize(); }

    void Clear()
    {
        foreach (var e in _live.Values) _canvas.Children.Remove(e);
        _live.Clear();
    }

    void Relayout()
    {
        double w = ActualWidth;
        if (w <= 0) return;
        double avail = Math.Max(50, w - Pad.Left - Pad.Right);
        int cols = _minWidth <= 0 ? 1 : Math.Max(1, (int)((avail + _gap) / (_minWidth + _gap)));
        double cellW = cols == 1 ? avail : (avail - _gap * (cols - 1)) / cols;
        double rowH = _height(cellW);
        if (cols != _cols || Math.Abs(cellW - _cellW) > 0.5 || Math.Abs(rowH - _rowH) > 0.5) Clear();
        _cols = cols; _cellW = cellW; _rowH = rowH;
        if (_header is not null)
        {
            _header.Width = avail;
            _header.Measure(new Size(avail, double.PositiveInfinity));
            _headerH = _header.DesiredSize.Height;
            Canvas.SetLeft(_header, Pad.Left);
            Canvas.SetTop(_header, Pad.Top);
        }
        else _headerH = 0;
        int rows = (_count + _cols - 1) / _cols;
        _canvas.Width = w;
        _canvas.Height = Pad.Top + _headerH + rows * (_rowH + (_cols > 1 ? _gap : 0)) + Pad.Bottom;
        Realize();
    }

    void Realize()
    {
        if (_rowH <= 0 || ActualWidth <= 0) return;
        double rowStep = _rowH + (_cols > 1 ? _gap : 0);
        double top = Pad.Top + _headerH;
        int firstRow = Math.Max(0, (int)((VerticalOffset - top) / rowStep) - 2);
        int lastRow = (int)((VerticalOffset + Math.Max(ViewportHeight, ActualHeight) - top) / rowStep) + 2;
        int first = firstRow * _cols, last = Math.Min(_count - 1, (lastRow + 1) * _cols - 1);
        foreach (var k in _live.Keys.Where(k => k < first || k > last).ToList())
        {
            _canvas.Children.Remove(_live[k]);
            _live.Remove(k);
        }
        for (int i = first; i <= last; i++)
        {
            if (_live.ContainsKey(i)) continue;
            FrameworkElement el;
            try { el = _build(i); } catch (Exception ex) { Log.Warn("List row: " + ex.Message); continue; }
            el.Width = _cellW;
            el.Height = _rowH;
            Canvas.SetLeft(el, Pad.Left + (i % _cols) * (_cellW + _gap));
            Canvas.SetTop(el, top + (i / _cols) * rowStep);
            _canvas.Children.Add(el);
            _live[i] = el;
        }
    }

    /// <summary>Scrolls so item <paramref name="index"/> is in view.</summary>
    public void ScrollToItem(int index)
    {
        if (_rowH <= 0) return;
        double rowStep = _rowH + (_cols > 1 ? _gap : 0);
        ScrollToVerticalOffset(Pad.Top + _headerH + (index / Math.Max(1, _cols)) * rowStep - ViewportHeight / 3);
    }
}
