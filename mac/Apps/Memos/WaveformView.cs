using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Arctolite.Core.Apps.Memos;

namespace Arctolite.UI.Apps.Memos;

/// <summary>
/// A recording's waveform as rounded bars, with the playhead. Drag (finger or mouse) anywhere to scrub. In trim
/// mode two yellow handles mark the part to keep (or delete); drag a handle to move it, anywhere else to scrub.
/// Arrow keys nudge the playhead (Shift: the end handle, Option: the start handle, in trim mode).
/// </summary>
public sealed class WaveformView : Control
{
    float[] _peaks = Array.Empty<float>();
    double _duration, _position, _trimStart, _trimEnd;
    bool _trim;
    int _drag; // 0 none, 1 playhead, 2 start handle, 3 end handle
    IBrush _played = Brushes.White, _unplayed = Brushes.Gray, _accent = Brushes.Red, _handle = new SolidColorBrush(Color.FromRgb(0xFF, 0xCC, 0x00)), _shade = new SolidColorBrush(Color.FromArgb(0x70, 0, 0, 0));

    /// <summary>The user scrubbed (seconds). Raised while dragging and on release.</summary>
    public event Action<double>? Seek;
    /// <summary>The trim handles moved (start, end seconds).</summary>
    public event Action<double, double>? TrimChanged;

    public WaveformView()
    { UI.Touch.SetDrags(this, true);
        Focusable = true;
        Cursor = Cursors.Hand;
        AutomationProperties.SetName(this, "Waveform");
    }

    public void SetColors(IBrush played, IBrush unplayed, IBrush accent)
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

    // Closer in: only a part of the recording is shown, and it follows what's being dragged or played.
    double _zoom = 1, _from; double Span => _duration / _zoom;
    /// <summary>How close the waveform is looked at (1: all of it).</summary>
    public double Zoom { get => _zoom; set { double mid = _drag == 0 && _position >= _from && _position <= _from + Span ? _position : _from + Span / 2, part = Span > 0 ? (mid - _from) / Span : 0.5; _zoom = Math.Clamp(value, 1, MaxZoom); Look(mid - part * Span); } }
    /// <summary>Close enough to see half a word.</summary>
    public double MaxZoom => Math.Max(1, _duration / 4);
    void Look(double from) { _from = Math.Clamp(from, 0, Math.Max(0, _duration - Span)); InvalidateVisual(); }
    /// <summary>Brings a moment into view.</summary>
    public void Reveal(double t) { if (_zoom > 1 && (t < _from || t > _from + Span)) Look(t - Span / 2); }
    double XAt(double t) => _duration <= 0 ? 0 : (t - _from) / Span * Bounds.Width;
    double TimeAt(double x) => Bounds.Width <= 0 ? 0 : Math.Clamp(_from + Math.Clamp(x / Bounds.Width, 0, 1) * Span, 0, _duration);
    protected override void OnPointerWheelChanged(PointerWheelEventArgs e) { base.OnPointerWheelChanged(e); if (_zoom <= 1) return; double by = Math.Abs(e.Delta.X) > Math.Abs(e.Delta.Y) ? e.Delta.X : e.Delta.Y; Look(_from - by * Span * 0.08); e.Handled = true; }

    IReadOnlyList<double> _marks = []; static readonly IBrush MarkBrush = new SolidColorBrush(Color.FromRgb(0x0A, 0x84, 0xFF));
    /// <summary>Marked places, drawn as small flags.</summary>
    public IReadOnlyList<double> Marks { set { _marks = value; InvalidateVisual(); } }
    /// <summary>Moves a trim handle by a little.</summary>
    public void Nudge(bool end, double by) { if (end) _trimEnd = TrimMath.MoveEnd(_trimEnd + by, _trimStart, _duration); else _trimStart = TrimMath.MoveStart(_trimStart + by, _trimEnd, _duration); Reveal(end ? _trimEnd : _trimStart); TrimChanged?.Invoke(_trimStart, _trimEnd); InvalidateVisual(); }

