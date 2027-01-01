using System.Globalization;

namespace Arctolite.UI.Apps.Reader;

/// <summary>
/// Pictures of comic pages: read in the background at the size they're shown (sharper again after zooming in), the next
/// ones ahead of time, and never more in memory than <see cref="Limit"/>.
/// </summary>
sealed class ComicPictures(List<string> files, List<Size> sizes) : IDisposable
{
    internal static long Limit = 280L << 20; sealed class Kept { public required Bitmap Pic; public int Page, Width; public long Bytes, Used; public ComicTone Tone; }
    /// <summary>How the pictures are touched up. Those made before stay until the new ones are there.</summary>
    public ComicTone Tone { get; set; }
    readonly List<Kept> _have = new(); readonly Dictionary<(int, int, ComicTone), Task<Bitmap?>> _coming = new(); readonly SemaphoreSlim _gate = new(2, 2); readonly HashSet<int> _shown = new(); long _clock, _bytes; bool _closed; internal long Bytes => _bytes; internal int Count => _have.Count; public bool Busy => _coming.Count > 0;
    public Bitmap? Best(int page) => _have.Where(k => k.Page == page).MaxBy(k => (k.Tone == Tone, k.Width)) is { } k ? Use(k) : null; Bitmap Use(Kept k) { k.Used = ++_clock; return k.Pic; }
    public void Shown(params int[] pages) { _shown.Clear(); foreach (int p in pages) if (p >= 0) _shown.Add(p); }
    int Wanted(int page, double w) { int own = (int)sizes[page].Width; return (int)Math.Clamp(Math.Min(w, Math.Max(64, own)), 64, 6000); }
    public bool Has(int page, double width) { int w = Wanted(page, width); return _have.Any(k => k.Page == page && k.Tone == Tone && k.Width >= w * 0.9); }
    public async Task<Bitmap?> Get(int page, double width)
    {
        if (_closed || page < 0 || page >= files.Count) return null; int w = Wanted(page, width); var tone = Tone; if (_have.FirstOrDefault(k => k.Page == page && k.Tone == tone && k.Width >= w * 0.9 && k.Width <= Math.Max(w * 1.6, w + 200)) is { } k) return Use(k); if (_coming.TryGetValue((page, w, tone), out var t)) return await t;
        var job = Task.Run(async () => { await _gate.WaitAsync(); try { return _closed ? null : Read(files[page], w, sizes[page]) is { } b ? tone.Apply(b) : null; } finally { _gate.Release(); } }); _coming[(page, w, tone)] = job; var pic = await job; if (!_coming.Remove((page, w, tone)) || pic is null) return pic; if (_closed) { pic.Dispose(); return null; }
        long b = (long)pic.PixelSize.Width * pic.PixelSize.Height * 4; _bytes += b; _have.Add(new Kept { Pic = pic, Page = page, Width = pic.PixelSize.Width, Bytes = b, Used = ++_clock, Tone = tone }); foreach (var o in _have.Where(o => o.Page == page && o.Tone != tone && tone == Tone).ToList()) { _have.Remove(o); _bytes -= o.Bytes; o.Pic.Dispose(); }
        foreach (var o in _have.OrderBy(o => o.Used).ToList()) { if (_bytes <= Limit) break; if (_shown.Contains(o.Page) || o.Pic == pic) continue; _have.Remove(o); _bytes -= o.Bytes; o.Pic.Dispose(); } return pic;
    }
    /// <summary>A picture file at a width. What Skia can't read (AVIF, JPEG XL, TIFF…) and very big ones go through macOS.</summary>
    internal static Bitmap? Read(string file, int width, Size size)
    {
        if (size.Width * size.Height > 500e6) return null;
        try { if (size.Width * size.Height < 90e6 && Path.GetExtension(file) is not (".avif" or ".jxl" or ".tif" or ".tiff")) { using var s = File.OpenRead(file); return width < size.Width ? Bitmap.DecodeToWidth(s, width, BitmapInterpolationMode.HighQuality) : new Bitmap(s); } } catch (Exception e) when (e is ArgumentException or IOException or InvalidOperationException or NullReferenceException) { }
        try { return Mac.Thumbnail(file, (int)Math.Clamp(width * Math.Max(1, size.Height / Math.Max(1, size.Width)), 64, 6000)) is { Length: > 0 } b ? new Bitmap(new MemoryStream(b)) : null; } catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return null; }
    }
    public void Dispose() { _closed = true; foreach (var k in _have) k.Pic.Dispose(); _have.Clear(); _bytes = 0; }
}

/// <summary>
/// Comic books (CBZ, CBR, CB7, CBT). The archive is unpacked once into Reader's cache (RAR and 7-Zip comics can only be
/// read from start to end). Two pages side by side in a wide window (the cover and double pages alone), fit screen, width,
/// height or actual size, right to left for manga; swipe, tap the edges or use the keys to turn.
/// <para>Guided view: the panels of each page are found in the background and a camera glides from one to the next, with a
/// slow drift on big ones; Reduce motion makes quick fades of it. Pages with no panels found are shown in parts.</para>
/// </summary>
public sealed partial class ComicBookView : Grid, IBookView
{
    sealed class Surface : Control { public Action<DrawingContext>? Paint; public override void Render(DrawingContext dc) => Paint?.Invoke(dc); }
    public const double MaxZoom = 6;
    readonly ReaderWindow _w; readonly Surface _stage = new() { ClipToBounds = true, Focusable = true }; readonly TextBlock _wait = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FontSize = 16, Foreground = new SolidColorBrush(Color.FromRgb(0x8E, 0x8E, 0x93)) };
    readonly DispatcherTimer _sharpen = new() { Interval = TimeSpan.FromMilliseconds(220) }, _relayout = new() { Interval = TimeSpan.FromMilliseconds(90) }; readonly Mover _camera = new(), _slideMove = new(), _dimMove = new(); readonly Swiper _swipe; readonly PageGrab _grab; readonly GlassButton _toPanel; readonly Flick _flick = new(); DispatcherTimer? _tap;
    readonly Dictionary<int, List<PanelRect>> _panels = new(); readonly Dictionary<int, Task<List<PanelRect>>> _jobs = new(); readonly Lock _panelFile = new();
    List<string> _files = new(); List<Size> _sizes = new(); List<(int First, int Second)> _screens = new(); ComicPictures? _pics; ReaderSettings _s = null!; BookEntry _book = null!; string _dir = ""; int _screen, _version, _start, _left = -1, _right = -1; bool _closed, _panelsRtl;
    // The camera: zoom (1 = the fitted page) and where the pages' top-left corner is in the window.
    double _z = 1, _ox, _oy, _laidW, _laidH, _aw, _slide, _dim, _fade = 1;
    bool _guided, _tiled, _finding, _freeNow; bool _free { get => _freeNow; set { if (_freeNow == value) return; _freeNow = value; _toPanel.IsVisible = value && _guided && _frames.Count >= 2 && _frame >= 0; } } List<PanelRect> _frames = [PanelRect.Page]; int _frame = -1, _enter;

    public event Action? Moved; public event Action? CenterTapped;
