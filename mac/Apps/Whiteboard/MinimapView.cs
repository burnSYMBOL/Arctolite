using Arctolite.Core.Apps.Whiteboard;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;

namespace Arctolite.UI.Whiteboard;

/// <summary>
/// The minimap card: a small picture of the whole board with the view drawn on it. Click or drag on it (finger, pen or
/// mouse) to move there. The picture is re-rendered a moment after the board changes, never on every stroke point.
/// </summary>
public sealed class MinimapView : FrameworkElement
{
    readonly BoardCanvas _c;
    readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromMilliseconds(700) };
    SKImage? _picture;
    int _version;
    BoardRect _pictureArea = BoardRect.Empty;
    bool _dragging;

    public const double CardW = 220, CardH = 150;

    public MinimapView(BoardCanvas canvas)
    { UI.Touch.SetDrags(this, true);
        _c = canvas;
        Width = CardW;
        Height = CardH;
        Cursor = Cursors.Hand;
        _refresh.Tick += (_, _) => { _refresh.Stop(); Render(); };
        _c.Changed += () => { if (IsVisible) { _refresh.Stop(); _refresh.Start(); } };
        _c.ViewChanged += InvalidateVisual;
        PropertyChanged += (_, e) => { if (e.Property == IsVisibleProperty && IsVisible) Render(); };
        DetachedFromVisualTree += (_, _) => _refresh.Stop();
    }

    /// <summary>Re-renders the picture of the board now (after loading a board or a look change).</summary>
    public void Render()
    {
        int mine = ++_version;
        if (!IsVisible) { _picture = null; return; }
        var content = _c.ContentBounds();
        if (content.IsEmpty || content.Width <= 0 || content.Height <= 0) { _picture = null; _pictureArea = BoardRect.Empty; InvalidateVisual(); return; }
        try
        {
            double k = Math.Min(2 * CardW / content.Width, 2 * CardH / content.Height);
            int w = Math.Max(1, (int)Math.Ceiling(content.Width * k)), h = Math.Max(1, (int)Math.Ceiling(content.Height * k));
            var draw = BoardRenderer.Small(content, w, h, 0, Colors.Transparent, BoardRenderer.Plain(_c.Items), _c.Strokes, _c.Doc.Layers, _c.P.IsLight);
            _ = Take();
            async Task Take()
            {
                // The ink of a large board takes a moment: drawn elsewhere, shown when it's there.
                var img = await Task.Run(draw);
                if (mine != _version) return;
                _picture = img; _pictureArea = new BoardRect(content.X, content.Y, content.Width, content.Height);
                InvalidateVisual();
            }
        }
        catch (Exception ex) { Arctolite.Services.Log.Warn("Whiteboard minimap: " + ex.GetType().Name); }
    }
    /// <summary>A picture of the board is waiting to be made (for the checks).</summary>
    internal bool Busy => _refresh.IsEnabled;
    internal bool HasPicture => _picture is not null;

    sealed class Op(SKImage image, Rect at) : ICustomDrawOperation
    {
        public Rect Bounds => at;
        public bool HitTest(Point p) => false;
        public bool Equals(ICustomDrawOperation? other) => ReferenceEquals(this, other);
        public void Dispose() { }
        public void Render(ImmediateDrawingContext dc)
        {
            if (dc.TryGetFeature<ISkiaSharpApiLeaseFeature>() is not { } f) return;
            using var lease = f.Lease();
            lease.SkCanvas.DrawImage(image, new SKRect((float)at.X, (float)at.Y, (float)at.Right, (float)at.Bottom), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        }
    }

    MinimapLayout Layout()
    {
        var content = _c.ContentBounds();
        var c = content.IsEmpty ? BoardRect.Empty : new BoardRect(content.X, content.Y, content.Width, content.Height);
        return MinimapLayout.Fit(c, _c.ViewWorld, Bounds.Width, Bounds.Height);
    }

    public override void Render(DrawingContext dc)
    {
        var p = _c.P;
        var card = new Rect(0, 0, Bounds.Width, Bounds.Height);
        dc.DrawRoundedRectangle(p.Bar, new Pen(p.Line, 1), card, 14, 14);
        using var clip = dc.PushClip(new RoundedRect(card, 14));
        var lay = Layout();
        if (_picture is not null && !_pictureArea.IsEmpty)
        {
            var r = lay.ToCard(_pictureArea);
            dc.Custom(new Op(_picture, new Rect(r.X, r.Y, Math.Max(1, r.W), Math.Max(1, r.H))));
        }
        var v = lay.ToCard(_c.ViewWorld);
        var accent = p.AccentInk.Color;
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0x26, accent.R, accent.G, accent.B)), new Pen(new SolidColorBrush(accent), 2),
            new Rect(v.X, v.Y, Math.Max(4, v.W), Math.Max(4, v.H)), 3, 3);
    }

    void MoveTo(Point p)
    {
        var (wx, wy) = Layout().ToWorld(p.X, p.Y);
        if (double.IsFinite(wx) && double.IsFinite(wy)) _c.CenterOn(new Point(wx, wy));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        e.Handled = true;
        _dragging = true;
        e.Pointer.Capture(this);
        MoveTo(e.GetPosition(this));
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (!_dragging) return;
        e.Handled = true;
        MoveTo(e.GetPosition(this));
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (!_dragging) return;
        e.Handled = true;
        _dragging = false;
        e.Pointer.Capture(null);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) => _dragging = false;
}
