using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Arctolite.Core.Apps.Center;
using Arctolite.Platform;
using Arctolite.Services;

namespace Arctolite.UI;

/// <summary>
/// Arctolite Center's live state (3.17): event-driven instead of polling. Windows' change notifications (Core Audio,
/// power, network, WLAN, radios, media sessions, WMI brightness, the recorder) mark what changed
/// (<see cref="CenterSources"/>); changes are coalesced and applied at most once per frame, each source read off the UI
/// thread and one read per source at a time. Nothing is subscribed and no timer runs while the panel is hidden. On open,
/// the last known values show at once and everything is read again in the background. A 30 s safety refresh (only while
/// open) covers what has no reliable event; a source whose events couldn't start is polled at 3.16.3's rate instead.
/// </summary>
public sealed partial class GlassCenterWindow
{
    /// <summary>
    /// Forces 3.16.3's rendering for Center (no BitmapCache on its small static parts): Settings › Advanced ›
    /// Compatibility rendering, the one switch (kept in <see cref="CompositedWindow.Compatibility"/>, which DataService
    /// sets on load and on every settings change; a plain static, so start-up never touches this Window class).
    /// </summary>
    public static bool CompatibilityRendering => CompositedWindow.Compatibility;

    readonly CenterChangeQueue _changes = new();
    readonly CenterInFlight _inFlight = new();
    readonly CenterEvents _events = new();
    /// <summary>Sources whose change events couldn't be started this time (polled instead).</summary>
    CenterSources _failed;
    readonly DispatcherTimer _safety = new() { Interval = CenterLivePolicy.SafetyInterval };
    readonly DispatcherTimer _clockTick = new();
    readonly DispatcherTimer _seekTick = new();
    bool _frameHooked, _liveTimersHooked, _mixerWatched;
    /// <summary>Changes on every open and close, so late async results from an earlier opening are dropped.</summary>
    int _liveSession;

    /// <summary>The panel is open for live updates (from just before it's built until it starts closing).</summary>
    bool Live => _changes.IsOpen;

    // Last known values: shown immediately on the next open (static, like the tile plan above).
    static (float Level, bool Muted)? s_volume;
    static bool s_volumeKnown, s_rotationKnown;
    static bool? s_rotation;
    static DeviceStatus.BatteryInfo? s_battery;
    static DeviceStatus.NetInfo? s_net;
    static (bool? WiFi, bool? Bluetooth, bool? Airplane)? s_radios;
    static List<AudioOutput>? s_outputs;

    readonly object _volumeGate = new();
    (float Level, bool Muted)? _volumeFromEvent;

    // ───────── start / stop ─────────

    void HookLiveTimers()
    {
        if (_liveTimersHooked) return;
        _liveTimersHooked = true;
        _safety.Tick += (_, _) => Mark(CenterLivePolicy.SafetySources(_failed, _mixerHost is not null));
        _clockTick.Tick += (_, _) => { _clockTick.Stop(); if (!Live) return; ApplyClock(); ArmClock(); };
        _seekTick.Tick += (_, _) => { _seekTick.Stop(); OnSeekTick(); };
    }

    /// <summary>The panel is opening: accept changes, start the clock and safety timers, subscribe to Windows' events.</summary>
    void StartLive()
    {
        HookLiveTimers();
        _liveSession++;
        _changes.Open();
        _inFlight.Reset();
        _failed = CenterSources.None;
        ArmClock();
        _safety.Interval = CenterLivePolicy.SafetyInterval;
        _safety.Start();
        if (!RegisterPower()) _failed |= CenterSources.Battery;
        _ = StartEventsAsync(_liveSession);
    }

    async Task StartEventsAsync(int session)
    {
        try
        {
            var audio = AudioSessions.StartEventsAsync(Mark, OnVolumeEvent);
            var others = _events.StartAsync(Mark);
            var failed = await others;
            if (!await audio) failed |= CenterSources.Volume | CenterSources.Output | CenterSources.Mixer;
            if (session != _liveSession || !Live) return;
            _failed |= failed;
            _safety.Interval = CenterLivePolicy.SafetyIntervalFor(_failed);
            if (_failed != CenterSources.None) Log.Note($"Center: no change events for {_failed}; refreshing every {_safety.Interval.TotalSeconds:0} s while open");
            UpdateMixerFallback();
        }
        catch (Exception ex)
        {
            Log.Warn("Center events: " + ex.Message);
            if (session != _liveSession || !Live) return;
            _failed |= CenterLivePolicy.Polled | CenterSources.Mixer;
            _safety.Interval = CenterLivePolicy.FallbackInterval;
            UpdateMixerFallback();
        }
    }

