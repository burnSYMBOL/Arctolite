using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using Arctolite.Core.Notifications;
using Arctolite.Core.Persistence;
using Arctolite.Services;
using Arctolite.UI.Apps.Calendar;

namespace Arctolite.UI.Notifications;

/// <summary>
/// Every Arctolite notification goes through here. It keeps the history (notifications.json, newest first, capped,
/// grouped per app in the column beside Arctolite Center), shows the in-app banner, and hands Windows the toast when
/// the policy says so (by default only while the user isn't in Arctolite; alarms and timers always). The decisions
/// are <see cref="NotificationPolicy"/> (Core, unit-tested).
/// <para>
/// Apps either call <see cref="Post"/> / <see cref="PostSimple"/>, or keep calling <see cref="AppNotifier.Show"/> with
/// their toast XML (which now comes here). Toasts Windows schedules for later (alarms, event alerts, due reminders)
/// are mirrored with <see cref="Expect"/>: when one comes due while Arctolite runs, it lands in the history and shows
/// a banner; a non-critical one is taken off Windows' schedule just before, when the banner is enough.
/// </para>
/// Thread-safe to call from anywhere; the work happens on the UI thread.
/// </summary>
public static class NotificationHub
{
    static readonly JsonStore<NotificationSettings> SettingsStore = new(Path.Combine(Storage.DataDir, "notification-settings.json"));
    static readonly JsonStore<NotificationHistoryData> HistoryStore = new(Path.Combine(Storage.DataDir, "notifications.json"));
    static NotificationSettings? _settings;
    static NotificationHistoryData? _history;
    static readonly object Gate = new();
    static Ticker? _tick;
    static DispatcherTimer? _saveSoon;
    static Action<string, string?>? _openApp;

    /// <summary>Raised on the UI thread after the history changed.</summary>
    public static event Action? HistoryChanged;
    /// <summary>Raised on the UI thread after a setting changed.</summary>
    public static event Action? SettingsChanged;

    /// <summary>Live Activities (timers, recordings, downloads…): see <see cref="LiveActivities"/>.</summary>
    public static LiveActivityBoard Live { get; } = new();

    static Dispatcher? Ui => Application.Current?.Dispatcher;

    /// <summary>Started once by the launcher: how to open an Arctolite app with an argument (its deep link).</summary>
    public static void Start(Action<string, string?> openApp)
    {
        _openApp = openApp;
        if (_tick is not null) return;
        _tick = new Ticker(Arctolite.Core.Power.TickKind.Critical) { Interval = TimeSpan.FromSeconds(4), Snap = false }; // 3.18: shared, never stretched
        _tick.Tick += (_, _) => CheckExpected();
        _tick.Start();
        // Load off the UI thread; the column and banners read them once ready.
        // The Windows mirror starts after that (its opt-in is a setting), never by itself.
        // 3.18 review: notifications are never deferred (V318-RULES): the Windows mirror starts as soon as the settings
        // are loaded, as in 3.17. Only Almanac's sky-event planning (days ahead) waits for start-up to settle.
        Task.Run(() => { _ = Settings; _ = HistoryItems(); }).ContinueWith(_ => Ui?.BeginInvoke(() =>
        {
            HistoryChanged?.Invoke();
            try { WindowsNotificationMirror.StartIfOptedIn(); } catch (Exception ex) { Log.Warn("Windows notifications mirror: " + ex.Message); }
        }));
        StartupWork.Add("Almanac alerts", Arctolite.Core.Startup.StartupStage.Idle, () =>
        {
            try { AppAlerts.RescheduleAlmanac(); } catch (Exception ex) { Log.Warn("Almanac alerts: " + ex.Message); }
        });
    }

    // ───────── settings ─────────

    public static NotificationSettings Settings
    {
        get
        {
            lock (Gate)
            {
                if (_settings is not null) return _settings;
                try { _settings = SettingsStore.Load().Value; } catch (Exception ex) { Log.Warn("Notification settings: " + ex.Message); _settings = new(); }
                NotificationSettingsRules.Sanitize(_settings);
                return _settings;
            }
        }
    }

