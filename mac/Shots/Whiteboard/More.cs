using Arctolite.Core.Apps.Whiteboard;
using Arctolite.Services;
using Arctolite.UI;
using Arctolite.UI.Apps;
using Arctolite.UI.Whiteboard;
using Avalonia.Headless;
using Avalonia.Input.Raw;
using SkiaSharp;

namespace Arctolite.Checks;

/// <summary>What came with 1.2: the shape list, handles, turning, lining up, groups, locking, lines from an edge, looks, tables, cropping, finding, folders, scenes, my things.</summary>
static partial class Checks
{
    static Point Scr(Point world) => O + (Vector)C.ToScreen(world);
    static BoardItem Last => C.Items.Last(i => !i.IsConnector);
    static async Task<BoardItem> Shape(string id, double x, double y, double w = 160, double h = 100) { C.InsertForm(id, new Point(0, 0)); var i = C.SelectedItems[0]; var p = C.ToWorld(new Point(x, y)); i.Data.X = p.X; i.Data.Y = p.Y; i.Data.W = w / C.Zoom; i.Data.H = h / C.Zoom; i.Apply(); C.ClearSelection(); await D.Pump(60); return i; }
    static Point Mid(BoardItem i) => Scr(i.Box.Center);
    static bool Near(double a, double b, double by = 1.5) => Math.Abs(a - b) <= by;
    static async Task DragTo(Point a, Point b, RawInputModifiers m = RawInputModifiers.None, int steps = 10)
    {
        D.W.MouseMove(a, m); D.W.MouseDown(a, MouseButton.Left, m); for (int i = 1; i <= steps; i++) { D.W.MouseMove(a + (b - a) * i / steps, m | RawInputModifiers.LeftMouseButton); await D.Pump(10); }
        D.W.MouseUp(b, MouseButton.Left, m); await D.Pump(120);
    }
    static async Task ClickWith(Point p, RawInputModifiers m) { D.W.MouseMove(p, m); D.W.MouseDown(p, MouseButton.Left, m); D.W.MouseUp(p, MouseButton.Left, m); await D.Pump(600); }
    static async Task Undone() { await D.Key(Key.Z, RawInputModifiers.Meta); await D.Pump(60); }
    static async Task Bar(string name) { await D.Click(name); await D.Pump(200); }

    static async Task ShapeCard() { await D.Key(Key.V); await D.Click("Shapes (S)"); await D.Click("Shapes (S)"); await D.Until(() => D.Named("Star") is not null); }

    static async Task Placing()
    {
        await Blank(); await ShapeCard(); await D.Pic("40-shape-list"); D.Is(D.Named("Draw by hand") is not null && D.Named("Speech bubble") is not null && D.Named("Arrow") is not null, "the shape tool's card lists every shape");
        await D.Click("Star"); await DragTo(At(300, 250), At(460, 400)); D.Is(C.SelectedItems is [{ Data.Form: "star" } s] && Near(s.Data.W * C.Zoom, 160, 4) && Near(s.Data.H * C.Zoom, 150, 4), "a drag draws the picked shape in that size", C.SelectedItems.FirstOrDefault()?.Data.W.ToString()); D.Is(C.Tool == BoardTool.Select, "and it's selected for the next step");
        await Undone(); D.Is(C.Items.Count == 0, "Undo takes it away"); await D.Key(Key.Z, RawInputModifiers.Meta | RawInputModifiers.Shift); D.Is(C.Items.Count == 1, "Redo brings it back");
        await D.Key(Key.S); await D.ClickAt(At(700, 300)); D.Is(C.Items.Count == 2 && Near(C.ToScreen(Last.Box.Center).X, 700, 2), "a click puts one there in a usual size");
        await ShapeCard(); await D.Click("Arrow"); await DragTo(At(200, 550), At(420, 600)); var a = C.Items.FirstOrDefault(i => i.IsConnector); D.Is(a is { Data: { From: null, To: null, ArrowEnd: true }, Route.Count: 2 } && Near(Scr(a.Route[1]).X, At(420, 0).X, 3), "an arrow can be drawn without anything at its ends"); await D.Pic("41-arrow");
        await ShapeCard(); await D.Click("Draw by hand"); D.Is(WhiteboardApp.Settings.ShapeToPlace is null, "drawing by hand is still there");
        double x = 60; foreach (var f in BoardForms.All) { await Shape(f.Id, x % 1000, 60 + Math.Floor(x / 1000) * 130, 110, 90); x += 130; } C.ClearSelection(); await D.Pic("42-all-shapes"); await Saved(); var path = B.BoardPath!; await Home(); await Open(path); D.Is(BoardForms.All.All(f => C.Items.Any(i => i.Data.Form == f.Id)) && C.Items.Any(i => i.IsConnector && i.Route.Count == 2), "all of it is there when the board is opened again");
    }

