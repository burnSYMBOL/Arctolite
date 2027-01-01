using System.IO;
using System.Windows;
using System.Windows.Threading;
using Arctolite.Core.Apps.Messages;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Messages;

/// <summary>
/// The current read of Phone Link's store, shared by every Messages window and the background notifier. Reads run
/// on a worker thread (a copy of the databases each time, see <see cref="PhoneLinkReader"/>); a watcher on the
/// phone's database folder reads again a moment after Phone Link writes. Events are raised on the UI thread.
/// </summary>
/// <summary>Where the messages on screen come from.</summary>
public enum MessageSource
{
    None,
    /// <summary>A Phone Link database (Android's phone.db, or another file that held messages).</summary>
    Database,
    /// <summary>Phone Link's own window, read with UI Automation (an iPhone).</summary>
    PhoneLinkWindow,
}

public static class MessagesStore
{
    static MessagesSettings S => MessagesApp.Settings;

    public static IReadOnlyList<PhoneDevice> Devices { get; private set; } = Array.Empty<PhoneDevice>();
    public static PhoneDevice? Device { get; private set; }
    public static PhoneLinkData? Data { get; private set; }
    public static PhoneLinkState State { get; private set; } = PhoneLinkState.NotPaired;
    /// <summary>Why the last read failed (null: it worked).</summary>
    public static string? Problem { get; private set; }
    /// <summary>Nothing has been read yet.</summary>
    public static bool Loading { get; private set; } = true;

    /// <summary>A new read is in (or the device or state changed).</summary>
    public static event Action? Changed;

    static int _users;
    static IDisposable? _phoneLinkUse;
    static PhoneLinkWatcher? _watcher;
    static readonly SemaphoreSlim Gate = new(1, 1);
    static bool _again;
    static int _generation;
    static readonly HashSet<string> Announced = new();
    static string? _announcedDevice;
    static Ticker? _rescan;

    static Dispatcher UI => Application.Current.Dispatcher;

    /// <summary>One more window (or the notifier) needs the store: start watching on the first.</summary>
    public static void Start()
    {
        if (++_users > 1) return;
        _phoneLinkUse = PhoneLinkProcess.Use(promptStart: false); // (live reads ask it for Phone Link's processes)
        CleanCache();
        Arctolite.UI.Notifications.NotificationHub.SettingsChanged += OnHubSettings;
        _ = Refresh(rescan: true);
        // Phones get paired and Phone Link gets installed while the app is open: look again now and then.
        _rescan = new Ticker(Arctolite.Core.Power.TickKind.Refresh) { Interval = TimeSpan.FromMinutes(2) }; // 3.18: shared, ×2 on battery
        _rescan.Tick += (_, _) => { if (State != PhoneLinkState.Ready) _ = Refresh(rescan: true); };
        _rescan.Start();
    }

    public static void Stop()
    {
        if (_users == 0 || --_users > 0) return;
        _phoneLinkUse?.Dispose();
        _phoneLinkUse = null;
        Arctolite.UI.Notifications.NotificationHub.SettingsChanged -= OnHubSettings;
        _rescan?.Stop();
        _rescan = null;
        _poll?.Stop();
        _poll = null;
        PhoneLinkEvents.Detach();
        Source = MessageSource.None;
        _uiThreads.Clear();
        _lastList = null;
        _fingerprint = 0;
        _quiet = 0;
        _watcher?.Dispose();
        _watcher = null;
        Data = null;
        Loading = true;
        CleanCache();
    }

    public static bool Running => _users > 0;

    /// <summary>Shows another paired phone.</summary>
    public static void SelectDevice(string id)
    {
        S.DeviceId = id;
        MessagesApp.Save();
        _ = Refresh(rescan: true);
    }

    /// <summary>Reads Phone Link's store again (and, with <paramref name="rescan"/>, looks for phones again).</summary>
    public static async Task Refresh(bool rescan = false)
    {
        if (!Running) return;
        if (!await Gate.WaitAsync(0))
        {
            _again = true; // a read is under way: read once more after it
            return;
        }
        try
        {
            do
            {
                _again = false;
                await RefreshOnce(rescan);
                rescan = false;
            } while (_again && Running);
        }
        finally { Gate.Release(); }
    }

