using Arctolite.Core.Apps.Whiteboard;

namespace Arctolite.Tests;

public class WhiteboardShapeTests
{
    static readonly Random Rng = new(7);

    static List<(double X, double Y)> Jitter(IEnumerable<(double X, double Y)> pts, double amount = 1.5) =>
        pts.Select(p => (p.X + (Rng.NextDouble() - 0.5) * amount, p.Y + (Rng.NextDouble() - 0.5) * amount)).ToList();

    static IEnumerable<(double X, double Y)> Segment((double X, double Y) a, (double X, double Y) b, int n = 20)
    {
        for (int i = 0; i < n; i++) yield return (a.X + (b.X - a.X) * i / n, a.Y + (b.Y - a.Y) * i / n);
    }

    [Fact]
    public void StraightStrokeIsLine()
    {
        var r = ShapeRecognizer.Recognize(Jitter(Segment((10, 10), (300, 18)).Append((300, 18))));
        Assert.Equal(ShapeKind.Line, r.Kind);
        // Within 6° of horizontal: snapped flat.
        Assert.Equal(r.Outline[0].Y, r.Outline[1].Y, 3);
    }

    [Fact]
    public void BoxIsRectangle()
    {
        var pts = Segment((0, 0), (200, 0)).Concat(Segment((200, 0), (200, 120))).Concat(Segment((200, 120), (0, 120))).Concat(Segment((0, 120), (0, 2))).Append((1, 1));
        var r = ShapeRecognizer.Recognize(Jitter(pts));
        Assert.Equal(ShapeKind.Rectangle, r.Kind);
        Assert.Equal(5, r.Outline.Count);
    }

    [Fact]
    public void RoundLoopIsEllipse()
    {
        var pts = Enumerable.Range(0, 80).Select(i => (100 + 90 * Math.Cos(i * 2 * Math.PI / 76), 100 + 60 * Math.Sin(i * 2 * Math.PI / 76)));
        var r = ShapeRecognizer.Recognize(Jitter(pts, 3));
        Assert.Equal(ShapeKind.Ellipse, r.Kind);
    }

    [Fact]
    public void ThreeCornersIsTriangle()
    {
        var pts = Segment((100, 0), (200, 170)).Concat(Segment((200, 170), (0, 170))).Concat(Segment((0, 170), (98, 3))).Append((100, 1));
        var r = ShapeRecognizer.Recognize(Jitter(pts));
        Assert.Equal(ShapeKind.Triangle, r.Kind);
        Assert.Equal(4, r.Outline.Count);
    }

    [Fact]
    public void ShaftWithHeadIsArrow()
    {
        var pts = Segment((0, 0), (300, 0), 40).Concat(Segment((300, 0), (270, -25), 8)).Concat(Segment((270, -25), (300, 0), 8)).Concat(Segment((300, 0), (270, 25), 8)).Append((270, 25));
        var r = ShapeRecognizer.Recognize(Jitter(pts));
        Assert.Equal(ShapeKind.Arrow, r.Kind);
        Assert.Equal(5, r.Outline.Count);
    }

    [Fact]
    public void ScribbleIsNotAShape()
    {
        var pts = Enumerable.Range(0, 120).Select(i => (i * 3.0 + 40 * Math.Sin(i * 0.9), 50 * Math.Sin(i * 0.37) + 30 * Math.Cos(i * 1.3)));
        Assert.Equal(ShapeKind.None, ShapeRecognizer.Recognize(pts.ToList()).Kind);
    }

    [Fact]
    public void TinyStrokeIsNotAShape() => Assert.Equal(ShapeKind.None, ShapeRecognizer.Recognize(new List<(double, double)> { (0, 0), (2, 2), (4, 3) }).Kind);

    [Fact]
    public void DensifyKeepsEndsAndFillsGaps()
    {
        var d = ShapeRecognizer.Densify(new List<(double, double)> { (0, 0), (100, 0) }, 10);
        Assert.Equal(11, d.Count);
        Assert.Equal((100.0, 0.0), d[^1]);
    }
}

public class WhiteboardViewportTests
{
    [Fact]
    public void ZoomKeepsPointUnderFinger()
    {
        var v = BoardViewport.Identity;
        v.Pan(30, -20);
        var before = v.ToWorld(400, 300);
        v.ZoomAt(2.5, 400, 300);
        var after = v.ToWorld(400, 300);
        Assert.Equal(before.X, after.X, 6);
        Assert.Equal(before.Y, after.Y, 6);
        Assert.Equal(2.5, v.Scale, 6);
    }

