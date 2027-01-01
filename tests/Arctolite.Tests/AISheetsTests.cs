using Arctolite.Core.Apps.AI;
using Arctolite.Core.Apps.AI.Tools;
using Arctolite.UI.Apps.AI;

namespace Arctolite.Tests;

public class AISheetsTests
{
    // ───────── presets ─────────

    [Fact]
    public void Presets_default_to_the_built_in_ones()
    {
        var p = PromptPresets.Effective(null);
        Assert.Equal(7, p.Count);
        Assert.Contains(p, x => x.Name == "Summarise");
        Assert.Contains(p, x => x.Name == "Translate to…");
        Assert.Contains(p, x => x.Name == "Pros and cons");
    }

    [Fact]
    public void Presets_add_edit_move_delete()
    {
        var list = PromptPresets.Effective(null);
        var added = PromptPresets.Save(list, new PromptPreset("  Formal ", " Rewrite this formally: ", ""));
        Assert.Equal(8, added.Count);
        Assert.Equal("Formal", added[^1].Name);
        Assert.Equal("Rewrite this formally:", added[^1].Instruction);
        Assert.Equal(PromptPresets.DefaultGlyph, added[^1].Glyph);

        var edited = PromptPresets.Save(added, added[0] with { Name = "Sum up" }, 0);
        Assert.Equal("Sum up", edited[0].Name);
        Assert.Equal(8, edited.Count);

        var moved = PromptPresets.Move(edited, 0, 1);
        Assert.Equal("Sum up", moved[1].Name);
        Assert.Equal(moved.Select(x => x.Name), PromptPresets.Move(moved, 0, -1).Select(x => x.Name)); // out of range: unchanged
        var removed = PromptPresets.Remove(moved, 1);
        Assert.DoesNotContain(removed, x => x.Name == "Sum up");
    }

    [Fact]
    public void Presets_are_validated()
    {
        var list = PromptPresets.Effective(null);
        Assert.NotNull(PromptPresets.Validate(new PromptPreset("", "x", ""), list));
        Assert.NotNull(PromptPresets.Validate(new PromptPreset("New", "  ", ""), list));
        Assert.Contains("already", PromptPresets.Validate(new PromptPreset("summarise", "x", ""), list));
        Assert.Null(PromptPresets.Validate(new PromptPreset("Summarise", "Changed", ""), list, replacing: 0)); // editing itself
        Assert.Null(PromptPresets.Validate(new PromptPreset("Haiku", "Turn this into a haiku:", ""), list));
    }

    [Fact]
    public void Presets_compose_and_ask_for_their_value()
    {
        var translate = PromptPresets.BuiltIn.First(p => p.Name.StartsWith("Translate"));
        Assert.Equal("language", PromptPresets.Argument(translate));
        Assert.Equal("Translate this into French:\n\nBonjour", PromptPresets.Compose(translate, " Bonjour ", "French"));
        Assert.Null(PromptPresets.Argument(PromptPresets.BuiltIn[0]));
        Assert.Equal("Summarise this in a few sentences:\n\n", PromptPresets.Compose(PromptPresets.BuiltIn[0], ""));
    }

    [Fact]
    public void Effective_drops_broken_saved_presets()
    {
        var saved = new List<PromptPreset> { new("Ok", "Do it", "x"), new("", "No name", "x"), new("No text", "", "x"), new("Glyphless", "Go", "") };
        var p = PromptPresets.Effective(saved);
        Assert.Equal(new[] { "Ok", "Glyphless" }, p.Select(x => x.Name));
        Assert.Equal(PromptPresets.DefaultGlyph, p[1].Glyph);
    }

    // ───────── tool switches ─────────

    sealed class FakeTool(string key, bool onByDefault) : IAITool
    {
        public string Key => key;
        public string Name => key;
        public string Category => "Math";
        public string Description => "";
        public string Example => "";
        public bool UsesInternet => false;
        public bool OnByDefault => onByDefault;
        public double Match(string question) => 0;
        public Task<ToolOutput?> RunAsync(string question, ToolContext ctx, CancellationToken ct) => Task.FromResult<ToolOutput?>(null);
    }