    public double Position
    {
        get => _position;
        set { if (_drag == 1) return; _position = Math.Clamp(value, 0, Math.Max(0, _duration)); if (_zoom > 1 && _drag == 0 && _position > _from + Span) Look(_position); InvalidateVisual(); }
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

    public override void Render(DrawingContext dc)
    {
        double w = Bounds.Width, h = Bounds.Height;
        if (w <= 0 || h <= 0) return;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
        const double bar = 3, gap = 2;
        int count = Math.Max(1, (int)((w + gap) / (bar + gap)));
        int first = _zoom <= 1 ? 0 : Math.Clamp((int)(_from / _duration * _peaks.Length), 0, _peaks.Length), many = _zoom <= 1 ? _peaks.Length : Math.Min(_peaks.Length - first, (int)Math.Ceiling(_peaks.Length / _zoom));
        var bars = Waveform.Bars(_zoom <= 1 ? _peaks : new ArraySegment<float>(_peaks, first, many), count);
        double mid = h / 2, maxH = h - 8;
        double playX = XAt(_position);
        for (int i = 0; i < count; i++)
        {
            double x = i * (bar + gap);
            double bh = Waveform.Height(bars[i], maxH, 3);
            var brush = x + bar / 2 <= playX ? _played : _unplayed;
            dc.DrawRectangle(brush, null, new RoundedRect(new Rect(x, mid - bh / 2, bar, bh), 1.5));
        }
        if (_trim && _duration > 0)
        {
            double a = XAt(_trimStart), b = XAt(_trimEnd); using var clip = dc.PushClip(new Rect(-8, 0, w + 16, h));
            if (a > 0) dc.DrawRectangle(_shade, null, new Rect(0, 0, a, h));
            if (b < w) dc.DrawRectangle(_shade, null, new Rect(b, 0, w - b, h));
            var pen = new Pen(_handle, 3);
            dc.DrawRectangle(null, pen, new Rect(a, 1.5, Math.Max(0, b - a), h - 3));
            foreach (var x in new[] { a, b })
            {
                dc.DrawRectangle(_handle, null, new RoundedRect(new Rect(x - 7, 0, 14, h), 5));
                var grip = new Pen(new SolidColorBrush(Color.FromArgb(0x90, 0, 0, 0)), 2);
                dc.DrawLine(grip, new Point(x, mid - 10), new Point(x, mid + 10));
            }
        }
        foreach (var t in _marks) { double x = XAt(t); if (x < -1 || x > w + 1) continue; dc.DrawRectangle(MarkBrush, null, new Rect(x - 0.75, 0, 1.5, h)); dc.DrawRectangle(MarkBrush, null, new RoundedRect(new Rect(Math.Min(x, w - 9), 0, 9, 8), 2)); }
        // The playhead: a line with a dot at the top.
        if (playX < -1 || playX > w + 1) return;
        dc.DrawRectangle(_accent, null, new Rect(Math.Clamp(playX - 1, 0, w - 2), 0, 2, h));
        dc.DrawEllipse(_accent, null, new Point(Math.Clamp(playX, 4, w - 4), 4), 4, 4);
    }

    int HitTest(double x)
    {
        if (!_trim || _duration <= 0) return 1;
        double a = XAt(_trimStart), b = XAt(_trimEnd);
        double da = Math.Abs(x - a), db = Math.Abs(x - b);
        // Touch-sized grab area for the handles.
        if (Math.Min(da, db) <= 26) return da <= db ? 2 : 3;
        return 1;
    }

    void DragTo(double x)
    {
        double t = TimeAt(x);
        // At the edge of a close look the waveform moves along.
        if (_zoom > 1 && _drag != 0) { if (x < 12) { Look(_from - Span * 0.03); t = TimeAt(0); } else if (x > Bounds.Width - 12) { Look(_from + Span * 0.03); t = TimeAt(Bounds.Width); } }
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

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (_duration <= 0 || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        Focus();
        var x = e.GetPosition(this).X;
        _drag = HitTest(x);
        e.Pointer.Capture(this);
        DragTo(x);
        e.Handled = true;
    }
    protected override void OnPointerMoved(PointerEventArgs e) { base.OnPointerMoved(e); if (_drag != 0) { DragTo(e.GetPosition(this).X); e.Handled = true; } }
    protected override void OnPointerReleased(PointerReleasedEventArgs e) { base.OnPointerReleased(e); if (_drag == 0) return; DragTo(e.GetPosition(this).X); _drag = 0; e.Pointer.Capture(null); e.Handled = true; }
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) { base.OnPointerCaptureLost(e); _drag = 0; }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (_duration <= 0) return;
        double step = e.Key is Key.Left or Key.Down ? -1 : e.Key is Key.Right or Key.Up ? 1 : 0;
        if (step == 0) return;
        if (_trim && e.KeyModifiers.HasFlag(KeyModifiers.Alt)) { _trimStart = TrimMath.MoveStart(_trimStart + step * 0.5, _trimEnd, _duration); TrimChanged?.Invoke(_trimStart, _trimEnd); }
        else if (_trim && e.KeyModifiers.HasFlag(KeyModifiers.Shift)) { _trimEnd = TrimMath.MoveEnd(_trimEnd + step * 0.5, _trimStart, _duration); TrimChanged?.Invoke(_trimStart, _trimEnd); }
        else { _position = Math.Clamp(_position + step * 5, 0, _duration); Seek?.Invoke(_position); }
        InvalidateVisual();
        e.Handled = true;
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);
    sealed class Peer(WaveformView o) : ControlAutomationPeer(o), IRangeValueProvider
    {
        WaveformView V => (WaveformView)Owner;
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider;
        public double Value => V._position; public bool IsReadOnly => false; public double Maximum => V._duration; public double Minimum => 0; public double LargeChange => 15; public double SmallChange => 5;
        public void SetValue(double value) { V._position = Math.Clamp(value, 0, V._duration); V.Seek?.Invoke(V._position); V.InvalidateVisual(); }
    }
}

