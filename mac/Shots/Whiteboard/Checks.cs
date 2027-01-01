using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Arctolite.Core.Apps.Whiteboard;
using Arctolite.Services;
using Arctolite.UI;
using Arctolite.UI.Apps;
using Arctolite.UI.Whiteboard;
using Avalonia.Headless;
using Avalonia.Input.Raw;
using SkiaSharp;

namespace Arctolite.Checks;

/// <summary>
/// Whiteboard's checks. Boards "from Windows" are made here the way the Windows app makes them: Core's own document
/// classes and serializer settings, and ink written by WPF itself (the hex texts below and windows.isf, 400 strokes).
/// </summary>
static partial class Checks
{
    static Drive D = null!; static WhiteboardWindow B => (WhiteboardWindow)D.W; static BoardCanvas C => B.Board;
    static Point O => C.TranslatePoint(default, D.W) ?? default;
    static Point At(double x, double y) => O + new Vector(x, y);
    static string Boards => BoardStore.Dir;

    static int Main(string[] a)
    {
        if (a.Length < 2) { var one = Environment.GetEnvironmentVariable("PART"); return Drive.Parts(a, "whiteboard", one is { Length: > 0 } ? [one] : ["1", "2", "3", "4"]); }
        string[] mine = a[1] switch { "1" => ["isf", "windows", "draw", "touch", "edit", "camera", "idle"], "2" => ["save", "export", "pdf", "looks", "speed"], "3" => ["place", "handles", "together", "join", "words"], _ => ["tables", "crop", "find", "folders", "scenes", "things", "cards", "small"] };
        return Drive.Run("whiteboard", a, Program.Window, d => Sections(d, mine), Before);
    }

    static async Task Sections(Drive d, string[] mine)
    {
        D = d;
        var only = Environment.GetEnvironmentVariable("ONLY");
        foreach (var (name, run) in new (string, Func<Task>)[] { ("isf", IsfFormat), ("cards", Cards), ("windows", FromWindows), ("draw", Drawing), ("touch", TouchAndPen), ("edit", Editing), ("save", Saving), ("export", Exports), ("pdf", Pdfs), ("camera", PageCameras), ("looks", LooksAndSizes), ("speed", Speed), ("idle", Idle), ("place", Placing), ("handles", Handles), ("together", Together), ("join", Joining), ("words", WordsAndLook), ("tables", Tables), ("crop", Cropping), ("find", Finding), ("folders", Folders), ("scenes", Scenes), ("things", Things), ("small", SmallWindow) })
        {
            if (!mine.Contains(name) || only is not null && !only.Split(',').Contains(name)) continue;
            var t = Stopwatch.StartNew();
            await Home();
            try { await run(); } catch (Exception e) { d.Is(false, name + " ran to its end", e.ToString()); }
            Console.WriteLine($"     ({name}: {t.Elapsed.TotalSeconds:0.0} s)");
        }
    }

    static void Before(Drive d) { Mac.TrashStandIn = p => { var t = Path.Combine(d.Dir, "trash"); Directory.CreateDirectory(t); var to = Path.Combine(t, Path.GetFileName(p)); File.Move(p, to, true); return to; }; }

    // ───────── helpers ─────────

    static async Task Home()
    {
        for (int i = 0; i < 4 && (B.SheetLayer.IsOpen || B.MenuLayer.IsOpen); i++) await D.Key(Key.Escape);
        B.ShowGallery(); await D.Until(() => D.Named("New board") is not null); await D.Pump(60);
    }
    static async Task Blank() { await Home(); B.NewBoard(); await D.Pump(150); await Settled(); }
    static Task<bool> Settled() => D.Until(() => !C.Busy);
    static async Task Open(string path) { await B.OpenBoard(path); await D.Until(() => B.BoardPath == path); await D.Pump(150); await Settled(); }
    static async Task Saved() { await D.Pump(40); await D.Until(() => B.Saved, 20000); }
    static List<string> Files() => Directory.GetFiles(Boards, "*.arcboard").ToList();
    /// <summary>Draws a line through the points with the mouse.</summary>
    static async Task Ink(params Point[] pts)
    {
        D.W.MouseMove(At(pts[0].X, pts[0].Y)); D.W.MouseDown(At(pts[0].X, pts[0].Y), MouseButton.Left);
        for (int i = 1; i < pts.Length; i++) for (int k = 1; k <= 8; k++) { var p = pts[i - 1] + (pts[i] - pts[i - 1]) * k / 8.0; D.W.MouseMove(At(p.X, p.Y)); }
        D.W.MouseUp(At(pts[^1].X, pts[^1].Y), MouseButton.Left); await D.Pump(60);
    }
    static Point[] Wave(double x, double y, double w = 200, double h = 30) => Enumerable.Range(0, 24).Select(i => new Point(x + w * i / 23, y + h * Math.Sin(i * 0.8))).ToArray();
    static SKBitmap Shot() { using var f = D.W.CaptureRenderedFrame()!; using var m = new MemoryStream(); f.Save(m); m.Position = 0; return SKBitmap.Decode(m); }
    static int Dark(SKBitmap b, Rect r) { int n = 0; for (int y = (int)r.Y; y < r.Bottom; y++) for (int x = (int)r.X; x < r.Right; x++) { var c = b.GetPixel(x, y); if (c.Red < 110 && c.Green < 110 && c.Blue < 110) n++; } return n; }

    static readonly JsonSerializerOptions WindowsJson = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
    /// <summary>A board file as the Windows app writes it.</summary>
    static string WindowsBoard(string name, BoardDoc doc, byte[] isf, params (string Name, byte[] Data)[] images)
    {
        var path = Path.Combine(Boards, name + ".arcboard"); File.Delete(path);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        void Put(string n, byte[] b) { using var s = zip.CreateEntry(n, CompressionLevel.Fastest).Open(); s.Write(b); }
        Put("board.json", Encoding.UTF8.GetBytes(JsonSerializer.Serialize(doc, WindowsJson))); Put("strokes.isf", isf);
        foreach (var (n, b) in images) Put(n, b);
        Put("thumb.png", Png(480, 300, SKColors.SteelBlue));
        return path;
    }
    static byte[] Entry(string path, string name) { using var z = ZipFile.OpenRead(path); using var s = z.GetEntry(name)!.Open(); using var m = new MemoryStream(); s.CopyTo(m); return m.ToArray(); }
    static BoardDoc Doc(string path) => JsonSerializer.Deserialize<BoardDoc>(Entry(path, "board.json"), WindowsJson)!;
    static byte[] Png(int w, int h, SKColor c) { using var b = new SKBitmap(w, h); using (var k = new SKCanvas(b)) { k.Clear(c); using var p = new SKPaint { Color = SKColors.White, StrokeWidth = 8, IsAntialias = true }; k.DrawLine(0, 0, w, h, p); k.DrawCircle(w / 2f, h / 2f, h / 4f, p); } using var i = SKImage.FromBitmap(b); return i.Encode(SKEncodedImageFormat.Png, 90).ToArray(); }

    const string Plain = "00230306481045354635110000803F1F0911000000000000F03F0A0903827E1880874CAD40",
        Pressed = "002D0306481045354635050138110000803F1F0911000000000000F03F0A1003827E1880874CAD4082FE0523F81490",
        Layered = "004601107E2C1B6F543A0F4D9B8E2C5A7D41E9A303064810453546350503380B64110000803F1F0911000000000000F03F0A1503827E1880874CAD4082FE0523F814900336118710",
        Two = "0056021E06481045354635164810448080FC0745B9011B0200D000464F1B020077010403000138110000803F1F0911000000000000F03F0A0903827E1880874CAD4009010D010A1003827E1880874CAD4082FE0523F81490",
        Marker = "007801201A5E30CE080EE3458CDCE40BB4506F2131C7263579EE8849B93E70D92F8907ED033948144481840C509B01570900000045EE011B02007D004691041B0200A70047016506000300000000006404000B00FFFF650600030000000000110000803F1F0911000000000000F03F0A0903827E1880874CAD40";

    // ───────── the ink format ─────────

