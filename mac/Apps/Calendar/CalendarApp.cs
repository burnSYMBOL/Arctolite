using System.IO;
using System.Net;
using System.Net.Http;
using Arctolite.Core.Apps.Calendar;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Calendar;

/// <summary>Arctolite Calendar's settings (settings.json; calendars and events are in calendars.json).</summary>
public sealed class CalendarSettings : IAppLookSettings
{
    public AppLook Look { get; set; } = AppLook.Auto;
    /// <summary>0 day, 1 week, 2 month, 3 year, 4 list.</summary>
    public int View { get; set; } = 2;
    /// <summary>Height of one hour in the day and week views (pinch to change).</summary>
    public double HourHeight { get; set; } = 64;
    /// <summary>Alerts given to new timed events (minutes before).</summary>
    public List<int> DefaultAlerts { get; set; } = new() { 15 };
    /// <summary>Alerts given to new all-day events (-540 = 9:00 on the day).</summary>
    public List<int> DefaultAllDayAlerts { get; set; } = new() { -540 };
    public string? DefaultCalendarId { get; set; }
    /// <summary>Show the calendars the Mac keeps (iCloud, Google, Exchange… from System Settings).</summary>
    public bool MacCalendars { get; set; }
    /// <summary>Alerts of the Mac's calendars are shown here, for people who switched off the Mac's own Calendar's.</summary>
    public bool MacAlerts { get; set; }
    /// <summary>How long a new event lasts, in minutes.</summary>
    public int NewLength { get; set; } = 60;
    public bool HideWeekends { get; set; }
    /// <summary>A second time zone beside the hours.</summary>
    public string? SecondZone { get; set; }
    public List<CalendarSet> Sets { get; set; } = new();
    /// <summary>The next event in the menu bar; the app then stays there when its window is closed.</summary>
    public bool MenuBar { get; set; }
    /// <summary>With its name and how long until then, not only the icon.</summary>
    public bool MenuBarText { get; set; } = true;
    public bool QuickEntry { get; set; }
    public int QuickKey { get; set; } = 0x28;
    public int QuickMods { get; set; } = UsualKeys.Mods;
    internal static readonly KeyCombo UsualKeys = new(0x28, 0x1200); // ⌃⇧K
    public string QuickKeyName { get; set; } = "K";
    public bool Notifications { get; set; } = true;
    public bool WeekNumbers { get; set; }
    /// <summary>Sky &amp; Earth layers by name (Holidays, Moon, Sun…): on/off and colour.</summary>
    public Dictionary<string, LayerPref> Layers { get; set; } = new();
    /// <summary>The holidays' country (ISO code; null: the Mac's region) and region (GB: ENG, SCT, NIR).</summary>
    public string? HolidayCountry { get; set; }
    public string? HolidayRegion { get; set; }
    /// <summary>Also show days that aren't days off (Valentine's Day, Mother's Day, Halloween…).</summary>
    public bool HolidayObservances { get; set; } = true;
    /// <summary>Show the Sky &amp; Earth panel beside the day view (when the window is wide enough).</summary>
    public bool SkyPanel { get; set; } = true;
    /// <summary>The side bar with the small month and the calendars.</summary>
    public bool SideBar { get; set; } = true;
    /// <summary>Reminders with a date, from Arctolite Reminders.</summary>
    public bool Reminders { get; set; } = true;
    /// <summary>The place for sunrise, planets, tides and climate, when chosen here (else Almanac's).</summary>
    public string? PlaceName { get; set; }
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    /// <summary>May download other countries' holidays from Nager.Date (asked for by choosing one, or with a button).</summary>
    public bool OnlineHolidays { get; set; }
    /// <summary>May ask Open-Meteo for the air pressure of the place (the forecast's button).</summary>
    public bool OnlinePressure { get; set; }
    /// <summary>Snoozed alerts, by the alert's id.</summary>
    public Dictionary<string, SnoozedAlert> Snoozes { get; set; } = new();
}

/// <summary>Calendars that belong together ("Work", "Family"): choosing the set shows these and hides the rest.</summary>
public sealed class CalendarSet { public string Name { get; set; } = ""; public List<string> Shown { get; set; } = new(); }

