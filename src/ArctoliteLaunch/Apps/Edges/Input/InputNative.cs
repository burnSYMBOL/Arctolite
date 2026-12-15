using System.Runtime.InteropServices;

namespace Arctolite.UI.Apps.Edges.Input;

/// <summary>Win32 for the input features: SendInput, window styles, raw input, monitors, keyboard layouts.</summary>
internal static class InputNative
{
    public const int GWL_EXSTYLE = -20;
    public const int WS_EX_TOPMOST = 0x8, WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_LAYERED = 0x80000, WS_EX_NOACTIVATE = 0x08000000;
    public const int WM_MOUSEACTIVATE = 0x0021, MA_NOACTIVATE = 3;
    public const int WM_POINTERACTIVATE = 0x024B, PA_NOACTIVATE = 3;
    public const int WM_ACTIVATE = 0x0006, WM_NCHITTEST = 0x0084, HTTRANSPARENT = -1;
    public const int WM_INPUT = 0x00FF, WM_CLIPBOARDUPDATE = 0x031D, WM_HOTKEY = 0x0312;
    public const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40;
    public static readonly IntPtr HWND_TOPMOST = new(-1);
    public const uint WDA_EXCLUDEFROMCAPTURE = 0x11;

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] public static extern IntPtr GetWindowLongPtr(IntPtr h, int i);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] public static extern IntPtr SetWindowLongPtr(IntPtr h, int i, IntPtr v);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] public static extern IntPtr GetKeyboardLayout(uint thread);
    [DllImport("user32.dll")] public static extern int GetKeyboardLayoutList(int n, [Out] IntPtr[]? list);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern short VkKeyScanExW(char ch, IntPtr hkl);
    [DllImport("user32.dll")] public static extern uint MapVirtualKeyW(uint code, uint mapType);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool SetWindowDisplayAffinity(IntPtr h, uint affinity);
    [DllImport("user32.dll")] public static extern int GetSystemMetrics(int i);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] public static extern IntPtr MonitorFromPoint(POINT p, uint flags);
    [DllImport("user32.dll")] public static extern IntPtr MonitorFromRect(ref RECT r, uint flags);
    [DllImport("user32.dll")] public static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool GetMonitorInfoW(IntPtr mon, ref MONITORINFO info);
    [DllImport("shcore.dll")] public static extern int GetDpiForMonitor(IntPtr mon, int type, out uint dpiX, out uint dpiY);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowW(string? cls, string? title);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool AddClipboardFormatListener(IntPtr h);
    [DllImport("user32.dll")] public static extern bool RemoveClipboardFormatListener(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern uint RegisterClipboardFormatW(string name);
    [DllImport("user32.dll")] public static extern bool IsClipboardFormatAvailable(uint format);
    [DllImport("winmm.dll")] public static extern uint waveInGetNumDevs();
    [DllImport("winmm.dll", EntryPoint = "PlaySoundW")] public static extern bool PlaySound(IntPtr sound, IntPtr mod, uint flags);
    public const uint SND_ASYNC = 0x1, SND_NODEFAULT = 0x2, SND_MEMORY = 0x4;

    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; public int W => Right - Left; public int H => Bottom - Top; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }

    // ───── SendInput ─────

    public const uint INPUT_KEYBOARD = 1;
    public const uint KEYEVENTF_EXTENDEDKEY = 0x1, KEYEVENTF_KEYUP = 0x2, KEYEVENTF_UNICODE = 0x4, KEYEVENTF_SCANCODE = 0x8;

    [StructLayout(LayoutKind.Sequential)]
    public struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)]
    public struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Explicit)]
    public struct InputUnion { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)]
    public struct INPUT { public uint type; public InputUnion u; }

    [DllImport("user32.dll", SetLastError = true)] public static extern uint SendInput(uint n, INPUT[] inputs, int size);

    // ───── Raw input (which keys come from a physical keyboard) ─────

    public const uint RIDEV_INPUTSINK = 0x100, RIDEV_REMOVE = 0x1, RID_HEADER = 0x10000005, RIM_TYPEKEYBOARD = 1;

    [StructLayout(LayoutKind.Sequential)]
    public struct RAWINPUTDEVICE { public ushort usUsagePage, usUsage; public uint dwFlags; public IntPtr hwndTarget; }
    [StructLayout(LayoutKind.Sequential)]
    public struct RAWINPUTHEADER { public uint dwType, dwSize; public IntPtr hDevice, wParam; }

    [DllImport("user32.dll", SetLastError = true)] public static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] devices, uint n, uint size);
    [DllImport("user32.dll")] public static extern uint GetRawInputData(IntPtr hRaw, uint cmd, out RAWINPUTHEADER data, ref uint size, uint headerSize);

    // ───── Elevation (typing into an admin app is blocked by Windows) ─────

    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool GetTokenInformation(IntPtr token, int cls, out int info, int len, out int ret);

    /// <summary>Whether the foreground app runs as administrator while we don't (Windows then drops our typing).</summary>
    public static bool ForegroundIsElevatedOverUs()
    {
        try
        {
            if (Environment.IsPrivilegedProcess) return false;
            GetWindowThreadProcessId(GetForegroundWindow(), out var pid);
            if (pid == 0 || pid == Environment.ProcessId) return false;
            var p = OpenProcess(0x1000 /* QUERY_LIMITED_INFORMATION */, false, pid);
            if (p == IntPtr.Zero) return false;
            try
            {
                if (!OpenProcessToken(p, 0x0008 /* TOKEN_QUERY */, out var tok)) return Marshal.GetLastWin32Error() == 5; // access denied: almost certainly elevated
                try { return GetTokenInformation(tok, 20 /* TokenElevation */, out int elevated, 4, out _) && elevated != 0; }
                finally { CloseHandle(tok); }
            }
            finally { CloseHandle(p); }
        }
        catch { return false; }
    }

    /// <summary>Whether this PC has a touchscreen.</summary>
    public static bool IsTouchPc
    {
        get { try { return GetSystemMetrics(95 /* SM_MAXIMUMTOUCHES */) > 0; } catch { return false; } }
    }

    /// <summary>Whether this PC has a touchscreen or a pen (something to tap text fields with).</summary>
    public static bool HasTouchOrPen
    {
        get
        {
            try { return GetSystemMetrics(95 /* SM_MAXIMUMTOUCHES */) > 0 || (GetSystemMetrics(94 /* SM_DIGITIZER */) & (0x04 | 0x08 /* NID_INTEGRATED_PEN | NID_EXTERNAL_PEN */)) != 0; }
            catch { return false; }
        }
    }

    public static bool HasMicrophone
    {
        get { try { return waveInGetNumDevs() > 0; } catch { return true; } }
    }

    /// <summary>The monitor (bounds and work area, pixels) and its scale for a point in pixels.</summary>
    public static (RECT Bounds, RECT Work, double Scale) MonitorAt(int x, int y)
    {
        var mon = MonitorFromPoint(new POINT { X = x, Y = y }, 2);
        return Describe(mon);
    }

    public static (RECT Bounds, RECT Work, double Scale) Describe(IntPtr mon)
    {
        var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        GetMonitorInfoW(mon, ref mi);
        double scale = 1;
        try { if (GetDpiForMonitor(mon, 0, out var dx, out _) == 0) scale = dx / 96.0; } catch { }
        return (mi.rcMonitor, mi.rcWork, scale);
    }

    /// <summary>The monitor where typing is going: the focused field's, else the foreground window's, else the pointer's.</summary>
    public static (RECT Bounds, RECT Work, double Scale) TargetMonitor(System.Windows.Rect? fieldPx)
    {
        if (fieldPx is { IsEmpty: false } f)
            return MonitorAt((int)(f.X + f.Width / 2), (int)(f.Y + f.Height / 2));
        var fg = GetForegroundWindow();
        if (fg != IntPtr.Zero) return Describe(MonitorFromWindow(fg, 2));
        GetCursorPos(out var p);
        return MonitorAt(p.X, p.Y);
    }

    /// <summary>Keeps a window out of screenshots and recordings (Windows 10 2004+; older: shown black, still fine).</summary>
    public static void ExcludeFromCapture(IntPtr h)
    {
        try { if (!SetWindowDisplayAffinity(h, WDA_EXCLUDEFROMCAPTURE)) SetWindowDisplayAffinity(h, 1 /* WDA_MONITOR */); } catch { }
    }
}
