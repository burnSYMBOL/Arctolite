using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Arctolite.Core.Visibility;
using Arctolite.Services;

namespace Arctolite.Platform;

/// <summary>
/// 3.18: the app's one set of out-of-context WinEvent hooks. Every listener (Presence, the glow watch, Edges, the window
/// list, the full-screen watch, process watches) subscribes here instead of registering its own hooks, so Windows posts
/// each event to Arctolite once.
///
/// <list type="bullet">
/// <item>Always on (cheap, what 3.17's Presence already hooked): foreground, move/size end, minimise start/end,
/// show/hide, cloak/uncloak.</item>
/// <item>Only while somebody needs the live window list (<see cref="RequireWindowLifecycle"/>): create/destroy and name
/// changes. Those fire for every child control and text change in every app, so they're never on otherwise.</item>
/// <item>Only while a window is covered (<see cref="RequireLocation"/>): location changes.</item>
/// </list>
///
/// The hooks live on the main UI thread (out-of-context events are posted to the hooking thread's queue), and
/// <see cref="Event"/> is raised there, synchronously: listeners must only note the event and defer real work.
/// If the hooks can't be installed, <see cref="Installed"/> stays false and callers keep their polling fallback.
/// </summary>
internal static class WinEventHub
{
    public delegate void Handler(uint ev, IntPtr hwnd, int idObject, int idChild);

    /// <summary>Raised on the main UI thread for every hooked event (all objects: filter with idObject/idChild).</summary>
    public static event Handler? Event
    {
        // A copy-on-write array: raising allocates nothing (location changes can arrive hundreds of times a second).
        add { if (value is not null) lock (Gate) _handlers = [.. _handlers, value]; }
        remove
        {
            if (value is null) return;
            lock (Gate)
            {
                int i = Array.LastIndexOf(_handlers, value);
                if (i < 0) return;
                var l = _handlers.ToList();
                l.RemoveAt(i);
                _handlers = l.ToArray();
            }
        }
    }

    static Handler[] _handlers = Array.Empty<Handler>();

    /// <summary>The always-on hooks are installed.</summary>
    public static bool Installed { get; private set; }

    static readonly object Gate = new();
    static Dispatcher? _ui;
    static bool _tried;
    static WinEventProc? _proc; // kept alive: Windows calls it
    static readonly List<IntPtr> BaseHooks = new();
    static readonly List<IntPtr> LifecycleHooks = new();
    static IntPtr _locationHook;
    static int _lifecycleUsers, _locationUsers;

    /// <summary>Installs the always-on hooks (idempotent; call on the main UI thread, never throws).</summary>
    public static void EnsureInstalled()
    {
        lock (Gate)
        {
            if (_tried) return;
            _tried = true;
        }
        try
        {
            _ui = Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;
            if (!_ui.CheckAccess()) { _ui.BeginInvoke(InstallBase); return; }
            InstallBase();
        }
        catch (Exception ex) { Log.Note("Window events unavailable: " + ex.Message); }
    }

    static void InstallBase()
    {
        try
        {
            _proc = OnEvent;
            foreach (var (min, max) in new (uint, uint)[]
            {
                (WinEventIds.EVENT_SYSTEM_FOREGROUND, WinEventIds.EVENT_SYSTEM_FOREGROUND),
                (WinEventIds.EVENT_SYSTEM_MOVESIZEEND, WinEventIds.EVENT_SYSTEM_MOVESIZEEND),
                (WinEventIds.EVENT_SYSTEM_MINIMIZESTART, WinEventIds.EVENT_SYSTEM_MINIMIZEEND),
                (WinEventIds.EVENT_OBJECT_SHOW, WinEventIds.EVENT_OBJECT_HIDE),
                (WinEventIds.EVENT_OBJECT_CLOAKED, WinEventIds.EVENT_OBJECT_UNCLOAKED),
            })
            {
                var h = SetWinEventHook(min, max, IntPtr.Zero, _proc, 0, 0, WINEVENT_OUTOFCONTEXT);
                if (h != IntPtr.Zero) BaseHooks.Add(h);
            }
            Installed = BaseHooks.Count > 0;
            if (!Installed) Log.Note("Window events: no hook could be installed (listeners fall back to polling)");
            _ui!.ShutdownStarted += (_, _) => Shutdown();
            // Someone asked for the extra sets before the base was in.
            ApplyLifecycle();
            ApplyLocation();
        }
        catch (Exception ex) { Installed = false; Log.Note("Window events unavailable: " + ex.Message); }
    }

