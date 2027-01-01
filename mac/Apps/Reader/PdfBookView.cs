namespace Arctolite.UI.Apps.Reader;

/// <summary>
/// PDFs, drawn by macOS' own PDF engine (Kit/Pdf.cs): one long column, a page or two pages at a time, sharp at every
/// zoom. Words can be selected in all of them. The file is only ever read; highlights are kept in Reader's own shelf.
/// </summary>
public sealed partial class PdfBookView : Grid, IBookView, IAnnotatable, IAutoScroll, ISpoken
{
    sealed class Surface : Control { public Action<DrawingContext>? Paint; public double Ms; public override void Render(DrawingContext dc) { long t = System.Diagnostics.Stopwatch.GetTimestamp(); Paint?.Invoke(dc); Ms = System.Diagnostics.Stopwatch.GetElapsedTime(t).TotalMilliseconds; } }
    const double MinZoom = 0.4, MaxZoom = 12;

    readonly ReaderWindow _w; readonly Surface _face = new() { Focusable = true, ClipToBounds = true }; readonly PdfLayout _map = new();
    Pdf? _pdf; PdfPictures? _pics; PdfWordBook? _words; List<Size> _sizes = []; ReaderSettings _s = null!; BookEntry _book = null!; int _page; Vector _at; double _pageZoom = 1; bool _closed, _open; List<BookLink> _contents = []; Task? _outline;
    double _slide; readonly Mover _glide = new(); readonly Swiper _swipe; readonly PageGrab _grab; int _grabbedFrom; readonly DispatcherTimer _settle = new() { Interval = TimeSpan.FromMilliseconds(110) }; bool _settled = true, _zooming;
    readonly Dictionary<int, List<PdfLink>> _links = new(); readonly HashSet<int> _linksComing = new(); ILookup<int, BookAnnotation>? _marks; (int Page, List<PageRect> Boxes)? _hit;

    public event Action? Moved; public event Action? CenterTapped; public event Action<string>? Failed; public event Action<string?>? SelectionChanged; public event Action<string>? HighlightTapped; public event Action? AutoChanged;
    /// <summary>The zoom of the scrolling column changed (it's kept between books).</summary>
    public event Action? ZoomChanged;
    /// <summary>A link inside the document was followed: where it was followed from.</summary>
    public event Action<BookPlace>? Jumped;
    /// <summary>Right click, or a finger held: where (in the window).</summary>
    public event Action<Point>? MenuWanted;

    public PdfBookView(ReaderWindow w)
    {
        _w = w; ClipToBounds = true; _face.Paint = Paint; Children.Add(_face); Children.Add(_from); Children.Add(_to); RenderOptions.SetBitmapInterpolationMode(_face, BitmapInterpolationMode.MediumQuality);
        _grab = new PageGrab(this, _face) { How = () => _s.Turn, Paper = () => WebBookView.PageBackground(_s.PageTheme), Can = d => _map.Screen + d >= 0 && _map.Screen + d < _map.Screens, Change = d => { _grabbedFrom = _map.Screen; ShowScreen(_map.Screen + d); }, Undo = () => ShowScreen(_grabbedFrom), Under = x => { _slide = x; _face.InvalidateVisual(); } };
        _swipe = new Swiper { Reach = 100_000, Follow = dx => _grab.Move(dx), End = (dir, _) => { if (!_grab.End(dir != 0) && dir != 0) Turn(dir); } };
        _settle.Tick += (_, _) => { _settle.Stop(); _settled = true; _zooming = false; Ask(); };
        _face.SizeChanged += (_, _) => { if (_open) Relayout(); };
        _face.PointerWheelChanged += OnWheel; _face.PointerPressed += OnDown; _face.PointerMoved += OnMove; _face.PointerReleased += OnUp; _face.PointerCaptureLost += (_, _) => { if (_holds) { _holds = _down = false; _grab.End(false); } _moves = false; }; _face.PointerExited += (_, _) => { if (_overBar) { _overBar = false; _face.InvalidateVisual(); } };
        _face.AddHandler(InputElement.PointerTouchPadGestureMagnifyEvent, (_, e) => { e.Handled = true; ZoomAt(Math.Clamp(1 + e.Delta.X, 0.5, 2), e.GetPosition(_face)); });
        foreach (var h in new[] { _from, _to }) WireHandle(h);
        AutomationProperties.SetName(_face, "Pages"); DetachedFromVisualTree += (_, _) => Still();
    }

    public Control Element => this; internal Control Face => _face; internal PageGrab Grab => _grab; internal double PaintMs => _face.Ms; internal PdfPictures? Pictures => _pics; internal Vector Offset => _at; internal PdfLayout Map => _map; internal bool Sharp => _pics is { Busy: false } && _settled && !_glide.Running;
    public int PageCount => _sizes.Count; public Pdf? Document => _pdf;
    public double Progress => _sizes.Count <= 1 ? 1 : _page / (double)(_sizes.Count - 1);
    public string Status => !_map.Column && _map.PagesOf(_map.Screen) is { Second: >= 0 } two ? $"Pages {two.First + 1}–{two.Second + 1} of {_sizes.Count}" : $"Page {_page + 1} of {_sizes.Count}";
    public IReadOnlyList<BookLink> Contents => _contents;
    public BookPlace Place => new() { Page = _page, Fraction = _sizes.Count == 0 ? 0 : _page / (double)_sizes.Count, Within = _map.Column && _sizes.Count > 0 ? Math.Round((_at.Y - _map.TopOf(_page)) / Math.Max(1, _map.HeightOf(_page)), 5) : 0 };

    // ───────── opening ─────────

