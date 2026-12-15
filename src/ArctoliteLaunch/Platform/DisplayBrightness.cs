using System.Runtime.InteropServices;
using Arctolite.Services;

namespace Arctolite.Platform;

/// <summary>A screen whose brightness Arctolite Launch can change.</summary>
internal sealed class BrightnessTarget
{
    public required string Name { get; init; }
    public bool BuiltIn { get; init; }
    public IntPtr Physical { get; init; }   // DDC/CI handle for external monitors
    public uint Min { get; init; }
    public uint Max { get; init; } = 100;
    public int Percent { get; set; }
}

/// <summary>
/// Brightness for the built-in panel (through Windows, via WMI) and for external monitors that support DDC/CI.
/// Monitor calls are slow (tens of milliseconds each), so everything runs on a background thread, and while a
/// slider moves only the newest value is sent.
/// </summary>
internal sealed class DisplayBrightness : IDisposable
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct PHYSICAL_MONITOR
    {
        public IntPtr hPhysicalMonitor;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szPhysicalMonitorDescription;
    }

    delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdc, ref Native.RECT rect, IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc proc, IntPtr data);
    [DllImport("dxva2.dll", SetLastError = true)] static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, out uint count);
    [DllImport("dxva2.dll", SetLastError = true)] static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, uint count, [Out] PHYSICAL_MONITOR[] monitors);
    [DllImport("dxva2.dll", SetLastError = true)] static extern bool DestroyPhysicalMonitors(uint count, PHYSICAL_MONITOR[] monitors);
    [DllImport("dxva2.dll", SetLastError = true)] static extern bool GetMonitorBrightness(IntPtr monitor, out uint min, out uint current, out uint max);
    [DllImport("dxva2.dll", SetLastError = true)] static extern bool SetMonitorBrightness(IntPtr monitor, uint value);

    readonly List<PHYSICAL_MONITOR[]> _opened = new();
    readonly object _gate = new();
    readonly object _apply = new(); // monitor handles are only used or destroyed under this lock
    readonly Dictionary<BrightnessTarget, int> _pending = new();
    readonly AutoResetEvent _wake = new(false);
    Thread? _worker;
    bool _disposed;

    /// <summary>Finds controllable screens (slow: call off the UI thread). Stops early if the panel already closed.</summary>
    public List<BrightnessTarget> Discover()
    {
        var list = new List<BrightnessTarget>();
        if (SystemStatus.GetBrightness() is { } b) list.Add(new BrightnessTarget { Name = "Built-in display", BuiltIn = true, Percent = b });
        var handles = new List<IntPtr>();
        try { EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr h, IntPtr _, ref Native.RECT _, IntPtr _) => { handles.Add(h); return true; }, IntPtr.Zero); }
        catch (Exception ex) { Log.Warn("Monitors: " + ex.Message); }
        int n = 0;
        foreach (var h in handles)
        {
            // Opening and probing happen under _apply, so Dispose can never close a handle while it's in use,
            // and nothing is opened after Dispose.
            lock (_apply)
            {
                if (_disposed) return list;
                try
                {
                    if (!GetNumberOfPhysicalMonitorsFromHMONITOR(h, out var count) || count == 0) continue;
                    var arr = new PHYSICAL_MONITOR[count];
                    if (!GetPhysicalMonitorsFromHMONITOR(h, count, arr)) continue;
                    lock (_gate) _opened.Add(arr);
                    foreach (var m in arr)
                    {
                        // Built-in panels don't answer DDC/CI, so this only finds external monitors that support it.
                        if (!GetMonitorBrightness(m.hPhysicalMonitor, out var min, out var cur, out var max) || max <= min) continue;
                        n++;
                        var desc = string.IsNullOrWhiteSpace(m.szPhysicalMonitorDescription) || m.szPhysicalMonitorDescription.Contains("Generic", StringComparison.OrdinalIgnoreCase)
                            ? $"Monitor {n}" : m.szPhysicalMonitorDescription;
                        cur = Math.Clamp(cur, min, max);
                        list.Add(new BrightnessTarget
                        {
                            Name = desc, Physical = m.hPhysicalMonitor, Min = min, Max = max,
                            Percent = (int)Math.Round((cur - min) * 100.0 / (max - min)),
                        });
                    }
                }
                catch (Exception ex) { Log.Warn("Monitor brightness: " + ex.Message); }
            }
        }
        return list;
    }

    /// <summary>Queues a brightness change; only the latest value per screen is applied.</summary>
    public void Set(BrightnessTarget t, int percent)
    {
        t.Percent = Math.Clamp(percent, 0, 100);
        lock (_gate)
        {
            if (_disposed) return;
            _pending[t] = t.Percent;
            if (_worker is null)
            {
                _worker = new Thread(Work) { IsBackground = true, Name = $"{Brand.Name} brightness" };
                _worker.Start();
            }
        }
        _wake.Set();
    }

    void Work()
    {
        while (true)
        {
            _wake.WaitOne();
            while (true)
            {
                KeyValuePair<BrightnessTarget, int>[] batch;
                lock (_gate)
                {
                    if (_disposed) return;
                    batch = _pending.ToArray();
                    _pending.Clear();
                }
                if (batch.Length == 0) break;
                lock (_apply)
                foreach (var (t, p) in batch)
                {
                    if (_disposed) return;
                    try
                    {
                        if (t.BuiltIn) SystemStatus.SetBrightness(p);
                        else SetMonitorBrightness(t.Physical, (uint)Math.Round(t.Min + (t.Max - t.Min) * p / 100.0));
                    }
                    catch (Exception ex) { Log.Warn("Set brightness: " + ex.Message); }
                }
            }
        }
    }

    /// <summary>
    /// Closes monitor handles without blocking the UI: the flag stops new work immediately, and the handles are
    /// destroyed in the background once any in-flight monitor call has finished.
    /// </summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
        }
        _wake.Set();
        Task.Run(() =>
        {
            lock (_apply)
            {
                List<PHYSICAL_MONITOR[]> all;
                lock (_gate) { all = _opened.ToList(); _opened.Clear(); }
                foreach (var arr in all) { try { DestroyPhysicalMonitors((uint)arr.Length, arr); } catch { } }
            }
        });
    }
}
