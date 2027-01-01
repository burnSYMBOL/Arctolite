using Arctolite.Core.Apps.Whiteboard;

namespace Arctolite.Tests;

public class WhiteboardInfiniteCanvasTests
{
    [Fact]
    public void Grid_finds_only_what_touches_the_area()
    {
        var g = new SpatialGrid<string>(100);
        g.Set("a", new BoardRect(10, 10, 20, 20));
        g.Set("b", new BoardRect(5000, 5000, 20, 20));
        g.Set("c", new BoardRect(-250, 90, 400, 30)); // spans several cells
        var hit = g.Query(new BoardRect(0, 0, 100, 100));
        Assert.Contains("a", hit);
        Assert.Contains("c", hit);
        Assert.DoesNotContain("b", hit);
        Assert.Single(g.Query(new BoardRect(4990, 4990, 50, 50)));
    }

    [Fact]
    public void Grid_moves_and_removes()
    {
        var g = new SpatialGrid<string>(100);
        g.Set("a", new BoardRect(0, 0, 10, 10));
        g.Set("a", new BoardRect(1000, 1000, 10, 10));
        Assert.Empty(g.Query(new BoardRect(0, 0, 50, 50)));
        Assert.Single(g.Query(new BoardRect(990, 990, 50, 50)));
        Assert.True(g.Remove("a"));
        Assert.Equal(0, g.Count);
        Assert.Empty(g.Query(new BoardRect(-1e6, -1e6, 2e6, 2e6)));
    }

    [Fact]
    public void Grid_handles_huge_items_and_huge_queries()
    {
        var g = new SpatialGrid<int>(10);
        g.Set(1, new BoardRect(-1e6, -1e6, 2e6, 2e6)); // would touch 4e10 cells
        for (int i = 2; i < 200; i++) g.Set(i, new BoardRect(i * 50, 0, 5, 5));
        Assert.Contains(1, g.Query(new BoardRect(123456, 0, 1, 1)));
        Assert.Equal(199, g.Query(new BoardRect(-1e9, -1e9, 2e9, 2e9)).Count);
    }

    [Fact]
    public void Culling_recalls_only_when_the_view_leaves_or_zooms_in_far()
    {
        var view = new BoardRect(0, 0, 1000, 800);
        var realized = ViewCulling.Realize(view);
        Assert.Equal(new BoardRect(-500, -400, 2000, 1600), realized);
        Assert.False(ViewCulling.NeedsRecull(new BoardRect(300, 200, 1000, 800), realized)); // small pan
        Assert.True(ViewCulling.NeedsRecull(new BoardRect(800, 0, 1000, 800), realized));  // past the margin
        Assert.True(ViewCulling.NeedsRecull(new BoardRect(400, 300, 100, 80), realized));  // zoomed in 10×
        Assert.True(ViewCulling.NeedsRecull(view, BoardRect.Empty));
    }

    [Fact]
    public void View_of_a_viewport_is_its_world_rectangle()
    {
        var vp = new BoardViewport(2, 100, 50);
        var v = ViewCulling.ViewOf(vp, 800, 600);
        Assert.Equal(-50, v.X, 6);
        Assert.Equal(-25, v.Y, 6);
        Assert.Equal(400, v.W, 6);
        Assert.Equal(300, v.H, 6);
    }

    [Fact]
    public void Zoom_reaches_far_beyond_the_old_limits()
    {
        Assert.True(BoardViewport.MinScale <= 0.02);
        Assert.True(BoardViewport.MaxScale >= 20);
        var v = BoardViewport.Identity;
        v.ZoomAt(0.05, 0, 0);
        Assert.Equal(0.05, v.Scale, 6);
    }

    [Fact]
    public void Minimap_round_trips_and_holds_content_and_view()
    {
        var content = new BoardRect(-2000, 0, 4000, 1000);
        var view = new BoardRect(3000, 3000, 800, 600);
        var m = MinimapLayout.Fit(content, view, 220, 150);
        var c0 = m.ToCard(content.X, content.Y);
        var v1 = m.ToCard(view.Right, view.Bottom);
        Assert.InRange(c0.X, 0, 220);
        Assert.InRange(c0.Y, 0, 150);
        Assert.InRange(v1.X, 0, 220);
        Assert.InRange(v1.Y, 0, 150);
        var (wx, wy) = m.ToWorld(110, 75);
        var back = m.ToCard(wx, wy);
        Assert.Equal(110, back.X, 6);
        Assert.Equal(75, back.Y, 6);
    }

