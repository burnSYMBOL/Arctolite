using System.IO;
using System.Text.Json;
using Arctolite.Core.Apps.Calendar;
using Arctolite.Core.Apps.Reminders;
using Arctolite.Services;
using Arctolite.UI.Apps.Calendar;

namespace Arctolite.UI.Apps.Reminders;

/// <summary>Arctolite Reminders' own settings (settings.json; the reminders are in reminders.json).</summary>
public sealed class RemindersSettings : IAppLookSettings
{
    public AppLook Look { get; set; } = AppLook.Auto;
    /// <summary>"smart:Today", "smart:All", … or a list id.</summary>
    public string Selected { get; set; } = "smart:Today";
    /// <summary>Lists (or smart lists) that show their completed reminders.</summary>
    public List<string> ShowCompleted { get; set; } = new();
    public bool Notifications { get; set; } = true;
    /// <summary>For reminders with a date but no time: when to notify (minutes after midnight).</summary>
    public int AllDayAlertMinutes { get; set; } = 9 * 60;
    /// <summary>Snoozed from a notification: when each comes again.</summary>
    public Dictionary<string, DateTime> Snoozes { get; set; } = new();
    /// <summary>The number of reminders due today on the Dock icon.</summary>
    public bool Badge { get; set; } = true;
    /// <summary>An icon in the menu bar with today's reminders; closing the window then leaves the app running.</summary>
    public bool MenuBar { get; set; }
    /// <summary>A shortcut that opens the entry bar over any app.</summary>
    public bool QuickEntry { get; set; }
    public int QuickKey { get; set; } = RemindersApp.UsualKeys.Code;
    public int QuickMods { get; set; } = RemindersApp.UsualKeys.Mods;
    public string QuickKeyName { get; set; } = "R";
    /// <summary>Where new reminders go when no list is open; empty: the first one.</summary>
    public string DefaultList { get; set; } = "";
}

/// <summary>
/// Arctolite Reminders: lists, smart lists (Today, Scheduled, All, Flagged, Completed), quick add in plain English,
/// repeats, subtasks, swipe actions and notifications.
///
/// Notifications: every open reminder with a due date is handed to macOS (<see cref="Notices"/>), with Mark as Completed
/// and Snooze on it, so it appears with Reminders closed as well. They're handed over again whenever something changes.
/// For a button macOS starts the app in the background; it does what was asked and goes away again.
/// </summary>
public static class RemindersApp
{
    public static ArctoliteAppInfo Info => ArctoliteApps.Get("reminders");

    /// <summary>⌃⇧R.</summary>
    public static readonly KeyCombo UsualKeys = new(15, 0x1000 | 0x200);

    static SharedFile<RemindersData> DataFile = new(Info, "reminders.json", Fix);
    static SharedFile<RemindersSettings> SettingsFile = new(Info, "settings.json");
    public static RemindersData Data => DataFile.Value;
    public static RemindersSettings Settings => SettingsFile.Value;
    public static RemindersWindow? Window { get; private set; }
    /// <summary>Something changed: every open window redraws.</summary>
    public static event Action? Changed;

    static void Fix(RemindersData d)
    {
        if (d.Lists.Count == 0)
        {
            d.Lists.Add(new ReminderList { Name = "Reminders", Color = "#007AFF", Icon = "" });
            d.Lists.Add(new ReminderList { Name = "Shopping", Color = "#FF9500", Icon = "", Order = 1 });
        }
        if (d.Lists.All(l => l.Rules is not null)) d.Lists.Insert(0, new ReminderList { Name = "Reminders", Color = "#007AFF", Icon = "\uEA37", Order = -1 });
        // Reminders whose list is gone go to the first list.
        foreach (var r in d.Items.Where(r => d.Lists.All(l => l.Id != r.ListId || l.Rules is not null))) r.ListId = d.Lists.First(l => l.Rules is null).Id;
        // Recently Deleted keeps them for 30 days.
        if (d.Deleted is { } bin) foreach (var r in bin.Where(r => r.DeletedAt < DateTime.Now.AddDays(-30)).ToList()) { bin.Remove(r); Pictures.Forget(r, d); }
        Past.Start(d);
    }