    static async Task RefreshOnce(bool rescan)
    {
        var previous = Data;
        var prevDevice = Device;
        var settingsDevice = S.DeviceId;
        var work = Path.Combine(CacheRoot, (++_generation).ToString(System.Globalization.CultureInfo.InvariantCulture));
        var known = Devices.ToList();
        var result = await Task.Run(() =>
        {
            var log = new List<string>();
            try
            {
                var package = PhoneLinkLocator.PackageFolder();
                bool installed = Directory.Exists(package);
                var devices = rescan || known.Count == 0 ? (installed ? PhoneLinkLocator.FindDevices(package, log.Add) : new List<PhoneDevice>()) : known;
                var device = devices.FirstOrDefault(d => d.Id == settingsDevice) ?? devices.FirstOrDefault();
                DeviceRead? read = null;
                string? problem = null;
                if (device is not null)
                {
                    try
                    {
                        read = PhoneLinkDeviceReader.Read(device, work, log.Add);
                        // What the databases said about the kind of phone (Android texts in phone.db, table names).
                        if (read.Kind != PhoneKind.Unknown && read.Kind != device.Kind || device.Kind == PhoneKind.Unknown)
                        {
                            var updated = device with { Kind = read.Kind, KindReason = read.KindReason };
                            devices = devices.Select(d => d.Id == device.Id ? updated : d).ToList();
                            device = updated;
                        }
                        log.Add($"device {PhoneLinkDiagnostics.ShortId(device.Id)}: {device.Kind} ({device.KindReason}); {read.Data?.Messages.Count ?? 0} messages from {read.SourceFile ?? "no database"}");
                    }
                    catch (Exception ex) { problem = ex.Message; log.Add("read failed: " + ex); }
                }
                return new ReadResult(devices, device, read?.Data, installed, problem, log, read);
            }
            catch (Exception ex) { log.Add("scan failed: " + ex); return new ReadResult(new List<PhoneDevice>(), null, null, false, ex.Message, log, null); }
        });
        foreach (var line in result.Log) Log.Info("[Messages] " + line);
        if (!Running) return;

        var data = result.Data;
        var source = data is { Messages.Count: > 0 } ? MessageSource.Database : MessageSource.None;
        string? problem = result.Problem;
        // No database held the messages: an iPhone (or a phone we can't tell) is read off Phone Link's window: fully
        // while a Messages window is on screen, just the conversation list (selecting nothing) when none is and
        // notifications are on.
        List<UiConversation>? freshUi = null;
        if (source == MessageSource.None && result.Device is { } dev0 && dev0.Kind != PhoneKind.Android)
        {
            bool onScreen = MessagesApp.AnyWindowOnScreen;
            if (onScreen || BackgroundWatch)
            {
                var ui = await PhoneLinkWindowReader.ReadAsync(S.Automation, onScreen ? OpenThreadTitle : null,
                    mode: onScreen ? WindowReadMode.Full : WindowReadMode.Background);
                if (!Running) return;
                if (ui.Conversations.Count > 0)
                {
                    data = MergeWindowRead(dev0, ui, out freshUi);
                    source = MessageSource.PhoneLinkWindow;
                    WindowProblem = null;
                }
                else if (ui.Busy)
                {
                    if (previous is not null && Source == MessageSource.PhoneLinkWindow && prevDevice?.Id == dev0.Id) { data = previous; source = MessageSource.PhoneLinkWindow; }
                }
                else
                {
                    WindowProblem = ui.Problem ?? "Phone Link's window lists no conversations.";
                    // Keep showing what was read last time (Phone Link may be between pages).
                    if (previous is not null && Source == MessageSource.PhoneLinkWindow && prevDevice?.Id == dev0.Id) { data = previous; source = MessageSource.PhoneLinkWindow; }
                }
            }
            else if (previous is not null && Source == MessageSource.PhoneLinkWindow && prevDevice?.Id == dev0.Id) { data = previous; source = MessageSource.PhoneLinkWindow; }
        }

        Devices = result.Devices;
        Device = result.Device;
        DatabasesEncrypted = result.Read?.Encrypted == true;
        Source = source;
        LastProblem = problem ?? (source == MessageSource.None ? WindowProblem : null) ?? LastProblem;
        int count = data?.Messages.Count ?? (problem is null ? 0 : 1);
        State = PhoneLinkLocator.State(result.Installed, result.Devices.Count, count);
        Problem = problem;
        if (data is not null || result.Device is null) Data = data; // a failed read keeps showing the last good one
        Loading = false;
        if (Device?.DatabaseFolder != prevDevice?.DatabaseFolder || _watcher is null && Device is not null) Watch(Device);
        _fingerprint = PhoneLinkLive.Fingerprint(Data);
        Reschedule();
        EnsureEvents();

        // An iPhone read off Phone Link's window: its times are only approximate, so news comes from the list changing.
        if (freshUi is { Count: > 0 } && Device is { } udev && Data is { } ud) MessagesApp.AnnounceWindow(udev, ud, freshUi);
        // Notifications: received messages newer than the last read of the same phone.
        if (Data is { } d && Device is { } dev && data is not null && source != MessageSource.PhoneLinkWindow)
        {
            if (_announcedDevice != dev.Id) { Announced.Clear(); _announcedDevice = dev.Id; }
            DateTime? since = prevDevice?.Id == dev.Id ? previous?.NewestUtc : null;
            var fresh = ConversationLogic.NewIncoming(since, d.Messages, Announced);
            if (fresh.Count > 0) MessagesApp.Announce(dev, d, fresh);
        }
        Changed?.Invoke();
        // The copy before last isn't needed any more (the last one may still be loading a picture).
        DeleteOlderThan(_generation - 1);
    }

