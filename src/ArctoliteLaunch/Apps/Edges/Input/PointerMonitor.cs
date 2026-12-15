using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Arctolite.Core.Apps.Input;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Edges.Input;

/// <summary>
/// Tells what kind of pointer the user last pressed with, in any app, so the keyboard can open only for text fields
/// that were tapped with a finger or pen. Raw input (RIDEV_INPUTSINK, on its own thread: it never touches the UI
/// thread or delays anyone's input; not a hook) from mice (button presses only) and from touchscreens and pens
/// (HID digitizers; a pen only counts while its tip is down, not while it hovers). Mouse messages Windows makes up
/// from touch carry the MI_WP_SIGNATURE in their extra info and are not counted as a mouse.
/// When a touch/pen contact ends, <see cref="TapEnded"/> reports where (the cursor follows touch), so tapping a field
/// that already has focus can open the keyboard too.
/// Arctolite's own windows are also watched through WPF's InputManager, which knows the exact point of each touch.
/// All events are raised on the UI thread with Environment.TickCount64 times.
/// </summary>
internal sealed class PointerMonitor
{
    public static PointerMonitor Instance { get; } = new();

    /// <summary>A press: mouse button, touch or pen contact (at most every 100 ms during a long contact).</summary>
    public event Action<InputSource, long>? Pressed;
    /// <summary>A touch/pen press in one of our own windows at a screen point (physical pixels).</summary>
    public event Action<InputSource, Point, long>? OwnPressed;
    /// <summary>A touch/pen contact ended: kind, screen point (null: unknown), when it began, when it ended.</summary>
    public event Action<InputSource, Point?, long, long>? TapEnded;

    readonly HashSet<object> _users = new();
    Thread? _thread;
    Dispatcher? _raw;
    HwndSource? _src;
    Dispatcher? _ui;

