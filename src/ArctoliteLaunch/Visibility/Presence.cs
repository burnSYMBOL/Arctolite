using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Arctolite.Core.Visibility;
using Arctolite.Services;
using Microsoft.Win32;

namespace Arctolite.UI.Seen;

/// <summary>
/// Whether anybody can see a window right now, so visuals can stop working while nobody can (3.17).
///
/// <code>
/// var p = Presence.For(window);       // one per window, created on first use, gone when the window closes
/// if (p.IsSeen) …                     // shown, not minimised, not cloaked (other virtual desktop), not fully covered,
///                                     // display on and session unlocked
/// p.Changed += (_, _) => …p.IsSeen…   // raised on the window's UI thread whenever IsSeen flips
/// </code>
///
/// Everything is event-driven, nothing polls: WPF's IsVisible/StateChanged, WinEvents (the app's shared set in
/// Platform.WinEventHub since 3.18: foreground, move/size end,
/// minimise, show/hide, cloak/uncloak; location changes only while a window is covered), power-setting notifications
/// (display state, energy saver) and SystemEvents.SessionSwitch. The decision itself is
/// <see cref="PresencePolicy"/> (Core, unit-tested). When anything can't be read the answer is "seen" (keep animating:
/// the 3.16.3 behaviour), and Settings › Advanced › Compatibility rendering turns pausing off entirely.
///
/// For elements (a widget on a hidden page, a view in a closed tab) use <see cref="PresenceWatch"/>, and for animation
/// loops <see cref="FrameLoop"/> (CompositionTarget.Rendering) or <see cref="PresenceTimers"/> (DispatcherTimer).
/// Battery saver isn't "unseen": read <see cref="EnergySaver"/> / <see cref="EnergySaverChanged"/> if you want it.
/// </summary>
public sealed class Presence
{
    // ───────── public API ─────────

    /// <summary>The presence of <paramref name="window"/> (made on first use; call on the window's UI thread).</summary>
    public static Presence For(Window window)
    {
        lock (Gate)
        {
            foreach (var p in All) if (ReferenceEquals(p.Window, window)) return p;
            var n = new Presence(window);
            All.Add(n);
            return n;
        }
    }

    /// <summary>The presence of the window that holds <paramref name="d"/>, or null (not in a window yet, or a popup).</summary>
    public static Presence? Of(DependencyObject d) => Window.GetWindow(d) is { } w ? For(w) : null;

    /// <summary>True when somebody can see the window.</summary>
    public bool IsSeen { get; private set; } = true;

    /// <summary>Why it can't be seen ("minimised", "covered by other windows" …), or null.</summary>
    public string? Reason { get; private set; }

    /// <summary>Raised (on the window's UI thread) whenever <see cref="IsSeen"/> changes.</summary>
    public event EventHandler? Changed;

    public Window Window { get; }

    /// <summary>Settings › Advanced › Compatibility rendering: never pause anything (set from Theme.Apply).</summary>
    public static bool Compatibility
    {
        get => _compat;
        set { if (_compat == value) return; _compat = value; Log.Note("Presence: compatibility rendering " + (value ? "on (nothing pauses)" : "off")); RefreshAll(); RaiseSystem(); }
    }

    /// <summary>Windows' battery/energy saver is on (from power notifications; false until known).</summary>
    public static bool EnergySaver => _saverLegacy || _saverNew;

    /// <summary>Raised when <see cref="EnergySaver"/> changes.</summary>
    public static event EventHandler? EnergySaverChanged;

    public static bool DisplayOff => _displayOff;
    public static bool SessionLocked => _locked;

    /// <summary>
    /// Raised on the main UI thread when the display turns off or on, the session locks or unlocks, battery/energy saver
    /// changes or the power source changes. One listener for the whole app (GlowWatch uses it too): no second
    /// message-only window and no second set of power registrations.
    /// </summary>
    public static event Action? SystemChanged;

