using Arctolite.Core.Apps.Whiteboard;
using Arctolite.Services;
using Avalonia.Media.TextFormatting;

namespace Arctolite.UI.Whiteboard;

/// <summary>What can be done with things on the board: pulling, turning, lining up, joining, grouping, locking, styling, tables, finding.</summary>
public sealed partial class BoardCanvas
{
    KeyModifiers _mods;
    BoardItem? _clicked;
    bool _emptyClick, _copied;

    /// <summary>A line was clicked twice: the window asks for its words.</summary>
    public event Action<BoardItem>? LabelRequested;

    // ───────── changing with undo ─────────

    /// <summary>Changes items' data as one undo step.</summary>
    void Change(IReadOnlyList<BoardItem> items, Action<BoardItemData> change)
    {
        if (items.Count == 0) return;
        var before = items.Select(i => i.Data.Clone(false)).ToList();
        foreach (var i in items) { change(i.Data); i.FitRows(); i.Apply(); }
        Remember(items, before);
        Refresh();
    }

    /// <summary>Items were changed: pushes the way back to <paramref name="before"/> on the undo stack.</summary>
    void Remember(IReadOnlyList<BoardItem> items, IReadOnlyList<BoardItemData> before, Action? undoInk = null, Action? redoInk = null)
    {
        var after = items.Select(i => i.Data.Clone(false)).ToList();
        void Put(IReadOnlyList<BoardItemData> s) { for (int k = 0; k < items.Count; k++) { items[k].Data.Set(s[k]); items[k].Apply(); } Refresh(); }
        Undo.Push(() => { undoInk?.Invoke(); Put(before); }, () => { redoInk?.Invoke(); Put(after); });
    }

    /// <summary>Moves a line's free ends. False when it has none.</summary>
    static bool Shift(BoardItemData d, Func<Point, Point> to)
    {
        bool any = false;
        if (d is { From: null, FromAt: [var ax, var ay] }) { var p = to(new Point(ax, ay)); d.FromAt = [p.X, p.Y]; any = true; }
        if (d is { To: null, ToAt: [var bx, var by] }) { var p = to(new Point(bx, by)); d.ToAt = [p.X, p.Y]; any = true; }
        return any;
    }

    // ───────── locking and groups ─────────

    /// <summary>What's selected is locked (a locked thing is only ever selected alone).</summary>
    public bool Frozen => _selItems.Any(i => i.Data.Locked);

    /// <summary>True, with a word about it, when the selection is locked.</summary>
    bool Stuck()
    {
        if (!Frozen) return false;
        _win.Toast("This is locked", "Unlock", () => LockSelection(false));
        return true;
    }

    public void LockSelection(bool locked)
    {
        var items = _selItems.ToList();
        if (items.Count == 0) { _win.Toast(HasSelection ? "Ink is locked together with its layer: see Layers" : "Select something first"); return; }
        Change(items, d => d.Locked = locked);
        if (locked) { bool ink = _selStrokes.Count > 0; ClearSelection(); _win.Toast(ink ? "Locked. Ink isn't: lock its layer for that" : "Locked: click it to unlock it", "Undo", () => Undo.Undo()); }
    }

    public bool CanGroup => _selItems.Count + _selStrokes.Count > 1 && !(GroupOf() is { } g && _selItems.All(i => i.Data.Group == g || i.IsConnector) && _selStrokes.All(s => s.Group == g));
    public bool CanUngroup => GroupOf() is not null;
    string? GroupOf() => _selItems.Select(i => i.Data.Group).Concat(_selStrokes.Select(s => s.Group)).FirstOrDefault(g => g is not null);

    public void GroupSelection() { if (!CanGroup) { if (!CanUngroup) _win.Toast("Select two or more things to group them"); return; } SetGroup(Guid.NewGuid().ToString("N")); _win.Toast("Grouped"); }
    public void Ungroup() { if (CanUngroup) SetGroup(null); }

    void SetGroup(string? id)
    {
        if (Stuck()) return;
        EndEdit(); SettleMove();
        var strokes = _selStrokes.ToList(); var old = strokes.Select(s => s.Group).ToList(); var items = WithInnerConnectors(_selItems); var before = items.Select(i => i.Data.Clone(false)).ToList();
        void Ink(bool redo) { for (int i = 0; i < strokes.Count; i++) strokes[i].Group = redo ? id : old[i]; }
        Ink(true); foreach (var i in items) i.Data.Group = id;
        Remember(items, before, () => Ink(false), () => Ink(true)); Refresh();
    }

    /// <summary>These and everything grouped with them.</summary>
    (List<Stroke> Strokes, List<BoardItem> Items) WithGroups(IReadOnlyList<Stroke> strokes, IReadOnlyList<BoardItem> items)
    {
        var g = items.Select(i => i.Data.Group).Concat(strokes.Select(s => s.Group)).OfType<string>().ToHashSet();
        if (g.Count == 0) return (strokes.ToList(), items.ToList());
        return (strokes.Union(Strokes.Where(s => s.Group is { } x && g.Contains(x) && Editable(s))).ToList(), items.Union(Items.Where(i => i.Data.Group is { } x && g.Contains(x) && Editable(i) && !i.Data.Locked)).ToList());
    }

    /// <summary>A press that moved nothing: ticks a box, or picks what's under the pointer out of the selection's rectangle.</summary>
    void Clicked()
    {
        if (_clicked is not { } it || _copied) return; _clicked = null;
        var w = ToWorld(_down); var before = it.Data.Clone(false);
        if (it.Tick(w)) { it.Apply(); Remember([it], [before]); return; }
        if (it.Data.IsTable) it.Cell = it.CellAt(w);
        if (!_selItems.Contains(it)) { var (s, i) = WithGroups([], [it]); Select(s, i); }
    }

    /// <summary>Option and a drag: a copy stays behind.</summary>
    void CopyInPlace()
    {
        if (!HasSelection || Frozen) return; SettleMove();
        var ink = _selStrokes.Clone(); var items = CloneItems(WithInnerConnectors(_selItems), ink); var at = SelectionBounds().Center;
        // (Connectors joined outside the selection stay with the original.)
        PlaceCopies(ink, items, at); _copied = true;
    }

    // ───────── lining up ─────────

    Rect _moveBox; List<BoardRect>? _snapTo; readonly List<SnapLine> _snapLines = new();

    /// <summary>A drag's way, pulled a little so that things line up. (⌘ held: exactly as the pointer goes. Shift: straight.)</summary>
    Vector Lined(Vector by)
    {
        _snapLines.Clear();
        if (_mods.HasFlag(KeyModifiers.Shift)) by = Math.Abs(by.X) >= Math.Abs(by.Y) ? new Vector(by.X, 0) : new Vector(0, by.Y);
        if (!_s.Snap || _mods.HasFlag(KeyModifiers.Meta) || _moveBox.IsEmpty) return by;
        var (x, y, lines) = BoardSnap.Near(Br(_moveBox.Translate(by)), SnapTargets(), 6 / _vp.Scale);
        _snapLines.AddRange(lines); return by + new Vector(x, y);
    }

