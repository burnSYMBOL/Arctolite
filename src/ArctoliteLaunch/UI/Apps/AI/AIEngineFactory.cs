using System.Runtime.CompilerServices;
using Arctolite.Core.Apps.AI;

namespace Arctolite.UI.Apps.AI;

/// <summary>
/// Where the window gets its engine and document reader. The window only knows <see cref="IAIEngine"/>; the real
/// engine (Arctolite.Core.Apps.AI.AIEngine) is plugged in here. Only if <see cref="Create"/> is set to null does the
/// window run on <see cref="DemoAIEngine"/>, a stand-in that never touches the network or the disk.
/// </summary>
public static class AIEngineFactory
{
    /// <summary>(data folder, settings) → the engine. Wire to: <c>(dir, s) =&gt; new AIEngine(dir, s)</c>.</summary>
    public static Func<string, AISettings, IAIEngine>? Create { get; set; } = (dir, s) =>
    {
        // llama-server start problems (exit codes, retries, reinstalls, its log) go to Arctolite's local log file.
        LlamaStartup.Log ??= m => Arctolite.Services.Log.Warn(m);
        // 3.19: the automatic graphics-chip check defers on battery, battery saver and metered connections.
        return new AIEngine(dir, s) { PowerProbe = () => Arctolite.Services.PowerWatch.Facts };
    };

    /// <summary>Bytes the first-run download needs. Wire to <c>AIEngine.DownloadSizeBytes</c>.</summary>
    public static Func<AISettings, long>? DownloadSizeBytes { get; set; } = AIEngine.DownloadSizeBytes;

    /// <summary>Gemma's licence. Wire to <c>AIEngine.GemmaTermsUrl</c>.</summary>
    public static string GemmaTermsUrl { get; set; } = AIEngine.GemmaTermsUrl;

    /// <summary>
    /// Reads a document's text (PDF, DOCX, XLSX, TXT, MD, CSV, HTML). Runs on a worker thread. Wire to the engine's
    /// DocumentReader. Null = only plain text files (.txt, .md) are read.
    /// </summary>
    public static Func<string, AIDocument?>? ReadDocument { get; set; } = DocumentReader.Read;

    /// <summary>True while the window runs on the stand-in engine.</summary>
    public static bool IsDemo => Create is null;

    internal static IAIEngine Make(string dataDir, AISettings settings) =>
        Create is { } create ? create(dataDir, settings) : new DemoAIEngine(settings);

    internal static long DownloadSize(AISettings s)
    {
        try { if (DownloadSizeBytes is { } f) return f(s); } catch { }
        return 850L * 1024 * 1024;
    }

    /// <summary>The document's text, or null when it can't be read. Call off the UI thread.</summary>
    internal static AIDocument? Read(string path)
    {
        if (ReadDocument is { } read) return read(path);
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is not (".txt" or ".md" or ".markdown")) return null;
        var text = File.ReadAllText(path);
        if (text.Length > 200_000) text = text[..200_000];
        return new AIDocument(path, Path.GetFileName(path), text);
    }
}

/// <summary>
/// DEMO ONLY. A pretend engine so the window can be built and tried before the real engine is wired: the "download"
/// fills a progress bar, answers are a canned Markdown text with citations, history lives in memory. Nothing is
/// downloaded, nothing runs, nothing is saved.
/// </summary>
internal sealed class DemoAIEngine : IAIEngine
{
    AISettings _settings;
    AIStatus _status;
    bool _installed;
    readonly DemoStore _store = new();

    public DemoAIEngine(AISettings settings)
    {
        _settings = settings;
        _status = new AIStatus(AIState.NotInstalled, "Not installed (demo engine)");
    }

    public AIStatus Status => _status;
    public event Action<AIStatus>? StatusChanged;
    public event Action<long>? ConversationCreated;
    public bool IsInstalled => _installed;
    public IAIStore Store => _store;

    void Set(AIState s, string m, double? p = null) { _status = new AIStatus(s, m, p); StatusChanged?.Invoke(_status); }

