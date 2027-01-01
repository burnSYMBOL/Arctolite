using System.Globalization;
using System.Text.Json;
using Arctolite.Core.Apps.Calendar;
using Arctolite.Core.Apps.Reminders;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Calendar;

/// <summary>
/// Reminders with a date, read from Arctolite Reminders' own file (never written here): each on the day it is due. Ticking
/// one off leaves a note that Reminders carries out (<see cref="ReminderTicks"/>); until then it is shown as done here.
/// </summary>
public static partial class CalendarApp
{
    public const string TaskCalendar = "reminders:";
    static readonly CalendarInfo TaskInfo = new() { Id = TaskCalendar, Name = "Reminders", Color = "#FF9500", Kind = CalendarKind.Layer };
    static RemindersData? _tasks; static IDisposable? _taskWatch, _noteWatch; static bool _tasksReading, _tasksAgain; static DateTime _tasksStamp;
    /// <summary>There are reminders on this Mac to show.</summary>
    public static bool TasksThere => File.Exists(ReminderTicks.DataFile);
    internal static bool TasksWatched => _taskWatch is not null;

    static void StartTasks()
    {
        if (!Settings.Reminders) { StopTasks(); return; } _taskWatch ??= ReminderTicks.WatchData(() => _ = ReadTasks()); _noteWatch ??= _taskWatch is null ? null : ReminderTicks.WatchNotes(() => _ = ReadTasks(true)); _ = ReadTasks();
    }
    static void StopTasks() { _taskWatch?.Dispose(); _noteWatch?.Dispose(); _taskWatch = _noteWatch = null; }
    static void ForgetTasks() { StopTasks(); _tasks = null; _tasksStamp = default; }
    public static void ShowTasks(bool on) { Settings.Reminders = on; SaveSettings(); if (on) StartTasks(); else ForgetTasks(); NotifyChanged(); }
    /// <summary>The window came to the front: Reminders may have been used for the first time meanwhile.</summary>
    internal static void LookForTasks() { if (Settings.Reminders && _taskWatch is null && TasksThere) StartTasks(); }

    internal static async Task ReadTasks(bool again = false)
    {
        if (_tasksReading) { _tasksAgain = true; return; } _tasksReading = true;
        try
        {
            do
            {
                _tasksAgain = false; var file = ReminderTicks.DataFile; if (!File.Exists(file)) { _tasks = null; break; } var stamp = File.GetLastWriteTimeUtc(file); if (!again && _tasks is not null && stamp == _tasksStamp) break;
                // (Off this thread; a file that can't be read just now leaves what was there. What was ticked but not carried out yet counts as done.)
                var got = await Task.Run(() => { var d = JsonSerializer.Deserialize<RemindersData>(File.ReadAllText(file), AppHost.Json); if (d is not null) foreach (var t in ReminderTicks.Waiting()) if (d.Items.FirstOrDefault(r => r.Id == t.Id) is { } r) ReminderTicks.Apply(r, t); return d; });
                if (!Settings.Reminders) return; if (got is not null) { _tasks = got; _tasksStamp = stamp; }
            } while (_tasksAgain);
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException or NotSupportedException) { Log.Warn("Reminders' file: " + e.Message); }
        finally { _tasksReading = false; }
        Changed?.Invoke();
    }

    static IEnumerable<Occurrence> TaskOccurrences(DateTime from, DateTime to)
    {
        if (!Settings.Reminders || _tasks is not { } all) yield break; var colors = all.Lists.ToDictionary(l => l.Id, l => l.Color);
        foreach (var r in all.Items) if (r.Due is { } due && due < to && due >= from.Date && r.Title.Length > 0 && (r.HasTime ? due >= from : true))
        {
            var start = r.HasTime ? due : due.Date; var end = r.HasTime ? due : start.AddDays(1);
            yield return new Occurrence(new CalEvent { Uid = "reminder:" + r.Id, CalendarId = TaskCalendar, Title = (r.Completed ? "✓ " : "○ ") + r.Title, Notes = r.Notes, Url = r.Url, AllDay = !r.HasTime, Start = start, End = end, Color = colors.GetValueOrDefault(r.ListId) ?? TaskInfo.Color, ModifiedUtc = DateTime.UtcNow }, start, end, start);
        }
    }
    public static Reminder? TaskOf(Occurrence o) => o.Event.CalendarId == TaskCalendar ? _tasks?.Items.FirstOrDefault(r => "reminder:" + r.Id == o.Event.Uid) : null;
    public static string TaskColor(Reminder r) => _tasks?.Lists.FirstOrDefault(l => l.Id == r.ListId)?.Color ?? TaskInfo.Color;
    public static string? TaskList(Reminder r) => _tasks?.Lists.FirstOrDefault(l => l.Id == r.ListId)?.Name;

