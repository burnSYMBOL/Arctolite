using System.Text;
using Arctolite;
using Arctolite.Checks;
using Arctolite.Core.Apps.Mail;
using Arctolite.Services;
using Arctolite.UI;
using Arctolite.UI.Apps;
using Arctolite.UI.Apps.Mail;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using MimeKit;
using static M;

/// <summary>On its way out: a change of mind, later, offline, and no crash that loses a message or sends it twice.</summary>
static class Sending
{
    public static int Run(string[] args)
    {
        A = new FakeMail(); A.Put("INBOX", FakeMail.Mail("Anna Bell <anna@example.com>", "Boat trip", "Shall we go?", at: DateTimeOffset.Now.AddHours(-1)), "\\Seen");
        return Drive.Run("mail", args, () => new MailWindow(), Checks, _ => { Setup(Account("acca", A, "Home", "#4F8DFF")); MailStore.Shared.Extra.UndoSeconds = 3; MailStore.Shared.SaveSettings(); }, 1280, 820);
    }
    static int Out(string subject) => A.Sent.Count(s => MimeMessage.Load(new MemoryStream(s.Raw)).Subject == subject); static MailExtra X => MailStore.Shared.Extra;
    static async Task Checks(Drive d)
    {
        await d.Until(() => d.Row("Boat trip") is not null, 10000); await d.Until(() => Mail.BusyCount == 0); var main = d.W;
        async Task<ComposeWindow> New(string subject, string text = "Words") { int n = MailApp.Writing.Count; d.At(main); Mail.Compose(new Draft { To = "anna@example.com", Subject = subject, Text = text }); await d.Until(() => MailApp.Writing.Count > n); var c = M.Writing; d.At(c); await d.Pump(250); return c; }
        async Task Send(ComposeWindow w) { await d.Do(w.Send()); d.At(main); await d.Pump(120); }
        async Task Restart(Action? then = null) { await d.Reopen(() => { MailStore.Forget(); MailService.Instance.Reset(); Outbox.Forget(); then?.Invoke(); }); main = d.W; await d.Until(() => Mail.BusyCount == 0); await d.Pump(300); }

        // a change of mind
        var w = await New("Held", "Dear Anna"); await Send(w); d.Is(MailApp.Writing.Count == 0 && A.Sent.IsEmpty && d.Named("Undo") is not null && d.Sees("Sending in 3 seconds"), "Send holds it for a moment and says so"); d.Is(Drafts.All() is [{ Out: MailOut.Waiting, Text: "Dear Anna" }], "and it's on disk meanwhile"); d.Is(Outbox.Waits is { TotalSeconds: < 4 }, "one timer, for just that moment"); await d.Pic("01-undo");
        await d.Click("Undo"); d.Is(await d.Until(() => MailApp.Writing.Count == 1) && M.Writing.Box.PlainText.StartsWith("Dear Anna"), "Undo opens it again"); d.Is(Outbox.All.Count == 0 && Outbox.Waits is null, "nothing waits any more, and no timer runs"); await d.Pump(3300); d.Is(A.Sent.IsEmpty, "it didn't go");
        w = M.Writing; d.At(w); await Send(w); d.Is(await d.Until(() => Out("Held") == 1, 6000), "sent again it goes by itself after the wait"); d.Is(await d.Until(() => A["Sent"].All.Count == 1 && Drafts.All().Count == 0 && d.Named("Undo") is null), "a copy is in Sent, the one here is gone", $"{A["Sent"].All.Count} in Sent, {string.Join(", ", Drafts.All().Select(x => x.Subject + "|" + x.Out + "|" + x.Why))}; undo {d.Named("Undo")}; toast {d.Toast}");
        await Send(await New("Now please")); await d.Click("Send now"); d.Is(await d.Until(() => Out("Now please") == 1, 1500), "Send now doesn't wait");

        // later
        w = await New("For tomorrow"); await d.Click("Send later, or be reminded"); await d.Pic("02-later-menu"); d.Is(d.Sees("Tomorrow morning") && d.Sees("Choose a day and time"), "times to choose from"); await d.Click("Tomorrow morning"); d.At(main); await d.Pump(300); d.Is(Outbox.All is [{ Later: true, SendAt: { } at }] && at.LocalDateTime == DateTime.Today.AddDays(1).AddHours(8), "it's put on for tomorrow at 8"); d.Is(d.Named("Waiting to go out, 1 waiting") is not null, "and stands in the side bar");
        await d.Click("Waiting to go out, 1 waiting"); await d.Pump(200); await d.Pic("03-outbox"); d.Is(d.Sees("For tomorrow") && d.Sees("Goes out tomorrow"), "the list says when"); d.Touches(); await d.Click("Edit"); d.Is(await d.Until(() => MailApp.Writing.Count == 1), "it can be changed again"); w = M.Writing; d.At(w); await d.Do(w.Send(DateTime.Now.AddHours(5))); d.At(main); d.Is(Outbox.All.Count == 1, "and put off again");
        main.Close(); await d.Pump(300); d.Is(Linger.Hidden && StatusItem.Shown && StatusItem.Items.Any(i => i.Text.Contains("1 waiting to go out")), "closing the window with one waiting: Mail stays in the menu bar"); Linger.Show(); await d.Pump(200); d.Is(main.IsVisible, "and comes back from there");
        // its time passes while Mail isn't running
        await d.Reopen(() => { MailStore.Forget(); MailService.Instance.Reset(); Outbox.Forget(); var x = Drafts.All().Single(); x.SendAt = DateTimeOffset.Now.AddMinutes(-5); Task.Run(() => Drafts.Keep(x)).Wait(); }); main = d.W; d.Is(await d.Until(() => Out("For tomorrow") == 1, 8000), "its time came while Mail was closed: it goes at the next start"); await d.Until(() => Outbox.All.Count == 0);

        // offline
        MailService.OnlineStandIn = false; await Send(await New("From the train")); await d.Pump(600); d.Is(Outbox.All.Count == 1 && Outbox.Waits is null && d.Toast!.Contains("offline"), "offline it waits, without a timer", d.Toast); MailService.OnlineStandIn = null; MailService.Instance.PretendNetwork(); d.Is(await d.Until(() => Out("From the train") == 1, 8000), "the network is back: it goes by itself"); await d.Until(() => Outbox.All.Count == 0);
        // "try again later", then a no
        A.LaterSmtp = true; await Send(await New("Busy server")); await d.Click("Send now"); d.Is(await d.Until(() => Outbox.All is [{ Why: not null, Out: MailOut.Waiting }], 6000), "a server that's busy: it stays and is tried again"); d.Is(Outbox.Waits is { TotalSeconds: > 40 and < 70 }, "a minute later, not at once"); A.LaterSmtp = false; Mail.ShowOutbox(); await d.Pump(300); d.Is(d.Sees("tried again by itself"), "the list says so"); await d.Click("Send now"); d.Is(await d.Until(() => Out("Busy server") == 1, 5000), "Send now tries at once"); await d.Until(() => Outbox.All.Count == 0);
        A.FailSmtp = true; await Send(await New("Refused one")); await d.Click("Send now"); d.Is(await d.Until(() => Outbox.All is [{ Out: MailOut.Refused }], 6000), "a clear no: it's kept and waits for you"); await d.Pump(300); Mail.ShowOutbox(); await d.Pump(300); await d.Pic("04-refused"); d.Is(d.Sees("cats") && d.Named("Try again") is not null, "with the reason and what to do"); A.FailSmtp = false; await d.Click("Delete…"); await d.Pump(200); d.Is(d.Sees("Delete this message?"), "deleting asks"); await d.Click("Delete"); d.Is(await d.Until(() => Outbox.All.Count == 0) && Out("Refused one") == 0, "and it never went");
        // Sent can't take the copy
        A.FailAppend = true; await Send(await New("Copy later")); await d.Click("Send now"); d.Is(await d.Until(() => Out("Copy later") == 1 && Outbox.All is [{ Out: MailOut.Filing }], 6000), "it's out, but Sent refused the copy: only the copy waits"); await Restart(() => A.FailAppend = false); d.Is(await d.Until(() => A["Sent"].All.Count(m => m.M.Subject == "Copy later") == 1 && Outbox.All.Count == 0, 8000) && Out("Copy later") == 1, "after a restart the copy is filed, and nothing is sent twice");

        // a crash in the middle
        Draft Crashed(string subject, string id) { var x = new Draft { AccountId = "acca", To = "anna@example.com", Subject = subject, Text = "x", Out = MailOut.Going, MessageId = id, SendAt = DateTimeOffset.Now.AddMinutes(-1) }; Task.Run(() => Drafts.Keep(x)).Wait(); return x; }
        await Restart(() => { var gone = FakeMail.Mail("me@example.com", "Went before the crash", "x", to: "anna@example.com"); A.Put("Sent", gone, "\\Seen"); Crashed("Went before the crash", gone.MessageId); Crashed("Nobody knows", "unknown@example.com"); }); d.Is(await d.Until(() => Outbox.All is [{ Subject: "Nobody knows", Out: MailOut.Unsure }], 8000), "a crash while sending: what is in Sent counts as sent"); await d.Pump(800); d.Is(Out("Nobody knows") == 0 && Out("Went before the crash") == 0, "the other isn't sent again without asking"); Mail.ShowOutbox(); await d.Pump(300); await d.Pic("05-unsure"); d.Is(d.Sees("may have been sent") && !d.Sees("It didn't go out"), "it doesn't claim to know"); d.Is(d.Named("It was sent") is not null && d.Named("Send it again") is not null, "it asks"); await d.Click("It was sent"); d.Is(await d.Until(() => Outbox.All.Count == 0 && Drafts.All().Count == 0), "and believes the answer");
        A.DropNextSmtpData = true; await Send(await New("Line cut")); await d.Click("Send now"); d.Is(await d.Until(() => Outbox.All is [{ Out: MailOut.Unsure }], 8000) && Out("Line cut") == 1, "the line breaks after the text went: unsure, not again"); MailService.Instance.PretendNetwork(); await d.Pump(1200); d.Is(Out("Line cut") == 1, "a network change doesn't send it again either"); await d.Do(Outbox.Drop(Outbox.All[0]));
        // quitting within the seconds
        await Send(await New("Quit at once")); await Task.Run(() => Outbox.Finish()); d.Is(Out("Quit at once") == 1 && Drafts.All().Count == 0, "quitting sends what was only held for a change of mind"); await Restart(); await d.Pump(500); d.Is(Out("Quit at once") == 1, "once");
        MailService.OnlineStandIn = false; await Send(await New("Quit offline")); Outbox.Finish(); d.Is(Drafts.All() is [{ Subject: "Quit offline" }], "quitting offline keeps it"); MailService.OnlineStandIn = null; await Restart(); d.Is(await d.Until(() => Out("Quit offline") == 1 && Outbox.All.Count == 0, 8000), "and the next start sends it");

        // nobody answers
        w = await New("Any news?"); await d.Click("Send later, or be reminded"); await d.Click("Remind me if nobody answers in 3 days"); await Send(w); await d.Click("Send now"); d.Is(await d.Until(() => X.FollowUps is [{ Subject: "Any news?" }], 6000), "an answer is waited for"); d.Is(await d.Until(() => Notices.Placed.Values.Any(n => n.Title.StartsWith("No answer yet"))), "macOS will remind, even with Mail closed", string.Join(" / ", Notices.Placed.Values.Select(n => n.Title))); await d.Click("Waiting for an answer, 1 waiting"); await d.Pump(200); await d.Pic("06-waiting"); d.Is(d.Sees("Any news?") && d.Sees("Reminds you"), "the list shows it"); await d.Click("Done");
        var ask = A.Sent.Select(s => MimeMessage.Load(new MemoryStream(s.Raw))).Last(m => m.Subject == "Any news?"); var re = FakeMail.Mail("Anna Bell <anna@example.com>", "Re: Any news?", "Yes!"); re.InReplyTo = ask.MessageId; A.Put("INBOX", re); d.Is(await d.Until(() => X.FollowUps.Count == 0, 8000), "an answer ends the waiting");
        // a file forgotten
        w = await New("Plan", "The plan is attached."); var s = w.Send(); await d.Pump(300); d.Is(d.Sees("Is a file missing?"), "speaks of an attachment, has none: it asks"); await d.Pic("07-missing"); await d.Click("Go back"); await d.Do(s); d.Is(MailApp.Writing.Count == 1 && Outbox.All.Count == 0, "and doesn't send"); await d.Do(Drafts.Drop(w.Draft.Id)); d.At(main);
        d.Is(A.Sent.Count == A.Sent.Select(m => MimeMessage.Load(new MemoryStream(m.Raw)).MessageId).Distinct().Count(), "not one message went out twice", $"{A.Sent.Count}"); A.Dispose();
    }
}
