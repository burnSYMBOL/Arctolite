using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Arctolite.Services;

namespace Arctolite.UI.Photos;

/// <summary>
/// The iPhone-style library grid: square thumbnails edge to edge with thin gaps, newest at the bottom, the month
/// floating at the top as you scroll, and pinch (or Ctrl + scroll) to show more or fewer per row. Only the
/// thumbnails on screen exist, so libraries with tens of thousands of photos scroll smoothly.
/// </summary>
public sealed class PhotoGrid : ScrollViewer
{
    const double GapPx = 2;
    readonly Canvas _canvas = new();
    readonly Dictionary<int, Border> _cells = new();
    readonly Stack<Border> _pool = new();
    static readonly Dictionary<string, BitmapSource> Cache = new(StringComparer.OrdinalIgnoreCase);
    static readonly LinkedList<string> CacheOrder = new();
    IReadOnlyList<PhotoItem> _items = Array.Empty<PhotoItem>();
    int _columns = 5;
    double _cell;
    double _pinch = 1;
    Point _down;
    double _downOffset;

    /// <summary>Tapped a photo (its index).</summary>
    public event Action<int>? Opened;
    /// <summary>Pinched to a new number of photos per row.</summary>
    public event Action<int>? ColumnsChanged;
    /// <summary>The month at the top of the screen changed.</summary>
    public event Action<string>? MonthChanged;
    public Func<string, bool> IsFavorite { get; set; } = _ => false;
    /// <summary>Picked (choosing two photos to compare): a check mark on the photo.</summary>
    public Func<string, bool> IsSelected { get; set; } = _ => false;

    public PhotoGrid()
    {
        Content = _canvas;
        VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        PanningMode = PanningMode.VerticalOnly;
        Focusable = false;
        Background = Brushes.Transparent;
        ScrollChanged += (_, _) => Realize();
        SizeChanged += (_, _) => Relayout(keepBottom: false);
        AutomationProperties.SetName(this, "Photos");
    }

    public int Columns
    {
        get => _columns;
        set { _columns = Math.Clamp(value, 2, 14); Relayout(keepBottom: false); }
    }

    public IReadOnlyList<PhotoItem> Items => _items;

    /// <summary>Shows these photos (scrolled to the newest, at the bottom, like the iPhone).</summary>
    public void SetItems(IReadOnlyList<PhotoItem> items, bool scrollToEnd = true)
    {
        _items = items;
        foreach (var c in _cells.Values) Recycle(c);
        _cells.Clear();
        Relayout(keepBottom: false);
        if (scrollToEnd) { UpdateLayout(); ScrollToEnd(); }
        Realize();
    }

    /// <summary>Redraws favourite hearts (after a change in the viewer).</summary>
    public void RefreshBadges() { foreach (var (i, c) in _cells) Paint(c, i); }

    void Relayout(bool keepBottom)
    {
        double w = Math.Max(1, ViewportWidth > 0 ? ViewportWidth : ActualWidth);
        double frac = ExtentHeight > ViewportHeight ? VerticalOffset / Math.Max(1, ExtentHeight - ViewportHeight) : 1;
        _cell = (w - GapPx * (_columns - 1)) / _columns;
        int rows = (_items.Count + _columns - 1) / _columns;
        _canvas.Width = w;
        _canvas.Height = Math.Max(0, rows * (_cell + GapPx) + 120); // room above the tab bar
        foreach (var c in _cells.Values) Recycle(c);
        _cells.Clear();
        UpdateLayout();
        if (ExtentHeight > ViewportHeight) ScrollToVerticalOffset(frac * (ExtentHeight - ViewportHeight));
        Realize();
    }

