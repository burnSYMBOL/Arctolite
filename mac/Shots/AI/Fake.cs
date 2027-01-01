using System.Runtime.CompilerServices;
using Arctolite.Core.Apps.AI;
using Arctolite.Core.Apps.AI.Tools;

namespace Arctolite.Checks;

/// <summary>
/// An engine without a model for the off-screen checks: written answers streamed in small pieces, a real history on disk,
/// the real tools' names and descriptions, pretend downloads. Nothing runs, nothing goes online.
/// </summary>
sealed class FakeEngine(string dir, AISettings settings) : IAIEngine
{
    public static bool Installed = true, Vision; public static int Delay = 4, FollowMs; public static AskOptions? LastOptions; public static string LastQuestion = ""; public static int Asked;
    public static readonly Dictionary<string, Func<IEnumerable<AIEvent>>> Script = new();
    readonly AIStore _store = new(Path.Combine(dir, "ai.db")); readonly ToolRouter _router = new(); AISettings _s = settings; readonly HashSet<string> _have = [];
    public AIStatus Status { get; private set; } = new(Installed ? AIState.Stopped : AIState.NotInstalled, "Ready to start");
    public event Action<AIStatus>? StatusChanged; public event Action<long>? ConversationCreated;
    void Set(AIState s, string m, double? p = null) { Status = new(s, m, p); StatusChanged?.Invoke(Status); }
    /// <summary>What stands in for the internet, and the tool a question uses when servers are on offer.</summary>
    public static HttpClient? Net; public static Func<string, (string Tool, string Args)?> Pick = _ => null; public HttpClient? Online => Net; public HttpClient? ToolServers => Net;
    public bool IsInstalled => Installed;
    public IAIStore Store => _store; public AISettings Settings => _s; public IReadOnlyList<IAITool> Tools => _router.Tools; public bool IsToolEnabled(IAITool t) => ToolRouter.IsEnabled(t, _s);
    public bool IsModelInstalled(string key, bool withVision = false) => (key == "gemma4-e4b" ? Installed : _have.Contains(key)) && (!withVision || Vision);
    public long ModelBytesOnDisk(string key) => IsModelInstalled(key) ? ModelCatalog.Find(key)!.File.Size : 0;
    public bool DeleteModel(string key) => _have.Remove(key);
    public async Task InstallAndStartAsync(IProgress<DownloadProgress>? progress, CancellationToken ct) { await Fill(progress, ModelCatalog.Default, ct); Installed = true; await StartAsync(ct); }
    async Task Fill(IProgress<DownloadProgress>? p, AIModelInfo m, CancellationToken ct) { for (int i = 1; i <= 20; i++) { await Task.Delay(40, ct); p?.Report(new(m.Name, m.File.Size * i / 20, m.File.Size)); Set(AIState.Downloading, "Downloading…", i / 20.0); } }
    public async Task DownloadModelAsync(string key, bool v, IProgress<DownloadProgress>? p, CancellationToken ct) { await Fill(p, ModelCatalog.Find(key)!, ct); _have.Add(key); if (v) Vision = true; Set(AIState.Ready, "Ready"); }
    public async Task StartAsync(CancellationToken ct) { if (!Installed) return; Set(AIState.Starting, "Loading Gemma 4 E4B…"); await Task.Delay(60, ct); Set(AIState.Ready, "Ready"); }
    public Task StopAsync() { Set(AIState.Stopped, "Model unloaded"); return Task.CompletedTask; }
    public Task ApplySettingsAsync(AISettings s) { _s = s; return Task.CompletedTask; }
    public ResourceUsage Usage() => new(Status.State is AIState.Ready or AIState.Busy ? 3_900_000_000 : 0, 5, 6_000_000_000, 17_179_869_184);
    public Task<IReadOnlyList<BenchmarkResult>> BenchmarkAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<BenchmarkResult>>([new(true, 602, 41.3, null)]);
    public IReadOnlyList<NetworkLogEntry> NetworkLog => [new(DateTimeOffset.Now.AddMinutes(-3), "search", "duckduckgo.com", "https://duckduckgo.com/html/", 200, 41_233), new(DateTimeOffset.Now.AddMinutes(-3), "page", "en.wikipedia.org", "https://en.wikipedia.org/wiki/Heat_pump", 200, 180_422), new(DateTimeOffset.Now.AddMinutes(-2), "page", "slow.example.com", "https://slow.example.com/a", null, 0)];
    public IReadOnlyList<ProviderHealth> ProviderHealth => [new(SearchProviderKind.Google, true, null, DateTimeOffset.Now.AddMinutes(12), "asked for a CAPTCHA"), new(SearchProviderKind.DuckDuckGo, true, DateTimeOffset.Now.AddMinutes(-3), null, null)];

