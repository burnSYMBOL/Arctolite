namespace Arctolite.UI.Apps;

/// <summary>What a swipe reveals: an icon, a label, its colour and what it does.</summary>
public sealed record SwipeSpec(string Glyph, string Label, Color Color, Action Act);

/// <summary>
/// A list row that can be swiped sideways with two fingers on the trackpad or one on the screen (both come as wheel events), or dragged with the mouse: what it will do shows under the row, and
/// letting go past the line does it. Clicks go to what's in the row. The menu always has the same things.
/// </summary>
public sealed class SwipeRow : Grid
{
    const double Line = 84;
    readonly Control _front; readonly TranslateTransform _move = new(); readonly Border _left, _right; readonly SwipeSpec? _toRight, _toLeft; Point? _down; bool _dragging;

    /// <param name="surface">The page's colour: the row covers what's under it.</param>
    /// <param name="toRight">Swiping to the right. <paramref name="toLeft"/>: to the left.</param>
    public SwipeRow(Control row, IBrush surface, SwipeSpec? toRight, SwipeSpec? toLeft)
    {
        _toRight = toRight; _toLeft = toLeft; ClipToBounds = true; _left = Back(toRight, HorizontalAlignment.Left); _right = Back(toLeft, HorizontalAlignment.Right); Children.Add(_left); Children.Add(_right);
        _front = new Border { Background = surface, Child = row, RenderTransform = _move }; Children.Add(_front);
        AddHandler(PointerPressedEvent, (_, e) => _down = e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && !e.Handled ? e.GetPosition(this) : null, RoutingStrategies.Bubble, handledEventsToo: false);
        AddHandler(PointerMovedEvent, (_, e) =>
        {
            if (_down is not { } d) return; var by = e.GetPosition(this) - d;
            if (!_dragging) { if (Math.Abs(by.X) < 12 || Math.Abs(by.X) < Math.Abs(by.Y) * 1.3 || (by.X > 0 ? _toRight : _toLeft) is null) return; _dragging = true; e.Pointer.Capture(this); }
            Move(by.X); e.Handled = true;
        });
        AddHandler(PointerWheelChangedEvent, OnWheel); _quiet.Tick += (_, _) => { _quiet.Stop(); if (_wheel == 2) Finish(); _wheel = 0; }; DetachedFromVisualTree += (_, _) => _quiet.Stop();
        AddHandler(PointerReleasedEvent, (_, e) => { _down = null; if (!_dragging) return; var act = Math.Abs(_move.X) >= Line - 0.5 ? _move.X > 0 ? _toRight : _toLeft : null; e.Handled = true; e.Pointer.Capture(null); End(); act?.Act(); }, RoutingStrategies.Tunnel);
        PointerCaptureLost += (_, e) => { if (e.Source == this) End(); };
    }
    void Move(double by)
    {
        double x = Math.Clamp(by, _toLeft is null ? 0 : -Bounds.Width, _toRight is null ? 0 : Bounds.Width); if (Math.Abs(x) > Line) x = Math.Sign(x) * (Line + (Math.Abs(x) - Line) * 0.35); // past the line it gets heavier
        _move.X = x; _left.IsVisible = x > 0; _right.IsVisible = x < 0; (x > 0 ? _left : _right).Opacity = Math.Abs(by) >= Line ? 1 : 0.55;
    }
    // ── fingers: one swipe is a run of wheel events; up and down stays the list's ──
    readonly DispatcherTimer _quiet = new() { Interval = TimeSpan.FromMilliseconds(140) }; int _wheel; Vector _sum; double _speed, _peak; long _last; // _wheel: 0 not known yet, 1 up and down, 2 sideways, 3 over (the rest only rolls on)
    void OnWheel(object? s, PointerWheelEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None || _down is not null) return; var by = e.Delta * 50; long now = Environment.TickCount64; if (!_quiet.IsEnabled) { _wheel = 0; _sum = default; _speed = _peak = 0; _last = now - 16; } _quiet.Stop(); _quiet.Start();
        if (_wheel == 1) return; _sum += by;
        if (_wheel == 0) { if (_sum.Length <= 8) { e.Handled = Math.Abs(_sum.X) > Math.Abs(_sum.Y); return; } if (Math.Abs(_sum.X) <= Math.Abs(_sum.Y) * 1.3 || (_sum.X > 0 ? _toRight : _toLeft) is null) { _wheel = 1; return; } _wheel = 2; _dragging = true; }
        e.Handled = true; if (_wheel == 3) return; double v = by.X / Math.Max(4, now - _last); _last = now; _speed = _speed * 0.6 + v * 0.4; if (Math.Abs(_speed) > Math.Abs(_peak)) _peak = _speed; Move(_sum.X);
        if (Math.Abs(_peak) > 0.8 && Math.Abs(_speed) < Math.Abs(_peak) * 0.25) Finish(); // the fingers are off
    }
    void Finish() { _wheel = 3; var act = Math.Abs(_move.X) >= Line - 0.5 ? _move.X > 0 ? _toRight : _toLeft : null; End(); act?.Act(); }
    void End() { _down = null; if (!_dragging) return; _dragging = false; Anim.To(_move, TranslateTransform.XProperty, 0, 220, Anim.EaseOut, () => { if (!_dragging) { _move.X = 0; _left.IsVisible = _right.IsVisible = false; } }); }
    static Border Back(SwipeSpec? s, HorizontalAlignment side)
    {
        var b = new Border { IsVisible = false }; if (s is null) return b; b.Background = new SolidColorBrush(s.Color); var p = new StackPanel { HorizontalAlignment = side, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(18, 0, 18, 0) };
        p.Children.Add(Ui.Icon(s.Glyph, 18, Brushes.White)); var t = Ui.Text(s.Label, 12, Brushes.White, FontWeights.SemiBold); t.HorizontalAlignment = HorizontalAlignment.Center; p.Children.Add(t); b.Child = p; return b;
    }
}