    static async Task Handles()
    {
        await Blank(); await D.Key(Key.V); var a = await Shape("box", 350, 250, 200, 120); await D.ClickAt(Mid(a)); await D.Pump(300); await D.Pic("43-handles"); D.Is(C.SelectedItems is [var one] && one == a, "a click selects");
        var b = a.Box; await DragTo(Scr(b.BottomRight), Scr(b.BottomRight) + new Vector(80, 60)); D.Is(Near((a.Data.W - b.Width) * C.Zoom, 80, 3) && Near(a.Data.X, b.X), "the corner pulls it larger; the other corner stays", $"{a.Data.W - b.Width}"); await Undone(); D.Is(Near(a.Data.W, b.Width) && Near(a.Data.H, b.Height), "in one step to undo");
        await DragTo(Scr(new Point(b.X, b.Center.Y)), Scr(new Point(b.X, b.Center.Y)) + new Vector(-50, 30)); D.Is(Near((b.X - a.Data.X) * C.Zoom, 50, 3) && Near(a.Data.H, b.Height), "a side pulls only that side"); await Undone();
        await DragTo(Scr(b.BottomRight), Scr(b.BottomRight) + new Vector(100, 10), RawInputModifiers.Shift); D.Is(Near(a.Data.W / a.Data.H, b.Width / b.Height, 0.05), "Shift keeps the proportions"); await Undone();
        var c = Mid(a); var h = Scr(b.BottomLeft) + new Vector(-24, 24); var v = h - c; await DragTo(h, c + new Vector(-v.Y, v.X)); D.Is(Near(a.Data.Turn, 90, .5) && Near(Mid(a).X, c.X), "the curved arrow turns it, catching at a quarter", $"{a.Data.Turn}");
        await DragTo(Scr(new Point(a.Box.Center.X, a.Box.Center.Y)) + new Vector(0, a.Box.Width * C.Zoom / 2), Scr(a.Box.Center) + new Vector(0, a.Box.Width * C.Zoom / 2 + 40)); D.Is(Near((a.Data.W - b.Width) * C.Zoom, 40, 4) && Near(a.Data.H, b.Height), "a turned shape is pulled in its own direction", $"{a.Data.W - b.Width}, {a.Data.H - b.Height}"); await D.Pic("44-turned"); await Undone(); await Undone(); D.Is(a.Data.Turn == 0, "and turned back with Undo");
        await D.Click("More for the selection"); await D.Click("Turn right"); D.Is(a.Data.Turn == 90, "the menu turns it too"); await D.Click("More for the selection"); await D.Click("Set straight"); D.Is(a.Data.Turn == 0, "and sets it straight");
        // Ink and shapes together
        await D.Key(Key.P); await Ink(Wave(620, 300)); await D.Key(Key.V); C.SelectAll(); await D.Pump(80); var all = C.SelectionBounds(); var pts = C.Strokes[0].Points; await DragTo(Scr(all.BottomRight), Scr(all.BottomRight) + (Scr(all.BottomRight) - Scr(all.TopLeft)) * 0.5); D.Is(Near(C.SelectionBounds().Width / all.Width, 1.5, .06), "a mixed selection grows together"); await Undone(); D.Is(Near(C.Strokes[0].Points[0].X, pts[0].X) && Near(a.Data.W, b.Width), "and back in one step");
        C.Turn(90); D.Is(a.Data.Turn == 90 && C.Strokes[0].GetBounds() is var sb && sb.Height > sb.Width, "it turns together"); await Undone(); C.ClearSelection();
        // Lines
        var g = await Shape("ellipse", 380, 520, 200, 80);
        await D.ClickAt(Mid(g)); await D.Pump(600); var from = Mid(g); D.W.MouseMove(from); D.W.MouseDown(from, MouseButton.Left); for (int i = 1; i <= 8; i++) { D.W.MouseMove(from + new Vector(-27.0 * i / 8, 0), RawInputModifiers.LeftMouseButton); await D.Pump(10); } await D.Pic("45-lined-up", 100); D.W.MouseUp(from + new Vector(-27, 0), MouseButton.Left); await D.Pump(100);
        D.Is(Near(g.Data.X, a.Data.X, .2), "a thing catches the edge of another while it's moved", $"{g.Data.X - a.Data.X}"); from = Mid(g); await D.Pump(600); await DragTo(from, from + new Vector(-4, 0), RawInputModifiers.Meta); D.Is(!Near(g.Data.X, a.Data.X, .5), "with ⌘ it moves freely", $"{g.Data.X - a.Data.X}");
        WhiteboardApp.Settings.Snap = false; await D.Pump(600); from = Mid(g); await DragTo(from, from + new Vector(3, 0)); D.Is(!Near(g.Data.X, a.Data.X, .5), "or always, when that's switched off"); WhiteboardApp.Settings.Snap = true;
        await D.Pump(600); from = Mid(g); double y = g.Data.Y; await DragTo(from, from + new Vector(150, 22), RawInputModifiers.Shift); D.Is(Near(g.Data.Y, y, .01), "Shift keeps a move straight"); int n = C.Items.Count; await D.Pump(600); from = Mid(g); await DragTo(from, from + new Vector(0, 110), RawInputModifiers.Alt); D.Is(C.Items.Count == n + 1, "Option and a drag make a copy");
        C.ClearSelection(); await D.Pump(600); await D.ClickAt(At(900, 600), times: 2); await D.Type("Hello"); await D.Key(Key.Escape); D.Is(C.Items.Any(i => i.Data is { Kind: BoardItemKind.Text, Text: "Hello" }), "two clicks on the empty board begin a text");
    }