    /// <summary>The boxes of what's in view and isn't being moved.</summary>
    List<BoardRect> SnapTargets()
    {
        if (_snapTo is not null) return _snapTo;
        var view = ViewWorld; var mine = _selItems.ToHashSet();
        return _snapTo = Items.Where(i => !i.IsConnector && !mine.Contains(i) && i != _placing && LayerOf(LayerId(i)) is { Hidden: false }).Select(i => Br(i.Bounds)).Where(b => b.Intersects(view)).Take(400).ToList();
    }

    public bool CanAlign => Units().Count > 1;
    public bool CanSpread => Units().Count > 2;

    /// <summary>The selection as things that move as one: groups, single items, ink of its own.</summary>
    List<(List<Stroke> Ink, List<BoardItem> Items, Rect Box)> Units()
    {
        var u = _selItems.Where(i => !i.IsConnector).GroupBy(i => i.Data.Group ?? i.Data.Id).ToDictionary(g => g.Key, g => (Ink: new List<Stroke>(), Items: g.ToList()));
        foreach (var s in _selStrokes) { var k = s.Group ?? "ink"; if (!u.TryGetValue(k, out var x)) u[k] = x = (new(), new()); x.Ink.Add(s); }
        return u.Values.Select(x => (x.Ink, x.Items, x.Items.Select(i => i.Bounds).Concat(x.Ink.Select(s => s.GetBounds())).Around())).ToList();
    }

    public void Align(BoardSnap.How how)
    {
        var units = Units(); if (units.Count < 2 || Stuck()) return;
        SettleMove(); var by = BoardSnap.Arrange(units.Select(u => Br(u.Box)).ToList(), how);
        void Move(double k) { for (int i = 0; i < units.Count; i++) Translate(units[i].Ink, units[i].Items, new Vector(by[i].X, by[i].Y) * k); Refresh(); }
        if (by.All(b => Math.Abs(b.X) + Math.Abs(b.Y) < 1e-6)) return;
        Move(1); Undo.Push(() => Move(-1), () => Move(1));
    }

    // ───────── handles ─────────

    /// <summary>The one selected item, when it's turned: its box is drawn as it lies.</summary>
    BoardItem? Turned => _selStrokes.Count == 0 && _selItems.Count == 1 && _selItems[0].Data.Turn != 0 && !_selItems[0].IsConnector ? _selItems[0] : null;
    BoardItem? One => _selStrokes.Count == 0 && _selItems.Count == 1 && !_selItems[0].IsConnector ? _selItems[0] : null;
    BoardItem? OneLine => _selStrokes.Count == 0 && _selItems.Count == 1 && _selItems[0].IsConnector ? _selItems[0] : null;

    /// <summary>A place of the selection's box on screen (−1 to 1 each way from its middle), moved outwards by some points.</summary>
    Point OnBox(double x, double y, double outX = 0, double outY = 0)
    {
        var (box, turn) = One is { } o ? (o.Box, o.Data.Turn) : (SelectionBounds(), 0.0); var c = box.Center;
        var (wx, wy) = BoardTurn.About((c.X + x * box.Width / 2 + outX / _vp.Scale, c.Y + y * box.Height / 2 + outY / _vp.Scale), (c.X, c.Y), turn);
        return ToScreen(new Point(wx, wy));
    }

    /// <summary>One note, text box, shape or table changes width and height freely; anything else keeps its proportions.</summary>
    bool FreeResize => One is { Data.Kind: BoardItemKind.Sticky or BoardItemKind.Text or BoardItemKind.Shape };

    IEnumerable<(int X, int Y)> Handles()
    {
        if (!HasSelection || Frozen || IsEditing || OneLine is not null || SelectedNodes.Count == 0 && _selStrokes.Count == 0) yield break;
        yield return (1, 1);
        var b = One?.Box ?? SelectionBounds(); double w = b.Width * _vp.Scale, h = b.Height * _vp.Scale;
        if (w > 60 && h > 40) { if (One?.Data.Kind != BoardItemKind.Text) { yield return (1, -1); yield return (-1, -1); } if (One?.Data.Kind != BoardItemKind.Text) yield return (-1, 1); }
        if (!FreeResize) yield break;
        if (h > 40 || One!.Data.Kind == BoardItemKind.Text) { yield return (1, 0); yield return (-1, 0); }
        if (w > 90 && h > 60 && One!.Data.Kind != BoardItemKind.Text) { yield return (0, 1); yield return (0, -1); }
    }
    bool CanTurn => HasSelection && !Frozen && !IsEditing && OneLine is null;
    Point TurnHandle => OnBox(-1, 1, -24, 24);
    /// <summary>The four dots a line is pulled from: right, left, below, above.</summary>
    static readonly (int X, int Y)[] Sides = [(1, 0), (-1, 0), (0, 1), (0, -1)];
    bool HasDots => One is { Data.Locked: false } && !IsEditing;
    Point Dot((int X, int Y) s) => OnBox(s.X, s.Y, s.X * 26, s.Y * 26);

    int _handleX, _handleY; double _turnStart, _turnBy; List<(Stroke S, InkPoint[] Points)> _inkStart = new(); List<(BoardItem It, BoardItemData Before)> _lineStart = new();

    /// <summary>Starts what a handle under the pointer does. False when there's none there.</summary>
    bool HandleDown(Point p, Point w)
    {
        static double Far(Point a, Point b) => ((Vector)(a - b)).Length;
        if (OneLine is { Data.Locked: false, Route.Count: > 1 } line)
        {
            foreach (bool end in new[] { true, false }) if (Far(ToScreen(line.Route[end ? line.Route.Count - 1 : 0]), p) < 16) { BeginLink(line, end, line.Data.Clone(false)); return true; }
            return false;
        }
        var near = Handles().Select(h => (h, d: Far(OnBox(h.X, h.Y), p))).Where(x => x.d < (x.h is (1, 1) ? 24 : 15)).OrderBy(x => x.d).ToList();
        if (HasDots) foreach (var s in Sides) if (Far(Dot(s), p) < 15 && (near.Count == 0 || near[0].d > Far(Dot(s), p))) { BeginLink(null, true, null); return true; }
        if (CanTurn && Far(TurnHandle, p) < 18 && (near.Count == 0 || near[0].d > Far(TurnHandle, p)))
        {
            var c = (One?.Box ?? SelectionBounds()).Center; _g = Gesture.Turn; _resizeStart = new Rect(c, default(Size)); _turnStart = Math.Atan2(w.Y - c.Y, w.X - c.X) * 180 / Math.PI; _turnBy = 0; Begin(); return true;
        }
        if (near.Count == 0) { if (One is { Data: { IsTable: true, Locked: false } } t && LineOf(t, w) is { } l) { _g = Gesture.Cell; _cell = (t, t.Data.Clone(false), l.Row, l.I); _moveStartWorld = t.Upright(w); return true; } return false; }
        _g = Gesture.Resize; (_handleX, _handleY) = near[0].h; _resizeStart = One?.Box ?? SelectionBounds(); _resizeScale = 1; _snapTo = null; Begin(); return true;

        void Begin()
        {
            SettleMove();
            _itemStart = _selItems.Where(i => !i.IsConnector).Select(i => { var d = i.Data.Clone(false); d.H = i.Box.Height; return (i, d); }).ToList();
            _lineStart = WithInnerConnectors(_selItems).Where(i => i.IsConnector).Select(i => (i, i.Data.Clone(false))).ToList(); _inkStart = _selStrokes.Select(s => (s, s.Points)).ToList();
        }
    }

