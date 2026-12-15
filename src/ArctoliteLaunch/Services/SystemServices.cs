using System.Diagnostics;
using System.Management;
using System.Net.NetworkInformation;
using Arctolite.Platform;
using Microsoft.Win32;

namespace Arctolite.Services;

public enum PowerAction { Lock, Sleep, Hibernate, Restart, Shutdown, SignOut }

/// <summary>Lock / sleep / hibernate / restart / shut down / sign out using supported Windows APIs.</summary>
public static class PowerService
{
    public static bool HibernateAvailable => Native.PowerCapabilities().hibernate;

    /// <summary>
    /// 3.20.2: SetSuspendState doesn't return until the PC wakes. Called on the UI thread (inside a tap's Click), it
    /// froze every Arctolite window mid-touch for the whole sleep, and touch could come back dead. It now runs on a
    /// background thread a moment later, so the tap finishes first; a refusal is logged.
    /// </summary>
    static void Suspend(bool hibernate)
    {
        var t = new Thread(() =>
        {
            Thread.Sleep(350);
            try { if (!Native.SetSuspendState(hibernate, false, false)) Log.Note(hibernate ? "Hibernate failed" : "Sleep is not available on this PC (SetSuspendState refused)"); }
            catch (Exception ex) { Log.Note("Sleep: " + ex.Message); }
        }) { IsBackground = true, Name = "Arctolite sleep" };
        t.Start();
    }

    public static string? Run(PowerAction action)
    {
        try
        {
            switch (action)
            {
                case PowerAction.Lock:
                    return Native.LockWorkStation() ? null : "Windows refused to lock.";
                case PowerAction.Sleep:
                    var (_, modernStandby) = Native.PowerCapabilities();
                    if (modernStandby)
                    {
                        // On Modern Standby devices, turning the display off is how Windows enters sleep.
                        Native.PostMessage(Native.HWND_BROADCAST, Native.WM_SYSCOMMAND, new IntPtr(Native.SC_MONITORPOWER), new IntPtr(2));
                        return null;
                    }
                    Suspend(false); // 3.20.2: off the calling (UI) thread, after the tap has finished
                    return null;
                case PowerAction.Hibernate:
                    if (!HibernateAvailable) return "Hibernate is turned off on this PC.";
                    Suspend(true);
                    return null;
                case PowerAction.Restart:
                    Process.Start(new ProcessStartInfo("shutdown.exe", "/r /t 0") { CreateNoWindow = true, UseShellExecute = false });
                    return null;
                case PowerAction.Shutdown:
                    Process.Start(new ProcessStartInfo("shutdown.exe", "/s /t 0") { CreateNoWindow = true, UseShellExecute = false });
                    return null;
                case PowerAction.SignOut:
                    return Native.ExitWindowsEx(0 /*EWX_LOGOFF*/, 0) ? null : "Sign out failed.";
            }
        }
        catch (Exception ex)
        {
            Log.Error("Power action failed", ex);
            return ex.Message;
        }
        return null;
    }
}

/// <summary>Battery, network, Bluetooth, volume and brightness for the status area and control centre.</summary>
public static class SystemStatus
{
    public sealed record Battery(bool Present, int Percent, bool Charging, bool OnAc);

    public static Battery GetBattery()
    {
        if (!Native.GetSystemPowerStatus(out var s)) return new(false, 0, false, true);
        bool present = s.BatteryFlag != 128 && s.BatteryFlag != 255;
        int pct = s.BatteryLifePercent == 255 ? 0 : s.BatteryLifePercent;
        return new(present, pct, (s.BatteryFlag & 8) != 0, s.ACLineStatus == 1);
    }

    public enum NetState { Unknown, Disconnected, Wifi, Ethernet, Other }

