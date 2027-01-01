using System.Globalization;
using System.Text.Json;
using Arctolite.Core.Apps.Calendar;
using Arctolite.Core.Apps.Mail;
using Arctolite.Core.Apps.Reminders;
using Arctolite.Core.Discovery;
using Arctolite.Core.Search;
using Arctolite.Core.Search.Universal;
using Arctolite.Core.Settings;
using Microsoft.Data.Sqlite;

namespace Arctolite.Tests;

public class SearchTextTests
{
    static readonly DateTime Now = new(2026, 12, 6, 12, 0, 0);
    static SearchQuery Q(string s) => new(s) { Now = Now };

    [Fact]
    public void TitleMatchesBeatBodyMatches()
    {
        var q = Q("budget");
        double exact = SearchText.Score(q, "Budget");
        double starts = SearchText.Score(q, "Budget for 2027");
        double inTitle = SearchText.Score(q, "The yearly budget");
        double inBody = SearchText.Score(q, "Shopping list", "remember the budget");
        Assert.True(exact > starts && starts > inTitle && inTitle > inBody && inBody > 0, $"{exact} {starts} {inTitle} {inBody}");
    }

    [Fact]
    public void EveryWordMustAppear()
    {
        Assert.Equal(0, SearchText.Score(Q("tax return"), "Tax notes", "nothing else"));
        Assert.True(SearchText.Score(Q("tax return"), "Tax notes", "the return is due") > 0);
    }

    [Fact]
    public void AccentsAndCaseAreFolded() => Assert.True(SearchText.Score(Q("cafe"), "Café Meeting") > 0);

    [Fact]
    public void RecentBeatsOldForTheSameMatch()
    {
        var q = Q("invoice");
        Assert.True(SearchText.Score(q, "Invoice", null, Now.AddDays(-1)) > SearchText.Score(q, "Invoice", null, Now.AddDays(-400)));
    }

    [Fact]
    public void TooShortQueriesAreSkipped()
    {
        Assert.True(new SearchQuery("a").TooShort);
        Assert.False(new SearchQuery("ab").TooShort);
    }

    [Fact]
    public void SnippetCentresOnTheMatch()
    {
        var text = string.Concat(Enumerable.Repeat("filler words here ", 20)) + "the secret recipe is here " + string.Concat(Enumerable.Repeat("more text ", 20));
        var s = SearchText.Snippet(text, Q("recipe"), 60);
        Assert.Contains("recipe", s);
        Assert.StartsWith("…", s);
        Assert.EndsWith("…", s);
        Assert.True(s.Length <= 64);
    }

    [Fact]
    public void SnippetCollapsesLines() => Assert.Equal("a b c", SearchText.Snippet("a\r\n\tb\n\nc", Q("b")));

    [Fact]
    public void RankAndOrder()
    {
        var a = new SearchResult("a", null, "note", "notes", null, 50, Now);
        var b = new SearchResult("b", null, "note", "notes", null, 80);
        var c = new SearchResult("c", null, "note", "notes", null, 50, Now.AddDays(-3));
        var z = new SearchResult("z", null, "note", "notes", null, 0);
        Assert.Equal(new[] { "b", "a", "c" }, UniversalSearch.Rank(new[] { a, b, c, z }, 5).Select(r => r.Title));
        Assert.Equal(new[] { "b" }, UniversalSearch.Rank(new[] { a, b, c }, 1).Select(r => r.Title));
        var g1 = new SearchGroup("notes", "Notes", "notes", new[] { a });
        var g2 = new SearchGroup("mail", "Mail", "mail", new[] { b });
        Assert.Equal("mail", UniversalSearch.Order(new[] { g1, g2 })[0].Key);
    }
}

public class UniversalSearchRunTests
{
    sealed class Fake(string key, Func<SearchQuery, CancellationToken, Task<IReadOnlyList<SearchResult>>> run) : ISearchProvider
    {
        public string Key => key;
        public string Title => key;
        public string AppKey => key;
        public Task<IReadOnlyList<SearchResult>> SearchAsync(SearchQuery query, CancellationToken ct) => run(query, ct);
    }

    static IReadOnlyList<SearchResult> One(string t, double s) => new[] { new SearchResult(t, null, "x", "x", null, s) };

