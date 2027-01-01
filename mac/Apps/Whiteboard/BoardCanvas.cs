using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using System.IO;
using Arctolite.Core.Apps.Whiteboard;
using Arctolite.Services;

namespace Arctolite.UI.Whiteboard;

/// <summary>The whiteboard's tools.</summary>
public enum BoardTool { Select, Pen, Highlighter, Eraser, Shape, Text, Sticky, Hand }

/// <summary>
/// The endless board: ink, sticky notes, text boxes and pictures on a canvas you can pan and zoom (2% – 2000%).
/// Input comes from four places and is handled so each behaves as you'd expect:
/// <list type="bullet">
/// <item>Mouse and trackpad: a press uses the tool, the middle button (or Space + drag) pans, two fingers pan, pinching
/// (or ⌘ + scroll) zooms at the pointer.</item>
/// <item>Pen tablets: draw with pressure and tilt; the eraser end erases; while the pen is near, touches are ignored.</item>
/// <item>A touchscreen: one finger draws (when "Draw with finger" is on) or pans; two fingers pan and pinch-zoom.</item>
/// </list>
/// Finished ink is shown by one <see cref="InkSurface"/> a layer, what's being drawn by <see cref="LiveInk"/> above it.
/// Every change goes on the undo stack.
/// </summary>
public sealed partial class BoardCanvas : Grid
{
    readonly AppWindow _win;
    readonly WhiteboardSettings _s;
    readonly PatternLayer _pattern;
    /// <summary>One view per layer (items, then ink), bottom first.</summary>
    readonly Panel _world = new() { ClipToBounds = false };
    readonly Dictionary<string, LayerView> _views = new();
    readonly Dictionary<Stroke, LayerView> _shownIn = new();
    /// <summary>Each stroke's place in the board's drawing order.</summary>
    readonly Dictionary<Stroke, double> _order = new();
    double _nextOrder;
    BoardRect _realized = BoardRect.Empty;
    readonly OverlayLayer _overlay;
    BoardViewport _vp = BoardViewport.Identity;

    public StrokeCollection Strokes { get; private set; } = new();
    public List<BoardItem> Items { get; } = new();
    public BoardDoc Doc { get; private set; } = new();
    public UndoStack Undo { get; } = new(300);

    BoardTool _tool = BoardTool.Pen;
    public BoardTool Tool
    {
        get => _tool;
        set
        {
            if (_tool == value) return;
            EndEdit();
            if (value is not BoardTool.Select) ClearSelection();
            _tool = value;
            UpdateCursor();
            _overlay.InvalidateVisual();
            ToolChanged?.Invoke();
        }
    }

    /// <summary>Raised on every change worth saving (content or view).</summary>
    public event Action? Changed;
    public event Action? ViewChanged;
    public event Action? SelectionChanged;
    public event Action? ToolChanged;
    /// <summary>Raised the first time a pen touches this board in this session.</summary>
    public event Action? PenDetected;

    public double Zoom => _vp.Scale;

    public BoardCanvas(AppWindow win, WhiteboardSettings settings)
    { UI.Touch.SetFingers(this, () => { if (_owner is not null && _owner.StartsWith('t')) CancelGesture(); });
        _win = win;
        _s = settings;
        ClipToBounds = true;
        Background = Brushes.Transparent;
        Focusable = true;
        DragDrop.SetAllowDrop(this, true);
        _pattern = new PatternLayer(this);
        _overlay = new OverlayLayer(this);
        Children.Add(_pattern);
        Children.Add(_world);
        Children.Add(_overlay);
        BoardFormat.Upgrade(Doc);
        HookStrokes(null, Strokes);
        RebuildLayers();

        _holdTimer.Tick += (_, _) => { _holdTimer.Stop(); SnapHeldStroke(); };
        Undo.Changed += () => { PruneSelection(); Changed?.Invoke(); };
        SizeChanged += (_, e) =>
        {
            if (e.NewSize.Width <= 0 || e.NewSize.Height <= 0) return;
            if (_pendingView && e.NewSize.Width > 0 && e.NewSize.Height > 0) { _pendingView = false; ApplyLoadedView(); return; }
            // Keep the centre where it was when the window resizes.
            if (e.PreviousSize.Width > 0 && e.PreviousSize.Height > 0)
                _vp.Pan((e.NewSize.Width - e.PreviousSize.Width) / 2, (e.NewSize.Height - e.PreviousSize.Height) / 2);
            ApplyView(save: false);
        };

        // (Seen before the items: only an open editor gets its own presses.)
        AddHandler(PointerPressedEvent, OnPressed, RoutingStrategies.Tunnel);
        AddHandler(PointerMovedEvent, OnMoved, RoutingStrategies.Tunnel);
        AddHandler(PointerReleasedEvent, OnReleased, RoutingStrategies.Tunnel);
        PointerCaptureLost += (_, e) => OnLost(e.Pointer);
        PointerExited += (_, e) => { if (e.Pointer.Type == PointerType.Pen) _penInRange = false; _hover = null; _overlay.InvalidateVisual(); };
        AddHandler(PointerWheelChangedEvent, OnWheel, RoutingStrategies.Tunnel);
        AddHandler(PointerTouchPadGestureMagnifyEvent, (_, e) =>
        {
            e.Handled = true;
            var p = e.GetPosition(this);
            _vp.ZoomAt(Math.Clamp(1 + (e.Delta.X != 0 ? e.Delta.X : e.Delta.Y), 0.2, 5), p.X, p.Y);
            ApplyView();
        });
        AddHandler(DragDrop.DragOverEvent, (_, e) => { e.DragEffects = e.DataTransfer.Contains(DataFormat.File) || e.DataTransfer.Contains(DataFormat.Text) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; });
        AddHandler(DragDrop.DropEvent, OnDrop);
        // On a screen of another kind the tiles are drawn for its pixels.
        AttachedToVisualTree += (_, _) => { if (TopLevel.GetTopLevel(this) is { } t) t.ScalingChanged += (_, _) => ApplyView(save: false); };
        UpdateCursor();
    }

    public AppPalette P => _win.P;

    // ───────── loading ─────────

    /// <summary>Shows a board (replacing whatever was here) and fixes ink colours for the current look.</summary>
    public void Load(BoardDoc doc, StrokeCollection strokes, IReadOnlyDictionary<string, byte[]> images, IReadOnlyDictionary<string, Bitmap>? pictures = null)
    {
        EndEdit();
        ClearSelection();
        BoardFormat.Upgrade(doc);
        Doc = doc;
        var old = Strokes;
        Strokes = strokes;
        Items.Clear();
        // Ink from before layers (or from a layer that's gone) goes on the bottom layer, for good.
        var ids = new HashSet<string>(doc.Layers.Select(l => l.Id));
        foreach (var s in strokes) if (s.Layer is not { } id || !ids.Contains(id)) s.Layer = doc.Layers[0].Id;
        HookStrokes(old, strokes);
        foreach (var d in doc.Items)
        {
            byte[]? bytes = d.Image is { } name && images.TryGetValue(name, out var b) ? b : null;
            var item = new BoardItem(d, bytes, d.Image is { } n && pictures is not null && pictures.TryGetValue(n, out var pic) ? pic : null);
            item.OnApplied = ItemApplied;
            Items.Add(item);
        }
        RebuildLayers();
        FixContrast();
        Undo.Clear();
        // A hidden canvas has no size yet: the view is set up once it's shown.
        if (Bounds.Width > 0 && Bounds.Height > 0 && IsVisible) ApplyLoadedView();
        else _pendingView = true;
    }

    bool _pendingView;

    void ApplyLoadedView()
    {
        if (Doc.Zoom > 0 && (Doc.ViewX != 0 || Doc.ViewY != 0 || Doc.Zoom != 1))
        {
            // The saved view is the world point at the centre of the screen and the zoom.
            _vp = new BoardViewport(Doc.Zoom, 0, 0);
            _vp.OffsetX = Bounds.Width / 2 - Doc.ViewX * _vp.Scale;
            _vp.OffsetY = Bounds.Height / 2 - Doc.ViewY * _vp.Scale;
        }
        else if (Items.Count > 0 || Strokes.Count > 0) { FitToContent(); return; }
        else _vp = new BoardViewport(1, Bounds.Width / 2, Bounds.Height / 2);
        ApplyView(save: false);
    }

    /// <summary>
    /// Copies the board into a snapshot for saving (UI thread, quickly: the ink's shapes never change, so they are only
    /// listed; writing them out happens elsewhere).
    /// </summary>
    /// <param name="thumb">Whether a new thumbnail is worth its time.</param>
    internal BoardSnapshot Snapshot(string path, ThumbHolder holder, bool thumb)
    {
        EndEdit(commitOnly: true);
        SettleMove();
        if (Bounds.Width > 0 && !_pendingView && !Presenting)
        {
            var (cx, cy) = _vp.ToWorld(Bounds.Width / 2, Bounds.Height / 2);
            Doc.ViewX = cx; Doc.ViewY = cy; Doc.Zoom = _vp.Scale;
        }
        Doc.Items = Items.Select(i => i.Data).ToList();
        Doc.Version = BoardFormat.CurrentVersion;
        Doc.Modified = DateTime.Now;
        var ink = new Isf.Item[Strokes.Count];
        // The stroke being drawn is in it too, so a crash in the middle of a long one loses little.
        for (int i = 0; i < ink.Length; i++) ink[i] = new Isf.Item(Strokes[i].Shape, Strokes[i].Layer, Strokes[i].Extras);
        var images = new Dictionary<string, byte[]>();
        foreach (var it in Items) if (it.Data.Image is { } n && it.ImageBytes is { } b) images[n] = b;
        Func<byte[]?>? make = null;
        if (thumb) try { make = BoardRenderer.Thumbnail(ContentBounds(), BoardColor, BoardRenderer.Plain(Items), Strokes, Doc.Layers); }
            catch (Exception ex) { Log.Warn("Whiteboard thumbnail: " + ex.GetType().Name); }
        return new BoardSnapshot(path, BoardStore.ToJson(Doc), ink, images, holder, make);
    }

    /// <summary>A template's things, in the words of a Mac.</summary>
    public static TemplateContent Template(BoardTemplate t)
    {
        var c = BoardTemplates.Build(t, DateTime.Today);
        foreach (var i in c.Items) i.Text = i.Text.Replace("Double-tap", "Double-click");
        return c;
    }

    public bool IsEmpty => Items.Count == 0 && Strokes.Count == 0;

    // ───────── look ─────────

    public Color BoardColor => P.IsLight ? Colors.White : P.Solid.Color;

    /// <summary>Recolours for a new look: pure black ink becomes white on a dark board (and back), so nothing disappears.</summary>
    public void ApplyLook()
    {
        FixContrast();
        _pattern.InvalidateVisual();
        _overlay.InvalidateVisual();
    }

    void FixContrast()
    {
        Color from = P.IsLight ? Colors.White : Colors.Black, to = P.IsLight ? Colors.Black : Colors.White;
        // Shaded (tilted-pencil) strokes are the same colour with less opacity: they swap too, keeping their opacity.
        foreach (var s in Strokes)
        {
            var c = s.Look.Color;
            if (c.R == from.R && c.G == from.G && c.B == from.B && c.A > 0 && !s.Look.IsHighlighter) s.Look = s.Look with { Color = Color.FromArgb(c.A, to.R, to.G, to.B) };
        }
        foreach (var it in Items)
        {
            if (it.Data.Kind == BoardItemKind.Text && Skin.Parse(it.Data.Color, to) == from) it.Data.Color = Skin.ToHex(to);
            if (it.LightBoard != P.IsLight || it.Data.Kind == BoardItemKind.Text) { it.LightBoard = P.IsLight; it.Apply(); }
        }
    }

    /// <summary>A colour setting as a colour ("auto" is black on a light board, white on a dark one).</summary>
    public Color Resolve(string setting) => setting == "auto" ? (P.IsLight ? Colors.Black : Colors.White) : Skin.Parse(setting, Colors.Black);

    // ───────── view ─────────

    void ApplyView(bool save = true)
    {
        // Drawn on whole pixels, so that pictures of the ink stay sharp and everything moves together.
        double px = Pixels;
        _drawn = _vp;
        _drawn.OffsetX = Math.Round(_vp.OffsetX * px) / px; _drawn.OffsetY = Math.Round(_vp.OffsetY * px) / px;
        var m = new Matrix(_drawn.Scale, 0, 0, _drawn.Scale, _drawn.OffsetX, _drawn.OffsetY);
        foreach (var v in _views.Values) v.Show(_drawn, m, px);
        Recull();
        if (_drawn.Scale != _patternDrawn.Scale || _drawn.OffsetX != _patternDrawn.OffsetX || _drawn.OffsetY != _patternDrawn.OffsetY || Bounds.Size != _patternSize) { _patternDrawn = _drawn; _patternSize = Bounds.Size; _pattern.InvalidateVisual(); }
        _overlay.InvalidateVisual();
        ViewChanged?.Invoke();
        if (save) _viewDirty = true;
    }

    /// <summary>The view as it's drawn (offsets on whole device pixels), and the one the paper was last drawn for.</summary>
    BoardViewport _drawn = BoardViewport.Identity, _patternDrawn;
    Size _patternSize;
    double Pixels => TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;

    bool _viewDirty;
    /// <summary>True (once) when the view moved since the last call: the window saves the view with the next save.</summary>
    public bool TakeViewDirty() { var d = _viewDirty; _viewDirty = false; return d; }

    public Point ToWorld(Point screen) { var (x, y) = _vp.ToWorld(screen.X, screen.Y); return new Point(x, y); }
    public Point ToScreen(Point world) { var (x, y) = _vp.ToScreen(world.X, world.Y); return new Point(x, y); }
    public Rect ToScreen(Rect world) => world.IsEmpty ? Rect.Empty : new Rect(ToScreen(world.TopLeft), ToScreen(world.BottomRight));

    /// <summary>The pan and zoom (for the background pattern).</summary>
    public BoardViewport Viewport => _drawn;

    /// <summary>Moves the board by a screen distance (a sideways touchpad swipe, the minimap).</summary>
    public void PanBy(double dx, double dy) { _vp.Pan(dx, dy); ApplyView(); }

    /// <summary>Puts the world point <paramref name="w"/> in the middle of the view (the minimap).</summary>
    public void CenterOn(Point w)
    {
        var (sx, sy) = _vp.ToScreen(w.X, w.Y);
        _vp.Pan(Bounds.Width / 2 - sx, Bounds.Height / 2 - sy);
        ApplyView();
    }

