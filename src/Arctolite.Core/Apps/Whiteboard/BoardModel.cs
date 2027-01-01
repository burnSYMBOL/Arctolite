using System.Text.Json.Serialization;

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

    // What came later is written only when it's used, so boards without it read and look the same everywhere. An app
    // that doesn't know a value keeps it and draws the item plainly.

    /// <summary>Turned clockwise about its middle, in degrees (X, Y, W and H are those of the unturned item).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double Turn { get; set; }
    /// <summary>Items (and ink) with the same text here are one group: picked and moved together.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string? Group { get; set; }
    /// <summary>Can't be moved, changed or removed until it's unlocked.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Locked { get; set; }
    /// <summary>Shape: one of <see cref="BoardForms"/>; <see cref="Shape"/> then holds the nearest plain outline.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string? Form { get; set; }
    /// <summary>The outline or line: "dash" or "dot"; null is a plain one.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string? Dash { get; set; }
    /// <summary>How see-through the item is: 0 (not at all) to 0.9.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double Fade { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Bold { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Italic { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Underline { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Strike { get; set; }
    /// <summary>"left", "center" or "right"; null: as the kind of item has it (shapes in the middle, others left).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string? Align { get; set; }
    /// <summary>"serif", "mono", "round" or "hand"; null is the plain one.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string? Font { get; set; }
    /// <summary>The text's own colour on a note, shape or table; null picks a readable one.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string? TextColor { get; set; }
    /// <summary>Image: what is cut off at the left, top, right and bottom, as parts of the whole (0 to 1).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double[]? Crop { get; set; }
    /// <summary>A table (a shape whose text has a line for each row and a tab between cells, see <see cref="BoardTable"/>): how wide its columns are, against each other.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double[]? Cols { get; set; }
    /// <summary>A table's row heights, against each other.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double[]? Rows { get; set; }
    /// <summary>A table's first row is a heading.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool HeadRow { get; set; }
    /// <summary>Connector: where an end lies that isn't on an item (x, y).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double[]? FromAt { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double[]? ToAt { get; set; }

    [JsonIgnore] public bool IsTable => Kind == BoardItemKind.Shape && Cols is { Length: > 0 } && Rows is { Length: > 0 };

    /// <summary>Takes over everything of another one but its id (undo and redo).</summary>
    public void Set(BoardItemData o)
    {
        Kind = o.Kind; X = o.X; Y = o.Y; W = o.W; H = o.H; Text = o.Text; Color = o.Color; FontSize = o.FontSize; Image = o.Image; Layer = o.Layer; Shape = o.Shape; Stroke = o.Stroke; TextTop = o.TextTop; From = o.From; To = o.To; Route = o.Route; ArrowEnd = o.ArrowEnd; ArrowStart = o.ArrowStart; LineWidth = o.LineWidth; Url = o.Url; Turn = o.Turn; Group = o.Group; Locked = o.Locked; Form = o.Form; Dash = o.Dash; Fade = o.Fade; Bold = o.Bold; Italic = o.Italic; Underline = o.Underline; Strike = o.Strike; Align = o.Align; Font = o.Font; TextColor = o.TextColor; Crop = o.Crop; Cols = o.Cols; Rows = o.Rows; HeadRow = o.HeadRow; FromAt = o.FromAt; ToAt = o.ToAt;
    }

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
    /// <summary>The views to show one after another when presenting; none on most boards.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public List<BoardScene>? Scenes { get; set; }
    public DateTime Created { get; set; } = DateTime.Now;
    public DateTime Modified { get; set; } = DateTime.Now;
}

/// <summary>A scene: a named part of the board that fills the screen when presenting.</summary>
public sealed class BoardScene
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Scene 1";
    public double X { get; set; }
    public double Y { get; set; }
    public double W { get; set; }
    public double H { get; set; }
    public BoardScene Clone() => (BoardScene)MemberwiseClone();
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
