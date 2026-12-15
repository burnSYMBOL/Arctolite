using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using Arctolite.Core.Apps.Edges;

namespace Arctolite.UI.Apps.Edges;

/// <summary>
/// Arctolite Assist: the floating glass button (like AssistiveTouch). Drag it anywhere and it snaps to the nearest
/// side; it fades when idle; tap for the Assist menu, touch and hold for Orbit. It steps aside when the text caret
/// would be under it, and remembers its spot on each display.
/// </summary>
internal sealed class AssistWindow : EdgesOverlay
{
    const double Pad = 14; // room for the shadow around the button
    readonly EdgesService _svc;
    readonly Grid _root = new();
    readonly Border _button;
    readonly ScaleTransform _scale = new(1, 1);
    readonly PointerTracker _ptr;
    readonly DispatcherTimer _fade = new(), _hold = new() { Interval = TimeSpan.FromMilliseconds(500) };
    (double X, double Y) _down, _origin, _last;
    bool _dragging, _held, _hidden, _panelOpen, _closed;
    OrbitWindow? _orbit;
    AssistSpot? _avoiding;
    DispatcherTimer? _tween;

    static AssistSettings S => EdgesApp.Config.Assist;

    public AssistWindow(EdgesService svc) : base(false, "Arctolite Assist")
    {
        _svc = svc;
        AutomationProperties.SetName(this, "Arctolite Assist");
        _button = new Border
        {
            Background = EdgesUi.Glass, BorderBrush = EdgesUi.Rim, BorderThickness = new Thickness(1),
            RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = _scale,
            Effect = new DropShadowEffect { BlurRadius = 12, ShadowDepth = 2, Opacity = 0.45, Color = Colors.Black, RenderingBias = RenderingBias.Performance },
        };
        _root.Children.Add(_button);
        Content = _root;
        _ptr = new PointerTracker(_button);
        _ptr.Down += OnDown;
        _ptr.Move += OnMove;
        _ptr.Up += OnUp;
        _ptr.Cancel += () => { _dragging = false; Rest(); };
        _fade.Tick += (_, _) => { _fade.Stop(); Anim.Fade(_root, S.IdleOpacity, 600); };
        _hold.Tick += (_, _) => { _hold.Stop(); OnHold(); };
        Closed += (_, _) => { _closed = true; _fade.Stop(); _hold.Stop(); _tween?.Stop(); };
        DpiChangedOnMonitor += () => Dispatcher.BeginInvoke(Apply, DispatcherPriority.Background);
    }

    double Size => S.Size;

    /// <summary>The button's centre in physical screen pixels (the Assist menu grows from here).</summary>
    public (double X, double Y) CentreScreen => (Target.X + Target.Width / 2.0, Target.Y + Target.Height / 2.0);

    /// <summary>Looks and spot from the settings (its display, or the primary one).</summary>
    public void Apply()
    {
        if (_closed) return;
        var mons = _svc.Monitors;
        if (mons.Count == 0) return;
        Monitor = mons.FirstOrDefault(m => m.Device == S.Monitor) ?? mons.FirstOrDefault(m => m.Primary) ?? mons[0];
        Draw();
        if (!_hidden) ShowAt(RectFor(_avoiding ?? Spot()));
        _root.Opacity = 1;
        ScheduleFade();
    }

    void Draw()
    {
        double s = Size;
        _button.Width = _button.Height = s;
        _button.CornerRadius = new CornerRadius(s * 0.28);
        // AssistiveTouch's look: rings within a rounded square.
        var g = new Grid { IsHitTestVisible = false };
        foreach (var (k, a) in new[] { (0.74, 0x38), (0.56, 0x60), (0.40, 0xE8) })
            g.Children.Add(new Ellipse
            {
                Width = s * k, Height = s * k, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Fill = new SolidColorBrush(Color.FromArgb((byte)a, 0xFF, 0xFF, 0xFF)),
            });
        _button.Child = g;
    }

    AssistSpot Spot() => Monitor is { } m && S.Spots.TryGetValue(m.Device, out var s) ? s : new AssistSpot();

    DRect WorkDip(MonitorInfo m) => new(0, 0, m.Work.Width / m.Scale, m.Work.Height / m.Scale);

    /// <summary>The window (physical pixels) for a spot.</summary>
    PxRect RectFor(AssistSpot spot)
    {
        var m = Monitor!;
        var (x, y) = AssistPlacement.Position(spot, Size, WorkDip(m), 8);
        double pad = Pad, w = Size + 2 * pad;
        int px = m.Work.X + (int)Math.Round((x - pad) * m.Scale), py = m.Work.Y + (int)Math.Round((y - pad) * m.Scale);
        int pw = (int)Math.Round(w * m.Scale);
        return new PxRect(px, py, pw, pw);
    }