    public Task OpenAsync(BookEntry book, ReaderSettings s) => OpenAsync(book, s, null);
    /// <summary>Opens the PDF; a missing or wrong password throws <see cref="UnauthorizedAccessException"/>.</summary>
    public async Task OpenAsync(BookEntry book, ReaderSettings s, string? password)
    {
        _book = book; _s = s; var place = book.Place; // (being laid out moves it)
        var (pdf, sizes) = await Task.Run(() =>
        {
            var p = Pdf.Open(book.Path) ?? throw new InvalidDataException("This file is damaged, or it isn't a PDF.");
            try
            {
                if (p.Locked && (password is null || !p.Unlock(password))) throw new UnauthorizedAccessException("password");
                if (book.Turns.Count > 0) p.Turn(Turns(book)); int n = p.Count; if (n == 0) throw new InvalidDataException("This PDF has no pages."); var list = new List<Size>(n); for (int i = 0; i < n; i++) { var z = p.SizeOf(i); list.Add(z.Width >= 1 && z.Height >= 1 ? z : list.Count > 0 ? list[^1] : new Size(612, 792)); } if (book.Fields.Count > 0) Refill(p, book); return (p, list);
            }
            catch { p.Dispose(); throw; }
        });
        if (_closed) { pdf.Dispose(); return; }
        _pdf = pdf; _sizes = sizes; _pics = new PdfPictures(pdf, sizes, () => _face.InvalidateVisual()); _words = new PdfWordBook(pdf, Scans, KeepScans); book.PageCount = sizes.Count; _page = Math.Clamp(book.Place.Page, 0, sizes.Count - 1); _open = true; RefreshMarks();
        Apply(s); GoTo(place);
        _outline = Task.Run(pdf.Outline).ContinueWith(t => { if (_closed || !t.IsCompletedSuccessfully) return; _contents = Links(t.Result); }, TaskScheduler.FromCurrentSynchronizationContext());
        if (book.Cover is null && password is null) _ = Task.Run(() => ReaderLibrary.Shared.PdfCover(book, pdf));
    }
    int _turned; internal PdfWordBook? Words => _words; internal List<BookAnnotation> MarksOn(int page) => _marks?[page].ToList() ?? []; internal List<PdfLink> LinksOn(int page) => _links.GetValueOrDefault(page) ?? [];
    static Func<int, int> Turns(BookEntry book) { var t = new Dictionary<int, int>(book.Turns); int all = t.GetValueOrDefault(-1); return i => (all + t.GetValueOrDefault(i)) % 4; }
    /// <summary>Turns a page (-1: all of them) by quarter turns to the right, here only; the file stays as it is.</summary>
    public void TurnPages(int page, int quarters)
    {
        if (_pdf is not { } pdf || _closed) return; _turned++; Still(); EndTyping(); ClearSelection(); var place = Place; int q = (_book.Turns.GetValueOrDefault(page) + quarters) % 4; if (q == 0) _book.Turns.Remove(page); else _book.Turns[page] = q; pdf.Turn(Turns(_book));
        for (int i = 0; i < _sizes.Count; i++) if (page < 0 || i == page) { if (quarters % 2 != 0) _sizes[i] = new Size(_sizes[i].Height, _sizes[i].Width); _links.Remove(i); _fields.Remove(i); } _linksComing.Clear(); _hit = null;
        // (What was read off a page's picture was read the way it stood then.)
        if (_scans is { } s) { lock (s) foreach (int i in s.Pages.Keys.Where(i => page < 0 || i == page).ToList()) s.Pages.Remove(i); KeepScans(); }
        _pics?.Dispose(); _pics = new PdfPictures(pdf, _sizes, () => _face.InvalidateVisual()); _words = new PdfWordBook(pdf, Scans, KeepScans); _map.Forget(); RefreshMarks(); Relayout(); GoTo(new BookPlace { Page = place.Page }); _face.InvalidateVisual();
    }
    /// <summary>A box on a page (fractions) after quarter turns to the right.</summary>
    internal static AnnotationRect Turned(AnnotationRect r, int q) { var (l, t, e, b) = (r.L, r.T, r.R, r.B); for (int i = 0; i < ((q % 4) + 4) % 4; i++) (l, t, e, b) = (1 - b, l, 1 - t, e); return new AnnotationRect { L = l, T = t, R = e, B = b }; }
    /// <summary>A heading without a page of its own goes to the first one under it that has one.</summary>
    static List<BookLink> Links(List<PdfHeading> all)
    {
        var list = new List<BookLink>(); for (int i = 0; i < all.Count; i++) { var h = all[i]; for (int k = i + 1; h.Page < 0 && k < all.Count && all[k].Depth > all[i].Depth; k++) h = h with { Page = all[k].Page, Top = all[k].Top }; if (h.Page >= 0) list.Add(new BookLink(h.Title, h.Depth, new BookPlace { Page = h.Page, Within = h.Top > 0.02 ? h.Top : 0 }, "pdf")); } return list;
    }
    /// <summary>Waits (briefly) for the contents to be read.</summary>
    public async Task WhenTextReady(int maxMs = 1500) { if (_outline is { IsCompleted: false } o) await Task.WhenAny(o, Task.Delay(maxMs)); }

    public void Apply(ReaderSettings s)
    {
        _s = s; if (!_open) return; Still(); bool was = _map.Count > 0 && _map.Column; var place = Place; if (!s.PdfScroll) _pageZoom = was ? 1 : _pageZoom;
        Background = new SolidColorBrush(WebBookView.PageBackground(s.PageTheme)); if (s.PdfTwo != _map.Two && !s.PdfScroll) _pageZoom = 1;
        Relayout(); if (s.PdfScroll && !was) GoTo(new BookPlace { Page = place.Page });
    }
    byte Colours => (byte)(!_s.PdfDark ? 0 : _s.PageTheme switch { ReadTheme.Dark => 1, ReadTheme.Oled => 2, _ => 0 });
    double Zoom => _s.PdfScroll ? double.IsFinite(_s.PdfZoom) ? Math.Clamp(_s.PdfZoom, MinZoom, MaxZoom) : 1 : _pageZoom;
    double Dpi => TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;

    /// <summary>Lays the pages out again (the window's size, the layout or the zoom changed); what's at <paramref name="around"/> stays there.</summary>
    void Relayout(Point? around = null)
    {
        var view = _face.Bounds.Size; if (view.Width < 2 || !_open) return; var hold = around ?? new Point(view.Width / 2, _s.PdfScroll ? 0 : view.Height / 2); (int Page, double X, double Y)? spot = null;
        if (_map.Count > 0 && _map.Column == _s.PdfScroll) { (int Page, Rect At)? best = null; foreach (var (p, r) in _map.Visible(_at)) if (best is null || Far(r, hold) < Far(best.Value.At, hold)) best = (p, r); if (best is { } b) spot = (b.Page, (hold.X - b.At.X) / b.At.Width, (hold.Y - b.At.Y) / b.At.Height); }
        _map.Set(_sizes, _s.PdfScroll, _s.PdfTwo, Zoom, view, _page);
        if (spot is { } s)
        {
            if (_map.Column) _at = new Vector(PdfLayout.Side + s.X * _map.ColumnWidth - hold.X, _map.TopOf(s.Page) + s.Y * _map.HeightOf(s.Page) - hold.Y);
            else if (_map.Visible(default).FirstOrDefault(v => v.Page == s.Page) is { At.Width: > 0 } v) _at = new Vector(v.At.X + s.X * v.At.Width - hold.X, v.At.Y + s.Y * v.At.Height - hold.Y);
        }
        _at = _map.Clamp(_at); _zooming = true; Settle(); PlaceHandles(); PlaceTyping();
        static double Far(Rect r, Point p) => Math.Max(0, Math.Max(r.Y - p.Y, p.Y - r.Bottom)) + Math.Max(0, Math.Max(r.X - p.X, p.X - r.Right));
    }
    /// <summary>The zoom or place is changing: sharp pieces are drawn once it's still.</summary>
    void Settle() { _settled = false; _settle.Stop(); _settle.Start(); Ask(); _face.InvalidateVisual(); }
    void Still() { _glide.Finish(); _swipe.Stop(); _grab.Stop(); foreach (var t in Children.OfType<PageTurner>().ToList()) t.Off(); _slide = 0; Fingers(); }
    /// <summary>A page at a time, a finger holds the page itself; in the column it scrolls.</summary>
    void Fingers() => Touch.SetFingers(_face, _s.PdfScroll ? null! : () => { _down = false; _grab.End(false); });