    /// <summary>The part of the board the view shows, in world coordinates.</summary>
    public BoardRect ViewWorld => ViewCulling.ViewOf(_vp, Bounds.Width, Bounds.Height);

    // ───────── virtualised drawing ─────────

    static BoardRect Br(Rect r) => r.IsEmpty ? BoardRect.Empty : new BoardRect(r.X, r.Y, r.Width, r.Height);

    /// <summary>Follows a (new) stroke collection: every stroke goes to its layer's surface, which finds and draws the ones in view.</summary>
    void HookStrokes(StrokeCollection? old, StrokeCollection now)
    {
        if (old is not null)
        {
            old.StrokesChanged -= OnStrokesChanged;
            foreach (var s in old) s.Invalidated -= OnStrokeInvalidated;
        }
        _order.Clear();
        foreach (var v in _views.Values) v.Clear();
        _shownIn.Clear();
        _nextOrder = 0;
        foreach (var s in now)
        {
            s.Invalidated += OnStrokeInvalidated;
            _order[s] = _nextOrder++;
        }
        now.StrokesChanged += OnStrokesChanged;
        _realized = BoardRect.Empty;
    }

    void OnStrokesChanged(IReadOnlyList<Stroke> removed, IReadOnlyList<Stroke> added)
    {
        // Erasing part of a stroke replaces it with its pieces, in its place in the drawing order.
        double? inherit = removed.Count > 0 && added.Count > 0 && _order.TryGetValue(removed[0], out var o) ? o : null;
        foreach (var s in removed)
        {
            s.Invalidated -= OnStrokeInvalidated;
            _order.Remove(s);
            if (_shownIn.Remove(s, out var v)) v.Ink.Remove(s);
        }
        int i = 0;
        foreach (var s in added)
        {
            s.Invalidated -= OnStrokeInvalidated;
            s.Invalidated += OnStrokeInvalidated;
            _order[s] = inherit is { } k ? k + 1e-6 * ++i : _nextOrder++;
            UpdateStroke(s);
        }
    }

    void OnStrokeInvalidated(Stroke s) { if (_order.ContainsKey(s)) UpdateStroke(s); }

    /// <summary>Gives a stroke to its layer's surface again (the one being drawn stays above until it's finished).</summary>
    void UpdateStroke(Stroke s)
    {
        if (s == _stroke) return;
        var view = ViewFor(s);
        if (_shownIn.TryGetValue(s, out var now) && now != view) { now.Ink.Remove(s); _shownIn.Remove(s); }
        if (view is null) return;
        _shownIn[s] = view;
        view.Ink.Set(s, _order[s]);
    }

    /// <summary>
    /// Realises the part of the board around the view: items far from it are collapsed (not measured or drawn). Runs only
    /// when the view leaves the realised area (see <see cref="ViewCulling"/>).
    /// </summary>
    void Recull(bool force = false)
    {
        if (Bounds.Width <= 0 || Bounds.Height <= 0) return;
        var view = ViewWorld;
        if (!force && !ViewCulling.NeedsRecull(view, _realized)) return;
        _realized = ViewCulling.Realize(view);
        foreach (var it in Items) CullItem(it);
    }

    /// <summary>The strokes near an area, on every layer.</summary>
    IEnumerable<Stroke> StrokesNear(BoardRect area) => _views.Values.SelectMany(v => v.Ink.Query(area)).OrderBy(s => _order.TryGetValue(s, out var k) ? k : double.MaxValue);

    void CullItem(BoardItem it)
    {
        bool show = it == _editing || _selItems.Contains(it) || Br(it.Bounds).Intersects(_realized);
        if (it.Element.IsVisible != show) it.Element.IsVisible = show;
    }

    /// <summary>How many items are drawn right now (for the checks).</summary>
    public int RealizedItems => Items.Count(i => i.Element.IsVisible);
    /// <summary>True while ink is still being drawn on other threads or something waits to be shown (for the checks).</summary>
    public bool Busy => _views.Values.Any(v => v.Data is { Hidden: false } && v.Ink.Busy);

    // ───────── layers ─────────

    /// <summary>A layer on screen: its items, then its ink (only the strokes near the view).</summary>
    sealed class LayerView
    {
        public readonly BoardLayerData Data;
        public readonly Panel Root = new() { ClipToBounds = false };
        public readonly Canvas ItemCanvas = new() { RenderTransformOrigin = RelativePoint.TopLeft };
        public readonly LiveInk Live = new();
        public readonly InkSurface Ink;
        readonly MatrixTransform _at = new();

        public LayerView(BoardLayerData data)
        {
            Data = data;
            Ink = new InkSurface();
            ItemCanvas.RenderTransform = _at;
            Root.Children.Add(ItemCanvas); Root.Children.Add(Ink); Root.Children.Add(Live);
            Root.IsVisible = !data.Hidden;
        }
        public void Show(BoardViewport vp, Matrix m, double pixels) { _at.Matrix = m; Ink.Show(vp, pixels); Live.Show(vp); }
        public void Clear() { ItemCanvas.Children.Clear(); Ink.Clear(); Live.Clear(); }
    }

    /// <summary>Raised when layers are added, removed, renamed, reordered, hidden, locked or made active.</summary>
    public event Action? LayersChanged;

    public IReadOnlyList<BoardLayerData> Layers => Doc.Layers;

    public BoardLayerData ActiveLayer => Doc.Layers.FirstOrDefault(l => l.Id == Doc.ActiveLayer) ?? Doc.Layers[^1];

    string LayerId(Stroke s) => BoardLayers.Resolve(Doc.Layers, s.Layer);
    string LayerId(BoardItem it) => BoardLayers.Resolve(Doc.Layers, it.Data.Layer);
    LayerView? ViewFor(Stroke s) => _views.TryGetValue(LayerId(s), out var v) ? v : null;
    LayerView? ViewFor(BoardItem it) => _views.TryGetValue(LayerId(it), out var v) ? v : null;

    BoardLayerData? LayerOf(string id) => Doc.Layers.FirstOrDefault(l => l.Id == id);

    /// <summary>On a layer that's shown and not locked (so it can be selected, erased and moved).</summary>
    bool Editable(Stroke s) => LayerOf(LayerId(s)) is { Hidden: false, Locked: false };
    bool Editable(BoardItem it) => LayerOf(LayerId(it)) is { Hidden: false, Locked: false };

    /// <summary>The layer new things go on can take them; otherwise says why not.</summary>
    bool CheckActiveLayer()
    {
        var l = ActiveLayer;
        if (!l.Hidden && !l.Locked) return true;
        _win.Toast($"“{l.Name}” is {(l.Hidden ? "hidden" : "locked")}: pick another layer, or {(l.Hidden ? "show" : "unlock")} it", "Layers", () => LayersRequested?.Invoke());
        return false;
    }

    /// <summary>The window opens its layers card (from a toast).</summary>
    public event Action? LayersRequested;

    /// <summary>Builds every layer's view again (after any change to the layers or to which layer things are on).</summary>
    void RebuildLayers()
    {
        SettleMove();
        foreach (var v in _views.Values) v.Clear();
        _views.Clear();
        _shownIn.Clear();
        _world.Children.Clear();
        double px = Pixels;
        foreach (var l in Doc.Layers)
        {
            var v = new LayerView(l);
            _views[l.Id] = v;
            v.Show(_drawn, new Matrix(_drawn.Scale, 0, 0, _drawn.Scale, _drawn.OffsetX, _drawn.OffsetY), px);
            _world.Children.Add(v.Root);
        }
        foreach (var s in Strokes) UpdateStroke(s);
        foreach (var it in Items) ViewFor(it)?.ItemCanvas.Children.Add(it.Element);
        UpdateAllConnectors();
        _realized = BoardRect.Empty;
        Recull(force: true);
        LayersChanged?.Invoke();
    }

    (List<BoardLayerData> layers, string? active) SnapshotLayers() => (BoardLayers.Copy(Doc.Layers), Doc.ActiveLayer);

    void RestoreLayers((List<BoardLayerData> layers, string? active) state)
    {
        Doc.Layers = BoardLayers.Copy(state.layers);
        Doc.ActiveLayer = state.active;
    }

    /// <summary>Makes a change to the layer list as one undo step.</summary>
    void ChangeLayers(Action change)
    {
        EndEdit();
        var before = SnapshotLayers();
        change();
        var after = SnapshotLayers();
        RebuildLayers();
        DropUneditableSelection();
        Undo.Push(() => { RestoreLayers(before); RebuildLayers(); DropUneditableSelection(); }, () => { RestoreLayers(after); RebuildLayers(); DropUneditableSelection(); });
    }

    void DropUneditableSelection()
    {
        if (!HasSelection) return;
        Select(_selStrokes.Where(Editable).ToList(), _selItems.Where(Editable).ToList());
    }

    /// <summary>Adds a layer above the active one and makes it active.</summary>
    public void AddLayer()
    {
        ChangeLayers(() =>
        {
            var l = new BoardLayerData { Name = BoardLayers.NextName(Doc.Layers) };
            int at = Doc.Layers.FindIndex(x => x.Id == ActiveLayer.Id);
            Doc.Layers.Insert(at < 0 ? Doc.Layers.Count : at + 1, l);
            Doc.ActiveLayer = l.Id;
        });
    }

    public void RenameLayer(string id, string name)
    {
        if (LayerOf(id) is not { } l || string.IsNullOrWhiteSpace(name) || l.Name == name.Trim()) return;
        ChangeLayers(() => LayerOf(id)!.Name = name.Trim());
    }

    public void MoveLayer(string id, int delta)
    {
        var test = BoardLayers.Copy(Doc.Layers);
        if (!BoardLayers.Move(test, id, delta)) return;
        ChangeLayers(() => BoardLayers.Move(Doc.Layers, id, delta));
    }

    public void SetLayerHidden(string id, bool hidden)
    {
        if (LayerOf(id) is not { } l || l.Hidden == hidden) return;
        ChangeLayers(() => LayerOf(id)!.Hidden = hidden);
    }

    public void SetLayerLocked(string id, bool locked)
    {
        if (LayerOf(id) is not { } l || l.Locked == locked) return;
        ChangeLayers(() => LayerOf(id)!.Locked = locked);
    }

    /// <summary>Makes a layer the one new ink and items go on (saved with the board, not an undo step).</summary>
    public void SetActiveLayer(string id)
    {
        if (LayerOf(id) is null || Doc.ActiveLayer == id) return;
        Doc.ActiveLayer = id;
        LayersChanged?.Invoke();
        Changed?.Invoke();
    }

    /// <summary>How many strokes and items are on a layer.</summary>
    public int CountOn(string id) => Strokes.Count(s => LayerId(s) == id) + Items.Count(i => LayerId(i) == id);

    /// <summary>Removes a layer and everything on it (one undo step). The last layer can't be removed.</summary>
    public void DeleteLayer(string id)
    {
        if (Doc.Layers.Count <= 1 || LayerOf(id) is null) return;
        EndEdit();
        ClearSelection();
        var before = SnapshotLayers();
        var strokes = new StrokeCollection(Strokes.Where(s => LayerId(s) == id));
        var items = Items.Select((it, i) => (it, i)).Where(x => LayerId(x.it) == id).ToList();
        var all = Strokes;
        void Do()
        {
            if (strokes.Count > 0) all.Remove(new StrokeCollection(strokes.Where(all.Contains)));
            foreach (var (it, _) in items) Items.Remove(it);
            Doc.Layers.RemoveAll(l => l.Id == id);
            if (LayerOf(Doc.ActiveLayer ?? "") is null) Doc.ActiveLayer = Doc.Layers[^1].Id;
            RebuildLayers();
        }
        Do();
        var after = SnapshotLayers();
        Undo.Push(() =>
        {
            RestoreLayers(before);
            foreach (var s in strokes) if (!all.Contains(s)) all.Add(s);
            foreach (var (it, i) in items) if (!Items.Contains(it)) Items.Insert(Math.Min(i, Items.Count), it);
            RebuildLayers();
        }, () => { RestoreLayers(before); Do(); });
    }

    /// <summary>Moves the selection to another layer (one undo step).</summary>
    public void MoveSelectionToLayer(string id)
    {
        if (!HasSelection || LayerOf(id) is null) return;
        EndEdit();
        var strokes = _selStrokes.ToList();
        var items = _selItems.ToList();
        var oldS = strokes.Select(LayerId).ToList();
        var oldI = items.Select(i => i.Data.Layer).ToList();
        void Set(bool redo)
        {
            for (int k = 0; k < strokes.Count; k++) strokes[k].Layer = redo ? id : oldS[k];
            for (int k = 0; k < items.Count; k++) items[k].Data.Layer = redo ? id : oldI[k];
            RebuildLayers();
            DropUneditableSelection();
        }
        Set(true);
        Undo.Push(() => Set(false), () => Set(true));
        var l = LayerOf(id)!;
        _win.Toast($"Moved to “{l.Name}”");
    }

    // ───────── zoom ─────────

    public void ZoomBy(double factor) { _vp.ZoomAt(factor, Bounds.Width / 2, Bounds.Height / 2); ApplyView(); }

    public void ZoomTo(double scale) { _vp.ZoomTo(scale, Bounds.Width / 2, Bounds.Height / 2); ApplyView(); }

    /// <summary>Shows everything on the board (or the middle of an empty board at 100%).</summary>
    public void FitToContent()
    {
        var b = ContentBounds();
        if (b.IsEmpty) _vp = new BoardViewport(1, Bounds.Width / 2, Bounds.Height / 2);
        else _vp = BoardViewport.Fit(b.X, b.Y, b.Width, b.Height, Bounds.Width, Bounds.Height, 60, 2);
        ApplyView();
    }

    /// <summary>The world rectangle that holds every stroke and item (empty for an empty board).</summary>
    public Rect ContentBounds()
    {
        var r = Strokes.Count > 0 ? Strokes.GetBounds() : Rect.Empty;
        foreach (var it in Items) r = r.With(it.Bounds);
        return r;
    }

    // ───────── input: pen ─────────

    bool _penInRange, _penSeen;
    DateTime _lastPen = DateTime.MinValue;

    void NotePen()
    {
        _penInRange = true;
        _lastPen = DateTime.UtcNow;
        if (!_penSeen) { _penSeen = true; PenDetected?.Invoke(); }
    }

