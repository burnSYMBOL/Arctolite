namespace Arctolite.UI.Browser;

/// <summary>
/// Sideways swipes with two fingers on the trackpad or one on the screen: both come as a run of wheel events. Up and down stays what's below.
/// While it goes on, <c>moved</c> gets the way so far; when the fingers are off, <c>ended</c> gets the whole way (0: not far enough).
/// </summary>
sealed class WheelSwipe
{
    readonly DispatcherTimer _quiet = new() { Interval = TimeSpan.FromMilliseconds(140) }; readonly Action<double> _moved, _ended; readonly double _line; int _is; Vector _sum; double _speed, _peak; long _last; // _is: 0 not known yet, 1 up and down, 2 sideways, 3 over (the rest only rolls on)
    public WheelSwipe(Control c, double line, Action<double> moved, Action<double> ended) { _line = line; _moved = moved; _ended = ended; c.AddHandler(InputElement.PointerWheelChangedEvent, On); _quiet.Tick += (_, _) => { _quiet.Stop(); if (_is == 2) End(); _is = 0; }; c.DetachedFromVisualTree += (_, _) => { _quiet.Stop(); _is = 0; }; }
    void On(object? s, PointerWheelEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None) return; var by = e.Delta * 50; long now = Environment.TickCount64; if (!_quiet.IsEnabled) { _is = 0; _sum = default; _speed = _peak = 0; _last = now - 16; } _quiet.Stop(); _quiet.Start(); if (_is == 1) return; _sum += by;
        if (_is == 0) { if (_sum.Length <= 8) { e.Handled = Math.Abs(_sum.X) > Math.Abs(_sum.Y); return; } if (Math.Abs(_sum.X) <= Math.Abs(_sum.Y) * 1.3) { _is = 1; return; } _is = 2; }
        e.Handled = true; if (_is == 3) return; double v = by.X / Math.Max(4, now - _last); _last = now; _speed = _speed * 0.6 + v * 0.4; if (Math.Abs(_speed) > Math.Abs(_peak)) _peak = _speed; _moved(_sum.X); if (Math.Abs(_peak) > 0.8 && Math.Abs(_speed) < Math.Abs(_peak) * 0.25) End(); // the fingers are off
    }
    void End() { _is = 3; _ended(Math.Abs(_sum.X) >= _line ? _sum.X : 0); }
}
