using System.Net;
using System.Net.Http;
using Arctolite.Core.Apps.Center;

namespace Arctolite.Tests;

/// <summary>rentry.co answers. rentry_404/weak/invalid.json are real answers (captured with curl, December 2026); locked is the documented one.</summary>
public class RentryApiTests
{
    static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Center", name));

    [Fact]
    public void Builds_new_and_edit_requests()
    {
        var (url, form) = RentryApi.NewRequest(" ryan-laptop ", "code-1", "hello");
        Assert.Equal("https://rentry.co/api/new", url);
        Assert.Equal(new[] { "url=ryan-laptop", "edit_code=code-1", "text=hello" }, form.Select(kv => kv.Key + "=" + kv.Value));
        var (eu, ef) = RentryApi.EditRequest("ryan-laptop", "code-1", "hi");
        Assert.Equal("https://rentry.co/api/edit/ryan-laptop", eu);
        Assert.Contains(ef, kv => kv.Key == "update_mode" && kv.Value == "upsert");
        Assert.Contains(ef, kv => kv.Key == "edit_code" && kv.Value == "code-1");
        Assert.DoesNotContain(ef, kv => kv.Key == "url");
    }

    [Fact]
    public void Parses_real_answers()
    {
        var nf = RentryApi.Parse(Fixture("rentry_404.json"), "x1", creating: false);
        Assert.Equal(PasteStatus.NotFound, nf.Status);
        var weak = RentryApi.Parse(Fixture("rentry_weak.json"), "x1", creating: true);
        Assert.Equal(PasteStatus.Invalid, weak.Status);
        Assert.Contains("too weak", weak.Message);
        var invalid = RentryApi.Parse(Fixture("rentry_invalid.json"), "a", creating: true);
        Assert.Equal(PasteStatus.Invalid, invalid.Status);
        Assert.DoesNotContain("This field is required", invalid.Message);
        var locked = RentryApi.Parse(Fixture("rentry_locked.json"), "x1", creating: false);
        Assert.Equal(PasteStatus.Locked, locked.Status);
        Assert.Equal("https://rentry.co/edit-captcha", locked.CaptchaUrl);
    }

    [Fact]
    public void Parses_success_wrong_code_taken_and_rate_limit()
    {
        var ok = RentryApi.Parse("""{"status":"200","content":"OK","url":"https://rentry.co/ryan-laptop","edit_code":"c"}""", "ryan-laptop", true);
        Assert.True(ok.Ok);
        Assert.Equal("https://rentry.co/ryan-laptop", ok.Url);
        var noUrl = RentryApi.Parse("""{"status":"200","content":"OK"}""", "ryan-laptop", false);
        Assert.Equal("https://rentry.co/ryan-laptop", noUrl.Url);
        Assert.Equal(PasteStatus.WrongCode, RentryApi.Parse("""{"status":"400","content":"Invalid edit code.","errors":"Invalid edit code."}""", "s1", false).Status);
        Assert.Equal(PasteStatus.Taken, RentryApi.Parse("""{"status":"400","content":"Invalid data","errors":"Entry with this url already exists."}""", "s1", true).Status);
        Assert.Equal(PasteStatus.RateLimited, RentryApi.Parse("""{"status":"429","content":"Slow down"}""", "s1", true).Status);
        Assert.Equal(PasteStatus.Unavailable, RentryApi.Parse("""{"status":"503","content":"db"}""", "s1", true).Status);
        Assert.Equal(PasteStatus.Failed, RentryApi.Parse("<html>", "s1", true).Status);
        Assert.Equal(PasteStatus.Failed, RentryApi.Parse("[]", "s1", true).Status);
    }
}

public class PasteShareTextTests
{
    [Theory]
    [InlineData("ryan-laptop", true)]
    [InlineData("a_b-9", true)]
    [InlineData("a", false)]
    [InlineData("", false)]
    [InlineData("has space", false)]
    [InlineData("slash/no", false)]
    [InlineData("ünï", false)]
    public void Validates_slugs(string slug, bool ok) => Assert.Equal(ok, PasteShareText.SlugProblem(slug) is null);