    static async Task Together()
    {
        await Blank(); await D.Key(Key.V); var a = await Shape("box", 200, 200, 120, 80); var b = await Shape("ellipse", 420, 260, 120, 80); var c = await Shape("star", 760, 330, 100, 100);
        await D.ClickAt(Mid(a)); await ClickWith(Mid(b), RawInputModifiers.Shift); D.Is(C.SelectedItems.Count == 2, "Shift and a click select one more"); await ClickWith(Mid(c), RawInputModifiers.Shift); await D.Pic("46-three"); await D.Click("Line up"); await D.Pic("47-line-up"); await D.Click("Top edges"); D.Is(Near(a.Data.Y, b.Data.Y, .01) && Near(b.Data.Y, c.Data.Y, .01), "Line up puts them on one line");
        await D.Click("Line up"); await D.Click("Same gaps across"); D.Is(Near(b.Data.X - a.Data.X - a.Data.W, c.Data.X - b.Data.X - b.Data.W, .01), "with the same gaps"); await Undone(); await Undone(); D.Is(!Near(a.Data.Y, b.Data.Y), "Undo puts them back");
        await ClickWith(Mid(c), RawInputModifiers.Shift); D.Is(C.SelectedItems.Count == 2, "Shift and a click take one away"); await D.Key(Key.P); await Ink(Wave(230, 350, 120)); await D.Key(Key.V); C.Select(C.Strokes.ToList(), [a, b]); await D.Key(Key.G, RawInputModifiers.Meta); D.Is(a.Data.Group is not null && a.Data.Group == b.Data.Group && C.Strokes[0].Group == a.Data.Group, "⌘G groups things and ink");
        C.ClearSelection(); await D.Pump(500); await D.ClickAt(Mid(a)); D.Is(C.SelectedItems.Count == 2 && C.SelectedStrokes.Count == 1, "a click picks the whole group"); await D.Key(Key.D, RawInputModifiers.Meta); D.Is(C.SelectedItems.Count == 2 && C.SelectedItems[0].Data.Group is { } g && g != a.Data.Group && C.SelectedStrokes[0].Group == g, "a copy is a group of its own"); await Undone();
        await Saved(); var path = B.BoardPath!; await Home(); await Open(path); await D.Key(Key.V); a = C.Items.First(i => i.Data.Shape == BoardShape.Rectangle && i.Data.Form is null); await D.ClickAt(Mid(a)); D.Is(C.SelectedItems.Count == 2 && C.SelectedStrokes.Count == 1, "groups are kept in the file, the ink too"); await D.Pump(500); await D.Key(Key.G, RawInputModifiers.Meta | RawInputModifiers.Shift); C.ClearSelection(); await D.Pump(500); await D.ClickAt(Mid(a)); D.Is(C.SelectedItems.Count == 1, "Ungroup lets go");
        // Locking
        await D.Key(Key.L, RawInputModifiers.Meta); D.Is(a.Data.Locked && !C.HasSelection, "Lock holds one thing"); double x = a.Data.X; await D.Pump(500); await DragTo(Mid(a), Mid(a) + new Vector(80, 40)); D.Is(a.Data.X == x, "it can't be dragged"); C.SelectAll(); D.Is(!C.SelectedItems.Contains(a) && C.SelectedItems.Count > 0, "Select all leaves it out");
        C.ClearSelection(); await D.Pump(500); await D.ClickAt(Mid(a)); await D.Pic("48-locked"); await D.Key(Key.Delete); D.Is(C.Items.Contains(a) && D.Toast == "This is locked", "or deleted, and it says why", D.Toast); await D.Click("Unlock"); D.Is(!a.Data.Locked, "Unlock is on its bar");
    }

