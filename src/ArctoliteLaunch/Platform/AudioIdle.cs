using System.Runtime.InteropServices;
using System.Windows.Threading;
using Arctolite.Core.Power;
using Arctolite.Services;

namespace Arctolite.Platform;

/// <summary>
/// 3.19 "release idle audio streams" for one player: while it plays it holds <see cref="Busy"/> (no efficiency mode);
/// once it has been paused for <see cref="AudioIdleTracker.LocalDelay"/> (a network stream: <see cref="AudioIdleTracker.StreamDelay"/>)
/// it calls <c>release</c>, which lets go of the engine's audio output and remembers the place; the player reopens at
/// exactly that place when play is pressed. Call <see cref="Update"/> (UI thread) on every play/pause/load change.
/// One one-shot timer per player, armed only while something is paused; decisions: Core <see cref="AudioIdleTracker"/>.
/// </summary>
internal sealed class AudioIdle : IDisposable
{
    static int _releasesLogged;

    readonly AudioIdleTracker _t = new();
    readonly DispatcherTimer _timer;
    readonly string _name;
    readonly Func<bool> _playing, _loaded;
    readonly Func<AudioSourceKind> _kind;
    readonly Func<bool>? _allowed;
    readonly Action _release;
    bool _disposed;

    public AudioIdle(string name, Dispatcher ui, Func<bool> playing, Func<bool> loaded, Func<AudioSourceKind> kind, Action release, Func<bool>? allowed = null)
    {
        _name = name;
        _playing = playing;
        _loaded = loaded;
        _kind = kind;
        _release = release;
        _allowed = allowed;
        _timer = new DispatcherTimer(DispatcherPriority.Background, ui);
        _timer.Tick += (_, _) => { _timer.Stop(); Fire(); };
    }

    /// <summary>The audio output was let go (the player must reopen before it plays).</summary>
    public bool Released => _t.Released;

    public static AudioSourceKind KindOf(string? pathOrUrl) =>
        pathOrUrl is not null && (pathOrUrl.StartsWith("http:", StringComparison.OrdinalIgnoreCase) || pathOrUrl.StartsWith("https:", StringComparison.OrdinalIgnoreCase)
            || pathOrUrl.StartsWith("rtsp:", StringComparison.OrdinalIgnoreCase) || pathOrUrl.StartsWith("mms:", StringComparison.OrdinalIgnoreCase))
            ? AudioSourceKind.Stream : AudioSourceKind.Local;

    public void Update()
    {
        if (_disposed) return;
        bool playing, loaded, allowed;
        AudioSourceKind kind;
        try { playing = _playing(); loaded = _loaded(); kind = _kind(); allowed = _allowed?.Invoke() ?? true; }
        catch { return; }
        Busy.Set(this, _name + " playing", playing);
        var wait = _t.Update(playing, loaded, kind, DateTime.UtcNow, allowed);
        if (wait is not { } w) { _timer.Stop(); return; }
        _timer.Stop();
        _timer.Interval = w > TimeSpan.FromMilliseconds(100) ? w : TimeSpan.FromMilliseconds(100);
        _timer.Start();
    }

    void Fire()
    {
        if (_disposed) return;
        bool go;
        try { go = _t.ShouldRelease(_playing(), _loaded(), DateTime.UtcNow, _allowed?.Invoke() ?? true); }
        catch { return; }
        if (!go) { Update(); return; }
        try
        {
            _release();
            _t.MarkReleased();
            int n = Interlocked.Increment(ref _releasesLogged);
            if (EfficiencyMachine.ShouldLog(n)) Log.Info($"Audio: {_name} let go of its idle audio output ({n} so far)");
        }
        catch (Exception ex) { Log.Info($"Audio idle release ({_name}): " + ex.Message); }
    }

    /// <summary>The player reopened its media after a release.</summary>
    public void Restored() { _t.MarkRestored(); Update(); }

    /// <summary>Another file, or stopped for good: forget the released state.</summary>
    public void Reset() { _t.Reset(); Update(); }

    public void Dispose()
    {
        _disposed = true;
        _timer.Stop();
        Busy.Set(this, _name + " playing", false);
    }
}

/// <summary>
/// 3.19 timer-resolution bookkeeping: every timeBeginPeriod Arctolite makes is paired with a timeEndPeriod through
/// <see cref="Hold"/> (per owner; Core <see cref="TimerResolutionLedger"/>). Used for LibVLC, which asks Windows for a
/// 5 ms timer for as long as an engine instance exists (src/win32/specific.c): <see cref="AdoptVlc"/> cancels that
/// request right after an engine is made, and the Player holds 5 ms only while it is actually playing.
/// </summary>
internal static class TimerResolution
{
    const uint VlcPeriodMs = 5;
    const int TIMERR_NOCANDO = 97;
    static readonly TimerResolutionLedger Ledger = new();
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, object> Adopted = new();

    [DllImport("winmm.dll")] static extern int timeBeginPeriod(uint ms);
    [DllImport("winmm.dll")] static extern int timeEndPeriod(uint ms);

    /// <summary>True while some owner holds a fine timer (efficiency's hidden layer then leaves timer requests alone).</summary>
    public static bool Held => Ledger.Held > 0;

    /// <summary>Asks for (or lets go of) a 5 ms timer for <paramref name="owner"/> (idempotent, any thread).</summary>
    public static void Hold(object owner, bool on)
    {
        int change = 0;
        try
        {
            change = Ledger.Set(owner, on);
            switch (change)
            {
                case 1: timeBeginPeriod(VlcPeriodMs); break;
                case -1: timeEndPeriod(VlcPeriodMs); break;
            }
        }
        catch (Exception ex) { Log.Info("Timer resolution: " + ex.Message); }
        if (change != 0) Efficiency.Reevaluate();
    }

    /// <summary>
    /// A LibVLC instance was just made: cancel the 5 ms request it made at start-up (kept for its whole life, even with
    /// nothing playing). If it made none, Windows says so and nothing changes.
    /// </summary>
    public static void AdoptVlc(object engine)
    {
        try
        {
            int r = timeEndPeriod(VlcPeriodMs);
            if (r == 0) Adopted.AddOrUpdate(engine, engine);
            Log.Info(r == 0 ? "Timer resolution: LibVLC's start-up 5 ms request handed back (held only while playing)" : $"Timer resolution: LibVLC made no 5 ms request ({(r == TIMERR_NOCANDO ? "none" : "error " + r)})");
        }
        catch (Exception ex) { Log.Info("Timer resolution (VLC): " + ex.Message); }
    }

    /// <summary>Just before a LibVLC instance is disposed: give back what <see cref="AdoptVlc"/> took, so VLC's own end call stays balanced.</summary>
    public static void BeforeVlcDispose(object? engine)
    {
        if (engine is null) return;
        try { if (Adopted.TryGetValue(engine, out _)) { Adopted.Remove(engine); timeBeginPeriod(VlcPeriodMs); } }
        catch { }
    }
}