    /// <summary>
    /// Turns create/destroy/name-change events on while the returned token lives (reference-counted; any thread).
    /// </summary>
    public static IDisposable RequireWindowLifecycle()
    {
        EnsureInstalled();
        lock (Gate) _lifecycleUsers++;
        Post(ApplyLifecycle);
        return new Token(() => { lock (Gate) _lifecycleUsers--; Post(ApplyLifecycle); });
    }

    /// <summary>Turns location-change events on while the returned token lives (reference-counted; any thread).</summary>
    public static IDisposable RequireLocation()
    {
        EnsureInstalled();
        lock (Gate) _locationUsers++;
        Post(ApplyLocation);
        return new Token(() => { lock (Gate) _locationUsers--; Post(ApplyLocation); });
    }

    /// <summary>The create/destroy/name-change hooks are on right now.</summary>
    public static bool LifecycleOn => LifecycleHooks.Count > 0;

    static void ApplyLifecycle()
    {
        try
        {
            if (_proc is null) return;
            bool want;
            lock (Gate) want = _lifecycleUsers > 0;
            if (want && LifecycleHooks.Count == 0)
            {
                foreach (var (min, max) in new (uint, uint)[]
                {
                    (WinEventIds.EVENT_OBJECT_CREATE, WinEventIds.EVENT_OBJECT_DESTROY),
                    (WinEventIds.EVENT_OBJECT_NAMECHANGE, WinEventIds.EVENT_OBJECT_NAMECHANGE),
                })
                {
                    var h = SetWinEventHook(min, max, IntPtr.Zero, _proc, 0, 0, WINEVENT_OUTOFCONTEXT);
                    if (h != IntPtr.Zero) LifecycleHooks.Add(h);
                }
            }
            else if (!want && LifecycleHooks.Count > 0)
            {
                foreach (var h in LifecycleHooks) UnhookWinEvent(h);
                LifecycleHooks.Clear();
            }
        }
        catch (Exception ex) { Log.Warn("Window lifecycle events: " + ex.Message); }
    }

    static void ApplyLocation()
    {
        try
        {
            if (_proc is null) return;
            bool want;
            lock (Gate) want = _locationUsers > 0;
            if (want && _locationHook == IntPtr.Zero)
                _locationHook = SetWinEventHook(WinEventIds.EVENT_OBJECT_LOCATIONCHANGE, WinEventIds.EVENT_OBJECT_LOCATIONCHANGE, IntPtr.Zero, _proc, 0, 0, WINEVENT_OUTOFCONTEXT);
            else if (!want && _locationHook != IntPtr.Zero) { UnhookWinEvent(_locationHook); _locationHook = IntPtr.Zero; }
        }
        catch (Exception ex) { Log.Warn("Window location events: " + ex.Message); }
    }

    static void Post(Action a)
    {
        var d = _ui;
        if (d is null || d.HasShutdownStarted) return;
        if (d.CheckAccess()) a();
        else d.BeginInvoke(a, DispatcherPriority.Background);
    }

    static void Shutdown()
    {
        try
        {
            foreach (var h in BaseHooks) UnhookWinEvent(h);
            foreach (var h in LifecycleHooks) UnhookWinEvent(h);
            if (_locationHook != IntPtr.Zero) UnhookWinEvent(_locationHook);
            if (_appBarHost is not null) UI.Apps.Edges.EdgesWin32.UnregisterAppBar(_appBarHost.Handle);
            BaseHooks.Clear(); LifecycleHooks.Clear(); _locationHook = IntPtr.Zero;
        }
        catch { }
    }

    static void OnEvent(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        // A native callback: nothing may escape it. One failing listener never stops the others.
        var list = Volatile.Read(ref _handlers);
        foreach (var d in list)
        {
            try { d(ev, hwnd, idObject, idChild); }
            catch (Exception ex) { try { Log.Warn("Window event listener: " + ex.Message); } catch { } }
        }
    }

