using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Arctolite.Services;

namespace Arctolite.UI.Photos;

/// <summary>
/// Two photos side by side (one above the other in a tall window) to compare them: pinch, double-tap or scroll to
/// zoom and drag to look around, both at once while "Linked" is on. Drag the line between them to give one more room,
/// swap them, or step through the library on the right (or bottom) side with the arrow keys.
/// </summary>
public sealed class CompareView : Grid
{
    /// <summary>One side: the picture on a canvas that clips it.</summary>
    sealed class Pane
    {
        public readonly Canvas Host = new() { ClipToBounds = true, Background = Brushes.Black };
        public readonly Image Img = new() { Stretch = Stretch.Fill };
        public readonly MatrixTransform Zoom = new();
        public readonly TextBlock Name = Ui.Text("", 13, Brushes.White, FontWeights.SemiBold);
        public readonly Border Label;
        public PhotoItem? Item;
        public Size Natural;
        public double FitW, FitH;
        public bool Full;
        public CancellationTokenSource? Loading;
        // Where it's zoomed to: the scale and the point of the picture (0–1) in the middle of the pane.
        public double S = 1, Cx = 0.5, Cy = 0.5;

        public Pane()
        {
            Img.RenderTransform = Zoom;
            RenderOptions.SetBitmapScalingMode(Img, BitmapScalingMode.HighQuality);
            Host.Children.Add(Img);
            Host.IsManipulationEnabled = true;
            Name.TextTrimming = TextTrimming.CharacterEllipsis;
            Label = new Border
            {
                Child = Name, Padding = new Thickness(12, 5, 12, 6), CornerRadius = new CornerRadius(14), Background = new SolidColorBrush(Color.FromArgb(0x90, 0x1C, 0x1C, 0x1E)),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(12, 0, 12, 18), IsHitTestVisible = false, MaxWidth = 420,
            };
        }
    }

    readonly Pane _a = new(), _b = new();
    readonly Grid _split = new();
    readonly Border _divider;
    readonly GlassButton _sync;
    IReadOnlyList<PhotoItem> _items = Array.Empty<PhotoItem>();
    bool _linked = true, _stacked;
    double _ratio = 0.5;

    public bool IsOpen => Visibility == Visibility.Visible;
    /// <summary>Linked zoom changed (remembered in the settings).</summary>
    public event Action<bool>? LinkedChanged;
    public event Action? Closed;