    [Fact]
    public void Suggests_a_slug_from_the_pc_name()
    {
        Assert.Equal("ryan-laptop-ab12", PasteShareText.SuggestSlug("RYAN-LAPTOP", "ab12"));
        Assert.Equal("desktop-7-x-ab12", PasteShareText.SuggestSlug("DESKTOP 7 (x)", "ab12"));
        Assert.Equal("my-pc-ab12", PasteShareText.SuggestSlug("", "ab12"));
        Assert.Null(PasteShareText.SlugProblem(PasteShareText.SuggestSlug(new string('Z', 300))));
    }

    [Fact]
    public void Edit_codes_are_long_and_random()
    {
        var a = PasteShareText.NewEditCode();
        var b = PasteShareText.NewEditCode();
        Assert.NotEqual(a, b);
        Assert.Equal(23, a.Length);
        Assert.Equal(4, a.Split('-').Length);
    }

    [Fact]
    public void Exact_body_uses_a_fence_longer_than_any_backticks()
    {
        Assert.Equal("```\nhi\n```", PasteShareText.Body("hi\r\n", exact: true));
        Assert.Equal("````\na ``` b\n````", PasteShareText.Body("a ``` b", exact: true));
        Assert.Equal("# t\nx", PasteShareText.Body("# t\r\nx", exact: false));
    }

    [Fact]
    public void Only_rentry_is_usable()
    {
        Assert.Equal(new[] { PasteServices.Rentry }, PasteServices.Usable.Select(s => s.Id));
        Assert.All(PasteServices.All.Where(s => !s.Supported), s => Assert.False(string.IsNullOrWhiteSpace(s.Note)));
    }
}

