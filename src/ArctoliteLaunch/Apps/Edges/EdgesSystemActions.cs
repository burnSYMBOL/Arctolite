using System.Diagnostics;
using System.IO;
using Arctolite.Core.Apps.Edges;
using Arctolite.Services;
using K = Arctolite.UI.Apps.Edges.EdgesWin32;

namespace Arctolite.UI.Apps.Edges;

/// <summary>
/// The system actions Arctolite Edges adds to <see cref="SystemActions"/>: Windows shortcuts (sent with SendInput to
/// the app in front, which keeps focus because Edges' windows never take it), the active window, power, volume,
/// brightness and media, Arctolite Center and the launcher, plus Edges' own (Orbit, the gesture pad, Assist).
/// </summary>
internal static class EdgesSystemActions
{
    static bool _done;

    public static void Register()
    {
        if (_done) return;
        _done = true;
        void Add(string key, string name, string category, string glyph, Action run, Func<bool>? available = null) =>
            SystemActions.Register(new SystemAction(key, name, category, glyph, run) { IsAvailable = available });

        // Windows
        Add(EdgeActions.Start, "Start menu", "Windows", "", () => K.Chord(K.VK_LWIN));
        Add(EdgeActions.TaskView, "Task View", "Windows", "", () => K.Chord(K.VK_LWIN, K.VK_TAB));
        Add(EdgeActions.Desktop, "Show desktop", "Windows", "", () => K.Chord(K.VK_LWIN, (ushort)'D'));
        Add(EdgeActions.QuickSettings, "Quick settings", "Windows", "", () => K.Chord(K.VK_LWIN, (ushort)'A'));
        Add(EdgeActions.Notifications, "Notifications", "Windows", "", () => K.Chord(K.VK_LWIN, (ushort)'N'));
        Add(EdgeActions.Search, "Windows search", "Windows", "", () => K.Chord(K.VK_LWIN, (ushort)'S'));
        Add(EdgeActions.Back, "Back", "Windows", "", () => K.Chord(K.VK_MENU, K.VK_LEFT));
        Add(EdgeActions.PreviousApp, "Previous app", "Windows", "", () => K.Chord(K.VK_MENU, K.VK_TAB));
        Add(EdgeActions.Minimize, "Minimise window", "Windows", "", () => K.Minimize(K.ActiveAppWindow()));
        Add(EdgeActions.Maximize, "Maximise or restore window", "Windows", "", () => K.ToggleMaximize(K.ActiveAppWindow()));
        Add(EdgeActions.Close, "Close window", "Windows", "", () => K.Close(K.ActiveAppWindow()));
        Add(EdgeActions.Settings, "Windows Settings", "Windows", "", () => Shell("ms-settings:"));
        Add(EdgeActions.TaskManager, "Task Manager", "Windows", "\uE9D9", SecurityOptions.TaskManager);
        // Windows keeps the real secure attention sequence to itself: sent only where policy and UI access allow, otherwise Arctolite's own security options.
        Add(EdgeActions.CtrlAltDel, "Ctrl+Alt+Delete (security options)", "Windows", "\uE72E", SecurityOptions.Run);

        // Capture
        Add(EdgeActions.Snip, "Screenshot (snip)", "Capture", "", () => K.Chord(K.VK_LWIN, K.VK_SHIFT, (ushort)'S'));

        // System
        Add(EdgeActions.Lock, "Lock", "System", "", () => K.LockWorkStation());
        Add(EdgeActions.Sleep, "Sleep", "System", "", () => ConfirmOverlay.Ask("Put the PC to sleep?", "Sleep", () =>
            // 3.20.2: never sleep from inside the tap (that froze the UI thread mid-touch for the whole sleep, and
            // touch could come back dead): once the tap has finished, through the same path as Home's power menu
            // (Modern Standby aware, the suspend call off the UI thread).
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                var err = PowerService.Run(PowerAction.Sleep);
                if (err is not null) Log.Note("Edges: sleep failed: " + err);
            }, System.Windows.Threading.DispatcherPriority.ApplicationIdle)));
        Add(EdgeActions.Center, "Arctolite Center", "System", "", OpenCenter);
        Add(EdgeActions.Launcher, Brand.Name, "System", "", ShowLauncher);
        Add(EdgeActions.ArctoliteTaskView, Brand.Name + " Task view", "System", "\uE7C4", OpenSwitcher);
        Add(EdgeActions.Brighter, "Brightness up", "System", "", () => StepBrightness(+10));
        Add(EdgeActions.BrightnessSlider, "Brightness slider", "System", "\uE706", () => LevelPanel.Open(LevelKind.Brightness)); // 3.21
        Add(EdgeActions.Dimmer, "Brightness down", "System", "", () => StepBrightness(-10));

        // Media
        Add(EdgeActions.VolumeUp, "Volume up", "Media", "", () => K.Chord(K.VK_VOLUME_UP));
        Add(EdgeActions.VolumeDown, "Volume down", "Media", "", () => K.Chord(K.VK_VOLUME_DOWN));
        Add(EdgeActions.VolumeSlider, "Volume slider", "Media", "\uE767", () => LevelPanel.Open(LevelKind.Volume)); // 3.21
        Add(EdgeActions.Mute, "Mute", "Media", "", () => K.Chord(K.VK_VOLUME_MUTE));
        Add(EdgeActions.PlayPause, "Play or pause", "Media", "", () => K.Chord(K.VK_MEDIA_PLAY_PAUSE));
        Add(EdgeActions.Next, "Next track", "Media", "", () => K.Chord(K.VK_MEDIA_NEXT));
        Add(EdgeActions.Previous, "Previous track", "Media", "", () => K.Chord(K.VK_MEDIA_PREV));

        // Arctolite Edges itself
        Add(EdgeActions.Orbit, "Orbit (radial menu)", "System", "", () => EdgesService.Current?.ShowOrbitAtPointer(), () => EdgesService.Current?.IsRunning == true);
        Add(EdgeActions.GesturePad, "Gesture pad", "System", "", () => EdgesService.Current?.ShowGesturePad(), () => EdgesService.Current?.IsRunning == true);
        Add(EdgeActions.AssistPanel, "Assist menu", "System", "", () => EdgesService.Current?.ShowAssistPanel(), () => EdgesService.Current?.IsRunning == true);
        Add(EdgeActions.AssistToggle, "Show or hide Assist", "System", "", () =>
        {
            EdgesApp.Config.Assist.Enabled = !EdgesApp.Config.Assist.Enabled;
            EdgesApp.Save();
        });
        Add(EdgeActions.Hub, "Arctolite Edges settings", "System", "", () => EdgesApp.Open(null));

        // In-app commands ("cmd:page.next") and keyboard shortcuts ("keys:Alt+Left") for per-app gestures.
        EdgesAppActions.Register();
    }

    static void Shell(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) { Log.Warn($"Edges: open {target}: " + ex.Message); }
    }

    /// <summary>Brightness of the built-in screen through WMI (WmiMonitorBrightnessMethods). Slow, so off the UI thread.</summary>
    static void StepBrightness(int delta)
    {
        Task.Run(() =>
        {
            lock (BrightnessGate)
            {
                // Repeated slides queue up: each step reads the value the previous one set.
                // 3.21: every screen Arctolite can reach (external monitors through DDC/CI too).
                var cur = EdgesBrightness.Read();
                if (cur is null) { Log.Warn("Edges: no screen here lets its brightness be changed"); return; }
                int target = Math.Clamp((int)Math.Round((cur.Value + delta) / 10.0) * 10, 0, 100);
                EdgesBrightness.Set(target);
            }
        });
    }

    static readonly object BrightnessGate = new();

    static int _brightTarget = -1;
    static bool _brightBusy;

    /// <summary>
    /// Sets the brightness while a finger slides along a handle: WMI is slow, so a background loop always applies the
    /// latest value asked for and skips the ones overtaken in the meantime.
    /// </summary>
    public static void SetBrightnessLive(int percent)
    {
        lock (BrightnessGate)
        {
            _brightTarget = Math.Clamp(percent, 0, 100);
            if (_brightBusy) return;
            _brightBusy = true;
        }
        Task.Run(() =>
        {
            while (true)
            {
                int t;
                lock (BrightnessGate)
                {
                    t = _brightTarget;
                    _brightTarget = -1;
                    if (t < 0) { _brightBusy = false; return; }
                }
                try { EdgesBrightness.Set(t); } // 3.21: every screen it can reach
                catch (Exception ex) { Log.Warn("Edges: brightness: " + ex.Message); }
            }
        });
    }

    /// <summary>Arctolite's own Task view (the launcher's window switcher).</summary>
    static void OpenSwitcher()
    {
        if (EdgesApp.OpenSwitcherHook is { } hook) { hook(); return; }
        StartLauncher("--windows");
    }

    static void OpenCenter()
    {
        if (EdgesApp.OpenCenterHook is { } hook) { hook(); return; }
        StartLauncher("--center");
    }

    static void ShowLauncher()
    {
        if (EdgesApp.ShowLauncherHook is { } hook) { hook(); return; }
        StartLauncher("--show");
    }

    /// <summary>No launcher hook yet (still starting): hand the switch to Arctolite.exe (which forwards it to the running copy).</summary>
    static void StartLauncher(string arg)
    {
        foreach (var exe in new[] { PinService.PinTarget, Storage.ExePath }.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!File.Exists(exe)) continue;
            try
            {
                Process.Start(new ProcessStartInfo(exe, arg) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) ?? "" })?.Dispose();
                return;
            }
            catch (Exception ex) { Log.Warn($"Edges: start {exe}: " + ex.Message); }
        }
        EdgesService.Current?.Flash($"{Brand.Name} couldn't be opened");
    }
}
