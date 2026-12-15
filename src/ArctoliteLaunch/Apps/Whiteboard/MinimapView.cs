using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Arctolite.Core.Apps.Whiteboard;

namespace Arctolite.UI.Apps.Whiteboard;

/// <summary>
/// The minimap card: a small picture of the whole board with the view drawn on it. Tap or drag on it (finger, pen or
/// mouse) to move there. The picture is re-rendered a moment after the board changes, never on every stroke point.
/// </summary>
public sealed class MinimapView : FrameworkElement
{
    readonly BoardCanvas _c;
    readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromMilliseconds(700) };
    BitmapSource? _picture;
    BoardRect _pictureArea = BoardRect.Empty;
    bool _dragging;

    public const double CardW = 220, CardH = 150;

    public MinimapView(BoardCanvas canvas)
    {
        _c = canvas;
        Width = CardW;
        Height = CardH;
        Cursor = Cursors.Hand;
        _refresh.Tick += (_, _) => { _refresh.Stop(); Render(); };
        _c.Changed += () => { if (IsVisible) { _refresh.Stop(); _refresh.Start(); } };
        _c.ViewChanged += InvalidateVisual;
        IsVisibleChanged += (_, _) => { if (IsVisible) Render(); };
        Stylus.SetIsPressAndHoldEnabled(this, false);
    }

    /// <summary>Re-renders the picture of the board now (after loading a board or a look change).</summary>
    public void Render()
    {
        _picture = null;
        _pictureArea = BoardRect.Empty;
        if (!IsVisible) return;
        var content = _c.ContentBounds();
        if (!content.IsEmpty && content.Width > 0 && content.Height > 0)
        {
            try
            {
                double scale = Math.Min(2 * CardW / content.Width, 2 * CardH / content.Height);
                _picture = BoardRenderer.Render(content, scale, Colors.Transparent, _c.Items, _c.Strokes, false, _c.Doc.Layers, _c.P.IsLight);
                _pictureArea = new BoardRect(content.X, content.Y, content.Width, content.Height);
            }
            catch (Exception ex) { Arctolite.Services.Log.Warn("Whiteboard minimap: " + ex.Message); }
        }
        InvalidateVisual();
    }

    MinimapLayout Layout()
    {
        var content = _c.ContentBounds();
        var c = content.IsEmpty ? BoardRect.Empty : new BoardRect(content.X, content.Y, content.Width, content.Height);
        return MinimapLayout.Fit(c, _c.ViewWorld, ActualWidth, ActualHeight);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var p = _c.P;
        var card = new Rect(0, 0, ActualWidth, ActualHeight);
        dc.DrawRoundedRectangle(p.Bar, new Pen(p.Line, 1), card, 14, 14);
        dc.PushClip(new RectangleGeometry(card, 14, 14));
        var lay = Layout();
        if (_picture is not null && !_pictureArea.IsEmpty)
        {
            var r = lay.ToCard(_pictureArea);
            dc.DrawImage(_picture, new Rect(r.X, r.Y, Math.Max(1, r.W), Math.Max(1, r.H)));
        }
        var v = lay.ToCard(_c.ViewWorld);
        var accent = Theme.AccentBrush.Color;
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0x26, accent.R, accent.G, accent.B)), new Pen(new SolidColorBrush(accent), 2),
            new Rect(v.X, v.Y, Math.Max(4, v.W), Math.Max(4, v.H)), 3, 3);
        dc.Pop();
    }

    void MoveTo(Point p)
    {
        var (wx, wy) = Layout().ToWorld(p.X, p.Y);
        if (double.IsFinite(wx) && double.IsFinite(wy)) _c.CenterOn(new Point(wx, wy));
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        e.Handled = true;
        _dragging = true;
        CaptureMouse();
        MoveTo(e.GetPosition(this));
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (!_dragging) return;
        e.Handled = true;
        MoveTo(e.GetPosition(this));
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!_dragging) return;
        e.Handled = true;
        _dragging = false;
        ReleaseMouseCapture();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e) => _dragging = false;
}
