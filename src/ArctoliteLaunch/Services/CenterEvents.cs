using System.Management;
using System.Runtime.InteropServices;
using Arctolite.Core.Apps.Center;
using Windows.Devices.Radios;
using Windows.Foundation;
using Windows.Media.Control;
using Windows.Networking.Connectivity;

namespace Arctolite.Services;

/// <summary>
/// Arctolite Center's change notifications other than Core Audio (see AudioSessions.Events.cs) and power (the window's
/// WM_POWERBROADCAST hook): the network (NetworkStatusChanged, plus WLAN connect/signal notifications), the radios
/// (Radio.StateChanged), what's playing (the media session manager's events) and the built-in screen's brightness
/// (a WMI event watcher). Started when Center opens and stopped when it closes; every start and stop runs off the UI
/// thread, one at a time, each step with a timeout. Handlers only report what changed; the window reads it.
/// </summary>
internal sealed class CenterEvents
{
    static readonly TimeSpan StepTimeout = TimeSpan.FromSeconds(3);
    readonly SemaphoreSlim _lane = new(1, 1);
    volatile Action<CenterSources>? _mark;
    /// <summary>
    /// Bumped by every stop. A start step that outlived its timeout (the lane moved on) checks it after registering and
    /// undoes its own registration, so a late WLAN handle or WMI watcher never stays behind after Center closed.
    /// </summary>
    int _stops;

    public CenterEvents()
    {
        _netHandler = _ => Mark(CenterSources.Network);
        _radioHandler = (r, _) =>
        {
            var also = CenterSources.None;
            try { if (r.Kind == RadioKind.Bluetooth) also = CenterSources.Bluetooth; } catch { }
            Mark(CenterSources.Radios | CenterSources.Network | also);
        };
        _wlanCallback = OnWlan;
        _onCurrentSession = (m, _) => { AttachSession(SafeCurrent(m)); Mark(CenterSources.Media); };
        _onSessions = (m, _) => { AttachSession(SafeCurrent(m)); Mark(CenterSources.Media); };
        _onProps = (_, _) => Mark(CenterSources.Media);
        _onPlayback = (_, _) => Mark(CenterSources.Media);
        _onTimeline = (_, _) => Mark(CenterSources.MediaTimeline);
    }

    void Mark(CenterSources s)
    {
        try { _mark?.Invoke(s); } catch (Exception ex) { Log.Info("Center events: " + ex.Message); }
    }

    /// <summary>Starts every source. Returns the sources whose events couldn't be started (polled instead).</summary>
    public async Task<CenterSources> StartAsync(Action<CenterSources> mark)
    {
        await _lane.WaitAsync().ConfigureAwait(false);
        try
        {
            await StopCore().ConfigureAwait(false);
            _mark = mark;
            int stops = Volatile.Read(ref _stops);
            var net = Step("network", () => Task.Run(StartNetwork));
            var wlan = Step("Wi-Fi", () => Task.Run(() => StartWlan(stops)));
            var radios = Step("radios", StartRadiosAsync);
            var media = Step("media", StartMediaAsync);
            await Task.WhenAll(net, wlan, radios, media).ConfigureAwait(false);
            var failed = CenterSources.None;
            if (!net.Result) failed |= CenterSources.Network;
            // No WLAN notifications (no Wi-Fi adapter or service): NetworkStatusChanged and the safety refresh cover it.
            if (!radios.Result) failed |= CenterSources.Radios;
            if (!media.Result) failed |= CenterSources.Media;
            return failed;
        }
        finally { _lane.Release(); }
    }

    /// <summary>Stops every source (Center closed).</summary>
    public async Task StopAsync()
    {
        _mark = null; // late events do nothing from now on
        await _lane.WaitAsync().ConfigureAwait(false);
        try { await StopCore().ConfigureAwait(false); }
        finally { _lane.Release(); }
    }

    static async Task<bool> Step(string name, Func<Task<bool>> start)
    {
        try
        {
            var t = start();
            if (await Task.WhenAny(t, Task.Delay(StepTimeout)).ConfigureAwait(false) == t) return await t.ConfigureAwait(false);
            Log.Warn($"Center events: {name} didn't start in time");
            return false;
        }
        catch (Exception ex) { Log.Info($"Center events ({name}): " + ex.Message); return false; }
    }

    async Task StopCore()
    {
        Interlocked.Increment(ref _stops);
        await Step("stop", () => Task.Run(() =>
        {
            StopNetwork();
            StopWlan();
            StopRadios();
            StopMedia();
            StopBrightness();
            return true;
        })).ConfigureAwait(false);
    }

