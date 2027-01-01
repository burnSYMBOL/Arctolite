using System.Diagnostics;
using Arctolite.Core.Apps.Whiteboard;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;

namespace Arctolite.UI.Whiteboard;

/// <summary>
/// A layer's finished ink on screen, kept as square pictures ("tiles") of the board at the current zoom. Panning only
/// moves them; a new, moved or erased stroke redraws the tiles it touches, on other threads, and they change over all
/// at once when the last is ready. While zooming the old tiles are stretched until sharp ones are there. When nothing
/// changes, nothing is drawn.
/// <para>What is being drawn or dragged right now lies above, in <see cref="LiveInk"/>, and leaves only once the tiles
/// have it, so nothing ever flickers.</para>
/// </summary>
sealed class InkSurface : Control
{
    const int TileSize = 512;
    static readonly TaskScheduler Workers = new ConcurrentExclusiveSchedulerPair(TaskScheduler.Default, Math.Clamp(Environment.ProcessorCount / 2, 2, 6)).ConcurrentScheduler;

    /// <summary>A finished picture, shared by the tiles and by what's queued to be drawn; freed when the last lets go.</summary>
    sealed class Picture(SKImage image)
    {
        int _uses = 1;
        public readonly SKImage Image = image;
        public Picture Hold() { Interlocked.Increment(ref _uses); return this; }
        public void Free() { if (Interlocked.Decrement(ref _uses) == 0) Image.Dispose(); }
    }

    sealed class Tile
    {
        /// <summary>What's shown; null with Known set means the tile is empty.</summary>
        public Picture? Shown;
        public bool Known;
        /// <summary>The new picture waits here until every tile of the change is ready.</summary>
        public Picture? Next;
        public bool Ready;
        /// <summary>The ink changed since the picture (or the one being made) was begun.</summary>
        public bool Stale = true;
        /// <summary>Strokes added on top since then: drawn over the picture there is instead of starting over.</summary>
        public List<InkShape>? OnTop = new();
        public Job? Making;
        public void Free() { Shown?.Free(); Next?.Free(); Shown = Next = null; Making?.Cancel(); Making = null; }
    }

    sealed class Job { public volatile bool Cancelled; public void Cancel() => Cancelled = true; }

    /// <summary>The tiles of one zoom step. Scale: device pixels a world unit.</summary>
    sealed class Level(double scale)
    {
        public readonly double Scale = scale;
        public readonly Dictionary<(int X, int Y), Tile> Tiles = new();
        public void Free() { foreach (var t in Tiles.Values) t.Free(); Tiles.Clear(); }
    }

    readonly SpatialGrid<Stroke> _grid = new(512);
    readonly Dictionary<Stroke, double> _order = new();
    HashSet<Stroke>? _lifted;
    Level? _now, _before;
    BoardViewport _vp = BoardViewport.Identity;
    double _pixels = 1;
    readonly DispatcherTimer _still = new() { Interval = TimeSpan.FromMilliseconds(90) };
    readonly List<Action> _whenReady = new();

    public InkSurface()
    {
        IsHitTestVisible = false; ClipToBounds = true;
        _still.Tick += (_, _) => { _still.Stop(); Sharpen(); };
        DetachedFromVisualTree += (_, _) => { _still.Stop(); FreeTiles(); };
        SizeChanged += (_, _) => Update();
    }

    /// <summary>Tiles being made, or a sharper set still to come (for the checks: false means nothing more will happen by itself).</summary>
    public bool Busy => _still.IsEnabled || (_now?.Tiles.Values.Any(t => t.Making is not null || t.Ready) ?? false) || _whenReady.Count > 0;
    public int Count => _order.Count;
    /// <summary>How many tiles were drawn since the start, and the time it took on their threads (for the checks).</summary>
    public static long Drawn, DrawnTicks;

    // ───────── the ink ─────────

    public bool Has(Stroke s) => _order.ContainsKey(s);

