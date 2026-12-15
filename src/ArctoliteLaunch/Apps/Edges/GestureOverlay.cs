using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Arctolite.Core.Apps.Edges;

namespace Arctolite.UI.Apps.Edges;

/// <summary>
/// The see-through, click-through layer over a monitor that shows a swipe's trail and the live label ("→ Keyboard"),
/// and short messages after an action. Only on screen while something is happening.
/// </summary>
internal sealed class GestureOverlay : EdgesOverlay
{
    readonly Canvas _canvas = new() { IsHitTestVisible = false };
    readonly Polyline _trail = new()
    {
        Stroke = new SolidColorBrush(Color.FromArgb(0xB0, 0xFF, 0xFF, 0xFF)), StrokeThickness = 5,
        StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
    };
    readonly Border _label;
    readonly TextBlock _text;
    readonly Grid _meter = new() { Width = 180, Height = 6, Margin = new Thickness(0, 8, 0, 2), Visibility = Visibility.Collapsed };
    readonly Border _meterFill = new() { CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Left, Background = EdgesUi.White };
    readonly DispatcherTimer _hide = new() { Interval = TimeSpan.FromMilliseconds(950) };

    public bool IsClosed { get; private set; }

    public GestureOverlay() : base(true, "Arctolite Edges gesture")
    {
        _trail.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 8, ShadowDepth = 0, Opacity = 0.6, Color = Colors.Black, RenderingBias = System.Windows.Media.Effects.RenderingBias.Performance };
        _text = Ui.Text("", 17, EdgesUi.White, FontWeights.SemiBold);
        _label = new Border
        {
            Background = EdgesUi.Glass, BorderBrush = EdgesUi.Rim, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(20),
            Padding = new Thickness(18, 9, 18, 10), Opacity = 0,
        };
        _meter.Children.Add(new Border { CornerRadius = new CornerRadius(3), Background = new SolidColorBrush(Color.FromArgb(0x50, 0xFF, 0xFF, 0xFF)) });
        _meter.Children.Add(_meterFill);
        _label.Child = new StackPanel { Children = { _text, _meter } };
        _canvas.Children.Add(_trail);
        _canvas.Children.Add(_label);
        Content = _canvas;
        IsHitTestVisible = false;
        _hide.Tick += (_, _) => { _hide.Stop(); Anim.Fade(_label, 0, 200, () => { if (!_hide.IsEnabled) HideNow(); }); };
        Closed += (_, _) => { IsClosed = true; _hide.Stop(); };
    }

    public void Attach(MonitorInfo mon) => Monitor = mon;

    void EnsureShown()
    {
        if (Monitor is null) return;
        if (!IsVisible || Target != Monitor.Bounds) ShowAt(Monitor.Bounds);
    }

    /// <summary>Redraws the trail (physical screen points) and the label near the finger.</summary>
    public void Update(IEnumerable<(double X, double Y)> screenPts, string label, bool ok, (double X, double Y) finger, EdgeSide side)
    {
        EnsureShown();
        _hide.Stop();
        var pts = new PointCollection();
        foreach (var p in screenPts) pts.Add(Local(_canvas, p));
        _trail.Points = pts;
        _trail.Opacity = 1;
        SetLabel(label, ok, finger, side);
    }

    /// <summary>
    /// Live feedback while sliding volume or brightness: "Volume  63 %" with a meter, beside the finger (no trail).
    /// </summary>
    public void ShowLevel(string title, int percent, (double X, double Y) finger, EdgeSide side)
    {
        EnsureShown();
        _hide.Stop();
        _trail.Points = new PointCollection();
        _meter.Visibility = Visibility.Visible;
        _meterFill.Width = Math.Clamp(percent, 0, 100) / 100.0 * _meter.Width;
        SetLabel($"{title}  {Math.Clamp(percent, 0, 100)} %", true, finger, side, keepMeter: true);
    }

    void SetLabel(string label, bool ok, (double X, double Y)? finger, EdgeSide side, bool keepMeter = false)
    {
        if (!keepMeter) _meter.Visibility = Visibility.Collapsed;
        if (string.IsNullOrEmpty(label)) { _label.Opacity = 0; return; }
        _text.Text = label;
        _label.Background = ok ? EdgesUi.Glass : new SolidColorBrush(Color.FromArgb(0xB0, 0x1A, 0x1D, 0x26));
        _text.Foreground = ok ? EdgesUi.White : EdgesUi.Soft;
        _label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = _label.DesiredSize;
        double w = ActualWidth > 0 ? ActualWidth : _canvas.ActualWidth, h = ActualHeight > 0 ? ActualHeight : _canvas.ActualHeight;
        Point at;
        if (finger is { } f)
        {
            var p = Local(_canvas, f);
            // Beside the finger, on the screen side of it (never under it): further in from the handle's edge.
            at = side switch
            {
                EdgeSide.Left => new Point(p.X + 46, p.Y - size.Height / 2),
                EdgeSide.Right => new Point(p.X - 46 - size.Width, p.Y - size.Height / 2),
                EdgeSide.Top => new Point(p.X - size.Width / 2, p.Y + 46),
                _ => new Point(p.X - size.Width / 2, p.Y - 46 - size.Height),
            };
        }
        else at = new Point((w - size.Width) / 2, h * 0.82 - size.Height);
        Canvas.SetLeft(_label, Math.Clamp(at.X, 12, Math.Max(12, w - size.Width - 12)));
        Canvas.SetTop(_label, Math.Clamp(at.Y, 12, Math.Max(12, h - size.Height - 12)));
        if (_label.Opacity < 1) Anim.Fade(_label, 1, 90);
    }

    /// <summary>A message for a moment (after an action ran, or why it didn't).</summary>
    public void Flash(string text, (double X, double Y)? at)
    {
        EnsureShown();
        Dispatcher.BeginInvoke(() =>
        {
            FadeTrail();
            SetLabel(text, true, at, at is { } p && Monitor is { } m ? NearestSide(m, p) : EdgeSide.Bottom);
            _hide.Stop();
            _hide.Start();
        }, DispatcherPriority.Loaded);
    }

    static EdgeSide NearestSide(MonitorInfo m, (double X, double Y) p)
    {
        var b = m.Bounds;
        double l = p.X - b.X, r = b.Right - p.X, t = p.Y - b.Y, bo = b.Bottom - p.Y;
        double min = Math.Min(Math.Min(l, r), Math.Min(t, bo));
        return min == l ? EdgeSide.Left : min == r ? EdgeSide.Right : min == t ? EdgeSide.Top : EdgeSide.Bottom;
    }

    public void FadeTrail() => Anim.Fade(_trail, 0, 160);

    public void HideNow()
    {
        _hide.Stop();
        _trail.Points = new PointCollection();
        _label.Opacity = 0;
        if (IsVisible) Hide();
    }
}

