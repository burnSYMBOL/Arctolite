using System.Text.Json;
using Arctolite.Core.Apps.AI;
using Xunit;

namespace Arctolite.Tests;

/// <summary>3.19 AI: the graphics chip chosen automatically, and the fixed system prompt kept processed (prompt cache).</summary>
public class V319AIGpuTests
{
    const long GB = 1L << 30;
    const long Model1B = 806_058_240;

    static GpuAdapter Iris => new("Intel(R) Iris(R) Xe Graphics", GpuSelection.Intel, 0x9A49, 128L << 20, 8 * GB, false);

    [Fact]
    public void Iris_Xe_Arc_and_UHD_are_worth_trying_old_HD_and_software_adapters_are_not()
    {
        Assert.True(GpuSelection.Capable(Iris, Model1B));
        Assert.True(GpuSelection.Capable(Iris with { Description = "Intel(R) Arc(TM) A370M Graphics" }, Model1B));
        Assert.True(GpuSelection.Capable(Iris with { Description = "Intel(R) UHD Graphics 620" }, Model1B));
        Assert.True(GpuSelection.Capable(Iris with { Description = "Intel(R) Graphics" }, Model1B)); // Core Ultra
        Assert.False(GpuSelection.Capable(Iris with { Description = "Intel(R) HD Graphics 520" }, Model1B));
        Assert.False(GpuSelection.Capable(new GpuAdapter("Microsoft Basic Render Driver", GpuSelection.Microsoft, 0x8C, 0, 8 * GB, true), Model1B));
        Assert.False(GpuSelection.Capable(Iris with { Software = true }, Model1B));
        Assert.True(GpuSelection.Capable(new GpuAdapter("NVIDIA GeForce RTX 3050 Laptop GPU", GpuSelection.Nvidia, 0x25A2, 4 * GB, 8 * GB, false), Model1B));
        Assert.True(GpuSelection.Capable(new GpuAdapter("AMD Radeon(TM) Graphics", GpuSelection.Amd, 0x1638, 512L << 20, 8 * GB, false), Model1B));
    }

    [Fact]
    public void Too_little_graphics_memory_for_the_model_is_not_capable()
    {
        Assert.False(GpuSelection.Capable(Iris with { DedicatedBytes = 0, SharedBytes = 1 * GB }, Model1B));
        Assert.True(GpuSelection.Capable(Iris with { DedicatedBytes = 0, SharedBytes = 2 * GB }, Model1B));
    }

    [Fact]
    public void No_Vulkan_loader_means_no_candidate_and_a_dedicated_GPU_is_preferred()
    {
        var nvidia = new GpuAdapter("NVIDIA GeForce RTX 3050 Laptop GPU", GpuSelection.Nvidia, 0x25A2, 4 * GB, 8 * GB, false);
        var basic = new GpuAdapter("Microsoft Basic Render Driver", GpuSelection.Microsoft, 0x8C, 0, 8 * GB, true);
        Assert.Null(GpuSelection.Candidate(new[] { Iris }, vulkanLoader: false, Model1B));
        Assert.Equal(Iris, GpuSelection.Candidate(new[] { basic, Iris }, true, Model1B));
        Assert.Equal(nvidia, GpuSelection.Candidate(new[] { Iris, nvidia, basic }, true, Model1B));
        Assert.Null(GpuSelection.Candidate(new[] { basic }, true, Model1B));
    }

