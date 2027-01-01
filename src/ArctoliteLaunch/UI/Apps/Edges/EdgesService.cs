using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Arctolite.Core.Apps.Edges;
using Arctolite.Services;
using Microsoft.Win32;

namespace Arctolite.UI.Apps.Edges;

/// <summary>
/// Arctolite Edges' resident part: the edge handles, the Assist button, Orbit's hotkey and the gesture recogniser.
/// Runs in Arctolite (or an older separate ArctoliteEdges.exe), whichever gets the overlay lock first (<see cref="OverlayOwnership"/>).
/// Nothing polls: it reacts to Windows' notifications (display and work-area changes, a full-screen app opening, the
/// foreground app or focused control changing, the session locking) and to settings changes.
/// </summary>
internal sealed class EdgesService : IDisposable
{
    public static EdgesService? Current { get; private set; }

    /// <summary>Starts the resident part (safe to call again). Overlays appear once this process owns them.</summary>
    public static void Start()
    {
        if (Current is not null) return;
        Current = new EdgesService();
        Current.Begin();
    }

    public static void Stop()
    {
        var c = Current;
        Current = null;
        c?.Dispose();
    }

    /// <summary>Raised (on the UI thread) when this process gains or loses the overlays.</summary>
    public static event Action? StateChanged;

