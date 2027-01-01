using System.Runtime.InteropServices;
using Arctolite.Core.Apps.Podcasts;
using Arctolite.Core.Power;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Podcasts;

/// <summary>
/// Plays one episode at a time with Apple's AVPlayer: the downloaded file when there is one, else the stream. Speed
/// 0.5–3× (voices keep their pitch), skip back 15 / forward 30, and the place is reported so the window saves it.
/// Paused, nothing runs; after a while the connection and the Mac's sound output are let go too.
/// </summary>
public sealed class PodcastPlayer : IDisposable
{
    /// <summary>The off-screen checks: never a sound.</summary>
    public static bool Silent { get; set; }
    static readonly Dictionary<long, PodcastPlayer> Open_ = new(); static long _numbers;
    readonly nint _p; readonly DispatcherTimer _tick, _idle; long _number; int _state; bool _want, _ready; double _speed = 1, _volume = 1, _length;
    double? _releasedAt; bool _seen = true, _soon, _again;

    public event Action? StateChanged;
    /// <summary>Twice a second while playing and somebody can see it, else every five seconds.</summary>
    public event Action? PositionChanged;
    /// <summary>The episode played to its end.</summary>
    public event Action? Ended;
    public event Action<string>? Error;

    public Episode? Episode { get; private set; }

    public PodcastPlayer()
    {
        unsafe { _p = Pod.pod_new(&OnTold, Silent ? 1 : 0); }
        _tick = new DispatcherTimer(DispatcherPriority.Background); _tick.Tick += (_, _) => { if (Episode is not null) PositionChanged?.Invoke(); }; Pace();
        _idle = new DispatcherTimer(); _idle.Tick += (_, _) => { _idle.Stop(); Release(); };
    }

    [UnmanagedCallersOnly]
    static unsafe void OnTold(long n, int what, double v, byte* text)
    {
        var t = text is null ? "" : Marshal.PtrToStringUTF8((nint)text) ?? "";
        Dispatcher.UIThread.Post(() => { if (Open_.TryGetValue(n, out var p) && p._number == n) p.Told(what, v, t); });
    }
    void Told(int what, double v, string text)
    {
        switch (what)
        {
            case 1: { int was = _state; _state = (int)v; if (_state == 0 && was == 2 && _ready) _want = false; /* macOS itself paused it */ Changed(); break; }
            case 2: { bool first = !_ready; _ready = true; if (v > 0) _length = v; if (first) SendGaps(); Changed(); break; }
            case 5: Picture = ((int)(v / 10000), (int)(v % 10000)); PictureChanged?.Invoke(); break;
            case 6: Apart = ApartSeen = false; PictureChanged?.Invoke(); break;
            case 7: ApartSeen = v != 0; PictureChanged?.Invoke(); break;
            case 3: _want = false; _state = 0; Changed(); Ended?.Invoke(); break;
            case 4 when !_ready && !_again && _want && Episode is { File: null } same: { double at = Position; _again = true; Load(same, true, at, again: true); break; } // these addresses are made for one listener and moment: ask once more
            case 4: { double at = Position; _want = false; _state = 0; _releasedAt = at; Pod.pod_let_go(_p); Error?.Invoke("Couldn't play “" + Episode?.Title + "”: " + Why((int)v, text)); Changed(); break; }
        }
    }
    static string Why(int code, string text) => code switch
    {
        -1009 or -1020 => "you're not online. Downloaded episodes play without the internet.",
        -1001 => "the server took too long to answer.",
        -1003 or -1004 or -1005 or -1006 => "the connection was lost. Click play to go on.",
        -1100 or -1102 or -12938 or -12660 => "the file isn't there any more.",
        -11828 or -11829 or -11850 or -12847 or -12894 => "this Mac can't play this kind of file.",
        _ => text.Length > 0 ? text : "something went wrong (" + code + ").",
    };

    void Changed()
    {
        bool run = IsPlaying;
        if (run && !_tick.IsEnabled) _tick.Start(); else if (!run && _tick.IsEnabled) { _tick.Stop(); if (Episode is not null) PositionChanged?.Invoke(); }
        _idle.Stop(); if (!run && Episode is { } e && _releasedAt is null) { _idle.Interval = TimeSpan.FromSeconds(e.File is null ? 120 : 20); _idle.Start(); }
        StateChanged?.Invoke();
    }

    /// <summary>Somebody can see the position (else it's only followed now and then, to save it).</summary>
    public bool Seen { get => _seen; set { if (_seen == value) return; _seen = value; Pace(); if (value && IsPlaying) PositionChanged?.Invoke(); } }
    /// <summary>The sleep timer is about to run out: look more often, to fade out smoothly.</summary>
    public bool Soon { get => _soon; set { if (_soon == value) return; _soon = value; Pace(); } }
    void Pace() { var t = TimeSpan.FromMilliseconds(_soon ? 200 : _seen ? 500 : 5000); if (_tick.Interval != t) _tick.Interval = t; }

    // ───────── the picture of a video episode ─────────

