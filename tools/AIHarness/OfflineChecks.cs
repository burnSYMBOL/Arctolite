using System.Diagnostics;
using System.Text;
using Arctolite.Core.Apps.AI;

// Offline answers end to end:
//   AI_OFFLINE=<model key> [AI_ZIM_FILE=<a downloaded .zim>] dotnet run --project tools/AIHarness -c Release -- <data folder> [question …]
// Downloads the places pack (online), puts the given ZIM in <data>/offline (a link, not a copy), then turns the
// "Offline" setting on — every network tool and web search is off — and asks the offline questions.
static class OfflineChecks
{
    public static readonly string[] Questions =
    {
        "When is the next solar eclipse visible in Ohio?",
        "What time is sunrise tomorrow?",
        "How many days until Christmas?",
        "Convert 12 miles to kilometers.",
        "What's the atomic number of iron?",
        "what is a crocodile?",
        "when was the American Revolutionary War?",
        "When is the next lunar eclipse visible from Tokyo?",
        "What time is sunset in Columbus, Ohio today?",
        "What is the moon phase tonight?",
    };

    public static async Task RunAsync(string dataDir, string modelKey, string[] questions)
    {
        var s = new AISettings { ModelKey = modelKey, SuggestFollowUps = false, BatterySaver = BatteryMode.Off, PreloadOnOpen = false, WebSearchByDefault = true };
        await using var e = new AIEngine(dataDir, s);
        // 1. The packs (online).
        if (!e.IsOfflinePackInstalled("places"))
        {
            var t = Stopwatch.StartNew();
            await e.DownloadOfflinePackAsync("places", null, CancellationToken.None);
            Console.WriteLine($"places pack downloaded in {t.Elapsed.TotalSeconds:F1} s: {e.OfflinePackBytesOnDisk("places") / 1e6:F1} MB, {Arctolite.Core.Apps.AI.Tools.Gazetteer.PackCount(e.OfflineFolder):N0} towns");
        }
        if (Environment.GetEnvironmentVariable("AI_ZIM_FILE") is { Length: > 0 } zim && File.Exists(zim))
        {
            Directory.CreateDirectory(e.OfflineFolder);
            var link = Path.Combine(e.OfflineFolder, Path.GetFileName(zim));
            if (!File.Exists(link)) File.CreateSymbolicLink(link, zim);
        }
        Console.WriteLine($"Offline Wikipedia: {e.OfflineEncyclopedia ?? "(none)"}");
        if (!e.IsInstalled) await e.InstallAndStartAsync(null, CancellationToken.None);

        // 2. Offline: the setting on, and the network reported missing too.
        s.Offline = true;
        await e.ApplySettingsAsync(s);
        e.NetworkAvailable = () => false;
        Console.WriteLine($"IsOffline={e.IsOffline}");
        int logBefore = e.NetworkLog.Count;
        await e.StartAsync(CancellationToken.None);
        foreach (var q in questions.Length > 0 ? questions : Questions)
        {
            Console.WriteLine($"\n=== Q: {q}");
            Console.WriteLine("  tools: " + string.Join(", ", e.ToolRouter.Choose(q, s).Select(c => $"{c.Tool.Key} {c.Score:0.00}")));
            var sb = new StringBuilder();
            var t = Stopwatch.StartNew();
            await foreach (var ev in e.AskAsync(0, q, new AskOptions(true), CancellationToken.None))
            {
                switch (ev)
                {
                    case AIStep st: Console.WriteLine($"  [{t.Elapsed.TotalSeconds,5:F2}s] {st.Stage}: {st.Text}"); break;
                    case AIToolResult tr: Console.WriteLine($"  [{t.Elapsed.TotalSeconds,5:F2}s] tool {tr.Output.ToolKey}{(tr.Output.Instant ? " (instant)" : "")}:\n    " + (tr.Output.Markdown ?? tr.Output.Text).Replace("\n", "\n    ")); break;
                    case AISourcesFound f: foreach (var src in f.Sources) Console.WriteLine($"  [{t.Elapsed.TotalSeconds,5:F2}s] source [{src.Number}] {src.Title} ({src.Site})"); break;
                    case AIToken tok: sb.Append(tok.Text); break;
                    case AIDone d: Console.WriteLine($"  answer: {sb.ToString().Trim().Replace("\n", "\n          ")}\n  [{t.Elapsed.TotalSeconds,5:F2}s] done ({d.AnswerTokens} tokens)"); break;
                    case AIFailed f: Console.WriteLine($"  FAILED: {f.Message}"); break;
                }
            }
        }
        var during = e.NetworkLog.Skip(logBefore).ToList();
        Console.WriteLine($"\nRequests attempted while offline: {during.Count}");
        foreach (var n in during) Console.WriteLine($"  {n.Purpose} {n.Host} status={n.Status?.ToString() ?? "refused"}");
    }
}