    /// <summary>Palm rejection: touches don't draw while the pen is near the screen or was just used.</summary>
    /// <remarks>"In range" only counts for a few seconds after the last pen event, in case a driver never says the pen left.</remarks>
    bool PalmGuard
    {
        get
        {
            double ms = (DateTime.UtcNow - _lastPen).TotalMilliseconds;
            return ms < 600 || (_penInRange && ms < 3000);
        }
    }

    bool InEditor(object? source) => _editing?.Editor is { } ed && source is Visual v && (v == ed || ed.IsVisualAncestorOf(v));

    // What the pen in use can report. A tablet says so by reporting something other than Avalonia's "don't know" (0.5, upright).
    bool _penPressure, _penTilt;
    double _penTiltAtDown;

    /// <summary>A pen point's pressure for the ink: the sensitivity curve, plus tilt (see <see cref="PenDynamics"/>).</summary>
    float InkPressure(PointerPointProperties p)
    {
        double tilt = _s.PenTilt ? PenDynamics.TiltFromXY(p.XTilt, p.YTilt) : 0;
        if (tilt > 0) _penTilt = true;
        if (_tool == BoardTool.Highlighter) return _penTilt ? PenDynamics.HighlighterPoint(tilt) : 0.5f;
        return PenDynamics.PenPoint(p.Pressure, _s.PressureSensitivity, tilt, _penPressure, _penTilt);
    }

    // ───────── input: every pointer ─────────

    readonly Dictionary<int, Point> _touches = new();
    readonly HashSet<int> _ignoredTouches = new();
    int _pinchA = -1, _pinchB = -1;
    BoardViewport _pinchStartVp;
    Point _pinchStartCenter;
    double _pinchStartDist;
    bool _spaceDown;
    Point? _hover, _lastMouse;

    static string Owner(IPointer p) => p.Type switch { PointerType.Pen => "p", PointerType.Touch => "t" + p.Id, _ => "m" };

    /// <summary>Right-click (or press and hold) on the board: the window shows a menu at this point.</summary>
    public event Action<Point>? ContextMenuRequested;

