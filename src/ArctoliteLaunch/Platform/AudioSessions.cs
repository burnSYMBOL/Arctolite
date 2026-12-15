using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Arctolite.Core.Apps.Center;

namespace Arctolite.Platform;

#region Core Audio session interfaces (audiopolicy.h)

// COM interop note: ComImport interfaces can't inherit another ComImport interface's vtable in .NET, so every
// interface below lists its base interface's methods first, in the exact order of the Windows SDK header. Only
// methods actually called have real signatures; the others keep their slots.

/// <summary>IAudioSessionManager2 (IAudioSessionManager's two methods first).</summary>
[ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioSessionManager2
{
    // IAudioSessionManager
    [PreserveSig] int GetAudioSessionControl(IntPtr sessionGuid, int streamFlags, out IntPtr sessionControl);
    [PreserveSig] int GetSimpleAudioVolume(IntPtr sessionGuid, int streamFlags, out IntPtr audioVolume);
    // IAudioSessionManager2
    [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator sessionEnum);
    [PreserveSig] int RegisterSessionNotification(IntPtr notification);
    [PreserveSig] int UnregisterSessionNotification(IntPtr notification);
    [PreserveSig] int RegisterDuckNotification([MarshalAs(UnmanagedType.LPWStr)] string sessionId, IntPtr duckNotification);
    [PreserveSig] int UnregisterDuckNotification(IntPtr duckNotification);
}

[ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioSessionEnumerator
{
    [PreserveSig] int GetCount(out int count);
    [PreserveSig] int GetSession(int index, out IAudioSessionControl2 session);
}

/// <summary>IAudioSessionControl2 (IAudioSessionControl's nine methods first).</summary>
[ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioSessionControl2
{
    // IAudioSessionControl (F4B1A599-7266-4319-A8CA-E70ACB11E8CD)
    [PreserveSig] int GetState(out int state);
    [PreserveSig] int GetDisplayName(out IntPtr name);
    [PreserveSig] int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string value, IntPtr eventContext);
    [PreserveSig] int GetIconPath(out IntPtr path);
    [PreserveSig] int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string value, IntPtr eventContext);
    [PreserveSig] int GetGroupingParam(out Guid groupingParam);
    [PreserveSig] int SetGroupingParam(ref Guid groupingParam, IntPtr eventContext);
    [PreserveSig] int RegisterAudioSessionNotification(IntPtr client);
    [PreserveSig] int UnregisterAudioSessionNotification(IntPtr client);
    // IAudioSessionControl2
    [PreserveSig] int GetSessionIdentifier(out IntPtr id);
    [PreserveSig] int GetSessionInstanceIdentifier(out IntPtr id);
    [PreserveSig] int GetProcessId(out uint pid);
    /// <summary>S_OK (0) for the system sounds session, S_FALSE (1) otherwise.</summary>
    [PreserveSig] int IsSystemSoundsSession();
    [PreserveSig] int SetDuckingPreference([MarshalAs(UnmanagedType.Bool)] bool optOut);
}

[ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ISimpleAudioVolume
{
    [PreserveSig] int SetMasterVolume(float level, ref Guid eventContext);
    [PreserveSig] int GetMasterVolume(out float level);
    [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid eventContext);
    [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
}

#endregion

/// <summary>
/// The per-app volume mixer's access to Windows' audio sessions (Core Audio: IAudioSessionManager2 →
/// IAudioSessionEnumerator → IAudioSessionControl2 + ISimpleAudioVolume), plus the master volume.
///
/// Everything COM runs on one dedicated MTA thread (the Core Audio objects are free-threaded, so no message pump is
/// needed and the UI's STA never blocks on them). Callers await <see cref="ReadAsync"/> and friends, which give up
/// after a timeout: if the audio service is stuck, the worker is abandoned (a new one starts next time) and the UI
/// just shows nothing. Only plain records leave the worker; COM objects never do.
/// </summary>
internal static partial class AudioSessions
{
    sealed class Worker
    {
        public readonly BlockingCollection<Action> Queue = new();
        public readonly Thread Thread;
        public Worker()
        {
            Thread = new Thread(Loop) { IsBackground = true, Name = "Arctolite audio sessions" };
            Thread.SetApartmentState(ApartmentState.MTA);
            Thread.Start();
        }
        void Loop()
        {
            foreach (var work in Queue.GetConsumingEnumerable())
            {
                try { work(); } catch (Exception ex) { Services.Log.Info("Audio sessions: " + ex.Message); }
            }
        }
    }

    static readonly object Gate = new();
    static Worker? _worker;
    /// <summary>Volume controls from the last read, by session instance id (worker thread only).</summary>
    static readonly Dictionary<string, ISimpleAudioVolume> Volumes = new();
    static readonly Dictionary<string, string?> Names = new(StringComparer.OrdinalIgnoreCase);
    static Guid _context = Guid.NewGuid(); // our own changes, so a notification listener could ignore them

    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(2);

    static Task<T?> Run<T>(Func<T?> work, TimeSpan? timeout = null) where T : class
    {
        Worker w;
        lock (Gate) w = _worker ??= new Worker();
        var tcs = new TaskCompletionSource<T?>(TaskCreationOptions.RunContinuationsAsynchronously);
        try { w.Queue.Add(() => { try { tcs.TrySetResult(work()); } catch (Exception ex) { Services.Log.Info("Audio sessions: " + ex.Message); tcs.TrySetResult(null); } }); }
        catch (InvalidOperationException) { return Task.FromResult<T?>(null); }
        return WithTimeout(tcs.Task, w, timeout ?? Timeout);
    }

    static async Task<T?> WithTimeout<T>(Task<T?> task, Worker w, TimeSpan timeout) where T : class
    {
        if (await Task.WhenAny(task, Task.Delay(timeout)) == task) return await task;
        // Stuck (the audio service isn't answering): let this worker go and start a fresh one next time.
        Services.Log.Warn("Audio sessions: Windows didn't answer in time");
        lock (Gate) if (_worker == w) { _worker = null; w.Queue.CompleteAdding(); }
        return null;
    }

    /// <summary>The apps playing (or able to play) sound on the default output, grouped for the mixer. Null on failure or timeout.</summary>
    public static async Task<List<MixerApp>?> ReadAsync()
    {
        var sessions = await Run(ReadSessions);
        return sessions is null ? null : MixerLogic.Group(sessions, Friendly);
    }

    /// <summary>Sets every session of a row (null when it didn't answer in time).</summary>
    public static Task<object?> SetVolumeAsync(IReadOnlyList<string> sessionIds, float level) => Run<object>(() =>
    {
        foreach (var id in sessionIds)
            if (Volumes.TryGetValue(id, out var v)) { v.SetMasterVolume(Math.Clamp(level, 0f, 1f), ref _context); if (level > 0) v.SetMute(false, ref _context); }
        return true;
    });

    public static Task<object?> SetMuteAsync(IReadOnlyList<string> sessionIds, bool mute) => Run<object>(() =>
    {
        foreach (var id in sessionIds) if (Volumes.TryGetValue(id, out var v)) v.SetMute(mute, ref _context);
        return true;
    });

    /// <summary>Master volume on the worker too (the same IAudioEndpointVolume the Center slider uses).</summary>
    public static Task<Tuple<float, bool>?> ReadMasterAsync() => Run<Tuple<float, bool>>(() => SystemVolume.Get() is { } v ? Tuple.Create(v.level, v.muted) : null);
    public static Task<object?> SetMasterAsync(float level) => Run<object>(() => SystemVolume.Set(level));
    public static Task<object?> SetMasterMuteAsync(bool mute) => Run<object>(() => SystemVolume.SetMute(mute));

    /// <summary>
    /// 3.18 review: whether this process has an active audio stream (playing or recording) on any active endpoint —
    /// Music, Player, Podcasts, voice chat, dictation, Voice Memos. Null when Windows didn't answer (callers treat that
    /// as "yes, busy").
    /// </summary>
    public static async Task<bool?> OwnStreamActiveAsync()
    {
        var r = await Run<object>(() => OwnStreamActive() ? (object)true : (object)false);
        return r is bool b ? b : null;
    }

    static bool OwnStreamActive()
    {
        uint self = (uint)Environment.ProcessId;
        IMMDeviceEnumerator? en = null;
        IMMDeviceCollection? devices = null;
        try
        {
            en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
            if (en.EnumAudioEndpoints(2 /*eAll*/, 1 /*DEVICE_STATE_ACTIVE*/, out var pDevices) != 0 || pDevices == IntPtr.Zero) return false;
            try { devices = (IMMDeviceCollection)Marshal.GetObjectForIUnknown(pDevices); }
            finally { Marshal.Release(pDevices); }
            devices.GetCount(out uint count);
            for (uint d = 0; d < count; d++)
            {
                IMMDevice? dev = null;
                IAudioSessionManager2? mgr = null;
                IAudioSessionEnumerator? sessions = null;
                try
                {
                    if (devices.Item(d, out dev) != 0 || dev is null) continue;
                    var iid = typeof(IAudioSessionManager2).GUID;
                    if (dev.Activate(ref iid, 23 /*CLSCTX_ALL*/, IntPtr.Zero, out var o) != 0) continue;
                    mgr = o as IAudioSessionManager2;
                    if (mgr is null || mgr.GetSessionEnumerator(out sessions) != 0 || sessions is null) continue;
                    sessions.GetCount(out int n);
                    for (int i = 0; i < n; i++)
                    {
                        if (sessions.GetSession(i, out var ctl) != 0 || ctl is null) continue;
                        try
                        {
                            if (ctl.GetProcessId(out uint pid) == 0 && pid == self && ctl.GetState(out int state) == 0 && state == 1 /*AudioSessionStateActive*/)
                                return true;
                        }
                        finally { Release(ctl); }
                    }
                }
                finally
                {
                    Release(sessions);
                    Release(mgr);
                    Release(dev);
                }
            }
            return false;
        }
        finally
        {
            Release(devices);
            Release(en);
        }
    }

    // ───────── worker thread only ─────────

    static List<AudioSessionInfo> ReadSessions()
    {
        foreach (var v in Volumes.Values) Release(v);
        Volumes.Clear();
        var list = new List<AudioSessionInfo>();
        IMMDeviceEnumerator? en = null;
        IMMDevice? dev = null;
        IAudioSessionManager2? mgr = null;
        IAudioSessionEnumerator? sessions = null;
        try
        {
            en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
            if (en.GetDefaultAudioEndpoint(0 /*eRender*/, 1 /*eMultimedia*/, out dev) != 0 || dev is null) return list;
            var iid = typeof(IAudioSessionManager2).GUID;
            if (dev.Activate(ref iid, 23 /*CLSCTX_ALL*/, IntPtr.Zero, out var o) != 0) return list;
            mgr = o as IAudioSessionManager2;
            if (mgr is null || mgr.GetSessionEnumerator(out sessions) != 0 || sessions is null) return list;
            sessions.GetCount(out int n);
            for (int i = 0; i < n; i++)
            {
                if (sessions.GetSession(i, out var ctl) != 0 || ctl is null) continue;
                try
                {
                    if (ctl.GetSessionInstanceIdentifier(out var idPtr) != 0) continue;
                    var id = TakeString(idPtr);
                    if (string.IsNullOrEmpty(id)) continue;
                    ctl.GetState(out int state);
                    ctl.GetProcessId(out uint pid);
                    bool system = ctl.IsSystemSoundsSession() == 0;
                    string? display = ctl.GetDisplayName(out var dn) == 0 ? TakeString(dn) : null;
                    // The volume control is the same COM object (QueryInterface through the cast).
                    if (ctl is not ISimpleAudioVolume vol) continue;
                    vol.GetMasterVolume(out float level);
                    vol.GetMute(out bool muted);
                    string? exe = null, procName = null;
                    if (!system && pid != 0) (exe, procName) = ProcessInfo((int)pid);
                    list.Add(new AudioSessionInfo(id, (int)pid, exe, display, procName, system, level, muted, (AudioSessionStateKind)Math.Clamp(state, 0, 2)));
                    Volumes[id] = vol;
                    ctl = null; // kept (as vol) in Volumes: released on the next read
                }
                finally { if (ctl is not null) Release(ctl); }
            }
        }
        finally
        {
            Release(sessions);
            Release(mgr);
            Release(dev);
            Release(en);
        }
        return list;
    }

    static void Release(object? o) { if (o is not null && Marshal.IsComObject(o)) Marshal.ReleaseComObject(o); }

    static string? TakeString(IntPtr p)
    {
        if (p == IntPtr.Zero) return null;
        try { return Marshal.PtrToStringUni(p); }
        finally { Marshal.FreeCoTaskMem(p); }
    }

    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder name, ref int size);

    /// <summary>A process's exe path (works for most elevated processes too, with limited query rights) and name.</summary>
    public static (string? Path, string? Name) ProcessInfo(int pid)
    {
        string? path = null;
        var h = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, pid);
        if (h != IntPtr.Zero)
        {
            try
            {
                var sb = new StringBuilder(1024);
                int size = sb.Capacity;
                if (QueryFullProcessImageName(h, 0, sb, ref size)) path = sb.ToString(0, size);
            }
            finally { CloseHandle(h); }
        }
        string? name = path is null ? null : System.IO.Path.GetFileNameWithoutExtension(path);
        if (name is null) { try { using var p = Process.GetProcessById(pid); name = p.ProcessName; } catch { } }
        return (path, name);
    }

    /// <summary>The exe's own description ("Google Chrome", "Spotify"), cached.</summary>
    static string? Friendly(string? exe)
    {
        if (string.IsNullOrWhiteSpace(exe)) return null;
        lock (Names)
        {
            if (Names.TryGetValue(exe, out var n)) return n;
            try { n = FileVersionInfo.GetVersionInfo(exe).FileDescription?.Trim(); } catch { n = null; }
            if (string.IsNullOrWhiteSpace(n) || n.Length > 40) n = null;
            Names[exe] = n;
            return n;
        }
    }
}
