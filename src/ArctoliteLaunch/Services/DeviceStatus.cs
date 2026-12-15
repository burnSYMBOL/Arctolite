using System.Diagnostics;
using System.Runtime.InteropServices;
using Arctolite.Platform;
using Windows.Networking.Connectivity;

namespace Arctolite.Services;

/// <summary>Battery and network details, rotation lock and the touch keyboard — for Arctolite Center.</summary>
public static class DeviceStatus
{
    // ───────── battery ─────────

    public sealed record BatteryInfo(bool Present, int Percent, bool Charging, bool OnAc, bool Saver, int? MinutesLeft);

    public static BatteryInfo GetBattery()
    {
        if (!Native.GetSystemPowerStatus(out var s)) return new(false, 0, false, true, false, null);
        bool present = s.BatteryFlag != 128 && s.BatteryFlag != 255;
        int pct = s.BatteryLifePercent == 255 ? 0 : s.BatteryLifePercent;
        int? left = s.ACLineStatus != 1 && s.BatteryLifeTime > 0 ? s.BatteryLifeTime / 60 : null;
        return new(present, pct, (s.BatteryFlag & 8) != 0, s.ACLineStatus == 1, s.SystemStatusFlag == 1, left);
    }

    public static string Describe(BatteryInfo b)
    {
        if (!b.Present) return "No battery · plugged in";
        string state = b.Charging ? "Charging" : b.OnAc ? "Plugged in" : b.MinutesLeft is { } m ? $"About {Duration(m)} left" : "On battery";
        return b.Saver ? state + " · Battery saver" : state;
    }

    static string Duration(int minutes) => minutes >= 60 ? $"{minutes / 60} h {minutes % 60:00} min" : $"{minutes} min";

    // ───────── network ─────────

    public enum NetKind { None, Wifi, Ethernet, Cellular, Other }
    public sealed record NetInfo(NetKind Kind, string Name, int Bars, bool Internet);

    /// <summary>The connection Windows is using: Wi-Fi network name and signal (0-5 bars), Ethernet, or nothing.</summary>
    public static NetInfo GetNetwork()
    {
        try
        {
            var profile = NetworkInformation.GetInternetConnectionProfile();
            profile ??= NetworkInformation.GetConnectionProfiles().FirstOrDefault(p => p.GetNetworkConnectivityLevel() != NetworkConnectivityLevel.None);
            if (profile is null) return new(NetKind.None, "Not connected", 0, false);
            bool internet = profile.GetNetworkConnectivityLevel() == NetworkConnectivityLevel.InternetAccess;
            int bars = profile.GetSignalBars() ?? 0;
            if (profile.IsWlanConnectionProfile)
            {
                string ssid = "";
                try { ssid = profile.WlanConnectionProfileDetails?.GetConnectedSsid() ?? ""; } catch { }
                return new(NetKind.Wifi, ssid.Length > 0 ? ssid : profile.ProfileName, bars, internet);
            }
            if (profile.IsWwanConnectionProfile) return new(NetKind.Cellular, profile.ProfileName, bars, internet);
            var iana = profile.NetworkAdapter?.IanaInterfaceType ?? 0;
            return new(iana == 6 ? NetKind.Ethernet : NetKind.Other, iana == 6 ? "Ethernet" : profile.ProfileName, 0, internet);
        }
        catch (Exception ex) { Log.Info("Network details: " + ex.Message); return new(NetKind.Other, "Network", 0, true); }
    }

    // ───────── rotation lock (tablets and 2-in-1s) ─────────

    [DllImport("user32.dll")] static extern bool GetAutoRotationState(out int state);
    // SetAutoRotation has no name export, only this ordinal (the same call Windows' own rotation-lock button makes).
    [DllImport("user32.dll", EntryPoint = "#2507")] static extern bool SetAutoRotation(bool enable);

    const int AR_DISABLED = 0x1, AR_NOSENSOR = 0x10, AR_NOT_SUPPORTED = 0x20;

    /// <summary>True = rotation locked, false = auto-rotate, null = no rotation sensor on this PC.</summary>
    public static bool? GetRotationLock()
    {
        try
        {
            if (!GetAutoRotationState(out var s)) return null;
            if ((s & (AR_NOSENSOR | AR_NOT_SUPPORTED)) != 0) return null;
            return (s & AR_DISABLED) != 0;
        }
        catch { return null; }
    }

    /// <summary>Locks or unlocks rotation. False when it didn't take (the caller opens Display settings instead).</summary>
    public static bool SetRotationLock(bool locked)
    {
        if (GetRotationLock() is null) return false;
        try
        {
            SetAutoRotation(!locked);
            return GetRotationLock() == locked;
        }
        catch (Exception ex) { Log.Info("Rotation lock: " + ex.Message); return false; }
    }

    // ───────── touch keyboard ─────────

    [ComImport, Guid("37c994e7-432b-4834-a2f7-dce1f13b834b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ITipInvocation { void Toggle(IntPtr hwnd); }

    [DllImport("user32.dll")] static extern IntPtr GetDesktopWindow();

    /// <summary>Shows or hides the Windows touch keyboard (falls back to the On-Screen Keyboard).</summary>
    public static async Task ToggleTouchKeyboard()
    {
        try
        {
            if (Process.GetProcessesByName("TabTip").Length == 0)
            {
                var tabtip = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFiles), @"microsoft shared\ink\TabTip.exe");
                if (File.Exists(tabtip))
                {
                    Process.Start(new ProcessStartInfo(tabtip) { UseShellExecute = true });
                    await Task.Delay(500);
                }
            }
            var type = Type.GetTypeFromCLSID(new Guid("4ce576fa-83dc-4F88-951c-9d0782b4e376"));
            if (type is not null && Activator.CreateInstance(type) is ITipInvocation tip)
            {
                try { tip.Toggle(GetDesktopWindow()); return; }
                finally { Marshal.ReleaseComObject(tip); }
            }
        }
        catch (Exception ex) { Log.Info("Touch keyboard: " + ex.Message); }
        try { Process.Start(new ProcessStartInfo("osk.exe") { UseShellExecute = true }); }
        catch (Exception ex) { Log.Warn("On-Screen Keyboard: " + ex.Message); }
    }
}
