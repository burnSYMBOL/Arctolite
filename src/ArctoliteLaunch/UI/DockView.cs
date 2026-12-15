using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Arctolite.Core.Settings;
using Arctolite.ViewModels;
using Arctolite.Services;

namespace Arctolite.UI;

/// <summary>
/// A macOS-style dock: a liquid-glass shelf of favourite apps along the bottom, with magnification under the mouse,
/// a bounce when an app opens, running-app dots, drag to reorder, drag up and away to remove, and a window-switcher
/// button at the end. Mouse and touch both work (touch arrives as promoted mouse input).
/// </summary>
public sealed class DockView : Grid
{
    sealed class Item : Grid
    {
        public string AppId = "";
        public bool IsStack, IsRecent;
        /// <summary>The icon with its plate (glass plate or frosted squircle, like the Home screen).</summary>
        public readonly Grid Icon = new();
        public readonly GlassPanel Plate = new() { SampleBackdrop = false, Visibility = Visibility.Collapsed };
        public readonly Image Img = new() { Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        public readonly Ellipse Dot = new() { Width = 5, Height = 5, Fill = Theme.Text, Visibility = Visibility.Hidden };
        public readonly ScaleTransform Scale = new(1, 1);
        public readonly TranslateTransform Move = new();
        public double Mag = 1;
        /// <summary>3.15: the selection highlight while the item has keyboard focus (made on first focus).</summary>
        public SelectionRing? Ring;
        public double RingRadius;
        public Item()
        {
            Background = Brushes.Transparent;
            // Reachable with Tab (Enter opens it, the menu key shows its menu); a click never moves focus here.
            Focusable = true;
            FocusVisualStyle = null;
            IsKeyboardFocusedChanged += (_, e) =>
            {
                bool on = (bool)e.NewValue;
                if (on && Ring is null)
                {
                    Ring = new SelectionRing { Radius = RingRadius };
                    Icon.Children.Insert(0, Ring); // behind the icon; it draws outside it
                }
                if (Ring is not null) Ring.IsOn = on;
            };
            Icon.VerticalAlignment = VerticalAlignment.Bottom;
            Icon.HorizontalAlignment = HorizontalAlignment.Center;
            Icon.RenderTransformOrigin = new Point(0.5, 1);
            Icon.RenderTransform = new TransformGroup { Children = { Scale, Move } };
            RenderOptions.SetBitmapScalingMode(Img, BitmapScalingMode.HighQuality);
            Icon.Children.Add(Plate);
            Icon.Children.Add(Img);
            Dot.HorizontalAlignment = HorizontalAlignment.Center;
            Dot.VerticalAlignment = VerticalAlignment.Bottom;
            Dot.Margin = new Thickness(0, 0, 0, -9);
            Children.Add(Icon);
            Children.Add(Dot);
        }
    }

    readonly LauncherViewModel _vm;
    readonly GlassPanel _bar = new() { CornerRadius = new CornerRadius(26), Padding = new Thickness(12, 10, 12, 12) };
    readonly StackPanel _row = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom };
    readonly Rectangle _divider = new() { Width = 1, Margin = new Thickness(10, 6, 10, 6), Fill = Theme.GlassStroke };
    readonly GlassButton _switcher;
    readonly TextBlock _empty;
    readonly Canvas _overlay = new() { IsHitTestVisible = false, ClipToBounds = false };
    readonly Border _tip;
    readonly TextBlock _tipText;
    readonly DispatcherTimer _hold = new();
    readonly List<Item> _items = new();   // pinned apps and folder stacks (reorderable)
    readonly List<Item> _recent = new();  // recent apps after the divider
    readonly Rectangle _recentDivider = new() { Width = 1, Margin = new Thickness(8, 6, 8, 6), Fill = Theme.GlassStroke };
    IEnumerable<Item> All => _items.Concat(_recent);
    static readonly Dictionary<string, ImageSource?> FolderIcons = new(StringComparer.OrdinalIgnoreCase);
    HashSet<string> _running = new(StringComparer.OrdinalIgnoreCase);

    Item? _pressed;
    Point _down;
    readonly Canvas _viewport = new();
    readonly TranslateTransform _scrollX = new();
    double _scroll, _panStart;
    bool _pressActive, _panning, _pressTouch;