    public CompareView()
    {
        Visibility = Visibility.Collapsed;
        Background = Brushes.Black;
        Focusable = true;
        Stylus.SetIsPressAndHoldEnabled(this, false);
        Children.Add(_split);

        // The line between the two photos: thin to look at, wide to grab.
        var line = new Border { Background = new SolidColorBrush(Color.FromArgb(0xD0, 0xFF, 0xFF, 0xFF)), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var knob = new Border
        {
            Width = 40, Height = 40, CornerRadius = new CornerRadius(20), Background = new SolidColorBrush(Color.FromArgb(0xE0, 0x2C, 0x2C, 0x2E)), BorderBrush = LiquidBrushes.Rim, BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { FontFamily = Theme.IconFont, Text = "", FontSize = 14, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        var grab = new Grid { Background = Brushes.Transparent };
        grab.Children.Add(line);
        grab.Children.Add(knob);
        _divider = new Border { Child = grab, Background = Brushes.Transparent };
        AutomationProperties.SetName(_divider, "Divider: drag to resize");
        _divider.MouseLeftButtonDown += (_, e) => { e.Handled = true; _divider.CaptureMouse(); };
        _divider.MouseMove += (_, e) => { if (_divider.IsMouseCaptured) DragDivider(e.GetPosition(_split)); };
        _divider.MouseLeftButtonUp += (_, _) => _divider.ReleaseMouseCapture();
        _divider.TouchDown += (_, e) => { e.Handled = true; _divider.CaptureTouch(e.TouchDevice); };
        _divider.TouchMove += (_, e) => { if (e.TouchDevice.Captured == _divider) { e.Handled = true; DragDivider(e.GetTouchPoint(_split).Position); } };
        _divider.TouchUp += (_, e) => { _divider.ReleaseTouchCapture(e.TouchDevice); };

        foreach (var p in new[] { _a, _b })
        {
            var pane = p;
            pane.Host.ManipulationStarting += (_, e) => { e.ManipulationContainer = pane.Host; e.Mode = ManipulationModes.All; e.Handled = true; };
            pane.Host.ManipulationDelta += (_, e) => { e.Handled = true; OnManipulation(pane, e); };
            pane.Host.ManipulationCompleted += (_, e) => { e.Handled = true; if (e.TotalManipulation.Translation.Length < 10 && Math.Abs(e.TotalManipulation.Scale.X - 1) < 0.03) Tapped(pane, e.ManipulationOrigin); };
            pane.Host.MouseWheel += (_, e) => { e.Handled = true; ZoomAt(pane, e.Delta > 0 ? 1.15 : 1 / 1.15, e.GetPosition(pane.Host)); };
            pane.Host.MouseLeftButtonDown += (_, e) => { if (Ui.FromTouch(e)) return; e.Handled = true; if (e.ClickCount == 2) { DoubleTap(pane, e.GetPosition(pane.Host)); return; } _drag = e.GetPosition(pane.Host); pane.Host.CaptureMouse(); };
            pane.Host.MouseMove += (_, e) =>
            {
                if (!pane.Host.IsMouseCaptured) return;
                var at = e.GetPosition(pane.Host);
                Pan(pane, at - _drag);
                _drag = at;
            };
            pane.Host.MouseLeftButtonUp += (_, _) => pane.Host.ReleaseMouseCapture();
            pane.Host.SizeChanged += (_, _) => { Fit(pane); Render(pane); };
        }

        // Top: back, title, linked zoom, swap.
        var back = Btn(Glyph.ChevronLeft, "Close compare", Close);
        _sync = Btn("", "Linked zoom: both photos zoom and move together", ToggleLinked);
        var swap = Btn("", "Swap the photos", Swap);
        var title = Ui.Text("Compare", 18, Brushes.White, FontWeights.SemiBold);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        title.VerticalAlignment = VerticalAlignment.Center;
        var row = new DockPanel();
        DockPanel.SetDock(back, Dock.Left);
        row.Children.Add(back);
        foreach (var b in new[] { swap, _sync }) { b.Margin = new Thickness(10, 0, 0, 0); DockPanel.SetDock(b, Dock.Right); row.Children.Add(b); }
        row.Children.Add(title);
        var top = new Border { Child = row, Padding = new Thickness(18, 14, 18, 30), VerticalAlignment = VerticalAlignment.Top, Background = new LinearGradientBrush(Color.FromArgb(0xB0, 0, 0, 0), Color.FromArgb(0, 0, 0, 0), 90) };
        Children.Add(top);
        SetLinkedLook();

        SizeChanged += (_, _) => Layout();
        PreviewKeyDown += OnKey;
    }

    static GlassButton Btn(string glyph, string name, Action act)
    {
        var b = new GlassButton(glyph, null, circle: true, glyphSize: 52 * 0.36) { Width = 52, Height = 52, MinWidth = 52, MinHeight = 52 };
        AutomationProperties.SetName(b, name);
        b.ToolTip = name;
        b.Click += act;
        return b;
    }

    /// <summary>Opens with two photos; <paramref name="items"/> is what the arrow keys step through on the second side.</summary>
    public void Open(PhotoItem first, PhotoItem second, IReadOnlyList<PhotoItem> items, bool linked)
    {
        _items = items.Where(p => !p.IsVideo).ToList();
        _linked = linked;
        SetLinkedLook();
        _ratio = 0.5;
        Visibility = Visibility.Visible;
        Anim.Set(this, OpacityProperty, 0);
        Anim.Fade(this, 1, 180);
        Layout();
        Show(_a, first);
        Show(_b, second);
        Focus();
    }

    public void Close()
    {
        if (!IsOpen) return;
        foreach (var p in new[] { _a, _b }) { p.Loading?.Cancel(); }
        Anim.Fade(this, 0, 160, () => { Visibility = Visibility.Collapsed; _a.Img.Source = _b.Img.Source = null; _a.Item = _b.Item = null; });
        Closed?.Invoke();
    }

    // ───────── layout: side by side, or stacked in a tall window ─────────

    void Layout()
    {
        bool stacked = ActualHeight > ActualWidth * 1.05;
        if (stacked == _stacked && _split.Children.Count > 0) return; // only when the window turns between wide and tall
        _stacked = stacked;
        _split.Children.Clear();
        _split.RowDefinitions.Clear();
        _split.ColumnDefinitions.Clear();
        double r = Math.Clamp(_ratio, 0.15, 0.85);
        var first = new GridLength(r, GridUnitType.Star);
        var second = new GridLength(1 - r, GridUnitType.Star);
        var line = (Border)((Grid)_divider.Child).Children[0];
        if (stacked)
        {
            _split.RowDefinitions.Add(new RowDefinition { Height = first });
            _split.RowDefinitions.Add(new RowDefinition { Height = new GridLength(2) });
            _split.RowDefinitions.Add(new RowDefinition { Height = second });
            Grid.SetRow(_b.Host, 2); Grid.SetColumn(_b.Host, 0);
            Grid.SetRow(_divider, 1); Grid.SetColumn(_divider, 0);
            _divider.Margin = new Thickness(0, -22, 0, -22);
            line.Height = 2; line.Width = double.NaN; line.HorizontalAlignment = HorizontalAlignment.Stretch;
            _divider.Cursor = Cursors.SizeNS;
        }
        else
        {
            _split.ColumnDefinitions.Add(new ColumnDefinition { Width = first });
            _split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2) });
            _split.ColumnDefinitions.Add(new ColumnDefinition { Width = second });
            Grid.SetColumn(_b.Host, 2); Grid.SetRow(_b.Host, 0);
            Grid.SetColumn(_divider, 1); Grid.SetRow(_divider, 0);
            _divider.Margin = new Thickness(-22, 0, -22, 0);
            line.Width = 2; line.Height = double.NaN; line.VerticalAlignment = VerticalAlignment.Stretch;
            _divider.Cursor = Cursors.SizeWE;
        }
        Grid.SetRow(_a.Host, 0); Grid.SetColumn(_a.Host, 0);
        foreach (var p in new[] { _a, _b }) _split.Children.Add(p.Host);
        _split.Children.Add(_divider);
        // The names float at the bottom of each side.
        foreach (var p in new[] { _a, _b })
        {
            Grid.SetRow(p.Label, Grid.GetRow(p.Host));
            Grid.SetColumn(p.Label, Grid.GetColumn(p.Host));
            _split.Children.Add(p.Label);
        }
    }