    /// <param name="mouse">
    /// 3.22.2: this user needs mouse presses too (the keyboard's auto-show). Only then is the mouse watched: every mouse
    /// move anywhere on the PC (hundreds a second) used to reach this thread even when only touch was wanted.
    /// </param>
    public void Use(object user, bool mouse = false)
    {
        _ui ??= Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;
        if (mouse && _mouseUsers.Add(user) && _thread is not null) UpdateMouse();
        if (!_users.Add(user) || _thread is not null) return;
        HookOwnInput();
        var ready = new ManualResetEventSlim();
        _thread = new Thread(() =>
        {
            _raw = Dispatcher.CurrentDispatcher;
            Platform.Eco.MarkCritical(ThreadPriority.AboveNormal); // 3.19: input stays prompt in efficiency mode
            try { Register(); } catch (Exception ex) { Log.Warn("Pointer raw input: " + ex.Message); }
            ready.Set();
            Dispatcher.Run();
        }) { IsBackground = true, Name = "Arctolite pointer kind" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        ready.Wait(2000);
    }

    readonly HashSet<object> _mouseUsers = new();
    bool _mouseOn;

    /// <summary>3.22.2: watches the mouse only while a user needs it (raw input registrations are per process: any thread).</summary>
    void UpdateMouse()
    {
        try
        {
            var src = _src;
            bool want = _mouseUsers.Count > 0 && src is not null;
            if (want == _mouseOn) return;
            var d = new RAWINPUTDEVICE { usUsagePage = PageGeneric, usUsage = UsageMouse, dwFlags = want ? RIDEV_INPUTSINK : RIDEV_REMOVE, hwndTarget = want ? src!.Handle : IntPtr.Zero };
            if (RegisterRawInputDevices(new[] { d }, 1, (uint)Marshal.SizeOf<RAWINPUTDEVICE>())) _mouseOn = want;
        }
        catch (Exception ex) { Log.Info("Pointer raw mouse: " + ex.Message); }
    }

    public void Release(object user)
    {
        bool hadMouse = _mouseUsers.Remove(user);
        if (!_users.Remove(user)) return;
        if (_users.Count > 0) { if (hadMouse) UpdateMouse(); return; }
        _mouseOn = false;
        UnhookOwnInput();
        var raw = _raw;
        var src = _src;
        _thread = null;
        _raw = null;
        _src = null;
        // Removed here, not on the old thread: a quick stop-then-start must not drop the new thread's registration.
        try
        {
            var dev = Devices(RIDEV_REMOVE, IntPtr.Zero);
            foreach (var d in dev) RegisterRawInputDevices(new[] { d }, 1, (uint)Marshal.SizeOf<RAWINPUTDEVICE>());
        }
        catch { }
        raw?.BeginInvoke(() =>
        {
            src?.Dispose();
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        });
    }

    // ───────── raw input (own thread) ─────────

    const ushort PageGeneric = 1, UsageMouse = 2, PageDigitizer = 0x0D, UsageDigitizer = 1, UsagePen = 2, UsageTouchScreen = 4;
    const ushort UsageTipSwitch = 0x42, UsageEraser = 0x45;
    const uint RIDEV_INPUTSINK = 0x100, RIDEV_REMOVE = 0x1, RID_INPUT = 0x10000003, RIM_TYPEMOUSE = 0, RIM_TYPEHID = 2;
    const uint RIDI_PREPARSEDDATA = 0x20000005, RIDI_DEVICEINFO = 0x2000000b;
    const int WM_INPUT = 0x00FF;
    const ushort MouseDownFlags = 0x0001 | 0x0004 | 0x0010 | 0x0040 | 0x0100;
    const int HIDP_STATUS_SUCCESS = 0x00110000;

    [StructLayout(LayoutKind.Sequential)]
    struct RAWINPUTDEVICE { public ushort usUsagePage, usUsage; public uint dwFlags; public IntPtr hwndTarget; }
    [StructLayout(LayoutKind.Sequential)]
    struct RAWINPUTHEADER { public uint dwType, dwSize; public IntPtr hDevice, wParam; }

    [DllImport("user32.dll", SetLastError = true)] static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] devices, uint n, uint size);
    [DllImport("user32.dll")] static extern uint GetRawInputData(IntPtr hRaw, uint cmd, IntPtr data, ref uint size, uint headerSize);
    [DllImport("user32.dll", EntryPoint = "GetRawInputDeviceInfoW")] static extern uint GetRawInputDeviceInfo(IntPtr device, uint cmd, IntPtr data, ref uint size);
    [DllImport("hid.dll")] static extern int HidP_GetUsages(int reportType, ushort usagePage, ushort linkCollection, [Out] ushort[] usages, ref uint length, IntPtr preparsed, IntPtr report, uint reportLength);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out InputNative.POINT p);
    [DllImport("user32.dll")] static extern IntPtr GetMessageExtraInfo();

    static RAWINPUTDEVICE[] Devices(uint flags, IntPtr target) => new[]
    {
        new RAWINPUTDEVICE { usUsagePage = PageGeneric, usUsage = UsageMouse, dwFlags = flags, hwndTarget = target },
        new RAWINPUTDEVICE { usUsagePage = PageDigitizer, usUsage = UsageTouchScreen, dwFlags = flags, hwndTarget = target },
        new RAWINPUTDEVICE { usUsagePage = PageDigitizer, usUsage = UsagePen, dwFlags = flags, hwndTarget = target },
        new RAWINPUTDEVICE { usUsagePage = PageDigitizer, usUsage = UsageDigitizer, dwFlags = flags, hwndTarget = target },
    };

    void Register()
    {
        _src = new HwndSource(new HwndSourceParameters("Arctolite pointer kind") { ParentWindow = new IntPtr(-3) /* HWND_MESSAGE */, Width = 0, Height = 0, WindowStyle = 0 });
        _src.AddHook(Hook);
        var dev = Devices(RIDEV_INPUTSINK, _src.Handle);
        // One at a time: a PC without a pen still gets the rest. 3.22.2: the mouse only when a user needs it.
        foreach (var d in dev)
        {
            if (d.usUsagePage == PageGeneric && d.usUsage == UsageMouse) continue;
            if (!RegisterRawInputDevices(new[] { d }, 1, (uint)Marshal.SizeOf<RAWINPUTDEVICE>()))
                Log.Info($"Pointer raw input {d.usUsagePage:x}/{d.usUsage:x}: error {Marshal.GetLastWin32Error()}");
        }
        UpdateMouse();
        _endTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(150), DispatcherPriority.Normal, (_, _) => ContactEnded(), Dispatcher.CurrentDispatcher);
        _endTimer.Stop();
    }

    sealed class Device { public InputSource Kind; public IntPtr Preparsed; }
    readonly Dictionary<IntPtr, Device?> _devices = new(); // kept for the process (a few entries); one raw thread at a time
    readonly object _rawLock = new();
    DispatcherTimer? _endTimer;
    InputSource _contactKind;
    long _contactStart, _lastContact, _lastPosted;
    bool _inContact;

    IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WM_INPUT) return IntPtr.Zero;
        try { lock (_rawLock) Read(lParam); }
        catch (Exception ex) { Log.Info("Pointer raw input: " + ex.Message); }
        return IntPtr.Zero; // DefWindowProc still runs (WM_INPUT clean-up)
    }

    IntPtr _buf;
    int _bufSize;

    void Read(IntPtr hRaw)
    {
        uint headerSize = (uint)Marshal.SizeOf<RAWINPUTHEADER>();
        uint size = 0;
        if (GetRawInputData(hRaw, RID_INPUT, IntPtr.Zero, ref size, headerSize) != 0 || size < headerSize || size > 16 * 1024) return;
        if (_bufSize < size)
        {
            if (_buf != IntPtr.Zero) Marshal.FreeHGlobal(_buf);
            _bufSize = (int)Math.Max(size, 256);
            _buf = Marshal.AllocHGlobal(_bufSize);
        }
        if (GetRawInputData(hRaw, RID_INPUT, _buf, ref size, headerSize) == uint.MaxValue) return;
        var head = Marshal.PtrToStructure<RAWINPUTHEADER>(_buf);
        long now = Environment.TickCount64;
        var body = _buf + (int)headerSize;
        if (head.dwType == RIM_TYPEMOUSE)
        {
            // RAWMOUSE: usFlags(2) pad(2) usButtonFlags(2) usButtonData(2) ulRawButtons(4) lLastX(4) lLastY(4) ulExtraInformation(4)
            if (size < headerSize + 24 || head.hDevice == IntPtr.Zero) return; // injected / made up
            ushort buttons = (ushort)Marshal.ReadInt16(body, 4);
            uint extra = (uint)Marshal.ReadInt32(body, 20);
            if ((buttons & MouseDownFlags) == 0) return;
            if ((extra & 0xFFFFFF00) == 0xFF515700) return; // promoted from touch or pen: the digitizer already told us
            Post(InputSource.Mouse, now);
            return;
        }
        if (head.dwType != RIM_TYPEHID) return;
        var dev = DeviceFor(head.hDevice);
        if (dev is null) return;
        uint sizeHid = (uint)Marshal.ReadInt32(body), count = (uint)Marshal.ReadInt32(body, 4);
        if (sizeHid == 0 || headerSize + 8 + (long)sizeHid * count > size) return;
        bool contact = dev.Kind == InputSource.Touch; // touchscreens only report while touched (the lift too)
        if (!contact)
            for (uint i = 0; i < count && !contact; i++)
                contact = TipDown(dev, body + 8 + (int)(i * sizeHid), sizeHid);
        if (!contact) return;
        if (!_inContact || dev.Kind != _contactKind)
        {
            _inContact = true;
            _contactKind = dev.Kind;
            _contactStart = now;
            _contactOwnFg = OwnForeground(); // 3.20.2: for TouchHealth
            _lastPosted = 0;
            try { RawContactStarted?.Invoke(); } catch { } // 3.21: Edges' bands stop letting the mouse through
        }
        _lastContact = now;
        if (now - _lastPosted >= 100) { _lastPosted = now; Post(dev.Kind, now); }
        _endTimer?.Stop();
        _endTimer?.Start();
    }

    /// <summary>Whether a pen report has its tip (or eraser) on the screen; a hovering pen doesn't count.</summary>
    static bool TipDown(Device dev, IntPtr report, uint length)
    {
        if (dev.Preparsed == IntPtr.Zero) return true;
        var usages = new ushort[16];
        uint n = (uint)usages.Length;
        int status = HidP_GetUsages(0 /* HidP_Input */, PageDigitizer, 0, usages, ref n, dev.Preparsed, report, length);
        if (status != HIDP_STATUS_SUCCESS) return true; // can't tell: count it
        for (int i = 0; i < n && i < usages.Length; i++)
            if (usages[i] is UsageTipSwitch or UsageEraser) return true;
        return false;
    }

    Device? DeviceFor(IntPtr h)
    {
        if (_devices.TryGetValue(h, out var known)) return known;
        Device? dev = null;
        var info = Marshal.AllocHGlobal(32);
        try
        {
            // RID_DEVICE_INFO: cbSize(4) dwType(4) then RID_DEVICE_INFO_HID: vendor(4) product(4) version(4) usUsagePage(2) usUsage(2)
            Marshal.WriteInt32(info, 32);
            uint size = 32;
            if (GetRawInputDeviceInfo(h, RIDI_DEVICEINFO, info, ref size) != uint.MaxValue && (uint)Marshal.ReadInt32(info, 4) == RIM_TYPEHID)
            {
                ushort page = (ushort)Marshal.ReadInt16(info, 20), usage = (ushort)Marshal.ReadInt16(info, 22);
                if (page == PageDigitizer && usage is UsageTouchScreen or UsagePen or UsageDigitizer)
                {
                    dev = new Device { Kind = usage == UsageTouchScreen ? InputSource.Touch : InputSource.Pen };
                    if (dev.Kind == InputSource.Pen)
                    {
                        uint psize = 0;
                        GetRawInputDeviceInfo(h, RIDI_PREPARSEDDATA, IntPtr.Zero, ref psize);
                        if (psize is > 0 and < 64 * 1024)
                        {
                            var p = Marshal.AllocHGlobal((int)psize);
                            if (GetRawInputDeviceInfo(h, RIDI_PREPARSEDDATA, p, ref psize) == uint.MaxValue) Marshal.FreeHGlobal(p);
                            else dev.Preparsed = p;
                        }
                    }
                }
            }
        }
        catch { }
        finally { Marshal.FreeHGlobal(info); }
        _devices[h] = dev;
        return dev;
    }

    void ContactEnded()
    {
        lock (_rawLock) EndContact();
    }

    void EndContact()
    {
        _endTimer?.Stop();
        if (!_inContact) return;
        _inContact = false;
        Point? at = GetCursorPos(out var p) ? new Point(p.X, p.Y) : null; // touch and pen move the cursor
        var kind = _contactKind;
        long start = _contactStart, end = _lastContact;
        bool ownFg = _contactOwnFg && OwnForeground();
        _ui?.BeginInvoke(() =>
        {
            Pressed?.Invoke(kind, end); // the lift is the latest input
            TapEnded?.Invoke(kind, at, start, end);
            if (kind == InputSource.Touch) RawTouchEnded?.Invoke(at, start, end, ownFg);
        });
    }

    bool _contactOwnFg;

    /// <summary>
    /// 3.20.2: a finger lifted, as the touchscreen itself reported it (whatever window was under it): screen point,
    /// start, end, and whether an Arctolite window was in front when it began and when it ended. For TouchHealth.
    /// </summary>
    public event Action<Point?, long, long, bool>? RawTouchEnded;

    /// <summary>3.21: a touch or pen contact began anywhere on screen (raised on the raw input thread: keep it quick).</summary>
    public event Action? RawContactStarted;

    /// <summary>3.20.2: when one of Arctolite's own windows last received a press (touch, pen or mouse), TickCount64.</summary>
    public long LastOwnPress { get; private set; } = long.MinValue / 2;

    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);

    static bool OwnForeground()
    {
        try
        {
            var h = GetForegroundWindow();
            if (h == IntPtr.Zero) return false;
            GetWindowThreadProcessId(h, out var pid);
            return pid == (uint)Environment.ProcessId;
        }
        catch { return false; }
    }

    void Post(InputSource kind, long at) => _ui?.BeginInvoke(() => Pressed?.Invoke(kind, at));

    // ───────── our own windows (UI thread) ─────────

    bool _ownHooked;
    long _ownDownAt;
    InputSource _ownKind;

    void HookOwnInput()
    {
        if (_ownHooked) return;
        try { InputManager.Current.PostProcessInput += OwnInput; _ownHooked = true; }
        catch (Exception ex) { Log.Info("Pointer own input: " + ex.Message); }
    }

    void UnhookOwnInput()
    {
        if (!_ownHooked) return;
        try { InputManager.Current.PostProcessInput -= OwnInput; } catch { }
        _ownHooked = false;
    }

    void OwnInput(object? sender, ProcessInputEventArgs e)
    {
        try
        {
            var input = e.StagingItem.Input;
            var ev = input.RoutedEvent;
            if (ev == Stylus.PreviewStylusDownEvent || ev == Mouse.PreviewMouseDownEvent || ev == UIElement.PreviewTouchDownEvent)
                LastOwnPress = Environment.TickCount64;
            if (ev == Stylus.PreviewStylusDownEvent && input is StylusEventArgs sd)
            {
                var kind = sd.StylusDevice?.TabletDevice?.Type == TabletDeviceType.Touch ? InputSource.Touch : InputSource.Pen;
                OwnDown(kind, ScreenPoint(sd.StylusDevice?.ActiveSource, r => sd.GetPosition(r)));
            }
            else if (ev == Stylus.PreviewStylusUpEvent && input is StylusEventArgs su)
            {
                OwnUp(ScreenPoint(su.StylusDevice?.ActiveSource, r => su.GetPosition(r)));
            }
            else if (ev == Mouse.PreviewMouseDownEvent && input is MouseButtonEventArgs md && md.StylusDevice is null)
            {
                // With WPF's touch support off, touch arrives as mouse messages marked by Windows (MI_WP_SIGNATURE).
                long extra = GetMessageExtraInfo().ToInt64();
                if ((extra & 0xFFFFFF00) == 0xFF515700)
                    OwnDown((extra & 0x80) != 0 ? InputSource.Touch : InputSource.Pen, ScreenPoint(md.MouseDevice.ActiveSource, r => md.GetPosition(r)));
                else
                    Pressed?.Invoke(InputSource.Mouse, Environment.TickCount64);
            }
            else if (ev == Mouse.PreviewMouseUpEvent && input is MouseButtonEventArgs mu && mu.StylusDevice is null && _ownDownAt != 0)
            {
                OwnUp(ScreenPoint(mu.MouseDevice.ActiveSource, r => mu.GetPosition(r)));
            }
        }
        catch { /* never break input processing */ }
    }

    void OwnDown(InputSource kind, Point? at)
    {
        long now = Environment.TickCount64;
        _ownDownAt = now;
        _ownKind = kind;
        if (at is { } p) OwnPressed?.Invoke(kind, p, now);
        else Pressed?.Invoke(kind, now);
    }

    void OwnUp(Point? at)
    {
        if (_ownDownAt == 0) return;
        long start = _ownDownAt;
        _ownDownAt = 0;
        TapEnded?.Invoke(_ownKind, at, start, Environment.TickCount64);
    }

    static Point? ScreenPoint(PresentationSource? source, Func<IInputElement, Point> position)
    {
        if (source?.RootVisual is not UIElement root) return null;
        try { return root.PointToScreen(position(root)); } // physical pixels, like UI Automation's bounds
        catch { return null; }
    }
}