    /// <summary>More icons than fit: the dock scrolls sideways (swipe, wheel or two-finger scroll).</summary>
    bool Scrollable => (_items.Count + _recent.Count) * (Size + 10) + (_recent.Count > 0 ? 17 : 0) > MaxViewport; // resting width, so magnification can't flip it

    bool InViewport(Point vp) => vp.X >= 0 && vp.X <= _viewport.ActualWidth && vp.Y >= -Size * (MaxMag - 1) - (LiftOnHover ? Size * 0.18 : GrowOnHover ? Size * 0.12 : 0) - 8 && vp.Y <= _viewport.ActualHeight + 16;
    double MaxViewport => Math.Max(Size * 3, (Root?.ActualWidth ?? 1600) - ReservedSides - (_switcher.Visibility == Visibility.Visible ? 200 : 120));
    /// <summary>Width kept for widgets on the sides: the dock scrolls rather than running under them.</summary>
    public double ReservedSides { get; set; }

    public event Action? MenuDismissRequested;

    /// <summary>Hide the dock's own window-switcher button (when the window bar below has one).</summary>
    public bool ShowSwitcherButton
    {
        set { _switcher.Visibility = _divider.Visibility = value ? Visibility.Visible : Visibility.Collapsed; UpdateViewport(); }
    }
    bool _dragging, _held, _removeIntent;
    int _dragIndex;

    double Size => _vm.Data.Settings.Layout.DockIconSize;
    /// <summary>Magnify (like the Mac) at the set size, at least a little even if the old slider was at "Off".</summary>
    double MaxMag => _vm.Data.Settings.Layout.DockHoverEffect == DockHover.Magnify ? Math.Max(1.15, _vm.Data.Settings.Layout.DockMagnification) : 1;
    bool LiftOnHover => _vm.Data.Settings.Layout.DockHoverEffect == DockHover.Lift;
    bool GrowOnHover => _vm.Data.Settings.Layout.DockHoverEffect == DockHover.Grow;
    Item? _grown;

    /// <summary>Grow: the icon under the pointer gets a little bigger (like Home's icons), its neighbours stay put.</summary>
    void Grow(Item? it)
    {
        if (_grown == it) return;
        if (_grown is not null) Anim.Scale(_grown.Scale, 1, 200, Anim.EaseOut);
        _grown = it;
        if (it is not null) Anim.Scale(it.Scale, 1.12, 200, Anim.EaseOut);
    }
    Item? _lifted;

    void Lift(Item? it)
    {
        if (_lifted == it) return;
        if (_lifted is not null) Anim.To(_lifted.Move, TranslateTransform.YProperty, 0, 180, Anim.EaseOut);
        _lifted = it;
        if (it is not null) Anim.To(it.Move, TranslateTransform.YProperty, -Size * 0.18, 180, Anim.EaseOut);
    }

    public event Action<string, FrameworkElement>? AppActivated;
    /// <summary>A folder stack was tapped: fan out its newest files.</summary>
    public event Action<string, Rect>? StackActivated;
    public event Action<string, FrameworkElement, Rect>? ContextRequested;
    public event Action? SwitcherRequested;

    /// <summary>Root element for coordinate conversions (the launcher's root grid).</summary>
    public FrameworkElement? Root { get; set; }

