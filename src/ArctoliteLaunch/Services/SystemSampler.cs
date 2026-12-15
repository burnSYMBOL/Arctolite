using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using Arctolite.Core.Rainmeter;

namespace Arctolite.Services;

/// <summary>
/// CPU, memory, drives, network and GPU readings for the System Monitor and Rainmeter widgets. Sampling happens on a
/// background timer (never the UI thread) and only while something on screen keeps asking: each widget calls
/// <see cref="Touch"/> as it ticks, and the sampler stops by itself a few seconds after the last one.
/// </summary>
public static class SystemSampler
{
    public sealed record DriveSample(string Name, string Label, double Total, double Free);

    /// <summary>One set of readings. Rates are per second; GPU is null when Windows doesn't report it.</summary>
    public sealed record Snapshot(double Cpu, double MemTotal, double MemAvail, double CommitTotal, double CommitAvail,
        IReadOnlyList<DriveSample> Drives, double NetIn, double NetOut, double? Gpu, DateTime At)
    {
        public double MemUsedPercent => MemTotal <= 0 ? 0 : 100 * (MemTotal - MemAvail) / MemTotal;
    }

    [StructLayout(LayoutKind.Sequential)] struct FILETIME { public uint Low, High; public ulong Value => (ulong)High << 32 | Low; }
    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out FILETIME idle, out FILETIME kernel, out FILETIME user);
    [StructLayout(LayoutKind.Sequential)]
    struct MEMORYSTATUSEX { public uint Length, Load; public ulong TotalPhys, AvailPhys, TotalPage, AvailPage, TotalVirtual, AvailVirtual, AvailExtended; }
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);

    static readonly object Lock = new();
    static Timer? _timer;
    static long _lastTouch;
    static Snapshot _current = new(0, 0, 0, 0, 0, Array.Empty<DriveSample>(), 0, 0, null, DateTime.MinValue);
    static readonly Queue<double> _cpuHistory = new();
    static ulong _idle, _total;
    static long _netIn, _netOut, _netAt;
    static IReadOnlyList<DriveSample> _drives = Array.Empty<DriveSample>();
    static long _drivesAt;
    // GPU: the "GPU Engine" counters of 3D engines, summed (the instance list is re-read every 20 s).
    static List<PerformanceCounter>? _gpu;
    static long _gpuAt;
    static bool _gpuBroken;

    public const int HistoryLength = 60;

    /// <summary>The latest readings (starts sampling if it wasn't running).</summary>
    public static Snapshot Current { get { Touch(); lock (Lock) return _current; } }

    /// <summary>CPU use over the last minute or so, oldest first (one reading per sample).</summary>
    public static double[] CpuHistory { get { lock (Lock) return _cpuHistory.ToArray(); } }

    /// <summary>Keeps sampling going (every 1.5 s) for a few more seconds.</summary>
    public static void Touch()
    {
        Interlocked.Exchange(ref _lastTouch, Environment.TickCount64);
        lock (Lock)
        {
            if (_timer is not null) return;
            _timer = new Timer(_ => Sample(), null, 0, 1500);
        }
    }

    static int _busy;

    static void Sample()
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) return; // the last sample is still running (GPU counters can be slow)
        try { SampleOnce(); }
        finally { Interlocked.Exchange(ref _busy, 0); }
    }

    static void SampleOnce()
    {
        if (Environment.TickCount64 - Interlocked.Read(ref _lastTouch) > 6000)
        {
            lock (Lock) { _timer?.Dispose(); _timer = null; }
            return;
        }
        try
        {
            double cpu = _current.Cpu;
            if (GetSystemTimes(out var idle, out var kernel, out var user))
            {
                ulong total = kernel.Value + user.Value;
                if (_total != 0 && total > _total) cpu = Math.Clamp(100.0 * (1 - (double)(idle.Value - _idle) / (total - _total)), 0, 100);
                _idle = idle.Value; _total = total;
            }
            var m = new MEMORYSTATUSEX { Length = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
            GlobalMemoryStatusEx(ref m);
            var (netIn, netOut) = Network();
            var drives = Drives();
            var gpu = Gpu();
            lock (Lock)
            {
                _current = new Snapshot(cpu, m.TotalPhys, m.AvailPhys, m.TotalPage, m.AvailPage, drives, netIn, netOut, gpu, DateTime.Now);
                _cpuHistory.Enqueue(cpu);
                while (_cpuHistory.Count > HistoryLength) _cpuHistory.Dequeue();
            }
        }
        catch (Exception ex) { Log.Info("System sampler: " + ex.Message); }
    }

    static (double, double) Network()
    {
        long rx = 0, tx = 0;
        try
        {
            foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (n.OperationalStatus != OperationalStatus.Up || n.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                var st = n.GetIPStatistics();
                rx += st.BytesReceived; tx += st.BytesSent;
            }
        }
        catch { return (_current.NetIn, _current.NetOut); }
        long now = Environment.TickCount64;
        double secs = (now - _netAt) / 1000.0;
        (double, double) rate = _netAt == 0 || secs <= 0 ? (0, 0) : (Math.Max(0, (rx - _netIn) / secs), Math.Max(0, (tx - _netOut) / secs));
        _netIn = rx; _netOut = tx; _netAt = now;
        return rate;
    }

    static IReadOnlyList<DriveSample> Drives()
    {
        long now = Environment.TickCount64;
        if (_drivesAt != 0 && now - _drivesAt < 10_000) return _drives;
        _drivesAt = now;
        var list = new List<DriveSample>();
        try
        {
            foreach (var d in DriveInfo.GetDrives())
            {
                try
                {
                    if (d.DriveType != DriveType.Fixed || !d.IsReady) continue;
                    list.Add(new DriveSample(d.Name.TrimEnd('\\'), string.IsNullOrWhiteSpace(d.VolumeLabel) ? "Local Disk" : d.VolumeLabel, d.TotalSize, d.AvailableFreeSpace));
                }
                catch { }
            }
        }
        catch { }
        return _drives = list;
    }

    static double? Gpu()
    {
        if (_gpuBroken) return null;
        try
        {
            long now = Environment.TickCount64;
            if (_gpu is null || now - _gpuAt > 20_000)
            {
                _gpuAt = now;
                if (_gpu is not null) foreach (var c in _gpu) c.Dispose();
                var cat = new PerformanceCounterCategory("GPU Engine");
                _gpu = cat.GetInstanceNames().Where(n => n.EndsWith("engtype_3D", StringComparison.OrdinalIgnoreCase))
                    .Take(200).Select(n => new PerformanceCounter("GPU Engine", "Utilization Percentage", n, readOnly: true)).ToList();
                foreach (var c in _gpu) { try { c.NextValue(); } catch { } } // the first reading is always 0
                return _current.Gpu;
            }
            double sum = 0;
            foreach (var c in _gpu) { try { sum += c.NextValue(); } catch { } }
            return Math.Clamp(sum, 0, 100);
        }
        catch (Exception ex)
        {
            // No such counters (older Windows, some virtual machines): stop trying.
            Log.Info("GPU counters unavailable: " + ex.Message);
            _gpuBroken = true;
            return null;
        }
    }

    /// <summary>"1.2 MB/s"</summary>
    public static string Rate(double bytesPerSecond) => Bytes(bytesPerSecond) + "/s";

    public static string Bytes(double b)
    {
        string[] u = { "B", "KB", "MB", "GB", "TB" };
        int i = 0;
        while (b >= 1000 && i < u.Length - 1) { b /= 1024; i++; }
        return (i == 0 ? b.ToString("0") : b < 10 ? b.ToString("0.0") : b.ToString("0")) + " " + u[i];
    }

    /// <summary>The same readings for Rainmeter skins.</summary>
    public sealed class SkinHost : ISkinHost
    {
        Snapshot S => Current;
        public DateTime Now => DateTime.Now;
        public double CpuPercent => S.Cpu;
        public (double Total, double Available) PhysicalMemory => (S.MemTotal, S.MemAvail);
        public (double Total, double Available) CommitMemory => (S.CommitTotal, S.CommitAvail);
        public (double Total, double Free)? Disk(string drive)
        {
            var d = S.Drives.FirstOrDefault(x => x.Name.Equals(drive.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase));
            return d is null ? null : (d.Total, d.Free);
        }
        public TimeSpan Uptime => TimeSpan.FromMilliseconds(Environment.TickCount64);
        public double NetIn => S.NetIn;
        public double NetOut => S.NetOut;
    }
}