    [Fact]
    public void Rect_helpers()
    {
        var a = new BoardRect(0, 0, 10, 10);
        Assert.True(a.Intersects(new BoardRect(10, 10, 5, 5)));
        Assert.False(a.Intersects(new BoardRect(11, 0, 5, 5)));
        Assert.True(BoardRect.Empty.IsEmpty);
        Assert.Equal(a, BoardRect.Empty.Union(a));
        Assert.Equal(new BoardRect(0, 0, 20, 30), a.Union(new BoardRect(15, 25, 5, 5)));
        Assert.False(a.Intersects(BoardRect.Empty));
    }
}

public class WhiteboardFormatTests
{
    static readonly System.Text.Json.JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };

    // A board.json exactly as Arctolite 3.4 wrote it (version 1, no layers).
    const string V1 = """
    {
      "Version": 1,
      "Name": "Old plan",
      "Background": "Dots",
      "Items": [
        { "Id": "a1", "Kind": "Sticky", "X": 10, "Y": 20, "W": 220, "H": 220, "Text": "hello", "Color": "#FFFFE066", "FontSize": 20, "Image": null },
        { "Id": "b2", "Kind": "Image", "X": 300, "Y": 20, "W": 100, "H": 80, "Text": "", "Color": "#FFFFE066", "FontSize": 20, "Image": "images/b2.png" }
      ],
      "ViewX": 120.5, "ViewY": 80, "Zoom": 1.5,
      "Created": "2026-01-02T10:00:00", "Modified": "2026-01-03T10:00:00"
    }
    """;

    [Fact]
    public void Version_1_boards_get_one_layer_with_everything_on_it()
    {
        var doc = System.Text.Json.JsonSerializer.Deserialize<BoardDoc>(V1, Json)!;
        Assert.Equal(1, doc.Version);
        int from = BoardFormat.Upgrade(doc);
        Assert.Equal(1, from);
        Assert.Equal(BoardFormat.CurrentVersion, doc.Version);
        var layer = Assert.Single(doc.Layers);
        Assert.Equal("Layer 1", layer.Name);
        Assert.All(doc.Items, i => Assert.Equal(layer.Id, i.Layer));
        Assert.Equal(layer.Id, doc.ActiveLayer);
        // Nothing else changes.
        Assert.Equal("Old plan", doc.Name);
        Assert.Equal(BoardBackground.Dots, doc.Background);
        Assert.Equal(1.5, doc.Zoom);
        Assert.Equal("images/b2.png", doc.Items[1].Image);
    }

    [Fact]
    public void Upgrade_is_idempotent_and_survives_a_round_trip()
    {
        var doc = System.Text.Json.JsonSerializer.Deserialize<BoardDoc>(V1, Json)!;
        BoardFormat.Upgrade(doc);
        doc.Layers.Add(new BoardLayerData { Name = "Notes", Locked = true, Hidden = true });
        doc.Items[0].Layer = doc.Layers[1].Id;
        var json = System.Text.Json.JsonSerializer.Serialize(doc, Json);
        var back = System.Text.Json.JsonSerializer.Deserialize<BoardDoc>(json, Json)!;
        Assert.Equal(BoardFormat.CurrentVersion, BoardFormat.Upgrade(back));
        Assert.Equal(2, back.Layers.Count);
        Assert.True(back.Layers[1].Locked);
        Assert.True(back.Layers[1].Hidden);
        Assert.Equal(back.Layers[1].Id, back.Items[0].Layer);
        Assert.Equal(back.Layers[0].Id, back.Items[1].Layer);
    }

    [Fact]
    public void Upgrade_repairs_broken_layers()
    {
        var doc = new BoardDoc { Version = 2 };
        doc.Layers.Add(new BoardLayerData { Id = "x", Name = "" });
        doc.Layers.Add(new BoardLayerData { Id = "x", Name = "B" });
        doc.Items.Add(new BoardItemData { Layer = "gone" });
        doc.ActiveLayer = "gone";
        BoardFormat.Upgrade(doc);
        Assert.NotEqual(doc.Layers[0].Id, doc.Layers[1].Id);
        Assert.False(string.IsNullOrWhiteSpace(doc.Layers[0].Name));
        Assert.Equal(doc.Layers[0].Id, doc.Items[0].Layer);
        Assert.Equal(doc.Layers[1].Id, doc.ActiveLayer); // the top layer
    }

    [Fact]
    public void Newer_boards_still_open()
    {
        var doc = new BoardDoc { Version = 99 };
        Assert.Equal(99, BoardFormat.Upgrade(doc));
        Assert.True(BoardFormat.IsNewer(99));
        Assert.Single(doc.Layers);
    }

    [Fact]
    public void Layers_reorder_and_name()
    {
        var a = new BoardLayerData { Name = "Layer 1" };
        var b = new BoardLayerData { Name = "Layer 2" };
        var c = new BoardLayerData { Name = "Sketch" };
        var list = new List<BoardLayerData> { a, b, c };
        Assert.Equal("Layer 3", BoardLayers.NextName(list));
        Assert.True(BoardLayers.Move(list, a.Id, +1));
        Assert.Equal(new[] { b, a, c }, list);
        Assert.False(BoardLayers.Move(list, c.Id, +1)); // already on top
        Assert.True(BoardLayers.Move(list, c.Id, -5));
        Assert.Equal(new[] { c, b, a }, list);
        Assert.Equal(c.Id, BoardLayers.Resolve(list, "nope"));
        Assert.Equal(a.Id, BoardLayers.Resolve(list, a.Id));
        var copy = BoardLayers.Copy(list);
        copy[0].Name = "changed";
        Assert.Equal("Sketch", c.Name);
    }
}

