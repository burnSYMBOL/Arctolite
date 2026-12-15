namespace Arctolite.Core.Apps.Whiteboard;

/// <summary>A rectangle in board (world) coordinates. Empty when it has no area.</summary>
public readonly record struct BoardRect(double X, double Y, double W, double H)
{
    public static readonly BoardRect Empty = new(0, 0, -1, -1);

    public bool IsEmpty => !(W >= 0 && H >= 0) || !double.IsFinite(X) || !double.IsFinite(Y) || !double.IsFinite(W) || !double.IsFinite(H);
    public double Right => X + W;
    public double Bottom => Y + H;
    public double CenterX => X + W / 2;
    public double CenterY => Y + H / 2;

    public static BoardRect FromPoints(double x0, double y0, double x1, double y1) =>
        new(Math.Min(x0, x1), Math.Min(y0, y1), Math.Abs(x1 - x0), Math.Abs(y1 - y0));

    public bool Intersects(BoardRect o) => !IsEmpty && !o.IsEmpty && o.X <= Right && o.Right >= X && o.Y <= Bottom && o.Bottom >= Y;

    /// <summary>True when <paramref name="o"/> lies completely inside this rectangle.</summary>
    public bool Contains(BoardRect o) => !IsEmpty && !o.IsEmpty && o.X >= X && o.Y >= Y && o.Right <= Right && o.Bottom <= Bottom;

    public bool Contains(double x, double y) => !IsEmpty && x >= X && x <= Right && y >= Y && y <= Bottom;

    public BoardRect Inflate(double dx, double dy) => IsEmpty ? this : new(X - dx, Y - dy, Math.Max(0, W + 2 * dx), Math.Max(0, H + 2 * dy));

    public BoardRect Union(BoardRect o)
    {
        if (IsEmpty) return o;
        if (o.IsEmpty) return this;
        return FromPoints(Math.Min(X, o.X), Math.Min(Y, o.Y), Math.Max(Right, o.Right), Math.Max(Bottom, o.Bottom));
    }
}

/// <summary>
/// A uniform grid over the endless board that finds what lies in a rectangle without looking at everything (the
/// board only realises strokes and items near the view). Things are filed under every cell their bounds touch.
/// </summary>
public sealed class SpatialGrid<T> where T : notnull
{
    readonly double _cell;
    readonly Dictionary<(long, long), HashSet<T>> _cells = new();
    readonly Dictionary<T, BoardRect> _bounds;
    readonly HashSet<T> _huge;

    public SpatialGrid(double cellSize = 512, IEqualityComparer<T>? comparer = null)
    {
        _cell = Math.Max(1, cellSize);
        _bounds = new Dictionary<T, BoardRect>(comparer ?? EqualityComparer<T>.Default);
        _huge = new HashSet<T>(_bounds.Comparer);
    }

    public int Count => _bounds.Count;

    public bool TryGetBounds(T item, out BoardRect r) => _bounds.TryGetValue(item, out r);

    (long, long, long, long) Span(BoardRect r) =>
        ((long)Math.Floor(r.X / _cell), (long)Math.Floor(r.Y / _cell), (long)Math.Floor(r.Right / _cell), (long)Math.Floor(r.Bottom / _cell));

    /// <summary>Adds or moves <paramref name="item"/> to <paramref name="bounds"/>.</summary>
    public void Set(T item, BoardRect bounds)
    {
        Remove(item);
        if (bounds.IsEmpty) bounds = new BoardRect(double.IsFinite(bounds.X) ? bounds.X : 0, double.IsFinite(bounds.Y) ? bounds.Y : 0, 0, 0);
        _bounds[item] = bounds;
        var (x0, y0, x1, y1) = Span(bounds);
        // A huge item (zoomed far in when it was made) would touch millions of cells: cap the span; Query still checks bounds.
        if ((x1 - x0 + 1) * (y1 - y0 + 1) > 4096) { x1 = x0; y1 = y0; _huge.Add(item); }
        for (long cx = x0; cx <= x1; cx++)
            for (long cy = y0; cy <= y1; cy++)
            {
                if (!_cells.TryGetValue((cx, cy), out var set)) _cells[(cx, cy)] = set = new HashSet<T>(_bounds.Comparer);
                set.Add(item);
            }
    }

