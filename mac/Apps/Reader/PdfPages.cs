namespace Arctolite.UI.Apps.Reader;

/// <summary>
/// Where a PDF's pages are: one long column, a page at a time, or two side by side. Only arithmetic, so it's quick with
/// thousands of pages (finding what's on screen is a binary search).
/// </summary>
public sealed class PdfLayout
{
    public const double Gap = 14, Top = 68, Bottom = 76, Side = 20;
    IReadOnlyList<Size> _sizes = []; double[] _tops = []; List<(int First, int Second)> _screens = [];
    double _vw = 1, _vh = 1;
    public bool Column { get; private set; } public bool Two { get; private set; }
    /// <summary>1: the column fits the window (never wider than reads well), or the whole page does.</summary>
    public double Zoom { get; private set; } = 1;
    public Size View => new(_vw, _vh);
    public int Count => _sizes.Count;
    /// <summary>All of it, in points on screen.</summary>
    public Size Extent { get; private set; }
    public int Screens => _screens.Count; public int Screen { get; private set; }

    public void Set(IReadOnlyList<Size> sizes, bool column, bool two, double zoom, Size view, int page)
    {
        _sizes = sizes; Column = column; Two = two; Zoom = zoom; _vw = Math.Max(80, view.Width); _vh = Math.Max(80, view.Height);
        if (column)
        {
            double w = ColumnWidth, y = Top; if (_tops.Length != sizes.Count + 1) _tops = new double[sizes.Count + 1];
            for (int i = 0; i < sizes.Count; i++) { _tops[i] = y; y += w * sizes[i].Height / sizes[i].Width + Gap; } _tops[sizes.Count] = y; Extent = new Size(w + 2 * Side, y - Gap + Bottom);
        }
        else
        {
            if (_stale || _screens.Count == 0 || two != _screens.Any(s => s.Second >= 0) || _screens.Sum(s => s.Second >= 0 ? 2 : 1) != sizes.Count) _screens = ComicLayout.Screens(sizes.Count, two, i => sizes[i].Width > sizes[i].Height * 1.1);
            _stale = false; Turn(ComicLayout.ScreenOf(_screens, page));
        }
    }
    /// <summary>The pages' shapes changed: which ones stand side by side is worked out again.</summary>
    public void Forget() => _stale = true; bool _stale;
    public double ColumnWidth => Math.Max(120, Math.Min(_vw, 1100) - 2 * Side) * Zoom;

    public void Turn(int screen)
    {
        Screen = Math.Clamp(screen, 0, Math.Max(0, _screens.Count - 1)); var (w, h) = Shown(); Extent = Zoom > 1.001 ? new Size(w + 2 * Side, h + Top + 40) : new Size(_vw, _vh);
    }
    public int ScreenOf(int page) => ComicLayout.ScreenOf(_screens, page);
    public (int First, int Second) PagesOf(int screen) => screen >= 0 && screen < _screens.Count ? _screens[screen] : (0, -1);

    /// <summary>The size of what's shown in the pages layout, zoom included: both pages as tall as the first.</summary>
    (double W, double H) Shown()
    {
        if (_screens.Count == 0) return (1, 1); var (a, b) = _screens[Screen]; double h = _sizes[a].Height, w = _sizes[a].Width + (b >= 0 ? _sizes[b].Width * h / _sizes[b].Height : 0);
        double k = Math.Min((_vw - 32) / w, (_vh - 100) / h) * Zoom; return (w * k, h * k);
    }

    /// <summary>The pages on screen (and a margin around it), as rectangles in the window.</summary>
    public IEnumerable<(int Page, Rect At)> Visible(Vector offset, double margin = 0)
    {
        if (_sizes.Count == 0) yield break;
        if (Column)
        {
            double w = ColumnWidth, x = Side - offset.X; int i = Array.BinarySearch(_tops, 0, _sizes.Count, offset.Y - margin); if (i < 0) i = Math.Max(0, ~i - 1);
            for (; i < _sizes.Count && _tops[i] <= offset.Y + _vh + margin; i++) { double h = _tops[i + 1] - _tops[i] - Gap; if (_tops[i] + h >= offset.Y - margin) yield return (i, new Rect(x, _tops[i] - offset.Y, w, h)); }
            yield break;
        }
        var (a, b) = _screens[Screen]; var (sw, sh) = Shown(); double sx = Zoom > 1.001 ? Side - offset.X : (_vw - sw) / 2, sy = Zoom > 1.001 ? Top - 6 - offset.Y : (_vh - sh) / 2 - 4;
        double wa = sh * _sizes[a].Width / _sizes[a].Height; yield return (a, new Rect(sx, sy, wa, sh)); if (b >= 0) yield return (b, new Rect(sx + wa, sy, sw - wa, sh));
    }
    /// <summary>The offsets the window can be at; what's smaller than the window is in its middle.</summary>
    public Vector Clamp(Vector o)
    {
        double x = Extent.Width <= _vw ? (Extent.Width - _vw) / 2 : Math.Clamp(o.X, 0, Extent.Width - _vw), y = Extent.Height <= _vh ? Column ? 0 : (Extent.Height - _vh) / 2 : Math.Clamp(o.Y, 0, Extent.Height - _vh); return new Vector(x, y);
    }
    public double TopOf(int page) => _tops.Length == 0 ? 0 : _tops[Math.Clamp(page, 0, _sizes.Count - 1)];
    public double HeightOf(int page) => _tops.Length == 0 ? 1 : _tops[page + 1] - _tops[page] - Gap;
    /// <summary>The page at a height in the column.</summary>
    public int PageAt(double y) { if (_sizes.Count == 0) return 0; int i = Array.BinarySearch(_tops, 0, _sizes.Count, y); return Math.Clamp(i < 0 ? ~i - 1 : i, 0, _sizes.Count - 1); }
}