    public DockView(LauncherViewModel vm)
    {
        _vm = vm;
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Bottom;
        Margin = new Thickness(0, 4, 0, 14);
        _bar.Background = Theme.HomeSurface;
        _bar.BorderBrush = Theme.GlassStroke;
        _bar.BorderThickness = new Thickness(1);
        AutomationProperties.SetName(this, "Dock");

        _switcher = new GlassButton(Glyph.TaskView, null, circle: true, glyphSize: 20) { VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(_switcher, "Open windows");
        _switcher.ToolTip = "Open windows";
        _switcher.Click += () => SwitcherRequested?.Invoke();

        _empty = Ui.Text("Drag apps here, or use Add to Dock in an app's menu", 13, Theme.SubText);
        _empty.Margin = new Thickness(8, 0, 4, 0);

        var inner = new StackPanel { Orientation = Orientation.Horizontal };
        _row.RenderTransform = _scrollX;
        _row.HorizontalAlignment = HorizontalAlignment.Left;
        _viewport.Children.Add(_row);
        _row.SizeChanged += (_, _) => UpdateViewport();
        inner.Children.Add(_viewport);
        inner.Children.Add(_empty);
        inner.Children.Add(_divider);
        inner.Children.Add(_switcher);
        _bar.Child = inner;
        Children.Add(_bar);
        // 3.15: the optional accent glow round the dock (Settings › Appearance › Accent glow › Glow on the dock; off by
        // default), drawn by this grid behind the bar, so the glass bar itself stays as it is.
        _barHalo = AccentGlow.Create(this, () => AccentGlow.DockGlow && _bar.IsVisible);
        _bar.SizeChanged += (_, _) => { if (AccentGlow.DockGlow) InvalidateVisual(); BarSizeChanged?.Invoke(); };

        _tipText = Ui.Text("", 13, Theme.Text, FontWeights.SemiBold);
        _tip = Ui.Glass(10, strong: true, shadow: false);
        _tip.Padding = new Thickness(10, 4, 10, 5);
        _tip.Child = _tipText;
        _tip.Visibility = Visibility.Collapsed;
        _overlay.Children.Add(_tip);
        Children.Add(_overlay);

        _hold.Tick += (_, _) => { _hold.Stop(); OnHold(); };
        _vm.DockChanged += Rebuild;
        _vm.Icons.IconReady += id => { foreach (var it in All.Where(i => i.AppId == id)) SetIcon(it); };
        Stylus.SetIsPressAndHoldEnabled(this, false);
    }

    // ───────── content ─────────

    public void Rebuild()
    {
        _row.Children.Clear();
        _items.Clear();
        _recent.Clear();
        foreach (var id in _vm.Dock)
        {
            bool stack = LauncherViewModel.IsStack(id);
            if (!stack && _vm.Library.Get(id) is null) continue;
            var it = new Item { AppId = id, IsStack = stack };
            it.KeyDown += (_, e) => OnItemKey(it, e);
            AutomationProperties.SetName(it, stack ? _vm.DockName(id) + " folder" : _vm.Library.DisplayName(id));
            SetIcon(it);
            _items.Add(it);
            _row.Children.Add(it);
        }
        if (_vm.Data.Settings.Layout.DockRecentApps)
        {
            var recents = _vm.RecentDockApps(_vm.Data.Settings.Layout.DockRecentCount);
            if (recents.Count > 0 && _items.Count > 0) _row.Children.Add(_recentDivider);
            foreach (var id in recents)
            {
                var it = new Item { AppId = id, IsRecent = true };
                it.KeyDown += (_, e) => OnItemKey(it, e);
                AutomationProperties.SetName(it, _vm.Library.DisplayName(id) + " (recent)");
                SetIcon(it);
                _recent.Add(it);
                _row.Children.Add(it);
            }
        }
        _empty.Visibility = _items.Count + _recent.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ApplySize();
        UpdateRunning(_running);
        try { Rebuilt?.Invoke(); } catch (Exception ex) { Services.Log.Warn("Dock rebuilt: " + ex.Message); }
    }

    /// <summary>Raised after <see cref="Rebuild"/> (the launcher re-applies the running dots to the new items).</summary>
    public event Action? Rebuilt;

    void SetIcon(Item it)
    {
        if (it.IsStack)
        {
            var path = LauncherViewModel.StackPath(it.AppId);
            if (FolderIcons.TryGetValue(path, out var cached) && cached is not null) { it.Img.Source = cached; it.Icon.Opacity = 1; return; }
            it.Img.Source = _vm.Icons.Placeholder(_vm.DockName(it.AppId));
            // Shell icons (and network folders) can be slow: load off the UI thread; don't remember failures.
            var t = new Thread(() =>
            {
                System.Windows.Media.Imaging.BitmapSource? img = null;
                bool exists = false;
                try { exists = Directory.Exists(path); if (exists) { img = Platform.Shell.GetImage(path, 256); img?.Freeze(); } } catch { }
                Dispatcher.BeginInvoke(() =>
                {
                    if (img is not null) { FolderIcons[path] = img; it.Img.Source = img; }
                    it.Icon.Opacity = exists ? 1 : 0.45; // unavailable right now (drive unplugged, share offline)
                });
            }) { IsBackground = true, Name = $"{Brand.Name} folder icon" };
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            return;
        }
        if (_vm.Library.Get(it.AppId) is { } app) it.Img.Source = _vm.Icons.Get(app, _vm.Library.DisplayName(app));
    }

    void UpdateViewport()
    {
        double w = Math.Min(_row.ActualWidth, MaxViewport);
        _viewport.Width = Math.Max(0, w);
        _viewport.Height = Size;
        // Clip sideways only: magnified icons and drags rise above the bar. When everything fits (nothing to scroll),
        // leave the selection glow room at the ends too (AccentGlowLogic.Room), so the first and last icons' aren't cut.
        double room = _row.ActualWidth <= MaxViewport + 0.5 ? Arctolite.Core.Tints.AccentGlowLogic.Room : 0;
        _viewport.Clip = new RectangleGeometry(new Rect(-room, -800, Math.Max(0, w) + 2 * room, Size + 1000));
        SetScroll(_scroll);
    }

    void SetScroll(double x)
    {
        double max = Math.Max(0, _row.ActualWidth - _viewport.Width);
        _scroll = Math.Clamp(x, 0, max);
        _scrollX.X = -_scroll;
        bool left = _scroll > 1, right = _scroll < max - 1;
        if (!left && !right) { _viewport.OpacityMask = null; return; }
        var b = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        b.GradientStops.Add(new GradientStop(left ? Colors.Transparent : Colors.Black, 0));
        b.GradientStops.Add(new GradientStop(Colors.Black, 0.06));
        b.GradientStops.Add(new GradientStop(Colors.Black, 0.94));
        b.GradientStops.Add(new GradientStop(right ? Colors.Transparent : Colors.Black, 1));
        _viewport.OpacityMask = b;
    }

    /// <summary>Scrolls the dock sideways (mouse wheel, touchpad).</summary>
    public void ScrollBy(double delta) { if (Scrollable) SetScroll(_scroll + delta); }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        e.Handled = true; // never flips Home pages
        ScrollBy(-e.Delta);
    }

