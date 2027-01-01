using System.IO;
using System.Net;
using System.Net.Http;
using System.Windows;
using System.Windows.Threading;
using Arctolite.Core.Apps.Calendar;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Calendar;

/// <summary>Arctolite Calendar's settings (settings.json; calendars and events are in calendars.json).</summary>
public sealed class CalendarSettings : IAppLookSettings
{
    public AppLook Look { get; set; } = AppLook.Auto;
    /// <summary>0 day, 1 week, 2 month, 3 year.</summary>
    public int View { get; set; } = 2;
    /// <summary>Height of one hour in the day and week views (pinch to change).</summary>
    public double HourHeight { get; set; } = 64;
    /// <summary>Alerts given to new timed events (minutes before).</summary>
    public List<int> DefaultAlerts { get; set; } = new() { 15 };
    /// <summary>Alerts given to new all-day events (-540 = 9:00 on the day).</summary>
    public List<int> DefaultAllDayAlerts { get; set; } = new() { -540 };
    public string? DefaultCalendarId { get; set; }
    /// <summary>Try to show the calendars Windows keeps (Outlook / Mail and Calendar accounts).</summary>
    public bool WindowsCalendars { get; set; } = true;
    public bool Notifications { get; set; } = true;
    public bool WeekNumbers { get; set; }
    /// <summary>Sky &amp; Earth layers by name (Holidays, Moon, Sun…): on/off and colour.</summary>
    public Dictionary<string, LayerPref> Layers { get; set; } = new();
    /// <summary>The holidays' country (ISO code; null: the Windows region) and region (GB: ENG, SCT, NIR).</summary>
    public string? HolidayCountry { get; set; }
    public string? HolidayRegion { get; set; }
    /// <summary>Also show days that aren't days off (Valentine's Day, Mother's Day, Halloween…).</summary>
    public bool HolidayObservances { get; set; } = true;
    /// <summary>Show the Sky &amp; Earth panel beside the day view (when the window is wide enough).</summary>
    public bool SkyPanel { get; set; } = true;
    /// <summary>The place's ground height (from Open-Meteo), for correcting a barometer to sea level.</summary>
    public double? ElevationM { get; set; }
    public string? ElevationPlace { get; set; }
}

/// <summary>How much of a repeating event an edit or delete applies to.</summary>
public enum EditScope { ThisEvent, FutureEvents, AllEvents }

/// <summary>
/// Arctolite Calendar: day, week, month and year views, local calendars, subscriptions to calendars on the web
/// (Outlook and Google secret iCal addresses, iCloud public calendars, holidays), .ics import and export, alerts.
///
/// Alerts: the alerts of the next 30 days (local calendars, and subscriptions where alerts are switched on) are
/// handed to Windows as scheduled toasts whenever something changes, so they appear while Calendar is closed.
/// Clicking one opens "arctolite-calendar:event/UID?t=…" on that event.
/// </summary>
public static class CalendarApp
{
    public static ArctoliteAppInfo Info => ArctoliteApps.Get("calendar");
    const string AlertGroup = "events";

    static readonly SharedFile<CalendarData> DataFile = new(Info, "calendars.json", Fix);
    static readonly SharedFile<CalendarSettings> SettingsFile = new(Info, "settings.json");
    public static CalendarData Data => DataFile.Value;
    public static CalendarSettings Settings => SettingsFile.Value;
    /// <summary>Downloaded subscription events, by calendar id.</summary>
    static readonly Dictionary<string, List<CalEvent>> Feeds = new();
    static List<CalEvent> _windowsEvents = new();
    /// <summary>What happened when reading Windows' own calendars ("" = not tried yet).</summary>
    public static string WindowsStatus { get; private set; } = "";
    static readonly List<CalendarWindow> Windows = new();
    public static event Action? Changed;
    static bool _started;

    static void Fix(CalendarData d)
    {
        if (d.Calendars.All(c => c.Kind != CalendarKind.Local))
        {
            d.Calendars.Insert(0, new CalendarInfo { Name = "Home", Color = "#007AFF" });
            d.Calendars.Insert(1, new CalendarInfo { Name = "Work", Color = "#FF3B30" });
        }
    }

    public static void Save()
    {
        DataFile.Save();
        SettingsFile.Save();
        RescheduleAlerts();
        Changed?.Invoke();
    }

    public static void SaveSettings() => SettingsFile.Save();

