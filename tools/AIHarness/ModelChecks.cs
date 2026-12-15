using System.Diagnostics;
using Arctolite.Core.Apps.AI;

// The model side of Arctolite AI 2.2, end to end on this machine:
//   AI_MODELS=<check>[,<check>…] dotnet run --project tools/AIHarness -c Release -- <data folder> [picture]
// Checks: download, vision, thinking, continue, compact, ctx8k, draft, bench, generate, followups, incognito, localapi, offline.
static class ModelChecks
{
    public static async Task RunAsync(string dataDir, string checks, string[] rest)
    {
        foreach (var check in checks.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            Console.WriteLine($"\n################ {check} ################");
            var t = Stopwatch.StartNew();
            try { await RunOne(dataDir, check, rest); }
            catch (Exception ex) { Console.WriteLine($"  EXCEPTION {ex.GetType().Name}: {ex.Message}"); }
            Console.WriteLine($"  ({check} took {t.Elapsed.TotalSeconds:F1} s)");
        }
    }

    static AISettings Base(string model) => new() { ModelKey = model, SuggestFollowUps = false, BatterySaver = BatteryMode.Off, PreloadOnOpen = false };

    static async Task RunOne(string dataDir, string check, string[] rest)
    {
        switch (check)
        {
            case "download":
            {
                await using var e = new AIEngine(dataDir, Base("gemma3-1b"));
                foreach (var (key, vision) in new[] { ("gemma3-4b", true), ("qwen3-1.7b", false) })
                {
                    Console.WriteLine($"  {key}: installed={e.IsModelInstalled(key, vision)} on disk {e.ModelBytesOnDisk(key) / 1e6:F0} MB");
                    if (e.IsModelInstalled(key, vision)) continue;
                    int last = -1;
                    var sw = Stopwatch.StartNew();
                    var progress = new Progress<DownloadProgress>(p =>
                    {
                        int pct = (int)(p.Done * 100 / Math.Max(1, p.Total));
                        if (pct / 10 != last / 10) { last = pct; Console.WriteLine($"  [download] {p.What}: {pct}% of {p.Total / 1e6:F0} MB"); }
                    });
                    await e.DownloadModelAsync(key, vision, progress, CancellationToken.None);
                    Console.WriteLine($"  {key}: downloaded + SHA-256 checked in {sw.Elapsed.TotalSeconds:F0} s; installed={e.IsModelInstalled(key, vision)}, {e.ModelBytesOnDisk(key) / 1e6:F0} MB");
                }
                break;
            }
            case "offline":
            {
                var s = Base("qwen3-4b-instruct"); s.Offline = true;
                await using var e = new AIEngine(dataDir, s);
                try { await e.DownloadModelAsync("qwen3-4b-instruct", false, null, CancellationToken.None); Console.WriteLine("  FAIL: downloaded while offline"); }
                catch (InvalidOperationException ex) { Console.WriteLine("  offline refusal: " + ex.Message); }
                break;
            }
            case "vision":
            {
                var picture = rest.FirstOrDefault(File.Exists) ?? throw new ArgumentException("pass a picture path after the data folder");
                // Settings say Gemma 3 1B: a picture must switch to Gemma 3 4B with its vision part.
                await using var e = new AIEngine(dataDir, Base("gemma3-1b"));
                Hook(e);
                await e.StartAsync(CancellationToken.None);
                Console.WriteLine($"  running: {Path.GetFileName(e.RunningOptions?.ModelPath)} projector={e.RunningOptions?.Projector is not null}");
                var img = new AIImage(picture, File.ReadAllBytes(picture), picture.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? "image/png" : "image/jpeg");
                long conv = await Ask(e, 0, "What is in this picture? Describe it in two sentences.", new AskOptions(false) { Images = new[] { img } });
                Console.WriteLine($"  running: {Path.GetFileName(e.RunningOptions?.ModelPath)} projector={e.RunningOptions?.Projector is not null} draft={e.RunningOptions?.DraftModel is not null}");
                var q = e.Store.Messages(conv).First(m => m.Role == "user");
                Console.WriteLine($"  saved picture: {string.Join(", ", q.Extras.ImagePaths ?? new())} exists={q.Extras.ImagePaths?.All(File.Exists)}");
                // A follow-up without a picture on the same model: the vision part stays loaded.
                await Ask(e, conv, "What colours stand out?", new AskOptions(false) { ModelKey = "gemma3-4b" });
                Console.WriteLine($"  after a text question: projector still loaded={e.RunningOptions?.Projector is not null}");
                // Too big a picture.
                await Ask(e, 0, "And this?", new AskOptions(false) { Images = new[] { new AIImage("big.jpg", new byte[9 * 1024 * 1024], "image/jpeg") } });
                // The next normal question switches back to the settings' model.
                await Ask(e, 0, "Say hi in three words.", new AskOptions(false));
                Console.WriteLine($"  running: {Path.GetFileName(e.RunningOptions?.ModelPath)} projector={e.RunningOptions?.Projector is not null}");
                break;
            }
            case "novision":
            {
                // No vision model downloaded (pretend): the message must say what to download.
                var s = Base("qwen3-1.7b");
                var c = AIEngine.ChooseModel(s, null, true, dataDir, p => !p.Contains("mmproj"), out var err);
                Console.WriteLine($"  choice={c?.Key ?? "null"} error={err}");
                break;
            }
            case "thinking":
            {
                await using var e = new AIEngine(dataDir, Base("qwen3-1.7b"));
                Hook(e);
                await e.StartAsync(CancellationToken.None);
                long conv = await Ask(e, 0, "A bat and a ball cost $1.10 in total. The bat costs $1.00 more than the ball. How much does the ball cost?", new AskOptions(false) { Thinking = true });
                var a = e.Store.Messages(conv).Last();
                Console.WriteLine($"  saved: thinking {a.Extras.Thinking?.Length ?? 0} chars, answer has <think>={a.Text.Contains("<think>")}, model={a.Extras.ModelKey}");
                await Ask(e, conv, "And if the bat cost $2.00 more?", new AskOptions(false) { Thinking = false });
                var b = e.Store.Messages(conv).Last();
                Console.WriteLine($"  saved: thinking {(b.Extras.Thinking?.Length ?? 0)} chars (thinking off)");
                if (e.LastPrompt is { } prompt) Console.WriteLine($"  history sent back contains thinking: {prompt.Any(m => a.Extras.Thinking is { Length: > 40 } th && m.Content.Contains(th[..40]))}");
                break;
            }
            case "continue":
            {
                await using var e = new AIEngine(dataDir, Base(rest.FirstOrDefault(r => !File.Exists(r)) ?? "gemma3-1b"));
                Hook(e);
                await e.StartAsync(CancellationToken.None);
                using var cts = new CancellationTokenSource();
                long conv = 0; int n = 0;
                void Created(long c) => conv = c;
                e.ConversationCreated += Created;
                try
                {
                    await foreach (var ev in e.AskAsync(0, "List the planets of the solar system, one line each with one fact.", new AskOptions(false), cts.Token))
                        if (ev is AIToken tok) { Console.Write(tok.Text); if (++n == 25) cts.Cancel(); }
                }
                catch (OperationCanceledException) { Console.WriteLine("\n  [stopped after 25 tokens]"); }
                e.ConversationCreated -= Created;
                await Task.Delay(1000); // the engine saves the stopped text just after the reader stops
                var stopped = e.Store.Messages(conv).Last();
                Console.WriteLine($"  stored ({stopped.Text.Length} chars, Stopped={stopped.Extras.Stopped}): {stopped.Text}");
                await Ask(e, conv, "", new AskOptions(false) { Continue = true });
                var after = e.Store.Messages(conv);
                Console.WriteLine($"  messages now {after.Count}; Stopped={after.Last().Extras.Stopped}; stored answer:\n{after.Last().Text}");
                Console.WriteLine($"  history search finds the continued text: {e.Store.Search("Neptune").Any(x => x.Conversation.Id == conv)}");
                break;
            }
            case "compact":
            case "ctx8k":
            {
                foreach (var compact in new[] { false, true })
                {
                    var s = Base(rest.FirstOrDefault(r => !File.Exists(r)) ?? "gemma3-4b");
                    s.CompactMemory = compact;
                    if (check == "ctx8k") s.ContextSize = 8192;
                    await using var e = new AIEngine(dataDir, s);
                    Hook(e, quiet: true);
                    var sw = Stopwatch.StartNew();
                    await e.StartAsync(CancellationToken.None);
                    Console.WriteLine($"  compact={compact} ctx={e.RunningOptions!.ContextSize}: loaded in {sw.Elapsed.TotalSeconds:F1}s, llama-server {e.Usage().ModelProcessBytes / 1e6:F0} MB; args: {string.Join(' ', e.RunningOptions.Arguments(0).Skip(6).Where(a => !a.Contains('/')))}");
                    string question = check == "ctx8k" ? "Summarise this in one sentence:\n" + string.Concat(Enumerable.Repeat(AIEngine.BenchmarkPrompt + "\n", 16)) : "Explain what a KV cache is in two sentences.";
                    await Ask(e, 0, question, new AskOptions(false), quiet: true);
                    Console.WriteLine($"  after answer: llama-server {e.Usage().ModelProcessBytes / 1e6:F0} MB; {e.LastAnswerStats?.PromptTokens} prompt tokens, {e.LastAnswerStats?.TokensPerSecond:F1} tok/s");
                }
                break;
            }
            case "draft":
            {
                foreach (var draft in new[] { false, true, false, true })
                {
                    var s = Base("gemma3-4b"); s.DraftModel = draft;
                    await using var e = new AIEngine(dataDir, s);
                    Hook(e, quiet: true);
                    await e.StartAsync(CancellationToken.None);
                    var times = new List<double>();
                    foreach (var q in new[] { "Write a short paragraph about the history of the bicycle.", "List ten capital cities of Europe with their countries." })
                    {
                        await Ask(e, 0, q, new AskOptions(false), quiet: true);
                        times.Add(e.LastAnswerStats?.TokensPerSecond ?? 0);
                    }
                    Console.WriteLine($"  draft={draft} (running with draft: {e.RunningOptions?.DraftModel is not null}): {string.Join(", ", times.Select(x => x.ToString("F1")))} tok/s");
                }
                // Vision + draft together.
                {
                    var s = Base("gemma3-4b"); s.DraftModel = true; s.KeepVisionLoaded = true;
                    await using var e = new AIEngine(dataDir, s);
                    Hook(e);
                    await e.StartAsync(CancellationToken.None);
                    Console.WriteLine($"  KeepVisionLoaded+DraftModel: projector={e.RunningOptions?.Projector is not null} draft={e.RunningOptions?.DraftModel is not null}");
                }
                break;
            }
            case "bench":
            {
                foreach (var model in rest.Where(r => !File.Exists(r)).DefaultIfEmpty("gemma3-1b"))
                {
                    await using var e = new AIEngine(dataDir, Base(model));
                    await e.StartAsync(CancellationToken.None);
                    var before = e.RunningOptions;
                    foreach (var r in await e.BenchmarkAsync(CancellationToken.None))
                        Console.WriteLine($"  {model} {(r.Gpu ? "graphics chip" : "processor")}: prompt {r.PromptTokensPerSecond:F0} tok/s, generation {r.TokensPerSecond:F1} tok/s {r.Error}");
                    Console.WriteLine($"  restored the previous server: {e.RunningOptions == before && e.Status.State == AIState.Ready}");
                }
                break;
            }
            case "generate":
            {
                await using var e = new AIEngine(dataDir, Base("gemma3-1b"));
                await e.StartAsync(CancellationToken.None);
                // An answer and a generation at once: they take turns.
                var answer = Task.Run(() => Ask(e, 0, "Name three rivers in Africa.", new AskOptions(false), quiet: true));
                var sw = Stopwatch.StartNew();
                Console.Write("  generate: ");
                await foreach (var t in e.GenerateAsync("Translate to French. Reply with the translation only.", "Good morning, how are you today?", 40, CancellationToken.None)) Console.Write(t);
                Console.WriteLine($" ({sw.Elapsed.TotalSeconds:F1}s)");
                await answer;
                Console.WriteLine($"  answer finished too ({e.LastAnswerStats?.AnswerTokens} tokens)");
                break;
            }
            case "followups":
            {
                var s = Base(rest.FirstOrDefault(r => !File.Exists(r)) ?? "gemma3-1b"); s.SuggestFollowUps = true;
                await using var e = new AIEngine(dataDir, s);
                Hook(e);
                await e.StartAsync(CancellationToken.None);
                long conv = await Ask(e, 0, "Why is the sky blue?", new AskOptions(false));
                Console.WriteLine($"  saved follow-ups: {string.Join(" | ", e.Store.Messages(conv).Last().Extras.FollowUps ?? new())}");
                break;
            }
            case "incognito":
            {
                var s = Base("gemma3-1b"); s.SuggestFollowUps = true;
                await using var e = new AIEngine(dataDir, s);
                Hook(e);
                int before = e.Store.Conversations(10_000).Count;
                bool created = false;
                e.ConversationCreated += _ => created = true;
                var history = new List<AIMessage>
                {
                    new(0, "user", "My cat is called Biscuit.", Array.Empty<AISource>(), DateTimeOffset.Now),
                    new(0, "assistant", "Biscuit is a lovely name for a cat!", Array.Empty<AISource>(), DateTimeOffset.Now),
                };
                await Ask(e, 0, "What is my cat called?", new AskOptions(false) { Incognito = true, History = history });
                Console.WriteLine($"  conversations before {before}, after {e.Store.Conversations(10_000).Count}; ConversationCreated raised={created}");
                break;
            }
            case "localapi":
            {
                var s = Base("gemma3-1b"); s.LocalApi = true; s.LocalApiPort = 8790;
                await using var e = new AIEngine(dataDir, s);
                await e.StartAsync(CancellationToken.None);
                Console.WriteLine($"  address {e.LocalApiAddress}, key generated: {s.LocalApiKey.Length > 0}");
                using var http = new HttpClient();
                using var noKey = await http.GetAsync(new Uri(e.LocalApiAddress!, "v1/models"));
                var req = new HttpRequestMessage(HttpMethod.Get, e.LocalApiAddress + "/models");
                req.Headers.Authorization = new("Bearer", s.LocalApiKey);
                using var withKey = await http.SendAsync(req);
                Console.WriteLine($"  GET /v1/models without key: {(int)noKey.StatusCode}; with key: {(int)withKey.StatusCode}");
                using var ui = await http.GetAsync("http://127.0.0.1:8790/");
                Console.WriteLine($"  GET / (web UI): {(int)ui.StatusCode}");
                break;
            }
            case "battery":
            {
                Console.WriteLine($"  on battery now: {SystemUsage.OnBattery()}; saver Auto={SystemUsage.BatterySaverOn(BatteryMode.Auto, SystemUsage.OnBattery())}; saver threads for {SystemUsage.PhysicalCores()} cores: {LlamaOptions.SaverThreads(SystemUsage.PhysicalCores(), LlamaOptions.AutoThreads())}");
                var s = Base("gemma3-1b"); s.BatterySaver = BatteryMode.Always;
                await using var e = new AIEngine(dataDir, s);
                await e.StartAsync(CancellationToken.None);
                Console.WriteLine($"  BatterySaver=Always: SavingBattery={e.SavingBattery}, threads {e.RunningOptions?.Threads}");
                var s2 = Base("gemma3-1b"); s2.BatterySaver = BatteryMode.Off;
                var pid = e.Usage();
                await e.ApplySettingsAsync(s2);
                Console.WriteLine($"  BatterySaver=Off: threads {e.RunningOptions?.Threads} (restarted for the thread change)");
                break;
            }
            default: Console.WriteLine("  unknown check"); break;
        }
    }