    void Realize()
    {
        if (_items.Count == 0 || _cell <= 0) return;
        double top = VerticalOffset - _cell * 2, bottom = VerticalOffset + ViewportHeight + _cell * 2;
        int first = Math.Max(0, (int)(top / (_cell + GapPx)) * _columns);
        int last = Math.Min(_items.Count - 1, (int)Math.Ceiling(bottom / (_cell + GapPx)) * _columns + _columns - 1);
        foreach (var i in _cells.Keys.Where(i => i < first || i > last).ToList()) { Recycle(_cells[i]); _cells.Remove(i); }
        for (int i = first; i <= last; i++)
        {
            if (_cells.ContainsKey(i)) continue;
            var c = _pool.Count > 0 ? _pool.Pop() : NewCell();
            c.Tag = i;
            c.Width = c.Height = _cell;
            Canvas.SetLeft(c, (i % _columns) * (_cell + GapPx));
            Canvas.SetTop(c, (i / _columns) * (_cell + GapPx));
            c.Visibility = Visibility.Visible;
            if (c.Parent is null) _canvas.Children.Add(c);
            _cells[i] = c;
            Paint(c, i);
        }
        // The month of the first photo on screen.
        int firstVisible = Math.Clamp((int)(VerticalOffset / (_cell + GapPx)) * _columns, 0, _items.Count - 1);
        MonthChanged?.Invoke(_items[firstVisible].Date.ToString("MMMM yyyy", CultureInfo.CurrentCulture));
    }

