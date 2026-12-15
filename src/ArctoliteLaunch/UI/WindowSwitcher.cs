using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Arctolite.Platform;

namespace Arctolite.UI;

/// <summary>
/// Full-screen window switcher with live previews (DWM thumbnails, drawn by Windows itself, so they stay live and
/// cost almost nothing). Tap a window to switch to it, swipe it up or tap × to close it, Esc or tap outside to go back.
/// </summary>
public sealed class WindowSwitcher : Grid
{
    sealed class Card : GlassPanel
    {
        public WindowInfo Info = null!;
        public readonly Border Thumb = new() { Background = new SolidColorBrush(Color.FromArgb(0x30, 0, 0, 0)), CornerRadius = new CornerRadius(10) };
        public readonly TranslateTransform Move = new();
        public IntPtr Handle;
        public double Aspect = 16 / 10.0;
    }

    readonly Canvas _canvas = new();
    readonly TextBlock _title, _emptyText;
    readonly List<Card> _cards = new();
    readonly DispatcherTimer _settle = new() { Interval = TimeSpan.FromMilliseconds(200) };
    Window? _window;
    IntPtr _hwnd;
    int _selected = -1;
    Card? _pressed;
    Point _down;
    bool _dragging;

    const double Gap = 28, HeaderH = 46, TopArea = 110, BottomArea = 70, SideMargin = 60;

    public bool IsOpen => Visibility == Visibility.Visible;
    /// <summary>Raised with the window to switch to. The host brings it forward and hides the launcher.</summary>
    public event Action<IntPtr>? WindowChosen;
    public event Action? Closed;
    /// <summary>A window didn't close (it's probably asking to save). The host should show it.</summary>
    public event Action<IntPtr>? CloseBlocked;