    public async Task InstallAndStartAsync(IProgress<DownloadProgress>? progress, CancellationToken ct)
    {
        long total = AIEngineFactory.DownloadSize(_settings);
        Set(AIState.Downloading, "Downloading (demo)", 0);
        for (int i = 1; i <= 40; i++)
        {
            await Task.Delay(60, ct).ConfigureAwait(false);
            long done = total * i / 40;
            progress?.Report(new DownloadProgress(i < 4 ? "llama.cpp" : "Gemma 3 1B", done, total));
            Set(AIState.Downloading, "Downloading (demo)", i / 40.0);
        }
        _installed = true;
        await StartAsync(ct).ConfigureAwait(false);
    }

    public async Task StartAsync(CancellationToken ct)
    {
        if (!_installed) return;
        if (_status.State is AIState.Ready or AIState.Busy) return;
        Set(AIState.Starting, "Loading the model (demo)");
        await Task.Delay(400, ct).ConfigureAwait(false);
        Set(AIState.Ready, "Ready (demo engine)");
    }

    public Task StopAsync() { if (_installed) Set(AIState.Stopped, "Unloaded (demo)"); return Task.CompletedTask; }
    public Task ApplySettingsAsync(AISettings settings) { _settings = settings; return Task.CompletedTask; }

    public ResourceUsage Usage()
    {
        var gc = GC.GetGCMemoryInfo();
        long total = gc.TotalAvailableMemoryBytes;
        return new ResourceUsage(_status.State is AIState.Ready or AIState.Busy ? 1_100L * 1024 * 1024 : 0, _status.State == AIState.Busy ? 63 : 0.4, Math.Max(0, total - gc.MemoryLoadBytes), total);
    }

    public async IAsyncEnumerable<AIEvent> AskAsync(long conversationId, string question, AskOptions options, [EnumeratorCancellation] CancellationToken ct)
    {
        if (!_installed) { yield return new AIFailed("The model isn't installed yet."); yield break; }
        await StartAsync(ct).ConfigureAwait(false);
        Set(AIState.Busy, "Answering (demo)");
        try
        {
            if (conversationId == 0)
            {
                conversationId = _store.Create(question);
                yield return new AIConversationStarted(conversationId);
                ConversationCreated?.Invoke(conversationId);
            }
            if (!options.Regenerate) _store.Add(conversationId, "user", question, Array.Empty<AISource>());
            var sources = new List<AISource>();
            if (options.WebSearch)
            {
                yield return new AIStep("search", "Google");
                await Task.Delay(500, ct).ConfigureAwait(false);
                yield return new AIStep("search", "DuckDuckGo");
                await Task.Delay(400, ct).ConfigureAwait(false);
                sources.Add(new AISource(1, "Llama.cpp — LLM inference in C/C++", "https://github.com/ggml-org/llama.cpp", "github.com", "Inference of many models in pure C/C++ with CPU and GPU backends."));
                sources.Add(new AISource(2, "Gemma 3 model card", "https://ai.google.dev/gemma/docs/core/model_card_3", "ai.google.dev", "Gemma 3 models are multimodal, handling text and image input and generating text output."));
                sources.Add(new AISource(3, "What is retrieval-augmented generation?", "https://en.wikipedia.org/wiki/Retrieval-augmented_generation", "en.wikipedia.org", "RAG is a technique that grants generative models information retrieval capabilities."));
                yield return new AISourcesFound(sources);
                yield return new AIStep("read", $"Reading {sources.Count} pages…");
                await Task.Delay(600, ct).ConfigureAwait(false);
                yield return new AIStep("rank", "Picking the best passages…");
                await Task.Delay(250, ct).ConfigureAwait(false);
            }
            if (options.Documents is { Count: > 0 } docs)
            {
                yield return new AIStep("read", $"Reading {docs[0].Title}…");
                await Task.Delay(300, ct).ConfigureAwait(false);
            }
            yield return new AIStep("think", "Thinking…");
            await Task.Delay(500, ct).ConfigureAwait(false);
            var answer = DemoAnswer(question, sources.Count > 0, options.Documents);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            int count = 0;
            foreach (var piece in Pieces(answer))
            {
                ct.ThrowIfCancellationRequested();
                await Task.Delay(18, ct).ConfigureAwait(false);
                count++;
                yield return new AIToken(piece);
            }
            _store.Add(conversationId, "assistant", answer, sources);
            yield return new AIDone(320, count, sw.Elapsed.TotalSeconds, false);
        }
        finally { Set(AIState.Ready, "Ready (demo engine)"); }
    }