/// <summary>The recogniser on synthetic hand-drawn strokes: noise, overshoot, angles, sloppy closing.</summary>
public class WhiteboardRecognizerTests
{
    static List<(double X, double Y)> Noisy(IEnumerable<(double X, double Y)> pts, double amount, int seed)
    {
        var rng = new Random(seed);
        return pts.Select(p => (p.X + (rng.NextDouble() - 0.5) * amount, p.Y + (rng.NextDouble() - 0.5) * amount)).ToList();
    }

    static IEnumerable<(double X, double Y)> Seg((double X, double Y) a, (double X, double Y) b, int n = 24)
    {
        for (int i = 0; i < n; i++) yield return (a.X + (b.X - a.X) * i / n, a.Y + (b.Y - a.Y) * i / n);
    }

    static IEnumerable<(double X, double Y)> Poly(params (double X, double Y)[] corners)
    {
        for (int i = 0; i < corners.Length; i++) foreach (var p in Seg(corners[i], corners[(i + 1) % corners.Length])) yield return p;
        yield return corners[0];
    }

    static (double X, double Y) Rot((double X, double Y) p, double deg, (double X, double Y) c)
    {
        double t = deg * Math.PI / 180;
        return (c.X + (p.X - c.X) * Math.Cos(t) - (p.Y - c.Y) * Math.Sin(t), c.Y + (p.X - c.X) * Math.Sin(t) + (p.Y - c.Y) * Math.Cos(t));
    }

    static IEnumerable<(double X, double Y)> Loop(double cx, double cy, double rx, double ry, double turns = 1.0, int n = 90, double start = 0) =>
        Enumerable.Range(0, (int)(n * turns) + 1).Select(i => (cx + rx * Math.Cos(start + i * 2 * Math.PI / n), cy + ry * Math.Sin(start + i * 2 * Math.PI / n)));

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Rough_circle_snaps_to_a_circle(int seed)
    {
        // Ends overlap a little, like a quick hand-drawn circle.
        var r = ShapeRecognizer.Recognize(Noisy(Loop(200, 200, 100, 94, 1.06), 6, seed));
        Assert.Equal(ShapeKind.Circle, r.Kind);
        double rad = Math.Sqrt(Math.Pow(r.Outline[0].X - 200, 2) + Math.Pow(r.Outline[0].Y - 200, 2));
        Assert.InRange(rad, 88, 108);
        // Every outline point is the same distance from the centre: a perfect circle.
        var ring = r.Outline.Take(r.Outline.Count - 1).ToList();
        var cx = ring.Average(p => p.X);
        var cy = ring.Average(p => p.Y);
        var radii = ring.Select(p => Math.Sqrt(Math.Pow(p.X - cx, 2) + Math.Pow(p.Y - cy, 2))).ToList();
        Assert.True(radii.Max() - radii.Min() < 1.5);
    }

    [Fact]
    public void Wide_loop_snaps_to_an_ellipse() =>
        Assert.Equal(ShapeKind.Ellipse, ShapeRecognizer.Recognize(Noisy(Loop(0, 0, 160, 70, 0.98), 5, 4)).Kind);

