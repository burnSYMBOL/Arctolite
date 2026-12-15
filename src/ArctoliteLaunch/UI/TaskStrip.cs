using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Arctolite.Core.Settings;
using Arctolite.Platform;

namespace Arctolite.UI;

/// <summary>
/// A big, touch-friendly taskbar along the very bottom of the launcher: one button per open window.
/// Tap to switch, swipe sideways to scroll, drag a button up to snap it (or drop on Close), tap × to close, touch and hold
/// (or right-click) for more. The first button opens the full window switcher with live previews.
/// </summary>
public sealed class TaskStrip : Grid
{
    sealed class Item : Border
    {
        public IntPtr Handle;
        public WindowInfo Info = null!;
        public string Key = "";
        public List<WindowInfo> Windows = new();
        public readonly Border Badge = new() { MinWidth = 18, Height = 18, CornerRadius = new CornerRadius(9), Background = Theme.AccentBrush, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(-6, 2, 0, 0), Padding = new Thickness(4, 0, 4, 0), Visibility = Visibility.Collapsed, IsHitTestVisible = false };
        public readonly TextBlock BadgeText = new() { FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Theme.OnAccent, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        public readonly Image Icon = new() { Width = 30, Height = 30, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        public readonly TextBlock Title = Ui.Text("", 14, Theme.Text, FontWeights.SemiBold);
        public readonly Border Underline = new() { Height = 3, CornerRadius = new CornerRadius(2), Width = 28, Background = Theme.AccentBrush, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, -6), Visibility = Visibility.Hidden };
        public readonly TranslateTransform Move = new();
        public GlassButton Close = null!;
        /// <summary>The window you used last: the accent glow goes round it (Settings › Appearance, on by default).</summary>
        public bool Current;
        readonly GlowHalo _halo;

        public Item() => _halo = AccentGlow.Create(this, () => Current && AccentGlow.TaskbarGlow);

        public void SetCurrent(bool on)
        {
            Underline.Visibility = on ? Visibility.Visible : Visibility.Hidden;
            if (Current == on) return;
            Current = on;
            // The glowing button sits above its neighbours, so their backgrounds never cover its glow.
            Panel.SetZIndex(this, on ? 1 : 0);
            InvalidateVisual();
            AccentFx.Refresh();
        }

        protected override void OnRender(DrawingContext dc)
        {
            _halo.Render(dc, RenderSize, CornerRadius.TopLeft);
            base.OnRender(dc);
        }

        /// <summary>The glow drawn outside the button isn't part of it: only the button itself takes clicks and taps.</summary>
        protected override HitTestResult? HitTestCore(PointHitTestParameters p) =>
            !new Rect(RenderSize).Contains(p.HitPoint) ? null : base.HitTestCore(p);
    }

    /// <summary>Space between window buttons (half on each side of every button).</summary>
    const double Gap = 12;
    /// <summary>
    /// The room kept at both ends of the row of window buttons, so the current button's glow (which reaches
    /// <see cref="Arctolite.Core.Tints.AccentGlowLogic.Room"/>) isn't cut off by the viewport's edge or tucked under the
    /// Windows button or the tray button.
    /// </summary>
    static double EndRoom => Arctolite.Core.Tints.AccentGlowLogic.Room - Gap / 2;
    static Thickness ItemMargin(bool vertical) => vertical ? new Thickness(0, Gap / 2, 0, Gap / 2) : new Thickness(Gap / 2, 0, Gap / 2, 0);

    readonly GlassPanel _bar = new() { CornerRadius = new CornerRadius(22), Padding = new Thickness(8), Background = Theme.HomeSurface, BorderBrush = Theme.GlassStroke, BorderThickness = new Thickness(1) };
    readonly Canvas _viewport = new();
    readonly StackPanel _row = new() { Orientation = Orientation.Horizontal };
    readonly TranslateTransform _scrollX = new();
    readonly GlassButton _all;
    readonly TextBlock _empty;
    readonly List<Item> _items = new();
    readonly DispatcherTimer _hold = new();
    double _scroll;

    Item? _pressed;
    Point _down;
    bool _panning, _held, _swiping, _pressTouch, _releasing, _panAnchored;
    double _panStart;
    int _longPressMs = 450;
    double _threshold = 12;