    [Fact]
    public void List_devices_output_is_parsed_and_software_or_small_devices_are_skipped()
    {
        var output = "load_backend: loaded Vulkan backend from C:\\x\\ggml-vulkan.dll\r\nggml_vulkan: Found 2 Vulkan devices:\r\n" +
            "Available devices:\r\n  Vulkan0: Intel(R) Iris(R) Xe Graphics (8079 MiB, 7600 MiB free)\r\n  Vulkan1: llvmpipe (LLVM 15.0.7, 256 bits) (16000 MiB, 16000 MiB free)\r\n";
        var devices = GpuSelection.ParseListDevices(output);
        Assert.Equal(2, devices.Count);
        Assert.Equal(new VulkanDevice("Vulkan0", "Intel(R) Iris(R) Xe Graphics", 8079, 7600), devices[0]);
        Assert.Equal("llvmpipe (LLVM 15.0.7, 256 bits)", devices[1].Description);
        Assert.Equal("Vulkan0", GpuSelection.UsableDevice(devices, Model1B)!.Name);
        Assert.Null(GpuSelection.UsableDevice(new[] { devices[1] }, Model1B));
        Assert.Null(GpuSelection.UsableDevice(new[] { devices[0] with { TotalMiB = 512 } }, Model1B));
        Assert.Empty(GpuSelection.ParseListDevices("Available devices:\n  (none)\n"));
    }

    [Fact]
    public void The_graphics_chip_wins_only_when_it_is_at_least_1_2x_faster_per_answer()
    {
        var cpu = new BenchmarkResult(false, 60, 15, null); // 1200/60 + 250/15 = 36.7 s
        Assert.True(ProcessorChoice.GpuWins(cpu, new BenchmarkResult(true, 300, 15, null)));  // 20.7 s: reading counts too
        Assert.False(ProcessorChoice.GpuWins(cpu, new BenchmarkResult(true, 66, 16, null)));  // 33.8 s: under 1.2×
        double c = ProcessorChoice.AnswerSeconds(60, 15)!.Value;
        // Exactly 1.2× faster: chosen.
        Assert.True(ProcessorChoice.GpuWins(cpu, new BenchmarkResult(true, 1200 / (c / 1.201 / 2), 250 / (c / 1.201 / 2), null)));
        Assert.False(ProcessorChoice.GpuWins(cpu, new BenchmarkResult(true, 1200 / (c / 1.19 / 2), 250 / (c / 1.19 / 2), null)));
        Assert.False(ProcessorChoice.GpuWins(cpu, new BenchmarkResult(true, 500, 50, "vk::DeviceLostError")));
        Assert.False(ProcessorChoice.GpuWins(null, new BenchmarkResult(true, 500, 50, null)));
        Assert.False(ProcessorChoice.GpuWins(cpu, null));
    }

    [Fact]
    public void The_setting_overrides_and_Automatic_needs_a_current_decision_and_the_Vulkan_build()
    {
        var st = new AccelState { Build = AIDownloads.LlamaBuild, GpuCapable = true };
        st.Record("gemma3-1b|m.gguf", new BenchmarkResult(false, 60, 15, null), new BenchmarkResult(true, 300, 25, null), DateTimeOffset.UtcNow);
        Assert.True(ProcessorChoice.UseGpu(AIProcessor.Automatic, st, "gemma3-1b|m.gguf", vulkanInstalled: true));
        Assert.False(ProcessorChoice.UseGpu(AIProcessor.Automatic, st, "gemma3-1b|m.gguf", vulkanInstalled: false));
        Assert.False(ProcessorChoice.UseGpu(AIProcessor.Automatic, st, "qwen3|q.gguf", true)); // another model: not measured
        Assert.False(ProcessorChoice.UseGpu(AIProcessor.Processor, st, "gemma3-1b|m.gguf", true));
        Assert.True(ProcessorChoice.UseGpu(AIProcessor.GraphicsChip, new AccelState(), "x", false));
        st.Build = "b1";
        Assert.False(ProcessorChoice.UseGpu(AIProcessor.Automatic, st, "gemma3-1b|m.gguf", true)); // checked with another llama.cpp
    }

    [Fact]
    public void A_graphics_chip_failure_is_remembered_and_checks_happen_once()
    {
        var st = new AccelState();
        Assert.True(st.NeedsCheck("m"));
        st.Build = AIDownloads.LlamaBuild;
        st.GpuCapable = false;
        Assert.False(st.NeedsCheck("m")); // no capable chip: never again for this build
        st.GpuCapable = true;
        Assert.True(st.NeedsCheck("m")); // capable but not measured
        st.Record("m", new BenchmarkResult(false, 60, 15, null), new BenchmarkResult(true, 400, 30, null), DateTimeOffset.UtcNow);
        Assert.False(st.NeedsCheck("m"));
        Assert.True(st.AutoGpuFor("m"));
        st.RecordGpuFailure("m", "vk::DeviceLostError", DateTimeOffset.UtcNow);
        Assert.False(st.AutoGpuFor("m"));
        Assert.Contains("couldn't run", st.Summary("m"));
        Assert.Contains("Automatic uses the processor", st.Summary("m"));
    }

