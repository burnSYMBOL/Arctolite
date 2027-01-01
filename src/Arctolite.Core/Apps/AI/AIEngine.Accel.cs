using System.Diagnostics;

namespace Arctolite.Core.Apps.AI;

/// <summary>
/// 3.19: the graphics chip chosen automatically (<see cref="GpuSelection"/>, <see cref="ProcessorChoice"/>) and the
/// fixed system prompt kept processed (<see cref="PromptPrefix"/>).
/// </summary>
public sealed partial class AIEngine
{
    // ---------------------------------------------------------------- processor or graphics chip

    readonly object _accelLock = new();
    AccelState? _accelState;
    string AccelPath => Path.Combine(_dataDir, "accel.json");

    AccelState Accel
    {
        get { lock (_accelLock) return _accelState ??= AccelState.Load(AccelPath); }
    }

    void UpdateAccel(Action<AccelState> change)
    {
        lock (_accelLock)
        {
            _accelState ??= AccelState.Load(AccelPath);
            change(_accelState);
            _accelState.Save(AccelPath);
        }
    }

    /// <summary>The key measurements are stored under (catalog key and file name).</summary>
    static string ModelStamp(ModelChoice c) => c.Key + "|" + Path.GetFileName(c.Path);

    /// <summary>Whether the model runs on the graphics chip with these settings (Automatic: the remembered decision).</summary>
    bool WantsGpu(AISettings s)
    {
        if (AIHost.BundledRuntime is not null) return true; // Metal, always
        if (s.Processor != AIProcessor.Automatic) return s.Processor == AIProcessor.GraphicsChip;
        bool any;
        lock (_accelLock) any = (_accelState ??= AccelState.Load(AccelPath)).Models.Any(m => m.UseGpu);
        if (!any) return false; // the common case, without touching the disk
        var rt = AIDownloads.RuntimeFor(true);
        return rt is not null && ProcessorChoice.UseGpu(s.Processor, Accel, ModelStamp(SettingsModel(s)), AIDownloads.RuntimeInstalled(_dataDir, rt));
    }

    /// <summary>Whether the model runs (or will run) on the graphics chip right now.</summary>
    public bool UsingGpu => _running?.UseGpu ?? (WantsGpu(_settings) && !_gpuFailed);

    /// <summary>
    /// For Settings › AI › Processor: what the speed check measured for the settings' model and what Automatic does
    /// with it (null before the first check). Reads accel.json the first time: call off the UI thread.
    /// </summary>
    public string? ProcessorSummary()
    {
        var stamp = ModelStamp(SettingsModel(_settings));
        lock (_accelLock) return (_accelState ??= AccelState.Load(AccelPath)).Summary(stamp);
    }

    void RememberGpuFailure(ModelChoice c, string error)
    {
        if (_settings.Processor != AIProcessor.Automatic) return;
        UpdateAccel(st => st.RecordGpuFailure(ModelStamp(c), FirstLine(error), _time.GetUtcNow()));
    }