    /// <param name="own">The person changed something (⌘Z takes it back); false: it came from Apple Reminders.</param>
    public static void Save(bool reschedule = true, bool own = true, bool sync = true)
    {
        if (Past.Note(Data, own) is { } step && own) LastStep = step;
        DataFile.Save();
        SettingsFile.Save();
        if (reschedule) Reschedule();
        if (sync) AppleSync.Later();
        Changed?.Invoke();
    }
    /// <summary>The last change the person made, for a message's Undo button.</summary>
    internal static Past.Step? LastStep { get; private set; }
    internal static void Refreshed() { Reschedule(); Changed?.Invoke(); }
    internal static bool Undo(Past.Step? which = null) { if (!Past.Undo(Data, which)) return false; Written(); return true; }
    public static bool Redo() { if (!Past.Redo(Data)) return false; Written(); return true; }
    static void Written() { DataFile.Save(); Reschedule(); AppleSync.Later(); Changed?.Invoke(); }

    public static void SaveSettings() => SettingsFile.Save();

    /// <summary>For the checks: forgets what's in memory, as if the app had been closed.</summary>
    internal static void Forget() { DataFile = new(Info, "reminders.json", Fix); SettingsFile = new(Info, "settings.json"); AppleSync.Forget(); }

    public static ReminderList? List(string id) => Data.Lists.FirstOrDefault(l => l.Id == id);
    /// <summary>The lists that hold reminders (not the smart ones), in order.</summary>
    public static IEnumerable<ReminderList> Lists => Data.Lists.Where(l => l.Rules is null).OrderBy(l => l.Order);
    public static ReminderList DefaultList => Lists.FirstOrDefault(l => l.Id == Settings.DefaultList) ?? Lists.First();
    public static List<string> AllTags => Data.Items.SelectMany(r => r.Tags ?? []).GroupBy(t => t, StringComparer.CurrentCultureIgnoreCase).Select(g => g.First()).Order(StringComparer.CurrentCultureIgnoreCase).ToList();
    public static int DueToday => Data.Items.Count(r => r.ParentId is null && ReminderLogic.InSmartList(r, SmartList.Today, DateTime.Now));

    // ───────── opening, and the notifications' buttons ─────────

    static readonly (string id, string text, int minutes)[] Snoozing = [("snooze15", "Snooze 15 min", 15), ("snooze60", "Snooze 1 hour", 60), ("snooze1440", "Snooze 1 day", 1440)];
    public static readonly NoticeKind Kind = new("reminder", [new NoticeButton("complete", "Mark as Completed"), .. Snoozing.Select(s => new NoticeButton(s.id, s.text))]);

    static bool _hooked;
    public static RemindersWindow Open()
    {
        var w = new RemindersWindow();
        Window = w;
        w.Closed += (_, _) => { if (Window == w) Window = null; };
        if (!_hooked)
        {
            _hooked = true;
            Notices.Answered = Answer;
            // One comes due while the app is open: shown as usual, and the list turns it red.
            Notices.ShowInFront = _ => { Dispatcher.UIThread.Post(() => Changed?.Invoke()); return true; };
            Mac.Woke += () => { Reschedule(); Changed?.Invoke(); };
            Changed += Stay.Update;
        }
        Stay.Wire(w);
        TakeTicks(); _notes?.Dispose(); _notes = ReminderTicks.WatchNotes(TakeTicks); w.Closed += (_, _) => { _notes?.Dispose(); _notes = null; };
        AppleSync.Wire();
        AppleSync.Later();
        Reschedule();
        return w;
    }

    static IDisposable? _notes;
    /// <summary>What was ticked off in Arctolite Calendar.</summary>
    internal static void TakeTicks()
    {
        var all = ReminderTicks.Waiting(); if (all.Count == 0) return; bool changed = false;
        foreach (var t in all) if (Data.Items.FirstOrDefault(r => r.Id == t.Id) is { } r && ReminderTicks.Apply(r, t)) { Settled(r); changed = true; }
        if (changed) Save(); foreach (var t in all) ReminderTicks.Forget(t.File); // (written first: nothing is lost in between)
    }

    static void Answer(string id, string button)
    {
        id = Plain(id);
        if (Data.Items.FirstOrDefault(r => r.Id == id) is not { } r) { if (button == "") Window?.BringForward(); return; }
        if (button == "complete") { if (!r.Completed) { ReminderLogic.Complete(r, DateTime.Now); Settled(r); Save(); } }
        else if (Snoozing.FirstOrDefault(s => s.id == button) is { minutes: > 0 } s) { Settings.Snoozes[id] = DateTime.Now.AddMinutes(s.minutes); Save(); }
        else { Window?.BringForward(); Window?.Reveal(id); }
    }

