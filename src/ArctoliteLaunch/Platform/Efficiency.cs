using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using Arctolite.Core.Notifications;
using Arctolite.Core.Power;
using Arctolite.Services;
using Arctolite.UI.Notifications;
using Arctolite.UI.Seen;

namespace Arctolite.Platform;

/// <summary>
/// 3.19 whole-app efficiency mode (like Edge's). When no Arctolite window can be seen (every one minimised, hidden,
/// cloaked on another desktop or fully covered — <see cref="Presence"/>), nothing is busy (<see cref="Busy"/>: playing,
/// recording, downloading, an AI request, a mail sync, an alarm ringing) and no audio stream of ours is active, then
/// after <see cref="EfficiencyMachine.QuietPeriod"/> the whole process runs under EcoQoS with timer-resolution requests
/// ignored, at below-normal priority (not idle: alarms and timers stay on time) and low memory priority.
/// <para>
/// It ends at once — synchronously, on the thread that noticed — when a window becomes seen or activated, an Edges
/// handle is touched, a hotkey is pressed, an alarm or timer fires, a notification arrives or anything turns busy
/// (<see cref="Wake"/>). Threads that must never be throttled (the low-level mouse hook, raw input) call
/// <see cref="Eco.MarkCritical"/>, which opts them out of process EcoQoS explicitly. Child processes (llama-server)
/// keep their own rules. Event-driven: one one-shot timer, no polling. Off with Settings › Performance ›
/// "Efficiency mode in the background" or Settings › Advanced › Compatibility rendering. The decisions are Core's
/// <see cref="EfficiencyMachine"/> (unit-tested).
/// </para>
/// </summary>
public static class Efficiency
{
    static readonly object Gate = new();
    static readonly EfficiencyMachine Machine = new();
    sealed record Watch(Presence Presence, Window Window) { public IntPtr Hwnd; }
    static readonly List<Watch> Watched = new();
    static Dispatcher? _ui;
    static DispatcherTimer? _timer;
    static bool _installed, _enabled = true, _compat, _applied;
    static uint _oldPriorityClass;
    static readonly HashSet<string> LiveBusy = new();

    /// <summary>True while the process runs in efficiency mode.</summary>
    public static bool IsOn => _applied;
    public static int Entries => Machine.Entries;
    public static int Exits => Machine.Exits;

    /// <summary>Settings › Performance › Efficiency mode in the background, and Compatibility rendering (from Theme.Apply).</summary>
    public static void Configure(bool enabled, bool compatibility)
    {
        lock (Gate)
        {
            if (_enabled == enabled && _compat == compatibility) return;
            _enabled = enabled;
            _compat = compatibility;
        }
        Reevaluate();
    }

