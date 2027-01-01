using System.Text.Json;
using Arctolite.Core.Apps.Whiteboard;

namespace Arctolite.Tests;

public class WhiteboardThingsTests
{
    [Fact]
    public void PlainItemsAreWrittenAsBefore()
    {
        var json = JsonSerializer.Serialize(new BoardDoc { Items = { new BoardItemData { Text = "x" } } });
        foreach (var name in new[] { "Turn", "Group", "Locked", "Form", "Dash", "Fade", "Bold", "Align", "Font", "Crop", "Cols", "Rows", "FromAt", "Scenes", "IsTable" }) Assert.DoesNotContain("\"" + name + "\"", json);
        var d = new BoardItemData { Turn = 30, Group = "g", Locked = true, Form = "star", Dash = "dot", Fade = .4, Bold = true, Align = "right", Font = "mono", Crop = [.1, 0, .2, 0] };
        var back = JsonSerializer.Deserialize<BoardItemData>(JsonSerializer.Serialize(d))!;
        Assert.Equal((30, "g", true, "star", "dot", .4, true, "right", "mono", .2), (back.Turn, back.Group, back.Locked, back.Form, back.Dash, back.Fade, back.Bold, back.Align, back.Font, back.Crop![2]));
    }

    [Fact]
    public void SetTakesEverything()
    {
        foreach (var p in typeof(BoardItemData).GetProperties().Where(p => p.CanWrite && p.Name != "Id"))
        {
            var a = new BoardItemData(); var t = Nullable.GetUnderlyingType(p.PropertyType) ?? p.PropertyType;
            object v = t == typeof(string) ? "zz" : t == typeof(double) ? 7.5 : t == typeof(bool) ? !(bool)p.GetValue(a)! : t == typeof(double[]) ? new[] { 1.0 } : Enum.GetValues(t).GetValue(1)!;
            p.SetValue(a, v); var b = new BoardItemData(); b.Set(a); Assert.Equal(v, p.GetValue(b)); Assert.NotEqual(a.Id, b.Id);
        }
    }

    [Fact]
    public void FormsFillTheirBox()
    {
        foreach (var f in BoardForms.All)
        {
            var p = f.Figures[0].Points;
            Assert.True(Math.Abs(p.Min(q => q.X)) < 1e-6 && Math.Abs(p.Max(q => q.X) - 1) < 1e-6 && Math.Abs(p.Min(q => q.Y)) < 1e-6 && Math.Abs(p.Max(q => q.Y) - 1) < .011, f.Id);
            Assert.True(f.Inside.L < f.Inside.R && f.Inside.T < f.Inside.B, f.Id);
        }
        Assert.Equal(BoardForms.All.Count, BoardForms.All.Select(f => f.Id).Distinct().Count());
    }

    [Fact]
    public void LinesStopAtATurnedItem()
    {
        var d = new BoardItemData { Kind = BoardItemKind.Shape, W = 100, H = 100, Turn = 45 }; var box = new BoardRect(0, 0, 100, 100); var around = BoardTurn.Around(box, 45);
        Assert.Equal(141.42, around.W, 2);
        var end = BoardTurn.Meet((around.Right, 50), d, box); Assert.Equal(50 + 70.71, end.X, 1); Assert.Equal(50, end.Y, 6);
        d.Turn = 20; around = BoardTurn.Around(box, 20); end = BoardTurn.Meet((50, around.Y), d, box);
        Assert.Equal(50 - 50 / Math.Cos(20 * Math.PI / 180), end.Y, 3);
        var tri = new BoardItemData { Kind = BoardItemKind.Shape, Form = "triangle" }; end = BoardTurn.Meet((100, 50), tri, box); Assert.Equal(75, end.X, 3);
        Assert.Equal(-90, BoardTurn.Tidy(270)); Assert.Equal(180, BoardTurn.Tidy(-180)); Assert.Equal(0, BoardTurn.Tidy(360));
    }

