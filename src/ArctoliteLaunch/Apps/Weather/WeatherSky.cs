using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Arctolite.Core.Apps.Almanac;
using Arctolite.Core.Apps.Weather;
using Arctolite.Core.Settings;
using Arctolite.Services;
using Arctolite.UI.Apps.Almanac;
using SkiaSharp;

namespace Arctolite.UI.Apps.Weather;

/// <summary>What one frame of the sky needs (copied on the UI thread, used on the worker).</summary>
readonly record struct SkyRequest(SkySpec Spec, bool NewScene, int Seed, double Width, double Height, int PixelWidth, int PixelHeight,
    float Scale, double Dt, double Parallax, (double X0, double X1, double Y)[]? Ledges);

/// <summary>
/// The sky's simulation and Skia renderer, drawing into its own pixel buffer. Used by one frame job at a time, on a
/// pool thread (never while the UI thread copies <see cref="Buffer"/>).
/// </summary>
sealed class SkyEngine : IDisposable
{
    readonly SkyFrame _frame = new();
    readonly SkySkiaRenderer _renderer = new();
    WeatherScene? _scene;
    SKBitmap? _buffer;
    SKCanvas? _canvas;

    public SKBitmap? Buffer => _buffer;
    /// <summary>How long the last frame took to simulate and draw, ms.</summary>
    public double LastMs { get; private set; }

    public SkyEngine(Action moonReady)
    {
        _renderer.Moon = (pixels, illumination, limb) =>
        {
            // The Almanac's photographic Moon (a frozen bitmap, so readable here); it calls back once it's been made.
            var photo = MoonDisc.Photo(pixels, new MoonRender.Request(illumination, limb, 0, false), moonReady);
            if (photo is null) return null;
            int size = photo.PixelWidth;
            if (photo.PixelHeight != size || photo.Format != PixelFormats.Pbgra32) return null;
            var px = new byte[size * size * 4];
            photo.CopyPixels(px, size * 4, 0);
            return (px, size);
        };
    }

    public void Run(SkyRequest r)
    {
        var sw = Stopwatch.StartNew();
        if (r.NewScene || _scene is null)
        {
            _scene = new WeatherScene(r.Spec, r.Width, r.Height, r.Seed);
            // Let it run a moment so the first frame looks settled (rain everywhere, drifting flakes), still frames included.
            for (int i = 0; i < 45; i++) _scene.Step(1 / 30.0);
        }
        else _scene.Resize(r.Width, r.Height);
        if (r.Ledges is not null) _scene.SetLedges(r.Ledges);
        _scene.Parallax = r.Parallax;
        if (r.Dt > 0) _scene.Step(r.Dt);
        _scene.Draw(_frame);

        if (_buffer is null || _buffer.Width != r.PixelWidth || _buffer.Height != r.PixelHeight)
        {
            _canvas?.Dispose();
            _buffer?.Dispose();
            _buffer = new SKBitmap(new SKImageInfo(r.PixelWidth, r.PixelHeight, SKColorType.Bgra8888, SKAlphaType.Premul));
            _canvas = new SKCanvas(_buffer);
        }
        _renderer.Render(_canvas!, _frame, (float)r.Width, (float)r.Height, r.Scale);
        _canvas!.Flush();
        LastMs = sw.Elapsed.TotalMilliseconds;
    }

    public void Dispose()
    {
        _canvas?.Dispose();
        _buffer?.Dispose();
        _renderer.Dispose();
        _canvas = null;
        _buffer = null;
    }
}