    public void SetHidden(bool hidden)
    {
        if (_closed || hidden == _hidden && (hidden || IsVisible)) return;
        _hidden = hidden;
        if (hidden) { _ptr.Reset(); Hide(); }
        else Apply();
    }

    // ───────── touch ─────────

    void OnDown(PointerEvent e)
    {
        _svc.CloseTransient();
        _fade.Stop();
        _tween?.Stop();
        _root.Opacity = 1;
        _down = _last = (e.ScreenX, e.ScreenY);
        _origin = (Target.X, Target.Y);
        _dragging = _held = false;
        _orbit = null;
        Anim.Scale(_scale, 0.9, 110, Anim.EaseOut);
        _hold.Stop(); _hold.Start();
    }

    void OnMove(PointerEvent e)
    {
        _last = (e.ScreenX, e.ScreenY);
        if (_orbit is not null) { _orbit.DragTo(_last); return; }
        if (_held) return;
        double slop = 10 * (Monitor?.Scale ?? 1);
        if (!_dragging && Math.Abs(e.ScreenX - _down.X) + Math.Abs(e.ScreenY - _down.Y) > slop)
        {
            _dragging = true;
            _hold.Stop();
            Anim.Scale(_scale, 1.06, 160, Anim.Spring);
        }
        if (_dragging)
            MoveTo(new PxRect((int)(_origin.X + e.ScreenX - _down.X), (int)(_origin.Y + e.ScreenY - _down.Y), Target.Width, Target.Height));
    }

    void OnUp(PointerEvent e)
    {
        _hold.Stop();
        _last = (e.ScreenX, e.ScreenY);
        if (_orbit is not null) { var o = _orbit; _orbit = null; o.DragEnd(_last); Rest(); return; }
        if (_held) { Rest(); return; }
        if (_dragging) { _dragging = false; SnapAfterDrag(); return; }
        Rest();
        _panelOpen = true;
        _svc.ShowAssistPanel();
    }

    void OnHold()
    {
        if (!_ptr.IsDown || _dragging) return;
        _held = true;
        Anim.Scale(_scale, 1.12, 200, Anim.Spring);
        if (S.LongPressOrbit && _svc.OpenOrbit(CentreScreen, dragging: true) is { } orbit) _orbit = orbit;
        else { _panelOpen = true; _svc.ShowAssistPanel(); }
    }

    /// <summary>Let go after a drag: snap to the nearest side (on whichever display it was dropped) and remember it.</summary>
    void SnapAfterDrag()
    {
        var (cx, cy) = CentreScreen;
        var mon = HandleGeometry.MonitorAt(_svc.Monitors, (int)cx, (int)cy) ?? Monitor!;
        Monitor = mon;
        var w = WorkDip(mon);
        double dx = (cx - mon.Work.X) / mon.Scale, dy = (cy - mon.Work.Y) / mon.Scale;
        var spot = AssistPlacement.Snap(dx, dy, Size, w);
        S.Spots[mon.Device] = spot;
        S.Monitor = mon.Primary ? "" : mon.Device;
        _avoiding = null;
        EdgesApp.SaveQuietly(); // no rebuild: the button is already where it belongs
        Glide(RectFor(spot));
        Rest();
    }

    void Rest()
    {
        Anim.Scale(_scale, 1, 220, Anim.Spring);
        ScheduleFade();
    }

    void ScheduleFade()
    {
        _fade.Stop();
        if (_panelOpen) return;
        _fade.Interval = TimeSpan.FromSeconds(S.FadeAfter);
        _fade.Start();
    }

    public void PanelClosed()
    {
        _panelOpen = false;
        ScheduleFade();
    }