    /// <summary>Starts watching (UI thread, once, after start-up has settled — never during start-up).</summary>
    public static void Install(Application app)
    {
        if (_installed) return;
        _installed = true;
        _ui = app.Dispatcher;
        try
        {
            // Every window of any UI thread, as it loads (class handlers are app-wide).
            EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((s, _) => { if (s is Window w) Track(w); }));
            foreach (Window w in app.Windows) Track(w);
            app.Activated += (_, _) => Wake("activated");
            Busy.Entered += reason => Wake("busy: " + reason);
            Busy.Idle += Reevaluate;
            // Recordings and jobs with progress (downloads, transcribing, the AI island answering) are busy.
            NotificationHub.Live.Changed += SyncLive;
            SyncLive();
            app.Exit += (_, _) => Apply(false);
        }
        catch (Exception ex) { Log.Warn("Efficiency mode: " + ex.Message); return; }
        Log.Note("Efficiency mode: watching (" + (Enabled ? "on" : "off") + ")");
        Reevaluate();
    }

    static bool Enabled { get { lock (Gate) return _enabled && !_compat; } }

    /// <summary>
    /// Overlays that stay on screen over other apps (Edges' handles and Assist ball, the old edge handle and panel, the
    /// text-field helper chip) never mean "the user is looking at Arctolite" — but touching one wakes it up at once.
    /// </summary>
    static bool Ignored(Window w) =>
        w is UI.Apps.Edges.HandleWindow or UI.Apps.Edges.AssistWindow or UI.Apps.Edges.Input.TextFieldChip or UI.EdgeHandleWindow or UI.EdgePanelWindow;

    static readonly HashSet<Window> Seen = new();

    static void Track(Window w)
    {
        try
        {
            lock (Gate) if (!Seen.Add(w)) return;
            w.Closed += (_, _) => { lock (Gate) Seen.Remove(w); };
            if (Ignored(w))
            {
                w.PreviewStylusDown += (_, _) => Wake("overlay touch");
                w.PreviewTouchDown += (_, _) => Wake("overlay touch");
                w.PreviewMouseDown += (_, _) => Wake("overlay click");
                return;
            }
            var p = Presence.For(w);
            var watch = new Watch(p, w) { Hwnd = new System.Windows.Interop.WindowInteropHelper(w).Handle };
            lock (Gate) Watched.Add(watch);
            p.Changed += (_, _) =>
            {
                if (watch.Hwnd == IntPtr.Zero) watch.Hwnd = new System.Windows.Interop.WindowInteropHelper(w).Handle;
                if (p.IsSeen) Wake("window seen"); else Reevaluate();
            };
            w.Activated += (_, _) => Wake("window activated");
            w.Closed += (_, _) => { lock (Gate) Watched.Remove(watch); Reevaluate(); };
            if (p.IsSeen) Wake("window loaded");
        }
        catch (Exception ex) { Log.Info("Efficiency mode (window): " + ex.Message); }
    }

    /// <summary>Seen by Presence and on a monitor (an off-screen helper window parked at -32000 is nobody's view).</summary>
    static bool IsSeen(Watch w)
    {
        if (!w.Presence.IsSeen) return false;
        try { return w.Hwnd == IntPtr.Zero || Win.MonitorFromWindow(w.Hwnd, 0 /* MONITOR_DEFAULTTONULL */) != IntPtr.Zero; }
        catch { return true; }
    }

    static void SyncLive()
    {
        try
        {
            var items = NotificationHub.Live.Items;
            var now = items.Where(a => a.Kind == LiveKind.Progress || a.Alert).Select(a => a.Id).ToHashSet();
            List<string> started, ended;
            lock (LiveBusy)
            {
                started = now.Where(id => !LiveBusy.Contains(id)).ToList();
                ended = LiveBusy.Where(id => !now.Contains(id)).ToList();
                LiveBusy.Clear();
                LiveBusy.UnionWith(now);
            }
            foreach (var id in started) Busy.Set(LiveKey(id), "live activity " + id, true);
            foreach (var id in ended) Busy.Set(LiveKey(id), "", false);
        }
        catch (Exception ex) { Log.Info("Efficiency mode (live activities): " + ex.Message); }
    }

    static readonly Dictionary<string, object> LiveKeys = new();
    static object LiveKey(string id) { lock (LiveKeys) { if (!LiveKeys.TryGetValue(id, out var k)) LiveKeys[id] = k = new object(); return k; } }

    static EfficiencyFacts Facts()
    {
        bool seen = false;
        lock (Gate) foreach (var w in Watched) if (IsSeen(w)) { seen = true; break; }
        return new EfficiencyFacts(Enabled, seen, Busy.Any);
    }

    /// <summary>
    /// Leaves efficiency mode now, on the calling thread (any thread; cheap when it isn't on), and starts the quiet
    /// period again. Call it first thing from input that must feel instant (Edges' handles, hotkeys).
    /// </summary>
    public static void Wake(string reason)
    {
        if (!_installed) return;
        EfficiencyStep step;
        EfficiencyFacts f;
        lock (Gate) { f = Facts(); step = Machine.Wake(f, DateTime.UtcNow); }
        if (step.Exit) Exit(reason);
        SettleTimer(f);
        Arm(step);
    }

    /// <summary>Something changed (a window hidden, busy work ended, a setting): re-decide on the UI thread.</summary>
    public static void Reevaluate()
    {
        if (!_installed) return;
        EfficiencyStep step;
        EfficiencyFacts f;
        lock (Gate) { f = Facts(); step = Machine.Update(f, DateTime.UtcNow); }
        if (step.Exit) Exit("changed");
        SettleTimer(f);
        Arm(step);
    }

    static void Exit(string reason)
    {
        Apply(false);
        // Wake can run on a low-level hook's thread, which must answer Windows at once: the log write (file I/O) goes elsewhere.
        if (EfficiencyMachine.ShouldLog(Machine.Exits))
        {
            var line = $"Efficiency mode: off ({reason}; {Machine.Entries} on / {Machine.Exits} off so far)";
            ThreadPool.UnsafeQueueUserWorkItem(_ => Log.Note(line), null);
        }
    }

    static void Arm(EfficiencyStep step)
    {
        var ui = _ui;
        if (ui is null) return;
        if (!ui.CheckAccess()) { ui.BeginInvoke(() => Arm(step), DispatcherPriority.Background); return; }
        if (step.CheckAudio) { CheckAudio(); return; }
        if (step.Enter) { Enter(); return; }
        if (step.Arm is not { } wait) { _timer?.Stop(); return; }
        if (_timer is null)
        {
            _timer = new DispatcherTimer(DispatcherPriority.Background, ui);
            _timer.Tick += (_, _) => { _timer!.Stop(); try { Due(); } catch (Exception ex) { Log.Info("Efficiency mode (timer): " + ex.Message); } };
        }
        _timer.Stop();
        _timer.Interval = wait > TimeSpan.FromMilliseconds(100) ? wait : TimeSpan.FromMilliseconds(100);
        _timer.Start();
    }

    static void Due()
    {
        EfficiencyStep step;
        EfficiencyFacts f;
        lock (Gate) { f = Facts(); step = Machine.Due(f, DateTime.UtcNow); }
        if (step.Exit) Exit("changed");
        SettleTimer(f);
        Arm(step);
    }

    static async void CheckAudio()
    {
        bool? active;
        try { active = await AudioSessions.OwnStreamActiveAsync(); }
        catch { active = null; }
        try
        {
            EfficiencyStep step;
            EfficiencyFacts f;
            lock (Gate) { f = Facts(); step = Machine.AudioChecked(active, f, DateTime.UtcNow); }
            if (step.Exit) Exit("changed");
            SettleTimer(f);
            Arm(step);
        }
        catch (Exception ex) { Log.Info("Efficiency mode (audio check): " + ex.Message); } // async void: never let it escape
    }

    static void Enter()
    {
        // The last word: something may have turned busy or visible in the same instant.
        EfficiencyStep check;
        lock (Gate) check = Machine.Update(Facts(), DateTime.UtcNow);
        if (check.Exit) { Arm(check); return; }
        Apply(true);
        if (EfficiencyMachine.ShouldLog(Machine.Entries)) Log.Note($"Efficiency mode: on ({Machine.Entries} on / {Machine.Exits} off so far)");
    }

    // ───────── the process ─────────

    static readonly object ApplyGate = new();
    static bool _timerIgnored;

    /// <summary>
    /// Between full efficiency mode and normal: while no window is seen (even if something plays), timer-resolution
    /// requests are ignored — nobody sees frames, and audio is buffer-driven. Not while Arctolite itself holds a fine
    /// timer on purpose (<see cref="TimerResolution.Held"/>: the Player playing). Windows 11 already does this for a
    /// hidden process that makes no sound; this covers one that does.
    /// </summary>
    static void SettleTimer(EfficiencyFacts f)
    {
        bool want = f.Enabled && !f.AnySeen && !TimerResolution.Held;
        lock (ApplyGate)
        {
            if (want == _timerIgnored) return;
            _timerIgnored = want;
            if (_applied) return; // efficiency mode already ignores them (and restores this layer when it ends)
            SetThrottling(want ? Win.PROCESS_POWER_THROTTLING_IGNORE_TIMER_RESOLUTION : 0);
        }
    }

    static void SetThrottling(uint mask)
    {
        try
        {
            var s = new Win.POWER_THROTTLING_STATE { Version = 1, ControlMask = mask, StateMask = mask };
            Win.SetProcessInformation(Win.GetCurrentProcess(), Win.ProcessPowerThrottling, ref s, (uint)Marshal.SizeOf<Win.POWER_THROTTLING_STATE>());
        }
        catch { }
    }

    /// <summary>On: EcoQoS + ignore timer resolution, below-normal priority, low memory priority. Off: all restored.</summary>
    static void Apply(bool on)
    {
        lock (ApplyGate)
        {
            if (on == _applied) return;
            _applied = on;
            try
            {
                var h = Win.GetCurrentProcess();
                uint control = Win.PROCESS_POWER_THROTTLING_EXECUTION_SPEED | Win.PROCESS_POWER_THROTTLING_IGNORE_TIMER_RESOLUTION;
                // Off: back to the timer-only layer (SettleTimer) or, with ControlMask 0, to Windows' own default.
                uint off = _timerIgnored ? Win.PROCESS_POWER_THROTTLING_IGNORE_TIMER_RESOLUTION : 0;
                var s = new Win.POWER_THROTTLING_STATE { Version = 1, ControlMask = on ? control : off, StateMask = on ? control : off };
                uint size = (uint)Marshal.SizeOf<Win.POWER_THROTTLING_STATE>();
                if (!Win.SetProcessInformation(h, Win.ProcessPowerThrottling, ref s, size) && on)
                {
                    // Windows 10: no IGNORE_TIMER_RESOLUTION.
                    s.ControlMask = s.StateMask = Win.PROCESS_POWER_THROTTLING_EXECUTION_SPEED;
                    Win.SetProcessInformation(h, Win.ProcessPowerThrottling, ref s, size);
                }
                if (on)
                {
                    _oldPriorityClass = Win.GetPriorityClass(h);
                    // Only lower a normal (or higher) class; a user who set Low in Task Manager keeps it.
                    if (_oldPriorityClass is Win.NORMAL_PRIORITY_CLASS or Win.ABOVE_NORMAL_PRIORITY_CLASS or Win.HIGH_PRIORITY_CLASS)
                        Win.SetPriorityClass(h, Win.BELOW_NORMAL_PRIORITY_CLASS);
                    else _oldPriorityClass = 0;
                }
                else if (_oldPriorityClass != 0)
                {
                    Win.SetPriorityClass(h, _oldPriorityClass);
                    _oldPriorityClass = 0;
                }
                var m = new Win.MEMORY_PRIORITY_INFORMATION { MemoryPriority = on ? Win.MEMORY_PRIORITY_LOW : Win.MEMORY_PRIORITY_NORMAL };
                Win.SetProcessInformation(h, Win.ProcessMemoryPriority, ref m, (uint)Marshal.SizeOf<Win.MEMORY_PRIORITY_INFORMATION>());
            }
            catch (Exception ex) { Log.Info("Efficiency mode (process): " + ex.Message); }
        }
    }

    static class Win
    {
        public const uint PROCESS_POWER_THROTTLING_EXECUTION_SPEED = 0x1;
        public const uint PROCESS_POWER_THROTTLING_IGNORE_TIMER_RESOLUTION = 0x4;
        public const int ProcessMemoryPriority = 0;  // PROCESS_INFORMATION_CLASS
        public const int ProcessPowerThrottling = 4;
        public const uint MEMORY_PRIORITY_LOW = 2, MEMORY_PRIORITY_NORMAL = 5;
        public const uint NORMAL_PRIORITY_CLASS = 0x20, BELOW_NORMAL_PRIORITY_CLASS = 0x4000, ABOVE_NORMAL_PRIORITY_CLASS = 0x8000, HIGH_PRIORITY_CLASS = 0x80;

        [StructLayout(LayoutKind.Sequential)] public struct POWER_THROTTLING_STATE { public uint Version, ControlMask, StateMask; }
        [StructLayout(LayoutKind.Sequential)] public struct MEMORY_PRIORITY_INFORMATION { public uint MemoryPriority; }

        [DllImport("kernel32.dll")] public static extern IntPtr GetCurrentProcess();
        [DllImport("user32.dll")] public static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool SetProcessInformation(IntPtr process, int infoClass, ref POWER_THROTTLING_STATE info, uint size);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool SetProcessInformation(IntPtr process, int infoClass, ref MEMORY_PRIORITY_INFORMATION info, uint size);
        [DllImport("kernel32.dll")] public static extern uint GetPriorityClass(IntPtr process);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool SetPriorityClass(IntPtr process, uint priorityClass);
    }
}
