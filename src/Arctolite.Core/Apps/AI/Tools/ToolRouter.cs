using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Arctolite.Core.Apps.AI.Tools;

/// <summary>What the tools made of a question.</summary>
/// <param name="Outputs">Results in order of relevance (the forced tool first). One Instant output = the whole answer.</param>
/// <param name="Question">The question without a leading "/key" command (what the search and the model should see).</param>
/// <param name="Forced">The tool forced by "/key" or <see cref="AskOptions.ForcedTool"/>, if any.</param>
public sealed record ToolRun(IReadOnlyList<ToolOutput> Outputs, string Question, IAITool? Forced)
{
    public ToolOutput? Instant => Outputs.Count == 1 && Outputs[0].Instant ? Outputs[0] : null;
}

/// <summary>
/// Picks and runs the built-in tools for a question: every enabled tool scores it (0–1), the best few (≥ 0.5, at most
/// <see cref="MaxTools"/>, plus a forced one) run in parallel within <see cref="Limit"/>; a tool that fails or is too
/// slow is skipped. When a clear match exists (≥ 0.8), weak generic matches (&lt; 0.6, e.g. Wikipedia on "what is…")
/// are dropped so they don't feed the model noise. When the best tool answered instantly, only its answer is kept.
/// </summary>
public sealed partial class ToolRouter
{
    readonly object _lock = new();
    IAITool[] _tools;

    public ToolRouter(IEnumerable<IAITool>? tools = null) => _tools = (tools ?? BuiltInTools.Create()).ToArray();

    /// <summary>Total time the tools get (they run in parallel).</summary>
    public TimeSpan Limit { get; set; } = TimeSpan.FromSeconds(6);
    public int MaxTools { get; set; } = 3;
    /// <summary>Where failures are reported (diagnostics only).</summary>
    public Action<string>? Log { get; set; }

    public IReadOnlyList<IAITool> Tools { get { lock (_lock) return _tools; } }

    /// <summary>Adds a tool (suite tools from the window); one with the same key is replaced.</summary>
    public void Add(IAITool tool)
    {
        lock (_lock) _tools = _tools.Where(t => !string.Equals(t.Key, tool.Key, StringComparison.OrdinalIgnoreCase)).Append(tool).ToArray();
    }

    public IAITool? Find(string? key) =>
        string.IsNullOrWhiteSpace(key) ? null : Tools.FirstOrDefault(t => string.Equals(t.Key, key.Trim().TrimStart('/'), StringComparison.OrdinalIgnoreCase));

    public static bool IsEnabled(IAITool tool, AISettings s) =>
        !s.DisabledTools.Contains(tool.Key, StringComparer.OrdinalIgnoreCase) && (tool.OnByDefault || s.EnabledOptionalTools.Contains(tool.Key, StringComparer.OrdinalIgnoreCase));

    [GeneratedRegex(@"^\s*/(?<k>[A-Za-z][A-Za-z0-9_-]{0,23})(?=\s|$)\s*(?<rest>.*)$", RegexOptions.Singleline)]
    private static partial Regex Command();

    /// <summary>"/weather Paris" → (the weather tool, "Paris"). Only known tool keys count, so "/etc/hosts" stays a question.</summary>
    public (IAITool? Tool, string Text) ParseCommand(string question)
    {
        var m = Command().Match(question);
        if (!m.Success || Find(m.Groups["k"].Value) is not { } tool) return (null, question);
        return (tool, m.Groups["rest"].Value.Trim());
    }

