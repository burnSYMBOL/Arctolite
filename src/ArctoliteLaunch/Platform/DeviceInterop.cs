using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Arctolite.Platform;

#region Core Audio

[ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
internal class MMDeviceEnumeratorCom { }

[ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDeviceEnumerator
{
    [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
    [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice endpoint);
    [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
    /// <summary>Takes an IMMNotificationClient pointer (see AudioSessions.Events.cs).</summary>
    [PreserveSig] int RegisterEndpointNotificationCallback(IntPtr client);
    [PreserveSig] int UnregisterEndpointNotificationCallback(IntPtr client);
}

[ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDevice
{
    [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
    [PreserveSig] int OpenPropertyStore(int access, out IAudioPropertyStore store);
    [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    [PreserveSig] int GetState(out int state);
}

[ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDeviceCollection
{
    [PreserveSig] int GetCount(out uint count);
    [PreserveSig] int Item(uint index, out IMMDevice device);
}

[ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioPropertyStore
{
    [PreserveSig] int GetCount(out uint count);
    [PreserveSig] int GetAt(uint index, out PROPERTYKEY key);
    [PreserveSig] int GetValue(ref PROPERTYKEY key, out AudioPropVariant value);
    [PreserveSig] int SetValue(ref PROPERTYKEY key, ref AudioPropVariant value);
    [PreserveSig] int Commit();
}

[StructLayout(LayoutKind.Sequential)]
internal struct AudioPropVariant { public ushort vt; public ushort r1, r2, r3; public IntPtr p; public IntPtr p2; }

/// <summary>
/// Windows' (undocumented but long-stable) default-device switcher, the same one sound-switching tools use
/// (EarTrumpet, SoundSwitch, AudioDeviceCmdlets). Windows has no public API to change the default playback device;
/// this private COM interface is what the Sound control panel itself calls.
/// <list type="bullet">
/// <item>Class: CPolicyConfigClient {870af99c-171d-4f9e-af0d-e63df40c2bc9}; interface IPolicyConfig
/// {f8679f50-850a-41cf-9c72-430f290290c8} (the Windows 7+ variant; Vista's IPolicyConfigVista has another IID).</item>
/// <item>Vtable after IUnknown: GetMixFormat, GetDeviceFormat, ResetDeviceFormat, SetDeviceFormat, GetProcessingPeriod,
/// SetProcessingPeriod, GetShareMode, SetShareMode, GetPropertyValue, SetPropertyValue, SetDefaultEndpoint,
/// SetEndpointVisibility. Only <see cref="SetDefaultEndpoint"/> is called (once per role: eConsole, eMultimedia,
/// eCommunications); the others only keep the slots in order.</item>
/// <item>Device ids are IMMDevice.GetId strings ("{0.0.0.00000000}.{guid}") from <see cref="AudioOutputs.List"/>.</item>
/// <item>Risk: being private, a future Windows could change it. Every call is wrapped; a failure opens Sound settings.</item>
/// </list>
/// </summary>
[ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IPolicyConfig
{
    [PreserveSig] int GetMixFormat(IntPtr a, IntPtr b);
    [PreserveSig] int GetDeviceFormat(IntPtr a, int b, IntPtr c);
    [PreserveSig] int ResetDeviceFormat(IntPtr a);
    [PreserveSig] int SetDeviceFormat(IntPtr a, IntPtr b, IntPtr c);
    [PreserveSig] int GetProcessingPeriod(IntPtr a, int b, IntPtr c, IntPtr d);
    [PreserveSig] int SetProcessingPeriod(IntPtr a, IntPtr b);
    [PreserveSig] int GetShareMode(IntPtr a, IntPtr b);
    [PreserveSig] int SetShareMode(IntPtr a, IntPtr b);
    [PreserveSig] int GetPropertyValue(IntPtr a, IntPtr b, IntPtr c);
    [PreserveSig] int SetPropertyValue(IntPtr a, IntPtr b, IntPtr c);
    [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string deviceId, int role);
    [PreserveSig] int SetEndpointVisibility(IntPtr a, int b);
}

[ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")]
internal class CPolicyConfigClient { }

/// <summary>A playback device (speakers, headphones, Bluetooth speaker, monitor audio…).</summary>
internal sealed record AudioOutput(string Id, string Name, bool IsDefault, AudioOutputKind Kind);
internal enum AudioOutputKind { Speakers, Headphones, Bluetooth, Display, Other }

/// <summary>Lists playback devices and switches the default one (for all of Windows: apps follow the change).</summary>
internal static class AudioOutputs
{
    static readonly PROPERTYKEY FriendlyName = new("a45c254e-df1c-4efd-8020-67d146a850e0", 14);
    static readonly PROPERTYKEY FormFactor = new("1da5d803-d492-4edd-8c23-e0c0ffee7f0e", 0);
    static readonly PROPERTYKEY EnumeratorName = new("a45c254e-df1c-4efd-8020-67d146a850e0", 24);
    [DllImport("ole32.dll")] static extern int PropVariantClear(ref AudioPropVariant pv);

    public static List<AudioOutput> List()
    {
        var list = new List<AudioOutput>();
        IMMDeviceEnumerator? en = null;
        IMMDeviceCollection? col = null;
        try
        {
            en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
            string? defaultId = null;
            if (en.GetDefaultAudioEndpoint(0 /*eRender*/, 1 /*eMultimedia: same device the volume slider controls*/, out var def) == 0 && def is not null)
            {
                def.GetId(out defaultId);
                Marshal.ReleaseComObject(def);
            }
            if (en.EnumAudioEndpoints(0 /*eRender*/, 1 /*DEVICE_STATE_ACTIVE*/, out var colPtr) != 0 || colPtr == IntPtr.Zero) return list;
            try { col = (IMMDeviceCollection)Marshal.GetObjectForIUnknown(colPtr); }
            finally { Marshal.Release(colPtr); }
            col.GetCount(out var n);
            for (uint i = 0; i < n; i++)
            {
                if (col.Item(i, out var dev) != 0 || dev is null) continue;
                try
                {
                    if (dev.GetId(out var id) != 0 || string.IsNullOrEmpty(id)) continue;
                    string name = id;
                    int form = -1;
                    string enumerator = "";
                    if (dev.OpenPropertyStore(0 /*STGM_READ*/, out var store) == 0 && store is not null)
                    {
                        try
                        {
                            name = ReadString(store, FriendlyName) ?? id;
                            enumerator = ReadString(store, EnumeratorName) ?? "";
                            form = ReadUInt(store, FormFactor) ?? -1;
                        }
                        finally { Marshal.ReleaseComObject(store); }
                    }
                    var kind = enumerator.Contains("BTH", StringComparison.OrdinalIgnoreCase) || name.Contains("Bluetooth", StringComparison.OrdinalIgnoreCase) ? AudioOutputKind.Bluetooth
                        : form is 3 or 5 /*Headphones, Headset*/ ? AudioOutputKind.Headphones
                        : form == 9 /*DigitalAudioDisplayDevice*/ || name.Contains("HDMI", StringComparison.OrdinalIgnoreCase) ? AudioOutputKind.Display
                        : form is 1 /*Speakers*/ ? AudioOutputKind.Speakers : AudioOutputKind.Other;
                    list.Add(new AudioOutput(id, name, string.Equals(id, defaultId, StringComparison.OrdinalIgnoreCase), kind));
                }
                finally { Marshal.ReleaseComObject(dev); }
            }
        }
        catch (Exception ex) { Services.Log.Warn("Audio devices: " + ex.Message); }
        finally
        {
            if (col is not null) Marshal.ReleaseComObject(col);
            if (en is not null) Marshal.ReleaseComObject(en);
        }
        return list.OrderByDescending(d => d.IsDefault).ThenBy(d => d.Name).ToList();
    }

    static string? ReadString(IAudioPropertyStore store, PROPERTYKEY key)
    {
        if (store.GetValue(ref key, out var pv) != 0) return null;
        try { return pv.vt == 31 /*VT_LPWSTR*/ && pv.p != IntPtr.Zero ? Marshal.PtrToStringUni(pv.p) : null; }
        finally { PropVariantClear(ref pv); }
    }

    static int? ReadUInt(IAudioPropertyStore store, PROPERTYKEY key)
    {
        if (store.GetValue(ref key, out var pv) != 0) return null;
        try { return pv.vt == 19 /*VT_UI4*/ ? (int)(pv.p.ToInt64() & 0xFFFFFFFF) : null; }
        finally { PropVariantClear(ref pv); }
    }

    /// <summary>Makes a device the default for music, games, and calls.</summary>
    public static bool SetDefault(string id)
    {
        object? obj = null;
        try
        {
            obj = new CPolicyConfigClient();
            var pc = (IPolicyConfig)obj;
            bool ok = true;
            for (int role = 0; role < 3; role++) ok &= pc.SetDefaultEndpoint(id, role) == 0; // console, multimedia, communications
            return ok;
        }
        catch (Exception ex) { Services.Log.Warn("Switch audio device: " + ex.Message); return false; }
        finally { if (obj is not null) Marshal.ReleaseComObject(obj); }
    }
}

[ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioEndpointVolume
{
    [PreserveSig] int RegisterControlChangeNotify(IntPtr notify);
    [PreserveSig] int UnregisterControlChangeNotify(IntPtr notify);
    [PreserveSig] int GetChannelCount(out uint count);
    [PreserveSig] int SetMasterVolumeLevel(float levelDb, IntPtr ctx);
    [PreserveSig] int SetMasterVolumeLevelScalar(float level, IntPtr ctx);
    [PreserveSig] int GetMasterVolumeLevel(out float levelDb);
    [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
    [PreserveSig] int SetChannelVolumeLevel(uint channel, float levelDb, IntPtr ctx);
    [PreserveSig] int SetChannelVolumeLevelScalar(uint channel, float level, IntPtr ctx);
    [PreserveSig] int GetChannelVolumeLevel(uint channel, out float levelDb);
    [PreserveSig] int GetChannelVolumeLevelScalar(uint channel, out float level);
    [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, IntPtr ctx);
    [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
}

/// <summary>Master volume of the default playback device.</summary>
internal static class SystemVolume
{
    static IAudioEndpointVolume? Endpoint()
    {
        try
        {
            var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
            if (en.GetDefaultAudioEndpoint(0 /*eRender*/, 1 /*eMultimedia*/, out var dev) != 0 || dev is null) return null;
            var iid = typeof(IAudioEndpointVolume).GUID;
            if (dev.Activate(ref iid, 23 /*CLSCTX_ALL*/, IntPtr.Zero, out var o) != 0) return null;
            return o as IAudioEndpointVolume;
        }
        catch { return null; }
    }

    /// <summary>0..1, or null when no playback device is available.</summary>
    public static (float level, bool muted)? Get()
    {
        var ep = Endpoint();
        if (ep is null) return null;
        try
        {
            if (ep.GetMasterVolumeLevelScalar(out var v) != 0) return null;
            ep.GetMute(out var m);
            return (v, m);
        }
        finally { Marshal.ReleaseComObject(ep); }
    }

    public static bool Set(float level)
    {
        var ep = Endpoint();
        if (ep is null) return false;
        try
        {
            ep.SetMute(false, IntPtr.Zero);
            return ep.SetMasterVolumeLevelScalar(Math.Clamp(level, 0f, 1f), IntPtr.Zero) == 0;
        }
        finally { Marshal.ReleaseComObject(ep); }
    }

    public static bool SetMute(bool mute)
    {
        var ep = Endpoint();
        if (ep is null) return false;
        try { return ep.SetMute(mute, IntPtr.Zero) == 0; }
        finally { Marshal.ReleaseComObject(ep); }
    }
}

#endregion

#region Touch keyboard

[ComImport, Guid("4ce576fa-83dc-4F88-951c-9d0782b4e376")]
internal class UIHostNoLaunch { }

[ComImport, Guid("37c994e7-432b-4834-a2f7-dce1f13b834b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ITipInvocation
{
    void Toggle(IntPtr hwnd);
}

/// <summary>Shows/hides the Windows touch keyboard on request (the search bar's keyboard button).</summary>
internal static class TouchKeyboard
{
    public static void Toggle(IntPtr hwnd)
    {
        try
        {
            var tip = (ITipInvocation)new UIHostNoLaunch();
            tip.Toggle(hwnd);
            Marshal.ReleaseComObject(tip);
        }
        catch
        {
            // The keyboard host isn't running yet: start it (shows the keyboard on most builds).
            try
            {
                var tabtip = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFiles), @"microsoft shared\ink\TabTip.exe");
                if (File.Exists(tabtip)) Process.Start(new ProcessStartInfo(tabtip) { UseShellExecute = true });
            }
            catch { }
        }
    }
}

#endregion