    /// <summary>
    /// Reads the files again when another process (an older separate copy of the app) changed them, so
    /// this one never schedules or saves an old copy. True (and the windows redraw) when it did.
    /// </summary>
    public static bool Reload()
    {
        bool changed = DataFile.Refresh() | SettingsFile.Refresh();
        if (!changed) return false;
        // Subscriptions removed over there are dropped here; new ones load from their downloaded copy.
        foreach (var id in Feeds.Keys.Where(id => Calendar(id) is not { Kind: CalendarKind.Subscription }).ToList()) Feeds.Remove(id);
        Changed?.Invoke();
        return true;
    }

    public static CalendarInfo? Calendar(string id) => CalendarLayers.IsLayer(id) ? CalendarLayers.Info(id) : Data.Calendars.FirstOrDefault(c => c.Id == id);

    /// <summary>Redraws the windows (a layer was switched, or its downloaded data arrived).</summary>
    public static void NotifyChanged() => Changed?.Invoke();
    public static IEnumerable<CalendarInfo> LocalCalendars => Data.Calendars.Where(c => c.Kind == CalendarKind.Local);
    public static CalendarInfo DefaultCalendar => (Settings.DefaultCalendarId is { } id ? Calendar(id) : null) is { Kind: CalendarKind.Local } c ? c : LocalCalendars.First();

    /// <summary>The colour an event is shown in.</summary>
    public static string ColorOf(CalEvent e) => e.Color ?? Calendar(e.CalendarId)?.Color ?? "#007AFF";

    /// <summary>Every event of every calendar that's switched on.</summary>
    public static List<CalEvent> VisibleEvents()
    {
        var visible = Data.Calendars.Where(c => c.Visible).Select(c => c.Id).ToHashSet();
        var list = Data.Events.Where(e => visible.Contains(e.CalendarId)).ToList();
        foreach (var (id, events) in Feeds) if (visible.Contains(id)) list.AddRange(events);
        list.AddRange(_windowsEvents.Where(e => visible.Contains(e.CalendarId)));
        return list;
    }

    /// <summary>
    /// Every occurrence of the visible events in a range (local time), with the Sky &amp; Earth layers that are on
    /// when <paramref name="layers"/> says how much of them the view shows.
    /// </summary>
    public static List<Occurrence> Occurrences(DateTime from, DateTime to, LayerDetail? layers = null)
    {
        var list = EventExpander.Expand(VisibleEvents(), from, to);
        if (layers is not { } detail) return list;
        list.AddRange(CalendarLayers.Occurrences(from, to, detail));
        list.Sort((a, b) => a.Start != b.Start ? a.Start.CompareTo(b.Start) : b.End.CompareTo(a.End));
        return list;
    }

    // ───────── opening ─────────

    /// <summary>
    /// Opens a window. <paramref name="arg"/> may be an .ics file (import), a webcal:// or .ics address
    /// (subscribe) or a notification address ("arctolite-calendar:event/UID?t=202612041400").
    /// </summary>
    public static void Open(string? arg)
    {
        Reload();
        Start();
        (string uid, DateTime when)? show = null;
        if (arg is not null && arg.StartsWith(AppNotifier.Scheme(Info) + ":", StringComparison.OrdinalIgnoreCase))
        {
            var rest = arg[(arg.IndexOf(':') + 1)..].Trim('/');
            if (rest.StartsWith("event/", StringComparison.OrdinalIgnoreCase))
            {
                var part = rest[6..];
                int q = part.IndexOf("?t=", StringComparison.Ordinal);
                var uid = Uri.UnescapeDataString(q >= 0 ? part[..q] : part);
                var when = q >= 0 && DateTime.TryParseExact(part[(q + 3)..], "yyyyMMddHHmm", null, System.Globalization.DateTimeStyles.None, out var t) ? t : DateTime.Now;
                show = (uid, when);
            }
            if (Windows.LastOrDefault() is { } open)
            {
                if (show is { } s) open.ShowEvent(s.uid, s.when);
                open.BringForward();
                return;
            }
        }
        var w = new CalendarWindow();
        Windows.Add(w);
        w.Closed += (_, _) => Windows.Remove(w);
        w.Show();
        w.Activate();
        if (show is { } sh) w.ShowEvent(sh.uid, sh.when);
        else if (arg is not null && (arg.StartsWith("webcal", StringComparison.OrdinalIgnoreCase) || arg.StartsWith("http", StringComparison.OrdinalIgnoreCase)))
            _ = w.Subscribe(arg);
        else if (arg is not null && File.Exists(arg)) _ = w.ImportFile(arg);
    }