    /// <summary>The panel is closing: ignore every later change, stop all timers, unsubscribe (in the background).</summary>
    void StopLive()
    {
        _liveSession++;
        _changes.Close();
        _safety.Stop();
        _clockTick.Stop();
        _seekTick.Stop();
        _captureTick.Stop();
        _mixerTick.Stop();
        if (_frameHooked) { CompositionTarget.Rendering -= OnFrame; _frameHooked = false; }
        UnregisterPower();
        lock (_volumeGate) _volumeFromEvent = null;
        _mixerWatched = false;
        _ = AudioSessions.StopEventsAsync();
        _ = AudioSessions.WatchSessionsAsync(false);
        _ = _events.StopAsync();
    }

    // ───────── changes: from any thread, applied once per frame ─────────

    /// <summary>Something changed (any thread). Applied on the next frame together with whatever else changed.</summary>
    void Mark(CenterSources s)
    {
        if (_changes.Mark(s)) Dispatcher.BeginInvoke(HookFrame);
    }

    void HookFrame()
    {
        if (_frameHooked || !Live) { if (!Live) _changes.Take(); return; }
        _frameHooked = true;
        CompositionTarget.Rendering += OnFrame;
    }

    void OnFrame(object? sender, EventArgs e)
    {
        CompositionTarget.Rendering -= OnFrame;
        _frameHooked = false;
        var what = _changes.Take();
        if (what != CenterSources.None) _ = Apply(what);
    }

    /// <summary>Core Audio's volume callback hands the new values over (no re-read needed).</summary>
    void OnVolumeEvent(float level, bool muted)
    {
        lock (_volumeGate) _volumeFromEvent = (level, muted);
    }

    /// <summary>Everything the tiles show (3.16.3's RefreshLive), read again.</summary>
    Task RefreshLive() => Apply(CenterSources.Live);

    /// <summary>Reads what changed (off the UI thread where it can block) and updates the tiles that show it.</summary>
    async Task Apply(CenterSources what)
    {
        what = CenterLivePolicy.Allowed(what, Live, _editing);
        if (what == CenterSources.None) return;
        var run = _inFlight.Begin(what);
        if (run == CenterSources.None) return;
        int session = _liveSession;
        try
        {
            if (run.HasFlag(CenterSources.Clock)) ApplyClock();
            if (run.HasFlag(CenterSources.Rotation)) ApplyRotation(DeviceStatus.GetRotationLock());
            if (run.HasFlag(CenterSources.Capture)) RefreshCapture();
            if (run.HasFlag(CenterSources.Brightness)) ApplyBrightness();
            var reads = new List<Task>();
            if (run.HasFlag(CenterSources.Battery)) reads.Add(ReadBattery(session));
            if (run.HasFlag(CenterSources.Volume)) reads.Add(ReadVolume(session));
            if (run.HasFlag(CenterSources.Network)) reads.Add(ReadNetwork(session));
            if (run.HasFlag(CenterSources.Radios)) reads.Add(ReadRadios(session));
            if (run.HasFlag(CenterSources.Output)) reads.Add(ReadOutputs(session));
            if (run.HasFlag(CenterSources.Bluetooth)) reads.Add(CountBluetooth());
            if (run.HasFlag(CenterSources.Mixer)) reads.Add(RefreshMixer());
            if (run.HasFlag(CenterSources.Media)) reads.Add(RefreshMedia());
            else if (run.HasFlag(CenterSources.MediaTimeline)) reads.Add(RefreshTimeline());
            await Task.WhenAll(reads);
        }
        catch (Exception ex) { Log.Warn("Center refresh: " + ex.Message); }
        finally
        {
            if (session == _liveSession)
            {
                var again = _inFlight.End(run);
                if (again != CenterSources.None) Mark(again);
            }
        }
    }

    /// <summary>The last known values, at once (no Windows calls): opening and rebuilding never wait for a read.</summary>
    void ApplyCached()
    {
        ApplyClock();
        if (_editing) return;
        if (s_battery is { } b) ApplyBattery(b);
        if (s_volumeKnown) ApplyVolume(s_volume);
        if (s_net is { } n) ApplyNetwork(n);
        ApplyRadios();
        if (s_rotationKnown) ApplyRotation(s_rotation);
        if (s_outputs is not null) ApplyOutput();
        ApplyCachedMedia();
    }