    /// <summary>Adds a stroke, or files it again after it changed. Higher orders lie above lower ones.</summary>
    public void Set(Stroke s, double order)
    {
        var b = Br(s.GetBounds());
        bool had = _grid.TryGetBounds(s, out var old), last = !had && !s.Look.IsHighlighter && order >= _top;
        _top = Math.Max(_top, order);
        _grid.Set(s, b); _order[s] = order;
        if (_lifted?.Contains(s) == true) return;
        if (had) Touch(old);
        if (last) Touch(b, s.Shape); else Touch(b);
    }
    double _top = double.MinValue;

    public void Remove(Stroke s)
    {
        if (!_grid.TryGetBounds(s, out var b)) return;
        _grid.Remove(s); _order.Remove(s);
        if (_lifted?.Contains(s) != true) Touch(b);
    }

    /// <summary>Forgets every stroke.</summary>
    public void Clear() { _grid.Clear(); _order.Clear(); _lifted = null; _top = double.MinValue; FreeTiles(); RunWaiting(); InvalidateVisual(); }

    public HashSet<Stroke> Query(BoardRect area) => _grid.Query(area);

    /// <summary>
    /// Takes strokes off the tiles so they can be dragged as one; <paramref name="ready"/> runs in the moment they are off
    /// (draw them from then on), and null puts them back where they are now.
    /// </summary>
    public void Lift(HashSet<Stroke>? strokes, Action ready)
    {
        var all = strokes ?? _lifted;
        _lifted = strokes;
        if (all is not null) foreach (var s in all) if (_grid.TryGetBounds(s, out var b)) Touch(b);
        WhenShown(ready);
    }

    /// <summary>Runs something in the moment the tiles show everything that has changed so far.</summary>
    public void WhenShown(Action act) { _whenReady.Add(act); _waitingSince = Stopwatch.GetTimestamp(); Update(); }
    long _waitingSince;

    static BoardRect Br(Rect r) => r.IsEmpty ? BoardRect.Empty : new BoardRect(r.X, r.Y, r.Width, r.Height);

    /// <summary>The ink changed here: its tiles need drawing again, or only the new stroke on top of them.</summary>
    void Touch(BoardRect world, InkShape? onTop = null)
    {
        // The stretched old tiles are only a stand-in; they are not kept up to date.
        if (_now is { } l && !world.IsEmpty)
        {
            double k = l.Scale / TileSize, edge = 2 / l.Scale;
            int x0 = At((world.X - edge) * k), y0 = At((world.Y - edge) * k), x1 = At((world.Right + edge) * k), y1 = At((world.Bottom + edge) * k);
            void Mark(Tile t) { t.Stale = true; if (onTop is null) t.OnTop = null; else t.OnTop?.Add(onTop); }
            if (((long)x1 - x0 + 1) * ((long)y1 - y0 + 1) > l.Tiles.Count) { foreach (var (at, t) in l.Tiles) if (at.X >= x0 && at.X <= x1 && at.Y >= y0 && at.Y <= y1) Mark(t); }
            else for (int x = x0; x <= x1; x++) for (int y = y0; y <= y1; y++) if (l.Tiles.TryGetValue((x, y), out var t)) Mark(t);
        }
        Later();
    }

    static int At(double v) => (int)Math.Clamp(Math.Floor(v), int.MinValue / 2, int.MaxValue / 2);

    bool _later;
    /// <summary>Several changes in a row (a dragged selection, an eraser's step) become one update.</summary>
    void Later()
    {
        if (_later) return;
        _later = true;
        Dispatcher.UIThread.Post(() => { _later = false; Update(); }, DispatcherPriority.Render);
    }

    // ───────── the view ─────────

    /// <summary>Follows the board's pan and zoom (offsets are whole device pixels).</summary>
    public void Show(BoardViewport vp, double pixels)
    {
        bool zoomed = _now is null || Math.Abs(vp.Scale * pixels / _now.Scale - 1) > 1e-9;
        _vp = vp; _pixels = pixels;
        if (zoomed && _now is not null)
        {
            double ratio = vp.Scale * pixels / _now.Scale;
            _still.Stop();
            if (_order.Count == 0 || ratio is > 1.6 or < 0.6) Sharpen(); else { _still.Start(); InvalidateVisual(); }
            return;
        }
        Update();
        InvalidateVisual();
    }