/// <summary>
/// The live sky behind a whole Weather window: Core's <see cref="WeatherScene"/> drawn by <see cref="SkySkiaRenderer"/>
/// on a pool thread at a reduced resolution (adapting to how fast this PC draws it) into a WriteableBitmap that WPF
/// scales up. Paced from CompositionTarget.Rendering at up to 60 frames a second (30 on battery saver or software
/// rendering); paused while the window is minimized or the view hidden; a single still frame when Weather's "Moving
/// sky" is off or Arctolite's own Animations / Reduce motion say so (<see cref="SkyMotionPolicy"/>). The page's
/// scrolling moves the layers at different speeds (<see cref="SetParallax"/>) and near rain splashes on the cards' top
/// edges (<see cref="SetLedges"/>). No shared Theme brushes.
/// </summary>
/// <remarks>
/// Why the 3.3 sky sat still on many PCs: it only moved when <c>Anim.Reduced</c> and <c>Anim.LowPower</c> were both
/// false. <c>Anim.Reduced</c> is also true whenever Windows' client-area animation flag is off (tablets set to "best
/// performance", remote sessions, "Animation effects" off) and <c>Anim.LowPower</c> whenever the PC runs on battery
/// with Battery saver on "Auto" (the default) — the normal state of a tablet. The decision was also taken once per page,
/// so plugging in never started it. Now the sky checks <see cref="SkyMotionPolicy"/> every few seconds, battery saver
/// only lowers the frame rate, and the state is logged and shown in Weather's settings.
/// </remarks>
sealed class WeatherSkyView : FrameworkElement
{
    const double MinQuality = 0.3, MaxQuality = 0.75, StartQuality = 0.6;

    readonly DrawingVisual _visual = new();
    SkyEngine? _engine;
    WriteableBitmap? _bitmap;
    Task? _job;
    SkySpec? _spec;
    bool _newScene, _dirty, _wantMotion = true, _hooked, _broken;
    int _errors;
    double _parallax;
    (double X0, double X1, double Y)[]? _ledges;
    double _quality = StartQuality, _emaMs = -1;
    long _lastStart, _lastStep, _lastQualityChange;
    Window? _window;
    DispatcherTimer? _policyTimer;
    readonly Seen.PresenceWatch _seen;
    static string? _logged;

    /// <summary>Whether it's moving now, and why not (or why slower).</summary>
    public SkyMotion Motion { get; private set; } = new(false, 0, SkyMotionPolicy.HiddenReason);
    /// <summary>Raised when <see cref="Motion"/> changes.</summary>
    public event Action? MotionChanged;