    // ───────── iPhone: reading Phone Link's window ─────────

    /// <summary>Where the messages on screen come from.</summary>
    public static MessageSource Source { get; private set; } = MessageSource.None;
    /// <summary>
    /// The shown phone's databases are all encrypted (newer Phone Link builds): they can't be read, and messages can only
    /// come from Phone Link's window.
    /// </summary>
    public static bool DatabasesEncrypted { get; private set; }
    /// <summary>Why Phone Link's window couldn't be read (null: it could, or it wasn't tried).</summary>
    public static string? WindowProblem { get; private set; }
    /// <summary>The last error of any kind (kept for the diagnostics after a later read worked).</summary>
    public static string? LastProblem { get; private set; }

    static readonly Dictionary<long, IReadOnlyList<UiMessage>> _uiThreads = new();
    static string? _uiDevice;
    static DispatcherTimer? _poll;
    static string? _openTitle;
    /// <summary>The conversation list as last read (to tell which conversations got a new message).</summary>
    static List<UiConversation>? _lastList;
    /// <summary>What's on screen (<see cref="PhoneLinkLive.Fingerprint"/>): a re-read that finds the same redraws nothing.</summary>
    static long _fingerprint;
    /// <summary>Re-reads in a row that found nothing new (polling backs off).</summary>
    static int _quiet;
    static DateTime _lastLive = DateTime.MinValue;

    /// <summary>
    /// The conversation open in a Messages window (its title), so the window reader also reads its bubbles. Setting
    /// it reads again right away when messages come from Phone Link's window.
    /// </summary>
    public static string? OpenThreadTitle
    {
        get => _openTitle;
        set
        {
            if (_openTitle == value) return;
            _openTitle = value;
            _quiet = 0;
            // A full read: it selects the conversation in Phone Link when Phone Link shows another one.
            if (value is not null && Source == MessageSource.PhoneLinkWindow) _ = LiveRead(full: true);
            else Reschedule();
        }
    }

    /// <summary>The messages may come from Phone Link's window (an iPhone, or a phone whose databases held none).</summary>
    static bool WantLive => Running && Device is { Kind: not PhoneKind.Android } && Source != MessageSource.Database;

    /// <summary>New-message notifications are wanted (Messages' own switch and Settings › Notifications): then the list is watched with no window on screen too.</summary>
    static bool BackgroundWatch => S.Notifications && Arctolite.UI.Notifications.NotificationHub.AppEnabled(MessagesApp.Info.Key);