    static async Task Joining()
    {
        await Blank(); await D.Key(Key.V); var a = await Shape("box", 250, 250, 160, 90); var b = await Shape("diamond", 650, 330, 180, 120); await D.ClickAt(Mid(a)); await D.Pump(500);
        var dot = Scr(new Point(a.Box.Right, a.Box.Center.Y)) + new Vector(26, 0); D.W.MouseMove(dot); D.W.MouseDown(dot, MouseButton.Left); for (int i = 1; i <= 10; i++) { D.W.MouseMove(dot + (Mid(b) - dot) * i / 10, RawInputModifiers.LeftMouseButton); await D.Pump(10); } await D.Pic("49-pulling", 80); D.W.MouseUp(Mid(b), MouseButton.Left); await D.Pump(120);
        var l = C.Items.FirstOrDefault(i => i.IsConnector); D.Is(l is { Data: var d } && d.From == a.Data.Id && d.To == b.Data.Id && d.ArrowEnd, "a line pulled from an edge joins what it's dropped on"); if (l is null) return;
        await D.Pump(500); await D.ClickAt(Mid(b)); var old = l.Route[^1]; await D.Pump(500); await DragTo(Mid(b), Mid(b) + new Vector(60, 90)); D.Is(!Near(l.Route[^1].Y, old.Y), "and follows it"); await D.Pump(500); C.ClearSelection(); C.Select([], [l]); await D.Pump(80); await D.Pic("50-line");
        await DragTo(Scr(l.Route[^1]), At(900, 200)); D.Is(l.Data.To is null && l.Data.ToAt is not null && Near(Scr(l.Route[^1]).X, At(900, 0).X, 3), "its end can be pulled away"); await Undone(); D.Is(l.Data.To == b.Data.Id, "Undo joins it again"); C.ClearSelection(); await D.ClickAt(Mid(b)); C.Turn(45); D.Is(Near(((Vector)(l.Route[^1] - b.Box.Center)).Length, 0, 200) && b.Data.Turn == 45, "it stays with a turned shape");
        C.ClearSelection(); C.Select([], [b]); await D.Pump(500); await D.Key(Key.Delete); D.Is(!C.Items.Contains(l), "a line goes with the thing it's on"); await Undone(); D.Is(C.Items.Contains(l) && C.Items.Contains(b), "and comes back with it");
    }

    static async Task WordsAndLook()
    {
        await Blank(); await D.Key(Key.V); var s = await Shape("rounded", 480, 170, 260, 130); await D.ClickAt(Mid(s)); await D.Pump(500); await D.Key(Key.Enter); await D.Type("Shopping"); await D.Key(Key.Enter); await D.Type("Milk"); await D.Key(Key.Enter); await D.Type("Bread"); await D.Key(Key.Escape); D.Is(s.Data.Text == "Shopping\nMilk\nBread", "Enter types in a shape", s.Data.Text); C.Select([], [s]); await D.Pump(100);
        await D.Click("Look"); await D.Until(() => D.Named("Bold (⌘B)") is not null); await D.Pic("51-look"); double size = s.Data.FontSize; await D.Reach("Bold (⌘B)"); await D.Reach("Larger text"); await D.Reach("Checklist (click a box to tick it)"); await D.Reach("Left"); D.Is(s.Data is { Bold: true, Align: "left" } && s.Data.FontSize > size && s.Data.Text == "☐ Shopping\n☐ Milk\n☐ Bread", "the look card sets bold, size, a checklist and where words stand", s.Data.Text);
        await D.Reach("Fill: solid"); await D.Reach("Line: dashes"); await D.Reach("Thicker line"); D.Is(Skin.Parse(s.Data.Color, Colors.Transparent).A == 255 && s.Data.Dash == "dash", "and fill and outline"); await D.Pic("52-look-set"); D.Is(D.Small() == "", "every button is large enough", D.Small());
        await D.Reach("Font"); await D.Until(() => D.Sees("Serif")); await D.Click(Arctolite.UI.Whiteboard.Words.Fonts[1].Name); D.Is(s.Data.Font == Arctolite.UI.Whiteboard.Words.Fonts[1].Id, "a font can be chosen"); await D.Key(Key.Escape); await Undone(); D.Is(s.Data.Font is null, "each is a step to undo");
        C.ClearSelection(); C.Select([], [s]); await D.Pump(600); var line = Scr(s.Box.TopLeft); var before = s.Data.Text; for (double y = 14; y < 120 && s.Data.Text == before; y += 9) { await D.ClickAt(line + new Vector(22, y)); await D.Pump(550); } D.Is(s.Data.Text.Contains('☑'), "a click ticks a box", s.Data.Text); await D.Pic("53-ticked");
        var t = await Shape("ellipse", 180, 480, 200, 110); C.Select([], [s]); await D.Key(Key.C, RawInputModifiers.Meta | RawInputModifiers.Alt); C.Select([], [t]); await D.Key(Key.V, RawInputModifiers.Meta | RawInputModifiers.Alt); D.Is(t.Data.Dash == "dash" && t.Data.Bold && t.Data.Color == s.Data.Color && t.Data.Shape == BoardShape.Ellipse && t.Data.Text == "", "a look is copied to another shape, not its words"); await D.Pic("54-look-pasted");
        C.Select([], [t]); await D.Key(Key.Enter); await D.Type("One"); C.EndEdit(); C.Style(x => x.Text = BoardLists.Set(x.Text, BoardLists.Kind.Numbers)); C.Select([], [t]); await D.Pump(500); await D.Key(Key.Enter); await D.Key(Key.End); await D.Key(Key.Enter); await D.Type("Two"); await D.Key(Key.Escape); D.Is(t.Data.Text == "1. One\n2. Two", "a numbered list goes on by itself", t.Data.Text);
    }

