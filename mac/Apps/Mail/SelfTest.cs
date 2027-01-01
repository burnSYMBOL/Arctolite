using System.Text;
using Arctolite.Core.Apps.Mail;
using Arctolite.Services;
using Arctolite.UI;
using Arctolite.UI.Apps.Mail;
using Arctolite.UI.Apps.Notes;
using MimeKit;

namespace Arctolite;

/// <summary>Run once with the packaged program: what trimming could have broken (settings, caches, MIME, signing in, the web library). Goes nowhere near a mail server.</summary>
static class SelfTest
{
    public static int Run(string folder)
    {
        Storage.AppsRoot = folder; int bad = 0; void Is(bool ok, string what) { if (!ok) { bad++; Console.WriteLine("  WRONG: " + what); } }
        try
        {
            var set = new MailSettings { Accounts = { new MailAccount { Id = "a", Email = "me@example.com", ImapHost = "imap.example.com" } }, SwipeLeft = SwipeAction.Trash }; AppHost.Save(MailApp.Info, set); Is(AppHost.Load<MailSettings>(MailApp.Info) is { SwipeLeft: SwipeAction.Trash, Accounts: [{ Email: "me@example.com" }] }, "settings");
            var store = MailStore.Shared; store.SaveCache("a", "INBOX", new FolderCache { UidValidity = 4, Headers = { new MailHeader { Uid = 7, Subject = "Hi ✓", AccountId = "a", Folder = "INBOX" } } }); MailStore.Forget(); Is(MailStore.Shared.Headers("a", "INBOX") is [{ Uid: 7, Subject: "Hi ✓" }], "header cache");
            Keychain.StandIn = new Dictionary<string, byte[]>(); MailSecrets.Save("a", new MailSecret { Password = "pw✓" }); Is(MailSecrets.Load("a").Password == "pw✓", "secrets"); Is(Keychain.Ready, "Keychain calls");
            var d = new Draft { AccountId = "a", To = "Anna <anna@example.com>", Subject = "Grüße 👋" }; d.Body = new RichText("Hello bold\n• one", [new(6, Ink.None), new(4, Ink.Bold), new(6, Ink.None)]); Drafts.Keep(d).Wait(); Is(Drafts.All() is [{ Subject: "Grüße 👋", Runs.Count: 3 }], "drafts");
            var m = Drafts.Build(d, set.Accounts[0]); using (var s = new MemoryStream()) { m.WriteTo(s); s.Position = 0; var back = MimeMessage.Load(s); var p = MailBody.Take(back); Is(back.Subject == "Grüße 👋" && p.Html!.Contains("<b>bold</b>") && p.Html.Contains("<li>one</li>") && p.Text.Contains("Hello bold"), "a message there and back"); Is(MailBody.Make(p, null).Body.Contains("bold"), "cleaning"); }
            store = MailStore.Shared; store.Extra.Rules.Add(new MailRule { Name = "R", MoveTo = "Old", Conditions = { new() { Part = MailRulePart.Subject, Text = "sale" } } }); store.Extra.Snoozed.Add(new Snooze { Key = "k", Until = new DateTime(2030, 1, 2) }); store.Extra.FollowUps.Add(new FollowUp { Subject = "f" }); store.Extra.Templates.Add(new MailTemplate { Name = "T", Runs = { new DraftRun { Length = 2, Color = 3, Size = 1 } } }); store.Extra.Searches.Add(new SavedSearch { Query = "q" }); store.Extra.Answers["e/1"] = "accepted"; store.SaveSettings(); MailStore.Forget();
            Is(MailStore.Shared.Extra is { Rules: [{ MoveTo: "Old", Conditions: [{ Part: MailRulePart.Subject, Text: "sale" }] }], Snoozed: [{ Until.Year: 2030 }], FollowUps.Count: 1, Templates: [{ Runs: [{ Color: 3, Size: 1 }] }], Searches: [{ Query: "q" }], Answers.Count: 1 }, "rules, put off, templates");
            var o = new Draft { AccountId = "a", To = "b@example.com", Subject = "Later", Out = MailOut.Waiting, Later = true, SendAt = DateTimeOffset.Now.AddDays(1), MessageId = "x@example.com", QuoteHtml = "<p>old</p>", QuoteHead = "On a day:", QuoteText = "old" }; Drafts.Keep(o).Wait(); Is(Drafts.All().Any(x => x is { Out: MailOut.Waiting, Later: true, SendAt: not null, MessageId: "x@example.com" }), "messages for later"); Is(Drafts.Build(o, set.Accounts[0]) is { MessageId: "x@example.com" } q && q.HtmlBody.Contains("<p>old</p>"), "the original goes along");
            store = MailStore.Shared; var moving = store.Headers("a", "INBOX")[0]; store.Steps.Flag([moving], MailKit.MessageFlags.Flagged, true).Wait(); store.Steps.Move([moving], "Old").Wait(); MailStore.Forget(); Is(MailStore.Shared.Steps.All is [{ Kind: MailStepKind.Flag, Uid: 7, Validity: 4, On: true }, { Kind: MailStepKind.Move, To: "Old", Header.Subject: "Hi ✓" }] && MailStore.Shared.Headers("a", "INBOX").Count == 0 && MailStore.Shared.Headers("a", "Old") is [{ Flagged: true }], "changes made offline");
            var on = new Draft { AccountId = "a", To = "Ben <ben@example.com>", MessageId = "r@example.com" }; on.Original = Drafts.Take(on.Id, "original.eml", s => m.WriteToAsync(s)).Result; Is(Drafts.Build(on, set.Accounts[0]) is { Subject: "Grüße 👋", ResentMessageId: "r@example.com" } r0 && r0.ResentTo.Mailboxes.Single().Address == "ben@example.com", "redirect");
            var inv = Invites.Read("BEGIN:VCALENDAR\r\nMETHOD:REQUEST\r\nBEGIN:VEVENT\r\nUID:u\r\nDTSTART:20300101T100000Z\r\nDTEND:20300101T110000Z\r\nSUMMARY:Walk\r\nORGANIZER:mailto:b@example.com\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n"); Is(inv is { Method: "REQUEST", Event.Title: "Walk" } && Arctolite.Core.Apps.Calendar.IcsWriter.Reply(inv.Event, "me@example.com", null, "accepted").Contains("PARTSTAT=ACCEPTED"), "invitations"); Is(AtLogin.On || !AtLogin.On, "open at login");
            using (var rsa = System.Security.Cryptography.SHA256.Create()) Is(new MailKit.Security.SaslMechanismOAuth2("u", "t").MechanismName == "XOAUTH2" && new MailKit.Security.SaslMechanismScramSha256("u", "p").MechanismName == "SCRAM-SHA-256", "ways to sign in"); Is(MailService.Online || !MailService.Online, "network state"); _ = MailService.SavingPower;
            foreach (var (cs, bytes, want) in new (string, byte[], string)[] { ("windows-1252", [0x80], "€"), ("iso-8859-15", [0xA4], "€"), ("koi8-r", [0xC1], "а"), ("gb18030", [0xC4, 0xE3], "你"), ("big5", [0xA7, 0x41], "你"), ("euc-kr", [0xB0, 0xA1], "가"), ("shift_jis", [0x82, 0xA0], "あ") }) { using var s = new MemoryStream([.. Encoding.ASCII.GetBytes($"Subject: x\r\nContent-Type: text/plain; charset={cs}\r\nContent-Transfer-Encoding: 8bit\r\n\r\n"), .. bytes]); var got = MailBody.Take(MimeMessage.Load(s)).Text.Trim(); Is(got == want, $"letters in {cs} ({string.Join(" ", got.Select(c => ((int)c).ToString("X")))})"); }
            MailStore.Shared.Extra.Aliases["a"] = ["Shop <shop@example.com>"]; MailStore.Shared.SaveSettings(); MailStore.Forget(); var alias = new Draft { AccountId = "a", As = "shop@example.com", To = "b@example.com", Subject = "Dinner", Calendar = Arctolite.Core.Apps.Calendar.IcsWriter.Request(new() { Title = "Dinner", Start = new(2030, 1, 1, 19, 0, 0), End = new(2030, 1, 1, 21, 0, 0) }, null, null, []) }; Drafts.Keep(alias).Wait();
            var kept = Drafts.All().FirstOrDefault(x => x.As == "shop@example.com"); var invite = kept is null ? null : Drafts.Build(kept, set.Accounts[0]); Is(invite?.From.Mailboxes.Single().Address == "shop@example.com", $"another address (kept {kept is not null}, from {invite?.From})");
            var part = invite?.BodyParts.OfType<TextPart>().FirstOrDefault(t => t.ContentType.IsMimeType("text", "calendar"))?.Text; Is(part is not null && Invites.Read(part) is { Method: "REQUEST", Event: { OrganizerEmail: "shop@example.com", Invitees: [{ Email: "b@example.com" }] } }, "an invitation to send: " + part);
            Is(MailServers.Read("<clientConfig><emailProvider><incomingServer type=\"imap\"><hostname>in.example.com</hostname><port>993</port><socketType>SSL</socketType></incomingServer><outgoingServer type=\"smtp\"><hostname>out.example.com</hostname><port>465</port><socketType>SSL</socketType></outgoingServer></emailProvider></clientConfig>", "me@example.com") is { Imap: "in.example.com", SmtpPort: 465 }, "server list"); var look = Path.Combine(folder, "look.txt"); File.WriteAllText(look, "Look"); Is(QuickLookView.Check(look), "Quick Look");
            Is(MacSpelling.Available && MacSpelling.Check("a wrongg word").Any(), "spelling"); Is(File.Exists(Path.Combine(AppContext.BaseDirectory, "..", "Frameworks", "libarctoliteweb.dylib")), "web library"); Is(Notices.Check(), "notifications");
        }
        catch (Exception e) { bad++; Console.WriteLine(e); }
        Console.WriteLine(bad == 0 ? "Self-test passed" : "Self-test FAILED"); return bad == 0 ? 0 : 1;
    }
}