    static Task IsfFormat()
    {
        foreach (var (name, hex, n) in new[] { ("a plain stroke", Plain, 1), ("pressure", Pressed, 1), ("a layer", Layered, 1), ("two pens", Two, 2), ("a highlighter", Marker, 1) })
        {
            var (list, whole) = Isf.Read(Convert.FromHexString(hex));
            D.Is(whole && list.Count == n, $"ink from Windows is read: {name}");
            var again = Isf.Write(list.Select(s => new Isf.Item(s.Shape, s.Layer, s.Extras)).ToList());
            if (name is "a plain stroke" or "pressure" or "two pens") D.Is(Convert.ToHexString(again) == hex, $"and written the same, byte for byte: {name}");
        }
        D.Is(Isf.Read(Convert.FromHexString(Layered)).Item1[0].Layer == "ab", "a stroke's layer is kept");
        D.Is(Isf.Read(Convert.FromHexString(Marker)).Item1[0].Look.IsHighlighter, "a highlighter is one");
        var file = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "windows.isf")); var (all, ok) = Isf.Read(file);
        D.Is(ok && all.Count == 400, "400 strokes written by Windows are read", all.Count + " strokes");
        var (back, ok2) = Isf.Read(Isf.Write(all.Select(s => new Isf.Item(s.Shape, s.Layer, s.Extras)).ToList()));
        double worst = ok2 && back.Count == all.Count ? all.Zip(back).Max(p => p.First.Points.Length != p.Second.Points.Length ? 1e9 : p.First.Points.Zip(p.Second.Points).Max(q => Math.Max(Math.Abs(q.First.X - q.Second.X), Math.Abs(q.First.Y - q.Second.Y)))) : 1e9;
        D.Is(worst < 0.06, "and come back the same after a save", $"largest difference {worst:0.000} px");
        for (int seed = 0, bad = 0; seed < 300; seed++)
        {
            // Anything may be in a broken file: it must end, not fall over.
            var r = new Random(seed); var b = file[..r.Next(1, 4000)]; for (int k = 0; k < 8; k++) b[r.Next(b.Length)] = (byte)r.Next(256);
            try { Isf.Read(b); } catch (Exception e) { if (bad++ == 0) D.Is(false, "broken ink never crashes", e.GetType().Name + " seed " + seed); }
        }
        return Task.CompletedTask;
    }

    // ───────── boards from Windows ─────────

    static BoardDoc Everything()
    {
        var doc = new BoardDoc { Name = "Büro & 計画 – Q3", Background = BoardBackground.Grid };
        BoardFormat.Upgrade(doc);
        doc.Layers.Add(new BoardLayerData { Id = "ab", Name = "Notes" });
        var l = doc.Layers[0].Id;
        var a = new BoardItemData { Kind = BoardItemKind.Shape, Shape = BoardShape.Diamond, X = -300, Y = 60, W = 200, H = 130, Text = "Ready?", Color = "#30007AFF", Stroke = "#FF007AFF", LineWidth = 3, FontSize = 20, Layer = l };
        var b = new BoardItemData { Kind = BoardItemKind.Shape, Shape = BoardShape.Rounded, X = 40, Y = 70, W = 220, H = 110, Text = "Ship it", Color = "#3034C759", Stroke = "#FF34C759", LineWidth = 3, FontSize = 20, Layer = l };
        var e = new BoardItemData { Kind = BoardItemKind.Shape, Shape = BoardShape.Ellipse, X = 40, Y = 240, W = 220, H = 110, Text = "Fix it", Color = "#30FF3B30", Stroke = "#FFFF3B30", LineWidth = 3, FontSize = 20, Layer = l };
        doc.Items.Add(new BoardItemData { Kind = BoardItemKind.Connector, From = a.Id, To = b.Id, Route = ConnectorRoute.Straight, ArrowEnd = true, Text = "Yes", Color = "#FF007AFF", LineWidth = 3, FontSize = 16, Layer = l });
        doc.Items.Add(new BoardItemData { Kind = BoardItemKind.Connector, From = a.Id, To = e.Id, Route = ConnectorRoute.Elbow, ArrowEnd = true, Text = "No", Color = "#FFFF3B30", LineWidth = 3, FontSize = 16, Layer = l });
        doc.Items.AddRange([a, b, e,
            new BoardItemData { Kind = BoardItemKind.Sticky, X = -300, Y = -220, W = 200, H = 200, Text = "Zwei Zeilen\r\nvon Windows, and a longer line that has to wrap", Color = "#FFFFE066", FontSize = 20, Layer = "ab" },
            new BoardItemData { Kind = BoardItemKind.Text, X = -60, Y = -220, W = 320, H = 60, Text = "A title in text", Color = "#FFFF9500", FontSize = 32, Layer = l },
            new BoardItemData { Kind = BoardItemKind.Image, X = -60, Y = -130, W = 160, H = 120, Image = "images/pic.png", Layer = l },
            new BoardItemData { Kind = BoardItemKind.Link, X = 330, Y = -200, W = 300, H = 260, Url = "https://example.com/page", Text = "An example page", Image = "images/link.png", Layer = l }]);
        doc.Zoom = 1; doc.ViewX = 120; doc.ViewY = 40;
        return doc;
    }

    static async Task FromWindows()
    {
        var doc = Everything(); var isf = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "windows.isf")); byte[] pic = Png(640, 480, SKColors.Teal), link = Png(960, 600, SKColors.Purple);
        var path = WindowsBoard("from-windows", doc, isf, ("images/pic.png", pic), ("images/link.png", link));
        var before = File.ReadAllBytes(path);
        await Home(); D.Is(D.Sees(doc.Name), "a board from Windows is in the gallery"); await D.Pic("01-gallery");
        await Open(path);
        D.Is(C.Strokes.Count == 400 && C.Items.Count == doc.Items.Count, "it opens with everything on it", $"{C.Strokes.Count} strokes, {C.Items.Count} things");
        D.Is(D.Sees("Zwei Zeilen"), "its notes can be read"); await D.Pic("02-from-windows");
        await Home(); await Saved();
        D.Is(File.ReadAllBytes(path).AsSpan().SequenceEqual(before), "only looking at it changes nothing in the file");
        await Open(path);
        // One change on the Mac: a note is added. Everything else must stay as Windows wrote it.
        C.InsertShape(BoardShape.Rectangle); await Saved();
        var now = Doc(path);
        // (A text box is as high as its text, measured anew by whichever computer shows it.)
        JsonNode? Item(BoardItemData i) { var n = JsonNode.Parse(JsonSerializer.Serialize(i, WindowsJson))!; if (i.Kind == BoardItemKind.Text) n["H"] = 0; return n; }
        var changed = doc.Items.Where(i => now.Items.FirstOrDefault(x => x.Id == i.Id) is not { } n || !JsonNode.DeepEquals(Item(i), Item(n)) && i.Kind != BoardItemKind.Connector).ToList();
        D.Is(changed.Count == 0 && now.Items.Count == doc.Items.Count + 1, "after a save on the Mac every item is as it was", string.Join(", ", changed.Select(c => c.Kind)));
        D.Is(now.Items.Where(i => i.Kind == BoardItemKind.Connector).All(n => doc.Items.First(i => i.Id == n.Id) is var o && (o.From, o.To, o.Text, o.Route, o.ArrowEnd, o.Color) == (n.From, n.To, n.Text, n.Route, n.ArrowEnd, n.Color)), "and so are the connectors");
        D.Is(now.Name == doc.Name && now.Background == doc.Background && now.Version == BoardFormat.CurrentVersion && now.Layers.Count == 2 && now.Layers[1].Name == "Notes", "and the name, paper and layers");
        D.Is(Entry(path, "images/pic.png").AsSpan().SequenceEqual(pic) && Entry(path, "images/link.png").AsSpan().SequenceEqual(link), "and the pictures, byte for byte");
        var (w, _) = Isf.Read(isf); var (m, whole) = Isf.Read(Entry(path, "strokes.isf"));
        D.Is(whole && m.Count == 400 && w.Zip(m).All(p => p.First.Look with { Extras = [] } == (p.Second.Look with { Extras = [] }) && p.First.Points.Length == p.Second.Points.Length), "and all 400 strokes");
        using (var z = ZipFile.OpenRead(path)) D.Is(z.Entries.Select(x => x.FullName).ToHashSet().SetEquals(["board.json", "strokes.isf", "images/pic.png", "images/link.png", "thumb.png"]), "the file has the parts Windows expects");
        var order = JsonNode.Parse(Entry(path, "board.json"))!.AsObject().Select(k => k.Key).ToList(); var theirs = JsonNode.Parse(JsonSerializer.Serialize(doc, WindowsJson))!.AsObject().Select(k => k.Key).ToList();
        D.Is(order.SequenceEqual(theirs), "and board.json has the same fields");
        // A board from before layers (version 1).
        var old = new BoardDoc { Name = "Old one", Version = 1 }; old.Layers.Clear(); old.Items.Add(new BoardItemData { Kind = BoardItemKind.Sticky, X = 0, Y = 0, W = 180, H = 180, Text = "From version 1" });
        var op = WindowsBoard("old", old, Convert.FromHexString(Two)); await Open(op); D.Is(C.Strokes.Count == 2 && C.Layers.Count == 1 && D.Sees("From version 1"), "a board from before layers opens");
        // One from a newer Arctolite is never written over.
        var newer = new BoardDoc { Name = "Tomorrow", Version = BoardFormat.CurrentVersion + 5 }; newer.Layers.Add(new BoardLayerData { Id = "x", Name = "L" });
        var np = WindowsBoard("newer", newer, Convert.FromHexString(Plain)); var nb = File.ReadAllBytes(np); await Open(np); C.InsertShape(BoardShape.Ellipse); await Saved();
        D.Is(File.ReadAllBytes(np).AsSpan().SequenceEqual(nb) && B.BoardPath != np && File.Exists(B.BoardPath) && Doc(B.BoardPath!).Name == "Tomorrow (copy)", "a newer Arctolite's board stays as it is; changes go into a copy");
        // Ink that can't be read whole: the same.
        var dp = WindowsBoard("halfink", new BoardDoc { Name = "Half" }, isf[..60000]); var db = File.ReadAllBytes(dp); await Open(dp); int got = C.Strokes.Count; C.InsertShape(BoardShape.Ellipse); await Saved();
        D.Is(got > 50 && File.ReadAllBytes(dp).AsSpan().SequenceEqual(db) && B.BoardPath != dp, "a board with damaged ink shows what can be read, and is kept", got + " strokes");
    }

    // ───────── drawing ─────────

    static async Task Drawing()
    {
        await Blank();
        D.Is(!Files().Any(f => f == B.BoardPath), "a new board leaves no file before it's used");
        await Ink(Wave(150, 150)); await Settled();
        D.Is(C.Strokes.Count == 1 && C.Strokes[0].Points.Length > 20, "the mouse draws a line", $"{C.Strokes.FirstOrDefault()?.Points.Length} points");
        using (var s = Shot()) D.Is(Dark(s, new Rect(O.X + 150, O.Y + 110, 200, 80)) > 300, "and it's on screen");
        await D.Key(Key.H); await Ink(new(140, 150), new(360, 150)); await Settled();
        D.Is(C.Tool == BoardTool.Highlighter && C.Strokes[1].Look.IsHighlighter, "H is the highlighter");
        await D.Key(Key.S); await Ink(new(450, 100), new(650, 104), new(648, 230), new(452, 226), new(451, 102)); await D.Pump(100);
        D.Is(C.Items.Any(i => i.Data.Kind == BoardItemKind.Shape) || C.Strokes.Count == 3, "S makes a clean shape of a rough box", $"{C.Items.Count} items, {C.Strokes.Count} strokes");
        await D.Key(Key.N); await D.ClickAt(At(800, 180)); await D.Type("Buy paint"); await D.Key(Key.Escape);
        D.Is(C.Items.Any(i => i.Data.Kind == BoardItemKind.Sticky && i.Data.Text == "Buy paint"), "N puts a note where it's clicked, and typing goes in");
        await D.Key(Key.T); await D.ClickAt(At(200, 300)); await D.Type("Hello board"); await D.Key(Key.Escape);
        D.Is(C.Items.Any(i => i.Data.Kind == BoardItemKind.Text && i.Data.Text == "Hello board"), "T types text on the board");
        await D.Key(Key.P); await D.Pic("03-drawn");
        // Hold still at the end: a rough line becomes straight.
        int n = C.Strokes.Count, items = C.Items.Count; var rough = Enumerable.Range(0, 20).Select(i => new Point(450 + i * 14, 400 + (i % 3) * 1.5)).ToArray();
        D.W.MouseMove(At(450, 400)); D.W.MouseDown(At(450, 400), MouseButton.Left); foreach (var p in rough) D.W.MouseMove(At(p.X, p.Y)); await D.Pump(750); D.W.MouseUp(At(rough[^1].X, rough[^1].Y), MouseButton.Left); await D.Pump(100);
        D.Is(C.Strokes.Count + C.Items.Count == n + items + 1 && C.Strokes[^1].Points is var q && q.Max(a => Math.Abs((q[^1].X - q[0].X) * (a.Y - q[0].Y) - (q[^1].Y - q[0].Y) * (a.X - q[0].X)) / (q[^1].X - q[0].X)) < 0.2, "holding still snaps a rough line to a clean one");
        // The eraser: part of a stroke, then all of one.
        n = C.Strokes.Count; await D.Key(Key.E); await Ink(new(250, 90), new(250, 220)); await Settled();
        D.Is(C.Strokes.Count > n, "the eraser cuts a stroke in two", $"{n} → {C.Strokes.Count}");
        await D.Key(Key.Z, RawInputModifiers.Meta); D.Is(C.Strokes.Count == n, "⌘Z brings it back whole");
        await D.Key(Key.Z, RawInputModifiers.Meta | RawInputModifiers.Shift); D.Is(C.Strokes.Count > n, "⇧⌘Z erases it again");
        await D.Key(Key.Z, RawInputModifiers.Meta);
        // Getting around.
        await D.Key(Key.V); var (z, v) = (C.Zoom, C.Viewport); D.W.MouseWheel(At(400, 300), new Vector(1, -2)); await D.Pump(60);
        D.Is(Math.Abs(C.Viewport.OffsetX - v.OffsetX - 50) < 1.1 && Math.Abs(C.Viewport.OffsetY - v.OffsetY + 100) < 1.1, "two fingers move the board, sideways too");
        var under = C.ToWorld(new Point(400, 300)); Pinch(new Point(400, 300), 0.5); await D.Pump(60);
        D.Is(Math.Abs(C.Zoom - z * 1.5) < 0.01 && ((Vector)(C.ToWorld(new Point(400, 300)) - under)).Length < 1, "a pinch zooms at the pointer", $"{C.Zoom:0.00}");
        D.W.MouseWheel(At(400, 300), new Vector(0, -1), RawInputModifiers.Meta); await D.Pump(60); D.Is(C.Zoom < z * 1.5, "⌘ and scrolling zoom");
        await D.Key(Key.D0, RawInputModifiers.Meta); D.Is(Math.Abs(C.Zoom - 1) < 1e-6, "⌘0 is 100 %");
        await D.Key(Key.OemPlus, RawInputModifiers.Meta); D.Is(C.Zoom > 1.2, "⌘+ zooms in"); await D.Key(Key.OemMinus, RawInputModifiers.Meta); await D.Key(Key.D1, RawInputModifiers.Meta); await Settled(); await D.Pic("04-fit");
        v = C.Viewport; D.W.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, " "); await D.Drag(At(300, 300), At(380, 340)); D.W.KeyRelease(Key.Space, RawInputModifiers.None, PhysicalKey.Space, " ");
        D.Is(Math.Abs(C.Viewport.OffsetX - v.OffsetX - 80) < 1.1 && Math.Abs(C.Viewport.OffsetY - v.OffsetY - 40) < 1.1, "Space and dragging move the board");
    }

    static void Pinch(Point p, double by)
    {
        var o = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, true);