    [Fact]
    public async Task ReportsEachGroupAndSkipsDisabledFailingAndSlow()
    {
        var providers = new ISearchProvider[]
        {
            new Fake("fast", (_, _) => Task.FromResult(One("hit", 50))),
            new Fake("off", (_, _) => Task.FromResult(One("never", 50))),
            new Fake("broken", (_, _) => throw new InvalidOperationException("boom")),
            new Fake("slow", async (_, ct) => { await Task.Delay(5000, ct); return One("late", 50); }),
            new Fake("empty", (_, _) => Task.FromResult<IReadOnlyList<SearchResult>>(Array.Empty<SearchResult>())),
        };
        var search = new UniversalSearch(providers) { Timeout = TimeSpan.FromMilliseconds(200) };
        var groups = new List<string>();
        var errors = new List<string>();
        await search.RunAsync(new SearchQuery("hello"), p => p.Key != "off", g => { lock (groups) groups.Add(g.Key); }, CancellationToken.None, (p, _) => { lock (errors) errors.Add(p.Key); });
        Assert.Equal(new[] { "fast" }, groups);
        Assert.Equal(new[] { "broken" }, errors);
    }

    [Fact]
    public async Task NothingIsReportedAfterCancelling()
    {
        var gate = new TaskCompletionSource();
        var search = new UniversalSearch(new[] { new Fake("p", async (_, _) => { await gate.Task; return One("x", 50); }) });
        using var cts = new CancellationTokenSource();
        int reported = 0;
        var run = search.RunAsync(new SearchQuery("hello"), _ => true, _ => Interlocked.Increment(ref reported), cts.Token);
        cts.Cancel();
        gate.SetResult();
        await run;
        Assert.Equal(0, reported);
    }
}

public class AppLinksTests
{
    [Fact]
    public void MailRoundTrips()
    {
        var link = AppLinks.Mail("acc1", "[Gmail]/Sent Mail", 4711);
        Assert.StartsWith("arctolite-mail:message/", link);
        Assert.True(AppLinks.TryParseMail(link, out var a, out var f, out var uid));
        Assert.Equal(("acc1", "[Gmail]/Sent Mail", 4711u), (a, f, uid));
        Assert.False(AppLinks.TryParseMail("arctolite-mail:message/acc/x/INBOX", out _, out _, out _));
        Assert.False(AppLinks.TryParseMail("mailto:a@b.c", out _, out _, out _));
    }

    [Fact]
    public void OtherAppsUseTheirOpenersFormats()
    {
        Assert.Equal("arctolite-messages:thread/dev%201/42", AppLinks.MessagesThread("dev 1", 42));
        Assert.Equal("arctolite-calendar:event/abc%40arctolite?t=202612251830", AppLinks.CalendarEvent("abc@arctolite", new DateTime(2026, 12, 25, 18, 30, 0)));
        Assert.Equal("arctolite-reminders:show/r1", AppLinks.Reminder("r1"));
        Assert.Equal("read/John%203%3A16", AppLinks.Bible("John 3:16"));
        Assert.True(AppLinks.TryParseAIConversation(AppLinks.AIConversation(77), out var id));
        Assert.Equal(77, id);
    }
}

