using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Arctolite.Core.Apps.Reader;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Reader;

/// <summary>
/// Comic books (CBZ, CBR, CB7, CBT). The archive is unpacked once into the reader's cache (RAR and 7-Zip comics are
/// often "solid", so pages can't be read one at a time), page sizes are read from the picture headers, and pages are
/// decoded in the background at the size they're shown (sharper again after zooming in). Two pages side by side in
/// landscape (the cover and double spreads alone), fit screen / width / height or actual size, right-to-left for
/// manga; swipe or tap the edges to turn, drag or wheel to move around a page bigger than the window; pinch (touch
/// screen or touchpad), double-tap or Ctrl + wheel to zoom.
/// <para>Guided view ("panel by panel"): the panels of each page are found in the background (<see cref="ComicPanels"/>,
/// cached per page) and the next / previous step moves the camera like a film camera: eased glides (600 – 900 ms, Aa ›
/// Camera), a slight pull back ("dolly") between panels far apart, a slow drift while resting on a big panel, and a
/// page change that pulls back to the whole page, turns, then glides into the next page's first panel. Every frame is
/// one transform set from CompositionTarget.Rendering (no storyboards). Only Arctolite's own switches change that
/// (<see cref="GuidedCamera.MotionFor"/>): Reduce motion swaps the moves for quick fades, animations off for cuts;
/// Windows' "Animation effects" and the battery don't stop the camera (battery saver only lowers its frame rate).
/// Pages with no panels found are shown in reading-order parts (<see cref="ComicPanels.Tiles"/>), so the camera
/// always has somewhere to go. The other panels are dimmed through a soft-edged mask with a vignette.</para>
/// </summary>
public sealed class ComicBookView : Grid, IBookView
{
    public const double MaxZoom = 6;

    readonly Grid _stage = new() { ClipToBounds = true, Background = Brushes.Transparent, Focusable = true, FocusVisualStyle = null };
    readonly StackPanel _pair = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    readonly Image _a = new() { Stretch = Stretch.Fill }, _b = new() { Stretch = Stretch.Fill };
    readonly MatrixTransform _camera = new();
    readonly System.Windows.Shapes.Path _mask = new() { IsHitTestVisible = false, Effect = new System.Windows.Media.Effects.BlurEffect { Radius = 14, RenderingBias = System.Windows.Media.Effects.RenderingBias.Performance } };
    readonly System.Windows.Shapes.Rectangle _vignette = new() { IsHitTestVisible = false };
    /// <summary>The guided view's dimming: the soft mask around the panel and the vignette (faded as one).</summary>
    readonly Grid _dim = new() { IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    readonly TextBlock _progressText = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FontSize = 16 };
    readonly Dictionary<(int page, int width), BitmapSource> _cache = new();
    readonly LinkedList<(int, int)> _order = new();
    readonly DispatcherTimer _relayout = new() { Interval = TimeSpan.FromMilliseconds(120) };
    readonly DispatcherTimer _sharpen = new() { Interval = TimeSpan.FromMilliseconds(260) };
    readonly DispatcherTimer _centerTap = new() { Interval = TimeSpan.FromMilliseconds(280) };
    readonly Dictionary<int, List<PanelRect>> _panelCache = new();
    readonly Dictionary<int, Task<List<PanelRect>>> _panelJobs = new();
    readonly object _panelFileLock = new();
    List<string> _files = new();
    List<Size> _sizes = new();
    List<(int First, int Second)> _screens = new();
    ReaderSettings _s = null!;
    BookEntry _book = null!;
    string _dir = "";
    int _screen, _version, _startPage;
    bool _closed, _spreads;

    // The camera: zoom (1 = the fitted page) and where the pages' top-left corner is in the stage.
    double _z = 1, _ox, _oy;
    double _laidW, _laidH;
    EventHandler? _tick;
    Seen.PresenceWatch? _seen;

    // Guided view.
    bool _guided, _panelsRtl;
    /// <summary>The frames of the page in view: its panels, or the whole page when it has fewer than two.</summary>
    List<PanelRect> _frames = new() { PanelRect.Page };
    int _frame = -1;
    /// <summary>The camera left the panel (a pinch, or a double-tap out): the next step goes back to guiding.</summary>
    bool _freeCam;
    /// <summary>Which frame a page opens at in the guided view: 0 the first, -1 the last (turning back).</summary>
    int _enterFrame;
    /// <summary>The page's frames are reading-order parts (no panels found), not panels.</summary>
    bool _tiled;
    /// <summary>The page's panels are still being looked for.</summary>
    bool _finding;
    /// <summary>When the camera last drew a frame (battery saver draws fewer).</summary>
    readonly Stopwatch _frameClock = Stopwatch.StartNew();
    double _lastFrameMs = double.NegativeInfinity;

    /// <summary>Arctolite's own Reduce motion switch (not Windows' animation effects, which Anim.Reduced also follows).</summary>
    static bool ReduceMotion => PageTurner.ReduceMotion;
    /// <summary>How the camera moves now: glides, quick fades (Reduce motion) or cuts (animations off).</summary>
    static GuidedMotion Motion => GuidedCamera.MotionFor(Anim.Enabled, ReduceMotion);

    /// <summary>Battery saver: skip a camera frame drawn too soon after the last one (the move keeps its timing).</summary>
    bool SkipFrame(bool last)
    {
        double now = _frameClock.Elapsed.TotalMilliseconds;
        if (!last && now - _lastFrameMs < GuidedCamera.FrameIntervalMs(Anim.LowPower)) return true;
        _lastFrameMs = now;
        return false;
    }

    /// <summary>One line for Reader › Aa: what the guided view found on this page and whether the camera moves.</summary>
    public string GuidedDiagnostic => GuidedCamera.Describe(_guided, _guided && (_finding || _frame < 0 && !HasPanels), _frames.Count, _tiled, Motion, Anim.LowPower);

    public event Action? Moved;
    public event Action? CenterTapped;
    public event Action<string>? Failed;
    readonly TranslateTransform _slide = new();

