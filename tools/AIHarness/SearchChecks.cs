using System.Diagnostics;
using Arctolite.Core.Apps.AI;

/// <summary>
/// Live checks of the 2.2 source features on this machine (AI_SEARCH=1): every focus mode, the time filter, a URL,
/// a follow-up that reuses the last answer's pages, pictures, the library and a map-reduce summary.
/// AI_ONLY=web,news,… runs a subset.
/// </summary>
static class SearchChecks
{
    public static async Task RunAsync(string dataDir)
    {
        var only = (Environment.GetEnvironmentVariable("AI_ONLY") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
        bool Want(string name) => only.Count == 0 || only.Contains(name);
        var settings = new AISettings { Providers = new() { SearchProviderKind.DuckDuckGo, SearchProviderKind.Yahoo, SearchProviderKind.Yandex } };
        await using var engine = new AIEngine(dataDir, settings);
        var sw = Stopwatch.StartNew();
        await engine.StartAsync(CancellationToken.None);
        Console.WriteLine($"Model loaded in {sw.Elapsed.TotalSeconds:F1} s");

        if (Want("web"))
        {
            var c = await Ask(engine, 0, "What is new in .NET 10?", new AskOptions(true));
            if (Want("followup")) await Ask(engine, c, "When was it released?", new AskOptions(true));
        }
        if (Want("news")) await Ask(engine, 0, "NASA Artemis II launch", new AskOptions(true) { Focus = SearchFocus.News, Time = TimeRange.Month });
        if (Want("academic")) await Ask(engine, 0, "efficient attention for long sequences in transformers", new AskOptions(true) { Focus = SearchFocus.Academic });
        if (Want("reddit")) await Ask(engine, 0, "best budget mechanical keyboard for programming", new AskOptions(true) { Focus = SearchFocus.Reddit });
        if (Want("youtube")) await Ask(engine, 0, "how to tie a bowline knot", new AskOptions(true) { Focus = SearchFocus.YouTube });
        if (Want("code")) await Ask(engine, 0, "python remove duplicates from a list while keeping order", new AskOptions(true) { Focus = SearchFocus.Code });
        if (Want("wikipedia")) await Ask(engine, 0, "Who was Ada Lovelace and what did she write?", new AskOptions(true) { Focus = SearchFocus.Wikipedia, Length = AnswerLength.Short });
        if (Want("url")) await Ask(engine, 0, "summarise https://www.gnu.org/philosophy/free-sw.en.html", new AskOptions(false));
        if (Want("detailed")) await Ask(engine, 0, "How do heat pumps work?", new AskOptions(true) { Length = AnswerLength.Detailed });

        if (Want("library"))
        {
            var lib = Path.Combine(dataDir, "library-check");
            Directory.CreateDirectory(lib);
            File.WriteAllText(Path.Combine(lib, "lease.md"), "# Flat lease\n\nThe tenant may keep one cat or one small dog with the landlord's written permission. Rent is 950 euros a month, due on the 3rd. The deposit is two months' rent.\n");
            File.WriteAllText(Path.Combine(lib, "boiler.txt"), "Boiler service log. The boiler was serviced on 12 March 2026 by HeatRight; the next service is due in March 2027. Error code F28 means the flame was not detected.");
            File.WriteAllText(Path.Combine(lib, ".hidden.txt"), "secret cat permission text that should never be indexed");
            engine.Settings.LibraryFolders = new() { lib };
            var t = Stopwatch.StartNew();
            await engine.IndexLibraryAsync(new Progress<(int Done, int Total)>(p => { }), CancellationToken.None);
            Console.WriteLine($"\nLibrary indexed in {t.Elapsed.TotalSeconds:F2}s: {engine.Database.LibraryCount()} files");
            t.Restart();
            await engine.IndexLibraryAsync(null, CancellationToken.None);
            Console.WriteLine($"Library re-index (unchanged) in {t.Elapsed.TotalSeconds:F2}s");
            await Ask(engine, 0, "Am I allowed to have a cat in my flat?", new AskOptions(false) { UseLibrary = true });
        }

        if (Want("summary"))
        {
            // A long document: several Wikipedia articles' text, attached and summarised (map-reduce).
            using var http = new HttpClient();
            http.DefaultRequestHeaders.UserAgent.ParseAdd(FocusSources.ApiUserAgent);
            var parts = new List<string>();
            foreach (var title in new[] { "Lighthouse", "Fresnel lens", "Lightvessel" })
            {
                var json = await http.GetStringAsync(FocusSources.WikipediaExtractUrl("en.wikipedia.org", title));
                if (FocusSources.ParseWikipediaExtract(json) is { } x) parts.Add(x.Text);
            }
            var text = string.Join("\n\n", parts);
            Console.WriteLine($"\nLong document: {text.Length} chars, ~{AIText.EstimateTokens(text)} tokens");
            var doc = new AIDocument(Path.Combine(dataDir, "lighthouses.txt"), "Lighthouses", text);
            await Ask(engine, 0, "Summarise the key points of this document", new AskOptions(false, new[] { doc }));
        }

        Console.WriteLine("\nNetwork log (last 15 of " + engine.NetworkLog.Count + "):");
        foreach (var e in engine.NetworkLog.TakeLast(15)) Console.WriteLine($"  {e.Time:HH:mm:ss} {e.Purpose,-8} {e.Status?.ToString() ?? "---",3} {e.Bytes,8} {e.Url}");
        Console.WriteLine("By host: " + string.Join(", ", engine.NetworkLog.GroupBy(e => e.Host + " " + e.Status).Select(g => $"{g.Key} x{g.Count()}")));
        Console.WriteLine("By purpose: " + string.Join(", ", engine.NetworkLog.GroupBy(e => e.Purpose).Select(g => $"{g.Key} {g.Count()}")));
        Console.WriteLine("Provider health:");
        foreach (var h in engine.ProviderHealth) Console.WriteLine($"  {h.Provider,-12} enabled={h.Enabled,-5} last ok={h.LastSuccess?.ToLocalTime():HH:mm:ss} cooling={h.CoolingUntil?.ToLocalTime():HH:mm:ss} {h.LastProblem}");
    }

    static async Task<long> Ask(AIEngine engine, long conversation, string question, AskOptions options)
    {
        Console.WriteLine($"\n=== {question}  [focus {options.Focus}, time {options.Time}, web {options.WebSearch}{(options.UseLibrary ? ", library" : "")}{(options.Length is { } l ? ", " + l : "")}] ===");
        long id = conversation;
        void Created(long c) => id = c;
        engine.ConversationCreated += Created;
        var t = Stopwatch.StartNew();
        var answer = new System.Text.StringBuilder();
        double? first = null;
        int sources = 0;
        await foreach (var e in engine.AskAsync(conversation, question, options, CancellationToken.None))
        {
            switch (e)
            {
                case AIStep s: Console.WriteLine($"  [{t.Elapsed.TotalSeconds,5:F2}s] {s.Stage}: {s.Text}"); break;
                case AIImagesFound im:
                    Console.WriteLine($"  [{t.Elapsed.TotalSeconds,5:F2}s] {im.Images.Count} pictures: " + string.Join(" | ", im.Images.Take(3).Select(i => i.Title)));
                    break;
                case AISourcesFound f:
                    sources = f.Sources.Count;
                    Console.WriteLine($"  [{t.Elapsed.TotalSeconds,5:F2}s] sources:");
                    foreach (var src in f.Sources) Console.WriteLine($"     [{src.Number}] {Short(src.Title, 70)} — {src.Url}");
                    break;
                case AIToken tok: first ??= t.Elapsed.TotalSeconds; answer.Append(tok.Text); break;
                case AIDone d: Console.WriteLine($"  [{t.Elapsed.TotalSeconds,5:F2}s] done: prompt {d.PromptTokens}, answer {d.AnswerTokens} tokens, fromCache={d.FromCache}"); break;
                case AIFailed f: Console.WriteLine($"  FAILED: {f.Message}"); break;
            }
        }
        engine.ConversationCreated -= Created;
        var text = answer.ToString().Trim();
        Console.WriteLine("  answer: " + Short(text.Replace('\n', ' '), 600));
        var check = AIText.CitationProblems(text, sources);
        Console.WriteLine($"  citations: {check.UncitedSentences.Count} uncited sentence(s), unknown numbers [{string.Join(",", check.UnknownNumbers)}]");
        foreach (var a in engine.LastSearchAttempts) Console.WriteLine($"  provider {AIEngine.ProviderName(a.Provider),-12} {a.Outcome,-12} hits={a.Hits} accepted={a.Accepted} {a.Elapsed.TotalSeconds:F2}s {a.Detail}");
        if (engine.LastAnswerStats is { } st)
            Console.WriteLine($"  timings: search {st.SearchSeconds:F2}s, read {st.ReadSeconds:F2}s, first token {first:F2}s, total {st.TotalSeconds:F2}s, {st.TokensPerSecond:F1} tok/s");
        return id;
    }

    static string Short(string s, int n) => s.Length <= n ? s : s[..n] + "…";
}