    void ResizeTo(Point w)
    {
        _snapLines.Clear();
        if (One is { } it)
        {
            var from = _itemStart[0].before; var b = _resizeStart; var c = b.Center; double turn = from.Turn;
            var (px, py) = BoardTurn.About((w.X, w.Y), (c.X, c.Y), -turn);
            double Pull(double at, bool upright)
            {
                if (!_s.Snap || turn != 0 || _mods.HasFlag(KeyModifiers.Meta) || BoardSnap.Edge(at, upright, Br(b), SnapTargets(), 6 / _vp.Scale) is not { } s) return at;
                _snapLines.Add(s.Line); return s.At;
            }
            double l = b.X, t = b.Y, r = b.Right, m = b.Bottom, small = Math.Max(24, 24 / _vp.Scale), low = it.Data.Kind == BoardItemKind.Sticky ? 60 : 24;
            bool even = !FreeResize || _mods.HasFlag(KeyModifiers.Shift) && _handleX != 0 && _handleY != 0;
            if (even)
            {
                double ax = _handleX > 0 ? l : r, ay = _handleY > 0 ? t : m;
                double k = Math.Max((px - ax) * _handleX / Math.Max(1, b.Width), (py - ay) * _handleY / Math.Max(1, b.Height)); k = Math.Clamp(k, Math.Max(0.02, 24 / Math.Min(b.Width, b.Height)), 50);
                if (_handleX > 0) r = l + b.Width * k; else l = r - b.Width * k; if (_handleY > 0) m = t + b.Height * k; else t = m - b.Height * k;
            }
            else
            {
                if (_handleX > 0) r = Math.Max(l + Math.Max(low, small), Pull(px, true)); else if (_handleX < 0) l = Math.Min(r - Math.Max(low, small), Pull(px, true));
                if (_handleY > 0) m = Math.Max(t + small, Pull(py, false)); else if (_handleY < 0) t = Math.Min(m - small, Pull(py, false));
            }
            var (cx, cy) = BoardTurn.About(((l + r) / 2, (t + m) / 2), (c.X, c.Y), turn);
            it.Data.W = r - l; if (it.Data.Kind != BoardItemKind.Text) it.Data.H = m - t;
            it.Data.X = cx - it.Data.W / 2; it.Data.Y = it.Data.Kind == BoardItemKind.Text ? from.Y : cy - it.Data.H / 2;
            it.FitRows(); it.Apply();
        }
        else
        {
            var b = _resizeStart; var a = new Point(_handleX > 0 ? b.X : b.Right, _handleY > 0 ? b.Y : b.Bottom);
            double s = Math.Clamp(Math.Max((w.X - a.X) * _handleX / Math.Max(1, b.Width), (w.Y - a.Y) * _handleY / Math.Max(1, b.Height)), 0.05, 50);
            if (Math.Max(b.Width, b.Height) * s < 8) return;
            foreach (var st in _selStrokes) st.Transform(ScaleAt(s / _resizeScale, a));
            _selBox = null;
            foreach (var (i, before) in _itemStart)
            {
                i.Data.X = a.X + (before.X - a.X) * s; i.Data.Y = a.Y + (before.Y - a.Y) * s; i.Data.W = before.W * s; i.Data.H = before.H * s;
                if (i.Data.Kind is not BoardItemKind.Image and not BoardItemKind.Link) i.Data.FontSize = Math.Clamp(before.FontSize * s, 1, 2000);
                i.Apply();
            }
            foreach (var (i, before) in _lineStart) { i.Data.FromAt = before.FromAt; i.Data.ToAt = before.ToAt; if (Shift(i.Data, q => a + (q - a) * s)) i.Apply(); }
            _resizeScale = s;
        }
        _overlay.InvalidateVisual(); SelectionChanged?.Invoke();
    }

    static Matrix ScaleAt(double k, Point p) => new(k, 0, 0, k, p.X - p.X * k, p.Y - p.Y * k);

    void EndResize() => EndPull();
    void EndTurn() => EndPull();

    /// <summary>A pull or turn is over: one undo step.</summary>
    void EndPull()
    {
        var items = _itemStart.Concat(_lineStart).ToList(); var ink = _inkStart; _itemStart = new(); _lineStart = new(); _inkStart = new(); _resizeScale = 1;
        var now = ink.Select(x => x.S.Points).ToList(); bool moved = ink.Where((x, i) => x.Points != now[i]).Any() || items.Any(x => x.Item2.X != x.Item1.Data.X || x.Item2.Y != x.Item1.Data.Y || x.Item2.W != x.Item1.Data.W || x.Item2.H != x.Item1.Data.H && x.Item1.Data.Kind != BoardItemKind.Text || x.Item2.Turn != x.Item1.Data.Turn);
        if (!moved) return;
        void Ink(bool redo) { for (int i = 0; i < ink.Count; i++) ink[i].S.Points = redo ? now[i] : ink[i].Points; }
        Remember(items.Select(x => x.Item1).ToList(), items.Select(x => x.Item2).ToList(), () => Ink(false), () => Ink(true)); Refresh();
    }

    void TurnTo(Point w)
    {
        var c = _resizeStart.TopLeft; double by = Math.Atan2(w.Y - c.Y, w.X - c.X) * 180 / Math.PI - _turnStart, was = One is not null ? _itemStart[0].before.Turn : 0, to = was + by;
        // Shift: in steps of 15°. Else it only catches at every 45°.
        if (_mods.HasFlag(KeyModifiers.Shift)) to = Math.Round(to / 15) * 15; else if (Math.Abs(to - Math.Round(to / 45) * 45) < 3 && !_mods.HasFlag(KeyModifiers.Meta)) to = Math.Round(to / 45) * 45;
        TurnBy(BoardTurn.Tidy(to - was), c);
    }

