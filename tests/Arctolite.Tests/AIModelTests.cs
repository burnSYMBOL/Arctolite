using System.Text;
using System.Text.Json;
using Arctolite.Core.Apps.AI;

namespace Arctolite.Tests;

/// <summary>The model side of Arctolite AI 2.2: arguments, requests, reasoning chunks, model choice, follow-ups, battery.</summary>
public class AIModelTests
{
    static List<string> Args(LlamaOptions o) => o.Arguments(1234).ToList();
    static string Arg(List<string> a, string flag) => a[a.IndexOf(flag) + 1];
    static readonly LlamaOptions Plain = new("llama-server", "m.gguf", 4096, 4, false);

    [Fact]
    public void Arguments_plain_have_reasoning_format_and_no_optional_parts()
    {
        var a = Args(Plain);
        Assert.Equal("deepseek", Arg(a, "--reasoning-format"));
        Assert.Equal("auto", Arg(a, "-fa"));
        Assert.DoesNotContain("--mmproj", a);
        Assert.DoesNotContain("-md", a);
        Assert.DoesNotContain("-ctk", a);
        Assert.Contains("--no-webui", a);
        Assert.Equal("127.0.0.1", Arg(a, "--host"));
    }

    [Fact]
    public void Arguments_compact_memory_quantises_k_and_v_only_when_asked_with_flash_attention_on()
    {
        var a = Args(Plain with { CompactCache = true });
        Assert.Equal("q8_0", Arg(a, "-ctk"));
        Assert.DoesNotContain("-ctv", a);
        Assert.Equal("auto", Arg(a, "-fa"));
        var big = Args(Plain with { CompactCache = true, CompactV = true, ContextSize = 8192 });
        Assert.Equal("q8_0", Arg(big, "-ctk"));
        Assert.Equal("q8_0", Arg(big, "-ctv"));
        Assert.Equal("on", Arg(big, "-fa"));
        Assert.Single(big, x => x == "-fa");
        Assert.DoesNotContain("-ctk", Args(Plain with { ContextSize = 8192 }));

        Assert.True(AIEngine.CompactVFor(true, 8192, "qwen3-1.7b"));
        Assert.False(AIEngine.CompactVFor(true, 4096, "qwen3-1.7b"));
        Assert.False(AIEngine.CompactVFor(true, 8192, "gemma3-4b"));
        Assert.False(AIEngine.CompactVFor(false, 8192, "qwen3-1.7b"));
        Assert.True(AIEngine.CompactVFor(true, 16384, "custom"));
    }

    [Fact]
    public void Arguments_vision_and_draft()
    {
        var v = Args(Plain with { Projector = "p.gguf" });
        Assert.Equal("p.gguf", Arg(v, "--mmproj"));
        Assert.Contains("--no-mmproj-offload", v); // CPU: the projector stays on the processor
        Assert.DoesNotContain("--no-mmproj-offload", Args(Plain with { Projector = "p.gguf", UseGpu = true }));

        var d = Args(Plain with { DraftModel = "small.gguf" });
        Assert.Equal("small.gguf", Arg(d, "-md"));
        Assert.Equal("draft-simple", Arg(d, "--spec-type"));
        Assert.Equal("8", Arg(d, "--spec-draft-n-max"));
        Assert.Equal("1", Arg(d, "--spec-draft-n-min"));
        Assert.Equal("0", Arg(d, "-ngld"));
        Assert.DoesNotContain("-ctkd", d);
        Assert.Equal("99", Arg(Args(Plain with { DraftModel = "s", UseGpu = true }), "-ngld"));
        var dc = Args(Plain with { DraftModel = "s", CompactCache = true });
        Assert.Equal("q8_0", Arg(dc, "-ctkd"));
        Assert.DoesNotContain("-ctvd", dc);
        Assert.Equal("q8_0", Arg(Args(Plain with { DraftModel = "s", CompactCache = true, CompactV = true }), "-ctvd"));
    }

    [Fact]
    public void Arguments_never_carry_the_key_and_options_compare_by_value()
    {
        var o = Plain with { FixedPort = 8790, ApiKey = "secret" };
        Assert.DoesNotContain("secret", o.Arguments(8790));
        Assert.Equal(o, Plain with { FixedPort = 8790, ApiKey = "secret" });
        Assert.NotEqual(Plain, Plain with { Projector = "p" });
        Assert.NotEqual(Plain, Plain with { CompactCache = true });
    }