    /// <summary>Dealt with: a snooze is off, and what's shown in Notification Centre goes away.</summary>
    static void Settled(Reminder r) { Settings.Snoozes.Remove(r.Id); Notices.Clear([r.Id, "snooze/" + r.Id, "early/" + r.Id, .. Notices.Placed.Keys.Where(k => k.StartsWith("again/") && Plain(k) == r.Id), .. Enumerable.Range(1, Again).Select(n => $"again/{n}/{r.Id}")]); }
    /// <summary>A notification's id is the reminder's, with what kind of time it is in front ("early/…", "again/3/…").</summary>
    static string Plain(string id) => id[(id.LastIndexOf('/') + 1)..];

    // ───────── notifications ─────────

    /// <summary>Hands every coming due reminder (and snooze) to macOS.</summary>
    public static void Reschedule()
    {
        var now = DateTime.Now;
        foreach (var id in Settings.Snoozes.Where(s => s.Value <= now || Data.Items.All(r => r.Id != s.Key || r.Completed)).Select(s => s.Key).ToList()) Settings.Snoozes.Remove(id);
        if (!Settings.Notifications) { Notices.Set([]); return; }
        var allDay = TimeSpan.FromMinutes(Settings.AllDayAlertMinutes); var wanted = new List<Notice>();
        foreach (var r in Data.Items.Where(r => !r.Completed && r.Due is not null && r.Title.Length + (r.Notes?.Length ?? 0) > 0 && !AppleSync.TellsInstead(r)))
        {
            var due = r.HasTime ? r.Due!.Value : r.Due!.Value.Date + allDay; wanted.Add(Make(r, r.Id, due));
            if (r.Early is > 0 and { } e) { var early = Make(r, "early/" + r.Id, due.AddMinutes(-e)); wanted.Add(early with { Text = string.Join(" · ", new[] { "Due " + ReminderLogic.DueText(r, early.At, TimeKit.Use24h), early.Text }.Where(x => x.Length > 0)) }); }
            // One that repeats and is ignored tells again each time. macOS keeps only so many: every reminder's next time comes first, then the second ones…
            int n = 0; foreach (var next in ReminderLogic.Again(r, now, Again, allDay)) { n++; wanted.Add(Make(r, $"again/{n}/{r.Id}", r.HasTime ? next : next.Date + allDay) with { Turn = n }); }
        }
        wanted.AddRange(Settings.Snoozes.Select(s => Make(Data.Items.First(r => r.Id == s.Key), "snooze/" + s.Key, s.Value) with { Moment = true }));
        Notices.Set(wanted);
        if (wanted.Any(n => n.At > now)) Notices.AskOnce();
    }
    /// <summary>How many further times of a repeating reminder are handed over, if there is room.</summary>
    const int Again = 12;

    static Notice Make(Reminder r, string id, DateTime at) => new(id, at, (r.Priority > 0 ? new string('!', (int)r.Priority) + " " : "") + (r.Title.Length > 0 ? r.Title : "Reminder"),
        string.Join(" · ", new[] { List(r.ListId)?.Name, string.IsNullOrWhiteSpace(r.Notes) ? null : r.Notes!.Split('\n')[0] }.Where(x => !string.IsNullOrEmpty(x)))) { Kind = Kind.Id };

    // ───────── changes ─────────

    /// <summary>Ticks a reminder off (or on again). Repeating reminders move to their next date instead.</summary>
    public static bool Toggle(Reminder r)
    {
        bool moved = false;
        if (r.Completed) { r.Completed = false; r.CompletedAt = null; }
        else { moved = ReminderLogic.Complete(r, DateTime.Now); Settled(r); }
        Save();
        return moved;
    }

    public static void Delete(Reminder r)
    {
        foreach (var x in Data.Items.Where(x => x.Id == r.Id || x.ParentId == r.Id).ToList()) { Data.Items.Remove(x); Bin(x); }
        Settled(r);
        Save();
    }

    /// <summary>Into Recently Deleted (it isn't in the lists any more, or won't be).</summary>
    internal static void Bin(Reminder r) { var bin = Data.Deleted ??= []; bin.RemoveAll(x => x.Id == r.Id); r.DeletedAt = DateTime.Now; bin.Insert(0, r); }
    public static void PutBack(Reminder r)
    {
        foreach (var x in Data.Deleted!.Where(x => x.Id == r.Id || x.ParentId == r.Id).ToList()) { Data.Deleted!.Remove(x); x.DeletedAt = null; if (List(x.ListId) is not { Rules: null }) x.ListId = DefaultList.Id; if (x.ParentId is { } p && x.Id == r.Id && Data.Items.All(i => i.Id != p)) x.ParentId = null; Data.Items.RemoveAll(i => i.Id == x.Id); Data.Items.Add(x); }
        Save();
    }
    /// <summary>For good; their pictures go to the Trash.</summary>
    public static void Purge(IEnumerable<Reminder> gone) { foreach (var r in gone.ToList()) { Data.Deleted?.Remove(r); Pictures.Forget(r, Data); } Save(reschedule: false); }