    /// <summary>The picture's size (0: only sound).</summary>
    public (int W, int H) Picture { get; private set; }
    /// <summary>It's shown in a window of its own.</summary>
    public bool Apart { get; private set; }
    /// <summary>That window can be seen now (or the picture floats over the others).</summary>
    public bool ApartSeen { get; internal set; }
    public event Action? PictureChanged;
    /// <summary>The picture in a window of its own, with Apple's controls: picture in picture, full screen, AirPlay.</summary>
    public void Watch() { if (Picture.W == 0 || Episode is null) return; Apart = true; if (!Mac.Quiet) Pod.pod_watch(_p, Episode.Title); PictureChanged?.Invoke(); }
    public void Unwatch() { if (!Apart) return; if (!Mac.Quiet) Pod.pod_unwatch(_p); Apart = ApartSeen = false; PictureChanged?.Invoke(); }
    /// <summary>The newest picture into a bitmap; false when there's no new one.</summary>
    public bool Frame(WriteableBitmap to) { if (_releasedAt is not null || !_ready) return false; using var l = to.Lock(); return Pod.pod_frame(_p, l.Address, l.Size.Width, l.Size.Height, l.RowBytes) != 0; }
    public void NoFrames() => Pod.pod_frames_off(_p);

    // ───────── pauses and voices ─────────

    double[]? _gaps; bool _boost;
    /// <summary>Quiet voices louder, loud ones not.</summary>
    public bool Boost { get => _boost; set { if (_boost == value) return; _boost = value; Pod.pod_boost(_p, value ? 1 : 0); } }
    internal double Boosted => Pod.pod_boosted(_p);
    /// <summary>Pauses to jump over in this episode (pairs of from and to); null: none.</summary>
    public double[]? Gaps { get => _gaps; set { _gaps = value; SendGaps(); } }
    unsafe void SendGaps()
    {
        if (!_ready || _releasedAt is not null) return; var send = new List<double>(); double least = 0.35 + 0.3 * _speed; // a jump itself takes a moment: only where it's worth it
        if (_gaps is { } g) for (int i = 0; i + 1 < g.Length; i += 2) if (g[i + 1] - g[i] > least) { send.Add(g[i]); send.Add(g[i + 1]); }
        fixed (double* p = send.ToArray()) Pod.pod_gaps(_p, p, send.Count / 2);
    }
    /// <summary>Seconds of pauses jumped over since the last time it was asked.</summary>
    public double TakeSaved() => Pod.pod_saved(_p);

    /// <summary>A timer runs (the checks).</summary>
    internal bool Busy => _tick.IsEnabled;

    /// <summary>Paused long enough: let go of the stream and the sound output, keeping the episode and the spot.</summary>
    internal void Release() { if (Episode is null || IsPlaying || Apart || _releasedAt is not null) return; _releasedAt = Position; _number = ++_numbers; Pod.pod_let_go(_p); _state = 0; }

    public bool IsPlaying => _state == 2 || _want;
    /// <summary>Waiting for the first or more sound.</summary>
    public bool IsBuffering => _want && (_state == 1 || !_ready);
    public double Position => Episode is null ? 0 : _releasedAt ?? Pod.pod_position(_p);
    /// <summary>The file's own length once it's known, else the feed's.</summary>
    public double Duration => _length > 0 ? _length : Episode?.Duration ?? 0;
    /// <summary>The length is from the file itself.</summary>
    public bool LengthKnown => _length > 0;
    public double Speed { get => _speed; set { var v = Playback.ClampSpeed(value); bool other = v != _speed; _speed = v; Pod.pod_rate(_p, _speed); if (other && _gaps is not null) SendGaps(); } }
    public double Volume { get => _volume; set { _volume = Math.Clamp(value, 0, 1); Pod.pod_volume(_p, _volume); } }
    /// <summary>The speed the sound really has now, and whether voices keep their pitch (the checks).</summary>
    internal (double Rate, bool Pitch) Running { get { unsafe { int k; var r = Pod.pod_running(_p, &k); return (r, k == 1); } } }

    /// <summary>Loads an episode (the file if downloaded, else the stream) at <paramref name="at"/> seconds.</summary>
    public async void Load(Episode e, bool play, double at, bool again = false)
    {
        _again = again; if (Episode?.Id != e.Id) { _gaps = null; if (Picture.W > 0) { Picture = default; PictureChanged?.Invoke(); } }
        Open_.Remove(_number); long n = _number = ++_numbers; Open_[n] = this; Episode = e; _want = play; _ready = false; _state = 0; _releasedAt = null; _length = 0; Pod.pod_let_go(_p); _idle.Stop();
        if (!play) { _releasedAt = at; Changed(); return; } // nothing is fetched before it's asked for
        _releasedAt = at; Changed(); string where; bool file = e.File is { } f && File.Exists(f);
        try { where = file ? e.File! : await PodcastWeb.PlayableAsync(e.AudioUrl); }
        catch (Exception x) when (x is HttpRequestException or IOException or OperationCanceledException or FormatException) { if (n == _number) { _want = false; Error?.Invoke("Couldn't play “" + e.Title + "”: " + PodcastWeb.Kind(x)); Changed(); } return; }
        if (n != _number || Episode is null) return;
        var login = !file && Uri.TryCreate(where, UriKind.Absolute, out var host) ? await PodcastLogins.For(host) : null; if (n != _number || Episode is null) return; Pod.pod_login(_p, login is null ? null : new Uri(where).IdnHost, login is null ? 0 : new Uri(where).Port, login?.Name, login?.Password);
        at = _releasedAt ?? at; _releasedAt = null; // moved or paused meanwhile
        if (Pod.pod_open(_p, n, where, file ? 1 : 0, at, _want ? 1 : 0, PodcastWeb.Agent) == 0) { _want = false; _releasedAt = at; Error?.Invoke("Couldn't play “" + e.Title + "”: its address isn't one."); }
        Changed();
    }