    [Fact]
    public void Saver_threads_are_half_the_cores_at_least_two()
    {
        Assert.Equal(2, LlamaOptions.SaverThreads(4, 4));
        Assert.Equal(2, LlamaOptions.SaverThreads(2, 2));
        Assert.Equal(3, LlamaOptions.SaverThreads(6, 6));
        Assert.Equal(1, LlamaOptions.SaverThreads(8, 1)); // never more than the user's own choice
        Assert.Equal(5, LlamaOptions.SaverThreads(10, 8));
    }

    [Fact]
    public void Battery_decision()
    {
        Assert.False(SystemUsage.BatterySaverOn(BatteryMode.Off, true));
        Assert.True(SystemUsage.BatterySaverOn(BatteryMode.Always, false));
        Assert.True(SystemUsage.BatterySaverOn(BatteryMode.Auto, true));
        Assert.False(SystemUsage.BatterySaverOn(BatteryMode.Auto, false));
        Assert.True(SystemUsage.ParsePmset("Now drawing from 'Battery Power'\n -InternalBattery-0 (id=1)\t80%; discharging"));
        Assert.False(SystemUsage.ParsePmset("Now drawing from 'AC Power'\n -InternalBattery-0 (id=1)\t100%; charged"));
        Assert.False(SystemUsage.ParsePmset(null));
    }

    [Fact]
    public void Request_with_images_thinking_and_prefill()
    {
        var img = new AIImage("cat.png", new byte[] { 1, 2, 3 }, "image/png");
        var msgs = AIEngine.AttachImages(new[] { new ChatMessage("system", "s"), new ChatMessage("user", "old"), new ChatMessage("assistant", "a"), new ChatMessage("user", "what is this?") }, new[] { img });
        Assert.Null(msgs[1].Images);
        var json = LlamaServer.ChatRequestJson(msgs.Append(new ChatMessage("assistant", "It is")).ToList(), new ChatSettings(500, 0.4) { EnableThinking = false });
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var m = root.GetProperty("messages");
        Assert.Equal(JsonValueKind.String, m[1].GetProperty("content").ValueKind);
        var parts = m[3].GetProperty("content");
        Assert.Equal("text", parts[0].GetProperty("type").GetString());
        Assert.Equal("what is this?", parts[0].GetProperty("text").GetString());
        Assert.Equal("image_url", parts[1].GetProperty("type").GetString());
        Assert.Equal("data:image/png;base64,AQID", parts[1].GetProperty("image_url").GetProperty("url").GetString());
        // Prefill: the last message is the assistant's text so far.
        Assert.Equal("assistant", m[4].GetProperty("role").GetString());
        Assert.Equal("It is", m[4].GetProperty("content").GetString());
        Assert.False(root.GetProperty("chat_template_kwargs").GetProperty("enable_thinking").GetBoolean());
        Assert.True(root.GetProperty("cache_prompt").GetBoolean());

        using var plain = JsonDocument.Parse(LlamaServer.ChatRequestJson(new[] { new ChatMessage("user", "q") }, 100, 0.4));
        Assert.False(plain.RootElement.TryGetProperty("chat_template_kwargs", out _));
        Assert.True(plain.RootElement.TryGetProperty("dry_multiplier", out _));
        using var bench = JsonDocument.Parse(LlamaServer.ChatRequestJson(new[] { new ChatMessage("user", "q") }, new ChatSettings(64, 0) { CachePrompt = false, Dry = false, EnableThinking = true }));
        Assert.False(bench.RootElement.GetProperty("cache_prompt").GetBoolean());
        Assert.False(bench.RootElement.TryGetProperty("dry_multiplier", out _));
        Assert.True(bench.RootElement.GetProperty("chat_template_kwargs").GetProperty("enable_thinking").GetBoolean());
    }

