namespace Arctolite.Core.Power;

/// <summary>Where a paused player's media comes from (decides how soon its audio output is let go).</summary>
public enum AudioSourceKind
{
    /// <summary>A file on this PC: reopening takes a few tens of milliseconds.</summary>
    Local,
    /// <summary>A network stream: reopening means connecting and buffering again, so it waits much longer.</summary>
    Stream,
}

/// <summary>
/// 3.19 "release idle audio streams": when a player has been paused, stopped or silent for a while, it lets go of its
/// audio output (the engine's stream to the audio device) and remembers its place; pressing play reopens it at exactly
/// that place. While it plays it holds <see cref="Busy"/> (so efficiency mode stays off). Pure and unit-tested; the
/// player calls <see cref="Update"/> on every state change, arms a one-shot timer for the time returned, and calls
/// <see cref="ShouldRelease"/> when it fires.
/// </summary>
public sealed class AudioIdleTracker
{
    /// <summary>A paused local file lets go of the audio device after this long.</summary>
    public static readonly TimeSpan LocalDelay = TimeSpan.FromSeconds(5);
    /// <summary>A paused network stream keeps it longer: reopening one isn't instant (and costs data).</summary>
    public static readonly TimeSpan StreamDelay = TimeSpan.FromMinutes(2);

    DateTime? _quietSince;
    AudioSourceKind _kind;

    /// <summary>The output was let go (the player must reopen before playing).</summary>
    public bool Released { get; private set; }
    public int Releases { get; private set; }

    public static TimeSpan DelayFor(AudioSourceKind kind) => kind == AudioSourceKind.Stream ? StreamDelay : LocalDelay;

    /// <summary>
    /// The player's state changed. Returns how long until the output may be let go (arm a timer), or null (nothing to
    /// let go: playing, nothing loaded, already released, or <paramref name="allowed"/> is false).
    /// </summary>
    /// <param name="playing">Playing, opening or buffering on the way to playing.</param>
    /// <param name="loaded">Something is loaded (an engine stream may be open).</param>
    /// <param name="allowed">Extra condition the player sets (e.g. its window can't be seen); false keeps it open.</param>
    public TimeSpan? Update(bool playing, bool loaded, AudioSourceKind kind, DateTime now, bool allowed = true)
    {
        if (playing)
        {
            Released = false;
            _quietSince = null;
            return null;
        }
        if (!loaded || Released || !allowed)
        {
            if (!loaded || !allowed) _quietSince = null;
            return null;
        }
        if (_quietSince is null || kind != _kind) _quietSince = now;
        _kind = kind;
        var left = _quietSince.Value + DelayFor(kind) - now;
        return left > TimeSpan.Zero ? left : TimeSpan.Zero;
    }

    /// <summary>The timer fired: true when the output should be let go now (then call <see cref="MarkReleased"/>).</summary>
    public bool ShouldRelease(bool playing, bool loaded, DateTime now, bool allowed = true)
    {
        if (playing || !loaded || Released || !allowed || _quietSince is null) return false;
        return now - _quietSince.Value >= DelayFor(_kind) - TimeSpan.FromMilliseconds(50);
    }

    public void MarkReleased()
    {
        Released = true;
        Releases++;
        _quietSince = null;
    }

    /// <summary>The player reopened its media (playing again, or reopened paused to be ready).</summary>
    public void MarkRestored()
    {
        Released = false;
        _quietSince = null;
    }

    /// <summary>The media was closed for good (stop, another file): nothing to release or restore.</summary>
    public void Reset()
    {
        Released = false;
        _quietSince = null;
    }
}

/// <summary>
/// Keeps timeBeginPeriod / timeEndPeriod calls paired per owner: asking twice for the same owner begins once, letting
/// go when it never asked ends nothing. Pure (the host makes the Win32 calls the results say). Thread-safe.
/// </summary>
public sealed class TimerResolutionLedger
{
    readonly object _gate = new();
    readonly HashSet<object> _owners = new(ReferenceEqualityComparer.Instance);

    public int Held { get { lock (_gate) return _owners.Count; } }

    /// <summary>+1: call timeBeginPeriod now. -1: call timeEndPeriod now. 0: nothing to do.</summary>
    public int Set(object owner, bool on)
    {
        lock (_gate)
        {
            if (on) return _owners.Add(owner) ? 1 : 0;
            return _owners.Remove(owner) ? -1 : 0;
        }
    }
}