    public WeatherSkyView()
    {
        AddVisualChild(_visual);
        RenderOptions.SetBitmapScalingMode(_visual, BitmapScalingMode.Linear);
        IsHitTestVisible = false;
        Focusable = false;
        Loaded += (_, _) =>
        {
            _window = Window.GetWindow(this);
            if (_window is not null) _window.StateChanged += OnWindowState;
            if (_policyTimer is null)
            {
                _policyTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(3) };
                _policyTimer.Tick += (_, _) => Evaluate();
            }
            if (_seen.IsSeen) _policyTimer.Start();
            _dirty = true;
            Evaluate();
        };
        Unloaded += (_, _) =>
        {
            if (_window is not null) _window.StateChanged -= OnWindowState;
            _window = null;
            _policyTimer?.Stop();
            Hook(false);
            ReleaseEngine();
        };
        IsVisibleChanged += (_, _) => { _dirty = true; Evaluate(); };
        SizeChanged += (_, _) => { _dirty = true; DrawBitmap(); UpdateHook(); };
        // 3.17: minimised, covered, on another desktop, display off or locked: no frames and no policy checks; the sky
        // carries on from where it was (one fresh frame first) when it's seen again.
        _seen = Seen.PresenceWatch.Attach(this, seen =>
        {
            if (seen) { if (IsLoaded) _policyTimer?.Start(); }
            else _policyTimer?.Stop();
            _dirty = true;
            Evaluate();
        });
    }

    protected override int VisualChildrenCount => 1;
    protected override Visual GetVisualChild(int index) => _visual;

    /// <summary>The sky's colour at the very top (the window background under it, scrim included).</summary>
    public Color TopColor => _spec is { } s ? Darken(C(SkyPalette.Gradient(s).Top), SkyPalette.ScrimAlpha(s)) : Color.FromRgb(0x3B, 0x6E, 0xA8);

    public SkySpec? Spec => _spec;

    /// <summary>Shows these conditions; <paramref name="movingSky"/> is Weather's "Moving sky" setting.</summary>
    public void Show(SkySpec spec, bool movingSky)
    {
        if (_spec != spec) { _spec = spec; _newScene = true; }
        _wantMotion = movingSky;
        _dirty = true;
        Evaluate();
    }

    /// <summary>How far the page in front has scrolled (view units).</summary>
    public void SetParallax(double offset)
    {
        offset = Math.Max(0, offset);
        if (Math.Abs(offset - _parallax) < 0.5) return;
        _parallax = offset;
        if (!Motion.Moving) { _dirty = true; UpdateHook(); }
    }

    /// <summary>The cards' top edges in this view's coordinates (left, right, y): near rain lands on them.</summary>
    public void SetLedges(IEnumerable<(double X0, double X1, double Y)> ledges) => _ledges = ledges.ToArray();

    void OnWindowState(object? sender, EventArgs e) { _dirty = true; Evaluate(); }

    /// <summary>Re-reads the settings, battery and visibility; starts or pauses the frames.</summary>
    void Evaluate()
    {
        SkyMotion m;
        try { m = SkyMotionPolicy.Decide(Conditions()); }
        catch (Exception ex) { Log.Note("Weather sky: " + ex.Message); m = new(false, 0, "it couldn't check the settings"); }
        if (_broken && m.Moving) m = new(false, 0, "it hit an error (it restarts when you reopen Weather; see the log)");
        if (m != Motion)
        {
            Motion = m;
            // Log the reason once per change (minimized or hidden isn't worth a line).
            var line = m.Describe();
            if (m.Reason != SkyMotionPolicy.HiddenReason && line != _logged) { _logged = line; Log.Note(line); }
            MotionChanged?.Invoke();
        }
        UpdateHook();
    }

    SkyMotionConditions Conditions()
    {
        var s = AccentFx.Settings;
        bool showing = IsLoaded && IsVisible && _window is { WindowState: not WindowState.Minimized, IsVisible: true } && _seen.IsSeen;
        bool saver = false, onAc = true;
        try { var b = DeviceStatus.GetBattery(); saver = b.Saver; onAc = b.OnAc || !b.Present; } catch { }
        bool software = (RenderCapability.Tier >> 16) == 0;
        if (_window is not null && PresentationSource.FromVisual(_window) is HwndSource { CompositionTarget.RenderMode: RenderMode.SoftwareOnly }) software = true;
        return new SkyMotionConditions
        {
            MovingSky = _wantMotion,
            AnimationsEnabled = s?.Animations.Enabled ?? Anim.Enabled,
            ReduceMotion = s?.Animations.ReducedMotion ?? false,
            Showing = showing,
            SaverMode = s?.Performance.BatterySaver ?? BatterySaver.Auto,
            WindowsSaverOn = saver,
            OnAc = onAc,
            SoftwareRendering = software,
            WindowsAnimations = SystemParameters.ClientAreaAnimation,
        };
    }

    bool CanDraw => IsLoaded && IsVisible && _window is { WindowState: not WindowState.Minimized } && _seen.IsSeen && _spec is not null && ActualWidth >= 2 && ActualHeight >= 2;

    void UpdateHook() => Hook(CanDraw && (Motion.Moving || _dirty) || _job is not null);

    void Hook(bool on)
    {
        if (on == _hooked) return;
        _hooked = on;
        if (on) { _lastStep = 0; CompositionTarget.Rendering += OnRendering; }
        else CompositionTarget.Rendering -= OnRendering;
    }

    void OnRendering(object? sender, EventArgs e)
    {
        try
        {
            if (_job is { IsCompleted: false }) return;
            if (_job is not null) { var done = _job; _job = null; Present(done); }
            if (!CanDraw) { UpdateHook(); return; }
            bool moving = Motion.Moving;
            if (!moving && !_dirty) { UpdateHook(); return; }
            long now = Stopwatch.GetTimestamp();
            double sinceStart = (now - _lastStart) / (double)Stopwatch.Frequency;
            if (moving && !_dirty && sinceStart < 1.0 / Math.Max(1, Motion.Fps) * 0.92) return;
            Start(now, moving);
        }
        catch (Exception ex) { Fail(ex); }
    }

    void Start(long now, bool moving)
    {
        if (_spec is not { } spec) return;
        double w = ActualWidth, h = ActualHeight;
        double dpi = 1;
        try { dpi = VisualTreeHelper.GetDpi(this).DpiScaleX; } catch { }
        // A reduced resolution, scaled up by WPF (the sky is soft anyway), capped in pixels too (fewer at 30 fps).
        double scale = dpi * _quality;
        double cap = Motion.Fps is > 0 and <= 30 ? 900_000 : 1_500_000;
        if (w * h * scale * scale > cap) scale = Math.Sqrt(cap / (w * h));
        int pw = Math.Max(1, (int)Math.Round(w * scale)), ph = Math.Max(1, (int)Math.Round(h * scale));
        double dt = moving && _lastStep != 0 ? Math.Min(0.1, (now - _lastStep) / (double)Stopwatch.Frequency) : 0;
        var req = new SkyRequest(spec, _newScene, spec.Weather.Code * 31 + (int)spec.Part + 7, w, h, pw, ph, (float)(pw / w), dt, _parallax, _ledges);
        _newScene = false;
        _ledges = null;
        _dirty = false;
        _lastStart = now;
        _lastStep = moving ? now : 0;
        _engine ??= new SkyEngine(() => Dispatcher.BeginInvoke(() => { _dirty = true; UpdateHook(); }));
        var engine = _engine;
        _job = Task.Run(() => engine.Run(req));
    }

    void Present(Task done)
    {
        if (done.IsFaulted) { Fail(done.Exception?.GetBaseException() ?? new Exception("frame failed")); return; }
        _errors = 0;
        var buf = _engine?.Buffer;
        if (buf is null) return;
        if (_bitmap is null || _bitmap.PixelWidth != buf.Width || _bitmap.PixelHeight != buf.Height)
        {
            _bitmap = new WriteableBitmap(buf.Width, buf.Height, 96, 96, PixelFormats.Pbgra32, null);
            _bitmap.WritePixels(new Int32Rect(0, 0, buf.Width, buf.Height), buf.GetPixels(), buf.ByteCount, buf.RowBytes);
            DrawBitmap();
        }
        else _bitmap.WritePixels(new Int32Rect(0, 0, buf.Width, buf.Height), buf.GetPixels(), buf.ByteCount, buf.RowBytes);
        Adapt(_engine!.LastMs);
    }

    /// <summary>Lowers the resolution when frames take too long on this PC, raises it again when there's room.</summary>
    void Adapt(double ms)
    {
        if (!Motion.Moving) return;
        _emaMs = _emaMs < 0 ? ms : _emaMs * 0.9 + ms * 0.1;
        long now = Stopwatch.GetTimestamp();
        if ((now - _lastQualityChange) / (double)Stopwatch.Frequency < 1.5) return;
        double budget = 1000.0 / Math.Max(1, Motion.Fps) * 0.6;
        double q = _quality;
        if (_emaMs > budget && q > MinQuality) q = Math.Max(MinQuality, q * 0.82);
        else if (_emaMs < budget * 0.4 && q < MaxQuality) q = Math.Min(MaxQuality, q * 1.1);
        if (q != _quality) { _quality = q; _lastQualityChange = now; _emaMs = -1; }
    }

    void Fail(Exception ex)
    {
        Log.Note("Weather sky frame: " + ex.Message);
        if (++_errors < 3) return;
        // Three in a row: stop moving (the last frame stays) until Weather is opened again.
        _broken = true;
        Evaluate();
    }

    void DrawBitmap()
    {
        using var dc = _visual.RenderOpen();
        if (_bitmap is not null && ActualWidth > 0 && ActualHeight > 0) dc.DrawImage(_bitmap, new Rect(0, 0, ActualWidth, ActualHeight));
    }

    void ReleaseEngine()
    {
        var engine = _engine;
        _engine = null;
        _newScene = true;
        if (engine is null) return;
        if (_job is { } job) { _job = null; job.ContinueWith(_ => engine.Dispose(), TaskScheduler.Default); }
        else engine.Dispose();
    }

    static Color C(uint argb) => Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);

    static Color Darken(Color c, double by) => Color.FromRgb((byte)(c.R * (1 - by)), (byte)(c.G * (1 - by)), (byte)(c.B * (1 - by)));
}

