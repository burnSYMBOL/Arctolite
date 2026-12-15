using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace Arctolite.Services;

/// <summary>
/// Precision-touchpad support for the launcher window:
///  • two-finger horizontal scrolling (WM_MOUSEHWHEEL), which WPF does not surface on its own;
///  • three/four-finger swipes, read from the touchpad's raw HID contact reports (Raw Input).
/// Raw input only arrives while the launcher is the foreground window, so nothing is read the rest of the time.
/// Windows may also act on three-finger swipes itself (switch apps); the Touch gestures settings explain how to turn that off.
/// </summary>
public sealed class TouchpadService : IDisposable
{
    const int WM_INPUT = 0x00FF;
    const int WM_MOUSEHWHEEL = 0x020E;
    const uint RID_INPUT = 0x10000003;
    const uint RIDI_PREPARSEDDATA = 0x20000005;
    const uint RIM_TYPEHID = 2;
    const int HIDP_STATUS_SUCCESS = 0x00110000;
    const ushort PageDigitizer = 0x0D, PageGeneric = 0x01;
    const ushort UsageTouchpad = 0x05, UsageContactCount = 0x54, UsageContactId = 0x51, UsageTipSwitch = 0x42, UsageX = 0x30, UsageY = 0x31;

    [StructLayout(LayoutKind.Sequential)]
    struct RAWINPUTDEVICE { public ushort UsagePage, Usage; public uint Flags; public IntPtr Target; }
    [StructLayout(LayoutKind.Sequential)]
    struct RAWINPUTHEADER { public uint Type, Size; public IntPtr Device, WParam; }

