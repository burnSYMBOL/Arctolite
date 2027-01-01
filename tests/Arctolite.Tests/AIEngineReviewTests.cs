using System.Text.Json;
using Arctolite.Core.Apps.AI;
using Xunit;

namespace Arctolite.Tests;

/// <summary>The engine's answer path against <see cref="FakeLlama"/>: saving, stopping, status, budgets, privacy.</summary>
public class AIEngineReviewTests
{
    static async Task<List<AIEvent>> Ask(AIEngine e, long conv, string q, AskOptions o, CancellationToken ct = default, int cancelAfterTokens = -1, CancellationTokenSource? cts = null)
    {
        var list = new List<AIEvent>();
        int tokens = 0;
        try
        {
            await foreach (var ev in e.AskAsync(conv, q, o, ct))
            {
                list.Add(ev);
                if (ev is AIToken && ++tokens == cancelAfterTokens) cts!.Cancel();
            }
        }
        catch (OperationCanceledException) { }
        return list;
    }

    static string Answer(List<AIEvent> events) => string.Concat(events.OfType<AIToken>().Select(t => t.Text));

    [Fact]
    public async Task Fake_server_answers_and_the_answer_is_saved()
    {
        if (!FakeLlama.Supported) return;
        await using var fake = new FakeLlama();
        await using var e = new AIEngine(fake.DataDir, fake.Settings());
        long conv = 0;
        e.ConversationCreated += id => conv = id;
        var ev = await Ask(e, 0, "Hello?", new AskOptions(false));
        Assert.Contains(ev, x => x is AIDone);
        Assert.Equal("Hello there, this is a fine answer.", Answer(ev));
        Assert.Equal(new[] { "user", "assistant" }, e.Store.Messages(conv).Select(m => m.Role));
        Assert.Equal(AIState.Ready, e.Status.State);
    }

    [Fact]
    public async Task A_model_being_loaded_cannot_be_deleted()
    {
        if (!FakeLlama.Supported) return;
        await using var fake = new FakeLlama("gemma3-1b", "qwen3-1.7b");
        await using var e = new AIEngine(fake.DataDir, fake.Settings("qwen3-1.7b"));
        fake.Loading = true;
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var start = e.StartAsync(cts.Token);
        for (int i = 0; i < 100 && e.Status.State != AIState.Starting; i++) await Task.Delay(20);
        Assert.Equal(AIState.Starting, e.Status.State);
        Assert.False(e.DeleteModel("qwen3-1.7b")); // being loaded
        Assert.True(File.Exists(AIEngine.ModelFile(fake.DataDir, ModelCatalog.Find("qwen3-1.7b")!)));
        Assert.True(e.DeleteModel("gemma3-1b")); // not in use
        fake.Loading = false;
        await start.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(e.DeleteModel("qwen3-1.7b")); // running
    }

    [Fact]
    public async Task A_long_pasted_question_with_no_sources_is_cut_to_fit_the_context()
    {
        if (!FakeLlama.Supported) return;
        await using var fake = new FakeLlama();
        var settings = fake.Settings();
        fake.ContextLimit = settings.ContextSize;
        await using var e = new AIEngine(fake.DataDir, settings);
        long conv = 0;
        e.ConversationCreated += id => conv = id;
        var pasted = "Please summarise this: " + string.Join(" ", Enumerable.Range(0, 6000).Select(i => "sentence" + i + " goes here."));
        var ev = await Ask(e, 0, pasted, new AskOptions(false));
        Assert.DoesNotContain(ev, x => x is AIFailed);
        Assert.Contains(ev, x => x is AIDone);
        using var req = JsonDocument.Parse(fake.ChatRequests.Last());
        var user = req.RootElement.GetProperty("messages").EnumerateArray().Last().GetProperty("content").GetString()!;
        Assert.EndsWith(AIEngine.CutNote, user);
        Assert.StartsWith("Please summarise this: sentence0", user);
        // The whole text stays saved as the question.
        Assert.Equal(pasted, e.Store.Messages(conv).First().Text);
    }

    [Fact]
    public async Task A_question_that_fits_is_not_cut()
    {
        if (!FakeLlama.Supported) return;
        await using var fake = new FakeLlama();
        var settings = fake.Settings();
        fake.ContextLimit = settings.ContextSize;
        await using var e = new AIEngine(fake.DataDir, settings);
        var q = "Please summarise this: " + string.Join(" ", Enumerable.Range(0, 100).Select(i => "sentence" + i + " goes here."));
        var ev = await Ask(e, 0, q, new AskOptions(false));
        Assert.Contains(ev, x => x is AIDone);
        Assert.DoesNotContain(AIEngine.CutNote, fake.ChatRequests.Last());
    }