    [Fact]
    public void The_check_survives_a_restart()
    {
        var dir = Path.Combine(Path.GetTempPath(), "arct-accel-" + Guid.NewGuid().ToString("N"));
        try
        {
            var path = Path.Combine(dir, "accel.json");
            var st = new AccelState { Build = AIDownloads.LlamaBuild, GpuCapable = true, Adapter = "Intel(R) Iris(R) Xe Graphics", VulkanDevice = "Intel(R) Iris(R) Xe Graphics" };
            st.Record("m", new BenchmarkResult(false, 62.5, 14.2, null), new BenchmarkResult(true, 310, 22.4, null), DateTimeOffset.UtcNow);
            st.Save(path);
            var back = AccelState.Load(path);
            Assert.True(back.AutoGpuFor("m"));
            Assert.Equal("Measured on this PC (tokens/s reading / writing): processor 62.5 / 14.2, graphics chip 310 / 22.4. Automatic uses the graphics chip.", back.Summary("m"));
            File.WriteAllText(path, "{ not json");
            Assert.Null(AccelState.Load(path).GpuCapable);
        }
        finally { try { Directory.Delete(dir, true); } catch (Exception) { } }
    }

    [Fact]
    public void Old_UseGpu_settings_map_to_the_Processor_choice()
    {
        static AISettings Read(string json) => JsonSerializer.Deserialize<AISettings>(json)!;
        Assert.Equal(AIProcessor.GraphicsChip, Read("""{"UseGpu":true}""").Processor);
        Assert.Equal(AIProcessor.Automatic, Read("""{"UseGpu":false}""").Processor);
        Assert.Equal(AIProcessor.Automatic, new AISettings().Processor);
        foreach (var p in Enum.GetValues<AIProcessor>())
        {
            var back = Read(JsonSerializer.Serialize(new AISettings { Processor = p }));
            Assert.Equal(p, back.Processor);
        }
        // 3.18 reads UseGpu: only an explicit graphics-chip choice says true.
        Assert.Contains("\"UseGpu\":true", JsonSerializer.Serialize(new AISettings { Processor = AIProcessor.GraphicsChip }));
        Assert.Contains("\"UseGpu\":false", JsonSerializer.Serialize(new AISettings { Processor = AIProcessor.Automatic }));
        var s = new AISettings { UseGpu = true };
        s.UseGpu = false;
        Assert.Equal(AIProcessor.Processor, s.Processor);
    }

    [Fact]
    public void The_download_size_counts_the_Vulkan_build_only_for_an_explicit_graphics_chip_choice()
    {
        long cpu = AIEngine.DownloadSizeBytes(new AISettings());
        long gpu = AIEngine.DownloadSizeBytes(new AISettings { Processor = AIProcessor.GraphicsChip });
        if (AIDownloads.RuntimeFor(true) is { } v && AIDownloads.RuntimeFor(false) is { } c && v != c) Assert.Equal(cpu - c.Size + v.Size, gpu);
    }
}

public class V319AIPromptCacheTests
{
    static readonly DateTimeOffset Monday = new(2026, 12, 7, 9, 0, 0, TimeSpan.Zero);
    static readonly DateTimeOffset Tuesday = new(2026, 12, 8, 21, 30, 0, TimeSpan.Zero);