    [Fact]
    public void Loop_left_a_little_open_still_counts() =>
        Assert.Equal(ShapeKind.Circle, ShapeRecognizer.Recognize(Noisy(Loop(0, 0, 80, 80, 0.93), 3, 5)).Kind);

    [Theory]
    [InlineData(25)]
    [InlineData(-30)]
    [InlineData(60)]
    public void Rectangle_drawn_at_an_angle_stays_at_that_angle(double deg)
    {
        var c = (150.0, 150.0);
        var corners = new[] { (50.0, 90.0), (250.0, 90.0), (250.0, 210.0), (50.0, 210.0) }.Select(p => Rot(p, deg, c)).ToArray();
        var r = ShapeRecognizer.Recognize(Noisy(Poly(corners), 4, (int)deg + 100));
        Assert.Equal(ShapeKind.Rectangle, r.Kind);
        Assert.Equal(5, r.Outline.Count);
        // Right angles and the drawn tilt (sides parallel to the drawn ones, ±6°).
        var o = r.Outline;
        double side = Math.Atan2(o[1].Y - o[0].Y, o[1].X - o[0].X) * 180 / Math.PI;
        double diff = ((side - deg) % 90 + 135) % 90 - 45;
        Assert.InRange(Math.Abs(diff), 0, 6);
        double dot = (o[1].X - o[0].X) * (o[2].X - o[1].X) + (o[1].Y - o[0].Y) * (o[2].Y - o[1].Y);
        Assert.True(Math.Abs(dot) < 1e-6 * 1e4);
    }

    [Fact]
    public void Almost_level_rectangle_is_straightened()
    {
        var c = (100.0, 100.0);
        var corners = new[] { (0.0, 40.0), (200.0, 40.0), (200.0, 160.0), (0.0, 160.0) }.Select(p => Rot(p, 5, c)).ToArray();
        var r = ShapeRecognizer.Recognize(Noisy(Poly(corners), 3, 9));
        Assert.Equal(ShapeKind.Rectangle, r.Kind);
        Assert.Equal(r.Outline[0].Y, r.Outline[1].Y, 6);
        Assert.Equal(r.Outline[1].X, r.Outline[2].X, 6);
    }

    [Fact]
    public void Box_with_rounded_corners_is_still_a_rectangle()
    {
        var r = ShapeRecognizer.Recognize(Noisy(Poly((12, 0), (188, 0), (200, 12), (200, 108), (188, 120), (12, 120), (0, 108), (0, 12)), 3, 8));
        Assert.Equal(ShapeKind.Rectangle, r.Kind);
    }

    [Fact]
    public void Flowchart_diamond_snaps_to_a_diamond()
    {
        var r = ShapeRecognizer.Recognize(Noisy(Poly((150, 0), (300, 80), (150, 160), (0, 80)), 4, 11));
        Assert.Equal(ShapeKind.Diamond, r.Kind);
        Assert.Equal(5, r.Outline.Count);
        Assert.Contains(r.Outline, p => Math.Abs(p.Y - r.Outline.Min(q => q.Y)) < 1e-9 && Math.Abs(p.X - 150) < 8);
    }

    [Fact]
    public void Triangle_with_overshoot_at_the_end()
    {
        var pts = Poly((100, 0), (210, 180), (-10, 180)).Concat(Seg((100, 0), (130, 50), 6));
        var r = ShapeRecognizer.Recognize(Noisy(pts, 4, 12));
        Assert.Equal(ShapeKind.Triangle, r.Kind);
    }

    [Fact]
    public void Slanted_four_sided_shape_keeps_its_corners()
    {
        // A parallelogram (a flowchart "input" box).
        var r = ShapeRecognizer.Recognize(Noisy(Poly((60, 0), (300, 0), (240, 120), (0, 120)), 3, 13));
        Assert.Equal(ShapeKind.Quadrilateral, r.Kind);
        Assert.Equal(5, r.Outline.Count);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(37)]
    [InlineData(135)]
    public void Arrows_point_where_they_were_drawn(double deg)
    {
        var o = (0.0, 0.0);
        var tip = Rot((260, 0), deg, o);
        var b1 = Rot((225, -28), deg, o);
        var b2 = Rot((225, 28), deg, o);
        var pts = Seg(o, tip, 40).Concat(Seg(tip, b1, 8)).Concat(Seg(b1, tip, 8)).Concat(Seg(tip, b2, 8)).Append(b2);
        var r = ShapeRecognizer.Recognize(Noisy(pts, 3, (int)deg + 20));
        Assert.Equal(ShapeKind.Arrow, r.Kind);
        Assert.InRange(r.Outline[1].X, tip.Item1 - 4, tip.Item1 + 4);
        Assert.InRange(r.Outline[1].Y, tip.Item2 - 4, tip.Item2 + 4);
    }