    [Fact]
    public void Chunks_with_reasoning_content()
    {
        var c = LlamaServer.ParseChunk("{\"choices\":[{\"delta\":{\"reasoning_content\":\"Let me think\"}}]}")!;
        Assert.Equal("Let me think", c.Thinking);
        Assert.Null(c.Text);
        var both = LlamaServer.ParseChunk("{\"choices\":[{\"delta\":{\"reasoning_content\":\"x\",\"content\":\"y\"}}]}")!;
        Assert.Equal(("x", "y"), (both.Thinking, both.Text));
        var nulls = LlamaServer.ParseChunk("{\"choices\":[{\"delta\":{\"reasoning_content\":null,\"content\":\"Hi\"}}]}")!;
        Assert.Null(nulls.Thinking);
        Assert.Equal("Hi", nulls.Text);
        Assert.Null(LlamaServer.ParseChunk("{\"choices\":[{\"delta\":{\"reasoning_content\":\"\"}}]}"));
        var last = LlamaServer.ParseChunk("{\"choices\":[],\"timings\":{\"prompt_n\":300,\"predicted_n\":64,\"prompt_per_second\":512.5,\"predicted_per_second\":40.25}}")!;
        Assert.Equal(512.5, last.PromptTokensPerSecond);
        Assert.Equal(40.25, last.TokensPerSecond);
    }

    [Fact]
    public void Follow_up_lines_are_cleaned()
    {
        var q = AIEngine.ParseFollowUps("Here are three follow-up questions:\n1. Why does the sky turn red at sunset?\n2) What is Rayleigh scattering?\n- \"Is the sky blue on Mars?\"\n4. One more question?");
        Assert.Equal(new[] { "Why does the sky turn red at sunset?", "What is Rayleigh scattering?", "Is the sky blue on Mars?" }, q);
        Assert.Empty(AIEngine.ParseFollowUps("No questions here.\n\n"));
        Assert.Single(AIEngine.ParseFollowUps("* **How long does it take?**\n* How long does it take?"));
        var p = AIEngine.FollowUpPrompt("Why?", "Because [1] of light [2].");
        Assert.DoesNotContain("[1]", p[1].Content);
    }

    [Fact]
    public void Thinking_and_length_choices()
    {
        Assert.Equal((null, false), AIEngine.ThinkingFor(ThinkingSupport.None, true, true));
        Assert.Equal((true, true), AIEngine.ThinkingFor(ThinkingSupport.Optional, null, true));
        Assert.Equal((false, false), AIEngine.ThinkingFor(ThinkingSupport.Optional, false, true));
        Assert.Equal((true, true), AIEngine.ThinkingFor(ThinkingSupport.Optional, true, false));
        Assert.Equal((null, true), AIEngine.ThinkingFor(ThinkingSupport.Always, false, false));

        Assert.Equal(256, AIEngine.MaxTokensFor(AnswerLength.Short, 768, false));
        Assert.Equal(768, AIEngine.MaxTokensFor(AnswerLength.Normal, 768, false));
        Assert.Equal(1152, AIEngine.MaxTokensFor(AnswerLength.Detailed, 768, false));
        Assert.Equal(768 + 1536, AIEngine.MaxTokensFor(AnswerLength.Normal, 768, true));
        Assert.Equal(256 + 1024, AIEngine.MaxTokensFor(AnswerLength.Short, 768, true));
    }

    [Fact]
    public void Images_are_checked()
    {
        Assert.Null(AIEngine.CheckImages(null));
        Assert.Null(AIEngine.CheckImages(new[] { new AIImage("a.jpg", new byte[10], "image/jpeg") }));
        Assert.Contains("too big", AIEngine.CheckImages(new[] { new AIImage("a.jpg", new byte[AIEngine.MaxImageBytes + 1], "image/jpeg") }));
        Assert.Contains("isn't a picture", AIEngine.CheckImages(new[] { new AIImage("a.svg", new byte[10], "image/svg+xml") }));
        Assert.Contains("isn't a picture", AIEngine.CheckImages(new[] { new AIImage("a.pdf", new byte[10], "application/pdf") }));
        Assert.Contains("at most", AIEngine.CheckImages(Enumerable.Range(0, 5).Select(i => new AIImage($"{i}.png", new byte[1], "image/png")).ToList()));
        Assert.Equal("It was", AIEngine.WithoutStoppedMark("It was" + AIEngine.StoppedMark));
    }