    // ───────── what to draw ─────────

    (int W, int H, Rect At) Snap(int page, Rect r) { double k = Dpi; int w = Math.Max(1, (int)Math.Round(r.Width * k)), h = Math.Max(1, (int)Math.Round(w * _sizes[page].Height / _sizes[page].Width)); return (w, h, new Rect(Math.Round(r.X * k) / k, Math.Round(r.Y * k) / k, w / k, h / k)); }
    PdfPictures.Piece Coarse(int page, byte c) { var z = _sizes[page]; int w = (int)Math.Clamp(600 * Math.Min(1, Math.Sqrt(z.Width / z.Height * 1.4)), 8, 900); return new(page, w, Math.Max(1, (int)Math.Min(4000, Math.Round(w * z.Height / z.Width))), new PixelRect(0, 0, w, Math.Max(1, (int)Math.Min(4000, Math.Round(w * z.Height / z.Width)))), c); }

    /// <summary>Tells the pictures what's wanted: what's on screen (coarse first when there's nothing), sharp, then what comes next.</summary>
    void Ask()
    {
        if (_pics is null || _closed || _face.Bounds.Width < 2) return; var c = Colours; double k = Dpi; var want = new List<PdfPictures.Piece>(); var sharp = new List<PdfPictures.Piece>(); var view = _face.Bounds.Size; var seen = _map.Visible(_at).ToList();
        foreach (var (p, r) in seen) if (!_pics.Of(p, c).Any()) want.Add(Coarse(p, c));
        if (_settled || !_zooming && !_pics.Busy) foreach (var (p, r) in seen) Sharp(p, r, sharp, 0);
        want.AddRange(sharp);
        if (_settled)
        {
            if (_map.Column) foreach (var (p, r) in _map.Visible(_at, view.Height).Where(v => seen.All(s => s.Page != v.Page)).OrderBy(v => v.Page < _page)) { want.Add(Coarse(p, c)); if (Zoom <= 2) Sharp(p, r, want, view.Height); }
            else foreach (int d in new[] { 1, -1 }) if (_map.Screen + d >= 0 && _map.Screen + d < _map.Screens) { var (a, b) = _map.PagesOf(_map.Screen + d); foreach (int p in new[] { a, b }) if (p >= 0) { want.Add(Coarse(p, c)); if (seen.Count > 0 && Zoom <= 1.001) { double h = seen[0].At.Height; if (seen.Count == 1 && b < 0) { double f = Math.Min((view.Width - 32) / _sizes[p].Width, (view.Height - 100) / _sizes[p].Height); Sharp(p, new Rect(0, 0, _sizes[p].Width * f, _sizes[p].Height * f), want, 0); } else Sharp(p, new Rect(0, 0, h * _sizes[p].Width / _sizes[p].Height, h), want, 0); } } }
            foreach (var (p, _) in seen) { NeedLinks(p); NeedFields(p); }
        }
        _pics.Want(want);
        void Sharp(int page, Rect r, List<PdfPictures.Piece> into, double margin)
        {
            var (w, h, at) = Snap(page, r); var see = new PixelRect((int)((0 - at.X) * k), (int)((-margin - at.Y) * k), (int)(view.Width * k) + 2, (int)((view.Height + 2 * margin) * k) + 2); foreach (var piece in PdfPictures.Cut(page, w, h, see, c)) if (into.Count < 200) into.Add(piece);
        }
    }

    static readonly IBrush Hit = new SolidColorBrush(Color.FromArgb(0x70, 0xFF, 0xD6, 0x0A)).ToImmutable(), Chosen = new SolidColorBrush(Color.FromArgb(0x55, 0x0A, 0x84, 0xFF)).ToImmutable(), Said = new SolidColorBrush(Color.FromArgb(0x58, 0xFF, 0x95, 0x00)).ToImmutable();
    static readonly Dictionary<string, IBrush> Inks = HighlightColors.All.ToDictionary(c => c.Name, c => { var k = Color.Parse(c.Hex); return (IBrush)new SolidColorBrush(Color.FromArgb(0x66, k.R, k.G, k.B)).ToImmutable(); });
    static readonly IBrush Soft = new SolidColorBrush(Color.FromRgb(24, 24, 24)).ToImmutable();