    // ───────── full-screen apps (app-bar notifications) ─────────

    /// <summary>
    /// Raised on the main UI thread when Windows says an app went full screen or back (ABN_FULLSCREENAPP, the shell's
    /// own "rude window" signal: games, presentations, F11). A trigger only: re-read the state you care about.
    /// </summary>
    public static event Action? FullScreenChanged;

    static HwndSource? _appBarHost;
    static int _fullScreenUsers, _appBarMsg, _taskbarCreatedMsg;

    /// <summary>Turns full-screen notifications on while the returned token lives (reference-counted; UI thread).</summary>
    public static IDisposable RequireFullScreenNotifications()
    {
        EnsureInstalled();
        lock (Gate) _fullScreenUsers++;
        Post(ApplyFullScreen);
        return new Token(() => { lock (Gate) _fullScreenUsers--; Post(ApplyFullScreen); });
    }

    /// <summary>The app-bar registration is in place (otherwise callers keep polling).</summary>
    public static bool FullScreenNotificationsOn { get; private set; }

    static void ApplyFullScreen()
    {
        try
        {
            bool want;
            lock (Gate) want = _fullScreenUsers > 0;
            if (want && _appBarHost is null)
            {
                // A never-shown tool window (as Edges' host): app-bar callbacks need a real top-level window.
                var p = new HwndSourceParameters("Arctolite full-screen watch")
                {
                    WindowStyle = unchecked((int)0x80000000), // WS_POPUP
                    ExtendedWindowStyle = 0x80 | 0x08000000,  // tool window, no activate
                    Width = 0, Height = 0, PositionX = -32000, PositionY = -32000,
                };
                _appBarHost = new HwndSource(p);
                _appBarHost.AddHook(AppBarProc);
                _appBarMsg = 0x8000 /* WM_APP */ + 0x5F;
                _taskbarCreatedMsg = UI.Apps.Edges.EdgesWin32.RegisterWindowMessage("TaskbarCreated");
                FullScreenNotificationsOn = UI.Apps.Edges.EdgesWin32.RegisterAppBar(_appBarHost.Handle, _appBarMsg);
                if (!FullScreenNotificationsOn) Log.Note("Full-screen notifications unavailable (app-bar registration refused)");
            }
            else if (!want && _appBarHost is not null)
            {
                UI.Apps.Edges.EdgesWin32.UnregisterAppBar(_appBarHost.Handle);
                _appBarHost.RemoveHook(AppBarProc);
                _appBarHost.Dispose();
                _appBarHost = null;
                FullScreenNotificationsOn = false;
            }
        }
        catch (Exception ex) { FullScreenNotificationsOn = false; Log.Warn("Full-screen notifications: " + ex.Message); }
    }

    static IntPtr AppBarProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        try
        {
            if (msg == _appBarMsg && wParam.ToInt32() == UI.Apps.Edges.EdgesWin32.ABN_FULLSCREENAPP) FullScreenChanged?.Invoke();
            else if (msg == _taskbarCreatedMsg && _taskbarCreatedMsg != 0 && _appBarHost is not null)
                FullScreenNotificationsOn = UI.Apps.Edges.EdgesWin32.RegisterAppBar(_appBarHost.Handle, _appBarMsg); // Explorer restarted
        }
        catch (Exception ex) { Log.Warn("Full-screen notification: " + ex.Message); }
        return IntPtr.Zero;
    }

    sealed class Token : IDisposable
    {
        Action? _release;
        public Token(Action release) => _release = release;
        public void Dispose() => Interlocked.Exchange(ref _release, null)?.Invoke();
    }

    // ───────── Win32 ─────────

    delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);
    const uint WINEVENT_OUTOFCONTEXT = 0;
    [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventProc proc, uint pid, uint tid, uint flags);
    [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint flags);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);

    /// <summary>A top-level window (not a child control).</summary>
    public static bool IsTopLevel(IntPtr h) => h != IntPtr.Zero && GetAncestor(h, 2 /* GA_ROOT */) == h;

    /// <summary>The process that owns a window (0 when gone).</summary>
    public static int ProcessOf(IntPtr h) { GetWindowThreadProcessId(h, out int pid); return pid; }
}