    /// <summary>
    /// Folds a read of Phone Link's window into what was read before: the open conversation's fresh bubbles are merged
    /// into its earlier ones (<see cref="PhoneLinkLive.MergeThread"/>), other conversations read earlier get the list's
    /// newer last message, and <paramref name="fresh"/> says which conversations got a new incoming message.
    /// </summary>
    static PhoneLinkData MergeWindowRead(PhoneDevice dev, PhoneLinkWindowReader.Result ui, out List<UiConversation> fresh)
    {
        if (_uiDevice != dev.Id) { _uiThreads.Clear(); _uiDevice = dev.Id; _lastList = null; }
        foreach (var (k, v) in ui.Threads)
            _uiThreads[k] = PhoneLinkLive.MergeThread(_uiThreads.TryGetValue(k, out var old) ? old : null, v);
        fresh = PhoneLinkLive.NewIncoming(_lastList, ui.Conversations);
        _lastList = ui.Conversations;
        var threads = PhoneLinkLive.WithListPreviews(_uiThreads, ui.Conversations, ui.Threads.Keys);
        return PhoneLinkUiParse.Build(ui.Conversations, threads, DateTime.Now);
    }

    /// <summary>Phone Link's window changed (UI Automation events, debounced; any thread): re-read it.</summary>
    static void Poke()
    {
        try { UI.BeginInvoke(() => _ = LiveRead(fromEvent: true)); } catch (Exception) { }
    }

    /// <summary>
    /// The quick re-read of Phone Link's window (no database scan): just the lists found last time when it can
    /// (<see cref="WindowReadMode.Light"/>), only the conversation list when no Messages window is on screen. Redraws
    /// (raises <see cref="Changed"/>) only when something changed; announces new messages.
    /// </summary>
    public static async Task LiveRead(bool fromEvent = false, bool full = false)
    {
        if (!WantLive || Device is not { } dev) { Reschedule(); return; }
        bool onScreen = MessagesApp.AnyWindowOnScreen;
        if (!onScreen && !BackgroundWatch) { Reschedule(); return; }
        // In the background, events don't read more often than every 3 s (the poll catches up).
        if (!onScreen && fromEvent && DateTime.UtcNow - _lastLive < TimeSpan.FromSeconds(3)) return;
        if (!await Gate.WaitAsync(0)) return; // a read is under way: it'll see the change
        try
        {
            _lastLive = DateTime.UtcNow;
            var ui = await PhoneLinkWindowReader.ReadAsync(S.Automation, onScreen ? OpenThreadTitle : null,
                mode: !onScreen ? WindowReadMode.Background : full ? WindowReadMode.Full : WindowReadMode.Light);
            if (!Running || Device?.Id != dev.Id || ui.Busy) return;
            if (ui.Conversations.Count == 0)
            {
                _quiet++;
                var problem = ui.Problem ?? "Phone Link's window lists no conversations.";
                if (problem != WindowProblem) { WindowProblem = problem; LastProblem = problem; Changed?.Invoke(); }
                return;
            }
            var data = MergeWindowRead(dev, ui, out var fresh);
            bool sourceChanged = Source != MessageSource.PhoneLinkWindow;
            WindowProblem = null;
            var fp = PhoneLinkLive.Fingerprint(data);
            if (fp == _fingerprint && !sourceChanged) { _quiet++; return; }
            _fingerprint = fp;
            _quiet = 0;
            Data = data;
            Source = MessageSource.PhoneLinkWindow;
            State = PhoneLinkLocator.State(true, Math.Max(1, Devices.Count), data.Messages.Count);
            Problem = null;
            Loading = false;
            if (fresh.Count > 0) MessagesApp.AnnounceWindow(dev, data, fresh);
            Changed?.Invoke();
        }
        catch (Exception ex) { Log.Warn("[Messages] live read: " + ex.GetType().Name); }
        finally
        {
            Gate.Release();
            Reschedule();
            EnsureEvents();
            if (_again) { _again = false; _ = Refresh(); } // a full refresh asked for while this one ran
        }
    }

