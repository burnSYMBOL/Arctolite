using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using Arctolite.Services;
using Arctolite.Services.Discovery;

namespace Arctolite;

public sealed class App : Application
{
    readonly SingleInstance _instance;
    readonly string[] _args;
    DataService? _data;
    StaWorker? _sta;
    AppLibrary? _library;
    LauncherWindow? _window;

    public TrayService? Tray { get; private set; }
    /// <summary>The previous run ended in a crash (shown once as a toast).</summary>
    public bool CrashedLastTime { get; set; }
    static string CrashMarker => Path.Combine(Storage.LogDir, "last-crash.txt");
    /// <summary>Written at start, deleted once the launcher has drawn on screen.</summary>
    static string StartMarker => Path.Combine(Storage.LogDir, "starting.txt");
    public bool IsExiting { get; private set; }

    public App(SingleInstance instance, string[] args)
    {
        _instance = instance;
        _args = args;
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        System.Windows.Forms.Application.EnableVisualStyles();
        DispatcherUnhandledException += OnDispatcherException;
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            Log.Error("Unhandled exception (fatal)", e.ExceptionObject as Exception);
            try { File.WriteAllText(CrashMarker, DateTime.Now.ToString("o") + Environment.NewLine + e.ExceptionObject); } catch { }
        };
        TaskScheduler.UnobservedTaskException += (_, e) => { Log.Error("Unobserved task exception", e.Exception); e.SetObserved(); };
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // Nothing that goes wrong while starting may leave Arctolite running with no window.
        try { StartCore(); }
        catch (Exception ex) { StartFailed(ex); }
    }

    void StartFailed(Exception ex)
    {
        Log.Error($"Start-up failed (step: {_step})", ex);
        if (_window is not null)
        {
            _window.ForceVisible("start-up failed at " + _step + " (" + ex.Message + ")");
            _startSettled = true;
            // Whatever start-up queued for later (Edges, Messages, AI hotkeys…) still runs.
            Dispatcher.BeginInvoke(() => StartupWork.Begin("start-up failed"), DispatcherPriority.ApplicationIdle);
            // Still hear the next start (or it would take this copy for a stuck one and end it).
            ListenForOtherCopies();
            return;
        }
        // No window to show: say so and quit, so the next start (in safe mode, the marker stays) isn't handed to a
        // copy that can't do anything.
        try
        {
            MessageBox.Show($"{Brand.Name} couldn't start ({ex.Message}).\n\nOpen it again to start in safe mode. Details are in {Storage.LogDir}.", Brand.Name, MessageBoxButton.OK, MessageBoxImage.Error);
        }
        catch { }
        try { _instance.Dispose(); } catch { }
        Shutdown(2);
    }

    void StartCore()
    {
        Arctolite.UI.ScrollBars.ApplyGlobally(this); // the modern scroll bar in every window (home, Files, apps)
        var sw = Stopwatch.StartNew();
        try
        {
            if (File.Exists(CrashMarker))
            {
                CrashedLastTime = true;
                File.Move(CrashMarker, CrashMarker + ".seen", true);
            }
        }
        catch { }
        Log.Note($"Started {Storage.Version} ({string.Join(' ', _args)})");
        // The last start never got the launcher on screen (or --safe): use the plain blurred wallpaper this time.
        try
        {
            bool safe = _args.Any(a => a.Equals("--safe", StringComparison.OrdinalIgnoreCase));
            if (safe || File.Exists(StartMarker))
            {
                LauncherWindow.SafeMode = true;
                Log.Note(safe ? "Safe start (--safe)" : "The last start didn't reach the screen: safe start this time (plain background; search bar placement, resume, what's-new and Edges off)");
            }
            Directory.CreateDirectory(Path.GetDirectoryName(StartMarker)!);
            File.WriteAllText(StartMarker, DateTime.Now.ToString("O"));
        }
        catch { }
        StartHangWatch();
        Step("loading settings");
        _data = new DataService();
        _data.Load(); // (loading moves a saved Frosted or Gray look, or the see-through background, on: SettingsSanitizer.MigrateLooks)
        TutorialRecovery.RestorePending(_data); // a tour that didn't finish last time: Home as it was before it
        // The global switches (Settings › General › Use AI features, Settings › Privacy › Microphone), before anything reads them.
        Arctolite.Core.Settings.AIGate.Apply(_data.Settings.General);
        Arctolite.Core.Settings.MicrophoneGate.Apply(_data.Settings.General);
        // 3.18: how much this PC can take (logged once; Settings › Advanced › Device class overrides it).
        try { DeviceDetect.Apply(_data.Settings.Advanced.DeviceClass); } catch (Exception ex) { Log.Warn("Device class: " + ex.Message); }
        _sta = new StaWorker($"{Brand.Name} shell worker", Core.Power.EcoWork.Scan);
        var icons = new IconService(_sta, _data);
        _library = new AppLibrary(_data, _sta);
        var launch = new LaunchService();

        Step("creating the launcher window");
        Tray = new TrayService();
        _window = new LauncherWindow(this, _data, _library, icons, launch);
        Tray.OpenLauncher += () => _window.ShowLauncher();
        Tray.OpenSettings += () => _window.OpenSettings();
        Tray.OpenGlassCenter += () => _window.ToggleGlassCenter();
        Tray.OpenFiles += () => _window.OpenArctoliteFiles(null);
        Tray.OpenPlayer += () => _window.OpenArctolitePlayer(null);
        Tray.OpenPhotos += () => _window.OpenArctolitePhotos(null);
        Tray.OpenBrowser += () => _window.OpenArctoliteBrowser(null);
        Tray.Refresh += async () => { await _library.RescanAsync(); Tray.ShowBalloon($"{Brand.Name}", $"{_library.Count} apps found."); };
        Tray.PauseChanged += paused => { _data.Settings.Activation.Paused = paused; _data.SettingsUpdated(); };
        Tray.StartupChanged += on => { _data.Settings.Startup.LaunchAtLogin = on; _data.SettingsUpdated(); };
        Tray.Restart += () => RelaunchFrom(Storage.ExePath, "--show");
        Tray.Exit += () => Exit();
        Tray.Visible = _data.Settings.Activation.TrayIcon;

        // Every step from here is on its own: one failing must never keep the launcher off the screen.
        _window.WatchFirstRender();
        _window.FirstRendered += () => { _startSettled = true; _seenOnScreen = _window.IsLauncherVisible && _window.IsOnAScreen; Step("launcher drew its first frame" + (_seenOnScreen ? " on screen" : " (not showing)"), log: true); };
        // 3.18 "Home first, the rest later": deferred start-up work (StartupWork) begins once that frame is on screen.
        // (After _startSettled, so a slow job can never look like a hung start to the hang watch.)
        _window.FirstRendered += () => Dispatcher.BeginInvoke(() => StartupWork.Begin("first frame"), DispatcherPriority.ApplicationIdle);
        Step("initializing the launcher");
        try { _window.Initialize(); } catch (Exception ex) { Log.Error("Launcher initialize", ex); }
        try { GlassCenterShortcuts.ApplyJumpList(this); } catch (Exception ex) { Log.Error("Jump list", ex); }
        ListenForOtherCopies();
        Log.Info($"Startup in {sw.ElapsedMilliseconds} ms (data in {Storage.DataDir})");

        bool atLogin = _args.Any(a => a.Equals("--startup", StringComparison.OrdinalIgnoreCase));
        bool direct = _data.Settings.General.FirstRunDone && _args.Any(a => a.Equals("--center", StringComparison.OrdinalIgnoreCase) || a.Equals("--apps", StringComparison.OrdinalIgnoreCase) || a.Equals("--windows", StringComparison.OrdinalIgnoreCase) || a.Equals("--files", StringComparison.OrdinalIgnoreCase) || a.Equals("--player", StringComparison.OrdinalIgnoreCase) || a.Equals("--photos", StringComparison.OrdinalIgnoreCase) || a.Equals("--browser", StringComparison.OrdinalIgnoreCase)
            || ArctoliteApps.All.Any(x => a.Equals(x.Arg, StringComparison.OrdinalIgnoreCase)) || a.StartsWith("arctolite-", StringComparison.OrdinalIgnoreCase));
        if (direct)
        {
            // Started from a jump-list task or the Arctolite Center shortcut: do just that.
            _window.ParkOnTaskbar();
            try { File.Delete(StartMarker); } catch { }
            _window.HandleArgs(_args);
            _startSettled = true; // an app was opened; the launcher isn't meant to show, so the hang watch stands down
            Dispatcher.BeginInvoke(() => StartupWork.Begin("an app was opened directly"), DispatcherPriority.ApplicationIdle);
        }
        else if (!atLogin || _data.Settings.Startup.ShowAtLogin || !_data.Settings.General.FirstRunDone)
        {
            Step("showing the launcher", log: true);
            try { _window.ShowLauncher(_args.Any(a => a.Equals("--settings", StringComparison.OrdinalIgnoreCase)) ? "General" : null); }
            catch (Exception ex) { Log.Error("Showing the launcher", ex); _window.ForceVisible("showing it failed (" + ex.Message + ")"); }
            // Not on screen a few seconds later (an error, or a background this PC can't draw): show it the safe way.
            // (IsLauncherVisible: shown, not minimized and not being put away — a launcher tucked away right after it
            // opened counts as not on screen.) Checked at 4 and 10 s; only a launcher seen on screen clears the marker
            // that makes the next start a safe one.
            int checks = 0;
            var watch = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromSeconds(4) };
            watch.Tick += (_, _) =>
            {
                checks++;
                watch.Interval = TimeSpan.FromSeconds(6);
                // Seen on screen when it first drew (and maybe put away by the user since — leave it), or on screen now.
                // (Waiting behind an Arctolite app opened from it counts as on screen: it's there, just under the app.)
                bool ok = _window.HasRendered && (_seenOnScreen || ((_window.IsLauncherVisible || _window.IsBehindArctoliteApp) && _window.IsOnAScreen));
                if (ok) { watch.Stop(); try { File.Delete(StartMarker); } catch { } Step("launcher confirmed on screen", log: true); return; }
                // It drew, then was put away while the user is in another app (they opened one): never pop it over that
                // app. It's one click away (taskbar, tray, shortcut); the marker stays, so the next start is a safe one.
                if (_window.HasRendered && !_window.IsLauncherVisible && _window.AnotherAppInFront)
                {
                    watch.Stop();
                    Step("launcher put away while another app is in front: not forced back", log: true);
                    return;
                }
                _window.ForceVisible(!_window.IsVisible ? "not visible after start" : !_window.IsLauncherVisible ? "minimized or put away right after start" : "no frame drawn after start");
                if (checks >= 2) watch.Stop();
            };
            watch.Start();
        }
        else
        {
            _window.ParkOnTaskbar(); // started hidden at sign-in: still one click away on the taskbar
            try { File.Delete(StartMarker); } catch { } // not shown on purpose: nothing to judge the next start by
            _startSettled = true;
            Dispatcher.BeginInvoke(() => StartupWork.Begin("started hidden at sign-in"), DispatcherPriority.ApplicationIdle);
        }

        QueueDeferredStartup();
    }

    /// <summary>
    /// 3.18: the start-up work Home's first frame doesn't need, in the order it runs after that frame (StartupWork).
    /// The cached library is already on screen; the fresh scan, pin repair and update check follow.
    /// </summary>
    void QueueDeferredStartup()
    {
        var data = _data!;
        var library = _library!;
        // Pin repair reads the taskbar's shortcuts (disk + shell COM): on the shell worker, not the UI thread.
        StartupWork.Add("pin repair", Core.Startup.StartupStage.Later, () => _ = _sta!.Run(() => { PinService.RepairPins(); return 0; }));
        // Nothing cached (first run, or the cache was lost): scan right after the first frame, so Home fills at once.
        library.StartupScanPending = true;
        StartupWork.Add("app library scan", data.Library.Entries.Count == 0 ? Core.Startup.StartupStage.FirstFrame : Core.Startup.StartupStage.Soon, async () =>
        {
            try { await library.RescanAsync(); library.StartWatching(); }
            catch (Exception ex) { Log.Warn("App library scan: " + ex.Message); }
            finally { library.StartupScanPending = false; }
        });
        // 3.20.3: windows whose picture died across a sleep or a lock get it rebuilt (safe starts too).
        StartupWork.Add("redraw kick", Core.Startup.StartupStage.Later, () => UI.RedrawKick.Install(Dispatcher));
        // 3.20.2: touch that goes deaf (seen after waking from sleep) restarts Arctolite instead of needing Task Manager.
        if (!_args.Any(x => x.Equals("--safe", StringComparison.OrdinalIgnoreCase)))
            StartupWork.Add("touch health", Core.Startup.StartupStage.Later, () => UI.TouchHealth.Start(() => RelaunchFrom(Storage.ExePath, $"--show --after {Environment.ProcessId}")));
        StartupWork.Add("update check", Core.Startup.StartupStage.Idle, async () =>
        {
            try
            {
                if (data.Settings.Advanced.CheckForUpdates && (data.Settings.Advanced.LastUpdateCheck is null || (DateTime.Now - data.Settings.Advanced.LastUpdateCheck.Value).TotalHours > 24))
                {
                    var (info, _) = await UpdateService.CheckAsync(data.Settings.Advanced.UpdateRepository);
                    data.Settings.Advanced.LastUpdateCheck = DateTime.Now;
                    data.SettingsUpdated();
                    if (info is not null) Tray?.ShowBalloon($"{Brand.Name} update available", $"Version {info.Version} is ready to download. Open Settings › Advanced.");
                }
            }
            catch (Exception ex) { Log.Warn("Update check: " + ex.Message); }
        });

        // Memory goes back to Windows once Arctolite has sat in the background for a while (never during start-up).
        IdleMemory.Start(this, () => IsExiting || data.Settings.Advanced.CompatibilityRendering);
        StartupWork.SettledChanged += () => IdleMemory.StartupDone(this);
        // 3.19: whole-app efficiency mode while nobody looks at Arctolite and nothing plays (never during start-up).
        StartupWork.SettledChanged += () => { try { Platform.Efficiency.Install(this); } catch (Exception ex) { Log.Warn("Efficiency mode: " + ex.Message); } };

        // Compatibility rendering (the 3.18 escape hatch): no waiting for the first frame — the deferred work runs at
        // the first idle moments, close to how 3.17 ran it.
        if (data.Settings.Advanced.CompatibilityRendering)
            Dispatcher.BeginInvoke(() => StartupWork.Begin("compatibility rendering", scale: 0.25), DispatcherPriority.ApplicationIdle);
        // A frame that never comes (an odd display setup) mustn't hold back Edges, Messages or the scan for good.
        var fallback = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(10) };
        fallback.Tick += (_, _) => { fallback.Stop(); StartupWork.Begin("no first frame after 10 s"); };
        fallback.Start();
        // Which libraries loaded in the first minute (heavy ones must wait until an app needs them).
        var report = new DispatcherTimer(DispatcherPriority.ApplicationIdle) { Interval = TimeSpan.FromSeconds(61) };
        report.Tick += (_, _) => { report.Stop(); StartupWork.ReportAssemblyLoads(); };
        report.Start();
    }

    void OnDispatcherException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        // Never let a bug take the launcher down: log it, keep running.
        Log.Error("UI exception", e.Exception);
        e.Handled = true;
        // The render thread can't recover after a GPU reset (e.g. waking from sleep): restart cleanly instead of
        // leaving a frozen or blank window.
        uint hr = unchecked((uint)e.Exception.HResult);
        if (hr is 0x88980406 or 0x88980403 || e.Exception.Message.Contains("UCEERR_RENDERTHREADFAILURE", StringComparison.Ordinal))
        {
            if (!_renderRestarted)
            {
                _renderRestarted = true;
                Log.Note($"Render thread failed; restarting {Brand.Name}");
                Dispatcher.BeginInvoke(() => RelaunchFrom(Storage.ExePath, "--show"));
            }
            return;
        }
        try { _window?.Toast($"Something went wrong, but {Brand.Name} recovered. Details are in the log."); } catch { }
    }

    bool _renderRestarted;

    public void Exit(bool saveData = true)
    {
        if (IsExiting) return;
        Log.Note("Exit requested" + Environment.NewLine + new StackTrace(1, false).ToString().Split('\n').Take(4).Aggregate("", (a, l) => a + "   " + l.Trim() + Environment.NewLine).TrimEnd());
        IsExiting = true;
        // Seen on screen and closed before the 4 s check: a good start, so the next one isn't a safe one.
        if (_seenOnScreen) try { File.Delete(StartMarker); } catch { }
        try { _window?.EndTutorialForExit(); } catch { } // a tour running: Home is put back before saving
        try { if (saveData) { _data?.FlushAll(); _data?.SaveAllNow(); } } catch { }
        Tray?.Dispose();
        _library?.Dispose();
        _sta?.Dispose();
        _instance.Dispose();
        Shutdown();
    }

    /// <summary>Starts another copy (after install or for a restart) and exits this one.</summary>
    public void RelaunchFrom(string exe, string args)
    {
        try { _window?.EndTutorialForExit(); } catch { }
        try { _data?.FlushAll(); _data?.SaveAllNow(); } catch { }
        _instance.Dispose(); // release the single-instance lock so the new copy can take over
        try { Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Error("Relaunch failed", ex); }
        IsExiting = true;
        Tray?.Dispose();
        _library?.Dispose();
        _sta?.Dispose();
        Shutdown();
    }

    // ───────── start-up safety: where start-up got to, and a watch for a UI thread that stops answering ─────────

    static volatile string _step = "starting";
    bool _seenOnScreen;
    /// <summary>
    /// Start-up is over: the launcher drew its first frame, or start-up ended on purpose without showing it (an app
    /// opened directly, hidden at sign-in). From then on the hang watch only logs; it never restarts a running app.
    /// </summary>
    volatile bool _startSettled;
    bool _listening;

    /// <summary>Hands later starts' command lines to this copy (once).</summary>
    void ListenForOtherCopies()
    {
        if (_listening || _window is null) return;
        try { _instance.Listen(args => _window.HandleArgs(args)); _listening = true; } catch (Exception ex) { Log.Error("Single instance", ex); }
    }

    /// <summary>Where start-up is (written to the log with <paramref name="log"/>, and by the hang watch).</summary>
    public static void Step(string what, bool log = false)
    {
        _step = what;
        if (log) Log.Note("Start: " + what);
    }

    /// <summary>
    /// A background thread pings the UI thread every second. If it doesn't answer for 10 s the log says where start-up
    /// was. If it doesn't answer for 30 s before start-up is over (no first frame yet, within the first two minutes),
    /// Arctolite restarts itself in safe mode (once; a safe start never does). 3.20.2: once the launcher has drawn, a
    /// UI thread silent for 45 s while the PC is awake (sleep is never counted) restarts Arctolite with a fresh copy.
    /// 3.20.3: 15 s for the first 3 minutes after a wake or an unlock (read from Windows on this thread).
    /// </summary>
    void StartHangWatch()
    {
        var ui = Dispatcher;
        var started = DateTime.UtcNow;
        long lastAnswer = DateTime.UtcNow.Ticks;
        bool safe = _args.Any(a => a.Equals("--safe", StringComparison.OrdinalIgnoreCase));
        // 3.20.2: sleep-aware (a loop that took far longer than a second was a sleep, not a hang: before, every wake
        // logged a false "hasn't answered"), one ping at a time, and after start-up a UI thread silent for 45 s while
        // the PC was awake gets a fresh copy of Arctolite instead of needing Task Manager.
        var policy = new Arctolite.Core.Apps.Input.HangPolicy(DateTime.UtcNow);
        int pending = 0;
        // 3.20.3: the watch also asks Windows itself (every 2 s, from this thread) whether the session is locked: an
        // unlock makes it less patient (that's when Arctolite was seen to freeze), and if Arctolite still thinks the PC
        // is locked after Windows says it isn't, Home and the rest are told to stop pausing.
        var locks = new Arctolite.Core.Apps.Input.LockWatch();
        long loops = 0;
        var t = new Thread(() =>
        {
            bool logged = false;
            while (true)
            {
                Thread.Sleep(1000);
                if (++loops % 2 == 0)
                {
                    var locked = Platform.SessionLock.IsLocked();
                    if (locks.Sample(locked)) { policy.Woke(DateTime.UtcNow); logged = false; Log.Note("Hang watch: the PC was unlocked"); }
                    if (locks.ShouldHeal(locked, UI.Seen.Presence.SessionLocked))
                        try { ui.BeginInvoke(() => UI.Seen.Presence.Heal("Windows says the PC is unlocked", display: false), DispatcherPriority.Normal); } catch { }
                }
                policy.Answered(new DateTime(Interlocked.Read(ref lastAnswer), DateTimeKind.Utc));
                if (Interlocked.CompareExchange(ref pending, 1, 0) == 0)
                {
                    try { ui.BeginInvoke(() => { Interlocked.Exchange(ref lastAnswer, DateTime.UtcNow.Ticks); Interlocked.Exchange(ref pending, 0); }, DispatcherPriority.Normal); }
                    catch { return; }
                }
                var verdict = policy.Loop(DateTime.UtcNow, out var silent, out var slept);
                if (slept) { logged = false; Log.Note($"Hang watch: the PC slept (or {Brand.Name} was paused); not counted as a hang"); continue; }
                if (verdict == Arctolite.Core.Apps.Input.HangPolicy.Verdict.Fine) { logged = false; continue; }
                if (!logged) { logged = true; Log.Note($"The UI thread hasn't answered for {silent.TotalSeconds:0} s (start-up step: {_step})"); }
                if (silent.TotalSeconds >= 30 && !_startSettled && !IsExiting && (DateTime.UtcNow - started).TotalMinutes < 2 && !safe)
                {
                    Log.Note("Restarting in safe mode because the window stopped responding while starting (step: " + _step + ")");
                    try { Process.Start(new ProcessStartInfo(Storage.ExePath, $"--safe --show --after {Environment.ProcessId}") { UseShellExecute = false }); } catch (Exception ex) { Log.Error("Safe restart", ex); }
                    // Environment.Exit runs exit handlers, which can wait on the hung UI thread: end the process for
                    // certain a moment later (the safe copy waits for this one to be gone).
                    new Thread(() => { Thread.Sleep(3000); try { Process.GetCurrentProcess().Kill(); } catch { } }) { IsBackground = true }.Start();
                    Environment.Exit(3);
                }
                if (verdict == Arctolite.Core.Apps.Input.HangPolicy.Verdict.Hung && _startSettled && !IsExiting)
                {
                    Log.Note($"Restarting {Brand.Name}: the UI thread hasn't answered for {silent.TotalSeconds:0} s while the PC was awake (step: {_step}, Presence: {(UI.Seen.Presence.SessionLocked ? "locked" : "unlocked")}{(UI.Seen.Presence.DisplayOff ? ", display off" : "")})");
                    try { Process.Start(new ProcessStartInfo(Storage.ExePath, $"--show --after {Environment.ProcessId}" + (safe ? " --safe" : "")) { UseShellExecute = false }); } catch (Exception ex) { Log.Error("Hang restart", ex); }
                    new Thread(() => { Thread.Sleep(3000); try { Process.GetCurrentProcess().Kill(); } catch { } }) { IsBackground = true }.Start();
                    Environment.Exit(4);
                }
            }
        }) { IsBackground = true, Name = "Arctolite hang watch", Priority = ThreadPriority.BelowNormal };
        t.Start();
    }
}