    public ComicBookView()
    {
        // 3.17: a camera move or drift stops drawing while nobody can see it (and when unloaded, so it can't leak);
        // it lands where it was going when seen again (its clock is real time).
        _seen = Seen.PresenceWatch.Attach(this, seen =>
        {
            if (_tick is null) return;
            if (seen) CompositionTarget.Rendering += _tick; else CompositionTarget.Rendering -= _tick;
        });
        _pair.Children.Add(_a);
        _pair.Children.Add(_b);
        _pair.RenderTransform = _camera;
        RenderOptions.SetBitmapScalingMode(_a, BitmapScalingMode.HighQuality);
        RenderOptions.SetBitmapScalingMode(_b, BitmapScalingMode.HighQuality);
        _stage.Children.Add(_pair);
        _dim.Children.Add(_mask);
        _dim.Children.Add(_vignette);
        _stage.Children.Add(_dim);
        _stage.RenderTransform = _slide;
        Children.Add(_stage);
        _progressText.Foreground = new SolidColorBrush(Color.FromRgb(0x8E, 0x8E, 0x93));
        Children.Add(_progressText);
        _stage.SizeChanged += (_, _) => { _relayout.Stop(); _relayout.Start(); Layout(); };
        _relayout.Tick += (_, _) => { _relayout.Stop(); Rebuild(keepPage: true); };
        _sharpen.Tick += (_, _) => { _sharpen.Stop(); _ = Load(_version); };
        _centerTap.Tick += (_, _) => { _centerTap.Stop(); CenterTapped?.Invoke(); };
        Wire();
    }

    public FrameworkElement Element => this;
    public int PageCount => _files.Count;
    int Page => _screens.Count == 0 ? 0 : _screens[Math.Clamp(_screen, 0, _screens.Count - 1)].First;
    public BookPlace Place => new() { Page = Page, Fraction = _files.Count == 0 ? 0 : Page / (double)_files.Count };
    public double Progress => _files.Count <= 1 ? 1 : Math.Clamp(LastPage / (double)(_files.Count - 1), 0, 1);
    int LastPage => _screens.Count == 0 ? 0 : _screens[_screen] is var s && s.Second >= 0 ? s.Second : s.First;
    public bool Guided => _guided;
    public double Zoom => _z;

    public string Status
    {
        get
        {
            if (_screens.Count == 0) return "";
            var s = _screens[_screen];
            var text = s.Second >= 0 ? $"Pages {s.First + 1}–{s.Second + 1} of {_files.Count}" : $"Page {s.First + 1} of {_files.Count}";
            if (_guided && HasPanels && _frame >= 0) text += $" · {(_tiled ? "Part" : "Panel")} {_frame + 1} of {_frames.Count}";
            return text;
        }
    }

    public IReadOnlyList<BookLink> Contents => Array.Empty<BookLink>();
    public Task<List<BookHit>>? Search(string query) => null;
    public void GoToHit(BookHit hit) => GoToPage(hit.Place.Page);

    public async Task OpenAsync(BookEntry book, ReaderSettings s)
    {
        _book = book;
        _s = s;
        _guided = s.ComicGuided;
        _dir = Path.Combine(ReaderLibrary.Shared.CacheDir, book.Id);
        var progress = new Progress<double>(p => _progressText.Text = $"Opening… {(int)(p * 100)}%");
        (_files, _sizes) = await Task.Run(() => Unpack(book.Path, _dir, progress));
        if (_files.Count == 0) throw new InvalidDataException("There are no pictures in this comic.");
        _progressText.Text = "";
        book.PageCount = _files.Count;
        if (book.Cover is null) _ = MakeCover(book);
        ApplyLook();
        await LoadPanelCache();
        _startPage = Math.Clamp(book.Place.Page, 0, _files.Count - 1);
        Rebuild(keepPage: true);
    }

    /// <summary>Unpacks once (again when the file changes) and reads each page's size from its header.</summary>
    static (List<string>, List<Size>) Unpack(string path, string dir, IProgress<double> progress)
    {
        var stamp = Path.Combine(dir, ".arctolite-stamp");
        var list = Path.Combine(dir, "pages.txt");
        var want = new FileInfo(path).LastWriteTimeUtc.Ticks + "|comic1";
        List<string> files;
        if (File.Exists(stamp) && File.ReadAllText(stamp) == want && File.Exists(list))
            files = File.ReadAllLines(list).Select(n => Path.Combine(dir, n)).Where(File.Exists).ToList();
        else
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            files = ComicArchive.ExtractAll(path, dir, progress);
            File.WriteAllLines(list, files.Select(Path.GetFileName).OfType<string>());
            File.WriteAllText(stamp, want);
        }
        var sizes = new List<Size>(files.Count);
        foreach (var f in files)
        {
            try
            {
                using var fs = File.OpenRead(f);
                var dec = BitmapDecoder.Create(fs, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
                var fr = dec.Frames[0];
                sizes.Add(new Size(Math.Max(1, fr.PixelWidth), Math.Max(1, fr.PixelHeight)));
            }
            catch { sizes.Add(new Size(2, 3)); }
        }
        return (files, sizes);
    }

