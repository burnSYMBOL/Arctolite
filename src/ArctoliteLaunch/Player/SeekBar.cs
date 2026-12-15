using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Arctolite.UI.Player;

/// <summary>
/// A big, finger-friendly seek bar: a thick track with a large thumb. Reports hover (mouse) and drag (mouse or
/// touch) positions so the player can show a preview picture of that moment, then the final position on release.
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
    readonly GlowHalo _halo;

    public bool IsDragging => _dragging;
    /// <summary>Hovering (mouse) or dragging: where (0..1). Null when the pointer leaves without dragging.</summary>
    public event Action<double?>? Previewing;
    public event Action? DragStarted;
    /// <summary>Released at a position (0..1): seek there.</summary>
    public event Action<double>? Seeked;

    public SeekBar()
    {
        Height = 44;
        Background = Brushes.Transparent; // the whole 44 px strip catches touches
        Cursor = Cursors.Hand;
        Focusable = true;
        _track = new Border { Height = 8, CornerRadius = new CornerRadius(4), Background = new SolidColorBrush(Color.FromArgb(0x50, 0xFF, 0xFF, 0xFF)), VerticalAlignment = VerticalAlignment.Center };
        _buffered = new Border { Height = 8, CornerRadius = new CornerRadius(4), Background = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Width = 0 };
        _fill = new Border { Height = 8, CornerRadius = new CornerRadius(4), Background = Theme.AccentBrush, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Width = 0 };
        _thumb = new Ellipse
        {
            Width = 26, Height = 26, Fill = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, RenderTransform = _thumbX,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 8, ShadowDepth = 1, Opacity = 0.4 }, IsHitTestVisible = false,
        };
        Children.Add(_track);
        Children.Add(_buffered);
        Children.Add(_fill);
        Children.Add(_range);
        Children.Add(_ticks);
        Children.Add(_thumb);
        AutomationProperties.SetName(this, "Seek");
        SizeChanged += (_, _) => { Draw(); DrawTicks(); DrawRange(); };
        Stylus.SetIsPressAndHoldEnabled(this, false);
        _halo = AccentGlow.Create(this, () => true);
    }

    /// <summary>The glow first (a panel draws before its children), so it sits behind the track, fill and thumb.</summary>
    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        double cy = ActualHeight / 2;
        if (_fill.Width >= 2) _halo.Render(dc, new Rect(0, cy - 4, _fill.Width, 8), 4);
        _halo.Render(dc, new Rect(_thumbX.X, cy - 13, 26, 26), 13);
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
        double w = Math.Max(0, ActualWidth), h = ActualHeight;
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
        double w = Math.Max(0, ActualWidth), h = ActualHeight;
        foreach (var f in _tickAt)
        {
            var mark = new Rectangle { Width = 3, Height = 14, RadiusX = 1.5, RadiusY = 1.5, Fill = new SolidColorBrush(Color.FromArgb(0xD0, 0xFF, 0xFF, 0xFF)) };
            Canvas.SetLeft(mark, w * f - 1.5);
            Canvas.SetTop(mark, h / 2 - 7);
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
        double w = Math.Max(0, ActualWidth);
        _fill.Width = w * _value;
        _thumbX.X = w * _value - 13;
        AutomationProperties.SetItemStatus(this, Math.Round(_value * 100) + "%");
        InvalidateVisual(); // the glow follows the fill
    }

    double At(MouseEventArgs e) => ActualWidth <= 0 ? 0 : Math.Clamp(e.GetPosition(this).X / ActualWidth, 0, 1);

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        e.Handled = true;
        _dragging = true;
        CaptureMouse();
        _value = At(e);
        Draw();
        _thumb.Width = _thumb.Height = 32; _thumb.Margin = new Thickness(-3, 0, 0, 0);
        DragStarted?.Invoke();
        Previewing?.Invoke(_value);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragging) { _value = At(e); Draw(); Previewing?.Invoke(_value); }
        else if (!Ui.FromTouch(e)) Previewing?.Invoke(At(e)); // mouse hover: a peek, no seek
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!_dragging) return;
        e.Handled = true;
        End(At(e));
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_dragging) End(_value);
    }

    void End(double v)
    {
        _dragging = false;
        if (IsMouseCaptured) ReleaseMouseCapture();
        _thumb.Width = _thumb.Height = 26; _thumb.Margin = new Thickness(0);
        _value = v;
        Draw();
        Previewing?.Invoke(null);
        Seeked?.Invoke(v);
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (!_dragging) Previewing?.Invoke(null);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key is Key.Left or Key.Right) { e.Handled = true; Seeked?.Invoke(Math.Clamp(_value + (e.Key == Key.Right ? 0.01 : -0.01), 0, 1)); }
    }
}
