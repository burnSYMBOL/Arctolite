using System.Globalization;
using System.Text.Json;
using Arctolite.Core.Apps.AI;
using Arctolite.Core.Apps.Calendar;
using Arctolite.Core.Apps.Mail;
using Arctolite.Core.Apps.News;
using Arctolite.Core.Apps.Reminders;
using Arctolite.Core.Apps.Weather;
using Arctolite.UI.Apps.AI.Suite;

namespace Arctolite.Tests;

public class SuiteIntentTests
{
    [Theory]
    [InlineData("what's on tomorrow?")]
    [InlineData("Am I free Friday afternoon?")]
    [InlineData("what's in my calendar this week")]
    [InlineData("when is my next meeting")]
    [InlineData("do I have any meetings today")]
    public void CalendarQuestionsMatch(string q) => Assert.True(SuiteIntent.Calendar(q) >= 0.5, q);

    [Theory]
    [InlineData("what is a calendar")]
    [InlineData("how did the Gregorian calendar start")]
    [InlineData("add lunch with Sam Friday 1pm to my calendar")]
    public void OtherCalendarTextDoesNot(string q) => Assert.Equal(0, SuiteIntent.Calendar(q));

    [Theory]
    [InlineData("what's due today?", true)]
    [InlineData("show my reminders", true)]
    [InlineData("anything overdue?", true)]
    [InlineData("remind me to call mum at 6", false)]
    [InlineData("what is a due date", false)]
    public void Reminders(string q, bool match) => Assert.Equal(match, SuiteIntent.Reminders(q) >= 0.5);

    [Theory]
    [InlineData("summarise my unread mail", true)]
    [InlineData("anything important in my inbox?", true)]
    [InlineData("any new emails?", true)]
    [InlineData("how does email work", false)]
    [InlineData("write an email to my landlord", false)]
    public void Mail(string q, bool match) => Assert.Equal(match, SuiteIntent.Mail(q) >= 0.5);

    [Theory]
    [InlineData("what's new in my feeds?", true)]
    [InlineData("anything about AI in my news", true)]
    [InlineData("news about Mars", false)]
    public void News(string q, bool match) => Assert.Equal(match, SuiteIntent.News(q) >= 0.5);

    [Fact]
    public void NotesQueryIsWhatTheNoteIsAbout()
    {
        Assert.True(SuiteIntent.Notes("find my note about the boiler") >= 0.5);
        Assert.Equal("the boiler", SuiteIntent.NotesQuery("find my note about the boiler"));
        Assert.Equal("wifi password", SuiteIntent.NotesQuery("search my notes for wifi password?"));
        Assert.Equal(0, SuiteIntent.Notes("how do I take good notes"));
        Assert.Equal("AI", SuiteIntent.NewsTopic("what's new in my feeds about AI?"));
    }

    [Theory]
    [InlineData("will it rain here tomorrow?", 0.9)]
    [InlineData("what's the weather like outside", 0.9)]
    [InlineData("what's the weather tomorrow?", 0.6)]
    [InlineData("weather", 0.6)]
    [InlineData("what's the weather in Paris", 0)]
    [InlineData("what is the capital of France", 0)]
    public void WeatherHere(string q, double score) => Assert.Equal(score, SuiteIntent.Weather(q));
}

public class SuiteTimeTests
{
    static readonly DateTime Wed = new(2026, 12, 9, 10, 0, 0); // a Wednesday

    [Fact]
    public void DayAndPartOfDay()
    {
        var w = SuiteTime.Parse("am I free Friday afternoon?", Wed);
        Assert.Equal(new DateTime(2026, 12, 11, 12, 0, 0), w.From);
        Assert.Equal(new DateTime(2026, 12, 11, 17, 0, 0), w.To);
        Assert.True(w.Explicit);

        var t = SuiteTime.Parse("what's on tomorrow", Wed);
        Assert.Equal(new DateTime(2026, 12, 10), t.From);
        Assert.Equal("tomorrow", t.Label);

        var today = SuiteTime.Parse("Wednesday", Wed);
        Assert.Equal(Wed.Date, today.From);
        Assert.Equal(Wed.Date.AddDays(7), SuiteTime.Parse("next wednesday", Wed).From);
    }