    [Fact]
    public void Model_selection_override_custom_and_vision()
    {
        const string dir = "/data";
        var gemma4 = ModelCatalog.Find("gemma3-4b")!;
        var qwen = ModelCatalog.Find("qwen3-1.7b")!;
        var all = new HashSet<string> { AIEngine.ModelFile(dir, ModelCatalog.Default), AIEngine.ModelFile(dir, qwen), AIEngine.ModelFile(dir, gemma4), AIEngine.ProjectorFile(dir, gemma4)!, "/my/custom.gguf" };
        bool Has(string p) => all.Contains(p);

        var s = new AISettings { ModelKey = "qwen3-1.7b" };
        Assert.Equal("qwen3-1.7b", AIEngine.ChooseModel(s, null, false, dir, Has, out _)!.Key);
        Assert.Equal("gemma3-1b", AIEngine.ChooseModel(new AISettings { ModelKey = "nope" }, null, false, dir, Has, out _)!.Key);
        // The override wins over the settings and a custom model.
        var custom = new AISettings { ModelKey = "qwen3-1.7b", CustomModelPath = "/my/custom.gguf" };
        var c = AIEngine.ChooseModel(custom, null, false, dir, Has, out _)!;
        Assert.Equal(("custom", "custom", "/my/custom.gguf"), (c.Key, c.Name, c.Path));
        Assert.Equal("gemma3-1b", AIEngine.ChooseModel(custom, "gemma3-1b", false, dir, Has, out _)!.Key);
        // A custom path that doesn't exist falls back to the catalog model.
        Assert.Equal("qwen3-1.7b", AIEngine.ChooseModel(new AISettings { ModelKey = "qwen3-1.7b", CustomModelPath = "/gone.gguf" }, null, false, dir, Has, out _)!.Key);
        // An override that isn't downloaded is an error, not a silent fallback.
        Assert.Null(AIEngine.ChooseModel(s, "qwen3-4b-instruct", false, dir, Has, out var err));
        Assert.Contains("isn't downloaded", err);
        Assert.Null(AIEngine.ChooseModel(s, "bogus", false, dir, Has, out err));

        // Pictures: switch to the vision model with its projector.
        var v = AIEngine.ChooseModel(s, null, true, dir, Has, out _)!;
        Assert.Equal("gemma3-4b", v.Key);
        Assert.Equal(AIEngine.ProjectorFile(dir, gemma4), v.Projector);
        Assert.Null(AIEngine.ChooseModel(s, null, false, dir, Has, out _)!.Projector);
        // No projector downloaded: a clear message naming what to download.
        all.Remove(AIEngine.ProjectorFile(dir, gemma4)!);
        Assert.Null(AIEngine.ChooseModel(s, null, true, dir, Has, out err));
        Assert.Contains("Download Gemma 3 4B with vision in Models", err);
        Assert.Contains("can't look at pictures", err);
        Assert.Null(AIEngine.ChooseModel(new AISettings { ModelKey = "gemma3-4b" }, null, true, dir, Has, out err));
        Assert.Contains("needs its vision part", err);
    }

    static string TempDir() => Directory.CreateTempSubdirectory("ai-models").FullName;