public class PasteClientTests
{
    sealed class Fake : HttpMessageHandler
    {
        public readonly List<(string Url, Dictionary<string, string> Form)> Seen = new();
        public readonly Queue<(HttpStatusCode Code, string Body)> Answers = new();
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            var form = body.Split('&', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split('=', 2))
                .ToDictionary(p => WebUtility.UrlDecode(p[0]), p => WebUtility.UrlDecode(p.Length > 1 ? p[1] : ""));
            Seen.Add((request.RequestUri!.ToString(), form));
            var (code, text) = Answers.Dequeue();
            return new HttpResponseMessage(code) { Content = new StringContent(text) };
        }
    }

    static (PasteClient Client, Fake Fake, List<TimeSpan> Waits, Func<DateTime> Clock, Action<TimeSpan> Advance) Make()
    {
        var fake = new Fake();
        var now = new DateTime(2026, 12, 6, 12, 0, 0, DateTimeKind.Utc);
        var waits = new List<TimeSpan>();
        DateTime Clock() => now;
        var client = new PasteClient(new HttpClient(fake), Clock)
        {
            Delay = (t, _) => { waits.Add(t); now += t; return Task.CompletedTask; },
        };
        return (client, fake, waits, Clock, t => now += t);
    }

    const string Ok = """{"status":"200","content":"OK","url":"https://rentry.co/ryan-laptop"}""";
    const string NotFound = """{"status":"404","content":"Entry ryan-laptop does not exist"}""";

    [Fact]
    public async Task New_page_gets_a_fresh_strong_code()
    {
        var (client, fake, _, _, _) = Make();
        fake.Answers.Enqueue((HttpStatusCode.OK, Ok));
        var o = await client.ShareAsync("ryan-laptop", null, "hello");
        Assert.True(o.Result.Ok);
        Assert.True(o.Created);
        Assert.Equal("https://rentry.co/api/new", fake.Seen[0].Url);
        Assert.Equal(o.EditCode, fake.Seen[0].Form["edit_code"]);
        Assert.Equal("hello", fake.Seen[0].Form["text"]);
    }

    [Fact]
    public async Task Known_code_updates_and_recreates_a_missing_page()
    {
        var (client, fake, waits, _, _) = Make();
        fake.Answers.Enqueue((HttpStatusCode.OK, Ok));
        var o = await client.ShareAsync("ryan-laptop", "my-code", "v2");
        Assert.True(o.Result.Ok);
        Assert.False(o.Created);
        Assert.Equal("https://rentry.co/api/edit/ryan-laptop", fake.Seen[0].Url);

        fake.Answers.Enqueue((HttpStatusCode.OK, NotFound));
        fake.Answers.Enqueue((HttpStatusCode.OK, Ok));
        var again = await client.ShareAsync("ryan-laptop", "my-code", "v3");
        Assert.True(again.Created);
        Assert.Equal("my-code", again.EditCode);
        Assert.Equal("https://rentry.co/api/new", fake.Seen[2].Url);
        Assert.Equal("my-code", fake.Seen[2].Form["edit_code"]);
        // Requests were spaced out.
        Assert.All(waits, w => Assert.True(w <= TimeSpan.FromSeconds(6)));
        Assert.Equal(2, waits.Count);
    }

    [Fact]
    public async Task Wrong_code_is_not_retried()
    {
        var (client, fake, _, _, _) = Make();
        fake.Answers.Enqueue((HttpStatusCode.OK, """{"status":"400","content":"Invalid edit code."}"""));
        var o = await client.ShareAsync("ryan-laptop", "bad", "x");
        Assert.Equal(PasteStatus.WrongCode, o.Result.Status);
        Assert.Single(fake.Seen);
    }

    [Fact]
    public async Task Taken_address_keeps_no_code()
    {
        var (client, fake, _, _, _) = Make();
        fake.Answers.Enqueue((HttpStatusCode.OK, """{"status":"400","content":"Invalid data","errors":"Entry with this url already exists."}"""));
        var o = await client.ShareAsync("ryan-laptop", null, "x");
        Assert.Equal(PasteStatus.Taken, o.Result.Status);
        Assert.Null(o.EditCode);
    }

    [Fact]
    public async Task Rate_limit_pauses_further_requests()
    {
        var (client, fake, _, _, advance) = Make();
        fake.Answers.Enqueue((HttpStatusCode.OK, """{"status":"429","content":"Slow down"}"""));
        Assert.Equal(PasteStatus.RateLimited, (await client.ShareAsync("ryan-laptop", "c", "x")).Result.Status);
        var blocked = await client.ShareAsync("ryan-laptop", "c", "x");
        Assert.Equal(PasteStatus.RateLimited, blocked.Result.Status);
        Assert.Single(fake.Seen); // nothing sent while paused
        advance(TimeSpan.FromSeconds(61));
        fake.Answers.Enqueue((HttpStatusCode.TooManyRequests, ""));
        Assert.Equal(PasteStatus.RateLimited, (await client.ShareAsync("ryan-laptop", "c", "x")).Result.Status);
    }

    [Fact]
    public async Task Refuses_bad_input_without_sending()
    {
        var (client, fake, _, _, _) = Make();
        Assert.Equal(PasteStatus.Invalid, (await client.ShareAsync("a b", null, "x")).Result.Status);
        Assert.Equal(PasteStatus.Invalid, (await client.ShareAsync("ok-slug", null, "  ")).Result.Status);
        Assert.Equal(PasteStatus.Invalid, (await client.ShareAsync("ok-slug", null, new string('x', PasteShareText.MaxChars + 1))).Result.Status);
        Assert.Empty(fake.Seen);
    }

    [Fact]
    public async Task Server_errors_are_clear()
    {
        var (client, fake, _, _, _) = Make();
        fake.Answers.Enqueue((HttpStatusCode.BadGateway, "oops"));
        var o = await client.ShareAsync("ryan-laptop", "c", "x");
        Assert.Equal(PasteStatus.Unavailable, o.Result.Status);
        Assert.Contains("502", o.Result.Message);
    }
}

public class IslandLogicTests
{
    [Fact]
    public void Default_shortcut_is_ctrl_alt_i_and_free()
    {
        var s = new IslandSettings();
        Assert.Equal(3, s.HotkeyModifiers);
        Assert.Equal(0x49, s.HotkeyKey);
        Assert.DoesNotContain((s.HotkeyModifiers, s.HotkeyKey), IslandLogic.OtherShortcuts);
    }