    [Fact]
    public void Shaky_line_snaps_and_near_diagonal_goes_to_45()
    {
        var r = ShapeRecognizer.Recognize(Noisy(Seg((0, 0), (200, 190), 60).Append((200, 190)), 5, 21));
        Assert.Equal(ShapeKind.Line, r.Kind);
        Assert.Equal(r.Outline[1].X - r.Outline[0].X, r.Outline[1].Y - r.Outline[0].Y, 6);
    }

    [Fact]
    public void Open_arc_and_handwriting_are_left_alone()
    {
        // A "C": an open half circle.
        Assert.Equal(ShapeKind.None, ShapeRecognizer.Recognize(Noisy(Loop(0, 0, 100, 100, 0.5, 90, Math.PI / 2), 2, 30)).Kind);
        // Joined-up handwriting ("mmm"): loops along a line.
        var writing = Enumerable.Range(0, 200).Select(i => (i * 2.0 + 14 * Math.Sin(i * 0.5), 30 * Math.Abs(Math.Sin(i * 0.25)))).ToList();
        Assert.Equal(ShapeKind.None, ShapeRecognizer.Recognize(writing).Kind);
    }
}

public class WhiteboardInkTextTests
{
    static InkWord W(string t, double x, double y, double w = 60, double h = 30) => new(t, new BoardRect(x, y, w, h));

    [Fact]
    public void Words_join_into_lines_in_reading_order()
    {
        var words = new[]
        {
            W("world", 80, 4), W("buy", 0, 52), W("hello", 0, 0, 70, 34), W("milk", 70, 50),
            W("today", 150, 48, 70, 40), // a bit taller, still the same line
        };
        Assert.Equal("hello world\nbuy milk today", InkText.Compose(words));
    }

    [Fact]
    public void Empty_and_blank_results_are_skipped()
    {
        Assert.Equal("", InkText.Compose(Array.Empty<InkWord>()));
        Assert.Equal("ok", InkText.Compose(new[] { W(" ", 0, 0), W("ok", 10, 0), new InkWord("x", BoardRect.Empty) }));
    }

    [Fact]
    public void Font_size_follows_the_writing()
    {
        Assert.Equal(62, InkText.FontSizeFor(100, 1), 6);
        Assert.Equal(31, InkText.FontSizeFor(100, 2), 6);
        Assert.Equal(4, InkText.FontSizeFor(1, 1));
    }
}

public class WhiteboardConnectorTests
{
    static readonly BoardRect A = new(0, 0, 100, 60);
    static readonly BoardRect B = new(300, 200, 100, 60);

    [Fact]
    public void Straight_runs_edge_to_edge()
    {
        var p = ConnectorGeometry.Route(A, BoardShape.Rectangle, B, BoardShape.Rectangle, ConnectorRoute.Straight);
        Assert.Equal(2, p.Count);
        // Leaves A on its outline (right or bottom side) and arrives on B's.
        Assert.True(Math.Abs(p[0].X - 100) < 1e-6 || Math.Abs(p[0].Y - 60) < 1e-6);
        Assert.True(Math.Abs(p[1].X - 300) < 1e-6 || Math.Abs(p[1].Y - 200) < 1e-6);
    }

    [Fact]
    public void Ellipse_and_diamond_edges_lie_on_their_outlines()
    {
        var r = new BoardRect(-100, -50, 200, 100);
        var e = ConnectorGeometry.Edge(r, BoardShape.Ellipse, (500, 300));
        Assert.Equal(1, e.X * e.X / 10000 + e.Y * e.Y / 2500, 6);
        var d = ConnectorGeometry.Edge(r, BoardShape.Diamond, (500, 300));
        Assert.Equal(1, Math.Abs(d.X) / 100 + Math.Abs(d.Y) / 50, 6);
        var top = ConnectorGeometry.Edge(r, BoardShape.Rectangle, (0, -1000));
        Assert.Equal((0.0, -50.0), top);
    }

