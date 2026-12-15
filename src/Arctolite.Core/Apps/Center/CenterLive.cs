namespace Arctolite.Core.Apps.Center;

/// <summary>
/// What Arctolite Center shows that can change on its own (one flag per data source). Windows' change notifications
/// mark sources dirty; the panel refreshes only those, at most once per frame, and only while it is open.
/// </summary>
[Flags]
public enum CenterSources
{
    None = 0,
    /// <summary>The header's time (minute changes).</summary>
    Clock = 1 << 0,
    /// <summary>Battery level, charging, plugged in, battery/energy saver (header and Battery tile).</summary>
    Battery = 1 << 1,
    /// <summary>Master volume and mute (Volume and Mute tiles, the mixer's master slider).</summary>
    Volume = 1 << 2,
    /// <summary>The connection in use: Wi-Fi name and signal, Ethernet, internet access (Network tile, Wi-Fi tile detail).</summary>
    Network = 1 << 3,
    /// <summary>Wi-Fi, Bluetooth and airplane mode on/off.</summary>
    Radios = 1 << 4,
    /// <summary>How many Bluetooth devices are connected (the Bluetooth tile's detail).</summary>
    Bluetooth = 1 << 5,
    /// <summary>What's playing: title, artist, artwork, play state, which buttons work.</summary>
    Media = 1 << 6,
    /// <summary>Only the playing item's position (the seek bar): cheaper than <see cref="Media"/>.</summary>
    MediaTimeline = 1 << 7,
    /// <summary>The per-app volume mixer's rows.</summary>
    Mixer = 1 << 8,
    /// <summary>Rotation lock.</summary>
    Rotation = 1 << 9,
    /// <summary>The default sound output and the list of outputs.</summary>
    Output = 1 << 10,
    /// <summary>The built-in screen's brightness.</summary>
    Brightness = 1 << 11,
    /// <summary>The screen recording button (recording, paused, elapsed time).</summary>
    Capture = 1 << 12,

    /// <summary>What a full refresh of the tiles reads (3.16.3's RefreshLive: the mixer, Bluetooth count, brightness and
    /// capture have their own refreshes).</summary>
    Live = Clock | Battery | Volume | Network | Radios | Rotation | Media | Output,
    All = Live | Bluetooth | MediaTimeline | Mixer | Brightness | Capture,
}

/// <summary>
/// Collects changes reported from any thread (Core Audio, WinRT and WMI callbacks arrive on their own threads) so the
/// UI applies them in one batch per frame. Thread-safe. Closed (the panel is hidden): every change is ignored.
/// </summary>
public sealed class CenterChangeQueue
{
    readonly object _gate = new();
    CenterSources _pending;
    bool _scheduled, _open;

    public bool IsOpen { get { lock (_gate) return _open; } }

    /// <summary>Starts accepting changes (the panel opened). Anything from before is dropped.</summary>
    public void Open() { lock (_gate) { _open = true; _pending = CenterSources.None; _scheduled = false; } }

    /// <summary>Stops accepting changes (the panel closed): later callbacks do no work.</summary>
    public void Close() { lock (_gate) { _open = false; _pending = CenterSources.None; _scheduled = false; } }

    /// <summary>
    /// Records a change. True when the caller must schedule a flush (the first change since the last one); false when
    /// a flush is already on its way (the change joins it) or the panel is closed (ignored).
    /// </summary>
    public bool Mark(CenterSources sources)
    {
        lock (_gate)
        {
            if (!_open || sources == CenterSources.None) return false;
            _pending |= sources;
            if (_scheduled) return false;
            _scheduled = true;
            return true;
        }
    }

    /// <summary>Takes everything that changed since the last flush; the next change schedules a new flush.</summary>
    public CenterSources Take()
    {
        lock (_gate)
        {
            var p = _open ? _pending : CenterSources.None;
            _pending = CenterSources.None;
            _scheduled = false;
            return p;
        }
    }
}

/// <summary>
/// One refresh per source at a time: a change that arrives while that source is still being read (an async read off
/// the UI thread) is remembered and read once more afterwards, so results never apply out of order and bursts don't
/// pile up reads. UI thread only.
/// </summary>
public sealed class CenterInFlight
{
    CenterSources _running, _again;

    /// <summary>What may start now; the rest is remembered for <see cref="End"/>.</summary>
    public CenterSources Begin(CenterSources requested)
    {
        var run = requested & ~_running;
        _again |= requested & _running;
        _running |= run;
        return run;
    }

    /// <summary>Marks <paramref name="ran"/> finished; returns what changed meanwhile and must be read again.</summary>
    public CenterSources End(CenterSources ran)
    {
        _running &= ~ran;
        var again = _again & ran;
        _again &= ~again;
        return again;
    }

    public void Reset() { _running = CenterSources.None; _again = CenterSources.None; }
}

/// <summary>Arctolite Center's refresh decisions (pure, tested).</summary>
public static class CenterLivePolicy
{
    /// <summary>The slow safety refresh while the panel is open, for what Windows has no reliable event for.</summary>
    public static readonly TimeSpan SafetyInterval = TimeSpan.FromSeconds(30);
    /// <summary>3.16.3's refresh, used again only when a source's events couldn't be subscribed.</summary>
    public static readonly TimeSpan FallbackInterval = TimeSpan.FromSeconds(2);
    /// <summary>3.16.3's mixer refresh, used when the audio session events couldn't be subscribed (or a read failed).</summary>
    public static readonly TimeSpan MixerFallbackInterval = TimeSpan.FromSeconds(1);
    /// <summary>After the user moves a slider, Windows' echoes of that change don't move it back for this long.</summary>
    public static readonly TimeSpan EchoQuiet = TimeSpan.FromSeconds(1.5);