    /// <summary>The tools that would run for a question, best first, with their scores.</summary>
    public IReadOnlyList<(IAITool Tool, double Score)> Choose(string question, AISettings s, IReadOnlyList<AIDocument>? documents = null, IAITool? forced = null)
    {
        var picked = new List<(IAITool Tool, double Score)>();
        // A forced tool ("/key …" or AskOptions.ForcedTool) runs alone: the user picked it.
        if (forced is not null)
        {
            if (!(s.Offline && forced.UsesInternet)) picked.Add((forced, 1));
            return picked;
        }
        if (s.ToolsEnabled && question.Length <= 4000)
        {
            foreach (var t in Tools)
            {
                if (ReferenceEquals(t, forced) || !IsEnabled(t, s) || s.Offline && t.UsesInternet) continue;
                double score;
                try { score = t is IContextMatch cm ? cm.Match(question, s, documents) : t.Match(question); }
                catch (Exception ex) { Log?.Invoke(t.Key + " match: " + ex.Message); continue; }
                if (score >= 0.5) picked.Add((t, Math.Min(1, score)));
            }
            picked.Sort((a, b) => b.Score.CompareTo(a.Score));
            if (picked.Count > 0 && picked[0].Score >= 0.8) picked.RemoveAll(p => p.Score < 0.6);
            if (picked.Count > MaxTools) picked.RemoveRange(MaxTools, picked.Count - MaxTools);
        }
        return picked;
    }

    /// <summary>Runs the tools for a question. Never throws (except when <paramref name="ct"/> is cancelled, it returns what it has).</summary>
    public async Task<ToolRun> RunAsync(string question, string? forcedKey, ToolContext ctx, Action<AIEvent>? emit, CancellationToken ct)
    {
        var (cmdTool, rest) = ParseCommand(question);
        var forced = cmdTool ?? Find(forcedKey);
        var q = cmdTool is not null ? rest : question;
        var chosen = Choose(q, ctx.Settings, ctx.Documents, forced);
        if (chosen.Count == 0) return new ToolRun(Array.Empty<ToolOutput>(), Strip(q, forced), forced);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(Limit);
        var tasks = new Task<ToolOutput?>[chosen.Count];
        var shown = new HashSet<string>();
        for (int i = 0; i < chosen.Count; i++)
        {
            var tool = chosen[i].Tool;
            var busy = tool is AITool at ? at.Busy : "Using " + tool.Name + "…";
            if (shown.Add(busy)) emit?.Invoke(new AIStep("tool", busy)); // two calculators: one "Calculating…"
            var tctx = ctx with { Forced = ReferenceEquals(tool, forced) };
            var tq = tctx.Forced ? ForcedQuestion(tool, q) : q;
            tasks[i] = Task.Run(async () =>
            {
                var sw = Stopwatch.StartNew();
                try
                {
                    var o = await tool.RunAsync(tq, tctx, cts.Token).ConfigureAwait(false);
                    return o;
                }
                catch (Exception ex)
                {
                    Log?.Invoke($"{tool.Key}: {(ex is OperationCanceledException ? "timed out" : ex.Message)} ({sw.ElapsedMilliseconds} ms)");
                    return null;
                }
            }, CancellationToken.None);
        }
        try { await Task.WhenAny(Task.WhenAll(tasks), Task.Delay(Limit + TimeSpan.FromMilliseconds(250), ct)).ConfigureAwait(false); }
        catch (OperationCanceledException) { }
        cts.Cancel();

        var outputs = new List<ToolOutput>();
        foreach (var t in tasks)
            if (t.IsCompletedSuccessfully && t.Result is { } o) outputs.Add(o);
        // The best (or forced) tool answered outright: that's the answer; the others would only distract.
        if (outputs.Count > 1 && outputs[0].Instant) outputs.RemoveRange(1, outputs.Count - 1);
        return new ToolRun(outputs, Strip(q, forced), forced);
    }

    /// <summary>
    /// What a forced tool is asked: the text as is when the tool already reads it, otherwise the tool's own phrasing of
    /// the bare input ("/wiki Ada Lovelace" → "wikipedia Ada Lovelace", "/weather Paris" → "weather in Paris").
    /// </summary>
    public static string ForcedQuestion(IAITool tool, string text)
    {
        if (tool is not AITool t) return text;
        try
        {
            if (text.Length > 0 && text.Length <= 4000 && tool.Match(text) >= 0.5) return text;
            return t.AsQuestion(text.Trim()) ?? text;
        }
        catch (Exception) { return text; }
    }

    static string Strip(string q, IAITool? forced) => q.Length > 0 ? q : forced?.Name ?? q;
}