    readonly OverlayOwnership _ownership = new();
    readonly Dictionary<string, HandleWindow> _handles = new();
    readonly Dictionary<string, GestureOverlay> _trails = new();
    readonly DispatcherTimer _rebuild = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(350) };
    readonly DispatcherTimer _caret = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(220) };
    AssistWindow? _assist;
    HwndSource? _host;
    EdgesWin32.WinEventProc? _winEvent;
    IntPtr _fgHook, _focusHook;
    Platform.WinEventHub.Handler? _hubForeground;
    int _appBarMsg, _taskbarCreatedMsg;
    bool _appBar, _hotkeyOn, _locked, _disposed;
    PxRect? _fullScreen, _exclusive;

    public bool IsRunning { get; private set; }
    public IReadOnlyList<MonitorInfo> Monitors { get; private set; } = Array.Empty<MonitorInfo>();
    public GestureRecognizer Recognizer { get; private set; } = new();
    /// <summary>Why Orbit's hotkey isn't working (taken by another app), or null.</summary>
    public string? HotkeyProblem { get; private set; }
    /// <summary>The Orbit currently open (handles and the Assist button feed it a drag).</summary>
    public OrbitWindow? Orbit { get; private set; }

    static EdgesConfig Config => EdgesApp.Config;

    void Begin()
    {
        _rebuild.Tick += (_, _) => { _rebuild.Stop(); Rebuild(); };
        _caret.Tick += (_, _) => { _caret.Stop(); CheckCaret(); };
        _ownership.Acquired += OnOwned;
        _ownership.Start(Application.Current.Dispatcher);
    }

    void OnOwned()
    {
        if (_disposed) return;
        IsRunning = true;
        Log.Note("Arctolite Edges: overlays started");
        CreateHost();
        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        SystemEvents.PowerModeChanged += OnPower;
        EdgesApp.ConfigChanged += OnConfigChanged;
        _winEvent = OnWinEvent;
        // 3.18: foreground changes come from the app's shared WinEvent hooks; Edges' own hook only if those failed.
        Platform.WinEventHub.EnsureInstalled();
        if (Platform.WinEventHub.Installed)
        {
            _hubForeground = (ev, h, o, c) => { if (ev == EdgesWin32.EVENT_SYSTEM_FOREGROUND) OnWinEvent(IntPtr.Zero, ev, h, o, c, 0, 0); };
            Platform.WinEventHub.Event += _hubForeground;
        }
        else _fgHook = EdgesWin32.SetWinEventHook(EdgesWin32.EVENT_SYSTEM_FOREGROUND, EdgesWin32.EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, _winEvent, 0, 0, EdgesWin32.WINEVENT_OUTOFCONTEXT);
        Rebuild();
        StateChanged?.Invoke();
    }

    // ───────── the hidden host window: hotkey, app-bar and display notifications ─────────

    const int HotkeyId = 0x4F52; // "OR"; applications must use 0x0000–0xBFFF (0xC000+ is for shared DLLs)
    const int WM_HOTKEY = 0x0312, WM_DISPLAYCHANGE = 0x007E, WM_SETTINGCHANGE = 0x001A, SPI_SETWORKAREA = 0x002F, WM_APP = 0x8000;

    void CreateHost()
    {
        var p = new HwndSourceParameters("Arctolite Edges")
        {
            WindowStyle = unchecked((int)0x80000000), // WS_POPUP, never shown
            ExtendedWindowStyle = 0x80 | 0x08000000,  // tool window, no activate
            Width = 0, Height = 0, PositionX = -32000, PositionY = -32000,
        };
        _host = new HwndSource(p);
        _host.AddHook(HostProc);
        _appBarMsg = WM_APP + 0x5E;
        _taskbarCreatedMsg = EdgesWin32.RegisterWindowMessage("TaskbarCreated");
        _appBar = EdgesWin32.RegisterAppBar(_host.Handle, _appBarMsg);
    }

    IntPtr HostProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && wParam.ToInt32() == HotkeyId) { Platform.Efficiency.Wake("Edges hotkey"); handled = true; ShowOrbitAtPointer(); }
        else if (msg == _appBarMsg && wParam.ToInt32() == EdgesWin32.ABN_FULLSCREENAPP) RefreshFullScreen();
        else if (msg == _taskbarCreatedMsg && _taskbarCreatedMsg != 0)
        {
            // Explorer restarted: the app-bar registration is gone, and the taskbar may have moved.
            if (_host is not null) _appBar = EdgesWin32.RegisterAppBar(_host.Handle, _appBarMsg);
            ScheduleRebuild();
        }
        else if (msg == WM_DISPLAYCHANGE || (msg == WM_SETTINGCHANGE && wParam.ToInt32() == SPI_SETWORKAREA)) ScheduleRebuild();
        return IntPtr.Zero;
    }

    void RegisterHotkey()
    {
        if (_host is null) return;
        if (_hotkeyOn) { EdgesWin32.UnregisterHotKey(_host.Handle, HotkeyId); _hotkeyOn = false; }
        HotkeyProblem = null;
        if (!Config.Enabled || !Config.Orbit.Enabled || Hotkey.Parse(Config.Orbit.Hotkey) is not { } hk) return;
        _hotkeyOn = EdgesWin32.RegisterHotKey(_host.Handle, HotkeyId, hk.Modifiers | 0x4000 /* MOD_NOREPEAT */, hk.Key);
        if (!_hotkeyOn) HotkeyProblem = $"{hk} is already used by another app.";
    }

    // ───────── Windows' notifications ─────────

    void OnWinEvent(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        // A native callback: an exception escaping it would end the process.
        try
        {
            if (_disposed) return;
            if (ev == EdgesWin32.EVENT_SYSTEM_FOREGROUND)
            {
                RefreshFullScreen();
                // Windows lifts newly activated topmost windows (the taskbar, Start, Arctolite Launch, a full-screen
                // Arctolite app) above ours: step back on top.
                RaiseAll();
                if (EdgesWin32.IsArctoliteLaunch(hwnd) || EdgesWin32.IsOwn(hwnd)) LauncherShown();
                // 3.21: and again once the new app has settled (some make themselves topmost a moment after coming up).
                RaiseCoveredSoon();
            }
            if (_assist is not null && Config.Assist.AvoidCaret) { _caret.Stop(); _caret.Start(); }
        }
        catch (Exception ex) { Log.Warn("Arctolite Edges window event: " + ex.Message); }
    }

    void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect or SessionSwitchReason.RemoteDisconnect) _locked = true;
            else if (e.Reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.ConsoleConnect or SessionSwitchReason.RemoteConnect) _locked = false;
            else return;
            if (_locked) CloseTransient();
            UpdateVisibility();
            if (!_locked) ScheduleRebuild(); // displays may have changed while locked
        });
    }

    void OnDisplayChanged(object? sender, EventArgs e) => Application.Current?.Dispatcher.BeginInvoke(ScheduleRebuild);

    void OnPower(object? sender, PowerModeChangedEventArgs e)
    {
        // 3.20.2: nothing full-screen (Orbit, the gesture pad, the panel) is left open across a sleep: one left behind
        // (or stuck half-closed) lay over everything after the wake and caught every touch.
        if (e.Mode == PowerModes.Suspend) Application.Current?.Dispatcher.BeginInvoke(CloseTransient);
        if (e.Mode == PowerModes.Resume) Application.Current?.Dispatcher.BeginInvoke(() => { CloseTransient(); ScheduleRebuild(); });
    }

    void OnConfigChanged() => ScheduleRebuild();

    public void ScheduleRebuild()
    {
        if (!IsRunning) return;
        _rebuild.Stop();
        _rebuild.Start();
    }

    void RefreshFullScreen()
    {
        _fullScreen = EdgesWin32.FullScreenMonitor();
        _exclusive = EdgesWin32.ExclusiveFullScreenMonitor();
        UpdateVisibility();
    }

    /// <summary>Every visible handle and the Assist button back above other topmost windows.</summary>
    void RaiseAll()
    {
        foreach (var h in _handles.Values) if (h.IsVisible) EdgesWin32.RaiseTopmost(h.Hwnd);
        if (_assist?.IsVisible == true) EdgesWin32.RaiseTopmost(_assist.Hwnd);
        RaiseOrbit();
    }

    /// <summary>
    /// 3.21.2: an open Orbit stays above everything (the launcher re-raises itself, and taps around Orbit then went to
    /// its widgets), handles included: while it's open, it takes every touch on its screen.
    /// </summary>
    void RaiseOrbit()
    {
        // 3.21.3: the slider card too (it lies over the launcher's widgets just as Orbit does).
        if (LevelPanel.Current is { Hwnd: var l } && l != IntPtr.Zero) EdgesWin32.RaiseTopmost(l);
        if (Orbit is { IsVisible: true, Hwnd: var o } && o != IntPtr.Zero) EdgesWin32.RaiseTopmost(o);
    }

    /// <summary>3.21.3: an Edges card just opened: raise it now and again once whatever was in front settles.</summary>
    public void KeepOnTopSoon()
    {
        if (_disposed) return;
        RaiseOrbit();
        RaiseCoveredSoon();
    }

    /// <summary>Our own overlay windows (they may lie above each other without "covering" anything).</summary>
    HashSet<IntPtr> OwnOverlays()
    {
        var set = new HashSet<IntPtr>();
        foreach (var h in _handles.Values) if (h.Hwnd != IntPtr.Zero) set.Add(h.Hwnd);
        foreach (var t in _trails.Values) if (t.Hwnd != IntPtr.Zero) set.Add(t.Hwnd);
        if (_assist is { Hwnd: var a } && a != IntPtr.Zero) set.Add(a);
        if (Orbit is { Hwnd: var o } && o != IntPtr.Zero) set.Add(o);
        if (LevelPanel.Current is { Hwnd: var lp } && lp != IntPtr.Zero) set.Add(lp); // 3.21.3
        if (_panel is { Hwnd: var p } && p != IntPtr.Zero) set.Add(p);
        if (_pad is { Hwnd: var g } && g != IntPtr.Zero) set.Add(g);
        return set;
    }

    double _lastCoverLog = double.NegativeInfinity, _lastProbeLog = double.NegativeInfinity;
    int _probing;

    /// <summary>
    /// 3.21: asks Windows which window a finger would really land on along each handle (catches what the z-order walk
    /// can't see), off the UI thread: hit testing can wait on a hung app. A handle that isn't the answer is raised.
    /// Bands letting the mouse through are skipped (they're meant to be passed by).
    /// </summary>
    void ProbeHandles()
    {
        if (Interlocked.CompareExchange(ref _probing, 1, 0) != 0) return;
        var ours = OwnOverlays();
        var list = _handles.Values.Where(h => h.IsVisible && h.Hwnd != IntPtr.Zero && !EdgesWin32.IsClickThrough(h.Hwnd))
            .Select(h => (h, pts: HandleGeometry.ProbePoints(h.Target))).ToList();
        var ui = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        Task.Run(() =>
        {
            try
            {
                var hits = new List<(HandleWindow h, IntPtr by)>();
                foreach (var (h, pts) in list)
                {
                    var by = EdgesWin32.FirstForeignAt(pts, ours);
                    if (by != IntPtr.Zero) hits.Add((h, by));
                }
                if (hits.Count == 0) return;
                ui.BeginInvoke(() =>
                {
                    foreach (var (h, _) in hits) if (h.IsVisible && !EdgesWin32.IsClickThrough(h.Hwnd)) EdgesWin32.RaiseTopmost(h.Hwnd);
                    if (PointerTracker.Now - _lastProbeLog > 60_000)
                    {
                        _lastProbeLog = PointerTracker.Now;
                        Log.Note($"Arctolite Edges: a touch on {hits[0].h.Config.Name} would have gone to " + EdgesWin32.DescribeWindow(hits[0].by) + "; raised the handle again");
                    }
                }, DispatcherPriority.Background);
            }
            catch (Exception ex) { Log.Info("Arctolite Edges probe: " + ex.Message); }
            finally { Interlocked.Exchange(ref _probing, 0); }
        });
    }
    readonly DispatcherTimer _settleRaise = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(400) };
    int _settleRaises;

    /// <summary>3.21: checks (and raises what's covered) 0.4 s and 1.2 s after the app in front changed.</summary>
    void RaiseCoveredSoon()
    {
        if (_settleRaises == 0) _settleRaise.Tick += (_, _) =>
        {
            if (_disposed) { _settleRaise.Stop(); return; }
            RaiseCovered();
            RaiseOrbit();
            if (++_settleRaises >= 3) { _settleRaise.Stop(); _settleRaises = 1; return; }
            _settleRaise.Interval = TimeSpan.FromMilliseconds(800);
        };
        _settleRaises = 1;
        _settleRaise.Interval = TimeSpan.FromMilliseconds(400);
        _settleRaise.Stop();
        _settleRaise.Start();
    }

    /// <summary>
    /// The topmost guard's tick: raises only the overlays something really covers (the launcher re-raised itself), so
    /// the z-order isn't churned every second — each change makes Windows send a made-up mouse move to the window under
    /// the cursor. Logs what covered them (at most once a minute).
    /// </summary>
    void RaiseCovered()
    {
        var ours = OwnOverlays();
        IntPtr coverer = IntPtr.Zero;
        foreach (var h in _handles.Values)
        {
            if (!h.IsVisible) continue;
            var c = EdgesWin32.CoveredBy(h.Hwnd, ours);
            if (c == IntPtr.Zero) continue;
            coverer = c;
            EdgesWin32.RaiseTopmost(h.Hwnd);
        }
        if (_assist is { IsVisible: true } a && EdgesWin32.CoveredBy(a.Hwnd, ours) is var ac && ac != IntPtr.Zero) { coverer = ac; EdgesWin32.RaiseTopmost(a.Hwnd); }
        if (coverer != IntPtr.Zero && PointerTracker.Now - _lastCoverLog > 60_000)
        {
            _lastCoverLog = PointerTracker.Now;
            Log.Note("Arctolite Edges: handles were covered by " + EdgesWin32.DescribeWindow(coverer) + "; raised above it again");
        }
    }

    // ───────── live look changes (the settings' sliders) ─────────

    /// <summary>
    /// A handle's look changed in the settings (opacity, interaction opacity, thickness, colour, length, touch width,
    /// position, gap): apply it to its windows right away, without waiting for the save and rebuild.
    /// <paramref name="previewInteraction"/>: briefly show the interaction opacity on the bar.
    /// </summary>
    public void ApplyLookLive(HandleConfig h, bool previewInteraction)
    {
        if (!IsRunning || _disposed) return;
        bool found = false;
        foreach (var w in _handles.Values)
        {
            if (w.Config.Id != h.Id || w.Monitor is not { } mon) continue;
            found = true;
            w.Apply(h, mon);
            if (previewInteraction) w.PreviewInteraction();
        }
        if (!found) ScheduleRebuild();
    }

    // ───────── building the overlays ─────────

    /// <summary>Recreates everything from the settings and the current displays.</summary>
    public void Rebuild()
    {
        if (!IsRunning || _disposed) return;
        Monitors = EdgesWin32.Monitors();
        BuildRecognizer();
        RegisterHotkey();

        var wanted = new HashSet<string>();
        if (Config.Enabled)
            foreach (var h in Config.Handles.Where(h => h.Enabled))
                foreach (var mon in HandleGeometry.Targets(Monitors, h.Monitor))
                {
                    string id = h.Id + "|" + mon.Device;
                    wanted.Add(id);
                    if (!_handles.TryGetValue(id, out var w)) _handles[id] = w = new HandleWindow(this);
                    w.Apply(h, mon);
                }
        foreach (var id in _handles.Keys.Where(k => !wanted.Contains(k)).ToList())
        {
            _handles[id].Close();
            _handles.Remove(id);
        }

        if (Config.Enabled && Config.Assist.Enabled)
        {
            _assist ??= new AssistWindow(this);
            _assist.Apply();
        }
        else { _assist?.Close(); _assist = null; }
        _fullScreen = EdgesWin32.FullScreenMonitor();
        _exclusive = EdgesWin32.ExclusiveFullScreenMonitor();
        UpdateCaretHook();
        UpdateVisibility();
    }

    void BuildRecognizer()
    {
        var r = new GestureRecognizer();
        r.SetStrictness(Config.Gestures.Strictness);
        foreach (var cg in Config.Gestures.Custom)
            foreach (var s in cg.Samples) r.Add(cg.Name, CustomGesture.Unpack(s), custom: true);
        Recognizer = r;
    }

    void UpdateCaretHook()
    {
        bool want = _assist is not null && Config.Assist.AvoidCaret;
        if (want && _focusHook == IntPtr.Zero && _winEvent is not null)
            _focusHook = EdgesWin32.SetWinEventHook(EdgesWin32.EVENT_OBJECT_FOCUS, EdgesWin32.EVENT_OBJECT_FOCUS, IntPtr.Zero, _winEvent, 0, 0, EdgesWin32.WINEVENT_OUTOFCONTEXT);
        else if (!want && _focusHook != IntPtr.Zero) { EdgesWin32.UnhookWinEvent(_focusHook); _focusHook = IntPtr.Zero; }
    }

    void CheckCaret() => _assist?.AvoidCaret(Config.Assist.AvoidCaret ? EdgesWin32.Caret() : null);

    /// <summary>
    /// Handles work everywhere: over every app, the launcher's home and Arctolite's full-screen windows. They're hidden
    /// only while the session is locked, Edges is off, (if asked for) the launcher is open, or (per handle, if asked
    /// for) a game runs in exclusive full screen on their monitor (<see cref="EdgeVisibility.HandleHidden"/>).
    /// </summary>
    public void UpdateVisibility()
    {
        if (!IsRunning) return;
        bool launcherVisible = SafeLauncherVisible();
        foreach (var w in _handles.Values)
        {
            bool fsHere = _exclusive is { } f && w.Monitor is { } m && f == m.Bounds;
            // The top and bottom bands step aside while Arctolite Center is open (it has its own controls there).
            bool center = w.Config.Side is EdgeSide.Top or EdgeSide.Bottom && SafeCenterOpen();
            var why = EdgeVisibility.HiddenReason(_locked, Config.Enabled, Config.HideWhileLauncherOpen, launcherVisible, w.Config.AutoHideFullScreen, fsHere, center);
            w.SetHidden(why is not null, why); // (logs when it changes, with the reason)
        }
        if (_assist is not null)
        {
            // Assist stays over Arctolite Launch's full-screen home (it's the one overlay meant for there too): the
            // "hide while Launch is open" switch is for the edge handles, and Launch doesn't count as a full-screen app.
            // (An app over a still-open launcher — Launch hosts some apps in its own process — is a full-screen app as usual.)
            bool launchInFront = EdgesWin32.IsArctoliteLaunch(EdgesWin32.Foreground()) || (SafeLauncherVisible() && _fullScreen is null);
            bool fs = Config.Assist.HideInFullScreen && !launchInFront && _fullScreen is { } f && _assist.Monitor is { } m && f == m.Bounds;
            _assist.SetHidden(_locked || !Config.Enabled || fs);
            if (launchInFront && _assist.IsVisible) EdgesWin32.RaiseTopmost(_assist.Hwnd);
        }
        UpdateTopmostGuard();
    }

    // ───────── staying above Arctolite Launch ─────────

    /// <summary>Re-asserts topmost every second while Launch is up (it is topmost itself and re-raises itself when it toggles Topmost).</summary>
    // 3.22.2: every 5 s (it was every second, forever): switching apps raises the handles at once anyway
    // (OnWinEvent + RaiseCoveredSoon), and Orbit and the slider card keep themselves on top while they're open.
    readonly DispatcherTimer _topGuard = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(5) };
    int _guardTicks;
    bool _topGuardHooked;

    void UpdateTopmostGuard()
    {
        if (!_topGuardHooked)
        {
            _topGuardHooked = true;
            _topGuard.Tick += (_, _) =>
            {
                if (!WantTopGuard()) { _topGuard.Stop(); return; }
                // 3.22.2: nothing to guard while nobody can see the screen, or while Arctolite rests in efficiency mode.
                if (Seen.Presence.DisplayOff || Seen.Presence.SessionLocked || Platform.Efficiency.IsOn) return;
                RaiseCovered();
                // Asking Windows which window is under each handle wakes other apps (hit-testing): every 15 s only.
                if (++_guardTicks % 3 == 0) ProbeHandles();
                if (_panel is { IsVisible: true } p) EdgesWin32.RaiseTopmost(p.Hwnd);
                RaiseOrbit(); // 3.21.2: last, so it's above the handles too
            };
        }
        bool want = WantTopGuard();
        if (want && !_topGuard.IsEnabled) _topGuard.Start();
        else if (!want) _topGuard.Stop();
    }

    /// <summary>
    /// While the launcher's home or a (topmost) full-screen Arctolite window is in front, the overlays are re-raised
    /// every second: those windows re-raise themselves when they toggle Topmost.
    /// </summary>
    bool WantTopGuard()
    {
        if (_disposed) return false;
        bool any = _assist is { IsVisible: true } || _handles.Values.Any(h => h.IsVisible);
        if (!any) return false;
        // 3.21: always, over every app (other apps' always-on-top windows covered the side handles too). It only
        // raises what's really covered, so the z-order isn't churned.
        if (_handles.Values.Any(h => h.IsVisible)) return true;
        // A band over the taskbar (touch-only handles hug the screen's edge): Explorer lifts the taskbar above it
        // whenever the taskbar is used, so it's checked (and raised only when really covered) every second.
        if (_handles.Values.Any(h => h.IsVisible && h.Monitor is { } m && HandleGeometry.OutsideWork(m, h.Target))) return true;
        var fg = EdgesWin32.Foreground();
        return SafeLauncherVisible() || EdgesWin32.IsArctoliteLaunch(fg) || EdgesWin32.IsOwn(fg);
    }

    /// <summary>
    /// Arctolite Launch was shown (or came to the front): put Assist back on top of it, now and once its show
    /// animation has settled. Launch can call this through <see cref="EdgesApp.LauncherShown"/>.
    /// </summary>
    public void LauncherShown()
    {
        if (!IsRunning || _disposed) return;
        UpdateVisibility();
        RaiseAll();
        foreach (var ms in new[] { 150, 600 })
        {
            var t = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(ms) };
            t.Tick += (_, _) => { t.Stop(); if (!_disposed) RaiseAll(); };
            t.Start();
        }
    }

    static bool SafeCenterOpen()
    {
        try { return EdgesApp.CenterOpen?.Invoke() == true; } catch { return false; }
    }

    static bool SafeLauncherVisible()
    {
        try { return EdgesApp.LauncherVisible?.Invoke() == true; } catch { return false; }
    }

    // ───────── running actions ─────────

    /// <summary>
    /// Runs an action from a gesture, Orbit or Assist, with a short label as feedback. Overlays are hidden first (a
    /// screenshot shouldn't show the trail), and keys are sent once they're gone.
    /// </summary>
    public void Run(string? key, (double X, double Y)? at = null, string? label = null)
    {
        if (string.IsNullOrWhiteSpace(key)) return;
        EdgesAppActions.Ensure(key); // a typed shortcut ("keys:Ctrl+Shift+T") becomes an action the first time
        var a = SystemActions.Get(key);
        if (a is null || a.IsAvailable?.Invoke() == false)
        {
            Flash(EdgesUi.Name(key) + " isn't available", at);
            return;
        }
        if (label is not null) Flash(label, at); else HideTrails();
        bool capture = key.StartsWith("capture.", StringComparison.Ordinal) || key.StartsWith("record.", StringComparison.Ordinal);
        if (capture)
        {
            HideTrails();
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(140) };
            t.Tick += (_, _) => { t.Stop(); SystemActions.Run(key); };
            t.Start();
        }
        else Application.Current.Dispatcher.BeginInvoke(() => SystemActions.Run(key), DispatcherPriority.Background);
    }

    /// <summary>The action bound to a drawn gesture (built-in or custom), or null.</summary>
    public string? ActionForDrawing(string gesture) =>
        Config.Gestures.Bindings.FirstOrDefault(b => string.Equals(b.Gesture, gesture, StringComparison.OrdinalIgnoreCase))?.Action is { Length: > 0 } a ? a : null;

    /// <summary>Recognises a drawing and runs its action (with "C → Calendar" as feedback).</summary>
    public void RunDrawing(IReadOnlyList<StrokePoint> pts, (double X, double Y) at)
    {
        if (!Config.Gestures.Enabled) { Flash("Gestures are off", at); return; }
        var m = Recognizer.Recognize(pts);
        if (m is null) { Flash("Gesture not recognised", at); return; }
        var action = ActionForDrawing(m.Name);
        if (action is null) { Flash($"{m.Name}: no action set", at); return; }
        Run(action, at, $"{m.Name}  →  {EdgesUi.Name(action)}");
    }

    public GestureOverlay TrailFor(MonitorInfo mon)
    {
        if (!_trails.TryGetValue(mon.Device, out var t) || t.IsClosed) _trails[mon.Device] = t = new GestureOverlay();
        t.Attach(mon);
        return t;
    }

    void HideTrails() { foreach (var t in _trails.Values) t.HideNow(); }

    /// <summary>A short message near a point (or the bottom of the screen with the pointer).</summary>
    public void Flash(string text, (double X, double Y)? at = null)
    {
        var p = at ?? EdgesWin32.Cursor();
        var mon = HandleGeometry.MonitorAt(Monitors.Count > 0 ? Monitors : EdgesWin32.Monitors(), (int)p.X, (int)p.Y);
        if (mon is null) return;
        TrailFor(mon).Flash(text, at is null ? null : p);
    }

    // ───────── Orbit, the gesture pad and the Assist panel ─────────

    /// <summary>Orbit centred on the mouse pointer (hotkey, an action), waiting for a tap.</summary>
    public void ShowOrbitAtPointer()
    {
        if (!IsRunning || _locked) return;
        var (x, y) = EdgesWin32.Cursor();
        OpenOrbit((x, y), dragging: false);
    }

    /// <summary>Orbit under a finger that's still down: drag to a slice and let go (the caller feeds the drag).</summary>
    public OrbitWindow? OpenOrbit((double X, double Y) at, bool dragging)
    {
        if (!IsRunning || _locked || !Config.Orbit.Enabled) return null;
        var mon = HandleGeometry.MonitorAt(Monitors, (int)at.X, (int)at.Y);
        if (mon is null) return null;
        CloseTransient();
        Orbit = new OrbitWindow(this, mon, at, dragging);
        Orbit.Closed += (s, _) => { if (ReferenceEquals(Orbit, s)) Orbit = null; };
        RaiseCoveredSoon(); // 3.21.2: and stays on top once whatever was in front settles
        Orbit.Open();
        return Orbit;
    }

    GesturePadWindow? _pad;
    AssistPanel? _panel;

    public void ShowGesturePad()
    {
        if (!IsRunning || _locked) return;
        var (x, y) = EdgesWin32.Cursor();
        var mon = HandleGeometry.MonitorAt(Monitors, x, y);
        if (mon is null) return;
        CloseTransient();
        _pad = new GesturePadWindow(this, mon);
        _pad.Closed += (_, _) => _pad = null;
        _pad.Open();
    }

    public void ShowAssistPanel()
    {
        if (!IsRunning || _locked) return;
        var mon = _assist?.Monitor ?? HandleGeometry.MonitorAt(Monitors, EdgesWin32.Cursor().X, EdgesWin32.Cursor().Y);
        if (mon is null) return;
        CloseTransient();
        _panel = new AssistPanel(this, mon, _assist?.CentreScreen);
        _panel.Closed += (_, _) => { _panel = null; _assist?.PanelClosed(); };
        _panel.Open();
    }

    /// <summary>Closes Orbit, the pad and the Assist panel.</summary>
    public void CloseTransient()
    {
        Orbit?.Dismiss();
        _pad?.Close();
        _panel?.Dismiss();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _rebuild.Stop();
        _caret.Stop();
        _topGuard.Stop();
        if (IsRunning)
        {
            SystemEvents.SessionSwitch -= OnSessionSwitch;
            SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
            SystemEvents.PowerModeChanged -= OnPower;
            EdgesApp.ConfigChanged -= OnConfigChanged;
        }
        if (_hubForeground is not null) { Platform.WinEventHub.Event -= _hubForeground; _hubForeground = null; }
        if (_fgHook != IntPtr.Zero) EdgesWin32.UnhookWinEvent(_fgHook);
        if (_focusHook != IntPtr.Zero) EdgesWin32.UnhookWinEvent(_focusHook);
        _fgHook = _focusHook = IntPtr.Zero;
        CloseTransient();
        foreach (var w in _handles.Values) w.Close();
        _handles.Clear();
        foreach (var t in _trails.Values) t.Close();
        _trails.Clear();
        _assist?.Close();
        _assist = null;
        if (_host is not null)
        {
            if (_hotkeyOn) EdgesWin32.UnregisterHotKey(_host.Handle, HotkeyId);
            if (_appBar) EdgesWin32.UnregisterAppBar(_host.Handle);
            _host.RemoveHook(HostProc);
            _host.Dispose();
            _host = null;
        }
        bool was = IsRunning;
        IsRunning = false;
        _ownership.Dispose();
        if (was) StateChanged?.Invoke();
    }
}