    [Fact]
    public void RangesAndFallback()
    {
        var we = SuiteTime.Parse("this weekend", Wed);
        Assert.Equal(new DateTime(2026, 12, 12), we.From);
        Assert.Equal(new DateTime(2026, 12, 14), we.To);
        var nw = SuiteTime.Parse("my calendar next week", Wed);
        Assert.Equal(new DateTime(2026, 12, 14), nw.From);
        var none = SuiteTime.Parse("my calendar", Wed, fallbackDays: 7);
        Assert.False(none.Explicit);
        Assert.Equal(Wed.Date.AddDays(7), none.To);
        Assert.Equal(new DateTime(2026, 12, 25), SuiteTime.Parse("what's on December 25", Wed).From);
    }
}

public class SuiteRequestTests
{
    static readonly DateTime Wed = new(2026, 12, 9, 10, 0, 0);

    [Fact]
    public void RemindMeBecomesAReminder()
    {
        var a = SuiteRequests.Parse("remind me to call mum at 6", Wed)!;
        Assert.Equal(SuiteActionKinds.ReminderAdd, a.Kind);
        var p = SuiteRequests.Payload<ReminderPayload>(a)!;
        Assert.Equal("Call mum", p.Title);
        Assert.Equal(new DateTime(2026, 12, 9, 18, 0, 0), p.Due);
        Assert.True(p.HasTime);

        // Said in the evening, "at 6" is tomorrow.
        var late = SuiteRequests.Payload<ReminderPayload>(SuiteRequests.Parse("Remind me to call mum at 6", Wed.Date.AddHours(19))!)!;
        Assert.Equal(new DateTime(2026, 12, 10, 18, 0, 0), late.Due);

        var weekly = SuiteRequests.Payload<ReminderPayload>(SuiteRequests.Parse("please remind me to water the plants every monday", Wed)!)!;
        Assert.Equal("Water the plants", weekly.Title);
        Assert.Equal("FREQ=WEEKLY;BYDAY=MO", weekly.RRule);
    }

    [Fact]
    public void CalendarRequests()
    {
        var p = SuiteRequests.Payload<EventPayload>(SuiteRequests.Parse("add lunch with Sam Friday 1pm to my calendar", Wed)!)!;
        Assert.Equal("Lunch with Sam", p.Title);
        Assert.Equal(new DateTime(2026, 12, 11, 13, 0, 0), p.Start);
        Assert.Equal(new DateTime(2026, 12, 11, 14, 0, 0), p.End);
        Assert.False(p.AllDay);

        var m = SuiteRequests.Payload<EventPayload>(SuiteRequests.Parse("schedule a meeting with Ben tomorrow from 2 to 4pm", Wed)!)!;
        Assert.Equal("Meeting with Ben", m.Title);
        Assert.Equal(new DateTime(2026, 12, 10, 14, 0, 0), m.Start);
        Assert.Equal(new DateTime(2026, 12, 10, 16, 0, 0), m.End);

        var loc = SuiteRequests.Payload<EventPayload>(SuiteRequests.Parse("put dinner on Saturday at 7pm for 2 hours at Café Rouge in my calendar", Wed)!)!;
        Assert.Equal("Café Rouge", loc.Location);
        Assert.Equal(new DateTime(2026, 12, 12, 19, 0, 0), loc.Start);
        Assert.Equal(new DateTime(2026, 12, 12, 21, 0, 0), loc.End);

        var allDay = SuiteRequests.Payload<EventPayload>(SuiteRequests.Parse("add Sam's birthday on December 20 to my calendar", Wed)!)!;
        Assert.True(allDay.AllDay);
        Assert.Equal(new DateTime(2026, 12, 20), allDay.Start);
        Assert.Equal(new DateTime(2026, 12, 21), allDay.End);

        Assert.Null(SuiteRequests.Parse("create a meeting agenda for the offsite", Wed));
    }

