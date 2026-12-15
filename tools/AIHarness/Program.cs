using System.Diagnostics;
using Arctolite.Core.Apps.AI;

// Arctolite AI engine, end to end on this machine:
//   dotnet run --project tools/AIHarness -c Release -- <data folder> [question …]
// Downloads llama.cpp for this OS and Gemma 3 1B (if missing), starts llama-server, then asks a web-search question,
// a question without search, and the first question again (cache).

var dataDir = args.Length > 0 ? args[0] : Path.Combine(Path.GetTempPath(), "arctolite-ai");
var questions = args.Length > 1 ? args[1..] : new[] { "What is the latest stable version of .NET and when was it released?" };
var settings = new AISettings();
Console.WriteLine($"Data folder: {dataDir}");
Console.WriteLine($"Download needed for these settings: {AIEngine.DownloadSizeBytes(settings) / 1e6:F1} MB (Gemma terms: {AIEngine.GemmaTermsUrl})");

if (Environment.GetEnvironmentVariable("AI_SEARCH") == "1") { await SearchChecks.RunAsync(dataDir); return; }

if (Environment.GetEnvironmentVariable("AI_PROVIDERS") == "1")
{
    // Each provider on its own, once (shows which ones answer from this network).
    var http = new HttpClient(new SocketsHttpHandler { AutomaticDecompression = System.Net.DecompressionMethods.All, UseCookies = true, CookieContainer = new System.Net.CookieContainer() })
        { DefaultRequestVersion = System.Net.HttpVersion.Version20, DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower };
    var ctx = new SearchContext(true, "us-en");
    var terms = AIText.Terms(questions[0]);
    foreach (var p in WebSearcher.DefaultProviders(http, () => settings))
    {
        var t0 = Stopwatch.StartNew();
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(12));
            var r = p.IsAvailable ? await p.SearchAsync(questions[0], 10, ctx, cts.Token) : new ProviderResult(Array.Empty<SearchHit>(), SearchOutcome.NotInstalled);
            Console.WriteLine($"{AIEngine.ProviderName(p.Kind),-12} {r.Outcome,-12} hits={r.Hits.Count,2} relevant={r.Hits.Count(h => WebSearcher.IsRelevant(h, terms)),2} {t0.Elapsed.TotalSeconds:F2}s {r.Detail} {(r.Hits.Count > 0 ? r.Hits[0].Url : "")}");
        }
        catch (Exception ex) { Console.WriteLine($"{AIEngine.ProviderName(p.Kind),-12} exception {ex.GetType().Name}: {ex.Message}"); }
    }
    return;
}

if (Environment.GetEnvironmentVariable("AI_ZIM") is { Length: > 0 } zimPath)
{
    // The ZIM reader and offline search on a real Kiwix file: metadata, title index, lookups.
    var zt = Stopwatch.StartNew();
    using var wiki = new Arctolite.Core.Apps.AI.Offline.OfflineWikipedia(zimPath, Path.GetTempPath());
    var z = wiki.Archive;
    Console.WriteLine($"{wiki.Name} ({wiki.Date}, {wiki.Language}): ZIM {z.MajorVersion}.{z.MinorVersion}, {z.EntryCount:N0} entries, {z.ClusterCount:N0} clusters, namespace {z.ContentNamespace}, title index {z.HasTitleIndex}; opened in {zt.ElapsedMilliseconds} ms");
    Console.WriteLine($"Main page: {z.MainEntry()?.Title}; counter: {z.Metadata("Counter")}; description: {z.Metadata("Description")}");
    zt.Restart();
    wiki.EnsureIndex();
    Console.WriteLine($"Title index: {wiki.TitleCount:N0} titles in {zt.ElapsedMilliseconds} ms");
    foreach (var q in questions)
    {
        zt.Restart();
        var found = wiki.Search(q);
        Console.WriteLine($"\n=== {q}  ({zt.ElapsedMilliseconds} ms)");
        foreach (var a in found) Console.WriteLine($"  [{a.Score:F1}] {a.Title} ({a.Path}): {a.Text.Replace("\n", " ⏎ ")[..Math.Min(400, a.Text.Length)]}");
        if (found.Count == 0) Console.WriteLine("  (nothing)");
    }
    return;
}