    // ───────── clock ─────────

    void ArmClock()
    {
        _clockTick.Interval = CenterLivePolicy.UntilNextMinute(DateTime.Now);
        _clockTick.Start();
    }

    void ApplyClock()
    {
        var now = DateTime.Now;
        if (_clock is not null) _clock.Text = now.ToString("t", CultureInfo.CurrentCulture) + "  ·  " + now.ToString("ddd, MMM d", CultureInfo.CurrentCulture);
    }

    // ───────── battery (power setting notifications) ─────────

    static readonly Guid[] PowerSettings =
    {
        new("A7AD8041-B45A-4CAE-87A3-EECBB468A9E1"), // GUID_BATTERY_PERCENTAGE_REMAINING
        new("5D3E9A59-E9D5-4B00-A6BD-FF34FF516548"), // GUID_ACDC_POWER_SOURCE
        new("E00958C0-C213-4ACE-AC77-FECCED2EEEA5"), // GUID_POWER_SAVING_STATUS (battery saver)
        new("550E8400-E29B-41D4-A716-446655440000"), // GUID_ENERGY_SAVER_STATUS (Windows 11 24H2+)
    };
    readonly List<IntPtr> _powerRegs = new();
    bool _powerHooked;

    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr RegisterPowerSettingNotification(IntPtr recipient, ref Guid setting, int flags);
    [DllImport("user32.dll")] static extern bool UnregisterPowerSettingNotification(IntPtr handle);

    /// <summary>Power notifications to this window while open. False when none could be registered.</summary>
    bool RegisterPower()
    {
        var h = new WindowInteropHelper(this).EnsureHandle();
        if (!_powerHooked) { HwndSource.FromHwnd(h)?.AddHook(PowerHook); _powerHooked = true; }
        UnregisterPower();
        foreach (var g in PowerSettings)
        {
            var guid = g;
            try { var r = RegisterPowerSettingNotification(h, ref guid, 0 /* DEVICE_NOTIFY_WINDOW_HANDLE */); if (r != IntPtr.Zero) _powerRegs.Add(r); }
            catch (Exception ex) { Log.Info("Power notifications: " + ex.Message); break; }
        }
        return _powerRegs.Count > 0;
    }

    void UnregisterPower()
    {
        foreach (var r in _powerRegs) { try { UnregisterPowerSettingNotification(r); } catch { } }
        _powerRegs.Clear();
    }

