using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Arctolite.Core.Apps.Input;
using Arctolite.Services;
using Arctolite.UI.Apps.Edges.Input;

namespace Arctolite.UI;

/// <summary>
/// 3.20.2: after the PC woke from sleep, Arctolite could stop getting touches altogether (every window, until it was
/// ended in Task Manager). This watches for exactly that: the touchscreen's own reports (raw input, on its own
/// thread — <see cref="PointerMonitor"/>) of short taps that ended over one of Arctolite's own enabled WPF windows
/// while Arctolite was in front, against the presses those windows really received. Three such taps in a row that
/// no window heard (<see cref="TouchDeafness"/>) and Arctolite logs it and restarts itself (a fresh copy, shown) —
/// a second or two instead of Task Manager. Taps on web pages (their own process), on other apps, on a window that
/// is disabled behind a dialog, swipes and long presses never count.
/// </summary>
internal static class TouchHealth
{
    /// <summary>Longer contacts (swipes, edge swipes Windows keeps for itself, holds) aren't judged.</summary>
    const long MaxTap = 700;

    static readonly TouchDeafness Deafness = new();
    static readonly object User = new();
    static Action? _recover;
    static bool _started;

    public static void Start(Action recover)
    {
        if (_started) return;
        // 3.22.2: nothing to watch on a PC without a touchscreen or pen.
        if (!Apps.Edges.Input.InputNative.HasTouchOrPen) { Log.Note("Touch health: no touchscreen or pen; not watching"); return; }
        _started = true;
        _recover = recover;
        try
        {
            var pm = PointerMonitor.Instance;
            pm.Use(User);
            pm.RawTouchEnded += OnRawTouch;
            Log.Note("Touch health: watching");
        }
        catch (Exception ex) { Log.Note("Touch health: " + ex.Message); }
    }

    static void OnRawTouch(Point? at, long start, long end, bool ownForeground)
    {
        try
        {
            var pm = PointerMonitor.Instance;
            Deafness.Pressed(pm.LastOwnPress);
            if (!ownForeground || at is not { } p || end - start > MaxTap) return;
            if (!OverOwnWpfWindow(p)) return;
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(TouchDeafness.Grace + 50) };
            t.Tick += (_, _) =>
            {
                t.Stop();
                Deafness.Pressed(PointerMonitor.Instance.LastOwnPress);
                if (!Deafness.Judge(start, end, Environment.TickCount64))
                {
                    if (Deafness.Misses > 0) Log.Note($"Touch health: a tap on {Brand.Name} wasn't received ({Deafness.Misses} in a row)");
                    return;
                }
                Log.Note($"Touch health: {TouchDeafness.MissesToRecover} taps in a row on {Brand.Name}'s windows weren't received; restarting {Brand.Name}");
                try { _recover?.Invoke(); } catch (Exception ex) { Log.Error("Touch health restart", ex); }
            };
            t.Start();
        }
        catch (Exception ex) { Log.Note("Touch health: " + ex.Message); }
    }

    /// <summary>The point is over one of this process's WPF windows (not a child window such as a web page), enabled.</summary>
    static bool OverOwnWpfWindow(Point screen)
    {
        var h = WindowFromPoint(new POINT { X = (int)screen.X, Y = (int)screen.Y });
        if (h == IntPtr.Zero) return false;
        GetWindowThreadProcessId(h, out var pid);
        if (pid != (uint)Environment.ProcessId) return false;
        if (HwndSource.FromHwnd(h) is not { RootVisual: not null }) return false; // a hosted child window (not WPF's)
        var root = GetAncestor(h, 2 /* GA_ROOT */);
        return root != IntPtr.Zero && IsWindowEnabled(root) && IsWindowVisible(root);
    }

    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINT p);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
}