    /// <summary>Sources with no reliable change event (rotation lock; battery time left; airplane state is derived).</summary>
    public const CenterSources Unevented = CenterSources.Rotation | CenterSources.Battery | CenterSources.Network | CenterSources.Radios;

    /// <summary>Sources that fall back to <see cref="FallbackInterval"/> when their events failed.</summary>
    public const CenterSources Polled = CenterSources.Battery | CenterSources.Volume | CenterSources.Network | CenterSources.Radios
        | CenterSources.Media | CenterSources.Output;

    /// <summary>How often the safety refresh runs: 30 s, or 3.16.3's 2 s when an important source has no events.</summary>
    public static TimeSpan SafetyIntervalFor(CenterSources failed) => (failed & Polled) != 0 ? FallbackInterval : SafetyInterval;

    /// <summary>
    /// What the safety refresh reads: the sources without reliable events, every source whose events failed, and
    /// (cheap, as a net for missed notifications) volume, media and the mixer when it's shown.
    /// </summary>
    public static CenterSources SafetySources(CenterSources failed, bool mixerShown)
    {
        var mixer = mixerShown ? CenterSources.Mixer : CenterSources.None;
        if ((failed & Polled) != 0) return CenterSources.Live | mixer; // 3.16.3's refresh
        return Unevented | CenterSources.Clock | CenterSources.Volume | CenterSources.Media | mixer;
    }

    /// <summary>
    /// What a change may update: nothing while the panel is closed; in edit mode only the clock (tiles don't work there and
    /// the header shows a hint instead of the battery).
    /// </summary>
    public static CenterSources Allowed(CenterSources changed, bool open, bool editing)
    {
        if (!open) return CenterSources.None;
        return editing ? changed & CenterSources.Clock : changed;
    }

    /// <summary>Time until the clock's minute changes (a little after, so the new minute shows).</summary>
    public static TimeSpan UntilNextMinute(DateTime now)
    {
        var next = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0, now.Kind).AddMinutes(1);
        var wait = next - now + TimeSpan.FromMilliseconds(50);
        return wait < TimeSpan.FromMilliseconds(50) ? TimeSpan.FromMilliseconds(50) : wait;
    }

    /// <summary>Time until a running counter (recording time, media position) shows its next whole second.</summary>
    public static TimeSpan UntilNextSecond(TimeSpan elapsed, double rate = 1.0)
    {
        if (rate <= 0 || double.IsNaN(rate)) rate = 1;
        long ms = (long)Math.Floor(elapsed.TotalMilliseconds);
        if (ms < 0) ms = 0;
        long remain = 1000 - ms % 1000;
        var wait = TimeSpan.FromMilliseconds(remain / rate + 20);
        return wait > TimeSpan.FromSeconds(2) ? TimeSpan.FromSeconds(2) : wait;
    }

    /// <summary>
    /// The playing item's position now, estimated forward from the last time it was read (so the seek bar moves without
    /// asking Windows every second). Clamped to 0..duration.
    /// </summary>
    public static TimeSpan Extrapolate(TimeSpan position, TimeSpan duration, DateTime readAt, DateTime now, bool playing, double rate = 1.0)
    {
        var pos = position;
        if (playing)
        {
            var since = now - readAt;
            if (since > TimeSpan.Zero && since < TimeSpan.FromHours(6)) pos += TimeSpan.FromTicks((long)(since.Ticks * (rate > 0 ? rate : 1.0)));
        }
        if (pos < TimeSpan.Zero) pos = TimeSpan.Zero;
        if (duration > TimeSpan.Zero && pos > duration) pos = duration;
        return pos;
    }

    /// <summary>True while a slider the user is moving (or just moved) must not be moved by Windows' echo of it.</summary>
    public static bool HoldForUser(bool dragging, DateTime userChangedAt, DateTime now) => dragging || now - userChangedAt < EchoQuiet;

    // ───────── Wi-Fi (WlanRegisterNotification) ─────────

    public const uint WlanSourceAcm = 0x08, WlanSourceMsm = 0x10;

    /// <summary>
    /// What a WLAN notification changes: connect/disconnect and signal quality → the network; the radio switching →
    /// network and radios. Scans and profile edits change nothing Center shows.
    /// </summary>
    public static CenterSources WlanChange(uint source, uint code)
    {
        if (source == WlanSourceAcm)
            return code switch
            {
                10 /* connection_complete */ or 11 /* connection_attempt_fail */ or 20 /* disconnecting */ or 21 /* disconnected */
                    or 13 /* interface_arrival */ or 14 /* interface_removal */ => CenterSources.Network,
                _ => CenterSources.None,
            };
        if (source == WlanSourceMsm)
            return code switch
            {
                4 /* connected */ or 6 /* roaming_end */ or 8 /* signal_quality_change */ or 10 /* disconnected */ => CenterSources.Network,
                7 /* radio_state_change */ => CenterSources.Network | CenterSources.Radios,
                _ => CenterSources.None,
            };
        return CenterSources.None;
    }

    // ───────── caching (BitmapCache) ─────────

    /// <summary>Biggest element (in DIPs², about 72×72) that gets a BitmapCache: small static parts only, never containers.</summary>
    public const double MaxCacheArea = 72 * 72;

    /// <summary>
    /// Whether a part may be cached as a bitmap: small, static, no animated glow (it would re-render every frame) and no
    /// text (a cached bitmap loses ClearType, a visible change).
    /// </summary>
    public static bool ShouldCache(double width, double height, bool animatedGlow, bool hasText, bool compatibility)
    {
        if (compatibility || animatedGlow || hasText) return false;
        if (!(width > 0) || !(height > 0) || double.IsInfinity(width) || double.IsInfinity(height)) return false;
        return width * height <= MaxCacheArea;
    }
}
