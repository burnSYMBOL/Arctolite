
namespace Arctolite.UI.Player;

/// <summary>
/// The seek bar: a track with a thumb. Reports hover and drag positions so the player can show a preview picture of that moment, then the final position on release.
/// </summary>
public sealed class SeekBar : Grid
{
    readonly Border _track, _fill, _buffered;
    readonly Ellipse _thumb;
    readonly TranslateTransform _thumbX = new();
    double _value; // 0..1
    bool _dragging;
    readonly Canvas _ticks = new() { IsHitTestVisible = false };
    double[] _tickAt = Array.Empty<double>();
    // The A-B repeat range: a light band over the track with marks at A and B.
    readonly Canvas _range = new() { IsHitTestVisible = false };
    double? _rangeA, _rangeB;
    // The accent glow round the played part and the thumb (Settings › Appearance › Accent glow), also with the
    // Player's own colour: the colour exemption is for its buttons, not its bars.
    readonly Halo _halo;
    bool _light;
    /// <summary>On a light bar the track is dark.</summary>
    public bool Light { set { _light = value; _track.Background = new SolidColorBrush(value ? Color.FromArgb(0x30, 0, 0, 0) : Color.FromArgb(0x50, 0xFF, 0xFF, 0xFF)); DrawTicks(); } }

    public bool IsDragging => _dragging;
    /// <summary>Hovering (mouse) or dragging: where (0..1). Null when the pointer leaves without dragging.</summary>
    public event Action<double?>? Previewing;
    public event Action? DragStarted;
    /// <summary>Released at a position (0..1): seek there.</summary>
    public event Action<double>? Seeked;

    public SeekBar()
    { UI.Touch.SetDrags(this, true);
        Height = 28; ClipToBounds = false;
        Background = Brushes.Transparent; // the whole strip catches the pointer
        Cursor = Cursors.Hand;
        Focusable = true;
        _track = new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = new SolidColorBrush(Color.FromArgb(0x50, 0xFF, 0xFF, 0xFF)), VerticalAlignment = VerticalAlignment.Center };
        _buffered = new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Width = 0 };
        _fill = new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = Skin.AccentBrush, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Width = 0 };
        _thumb = new Ellipse
        {
            Width = 18, Height = 18, Fill = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, RenderTransform = _thumbX,
            Stroke = new SolidColorBrush(Color.FromArgb(0x40, 0, 0, 0)), StrokeThickness = 0.5, IsHitTestVisible = false,
        };
        _halo = new Halo(this) { IsHitTestVisible = false };
        Children.Add(_halo);
        Children.Add(_track);
        Children.Add(_buffered);
        Children.Add(_fill);
        Children.Add(_range);
        Children.Add(_ticks);
        Children.Add(_thumb);
        AutomationProperties.SetName(this, "Seek");
        SizeChanged += (_, _) => { Draw(); DrawTicks(); DrawRange(); };
    }

    /// <summary>The accent glow round the played part and the thumb, behind them.</summary>
    sealed class Halo(SeekBar o) : Control
    {
        public override void Render(DrawingContext dc)
        {
            double cy = Bounds.Height / 2;
            if (o._fill.Width >= 2) AccentGlow.Draw(dc, new Rect(0, cy - 3, o._fill.Width, 6), 3);
            AccentGlow.Draw(dc, new Rect(o._thumbX.X, cy - 9, 18, 18), 9);
        }
    }

    public void SetFill(Brush b) => _fill.Background = b;

    /// <summary>Small marks on the track where chapters start (0..1).</summary>
    public void SetTicks(IReadOnlyList<double> at)
    {
        _tickAt = at.Where(x => double.IsFinite(x) && x > 0.002 && x < 0.998).ToArray();
        DrawTicks();
    }

    /// <summary>The A-B repeat range (0..1); null hides it. Only A shows a single mark.</summary>
    public void SetRange(double? a, double? b)
    {
        _rangeA = a; _rangeB = b;
        DrawRange();
    }

    void DrawRange()
    {
        _range.Children.Clear();
        double w = Math.Max(0, Bounds.Width), h = Bounds.Height;
        if (_rangeA is not { } a || w <= 0) return;
        if (_rangeB is { } b && b > a)
        {
            var band = new Rectangle { Width = Math.Max(2, w * (b - a)), Height = 16, RadiusX = 4, RadiusY = 4, Fill = new SolidColorBrush(Color.FromArgb(0x55, 0xFF, 0xD5, 0x4F)) };
            Canvas.SetLeft(band, w * a);
            Canvas.SetTop(band, h / 2 - 8);
            _range.Children.Add(band);
        }
        foreach (var f in _rangeB is { } bb ? new[] { a, bb } : new[] { a })
        {
            var mark = new Rectangle { Width = 4, Height = 22, RadiusX = 2, RadiusY = 2, Fill = new SolidColorBrush(Color.FromRgb(0xFF, 0xD5, 0x4F)) };
            Canvas.SetLeft(mark, w * f - 2);
            Canvas.SetTop(mark, h / 2 - 11);
            _range.Children.Add(mark);
        }
    }

    void DrawTicks()
    {
        _ticks.Children.Clear();
        double w = Math.Max(0, Bounds.Width), h = Bounds.Height;
        foreach (var f in _tickAt)
        {
            var mark = new Rectangle { Width = 2.5, Height = 11, RadiusX = 1.5, RadiusY = 1.5, Fill = new SolidColorBrush(_light ? Color.FromArgb(0x90, 0, 0, 0) : Color.FromArgb(0xD0, 0xFF, 0xFF, 0xFF)) };
            Canvas.SetLeft(mark, w * f - 1.5);
            Canvas.SetTop(mark, h / 2 - 5.5);
            _ticks.Children.Add(mark);
        }
    }

    /// <summary>The playing position (ignored while the user drags).</summary>
    public double Value
    {
        get => _value;
        set { if (_dragging) return; _value = Math.Clamp(double.IsFinite(value) ? value : 0, 0, 1); Draw(); }
    }

    void Draw()
    {
        double w = Math.Max(0, Bounds.Width);
        _fill.Width = w * _value;
        _thumbX.X = w * _value - 9;
        AutomationProperties.SetItemStatus(this, Math.Round(_value * 100) + "%");
        _halo.InvalidateVisual(); // the glow follows the fill
    }

    double At(PointerEventArgs e) => Bounds.Width <= 0 ? 0 : Math.Clamp(e.GetPosition(this).X / Bounds.Width, 0, 1);

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        e.Handled = true;
        _dragging = true;
        e.Pointer.Capture(this);
        _value = At(e);
        Draw();
        DragStarted?.Invoke();
        Previewing?.Invoke(_value);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_dragging) { _value = At(e); Draw(); Previewing?.Invoke(_value); }
        else Previewing?.Invoke(At(e)); // hovering: a peek, no seek
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_dragging) return;
        e.Handled = true;
        End(At(e));
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (_dragging) End(_value);
    }

    void End(double v)
    {
        _dragging = false;
        _value = v;
        Draw();
        Previewing?.Invoke(null);
        Seeked?.Invoke(v);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (!_dragging) Previewing?.Invoke(null);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key is Key.Left or Key.Right) { e.Handled = true; Seeked?.Invoke(Math.Clamp(_value + (e.Key == Key.Right ? 0.01 : -0.01), 0, 1)); }
    }
}