/// <summary>An alert that comes again.</summary>
public sealed class SnoozedAlert { public DateTime At { get; set; } public string Title { get; set; } = ""; public string Text { get; set; } = ""; }

/// <summary>How much of a repeating event an edit or delete applies to.</summary>
public enum EditScope { ThisEvent, FutureEvents, AllEvents }

/// <summary>
/// Arctolite Calendar: day, week, month and year views, local calendars, subscriptions to calendars on the web
/// (Outlook and Google secret iCal addresses, iCloud public calendars, holidays), .ics import and export, alerts.
///
/// Alerts: those of the next year (local calendars, and subscriptions where alerts are switched on) are
/// handed to macOS (<see cref="Notices"/>) whenever something changes, so they appear with Calendar closed as well.
/// The Mac alerts for its own calendars itself, so they do here only when the person wants that instead.
/// </summary>
public static partial class CalendarApp
{
    public static ArctoliteAppInfo Info => ArctoliteApps.Get("calendar");

    static SharedFile<CalendarData> DataFile = new(Info, "calendars.json", Fix);
    static SharedFile<CalendarSettings> SettingsFile = new(Info, "settings.json");
    public static CalendarData Data => DataFile.Value;
    public static CalendarSettings Settings => SettingsFile.Value;
    /// <summary>Downloaded subscription events, by calendar id.</summary>
    static readonly Dictionary<string, List<CalEvent>> Feeds = new();
    public static CalendarWindow? Window { get; private set; }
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
        LastStep = CalPast.Note(Data);
        DataFile.Save();
        SettingsFile.Save();
        RescheduleAlerts();
        CalendarStay.Update();
        Changed?.Invoke();
    }

    public static void SaveSettings() => SettingsFile.Save();

    /// <summary>For the checks: forgets what's in memory, as if the app had been closed.</summary>
    internal static void Forget()
    {
        DataFile = new(Info, "calendars.json", Fix);
        SettingsFile = new(Info, "settings.json");
        Feeds.Clear(); TriedFeeds.Clear(); _macEvents = new(); _started = false; _macFrom = _macTo = default; CalPast.Start(Data); CalendarLayers.Forget(); ForgetTasks();
    }

    public static CalendarInfo? Calendar(string id) => CalendarLayers.IsLayer(id) ? CalendarLayers.Info(id) : id == TaskCalendar ? TaskInfo : Data.Calendars.FirstOrDefault(c => c.Id == id);

    /// <summary>Redraws the windows (a layer was switched, or its downloaded data arrived), a moment later: a layer may say so while a view is being built.</summary>
    public static void NotifyChanged() => Dispatcher.UIThread.Post(() => Changed?.Invoke());
    public static IEnumerable<CalendarInfo> LocalCalendars => Data.Calendars.Where(c => c.Kind == CalendarKind.Local);
    /// <summary>Where new events go: your own calendars, and the Mac's that take them.</summary>
    public static IEnumerable<CalendarInfo> Writable => Data.Calendars.Where(c => !c.ReadOnly);
    public static CalendarInfo NewCalendar => Settings.DefaultCalendarId is { } id && Calendar(id) is { ReadOnly: false } c ? c : DefaultCalendar;
    /// <summary>An own calendar (imports go there, and what needs one that is always there).</summary>
    public static CalendarInfo DefaultCalendar => (Settings.DefaultCalendarId is { } id ? Calendar(id) : null) is { Kind: CalendarKind.Local } c ? c : LocalCalendars.First();

    /// <summary>The colour an event is shown in.</summary>
    public static string ColorOf(CalEvent e) => e.Color ?? Calendar(e.CalendarId)?.Color ?? "#007AFF";

    /// <summary>Every event of every calendar that's switched on.</summary>
    public static List<CalEvent> VisibleEvents()
    {
        var visible = Data.Calendars.Where(c => c.Visible).Select(c => c.Id).ToHashSet();
        var list = Data.Events.Where(e => visible.Contains(e.CalendarId)).ToList();
        foreach (var (id, events) in Feeds) if (visible.Contains(id)) list.AddRange(events);
        list.AddRange(_macEvents.Where(e => visible.Contains(e.CalendarId)));
        return list;
    }

    /// <summary>
    /// Every occurrence of the visible events in a range (local time), with the Sky &amp; Earth layers that are on
    /// when <paramref name="layers"/> says how much of them the view shows.
    /// </summary>
    public static List<Occurrence> Occurrences(DateTime from, DateTime to, LayerDetail? layers = null)
    {
        NeedMac(from, to);
        var list = EventExpander.Expand(VisibleEvents(), from, to);
        if (layers is not { } detail) return list;
        list.AddRange(CalendarLayers.Occurrences(from, to, detail));
        if (detail != LayerDetail.Year) list.AddRange(TaskOccurrences(from, to));
        list.Sort((a, b) => a.Start != b.Start ? a.Start.CompareTo(b.Start) : b.End.CompareTo(a.End));
        return list;
    }

    // ───────── opening ─────────

    static bool _hooked;
    public static CalendarWindow Open()
    {
        var w = new CalendarWindow();
        Window = w;
        w.Closed += (_, _) => { if (Window == w) Window = null; _refresh?.Stop(); StopTasks(); };
        CalPast.Start(Data);
        CalendarStay.Wire(w);
        if (!_hooked)
        {
            _hooked = true;
            Notices.Answered = Answer;
            Mac.Woke += () => { CalendarLayers.Invalidate(); RescheduleAlerts(); CalendarStay.Update(); Changed?.Invoke(); _ = RefreshDue(); if (Settings.MacCalendars) MacChanged(); };
        }
        Start();
        return w;
    }

    static readonly int[] SnoozeMinutes = [5, 15, 60];
    static readonly NoticeButton[] Snoozing = [.. SnoozeMinutes.Select(m => new NoticeButton("snooze" + m, m == 60 ? "Snooze 1 hour" : $"Snooze {m} min"))];
    public static readonly NoticeKind AlertKind = new("alert", Snoozing);
    /// <summary>The alert of an event with a video call.</summary>
    public static readonly NoticeKind CallKind = new("call", [new NoticeButton("join", "Join Call", true), .. Snoozing]);

    /// <summary>A click on an alert ("uid/start ticks/minutes before"), or on its Snooze (Calendar may have been started for it).</summary>
    static void Answer(string id, string button)
    {
        var n = Notices.Placed.GetValueOrDefault(id);
        if (id.StartsWith("snooze:")) id = id[7..];
        if (button.StartsWith("snooze"))
        {
            var had = Settings.Snoozes.GetValueOrDefault(id);
            var (uid, start) = Parts(id);
            var o = had is null && n is null ? Occurrences(start.AddDays(-1), start.AddDays(2)).FirstOrDefault(o => o.Event.Uid == uid && o.OriginalStart == start) : null;
            Settings.Snoozes[id] = new SnoozedAlert { At = DateTime.Now.AddMinutes(int.Parse(button[6..])), Title = had?.Title ?? n?.Title ?? (o is null ? "Event" : AlertTitle(o)), Text = had?.Text ?? n?.Text ?? (o is null ? "" : AlertLine(o)) };
            SaveSettings();
            RescheduleAlerts();
            return;
        }
        var (u, at) = Parts(id);
        if (button == "join" && VisibleEvents().FirstOrDefault(e => e.Uid == u) is { } meeting && CallLink.Find(meeting) is { } link) { Mac.OpenUrl(link.Url); return; }
        if (Linger.Hidden) Linger.Show(); else Window?.BringForward();
        if (u.Length > 0) Window?.ShowEvent(u, at);
    }

    static (string uid, DateTime start) Parts(string id)
    {
        var p = id.Split('/');
        return p.Length >= 3 && long.TryParse(p[^2], out var t) ? (string.Join('/', p[..^2]), new DateTime(t)) : ("", default);
    }

    /// <summary>Loads downloaded subscriptions, refreshes the stale ones, reads the Mac's calendars if that's on.</summary>
    static void Start()
    {
        StartTasks();
        if (_started) { _ = RefreshDue(); return; }
        _started = true;
        _ = LoadFeeds();
        if (Settings.MacCalendars) _ = LoadMacCalendars(mayAsk: false);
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

    static DispatcherTimer? _refresh;
    static DateTime DueUtc(CalendarInfo c) => c.LastRefreshUtc is { } last ? last + TimeSpan.FromMinutes(Math.Max(15, c.RefreshMinutes)) : DateTime.MinValue;

    /// <summary>Downloads the subscriptions that are due, then waits for the next one (one timer; none without subscriptions).</summary>
    static async Task RefreshDue()
    {
        _refresh?.Stop();
        List<CalendarInfo> Subscribed() => Data.Calendars.Where(c => c.Kind == CalendarKind.Subscription).ToList();
        foreach (var c in Subscribed()) if (DueUtc(c) <= DateTime.UtcNow) await Refresh(c);
        if (Window is null || Subscribed() is not { Count: > 0 } all) return;
        var wait = all.Min(DueUtc) - DateTime.UtcNow;
        if (_refresh is null) { _refresh = new DispatcherTimer(DispatcherPriority.Background); _refresh.Tick += (_, _) => { _refresh!.Stop(); _ = RefreshDue(); }; }
        _refresh.Interval = wait < TimeSpan.FromMinutes(1) ? TimeSpan.FromMinutes(1) : wait > TimeSpan.FromHours(12) ? TimeSpan.FromHours(12) : wait + TimeSpan.FromSeconds(1);
        _refresh.Start();
    }
    /// <summary>For the checks: a download is waited for.</summary>
    internal static bool Waits => _refresh is { IsEnabled: true };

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
            c.LastRefreshUtc = DateTime.UtcNow; // try again at the next interval, not at once
        }
        finally { Refreshing.Remove(c.Id); }
        Save();
        return c.LastError;
    }

    /// <summary>For the checks: answers instead of the internet.</summary>
    internal static Func<string, string>? PretendDownload { get; set; }

    static async Task<string?> Download(string url, CalendarInfo? conditional, CalendarInfo c)
    {
        if (PretendDownload is { } p) return p(url);
        if (Mac.Quiet) throw new InvalidDataException("offline");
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
        _ = RefreshDue();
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

    public static int FeedCount(CalendarInfo c) => Feeds.TryGetValue(c.Id, out var l) ? l.Count : c.Kind == CalendarKind.Windows ? _macEvents.Count(e => e.CalendarId == c.Id) : Data.Events.Count(e => e.CalendarId == c.Id);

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
            var delta = Shift(master, edited, occ);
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
            var delta = Shift(master, edited, occ!);
            var length = edited.End - edited.Start;
            if (edited.AllDay != master.AllDay)
            {
                master.AllDay = edited.AllDay;
                master.Start = edited.AllDay ? master.Start.Date : master.Start.Date + edited.Start.TimeOfDay;
                master.TimeZone = edited.AllDay ? null : edited.TimeZone;
            }
            else { master.Start += delta; if (!master.AllDay) master.TimeZone = edited.TimeZone; }
            master.End = master.Start + length;
            if (delta != TimeSpan.Zero)
            {
                master.ExDates = master.ExDates.Select(x => x + delta).ToList();
                foreach (var o in Data.Events.Where(x => x.Uid == master.Uid && x.RecurrenceId is not null)) o.RecurrenceId += delta;
            }
            master.Title = edited.Title; master.Location = edited.Location; master.Notes = edited.Notes; master.Url = edited.Url;
            master.Travel = edited.Travel; master.Files = edited.Files; master.Alerts = edited.Alerts; master.Color = edited.Color; master.RRule = edited.RRule; master.ModifiedUtc = edited.ModifiedUtc; master.Invitees = edited.Invitees; master.Sequence = edited.Sequence;
            if (master.CalendarId != edited.CalendarId)
                foreach (var x in Data.Events.Where(x => x.Uid == master.Uid && x.CalendarId == master.CalendarId).ToList()) x.CalendarId = edited.CalendarId;
            if (master.RRule is null) Data.Events.RemoveAll(x => x.Uid == master.Uid && x.RecurrenceId is not null);
        }
        Save();
    }

    /// <summary>How far a series' own clock moves when one of its times was changed (0 when it became or stopped being all-day). A new time zone is part of it.</summary>
    static TimeSpan Shift(CalEvent master, CalEvent edited, Occurrence occ)
    {
        if (edited.AllDay != master.AllDay) return TimeSpan.Zero; if (edited.AllDay) return edited.Start - occ.Start;
        var zone = TimeZoneMap.Find(edited.TimeZone); var had = TimeZoneMap.Find(master.TimeZone);
        var moved = edited.Start - (zone is null ? occ.Start : TimeZoneMap.Convert(occ.Start, TimeZoneInfo.Local, zone)); // on the new clock
        return moved + (zone is null || had is null ? TimeSpan.Zero : TimeZoneMap.Convert(master.Start, had, zone) - master.Start);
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

    /// <summary>Hands the alerts of the next year (and the snoozed ones) to macOS, which keeps 60: the next one of everything first.</summary>
    public static void RescheduleAlerts()
    {
        // Subscriptions must be read first, or their alerts would look unwanted and be taken back.
        if (UnreadFeeds().Count > 0) { _ = LoadCachedFeeds(); return; }
        var wanted = new List<Notice>();
        var now = DateTime.Now;
        foreach (var id in Settings.Snoozes.Where(s => s.Value.At <= now).Select(s => s.Key).ToList()) Settings.Snoozes.Remove(id);
        if (Settings.Notifications)
        {
            var until = now.AddDays(366);
            var withAlerts = Data.Calendars.Where(c => c.Visible && (c.Kind == CalendarKind.Local || c.Kind == CalendarKind.Subscription && c.Alerts || c.Kind == CalendarKind.Windows && Settings.MacAlerts)).Select(c => c.Id).ToHashSet();
            var events = VisibleEvents().Where(e => withAlerts.Contains(e.CalendarId) && e.Alerts.Count > 0).ToList();
            if (events.Count > 0)
            {
                var turns = new Dictionary<string, int>();
                foreach (var o in EventExpander.Expand(events, now.AddDays(-2), until.AddMinutes(events.Max(e => Math.Clamp(e.Alerts.Max(), 0, 525600)) + 1440)))
                {
                    // A series' first times go before the hundredth time of another one.
                    var series = MacCalendars.Parts(o.Event.Uid) is { } p ? p.Id : o.Event.Uid; int turn = turns.GetValueOrDefault(series); if (turn >= MostTimes) continue; bool any = false;
                    foreach (int m in o.Event.Alerts)
                    {
                        var when = o.AllDay ? o.Start.Date.AddMinutes(-m) : o.Start.AddMinutes(-m - (o.Event.Travel ?? 0));
                        if (when <= now || when > until) continue; any = true;
                        wanted.Add(new Notice(o.Event.Uid + "/" + o.OriginalStart.Ticks + "/" + m, when, AlertTitle(o), AlertLine(o)) { Kind = CallLink.Find(o.Event) is null ? AlertKind.Id : CallKind.Id, Moment = !o.AllDay, Turn = turn });
                    }
                    if (any) turns[series] = turn + 1;
                }
            }
            foreach (var (id, s) in Settings.Snoozes) wanted.Add(new Notice("snooze:" + id, s.At, s.Title, s.Text) { Kind = AlertKind.Id, Moment = true });
        }
        Notices.Set(wanted.DistinctBy(n => n.Id).ToList());
        if (wanted.Count > 0) Notices.AskOnce();
    }
    /// <summary>So many times of one series are handed over at most.</summary>
    const int MostTimes = 24;

    static string AlertTitle(Occurrence o) => o.Event.Title.Length > 0 ? o.Event.Title : "Event";

    static string AlertLine(Occurrence o)
    {
        // Always the date (not "Today"): the text is fixed when the alert is handed over, days before it shows.
        string when = o.AllDay ? o.Start.ToString("dddd d MMMM") + ", all day"
            : $"{o.Start:ddd d MMM} {TimeKit.Time(o.Start)} – {TimeKit.Time(o.End)}";
        if (!o.AllDay && o.Event.Travel is > 0 and var way) when += $" · leave by {TimeKit.Time(o.Start.AddMinutes(-way))}";
        return o.Event.Location is { Length: > 0 } loc ? when + " · " + loc : when;
    }

    /// <summary>"15 minutes before", "At time of event", "On the day at 9:00", "1 day before at 9:00".</summary>
    public static string AlertText(int minutes, bool allDay, bool travel = false)
    {
        if (travel && !allDay) return minutes == 0 ? "When it's time to leave" : AlertText(minutes, false) + " leaving";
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
