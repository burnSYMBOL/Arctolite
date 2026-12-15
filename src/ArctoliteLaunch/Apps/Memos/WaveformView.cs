using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Input;
using System.Windows.Media;
using Arctolite.Core.Apps.Memos;

namespace Arctolite.UI.Apps.Memos;

/// <summary>
/// A recording's waveform as rounded bars, with the playhead. Drag (finger or mouse) anywhere to scrub. In trim
/// mode two yellow handles mark the part to keep (or delete); drag a handle to move it, anywhere else to scrub.
/// Arrow keys nudge the playhead (Shift: the end handle, Ctrl: the start handle, in trim mode).
/// </summary>
public sealed class WaveformView : FrameworkElement
{
    float[] _peaks = Array.Empty<float>();
    double _duration, _position, _trimStart, _trimEnd;
    bool _trim;
    int _drag; // 0 none, 1 playhead, 2 start handle, 3 end handle
    Brush _played = Brushes.White, _unplayed = Brushes.Gray, _accent = Brushes.Red, _handle = new SolidColorBrush(Color.FromRgb(0xFF, 0xCC, 0x00)), _shade = new SolidColorBrush(Color.FromArgb(0x70, 0, 0, 0));

    /// <summary>The user scrubbed (seconds). Raised while dragging and on release.</summary>
    public event Action<double>? Seek;
    /// <summary>The trim handles moved (start, end seconds).</summary>
    public event Action<double, double>? TrimChanged;

    public WaveformView()
    {
        Focusable = true;
        FocusVisualStyle = null;
        Cursor = Cursors.Hand;
        SnapsToDevicePixels = true;
        Stylus.SetIsPressAndHoldEnabled(this, false);
        AutomationProperties.SetName(this, "Waveform");
    }

    public void SetColors(Brush played, Brush unplayed, Brush accent)
    {
        _played = played; _unplayed = unplayed; _accent = accent;
        InvalidateVisual();
    }

    public void SetPeaks(float[] peaks, double duration)
    {
        _peaks = peaks;
        _duration = duration;
        if (_trimEnd <= 0 || _trimEnd > duration) _trimEnd = duration;
        InvalidateVisual();
    }

    public double Duration => _duration;

    public double Position
    {
        get => _position;
        set { if (_drag == 1) return; _position = Math.Clamp(value, 0, Math.Max(0, _duration)); InvalidateVisual(); }
    }

    public bool TrimMode
    {
        get => _trim;
        set { _trim = value; _trimStart = 0; _trimEnd = _duration; InvalidateVisual(); }
    }

    public double TrimStart => _trimStart;
    public double TrimEnd => _trimEnd;