    void TurnBy(double by, Point c)
    {
        _turnBy = by; var m = Matrix.CreateTranslation(-c.X, -c.Y) * Matrix.CreateRotation(by * Math.PI / 180) * Matrix.CreateTranslation(c.X, c.Y);
        foreach (var (s, pts) in _inkStart) s.Points = pts.Select(q => { var t = m.Transform(new Point(q.X, q.Y)); return q with { X = t.X, Y = t.Y }; }).ToArray();
        _selBox = null;
        foreach (var (i, d) in _itemStart)
        {
            var mid = m.Transform(new Point(d.X + d.W / 2, d.Y + d.H / 2)); i.Data.X = mid.X - d.W / 2; i.Data.Y = mid.Y - d.H / 2; i.Data.Turn = BoardTurn.Tidy(d.Turn + by); i.Apply();
        }
        foreach (var (i, d) in _lineStart) { i.Data.FromAt = d.FromAt; i.Data.ToAt = d.ToAt; if (Shift(i.Data, m.Transform)) i.Apply(); }
        _overlay.InvalidateVisual(); SelectionChanged?.Invoke();
    }

    /// <summary>Turns the selection by an angle (the menu's quarter turns), or with null sets things straight.</summary>
    public void Turn(double? by)
    {
        if (!CanTurn || Stuck()) return;
        SettleMove(); var c = (One?.Box ?? SelectionBounds()).Center;
        if (by is null) { Change(_selItems.Where(i => !i.IsConnector && i.Data.Turn != 0).ToList(), d => d.Turn = 0); return; }
        _itemStart = _selItems.Where(i => !i.IsConnector).Select(i => { var d = i.Data.Clone(false); d.H = i.Box.Height; return (i, d); }).ToList(); _inkStart = _selStrokes.Select(s => (s, s.Points)).ToList();
        _lineStart = WithInnerConnectors(_selItems).Where(i => i.IsConnector).Select(i => (i, i.Data.Clone(false))).ToList(); TurnBy(by.Value, c); EndPull();
    }

    // ───────── lines pulled from an edge ─────────

    BoardItem? _linkLine, _linkTarget; BoardItemData? _linkBefore; bool _linkEnd;

    /// <summary>Starts pulling a line: a new one from the selected thing, or an end of one that's there.</summary>
    void BeginLink(BoardItem? line, bool end, BoardItemData? before)
    {
        _g = Gesture.Link; _linkEnd = end; _linkBefore = before; _linkTarget = null; _linkLine = line;
    }

    BoardItemData NewLine(bool arrow, ConnectorRoute route) => new()
    {
        Kind = BoardItemKind.Connector, Route = route, ArrowEnd = arrow, Color = Skin.ToHex(Resolve(_s.PenColor == "auto" ? "#FF8E8E93" : _s.PenColor)), LineWidth = Math.Max(1, 3 / _vp.Scale), FontSize = 18 / _vp.Scale,
    };

    void LinkTo(Point w)
    {
        if (_linkLine is null)
        {
            if (((Vector)(ToScreen(w) - _down)).Length < 8 || One is not { } from) return;
            if (!CheckActiveLayer()) { _g = Gesture.None; return; }
            var d = NewLine(true, ConnectorRoute.Elbow); d.From = from.Data.Id; d.ToAt = [w.X, w.Y]; _linkLine = new BoardItem(d); AddItem(_linkLine, 0);
        }
        var line = _linkLine; var other = _linkEnd ? line.Data.From : line.Data.To;
        _linkTarget = HitItem(w) is { IsConnector: false } hit && hit.Data.Id != other ? hit : null;
        // It shows where it will go: onto the thing under the pointer, or to the pointer.
        if (_linkEnd) { line.Data.To = _linkTarget?.Data.Id; line.Data.ToAt = [w.X, w.Y]; } else { line.Data.From = _linkTarget?.Data.Id; line.Data.FromAt = [w.X, w.Y]; }
        UpdateConnector(line); _overlay.InvalidateVisual();
    }

    void EndLink(bool drop)
    {
        var line = _linkLine; _linkLine = null; _linkTarget = null; if (line is null) return;
        if (_linkBefore is { } before)
        {
            if (drop) { line.Data.Set(before); UpdateConnector(line); return; }
            if (line.Data.From == before.From && line.Data.To == before.To && Same(line.Data.FromAt, before.FromAt) && Same(line.Data.ToAt, before.ToAt)) return;
            Remember([line], [before]); Refresh(); return;
        }
        if (drop) { RemoveItem(line); return; }
        int at = Items.IndexOf(line); Undo.Push(() => { RemoveItem(line); Refresh(); }, () => { if (!Items.Contains(line)) AddItem(line, at); Refresh(); });
        Select(Array.Empty<Stroke>(), [line]);
        static bool Same(double[]? a, double[]? b) => a == b || a is not null && b is not null && a.SequenceEqual(b);
    }

    // ───────── placing shapes ─────────

    BoardItem? _placing;

    /// <summary>The data for something from the shape list, without a place yet.</summary>
    BoardItemData ShapeData(string what)
    {
        if (what is "line" or "pointer") return NewLine(what == "pointer", ConnectorRoute.Straight);
        var c = _s.PenColor == "auto" ? Skin.AccentBrush.Color : Resolve(_s.PenColor); if (_s.PenColor == "auto" && (c == Colors.Black || c == Colors.White)) c = Color.FromRgb(0x00, 0x7A, 0xFF);
        var form = BoardForms.Find(what);
        return new BoardItemData
        {
            Kind = BoardItemKind.Shape, Form = form?.Id, Shape = form?.Stand ?? what switch { "rounded" => BoardShape.Rounded, "ellipse" => BoardShape.Ellipse, "diamond" => BoardShape.Diamond, _ => BoardShape.Rectangle },
            FontSize = 22 / _vp.Scale, LineWidth = 2.5 / _vp.Scale, Color = Skin.ToHex(Color.FromArgb(0x30, c.R, c.G, c.B)), Stroke = Skin.ToHex(Color.FromArgb(0xFF, c.R, c.G, c.B)),
        };
    }

    void BeginPlace(Point w) { _g = Gesture.Place; _moveStartWorld = w; _placing = null; _snapTo = null; ClearSelection(); _linkTarget = null; }

