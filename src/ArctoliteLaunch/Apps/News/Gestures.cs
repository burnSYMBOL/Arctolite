using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Arctolite.Services;

namespace Arctolite.UI.Apps.News;

/// <summary>What a swipe reveals: an icon, a label, its colour and what it does.</summary>
public sealed record SwipeSpec(string Glyph, string Label, Color Color, Action Act);

/// <summary>
/// A list row you can swipe sideways (iOS Mail style): a short swipe shows the action under the row, a long swipe (or
/// letting go past the line) runs it. Works with a finger (inside a scrolling list) and with the mouse (drag sideways).
/// Tap opens, right-click or press-and-hold asks for the menu.
/// </summary>
public sealed class SwipeRow : Grid
{
    readonly Border _front;
    readonly TranslateTransform _move = new();
    readonly Border _leftBack, _rightBack;
    readonly SwipeSpec? _right, _left;
    readonly DispatcherTimer _hold = new() { Interval = TimeSpan.FromMilliseconds(520) };
    Point _start;
    bool _down, _dragging, _suppressTap, _touch;
    int _touchId = -1;

    public event Action? Tapped;
    /// <summary>Right-click or press and hold: show the row's menu.</summary>
    public event Action<FrameworkElement>? MenuRequested;
    /// <summary>The row's front slid (a swipe, or springing back): overlays drawn round it (Mail's selection glow) redraw.</summary>
    public event Action? FrontMoved;

    /// <param name="right">Swiping right (revealed on the left).</param>
    /// <param name="left">Swiping left (revealed on the right).</param>
    public SwipeRow(UIElement content, Brush surface, SwipeSpec? right, SwipeSpec? left)
    {
        _right = right;
        _left = left;
        ClipToBounds = true;
        _leftBack = Back(right, HorizontalAlignment.Left);
        _rightBack = Back(left, HorizontalAlignment.Right);
        Children.Add(_leftBack);
        Children.Add(_rightBack);
        _front = new Border { Background = surface, Child = content, RenderTransform = _move, Cursor = Cursors.Hand };
        Children.Add(_front);
        _move.Changed += (_, _) => FrontMoved?.Invoke();
        Focusable = true;
        FocusVisualStyle = null;
        _hold.Tick += (_, _) =>
        {
            _hold.Stop();
            if (_down && !_dragging) { _suppressTap = true; MenuRequested?.Invoke(this); }
        };
        KeyDown += (_, e) =>
        {
            if (e.Key is Key.Enter or Key.Space) { e.Handled = true; Tapped?.Invoke(); }
            else if (e.Key == Key.Apps || e.Key == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift) { e.Handled = true; MenuRequested?.Invoke(this); }
        };
    }

    public void SetSurface(Brush b) => _front.Background = b;

    static Border Back(SwipeSpec? spec, HorizontalAlignment side)
    {
        var b = new Border { Visibility = Visibility.Collapsed };
        if (spec is null) return b;
        b.Background = new SolidColorBrush(spec.Color);
        var stack = new StackPanel { HorizontalAlignment = side, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(24, 0, 24, 0), MinWidth = 64 };
        stack.Children.Add(Ui.Icon(spec.Glyph, 20, Brushes.White));
        var t = Ui.Text(spec.Label, 12, Brushes.White, FontWeights.SemiBold);
        t.HorizontalAlignment = HorizontalAlignment.Center;
        t.Margin = new Thickness(0, 4, 0, 0);
        stack.Children.Add(t);
        b.Child = stack;
        return b;
    }

    double Threshold => Math.Max(90, ActualWidth * 0.33);

    void Begin(Point p)
    {
        _start = p;
        _down = true;
        _suppressTap = false;
        _dragging = false;
        _hold.Stop();
        _hold.Start();
    }