    /// <summary>Starts a set of tiles for exactly this zoom; the ones there are stay until it's complete.</summary>
    void Sharpen()
    {
        double scale = _vp.Scale * _pixels;
        if (_now is { } n && Math.Abs(n.Scale / scale - 1) > 1e-9)
        {
            if (Complete(n) || _before is null) { _before?.Free(); _before = n; foreach (var t in n.Tiles.Values) { t.Making?.Cancel(); t.Making = null; } }
            else n.Free();
            _now = null;
        }
        Update();
        InvalidateVisual();
    }

    (int X0, int Y0, int X1, int Y1) Range(Level l, int margin)
    {
        // Where the view lies in this level's pixels.
        double k = l.Scale / _vp.Scale, x = -_vp.OffsetX * k, y = -_vp.OffsetY * k;
        return (At(x / TileSize) - margin, At(y / TileSize) - margin, At((x + Bounds.Width * k - 1e-6) / TileSize) + margin, At((y + Bounds.Height * k - 1e-6) / TileSize) + margin);
    }

    bool Complete(Level l)
    {
        var (x0, y0, x1, y1) = Range(l, 0);
        for (int x = x0; x <= x1; x++) for (int y = y0; y <= y1; y++) if (!l.Tiles.TryGetValue((x, y), out var t) || !t.Known) return false;
        return true;
    }

    /// <summary>Starts what the view needs, drops what's far from it, and shows what has become complete.</summary>
    void Update()
    {
        if (Bounds.Width < 1 || Bounds.Height < 1 || !IsEffectivelyVisible) { RunWaiting(); return; }
        double scale = _vp.Scale * _pixels;
        if (_order.Count == 0) { if (_now is not null || _before is not null) { FreeTiles(); InvalidateVisual(); } RunWaiting(); return; }
        _now ??= new Level(scale);
        var l = _now;
        var (x0, y0, x1, y1) = Range(l, 0);
        bool exact = Math.Abs(l.Scale / scale - 1) < 1e-9;
        for (int y = y0; y <= y1; y++) for (int x = x0; x <= x1; x++) Need(l, x, y);
        // The ring around the view, once that's done, so that a pan finds its tiles ready.
        if (exact && Complete(l) && !l.Tiles.Values.Any(t => t.Making is not null))
        {
            for (int x = x0 - 1; x <= x1 + 1; x++) { Need(l, x, y0 - 1); Need(l, x, y1 + 1); }
            for (int y = y0; y <= y1; y++) { Need(l, x0 - 1, y); Need(l, x1 + 1, y); }
        }
        foreach (var at in l.Tiles.Keys.Where(k => k.X < x0 - 2 || k.X > x1 + 2 || k.Y < y0 - 2 || k.Y > y1 + 2).ToList()) { l.Tiles[at].Free(); l.Tiles.Remove(at); }
        Commit();
    }

    void Need(Level l, int x, int y)
    {
        if (!l.Tiles.TryGetValue((x, y), out var t)) l.Tiles[(x, y)] = t = new Tile { OnTop = null };
        if (!t.Stale) return;
        // One picture of a tile at a time: when it's done and the ink has moved on, the next one starts.
        if (t.Making is not null) return;
        t.Stale = false;
        var area = new BoardRect(x * TileSize / l.Scale, y * TileSize / l.Scale, TileSize / l.Scale, TileSize / l.Scale);
        var top = t.Ready ? t.Next : t.Shown;
        InkShape[] shapes; Picture? under = null;
        if (t.OnTop is { } add && (t.Known || t.Ready)) { shapes = add.ToArray(); under = top?.Hold(); }
        else
        {
            var found = _grid.Query(area);
            if (_lifted is not null) found.ExceptWith(_lifted);
            var keys = new double[found.Count]; shapes = new InkShape[found.Count];
            int i = 0;
            foreach (var s in found) { keys[i] = _order[s]; shapes[i++] = s.Shape; }
            Array.Sort(keys, shapes);
        }
        t.OnTop = new();
        if (shapes.Length == 0) { Done(t, under); return; }
        var job = t.Making = new Job();
        Task.Factory.StartNew(() =>
        {
            Picture? made = null;
            if (!job.Cancelled) try { made = Draw(shapes, under?.Image, l.Scale, x, y, job); } catch (Exception ex) { Log.Warn("Whiteboard ink tile: " + ex.GetType().Name); }
            under?.Free();
            Dispatcher.UIThread.Post(() =>
            {
                if (t.Making != job) { made?.Free(); return; }
                t.Making = null;
                Done(t, made);
                Update();
            }, DispatcherPriority.Render);
        }, default, TaskCreationOptions.None, Workers);
    }

