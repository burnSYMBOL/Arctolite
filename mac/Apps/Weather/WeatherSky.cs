using System.Diagnostics;
using System.Runtime.InteropServices;
using Arctolite.Core.Apps.Almanac;
using Arctolite.Core.Apps.Weather;
using Arctolite.Services;
using Arctolite.UI.Apps.Almanac;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;

namespace Arctolite.UI.Apps.Weather;

/// <summary>What one frame of the sky needs (copied on the UI thread, used on the worker).</summary>
readonly record struct SkyRequest(SkySpec Spec, bool NewScene, int Seed, double Width, double Height, int PixelWidth, int PixelHeight,
    float Scale, double Dt, double Parallax, (double X0, double X1, double Y)[]? Ledges);

/// <summary>
/// The sky's simulation and Skia renderer. A frame is recorded, not painted: the graphics chip paints it with the window
/// (sharp, and its clouds stay on the chip). Used by one frame job at a time, on a pool thread.
/// </summary>
sealed class SkyEngine : IDisposable
{
    readonly SkyFrame _frame = new();
    readonly SkySkiaRenderer _renderer = new();
    WeatherScene? _scene;
    SKPicture? _picture;

    /// <summary>The last frame; whoever takes it owns it.</summary>
    public SKPicture? Take() { var p = _picture; _picture = null; return p; }
    /// <summary>How long the last frame took to simulate and draw, ms.</summary>
    public double LastMs { get; private set; }

    public SkyEngine(Action moonReady)
    {
        _renderer.Moon = (pixels, illumination, limb) =>
        {
            // The Almanac's photographic Moon; it calls back once it's been made.
            var photo = MoonDisc.Photo(pixels, new MoonRender.Request(illumination, limb, 0, false), moonReady);
            if (photo is null || photo.PixelSize.Width != photo.PixelSize.Height) return null;
            int size = photo.PixelSize.Width;
            var px = new byte[size * size * 4];
            var pin = GCHandle.Alloc(px, GCHandleType.Pinned);
            try { photo.CopyPixels(new PixelRect(photo.PixelSize), pin.AddrOfPinnedObject(), px.Length, size * 4); } finally { pin.Free(); }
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

        using var recorder = new SKPictureRecorder();
        _renderer.Render(recorder.BeginRecording(new SKRect(0, 0, r.PixelWidth, r.PixelHeight)), _frame, (float)r.Width, (float)r.Height, r.Scale);
        _picture?.Dispose(); _picture = recorder.EndRecording();
        LastMs = sw.Elapsed.TotalMilliseconds;
    }

    public void Dispose()
    {
        _picture?.Dispose(); _picture = null;
        _renderer.Dispose();
    }
}

/// <summary>When the sky moves on a Mac, and why not.</summary>
static class SkyRules
{
    public const string Off = "“Moving sky” is off", Motion = "Motion is off in Settings", Reduced = "macOS is set to reduce motion", Hidden = "the window can't be seen", Behind = "Weather isn't in front", Saver = "Low Power Mode";
    /// <summary>For the checks.</summary>
    internal static bool? PretendLowPower;
    static bool LowPower => PretendLowPower ?? (!Mac.Quiet && Environment.GetEnvironmentVariable("ARCTOLITE_FULLPOWER") is null && (Mac.Send(Mac.Send(Mac.C("NSProcessInfo"), Mac.S("processInfo")), Mac.S("isLowPowerModeEnabled")) & 0xFF) != 0);
    public static SkyMotion Decide(bool wanted, bool seen, bool front) =>
        !wanted ? new(false, 0, Off) : !Anim.Enabled ? new(false, 0, Motion) : Anim.Reduced ? new(false, 0, Reduced) : !seen ? new(false, 0, Hidden) : !front ? new(false, 0, Behind)
        : LowPower ? new(true, 20, Saver) : new(true, SkyMotionPolicy.FullFps, null);
}

/// <summary>
/// The live sky behind a whole Weather window: Core's <see cref="WeatherScene"/> drawn by <see cref="SkySkiaRenderer"/>
/// on a pool thread and painted by the graphics chip.
/// It moves only while Weather is the window in front and can be seen, and motion is allowed (<see cref="SkyRules"/>);
/// otherwise one still frame stays and nothing runs. The page's scrolling moves the layers at different speeds
/// (<see cref="SetParallax"/>) and near rain splashes on the cards' top edges (<see cref="SetLedges"/>).
/// </summary>
sealed class WeatherSkyView : Control
{
    SkyEngine? _engine;
    SkyShot? _shot; double _shotScale = 1;
    Task? _job;
    SkySpec? _spec;
    bool _newScene, _dirty, _wantMotion = true, _broken;
    int _errors;
    double _parallax;
    (double X0, double X1, double Y)[]? _ledges;
    long _lastStart, _lastStep, _asked;
    bool _seen = true, _front = true; readonly DispatcherTimer _wait = new(DispatcherPriority.Render);