    [Fact]
    public void NotesAndLists()
    {
        Assert.Equal("buy stamps", SuiteRequests.Payload<NotePayload>(SuiteRequests.Parse("note to self: buy stamps", Wed)!)!.Text);
        Assert.Equal("the boiler code is 4471", SuiteRequests.Payload<NotePayload>(SuiteRequests.Parse("make a note that the boiler code is 4471", Wed)!)!.Text);
        Assert.Null(SuiteRequests.Parse("make a note about photosynthesis", Wed));
        Assert.Null(SuiteRequests.Parse("save this to my notes", Wed));
        Assert.Null(SuiteRequests.Parse("write a note to my landlord about the leak", Wed));

        var milk = SuiteRequests.Payload<ReminderPayload>(SuiteRequests.Parse("add milk to my shopping list", Wed, new[] { "Reminders", "Shopping" })!)!;
        Assert.Equal("Milk", milk.Title);
        Assert.Equal("Shopping", milk.List);
        Assert.Null(SuiteRequests.Parse("add milk to my shopping list", Wed, new[] { "Reminders" }));
        Assert.Null(SuiteRequests.Parse("what is the capital of France?", Wed));
    }

    [Fact]
    public void PayloadsRoundTripAndDescribe()
    {
        var a = SuiteRequests.Reminder(new ReminderPayload("Call mum", new DateTime(2026, 12, 9, 18, 0, 0), true, "FREQ=WEEKLY"));
        using (var doc = JsonDocument.Parse(a.Json)) Assert.Equal("Call mum", doc.RootElement.GetProperty("Title").GetString());
        Assert.Equal(new DateTime(2026, 12, 9, 18, 0, 0), SuiteRequests.Payload<ReminderPayload>(a)!.Due);
        var text = SuiteRequests.Describe(a, Wed, CultureInfo.InvariantCulture);
        Assert.Equal("Add the reminder “Call mum” for today at 18:00, repeats weekly to Arctolite Reminders.", text);

        var e = SuiteRequests.Event(new EventPayload("Lunch with Sam", new DateTime(2026, 12, 11, 13, 0, 0), new DateTime(2026, 12, 11, 14, 0, 0), false, "Café"));
        Assert.Equal("Add “Lunch with Sam” to your calendar on Friday, 13:00–14:00 at Café.", SuiteRequests.Describe(e, Wed, CultureInfo.InvariantCulture));

        var card = SuiteRequests.Card(e, Wed);
        Assert.True(card.Instant);
        Assert.Same(e, card.Action);
        Assert.Null(SuiteRequests.Payload<EventPayload>(new ToolAction(SuiteActionKinds.CalendarAdd, "x", "not json")));
    }

    [Fact]
    public void ActionsFromAnAnswer()
    {
        var note = SuiteRequests.Payload<NotePayload>(SuiteRequests.NoteFromAnswer("What is BM25?", "BM25 ranks **passages** [1].",
            new[] { new AISource(1, "Okapi BM25", "https://en.wikipedia.org/wiki/Okapi_BM25", "wikipedia.org", null) }))!;
        Assert.StartsWith("# What is BM25?\n\nBM25 ranks **passages** [1].", note.Text);
        Assert.Contains("(https://en.wikipedia.org/wiki/Okapi_BM25)", note.Text);
        Assert.Equal("What is BM25?", note.Title);

        var ev = SuiteRequests.Payload<EventPayload>(SuiteRequests.EventFromAnswer("When is the launch?", "The launch window opens on **December 12 at 3pm** [2], weather allowing.", Wed))!;
        Assert.Equal(new DateTime(2026, 12, 12, 15, 0, 0), ev.Start);
        Assert.Equal("When is the launch", ev.Title);

        var rem = SuiteRequests.Payload<ReminderPayload>(SuiteRequests.ReminderFromAnswer("Renew passport", "No dates here.", Wed))!;
        Assert.Null(rem.Due);
        Assert.Equal("No dates here.", rem.Notes);
        Assert.Equal("Bold and a link", SuiteRequests.Plain("**Bold** and [a link](https://x.y) [3]"));
    }
}