    void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        if (InEditor(e.Source)) return;
        var pt = e.GetCurrentPoint(this); var p = pt.Position; var props = pt.Properties;
        e.Handled = true; _mods = e.KeyModifiers;
        if (Presenting) { PresentPressed(p, props.PointerUpdateKind == PointerUpdateKind.RightButtonPressed); return; }
        Pressed?.Invoke();
        Focus();
        switch (e.Pointer.Type)
        {
            case PointerType.Pen:
                NotePen();
                if (_owner is not null && _owner != "p") CancelGesture();
                e.Pointer.Capture(this);
                _penPressure = _s.PenPressure; _penTilt = false;
                _penTiltAtDown = _s.PenTilt ? PenDynamics.TiltFromXY(props.XTilt, props.YTilt) : 0;
                PointerDown("p", p, InkPressure(props), isPen: true, eraser: props.IsEraser || props.IsInverted || _s.BarrelButtonErases && (props.IsBarrelButtonPressed || props.IsRightButtonPressed));
                return;
            case PointerType.Touch:
                TouchDown(e.Pointer.Id, p);
                e.Pointer.Capture(this);
                return;
        }
        if (_owner is not null) return;
        var kind = props.PointerUpdateKind;
        if (kind == PointerUpdateKind.MiddleButtonPressed || kind == PointerUpdateKind.LeftButtonPressed && (_spaceDown || _tool == BoardTool.Hand)) { e.Pointer.Capture(this); BeginPan("m", p); return; }
        if (kind == PointerUpdateKind.RightButtonPressed || kind == PointerUpdateKind.LeftButtonPressed && e.KeyModifiers.HasFlag(KeyModifiers.Control)) { EndEdit(); ContextMenuRequested?.Invoke(p); return; }
        if (kind != PointerUpdateKind.LeftButtonPressed) return;
        e.Pointer.Capture(this);
        PointerDown("m", p, 0.5f, isPen: false, eraser: false);
        if (_owner is null && _editing is null) e.Pointer.Capture(null);
    }

    /// <summary>The board was pressed anywhere (the window tucks its options card away).</summary>
    public event Action? Pressed;

    void OnMoved(object? sender, PointerEventArgs e)
    {
        var p = e.GetPosition(this); _mods = e.KeyModifiers;
        if (Presenting) { PresentMoved(p); return; }
        if (e.Pointer.Type == PointerType.Pen)
        {
            NotePen();
            if (_owner != "p") { if (_tool == BoardTool.Eraser || e.GetCurrentPoint(this).Properties is { IsInverted: true } or { IsEraser: true }) { _hover = p; _overlay.InvalidateVisual(); } return; }
        }
        if (e.Pointer.Type == PointerType.Touch) { if (TouchMove(e.Pointer.Id, p)) { e.Handled = true; return; } }
        else _lastMouse = p;
        var owner = Owner(e.Pointer);
        if (owner == _owner)
        {
            e.Handled = true;
            // Every point the device reported since the last frame, not only the newest: fast curves stay round.
            var all = e.GetIntermediatePoints(this);
            var list = new List<(Point, float)>(all.Count);
            foreach (var x in all) list.Add((x.Position, owner == "p" ? InkPressure(x.Properties) : 0.5f));
            if (list.Count == 0) list.Add((p, 0.5f));
            PointerMove(owner, list);
        }
        else if (_tool == BoardTool.Eraser && e.Pointer.Type == PointerType.Mouse && !InEditor(e.Source)) { _hover = p; _overlay.InvalidateVisual(); }
    }

    void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.Pointer.Type == PointerType.Pen) _lastPen = DateTime.UtcNow;
        if (e.Pointer.Type == PointerType.Touch && (_touches.ContainsKey(e.Pointer.Id) || _ignoredTouches.Contains(e.Pointer.Id))) { e.Handled = true; EndTouch(e.Pointer.Id); return; }
        if (Owner(e.Pointer) != _owner) return;
        e.Handled = true;
        PointerUp(_owner!);
        e.Pointer.Capture(null);
    }

    void OnLost(IPointer pointer)
    {
        if (pointer.Type == PointerType.Touch) { if (_touches.ContainsKey(pointer.Id)) EndTouch(pointer.Id); }
        else if (_owner == Owner(pointer)) PointerUp(_owner!);
    }

    // ───────── input: touch ─────────

    void TouchDown(int id, Point p)
    {
        if (_owner == "p" || (_s.PalmRejection && PalmGuard)) { _ignoredTouches.Add(id); return; }
        _touches[id] = p;
        if (_touches.Count == 1)
        {
            bool inkTool = _tool is BoardTool.Pen or BoardTool.Highlighter or BoardTool.Eraser or BoardTool.Shape;
            if (inkTool && !_s.DrawWithFinger) BeginPan("t" + id, p);
            else PointerDown("t" + id, p, 0.5f, isPen: false, eraser: false);
        }
        else if (_touches.Count == 2)
        {
            // Two fingers: whatever one finger started gives way to pan and zoom.
            if (_owner is not null && _owner.StartsWith('t')) CancelGesture();
            var ids = _touches.Keys.ToArray();
            _pinchA = ids[0]; _pinchB = ids[1];
            var a = _touches[_pinchA];
            var b = _touches[_pinchB];
            _pinchStartVp = _vp;
            _pinchStartCenter = new Point((a.X + b.X) / 2, (a.Y + b.Y) / 2);
            _pinchStartDist = Math.Max(10, ((Vector)(a - b)).Length);
        }
    }

    /// <summary>True when the finger's move was used up (a pinch, or an ignored palm).</summary>
    bool TouchMove(int id, Point p)
    {
        if (!_touches.ContainsKey(id)) return _ignoredTouches.Contains(id);
        _touches[id] = p;
        if (_pinchA < 0 || id != _pinchA && id != _pinchB || !_touches.TryGetValue(_pinchA, out var a) || !_touches.TryGetValue(_pinchB, out var b)) return false;
        var c = new Point((a.X + b.X) / 2, (a.Y + b.Y) / 2);
        double d = Math.Max(10, ((Vector)(a - b)).Length);
        var vp = _pinchStartVp;
        var (wx, wy) = vp.ToWorld(_pinchStartCenter.X, _pinchStartCenter.Y);
        vp.Scale = Math.Clamp(vp.Scale * d / _pinchStartDist, BoardViewport.MinScale, BoardViewport.MaxScale);
        vp.OffsetX = c.X - wx * vp.Scale;
        vp.OffsetY = c.Y - wy * vp.Scale;
        _vp = vp;
        ApplyView();
        return true;
    }

    void EndTouch(int id)
    {
        _ignoredTouches.Remove(id);
        if (!_touches.Remove(id)) return;
        if (id == _pinchA || id == _pinchB)
        {
            // The other finger of a pinch doesn't start drawing: it's ignored until it lifts.
            int other = id == _pinchA ? _pinchB : _pinchA;
            _pinchA = _pinchB = -1;
            if (_touches.Remove(other)) _ignoredTouches.Add(other);
            return;
        }
        if (_owner == "t" + id) PointerUp(_owner);
    }

    // ───────── input: wheel and trackpad ─────────

    void OnWheel(object? sender, PointerWheelEventArgs e)
    {
        if (Presenting) { e.Handled = true; return; }
        bool zoom = (e.KeyModifiers & (KeyModifiers.Meta | KeyModifiers.Control)) != 0;
        if (InEditor(e.Source) && !zoom) return;
        e.Handled = true;
        var p = e.GetPosition(this);
        // One step is 50 points, as macOS scrolls everywhere else: a trackpad moves the board with the fingers.
        if (zoom) _vp.ZoomAt(Math.Pow(1.12, Math.Clamp(e.Delta.Y, -8, 8)), p.X, p.Y);
        else if (e.KeyModifiers.HasFlag(KeyModifiers.Shift) && e.Delta.X == 0) _vp.Pan(e.Delta.Y * 50, 0);
        else _vp.Pan(e.Delta.X * 50, e.Delta.Y * 50);
        ApplyView();
    }

    /// <summary>Space held: drag to pan (released on key up).</summary>
    public void SetSpace(bool down)
    {
        if (_spaceDown == down) return;
        _spaceDown = down;
        UpdateCursor();
    }

    void UpdateCursor()
    {
        Cursor = _spaceDown || _tool == BoardTool.Hand ? Cursors.Hand
            : _tool is BoardTool.Pen or BoardTool.Highlighter or BoardTool.Shape ? Cursors.Cross
            : _tool is BoardTool.Text ? Cursors.IBeam
            : _tool is BoardTool.Eraser ? Cursors.None
            : Cursors.Arrow;
    }

    // ───────── gestures ─────────

    enum Gesture { None, Draw, Erase, Lasso, Move, Resize, Pan, Turn, Link, Place, Cell }

    Gesture _g;
    string? _owner;
    Point _last;           // screen
    Point _down;           // screen
    DateTime _lastTapTime;
    Point _lastTapPos;

    // Drawing.
    Stroke? _stroke;
    readonly List<(double X, double Y)> _rough = new();
    readonly DispatcherTimer _holdTimer = new() { Interval = TimeSpan.FromMilliseconds(520) };
    Point _holdAnchor;
    bool _snapped;
    // Erasing.
    readonly List<Stroke> _erasedOriginals = new();
    readonly List<Stroke> _eraseAdded = new();
    bool _eraseActive;
    // Lasso.
    readonly List<Point> _lasso = new();
    // Move and resize.
    Point _moveStartWorld;
    Vector _moveTotal;
    Rect _resizeStart;
    double _resizeScale = 1;
    List<(BoardItem item, BoardItemData before)> _itemStart = new();

    void BeginPan(string owner, Point p) { _owner = owner; _g = Gesture.Pan; _last = p; }

    void PointerDown(string owner, Point p, float pressure, bool isPen, bool eraser)
    {
        // A tap anywhere ends typing; with the text and note tools that's all the tap does.
        if (_editing is not null)
        {
            EndEdit();
            if (_tool is BoardTool.Text or BoardTool.Sticky) { _owner = null; _g = Gesture.None; return; }
        }
        _owner = owner;
        _down = _last = p;
        var now = DateTime.UtcNow;
        bool doubleTap = (now - _lastTapTime).TotalMilliseconds < 420 && ((Vector)(p - _lastTapPos)).Length < 24;
        _lastTapTime = now;
        _lastTapPos = p;
        var w = ToWorld(p);

        if (eraser || _tool == BoardTool.Eraser) { BeginErase(p); return; }
        switch (_tool)
        {
            case BoardTool.Hand: _g = Gesture.Pan; return;
            case BoardTool.Shape when _s.ShapeToPlace is not null: if (CheckActiveLayer()) BeginPlace(w); else { _g = Gesture.None; _owner = null; } return;
            case BoardTool.Pen:
            case BoardTool.Highlighter:
            case BoardTool.Shape:
                if (!CheckActiveLayer()) { _g = Gesture.None; _owner = null; return; }
                BeginDraw(w, pressure, isPen);
                return;
            case BoardTool.Text:
            case BoardTool.Sticky:
            {
                _g = Gesture.None;
                _owner = null;
                var hit = HitItem(w);
                if (hit is { CanEdit: true, Data.Locked: false }) { if (hit.Data.IsTable) hit.Cell = hit.CellAt(w); Select(Array.Empty<Stroke>(), new[] { hit }); BeginEdit(hit, isNew: false); return; }
                if (!CheckActiveLayer()) return;
                CreateTextItem(w, _tool == BoardTool.Sticky);
                return;
            }
            case BoardTool.Select:
                SelectDown(p, w, doubleTap);
                return;
        }
    }

    void PointerMove(string owner, IReadOnlyList<(Point p, float pressure)> pts)
    {
        if (owner != _owner || pts.Count == 0) return;
        var p = pts[^1].p;
        switch (_g)
        {
            case Gesture.Pan:
                _vp.Pan(p.X - _last.X, p.Y - _last.Y);
                ApplyView();
                break;
            case Gesture.Draw:
                if (_stroke is null || _snapped) break;
                AddPoints(pts);
                if (((Vector)(p - _holdAnchor)).Length > 5) { _holdAnchor = p; if (_s.HoldToSnap && _tool != BoardTool.Shape) { _holdTimer.Stop(); _holdTimer.Start(); } }
                break;
            case Gesture.Erase:
            {
                var prev = _last;
                foreach (var (sp, _) in pts) { EraseSegment(ToWorld(prev), ToWorld(sp)); prev = sp; }
                _hover = p;
                _overlay.InvalidateVisual();
                break;
            }
            case Gesture.Lasso:
                foreach (var (sp, _) in pts) _lasso.Add(ToWorld(sp));
                _overlay.InvalidateVisual();
                break;
            case Gesture.Move:
            {
                var w = ToWorld(p);
                MoveTo(Lined(w - _moveStartWorld));
                _overlay.InvalidateVisual();
                SelectionChanged?.Invoke();
                break;
            }
            case Gesture.Resize: ResizeTo(ToWorld(p)); break;
            case Gesture.Turn: TurnTo(ToWorld(p)); break;
            case Gesture.Link: LinkTo(ToWorld(p)); break;
            case Gesture.Place: PlaceTo(ToWorld(p)); break;
            case Gesture.Cell: CellTo(ToWorld(p)); break;
        }
        _last = p;
    }

    void PointerUp(string owner)
    {
        if (owner != _owner) return;
        var g = _g;
        _g = Gesture.None;
        _owner = null;
        _holdTimer.Stop();
        switch (g)
        {
            case Gesture.Draw: EndDraw(); break;
            case Gesture.Erase: EndErase(); break;
            case Gesture.Lasso: EndLasso(); break;
            case Gesture.Move: EndMove(); break;
            case Gesture.Resize: EndResize(); break;
            case Gesture.Turn: EndTurn(); break;
            case Gesture.Link: EndLink(false); break;
            case Gesture.Place: EndPlace(false); break;
            case Gesture.Cell: EndCell(); break;
        }
        _snapLines.Clear();
        if (_tool != BoardTool.Eraser) _hover = null;
        _overlay.InvalidateVisual();
    }

    /// <summary>Drops a gesture without keeping it (a second finger arrived, or the pen took over).</summary>
    void CancelGesture()
    {
        _holdTimer.Stop();
        switch (_g)
        {
            case Gesture.Draw when _stroke is { } s: _stroke = null; ShowLive(s, null); Strokes.Remove(s); break;
            case Gesture.Erase: EndErase(); break;
            case Gesture.Move: EndMove(); break;
            case Gesture.Resize: EndResize(); break;
            case Gesture.Turn: EndTurn(); break;
            case Gesture.Link: EndLink(true); break;
            case Gesture.Place: EndPlace(true); break;
            case Gesture.Cell: EndCell(); break;
            case Gesture.Lasso: _lasso.Clear(); break;
        }
        _g = Gesture.None;
        _owner = null;
        _snapLines.Clear();
        _overlay.InvalidateVisual();
    }

    // ───────── drawing ─────────

    void BeginDraw(Point w, float pressure, bool isPen)
    {
        bool hl = _tool == BoardTool.Highlighter;
        double width = (hl ? _s.HighlighterWidth : _s.PenWidth) / _vp.Scale;
        var color = hl ? Skin.Parse(_s.HighlighterColor, Colors.Yellow) : Resolve(_s.PenColor);
        // Pencil shading: a pen stroke started with the pen laid over is drawn lighter.
        if (isPen && !hl && _penTilt) color = Color.FromArgb((byte)Math.Round(color.A * PenDynamics.ShadeOpacity(_penTiltAtDown)), color.R, color.G, color.B);
        // Mouse and touch have no pressure: their lines keep the chosen width. A pen's points carry its pressure
        // (through the sensitivity curve) and tilt; the highlighter only responds to tilt.
        bool usePressure = isPen && (hl ? _s.PenTilt : _s.PenPressure || _s.PenTilt);
        var da = new DrawingAttributes
        {
            Color = color,
            Width = width,
            Height = width,
            // Smoothed while it's drawn, so nothing jumps when the pen lifts.
            FitToCurve = _tool == BoardTool.Pen,
            IgnorePressure = !usePressure,
            IsHighlighter = hl,
            StylusTip = hl ? StylusTip.Rectangle : StylusTip.Ellipse,
        };
        _drawing.Clear();
        _drawing.Add(Pt(w, pressure));
        _stroke = new Stroke(_drawing, da, ActiveLayer.Id);
        Strokes.Add(_stroke);
        ShowLive(_stroke, _stroke.Shape);
        _rough.Clear();
        _rough.Add((w.X, w.Y));
        _snapped = false;
        _holdAnchor = _down;
        _g = Gesture.Draw;
        if (_s.HoldToSnap && _tool != BoardTool.Shape) { _holdTimer.Stop(); _holdTimer.Start(); }
    }

    readonly List<InkPoint> _drawing = new();

    /// <summary>Shows the stroke being drawn above its layer's ink (a highlighter: beneath the pens, where it will be).</summary>
    void ShowLive(Stroke s, InkShape? shape)
    {
        if (ViewFor(s) is not { } v) return;
        if (s.Look.IsHighlighter) v.Ink.Under = shape; else v.Live.Stroke = shape;
    }

    static InkPoint Pt(Point w, float pressure)
    {
        double x = double.IsFinite(w.X) ? w.X : 0, y = double.IsFinite(w.Y) ? w.Y : 0;
        return new InkPoint(x, y, Math.Clamp(float.IsFinite(pressure) ? pressure : 0.5f, 0.05f, 1f));
    }

    /// <summary>Adds a batch of points in one go (one redraw per batch, not per point).</summary>
    void AddPoints(IReadOnlyList<(Point p, float pressure)> pts)
    {
        if (_stroke is null) return;
        var last = _drawing[^1];
        double lx = last.X, ly = last.Y, min = 0.25 / _vp.Scale;
        int had = _drawing.Count;
        foreach (var (sp, pr) in pts)
        {
            var w = ToWorld(sp);
            if (Math.Abs(lx - w.X) < min && Math.Abs(ly - w.Y) < min) continue;
            _drawing.Add(Pt(w, pr));
            _rough.Add((w.X, w.Y));
            lx = w.X; ly = w.Y;
        }
        if (_drawing.Count == had) return;
        _stroke.Points = _drawing.ToArray();
        ShowLive(_stroke, _stroke.Shape);
    }

    /// <summary>Draw and hold: the rough stroke becomes a clean line, arrow, rectangle, ellipse or triangle.</summary>
    void SnapHeldStroke()
    {
        if (_g != Gesture.Draw || _stroke is null || _snapped) return;
        if (TrySnap(_stroke)) _snapped = true;
    }

    bool TrySnap(Stroke stroke)
    {
        if (_rough.Count < 3) return false;
        double minX = _rough.Min(p => p.X), maxX = _rough.Max(p => p.X), minY = _rough.Min(p => p.Y), maxY = _rough.Max(p => p.Y);
        if (Math.Max(maxX - minX, maxY - minY) * _vp.Scale < 28) return false; // too small on screen to mean a shape
        // Recognise in screen units so tolerances feel the same at any zoom.
        var screen = _rough.Select(p => (p.X * _vp.Scale, p.Y * _vp.Scale)).ToList();
        var found = ShapeRecognizer.Recognize(screen);
        var shape = found with { Outline = found.Outline.Select(p => (p.X / _vp.Scale, p.Y / _vp.Scale)).ToList() };
        if (shape.Kind == ShapeKind.None) return false;
        float pressure = 0.5f;
        if (stroke.Points.Length > 0) pressure = stroke.Points.Average(sp => sp.Pressure);
        var pts = ShapeRecognizer.Densify(shape.Outline, Math.Max(2, 6 / _vp.Scale));
        stroke.Shape = new InkShape(pts.Select(q => Pt(new Point(q.Item1, q.Item2), pressure)).ToArray(), stroke.Look with { FitToCurve = false });
        if (stroke == _stroke) ShowLive(stroke, stroke.Shape);
        return true;
    }

    void EndDraw()
    {
        var s = _stroke;
        _stroke = null;
        if (s is null) return;
        if (_tool == BoardTool.Shape && !_snapped && !TrySnap(s) && _rough.Count > 3) _win.Toast("Draw a line, arrow, box, circle, triangle or diamond");
        // "Snap shapes when I lift": a pen stroke that looks like a shape becomes one as soon as it's finished.
        else if (_tool == BoardTool.Pen && !_snapped && _s.SnapOnLift && TrySnap(s)) _snapped = true;
        Finish(s);
        var strokes = Strokes;
        Undo.Push(() => strokes.Remove(s), () => { if (!strokes.Contains(s)) strokes.Add(s); });
    }

    /// <summary>A finished stroke goes to its layer's tiles; it stays drawn above them until they have it.</summary>
    void Finish(Stroke s)
    {
        if (ViewFor(s) is not { } v) return;
        var shape = s.Shape;
        if (s.Look.IsHighlighter) { v.Ink.Under = shape; UpdateStroke(s); v.Ink.WhenShown(() => { if (v.Ink.Under == shape) v.Ink.Under = null; }); return; }
        v.Live.Stroke = null; v.Live.Keep(shape);
        UpdateStroke(s);
        v.Ink.WhenShown(() => v.Live.Drop(shape));
    }

    // ───────── erasing ─────────

    void BeginErase(Point p)
    {
        _g = Gesture.Erase;
        _erasedOriginals.Clear();
        _eraseAdded.Clear();
        _eraseActive = true;
        _hover = p;
        var w = ToWorld(p);
        EraseSegment(w, w);
    }

    double EraserWorld => Math.Max(2, _s.EraserSize) / _vp.Scale;

    void EraseSegment(Point a, Point b)
    {
        double d = EraserWorld;
        var area = BoardRect.FromPoints(a.X, a.Y, b.X, b.Y).Inflate(d / 2 + 1e-6, d / 2 + 1e-6);
        foreach (var s in StrokesNear(area).Where(s => Editable(s) && s.Shape.Touches(a, b, d)).ToList())
        {
            if (!_s.EraserPartial)
            {
                Strokes.Remove(s);
                RecordErase(s, null);
                continue;
            }
            if (s.Shape.Erase(a, b, d) is not { } left) continue;
            // The pieces stay on the stroke's layer.
            var rest = left.Select(s.Piece).ToList();
            if (rest.Count == 0) Strokes.Remove(s);
            else Strokes.Replace(s, rest);
            RecordErase(s, rest);
        }
    }

    void RecordErase(Stroke removed, List<Stroke>? added)
    {
        // A piece made earlier in this same swipe isn't an original: just forget it.
        if (!_eraseAdded.Remove(removed)) _erasedOriginals.Add(removed);
        if (added is not null) _eraseAdded.AddRange(added);
    }

    void EndErase()
    {
        if (!_eraseActive) return;
        _eraseActive = false;
        if (_erasedOriginals.Count == 0 && _eraseAdded.Count == 0) return;
        var removed = _erasedOriginals.ToList();
        var added = _eraseAdded.ToList();
        var strokes = Strokes;
        Undo.Push(
            () => { foreach (var s in added) strokes.Remove(s); foreach (var s in removed) if (!strokes.Contains(s)) strokes.Add(s); },
            () => { foreach (var s in removed) strokes.Remove(s); foreach (var s in added) if (!strokes.Contains(s)) strokes.Add(s); });
        _erasedOriginals.Clear();
        _eraseAdded.Clear();
    }

    // ───────── selection ─────────

    readonly StrokeCollection _selStrokes = new();
    readonly List<BoardItem> _selItems = new();

    public bool HasSelection => _selStrokes.Count > 0 || _selItems.Count > 0;
    public IReadOnlyList<BoardItem> SelectedItems => _selItems;
    public StrokeCollection SelectedStrokes => _selStrokes;

    public Rect SelectionBounds()
    {
        // (Worked out once for ink that isn't changing: the box is asked for on every frame of a pan.)
        if (_selStrokes.Count > 0 && _selBox is null) _selBox = _selStrokes.GetBounds();
        var r = _selStrokes.Count > 0 ? _selBox!.Value.Translate(_dragged ? _moveTotal : default) : Rect.Empty;
        foreach (var it in _selItems) r = r.With(it.Bounds);
        return r;
    }

    Rect? _selBox;

    /// <summary>The selection's box on screen (for the floating action bar), or null.</summary>
    public Rect? SelectionScreenRect => HasSelection && _g != Gesture.Lasso ? ToScreen(SelectionBounds()) : null;

    public void Select(IEnumerable<Stroke> strokes, IEnumerable<BoardItem> items)
    {
        var chosen = strokes.Where(Strokes.Contains).ToList();
        items = items.ToList();
        SettleMove();
        _selStrokes.Clear();
        _selStrokes.Add(chosen);
        _selBox = null;
        _selItems.Clear();
        _selItems.AddRange(items.Where(Items.Contains));
        _overlay.InvalidateVisual();
        SelectionChanged?.Invoke();
    }

    public void ClearSelection()
    {
        if (!HasSelection) return;
        SettleMove();
        _selStrokes.Clear();
        _selItems.Clear();
        _overlay.InvalidateVisual();
        SelectionChanged?.Invoke();
    }

    /// <summary>Drops anything from the selection that's no longer on the board (after undo, redo or erasing).</summary>
    void PruneSelection()
    {
        bool changed = false;
        if (_selStrokes.Count > 0)
        {
            var gone = _selStrokes.Where(s => !Strokes.Contains(s)).ToList();
            if (gone.Count > 0) { _selStrokes.Remove(gone); changed = true; }
        }
        changed |= _selItems.RemoveAll(i => !Items.Contains(i)) > 0;
        if (changed) Refresh();
    }

    public void SelectAll()
    {
        Tool = BoardTool.Select;
        Select(Strokes.Where(Editable).ToList(), Items.Where(i => Editable(i) && !i.Data.Locked).ToList());
    }

    BoardItem? HitItem(Point w)
    {
        double tol = Math.Max(4, 14 / _vp.Scale);
        // Notes and shapes first (a connector's line runs under them), then connectors near the finger.
        for (int i = Items.Count - 1; i >= 0; i--) if (!Items[i].IsConnector && Editable(Items[i]) && Items[i].Hit(w, tol)) return Items[i];
        for (int i = Items.Count - 1; i >= 0; i--) if (Items[i].IsConnector && Editable(Items[i]) && Items[i].Hit(w, tol)) return Items[i];
        return null;
    }

    void SelectDown(Point p, Point w, bool doubleTap)
    {
        bool add = _mods.HasFlag(KeyModifiers.Shift); _clicked = null;
        if (HasSelection && HandleDown(p, w)) return;
        var item = HitItem(w);
        // A locked thing can be picked (to unlock it), but a drag that begins on it makes a loop, as on the empty board.
        if (item is { Data.Locked: true } && !add) { Select(Array.Empty<Stroke>(), [item]); BeginLasso(w); return; }
        var selRect = SelectionScreenRect;
        if (selRect is { } sr && !add)
        {
            sr = sr.Inflate(8);
            if (sr.Contains(p) && !Frozen)
            {
                if (doubleTap && _selStrokes.Count == 0 && (_selItems.Count == 1 ? _selItems[0] : item) is { } one && (one.CanEdit || one.IsConnector || one.Data.Kind == BoardItemKind.Link)) { Open(one, w); return; }
                _clicked = item;
                if (_mods.HasFlag(KeyModifiers.Alt)) CopyInPlace();
                StartMove(w);
                return;
            }
        }
        double reach = Math.Max(4, 14 / _vp.Scale);
        var strokeHits = StrokesNear(new BoardRect(w.X - reach, w.Y - reach, 2 * reach, 2 * reach)).Where(s => Editable(s) && s.Shape.Touches(w, w, reach)).ToList();
        if (add)
        {
            // Shift adds to the selection, or takes away from it.
            var (s, i) = strokeHits.Count > 0 ? WithGroups([strokeHits[^1]], []) : item is { Data.Locked: false } ? WithGroups([], [item]) : ([], []);
            if (s.Count + i.Count == 0) { if (!HasSelection) BeginLasso(w); else { _g = Gesture.None; _owner = null; } return; }
            bool had = s.Any(_selStrokes.Contains) || i.Any(_selItems.Contains);
            Select(had ? _selStrokes.Except(s) : _selStrokes.Concat(s), had ? _selItems.Except(i).ToList() : _selItems.Where(x => !x.Data.Locked).Concat(i).ToList());
            _g = Gesture.None; _owner = null;
            return;
        }
        // Ink is drawn above items, so a stroke under the finger wins.
        if (strokeHits.Count > 0)
        {
            var (s, i) = WithGroups([strokeHits[^1]], []); Select(s, i);
            if (_mods.HasFlag(KeyModifiers.Alt)) CopyInPlace();
            StartMove(w);
            return;
        }
        if (item is not null)
        {
            var (s, i) = WithGroups([], [item]); Select(s, i);
            if (doubleTap && i.Count + s.Count == 1 && (item.CanEdit || item.IsConnector || item.Data.Kind == BoardItemKind.Link)) { Open(item, w); return; }
            _clicked = item;
            if (_mods.HasFlag(KeyModifiers.Alt)) CopyInPlace();
            StartMove(w);
            return;
        }
        ClearSelection();
        // Two clicks on the empty board: a text begins there.
        if (doubleTap && _emptyClick && CheckActiveLayer()) { _g = Gesture.None; _owner = null; _emptyClick = false; CreateTextItem(w, false); return; }
        BeginLasso(w);
    }

    void BeginLasso(Point w) { _g = Gesture.Lasso; _lasso.Clear(); _lasso.Add(w); }

    /// <summary>What two clicks on a thing do: type in it, name a line, open a link.</summary>
    void Open(BoardItem it, Point w)
    {
        _g = Gesture.None; _owner = null;
        if (_selItems.Count != 1) Select(Array.Empty<Stroke>(), [it]);
        if (it.IsConnector) { LabelRequested?.Invoke(it); return; }
        if (it.Data.Kind == BoardItemKind.Link) { if (it.Data.Url is { } link) LinkOpenRequested?.Invoke(link); return; }
        if (it.Data.IsTable) it.Cell = it.CellAt(w);
        BeginEdit(it, false);
    }

    void EndLasso()
    {
        var pts = _lasso.ToList();
        _lasso.Clear();
        _emptyClick = pts.Count < 3 && !HasSelection;
        if (pts.Count < 3) return;
        var box = new Rect(pts.Min(p => p.X), pts.Min(p => p.Y), 0, 0).With(new Rect(pts.Max(p => p.X), pts.Max(p => p.Y), 0, 0));
        // Ink with most of its length inside the loop; other things with their middle in it.
        var strokes = StrokesNear(Br(box)).Where(s => Editable(s) && s.Shape.ShareInside(pts) >= 0.6);
        var items = Items.Where(i => Editable(i) && !i.Data.Locked).Where(i => { var b = i.Bounds; return !b.IsEmpty && InkShape.Inside(pts, b.X + b.Width / 2, b.Y + b.Height / 2); });
        var (ss, ii) = WithGroups(strokes.ToList(), items.ToList()); Select(ss, ii);
    }

    void StartMove(Point w)
    {
        SettleMove();
        _moveBox = SelectionBounds(); _snapTo = null; _copied = false;
        _g = Gesture.Move;
        _moveStartWorld = w;
        _moveTotal = new Vector();
    }

    // Dragged ink is taken off its tiles and drawn above them, moving as one; its points change once, at the end.
    bool _dragged;
    int _drag;

    void MoveTo(Vector total)
    {
        var by = total - _moveTotal;
        if (by.Length == 0) return;
        _moveTotal = total;
        Translate([], _selItems, by);
        if (_selStrokes.Count == 0) return;
        if (_dragged) { foreach (var v in _views.Values) v.Live.DragBy(_moveTotal); return; }
        _dragged = true;
        int drag = ++_drag;
        foreach (var g in _selStrokes.GroupBy(ViewFor))
        {
            if (g.Key is not { } v) continue;
            var set = g.ToHashSet(); var shapes = g.OrderBy(s => _order.GetValueOrDefault(s)).Select(s => s.Shape).ToList();
            // A few strokes are drawn as they are; many as one picture, made elsewhere, that takes over when it's ready.
            if (shapes.Count <= 60) v.Ink.Lift(set, () => { if (_drag == drag && _dragged) v.Live.Drag(shapes, _moveTotal); });
            else _ = Lift();
            async Task Lift()
            {
                var pic = await LiveInk.PictureOf(shapes, _drawn, Pixels);
                if (_drag == drag && _dragged) v.Ink.Lift(set, () => { if (_drag == drag && _dragged) { v.Live.Drag(shapes, _moveTotal); v.Live.UsePicture(pic); } });
            }
        }
    }

    /// <summary>Dragged ink gets its new place for good (at the end of a drag, or before anything else needs it).</summary>
    void SettleMove()
    {
        if (!_dragged) return;
        _dragged = false; int drag = ++_drag;
        var by = _moveTotal;
        Translate(_selStrokes, [], by);
        _selBox = _selBox?.Translate(by);
        foreach (var v in _views.Values)
            // What was dragged stays drawn where it was dropped until the tiles have it.
            v.Ink.Lift(null, () => { if (_drag == drag) v.Live.Drag(null, default); });
    }

    static void Translate(IEnumerable<Stroke> strokes, IEnumerable<BoardItem> items, Vector d)
    {
        var m = Matrix.CreateTranslation(d.X, d.Y);
        foreach (var s in strokes) s.Transform(m);
        // Connectors aren't moved: they follow the items they join. (An end that lies free is.)
        foreach (var it in items)
        {
            if (it.IsConnector) { if (Shift(it.Data, p => p + d)) it.OnApplied?.Invoke(it); continue; }
            it.Data.X += d.X; it.Data.Y += d.Y; it.Apply();
        }
    }

    void EndMove()
    {
        var total = _moveTotal;
        SettleMove();
        _moveTotal = new Vector();
        if (total.Length < 0.01) { Clicked(); return; }
        var strokes = _selStrokes.ToList();
        var items = _selItems.ToList();
        Undo.Push(() => { Translate(strokes, items, -total); Refresh(); }, () => { Translate(strokes, items, total); Refresh(); });
    }

    void Refresh()
    {
        _selBox = null;
        _overlay.InvalidateVisual();
        SelectionChanged?.Invoke();
    }

    // ───────── items ─────────

    void AddItem(BoardItem item, int index)
    {
        if (index < 0 || index > Items.Count) index = Items.Count;
        if (item.Data.Layer is null || LayerOf(item.Data.Layer) is null) item.Data.Layer = ActiveLayer.Id;
        Items.Insert(index, item);
        if (ViewFor(item) is { } view)
        {
            // Its place among the items of its own layer.
            int pos = 0;
            for (int i = 0; i < index; i++) if (ViewFor(Items[i]) == view) pos++;
            (item.Element.Parent as Panel)?.Children.Remove(item.Element);
            view.ItemCanvas.Children.Insert(Math.Min(pos, view.ItemCanvas.Children.Count), item.Element);
        }
        item.OnApplied = ItemApplied;
        item.LightBoard = P.IsLight;
        if (item.IsConnector) UpdateConnector(item);
        else { item.Apply(); }
        CullItem(item);
    }

    void RemoveItem(BoardItem item)
    {
        if (_editing == item) EndEdit(commitOnly: true);
        Items.Remove(item);
        (item.Element.Parent as Panel)?.Children.Remove(item.Element);
        _selItems.Remove(item);
        // Connectors to it lose an end: they hide until it's back (undo).
        if (!item.IsConnector) UpdateConnectorsOf(item);
    }

    void ItemApplied(BoardItem it)
    {
        if (!Items.Contains(it)) return;
        CullItem(it);
        if (!it.IsConnector) UpdateConnectorsOf(it); else UpdateConnector(it);
    }

    // ───────── connectors ─────────

    static BoardRect Br2(Rect r) => r.IsEmpty ? BoardRect.Empty : new BoardRect(r.X, r.Y, r.Width, r.Height);

    static BoardShape OutlineOf(BoardItem it) => it.Data.Kind == BoardItemKind.Shape ? it.Data.Shape : it.Data.Kind == BoardItemKind.Sticky ? BoardShape.Rounded : BoardShape.Rectangle;

    /// <summary>Routes a connector between its two items (hidden when either is gone).</summary>
    void UpdateConnector(BoardItem c, Dictionary<string, BoardItem>? byId = null)
    {
        BoardItem? Find(string? id) => id is null ? null : byId is not null ? byId.GetValueOrDefault(id) : Items.FirstOrDefault(i => i.Data.Id == id && !i.IsConnector);
        var a = Find(c.Data.From);
        var b = Find(c.Data.To);
        // An end is on an item, or lies free where it was dropped.
        static BoardRect? Free(string? id, double[]? at) => id is null && at is { Length: 2 } ? new BoardRect(at[0], at[1], 0, 0) : null;
        if ((a is null ? Free(c.Data.From, c.Data.FromAt) : Br2(a.Bounds)) is not { } ra || (b is null ? Free(c.Data.To, c.Data.ToAt) : Br2(b.Bounds)) is not { } rb) { c.SetRoute(Array.Empty<Point>()); return; }
        var pts = ConnectorGeometry.Route(ra, a is null ? BoardShape.Rectangle : OutlineOf(a), rb, b is null ? BoardShape.Rectangle : OutlineOf(b), c.Data.Route);
        if (pts.Count > 1 && a is not null) pts[0] = BoardTurn.Meet(pts[0], a.Data, Br2(a.Box));
        if (pts.Count > 1 && b is not null) pts[^1] = BoardTurn.Meet(pts[^1], b.Data, Br2(b.Box));
        c.SetRoute(pts.Select(p => new Point(p.X, p.Y)).ToList());
        if (Items.Contains(c)) CullItem(c);
    }

    void UpdateConnectorsOf(BoardItem it)
    {
        var id = it.Data.Id;
        foreach (var c in Items) if (c.IsConnector && (c.Data.From == id || c.Data.To == id)) UpdateConnector(c);
    }

    void UpdateAllConnectors()
    {
        var byId = new Dictionary<string, BoardItem>();
        foreach (var i in Items) if (!i.IsConnector) byId[i.Data.Id] = i;
        foreach (var c in Items) if (c.IsConnector) UpdateConnector(c, byId);
    }

    /// <summary>The selection's items that aren't connectors.</summary>
    List<BoardItem> SelectedNodes => _selItems.Where(i => !i.IsConnector).ToList();

    /// <summary>Joins the two selected items with an arrow (first selected → second). One undo step.</summary>
    public void ConnectSelection(ConnectorRoute route = ConnectorRoute.Elbow)
    {
        var nodes = SelectedNodes;
        if (nodes.Count != 2) { _win.Toast("Select two things to connect"); return; }
        if (!CheckActiveLayer()) return;
        var d = new BoardItemData
        {
            Kind = BoardItemKind.Connector, From = nodes[0].Data.Id, To = nodes[1].Data.Id, Route = route, ArrowEnd = true,
            Color = Skin.ToHex(Resolve(_s.PenColor == "auto" ? "#FF8E8E93" : _s.PenColor)), LineWidth = Math.Max(1, 3 / _vp.Scale), FontSize = 18 / _vp.Scale,
        };
        AddWithUndo(new BoardItem(d), atBottom: true);
        Select(Array.Empty<Stroke>(), nodes);
    }

    /// <summary>Adds an item (one undo step); connectors go under everything else on their layer.</summary>
    void AddWithUndo(BoardItem item, bool atBottom = false)
    {
        AddItem(item, atBottom ? 0 : -1);
        int idx = Items.IndexOf(item);
        Undo.Push(() => { RemoveItem(item); Refresh(); }, () => { if (!Items.Contains(item)) AddItem(item, idx); Refresh(); });
    }

    /// <summary>
    /// Mind maps: a new node next to the selected one, joined to it, ready to type in. Branches fan out to the side
    /// away from the main idea; each new one goes below the last.
    /// </summary>
    public void AddBranch()
    {
        var nodes = SelectedNodes;
        if (nodes.Count != 1 || nodes[0].Data.Kind is BoardItemKind.Image or BoardItemKind.Link) { _win.Toast("Select one note or shape to branch from"); return; }
        if (!CheckActiveLayer()) return;
        EndEdit();
        var parent = nodes[0];
        var pb = parent.Bounds;
        // Which side: away from whatever this node hangs off (or right for the first).
        var incoming = Items.FirstOrDefault(c => c.IsConnector && c.Data.To == parent.Data.Id);
        var grand = incoming is null ? null : Items.FirstOrDefault(i => i.Data.Id == incoming.Data.From);
        bool right = grand is null || grand.Bounds.X + grand.Bounds.Width / 2 <= pb.X + pb.Width / 2;
        var children = Items.Where(c => c.IsConnector && c.Data.From == parent.Data.Id).Select(c => Items.FirstOrDefault(i => i.Data.Id == c.Data.To)).Where(i => i is not null).Select(i => i!).ToList();
        var style = parent.Data.Kind == BoardItemKind.Shape ? parent.Data : null;
        double w = Math.Max(120 / _vp.Scale, Math.Min(pb.Width, 260 / _vp.Scale)), h = Math.Max(60 / _vp.Scale, Math.Min(pb.Height, 100 / _vp.Scale));
        double gapX = 120 / _vp.Scale, gapY = 30 / _vp.Scale;
        double x = right ? pb.Right + gapX : pb.X - gapX - w;
        double y = children.Count == 0 ? pb.Y + pb.Height / 2 - h / 2 : children.Max(c => c.Bounds.Bottom) + gapY;
        var d = new BoardItemData
        {
            Kind = BoardItemKind.Shape, Shape = BoardShape.Rounded, X = x, Y = y, W = w, H = h, Text = "",
            Color = style?.Color ?? "#260A84FF", Stroke = style?.Stroke ?? "#FF0A84FF", FontSize = Math.Max(4, (style?.FontSize ?? 22 / _vp.Scale) * 0.9), LineWidth = style?.LineWidth ?? 2.5 / _vp.Scale,
        };
        var node = new BoardItem(d);
        var link = new BoardItem(new BoardItemData
        {
            Kind = BoardItemKind.Connector, From = parent.Data.Id, To = d.Id, Route = ConnectorRoute.Curved, ArrowEnd = false,
            Color = d.Stroke ?? "#FF8E8E93", LineWidth = Math.Max(1, 3 / _vp.Scale), FontSize = 18 / _vp.Scale,
        });
        AddItem(node, -1);
        AddItem(link, 0);
        Undo.Push(() => { RemoveItem(link); RemoveItem(node); Refresh(); }, () => { if (!Items.Contains(node)) AddItem(node, -1); if (!Items.Contains(link)) AddItem(link, 0); Refresh(); });
        Select(Array.Empty<Stroke>(), new[] { node });
        BeginEdit(node, isNew: false);
        // Keep the new node in view.
        var sr = ToScreen(node.Bounds);
        if (sr.Right > Bounds.Width || sr.Left < 0 || sr.Bottom > Bounds.Height || sr.Top < 0) CenterOn(new Point(d.X + d.W / 2, d.Y + d.H / 2));
    }

    /// <summary>Changes the selected connectors (route, arrows, label) as one undo step.</summary>
    public void ChangeConnectors(Action<BoardItemData> change)
    {
        var conns = _selItems.Where(i => i.IsConnector).ToList();
        if (conns.Count == 0 || Stuck()) return;
        var before = conns.Select(c => c.Data.Clone(false)).ToList();
        foreach (var c in conns) change(c.Data);
        var after = conns.Select(c => c.Data.Clone(false)).ToList();
        void Set(List<BoardItemData> state)
        {
            for (int i = 0; i < conns.Count; i++)
            {
                var d = conns[i].Data;
                d.Route = state[i].Route; d.ArrowEnd = state[i].ArrowEnd; d.ArrowStart = state[i].ArrowStart; d.Text = state[i].Text; d.LineWidth = state[i].LineWidth; d.Dash = state[i].Dash;
                UpdateConnector(conns[i]);
            }
            Refresh();
        }
        Set(after);
        Undo.Push(() => Set(before), () => Set(after));
    }

    public IReadOnlyList<BoardItem> SelectedConnectors => _selItems.Where(i => i.IsConnector).ToList();

    /// <summary>Adds a shape with room for text in the middle of the view, ready to type in.</summary>
    public void InsertShape(BoardShape shape)
    {
        if (!CheckActiveLayer()) return;
        EndEdit();
        var c = ToWorld(new Point(Bounds.Width / 2, Bounds.Height / 2));
        double w = (shape == BoardShape.Diamond ? 240 : 220) / _vp.Scale, h = (shape == BoardShape.Diamond ? 150 : 110) / _vp.Scale;
        var accent = Skin.AccentBrush.Color;
        var d = new BoardItemData
        {
            Kind = BoardItemKind.Shape, Shape = shape, X = c.X - w / 2, Y = c.Y - h / 2, W = w, H = h, FontSize = 22 / _vp.Scale, LineWidth = 2.5 / _vp.Scale,
            Color = Skin.ToHex(Color.FromArgb(0x30, accent.R, accent.G, accent.B)), Stroke = Skin.ToHex(Color.FromArgb(0xFF, accent.R, accent.G, accent.B)),
        };
        var item = new BoardItem(d);
        AddWithUndo(item);
        Tool = BoardTool.Select;
        Select(Array.Empty<Stroke>(), new[] { item });
        BeginEdit(item, isNew: false);
    }

    /// <summary>Puts a template's items in the middle of the view (or, for paper templates, sets the background). One undo step.</summary>
    public void InsertTemplate(BoardTemplate t)
    {
        EndEdit();
        var content = Template(t);
        if (content.Items.Count == 0)
        {
            if (content.Background is { } bg && bg != Doc.Background)
            {
                var old = Doc.Background;
                Doc.Background = bg;
                ApplyLook();
                Undo.Push(() => { Doc.Background = old; ApplyLook(); }, () => { Doc.Background = bg; ApplyLook(); });
            }
            return;
        }
        if (!CheckActiveLayer()) return;
        var b = BoardTemplates.Bounds(content.Items);
        var center = ToWorld(new Point(Bounds.Width / 2, Bounds.Height / 2));
        // On a board that already has things, the template goes to the right of them.
        var existing = ContentBounds();
        double ox = center.X - b.CenterX, oy = center.Y - b.CenterY;
        if (!existing.IsEmpty) { ox = existing.Right + 200 - b.X; oy = existing.Y - b.Y; }
        var datas = BoardItemsCopy.CloneWithNewIds(content.Items, ox, oy);
        var auto = Skin.ToHex(Resolve("auto"));
        foreach (var d in datas) { d.Layer = ActiveLayer.Id; if (d.Color == "auto") d.Color = auto; }
        var items = datas.Select(d => new BoardItem(d) { LightBoard = P.IsLight }).ToList();
        void Do()
        {
            foreach (var it in items.Where(i => !i.IsConnector)) if (!Items.Contains(it)) AddItem(it, -1);
            foreach (var it in items.Where(i => i.IsConnector)) if (!Items.Contains(it)) AddItem(it, 0);
            Refresh();
        }
        void UndoIt() { foreach (var it in items) RemoveItem(it); Refresh(); }
        Do();
        Undo.Push(UndoIt, Do);
        var r = items.Where(i => !i.IsConnector).Select(i => i.Bounds).Around();
        if (!r.IsEmpty) { _vp = BoardViewport.Fit(r.X, r.Y, r.Width, r.Height, Bounds.Width, Bounds.Height, 60, 2); ApplyView(); }
    }

    BoardItem? _editing;
    BoardItemData? _editState;
    bool _editingIsNew;
    string _editBefore = "";

    void CreateTextItem(Point w, bool sticky)
    {
        var d = sticky
            ? new BoardItemData { Kind = BoardItemKind.Sticky, X = w.X - 110, Y = w.Y - 110, W = 220, H = 220, Color = _s.StickyColor, FontSize = 20 }
            : new BoardItemData { Kind = BoardItemKind.Text, X = w.X, Y = w.Y - 20, W = 360, H = 44, Color = _s.PenColor == "auto" ? Skin.ToHex(Resolve("auto")) : _s.PenColor, FontSize = 24 };
        // Keep new text a comfortable size on screen at any zoom.
        d.FontSize /= _vp.Scale;
        d.W /= _vp.Scale;
        if (sticky) { d.H /= _vp.Scale; d.X = w.X - d.W / 2; d.Y = w.Y - d.H / 2; }
        var item = new BoardItem(d);
        AddItem(item, -1);
        Select(Array.Empty<Stroke>(), new[] { item });
        BeginEdit(item, isNew: true);
    }

    void BeginEdit(BoardItem item, bool isNew)
    {
        EndEdit();
        if (item.Data.Locked) { Stuck(); return; }
        _editing = item; _editState = item.Data.Clone(false);
        _editingIsNew = isNew;
        _editBefore = item.Data.Text;
        item.BeginEdit();
        SelectionChanged?.Invoke();
    }

    public bool IsEditing => _editing is not null;

    /// <summary>Finishes typing: records the change for undo, and removes a text box left empty.</summary>
    public void EndEdit(bool commitOnly = false)
    {
        var item = _editing;
        if (item is null) return;
        if (commitOnly) { item.Commit(); return; }
        _editing = null;
        bool had = item.Editor?.IsKeyboardFocusWithin == true;
        item.EndEdit();
        if (had) Focus();
        string before = _editBefore, after = item.Data.Text;
        bool empty = string.IsNullOrWhiteSpace(after) && item.Data.Kind == BoardItemKind.Text;
        if (_editingIsNew)
        {
            if (empty) { RemoveItem(item); Refresh(); return; }
            int idx = Items.IndexOf(item);
            Undo.Push(() => { RemoveItem(item); Refresh(); }, () => { if (!Items.Contains(item)) AddItem(item, idx); Refresh(); });
            return;
        }
        if (empty)
        {
            int idx = Items.IndexOf(item);
            item.Data.Text = before;
            item.Apply();
            RemoveItem(item);
            Undo.Push(() => { if (!Items.Contains(item)) AddItem(item, idx); Refresh(); }, () => { RemoveItem(item); Refresh(); });
            Refresh();
            return;
        }
        if (before != after && item.Data.IsTable) { var (was, now) = (_editState!, item.Data.Clone(false)); Undo.Push(() => { item.Data.Set(was); item.Apply(); Refresh(); }, () => { item.Data.Set(now); item.Apply(); Refresh(); }); }
        else if (before != after)
            Undo.Push(() => { item.Data.Text = before; item.Apply(); Refresh(); }, () => { item.Data.Text = after; item.Apply(); Refresh(); });
        Refresh();
    }

    /// <summary>Adds a picture (file bytes) centred at a world point, at most 640 px wide on screen.</summary>
    public void InsertImage(byte[] bytes, string ext, Point? world = null)
    {
        if (!CheckActiveLayer()) return;
        var bmp = BoardStore.Decode(bytes, BoardStore.MaxShown);
        if (bmp is null || bmp.PixelWidth < 1) { _win.Toast("That picture couldn't be opened"); return; }
        var at = world ?? ToWorld(new Point(Bounds.Width / 2, Bounds.Height / 2));
        var size = BoardStore.SizeOf(bytes); double w = Math.Max(1, size.Width), h = Math.Max(1, size.Height);
        double max = Math.Min(640, Math.Max(200, Bounds.Width * 0.6)) / _vp.Scale;
        if (w > max) { h *= max / w; w = max; }
        var d = new BoardItemData { Kind = BoardItemKind.Image, X = at.X - w / 2, Y = at.Y - h / 2, W = w, H = h };
        d.Image = "images/" + d.Id + ext.ToLowerInvariant();
        var item = new BoardItem(d, bytes, bmp);
        AddItem(item, -1);
        int idx = Items.IndexOf(item);
        Undo.Push(() => { RemoveItem(item); Refresh(); }, () => { if (!Items.Contains(item)) AddItem(item, idx); Refresh(); });
        Tool = BoardTool.Select;
        Select(Array.Empty<Stroke>(), new[] { item });
    }

    /// <summary>Adds picture files one after another, each a little further down and right; read and made ready off the UI thread.</summary>
    public async Task InsertImageFiles(IReadOnlyList<string> paths, Point? world = null)
    {
        var at = world ?? ToWorld(new Point(Bounds.Width / 2, Bounds.Height / 2));
        foreach (var path in paths)
        {
            try
            {
                var (bytes, ext) = await Task.Run(() => Readable(File.ReadAllBytes(path), Path.GetExtension(path)));
                InsertImage(bytes, ext, at);
            }
            catch (Exception ex) { _win.Toast(ex is UnauthorizedAccessException ? "macOS doesn't let Arctolite open that picture" : "That picture couldn't be opened"); }
            at += new Vector(30, 30) / _vp.Scale;
        }
    }

    /// <summary>
    /// A picture's bytes as every Arctolite Whiteboard can show them: HEIC, WebP and other kinds that Windows may not know
    /// become a PNG, and so do photos that say they should be turned.
    /// </summary>
    static (byte[], string) Readable(byte[] bytes, string ext)
    {
        using var codec = SkiaSharp.SKCodec.Create(new SkiaSharp.SKMemoryStream(bytes));
        bool plain = codec is { EncodedFormat: SkiaSharp.SKEncodedImageFormat.Png or SkiaSharp.SKEncodedImageFormat.Jpeg or SkiaSharp.SKEncodedImageFormat.Gif or SkiaSharp.SKEncodedImageFormat.Bmp } && codec.EncodedOrigin == SkiaSharp.SKEncodedOrigin.TopLeft;
        return plain || Mac.Picture(bytes) is not { } png ? (bytes, ext) : (png, ".png");
    }

    public static bool IsImageFile(string path) => PictureKinds.Contains(Path.GetExtension(path).ToLowerInvariant());
    public static readonly string[] PictureKinds = [".png", ".jpg", ".jpeg", ".gif", ".bmp", ".tif", ".tiff", ".webp", ".heic", ".heif", ".avif"];

    public static bool IsPdfFile(string path) => Path.GetExtension(path).Equals(".pdf", StringComparison.OrdinalIgnoreCase);

    /// <summary>A PDF was dropped or pasted: the window asks which pages and inserts them here.</summary>
    public event Action<string, Point>? PdfDropped;
    /// <summary>A web address was dropped or pasted: the window makes a link card here.</summary>
    public event Action<string, Point>? UrlDropped;
    /// <summary>A link card was double-clicked (or "Open" pressed): the window opens it.</summary>
    public event Action<string>? LinkOpenRequested;

    void OnDrop(object? sender, DragEventArgs e)
    {
        e.Handled = true;
        var w = ToWorld(e.GetPosition(this));
        if (e.DataTransfer.TryGetFiles() is { Length: > 0 } dropped)
        {
            DropFiles(dropped.Select(f => f.TryGetLocalPath()).OfType<string>().ToList(), w);
            return;
        }
        // A link dragged from a browser's address bar or page.
        if (e.DataTransfer.TryGetText() is { } text && text.Contains('.') && WebSnippet.NormalizeUrl(text.Trim()) is { } url) UrlDropped?.Invoke(url, w);
        else if (e.DataTransfer.TryGetText() is { Length: > 0 } words) PasteText(words, w);
    }

    /// <summary>Files dropped or pasted at a point: pictures, a PDF, or a board to open.</summary>
    public void DropFiles(IReadOnlyList<string> files, Point w)
    {
        var pictures = files.Where(IsImageFile).ToList();
        if (pictures.Count > 0) _ = InsertImageFiles(pictures, w);
        if (files.FirstOrDefault(IsPdfFile) is { } pdf) PdfDropped?.Invoke(pdf, w);
        else if (pictures.Count == 0 && files.FirstOrDefault(f => f.EndsWith(BoardStore.Extension, StringComparison.OrdinalIgnoreCase)) is { } board) BoardDropped?.Invoke(board);
        // What can't be drawn gets a card that opens it, so nothing that's dropped is just ignored.
        bool pdfTaken = false, boardTaken = pictures.Count > 0 || files.Any(IsPdfFile); var rest = files.Where(f => !IsImageFile(f) && !(IsPdfFile(f) && !pdfTaken && (pdfTaken = true)) && !(!boardTaken && f.EndsWith(BoardStore.Extension, StringComparison.OrdinalIgnoreCase) && (boardTaken = true))).ToList();
        if (rest.Count > 0) InsertFileCards(rest, pictures.Count > 0 || pdfTaken ? new Point(w.X, w.Y + 320 / _vp.Scale) : w);
    }

    /// <summary>Cards for files the board can't show, in rows of three, as one step.</summary>
    public void InsertFileCards(IReadOnlyList<string> files, Point at)
    {
        if (!CheckActiveLayer()) return; EndEdit(); const int Most = 30; double w = 300 / _vp.Scale, h = 104 / _vp.Scale, gap = 20 / _vp.Scale; int n = Math.Min(Most, files.Count), cols = Math.Min(3, n);
        var items = files.Take(Most).Select((f, i) => new BoardItem(new BoardItemData { Kind = BoardItemKind.Link, X = at.X - (cols * (w + gap) - gap) / 2 + i % cols * (w + gap), Y = at.Y - h / 2 + i / cols * (h + gap), W = w, H = h, Url = FileCard.Url(f), Text = Path.GetFileName(f.TrimEnd('/')) })).ToArray();
        PlaceCopies(new StrokeCollection(), items, null); Tool = BoardTool.Select; _win.Toast(files.Count > Most ? $"The first {Most} are on the board as cards" : n == 1 ? "It can't be shown here, so it's a card: double-click opens it" : "They can't be shown here, so they're cards: double-click opens them");
    }

    /// <summary>A board file was dropped: the window opens it.</summary>
    public event Action<string>? BoardDropped;

    /// <summary>
    /// Adds several pictures (PDF pages) in a grid centred on <paramref name="at"/>, each about a screen-third wide,
    /// as one undo step.
    /// </summary>
    public void InsertPictures(IReadOnlyList<(byte[] Png, BitmapSource Bitmap)> pngs, Point? at = null, int perRow = 4)
    {
        if (pngs.Count == 0 || !CheckActiveLayer()) return;
        EndEdit();
        var center = at ?? ToWorld(new Point(Bounds.Width / 2, Bounds.Height / 2));
        double w = Math.Max(240, Bounds.Width / Math.Min(perRow, Math.Max(1, pngs.Count)) * 0.8) / _vp.Scale, gap = 30 / _vp.Scale;
        var items = new List<BoardItem>();
        double x = 0, y = 0, rowH = 0;
        for (int i = 0; i < pngs.Count; i++)
        {
            var bmp = pngs[i].Bitmap;
            if (bmp.PixelWidth < 1) continue;
            double h = w * bmp.PixelHeight / bmp.PixelWidth;
            if (i > 0 && i % perRow == 0) { x = 0; y += rowH + gap; rowH = 0; }
            var d = new BoardItemData { Kind = BoardItemKind.Image, X = x, Y = y, W = w, H = h };
            d.Image = "images/" + d.Id + ".png";
            items.Add(new BoardItem(d, pngs[i].Png, bmp));
            x += w + gap;
            rowH = Math.Max(rowH, h);
        }
        if (items.Count == 0) { _win.Toast("Those pages couldn't be drawn"); return; }
        double totalW = items.Max(i => i.Data.X + i.Data.W), totalH = items.Max(i => i.Data.Y + i.Data.H);
        foreach (var it in items) { it.Data.X += center.X - totalW / 2; it.Data.Y += center.Y - totalH / 2; }
        void Do() { foreach (var it in items) if (!Items.Contains(it)) AddItem(it, -1); Refresh(); }
        void UndoIt() { foreach (var it in items) RemoveItem(it); Refresh(); }
        Do();
        Undo.Push(UndoIt, Do);
        Tool = BoardTool.Select;
        Select(Array.Empty<Stroke>(), items);
        var r = items.Select(i => i.Bounds).Around();
        if (!r.IsEmpty && (ToScreen(r).Width > Bounds.Width || ToScreen(r).Height > Bounds.Height)) { _vp = BoardViewport.Fit(r.X, r.Y, r.Width, r.Height, Bounds.Width, Bounds.Height, 60, 2); ApplyView(); }
        else if (!r.IsEmpty && !new Rect(Bounds.Size).Contains(ToScreen(r))) CenterOn(r.Center);
    }

    /// <summary>Adds a link card (a web page's title, address and, if there is one, a picture of it).</summary>
    public void InsertLink(string url, string? title, byte[]? png, Point? at = null)
    {
        if (!CheckActiveLayer()) return;
        EndEdit();
        var c = at ?? ToWorld(new Point(Bounds.Width / 2, Bounds.Height / 2));
        var bmp = png is null ? null : BoardStore.Decode(png, 0);
        double w = 360 / _vp.Scale, h = (bmp is null ? 96 : 96 + 360.0 * Math.Min(0.75, bmp.PixelHeight / (double)Math.Max(1, bmp.PixelWidth))) / _vp.Scale;
        var d = new BoardItemData { Kind = BoardItemKind.Link, X = c.X - w / 2, Y = c.Y - h / 2, W = w, H = h, Url = url, Text = title ?? "" };
        if (bmp is not null) d.Image = "images/" + d.Id + ".png";
        var item = new BoardItem(d, bmp is null ? null : png, bmp);
        AddWithUndo(item);
        Tool = BoardTool.Select;
        Select(Array.Empty<Stroke>(), new[] { item });
    }

    /// <summary>The single selected link card, if that's what's selected.</summary>
    public BoardItem? SelectedLink => _selStrokes.Count == 0 && _selItems.Count == 1 && _selItems[0].Data.Kind == BoardItemKind.Link ? _selItems[0] : null;

    /// <summary>The items (with their inner connectors) and strokes an export of "the selection" draws.</summary>
    public (List<BoardItem> items, StrokeCollection strokes) SelectionForExport() => (WithInnerConnectors(_selItems), new StrokeCollection(_selStrokes));

    // ───────── selection actions ─────────

    public void DeleteSelection()
    {
        if (!HasSelection || Stuck()) return;
        var strokes = new StrokeCollection(_selStrokes);
        // Connectors to anything deleted go too.
        var ids = _selItems.Select(i => i.Data.Id).ToHashSet();
        var doomed = _selItems.Concat(Items.Where(c => c.IsConnector && !_selItems.Contains(c) && (ids.Contains(c.Data.From ?? "") || ids.Contains(c.Data.To ?? "")))).ToList();
        var items = doomed.Select(i => (i, Items.IndexOf(i))).OrderBy(x => x.Item2).ToList();
        var all = Strokes;
        void Do() { foreach (var s in strokes) all.Remove(s); foreach (var (it, _) in items) RemoveItem(it); }
        Do();
        ClearSelection();
        Undo.Push(() => { foreach (var s in strokes) if (!all.Contains(s)) all.Add(s); foreach (var (it, i) in items) if (!Items.Contains(it)) AddItem(it, i); Select(strokes, items.Select(x => x.i)); }, () => { Do(); ClearSelection(); });
    }

    /// <summary>Copies of the selection, placed a little down and to the right (or centred on <paramref name="at"/>).</summary>
    void PlaceCopies(StrokeCollection strokes, IReadOnlyList<BoardItem> items, Point? at)
    {
        Vector offset;
        if (at is { } p)
        {
            var b = strokes.Count > 0 ? strokes.GetBounds() : Rect.Empty;
            foreach (var it in items) b = b.With(it.Bounds);
            offset = b.IsEmpty ? new Vector() : p - new Point(b.X + b.Width / 2, b.Y + b.Height / 2);
        }
        else offset = new Vector(24 / _vp.Scale, 24 / _vp.Scale);
        Translate(strokes, items, offset);
        var all = Strokes;
        foreach (var s in strokes) all.Add(s);
        foreach (var it in items) AddItem(it, -1);
        Undo.Push(() => { foreach (var s in strokes) all.Remove(s); foreach (var it in items) RemoveItem(it); Refresh(); },
                  () => { foreach (var s in strokes) if (!all.Contains(s)) all.Add(s); foreach (var it in items) if (!Items.Contains(it)) AddItem(it, -1); Refresh(); });
        Tool = BoardTool.Select;
        Select(strokes, items);
    }

    static BoardItem CloneItem(BoardItem it, bool newId)
    {
        var d = it.Data.Clone(newId);
        if (newId && d.Image is not null) d.Image = "images/" + d.Id + Path.GetExtension(d.Image);
        return new BoardItem(d, it.ImageBytes, it.Bitmap) { LightBoard = it.LightBoard };
    }

    /// <summary>Copies with new ids; connectors between copied items are re-pointed at the copies (others are left out).</summary>
    static List<BoardItem> CloneItems(IReadOnlyList<BoardItem> items, StrokeCollection? ink = null)
    {
        var nodes = items.Where(i => !i.IsConnector).ToList(); var groups = new Dictionary<string, string>();
        var datas = BoardItemsCopy.CloneWithNewIds(nodes.Select(i => i.Data).Concat(items.Where(i => i.IsConnector).Select(i => i.Data)), 0, 0, groups);
        foreach (var d in datas) d.Locked = false;
        var result = new List<BoardItem>();
        for (int i = 0; i < datas.Count; i++)
        {
            var src = i < nodes.Count ? nodes[i] : null;
            result.Add(new BoardItem(datas[i], src?.ImageBytes, src?.Bitmap) { LightBoard = items.Count > 0 && items[0].LightBoard });
        }
        // Copied ink goes with its group's copies.
        if (ink is not null) foreach (var s in ink) if (s.Group is { } g) s.Group = groups.TryGetValue(g, out var n) ? n : groups[g] = Guid.NewGuid().ToString("N");
        return result;
    }

    /// <summary>The items plus the connectors that join two of them (copying a mind map branch brings its lines).</summary>
    List<BoardItem> WithInnerConnectors(IEnumerable<BoardItem> items)
    {
        var list = items.ToList();
        var ids = list.Where(i => !i.IsConnector).Select(i => i.Data.Id).ToHashSet();
        foreach (var c in Items) if (c.IsConnector && !list.Contains(c) && ids.Contains(c.Data.From ?? "") && ids.Contains(c.Data.To ?? "")) list.Add(c);
        return list;
    }

    public void DuplicateSelection()
    {
        if (!HasSelection) return;
        EndEdit();
        var ink = _selStrokes.Clone(); PlaceCopies(ink, CloneItems(WithInnerConnectors(_selItems), ink), null);
    }

    // The in-app clipboard (strokes and items keep full detail); a token on the Mac's clipboard says it's still ours.
    static StrokeCollection? _clipStrokes;
    static List<BoardItem>? _clipItems;
    static string _clipToken = "";
    static readonly DataFormat<string> ClipFormat = DataFormat.CreateStringApplicationFormat("ArctoliteWhiteboard");

    /// <summary>Copies the selection here and, as a picture, to the Mac's clipboard.</summary>
    public void CopySelection(bool cut = false)
    {
        if (!HasSelection) return;
        EndEdit();
        SettleMove();
        _clipStrokes = _selStrokes.Clone();
        _clipItems = WithInnerConnectors(_selItems).Select(i => CloneItem(i, false)).ToList();
        _clipToken = Guid.NewGuid().ToString("N");
        var b = SelectionBounds().Inflate(12);
        _ = Put(BoardRenderer.Render(b, 2, Colors.White, BoardRenderer.Plain(_clipItems), _clipStrokes, true, Doc.Layers));
        if (cut) DeleteSelection();
        else _win.Toast("Copied");

        async Task Put(BitmapSource? picture)
        {
            try
            {
                var item = new DataTransferItem();
                item.Set(ClipFormat, _clipToken);
                if (picture is not null) item.SetBitmap(picture);
                var data = new DataTransfer(); data.Add(item);
                if (_win.Clipboard is { } c) await c.SetDataAsync(data);
            }
            catch (Exception ex) { Log.Warn("Whiteboard copy: " + ex.GetType().Name); }
        }
    }

    /// <summary>Pastes what was copied here, else a picture, picture files or text from the Mac's clipboard.</summary>
    public async Task Paste()
    {
        EndEdit();
        if (_win.Clipboard is not { } clip) return;
        var at = _lastMouse is { } m && new Rect(Bounds.Size).Contains(m) ? ToWorld(m) : ToWorld(new Point(Bounds.Width / 2, Bounds.Height / 2));
        try
        {
            if (!CheckActiveLayer()) return;
            if (_clipStrokes is not null && _clipItems is not null && await clip.TryGetValueAsync(ClipFormat) == _clipToken)
            {
                // Pasted things go on the active layer.
                var strokes = _clipStrokes.Clone();
                foreach (var s in strokes) s.Layer = ActiveLayer.Id;
                var items = CloneItems(_clipItems, strokes);
                foreach (var it in items) it.Data.Layer = ActiveLayer.Id;
                PlaceCopies(strokes, items, at);
                return;
            }
            if (await clip.TryGetFilesAsync() is { Length: > 0 } files)
            {
                var all = files.Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
                if (all.Any(f => !f.EndsWith(BoardStore.Extension, StringComparison.OrdinalIgnoreCase))) { DropFiles(all, at); return; }
            }
            if (await clip.TryGetBitmapAsync() is { } img)
            {
                InsertImage(await Task.Run(() => BoardStore.EncodePng(img)), ".png", at);
                return;
            }
            if (await clip.TryGetTextAsync() is { Length: > 0 } text)
            {
                // A copied web address becomes a link card.
                var trimmed = text.Trim();
                if (trimmed.StartsWith("http", StringComparison.OrdinalIgnoreCase) && WebSnippet.NormalizeUrl(trimmed) is { } url) { UrlDropped?.Invoke(url, at); return; }
                PasteText(text, at);
                return;
            }
        }
        catch (Exception ex) { Log.Warn("Whiteboard paste: " + ex.GetType().Name); }
        _win.Toast("Nothing to paste");
    }

    void PasteText(string text, Point at)
    {
        if (!CheckActiveLayer()) return;
        // Cells from a spreadsheet become a table.
        if (BoardTable.FromText(text) is { } cells) { InsertTable(cells, at); return; }
        var d = new BoardItemData { Kind = BoardItemKind.Text, X = at.X, Y = at.Y, W = 420 / _vp.Scale, H = 44, Text = text, FontSize = 22 / _vp.Scale, Color = Skin.ToHex(Resolve(_s.PenColor)) };
        PlaceCopies(new StrokeCollection(), new[] { new BoardItem(d) }, null);
    }

    bool _recognizing;

    /// <summary>
    /// Handwriting to text: the selected ink is recognised (by macOS, on this Mac) and replaced by a text box
    /// in the same place, colour and layer — one undo step. Says why when it can't.
    /// </summary>
    public async Task ConvertInkToText()
    {
        if (_recognizing) return;
        EndEdit();
        var strokes = new StrokeCollection(_selStrokes.Where(Editable));
        if (strokes.Count == 0) { _win.Toast("Select some handwriting first"); return; }
        _recognizing = true;
        _win.Toast("Reading your handwriting…");
        Handwriting.Result result;
        try { result = await Handwriting.RecognizeAsync(strokes, _vp.Scale); }
        finally { _recognizing = false; }
        if (result.Text is not { } text) { _win.Toast(result.Error ?? "No words were recognised"); return; }
        // The ink may have changed while it was being read.
        var all = Strokes;
        if (strokes.Any(s => !all.Contains(s))) { _win.Toast("The ink changed: try again"); return; }
        var b = strokes.GetBounds();
        int lines = text.Split('\n').Length;
        var color = strokes.GroupBy(s => Color.FromRgb(s.Look.Color.R, s.Look.Color.G, s.Look.Color.B))
            .OrderByDescending(g => g.Count()).First().Key;
        var d = new BoardItemData
        {
            Kind = BoardItemKind.Text, X = b.X, Y = b.Y, W = Math.Max(b.Width * 1.15, 120 / _vp.Scale), H = b.Height, Text = text,
            FontSize = InkText.FontSizeFor(b.Height, lines), Color = Skin.ToHex(color), Layer = LayerId(strokes[0]),
        };
        var item = new BoardItem(d);
        void Do() { all.Remove(new StrokeCollection(strokes.Where(all.Contains))); if (!Items.Contains(item)) AddItem(item, -1); }
        void UndoIt() { RemoveItem(item); foreach (var s in strokes) if (!all.Contains(s)) all.Add(s); }
        Do();
        Undo.Push(() => { UndoIt(); Select(strokes, Array.Empty<BoardItem>()); }, () => { Do(); Select(Array.Empty<Stroke>(), new[] { item }); });
        Tool = BoardTool.Select;
        Select(Array.Empty<Stroke>(), new[] { item });
        _win.Toast("Converted to text: double-click it to fix a word", "Undo", () => Undo.Undo());
    }

    /// <summary>Recolours the selected ink, notes and text (with undo). False when nothing is selected.</summary>
    public bool RecolorSelection(Color c)
    {
        if (!HasSelection || Stuck()) return false;
        var strokes = _selStrokes.ToList();
        var oldStroke = strokes.Select(s => s.Look.Color).ToList();
        var items = _selItems.Where(i => i.Data.Kind is not BoardItemKind.Image and not BoardItemKind.Link).ToList();
        var oldItems = items.Select(i => (i.Data.Color, i.Data.Stroke)).ToList();
        var hex = Skin.ToHex(c);
        // A shape takes a see-through tint of the colour with a solid outline (sticky colours are already light).
        var tint = Skin.ToHex(c.A < 0xFF || c == Colors.White ? c : Color.FromArgb(0x30, c.R, c.G, c.B));
        void Set(bool redo)
        {
            for (int i = 0; i < strokes.Count; i++) strokes[i].Look = strokes[i].Look with { Color = redo ? c : oldStroke[i] };
            for (int i = 0; i < items.Count; i++)
            {
                var d = items[i].Data;
                bool shape = d.Kind == BoardItemKind.Shape;
                // A shape without a fill, or a solid one, stays that way.
                var was = Skin.Parse(oldItems[i].Color, Colors.Transparent); var fill = d.IsTable || was.A == 0 ? oldItems[i].Color : was.A == 255 && c.A == 255 ? hex : tint;
                d.Color = redo ? (shape ? fill : hex) : oldItems[i].Color;
                if (shape) d.Stroke = redo ? hex : oldItems[i].Stroke;
                items[i].Apply();
            }
        }
        Set(true);
        Undo.Push(() => Set(false), () => Set(true));
        return true;
    }

    /// <summary>Moves the selected items above (or below) everything else.</summary>
    public void Arrange(bool front)
    {
        var items = _selItems.ToList();
        if (items.Count == 0) return;
        var before = Items.ToList();
        void Order(IList<BoardItem> order) { Items.Clear(); Items.AddRange(order); RebuildLayers(); }
        var after = before.Except(items).ToList();
        if (front) after.AddRange(items); else after.InsertRange(0, items);
        Order(after);
        Undo.Push(() => Order(before), () => Order(after));
    }

    // ───────── keyboard ─────────

    /// <summary>The board's shortcuts (the window passes its key presses here). True when the key was used.</summary>
    public bool HandleKey(KeyEventArgs e)
    {
        var key = e.Key;
        var mods = e.KeyModifiers;
        bool cmd = (mods & KeyModifiers.Meta) != 0, shift = (mods & KeyModifiers.Shift) != 0, alt = (mods & KeyModifiers.Alt) != 0;
        bool typing = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is TextBox;
        if (_editing is not null)
        {
            if (key == Key.Escape) { EndEdit(); return true; }
            if (key == Key.Tab && _editing.Data.IsTable && mods is KeyModifiers.None or KeyModifiers.Shift) { NextCell(shift ? -1 : 1); return true; }
            if (cmd && !shift && !alt && key is Key.B or Key.I or Key.U) { ChangeWhileTyping(key); return true; }
            return false;
        }
        if (typing) return false;
        if (cmd)
        {
            switch (key)
            {
                case Key.Z when shift: Undo.Redo(); return true;
                case Key.Z: Undo.Undo(); return true;
                case Key.Y: Undo.Redo(); return true;
                case Key.C when alt: CopyStyle(); return true;
                case Key.V when alt: PasteStyle(); return true;
                case Key.G when shift: Ungroup(); return true;
                case Key.G: GroupSelection(); return true;
                case Key.L when HasSelection: LockSelection(!Frozen); return true;
                case Key.B: Style(d => d.Bold = !d.Bold, d => d.Bold); return true;
                case Key.I: Style(d => d.Italic = !d.Italic, d => d.Italic); return true;
                case Key.U: Style(d => d.Underline = !d.Underline, d => d.Underline); return true;
                case Key.OemCloseBrackets: Arrange(true); return true;
                case Key.OemOpenBrackets: Arrange(false); return true;
                case Key.C: CopySelection(); return true;
                case Key.X: CopySelection(cut: true); return true;
                case Key.V: _ = Paste(); return true;
                case Key.D: DuplicateSelection(); return true;
                case Key.A: SelectAll(); return true;
                case Key.D0 or Key.NumPad0: ZoomTo(1); return true;
                case Key.D1 or Key.NumPad1: FitToContent(); return true;
                case Key.OemPlus or Key.Add: ZoomBy(1.25); return true;
                case Key.OemMinus or Key.Subtract: ZoomBy(0.8); return true;
            }
            return false;
        }
        if (mods != ModifierKeys.None && mods != ModifierKeys.Shift) return false;
        switch (key)
        {
            case Key.Space: SetSpace(true); return true;
            case Key.Delete or Key.Back: DeleteSelection(); return true;
            case Key.Escape when HasSelection: ClearSelection(); return true;
            case Key.V: Tool = BoardTool.Select; return true;
            case Key.P: Tool = BoardTool.Pen; return true;
            case Key.H: Tool = BoardTool.Highlighter; return true;
            case Key.E: Tool = BoardTool.Eraser; return true;
            case Key.S: Tool = BoardTool.Shape; return true;
            case Key.T: Tool = BoardTool.Text; return true;
            case Key.N: Tool = BoardTool.Sticky; return true;
            case Key.Return when _selItems.Count == 1 && _selStrokes.Count == 0 && _selItems[0].CanEdit: BeginEdit(_selItems[0], false); return true;
            case Key.Left or Key.Right or Key.Up or Key.Down when HasSelection:
            {
                if (Stuck()) return true;
                double step = (shift ? 20 : 2) / _vp.Scale;
                var d = key switch { Key.Left => new Vector(-step, 0), Key.Right => new Vector(step, 0), Key.Up => new Vector(0, -step), _ => new Vector(0, step) };
                var strokes = new StrokeCollection(_selStrokes);
                var items = _selItems.ToList();
                Translate(strokes, items, d);
                Undo.Push(() => { Translate(strokes, items, -d); Refresh(); }, () => { Translate(strokes, items, d); Refresh(); });
                Refresh();
                return true;
            }
        }
        return false;
    }

    // ───────── layers ─────────

    /// <summary>
    /// The paper: a solid colour with dots, a grid or ruled lines, drawn with one tiled brush that follows the pan and
    /// zoom (only the visible area is ever drawn; the spacing doubles when you zoom far out so it never gets busy).
    /// </summary>
    sealed class PatternLayer : FrameworkElement
    {
        readonly BoardCanvas _c;
        public PatternLayer(BoardCanvas c) { _c = c; IsHitTestVisible = false; }

        public override void Render(DrawingContext dc)
        {
            var size = new Rect(Bounds.Size);
            dc.DrawRectangle(new SolidColorBrush(_c.BoardColor), null, size);
            var bg = _c.Doc.Background;
            if (bg == BoardBackground.Plain || size.Width < 1 || size.Height < 1) return;
            var vp = _c.Viewport;
            double t = 32 * vp.Scale;
            while (t < 18) t *= 2;
            while (t > 96) t /= 2;
            var ink = _c.P.IsLight ? Color.FromArgb(0x30, 0, 0, 0) : Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF);
            double ox = Mod(vp.OffsetX, t), oy = Mod(vp.OffsetY, t), px = _c.Pixels;
            if (bg == BoardBackground.Dots) { ox -= t / 2; oy -= t / 2; }
            dc.Custom(new Op(size, bg, t, ox, oy, 1 / px, new SkiaSharp.SKColor(ink.R, ink.G, ink.B, ink.A)));
        }
        static double Mod(double a, double b) { a %= b; return a < 0 ? a + b : a; }

        /// <summary>All the dots or lines in one call to the graphics card.</summary>
        sealed class Op(Rect size, BoardBackground bg, double t, double ox, double oy, double pixel, SkiaSharp.SKColor ink) : ICustomDrawOperation
        {
            public Rect Bounds => size;
            public bool HitTest(Point p) => false;
            public bool Equals(ICustomDrawOperation? other) => ReferenceEquals(this, other);
            public void Dispose() { }
            public void Render(ImmediateDrawingContext dc)
            {
                if (dc.TryGetFeature<ISkiaSharpApiLeaseFeature>() is not { } f) return;
                using var lease = f.Lease();
                using var paint = new SkiaSharp.SKPaint { Color = ink, IsStroke = true };
                var pts = new List<SkiaSharp.SKPoint>();
                if (bg == BoardBackground.Dots)
                {
                    for (double y = oy; y < size.Height + t; y += t) for (double x = ox; x < size.Width + t; x += t) pts.Add(new((float)x, (float)y));
                    paint.IsAntialias = true; paint.StrokeCap = SkiaSharp.SKStrokeCap.Round; paint.StrokeWidth = 3.2f;
                    lease.SkCanvas.DrawPoints(SkiaSharp.SKPointMode.Points, pts.ToArray(), paint);
                    return;
                }
                // Lines lie on whole pixels, one point thick.
                paint.StrokeWidth = 1;
                double Snap(double v) => Math.Round(v / pixel) * pixel + 0.5;
                for (double y = oy; y < size.Height + 1; y += t) { pts.Add(new(0, (float)Snap(y))); pts.Add(new((float)size.Width, (float)Snap(y))); }
                if (bg == BoardBackground.Grid) for (double x = ox; x < size.Width + 1; x += t) { pts.Add(new((float)Snap(x), 0)); pts.Add(new((float)Snap(x), (float)size.Height)); }
                lease.SkCanvas.DrawPoints(SkiaSharp.SKPointMode.Lines, pts.ToArray(), paint);
            }
        }
    }

    /// <summary>On-screen helpers above the board: the lasso, the selection box and handle, and the eraser circle.</summary>
    sealed class OverlayLayer : FrameworkElement
    {
        readonly BoardCanvas _c;
        public OverlayLayer(BoardCanvas c) { _c = c; IsHitTestVisible = false; }

        public override void Render(DrawingContext dc)
        {
            var accent = _c.P.AccentInk;
            if (_c._g == Gesture.Lasso && _c._lasso.Count > 1)
            {
                var geo = new StreamGeometry();
                using (var ctx = geo.Open())
                {
                    ctx.BeginFigure(_c.ToScreen(_c._lasso[0]), true);
                    foreach (var q in _c._lasso.Skip(1)) ctx.LineTo(_c.ToScreen(q));
                    ctx.EndFigure(false);
                }
                dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(0x18, accent.Color.R, accent.Color.G, accent.Color.B)), new Pen(accent, 1.5) { DashStyle = DashStyle.Dash }, geo);
            }
            if (_c.SelectionScreenRect is { } r && !r.IsEmpty)
            {
                r = r.Inflate(6);
                if (_c.Turned is null) dc.DrawRoundedRectangle(null, new Pen(accent, 1.5) { DashStyle = DashStyle.Dash }, r, 6, 6);
                // Selected ink gets a soft highlight so you can see which strokes are in.
                // (Not for hundreds: the box says it, and a pan stays quick.)
                var by = _c._dragged ? _c._moveTotal : default;
                if (_c._selStrokes.Count <= 200) foreach (var s in _c._selStrokes)
                {
                    var b = _c.ToScreen(s.GetBounds().Translate(by));
                    if (!b.IsEmpty) dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(0x14, accent.Color.R, accent.Color.G, accent.Color.B)), null, b);
                }
            }
            _c.DrawHandles(dc, accent);
            if (_c._tool == BoardTool.Eraser && _c._hover is { } p)
            {
                double rad = Math.Max(2, _c._s.EraserSize) / 2;
                dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(0x30, 0x80, 0x80, 0x80)), new Pen(_c.P.Text, 1), p, rad, rad);
            }
        }
    }
}
