using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Arctolite.Core.Apps.Whiteboard;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Whiteboard;

/// <summary>The whiteboard's tools.</summary>
public enum BoardTool { Select, Pen, Highlighter, Eraser, Shape, Text, Sticky, Hand }

/// <summary>
/// The endless board: ink, sticky notes, text boxes and pictures on a canvas you can pan and zoom (10% – 800%).
/// Input comes from three places and is handled by hand so each behaves as you'd expect:
/// <list type="bullet">
/// <item>Pen: draws with pressure; the eraser end erases; while it's near the screen, touches are ignored (palm rejection).</item>
/// <item>Touch: one finger draws (when "Draw with finger" is on) or pans; two fingers pan and pinch-zoom.</item>
/// <item>Mouse: the left button uses the tool, the middle button (or Space + drag) pans, Ctrl + wheel zooms.</item>
/// </list>
/// Ink is a StrokeCollection shown by an InkPresenter (it never takes input itself). Every change goes on the undo stack.
/// </summary>
public sealed class BoardCanvas : Grid
{
    readonly AppWindow _win;
    readonly WhiteboardSettings _s;
    readonly PatternLayer _pattern;
    readonly Canvas _world = new() { ClipToBounds = false };
    /// <summary>One view per layer (items, then ink), bottom first in <see cref="_world"/>.</summary>
    readonly Dictionary<string, LayerView> _views = new();
    /// <summary>The strokes near the view (the only ones drawn, see <see cref="Recull"/>) and the layer view each is in.</summary>
    readonly Dictionary<Stroke, LayerView> _shownIn = new();
    readonly SpatialGrid<Stroke> _grid = new(512);
    /// <summary>Each stroke's place in the board's drawing order (the ink presenter only holds some, in this order).</summary>
    readonly Dictionary<Stroke, double> _order = new();
    double _nextOrder;
    BoardRect _realized = BoardRect.Empty;
    readonly MatrixTransform _worldTransform = new();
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
    {
        _win = win;
        _s = settings;
        ClipToBounds = true;
        Background = Brushes.Transparent;
        Focusable = true;
        FocusVisualStyle = null;
        AllowDrop = true;
        Stylus.SetIsPressAndHoldEnabled(this, false);
        Stylus.SetIsFlicksEnabled(this, false);
        Stylus.SetIsTapFeedbackEnabled(this, false);
        Stylus.SetIsTouchFeedbackEnabled(this, false);

        _pattern = new PatternLayer(this);
        _overlay = new OverlayLayer(this);
        _world.RenderTransform = _worldTransform;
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
            if (_pendingView && e.NewSize.Width > 0 && e.NewSize.Height > 0) { _pendingView = false; ApplyLoadedView(); return; }
            // Keep the centre where it was when the window resizes.
            if (e.PreviousSize.Width > 0 && e.PreviousSize.Height > 0)
                _vp.Pan((e.NewSize.Width - e.PreviousSize.Width) / 2, (e.NewSize.Height - e.PreviousSize.Height) / 2);
            ApplyView(save: false);
        };