/// <summary>
/// Pictures of pages and pieces of pages: drawn on one thread in the background, most wanted first, kept until there's no
/// room. A page seen from afar is one picture; from near it's cut in pieces, so any zoom is sharp without a huge picture.
/// </summary>
public sealed class PdfPictures(Pdf pdf, IReadOnlyList<Size> sizes, Action ready) : IDisposable
{
    /// <summary>One picture: the page drawn <see cref="W"/> × <see cref="H"/> pixels, the piece of it, and its colours.</summary>
    public readonly record struct Piece(int Page, int W, int H, PixelRect Part, byte Colours, int Edition = 0);
    public const int Edge = 1024; public const long WholeBelow = 5_000_000; internal static long Limit = 320L << 20;
    sealed class Kept { public required Bitmap Pic; public long Bytes, Used; }
    readonly Dictionary<Piece, Kept> _have = new(); readonly HashSet<Piece> _failed = new(); readonly Lock _lock = new(); List<Piece> _want = []; bool _busy, _closed; long _bytes, _clock;
    internal int Drawn { get; private set; } internal long Bytes => _bytes; internal double SlowestMs { get; private set; } public bool Busy => _busy;

    /// <summary>The pieces that cover a page drawn w × h pixels; only those touching <paramref name="see"/>.</summary>
    public static IEnumerable<Piece> Cut(int page, int w, int h, PixelRect see, byte colours)
    {
        if ((long)w * h <= WholeBelow) { yield return new(page, w, h, new PixelRect(0, 0, w, h), colours); yield break; }
        for (int y = Math.Max(0, see.Y / Edge) * Edge; y < Math.Min(h, see.Bottom); y += Edge) for (int x = Math.Max(0, see.X / Edge) * Edge; x < Math.Min(w, see.Right); x += Edge) yield return new(page, w, h, new PixelRect(x, y, Math.Min(Edge, w - x), Math.Min(Edge, h - y)), colours);
    }
    readonly Dictionary<int, int> _editions = new();
    /// <summary>A page looks different now (a form was filled in): it's drawn again, and what there was stays on screen until then.</summary>
    public void Again(int page) => _editions[page] = _editions.GetValueOrDefault(page) + 1;
    Piece Now(Piece p) => _editions.Count == 0 ? p : p with { Edition = _editions.GetValueOrDefault(p.Page) };
    public Bitmap? Get(Piece p) { if (!_have.TryGetValue(Now(p), out var k) && !(_editions.Count > 0 && _have.Where(h => h.Key with { Edition = 0 } == p).MaxBy(h => h.Key.Edition) is { Value: { } old } && (k = old) is not null)) return null; k.Used = ++_clock; return k.Pic; }
    /// <summary>Everything there is of a page in these colours, coarse first (to show while the sharp pieces are drawn).</summary>
    public IEnumerable<(Piece P, Bitmap Pic)> Of(int page, byte colours) => _have.Where(k => k.Key.Page == page && k.Key.Colours == colours).OrderBy(k => k.Key.Edition).ThenBy(k => k.Key.W).Select(k => (k.Key, k.Value.Pic)).ToList();