    [Fact]
    public async Task A_stopped_answer_is_not_replayed_when_the_question_is_asked_again()
    {
        if (!FakeLlama.Supported) return;
        await using var fake = new FakeLlama();
        await using var e = new AIEngine(fake.DataDir, fake.Settings());
        long conv = 0;
        e.ConversationCreated += id => conv = id;
        fake.Chat = (_, ct) => FakeLlama.Slow(200, 20, ct);
        using var cts = new CancellationTokenSource();
        await Ask(e, 0, "Tell me about owls", new AskOptions(false), cts.Token, cancelAfterTokens: 3, cts: cts);
        // The stopped part is saved in the background, just after the stream ends.
        for (int i = 0; i < 100 && e.Store.Messages(conv).LastOrDefault()?.Role != "assistant"; i++) await Task.Delay(50);
        Assert.True(e.Store.Messages(conv).Last().Extras.Stopped);

        fake.Chat = (_, _) => FakeLlama.Lines(FakeLlama.Text("Owls are birds of prey."), FakeLlama.Finish("stop", 10, 5));
        var again = await Ask(e, conv, "Tell me about owls", new AskOptions(false));
        Assert.DoesNotContain(again, x => x is AIStep { Stage: "cache" });
        Assert.Equal("Owls are birds of prey.", Answer(again));
    }

    [Fact]
    public async Task Unloading_the_model_during_an_answer_leaves_the_status_stopped_not_failed()
    {
        if (!FakeLlama.Supported) return;
        await using var fake = new FakeLlama();
        await using var e = new AIEngine(fake.DataDir, fake.Settings());
        fake.Chat = (_, ct) => FakeLlama.Slow(30, 20, ct);
        var first = new TaskCompletionSource();
        var ask = Task.Run(async () =>
        {
            await foreach (var ev in e.AskAsync(0, "Tell me a story", new AskOptions(false), CancellationToken.None))
                if (ev is AIToken) first.TrySetResult();
        });
        await first.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await e.StopAsync();
        await ask.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(AIState.Stopped, e.Status.State);
    }

    [Fact]
    public async Task Summaries_of_long_documents_ask_a_thinking_model_not_to_think()
    {
        if (!FakeLlama.Supported) return;
        await using var fake = new FakeLlama("qwen3-1.7b");
        await using var e = new AIEngine(fake.DataDir, fake.Settings("qwen3-1.7b"));
        // Like Qwen3 with its template's default: thinking unless told not to, and 200 tokens are all reasoning.
        fake.Chat = (json, _) => json.Contains("\"enable_thinking\":false")
            ? FakeLlama.Lines(FakeLlama.Text("- Ellery was founded by settlers."), FakeLlama.Finish("stop", 100, 10))
            : FakeLlama.Lines(FakeLlama.Thinking("Let me think about this part..."), FakeLlama.Finish("length", 100, 200));
        var text = string.Join("\n\n", Enumerable.Range(1, 400).Select(i => $"Section {i}. The river town of Ellery{i} was founded in {1700 + i} by settlers who grew barley and kept bees, and traded salt and wool."));
        await Ask(e, 0, "Summarize this document.", new AskOptions(false, new[] { new AIDocument("/tmp/history.txt", "History", text) }) { Incognito = true });
        Assert.Contains("Ellery was founded by settlers", e.LastPrompt!.Last().Content);
    }

    [Fact]
    public async Task Thinking_that_uses_the_whole_budget_fails_instead_of_saving_an_empty_answer()
    {
        if (!FakeLlama.Supported) return;
        await using var fake = new FakeLlama("qwen3-1.7b");
        var s = fake.Settings("qwen3-1.7b");
        s.Thinking = true;
        await using var e = new AIEngine(fake.DataDir, s);
        long conv = 0;
        e.ConversationCreated += id => conv = id;
        fake.Chat = (_, _) => FakeLlama.Lines(FakeLlama.Thinking("Hmm, first consider..."), FakeLlama.Thinking(" and then..."), FakeLlama.Finish("length", 100, 1536));
        var ev = await Ask(e, 0, "A hard puzzle?", new AskOptions(false));
        Assert.Contains(ev, x => x is AIFailed);
        Assert.DoesNotContain(ev, x => x is AIDone);
        Assert.DoesNotContain(e.Store.Messages(conv), m => m.Role == "assistant" && m.Text.Trim().Length == 0);
    }