    static void Done(Tile t, Picture? p) { if (t.Ready) t.Next?.Free(); t.Next = p; t.Ready = true; }

    static Picture? Draw(InkShape[] shapes, SKImage? under, double scale, int x, int y, Job job)
    {
        long start = Stopwatch.GetTimestamp();
        using var surface = SKSurface.Create(new SKImageInfo(TileSize, TileSize, SKColorType.Bgra8888, SKAlphaType.Premul));
        if (surface is null) return null;
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        using var paint = new SKPaint();
        double ox = -(double)x * TileSize, oy = -(double)y * TileSize;
        if (under is not null) canvas.DrawImage(under, 0, 0);
        else InkDraw.Highlighters(canvas, paint, shapes, scale, ox, oy);
        for (int i = 0; i < shapes.Length; i++)
        {
            if ((i & 63) == 63 && job.Cancelled) return null;
            if (!shapes[i].Look.IsHighlighter) shapes[i].Draw(canvas, paint, scale, ox, oy);
        }
        var p = new Picture(surface.Snapshot());
        Interlocked.Increment(ref Drawn); Interlocked.Add(ref DrawnTicks, Stopwatch.GetTimestamp() - start);
        return p;
    }

    /// <summary>
    /// Shows finished tiles. A tile that shows nothing yet may come at any time; ones that change what's on screen wait for
    /// each other, so that a moved stroke doesn't arrive in pieces.
    /// </summary>
    void Commit()
    {
        if (_now is not { } l) { RunWaiting(); return; }
        var (x0, y0, x1, y1) = Range(l, 0);
        bool waiting = false, any = false;
        foreach (var (at, t) in l.Tiles) if (at.X >= x0 && at.X <= x1 && at.Y >= y0 && at.Y <= y1 && (t.Making is not null || t.Stale && !t.Ready)) { waiting = true; break; }
        // Someone who keeps drawing or dragging never lets everything finish: then what's there is shown all the same.
        bool overdue = waiting && _whenReady.Count > 0 && Stopwatch.GetElapsedTime(_waitingSince).TotalMilliseconds > 400;
        foreach (var t in l.Tiles.Values)
        {
            if (!t.Ready || t.Known && waiting && !overdue) continue;
            t.Shown?.Free(); t.Shown = t.Next; t.Next = null; t.Ready = false; t.Known = true; any = true;
        }
        if (_before is not null && Complete(l)) { _before.Free(); _before = null; any = true; }
        if (any) InvalidateVisual();
        if (!waiting) RunWaiting();
    }

    void RunWaiting()
    {
        if (_whenReady.Count == 0) return;
        var all = _whenReady.ToArray(); _whenReady.Clear();
        foreach (var a in all) a();
    }

    void FreeTiles() { _now?.Free(); _before?.Free(); _now = _before = null; }

    /// <summary>The highlighter being drawn goes under the pens, as it will when it's finished.</summary>
    InkShape? _under;
    public InkShape? Under { get => _under; set { if (_under == value) return; _under = value; InvalidateVisual(); } }

    // ───────── showing ─────────

