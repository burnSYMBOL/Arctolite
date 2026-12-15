using System.Runtime.InteropServices;
using Arctolite.Platform;

namespace Arctolite.Services;

/// <summary>
/// "Scroll at the top edge": with the pointer pushed against the very top of any screen, scrolling (mouse wheel
/// or two fingers on the touchpad) opens Arctolite Center — over any app.
///
/// This needs a low-level mouse hook, so it's built to be invisible: it runs on its own thread (it can never stall
/// the mouse even if the UI is busy), it only looks at wheel messages, and any wheel input away from the top edge
/// passes straight through untouched. Nothing is recorded.
/// </summary>
public sealed class TopEdgeScroll : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    struct MSLLHOOKSTRUCT { public Native.POINT pt; public uint mouseData, flags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Sequential)]
    struct MONITORINFO { public int cbSize; public Native.RECT rcMonitor, rcWork; public uint dwFlags; }
    [StructLayout(LayoutKind.Sequential)]
    struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public Native.POINT pt; }

    delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int idHook, HookProc proc, IntPtr hMod, uint threadId);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] static extern int GetMessage(out MSG msg, IntPtr hwnd, uint min, uint max);
    [DllImport("user32.dll")] static extern bool PostThreadMessage(uint threadId, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string? name);

    const int WH_MOUSE_LL = 14, WM_MOUSEWHEEL = 0x020A, WM_QUIT = 0x0012, WM_MOUSEMOVE = 0x0200, WM_LBUTTONDOWN = 0x0201, WM_LBUTTONUP = 0x0202;

    readonly HookProc _proc; // kept alive for the hook's lifetime
    readonly Action<System.Drawing.Point> _onScroll;
    readonly Action<System.Drawing.Point>? _onBottom;
    /// <summary>Top edge: scroll and touch swipe-down → Arctolite Center.</summary>
    public volatile bool TopEnabled = true;
    /// <summary>Bottom edge: scroll → open-windows view.</summary>
    public volatile bool BottomEnabled = true;
    // A touch that started on the top pixel rows (a swipe in from the bezel).
    bool _edgeTouch;
    int _edgeTouchY;
    long _edgeTouchAt;
    Thread? _thread;
    uint _threadId;
    long _lastFire;

    /// <summary>Called (on the hook thread) with the pointer position in physical pixels.</summary>
    public TopEdgeScroll(Action<System.Drawing.Point> onScroll, Action<System.Drawing.Point>? onBottom = null)
    {
        _onScroll = onScroll;
        _onBottom = onBottom;
        _proc = Hook;
    }

    public bool Running => _thread is not null;
    /// <summary>Pass everything through (exclusive full-screen game or presentation running).</summary>
    public volatile bool Suppressed;
    /// <summary>Arctolite Center already open: scrolling at the top behaves normally.</summary>
    public volatile bool CenterOpen;

    public void Start()
    {
        if (_thread is not null) return;
        var ready = new ManualResetEventSlim();
        _thread = new Thread(() =>
        {
            _threadId = GetCurrentThreadId();
            // 3.19: never throttled, even in whole-app efficiency mode (EcoQoS + below-normal class): Windows silently
            // drops a low-level hook that doesn't answer within LowLevelHooksTimeout. Explicit thread opt-out + Highest.
            Eco.MarkCritical(ThreadPriority.Highest);
            var hook = SetWindowsHookEx(WH_MOUSE_LL, _proc, GetModuleHandle(null), 0);
            ready.Set();
            if (hook == IntPtr.Zero) { Log.Warn("Top-edge scroll unavailable: " + Marshal.GetLastWin32Error()); return; }
            try { while (GetMessage(out _, IntPtr.Zero, 0, 0) > 0) { } } // the hook needs a message loop on its thread
            finally { UnhookWindowsHookEx(hook); }
        }) { IsBackground = true, Name = $"{Brand.Name} top-edge scroll" };
        _thread.Start();
        ready.Wait(2000);
    }

    public void Stop()
    {
        if (_thread is null) return;
        PostThreadMessage(_threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        _thread = null;
    }

    IntPtr Hook(int code, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            int msg = wParam.ToInt32();
            // 3.22.2: a plain mouse move (hundreds a second, from any mouse on the PC) is only of interest while a touch
            // that began at the top edge is being followed: otherwise it's passed on at once, unread.
            if (code >= 0 && (msg is WM_LBUTTONDOWN or WM_LBUTTONUP || msg == WM_MOUSEMOVE && _edgeTouch))
            {
                // Touch swipes that start at the very top edge (from the bezel) open Arctolite Center over any app.
                // Observe only: touch and mouse input are never swallowed here, so nothing can ever get "stuck".
                var t = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                long extra = t.extra.ToInt64();
                bool touch = (extra & 0xFFFFFF00) == 0xFF515700 && (extra & 0x80) != 0;
                long now = Environment.TickCount64;
                if (!touch || Suppressed || !TopEnabled || (_edgeTouch && now - _edgeTouchAt > 1500)) _edgeTouch = false;
                else if (msg == WM_LBUTTONDOWN && !CenterOpen)
                {
                    var mon = Native.MonitorFromPoint(t.pt, 2);
                    var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
                    if (GetMonitorInfo(mon, ref mi) && t.pt.Y <= mi.rcMonitor.Top + 2) { _edgeTouch = true; _edgeTouchY = t.pt.Y; _edgeTouchAt = now; }
                }
                else if (_edgeTouch && msg == WM_MOUSEMOVE && t.pt.Y - _edgeTouchY > 40)
                {
                    _edgeTouch = false;
                    Efficiency.Wake("top-edge swipe");
                    _onScroll(new System.Drawing.Point(t.pt.X, _edgeTouchY));
                }
                else if (msg == WM_LBUTTONUP) _edgeTouch = false;
            }
            if (code >= 0 && msg == WM_MOUSEWHEEL && !Suppressed)
            {
                var b = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                var bm = Native.MonitorFromPoint(b.pt, 2);
                var bmi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
                // Bottom edge (the pointer pushed against the bottom of the screen): open-windows view.
                if (BottomEnabled && _onBottom is not null && GetMonitorInfo(bm, ref bmi) && b.pt.Y >= bmi.rcMonitor.Bottom - 1)
                {
                    long now2 = Environment.TickCount64;
                    if (now2 - _lastFire > 700)
                    {
                        _lastFire = now2;
                        Efficiency.Wake("bottom-edge scroll");
                        _onBottom(new System.Drawing.Point(b.pt.X, b.pt.Y));
                        return new IntPtr(1);
                    }
                }
            }
            if (code >= 0 && msg == WM_MOUSEWHEEL && !Suppressed && !CenterOpen && TopEnabled)
            {
                var info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                var mon = Native.MonitorFromPoint(info.pt, 2 /* MONITOR_DEFAULTTONEAREST */);
                var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
                // Only the very top pixel row (pointer pushed against the edge), so tab strips just below still scroll.
                if (GetMonitorInfo(mon, ref mi) && info.pt.Y <= mi.rcMonitor.Top)
                {
                    long now = Environment.TickCount64;
                    if (now - _lastFire > 700)
                    {
                        // This scroll opens Arctolite Center instead of scrolling the app underneath.
                        _lastFire = now;
                        Efficiency.Wake("top-edge scroll");
                        _onScroll(new System.Drawing.Point(info.pt.X, info.pt.Y));
                        return new IntPtr(1);
                    }
                }
            }
        }
        catch { /* never break the mouse */ }
        return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
    }

    public void Dispose() => Stop();
}