    /// <summary>Whether it's moving now, and why not (or why slower).</summary>
    public SkyMotion Motion { get; private set; } = new(false, 0, SkyRules.Hidden);
    /// <summary>Raised when <see cref="Motion"/> changes.</summary>
    public event Action? MotionChanged;
    /// <summary>Frames drawn so far (the checks: idle is idle).</summary>
    internal int Frames { get; private set; }

    public WeatherSkyView()
    {
        IsHitTestVisible = false; Focusable = false; ClipToBounds = true; _wait.Tick += (_, _) => { _wait.Stop(); Next(); };
        AttachedToVisualTree += (_, _) => { _dirty = true; Evaluate(); };
        DetachedFromVisualTree += (_, _) => Release();
        PropertyChanged += (_, e) => { if (e.Property == IsVisibleProperty) { _dirty = true; Evaluate(); } };
        SizeChanged += (_, _) => { _dirty = true; InvalidateVisual(); Next(); };
    }

    /// <summary>The sky's colour at the very top (the window background under it, scrim included).</summary>
    public Color TopColor => _spec is { } s ? Darken(C(SkyPalette.Gradient(s).Top), SkyPalette.ScrimAlpha(s)) : Color.FromRgb(0x3B, 0x6E, 0xA8);

    public SkySpec? Spec => _spec;

    /// <summary>Shows these conditions; <paramref name="movingSky"/> is Weather's "Moving sky" setting.</summary>
    public void Show(SkySpec spec, bool movingSky)
    {
        if (_spec != spec) { _spec = spec; _newScene = true; _dirty = true; }
        _wantMotion = movingSky;
        Evaluate();
    }

    /// <summary>Whether the window can be seen, and whether it's the one in front.</summary>
    public void Presence(bool seen, bool front) { _seen = seen; _front = front; Evaluate(); }

    /// <summary>How far the page in front has scrolled (view units).</summary>
    public void SetParallax(double offset)
    {
        offset = Math.Max(0, offset);
        if (Math.Abs(offset - _parallax) < 0.5) return;
        _parallax = offset;
        if (!Motion.Moving) { _dirty = true; Next(); }
    }

    /// <summary>The cards' top edges in this view's coordinates (left, right, y): near rain lands on them.</summary>
    public void SetLedges(IEnumerable<(double X0, double X1, double Y)> ledges) => _ledges = ledges.ToArray();

    /// <summary>Works out again whether it may move; starts or pauses the frames.</summary>
    public void Evaluate()
    {
        var m = _broken ? new SkyMotion(false, 0, "it hit an error (it starts again when you reopen Weather)") : SkyRules.Decide(_wantMotion, _seen && IsVisible, _front);
        if (!m.Moving) _wait.Stop(); if (m != Motion) { Motion = m; if (!m.Moving) _lastStep = 0; MotionChanged?.Invoke(); }
        Next();
    }

    bool CanDraw => _seen && IsEffectivelyVisible && VisualRoot is not null && _spec is not null && Bounds.Width >= 2 && Bounds.Height >= 2;