    void Paint(DrawingContext dc)
    {
        var all = new Rect(_face.Bounds.Size); dc.FillRectangle(Background ?? Brushes.White, all); if (_pics is null || _closed) return; var c = Colours; var paper = c == 0 ? Brushes.White : c == 1 ? Soft : Brushes.Black;
        bool light = _s.PageTheme is ReadTheme.Light or ReadTheme.Sepia; var shadow = new BoxShadows(new BoxShadow { Blur = 14, OffsetY = 2, Color = Color.FromArgb((byte)(light ? 0x38 : 0x80), 0, 0, 0) }); var edge = c == 2 ? new Pen(new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)), 1) : null; bool missing = false;
        using (_map.Column ? default : dc.PushTransform(Matrix.CreateTranslation(_slide, 0)))
            foreach (var (p, r) in _map.Visible(_at))
            {
                var (w, h, at) = Snap(p, r); dc.DrawRectangle(paper, edge, at, 0, 0, shadow); bool whole = true; var pieces = new List<PdfPictures.Piece>(); double k = Dpi; var see = new PixelRect((int)(-at.X * k), (int)(-at.Y * k), (int)(all.Width * k) + 2, (int)(all.Height * k) + 2);
                foreach (var piece in PdfPictures.Cut(p, w, h, see, c)) { pieces.Add(piece); whole &= _pics.Get(piece) is not null; }
                using (dc.PushClip(at))
                {
                    if (!whole) { missing = true; foreach (var (o, pic) in _pics.Of(p, c)) if (o.W != w) dc.DrawImage(pic, new Rect(pic.Size), new Rect(at.X + o.Part.X * at.Width / o.W, at.Y + o.Part.Y * at.Height / o.H, o.Part.Width * at.Width / o.W, o.Part.Height * at.Height / o.H)); }
                    foreach (var piece in pieces) if (_pics.Get(piece) is { } pic) dc.DrawImage(pic, new Rect(pic.Size), new Rect(at.X + piece.Part.X / k, at.Y + piece.Part.Y / k, piece.Part.Width / k, piece.Part.Height / k));
                    if (_fields.TryGetValue(p, out var fields)) foreach (var f in fields) Box(at, f.Box.Left, f.Box.Top, f.Box.Right, f.Box.Bottom, FieldInk, 0);
                    if (_marks is not null) foreach (var a in _marks[p]) { foreach (var b in a.Rects) Box(at, b.L, b.T, b.R, b.B, Inks.GetValueOrDefault(a.Color) ?? Inks[HighlightColors.Default], 1); if (a.Note.Trim().Length > 0 && a.Rects.Count > 0) Note(at, a.Rects[^1], a.Color); }
                    if (Part(p) is { } sel && _words?.Now(p) is { } page) foreach (var b in SelBoxes(p, page, sel)) Box(at, b.Left, b.Top, b.Right, b.Bottom, Chosen, 1);
                    if (_said is { } said && said.Page == p) foreach (var b in said.Boxes) Box(at, b.Left, b.Top, b.Right, b.Bottom, Said, 1);
                    if (_hit is { } hit && hit.Page == p) foreach (var b in hit.Boxes) Box(at, b.Left, b.Top, b.Right, b.Bottom, Hit, 2);
                }
            }
        if (missing && _settled && !_pics.Busy) Dispatcher.UIThread.Post(Ask, DispatcherPriority.Background);
        if (_map.Column && Bar() is { } bar) { var ink = WebBookView.PageForeground(_s.PageTheme); dc.DrawRectangle(new SolidColorBrush(Color.FromArgb((byte)(_barDrag ? 0xA0 : _overBar ? 0x78 : 0x48), ink.R, ink.G, ink.B)), null, _overBar || _barDrag ? bar : new Rect(bar.X + 3, bar.Y, bar.Width - 3, bar.Height), 4, 4); }
        void Box(Rect at, double l, double t, double r, double b, IBrush ink, double pad) => dc.DrawRectangle(ink, null, new Rect(at.X + l * at.Width - pad, at.Y + t * at.Height - pad, Math.Max(2, (r - l) * at.Width + 2 * pad), Math.Max(2, (b - t) * at.Height + 2 * pad)), 2, 2);
        void Note(Rect at, AnnotationRect r, string colour) => dc.DrawEllipse(new SolidColorBrush(Color.Parse(HighlightColors.Hex(colour))), new Pen(Brushes.White, 1.5), new Point(at.X + r.R * at.Width + 4, at.Y + r.T * at.Height), 4.5, 4.5);
    }

    // ───────── moving ─────────

    void MoveTo(Vector to)
    {
        to = _map.Clamp(to); if (to == _at) return; _at = to; if (_map.Column) Track(); Settle(); PlaceHandles(); PlaceTyping();
    }
    void Track() { int p = _map.PageAt(_at.Y + _face.Bounds.Height * 0.4); bool other = p != _page; _page = p; AutomationProperties.SetName(_face, Status); if (other) Moved?.Invoke(); else Scrolled?.Invoke(); }
    /// <summary>Moved within the page (only for remembering the exact place).</summary>
    public event Action? Scrolled;
    void Glide(double to) { double from = _at.Y; to = _map.Clamp(new Vector(_at.X, to)).Y; if (Math.Abs(to - from) < 1) return; _glide.Run(Anim.Reduced ? 0 : 220, t => MoveTo(new Vector(_at.X, from + (to - from) * Anim.Decelerate.Ease(t)))); }

    public void Next() { if (!_open) return; if (_map.Column) Glide((_glide.Running ? _at.Y : _at.Y) + _face.Bounds.Height * 0.85); else Turn(1); }
    public void Prev() { if (!_open) return; if (_map.Column) Glide(_at.Y - _face.Bounds.Height * 0.85); else Turn(-1); }
    /// <summary>The arrow keys up and down: a few lines when there's more to see that way. False when there isn't.</summary>
    public bool Line(int dir) { if (_map.Extent.Height <= _face.Bounds.Height + 1) return false; var before = _at; Glide(_at.Y + dir * 90); return _glide.Running || _at != before; }

    void Turn(int dir)
    {
        _grab.Stop(); int to = _map.Screen + dir; if (to < 0 || to >= _map.Screens) { if (dir > 0) _w.EndOfBook(); return; }
        void Change() { ShowScreen(to); if (dir < 0 && _pageZoom > 1.001) _at = _map.Clamp(new Vector(_at.X, double.MaxValue / 4)); }
        if (_s.Turn == PageTurn.None || !PageTurner.CanAnimate || PageTurner.Capture(_face) is not { } pic) { Change(); return; }
        bool curl = _s.Turn == PageTurn.Curl; var t = PageTurner.Lay(this, pic, dir, WebBookView.PageBackground(_s.PageTheme), curl, curl ? null : x => { _slide = x; _face.InvalidateVisual(); }); Change(); Dispatcher.UIThread.Post(() => t.Go(), DispatcherPriority.Background);
    }
    void ShowScreen(int screen) { EndTyping(); _map.Turn(screen); _page = _map.PagesOf(screen).First; _hit = null; if (_sel is not null) ClearSelection(); _at = _map.Clamp(new Vector(_at.X, 0)); AutomationProperties.SetName(_face, Status); Settle(); _settle.Stop(); _settled = true; Ask(); Moved?.Invoke(); }

    public void GoToPage(int page) => ShowPage(page, 0, true);
    void ShowPage(int page, double within, bool exact)
    {
        if (!_open || _sizes.Count == 0) return; page = Math.Clamp(page, 0, _sizes.Count - 1); Still();
        if (!_map.Column) { ShowScreen(_map.ScreenOf(page)); _page = page; Moved?.Invoke(); return; }
        double y = _map.TopOf(page) + within * _map.HeightOf(page) - (exact ? 58 : _face.Bounds.Height / 3); _at = _map.Clamp(new Vector(_at.X, y)); _page = page; Settle(); _settle.Stop(); _settled = true; Ask(); PlaceHandles(); Moved?.Invoke();
    }
    public void GoTo(BookPlace place) { if (!_open) return; if (_map.Column && place.Within != 0) { int p = Math.Clamp(place.Page, 0, _sizes.Count - 1); Still(); _at = _map.Clamp(new Vector(_at.X, _map.TopOf(p) + Math.Clamp(place.Within, -3, 3) * _map.HeightOf(p))); _page = p; Settle(); Moved?.Invoke(); } else ShowPage(place.Page, 0, true); }
    /// <summary>A contents entry: its page, and how far down it the heading is.</summary>
    public void GoToLink(BookLink l) => ShowPage(l.Place.Page, l.Place.Within, true);
    public void GoToProgress(double f) => ShowPage((int)Math.Round(f * Math.Max(0, _sizes.Count - 1)), 0, true);

    // ───────── zoom ─────────

    public void ZoomBy(double k) => ZoomAt(k, new Point(_face.Bounds.Width / 2, _face.Bounds.Height / 2));
    void ZoomAt(double k, Point at)
    {
        if (!_open || !(k > 0)) return; _glide.Stop(); double z = Zoom * k; if (Math.Abs(z - 1) < 0.02 && k < 1 && Zoom > 1) z = 1;
        if (_s.PdfScroll) { z = Math.Clamp(z, MinZoom, MaxZoom); if (z == Zoom) return; _s.PdfZoom = z; ZoomChanged?.Invoke(); } else { z = Math.Clamp(z, 1, MaxZoom); if (z == _pageZoom) return; _pageZoom = z; }
        Relayout(at); if (_map.Column) Track();
    }
    public void ZoomReset() { if (Zoom != 1) ZoomAt(1 / Zoom, new Point(_face.Bounds.Width / 2, _face.Bounds.Height / 2)); }
    public double CurrentZoom => Zoom;

    // ───────── pointer ─────────

    bool _down, _dragged, _overBar, _barDrag, _holds, _moves; readonly Flick _flick = new(); Vector _atDown; Point _downAt; double _barFrom; int _clicks; DispatcherTimer? _tap;

    Rect? Bar() { double vh = _face.Bounds.Height, eh = _map.Extent.Height; if (eh <= vh + 1) return null; double track = vh - 60 - 12, h = Math.Max(36, track * vh / eh), y = 60 + (track - h) * _at.Y / (eh - vh); return new Rect(_face.Bounds.Width - 11, y, 8, h); }

    void OnWheel(object? s, PointerWheelEventArgs e)
    {
        if (!_open) return; e.Handled = true; var by = e.Delta * 50; if (e.KeyModifiers.HasFlag(KeyModifiers.Meta) || e.KeyModifiers.HasFlag(KeyModifiers.Control)) { ZoomAt(Math.Pow(1.0025, by.Y), e.GetPosition(_face)); return; }
        if (_auto && !_autoPaused) { _wheelAuto += by.Y; if (Math.Abs(_wheelAuto) > 60) { _autoSpeed = AutoScrollMath.AfterSwipe(_autoSpeed, _wheelAuto); _wheelAuto = 0; AutoChanged?.Invoke(); } return; }
        // A page (or column) bigger than the window moves under the fingers; otherwise they turn the page.
        if (_map.Column || _pageZoom > 1.001) { _glide.Stop(); MoveTo(_at - by); } else _swipe.Wheel(by, e.Timestamp);
    }
    double _wheelAuto;

    /// <summary>The page under a point, and where on it (0 – 1).</summary>
    (int Page, Point F)? PageAt(Point p, bool near = false)
    {
        (int, Point)? best = null; double far = double.MaxValue; foreach (var (i, r) in _map.Visible(_at)) { double d = Math.Max(0, Math.Max(r.Y - p.Y, p.Y - r.Bottom)) + Math.Max(0, Math.Max(r.X - p.X, p.X - r.Right)); if (d < far && (near || d == 0)) { far = d; best = (i, new Point((p.X - r.X) / r.Width, (p.Y - r.Y) / r.Height)); } } return best;
    }
    PdfLink? LinkAt(Point p) => PageAt(p) is { } at && _links.TryGetValue(at.Page, out var l) ? l.FirstOrDefault(k => k.Box.Contains(at.F)) : null;
    BookAnnotation? MarkAt(Point p) => PageAt(p) is { } at && _marks is not null ? _marks[at.Page].FirstOrDefault(a => a.Rects.Any(r => at.F.X >= r.L - 0.005 && at.F.X <= r.R + 0.005 && at.F.Y >= r.T - 0.004 && at.F.Y <= r.B + 0.004)) : null;
    /// <summary>The character right under a point (-1: none).</summary>
    int CharAt(Point p, out int page) { page = -1; if (PageAt(p) is not { } at || _words?.Now(at.Page) is not { Boxes.Length: > 0 } w) return -1; page = at.Page; int i = PdfGeometry.Nearest(w.Boxes, at.F.X, at.F.Y); if (i < 0) return -1; var b = w.Boxes[i]; double h = Math.Max(b.Height, 0.004); return at.F.Y >= b.Top - h * 0.3 && at.F.Y <= b.Bottom + h * 0.3 && at.F.X >= b.Left - h * 1.2 && at.F.X <= b.Right + h * 1.2 ? i : -1; }

    void OnDown(object? s, PointerPressedEventArgs e)
    {
        if (!_open) return; EndTyping(); var at = e.GetPosition(_face); var kind = e.GetCurrentPoint(_face).Properties; _face.Focus(); _glide.Stop();
        if (kind.IsRightButtonPressed) { e.Handled = true; RightClick(at); return; }
        if (!kind.IsLeftButtonPressed) return; e.Handled = true; _tap?.Stop(); _down = true; _dragged = false; _downAt = at; _clicks = e.ClickCount; _holds = _moves = false; _atDown = _at; _flick.Start(at);
        if (_map.Column && Bar() is { } bar && at.X >= bar.X - 6) { if (!bar.Inflate(new Thickness(6, 4)).Contains(at)) BarTo(at.Y - bar.Height / 2); _barDrag = true; _barFrom = at.Y - (Bar()?.Y ?? 0); e.Pointer.Capture(_face); return; }
        e.Pointer.Capture(_face); if (PageAt(at) is { } p) _ = _words!.Get(p.Page);
        if (_clicks is 2 or 3) { _dragged = true; Twice(at, _clicks == 3); }
        else if (e.KeyModifiers.HasFlag(KeyModifiers.Shift) && _sel is { } sel && PageAt(at, true) is { } to) { _dragged = true; _ = Stretch(sel.A, to); }
    }
    /// <summary>Two clicks: the word (three: the line), or beside the text closer and back. The page's words may still have to be read.</summary>
    async void Twice(Point at, bool line)
    {
        int turn = ++_twice; if (PageAt(at) is { } p) await _words!.Get(p.Page); if (_closed || turn != _twice) return; if (CharAt(at, out int page) is var i && i >= 0) { Choose(page, i, line); return; } if (line || LinkAt(at) is not null || MarkAt(at) is not null) return; if (Math.Abs(Zoom - 1) > 0.05) ZoomReset(); else ZoomAt(2.5, at);
    }
    int _twice;
    void BarTo(double y) { double vh = _face.Bounds.Height, eh = _map.Extent.Height; if (Bar() is not { } b) return; double track = vh - 72 - b.Height; MoveTo(new Vector(_at.X, (y - 60) / Math.Max(1, track) * (eh - vh))); }

    void OnMove(object? s, PointerEventArgs e)
    {
        if (!_open) return; var at = e.GetPosition(_face); if (_barDrag) { BarTo(at.Y - _barFrom); return; }
        if (!_down)
        {
            bool bar = _map.Column && Bar() is { } b && at.X >= b.X - 4; if (bar != _overBar) { _overBar = bar; _face.InvalidateVisual(); }
            var cur = bar ? null : FieldAt(at) is { } field ? field.Kind == PdfFieldKind.Text ? Cursors.IBeam : Cursors.Hand : LinkAt(at) is not null || MarkAt(at) is not null ? Cursors.Hand : CharAt(at, out _) >= 0 ? Cursors.IBeam : null; if (_face.Cursor != cur) _face.Cursor = cur; if (_settled && PageAt(at) is { } p && _words!.Now(p.Page) is null) _ = _words.Get(p.Page); return;
        }
        if (_holds || _moves) { _flick.Move(at); if (_holds) _grab.Move(at.X - _downAt.X, _downAt.X); else MoveTo(_atDown - (at - _downAt)); return; }
        if (_dragged && _sel is null || !_dragged && ((Vector)(at - _downAt)).Length < 5 || _clicks > 1) return;
        // A finger, or the pointer beside the words, holds the page: it turns with it, or (zoomed in) moves about.
        if (!_dragged && _sel is null && (e.Pointer.Type == PointerType.Touch || CharAt(_downAt, out _) < 0))
        {
            var d = at - _downAt; if (!_map.Column && _pageZoom <= 1.001) { if (Math.Abs(d.X) <= Math.Abs(d.Y)) { if (e.Pointer.Type == PointerType.Touch) return; } else { _dragged = _holds = true; _grab.Move(d.X, _downAt.X); return; } }
            else if (_map.Extent.Width > _face.Bounds.Width + 1 || _map.Extent.Height > _face.Bounds.Height + 1) { _dragged = _moves = true; _face.Cursor = Cursors.SizeAll; MoveTo(_atDown - d); return; }
        }
        // Dragging over words selects them, in every layout; near the top or bottom of the window the column goes along.
        if (!_dragged) { _dragged = true; if (PageAt(_downAt, true) is not { } a) return; _anchor = a; }
        if (_anchor is { } from && PageAt(at, true) is { } to) _ = Pick(from, to);
        if (_map.Column) { double pull = at.Y < 70 ? at.Y - 70 : at.Y > _face.Bounds.Height - 40 ? at.Y - _face.Bounds.Height + 40 : 0; if (pull != 0) { MoveTo(_at + new Vector(0, Math.Clamp(pull, -60, 60) * 0.35)); } }
    }
    void OnUp(object? s, PointerReleasedEventArgs e)
    {
        if (!_down) return; _down = false; bool held = _holds, moved = _moves; _holds = _moves = false; e.Pointer.Capture(null); (_holds, _moves) = (held, moved); e.Handled = true; if (_barDrag) { _barDrag = false; _face.InvalidateVisual(); return; }
        if (_holds) { _holds = false; double by = e.GetPosition(_face).X - _downAt.X; int dir = _flick.Turns(by, _face.Bounds.Width); if (!_grab.End(dir != 0) && dir != 0) Turn(dir); return; }
        if (_moves) { _moves = false; _face.Cursor = null; var v = _flick.Speed; if (v.Length > 0.25 && !Anim.Reduced) { var a = _at; _glide.Run(420, t => MoveTo(a - v * 200 * Anim.Decelerate.Ease(t))); } return; }
        if (_dragged || _clicks > 1) return; var at = e.GetPosition(_face);
        if (_auto) { _autoPaused = !_autoPaused; AutoChanged?.Invoke(); return; }
        if (_sel is not null) { ClearSelection(); return; }
        if (FieldAt(at) is { } field) { Tapped(field); return; }
        if (LinkAt(at) is { } link) { Follow(link); return; } if (MarkAt(at) is { } m) { HighlightTapped?.Invoke(m.Id); return; }
        // A moment to see whether it's a double click.
        _tap?.Stop(); _tap = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(260) }; _tap.Tick += (_, _) => { _tap!.Stop(); if (!_closed) Tap(at); }; _tap.Start();
    }
    void Tap(Point p) { double x = p.X / Math.Max(1, _face.Bounds.Width), edge = _pageZoom > 1.001 ? 0.12 : 0.25; if (_map.Column) CenterTapped?.Invoke(); else if (x < edge) Prev(); else if (x > 1 - edge) Next(); else CenterTapped?.Invoke(); }
    void RightClick(Point at)
    {
        async void Go() { if (_sel is null && PageAt(at) is { } p) { await _words!.Get(p.Page); if (_closed) return; if (CharAt(at, out int page) is var i && i >= 0) { Choose(page, i, false); _handles = true; PlaceHandles(); } } MenuWanted?.Invoke(at); }
        Go();
    }

    void NeedLinks(int page) { if (_links.ContainsKey(page) || !_linksComing.Add(page) || _pdf is not { } pdf) return; int turned = _turned; Task.Run(() => pdf.LinksOf(page)).ContinueWith(t => { if (turned != _turned) return; _linksComing.Remove(page); if (!_closed) _links[page] = t.IsCompletedSuccessfully ? t.Result : []; }, TaskScheduler.FromCurrentSynchronizationContext()); }
    void Follow(PdfLink l)
    {
        if (l.Url is { } u) { if (u.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || u.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || u.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)) _w.OpenOutside(u); else Failed?.Invoke("This link leads to something that isn't a web page, so it wasn't opened."); return; }
        var from = Place; ShowPage(l.Page, l.Top > 0.02 ? l.Top : 0, true); Jumped?.Invoke(from);
    }

    // ───────── selecting ─────────

    /// <summary>What's selected: from a character to a character (both included), maybe over several pages. A is where it began.</summary>
    sealed record Selection((int Page, Point F) A, (int Page, int I) From, (int Page, int I) To);
    Selection? _sel; (int Page, Point F)? _anchor; int _pick; bool _handles; readonly Dictionary<int, List<PageRect>> _selBoxes = new();
    public bool HasSelection => _sel is not null;
    (int Start, int End)? Part(int page) { if (_sel is not { } s || page < s.From.Page || page > s.To.Page) return null; return (page == s.From.Page ? s.From.I : 0, page == s.To.Page ? s.To.I + 1 : int.MaxValue); }
    List<PageRect> SelBoxes(int p, PdfWordBook.Page page, (int Start, int End) part) { if (!_selBoxes.TryGetValue(p, out var b)) _selBoxes[p] = b = LineBoxes(p, page, part.Start, part.End); return b; }
    /// <summary>One box a line; on a page turned by hand the lines are found as the file has them.</summary>
    List<PageRect> LineBoxes(int p, PdfWordBook.Page page, int start, int end)
    {
        int q = _book.TurnOf(p); if (q == 0) return PdfWordBook.Boxes(page, start, end); static PageRect To(PageRect r, int q) { var t = Turned(new AnnotationRect { L = r.Left, T = r.Top, R = r.Right, B = r.Bottom }, q); return new(t.L, t.T, t.R, t.B); }
        return PdfGeometry.Lines(Enumerable.Range(start, Math.Max(0, Math.Min(end, page.Boxes.Length) - start)).Select(i => page.Boxes[i]).Where(b => b.Width > 0 && b.Height > 0).Select(b => To(b, -q))).Select(b => To(b, q)).ToList();
    }
    static string Cut(PdfWordBook.Page w, (int Start, int End) part) { int a = Math.Clamp(part.Start, 0, w.Text.Length), b = Math.Clamp(part.End, a, w.Text.Length); return w.Text[a..b].Trim(); }
    public string SelectedText { get { if (_sel is not { } s) return ""; var all = new List<string>(); for (int p = s.From.Page; p <= s.To.Page; p++) if (_words!.Now(p) is { } w && Part(p) is { } part) all.Add(Cut(w, part)); return string.Join(" ", all.Where(t => t.Length > 0)); } }

    Task Stretch((int Page, Point F) from, (int Page, Point F) to) => Pick(from, to);
    async Task Pick((int Page, Point F) a, (int Page, Point F) b)
    {
        int v = ++_pick; int lo = Math.Min(a.Page, b.Page), hi = Math.Max(a.Page, b.Page); if (hi - lo > 30) return; for (int p = lo; p <= hi; p++) await _words!.Get(p); if (v != _pick || _closed) return;
        int i = PdfGeometry.Nearest(_words!.Now(a.Page)?.Boxes ?? [], a.F.X, a.F.Y), k = PdfGeometry.Nearest(_words.Now(b.Page)?.Boxes ?? [], b.F.X, b.F.Y);
        if (i < 0 || k < 0) { if (lo == hi && !_told) { _told = true; Failed?.Invoke("There are no words here to select: this page is a picture."); } return; }
        var (f, t) = (a.Page, i).CompareTo((b.Page, k)) <= 0 ? ((a.Page, i), (b.Page, k)) : ((b.Page, k), (a.Page, i)); Set(new Selection(a, f, t));
    }
    bool _told;
    void Choose(int page, int i, bool line)
    {
        if (_words?.Now(page) is not { } w) return; int a = i, b = i;
        if (line) { double mid = (w.Boxes[i].Top + w.Boxes[i].Bottom) / 2; bool Same(int c) => w.Boxes[c].Height <= 0 || mid > w.Boxes[c].Top && mid < w.Boxes[c].Bottom; while (a > 0 && Same(a - 1)) a--; while (b + 1 < w.Boxes.Length && Same(b + 1)) b++; while (a < b && w.Boxes[a].Height <= 0) a++; while (b > a && w.Boxes[b].Height <= 0) b--; }
        else { bool Word(int c) => char.IsLetterOrDigit(w.Text[c]) || w.Text[c] is '\'' or '’' or '-' or '\u00AD'; if (Word(i)) { while (a > 0 && Word(a - 1)) a--; while (b + 1 < w.Text.Length && Word(b + 1)) b++; } }
        var r = w.Boxes[a]; Set(new Selection((page, new Point(r.Left, (r.Top + r.Bottom) / 2)), (page, a), (page, b)));
    }
    /// <summary>Everything on the page (⌘A).</summary>
    public async void SelectPage() { if (!_open) return; int p = _page; var w = await _words!.Get(p); if (_closed || w.Text.Length == 0) return; Set(new Selection((p, default), (p, 0), (p, w.Text.Length - 1))); }
    internal void SelectWords(int page, int a, int b) => Set(new Selection((page, default), (page, a), (page, b - 1)));
    void Set(Selection s) { if (_sel?.From == s.From && _sel.To == s.To) return; _sel = s; _selBoxes.Clear(); _face.InvalidateVisual(); PlaceHandles(); SelectionChanged?.Invoke(SelectedText is { Length: > 0 } t ? t : null); }
    public void ClearSelection() { _pick++; _handles = false; bool had = _sel is not null; _sel = null; _selBoxes.Clear(); PlaceHandles(); if (!had) return; _face.InvalidateVisual(); SelectionChanged?.Invoke(null); }

    // The two round handles for fingers (after holding on a word).
    readonly Border _from = Handle(), _to = Handle();
    static Border Handle() { var b = new Border { Width = 40, Height = 40, Background = Brushes.Transparent, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, IsVisible = false, ZIndex = 3, Child = new Border { Width = 16, Height = 16, CornerRadius = new CornerRadius(8), Background = new SolidColorBrush(Color.FromRgb(0x0A, 0x84, 0xFF)), BorderBrush = Brushes.White, BorderThickness = new Thickness(2), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } }; Touch.SetDrags(b, true); AutomationProperties.SetName(b, "Selection handle"); return b; }
    void WireHandle(Border h)
    {
        bool on = false; h.PointerPressed += (_, e) => { on = true; e.Pointer.Capture(h); e.Handled = true; };
        h.PointerMoved += (_, e) => { if (!on || _sel is not { } s || _words is null) return; e.Handled = true; var p = e.GetPosition(_face) - new Vector(0, h == _from ? -10 : 10); if (PageAt(p, true) is not { } to) return; var keep = h == _from ? s.To : s.From; if (_words.Now(keep.Page) is not { } w || keep.I >= w.Boxes.Length) return; var b = w.Boxes[keep.I]; _ = Pick((keep.Page, new Point((b.Left + b.Right) / 2, (b.Top + b.Bottom) / 2)), to); };
        h.PointerReleased += (_, e) => { on = false; e.Pointer.Capture(null); e.Handled = true; };
    }
    void PlaceHandles()
    {
        foreach (var (h, end) in new[] { (_from, false), (_to, true) })
        {
            h.IsVisible = false; if (!_handles || _sel is not { } s) continue; var (page, i) = end ? s.To : s.From; if (_words?.Now(page) is not { } w) continue; while (i > 0 && i < w.Boxes.Length && w.Boxes[i].Height <= 0) i += end ? -1 : 1; if (i < 0 || i >= w.Boxes.Length) continue; var b = w.Boxes[i];
            foreach (var (p, r) in _map.Visible(_at)) if (p == page) { h.Margin = new Thickness(r.X + (end ? b.Right : b.Left) * r.Width - 20, r.Y + (end ? b.Bottom : b.Top) * r.Height + (end ? -10 : -30), 0, 0); h.IsVisible = true; }
        }
    }

    // ───────── highlights ─────────

    public void RefreshMarks() { _marks = _book?.Highlights.Where(a => a.Page >= 0).Select(a => { int q = _book.TurnOf(a.Page); if (q == 0) return a; var c = a.Clone(); c.Rects = a.Rects.Select(r => Turned(r, q)).ToList(); return c; }).ToLookup(a => a.Page); _face.InvalidateVisual(); }
    /// <summary>Highlights what's selected: one highlight for each page it's on.</summary>
    public BookAnnotation? HighlightSelection(string color)
    {
        if (_sel is not { } s || _words is null) return null; BookAnnotation? first = null; var now = DateTime.UtcNow;
        for (int p = s.From.Page; p <= s.To.Page; p++)
        {
            if (_words.Now(p) is not { } w || Part(p) is not { } part) continue; int a = Math.Clamp(part.Start, 0, w.Text.Length), b = Math.Clamp(part.End, a, w.Text.Length); var quote = w.Text[a..b].Trim(); var boxes = LineBoxes(p, w, a, b); if (quote.Length == 0 || boxes.Count == 0) continue;
            var h = new BookAnnotation { Chapter = -1, Page = p, Quote = quote, Prefix = w.Text[Math.Max(0, a - 32)..a], Suffix = w.Text[b..Math.Min(w.Text.Length, b + 32)], Offset = a, Rects = boxes.Select(r => Turned(new AnnotationRect { L = r.Left, T = r.Top, R = r.Right, B = r.Bottom }, -_book.TurnOf(p))).ToList(), Color = color, Label = $"Page {p + 1}", Created = now, Modified = now };
            _book.Annotations.Add(h); first ??= h;
        }
        ClearSelection(); RefreshMarks(); return first;
    }
    public void GoToAnnotation(BookAnnotation a) { if (a.Page < 0) return; if (_map.Column && a.Rects.Count > 0) ShowPage(a.Page, Turned(a.Rects[0], _book.TurnOf(a.Page)).T, false); else ShowPage(a.Page, 0, true); }

    // ───────── search ─────────

    /// <summary>After a search that found nothing: no page has any text (a scan).</summary>
    public bool LooksScanned { get; private set; }
    public Task<List<BookHit>>? Search(string query, CancellationToken stop) { return _words is null ? null : Go(); async Task<List<BookHit>> Go() { var (hits, any) = await _words.Find(query, _sizes.Count, stop); LooksScanned = !any; return hits; } }
    public async void GoToHit(BookHit hit)
    {
        int page = hit.Place.Page; if (!_open || page < 0 || page >= _sizes.Count) return; var w = await _words!.Get(page); if (_closed) return;
        var found = BookText.Find(w.Text, hit.Query, hit.Nth + 1); var boxes = found.Count == 0 ? [] : LineBoxes(hit.Place.Page, w, found[^1].Index, found[^1].Index + hit.Query.Length);
        if (boxes.Count > 0 && _map.Column) ShowPage(page, boxes[0].Top, false); else ShowPage(page, 0, true); _hit = (page, boxes); _face.InvalidateVisual();
    }

    // ───────── reading along ─────────

    bool _auto, _autoPaused; double _autoSpeed = AutoScrollMath.Default; DispatcherTimer? _autoTimer; long _autoLast;
    public bool AutoScrolling => _auto; public bool AutoPaused => _autoPaused; public double AutoSpeed => _autoSpeed; internal bool Ticking => _autoTimer is { IsEnabled: true };
    public void SetAuto(bool on, double speed, bool paused) { _auto = on; _autoSpeed = AutoScrollMath.Clamp(speed); _autoPaused = paused; RunAuto(); }
    /// <summary>The timer only runs while the page moves and can be seen.</summary>
    public void RunAuto()
    {
        bool run = _auto && !_autoPaused && !_closed && _map.Column && _w.Seen; if (!run) { _autoTimer?.Stop(); return; } if (_autoTimer is { IsEnabled: true }) return; _autoLast = System.Diagnostics.Stopwatch.GetTimestamp();
        if (_autoTimer is null) { _autoTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) }; _autoTimer.Tick += (_, _) => { double dt = Math.Min(0.1, System.Diagnostics.Stopwatch.GetElapsedTime(_autoLast).TotalSeconds); _autoLast = System.Diagnostics.Stopwatch.GetTimestamp(); var before = _at; MoveTo(_at + new Vector(0, _autoSpeed * dt)); if (_at == before) { _autoPaused = true; _autoTimer!.Stop(); AutoChanged?.Invoke(); } }; } _autoTimer.Start();
    }

    // ───────── reading aloud, thumbnails, printing ─────────

    /// <summary>The words of the page you're on.</summary>
    public async Task<string> TextHere() => _open ? (await _words!.Get(_page)).Text : "";
    int _saying = -1; (int Page, List<PageRect> Boxes)? _said;
    public async Task<(string Text, int From)?> SpokenHere() { if (!_open) return null; int p = _sel?.From.Page ?? _page, from = _sel?.From.I ?? 0; var w = await _words!.Get(p); _saying = p; return _closed ? null : (w.Text, from); }
    public async Task<(string Text, int From)?> SpokenNext()
    {
        for (int p = _saying + 1; p < _sizes.Count; p++) { var w = await _words!.Get(p); if (_closed) return null; if (string.IsNullOrWhiteSpace(w.Text)) continue; _saying = p; if (_map.Column || _map.ScreenOf(p) != _map.Screen) ShowPage(p, 0, true); return (w.Text, 0); } return null;
    }
    public void SpokenAt(int offset, int length)
    {
        if (_closed) return; if (length <= 0 || _words?.Now(_saying) is not { } w) { _said = null; _face.InvalidateVisual(); return; } var boxes = LineBoxes(_saying, w, offset, offset + length); _said = (_saying, boxes); _face.InvalidateVisual();
        if (boxes.Count > 0 && _map.Column) { double y = _map.TopOf(_saying) + boxes[0].Top * _map.HeightOf(_saying) - _at.Y; if (y < 70 || y > _face.Bounds.Height - 110) Glide(_at.Y + y - _face.Bounds.Height * 0.25); }
    }
    public Task<Bitmap?> Thumbnail(int page) => _pdf is { } p && page < _sizes.Count ? Task.Run(() => p.Tile(page, 220 / _sizes[page].Width, new PixelRect(0, 0, 220, Math.Clamp((int)(220 * _sizes[page].Height / _sizes[page].Width), 1, 900)))) : Task.FromResult<Bitmap?>(null);

    public void Close()
    {
        if (_closed) return; if (_open) { KeepTyping(); if (_scanSave is not null) { _scanSave.Cancel(); SaveScans(); } } _closed = true; _open = false; _auto = false; _autoTimer?.Stop(); _settle.Stop(); _tap?.Stop(); _glide.Stop(); _swipe.Stop(); _pics?.Dispose(); var pdf = _pdf; _pdf = null; if (pdf is not null) Task.Run(pdf.Dispose); // (it waits for a page still being drawn)
    }
}