    public void ApplySize()
    {
        double s = Size;
        _bar.CornerRadius = new CornerRadius(Math.Min(30, s * 0.42));
        _recentDivider.Height = s * 0.75;
        foreach (var it in All)
        {
            it.Icon.Width = it.Icon.Height = s;
            StyleIcon(it, s);
            it.Height = s;
            it.Width = s + 10;
            Anim.Set(it.Scale, ScaleTransform.ScaleXProperty, 1);
            Anim.Set(it.Scale, ScaleTransform.ScaleYProperty, 1);
            it.Mag = 1;
        }
        _divider.Height = s * 0.75;
        _switcher.Width = _switcher.Height = Math.Max(Theme.MinTarget, s * 0.78);
        _switcher.CornerRadius = new CornerRadius(_switcher.Width / 2);
        UpdateViewport();
    }

    static readonly Dictionary<int, Geometry> Squircles = new();

    /// <summary>The same look as the Home screen's icons: a glass plate, a frosted squircle or rounded corners.</summary>
    void StyleIcon(Item it, double s)
    {
        var l = _vm.Data.Settings.Layout;
        double r = Math.Min(s / 2, l.IconCornerRadius * s / 96);
        it.RingRadius = r;
        if (it.Ring is not null) it.Ring.Radius = r;
        bool asIs = !it.IsStack && (_vm.Icons.ShowsAsIs(it.AppId) || AppIcons.ShowsOwn(it.AppId)); // a custom icon kept exactly as drawn, or Arctolite's own transparent object icon
        bool plate = !asIs && (l.IconStyle == IconStyle.Plate || it.IsStack && l.IconStyle != IconStyle.Native);
        bool frosted = !asIs && !plate && !AppIcons.ShowsOwn(it.AppId) && !Theme.Flat && l.IconStyle == IconStyle.Squircle && l.IconGlass > 0.05;
        int key = (int)Math.Round(s);
        Geometry? squircle = null;
        if (frosted || plate && l.IconStyle == IconStyle.Squircle)
        {
            if (!Squircles.TryGetValue(key, out squircle)) Squircles[key] = squircle = Services.IconStyler.BuildSquircle(key);
        }
        it.Plate.Visibility = plate || frosted ? Visibility.Visible : Visibility.Collapsed;
        it.Plate.SampleBackdrop = frosted;
        it.Plate.SampleWhenSettled = false;
        it.Plate.SurfaceOpacity = l.IconStyle == IconStyle.Plate && !it.IsStack ? l.PlateGlass : null; // folder stacks keep their plate, like Home's folders
        it.Plate.BackdropOnly = frosted;
        it.Plate.Background = frosted ? null : Theme.GlassFill;
        it.Plate.BorderBrush = frosted ? null : Theme.GlassStroke;
        it.Plate.BorderThickness = new Thickness(frosted ? 0 : 1);
        it.Plate.CornerRadius = new CornerRadius(frosted || squircle is not null ? 0 : r);
        it.Plate.Clip = squircle;
        double inner = asIs ? s : (plate ? s * 0.70 : s) * (l.IconStyle == IconStyle.Squircle || it.IsStack ? 1 : l.NativeSymbolScale);
        it.Img.Width = it.Img.Height = inner;
        it.Img.Clip = l.IconStyle == IconStyle.RoundedClip && !it.IsStack && !asIs ? new RectangleGeometry(new Rect(0, 0, inner, inner), r * inner / s, r * inner / s) : null;
        it.Plate.InvalidateVisual();
    }

