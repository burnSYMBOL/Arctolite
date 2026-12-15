using System.Runtime.InteropServices;
using System.Text;
using Arctolite.Core.Apps.Edges;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Edges;

/// <summary>
/// The Win32 side of Arctolite Edges: overlay window styles that never take focus, monitors and their scaling,
/// full-screen detection, the text caret, injected keys (SendInput) and the foreground window. Everything here works in
/// physical pixels (the process is per-monitor DPI aware v2).
/// </summary>
internal static class EdgesWin32
{
    // ───────── window styles ─────────

    const int GWL_EXSTYLE = -20, GWL_STYLE = -16;
    const long WS_EX_TRANSPARENT = 0x20, WS_EX_LAYERED = 0x80000, WS_EX_NOACTIVATE = 0x08000000, WS_EX_TOOLWINDOW = 0x80, WS_EX_APPWINDOW = 0x40000;
    const long WS_CAPTION = 0x00C00000;
    const int WM_MOUSEACTIVATE = 0x0021, WM_POINTERACTIVATE = 0x024B, MA_NOACTIVATE = 3, PA_NOACTIVATE = 3;
    const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40, SWP_NOOWNERZORDER = 0x200;
    static readonly IntPtr HWND_TOPMOST = new(-1);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr h, int i);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr SetWindowLongPtr(IntPtr h, int i, IntPtr v);
    [DllImport("user32.dll", SetLastError = true)] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);

    /// <summary>
    /// Makes a window an overlay: never activated (so the app you're typing in keeps the keyboard), no taskbar button
    /// or Alt+Tab entry, and optionally click-through (every touch goes to what's underneath).
    /// </summary>
    public static void MakeOverlay(IntPtr hwnd, bool clickThrough)
    {
        if (hwnd == IntPtr.Zero) return;
        long ex = (long)GetWindowLongPtr(hwnd, GWL_EXSTYLE);
        ex |= WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW;
        ex &= ~WS_EX_APPWINDOW;
        if (clickThrough) ex |= WS_EX_TRANSPARENT | WS_EX_LAYERED;
        else ex &= ~WS_EX_TRANSPARENT;
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(ex));
    }

    /// <summary>
    /// Switches a (layered) overlay between taking input and letting every click and touch fall through to the window
    /// underneath (WS_EX_TRANSPARENT). Used by touch-only handles to let the mouse through.
    /// </summary>
    public static void SetClickThrough(IntPtr hwnd, bool through)
    {
        if (hwnd == IntPtr.Zero) return;
        long ex = (long)GetWindowLongPtr(hwnd, GWL_EXSTYLE);
        long want = through ? ex | WS_EX_TRANSPARENT | WS_EX_LAYERED : ex & ~WS_EX_TRANSPARENT;
        if (want != ex) SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(want));
    }

    /// <summary>Whether the window is click-through (WS_EX_TRANSPARENT) right now.</summary>
    public static bool IsClickThrough(IntPtr hwnd) =>
        hwnd != IntPtr.Zero && ((long)GetWindowLongPtr(hwnd, GWL_EXSTYLE) & WS_EX_TRANSPARENT) != 0;

    public const int WM_MOUSEMOVE = 0x0200, WM_LBUTTONDOWN = 0x0201, WM_RBUTTONDOWN = 0x0204, WM_POINTERDOWN = 0x0246;
    const uint PT_TOUCH = 2, PT_PEN = 3;
    [DllImport("user32.dll")] static extern bool GetPointerType(uint pointerId, out uint type);

    /// <summary>A WM_POINTERDOWN's pointer is a finger or a pen (not the mouse).</summary>
    public static bool PointerIsTouchOrPen(IntPtr wParam)
    {
        try { return GetPointerType((uint)(wParam.ToInt64() & 0xFFFF), out var t) && t is PT_TOUCH or PT_PEN; }
        catch { return true; } // WM_POINTERDOWN without mouse-in-pointer is touch or pen anyway
    }

    /// <summary>
    /// Window hook for overlays: a click or touch doesn't activate the window. WS_EX_NOACTIVATE covers the mouse in most
    /// cases; answering WM_MOUSEACTIVATE / WM_POINTERACTIVATE explicitly also covers touch and pen with the pointer stack.
    /// </summary>
    public static IntPtr NoActivateHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_MOUSEACTIVATE) { handled = true; return new IntPtr(MA_NOACTIVATE); }
        if (msg == WM_POINTERACTIVATE) { handled = true; return new IntPtr(PA_NOACTIVATE); }
        return IntPtr.Zero;
    }

    /// <summary>Moves and sizes a window (physical pixels), topmost, without activating it.</summary>
    public static void Place(IntPtr hwnd, PxRect r, bool show = false)
    {
        if (hwnd == IntPtr.Zero) return;
        SetWindowPos(hwnd, HWND_TOPMOST, r.X, r.Y, Math.Max(1, r.Width), Math.Max(1, r.Height), SWP_NOACTIVATE | SWP_NOOWNERZORDER | (show ? SWP_SHOWWINDOW : 0));
    }

    /// <summary>Back on top of other topmost windows (e.g. after the taskbar or another app's overlay came up).</summary>
    public static void RaiseTopmost(IntPtr hwnd)
    {
        if (hwnd != IntPtr.Zero) SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
    }

    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int value, int size);

    static bool IsCloaked(IntPtr h)
    {
        try { return DwmGetWindowAttribute(h, 14 /* DWMWA_CLOAKED */, out int c, sizeof(int)) == 0 && c != 0; }
        catch (Exception) { return false; }
    }

    /// <summary>
    /// The first visible window above <paramref name="hwnd"/> in the z-order that overlaps it and takes input (not
    /// click-through, not one of <paramref name="ours"/>), or IntPtr.Zero when it's on top where it is. Lets the
    /// topmost guard re-raise only when something really covers a handle: every needless z-order change makes Windows
    /// send a made-up mouse move to the window under the cursor.
    /// </summary>
    public static IntPtr CoveredBy(IntPtr hwnd, ISet<IntPtr> ours)
    {
        if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out var me)) return IntPtr.Zero;
        int guard = 0;
        for (var h = GetWindow(hwnd, 3 /* GW_HWNDPREV */); h != IntPtr.Zero && guard++ < 4096; h = GetWindow(h, 3))
        {
            // Cloaked windows (other virtual desktops, suspended Store apps, the idle "Windows Input Experience") are
            // "visible" but not on screen: counting them would re-raise every second for nothing.
            if (ours.Contains(h) || !IsWindowVisible(h) || IsIconic(h) || IsCloaked(h)) continue;
            long ex = (long)GetWindowLongPtr(h, GWL_EXSTYLE);
            if ((ex & WS_EX_TRANSPARENT) != 0) continue;
            if (!GetWindowRect(h, out var r)) continue;
            if (r.Left < me.Right && r.Right > me.Left && r.Top < me.Bottom && r.Bottom > me.Top) return h;
        }
        return IntPtr.Zero;
    }

    [StructLayout(LayoutKind.Sequential)] struct PT { public int X, Y; }
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(PT p);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint flags);

    /// <summary>
    /// 3.21: the first point where the window a touch would land on isn't one of <paramref name="ours"/> (that window's
    /// top-level window), or IntPtr.Zero when every point is ours.
    /// </summary>
    public static IntPtr FirstForeignAt(IEnumerable<(int X, int Y)> points, ISet<IntPtr> ours)
    {
        try
        {
            foreach (var (x, y) in points)
            {
                var h = WindowFromPoint(new PT { X = x, Y = y });
                if (h == IntPtr.Zero) continue;
                var root = GetAncestor(h, 2 /* GA_ROOT */);
                if (root == IntPtr.Zero) root = h;
                if (!ours.Contains(root) && !ours.Contains(h)) return root;
            }
        }
        catch (Exception) { }
        return IntPtr.Zero;
    }

    /// <summary>"Class 'title'" of a window, for the log.</summary>
    public static string DescribeWindow(IntPtr h)
    {
        var sb = new StringBuilder(64);
        var t = GetWindowText(h, sb, sb.Capacity) > 0 ? sb.ToString() : "";
        return $"{ClassOf(h)} '{t}'" + (IsOwn(h) ? " (Arctolite)" : "");
    }

    // ───────── monitors ─────────

    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct MONITORINFOEX
    {
        public int cbSize;
        public RECT rcMonitor, rcWork;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice;
    }

    delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdc, IntPtr rect, IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc proc, IntPtr data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFOEX info);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(POINT pt, uint flags);
    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);

    /// <summary>Every display: device name, bounds, work area (physical pixels) and its scale (effective DPI ÷ 96).</summary>
    public static List<MonitorInfo> Monitors()
    {
        var list = new List<MonitorInfo>();
        try
        {
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (h, _, _, _) =>
            {
                if (Describe(h) is { } m) list.Add(m);
                return true;
            }, IntPtr.Zero);
        }
        catch (Exception ex) { Log.Warn("Edges monitors: " + ex.Message); }
        return list;
    }

    static MonitorInfo? Describe(IntPtr hmon)
    {
        var info = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
        if (!GetMonitorInfo(hmon, ref info)) return null;
        double scale = 1;
        try { if (GetDpiForMonitor(hmon, 0 /* MDT_EFFECTIVE_DPI */, out var dx, out _) == 0 && dx > 0) scale = dx / 96.0; } catch { }
        return new MonitorInfo(info.szDevice ?? "", ToPx(info.rcMonitor), ToPx(info.rcWork), scale, (info.dwFlags & 1) != 0);
    }

    static PxRect ToPx(RECT r) => PxRect.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);

    public static (int X, int Y) Cursor() => GetCursorPos(out var p) ? (p.X, p.Y) : (0, 0);

    // ───────── the foreground window ─────────

    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder sb, int max);
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr h, int cmd);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
    [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);

    static readonly uint OwnPid = (uint)Environment.ProcessId;

    public static IntPtr Foreground() => GetForegroundWindow();

    public static string ClassOf(IntPtr h)
    {
        var sb = new StringBuilder(128);
        return GetClassName(h, sb, sb.Capacity) > 0 ? sb.ToString() : "";
    }

    /// <summary>The desktop, the taskbar, Start and friends: never minimised, closed or treated as a full-screen app.</summary>
    public static bool IsShell(IntPtr h) => ClassOf(h) is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd"
        or "Windows.UI.Core.CoreWindow" or "XamlExplorerHostIslandWindow" or "TopLevelWindowForOverflowXamlIsland" or "NotifyIconOverflowWindow";

    public static int ProcessIdOf(IntPtr h)
    {
        GetWindowThreadProcessId(h, out var pid);
        return (int)pid;
    }

    public static bool IsOwn(IntPtr h)
    {
        GetWindowThreadProcessId(h, out var pid);
        return pid == OwnPid;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder sb, int max);

    /// <summary>The launcher's home window is titled with the product name (LauncherWindow: Title = Brand.Name).</summary>
    static bool IsLaunchHomeTitle(IntPtr h)
    {
        var sb = new StringBuilder(64);
        var t = GetWindowText(h, sb, sb.Capacity) > 0 ? sb.ToString() : "";
        return t is "Arctolite Launch" or "Arctolite Home" || t == Arctolite.Services.Brand.Name; // older versions' titles too
    }

    static uint _launchPid;
    static bool _launchPidIs;

    /// <summary>
    /// The window is Arctolite's home screen: this process, or another Arctolite (Arctolite.exe, or an older
    /// ArctoliteLaunch.exe / ArctoliteHome.exe). (The answer for the last process id asked about is remembered.)
    /// </summary>
    public static bool IsArctoliteLaunch(IntPtr h)
    {
        if (h == IntPtr.Zero) return false;
        // Only the home screen itself: Launch's process also hosts apps (Music, Files, Player…) that open full screen,
        // and those must count as full-screen apps (Assist hides over them if set, and isn't forced above them).
        if (!IsLaunchHomeTitle(h)) return false;
        GetWindowThreadProcessId(h, out var pid);
        if (pid == 0) return false;
        if (pid == OwnPid) return true;
        if (pid == _launchPid) return _launchPidIs;
        bool isLaunch = false;
        try { using var p = System.Diagnostics.Process.GetProcessById((int)pid); isLaunch = Arctolite.Core.Install.ExeNames.IsLauncherProcess(p.ProcessName) || p.ProcessName.Equals("ArctoliteHome", StringComparison.OrdinalIgnoreCase); }
        catch (Exception) { }
        _launchPid = pid;
        _launchPidIs = isLaunch;
        return isLaunch;
    }

    /// <summary>
    /// The monitor (bounds) on which the foreground app is full screen right now, or null: games in exclusive mode,
    /// presentations, and borderless windows that cover the whole monitor (videos, browsers in F11). Maximised windows
    /// with a title bar don't count even when the taskbar hides itself.
    /// </summary>
    public static PxRect? FullScreenMonitor()
    {
        try
        {
            var fg = GetForegroundWindow();
            bool exclusive = SHQueryUserNotificationState(out var qs) == 0 && qs is 3 /* D3D full screen */ or 4 /* presentation */;
            if (fg == IntPtr.Zero || IsShell(fg) || IsOwn(fg) || !IsWindowVisible(fg) || IsIconic(fg))
                return exclusive ? MonitorBounds(MonitorFromPoint(default, 1)) : null;
            var mon = MonitorFromWindow(fg, 2 /* nearest */);
            var bounds = MonitorBounds(mon);
            if (bounds is not { } b) return null;
            if (exclusive) return b;
            if (!GetWindowRect(fg, out var r)) return null;
            bool covers = r.Left <= b.X && r.Top <= b.Y && r.Right >= b.Right && r.Bottom >= b.Bottom;
            if (!covers) return null;
            long style = (long)GetWindowLongPtr(fg, GWL_STYLE);
            if (IsZoomed(fg) && (style & WS_CAPTION) == WS_CAPTION) return null;
            return b;
        }
        catch { return null; }
    }

    /// <summary>
    /// The monitor on which a game runs in exclusive (Direct3D) full screen or a presentation is shown, or null. Unlike
    /// <see cref="FullScreenMonitor"/>, borderless full-screen windows (videos, browsers, Arctolite's own apps and its
    /// home) don't count: edge handles stay over those.
    /// </summary>
    public static PxRect? ExclusiveFullScreenMonitor()
    {
        try
        {
            if (SHQueryUserNotificationState(out var qs) != 0 || qs is not (3 or 4)) return null;
            var fg = GetForegroundWindow();
            if (fg != IntPtr.Zero && IsOwn(fg)) return null;
            return fg == IntPtr.Zero || IsShell(fg) ? MonitorBounds(MonitorFromPoint(default, 1)) : MonitorBounds(MonitorFromWindow(fg, 2));
        }
        catch { return null; }
    }

    static PxRect? MonitorBounds(IntPtr hmon)
    {
        if (hmon == IntPtr.Zero) return null;
        var info = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
        return GetMonitorInfo(hmon, ref info) ? ToPx(info.rcMonitor) : null;
    }

    // ───────── the text caret ─────────

    [StructLayout(LayoutKind.Sequential)]
    struct GUITHREADINFO
    {
        public int cbSize, flags;
        public IntPtr hwndActive, hwndFocus, hwndCapture, hwndMenuOwner, hwndMoveSize, hwndCaret;
        public RECT rcCaret;
    }

    [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint thread, ref GUITHREADINFO info);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr h, ref POINT p);
    [DllImport("user32.dll")] static extern bool LogicalToPhysicalPointForPerMonitorDPI(IntPtr h, ref POINT p);

    /// <summary>
    /// The foreground app's text caret on screen (physical pixels), when it has a classic Win32 caret. Browsers and many
    /// modern apps draw their own caret and don't report one: then null.
    /// </summary>
    public static PxRect? Caret()
    {
        try
        {
            var fg = GetForegroundWindow();
            if (fg == IntPtr.Zero || IsOwn(fg)) return null;
            uint tid = GetWindowThreadProcessId(fg, out _);
            var gi = new GUITHREADINFO { cbSize = Marshal.SizeOf<GUITHREADINFO>() };
            if (!GetGUIThreadInfo(tid, ref gi) || gi.hwndCaret == IntPtr.Zero) return null;
            var tl = new POINT { X = gi.rcCaret.Left, Y = gi.rcCaret.Top };
            var br = new POINT { X = gi.rcCaret.Right, Y = gi.rcCaret.Bottom };
            if (!ClientToScreen(gi.hwndCaret, ref tl) || !ClientToScreen(gi.hwndCaret, ref br)) return null;
            // A DPI-unaware app reports scaled coordinates: convert them to physical pixels (no-op for aware apps).
            try { LogicalToPhysicalPointForPerMonitorDPI(gi.hwndCaret, ref tl); LogicalToPhysicalPointForPerMonitorDPI(gi.hwndCaret, ref br); } catch { }
            var r = PxRect.FromLTRB(tl.X, tl.Y, Math.Max(br.X, tl.X + 2), Math.Max(br.Y, tl.Y + 2));
            return r;
        }
        catch { return null; }
    }

    // ───────── keys (SendInput) ─────────

    [StructLayout(LayoutKind.Sequential)]
    struct INPUT { public uint type; public InputUnion u; }

    [StructLayout(LayoutKind.Explicit)]
    struct InputUnion
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
        [FieldOffset(0)] public HARDWAREINPUT hi;
    }

    [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] struct HARDWAREINPUT { public uint uMsg; public ushort wParamL, wParamH; }

    [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint count, INPUT[] inputs, int size);
    [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint mapType);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);

    const uint INPUT_KEYBOARD = 1, KEYEVENTF_EXTENDEDKEY = 0x1, KEYEVENTF_KEYUP = 0x2;

    public const ushort VK_TAB = 0x09, VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12, VK_ESCAPE = 0x1B, VK_LEFT = 0x25, VK_RIGHT = 0x27,
        VK_LWIN = 0x5B, VK_VOLUME_MUTE = 0xAD, VK_VOLUME_DOWN = 0xAE, VK_VOLUME_UP = 0xAF, VK_MEDIA_NEXT = 0xB0, VK_MEDIA_PREV = 0xB1,
        VK_MEDIA_PLAY_PAUSE = 0xB3, VK_BROWSER_BACK = 0xA6;

    static bool IsExtended(ushort vk) => vk is >= 0x21 and <= 0x2E /* PgUp…Delete, arrows */ or 0x5B or 0x5C or 0x5D /* Win, Apps */
        or >= 0xA6 and <= 0xB7 /* browser, volume, media */ or 0xA3 or 0xA5 /* right Ctrl/Alt */ or 0x6F /* numpad / */ or 0x90 /* NumLock */;

    static INPUT Key(ushort vk, bool up) => new()
    {
        type = INPUT_KEYBOARD,
        u = new InputUnion
        {
            ki = new KEYBDINPUT
            {
                wVk = vk,
                wScan = (ushort)MapVirtualKey(vk, 0 /* MAPVK_VK_TO_VSC */),
                dwFlags = (up ? KEYEVENTF_KEYUP : 0) | (IsExtended(vk) ? KEYEVENTF_EXTENDEDKEY : 0),
            },
        },
    };

    /// <summary>
    /// Presses a shortcut: the keys go down in order and come up in reverse ("Win, Shift, S" = Win+Shift+S). Modifier
    /// keys the user is physically holding are let go first so they don't turn the shortcut into something else. False
    /// when Windows blocked the input (an app running as administrator is in front, or the secure desktop is up).
    /// </summary>
    public static bool Chord(params ushort[] keys)
    {
        if (keys.Length == 0) return false;
        var list = new List<INPUT>();
        foreach (var held in new ushort[] { VK_SHIFT, VK_CONTROL, VK_MENU, VK_LWIN, 0x5C /* RWIN */ })
            if (!keys.Contains(held) && (GetAsyncKeyState(held) & 0x8000) != 0) list.Add(Key(held, true));
        foreach (var k in keys) list.Add(Key(k, false));
        for (int i = keys.Length - 1; i >= 0; i--) list.Add(Key(keys[i], true));
        uint sent = SendInput((uint)list.Count, list.ToArray(), Marshal.SizeOf<INPUT>());
        if (sent != list.Count) Log.Warn($"Edges: SendInput sent {sent} of {list.Count} (error {Marshal.GetLastWin32Error()})");
        return sent == list.Count;
    }

    // ───────── mouse clicks (a touch tap handed on to the app under a touch-only handle) ─────────

    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern IntPtr GetMessageExtraInfo();
    const uint INPUT_MOUSE = 0, MOUSEEVENTF_LEFTDOWN = 0x2, MOUSEEVENTF_LEFTUP = 0x4, MOUSEEVENTF_RIGHTDOWN = 0x8, MOUSEEVENTF_RIGHTUP = 0x10;

    static INPUT Mouse(uint flags) => new() { type = INPUT_MOUSE, u = new InputUnion { mi = new MOUSEINPUT { dwFlags = flags } } };

    /// <summary>A left (or right) click at a point (physical pixels). The caller makes its own window click-through first.</summary>
    public static bool ClickAt(int x, int y, bool right = false)
    {
        SetCursorPos(x, y);
        var list = right ? new[] { Mouse(MOUSEEVENTF_RIGHTDOWN), Mouse(MOUSEEVENTF_RIGHTUP) } : new[] { Mouse(MOUSEEVENTF_LEFTDOWN), Mouse(MOUSEEVENTF_LEFTUP) };
        return SendInput((uint)list.Length, list, Marshal.SizeOf<INPUT>()) == list.Length;
    }

    /// <summary>
    /// Presses a mouse button where the pointer is, without letting go: the user's own button-up, still to come,
    /// finishes the click on the window that's now under the (click-through) overlay.
    /// </summary>
    public static bool PressMouse(bool right)
    {
        var list = new[] { Mouse(right ? MOUSEEVENTF_RIGHTDOWN : MOUSEEVENTF_LEFTDOWN) };
        return SendInput(1, list, Marshal.SizeOf<INPUT>()) == 1;
    }

    /// <summary>The mouse message being handled was made up by Windows from a touch or pen contact (MI_WP_SIGNATURE).</summary>
    public static bool CurrentMouseIsFromTouch() => ((long)GetMessageExtraInfo() & 0xFFFFFF00) == 0xFF515700;

    // ───────── the active window ─────────

    const int WM_SYSCOMMAND = 0x0112, SC_CLOSE = 0xF060;

    /// <summary>The app window in front, or zero when it's the desktop, the taskbar or one of Arctolite Edges' own windows.</summary>
    public static IntPtr ActiveAppWindow()
    {
        var fg = GetForegroundWindow();
        if (fg == IntPtr.Zero || IsShell(fg)) return IntPtr.Zero;
        // Arctolite's own app windows are fine (closing Arctolite Notes from an edge swipe should work); overlays never get focus.
        return fg;
    }

    public static bool Minimize(IntPtr h) => h != IntPtr.Zero && ShowWindowAsync(h, 6 /* SW_MINIMIZE */);
    public static bool ToggleMaximize(IntPtr h) => h != IntPtr.Zero && ShowWindowAsync(h, IsZoomed(h) ? 9 /* SW_RESTORE */ : 3 /* SW_MAXIMIZE */);
    /// <summary>Asks the window to close the way its own close button does (it can still ask to save first).</summary>
    public static bool Close(IntPtr h) => h != IntPtr.Zero && PostMessage(h, WM_SYSCOMMAND, new IntPtr(SC_CLOSE), IntPtr.Zero);

    // ───────── system ─────────

    [DllImport("user32.dll")] public static extern bool LockWorkStation();
    [DllImport("powrprof.dll", SetLastError = true)][return: MarshalAs(UnmanagedType.U1)]
    public static extern bool SetSuspendState([MarshalAs(UnmanagedType.U1)] bool hibernate, [MarshalAs(UnmanagedType.U1)] bool forceCritical, [MarshalAs(UnmanagedType.U1)] bool disableWakeEvent);

    // ───────── event hooks (foreground and focus changes) ─────────

    public delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);
    [DllImport("user32.dll")] public static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventProc proc, uint pid, uint tid, uint flags);
    [DllImport("user32.dll")] public static extern bool UnhookWinEvent(IntPtr hook);
    public const uint EVENT_SYSTEM_FOREGROUND = 0x0003, EVENT_SYSTEM_MINIMIZEEND = 0x0017, EVENT_OBJECT_FOCUS = 0x8005, WINEVENT_OUTOFCONTEXT = 0;

    // ───────── app bar notifications (a full-screen app opened or closed) ─────────

    [StructLayout(LayoutKind.Sequential)]
    struct APPBARDATA { public int cbSize; public IntPtr hWnd; public uint uCallbackMessage, uEdge; public RECT rc; public IntPtr lParam; }
    [DllImport("shell32.dll")] static extern UIntPtr SHAppBarMessage(uint msg, ref APPBARDATA data);
    const uint ABM_NEW = 0, ABM_REMOVE = 1;
    public const int ABN_FULLSCREENAPP = 2;

    /// <summary>
    /// Registers a window for app-bar notifications only (it never reserves screen space: no ABM_SETPOS), so Windows
    /// tells it when an app goes full screen or back (ABN_FULLSCREENAPP) without any polling.
    /// </summary>
    public static bool RegisterAppBar(IntPtr hwnd, int callbackMessage)
    {
        var d = new APPBARDATA { cbSize = Marshal.SizeOf<APPBARDATA>(), hWnd = hwnd, uCallbackMessage = (uint)callbackMessage };
        return SHAppBarMessage(ABM_NEW, ref d) != UIntPtr.Zero;
    }

    public static void UnregisterAppBar(IntPtr hwnd)
    {
        var d = new APPBARDATA { cbSize = Marshal.SizeOf<APPBARDATA>(), hWnd = hwnd };
        try { SHAppBarMessage(ABM_REMOVE, ref d); } catch { }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int RegisterWindowMessage(string name);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mods, uint vk);
    [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