/// <summary>
/// Only one process shows the overlays: Arctolite Launch and ArctoliteEdges.exe both ask for a named mutex (per user,
/// per session), and whichever gets it first owns the handles, Assist and Orbit's hotkey. The other one waits on a
/// background thread (blocked, not polling) and takes over if the owner exits.
/// </summary>
internal sealed class OverlayOwnership : IDisposable
{
    readonly ManualResetEvent _quit = new(false);
    Thread? _thread;
    public event Action? Acquired;
    public bool Owned { get; private set; }

    public static string MutexName
    {
        get
        {
            var user = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes(Environment.UserDomainName + "\\" + Environment.UserName)))[..16];
            return @"Local\ArctoliteEdges-Overlays-" + user;
        }
    }

    public void Start(Dispatcher ui)
    {
        _thread = new Thread(() =>
        {
            // Nothing may escape this thread: an unhandled exception here would take the whole process (Arctolite
            // Launch) down. E.g. ArctoliteEdges.exe running as administrator created the mutex: opening it is then
            // denied, and the elevated copy keeps the overlays.
            try
            {
                using var m = new Mutex(false, MutexName);
                int got;
                try { got = WaitHandle.WaitAny(new WaitHandle[] { m, _quit }); }
                catch (AbandonedMutexException) { got = 0; } // the previous owner crashed: it's ours now
                if (got != 0) return;
                Owned = true;
                try { ui.BeginInvoke(() => Acquired?.Invoke()); } catch { }
                _quit.WaitOne();
                try { m.ReleaseMutex(); } catch { }
            }
            catch (Exception ex) { Log.Warn("Arctolite Edges overlay lock: " + ex.Message); }
        }) { IsBackground = true, Name = "Arctolite Edges overlay lock" };
        _thread.Start();
    }

    public void Dispose()
    {
        _quit.Set();
        // Let the lock go before this process moves on (so another copy can take over right away).
        try { _thread?.Join(1000); } catch { }
    }
}