    public static NetState GetNetwork()
    {
        try
        {
            var up = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback && n.NetworkInterfaceType != NetworkInterfaceType.Tunnel)
                .Where(n => n.GetIPProperties().GatewayAddresses.Count > 0)
                .ToList();
            if (up.Any(n => n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211)) return NetState.Wifi;
            if (up.Any(n => n.NetworkInterfaceType == NetworkInterfaceType.Ethernet || n.NetworkInterfaceType == NetworkInterfaceType.GigabitEthernet)) return NetState.Ethernet;
            return up.Count > 0 ? NetState.Other : NetState.Disconnected;
        }
        catch { return NetState.Unknown; }
    }

    /// <summary>Bluetooth radio state via Windows.Devices.Radios. Null when the PC has no Bluetooth radio or access is denied.</summary>
    public static async Task<bool?> GetBluetoothAsync()
    {
        try
        {
            var radios = await Windows.Devices.Radios.Radio.GetRadiosAsync();
            var bt = radios.FirstOrDefault(r => r.Kind == Windows.Devices.Radios.RadioKind.Bluetooth);
            return bt is null ? null : bt.State == Windows.Devices.Radios.RadioState.On;
        }
        catch { return null; }
    }

    /// <summary>
    /// Built-in display brightness (0-100) through WMI. Null on external monitors / desktops.
    /// 3.18: "this PC has no WMI brightness" is remembered until the displays change, so desktops don't pay a WMI query
    /// (tens to hundreds of ms) every time a brightness control, gesture or panel asks. The value itself is always read
    /// fresh (hardware keys change it behind our back, and Windows rounds to the panel's levels).
    /// </summary>
    public static int? GetBrightness()
    {
        if (Volatile.Read(ref _noBuiltInBrightness)) return null;
        EnsureBrightnessInvalidation();
        bool found = false, failed = false;
        try
        {
            using var searcher = new ManagementObjectSearcher(new ManagementScope(@"\\.\root\wmi"), new SelectQuery("WmiMonitorBrightness"));
            using var results = searcher.Get();
            foreach (ManagementObject mo in results)
                using (mo) { found = true; return Convert.ToInt32(mo["CurrentBrightness"]); }
        }
        catch (ManagementException ex) when (ex.ErrorCode is ManagementStatus.NotSupported or ManagementStatus.InvalidClass or ManagementStatus.NotFound) { }
        catch { failed = true; } // (a transient WMI failure: don't remember anything)
        if (!found && !failed) Volatile.Write(ref _noBuiltInBrightness, true);
        return null;
    }

    static bool _noBuiltInBrightness, _brightnessInvalidationHooked;

    static void EnsureBrightnessInvalidation()
    {
        if (_brightnessInvalidationHooked) return;
        _brightnessInvalidationHooked = true;
        // A laptop docked with its lid shut, or opened again: look again.
        try { Microsoft.Win32.SystemEvents.DisplaySettingsChanged += (_, _) => Volatile.Write(ref _noBuiltInBrightness, false); }
        catch { _brightnessInvalidationHooked = false; }
    }

    public static bool SetBrightness(int percent)
    {
        try
        {
            using var mclass = new ManagementClass(new ManagementScope(@"\\.\root\wmi"), new ManagementPath("WmiMonitorBrightnessMethods"), null);
            using var instances = mclass.GetInstances();
            foreach (ManagementObject mo in instances)
                using (mo)
                {
                    mo.InvokeMethod("WmiSetBrightness", new object[] { (uint)1, (byte)Math.Clamp(percent, 0, 100) });
                    return true;
                }
        }
        catch (Exception ex) { Log.Warn("Brightness: " + ex.Message); }
        return false;
    }

    /// <summary>Every shade of the Windows accent colour (Windows draws Store icons' squares in a lighter or darker one).</summary>
    public static List<System.Windows.Media.Color> AccentShades()
    {
        var list = new List<System.Windows.Media.Color>();
        if (SystemAccent() is { } a) list.Add(a);
        try
        {
            if (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Accent", "AccentPalette", null) is byte[] p)
                for (int i = 0; i + 3 < p.Length && i < 28; i += 4) list.Add(System.Windows.Media.Color.FromRgb(p[i], p[i + 1], p[i + 2]));
            if (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\DWM", "ColorizationColor", null) is int argb)
            {
                var u = unchecked((uint)argb);
                list.Add(System.Windows.Media.Color.FromRgb((byte)((u >> 16) & 0xFF), (byte)((u >> 8) & 0xFF), (byte)(u & 0xFF)));
            }
        }
        catch { }
        return list;
    }

    public static System.Windows.Media.Color? SystemAccent()
    {
        try
        {
            if (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\DWM", "AccentColor", null) is int abgr)
            {
                var u = unchecked((uint)abgr);
                return System.Windows.Media.Color.FromRgb((byte)(u & 0xFF), (byte)((u >> 8) & 0xFF), (byte)((u >> 16) & 0xFF));
            }
        }
        catch { }
        return null;
    }

    public static string? WindowsWallpaperPath()
    {
        try
        {
            var sb = new System.Text.StringBuilder(520);
            if (Native.SystemParametersInfo(Native.SPI_GETDESKWALLPAPER, sb.Capacity, sb, 0))
            {
                var p = sb.ToString();
                if (File.Exists(p)) return p;
            }
            // Spotlight / slideshow wallpapers are cached here.
            var cached = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\Themes\TranscodedWallpaper");
            if (File.Exists(cached)) return cached;
        }
        catch { }
        return null;
    }
}

/// <summary>Starts Arctolite Launch at sign-in through the per-user Run key (no admin needed).</summary>
public static class StartupService
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string Name = $"{Brand.Id}";

    /// <summary>False for a portable copy (it never starts at sign-in, and an installed copy's entry isn't its own).</summary>
    public static bool IsEnabled()
    {
        if (Storage.IsPortable) return false;
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey);
            return k?.GetValue(Name) is string;
        }
        catch { return false; }
    }

    /// <summary>Adds or removes the startup entry. A portable copy leaves it alone (never adds one, never removes the installed copy's).</summary>
    public static void Set(bool enabled)
    {
        if (Storage.IsPortable) return;
        try
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunKey);
            if (enabled) k.SetValue(Name, $"\"{Storage.ExePath}\" --startup");
            else if (k.GetValue(Name) is not null) k.DeleteValue(Name, false);
        }
        catch (Exception ex) { Log.Error("Could not change startup setting", ex); }
    }
}