/// <summary>
/// The live waveform while recording: the newest sound arrives at the red line in the middle and scrolls left,
/// like Voice Memos on an iPhone. Redrawn on every frame of the screen.
/// </summary>
public sealed class LiveWaveView : Control
{
    float[] _peaks = Array.Empty<float>();
    IBrush _bars = Brushes.White, _accent = Brushes.Red, _line = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF));

    public void SetColors(IBrush bars, IBrush accent, IBrush line) { _bars = bars; _accent = accent; _line = line; InvalidateVisual(); }

    /// <summary>How many peaks fit left of the line (the window asks the recorder for that many).</summary>
    public int Capacity => Math.Max(1, (int)(Bounds.Width * 0.75 / 3));

    public void SetPeaks(float[] lastPeaks) { _peaks = lastPeaks; InvalidateVisual(); }

    protected override Size MeasureOverride(Size available) => new(double.IsInfinity(available.Width) ? 300 : available.Width, 110);

    public override void Render(DrawingContext dc)
    {
        double w = Bounds.Width, h = Bounds.Height;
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
public sealed class LevelMeter : Control
{
    double _level;
    IBrush _track = new SolidColorBrush(Color.FromArgb(0x30, 0x80, 0x80, 0x80));

    public void SetTrack(IBrush b) { _track = b; InvalidateVisual(); }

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

    public override void Render(DrawingContext dc)
    {
        double w = Bounds.Width, h = Bounds.Height;
        dc.DrawRectangle(_track, null, new RoundedRect(new Rect(0, 0, w, h), h / 2));
        double fill = Math.Clamp(_level, 0, 1) * w;
        if (fill <= 0) return;
        var c = _level > 0.92 ? Color.FromRgb(0xFF, 0x45, 0x3A) : _level > 0.75 ? Color.FromRgb(0xFF, 0xCC, 0x00) : Color.FromRgb(0x34, 0xC7, 0x59);
        dc.DrawRectangle(new SolidColorBrush(c), null, new RoundedRect(new Rect(0, 0, fill, h), h / 2));
    }
}