public class AppProviderTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "arctolite-search-" + Guid.NewGuid().ToString("N")[..8]);
    static readonly DateTime Now = new(2026, 12, 6, 12, 0, 0);
    static SearchQuery Q(string s) => new(s) { Now = Now, Max = 5 };

    public AppProviderTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    [Fact]
    public async Task NotesFindsTitlesBeforeText()
    {
        var notes = Path.Combine(_dir, "Notes");
        Directory.CreateDirectory(notes);
        File.WriteAllText(Path.Combine(notes, "a.md"), "# Garden plan\nTomatoes and basil");
        File.WriteAllText(Path.Combine(notes, "b.md"), "Shopping\nbuy garden gloves");
        File.WriteAllText(Path.Combine(notes, "c.md"), "Nothing relevant");
        File.WriteAllBytes(Path.Combine(notes, "d.png"), new byte[] { 1, 2, 3 });
        var p = new NotesSearchProvider(notes);
        var hits = UniversalSearch.Rank(await p.SearchAsync(Q("garden"), default), 5);
        Assert.Equal(new[] { "Garden plan", "Shopping" }, hits.Select(h => h.Title));
        Assert.Equal(Path.Combine(notes, "a.md"), hits[0].Argument);
        Assert.Contains("gloves", hits[1].Subtitle);
        Assert.Equal("notes", hits[0].AppKey);
    }

    [Fact]
    public void NoteTitleSkipsMarks() => Assert.Equal("Hello", NotesSearchProvider.NoteTitle("\n\n## Hello\nworld"));

    [Fact]
    public async Task MailSearchesTheCacheAndDropsDuplicatesAndTrash()
    {
        var acc = Path.Combine(_dir, "Cache", "acc1");
        Directory.CreateDirectory(acc);
        MailHeader H(string folder, uint uid, string subject, string from, string preview, string? id) => new()
        { AccountId = "acc1", Folder = folder, Uid = uid, Subject = subject, FromName = from, Preview = preview, MessageId = id, Date = new DateTimeOffset(Now.AddDays(-1)) };
        File.WriteAllText(Path.Combine(acc, "inbox.json"), JsonSerializer.Serialize(new FolderCache { Headers = { H("INBOX", 1, "Flight booking", "Airline", "Your trip to Rome", "<m1>"), H("INBOX", 2, "Hello", "Anna", "lunch on friday?", "<m2>") } }));
        File.WriteAllText(Path.Combine(acc, "all.json"), JsonSerializer.Serialize(new FolderCache { Headers = { H("[Gmail]/All Mail", 9, "Flight booking", "Airline", "Your trip to Rome", "<m1>") } }));
        File.WriteAllText(Path.Combine(acc, "trash.json"), JsonSerializer.Serialize(new FolderCache { Headers = { H("Trash", 3, "Old flight", "x", "", "<m3>") } }));
        File.WriteAllText(Path.Combine(acc, "folders.json"), "[]");
        var p = new MailSearchProvider(Path.Combine(_dir, "Cache"));
        var hits = await p.SearchAsync(Q("flight"), default);
        var only = Assert.Single(hits);
        Assert.Equal(AppLinks.Mail("acc1", "INBOX", 1), only.Argument);
        // Sender and preview count too.
        var anna = Assert.Single(await p.SearchAsync(Q("anna lunch"), default));
        Assert.Equal("Hello", anna.Title);
        Assert.StartsWith("Anna", anna.Subtitle);
    }

    [Fact]
    public async Task CalendarFindsEventsAndPointsAtTheNextTime()
    {
        var data = new CalendarData
        {
            Events =
            {
                new CalEvent { Uid = "e1", Title = "Dentist", Location = "High Street", Start = Now.AddDays(3), End = Now.AddDays(3).AddHours(1) },
                new CalEvent { Uid = "e2", Title = "Team sync", Notes = "bring the dentist forms", Start = Now.AddDays(-30), End = Now.AddDays(-30).AddHours(1), RRule = "FREQ=WEEKLY" },
                new CalEvent { Uid = "e3", Title = "Party", Start = Now, End = Now.AddHours(1) },
            },
        };
        var file = Path.Combine(_dir, "calendars.json");
        File.WriteAllText(file, JsonSerializer.Serialize(data));
        var hits = UniversalSearch.Rank(await new CalendarSearchProvider(file).SearchAsync(Q("dentist"), default), 5);
        Assert.Equal(new[] { "Dentist", "Team sync" }, hits.Select(h => h.Title));
        Assert.Contains("High Street", hits[0].Subtitle);
        // The weekly event links to its next time, not its first.
        Assert.True(hits[1].When > Now);
        Assert.StartsWith("arctolite-calendar:event/e2?t=", hits[1].Argument);
    }

    [Fact]
    public void RemindersRankOpenAboveCompleted()
    {
        var d = new RemindersData
        {
            Lists = { new ReminderList { Id = "l", Name = "Home" } },
            Items =
            {
                new Reminder { Id = "1", ListId = "l", Title = "Pay rent", Completed = true, Created = Now.AddDays(-1) },
                new Reminder { Id = "2", ListId = "l", Title = "Pay rent again", Created = Now.AddDays(-1) },
            },
        };
        var hits = UniversalSearch.Rank(RemindersSearchProvider.Search(d, Q("pay rent")), 5);
        Assert.Equal("2", hits[0].Argument![^1..]);
        Assert.Contains("Home", hits[0].Subtitle);
        Assert.Contains("Completed", hits[1].Subtitle);
    }

    [Fact]
    public void MessagesOneResultPerConversation()
    {
        var data = new Arctolite.Core.Apps.Messages.PhoneLinkData
        {
            Schema = null!,
            Messages =
            {
                new() { Id = 1, ThreadId = 10, Body = "see you at the station", Time = Now.ToUniversalTime().AddHours(-2) },
                new() { Id = 2, ThreadId = 10, Body = "the station is closed", Time = Now.ToUniversalTime().AddHours(-1) },
                new() { Id = 3, ThreadId = 11, Body = "nothing here", Time = Now.ToUniversalTime() },
            },
            Conversations = { new() { ThreadId = 10, Title = "Anna" }, new() { ThreadId = 11, Title = "Ben" } },
        };
        var hits = Arctolite.Core.Search.Universal.MessagesSearchProvider.Search(data, "dev", Q("station"));
        var hit = Assert.Single(hits);
        Assert.Equal("Anna", hit.Title);
        Assert.Equal(AppLinks.MessagesThread("dev", 10), hit.Argument);
        // A contact's name finds the conversation.
        Assert.Equal("Ben", Assert.Single(Arctolite.Core.Search.Universal.MessagesSearchProvider.Search(data, "dev", Q("ben"))).Title);
    }

    [Fact]
    public async Task AIChatsSearchTitlesAndMessages()
    {
        var db = Path.Combine(_dir, "ai.db");
        using (var store = new Arctolite.Core.Apps.AI.AIStore(db))
        {
            var c1 = store.CreateConversation("Sourdough starter");
            store.AddMessage(c1, "user", "how do I feed it");
            var c2 = store.CreateConversation("Trip ideas");
            store.AddMessage(c2, "assistant", "Lisbon has great sourdough bakeries");
            store.CreateConversation("Unrelated");
        }
        SqliteConnection.ClearAllPools();
        var hits = UniversalSearch.Rank(await new AIChatSearchProvider(db).SearchAsync(Q("sourdough"), default), 5);
        Assert.Equal(new[] { "Sourdough starter", "Trip ideas" }, hits.Select(h => h.Title));
        Assert.Contains("bakeries", hits[1].Subtitle);
        Assert.True(AppLinks.TryParseAIConversation(hits[0].Argument, out _));
    }

    [Fact]
    public void BibleReferenceShapes()
    {
        Assert.True(BibleSearchProvider.LooksLikeReference("john 3:16"));
        Assert.True(BibleSearchProvider.LooksLikeReference("ps 23"));
        Assert.False(BibleSearchProvider.LooksLikeReference("john"));
        Assert.False(BibleSearchProvider.LooksLikeReference("2+2"));
    }

    [Fact]
    public async Task FileNameScanFindsNamesUnderTheRoots()
    {
        var docs = Path.Combine(_dir, "Documents");
        Directory.CreateDirectory(Path.Combine(docs, "Taxes 2026"));
        File.WriteAllText(Path.Combine(docs, "Taxes 2026", "receipt scan.pdf"), "x");
        File.WriteAllText(Path.Combine(docs, "holiday.txt"), "x");
        Directory.CreateDirectory(Path.Combine(docs, "node_modules"));
        File.WriteAllText(Path.Combine(docs, "node_modules", "taxes.js"), "x");
        var scan = new FileNameScan(new[] { docs });
        await scan.EnsureAsync(TimeSpan.FromSeconds(10), default);
        var hits = scan.Find(new SearchQuery("taxes"), 5);
        var only = Assert.Single(hits);
        Assert.True(only.Folder);
        Assert.Equal("receipt scan.pdf", Assert.Single(scan.Find(new SearchQuery("receipt"), 5)).Name);
    }
}