    void PlaceTo(Point w)
    {
        if (_placing is null)
        {
            if (((Vector)(ToScreen(w) - _down)).Length < 5) return;
            var d = ShapeData(_s.ShapeToPlace!); if (d.Kind == BoardItemKind.Connector) { if (HitItem(_moveStartWorld) is { IsConnector: false } on) d.From = on.Data.Id; else d.FromAt = [_moveStartWorld.X, _moveStartWorld.Y]; }
            _placing = new BoardItem(d); Put(w); AddItem(_placing, d.Kind == BoardItemKind.Connector && d.From is not null ? 0 : -1); return;
        }
        Put(w); if (_placing.IsConnector) UpdateConnector(_placing); else _placing.Apply(); _overlay.InvalidateVisual();

        void Put(Point to)
        {
            var d = _placing.Data; var a = _moveStartWorld; bool shift = _mods.HasFlag(KeyModifiers.Shift);
            if (d.Kind == BoardItemKind.Connector)
            {
                _linkTarget = HitItem(to) is { IsConnector: false } on && on.Data.Id != d.From ? on : null; d.To = _linkTarget?.Data.Id;
                if (shift) { var v = to - a; double g = Math.Round(Math.Atan2(v.Y, v.X) / (Math.PI / 12)) * (Math.PI / 12), n = ((Vector)v).Length; to = a + new Vector(Math.Cos(g), Math.Sin(g)) * n; }
                d.ToAt = [to.X, to.Y]; return;
            }
            double wide = to.X - a.X, high = to.Y - a.Y; if (shift) { double n = Math.Max(Math.Abs(wide), Math.Abs(high)); wide = n * (wide < 0 ? -1 : 1); high = n * (high < 0 ? -1 : 1); }
            d.W = Math.Max(24, Math.Abs(wide)); d.H = Math.Max(24, Math.Abs(high)); d.X = wide < 0 ? a.X - d.W : a.X; d.Y = high < 0 ? a.Y - d.H : a.Y;
        }
    }

    void EndPlace(bool drop)
    {
        var it = _placing; _placing = null; _linkTarget = null;
        if (drop) { if (it is not null) RemoveItem(it); return; }
        if (it is null) { InsertForm(_s.ShapeToPlace!, _moveStartWorld); return; }
        Placed(it);
    }

    void Placed(BoardItem it)
    {
        int at = Items.IndexOf(it); Undo.Push(() => { RemoveItem(it); Refresh(); }, () => { if (!Items.Contains(it)) AddItem(it, at); Refresh(); });
        Tool = BoardTool.Select; Select(Array.Empty<Stroke>(), [it]);
    }

    /// <summary>Puts something from the shape list on the board in a usual size, at a place or in the middle of the view.</summary>
    public void InsertForm(string what, Point? at = null)
    {
        if (!CheckActiveLayer()) return;
        EndEdit(); var c = at ?? ToWorld(new Point(Bounds.Width / 2, Bounds.Height / 2)); var d = ShapeData(what);
        if (d.Kind == BoardItemKind.Connector) { double half = 90 / _vp.Scale; d.FromAt = [c.X - half, c.Y]; d.ToAt = [c.X + half, c.Y]; }
        else
        {
            var (w, h) = what switch { "ellipse" or "box" or "rounded" or "parallelogram" or "trapezoid" or "document" or "tag" => (220.0, 110.0), "diamond" => (240, 150), "arrow" or "arrow-both" or "chevron" => (200, 120), "speech" => (220, 150), "cloud" => (230, 150), "cylinder" => (150, 180), _ => (160, 150) };
            d.W = w / _vp.Scale; d.H = h / _vp.Scale; d.X = c.X - d.W / 2; d.Y = c.Y - d.H / 2;
        }
        var it = new BoardItem(d); AddItem(it, -1); Placed(it);
    }

    // ───────── tables ─────────

    (BoardItem It, BoardItemData Before, bool Row, int I) _cell;

    public BoardItem? SelectedTable => One is { Data.IsTable: true } t ? t : null;
    public BoardItem? SelectedPicture => One is { Data.Kind: BoardItemKind.Image, Bitmap: not null } t ? t : null;

    /// <summary>Puts a table on the board, empty or with these cells.</summary>
    public void InsertTable(IReadOnlyList<string[]> cells, Point? at = null)
    {
        if (!CheckActiveLayer()) return;
        EndEdit(); double k = 1 / _vp.Scale; var c = at ?? ToWorld(new Point(Bounds.Width / 2, Bounds.Height / 2)); var d = BoardTable.Make(cells, Math.Max(80, Math.Min(160, 900.0 / cells.Max(r => r.Length))) * k, 40 * k, 18 * k);
        d.LineWidth = 1.5 * k; d.X = c.X - d.W / 2; d.Y = c.Y - d.H / 2; var it = new BoardItem(d); it.FitRows(); AddItem(it, -1); Placed(it);
    }

    /// <summary>The line between two columns or rows under the pointer (the outer right and bottom ones are the box's own handles).</summary>
    (bool Row, int I)? LineOf(BoardItem t, Point w)
    {
        var b = t.Box; var p = t.Upright(w) - b.TopLeft; var (x, y) = BoardTable.Lines(t.Data, b.Width, b.Height); double near = 6 / _vp.Scale; if (p.X < 0 || p.Y < 0 || p.X > b.Width || p.Y > b.Height) return null;
        for (int i = 1; i < x.Length - 1; i++) if (Math.Abs(x[i] - p.X) < near) return (false, i - 1);
        for (int i = 1; i < y.Length - 1; i++) if (Math.Abs(y[i] - p.Y) < near) return (true, i - 1);
        return null;
    }

    void CellTo(Point w)
    {
        var (it, before, row, i) = _cell; var by = it.Upright(w) - _moveStartWorld; it.Data.Set(before); BoardTable.Resize(it.Data, row, i, row ? by.Y : by.X, it.Data.FontSize * 1.5); it.FitRows(); it.Apply(); _overlay.InvalidateVisual(); SelectionChanged?.Invoke();
    }
    void EndCell() { var (it, before, _, _) = _cell; if (it.Data.W != before.W || it.Data.H != before.H) { Remember([it], [before]); Refresh(); } }

    /// <summary>Adds or removes a row or column beside the cell last clicked.</summary>
    public void ChangeTable(bool row, bool add, bool before = false)
    {
        if (SelectedTable is not { } t || Stuck()) return; var (r, c) = t.Cell; r = Math.Min(r, t.Data.Rows!.Length - 1); c = Math.Min(c, t.Data.Cols!.Length - 1); int at = (row ? r : c) + (add && !before ? 1 : 0); 
        if (!BoardTable.Change(t.Data.Clone(false), row, at, add)) { _win.Toast(add ? "A table can't be larger than that" : row ? "A table needs a row" : "A table needs a column"); return; }
        Change([t], d => BoardTable.Change(d, row, at, add));
        if (add) t.Cell = row ? (at, c) : (r, at); else t.Cell = (Math.Min(r, t.Data.Rows!.Length - 1), Math.Min(c, t.Data.Cols!.Length - 1));
    }

    public void TypeIn(BoardItem it) { if (!Stuck()) BeginEdit(it, false); }

    /// <summary>Tab: on to the next cell; after the last one a row is added.</summary>
    void NextCell(int by)
    {
        var t = _editing!; int cols = t.Data.Cols!.Length, rows = t.Data.Rows!.Length, n = t.Cell.Row * cols + t.Cell.Col + by; EndEdit(); if (n < 0) return;
        if (n >= rows * cols) { t.Cell = (rows - 1, 0); Select(Array.Empty<Stroke>(), [t]); ChangeTable(row: true, add: true); t.Cell = (rows, 0); } else t.Cell = (n / cols, n % cols);
        BeginEdit(t, false);
    }