/// <summary>
/// A drawing surface for gestures (the gesture pad, recording and trying gestures in the hub): strokes with touch,
/// pen or mouse, drawn as smooth lines. Points are in this element's DIPs.
/// </summary>
internal sealed class StrokeCanvas : Canvas
{
    readonly PointerTracker _ptr;
    readonly List<List<Point>> _strokes = new();
    Polyline? _current;
    Brush _ink = Brushes.White;

    public event Action? StrokeStarted;
    public event Action? StrokeEnded;

    public StrokeCanvas()
    {
        Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));
        ClipToBounds = true;
        Stylus.SetIsPressAndHoldEnabled(this, false);
        _ptr = new PointerTracker(this);
        _ptr.Down += e => Begin(Local(this, (e.ScreenX, e.ScreenY)));
        _ptr.Move += e => Add(Local(this, (e.ScreenX, e.ScreenY)));
        _ptr.Up += e => { Add(Local(this, (e.ScreenX, e.ScreenY))); End(); };
        _ptr.Cancel += End;
    }

    static Point Local(Visual v, (double X, double Y) s) => EdgesOverlay.Local(v, s);

    public void SetInk(Brush b) => _ink = b;
    public int StrokeCount => _strokes.Count;
    public bool IsEmpty => _strokes.Count == 0;
    public bool IsDrawing => _ptr.IsDown;

    /// <summary>Everything drawn so far, stroke by stroke.</summary>
    public List<StrokePoint> Points() =>
        _strokes.SelectMany((s, i) => s.Select(p => new StrokePoint(p.X, p.Y, i))).ToList();

    public void Clear()
    {
        _strokes.Clear();
        Children.Clear();
        _current = null;
    }

    /// <summary>Shows a gesture's shape (e.g. a template) scaled into the canvas.</summary>
    public void ShowShape(IReadOnlyList<StrokePoint> pts, Brush brush)
    {
        Clear();
        if (pts.Count < 2 || ActualWidth <= 0) return;
        double minX = pts.Min(p => p.X), minY = pts.Min(p => p.Y), size = Math.Max(pts.Max(p => p.X) - minX, pts.Max(p => p.Y) - minY);
        if (size <= 0) return;
        double scale = Math.Min(ActualWidth, ActualHeight) * 0.7 / size;
        double ox = (ActualWidth - (pts.Max(p => p.X) - minX) * scale) / 2, oy = (ActualHeight - (pts.Max(p => p.Y) - minY) * scale) / 2;
        foreach (var g in pts.GroupBy(p => p.Stroke))
        {
            var line = NewLine(brush);
            foreach (var p in g) line.Points.Add(new Point(ox + (p.X - minX) * scale, oy + (p.Y - minY) * scale));
            Children.Add(line);
        }
    }

    Polyline NewLine(Brush b) => new()
    {
        Stroke = b, StrokeThickness = 6, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
        IsHitTestVisible = false,
    };

    void Begin(Point p)
    {
        _current = NewLine(_ink);
        _current.Points.Add(p);
        Children.Add(_current);
        _strokes.Add(new List<Point> { p });
        StrokeStarted?.Invoke();
    }

    void Add(Point p)
    {
        if (_current is null || _strokes.Count == 0) return;
        var last = _strokes[^1][^1];
        if ((p - last).LengthSquared < 4) return;
        _strokes[^1].Add(p);
        _current.Points.Add(p);
    }

    void End()
    {
        if (_current is null) return;
        _current = null;
        StrokeEnded?.Invoke();
    }
}