    /// <summary>Changes the settings, saves them (in the background) and tells the UI.</summary>
    public static void UpdateSettings(Action<NotificationSettings> change)
    {
        NotificationSettings copy;
        bool almanacBefore = AppEnabled("almanac");
        lock (Gate)
        {
            change(Settings);
            NotificationSettingsRules.Sanitize(Settings);
            copy = Settings;
            NotificationHistory.Trim(HistoryItems(), copy.HistoryMax);
        }
        Task.Run(() => { try { lock (Gate) SettingsStore.Save(copy); } catch (Exception ex) { Log.Warn("Notification settings save: " + ex.Message); } });
        bool almanacNow = AppEnabled("almanac");
        Ui?.BeginInvoke(() =>
        {
            SettingsChanged?.Invoke();
            HistoryChanged?.Invoke();
            if (almanacNow != almanacBefore) AppAlerts.RescheduleAlmanac();
        });
    }

    public static bool AppEnabled(string app) => NotificationCatalog.Enabled(Settings, app);

    public static bool DoNotDisturb => NotificationPolicy.DndActive(Settings, DateTime.UtcNow);

    /// <summary>Arctolite's Do not disturb on (for <paramref name="minutes"/>, or until switched off) or off.</summary>
    public static void SetDoNotDisturb(bool on, int? minutes = null) => UpdateSettings(s =>
    {
        s.DoNotDisturb = on;
        s.DoNotDisturbUntilUtc = on && minutes is > 0 ? DateTime.UtcNow.AddMinutes(minutes.Value) : null;
    });

    // ───────── history ─────────

    static List<HubNotification> HistoryItems()
    {
        lock (Gate)
        {
            if (_history is not null) return _history.Items;
            try { _history = HistoryStore.Load().Value; } catch (Exception ex) { Log.Warn("Notification history: " + ex.Message); _history = new(); }
            NotificationHistory.Repair(_history, Settings.HistoryMax);
            return _history.Items;
        }
    }

    /// <summary>A copy of the history, newest first.</summary>
    public static List<HubNotification> History() { lock (Gate) return HistoryItems().Select(x => x.Clone()).ToList(); }

    public static List<NotificationGroup> Groups() => NotificationHistory.Groups(History());

    public static int Count { get { lock (Gate) return HistoryItems().Count; } }

    public static void Dismiss(string id) => ChangeHistory(items => NotificationHistory.Dismiss(items, id));
    public static void DismissApp(string app) => ChangeHistory(items => NotificationHistory.DismissApp(items, app) > 0);
    public static void ClearAll() => ChangeHistory(items => { bool any = items.Count > 0; items.Clear(); return any; });

    /// <summary>The thing a notification was about was dealt with (the app withdrew its toast): it leaves the history too.</summary>
    public static void Withdraw(string app, string tag)
    {
        if (tag.Length == 0) return;
        ChangeHistory(items => NotificationHistory.Withdraw(items, app, tag) > 0);
        Ui?.BeginInvoke(() => BannerHost.Withdraw(app, tag));
    }

    static void ChangeHistory(Func<List<HubNotification>, bool> change)
    {
        bool changed;
        lock (Gate) changed = change(HistoryItems());
        if (!changed) return;
        SaveSoon();
        Ui?.BeginInvoke(() => HistoryChanged?.Invoke());
    }