    [Fact]
    public void The_fixed_system_prompt_comes_first_and_only_the_date_follows()
    {
        foreach (var withSources in new[] { true, false })
        {
            var fixedPart = PromptBuilder.FixedSystemPrompt(withSources, "Be brief.", AnswerLength.Short);
            var a = PromptBuilder.SystemPrompt(Monday, withSources, "Be brief.", AnswerLength.Short);
            var b = PromptBuilder.SystemPrompt(Tuesday, withSources, "Be brief.", AnswerLength.Short);
            Assert.StartsWith(fixedPart, a, StringComparison.Ordinal);
            Assert.StartsWith(fixedPart, b, StringComparison.Ordinal);
            Assert.Equal("\nToday is Monday 7 December 2026.", a[fixedPart.Length..]);
            Assert.DoesNotContain("2026", fixedPart);
            Assert.DoesNotContain("Today is", fixedPart);
        }
        Assert.StartsWith("You are Arctolite AI", PromptBuilder.FixedSystemPrompt(true, null));
    }

    [Fact]
    public void Two_questions_the_same_day_send_a_byte_identical_system_prompt()
    {
        var s = new AISettings { SystemPrompt = "Use British spelling." };
        var src = new[] { new SourceText(1, "Otters", "https://example.com/otters", "example.com", "2026-12-01", "Otters are semiaquatic mammals. They eat fish.", null) };
        var one = PromptBuilder.Build("What do otters eat?", src, Array.Empty<AIMessage>(), s, Monday);
        var two = PromptBuilder.Build("Where do otters live?", src, Array.Empty<AIMessage>(), s, Monday.AddHours(8));
        Assert.Equal("system", one.Messages[0].Role);
        Assert.Equal(one.Messages[0].Content, two.Messages[0].Content);
        Assert.Equal(PromptBuilder.FixedSystemPrompt(true, s.SystemPrompt, s.Length), PromptPrefix.FixedPart(one.Messages, Monday));
        // The question is in the last message, after everything fixed.
        Assert.EndsWith("Where do otters live?", two.Messages[^1].Content[..two.Messages[^1].Content.IndexOf("\n\n(Answer", StringComparison.Ordinal)]);
    }

    [Fact]
    public void FixedPart_only_accepts_a_prompt_built_for_that_day()
    {
        var msgs = new[] { new ChatMessage("system", PromptBuilder.SystemPrompt(Monday, false, null)), new ChatMessage("user", "hi") };
        Assert.Equal(PromptBuilder.FixedSystemPrompt(false, null), PromptPrefix.FixedPart(msgs, Monday));
        Assert.Null(PromptPrefix.FixedPart(msgs, Tuesday));
        Assert.Null(PromptPrefix.FixedPart(new[] { new ChatMessage("user", "hi") }, Monday));
        Assert.Null(PromptPrefix.FixedPart(new[] { new ChatMessage("system", "You suggest follow-up questions."), new ChatMessage("user", "x") }, Monday));
    }

    [Fact]
    public void Warm_up_messages_share_the_real_prompt_s_prefix()
    {
        var fixedPart = PromptBuilder.FixedSystemPrompt(true, null);
        var warm = PromptPrefix.WarmMessages(fixedPart);
        Assert.Equal(2, warm.Count);
        Assert.Equal(("system", fixedPart), (warm[0].Role, warm[0].Content));
        Assert.Equal(("user", ""), (warm[1].Role, warm[1].Content));
        var json = LlamaServer.ChatRequestJson(warm, new ChatSettings(1, 0) { Dry = false, Slot = 0 });
        using var doc = JsonDocument.Parse(json);
        Assert.Equal(1, doc.RootElement.GetProperty("max_tokens").GetInt32());
        Assert.True(doc.RootElement.GetProperty("cache_prompt").GetBoolean());
        Assert.Equal(0, doc.RootElement.GetProperty("id_slot").GetInt32());
    }