    /// <summary>Slides the window to a rectangle (~180 ms, frames only while it moves).</summary>
    void Glide(PxRect to)
    {
        _tween?.Stop();
        var from = Target;
        var start = PointerTracker.Now;
        _tween = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(15) };
        _tween.Tick += (_, _) =>
        {
            double t = Math.Min(1, (PointerTracker.Now - start) / 180);
            double k = 1 - Math.Pow(1 - t, 3);
            MoveTo(new PxRect((int)Math.Round(from.X + (to.X - from.X) * k), (int)Math.Round(from.Y + (to.Y - from.Y) * k), to.Width, to.Height));
            if (t >= 1) _tween?.Stop();
        };
        _tween.Start();
    }

    /// <summary>The caret moved (physical pixels, or null): step aside along the edge, or go back to the saved spot.</summary>
    public void AvoidCaret(PxRect? caret)
    {
        if (_closed || _hidden || _dragging || _ptr.IsDown || Monitor is not { } m) return;
        var saved = Spot();
        var target = saved;
        if (caret is { } c && m.Bounds.Intersects(c))
        {
            var cd = new DRect((c.X - m.Work.X) / m.Scale, (c.Y - m.Work.Y) / m.Scale, c.Width / m.Scale, c.Height / m.Scale);
            target = AssistPlacement.AvoidCaret(saved, Size, WorkDip(m), 8, cd);
        }
        var current = _avoiding ?? saved;
        if (target.Side == current.Side && Math.Abs(target.Along - current.Along) < 0.001) return;
        _avoiding = ReferenceEquals(target, saved) ? null : target;
        Glide(RectFor(target));
    }
}