    [Fact]
    public void Elbow_has_only_right_angles_and_ends_at_side_middles()
    {
        var p = ConnectorGeometry.Route(A, BoardShape.Rectangle, B, BoardShape.Rectangle, ConnectorRoute.Elbow);
        Assert.Equal((100.0, 30.0), p[0]);   // A's right side (the items are further apart across than down)
        Assert.Equal((300.0, 230.0), p[^1]); // B's left side
        for (int i = 1; i < p.Count; i++) Assert.True(p[i].X == p[i - 1].X || p[i].Y == p[i - 1].Y);
        var below = ConnectorGeometry.Route(A, BoardShape.Rectangle, new BoardRect(20, 400, 100, 60), BoardShape.Rectangle, ConnectorRoute.Elbow);
        Assert.Equal((50.0, 60.0), below[0]);
        Assert.Equal((70.0, 400.0), below[^1]);
        // Exactly level: one straight segment.
        Assert.Equal(2, ConnectorGeometry.Route(A, BoardShape.Rectangle, new BoardRect(300, 0, 100, 60), BoardShape.Rectangle, ConnectorRoute.Elbow).Count);
    }

    [Fact]
    public void Curve_starts_and_ends_on_the_sides()
    {
        var p = ConnectorGeometry.Route(A, BoardShape.Rounded, B, BoardShape.Rounded, ConnectorRoute.Curved);
        Assert.True(p.Count > 10);
        Assert.Equal(100, p[0].X, 6);
        Assert.Equal(300, p[^1].X, 6);
    }

    [Fact]
    public void Distance_middle_and_heads()
    {
        var line = new List<(double X, double Y)> { (0, 0), (100, 0), (100, 100) };
        Assert.Equal(5, ConnectorGeometry.Distance(line, 50, 5), 6);
        Assert.Equal(0, ConnectorGeometry.Distance(line, 100, 50), 6);
        Assert.Equal((100.0, 0.0), ConnectorGeometry.Middle(line));
        var (l, r) = ConnectorGeometry.Head((0, 0), (100, 0), 20);
        Assert.True(l.X < 100 && r.X < 100);
        Assert.Equal(-l.Y, r.Y, 6);
    }

    [Fact]
    public void Copies_get_new_ids_and_keep_their_connectors()
    {
        var a = new BoardItemData { Kind = BoardItemKind.Shape };
        var b = new BoardItemData { Kind = BoardItemKind.Sticky, X = 10 };
        var c = new BoardItemData { Kind = BoardItemKind.Image, Image = "images/x.png" };
        var ab = new BoardItemData { Kind = BoardItemKind.Connector, From = a.Id, To = b.Id };
        var ac = new BoardItemData { Kind = BoardItemKind.Connector, From = a.Id, To = "elsewhere" };
        var copy = BoardItemsCopy.CloneWithNewIds(new[] { a, b, c, ab, ac }, 5, 0);
        Assert.Equal(4, copy.Count); // the half-copied connector is left out
        Assert.DoesNotContain(copy, d => d.Id == a.Id || d.Id == b.Id);
        var conn = Assert.Single(copy, d => d.Kind == BoardItemKind.Connector);
        Assert.Contains(copy, d => d.Id == conn.From && d.Kind == BoardItemKind.Shape);
        Assert.Contains(copy, d => d.Id == conn.To && d.Kind == BoardItemKind.Sticky);
        Assert.Equal(15, copy.Single(d => d.Kind == BoardItemKind.Sticky).X);
        Assert.EndsWith(".png", copy.Single(d => d.Kind == BoardItemKind.Image).Image);
        Assert.NotEqual("images/x.png", copy.Single(d => d.Kind == BoardItemKind.Image).Image);
    }
}

public class WhiteboardTemplateTests
{
    [Theory]
    [InlineData(BoardTemplate.WeeklyPlanner)]
    [InlineData(BoardTemplate.Kanban)]
    [InlineData(BoardTemplate.MindMap)]
    [InlineData(BoardTemplate.Flowchart)]
    public void Layout_templates_are_whole(BoardTemplate t)
    {
        var c = BoardTemplates.Build(t, new DateTime(2026, 12, 9));
        Assert.NotEmpty(c.Items);
        var ids = c.Items.Select(i => i.Id).ToHashSet();
        Assert.Equal(c.Items.Count, ids.Count);
        foreach (var conn in c.Items.Where(i => i.Kind == BoardItemKind.Connector))
        {
            Assert.Contains(conn.From!, ids);
            Assert.Contains(conn.To!, ids);
        }
        Assert.False(BoardTemplates.Bounds(c.Items).IsEmpty);
    }