    // ───────── network ─────────

    readonly NetworkStatusChangedEventHandler _netHandler;
    bool _netHooked;

    bool StartNetwork()
    {
        NetworkInformation.NetworkStatusChanged += _netHandler;
        _netHooked = true;
        return true;
    }

    void StopNetwork()
    {
        if (!_netHooked) return;
        _netHooked = false;
        try { NetworkInformation.NetworkStatusChanged -= _netHandler; } catch (Exception ex) { Log.Info("Network events: " + ex.Message); }
    }

    // ───────── Wi-Fi connect / disconnect / signal (wlanapi) ─────────

    delegate void WlanNotificationCallback(IntPtr data, IntPtr context);
    [DllImport("wlanapi.dll")] static extern uint WlanOpenHandle(uint clientVersion, IntPtr reserved, out uint negotiated, out IntPtr handle);
    [DllImport("wlanapi.dll")] static extern uint WlanCloseHandle(IntPtr handle, IntPtr reserved);
    [DllImport("wlanapi.dll")] static extern uint WlanRegisterNotification(IntPtr handle, uint source, [MarshalAs(UnmanagedType.Bool)] bool ignoreDuplicate,
        WlanNotificationCallback? callback, IntPtr context, IntPtr reserved, out uint previousSource);

    /// <summary>Kept in a field: Windows holds a pointer to it until the handle closes.</summary>
    readonly WlanNotificationCallback _wlanCallback;
    IntPtr _wlan;