    /// <summary>Running indicators: app ids that have an open window.</summary>
    public void UpdateRunning(HashSet<string> running)
    {
        _running = running;
        bool show = _vm.Data.Settings.Layout.DockRunningIndicators;
        foreach (var it in All) it.Dot.Visibility = show && !it.IsStack && running.Contains(it.AppId) ? Visibility.Visible : Visibility.Hidden;
    }

    public void MarkRunning(string appId)
    {
        _running.Add(appId);
        UpdateRunning(_running);
    }

    // ───────── macOS magnification ─────────

    void Magnify(double x)
    {
        // Pointer-driven (not an animation), so it works even with Windows' animations turned off.
        if (MaxMag <= 1.01) return;
        double sigma = Size * 1.25, pitch = Size + 10;
        if (Scrollable)
        {
            // A scrolling dock doesn't spread apart; icons just grow where they are.
            foreach (var it in All)
            {
                double c = it.TranslatePoint(new Point(it.ActualWidth / 2, 0), _row).X, d = x - c;
                SetMag(it, 1 + (MaxMag - 1) * Math.Exp(-(d * d) / (2 * sigma * sigma)), animate: false);
            }
            return;
        }
        // Work in resting positions: the row grows around its center as icons magnify, so map the pointer back.
        // Resting centers in visual order (icons and the recent-apps divider).
        var centers = new List<(Item it, double c)>();
        double acc = 0;
        foreach (UIElement child in _row.Children)
        {
            if (child is Item item) { centers.Add((item, acc + pitch / 2)); acc += pitch; }
            else if (child is FrameworkElement fe) acc += fe.Width + fe.Margin.Left + fe.Margin.Right;
        }
        double restWidth = acc;
        double rx = x - (_row.ActualWidth - restWidth) / 2;
        foreach (var (it, c) in centers)
        {
            double d = rx - c;
            double m = 1 + (MaxMag - 1) * Math.Exp(-(d * d) / (2 * sigma * sigma));
            SetMag(it, m, animate: false);
        }
    }

    void SetMag(Item it, double m, bool animate)
    {
        it.Mag = m;
        double s = Size;
        double width = Scrollable ? s + 10 : s * m + 10;
        if (animate)
        {
            Anim.To(it.Scale, ScaleTransform.ScaleXProperty, m, 220, Anim.EaseOut);
            Anim.To(it.Scale, ScaleTransform.ScaleYProperty, m, 220, Anim.EaseOut);
            Anim.To(it, WidthProperty, width, 220, Anim.EaseOut);
        }
        else
        {
            Anim.Set(it.Scale, ScaleTransform.ScaleXProperty, m);
            Anim.Set(it.Scale, ScaleTransform.ScaleYProperty, m);
            Anim.Set(it, WidthProperty, width);
        }
    }

    void Unmagnify()
    {
        Lift(null);
        Grow(null);
        foreach (var it in All) if (Math.Abs(it.Mag - 1) > 0.001) SetMag(it, 1, animate: true);
        HideTip();
    }

    void ShowTip(Item it)
    {
        _tipText.Text = _vm.DockName(it.AppId);
        _tip.Visibility = Visibility.Visible;
        _tip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var p = it.TranslatePoint(new Point(it.ActualWidth / 2, 0), this);
        Canvas.SetLeft(_tip, p.X - _tip.DesiredSize.Width / 2);
        Canvas.SetTop(_tip, p.Y - Size * (it.Mag - 1) - (it == _lifted ? Size * 0.18 : it == _grown ? Size * 0.12 : 0) - _tip.DesiredSize.Height - 14);
    }

    void HideTip() => _tip.Visibility = Visibility.Collapsed;

    // ───────── input ─────────