    static AIEngine WithPages(FakeLlama fake, FakeHandler handler, IEnumerable<ISearchProvider>? providers = null) =>
        new(fake.DataDir, fake.Settings(), handler, providers);

    const string Article = "<html><head><title>Owl facts</title></head><body><article><h1>Owl facts</h1>" +
        "<p>Owls are birds of prey that hunt mostly at night. They have large eyes and can turn their heads a long way round.</p>" +
        "<p>There are about two hundred species of owl, living on every continent except Antarctica, from deserts to forests.</p>" +
        "<p>Their soft feathers let them fly almost silently, which helps them catch mice, voles and insects in the dark.</p></article></body></html>";

    static long Rows(string dataDir, string table)
    {
        using var db = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={Path.Combine(dataDir, "ai.db")};Pooling=False");
        db.Open();
        using var c = db.CreateCommand();
        c.CommandText = $"SELECT count(*) FROM {table}";
        return (long)c.ExecuteScalar()!;
    }

    sealed class OneHitProvider : ISearchProvider
    {
        public SearchProviderKind Kind => SearchProviderKind.DuckDuckGo;
        public bool IsAvailable => true;
        public TimeSpan MinInterval => TimeSpan.Zero;
        public Task<ProviderResult> SearchAsync(string query, int max, SearchContext ctx, CancellationToken ct) =>
            Task.FromResult(new ProviderResult(new[] { new SearchHit("Owl facts", "https://owls.example.org/facts", "Owls are birds of prey.", SearchProviderKind.DuckDuckGo, 1) }, SearchOutcome.Ok));
    }

    [Fact]
    public async Task A_private_chat_leaves_no_search_or_page_in_the_cache()
    {
        if (!FakeLlama.Supported) return;
        await using var fake = new FakeLlama();
        var handler = new FakeHandler();
        handler.Routes["owls.example.org"] = _ => FakeHandler.Html(Article);
        await using (var e = WithPages(fake, handler, new ISearchProvider[] { new OneHitProvider() }))
        {
            await Ask(e, 0, "my secret question about owls", new AskOptions(true) { Incognito = true });
            await Ask(e, 0, "summarise https://owls.example.org/facts", new AskOptions(false) { Incognito = true });
            Assert.Contains(handler.Requests, h => h == "owls.example.org");
        }
        Assert.Equal(0, Rows(fake.DataDir, "search_cache"));
        Assert.Equal(0, Rows(fake.DataDir, "page_cache"));
        Assert.Equal(0, Rows(fake.DataDir, "messages"));
    }

    [Fact]
    public async Task The_site_tool_reads_through_the_engines_logged_page_client()
    {
        if (!FakeLlama.Supported) return;
        await using var fake = new FakeLlama();
        var handler = new FakeHandler();
        handler.Routes["owls.example.org"] = _ => FakeHandler.Html(Article);
        await using var e = WithPages(fake, handler);
        // Long enough that the address isn't read as "the page to answer about": only the tool fetches it.
        var ev = await Ask(e, 0, "what is the page title and the open graph description shown for this site please, at https://owls.example.org/facts", new AskOptions(false) { Incognito = true });
        Assert.Contains(ev, x => x is AIToolResult { Output.ToolKey: "site" });
        Assert.Contains(handler.Requests, h => h == "owls.example.org");
        Assert.Contains(e.NetworkLog, x => x.Host == "owls.example.org");
    }

    [Fact]
    public async Task A_summary_survives_the_model_being_unloaded_between_its_parts()
    {
        if (!FakeLlama.Supported) return;
        await using var fake = new FakeLlama();
        await using var e = new AIEngine(fake.DataDir, fake.Settings());
        int summaries = 0;
        fake.Chat = (json, _) =>
        {
            if (json.Contains("You summarise one part") && ++summaries == 1)
                Task.Run(() => e.StopAsync()); // unloaded (idle timer, settings) after the first part
            return FakeLlama.Lines(FakeLlama.Text("- A point about Ellery."), FakeLlama.Finish("stop", 100, 10));
        };
        var text = string.Join("\n\n", Enumerable.Range(1, 400).Select(i => $"Section {i}. The river town of Ellery{i} was founded in {1700 + i} by settlers who grew barley and kept bees, and traded salt and wool."));
        var ev = await Ask(e, 0, "Summarize this document.", new AskOptions(false, new[] { new AIDocument("/tmp/history.txt", "History", text) }) { Incognito = true });
        Assert.DoesNotContain(ev, x => x is AIFailed);
        Assert.Contains(ev, x => x is AIDone);
    }

