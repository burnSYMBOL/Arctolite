using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Arctolite.Services;

namespace Arctolite.UI;

/// <summary>What the coach-mark tutorial needs from the launcher (see LauncherWindow.Tutorial.cs).</summary>
public sealed class TutorialEnv
{
    /// <summary>The launcher's root grid: the dim goes in it just above <see cref="Below"/>, the bubble on top of everything.</summary>
    public required Grid Root { get; init; }
    /// <summary>Home's content (top bar, pages, dock, widgets). Folders, menus, sheets and Settings stay above the dim.</summary>
    public required UIElement Below { get; init; }
    /// <summary>The element a target is now (null: not on screen).</summary>
    public required Func<TutorialTarget, FrameworkElement?> Target { get; init; }
    /// <summary>The open app menu, which the bubble keeps clear of.</summary>
    public required Func<FrameworkElement?> OpenMenu { get; init; }
    /// <summary>What's open over Home right now.</summary>
    public required Func<TutorialOverlay> Open { get; init; }
    /// <summary>Moves Home to where a step can be done.</summary>
    public required Action<TutorialStart> Prepare { get; init; }
    /// <summary>"Continue" on the paused pill: closes menus, search, folders, Arctolite Center, edit mode.</summary>
    public required Action CloseOverlays { get; init; }
    /// <summary>Whether the launcher is on screen (the tutorial waits, hidden, while it isn't).</summary>
    public required Func<bool> Visible { get; init; }
    /// <summary>Called on every tick: the launcher checks state it can't raise events for and calls <see cref="CoachTutorial.Signal"/>.</summary>
    public Action? Poll { get; init; }

    // ───────── the demos (each step shows itself first, see TutorialDemoLogic.cs) ─────────

    /// <summary>A step's demo on this PC (empty: none).</summary>
    public Func<TutorialStepId, IReadOnlyList<DemoOp>>? DemoScript { get; init; }
    /// <summary>Where the pretend finger goes for an op (and, for a drag, where to).</summary>
    public Func<DemoOp, DemoPoints>? DemoWhere { get; init; }
    /// <summary>Does the op for real. False when it can't (the demo stops there).</summary>
    public Func<DemoOp, CancellationToken, Task<bool>>? DemoPerform { get; init; }
    /// <summary>Closes everything a demo may have left open (menus, sheets, folders, search, Center, Settings, the island).</summary>
    public Action? DemoCleanup { get; init; }
    /// <summary>A demo starts (true) or stops: the launcher stays up while Center or the island take focus.</summary>
    public Action<bool>? DemoActive { get; init; }
    /// <summary>Something open over Home the bubble should keep clear of (the top sheet, Settings), or null.</summary>
    public Func<FrameworkElement?>? Avoid { get; init; }
    /// <summary>The edge handle the Edges demo shows: right edge (else left), its centre and length as a share of the edge.</summary>
    public Func<(bool Right, double Position, double Length)>? EdgeHandle { get; init; }
    /// <summary>The tour is over (however it ended): Home is put back as it was before it.</summary>
    public Action? Restore { get; init; }
}

/// <summary>Where a demo op points: the element (and for a drag, the one it's dropped on).</summary>
public readonly record struct DemoPoints(FrameworkElement? At, FrameworkElement? To = null);

/// <summary>
/// The interactive tutorial after setup (and from Settings › General › Interactive tutorial): coach marks on the real
/// home screen. Each step dims Home except the thing it's about (a spotlight cut out of the dim, so that thing can be
/// used right there, with a pulsing ring around it) and shows a small bubble with what to do, Back / Next / Skip and
/// step dots. The step finishes when the user actually does it (the launcher reports it with <see cref="Signal"/>) or
/// taps Next. While something else is open over Home (a sheet, Settings, a folder, search, Arctolite Center) the
/// tutorial waits as a small "paused" pill. Steps for things this PC hasn't got are left out (rules in
/// <see cref="TutorialSteps"/>, <see cref="TutorialRules"/>).
/// <para>
/// 3.14: each step first demonstrates itself (TutorialDemoLogic.cs): a pretend finger moves to the thing and the app
/// does it for real (the pages swipe, a folder is made, a widget's sheet opens and its colour changes…), then the user
/// can try it. Touching anything stops the demo; "Replay this step" plays it again. With reduced motion there's no
/// finger and states just change. Everything is put back when the tour ends (<see cref="TutorialEnv.Restore"/>).
/// </para>
/// <para>
/// The dim outside the spotlight takes clicks (so the step is about one thing); the spotlight passes them through
/// (the dim's geometry has a hole there). All brushes are its own (never shared Theme brushes animated or frozen).
/// </para>
/// </summary>
public sealed class CoachTutorial
{
    /// <summary>The tutorial running now (the launcher reports what the user does to it).</summary>
    public static CoachTutorial? Current { get; private set; }

    /// <summary>Runs the tutorial; finishes when it's done or skipped. A second call while one runs just returns.</summary>
    public static Task Run(TutorialEnv env, TutorialFeatures features)
    {
        if (Current is not null) return Task.CompletedTask;
        var steps = TutorialSteps.For(Brand.Name, features);
        if (steps.Count == 0) return Task.CompletedTask;
        var t = new CoachTutorial(env, new TutorialRun(steps));
        Current = t;
        t.Begin();
        return t._done.Task;
    }

    /// <summary>The user did something (opened a menu, changed page…). Finishes the step it belongs to, if that's showing.</summary>
    public static void Report(TutorialSignal s) => Current?.Signal(s);

