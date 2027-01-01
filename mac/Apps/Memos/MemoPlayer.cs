using System.Runtime.InteropServices;
using Arctolite.Services;
using Arctolite.UI.Apps.Podcasts;

namespace Arctolite.UI.Apps.Memos;

/// <summary>
/// Plays one recording with Apple's AVPlayer (Arctolite Podcasts' part): speed with the voice's own pitch, seeking, and a fast
/// position tick while it plays and can be seen, so the playhead moves smoothly. Paused, nothing runs, and after a while the
/// file and the sound output are let go.
/// </summary>
public sealed class MemoPlayer : IDisposable
{
    /// <summary>The off-screen checks: never a sound.</summary>
    public static bool Silent { get; set; }
    static readonly Dictionary<long, MemoPlayer> All = new(); static long _numbers; readonly nint _p; readonly DispatcherTimer _tick, _idle; long _n; int _state; bool _want, _ready, _seen = true, _skips; double _speed = 1, _length; double? _released;

    public event Action? StateChanged, PositionChanged, Ended; public event Action<string>? Error;
    public string? Path { get; private set; }

    public MemoPlayer()
    {
        unsafe { _p = Pod.pod_new(&OnTold, Silent ? 1 : 0); }
        _tick = new DispatcherTimer(DispatcherPriority.Render); _tick.Tick += (_, _) => PositionChanged?.Invoke();
        _idle = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) }; _idle.Tick += (_, _) => { _idle.Stop(); Release(); };
    }
    [UnmanagedCallersOnly] static unsafe void OnTold(long n, int what, double v, byte* text) { var t = text is null ? "" : Marshal.PtrToStringUTF8((nint)text) ?? ""; Dispatcher.UIThread.Post(() => { if (All.TryGetValue(n, out var p) && p._n == n) p.Told(what, v, t); }); }
    void Told(int what, double v, string text)
    {
        if (what == 1) { int was = _state; _state = (int)v; if (_state == 0 && was == 2 && _ready) _want = false; } else if (what == 2) { _ready = true; if (v > 0) _length = v; } else { _want = false; _state = 0; }
        if (what == 4) { _released = 0; Pod.pod_let_go(_p); Error?.Invoke("Couldn't play this recording" + (text.Length > 0 ? ": " + text : ".")); }
        Changed(); if (what == 3) Ended?.Invoke();
    }
    void Changed() { Pace(); _idle.Stop(); if (!IsPlaying && Path is not null && _released is null) _idle.Start(); StateChanged?.Invoke(); }
    void Pace() { bool run = IsPlaying && (_seen || _skips); if (run) { var i = TimeSpan.FromMilliseconds(_seen ? 33 : 200); if (_tick.Interval != i) _tick.Interval = i; if (!_tick.IsEnabled) _tick.Start(); } else if (_tick.IsEnabled) { _tick.Stop(); PositionChanged?.Invoke(); } }
    /// <summary>Somebody can see the playhead. <see cref="Skips"/>: the position matters even when nobody can (Skip Silence).</summary>
    public bool Seen { get => _seen; set { _seen = value; Pace(); if (value) PositionChanged?.Invoke(); } }
    public bool Skips { set { _skips = value; Pace(); } }
    /// <summary>A timer runs (the checks).</summary>
    internal bool Busy => _tick.IsEnabled;
    internal double Rate { get { unsafe { return Pod.pod_running(_p, null); } } }
    internal void Release() { if (Path is null || IsPlaying || _released is not null) return; _released = Position; _n = ++_numbers; Pod.pod_let_go(_p); _state = 0; }

    public bool IsPlaying => _state == 2 || _want;
    public double Position => Path is null ? 0 : _released ?? Pod.pod_position(_p);
    public double Duration => _length;
    public double Speed { get => _speed; set { _speed = Math.Clamp(value, 0.5, 2); Pod.pod_rate(_p, _speed); } }

    /// <summary>Opens a file (paused unless <paramref name="play"/>), at <paramref name="at"/> seconds.</summary>
    public void Open(string path, bool play, double at = 0)
    {
        All.Remove(_n); _n = ++_numbers; All[_n] = this; Path = path; _want = play; _ready = false; _state = 0; _released = null; _length = 0;
        if (Pod.pod_open(_p, _n, path, 1, at, play ? 1 : 0, null) == 0) { _want = false; Path = null; Error?.Invoke("Couldn't open the recording."); }
        Changed();
    }
    public void Play()
    {
        if (Path is null || _want) return; double at = Position; bool end = _length > 0 && at >= _length - 0.05; // at the end: from the start
        if (_released is not null) { double l = _length; Open(Path, true, end ? 0 : at); _length = l; return; }
        if (end) Pod.pod_seek(_p, 0); _want = true; Pod.pod_play(_p); Changed();
    }
    public void Pause() { _want = false; Pod.pod_pause(_p); _state = 0; Changed(); }
    public void Toggle() { if (IsPlaying) Pause(); else Play(); }
    public void Seek(double s) { if (Path is null) return; s = Math.Max(0, s); if (_length > 0) s = Math.Min(s, _length); if (_released is not null) _released = s; else Pod.pod_seek(_p, s); PositionChanged?.Invoke(); }
    /// <summary>Lets go of the file (before it's renamed, trimmed or deleted).</summary>
    public void Close() { All.Remove(_n); _n = ++_numbers; _want = false; _state = 0; _released = null; _length = 0; Path = null; Pod.pod_let_go(_p); Changed(); }
    public void Dispose() { Close(); _tick.Stop(); _idle.Stop(); Pod.pod_free(_p); }
}