    [Fact]
    public void Paper_templates_only_set_the_background()
    {
        Assert.Equal(BoardBackground.Dots, BoardTemplates.Build(BoardTemplate.Dots, DateTime.Today).Background);
        Assert.Equal(BoardBackground.Grid, BoardTemplates.Build(BoardTemplate.Grid, DateTime.Today).Background);
        Assert.Empty(BoardTemplates.Build(BoardTemplate.Blank, DateTime.Today).Items);
        Assert.Equal(8, BoardTemplates.All.Count);
    }

    [Fact]
    public void Planner_has_seven_days_from_monday_side_by_side()
    {
        Assert.Equal(new DateTime(2026, 12, 7), BoardTemplates.WeekStart(new DateTime(2026, 12, 13))); // Sunday
        Assert.Equal(new DateTime(2026, 12, 7), BoardTemplates.WeekStart(new DateTime(2026, 12, 7)));
        var days = BoardTemplates.Build(BoardTemplate.WeeklyPlanner, new DateTime(2026, 12, 9)).Items
            .Where(i => i.Kind == BoardItemKind.Shape && i.Y == 0).OrderBy(i => i.X).ToList();
        Assert.Equal(7, days.Count);
        Assert.All(days, d => Assert.True(d.TextTop));
        for (int i = 1; i < 7; i++) Assert.True(days[i].X >= days[i - 1].X + days[i - 1].W);
        Assert.EndsWith("7", days[0].Text);
        Assert.EndsWith("13", days[6].Text);
    }

    [Fact]
    public void Mind_map_branches_all_join_the_main_idea()
    {
        var items = BoardTemplates.Build(BoardTemplate.MindMap, DateTime.Today).Items;
        var main = items[0];
        var links = items.Where(i => i.Kind == BoardItemKind.Connector).ToList();
        Assert.Equal(6, links.Count);
        Assert.All(links, l => Assert.Equal(main.Id, l.From));
        Assert.All(links, l => Assert.Equal(ConnectorRoute.Curved, l.Route));
    }
}

public class WhiteboardContentTests
{
    [Theory]
    [InlineData("", 5, new[] { 0, 1, 2, 3, 4 })]
    [InlineData("all", 3, new[] { 0, 1, 2 })]
    [InlineData("2", 5, new[] { 1 })]
    [InlineData("1-3, 5", 9, new[] { 0, 1, 2, 4 })]
    [InlineData("4–", 6, new[] { 3, 4, 5 })]
    [InlineData("3, 1-2, 3", 5, new[] { 2, 0, 1 })]
    [InlineData("2-99", 4, new[] { 1, 2, 3 })]
    public void Page_ranges(string text, int count, int[] expected) => Assert.Equal(expected, PageRange.Parse(text, count));

    [Theory]
    [InlineData("0", 5)]
    [InlineData("6", 5)]
    [InlineData("3-1", 5)]
    [InlineData("abc", 5)]
    [InlineData("1-2-3", 5)]
    public void Bad_page_ranges(string text, int count) => Assert.Null(PageRange.Parse(text, count));

    [Fact]
    public void Suggested_pages() { Assert.Equal("all", PageRange.Suggest(12)); Assert.Equal("1-10", PageRange.Suggest(40)); }

    [Theory]
    [InlineData("example.com", "https://example.com/")]
    [InlineData("  https://www.example.com/a?b=1 ", "https://www.example.com/a?b=1")]
    [InlineData("http://news.site.org/x", "http://news.site.org/x")]
    [InlineData("javascript:alert(1)", null)]
    [InlineData("file:///C:/x.txt", null)]
    [InlineData("not a url", null)]
    [InlineData("intranet", null)]
    [InlineData("", null)]
    public void Urls_are_cleaned_up(string text, string? expected) => Assert.Equal(expected, WebSnippet.NormalizeUrl(text));

    [Fact]
    public void Page_titles_and_hosts()
    {
        Assert.Equal("Hello & welcome", WebSnippet.ParseTitle("<html><head><title>\n  Hello &amp; welcome\n</title></head></html>"));
        Assert.Equal("Better title", WebSnippet.ParseTitle("<meta property=\"og:title\" content=\"Better title\"><title>Plain</title>"));
        Assert.Equal("Reversed", WebSnippet.ParseTitle("<meta content='Reversed' property='og:title'>"));
        Assert.Null(WebSnippet.ParseTitle("<html><body>no title</body></html>"));
        Assert.Null(WebSnippet.ParseTitle(null));
        Assert.Equal("example.com", WebSnippet.Host("https://www.example.com/a"));
        Assert.Equal("docs.example.org", WebSnippet.Host("https://docs.example.org"));
    }