    [Fact]
    public void Glow_moves_only_when_busy_and_animations_allow()
    {
        Assert.True(IslandLogic.Glow(IslandState.Thinking, true).Moving);
        Assert.True(IslandLogic.Glow(IslandState.Listening, true).Moving);
        Assert.False(IslandLogic.Glow(IslandState.Idle, true).Moving);
        Assert.False(IslandLogic.Glow(IslandState.Done, true).Moving);
        var still = IslandLogic.Glow(IslandState.Thinking, false);
        Assert.False(still.Moving);
        Assert.Equal(0, still.DegreesPerSecond);
        Assert.True(still.Opacity > 0); // static glow, still visible
        Assert.True(IslandLogic.Glow(IslandState.Listening, true, 1).Opacity > IslandLogic.Glow(IslandState.Listening, true, 0).Opacity);
        Assert.Equal(IslandLogic.Glow(IslandState.Listening, true, 0), IslandLogic.Glow(IslandState.Listening, true, double.NaN));
    }

    [Fact]
    public void Turning_wraps_and_ignores_stalls()
    {
        var g = IslandLogic.Glow(IslandState.Thinking, true);
        Assert.Equal(14, IslandLogic.Turn(0, g, 0.1), 6);
        Assert.InRange(IslandLogic.Turn(355, g, 0.1), 0, 360);
        Assert.Equal(35, IslandLogic.Turn(0, g, 5), 6); // a long stall jumps at most a quarter second
        Assert.Equal(10, IslandLogic.Turn(10, IslandLogic.Glow(IslandState.Idle, true), 1));
        Assert.Equal(1, IslandLogic.Breathe(3, IslandLogic.Glow(IslandState.Idle, true)));
    }

    [Fact]
    public void Placement_and_card_size()
    {
        var (l, t) = IslandLogic.Place(0, 0, 1920);
        Assert.Equal(Math.Round((1920 - IslandLogic.WindowWidth) / 2), l);
        Assert.True(t <= 0); // the glow room reaches above the work area; the pill itself is just below it
        Assert.Equal(IslandLogic.CardMaxHeight, IslandLogic.CardHeight(5000));
        Assert.Equal(48, IslandLogic.CardHeight(-3));
        Assert.True(IslandLogic.CloseOnClickAway(new IslandSettings(), busy: false));
        Assert.False(IslandLogic.CloseOnClickAway(new IslandSettings { StayOpen = true }, busy: false));
        Assert.False(IslandLogic.CloseOnClickAway(new IslandSettings(), busy: true));
    }

    [Fact]
    public void Old_center_layouts_get_the_new_tiles_once()
    {
        var old = new CenterLayout { Version = 1, Tiles = { new("wifi", CenterTileSize.Medium) } };
        var r = CenterLayoutLogic.Repair(old);
        Assert.Equal(new[] { "wifi", CenterTiles.Island, CenterTiles.Share }, r.Tiles.Select(t => t.Kind));
        Assert.Equal(CenterLayout.CurrentVersion, r.Version);
        r.Tiles.RemoveAt(1);
        Assert.Equal(new[] { "wifi", CenterTiles.Share }, CenterLayoutLogic.Repair(r).Tiles.Select(t => t.Kind));
        Assert.Contains(CenterTiles.Default().Tiles, t => t.Kind == CenterTiles.Share);
    }

    // ───────── reading answers aloud ─────────

    [Fact]
    public void Read_aloud_is_on_by_default_and_follows_the_AI_switch()
    {
        var s = new IslandSettings();
        Assert.True(s.ReadAloud);
        Assert.True(IslandLogic.ShouldReadAloud(s, aiEnabled: true));
        Assert.False(IslandLogic.ShouldReadAloud(s, aiEnabled: false));
        s.ReadAloud = false;
        Assert.False(IslandLogic.ShouldReadAloud(s, aiEnabled: true));
    }

    [Fact]
    public void Read_aloud_setting_missing_from_old_file_is_on()
    {
        var s = System.Text.Json.JsonSerializer.Deserialize<IslandSettings>("{\"StayOpen\":true}")!;
        Assert.True(s.ReadAloud);
    }

    [Fact]
    public void Read_aloud_delta_appends_or_restarts()
    {
        Assert.Equal(("Hello there.", false), IslandLogic.ReadAloudDelta("", "Hello there."));
        Assert.Equal((" More.", false), IslandLogic.ReadAloudDelta("Hello.", "Hello. More."));
        Assert.Equal(("", false), IslandLogic.ReadAloudDelta("Same", "Same"));
        Assert.Equal(("Something else", true), IslandLogic.ReadAloudDelta("Hello", "Something else"));
    }