    readonly TutorialEnv _env;
    readonly TutorialRun _run;
    readonly TaskCompletionSource _done = new();
    readonly DispatcherTimer _tick = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(150) };

    // The dim with its hole, and the ring (just above Home's content).
    readonly Canvas _dimHost = new() { ClipToBounds = true };
    readonly System.Windows.Shapes.Path _dim = new();
    readonly RectangleGeometry _outer = new(), _hole = new() { RadiusX = 18, RadiusY = 18 };
    readonly SolidColorBrush _dimBrush = new(Color.FromArgb(0x99, 0x00, 0x00, 0x00));
    readonly Border _ring = new() { CornerRadius = new CornerRadius(20), BorderThickness = new Thickness(3), IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    readonly ScaleTransform _ringScale = new(1, 1);
    readonly SolidColorBrush _ringBrush = new(Theme.Accent);
    // The bubble and the paused pill (on top of everything).
    readonly Canvas _layer = new();
    readonly Border _bubble, _pill;
    readonly StackPanel _body = new();

    // The demo: a pretend finger, a ring around what it touches, a dragged icon and the edge handle it shows.
    readonly Grid _finger = new() { Width = 46, Height = 46, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    readonly TranslateTransform _fingerT = new();
    readonly ScaleTransform _fingerS = new(1, 1);
    readonly Border _demoRing = new() { CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(3), IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    readonly SolidColorBrush _demoRingBrush = new(Theme.Accent);
    readonly Border _edgePill = new() { IsHitTestVisible = false, Visibility = Visibility.Collapsed, CornerRadius = new CornerRadius(4) };
    TutorialDemoRun? _demo;
    CancellationTokenSource? _demoCts;
    bool _demoActive, _settling;
    /// <summary>Until then, what a demo's cleanup is closing is still sliding away: no "paused" pill for it.</summary>
    DateTime _graceUntil;
    FrameworkElement? _ghost;

    TutorialBox _spot, _spotTo;
    bool _prepared, _advancing, _closed, _pulsing;
    int _gen;
    bool _centredLogged, _hiddenLogged, _sizeLogged;
    int _shownIndex = -1;

    CoachTutorial(TutorialEnv env, TutorialRun run)
    {
        _env = env;
        _run = run;
        _dim.Fill = _dimBrush;
        _dim.Data = new GeometryGroup { FillRule = FillRule.EvenOdd, Children = { _outer, _hole } };
        _dim.Cursor = System.Windows.Input.Cursors.Arrow;
        _dimHost.Children.Add(_dim);
        _ring.BorderBrush = _ringBrush;
        _ring.RenderTransform = _ringScale;
        _ring.RenderTransformOrigin = new Point(0.5, 0.5);
        _dimHost.Children.Add(_ring);
        AutomationProperties.SetName(_dim, "Tutorial (the highlighted part can be used)");
        // The dim outside the spotlight swallows taps and clicks (they'd otherwise reach the launcher's own handlers).
        _dim.MouseDown += (_, e) => e.Handled = true;
        _dim.MouseUp += (_, e) => e.Handled = true;
        _dim.TouchDown += (_, e) => e.Handled = true;
        _dim.TouchUp += (_, e) => e.Handled = true;
        _dim.StylusDown += (_, e) => e.Handled = true;

        _bubble = Card(22);
        _bubble.Child = _body;
        _bubble.Padding = new Thickness(22, 18, 22, 16);
        AutomationProperties.SetName(_bubble, "Tutorial");
        _layer.Children.Add(_bubble);

        _pill = Card(26);
        _pill.Padding = new Thickness(18, 8, 8, 8);
        _pill.Visibility = Visibility.Collapsed;
        var pillRow = new StackPanel { Orientation = Orientation.Horizontal };
        var pillText = Ui.Text("Tutorial paused: close this to carry on", 14, Theme.Text);
        pillText.Margin = new Thickness(0, 0, 12, 0);
        pillRow.Children.Add(pillText);
        var cont = new GlassButton(null, "Continue", accent: true);
        cont.Click += () => { try { _env.CloseOverlays(); } catch (Exception ex) { Log.Warn("Tutorial: closing overlays: " + ex.Message); } };
        var end = new GlassButton(null, "End tour") { Margin = new Thickness(8, 0, 0, 0) };
        end.Click += Skip;
        pillRow.Children.Add(cont);
        pillRow.Children.Add(end);
        _pill.Child = pillRow;
        AutomationProperties.SetName(_pill, "Tutorial paused");
        _layer.Children.Add(_pill);

        // The finger: a soft white disc with a rim (its own brushes), above everything but the bubble.
        _finger.Children.Add(new Ellipse
        {
            Fill = new SolidColorBrush(Color.FromArgb(0x70, 0xFF, 0xFF, 0xFF)),
            Stroke = new SolidColorBrush(Color.FromArgb(0xE6, 0xFF, 0xFF, 0xFF)), StrokeThickness = 2.5,
            Effect = Anim.LowPower ? null : new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 14, ShadowDepth = 2, Opacity = 0.45, Color = Colors.Black },
        });
        _finger.Children.Add(new Ellipse { Width = 14, Height = 14, Fill = new SolidColorBrush(Color.FromArgb(0xD0, 0xFF, 0xFF, 0xFF)) });
        var tg = new TransformGroup();
        tg.Children.Add(_fingerS);
        tg.Children.Add(_fingerT);
        _finger.RenderTransform = tg;
        _finger.RenderTransformOrigin = new Point(0.5, 0.5);
        _demoRing.BorderBrush = _demoRingBrush;
        _edgePill.Background = new SolidColorBrush(Color.FromArgb(0xF0, Theme.Accent.R, Theme.Accent.G, Theme.Accent.B));
        _edgePill.Effect = Anim.LowPower ? null : new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, ShadowDepth = 0, Opacity = 0.9, Color = Theme.Accent };
        _layer.Children.Insert(0, _edgePill);
        _layer.Children.Insert(1, _demoRing);
        _layer.Children.Add(_finger);
        Panel.SetZIndex(_bubble, 10);
        Panel.SetZIndex(_pill, 10);
    }

    /// <summary>A card with its own fill and rim (Light/Dark/OLED from the current theme when the tutorial starts).</summary>
    static Border Card(double radius) => new()
    {
        CornerRadius = new CornerRadius(radius),
        Background = new SolidColorBrush(Theme.IsDark ? Color.FromArgb(0xF4, 0x1C, 0x20, 0x2A) : Color.FromArgb(0xF7, 0xF8, 0xF9, 0xFC)),
        BorderBrush = new SolidColorBrush(Color.FromArgb(0xB0, Theme.Accent.R, Theme.Accent.G, Theme.Accent.B)),
        BorderThickness = new Thickness(1.5),
        Effect = Anim.LowPower ? null : new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 32, ShadowDepth = 8, Direction = 270, Opacity = Theme.IsDark ? 0.5 : 0.22, Color = Colors.Black },
    };

    void Begin()
    {
        try
        {
            var root = _env.Root;
            int at = root.Children.IndexOf(_env.Below);
            root.Children.Insert(at < 0 ? root.Children.Count : at + 1, _dimHost);
            Grid.SetRowSpan(_dimHost, Math.Max(1, root.RowDefinitions.Count));
            Grid.SetColumnSpan(_dimHost, Math.Max(1, root.ColumnDefinitions.Count));
            root.Children.Add(_layer);
            Grid.SetRowSpan(_layer, Math.Max(1, root.RowDefinitions.Count));
            Grid.SetColumnSpan(_layer, Math.Max(1, root.ColumnDefinitions.Count));
            Panel.SetZIndex(_layer, 30000);
            _dimHost.Opacity = 0;
            _layer.Opacity = 0;
            Anim.Fade(_dimHost, 1, 220);
            Anim.Fade(_layer, 1, 220);
            _tick.Tick += (_, _) => Tick();
            _tick.Start();
            // 3.17: no polling and no breathing ring while nobody can see Home; it picks up at once when seen.
            Seen.PresenceTimers.Pause(_tick, root, resumed: Tick, stillWanted: () => !_closed);
            Seen.PresenceWatch.Attach(root, seen => { if (!seen) StopPulse(); else if (!_closed && _ring.Visibility == Visibility.Visible) StartPulse(); });
            // Touching, clicking or typing anywhere but the bubble stops a demo (the user is trying it).
            root.PreviewMouseDown += OnUserInput;
            root.PreviewTouchDown += OnUserInput;
            root.PreviewStylusDown += OnUserInput;
            root.PreviewKeyDown += OnUserInput;
            root.PreviewMouseWheel += OnUserInput;
            Log.Note($"Tutorial started ({root.ActualWidth:0}×{root.ActualHeight:0}, home content {(at < 0 ? "not found: dim on top" : "found")}): " + string.Join(", ", _run.Steps.Select(s => s.Id)));
            Enter();
        }
        catch (Exception ex) { Log.Error("Tutorial", ex); Close(); }
    }

    // ───────── moving through the steps ─────────

    void Enter()
    {
        _prepared = _advancing = false;
        _centredLogged = false;
        _gen++;
        // Next or Back in the middle of a demo: what it opened is closed. (A finished demo closed its own; what the user
        // opened, after taking over or while trying the step, stays, and the next step waits for it as before.)
        StopDemo(cleanup: _demo is { Playing: true });
        _demo = null;
        if (_run.Finished) { Close(); return; }
        if (_run.Current is { } cur)
        {
            Log.Note($"Tutorial step {_run.Index + 1} of {_run.Steps.Count}: {cur.Id} (points at {cur.Target})");
            IReadOnlyList<DemoOp> ops = Array.Empty<DemoOp>();
            try { ops = _env.DemoScript?.Invoke(cur.Id) ?? ops; } catch (Exception ex) { Log.Warn("Tutorial demo script: " + ex.Message); }
            _demo = new TutorialDemoRun(ops);
        }
        BuildBubble(success: false);
        Tick();
    }

    void Next()
    {
        if (_closed) return;
        _run.Next();
        Enter();
    }

    void Back()
    {
        if (_closed || !_run.Back()) return;
        Enter();
    }

    void Skip()
    {
        if (_closed) return;
        _run.End();
        Log.Note($"Tutorial skipped at {_run.Index + 1} of {_run.Steps.Count}");
        Close();
    }

    /// <summary>The user did something: if it's the current step's action, a tick of praise and on to the next step.</summary>
    public void Signal(TutorialSignal s)
    {
        // What a demo does itself isn't the user doing the step.
        if (_closed || _advancing || !TutorialDemoRules.AcceptSignal(_demo) || !_run.Signal(s)) return;
        _advancing = true;
        BuildBubble(success: true);
        int gen = _gen;
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(Anim.Enabled ? 900 : 600) };
        t.Tick += (_, _) => { t.Stop(); if (!_closed && _advancing && gen == _gen) Next(); };
        t.Start();
    }

    /// <summary>Arctolite is closing mid-tour: ends it at once (Home is put back before saving).</summary>
    public void EndNow()
    {
        if (_closed) return;
        _run.End();
        Log.Note("Tutorial ended: Arctolite is closing");
        Close(animate: false);
    }

    void Close() => Close(animate: true);

    void Close(bool animate)
    {
        if (_closed) return;
        _closed = true;
        _tick.Stop();
        StopPulse();
        StopDemo(cleanup: true);
        try
        {
            var root = _env.Root;
            root.PreviewMouseDown -= OnUserInput;
            root.PreviewTouchDown -= OnUserInput;
            root.PreviewStylusDown -= OnUserInput;
            root.PreviewKeyDown -= OnUserInput;
            root.PreviewMouseWheel -= OnUserInput;
        }
        catch { }
        // Everything the demos (and trying things) changed goes back as it was before the tour.
        try { _env.Restore?.Invoke(); } catch (Exception ex) { Log.Error("Tutorial: putting Home back", ex); }
        if (Current == this) Current = null;
        void Remove()
        {
            try { _env.Root.Children.Remove(_dimHost); _env.Root.Children.Remove(_layer); }
            catch (Exception ex) { Log.Warn("Tutorial: " + ex.Message); }
        }
        if (animate && Anim.Enabled) { _dimHost.IsHitTestVisible = _layer.IsHitTestVisible = false; Anim.Fade(_dimHost, 0, 200); Anim.Fade(_layer, 0, 200, Remove); }
        else Remove();
        Log.Note($"Tutorial over ({_run.Done.Count} of {_run.Steps.Count} steps done{(_run.Skipped ? ", skipped" : "")})");
        _done.TrySetResult();
    }

    // ───────── every tick: where things are, and whether to wait ─────────

    void Tick()
    {
        if (_closed) return;
        try
        {
            bool visible = _env.Visible();
            _dimHost.Visibility = _layer.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            if (!visible)
            {
                if (!_hiddenLogged) { _hiddenLogged = true; Log.Note("Tutorial: waiting, hidden, while the launcher isn't on screen"); }
                return;
            }
            if (_hiddenLogged) { _hiddenLogged = false; Log.Note("Tutorial: launcher back on screen"); }
            _env.Poll?.Invoke();
            if (_closed || _run.Current is not { } step) return;
            if (_advancing) { Place(step, Element(step)); return; } // the praise shows where the step was

            if (!_settling && TutorialDemoRules.MayWait(_demo) && TutorialRules.ShouldWait(step, _env.Open()))
            {
                if (DateTime.UtcNow < _graceUntil) return; // still closing what a demo opened
                // Something else is open over Home: just the paused pill until it's closed.
                ShowWaiting(true);
                return;
            }
            ShowWaiting(false);
            if (!_prepared)
            {
                _prepared = true;
                try { _env.Prepare(step.Start); } catch (Exception ex) { Log.Warn("Tutorial: prepare: " + ex.Message); }
                // Then the step shows itself (once; "Replay this step" plays it again).
                if (_demo is { State: DemoState.Ready }) PlayDemo();
            }
            // A step whose target isn't on screen (switched off, nothing to point at): shown centred, never skipped.
            var element = Element(step);
            if (TutorialRules.ShowCentred(step, element is not null) && !_centredLogged)
            {
                _centredLogged = true;
                Log.Note($"Tutorial: {step.Id}: no {step.Target} on screen, shown centred");
            }
            Place(step, element);
        }
        catch (Exception ex) { Log.Warn("Tutorial tick: " + ex.Message); }
    }

    FrameworkElement? Element(TutorialStep step)
    {
        var e = Usable(_env.Target(step.Target));
        if (e is null && TutorialRules.Fallback(step.Target) is var fb and not TutorialTarget.None) e = Usable(_env.Target(fb));
        return e;
    }

    static FrameworkElement? Usable(FrameworkElement? e) => e is { IsVisible: true, ActualWidth: > 0, ActualHeight: > 0 } ? e : null;

    TutorialBox Area => new(0, 0, _env.Root.ActualWidth, _env.Root.ActualHeight);

    TutorialBox? BoxOf(FrameworkElement? e)
    {
        if (e is null) return null;
        try
        {
            var r = e.TransformToAncestor(_env.Root).TransformBounds(new Rect(0, 0, e.ActualWidth, e.ActualHeight));
            return new TutorialBox(r.X, r.Y, r.Width, r.Height);
        }
        catch { return null; } // not in the launcher's tree (a moment while it's rebuilt)
    }

    void Place(TutorialStep step, FrameworkElement? element)
    {
        var area = Area;
        if (area.IsEmpty) { if (!_sizeLogged) { _sizeLogged = true; Log.Note("Tutorial: the launcher has no size yet"); } return; }
        _outer.Rect = new Rect(0, 0, area.W, area.H);
        var target = BoxOf(element);
        double pad = step.Target == TutorialTarget.HomePages ? 4 : 10;
        var spot = target is { } t ? TutorialLayout.Spotlight(t, pad, area) : default;
        MoveSpot(spot);

        // The bubble: beside the spotlight (and clear of an open app menu).
        double w = Math.Min(400, Math.Max(260, area.W - 32));
        _bubble.Width = w;
        _bubble.Measure(new Size(w, double.PositiveInfinity));
        double h = _bubble.DesiredSize.Height;
        var avoid = step.Target == TutorialTarget.AppMenu || _demoActive ? BoxOf(Usable(_env.OpenMenu())) : null;
        // A spot as big as the pages: the bubble sits over its bottom rather than off to the side.
        var anchor = spot.IsEmpty || spot.W * spot.H > area.W * area.H * 0.45 ? (TutorialBox?)null : spot;
        // A sheet or Settings open over Home (a demo opened it): the bubble goes beside that instead.
        if (BoxOf(Usable(_env.Avoid?.Invoke())) is { } over) { anchor = null; avoid = over; }
        var (x, y, _) = TutorialLayout.PlaceBubble(anchor, w, h, area, avoid: avoid);
        Canvas.SetLeft(_bubble, Math.Round(x));
        Canvas.SetTop(_bubble, Math.Round(y));
    }

    bool _waiting;

    void ShowWaiting(bool wait)
    {
        bool was = _waiting;
        _waiting = wait;
        if (was && !wait) DrawSpot(); // the ring comes back where it was
        _pill.Visibility = wait ? Visibility.Visible : Visibility.Collapsed;
        _bubble.Visibility = wait ? Visibility.Collapsed : Visibility.Visible;
        _dim.Visibility = wait ? Visibility.Collapsed : Visibility.Visible;
        _demoRing.Visibility = wait ? Visibility.Collapsed : _demoRing.Visibility;
        if (wait) { _ring.Visibility = Visibility.Collapsed; StopPulse(); }
        if (!wait) return;
        var area = Area;
        _pill.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(_pill, Math.Round(Math.Max(16, (area.W - _pill.DesiredSize.Width) / 2)));
        Canvas.SetTop(_pill, Math.Round(Math.Max(16, area.H - _pill.DesiredSize.Height - 28)));
    }

    // ───────── the spotlight (eases to a new target) and its ring ─────────

    bool _rendering;

    void MoveSpot(TutorialBox to)
    {
        if (!TutorialLayout.Moved(_spotTo, to) && !TutorialLayout.Moved(_spot, to)) return;
        _spotTo = to;
        if (!Anim.Enabled || Anim.Reduced || _spot.IsEmpty || to.IsEmpty) { _spot = to; DrawSpot(); return; }
        if (!_rendering) { _rendering = true; CompositionTarget.Rendering += OnRender; }
    }

    void OnRender(object? sender, EventArgs e)
    {
        _spot = TutorialLayout.Moved(_spot, _spotTo) ? TutorialLayout.Lerp(_spot, _spotTo, 0.22) : _spotTo;
        DrawSpot();
        if (!TutorialLayout.Moved(_spot, _spotTo) || _closed) { _spot = _spotTo; DrawSpot(); CompositionTarget.Rendering -= OnRender; _rendering = false; }
    }

    void DrawSpot()
    {
        if (_spot.IsEmpty)
        {
            _hole.Rect = Rect.Empty;
            _ring.Visibility = Visibility.Collapsed;
            StopPulse();
            return;
        }
        var r = new Rect(_spot.X, _spot.Y, _spot.W, _spot.H);
        double radius = Math.Min(22, Math.Min(r.Width, r.Height) / 2);
        _hole.Rect = r;
        _hole.RadiusX = _hole.RadiusY = radius;
        _ring.Width = r.Width + 6;
        _ring.Height = r.Height + 6;
        _ring.CornerRadius = new CornerRadius(radius + 3);
        Canvas.SetLeft(_ring, r.X - 3);
        Canvas.SetTop(_ring, r.Y - 3);
        _ring.Visibility = Visibility.Visible;
        StartPulse();
    }

    /// <summary>The ring breathes (its own transform and opacity), unless animations are off or reduced.</summary>
    void StartPulse()
    {
        if (_pulsing || !Anim.Enabled || Anim.Reduced || Anim.LowPower) return;
        _pulsing = true;
        var grow = new DoubleAnimation(1, 1.035, TimeSpan.FromMilliseconds(900)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = Anim.EaseInOut };
        _ringScale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        _ringScale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
        _ring.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, 0.45, TimeSpan.FromMilliseconds(900)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = Anim.EaseInOut });
    }

    void StopPulse()
    {
        if (!_pulsing) return;
        _pulsing = false;
        _ringScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        _ringScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        _ring.BeginAnimation(UIElement.OpacityProperty, null);
    }

    // ───────── the bubble ─────────

    void BuildBubble(bool success)
    {
        if (_run.Current is not { } step) return;
        _body.Children.Clear();
        var top = new DockPanel { LastChildFill = true };
        var count = Ui.Text(TutorialRules.Progress(_run), 13, Theme.SubText, FontWeights.SemiBold);
        var skip = new GlassButton(null, _run.IsLast ? "Close" : "Skip tour") { MinHeight = 44, Padding = new Thickness(12, 0, 12, 0) };
        skip.Click += Skip;
        AutomationProperties.SetName(skip, _run.IsLast ? "Close the tutorial" : "Skip the tutorial");
        DockPanel.SetDock(skip, Dock.Right);
        top.Children.Add(skip);
        top.Children.Add(count);
        _body.Children.Add(top);

        var title = Ui.Text(step.Title, 20, Theme.Text, FontWeights.SemiBold, wrap: true);
        title.Margin = new Thickness(0, 6, 0, 6);
        _body.Children.Add(title);
        var body = Ui.Text(step.Body, 15, Theme.SubText, wrap: true);
        body.LineHeight = Theme.Fs(15) * 1.35;
        _body.Children.Add(body);

        if (success)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
            row.Children.Add(Ui.Icon(Glyph.Check, 16, new SolidColorBrush(Color.FromRgb(0x34, 0xC7, 0x59))));
            var nice = Ui.Text("Nice, that's it!", 15, Theme.Text, FontWeights.SemiBold);
            nice.Margin = new Thickness(8, 0, 0, 0);
            row.Children.Add(nice);
            _body.Children.Add(row);
        }
        else if (TutorialDemoRules.Hint(_demo?.State ?? DemoState.Finished, step.CompletedBy is not null, false) is { Length: > 0 } line)
        {
            var hint = Ui.Text(line, 13, Theme.SubText, wrap: true);
            hint.Margin = new Thickness(0, 8, 0, 0);
            hint.FontStyle = FontStyles.Italic;
            _body.Children.Add(hint);
        }

        // Dots, then Back and Next.
        var dots = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 14, 0, 10) };
        for (int i = 0; i < _run.Steps.Count; i++)
        {
            bool on = i == _run.Index;
            var dot = new Border { Width = on ? 18 : 7, Height = 7, CornerRadius = new CornerRadius(3.5), Margin = new Thickness(3, 0, 3, 0) };
            dot.Background = on ? Theme.AccentBrush : _run.Done.Contains(_run.Steps[i].Id) ? Theme.SubText : Theme.Track;
            dots.Children.Add(dot);
        }
        AutomationProperties.SetName(dots, $"Step {_run.Index + 1} of {_run.Steps.Count}");
        _body.Children.Add(dots);

        var buttons = new Grid();
        buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        if (!_run.IsFirst)
        {
            var back = new GlassButton(Glyph.Back, "Back", glyphSize: 14) { MinWidth = 100 };
            back.Click += Back;
            AutomationProperties.SetName(back, "Previous step");
            buttons.Children.Add(back);
        }
        if (_demo is { CanReplay: true } && !success)
        {
            // Plays the step's demo again (after closing whatever is open).
            var replay = new GlassButton(Glyph.Refresh, "Replay this step", glyphSize: 14) { Margin = new Thickness(8, 0, 8, 0), HorizontalAlignment = HorizontalAlignment.Center };
            replay.Click += Replay;
            AutomationProperties.SetName(replay, "Replay this step's demo");
            Grid.SetColumn(replay, 1);
            buttons.Children.Add(replay);
        }
        var next = new GlassButton(null, _run.IsLast ? "Done" : _run.IsFirst ? "Start" : "Next", accent: true) { MinWidth = 120 };
        next.Click += () => { if (_run.IsLast) { _run.Next(); Close(); } else Next(); };
        AutomationProperties.SetName(next, _run.IsLast ? "Finish the tutorial" : "Next step");
        Grid.SetColumn(next, 2);
        buttons.Children.Add(next);
        _body.Children.Add(buttons);

        if (_shownIndex != _run.Index || success)
        {
            _shownIndex = _run.Index;
            Ui.Announce(_bubble, success ? "Done. " + step.Title : $"{step.Title}. Step {_run.Index + 1} of {_run.Steps.Count}. {step.Body}");
            if (!success && Anim.Enabled)
            {
                _bubble.Opacity = 0;
                Anim.Fade(_bubble, 1, 220);
            }
        }
    }

    // ───────── the demo: a pretend finger, then the real thing ─────────

    bool Reduced => Anim.Reduced || !Anim.Enabled;
    bool FingerOn => DemoTiming.ShowFinger(Anim.Reduced, Anim.Enabled);

    void Replay()
    {
        if (_closed || _demo is not { CanReplay: true } || _run.Current is not { } step) return;
        Log.Note($"Tutorial: replaying {step.Id}");
        StopDemo(cleanup: true);
        try { _env.Prepare(step.Start); } catch (Exception ex) { Log.Warn("Tutorial: prepare: " + ex.Message); }
        // Let what was closed slide away first.
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(Reduced ? 60 : 320) };
        var demo = _demo;
        t.Tick += (_, _) => { t.Stop(); if (!_closed && _demo == demo) PlayDemo(); };
        t.Start();
    }

    /// <summary>The user touched something: the demo stops where it is (they're trying it), unless it was the bubble.</summary>
    void OnUserInput(object? sender, RoutedEventArgs e)
    {
        if (_closed || _demo is not { Playing: true }) return;
        bool onUi = e.OriginalSource is DependencyObject d && IsInside(d, _layer);
        if (!TutorialDemoRules.StopsDemo(onUi)) return;
        if (_demo.Interrupt())
        {
            Log.Note("Tutorial: demo paused (the user took over)");
            _demoCts?.Cancel();
            FinishDemoVisuals();
            BuildBubble(success: false);
        }
    }

    static bool IsInside(DependencyObject d, DependencyObject container)
    {
        for (var x = d; x is not null; x = x is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(x) : LogicalTreeHelper.GetParent(x))
            if (x == container) return true;
        return false;
    }

    /// <summary>Stops a demo that's playing; <paramref name="cleanup"/> also closes what demos opened.</summary>
    void StopDemo(bool cleanup)
    {
        _demo?.Stop();
        _demoCts?.Cancel();
        _demoCts = null;
        FinishDemoVisuals();
        if (cleanup)
        {
            try { _env.DemoCleanup?.Invoke(); } catch (Exception ex) { Log.Warn("Tutorial: demo cleanup: " + ex.Message); }
            _graceUntil = DateTime.UtcNow.AddMilliseconds(700);
        }
    }

    void SetDemoActive(bool on)
    {
        if (_demoActive == on) return;
        _demoActive = on;
        try { _env.DemoActive?.Invoke(on); } catch { }
        // While it plays the dim is light and lets everything be seen (input stops the demo anyway).
        _dim.IsHitTestVisible = !on;
        if (Anim.Enabled) Anim.Fade(_dimHost, on ? 0.35 : 1, 220); else _dimHost.Opacity = on ? 0.35 : 1;
    }

    void FinishDemoVisuals()
    {
        HideFinger();
        _demoRing.Visibility = Visibility.Collapsed;
        _edgePill.Visibility = Visibility.Collapsed;
        if (_ghost is not null) { _layer.Children.Remove(_ghost); _ghost = null; }
        SetDemoActive(false);
    }

    async void PlayDemo()
    {
        var demo = _demo;
        if (_closed || demo is null) return;
        int gen = demo.Start();
        if (gen < 0) return;
        _demoCts?.Cancel();
        var cts = _demoCts = new CancellationTokenSource();
        var ct = cts.Token;
        SetDemoActive(true);
        BuildBubble(success: false);
        Log.Note($"Tutorial: demo for {_run.Current?.Id} ({demo.Ops.Count} steps{(Reduced ? ", reduced motion" : "")})");
        bool ok = true;
        try
        {
            await Task.Delay(Reduced ? 250 : 550, ct);
            while (demo.Next(gen) is { } op)
            {
                if (!await RunOp(op, ct)) { ok = false; Log.Note($"Tutorial: demo stopped at {op.Action} (not possible here)"); break; }
                if (!demo.IsCurrent(gen)) return;
            }
            // Let what the demo closed slide away before the user tries (else the "paused" pill flashes up).
            _settling = true;
            for (int i = 0; i < 20 && !_closed && _env.Open() != TutorialOverlay.None; i++) await Task.Delay(100, ct);
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex) { ok = false; Log.Warn("Tutorial demo: " + ex.Message); }
        finally
        {
            _settling = false;
            if (_demoCts == cts) { _demoCts = null; }
            cts.Dispose();
        }
        if (_closed || demo != _demo) return;
        if (!ok) { demo.Stop(); try { _env.DemoCleanup?.Invoke(); } catch { } }
        FinishDemoVisuals();
        BuildBubble(success: false);
    }

    /// <summary>One op: the finger goes there and does its gesture, the app does it for real, then a pause to look.</summary>
    async Task<bool> RunOp(DemoOp op, CancellationToken ct)
    {
        if (op.Action == DemoAction.ShowEdgeHandle) return await ShowEdgeDemo(op, ct);
        if (op.Action == DemoAction.HideEdgeHandle)
        {
            _edgePill.Visibility = Visibility.Collapsed;
            HideFinger();
            await Task.Delay(DemoTiming.HoldMs(op), ct);
            return true;
        }
        var where = _env.DemoWhere?.Invoke(op) ?? default;
        var at = BoxOf(Usable(where.At));
        var to = BoxOf(Usable(where.To));
        bool moves = op.Gesture != DemoGesture.None;
        if (moves && at is null && op.Action != DemoAction.Look) Log.Info($"Tutorial demo: nothing to point at for {op.Action}");
        if (moves && at is { } a)
        {
            Ring(a);
            var start = op.Gesture switch
            {
                DemoGesture.SwipeLeft => new Point(a.X + a.W * 0.72, a.CenterY),
                DemoGesture.SwipeRight => new Point(a.X + a.W * 0.28, a.CenterY),
                _ => new Point(a.CenterX, a.CenterY),
            };
            await MoveFinger(start, DemoTiming.MoveMs(Anim.Reduced, Anim.Enabled), ct);
            int g = DemoTiming.GestureMs(op.Gesture, Anim.Reduced, Anim.Enabled);
            switch (op.Gesture)
            {
                case DemoGesture.Tap:
                    Press(0.78, g / 2);
                    await Task.Delay(g / 2, ct);
                    Press(1, g / 2);
                    break;
                case DemoGesture.Hold:
                    Press(0.8, 160);
                    await Task.Delay(g, ct);
                    break;
                case DemoGesture.SwipeLeft or DemoGesture.SwipeRight:
                {
                    // The swipe and the page move together.
                    Press(0.85, 120);
                    var perform = Perform(op, ct);
                    var end = new Point(op.Gesture == DemoGesture.SwipeLeft ? a.X + a.W * 0.28 : a.X + a.W * 0.72, a.CenterY);
                    await MoveFinger(end, g, ct);
                    Press(1, 120);
                    _demoRing.Visibility = Visibility.Collapsed;
                    bool r = await perform;
                    await Task.Delay(DemoTiming.HoldMs(op), ct);
                    return r;
                }
                case DemoGesture.Drag when to is { } b:
                {
                    // Press and hold, then the icon follows the finger onto the other one.
                    Press(0.85, 140);
                    await Task.Delay(Reduced ? 0 : 380, ct);
                    StartGhost(where.At!, a);
                    Ring(b);
                    var dest = new Point(b.CenterX, b.CenterY);
                    if (_ghost is not null && FingerOn)
                    {
                        var gt = (TranslateTransform)_ghost.RenderTransform;
                        Anim.To(gt, TranslateTransform.XProperty, dest.X - a.W / 2, g, Anim.EaseInOut);
                        Anim.To(gt, TranslateTransform.YProperty, dest.Y - a.H / 2, g, Anim.EaseInOut);
                    }
                    await MoveFinger(dest, g, ct);
                    await Task.Delay(Reduced ? 0 : 350, ct); // held over it: the folder forms
                    Press(1, 120);
                    if (_ghost is not null) { _layer.Children.Remove(_ghost); _ghost = null; }
                    break;
                }
            }
        }
        else if (!moves) HideFinger();
        bool ok = await Perform(op, ct);
        if (op.Gesture is not DemoGesture.Point) _demoRing.Visibility = Visibility.Collapsed;
        await Task.Delay(DemoTiming.HoldMs(op), ct);
        return ok;
    }

    async Task<bool> Perform(DemoOp op, CancellationToken ct)
    {
        if (op.Action == DemoAction.Look || _env.DemoPerform is null) return true;
        bool ok = await _env.DemoPerform(op, ct);
        ct.ThrowIfCancellationRequested();
        // Let it lay out (a sheet or menu appears) before the next op looks for things in it.
        await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);
        return ok;
    }

    async Task<bool> ShowEdgeDemo(DemoOp op, CancellationToken ct)
    {
        var area = Area;
        if (area.IsEmpty) return false;
        var (right, pos, len) = _env.EdgeHandle?.Invoke() ?? (true, 50, 26);
        double h = Math.Clamp(area.H * Math.Clamp(len, 5, 100) / 100, 80, area.H - 20);
        double cy = area.H * Math.Clamp(pos, 0, 100) / 100;
        double top = Math.Clamp(cy - h / 2, 10, area.H - h - 10);
        _edgePill.Width = 7;
        _edgePill.Height = h;
        Canvas.SetLeft(_edgePill, right ? area.W - 10 : 3);
        Canvas.SetTop(_edgePill, top);
        _edgePill.Visibility = Visibility.Visible;
        if (Anim.Enabled && !Anim.Reduced) { _edgePill.Opacity = 0; Anim.Fade(_edgePill, 1, 220); }
        Ring(new TutorialBox(right ? area.W - 22 : 0, top - 8, 22, h + 16));
        if (FingerOn)
        {
            var from = new Point(right ? area.W - 8 : 8, top + h / 2);
            await MoveFinger(from, DemoTiming.MoveMs(Anim.Reduced, Anim.Enabled), ct);
            Press(0.85, 120);
            await MoveFinger(new Point(right ? area.W - 180 : 180, top + h / 2), DemoTiming.GestureMs(op.Gesture, Anim.Reduced, Anim.Enabled), ct);
            Press(1, 120);
        }
        await Task.Delay(DemoTiming.HoldMs(op), ct);
        return true;
    }

    void Ring(TutorialBox b)
    {
        _demoRing.Width = b.W + 12;
        _demoRing.Height = b.H + 12;
        _demoRing.CornerRadius = new CornerRadius(Math.Min(18, Math.Min(b.W, b.H) / 2 + 6));
        Canvas.SetLeft(_demoRing, b.X - 6);
        Canvas.SetTop(_demoRing, b.Y - 6);
        _demoRingBrush.Color = Theme.Accent;
        _demoRing.Visibility = Visibility.Visible;
    }

    async Task MoveFinger(Point p, int ms, CancellationToken ct)
    {
        if (!FingerOn) return;
        double x = p.X - _finger.Width / 2, y = p.Y - _finger.Height / 2;
        if (_finger.Visibility != Visibility.Visible)
        {
            // Appears where it's going (from a little below), rather than flying in from the corner.
            Anim.Set(_fingerT, TranslateTransform.XProperty, x);
            Anim.Set(_fingerT, TranslateTransform.YProperty, y + 40);
            _finger.Opacity = 0;
            _finger.Visibility = Visibility.Visible;
            Anim.Fade(_finger, 1, 180);
        }
        Anim.To(_fingerT, TranslateTransform.XProperty, x, Math.Max(1, ms), Anim.EaseInOut);
        Anim.To(_fingerT, TranslateTransform.YProperty, y, Math.Max(1, ms), Anim.EaseInOut);
        if (ms > 0) await Task.Delay(ms, ct);
    }

    void Press(double scale, int ms)
    {
        if (!FingerOn) return;
        Anim.To(_fingerS, ScaleTransform.ScaleXProperty, scale, Math.Max(1, ms), Anim.EaseOut);
        Anim.To(_fingerS, ScaleTransform.ScaleYProperty, scale, Math.Max(1, ms), Anim.EaseOut);
    }

    void HideFinger()
    {
        if (_finger.Visibility != Visibility.Visible) return;
        if (Anim.Enabled) Anim.Fade(_finger, 0, 160, () => { if (_finger.Opacity < 0.05) _finger.Visibility = Visibility.Collapsed; });
        else _finger.Visibility = Visibility.Collapsed;
        Anim.Set(_fingerS, ScaleTransform.ScaleXProperty, 1);
        Anim.Set(_fingerS, ScaleTransform.ScaleYProperty, 1);
    }

    /// <summary>A picture of the dragged icon that follows the finger (the tile itself stays put until the drop).</summary>
    void StartGhost(FrameworkElement source, TutorialBox at)
    {
        if (!FingerOn) return;
        try
        {
            var ghost = new Border
            {
                Width = at.W, Height = at.H, IsHitTestVisible = false, Opacity = 0.92,
                Background = new VisualBrush(source) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top },
                RenderTransform = new TranslateTransform(at.X, at.Y),
            };
            if (_ghost is not null) _layer.Children.Remove(_ghost);
            _ghost = ghost;
            _layer.Children.Insert(_layer.Children.IndexOf(_finger), ghost);
        }
        catch (Exception ex) { Log.Info("Tutorial: drag picture: " + ex.Message); }
    }
}
