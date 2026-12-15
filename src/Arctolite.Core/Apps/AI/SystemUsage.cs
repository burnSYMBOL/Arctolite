using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Arctolite.Core.Apps.AI;

/// <summary>Processor and memory facts for thread counts and the resource monitor (Windows APIs, macOS/Linux best effort).</summary>
public static class SystemUsage
{
    /// <summary>Physical processor cores (not hyper-threads).</summary>
    public static int PhysicalCores()
    {
        try
        {
            if (OperatingSystem.IsWindows() && WindowsCores() is int w and > 0) return w;
            if (OperatingSystem.IsMacOS() && SysctlInt("hw.physicalcpu") is int m and > 0) return m;
            if (OperatingSystem.IsLinux() && LinuxCores() is int l and > 0) return l;
        }
        catch (Exception) { }
        // Unknown: x86 processors usually run two threads per core, ARM ones one.
        int logical = Environment.ProcessorCount;
        return RuntimeInformation.ProcessArchitecture is Architecture.X64 or Architecture.X86 && logical >= 4 ? logical / 2 : logical;
    }

    /// <summary>(free, total) physical memory in bytes.</summary>
    public static (long Free, long Total) Memory()
    {
        long total = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        try
        {
            if (OperatingSystem.IsWindows())
            {
                var s = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
                if (GlobalMemoryStatusEx(ref s)) return ((long)s.ullAvailPhys, (long)s.ullTotalPhys);
            }
            else if (OperatingSystem.IsLinux())
            {
                long avail = -1, tot = -1;
                foreach (var line in File.ReadLines("/proc/meminfo"))
                {
                    if (line.StartsWith("MemAvailable:")) avail = ParseKb(line);
                    else if (line.StartsWith("MemTotal:")) tot = ParseKb(line);
                }
                if (avail >= 0 && tot > 0) return (avail, tot);
            }
            else if (OperatingSystem.IsMacOS())
            {
                if (SysctlLong("hw.memsize") is long mem and > 0) total = mem;
                if (MacFreeBytes() is long free) return (free, total);
            }
        }
        catch (Exception) { }
        return (Math.Max(0, total - Environment.WorkingSet), total);
    }

    /// <summary>Whether battery saver applies: Always, or Auto while running on battery.</summary>
    public static bool BatterySaverOn(BatteryMode mode, bool onBattery) => mode == BatteryMode.Always || (mode == BatteryMode.Auto && onBattery);

    static bool _onBattery;
    static long _batteryCheckedAt;

    /// <summary>Whether the PC runs on battery right now (cached for 60 s; false when it can't tell, e.g. a desktop).</summary>
    public static bool OnBattery()
    {
        long now = Environment.TickCount64;
        if (_batteryCheckedAt != 0 && now - _batteryCheckedAt < 60_000) return _onBattery;
        bool result = false;
        try
        {
            if (OperatingSystem.IsWindows())
                result = GetSystemPowerStatus(out var ps) && ps.ACLineStatus == 0;
            else if (OperatingSystem.IsMacOS())
                result = ParsePmset(RunQuick("/usr/bin/pmset", "-g batt"));
            else if (OperatingSystem.IsLinux())
            {
                var supplies = Directory.Exists("/sys/class/power_supply") ? Directory.GetDirectories("/sys/class/power_supply") : Array.Empty<string>();
                var mains = supplies.Where(d => File.Exists(Path.Combine(d, "type")) && File.ReadAllText(Path.Combine(d, "type")).Trim() == "Mains").ToList();
                bool hasBattery = supplies.Any(d => File.Exists(Path.Combine(d, "type")) && File.ReadAllText(Path.Combine(d, "type")).Trim() == "Battery");
                result = hasBattery && mains.Count > 0 && mains.All(d => File.Exists(Path.Combine(d, "online")) && File.ReadAllText(Path.Combine(d, "online")).Trim() == "0");
            }
        }
        catch (Exception) { result = false; }
        _onBattery = result;
        _batteryCheckedAt = now == 0 ? 1 : now;
        return result;
    }

    /// <summary>macOS "pmset -g batt": "Now drawing from 'Battery Power'" vs "'AC Power'".</summary>
    public static bool ParsePmset(string? output) => output is not null && output.Contains("'Battery Power'", StringComparison.Ordinal);

    static string? RunQuick(string exe, string args)
    {
        if (!File.Exists(exe)) return null;
        using var p = Process.Start(new ProcessStartInfo(exe, args) { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true });
        if (p is null) return null;
        var text = p.StandardOutput.ReadToEnd();
        if (!p.WaitForExit(2000)) { try { p.Kill(); } catch (Exception) { } }
        return text;
    }