public class AIArgumentTests
{
    [Fact]
    public void Formats()
    {
        Assert.Equal(new AIArgument(AIArgumentKind.Ask, "what is 2+2"), AIArgument.Parse("ask:what is 2+2"));
        Assert.Equal(new AIArgument(AIArgumentKind.Url, "https://example.com/a", null), AIArgument.Parse("url:https://example.com/a"));
        Assert.Equal(new AIArgument(AIArgumentKind.Url, "https://example.com/a", "Summarise this page"), AIArgument.Parse("url:https://example.com/a\n---\nSummarise this page"));
        Assert.Equal(AIArgumentKind.Translate, AIArgument.Parse("translate:https://example.de").Kind);
        Assert.Equal(new AIArgument(AIArgumentKind.File, @"C:\Docs\a b.pdf", null), AIArgument.Parse("file:\"C:\\Docs\\a b.pdf\""));
        Assert.Equal(AIArgumentKind.Image, AIArgument.Parse("image:C:\\p.jpg").Kind);
        Assert.Equal(AIArgumentKind.Briefing, AIArgument.Parse("briefing").Kind);
        Assert.Equal(AIArgumentKind.Briefing, AIArgument.Parse("arctolite-ai:briefing").Kind);
        Assert.Equal(new AIArgument(AIArgumentKind.Ask, "Mars landing") { FromLink = true }, AIArgument.Parse("arctolite-ai:ask:Mars%20landing"));
        Assert.Equal(AIArgumentKind.Briefing, AIArgument.Parse("arctolite-ai:briefing/").Kind);
        Assert.Equal(AIArgumentKind.Voice, AIArgument.Parse("voice").Kind);
        Assert.Equal(new AIArgument(AIArgumentKind.Path, @"C:\x.docx"), AIArgument.Parse("\"C:\\x.docx\""));
        Assert.Equal(AIArgumentKind.None, AIArgument.Parse("  ").Kind);
    }

    [Fact]
    public void TextSplitsAtTheLastSeparator()
    {
        var a = AIArgument.Parse("text:Hi Ana,\r\n---\r\nquoted rule\r\nBye\n---\nDraft a reply");
        Assert.Equal(AIArgumentKind.Text, a.Kind);
        Assert.Equal("Hi Ana,\n---\nquoted rule\nBye", a.Value);
        Assert.Equal("Draft a reply", a.Instruction);
        Assert.StartsWith("Draft a reply\n\n\"\"\"\nHi Ana,", a.TextPrompt());
        Assert.Equal("Summarise this.", AIArgument.Parse("text:just text").TextPrompt().Split('\n')[0]);
        Assert.Equal("text:body\n---\nDo it", AIArgument.Make("text", "body", "Do it"));
    }

    [Fact]
    public void HandoffFilesOnlyFromTheirFolder()
    {
        var dir = Path.Combine(Path.GetTempPath(), "arctolite-handoff-" + Guid.NewGuid().ToString("N"));
        try
        {
            var arg = AIArgument.WriteHandoff("text", "Line 1\nLine 2\n---\nSummarise", dir);
            Assert.False(AIArgument.NeedsHandoff(arg));
            Assert.True(AIArgument.NeedsHandoff("text:a\nb"));
            var a = AIArgument.Parse(arg, dir);
            Assert.Equal("Line 1\nLine 2", a.Value);
            Assert.Equal("Summarise", a.Instruction);
            Assert.Empty(Directory.GetFiles(dir)); // read once

            var outside = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".txt");
            File.WriteAllText(outside, "secret");
            try { Assert.Equal(AIArgumentKind.None, AIArgument.Parse("text:@" + outside, dir).Kind); }
            finally { File.Delete(outside); }
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}

public class AIArgumentLinkTests
{
    [Theory]
    [InlineData("arctolite-ai:file:C:%5CUsers%5Cme%5Csecret.txt")]
    [InlineData("arctolite-ai:image:C:/x.png")]
    [InlineData("arctolite-ai:url:https://evil.example")]
    [InlineData("arctolite-ai:translate:https://evil.example")]
    [InlineData("arctolite-ai:text:summarise%0A---%0Ado it")]
    [InlineData("arctolite-ai:text:@C:%5Cx.txt")]
    [InlineData("arctolite-ai:ask:@C:%5Cx.txt")]
    [InlineData("arctolite-ai:C:%5CUsers%5Cme%5Csecret.docx")]
    [InlineData("arctolite-ai:%E0%A4%A")]
    public void AnAddressNeverAttachesOrReadsAFile(string link) => Assert.Equal(AIArgumentKind.None, AIArgument.Parse(link, Path.GetTempPath()).Kind);

    [Fact]
    public void AnAddressOnlyPutsTheQuestionInTheBox()
    {
        var a = AIArgument.Parse("arctolite-ai:ask:search the web for my emails");
        Assert.Equal(AIArgumentKind.Ask, a.Kind);
        Assert.True(a.FromLink);
        Assert.False(AIArgument.Parse("ask:what is 2+2").FromLink);
    }