    /// <summary>True once at least one power-setting notification is registered (otherwise listeners should poll).</summary>
    public static bool PowerEventsInstalled { get; private set; }

    /// <summary>Installs the app-wide hooks now (idempotent; call on the UI thread).</summary>
    public static void EnsureGlobalInstalled() => EnsureGlobal(Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher);

    /// <summary>
    /// 3.20.3: "the PC is locked" or "the display is off" can only be wrong now (a press reached one of Arctolite's
    /// windows, or Windows itself says the session is unlocked): forget it, so nothing stays paused after a wake whose
    /// unlock or display-on notification never arrived. UI thread. Logs once per heal.
    /// </summary>
    public static void Heal(string why, bool display = true)
    {
        try
        {
            bool was = _locked || (display && _displayOff);
            if (!was) return;
            Log.Note($"Presence: {why}; no longer treating the PC as {(_locked ? "locked" : "with the display off")}");
            _locked = false;
            if (display) _displayOff = false;
            RefreshAll();
            RaiseSystem();
        }
        catch (Exception ex) { Log.Warn("Presence heal: " + ex.Message); }
    }

    /// <summary>A press on one of Arctolite's windows proves the session is unlocked and the display on.</summary>
    static void OnInput(object? sender, System.Windows.Input.ProcessInputEventArgs e)
    {
        if (!_locked && !_displayOff) return; // the usual case: one bool test per input event
        try
        {
            var r = e.StagingItem.Input.RoutedEvent;
            if (r == System.Windows.Input.Mouse.PreviewMouseDownEvent || r == UIElement.PreviewTouchDownEvent
                || r == System.Windows.Input.Stylus.PreviewStylusDownEvent)
                Heal("a press reached " + Brand.Name);
        }
        catch { }
    }

    static void RaiseSystem()
    {
        var d = _hookDispatcher;
        if (d is not null && !d.CheckAccess()) { d.BeginInvoke(RaiseSystem, DispatcherPriority.Background); return; }
        try { SystemChanged?.Invoke(); } catch (Exception ex) { Log.Warn("Presence system listener: " + ex.Message); }
    }

    // ───────── per window ─────────

    static readonly object Gate = new();
    static readonly List<Presence> All = new();
    static bool _compat, _displayOff, _locked, _saverLegacy, _saverNew;

    IntPtr _hwnd;
    bool _cloaked, _covered;

    Presence(Window w)
    {
        Window = w;
        EnsureGlobal(w.Dispatcher);
        w.IsVisibleChanged += (_, _) => { Requery(); CoverSoon(); };
        w.StateChanged += (_, _) => { Requery(); CoverSoon(); };
        w.LocationChanged += (_, _) => CoverSoon();
        w.SizeChanged += (_, _) => CoverSoon();
        w.SourceInitialized += (_, _) => { _hwnd = Handle(w); Requery(); };
        w.Closed += (_, _) =>
        {
            lock (Gate) All.Remove(this);
            if (IsSeen) { IsSeen = false; Reason = PresencePolicy.HiddenReason; Raise(); }
        };
        _hwnd = Handle(w);
        Requery();
    }

    static IntPtr Handle(Window w) { try { return new WindowInteropHelper(w).Handle; } catch { return IntPtr.Zero; } }

    PresenceFacts Facts() => new()
    {
        Shown = Window.IsVisible,
        Minimized = Window.WindowState == WindowState.Minimized,
        Cloaked = _cloaked,
        Covered = _covered,
        DisplayOff = _displayOff,
        SessionLocked = _locked,
        Compatibility = _compat,
    };

    /// <summary>Re-reads the window's cloak state and re-decides.</summary>
    void Requery()
    {
        // Runs from constructors and SourceInitialized (the launcher's start-up): never let it throw.
        try
        {
            if (_hwnd == IntPtr.Zero) _hwnd = Handle(Window);
            try { _cloaked = _hwnd != IntPtr.Zero && Win.IsCloaked(_hwnd); } catch { _cloaked = false; }
            if (!Window.IsVisible || Window.WindowState == WindowState.Minimized) _covered = false;
            Decide();
        }
        catch (Exception ex) { Log.Warn("Presence: " + ex.Message); }
    }