    /// <summary>
    /// Sets the poll for the next quick re-read (<see cref="PhoneLinkLive.PollInterval"/>): every 2.5–5 s while a
    /// Messages window is on screen, backing off when nothing changes; every 10 s with none on screen when
    /// notifications are on; stopped otherwise.
    /// </summary>
    static void Reschedule()
    {
        var next = WantLive ? PhoneLinkLive.PollInterval(MessagesApp.AnyWindowOnScreen, OpenThreadTitle is not null, BackgroundWatch, _quiet) : null;
        if (next is not { } interval)
        {
            if (_poll is not null) { _poll.Stop(); _poll = null; }
            if (!WantLive || !BackgroundWatch && !MessagesApp.AnyWindowOnScreen) PhoneLinkEvents.Detach();
            return;
        }
        if (_poll is null)
        {
            _poll = new DispatcherTimer(DispatcherPriority.Background) { Interval = interval };
            _poll.Tick += (_, _) => _ = LiveRead();
            _poll.Start();
        }
        else if (_poll.Interval != interval) _poll.Interval = interval; // restarts it
    }

    /// <summary>Listens to Phone Link's window while its messages are on show or watched for notifications.</summary>
    static void EnsureEvents()
    {
        bool want = WantLive && Source == MessageSource.PhoneLinkWindow && (MessagesApp.AnyWindowOnScreen || BackgroundWatch);
        if (want && PhoneLinkWindowReader.LastWindow is { } w && PhoneLinkWindowReader.LastWindowHandle != 0)
            PhoneLinkEvents.Attach(w, PhoneLinkWindowReader.LastWindowHandle, Poke);
        else if (!want) PhoneLinkEvents.Detach();
    }

    /// <summary>A Messages window came on screen (or was restored): read Phone Link's window now, and poll at the on-screen pace.</summary>
    public static void WindowShown()
    {
        _quiet = 0;
        if (WantLive) _ = LiveRead(full: true);
    }

    static void OnHubSettings()
    {
        try { UI.BeginInvoke(() => { if (Running) NotificationsChanged(); }); } catch (Exception) { }
    }

    /// <summary>Notifications were switched on or off: start or stop watching in the background.</summary>
    public static void NotificationsChanged()
    {
        Reschedule();
        EnsureEvents();
    }

    // ───────── diagnostics ─────────

    /// <summary>Everything Messages can see about Phone Link, read fresh (every database opened, nothing of their contents kept).</summary>
    public static async Task<PhoneLinkDiagnostics> Diagnose()
    {
        bool running = MessagesApp.PhoneLinkRunning;
        bool window = await Task.Run(PhoneLinkWindowReader.WindowFound);
        var shown = Device is { } dv ? PhoneLinkDiagnostics.ShortId(dv.Id) : null;
        var source = Source switch
        {
            MessageSource.Database => "database",
            MessageSource.PhoneLinkWindow => "Phone Link's window (UI Automation)",
            _ => "nothing",
        };
        var lastError = Problem ?? WindowProblem ?? LastProblem;
        var work = Path.Combine(CacheRoot, "diag-" + Guid.NewGuid().ToString("N")[..6]);
        // A fresh outline of Phone Link's window (types, classes, ids, counts: no names or text), when it's there.
        string? structure = window ? await PhoneLinkWindowReader.DumpAsync(S.Automation) : null;
        return await Task.Run(() =>
        {
            var package = PhoneLinkLocator.PackageFolder();
            bool found = Directory.Exists(package);
            var devices = new List<DeviceDiagnostics>();
            var meta = new List<string>();
            string? error = lastError;
            try
            {
                if (found)
                {
                    meta = PhoneLinkLocator.MetadataFiles(package).Select(f => Path.GetRelativePath(package, f)).ToList();
                    int i = 0;
                    foreach (var d in PhoneLinkLocator.FindDevices(package))
                    {
                        var read = PhoneLinkDeviceReader.Read(d, Path.Combine(work, (i++).ToString(System.Globalization.CultureInfo.InvariantCulture)), null, inventory: true);
                        var kind = read.Kind != PhoneKind.Unknown ? read.Kind : d.Kind;
                        var why = read.Kind != PhoneKind.Unknown ? read.KindReason : d.KindReason;
                        devices.Add(new DeviceDiagnostics(PhoneLinkDiagnostics.ShortId(d.Id), kind, why, d.LastWriteUtc, read.Files, read.SourceFile,
                            read.Data?.Messages.Count ?? 0, read.Data?.Conversations.Count ?? 0, read.Encrypted));
                    }
                }
            }
            catch (Exception ex) { error = "diagnostics: " + ex.Message; }
            finally { try { if (Directory.Exists(work)) Directory.Delete(work, true); } catch (Exception) { } }
            return new PhoneLinkDiagnostics
            {
                AppVersion = Storage.Version,
                Os = Environment.OSVersion.VersionString,
                PackageFound = found, PackageFolder = package, PhoneLinkRunning = running, PhoneLinkWindow = window,
                MetadataFiles = meta, Devices = devices, SelectedDevice = shown, Source = source,
                WindowReader = PhoneLinkWindowReader.Status + "; events: " + PhoneLinkEvents.Status, WindowStructure = structure, LastError = error,
            };
        });
    }