    static async Task Tables()
    {
        await Blank(); await D.Click("Insert"); await D.Pump(200); await D.Pic("55-insert"); await D.Click("Table…"); await D.Until(() => D.Named("Add table") is not null); await D.Pic("56-table-sheet"); await D.Click("Add table"); await D.Until(() => C.SelectedTable is not null); var t = C.SelectedTable; if (t is null) { D.Is(false, "a table is put on the board"); return; }
        D.Is(t.Data is { Cols.Length: 3, Rows.Length: 3 }, "a table is put on the board"); Point Cell(int r, int c) { var (x, y) = BoardTable.Lines(t.Data, t.Box.Width, t.Box.Height); return Scr(t.Box.TopLeft + new Vector((x[c] + x[c + 1]) / 2, (y[r] + y[r + 1]) / 2)); }
        await D.Pump(500); await D.ClickAt(Cell(0, 0), times: 2); await D.Type("Fruit"); await D.Key(Key.Tab); await D.Type("Price"); await D.Key(Key.Tab); await D.Type("Shop"); await D.Key(Key.Tab); await D.Type("Apple"); await D.Pic("57-table-typing"); await D.Key(Key.Escape); var cells = BoardTable.Cells(t.Data); D.Is(cells[0][0] == "Fruit" && cells[0][1] == "Price" && cells[1][0] == "Apple", "Tab goes from cell to cell", t.Data.Text);
        await D.Pump(500); await D.ClickAt(Cell(2, 2)); await D.Pump(500); await D.ClickAt(Cell(2, 2), times: 2); await D.Type("Last"); await D.Key(Key.Tab); await D.Key(Key.Escape); D.Is(t.Data.Rows!.Length == 4, "Tab in the last one adds a row"); C.Select([], [t]); await D.Pump(80);
        await D.Click("Table"); await D.Pic("58-table-menu"); await D.Click("Add a column after"); D.Is(t.Data.Cols!.Length == 4 && BoardTable.Cells(t.Data).All(r => r.Length == 4), "the menu adds a column"); await Undone(); D.Is(t.Data.Cols!.Length == 3, "Undo takes it away"); C.Select([], [t]); await D.Click("Table"); await D.Click("First row is a heading"); await D.Pump(100);
        var (lx, _) = BoardTable.Lines(t.Data, t.Box.Width, t.Box.Height); double w = t.Data.W; var on = Scr(t.Box.TopLeft + new Vector(lx[1], t.Box.Height * .4)); await D.Pump(500); await DragTo(on, on + new Vector(50, 0)); D.Is(Near((t.Data.W - w) * C.Zoom, 50, 3), "a column's edge can be pulled", $"{t.Data.W - w}"); await D.Pic("59-table");
        int n = C.Items.Count; await Ui.Copy(D.W, "Name\tAge\nAnn\t31\nBo\t28"); C.ClearSelection(); await C.Paste(); await D.Pump(150); D.Is(C.Items.Count == n + 1 && Last.Data is { IsTable: true, Cols.Length: 2, Rows.Length: 3 } && BoardTable.Cells(Last.Data)[1][0] == "Ann", "cells from a spreadsheet are pasted as a table"); await Saved(); var p = B.BoardPath!; await Home(); await Open(p); D.Is(C.Items.Count(i => i.Data.IsTable) == 2, "tables are kept in the file");
    }

    static async Task Cropping()
    {
        await Blank(); byte[] png; using (var b = new SKBitmap(400, 200)) { using (var k = new SKCanvas(b)) { k.Clear(SKColors.Teal); using var r = new SKPaint { Color = SKColors.OrangeRed }; k.DrawRect(200, 0, 200, 200, r); } using var i = SKImage.FromBitmap(b); png = i.Encode().ToArray(); }
        var file = Path.Combine(D.Dir, "two.png"); File.WriteAllBytes(file, png); await C.InsertImageFiles([file]); await D.Until(() => C.Items.Count == 1 && !C.Busy); await D.Pump(200); var it = C.Items[0]; C.Tool = BoardTool.Select; C.Select([], [it]); await D.Pump(100); double w = it.Data.W, h = it.Data.H, right = it.Data.X + w;
        await D.Click("Crop"); await D.Until(() => D.Named("Part to keep") is not null); await D.Pump(300); var v = D.Named("Part to keep")!; var o = v.TranslatePoint(new Point(14, v.Bounds.Height / 2), D.W)!.Value; await DragTo(o, o + new Vector((v.Bounds.Width - 28) / 2, 0)); await D.Pic("60-crop"); await D.All<GlassButton>(b => b.Text == "Crop").Last().Let(b => D.Click(b)); await D.Pump(300);
        D.Is(it.Data.Crop is [> .47 and < .53, 0, 0, 0] && Near(it.Data.W, w / 2, w * .03) && Near(it.Data.X + it.Data.W, right, 1), "a picture is cut to the part that's kept", string.Join(' ', it.Data.Crop ?? [])); await D.Pic("61-cropped"); D.Is(it.ImageBytes!.SequenceEqual(png), "the picture itself is untouched");
        await Undone(); D.Is(it.Data.Crop is null && Near(it.Data.W, w), "Undo brings the rest back"); await D.Key(Key.Z, RawInputModifiers.Meta | RawInputModifiers.Shift); C.Select([], [it]); await D.Pump(80); await D.Click("Crop"); await D.Pump(200); await D.Click("Whole picture"); await D.Pump(200); D.Is(it.Data.Crop is null && Near(it.Data.W, w, 1), "so does Whole picture");
    }