if (Environment.GetEnvironmentVariable("AI_OFFLINE") is { Length: > 0 } offlineModel)
{
    await OfflineChecks.RunAsync(dataDir, offlineModel, args.Length > 1 ? args[1..] : Array.Empty<string>());
    return;
}

if (Environment.GetEnvironmentVariable("AI_MODELS") == "catalog")
{
    await CatalogChecks.RunAsync(dataDir, (Environment.GetEnvironmentVariable("AI_CATALOG") ?? "gemma3-1b").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    return;
}

if (Environment.GetEnvironmentVariable("AI_MODELS") is { Length: > 0 } modelChecks)
{
    await ModelChecks.RunAsync(dataDir, modelChecks, args.Length > 1 ? args[1..] : Array.Empty<string>());
    return;
}

await using var engine = new AIEngine(dataDir, settings);
engine.StatusChanged += s => { if (s.State != AIState.Downloading) Console.WriteLine($"  [status] {s.State}: {s.Message}"); };

var sw = Stopwatch.StartNew();
if (!engine.IsInstalled)
{
    int lastPct = -1;
    var progress = new Progress<DownloadProgress>(p =>
    {
        int pct = (int)(p.Done * 100 / Math.Max(1, p.Total));
        if (pct / 10 != lastPct / 10) { lastPct = pct; Console.WriteLine($"  [download] {p.What}: {pct}% of {p.Total / 1e6:F1} MB"); }
    });
    await engine.InstallAndStartAsync(progress, CancellationToken.None);
    Console.WriteLine($"Installed and started in {sw.Elapsed.TotalSeconds:F1} s");
}
else
{
    await engine.StartAsync(CancellationToken.None);
    Console.WriteLine($"Model loaded in {sw.Elapsed.TotalSeconds:F1} s");
}
PrintUsage("after load");

if (Environment.GetEnvironmentVariable("AI_CANCEL") == "1")
{
    // Cancel mid-answer, then check the server is free for the next question at once.
    using var cts = new CancellationTokenSource();
    int n = 0;
    var tc = Stopwatch.StartNew();
    try
    {
        await foreach (var e in engine.AskAsync(0, "Write a long story about a lighthouse keeper.", new AskOptions(false), cts.Token))
            if (e is AIToken && ++n == 10) cts.Cancel();
    }
    catch (OperationCanceledException) { Console.WriteLine($"cancelled after {n} tokens at {tc.Elapsed.TotalSeconds:F2}s"); }
    tc.Restart();
    await foreach (var e in engine.AskAsync(0, "Say hello in five words.", new AskOptions(false), CancellationToken.None))
        if (e is AIToken t) Console.Write(t.Text); else if (e is AIDone d) Console.WriteLine($"\nnext answer done in {tc.Elapsed.TotalSeconds:F2}s ({d.AnswerTokens} tokens)");
    var sw2 = Stopwatch.StartNew();
    await engine.DisposeAsync();
    Console.WriteLine($"disposed (llama-server killed) in {sw2.Elapsed.TotalSeconds:F2}s");
    return;
}
long first = 0;
foreach (var q in questions) first = await Ask(0, q, web: true);
if (Environment.GetEnvironmentVariable("AI_QUICK") == "1") return;
Console.WriteLine("\n=== Regenerate the last answer (same conversation; fresh search, the question isn't saved twice) ===");
await Ask(first, questions[^1], web: true, regenerate: true);
Console.WriteLine($"  conversation {first} now has {engine.Store.Messages(first).Count} messages");
long conv = await Ask(0, "Explain in two short paragraphs what a GGUF file is.", web: false);
await Ask(conv, "And why is Q4_K_M a common choice?", web: false);
Console.WriteLine("\n=== Repeat of the first question in a new conversation (search and pages from the cache, one new inference pass) ===");
await Ask(0, questions[0], web: true);
Console.WriteLine("\n=== History search for \".NET\" ===");
foreach (var (c, snip) in engine.Store.Search(".NET released", 5)) Console.WriteLine($"  #{c.Id} {c.Title}: {snip}");
Console.WriteLine("\nProvider back-off now:");
foreach (var b in engine.Database.Backoffs()) Console.WriteLine($"  {b.Provider}: until {b.Until.ToLocalTime():HH:mm:ss} after {b.Failures} failure(s) ({b.Reason})");
return;

async Task<long> Ask(long conversation, string question, bool web, bool regenerate = false)
{
    Console.WriteLine($"\n=== Q: {question} (web search {(web ? "on" : "off")}) ===");
    long id = conversation;
    void Created(long c) => id = c;
    engine.ConversationCreated += Created;
    var t = Stopwatch.StartNew();
    double? first = null;
    long peak = 0;
    using var sampler = new Timer(_ => { var u = engine.Usage(); peak = Math.Max(peak, u.ModelProcessBytes); }, null, 0, 250);
    await foreach (var e in engine.AskAsync(conversation, question, new AskOptions(web, Regenerate: regenerate), CancellationToken.None))
    {
        switch (e)
        {
            case AIStep s: Console.WriteLine($"  [{t.Elapsed.TotalSeconds,5:F2}s] {s.Stage}: {s.Text}"); break;
            case AIToolResult tr: Console.WriteLine($"  [{t.Elapsed.TotalSeconds,5:F2}s] tool card ({tr.Output.ToolKey}{(tr.Output.Instant ? ", instant" : "")}): {(tr.Output.Markdown ?? tr.Output.Text).Replace("\n", " ⏎ ")}"); break;
            case AIModelUsed mu: Console.WriteLine($"  [{t.Elapsed.TotalSeconds,5:F2}s] model: {mu.Name}"); break;
            case AIFollowUps fu: Console.WriteLine($"  [{t.Elapsed.TotalSeconds,5:F2}s] follow-ups: {string.Join(" | ", fu.Questions)}"); break;
            case AIImagesFound im: Console.WriteLine($"  [{t.Elapsed.TotalSeconds,5:F2}s] pictures: {im.Images.Count}"); break;
            case AISourcesFound f:
                Console.WriteLine($"  [{t.Elapsed.TotalSeconds,5:F2}s] sources:");
                foreach (var src in f.Sources) Console.WriteLine($"     [{src.Number}] {src.Title} — {src.Url}");
                break;
            case AIToken tok:
                if (first is null) { first = t.Elapsed.TotalSeconds; Console.Write($"  [{first,5:F2}s] answer:\n"); }
                Console.Write(tok.Text);
                break;
            case AIDone d:
                Console.WriteLine($"\n  [{t.Elapsed.TotalSeconds,5:F2}s] done: prompt {d.PromptTokens} tokens, answer {d.AnswerTokens} tokens, {d.Seconds:F2} s, fromCache={d.FromCache}");
                break;
            case AIFailed f: Console.WriteLine($"\n  FAILED: {f.Message}"); break;
        }
    }
    engine.ConversationCreated -= Created;
    if (Environment.GetEnvironmentVariable("AI_SHOW_PROMPT") == "1" && engine.LastPrompt is { } prompt)
        foreach (var m in prompt) Console.WriteLine($"  --- {m.Role} ---\n{m.Content}");
    if (web)
        foreach (var a in engine.LastSearchAttempts)
            Console.WriteLine($"  provider {AIEngine.ProviderName(a.Provider),-12} {a.Outcome,-12} hits={a.Hits} accepted={a.Accepted} {a.Elapsed.TotalSeconds:F2}s {a.Detail}");
    if (engine.LastAnswerStats is { } st)
        Console.WriteLine($"  timings: search {st.SearchSeconds:F2}s, read {st.ReadSeconds:F2}s, first token {st.FirstTokenSeconds:F2}s, total {st.TotalSeconds:F2}s, {st.TokensPerSecond:F1} tokens/s; llama-server peak {peak / 1e6:F0} MB");
    return id;
}

void PrintUsage(string when)
{
    var u = engine.Usage();
    Console.WriteLine($"  [usage {when}] llama-server {u.ModelProcessBytes / 1e6:F0} MB, CPU {u.ModelProcessCpuPercent:F0}%, system free {u.SystemFreeBytes / 1e9:F1} of {u.SystemTotalBytes / 1e9:F1} GB");
}