    [Fact]
    public async Task Engine_model_files_install_state_and_delete()
    {
        var dir = TempDir();
        try
        {
            var s = new AISettings { ModelKey = "qwen3-1.7b" };
            await using var engine = new AIEngine(dir, s, new HttpClient(new FakeHandler()), Array.Empty<ISearchProvider>());
            var qwen = ModelCatalog.Find("qwen3-1.7b")!;
            Assert.Same(qwen, engine.CurrentModel);
            Assert.Equal(ModelCatalog.All.Count, ((IAIEngine)engine).Models.Count);
            Assert.False(engine.IsModelInstalled("qwen3-1.7b"));
            Directory.CreateDirectory(Path.Combine(dir, "models"));
            File.WriteAllBytes(AIEngine.ModelFile(dir, qwen), new byte[1000]);
            File.WriteAllBytes(AIEngine.ModelFile(dir, qwen) + ".part", new byte[24]);
            Assert.True(engine.IsModelInstalled("qwen3-1.7b"));
            Assert.True(engine.IsModelInstalled("qwen3-1.7b", withVision: true) == false); // no vision part exists for it
            Assert.Equal(1024, engine.ModelBytesOnDisk("qwen3-1.7b"));
            Assert.True(engine.DeleteModel("qwen3-1.7b"));
            Assert.False(engine.IsModelInstalled("qwen3-1.7b"));
            Assert.Equal(0, engine.ModelBytesOnDisk("qwen3-1.7b"));
            Assert.False(engine.DeleteModel("qwen3-1.7b"));
            Assert.Equal(AIDownloads.RuntimeFor(false)!.Size + qwen.File.Size, AIEngine.DownloadSizeBytes(s));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task Offline_downloads_fail_with_a_clear_message()
    {
        var dir = TempDir();
        try
        {
            var handler = new FakeHandler();
            await using var engine = new AIEngine(dir, new AISettings { Offline = true }, new HttpClient(handler), Array.Empty<ISearchProvider>());
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => engine.DownloadModelAsync("qwen3-1.7b", false, null, CancellationToken.None));
            Assert.Contains("offline", ex.Message);
            await Assert.ThrowsAsync<InvalidOperationException>(() => engine.InstallAndStartAsync(null, CancellationToken.None));
            Assert.Empty(handler.Requests);
        }
        finally { Directory.Delete(dir, true); }
    }

    static async Task<List<AIEvent>> Collect(IAsyncEnumerable<AIEvent> events)
    {
        var list = new List<AIEvent>();
        await foreach (var e in events) list.Add(e);
        return list;
    }

    [Fact]
    public async Task Picture_without_a_vision_model_fails_before_anything_is_saved()
    {
        var dir = TempDir();
        try
        {
            await using var engine = new AIEngine(dir, new AISettings(), new HttpClient(new FakeHandler()), Array.Empty<ISearchProvider>());
            long created = 0;
            engine.ConversationCreated += id => created = id;
            var img = new AIImage("a.png", new byte[] { 1 }, "image/png");
            var events = await Collect(engine.AskAsync(0, "What is this?", new AskOptions(false) { Images = new[] { img } }, CancellationToken.None));
            var f = Assert.IsType<AIFailed>(Assert.Single(events));
            Assert.Contains("Gemma 3 4B with vision", f.Message);
            Assert.Equal(0, created);
            Assert.Empty(engine.Store.Conversations());
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task Incognito_creates_and_saves_nothing()
    {
        var dir = TempDir();
        try
        {
            await using var engine = new AIEngine(dir, new AISettings(), new HttpClient(new FakeHandler()), Array.Empty<ISearchProvider>());
            bool created = false;
            engine.ConversationCreated += _ => created = true;
            var doc = new AIDocument(Path.Combine(dir, "secret.txt"), "secret", "a private note about the budget");
            var history = new[] { new AIMessage(0, "user", "hi", Array.Empty<AISource>(), DateTimeOffset.Now), new AIMessage(0, "assistant", "hello", Array.Empty<AISource>(), DateTimeOffset.Now) };
            var events = await Collect(engine.AskAsync(0, "What does it say?", new AskOptions(false, new[] { doc }) { Incognito = true, History = history }, CancellationToken.None));
            Assert.IsType<AIFailed>(events[^1]); // not installed here, but nothing may be stored on the way
            Assert.False(created);
            Assert.Empty(engine.Store.Conversations());
            Assert.Null(engine.Database.GetDocument(doc.Path));
            // Continue with nothing to continue.
            events = await Collect(engine.AskAsync(0, "", new AskOptions(false) { Continue = true }, CancellationToken.None));
            Assert.Contains("no answer to continue", Assert.IsType<AIFailed>(Assert.Single(events)).Message);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task Store_updates_message_text_and_search_follows()
    {
        var dir = TempDir();
        try
        {
            using var store = new AIStore(Path.Combine(dir, "ai.db"));
            long c = store.CreateConversation("t");
            long id = store.AddMessage(c, "assistant", "The planets are Mercury" + AIEngine.StoppedMark);
            store.UpdateMessageText(id, "The planets are Mercury, Venus and Neptune");
            Assert.Equal("The planets are Mercury, Venus and Neptune", store.Messages(c).Single().Text);
            Assert.Single(store.Search("Neptune"));
            await Task.CompletedTask;
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Clone_copies_every_setting()
    {
        var s = new AISettings { ModelKey = "qwen3-1.7b", Thinking = true, CompactMemory = false, LocalApiPort = 9000, SystemPrompt = "x" };
        var c = typeof(AIEngine).GetMethod("Clone", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.Invoke(null, new object[] { s }) as AISettings;
        Assert.NotSame(s, c);
        Assert.Equal(JsonSerializer.Serialize(s), JsonSerializer.Serialize(c));
    }
}