    public void Play()
    {
        if (Episode is null) return; if (_want) return;
        if (_releasedAt is { } back) { Load(Episode, true, back); return; }
        _want = true; Pod.pod_play(_p); Changed();
    }
    public void Pause() { _want = false; Pod.pod_pause(_p); if (_state != 0) _state = 0; Changed(); }
    public void Toggle() { if (IsPlaying) Pause(); else Play(); }
    public void Seek(double seconds)
    {
        if (Episode is null) return; seconds = Math.Max(0, seconds); if (_length > 0) seconds = Math.Min(seconds, _length);
        if (_releasedAt is not null) _releasedAt = seconds; else Pod.pod_seek(_p, seconds); PositionChanged?.Invoke();
    }
    public void SkipBy(double by) => Seek(Playback.Skip(Position, by, Duration));

    /// <summary>Stops and lets go of the episode.</summary>
    public void Stop() { Open_.Remove(_number); _number = ++_numbers; _want = false; _state = 0; Episode = null; _releasedAt = null; _length = 0; _gaps = null; Unwatch(); Pod.pod_let_go(_p); if (Picture.W > 0) { Picture = default; PictureChanged?.Invoke(); } Changed(); }
    public void Dispose() { Stop(); _tick.Stop(); _idle.Stop(); Pod.pod_free(_p); }
}

/// <summary>
/// Control Center, the lock screen and the media keys: the episode, show and artwork; next / previous (and the skip
/// buttons) go forward and back as many seconds as set. The off-screen checks don't publish anything.
/// </summary>
public sealed class PodcastMediaSession
{
    static PodcastMediaSession? _me; int _version; bool _any;
    public event Action? PlayPressed, PausePressed, TogglePressed, NextPressed, PreviousPressed; public event Action<double>? SeekRequested;
    /// <summary>What macOS was told last (the checks).</summary>
    internal string Said { get; private set; } = "";
    public PodcastMediaSession() { _me = this; if (!Mac.Quiet) unsafe { Pod.pod_keys(&OnKey); } }
    [UnmanagedCallersOnly] static void OnKey(int what, double v) => Dispatcher.UIThread.Post(() => _me?.Do(what, v));
    internal void Do(int what, double v) { switch (what) { case 0: PlayPressed?.Invoke(); break; case 1: PausePressed?.Invoke(); break; case 2: TogglePressed?.Invoke(); break; case 3: NextPressed?.Invoke(); break; case 4: PreviousPressed?.Invoke(); break; case 5: SeekRequested?.Invoke(v); break; } }

    public async Task SetEpisode(Episode e, Podcast? show, string? artFile)
    {
        int v = ++_version; var art = artFile is null ? null : await Task.Run(() => Mac.Thumbnail(artFile, 600, jpeg: true)); if (v != _version) return;
        _any = true; Said = e.Title + " | " + show?.Title + " | " + (art?.Length > 0 ? "picture" : "no picture"); if (Mac.Quiet) return;
        unsafe { fixed (byte* p = art) Pod.pod_now(e.Title, show?.Title ?? "", show?.Author ?? "", p, art?.Length ?? 0); }
    }
    public void State(bool playing, double at, double length, double speed) { if (_any && !Mac.Quiet) Pod.pod_now_at(playing ? 1 : 2, at, length, speed); }
    public void Skips(int back, int forward) { if (!Mac.Quiet) Pod.pod_skips(back, forward); }
    public void Clear() { _version++; if (!_any) return; _any = false; Said = ""; if (!Mac.Quiet) Pod.pod_now_at(0, 0, 0, 0); }
}

/// <summary>Whether the Mac is on battery, saving power or on a costly network.</summary>
static class MacPower
{
    /// <summary>The checks: answers instead of the Mac.</summary>
    internal static Func<PowerFacts>? StandIn { get; set; }
    public static bool Offline(int f) => (f & 8) != 0;
    /// <summary>Asks macOS (a moment; not on the UI thread).</summary>
    public static Task<PowerFacts> Facts() => StandIn is { } s ? Task.FromResult(s()) : Task.Run(() => { int f = Pod.pod_facts(); return new PowerFacts { OnBattery = (f & 1) != 0, EnergySaver = (f & 2) != 0, Metered = (f & 4) != 0 }; });
}