    // ───────── looks ─────────

    /// <summary>The selected things with words in them.</summary>
    public List<BoardItem> SelectedTexts => _selItems.Where(i => i.CanEdit).ToList();
    public List<BoardItem> SelectedShapes => _selItems.Where(i => i.Data.Kind == BoardItemKind.Shape).ToList();

    /// <summary>Changes the look of the selected texts. With <paramref name="on"/>: a switch, on for all unless all have it.</summary>
    public void Style(Action<BoardItemData> change, Func<BoardItemData, bool>? on = null)
    {
        var t = SelectedTexts; if (t.Count == 0 || Stuck()) return;
        if (on is not null) { bool all = t.All(i => on(i.Data)); t = t.Where(i => on(i.Data) == all).ToList(); }
        Change(t, change);
    }
    /// <summary>Changes any selected items (their outline, how see-through they are, …).</summary>
    public void StyleItems(IReadOnlyList<BoardItem> items, Action<BoardItemData> change) { if (!Stuck()) Change(items, change); }

    void ChangeWhileTyping(Key k)
    {
        var d = _editing!.Data; if (k == Key.B) d.Bold = !d.Bold; else if (k == Key.I) d.Italic = !d.Italic; else d.Underline = !d.Underline; var state = (d.Bold, d.Italic, d.Underline);
        var it = _editing; var was = _editState!; _editing.Apply();
        Undo.Push(() => { (it.Data.Bold, it.Data.Italic, it.Data.Underline) = (was.Bold, was.Italic, was.Underline); it.Apply(); }, () => { (it.Data.Bold, it.Data.Italic, it.Data.Underline) = state; it.Apply(); });
    }

    static BoardItemData? _style; static DrawingAttributes? _inkStyle;
    public static bool HasStyle => _style is not null || _inkStyle is not null;

    /// <summary>Remembers how the selection looks (its first item, or its ink).</summary>
    public void CopyStyle()
    {
        if (!HasSelection) return;
        _style = _selItems.FirstOrDefault()?.Data.Clone(false); _inkStyle = _selStrokes.FirstOrDefault()?.Look; _win.Toast("Look copied: select something else and paste it", null);
    }

    /// <summary>Gives the selection the copied look; what doesn't suit a thing is left out.</summary>
    public void PasteStyle()
    {
        if (!HasSelection || Stuck()) return; if (!HasStyle) { _win.Toast("Copy a look first"); return; }
        var ink = _selStrokes.ToList(); var old = ink.Select(s => s.Look).ToList(); var items = _selItems.ToList(); var before = items.Select(i => i.Data.Clone(false)).ToList(); var s = _style;
        string? line = s is null ? Skin.ToHex(_inkStyle!.Color) : s.Kind == BoardItemKind.Shape ? s.Stroke : s.Kind is BoardItemKind.Connector or BoardItemKind.Text ? s.Color : null; double width = s is null ? _inkStyle!.Width : s.LineWidth; bool lined = s is null || s.Kind is BoardItemKind.Shape or BoardItemKind.Connector;
        var looks = ink.Select(k => _inkStyle is { } l ? k.Look with { Color = l.Color, Width = l.Width, Height = l.Height, IsHighlighter = l.IsHighlighter, StylusTip = l.StylusTip } : line is not null ? k.Look with { Color = Skin.Parse(line, k.Look.Color) } : k.Look).ToList();
        void Ink(bool redo) { for (int i = 0; i < ink.Count; i++) ink[i].Look = redo ? looks[i] : old[i]; }
        Ink(true);
        foreach (var i in items)
        {
            var d = i.Data; bool same = s?.Kind == d.Kind;
            if (same || s is { Kind: BoardItemKind.Shape } && d.Kind == BoardItemKind.Sticky && Skin.Parse(s.Color, Colors.Transparent).A == 255) d.Color = s!.Color; else if (d.Kind is BoardItemKind.Connector or BoardItemKind.Text && line is not null) d.Color = line;
            if (d.Kind == BoardItemKind.Shape && line is not null) { d.Stroke = line; if (s is null && Skin.Parse(d.Color, Colors.Transparent) is { A: > 0 } f) { var c = Skin.Parse(line, Colors.Gray); d.Color = Skin.ToHex(Color.FromArgb(f.A, c.R, c.G, c.B)); } } else if (same && d.Kind == BoardItemKind.Shape) d.Stroke = null;
            if (lined && d.Kind is BoardItemKind.Shape or BoardItemKind.Connector) { d.LineWidth = width; d.Dash = s?.Dash; }
            if (s is null) continue;
            d.Fade = s.Fade;
            if (i.CanEdit && s.Kind is BoardItemKind.Sticky or BoardItemKind.Text or BoardItemKind.Shape) { (d.FontSize, d.Bold, d.Italic, d.Underline, d.Strike, d.Font, d.Align) = (s.FontSize, s.Bold, s.Italic, s.Underline, s.Strike, s.Font, s.Align); if (d.Kind != BoardItemKind.Text && s.Kind != BoardItemKind.Text) d.TextColor = s.TextColor; }
            if (same && d.Kind == BoardItemKind.Connector) (d.Route, d.ArrowStart, d.ArrowEnd) = (s.Route, s.ArrowStart, s.ArrowEnd);
        }
        foreach (var i in items) { i.FitRows(); i.Apply(); }
        Remember(items, before, () => Ink(false), () => Ink(true)); Refresh();
    }

    // ───────── finding words ─────────

    /// <summary>The things whose words hold this, from the top left down.</summary>
    public List<BoardItem> Find(string words) => string.IsNullOrWhiteSpace(words) ? [] : Items.Where(i => LayerOf(LayerId(i)) is { Hidden: false } && !i.Bounds.IsEmpty && (i.Data.Text.Contains(words.Trim(), StringComparison.CurrentCultureIgnoreCase) || i.Data.Url?.Contains(words.Trim(), StringComparison.OrdinalIgnoreCase) == true)).OrderBy(i => Math.Round(i.Bounds.Y / 200)).ThenBy(i => i.Bounds.X).ToList();

    /// <summary>Shows a thing in the middle of the view, near enough to read, and selects it.</summary>
    public void Reveal(BoardItem it)
    {
        Tool = BoardTool.Select; var b = it.Bounds; double read = it.Data.FontSize * _vp.Scale;
        if (read < 12) _vp.Scale = Math.Clamp(16 / Math.Max(1, it.Data.FontSize), BoardViewport.MinScale, BoardViewport.MaxScale); else if (b.Width * _vp.Scale > Bounds.Width || b.Height * _vp.Scale > Bounds.Height) _vp = BoardViewport.Fit(b.X, b.Y, b.Width, b.Height, Bounds.Width, Bounds.Height, 80, 2);
        CenterOn(b.Center); Select(Array.Empty<Stroke>(), Editable(it) ? [it] : []);
    }

    // ───────── pictures ─────────