    public override void Render(DrawingContext dc)
    {
        if (_now is not { } l) { if (_under is { } alone) dc.Custom(new Op(new Rect(Bounds.Size), [], alone, _vp)); return; }
        var list = new List<(Picture, SKRect, SKRect?, bool)>();
        void Put(Level from, int x0, int y0, int x1, int y1, SKRect? clip)
        {
            double k = _vp.Scale / from.Scale, size = TileSize * k; bool exact = Math.Abs(k * _pixels - 1) < 1e-9;
            for (int y = y0; y <= y1; y++) for (int x = x0; x <= x1; x++)
                if (from.Tiles.TryGetValue((x, y), out var t) && t.Shown is { } p)
                {
                    double left = x * size + _vp.OffsetX, top = y * size + _vp.OffsetY;
                    list.Add((p.Hold(), new SKRect((float)left, (float)top, (float)(left + size), (float)(top + size)), clip, exact));
                }
        }
        var (a, b, c, d) = Range(l, 0);
        if (_before is not { } old) Put(l, a, b, c, d, null);
        else
            // Sharp tiles where they are ready, the stretched ones in the gaps.
            for (int y = b; y <= d; y++) for (int x = a; x <= c; x++)
            {
                if (l.Tiles.TryGetValue((x, y), out var t) && t.Known) { Put(l, x, y, x, y, null); continue; }
                double size = TileSize * _vp.Scale / l.Scale, left = x * size + _vp.OffsetX, top = y * size + _vp.OffsetY, k = old.Scale / _vp.Scale / TileSize;
                Put(old, At((left - _vp.OffsetX) * k), At((top - _vp.OffsetY) * k), At((left + size - _vp.OffsetX) * k - 1e-9), At((top + size - _vp.OffsetY) * k - 1e-9), new SKRect((float)left, (float)top, (float)(left + size), (float)(top + size)));
            }
        if (list.Count > 0 || _under is not null) dc.Custom(new Op(new Rect(Bounds.Size), list.ToArray(), _under, _vp));
    }

    sealed class Op(Rect bounds, (Picture P, SKRect To, SKRect? Clip, bool Exact)[] tiles, InkShape? under, BoardViewport vp) : ICustomDrawOperation
    {
        int _done;
        public Rect Bounds => bounds;
        public bool HitTest(Point p) => false;
        public bool Equals(ICustomDrawOperation? other) => ReferenceEquals(this, other);
        ~Op() => Free();
        public void Dispose() { Free(); GC.SuppressFinalize(this); }
        void Free() { if (Interlocked.Exchange(ref _done, 1) == 0) foreach (var t in tiles) t.P.Free(); }

        public void Render(ImmediateDrawingContext dc)
        {
            if (dc.TryGetFeature<ISkiaSharpApiLeaseFeature>() is not { } f) return;
            using var lease = f.Lease();
            var canvas = lease.SkCanvas;
            using var paint = new SKPaint();
            if (under is not null) canvas.SaveLayer();
            foreach (var (p, to, clip, exact) in tiles)
            {
                if (clip is { } c) { canvas.Save(); canvas.ClipRect(c); }
                canvas.DrawImage(p.Image, to, new SKSamplingOptions(exact ? SKFilterMode.Nearest : SKFilterMode.Linear), paint);
                if (clip is not null) canvas.Restore();
            }
            if (under is not null)
            {
                using var behind = new SKPaint { BlendMode = SKBlendMode.DstOver, Color = new SKColor(255, 255, 255, InkDraw.HighlighterAlpha) };
                canvas.SaveLayer(behind);
                under.Draw(canvas, paint, vp.Scale, vp.OffsetX, vp.OffsetY);
                canvas.Restore(); canvas.Restore();
            }
        }
    }
}

/// <summary>
/// Ink above the tiles for the moment: the stroke being drawn, strokes the tiles don't have yet, and ones being dragged.
/// Only the part of the window they cover is drawn again.
/// </summary>
sealed class LiveInk : Control
{
    readonly List<InkShape> _pending = new();
    InkShape? _stroke;
    IReadOnlyList<InkShape>? _dragged; Vector _by; SKImage? _picture; Rect _pictureAt; double _pictureScale;
    BoardViewport _vp = BoardViewport.Identity;

    public LiveInk() { IsHitTestVisible = false; ClipToBounds = true; }

    public void Show(BoardViewport vp) { _vp = vp; if (_stroke is not null || _pending.Count > 0 || _dragged is not null) InvalidateVisual(); }
    /// <summary>The stroke under the pen.</summary>
    public InkShape? Stroke { get => _stroke; set { if (_stroke == value) return; _stroke = value; InvalidateVisual(); } }
    public void Keep(InkShape s) { _pending.Add(s); InvalidateVisual(); }
    public void Drop(InkShape s) { if (_pending.Remove(s)) InvalidateVisual(); }