    static async Task Finding()
    {
        await Blank(); await D.Key(Key.V); var a = await Shape("box", 200, 200); a.Data.Text = "Harbour plan"; a.Apply(); var b = await Shape("box", 3000, 2200); b.Data.Text = "The harbour at night"; b.Apply(); await D.Key(Key.F, RawInputModifiers.Meta); await D.Pump(150); await D.Type("HARBOUR"); D.Is(D.Sees("2 found"), "⌘F finds words on the board"); await D.Key(Key.Enter); await D.Key(Key.Enter); await D.Pic("62-find"); D.Is(D.Sees("2 of 2") && C.SelectedItems is [var x] && x == b && new Rect(C.Bounds.Size).Contains(C.ToScreen(b.Box.Center)), "Enter goes from one to the next"); await D.Key(Key.Escape); D.Is(D.Named("Close find") is null, "Esc closes it"); await Saved();
    }

    static async Task Folders()
    {
        await Home(); var search = D.All<TextBox>(t => AutomationProperties.GetName(t) == "Search boards").Single(); { await Blank(); var i = await Shape("box", 200, 200); i.Data.Text = "Harbour plan"; i.Apply(); C.StyleItems([i], _ => { }); await Saved(); await Home(); } await D.Pic("63-gallery");
        await D.Click(search); await D.Type("harbour"); await D.Pump(250); int found = Stars(); D.Is(found >= 1, "the gallery finds boards by the words on them", found.ToString()); search.Text = "zzzz"; await D.Pump(150); D.Is(D.Sees("No board has"), "and says when there's none"); search.Text = ""; await D.Pump(150); int Stars() => D.All<GlassButton>(b => AutomationProperties.GetName(b) is { } n && (n.StartsWith("Favourite: ") || n.StartsWith("Not a favourite"))).Count();
        await D.Click(D.All<GlassButton>(b => AutomationProperties.GetName(b)?.StartsWith("Favourite: ") == true).First()); await D.Click("Favourites"); await D.Pump(150); D.Is(Stars() == 1, "a star makes a favourite"); await D.Click("New folder"); await D.Until(() => B.SheetLayer.IsOpen); await D.Type("Trips"); await D.Key(Key.Enter); await D.Pump(300); D.Is(D.Sees("Nothing in this folder yet"), "a new folder is empty and says so");
        B.NewBoard(); await D.Pump(300); var made = B.BoardPath!; var s = await Shape("star", 300, 200); C.StyleItems([s], x => x.Bold = true); await Saved(); await Home(); await D.Until(() => Stars() == 1); await D.Pic("64-folder"); D.Is(Stars() == 1 && WhiteboardApp.Settings.Places.TryGetValue(Path.GetFileName(made), out var pl) && pl.Folder == "Trips", "a board made in it stays in it"); await D.Click("All boards"); await D.Pump(150); D.Is(Stars() > 1, "All boards has every one");
        await D.Click("Trips"); await D.Until(() => Stars() == 1); await D.Click("Trips"); await D.Pump(150); await D.Click("Remove folder"); await D.Pump(200); D.Is(File.Exists(made) && !WhiteboardApp.Settings.Folders.Contains("Trips") && Stars() > 1, "removing a folder keeps its boards");
    }