    [Fact]
    public void Web_search_is_off_by_default_and_for_old_settings()
    {
        Assert.False(new IslandSettings().WebSearch);
        Assert.False(new CenterExtras().Island.WebSearch);
        var old = System.Text.Json.JsonSerializer.Deserialize<CenterExtras>("{\"Island\":{\"StayOpen\":true,\"ListenOnOpen\":true,\"ListenOnOpenMigrated\":true}}")!;
        Assert.False(old.Island.WebSearch);
        Assert.False(IslandLogic.Migrate(old.Island)); // the 3.7 migration leaves it alone
        Assert.False(old.Island.WebSearch);
        var on = System.Text.Json.JsonSerializer.Deserialize<IslandSettings>(System.Text.Json.JsonSerializer.Serialize(new IslandSettings { WebSearch = true }))!;
        Assert.True(on.WebSearch); // a choice sticks
        Assert.NotEqual(IslandLogic.WebSearchText(true), IslandLogic.WebSearchText(false));
        Assert.Equal("Search the web", IslandLogic.WebSearchText(false));
    }

    [Fact]
    public void New_starts_listening_when_auto_listen_is_on()
    {
        var s = new IslandSettings(); // auto-listen is on by default
        Assert.True(IslandLogic.ListenAfterNew(s, aiEnabled: true, micEnabled: true, listening: false, speechDownloading: false));
        Assert.False(IslandLogic.ListenAfterNew(s, aiEnabled: true, micEnabled: false, listening: false, speechDownloading: false)); // microphone off in Settings
        Assert.False(IslandLogic.ListenAfterNew(s, aiEnabled: false, micEnabled: true, listening: false, speechDownloading: false));
        Assert.False(IslandLogic.ListenAfterNew(s, aiEnabled: true, micEnabled: true, listening: true, speechDownloading: false)); // already listening: carries on
        Assert.False(IslandLogic.ListenAfterNew(s, aiEnabled: true, micEnabled: true, listening: false, speechDownloading: true));
        s.ListenOnOpen = false;
        Assert.False(IslandLogic.ListenAfterNew(s, aiEnabled: true, micEnabled: true, listening: false, speechDownloading: false));
    }

    [Fact]
    public void New_with_speech_not_downloaded_offers_the_download()
    {
        // New listens as if it opened (not tapped): an offline engine that isn't downloaded is offered on the card.
        Assert.Equal(IslandSpeechPlan.Offer, IslandLogic.SpeechPlan(micEnabled: true, offlineSupported: true, offlineReady: false, preferWindows: false, tapped: false));
        Assert.Equal(IslandSpeechPlan.Offline, IslandLogic.SpeechPlan(micEnabled: true, offlineSupported: true, offlineReady: true, preferWindows: false, tapped: false));
    }

    [Fact]
    public void Island_without_web_search_uses_offline_tools_only()
    {
        var s = new Arctolite.Core.Apps.AI.AISettings { Offline = false };
        var off = Arctolite.Core.Apps.AI.AIEngine.ToolSettings(s, new Arctolite.Core.Apps.AI.AskOptions(false) { OfflineToolsOnly = true });
        Assert.True(off.Offline);
        Assert.False(s.Offline); // the saved settings aren't changed
        Assert.Same(s, Arctolite.Core.Apps.AI.AIEngine.ToolSettings(s, new Arctolite.Core.Apps.AI.AskOptions(true)));
        Assert.Same(s, Arctolite.Core.Apps.AI.AIEngine.ToolSettings(s, new Arctolite.Core.Apps.AI.AskOptions(false)));
    }

    [Fact]
    public void Card_footer_fits_inside_the_window()
    {
        // The card (at most CardMaxHeight, footer included) fits under the open pill with room for the glow.
        Assert.True(IslandLogic.GlowRoom + IslandLogic.PillOpenHeight + 10 + IslandLogic.CardMaxHeight <= IslandLogic.WindowHeight);
    }
}