    void Decide()
    {
        var why = PresencePolicy.WhyUnseen(Facts());
        bool seen = why is null;
        Reason = why;
        if (seen == IsSeen) return;
        IsSeen = seen;
        Log.Info($"Presence: {Window.GetType().Name} {(seen ? "seen" : "unseen (" + why + ")")}");
        Raise();
    }

    void Raise()
    {
        try { Changed?.Invoke(this, EventArgs.Empty); }
        catch (Exception ex) { Log.Warn("Presence listener: " + ex.Message); }
    }

    void Do(Action a)
    {
        if (Window.Dispatcher.CheckAccess()) a();
        else Window.Dispatcher.BeginInvoke(a, DispatcherPriority.Background);
    }

    static void RefreshAll()
    {
        Presence[] list;
        lock (Gate) list = All.ToArray();
        foreach (var p in list) p.Do(p.Decide);
        ScheduleCover();
    }

    // ───────── covered ─────────

    void CoverSoon() => ScheduleCover();

    /// <summary>Whether opaque windows above ours hide all of it (cheap: walks the z-order above ours once).</summary>
    void CheckCovered()
    {
        bool covered = false;
        try
        {
            if (!_compat && _hwnd != IntPtr.Zero && Window.IsVisible && Window.WindowState != WindowState.Minimized && !_cloaked)
                covered = Win.IsCovered(_hwnd);
        }
        catch (Exception ex) { Log.Warn("Presence cover check: " + ex.Message); covered = false; }
        if (covered == _covered) return;
        _covered = covered;
        Decide();
    }

    static DispatcherTimer? _coverDebounce;
    static Dispatcher? _hookDispatcher;
    static bool _locationHooked;

    /// <summary>One cover check for every window ~150 ms after the last event (a one-shot, never a polling timer).</summary>
    static void ScheduleCover()
    {
        var d = _hookDispatcher;
        if (d is null) return;
        if (!d.CheckAccess()) { d.BeginInvoke(ScheduleCover, DispatcherPriority.Background); return; }
        if (_coverDebounce is null)
        {
            _coverDebounce = new DispatcherTimer(DispatcherPriority.Background, d) { Interval = TimeSpan.FromMilliseconds(150) };
            _coverDebounce.Tick += (_, _) => { _coverDebounce!.Stop(); CheckAllCovered(); };
        }
        // A steady stream of events (a window being dragged) still gets a check at least every ~450 ms.
        long now = Environment.TickCount64;
        if (_coverDebounce.IsEnabled && now - _coverPendingSince > 300) return;
        if (!_coverDebounce.IsEnabled) _coverPendingSince = now;
        _coverDebounce.Stop();
        _coverDebounce.Start();
    }

    static long _coverPendingSince;

    static void CheckAllCovered()
    {
        Presence[] list;
        lock (Gate) list = All.ToArray();
        bool anyCovered = false;
        foreach (var p in list)
        {
            if (p.Window.Dispatcher.CheckAccess()) p.CheckCovered();
            else p.Window.Dispatcher.BeginInvoke(p.CheckCovered, DispatcherPriority.Background);
            anyCovered |= p._covered;
        }
        // Location changes are only needed to notice a covering window moving away; skip them otherwise.
        SetLocationHook(anyCovered);
    }

    // ───────── global hooks ─────────

    static bool _globalDone;
    static HwndSource? _msgWindow;
    static IDisposable? _locationToken;

    static void EnsureGlobal(Dispatcher d)
    {
        if (_globalDone) return;
        _globalDone = true;
        // The hooks and the message window live on the app's main UI thread (it outlives any helper-thread window).
        var ui = Application.Current?.Dispatcher ?? d;
        _hookDispatcher = ui;
        if (ui.CheckAccess()) Install(ui);
        else ui.BeginInvoke(() => Install(ui));
    }

