using System.IO;
using System.Text.Json;
using System.Windows;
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
}

/// <summary>
/// Arctolite Reminders: lists, smart lists (Today, Scheduled, All, Flagged, Completed), quick add in plain English,
/// repeats, subtasks, swipe actions and notifications.
///
/// Notifications: every open reminder with a due date is handed to Windows as a scheduled toast (Mark as completed,
/// Snooze, Dismiss), so it appears even when Reminders is closed. They're scheduled again whenever something
/// changes. "Mark as completed" opens "arctolite-reminders:complete/ID", which ticks the reminder off without
/// opening a window.
/// </summary>
public static class RemindersApp
{
    public static ArctoliteAppInfo Info => ArctoliteApps.Get("reminders");
    const string Group = "reminders";

    static readonly SharedFile<RemindersData> DataFile = new(Info, "reminders.json", Fix);
    static readonly SharedFile<RemindersSettings> SettingsFile = new(Info, "settings.json");
    public static RemindersData Data => DataFile.Value;
    public static RemindersSettings Settings => SettingsFile.Value;
    static readonly List<RemindersWindow> Windows = new();
    /// <summary>Something changed: every open window redraws.</summary>
    public static event Action? Changed;

    static void Fix(RemindersData d)
    {
        if (d.Lists.Count == 0)
        {
            d.Lists.Add(new ReminderList { Name = "Reminders", Color = "#007AFF", Icon = "" });
            d.Lists.Add(new ReminderList { Name = "Shopping", Color = "#FF9500", Icon = "", Order = 1 });
        }
        // Reminders whose list is gone go to the first list.
        foreach (var r in d.Items.Where(r => d.Lists.All(l => l.Id != r.ListId))) r.ListId = d.Lists[0].Id;
    }

    public static void Save(bool reschedule = true)
    {
        DataFile.Save();
        SettingsFile.Save();
        if (reschedule) Reschedule();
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
        if (changed) Changed?.Invoke();
        return changed;
    }

    public static ReminderList? List(string id) => Data.Lists.FirstOrDefault(l => l.Id == id);
    public static ReminderList DefaultList => Data.Lists.OrderBy(l => l.Order).First();

    // ───────── opening and toast buttons ─────────

    /// <summary>Opens a window; <paramref name="arg"/> can be a notification address or an .ics / .json file to import.</summary>
    public static void Open(string? arg)
    {
        Reload();
        string? show = null;
        if (arg is not null && arg.StartsWith(AppNotifier.Scheme(Info) + ":", StringComparison.OrdinalIgnoreCase))
        {
            var what = arg[(arg.IndexOf(':') + 1)..].Trim('/');
            var id = what.Contains('/') ? what[(what.IndexOf('/') + 1)..] : "";
            if (what.StartsWith("complete", StringComparison.OrdinalIgnoreCase))
            {
                if (Data.Items.FirstOrDefault(r => r.Id == id) is { } r) { ReminderLogic.Complete(r, DateTime.Now); Save(); }
                return;
            }
            show = id;
            if (Windows.LastOrDefault() is { } open) { open.Reveal(show); open.BringForward(); return; }
        }
        var w = new RemindersWindow();
        Windows.Add(w);
        w.Closed += (_, _) => Windows.Remove(w);
        w.Show();
        w.Activate();
        Reschedule();
        if (show is not null) w.Reveal(show);
        else if (arg is not null && File.Exists(arg)) _ = w.Import(arg);
    }

    // ───────── notifications ─────────

    /// <summary>Hands every coming due reminder to Windows (cleared and rebuilt; the nearest 400).</summary>
    public static void Reschedule()
    {
        Reload();
        var now = DateTime.Now;
        var wanted = !Settings.Notifications ? Enumerable.Empty<(string, DateTime, string)>() :
            Data.Items.Where(r => !r.Completed && r.Due is not null)
                .Select(r => (r, when: r.HasTime ? r.Due!.Value : r.Due!.Value.Date.AddMinutes(Settings.AllDayAlertMinutes)))
                .Where(x => x.when > now).OrderBy(x => x.when).Take(400)
                .Select(x => (x.r.Id, x.when, Xml(x.r))).ToList();
        AppNotifier.Sync(Info, Group, wanted);
    }

    static string Xml(Reminder r)
    {
        var list = List(r.ListId);
        string sub = string.Join(" · ", new[] { list?.Name, string.IsNullOrWhiteSpace(r.Notes) ? null : r.Notes!.Split('\n')[0] }.Where(x => !string.IsNullOrEmpty(x)));
        string scheme = AppNotifier.Scheme(Info);
        return $"<toast scenario=\"reminder\" activationType=\"protocol\" launch=\"{scheme}:show/{r.Id}\">" +
            "<visual><binding template=\"ToastGeneric\">" +
            $"<text>{AppNotifier.X((r.Priority > 0 ? new string('!', (int)r.Priority) + " " : "") + r.Title)}</text>" +
            (sub.Length > 0 ? $"<text>{AppNotifier.X(sub)}</text>" : "") +
            "</binding></visual>" +
            "<actions>" + AppNotifier.SnoozeInput(15, 5, 60, 1440) +
            $"<action activationType=\"protocol\" arguments=\"{scheme}:complete/{r.Id}\" content=\"Mark as completed\"/>" +
            AppNotifier.SnoozeButton + AppNotifier.DismissButton + "</actions></toast>";
    }

    // ───────── changes ─────────

    /// <summary>Ticks a reminder off (or on again). Repeating reminders move to their next date instead.</summary>
    public static bool Toggle(Reminder r)
    {
        bool moved = false;
        if (r.Completed) { r.Completed = false; r.CompletedAt = null; }
        else moved = ReminderLogic.Complete(r, DateTime.Now);
        Save();
        return moved;
    }

    public static void Delete(Reminder r)
    {
        Data.Items.RemoveAll(x => x.Id == r.Id || x.ParentId == r.Id);
        Save();
    }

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