    /// <summary>Saves the history a moment later (many changes in a row are one write), off the UI thread.</summary>
    static void SaveSoon()
    {
        var ui = Ui;
        if (ui is null) { SaveNow(); return; }
        ui.BeginInvoke(() =>
        {
            _saveSoon ??= new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(2) };
            _saveSoon.Tick -= OnSaveTick;
            _saveSoon.Tick += OnSaveTick;
            _saveSoon.Stop();
            _saveSoon.Start();
        });
    }

    static void OnSaveTick(object? sender, EventArgs e) { _saveSoon?.Stop(); Task.Run(SaveNow); }

    static void SaveNow()
    {
        try
        {
            NotificationHistoryData copy;
            lock (Gate) copy = new NotificationHistoryData { Items = HistoryItems().Select(x => x.Clone()).ToList() };
            HistoryStore.Save(copy);
        }
        catch (Exception ex) { Log.Warn("Notification history save: " + ex.Message); }
    }

    // ───────── posting ─────────

    /// <summary>A notification from an app (title, text and what tapping it opens). <paramref name="toastXml"/>: the Windows toast to use when one is due (else a simple one is built).</summary>
    public static void Post(HubNotification n, string? toastXml = null, string group = "hub")
    {
        Platform.Efficiency.Wake("notification"); // 3.19: a notification arriving ends efficiency mode at once
        var ui = Ui;
        if (ui is null) return;
        if (!ui.CheckAccess()) { ui.BeginInvoke(() => Post(n, toastXml, group)); return; }
        try { Deliver(n, toastXml, group, windowsHasIt: false); }
        catch (Exception ex) { Log.Warn("Notification: " + ex.Message); }
    }

    /// <summary>The short way: an app, a title, a text, and the Arctolite address tapping it opens.</summary>
    public static void PostSimple(string appKey, string title, string body, string link = "", string tag = "", string kind = "",
        NotificationPriority priority = NotificationPriority.Normal, bool sensitive = false)
    {
        var info = AppInfo(appKey);
        Post(new HubNotification
        {
            App = appKey, AppName = info?.Name ?? appKey, Title = title, Body = body, Link = link, Tag = tag, Kind = kind,
            Priority = priority, Sensitive = sensitive,
        });
    }

    /// <summary>From <see cref="AppNotifier.Show"/>: the toast an app built, read for its title, text and address.</summary>
    internal static void FromToast(ArctoliteAppInfo app, string group, string tag, string xml)
    {
        var p = ToastText.Parse(xml);
        Post(new HubNotification
        {
            App = app.Key, AppName = app.Name, Kind = group, Tag = tag, Title = p.Title, Body = p.Body, Link = p.Launch,
            Priority = p.Priority,
        }, xml, group);
    }

    /// <summary>From the Windows notification mirror (already shown by Windows).</summary>
    internal static void FromWindows(HubNotification n)
    {
        n.Source = NotificationSource.Windows;
        var ui = Ui;
        if (ui is null) return;
        ui.BeginInvoke(() => { try { Deliver(n, null, "", windowsHasIt: true); } catch (Exception ex) { Log.Warn("Mirrored notification: " + ex.Message); } });
    }

    static void Deliver(HubNotification n, string? toastXml, string group, bool windowsHasIt)
    {
        var s = Settings;
        var context = Context();
        var d = NotificationPolicy.Decide(n, s, context);
        if (!d.Record) return;
        HistoryAdd added;
        lock (Gate) added = NotificationHistory.Add(HistoryItems(), n.Clone(), s.HistoryMax);
        if (added == HistoryAdd.Duplicate) return;
        SaveSoon();
        HistoryChanged?.Invoke();
        if (d.Banner) BannerHost.Show(n);
        if (d.WindowsToast && !windowsHasIt && AppInfo(n.App) is { } info)
            AppNotifier.ShowToast(info, group, n.Tag.Length > 0 ? n.Tag : n.Id[..16], toastXml ?? ToastText.Build(n.Title, n.Body, n.Link));
    }

    static ArctoliteAppInfo? AppInfo(string key) => ArctoliteApps.All.FirstOrDefault(a => string.Equals(a.Key, key, StringComparison.OrdinalIgnoreCase));

    // ───────── where the user is ─────────

    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);

    /// <summary>The window in front is one of Arctolite's (launcher, an app, Center, the island…).</summary>
    public static bool InArctolite
    {
        get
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
    }

    /// <summary>
    /// Windows says not to disturb: presentation mode, a full-screen game, quiet time after setup, or locked
    /// (SHQueryUserNotificationState). Windows' Focus / Do not disturb itself has no public API to read; it still
    /// holds back the Windows toasts on its own.
    /// </summary>
    public static bool WindowsQuiet
    {
        get
        {
            try { return SHQueryUserNotificationState(out var st) == 0 && NotificationPolicy.IsWindowsQuiet(st); }
            catch { return false; }
        }
    }

    static HubContext Context() => new(InArctolite, WindowsQuiet, DateTime.UtcNow);

    // ───────── opening ─────────

    /// <summary>Opens what a notification is about (its app, at its deep link) and takes it out of the history.</summary>
    public static void Open(HubNotification n, bool dismiss = true)
    {
        if (dismiss) Dismiss(n.Id);
        OpenLink(n.App, n.Link);
    }

    /// <summary>Opens an Arctolite address ("arctolite-clock:timer/…") in its app, or just the app.</summary>
    public static void OpenLink(string app, string link)
    {
        try
        {
            if (NotificationCatalog.IsWindowsApp(app)) { WindowsNotificationMirror.OpenApp(app[4..]); return; }
            // "action:ai.island": one of Arctolite's actions (the AI island, Center…).
            if (link.StartsWith("action:", StringComparison.Ordinal)) { SystemActions.Run(link[7..]); return; }
            // A saved file (a recording, a download): open it the usual way.
            if (link.Length > 3 && Path.IsPathFullyQualified(link) && File.Exists(link)) { FileOps.Open(link, out _); return; }
            string key = app;
            if (link.StartsWith("arctolite-", StringComparison.OrdinalIgnoreCase) && link.IndexOf(':') is var colon and > 10)
                key = link[10..colon];
            if (AppInfo(key) is null) key = app;
            _openApp?.Invoke(key.ToLowerInvariant(), link.Length > 0 ? link : null);
        }
        catch (Exception ex) { Log.Warn("Open notification: " + ex.Message); }
    }

    // ───────── toasts Windows shows later ─────────

    sealed record Expected(ArctoliteAppInfo App, string Group, string Tag, DateTime WhenLocal, string Xml) { public bool Unscheduled { get; set; } }
    static readonly List<Expected> Waiting = new();

    /// <summary>An app scheduled these toasts with Windows (replacing what it had scheduled in that group).</summary>
    internal static void Expect(ArctoliteAppInfo app, string group, IEnumerable<(string tag, DateTime when, string xml)> items, bool replaceGroup)
    {
        lock (Waiting)
        {
            // A toast the hub already took off Windows' schedule and that's due in moments stays: the app's next sync
            // leaves it out (too close to schedule), and dropping it here would lose it.
            var keepFrom = DateTime.Now.AddSeconds(4);
            if (replaceGroup) Waiting.RemoveAll(x => x.App.Key == app.Key && x.Group == group && !(x.Unscheduled && x.WhenLocal <= keepFrom));
            foreach (var (tag, when, xml) in items)
            {
                Waiting.RemoveAll(x => x.App.Key == app.Key && x.Group == group && x.Tag == tag);
                if (when > DateTime.Now) Waiting.Add(new Expected(app, group, tag, when, xml));
            }
        }
    }

    /// <summary>An app took toasts off Windows' schedule.</summary>
    internal static void Unexpect(ArctoliteAppInfo app, string group, Func<string, DateTime, bool>? where)
    {
        lock (Waiting) Waiting.RemoveAll(x => x.App.Key == app.Key && x.Group == group && (where is null || where(x.Tag, x.WhenLocal)));
    }

    static void CheckExpected()
    {
        // Do not disturb ran out: say so in the settings.
        if (Settings.DoNotDisturb && !DoNotDisturb) UpdateSettings(s => { s.DoNotDisturb = false; s.DoNotDisturbUntilUtc = null; });
        // A countdown whose app isn't there to end it (a timer that rang through Windows with Clock closed) ends itself.
        foreach (var a in Live.Items)
            if (a.Kind == LiveKind.Countdown && !a.Paused && a.EndsUtc is { } end && end < DateTime.UtcNow.AddSeconds(-5)) Live.End(a.Id);
        List<Expected> due, soon;
        var now = DateTime.Now;
        lock (Waiting)
        {
            due = Waiting.Where(x => x.WhenLocal <= now).ToList();
            Waiting.RemoveAll(due.Contains);
            soon = Waiting.Where(x => !x.Unscheduled && x.WhenLocal - now < TimeSpan.FromSeconds(9)).ToList();
        }
        foreach (var x in due)
        {
            // Windows rang it (or it was taken off its schedule because the banner is enough): history and banner only.
            var p = ToastText.Parse(x.Xml);
            var n = new HubNotification { App = x.App.Key, AppName = x.App.Name, Kind = x.Group, Tag = x.Tag, Title = p.Title, Body = p.Body, Link = p.Launch, Priority = p.Priority };
            try { Deliver(n, x.Xml, x.Group, windowsHasIt: !x.Unscheduled); } catch (Exception ex) { Log.Warn("Scheduled notification: " + ex.Message); }
        }
        if (soon.Count == 0) return;
        var context = Context();
        foreach (var x in soon)
        {
            var p = ToastText.Parse(x.Xml);
            var n = new HubNotification { App = x.App.Key, Title = p.Title, Body = p.Body, Priority = p.Priority };
            var d = NotificationPolicy.Decide(n, Settings, context);
            // The user is in Arctolite and the banner will do: Windows needn't pop its own toast too (if they leave in
            // the next seconds, the hub hands Windows the toast when it's due). Alarms stay with Windows.
            if (p.Priority != NotificationPriority.Critical && d.Record && !d.WindowsToast)
            {
                x.Unscheduled = true;
                AppNotifier.Unschedule(x.App, x.Group, (tag, _) => tag == x.Tag, keepExpected: true);
            }
        }
    }
}