    /// <summary>Records a speed test, so Automatic follows the latest measurement.</summary>
    void RememberBenchmark(ModelChoice c, IReadOnlyList<BenchmarkResult> results)
    {
        var cpu = results.FirstOrDefault(r => !r.Gpu);
        var gpu = results.FirstOrDefault(r => r.Gpu);
        if (cpu is null && gpu is null) return;
        AccelState.AccelSpeeds? e = null;
        UpdateAccel(st => e = st.Record(ModelStamp(c), cpu, gpu, _time.GetUtcNow()));
        if (e is { } x)
            LlamaStartup.Note($"AI: speed test {c.Name}: processor {x.CpuPrompt:0.#}/{x.CpuWrite:0.#}, graphics chip {(x.GpuError is null ? $"{x.GpuPrompt:0.#}/{x.GpuWrite:0.#}" : "failed: " + x.GpuError)} tokens/s (reading/writing) → {(x.UseGpu ? "graphics chip" : "processor")}");
    }

    ITimer? _checkTimer;
    int _checkTries, _checking;

    /// <summary>
    /// Processor = Automatic and this PC (or this model) hasn't been checked: the check runs a little later, when the
    /// model is loaded and nobody is asking (Windows only; Vulkan builds exist there).
    /// </summary>
    void ScheduleAutoCheck(TimeSpan delay)
    {
        if (_disposed || !OperatingSystem.IsWindows()) return;
        var s = _settings;
        if (s.Processor != AIProcessor.Automatic || _checkTries >= 12) return;
        bool needs;
        try { needs = Accel.NeedsCheck(ModelStamp(SettingsModel(s))); } catch (Exception) { return; }
        if (!needs) return;
        lock (_idleLock)
        {
            if (_checkTimer is not null) return;
            _checkTimer = _time.CreateTimer(_ =>
            {
                lock (_idleLock) { _checkTimer?.Dispose(); _checkTimer = null; }
                _ = Task.Run(AutoCheckAsync);
            }, null, delay, Timeout.InfiniteTimeSpan);
        }
    }

    // ---------------------------------------------------------------- never in the user's way (3.19 review)

    readonly object _preemptLock = new();
    CancellationTokenSource? _preemptible;
    int _questions;

    /// <summary>
    /// The PC's power and network facts from the host (battery, battery saver, metered connection), for the automatic
    /// check: no speed test on battery or saver, no Vulkan download on a metered connection either. Null: unknown
    /// (only the engine's own battery reading applies).
    /// </summary>
    public Func<Arctolite.Core.Power.PowerFacts>? PowerProbe { get; set; }

    Arctolite.Core.Power.PowerFacts? PowerNow()
    {
        try { return PowerProbe?.Invoke(); } catch (Exception) { return null; }
    }

    /// <summary>
    /// A question (or any user request) is coming: the background speed test stops at once (its ChatAsync and server
    /// start are cancelled, the previous model is put back) and is tried again later when it's quiet.
    /// </summary>
    void PreemptBackgroundWork()
    {
        Interlocked.Increment(ref _questions);
        CancellationTokenSource? c;
        lock (_preemptLock) c = _preemptible;
        if (c is null) return;
        try { c.Cancel(); } catch (ObjectDisposedException) { }
    }

    /// <summary>
    /// The automatic check's speed test: like <see cref="BenchmarkAsync"/>, but it never waits for the answer gate and
    /// any question cancels it immediately (OperationCanceledException; nothing is remembered).
    /// </summary>
    public async Task<IReadOnlyList<BenchmarkResult>> BackgroundBenchmarkAsync(CancellationToken ct)
    {
        int seen = Volatile.Read(ref _questions);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct, _life.Token);
        lock (_preemptLock) _preemptible = cts;
        try
        {
            if (Volatile.Read(ref _questions) != seen) cts.Cancel(); // a question came in between
            return await BenchmarkCoreAsync(cts.Token, background: true).ConfigureAwait(false);
        }
        finally { lock (_preemptLock) if (ReferenceEquals(_preemptible, cts)) _preemptible = null; }
    }

    bool Quiet() => _server.IsRunning && _answerGate.CurrentCount > 0 && _status.State is AIState.Ready && _time.GetUtcNow() - LastUse >= TimeSpan.FromSeconds(20);

    /// <summary>
    /// The one-time check behind Automatic: (1) a capable adapter (DXGI) and the Vulkan loader; (2) the Vulkan build of
    /// llama.cpp, downloaded and verified like the processor build (SHA-256, imports scanned for the Visual C++
    /// runtime); (3) its device list (--list-devices); (4) a short speed test on both — the graphics chip is used when
    /// it's at least 1.2× faster per answer. Every result is remembered (accel.json), failures included.
    /// </summary>
    async Task AutoCheckAsync()
    {
        if (Interlocked.Exchange(ref _checking, 1) == 1) return;
        try
        {
            var s = _settings;
            if (s.Processor != AIProcessor.Automatic || _disposed) return;
            var c = SettingsModel(s);
            var stamp = ModelStamp(c);
            if (!_server.IsRunning) return; // checked again after the next load
            // Deferrals (busy, battery, saver) don't count as tries: only real attempts do.
            if (!AccelCheckPolicy.MayBenchmark(SystemUsage.OnBattery(), SavingBattery, PowerNow())) { Later(AccelCheckPolicy.PowerRetry); return; }
            if (!Quiet()) { Later(); return; }
            _checkTries++;
            long need = c.Info?.RamBytes ?? SafeLength(c.Path);
            var ct = _life.Token;

            if (Accel.Build != AIDownloads.LlamaBuild || Accel.GpuCapable is null)
            {
                var adapters = await Task.Run(GpuSelection.Adapters, ct).ConfigureAwait(false);
                bool loader = GpuSelection.VulkanLoaderPresent();
                var candidate = GpuSelection.Candidate(adapters, loader, need);
                LlamaStartup.Note("AI: graphics adapters: " + (adapters.Count == 0 ? "none" : string.Join("; ", adapters.Select(a => $"{a.Description} (0x{a.VendorId:X4}, {a.DedicatedBytes >> 20} MB own, {a.SharedBytes >> 20} MB shared)")))
                    + $"; Vulkan loader {(loader ? "present" : "missing")} → {(candidate is null ? "processor" : "try " + candidate.Description)}");
                if (candidate is null)
                {
                    NotCapable("", loader ? "No graphics chip here is likely to be faster than the processor." : "This PC's graphics driver has no Vulkan support, so the processor runs the model.");
                    return;
                }
                if (AIDownloads.RuntimeFor(true) is not { } rt) { NotCapable(candidate.Description, "llama.cpp has no graphics-chip build for this PC."); return; }
                if (!AIDownloads.RuntimeInstalled(_dataDir, rt))
                {
                    if (s.Offline) return; // tried again when online
                    // Never on a metered connection, battery or battery saver: tried again later.
                    if (!AccelCheckPolicy.MayDownload(SystemUsage.OnBattery(), SavingBattery, PowerNow())) { _checkTries--; Later(AccelCheckPolicy.PowerRetry); return; }
                    LlamaStartup.Note($"AI: downloading {rt.Name} to try the graphics chip");
                    await FetchRuntimeAsync(rt, null, ct).ConfigureAwait(false); // size + SHA-256 checked
                }
                var dir = AIDownloads.RuntimeDir(_dataDir, rt);
                var exe = AIDownloads.ServerExe(dir);
                var deps = await Task.Run(() => RuntimeDependencies.ScanThisPc(dir, Path.GetFileName(exe)), ct).ConfigureAwait(false);
                if (deps is { Clean: false })
                {
                    LlamaStartup.Note("AI: Vulkan build import scan: " + deps.Summary);
                    NotCapable(candidate.Description, "The graphics-chip build of llama.cpp can't run here (" + deps.Summary + ").");
                    return;
                }
                var listed = await GpuSelection.ListDevicesAsync(exe, TimeSpan.FromSeconds(30), ct).ConfigureAwait(false);
                var devices = listed is null ? Array.Empty<VulkanDevice>() : GpuSelection.ParseListDevices(listed);
                var device = GpuSelection.UsableDevice(devices, need);
                LlamaStartup.Note("AI: Vulkan devices: " + (devices.Count == 0 ? "none" : string.Join("; ", devices.Select(d => $"{d.Name} {d.Description} ({d.TotalMiB} MiB)"))));
                if (device is null)
                {
                    NotCapable(candidate.Description, "llama.cpp found no graphics chip it can use, so the processor runs the model.");
                    return;
                }
                UpdateAccel(st => { st.Build = AIDownloads.LlamaBuild; st.Adapter = candidate.Description; st.GpuCapable = true; st.VulkanDevice = device.Description; st.GpuNote = null; });
            }
            if (Accel.GpuCapable != true || Accel.For(stamp) is not null) return;

            // The speed test holds the answer gate, so only when it's quiet, on mains power; a question cancels it at once.
            if (!Quiet()) { _checkTries--; Later(); return; }
            if (!AccelCheckPolicy.MayBenchmark(SystemUsage.OnBattery(), SavingBattery, PowerNow())) { _checkTries--; Later(AccelCheckPolicy.PowerRetry); return; }
            try { await BackgroundBenchmarkAsync(ct).ConfigureAwait(false); } // remembers the decision
            catch (OperationCanceledException) when (!_life.IsCancellationRequested)
            {
                LlamaStartup.Note("AI: speed test stopped for a question; tried again when it's quiet");
                _checkTries--;
                Later();
                return;
            }
            if (WantsGpu(_settings) && _server.IsRunning && _running is { UseGpu: false } && await _answerGate.WaitAsync(0).ConfigureAwait(false))
            {
                try { await EnsureStartedAsync(ct, null, holdingAnswerGate: true).ConfigureAwait(false); }
                finally { _answerGate.Release(); }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { LlamaStartup.Note("AI: graphics chip check: " + FirstLine(ex.Message)); }
        finally { Interlocked.Exchange(ref _checking, 0); }

        void Later(TimeSpan? after = null) => ScheduleAutoCheck(after ?? TimeSpan.FromMinutes(2));
        void NotCapable(string adapter, string note) =>
            UpdateAccel(st => { st.Build = AIDownloads.LlamaBuild; st.Adapter = adapter; st.GpuCapable = false; st.VulkanDevice = null; st.GpuNote = note; });
    }

    static long SafeLength(string path)
    {
        try { return new FileInfo(path).Length; } catch (Exception) { return 0; }
    }

    // ---------------------------------------------------------------- prompt prefix (3.19)

    /// <summary>What the last answer's system prompt started with: the prefix warmed after the next (re)load.</summary>
    volatile string? _lastFixedSystem;
    string? _prewarmError;
    /// <summary>The last slot save didn't work (no warm-ups before answers then; the start-up one still runs).</summary>
    volatile bool _slotSaveFailed;
    /// <summary>llama-server refused the slot folder once: no slot files until Arctolite restarts.</summary>
    volatile bool _slotFilesOff;

    /// <summary>
    /// Right after llama-server starts: puts the fixed system prompt into its slot — from the slot file when there is
    /// one (milliseconds), else by processing it once and saving it — and runs a one-token generation on it, which also
    /// proves the backend computes. False (with <see cref="_prewarmError"/>) when that failed.
    /// </summary>
    async Task<bool> PrewarmAsync(LlamaOptions o, AISettings s, ModelChoice c, CancellationToken ct)
    {
        _prewarmError = null;
        var fixedSystem = _lastFixedSystem ?? PromptBuilder.FixedSystemPrompt(s.WebSearchByDefault && !s.Offline,
            s.Offline ? (string.IsNullOrWhiteSpace(s.SystemPrompt) ? OfflineNote : s.SystemPrompt.Trim() + "\n\n" + OfflineNote) : s.SystemPrompt, s.Length);
        try
        {
            await PrefixAsync(o, fixedSystem, c.Info?.Thinking == ThinkingSupport.Optional ? false : null, verify: true, ct).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            _prewarmError = ex.Message;
            LlamaStartup.Note("AI: warm-up failed: " + FirstLine(ex.Message));
            return false;
        }
    }

    /// <summary>Before an answer (answer gate held): the slot holds the request's fixed system prompt. Never fails the answer.</summary>
    async Task EnsurePrefixAsync(IReadOnlyList<ChatMessage> messages, DateTimeOffset now, bool? thinking, CancellationToken ct)
    {
        if (PromptPrefix.FixedPart(messages, now) is not { } fixedSystem) return;
        _lastFixedSystem = fixedSystem;
        if (AIHost.LongHistory && messages.Count > 2) return; // the server still holds this chat: putting the bare start back would only throw that away
        if (!_server.IsRunning || _server.Options is not { SlotSavePath: not null } o) return; // plain cache_prompt reuse only
        try { await PrefixAsync(o, fixedSystem, thinking, verify: false, ct).ConfigureAwait(false); }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { LlamaStartup.Note("AI: prompt prefix: " + FirstLine(ex.Message)); }
    }

    async Task PrefixAsync(LlamaOptions o, string fixedSystem, bool? thinking, bool verify, CancellationToken ct)
    {
        string? folder = o.SlotSavePath;
        string? file = folder is not null && PromptPrefix.Supported(o) ? PromptPrefix.FileName(o, SafeLength(o.ModelPath), fixedSystem) : null;
        if (!verify && (file is null || _server.SlotPrefix == file)) return; // nothing to put back, or already there
        bool restored = false;
        if (file is not null && File.Exists(Path.Combine(folder!, file)))
        {
            var r = await _server.RestoreSlotAsync(file, ct).ConfigureAwait(false);
            if (r is not null)
            {
                restored = true;
                LlamaStartup.Note($"AI: prompt prefix restored: {r.Tokens} tokens in {r.Ms:0} ms");
                if (!verify) return;
            }
            else
            {
                try { File.Delete(Path.Combine(folder!, file)); } catch (Exception) { } // from another build or settings: made again below
            }
        }
        // Without a file, processing it here only pays when it can be saved (else the answer does the same work).
        if (!verify && !restored && _slotSaveFailed) return;
        // Process it (or, after a restore, check it's usable): one token on top of the fixed prompt.
        string? error = null;
        var settings = new ChatSettings(1, 0) { Dry = false, Slot = 0, EnableThinking = thinking };
        await foreach (var chunk in _server.ChatAsync(PromptPrefix.WarmMessages(fixedSystem), settings, ct).ConfigureAwait(false))
        {
            if (chunk.Error is not null) error = chunk.Error;
            if (chunk.PromptMs is double ms) NotePromptTimings(restored ? "warm-up (restored)" : "warm-up", chunk.CachedTokens, chunk.ProcessedTokens, ms);
        }
        if (error is not null) throw new InvalidOperationException(error);
        if (file is null) return;
        if (!restored)
        {
            if (await _server.SaveSlotAsync(file, ct).ConfigureAwait(false) is { } saved)
            {
                _slotSaveFailed = false;
                LlamaStartup.Note($"AI: prompt prefix saved: {saved.Tokens} tokens in {saved.Ms:0} ms");
                PromptPrefix.Prune(folder!);
            }
            else _slotSaveFailed = true;
        }
        _server.SlotPrefix = file;
    }

    /// <summary>Logs how much of a prompt came from the cache (timings.cache_n) and what processing the rest cost.</summary>
    static void NotePromptTimings(string what, int? cached, int? processed, double ms) =>
        LlamaStartup.Note($"AI: {what}: {cached ?? 0} prompt tokens reused, {processed ?? 0} processed in {ms:0} ms");
}