    Border NewCell()
    {
        var img = new Image { Stretch = Stretch.UniformToFill };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        var video = new TextBlock { FontFamily = Theme.IconFont, Text = "", FontSize = 14, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 6, 5), Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 6, ShadowDepth = 0, Opacity = 0.8 } };
        var heart = new TextBlock { FontFamily = Theme.IconFont, Text = "", FontSize = 13, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(6, 0, 0, 5), Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 6, ShadowDepth = 0, Opacity = 0.8 } };
        // "LIVE": a Live Photo or motion photo (press and hold it in the viewer).
        var live = new Border
        {
            Child = new TextBlock { Text = "LIVE", FontSize = 9.5, FontWeight = FontWeights.Bold, Foreground = Brushes.White, FontFamily = Theme.UiFont },
            Background = new SolidColorBrush(Color.FromArgb(0x70, 0, 0, 0)), CornerRadius = new CornerRadius(5), Padding = new Thickness(5, 1, 5, 1),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(5), Visibility = Visibility.Collapsed,
        };
        // A blue check mark on photos picked to compare.
        var check = new Border
        {
            Width = 26, Height = 26, CornerRadius = new CornerRadius(13), Background = Theme.AccentBrush, BorderBrush = Brushes.White, BorderThickness = new Thickness(2),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 6, 6), Visibility = Visibility.Collapsed,
            Child = new TextBlock { FontFamily = Theme.IconFont, Text = Glyph.Check, FontSize = 12, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        var g = new Grid { ClipToBounds = true, Background = new SolidColorBrush(Color.FromArgb(0x30, 0x80, 0x80, 0x80)) };
        g.Children.Add(img);
        g.Children.Add(video);
        g.Children.Add(heart);
        g.Children.Add(live);
        g.Children.Add(check);
        var c = new Border { Child = g, Cursor = Cursors.Hand };
        c.MouseLeftButtonDown += (_, e) => { _down = e.GetPosition(this); _downOffset = VerticalOffset; };
        c.MouseLeftButtonUp += (_, e) =>
        {
            // A tap, not the end of a scroll.
            if ((e.GetPosition(this) - _down).Length > 12 || Math.Abs(VerticalOffset - _downOffset) > 4) return;
            if (c.Tag is int i) { e.Handled = true; Opened?.Invoke(i); }
        };
        return c;
    }

    void Paint(Border c, int i)
    {
        var item = _items[i];
        var g = (Grid)c.Child;
        var img = (Image)g.Children[0];
        g.Children[1].Visibility = item.IsVideo ? Visibility.Visible : Visibility.Collapsed;
        g.Children[2].Visibility = IsFavorite(item.Path) ? Visibility.Visible : Visibility.Collapsed;
        bool picked = IsSelected(item.Path);
        g.Children[4].Visibility = picked ? Visibility.Visible : Visibility.Collapsed;
        img.Opacity = picked ? 0.75 : 1;
        PaintLive(c, i, item);
        AutomationProperties.SetName(c, (item.IsVideo ? "Video, " : "Photo, ") + item.Date.ToString("D", CultureInfo.CurrentCulture));
        if (Cache.TryGetValue(item.Path, out var cached)) { img.Source = cached; return; }
        img.Source = null;
        int px = (int)Math.Min(512, Math.Max(96, _cell * VisualTreeHelper.GetDpi(this).DpiScaleX));
        var path = item.Path;
        _ = PhotoLibrary.ThumbnailAsync(path, px, () => Dispatcher.Invoke(() => c.Tag is int t && t < _items.Count && _items[t].Path == path)).ContinueWith(t =>
        {
            if (t.Status != TaskStatus.RanToCompletion || t.Result is not { } bmp) return;
            Remember(path, bmp);
            if (c.Tag is int now && now < _items.Count && _items[now].Path == path) img.Source = bmp;
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    /// <summary>The LIVE badge: a paired video is known from the scan; a video inside the file is looked for in the background.</summary>
    void PaintLive(Border c, int i, PhotoItem item)
    {
        var badge = ((Grid)c.Child).Children[3];
        if (item.IsVideo || !MotionPhoto.CanHaveMotion(item.Path)) { badge.Visibility = Visibility.Collapsed; return; }
        if (item.Motion is not null || MotionPhoto.Known(item.Path, out var live) && live) { badge.Visibility = Visibility.Visible; return; }
        badge.Visibility = Visibility.Collapsed;
        if (MotionPhoto.Known(item.Path, out _)) return;
        var path = item.Path;
        _ = Task.Run(() => MotionPhoto.EmbeddedOffset(path) > 0).ContinueWith(t =>
        {
            if (t.Status == TaskStatus.RanToCompletion && t.Result && c.Tag is int now && now < _items.Count && _items[now].Path == path) badge.Visibility = Visibility.Visible;
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    public static void Remember(string path, BitmapSource bmp)
    {
        if (!Cache.ContainsKey(path)) CacheOrder.AddLast(path);
        Cache[path] = bmp;
        while (CacheOrder.Count > 1500) { Cache.Remove(CacheOrder.First!.Value); CacheOrder.RemoveFirst(); }
    }

    public static BitmapSource? Cached(string path) => Cache.TryGetValue(path, out var b) ? b : null;

    /// <summary>A picture changed (rotated): its thumbnail is made again.</summary>
    public static void Forget(string path) { Cache.Remove(path); CacheOrder.Remove(path); }

    void Recycle(Border c)
    {
        c.Visibility = Visibility.Collapsed;
        c.Tag = null;
        _pool.Push(c);
    }

    /// <summary>Where a photo sits on screen (for the zoom-in animation into the viewer).</summary>
    public Rect? CellRect(int index, Visual relativeTo)
    {
        if (!_cells.TryGetValue(index, out var c)) return null;
        try { return c.TransformToVisual(relativeTo).TransformBounds(new Rect(c.RenderSize)); } catch { return null; }
    }

    public void ScrollIntoView(int index)
    {
        if (_cell <= 0) return;
        double y = (index / _columns) * (_cell + GapPx);
        if (y < VerticalOffset || y + _cell > VerticalOffset + ViewportHeight) ScrollToVerticalOffset(y - ViewportHeight / 2 + _cell / 2);
    }

    // ───────── pinch for more or fewer photos per row ─────────

    protected override void OnManipulationStarting(ManipulationStartingEventArgs e)
    {
        base.OnManipulationStarting(e);
        e.Mode |= ManipulationModes.Scale; // scrolling stays, pinching is added
        _pinch = 1;
    }

    protected override void OnManipulationDelta(ManipulationDeltaEventArgs e)
    {
        double s = (e.DeltaManipulation.Scale.X + e.DeltaManipulation.Scale.Y) / 2;
        if (double.IsFinite(s) && Math.Abs(s - 1) > 0.002)
        {
            _pinch *= s;
            if (_pinch > 1.25) { _pinch = 1; ChangeColumns(-1); }
            else if (_pinch < 0.8) { _pinch = 1; ChangeColumns(1); }
            e.Handled = true;
            return;
        }
        base.OnManipulationDelta(e);
    }

    protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) { e.Handled = true; ChangeColumns(e.Delta > 0 ? -1 : 1); return; }
        base.OnPreviewMouseWheel(e);
    }

    void ChangeColumns(int delta)
    {
        int c = Math.Clamp(_columns + delta, 2, 14);
        if (c == _columns) return;
        Columns = c;
        ColumnsChanged?.Invoke(c);
    }
}