    static void Install(Dispatcher d)
    {
        try
        {
            // 3.18: the hooks are the app's shared set (Platform.WinEventHub), not Presence's own.
            Platform.WinEventHub.EnsureInstalled();
            Platform.WinEventHub.Event += OnWinEvent;
        }
        catch (Exception ex) { Log.Note("Presence: window events unavailable: " + ex.Message); }

        try
        {
            _msgWindow = new HwndSource(new HwndSourceParameters("ArctolitePresence") { ParentWindow = new IntPtr(-3) /* HWND_MESSAGE */, WindowStyle = 0 });
            _msgWindow.AddHook(MsgHook);
            foreach (var g in new[] { Win.GUID_CONSOLE_DISPLAY_STATE, Win.GUID_POWER_SAVING_STATUS, Win.GUID_ENERGY_SAVER_STATUS, Win.GUID_ACDC_POWER_SOURCE })
            {
                var guid = g;
                // GUID_ENERGY_SAVER_STATUS is Windows 11 24H2+: missing (zero) elsewhere.
                if (Win.RegisterPowerSettingNotification(_msgWindow.Handle, ref guid, 0 /* DEVICE_NOTIFY_WINDOW_HANDLE */) != IntPtr.Zero)
                    PowerEventsInstalled = true;
            }
        }
        catch (Exception ex) { Log.Note("Presence: power notifications unavailable: " + ex.Message); }

        try { System.Windows.Input.InputManager.Current.PostProcessInput += OnInput; }
        catch (Exception ex) { Log.Note("Presence: input check unavailable: " + ex.Message); }

        try
        {
            SystemEvents.SessionSwitch += OnSessionSwitch;
            d.ShutdownStarted += (_, _) => Shutdown();
        }
        catch (Exception ex) { Log.Note("Presence: session events unavailable: " + ex.Message); }
    }

    static void Shutdown()
    {
        try
        {
            Platform.WinEventHub.Event -= OnWinEvent;
            SetLocationHook(false);
            SystemEvents.SessionSwitch -= OnSessionSwitch;
            System.Windows.Input.InputManager.Current.PostProcessInput -= OnInput;
        }
        catch { }
    }

    static void SetLocationHook(bool on)
    {
        try
        {
            if (on == _locationHooked) return;
            if (on) _locationToken = Platform.WinEventHub.RequireLocation();
            else { _locationToken?.Dispose(); _locationToken = null; }
            _locationHooked = on;
        }
        catch (Exception ex) { Log.Warn("Presence location hook: " + ex.Message); }
    }

    static void OnWinEvent(uint ev, IntPtr hwnd, int idObject, int idChild)
    {
        // Only whole windows (not carets, cursors, menus' items …).
        if (idObject != 0 /* OBJID_WINDOW */ || idChild != 0 || hwnd == IntPtr.Zero) return;
        // The shared hub may also carry create/destroy/name changes (while the window list needs them): not ours.
        if (ev is Core.Visibility.WinEventIds.EVENT_OBJECT_CREATE or Core.Visibility.WinEventIds.EVENT_OBJECT_DESTROY or Core.Visibility.WinEventIds.EVENT_OBJECT_NAMECHANGE) return;
        try
        {
            if (ev is Win.EVENT_OBJECT_CLOAKED or Win.EVENT_OBJECT_UNCLOAKED)
            {
                Presence[] list;
                lock (Gate) list = All.ToArray();
                foreach (var p in list) if (p._hwnd == hwnd) p.Do(p.Requery);
            }
            if ((ev is Win.EVENT_OBJECT_SHOW or Win.EVENT_OBJECT_HIDE or Win.EVENT_OBJECT_LOCATIONCHANGE) && !Win.IsTopLevel(hwnd)) return;
            lock (Gate) if (All.Count == 0) return;
            ScheduleCover();
        }
        catch { }
    }