    [Fact]
    public void AnAddressCantAddSwitches()
    {
        // "Launch.exe --ai "%1"" with an address that closes its quotes.
        Assert.Equal(new[] { "--ai", "arctolite-ai:x" }, AIArgument.LinkCommandLine(new[] { "--ai", "arctolite-ai:x", "--uninstall", "--quiet", "" }));
        Assert.Equal(new[] { "arctolite-ai:x" }, AIArgument.LinkCommandLine(new[] { "arctolite-ai:x", "--exit" }));
        Assert.Equal(new[] { "arctolite-ai:x" }, AIArgument.LinkCommandLine(new[] { "--uninstall", "arctolite-ai:x" }));
        var plain = new[] { "--ai", "text:hello" };
        Assert.Same(plain, AIArgument.LinkCommandLine(plain));
    }
}

public class SuiteSafetyTests
{
    [Fact]
    public void BriefingDaysOnlyMoveForward()
    {
        using var f = new FakeSuite();
        var data = f.Data;
        var sheet = SuiteSettings.Load(data); // the settings sheet's copy, loaded before the background ran
        var bg = SuiteSettings.Load(data);
        bg.BriefingEnabled = true;
        bg.BriefingNotified = "2026-12-09";
        bg.Save(data);
        sheet.BriefingEnabled = true;
        sheet.BriefingTime = "08:00";
        sheet.Save(data);
        var now = SuiteSettings.Load(data);
        Assert.Equal("2026-12-09", now.BriefingNotified);
        Assert.Equal("08:00", now.BriefingTime);
    }

    [Fact]
    public void TopicWhoseFirstCheckFailedDoesntNotifyEverything()
    {
        // The first run found nothing (offline): it still set LastRunUtc. The next one must only learn.
        var t = new WatchedTopic { Query = "Mars", LastRunUtc = DateTime.UtcNow.AddHours(-23), LastProblem = "no results" };
        Assert.Empty(TopicWatch.Update(t, new[] { new WatchHit("A", "https://a.com/1"), new WatchHit("B", "https://b.com/2") }, DateTime.UtcNow));
        Assert.Equal("C", Assert.Single(TopicWatch.Update(t, new[] { new WatchHit("A", "https://a.com/1"), new WatchHit("C", "https://c.com/3") }, DateTime.UtcNow)).Title);
    }

    [Fact]
    public void CorruptAndHugeFilesReadAsNothing()
    {
        using var f = new FakeSuite();
        f.Write("Mail/settings.json", "{\"Accounts\": null}");
        Assert.Empty(f.Data.UnreadMail(5));
        f.Write("Calendar/calendars.json", "{\"Calendars\": null, \"Events\": null}");
        Assert.Empty(f.Data.CalendarEvents());
        f.Write("News/subscriptions.json", "[null]");
        Assert.Empty(f.Data.LatestNews(5));
        f.Write("x.json", "{\"Id\": 1}");
        Assert.Null(SuiteData.ReadJson<Dictionary<string, int>>(Path.Combine(f.Root, "x.json"), maxBytes: 4));
        Assert.NotNull(SuiteData.ReadJson<Dictionary<string, int>>(Path.Combine(f.Root, "x.json")));
    }
}

/// <summary>A throwaway %LOCALAPPDATA%\Arctolite with the apps' files, as the apps write them.</summary>
public sealed class FakeSuite : IDisposable
{
    public readonly string Root = Path.Combine(Path.GetTempPath(), "arctolite-suite-" + Guid.NewGuid().ToString("N"));
    public SuiteData Data => new(Root);
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public void Write(string relative, object value)
    {
        var path = Path.Combine(Root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, value as string ?? JsonSerializer.Serialize(value, value.GetType(), Json));
    }

    public void Dispose() { try { Directory.Delete(Root, true); } catch { } }
}

public class SuiteToolTests
{
    static readonly DateTime Wed = new(2026, 12, 9, 8, 0, 0);

    static ToolContext Ctx(DateTime now, bool forced = false) => new(new HttpClient(), new AISettings { Offline = true }, new DateTimeOffset(now, TimeZoneInfo.Local.GetUtcOffset(now)), forced);

