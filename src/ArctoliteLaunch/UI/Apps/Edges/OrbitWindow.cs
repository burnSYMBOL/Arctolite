using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Arctolite.Core.Apps.Edges;
using Arctolite.Core.Settings;
using Arctolite.Core.Tints;

namespace Arctolite.UI.Apps.Edges;

/// <summary>
/// Arctolite Orbit: a radial menu that blooms around the fingertip. Opened by holding a handle or the Assist button
/// (keep the finger down, slide toward a slice, let go), or by the hotkey / an action (then tap a slice). Resting on a
/// slice with sub-items opens a second ring. Near edges the ring turns to the free side. Letting go in the middle (or
/// tapping outside) closes it.
/// </summary>
internal sealed class OrbitWindow : EdgesOverlay
{
    const double SlotR = 31, ChildR = 26, DeadZone = 34;

    readonly EdgesService _svc;
    readonly MonitorInfo _mon;
    readonly (double X, double Y) _at;
    bool _dragging;
    readonly Grid _root = new() { Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)) };
    readonly Canvas _canvas = new();
    readonly Border _hub;
    readonly Border _namePill;
    readonly TextBlock _name;
    readonly List<Slot> _slots = new();
    readonly List<Slot> _children = new();
    readonly DispatcherTimer _dwell = new() { Interval = TimeSpan.FromMilliseconds(380) };
    readonly PointerTracker _ptr;
    // The accent glow round the slice under the finger: one element, moved to whichever slice is hot.
    readonly OrbitGlow _glow = new();
    RadialPlan? _plan, _subPlan;
    int _hot = -1, _hotChild = -1, _subOf = -1, _dwellOn = -1;
    bool _closing;
    double _openedAt;

    /// <summary>
    /// The accent glow round the hot slice: the AI island's glow (<see cref="AccentGlow"/>, its own brushes on the one
    /// accent clock), drawn in this element's <c>OnRender</c> just outside a circle the slice's size, and moved onto
    /// whichever slice is under the finger (it shares the slice's transforms, so it pops with it). One per Orbit,
    /// not one per slice. Still with Reduce motion; none with the glow off, animations off or high contrast.
    /// </summary>
    sealed class OrbitGlow : FrameworkElement
    {
        readonly GlowHalo _halo;
        double _r;

        public Slot? On { get; private set; }

        public OrbitGlow()
        {
            IsHitTestVisible = false;
            Visibility = Visibility.Collapsed;
            RenderTransformOrigin = new Point(0.5, 0.5);
            _halo = AccentGlow.Create(this, () => On is not null && AccentGlow.Selection == SelectionHighlight.Glow);
        }

        /// <summary>Whether the glow shows at all now (the setting, animations, high contrast, the selection highlight).</summary>
        public bool Available => _halo.Mode != GlowMode.None && AccentGlow.Mode != GlowMode.None && AccentGlow.Selection == SelectionHighlight.Glow && !Theme.HighContrast;

        /// <summary>Moves the glow onto a slice (or hides it).</summary>
        public void Target(Slot? s)
        {
            if (ReferenceEquals(s, On)) return;
            On = s;
            if (s is null) { Visibility = Visibility.Collapsed; AccentFx.Refresh(); return; }
            _r = s.Circle.Width / 2;
            Width = s.Circle.Width;
            Height = s.Circle.Height;
            Canvas.SetLeft(this, Canvas.GetLeft(s.Circle));
            Canvas.SetTop(this, Canvas.GetTop(s.Circle));
            RenderTransform = s.Circle.RenderTransform; // pops and moves with the slice
            Visibility = Visibility.Visible;
            InvalidateVisual();
            AccentFx.Refresh();
        }

        protected override void OnRender(DrawingContext dc) => _halo.Render(dc, RenderSize, _r);
    }

    sealed record Slot(int Index, string Action, Border Circle, ScaleTransform Scale, FrameworkElement? Label, IReadOnlyList<string> Children);

    IReadOnlyList<OrbitSlice> Slices => EdgesApp.Config.Orbit.Slices;
    double Radius => EdgesApp.Config.Orbit.Radius;

    public OrbitWindow(EdgesService svc, MonitorInfo mon, (double X, double Y) at, bool dragging) : base(false, "Arctolite Orbit")
    {
        _svc = svc;
        _mon = mon;
        _at = at;
        _dragging = dragging;
        Monitor = mon;
        _hub = new Border
        {
            Width = 2 * DeadZone, Height = 2 * DeadZone, CornerRadius = new CornerRadius(DeadZone), Background = EdgesUi.Glass,
            BorderBrush = EdgesUi.Rim, BorderThickness = new Thickness(1), Child = Ui.Icon("", 18, EdgesUi.Soft), IsHitTestVisible = false,
            RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(0.4, 0.4), Opacity = 0,
        };
        _name = Ui.Text("", 15, EdgesUi.White, FontWeights.SemiBold);
        _namePill = new Border
        {
            Background = EdgesUi.Glass, CornerRadius = new CornerRadius(14), Padding = new Thickness(14, 5, 14, 6), Child = _name,
            Opacity = 0, IsHitTestVisible = false,
        };
        _canvas.Children.Add(_glow); // first: behind the slices
        _canvas.Children.Add(_hub);
        _canvas.Children.Add(_namePill);
        _root.Children.Add(_canvas);
        Content = _root;
        _dwell.Tick += (_, _) => { _dwell.Stop(); if (_dwellOn >= 0 && _dwellOn == _hot) OpenSub(_hot); };
        // 3.21.2: while it closes, every press, click and touch on it is used up (nothing underneath gets it).
        PreviewMouseDown += (_, e) => { if (_closing) e.Handled = true; };
        PreviewMouseUp += (_, e) => { if (_closing) e.Handled = true; };
        PreviewTouchDown += (_, e) => { if (_closing) e.Handled = true; };
        PreviewTouchUp += (_, e) => { if (_closing) e.Handled = true; };
        _ptr = new PointerTracker(_root);
        _ptr.Down += e => { if (!_dragging) Track((e.ScreenX, e.ScreenY)); };
        _ptr.Move += e => { if (!_dragging) Track((e.ScreenX, e.ScreenY)); };
        _ptr.Up += e => { if (!_dragging) Release((e.ScreenX, e.ScreenY), tap: true); };
        // 3.22.2: while it's open it keeps itself above every window (Edges' guard now looks only every 5 s).
        var raise = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(400) };
        raise.Tick += (_, _) => { if (Hwnd != IntPtr.Zero && !_closing) EdgesWin32.RaiseTopmost(Hwnd); };
        raise.Start();
        Closed += (_, _) => { _dwell.Stop(); raise.Stop(); };
    }

    public void Open()
    {
        _openedAt = PointerTracker.Now;
        ShowAt(_mon.Bounds);
        // Lay out once WPF knows the window's size and scaling on this monitor.
        Dispatcher.BeginInvoke(Build, DispatcherPriority.Loaded);
    }

    void Build()
    {
        if (_closing) return;
        var c = Local(_canvas, _at);
        var tl = Local(_canvas, (_mon.Work.X, _mon.Work.Y));
        var br = Local(_canvas, (_mon.Work.Right, _mon.Work.Bottom));
        var bounds = new DRect(tl.X, tl.Y, br.X - tl.X, br.Y - tl.Y);
        _plan = RadialLayout.Plan(Slices.Count, c.X, c.Y, Radius, SlotR + 6, bounds, 10);
        Canvas.SetLeft(_hub, _plan.CenterX - DeadZone);
        Canvas.SetTop(_hub, _plan.CenterY - DeadZone);
        Anim.Fade(_hub, 1, 120);
        Anim.Scale((ScaleTransform)_hub.RenderTransform, 1, 260, Anim.Spring);
        for (int i = 0; i < _plan.Slots.Count && i < Slices.Count; i++)
            // 3.21.1: a copy of the second ring (editing it while Orbit is open mustn't change it under the finger).
            _slots.Add(AddSlot(_plan.Slots[i], Slices[i].Action, (Slices[i].Children ?? new()).ToList(), SlotR, i * 16));
    }

    Slot AddSlot(RadialSlot s, string action, IReadOnlyList<string> children, double r, double delayMs)
    {
        var scale = new ScaleTransform(0.3, 0.3);
        var move = new TranslateTransform((_plan!.CenterX - s.X) * 0.8, (_plan.CenterY - s.Y) * 0.8);
        var icon = new Grid();
        icon.Children.Add(EdgesUi.Icon(action, r * 0.7, EdgesUi.White));
        if (children.Count > 0)
        {
            // A small dot on the outer side says "rest here for more".
            var dot = new Ellipse { Width = 6, Height = 6, Fill = EdgesUi.Soft, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 5) };
            icon.Children.Add(dot);
        }
        var circle = new Border
        {
            Width = 2 * r, Height = 2 * r, CornerRadius = new CornerRadius(r), Background = EdgesUi.Glass, BorderBrush = EdgesUi.Rim,
            BorderThickness = new Thickness(1), Child = icon, IsHitTestVisible = false, Opacity = 0,
            RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new TransformGroup { Children = { scale, move } },
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 14, ShadowDepth = 3, Opacity = 0.45, Color = Colors.Black, RenderingBias = System.Windows.Media.Effects.RenderingBias.Performance },
        };
        Canvas.SetLeft(circle, s.X - r);
        Canvas.SetTop(circle, s.Y - r);
        _canvas.Children.Add(circle);
        FrameworkElement? label = null;
        if (EdgesApp.Config.Orbit.ShowLabels)
        {
            var t = ShadowedLabel(EdgesUi.Name(action));
            t.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            // Outside the ring, along the slice's direction.
            double a = s.AngleDeg * Math.PI / 180;
            double lx = s.X + Math.Cos(a) * (r + 14), ly = s.Y + Math.Sin(a) * (r + 14);
            double w = t.DesiredSize.Width, h = t.DesiredSize.Height;
            Canvas.SetLeft(t, lx - w / 2 + Math.Cos(a) * w / 2);
            Canvas.SetTop(t, ly - h / 2 + Math.Sin(a) * h / 2);
            t.Opacity = 0;
            _canvas.Children.Add(t);
            Anim.Fade(t, 1, 180, delayMs: delayMs + 80);
            label = t;
        }
        Anim.Fade(circle, 1, 140, delayMs: delayMs);
        Anim.To(scale, ScaleTransform.ScaleXProperty, 1, 340, Anim.Spring, delayMs: delayMs);
        Anim.To(scale, ScaleTransform.ScaleYProperty, 1, 340, Anim.Spring, delayMs: delayMs);
        Anim.To(move, TranslateTransform.XProperty, 0, 300, Anim.Decelerate, delayMs: delayMs);
        Anim.To(move, TranslateTransform.YProperty, 0, 300, Anim.Decelerate, delayMs: delayMs);
        return new Slot(s.Index, action, circle, scale, label, children);
    }

    /// <summary>
    /// A slice's name, readable on any background (white pages included): a black, blurred copy of the text behind it
    /// (a dark halo) and a tight dark drop shadow on the text itself. The effects sit on these small text elements only,
    /// never on the ring or the window (an effect on a big container makes all of it redraw through the effect).
    /// </summary>
    static FrameworkElement ShadowedLabel(string text)
    {
        TextBlock Make(Brush fg)
        {
            var tb = Ui.Text(text, 12.5, fg, FontWeights.SemiBold);
            tb.MaxWidth = 110;
            tb.TextAlignment = TextAlignment.Center;
            tb.IsHitTestVisible = false;
            return tb;
        }
        var halo = Make(Brushes.Black);
        halo.Effect = new System.Windows.Media.Effects.BlurEffect { Radius = 7, KernelType = System.Windows.Media.Effects.KernelType.Gaussian, RenderingBias = System.Windows.Media.Effects.RenderingBias.Performance };
        var front = Make(EdgesUi.White);
        front.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 4, ShadowDepth = 1, Direction = 270, Opacity = 1, Color = Colors.Black, RenderingBias = System.Windows.Media.Effects.RenderingBias.Performance };
        // Two halo copies: one blurred copy alone fades to ~half strength; stacked they make a near-black cushion.
        var halo2 = Make(Brushes.Black);
        halo2.Effect = new System.Windows.Media.Effects.BlurEffect { Radius = 4, KernelType = System.Windows.Media.Effects.KernelType.Gaussian, RenderingBias = System.Windows.Media.Effects.RenderingBias.Performance };
        return new Grid { IsHitTestVisible = false, Children = { halo, halo2, front } };
    }

    // ───────── following the finger ─────────

    /// <summary>The finger that opened Orbit moved (screen pixels).</summary>
    public void DragTo((double X, double Y) screen) => Track(screen);

    /// <summary>The finger that opened Orbit lifted.</summary>
    public void DragEnd((double X, double Y) screen)
    {
        if (_plan is null) { _dragging = false; return; }
        var p = Local(_canvas, screen);
        double d = Dist(p.X, p.Y, _plan.CenterX, _plan.CenterY);
        // Let go in the middle soon after it opened (a press and hold without sliding): stay open for a tap.
        if (d < DeadZone && _hot < 0 && _hotChild < 0) { _dragging = false; Highlight(-1); return; }
        _dragging = false;
        Release(screen, tap: false);
    }

    void Track((double X, double Y) screen)
    {
        if (_plan is null || _closing) return;
        var p = Local(_canvas, screen);
        double d = Dist(p.X, p.Y, _plan.CenterX, _plan.CenterY);
        if (_subPlan is not null && d > Radius + SlotR * 0.7)
        {
            int child = RadialLayout.HitTest(_subPlan, p.X, p.Y, Radius + SlotR * 0.7);
            HighlightChild(child);
            if (child >= 0) return;
        }
        else HighlightChild(-1);
        int hit = RadialLayout.HitTest(_plan, p.X, p.Y, DeadZone, Radius + SlotR * 3);
        Highlight(hit);
        // Sliding past a slice with sub-items opens them straight away; resting on it does too, after a moment.
        if (hit >= 0 && _slots[hit].Children.Count > 0 && _subOf != hit && d > Radius + SlotR * 0.6) OpenSub(hit);
    }

    void Release((double X, double Y) screen, bool tap)
    {
        if (_plan is null || _closing) return;
        Track(screen);
        var p = Local(_canvas, screen);
        if (_hotChild >= 0 && _subOf >= 0) { Choose(_slots[_subOf].Children[_hotChild], screen); return; }
        if (_hot >= 0)
        {
            var slot = _slots[_hot];
            // A tap on a slice with sub-items opens them first; its own action is the second tap.
            if (tap && slot.Children.Count > 0 && _subOf != _hot) { OpenSub(_hot); return; }
            Choose(slot.Action, screen);
            return;
        }
        // Middle or outside: close (but not from the very tap that opened it with the hotkey).
        if (PointerTracker.Now - _openedAt > 250 || Dist(p.X, p.Y, _plan.CenterX, _plan.CenterY) > DeadZone) Dismiss();
    }

    void Choose(string action, (double X, double Y) screen)
    {
        // A quick "press" on the chosen slice, then away.
        _closing = true;
        _svc.Run(action, screen, EdgesUi.Name(action));
        LetGo(140);
    }

    public void Dismiss()
    {
        if (_closing) return;
        _closing = true;
        LetGo(120);
    }

    /// <summary>How long Orbit keeps catching input after it starts closing (ms).</summary>
    const int AbsorbMs = 350;

    /// <summary>
    /// Fades away and closes for certain (3.20.2: a fade that never finished used to leave an invisible full-screen
    /// window catching every touch). 3.21.2: it keeps catching input for <see cref="AbsorbMs"/> first, and does
    /// nothing with it. Windows sends the mouse click it makes from a touch a moment after the finger lifts. Before,
    /// Orbit let input through at once, so the tap that closed it (or chose a slice) also clicked whatever was
    /// underneath (a widget, the calendar's edit button). Only the slices fade: the window's near-invisible
    /// background stays, so it keeps catching input until it closes.
    /// </summary>
    void LetGo(int ms)
    {
        Anim.Fade(_canvas, 0, ms);
        var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(Math.Max(ms, AbsorbMs)) };
        t.Tick += (_, _) =>
        {
            t.Stop();
            try { IsHitTestVisible = false; if (Hwnd != IntPtr.Zero) EdgesWin32.SetClickThrough(Hwnd, true); } catch { }
            try { if (IsLoaded) Close(); } catch { }
        };
        t.Start();
    }

    void Highlight(int index)
    {
        if (index == _hot) return;
        if (_hot >= 0 && _hot < _slots.Count) SetHot(_slots[_hot], false);
        _hot = index;
        _dwell.Stop();
        if (index >= 0 && index < _slots.Count)
        {
            SetHot(_slots[index], true);
            ShowName(EdgesUi.Name(_slots[index].Action));
            if (_slots[index].Children.Count > 0 && _subOf != index) { _dwellOn = index; _dwell.Start(); }
        }
        else if (_hotChild < 0) ShowName(null);
    }

    void HighlightChild(int index)
    {
        if (index == _hotChild) return;
        if (_hotChild >= 0 && _hotChild < _children.Count) SetHot(_children[_hotChild], false);
        _hotChild = index;
        if (index >= 0 && index < _children.Count)
        {
            SetHot(_children[index], true);
            ShowName(EdgesUi.Name(_children[index].Action));
        }
        // Off the sub-ring and back on its slice: the glow returns to it.
        else if (_hot >= 0 && _hot < _slots.Count && _glow.On is null && _glow.Available) _glow.Target(_slots[_hot]);
    }

    void SetHot(Slot s, bool on)
    {
        // The accent glow when it's on (Settings › Appearance › Accent glow, and the selection highlight is the
        // glow); otherwise the solid highlight as before.
        bool glow = on && _glow.Available;
        s.Circle.Background = on && !glow ? EdgesUi.GlassHot : EdgesUi.Glass;
        if (on) _glow.Target(glow ? s : null);
        else if (_glow.On == s) _glow.Target(null);
        // The "haptic" pop: a quick overshoot when the finger lands on a slice.
        Anim.To(s.Scale, ScaleTransform.ScaleXProperty, on ? 1.2 : 1, on ? 260 : 160, on ? Anim.Spring : Anim.EaseOut);
        Anim.To(s.Scale, ScaleTransform.ScaleYProperty, on ? 1.2 : 1, on ? 260 : 160, on ? Anim.Spring : Anim.EaseOut);
    }

    void ShowName(string? name)
    {
        if (_plan is null) return;
        if (string.IsNullOrEmpty(name)) { Anim.Fade(_namePill, 0, 120); return; }
        _name.Text = name;
        _namePill.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var sz = _namePill.DesiredSize;
        // Above the hub, or below it when the ring sits at the top of the screen.
        double y = _plan.CenterY - DeadZone - 10 - sz.Height;
        if (y < 8) y = _plan.CenterY + DeadZone + 10;
        Canvas.SetLeft(_namePill, _plan.CenterX - sz.Width / 2);
        Canvas.SetTop(_namePill, y);
        Anim.Fade(_namePill, 1, 90);
    }

    void OpenSub(int parent)
    {
        if (_plan is null || parent < 0 || parent >= _slots.Count || _slots[parent].Children.Count == 0) return;
        if (_glow.On is { } g && _children.Contains(g)) _glow.Target(null);
        foreach (var c in _children) { _canvas.Children.Remove(c.Circle); if (c.Label is not null) _canvas.Children.Remove(c.Label); }
        _children.Clear();
        _hotChild = -1;
        _subOf = parent;
        var tl = Local(_canvas, (_mon.Work.X, _mon.Work.Y));
        var br = Local(_canvas, (_mon.Work.Right, _mon.Work.Bottom));
        var kids = _slots[parent].Children;
        _subPlan = RadialLayout.PlanSubRing(kids.Count, _plan.CenterX, _plan.CenterY, _plan.Slots[parent].AngleDeg, Radius + 2 * SlotR + 12, 30,
            ChildR + 6, new DRect(tl.X, tl.Y, br.X - tl.X, br.Y - tl.Y), 10);
        for (int i = 0; i < _subPlan.Slots.Count; i++) _children.Add(AddSlot(_subPlan.Slots[i], kids[i], Array.Empty<string>(), ChildR, i * 14));
    }

    static double Dist(double ax, double ay, double bx, double by) => Math.Sqrt((ax - bx) * (ax - bx) + (ay - by) * (ay - by));
}