    [Fact]
    public void Tool_switches_follow_the_engine_semantics()
    {
        var s = new AISettings();
        var normal = new FakeTool("calc", true);
        var optional = new FakeTool("stocks", false);
        Assert.True(ToolSwitches.IsOn("calc", true, s));
        Assert.False(ToolSwitches.IsOn("stocks", false, s));

        ToolSwitches.Set(s, "calc", true, false);
        ToolSwitches.Set(s, "stocks", false, true);
        Assert.Equal(new[] { "calc" }, s.DisabledTools);
        Assert.Equal(new[] { "stocks" }, s.EnabledOptionalTools);
        Assert.False(ToolRouter.IsEnabled(normal, s));
        Assert.True(ToolRouter.IsEnabled(optional, s));
        Assert.Equal(ToolRouter.IsEnabled(normal, s), ToolSwitches.IsOn("calc", true, s));

        ToolSwitches.Set(s, "CALC", true, true);
        ToolSwitches.Set(s, "Stocks", false, false);
        Assert.Empty(s.DisabledTools);
        Assert.Empty(s.EnabledOptionalTools);
        Assert.True(ToolRouter.IsEnabled(normal, s));
        Assert.False(ToolRouter.IsEnabled(optional, s));
    }

    [Fact]
    public void Tool_helpers()
    {
        Assert.Equal("/weather", ToolSwitches.SlashCommand("weather"));
        Assert.Equal("/weather", ToolSwitches.SlashCommand("/weather"));
        Assert.Equal(new[] { "Weather", "Math", "Developer", "Zebra" }, ToolSwitches.OrderCategories(new[] { "Zebra", "Math", "Developer", "Weather", "math" }));
        Assert.True(ToolSwitches.Matches("/wea", "weather", "Weather", "", "Weather", ""));
        Assert.True(ToolSwitches.Matches("paris", "weather", "Weather", "", "Weather", "weather in Paris"));
        Assert.False(ToolSwitches.Matches("qr", "weather", "Weather", "", "Weather", ""));
    }

    // ───────── history ─────────

    static AIConversation C(long id, string folder, params string[] tags) => new(id, "Chat " + id, DateTimeOffset.Now, false) { Folder = folder, Tags = tags };

    [Fact]
    public void History_filters_by_folder_and_tag()
    {
        var list = new[] { C(1, "Work", "urgent"), C(2, "work"), C(3, "", "Urgent", "ideas"), C(4, "Home") };
        Assert.Equal(4, HistoryFilter.Apply(list, null, null).Count);
        Assert.Equal(new long[] { 1, 2 }, HistoryFilter.Apply(list, "Work", null).Select(c => c.Id));
        Assert.Equal(new long[] { 1, 3 }, HistoryFilter.Apply(list, null, "urgent").Select(c => c.Id));
        Assert.Equal(new long[] { 1 }, HistoryFilter.Apply(list, "work", "URGENT").Select(c => c.Id));
        Assert.Empty(HistoryFilter.Apply(list, "Home", "ideas"));
        Assert.Equal(new[] { "Home", "Travel", "Work" }, HistoryFilter.Folders(list, new[] { "Travel", "  " }));
        Assert.Equal(new[] { "ideas", "urgent" }, HistoryFilter.Tags(list));
    }

    [Fact]
    public void Tags_are_parsed()
    {
        Assert.Equal(new[] { "work", "travel" }, HistoryFilter.ParseTags("work, travel"));
        Assert.Equal(new[] { "work", "travel" }, HistoryFilter.ParseTags("#work #travel #Work"));
        Assert.Equal(new[] { "big project" }, HistoryFilter.ParseTags("big project"));
        Assert.Empty(HistoryFilter.ParseTags(" , ;"));
        Assert.Empty(HistoryFilter.ParseTags(null));
        Assert.Equal("Work · #a #b", HistoryFilter.Label(C(1, "Work", "a", "b")));
        Assert.Equal("", HistoryFilter.Label(C(1, "")));
        Assert.Equal("Trip to Lisbon.md", HistoryFilter.FileName("Trip to Lisbon?", ".md"));
        Assert.Equal("Chat.pdf", HistoryFilter.FileName("  ", ".pdf"));
    }