    bool StartWlan(int stops)
    {
        try
        {
            if (WlanOpenHandle(2, IntPtr.Zero, out _, out var h) != 0 || h == IntPtr.Zero) return false;
            if (WlanRegisterNotification(h, CenterLivePolicy.WlanSourceAcm | CenterLivePolicy.WlanSourceMsm, true, _wlanCallback, IntPtr.Zero, IntPtr.Zero, out _) != 0)
            {
                WlanCloseHandle(h, IntPtr.Zero);
                return false;
            }
            _wlan = h;
            if (Volatile.Read(ref _stops) != stops) StopWlan(); // stopped while this was starting (it outlived its timeout)
            return true;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { return false; }
    }

    void OnWlan(IntPtr data, IntPtr context)
    {
        if (data == IntPtr.Zero) return;
        try
        {
            // WLAN_NOTIFICATION_DATA: DWORD NotificationSource; DWORD NotificationCode; …
            var s = CenterLivePolicy.WlanChange((uint)Marshal.ReadInt32(data, 0), (uint)Marshal.ReadInt32(data, 4));
            if (s != CenterSources.None) Mark(s);
        }
        catch { }
    }

    void StopWlan()
    {
        var h = _wlan;
        if (h == IntPtr.Zero) return;
        _wlan = IntPtr.Zero;
        try
        {
            WlanRegisterNotification(h, 0 /* none */, true, null, IntPtr.Zero, IntPtr.Zero, out _);
            WlanCloseHandle(h, IntPtr.Zero); // waits for a callback in progress: we're on a background thread
        }
        catch (Exception ex) { Log.Info("Wi-Fi events: " + ex.Message); }
    }

    // ───────── radios (Wi-Fi, Bluetooth, airplane) ─────────

    readonly TypedEventHandler<Radio, object> _radioHandler;
    List<Radio> _radios = new();

    async Task<bool> StartRadiosAsync()
    {
        var mark = _mark;
        var radios = await Radio.GetRadiosAsync();
        var list = radios.ToList();
        foreach (var r in list) r.StateChanged += _radioHandler;
        _radios = list;
        if (_mark != mark || mark is null) StopRadios(); // closed meanwhile
        return true;
    }

    void StopRadios()
    {
        var list = _radios;
        _radios = new();
        foreach (var r in list) { try { r.StateChanged -= _radioHandler; } catch { } }
    }

    // ───────── what's playing ─────────

    readonly object _mediaGate = new();
    readonly TypedEventHandler<GlobalSystemMediaTransportControlsSessionManager, CurrentSessionChangedEventArgs> _onCurrentSession;
    readonly TypedEventHandler<GlobalSystemMediaTransportControlsSessionManager, SessionsChangedEventArgs> _onSessions;
    readonly TypedEventHandler<GlobalSystemMediaTransportControlsSession, MediaPropertiesChangedEventArgs> _onProps;
    readonly TypedEventHandler<GlobalSystemMediaTransportControlsSession, PlaybackInfoChangedEventArgs> _onPlayback;
    readonly TypedEventHandler<GlobalSystemMediaTransportControlsSession, TimelinePropertiesChangedEventArgs> _onTimeline;
    GlobalSystemMediaTransportControlsSessionManager? _media;
    GlobalSystemMediaTransportControlsSession? _session;
    string? _sessionApp;

    async Task<bool> StartMediaAsync()
    {
        var mark = _mark;
        var m = await NowPlaying.ManagerAsync();
        if (m is null) return false;
        lock (_mediaGate)
        {
            _media = m;
            m.CurrentSessionChanged += _onCurrentSession;
            m.SessionsChanged += _onSessions;
        }
        AttachSession(SafeCurrent(m));
        if (_mark != mark || mark is null) StopMedia();
        return true;
    }

    static GlobalSystemMediaTransportControlsSession? SafeCurrent(GlobalSystemMediaTransportControlsSessionManager m)
    {
        try { return m.GetCurrentSession(); } catch { return null; }
    }

    /// <summary>Follows the current session's changes (the previous session's handlers are removed).</summary>
    void AttachSession(GlobalSystemMediaTransportControlsSession? s)
    {
        lock (_mediaGate)
        {
            if (_media is null) return; // stopped
            string? app = null;
            try { app = s?.SourceAppUserModelId; } catch { }
            if (s is not null && _session is not null && app == _sessionApp) return; // the same session
            DetachSession();
            if (s is null) return;
            try
            {
                s.MediaPropertiesChanged += _onProps;
                s.PlaybackInfoChanged += _onPlayback;
                s.TimelinePropertiesChanged += _onTimeline;
                _session = s;
                _sessionApp = app;
            }
            catch (Exception ex) { Log.Info("Media events: " + ex.Message); }
        }
    }

    void DetachSession()
    {
        var s = _session;
        _session = null;
        _sessionApp = null;
        if (s is null) return;
        try
        {
            s.MediaPropertiesChanged -= _onProps;
            s.PlaybackInfoChanged -= _onPlayback;
            s.TimelinePropertiesChanged -= _onTimeline;
        }
        catch { }
    }

    void StopMedia()
    {
        lock (_mediaGate)
        {
            DetachSession();
            var m = _media;
            _media = null;
            if (m is null) return;
            try { m.CurrentSessionChanged -= _onCurrentSession; m.SessionsChanged -= _onSessions; } catch { }
        }
    }

    // ───────── built-in screen brightness (WMI event) ─────────

    ManagementEventWatcher? _bright;
    volatile int _latestBrightness = -1;

    /// <summary>The brightness from the last event (0-100), or -1.</summary>
    public int LatestBrightness => _latestBrightness;

    /// <summary>Watches WmiMonitorBrightnessEvent while a built-in screen's slider shows.</summary>
    public async Task WatchBrightnessAsync(bool on)
    {
        await _lane.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!on) { Interlocked.Increment(ref _stops); await Step("brightness stop", () => Task.Run(() => { StopBrightness(); return true; })).ConfigureAwait(false); return; }
            if (_bright is not null || _mark is null) return;
            int stops = Volatile.Read(ref _stops);
            await Step("brightness", () => Task.Run(() =>
            {
                var w = new ManagementEventWatcher(new ManagementScope(@"\\.\root\wmi"), new WqlEventQuery("SELECT * FROM WmiMonitorBrightnessEvent"));
                w.EventArrived += OnBrightness;
                try { w.Start(); }
                catch { w.EventArrived -= OnBrightness; w.Dispose(); throw; }
                // WMI can be slow: if Center closed (or the slider went) while this started, don't leave it running.
                if (Volatile.Read(ref _stops) != stops || _mark is null)
                {
                    try { w.EventArrived -= OnBrightness; w.Stop(); } catch { }
                    try { w.Dispose(); } catch { }
                    return true;
                }
                _bright = w;
                return true;
            })).ConfigureAwait(false);
        }
        finally { _lane.Release(); }
    }

    void OnBrightness(object sender, EventArrivedEventArgs e)
    {
        try { _latestBrightness = Math.Clamp(Convert.ToInt32(e.NewEvent["Brightness"]), 0, 100); }
        catch { return; }
        Mark(CenterSources.Brightness);
    }

    void StopBrightness()
    {
        var w = _bright;
        _bright = null;
        _latestBrightness = -1;
        if (w is null) return;
        try { w.EventArrived -= OnBrightness; w.Stop(); } catch (Exception ex) { Log.Info("Brightness events: " + ex.Message); }
        try { w.Dispose(); } catch { }
    }
}