    [Fact]
    public void BoxesSnapToEdgesAndEqualGaps()
    {
        var other = new BoardRect(0, 0, 100, 50);
        var (x, y, lines) = BoardSnap.Near(new BoardRect(4, 200, 60, 40), [other], 6);
        Assert.Equal(-4, x); Assert.Equal(0, y); Assert.Single(lines, l => l.Upright && l.At == 0);
        Assert.Empty(BoardSnap.Near(new BoardRect(12, 200, 60, 41), [other], 6).Lines);
        // Between two others, and after two others at the same distance.
        var a = new BoardRect(0, 0, 100, 100); var b = new BoardRect(300, 0, 100, 100);
        (x, _, lines) = BoardSnap.Near(new BoardRect(173, 30, 50, 33), [a, b], 6); Assert.Equal(2, x, 6); Assert.Equal(2, lines.Count(l => l.Gap));
        (x, _, _) = BoardSnap.Near(new BoardRect(597, 31, 51, 33), [a, b], 6); Assert.Equal(3, x, 6);
    }

    [Fact]
    public void AlignAndSpread()
    {
        BoardRect[] r = [new(0, 0, 10, 10), new(50, 5, 20, 20), new(90, 40, 30, 10)];
        Assert.Equal([0, -50, -90], BoardSnap.Arrange(r, BoardSnap.How.Left).Select(m => m.X));
        Assert.Equal([40, 25, 0], BoardSnap.Arrange(r, BoardSnap.How.Bottom).Select(m => m.Y));
        var by = BoardSnap.Arrange(r, BoardSnap.How.SpreadAcross); Assert.Equal((0, -10, 0), (by[0].X, by[1].X, by[2].X));
        Assert.All(BoardSnap.Arrange(r[..2], BoardSnap.How.SpreadDown), m => Assert.Equal((0, 0), m));
    }

    [Fact]
    public void TablesKeepTheirCells()
    {
        var t = BoardTable.Make([["Name", "Age"], ["Kim", "30\nyears"]], 100, 40, 20);
        Assert.True(t.IsTable); Assert.Equal("30\nyears", BoardTable.Cells(t)[1][1]); Assert.Equal(2, t.Text.Split('\n').Length);
        Assert.True(BoardTable.Change(t, row: false, 1, add: true)); Assert.Equal(300, t.W); Assert.Equal(["Kim", "", "30\nyears"], BoardTable.Cells(t)[1]);
        Assert.True(BoardTable.Change(t, row: true, 0, add: false)); Assert.Equal(40, t.H); Assert.False(BoardTable.Change(t, row: true, 0, add: false));
        BoardTable.Resize(t, false, 0, 50, 20); var (x, _) = BoardTable.Lines(t, t.W, t.H); Assert.Equal([0, 150, 250, 350], x.Select(v => Math.Round(v)));
        Assert.Null(BoardTable.FromText("just words\nand more")); Assert.Equal(2, BoardTable.FromText("a\tb\nc\td\n")!.Count);
    }

    [Fact]
    public void ListsGoOnAndTick()
    {
        Assert.Equal("• a\n• b", BoardLists.Set("a\nb", BoardLists.Kind.Dots)); Assert.Equal("1. a\n2. b", BoardLists.Set("• a\n• b", BoardLists.Kind.Numbers)); Assert.Equal("a\nb", BoardLists.Set("1. a\n2. b", BoardLists.Kind.None));
        Assert.Equal(("• a\n• ", 6), BoardLists.Next("• a", 3)); Assert.Equal(("• a\n", 4), BoardLists.Next("• a\n• ", 6));
        Assert.Equal(("1. a\n2. \n3. b", 8), BoardLists.Next("1. a\n2. b", 4)); Assert.Null(BoardLists.Next("plain", 3));
        Assert.Equal("☐ a\n☑ b", BoardLists.Tick("☐ a\n☐ b", 5)); Assert.Equal("☐ a", BoardLists.Tick("☑ a", 0)); Assert.Null(BoardLists.Tick("a", 0));
        Assert.Equal(BoardLists.Kind.Boxes, BoardLists.Of("☐ a\n\n☑ b")); Assert.Equal(BoardLists.Kind.None, BoardLists.Of("• a\nb"));
    }

    [Fact]
    public void CopiesOfGroupsAndLooseLines()
    {
        var a = new BoardItemData { Group = "g" }; var b = new BoardItemData { Group = "g" }; var line = new BoardItemData { Kind = BoardItemKind.Connector, From = a.Id, ToAt = [5, 6] };
        var c = BoardItemsCopy.CloneWithNewIds([a, b, line], 10, 20);
        Assert.Equal(3, c.Count); Assert.Equal(c[0].Group, c[1].Group); Assert.NotEqual("g", c[0].Group); Assert.Equal([15.0, 26.0], c[2].ToAt!); Assert.Equal(c[0].Id, c[2].From);
    }
}
