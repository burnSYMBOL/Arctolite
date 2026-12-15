using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Media.Imaging;

namespace Arctolite.Platform;

/// <summary>An open, switchable top-level window (what Alt+Tab would show).</summary>
public sealed record WindowInfo(IntPtr Handle, string Title, int ProcessId, string? ExePath, string? AppUserModelId);

/// <summary>Where a window can be snapped.</summary>
public enum SnapZone { LeftHalf, RightHalf, Maximize, TopLeft, TopRight, BottomLeft, BottomRight, LeftThird, RightTwoThirds }

/// <summary>Lists open windows, switches to and closes them, and draws live DWM thumbnails of them.</summary>
internal static class WindowService
{
    // ───────── P/Invoke ─────────
    delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr hWnd);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hWnd, uint cmd);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hWnd, int cmd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowTextLength(IntPtr hWnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr hWnd, StringBuilder sb, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int InternalGetWindowText(IntPtr hWnd, StringBuilder sb, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hWnd, StringBuilder sb, int max);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out int pid);
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool QueryFullProcessImageName(IntPtr h, uint flags, StringBuilder sb, ref int size);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int value, int size);
    [DllImport("shell32.dll")] static extern int SHGetPropertyStoreForWindow(IntPtr hwnd, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out IPropertyStore store);
    [DllImport("ole32.dll")] static extern int PropVariantClear(ref PROPVARIANT pv);

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PROPERTYKEY key);
        [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT value);
        [PreserveSig] int SetValue(ref PROPERTYKEY key, ref PROPVARIANT value);
        [PreserveSig] int Commit();
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PROPVARIANT { public ushort vt; public ushort r1, r2, r3; public IntPtr p; public IntPtr p2; }

    const uint GW_OWNER = 4;
    const int GWL_EXSTYLE = -20, WS_EX_TOPMOST = 0x8, WS_EX_TOOLWINDOW = 0x80, WS_EX_APPWINDOW = 0x40000, WS_EX_NOACTIVATE = 0x08000000;
    const int DWMWA_CLOAKED = 14;
    const int SW_RESTORE = 9;
    const int WM_CLOSE = 0x0010;

    static readonly HashSet<string> SkipClasses = new(StringComparer.Ordinal) { "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Windows.UI.Core.CoreWindow" };

    /// <summary>Open windows in Z-order (most recently used first), excluding Arctolite Launch itself.</summary>
    public static List<WindowInfo> Enumerate() => EnumerateWithBand(null).Select(x => x.Info).ToList();

    /// <summary>
    /// <see cref="Enumerate"/> plus whether each window is always-on-top (EnumWindows lists those first). The optional
    /// caches keep each process's exe path and each window's AppUserModelID between scans (3.18: WindowTracker).
    /// </summary>
    internal static List<(WindowInfo Info, bool Topmost)> EnumerateWithBand(DescribeCache? cache)
    {
        var list = new List<(WindowInfo, bool)>();
        cache ??= new DescribeCache();
        EnumWindows((h, _) =>
        {
            if (Describe(h, cache) is { } d) list.Add(d);
            return true;
        }, IntPtr.Zero);
        return list;
    }

    /// <summary>Handles of every top-level window, in z-order (cheap: no per-window queries).</summary>
    internal static List<IntPtr> TopLevelHandles()
    {
        var list = new List<IntPtr>(256);
        EnumWindows((h, _) => { list.Add(h); return true; }, IntPtr.Zero);
        return list;
    }

    /// <summary>Per-scan memo of the slow lookups (a process's exe path, a window's AppUserModelID).</summary>
    internal sealed class DescribeCache
    {
        public readonly Dictionary<int, string?> Exe = new();
        public readonly Dictionary<IntPtr, string?> Aumid = new();
    }

    /// <summary>
    /// One window as the switcher, task strip and dock see it, or null when it isn't listed (hidden, a tool window,
    /// owned, cloaked, untitled, the desktop/taskbar, or one of Arctolite's own non-app windows). Any thread.
    /// </summary>
    internal static (WindowInfo Info, bool Topmost)? Describe(IntPtr h, DescribeCache cache)
    {
        try
        {
            if (!IsWindowVisible(h)) return null;
            long ex = Native.GetWindowLongPtr(h, GWL_EXSTYLE).ToInt64();
            bool appWindow = (ex & WS_EX_APPWINDOW) != 0;
            if ((ex & WS_EX_TOOLWINDOW) != 0 && !appWindow) return null;
            if ((ex & WS_EX_NOACTIVATE) != 0 && !appWindow) return null;
            if (GetWindow(h, GW_OWNER) != IntPtr.Zero && !appWindow) return null;
            if (DwmGetWindowAttribute(h, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0) return null;
            // The title without sending WM_GETTEXT (3.18: this also runs on WindowTracker's worker thread, where asking
            // one of our own UI-thread windows would block on the UI thread): the same text Windows keeps for the
            // caption, which is what GetWindowText reads for other processes' windows anyway.
            var title = new StringBuilder(1024);
            int len = InternalGetWindowText(h, title, title.Capacity);
            if (len == 0) return null;
            var cls = new StringBuilder(256);
            GetClassName(h, cls, cls.Capacity);
            if (SkipClasses.Contains(cls.ToString())) return null;
            GetWindowThreadProcessId(h, out int pid);
            if (pid == Environment.ProcessId && !UI.FilesWindow.IsFilesWindow(h) && !UI.ArctoliteWindows.IsAppWindow(h)) return null; // Arctolite app windows are real app windows
            if (len >= title.Capacity - 1 && pid != Environment.ProcessId)
            {
                // A very long title: read all of it (other processes' windows: no message is sent).
                int full = GetWindowTextLength(h);
                title = new StringBuilder(full + 1);
                GetWindowText(h, title, title.Capacity);
            }
            if (!cache.Exe.TryGetValue(pid, out var exe)) cache.Exe[pid] = exe = ProcessPath(pid);
            if (!cache.Aumid.TryGetValue(h, out var aumid)) cache.Aumid[h] = aumid = AppUserModelId(h);
            return (new WindowInfo(h, title.ToString(), pid, exe, aumid), (ex & WS_EX_TOPMOST) != 0);
        }
        catch { return null; /* one odd window never breaks the list */ }
    }

    static string? ProcessPath(int pid)
    {
        var h = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, pid);
        if (h == IntPtr.Zero) return null;
        try
        {
            var sb = new StringBuilder(1024);
            int size = sb.Capacity;
            return QueryFullProcessImageName(h, 0, sb, ref size) ? sb.ToString(0, size) : null;
        }
        finally { CloseHandle(h); }
    }

    static string? AppUserModelId(IntPtr hwnd)
    {
        IPropertyStore? store = null;
        try
        {
            var iid = new Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99");
            if (SHGetPropertyStoreForWindow(hwnd, ref iid, out store) != 0 || store is null) return null;
            var key = Shell.PKEY_AppUserModel_ID;
            if (store.GetValue(ref key, out var pv) != 0) return null;
            try { return pv.vt == 31 /* VT_LPWSTR */ && pv.p != IntPtr.Zero ? Marshal.PtrToStringUni(pv.p) : null; }
            finally { PropVariantClear(ref pv); }
        }
        catch { return null; }
        finally { if (store is not null) Marshal.ReleaseComObject(store); }
    }

    public static bool Exists(IntPtr hwnd) => IsWindow(hwnd);
    public static bool IsVisible(IntPtr hwnd) => IsWindowVisible(hwnd);
    public static void Minimize(IntPtr hwnd) => ShowWindow(hwnd, 6 /* SW_MINIMIZE */);

    [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr hWnd);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hWnd, out Native.RECT rect);
    [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")] static extern int DwmGetWindowRect(IntPtr hwnd, int attr, out Native.RECT value, int size);

    /// <summary>The part of the work area a zone covers (physical pixels).</summary>
    public static Native.RECT ZoneRect(SnapZone zone, Native.RECT wa)
    {
        int w = wa.Right - wa.Left, h = wa.Bottom - wa.Top, hw = w / 2, hh = h / 2, third = w / 3;
        return zone switch
        {
            SnapZone.LeftHalf => new() { Left = wa.Left, Top = wa.Top, Right = wa.Left + hw, Bottom = wa.Bottom },
            SnapZone.RightHalf => new() { Left = wa.Left + hw, Top = wa.Top, Right = wa.Right, Bottom = wa.Bottom },
            SnapZone.TopLeft => new() { Left = wa.Left, Top = wa.Top, Right = wa.Left + hw, Bottom = wa.Top + hh },
            SnapZone.TopRight => new() { Left = wa.Left + hw, Top = wa.Top, Right = wa.Right, Bottom = wa.Top + hh },
            SnapZone.BottomLeft => new() { Left = wa.Left, Top = wa.Top + hh, Right = wa.Left + hw, Bottom = wa.Bottom },
            SnapZone.BottomRight => new() { Left = wa.Left + hw, Top = wa.Top + hh, Right = wa.Right, Bottom = wa.Bottom },
            SnapZone.LeftThird => new() { Left = wa.Left, Top = wa.Top, Right = wa.Left + third, Bottom = wa.Bottom },
            SnapZone.RightTwoThirds => new() { Left = wa.Left + third, Top = wa.Top, Right = wa.Right, Bottom = wa.Bottom },
            _ => wa,
        };
    }

    /// <summary>The zone that fills the rest of the screen next to <paramref name="zone"/> (for "pick the other side").</summary>
    public static SnapZone? Complement(SnapZone zone) => zone switch
    {
        SnapZone.LeftHalf => SnapZone.RightHalf,
        SnapZone.RightHalf => SnapZone.LeftHalf,
        SnapZone.LeftThird => SnapZone.RightTwoThirds,
        SnapZone.RightTwoThirds => SnapZone.LeftThird,
        _ => null,
    };

    /// <summary>
    /// Moves a window into a zone of a work area (physical pixels), compensating for Windows' invisible resize
    /// borders so it lines up edge to edge. Returns false when Windows refused (e.g. an elevated app).
    /// </summary>
    public static bool Snap(IntPtr hwnd, SnapZone zone, Native.RECT workArea, bool activate = true)
    {
        if (!IsWindow(hwnd)) return false;
        // Restoring with SW_RESTORE would activate the window; SW_SHOWNOACTIVATE restores it quietly.
        if (IsIconic(hwnd) || IsZoomed(hwnd)) ShowWindow(hwnd, activate ? SW_RESTORE : 4 /* SW_SHOWNOACTIVATE */);
        uint flags = Native.SWP_NOZORDER | (activate ? 0 : Native.SWP_NOACTIVATE);
        if (zone == SnapZone.Maximize)
        {
            // Move onto the target screen first so it maximizes there, not on the screen it was on.
            Native.SetWindowPos(hwnd, IntPtr.Zero, workArea.Left + 40, workArea.Top + 40, 800, 600, flags);
            ShowWindow(hwnd, 3 /* SW_MAXIMIZE */);
            if (activate) Native.SetForegroundWindow(hwnd);
            return true;
        }
        var target = ZoneRect(zone, workArea);
        bool ok = false;
        // Twice: moving to a screen with different scaling makes the app resize itself and changes its invisible
        // borders, so place it, re-measure, and place it again.
        for (int pass = 0; pass < 2; pass++)
        {
            int l = 0, t = 0, r = 0, b = 0;
            if (GetWindowRect(hwnd, out var win) && DwmGetWindowRect(hwnd, 9 /* DWMWA_EXTENDED_FRAME_BOUNDS */, out var frame, Marshal.SizeOf<Native.RECT>()) == 0)
            {
                l = frame.Left - win.Left; t = frame.Top - win.Top; r = win.Right - frame.Right; b = win.Bottom - frame.Bottom;
            }
            ok = Native.SetWindowPos(hwnd, IntPtr.Zero, target.Left - l, target.Top - t, (target.Right - target.Left) + l + r, (target.Bottom - target.Top) + t + b, flags);
        }
        if (activate) Native.SetForegroundWindow(hwnd);
        return ok;
    }

    /// <summary>Raises a window above other normal windows without activating it.</summary>
    public static void BringToTop(IntPtr hwnd) => Native.SetWindowPos(hwnd, IntPtr.Zero /* HWND_TOP */, 0, 0, 0, 0, 0x0001 | 0x0002 | Native.SWP_NOACTIVATE);

    /// <summary>Brings a window to the front (restoring it if minimized). Call while Arctolite Launch is still in the foreground.</summary>
    public static void Activate(IntPtr hwnd)
    {
        if (IsIconic(hwnd)) ShowWindow(hwnd, SW_RESTORE);
        Native.SetForegroundWindow(hwnd);
    }

    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, IntPtr pid);
    [DllImport("user32.dll")] static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();

    /// <summary>
    /// Brings a window forward from an Arctolite Launch window that doesn't take focus (the edge panels). Normally fine because
    /// the tap/swipe was the last input, but if Windows refuses, borrow the foreground window's input queue for a moment.
    /// </summary>
    public static void ActivateFromBackground(IntPtr hwnd)
    {
        if (IsIconic(hwnd)) ShowWindow(hwnd, SW_RESTORE);
        if (Native.SetForegroundWindow(hwnd) && Native.GetForegroundWindow() == hwnd) return;
        var fg = Native.GetForegroundWindow();
        uint me = GetCurrentThreadId(), other = fg == IntPtr.Zero ? 0 : GetWindowThreadProcessId(fg, IntPtr.Zero);
        bool attached = other != 0 && other != me && AttachThreadInput(me, other, true);
        try { BringToTop(hwnd); Native.SetForegroundWindow(hwnd); }
        finally { if (attached) AttachThreadInput(me, other, false); }
    }

    /// <summary>Asks a window to close, exactly like its own close button (it may ask to save first).</summary>
    public static void Close(IntPtr hwnd) => Native.PostMessage(hwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);

    static readonly Dictionary<string, BitmapSource?> IconCache = new(StringComparer.OrdinalIgnoreCase);

    public static BitmapSource? Icon(WindowInfo w)
    {
        var key = w.AppUserModelId ?? w.ExePath ?? "";
        if (key.Length == 0) return null;
        if (IconCache.TryGetValue(key, out var cached)) return cached;
        BitmapSource? img = null;
        try
        {
            if (w.AppUserModelId is { } aumid) img = Shell.GetImage("shell:AppsFolder\\" + aumid, 64);
            if (img is null && w.ExePath is { } exe && File.Exists(exe)) img = Shell.GetImage(exe, 64);
        }
        catch { }
        IconCache[key] = img;
        return img;
    }

    // ───────── DWM thumbnails ─────────

    [StructLayout(LayoutKind.Sequential)]
    struct DWM_THUMBNAIL_PROPERTIES
    {
        public uint dwFlags;
        public Native.RECT rcDestination;
        public Native.RECT rcSource;
        public byte opacity;
        public int fVisible;
        public int fSourceClientAreaOnly;
    }
    [DllImport("dwmapi.dll")] static extern int DwmRegisterThumbnail(IntPtr dest, IntPtr src, out IntPtr thumb);
    [DllImport("dwmapi.dll")] static extern int DwmUnregisterThumbnail(IntPtr thumb);
    [DllImport("dwmapi.dll")] static extern int DwmUpdateThumbnailProperties(IntPtr thumb, ref DWM_THUMBNAIL_PROPERTIES props);
    [DllImport("dwmapi.dll")] static extern int DwmQueryThumbnailSourceSize(IntPtr thumb, out SIZE size);

    public static IntPtr RegisterThumbnail(IntPtr dest, IntPtr src) => DwmRegisterThumbnail(dest, src, out var t) == 0 ? t : IntPtr.Zero;
    public static void UnregisterThumbnail(IntPtr thumb) { if (thumb != IntPtr.Zero) DwmUnregisterThumbnail(thumb); }

    public static (int w, int h) ThumbnailSourceSize(IntPtr thumb) => DwmQueryThumbnailSourceSize(thumb, out var s) == 0 ? (s.cx, s.cy) : (0, 0);

    /// <summary>Places a thumbnail in the destination window's client area (physical pixels).</summary>
    public static void UpdateThumbnail(IntPtr thumb, int left, int top, int right, int bottom, byte opacity = 255, bool visible = true)
    {
        if (thumb == IntPtr.Zero) return;
        var p = new DWM_THUMBNAIL_PROPERTIES
        {
            dwFlags = 0x1 | 0x4 | 0x8 | 0x10,
            rcDestination = new Native.RECT { Left = left, Top = top, Right = right, Bottom = bottom },
            opacity = opacity,
            fVisible = visible ? 1 : 0,
            fSourceClientAreaOnly = 0,
        };
        DwmUpdateThumbnailProperties(thumb, ref p);
    }
}
