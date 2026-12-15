using System.Windows.Media.Imaging;
using Arctolite.Services;
using Arctolite.UI.Apps.AI.Suite;

namespace Arctolite.UI.Apps;

/// <summary>One place "Send to" can send to.</summary>
/// <param name="Key">Stable key (<see cref="SendTargets"/> for the built-in ones).</param>
/// <param name="Name">"New note", "Ask Arctolite AI"…</param>
/// <param name="Glyph">Its icon (Segoe Fluent / MDL2).</param>
/// <param name="Accepts">Whether it takes an item from an app (its key).</param>
/// <param name="Send">Does it (UI thread). The host window shows sheets and toasts.</param>
public sealed record SendToTarget(string Key, string Name, string Glyph, Func<SendItem, string, bool> Accepts, Func<SendItem, IAppContext, AppWindow, Task> Send);

/// <summary>
/// "Send to" any Arctolite app: an app's selected text, picture, file or link → Notes (new note or add to one),
/// Reminders, Arctolite AI, Translate, Mail (a new draft with the file attached) or Messages (a draft). The targets are
/// a list other code can add to (<see cref="Register"/>); apps get the button by registering a context
/// (<see cref="AppWindow.RegisterContext"/>). Nothing is sent anywhere: every target is an app on this PC, and mail and
/// messages are only drafted.
/// </summary>
public static class SendTo
{
    static readonly List<SendToTarget> _targets = new()
    {
        new(SendTargets.NewNote, "New note", "", (i, app) => SendToLogic.Accepts(SendTargets.NewNote, i, app), NewNote),
        new(SendTargets.AppendNote, "Add to a note…", "", (i, app) => SendToLogic.Accepts(SendTargets.AppendNote, i, app), AppendNote),
        new(SendTargets.Reminder, "New reminder", "", (i, app) => SendToLogic.Accepts(SendTargets.Reminder, i, app), Reminder),
        new(SendTargets.AskAI, "Ask Arctolite AI", Glyph.Smart, (i, app) => SendToLogic.Accepts(SendTargets.AskAI, i, app), (_, ctx, host) => { QuickAskBar.AskAbout(ctx, host.App.Name); return Task.CompletedTask; }),
        new(SendTargets.Translate, "Translate", "", (i, app) => SendToLogic.Accepts(SendTargets.Translate, i, app), Translate),
        new(SendTargets.Mail, "New e-mail", "", (i, app) => SendToLogic.Accepts(SendTargets.Mail, i, app), Mail),
        new(SendTargets.Message, "Message (draft)", "", (i, app) => SendToLogic.Accepts(SendTargets.Message, i, app), Message),
    };

    public static IReadOnlyList<SendToTarget> Targets { get { lock (_targets) return _targets.ToList(); } }

    /// <summary>Adds a target (one with the same key is replaced).</summary>
    public static void Register(SendToTarget target)
    {
        lock (_targets) { _targets.RemoveAll(t => t.Key == target.Key); _targets.Add(target); }
    }

    /// <summary>The sheet: what's being sent, then a big button per target that takes it.</summary>
    public static async Task ShowAsync(AppWindow host, IAppContext? ctx)
    {
        if (ctx is null || !AppContextInfo.HasContent(ctx)) { host.Toast("There's nothing to send here yet."); return; }
        var item = await ItemFor(ctx, host.App.Name);
        if (item is null || item.IsEmpty) { host.Toast("There's nothing to send here yet."); return; }
        var targets = Targets.Where(t => { try { return Arctolite.Core.Settings.AIGate.SendTargetAllowed(t.Key) && t.Accepts(item, host.App.Key); } catch { return false; } }).ToList();
        if (targets.Count == 0) { host.Toast("Nothing here can take that."); return; }
        var what = item.Description.Length > 0 ? item.Description : item.HasText ? "the selected text" : item.Url ?? Path.GetFileName(item.File ?? "");
        int pick = await host.SheetLayer.PickCompact("Send to", targets.Select(t => (t.Glyph, t.Name)).ToList(), Cut(what, 90));
        if (pick < 0 || pick >= targets.Count) return;
        try { await targets[pick].Send(item, ctx, host); }
        catch (Exception ex) { Log.Warn("Send to " + targets[pick].Key + ": " + ex); host.Toast("That couldn't be sent: " + ex.Message); }
    }