#pragma warning disable CS0067
    public event Action<string>? Failed;
#pragma warning restore CS0067
    static GuidedMotion Motion => GuidedCamera.MotionFor(Anim.Enabled, Anim.Reduced);
    /// <summary>What the guided view found on this page, and whether the camera moves.</summary>
    public string GuidedDiagnostic => !_guided ? "Guided view is off." : _finding ? "Looking for panels…" : (_tiled ? $"No panels found on this page: shown in {_frames.Count} parts" : _frames.Count < 2 ? "This page is one picture" : $"{_frames.Count} panels found on this page") + (Motion == GuidedMotion.Glide ? "; the camera glides." : "; the camera fades (Reduce Motion is on in System Settings).");

    public ComicBookView(ReaderWindow w)
    {
        _w = w; _stage.Paint = Paint; Children.Add(_stage); Children.Add(_wait); RenderOptions.SetBitmapInterpolationMode(_stage, BitmapInterpolationMode.HighQuality);
        _grab = new PageGrab(this, _stage) { How = () => _s.Turn, Paper = () => WebBookView.PageBackground(_s.PageTheme), Can = v => _screen + Way(v) is var to && to >= 0 && to < _screens.Count, Change = Lift, Undo = PutBack, Landed = _ => Landed(), Under = x => { _slide = x; Redraw(); } };
        _swipe = new Swiper { Reach = 100_000, Follow = dx => { if (Guiding && GuidedCamera.Step(_frame, _frames.Count, Way(dx < 0 ? 1 : -1)).PageStep == 0 && !_grab.Holding) FollowPanel(dx); else _grab.Move(dx); }, End = (dir, side) => { if (_following) { EndPanel(dir != 0 && side); return; } if (_strip || _grab.End(dir != 0) || dir == 0) return; if (!side) { if (dir > 0) Next(); else Prev(); } else if (dir > 0) Right(); else Left(); } };
        _toPanel = new GlassButton("sf:arrow.uturn.backward", "Back to the panel", accent: true) { IsVisible = false, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 84), CornerRadius = new CornerRadius(20), ZIndex = 3 }; _toPanel.Click += () => ShowFrame(_frame, true); ToolTip.SetTip(_toPanel, "Back to the panel (or go on to the next one)"); Children.Add(_toPanel); Touch.SetFingers(_stage, () => { _down = false; _grab.End(false); });
        _sharpen.Tick += (_, _) => { _sharpen.Stop(); if (_strip) { StripRested(); return; } _ = Load(_version); }; _relayout.Tick += (_, _) => { _relayout.Stop(); Rebuild(true); }; _stage.SizeChanged += (_, _) => { if (_files.Count == 0) return; if (_strip) { LayStrip(); return; } if (_screens.Count == 0) Rebuild(true); else { _relayout.Stop(); _relayout.Start(); Lay(); } };
        _stage.PointerWheelChanged += OnWheel; _stage.PointerPressed += OnDown; _stage.PointerMoved += OnMove; _stage.PointerReleased += OnUp; _stage.PointerCaptureLost += (_, _) => { if (_holds) { _holds = _down = false; _grab.End(false); } }; _stage.AddHandler(InputElement.PointerTouchPadGestureMagnifyEvent, (_, e) => { e.Handled = true; ZoomBy(Math.Clamp(1 + e.Delta.X, 0.5, 2), e.GetPosition(_stage), false); });
        AutomationProperties.SetName(_stage, "Pages"); DetachedFromVisualTree += (_, _) => StopCamera();
    }

    public Control Element => this; internal Control Face => _stage; internal PageGrab Grab => _grab; internal bool Free => _free; internal ComicPictures? Pictures => _pics; internal bool Still => !_camera.Running && !_slideMove.Running && !_finding && _pics is { Busy: false }; internal string CameraAt => $"{_ox:0.0} {_oy:0.0} {_z:0.000}"; internal int Frame => _frame; internal int Frames => _frames.Count; internal bool Moving => _camera.Running; internal (int, int) Pair => (_left, _right);
    public int PageCount => _files.Count; int Page => _strip ? _stripPage : _screens.Count == 0 ? _start : _screens[_screen].First; int Last => _strip ? _stripPage : _screens.Count == 0 ? 0 : _screens[_screen] is var s && s.Second >= 0 ? s.Second : s.First;
    public BookPlace Place => new() { Page = Page, Fraction = _files.Count == 0 ? 0 : Page / (double)_files.Count, Within = _strip && _files.Count > 0 && _tops.Length == _files.Count + 1 ? Math.Round((_sy - TopOf(_stripPage)) / Math.Max(1, HeightOf(_stripPage)), 5) : 0 };
    public double Progress => _strip ? StripMax <= 0 ? 1 : Math.Clamp(_sy / StripMax, 0, 1) : _files.Count <= 1 ? 1 : Math.Clamp(Last / (double)(_files.Count - 1), 0, 1); public bool Guided => _guided; public double Zoom => _z;
    public string Status { get { if (_screens.Count == 0) return ""; if (_strip) return $"Page {_stripPage + 1} of {_files.Count}"; var s = _screens[_screen]; var t = s.Second >= 0 ? $"Pages {s.First + 1}–{s.Second + 1} of {_files.Count}" : $"Page {s.First + 1} of {_files.Count}"; return _guided && _frames.Count >= 2 && _frame >= 0 ? t + $" · {(_tiled ? "Part" : "Panel")} {_frame + 1} of {_frames.Count}" : t; } }
    public IReadOnlyList<BookLink> Contents => []; public Task<List<BookHit>>? Search(string query, CancellationToken stop) => null; public void GoToHit(BookHit hit) => GoToPage(hit.Place.Page);

    public async Task OpenAsync(BookEntry book, ReaderSettings s)
    {
        _book = book; _s = s; _guided = s.ComicGuided; Background = new SolidColorBrush(WebBookView.PageBackground(s.PageTheme)); _dir = Path.Combine(ReaderLibrary.Shared.CacheDir, book.Id); var stop = _stop.Token;
        var progress = new Progress<double>(p => { if (_files.Count == 0) _wait.Text = $"Opening… {(int)(p * 100)}%"; }); (_files, _sizes) = await Task.Run(() => Unpack(book.Path, _dir, progress, stop), stop); if (_closed) return; if (_files.Count == 0) throw new InvalidDataException("There are no pictures in this comic.");
        _wait.Text = ""; _pics = new ComicPictures(_files, _sizes) { Tone = s.Tone }; book.PageCount = _files.Count; if (book.Cover is null) _ = Cover(book); await LoadPanels(); if (_closed) return; _start = Math.Clamp(book.Place.Page, 0, _files.Count - 1); _tall = Tall(_sizes); _strip = book.Strip ?? _tall; if (_strip) { _guided = false; LayStrip(_start, book.Place.Within); Moved?.Invoke(); } else Rebuild(true);
    }
    readonly CancellationTokenSource _stop = new();
    async Task Cover(BookEntry book) { var file = _files[0]; try { book.Cover = await Task.Run(() => ReaderLibrary.Shared.SaveCover(book.Id, File.ReadAllBytes(file))); ReaderLibrary.Shared.Save(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }

    /// <summary>Unpacks once (again when the file changes) and reads each page's size from its header.</summary>
    static (List<string>, List<Size>) Unpack(string path, string dir, IProgress<double> progress, CancellationToken stop)
    {
        var stamp = Path.Combine(dir, ".arctolite-stamp"); var list = Path.Combine(dir, "pages.txt"); var want = ReaderLibrary.Stamp(path) + "|comic2";
        if (File.Exists(stamp) && File.ReadAllText(stamp) == want && File.Exists(list))
        {
            var f = new List<string>(); var z = new List<Size>(); foreach (var line in File.ReadAllLines(list)) { var p = line.Split('\t'); if (p.Length == 3 && SafeZip.Inside(dir, p[0]) is { } at && File.Exists(at)) { f.Add(at); z.Add(new Size(int.Parse(p[1], CultureInfo.InvariantCulture), int.Parse(p[2], CultureInfo.InvariantCulture))); } } if (f.Count > 0) { Directory.SetLastWriteTimeUtc(dir, DateTime.UtcNow); return (f, z); }
        }
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        try
        {
            long size = new FileInfo(path).Length, room = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(ReaderLibrary.Shared.CacheDir)) ?? "/").AvailableFreeSpace; if (room < size * 2 + (200L << 20)) throw new IOException("There isn't enough room on this Mac to open this comic.");
            var files = ComicArchive.ExtractAll(path, dir, progress, stop, Math.Min(SafeZip.MaxTotal, Math.Max(400L << 20, size * 30))); var kept = new List<string>(); var sizes = new List<Size>();
            foreach (var f in files) { if (!File.Exists(f)) continue; kept.Add(f); var facts = Mac.PictureFacts(f); int N(string k) => facts.TryGetValue(k, out var v) && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : 0; int w = N("PixelWidth"), h = N("PixelHeight"); sizes.Add(w > 0 && h > 0 ? new Size(w, h) : new Size(800, 1200)); }
            File.WriteAllLines(list, kept.Select((f, i) => $"{Path.GetFileName(f)}\t{(int)sizes[i].Width}\t{(int)sizes[i].Height}")); File.WriteAllText(stamp, want); ReaderLibrary.Shared.Prune(dir); return (kept, sizes);
        }
        catch { try { Directory.Delete(dir, true); } catch (IOException) { } throw; }
    }

    // ───────── pages ─────────

    bool Rtl => _s.ComicRtl; ComicFit Fit => _guided ? ComicFit.Page : (ComicFit)Math.Clamp(_s.ComicFit, 0, 3); double Vw => Math.Max(50, _stage.Bounds.Width); double Vh => Math.Max(50, _stage.Bounds.Height); double Dpi => TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
    void Rebuild(bool keep)
    {
        if (_strip) { LayStrip(); return; }
        if (_files.Count == 0 || _stage.Bounds.Width <= 0) return; bool first = _screens.Count == 0; int page = Page; bool two = !_guided && ComicLayout.UseSpreads(Vw, Vh, _s.ComicSpreads); _screens = ComicLayout.Screens(_files.Count, two, p => _sizes[p].Width > _sizes[p].Height * 1.1); _screen = ComicLayout.ScreenOf(_screens, page); Show(0, keep && !first);
    }
    public void Apply(ReaderSettings s)
    {
        bool fit = _s.ComicFit != s.ComicFit; _s = s; Toned(); if (_strip) { { Background = new SolidColorBrush(WebBookView.PageBackground(s.PageTheme)); if (_files.Count > 0) LayStrip(); Redraw(); return; } } if (_guided != s.ComicGuided) { _guided = s.ComicGuided; _frame = -1; _free = false; } Background = new SolidColorBrush(WebBookView.PageBackground(s.PageTheme)); Toned(); if (_files.Count == 0) return; if (_panelsRtl != Rtl) { _panels.Clear(); _ = LoadPanels(); } Rebuild(true); if (!_guided) ResetCamera(); Redraw();
    }
    void Redraw() => _stage.InvalidateVisual();
    /// <summary>Other light, contrast or colours: the pages on screen first, the others when they come up.</summary>
    void Toned() { if (_pics is null || _pics.Tone == _s.Tone) return; _pics.Tone = _s.Tone; if (_strip) _ = LoadStrip(++_stripVersion); else _ = Load(_version); }
    public void Retone() => Toned();

    /// <summary>The pictures of this screen, sized for the fit; a new page starts at its top (guided: the panels follow).</summary>
    void Show(int dir, bool keepFrame = false)
    {
        if (_screens.Count == 0 || _closed) return; _screen = Math.Clamp(_screen, 0, _screens.Count - 1); var (first, second) = _screens[_screen]; int left = Rtl && second >= 0 ? second : first, right = second < 0 ? -1 : Rtl ? first : second; bool other = left != _left || right != _right; _left = left; _right = right; _pics!.Shown(left, right);
        bool keep = keepFrame && !other; if (_guided && !keep) { _frames = [PanelRect.Page]; _frame = -1; _free = false; _dimMove.Stop(); _dim = 0; }
        Lay(!keep); _ = Load(++_version); if (_guided) { _enter = dir < 0 ? -1 : 0; _ = Enter(_version, keep); } AutomationProperties.SetName(_stage, Status); Moved?.Invoke();
    }
    void Lay(bool reset = false)
    {
        if (_left < 0 || _left >= _sizes.Count) return; var a = _sizes[_left]; double bw = _right >= 0 ? _sizes[_right].Width * a.Height / _sizes[_right].Height : 0; var (w, h) = ComicLayout.Fit(a.Width + bw, a.Height, Vw, Vh, Fit, Dpi); if (w <= 0) return; _aw = a.Width * w / (a.Width + bw);
        if (!reset && _laidW > 0 && (Math.Abs(w - _laidW) > 0.5 || Math.Abs(h - _laidH) > 0.5)) { double cx = (Vw / 2 - _ox) / (_laidW * _z), cy = (Vh / 2 - _oy) / (_laidH * _z); _ox = Vw / 2 - cx * w * _z; _oy = Vh / 2 - cy * h * _z; } // (the window changed size: the same spot stays in the middle)
        _laidW = w; _laidH = h; if (reset) ResetCamera(); else if (Guiding) ShowFrame(_frame, false); else Clamp(); Redraw();
    }
    void ResetCamera() { StopCamera(); _z = 1; _ox = Rtl ? X(1).lo : 0; _oy = 0; Clamp(); }
    (double lo, double hi) X(double z) { double w = _laidW * z; return w <= Vw + 0.5 ? ((Vw - w) / 2, (Vw - w) / 2) : (Vw - w, 0); } (double lo, double hi) Y(double z) { double h = _laidH * z; return h <= Vh + 0.5 ? ((Vh - h) / 2, (Vh - h) / 2) : (Vh - h, 0); }
    void Clamp() { _z = Math.Clamp(_z, 1, MaxZoom); var (xl, xh) = X(_z); var (yl, yh) = Y(_z); _ox = Math.Clamp(_ox, xl, xh); _oy = Math.Clamp(_oy, yl, yh); }

    async Task Load(int version)
    {
        if (_pics is null || _closed) return; double k = Dpi * Math.Max(1, _z); int l = _left, r = _right; double aw = _aw, bw = _laidW - _aw; foreach (var (p, w) in new[] { (l, aw), (r, bw) }) if (p >= 0) { await _pics.Get(p, w * k); if (_closed) return; Redraw(); } if (version != _version) return;
        // The next screens, and the one before, ready for a quick turn.
        foreach (int d in new[] { 1, -1, 2 }) { int at = _screen + d; if (at < 0 || at >= _screens.Count) continue; var (a, b) = _screens[at]; foreach (int p in new[] { a, b }) if (p >= 0) { await _pics.Get(p, _laidH * _sizes[p].Width / _sizes[p].Height * Dpi); if (_closed || version != _version) return; } }
    }

    void Paint(DrawingContext dc)
    {
        var bg = WebBookView.PageBackground(_s?.PageTheme ?? ReadTheme.Light); dc.FillRectangle(new SolidColorBrush(bg), new Rect(_stage.Bounds.Size)); if (_pics is null || _closed || _left < 0 && !_strip) return; if (_strip) { PaintStrip(dc); return; }
        using (dc.PushOpacity(_fade)) using (dc.PushTransform(Matrix.CreateTranslation(_slide, 0)))
        {
            double w = _laidW * _z, h = _laidH * _z, a = _aw * _z; Page(_left, new Rect(_ox, _oy, a, h)); if (_right >= 0) Page(_right, new Rect(_ox + a, _oy, w - a, h));
            if (_guided && _frame >= 0 && _frame < _frames.Count && _frames.Count >= 2 && _dim > 0.01) Dim(_frames[_frame]);
        }
        void Page(int p, Rect at) { if (_pics.Best(p) is { } pic) dc.DrawImage(pic, new Rect(pic.Size), at); else dc.FillRectangle(new SolidColorBrush(Color.FromArgb(0x18, 0x80, 0x80, 0x80)), at); }
        // Everything but the panel in the page's colour, with a soft edge just outside it, and the corners a little darker.
        void Dim(PanelRect f)
        {
            var hole = new Rect(_ox + f.X * _laidW * _z, _oy + f.Y * _laidH * _z, f.W * _laidW * _z, f.H * _laidH * _z).Inflate(3); var all = new Rect(-60, -60, Vw + 120, Vh + 120); const int steps = 8; double each = 1 - Math.Pow(1 - 0.92 * _dim, 1.0 / steps); var ink = new SolidColorBrush(bg, each).ToImmutable();
            for (int i = 0; i < steps; i++) { var g = new StreamGeometry(); using (var c = g.Open()) { c.SetFillRule(FillRule.EvenOdd); foreach (var r in new[] { all, hole.Inflate(i * 2) }) { c.BeginFigure(r.TopLeft, true); c.LineTo(r.TopRight); c.LineTo(r.BottomRight); c.LineTo(r.BottomLeft); c.EndFigure(true); } } dc.DrawGeometry(ink, null, g); }
            dc.FillRectangle(new RadialGradientBrush { RadiusX = new RelativeScalar(0.78, RelativeUnit.Relative), RadiusY = new RelativeScalar(0.78, RelativeUnit.Relative), GradientStops = { new GradientStop(Color.FromArgb(0, bg.R, bg.G, bg.B), 0.55), new GradientStop(Color.FromArgb((byte)(0x70 * _dim), bg.R, bg.G, bg.B), 1) } }, new Rect(0, 0, Vw, Vh));
        }
    }

    // ───────── camera ─────────

    void StopCamera() => _camera.Stop(); void Sharpen() { _sharpen.Stop(); _sharpen.Start(); }
    void MoveCamera(double z, double ox, double oy, double ms)
    {
        StopCamera(); double z0 = Math.Max(0.05, _z), x0 = _ox, y0 = _oy; z = Math.Max(0.05, z); _camera.Run(Motion == GuidedMotion.Glide ? ms : 0, t => { double e = GuidedCamera.Ease(t); _z = Math.Exp(Math.Log(z0) + (Math.Log(z) - Math.Log(z0)) * e); _ox = x0 + (ox - x0) * e; _oy = y0 + (oy - y0) * e; if (t >= 1) (_z, _ox, _oy) = (z, ox, oy); Redraw(); }, Sharpen);
    }
    /// <summary>From shot to shot like a film camera: the middle of the view travels straight, the zoom evenly, both slow in and out, a little further away between panels far apart.</summary>
    void Glide(double z, double ox, double oy, Action? done = null, double? ms = null, bool dolly = true)
    {
        StopCamera(); double vw = Vw, vh = Vh, z0 = Math.Max(0.05, _z); z = Math.Max(0.05, z); double cx0 = (vw / 2 - _ox) / z0, cy0 = (vh / 2 - _oy) / z0, cx1 = (vw / 2 - ox) / z, cy1 = (vh / 2 - oy) / z, screens = GuidedCamera.Screens(z0, z, Math.Sqrt((cx1 - cx0) * (cx1 - cx0) + (cy1 - cy0) * (cy1 - cy0)), Math.Sqrt(vw * vw + vh * vh));
        double time = ms ?? GuidedCamera.CinematicMs(_s.ComicCameraMs, screens, z0, z), pull = dolly ? GuidedCamera.DollyPull(screens) : 0; void Land() { _z = z; _ox = ox; _oy = oy; Redraw(); Sharpen(); done?.Invoke(); }
        if (Motion == GuidedMotion.Cut || time <= 0) { Land(); return; } if (Motion == GuidedMotion.Fade) { if (screens < 0.15 && Math.Abs(Math.Log(z / z0)) < 0.05) Land(); else Crossfade(Land); return; }
        _camera.Run(time, t => { if (t >= 1) return; double e = GuidedCamera.EaseSine(t), zz = GuidedCamera.DollyZoom(z0, z, pull, e, 1); _z = zz; _ox = vw / 2 - (cx0 + (cx1 - cx0) * e) * zz; _oy = vh / 2 - (cy0 + (cy1 - cy0) * e) * zz; Redraw(); }, Land);
    }
    /// <summary>Resting on a big panel: a very slow push in along the reading direction, then still.</summary>
    void Drift()
    {
        if (!Guiding || !GuidedCamera.DriftAllowed(Motion, _s.ComicDrift) || !GuidedCamera.WantsDrift(_frames[_frame]) || !_w.Seen || Anim.LowPower) return; var f = _frames[_frame]; double vw = Vw, vh = Vh, z0 = _z, cx = (vw / 2 - _ox) / z0, cy = (vh / 2 - _oy) / z0; bool rtl = Rtl;
        _camera.Run(GuidedCamera.DriftMs, t => { var (k, dx, dy) = GuidedCamera.Drift(t, f.W * _laidW, f.H * _laidH, rtl); _z = z0 * k; _ox = vw / 2 - (cx + dx) * _z; _oy = vh / 2 - (cy + dy) * _z; Redraw(); });
    }
    void Crossfade(Action change) { StopCamera(); _camera.Run(90, t => { _fade = 1 - t; Redraw(); }, () => { change(); _camera.Run(140, t => { _fade = t; Redraw(); }); }); }
    void FadeDim(double to, double ms) { double from = _dim; if (from != to) _dimMove.Run(ms, t => { _dim = from + (to - from) * t; Redraw(); }); }
    /// <summary>Nobody can see the window: whatever still moves stops where it was going.</summary>
    public void Unseen() { if (_camera.Running) _camera.Stop(); _slideMove.Finish(); _grab.Stop(); }

    public void ZoomBy(double factor, Point? at = null, bool animate = true)
    {
        if (_screens.Count == 0) return; if (_strip) { ZoomStrip(factor, at); Moved?.Invoke(); return; } var p = at ?? new Point(Vw / 2, Vh / 2); double z = Math.Clamp(_z * factor, 1, MaxZoom), ox = p.X - (p.X - _ox) * (z / _z), oy = p.Y - (p.Y - _oy) * (z / _z); if (_guided) { _free = true; FadeDim(0, 200); } var (xl, xh) = X(z); var (yl, yh) = Y(z); ox = Math.Clamp(ox, xl, xh); oy = Math.Clamp(oy, yl, yh);
        if (animate) MoveCamera(z, ox, oy, 220); else { StopCamera(); _z = z; _ox = ox; _oy = oy; Redraw(); Sharpen(); } Moved?.Invoke();
    }
    /// <summary>Back to the whole page (the fit); in the guided view, back to the panel.</summary>
    public void ResetZoom() { if (_strip) { ZoomStrip(1 / _sz, null); return; } if (_guided && _frames.Count >= 2 && _frame >= 0) { ShowFrame(_frame, true); return; } var (xl, xh) = X(1); var (yl, yh) = Y(1); MoveCamera(1, Math.Clamp(_ox, xl, xh), Math.Clamp(_oy, yl, yh), 260); }
    void DoubleTap(Point p) { if (_strip) { ZoomStrip(_sz > 1.05 || _sz < 0.95 ? 1 / _sz : 1.6, p); return; } if (Guiding) { _free = true; FadeDim(0, 260); Glide(1, X(1).lo, Y(1).lo, dolly: false); Moved?.Invoke(); } else if (_z > 1.05) ResetZoom(); else ZoomBy(2.5, p); }

    // ───────── guided view ─────────

    bool Guiding => _guided && !_free && _frames.Count >= 2 && _frame >= 0 && _frame < _frames.Count;
    public void SetGuided(bool on) { if (on && _strip) { SetStrip(false); } _s.ComicGuided = on; if (_guided == on) return; _grab.Stop(); _guided = on; _frame = -1; _free = false; _toPanel.IsVisible = false; Rebuild(true); if (!on) { ResetCamera(); Redraw(); } }
    /// <summary>A page in the guided view: its panels are found, the whole page shows for a moment, then the camera glides to the first (or last) one.</summary>
    async Task Enter(int version, bool keep)
    {
        int page = Page; long began = Environment.TickCount64; _finding = true; List<PanelRect> found; try { found = await PanelsFor(page); } finally { if (version == _version) _finding = false; } if (version != _version || !_guided || _closed) return;
        _tiled = found.Count < 2; _frames = _tiled ? ComicPanels.Tiles(_laidW, _laidH, Vw, Vh, Rtl) : found; if (_frames.Count < 2) { _frame = 0; _tiled = false; Redraw(); Moved?.Invoke(); return; } if (keep && _frame >= 0 && _frame < _frames.Count) { ShowFrame(_frame, false); Moved?.Invoke(); return; }
        _frame = _enter < 0 ? _frames.Count - 1 : 0; _dim = 0; Moved?.Invoke(); if (Motion != GuidedMotion.Glide) { ShowFrame(_frame, false); return; } long wait = 380 - (Environment.TickCount64 - began); if (wait > 0) await Task.Delay((int)wait); if (_lifted is { } held) await held.Task; if (version != _version || !_guided || _closed || _free) return; ShowFrame(_frame, true);
    }
    void ShowFrame(int i, bool animate)
    {
        if (i < 0 || i >= _frames.Count) return; _frame = i; _free = false; double z = 1, ox = X(1).lo, oy = Y(1).lo; if (_frames.Count >= 2) (z, ox, oy) = GuidedCamera.Frame(_frames[i], 0, 0, _laidW, _laidH, Vw, Vh, Math.Min(24, Math.Min(Vw, Vh) * 0.03));
        AutomationProperties.SetName(_stage, Status); if (animate) { if (_dim < 1) FadeDim(1, Math.Min(420, GuidedCamera.ClampMoveMs(_s.ComicCameraMs) * 0.6)); Glide(z, ox, oy, Drift); Moved?.Invoke(); } else { StopCamera(); _dimMove.Stop(); _dim = 1; _z = z; _ox = ox; _oy = oy; Redraw(); Sharpen(); }
    }
    void GuidedStep(int dir)
    {
        if (_free && _frames.Count >= 2 && _frame >= 0) { ShowFrame(_frame, true); return; } var (frame, turn) = GuidedCamera.Step(_frame, _frames.Count, dir); if (turn == 0) { ShowFrame(frame, true); return; } int to = _screen + turn; if (to < 0 || to >= _screens.Count) { Bounce(dir); return; }
        if (Motion == GuidedMotion.Fade) { Crossfade(() => { _screen = to; Show(turn); }); return; } double x = X(1).lo, y = Y(1).lo; if (Motion == GuidedMotion.Cut || Math.Abs(_z - 1) < 0.02 && Math.Abs(_ox - x) < 2 && Math.Abs(_oy - y) < 2) { ToScreen(to, turn); return; }
        // Filmed: back to the whole page, turn, and into the next page's first panel.
        double ms = GuidedCamera.ClampMoveMs(_s.ComicCameraMs) * 0.85; FadeDim(0, ms * 0.7); int version = _version; Glide(1, x, y, () => { if (version == _version && !_closed) ToScreen(to, turn); }, ms, false);
    }
    void Bounce(int dir) { double from = -(Rtl ? -dir : dir) * 30; _slideMove.Run(260, t => { _slide = from * (1 - Anim.EaseOut.Ease(t)); Redraw(); }); if (dir > 0) _w.EndOfBook(); }

    string PanelsAt => Path.Combine(_dir, Rtl ? "panels-rtl-2.txt" : "panels-ltr-2.txt");
    async Task LoadPanels() { var file = PanelsAt; _panelsRtl = Rtl; try { foreach (var line in await Task.Run(() => File.Exists(file) ? File.ReadAllLines(file) : [])) if (ComicPanels.TryParse(line, out var page, out var p)) _panels[page] = p; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
    /// <summary>A page's panels: known already, or found in the background on a small copy (and kept).</summary>
    Task<List<PanelRect>> PanelsFor(int page)
    {
        if (_panels.TryGetValue(page, out var known)) return Task.FromResult(known); if (_jobs.TryGetValue(page, out var running)) return running; if (page < 0 || page >= _files.Count || _closed) return Task.FromResult(new List<PanelRect>()); var file = _files[page]; var size = _sizes[page]; bool rtl = Rtl; var keep = PanelsAt;
        return _jobs[page] = Go(); async Task<List<PanelRect>> Go()
        {
            var r = await Task.Run(() => Find(file, size, rtl)); if (r is not null) await Task.Run(() => { lock (_panelFile) try { File.AppendAllText(keep, ComicPanels.Serialize(page, r) + "\n"); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }); r ??= []; _jobs.Remove(page); if (rtl == Rtl) _panels[page] = r;
            if (_guided && !_closed && page + 1 < _files.Count && !_panels.ContainsKey(page + 1) && !_jobs.ContainsKey(page + 1) && page == Page) _ = PanelsFor(page + 1); return r;
        }
    }
    static unsafe List<PanelRect>? Find(string file, Size size, bool rtl)
    {
        try { using var pic = ComicPictures.Read(file, (int)Math.Max(16, size.Width >= size.Height ? Math.Min(size.Width, ComicPanels.AnalysisSize) : Math.Min(size.Height, ComicPanels.AnalysisSize) * size.Width / size.Height), size); if (pic is null) return null; int w = pic.PixelSize.Width, h = pic.PixelSize.Height; var px = new byte[w * h * 4]; fixed (byte* p = px) pic.CopyPixels(new PixelRect(0, 0, w, h), (nint)p, px.Length, w * 4); return ComicPanels.DetectColor(px, w, h, rtl); }
        catch (Exception e) { Log.Info("Comic panels: " + e.GetType().Name); return null; }
    }

    // ───────── turning and moving ─────────

    void ToScreen(int screen, int dir)
    {
        if (_screens.Count == 0) return; if (screen >= _screens.Count && dir > 0) { Bounce(1); return; } screen = Math.Clamp(screen, 0, _screens.Count - 1); _grab.Stop(); if (screen == _screen) { SlideBack(); return; } StopCamera(); void Go() { _slideMove.Stop(); _slide = 0; _screen = screen; Show(dir); }
        var turn = dir == 0 ? PageTurn.None : _s.Turn; int visual = Rtl ? -dir : dir; if (turn == PageTurn.None || !PageTurner.CanAnimate || PageTurner.Capture(_stage) is not { } pic) { Go(); return; }
        bool curl = turn == PageTurn.Curl; var t = PageTurner.Lay(this, pic, visual, WebBookView.PageBackground(_s.PageTheme), curl, curl ? null : x => { _slide = x; Redraw(); }); Go(); Dispatcher.UIThread.Post(() => t.Go(), DispatcherPriority.Background);
    }
    void SlideBack() { double from = _slide; if (from == 0) return; _slideMove.Run(180, t => { _slide = from * (1 - Anim.EaseOut.Ease(t)); Redraw(); }); }
    public void Next() { if (_strip) GlideStrip(Vh * 0.85); else if (_guided) GuidedStep(1); else ToScreen(_screen + 1, 1); }
    public void Prev() { if (_strip) GlideStrip(-Vh * 0.85); else if (_guided) GuidedStep(-1); else ToScreen(_screen - 1, -1); }
    public void GoTo(BookPlace place) { if (_strip) { StopCamera(); LayStrip(Math.Clamp(place.Page, 0, Math.Max(0, _files.Count - 1)), place.Within); Moved?.Invoke(); } else GoToPage(place.Page); } public void GoToPage(int page) { if (_strip) { GoTo(new BookPlace { Page = page }); return; } if (_screens.Count == 0) _start = page; else ToScreen(ComicLayout.ScreenOf(_screens, page), 0); } public void GoToProgress(double f) { if (_strip) { StopCamera(); PutStrip(f * StripMax); Moved?.Invoke(); return; } GoToPage((int)Math.Round(f * Math.Max(0, _files.Count - 1))); }
    /// <summary>Left and right as they're seen (manga turns the other way).</summary>
    public void Left() { if (Rtl && !_strip) Next(); else Prev(); }
    public void Right() { if (Rtl && !_strip) Prev(); else Next(); }
    bool Pan(double dx, double dy, double ms) { if (Guiding) return false; var (xl, xh) = X(_z); var (yl, yh) = Y(_z); double x = Math.Clamp(_ox + dx, xl, xh), y = Math.Clamp(_oy + dy, yl, yh); if (Math.Abs(x - _ox) < 0.5 && Math.Abs(y - _oy) < 0.5) return false; if (ms > 0) MoveCamera(_z, x, y, ms); else { StopCamera(); _ox = x; _oy = y; Redraw(); } return true; }
    /// <summary>Space and Page Down: down the page first, then the next one.</summary>
    public bool ScrollStep(int dir, double part = 0.85) { if (!_strip) return Pan(0, -dir * Vh * part, 160); GlideStrip(dir * Vh * part); return true; }

    long _wheelAt; bool _panning;
    void OnWheel(object? s, PointerWheelEventArgs e)
    {
        e.Handled = true; var by = e.Delta * 50; if (e.KeyModifiers.HasFlag(KeyModifiers.Meta) || e.KeyModifiers.HasFlag(KeyModifiers.Control)) { ZoomBy(Math.Pow(1.0025, by.Y), e.GetPosition(_stage), false); return; }
        if (_strip) { StopCamera(); _sx -= by.X; PutStrip(_sy - by.Y); return; }
        // A push that begins where the page can still move, moves it (and stops at its edge); the next one turns the page.
        long now = Environment.TickCount64; if (now - _wheelAt > 140) { bool side = Math.Abs(by.X) > Math.Abs(by.Y); var (xl, xh) = X(_z); var (yl, yh) = Y(_z); double x = Math.Clamp(_ox + by.X, xl, xh), y = Math.Clamp(_oy + by.Y, yl, yh); _panning = !Guiding && (side ? Math.Abs(x - _ox) >= 0.5 : Math.Abs(y - _oy) >= 0.5); } _wheelAt = now;
        if (_panning) { if (Pan(by.X, by.Y, 0)) Sharpen(); } else _swipe.Wheel(by, e.Timestamp);
    }
    bool _down, _dragged, _holds; Point _downAt, _camAt; int _clicks;

    // ───────── held: the page, or the camera, follows the fingers ─────────

    /// <summary>A direction as it's seen (1 to the right) as one in the book.</summary>
    int Way(int visual) => Rtl ? -visual : visual;
    sealed record Look(int Screen, int Frame, List<PanelRect> Frames, bool Tiled, bool Free, double Z, double Ox, double Oy, double Dim); Look? _was; TaskCompletionSource? _lifted;
    /// <summary>The page is lifted: the next one lies under it. How everything was is kept, for putting it back.</summary>
    void Lift(int visual) { _was = new Look(_screen, _frame, _frames, _tiled, _free, _z, _ox, _oy, _dim); _lifted = new(); int dir = Way(visual); StopCamera(); _dimMove.Stop(); _screen += dir; Show(dir); }
    void PutBack()
    {
        if (_was is not { } w) return; _was = null; int frame = w.Frame; _screen = w.Screen; bool guided = _guided; _guided = false; Show(0); _guided = guided; _frames = w.Frames; _frame = frame; _tiled = w.Tiled; _finding = false; _free = w.Free; _dim = w.Dim; _z = w.Z; _ox = w.Ox; _oy = w.Oy; Redraw(); Sharpen(); AutomationProperties.SetName(_stage, Status); Moved?.Invoke();
    }
    void Landed() { _was = null; var l = _lifted; _lifted = null; l?.TrySetResult(); }

    /// <summary>Guided view: two fingers sideways move the camera along its way to the next panel, as far as they have gone.</summary>
    bool _following; (double Z, double X, double Y) _base; int _next;
    void FollowPanel(double by)
    {
        if (!_following) { StopCamera(); _following = true; _base = (_z, _ox, _oy); } _next = GuidedCamera.Step(_frame, _frames.Count, Way(by < 0 ? 1 : -1)).Panel; var (z, ox, oy) = FrameAt(_next); double e = Math.Min(1, Math.Abs(by) / Math.Max(160, Vw * 0.45)); e = e * e * (3 - 2 * e);
        double vw = Vw, vh = Vh, cx0 = (vw / 2 - _base.X) / _base.Z, cy0 = (vh / 2 - _base.Y) / _base.Z, cx1 = (vw / 2 - ox) / z, cy1 = (vh / 2 - oy) / z, zz = Math.Exp(Math.Log(_base.Z) + (Math.Log(z) - Math.Log(_base.Z)) * e); _z = zz; _ox = vw / 2 - (cx0 + (cx1 - cx0) * e) * zz; _oy = vh / 2 - (cy0 + (cy1 - cy0) * e) * zz; Redraw();
    }
    void EndPanel(bool on) { _following = false; ShowFrame(on ? _next : _frame, true); }
    (double Z, double X, double Y) FrameAt(int i) => GuidedCamera.Frame(_frames[i], 0, 0, _laidW, _laidH, Vw, Vh, Math.Min(24, Math.Min(Vw, Vh) * 0.03));
    /// <summary>There's more of the page to see that way (1: to the right).</summary>
    bool Room(int visual) { var (lo, hi) = X(_z); return visual > 0 ? _ox > lo + 1 : _ox < hi - 1; }

    void OnDown(object? s, PointerPressedEventArgs e) { if (!e.GetCurrentPoint(_stage).Properties.IsLeftButtonPressed || _screens.Count == 0) return; e.Handled = true; _stage.Focus(); _tap?.Stop(); _downAt = e.GetPosition(_stage); _clicks = e.ClickCount; double f = _downAt.X / Vw; if (_clicks == 2 && f is >= 0.25 and <= 0.75) { DoubleTap(_downAt); return; } _camAt = _strip ? new Point(_sx, _sy) : new Point(_ox, _oy); if (_strip) StopCamera(); _down = true; _dragged = _holds = false; _downTime = Environment.TickCount64; _flick.Start(_downAt); e.Pointer.Capture(_stage); } long _downTime;
    void OnMove(object? s, PointerEventArgs e)
    {
        if (!_down) return; var at = e.GetPosition(_stage); var d = at - _downAt; _flick.Move(at);
        if (_strip) { if (!_dragged && ((Vector)d).Length <= 6) return; _dragged = true; DragStrip(d); return; }
        if (!_dragged)
        {
            if (((Vector)d).Length <= 6) return; _dragged = true; bool side = Math.Abs(d.X) > Math.Abs(d.Y) * 1.2;
            // The page turns with the pointer when there's no more of it that way; otherwise it moves about, in the guided view too.
            _holds = side && !_guided && !Room(d.X < 0 ? 1 : -1); if (!_holds) { StopCamera(); _camAt = new Point(_ox, _oy); _downAt = at; d = default; if (Guiding) { _free = true; FadeDim(0, 200); Moved?.Invoke(); } }
        }
        if (_holds) { _grab.Move(d.X, _downAt.X); return; }
        // (A panel's place can be outside the page's usual bounds: from there it only moves inwards.)
        var (xl, xh) = X(_z); var (yl, yh) = Y(_z); _ox = Math.Clamp(_camAt.X + d.X, Math.Min(xl, _camAt.X), Math.Max(xh, _camAt.X)); _oy = Math.Clamp(_camAt.Y + d.Y, Math.Min(yl, _camAt.Y), Math.Max(yh, _camAt.Y)); Redraw();
    }
    void OnUp(object? s, PointerReleasedEventArgs e)
    {
        if (!_down) return; _down = false; bool held = _holds; _holds = false; e.Pointer.Capture(null); _holds = held; e.Handled = true; var p = e.GetPosition(_stage); var v = _flick.Speed; if (_strip) { if (_dragged) { ThrowStrip(v); return; } p = new Point(Vw / 2, Vh / 2); } // (a click anywhere: the bars)
        if (_holds) { _holds = false; double by = p.X - _downAt.X; int dir = _flick.Turns(by, Vw); if (!_grab.End(dir != 0) && dir != 0) { if (dir > 0) Right(); else Left(); } return; }
        if (_dragged)
        {
            // A quick flick sideways in the guided view is still "the next panel"; anything slower leaves the page where it was put.
            if (_guided && _free && Environment.TickCount64 - _downTime < 260 && Math.Abs(v.X) > 0.9 && Math.Abs(v.X) > Math.Abs(v.Y) * 1.6) { _free = false; if (v.X < 0) Right(); else Left(); return; }
            if (v.Length > 0.25 && !Anim.Reduced) { double x0 = _ox, y0 = _oy; var (xl, xh) = X(_z); var (yl, yh) = Y(_z); double x1 = Math.Clamp(x0 + v.X * 200, Math.Min(xl, x0), Math.Max(xh, x0)), y1 = Math.Clamp(y0 + v.Y * 200, Math.Min(yl, y0), Math.Max(yh, y0)); _camera.Run(420, t => { double q = Anim.Decelerate.Ease(t); _ox = x0 + (x1 - x0) * q; _oy = y0 + (y1 - y0) * q; Redraw(); }, Sharpen); } else Sharpen();
            return;
        }
        double x = p.X / Vw; if (x < 0.25) Left(); else if (x > 0.75) Right(); else { _tap?.Stop(); _tap = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(260) }; _tap.Tick += (_, _) => { _tap!.Stop(); if (!_closed) CenterTapped?.Invoke(); }; _tap.Start(); }
    }

    public Task<Bitmap?> Thumbnail(int page) => page >= 0 && page < _files.Count ? Task.Run(() => ComicPictures.Read(_files[page], 220, _sizes[page])) : Task.FromResult<Bitmap?>(null);
    /// <summary>The page's own picture file, for printing it.</summary>
    public string? PageFile => _files.Count == 0 ? null : _files[Page];
    public void Close() { if (_closed) return; _closed = true; _stop.Cancel(); StopCamera(); _slideMove.Stop(); _dimMove.Stop(); _sharpen.Stop(); _relayout.Stop(); _tap?.Stop(); _swipe.Stop(); _pics?.Dispose(); }
}