    [Fact]
    public void Requests_ask_for_the_prompt_cache_and_a_slot_only_when_given()
    {
        var msgs = new[] { new ChatMessage("system", "s"), new ChatMessage("user", "q") };
        using (var doc = JsonDocument.Parse(LlamaServer.ChatRequestJson(msgs, new ChatSettings(64, 0.4))))
        {
            Assert.True(doc.RootElement.GetProperty("cache_prompt").GetBoolean());
            Assert.False(doc.RootElement.TryGetProperty("id_slot", out _));
            var roles = doc.RootElement.GetProperty("messages").EnumerateArray().Select(m => m.GetProperty("role").GetString()).ToArray();
            Assert.Equal(new[] { "system", "user" }, roles);
        }
        using (var doc = JsonDocument.Parse(LlamaServer.ChatRequestJson(msgs, new ChatSettings(64, 0.4) { Slot = 0, CachePrompt = false })))
        {
            Assert.False(doc.RootElement.GetProperty("cache_prompt").GetBoolean());
            Assert.Equal(0, doc.RootElement.GetProperty("id_slot").GetInt32());
        }
    }

    [Fact]
    public void Slot_files_are_named_by_everything_that_shapes_them()
    {
        var o = new LlamaOptions("llama-server", "/m/gemma.gguf", 4096, 4, false);
        var name = PromptPrefix.FileName(o, 806_058_240, "fixed");
        Assert.True(PromptPrefix.ValidFileName(name));
        Assert.Matches("^prefix-[0-9a-f]{32}\\.bin$", name);
        Assert.Equal(name, PromptPrefix.FileName(o, 806_058_240, "fixed"));
        Assert.NotEqual(name, PromptPrefix.FileName(o with { UseGpu = true }, 806_058_240, "fixed"));
        Assert.NotEqual(name, PromptPrefix.FileName(o with { ContextSize = 8192 }, 806_058_240, "fixed"));
        Assert.NotEqual(name, PromptPrefix.FileName(o with { CompactCache = true }, 806_058_240, "fixed"));
        Assert.NotEqual(name, PromptPrefix.FileName(o, 1, "fixed"));
        Assert.NotEqual(name, PromptPrefix.FileName(o, 806_058_240, "fixed."));
        Assert.False(PromptPrefix.ValidFileName("../x.bin"));
        Assert.False(PromptPrefix.ValidFileName(".bin"));
        Assert.True(PromptPrefix.Supported(o));
        Assert.False(PromptPrefix.Supported(o with { Projector = "p" }));
        Assert.False(PromptPrefix.Supported(o with { DraftModel = "d" }));
    }

    [Fact]
    public void The_slot_folder_goes_to_llama_server_and_the_GPU_gets_every_layer()
    {
        var o = new LlamaOptions("llama-server", "m.gguf", 4096, 4, true) { SlotSavePath = "/data/prompt-cache" };
        var a = o.Arguments(1234);
        int i = a.ToList().IndexOf("--slot-save-path");
        Assert.True(i >= 0);
        Assert.Equal("/data/prompt-cache", a[i + 1]);
        Assert.Equal("99", a[a.ToList().IndexOf("-ngl") + 1]);
        Assert.Equal("auto", a[a.ToList().IndexOf("-fa") + 1]);
        Assert.Equal("4096", a[a.ToList().IndexOf("-c") + 1]);
        Assert.DoesNotContain("--slot-save-path", (o with { SlotSavePath = null }).Arguments(1234));
        Assert.Null(PromptPrefix.FolderFor(Path.Combine(Path.GetTempPath(), "Zoë")));
        Assert.EndsWith("prompt-cache", PromptPrefix.FolderFor("/data/ai"));
    }

    [Fact]
    public void Timings_and_slot_replies_are_read()
    {
        var c = LlamaServer.ParseChunk("""{"choices":[{"delta":{},"finish_reason":"stop"}],"timings":{"cache_n":236,"prompt_n":41,"prompt_ms":312.5,"prompt_per_second":131.2,"predicted_n":80,"predicted_per_second":14.1}}""")!;
        Assert.Equal(236, c.CachedTokens);
        Assert.Equal(41, c.ProcessedTokens);
        Assert.Equal(312.5, c.PromptMs);
        Assert.Equal(new LlamaServer.SlotResult(1745, 49.865), LlamaServer.ParseSlotResult("""{"id_slot":0,"filename":"a.bin","n_saved":1745,"n_written":14309796,"timings":{"save_ms":49.865}}""", "save"));
        Assert.Equal(new LlamaServer.SlotResult(1745, 42.937), LlamaServer.ParseSlotResult("""{"id_slot":0,"filename":"a.bin","n_restored":1745,"n_read":14309796,"timings":{"restore_ms":42.937}}""", "restore"));
        Assert.Null(LlamaServer.ParseSlotResult("""{"error":{"message":"no"}}""", "restore"));
        Assert.Null(LlamaServer.ParseSlotResult("nope", "save"));
    }