    static IntPtr MsgHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != 0x0218 /* WM_POWERBROADCAST */ || wParam != (IntPtr)0x8013 /* PBT_POWERSETTINGCHANGE */ || lParam == IntPtr.Zero) return IntPtr.Zero;
        try
        {
            var guid = Marshal.PtrToStructure<Guid>(lParam);
            int len = Marshal.ReadInt32(lParam, 16);
            int value = len >= 4 ? Marshal.ReadInt32(lParam, 20) : 0;
            if (guid == Win.GUID_CONSOLE_DISPLAY_STATE)
            {
                bool off = value == 0; // 1 on, 2 dimmed (still seen)
                if (off != _displayOff) { _displayOff = off; Log.Note("Presence: display " + (off ? "off" : "on")); RefreshAll(); RaiseSystem(); }
            }
            else if (guid == Win.GUID_POWER_SAVING_STATUS || guid == Win.GUID_ENERGY_SAVER_STATUS)
            {
                bool was = EnergySaver;
                if (guid == Win.GUID_POWER_SAVING_STATUS) _saverLegacy = value != 0; else _saverNew = value != 0;
                if (was != EnergySaver) { try { EnergySaverChanged?.Invoke(null, EventArgs.Empty); } catch (Exception ex) { Log.Warn("Presence saver listener: " + ex.Message); } }
                RaiseSystem();
            }
            else if (guid == Win.GUID_ACDC_POWER_SOURCE) RaiseSystem();
        }
        catch (Exception ex) { Log.Warn("Presence power message: " + ex.Message); }
        return IntPtr.Zero;
    }

    static void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        bool? locked =
            e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect or SessionSwitchReason.RemoteDisconnect ? true
            : e.Reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.ConsoleConnect or SessionSwitchReason.RemoteConnect ? false
            : null;
        if (locked is not { } l || l == _locked) return;
        _locked = l;
        Log.Note("Presence: session " + (l ? "locked" : "unlocked"));
        RefreshAll();
        RaiseSystem();
    }

    // ───────── Win32 ─────────

    static class Win
    {
        public const uint EVENT_SYSTEM_FOREGROUND = 0x0003, EVENT_SYSTEM_MOVESIZEEND = 0x000B;
        public const uint EVENT_SYSTEM_MINIMIZESTART = 0x0016, EVENT_SYSTEM_MINIMIZEEND = 0x0017;
        public const uint EVENT_OBJECT_SHOW = 0x8002, EVENT_OBJECT_HIDE = 0x8003, EVENT_OBJECT_LOCATIONCHANGE = 0x800B;
        public const uint EVENT_OBJECT_CLOAKED = 0x8017, EVENT_OBJECT_UNCLOAKED = 0x8018;

        public static readonly Guid GUID_CONSOLE_DISPLAY_STATE = new("6fe69556-704a-47a0-8f24-c28d936fda47");
        public static readonly Guid GUID_POWER_SAVING_STATUS = new("e00958c0-c213-4ace-ac77-fecced2eeea5");
        public static readonly Guid GUID_ENERGY_SAVER_STATUS = new("550e8400-e29b-41d4-a716-446655440000");
        public static readonly Guid GUID_ACDC_POWER_SOURCE = new("5d3e9a59-e9d5-4b00-a6bd-ff34ff516548");

        [DllImport("user32.dll")] public static extern IntPtr RegisterPowerSettingNotification(IntPtr recipient, ref Guid setting, int flags);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint flags);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr h, int index);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int value, int size);
        [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")] static extern int DwmGetWindowRect(IntPtr h, int attr, out RECT value, int size);

        [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }

        const int DWMWA_CLOAKED = 14, DWMWA_EXTENDED_FRAME_BOUNDS = 9;
        const uint GW_HWNDPREV = 3, GA_ROOT = 2;
        const long WS_EX_LAYERED = 0x80000, WS_EX_TRANSPARENT = 0x20, WS_EX_NOREDIRECTIONBITMAP = 0x200000;
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, System.Text.StringBuilder sb, int max);

        /// <summary>
        /// DirectComposition windows (no redirection bitmap) may be see-through overlays; only UWP app frames among them
        /// count as opaque.
        /// </summary>
        static bool SeeThroughComposition(IntPtr h, long ex)
        {
            if ((ex & WS_EX_NOREDIRECTIONBITMAP) == 0) return false;
            var sb = new System.Text.StringBuilder(64);
            return GetClassName(h, sb, sb.Capacity) == 0 || sb.ToString() != "ApplicationFrameWindow";
        }
        const int GWL_EXSTYLE = -20;

        public static bool IsTopLevel(IntPtr h) => GetAncestor(h, GA_ROOT) == h;

        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        static readonly uint OwnPid = (uint)Environment.ProcessId;

        /// <summary>
        /// A window of this process that may be see-through: anything whose WPF composition background isn't opaque
        /// (DWM glass: the launcher, Center, composited overlays), or that we can't inspect from this thread (another UI
        /// thread, not WPF). Errs towards "see-through", i.e. towards keeping things running (the 3.16.3 behaviour).
        /// </summary>
        public static bool OwnSeeThrough(IntPtr h)
        {
            try
            {
                GetWindowThreadProcessId(h, out uint pid);
                if (pid != OwnPid) return false;
                if (HwndSource.FromHwnd(h) is not { } src || !src.CheckAccess() || src.IsDisposed) return true;
                if (src.RootVisual is Window w)
                {
                    if (w.AllowsTransparency || w.Opacity < 1) return true;
                    // DWM glass extended into the client area (any side): see-through. None: opaque (AppWindow & co.).
                    if (System.Windows.Shell.WindowChrome.GetWindowChrome(w) is { } chrome)
                    {
                        var g = chrome.GlassFrameThickness;
                        return g.Left != 0 || g.Top != 0 || g.Right != 0 || g.Bottom != 0;
                    }
                }
                return src.CompositionTarget is not { } t || t.BackgroundColor.A < 255;
            }
            catch { return true; }
        }

        public static bool IsCloaked(IntPtr h) => DwmGetWindowAttribute(h, DWMWA_CLOAKED, out int c, sizeof(int)) == 0 && c != 0;

        static ScreenRect Bounds(IntPtr h)
        {
            if (DwmGetWindowRect(h, DWMWA_EXTENDED_FRAME_BOUNDS, out var r, Marshal.SizeOf<RECT>()) != 0 && !GetWindowRect(h, out r)) return default;
            return new(r.Left, r.Top, r.Right, r.Bottom);
        }

        /// <summary>Walks the windows above <paramref name="hwnd"/> in z-order and asks <see cref="CoverGeometry"/>.</summary>
        public static bool IsCovered(IntPtr hwnd)
        {
            var target = Bounds(hwnd);
            if (target.IsEmpty) return false;
            var above = new List<ScreenRect>();
            int walked = 0;
            for (var h = GetWindow(hwnd, GW_HWNDPREV); h != IntPtr.Zero && walked < 1024; h = GetWindow(h, GW_HWNDPREV), walked++)
            {
                if (!IsWindowVisible(h)) continue;
                long ex = GetWindowLongPtr(h, GWL_EXSTYLE).ToInt64();
                if (!CoverGeometry.Occludes(true, IsIconic(h), IsCloaked(h), (ex & WS_EX_LAYERED) != 0 || SeeThroughComposition(h, ex), (ex & WS_EX_TRANSPARENT) != 0)) continue;
                // Our own see-through windows (the AI island, Center, banners, Edges' overlays … composited by DWM
                // since 3.17, so no longer layered) must never count as covering Home: only our opaque ones do.
                if (OwnSeeThrough(h)) continue;
                var r = Bounds(h).Intersect(target);
                if (r.IsEmpty) continue;
                above.Add(r);
                if (above.Count > CoverGeometry.MaxWindows) return false;
            }
            if (walked >= 1024) return false;
            return CoverGeometry.FullyCovered(target, above);
        }
    }
}