    static IEnumerable<string> Pieces(string s)
    {
        int i = 0;
        while (i < s.Length)
        {
            int n = Math.Min(s.Length - i, 3 + (i * 7 % 5));
            yield return s.Substring(i, n);
            i += n;
        }
    }

    static string DemoAnswer(string q, bool web, IReadOnlyList<AIDocument>? docs)
    {
        var doc = docs is { Count: > 0 } ? $"\n\nYou attached **{docs[0].Title}** ({docs[0].Text.Length:#,0} characters); the real engine reads it and answers from it.\n" : "";
        var cite = web ? " [1]" : "";
        var cite2 = web ? " [2][3]" : "";
        return $"""
            ## Demo answer
            This is the **demo engine**: the real one isn't wired yet, so here's a sample that shows how answers look.{doc}
            You asked: *{q.Replace("*", "")}*

            Arctolite AI runs a small model on your own PC with `llama-server`{cite}. With web search on it reads a few pages first and cites them{cite2}.

            - Private: questions stay on this PC
            - Fast: about 1 GB of memory
              - nested items work too
            - Optional web search with **clickable** citations

            1. Search the web
            2. Read the best pages
            3. Write one answer

            | Setting | Default |
            |---|---|
            | Context | 4096 tokens |
            | Pages read | 5 |

            ```csharp
            var engine = AIEngineFactory.Create?.Invoke(dir, settings);
            ```

            > Tip: press **Ctrl+/** for keyboard shortcuts.
            """;
    }

    // ---- 2.2: pretend model downloads (so the Models sheet can be tried)

    readonly HashSet<string> _downloaded = new(StringComparer.OrdinalIgnoreCase) { ModelCatalog.DefaultKey };
    public AISettings Settings => _settings;
    public bool IsModelInstalled(string key, bool withVision = false) => _installed && _downloaded.Contains(key) && (!withVision || _downloaded.Contains(key + "+vision"));
    public long ModelBytesOnDisk(string key) => IsModelInstalled(key) && ModelCatalog.Find(key) is { } m ? m.File.Size + (_downloaded.Contains(key + "+vision") ? m.Projector?.Size ?? 0 : 0) : 0;
    public bool DeleteModel(string key)
    {
        if (string.Equals(key, _settings.ModelKey, StringComparison.OrdinalIgnoreCase)) return false;
        _downloaded.Remove(key + "+vision");
        return _downloaded.Remove(key);
    }

    public async Task DownloadModelAsync(string key, bool withVision, IProgress<DownloadProgress>? progress, CancellationToken ct)
    {
        var m = ModelCatalog.Find(key) ?? throw new ArgumentException("Unknown model " + key);
        long total = m.File.Size + (withVision ? m.Projector?.Size ?? 0 : 0);
        for (int i = 1; i <= 50; i++)
        {
            await Task.Delay(80, ct).ConfigureAwait(false);
            progress?.Report(new DownloadProgress(m.Name + " (demo)", total * i / 50, total));
        }
        _downloaded.Add(key);
        if (withVision) _downloaded.Add(key + "+vision");
    }