public class InstantAnswerTests
{
    static readonly DateTimeOffset Now = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);
    static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US");

    static InstantAnswer? A(string q, IReadOnlyDictionary<string, double>? rates = null) => InstantAnswers.Answer(q, Now, rates, culture: En).FirstOrDefault();

    [Fact]
    public void Maths()
    {
        var a = A("12*(3+4)")!;
        Assert.Equal(InstantKind.Calculator, a.Kind);
        Assert.Equal("= 84", a.Value);
        Assert.Equal("84", a.Copy);
    }

    [Theory]
    [InlineData("12 mi in km", "19.3121 km")]
    [InlineData("350 F to C", "176.6667 °C")]
    [InlineData("2 cups to ml", "473.1765 ml")]
    public void Units(string q, string expected)
    {
        var a = A(q)!;
        Assert.Equal(InstantKind.Conversion, a.Kind);
        Assert.Equal(expected, a.Value);
    }

    [Fact]
    public void CurrencyNeedsRates()
    {
        Assert.Null(A("100 usd to eur"));
        var a = A("100 usd to eur", new Dictionary<string, double> { ["USD"] = 1, ["EUR"] = 0.5 })!;
        Assert.Equal(InstantKind.Currency, a.Kind);
        Assert.Equal("50 EUR", a.Value);
    }

    [Fact]
    public void DaysUntilChristmas()
    {
        var a = A("days until christmas")!;
        Assert.Equal(InstantKind.Date, a.Kind);
        Assert.Equal("19 days", a.Value);
    }

    [Fact]
    public void DateOffsets()
    {
        var a = A("100 days from today")!;
        Assert.Equal(InstantKind.Date, a.Kind);
        Assert.Contains("2027", a.Value);
        Assert.Contains("March", a.Value);
    }

    [Theory]
    [InlineData("time in Tokyo")]
    [InlineData("what time is it in tokyo")]
    [InlineData("tokyo time")]
    public void TimeZones(string q)
    {
        var a = A(q)!;
        Assert.Equal(InstantKind.Time, a.Kind);
        Assert.Equal("9:00 PM", a.Value); // 12:00 UTC is 21:00 in Tokyo
        Assert.Contains("Tokyo", a.Detail);
    }

    [Theory]
    [InlineData("tokyo")]
    [InlineData("notes about christmas")]
    [InlineData("time")]
    [InlineData("garden plan")]
    public void OrdinaryWordsGetNoAnswer(string q) => Assert.Null(A(q));

    [Fact]
    public void DatesCanBeSwitchedOff() => Assert.Empty(InstantAnswers.Answer("days until christmas", Now, dates: false, culture: En));
}