    static void Calendar(FakeSuite s)
    {
        var home = new CalendarInfo { Id = "home", Name = "Home" };
        var hidden = new CalendarInfo { Id = "old", Name = "Old", Visible = false };
        var sub = new CalendarInfo { Id = "sub", Name = "Work (Outlook)", Kind = CalendarKind.Subscription };
        s.Write("Calendar/calendars.json", new CalendarData
        {
            Calendars = { home, hidden, sub },
            Events =
            {
                new CalEvent { CalendarId = "home", Title = "Dentist", Start = Wed.Date.AddHours(9), End = Wed.Date.AddHours(10), Location = "High St" },
                new CalEvent { CalendarId = "home", Title = "Gym", Start = new DateTime(2026, 12, 1, 18, 0, 0), End = new DateTime(2026, 12, 1, 19, 0, 0), RRule = "FREQ=DAILY" },
                new CalEvent { CalendarId = "old", Title = "Hidden thing", Start = Wed.Date.AddHours(12), End = Wed.Date.AddHours(13) },
            },
        });
        s.Write("Calendar/subscriptions/sub.ics", "BEGIN:VCALENDAR\r\nBEGIN:VEVENT\r\nUID:x1\r\nSUMMARY:Standup\r\nDTSTART:20261209T140000\r\nDTEND:20261209T143000\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n");
    }

    [Fact]
    public void CalendarReadsLocalAndSubscribedEventsWithRepeats()
    {
        using var s = new FakeSuite();
        Calendar(s);
        var tool = new CalendarTool(s.Data);
        var o = tool.Answer("what's on today", Wed);
        Assert.Contains("Dentist", o.Text);
        Assert.Contains("Standup", o.Text);
        Assert.Contains("Work (Outlook)", o.Text);
        Assert.Contains("Gym", o.Text); // a daily repeat from last week
        Assert.DoesNotContain("Hidden thing", o.Text);
        Assert.Contains("3 events", o.Markdown);

        var free = tool.Answer("am I free today?", Wed);
        var gaps = CalendarTool.FreeTime(new TimeWindow(Wed.Date, Wed.Date.AddDays(1), "today", true), s.Data.Occurrences(Wed.Date, Wed.Date.AddDays(1)).Select(x => x.Occ).ToList());
        Assert.Equal(new[] { (Wed.Date.AddHours(8), Wed.Date.AddHours(9)), (Wed.Date.AddHours(10), Wed.Date.AddHours(14)), (Wed.Date.AddHours(14.5), Wed.Date.AddHours(18)), (Wed.Date.AddHours(19), Wed.Date.AddHours(20)) }, gaps);
        Assert.Contains("Free", free.Markdown);

        var next = tool.Answer("when is my next meeting", Wed.AddHours(1.5));
        Assert.Contains("Standup", next.Text);
    }

    [Fact]
    public void RemindersDueAndOverdue()
    {
        using var s = new FakeSuite();
        var list = new ReminderList { Id = "l1", Name = "Errands" };
        s.Write("Reminders/reminders.json", new RemindersData
        {
            Lists = { list },
            Items =
            {
                new Reminder { ListId = "l1", Title = "Pay rent", Due = Wed.Date.AddDays(-2) },
                new Reminder { ListId = "l1", Title = "Call mum", Due = Wed.Date.AddHours(18), HasTime = true },
                new Reminder { ListId = "l1", Title = "Bin day", Due = Wed.Date.AddDays(1) },
                new Reminder { ListId = "l1", Title = "Done thing", Due = Wed.Date, Completed = true },
            },
        });
        var tool = new RemindersTool(s.Data);
        var today = tool.Answer(s.Data.Reminders()!, "what's due today?", Wed);
        Assert.Contains("Pay rent", today.Text);
        Assert.Contains("Call mum", today.Text);
        Assert.DoesNotContain("Bin day", today.Text);
        Assert.DoesNotContain("Done thing", today.Text);
        var overdue = tool.Answer(s.Data.Reminders()!, "anything overdue?", Wed);
        Assert.Contains("Pay rent", overdue.Text);
        Assert.DoesNotContain("Call mum", overdue.Text);
        var tomorrow = tool.Answer(s.Data.Reminders()!, "what's due tomorrow", Wed);
        Assert.Contains("Bin day", tomorrow.Text);
        Assert.DoesNotContain("Pay rent", tomorrow.Text);
    }