    public async IAsyncEnumerable<AIEvent> AskAsync(long conv, string question, AskOptions o, [EnumeratorCancellation] CancellationToken ct)
    {
        LastOptions = o; LastQuestion = question; Asked++; Set(AIState.Busy, "Thinking…"); var text = new System.Text.StringBuilder(); var sources = new List<AISource>(); var x = new MessageExtras { ModelKey = "gemma4-e4b", ModelName = "Gemma 4 E4B" }; bool done = false; var thinking = "";
        long start = conv; if (o.Continue) text.Append(_store.Messages(conv)[^1].Text.TrimEnd(' ', '…'));
        try
        {
            if (!o.Incognito)
            {
                if (conv == 0) { conv = _store.CreateConversation(question.Length > 60 ? question[..57] + "…" : question.Split('\n')[0]); yield return new AIConversationStarted(conv); ConversationCreated?.Invoke(conv); }
                if (o.Regenerate && _store.Messages(conv) is { Count: > 0 } l && l[^1].Role == "assistant") _store.DeleteMessage(l[^1].Id);
                if (!o.Regenerate && !o.Continue) _store.AddMessage(conv, "user", question, web: o.WebSearch, documents: o.Documents?.Select(d => d.Path).ToList(), extras: new MessageExtras { Focus = o.Focus, ForcedTool = o.ForcedTool, ImagePaths = o.Images?.Select(i => i.Path).ToList() });
            }
            yield return new AIModelUsed("gemma4-e4b", o.ModelKey is { } k ? ModelCatalog.Find(k)!.Name : "Gemma 4 E4B");
            var events = o.Continue ? [new AIToken(" and that is the end of it.")] : Script.TryGetValue(question, out var s) ? s() : [new AIStep("think", "Thinking…"), new AIToken($"You asked: {question}")];
            if (o.Outside is { } outside) { var tools = await outside.ListAsync(ct); if (Pick(question) is { } p && tools.FirstOrDefault(t => t.Name == p.Tool) is { } tool) { var r = await outside.CallAsync(tool, p.Args, ct); events = [new AIToolResult(new ToolOutput("outside", tool.Name + " · " + tool.Server, r.Text, r.Refused ? "Not allowed, so nothing was done." : r.Text)), new AIToken(r.Refused ? "I didn't use the tool." : "It said: " + r.Text)]; } }
            foreach (var e in events)
            {
                if (e is AIToken t) { for (int i = 0; i < t.Text.Length; i += 6) { await Task.Delay(Delay, ct); var p = t.Text.Substring(i, Math.Min(6, t.Text.Length - i)); text.Append(p); yield return new AIToken(p); } continue; }
                if (e is AIThinking h) { thinking += h.Text; await Task.Delay(120, ct); } if (e is AISourcesFound f) sources.AddRange(f.Sources); if (e is AIToolResult r) x = x with { Tools = [.. x.Tools ?? [], r.Output] }; if (e is AIStep) await Task.Delay(Delay * 40, ct);
                yield return e;
            }
            done = true; yield return new AIDone(300, text.Length / 4, 2.4, false); await Task.Delay(30, ct);
            if (text.Length > 200) { var q = new List<string> { "How long does one last?", "What does it cost to run?" }; x = x with { FollowUps = q }; if (FollowMs > 0) await Task.Delay(FollowMs, ct); yield return new AIFollowUps(q); }
        }
        finally
        {
            Set(AIState.Ready, "Ready");
            if (!o.Incognito && conv != 0 && text.Length > 0) { if (o.Continue) _store.UpdateMessageText(_store.Messages(conv)[^1].Id, text.ToString()); else _store.AddMessage(conv, "assistant", text + (done ? "" : " …"), sources, web: o.WebSearch, extras: x with { Stopped = !done, Thinking = thinking.Length > 0 ? thinking : null }); }
        }
    }
    public ValueTask DisposeAsync() { _store.Dispose(); return ValueTask.CompletedTask; }
}