    /// <summary>Loads downloaded subscriptions, refreshes the stale ones, reads Windows' calendars; once per process.</summary>
    static void Start()
    {
        if (_started) return;
        _started = true;
        _ = LoadFeeds();
        if (Settings.WindowsCalendars) _ = LoadWindowsCalendars();
        PressureLog.Start(); // log a connected barometer for the Zambretti forecast's 3-hour trend
        var timer = new Ticker(Arctolite.Core.Power.TickKind.Refresh) { Interval = TimeSpan.FromMinutes(5) }; // 3.18: shared, ×2 on battery
        timer.Tick += (_, _) => { if (Windows.Count > 0) _ = RefreshDue(); };
        timer.Start();
        RescheduleAlerts();
    }

    static string FeedFile(CalendarInfo c) => Path.Combine(AppHost.DataDir(Info), "subscriptions", c.Id + ".ics");

    static async Task LoadFeeds()
    {
        await LoadCachedFeeds();
        Changed?.Invoke();
        await RefreshDue();
    }

    static readonly HashSet<string> TriedFeeds = new();
    static Task? _feedLoad;

    /// <summary>Subscriptions with a downloaded copy on disk that aren't read yet (no network needed).</summary>
    static List<CalendarInfo> UnreadFeeds() => Data.Calendars
        .Where(c => c.Kind == CalendarKind.Subscription && !Feeds.ContainsKey(c.Id) && !TriedFeeds.Contains(c.Id) && File.Exists(FeedFile(c))).ToList();

    /// <summary>Reads the downloaded copies of subscriptions (in the background), then schedules their alerts.</summary>
    static Task LoadCachedFeeds()
    {
        if (_feedLoad is { IsCompleted: false }) return _feedLoad;
        return _feedLoad = Run();
        static async Task Run()
        {
            foreach (var c in UnreadFeeds())
            {
                TriedFeeds.Add(c.Id);
                var path = FeedFile(c);
                try
                {
                    var events = await Task.Run(() => IcsParser.Parse(File.ReadAllText(path)).Events);
                    foreach (var e in events) e.CalendarId = c.Id;
                    Feeds[c.Id] = events;
                }
                catch (Exception ex) { Log.Warn("Calendar feed: " + ex.Message); }
            }
            RescheduleAlerts();
        }
    }

    static async Task RefreshDue()
    {
        // 3.18: on battery ×2, battery saver or a metered connection ×4 (on AC and unmetered: as before).
        var power = PowerWatch.Facts;
        foreach (var c in Data.Calendars.Where(c => c.Kind == CalendarKind.Subscription).ToList())
            if (c.LastRefreshUtc is null || DateTime.UtcNow - c.LastRefreshUtc.Value > Arctolite.Core.Power.RefreshPolicy.Interval(Arctolite.Core.Power.RefreshKind.Normal, TimeSpan.FromMinutes(Math.Max(15, c.RefreshMinutes)), power))
                await Refresh(c);
    }

    // ───────── subscriptions ─────────

    static readonly HttpClient Http = CreateHttp();

    static HttpClient CreateHttp()
    {
        var h = new HttpClient(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All, PooledConnectionLifetime = TimeSpan.FromMinutes(10) }) { Timeout = TimeSpan.FromSeconds(60) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("ArctoliteCalendar/1.0");
        h.DefaultRequestHeaders.Accept.ParseAdd("text/calendar, */*;q=0.5");
        return h;
    }

    /// <summary>"webcal://…" and "webcals://…" are read over https.</summary>
    public static string NormalizeUrl(string url)
    {
        url = url.Trim();
        if (url.StartsWith("webcals://", StringComparison.OrdinalIgnoreCase)) return "https://" + url[10..];
        if (url.StartsWith("webcal://", StringComparison.OrdinalIgnoreCase)) return "https://" + url[9..];
        if (!url.Contains("://")) return "https://" + url;
        return url;
    }

    /// <summary>Downloads a subscription again. Returns an error message, or null when it worked.</summary>
    static readonly HashSet<string> Refreshing = new();