    // ───────── memory, speed, sites, settings ─────────

    [Fact]
    public void Memory_fit()
    {
        const long GB = 1L << 30;
        Assert.Equal(RamFit.Ok, ModelFit.Check(1_400_000_000, 16 * GB));
        Assert.Equal(RamFit.Tight, ModelFit.Check(3_300_000_000, 6 * GB));
        Assert.Equal(RamFit.Short, ModelFit.Check(3_300_000_000, 4 * GB));
        Assert.True(ModelFit.ContextTooBig(8192, compactMemory: false, 8 * GB));
        Assert.False(ModelFit.ContextTooBig(8192, compactMemory: true, 8 * GB));
        Assert.False(ModelFit.ContextTooBig(8192, compactMemory: false, 16 * GB));
        Assert.False(ModelFit.ContextTooBig(4096, compactMemory: false, 8 * GB));
        Assert.True(ModelFit.ForFile(1_000_000_000) > 1_000_000_000);
    }

    [Fact]
    public void Speed_test_advice()
    {
        var faster = new[] { new BenchmarkResult(false, 80, 10, null), new BenchmarkResult(true, 200, 15, null) };
        Assert.True(BenchmarkAdvice.SuggestGpu(faster, usingGpu: false));
        Assert.Null(BenchmarkAdvice.SuggestGpu(faster, usingGpu: true));
        var slower = new[] { new BenchmarkResult(false, 80, 10, null), new BenchmarkResult(true, 60, 7, null) };
        Assert.False(BenchmarkAdvice.SuggestGpu(slower, usingGpu: true));
        Assert.Null(BenchmarkAdvice.SuggestGpu(slower, usingGpu: false));
        var broken = new[] { new BenchmarkResult(false, 80, 10, null), new BenchmarkResult(true, 0, 0, "No Vulkan") };
        Assert.Null(BenchmarkAdvice.SuggestGpu(broken, usingGpu: false));
    }

    [Fact]
    public void Sites_are_normalised()
    {
        Assert.Equal("example.com", SiteList.Normalize("https://www.Example.com/page?q=1"));
        Assert.Equal("bbc.co.uk", SiteList.Normalize("bbc.co.uk"));
        Assert.Null(SiteList.Normalize("not a site"));
        Assert.Null(SiteList.Normalize(""));
        var list = new List<string> { "example.com" };
        Assert.Equal(2, SiteList.Add(list, "www.example.com, reddit.com wikipedia.org"));
        Assert.Equal(new[] { "example.com", "reddit.com", "wikipedia.org" }, list);
    }

    [Fact]
    public void Old_settings_get_defaults()
    {
        var s = new AISettings { ModelKey = "nope", DisabledTools = null!, LibraryFolders = null!, LocalApiPort = 80, LocalApi = true, LocalApiKey = "", ContextSize = 0, AutoDeleteDays = -3 };
        AISettingsMigration.Fix(s);
        Assert.Equal(ModelCatalog.DefaultKey, s.ModelKey);
        Assert.NotNull(s.DisabledTools);
        Assert.NotNull(s.LibraryFolders);
        Assert.Equal(8790, s.LocalApiPort);
        Assert.StartsWith("arc-", s.LocalApiKey);
        Assert.Equal(4096, s.ContextSize);
        Assert.Equal(0, s.AutoDeleteDays);

        // A 2.1 settings file (no 2.2 fields) loads with the 2.2 defaults.
        var old = System.Text.Json.JsonSerializer.Deserialize<AISettings>("""{"ContextSize":8192,"UseGpu":true,"SystemPrompt":"Be brief"}""")!;
        AISettingsMigration.Fix(old);
        Assert.Equal(8192, old.ContextSize);
        Assert.Equal("gemma3-1b", old.ModelKey);
        Assert.True(old.ToolsEnabled);
        Assert.True(old.PreloadOnOpen);
        Assert.Equal(BatteryMode.Auto, old.BatterySaver);
    }