    /// <summary>What's wanted now, most wanted first; what was wanted before and isn't now is forgotten.</summary>
    public void Want(List<Piece> pieces)
    {
        if (_closed) return; if (_editions.Count > 0) pieces = pieces.Select(Now).ToList(); lock (_lock) _want = pieces.Where(p => !_have.ContainsKey(p) && !_failed.Contains(p)).Distinct().ToList(); Trim(pieces); Go();
    }
    void Go()
    {
        if (_busy || _closed) return; lock (_lock) if (_want.Count == 0) return; _busy = true;
        Task.Run(() =>
        {
            while (true)
            {
                Piece p; lock (_lock) { if (_closed || _want.Count == 0) break; p = _want[0]; _want.RemoveAt(0); }
                long t = System.Diagnostics.Stopwatch.GetTimestamp(); var pic = pdf.Tile(p.Page, p.W / sizes[p.Page].Width, p.Part, Maps[p.Colours]); double ms = System.Diagnostics.Stopwatch.GetElapsedTime(t).TotalMilliseconds;
                Dispatcher.UIThread.Post(() => { SlowestMs = Math.Max(SlowestMs, ms); if (_closed || _have.ContainsKey(p)) { pic?.Dispose(); return; } if (pic is null) { _failed.Add(p); return; } Drawn++; long b = (long)p.Part.Width * p.Part.Height * 4; _have[p] = new Kept { Pic = pic, Bytes = b, Used = ++_clock }; _bytes += b; if (p.Edition > 0) foreach (var o in _have.Keys.Where(o => o.Page == p.Page && o.Edition < p.Edition && (o.W != p.W || o.Part == p.Part)).ToList()) { _bytes -= _have[o].Bytes; _have[o].Pic.Dispose(); _have.Remove(o); } ready(); });
            }
            Dispatcher.UIThread.Post(() => { _busy = false; Go(); if (!_busy) ready(); });
        });
    }
    void Trim(List<Piece> keep)
    {
        if (_bytes <= Limit) return; var need = keep.ToHashSet();
        foreach (var (p, k) in _have.OrderBy(k => k.Value.Used).ToList()) { if (_bytes <= Limit * 3 / 4) break; if (need.Contains(p)) continue; _have.Remove(p); _bytes -= k.Bytes; k.Pic.Dispose(); }
    }
    public void Dispose() { _closed = true; lock (_lock) _want = []; foreach (var k in _have.Values) k.Pic.Dispose(); _have.Clear(); _bytes = 0; }

    /// <summary>Dark pages: light and dark swapped, onto a soft black, or onto a true one for OLED screens.</summary>
    static readonly byte[]?[] Maps = [null, Map(24), Map(0)];
    static byte[] Map(int black) => Enumerable.Range(0, 256).Select(v => (byte)(black + (255 - v) * 206 / 255)).ToArray();
}

/// <summary>
/// The words of scanned pages, read off their pictures by macOS on this Mac and kept (scans/<the book>.json), so each
/// page is only ever read once. Words and where they are, as fractions of the page.
/// </summary>
public sealed class ScanText
{
    public sealed class Word { public string T { get; set; } = ""; public double X { get; set; } public double Y { get; set; } public double W { get; set; } public double H { get; set; } public bool E { get; set; } }
    public Dictionary<int, List<Word>> Pages { get; set; } = new();
    static string NameOf(string id) => "scan-" + string.Concat(id.Where(char.IsAsciiLetterOrDigit).Take(40)) + ".json";
    public static void Forget(string id) => File.Delete(Path.Combine(AppHost.DataDir(ReaderApp.Info), NameOf(id))); public static ScanText Load(string id) => AppHost.Load<ScanText>(ReaderApp.Info, NameOf(id)); public void Save(string id) { lock (this) AppHost.Save(ReaderApp.Info, this, NameOf(id)); }
    /// <summary>As text with a box for each letter (a word's width shared out among its letters).</summary>
    internal static PdfWordBook.Page Page(List<Word> words)
    {
        var text = new System.Text.StringBuilder(); var boxes = new List<PageRect>(); foreach (var w in words) { for (int i = 0; i < w.T.Length; i++) { double a = w.X + w.W * i / w.T.Length; boxes.Add(new PageRect(a, w.Y, a + w.W / w.T.Length, w.Y + w.H)); } text.Append(w.T).Append(' '); boxes.Add(default); } return new(text.ToString(), boxes.ToArray());
    }
    /// <summary>For checks: what reads a page's picture.</summary>
    internal static Func<byte[], List<SeenWord>> Eyes = b => Mac.Ocr(b);
    internal static List<Word>? Read(Pdf pdf, int page)
    {
        var size = pdf.SizeOf(page); if (size.Width <= 0) return []; using var pic = pdf.Render(page, Math.Clamp(2600 / Math.Max(size.Width, size.Height), 0.5, 4)); if (pic is null) return null; using var to = new MemoryStream(); pic.Save(to, PngBitmapEncoderOptions.Default);
        try { return Eyes(to.ToArray()).Select(w => new Word { T = w.Text, X = Math.Round(w.At.X, 5), Y = Math.Round(w.At.Y, 5), W = Math.Round(w.At.Width, 5), H = Math.Round(w.At.Height, 5), E = w.LineEnd }).ToList(); } catch (IOException e) { Log.Warn("Scan: " + e.GetType().Name); return null; }
    }
}