    bool Move(Point p)
    {
        var dx = p.X - _start.X;
        var dy = p.Y - _start.Y;
        if (!_dragging)
        {
            if (Math.Abs(dy) > 12) _hold.Stop();
            if (Math.Abs(dx) < 14 || Math.Abs(dx) < Math.Abs(dy) * 1.4) return false;
            if (dx > 0 && _right is null || dx < 0 && _left is null) return false;
            _dragging = true;
            _hold.Stop();
        }
        if (dx > 0 && _right is null || dx < 0 && _left is null) dx = 0;
        // Past the line it keeps following the finger, a little stiffer.
        double t = Threshold;
        double x = Math.Abs(dx) <= t ? dx : Math.Sign(dx) * (t + (Math.Abs(dx) - t) * 0.6);
        Anim.Set(_move, TranslateTransform.XProperty, x);
        _leftBack.Visibility = x > 0 ? Visibility.Visible : Visibility.Collapsed;
        _rightBack.Visibility = x < 0 ? Visibility.Visible : Visibility.Collapsed;
        double armed = Math.Abs(x) >= t ? 1 : 0.55;
        _leftBack.Opacity = _rightBack.Opacity = armed;
        return true;
    }

    void End()
    {
        _hold.Stop();
        _down = false;
        if (!_dragging) return;
        _dragging = false;
        _suppressTap = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () => _suppressTap = false);
        double x = _move.X;
        SwipeSpec? spec = x >= Threshold ? _right : x <= -Threshold ? _left : null;
        Anim.To(_move, TranslateTransform.XProperty, 0, 260, Anim.Spring, () =>
        {
            _leftBack.Visibility = _rightBack.Visibility = Visibility.Collapsed;
        });
        if (spec is not null)
        {
            Ui.Announce(this, spec.Label);
            try { spec.Act(); } catch (Exception ex) { Log.Warn("Swipe action: " + ex.Message); }
        }
    }

    // ───────── touch (inside a scrolling list) ─────────

    /// <summary>Fingers down on any row: with two, it's a pinch (the feed's card size), not a swipe, tap or hold.</summary>
    static readonly HashSet<TouchDevice> Fingers = new();

    /// <summary>A pinch began: this row's swipe, hold and tap are called off.</summary>
    void Cancel()
    {
        _hold.Stop();
        _down = false;
        _suppressTap = true;
        if (_dragging)
        {
            _dragging = false;
            Anim.To(_move, TranslateTransform.XProperty, 0, 220, Anim.Spring, () => _leftBack.Visibility = _rightBack.Visibility = Visibility.Collapsed);
        }
    }

    protected override void OnPreviewTouchDown(TouchEventArgs e)
    {
        base.OnPreviewTouchDown(e);
        Fingers.RemoveWhere(d => !d.IsActive); // lifted somewhere no row saw (the list was rebuilt meanwhile)
        Fingers.Add(e.TouchDevice);
        if (Fingers.Count >= 2) { Cancel(); return; }
        if (_dragging) return; // a second finger while swiping
        _touchId = e.TouchDevice.Id;
        _touch = true;
        Begin(e.GetTouchPoint(this).Position);
    }

    protected override void OnPreviewTouchMove(TouchEventArgs e)
    {
        base.OnPreviewTouchMove(e);
        if (e.TouchDevice.Id != _touchId || !_down) return;
        if (Fingers.Count(d => d.IsActive) >= 2) { Cancel(); return; }
        bool wasDragging = _dragging;
        if (Move(e.GetTouchPoint(this).Position))
        {
            if (!wasDragging) e.TouchDevice.Capture(this);
            e.Handled = true;
        }
    }

    protected override void OnPreviewTouchUp(TouchEventArgs e)
    {
        base.OnPreviewTouchUp(e);
        Fingers.Remove(e.TouchDevice);
        if (e.TouchDevice.Id != _touchId) return;
        _touchId = -1;
        bool dragged = _dragging;
        if (dragged) { e.Handled = true; ReleaseTouchCapture(e.TouchDevice); }
        End();
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () => _touch = false);
    }

    protected override void OnLostTouchCapture(TouchEventArgs e)
    {
        base.OnLostTouchCapture(e);
        if (!e.TouchDevice.IsActive) Fingers.Remove(e.TouchDevice);
        if (e.TouchDevice.Id == _touchId && _dragging) { _touchId = -1; End(); }
    }

    // ───────── mouse ─────────

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Focus();
        if (Ui.FromTouch(e) || _touch) return; // the touch handlers do the work
        Begin(e.GetPosition(this));
        CaptureMouse();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_down || _touch || Ui.FromTouch(e) || e.LeftButton != MouseButtonState.Pressed) return;
        Move(e.GetPosition(this));
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (IsMouseCaptured) ReleaseMouseCapture();
        bool dragged = _dragging;
        if (!Ui.FromTouch(e) && !_touch) End();
        if (!dragged && !_suppressTap && !_dragging) { e.Handled = true; Tapped?.Invoke(); }
        _down = false;
        _hold.Stop();
    }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonUp(e);
        if (Ui.FromTouch(e)) return;
        e.Handled = true;
        MenuRequested?.Invoke(this);
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_dragging && !_touch) End();
    }
}