    /// <summary>The item for a context: a picture that isn't a file is saved as a PNG first (in Arctolite AI's hand-off folder).</summary>
    static async Task<SendItem?> ItemFor(IAppContext c, string appName)
    {
        string? file = c.CurrentFile is { } f && File.Exists(f) ? f : null;
        if (file is null && c.CurrentImage is { } bmp)
        {
            byte[]? png = null;
            try
            {
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(bmp));
                using var ms = new MemoryStream();
                enc.Save(ms);
                png = ms.ToArray();
            }
            catch (Exception ex) { Log.Info("Send to picture: " + ex.Message); }
            if (png is not null)
                file = await Task.Run(() =>
                {
                    Directory.CreateDirectory(SuiteLink.HandoffDir);
                    var p = Path.Combine(SuiteLink.HandoffDir, $"Picture {DateTime.Now:yyyy-MM-dd HHmmss}.png");
                    File.WriteAllBytes(p, png);
                    return p;
                });
        }
        var text = c.SelectedText is { } t && t.Length > 200_000 ? t[..200_000] : c.SelectedText;
        return new SendItem(text, file, c.CurrentUrl?.AbsoluteUri, c.Description ?? "", appName);
    }

    static string Cut(string s, int max) => s.Length <= max ? s : s[..max] + "…";

    static void Report(AppWindow host, SuiteActionResult r)
    {
        if (r.Ok && r.App is not null) host.Toast(r.Message, "Show", () => SuiteActions.Show(r));
        else host.Toast(r.Message);
    }

    static async Task NewNote(SendItem i, IAppContext _, AppWindow host) =>
        Report(host, await SuiteActions.ExecuteAsync(SuiteRequests.Note(new NotePayload(SendToLogic.NoteText(i), SendToLogic.NoteTitle(i)))));

    static async Task AppendNote(SendItem i, IAppContext _, AppWindow host)
    {
        var notes = await Task.Run(() => Arctolite.UI.Apps.Notes.NotesStore.AllNotes().Take(8).Select(p => (Path: p, Title: Arctolite.UI.Apps.Notes.NotesStore.NoteTitle(p))).ToList());
        if (notes.Count == 0) { await NewNote(i, _, host); return; }
        int pick = await host.SheetLayer.Pick("Add to which note?", notes.Select(n => ("", n.Title)).ToList(), "Your most recent notes");
        if (pick < 0 || pick >= notes.Count) return;
        var path = notes[pick].Path;
        var text = SendToLogic.NoteText(i);
        await Task.Run(() =>
        {
            // Notes saves quick notes as UTF-8 without a BOM and Windows line endings.
            var add = "\r\n\r\n" + text.Replace("\r\n", "\n").Replace("\n", "\r\n") + "\r\n";
            File.AppendAllText(path, add, new System.Text.UTF8Encoding(false));
        });
        foreach (var w in Arctolite.UI.Apps.Notes.NotesApp.Windows.ToList()) w.RefreshNotesList();
        host.Toast($"Added to “{notes[pick].Title}”", "Show", () => SuiteLink.OpenApp("notes", path));
    }

    static async Task Reminder(SendItem i, IAppContext _, AppWindow host)
    {
        var title = await host.SheetLayer.Prompt("New reminder", "Title", SendToLogic.ReminderTitle(i), "Add");
        if (string.IsNullOrWhiteSpace(title)) return;
        Report(host, await SuiteActions.ExecuteAsync(SuiteRequests.Reminder(new ReminderPayload(title.Trim(), Notes: SendToLogic.ReminderNotes(i)))));
    }

    static Task Translate(SendItem i, IAppContext _, AppWindow host)
    {
        if (SendToLogic.TranslateArgument(i) is { } arg) SuiteLink.OpenApp("translate", arg);
        return Task.CompletedTask;
    }

    static async Task Mail(SendItem i, IAppContext _, AppWindow host)
    {
        var (subject, body, attachment) = SendToLogic.Mail(i);
        Report(host, await SuiteActions.ExecuteAsync(AppRequests.Mail(new MailPayload(null, subject, body, attachment))));
    }

    static async Task Message(SendItem i, IAppContext _, AppWindow host) =>
        Report(host, await SuiteActions.ExecuteAsync(AppRequests.Message(new MessagePayload(null, SendToLogic.Message(i)))));
}
