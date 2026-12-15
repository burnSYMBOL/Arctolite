using System.Runtime.InteropServices;
using Arctolite.Core.Apps.Center;

namespace Arctolite.Platform;

#region Core Audio notification interfaces (mmdeviceapi.h, endpointvolume.h, audiopolicy.h)

// Implemented by us (Windows calls them). Public and ComImport so the runtime builds a COM wrapper (CCW) for them.
// Pointer and string arguments stay IntPtr: we never keep them, and the callbacks must return quickly.

/// <summary>Default device changed, devices added, removed or enabled.</summary>
[ComImport, Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IMMNotificationClient
{
    [PreserveSig] int OnDeviceStateChanged(IntPtr deviceId, int newState);
    [PreserveSig] int OnDeviceAdded(IntPtr deviceId);
    [PreserveSig] int OnDeviceRemoved(IntPtr deviceId);
    [PreserveSig] int OnDefaultDeviceChanged(int flow, int role, IntPtr defaultDeviceId);
    [PreserveSig] int OnPropertyValueChanged(IntPtr deviceId, PropertyKeyValue key);
}

/// <summary>PROPERTYKEY passed by value to <see cref="IMMNotificationClient.OnPropertyValueChanged"/>.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct PropertyKeyValue { public Guid fmtid; public uint pid; }

/// <summary>Master volume or mute changed (AUDIO_VOLUME_NOTIFICATION_DATA carries the new values).</summary>
[ComImport, Guid("657804FA-D6AD-4496-8A60-352752AF4F89"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IAudioEndpointVolumeCallback
{
    [PreserveSig] int OnNotify(IntPtr data);
}

/// <summary>A new audio session started (an app began playing).</summary>
[ComImport, Guid("641DD20B-4D41-49CC-ABA3-174B9477BB08"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IAudioSessionNotification
{
    [PreserveSig] int OnSessionCreated(IntPtr newSession);
}

/// <summary>One session's volume, mute, state or name changed, or it went away.</summary>
[ComImport, Guid("24918ACC-64B3-37C1-8CA9-74A66E9957A8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IAudioSessionEvents
{
    [PreserveSig] int OnDisplayNameChanged(IntPtr newName, IntPtr eventContext);
    [PreserveSig] int OnIconPathChanged(IntPtr newIconPath, IntPtr eventContext);
    [PreserveSig] int OnSimpleVolumeChanged(float newVolume, int newMute, IntPtr eventContext);
    [PreserveSig] int OnChannelVolumeChanged(uint channelCount, IntPtr newChannelVolumes, uint changedChannel, IntPtr eventContext);
    [PreserveSig] int OnGroupingParamChanged(IntPtr newGroupingParam, IntPtr eventContext);
    [PreserveSig] int OnStateChanged(int newState);
    [PreserveSig] int OnSessionDisconnected(int reason);
}

#endregion

/// <summary>
/// Change notifications for Arctolite Center (3.17: no more polling). Everything is registered and unregistered on
/// the audio sessions worker (an MTA thread, with the same timeouts as the reads); Windows calls the sinks on its own
/// threads, and they only report what changed (<see cref="CenterSources"/>) or queue work back to the worker.
/// Started when Center opens, stopped when it closes: nothing runs while it's hidden.
/// </summary>
internal static partial class AudioSessions
{
    static readonly object EvGate = new();
    static volatile Action<CenterSources>? _evMark;
    static volatile Action<float, bool>? _evVolume;
    static IMMDeviceEnumerator? _evEnum;
    static IntPtr _deviceSinkPtr;
    static IMMDevice? _evDevice;
    static IAudioEndpointVolume? _evEndpoint;
    static IntPtr _volumeSinkPtr;
    static bool _wantSessions;
    static IAudioSessionManager2? _evManager;
    static IntPtr _createdSinkPtr;
    static readonly Dictionary<string, (IAudioSessionControl2 Ctl, IntPtr Sink)> SessionSinks = new();

    static readonly DeviceSink TheDeviceSink = new();
    static readonly VolumeSink TheVolumeSink = new();
    static readonly SessionCreatedSink TheCreatedSink = new();

    /// <summary>
    /// Starts listening: default device and device list changes, master volume/mute (the new values are handed to
    /// <paramref name="volume"/>, no re-read needed) and, when <see cref="WatchSessionsAsync"/> asks, the mixer's sessions.
    /// False when it couldn't (the caller falls back to 3.16.3's polling).
    /// </summary>
    public static async Task<bool> StartEventsAsync(Action<CenterSources> mark, Action<float, bool> volume) =>
        await Run<object>(() =>
        {
            lock (EvGate)
            {
                StopEventsCore();
                _evMark = mark;
                _evVolume = volume;
                return StartEventsCore() ? true : null;
            }
        }) is not null;

    /// <summary>Stops every notification (Center closed). Safe to call when nothing is registered.</summary>
    public static Task StopEventsAsync()
    {
        _evMark = null; // late callbacks do nothing from now on
        _evVolume = null;
        return Run<object>(() => { lock (EvGate) StopEventsCore(); return true; });
    }

    /// <summary>Per-session events only while the mixer shows (one registration per app playing sound).</summary>
    public static async Task<bool> WatchSessionsAsync(bool on) =>
        await Run<object>(() =>
        {
            lock (EvGate)
            {
                _wantSessions = on;
                if (!on) { DetachSessions(); return true; }
                if (_evMark is null) return true; // not started (Center closed): nothing to do
                return AttachSessions() ? true : null;
            }
        }) is not null;

    // ───────── worker thread only (under EvGate) ─────────

    static bool StartEventsCore()
    {
        try
        {
            _evEnum = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
            _deviceSinkPtr = Marshal.GetComInterfaceForObject(TheDeviceSink, typeof(IMMNotificationClient));
            if (_evEnum.RegisterEndpointNotificationCallback(_deviceSinkPtr) != 0)
            {
                Marshal.Release(_deviceSinkPtr);
                _deviceSinkPtr = IntPtr.Zero;
                return false;
            }
            return AttachDefault();
        }
        catch (Exception ex) { Services.Log.Info("Audio events: " + ex.Message); return false; }
    }

    static void StopEventsCore()
    {
        DetachDefault();
        if (_evEnum is not null && _deviceSinkPtr != IntPtr.Zero)
        {
            try { _evEnum.UnregisterEndpointNotificationCallback(_deviceSinkPtr); } catch { }
        }
        if (_deviceSinkPtr != IntPtr.Zero) { Marshal.Release(_deviceSinkPtr); _deviceSinkPtr = IntPtr.Zero; }
        Release(_evEnum);
        _evEnum = null;
    }

    /// <summary>Volume callback (and sessions, if wanted) on the current default output. True also with no output at all.</summary>
    static bool AttachDefault()
    {
        if (_evEnum is null) return false;
        if (_evEnum.GetDefaultAudioEndpoint(0 /*eRender*/, 1 /*eMultimedia*/, out var dev) != 0 || dev is null) return true; // no output: nothing to watch
        _evDevice = dev;
        var iid = typeof(IAudioEndpointVolume).GUID;
        if (dev.Activate(ref iid, 23 /*CLSCTX_ALL*/, IntPtr.Zero, out var o) != 0 || o is not IAudioEndpointVolume ep) return false;
        _volumeSinkPtr = Marshal.GetComInterfaceForObject(TheVolumeSink, typeof(IAudioEndpointVolumeCallback));
        if (ep.RegisterControlChangeNotify(_volumeSinkPtr) != 0)
        {
            Marshal.Release(_volumeSinkPtr);
            _volumeSinkPtr = IntPtr.Zero;
            Release(ep);
            return false;
        }
        _evEndpoint = ep;
        return !_wantSessions || AttachSessions();
    }

    static void DetachDefault()
    {
        DetachSessions();
        if (_evEndpoint is not null && _volumeSinkPtr != IntPtr.Zero)
        {
            try { _evEndpoint.UnregisterControlChangeNotify(_volumeSinkPtr); } catch { }
        }
        if (_volumeSinkPtr != IntPtr.Zero) { Marshal.Release(_volumeSinkPtr); _volumeSinkPtr = IntPtr.Zero; }
        Release(_evEndpoint);
        _evEndpoint = null;
        Release(_evDevice);
        _evDevice = null;
    }

    static bool AttachSessions()
    {
        if (_evManager is not null) return true;
        if (_evDevice is null) return true; // no output
        try
        {
            var iid = typeof(IAudioSessionManager2).GUID;
            if (_evDevice.Activate(ref iid, 23 /*CLSCTX_ALL*/, IntPtr.Zero, out var o) != 0 || o is not IAudioSessionManager2 mgr) return false;
            _evManager = mgr;
            // Enumerating first is required: Windows only sends session notifications after GetSessionEnumerator.
            SyncSessions();
            _createdSinkPtr = Marshal.GetComInterfaceForObject(TheCreatedSink, typeof(IAudioSessionNotification));
            if (mgr.RegisterSessionNotification(_createdSinkPtr) != 0)
            {
                Marshal.Release(_createdSinkPtr);
                _createdSinkPtr = IntPtr.Zero;
                return false;
            }
            return true;
        }
        catch (Exception ex) { Services.Log.Info("Audio session events: " + ex.Message); return false; }
    }

    static void DetachSessions()
    {
        foreach (var (ctl, sink) in SessionSinks.Values)
        {
            try { ctl.UnregisterAudioSessionNotification(sink); } catch { }
            Marshal.Release(sink);
            Release(ctl);
        }
        SessionSinks.Clear();
        if (_evManager is not null && _createdSinkPtr != IntPtr.Zero)
        {
            try { _evManager.UnregisterSessionNotification(_createdSinkPtr); } catch { }
        }
        if (_createdSinkPtr != IntPtr.Zero) { Marshal.Release(_createdSinkPtr); _createdSinkPtr = IntPtr.Zero; }
        Release(_evManager);
        _evManager = null;
    }

    /// <summary>Registers events on sessions we don't watch yet and lets go of ones that are gone.</summary>
    static void SyncSessions()
    {
        if (_evManager is null) return;
        IAudioSessionEnumerator? sessions = null;
        var seen = new HashSet<string>();
        try
        {
            if (_evManager.GetSessionEnumerator(out sessions) != 0 || sessions is null) return;
            sessions.GetCount(out int n);
            for (int i = 0; i < n; i++)
            {
                if (sessions.GetSession(i, out var ctl) != 0 || ctl is null) continue;
                bool keep = false;
                try
                {
                    if (ctl.GetSessionInstanceIdentifier(out var idPtr) != 0) continue;
                    var id = TakeString(idPtr);
                    if (string.IsNullOrEmpty(id)) continue;
                    seen.Add(id);
                    if (SessionSinks.ContainsKey(id)) continue;
                    var sink = Marshal.GetComInterfaceForObject(new SessionSink(), typeof(IAudioSessionEvents));
                    if (ctl.RegisterAudioSessionNotification(sink) != 0) { Marshal.Release(sink); continue; }
                    SessionSinks[id] = (ctl, sink);
                    keep = true;
                }
                finally { if (!keep) Release(ctl); }
            }
        }
        finally { Release(sessions); }
        foreach (var id in SessionSinks.Keys.Where(k => !seen.Contains(k)).ToList())
        {
            var (ctl, sink) = SessionSinks[id];
            try { ctl.UnregisterAudioSessionNotification(sink); } catch { }
            Marshal.Release(sink);
            Release(ctl);
            SessionSinks.Remove(id);
        }
    }

    /// <summary>Queues work on the worker from a callback (never registers or releases inside Windows' callback).</summary>
    static void Post(Action work) => _ = Run<object>(() => { lock (EvGate) { if (_evMark is not null) work(); } return true; });

    static void EvMark(CenterSources s)
    {
        try { _evMark?.Invoke(s); } catch (Exception ex) { Services.Log.Info("Audio events: " + ex.Message); }
    }

    // ───────── sinks (called by Windows on its own threads: report and return) ─────────

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    public sealed class DeviceSink : IMMNotificationClient
    {
        public int OnDeviceStateChanged(IntPtr deviceId, int newState) { EvMark(CenterSources.Output | CenterSources.Bluetooth); return 0; }
        public int OnDeviceAdded(IntPtr deviceId) { EvMark(CenterSources.Output | CenterSources.Bluetooth); return 0; }
        public int OnDeviceRemoved(IntPtr deviceId) { EvMark(CenterSources.Output | CenterSources.Bluetooth); return 0; }
        public int OnDefaultDeviceChanged(int flow, int role, IntPtr defaultDeviceId)
        {
            // Windows sends this once per role; the Center (like SystemVolume) follows eRender / eMultimedia.
            if (flow != 0 || role != 1) return 0;
            Post(() => { DetachDefault(); AttachDefault(); });
            EvMark(CenterSources.Volume | CenterSources.Output | CenterSources.Mixer);
            return 0;
        }
        public int OnPropertyValueChanged(IntPtr deviceId, PropertyKeyValue key) => 0; // frequent and nothing Center shows
    }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    public sealed class VolumeSink : IAudioEndpointVolumeCallback
    {
        public int OnNotify(IntPtr data)
        {
            if (data == IntPtr.Zero) return 0;
            try
            {
                // AUDIO_VOLUME_NOTIFICATION_DATA: GUID guidEventContext; BOOL bMuted; float fMasterVolume; …
                bool muted = Marshal.ReadInt32(data, 16) != 0;
                float level = BitConverter.Int32BitsToSingle(Marshal.ReadInt32(data, 20));
                _evVolume?.Invoke(Math.Clamp(level, 0f, 1f), muted);
            }
            catch { }
            EvMark(CenterSources.Volume);
            return 0;
        }
    }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    public sealed class SessionCreatedSink : IAudioSessionNotification
    {
        public int OnSessionCreated(IntPtr newSession)
        {
            Post(SyncSessions);
            EvMark(CenterSources.Mixer);
            return 0;
        }
    }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    public sealed class SessionSink : IAudioSessionEvents
    {
        public int OnDisplayNameChanged(IntPtr newName, IntPtr eventContext) { EvMark(CenterSources.Mixer); return 0; }
        public int OnIconPathChanged(IntPtr newIconPath, IntPtr eventContext) => 0;
        public int OnSimpleVolumeChanged(float newVolume, int newMute, IntPtr eventContext)
        {
            // Our own slider's changes come back here too: the row already shows them.
            try { if (eventContext != IntPtr.Zero && Marshal.PtrToStructure<Guid>(eventContext) == _context) return 0; } catch { }
            EvMark(CenterSources.Mixer);
            return 0;
        }
        public int OnChannelVolumeChanged(uint channelCount, IntPtr newChannelVolumes, uint changedChannel, IntPtr eventContext) => 0;
        public int OnGroupingParamChanged(IntPtr newGroupingParam, IntPtr eventContext) => 0;
        public int OnStateChanged(int newState) { EvMark(CenterSources.Mixer); return 0; }
        public int OnSessionDisconnected(int reason) { Post(SyncSessions); EvMark(CenterSources.Mixer); return 0; }
    }

    // ───────── reads for Center (on the worker, with the timeout) ─────────

    /// <summary>The sound outputs (null when Windows didn't answer in time).</summary>
    public static Task<List<AudioOutput>?> ReadOutputsAsync() => Run(AudioOutputs.List);
}