    Item? ItemAt(Point rowPoint)
    {
        foreach (var it in All)
        {
            var o = it.TranslatePoint(new Point(0, 0), _row);
            if (rowPoint.X >= o.X && rowPoint.X < o.X + it.ActualWidth) return it;
        }
        return null;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var p = e.GetPosition(_row);
        if (_pressActive && IsMouseCaptured) { PressedMove(e.GetPosition(this)); return; }
        if (Ui.FromTouch(e)) return;
        if (!InViewport(e.GetPosition(_viewport))) { Unmagnify(); return; }
        Magnify(p.X);
        var it = ItemAt(p);
        if (LiftOnHover) Lift(it);
        if (GrowOnHover) Grow(it);
        if (it is not null) ShowTip(it); else HideTip();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (!IsMouseCaptured) Unmagnify();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (!InViewport(e.GetPosition(_viewport))) return;
        _lifted = null; // the press (bounce, drag) takes over the icon's position; hovering lifts it again
        Grow(null);     // and the grown icon goes back to its size
        var it = ItemAt(e.GetPosition(_row));
        if (it is null && !Scrollable) return;
        e.Handled = true;
        _pressActive = true;
        _pressed = it;
        _pressTouch = Ui.FromTouch(e);
        _down = e.GetPosition(this);
        _dragging = _held = _removeIntent = _panning = false;
        CaptureMouse();
        if (it is null) return;
        _hold.Interval = TimeSpan.FromMilliseconds(_vm.Data.Settings.Gestures.LongPressMs);
        _hold.Start();
        Anim.To(it.Icon, OpacityProperty, 0.7, 80);
    }

    void PressedMove(Point p)
    {
        var d = p - _down;
        if (_panning) { SetScroll(_panStart - d.X); return; }
        if (!_dragging)
        {
            if (d.Length < (_pressTouch ? _vm.Data.Settings.Gestures.DragThreshold : 6)) return;
            _hold.Stop();
            bool horizontal = Math.Abs(d.X) >= Math.Abs(d.Y);
            // Touch: a sideways swipe scrolls a full dock; hold first (or move up) to rearrange. Mouse: drag rearranges.
            bool pan = Scrollable && (_pressed is null || (_pressTouch && !_held && horizontal));
            if (pan)
            {
                _panning = true;
                _panStart = _scroll;
                _down = p; // start from here: no jump by the drag threshold
                HideTip();
                if (_pressed is not null) Anim.Set(_pressed.Icon, OpacityProperty, 1);
                return;
            }
            if (_pressed is null) return;
            if (_pressed.IsRecent)
            {
                // Recent apps can't be rearranged (add them to the dock first); a drag just scrolls, never launches.
                _panning = true; _panStart = _scroll; _down = p;
                Anim.Set(_pressed.Icon, OpacityProperty, 1);
                return;
            }
            if (_held) MenuDismissRequested?.Invoke();
            _dragging = true;
            _dragIndex = _items.IndexOf(_pressed);
            HideTip();
            Anim.Set(_pressed.Icon, OpacityProperty, 1);
        }
        if (_pressed is null) return;
        // Near the ends of a full dock, keep scrolling so an icon can travel the whole way.
        if (Scrollable)
        {
            double vx = TranslatePoint(p, _viewport).X, before = _scroll;
            if (vx < 40) SetScroll(_scroll - 10);
            else if (vx > _viewport.ActualWidth - 40) SetScroll(_scroll + 10);
            _down.X -= _scroll - before;
            d = p - _down;
        }
        Anim.Set(_pressed.Move, TranslateTransform.XProperty, d.X);
        Anim.Set(_pressed.Move, TranslateTransform.YProperty, d.Y);
        _removeIntent = d.Y < -Size * 1.4;
        _pressed.Icon.Opacity = _removeIntent ? 0.45 : 1;

        // Reorder live: find the slot under the pointer.
        var rowX = TranslatePoint(p, _row).X;
        int target = _items.Count - 1;
        for (int i = 0; i < _items.Count; i++)
        {
            var c = _items[i].TranslatePoint(new Point(_items[i].ActualWidth / 2, 0), _row).X;
            if (rowX < c) { target = i; break; }
        }
        if (target != _dragIndex && !_removeIntent)
        {
            // Keep the dragged icon under the finger while its slot moves.
            var before = _pressed.TranslatePoint(new Point(0, 0), _row).X;
            _items.RemoveAt(_dragIndex);
            _items.Insert(target, _pressed);
            _row.Children.Remove(_pressed);
            _row.Children.Insert(target, _pressed);
            _dragIndex = target;
            _row.UpdateLayout();
            var after = _pressed.TranslatePoint(new Point(0, 0), _row).X;
            _down.X += after - before;
            Anim.Set(_pressed.Move, TranslateTransform.XProperty, p.X - _down.X);
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!_pressActive) return;
        e.Handled = true;
        bool panning = _panning;
        _pressActive = _panning = false;
        if (_pressed is null || panning)
        {
            if (_pressed is { } pi) Anim.Fade(pi.Icon, 1, 120);
            _pressed = null;
            _hold.Stop();
            ReleaseMouseCapture();
            return;
        }
        var it = _pressed;
        bool dragging = _dragging, held = _held, remove = _removeIntent;
        _pressed = null;
        _hold.Stop();
        ReleaseMouseCapture();
        Anim.Fade(it.Icon, 1, 120);
        if (dragging)
        {
            _dragging = false;
            Anim.To(it.Move, TranslateTransform.XProperty, 0, 260, Anim.Spring);
            Anim.To(it.Move, TranslateTransform.YProperty, 0, 260, Anim.Spring);
            if (remove) { Poof(it); return; }
            _vm.ReorderDock(_items.Select(i => i.AppId).ToList());
            return;
        }
        if (held) return;
        Activate(it);
    }