/// <summary>
/// Two skies, so moving between places crossfades: while you swipe, the next place's sky fades in under your finger
/// (<see cref="Peek"/>); showing a place fades its sky in over the last one. Only the sky in front gets the page's
/// scrolling and cards.
/// </summary>
sealed class WeatherSkyStack : Grid
{
    readonly WeatherSkyView _a = new(), _b = new();
    WeatherSkyView _front, _back;
    string? _frontKey, _backKey;
    int _fadeGen;

    public WeatherSkyStack()
    {
        _front = _a;
        _back = _b;
        IsHitTestVisible = false;
        Children.Add(_a);
        Children.Add(_b);
        _b.Visibility = Visibility.Collapsed;
        _b.Opacity = 0;
        _a.MotionChanged += () => { if (_front == _a) MotionChanged?.Invoke(); };
        _b.MotionChanged += () => { if (_front == _b) MotionChanged?.Invoke(); };
    }

    public WeatherSkyView Front => _front;
    /// <summary>The sky in front started, paused or changed speed.</summary>
    public event Action? MotionChanged;

    /// <summary>Shows place <paramref name="key"/>'s sky: at once when it's already in front, else fading in over the last one.</summary>
    public void Show(string key, SkySpec spec, bool movingSky)
    {
        if (key == _frontKey)
        {
            _front.Show(spec, movingSky);
            EndPeek();
            return;
        }
        int gen = ++_fadeGen;
        if (key != _backKey || _back.Visibility != Visibility.Visible)
        {
            Anim.Set(_back, OpacityProperty, 0);
            _back.Visibility = Visibility.Visible;
        }
        _back.Show(spec, movingSky);
        _backKey = key;
        // Swap: the new sky is in front and fades in over the old one, which then goes to sleep.
        (_front, _back) = (_back, _front);
        (_frontKey, _backKey) = (_backKey, _frontKey);
        Panel.SetZIndex(_front, 1);
        Panel.SetZIndex(_back, 0);
        var old = _back;
        if (old.Spec is null) { Anim.Set(_front, OpacityProperty, 1); Sleep(old); }
        else Anim.Fade(_front, 1, 420, () => { if (gen == _fadeGen) Sleep(old); });
        MotionChanged?.Invoke();
    }

