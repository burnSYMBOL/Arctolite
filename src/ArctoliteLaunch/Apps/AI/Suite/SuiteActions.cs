using System.Text;
using System.Windows;
using Arctolite.Core.Apps.AI;
using Arctolite.Core.Apps.Calendar;
using Arctolite.Core.Apps.Notes;
using Arctolite.Core.Apps.Reminders;
using Arctolite.Services;
using Arctolite.UI.Apps.Calendar;
using Arctolite.UI.Apps.Notes;
using Arctolite.UI.Apps.Reminders;

namespace Arctolite.UI.Apps.AI.Suite;

/// <summary>What happened when an action was confirmed.</summary>
/// <param name="Ok">It was saved.</param>
/// <param name="Message">For a toast: "Added “Call mum” to Reminders" or why it couldn't be.</param>
/// <param name="App">The app key it went to ("reminders", "calendar", "notes").</param>
/// <param name="Open">The argument that opens the app on the new item (for a "Show" button), or null.</param>
public sealed record SuiteActionResult(bool Ok, string Message, string? App = null, string? Open = null);

/// <summary>
/// The confirmed side of suite actions. The chat UI shows a <see cref="ToolAction"/> (from a suite tool's card, or one
/// of the "from an answer" builders below) as a button; on tap it shows <see cref="DescribeAsync"/> in a confirm card,
/// and only on Confirm calls <see cref="ExecuteAsync"/>. Nothing changes any data without that.
/// <para>
/// Writing goes through each app's own code in this process (RemindersApp, CalendarApp, Notes' quick-note folder):
/// same files, same format, the app's own Reschedule for notifications, and its Changed event so an open window of
/// that app here redraws. A window in another process (ArctoliteReminders.exe…) reloads the file when it's next
/// activated, as it does for any change made elsewhere.
/// </para>
/// </summary>
public static class SuiteActions
{
    /// <summary>The sentence for the confirm card ("Add the reminder “Call mum” for today at 18:00 to Arctolite Reminders.").</summary>
    public static Task<string> DescribeAsync(ToolAction action) => Task.FromResult(SuiteRequests.Describe(action, DateTime.Now));

    /// <summary>True for the kinds <see cref="ExecuteAsync"/> knows.</summary>
    public static bool CanExecute(ToolAction action) => action.Kind is SuiteActionKinds.ReminderAdd or SuiteActionKinds.CalendarAdd or SuiteActionKinds.NoteAdd
        or AppActionKinds.TimerSet or AppActionKinds.AppOpen or AppActionKinds.MailCompose or AppActionKinds.MessageCompose or AppActionKinds.PhotosOpen;