    /// <summary>Opens a dock item: its app (with a bounce), or its folder stack.</summary>
    void Activate(Item it)
    {
        if (it.IsStack)
        {
            if (Root is not null && PresentationSource.FromVisual(it.Icon) is not null)
                StackActivated?.Invoke(LauncherViewModel.StackPath(it.AppId), it.Icon.TransformToAncestor(Root).TransformBounds(new Rect(it.Icon.RenderSize)));
            return;
        }
        Bounce(it);
        AppActivated?.Invoke(it.AppId, it.Icon);
    }

    /// <summary>A focused dock item (Tab): Enter or Space opens it; the menu key or Shift+F10 shows its menu.</summary>
    void OnItemKey(Item it, KeyEventArgs e)
    {
        if (e.Key is Key.Enter or Key.Space) { e.Handled = true; Activate(it); }
        else if (e.Key == Key.Apps || (e.Key == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift)) { e.Handled = true; RequestMenu(it); }
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        _pressActive = _panning = false;
        if (_pressed is null) return;
        var it = _pressed;
        _pressed = null;
        _dragging = false;
        _hold.Stop();
        Anim.Fade(it.Icon, 1, 120);
        Anim.To(it.Move, TranslateTransform.XProperty, 0, 260, Anim.Spring);
        Anim.To(it.Move, TranslateTransform.YProperty, 0, 260, Anim.Spring);
        Unmagnify();
    }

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
        if (_pressed is null || _dragging) return;
        _held = true;
        Anim.Fade(_pressed.Icon, 1, 100);
        RequestMenu(_pressed);
    }

    void RequestMenu(Item it)
    {
        HideTip();
        if (Root is null || !All.Contains(it) || PresentationSource.FromVisual(it.Icon) is null) return; // rebuilt meanwhile
        Rect r;
        try { r = it.Icon.TransformToAncestor(Root).TransformBounds(new Rect(it.Icon.RenderSize)); }
        catch { return; }
        ContextRequested?.Invoke(it.AppId, it.Icon, r);
    }

    /// <summary>macOS-style launch bounce.</summary>
    public void Bounce(string appId) { if (_items.FirstOrDefault(i => i.AppId == appId) is { } it) Bounce(it); }

    void Bounce(Item it)
    {
        if (!Anim.Active) return;
        double h = Size * 0.45;
        var a = new DoubleAnimationUsingKeyFrames();
        a.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        a.KeyFrames.Add(new EasingDoubleKeyFrame(-h, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(190)), new QuadraticEase { EasingMode = EasingMode.EaseOut }));
        a.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(380)), new QuadraticEase { EasingMode = EasingMode.EaseIn }));
        a.KeyFrames.Add(new EasingDoubleKeyFrame(-h * 0.45, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(520)), new QuadraticEase { EasingMode = EasingMode.EaseOut }));
        a.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(660)), new QuadraticEase { EasingMode = EasingMode.EaseIn }));
        a.FillBehavior = FillBehavior.Stop;
        it.Move.BeginAnimation(TranslateTransform.YProperty, a);
    }

    void Poof(Item it)
    {
        var id = it.AppId;
        if (!Anim.Active) { _vm.RemoveFromDock(id); return; }
        Anim.To(it.Scale, ScaleTransform.ScaleXProperty, 0.2, 200, Anim.EaseIn);
        Anim.To(it.Scale, ScaleTransform.ScaleYProperty, 0.2, 200, Anim.EaseIn);
        Anim.Fade(it.Icon, 0, 200, () => _vm.RemoveFromDock(id));
    }

    // ───────── drops from the home screen ─────────

    /// <summary>True when a point (in root coordinates) is over the dock.</summary>
    public bool HitTestRoot(Point rootPoint)
    {
        if (Root is null || !IsVisible) return false;
        var r = _bar.TransformToAncestor(Root).TransformBounds(new Rect(_bar.RenderSize));
        r.Inflate(12, 24);
        return r.Contains(rootPoint);
    }

    /// <summary>The glass bar changed size (apps added or removed, icon size, magnification): the widget columns re-check it.</summary>
    public event Action? BarSizeChanged;

    /// <summary>
    /// 3.20.1: the dock's visible glass bar (with its accent glow's reach when that glow is on) in
    /// <paramref name="ancestor"/>'s coordinates, for the widget columns to keep clear of; null when hidden or not laid out.
    /// </summary>
    public Rect? BarBounds(Visual ancestor)
    {
        if (!IsVisible || _bar.RenderSize.Width < 1 || _bar.RenderSize.Height < 1) return null;
        try
        {
            var r = _bar.TransformToAncestor(ancestor).TransformBounds(new Rect(_bar.RenderSize));
            if (AccentGlow.DockGlow) r.Inflate(Arctolite.Core.Tints.AccentGlowLogic.Room, Arctolite.Core.Tints.AccentGlowLogic.Room);
            return r;
        }
        catch (InvalidOperationException) { return null; }
    }

    /// <summary>The pointer, a finger or a drag is on the dock (magnified icons are moving): wait before measuring it.</summary>
    public bool IsBusy => IsMouseOver || _pressActive || _dragging || _panning;

    /// <summary>Insertion index for a drop at a root point.</summary>
    public int IndexAtRoot(Point rootPoint)
    {
        if (Root is null) return -1;
        var x = Root.TranslatePoint(rootPoint, _row).X;
        for (int i = 0; i < _items.Count; i++)
            if (x < _items[i].TranslatePoint(new Point(_items[i].ActualWidth / 2, 0), _row).X) return i;
        return _items.Count;
    }

    /// <summary>For file drops: the dock icon under a root point (app or folder stack), or just "over the dock".</summary>
    public (string? id, bool isStack, bool overDock) DropTargetAt(Point rootPoint)
    {
        if (!HitTestRoot(rootPoint) || Root is null) return (null, false, false);
        var it = ItemAt(Root.TranslatePoint(rootPoint, _row));
        if (it is not null && InViewport(Root.TranslatePoint(rootPoint, _viewport))) return (it.AppId, it.IsStack, true);
        return (null, false, true);
    }

    Item? _dropHover;

    /// <summary>Lifts the icon a file is being dragged over (null clears).</summary>
    public void SetDropHover(string? id)
    {
        var it = id is null ? null : All.FirstOrDefault(i => i.AppId == id);
        if (it == _dropHover) return;
        if (_dropHover is not null) { Anim.Scale(_dropHover.Scale, 1, 160); _dropHover.Icon.Opacity = 1; }
        _dropHover = it;
        if (it is not null) Anim.Scale(it.Scale, 1.25, 200, Anim.Spring);
    }

    readonly GlowHalo _barHalo;

    /// <summary>The dock's accent glow first, behind the bar.</summary>
    protected override void OnRender(DrawingContext dc)
    {
        if (AccentGlow.DockGlow && _bar.IsVisible && _bar.RenderSize.Width > 2)
        {
            var o = _bar.TranslatePoint(new Point(0, 0), this);
            _barHalo.Render(dc, new Rect(o, _bar.RenderSize), _bar.CornerRadius.TopLeft);
        }
        base.OnRender(dc);
    }

    public void SetDropHighlight(bool on)
    {
        _bar.BorderBrush = on ? Theme.AccentBrush : Theme.GlassStroke;
        _bar.BorderThickness = new Thickness(on ? 2 : 1);
    }
}