#pragma warning disable CS0618
        C.RaiseEvent(new PointerDeltaEventArgs(InputElement.PointerTouchPadGestureMagnifyEvent, C, o, D.W, At(p.X, p.Y), 0, PointerPointProperties.None, KeyModifiers.None, new Vector(by, by)));
#pragma warning restore CS0618
    }

    // ───────── touch and pen ─────────

    sealed class Pen
    {
        readonly Pointer _p = new(Pointer.GetNextFreeId(), PointerType.Pen, true); ulong _t = 1;
        static PointerPointProperties Props(PointerUpdateKind k, RawInputModifiers m, float pr, float tx) => new(m, k, 0, pr, tx, 0);
#pragma warning disable CS0618
        public void Down(Point p, float pr, float tilt = 0, RawInputModifiers m = 0) => C.RaiseEvent(new PointerPressedEventArgs(C, _p, D.W, At(p.X, p.Y), _t++, Props(PointerUpdateKind.LeftButtonPressed, RawInputModifiers.LeftMouseButton | m, pr, tilt), KeyModifiers.None));
        public void Move(Point p, float pr, float tilt = 0, RawInputModifiers m = 0) => C.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, C, _p, D.W, At(p.X, p.Y), _t++, Props(PointerUpdateKind.Other, RawInputModifiers.LeftMouseButton | m, pr, tilt), KeyModifiers.None));
        public void Up(Point p) => C.RaiseEvent(new PointerReleasedEventArgs(C, _p, D.W, At(p.X, p.Y), _t++, Props(PointerUpdateKind.LeftButtonReleased, 0, 0, 0), KeyModifiers.None, MouseButton.Left));