    /// <summary>Does the action (only after the user confirmed it). Safe to call from any thread; the work runs on the UI thread.</summary>
    public static async Task<SuiteActionResult> ExecuteAsync(ToolAction action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null) return new SuiteActionResult(false, "Arctolite isn't ready.");
        // "Open my note about…": the notes are searched on a worker thread, not the UI thread.
        string? notePath = null;
        if (action.Kind == AppActionKinds.AppOpen && AppRequests.Payload<OpenPayload>(action) is { App: "notes", Item: { Length: > 0 } q })
            notePath = await Task.Run(() => FindNote(q));
        return await dispatcher.InvokeAsync(() =>
        {
            try
            {
                return action.Kind switch
                {
                    SuiteActionKinds.ReminderAdd when SuiteRequests.Payload<ReminderPayload>(action) is { } r => AddReminder(r),
                    SuiteActionKinds.CalendarAdd when SuiteRequests.Payload<EventPayload>(action) is { } e => AddEvent(e),
                    SuiteActionKinds.NoteAdd when SuiteRequests.Payload<NotePayload>(action) is { } n => AddNote(n),
                    AppActionKinds.TimerSet when AppRequests.Payload<TimerPayload>(action) is { } t => StartTimer(t),
                    AppActionKinds.AppOpen when AppRequests.Payload<OpenPayload>(action) is { } o => OpenApp(o, notePath),
                    AppActionKinds.MailCompose when AppRequests.Payload<MailPayload>(action) is { } m => ComposeMail(m),
                    AppActionKinds.MessageCompose when AppRequests.Payload<MessagePayload>(action) is { } msg => DraftMessage(msg),
                    AppActionKinds.PhotosOpen when AppRequests.Payload<PhotosPayload>(action) is { } ph => OpenPhoto(ph),
                    _ => new SuiteActionResult(false, "Arctolite AI doesn't know how to do that."),
                };
            }
            catch (Exception ex)
            {
                Log.Warn("Suite action " + action.Kind + ": " + ex);
                return new SuiteActionResult(false, "That couldn't be saved: " + ex.Message);
            }
        });
    }

    /// <summary>Opens the app on what was just added (the "Show" button after a successful action).</summary>
    public static void Show(SuiteActionResult result)
    {
        if (result.App is { } app) SuiteLink.OpenApp(app, result.Open);
    }

    // ───────── from an answer (buttons under an answer) ─────────

    /// <summary>"Save answer to Notes": question as heading, the answer, its sources as links.</summary>
    public static ToolAction SaveAnswerToNotes(string question, string answerMarkdown, IReadOnlyList<AISource>? sources = null) =>
        SuiteRequests.NoteFromAnswer(question, answerMarkdown, sources);

    /// <summary>"Make a reminder from this answer": titled after the question, due on the first date the answer names.</summary>
    public static ToolAction ReminderFromAnswer(string question, string answerMarkdown) =>
        SuiteRequests.ReminderFromAnswer(question, answerMarkdown, DateTime.Now);

    /// <summary>"Add to calendar": the first date/time the answer names (today, all day, when none — the confirm card says which).</summary>
    public static ToolAction EventFromAnswer(string question, string answerMarkdown) =>
        SuiteRequests.EventFromAnswer(question, answerMarkdown, DateTime.Now);

    // ───────── writing, the way each app does ─────────

    static SuiteActionResult AddReminder(ReminderPayload p)
    {
        RemindersApp.Reload(); // pick up what the other process saved, so it isn't overwritten
        var data = RemindersApp.Data;
        var list = (p.List is { Length: > 0 } name ? data.Lists.FirstOrDefault(l => string.Equals(l.Name, name, StringComparison.CurrentCultureIgnoreCase)) : null) ?? RemindersApp.DefaultList;
        var r = new Reminder
        {
            ListId = list.Id, Title = p.Title.Trim(), Notes = string.IsNullOrWhiteSpace(p.Notes) ? null : p.Notes, Due = p.Due, HasTime = p.HasTime && p.Due is not null,
            RRule = string.IsNullOrWhiteSpace(p.RRule) ? null : p.RRule, Priority = p.Priority, Flagged = p.Flagged, Order = RemindersApp.NextOrder(list.Id),
        };
        if (r.Title.Length == 0) return new SuiteActionResult(false, "The reminder has no title.");
        data.Items.Add(r);
        RemindersApp.Save(); // writes reminders.json, schedules its notification, tells open windows
        var when = r.Due is not null ? " · " + ReminderLogic.DueText(r, DateTime.Now) : "";
        return new SuiteActionResult(true, $"Added “{r.Title}” to {list.Name}{when}", "reminders", AppNotifier.Scheme(RemindersApp.Info) + ":show/" + r.Id);
    }

    static SuiteActionResult AddEvent(EventPayload p)
    {
        CalendarApp.Reload();
        var cal = (p.Calendar is { Length: > 0 } name ? CalendarApp.LocalCalendars.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.CurrentCultureIgnoreCase)) : null) ?? CalendarApp.DefaultCalendar;
        var s = CalendarApp.Settings;
        // Wall-clock times in the event's own time zone, as Calendar's editor saves them: a DateTime of kind Local
        // would be saved with today's UTC offset and move when the PC's time zone changes.
        p = p with { Start = DateTime.SpecifyKind(p.Start, DateTimeKind.Unspecified), End = DateTime.SpecifyKind(p.End, DateTimeKind.Unspecified) };
        var e = new CalEvent
        {
            CalendarId = cal.Id, Title = p.Title.Trim(), Location = string.IsNullOrWhiteSpace(p.Location) ? null : p.Location, Notes = string.IsNullOrWhiteSpace(p.Notes) ? null : p.Notes,
            AllDay = p.AllDay, Start = p.AllDay ? p.Start.Date : p.Start, End = p.AllDay ? (p.End.Date > p.Start.Date ? p.End.Date : p.Start.Date.AddDays(1)) : (p.End > p.Start ? p.End : p.Start.AddHours(1)),
            TimeZone = p.AllDay ? null : TimeZoneMap.Key(TimeZoneInfo.Local), RRule = string.IsNullOrWhiteSpace(p.RRule) ? null : p.RRule,
            Alerts = new List<int>(p.AllDay ? s.DefaultAllDayAlerts : s.DefaultAlerts),
        };
        if (e.Title.Length == 0) e.Title = "New Event";
        CalendarApp.SaveEvent(e, null, EditScope.AllEvents); // the same call as the app's "New Event": saves, schedules alerts, redraws
        var at = e.AllDay ? e.Start.ToString("ddd d MMM") : e.Start.ToString("ddd d MMM") + " " + TimeKit.Time(e.Start);
        return new SuiteActionResult(true, $"Added “{e.Title}” to {cal.Name} · {at}", "calendar",
            $"{AppNotifier.Scheme(CalendarApp.Info)}:event/{Uri.EscapeDataString(e.Uid)}?t={e.Start:yyyyMMddHHmm}");
    }

    static SuiteActionResult AddNote(NotePayload p)
    {
        var text = p.Text.Replace("\r\n", "\n").Trim() + "\n";
        if (text.Trim().Length == 0) return new SuiteActionResult(false, "The note is empty.");
        var path = NotesStore.NewNotePath();
        // Notes writes quick notes as UTF-8 without a BOM, Windows line endings (its defaults for a new tab).
        var bytes = TextCodec.Encode(text, "UTF-8", LineEnding.CrLf);
        var tmp = path + ".arctolite-tmp";
        File.WriteAllBytes(tmp, bytes);
        File.Move(tmp, path);
        foreach (var w in NotesApp.Windows.ToList()) w.RefreshNotesList();
        var title = p.Title is { Length: > 0 } t ? t : SuiteData.NoteTitle(text);
        return new SuiteActionResult(true, $"Saved “{title}” in Notes", "notes", path);
    }

    // ───────── 3.5: more apps ─────────

    static SuiteActionResult StartTimer(TimerPayload p)
    {
        if (p.Seconds is < 1 or > 86400) return new SuiteActionResult(false, "That timer is too long.");
        Arctolite.UI.Apps.Clock.ClockApp.Reload();
        var t = new Arctolite.Core.Apps.Clock.CountdownTimer { Label = (p.Label ?? "").Trim(), DurationSeconds = p.Seconds };
        t.Start(DateTime.UtcNow);
        Arctolite.UI.Apps.Clock.ClockApp.Data.Timers.Add(t);
        Arctolite.UI.Apps.Clock.ClockApp.Save();
        Arctolite.UI.Apps.Clock.ClockApp.RescheduleAll(); // its notification when it ends, even with Clock closed
        var info = Arctolite.UI.Apps.Clock.ClockApp.Info;
        return new SuiteActionResult(true, $"Timer started: {AppRequests.DurationText(p.Seconds)}{(t.Label.Length > 0 ? " · " + t.Label : "")}", "clock", AppNotifier.Scheme(info) + ":timer");
    }

    /// <summary>The note whose title (else text) mentions <paramref name="q"/>. Reads files: call it off the UI thread.</summary>
    static string? FindNote(string q)
    {
        var all = NotesStore.AllNotes();
        return all.FirstOrDefault(n => NotesStore.NoteTitle(n).Contains(q, StringComparison.CurrentCultureIgnoreCase))
            ?? all.Take(500).FirstOrDefault(n => { try { return new FileInfo(n).Length < 2_000_000 && File.ReadAllText(n).Contains(q, StringComparison.CurrentCultureIgnoreCase); } catch { return false; } });
    }

    static SuiteActionResult OpenApp(OpenPayload p, string? notePath)
    {
        if (!AppRequests.AppNames.Values.Contains(p.App)) return new SuiteActionResult(false, "That isn't an Arctolite app.");
        string? arg = null;
        if (p.App == "notes" && p.Item is { Length: > 0 } q)
        {
            arg = notePath;
            if (arg is null) { SuiteLink.OpenApp("notes", null); return new SuiteActionResult(true, $"No note about “{q}”: opened Notes."); }
        }
        else if (p.App == "browser" && p.Item is { } u && Uri.TryCreate(u.Contains("://") ? u : "https://" + u, UriKind.Absolute, out var url) && url.Scheme is "http" or "https" && url.Host.Contains('.')) arg = url.AbsoluteUri;
        SuiteLink.OpenApp(p.App, arg);
        return new SuiteActionResult(true, "Opened " + AppRequests.AppTitle(p.App));
    }

    static SuiteActionResult ComposeMail(MailPayload p)
    {
        var q = new List<string>();
        if (p.Subject is { Length: > 0 } s) q.Add("subject=" + Uri.EscapeDataString(s));
        if (p.Body is { Length: > 0 } b) q.Add("body=" + Uri.EscapeDataString(b));
        var to = p.To is { Length: > 0 } t && t.Contains('@') ? Uri.EscapeDataString(t) : "";
        var w = Arctolite.UI.Apps.Mail.ComposeWindow.OpenMailto("mailto:" + to + (q.Count > 0 ? "?" + string.Join("&", q) : ""), null);
        if (w is null) return new SuiteActionResult(false, "Add an e-mail account in Arctolite Mail first.");
        if (p.Attachment is { Length: > 0 } f && File.Exists(f)) w.AddFile(f);
        var who = p.To is { Length: > 0 } name && !name.Contains('@') ? $" (add {name}'s address)" : "";
        return new SuiteActionResult(true, "New e-mail ready in Mail" + who);
    }

    static SuiteActionResult DraftMessage(MessagePayload p)
    {
        try { Clipboard.SetText(p.Text); }
        catch (Exception ex) { return new SuiteActionResult(false, "The clipboard is busy: " + ex.Message); }
        SuiteLink.OpenApp("messages", null);
        return new SuiteActionResult(true, $"Message copied: open the conversation{(p.To is { Length: > 0 } to ? " with " + to : "")} and paste it (Ctrl+V)");
    }

    static SuiteActionResult OpenPhoto(PhotosPayload p)
    {
        if (!File.Exists(p.Path)) return new SuiteActionResult(false, "That photo isn't there any more.");
        SuiteLink.OpenApp("photos", p.Path);
        return new SuiteActionResult(true, "Opened in Photos");
    }
}
