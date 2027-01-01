using System.Diagnostics;
using System.Net;
using System.Runtime.CompilerServices;
using System.Threading.Channels;

namespace Arctolite.Core.Apps.AI;

/// <summary>Timings of the last answer (for diagnostics and the harness).</summary>
public sealed record AnswerStats(double SearchSeconds, double ReadSeconds, double? FirstTokenSeconds, double TotalSeconds, int PromptTokens, int AnswerTokens, double? TokensPerSecond, bool FromCache);

/// <summary>
/// Arctolite AI's engine: llama.cpp (llama-server) with Gemma 3 1B, kept loaded between questions; web search with
/// provider fallback; parallel page reading; BM25 passage ranking; one streamed answer per question with [n]
/// citations; history, documents and caches in SQLite. See <see cref="IAIEngine"/>.
/// </summary>
public sealed partial class AIEngine : IAIEngine
{
    readonly string _dataDir;
    volatile AISettings _settings;
    readonly HttpClient _web, _pagesHttp, _download, _tools, _local;
    readonly bool _ownsHttp;
    readonly AIStore _store;
    readonly WebSearcher _searcher;
    readonly PageReader _reader;
    readonly LlamaServer _server;
    readonly SemaphoreSlim _startGate = new(1, 1);
    readonly SemaphoreSlim _answerGate = new(1, 1);
    readonly SystemUsage.CpuSampler _cpu = new();
    readonly CancellationTokenSource _life = new();
    readonly TimeProvider _time = TimeProvider.System;
    ITimer? _idleTimer;
    AIStatus _status;
    LlamaOptions? _running;
    bool _disposed;

    /// <summary>Gemma's licence; the setup screen shows it before the download.</summary>
    public static string GemmaTermsUrl => AIDownloads.GemmaTermsUrl;

    /// <summary>Where the default model is stored under a data folder.</summary>
    public static string DefaultModelPath(string dataDir) => AIDownloads.ModelPath(dataDir);

    /// <summary>Bytes the first download needs for these settings (llama.cpp for this PC plus the model, unless a custom model is set).</summary>
    public static long DownloadSizeBytes(AISettings s)
    {
        long total = AIDownloads.RuntimeFor(s.UseGpu)?.Size ?? 0;
        if (string.IsNullOrWhiteSpace(s.CustomModelPath)) total += (ModelCatalog.Find(s.ModelKey) ?? ModelCatalog.Default).File.Size;
        return total;
    }

    /// <summary>What still has to be downloaded for these settings (0 when everything is there).</summary>
    public long MissingDownloadBytes()
    {
        var s = _settings;
        long total = 0;
        if (AIDownloads.RuntimeFor(WantsGpu(s)) is { } rt && !AIDownloads.RuntimeInstalled(_dataDir, rt)) total += rt.Size;
        if (!ModelPresent(s)) total += (ModelCatalog.Find(s.ModelKey) ?? ModelCatalog.Default).File.Size;
        return total;
    }

    public AIEngine(string dataDir, AISettings settings, HttpClient? http = null) : this(dataDir, settings, http, null) { }

    /// <summary>With <paramref name="providers"/>, searches go through these instead of the standard ones (tests).</summary>
    public AIEngine(string dataDir, AISettings settings, HttpClient? http, IEnumerable<ISearchProvider>? providers) : this(dataDir, settings, http, null, providers) { }

    /// <summary>Every request goes through <paramref name="handler"/> (tests), still logged and still refused while offline.</summary>
    public AIEngine(string dataDir, AISettings settings, HttpMessageHandler handler, IEnumerable<ISearchProvider>? providers = null) : this(dataDir, settings, null, handler, providers) { }