    protected override Size MeasureOverride(Size available) =>
        new(double.IsInfinity(available.Width) ? 300 : available.Width, double.IsInfinity(available.Height) ? 64 : Math.Min(available.Height, 400));

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
        const double bar = 3, gap = 2;
        int count = Math.Max(1, (int)((w + gap) / (bar + gap)));
        var bars = Waveform.Bars(_peaks, count);
        double mid = h / 2, maxH = h - 8;
        double playX = TrimMath.XAt(_position, w, _duration);
        for (int i = 0; i < count; i++)
        {
            double x = i * (bar + gap);
            double bh = Waveform.Height(bars[i], maxH, 3);
            var brush = x + bar / 2 <= playX ? _played : _unplayed;
            dc.DrawRoundedRectangle(brush, null, new Rect(x, mid - bh / 2, bar, bh), 1.5, 1.5);
        }
        if (_trim && _duration > 0)
        {
            double a = TrimMath.XAt(_trimStart, w, _duration), b = TrimMath.XAt(_trimEnd, w, _duration);
            if (a > 0) dc.DrawRectangle(_shade, null, new Rect(0, 0, a, h));
            if (b < w) dc.DrawRectangle(_shade, null, new Rect(b, 0, w - b, h));
            var pen = new Pen(_handle, 3);
            dc.DrawRectangle(null, pen, new Rect(a, 1.5, Math.Max(0, b - a), h - 3));
            foreach (var x in new[] { a, b })
            {
                dc.DrawRoundedRectangle(_handle, null, new Rect(x - 7, 0, 14, h), 5, 5);
                var grip = new Pen(new SolidColorBrush(Color.FromArgb(0x90, 0, 0, 0)), 2);
                dc.DrawLine(grip, new Point(x, mid - 10), new Point(x, mid + 10));
            }
        }
        // The playhead: a line with a dot at the top.
        dc.DrawRectangle(_accent, null, new Rect(Math.Clamp(playX - 1, 0, w - 2), 0, 2, h));
        dc.DrawEllipse(_accent, null, new Point(Math.Clamp(playX, 4, w - 4), 4), 4, 4);
    }

    int HitTest(double x)
    {
        if (!_trim || _duration <= 0) return 1;
        double w = ActualWidth;
        double a = TrimMath.XAt(_trimStart, w, _duration), b = TrimMath.XAt(_trimEnd, w, _duration);
        double da = Math.Abs(x - a), db = Math.Abs(x - b);
        // Touch-sized grab area for the handles.
        if (Math.Min(da, db) <= 26) return da <= db ? 2 : 3;
        return 1;
    }

    void DragTo(double x)
    {
        double t = TrimMath.TimeAt(x, ActualWidth, _duration);
        switch (_drag)
        {
            case 2:
                _trimStart = TrimMath.MoveStart(t, _trimEnd, _duration);
                TrimChanged?.Invoke(_trimStart, _trimEnd);
                break;
            case 3:
                _trimEnd = TrimMath.MoveEnd(t, _trimStart, _duration);
                TrimChanged?.Invoke(_trimStart, _trimEnd);
                break;
            default:
                _position = t;
                Seek?.Invoke(t);
                break;
        }
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (_duration <= 0) return;
        Focus();
        var x = e.GetPosition(this).X;
        _drag = HitTest(x);
        CaptureMouse();
        DragTo(x);
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_drag == 0 || e.LeftButton != MouseButtonState.Pressed) return;
        DragTo(e.GetPosition(this).X);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_drag == 0) return;
        DragTo(e.GetPosition(this).X);
        _drag = 0;
        ReleaseMouseCapture();
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e) { base.OnLostMouseCapture(e); if (!AreAnyTouchesCaptured) _drag = 0; }

    // Touch: handled directly so a sideways drag scrubs instead of being taken by the scrolling list.
    protected override void OnTouchDown(TouchEventArgs e)
    {
        base.OnTouchDown(e);
        if (_duration <= 0) return;
        CaptureTouch(e.TouchDevice);
        var x = e.GetTouchPoint(this).Position.X;
        _drag = HitTest(x);
        DragTo(x);
        e.Handled = true;
    }

    protected override void OnTouchMove(TouchEventArgs e)
    {
        base.OnTouchMove(e);
        if (e.TouchDevice.Captured != this || _drag == 0) return;
        DragTo(e.GetTouchPoint(this).Position.X);
        e.Handled = true;
    }

    protected override void OnTouchUp(TouchEventArgs e)
    {
        base.OnTouchUp(e);
        if (e.TouchDevice.Captured != this) return;
        if (_drag != 0) DragTo(e.GetTouchPoint(this).Position.X);
        _drag = 0;
        ReleaseTouchCapture(e.TouchDevice);
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (_duration <= 0) return;
        double step = e.Key is Key.Left or Key.Down ? -1 : e.Key is Key.Right or Key.Up ? 1 : 0;
        if (step == 0) return;
        if (_trim && Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) { _trimStart = TrimMath.MoveStart(_trimStart + step * 0.5, _trimEnd, _duration); TrimChanged?.Invoke(_trimStart, _trimEnd); }
        else if (_trim && Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) { _trimEnd = TrimMath.MoveEnd(_trimEnd + step * 0.5, _trimStart, _duration); TrimChanged?.Invoke(_trimStart, _trimEnd); }
        else { _position = Math.Clamp(_position + step * 5, 0, _duration); Seek?.Invoke(_position); }
        InvalidateVisual();
        e.Handled = true;
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    sealed class Peer(WaveformView o) : FrameworkElementAutomationPeer(o), IRangeValueProvider
    {
        WaveformView V => (WaveformView)Owner;
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider;
        public override object? GetPattern(PatternInterface p) => p == PatternInterface.RangeValue ? this : base.GetPattern(p);
        public double Value => V._position;
        public bool IsReadOnly => false;
        public double Maximum => V._duration;
        public double Minimum => 0;
        public double LargeChange => 15;
        public double SmallChange => 5;
        public void SetValue(double value) { V._position = Math.Clamp(value, 0, V._duration); V.Seek?.Invoke(V._position); V.InvalidateVisual(); }
    }
}