        PreviewStylusInAirMove += (_, e) =>
        {
            if (!IsPen(e.StylusDevice)) return;
            NotePen();
            if (_tool == BoardTool.Eraser || e.StylusDevice.Inverted) { _hover = e.GetPosition(this); _overlay.InvalidateVisual(); }
        };
        StylusInRange += (_, e) => { if (IsPen(e.StylusDevice)) NotePen(); };
        StylusOutOfRange += (_, e) => { if (IsPen(e.StylusDevice)) { _penInRange = false; _lastPen = DateTime.UtcNow; } };
        PreviewStylusDown += OnStylusDown;
        PreviewStylusMove += OnStylusMove;
        PreviewStylusUp += OnStylusUp;
        LostStylusCapture += (_, e) => { if (_owner == "p") PointerUp("p"); };
        PreviewTouchDown += OnTouchDown;
        PreviewTouchMove += OnTouchMove;
        PreviewTouchUp += OnTouchUp;
        LostTouchCapture += (_, e) => { if (_touches.ContainsKey(e.TouchDevice.Id)) EndTouch(e.TouchDevice.Id); };
        PreviewMouseDown += OnMouseDown;
        PreviewMouseMove += OnMouseMove;
        PreviewMouseUp += OnMouseUp;
        LostMouseCapture += (_, _) => { if (_owner == "m") PointerUp("m"); };
        MouseLeave += (_, _) => { _hover = null; _overlay.InvalidateVisual(); };
        PreviewMouseWheel += OnWheel;
        Drop += OnDrop;
        UpdateCursor();
    }

    public AppPalette P => _win.P;

    // ───────── loading ─────────

    /// <summary>Shows a board (replacing whatever was here) and fixes ink colours for the current look.</summary>
    public void Load(BoardDoc doc, StrokeCollection strokes, IReadOnlyDictionary<string, byte[]> images)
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
        foreach (var s in strokes) if (InkLayer.Get(s) is not { } id || !ids.Contains(id)) InkLayer.Set(s, doc.Layers[0].Id);
        HookStrokes(old, strokes);
        foreach (var d in doc.Items)
        {
            byte[]? bytes = d.Image is { } name && images.TryGetValue(name, out var b) ? b : null;
            var item = new BoardItem(d, bytes);
            item.OnApplied = ItemApplied;
            Items.Add(item);
        }
        RebuildLayers();
        FixContrast();
        Undo.Clear();
        // A hidden canvas has no size yet: the view is set up once it's shown.
        if (ActualWidth > 0 && ActualHeight > 0 && IsVisible) ApplyLoadedView();
        else _pendingView = true;
    }

    bool _pendingView;

    void ApplyLoadedView()
    {
        if (Doc.Zoom > 0 && (Doc.ViewX != 0 || Doc.ViewY != 0 || Doc.Zoom != 1))
        {
            // The saved view is the world point at the centre of the screen and the zoom.
            _vp = new BoardViewport(Doc.Zoom, 0, 0);
            _vp.OffsetX = ActualWidth / 2 - Doc.ViewX * _vp.Scale;
            _vp.OffsetY = ActualHeight / 2 - Doc.ViewY * _vp.Scale;
        }
        else if (Items.Count > 0 || Strokes.Count > 0) { FitToContent(); return; }
        else _vp = new BoardViewport(1, ActualWidth / 2, ActualHeight / 2);
        ApplyView(save: false);
    }

    /// <summary>Copies the board into a snapshot for saving (UI thread). Includes a thumbnail.</summary>
    public BoardSnapshot Snapshot(string path)
    {
        EndEdit(commitOnly: true);
        var (cx, cy) = _vp.ToWorld(ActualWidth / 2, ActualHeight / 2);
        Doc.ViewX = cx; Doc.ViewY = cy; Doc.Zoom = _vp.Scale;
        Doc.Items = Items.Select(i => i.Data).ToList();
        Doc.Version = BoardFormat.CurrentVersion;
        Doc.Modified = DateTime.Now;
        byte[] isf;
        using (var ms = new MemoryStream()) { Strokes.Save(ms, true); isf = ms.ToArray(); }
        var images = new Dictionary<string, byte[]>();
        foreach (var it in Items) if (it.Data.Image is { } n && it.ImageBytes is { } b) images[n] = b;
        byte[]? thumb = null;
        try { thumb = BoardStore.EncodePng(BoardRenderer.Thumbnail(ContentBounds(), BoardColor, Items, Strokes, Doc.Layers)); }
        catch (Exception ex) { Log.Warn("Whiteboard thumbnail: " + ex.Message); }
        return new BoardSnapshot(path, BoardStore.ToJson(Doc), isf, images, thumb);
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
            var c = s.DrawingAttributes.Color;
            if (c.R == from.R && c.G == from.G && c.B == from.B && c.A > 0 && !s.DrawingAttributes.IsHighlighter) s.DrawingAttributes.Color = Color.FromArgb(c.A, to.R, to.G, to.B);
        }
        foreach (var it in Items)
        {
            if (it.Data.Kind == BoardItemKind.Text && Theme.Parse(it.Data.Color, to) == from) it.Data.Color = Theme.ToHex(to);
            if (it.LightBoard != P.IsLight || it.Data.Kind == BoardItemKind.Text) { it.LightBoard = P.IsLight; it.Apply(); }
        }
    }

    /// <summary>A colour setting as a colour ("auto" is black on a light board, white on a dark one).</summary>
    public Color Resolve(string setting) => setting == "auto" ? (P.IsLight ? Colors.Black : Colors.White) : Theme.Parse(setting, Colors.Black);

    // ───────── view ─────────

    void ApplyView(bool save = true)
    {
        _worldTransform.Matrix = new Matrix(_vp.Scale, 0, 0, _vp.Scale, _vp.OffsetX, _vp.OffsetY);
        Recull();
        _pattern.InvalidateVisual();
        _overlay.InvalidateVisual();
        ViewChanged?.Invoke();
        if (save) _viewDirty = true;
    }

    bool _viewDirty;
    /// <summary>True (once) when the view moved since the last call: the window saves the view with the next save.</summary>
    public bool TakeViewDirty() { var d = _viewDirty; _viewDirty = false; return d; }

    public Point ToWorld(Point screen) { var (x, y) = _vp.ToWorld(screen.X, screen.Y); return new Point(x, y); }
    public Point ToScreen(Point world) { var (x, y) = _vp.ToScreen(world.X, world.Y); return new Point(x, y); }
    public Rect ToScreen(Rect world) => world.IsEmpty ? Rect.Empty : new Rect(ToScreen(world.TopLeft), ToScreen(world.BottomRight));

    /// <summary>The pan and zoom (for the background pattern).</summary>
    public BoardViewport Viewport => _vp;

    /// <summary>Moves the board by a screen distance (a sideways touchpad swipe, the minimap).</summary>
    public void PanBy(double dx, double dy) { _vp.Pan(dx, dy); ApplyView(); }

    /// <summary>Puts the world point <paramref name="w"/> in the middle of the view (the minimap).</summary>
    public void CenterOn(Point w)
    {
        var (sx, sy) = _vp.ToScreen(w.X, w.Y);
        _vp.Pan(ActualWidth / 2 - sx, ActualHeight / 2 - sy);
        ApplyView();
    }

    /// <summary>The part of the board the view shows, in world coordinates.</summary>
    public BoardRect ViewWorld => ViewCulling.ViewOf(_vp, ActualWidth, ActualHeight);

    // ───────── virtualised drawing ─────────

    static BoardRect Br(Rect r) => r.IsEmpty ? BoardRect.Empty : new BoardRect(r.X, r.Y, r.Width, r.Height);

    /// <summary>Follows a (new) stroke collection: every stroke goes in the spatial grid; only those near the view are drawn.</summary>
    void HookStrokes(StrokeCollection? old, StrokeCollection now)
    {
        if (old is not null)
        {
            old.StrokesChanged -= OnStrokesChanged;
            foreach (var s in old) s.Invalidated -= OnStrokeInvalidated;
        }
        _grid.Clear();
        _order.Clear();
        foreach (var v in _views.Values) v.Shown.Clear();
        _shownIn.Clear();
        _nextOrder = 0;
        foreach (var s in now)
        {
            s.Invalidated += OnStrokeInvalidated;
            _order[s] = _nextOrder++;
            _grid.Set(s, Br(s.GetBounds()));
        }
        now.StrokesChanged += OnStrokesChanged;
        _realized = BoardRect.Empty;
    }

    void OnStrokesChanged(object? sender, StrokeCollectionChangedEventArgs e)
    {
        // Erasing part of a stroke replaces it with its pieces, in its place in the drawing order.
        double? inherit = e.Removed.Count > 0 && e.Added.Count > 0 && _order.TryGetValue(e.Removed[0], out var o) ? o : null;
        foreach (var s in e.Removed)
        {
            s.Invalidated -= OnStrokeInvalidated;
            _grid.Remove(s);
            _order.Remove(s);
            HideStroke(s);
        }
        int i = 0;
        foreach (var s in e.Added)
        {
            s.Invalidated -= OnStrokeInvalidated;
            s.Invalidated += OnStrokeInvalidated;
            _order[s] = inherit is { } k ? k + 1e-6 * ++i : _nextOrder++;
            UpdateStroke(s);
        }
    }

    void OnStrokeInvalidated(object? sender, EventArgs e)
    {
        // The stroke being drawn stays drawn (its bounds are worked out once it's finished).
        if (sender is Stroke s && s != _stroke && _order.ContainsKey(s)) UpdateStroke(s);
    }

    /// <summary>Files a stroke in the grid again and draws it or not, depending on whether it's near the view.</summary>
    void UpdateStroke(Stroke s)
    {
        var b = Br(s.GetBounds());
        _grid.Set(s, b);
        bool want = ShouldShow(s, b);
        var view = ViewFor(s);
        if (_shownIn.TryGetValue(s, out var now) && (!want || now != view)) HideStroke(s);
        if (want && !_shownIn.ContainsKey(s)) ShowStroke(s);
    }

    void HideStroke(Stroke s)
    {
        if (_shownIn.Remove(s, out var v)) v.Shown.Remove(s);
    }

    bool ShouldShow(Stroke s, BoardRect b) => s == _stroke || b.Intersects(_realized);

    void ShowStroke(Stroke s)
    {
        if (ViewFor(s) is not { } view) return;
        var shown = view.Shown;
        // Binary search for its place in the drawing order.
        double key = _order.TryGetValue(s, out var k) ? k : double.MaxValue;
        int lo = 0, hi = shown.Count;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if ((_order.TryGetValue(shown[mid], out var m) ? m : double.MaxValue) <= key) lo = mid + 1; else hi = mid;
        }
        _shownIn[s] = view;
        shown.Insert(lo, s);
    }

    /// <summary>
    /// Realises the part of the board around the view: strokes near it go into the ink presenter, items far from it
    /// are collapsed (not measured or drawn). Runs only when the view leaves the realised area (see <see cref="ViewCulling"/>).
    /// </summary>
    void Recull(bool force = false)
    {
        if (ActualWidth <= 0 || ActualHeight <= 0) return;
        var view = ViewWorld;
        if (!force && !ViewCulling.NeedsRecull(view, _realized)) return;
        _realized = ViewCulling.Realize(view);
        var want = _grid.Query(_realized);
        if (_stroke is not null) want.Add(_stroke);
        foreach (var lv in _views.Values)
        {
            var gone = new StrokeCollection();
            foreach (var s in lv.Shown) if (!want.Contains(s)) gone.Add(s);
            if (gone.Count == 0) continue;
            foreach (var s in gone) _shownIn.Remove(s);
            if (gone.Count == lv.Shown.Count) lv.Shown.Clear(); else lv.Shown.Remove(gone);
        }
        var add = want.Where(s => !_shownIn.ContainsKey(s)).OrderBy(s => _order.TryGetValue(s, out var k) ? k : double.MaxValue);
        foreach (var group in add.GroupBy(ViewFor))
        {
            if (group.Key is not { } lv) continue;
            if (lv.Shown.Count == 0)
            {
                var list = group.ToList();
                foreach (var s in list) _shownIn[s] = lv;
                lv.Shown.Add(new StrokeCollection(list));
            }
            else foreach (var s in group) ShowStroke(s);
        }
        foreach (var it in Items) CullItem(it);
    }

    void CullItem(BoardItem it)
    {
        bool show = it == _editing || _selItems.Contains(it) || Br(it.Bounds).Intersects(_realized);
        var v = show ? Visibility.Visible : Visibility.Collapsed;
        if (it.Element.Visibility != v) it.Element.Visibility = v;
    }

    /// <summary>How many strokes and items are drawn right now (for tests and the status line).</summary>
    public (int Strokes, int Items) Realized => (_shownIn.Count, Items.Count(i => i.Element.Visibility == Visibility.Visible));

    // ───────── layers ─────────

    /// <summary>A layer on screen: its items, then its ink (only the strokes near the view).</summary>
    sealed class LayerView
    {
        public readonly BoardLayerData Data;
        public readonly Canvas Root = new() { ClipToBounds = false };
        public readonly Canvas ItemCanvas = new();
        public readonly InkPresenter Ink = new() { IsHitTestVisible = false };
        public readonly StrokeCollection Shown = new();

        public LayerView(BoardLayerData data)
        {
            Data = data;
            Root.Children.Add(ItemCanvas);
            Root.Children.Add(Ink);
            Ink.Strokes = Shown;
            Root.Visibility = data.Hidden ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    /// <summary>Raised when layers are added, removed, renamed, reordered, hidden, locked or made active.</summary>
    public event Action? LayersChanged;

    public IReadOnlyList<BoardLayerData> Layers => Doc.Layers;

    public BoardLayerData ActiveLayer => Doc.Layers.FirstOrDefault(l => l.Id == Doc.ActiveLayer) ?? Doc.Layers[^1];

    string LayerId(Stroke s) => BoardLayers.Resolve(Doc.Layers, InkLayer.Get(s));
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
        foreach (var v in _views.Values) { v.ItemCanvas.Children.Clear(); v.Shown.Clear(); }
        _views.Clear();
        _shownIn.Clear();
        _world.Children.Clear();
        foreach (var l in Doc.Layers)
        {
            var v = new LayerView(l);
            _views[l.Id] = v;
            _world.Children.Add(v.Root);
        }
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
            for (int k = 0; k < strokes.Count; k++) InkLayer.Set(strokes[k], redo ? id : oldS[k]);
            for (int k = 0; k < items.Count; k++) items[k].Data.Layer = redo ? id : oldI[k];
            RebuildLayers();
            DropUneditableSelection();
        }
        Set(true);
        Undo.Push(() => Set(false), () => Set(true));
        var l = LayerOf(id)!;
        _win.Toast($"Moved to “{l.Name}”");
    }

    public void ZoomBy(double factor) { _vp.ZoomAt(factor, ActualWidth / 2, ActualHeight / 2); ApplyView(); }

    public void ZoomTo(double scale) { _vp.ZoomTo(scale, ActualWidth / 2, ActualHeight / 2); ApplyView(); }

    /// <summary>Shows everything on the board (or the middle of an empty board at 100%).</summary>
    public void FitToContent()
    {
        var b = ContentBounds();
        if (b.IsEmpty) _vp = new BoardViewport(1, ActualWidth / 2, ActualHeight / 2);
        else _vp = BoardViewport.Fit(b.X, b.Y, b.Width, b.Height, ActualWidth, ActualHeight, 60, 2);
        ApplyView();
    }

    /// <summary>The world rectangle that holds every stroke and item (empty for an empty board).</summary>
    public Rect ContentBounds()
    {
        var r = Strokes.Count > 0 ? Strokes.GetBounds() : Rect.Empty;
        foreach (var it in Items) r.Union(it.Bounds);
        return r;
    }

    // ───────── input: pen ─────────

    static bool IsPen(StylusDevice? d) => d?.TabletDevice?.Type == TabletDeviceType.Stylus;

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

    bool InEditor(object? source) => _editing?.Editor is { } ed && source is DependencyObject d && IsInside(d, ed);

    static bool IsInside(DependencyObject d, DependencyObject ancestor)
    {
        for (var x = d; x is not null; x = x is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(x) : LogicalTreeHelper.GetParent(x))
            if (ReferenceEquals(x, ancestor)) return true;
        return false;
    }

    // What the pen in use can report, worked out when it touches down.
    bool _penPressure, _penTilt;
    double _penTiltAtDown;

    /// <summary>The pen's barrel (side) button is held.</summary>
    static bool BarrelDown(StylusDevice d)
    {
        try
        {
            foreach (var b in d.StylusButtons)
                if (b.Guid == StylusPointProperties.BarrelButton.Id && b.StylusButtonState == StylusButtonState.Down) return true;
        }
        catch { }
        return false;
    }

    /// <summary>How tilted the pen is (0 upright … 1 laid over), when the digitizer reports tilt.</summary>
    static double TiltOf(StylusPoint sp, StylusPointDescription d)
    {
        try
        {
            static double Degrees(int v, StylusPointPropertyInfo i, double fullScale)
            {
                if (i.Unit == StylusPointPropertyUnit.Degrees && i.Resolution > 0) return v / i.Resolution;
                double span = Math.Max(Math.Abs(i.Minimum), Math.Abs(i.Maximum));
                return span > 0 ? v * fullScale / span : 0;
            }
            var x = StylusPointProperties.XTiltOrientation;
            var y = StylusPointProperties.YTiltOrientation;
            if (d.HasProperty(x) && d.HasProperty(y))
                return PenDynamics.TiltFromXY(Degrees(sp.GetPropertyValue(x), d.GetPropertyInfo(x), 90), Degrees(sp.GetPropertyValue(y), d.GetPropertyInfo(y), 90));
            var alt = StylusPointProperties.AltitudeOrientation;
            if (d.HasProperty(alt)) return PenDynamics.TiltFromAltitude(Degrees(sp.GetPropertyValue(alt), d.GetPropertyInfo(alt), 90));
        }
        catch { } // a driver that lists a property it doesn't fill in
        return 0;
    }

    static bool HasTilt(StylusPointDescription d) =>
        (d.HasProperty(StylusPointProperties.XTiltOrientation) && d.HasProperty(StylusPointProperties.YTiltOrientation)) || d.HasProperty(StylusPointProperties.AltitudeOrientation);

    /// <summary>A pen point's pressure for the ink: the sensitivity curve, plus tilt (see <see cref="PenDynamics"/>).</summary>
    float InkPressure(StylusPoint sp, StylusPointDescription d)
    {
        double tilt = _penTilt ? TiltOf(sp, d) : 0;
        if (_tool == BoardTool.Highlighter) return _penTilt ? PenDynamics.HighlighterPoint(tilt) : 0.5f;
        return PenDynamics.PenPoint(sp.PressureFactor, _s.PressureSensitivity, tilt, _penPressure, _penTilt);
    }

    void OnStylusDown(object sender, StylusDownEventArgs e)
    {
        if (!IsPen(e.StylusDevice) || InEditor(e.OriginalSource)) return;
        e.Handled = true;
        NotePen();
        if (_owner is not null && _owner != "p") CancelGesture();
        e.StylusDevice.Capture(this);
        var pts = e.GetStylusPoints(this);
        var desc = pts.Description;
        // Pens without a pressure sensor report 0.5 throughout: draw those at the chosen width.
        _penPressure = _s.PenPressure && desc.HasProperty(StylusPointProperties.NormalPressure);
        _penTilt = _s.PenTilt && HasTilt(desc);
        _penTiltAtDown = _penTilt && pts.Count > 0 ? TiltOf(pts[0], desc) : 0;
        float pr = pts.Count > 0 ? InkPressure(pts[0], desc) : 0.5f;
        bool eraser = e.StylusDevice.Inverted || (_s.BarrelButtonErases && BarrelDown(e.StylusDevice));
        PointerDown("p", e.GetPosition(this), pr, isPen: true, eraser: eraser);
    }

    void OnStylusMove(object sender, StylusEventArgs e)
    {
        if (!IsPen(e.StylusDevice)) return;
        NotePen();
        if (_owner != "p") return;
        e.Handled = true;
        var pts = e.GetStylusPoints(this);
        var desc = pts.Description;
        var list = new List<(Point, float)>(pts.Count);
        foreach (var sp in pts) list.Add((new Point(sp.X, sp.Y), InkPressure(sp, desc)));
        if (list.Count == 0) list.Add((e.GetPosition(this), 0.5f));
        PointerMove("p", list);
    }

    void OnStylusUp(object sender, StylusEventArgs e)
    {
        if (!IsPen(e.StylusDevice)) return;
        _lastPen = DateTime.UtcNow;
        if (_owner != "p") return;
        e.Handled = true;
        PointerUp("p");
        if (e.StylusDevice.Captured == this) e.StylusDevice.Capture(null);
    }

    // ───────── input: touch ─────────

    readonly Dictionary<int, Point> _touches = new();
    readonly HashSet<int> _ignoredTouches = new();
    int _pinchA = -1, _pinchB = -1;
    BoardViewport _pinchStartVp;
    Point _pinchStartCenter;
    double _pinchStartDist;

    void OnTouchDown(object? sender, TouchEventArgs e)
    {
        if (InEditor(e.OriginalSource)) return;
        e.Handled = true;
        int id = e.TouchDevice.Id;
        var p = e.GetTouchPoint(this).Position;
        CaptureTouch(e.TouchDevice);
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
            _pinchStartDist = Math.Max(10, (a - b).Length);
        }
    }

    void OnTouchMove(object? sender, TouchEventArgs e)
    {
        int id = e.TouchDevice.Id;
        if (!_touches.ContainsKey(id)) { if (_ignoredTouches.Contains(id)) e.Handled = true; return; }
        e.Handled = true;
        var p = e.GetTouchPoint(this).Position;
        _touches[id] = p;
        if (_pinchA >= 0 && (id == _pinchA || id == _pinchB) && _touches.ContainsKey(_pinchA) && _touches.ContainsKey(_pinchB))
        {
            var a = _touches[_pinchA];
            var b = _touches[_pinchB];
            var c = new Point((a.X + b.X) / 2, (a.Y + b.Y) / 2);
            double d = Math.Max(10, (a - b).Length);
            var vp = _pinchStartVp;
            var (wx, wy) = vp.ToWorld(_pinchStartCenter.X, _pinchStartCenter.Y);
            vp.Scale = Math.Clamp(vp.Scale * d / _pinchStartDist, BoardViewport.MinScale, BoardViewport.MaxScale);
            vp.OffsetX = c.X - wx * vp.Scale;
            vp.OffsetY = c.Y - wy * vp.Scale;
            _vp = vp;
            ApplyView();
            return;
        }
        if (_owner == "t" + id) PointerMove(_owner, new[] { (p, 0.5f) });
    }

    void OnTouchUp(object? sender, TouchEventArgs e)
    {
        int id = e.TouchDevice.Id;
        if (_touches.ContainsKey(id) || _ignoredTouches.Contains(id)) e.Handled = true;
        ReleaseTouchCapture(e.TouchDevice);
        EndTouch(id);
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

    // ───────── input: mouse ─────────

    bool _spaceDown;
    Point? _hover;

    void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.StylusDevice is not null || InEditor(e.OriginalSource)) return;
        var p = e.GetPosition(this);
        Focus();
        if (e.ChangedButton == MouseButton.Middle || (e.ChangedButton == MouseButton.Left && (_spaceDown || _tool == BoardTool.Hand)))
        {
            e.Handled = true;
            CaptureMouse();
            BeginPan("m", p);
            return;
        }
        if (e.ChangedButton == MouseButton.Right) { e.Handled = true; EndEdit(); ContextMenuRequested?.Invoke(p); return; }
        if (e.ChangedButton != MouseButton.Left) return;
        e.Handled = true;
        CaptureMouse();
        PointerDown("m", p, 0.5f, isPen: false, eraser: false);
    }

    /// <summary>Right-click (or press and hold) on the board: the window shows a menu at this point.</summary>
    public event Action<Point>? ContextMenuRequested;

    void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (e.StylusDevice is not null) return;
        var p = e.GetPosition(this);
        _lastMouse = p;
        if (_owner == "m") { e.Handled = true; PointerMove("m", new[] { (p, 0.5f) }); }
        else if (_tool == BoardTool.Eraser) { _hover = p; _overlay.InvalidateVisual(); }
    }

    Point? _lastMouse;

    void OnMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.StylusDevice is not null) return;
        if (_owner != "m")
        {
            // A press that started nothing (a tap with the text tool, a locked layer) lets go of the mouse.
            if (_owner is null && IsMouseCaptured && e.ChangedButton == MouseButton.Left && _editing is null) ReleaseMouseCapture();
            return;
        }
        e.Handled = true;
        PointerUp("m");
        if (IsMouseCaptured) ReleaseMouseCapture();
    }

    void OnWheel(object sender, MouseWheelEventArgs e)
    {
        if (InEditor(e.OriginalSource) && (Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
        e.Handled = true;
        var p = e.GetPosition(this);
        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0) _vp.ZoomAt(Math.Pow(1.0015, e.Delta), p.X, p.Y);
        else if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0) _vp.Pan(e.Delta * 0.8, 0);
        else _vp.Pan(0, e.Delta * 0.8);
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
            : _tool is BoardTool.Pen or BoardTool.Highlighter or BoardTool.Shape ? Cursors.Pen
            : _tool is BoardTool.Text ? Cursors.IBeam
            : _tool is BoardTool.Eraser ? Cursors.None
            : Cursors.Arrow;
    }

    // ───────── gestures ─────────

    enum Gesture { None, Draw, Erase, Lasso, Move, Resize, Pan }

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
        bool doubleTap = (now - _lastTapTime).TotalMilliseconds < 420 && (p - _lastTapPos).Length < 24;
        _lastTapTime = now;
        _lastTapPos = p;
        var w = ToWorld(p);

        if (eraser || _tool == BoardTool.Eraser) { BeginErase(p); return; }
        switch (_tool)
        {
            case BoardTool.Hand: _g = Gesture.Pan; return;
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
                if (hit is { Editor: not null }) { Select(Array.Empty<Stroke>(), new[] { hit }); BeginEdit(hit, isNew: false); return; }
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
                if ((p - _holdAnchor).Length > 5) { _holdAnchor = p; if (_s.HoldToSnap && _tool != BoardTool.Shape) { _holdTimer.Stop(); _holdTimer.Start(); } }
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
                var delta = w - _moveStartWorld - _moveTotal;
                if (delta.Length > 0) { Translate(_selStrokes, _selItems, delta); _moveTotal += delta; }
                _overlay.InvalidateVisual();
                SelectionChanged?.Invoke();
                break;
            }
            case Gesture.Resize:
                ResizeTo(ToWorld(p));
                break;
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
        }
        if (_tool != BoardTool.Eraser) _hover = null;
        _overlay.InvalidateVisual();
    }

    /// <summary>Drops a gesture without keeping it (a second finger arrived, or the pen took over).</summary>
    void CancelGesture()
    {
        _holdTimer.Stop();
        switch (_g)
        {
            case Gesture.Draw when _stroke is not null: Strokes.Remove(_stroke); _stroke = null; break;
            case Gesture.Erase: EndErase(); break;
            case Gesture.Move: EndMove(); break;
            case Gesture.Resize: EndResize(); break;
            case Gesture.Lasso: _lasso.Clear(); break;
        }
        if (_owner == "m" && IsMouseCaptured) ReleaseMouseCapture();
        _g = Gesture.None;
        _owner = null;
        _overlay.InvalidateVisual();
    }

    // ───────── drawing ─────────

    void BeginDraw(Point w, float pressure, bool isPen)
    {
        bool hl = _tool == BoardTool.Highlighter;
        double width = (hl ? _s.HighlighterWidth : _s.PenWidth) / _vp.Scale;
        var color = hl ? Theme.Parse(_s.HighlighterColor, Colors.Yellow) : Resolve(_s.PenColor);
        // Pencil shading: a pen stroke started with the pen laid over is drawn lighter.
        if (isPen && !hl && _penTilt) color.A = (byte)Math.Round(color.A * PenDynamics.ShadeOpacity(_penTiltAtDown));
        // Mouse and touch have no pressure: their lines keep the chosen width. A pen's points carry its pressure
        // (through the sensitivity curve) and tilt; the highlighter only responds to tilt.
        bool usePressure = isPen && (hl ? _penTilt : _penPressure || _penTilt);
        var da = new DrawingAttributes
        {
            Color = color,
            Width = width,
            Height = width,
            // Smoothing is switched on when the stroke ends (redrawing a smoothed stroke on every point is slow).
            FitToCurve = false,
            IgnorePressure = !usePressure,
            IsHighlighter = hl,
            StylusTip = hl ? StylusTip.Rectangle : StylusTip.Ellipse,
        };
        if (hl) da.Height = width;
        var spc = new StylusPointCollection { Pt(w, pressure) };
        _stroke = new Stroke(spc) { DrawingAttributes = da };
        InkLayer.Set(_stroke, ActiveLayer.Id);
        Strokes.Add(_stroke);
        _rough.Clear();
        _rough.Add((w.X, w.Y));
        _snapped = false;
        _holdAnchor = _down;
        _g = Gesture.Draw;
        if (_s.HoldToSnap && _tool != BoardTool.Shape) { _holdTimer.Stop(); _holdTimer.Start(); }
    }

    static StylusPoint Pt(Point w, float pressure)
    {
        double x = double.IsFinite(w.X) ? w.X : 0, y = double.IsFinite(w.Y) ? w.Y : 0;
        return new StylusPoint(x, y, Math.Clamp(float.IsFinite(pressure) ? pressure : 0.5f, 0.05f, 1f));
    }

    /// <summary>Adds a batch of points in one go (one redraw per batch, not per point).</summary>
    void AddPoints(IReadOnlyList<(Point p, float pressure)> pts)
    {
        if (_stroke is null) return;
        var last = _stroke.StylusPoints[^1];
        double lx = last.X, ly = last.Y, min = 0.25 / _vp.Scale;
        var batch = new StylusPointCollection(pts.Count);
        foreach (var (sp, pr) in pts)
        {
            var w = ToWorld(sp);
            if (Math.Abs(lx - w.X) < min && Math.Abs(ly - w.Y) < min) continue;
            batch.Add(Pt(w, pr));
            _rough.Add((w.X, w.Y));
            lx = w.X; ly = w.Y;
        }
        if (batch.Count > 0) _stroke.StylusPoints.Add(batch);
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
        if (stroke.StylusPoints.Count > 0) pressure = (float)stroke.StylusPoints.Average(sp => sp.PressureFactor);
        var pts = ShapeRecognizer.Densify(shape.Outline, Math.Max(2, 6 / _vp.Scale));
        var spc = new StylusPointCollection(pts.Count);
        foreach (var (x, y) in pts) spc.Add(Pt(new Point(x, y), pressure));
        stroke.StylusPoints = spc;
        stroke.DrawingAttributes.FitToCurve = false;
        return true;
    }

    void EndDraw()
    {
        var s = _stroke;
        _stroke = null;
        if (s is null) return;
        if (_order.ContainsKey(s)) UpdateStroke(s);
        if (_tool == BoardTool.Shape && !_snapped && !TrySnap(s) && _rough.Count > 3) _win.Toast("Draw a line, arrow, box, circle, triangle or diamond");
        // "Snap shapes when I lift": a pen stroke that looks like a shape becomes one as soon as it's finished.
        else if (_tool == BoardTool.Pen && !_snapped && _s.SnapOnLift && TrySnap(s)) _snapped = true;
        else if (_tool == BoardTool.Pen && !_snapped && s.StylusPoints.Count > 2) s.DrawingAttributes.FitToCurve = true;
        var strokes = Strokes;
        Undo.Push(() => strokes.Remove(s), () => { if (!strokes.Contains(s)) strokes.Add(s); });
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
        var path = a == b ? new[] { a } : new[] { a, b };
        var shape = new EllipseStylusShape(d, d);
        var hit = Strokes.HitTest(path, shape).Where(Editable).ToList();
        if (hit.Count == 0) return;
        foreach (var s in hit)
        {
            if (!_s.EraserPartial)
            {
                Strokes.Remove(s);
                RecordErase(s, null);
                continue;
            }
            var rest = s.GetEraseResult(path, shape);
            // The pieces stay on the stroke's layer.
            var layer = LayerId(s);
            foreach (var piece in rest) InkLayer.Set(piece, layer);
            if (rest.Count == 0) Strokes.Remove(s);
            else Strokes.Replace(s, rest);
            RecordErase(s, rest);
        }
    }

    void RecordErase(Stroke removed, StrokeCollection? added)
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
        var r = _selStrokes.Count > 0 ? _selStrokes.GetBounds() : Rect.Empty;
        foreach (var it in _selItems) r.Union(it.Bounds);
        return r;
    }

    /// <summary>The selection's box on screen (for the floating action bar), or null.</summary>
    public Rect? SelectionScreenRect => HasSelection && _g != Gesture.Lasso ? ToScreen(SelectionBounds()) : null;

    public void Select(IEnumerable<Stroke> strokes, IEnumerable<BoardItem> items)
    {
        _selStrokes.Clear();
        var onBoard = new HashSet<Stroke>(Strokes);
        var seen = new HashSet<Stroke>();
        foreach (var s in strokes) if (onBoard.Contains(s) && seen.Add(s)) _selStrokes.Add(s);
        _selItems.Clear();
        _selItems.AddRange(items.Where(Items.Contains));
        _overlay.InvalidateVisual();
        SelectionChanged?.Invoke();
    }

    public void ClearSelection()
    {
        if (!HasSelection) return;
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
            var onBoard = new HashSet<Stroke>(Strokes);
            foreach (var s in _selStrokes.ToList()) if (!onBoard.Contains(s)) { _selStrokes.Remove(s); changed = true; }
        }
        changed |= _selItems.RemoveAll(i => !Items.Contains(i)) > 0;
        if (changed) Refresh();
    }

    public void SelectAll()
    {
        Tool = BoardTool.Select;
        Select(Strokes.Where(Editable).ToList(), Items.Where(Editable).ToList());
    }

    BoardItem? HitItem(Point w)
    {
        double tol = Math.Max(4, 14 / _vp.Scale);
        // Notes and shapes first (a connector's line runs under them), then connectors near the finger.
        for (int i = Items.Count - 1; i >= 0; i--) if (!Items[i].IsConnector && Editable(Items[i]) && Items[i].Hit(w, tol)) return Items[i];
        for (int i = Items.Count - 1; i >= 0; i--) if (Items[i].IsConnector && Editable(Items[i]) && Items[i].Hit(w, tol)) return Items[i];
        return null;
    }

    /// <summary>The resize handle sits at the selection's bottom-right corner (a 56 px touch target around it).</summary>
    bool OnHandle(Point screen) => SelectionScreenRect is { } r && (screen - r.BottomRight).Length < 28;

    void SelectDown(Point p, Point w, bool doubleTap)
    {
        if (HasSelection && OnHandle(p))
        {
            _g = Gesture.Resize;
            _resizeStart = SelectionBounds();
            _resizeScale = 1;
            _itemStart = _selItems.Where(i => !i.IsConnector).Select(i => { var d = i.Data.Clone(false); d.H = i.Bounds.Height; return (i, d); }).ToList();
            return;
        }
        var selRect = SelectionScreenRect;
        if (selRect is { } sr)
        {
            sr.Inflate(8, 8);
            if (sr.Contains(p))
            {
                if (doubleTap && _selItems.Count == 1 && _selStrokes.Count == 0 && _selItems[0].Editor is not null) { _g = Gesture.None; _owner = null; BeginEdit(_selItems[0], false); return; }
                StartMove(w);
                return;
            }
        }
        var item = HitItem(w);
        var strokeHits = Strokes.HitTest(w, Math.Max(4, 14 / _vp.Scale)).Where(Editable).ToList();
        // Ink is drawn above items, so a stroke under the finger wins.
        if (strokeHits.Count > 0)
        {
            Select(new[] { strokeHits[^1] }, Array.Empty<BoardItem>());
            StartMove(w);
            return;
        }
        if (item is not null)
        {
            Select(Array.Empty<Stroke>(), new[] { item });
            if (doubleTap && item.Editor is not null) { _g = Gesture.None; _owner = null; BeginEdit(item, false); return; }
            if (doubleTap && item.Data.Kind == BoardItemKind.Link && item.Data.Url is { } link) { _g = Gesture.None; _owner = null; LinkOpenRequested?.Invoke(link); return; }
            StartMove(w);
            return;
        }
        ClearSelection();
        _g = Gesture.Lasso;
        _lasso.Clear();
        _lasso.Add(w);
    }

    void EndLasso()
    {
        var pts = _lasso.ToList();
        _lasso.Clear();
        if (pts.Count < 3) return;
        var poly = new StreamGeometry();
        using (var ctx = poly.Open())
        {
            ctx.BeginFigure(pts[0], true, true);
            ctx.PolyLineTo(pts.Skip(1).ToList(), true, false);
        }
        poly.Freeze();
        var strokes = Strokes.HitTest(pts, 60).Where(Editable);
        var items = Items.Where(Editable).Where(i => { var b = i.Bounds; return poly.FillContains(new Point(b.X + b.Width / 2, b.Y + b.Height / 2)); });
        Select(strokes.ToList(), items.ToList());
    }

    void StartMove(Point w)
    {
        _g = Gesture.Move;
        _moveStartWorld = w;
        _moveTotal = new Vector();
    }

    static void Translate(StrokeCollection strokes, IEnumerable<BoardItem> items, Vector d)
    {
        var m = Matrix.Identity;
        m.Translate(d.X, d.Y);
        foreach (var s in strokes) s.Transform(m, false);
        // Connectors aren't moved: they follow the items they join.
        foreach (var it in items) { if (it.IsConnector) continue; it.Data.X += d.X; it.Data.Y += d.Y; it.Apply(); }
    }

    void EndMove()
    {
        var total = _moveTotal;
        _moveTotal = new Vector();
        if (total.Length < 0.01) return;
        var strokes = new StrokeCollection(_selStrokes);
        var items = _selItems.ToList();
        Undo.Push(() => { Translate(strokes, items, -total); Refresh(); }, () => { Translate(strokes, items, total); Refresh(); });
    }

    /// <summary>One sticky note or text box changes width and height freely; anything else scales evenly from the top-left corner.</summary>
    bool FreeResize => _selStrokes.Count == 0 && _selItems.Count == 1 && _selItems[0].Data.Kind is BoardItemKind.Sticky or BoardItemKind.Text or BoardItemKind.Shape;

    void ResizeTo(Point w)
    {
        var a = _resizeStart.TopLeft;
        if (FreeResize)
        {
            var it = _selItems[0];
            it.Data.W = Math.Max(60, w.X - a.X);
            if (it.Data.Kind is BoardItemKind.Sticky or BoardItemKind.Shape) it.Data.H = Math.Max(it.Data.Kind == BoardItemKind.Shape ? 30 : 60, w.Y - a.Y);
            it.Apply();
        }
        else
        {
            double sx = (w.X - a.X) / Math.Max(1, _resizeStart.Width), sy = (w.Y - a.Y) / Math.Max(1, _resizeStart.Height);
            double s = Math.Clamp(Math.Max(sx, sy), 0.05, 50);
            if (Math.Max(_resizeStart.Width, _resizeStart.Height) * s < 8) return;
            var m = Matrix.Identity;
            m.ScaleAt(s / _resizeScale, s / _resizeScale, a.X, a.Y);
            foreach (var st in _selStrokes) st.Transform(m, false);
            foreach (var (it, before) in _itemStart)
            {
                it.Data.X = a.X + (before.X - a.X) * s;
                it.Data.Y = a.Y + (before.Y - a.Y) * s;
                it.Data.W = before.W * s;
                it.Data.H = before.H * s;
                if (it.Data.Kind is not BoardItemKind.Image and not BoardItemKind.Link) it.Data.FontSize = Math.Clamp(before.FontSize * s, 1, 2000);
                it.Apply();
            }
            _resizeScale = s;
        }
        _overlay.InvalidateVisual();
        SelectionChanged?.Invoke();
    }

    void EndResize()
    {
        var a = _resizeStart.TopLeft;
        double sc = _resizeScale;
        var strokes = new StrokeCollection(_selStrokes);
        var before = _itemStart;
        var after = _itemStart.Select(x => (x.item, before: x.item.Data.Clone(false))).ToList();
        _itemStart = new();
        _resizeScale = 1;
        bool itemsChanged = before.Any(b => b.before.X != b.item.Data.X || b.before.Y != b.item.Data.Y || b.before.W != b.item.Data.W || b.before.H != b.item.Data.H);
        if (Math.Abs(sc - 1) < 1e-6 && !itemsChanged) return;
        static void Restore(List<(BoardItem item, BoardItemData before)> states)
        {
            foreach (var (it, d) in states) { it.Data.X = d.X; it.Data.Y = d.Y; it.Data.W = d.W; it.Data.H = d.H; it.Data.FontSize = d.FontSize; it.Apply(); }
        }
        void ScaleInk(double f)
        {
            if (Math.Abs(f - 1) < 1e-9) return;
            var m = Matrix.Identity;
            m.ScaleAt(f, f, a.X, a.Y);
            foreach (var st in strokes) st.Transform(m, false);
        }
        Undo.Push(() => { ScaleInk(1 / sc); Restore(before); Refresh(); }, () => { ScaleInk(sc); Restore(after); Refresh(); });
    }

    void Refresh()
    {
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
        if (!it.IsConnector) UpdateConnectorsOf(it);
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
        if (a is null || b is null) { c.SetRoute(Array.Empty<Point>()); return; }
        var pts = ConnectorGeometry.Route(Br2(a.Bounds), OutlineOf(a), Br2(b.Bounds), OutlineOf(b), c.Data.Route);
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
            Color = Theme.ToHex(Resolve(_s.PenColor == "auto" ? "#FF8E8E93" : _s.PenColor)), LineWidth = Math.Max(1, 3 / _vp.Scale), FontSize = 18 / _vp.Scale,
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
        if (sr.Right > ActualWidth || sr.Left < 0 || sr.Bottom > ActualHeight || sr.Top < 0) CenterOn(new Point(d.X + d.W / 2, d.Y + d.H / 2));
    }

    /// <summary>Changes the selected connectors (route, arrows, label) as one undo step.</summary>
    public void ChangeConnectors(Action<BoardItemData> change)
    {
        var conns = _selItems.Where(i => i.IsConnector).ToList();
        if (conns.Count == 0) return;
        var before = conns.Select(c => c.Data.Clone(false)).ToList();
        foreach (var c in conns) change(c.Data);
        var after = conns.Select(c => c.Data.Clone(false)).ToList();
        void Set(List<BoardItemData> state)
        {
            for (int i = 0; i < conns.Count; i++)
            {
                var d = conns[i].Data;
                d.Route = state[i].Route; d.ArrowEnd = state[i].ArrowEnd; d.ArrowStart = state[i].ArrowStart; d.Text = state[i].Text; d.LineWidth = state[i].LineWidth;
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
        var c = ToWorld(new Point(ActualWidth / 2, ActualHeight / 2));
        double w = (shape == BoardShape.Diamond ? 240 : 220) / _vp.Scale, h = (shape == BoardShape.Diamond ? 150 : 110) / _vp.Scale;
        var accent = Theme.AccentBrush.Color;
        var d = new BoardItemData
        {
            Kind = BoardItemKind.Shape, Shape = shape, X = c.X - w / 2, Y = c.Y - h / 2, W = w, H = h, FontSize = 22 / _vp.Scale, LineWidth = 2.5 / _vp.Scale,
            Color = Theme.ToHex(Color.FromArgb(0x30, accent.R, accent.G, accent.B)), Stroke = Theme.ToHex(Color.FromArgb(0xFF, accent.R, accent.G, accent.B)),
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
        var content = BoardTemplates.Build(t, DateTime.Today);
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
        var center = ToWorld(new Point(ActualWidth / 2, ActualHeight / 2));
        // On a board that already has things, the template goes to the right of them.
        var existing = ContentBounds();
        double ox = center.X - b.CenterX, oy = center.Y - b.CenterY;
        if (!existing.IsEmpty) { ox = existing.Right + 200 - b.X; oy = existing.Y - b.Y; }
        var datas = BoardItemsCopy.CloneWithNewIds(content.Items, ox, oy);
        var auto = Theme.ToHex(Resolve("auto"));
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
        var r = items.Where(i => !i.IsConnector).Select(i => i.Bounds).Aggregate(Rect.Empty, (a, x) => { a.Union(x); return a; });
        if (!r.IsEmpty) { _vp = BoardViewport.Fit(r.X, r.Y, r.Width, r.Height, ActualWidth, ActualHeight, 60, 2); ApplyView(); }
    }

    BoardItem? _editing;
    bool _editingIsNew;
    string _editBefore = "";

    void CreateTextItem(Point w, bool sticky)
    {
        var d = sticky
            ? new BoardItemData { Kind = BoardItemKind.Sticky, X = w.X - 110, Y = w.Y - 110, W = 220, H = 220, Color = _s.StickyColor, FontSize = 20 }
            : new BoardItemData { Kind = BoardItemKind.Text, X = w.X, Y = w.Y - 20, W = 360, H = 44, Color = _s.PenColor == "auto" ? Theme.ToHex(Resolve("auto")) : _s.PenColor, FontSize = 24 };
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
        _editing = item;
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
        if (commitOnly) { if (item.Editor is { } ed) item.Data.Text = ed.Text; return; }
        _editing = null;
        item.EndEdit();
        if (Keyboard.FocusedElement is DependencyObject f && item.Editor is { } box && IsInside(f, box)) Focus();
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
        if (before != after)
            Undo.Push(() => { item.Data.Text = before; item.Apply(); Refresh(); }, () => { item.Data.Text = after; item.Apply(); Refresh(); });
        Refresh();
    }

    /// <summary>Adds a picture (file bytes) centred at a world point, at most 640 px wide on screen.</summary>
    public void InsertImage(byte[] bytes, string ext, Point? world = null)
    {
        if (!CheckActiveLayer()) return;
        var bmp = BoardStore.Decode(bytes, 0);
        if (bmp is null || bmp.PixelWidth < 1) { _win.Toast("That picture couldn't be opened"); return; }
        var at = world ?? ToWorld(new Point(ActualWidth / 2, ActualHeight / 2));
        double w = bmp.Width, h = bmp.Height;
        double max = Math.Min(640, Math.Max(200, ActualWidth * 0.6)) / _vp.Scale;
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

    public void InsertImageFile(string path, Point? world = null)
    {
        try { InsertImage(File.ReadAllBytes(path), Path.GetExtension(path), world); }
        catch (Exception ex) { _win.Toast("Couldn't open the picture: " + ex.Message); }
    }

    public static bool IsImageFile(string path) => Path.GetExtension(path).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".gif" or ".bmp" or ".tif" or ".tiff" or ".webp";

    public static bool IsPdfFile(string path) => Path.GetExtension(path).Equals(".pdf", StringComparison.OrdinalIgnoreCase);

    /// <summary>A PDF was dropped or pasted: the window asks which pages and inserts them here.</summary>
    public event Action<string, Point>? PdfDropped;
    /// <summary>A web address was dropped or pasted: the window makes a link card here.</summary>
    public event Action<string, Point>? UrlDropped;
    /// <summary>A link card was double-tapped (or "Open" pressed): the window opens it.</summary>
    public event Action<string>? LinkOpenRequested;

    void OnDrop(object sender, DragEventArgs e)
    {
        var w = ToWorld(e.GetPosition(this));
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
        {
            foreach (var f in files.Where(IsImageFile)) { InsertImageFile(f, w); w.Offset(30 / _vp.Scale, 30 / _vp.Scale); }
            if (files.FirstOrDefault(IsPdfFile) is { } pdf) PdfDropped?.Invoke(pdf, w);
            return;
        }
        // A link dragged from a browser's address bar or page.
        try
        {
            if (e.Data.GetData(DataFormats.UnicodeText) is string text && WebSnippet.NormalizeUrl(text.Trim()) is { } url && text.Trim().Contains('.')) UrlDropped?.Invoke(url, w);
        }
        catch (Exception ex) { Log.Warn("Whiteboard drop: " + ex.Message); }
    }

    /// <summary>
    /// Adds several pictures (PDF pages) in a grid centred on <paramref name="at"/>, each about a screen-third wide,
    /// as one undo step.
    /// </summary>
    public void InsertPictures(IReadOnlyList<(byte[] Png, BitmapSource Bitmap)> pngs, Point? at = null, int perRow = 4)
    {
        if (pngs.Count == 0 || !CheckActiveLayer()) return;
        EndEdit();
        var center = at ?? ToWorld(new Point(ActualWidth / 2, ActualHeight / 2));
        double w = Math.Max(240, ActualWidth / Math.Min(perRow, Math.Max(1, pngs.Count)) * 0.8) / _vp.Scale, gap = 30 / _vp.Scale;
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
        var r = items.Select(i => i.Bounds).Aggregate(Rect.Empty, (a, b) => { a.Union(b); return a; });
        if (!r.IsEmpty && (ToScreen(r).Width > ActualWidth || ToScreen(r).Height > ActualHeight)) { _vp = BoardViewport.Fit(r.X, r.Y, r.Width, r.Height, ActualWidth, ActualHeight, 60, 2); ApplyView(); }
    }

    /// <summary>Adds a link card (a web page's title, address and, if there is one, a picture of it).</summary>
    public void InsertLink(string url, string? title, byte[]? png, Point? at = null)
    {
        if (!CheckActiveLayer()) return;
        EndEdit();
        var c = at ?? ToWorld(new Point(ActualWidth / 2, ActualHeight / 2));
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
        if (!HasSelection) return;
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
            foreach (var it in items) b.Union(it.Bounds);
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
    static List<BoardItem> CloneItems(IReadOnlyList<BoardItem> items)
    {
        var nodes = items.Where(i => !i.IsConnector).ToList();
        var datas = BoardItemsCopy.CloneWithNewIds(nodes.Select(i => i.Data).Concat(items.Where(i => i.IsConnector).Select(i => i.Data)));
        var result = new List<BoardItem>();
        for (int i = 0; i < datas.Count; i++)
        {
            var src = i < nodes.Count ? nodes[i] : null;
            result.Add(new BoardItem(datas[i], src?.ImageBytes, src?.Bitmap) { LightBoard = items.Count > 0 && items[0].LightBoard });
        }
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
        PlaceCopies(_selStrokes.Clone(), CloneItems(WithInnerConnectors(_selItems)), null);
    }

    // The in-app clipboard (strokes and items keep full detail); a token on the Windows clipboard says it's still ours.
    static StrokeCollection? _clipStrokes;
    static List<BoardItem>? _clipItems;
    static string _clipToken = "";
    const string ClipFormat = "ArctoliteWhiteboard";

    /// <summary>Copies the selection here and, as a picture, to the Windows clipboard.</summary>
    public void CopySelection(bool cut = false)
    {
        if (!HasSelection) return;
        EndEdit();
        _clipStrokes = _selStrokes.Clone();
        _clipItems = WithInnerConnectors(_selItems).Select(i => CloneItem(i, false)).ToList();
        _clipToken = Guid.NewGuid().ToString("N");
        try
        {
            var data = new DataObject();
            data.SetData(ClipFormat, _clipToken);
            var b = SelectionBounds();
            b.Inflate(12, 12);
            if (BoardRenderer.Render(b, 2, Colors.White, _clipItems, _clipStrokes, true, Doc.Layers) is { } bmp) data.SetImage(bmp);
            Clipboard.SetDataObject(data, true);
        }
        catch (Exception ex) { Log.Warn("Whiteboard copy: " + ex.Message); }
        if (cut) DeleteSelection();
        else _win.Toast("Copied");
    }

    /// <summary>Pastes what was copied here, else a picture, picture files or text from the Windows clipboard.</summary>
    public void Paste()
    {
        EndEdit();
        Point? at = _lastMouse is { } m && new Rect(RenderSize).Contains(m) ? ToWorld(m) : ToWorld(new Point(ActualWidth / 2, ActualHeight / 2));
        try
        {
            if (!CheckActiveLayer()) return;
            if (Clipboard.ContainsData(ClipFormat) && Clipboard.GetData(ClipFormat) as string == _clipToken && _clipStrokes is not null && _clipItems is not null)
            {
                // Pasted things go on the active layer.
                var strokes = _clipStrokes.Clone();
                foreach (var s in strokes) InkLayer.Set(s, ActiveLayer.Id);
                var items = CloneItems(_clipItems);
                foreach (var it in items) it.Data.Layer = ActiveLayer.Id;
                PlaceCopies(strokes, items, at);
                return;
            }
            if (Clipboard.ContainsFileDropList())
            {
                var all = Clipboard.GetFileDropList().Cast<string>().ToList();
                var files = all.Where(IsImageFile).ToList();
                foreach (var f in files) InsertImageFile(f, at);
                if (all.FirstOrDefault(IsPdfFile) is { } pdf && at is { } pdfAt) { PdfDropped?.Invoke(pdf, pdfAt); return; }
                if (files.Count > 0) return;
            }
            if (Clipboard.ContainsImage() && Clipboard.GetImage() is { } img)
            {
                InsertImage(BoardStore.EncodePng(img), ".png", at);
                return;
            }
            if (Clipboard.ContainsText() && Clipboard.GetText() is { Length: > 0 } text)
            {
                // A copied web address becomes a link card.
                var trimmed = text.Trim();
                if (trimmed.StartsWith("http", StringComparison.OrdinalIgnoreCase) && WebSnippet.NormalizeUrl(trimmed) is { } url && at is { } urlAt) { UrlDropped?.Invoke(url, urlAt); return; }
                var d = new BoardItemData { Kind = BoardItemKind.Text, X = at.Value.X, Y = at.Value.Y, W = 420 / _vp.Scale, H = 44, Text = text, FontSize = 22 / _vp.Scale, Color = Theme.ToHex(Resolve(_s.PenColor)) };
                var item = new BoardItem(d);
                PlaceCopies(new StrokeCollection(), new[] { item }, null);
                return;
            }
        }
        catch (Exception ex) { Log.Warn("Whiteboard paste: " + ex.Message); }
        _win.Toast("Nothing to paste");
    }

    bool _recognizing;

    /// <summary>
    /// Handwriting to text: the selected ink is recognised (Windows' offline recogniser) and replaced by a text box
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
        var color = strokes.GroupBy(s => Color.FromRgb(s.DrawingAttributes.Color.R, s.DrawingAttributes.Color.G, s.DrawingAttributes.Color.B))
            .OrderByDescending(g => g.Count()).First().Key;
        var d = new BoardItemData
        {
            Kind = BoardItemKind.Text, X = b.X, Y = b.Y, W = Math.Max(b.Width * 1.15, 120 / _vp.Scale), H = b.Height, Text = text,
            FontSize = InkText.FontSizeFor(b.Height, lines), Color = Theme.ToHex(color), Layer = LayerId(strokes[0]),
        };
        var item = new BoardItem(d);
        void Do() { all.Remove(new StrokeCollection(strokes.Where(all.Contains))); if (!Items.Contains(item)) AddItem(item, -1); }
        void UndoIt() { RemoveItem(item); foreach (var s in strokes) if (!all.Contains(s)) all.Add(s); }
        Do();
        Undo.Push(() => { UndoIt(); Select(strokes, Array.Empty<BoardItem>()); }, () => { Do(); Select(Array.Empty<Stroke>(), new[] { item }); });
        Tool = BoardTool.Select;
        Select(Array.Empty<Stroke>(), new[] { item });
        _win.Toast("Converted to text: double-tap it to fix a word", "Undo", () => Undo.Undo());
    }

    /// <summary>Recolours the selected ink, notes and text (with undo). False when nothing is selected.</summary>
    public bool RecolorSelection(Color c)
    {
        if (!HasSelection) return false;
        var strokes = _selStrokes.ToList();
        var oldStroke = strokes.Select(s => s.DrawingAttributes.Color).ToList();
        var items = _selItems.Where(i => i.Data.Kind is not BoardItemKind.Image and not BoardItemKind.Link).ToList();
        var oldItems = items.Select(i => (i.Data.Color, i.Data.Stroke)).ToList();
        var hex = Theme.ToHex(c);
        // A shape takes a see-through tint of the colour with a solid outline (sticky colours are already light).
        var tint = Theme.ToHex(c.A < 0xFF || c == Colors.White ? c : Color.FromArgb(0x30, c.R, c.G, c.B));
        void Set(bool redo)
        {
            for (int i = 0; i < strokes.Count; i++) strokes[i].DrawingAttributes.Color = redo ? c : oldStroke[i];
            for (int i = 0; i < items.Count; i++)
            {
                var d = items[i].Data;
                bool shape = d.Kind == BoardItemKind.Shape;
                d.Color = redo ? (shape ? tint : hex) : oldItems[i].Color;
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
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var mods = Keyboard.Modifiers;
        bool ctrl = (mods & ModifierKeys.Control) != 0, shift = (mods & ModifierKeys.Shift) != 0;
        bool typing = Keyboard.FocusedElement is TextBox;
        if (_editing is not null)
        {
            if (key == Key.Escape) { EndEdit(); return true; }
            return false;
        }
        if (typing) return false;
        if (ctrl)
        {
            switch (key)
            {
                case Key.Z when shift: Undo.Redo(); return true;
                case Key.Z: Undo.Undo(); return true;
                case Key.Y: Undo.Redo(); return true;
                case Key.C: CopySelection(); return true;
                case Key.X: CopySelection(cut: true); return true;
                case Key.V: Paste(); return true;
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
            case Key.Space: if (!e.IsRepeat) SetSpace(true); return true;
            case Key.Delete or Key.Back: DeleteSelection(); return true;
            case Key.Escape when HasSelection: ClearSelection(); return true;
            case Key.V: Tool = BoardTool.Select; return true;
            case Key.P: Tool = BoardTool.Pen; return true;
            case Key.H: Tool = BoardTool.Highlighter; return true;
            case Key.E: Tool = BoardTool.Eraser; return true;
            case Key.S: Tool = BoardTool.Shape; return true;
            case Key.T: Tool = BoardTool.Text; return true;
            case Key.N: Tool = BoardTool.Sticky; return true;
            case Key.Left or Key.Right or Key.Up or Key.Down when HasSelection:
            {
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

        protected override void OnRender(DrawingContext dc)
        {
            var size = new Rect(RenderSize);
            dc.DrawRectangle(new SolidColorBrush(_c.BoardColor), null, size);
            var bg = _c.Doc.Background;
            if (bg == BoardBackground.Plain || size.Width < 1 || size.Height < 1) return;
            var vp = _c.Viewport;
            double t = 32 * vp.Scale;
            while (t < 18) t *= 2;
            while (t > 96) t /= 2;
            var ink = _c.P.IsLight ? Color.FromArgb(0x30, 0, 0, 0) : Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF);
            var brushInk = new SolidColorBrush(ink);
            var tile = new DrawingGroup();
            using (var g = tile.Open())
            {
                g.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, t, t));
                var pen = new Pen(brushInk, 1);
                switch (bg)
                {
                    case BoardBackground.Dots: g.DrawEllipse(brushInk, null, new Point(0.5 * t, 0.5 * t), 1.6, 1.6); break;
                    case BoardBackground.Grid:
                        g.DrawLine(pen, new Point(0, 0.5), new Point(t, 0.5));
                        g.DrawLine(pen, new Point(0.5, 0), new Point(0.5, t));
                        break;
                    case BoardBackground.Lines: g.DrawLine(pen, new Point(0, 0.5), new Point(t, 0.5)); break;
                }
            }
            double ox = vp.OffsetX % t, oy = vp.OffsetY % t;
            if (bg == BoardBackground.Dots) { ox -= t / 2; oy -= t / 2; }
            var brush = new DrawingBrush(tile)
            {
                TileMode = TileMode.Tile, Stretch = Stretch.None, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, t, t),
                ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(ox, oy, t, t),
            };
            dc.DrawRectangle(brush, null, size);
        }
    }

    /// <summary>On-screen helpers above the board: the lasso, the selection box and handle, and the eraser circle.</summary>
    sealed class OverlayLayer : FrameworkElement
    {
        readonly BoardCanvas _c;
        public OverlayLayer(BoardCanvas c) { _c = c; IsHitTestVisible = false; }

        protected override void OnRender(DrawingContext dc)
        {
            var accent = Theme.AccentBrush;
            if (_c._g == Gesture.Lasso && _c._lasso.Count > 1)
            {
                var geo = new StreamGeometry();
                using (var ctx = geo.Open())
                {
                    ctx.BeginFigure(_c.ToScreen(_c._lasso[0]), true, false);
                    ctx.PolyLineTo(_c._lasso.Skip(1).Select(_c.ToScreen).ToList(), true, true);
                }
                dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(0x18, accent.Color.R, accent.Color.G, accent.Color.B)), new Pen(accent, 1.5) { DashStyle = DashStyles.Dash }, geo);
            }
            if (_c.SelectionScreenRect is { } r && !r.IsEmpty)
            {
                r.Inflate(6, 6);
                dc.DrawRoundedRectangle(null, new Pen(accent, 1.5) { DashStyle = DashStyles.Dash }, r, 6, 6);
                // Selected ink gets a soft highlight so you can see which strokes are in.
                foreach (var s in _c._selStrokes)
                {
                    var b = _c.ToScreen(s.GetBounds());
                    if (!b.IsEmpty) dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(0x14, accent.Color.R, accent.Color.G, accent.Color.B)), null, b);
                }
                var h = new Point(r.Right - 6, r.Bottom - 6);
                dc.DrawEllipse(Brushes.White, new Pen(accent, 2.5), h, 11, 11);
            }
            if (_c._tool == BoardTool.Eraser && _c._hover is { } p)
            {
                double rad = Math.Max(2, _c._s.EraserSize) / 2;
                dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(0x30, 0x80, 0x80, 0x80)), new Pen(_c.P.Text, 1), p, rad, rad);
            }
        }
    }
}