    async Task MakeCover(BookEntry book)
    {
        try
        {
            var data = await File.ReadAllBytesAsync(_files[0]);
            var dir = ReaderLibrary.Shared.CoverDir;
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, book.Id + ".img");
            await File.WriteAllBytesAsync(file, data);
            book.Cover = file;
            ReaderLibrary.Shared.Notify();
        }
        catch (Exception ex) { Log.Info("Comic cover: " + ex.Message); }
    }

    bool Rtl => _s.ComicRtl;
    /// <summary>The guided view always starts from the whole page.</summary>
    ComicFit Fit => _guided ? ComicFit.Page : (ComicFit)Math.Clamp(_s.ComicFit, 0, 3);
    double Vw => Math.Max(50, _stage.ActualWidth);
    double Vh => Math.Max(50, _stage.ActualHeight);

    /// <summary>The screens again (two pages or one), keeping the page you're on.</summary>
    void Rebuild(bool keepPage)
    {
        if (_files.Count == 0 || _stage.ActualWidth <= 0) return;
        // Before the first layout there are no screens yet: the page the book opens at.
        bool first = _screens.Count == 0;
        int page = first ? _startPage : keepPage ? Page : 0;
        // The guided view goes a page at a time.
        _spreads = !_guided && ComicLayout.UseSpreads(_stage.ActualWidth, _stage.ActualHeight, _s.ComicSpreads);
        _screens = ComicLayout.Screens(_files.Count, _spreads, p => _sizes[p].Width > _sizes[p].Height * 1.1);
        _screen = ComicLayout.ScreenOf(_screens, page);
        Show(0, keepFrame: keepPage && !first);
    }

    public void Apply(ReaderSettings s)
    {
        _s = s;
        if (_guided != s.ComicGuided) { _guided = s.ComicGuided; _frame = -1; _freeCam = false; }
        ApplyLook();
        if (_panelsRtl != Rtl) { _panelCache.Clear(); _ = LoadPanelCache(); }
        // A new fit starts again at the top of the page.
        Rebuild(keepPage: true);
        if (!_guided) { ResetCamera(); ApplyCamera(); }
    }

    void ApplyLook()
    {
        var bg = WebBookView.PageBackground(_s.PageTheme);
        Background = new SolidColorBrush(bg);
        _mask.Fill = new SolidColorBrush(Color.FromArgb(0xEB, bg.R, bg.G, bg.B));
        // A soft vignette around the panel: clear in the middle, the page colour creeping in at the corners.
        var v = new RadialGradientBrush { Center = new Point(0.5, 0.5), GradientOrigin = new Point(0.5, 0.5), RadiusX = 0.78, RadiusY = 0.78 };
        v.GradientStops.Add(new GradientStop(Color.FromArgb(0, bg.R, bg.G, bg.B), 0));
        v.GradientStops.Add(new GradientStop(Color.FromArgb(0, bg.R, bg.G, bg.B), 0.55));
        v.GradientStops.Add(new GradientStop(Color.FromArgb(0x78, bg.R, bg.G, bg.B), 1));
        _vignette.Fill = v;
    }

    /// <summary>The pictures of this screen, sized for the fit; a new page starts at its top (guided: the panels follow).</summary>
    void Show(int direction, bool keepFrame = false)
    {
        if (_screens.Count == 0) return;
        _screen = Math.Clamp(_screen, 0, _screens.Count - 1);
        var (first, second) = _screens[_screen];
        // Right-to-left: the second page is on the left.
        int left = Rtl && second >= 0 ? second : first, right = Rtl && second >= 0 ? first : second;
        bool newPage = !(_a.Tag is int oldLeft && oldLeft == left && (_b.Tag is int oldRight ? oldRight : -1) == right);
        _a.Tag = left;
        _b.Tag = right;
        _b.Visibility = right >= 0 ? Visibility.Visible : Visibility.Collapsed;
        if (newPage)
        {
            _a.Source = Cached(left);
            _b.Source = right >= 0 ? Cached(right) : null;
        }
        bool keep = keepFrame && !newPage;
        // A new page starts on the whole page (no panel yet: no mask left over from the last one).
        if (_guided && !keep) { _frames = new() { PanelRect.Page }; _frame = -1; _freeCam = false; Anim.Set(_dim, OpacityProperty, 0); }
        Layout(resetCamera: !keep);
        _ = Load(++_version);
        if (_guided)
        {
            _enterFrame = direction < 0 ? -1 : 0;
            _ = EnterGuided(_version, keep);
        }
        else HideMask();
        Moved?.Invoke();
    }

    BitmapSource? Cached(int page) => _cache.Where(k => k.Key.page == page).OrderByDescending(k => k.Key.width).Select(k => k.Value).FirstOrDefault();

    /// <summary>The screen's total size in the window for the fit (two pages share a height), and each page's width.</summary>
    (double w, double h, double aw, double bw) Measure()
    {
        double vw = Vw, vh = Vh;
        int l = _a.Tag is int x ? x : -1, r = _b.Tag is int y ? y : -1;
        if (l < 0 || l >= _sizes.Count) return (0, 0, 0, 0);
        var sa = _sizes[l];
        // Two pages: scale the second to the first's height, then fit the pair.
        double aw = sa.Width, ah = sa.Height, bw = 0;
        if (r >= 0 && r < _sizes.Count) bw = _sizes[r].Width * (ah / _sizes[r].Height);
        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var (w, h) = ComicLayout.Fit(aw + bw, ah, vw, vh, Fit, dpi);
        double k = w / (aw + bw);
        return (w, h, aw * k, bw * k);
    }

    /// <summary>Sizes the pages for the fit; with <paramref name="resetCamera"/> the view starts at the top of the page.</summary>
    void Layout(bool resetCamera = false)
    {
        var (w, h, aw, bw) = Measure();
        if (w <= 0) return;
        _a.Width = aw; _a.Height = h;
        _b.Width = bw; _b.Height = h;
        _pair.Width = w;
        _pair.Height = h;
        if (!resetCamera && _laidW > 0 && (Math.Abs(w - _laidW) > 0.5 || Math.Abs(h - _laidH) > 0.5))
        {
            // The window changed size: keep the same spot of the page in the middle.
            double cx = (Vw / 2 - _ox) / (_laidW * _z), cy = (Vh / 2 - _oy) / (_laidH * _z);
            _ox = Vw / 2 - cx * w * _z;
            _oy = Vh / 2 - cy * h * _z;
        }
        _laidW = w; _laidH = h;
        if (resetCamera) ResetCamera();
        else if (Guiding) { ShowFrame(_frame, animate: false); return; }
        else Clamp();
        ApplyCamera();
    }

    /// <summary>Zoom 1, at the top of the page (manga: its right side).</summary>
    void ResetCamera()
    {
        StopCamera();
        _z = 1;
        var (lo, _) = RangeX(1);
        _ox = Rtl ? lo : 0;
        _oy = 0;
        Clamp();
    }

    /// <summary>Where the pages' left edge may be at a zoom: centred when narrower than the window, else anywhere that leaves no gap.</summary>
    (double lo, double hi) RangeX(double z)
    {
        double W = _laidW * z;
        return W <= Vw ? ((Vw - W) / 2, (Vw - W) / 2) : (Vw - W, 0);
    }

    (double lo, double hi) RangeY(double z)
    {
        double H = _laidH * z;
        return H <= Vh ? ((Vh - H) / 2, (Vh - H) / 2) : (Vh - H, 0);
    }

    void Clamp()
    {
        _z = Math.Clamp(_z, 1, MaxZoom);
        var (xl, xh) = RangeX(_z);
        var (yl, yh) = RangeY(_z);
        _ox = Math.Clamp(_ox, xl, xh);
        _oy = Math.Clamp(_oy, yl, yh);
    }

    void ApplyCamera()
    {
        _camera.Matrix = new Matrix(_z, 0, 0, _z, _ox, _oy);
        UpdateMask();
    }

    /// <summary>Glides the camera to a zoom and place (slow in, slow out), or jumps there with animations off.</summary>
    void MoveCamera(double z, double ox, double oy, double? ms = null)
    {
        StopCamera();
        double z0 = Math.Max(0.05, _z), x0 = _ox, y0 = _oy;
        z = Math.Max(0.05, z);
        double dist = Math.Sqrt((ox - x0) * (ox - x0) + (oy - y0) * (oy - y0));
        double duration = ms ?? GuidedCamera.DurationMs(z0, z, dist, Math.Sqrt(Vw * Vw + Vh * Vh));
        if (Motion != GuidedMotion.Glide || duration <= 0)
        {
            _z = z; _ox = ox; _oy = oy;
            ApplyCamera();
            Sharpen();
            return;
        }
        duration /= Math.Max(0.25, Anim.Speed);
        var clock = Stopwatch.StartNew();
        _tick = (_, _) =>
        {
            double t = Math.Min(1, clock.Elapsed.TotalMilliseconds / duration);
            if (SkipFrame(t >= 1)) return;
            double e = GuidedCamera.Ease(t);
            // Zoom moves evenly in log space, so zooming in and out feel the same speed.
            _z = Math.Exp(Math.Log(z0) + (Math.Log(z) - Math.Log(z0)) * e);
            _ox = x0 + (ox - x0) * e;
            _oy = y0 + (oy - y0) * e;
            ApplyCamera();
            if (t >= 1) { StopCamera(); Sharpen(); }
        };
        if (_seen?.IsSeen != false) CompositionTarget.Rendering += _tick;
    }

    void StopCamera()
    {
        if (_tick is null) return;
        CompositionTarget.Rendering -= _tick;
        _tick = null;
    }

    /// <summary>
    /// The guided view's camera move: the point in the middle of the view travels straight from shot to shot while the
    /// zoom moves evenly in log space, both eased (sine, slow in and out); between panels far apart the camera pulls
    /// back a little halfway (the dolly). One transform per frame from CompositionTarget.Rendering. Reduce motion: a
    /// quick fade instead; animations off: a cut. <paramref name="done"/> runs when the camera arrives (not when interrupted).
    /// </summary>
    void Glide(double z, double ox, double oy, Action? done = null, double? ms = null, bool dolly = true)
    {
        StopCamera();
        double vw = Vw, vh = Vh;
        double z0 = Math.Max(0.05, _z);
        z = Math.Max(0.05, z);
        // Shots as "which point of the pages is in the middle of the view" (layout units) and a zoom.
        double cx0 = (vw / 2 - _ox) / z0, cy0 = (vh / 2 - _oy) / z0;
        double cx1 = (vw / 2 - ox) / z, cy1 = (vh / 2 - oy) / z;
        double screens = GuidedCamera.Screens(z0, z, Math.Sqrt((cx1 - cx0) * (cx1 - cx0) + (cy1 - cy0) * (cy1 - cy0)), Math.Sqrt(vw * vw + vh * vh));
        double duration = ms ?? GuidedCamera.CinematicMs(_s.ComicCameraMs, screens, z0, z);
        double pull = dolly ? GuidedCamera.DollyPull(screens) : 0;
        void Land() { _z = z; _ox = ox; _oy = oy; ApplyCamera(); Sharpen(); done?.Invoke(); }
        var motion = Motion;
        if (motion == GuidedMotion.Cut || duration <= 0) { Land(); return; }
        if (motion == GuidedMotion.Fade)
        {
            // A small correction just happens; a real move is a quick fade.
            if (screens < 0.15 && Math.Abs(Math.Log(z / z0)) < 0.05) Land();
            else Crossfade(Land);
            return;
        }
        duration /= Math.Max(0.25, Anim.Speed);
        var clock = Stopwatch.StartNew();
        _tick = (_, _) =>
        {
            double t = Math.Min(1, clock.Elapsed.TotalMilliseconds / duration);
            if (t >= 1) { StopCamera(); Land(); return; }
            if (SkipFrame(false)) return;
            double e = GuidedCamera.EaseSine(t);
            double zz = GuidedCamera.DollyZoom(z0, z, pull, e, minZoom: 1);
            double cx = cx0 + (cx1 - cx0) * e, cy = cy0 + (cy1 - cy0) * e;
            _z = zz;
            _ox = vw / 2 - cx * zz;
            _oy = vh / 2 - cy * zz;
            ApplyCamera();
        };
        if (_seen?.IsSeen != false) CompositionTarget.Rendering += _tick;
    }

    /// <summary>Resting on a big panel: a very slow push in and drift along the reading direction (Ken Burns), then still.</summary>
    void StartDrift()
    {
        if (!Guiding || !GuidedCamera.DriftAllowed(Motion, _s.ComicDrift) || !GuidedCamera.WantsDrift(_frames[_frame])) return;
        StopCamera();
        int frame = _frame;
        var f = _frames[frame];
        double vw = Vw, vh = Vh, z0 = _z;
        double cx0 = (vw / 2 - _ox) / z0, cy0 = (vh / 2 - _oy) / z0;
        double pw = f.W * _laidW, ph = f.H * _laidH;
        bool rtl = Rtl;
        double duration = GuidedCamera.DriftMs / Math.Max(0.25, Anim.Speed);
        var clock = Stopwatch.StartNew();
        _tick = (_, _) =>
        {
            if (!Guiding || _frame != frame) { StopCamera(); return; }
            double t = Math.Min(1, clock.Elapsed.TotalMilliseconds / duration);
            if (SkipFrame(t >= 1)) return;
            var (k, dx, dy) = GuidedCamera.Drift(t, pw, ph, rtl);
            _z = z0 * k;
            _ox = vw / 2 - (cx0 + dx) * _z;
            _oy = vh / 2 - (cy0 + dy) * _z;
            ApplyCamera();
            if (t >= 1) StopCamera();
        };
        if (_seen?.IsSeen != false) CompositionTarget.Rendering += _tick;
    }

    /// <summary>Reduce motion: a quick dip to the page colour around a cut.</summary>
    void Crossfade(Action change)
    {
        StopCamera();
        Anim.Fade(_stage, 0, 90, () => { change(); Anim.Fade(_stage, 1, 140); });
    }

    /// <summary>After the zoom settles: decode the pages again at the size they're shown now.</summary>
    void Sharpen() { _sharpen.Stop(); _sharpen.Start(); }

    /// <summary>Decodes the screen's pages at the size they're shown (zoom included), then the neighbours.</summary>
    async Task Load(int version)
    {
        var (_, _, aw, bw) = Measure();
        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        double z = Math.Max(1, _z);
        int l = _a.Tag is int x ? x : -1, r = _b.Tag is int y ? y : -1;
        if (l >= 0 && await Decode(l, (int)(aw * dpi * z)) is { } ba && version == _version) _a.Source = ba;
        if (r >= 0 && await Decode(r, (int)(bw * dpi * z)) is { } bb && version == _version) _b.Source = bb;
        if (version != _version) return;
        // The next screen, ready for a quick turn.
        if (_screen + 1 < _screens.Count)
        {
            var n = _screens[_screen + 1];
            _ = Decode(n.First, (int)(aw * dpi));
            if (n.Second >= 0) _ = Decode(n.Second, (int)(aw * dpi));
        }
    }

    async Task<BitmapSource?> Decode(int page, int widthPx)
    {
        if (_closed || page < 0 || page >= _files.Count) return null;
        var native = (int)_sizes[page].Width;
        widthPx = Math.Clamp(Math.Min(widthPx, Math.Max(64, native)), 64, 6000);
        foreach (var k in _cache.Keys)
            if (k.page == page && k.width >= widthPx * 0.9 && k.width <= widthPx * 1.6) return _cache[k];
        var file = _files[page];
        try
        {
            var bmp = await Task.Run(() =>
            {
                var bi = new BitmapImage();
                bi.BeginInit();
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                if (widthPx < native) bi.DecodePixelWidth = widthPx;
                bi.UriSource = new Uri(file);
                bi.EndInit();
                bi.Freeze();
                return (BitmapSource)bi;
            });
            if (_closed) return null;
            var key = (page, widthPx);
            _cache[key] = bmp;
            _order.AddLast(key);
            while (_order.Count > 10) { _cache.Remove(_order.First!.Value); _order.RemoveFirst(); }
            return bmp;
        }
        catch (Exception ex) { Log.Info($"Comic page {page + 1}: " + ex.Message); return null; }
    }

    // ───────── zoom ─────────

    /// <summary>Zooms by a factor around a point of the stage (the middle when null).</summary>
    public void ZoomBy(double factor, Point? at = null, bool animate = true)
    {
        var p = at ?? new Point(Vw / 2, Vh / 2);
        double z = Math.Clamp(_z * factor, 1, MaxZoom);
        double ox = p.X - (p.X - _ox) * (z / _z), oy = p.Y - (p.Y - _oy) * (z / _z);
        if (_guided) { _freeCam = true; HideMask(); }
        var (xl, xh) = RangeX(z);
        var (yl, yh) = RangeY(z);
        ox = Math.Clamp(ox, xl, xh);
        oy = Math.Clamp(oy, yl, yh);
        if (animate) MoveCamera(z, ox, oy, 220);
        else { StopCamera(); _z = z; _ox = ox; _oy = oy; ApplyCamera(); Sharpen(); }
        Moved?.Invoke();
    }

    /// <summary>Back to the whole page (the fit); in the guided view, back to the panel.</summary>
    public void ResetZoom()
    {
        if (_guided && HasPanels && _frame >= 0) { ShowFrame(_frame, animate: true); return; }
        var (xl, xh) = RangeX(1);
        var (yl, yh) = RangeY(1);
        MoveCamera(1, Math.Clamp(_ox, xl, xh), Math.Clamp(_oy, yl, yh), 260);
    }

    /// <summary>Double-tap: zoom in on that spot, or (zoomed in, or on a panel) back out to the page.</summary>
    void DoubleTap(Point p)
    {
        _centerTap.Stop();
        if (Guiding)
        {
            // Guided: the whole page for a look around (the next step goes back to the panels).
            _freeCam = true;
            HideMask();
            var (xl, _) = RangeX(1);
            var (yl, _) = RangeY(1);
            Glide(1, xl, yl, dolly: false);
            Moved?.Invoke();
        }
        else if (_z > 1.05) ResetZoom();
        else ZoomBy(2.5, p);
    }

    // ───────── guided view ─────────

    bool HasPanels => _frames.Count >= 2;
    /// <summary>The camera is on a panel (not free, not the whole page).</summary>
    bool Guiding => _guided && !_freeCam && HasPanels && _frame >= 0 && _frame < _frames.Count;

    /// <summary>Turns the guided view on or off (the button and Aa › Guided view).</summary>
    public void SetGuided(bool on)
    {
        _s.ComicGuided = on;
        if (_guided == on) return;
        _guided = on;
        _frame = -1;
        _freeCam = false;
        Rebuild(keepPage: true);
        if (!on) { ResetCamera(); ApplyCamera(); }
    }

    /// <summary>A page in the guided view: find its panels (cached), show the whole page a moment, then glide to the first (or last) panel.</summary>
    async Task EnterGuided(int version, bool keepFrame)
    {
        int page = Page;
        var clock = Stopwatch.StartNew();
        _finding = true;
        List<PanelRect> panels;
        try { panels = await PanelsFor(page); }
        finally { if (version == _version) _finding = false; }
        if (version != _version || !_guided || _closed) return;
        // No panels found (a splash page, borderless art): the page in reading-order parts, so the camera still moves.
        _tiled = panels.Count < 2;
        _frames = _tiled ? ComicPanels.Tiles(_laidW, _laidH, Vw, Vh, Rtl) : panels;
        if (!HasPanels) { _frame = 0; HideMask(); Moved?.Invoke(); return; }
        if (keepFrame && _frame >= 0 && _frame < _frames.Count) { ShowFrame(_frame, animate: false); Moved?.Invoke(); return; }
        _frame = _enterFrame < 0 ? _frames.Count - 1 : 0;
        Moved?.Invoke();
        // A beat on the whole page first (after the page turn), then the camera glides in. Reduce motion: straight to it.
        if (Motion != GuidedMotion.Glide) { ShowFrame(_frame, animate: false); return; }
        var wait = 380 / Math.Max(0.25, Anim.Speed) - clock.ElapsedMilliseconds;
        if (wait > 0) await Task.Delay((int)wait);
        if (version != _version || !_guided || _closed || _freeCam) return;
        ShowFrame(_frame, animate: true);
    }

    void ShowFrame(int i, bool animate)
    {
        if (i < 0 || i >= _frames.Count) return;
        _frame = i;
        _freeCam = false;
        double z, ox, oy;
        if (HasPanels) (z, ox, oy) = GuidedCamera.Frame(_frames[i], 0, 0, _laidW, _laidH, Vw, Vh, margin: Math.Min(24, Math.Min(Vw, Vh) * 0.03));
        else { var (xl, _) = RangeX(1); var (yl, _) = RangeY(1); (z, ox, oy) = (1, xl, yl); }
        if (animate)
        {
            // The dimming fades in with the first glide onto a page; then it rides along with the camera.
            if (_dim.Opacity < 1) Anim.Fade(_dim, 1, Math.Min(420, GuidedCamera.ClampMoveMs(_s.ComicCameraMs) * 0.6));
            Glide(z, ox, oy, done: StartDrift);
            Moved?.Invoke();
        }
        else { StopCamera(); Anim.Set(_dim, OpacityProperty, 1); _z = z; _ox = ox; _oy = oy; ApplyCamera(); Sharpen(); }
    }

    /// <summary>Guided next / previous: a panel at a time, then the page.</summary>
    void GuidedStep(int dir)
    {
        if (_freeCam && HasPanels && _frame >= 0) { ShowFrame(_frame, animate: true); return; } // back to the panel first
        var (frame, pageStep) = GuidedCamera.Step(_frame, _frames.Count, dir);
        if (pageStep == 0) { ShowFrame(frame, animate: true); return; }
        int to = _screen + pageStep;
        if (to < 0 || to >= _screens.Count) { Bounce(dir); SpringBack(); return; }
        TurnGuided(to, pageStep);
    }

    /// <summary>
    /// A page change in the guided view, filmed: the camera pulls back to the whole page (the dimming fading away), the
    /// page turns, and after a beat the camera glides into the next page's first panel (or the previous one's last).
    /// </summary>
    void TurnGuided(int to, int pageStep)
    {
        var motion = Motion;
        if (motion == GuidedMotion.Cut) { ToScreen(to, pageStep); return; }
        if (motion == GuidedMotion.Fade) { Crossfade(() => { _screen = to; Show(pageStep); }); return; }
        var (xl, _) = RangeX(1);
        var (yl, _) = RangeY(1);
        if (Math.Abs(_z - 1) < 0.02 && Math.Abs(_ox - xl) < 2 && Math.Abs(_oy - yl) < 2) { ToScreen(to, pageStep); return; }
        double ms = GuidedCamera.ClampMoveMs(_s.ComicCameraMs) * 0.85;
        Anim.Fade(_dim, 0, ms * 0.7);
        int version = _version;
        Glide(1, xl, yl, ms: ms, dolly: false, done: () =>
        {
            if (version == _version && !_closed) ToScreen(to, pageStep);
        });
    }

    void Bounce(int dir)
    {
        int visual = Rtl ? -dir : dir;
        Anim.To(_slide, TranslateTransform.XProperty, 0, 260, Anim.Spring, from: -visual * 30);
    }

    void UpdateMask()
    {
        if (!Guiding) { _dim.Visibility = Visibility.Collapsed; return; }
        var f = _frames[_frame];
        var r = new Rect(_ox + f.X * _laidW * _z, _oy + f.Y * _laidH * _z, Math.Max(0, f.W * _laidW * _z), Math.Max(0, f.H * _laidH * _z));
        // The hole a touch bigger than the panel: the blur softens the edge just outside it, not into the art.
        r.Inflate(5, 5);
        // The outer edge well past the view, so the blur doesn't lighten the window's edges.
        var outer = new RectangleGeometry(new Rect(-60, -60, Vw + 120, Vh + 120));
        _mask.Data = new CombinedGeometry(GeometryCombineMode.Exclude, outer, new RectangleGeometry(r, 4, 4));
        _dim.Visibility = Visibility.Visible;
    }

    void HideMask() => _dim.Visibility = Visibility.Collapsed;

    string PanelFile => Path.Combine(_dir, Rtl ? "panels-rtl-2.txt" : "panels-ltr-2.txt");

    async Task LoadPanelCache()
    {
        var file = PanelFile;
        _panelsRtl = Rtl;
        try
        {
            var lines = await Task.Run(() => File.Exists(file) ? File.ReadAllLines(file) : Array.Empty<string>());
            foreach (var line in lines)
                if (ComicPanels.TryParse(line, out var page, out var panels)) _panelCache[page] = panels;
        }
        catch (Exception ex) { Log.Info("Comic panels cache: " + ex.Message); }
    }

    /// <summary>A page's panels: from the cache, else found in the background on a small grey copy (and cached).</summary>
    Task<List<PanelRect>> PanelsFor(int page)
    {
        if (_panelCache.TryGetValue(page, out var known)) return Task.FromResult(known);
        if (_panelJobs.TryGetValue(page, out var running)) return running;
        if (page < 0 || page >= _files.Count || _closed) return Task.FromResult(new List<PanelRect>());
        var file = _files[page];
        var size = _sizes[page];
        bool rtl = Rtl;
        var cacheFile = PanelFile;
        var fileLock = _panelFileLock;
        var job = Task.Run(() =>
        {
            try
            {
                var bi = new BitmapImage();
                bi.BeginInit();
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                if (size.Width >= size.Height) bi.DecodePixelWidth = (int)Math.Min(size.Width, ComicPanels.AnalysisSize);
                else bi.DecodePixelHeight = (int)Math.Min(size.Height, ComicPanels.AnalysisSize);
                bi.UriSource = new Uri(file);
                bi.EndInit();
                // In colour, so a coloured gutter is told from art of the same brightness.
                var bgr = new FormatConvertedBitmap(bi, PixelFormats.Bgr32, null, 0);
                int w = bgr.PixelWidth, h = bgr.PixelHeight;
                var px = new byte[w * h * 4];
                bgr.CopyPixels(px, w * 4, 0);
                var panels = ComicPanels.DetectColor(px, w, h, rtl);
                lock (fileLock)
                {
                    try { File.AppendAllText(cacheFile, ComicPanels.Serialize(page, panels) + "\n"); } catch { }
                }
                return panels;
            }
            catch (Exception ex) { Log.Info($"Comic panels, page {page + 1}: " + ex.Message); return new List<PanelRect>(); }
        });
        var done = job.ContinueWith(t =>
        {
            _panelJobs.Remove(page);
            var r = t.IsCompletedSuccessfully ? t.Result : new List<PanelRect>();
            if (rtl == Rtl) _panelCache[page] = r;
            // The next page's panels, ready for the turn.
            if (_guided && !_closed && page + 1 < _files.Count && !_panelCache.ContainsKey(page + 1) && !_panelJobs.ContainsKey(page + 1)) _ = PanelsFor(page + 1);
            return r;
        }, TaskScheduler.FromCurrentSynchronizationContext());
        _panelJobs[page] = done;
        return done;
    }

    // ───────── turning and moving ─────────

    void ToScreen(int screen, int direction)
    {
        screen = Math.Clamp(screen, 0, Math.Max(0, _screens.Count - 1));
        if (screen == _screen) { SpringBack(); return; }
        StopCamera();
        void Go() { _screen = screen; Show(direction); }
        var turn = direction == 0 ? PageTurn.None : _s.Turn;
        // Forward in a manga moves to the left: the page turns the other way.
        int visual = Rtl ? -direction : direction;
        if (turn == PageTurn.Curl) { PageTurner.Curl(this, _stage, visual, WebBookView.PageBackground(_s.PageTheme), Go); return; }
        Go();
        if (turn == PageTurn.Slide) Anim.To(_slide, TranslateTransform.XProperty, 0, 260, Anim.Decelerate, from: visual * Math.Min(220, _stage.ActualWidth / 3));
    }

    void SpringBack()
    {
        if (Guiding) { ShowFrame(_frame, animate: true); return; }
        var z = Math.Clamp(_z, 1, MaxZoom);
        var (xl, xh) = RangeX(z);
        var (yl, yh) = RangeY(z);
        MoveCamera(z, Math.Clamp(_ox, xl, xh), Math.Clamp(_oy, yl, yh), 220);
    }

    /// <summary>Forward: the next panel (guided) or screen (for manga that's to the left).</summary>
    public void Next() { if (_guided) GuidedStep(1); else ToScreen(_screen + 1, 1); }
    public void Prev() { if (_guided) GuidedStep(-1); else ToScreen(_screen - 1, -1); }
    public void GoTo(BookPlace place) => GoToPage(place.Page);
    public void GoToPage(int page) { if (_screens.Count > 0) ToScreen(ComicLayout.ScreenOf(_screens, page), 0); }
    public void GoToProgress(double f) => GoToPage((int)Math.Round(f * Math.Max(0, _files.Count - 1)));

    /// <summary>Left and right as the reader sees them (manga turns the other way).</summary>
    void Left() { if (Rtl) Next(); else Prev(); }
    void Right() { if (Rtl) Prev(); else Next(); }

    /// <summary>A tap: the edges turn (or step a panel), the middle shows the bars (after a moment, in case it's a double-tap).</summary>
    void Tap(Point p)
    {
        double x = p.X / Math.Max(1, _stage.ActualWidth);
        if (x < 0.25) Left();
        else if (x > 0.75) Right();
        else { _centerTap.Stop(); _centerTap.Start(); }
    }

    /// <summary>Scrolls a page bigger than the window by a step; false at its edge (then the page turns).</summary>
    bool Scroll(double dx, double dy)
    {
        if (Guiding) return false;
        var (xl, xh) = RangeX(_z);
        var (yl, yh) = RangeY(_z);
        double x = Math.Clamp(_ox - dx, xl, xh), y = Math.Clamp(_oy - dy, yl, yh);
        if (Math.Abs(x - _ox) < 0.5 && Math.Abs(y - _oy) < 0.5) return false;
        MoveCamera(_z, x, y, 160);
        return true;
    }

    /// <summary>Space / Page Down: down the page first, then the next one.</summary>
    public bool ScrollStep(int dir) => Scroll(0, dir * _stage.ActualHeight * 0.85);

    void Wire()
    {
        _stage.IsManipulationEnabled = true;
        double startX = 0, startY = 0;
        DateTime downAt = default;
        bool pinched = false;
        DateTime lastTapAt = DateTime.MinValue;
        Point lastTap = default;
        _stage.ManipulationStarting += (_, e) =>
        {
            e.ManipulationContainer = _stage;
            e.Mode = ManipulationModes.Translate | ManipulationModes.Scale;
            StopCamera();
            startX = _ox;
            startY = _oy;
            downAt = DateTime.Now;
            pinched = false;
            e.Handled = true;
        };
        _stage.ManipulationDelta += (_, e) =>
        {
            var d = e.DeltaManipulation;
            double f = (d.Scale.X + d.Scale.Y) / 2;
            if (pinched || Math.Abs(f - 1) > 0.002 || e.Manipulators.Count() > 1)
            {
                // Pinch: zoom around the fingers and follow them.
                if (!pinched && _guided) { _freeCam = true; HideMask(); }
                pinched = true;
                var o = e.ManipulationOrigin;
                double z = Math.Clamp(_z * (f > 0 ? f : 1), 0.8, MaxZoom);
                _ox = o.X - (o.X - _ox) * (z / _z) + d.Translation.X;
                _oy = o.Y - (o.Y - _oy) * (z / _z) + d.Translation.Y;
                _z = z;
                ApplyCamera();
                e.Handled = true;
                return;
            }
            var t = e.CumulativeManipulation.Translation;
            if (Guiding)
            {
                // Guided: the panel follows the finger a little; letting go steps to the next or previous one.
                _ox = startX + t.X * 0.35;
                _oy = startY;
                ApplyCamera();
                e.Handled = true;
                return;
            }
            // Pan inside a big page; past its edge the page follows the finger a little (a turn is coming).
            var (xl, xh) = RangeX(_z);
            var (yl, yh) = RangeY(_z);
            double x = startX + t.X;
            double over = x > xh ? x - xh : x < xl ? x - xl : 0;
            _ox = Math.Clamp(x, xl, xh) + over * 0.5;
            _oy = Math.Clamp(startY + t.Y, yl, yh);
            ApplyCamera();
            e.Handled = true;
        };
        _stage.ManipulationInertiaStarting += (_, e) => { e.Cancel(); e.Handled = true; };
        _stage.ManipulationCompleted += (_, e) =>
        {
            e.Handled = true;
            if (pinched)
            {
                pinched = false;
                if (_z < 1) SpringBackToFit(); else SpringBack();
                Moved?.Invoke();
                return;
            }
            var t = e.TotalManipulation.Translation;
            bool tap = Math.Abs(t.X) < 10 && Math.Abs(t.Y) < 10 && (DateTime.Now - downAt).TotalMilliseconds < 450;
            if (tap)
            {
                var p = e.ManipulationOrigin;
                if ((DateTime.Now - lastTapAt).TotalMilliseconds < 320 && (p - lastTap).Length < 50)
                {
                    lastTapAt = DateTime.MinValue;
                    DoubleTap(p);
                    return;
                }
                lastTapAt = DateTime.Now;
                lastTap = p;
                Tap(p);
                return;
            }
            bool sideways = Math.Abs(t.X) > Math.Abs(t.Y);
            if (Guiding)
            {
                if (sideways && t.X > 50) Left();
                else if (sideways && t.X < -50) Right();
                else SpringBack();
                return;
            }
            var (xl, xh) = RangeX(_z);
            double x = startX + t.X;
            if (x > xh + 70 && sideways) Left();
            else if (x < xl - 70 && sideways) Right();
            else SpringBack();
        };

        Point down = default, camAt = default;
        bool dragging = false, moved = false, swallowUp = false;
        _stage.MouseLeftButtonDown += (_, e) =>
        {
            if (Ui.FromTouch(e)) return;
            var p = e.GetPosition(_stage);
            _stage.Focus();
            if (e.ClickCount == 2)
            {
                // Double-click zooms (only in the middle: the edges turn on the first click).
                double fx = p.X / Math.Max(1, _stage.ActualWidth);
                if (fx >= 0.25 && fx <= 0.75) { DoubleTap(p); swallowUp = true; e.Handled = true; return; }
            }
            StopCamera();
            down = p;
            camAt = new Point(_ox, _oy);
            dragging = true;
            moved = false;
            _stage.CaptureMouse();
        };
        _stage.MouseMove += (_, e) =>
        {
            if (!dragging) return;
            var p = e.GetPosition(_stage);
            if ((p - down).Length > 6) moved = true;
            if (!moved || Guiding) return;
            var (xl, xh) = RangeX(_z);
            var (yl, yh) = RangeY(_z);
            _ox = Math.Clamp(camAt.X + p.X - down.X, xl, xh);
            _oy = Math.Clamp(camAt.Y + p.Y - down.Y, yl, yh);
            ApplyCamera();
        };
        _stage.MouseLeftButtonUp += (_, e) =>
        {
            if (swallowUp) { swallowUp = false; return; }
            if (!dragging) return;
            dragging = false;
            _stage.ReleaseMouseCapture();
            var p = e.GetPosition(_stage);
            if (!moved) Tap(p);
            else if (Guiding && Math.Abs(p.X - down.X) > 50) { if (p.X > down.X) Left(); else Right(); }
        };
        DateTime wheelAt = DateTime.MinValue;
        _stage.MouseWheel += (_, e) =>
        {
            e.Handled = true;
            // Ctrl + wheel, and a touchpad pinch (which Windows sends as Ctrl + wheel): zoom at the pointer.
            if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
            {
                ZoomBy(Math.Pow(1.0018, e.Delta), e.GetPosition(_stage), animate: false);
                return;
            }
            if (Scroll(0, -e.Delta * 0.8)) return;
            if ((DateTime.Now - wheelAt).TotalMilliseconds < 300) return;
            wheelAt = DateTime.Now;
            if (e.Delta < 0) Next(); else Prev();
        };
    }

    void SpringBackToFit()
    {
        var (xl, _) = RangeX(1);
        var (yl, _) = RangeY(1);
        MoveCamera(1, xl, yl, 240);
    }

    /// <summary>A small picture of a page (the Pages sheet).</summary>
    public Task<BitmapSource?> Thumbnail(int page) => Decode(page, 220);

    /// <summary>The stage, for capturing the page before a curl.</summary>
    public FrameworkElement Stage => _stage;

    public void Close()
    {
        _closed = true;
        StopCamera();
        _relayout.Stop();
        _sharpen.Stop();
        _centerTap.Stop();
        _cache.Clear();
        _a.Source = _b.Source = null;
    }
}