    [Fact]
    public void Old_slot_files_are_pruned()
    {
        var dir = Path.Combine(Path.GetTempPath(), "arct-slots-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            for (int i = 0; i < 11; i++)
            {
                var f = Path.Combine(dir, $"prefix-{i:D2}.bin");
                File.WriteAllText(f, "x");
                File.SetLastWriteTimeUtc(f, DateTime.UtcNow.AddMinutes(i));
            }
            File.WriteAllText(Path.Combine(dir, "other.txt"), "keep");
            PromptPrefix.Prune(dir, 8);
            var left = Directory.GetFiles(dir, "prefix-*.bin").Select(Path.GetFileName).OrderBy(x => x).ToList();
            Assert.Equal(8, left.Count);
            Assert.Equal("prefix-03.bin", left[0]);
            Assert.True(File.Exists(Path.Combine(dir, "other.txt")));
        }
        finally { Directory.Delete(dir, true); }
    }

    static async Task<List<AIEvent>> Ask(AIEngine e, string q, AskOptions o)
    {
        var list = new List<AIEvent>();
        await foreach (var ev in e.AskAsync(0, q, o, CancellationToken.None)) list.Add(ev);
        return list;
    }

    static string System0(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.GetProperty("messages")[0].GetProperty("content").GetString()!;
    }

    [Fact]
    public async Task The_engine_warms_saves_and_restores_the_fixed_prompt()
    {
        if (!FakeLlama.Supported) return;
        await using var fake = new FakeLlama { SlotFiles = true };
        var settings = fake.Settings();
        await using var e = new AIEngine(fake.DataDir, settings);
        await e.StartAsync(CancellationToken.None);

        // Start: the likely prompt (web search on by default) is processed once and saved.
        Assert.Single(fake.WarmUps);
        Assert.Equal(PromptBuilder.FixedSystemPrompt(true, "", settings.Length), System0(fake.WarmUps[0]));
        Assert.Single(fake.SlotActions);
        Assert.StartsWith("save prefix-", fake.SlotActions[0]);

        // A question: when its fixed prompt is another one (no sources), it's warmed and saved once first; when it's
        // the warmed one, the slot already holds it and nothing extra happens. Either way the answer starts with it.
        var ev = await Ask(e, "Hello there, how are you today?", new AskOptions(false));
        Assert.Contains(ev, x => x is AIDone);
        var asked = PromptPrefix.FixedPart(new[] { new ChatMessage("system", System0(fake.ChatRequests.Last())), new ChatMessage("user", "") }, DateTimeOffset.Now)!;
        bool other = asked != System0(fake.WarmUps[0]);
        Assert.Equal(other ? 2 : 1, fake.WarmUps.Count);
        Assert.Equal(other ? 2 : 1, fake.SlotActions.Count(a => a.StartsWith("save ")));
        Assert.Equal(asked, System0(fake.WarmUps[^1]));
        var file = fake.SlotActions.Last(a => a.StartsWith("save "))["save ".Length..];

        // The next question finds the last answer in the slot: the saved prefix is put back, nothing processed again.
        int warmUps = fake.WarmUps.Count;
        ev = await Ask(e, "Hello there, how are you today?", new AskOptions(false)); // a new conversation: the same sources, so the same fixed prompt
        Assert.Contains(ev, x => x is AIDone);
        Assert.Equal(warmUps, fake.WarmUps.Count);
        Assert.Equal("restore " + file, fake.SlotActions[^1]);

        // After an unload the reload restores what was asked last and only checks it with one token.
        await e.StopAsync();
        await e.StartAsync(CancellationToken.None);
        Assert.Equal("restore " + file, fake.SlotActions[^1]);
        Assert.Equal(warmUps + 1, fake.WarmUps.Count);
        Assert.Equal(asked, System0(fake.WarmUps[^1]));
        Assert.Equal(other ? 2 : 1, fake.SlotActions.Count(a => a.StartsWith("save ")));
    }