    /// <summary>During a swipe: place <paramref name="key"/>'s sky shows through by <paramref name="progress"/> (0–1).</summary>
    public void Peek(string key, SkySpec spec, bool movingSky, double progress)
    {
        if (key == _frontKey) return;
        ++_fadeGen;
        if (key != _backKey || _back.Visibility != Visibility.Visible)
        {
            _backKey = key;
            _back.Show(spec, movingSky);
            _back.Visibility = Visibility.Visible;
        }
        Panel.SetZIndex(_back, 1);
        Panel.SetZIndex(_front, 0);
        Anim.Set(_back, OpacityProperty, Math.Clamp(progress, 0, 1));
    }

    /// <summary>The swipe went back: the peeking sky fades away.</summary>
    public void EndPeek()
    {
        if (_back.Visibility != Visibility.Visible) return;
        var back = _back;
        int gen = ++_fadeGen;
        Anim.Fade(back, 0, 220, () => { if (gen == _fadeGen) Sleep(back); });
    }

    void Sleep(WeatherSkyView v)
    {
        if (v == _front) return;
        v.Visibility = Visibility.Collapsed;
        Anim.Set(v, OpacityProperty, 0);
        Panel.SetZIndex(_front, 1);
        Panel.SetZIndex(v, 0);
    }

    public void SetParallax(double offset) => _front.SetParallax(offset);

    public void SetLedges(IEnumerable<(double X0, double X1, double Y)> ledges) => _front.SetLedges(ledges);
}