#pragma warning restore CS0618
    }

    static async Task TouchAndPen()
    {
        WhiteboardApp.Settings.DrawWithFinger = true; WhiteboardApp.Settings.PenAutoSwitched = false;
        await Blank();
        var f = D.W.TouchBegin(At(200, 200)); for (int i = 1; i <= 20; i++) D.W.TouchMove(f, At(200 + i * 10, 200 + i * 3)); D.W.TouchEnd(f, At(400, 260)); await D.Pump(80);
        D.Is(C.Strokes.Count == 1 && C.Strokes[0].Points.All(p => p.Pressure == 0.5f), "one finger draws, evenly wide");
        // Two fingers: move and zoom, and what the first began is gone.
        var v = C.Viewport; var a = D.W.TouchBegin(At(300, 300)); D.W.TouchMove(a, At(306, 300)); var b = D.W.TouchBegin(At(500, 300)); D.W.TouchMove(a, At(250, 320)); D.W.TouchMove(b, At(650, 320)); await D.Pump(60);
        D.Is(C.Strokes.Count == 1 && C.Viewport.Scale / v.Scale is > 1.9 and < 2.2, "two fingers zoom and draw nothing", $"{C.Strokes.Count} strokes, {C.Viewport.Scale / v.Scale:0.00}×");
        D.W.TouchEnd(a, At(250, 320)); D.W.TouchMove(b, At(700, 400)); D.W.TouchEnd(b, At(700, 400)); await D.Pump(60); D.Is(C.Strokes.Count == 1, "the second finger leaves nothing when the first is lifted");
        C.ZoomTo(1); WhiteboardApp.Settings.DrawWithFinger = false; v = C.Viewport; f = D.W.TouchBegin(At(400, 400)); for (int i = 1; i <= 10; i++) D.W.TouchMove(f, At(400 + i * 10, 400)); D.W.TouchEnd(f, At(500, 400)); await D.Pump(60);
        D.Is(C.Strokes.Count == 1 && Math.Abs(C.Viewport.OffsetX - v.OffsetX - 100) < 2, "with \"Draw with finger\" off one finger moves the board");
        WhiteboardApp.Settings.DrawWithFinger = true;
        // A pen with pressure and tilt.
        var pen = new Pen(); pen.Down(new(150, 500), 0.2f); for (int i = 1; i <= 30; i++) pen.Move(new(150 + i * 12, 500 + 20 * Math.Sin(i * .5)), 0.2f + i * 0.026f); pen.Up(new(510, 500)); await D.Pump(80);
        var s = C.Strokes[^1]; D.Is(C.Strokes.Count == 2 && s.Points[^1].Pressure > s.Points[0].Pressure + 0.3 && !s.Look.IgnorePressure, "a pen draws with its pressure", $"{s.Points[0].Pressure:0.00} → {s.Points[^1].Pressure:0.00}");
        D.Is(!WhiteboardApp.Settings.DrawWithFinger && D.Toast!.Contains("Pen found"), "a pen switches finger drawing off, once, and says so");
        var palm = D.W.TouchBegin(At(600, 550)); D.W.TouchMove(palm, At(650, 560)); D.W.TouchEnd(palm, At(650, 560)); await D.Pump(60); D.Is(C.Strokes.Count == 2, "a palm beside the pen is ignored");
        pen = new Pen(); pen.Down(new(700, 480), 0.5f, 55); for (int i = 1; i <= 30; i++) pen.Move(new(700 + i * 8, 480 + i), 0.5f, 55); pen.Up(new(940, 510)); await D.Pump(80);
        D.Is(C.Strokes.Count == 3 && C.Strokes[^1].Look.Color.A < 255, "a pen laid over shades", $"opacity {C.Strokes[^1].Look.Color.A}");
        await Settled(); await D.Pic("05-pen");
        int n = C.Strokes.Count; pen = new Pen(); pen.Down(new(300, 460), 0.5f, 0, RawInputModifiers.PenEraser); for (int i = 1; i <= 12; i++) pen.Move(new(300, 460 + i * 8), 0.5f, 0, RawInputModifiers.PenEraser); pen.Up(new(300, 556)); await D.Pump(80);
        D.Is(C.Strokes.Count > n && C.Tool == BoardTool.Pen, "the pen's other end erases", $"{n} → {C.Strokes.Count}");
        WhiteboardApp.Settings.DrawWithFinger = true;
        // Everything to click is large enough for a finger.
        var small = D.All<GlassButton>(x => !x.GetVisualAncestors().Contains(B.ToastLayer)).Where(x => x.Bounds.Width < 35.5 || x.Bounds.Height < 35.5).Select(x => $"{AutomationProperties.GetName(x)} {x.Bounds.Width:0}×{x.Bounds.Height:0}").ToList();
        D.Is(small.Count == 0, "every button is at least 36 points", string.Join(", ", small));
    }

    // ───────── selecting and changing ─────────

    static async Task Editing()
    {
        await Blank(); await D.Key(Key.P); await Ink(Wave(200, 200)); await Ink(Wave(200, 300)); await Settled();
        await D.Key(Key.V); await Ink(new(170, 150), new(430, 150), new(430, 250), new(170, 250), new(170, 152)); D.Is(C.SelectedStrokes.Count == 1, "a loop selects what's in it", C.SelectedStrokes.Count + " strokes");
        await D.Pic("06-selected"); var b = C.Strokes[0].GetBounds(); var c = C.ToScreen(b).Center;
        D.W.MouseMove(At(c.X, c.Y)); D.W.MouseDown(At(c.X, c.Y), MouseButton.Left); for (int i = 1; i <= 10; i++) { D.W.MouseMove(At(c.X + i * 30, c.Y + i * 4)); await D.Pump(20); }
        using (var s = Shot()) D.Is(Dark(s, new Rect(O.X + 510, O.Y + 190, 180, 100)) > 200 && Dark(s, new Rect(O.X + 205, O.Y + 165, 190, 70)) < 60, "dragged ink moves with the mouse and leaves its place", $"{Dark(s, new Rect(O.X + 510, O.Y + 190, 180, 100))}, {Dark(s, new Rect(O.X + 205, O.Y + 165, 190, 70))}");
        D.W.MouseUp(At(c.X + 300, c.Y + 40), MouseButton.Left); await D.Pump(80); await Settled(); var nb = C.Strokes[0].GetBounds();
        D.Is(Math.Abs(nb.X - b.X - 300) < 1 && Math.Abs(nb.Y - b.Y - 40) < 1, "and stays where it's dropped");
        using (var s = Shot()) D.Is(Dark(s, new Rect(O.X + 510, O.Y + 190, 180, 100)) > 200, "and is still on screen there");
        await D.Key(Key.Z, RawInputModifiers.Meta); await Settled(); D.Is(Math.Abs(C.Strokes[0].GetBounds().X - b.X) < 0.01, "⌘Z puts it back");
        await D.Key(Key.D, RawInputModifiers.Meta); D.Is(C.Strokes.Count == 3, "⌘D makes another"); await D.Key(Key.Back); D.Is(C.Strokes.Count == 2, "Delete takes it away");
        await D.Key(Key.A, RawInputModifiers.Meta); D.Is(C.SelectedStrokes.Count == 2, "⌘A selects all"); await D.Key(Key.C, RawInputModifiers.Meta); await D.Pump(100); await D.Key(Key.V, RawInputModifiers.Meta); await D.Pump(200); D.Is(C.Strokes.Count == 4, "⌘C and ⌘V copy ink", C.Strokes.Count + " strokes");
        // Resize from the handle.
        var r = C.SelectionBounds(); var h = C.SelectionScreenRect!.Value.BottomRight; await D.Drag(At(h.X, h.Y), At(h.X + 100, h.Y + 60)); D.Is(C.SelectionBounds().Width > r.Width * 1.15, "the round handle makes it larger", $"{r.Width:0} → {C.SelectionBounds().Width:0}");
        // From other apps.
        var clip = D.W.Clipboard!; await Avalonia.Input.Platform.ClipboardExtensions.SetTextAsync(clip, "Words from another app"); await D.Key(Key.V, RawInputModifiers.Meta); await D.Pump(150); D.Is(C.Items.Any(i => i.Data.Text == "Words from another app"), "text from another app is pasted");
        using (var m = new MemoryStream(Png(300, 200, SKColors.OrangeRed))) await Avalonia.Input.Platform.ClipboardExtensions.SetBitmapAsync(clip, new Bitmap(m)); await D.Key(Key.V, RawInputModifiers.Meta); await D.Pump(300); D.Is(C.Items.Any(i => i.Data.Kind == BoardItemKind.Image), "a picture from another app is pasted");
        // Mind map: a shape, a branch, a connector.
        await Blank(); C.InsertShape(BoardShape.Rounded); await D.Pump(80); C.AddBranch(); await D.Pump(150); D.Is(C.Items.Count(i => i.IsConnector) == 1 && C.Items.Count == 3, "a branch comes with its line"); await D.Key(Key.Escape); await D.Pic("07-branch");
        // Layers.
        await D.Click("Layers (L)"); await D.Click("Add layer"); D.Is(C.Layers.Count == 2, "a layer is added"); await Ink(Wave(300, 420)); await D.Key(Key.P); await Ink(Wave(300, 420)); await Settled(); await D.Pic("08-layers"); var top = C.ActiveLayer.Id;
        C.SetLayerHidden(top, true); await D.Pump(80); D.Is(!C.Busy, "a hidden layer's ink is out of sight"); C.SetLayerHidden(top, false); await D.Pump(80); await Settled(); using (var s = Shot()) D.Is(Dark(s, new Rect(O.X + 300, O.Y + 380, 200, 80)) > 200, "and back again");
        C.SetLayerLocked(top, true); int n = C.Strokes.Count; await Ink(Wave(300, 480)); D.Is(C.Strokes.Count == n, "nothing is drawn on a locked layer"); C.SetLayerLocked(top, false);
        // Templates.
        await Home(); await D.Click("New board"); await D.Pump(300); await D.Pic("09-templates"); await D.Key(Key.Escape);
        foreach (var t in Enum.GetValues<BoardTemplate>()) { B.NewBoard(template: t); await D.Pump(60); await Home(); } B.NewBoard(template: BoardTemplate.Kanban); await D.Pump(100); C.FitToContent(); await D.Pic("10-kanban");
        // Handwriting is read by macOS from a picture of the ink: printed letters stand in for a person's.
        await Blank(); await D.Key(Key.P); foreach (var l in Letters("HELLO", 200, 200)) await Ink(l); await D.Key(Key.A, RawInputModifiers.Meta); await C.ConvertInkToText(); await D.Pump(100);
        D.Is(C.Items.Count == 1 && C.Items[0].Data.Text.Replace(" ", "").Equals("HELLO", StringComparison.OrdinalIgnoreCase) && C.Strokes.Count == 0, "handwriting becomes text", C.Items.FirstOrDefault()?.Data.Text ?? D.Toast); await D.Key(Key.Escape); await D.Pic("11-to-text");
    }

    static IEnumerable<Point[]> Letters(string s, double x, double y)
    {
        foreach (var ch in s)
        {
            Point P(double a, double b) => new(x + a * 50, y + b * 90);
            foreach (var l in ch switch { 'H' => new[] { new[] { P(0, 0), P(0, 1) }, [P(1, 0), P(1, 1)], [P(0, .5), P(1, .5)] }, 'E' => [[P(1, 0), P(0, 0), P(0, 1), P(1, 1)], [P(0, .5), P(.8, .5)]], 'L' => [[P(0, 0), P(0, 1), P(1, 1)]], _ => [Enumerable.Range(0, 17).Select(i => P(.5 + .5 * Math.Sin(i * Math.PI / 8), .5 - .5 * Math.Cos(i * Math.PI / 8))).ToArray()] }) yield return l;
            x += 80;
        }
    }

    // ───────── saving ─────────

    static async Task Saving()
    {
        await Blank(); var path = B.BoardPath!; await D.Key(Key.P); var t = Stopwatch.StartNew(); await Ink(Wave(200, 200)); await D.Until(() => File.Exists(path), 3000);
        D.Is(File.Exists(path) && t.ElapsedMilliseconds < 1700, "a new board is on disk a moment after the first line", t.ElapsedMilliseconds + " ms");
        // Somebody who never pauses is saved all the same.
        t.Restart(); var first = File.GetLastWriteTimeUtc(path); int k = 0; while (File.GetLastWriteTimeUtc(path) == first && t.ElapsedMilliseconds < 5000) { await Ink(new(100 + k % 40 * 20, 350), new(110 + k++ % 40 * 20, 420)); }
        D.Is(t.ElapsedMilliseconds < 2200, "and is written again within a second or two while drawing goes on", t.ElapsedMilliseconds + " ms");
        await Saved(); var (ink, _) = Isf.Read(Entry(path, "strokes.isf")); D.Is(ink.Count == C.Strokes.Count, "every stroke is in it", $"{ink.Count}");
        C.PanBy(123, 45); C.ZoomBy(1.4); var (z, w) = (C.Zoom, C.ToWorld(new Point(300, 300)));
        await D.Reopen(() => { }); D.Is(D.Sees("Untitled board"), "after a restart the board is in the gallery"); await Open(path); D.Is(C.Strokes.Count == ink.Count && Math.Abs(C.Zoom - z) < 1e-6 && ((Vector)(C.ToWorld(new Point(300, 300)) - w)).Length < 2, "with its ink, and where it was looked at");
        // Closing right after a stroke keeps it.
        await D.Key(Key.P); await Ink(Wave(300, 300)); int n = C.Strokes.Count; await D.Reopen(); D.Is(Isf.Read(Entry(path, "strokes.isf")).Item1.Count == n, "closing right after a stroke keeps it");
        // The file is damaged by something else: the last good copy opens and the damaged one is set aside.
        await Open(path); await D.Key(Key.P); await Ink(Wave(300, 380)); await Saved(); await Home(); File.WriteAllBytes(path, new byte[5000]); await Open(path);
        D.Is(C.Strokes.Count > 0 && D.Toast!.Contains("damaged"), "a damaged board opens from its last good copy", D.Toast); await D.Key(Key.P); await Ink(Wave(300, 420)); await Saved();
        D.Is(Directory.GetFiles(Path.Combine(Boards, ".backup"), "*damaged*").Length == 1 && Isf.Read(Entry(path, "strokes.isf")).Item1.Count == C.Strokes.Count, "the damaged file is set aside, not thrown away");
        await Home(); var bad = Path.Combine(Boards, "bad.arcboard"); File.WriteAllText(bad, "not a board"); await Home(); D.Is(D.Sees("Damaged board"), "one without a copy is shown as damaged"); await B.OpenBoard(bad); await D.Pump(100); D.Is(D.Toast!.Contains("couldn't be opened") && File.ReadAllText(bad) == "not a board", "and left alone"); File.Delete(bad);
        // The disk refuses: it says so, keeps trying, and nothing is lost.
        await Open(path); var mode = File.GetUnixFileMode(Boards); File.SetUnixFileMode(Boards, UnixFileMode.UserRead | UnixFileMode.UserExecute); var bk = Path.Combine(Boards, ".backup"); File.SetUnixFileMode(bk, UnixFileMode.UserRead | UnixFileMode.UserExecute); File.SetUnixFileMode(path, UnixFileMode.UserRead);
        try { await D.Key(Key.P); await Ink(Wave(300, 460)); await D.Pump(1400); D.Is(D.Toast!.StartsWith("Couldn't save"), "a save that fails is told", D.Toast); } finally { File.SetUnixFileMode(Boards, mode); File.SetUnixFileMode(bk, mode); File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite); }
        await D.Until(() => B.Saved, 9000); D.Is(D.Toast == "Saved" && Isf.Read(Entry(path, "strokes.isf")).Item1.Count == C.Strokes.Count, "and made good when it can be", D.Toast);
        // A folder that may not be written beside the file (an opened board on a protected place).
        var ro = Path.Combine(D.Dir, "locked"); Directory.CreateDirectory(ro); var rp = Path.Combine(ro, "b.arcboard"); File.Copy(path, rp); File.SetUnixFileMode(ro, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try { await Open(rp); await D.Key(Key.P); await Ink(Wave(200, 500)); await Saved(); D.Is(Isf.Read(Entry(rp, "strokes.isf")).Item1.Count == C.Strokes.Count && D.Toast?.StartsWith("Couldn't") != true, "a board in a folder that takes no new files is saved in place", D.Toast); await Home(); } finally { File.SetUnixFileMode(ro, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute); }
        // Large pictures: the ink goes beside the board at once, and is found there after a crash.
        await Blank(); path = B.BoardPath!; var noise = new byte[2600 * 1800 * 4]; new Random(1).NextBytes(noise); byte[] big; unsafe { fixed (byte* p = noise) { using var i = SKImage.FromPixelCopy(new SKImageInfo(2600, 1800, SKColorType.Bgra8888, SKAlphaType.Opaque), (nint)p, 2600 * 4); big = i.Encode(SKEncodedImageFormat.Png, 100).ToArray(); } }
        C.InsertImage(big, ".png"); await Saved(); long size = new FileInfo(path).Length; var at = File.GetLastWriteTimeUtc(path); await D.Key(Key.P); await Ink(Wave(100, 100)); await D.Pump(1300); var quick = Directory.GetFiles(Path.Combine(Boards, ".backup"), "*.new");
        D.Is(size > 10_000_000 && quick.Length == 1 && File.GetLastWriteTimeUtc(path) == at && new FileInfo(quick[0]).Length < 100_000, "with large pictures only the ink is written while drawing", $"{size >> 20} MB board, {(quick.Length > 0 ? new FileInfo(quick[0]).Length >> 10 : 0)} KB");
        var crashed = await Task.Run(() => BoardStore.Load(path)); D.Is(crashed.Unsaved && crashed.Strokes.Count == 1, "and a crash right then loses nothing"); await Home(); await Saved(); D.Is(Directory.GetFiles(Path.Combine(Boards, ".backup"), "*.new").Length == 0 && Isf.Read(Entry(path, "strokes.isf")).Item1.Count == 1, "leaving writes the board whole");
        // The gallery's own menu.
        await Home(); await Open(path); B.RenameOpen("Mine"); await Saved(); await Home(); int before = Files().Count; await D.Click("Options for Mine"); await D.Pic("12-card-menu"); await D.Click("Duplicate"); await D.Until(() => Files().Count == before + 1); await D.Until(() => D.Sees("Mine copy")); D.Is(D.Sees("Mine copy"), "a board is duplicated");
        await D.Click("Options for Mine copy"); await D.Click("Rename…"); await D.Pump(200); D.All<TextBox>().Last().Text = "Other name"; await D.Click("Save"); await D.Until(() => D.Sees("Other name")); D.Is(D.Sees("Other name"), "and renamed");
        await D.Click("Options for Other name"); await D.Click("Delete…"); await D.Pump(200); D.Is(D.Sees("goes to the Trash"), "deleting asks first"); await D.Click("Delete"); await D.Until(() => Files().Count == before); D.Is(Files().Count == before && Directory.GetFiles(Path.Combine(D.Dir, "trash")).Length > 0, "and the file is in the Trash");
        var used = Files().Count; await Blank(); await Home(); await D.Pump(200); D.Is(Files().Count == used, "a new board nobody touched leaves nothing behind");
    }

    // ───────── out ─────────

    static async Task Exports()
    {
        var doc = Everything(); doc.Name = "Out: a/b"; var path = WindowsBoard("export", doc, Convert.FromHexString(Two), ("images/pic.png", Png(640, 480, SKColors.Teal)), ("images/link.png", Png(960, 600, SKColors.Purple))); await Open(path); await D.Key(Key.H); await Ink(new(100, 100), new(500, 120)); await D.Key(Key.P); await Ink(Wave(120, 110, 300)); await Settled();
        string? asked = null; string To(string n) => Path.Combine(D.Dir, "out", n); Directory.CreateDirectory(Path.Combine(D.Dir, "out"));
        async Task Do(string chip, string file, string? pages = null) { Pick.Answer = q => { asked = q; return To(file); }; await D.Key(Key.E, RawInputModifiers.Meta); await D.Pump(250); await D.Click(chip); if (pages is not null) await D.Click(pages); if (chip == "PDF" && pages is null) await D.Pic("13-export"); await D.Click("Export…"); await D.Until(() => File.Exists(To(file)) && D.Toast?.StartsWith("Exported") == true, 20000); await D.Pump(200); }
        try
        {
            await Do("PNG picture", "board.png"); using (var b = SKBitmap.Decode(To("board.png"))) D.Is(b is { Width: > 1500 }, "a PNG of the board", $"{b?.Width}×{b?.Height}");
            await Do("SVG drawing", "board.svg"); var svg = File.ReadAllText(To("board.svg")); var x = System.Xml.Linq.XDocument.Parse(svg); D.Is(x.Descendants().Count(e => e.Name.LocalName == "path") >= 6 && x.Descendants().Count(e => e.Name.LocalName == "image") == 2 && svg.Contains("Ship it"), "an SVG with ink, pictures and text");
            await Do("PDF", "board.pdf"); await Do("PDF", "pages.pdf", "3 across");
            using (var p = Pdf.Open(To("board.pdf"))) { D.Is(p is { Count: 1 }, "a PDF of one page"); p?.Render(0, 2)?.Save(Path.Combine(D.Dir, "14-export-pdf.png")); }
            using (var p = Pdf.Open(To("pages.pdf"))) D.Is(p is { Count: >= 3 }, "and one of several", p?.Count + " pages");
            D.Is(new FileInfo(To("board.pdf")).Length < 3_000_000, "the PDF is small", (new FileInfo(To("board.pdf")).Length >> 10) + " KB");
            using (var d = UglyToad.PdfPig.PdfDocument.Open(To("board.pdf"))) D.Is(d.GetPage(1).Text.Contains("Ship"), "and its text is text");
            await D.Key(Key.A, RawInputModifiers.Meta); Pick.Answer = _ => To("selection.png"); await D.Click("Share, export and print"); await D.Click("Export selection as PNG…"); await D.Until(() => File.Exists(To("selection.png"))); D.Is(File.Exists(To("selection.png")), "the selection alone as a PNG");
        }
        finally { Pick.Answer = null; }
        await D.Pump(200); using (var r = SKBitmap.Decode(To("board.png"))) using (var s = r!.Resize(new SKImageInfo(r.Width / 2, r.Height / 2), SKSamplingOptions.Default)) using (var o = File.Create(Path.Combine(D.Dir, "15-export-png.png"))) s.Encode(o, SKEncodedImageFormat.Png, 90);
    }

    static async Task Pdfs()
    {
        string P(string n) => Path.Combine(D.Dir, n); byte[] Make(int pages) { using var m = new MemoryStream(); using (var doc = SKDocument.CreatePdf(m)) { for (int i = 0; i < pages; i++) { var c = doc.BeginPage(i == 1 ? 792 : 612, i == 1 ? 612 : 792); using var p = new SKPaint { Color = SKColors.Red }; c.DrawRect(0, 0, 100, 50, p); p.Color = SKColors.Black; using var f = new SKFont(SKTypeface.Default, 60); c.DrawText("Page " + (i + 1), 120, 300, f, p); doc.EndPage(); } doc.Close(); } return m.ToArray(); }
        File.WriteAllBytes(P("three.pdf"), Make(3));
        using (var d = Pdf.Open(P("three.pdf"))!)
        {
            D.Is(d.Count == 3 && d.SizeOf(0) == new Size(612, 792) && d.SizeOf(1) == new Size(792, 612) && d.SizeOf(3) == default && d.SizeOf(-1) == default, "a PDF's pages are counted and measured");
            var b = d.Render(0, 1)!; using var m = new MemoryStream(); b.Save(m); m.Position = 0; using var k = SKBitmap.Decode(m); D.Is(b.PixelSize == new PixelSize(612, 792) && k.GetPixel(20, 20) is { Red: > 200, Green: < 80 } && k.GetPixel(500, 700) == SKColors.White, "a page is drawn the right way up, on white");
            D.Is(d.Render(0, 500)!.PixelSize is var s && (long)s.Width * s.Height <= Pdf.MaxPixels * 1.01, "a page is never larger than its limit", s.ToString()); D.Is(d.Render(9, 1) is null && d.Render(0, double.NaN) is null, "a page that isn't there is nothing");
        }
        // Turned pages, from PDFs that say so.
        foreach (var (turn, at) in new[] { (90, new Point(780, 20)), (180, new Point(600, 780)), (270, new Point(20, 600)) }) { File.WriteAllText(P("turned.pdf"), Turned(turn)); using var d = Pdf.Open(P("turned.pdf"))!; var b = d.Render(0, 1)!; using var m = new MemoryStream(); b.Save(m); m.Position = 0; using var k = SKBitmap.Decode(m); D.Is(k.Width == (turn == 180 ? 612 : 792) && k.GetPixel((int)at.X, (int)at.Y) is { Red: > 200, Green: < 80 }, $"a page turned {turn}° is turned", $"{k.Width}×{k.Height}"); }
        File.WriteAllText(P("no.pdf"), "nothing like a PDF"); File.WriteAllBytes(P("cut.pdf"), Make(3)[..700]); File.WriteAllBytes(P("empty.pdf"), []);
        D.Is(Pdf.Open(P("no.pdf")) is null && Pdf.Open(P("empty.pdf")) is null && Pdf.Open(P("missing.pdf")) is null && Pdf.Open(D.Dir) is null, "what isn't a PDF isn't opened"); using (var c = Pdf.Open(P("cut.pdf"))) { _ = c?.Render(0, 1); D.Is(true, "a cut-off PDF does no harm", c is null ? "not opened" : c.Count + " pages"); }
        var locked = P("locked.pdf"); D.Is(await Lock(P("three.pdf"), locked, "open sesame"), "(a locked PDF was made)"); using (var l = Pdf.Open(locked)!) { D.Is(l.Locked && l.Count == 0 && l.Render(0, 1) is null, "a locked PDF says so and shows nothing"); D.Is(!l.Unlock("wrong") && l.Unlock("open sesame") && l.Count == 3 && l.Render(2, 1) is not null, "and opens with its password"); }
        // Many pages, memory given back.
        GC.Collect(); long a = Process.GetCurrentProcess().WorkingSet64; using (var d = Pdf.Open(P("three.pdf"))!) for (int i = 0; i < 60; i++) d.Render(i % 3, 3)!.Dispose(); GC.Collect(); long e = Process.GetCurrentProcess().WorkingSet64; D.Is(e - a < 150_000_000, "60 pages leave no memory behind", $"{(e - a) >> 20} MB");
        await Blank(); var w = D.W; D.W.DragDrop(At(400, 300), RawDragEventType.DragEnter, Files(P("three.pdf")), DragDropEffects.Copy); D.W.DragDrop(At(400, 300), RawDragEventType.Drop, Files(P("three.pdf")), DragDropEffects.Copy); await D.Until(() => B.SheetLayer.IsOpen); await D.Pump(200); await D.Pic("16-pdf-pages"); D.All<TextBox>().First().Text = "1-2"; await D.Click("Insert"); await D.Until(() => C.Items.Count == 2, 8000); await Settled(); D.Is(C.Items.Count == 2, "a dropped PDF puts the chosen pages on the board", C.Items.Count + " pages"); await D.Pic("17-pdf-on-board");
        await Blank(); D.W.DragDrop(At(400, 300), RawDragEventType.DragEnter, Files(locked), DragDropEffects.Copy); D.W.DragDrop(At(400, 300), RawDragEventType.Drop, Files(locked), DragDropEffects.Copy); await D.Until(() => B.SheetLayer.IsOpen); await D.Pump(200); D.All<TextBox>().First().Text = "open sesame"; await D.Click("Unlock"); await D.Until(() => D.Sees("It has 3 pages")); D.Is(D.Sees("It has 3 pages"), "a locked one asks for its password"); await D.Key(Key.Escape);
        // A photo from an iPhone is made something Windows shows too.
        File.WriteAllBytes(P("photo.png"), Png(800, 600, SKColors.SeaGreen)); var heic = P("photo.heic"); using (var sips = Process.Start(new ProcessStartInfo("/usr/bin/sips", ["-s", "format", "heic", P("photo.png"), "--out", heic]) { RedirectStandardOutput = true, RedirectStandardError = true })!) await sips.WaitForExitAsync();
        await Blank(); D.W.DragDrop(At(300, 300), RawDragEventType.DragEnter, Files(heic, P("photo.png")), DragDropEffects.Copy); D.W.DragDrop(At(300, 300), RawDragEventType.Drop, Files(heic, P("photo.png")), DragDropEffects.Copy); await D.Until(() => C.Items.Count == 2, 8000); D.Is(C.Items.Count == 2 && C.Items.All(i => i.Data.Image!.EndsWith(".png")), "dropped pictures land on the board; HEIC becomes PNG");
        IDataTransfer Files(params string[] f) { var t = new DataTransfer(); foreach (var x in f) { var i = new DataTransferItem(); i.SetFile(w0.StorageProvider.TryGetFileFromPathAsync(new Uri(x)).Result!); t.Add(i); } return t; }
    }
    static Window w0 => D.W;

    static string Turned(int turn)
    {
        var o = new StringBuilder("%PDF-1.4\n"); var at = new List<int>(); void Obj(string s) { at.Add(o.Length); o.Append($"{at.Count} 0 obj\n{s}\nendobj\n"); }
        // A red mark at the top left of the page as it is before turning.
        const string draw = "1 0 0 rg 0 742 100 50 re f"; Obj("<</Type/Catalog/Pages 2 0 R>>"); Obj("<</Type/Pages/Kids[3 0 R]/Count 1>>"); Obj($"<</Type/Page/Parent 2 0 R/MediaBox[0 0 612 792]/Rotate {turn}/Contents 4 0 R>>"); Obj($"<</Length {draw.Length}>>stream\n{draw}\nendstream");
        int x = o.Length; o.Append($"xref\n0 {at.Count + 1}\n0000000000 65535 f \n"); foreach (var a in at) o.Append($"{a:0000000000} 00000 n \n"); o.Append($"trailer<</Size {at.Count + 1}/Root 1 0 R>>\nstartxref\n{x}\n%%EOF"); return o.ToString();
    }
    /// <summary>Puts a password on a PDF with macOS' own PDFKit.</summary>
    static Task<bool> Lock(string from, string to, string word) => Task.Run(() => Mac.Pool(() =>
    {
        Mac.Load("PDFKit"); nint Url(string p) => Mac.Send(Mac.C("NSURL"), Mac.S("fileURLWithPath:"), Mac.Str(p)); var d = Mac.Send(Mac.Send(Mac.C("PDFDocument"), Mac.S("alloc")), Mac.S("initWithURL:"), Url(from));
        var o = Mac.Send(Mac.C("NSMutableDictionary"), Mac.S("dictionary")); Mac.Send(o, Mac.S("setObject:forKey:"), Mac.Str(word), Mac.Str("kCGPDFContextUserPassword")); Mac.Send(o, Mac.S("setObject:forKey:"), Mac.Str(word + "!"), Mac.Str("kCGPDFContextOwnerPassword"));
        Mac.Send(d, Mac.S("writeToURL:withOptions:"), Url(to), o); return File.Exists(to);
    }));

    // ───────── looks and sizes ─────────

    /// <summary>The picture of a linked page, from a small server on this Mac.</summary>
    static async Task PageCameras()
    {
        WebPane.Library = Path.Combine(AppContext.BaseDirectory, "web", "libarctoliteweb.dylib"); var l = new System.Net.HttpListener(); int port = 48011; for (; ; port++) try { l = new(); l.Prefixes.Add($"http://127.0.0.1:{port}/"); l.Start(); break; } catch (System.Net.HttpListenerException) when (port < 48090) { }
        _ = Task.Run(async () => { while (l.IsListening) try { var c = await l.GetContextAsync(); if (c.Request.RawUrl == "/slow") { await Task.Delay(6000); } var b = System.Text.Encoding.UTF8.GetBytes("<title>Garden plan</title><body style='margin:0;background:#0a0'><h1>Beds</h1><script>alert('hi');window.open('/x')</script>"); c.Response.ContentType = "text/html; charset=utf-8"; c.Response.OutputStream.Write(b); c.Response.Close(); } catch { return; } });
        var cam = new PageCamera(); async Task<(string? Title, byte[]? Png)> Take(string u, double s) { var t = cam.Take(u, TimeSpan.FromSeconds(s)); await D.Until(() => t.IsCompleted, 12000); return t.IsCompletedSuccessfully ? t.Result : ("(not done)", null); }
        var (title, png) = await Take($"http://127.0.0.1:{port}/", 8); using (var bmp = png is null ? null : SkiaSharp.SKBitmap.Decode(png)) D.Is(title == "Garden plan" && bmp is { Width: 960 or 1920 } && Math.Abs((double)bmp.Width / bmp.Height - 1.6) < 0.01 && bmp.GetPixel(bmp.Width / 2, bmp.Height - 9).Green > 120, "a linked page gives its title and picture (its pop-ups are refused)", $"{title} {bmp?.Width}×{bmp?.Height}");
        D.Is(await Take("file:///etc/hosts", 3) is (null, null) && await Take("http://127.0.0.1:47998/", 5) is (_, null), "a file or a dead address gives none"); var w = Stopwatch.StartNew(); await Take($"http://127.0.0.1:{port}/slow", 1); D.Is(w.Elapsed.TotalSeconds < 4, "a slow page doesn't hold it up", $"{w.Elapsed.TotalSeconds:0.0} s"); l.Stop();
    }

    static async Task LooksAndSizes()
    {
        var path = WindowsBoard("looks", Everything(), Convert.FromHexString(Two), ("images/pic.png", Png(640, 480, SKColors.Teal)), ("images/link.png", Png(960, 600, SKColors.Purple))); await Open(path); await D.Key(Key.P); await Ink(Wave(200, 500, 300)); await D.Key(Key.H); await Ink(new(200, 500), new(500, 500)); await D.Key(Key.P); await D.Click("Pen (P)"); await D.Click("Minimap"); await D.Until(() => B.Minimap.HasPicture);
        foreach (var l in new[] { AppLook.Light, AppLook.Dark, AppLook.Oled })
        {
            B.SetLook(l); await D.Pump(200); await Settled(); await D.Until(() => B.Minimap.HasPicture); await D.Pic("20-board-" + l.ToString().ToLowerInvariant());
            if (l == AppLook.Oled) { using var s = Shot(); D.Is(s.GetPixel((int)O.X + 30, (int)O.Y + 620) == SKColors.Black && s.GetPixel(300, 12) == SKColors.Black, "OLED black is black, board and all", s.GetPixel((int)O.X + 30, (int)O.Y + 620).ToString()); }
        }
        D.Is(C.Strokes.Any(s => s.Look.Color == Colors.White), "black ink is white on a dark board");
        await Home(); await D.Pic("21-gallery-oled"); await Open(path); D.W.Width = 700; D.W.Height = 520; await D.Pump(200); await Settled(); await D.Pic("22-small-oled"); B.SetLook(AppLook.Light); await D.Pump(200); await D.Key(Key.A, RawInputModifiers.Meta); await D.Pic("23-small-selected"); await D.Key(Key.Escape); await D.Click("Share, export and print"); await D.Pic("24-small-menu"); await D.Key(Key.Escape);
        B.ShowSettings(); await D.Pump(300); await D.Pic("25-settings"); await D.Key(Key.Escape); await Home(); await D.Pic("26-small-gallery"); D.W.Width = 420; D.W.Height = 340; await D.Pump(200); await Open(path); await D.Pic("27-smallest"); D.W.Width = 1180; D.W.Height = 800; await D.Click("Minimap"); B.SetLook(AppLook.Light); await D.Pump(200);
        var bad = D.All<TextBlock>().Where(t => t.Text is { } s && (s.Contains("Ctrl") || s.Contains(" PC") || s.Contains("Tap "))).Select(t => t.Text).ToList(); D.Is(bad.Count == 0, "the words are a Mac's", string.Join(" | ", bad));
    }

    // ───────── speed ─────────

    static async Task Speed()
    {
        var r = new Random(7); var ink = new List<Isf.Item>(); int points = 0;
        for (int i = 0; i < 6000; i++)
        {
            double x = r.NextDouble() * 6000 - 3000, y = r.NextDouble() * 4000 - 2000; var pts = new InkPoint[60]; double a = r.NextDouble() * 6;
            for (int k = 0; k < 60; k++) { a += (r.NextDouble() - .5) * .8; x += Math.Cos(a) * 4; y += Math.Sin(a) * 4; pts[k] = new InkPoint(x, y, .3f + .4f * (float)r.NextDouble()); } points += 60;
            ink.Add(new Isf.Item(new InkShape(pts, new DrawingAttributes { Color = Color.FromRgb((byte)r.Next(200), (byte)r.Next(200), (byte)r.Next(200)), Width = 2 + r.Next(5), Height = 4, FitToCurve = true, IsHighlighter = i % 40 == 0 }), null, []));
        }
        var t = Stopwatch.StartNew(); var isf = Isf.Write(ink); Say("write the ink of 6,000 strokes", t); t.Restart(); Isf.Read(isf); Say("read it", t);
        var path = WindowsBoard("speed", new BoardDoc { Name = "6,000 strokes", Zoom = 1, ViewX = 1, ViewY = 1 }, isf); D.W.SetRenderScaling(2); t.Restart(); await B.OpenBoard(path); await D.Until(() => B.BoardPath == path); long none = InkSurface.Drawn; while (InkSurface.Drawn == none || C.Busy) await D.Pump(0); Say("open the board until all is sharp (at 2x)", t);
        await D.Pic("30-6000"); Console.WriteLine($"     {C.Strokes.Count} strokes, {points:n0} points");
        // A frame: the event, what it starts on the UI thread, and drawing the window (by the processor here; the real window uses the graphics card).
        var mouse = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, true); ulong time = 1;