    [Fact]
    public async Task Without_slot_files_answers_get_no_extra_warm_ups()
    {
        if (!FakeLlama.Supported) return;
        await using var fake = new FakeLlama();
        await using var e = new AIEngine(fake.DataDir, fake.Settings());
        await e.StartAsync(CancellationToken.None);
        Assert.Single(fake.WarmUps);
        for (int i = 0; i < 2; i++)
            Assert.Contains(await Ask(e, "Question number " + i + " please?", new AskOptions(false)), x => x is AIDone);
        Assert.Single(fake.WarmUps);
        Assert.Equal(2, fake.ChatRequests.Count);
    }

    // ---- 3.19 review: the automatic speed test never makes the user wait, and never runs on battery

    [Fact]
    public async Task A_question_stops_the_background_speed_test_at_once()
    {
        if (!FakeLlama.Supported) return;
        await using var fake = new FakeLlama();
        await using var e = new AIEngine(fake.DataDir, fake.Settings());
        await e.StartAsync(CancellationToken.None);
        fake.Chat = (body, ct) => body.Contains("lighthouse at Corran Point")
            ? FakeLlama.Slow(2000, 30, ct) // a speed test that would take a minute
            : FakeLlama.Lines(FakeLlama.Text("Hello there, this is a fine answer."), FakeLlama.Finish("stop", 10, 8));
        var bench = e.BackgroundBenchmarkAsync(CancellationToken.None);
        await Task.Delay(400);
        Assert.False(bench.IsCompleted);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var ev = await Ask(e, "Hello there, how are you today?", new AskOptions(false));
        Assert.Contains(ev, x => x is AIDone);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(15), "the question waited " + sw.Elapsed);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => bench);
    }

    [Fact]
    public async Task The_background_speed_test_never_waits_behind_an_answer()
    {
        if (!FakeLlama.Supported) return;
        await using var fake = new FakeLlama();
        await using var e = new AIEngine(fake.DataDir, fake.Settings());
        await e.StartAsync(CancellationToken.None);
        fake.Chat = (body, ct) => FakeLlama.Slow(40, 25, ct);
        var answer = Ask(e, "Tell me a long story please, with words?", new AskOptions(false));
        await Task.Delay(300);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => e.BackgroundBenchmarkAsync(CancellationToken.None));
        Assert.Contains(await answer, x => x is AIDone);
    }

    [Fact]
    public void The_automatic_check_waits_for_mains_power_and_an_unmetered_connection()
    {
        var ac = new Arctolite.Core.Power.PowerFacts();
        Assert.True(AccelCheckPolicy.MayBenchmark(false, false, ac));
        Assert.True(AccelCheckPolicy.MayBenchmark(false, false, null));
        Assert.False(AccelCheckPolicy.MayBenchmark(true, false, ac));                                   // the engine's own battery reading
        Assert.False(AccelCheckPolicy.MayBenchmark(false, true, ac));                                   // the AI's battery saver
        Assert.False(AccelCheckPolicy.MayBenchmark(false, false, new() { OnBattery = true }));
        Assert.False(AccelCheckPolicy.MayBenchmark(false, false, new() { EnergySaver = true }));
        Assert.True(AccelCheckPolicy.MayBenchmark(false, false, new() { Metered = true }));              // the test itself needs no network
        Assert.False(AccelCheckPolicy.MayDownload(false, false, new() { Metered = true }));
        Assert.False(AccelCheckPolicy.MayDownload(false, false, new() { EnergySaver = true }));
        Assert.False(AccelCheckPolicy.MayDownload(true, false, null));
        Assert.True(AccelCheckPolicy.MayDownload(false, false, ac));
    }
}