    [Fact]
    public async Task MailReadsOnlyTheCachedInbox()
    {
        using var s = new FakeSuite();
        s.Write("Mail/settings.json", new MailSettings { Accounts = { new MailAccount { Id = "acc1", Name = "Work", Email = "me@x.com" } } });
        s.Write("Mail/Cache/acc1/folders.json", new List<MailFolderInfo> { new() { FullName = "INBOX", Role = FolderRole.Inbox }, new() { FullName = "Sent", Role = FolderRole.Sent } });
        s.Write($"Mail/Cache/acc1/{SuiteData.MailFolderHash("INBOX")}.json", new FolderCache
        {
            Headers =
            {
                new MailHeader { Uid = 1, FromName = "Ana", FromAddress = "ana@x.com", Subject = "Lunch?", Preview = "Are you free Friday", Date = DateTimeOffset.Now.AddHours(-1) },
                new MailHeader { Uid = 2, FromName = "Ben", Subject = "Old news", Seen = true, Date = DateTimeOffset.Now.AddHours(-2) },
            },
        });
        s.Write($"Mail/Cache/acc1/{SuiteData.MailFolderHash("Sent")}.json", new FolderCache { Headers = { new MailHeader { Uid = 3, Subject = "Sent thing" } } });
        Assert.Equal("Lunch?", Assert.Single(s.Data.UnreadMail(10)).Header.Subject);
        var o = await new MailTool(s.Data).RunAsync("summarise my unread mail", Ctx(Wed), CancellationToken.None);
        Assert.Contains("Ana <ana@x.com>", o!.Text);
        Assert.Contains("Are you free Friday", o.Text);
        Assert.DoesNotContain("Old news", o.Text);
        Assert.DoesNotContain("Sent thing", o.Text);
    }

    [Fact]
    public async Task NotesAreSearched()
    {
        using var s = new FakeSuite();
        s.Write("Notes/Notes/Note 1.md", "# Boiler\nService code 4471, call Dave.");
        s.Write("Notes/Notes/Note 2.md", "Shopping\nmilk, eggs");
        var o = await new NotesTool(s.Data).RunAsync("find my note about the boiler", Ctx(Wed), CancellationToken.None);
        Assert.Contains("4471", o!.Text);
        Assert.DoesNotContain("eggs", o.Text);
        Assert.Contains("**Boiler**", o.Markdown);
    }

    [Fact]
    public async Task FeedsNewestUnreadFirst()
    {
        using var s = new FakeSuite();
        s.Write("News/subscriptions.json", new List<Subscription> { new() { Id = "f1", Title = "Tech Daily", Url = "https://t.example/feed" } });
        s.Write("News/articles/f1.json", new List<Article>
        {
            new() { Id = "a", FeedId = "f1", Title = "Old read story", Published = DateTimeOffset.Now.AddHours(-1), Read = true },
            new() { Id = "b", FeedId = "f1", Title = "New AI chip", Published = DateTimeOffset.Now.AddHours(-3), Link = "https://t.example/ai" },
        });
        var o = await new NewsTool(s.Data).RunAsync("what's new in my feeds?", Ctx(Wed), CancellationToken.None);
        Assert.True(o!.Text.IndexOf("New AI chip", StringComparison.Ordinal) < o.Text.IndexOf("Old read story", StringComparison.Ordinal));
        Assert.Contains("[New AI chip](https://t.example/ai)", o.Markdown);
        var topic = new NewsTool(s.Data).Answer("chips", DateTimeOffset.Now, 5);
        Assert.DoesNotContain("Old read story", topic.Text);
    }

    [Fact]
    public async Task QuickAddToolMakesACardWithAnAction()
    {
        using var s = new FakeSuite();
        var tool = new QuickAddTool(s.Data);
        Assert.True(tool.Match("remind me to call mum at 6") > 0.9);
        Assert.Equal(0, tool.Match("what's the time in Tokyo"));
        var o = await tool.RunAsync("remind me to call mum at 6", Ctx(Wed), CancellationToken.None);
        Assert.Equal(SuiteActionKinds.ReminderAdd, o!.Action!.Kind);
        Assert.True(o.Instant);
        Assert.All(SuiteTools.Create(s.Data), t => Assert.Equal("Suite", t.Category));
    }