    /// <summary>Ticks one off, or takes that back. Returns what takes this step back; throws an IOException when the note can't be left.</summary>
    public static Action Tick(Reminder r)
    {
        bool done = !r.Completed; var due = r.Due; var note = ReminderTicks.Leave(r.Id, done, due); ReminderTicks.Apply(r, new("", r.Id, done, due, DateTime.Now)); NotifyChanged();
        return () => { if (!ReminderTicks.Forget(note)) ReminderTicks.Leave(r.Id, !done, due); _ = ReadTasks(true); };
    }
    /// <summary>For the checks: Reminders "runs".</summary>
    internal static Func<bool>? RemindersRuns { get; set; }
    public static bool RemindersRunning => RemindersRuns?.Invoke() ?? !Mac.Quiet && !MacApp.Headless && Mac.Pool(() => Mac.Send(Mac.Send(Mac.C("NSRunningApplication"), Mac.S("runningApplicationsWithBundleIdentifier:"), Mac.Str(ArctoliteApps.Get("reminders").BundleId)), Mac.S("count")) > 0);
}

public sealed partial class CalendarWindow
{
    void TickTask(Reminder r)
    {
        try
        {
            bool done = !r.Completed; var back = CalendarApp.Tick(r); bool moved = done && !r.Completed;
            Toast((moved ? "Done. Next: " + ReminderLogic.DueText(r, DateTime.Now, TimeKit.Use24h) : done ? "Ticked off" : "Not done yet") + (CalendarApp.RemindersRunning ? "" : " (Reminders takes it over when it's next open)"), "Undo", () => { try { back(); } catch (IOException e) { Toast("It couldn't be taken back: " + e.Message); } });
        }
        catch (IOException e) { Toast("It couldn't be ticked off: " + e.Message); }
    }

    GlassButton TaskTick(Reminder r)
    {
        var ring = Ui.Icon(r.Completed ? "sf:checkmark.circle.fill" : "sf:circle", 20, TimeKit.Brush(CalendarApp.TaskColor(r))); var b = TimeKit.Pressable(ring, () => TickTask(r), (r.Completed ? "Not done yet: " : "Tick off ") + r.Title); b.Width = b.Height = 40; b.MinWidth = 40; b.CornerRadius = new CornerRadius(20); b.VerticalAlignment = VerticalAlignment.Center; return b;
    }

    async Task ShowTask(Reminder r)
    {
        var what = await Sheets.Show<string?>(done =>
        {
            var s = new StackPanel(); s.Children.Add(Ui.Text(r.Title, 24, Skin.Text, FontWeights.Bold, wrap: true)); var when = Ui.Text((r.Completed ? "Done · " : r.IsOverdue(DateTime.Now) ? "Overdue · " : "") + ReminderLogic.DueText(r, DateTime.Now, TimeKit.Use24h), 16, r.IsOverdue(DateTime.Now) ? TimeKit.Red : Skin.Text); when.Margin = new Thickness(0, 10, 0, 0); s.Children.Add(when);
            if (!string.IsNullOrEmpty(r.RRule)) s.Children.Add(Ui.Text(RepeatPicker.Describe(r.RRule, r.Due ?? DateTime.Today) + (r.FromDone == true ? ", from when it's done" : ""), 15, Skin.SubText, wrap: true));
            var rows = new List<UIElement> { TimeKit.Row("List", Ui.Text(CalendarApp.TaskList(r) ?? "", 15, Skin.SubText)) }; if (!string.IsNullOrWhiteSpace(r.Url)) rows.Add(TimeKit.Row("URL", Ui.Text(r.Url!, 15, P.AccentInk), () => OpenUrl(r.Url!))); var g = TimeKit.Group(rows.ToArray()); g.Margin = new Thickness(0, 16, 0, 0); s.Children.Add(g);
            if (!string.IsNullOrWhiteSpace(r.Notes)) s.Children.Add(TimeKit.Scroll(Ui.Text(r.Notes!, 15, wrap: true), 200));
            var from = Ui.Text("From Arctolite Reminders. Its date and words are changed there.", 13, Skin.SubText, wrap: true); from.Margin = new Thickness(0, 12, 0, 0); s.Children.Add(from);
            var open = new GlassButton("sf:checklist", "Open in Reminders"); open.Click += () => done("open"); var close = new GlassButton(null, "Close"); close.Click += () => done(null); var tick = new GlassButton(Glyph.Check, r.Completed ? "Not done yet" : "Tick off", accent: true); tick.Click += () => done("tick"); s.Children.Add(SheetHost.Buttons(open, close, tick)); return TimeKit.Sheet(s);
        }, 500);
        if (what == "tick") TickTask(r); else if (what == "open") ArctoliteApps.Open("reminders");
    }
}