    IntPtr PowerHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // PBT_POWERSETTINGCHANGE (a setting above) or PBT_APMPOWERSTATUSCHANGE (plugged in, unplugged, level).
        if (msg == Native.WM_POWERBROADCAST && (wParam == 0x8013 || wParam == 0x000A)) Mark(CenterSources.Battery);
        return IntPtr.Zero;
    }

    async Task ReadBattery(int session)
    {
        var b = await Task.Run(DeviceStatus.GetBattery);
        if (session != _liveSession) return;
        s_battery = b;
        ApplyBattery(b);
    }

    void ApplyBattery(DeviceStatus.BatteryInfo b)
    {
        if (_editing) return;
        if (_battery is not null) _battery.Text = b.Present ? $"Battery {b.Percent}%{(b.Charging ? ", charging" : b.OnAc ? ", plugged in" : "")}" : "Plugged in";
        SetDetail(_batteryCard, b.Present ? Glyph.BatteryLevel(b.Percent, b.Charging) : Glyph.Power, b.Present ? $"{b.Percent}%" : "Power", DeviceStatus.Describe(b));
    }

    // ───────── volume (IAudioEndpointVolumeCallback) ─────────

    float? _volPending;
    bool _volSending;
    DateTime _volChangedAt;

    async Task ReadVolume(int session)
    {
        (float Level, bool Muted)? v;
        lock (_volumeGate) { v = _volumeFromEvent; _volumeFromEvent = null; }
        if (v is null)
        {
            var r = await AudioSessions.ReadMasterAsync();
            if (session != _liveSession) return;
            v = r is null ? null : (r.Item1, r.Item2);
        }
        s_volume = v;
        s_volumeKnown = true;
        ApplyVolume(v);
    }

    void ApplyVolume((float Level, bool Muted)? v)
    {
        var now = DateTime.UtcNow;
        if (_volume is not null)
        {
            // The user's own drag comes back as events too: the slider and its number stay with the finger.
            bool hold = CenterLivePolicy.HoldForUser(_volume.IsMouseCaptured || _volume.AreAnyTouchesCaptured || _volSending, _volChangedAt, now);
            if (!hold)
            {
                if (v is not null) SetSlider(_volume, v.Value.Level * 100);
                if (_volPct is not null) _volPct.Text = v is null ? "No output" : v.Value.Muted ? "Muted" : Pct(v.Value.Level * 100);
            }
        }
        else if (_volPct is not null) _volPct.Text = v is null ? "No output" : v.Value.Muted ? "Muted" : Pct(v.Value.Level * 100);
        if (_mute is not null) _mute.GlyphText = v is null || v.Value.Muted ? Glyph.Mute : Glyph.Volume;
        if (_toggles.TryGetValue(CenterTiles.Mute, out var muteTile)) UpdateTile(muteTile, v?.Muted);
        // The mixer's master row follows the same notification.
        if (v is { } m)
        {
            if (_masterSlider is { } ms && !CenterLivePolicy.HoldForUser(ms.IsMouseCaptured || ms.AreAnyTouchesCaptured, _masterChangedAt, now)) SetSlider(ms, m.Level * 100);
            if (_masterMute is not null) _masterMute.GlyphText = m.Muted ? Glyph.Mute : Glyph.Volume;
        }
    }

    /// <summary>The Volume tile's slider: only the newest value goes to Windows (on the audio worker, not the UI thread).</summary>
    void SendMasterVolume(float level)
    {
        _volChangedAt = DateTime.UtcNow;
        _volPending = level;
        if (_volSending) return;
        _ = Send();
        async Task Send()
        {
            _volSending = true;
            try
            {
                while (_volPending is { } l)
                {
                    _volPending = null;
                    if (await AudioSessions.SetMasterAsync(l) is null) break; // timed out
                }
            }
            finally { _volSending = false; _volChangedAt = DateTime.UtcNow; }
        }
    }

    static void SetSlider(GlassSlider s, double value)
    {
        if (Math.Abs(s.Value - value) > 0.01) s.Value = value;
    }

    // ───────── network (NetworkStatusChanged, WLAN notifications) and radios (Radio.StateChanged) ─────────

    async Task ReadNetwork(int session)
    {
        var net = await Task.Run(DeviceStatus.GetNetwork);
        if (session != _liveSession) return;
        s_net = net;
        ApplyNetwork(net);
    }

    void ApplyNetwork(DeviceStatus.NetInfo net)
    {
        SetDetail(_netCard, net.Kind switch { DeviceStatus.NetKind.Wifi => SignalGlyph(net.Bars), DeviceStatus.NetKind.Ethernet => Glyph.Ethernet, DeviceStatus.NetKind.None => "\uF384", _ => Glyph.Network },
            net.Name,
            net.Kind switch
            {
                DeviceStatus.NetKind.None => "Tap to connect",
                DeviceStatus.NetKind.Wifi => (net.Internet ? "Connected" : "No internet") + $" · signal {net.Bars}/5",
                _ => net.Internet ? "Connected" : "No internet",
            });
        ApplyRadios(); // the Wi-Fi tile names the network
    }

    async Task ReadRadios(int session)
    {
        var r = await RadioToggles.SnapshotAsync();
        if (session != _liveSession) return;
        s_radios = r;
        ApplyRadios();
    }

    void ApplyRadios()
    {
        if (s_radios is not { } r || _editing) return;
        if (_toggles.TryGetValue(CenterTiles.WiFi, out var wifi)) UpdateTile(wifi, r.WiFi, s_net is { Kind: DeviceStatus.NetKind.Wifi } n ? n.Name : null);
        if (_toggles.TryGetValue(CenterTiles.Bluetooth, out var bt)) UpdateTile(bt, r.Bluetooth, _btConnected > 0 ? $"{_btConnected} connected" : null);
        if (_toggles.TryGetValue(CenterTiles.Airplane, out var air)) UpdateTile(air, r.Airplane);
    }

    void ApplyRotation(bool? locked)
    {
        s_rotation = locked;
        s_rotationKnown = true;
        if (_toggles.TryGetValue(CenterTiles.Rotation, out var rot)) UpdateTile(rot, locked);
    }

    /// <summary>What each tile shows now, so a repeated event doesn't repaint it (or nudge its glow).</summary>
    readonly Dictionary<GlassButton, (bool? On, string? Detail)> _tileShown = new();

    void UpdateTile(GlassButton b, bool? on, string? detail = null)
    {
        if (_tileShown.TryGetValue(b, out var shown) && shown.On == on && shown.Detail == detail) return;
        _tileShown[b] = (on, detail);
        SetTileState(b, on, detail);
    }

    // ───────── sound output (IMMNotificationClient) ─────────

    GlassButton? _outputCard, _outputWide;
    Action? _outputSheetFill;

    async Task ReadOutputs(int session)
    {
        var list = await AudioSessions.ReadOutputsAsync();
        if (session != _liveSession || list is null) return;
        s_outputs = list;
        ApplyOutput();
        _outputSheetFill?.Invoke();
    }

    void ApplyOutput()
    {
        if (_editing) return;
        var current = s_outputs?.FirstOrDefault(d => d.IsDefault);
        SetDetail(_outputCard, current is null ? Glyph.Volume : OutputGlyph(current.Kind), "Sound output", current?.Name ?? "Choose");
        if (_outputWide is { } w)
        {
            w.Text = current?.Name ?? "Choose sound output";
            AutomationProperties.SetName(w, "Sound output: " + (current?.Name ?? "none"));
        }
    }

    // ───────── built-in screen brightness (WMI event) ─────────

    GlassSlider? _builtInSlider;
    BrightnessTarget? _builtInTarget;
    DateTime _brightnessSetAt;

    void ApplyBrightness()
    {
        int b = _events.LatestBrightness;
        if (b < 0 || _builtInSlider is not { } s || _builtInTarget is not { } t) return;
        if (CenterLivePolicy.HoldForUser(s.IsMouseCaptured || s.AreAnyTouchesCaptured, _brightnessSetAt, DateTime.UtcNow)) return;
        t.Percent = b;
        SetSlider(s, b);
    }

    // ───────── mixer (IAudioSessionNotification + IAudioSessionEvents) ─────────

    /// <summary>Per-session events only while a mixer shows.</summary>
    void SetMixerWatch(bool on)
    {
        if (on == _mixerWatched || !Live) return;
        _mixerWatched = on;
        _ = AudioSessions.WatchSessionsAsync(on);
    }

    /// <summary>3.16.3's one-second mixer refresh, only when its events failed or Windows didn't answer a read.</summary>
    void UpdateMixerFallback(bool readFailed = false)
    {
        bool need = _mixerHost is not null && Live && ((_failed & CenterSources.Mixer) != 0 || readFailed);
        if (need) { _mixerTick.Interval = CenterLivePolicy.MixerFallbackInterval; _mixerTick.Start(); }
        else _mixerTick.Stop();
    }

    // ───────── media position (between TimelinePropertiesChanged events) ─────────

    NowPlaying.Timeline? _timeline;
    DateTime _timelineAt;
    bool _mediaPlaying;

    async Task RefreshTimeline()
    {
        if (_mediaSeek is null) return;
        var card = _mediaCard;
        var t = await NowPlaying.GetTimelineAsync();
        if (card != _mediaCard || t is null) return;
        s_mediaTimeline = t;
        s_mediaTimelineAt = DateTime.UtcNow;
        UpdateSeek(t, s_mediaTimelineAt);
    }

    /// <summary>Moves the seek bar on each new second of the position, estimated locally (no call to Windows).</summary>
    void ArmSeekTick()
    {
        _seekTick.Stop();
        if (!Live || _mediaSeek is null || _timeline is null || !_mediaPlaying) return;
        var pos = CenterLivePolicy.Extrapolate(_timeline.Position, _timeline.Duration, _timelineAt, DateTime.UtcNow, true);
        if (pos >= _timeline.Duration) return;
        _seekTick.Interval = CenterLivePolicy.UntilNextSecond(pos);
        _seekTick.Start();
    }

    void OnSeekTick()
    {
        if (!Live || _mediaSeek is null || _timeline is null) return;
        ShowSeek(CenterLivePolicy.Extrapolate(_timeline.Position, _timeline.Duration, _timelineAt, DateTime.UtcNow, _mediaPlaying), _timeline.Duration);
        ArmSeekTick();
    }

    // ───────── caching ─────────

    /// <summary>A small static part (artwork, an app icon) rendered once to a bitmap; never containers, text or glows.</summary>
    void CacheStatic(FrameworkElement e, double width, double height)
    {
        if (!CenterLivePolicy.ShouldCache(width, height, animatedGlow: false, hasText: false, CompatibilityRendering)) return;
        try { e.CacheMode = new BitmapCache(Math.Max(1, _dpiScale)) { SnapsToDevicePixels = true }; }
        catch (Exception ex) { e.CacheMode = null; Log.Info("Center cache: " + ex.Message); }
    }
}