    public static async Task<string?> Refresh(CalendarInfo c, bool force = false)
    {
        if (c.Url is null) return "No address";
        if (!Refreshing.Add(c.Id)) return null; // already being downloaded
        try
        {
            var url = NormalizeUrl(c.Url);
            string? text = null;
            try { text = await Download(url, force ? null : c, c); }
            catch (HttpRequestException) when (c.Url.StartsWith("webcal://", StringComparison.OrdinalIgnoreCase))
            {
                text = await Download("http://" + c.Url[9..], force ? null : c, c); // some webcal servers only speak http
            }
            c.LastRefreshUtc = DateTime.UtcNow;
            c.LastError = null;
            if (text is not null)
            {
                if (!text.Contains("BEGIN:VCALENDAR", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("That address doesn't give a calendar (.ics).");
                var cal = await Task.Run(() => IcsParser.Parse(text));
                foreach (var e in cal.Events) e.CalendarId = c.Id;
                Feeds[c.Id] = cal.Events;
                TriedFeeds.Add(c.Id);
                Directory.CreateDirectory(Path.GetDirectoryName(FeedFile(c))!);
                await File.WriteAllTextAsync(FeedFile(c), text);
                if (c.Name is "" or "Subscription" && !string.IsNullOrWhiteSpace(cal.Name)) c.Name = cal.Name!;
            }
        }
        catch (Exception ex)
        {
            c.LastError = ex is TaskCanceledException ? "The server didn't answer." : ex.Message;
            c.LastRefreshUtc = DateTime.UtcNow; // try again at the next interval, not every 5 minutes
        }
        finally { Refreshing.Remove(c.Id); }
        Save();
        return c.LastError;
    }

    static async Task<string?> Download(string url, CalendarInfo? conditional, CalendarInfo c)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        if (conditional?.ETag is { } etag && Feeds.ContainsKey(c.Id)) req.Headers.TryAddWithoutValidation("If-None-Match", etag);
        using var resp = await Http.SendAsync(req);
        if (resp.StatusCode == HttpStatusCode.NotModified) return null;
        if (resp.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
            throw new InvalidDataException(resp.StatusCode == HttpStatusCode.NotFound ? "Nothing found at that address (404). Check the link." : "The server refused (it may need a secret or public link).");
        resp.EnsureSuccessStatusCode();
        c.ETag = resp.Headers.ETag?.ToString();
        return await resp.Content.ReadAsStringAsync();
    }

    /// <summary>Adds a subscription and downloads it. Returns the calendar and an error message (null when it worked).</summary>
    public static async Task<(CalendarInfo cal, string? error)> AddSubscription(string url, string? name, string color)
    {
        var c = new CalendarInfo { Name = string.IsNullOrWhiteSpace(name) ? "Subscription" : name.Trim(), Color = color, Kind = CalendarKind.Subscription, Url = url.Trim(), RefreshMinutes = 60 };
        Data.Calendars.Add(c);
        var err = await Refresh(c, force: true);
        return (c, err);
    }

    public static void RemoveCalendar(CalendarInfo c)
    {
        Data.Calendars.Remove(c);
        Data.Events.RemoveAll(e => e.CalendarId == c.Id);
        Feeds.Remove(c.Id);
        try { if (File.Exists(FeedFile(c))) File.Delete(FeedFile(c)); } catch { }
        if (Settings.DefaultCalendarId == c.Id) Settings.DefaultCalendarId = null;
        if (!LocalCalendars.Any()) Data.Calendars.Insert(0, new CalendarInfo { Name = "Calendar", Color = "#007AFF" });
        Save();
    }

    public static int FeedCount(CalendarInfo c) => Feeds.TryGetValue(c.Id, out var l) ? l.Count : c.Kind == CalendarKind.Windows ? _windowsEvents.Count : Data.Events.Count(e => e.CalendarId == c.Id);

    // ───────── Windows' own calendars ─────────

    /// <summary>
    /// Reads the calendars Windows keeps (accounts added in Windows' Calendar app). Windows usually only allows this
    /// for packaged apps; when it refuses, nothing is shown and the reason is kept in <see cref="WindowsStatus"/>.
    /// </summary>
    public static async Task LoadWindowsCalendars()
    {
        try
        {
            var store = await global::Windows.ApplicationModel.Appointments.AppointmentManager.RequestStoreAsync(global::Windows.ApplicationModel.Appointments.AppointmentStoreAccessType.AllCalendarsReadOnly);
            if (store is null) throw new UnauthorizedAccessException("Windows didn't allow access.");
            var appts = await store.FindAppointmentsAsync(DateTimeOffset.Now.AddDays(-90), TimeSpan.FromDays(455));
            var cal = Data.Calendars.FirstOrDefault(c => c.Kind == CalendarKind.Windows);
            if (cal is null) { cal = new CalendarInfo { Name = "Windows Calendar", Color = "#5856D6", Kind = CalendarKind.Windows }; Data.Calendars.Add(cal); }
            var list = new List<CalEvent>();
            foreach (var a in appts)
            {
                var start = a.StartTime.LocalDateTime;
                list.Add(new CalEvent
                {
                    Uid = "win:" + a.LocalId, CalendarId = cal.Id, Title = a.Subject ?? "", Location = string.IsNullOrWhiteSpace(a.Location) ? null : a.Location,
                    Notes = string.IsNullOrWhiteSpace(a.Details) ? null : a.Details, Url = a.Uri?.ToString(), AllDay = a.AllDay,
                    Start = a.AllDay ? a.StartTime.Date : start, End = a.AllDay ? a.StartTime.Date.AddDays(Math.Max(1, Math.Round(a.Duration.TotalDays))) : start + a.Duration,
                    TimeZone = null,
                });
            }
            _windowsEvents = list;
            WindowsStatus = $"{list.Count} events from Windows";
            Save();
        }
        catch (Exception ex)
        {
            WindowsStatus = "Not available to desktop apps on this PC (" + ex.GetType().Name + ")";
            Log.Info("Windows calendars: " + ex.Message);
        }
    }

    // ───────── editing ─────────

    /// <summary>The master of a repeating event (the one without a RECURRENCE-ID).</summary>
    public static CalEvent? Master(CalEvent e) => e.RecurrenceId is null ? e : Data.Events.FirstOrDefault(x => x.Uid == e.Uid && x.CalendarId == e.CalendarId && x.RecurrenceId is null);

    /// <summary>Saves an edited copy. <paramref name="occ"/> is the occurrence that was opened (null for a new event).</summary>
    public static void SaveEvent(CalEvent edited, Occurrence? occ, EditScope scope)
    {
        edited.ModifiedUtc = DateTime.UtcNow;
        var original = occ?.Event;
        var master = original is null ? null : Master(original);
        if (original is null || !Data.Events.Contains(original))
        {
            Data.Events.Add(edited);
        }
        else if (master is null || !master.Repeats && original.RecurrenceId is null)
        {
            Replace(original, edited);
        }
        else if (scope == EditScope.ThisEvent || original.RecurrenceId is not null && scope == EditScope.ThisEvent)
        {
            edited.Uid = master.Uid;
            edited.CalendarId = master.CalendarId;
            edited.RecurrenceId = original.RecurrenceId ?? occ!.OriginalStart;
            edited.RRule = null;
            edited.ExDates.Clear();
            edited.RDates.Clear();
            if (original.RecurrenceId is not null) Replace(original, edited); else Data.Events.Add(edited);
        }
        else if (scope == EditScope.FutureEvents && occ!.OriginalStart > master.Start)
        {
            // The new series starts here; it keeps the old one's left-out dates and extra dates from here on
            // (moved with the change), and a "10 times" series keeps only the times that are left.
            var split = occ.OriginalStart;
            var delta = edited.AllDay == master.AllDay ? edited.Start - occ.Start : TimeSpan.Zero;
            int? left = null;
            if (RecurrenceRule.Parse(master.RRule) is { Count: { } total } oldRule && edited.RRule == master.RRule)
                left = Math.Max(1, total - oldRule.Expand(master.Start, split.AddTicks(-1)).Count());
            var exAfter = master.ExDates.Where(x => x >= split).Select(x => x + delta).ToList();
            var rAfter = master.RDates.Where(x => x >= split).Select(x => x + delta).ToList();
            EndBefore(master, split);
            edited.Uid = Guid.NewGuid().ToString("N") + "@arctolite";
            edited.RecurrenceId = null;
            edited.ExDates = exAfter;
            edited.RDates = rAfter;
            if (left is { } n && RecurrenceRule.Parse(edited.RRule) is { } r) { r.Count = n; r.Until = null; edited.RRule = r.ToString(); }
            Data.Events.Add(edited);
        }
        else
        {
            // All events: shift the series by the change made to this one, and copy everything else.
            var delta = edited.AllDay == master.AllDay ? edited.Start - occ!.Start : TimeSpan.Zero;
            var length = edited.End - edited.Start;
            if (edited.AllDay != master.AllDay)
            {
                master.AllDay = edited.AllDay;
                master.Start = edited.AllDay ? master.Start.Date : master.Start.Date + edited.Start.TimeOfDay;
                master.TimeZone = edited.AllDay ? null : edited.TimeZone;
            }
            else master.Start += delta;
            master.End = master.Start + length;
            if (delta != TimeSpan.Zero)
            {
                master.ExDates = master.ExDates.Select(x => x + delta).ToList();
                foreach (var o in Data.Events.Where(x => x.Uid == master.Uid && x.RecurrenceId is not null)) o.RecurrenceId += delta;
            }
            master.Title = edited.Title; master.Location = edited.Location; master.Notes = edited.Notes; master.Url = edited.Url;
            master.Alerts = edited.Alerts; master.Color = edited.Color; master.RRule = edited.RRule; master.ModifiedUtc = edited.ModifiedUtc;
            if (master.CalendarId != edited.CalendarId)
                foreach (var x in Data.Events.Where(x => x.Uid == master.Uid && x.CalendarId == master.CalendarId).ToList()) x.CalendarId = edited.CalendarId;
            if (master.RRule is null) Data.Events.RemoveAll(x => x.Uid == master.Uid && x.RecurrenceId is not null);
        }
        Save();
    }

    static void Replace(CalEvent original, CalEvent edited)
    {
        int i = Data.Events.IndexOf(original);
        if (i >= 0) Data.Events[i] = edited; else Data.Events.Add(edited);
    }

    /// <summary>Ends a series just before <paramref name="originalStart"/> (and drops changed copies after it).</summary>
    static void EndBefore(CalEvent master, DateTime originalStart)
    {
        var r = RecurrenceRule.Parse(master.RRule);
        if (r is not null)
        {
            r.Count = null;
            if (master.AllDay) { r.Until = originalStart.Date.AddDays(-1); r.UntilIsDate = true; r.UntilIsUtc = false; }
            else { r.Until = originalStart.AddSeconds(-1); r.UntilIsDate = false; r.UntilIsUtc = false; }
            master.RRule = r.ToString();
        }
        master.RDates.RemoveAll(d => d >= originalStart);
        Data.Events.RemoveAll(x => x.Uid == master.Uid && x.CalendarId == master.CalendarId && x.RecurrenceId is { } rid && rid >= originalStart);
    }

    public static void DeleteEvent(Occurrence occ, EditScope scope)
    {
        var e = occ.Event;
        var master = Master(e);
        if (master is null || !master.Repeats)
        {
            Data.Events.Remove(e);
            if (master is not null && e.RecurrenceId is null) Data.Events.RemoveAll(x => x.Uid == e.Uid && x.CalendarId == e.CalendarId);
        }
        else if (scope == EditScope.ThisEvent)
        {
            if (e.RecurrenceId is not null) Data.Events.Remove(e);
            master.ExDates.Add(e.RecurrenceId ?? occ.OriginalStart);
        }
        else if (scope == EditScope.FutureEvents && occ.OriginalStart > master.Start) EndBefore(master, occ.OriginalStart);
        else Data.Events.RemoveAll(x => x.Uid == master.Uid && x.CalendarId == master.CalendarId);
        Save();
    }

    // ───────── import and export ─────────

    /// <summary>Adds the events of an .ics file to a calendar (events with the same UID are replaced).</summary>
    public static int Import(IcsCalendar cal, CalendarInfo into)
    {
        var uids = cal.Events.Select(e => e.Uid).ToHashSet();
        Data.Events.RemoveAll(e => e.CalendarId == into.Id && uids.Contains(e.Uid));
        foreach (var e in cal.Events) { e.CalendarId = into.Id; Data.Events.Add(e); }
        Save();
        return cal.Events.Count(e => e.RecurrenceId is null);
    }

    public static string Export(IEnumerable<CalendarInfo> calendars)
    {
        var list = calendars.ToList();
        var ids = list.Select(c => c.Id).ToHashSet();
        var events = Data.Events.Where(e => ids.Contains(e.CalendarId)).Concat(Feeds.Where(f => ids.Contains(f.Key)).SelectMany(f => f.Value));
        return IcsWriter.Write(events, list.Count == 1 ? list[0].Name : "Arctolite Calendar", list.Count == 1 ? list[0].Color : null);
    }

    // ───────── alerts ─────────

    /// <summary>Hands the alerts of the next 30 days to Windows (cleared and rebuilt; the nearest 300).</summary>
    public static void RescheduleAlerts()
    {
        Reload();
        // Subscriptions must be read before syncing, or their alerts would look unwanted and be removed (at
        // Arctolite Launch's start-up nothing is read yet): read the downloaded copies first, then sync.
        if (UnreadFeeds().Count > 0) { _ = LoadCachedFeeds(); return; }
        var wanted = new List<(string, DateTime, string)>();
        if (Settings.Notifications)
        {
            var now = DateTime.Now;
            var until = now.AddDays(30);
            var withAlerts = Data.Calendars.Where(c => c.Visible && (c.Kind == CalendarKind.Local || c.Alerts)).Select(c => c.Id).ToHashSet();
            var events = VisibleEvents().Where(e => withAlerts.Contains(e.CalendarId)).ToList();
            if (events.Any(e => e.Alerts.Count > 0))
            {
                var due = new List<(DateTime when, Occurrence occ, int minutes)>();
                foreach (var o in EventExpander.Expand(events, now.AddDays(-2), until.AddDays(8)))
                    foreach (int m in o.Event.Alerts)
                    {
                        var when = o.AllDay ? o.Start.Date.AddMinutes(-m) : o.Start.AddMinutes(-m);
                        if (when > now && when <= until) due.Add((when, o, m));
                    }
                foreach (var (when, o, m) in due.OrderBy(x => x.when).Take(300))
                    wanted.Add((o.Event.Uid + "/" + o.OriginalStart.Ticks + "/" + m, when, AlertXml(o)));
            }
        }
        AppNotifier.Sync(Info, AlertGroup, wanted);
    }

    static string AlertXml(Occurrence o)
    {
        var e = o.Event;
        // Always the date (not "Today"): the text is fixed when the alert is scheduled, days before it shows.
        string when = o.AllDay ? o.Start.ToString("dddd d MMMM") + ", all day"
            : $"{o.Start:ddd d MMM} {TimeKit.Time(o.Start)} – {TimeKit.Time(o.End)}";
        string line2 = e.Location is { Length: > 0 } loc ? when + " · " + loc : when;
        string launch = $"{AppNotifier.Scheme(Info)}:event/{Uri.EscapeDataString(e.Uid)}?t={o.Start:yyyyMMddHHmm}";
        return $"<toast scenario=\"reminder\" activationType=\"protocol\" launch=\"{AppNotifier.X(launch)}\">" +
            "<visual><binding template=\"ToastGeneric\">" +
            $"<text>{AppNotifier.X(e.Title.Length > 0 ? e.Title : "Event")}</text><text>{AppNotifier.X(line2)}</text>" +
            "</binding></visual>" +
            "<actions>" + AppNotifier.SnoozeInput(5, 1, 10, 15, 30) + AppNotifier.SnoozeButton + AppNotifier.DismissButton + "</actions></toast>";
    }

    /// <summary>"15 minutes before", "At time of event", "On the day at 9:00", "1 day before at 9:00".</summary>
    public static string AlertText(int minutes, bool allDay)
    {
        if (allDay)
        {
            int days = (int)Math.Ceiling(minutes / 1440.0);
            var at = TimeKit.Time(TimeSpan.FromMinutes(((days * 1440 - minutes) % 1440 + 1440) % 1440));
            return days <= 0 ? $"On the day at {at}" : days == 1 ? $"1 day before at {at}" : days % 7 == 0 ? $"{days / 7} week{(days == 7 ? "" : "s")} before at {at}" : $"{days} days before at {at}";
        }
        if (minutes == 0) return "At time of event";
        if (minutes < 0) return $"{-minutes} minutes after";
        if (minutes % 10080 == 0) return minutes == 10080 ? "1 week before" : $"{minutes / 10080} weeks before";
        if (minutes % 1440 == 0) return minutes == 1440 ? "1 day before" : $"{minutes / 1440} days before";
        if (minutes % 60 == 0) return minutes == 60 ? "1 hour before" : $"{minutes / 60} hours before";
        return $"{minutes} minutes before";
    }

    public static readonly int[] TimedAlertChoices = { 0, 5, 10, 15, 30, 60, 120, 1440, 2880, 10080 };
    public static readonly int[] AllDayAlertChoices = { -540, 900, 2340, 9540 };
}
