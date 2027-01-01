using Arctolite.Core.Apps.Photos;
using Xunit;

namespace Arctolite.Tests;

public class PhotoDrawingTests
{
    static readonly Ink Arrow = new(InkKind.Arrow, 0xFF3B30, 0.01, [(0.2, 0.3), (0.6, 0.7)]), Words = new(InkKind.Text, 0xFFFFFF, 0.004, [(0.1, 0.1), (0.15, 0.1), (0.1, 0.175)], "Ünï; 50% | “ok”\nzwei 🌄");

    [Fact] public void A_drawing_is_written_and_read_back()
    {
        var back = PhotoDrawing.List(PhotoDrawing.Text([Arrow, Words, new(InkKind.Pen, 0, 0.002, [(0.5, 0.5)])])); Assert.Equal(3, back.Count); Assert.Equal(Words.Text, back[1].Text); Assert.Equal(Words.Points, back[1].Points); Assert.Equal((Arrow.Kind, Arrow.Colour, Arrow.Size), (back[0].Kind, back[0].Colour, back[0].Size));
    }
    [Theory, InlineData("x"), InlineData("arrow|FF0000|0.1|0 0|"), InlineData("box|FF0000|NaN|0 0 1 0 1 1 0 1|"), InlineData("pen|ZZ|0.1|0 0|"), InlineData("text|FF0000|0.1|0 0 1 0 0 1|%20"), InlineData("7|FF0000|0.1|0 0 1 0 0 1|a"), InlineData(";;|||;")]
    public void What_is_damaged_is_left_out(string s) => Assert.Empty(PhotoDrawing.List(s));

    [Fact] public void The_recipe_keeps_it_and_old_ones_read_as_before()
    {
        var r = EditRecipe.None with { Drawing = PhotoDrawing.Text([Arrow]) }; Assert.False(r.IsIdentity); Assert.Equal(r, EditRecipe.FromJson(r.ToJson())); Assert.DoesNotContain("Drawing", EditRecipe.None.ToJson(), StringComparison.OrdinalIgnoreCase); Assert.Null(EditRecipe.FromJson("{\"contrast\":20}")!.Drawing);
        Assert.Null(r.Style.Drawing); Assert.Equal(r.Drawing, r.WithStyle(EditRecipe.None with { Contrast = 9 }).Drawing);
    }
    [Fact] public void It_stays_on_its_place_when_the_picture_is_turned_and_cropped()
    {
        var r = (EditRecipe.None with { Crop = new(0.25, 0.1, 0.5, 0.6), Straighten = 7 }).RotateOnScreen(1).FlipHorizontalOnScreen(); var (w, h) = r.OutputSize(800, 600); var m = PhotoDrawing.ToPicture(r, 800, 600);
        foreach (var (u, v) in new[] { (0.2, 0.3), (0.9, 0.5), (0.5, 0.5) }) { var (x, y) = PhotoRepair.Source(r, 800, 600, u, v); Assert.Equal(u * w, m.A * x + m.C * y + m.E, 0.01); Assert.Equal(v * h, m.B * x + m.D * y + m.F, 0.01); }
    }
    [Fact] public void The_mouse_finds_what_is_drawn()
    {
        Assert.True(PhotoDrawing.Distance(Arrow, 0.4, 0.5, 800, 600) < 0.001); Assert.True(PhotoDrawing.Distance(Arrow, 0.2, 0.7, 800, 600) > 0.15); Assert.Equal(0, PhotoDrawing.Distance(Words, 0.2, 0.15, 800, 600)); Assert.True(PhotoDrawing.Distance(Words, 0.2, 0.6, 800, 600) > 0.1);
        var oval = new Ink(InkKind.Oval, 0, 0.002, [(0.2, 0.2), (0.6, 0.2), (0.6, 0.6), (0.2, 0.6)]); Assert.True(PhotoDrawing.Distance(oval, 0.4, 0.2, 800, 600) < 0.003); Assert.True(PhotoDrawing.Distance(oval, 0.4, 0.4, 800, 600) > 0.1); Assert.True(PhotoDrawing.Distance(oval, 0.2, 0.2, 800, 600) > 0.03);
    }
}