/// <summary>
/// Pull to refresh for a scrolling list: at the top, pull down with a finger past the line and let go. A spinner row
/// shows how far you've pulled.
/// </summary>
public sealed class PullToRefresh
{
    readonly ScrollViewer _scroll;
    readonly Border _indicator;
    readonly TextBlock _icon;
    readonly RotateTransform _spin = new();
    Point _start;
    bool _tracking, _pulling;
    int _id = -1;

    public event Action? Refresh;

    /// <param name="indicator">An empty border above the list (its height grows while pulling).</param>
    public PullToRefresh(ScrollViewer scroll, Border indicator, Brush fg)
    {
        _scroll = scroll;
        _indicator = indicator;
        _indicator.Height = 0;
        _indicator.ClipToBounds = true;
        _icon = Ui.Icon(Glyph.Refresh, 20, fg);
        _icon.RenderTransformOrigin = new Point(0.5, 0.5);
        _icon.RenderTransform = _spin;
        _icon.VerticalAlignment = VerticalAlignment.Center;
        _indicator.Child = _icon;
        AutomationProperties.SetName(_indicator, "Pull to refresh");
        scroll.PreviewTouchDown += (_, e) =>
        {
            if (_id != -1) return;
            _id = e.TouchDevice.Id;
            _start = e.GetTouchPoint(scroll).Position;
            _tracking = scroll.VerticalOffset <= 0.5;
            _pulling = false;
        };
        scroll.PreviewTouchMove += (_, e) =>
        {
            if (e.TouchDevice.Id != _id || !_tracking) return;
            var p = e.GetTouchPoint(scroll).Position;
            double dy = p.Y - _start.Y, dx = p.X - _start.X;
            if (!_pulling)
            {
                if (dy > 12 && dy > Math.Abs(dx) * 1.5 && scroll.VerticalOffset <= 0.5) _pulling = true;
                else if (dy < -6 || Math.Abs(dx) > 20) { _tracking = false; return; }
                else return;
            }
            double h = Math.Clamp(dy * 0.5, 0, 90);
            _indicator.Height = h;
            _spin.Angle = h * 4;
            _icon.Opacity = h >= 60 ? 1 : 0.5;
        };
        scroll.PreviewTouchUp += (_, e) =>
        {
            if (e.TouchDevice.Id != _id) return;
            _id = -1;
            if (!_pulling) return;
            _pulling = false;
            bool go = _indicator.Height >= 60;
            Anim.To(_indicator, FrameworkElement.HeightProperty, 0, 260, Anim.EaseOut, () => { _indicator.BeginAnimation(FrameworkElement.HeightProperty, null); _indicator.Height = 0; });
            if (go) Refresh?.Invoke();
        };
        // No window wobble when a pan reaches the end of the list.
        scroll.ManipulationBoundaryFeedback += (_, e) => e.Handled = true;
    }
}

/// <summary>Opening web addresses: in Arctolite Browser when it's built in, otherwise the usual browser.</summary>
public static class WebLinks
{
    public static void Open(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https" or "mailto" or "tel")) return;
        try
        {
            if (u.Scheme is "http" or "https")
            {
                if (Application.Current?.Windows.OfType<LauncherWindow>().FirstOrDefault() is { } launcher)
                {
                    launcher.OpenBuiltIn("browser", u.AbsoluteUri);
                    return;
                }
            }
            Process.Start(new ProcessStartInfo(u.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception ex) { Log.Warn("Open link: " + ex.Message); }
    }
}
