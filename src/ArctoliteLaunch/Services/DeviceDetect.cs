using System.Runtime.InteropServices;
using System.Windows.Media;
using Arctolite.Core.Settings;

namespace Arctolite.Services;

/// <summary>
/// 3.18: measures what decides the device class (Core <see cref="DeviceClassRules"/>): WPF's render tier and software
/// rendering, installed memory and logical processors. Cheap (no WMI, no disk): run once on the UI thread at start-up,
/// after the Application exists. Never throws; unknown values count as Standard.
/// </summary>
public static class DeviceDetect
{
    [StructLayout(LayoutKind.Sequential)]
    struct MEMORYSTATUSEX { public uint Length, Load; public ulong TotalPhys, AvailPhys, TotalPage, AvailPage, TotalVirtual, AvailVirtual, AvailExtended; }
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetPhysicallyInstalledSystemMemory(out ulong kilobytes);

    public static DeviceFacts? Measure()
    {
        try
        {
            int tier = -1;
            bool software = false;
            try
            {
                tier = RenderCapability.Tier >> 16;
                software = System.Windows.Media.RenderOptions.ProcessRenderMode == System.Windows.Interop.RenderMode.SoftwareOnly;
            }
            catch { }
            ulong installed = 0, total = 0;
            try { if (GetPhysicallyInstalledSystemMemory(out var kb)) installed = kb * 1024; } catch { }
            try
            {
                var m = new MEMORYSTATUSEX { Length = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
                if (GlobalMemoryStatusEx(ref m)) total = m.TotalPhys;
            }
            catch { }
            return new DeviceFacts(tier, software, installed, total, Environment.ProcessorCount);
        }
        catch (Exception ex) { Log.Warn("Device class: " + ex.Message); return null; }
    }

    /// <summary>Measures, applies the saved override and logs the class once.</summary>
    public static void Apply(DeviceClassSetting setting)
    {
        var facts = Measure();
        DeviceProfile.Set(facts, setting);
        Log.Note(facts is { } f ? DeviceClassRules.Describe(f, setting) : $"Device class: {DeviceProfile.Current} (couldn't measure this PC)");
    }
}