    /// <summary>Strokes that move with the mouse, drawn <paramref name="by"/> from where they are (null: no more).</summary>
    public void Drag(IReadOnlyList<InkShape>? shapes, Vector by)
    {
        if (!ReferenceEquals(shapes, _dragged)) { _dragged = shapes; _picture = null; }
        _by = by;
        InvalidateVisual();
    }

    public void DragBy(Vector by) { if (_dragged is null) return; _by = by; InvalidateVisual(); }
    public void Clear() { _pending.Clear(); _stroke = null; _dragged = null; _picture = null; InvalidateVisual(); }

    /// <summary>Many dragged strokes are drawn once, on another thread, and then moved as a picture.</summary>
    public static async Task<(SKImage? Image, Rect At, double Scale)> PictureOf(IReadOnlyList<InkShape> shapes, BoardViewport vp, double pixels)
    {
        var b = shapes.Select(s => s.Bounds).Around();
        double scale = Math.Min(vp.Scale * pixels, 4096 / Math.Max(1e-9, Math.Max(b.Width, b.Height)));
        var image = await Task.Run(() =>
        {
            using var s = SKSurface.Create(new SKImageInfo(Math.Max(1, (int)Math.Ceiling(b.Width * scale) + 4), Math.Max(1, (int)Math.Ceiling(b.Height * scale) + 4), SKColorType.Bgra8888, SKAlphaType.Premul));
            if (s is null) return null;
            s.Canvas.Clear(SKColors.Transparent);
            InkDraw.All(s.Canvas, shapes, scale, 2 - b.X * scale, 2 - b.Y * scale);
            return s.Snapshot();
        });
        return (image, new Rect(b.X - 2 / scale, b.Y - 2 / scale, (image?.Width ?? 1) / scale, (image?.Height ?? 1) / scale), scale);
    }
    public void UsePicture((SKImage? Image, Rect At, double Scale) p) { _picture = p.Image; _pictureAt = p.At; _pictureScale = p.Scale; InvalidateVisual(); }

    public override void Render(DrawingContext dc)
    {
        var list = new List<InkShape>(_pending);
        if (_stroke is not null) list.Add(_stroke);
        if (list.Count > 0) Put(list, _vp);
        if (_dragged is null) return;
        var vp = _vp; vp.Pan(_by.X * vp.Scale, _by.Y * vp.Scale);
        if (_picture is null) Put(_dragged, vp);
        else
        {
            var r = new Rect(_pictureAt.X * vp.Scale + vp.OffsetX, _pictureAt.Y * vp.Scale + vp.OffsetY, _pictureAt.Width * vp.Scale, _pictureAt.Height * vp.Scale);
            dc.Custom(new Op(r.Intersect(new Rect(Bounds.Size)), [], vp, _picture, r));
        }

        void Put(IReadOnlyList<InkShape> shapes, BoardViewport v)
        {
            var b = shapes.Select(s => s.Bounds).Around();
            if (b.IsEmpty) return;
            var r = new Rect(b.X * v.Scale + v.OffsetX, b.Y * v.Scale + v.OffsetY, b.Width * v.Scale, b.Height * v.Scale).Inflate(2).Intersect(new Rect(Bounds.Size));
            if (r.Width > 0 && r.Height > 0) dc.Custom(new Op(r, shapes, v, null, default));
        }
    }

    sealed class Op(Rect bounds, IReadOnlyList<InkShape> shapes, BoardViewport vp, SKImage? picture, Rect at) : ICustomDrawOperation
    {
        public Rect Bounds => bounds;
        public bool HitTest(Point p) => false;
        public bool Equals(ICustomDrawOperation? other) => ReferenceEquals(this, other);
        public void Dispose() { }
        public void Render(ImmediateDrawingContext dc)
        {
            if (dc.TryGetFeature<ISkiaSharpApiLeaseFeature>() is not { } f) return;
            using var lease = f.Lease();
            var canvas = lease.SkCanvas;
            if (picture is not null) { using var paint = new SKPaint(); canvas.DrawImage(picture, new SKRect((float)at.X, (float)at.Y, (float)at.Right, (float)at.Bottom), new SKSamplingOptions(SKFilterMode.Linear), paint); }
            else InkDraw.All(canvas, shapes, vp.Scale, vp.OffsetX, vp.OffsetY);
        }
    }
}