    AIEngine(string dataDir, AISettings settings, HttpClient? http, HttpMessageHandler? handler, IEnumerable<ISearchProvider>? providers)
    {
        _dataDir = Path.GetFullPath(dataDir);
        Directory.CreateDirectory(_dataDir);
        _settings = settings;
        // Every client is wrapped by the network log (which also refuses everything while offline).
        HttpClient Logged(HttpMessageHandler inner, string purpose, bool disposeInner = true) =>
            new(new NetworkLogHandler(inner, _netLog, purpose, () => _settings.Offline), disposeHandler: disposeInner);
        if (http is not null)
        {
            _web = _pagesHttp = _download = _tools = http;
        }
        else if (handler is not null)
        {
            _ownsHttp = true;
            _web = Logged(handler, "search", false);
            _pagesHttp = Logged(handler, "page", false);
            _download = Logged(handler, "download", false);
            _tools = Logged(handler, "tool server", false);
        }
        else
        {
            _ownsHttp = true;
            _web = Configure(Logged(NewWebHandler(cookies: true), "search"), TimeSpan.FromSeconds(30));     // search engines (some need their session cookie)
            _pagesHttp = Configure(Logged(NetGuard.CreatePageHandler(), "page"), TimeSpan.FromSeconds(30)); // result pages: no cookies, public addresses only
            _download = Logged(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.None, ConnectTimeout = TimeSpan.FromSeconds(15) }, "download");
            _download.Timeout = Timeout.InfiniteTimeSpan;
            _tools = Logged(McpClient.Handler(), "tool server");
            _tools.Timeout = Timeout.InfiniteTimeSpan; // (each question has a limit of its own)
        }
        _local = new HttpClient(new SocketsHttpHandler { UseProxy = false, UseCookies = false, ConnectTimeout = TimeSpan.FromSeconds(3), PooledConnectionIdleTimeout = TimeSpan.FromMinutes(5) }) { Timeout = Timeout.InfiniteTimeSpan };
        _store = new AIStore(Path.Combine(_dataDir, "ai.db"));
        _searcher = new WebSearcher(_store, providers ?? WebSearcher.DefaultProviders(_web, () => _settings));
        _reader = new PageReader(_pagesHttp, _store) { CacheAge = TimeSpan.FromHours(Math.Max(1, settings.CacheHours)) };
        _server = new LlamaServer(_local);
        _status = IsInstalled ? new AIStatus(AIState.Stopped, "Ready to start") : new AIStatus(AIState.NotInstalled, "Needs a one-time download");
        // Old cache entries (and, when the user asked for it, old conversations) go in the background.
        _ = Task.Run(() =>
        {
            try { _store.PruneCache(TimeSpan.FromHours(Math.Max(1, settings.CacheHours) * 7)); } catch (Exception) { }
            try { if (settings.AutoDeleteDays > 0) _store.DeleteOlderThan(settings.AutoDeleteDays); } catch (Exception) { }
        });
    }

    static HttpClient Configure(HttpClient c, TimeSpan timeout)
    {
        c.Timeout = timeout;
        c.DefaultRequestVersion = HttpVersion.Version20;
        c.DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower;
        return c;
    }

    static SocketsHttpHandler NewWebHandler(bool cookies) => new()
    {
            AutomaticDecompression = DecompressionMethods.All,
            UseCookies = cookies,
            CookieContainer = new CookieContainer(),
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 6,
            ConnectTimeout = TimeSpan.FromSeconds(5),
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            PooledConnectionIdleTimeout = TimeSpan.FromSeconds(90),
            MaxConnectionsPerServer = 6,
            EnableMultipleHttp2Connections = true,
        };

    public IAIStore Store => _store;
    /// <summary>The store with its extra features (documents, caches, back-off).</summary>
    public AIStore Database => _store;
    public AISettings Settings => _settings;
    /// <summary>Each provider tried for the last web search, with how it went.</summary>
    public IReadOnlyList<SearchAttempt> LastSearchAttempts { get; private set; } = Array.Empty<SearchAttempt>();
    public AnswerStats? LastAnswerStats { get; private set; }
    /// <summary>The messages sent to the model for the last answer (diagnostics).</summary>
    public IReadOnlyList<ChatMessage>? LastPrompt { get; private set; }

    public AIStatus Status => _status;
    public event Action<AIStatus>? StatusChanged;
    public event Action<long>? ConversationCreated;

    void SetStatus(AIState state, string message, double? progress = null)
    {
        var s = new AIStatus(state, message, progress);
        _status = s;
        try { StatusChanged?.Invoke(s); } catch (Exception) { /* a listener's problem isn't ours */ }
    }

    // ---------------------------------------------------------------- install and run

    /// <summary>The model the settings choose (custom .gguf when it exists, else the catalog model).</summary>
    ModelChoice SettingsModel(AISettings s) => ChooseModel(s, null, false, _dataDir, File.Exists, out _)!;

    bool ModelPresent(AISettings s) => SettingsModel(s) is var c && (c.Info is { } m ? ModelComplete(_dataDir, m) : File.Exists(c.Path));

    /// <summary>
    /// A catalog model is downloaded when its file is in place: downloads go to a .part file and are moved there only
    /// after their size and SHA-256 matched, so the file's presence is the verified state (rehashing 0.8–20 GB on
    /// every check would freeze the callers). Everything asks this one place (island, Center, intro, window).
    /// </summary>
    internal static bool ModelComplete(string dataDir, AIModelInfo m) => File.Exists(ModelFile(dataDir, m));

    /// <summary>Whether the llama.cpp runtime these settings need is unpacked.</summary>
    public bool RuntimeReady => AIDownloads.RuntimeFor(WantsGpu(_settings)) is { } rt && AIDownloads.RuntimeInstalled(_dataDir, rt);

    /// <summary>
    /// Scans the unpacked llama.cpp runtime's imports (Windows; null elsewhere or when it isn't unpacked): lets setup
    /// offer Microsoft's Visual C++ runtime up front instead of failing at the first start. Blocking: call off the UI thread.
    /// </summary>
    public DependencyReport? CheckRuntime()
    {
        if (AIDownloads.RuntimeFor(WantsGpu(_settings)) is not { } rt || !AIDownloads.RuntimeInstalled(_dataDir, rt)) return null;
        var report = RuntimeDependencies.ScanThisPc(AIDownloads.RuntimeDir(_dataDir, rt));
        if (report is { Clean: false }) LlamaStartup.Note("AI: runtime check: " + report.Summary);
        return report;
    }

    public AISetupNeeds SetupNeeds()
    {
        var s = _settings;
        var c = SettingsModel(s);
        long rtBytes = AIDownloads.RuntimeFor(WantsGpu(s))?.Size ?? 0;
        return AISetupNeeds.For(c.Name, c.Info?.File.Size ?? 0, ModelPresent(s), RuntimeReady, rtBytes);
    }

    public async Task DownloadRuntimeAsync(IProgress<DownloadProgress>? progress, CancellationToken ct)
    {
        if (_settings.Offline) throw new InvalidOperationException(OfflineDownloadMessage);
        var rt = AIDownloads.RuntimeFor(WantsGpu(_settings)) ?? throw new PlatformNotSupportedException("llama.cpp has no prebuilt server for this processor");
        if (AIDownloads.RuntimeInstalled(_dataDir, rt)) return;
        await Task.Run(() => FetchRuntimeAsync(rt, progress, ct), ct).ConfigureAwait(false);
        if (_status.State == AIState.NotInstalled && IsInstalled) SetStatus(AIState.Stopped, "Ready to start");
    }

    /// <summary>Downloads the pinned runtime archive, unpacks it and deletes the archive (one runtime download at a time).</summary>
    async Task FetchRuntimeAsync(AIAsset rt, IProgress<DownloadProgress>? progress, CancellationToken ct)
    {
        await _runtimeGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (AIDownloads.RuntimeInstalled(_dataDir, rt)) { progress?.Report(new DownloadProgress("llama.cpp", rt.Size, rt.Size)); return; }
            if (rt.Url.Length == 0) throw new InvalidOperationException("Part of Arctolite AI is missing: the app was moved or deleted while it was open. Quit it and open it again."); // the engine inside the app: nothing to download
            var archive = Path.Combine(_dataDir, "downloads", rt.Name);
            await AIDownloads.DownloadAsync(_download, rt, archive, progress, "llama.cpp", ct).ConfigureAwait(false);
            AIDownloads.InstallRuntime(archive, rt, _dataDir);
            try { File.Delete(archive); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        finally { _runtimeGate.Release(); }
    }

    readonly SemaphoreSlim _runtimeGate = new(1, 1);

    public bool IsInstalled
    {
        get
        {
            var s = _settings;
            var rt = AIDownloads.RuntimeFor(WantsGpu(s));
            return rt is not null && AIDownloads.RuntimeInstalled(_dataDir, rt) && ModelPresent(s);
        }
    }

    public async Task InstallAndStartAsync(IProgress<DownloadProgress>? progress, CancellationToken ct)
    {
        var s = _settings;
        if (s.Offline && !IsInstalled) throw new InvalidOperationException(OfflineDownloadMessage);
        var model = SettingsModel(s);
        var rt = AIDownloads.RuntimeFor(WantsGpu(s)) ?? throw new PlatformNotSupportedException("llama.cpp has no prebuilt server for this processor");
        var tasks = new List<Task>();
        var done = new Dictionary<string, (long Done, long Total)>();
        double lastShown = -1;
        void Report(DownloadProgress p)
        {
            progress?.Report(p);
            double frac;
            lock (done)
            {
                done[p.What] = (p.Done, p.Total);
                frac = done.Values.Sum(v => (double)v.Done) / Math.Max(1, done.Values.Sum(v => (double)v.Total));
            }
            if (frac - lastShown >= 0.005 || frac >= 1)
            {
                lastShown = frac;
                SetStatus(AIState.Downloading, $"Downloading… {frac:P0}", frac);
            }
        }
        IProgress<DownloadProgress> direct = new DirectProgress(Report);

        try
        {
            SetStatus(AIState.Downloading, "Downloading…", 0);
            if (!AIDownloads.RuntimeInstalled(_dataDir, rt))
            {
                lock (done) done["llama.cpp"] = (0, rt.Size);
                tasks.Add(Task.Run(() => FetchRuntimeAsync(rt, direct, ct), ct));
            }
            if (model.Info is { } info && !ModelComplete(_dataDir, info))
            {
                lock (done) done[info.Name] = (0, info.File.Size);
                tasks.Add(Task.Run(() => AIDownloads.DownloadAsync(_download, info.File, model.Path, direct, info.Name, ct), ct));
            }
            await Task.WhenAll(tasks).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            SetStatus(IsInstalled ? AIState.Stopped : AIState.NotInstalled, "Download paused");
            throw;
        }
        catch (Exception ex)
        {
            SetStatus(AIState.Failed, "Download failed: " + ex.Message);
            throw;
        }
        // The download is done and kept: a start failure is reported as such (with Try again), never as a failed download.
        try { await StartAsync(ct).ConfigureAwait(false); }
        catch (Exception ex) when (ex is not OperationCanceledException) { throw new AIEngineStartException(ex); }
    }

    sealed class DirectProgress(Action<DownloadProgress> report) : IProgress<DownloadProgress>
    {
        public void Report(DownloadProgress value) => report(value);
    }

    /// <summary>How to run <paramref name="c"/> with these settings on this PC (threads, context, 8-bit cache, vision, draft, local API).</summary>
    LlamaOptions OptionsFor(AISettings s, ModelChoice c, bool gpu, bool? runtimeGpu = null)
    {
        var rt = AIDownloads.RuntimeFor(runtimeGpu ?? WantsGpu(s)) ?? throw new PlatformNotSupportedException("llama.cpp has no prebuilt server for this processor");
        var exe = AIDownloads.ServerExe(AIDownloads.RuntimeDir(_dataDir, rt));
        int threads = s.Threads > 0 ? Math.Clamp(s.Threads, 1, 64) : LlamaOptions.AutoThreads();
        if (SavingBattery) threads = LlamaOptions.SaverThreads(SystemUsage.PhysicalCores(), threads);
        var projector = c.Projector;
        if (projector is null && s.KeepVisionLoaded && c.Info is { } info && ProjectorFile(_dataDir, info) is { } pf && File.Exists(pf)) projector = pf;
        string? draft = null;
        if (s.DraftModel && c.Key == DraftTargetKey && (projector is null || DraftWithVision)
            && ModelCatalog.Find(DraftKey) is { } d && File.Exists(ModelFile(_dataDir, d)))
            draft = ModelFile(_dataDir, d);
        var o = new LlamaOptions(exe, c.Path, ContextFor(s, c.Info), threads, gpu)
        {
            Projector = projector, CompactCache = s.CompactMemory, CompactV = CompactVFor(s.CompactMemory, ContextFor(s, c.Info), c.Key), DraftModel = draft,
        };
        // 3.19: a folder for the saved system-prompt prefix (llama-server refuses to start if it doesn't exist).
        if (!_slotFilesOff && AIHost.BundledRuntime is null && PromptPrefix.Supported(o) && PromptPrefix.FolderFor(_dataDir) is { } slots)
        {
            try { Directory.CreateDirectory(slots); o = o with { SlotSavePath = slots }; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        if (AIHost.BundledRuntime is not null) o = o with { Bundled = true, SleepSeconds = s.LocalApi ? 300 : s.KeepModelLoaded ? null : 900 };
        if (s.LocalApi) o = o with { FixedPort = Math.Clamp(s.LocalApiPort, 1024, 65535), ApiKey = EnsureLocalApiKey(s) };
        return o;
    }

    public Task StartAsync(CancellationToken ct) => EnsureStartedAsync(ct);

    /// <summary>
    /// Makes sure llama-server runs <paramref name="choice"/> (null = the settings' model) with the current settings,
    /// restarting it only when something it uses differs. A loaded vision part stays loaded for the same model. When
    /// another answer is being written (and the caller doesn't hold the answer gate) a needed restart waits for the
    /// next call that does, so an answer is never cut off.
    /// </summary>
    async Task<ModelChoice> EnsureStartedAsync(CancellationToken ct, ModelChoice? choice = null, bool holdingAnswerGate = false)
    {
        await _startGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            CancelIdleTimer();
            var s = _settings;
            var c = choice ?? SettingsModel(s);
            // After the graphics chip failed once, run on the processor until the settings change.
            bool gpu = WantsGpu(s) && !_gpuFailed;
            var wanted = OptionsFor(s, c, gpu);
            if (wanted.Projector is null && _running?.Projector is { } loaded && _running.ModelPath == wanted.ModelPath)
            {
                // Keep the vision part until the model restarts for another reason.
                var withVision = OptionsFor(s, c with { Projector = loaded }, gpu);
                if (_running == withVision) wanted = withVision;
            }
            if (_server.IsRunning && _running == wanted) { if (_status.State is not AIState.Busy) SetStatus(AIState.Ready, ReadyMessage()); Touch(); ScheduleIdleUnload(); return c; }
            if (_server.IsRunning && !holdingAnswerGate && _answerGate.CurrentCount == 0 && _running is { } busy)
                return RunningChoice(busy) ?? c; // an answer is being written: switch later
            if (!File.Exists(wanted.ServerExe) || !File.Exists(wanted.ModelPath) || AIDownloads.RuntimeFor(gpu) is not { } rt0 || !AIDownloads.RuntimeInstalled(_dataDir, rt0))
            {
                if (choice is null || !IsInstalled) SetStatus(AIState.NotInstalled, "Needs a one-time download");
                throw new InvalidOperationException(choice is { Info: { } i } && !File.Exists(wanted.ModelPath)
                    ? $"{i.Name} isn't downloaded yet — download it in Models first."
                    : "Arctolite AI isn't installed yet (llama.cpp and the model need downloading).");
            }
            _memoryWarning = MemoryWarning(c, wanted);
            SetStatus(AIState.Starting, $"Loading {c.Name}…" + (_memoryWarning is null ? "" : " " + _memoryWarning));
            try
            {
                _running = null;
                try { await StartServerAsync(wanted, ct).ConfigureAwait(false); }
                catch (LlamaStartException ex) when (wanted.SlotSavePath is not null && (ex.Details + ex.Message).Contains("slot-save-path", StringComparison.OrdinalIgnoreCase))
                {
                    // The saved-prompt folder is the problem: never let it stop the model (no slot files this session).
                    LlamaStartup.Note("AI: llama-server refused --slot-save-path; starting without saved prompts");
                    _slotFilesOff = true;
                    wanted = wanted with { SlotSavePath = null };
                    await StartServerAsync(wanted, ct).ConfigureAwait(false);
                }
                _running = wanted;
                // 3.19: the fixed system prompt is processed (or put back from its slot file) now, while nobody waits;
                // on the graphics chip this is also the check that it really computes.
                if (!await PrewarmAsync(wanted, s, c, ct).ConfigureAwait(false) && wanted.UseGpu)
                    throw new InvalidOperationException("The graphics chip loaded the model but couldn't run it. " + FirstLine(_prewarmError ?? ""));
            }
            catch (Exception ex) when (wanted.UseGpu && AIHost.BundledRuntime is null && ex is not OperationCanceledException && !(ex is LlamaStartException l && LlamaStartup.IsBlocked(l.Problem)))
            {
                // No usable Vulkan driver: the same build runs on the processor (Automatic remembers it).
                LlamaStartup.Note("AI: graphics chip failed, using the processor: " + FirstLine(ex.Message));
                RememberGpuFailure(c, ex.Message);
                var cpu = wanted with { UseGpu = false };
                _gpuFailed = true;
                _running = null;
                await StartServerAsync(cpu, ct).ConfigureAwait(false);
                _running = cpu;
                await PrewarmAsync(cpu, s, c, ct).ConfigureAwait(false);
                SetStatus(AIState.Ready, ReadyMessage());
                Touch();
                ScheduleIdleUnload();
                return c;
            }
            SetStatus(AIState.Ready, ReadyMessage());
            Touch();
            ScheduleIdleUnload(); // a preloaded or warmed model that's never asked is let go too
            ScheduleAutoCheck(TimeSpan.FromSeconds(45));
            return c;
        }
        catch (OperationCanceledException)
        {
            SetStatus(IsInstalled ? AIState.Stopped : AIState.NotInstalled, "Stopped");
            throw;
        }
        catch (Exception ex) when (ex is not InvalidOperationException || _status.State != AIState.NotInstalled)
        {
            SetStatus(AIState.Failed, "The model couldn't start: " + FirstLine(ex.Message));
            throw;
        }
        finally { _startGate.Release(); }
    }

    string? _memoryWarning;
    string ReadyMessage() => _gpuFailed && _settings.Processor == AIProcessor.GraphicsChip ? GpuFallbackMessage : _memoryWarning is null ? "Ready" : "Ready — " + _memoryWarning;

    /// <summary>A warning when the model needs more memory than is free (it still starts: Windows pages, it's just slow).</summary>
    static string? MemoryWarning(ModelChoice c, LlamaOptions o)
    {
        if (c.Info is not { } info) return null;
        long need = info.RamBytes + (o.Projector is not null ? info.Projector?.Size ?? 0 : 0) + (o.DraftModel is not null ? ModelCatalog.Find(DraftKey)?.RamBytes ?? 0 : 0);
        var (free, _) = SystemUsage.Memory();
        if (free <= 0 || need <= free) return null;
        return $"{info.Name} needs about {need / 1e9:F1} GB of memory but only {free / 1e9:F1} GB is free, so it may be slow; closing other apps helps.";
    }

    /// <summary>The catalog model a running server holds (for when a switch has to wait).</summary>
    ModelChoice? RunningChoice(LlamaOptions o)
    {
        foreach (var m in ModelCatalog.All)
            if (PathEquals(ModelFile(_dataDir, m), o.ModelPath)) return new ModelChoice(m.Key, m.Name, o.ModelPath, m, o.Projector);
        return new ModelChoice(CustomKey, Path.GetFileNameWithoutExtension(o.ModelPath), o.ModelPath, null, o.Projector);
    }

    static string FirstLine(string s) => s.Split('\n')[0];

    const string GpuFallbackMessage = "Ready (the graphics chip couldn't be used, so the processor runs the model)";
    volatile bool _gpuFailed;

    /// <summary>Forgets every search provider's cool-down (they're all tried again on the next search).</summary>
    public void ResetSearchBackoff() => _store.ClearAllBackoffs();

    public async Task StopAsync()
    {
        await _startGate.WaitAsync().ConfigureAwait(false);
        try
        {
            CancelIdleTimer();
            await _server.StopAsync().ConfigureAwait(false);
            _running = null;
            SetStatus(IsInstalled ? AIState.Stopped : AIState.NotInstalled, IsInstalled ? "Model unloaded" : "Needs a one-time download");
        }
        finally { _startGate.Release(); }
    }

    public async Task ApplySettingsAsync(AISettings settings)
    {
        var old = _settings;
        _settings = settings;
        _reader.CacheAge = TimeSpan.FromHours(Math.Max(1, settings.CacheHours));
        bool modelChanged = old.ContextSize != settings.ContextSize || old.Threads != settings.Threads || old.Processor != settings.Processor || old.CustomModelPath != settings.CustomModelPath
            || old.ModelKey != settings.ModelKey || old.CompactMemory != settings.CompactMemory || old.DraftModel != settings.DraftModel;
        if (modelChanged) _gpuFailed = false; // try the graphics chip again with the new settings
        if (old.Processor != settings.Processor || old.ModelKey != settings.ModelKey) { _checkTries = 0; ScheduleAutoCheck(TimeSpan.FromSeconds(20)); }
        if (!IsInstalled)
        {
            if (_server.IsRunning && _answerGate.CurrentCount > 0) await StopAsync().ConfigureAwait(false);
            SetStatus(AIState.NotInstalled, "Needs a download for the new settings");
            return;
        }
        // Restart only when what llama-server runs with actually differs, and never under an answer (the next
        // question picks the change up instead).
        if (_server.IsRunning && await _answerGate.WaitAsync(0).ConfigureAwait(false))
        {
            try { await EnsureStartedAsync(_life.Token, null, holdingAnswerGate: true).ConfigureAwait(false); }
            finally { _answerGate.Release(); }
        }
        ScheduleIdleUnload(); // re-armed (or cancelled) for the new "Free memory when the AI is idle" choice
    }

    // ---------------------------------------------------------------- idle unload (3.18)

    int _holds;
    long _lastUseTicks = DateTimeOffset.UtcNow.UtcTicks;
    readonly object _idleLock = new();

    DateTimeOffset LastUse => new(Interlocked.Read(ref _lastUseTicks), TimeSpan.Zero);
    void Touch() => Interlocked.Exchange(ref _lastUseTicks, _time.GetUtcNow().UtcTicks);

    /// <summary>
    /// Keeps the model loaded until the returned handle is disposed (voice chat, an AI window in front, the island or
    /// quick-ask bar open, a request from search to answer). The idle time counts from the release.
    /// </summary>
    public IDisposable HoldLoaded(string why)
    {
        Interlocked.Increment(ref _holds);
        Touch();
        CancelIdleTimer();
        return new Hold(this);
    }

    sealed class Hold(AIEngine e) : IDisposable
    {
        int _done;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _done, 1) != 0) return;
            e.Touch();
            if (Interlocked.Decrement(ref e._holds) <= 0) e.ScheduleIdleUnload();
        }
    }

    /// <summary>
    /// Someone is about to ask (the island opened, typing or speaking started): loads the model in the background if
    /// it was unloaded, so the load overlaps with the input; otherwise just restarts the idle clock. Never throws.
    /// </summary>
    public void Warm()
    {
        if (_disposed || !IsInstalled) return;
        Touch();
        if (_server.IsRunning) { ScheduleIdleUnload(); return; }
        if (_status.State is AIState.Starting or AIState.Busy or AIState.Downloading) return;
        _ = Task.Run(async () =>
        {
            try { await EnsureStartedAsync(_life.Token).ConfigureAwait(false); }
            catch (Exception ex) { LlamaStartup.Note("AI: warm start: " + FirstLine(ex.Message)); }
        });
    }

    /// <summary>(Re)arms the idle check from the settings (<see cref="AIIdlePolicy"/>).</summary>
    void ScheduleIdleUnload()
    {
        if (_disposed) return;
        var now = _time.GetUtcNow();
        var d = AIIdlePolicy.Decide(_settings, _server.IsRunning, _answerGate.CurrentCount == 0, Volatile.Read(ref _holds), LastUse, now, out var due);
        lock (_idleLock)
        {
            CancelIdleTimer();
            if (d == AIIdlePolicy.Decision.Keep) return;
            var wait = d == AIIdlePolicy.Decision.Unload ? TimeSpan.FromSeconds(1) : due - now;
            if (wait < TimeSpan.FromSeconds(1)) wait = TimeSpan.FromSeconds(1);
            _idleTimer = _time.CreateTimer(_ => OnIdleTimer(), null, wait, Timeout.InfiniteTimeSpan);
        }
    }

    void OnIdleTimer()
    {
        if (_disposed) return;
        bool Unloading() => AIIdlePolicy.Decide(_settings, _server.IsRunning, false, Volatile.Read(ref _holds), LastUse, _time.GetUtcNow(), out _) == AIIdlePolicy.Decision.Unload;
        if (!Unloading()) { ScheduleIdleUnload(); return; }
        // Holding the answer gate while unloading, so an answer (or summary, follow-ups…) can't start in between.
        if (!_answerGate.Wait(0)) { ScheduleIdleUnload(); return; } // answering: try later
        _ = Task.Run(async () =>
        {
            try
            {
                if (!Unloading()) return; // warmed or held meanwhile
                LlamaStartup.Note("AI: model unloaded after being idle (frees its memory; it reloads on the next question)");
                await StopAsync().ConfigureAwait(false);
            }
            catch (Exception ex) { LlamaStartup.Note("AI: idle unload: " + ex.Message); }
            finally { _answerGate.Release(); }
        });
    }

    void CancelIdleTimer()
    {
        lock (_idleLock)
        {
            _idleTimer?.Dispose();
            _idleTimer = null;
        }
    }

    // ---------------------------------------------------------------- answering

    public IAsyncEnumerable<AIEvent> AskAsync(long conversationId, string question, AskOptions options, CancellationToken ct)
    {
        var channel = Channel.CreateUnbounded<AIEvent>(new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });
        return Run(channel, conversationId, question, options, ct);
    }

    async IAsyncEnumerable<AIEvent> Run(Channel<AIEvent> channel, long conversationId, string question, AskOptions options, [EnumeratorCancellation] CancellationToken ct)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _life.Token);
        var work = Task.Run(async () =>
        {
            // Searching, reading pages and running tools come before the answer gate: hold the model the whole time.
            using var hold = HoldLoaded("answer");
            PreemptBackgroundWork(); // 3.19: a background speed test never makes a question wait
            try { await AnswerAsync(channel.Writer, conversationId, question, options, linked.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { }
            catch (Exception ex) { channel.Writer.TryWrite(new AIFailed(ex.Message) { NeedsVcRuntime = LlamaStartup.NeedsVcRuntime(ex) }); }
            finally { channel.Writer.TryComplete(); }
        });
        await foreach (var e in channel.Reader.ReadAllAsync(ct).ConfigureAwait(false))
            yield return e;
        await work.ConfigureAwait(false);
    }

    static string TitleFor(string question)
    {
        var line = question.Trim().Split('\n')[0].Trim();
        if (line.Length <= 60) return line;
        int cut = line.LastIndexOf(' ', 57);
        return line[..(cut > 20 ? cut : 57)].TrimEnd(',', ';', ':') + "…";
    }

    public static string ProviderName(SearchProviderKind k) => k switch
    {
        SearchProviderKind.DuckDuckGo => "DuckDuckGo",
        SearchProviderKind.WebSearchRs => "websearch-rs",
        _ => k.ToString(),
    };

    async Task AnswerAsync(ChannelWriter<AIEvent> output, long conversationId, string question, AskOptions options, CancellationToken ct)
    {
        var total = Stopwatch.StartNew();
        var s = _settings;
        question = question.Trim();
        if (question.Length == 0 && !options.Continue) { output.TryWrite(new AIFailed("Please type a question.")); return; }
        void Emit(AIEvent e) => output.TryWrite(e);

        // Regenerate without the pictures (a caller that didn't read them again): the question's saved pictures.
        if (options.Regenerate && options.Images is null && !options.Incognito && conversationId != 0)
            options = options with { Images = SavedImages(conversationId) };

        // The model (override, pictures), length and thinking are settled before anything is saved.
        var plan = PlanAnswer(s, options, out var planError);
        if (plan is null) { Emit(new AIFailed(planError ?? "This question can't be answered right now.")); return; }
        s = plan.Settings;

        // Incognito: no conversation, nothing saved; the earlier turns come with the options.
        if (options.Incognito)
        {
            if (options.Continue) await ContinueAsync(output, 0, options, plan, total, ct).ConfigureAwait(false);
            else await AnswerInConversationAsync(output, 0, question, options, total, s, plan, ct).ConfigureAwait(false);
            return;
        }

        // The conversation.
        long conv = conversationId;
        if (options.Continue && (conv == 0 || !_store.ConversationExists(conv))) { Emit(new AIFailed("There's no answer to continue.")); return; }
        if (conv == 0 || !_store.ConversationExists(conv))
        {
            conv = _store.CreateConversation(TitleFor(question));
            output.TryWrite(new AIConversationStarted(conv));
            try { ConversationCreated?.Invoke(conv); } catch (Exception) { }
        }
        // One answer at a time per conversation: a stopped answer saves its partial text before the next question is
        // saved, so messages never end up out of order.
        var gate = _conversationGates.GetOrAdd(conv, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (options.Continue) await ContinueAsync(output, conv, options, plan, total, ct).ConfigureAwait(false);
            else await AnswerInConversationAsync(output, conv, question, options, total, s, plan, ct).ConfigureAwait(false);
        }
        finally { gate.Release(); }
    }

    readonly System.Collections.Concurrent.ConcurrentDictionary<long, SemaphoreSlim> _conversationGates = new();

    async Task AnswerInConversationAsync(ChannelWriter<AIEvent> output, long conv, string question, AskOptions options, Stopwatch total, AISettings s, AnswerPlan plan, CancellationToken ct)
    {
        void Emit(AIEvent e) => output.TryWrite(e);
        var docPaths = options.Documents is { Count: > 0 } ds ? ds.Select(d => d.Path).ToList() : null;
        bool incognito = options.Incognito;
        var stored = incognito ? new List<AIMessage>() : _store.Messages(conv).ToList();
        // A branch's first turns are in another conversation: then the app says what came before (AIHost.LongHistory; before, only private chats did).
        bool told = AIHost.LongHistory && options.History is { Count: > 0 } && !incognito;
        var previous = incognito || told ? (options.History?.ToList() ?? new List<AIMessage>()) : stored;
        bool saveQuestion = !incognito;
        if (options.Regenerate)
        {
            // Re-answer the last question: its answer is replaced, the question stays saved once (and leaves the
            // history sent to the model, since it's asked again now).
            if (previous.Count > 0 && previous[^1].Role == "assistant") { if (!incognito && !told) _store.DeleteMessage(previous[^1].Id); previous.RemoveAt(previous.Count - 1); }
            if (previous.Count > 0 && previous[^1].Role == "user") { previous.RemoveAt(previous.Count - 1); saveQuestion = false; }
            if (told) { if (stored.Count > 0 && stored[^1].Role == "assistant") _store.DeleteMessage(stored[^1].Id); saveQuestion = stored.Count == 0; }
        }
        else if (!incognito && options.ModelKey is null && plan.Images is null && Replay(previous, question, options) is { } replay)
        {
            // The same question again within a few minutes in the same conversation: the same answer, instantly.
            _store.AddMessage(conv, "user", question, web: options.WebSearch, documents: docPaths, extras: QuestionExtras(options));
            Emit(new AIStep("cache", "Same question as a moment ago…"));
            if (replay.Sources.Count > 0) Emit(new AISourcesFound(replay.Sources));
            Emit(new AIToken(replay.Text));
            _store.AddMessage(conv, "assistant", replay.Text, replay.Sources, web: options.WebSearch, documents: docPaths, extras: replay.Extras);
            LastAnswerStats = new AnswerStats(0, 0, total.Elapsed.TotalSeconds, total.Elapsed.TotalSeconds, 0, 0, null, true);
            Emit(new AIDone(0, 0, total.Elapsed.TotalSeconds, true));
            return;
        }
        if (saveQuestion) _store.AddMessage(conv, "user", question, web: options.WebSearch, documents: docPaths, extras: QuestionExtras(options));

        void Answered(ToolOutput instant)
        {
            if (IsOffline) Emit(new AIStep("offline", "Offline — answered on this PC"));
            Emit(new AIToolResult(instant));
            var text = instant.Markdown ?? instant.Text;
            if (!incognito) _store.AddMessage(conv, "assistant", text, web: options.WebSearch, documents: docPaths, extras: new MessageExtras { Tools = new() { instant } });
            LastAnswerStats = new AnswerStats(0, 0, total.Elapsed.TotalSeconds, total.Elapsed.TotalSeconds, 0, 0, null, false);
            Emit(new AIDone(0, 0, total.Elapsed.TotalSeconds, false));
        }

        // Built-in tools first: an instant answer (2+2, a UUID) needs no model at all.
        var tools = await RunToolsAsync(question, options, Emit, ct).ConfigureAwait(false);
        if (tools.Question is { Length: > 0 } stripped) question = stripped; // "/weather Paris" → "Paris" for the search and the model
        if (tools.Instant is { } instant) { Answered(instant); return; }

        // Load (or switch) the model while searching — unless another answer is being written right now.
        Task ready = _answerGate.CurrentCount > 0 || !_server.IsRunning ? EnsureStartedAsync(ct, plan.Model) : Task.CompletedTask;
        _ = ready.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);

        // Tools of programs the person added (AIEngine.Outside.cs): each use was allowed by them.
        var outside = options.Outside is null || options.ForcedTool is not null || tools.Outputs.Count > 0 ? [] : await RunOutsideAsync(question, options, previous, plan, ready, Emit, ct).ConfigureAwait(false);
        if (outside.Count > 0) { tools = tools with { Outputs = outside }; options = options with { WebSearch = false }; }

        // What it needs, in words that stand on their own (AIEngine.Plan.cs; only where the app asks for it).
        LastPlan = null;
        QuestionPlan? purpose = null;
        if (AIHost.PlansQuestions)
        {
            // Documents of earlier questions stay part of the chat: a follow-up about them must never be answered from memory.
            if (options.EarlierDocuments is { Count: > 0 } earlier && options.ForcedTool is null)
            {
                options = options with { Documents = [.. options.Documents ?? [], .. earlier.Where(e => options.Documents?.Any(d => d.Path == e.Path) != true)] };
                docPaths = options.Documents!.Select(d => d.Path).ToList();
            }
            if (tools.Outputs.Count == 0) purpose = await PlanQuestionAsync(question, options, previous, plan, !IsOffline, ready, Emit, ct).ConfigureAwait(false);
            // "And in Rome?" said nothing to the tools; "What is the weather in Rome tomorrow?" does.
            // (When it only got the key words right, those: "Oslo weather Saturday".)
            if (purpose is not null && previous.Count > 0 && (purpose.Question != question ? purpose.Question : purpose.Query) is { Length: > 0 } words
                && await RunToolsAsync(words, options, Emit, ct).ConfigureAwait(false) is { Outputs.Count: > 0 } again)
            {
                tools = again;
            }
            // Still nothing, right after a tool's answer: the same tool, for the new words ("What about Oslo on Saturday?" after the weather in Rome).
            else if (purpose is not null && FollowUpLeadRx().IsMatch(question) && previous.Count > 0 && previous[^1].Extras.Tools is { Count: 1 } last
                && await RunToolsAsync(FollowUpLeadRx().Replace(question, "").Trim(' ', '?', '.'), options with { ForcedTool = last[0].ToolKey }, Emit, ct).ConfigureAwait(false) is { Outputs.Count: > 0 } same) tools = same;
            if (purpose is not null && tools.Instant is { } instant2) { Answered(instant2); return; }
            // The forecast, a sum or an exchange rate is the answer: pages about it would only add noise.
            if (tools.Outputs.Count > 0 && tools.Outputs.All(t => ToolRouter.Find(t.ToolKey)?.Category is "Weather" or "Time" or "Math" or "Money")) options = options with { WebSearch = false };
            if (purpose is { Web: false } || tools.Outputs.Count > 0 && purpose is not null || purpose is null && options.Documents is { Count: > 0 }) options = options with { WebSearch = false };
        }

        var sources = new List<SourceText>();
        // Pictures found by the search (filled by the search part; saved with the answer).
        List<ImageHit>? foundImages = null;
        // Tool results are the first sources (cited like pages).
        foreach (var t in tools.Outputs)
        {
            Emit(new AIToolResult(t));
            sources.Add(new SourceText(sources.Count + 1, t.Title, t.Url ?? "tool:" + t.ToolKey, t.ToolKey, null, t.Text, null));
        }
        bool fromCache = false;
        bool searchFailed = false;
        double searchSeconds = 0, readSeconds = 0;

        // Attached documents, the library, a page the user named, the last answer's pages, or a search by focus
        // (AIEngine.Search.cs). Pictures are reported as soon as they're found.
        var stage = await GatherSourcesAsync(question, options, previous, s, sources, Emit, ready, ct, purpose).ConfigureAwait(false);
        fromCache = stage.FromCache;
        searchFailed = stage.SearchFailed;
        searchSeconds = stage.SearchSeconds;
        readSeconds = stage.ReadSeconds;
        foundImages = stage.Images;
        question = stage.PromptQuestion;

        var sourceList = SourceList(sources);
        if (sourceList.Count > 0) Emit(new AISourcesFound(sourceList));

        // The model must be loaded from here on.
        if (!ready.IsCompleted) Emit(new AIStep("think", "Loading the model…"));
        await ready.ConfigureAwait(false);

        if (sources.Count > 0) Emit(new AIStep("rank", "Picking the most relevant passages…"));
        var promptSettings = s;
        if (stage.Offline)
        {
            // Offline (the setting, or no network): the model says so, and leans on the offline sources.
            promptSettings = Clone(s);
            promptSettings.SystemPrompt = string.IsNullOrWhiteSpace(s.SystemPrompt) ? OfflineNote : s.SystemPrompt.Trim() + "\n\n" + OfflineNote;
        }
        else if (searchFailed && string.IsNullOrWhiteSpace(s.SystemPrompt))
            promptSettings = CopyWith(s, "Web search isn't available for this question, so answer from your own knowledge and mention that it may be out of date.");
        if (!string.IsNullOrWhiteSpace(options.Instructions))
        {
            var was = promptSettings.SystemPrompt;
            promptSettings = Clone(promptSettings);
            promptSettings.SystemPrompt = string.IsNullOrWhiteSpace(was) ? options.Instructions : was.Trim() + "\n\n" + options.Instructions;
        }
        var now = DateTimeOffset.Now;
        bool documents = options.Documents is { Count: > 0 } || options.UseLibrary;
        var asked = purpose is null || previous.Count == 0 ? null : purpose.Question != question ? purpose.Question : purpose.Query.Length > 0 ? purpose.Query : null; // how it's ranked, beside how it was typed
        if (stage.PromptQuestion != question) asked = null;
        var kept = EarlierPicturesOf(previous, options);
        var built = await Task.Run(() => PromptBuilder.Build(question, sources, previous, promptSettings, now, documents: documents, length: options.Length ?? s.Length, meaning: asked, pictures: kept), ct).ConfigureAwait(false);
        // Pictures take room in the prompt too: counted before fitting the sources, so the answer keeps its share.
        int imageTokens = (plan.Images?.Count ?? 0) * ImageTokens;
        imageTokens += built.Messages.Sum(m => m.Images?.Count ?? 0) * ImageTokens;
        int promptTokens = await MeasureAsync(built, ct).ConfigureAwait(false) + imageTokens;
        int limit = s.ContextSize - PromptBuilder.AnswerReserve(s.ContextSize, s.MaxAnswerTokens);
        // A long chat: the oldest turns make room first.
        int less = 0;
        for (int attempt = 0; AIHost.LongHistory && attempt < 4 && promptTokens > limit && previous.Count > 0; attempt++)
        {
            less += (int)((promptTokens - limit) * 1.15) + 32;
            built = PromptBuilder.Build(question, sources, previous, promptSettings, now, documents, null, options.Length ?? s.Length, asked, kept, less);
            promptTokens = await MeasureAsync(built, ct).ConfigureAwait(false) + imageTokens;
        }
        for (int attempt = 0; attempt < 3 && promptTokens > limit && sources.Count > 0; attempt++)
        {
            // The estimate was optimistic: shrink the source budget by the overshoot and rebuild.
            int budget = Math.Max(150, built.SourceTokens - (int)((promptTokens - limit) * 1.25) - 32);
            built = PromptBuilder.Build(question, sources, previous, promptSettings, now, documents, budget, options.Length ?? s.Length, asked, kept, less);
            promptTokens = await MeasureAsync(built, ct).ConfigureAwait(false) + imageTokens;
        }
        if (promptTokens > limit)
        {
            // Still too long: the question itself (a long paste) doesn't fit. Keep its start, say the rest was cut,
            // rather than send what llama-server would refuse (HTTP 400).
            var fitted = await FitQuestionAsync(question, previous, sources, promptSettings, now, documents, options.Length ?? s.Length, built, promptTokens, limit, imageTokens, ct).ConfigureAwait(false);
            if (fitted is { } f)
            {
                (question, built, promptTokens) = (f.Question, f.Built, f.Tokens);
                if (f.Cut) Emit(new AIStep("think", "Your text is too long for the model: using the first part…"));
            }
        }

        // One streamed pass.
        if (built.Forgotten > 0) Emit(new AIForgotten(built.Forgotten));
        var messages = AttachImages(built.Messages, plan.Images);
        LastPrompt = messages;
        Emit(new AIStep("think", "Thinking…"));
        var answer = new System.Text.StringBuilder();
        var thinking = new System.Text.StringBuilder();
        int pt = promptTokens, at = 0;
        double? tps = null, firstToken = null;
        await _answerGate.WaitAsync(ct).ConfigureAwait(false);
        ModelChoice used = plan.Model;
        string? failure = null;
        try
        {
            // Under the answer gate: a model switch (override, pictures, battery) never cuts another answer off.
            used = await EnsureStartedAsync(ct, plan.Model, holdingAnswerGate: true).ConfigureAwait(false);
            SetStatus(AIState.Busy, "Thinking…");
            Emit(new AIModelUsed(used.Key, used.Name));
            if (stage.Offline) { answer.Append(OfflinePrefix); Emit(new AIToken(OfflinePrefix)); }
            int maxTokens = Math.Max(64, Math.Min(s.MaxAnswerTokens, s.ContextSize - promptTokens - 8));
            var chat = new ChatSettings(maxTokens, s.Temperature) { EnableThinking = plan.EnableThinking, Slot = 0, Dry = plan.Model.Info?.Steady != true };
            // 3.19: the slot starts with the processed fixed system prompt (put back from its file when something else ran).
            await EnsurePrefixAsync(messages, now, plan.EnableThinking, ct).ConfigureAwait(false);
            await foreach (var chunk in _server.ChatAsync(messages, chat, ct).ConfigureAwait(false))
            {
                if (chunk.Error is not null) { failure = chunk.Error; break; }
                if (chunk.Thinking is { } th)
                {
                    thinking.Append(th);
                    Emit(new AIThinking(th));
                }
                if (chunk.Text is { } t)
                {
                    firstToken ??= total.Elapsed.TotalSeconds;
                    answer.Append(t);
                    Emit(new AIToken(t));
                }
                if (chunk.PromptTokens is int p0) pt = p0;
                if (chunk.AnswerTokens is int a0) at = a0;
                if (chunk.TokensPerSecond is double r) tps = r;
                if (chunk.PromptMs is double pms) NotePromptTimings("answer", chunk.CachedTokens, chunk.ProcessedTokens, pms);
            }
        }
        catch (OperationCanceledException)
        {
            if (answer.Length > 0) SaveAnswer(answer.ToString().TrimEnd() + StoppedMark, stopped: true);
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            // llama-server crashed or was killed mid-answer (the stream breaks with an HttpIOException).
            failure = StoppedMessage;
        }
        finally
        {
            _answerGate.Release();
            StatusAfterWork();
        }
        // Thinking used the whole budget and no answer came: say so rather than saving an empty answer.
        if (failure is null && answer.ToString().Trim().Length <= (stage.Offline ? OfflinePrefix.Trim().Length : 0) && thinking.Length > 0) failure = ThoughtTooLongMessage;
        if (failure is not null)
        {
            if (answer.Length > 0) SaveAnswer(answer.ToString().TrimEnd() + StoppedMark, stopped: true);
            Emit(new AIFailed(failure));
            return;
        }
        var final = answer.ToString().Trim();
        long answerId = SaveAnswer(final, stopped: false);
        LastAnswerStats = new AnswerStats(searchSeconds, readSeconds, firstToken, total.Elapsed.TotalSeconds, pt, at, tps, fromCache);
        Emit(new AIDone(pt, at, total.Elapsed.TotalSeconds, fromCache));
        await SuggestFollowUpsAsync(Emit, plan, answerId, AnswerExtras(false), question, final, incognito, ct).ConfigureAwait(false);

        // How the answer was made (model, reasoning, tool cards, pictures found, stopped).
        MessageExtras AnswerExtras(bool stopped) => new()
        {
            ModelKey = used.Key, ModelName = used.Name,
            Thinking = thinking.Length > 0 ? thinking.ToString().Trim() : null,
            Tools = tools.Outputs.Count > 0 ? tools.Outputs.ToList() : null,
            Images = foundImages is { Count: > 0 } ? foundImages : null,
            Stopped = stopped,
            Forgotten = built.Forgotten > 0 ? built.Forgotten : null,
        };
        long SaveAnswer(string text, bool stopped) =>
            incognito ? 0 : _store.AddMessage(conv, "assistant", text, sourceList, pt, at, options.WebSearch, docPaths, AnswerExtras(stopped));
    }

    static AISettings CopyWith(AISettings s, string systemPrompt) => new()
    {
        ContextSize = s.ContextSize, Threads = s.Threads, Processor = s.Processor, CustomModelPath = s.CustomModelPath, MaxAnswerTokens = s.MaxAnswerTokens,
        Temperature = s.Temperature, WebSearchByDefault = s.WebSearchByDefault, Providers = s.Providers, DonSeTchPath = s.DonSeTchPath,
        WebSearchRsPath = s.WebSearchRsPath, SafeSearch = s.SafeSearch, Region = s.Region, PagesToRead = s.PagesToRead, CacheHours = s.CacheHours,
        HistoryTokens = s.HistoryTokens, KeepModelLoaded = s.KeepModelLoaded, IdleUnloadMinutes = s.IdleUnloadMinutes, IdleUnloadChosen = s.IdleUnloadChosen, SystemPrompt = systemPrompt,
    };

    const string StoppedMessage = "The model stopped unexpectedly — it will restart on your next question.";
    const string ThoughtTooLongMessage = "The model spent its whole answer length thinking and didn't get to the answer. Ask again with thinking off, or a longer answer length.";

    /// <summary>
    /// After an answer (or other model work) let go of the answer gate: Ready while the model runs. When it no longer
    /// runs, a status someone else set meanwhile (unloaded, couldn't start, needs a download) stays; only "Busy" (it
    /// died under us) becomes Failed.
    /// </summary>
    void StatusAfterWork()
    {
        if (_server.IsRunning) SetStatus(AIState.Ready, ReadyMessage());
        else if (_status.State is AIState.Busy) SetStatus(AIState.Failed, "The model stopped");
        Touch();
        ScheduleIdleUnload();
    }

    /// <summary>Said to the model after a question cut to fit the context.</summary>
    public const string CutNote = "(the rest of your text was cut to fit)";

    /// <summary>
    /// The question cut (from the end, with <see cref="CutNote"/>) until the prompt fits <paramref name="limit"/>, measured
    /// the same way as the prompt; null when it already fits or the question can't be what's too long.
    /// </summary>
    async Task<(string Question, BuiltPrompt Built, int Tokens, bool Cut)?> FitQuestionAsync(string question, IReadOnlyList<AIMessage> previous, List<SourceText> sources,
        AISettings settings, DateTimeOffset now, bool documents, AnswerLength length, BuiltPrompt built, int promptTokens, int limit, int imageTokens, CancellationToken ct)
    {
        if (promptTokens <= limit || question.Length < 200) return null;
        int? sourceBudget = sources.Count > 0 ? Math.Max(150, built.SourceTokens) : null;
        // The earlier turns go first: the long text is what's being asked about.
        if (previous.Count > 0)
        {
            built = PromptBuilder.Build(question, sources, Array.Empty<AIMessage>(), settings, now, documents, sourceBudget, length);
            promptTokens = await MeasureAsync(built, ct).ConfigureAwait(false) + imageTokens;
            if (promptTokens <= limit) return (question, built, promptTokens, false);
        }
        int questionTokens = Math.Max(1, await CountAsync(question, ct).ConfigureAwait(false));
        int keepChars = question.Length;
        string cut = question;
        for (int attempt = 0; attempt < 6 && promptTokens > limit && keepChars > 0; attempt++)
        {
            int over = promptTokens - limit;
            // Shrink by the overshoot (in the question's own chars per token), less a little for the note and rounding.
            int keepTokens = (int)((questionTokens - over - 24) * 0.97);
            int target = keepTokens <= 0 ? 0 : (int)((long)keepChars * keepTokens / questionTokens);
            int space = target > 0 ? question.LastIndexOfAny(new[] { ' ', '\n' }, target - 1) : -1;
            keepChars = space > target * 3 / 4 ? space : target;
            cut = question[..keepChars].TrimEnd() + "\n\n" + CutNote;
            built = PromptBuilder.Build(cut, sources, Array.Empty<AIMessage>(), settings, now, documents, sourceBudget, length);
            promptTokens = await MeasureAsync(built, ct).ConfigureAwait(false) + imageTokens;
            questionTokens = Math.Max(1, await CountAsync(question[..keepChars], ct).ConfigureAwait(false));
        }
        return (cut, built, promptTokens, true);
    }

    /// <summary>A text's size with the model's tokenizer (falls back to the estimate).</summary>
    async Task<int> CountAsync(string text, CancellationToken ct)
    {
        try { return await _server.CountTokensAsync(text, ct).ConfigureAwait(false); }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or System.Text.Json.JsonException or KeyNotFoundException) { return AIText.EstimateTokens(text); }
    }

    /// <summary>The prompt's real size with the model's tokenizer (falls back to the estimate).</summary>
    async Task<int> MeasureAsync(BuiltPrompt built, CancellationToken ct)
    {
        try
        {
            var all = string.Join("\n", built.Messages.Select(m => m.Content));
            return await _server.CountTokensAsync(all, ct).ConfigureAwait(false) + built.Messages.Count * 5 + 4;
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or System.Text.Json.JsonException or KeyNotFoundException)
        {
            return built.EstimatedTokens;
        }
    }

    /// <summary>
    /// The previous answer when the same question was just asked the same way (same conversation, under 10 minutes,
    /// same search choice and question options, no documents or pictures) and that answer was finished (a stopped one
    /// is asked again).
    /// </summary>
    AIMessage? Replay(List<AIMessage> previous, string question, AskOptions options)
    {
        if (options.Documents is { Count: > 0 } || previous.Count < 2) return null;
        var a = previous[^1];
        var q = previous[^2];
        if (a.Role != "assistant" || q.Role != "user" || a.Text.Length == 0 || a.Extras.Stopped) return null;
        var x = q.Extras;
        if (x.ImagePaths is { Count: > 0 } || x.Focus != options.Focus || x.Time != options.Time || x.Url != options.Url
            || x.ForcedTool != options.ForcedTool || x.UseLibrary != options.UseLibrary || x.AskedThinking != options.Thinking) return null;
        if (AIText.NormalizeQuery(q.Text) != AIText.NormalizeQuery(question)) return null;
        if (DateTimeOffset.UtcNow - a.Created > TimeSpan.FromMinutes(10)) return null;
        if (options.WebSearch != a.WebSearch) return null;
        return a;
    }

    // ---------------------------------------------------------------- resources

    public HttpClient? Online => _download;
    public HttpClient? ToolServers => _tools;

    public ResourceUsage Usage()
    {
        var p = _server.Process;
        long ws = 0;
        try { if (p is { HasExited: false }) { p.Refresh(); ws = p.WorkingSet64; } } catch (Exception) { }
        double cpu = _cpu.Sample(p is { HasExited: false } ? p : null);
        var (free, totalMem) = SystemUsage.Memory();
        return new ResourceUsage(ws, cpu, free, totalMem);
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        _life.Cancel();
        CancelIdleTimer();
        await _server.DisposeAsync().ConfigureAwait(false);
        CloseWikipedia();
        _store.Dispose();
        _local.Dispose();
        if (_ownsHttp) { _web.Dispose(); _pagesHttp.Dispose(); _download.Dispose(); _tools.Dispose(); }
        _life.Dispose();
    }
}