    /// <summary>Asks for the screen's next frame, once, if there's something to draw.</summary>
    void Next()
    {
        if (!CanDraw || !(Motion.Moving || _dirty || _job is not null)) return;
        double left = _dirty || _job is not null ? 0 : 1000.0 / Math.Max(1, Motion.Fps) - Stopwatch.GetElapsedTime(_lastStart).TotalMilliseconds; if (left > 14) { if (!_wait.IsEnabled) { _wait.Interval = TimeSpan.FromMilliseconds(left - 8); _wait.Start(); } return; } _wait.Stop(); // asleep until the next frame is due, not woken by every refresh of the screen
        long now = Environment.TickCount64; if (_asked != 0 && now - _asked < 700) return; // (a frame asked for while the window was covered may never come)
        _asked = now; TopLevel.GetTopLevel(this)?.RequestAnimationFrame(_ => { _asked = 0; OnFrame(); });
    }

    void OnFrame()
    {
        try
        {
            if (_job is { IsCompleted: false }) { Next(); return; }
            if (_job is not null) { var done = _job; _job = null; Present(done); }
            if (!CanDraw) return;
            long now = Stopwatch.GetTimestamp();
            double sinceStart = (now - _lastStart) / (double)Stopwatch.Frequency;
            if (_dirty || Motion.Moving && sinceStart >= 1.0 / Math.Max(1, Motion.Fps) * 0.92) Start(now, Motion.Moving);
            Next();
        }
        catch (Exception ex) { Fail(ex); }
    }

    void Start(long now, bool moving)
    {
        if (_spec is not { } spec) return;
        double w = Bounds.Width, h = Bounds.Height, dpi = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        double scale = dpi; // whole pixels of the screen: the clouds are copied, not resized
        int pw = Math.Max(1, (int)Math.Round(w * scale)), ph = Math.Max(1, (int)Math.Round(h * scale));
        double dt = moving && _lastStep != 0 ? Math.Min(0.1, (now - _lastStep) / (double)Stopwatch.Frequency) : 0;
        var req = new SkyRequest(spec, _newScene, spec.Weather.Code * 31 + (int)spec.Part + 7, w, h, pw, ph, (float)(pw / w), dt, _parallax, _ledges);
        _newScene = false;
        _ledges = null;
        _dirty = false;
        _lastStart = now;
        _lastStep = moving ? now : 0;
        _engine ??= new SkyEngine(() => Dispatcher.UIThread.Post(() => { _dirty = true; Next(); }));
        var engine = _engine;
        _job = Task.Run(() => engine.Run(req));
    }

    void Present(Task done)
    {
        if (done.IsFaulted) { Fail(done.Exception?.GetBaseException() ?? new Exception("frame failed")); return; }
        _errors = 0; if (_engine?.Take() is not { } p) return;
        _shot?.Drop(); _shot = new SkyShot(p); _shotScale = p.CullRect.Width / Math.Max(1, Bounds.Width);
        Frames++;
        InvalidateVisual();
    }

    void Fail(Exception ex)
    {
        Log.Note("Weather sky frame: " + ex.Message);
        if (++_errors < 3) { _dirty = true; Next(); return; }
        // Three in a row: stop moving (the last frame stays) until Weather is opened again.
        _broken = true; _dirty = false;
        Evaluate();
    }

    public override void Render(DrawingContext dc)
    {
        if (_shot is { } shot) dc.Custom(new SkyPaint(shot, new Rect(Bounds.Size), _shotScale));
    }

    /// <summary>Gives back the memory of a sky that isn't shown.</summary>
    public void Release()
    {
        var engine = _engine;
        _engine = null; _newScene = true; _dirty = true; _asked = 0;
        if (engine is null) return;
        if (_job is { } job) { _job = null; job.ContinueWith(_ => engine.Dispose(), TaskScheduler.Default); }
        else engine.Dispose();
    }