    public Task<IReadOnlyList<BenchmarkResult>> BenchmarkAsync(CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<BenchmarkResult>>(new[] { new BenchmarkResult(false, 85, 14.2, null), new BenchmarkResult(true, 140, 19.5, null) });

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    sealed class DemoStore : IAIStore
    {
        readonly object _gate = new();
        readonly List<AIConversation> _convs = new();
        readonly Dictionary<long, List<AIMessage>> _msgs = new();
        long _next = 1, _nextMsg = 1;

        public long Create(string title)
        {
            lock (_gate)
            {
                var c = new AIConversation(_next++, title.Length > 60 ? title[..60] + "…" : title, DateTimeOffset.Now, false);
                _convs.Add(c);
                _msgs[c.Id] = new();
                return c.Id;
            }
        }

        public void Add(long id, string role, string text, IReadOnlyList<AISource> sources)
        {
            lock (_gate)
            {
                if (!_msgs.TryGetValue(id, out var list)) return;
                if (role == "assistant" && list.Count > 0 && list[^1].Role == "assistant") list.RemoveAt(list.Count - 1);
                list.Add(new AIMessage(_nextMsg++, role, text, sources, DateTimeOffset.Now));
                int i = _convs.FindIndex(c => c.Id == id);
                if (i >= 0) _convs[i] = _convs[i] with { Updated = DateTimeOffset.Now };
            }
        }

        public IReadOnlyList<AIConversation> Conversations(int limit = 200)
        {
            lock (_gate) return _convs.OrderByDescending(c => c.Pinned).ThenByDescending(c => c.Updated).Take(limit).ToList();
        }

        public IReadOnlyList<(AIConversation Conversation, string Snippet)> Search(string query, int limit = 50)
        {
            lock (_gate)
            {
                var r = new List<(AIConversation, string)>();
                foreach (var c in _convs)
                {
                    var m = _msgs[c.Id].FirstOrDefault(x => x.Text.Contains(query, StringComparison.OrdinalIgnoreCase));
                    if (m is null && !c.Title.Contains(query, StringComparison.OrdinalIgnoreCase)) continue;
                    var text = m?.Text ?? c.Title;
                    int at = Math.Max(0, text.IndexOf(query, StringComparison.OrdinalIgnoreCase) - 30);
                    r.Add((c, (at > 0 ? "…" : "") + text.Substring(at, Math.Min(120, text.Length - at)).Replace('\n', ' ')));
                }
                return r.Take(limit).ToList();
            }
        }

        public IReadOnlyList<AIMessage> Messages(long conversationId) { lock (_gate) return _msgs.TryGetValue(conversationId, out var l) ? l.ToList() : new List<AIMessage>(); }
        public void Rename(long id, string title) { lock (_gate) { int i = _convs.FindIndex(c => c.Id == id); if (i >= 0) _convs[i] = _convs[i] with { Title = title }; } }
        public void SetPinned(long id, bool pinned) { lock (_gate) { int i = _convs.FindIndex(c => c.Id == id); if (i >= 0) _convs[i] = _convs[i] with { Pinned = pinned }; } }
        public void Delete(long id) { lock (_gate) { _convs.RemoveAll(c => c.Id == id); _msgs.Remove(id); } }
        public void DeleteAll() { lock (_gate) { _convs.Clear(); _msgs.Clear(); } }
        public void ClearCache() { }

        void Change(long id, Func<AIConversation, AIConversation> f) { lock (_gate) { int i = _convs.FindIndex(c => c.Id == id); if (i >= 0) _convs[i] = f(_convs[i]); } }
        public void SetFolder(long id, string folder) => Change(id, c => c with { Folder = (folder ?? "").Trim() });
        public void SetTags(long id, IReadOnlyList<string> tags) => Change(id, c => c with { Tags = tags.ToList() });
        public IReadOnlyList<string> Folders() { lock (_gate) return _convs.Select(c => c.Folder).Where(f => f.Length > 0).Distinct().OrderBy(f => f).ToList(); }
        public int DeleteOlderThan(int days)
        {
            if (days <= 0) return 0;
            lock (_gate)
            {
                var old = _convs.Where(c => !c.Pinned && c.Updated < DateTimeOffset.Now.AddDays(-days)).Select(c => c.Id).ToList();
                foreach (var id in old) { _convs.RemoveAll(c => c.Id == id); _msgs.Remove(id); }
                return old.Count;
            }
        }

        public string ExportMarkdown(long id)
        {
            lock (_gate)
            {
                var c = _convs.FirstOrDefault(x => x.Id == id);
                if (c is null) return "";
                var sb = new System.Text.StringBuilder("# " + c.Title + "\n\n");
                foreach (var m in _msgs[id]) sb.Append(m.Role == "user" ? "**You:** " : "").Append(m.Text).Append("\n\n");
                return sb.ToString().TrimEnd() + "\n";
            }
        }
    }
}