    public bool Remove(T item)
    {
        if (!_bounds.Remove(item, out var old)) return false;
        bool huge = _huge.Remove(item);
        var (x0, y0, x1, y1) = Span(old);
        if (huge) { x1 = x0; y1 = y0; }
        for (long cx = x0; cx <= x1; cx++)
            for (long cy = y0; cy <= y1; cy++)
                if (_cells.TryGetValue((cx, cy), out var set) && set.Remove(item) && set.Count == 0) _cells.Remove((cx, cy));
        return true;
    }

    public void Clear() { _cells.Clear(); _bounds.Clear(); _huge.Clear(); }

    /// <summary>Everything whose bounds touch <paramref name="area"/> (each once).</summary>
    public HashSet<T> Query(BoardRect area)
    {
        var found = new HashSet<T>(_bounds.Comparer);
        if (area.IsEmpty) return found;
        var (x0, y0, x1, y1) = Span(area);
        long cells = (x1 - x0 + 1) * (y1 - y0 + 1);
        if (cells > _cells.Count)
        {
            // Zoomed far out: walking the occupied cells is cheaper than walking the area.
            foreach (var (_, set) in _cells) foreach (var t in set) if (_bounds[t].Intersects(area)) found.Add(t);
        }
        else
        {
            for (long cx = x0; cx <= x1; cx++)
                for (long cy = y0; cy <= y1; cy++)
                    if (_cells.TryGetValue((cx, cy), out var set))
                        foreach (var t in set) if (_bounds[t].Intersects(area)) found.Add(t);
        }
        foreach (var t in _huge) if (_bounds[t].Intersects(area)) found.Add(t);
        return found;
    }
}

/// <summary>
/// Which part of the endless board is realised (drawn): the view plus a margin, so small pans don't re-cull, and
/// re-realised when the view leaves it or zooms in a long way (the realised area would hold far more than is seen).
/// </summary>
public static class ViewCulling
{
    /// <summary>The margin around the view, as a fraction of its size on each side.</summary>
    public const double Margin = 0.5;

    public static BoardRect Realize(BoardRect view) => view.Inflate(view.W * Margin, view.H * Margin);

    public static bool NeedsRecull(BoardRect view, BoardRect realized)
    {
        if (realized.IsEmpty) return true;
        if (!realized.Contains(view)) return true;
        // Zoomed in to less than a sixth of the realised area: drop what's now far away.
        return view.W * view.H * 16 < realized.W * realized.H;
    }

    /// <summary>The world rectangle a viewport shows on a screen of <paramref name="w"/> × <paramref name="h"/>.</summary>
    public static BoardRect ViewOf(BoardViewport vp, double w, double h)
    {
        var (x0, y0) = vp.ToWorld(0, 0);
        var (x1, y1) = vp.ToWorld(w, h);
        return BoardRect.FromPoints(x0, y0, x1, y1);
    }
}

/// <summary>
/// The minimap: the whole board (everything plus where you're looking) fitted into a small card. Maps between the
/// card and the board so a tap or drag on the card moves the view.
/// </summary>
public readonly record struct MinimapLayout(double Scale, double OffsetX, double OffsetY, BoardRect World)
{
    /// <summary>Fits the content and the view (with a margin) into a card of <paramref name="w"/> × <paramref name="h"/>.</summary>
    public static MinimapLayout Fit(BoardRect content, BoardRect view, double w, double h, double pad = 8)
    {
        var world = content.Union(view);
        if (world.IsEmpty || w <= 2 * pad || h <= 2 * pad) return new MinimapLayout(1, 0, 0, world);
        world = world.Inflate(world.W * 0.05 + 1, world.H * 0.05 + 1);
        double s = Math.Min((w - 2 * pad) / Math.Max(1e-6, world.W), (h - 2 * pad) / Math.Max(1e-6, world.H));
        double ox = (w - world.W * s) / 2 - world.X * s, oy = (h - world.H * s) / 2 - world.Y * s;
        return new MinimapLayout(s, ox, oy, world);
    }

    public (double X, double Y) ToCard(double wx, double wy) => (wx * Scale + OffsetX, wy * Scale + OffsetY);
    public (double X, double Y) ToWorld(double cx, double cy) => ((cx - OffsetX) / Scale, (cy - OffsetY) / Scale);

    public BoardRect ToCard(BoardRect r)
    {
        var (x0, y0) = ToCard(r.X, r.Y);
        return new BoardRect(x0, y0, r.W * Scale, r.H * Scale);
    }
}