    static long ParseKb(string line) => long.TryParse(new string(line.Where(char.IsDigit).ToArray()), out var kb) ? kb * 1024 : -1;

    /// <summary>Samples a process's CPU use between calls (percent of the whole machine).</summary>
    public sealed class CpuSampler
    {
        TimeSpan _lastCpu;
        long _lastTicks;
        int _lastPid;

        public double Sample(Process? p)
        {
            lock (this) return SampleLocked(p);
        }

        double SampleLocked(Process? p)
        {
            if (p is null) { _lastPid = 0; return 0; }
            try
            {
                p.Refresh();
                if (p.HasExited) return 0;
                var cpu = p.TotalProcessorTime;
                long now = Stopwatch.GetTimestamp();
                double result = 0;
                if (_lastPid == p.Id && _lastTicks != 0)
                {
                    double wall = Stopwatch.GetElapsedTime(_lastTicks, now).TotalSeconds;
                    if (wall > 0.05) result = Math.Clamp((cpu - _lastCpu).TotalSeconds / wall / Environment.ProcessorCount * 100, 0, 100);
                    else return _lastResult;
                }
                _lastPid = p.Id; _lastCpu = cpu; _lastTicks = now; _lastResult = result;
                return result;
            }
            catch (Exception) { return 0; }
        }
        double _lastResult;
    }

    // ---------------------------------------------------------------- Windows

    [StructLayout(LayoutKind.Sequential)]
    struct MEMORYSTATUSEX
    {
        public uint dwLength, dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag;
        public int BatteryLifeTime, BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS status);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetLogicalProcessorInformationEx(int relationship, IntPtr buffer, ref uint length);

    /// <summary>Counts RelationProcessorCore records (one per physical core).</summary>
    static int? WindowsCores()
    {
        uint len = 0;
        GetLogicalProcessorInformationEx(0, IntPtr.Zero, ref len);
        if (len == 0) return null;
        var buf = Marshal.AllocHGlobal((int)len);
        try
        {
            if (!GetLogicalProcessorInformationEx(0, buf, ref len)) return null;
            int cores = 0;
            long offset = 0;
            while (offset < len)
            {
                // SYSTEM_LOGICAL_PROCESSOR_INFORMATION_EX: Relationship (int), Size (uint), …
                int rel = Marshal.ReadInt32(buf, (int)offset);
                int size = Marshal.ReadInt32(buf, (int)offset + 4);
                if (size <= 0) break;
                if (rel == 0) cores++;
                offset += size;
            }
            return cores;
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    // ---------------------------------------------------------------- Linux

    static int? LinuxCores()
    {
        var ids = new HashSet<string>();
        string phys = "", core = "";
        foreach (var line in File.ReadLines("/proc/cpuinfo"))
        {
            if (line.StartsWith("physical id")) phys = line[(line.IndexOf(':') + 1)..].Trim();
            else if (line.StartsWith("core id")) core = line[(line.IndexOf(':') + 1)..].Trim();
            else if (line.Length == 0 && core.Length > 0) { ids.Add(phys + "/" + core); core = ""; }
        }
        if (core.Length > 0) ids.Add(phys + "/" + core);
        return ids.Count > 0 ? ids.Count : null;
    }

    // ---------------------------------------------------------------- macOS

    [DllImport("libc", EntryPoint = "sysctlbyname")]
    static extern int sysctlbyname(string name, IntPtr oldp, ref IntPtr oldlenp, IntPtr newp, IntPtr newlen);

    static long? SysctlLong(string name)
    {
        IntPtr len = 8;
        var buf = Marshal.AllocHGlobal(8);
        try
        {
            Marshal.WriteInt64(buf, 0);
            if (sysctlbyname(name, buf, ref len, IntPtr.Zero, IntPtr.Zero) != 0) return null;
            return len == 4 ? Marshal.ReadInt32(buf) : Marshal.ReadInt64(buf);
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    static int? SysctlInt(string name) => SysctlLong(name) is long v ? (int)v : null;

    [DllImport("libSystem.dylib")] static extern uint mach_host_self();
    [DllImport("libSystem.dylib")] static extern int host_statistics64(uint host, int flavor, int[] info, ref uint count);

    /// <summary>Free + inactive + speculative pages (what Activity Monitor treats as available, roughly).</summary>
    static long? MacFreeBytes()
    {
        var info = new int[38];
        uint count = 38;
        if (host_statistics64(mach_host_self(), 4 /* HOST_VM_INFO64 */, info, ref count) != 0) return null;
        long page = SysctlLong("hw.pagesize") ?? Environment.SystemPageSize;
        long free = (uint)info[0], inactive = (uint)info[2], speculative = (uint)info[23];
        return (free + inactive + speculative) * page;
    }
}