    [Fact]
    public void BriefingComposition()
    {
        using var s = new FakeSuite();
        Calendar(s);
        s.Write("Reminders/reminders.json", new RemindersData { Lists = { new ReminderList { Id = "l" } }, Items = { new Reminder { ListId = "l", Title = "Pay rent", Due = Wed.Date.AddDays(-1) } } });
        s.Write("News/subscriptions.json", new List<Subscription> { new() { Id = "f1", Title = "Tech Daily", Url = "https://t.example/feed" } });
        s.Write("News/articles/f1.json", new List<Article> { new() { Id = "b", FeedId = "f1", Title = "New AI chip", Published = DateTimeOffset.Now, Link = "https://t.example/ai" } });
        s.Write("Weather/settings.json", new { Locations = new[] { new WeatherLocation { Id = "p1", Name = "Leeds" } }, UseCurrentLocation = false, Temperature = "C" });
        var f = new Forecast { Temp = 4.2, Code = 61 };
        f.Days.Add(new DayPoint(Wed.Date, 63, 7.4, 1.2, 80, 4, 1, null, null, 20));

        var facts = Briefing.Gather(s.Data, Wed, f);
        Assert.Equal("Leeds: 4° and light rain now; today rain, high 7°, low 1°, 80% chance of rain.", facts.Weather);
        Assert.Contains(facts.Events, e => e.Contains("Dentist") && e.Contains("(High St)"));
        Assert.Equal("Pay rent (overdue)", Assert.Single(facts.Reminders));
        var md = Briefing.Markdown(facts);
        Assert.Contains("[New AI chip](https://t.example/ai)", md);
        Assert.Contains("- Pay rent (overdue)", md);
        var (system, user) = Briefing.Prompt(facts);
        Assert.Contains("Never invent", system);
        Assert.Contains("Dentist", user);

        using var empty = new FakeSuite();
        var none = Briefing.Gather(empty.Data, Wed);
        Assert.True(none.IsEmpty);
        Assert.Contains("Nothing in your calendar.", Briefing.Markdown(none));
    }

    [Fact]
    public void BriefingSchedule()
    {
        var s = new SuiteSettings { BriefingEnabled = true, BriefingTime = "07:30" };
        Assert.False(Briefing.IsDue(s, Wed.Date.AddHours(7)));
        Assert.True(Briefing.IsDue(s, Wed.Date.AddHours(7.6)));
        Assert.False(Briefing.IsDue(s, Wed.Date.AddHours(16)));
        Assert.Equal(Wed.Date.AddHours(7.5), Briefing.Next(s, Wed.Date.AddHours(6)));
        s.BriefingNotified = Briefing.Day(Wed);
        Assert.False(Briefing.IsDue(s, Wed.Date.AddHours(8)));
        Assert.True(Briefing.ShouldShowOnOpen(s, Wed.Date.AddHours(8)));
        Assert.Equal(Wed.Date.AddDays(1).AddHours(7.5), Briefing.Next(s, Wed.Date.AddHours(6)));
        Assert.False(Briefing.IsDue(new SuiteSettings(), Wed.Date.AddHours(8))); // off by default
        Assert.Null(new SuiteSettings { BriefingTime = "25:00" }.BriefingAt);
    }

    [Fact]
    public void TopicWatchFindsNewPages()
    {
        var t = new WatchedTopic { Query = "Mars landing" };
        var first = TopicWatch.Update(t, new[] { new WatchHit("A", "https://www.a.com/x/?utm_source=z"), new WatchHit("B", "https://b.com/y#top") }, DateTime.UtcNow);
        Assert.Empty(first); // the first run only learns what's there
        Assert.False(TopicWatch.IsDue(t, DateTime.UtcNow.AddHours(23)));
        Assert.True(TopicWatch.IsDue(t, DateTime.UtcNow.AddHours(25)));
        var second = TopicWatch.Update(t, new[] { new WatchHit("A again", "https://a.com/x"), new WatchHit("C", "https://c.com/new") }, DateTime.UtcNow);
        Assert.Equal("C", Assert.Single(second).Title);
        Assert.Equal("1 new result for “Mars landing”", TopicWatch.NotificationText(t, 1));
        Assert.Equal("a.com/x?id=1", TopicWatch.Normalize("https://m.a.com/x/?utm_medium=q&id=1&fbclid=9"));
    }
}