/// <summary>
/// The live waveform while recording: the newest sound arrives at the red line in the middle and scrolls left,
/// like Voice Memos on an iPhone. Redrawn on every frame of the screen.
/// </summary>
public sealed class LiveWaveView : FrameworkElement
{
    float[] _peaks = Array.Empty<float>();
    Brush _bars = Brushes.White, _accent = Brushes.Red, _line = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF));

    public void SetColors(Brush bars, Brush accent, Brush line) { _bars = bars; _accent = accent; _line = line; InvalidateVisual(); }

    /// <summary>How many peaks fit left of the line (the window asks the recorder for that many).</summary>
    public int Capacity => Math.Max(1, (int)(ActualWidth * 0.75 / 3));

    public void SetPeaks(float[] lastPeaks) { _peaks = lastPeaks; InvalidateVisual(); }

    protected override Size MeasureOverride(Size available) => new(double.IsInfinity(available.Width) ? 300 : available.Width, 110);

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        double lineX = w * 0.75, mid = h / 2;
        dc.DrawRectangle(_line, null, new Rect(0, mid - 0.5, w, 1));
        // One peak per 3 px (a 2 px bar and a 1 px gap), newest at the line.
        for (int i = 0; i < _peaks.Length; i++)
        {
            double x = lineX - (_peaks.Length - i) * 3;
            if (x < -3) continue;
            double bh = Waveform.Height(_peaks[i], h - 10, 2);
            dc.DrawRectangle(_bars, null, new Rect(x, mid - bh / 2, 2, bh));
        }
        dc.DrawRectangle(_accent, null, new Rect(lineX - 1, 0, 2, h));
        dc.DrawEllipse(_accent, null, new Point(lineX, 4), 4, 4);
        dc.DrawEllipse(_accent, null, new Point(lineX, h - 4), 4, 4);
    }
}

/// <summary>A small horizontal input-level meter (green, then yellow, then red near clipping).</summary>
public sealed class LevelMeter : FrameworkElement
{
    double _level;
    Brush _track = new SolidColorBrush(Color.FromArgb(0x30, 0x80, 0x80, 0x80));

    public void SetTrack(Brush b) { _track = b; InvalidateVisual(); }

    public double Level
    {
        get => _level;
        set
        {
            // Rises at once, falls gently.
            _level = value >= _level ? value : _level * 0.85 + value * 0.15;
            InvalidateVisual();
        }
    }

    protected override Size MeasureOverride(Size available) => new(double.IsInfinity(available.Width) ? 200 : Math.Min(available.Width, 320), 6);

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        dc.DrawRoundedRectangle(_track, null, new Rect(0, 0, w, h), h / 2, h / 2);
        double fill = Math.Clamp(_level, 0, 1) * w;
        if (fill <= 0) return;
        var c = _level > 0.92 ? Color.FromRgb(0xFF, 0x45, 0x3A) : _level > 0.75 ? Color.FromRgb(0xFF, 0xCC, 0x00) : Color.FromRgb(0x34, 0xC7, 0x59);
        dc.DrawRoundedRectangle(new SolidColorBrush(c), null, new Rect(0, 0, fill, h), h / 2, h / 2);
    }
}