    [DllImport("user32.dll", SetLastError = true)] static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] devices, uint count, uint size);
    [DllImport("user32.dll", SetLastError = true)] static extern uint GetRawInputData(IntPtr hRawInput, uint command, IntPtr data, ref uint size, uint headerSize);
    [DllImport("user32.dll", SetLastError = true, EntryPoint = "GetRawInputDeviceInfoW")] static extern uint GetRawInputDeviceInfo(IntPtr device, uint command, IntPtr data, ref uint size);
    [DllImport("hid.dll")] static extern int HidP_GetCaps(IntPtr preparsed, out HIDP_CAPS caps);
    [DllImport("hid.dll")] static extern int HidP_GetValueCaps(int reportType, IntPtr valueCaps, ref ushort length, IntPtr preparsed);
    [DllImport("hid.dll")] static extern int HidP_GetUsageValue(int reportType, ushort usagePage, ushort linkCollection, ushort usage, out uint value, IntPtr preparsed, IntPtr report, uint reportLength);
    [DllImport("hid.dll")] static extern int HidP_GetUsages(int reportType, ushort usagePage, ushort linkCollection, [Out] ushort[] usages, ref uint length, IntPtr preparsed, IntPtr report, uint reportLength);

    [StructLayout(LayoutKind.Sequential)]
    struct HIDP_CAPS
    {
        public ushort Usage, UsagePage, InputReportByteLength, OutputReportByteLength, FeatureReportByteLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)] public ushort[] Reserved;
        public ushort NumberLinkCollectionNodes, NumberInputButtonCaps, NumberInputValueCaps, NumberInputDataIndices,
            NumberOutputButtonCaps, NumberOutputValueCaps, NumberOutputDataIndices,
            NumberFeatureButtonCaps, NumberFeatureValueCaps, NumberFeatureDataIndices;
    }

    /// <summary>What we learned about one touchpad from its HID descriptor.</summary>
    sealed class Device : IDisposable
    {
        public IntPtr Preparsed;
        public readonly List<ushort> FingerCollections = new();
        public ushort CountCollection;
        public bool HasCount;
        public int MaxX = 1, MaxY = 1;
        public void Dispose() { if (Preparsed != IntPtr.Zero) { Marshal.FreeHGlobal(Preparsed); Preparsed = IntPtr.Zero; } }
    }

    readonly HwndSource _source;
    readonly Dictionary<IntPtr, Device?> _devices = new();
    bool _rawRegistered;

    // Three-finger gesture state (in touchpad fractions 0..1).
    int _frameExpected, _frameRead;
    readonly Dictionary<uint, (double x, double y)> _contacts = new();
    readonly HashSet<uint> _seenThisFrame = new();
    bool _gestureActive, _gestureFired;
    double _startX, _startY;

    /// <summary>Horizontal two-finger scroll delta (WHEEL_DELTA units; positive = fingers moving left → content to the next page).</summary>
    public event Action<int>? HorizontalScroll;
    /// <summary>Three-or-more-finger swipe: (dx, dy) sign of the dominant direction, e.g. (-1, 0) = fingers swiped left.</summary>
    public event Action<int, int>? MultiFingerSwipe;

    public bool Enabled { get; set; } = true;
    public bool ThreeFingerEnabled { get; set; } = true;
    public bool HasTouchpad { get; private set; }

    public TouchpadService(HwndSource source)
    {
        _source = source;
        _source.AddHook(Hook);
        try
        {
            var dev = new[] { new RAWINPUTDEVICE { UsagePage = PageDigitizer, Usage = UsageTouchpad, Flags = 0, Target = source.Handle } };
            _rawRegistered = RegisterRawInputDevices(dev, 1, (uint)Marshal.SizeOf<RAWINPUTDEVICE>());
            if (!_rawRegistered) Log.Warn("Touchpad raw input unavailable: " + Marshal.GetLastWin32Error());
        }
        catch (Exception ex) { Log.Warn("Touchpad raw input: " + ex.Message); }
    }

    IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        try
        {
            if (msg == WM_MOUSEHWHEEL)
            {
                if (!Enabled) return IntPtr.Zero;
                int delta = unchecked((short)((long)wParam >> 16));
                HorizontalScroll?.Invoke(delta);
                handled = true;
                return IntPtr.Zero;
            }
            if (msg == WM_INPUT && _rawRegistered)
            {
                if (Enabled && ThreeFingerEnabled) ReadRaw(lParam);
                // Do not mark handled: DefWindowProc must still run for WM_INPUT cleanup.
            }
        }
        catch (Exception ex)
        {
            // Never let touchpad parsing take the window down.
            Log.Error("Touchpad input", ex);
            _rawRegistered = false;
        }
        return IntPtr.Zero;
    }

    void ReadRaw(IntPtr hRaw)
    {
        uint headerSize = (uint)Marshal.SizeOf<RAWINPUTHEADER>();
        uint size = 0;
        if (GetRawInputData(hRaw, RID_INPUT, IntPtr.Zero, ref size, headerSize) != 0 || size == 0 || size > 64 * 1024) return;
        var buf = Marshal.AllocHGlobal((int)size);
        try
        {
            if (GetRawInputData(hRaw, RID_INPUT, buf, ref size, headerSize) != size) return;
            var header = Marshal.PtrToStructure<RAWINPUTHEADER>(buf);
            if (header.Type != RIM_TYPEHID) return;
            var dev = GetDevice(header.Device);
            if (dev is null) return;
            HasTouchpad = true;
            // RAWHID: DWORD dwSizeHid; DWORD dwCount; BYTE bRawData[dwSizeHid * dwCount]
            var hid = buf + (int)headerSize;
            uint sizeHid = (uint)Marshal.ReadInt32(hid);
            uint count = (uint)Marshal.ReadInt32(hid, 4);
            if (sizeHid == 0 || headerSize + 8 + (long)sizeHid * count > size) return;
            for (uint i = 0; i < count; i++)
                ProcessReport(dev, hid + 8 + (int)(i * sizeHid), sizeHid);
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    Device? GetDevice(IntPtr handle)
    {
        if (_devices.TryGetValue(handle, out var known)) return known;
        Device? dev = null;
        try { dev = Describe(handle); }
        catch (Exception ex) { Log.Warn("Touchpad descriptor: " + ex.Message); }
        _devices[handle] = dev;
        return dev;
    }

    static Device? Describe(IntPtr handle)
    {
        uint size = 0;
        GetRawInputDeviceInfo(handle, RIDI_PREPARSEDDATA, IntPtr.Zero, ref size);
        if (size == 0 || size > 1024 * 1024) return null;
        var dev = new Device { Preparsed = Marshal.AllocHGlobal((int)size) };
        if ((int)GetRawInputDeviceInfo(handle, RIDI_PREPARSEDDATA, dev.Preparsed, ref size) <= 0) { dev.Dispose(); return null; }
        if (HidP_GetCaps(dev.Preparsed, out var caps) != HIDP_STATUS_SUCCESS || caps.NumberInputValueCaps == 0) { dev.Dispose(); return null; }

        // HIDP_VALUE_CAPS is 72 bytes. Offsets: UsagePage 0, LinkCollection 6, IsRange 12, LogicalMax 44, UsageMin/Usage 56, UsageMax 58.
        const int Stride = 72;
        ushort n = caps.NumberInputValueCaps;
        var vc = Marshal.AllocHGlobal(Stride * n);
        try
        {
            if (HidP_GetValueCaps(0, vc, ref n, dev.Preparsed) != HIDP_STATUS_SUCCESS) { dev.Dispose(); return null; }
            for (int i = 0; i < n; i++)
            {
                var p = vc + i * Stride;
                ushort page = (ushort)Marshal.ReadInt16(p, 0);
                ushort link = (ushort)Marshal.ReadInt16(p, 6);
                bool isRange = Marshal.ReadByte(p, 12) != 0;
                int logicalMax = Marshal.ReadInt32(p, 44);
                ushort usageMin = (ushort)Marshal.ReadInt16(p, 56);
                ushort usageMax = isRange ? (ushort)Marshal.ReadInt16(p, 58) : usageMin;
                bool Has(ushort u) => u >= usageMin && u <= usageMax;
                if (page == PageDigitizer && Has(UsageContactCount)) { dev.HasCount = true; dev.CountCollection = link; }
                if (page == PageGeneric && Has(UsageX))
                {
                    if (!dev.FingerCollections.Contains(link)) dev.FingerCollections.Add(link);
                    if (logicalMax > dev.MaxX) dev.MaxX = logicalMax;
                }
                if (page == PageGeneric && Has(UsageY) && logicalMax > dev.MaxY) dev.MaxY = logicalMax;
            }
        }
        finally { Marshal.FreeHGlobal(vc); }
        if (!dev.HasCount || dev.FingerCollections.Count == 0) { dev.Dispose(); return null; }
        dev.FingerCollections.Sort();
        return dev;
    }

    readonly ushort[] _usageBuf = new ushort[32];

    long _lastReport;

    void ProcessReport(Device dev, IntPtr report, uint len)
    {
        // Reports stop while another window is in front; after a gap, start fresh so a stale gesture can't fire or stick.
        long now = Environment.TickCount64;
        if (now - _lastReport > 150) ResetGesture();
        _lastReport = now;
        // Contact count is only non-zero in the first report of a frame ("hybrid" reporting).
        if (HidP_GetUsageValue(0, PageDigitizer, dev.CountCollection, UsageContactCount, out var cc, dev.Preparsed, report, len) == HIDP_STATUS_SUCCESS && cc > 0)
        {
            _frameExpected = (int)Math.Min(cc, 10);
            _frameRead = 0;
            _seenThisFrame.Clear();
        }
        if (_frameExpected == 0) return;

        foreach (var link in dev.FingerCollections)
        {
            if (_frameRead >= _frameExpected) break;
            _frameRead++;
            if (HidP_GetUsageValue(0, PageDigitizer, link, UsageContactId, out var id, dev.Preparsed, report, len) != HIDP_STATUS_SUCCESS) id = link;
            uint n = (uint)_usageBuf.Length;
            bool tip = HidP_GetUsages(0, PageDigitizer, link, _usageBuf, ref n, dev.Preparsed, report, len) == HIDP_STATUS_SUCCESS
                       && _usageBuf.Take((int)n).Contains(UsageTipSwitch);
            if (!tip) { _contacts.Remove(id); continue; }
            HidP_GetUsageValue(0, PageGeneric, link, UsageX, out var x, dev.Preparsed, report, len);
            HidP_GetUsageValue(0, PageGeneric, link, UsageY, out var y, dev.Preparsed, report, len);
            _contacts[id] = (x / (double)dev.MaxX, y / (double)dev.MaxY);
            _seenThisFrame.Add(id);
        }

        if (_frameRead >= _frameExpected)
        {
            // Frame complete: forget contacts that were not reported (lifted).
            foreach (var stale in _contacts.Keys.Where(k => !_seenThisFrame.Contains(k)).ToList()) _contacts.Remove(stale);
            OnFrame();
            _frameExpected = 0;
        }
    }

    void OnFrame()
    {
        int fingers = _contacts.Count;
        if (fingers >= 3)
        {
            double cx = _contacts.Values.Average(c => c.x), cy = _contacts.Values.Average(c => c.y);
            if (!_gestureActive) { _gestureActive = true; _gestureFired = false; _startX = cx; _startY = cy; return; }
            if (_gestureFired) return;
            double dx = cx - _startX, dy = cy - _startY;
            // Fire mid-gesture once the fingers have travelled ~12% of the pad, so it feels immediate.
            if (Math.Abs(dx) > 0.12 && Math.Abs(dx) > Math.Abs(dy) * 1.3) { _gestureFired = true; MultiFingerSwipe?.Invoke(Math.Sign(dx), 0); }
            else if (Math.Abs(dy) > 0.15 && Math.Abs(dy) > Math.Abs(dx) * 1.3) { _gestureFired = true; MultiFingerSwipe?.Invoke(0, Math.Sign(dy)); }
        }
        else _gestureActive = false;
    }

    void ResetGesture()
    {
        _contacts.Clear();
        _seenThisFrame.Clear();
        _frameExpected = _frameRead = 0;
        _gestureActive = _gestureFired = false;
    }

    public void Dispose()
    {
        _source.RemoveHook(Hook);
        foreach (var d in _devices.Values) d?.Dispose();
        _devices.Clear();
    }
}