    [Fact]
    public void One_page_export_fits_the_whole_area()
    {
        var p = ExportPaging.Make(new BoardRect(-100, 0, 3000, 1000), 1);
        Assert.True(p.Landscape);
        Assert.Single(p.Tiles);
        Assert.Equal(new BoardRect(-100, 0, 3000, 1000), p.Tiles[0]);
        Assert.False(ExportPaging.Make(new BoardRect(0, 0, 500, 2000), 1).Landscape);
    }

    [Fact]
    public void Multi_page_export_tiles_cover_the_area_without_gaps()
    {
        var area = new BoardRect(50, -20, 4000, 2600);
        var p = ExportPaging.Make(area, 3);
        Assert.Equal(3, p.Columns);
        Assert.Equal(p.Columns * p.Rows, p.Tiles.Count);
        // Tiles have the page's printable shape.
        double ratio = (p.PageH - 2 * ExportPaging.MarginPt) / (p.PageW - 2 * ExportPaging.MarginPt);
        Assert.Equal(ratio, p.Tiles[0].H / p.Tiles[0].W, 6);
        // They start at the area's corner, touch each other and cover it.
        Assert.Equal(area.X, p.Tiles[0].X, 6);
        Assert.Equal(area.Y, p.Tiles[0].Y, 6);
        Assert.Equal(p.Tiles[0].Right, p.Tiles[1].X, 6);
        var all = p.Tiles.Aggregate(BoardRect.Empty, (a, t) => a.Union(t));
        Assert.True(all.Contains(area));
        Assert.Empty(ExportPaging.Make(BoardRect.Empty, 2).Tiles);
    }

    /// <summary>A small solid-colour RGB PNG, written by hand (no imaging library in the tests).</summary>
    static byte[] Png(int w, int h, byte r, byte g, byte b)
    {
        static uint Crc(byte[] data)
        {
            uint c = 0xFFFFFFFF;
            foreach (var x in data) { c ^= x; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1; }
            return ~c;
        }
        static void Chunk(Stream s, string type, byte[] data)
        {
            var len = BitConverter.GetBytes(data.Length); Array.Reverse(len); s.Write(len);
            var td = System.Text.Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
            s.Write(td);
            var crc = BitConverter.GetBytes(Crc(td)); Array.Reverse(crc); s.Write(crc);
        }
        using var ms = new MemoryStream();
        ms.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        var ihdr = new byte[13];
        var bw = BitConverter.GetBytes(w); Array.Reverse(bw); bw.CopyTo(ihdr, 0);
        var bh = BitConverter.GetBytes(h); Array.Reverse(bh); bh.CopyTo(ihdr, 4);
        ihdr[8] = 8; ihdr[9] = 2; // 8-bit RGB
        Chunk(ms, "IHDR", ihdr);
        var raw = new MemoryStream();
        for (int y = 0; y < h; y++) { raw.WriteByte(0); for (int x = 0; x < w; x++) { raw.WriteByte(r); raw.WriteByte(g); raw.WriteByte(b); } }
        using var z = new MemoryStream();
        using (var zs = new System.IO.Compression.ZLibStream(z, System.IO.Compression.CompressionLevel.Optimal, true)) raw.WriteTo(zs);
        Chunk(ms, "IDAT", z.ToArray());
        Chunk(ms, "IEND", Array.Empty<byte>());
        return ms.ToArray();
    }

    [Fact]
    public void Pdf_has_one_page_per_picture_at_the_page_size()
    {
        var pages = new[]
        {
            new PdfPageImage(Png(40, 20, 255, 0, 0), 40, 20, ExportPaging.A4Long, ExportPaging.A4Short),
            new PdfPageImage(Png(20, 40, 0, 0, 255), 20, 40, ExportPaging.A4Short, ExportPaging.A4Long),
        };
        var pdf = BoardPdf.Build(pages);
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(pdf, 0, 4));
        using var doc = UglyToad.PdfPig.PdfDocument.Open(pdf);
        Assert.Equal(2, doc.NumberOfPages);
        var p1 = doc.GetPage(1);
        Assert.Equal(ExportPaging.A4Long, p1.Width, 0);
        Assert.Equal(ExportPaging.A4Short, p1.Height, 0);
        Assert.Single(p1.GetImages());
        Assert.Equal(ExportPaging.A4Long, doc.GetPage(2).Height, 0);
        Assert.Throws<ArgumentException>(() => BoardPdf.Build(Array.Empty<PdfPageImage>()));
    }
}
