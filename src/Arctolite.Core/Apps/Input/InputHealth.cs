namespace Arctolite.Core.Apps.Input;

/// <summary>
/// 3.20.2: notices when Arctolite stops hearing touches (seen after the PC woke from sleep: the screen reported the
/// taps, Arctolite's windows were under them, yet no window got a single touch). Fed with the screen's own reports
/// of finished taps that landed on one of Arctolite's (enabled, WPF) windows, and with the moments Arctolite's
/// windows really received a press. A tap counts as missed when no press arrived from just before it began until
/// <see cref="Grace"/> after it ended. <see cref="MissesToRecover"/> missed taps in a row, all within
/// <see cref="Window"/>, mean touch is deaf: the caller restarts Arctolite (once). Any heard tap starts the count again.
/// </summary>
public sealed class TouchDeafness
{
    public const int MissesToRecover = 3;
    public const long Grace = 1500;          // ms after a tap ended for its press to have arrived
    public const long Lead = 300;            // a press up to this long before the tap began still counts
    public const long Window = 30_000;       // ms: the missed taps must be this close together

    long _lastPress = long.MinValue / 2;
    readonly List<long> _misses = new();
    public bool Tripped { get; private set; }

    /// <summary>One of Arctolite's windows received a press (touch, pen or mouse) at <paramref name="at"/> ms.</summary>
    public void Pressed(long at) { if (at <= _lastPress) return; _lastPress = at; _misses.Clear(); }

    /// <summary>
    /// Judges a finished tap over one of Arctolite's windows, <see cref="Grace"/> after it ended (<paramref name="now"/>).
    /// Returns true exactly once: when touch is judged deaf.
    /// </summary>
    public bool Judge(long tapStart, long tapEnd, long now)
    {
        if (Tripped || now < tapEnd + Grace) return false;
        if (_lastPress >= tapStart - Lead) { _misses.Clear(); return false; } // heard
        _misses.Add(tapEnd);
        _misses.RemoveAll(t => tapEnd - t > Window);
        if (_misses.Count < MissesToRecover) return false;
        Tripped = true;
        return true;
    }

    public int Misses => _misses.Count;
}

/// <summary>
/// 3.20.2: the UI-thread hang watch's decision, aware of sleep. The watch thread pings the UI thread every second;
/// a loop that took far longer than a second means the PC slept (or the whole process was paused), so the silence
/// is forgiven. After start-up, a UI thread silent for <see cref="RestartAfter"/> while the PC was awake is hung for
/// good (before 3.20.2 the only cure was Task Manager): Arctolite starts a fresh copy and ends this one.
/// 3.20.3: for <see cref="WakeWindow"/> after a wake (a sleep the loop noticed, or the session unlocked:
/// <see cref="Woke"/>) the patience is <see cref="RestartAfterWake"/> instead: that is exactly when Arctolite was seen
/// to freeze, and nobody waits 45 s before reaching for Task Manager.
/// </summary>
public sealed class HangPolicy
{
    public static readonly TimeSpan LogAfter = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan RestartAfter = TimeSpan.FromSeconds(45);
    /// <summary>A watch loop longer than this was a sleep or a paused process, not a hang.</summary>
    public static readonly TimeSpan SuspendGap = TimeSpan.FromSeconds(5);
    /// <summary>3.20.3: the patience just after a wake or an unlock.</summary>
    public static readonly TimeSpan RestartAfterWake = TimeSpan.FromSeconds(15);
    /// <summary>3.20.3: how long after a wake or an unlock <see cref="RestartAfterWake"/> applies.</summary>
    public static readonly TimeSpan WakeWindow = TimeSpan.FromMinutes(3);

    DateTime _lastAnswer, _lastLoop, _wokeAt = DateTime.MinValue;

    public HangPolicy(DateTime now) { _lastAnswer = _lastLoop = now; }

    public void Answered(DateTime at) { if (at > _lastAnswer) _lastAnswer = at; }

    /// <summary>The PC woke or the session was unlocked at <paramref name="at"/>: a fresh start, then less patience.</summary>
    public void Woke(DateTime at)
    {
        _wokeAt = at;
        if (at > _lastAnswer) _lastAnswer = at;
    }

    /// <summary>How long a silent UI thread is allowed at <paramref name="now"/>.</summary>
    public TimeSpan Patience(DateTime now) => now - _wokeAt < WakeWindow ? RestartAfterWake : RestartAfter;

    public enum Verdict { Fine, Slow, Hung }

    /// <summary>One loop of the watch thread at <paramref name="now"/>.</summary>
    public Verdict Loop(DateTime now, out TimeSpan silent, out bool slept)
    {
        slept = now - _lastLoop > SuspendGap;
        _lastLoop = now;
        if (slept) Woke(now); // the UI thread gets a fresh start after a sleep
        silent = now - _lastAnswer;
        if (silent >= Patience(now)) return Verdict.Hung;
        return silent >= LogAfter ? Verdict.Slow : Verdict.Fine;
    }
}

/// <summary>
/// 3.20.3: the hang watch's view of the Windows lock, sampled from its own thread every couple of seconds (so it works
/// even when the UI thread is stuck). Notices an unlock (the moment Arctolite was seen to freeze, so the hang watch gets
/// less patient), and Arctolite still believing the PC is locked after Windows says it isn't (a lost unlock event
/// would otherwise leave Home, glows and timers paused for good): two such samples in a row and the caller heals it.
/// </summary>
public sealed class LockWatch
{
    bool? _last;
    int _disagree;

    /// <summary>One sample of Windows' answer (null: unknown). True when it just went from locked to unlocked.</summary>
    public bool Sample(bool? lockedNow)
    {
        if (lockedNow is not { } now) return false;
        bool unlocked = _last == true && !now;
        _last = now;
        return unlocked;
    }

    /// <summary>True (then quiet again) when Windows says unlocked but Arctolite thinks locked, twice in a row.</summary>
    public bool ShouldHeal(bool? windowsLocked, bool appThinksLocked)
    {
        if (windowsLocked == false && appThinksLocked)
        {
            if (++_disagree < 2) return false;
            _disagree = 0;
            return true;
        }
        _disagree = 0;
        return false;
    }
}