    [Fact]
    public async Task Regenerate_without_pictures_sends_the_questions_saved_pictures_again()
    {
        if (!FakeLlama.Supported) return;
        await using var fake = new FakeLlama("gemma3-4b");
        File.WriteAllText(AIEngine.ProjectorFile(fake.DataDir, ModelCatalog.Find("gemma3-4b")!)!, "gguf");
        await using var e = new AIEngine(fake.DataDir, fake.Settings("gemma3-4b"));
        long conv = 0;
        e.ConversationCreated += id => conv = id;
        var png = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3 };
        await Ask(e, 0, "What is in this picture?", new AskOptions(false) { Images = new[] { new AIImage("cat.png", png, "image/png") } });
        static int Pictures(string json)
        {
            using var doc = JsonDocument.Parse(json);
            var c = doc.RootElement.GetProperty("messages").EnumerateArray().Last().GetProperty("content");
            return c.ValueKind == JsonValueKind.Array ? c.EnumerateArray().Count(x => x.GetProperty("type").GetString() == "image_url") : 0;
        }
        Assert.Equal(1, Pictures(fake.ChatRequests.Last()));

        var ev = await Ask(e, conv, "What is in this picture?", new AskOptions(false, null, Regenerate: true));
        Assert.Contains(ev, x => x is AIDone);
        Assert.Equal(2, fake.ChatRequests.Count);
        Assert.Equal(1, Pictures(fake.ChatRequests.Last()));
        // The question is still saved once, with its one picture.
        var q = Assert.Single(e.Store.Messages(conv), m => m.Role == "user");
        Assert.Single(q.Extras.ImagePaths!);

        // A picture that's gone is skipped (the question is answered without it).
        File.Delete(q.Extras.ImagePaths![0]);
        ev = await Ask(e, conv, "What is in this picture?", new AskOptions(false, null, Regenerate: true));
        Assert.Contains(ev, x => x is AIDone);
        Assert.Equal(0, Pictures(fake.ChatRequests.Last()));
    }

    [Fact]
    public async Task Pictures_are_counted_in_the_prompt_budget()
    {
        if (!FakeLlama.Supported) return;
        await using var fake = new FakeLlama("gemma3-4b");
        var vision = AIEngine.ProjectorFile(fake.DataDir, ModelCatalog.Find("gemma3-4b")!)!;
        File.WriteAllText(vision, "gguf");
        await using var e = new AIEngine(fake.DataDir, fake.Settings("gemma3-4b"));
        var docs = Enumerable.Range(1, 10).Select(k => new AIDocument($"/tmp/town{k}.txt", $"Town {k}", string.Join("\n\n", Enumerable.Range(1, 40).Select(i =>
            $"Section {i}. The river town of Ellery{k} was founded in {1700 + i} by settlers who grew barley and kept bees. Its mayor Ana Pell{i} built a stone bridge of {i * 3} arches and a school for {i * 20} children; trade with the coast brought salt, wool and iron tools.")))).ToArray();
        var png = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3 };
        var images = Enumerable.Range(0, 4).Select(i => new AIImage($"p{i}.png", png, "image/png")).ToArray();
        await Ask(e, 0, "Which town's bridge and school look like these pictures?", new AskOptions(false, docs) { Images = images, Incognito = true });

        using var req = JsonDocument.Parse(fake.ChatRequests.Last());
        int maxTokens = req.RootElement.GetProperty("max_tokens").GetInt32();
        int text = 0;
        foreach (var m in req.RootElement.GetProperty("messages").EnumerateArray())
        {
            var c = m.GetProperty("content");
            text += AIText.EstimateTokens(c.ValueKind == JsonValueKind.String ? c.GetString() : c[0].GetProperty("text").GetString()) + 5;
        }
        // The text, the pictures (about 260 tokens each) and room for an answer of a useful length fit the 4K context.
        Assert.True(text + 4 * 260 + maxTokens <= 4096, $"text {text} + pictures {4 * 260} + answer {maxTokens} > 4096");
        Assert.True(maxTokens >= 256, $"only {maxTokens} tokens left for the answer");
    }
}