    static async Task Scenes()
    {
        await Blank(); await D.Key(Key.V); var a = await Shape("star", 200, 200, 200, 150); var b = await Shape("cloud", 800, 420, 220, 150); await D.Click("Scenes and presenting"); await D.Until(() => D.Sees("A scene is a part")); C.Select([], [a]); await D.Click("Add a scene"); C.Select([], [b]); await D.Click("Add a scene"); C.ClearSelection(); await D.Pic("65-scenes"); D.Is(C.Scenes.Count == 2 && D.Sees("Scene 2"), "scenes are made of what's selected"); double zoom = C.Zoom;
        await D.Click("Present"); await D.Pump(500); await D.Pic("66-present"); D.Is(B.IsFullScreen && D.Sees("1 of 2") && C.Zoom > zoom && Near(C.ToScreen(a.Box.Center).X, C.Bounds.Width / 2, 3), "presenting fills the screen with the first scene", $"{B.IsFullScreen} {C.Zoom}"); D.Is(Mac.Staying == Mac.Stay.Awake, "and the screen stays on"); B.Sight!.Pretend(true); D.Is(Mac.Staying == Mac.Stay.Nothing, "not while nobody can see it"); B.Sight!.Pretend(false); D.Is(Mac.Staying == Mac.Stay.Awake, "on again when it's back"); await D.Key(Key.Right); await D.Pump(200); D.Is(D.Sees("2 of 2") && Near(C.ToScreen(b.Box.Center).X, C.Bounds.Width / 2, 3), "→ goes on");
        await D.Key(Key.Left); D.Is(D.Sees("1 of 2"), "← goes back"); await D.ClickAt(At(500, 300)); D.Is(D.Sees("2 of 2") && !C.HasSelection, "a click goes on and changes nothing"); await D.Key(Key.L); D.W.MouseMove(At(300, 300)); D.W.MouseMove(At(420, 330)); await D.Pic("67-pointer", 40); D.Is(C.Laser, "L shows a red pointer"); await D.Pump(700); await D.Key(Key.Delete); await D.Key(Key.Escape); await D.Pump(200); D.Is(!C.Presenting && !B.IsFullScreen && Near(C.Zoom, zoom, .001) && C.Items.Count == 2, "Esc ends it, and the view is as it was"); D.Is(Mac.Staying == Mac.Stay.Nothing, "and the screen may sleep again");
        await Saved(); var p = B.BoardPath!; await Home(); await Open(p); D.Is(C.Scenes.Count == 2, "scenes are kept in the file"); await D.Click("Scenes and presenting"); await D.Click("Options for Scene 1"); await D.Click("Move down"); D.Is(C.Scenes[1].Name == "Scene 1", "and can be put in order"); await D.Click("Options for Scene 1"); await D.Click("Remove"); D.Is(C.Scenes.Count == 1, "and removed"); await Undone(); D.Is(C.Scenes.Count == 2, "with Undo");
        IReadOnlyList<string>? shared = null; ShareMenu.StandIn = x => { shared = x; return true; }; await D.Click("Close scenes"); await D.Click("Share, export and print"); await D.Click("Share as a PDF…"); await D.Until(() => shared is not null); var made = shared?[0]; D.Is(made is not null && File.Exists(made) && File.ReadAllText(made, System.Text.Encoding.Latin1).StartsWith("%PDF"), "a board is shared as a PDF"); shared = null; await D.Click("Share, export and print"); await D.Click("Share as a picture…"); await D.Until(() => shared is not null); D.Is(shared?[0].EndsWith(".png") == true && !File.Exists(made), "or as a picture, and the copy before is cleared away");
    }