#pragma warning disable CS0618
        // (Sent to the board itself: the check's own mouse draws the window with every move, which would be counted as the app's work.)
        void Move(double x, double y) => C.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, C, mouse, D.W, At(x, y), time++, new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.Other), KeyModifiers.None));
        void Down(double x, double y) => C.RaiseEvent(new PointerPressedEventArgs(C, mouse, D.W, At(x, y), time++, new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed), KeyModifiers.None));
        void Up(double x, double y) => C.RaiseEvent(new PointerReleasedEventArgs(C, mouse, D.W, At(x, y), time++, new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased), KeyModifiers.None, MouseButton.Left));
        void Wheel(double x, double y) => C.RaiseEvent(new PointerWheelEventArgs(C, mouse, D.W, At(500, 300), time++, PointerPointProperties.None, KeyModifiers.None, new Vector(x, y)));
#pragma warning restore CS0618
        C.Tool = BoardTool.Pen; await Frames("drawing", 120, i => Move(300 + i * 2, 300 + 60 * Math.Sin(i * .1)), () => Down(300, 300), () => Up(540, 300));
        C.Tool = BoardTool.Pen; await Frames("the end of one stroke of 5,000 points", 60, i => Move(300 + (5000 + i) % 300, 200 + (5000 + i) * .05), () => { Down(300, 200); for (int i = 0; i < 5000; i++) Move(300 + i % 300, 200 + i * .05); }, () => Up(320, 460)); C.Undo.Undo();
        await Settled(); await Frames("moving around", 120, i => Wheel(i < 60 ? -.4 : .4, i % 40 < 20 ? -.3 : .3));
        await Settled(); await Frames("zooming", 90, i => Pinch(new Point(500, 300), i < 45 ? .02 : -.0196));
        await Settled(); C.ZoomTo(.2); C.CenterOn(new Point(0, 0)); await Settled(); await D.Pic("31-6000-far"); await Frames("moving around, zoomed out to 20 %", 90, i => Wheel(i < 45 ? .3 : -.3, i < 45 ? .2 : -.2)); await Settled(); await Frames("drawing, zoomed out to 20 %", 90, i => Move(300 + i * 2, 300 + 40 * Math.Sin(i * .1)), () => Down(300, 300), () => Up(480, 300)); await Settled();
        C.FitToContent(); await Settled(); await D.Key(Key.A, RawInputModifiers.Meta); await D.Pump(300); var c = C.SelectionScreenRect!.Value.Center; await Frames("dragging all of it", 60, i => Move(c.X + i * 2, c.Y), () => Down(c.X, c.Y), () => { t.Restart(); Up(c.X + 120, c.Y); Say("drop all of it", t); });
        await Settled(); t.Restart(); await D.Key(Key.Z, RawInputModifiers.Meta); await Settled(); t.Restart(); var snap = C.Snapshot(path, new ThumbHolder(), true); Say("note down 6,000 strokes for a save (UI thread)", t); t.Restart(); await Task.Run(() => BoardStore.Write(snap)); Say("write them, with a new thumbnail (another thread)", t);
        D.W.SetRenderScaling(1); await D.Pump(100);
        void Say(string what, Stopwatch s) => Console.WriteLine($"     {what}: {s.Elapsed.TotalMilliseconds:0.0} ms");
    }

    static async Task Frames(string what, int n, Action<int> step, Action? start = null, Action? end = null)
    {
        start?.Invoke(); await D.Pump(20); var ui = new List<double>(); var all = new List<double>(); var gap = new List<double>(); var clock = Stopwatch.StartNew(); double last = 0;
        for (int i = 0; i < n; i++)
        {
            var t = Stopwatch.StartNew(); step(i); Dispatcher.UIThread.RunJobs(DispatcherPriority.Render); ui.Add(t.Elapsed.TotalMilliseconds); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); all.Add(t.Elapsed.TotalMilliseconds);
            double wait = 16.67 - t.Elapsed.TotalMilliseconds; if (wait > 0) await Task.Delay(TimeSpan.FromMilliseconds(wait)); else await Task.Yield(); double now = clock.Elapsed.TotalMilliseconds; gap.Add(now - last); last = now;
        }
        end?.Invoke(); ui.Sort(); all.Sort(); double P(List<double> l, double q) => l[(int)((l.Count - 1) * q)];
        Console.WriteLine($"     {what}: UI thread {P(ui, .5):0.0} ms (95 %: {P(ui, .95):0.0}, worst {ui[^1]:0.0}); with the processor drawing the window at 2x {P(all, .5):0.0} ms (95 %: {P(all, .95):0.0}, worst {all[^1]:0.0})");
        D.Is(P(ui, .95) < 5, $"{what}: the app's part of a frame leaves room for 120 a second", $"{P(ui, .95):0.0} ms");
    }

    // ───────── nothing to do, nothing done ─────────

    static async Task Idle()
    {
        await Open(Path.Combine(Boards, File.Exists(Path.Combine(Boards, "speed.arcboard")) ? "speed.arcboard" : Path.GetFileName(Files()[0]))); await D.Pump(3600); await Saved(); await Settled(); long tiles = InkSurface.Drawn; var me = Process.GetCurrentProcess(); var cpu = me.TotalProcessorTime; await Task.Delay(3000); me.Refresh(); double use = (me.TotalProcessorTime - cpu).TotalMilliseconds / 30;
        D.Is(InkSurface.Drawn == tiles && use < 1.5, "an open board that nobody touches costs nothing", $"{use:0.00}% of one core");
        await Home();
    }
}