/// <summary>
/// The Assist menu: a glass panel in the middle of the screen with up to nine actions per page (the last cell is
/// "More" when there are more pages). Tap an action to run it, tap outside to close. Never takes focus.
/// </summary>
internal sealed class AssistPanel : EdgesOverlay
{
    readonly EdgesService _svc;
    readonly MonitorInfo _mon;
    readonly (double X, double Y)? _from;
    readonly Grid _root = new() { Background = new SolidColorBrush(Color.FromArgb(0x30, 0, 0, 0)) };
    readonly Border _card;
    readonly UniformGrid3 _grid = new();
    readonly StackPanel _dots = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0) };
    readonly ScaleTransform _scale = new(0.6, 0.6);
    readonly TranslateTransform _move = new();
    readonly TranslateTransform _slide = new();
    readonly AssistPaging _paging = new();
    int _page;
    bool _closing;

    /// <summary>The pages as set in Edges › Assist (nine on one page; eight + "More" with more pages; empty pages skipped).</summary>
    static List<List<string>> Pages => AssistLayout.Visible(EdgesApp.Config.Assist);

    public AssistPanel(EdgesService svc, MonitorInfo mon, (double X, double Y)? from) : base(false, "Arctolite Assist menu")
    {
        _svc = svc;
        _mon = mon;
        _from = from;
        Monitor = mon;
        _root.Opacity = 0;
        var stack = new StackPanel();
        _grid.RenderTransform = _slide;
        stack.Children.Add(_grid);
        stack.Children.Add(_dots);
        _card = new Border
        {
            Background = EdgesUi.Glass, BorderBrush = EdgesUi.Rim, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(34),
            Padding = new Thickness(18), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Child = stack, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new TransformGroup { Children = { _scale, _move } },
            Effect = new DropShadowEffect { BlurRadius = 40, ShadowDepth = 8, Opacity = 0.5, Color = Colors.Black, RenderingBias = RenderingBias.Performance },
        };
        _root.Children.Add(_card);
        Content = _root;
        // A tap on the dimmed area outside the panel closes it.
        _root.MouseLeftButtonUp += (_, e) => { if (e.OriginalSource == _root) Dismiss(); };
        _root.TouchUp += (_, e) => { if (e.OriginalSource == _root) { e.Handled = true; Dismiss(); } };
        // Paging: one- or two-finger touch swipes (any direction), the wheel and a precision touchpad's two-finger
        // scroll, vertical or sideways (WM_MOUSEHWHEEL, which WPF doesn't surface, comes through the window hook).
        _root.PreviewTouchDown += (_, e) => { var p = e.GetTouchPoint(_root).Position; _paging.TouchDown(e.TouchDevice.Id, p.X, p.Y); };
        _root.PreviewTouchMove += (_, e) =>
        {
            var p = e.GetTouchPoint(_root).Position;
            int step = _paging.TouchMove(e.TouchDevice.Id, p.X, p.Y);
            if (step != 0) Turn(step);
            if (_paging.Swiping) e.Handled = true;
        };
        _root.PreviewTouchUp += (_, e) => { if (_paging.TouchUp(e.TouchDevice.Id)) e.Handled = true; };
        _root.LostTouchCapture += (_, e) => _paging.TouchUp(e.TouchDevice.Id);
        _root.PreviewMouseWheel += (_, e) =>
        {
            e.Handled = true;
            int step = _paging.Wheel(e.Delta, horizontal: false, PointerTracker.Now);
            if (step != 0) Turn(step);
        };
        SourceInitialized += (_, _) => System.Windows.Interop.HwndSource.FromHwnd(Hwnd)?.AddHook(WheelHook);
    }

    const int WM_MOUSEHWHEEL = 0x020E;

    IntPtr WheelHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WM_MOUSEHWHEEL || _closing) return IntPtr.Zero;
        int delta = (short)((wParam.ToInt64() >> 16) & 0xFFFF);
        int step = _paging.Wheel(delta, horizontal: true, PointerTracker.Now);
        if (step != 0) Turn(step);
        handled = true;
        return IntPtr.Zero;
    }

    /// <summary>One page on or back (the grid slides the way the content moves).</summary>
    void Turn(int step)
    {
        int count = Pages.Count;
        int to = AssistPaging.Turn(_page, step, count);
        if (to == _page)
        {
            // At the first or last page: a small nudge says there's nothing more that way.
            Anim.To(_slide, TranslateTransform.XProperty, -step * 14, 90, Anim.EaseOut, () => Anim.To(_slide, TranslateTransform.XProperty, 0, 200, Anim.Spring));
            return;
        }
        ShowPage(to);
        Anim.To(_slide, TranslateTransform.XProperty, 0, 220, Anim.Decelerate, from: step * 60);
        Anim.To(_grid, UIElement.OpacityProperty, 1, 160, from: 0.4);
    }

    public void Open()
    {
        ShowAt(_mon.Bounds);
        ShowPage(0);
        Dispatcher.BeginInvoke(() =>
        {
            // Grow out of the button.
            if (_from is { } f)
            {
                var p = Local(_root, f);
                _move.X = (p.X - _root.ActualWidth / 2) * 0.6;
                _move.Y = (p.Y - _root.ActualHeight / 2) * 0.6;
            }
            Anim.Fade(_root, 1, 140);
            Anim.Scale(_scale, 1, 320, Anim.Spring);
            Anim.To(_move, TranslateTransform.XProperty, 0, 280, Anim.Decelerate);
            Anim.To(_move, TranslateTransform.YProperty, 0, 280, Anim.Decelerate);
        }, DispatcherPriority.Loaded);
    }

    void ShowPage(int page)
    {
        var pages = Pages;
        _page = Math.Clamp(page, 0, Math.Max(0, pages.Count - 1));
        _grid.Children.Clear();
        var items = pages.Count == 0 ? new List<string>() : pages[_page];
        foreach (var key in items) _grid.Children.Add(Tile(EdgesUi.Icon(key, 26, EdgesUi.White), EdgesUi.Name(key), () => Choose(key)));
        if (pages.Count > 1) _grid.Children.Add(Tile(Ui.Icon("", 26, EdgesUi.White), "More", () => Turn(_page + 1 < pages.Count ? 1 : -_page)));
        if (items.Count == 0) _grid.Children.Add(Tile(Ui.Icon("", 26, EdgesUi.White), "Customise", () => Choose(EdgeActions.Hub)));
        _dots.Children.Clear();
        if (pages.Count > 1)
            for (int i = 0; i < pages.Count; i++)
                _dots.Children.Add(new Ellipse { Width = 7, Height = 7, Margin = new Thickness(4, 0, 4, 0), Fill = i == _page ? EdgesUi.White : EdgesUi.Rim });
    }

    FrameworkElement Tile(FrameworkElement icon, string name, Action act)
    {
        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        stack.Children.Add(new Border { Height = 40, Child = icon });
        var t = Ui.Text(name, 13, EdgesUi.White, FontWeights.SemiBold, wrap: true);
        t.TextAlignment = TextAlignment.Center;
        t.HorizontalAlignment = HorizontalAlignment.Center;
        t.MaxHeight = 36;
        t.Margin = new Thickness(4, 6, 4, 0);
        stack.Children.Add(t);
        var b = new GlassButton(null, null) { Width = 104, Height = 104, Margin = new Thickness(5), Child = stack };
        b.SetRest(Brushes.Transparent);
        AutomationProperties.SetName(b, name);
        b.Click += act;
        return b;
    }

    void Choose(string key)
    {
        var at = _from;
        Dismiss();
        _svc.Run(key, at, null);
    }

    public void Dismiss()
    {
        if (_closing) return;
        _closing = true;
        Anim.Scale(_scale, 0.85, 140, Anim.EaseIn);
        Anim.Fade(_root, 0, 140, () => Close());
    }
}

/// <summary>A wrap panel that lays its children out three to a row (the Assist grid).</summary>
internal sealed class UniformGrid3 : System.Windows.Controls.Primitives.UniformGrid
{
    public UniformGrid3() { Columns = 3; }
}