    static void Hook(AIEngine e, bool quiet = false)
    {
        if (!quiet) e.StatusChanged += s => { if (s.State is AIState.Starting or AIState.Failed || s.Message.Contains("memory")) Console.WriteLine($"  [status] {s.State}: {s.Message}"); };
    }

    static async Task<long> Ask(AIEngine e, long conversation, string question, AskOptions options, bool quiet = false)
    {
        if (!quiet) Console.WriteLine($"\n  === Q: {(question.Length > 100 ? question[..100] + "…" : question)} {(options.Images is { Count: > 0 } ? "[+picture]" : "")}{(options.Thinking is bool th ? $" [thinking {(th ? "on" : "off")}]" : "")}{(options.Continue ? " [continue]" : "")}{(options.Incognito ? " [incognito]" : "")}");
        long id = conversation;
        void Created(long c) => id = c;
        e.ConversationCreated += Created;
        var t = Stopwatch.StartNew();
        bool thinkingShown = false;
        int thinkingChars = 0;
        await foreach (var ev in e.AskAsync(conversation, question, options, CancellationToken.None))
        {
            if (quiet && ev is not (AIFailed or AIDone)) continue;
            switch (ev)
            {
                case AIModelUsed m: Console.WriteLine($"  [{t.Elapsed.TotalSeconds,5:F2}s] model: {m.Name} ({m.ModelKey})"); break;
                case AIThinking th:
                    if (!thinkingShown) { thinkingShown = true; Console.Write($"  [{t.Elapsed.TotalSeconds,5:F2}s] thinking: "); }
                    thinkingChars += th.Text.Length;
                    if (thinkingChars < 300) Console.Write(th.Text.Replace("\n", " "));
                    break;
                case AIToken tok:
                    if (thinkingShown) { Console.WriteLine($"… ({thinkingChars} chars)"); thinkingShown = false; }
                    Console.Write(tok.Text); break;
                case AIDone d: Console.WriteLine($"\n  [{t.Elapsed.TotalSeconds,5:F2}s] done: prompt {d.PromptTokens}, answer {d.AnswerTokens} tokens, {e.LastAnswerStats?.TokensPerSecond:F1} tok/s"); break;
                case AIFollowUps f: Console.WriteLine($"  [{t.Elapsed.TotalSeconds,5:F2}s] follow-ups (after done): {string.Join(" | ", f.Questions)}"); break;
                case AIFailed f: Console.WriteLine($"\n  FAILED: {f.Message}"); break;
            }
        }
        e.ConversationCreated -= Created;
        return id;
    }
}