    void DragDivider(Point at)
    {
        double total = _stacked ? _split.ActualHeight : _split.ActualWidth;
        if (total < 10) return;
        _ratio = Math.Clamp((_stacked ? at.Y : at.X) / total, 0.15, 0.85);
        var first = new GridLength(_ratio, GridUnitType.Star);
        var second = new GridLength(1 - _ratio, GridUnitType.Star);
        if (_stacked) { _split.RowDefinitions[0].Height = first; _split.RowDefinitions[2].Height = second; }
        else { _split.ColumnDefinitions[0].Width = first; _split.ColumnDefinitions[2].Width = second; }
    }

    // ───────── pictures ─────────

    void Show(Pane p, PhotoItem item)
    {
        p.Loading?.Cancel();
        var cts = p.Loading = new CancellationTokenSource();
        p.Item = item;
        p.Full = false;
        p.Name.Text = System.IO.Path.GetFileName(item.Path);
        if (!_linked) { p.S = 1; p.Cx = p.Cy = 0.5; }
        var quick = PhotoGrid.Cached(item.Path);
        SetImage(p, quick);
        var path = item.Path;
        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        int px = (int)(Math.Max(Math.Max(ActualWidth, ActualHeight), 800) * dpi);
        Task.Run(() => PhotoLibrary.Load(path, px), cts.Token).ContinueWith(t =>
        {
            if (cts.IsCancellationRequested || t.Status != TaskStatus.RanToCompletion || p.Item?.Path != path || t.Result is not { } img) return;
            SetImage(p, img);
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    void SetImage(Pane p, BitmapSource? img)
    {
        p.Img.Source = img;
        if (img is null) return;
        p.Natural = new Size(img.PixelWidth, img.PixelHeight);
        Fit(p);
        Render(p);
    }

    void Fit(Pane p)
    {
        double W = p.Host.ActualWidth, H = p.Host.ActualHeight;
        if (W < 1 || H < 1 || p.Natural.Width < 1) return;
        double k = Math.Min(W / p.Natural.Width, H / p.Natural.Height);
        p.FitW = p.Natural.Width * k;
        p.FitH = p.Natural.Height * k;
        p.Img.Width = p.FitW;
        p.Img.Height = p.FitH;
        Canvas.SetLeft(p.Img, 0);
        Canvas.SetTop(p.Img, 0);
    }

    /// <summary>Puts the picture where its zoom says, kept from sliding off the pane.</summary>
    static void Render(Pane p)
    {
        double W = p.Host.ActualWidth, H = p.Host.ActualHeight;
        if (W < 1 || H < 1 || p.FitW < 1) return;
        double sw = p.FitW * p.S, sh = p.FitH * p.S;
        double tx = W / 2 - p.Cx * sw, ty = H / 2 - p.Cy * sh;
        tx = sw <= W ? (W - sw) / 2 : Math.Clamp(tx, W - sw, 0);
        ty = sh <= H ? (H - sh) / 2 : Math.Clamp(ty, H - sh, 0);
        p.Zoom.Matrix = new Matrix(p.S, 0, 0, p.S, tx, ty);
        // What's really in the middle now (after keeping it on screen).
        p.Cx = (W / 2 - tx) / sw;
        p.Cy = (H / 2 - ty) / sh;
    }

    /// <summary>The other side follows when the zoom is linked.</summary>
    void Follow(Pane from)
    {
        var other = from == _a ? _b : _a;
        if (!_linked) return;
        other.S = from.S; other.Cx = from.Cx; other.Cy = from.Cy;
        Render(other);
        LoadFullIfZoomed(other);
    }

    void ZoomAt(Pane p, double factor, Point at)
    {
        if (p.FitW < 1) return;
        var m = p.Zoom.Matrix;
        // The point of the picture under the finger stays under it.
        double ux = (at.X - m.OffsetX) / (p.FitW * p.S), uy = (at.Y - m.OffsetY) / (p.FitH * p.S);
        double s = Math.Clamp(p.S * factor, 1, 12);
        double tx = at.X - ux * p.FitW * s, ty = at.Y - uy * p.FitH * s;
        p.S = s;
        p.Cx = (p.Host.ActualWidth / 2 - tx) / (p.FitW * s);
        p.Cy = (p.Host.ActualHeight / 2 - ty) / (p.FitH * s);
        Render(p);
        LoadFullIfZoomed(p);
        Follow(p);
    }

    void Pan(Pane p, Vector by)
    {
        if (p.S <= 1.0001 || p.FitW < 1) return;
        p.Cx -= by.X / (p.FitW * p.S);
        p.Cy -= by.Y / (p.FitH * p.S);
        Render(p);
        Follow(p);
    }

    Point _drag;
    DateTime _lastTap;

    void OnManipulation(Pane p, ManipulationDeltaEventArgs e)
    {
        var d = e.DeltaManipulation;
        double s = (d.Scale.X + d.Scale.Y) / 2;
        if (double.IsFinite(s) && Math.Abs(s - 1) > 0.001) ZoomAt(p, s, e.ManipulationOrigin);
        Pan(p, d.Translation);
    }

    void Tapped(Pane p, Point at)
    {
        if ((DateTime.UtcNow - _lastTap).TotalMilliseconds < 320) { _lastTap = default; DoubleTap(p, at); }
        else _lastTap = DateTime.UtcNow;
    }

    /// <summary>Double tap: zoom in there, or back to the whole picture.</summary>
    void DoubleTap(Pane p, Point at)
    {
        if (p.S > 1.05) { p.S = 1; p.Cx = p.Cy = 0.5; Render(p); Follow(p); }
        else ZoomAt(p, 2.5, at);
    }

    /// <summary>Zoomed in past the size it was decoded at: load the picture at full size.</summary>
    void LoadFullIfZoomed(Pane p)
    {
        if (p.S < 1.6 || p.Full || p.Item is not { } item) return;
        p.Full = true;
        var path = item.Path;
        Task.Run(() => PhotoLibrary.Load(path, 0)).ContinueWith(t =>
        {
            if (t.Status != TaskStatus.RanToCompletion || t.Result is not { } big || p.Item?.Path != path) return;
            p.Img.Source = big;
            p.Natural = new Size(big.PixelWidth, big.PixelHeight);
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    // ───────── buttons and keys ─────────

    void ToggleLinked()
    {
        _linked = !_linked;
        SetLinkedLook();
        if (_linked) Follow(_a);
        LinkedChanged?.Invoke(_linked);
    }

    void SetLinkedLook()
    {
        _sync.SetAccent(_linked);
        _sync.GlyphText = _linked ? "" : "";
        AutomationProperties.SetName(_sync, _linked ? "Linked zoom on: both photos zoom together" : "Linked zoom off: each photo zooms on its own");
        _sync.ToolTip = AutomationProperties.GetName(_sync);
    }

    void Swap()
    {
        if (_a.Item is not { } a || _b.Item is not { } b) return;
        (_a.S, _b.S) = (_b.S, _a.S);
        (_a.Cx, _b.Cx) = (_b.Cx, _a.Cx);
        (_a.Cy, _b.Cy) = (_b.Cy, _a.Cy);
        Show(_a, b);
        Show(_b, a);
    }

    /// <summary>The second photo steps to the next or previous one in the library (or album).</summary>
    void Step(int delta)
    {
        if (_b.Item is not { } cur || _items.Count == 0) return;
        int i = -1;
        for (int k = 0; k < _items.Count; k++) if (string.Equals(_items[k].Path, cur.Path, StringComparison.OrdinalIgnoreCase)) { i = k; break; }
        int next = i < 0 ? 0 : i + delta;
        if (next < 0 || next >= _items.Count) return;
        if (_a.Item is { } a && string.Equals(_items[next].Path, a.Path, StringComparison.OrdinalIgnoreCase)) next += delta; // skip the one already on the other side
        if (next < 0 || next >= _items.Count) return;
        Show(_b, _items[next]);
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        if (!IsOpen) return;
        switch (e.Key)
        {
            case Key.Right or Key.Down or Key.PageDown: Step(1); break;
            case Key.Left or Key.Up or Key.PageUp: Step(-1); break;
            case Key.Escape or Key.Back: Close(); break;
            case Key.L: ToggleLinked(); break;
            case Key.X: Swap(); break;
            case Key.OemPlus or Key.Add: ZoomAt(_a, 1.25, new Point(_a.Host.ActualWidth / 2, _a.Host.ActualHeight / 2)); break;
            case Key.OemMinus or Key.Subtract: ZoomAt(_a, 0.8, new Point(_a.Host.ActualWidth / 2, _a.Host.ActualHeight / 2)); break;
            case Key.D0 or Key.NumPad0: foreach (var p in new[] { _a, _b }) { p.S = 1; p.Cx = p.Cy = 0.5; Render(p); } break;
            default: return;
        }
        e.Handled = true;
    }
}
