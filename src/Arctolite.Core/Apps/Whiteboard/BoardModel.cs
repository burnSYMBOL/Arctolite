namespace Arctolite.Core.Apps.Whiteboard;

/// <summary>A board's background pattern.</summary>
public enum BoardBackground { Plain, Dots, Grid, Lines }

/// <summary>
/// What a board item is: a sticky note, a free text box, a picture, a shape with text (flowcharts, mind maps,
/// planner columns), a connector between two items, or a link card (a web page's title, address and picture).
/// </summary>
public enum BoardItemKind { Sticky, Text, Image, Shape, Connector, Link }

/// <summary>A shape item's outline.</summary>
public enum BoardShape { Rectangle, Rounded, Ellipse, Diamond }

/// <summary>How a connector runs between its two items.</summary>
public enum ConnectorRoute { Straight, Elbow, Curved }

/// <summary>One sticky note, text box or picture on a board (world coordinates; the ink is stored separately as ISF).</summary>
public sealed class BoardItemData
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public BoardItemKind Kind { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
    public double W { get; set; } = 200;
    public double H { get; set; } = 200;
    public string Text { get; set; } = "";
    /// <summary>Sticky: the note colour. Text: the text colour. "#AARRGGBB".</summary>
    public string Color { get; set; } = "#FFFFE066";
    public double FontSize { get; set; } = 20;
    /// <summary>Image: the file inside the board's images folder ("images/ab12.png").</summary>
    public string? Image { get; set; }
    /// <summary>The layer the item is on (<see cref="BoardLayerData.Id"/>; version 2 and later).</summary>
    public string? Layer { get; set; }
    /// <summary>Shape: its outline. (Color is the fill, <see cref="Stroke"/> the outline colour.)</summary>
    public BoardShape Shape { get; set; }
    /// <summary>Shape: the outline colour ("#AARRGGBB"); null for none.</summary>
    public string? Stroke { get; set; }
    /// <summary>Shape: the text sits at the top (a column heading) instead of the middle.</summary>
    public bool TextTop { get; set; }
    /// <summary>Connector: the items it joins (their ids). It follows them when they move.</summary>
    public string? From { get; set; }
    public string? To { get; set; }
    public ConnectorRoute Route { get; set; }
    /// <summary>Connector: an arrowhead at the To end (and at the From end).</summary>
    public bool ArrowEnd { get; set; } = true;
    public bool ArrowStart { get; set; }
    /// <summary>Connector / shape outline width (board units).</summary>
    public double LineWidth { get; set; } = 3;
    /// <summary>Link: the web address.</summary>
    public string? Url { get; set; }

    public BoardItemData Clone(bool newId)
    {
        var c = (BoardItemData)MemberwiseClone();
        if (newId) c.Id = Guid.NewGuid().ToString("N");
        return c;
    }
}

/// <summary>
/// The board.json inside an .arcboard file (a zip with strokes.isf, board.json, images/* and thumb.png):
/// the name, background, items and where you were looking.
/// </summary>
public sealed class BoardDoc
{
    /// <summary>The file format (see <see cref="BoardFormat"/>). Files from Arctolite 3.4 and earlier are version 1.</summary>
    public int Version { get; set; } = BoardFormat.CurrentVersion;
    public string Name { get; set; } = "Untitled board";
    public BoardBackground Background { get; set; } = BoardBackground.Plain;
    public List<BoardItemData> Items { get; set; } = new();
    public double ViewX { get; set; }
    public double ViewY { get; set; }
    public double Zoom { get; set; } = 1;
    /// <summary>The layers, bottom first (version 2 and later; an older board gets one layer when it's opened).</summary>
    public List<BoardLayerData> Layers { get; set; } = new();
    /// <summary>The layer new ink and items go on.</summary>
    public string? ActiveLayer { get; set; }
    public DateTime Created { get; set; } = DateTime.Now;
    public DateTime Modified { get; set; } = DateTime.Now;
}