    double ItemW = 230, ItemH = 58;
    bool _titles = true;
    /// <summary>Which screen edge the bar runs along; on the left or right it's a column.</summary>
    WindowBarSide _side = WindowBarSide.Bottom;
    bool Vertical => _side is WindowBarSide.Left or WindowBarSide.Right;
    readonly DockPanel _dock = new() { LastChildFill = true };
    readonly Grid _host = new();
    /// <summary>The direction "into the screen" (a button dragged this way snaps its window).</summary>
    Vector Inward => _side switch { WindowBarSide.Top => new Vector(0, 1), WindowBarSide.Left => new Vector(1, 0), WindowBarSide.Right => new Vector(-1, 0), _ => new Vector(0, -1) };
    double Along(Vector v) => Vertical ? v.Y : v.X;

    public event Action<IntPtr>? WindowChosen;
    /// <summary>Hold / right-click: the window(s) behind a button (a group has several).</summary>
    public event Action<IReadOnlyList<WindowInfo>, Rect>? ContextRequested;
    /// <summary>Tap on a group with several windows: let the user pick one.</summary>
    public event Action<IReadOnlyList<WindowInfo>, Rect>? GroupRequested;
    /// <summary>Touch snap: a button was dragged up (root coordinates). Ended with null = cancelled.</summary>
    public event Action<WindowInfo, Point>? SnapDragStarted;
    public event Action<Point>? SnapDragMoved;
    public event Action<Point?>? SnapDragEnded;
    /// <summary>App name for a window (used for group buttons).</summary>
    public Func<WindowInfo, string?>? AppName { get; set; }
    public bool Group { get; set; }
    public event Action? SwitcherRequested;
    public event Action? MenuDismissRequested;
    /// <summary>The button at the right end: show the system tray (notification-area icons).</summary>
    public event Action? TrayRequested;
    readonly GlassButton _tray;
    public FrameworkElement? Root { get; set; }

    // ───────── resize grip: drag the bar's inner edge to make it bigger or smaller ─────────
    readonly Border _grip = new() { Background = Brushes.Transparent, Visibility = Visibility.Visible };
    readonly Border _gripPill = new() { CornerRadius = new CornerRadius(3), Background = Theme.SubText, Opacity = 0.55, IsHitTestVisible = false };
    Point _gripDown;
    double _gripStartH, _gripStartW;
    /// <summary>Dragged to a new size: (height, button width), live while dragging.</summary>
    public event Action<double, double>? Resized;
    /// <summary>The resize drag ended (save now).</summary>
    public event Action? ResizeFinished;

    void SetupGrip()
    {
        _grip.Child = _gripPill;
        AutomationProperties.SetName(_grip, "Resize the window bar");
        _grip.ToolTip = "Drag to make the window bar bigger or smaller";
        _grip.MouseEnter += (_, _) => _gripPill.Opacity = 0.9;
        _grip.MouseLeave += (_, _) => { if (!_grip.IsMouseCaptured) _gripPill.Opacity = 0.55; };
        _grip.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            _gripDown = e.GetPosition(Root ?? this); // the bar itself moves as it grows
            _gripStartH = ItemH;
            _gripStartW = ItemW;
            _grip.CaptureMouse();
        };
        _grip.MouseMove += (_, e) =>
        {
            if (!_grip.IsMouseCaptured) return;
            var d = e.GetPosition(Root ?? this) - _gripDown;
            double inward = d.X * Inward.X + d.Y * Inward.Y;
            double h = _gripStartH, w = _titles ? _gripStartW : _gripStartH + 12;
            if (Vertical && _titles) w = Math.Clamp(_gripStartW + inward, 120, 420);
            else h = Math.Clamp(_gripStartH + inward, 40, 110);
            Resized?.Invoke(h, _titles ? w : double.NaN); // icon-only buttons: the saved width stays as it was
        };
        _grip.MouseLeftButtonUp += (_, e) => { e.Handled = true; if (_grip.IsMouseCaptured) _grip.ReleaseMouseCapture(); };
        _grip.LostMouseCapture += (_, _) => { _gripPill.Opacity = 0.55; ResizeFinished?.Invoke(); };
        Children.Add(_grip);
        PlaceGrip();
    }