    /// <summary>Shows only part of a picture (null: all of it again); what's left keeps its size on the board.</summary>
    public void CropPicture(BoardItem it, double[]? crop)
    {
        if (Stuck()) return;
        Change([it], d =>
        {
            var o = d.Crop ?? [0, 0, 0, 0]; var n = crop ?? [0, 0, 0, 0]; double fw = d.W / (1 - o[0] - o[2]), fh = d.H / (1 - o[1] - o[3]), w = fw * (1 - n[0] - n[2]), h = fh * (1 - n[1] - n[3]); var c = (d.X + d.W / 2, d.Y + d.H / 2);
            // The part that stays also stays where it was.
            var (mx, my) = BoardTurn.About((d.X + (n[0] - o[0]) * fw + w / 2, d.Y + (n[1] - o[1]) * fh + h / 2), c, d.Turn);
            d.W = w; d.H = h; d.X = mx - w / 2; d.Y = my - h / 2; d.Crop = n.All(v => v < 0.0005) ? null : n;
        });
    }

    // ───────── the user's own things ─────────

    /// <summary>The selection as a small board of its own, ready to be written (to be used again later).</summary>
    internal BoardSnapshot Keepsake(string path, string name)
    {
        EndEdit(); SettleMove(); var items = WithInnerConnectors(_selItems); var ink = _selStrokes.ToList(); var doc = new BoardDoc { Name = name, Items = items.Select(i => i.Data.Clone(false)).ToList() }; doc.Layers.Clear(); BoardFormat.Upgrade(doc); foreach (var d in doc.Items) d.Layer = doc.Layers[0].Id;
        var one = doc.Layers[0].Id; var images = items.Where(i => i.Data.Image is not null && i.ImageBytes is not null).ToDictionary(i => i.Data.Image!, i => i.ImageBytes!); var copies = ink.Select(s => { var c = s.Clone(); c.Layer = one; return c; }).ToList();
        return new BoardSnapshot(path, BoardStore.ToJson(doc), copies.Select(s => new Isf.Item(s.Shape, s.Layer, s.Extras)).ToList(), images, new ThumbHolder(), BoardRenderer.Thumbnail(SelectionBounds(), BoardColor, BoardRenderer.Plain(items), copies, doc.Layers));
    }

    /// <summary>Puts everything of a small board in the middle of the view, selected.</summary>
    internal void InsertBoard(LoadedBoard b)
    {
        if (!CheckActiveLayer()) return; EndEdit();
        var ink = b.Strokes.Clone(); foreach (var s in ink) s.Layer = ActiveLayer.Id;
        var items = CloneItems(b.Doc.Items.Select(d => new BoardItem(d, d.Image is { } n && b.Images.TryGetValue(n, out var f) ? f : null, d.Image is { } m && b.Pictures.TryGetValue(m, out var pic) ? pic : null)).ToList(), ink); foreach (var i in items) { i.Data.Layer = ActiveLayer.Id; i.LightBoard = P.IsLight; }
        PlaceCopies(ink, items, ToWorld(new Point(Bounds.Width / 2, Bounds.Height / 2)));
    }

    // ───────── scenes ─────────

    public event Action? ScenesChanged;
    public IReadOnlyList<BoardScene> Scenes => (IReadOnlyList<BoardScene>?)Doc.Scenes ?? [];

    /// <summary>Changes the list of scenes as one undo step.</summary>
    public void ChangeScenes(Action<List<BoardScene>> change)
    {
        var before = Scenes.Select(s => s.Clone()).ToList(); var after = Scenes.Select(s => s.Clone()).ToList(); change(after);
        void Set(List<BoardScene> l) { Doc.Scenes = l.Count == 0 ? null : l.Select(s => s.Clone()).ToList(); _overlay.InvalidateVisual(); ScenesChanged?.Invoke(); }
        Set(after); Undo.Push(() => Set(before), () => Set(after));
    }

    /// <summary>A scene of the selection, or of what's on screen.</summary>
    public void AddScene()
    {
        var v = ViewWorld; var r = HasSelection ? SelectionBounds().Inflate(24 / _vp.Scale) : new Rect(v.X, v.Y, v.W, v.H);
        int n = 1; while (Scenes.Any(s => s.Name == "Scene " + n)) n++;
        ChangeScenes(l => l.Add(new BoardScene { Name = "Scene " + n, X = r.X, Y = r.Y, W = r.Width, H = r.Height }));
    }

    bool _showScenes;
    /// <summary>The scenes' frames are drawn on the board (while their list is open).</summary>
    public bool ShowScenes { get => _showScenes; set { _showScenes = value; _overlay.InvalidateVisual(); } }

    /// <summary>The board is being presented: nothing on it can be changed, and a press goes on to the next scene.</summary>
    public bool Presenting { get; private set; }
    BoardViewport _beforePresenting; Rect _stage; DispatcherTimer? _glide;
    public event Action<int>? PresentStep;
    readonly List<(Point P, long At)> _laser = new(); DispatcherTimer? _laserFade; public bool Laser { get; set; }

    public void Present(bool on)
    {
        if (Presenting == on) return; EndEdit(); ClearSelection(); if (_owner is not null) CancelGesture(); _laser.Clear(); _glide?.Stop();
        if (on) { _beforePresenting = _vp; Presenting = true; Cursor = Cursors.Arrow; } else { Presenting = false; Laser = false; _stage = Rect.Empty; _vp = _beforePresenting; UpdateCursor(); ApplyView(save: false); }
    }

    /// <summary>Fills the view with an area of the board, gliding there.</summary>
    public void Show(Rect area, bool glide)
    {
        if (area.IsEmpty || Bounds.Width < 1) return; _glide?.Stop(); _stage = area;
        double k = Math.Clamp(Math.Min(Bounds.Width / Math.Max(1, area.Width), Bounds.Height / Math.Max(1, area.Height)), BoardViewport.MinScale, BoardViewport.MaxScale); var from = ToWorld(new Point(Bounds.Width / 2, Bounds.Height / 2)); double was = _vp.Scale; var to = area.Center;
        void At(double t) { double s = was * Math.Pow(k / was, t); double u = Math.Abs(k - was) < 1e-9 ? t : (1 / s - 1 / was) / (1 / k - 1 / was); var c = from + (to - from) * u; _vp = new BoardViewport(s, Bounds.Width / 2 - c.X * s, Bounds.Height / 2 - c.Y * s); ApplyView(save: false); }
        if (!glide || MacApp.Headless) { At(1); return; }
        long begin = System.Diagnostics.Stopwatch.GetTimestamp(); _glide = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _glide.Tick += (_, _) => { double t = Math.Min(1, System.Diagnostics.Stopwatch.GetElapsedTime(begin).TotalMilliseconds / 420); At(t * t * (3 - 2 * t)); if (t >= 1) _glide?.Stop(); }; _glide.Start();
    }