/// <summary>A PDF's words as the reader needs them: each page's boxes for the last pages used, and only the text of all the others.</summary>
public sealed class PdfWordBook(Pdf pdf, ScanText? scans = null, Action? kept = null)
{
    readonly SemaphoreSlim _eyes = new(1, 1); readonly HashSet<int> _failed = new();
    /// <summary>A page without words of its own: those in its picture. Read when somebody points at the page, or when all are asked for.</summary>
    Page Seen(int page) { if (scans is null) return None; List<ScanText.Word>? w; lock (scans) if (scans.Pages.TryGetValue(page, out w)) return ScanText.Page(w); _eyes.Wait(); try { lock (scans) if (scans.Pages.TryGetValue(page, out w)) return ScanText.Page(w); w = ScanText.Read(pdf, page); if (w is null) { lock (_failed) _failed.Add(page); return None; } lock (scans) scans.Pages[page] = w; kept?.Invoke(); return ScanText.Page(w); } finally { _eyes.Release(); } }
    bool Known(int page) { if (scans is null) return true; lock (scans) if (scans.Pages.ContainsKey(page)) return true; lock (_failed) return _failed.Contains(page); }
    /// <summary>The pages that are only pictures and haven't been read yet.</summary>
    public Task<List<int>> Unread(int count, CancellationToken stop) => Task.Run(() => Enumerable.Range(0, count).Where(i => { stop.ThrowIfCancellationRequested(); return string.IsNullOrWhiteSpace(Own(i)) && !Known(i); }).ToList(), stop);
    public Task ReadScan(int page) => Task.Run(() => { Seen(page); });
    string Own(int i) { string? text; lock (_texts) if (_texts.TryGetValue(i, out text)) return text; text = pdf.TextOf(i, false).Text; lock (_texts) _texts[i] = text; return text; }
    public sealed record Page(string Text, PageRect[] Boxes);
    static readonly Page None = new("", []); readonly Dictionary<int, Page> _pages = new(); readonly LinkedList<int> _order = new(); readonly Dictionary<int, Task<Page>> _coming = new(); readonly Dictionary<int, string> _texts = new();
    /// <summary>A page's words if they've been read.</summary>
    public Page? Now(int page) => _pages.GetValueOrDefault(page);
    public async Task<Page> Get(int page)
    {
        if (page < 0) return None; if (_pages.TryGetValue(page, out var p)) { _order.Remove(page); _order.AddLast(page); return p; }
        if (!_coming.TryGetValue(page, out var t)) _coming[page] = t = Task.Run(() => { var w = pdf.TextOf(page); if (scans is not null && string.IsNullOrWhiteSpace(w.Text)) return Seen(page); return new Page(w.Text, w.Boxes.Select(b => new PageRect(Math.Clamp(b.X, 0, 1), Math.Clamp(b.Y, 0, 1), Math.Clamp(b.Right, 0, 1), Math.Clamp(b.Bottom, 0, 1))).ToArray()); });
        p = await t; if (_coming.Remove(page)) { _pages[page] = p; _order.AddLast(page); while (_order.Count > 40) { _pages.Remove(_order.First!.Value); _order.RemoveFirst(); } } return p;
    }
    /// <summary>The last search came by pages that are pictures nobody has read yet.</summary>
    public bool Missed { get; private set; }
    /// <summary>Every place the words are found (up to 300). Pages are read as it goes and remembered.</summary>
    public Task<(List<BookHit> Hits, bool AnyText)> Find(string query, int count, CancellationToken stop) => Task.Run(() =>
    {
        Missed = false; var hits = new List<BookHit>(); bool any = false;
        for (int i = 0; i < count && hits.Count < 300; i++)
        {
            stop.ThrowIfCancellationRequested(); var text = Own(i); if (scans is not null && string.IsNullOrWhiteSpace(text)) { if (!Known(i)) Missed = true; else { List<ScanText.Word>? w; lock (scans) scans.Pages.TryGetValue(i, out w); if (w is not null) text = ScanText.Page(w).Text; } }
            any |= text.Length > 0 && !string.IsNullOrWhiteSpace(text); var found = BookText.Find(text, query, 300 - hits.Count);
            for (int n = 0; n < found.Count; n++) hits.Add(new BookHit(found[n].Snippet, $"Page {i + 1}", new BookPlace { Page = i, Fraction = i / (double)Math.Max(1, count) }, query, n));
        }
        return (hits, any);
    }, stop);
    /// <summary>The boxes, one per line, of a stretch of a page's text.</summary>
    public static List<PageRect> Boxes(Page p, int start, int end) => PdfGeometry.Lines(Enumerable.Range(start, Math.Max(0, Math.Min(end, p.Boxes.Length) - start)).Select(i => p.Boxes[i]).Where(b => b.Width > 0 && b.Height > 0));
}