/// <summary>A layer: a name, and whether it's hidden or locked (locked layers can't be drawn on, erased or selected).</summary>
public sealed class BoardLayerData
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Layer 1";
    public bool Hidden { get; set; }
    public bool Locked { get; set; }

    public BoardLayerData Clone() => (BoardLayerData)MemberwiseClone();
}

/// <summary>
/// The board file's versions and how an older board.json is brought up to date when it's opened (it's written back
/// in the current version with the next save; the ink file needs no change).
/// <list type="bullet">
/// <item>1 (3.4 and earlier): name, background, notes / text / pictures, view.</item>
/// <item>2 (3.5): layers (every item and stroke belongs to one), shapes, connectors and link cards.</item>
/// </list>
/// </summary>
public static class BoardFormat
{
    public const int CurrentVersion = 2;

    /// <summary>
    /// Brings <paramref name="doc"/> up to the current version in place: a first layer for older boards, every item on
    /// a layer that exists, unique layer ids, an active layer. Safe to run on any document (current ones too).
    /// Returns the version the document had.
    /// </summary>
    public static int Upgrade(BoardDoc doc)
    {
        int from = doc.Version;
        doc.Items ??= new();
        doc.Layers ??= new();
        doc.Items.RemoveAll(i => i is null);
        doc.Layers.RemoveAll(l => l is null);
        var seen = new HashSet<string>();
        foreach (var l in doc.Layers)
        {
            if (string.IsNullOrWhiteSpace(l.Id) || !seen.Add(l.Id)) { l.Id = Guid.NewGuid().ToString("N"); seen.Add(l.Id); }
            if (string.IsNullOrWhiteSpace(l.Name)) l.Name = BoardLayers.NextName(doc.Layers);
        }
        if (doc.Layers.Count == 0) doc.Layers.Add(new BoardLayerData { Name = "Layer 1" });
        string first = doc.Layers[0].Id;
        foreach (var it in doc.Items)
        {
            if (string.IsNullOrEmpty(it.Id)) it.Id = Guid.NewGuid().ToString("N");
            if (it.Layer is null || !seen.Contains(it.Layer)) it.Layer = first;
        }
        if (doc.ActiveLayer is null || !doc.Layers.Any(l => l.Id == doc.ActiveLayer)) doc.ActiveLayer = doc.Layers[^1].Id;
        if (doc.Version < CurrentVersion) doc.Version = CurrentVersion;
        if (!(doc.Zoom > 0) || !double.IsFinite(doc.Zoom)) doc.Zoom = 1;
        return from;
    }

    /// <summary>True when the board was saved by a newer Arctolite (it still opens; newer parts may be lost on save).</summary>
    public static bool IsNewer(int version) => version > CurrentVersion;
}

/// <summary>Layer list helpers: names and reordering.</summary>
public static class BoardLayers
{
    /// <summary>"Layer N" with the first N not already used.</summary>
    public static string NextName(IEnumerable<BoardLayerData> layers)
    {
        var names = new HashSet<string>(layers.Select(l => l.Name ?? ""), StringComparer.OrdinalIgnoreCase);
        for (int n = 1; ; n++) if (!names.Contains("Layer " + n)) return "Layer " + n;
    }

    /// <summary>Moves the layer <paramref name="id"/> up (towards the top, +1) or down (−1). False when it can't move.</summary>
    public static bool Move(List<BoardLayerData> layers, string id, int delta)
    {
        int i = layers.FindIndex(l => l.Id == id);
        if (i < 0) return false;
        int j = Math.Clamp(i + delta, 0, layers.Count - 1);
        if (j == i) return false;
        var l = layers[i];
        layers.RemoveAt(i);
        layers.Insert(j, l);
        return true;
    }

    /// <summary>The id an item or stroke is drawn with: its own when that layer exists, else the bottom layer's.</summary>
    public static string Resolve(IReadOnlyList<BoardLayerData> layers, string? id) =>
        id is not null && layers.Any(l => l.Id == id) ? id : layers.Count > 0 ? layers[0].Id : "";