    void PresentPressed(Point p, bool back) { if (!Laser) PresentStep?.Invoke(back ? -1 : 1); }
    void PresentMoved(Point p)
    {
        if (!Laser) return; _laser.Add((p, System.Diagnostics.Stopwatch.GetTimestamp())); _overlay.InvalidateVisual();
        // The trail fades, and the timer ends with it.
        if (_laserFade is null) { _laserFade = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) }; _laserFade.Tick += (_, _) => { if (_laser.Count > 1) _laser.RemoveAll(x => x != _laser[^1] && System.Diagnostics.Stopwatch.GetElapsedTime(x.At).TotalMilliseconds > 400); if (_laser.Count <= 1) _laserFade!.Stop(); _overlay.InvalidateVisual(); }; }
        _laserFade.Start();
    }

    // ───────── drawing the helpers ─────────

    void DrawHandles(DrawingContext dc, SolidColorBrush accent)
    {
        // (The accent is black on a light board and white on a dark one.)
        IBrush white = P.IsLight ? Brushes.White : Brushes.Black;
        if (Presenting)
        {
            // What lies outside the scene is covered.
            var r = ToScreen(_stage); var b = Bounds.Size; var cover = Brushes.Black;
            if (!_stage.IsEmpty && _glide?.IsEnabled != true) { if (r.X > 1) dc.DrawRectangle(cover, null, new Rect(0, 0, r.X, b.Height)); if (r.Right < b.Width - 1) dc.DrawRectangle(cover, null, new Rect(r.Right, 0, b.Width - r.Right, b.Height)); if (r.Y > 1) dc.DrawRectangle(cover, null, new Rect(0, 0, b.Width, r.Y)); if (r.Bottom < b.Height - 1) dc.DrawRectangle(cover, null, new Rect(0, r.Bottom, b.Width, b.Height - r.Bottom)); }
            for (int i = 1; i < _laser.Count; i++) dc.DrawLine(new Pen(new SolidColorBrush(Color.FromArgb((byte)(200 * i / _laser.Count), 0xFF, 0x2D, 0x2D)), 5 * i / _laser.Count + 1, null, PenLineCap.Round), _laser[i - 1].P, _laser[i].P);
            if (Laser && _laser.Count > 0) { dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(0x55, 0xFF, 0x2D, 0x2D)), null, _laser[^1].P, 11, 11); dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(0xFF, 0x2D, 0x2D)), new Pen(Brushes.White, 1.5), _laser[^1].P, 5, 5); }
            return;
        }
        if (_showScenes) foreach (var s in Scenes)
        {
            var r = ToScreen(new Rect(s.X, s.Y, s.W, s.H)); dc.DrawRoundedRectangle(null, new Pen(accent, 2), r, 8, 8);
            using var t = new TextLayout(s.Name, new Typeface(Skin.UiFont, FontStyle.Normal, FontWeight.SemiBold), 13, accent); t.Draw(dc, new Point(r.X + 4, r.Y - t.Height - 4));
        }
        var line = new Pen(new SolidColorBrush(Color.FromRgb(0xFF, 0x2D, 0x78)), 1);
        foreach (var l in _snapLines)
        {
            var (a, b) = l.Upright ? (new Point(l.At, l.From), new Point(l.At, l.To)) : (new Point(l.From, l.At), new Point(l.To, l.At)); var (p, q) = (ToScreen(a), ToScreen(b)); dc.DrawLine(line, p, q);
            if (l.Gap) { var side = l.Upright ? new Vector(5, 0) : new Vector(0, 5); dc.DrawLine(line, p - side, p + side); dc.DrawLine(line, q - side, q + side); }
        }
        if (_linkTarget is { } target)
        {
            var o = BoardTurn.Outline(target.Data, Br(target.Box)).Select(p => ToScreen(new Point(p.X, p.Y))).ToArray(); dc.DrawGeometry(null, new Pen(accent, 3), BoardItem.Lines([(o, true)]));
        }
        if (_g is Gesture.Lasso or Gesture.Link || !HasSelection || IsEditing) return;
        if (Frozen) { var b = ToScreen(SelectionBounds()); var at = new Point(b.Right, b.Bottom); dc.DrawEllipse(white, new Pen(accent, 2), at, 12, 12); dc.DrawRoundedRectangle(accent, null, new Rect(at.X - 5, at.Y - 1.5, 10, 7.5), 1.5, 1.5); dc.DrawGeometry(null, new Pen(accent, 1.7), new EllipseGeometry(new Rect(at.X - 3, at.Y - 6, 6, 8))); return; }
        if (OneLine is { Route.Count: > 1 } c) { foreach (var p in new[] { c.Route[0], c.Route[^1] }) dc.DrawEllipse(white, new Pen(accent, 2.5), ToScreen(p), 8, 8); return; }
        if (Turned is not null) dc.DrawGeometry(null, new Pen(accent, 1.5) { DashStyle = DashStyle.Dash }, BoardItem.Lines([([OnBox(-1, -1, -6, -6), OnBox(1, -1, 6, -6), OnBox(1, 1, 6, 6), OnBox(-1, 1, -6, 6)], true)]));
        if (_g == Gesture.Move) return;
        if (HasDots && _g == Gesture.None) foreach (var s in Sides) dc.DrawEllipse(accent, new Pen(white, 1.5), Dot(s), 6, 6);
        if (CanTurn && _g is Gesture.None or Gesture.Turn)
        {
            var t = TurnHandle; dc.DrawEllipse(white, new Pen(accent, 2), t, 11, 11); var arc = new StreamGeometry(); using (var g = arc.Open()) { g.BeginFigure(t + new Vector(4.5, -2.5), false); g.ArcTo(t + new Vector(4.5, 2.5), new Size(5, 5), 0, true, SweepDirection.CounterClockwise); g.EndFigure(false); }
            dc.DrawGeometry(null, new Pen(accent, 1.8, null, PenLineCap.Round), arc); dc.DrawGeometry(accent, null, BoardItem.Lines([([t + new Vector(6.8, -5.2), t + new Vector(6.4, -0.6), t + new Vector(2.6, -3)], true)]));
            if (_g == Gesture.Turn) { double angle = One?.Data.Turn ?? _turnBy; using var words = new TextLayout($"{Math.Round(angle)}°", new Typeface(Skin.UiFont, FontStyle.Normal, FontWeight.SemiBold), 13, Skin.OnAccent); var at = t + new Vector(-words.Width / 2, 18); dc.DrawRectangle(Skin.AccentBrush, null, new Rect(at.X - 7, at.Y - 2, words.Width + 14, words.Height + 4), 8, 8); words.Draw(dc, at); }
        }
        foreach (var (x, y) in Handles()) { double r = (x, y) == (1, 1) ? 11 : x != 0 && y != 0 ? 7 : 5.5; dc.DrawEllipse(white, new Pen(accent, r > 10 ? 2.5 : 2), OnBox(x, y), r, r); }
    }
}