    void PlaceGrip()
    {
        bool v = Vertical;
        _grip.Width = v ? 18 : 64;
        _grip.Height = v ? 64 : 18;
        _gripPill.Width = v ? 5 : 40;
        _gripPill.Height = v ? 40 : 5;
        _grip.Cursor = v ? Cursors.SizeWE : Cursors.SizeNS;
        (_grip.HorizontalAlignment, _grip.VerticalAlignment, _grip.Margin) = _side switch
        {
            WindowBarSide.Top => (HorizontalAlignment.Center, VerticalAlignment.Bottom, new Thickness(0, 0, 0, -12)),
            WindowBarSide.Left => (HorizontalAlignment.Right, VerticalAlignment.Center, new Thickness(0, 0, -12, 0)),
            WindowBarSide.Right => (HorizontalAlignment.Left, VerticalAlignment.Center, new Thickness(-12, 0, 0, 0)),
            _ => (HorizontalAlignment.Center, VerticalAlignment.Top, new Thickness(0, -12, 0, 0)),
        };
    }

    public TaskStrip()
    {
        VerticalAlignment = VerticalAlignment.Bottom;
        Margin = new Thickness(14, 0, 14, 10);
        AutomationProperties.SetName(this, "Open windows");

        _all = new GlassButton(Glyph.TaskView, "Windows", glyphSize: 18) { Height = ItemH, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(_all, "Show all windows with previews");
        _all.Click += () => SwitcherRequested?.Invoke();

        _empty = Ui.Text("No other windows are open", 14, Theme.SubText);
        _empty.Margin = new Thickness(20, 0, 0, 0);

        _row.RenderTransform = _scrollX;
        _row.Margin = new Thickness(EndRoom, 0, EndRoom, 0);
        _viewport.Children.Add(_row);
        _viewport.Height = ItemH;
        var dock = _dock;
        DockPanel.SetDock(_all, Dock.Left);
        dock.Children.Add(_all);
        // Right end, like the corner of the Windows taskbar: the system tray.
        _tray = new GlassButton("\uE70E", null, circle: true, glyphSize: 16) { Height = ItemH, Width = ItemH, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(_tray, "System tray: show the notification-area icons");
        _tray.ToolTip = "System tray icons";
        _tray.Click += () => TrayRequested?.Invoke();
        DockPanel.SetDock(_tray, Dock.Right);
        dock.Children.Add(_tray);
        var host = _host;
        host.Children.Add(_viewport);
        host.Children.Add(_empty);
        dock.Children.Add(host);
        _bar.Child = dock;
        Children.Add(_bar);

        host.SizeChanged += (_, _) => { SizeViewport(); Clamp(); };
        _row.SizeChanged += (_, _) => Clamp();
        _hold.Tick += (_, _) => { _hold.Stop(); OnHold(); };
        Stylus.SetIsPressAndHoldEnabled(this, false);
        SetupGrip();
    }

    /// <summary>Clip along the bar only, so a button dragged into the screen stays visible.</summary>
    void SizeViewport()
    {
        if (Vertical)
        {
            _viewport.Width = ItemW;
            _viewport.Height = _host.ActualHeight;
            _viewport.Clip = new RectangleGeometry(new Rect(-400, 0, ItemW + 800, Math.Max(0, _host.ActualHeight)));
        }
        else
        {
            _viewport.Width = _host.ActualWidth;
            _viewport.Height = ItemH;
            _viewport.Clip = new RectangleGeometry(new Rect(0, -400, Math.Max(0, _host.ActualWidth), ItemH + 800));
        }
    }

    /// <summary>Along the bottom (the default), the top, or down the left or right side of the screen.</summary>
    public void SetSide(WindowBarSide side)
    {
        _side = side;
        bool v = Vertical;
        _row.Orientation = v ? Orientation.Vertical : Orientation.Horizontal;
        _scrollX.X = _scrollX.Y = 0;
        _scroll = 0;
        HorizontalAlignment = side switch { WindowBarSide.Left => HorizontalAlignment.Left, WindowBarSide.Right => HorizontalAlignment.Right, _ => HorizontalAlignment.Stretch };
        VerticalAlignment = side switch { WindowBarSide.Top => VerticalAlignment.Top, WindowBarSide.Bottom => VerticalAlignment.Bottom, _ => VerticalAlignment.Stretch };
        Margin = side switch
        {
            WindowBarSide.Top => new Thickness(14, 10, 14, 0),
            WindowBarSide.Left => new Thickness(10, 14, 0, 14),
            WindowBarSide.Right => new Thickness(0, 14, 10, 14),
            _ => new Thickness(14, 0, 14, 10),
        };
        DockPanel.SetDock(_all, v ? Dock.Top : Dock.Left);
        DockPanel.SetDock(_tray, v ? Dock.Bottom : Dock.Right);
        _row.Margin = v ? new Thickness(0, EndRoom, 0, EndRoom) : new Thickness(EndRoom, 0, EndRoom, 0);
        _empty.TextWrapping = v ? TextWrapping.Wrap : TextWrapping.NoWrap;
        _empty.Margin = v ? new Thickness(4, 20, 4, 0) : new Thickness(20, 0, 0, 0);
        _empty.VerticalAlignment = v ? VerticalAlignment.Top : VerticalAlignment.Center;
        foreach (var it in _items) it.Margin = ItemMargin(v);
        PlaceGrip();
        ApplySizes();
    }

    void ApplySizes()
    {
        bool v = Vertical;
        _all.Height = ItemH;
        _all.Width = v ? ItemW : double.NaN;
        _tray.Height = _tray.Width = ItemH;
        _tray.HorizontalAlignment = v ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
        _empty.MaxWidth = v ? ItemW : double.PositiveInfinity;
        SizeViewport();
        foreach (var it in _items) SizeItem(it);
        Clamp();
    }

    public void Configure(int longPressMs, double dragThreshold, double height = 58, double buttonWidth = 230, bool titles = true)
    {
        _longPressMs = longPressMs;
        _threshold = dragThreshold;
        ItemH = height;
        _titles = titles;
        ItemW = titles ? buttonWidth : height + 12;
        ApplySizes();
    }

    void SizeItem(Item it)
    {
        it.Width = ItemW;
        it.Height = ItemH;
        double icon = Math.Clamp(ItemH * 0.52, 20, 48);
        it.Icon.Width = it.Icon.Height = icon;
        it.Icon.Margin = new Thickness(0, 0, _titles ? 10 : 0, 0);
        it.Title.Visibility = _titles ? Visibility.Visible : Visibility.Collapsed;
        it.Close.Visibility = _titles && it.Windows.Count <= 1 ? Visibility.Visible : Visibility.Collapsed;
        it.Padding = _titles ? new Thickness(12, 0, 6, 0) : new Thickness(6, 0, 6, 0);
        it.Icon.HorizontalAlignment = _titles ? HorizontalAlignment.Left : HorizontalAlignment.Center;
        it.ToolTip = _titles ? null : it.Title.Text;
    }

    /// <summary>Shows the current windows. Keeps first-seen order (like a taskbar) so buttons don't jump around.</summary>
    /// <summary>A finger (or the mouse) is holding an item: <see cref="Update"/> skips reshuffling until it's let go.</summary>
    public bool Holding => _pressed is not null;

    public void Update(IReadOnlyList<WindowInfo> windows)
    {
        if (_pressed is not null) return; // don't reshuffle under a finger
        // One entry per window, or per app when grouping (windows arrive most-recent first).
        var entries = new List<(string key, List<WindowInfo> wins)>();
        foreach (var w in windows)
        {
            var key = Group ? "g:" + (w.AppUserModelId ?? w.ExePath ?? w.Handle.ToString()) : "w:" + w.Handle;
            var e = entries.FirstOrDefault(x => x.key == key);
            if (e.key is null) entries.Add((key, new List<WindowInfo> { w }));
            else e.wins.Add(w);
        }
        var keys = entries.Select(e => e.key).ToHashSet();
        foreach (var gone in _items.Where(i => !keys.Contains(i.Key)).ToList())
        {
            _items.Remove(gone);
            _row.Children.Remove(gone);
        }
        foreach (var (key, wins) in entries)
        {
            var w = wins[0];
            var it = _items.FirstOrDefault(i => i.Key == key);
            if (it is null)
            {
                it = MakeItem(w);
                it.Key = key;
                _items.Add(it);
                _row.Children.Add(it);
            }
            it.Windows = wins;
            it.Info = w;
            it.Handle = w.Handle;
            bool many = wins.Count > 1;
            it.Title.Text = many ? (AppName?.Invoke(w) ?? w.Title) : w.Title;
            it.BadgeText.Text = wins.Count.ToString();
            it.Badge.Visibility = many ? Visibility.Visible : Visibility.Collapsed;
            SizeItem(it);
            AutomationProperties.SetName(it, many ? $"{it.Title.Text}, {wins.Count} windows" : w.Title);
            it.Icon.Source ??= WindowService.Icon(w);
        }
        // The window you used last (first in Z-order) gets the accent underline.
        var last = windows.Count > 0 ? windows[0].Handle : IntPtr.Zero;
        foreach (var i in _items) i.SetCurrent(i.Windows.Any(x => x.Handle == last));
        _empty.Visibility = _items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Clamp();
    }

    Item MakeItem(WindowInfo w)
    {
        var it = new Item
        {
            Handle = w.Handle, Info = w, Width = ItemW, Height = ItemH, Margin = ItemMargin(Vertical), CornerRadius = new CornerRadius(16),
            Background = Theme.Hover, Padding = new Thickness(12, 0, 6, 0), Cursor = Cursors.Hand, RenderTransform = null,
        };
        it.RenderTransform = it.Move;
        it.Close = new GlassButton(Glyph.Close, null, circle: true, glyphSize: 11) { MinWidth = 36, MinHeight = 36, Width = 36, Height = 36, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(it.Close, "Close " + w.Title);
        it.Close.Click += () => CloseWindow(it);
        var d = new DockPanel();
        DockPanel.SetDock(it.Icon, Dock.Left);
        DockPanel.SetDock(it.Close, Dock.Right);
        d.Children.Add(it.Icon);
        d.Children.Add(it.Close);
        d.Children.Add(it.Title);
        var g = new Grid();
        g.Children.Add(d);
        g.Children.Add(it.Underline);
        it.Badge.Child = it.BadgeText;
        g.Children.Add(it.Badge);
        it.Child = g;
        return it;
    }

    void CloseWindow(Item it)
    {
        WindowService.Close(it.Handle);
        Anim.Fade(it, 0.35, 160);
        // If it really closed, the next refresh removes it; if it asked "Save changes?", it stays (faded back in).
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
        t.Tick += (_, _) => { t.Stop(); if (WindowService.Exists(it.Handle)) Anim.Fade(it, 1, 160); else { _items.Remove(it); _row.Children.Remove(it); Clamp(); } };
        t.Start();
    }

    // ───────── scrolling ─────────

    double MaxScroll => Math.Max(0, Vertical
        ? _row.ActualHeight + _row.Margin.Top + _row.Margin.Bottom - _viewport.ActualHeight
        : _row.ActualWidth + _row.Margin.Left + _row.Margin.Right - _viewport.ActualWidth);

    void SetScroll(double x)
    {
        _scroll = Math.Clamp(x, 0, MaxScroll);
        if (Vertical) { _scrollX.X = 0; _scrollX.Y = -_scroll; }
        else { _scrollX.Y = 0; _scrollX.X = -_scroll; }
        UpdateFades();
    }

    void Clamp() => SetScroll(_scroll);

    public void ScrollBy(double delta) => SetScroll(_scroll + delta);

    void UpdateFades()
    {
        bool left = _scroll > 1, right = _scroll < MaxScroll - 1;
        if (!left && !right) { _viewport.OpacityMask = null; return; }
        var b = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = Vertical ? new Point(0, 1) : new Point(1, 0) };
        b.GradientStops.Add(new GradientStop(left ? Colors.Transparent : Colors.Black, 0));
        b.GradientStops.Add(new GradientStop(Colors.Black, 0.05));
        b.GradientStops.Add(new GradientStop(Colors.Black, 0.95));
        b.GradientStops.Add(new GradientStop(right ? Colors.Transparent : Colors.Black, 1));
        _viewport.OpacityMask = b;
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        e.Handled = true;
        ScrollBy(-e.Delta);
    }

    // ───────── input ─────────

    Item? ItemAt(Point rowPoint) => _items.FirstOrDefault(i =>
    {
        var o = i.TranslatePoint(new Point(0, 0), _row);
        return Vertical ? rowPoint.Y >= o.Y && rowPoint.Y < o.Y + i.ActualHeight : rowPoint.X >= o.X && rowPoint.X < o.X + i.ActualWidth;
    });

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (!InViewport(e.GetPosition(_viewport))) return;
        e.Handled = true;
        _pressed = ItemAt(e.GetPosition(_row));
        _down = e.GetPosition(this);
        _pressTouch = Ui.FromTouch(e);
        _panning = _held = _swiping = _releasing = _panAnchored = false;
        _panStart = _scroll;
        CaptureMouse();
        if (_pressed is not null)
        {
            _pressed.Background = Theme.Pressed;
            _hold.Interval = TimeSpan.FromMilliseconds(_longPressMs);
            _hold.Start();
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!IsMouseCaptured) return;
        var d = e.GetPosition(this) - _down;
        if (!_panning && !_swiping)
        {
            if (d.Length < (_pressTouch ? _threshold : 6)) return;
            _hold.Stop();
            if (_held) MenuDismissRequested?.Invoke();
            double inward = d.X * Inward.X + d.Y * Inward.Y;
            if (_pressed is not null && inward > Math.Abs(Along(d)) * 1.2)
            {
                _swiping = true; // drag into the screen: snap layouts (or the Close zone)
                if (Root is not null) SnapDragStarted?.Invoke(_pressed.Info, TranslatePoint(e.GetPosition(this), Root));
            }
            else _panning = true;
            if (_pressed is not null) _pressed.Background = Theme.Hover;
        }
        if (_panning && _panStart >= 0 && !_panAnchored) { _panAnchored = true; _down = e.GetPosition(this); d = new Vector(); }
        if (_panning) SetScroll(_panStart - Along(d));
        else if (_swiping && _pressed is not null)
        {
            Anim.Set(_pressed, OpacityProperty, 0.35);
            if (Root is not null) SnapDragMoved?.Invoke(TranslatePoint(e.GetPosition(this), Root));
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!IsMouseCaptured) return;
        e.Handled = true;
        var it = _pressed;
        var d = e.GetPosition(this) - _down;
        bool panning = _panning, swiping = _swiping, held = _held;
        _releasing = true;
        ReleaseMouseCapture();
        if (it is null) return;
        if (swiping)
        {
            Anim.Fade(it, 1, 160);
            SnapDragEnded?.Invoke(Root is not null ? TranslatePoint(e.GetPosition(this), Root) : null);
            return;
        }
        if (panning || held) return;
        if (it.Windows.Count > 1 && Root is not null && PresentationSource.FromVisual(it) is not null)
        {
            GroupRequested?.Invoke(it.Windows, it.TransformToAncestor(Root).TransformBounds(new Rect(it.RenderSize)));
            return;
        }
        WindowChosen?.Invoke(it.Handle);
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        _hold.Stop();
        if (_pressed is { } p)
        {
            p.Background = Theme.Hover;
            // Capture lost some other way (launcher hid, touch cancelled): put the button back.
            if (!_releasing)
            {
                Anim.To(p.Move, TranslateTransform.YProperty, 0, 200, Anim.Spring);
                Anim.Fade(p, 1, 160);
                if (_swiping) SnapDragEnded?.Invoke(null);
            }
        }
        _pressed = null;
        _releasing = false;
    }

    bool InViewport(Point vp) => vp.X >= 0 && vp.X <= _viewport.ActualWidth && vp.Y >= 0 && vp.Y <= _viewport.ActualHeight;

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        if (!InViewport(e.GetPosition(_viewport))) return;
        var it = ItemAt(e.GetPosition(_row));
        if (it is null) return;
        e.Handled = true;
        RequestMenu(it);
    }

    void OnHold()
    {
        if (_pressed is null || _panning || _swiping) return;
        _held = true;
        _pressed.Background = Theme.Hover;
        RequestMenu(_pressed);
    }

    void RequestMenu(Item it)
    {
        if (Root is null || PresentationSource.FromVisual(it) is null) return;
        try { ContextRequested?.Invoke(it.Windows.Count > 0 ? it.Windows : new List<WindowInfo> { it.Info }, it.TransformToAncestor(Root).TransformBounds(new Rect(it.RenderSize))); }
        catch { }
    }
}