    [Fact]
    public void A_sheet_saves_only_what_it_changed()
    {
        // The Models sheet opens with a copy; meanwhile a finished download's "Use it" switches the model and saves.
        var opened = new AISettings { ModelKey = "gemma3-1b", FastMode = false };
        var before = System.Text.Json.JsonSerializer.Serialize(opened);
        var edited = AIApp_Clone(opened);
        edited.FastMode = true;
        edited.LibraryFolders.Add(@"C:\Docs");
        var current = AIApp_Clone(opened);
        current.ModelKey = "qwen3-1.7b";
        current.Thinking = true;

        var merged = SettingsMerge.Apply(before, edited, current);
        Assert.Equal("qwen3-1.7b", merged.ModelKey); // not put back by the sheet closing
        Assert.True(merged.Thinking);
        Assert.True(merged.FastMode); // the sheet's own changes are kept
        Assert.Equal(new[] { @"C:\Docs" }, merged.LibraryFolders);
        Assert.NotSame(current, merged);

        // Nothing changed in the sheet: the settings as they are now.
        var same = SettingsMerge.Apply(before, AIApp_Clone(opened), current);
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(current), System.Text.Json.JsonSerializer.Serialize(same));

        // A change made in the sheet wins over the same setting changed elsewhere.
        var mine = AIApp_Clone(opened);
        mine.ModelKey = "gemma3-4b";
        Assert.Equal("gemma3-4b", SettingsMerge.Apply(before, mine, current).ModelKey);
    }

    static AISettings AIApp_Clone(AISettings s) => System.Text.Json.JsonSerializer.Deserialize<AISettings>(System.Text.Json.JsonSerializer.Serialize(s))!;

    [Fact]
    public void Local_api_and_lock_and_places()
    {
        var k1 = LocalApiInfo.NewKey();
        Assert.StartsWith("arc-", k1);
        Assert.NotEqual(k1, LocalApiInfo.NewKey());
        var a = LocalApiInfo.Address(null, 8790);
        Assert.Equal("http://127.0.0.1:8790/v1/", a.ToString());
        Assert.Contains("http://127.0.0.1:8790/v1/chat/completions", LocalApiInfo.Curl(a, "KEY"));
        Assert.Contains("Bearer KEY", LocalApiInfo.Curl(a, "KEY"));

        var now = new DateTime(2026, 1, 1, 12, 0, 0);
        Assert.False(LockTimer.ShouldLock(null, now, 5));
        Assert.False(LockTimer.ShouldLock(now.AddMinutes(-4), now, 5));
        Assert.True(LockTimer.ShouldLock(now.AddMinutes(-5), now, 5));
        Assert.True(LockTimer.ShouldLock(now, now, 0));

        Assert.Equal("Paris|48.8566|2.3522", HomePlaceText.Format("Paris", 48.85661, 2.35222));
        Assert.Equal("Paris", HomePlaceText.Display("Paris|48.8566|2.3522"));
        Assert.Equal("Lyon", HomePlaceText.Display(" Lyon "));
        Assert.NotNull(Places.TryCoordinates(HomePlaceText.Format("São Paulo", -23.55, -46.63)));
    }

    [Fact]
    public void Network_log_view()
    {
        var t = new DateTimeOffset(2026, 1, 1, 9, 0, 0, TimeSpan.Zero);
        var entries = new[]
        {
            new NetworkLogEntry(t, "search", "duckduckgo.com", "https://duckduckgo.com/html/", 200, 2048),
            new NetworkLogEntry(t.AddSeconds(5), "page", "example.com", "https://example.com/a", null, 0),
            new NetworkLogEntry(t.AddSeconds(9), "search", "bing.com", "https://bing.com/search", 503, 100),
        };
        Assert.Equal(new[] { "page", "search" }, NetworkLogView.Purposes(entries));
        var searches = NetworkLogView.Filter(entries, "search");
        Assert.Equal(new[] { "bing.com", "duckduckgo.com" }, searches.Select(e => e.Host));
        Assert.Equal("failed", NetworkLogView.Status(entries[1]));
        var text = NetworkLogView.Format(searches);
        Assert.Equal(2, text.Split('\n').Length);
        Assert.Contains("bing.com\t503", text);
    }
}