/// <summary>
/// The full-screen gesture pad: the screen dims, you draw a letter or shape anywhere (several strokes are fine), and a
/// moment after you lift your finger it's recognised and its action runs. Tap without drawing, or the ×, to close.
/// </summary>
internal sealed class GesturePadWindow : EdgesOverlay
{
    readonly EdgesService _svc;
    readonly MonitorInfo _mon;
    readonly StrokeCanvas _pad = new();
    readonly TextBlock _hint;
    readonly DispatcherTimer _done = new() { Interval = TimeSpan.FromMilliseconds(650) };

    public GesturePadWindow(EdgesService svc, MonitorInfo mon) : base(false, "Arctolite Gestures")
    {
        _svc = svc;
        _mon = mon;
        Monitor = mon;
        var root = new Grid { Background = new SolidColorBrush(Color.FromArgb(0x70, 0x05, 0x08, 0x10)), Opacity = 0 };
        _hint = Ui.Text("Draw a gesture", 26, EdgesUi.White, FontWeights.SemiBold);
        _hint.HorizontalAlignment = HorizontalAlignment.Center;
        _hint.VerticalAlignment = VerticalAlignment.Top;
        _hint.Margin = new Thickness(0, 60, 0, 0);
        _hint.IsHitTestVisible = false;
        var sub = Ui.Text("Letters and shapes from Arctolite Edges › Gestures. Tap to close.", 15, EdgesUi.Soft);
        sub.HorizontalAlignment = HorizontalAlignment.Center;
        sub.VerticalAlignment = VerticalAlignment.Top;
        sub.Margin = new Thickness(0, 100, 0, 0);
        sub.IsHitTestVisible = false;
        var close = new GlassButton("", null, circle: true, glyphSize: 18) { Width = 52, Height = 52, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 40, 40, 0) };
        close.Click += Close;
        root.Children.Add(_pad);
        root.Children.Add(_hint);
        root.Children.Add(sub);
        root.Children.Add(close);
        Content = root;
        _pad.StrokeStarted += () => _done.Stop();
        _pad.StrokeEnded += () => { _done.Stop(); _done.Start(); };
        _done.Tick += (_, _) => { _done.Stop(); Finish(); };
        Closed += (_, _) => _done.Stop();
    }

    public void Open()
    {
        ShowAt(_mon.Bounds);
        if (Content is UIElement c) Anim.Fade(c, 1, 140);
    }

    void Finish()
    {
        var pts = _pad.Points();
        double w = pts.Count == 0 ? 0 : Math.Max(pts.Max(p => p.X) - pts.Min(p => p.X), pts.Max(p => p.Y) - pts.Min(p => p.Y));
        if (pts.Count < 3 || w < 20) { Close(); return; } // a tap: close
        var (cx, cy) = (_mon.Bounds.X + _mon.Bounds.Width / 2.0, _mon.Bounds.Y + _mon.Bounds.Height / 2.0);
        Close();
        _svc.RunDrawing(pts, (cx, cy));
    }
}

/// <summary>A small "are you sure?" card over everything (sleep), answered with a tap. Never takes focus.</summary>
internal sealed class ConfirmOverlay : EdgesOverlay
{
    ConfirmOverlay(string question, string ok, Action yes, MonitorInfo mon) : base(false, "Arctolite Edges")
    {
        Monitor = mon;
        var root = new Grid { Background = new SolidColorBrush(Color.FromArgb(0x60, 0, 0, 0)) };
        root.MouseLeftButtonUp += (_, e) => { if (e.OriginalSource == root) Close(); };
        root.TouchUp += (_, e) => { if (e.OriginalSource == root) Close(); };
        var card = new Border
        {
            Background = EdgesUi.Glass, BorderBrush = EdgesUi.Rim, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(26),
            Padding = new Thickness(28, 22, 28, 22), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        var stack = new StackPanel();
        stack.Children.Add(Ui.Text(question, 20, EdgesUi.White, FontWeights.SemiBold));
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
        var cancel = new GlassButton(null, "Cancel") { Margin = new Thickness(0, 0, 10, 0) };
        cancel.Click += Close;
        var go = new GlassButton(null, ok, accent: true);
        go.Click += () => { Close(); yes(); };
        buttons.Children.Add(cancel);
        buttons.Children.Add(go);
        stack.Children.Add(buttons);
        card.Child = stack;
        root.Children.Add(card);
        Content = root;
    }

    /// <summary>Asks on the monitor with the pointer.</summary>
    public static void Ask(string question, string ok, Action yes)
    {
        var (x, y) = EdgesWin32.Cursor();
        var mons = EdgesWin32.Monitors();
        var mon = HandleGeometry.MonitorAt(mons, x, y);
        if (mon is null) { yes(); return; }
        new ConfirmOverlay(question, ok, yes, mon).ShowAt(mon.Bounds);
    }
}