    sealed record ReadResult(List<PhoneDevice> Devices, PhoneDevice? Device, PhoneLinkData? Data, bool Installed, string? Problem, List<string> Log, DeviceRead? Read);

    static void Watch(PhoneDevice? device)
    {
        _watcher?.Dispose();
        _watcher = null;
        if (device is null || !Directory.Exists(device.DatabaseFolder)) return;
        try
        {
            _watcher = new PhoneLinkWatcher(device.DatabaseFolder);
            _watcher.Changed += () => UI.BeginInvoke(() => _ = Refresh());
        }
        catch (Exception ex) { Log.Warn("[Messages] watch: " + ex.Message); }
    }

    /// <summary>
    /// Waits for a message just sent through Phone Link to show up in its store (reading again every second or so).
    /// The sent message, or null after <paramref name="timeout"/>.
    /// </summary>
    public static async Task<PhoneMessage?> WaitForSent(string body, DateTime startedUtc, SendTarget target, TimeSpan timeout)
    {
        var until = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < until && Running)
        {
            bool approx = Source == MessageSource.PhoneLinkWindow;
            if (Data is { } d && PhoneLinkSendLogic.FindSent(d.Messages, body, startedUtc, target, approx) is { } m) return m;
            await Task.Delay(approx ? 2000 : 1200);
            if (approx) await LiveRead(); else await Refresh();
        }
        return Data is { } last ? PhoneLinkSendLogic.FindSent(last.Messages, body, startedUtc, target, Source == MessageSource.PhoneLinkWindow) : null;
    }

    // ───────── the private copies ─────────

    /// <summary>Copies of Phone Link's databases, per process (an older separate copy may run too).</summary>
    static string CacheRoot => Path.Combine(AppHost.DataDir(MessagesApp.Info), "cache", Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));

    static void DeleteOlderThan(int generation)
    {
        try
        {
            if (!Directory.Exists(CacheRoot)) return;
            foreach (var dir in Directory.GetDirectories(CacheRoot))
                if (int.TryParse(Path.GetFileName(dir), out var g) && g < generation)
                    try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        catch (IOException) { }
    }

    /// <summary>Removes this process's copies, and those of processes that have gone.</summary>
    static void CleanCache()
    {
        try
        {
            var root = Path.Combine(AppHost.DataDir(MessagesApp.Info), "cache");
            if (!Directory.Exists(root)) return;
            foreach (var dir in Directory.GetDirectories(root))
            {
                bool mine = Path.GetFileName(dir) == Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture);
                bool alive = !mine && int.TryParse(Path.GetFileName(dir), out var pid) && ProcessAlive(pid);
                if (!alive) try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
        catch (IOException) { }
    }

    static bool ProcessAlive(int pid)
    {
        try { using var p = System.Diagnostics.Process.GetProcessById(pid); return !p.HasExited; }
        catch (Exception) { return false; }
    }
}