    public WindowSwitcher()
    {
        Visibility = Visibility.Collapsed;
        Background = new SolidColorBrush(Color.FromArgb(0x70, 0, 0, 0));
        Focusable = true;
        _title = Ui.Text("Open windows", 28, Brushes.White, FontWeights.SemiBold);
        _title.HorizontalAlignment = HorizontalAlignment.Center;
        _title.VerticalAlignment = VerticalAlignment.Top;
        _title.Margin = new Thickness(0, 40, 0, 0);
        _emptyText = Ui.Text("No other windows are open.", 18, Brushes.White);
        _emptyText.HorizontalAlignment = HorizontalAlignment.Center;
        _emptyText.VerticalAlignment = VerticalAlignment.Center;
        var close = new GlassButton(Glyph.Close, null, circle: true) { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 36, 40, 0) };
        AutomationProperties.SetName(close, "Close window switcher");
        close.Click += () => Close();
        Children.Add(_canvas);
        Children.Add(_title);
        Children.Add(_emptyText);
        Children.Add(close);
        _settle.Tick += (_, _) => { _settle.Stop(); PlaceThumbnails(); };
        SizeChanged += (_, _) => { if (IsOpen) { LayoutCards(); PlaceThumbnails(); } };
        AutomationProperties.SetName(this, "Open windows");
    }

    Action<IntPtr>? _pick;

    /// <summary>
    /// Opens the switcher. With <paramref name="pick"/>, it's a chooser (e.g. "pick a window for the other half"):
    /// the chosen window goes to <paramref name="pick"/> instead of being switched to.
    /// </summary>
    public void Open(Window host, string? title = null, IntPtr exclude = default, Action<IntPtr>? pick = null)
    {
        _window = host;
        _pick = pick;
        _customTitle = title;
        _exclude = exclude;
        _hwnd = new WindowInteropHelper(host).Handle;
        ClearThumbnails();
        _canvas.Children.Clear();
        _cards.Clear();
        List<WindowInfo> windows;
        try { windows = WindowTracker.Resync(); } // a full scan on open (3.18: also refreshes the live cache)
        catch (Exception ex) { Services.Log.Error("Window list failed", ex); windows = new(); }
        foreach (var w in windows.Where(w => w.Handle != _exclude).Take(30)) _cards.Add(MakeCard(w));
        foreach (var c in _cards) _canvas.Children.Add(c);
        _emptyText.Visibility = _cards.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _title.Text = _customTitle ?? (_cards.Count == 0 ? "Open windows" : $"Open windows ({_cards.Count})");
        Visibility = Visibility.Visible;
        Opacity = 0;
        Anim.Fade(this, 1, 160);
        _selected = _cards.Count > 0 ? 0 : -1;
        UpdateLayout();
        LayoutCards();
        // Live previews are drawn by DWM on top of our content; add them once the fade-in has settled.
        foreach (var c in _cards) c.Handle = WindowService.RegisterThumbnail(_hwnd, c.Info.Handle);
        foreach (var c in _cards)
        {
            var (sw, sh) = WindowService.ThumbnailSourceSize(c.Handle);
            if (sw > 0 && sh > 0) c.Aspect = sw / (double)sh;
        }
        LayoutCards();
        _settle.Stop();
        _settle.Start();
        Focus();
        Keyboard.Focus(this);
        Highlight();
    }

    public void Close(bool animate = true)
    {
        if (!IsOpen) return;
        _settle.Stop();
        ClearThumbnails();
        if (animate) Anim.FadeOut(this, 140); else Visibility = Visibility.Collapsed;
        Closed?.Invoke();
    }

    void ClearThumbnails()
    {
        foreach (var c in _cards) { WindowService.UnregisterThumbnail(c.Handle); c.Handle = IntPtr.Zero; }
    }

    Card MakeCard(WindowInfo w)
    {
        var c = new Card
        {
            Info = w, CornerRadius = new CornerRadius(18), Background = Theme.GlassStrong, BorderBrush = Theme.GlassStroke, BorderThickness = new Thickness(1),
            Padding = new Thickness(10), RenderTransform = null, Cursor = Cursors.Hand, SampleBackdrop = false,
        };
        c.RenderTransform = c.Move;
        var g = new DockPanel();
        var head = new DockPanel { Height = HeaderH - 10, Margin = new Thickness(2, 0, 0, 8) };
        var icon = new Image { Width = 24, Height = 24, Source = WindowService.Icon(w), Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        var x = new GlassButton(Glyph.Close, null, circle: true, glyphSize: 12) { MinWidth = 32, MinHeight = 32, Width = 32, Height = 32 };
        AutomationProperties.SetName(x, "Close " + w.Title);
        x.Click += () => CloseWindow(c);
        DockPanel.SetDock(icon, Dock.Left);
        DockPanel.SetDock(x, Dock.Right);
        head.Children.Add(icon);
        head.Children.Add(x);
        head.Children.Add(Ui.Text(w.Title, 14, Theme.Text, FontWeights.SemiBold));
        DockPanel.SetDock(head, Dock.Top);
        g.Children.Add(head);
        g.Children.Add(c.Thumb);
        c.Child = g;
        AutomationProperties.SetName(c, w.Title);
        c.MouseLeftButtonDown += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject d && IsInside(d, x)) return;
            e.Handled = true;
            _pressed = c; _down = e.GetPosition(this); _dragging = false; _mode = DragMode.None;
            _track.Clear();
            _track.Add((Environment.TickCount64, _down));
            c.CaptureMouse();
        };
        c.MouseMove += (_, e) =>
        {
            if (_pressed != c || !c.IsMouseCaptured) return;
            var p = e.GetPosition(this);
            var d = p - _down;
            _track.Add((Environment.TickCount64, p));
            if (_track.Count > 8) _track.RemoveAt(0);
            if (!_dragging && d.Length > 10)
            {
                _dragging = true;
                // Straight up: close it, like a phone. Any other direction: carry it to a side of the screen to split.
                _mode = d.Y < 0 && Math.Abs(d.Y) > Math.Abs(d.X) * 1.2 || _pick is not null ? DragMode.Close : DragMode.Split;
                Panel.SetZIndex(c, 10);
                if (_mode == DragMode.Split) ShowSplitZones(c);
            }
            if (!_dragging) return;
            if (_mode == DragMode.Close)
            {
                Anim.Set(c.Move, TranslateTransform.XProperty, 0);
                Anim.Set(c.Move, TranslateTransform.YProperty, Math.Min(0, d.Y) + (d.Y > 0 ? d.Y * 0.15 : 0)); // a little give downward
                c.Opacity = Math.Max(0.3, 1 + Math.Min(0, d.Y) / 400);
            }
            else
            {
                Anim.Set(c.Move, TranslateTransform.XProperty, d.X);
                Anim.Set(c.Move, TranslateTransform.YProperty, d.Y);
                HighlightSplitZone(ZoneAt(p));
            }
            PlaceThumbnail(c);
        };
        c.MouseLeftButtonUp += (_, e) =>
        {
            if (_pressed != c) return;
            e.Handled = true;
            var p = e.GetPosition(this);
            var d = p - _down;
            bool dragged = _dragging;
            var mode = _mode;
            _pressed = null; _dragging = false; _mode = DragMode.None;
            c.ReleaseMouseCapture();
            Panel.SetZIndex(c, 0);
            if (!dragged) { Choose(c); return; }
            if (mode == DragMode.Close)
            {
                // A long drag or a quick flick upward closes it.
                if (d.Y < -120 || (d.Y < -40 && FlickSpeedY() < -0.9)) { FlyAwayAndClose(c); return; }
            }
            else
            {
                var zone = ZoneAt(p);
                HideSplitZones();
                if (zone is { } z) { Split(c, z); return; }
            }
            Anim.To(c.Move, TranslateTransform.XProperty, 0, 220, Anim.Spring);
            Anim.To(c.Move, TranslateTransform.YProperty, 0, 220, Anim.Spring, () => PlaceThumbnail(c));
            c.Opacity = 1;
            AnimateThumbnail(c, 240);
        };
        c.LostMouseCapture += (_, _) =>
        {
            if (_pressed != c) return;
            _pressed = null; _dragging = false; _mode = DragMode.None;
            HideSplitZones();
            Anim.Set(c.Move, TranslateTransform.XProperty, 0); Anim.Set(c.Move, TranslateTransform.YProperty, 0);
            c.Opacity = 1;
            PlaceThumbnail(c);
        };
        c.MouseEnter += (_, _) => { _selected = _cards.IndexOf(c); Highlight(); };
        return c;
    }

    static bool IsInside(DependencyObject d, DependencyObject ancestor)
    {
        for (var x = d; x is not null; x = VisualTreeHelper.GetParent(x)) if (x == ancestor) return true;
        return false;
    }

    string? _customTitle;
    IntPtr _exclude;

    enum DragMode { None, Close, Split }
    DragMode _mode;
    readonly List<(long t, Point p)> _track = new();

    /// <summary>Upward speed over the last ~100 ms, in px per ms (negative = up).</summary>
    double FlickSpeedY()
    {
        if (_track.Count < 2) return 0;
        var last = _track[^1];
        var first = _track.LastOrDefault(t => last.t - t.t >= 60);
        if (first == default) first = _track[0];
        double dt = Math.Max(1, last.t - first.t);
        return (last.p.Y - first.p.Y) / dt;
    }

    /// <summary>The card flies up off the screen, then the window is asked to close.</summary>
    void FlyAwayAndClose(Card c)
    {
        double target = -(Canvas.GetTop(c) + c.ActualHeight + 40);
        WindowService.UnregisterThumbnail(c.Handle);
        c.Handle = IntPtr.Zero;
        if (!Anim.Active) { CloseWindow(c); return; }
        Anim.To(c.Move, TranslateTransform.YProperty, target, 200, Anim.EaseIn, () => CloseWindow(c));
        Anim.Fade(c, 0, 200);
    }

    /// <summary>Slides the live preview along with a card's spring-back animation.</summary>
    void AnimateThumbnail(Card c, int ms)
    {
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        long end = Environment.TickCount64 + ms;
        t.Tick += (_, _) => { PlaceThumbnail(c); if (Environment.TickCount64 > end) t.Stop(); };
        t.Start();
    }

    // ───────── drag a preview to a side to split the screen ─────────

    readonly Border _leftZone = SplitZone("Left half"), _rightZone = SplitZone("Right half");
    SnapZone? _hoverZone;

    /// <summary>Raised when a preview is dropped on a side: the host snaps it there and offers the other side.</summary>
    public event Action<IntPtr, SnapZone>? SplitRequested;

    static Border SplitZone(string label)
    {
        var t = Ui.Text(label, 20, Brushes.White, FontWeights.SemiBold);
        t.HorizontalAlignment = HorizontalAlignment.Center;
        t.VerticalAlignment = VerticalAlignment.Center;
        var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var icon = Ui.Icon(Glyph.Layout, 34, Brushes.White);
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        icon.Margin = new Thickness(0, 0, 0, 10);
        sp.Children.Add(icon);
        sp.Children.Add(t);
        sp.Children.Add(new TextBlock { Text = "Drop here", Foreground = Brushes.White, Opacity = 0.75, FontSize = 14, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0) });
        return new Border
        {
            Visibility = Visibility.Collapsed, IsHitTestVisible = false, CornerRadius = new CornerRadius(26), BorderThickness = new Thickness(3),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x90, 0xFF, 0xFF, 0xFF)), Background = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)),
            Child = sp,
        };
    }

    /// <summary>Side zones: the outer 30% of the screen on each side.</summary>
    SnapZone? ZoneAt(Point p) => p.X < ActualWidth * 0.3 ? SnapZone.LeftHalf : p.X > ActualWidth * 0.7 ? SnapZone.RightHalf : null;

    void ShowSplitZones(Card dragged)
    {
        double w = ActualWidth * 0.3 - 24, h = ActualHeight - 2 * 24;
        foreach (var (z, left) in new[] { (_leftZone, 24.0), (_rightZone, ActualWidth * 0.7) })
        {
            z.Width = w; z.Height = h;
            Canvas.SetLeft(z, left); Canvas.SetTop(z, 24);
            Panel.SetZIndex(z, 5);
            if (!_canvas.Children.Contains(z)) _canvas.Children.Add(z);
            Anim.Set(z, OpacityProperty, 0);
            z.Visibility = Visibility.Visible;
            Anim.Fade(z, 1, 140);
        }
        // Live previews are drawn over everything, so dim the others to let the drop zones show through.
        foreach (var c in _cards) if (c != dragged) SetThumbOpacity(c, 70);
        _title.Text = "Drop on a side to split the screen";
    }

    void HighlightSplitZone(SnapZone? zone)
    {
        if (zone == _hoverZone) return;
        _hoverZone = zone;
        _leftZone.Background = zone == SnapZone.LeftHalf ? Theme.AccentBrush : new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF));
        _rightZone.Background = zone == SnapZone.RightHalf ? Theme.AccentBrush : new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF));
    }

    void HideSplitZones()
    {
        _hoverZone = null;
        HighlightSplitZone(null);
        _leftZone.Visibility = Visibility.Collapsed;
        _rightZone.Visibility = Visibility.Collapsed;
        _hoverZone = null;
        foreach (var c in _cards) PlaceThumbnail(c);
        _title.Text = _customTitle ?? (_cards.Count == 0 ? "Open windows" : $"Open windows ({_cards.Count})");
    }

    void SetThumbOpacity(Card c, byte opacity) => PlaceThumbnail(c, opacity);

    void Split(Card c, SnapZone zone)
    {
        var h = c.Info.Handle;
        Close(animate: false);
        SplitRequested?.Invoke(h, zone);
    }

    void Choose(Card c)
    {
        var h = c.Info.Handle;
        var pick = _pick;
        _pick = null;
        Close(animate: false);
        if (pick is not null) pick(h);
        else WindowChosen?.Invoke(h);
    }

    void CloseWindow(Card c)
    {
        WindowService.UnregisterThumbnail(c.Handle);
        c.Handle = IntPtr.Zero;
        WindowService.Close(c.Info.Handle);
        _cards.Remove(c);
        Anim.Fade(c, 0, 180, () => _canvas.Children.Remove(c));
        _title.Text = _cards.Count == 0 ? "Open windows" : $"Open windows ({_cards.Count})";
        _emptyText.Visibility = _cards.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _selected = Math.Min(_selected, _cards.Count - 1);
        LayoutCards();
        _settle.Stop(); _settle.Start();
        // An app with unsaved work shows a "Save changes?" prompt instead of closing. Check back, and if the
        // window is still there, hand it to the host so the prompt isn't hidden behind the launcher.
        var h = c.Info.Handle;
        var check = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        check.Tick += (_, _) =>
        {
            check.Stop();
            if (!WindowService.Exists(h) || !WindowService.IsVisible(h)) return;
            if (IsOpen) Close(animate: false);
            CloseBlocked?.Invoke(h);
        };
        check.Start();
    }

    /// <summary>Largest card size that fits every window on one screen.</summary>
    void LayoutCards()
    {
        int n = _cards.Count;
        if (n == 0 || ActualWidth < 10) return;
        double aw = ActualWidth - SideMargin * 2, ah = ActualHeight - TopArea - BottomArea;
        double bestW = 0; int bestCols = 1;
        for (int cols = 1; cols <= n; cols++)
        {
            int rows = (n + cols - 1) / cols;
            double wByW = (aw - (cols - 1) * Gap) / cols;
            double cardH = (ah - (rows - 1) * Gap) / rows;
            double wByH = (cardH - HeaderH - 20) * 1.6 + 20;
            double w = Math.Min(Math.Min(wByW, wByH), 520);
            if (w > bestW) { bestW = w; bestCols = cols; }
        }
        double cw = Math.Max(140, bestW), thumbH = (cw - 20) / 1.6, ch = thumbH + HeaderH + 20;
        int r = (n + bestCols - 1) / bestCols;
        double totalH = r * ch + (r - 1) * Gap;
        double top = TopArea + Math.Max(0, (ah - totalH) / 2);
        for (int i = 0; i < n; i++)
        {
            int row = i / bestCols, col = i % bestCols;
            int inRow = Math.Min(bestCols, n - row * bestCols);
            double rowW = inRow * cw + (inRow - 1) * Gap;
            double left = (ActualWidth - rowW) / 2;
            var c = _cards[i];
            c.Width = cw; c.Height = ch;
            Canvas.SetLeft(c, left + col * (cw + Gap));
            Canvas.SetTop(c, top + row * (ch + Gap));
        }
        _canvas.UpdateLayout();
    }

    void PlaceThumbnails() { foreach (var c in _cards) PlaceThumbnail(c); }

    void PlaceThumbnail(Card c, byte? opacity = null)
    {
        if (c.Handle == IntPtr.Zero || _window is null || !IsOpen) return;
        if (_window.Content is not FrameworkElement root || c.Thumb.ActualWidth < 2) return;
        try
        {
            var box = c.Thumb.TransformToAncestor(root).TransformBounds(new Rect(c.Thumb.RenderSize));
            // Fit the window's shape inside the preview box.
            double bw = box.Width, bh = box.Height;
            double w = bw, h = bw / c.Aspect;
            if (h > bh) { h = bh; w = bh * c.Aspect; }
            var fit = new Rect(box.X + (bw - w) / 2, box.Y + (bh - h) / 2, w, h);
            var dpi = VisualTreeHelper.GetDpi(_window);
            WindowService.UpdateThumbnail(c.Handle,
                (int)Math.Round(fit.Left * dpi.DpiScaleX), (int)Math.Round(fit.Top * dpi.DpiScaleY),
                (int)Math.Round(fit.Right * dpi.DpiScaleX), (int)Math.Round(fit.Bottom * dpi.DpiScaleY),
                opacity ?? (byte)Math.Clamp(c.Opacity * 255, 0, 255));
        }
        catch { }
    }

    void Highlight()
    {
        for (int i = 0; i < _cards.Count; i++)
        {
            _cards[i].BorderBrush = i == _selected ? Theme.AccentBrush : Theme.GlassStroke;
            _cards[i].BorderThickness = new Thickness(i == _selected ? 3 : 1);
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!IsOpen) return;
        switch (e.Key)
        {
            case Key.Escape: Close(); e.Handled = true; break;
            case Key.Right or Key.Tab when !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift):
                if (_cards.Count > 0) { _selected = (_selected + 1) % _cards.Count; Highlight(); }
                e.Handled = true; break;
            case Key.Left or Key.Tab:
                if (_cards.Count > 0) { _selected = (_selected - 1 + _cards.Count) % _cards.Count; Highlight(); }
                e.Handled = true; break;
            case Key.Enter or Key.Space:
                if (_selected >= 0 && _selected < _cards.Count) Choose(_cards[_selected]);
                e.Handled = true; break;
            case Key.Delete:
                if (_selected >= 0 && _selected < _cards.Count) CloseWindow(_cards[_selected]);
                e.Handled = true; break;
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!e.Handled && (e.OriginalSource == this || e.OriginalSource == _canvas)) Close(); // tap on empty space goes back
    }
}