    /// <summary>A copy of the list (each layer copied), for undo.</summary>
    public static List<BoardLayerData> Copy(IEnumerable<BoardLayerData> layers) => layers.Select(l => l.Clone()).ToList();
}

/// <summary>
/// The pan and zoom of an endless canvas: screen = world × Scale + Offset. Zoom is kept between 2% and 2000% (the board itself has no edges).
/// </summary>
public struct BoardViewport
{
    public const double MinScale = 0.02, MaxScale = 20;
    public double Scale;
    public double OffsetX;
    public double OffsetY;

    public BoardViewport(double scale, double ox, double oy) { Scale = Math.Clamp(scale, MinScale, MaxScale); OffsetX = ox; OffsetY = oy; }

    public static BoardViewport Identity => new(1, 0, 0);

    public readonly (double X, double Y) ToScreen(double wx, double wy) => (wx * Scale + OffsetX, wy * Scale + OffsetY);
    public readonly (double X, double Y) ToWorld(double sx, double sy) => ((sx - OffsetX) / Scale, (sy - OffsetY) / Scale);

    /// <summary>Zooms by <paramref name="factor"/> keeping the world point under screen (sx, sy) where it is.</summary>
    public void ZoomAt(double factor, double sx, double sy) => ZoomTo(Scale * factor, sx, sy);

    /// <summary>Sets the zoom keeping the world point under screen (sx, sy) where it is.</summary>
    public void ZoomTo(double scale, double sx, double sy)
    {
        var (wx, wy) = ToWorld(sx, sy);
        Scale = Math.Clamp(scale, MinScale, MaxScale);
        OffsetX = sx - wx * Scale;
        OffsetY = sy - wy * Scale;
    }

    public void Pan(double dx, double dy) { OffsetX += dx; OffsetY += dy; }

    /// <summary>
    /// Shows the world rectangle (x, y, w, h) centred in a view of viewW × viewH with a margin, never zooming past
    /// <paramref name="maxScale"/> (so a tiny drawing isn't blown up to 800%).
    /// </summary>
    public static BoardViewport Fit(double x, double y, double w, double h, double viewW, double viewH, double margin = 48, double maxScale = 1)
    {
        if (viewW <= 0 || viewH <= 0) return Identity;
        if (w <= 0 || h <= 0) return new BoardViewport(1, viewW / 2 - x, viewH / 2 - y);
        double s = Math.Min((viewW - 2 * margin) / w, (viewH - 2 * margin) / h);
        s = Math.Clamp(Math.Min(s, maxScale), MinScale, MaxScale);
        return new BoardViewport(s, (viewW - w * s) / 2 - x * s, (viewH - h * s) / 2 - y * s);
    }
}

/// <summary>
/// Undo and redo as pairs of actions. A new change clears the redo list; the oldest steps drop off past the limit.
/// </summary>
public sealed class UndoStack
{
    readonly LinkedList<(Action undo, Action redo)> _undo = new();
    readonly Stack<(Action undo, Action redo)> _redo = new();
    readonly int _limit;

    public UndoStack(int limit = 200) => _limit = Math.Max(1, limit);

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    /// <summary>Raised after anything is pushed, undone or redone.</summary>
    public event Action? Changed;

    /// <summary>Records a change that has already been made.</summary>
    public void Push(Action undo, Action redo)
    {
        _undo.AddLast((undo, redo));
        if (_undo.Count > _limit) _undo.RemoveFirst();
        _redo.Clear();
        Changed?.Invoke();
    }

    public bool Undo()
    {
        if (_undo.Last is not { } last) return false;
        _undo.RemoveLast();
        last.Value.undo();
        _redo.Push(last.Value);
        Changed?.Invoke();
        return true;
    }

    public bool Redo()
    {
        if (_redo.Count == 0) return false;
        var step = _redo.Pop();
        step.redo();
        _undo.AddLast(step);
        Changed?.Invoke();
        return true;
    }

    public void Clear() { _undo.Clear(); _redo.Clear(); Changed?.Invoke(); }
}