    public static double NextOrder(string listId) => Data.Items.Where(x => x.ListId == listId).Select(x => x.Order).DefaultIfEmpty(0).Max() + 1;

    // ───────── import and export ─────────

    sealed class Bundle
    {
        public string Format { get; set; } = "Arctolite Reminders 1";
        public RemindersData Data { get; set; } = new();
    }

    public static void ExportJson(string path)
    {
        File.WriteAllText(path, JsonSerializer.Serialize(new Bundle { Data = Data }, new JsonSerializerOptions { WriteIndented = true }));
    }

    /// <summary>All reminders as VTODOs (lists become categories; subtasks point to their parents).</summary>
    public static void ExportIcs(string path, string? listId = null)
    {
        var w = IcsWriter.Begin(listId is null ? "Reminders" : List(listId)?.Name, listId is null ? null : List(listId)?.Color);
        foreach (var r in Data.Items.Where(r => listId is null || r.ListId == listId))
            IcsWriter.Todo(w, new IcsTodo
            {
                Uid = r.Id, Title = r.Title, Notes = r.Notes, Url = r.Url, Due = r.Due, DueHasTime = r.HasTime, Completed = r.Completed,
                CompletedUtc = r.CompletedAt?.ToUniversalTime(), Priority = ReminderLogic.ToIcs(r.Priority), RRule = r.RRule,
                ParentUid = r.ParentId, Category = List(r.ListId)?.Name, Flagged = r.Flagged,
            });
        File.WriteAllText(path, IcsWriter.End(w));
    }

    /// <summary>Reads a JSON backup or an .ics file's to-dos. Returns how many reminders were added.</summary>
    public static int Import(string path, string? intoListId)
    {
        var text = File.ReadAllText(path);
        int added = 0;
        if (text.TrimStart().StartsWith('{'))
        {
            var b = JsonSerializer.Deserialize<Bundle>(text) ?? throw new InvalidDataException("Not an Arctolite Reminders backup.");
            Data.Templates = [.. Data.Templates ?? [], .. (b.Data.Templates ?? []).Where(t => Data.Templates?.Any(x => x.Id == t.Id) != true)];
            foreach (var l in b.Data.Lists.Where(l => Data.Lists.All(x => x.Id != l.Id))) { l.Order = Data.Lists.Count; Data.Lists.Add(l); }
            foreach (var r in b.Data.Items.Where(r => Data.Items.All(x => x.Id != r.Id))) { Data.Items.Add(r); added++; }
        }
        else
        {
            var cal = IcsParser.Parse(text);
            if (cal.Todos.Count == 0) throw new InvalidDataException(cal.Events.Count > 0 ? "This file has calendar events but no reminders — open it with Arctolite Calendar." : "No reminders found in this file.");
            var byCategory = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var t in cal.Todos)
            {
                string listId = intoListId ?? DefaultList.Id;
                if (intoListId is null && t.Category is { Length: > 0 } cat)
                {
                    if (!byCategory.TryGetValue(cat, out var lid))
                    {
                        var existing = Data.Lists.FirstOrDefault(l => l.Name.Equals(cat, StringComparison.OrdinalIgnoreCase));
                        if (existing is null)
                        {
                            existing = new ReminderList { Name = cat, Color = TimeKit.Colors[Data.Lists.Count % TimeKit.Colors.Length], Order = Data.Lists.Count };
                            Data.Lists.Add(existing);
                        }
                        byCategory[cat] = lid = existing.Id;
                    }
                    listId = lid;
                }
                if (Data.Items.Any(x => x.Id == t.Uid)) continue;
                Data.Items.Add(new Reminder
                {
                    Id = t.Uid, ListId = listId, Title = t.Title, Notes = t.Notes, Url = t.Url, Due = t.Due, HasTime = t.DueHasTime,
                    RRule = t.RRule, Priority = ReminderLogic.FromIcs(t.Priority), Flagged = t.Flagged, Completed = t.Completed,
                    CompletedAt = t.CompletedUtc?.ToLocalTime(), ParentId = t.ParentUid, Order = NextOrder(listId),
                });
                added++;
            }
            // Subtasks whose parent isn't in the file become ordinary reminders.
            foreach (var r in Data.Items.Where(r => r.ParentId is not null && Data.Items.All(p => p.Id != r.ParentId))) r.ParentId = null;
        }
        Save();
        return added;
    }
}