    [Fact]
    public void ZoomIsClamped()
    {
        var v = BoardViewport.Identity;
        v.ZoomAt(100, 0, 0);
        Assert.Equal(BoardViewport.MaxScale, v.Scale);
        v.ZoomAt(0.0001, 0, 0);
        Assert.Equal(BoardViewport.MinScale, v.Scale);
    }

    [Fact]
    public void FitCentresContent()
    {
        var v = BoardViewport.Fit(1000, 1000, 400, 200, 800, 600, margin: 0, maxScale: 8);
        Assert.Equal(2, v.Scale, 6);
        var (x, y) = v.ToScreen(1200, 1100);
        Assert.Equal(400, x, 6);
        Assert.Equal(300, y, 6);
    }
}

public class WhiteboardUndoTests
{
    [Fact]
    public void UndoRedoRoundTrip()
    {
        int value = 0;
        var u = new UndoStack();
        value = 1; u.Push(() => value = 0, () => value = 1);
        value = 2; u.Push(() => value = 1, () => value = 2);
        Assert.True(u.Undo()); Assert.Equal(1, value);
        Assert.True(u.Undo()); Assert.Equal(0, value);
        Assert.False(u.Undo());
        Assert.True(u.Redo()); Assert.Equal(1, value);
        value = 5; u.Push(() => value = 1, () => value = 5);
        Assert.False(u.CanRedo);
    }

    [Fact]
    public void LimitDropsOldest()
    {
        var u = new UndoStack(2);
        int undone = 0;
        for (int i = 0; i < 5; i++) u.Push(() => undone++, () => { });
        while (u.Undo()) { }
        Assert.Equal(2, undone);
    }
}

public class PenDynamicsTests
{
    [Fact]
    public void Curve_is_linear_at_the_middle_and_bends_either_way()
    {
        Assert.Equal(1, PenDynamics.Gamma(50), 6);
        Assert.Equal(0.5f, PenDynamics.Curve(0.5f, 50), 4);
        Assert.True(PenDynamics.Curve(0.3f, 100) > 0.3f); // light: a gentle touch counts for more
        Assert.True(PenDynamics.Curve(0.3f, 0) < 0.3f);   // firm: you have to press
        Assert.Equal(1f, PenDynamics.Curve(1f, 0), 4);
        Assert.True(PenDynamics.Curve(0f, 50) >= 0.02f);
        Assert.Equal(0.5f, PenDynamics.Curve(float.NaN, 50), 4);
    }

    [Fact]
    public void Tilt_amount()
    {
        Assert.Equal(0, PenDynamics.TiltFromXY(0, 0));
        Assert.Equal(0, PenDynamics.TiltFromXY(10, 0));
        Assert.Equal(1, PenDynamics.TiltFromXY(70, 0), 6);
        Assert.True(PenDynamics.TiltFromXY(30, 30) > PenDynamics.TiltFromXY(30, 0));
        Assert.Equal(0, PenDynamics.TiltFromAltitude(90));
        Assert.Equal(1, PenDynamics.TiltFromAltitude(10), 6);
        Assert.Equal(PenDynamics.TiltFromXY(40, 0), PenDynamics.TiltFromAltitude(50), 6);
    }

    [Fact]
    public void Pen_points_and_shading()
    {
        // No pressure and no tilt: the chosen width (0.5 is WPF's nominal pressure).
        Assert.Equal(0.5f, PenDynamics.PenPoint(0.9f, 50, 0, usePressure: false, useTilt: false));
        Assert.Equal(0.9f, PenDynamics.PenPoint(0.9f, 50, 0, usePressure: true, useTilt: false), 4);
        Assert.True(PenDynamics.PenPoint(0.5f, 50, 1, true, true) > PenDynamics.PenPoint(0.5f, 50, 0, true, true));
        Assert.Equal(1f, PenDynamics.PenPoint(1f, 50, 1, true, true));
        Assert.Equal(0.5f, PenDynamics.HighlighterPoint(0));
        Assert.Equal(1f, PenDynamics.HighlighterPoint(1));
        Assert.Equal(1, PenDynamics.ShadeOpacity(0.2));
        Assert.True(PenDynamics.ShadeOpacity(1) < 0.5);
    }

    [Fact]
    public void New_boards_are_blank()
    {
        Assert.Equal(BoardBackground.Plain, new BoardDoc().Background);
    }
}