public class LibrarySortTests
{
    static readonly LibraryItem Files = new("a", "Files", true, 3, new DateTime(2026, 1, 3), new DateTime(2025, 1, 1));
    static readonly LibraryItem Steam = new("b", "Steam", false, 10, new DateTime(2026, 1, 1), new DateTime(2026, 6, 1));
    static readonly LibraryItem Calc = new("c", "calculator", true, 3, new DateTime(2026, 1, 5), null);
    static readonly LibraryItem[] All = { Files, Steam, Calc };

    [Fact]
    public void AToZIgnoresCase() => Assert.Equal(new[] { "c", "a", "b" }, LibrarySort.Apply(All, LibraryOrder.AToZ, LibraryFilter.All, StringComparer.OrdinalIgnoreCase).Select(i => i.Id));

    [Fact]
    public void MostUsedThenLatestLaunch() => Assert.Equal(new[] { "b", "c", "a" }, LibrarySort.Apply(All, LibraryOrder.MostUsed, LibraryFilter.All).Select(i => i.Id));

    [Fact]
    public void RecentlyAddedNewestFirstUnknownLast() => Assert.Equal(new[] { "b", "a", "c" }, LibrarySort.Apply(All, LibraryOrder.RecentlyAdded, LibraryFilter.All).Select(i => i.Id));

    [Fact]
    public void Filters()
    {
        Assert.Equal(new[] { "c", "a" }, LibrarySort.Apply(All, LibraryOrder.AToZ, LibraryFilter.Arctolite, StringComparer.OrdinalIgnoreCase).Select(i => i.Id));
        Assert.Equal(new[] { "b" }, LibrarySort.Apply(All, LibraryOrder.AToZ, LibraryFilter.Windows).Select(i => i.Id));
    }

    [Fact]
    public void SettingsRememberAndSanitize()
    {
        var s = new AppSettings();
        s.Library.Order = (LibraryOrder)99;
        s.Search.OffSources = new() { "mail", "MAIL", " " };
        s = SettingsSanitizer.Sanitize(s);
        Assert.Equal(LibraryOrder.Categories, s.Library.Order);
        Assert.Equal(new[] { "mail" }, s.Search.OffSources);
        Assert.False(s.Search.SourceOn("Mail"));
        s.Search.SetSource("mail", true);
        Assert.True(s.Search.SourceOn("mail"));
    }
}