    /// <summary>Files the board can't draw: cards that open them; and Cut in the menu bar.</summary>
    static async Task Cards()
    {
        var dir = Directory.CreateTempSubdirectory("arctolite-cards").FullName; string P(string n) => Path.Combine(dir, n); File.WriteAllText(P("Plan für März; 100%.docx"), "x"); File.WriteAllText(P("run.command"), "x"); File.WriteAllText(P("talk.mov"), "x"); Directory.CreateDirectory(P("Folder")); var opened = new List<(string Path, bool Show)>(); WhiteboardWindow.OpenCard = (p, s) => opened.Add((p, s));
        void Dropped(params string[] f) { foreach (var kind in new[] { Avalonia.Input.Raw.RawDragEventType.DragEnter, Avalonia.Input.Raw.RawDragEventType.Drop }) { var t = new DataTransfer(); foreach (var x in f) { var i = new DataTransferItem(); i.SetFile((Directory.Exists(x) ? (Avalonia.Platform.Storage.IStorageItem?)D.W.StorageProvider.TryGetFolderFromPathAsync(new Uri(x)).Result : D.W.StorageProvider.TryGetFileFromPathAsync(new Uri(x)).Result)!); t.Add(i); } D.W.DragDrop(At(450, 330), kind, t, DragDropEffects.Copy); } }
        await Blank(); await D.Key(Key.V); Dropped(P("Plan für März; 100%.docx")); await D.Until(() => C.Items.Count == 1); D.Is(C.Items is [{ Data: { Kind: BoardItemKind.Link, Text: "Plan für März; 100%.docx" } }] && D.Sees("DOCX file in") && D.Toast!.Contains("double-click"), "a document that can't be drawn gets a card, and it says so", D.Toast); D.Is(!FileCard.Url(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "a b.txt")).Contains(Environment.UserName) && FileCard.PathOf(C.Items[0].Data.Url!) == P("Plan für März; 100%.docx"), "its place is written without your name, and read back");
        C.ClearSelection(); await D.ClickAt(C.TranslatePoint(C.ToScreen(C.Items[0].Box.Center), D.W)!.Value, times: 2); await D.Until(() => opened.Count == 1); D.Is(opened is [{ Show: false }] && opened[0].Path == P("Plan für März; 100%.docx"), "a double-click opens the file"); await Undone(); D.Is(C.Items.Count == 0, "one undo takes it away");
        Dropped(P("run.command"), P("talk.mov"), P("Folder")); await D.Until(() => C.Items.Count == 3); C.ClearSelection(); await D.Pic("68-cards"); D.Is(C.Items.Count == 3 && C.Items.Select(i => i.Box).Aggregate((a, b) => a.Union(b)).Width > C.Items[0].Box.Width * 3, "several files: a card each, side by side, folders too"); opened.Clear(); C.Select([], [C.Items.First(i => i.Data.Text == "run.command")]); await D.Pump(150); await D.Click("Open"); await D.Until(() => opened.Count == 1); D.Is(opened is [{ Show: true }], "a program is only shown in Finder, never started");
        File.Delete(P("talk.mov")); C.Select([], [C.Items.First(i => i.Data.Text == "talk.mov")]); await D.Pump(150); opened.Clear(); await D.Click("Open"); await D.Until(() => D.Toast?.Contains("isn't there") == true); D.Is(opened.Count == 0 && D.Toast!.Contains("isn't there"), "a file that's gone: says so", D.Toast); await Saved(); var at = B.BoardPath!; await Home(); await Open(at); D.Is(C.Items.Count(i => FileCard.Is(i.Data.Url)) == 3, "kept in the board's file");
        var bar = new NativeMenu(); WhiteboardApp.FillMenus(bar); var edit = bar.Items.OfType<NativeMenuItem>().First(i => i.Header == "Edit").Menu!; var cut = edit.Items.OfType<NativeMenuItem>().FirstOrDefault(i => i.Header == "Cut"); D.Is(cut is not null, "Edit has Cut"); C.Select([], [C.Items[0]]); ((Avalonia.Controls.INativeMenuItemExporterEventsImplBridge)cut!).RaiseClicked(); await D.Pump(300); D.Is(C.Items.Count == 2, "and it cuts"); await C.Paste(); await D.Pump(200); D.Is(C.Items.Count == 3, "to paste again"); Directory.Delete(dir, true);
    }

    static async Task Things()
    {
        await Blank(); await D.Key(Key.V); var a = await Shape("heart", 300, 250); a.Data.Text = "Love"; a.Apply(); await D.Key(Key.P); await Ink(Wave(300, 420, 120)); await D.Key(Key.V); C.SelectAll(); await D.Pump(100); await D.Click("More for the selection"); await D.Pic("68-more"); await D.Reach("Keep to use again…"); await D.Until(() => B.SheetLayer.IsOpen); await D.Click("Keep"); await D.Until(() => D.Toast?.Contains("My things") == true); D.Is(D.Toast == "“Love” is under Insert › My things", "a selection is kept to use again", D.Toast); await Saved();
        await Blank(); await D.Click("Insert"); await D.Click("My things…"); await D.Until(() => D.Sees("Click one to put it")); await D.Pump(200); await D.Pic("69-my-things"); var pic = D.All<Image>(i => i.FindAncestorOfType<Border>() is not null && i.Bounds.Width > 60).LastOrDefault(); if (pic is not null) await D.Click(pic); await D.Until(() => C.Items.Count == 1); D.Is(C.Items is [{ Data: { Form: "heart", Text: "Love" } }] && C.Strokes.Count == 1 && C.HasSelection, "and put on another board, ink and all"); await Undone(); D.Is(C.Items.Count == 0 && C.Strokes.Count == 0, "in one step");
        await D.Click("Insert"); await D.Click("My things…"); await D.Until(() => D.Named("Remove Love") is not null); await D.Click("Remove Love"); await D.Pump(150); D.Is(D.Named("Remove Love") is null && Directory.GetFiles(Path.Combine(D.Dir, "trash"), "*.arcboard").Length > 0, "one can be thrown away"); await D.Key(Key.Escape);
    }

    static async Task SmallWindow()
    {
        double w = D.W.Width, h = D.W.Height; await Blank(); await D.Key(Key.V); var a = await Shape("rounded", 200, 180, 180, 100); a.Data.Text = "Small"; a.Apply(); D.W.Width = 700; D.W.Height = 520; await D.Pump(300); await D.ClickAt(Mid(a)); await D.Pump(200); await D.Pic("70-small"); var bar = D.Named("Look")!; var r = bar.TranslatePoint(default, D.W)!.Value; D.Is(r.X >= 0 && D.Named("More for the selection")!.TranslatePoint(new Point(36, 0), D.W)!.Value.X <= 700, "the selection's bar fits a small window"); await D.Click("Look"); await D.Pump(200); await D.Pic("71-small-look"); await D.Reach("See-through"); await D.Key(Key.Escape);
        await D.Click("Scenes and presenting"); await D.Pic("72-small-scenes"); await D.Click("Close scenes"); await Home(); await D.Pic("73-small-gallery"); D.W.Width = w; D.W.Height = h; await D.Pump(200);
        foreach (var look in new[] { AppLook.Oled, AppLook.Light }) { B.SetLook(look); await D.Pump(200); await D.Pic("74-gallery-" + look); await Blank(); a = await Shape("speech", 300, 200, 220, 130); a.Data.Text = "Hello"; a.Apply(); await D.ClickAt(Mid(a)); await D.Pump(500); await D.Click("Look"); await D.Pic("75-board-" + look); await D.Key(Key.Escape); await Home(); }
    }

    static Task Let<T>(this T x, Func<T, Task> f) => f(x);
}