    static Color C(uint argb) => Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
    static Color Darken(Color c, double by) => Color.FromRgb((byte)(c.R * (1 - by)), (byte)(c.G * (1 - by)), (byte)(c.B * (1 - by)));
}

/// <summary>One recorded frame, let go when neither the control nor a drawing of the window needs it any more.</summary>
sealed class SkyShot(SKPicture picture) { int _users = 1; public SKPicture Picture => picture; public void Keep() => Interlocked.Increment(ref _users); public void Drop() { if (Interlocked.Decrement(ref _users) == 0) picture.Dispose(); } }

/// <summary>Has the window's own Skia (the graphics chip) paint a frame.</summary>
sealed class SkyPaint : ICustomDrawOperation
{
    readonly SkyShot _shot; readonly double _scale; int _gone; public Rect Bounds { get; }
    public SkyPaint(SkyShot shot, Rect bounds, double scale) { _shot = shot; Bounds = bounds; _scale = scale; shot.Keep(); }
    public bool HitTest(Point p) => false; public bool Equals(ICustomDrawOperation? other) => ReferenceEquals(this, other); public void Dispose() { if (Interlocked.Exchange(ref _gone, 1) == 0) _shot.Drop(); }
    public void Render(ImmediateDrawingContext dc)
    {
        if (dc.TryGetFeature<ISkiaSharpApiLeaseFeature>() is not { } f) return; using var lease = f.Lease(); var c = lease.SkCanvas;
        c.Save(); c.ClipRect(new SKRect(0, 0, (float)Bounds.Width, (float)Bounds.Height)); c.Scale((float)(1 / _scale)); c.DrawPicture(_shot.Picture); c.Restore();
    }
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
        _b.IsVisible = false;
        _b.Opacity = 0;
        _a.MotionChanged += () => { if (_front == _a) MotionChanged?.Invoke(); };
        _b.MotionChanged += () => { if (_front == _b) MotionChanged?.Invoke(); };
    }

    public WeatherSkyView Front => _front;
    public void Presence(bool seen, bool front) { _a.Presence(seen, front); _b.Presence(seen, front); }
    public void Evaluate() { _a.Evaluate(); _b.Evaluate(); }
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
        if (key != _backKey || !_back.IsVisible)
        {
            Anim.Set(_back, OpacityProperty, 0);
            _back.IsVisible = true;
        }
        _back.Show(spec, movingSky);
        _backKey = key;
        // Swap: the new sky is in front and fades in over the old one, which then goes to sleep.
        (_front, _back) = (_back, _front);
        (_frontKey, _backKey) = (_backKey, _frontKey);
        _front.ZIndex = 1;
        _back.ZIndex = 0;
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
        if (key != _backKey || !_back.IsVisible)
        {
            _backKey = key;
            _back.Show(spec, movingSky);
            _back.IsVisible = true;
        }
        _back.ZIndex = 1;
        _front.ZIndex = 0;
        Anim.Set(_back, OpacityProperty, Math.Clamp(progress, 0, 1));
    }

    /// <summary>The swipe went back: the peeking sky fades away.</summary>
    public void EndPeek()
    {
        if (!_back.IsVisible) return;
        var back = _back;
        int gen = ++_fadeGen;
        Anim.Fade(back, 0, 220, () => { if (gen == _fadeGen) Sleep(back); });
    }

    void Sleep(WeatherSkyView v)
    {
        if (v == _front) return;
        v.IsVisible = false;
        Anim.Set(v, OpacityProperty, 0);
        v.Release();
        _front.ZIndex = 1;
        v.ZIndex = 0;
    }

    public void SetParallax(double offset) => _front.SetParallax(offset);

    public void SetLedges(IEnumerable<(double X0, double X1, double Y)> ledges) => _front.SetLedges(ledges);
}

/// <summary>The Windows app's SkiaSharp is newer and builds paths with this; here it's a path itself.</summary>
sealed class SKPathBuilder : IDisposable
{
    SKPath? _p = new();
    public void MoveTo(float x, float y) => _p!.MoveTo(x, y);
    public void LineTo(float x, float y) => _p!.LineTo(x, y);
    public void Close() => _p!.Close();
    public SKPath Detach() { var p = _p!; _p = null; return p; }
    public void Dispose() => _p?.Dispose();
}
