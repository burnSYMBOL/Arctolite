using System.Diagnostics;
using Arctolite.Core.Power;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Arctolite.Core.Apps.AI;

/// <summary>
/// A chat message sent to the model. <see cref="Images"/> (user messages only) go as OpenAI content parts; a last
/// message with role "assistant" is a prefill the model carries on from (Continue).
/// </summary>
public sealed record ChatMessage(string Role, string Content)
{
    public IReadOnlyList<AIImage>? Images { get; init; }
}

/// <summary>
/// One parsed streaming chunk: answer text and/or reasoning (<see cref="Thinking"/>, from llama-server's
/// reasoning_content with --reasoning-format deepseek), and on the last chunk the token counts and speeds.
/// </summary>
public sealed record ChatChunk(string? Text, string? FinishReason, int? PromptTokens, int? AnswerTokens, double? TokensPerSecond, string? Error,
    string? Thinking = null, double? PromptTokensPerSecond = null)
{
    /// <summary>Prompt tokens taken from the server's cache (timings.cache_n): not processed again.</summary>
    public int? CachedTokens { get; init; }
    /// <summary>Prompt tokens actually processed (timings.prompt_n) and how long that took (timings.prompt_ms).</summary>
    public int? ProcessedTokens { get; init; }
    public double? PromptMs { get; init; }
}

/// <summary>Per-request generation choices.</summary>
public sealed record ChatSettings(int MaxTokens, double Temperature)
{
    /// <summary>Sent as chat_template_kwargs.enable_thinking (null = not sent: the template's default).</summary>
    public bool? EnableThinking { get; init; }
    /// <summary>Reuse the server's cached prompt prefix (off for benchmarks).</summary>
    public bool CachePrompt { get; init; } = true;
    /// <summary>The extra anti-repetition samplers (off for the short follow-up request and benchmarks).</summary>
    public bool Dry { get; init; } = true;
    /// <summary>Sent as id_slot: the server slot whose cache to use (null = any idle one). Arctolite runs one slot (-np 1).</summary>
    public int? Slot { get; init; }
    /// <summary>A grammar (GBNF) the answer must follow (null = free text).</summary>
    public string? Grammar { get; init; }
    /// <summary>A JSON schema the answer must follow (null = free text). Not together with <see cref="Grammar"/>.</summary>
    public string? Schema { get; init; }
}

/// <summary>How the model is run (from <see cref="AISettings"/>), resolved for this PC.</summary>
public sealed record LlamaOptions(string ServerExe, string ModelPath, int ContextSize, int Threads, bool UseGpu)
{
    public static int AutoThreads() => Math.Clamp(SystemUsage.PhysicalCores(), 1, 8);

    /// <summary>Threads while saving battery: half the physical cores, at least 2 (never more than <paramref name="normal"/>).</summary>
    public static int SaverThreads(int physicalCores, int normal) => Math.Min(normal, Math.Max(2, physicalCores / 2));

    /// <summary>The vision part (mmproj), loaded only when a picture is asked about (or kept loaded by the settings).</summary>
    public string? Projector { get; init; }
    /// <summary>8-bit K cache (about a quarter of the working memory saved; no measurable speed cost on the CPU).</summary>
    public bool CompactCache { get; init; }
    /// <summary>
    /// 8-bit V cache too (needs flash attention, so -fa on). It halved generation speed on the CPU in our measurements
    /// (b13002, M1 Pro CPU: Gemma 3 4B 35.7 → 17.3 tokens/s, Qwen3 1.7B 70.9 → 29.1), so the engine only asks for it
    /// where it saves real memory: 8K+ context on models without sliding-window attention (Qwen3 1.7B at 8K: −400 MB;
    /// Gemma 3's KV is already small: no saving).
    /// </summary>
    public bool CompactV { get; init; }

    /// <summary>A small model drafting tokens for speculative decoding (same vocabulary).</summary>
    public string? DraftModel { get; init; }
    /// <summary>Fixed port and key (the local OpenAI-compatible API other apps use); null = random port and secret.</summary>
    public int? FixedPort { get; init; }
    public string? ApiKey { get; init; }
    /// <summary>
    /// 3.19: a folder for llama-server's slot files (--slot-save-path): the processed fixed system prompt is saved there
    /// once and restored in milliseconds after a restart (idle unload) instead of being processed again.
    /// </summary>
    public string? SlotSavePath { get; init; }
    /// <summary>The llama.cpp that comes with the app (<see cref="AIHost.BundledRuntime"/>).</summary>
    public bool Bundled { get; init; }
    /// <summary>Bundled only: seconds without a request before the server puts the model to sleep (null = never).</summary>
    public int? SleepSeconds { get; init; }

    /// <summary>
    /// llama-server's arguments, tuned for a 10th-gen Core i5 with 8 GB: 4K context, physical-core threads,
    /// 512-token batches, flash attention when the backend has it, Gemma's own chat template (jinja), one slot,
    /// prompt-prefix reuse between turns, no extra host-memory prompt cache, no web UI, memory-mapped weights (the
    /// default: the OS can share and page them instead of holding a second copy in RAM). Reasoning comes back
    /// separately (reasoning_content); the vision part, 8-bit cache and draft model are added only when asked for.
    /// </summary>
    /// <remarks>The API key isn't an argument (other programs can read command lines): it's passed in LLAMA_API_KEY.</remarks>
    public IReadOnlyList<string> Arguments(int port)
    {
        string ngl = UseGpu ? "99" : "0";
        var a = new List<string>
        {
            "-m", ModelPath, "--host", "127.0.0.1", "--port", port.ToString(CultureInfo.InvariantCulture),
            "-c", ContextSize.ToString(CultureInfo.InvariantCulture),
            "-t", Threads.ToString(CultureInfo.InvariantCulture), "-tb", Threads.ToString(CultureInfo.InvariantCulture),
            "-b", "512", "-ub", "512", "-fa", CompactV ? "on" : "auto", "--jinja", "-np", "1", "--cache-reuse", "256", "--cache-ram", Bundled ? "512" : "0",
            "-ngl", ngl, "--no-webui", "--no-slots", "--threads-http", "2",
            "--reasoning-format", "deepseek",
        };
        if (Bundled)
        {
            a.Add("--offline");
            // The server lets the model go by itself and loads it again for the next call: for other programs on the local API
            // (the engine never unloads it then), and so that one left behind by a crash doesn't hold on to gigabytes.
            if (SleepSeconds is int sleep) a.AddRange(new[] { "--sleep-idle-seconds", sleep.ToString(CultureInfo.InvariantCulture) });
        }
        if (SlotSavePath is not null) a.AddRange(new[] { "--slot-save-path", SlotSavePath });
        if (CompactCache) a.AddRange(new[] { "-ctk", "q8_0" });
        if (CompactV) a.AddRange(new[] { "-ctv", "q8_0" });
        if (Projector is not null)
        {
            a.AddRange(new[] { "--mmproj", Projector });
            if (!UseGpu) a.Add("--no-mmproj-offload");
        }
        if (DraftModel is not null)
        {
            // b13002 loads a -md model but only drafts with it when the speculative type is chosen too.
            a.AddRange(new[] { "-md", DraftModel, "--spec-type", "draft-simple", "--spec-draft-n-max", "8", "--spec-draft-n-min", "1", "-ngld", ngl });
            if (CompactCache) a.AddRange(new[] { "-ctkd", "q8_0" });
            if (CompactV) a.AddRange(new[] { "-ctvd", "q8_0" });
        }
        return a;
    }
}

/// <summary>
/// Runs llama.cpp's llama-server in a child process on 127.0.0.1 (random free port, random API key so other local
/// programs can't use it) and talks to it over its OpenAI-compatible HTTP API. On Windows the process is put in a
/// Job Object that kills it when Arctolite closes, even if Arctolite crashes.
/// </summary>
public sealed class LlamaServer : IAsyncDisposable
{
    readonly HttpClient _http;
    Process? _process;
    Uri? _base;
    string _apiKey = "";
    readonly Queue<string> _log = new();
    IntPtr _job;

    public LlamaOptions? Options { get; private set; }
    public bool IsRunning => _process is { HasExited: false } && _base is not null;
    public Process? Process => _process;
    public Uri? BaseUri => _base;

    public LlamaServer(HttpClient localHttp) { _http = localHttp; }

    // ───────── 3.18: EcoQoS while idle ─────────
    // Between requests the loaded server only waits on its socket: it runs under EcoQoS (and ignores timer-resolution
    // requests) at below-normal priority; for a request it is switched back to full speed first. With the local API
    // on a fixed port (other programs may call it) it is never put in the idle state.

    readonly object _activeGate = new();
    int _active;
    bool _idleAllowed;

    void Loaded(LlamaOptions options)
    {
        lock (_activeGate)
        {
            _idleAllowed = options.FixedPort is null;
            if (_active == 0 && _idleAllowed && _process is { } p) BackgroundQos.SetProcessIdle(p, true);
        }
    }

    /// <summary>Marks a request to the server as running (full speed) until the result is disposed.</summary>
    public IDisposable Busy()
    {
        // 3.19: an AI request in flight keeps Arctolite's whole-app efficiency mode off (Core.Power.Busy).
        var app = Arctolite.Core.Power.Busy.Enter("AI request");
        lock (_activeGate)
        {
            if (_active++ == 0 && _idleAllowed && _process is { } p) BackgroundQos.SetProcessIdle(p, false);
        }
        return new BusyScope(this, app);
    }

    void Done()
    {
        lock (_activeGate)
        {
            if (_active > 0 && --_active == 0 && _idleAllowed && _process is { } p) BackgroundQos.SetProcessIdle(p, true);
        }
    }

    sealed class BusyScope(LlamaServer owner, IDisposable app) : IDisposable
    {
        int _done;
        public void Dispose() { if (Interlocked.Exchange(ref _done, 1) == 0) { owner.Done(); app.Dispose(); } }
    }

    /// <summary>The last lines llama-server printed (for error messages).</summary>
    public string RecentLog()
    {
        lock (_log) return string.Join("\n", _log);
    }

    public static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        int port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    /// <summary>How transient start failures (an antivirus still scanning freshly unpacked files) are retried.</summary>
    public LlamaRetryPolicy RetryPolicy { get; set; } = LlamaRetryPolicy.Default;

    /// <summary>
    /// Starts llama-server and waits until the model is loaded (GET /health → 200). A server an earlier, crashed
    /// Arctolite left running is ended first; a start Windows refuses for a moment (0xC0000022 and friends, typically
    /// an antivirus scanning the new DLLs) is retried with backoff. Failures throw <see cref="LlamaStartException"/>.
    /// </summary>
    public async Task StartAsync(LlamaOptions options, CancellationToken ct, TimeSpan? loadTimeout = null)
    {
        try
        {
            await Task.Run(() => LlamaProcessLedger.KillStale(LlamaProcessLedger.PathFor(options.ServerExe)), ct).ConfigureAwait(false);
            bool portRetried = false;
            for (int attempt = 1; ; attempt++)
            {
                try { await StartOnceAsync(options, ct, loadTimeout).ConfigureAwait(false); Loaded(options); return; }
                catch (PortInUseException) when (!portRetried)
                {
                    // Another program took the free port between our check and llama-server binding it: once more on a new one.
                    portRetried = true;
                }
                catch (LlamaStartException ex) when (RetryPolicy.DelayBefore(attempt + 1, ex.Problem) is { } wait)
                {
                    LlamaStartup.Note($"AI: llama-server didn't start (try {attempt}, {ex.Problem}{(ex.ExitCode is int c ? ", " + LlamaStartup.Hex(c) : "")}); trying again in {wait.TotalSeconds:0.#} s");
                    await Task.Delay(wait, ct).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Cancelled while loading: don't leave a half-started server behind.
            await StopAsync().ConfigureAwait(false);
            throw;
        }
        catch (LlamaStartException ex)
        {
            LlamaStartup.Note($"AI: llama-server couldn't start: {ex.Problem}, exit {(ex.ExitCode is int c ? $"{c} ({LlamaStartup.Hex(c)})" : "none")}, exe {options.ServerExe}\n{ex.Details}");
            throw;
        }
    }

    sealed class PortInUseException(string message) : InvalidOperationException(message);

    async Task StartOnceAsync(LlamaOptions options, CancellationToken ct, TimeSpan? loadTimeout)
    {
        await StopAsync().ConfigureAwait(false);
        Options = options;
        SlotPrefix = null;
        if (!File.Exists(options.ServerExe)) throw new FileNotFoundException("llama-server is missing", options.ServerExe);
        if (!File.Exists(options.ModelPath)) throw new FileNotFoundException("The model file is missing", options.ModelPath);
        int port = options.FixedPort ?? FreePort();
        _apiKey = string.IsNullOrEmpty(options.ApiKey) ? Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(24)) : options.ApiKey;
        var psi = new ProcessStartInfo(options.ServerExe)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(options.ServerExe)!,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var arg in options.Arguments(port)) psi.ArgumentList.Add(arg);
        // No telemetry/downloads from llama.cpp itself, and never pick up a user's LLAMA_ARG_* environment.
        foreach (var k in psi.Environment.Keys.Where(k => k.StartsWith("LLAMA_", StringComparison.OrdinalIgnoreCase)).ToList()) psi.Environment.Remove(k);
        psi.Environment["LLAMA_OFFLINE"] = "1";
        psi.Environment["LLAMA_API_KEY"] = _apiKey; // read by llama-server like --api-key, but not visible in the command line
        lock (_log) _log.Clear();
        var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
        p.OutputDataReceived += (_, e) => Remember(e.Data);
        p.ErrorDataReceived += (_, e) => Remember(e.Data);
        var folder = Path.GetDirectoryName(options.ServerExe);
        try
        {
            // No "unable to start correctly" box from Windows: a failed start is reported by its exit code, in our words.
            if (!QuietStart.Run(p.Start)) throw new LlamaStartException(LlamaStartProblem.Other, null, folder, "Process.Start returned false");
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            p.Dispose();
            var fromError = LlamaStartup.ClassifyWin32(ex.NativeErrorCode);
            var deps = folder is null ? null : RuntimeDependencies.ScanThisPc(folder, Path.GetFileName(options.ServerExe));
            throw new LlamaStartException(LlamaStartup.Diagnose(fromError, deps) ?? fromError, null, folder,
                $"Process.Start: Win32 error {ex.NativeErrorCode}: {ex.Message}" + (deps is null ? "" : "\nImport scan: " + deps.Summary), ex, deps);
        }
        _process = p;
        var ledger = LlamaProcessLedger.PathFor(options.ServerExe);
        int pid = p.Id;
        LlamaProcessLedger.Add(ledger, pid);
        p.Exited += (_, _) => LlamaProcessLedger.Remove(ledger, pid);
        AttachToJob(p);
        try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch (Exception) { /* keeps the UI responsive while it thinks */ }
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        _base = new Uri($"http://127.0.0.1:{port}/");

        var deadline = Stopwatch.StartNew();
        var limit = loadTimeout ?? TimeSpan.FromMinutes(3);
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            if (p.HasExited)
            {
                var log = RecentLog();
                _process = null; _base = null;
                int exit = p.ExitCode;
                LlamaProcessLedger.Remove(ledger, pid);
                var message = $"llama-server stopped (exit code {exit}).\n{Tail(log, 1500)}";
                if (LooksLikeBindFailure(log))
                {
                    if (options.FixedPort is int fixedPort)
                        throw new InvalidOperationException($"Port {fixedPort} for the local API is used by another program; choose another port in settings.");
                    throw new PortInUseException(message);
                }
                // The exit code alone can mislead (0xC0000022 for a missing Visual C++ runtime): the import tables say which DLL it was.
                var fromExit = LlamaStartup.Classify(exit, log);
                var deps = folder is null ? null : RuntimeDependencies.ScanThisPc(folder, Path.GetFileName(options.ServerExe));
                var problem = LlamaStartup.Diagnose(fromExit, deps) ?? fromExit;
                if (deps is not null) LlamaStartup.Note($"AI: exit {LlamaStartup.Hex(exit)} ({fromExit}); import scan: {deps.Summary} → {problem}");
                throw new LlamaStartException(problem, exit, folder, Tail(log, 4000), dependencies: deps);
            }
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, new Uri(_base, "health"));
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(TimeSpan.FromSeconds(2));
                using var resp = await _http.SendAsync(req, cts.Token).ConfigureAwait(false);
                if (resp.StatusCode == HttpStatusCode.OK) return;
            }
            catch (HttpRequestException) { }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
            if (deadline.Elapsed > limit)
            {
                await StopAsync().ConfigureAwait(false);
                throw new TimeoutException("The model took too long to load.\n" + Tail(RecentLog(), 1500));
            }
            await Task.Delay(150, ct).ConfigureAwait(false);
        }
    }

    public static bool LooksLikeBindFailure(string log) =>
        log.Contains("bind", StringComparison.OrdinalIgnoreCase) || log.Contains("address already in use", StringComparison.OrdinalIgnoreCase)
        || log.Contains("couldn't start server", StringComparison.OrdinalIgnoreCase) || log.Contains("failed to listen", StringComparison.OrdinalIgnoreCase);

    static string Tail(string s, int max) => s.Length <= max ? s : s[^max..];

    void Remember(string? line)
    {
        if (string.IsNullOrEmpty(line)) return;
        lock (_log)
        {
            _log.Enqueue(line);
            while (_log.Count > 60) _log.Dequeue();
        }
    }

    public async Task StopAsync()
    {
        lock (_activeGate) _idleAllowed = false;
        var p = _process;
        _process = null;
        _base = null;
        if (p is null) return;
        try
        {
            if (!p.HasExited)
            {
                p.Kill(entireProcessTree: true);
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                try { await p.WaitForExitAsync(cts.Token).ConfigureAwait(false); } catch (OperationCanceledException) { }
            }
        }
        catch (InvalidOperationException) { }
        catch (System.ComponentModel.Win32Exception) { }
        finally { p.Dispose(); }
    }

    HttpRequestMessage Request(HttpMethod method, string path, object? body = null)
    {
        if (_base is null) throw new InvalidOperationException("The model isn't running");
        var req = new HttpRequestMessage(method, new Uri(_base, path));
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);
        if (body is string json) req.Content = new StringContent(json, Encoding.UTF8, "application/json");
        return req;
    }

    /// <summary>Exact token count of a text with the model's own tokenizer (POST /tokenize).</summary>
    public async Task<int> CountTokensAsync(string text, CancellationToken ct)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object> { ["content"] = text, ["add_special"] = false });
        using var busy = Busy();
        using var req = Request(HttpMethod.Post, "tokenize", json);
        using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        return doc.RootElement.GetProperty("tokens").GetArrayLength();
    }

    // ───────── 3.19: slot files (the processed fixed system prompt, kept across restarts) ─────────

    /// <summary>
    /// What slot 0's cache holds when it's a saved prefix (the slot file's name), set after a warm-up or restore; any
    /// other request on the slot clears it.
    /// </summary>
    public string? SlotPrefix { get; set; }

    /// <summary>Result of a slot save or restore: tokens and milliseconds (null when it failed).</summary>
    public sealed record SlotResult(int Tokens, double Ms);

    /// <summary>Saves slot 0's processed prompt to <paramref name="filename"/> in the --slot-save-path folder (POST /slots/0?action=save).</summary>
    public Task<SlotResult?> SaveSlotAsync(string filename, CancellationToken ct) => SlotActionAsync("save", filename, ct);

    /// <summary>Puts a saved prompt back into slot 0 (POST /slots/0?action=restore); on success <see cref="SlotPrefix"/> is the file.</summary>
    public async Task<SlotResult?> RestoreSlotAsync(string filename, CancellationToken ct)
    {
        var r = await SlotActionAsync("restore", filename, ct).ConfigureAwait(false);
        SlotPrefix = r is null ? null : filename;
        return r;
    }

    async Task<SlotResult?> SlotActionAsync(string action, string filename, CancellationToken ct)
    {
        if (Options?.SlotSavePath is null || !PromptPrefix.ValidFileName(filename)) return null;
        try
        {
            using var busy = Busy();
            var json = JsonSerializer.Serialize(new Dictionary<string, object> { ["filename"] = filename });
            using var req = Request(HttpMethod.Post, "slots/0?action=" + action, json);
            using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
            var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) { LlamaStartup.Note($"AI: slot {action} refused: HTTP {(int)resp.StatusCode} {ErrorMessage(body) ?? ""}"); return null; }
            return ParseSlotResult(body, action);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or IOException or InvalidOperationException)
        {
            LlamaStartup.Note($"AI: slot {action}: {ex.Message}");
            return null;
        }
    }

    /// <summary>Reads llama-server's slot save/restore reply ({"n_saved"|"n_restored": n, "timings": {"save_ms"|"restore_ms": ms}}).</summary>
    public static SlotResult? ParseSlotResult(string json, string action)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            string countKey = action == "save" ? "n_saved" : "n_restored", msKey = action == "save" ? "save_ms" : "restore_ms";
            if (!root.TryGetProperty(countKey, out var n) || !n.TryGetInt32(out var tokens)) return null;
            double ms = root.TryGetProperty("timings", out var t) && t.ValueKind == JsonValueKind.Object && t.TryGetProperty(msKey, out var m) && m.TryGetDouble(out var mv) ? mv : 0;
            return new SlotResult(tokens, ms);
        }
        catch (JsonException) { return null; }
    }

    public static string ChatRequestJson(IReadOnlyList<ChatMessage> messages, int maxTokens, double temperature) =>
        ChatRequestJson(messages, new ChatSettings(maxTokens, temperature));

    public static string ChatRequestJson(IReadOnlyList<ChatMessage> messages, ChatSettings settings)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteStartArray("messages");
            foreach (var m in messages)
            {
                w.WriteStartObject();
                w.WriteString("role", m.Role);
                if (m.Images is { Count: > 0 } images)
                {
                    // OpenAI content parts: the text, then each picture as a data: URL (llama-server's mtmd decodes it).
                    w.WriteStartArray("content");
                    w.WriteStartObject(); w.WriteString("type", "text"); w.WriteString("text", m.Content); w.WriteEndObject();
                    foreach (var img in images)
                    {
                        w.WriteStartObject();
                        w.WriteString("type", "image_url");
                        w.WriteStartObject("image_url");
                        w.WriteString("url", "data:" + img.MimeType + ";base64," + Convert.ToBase64String(img.Data));
                        w.WriteEndObject();
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();
                }
                else w.WriteString("content", m.Content);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteBoolean("stream", true);
            w.WriteStartObject("stream_options"); w.WriteBoolean("include_usage", true); w.WriteEndObject();
            w.WriteNumber("max_tokens", settings.MaxTokens);
            w.WriteNumber("temperature", settings.Temperature);
            w.WriteNumber("top_p", 0.95);
            w.WriteNumber("top_k", 64);
            w.WriteNumber("min_p", 0.05);
            w.WriteNumber("repeat_penalty", settings.Dry ? 1.05 : 1.0);
            if (settings.Dry)
            {
                // DRY: discourages a small model from looping through the same sentence pattern ("* .NET 7 was released…").
                w.WriteNumber("dry_multiplier", 0.6);
                w.WriteNumber("dry_base", 1.75);
                w.WriteNumber("dry_allowed_length", 4);
            }
            if (settings.EnableThinking is bool think)
            {
                w.WriteStartObject("chat_template_kwargs");
                w.WriteBoolean("enable_thinking", think);
                w.WriteEndObject();
            }
            if (settings.Grammar is { } grammar) w.WriteString("grammar", grammar);
            else if (settings.Schema is { } schema) { w.WriteStartObject("response_format"); w.WriteString("type", "json_schema"); w.WriteStartObject("json_schema"); w.WriteString("name", "answer"); w.WritePropertyName("schema"); w.WriteRawValue(schema); w.WriteEndObject(); w.WriteEndObject(); }
            w.WriteBoolean("cache_prompt", settings.CachePrompt);
            if (settings.Slot is int slot) w.WriteNumber("id_slot", slot);
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    /// <summary>
    /// Streams an answer (POST /v1/chat/completions with stream=true). Cancelling the token aborts the HTTP request,
    /// which makes llama-server stop generating.
    /// </summary>
    public IAsyncEnumerable<ChatChunk> ChatAsync(IReadOnlyList<ChatMessage> messages, int maxTokens, double temperature, CancellationToken ct) =>
        ChatAsync(messages, new ChatSettings(maxTokens, temperature), ct);

    public async IAsyncEnumerable<ChatChunk> ChatAsync(IReadOnlyList<ChatMessage> messages, ChatSettings settings, [EnumeratorCancellation] CancellationToken ct)
    {
        using var busy = Busy();
        SlotPrefix = null; // the slot will hold this request's prompt
        using var req = Request(HttpMethod.Post, "v1/chat/completions", ChatRequestJson(messages, settings));
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            yield return new ChatChunk(null, "error", null, null, null, $"HTTP {(int)resp.StatusCode}: {ErrorMessage(body) ?? body}");
            yield break;
        }
        await using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await foreach (var data in Sse.ReadDataAsync(stream, ct).ConfigureAwait(false))
        {
            if (data == "[DONE]") yield break;
            var chunk = ParseChunk(data);
            if (chunk is not null) yield return chunk;
        }
    }

    static string? ErrorMessage(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("error", out var e))
                return e.ValueKind == JsonValueKind.Object && e.TryGetProperty("message", out var m) ? m.GetString() : e.ToString();
        }
        catch (JsonException) { }
        return null;
    }

    /// <summary>Reads one SSE data payload of an OpenAI-style chat stream (llama.cpp adds "timings" on the last one).</summary>
    public static ChatChunk? ParseChunk(string json)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json); }
        catch (JsonException) { return null; }
        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            if (root.TryGetProperty("error", out var err))
                return new ChatChunk(null, "error", null, null, null, err.ValueKind == JsonValueKind.Object && err.TryGetProperty("message", out var m) ? m.GetString() : err.ToString());
            string? text = null, finish = null, thinking = null;
            if (root.TryGetProperty("choices", out var choices) && choices.ValueKind == JsonValueKind.Array && choices.GetArrayLength() > 0)
            {
                var c0 = choices[0];
                bool hasDelta = c0.TryGetProperty("delta", out var delta) && delta.ValueKind == JsonValueKind.Object;
                if (hasDelta && delta.TryGetProperty("reasoning_content", out var rc) && rc.ValueKind == JsonValueKind.String)
                    thinking = rc.GetString();
                if (hasDelta && delta.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.String)
                    text = content.GetString();
                else if (c0.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String) text = t.GetString();
                if (c0.TryGetProperty("finish_reason", out var fr) && fr.ValueKind == JsonValueKind.String) finish = fr.GetString();
            }
            int? pt = null, at = null, cached = null, processed = null;
            double? tps = null, pps = null, pms = null;
            if (root.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object)
            {
                if (usage.TryGetProperty("prompt_tokens", out var p) && p.TryGetInt32(out var pv)) pt = pv;
                if (usage.TryGetProperty("completion_tokens", out var c) && c.TryGetInt32(out var cv)) at = cv;
            }
            if (root.TryGetProperty("timings", out var timings) && timings.ValueKind == JsonValueKind.Object)
            {
                if (pt is null && timings.TryGetProperty("prompt_n", out var pn) && pn.TryGetInt32(out var pnv)) pt = pnv;
                if (at is null && timings.TryGetProperty("predicted_n", out var prn) && prn.TryGetInt32(out var prnv)) at = prnv;
                if (timings.TryGetProperty("predicted_per_second", out var gps) && gps.TryGetDouble(out var gpsv)) tps = gpsv;
                if (timings.TryGetProperty("prompt_per_second", out var ppr) && ppr.TryGetDouble(out var pprv)) pps = pprv;
                if (timings.TryGetProperty("cache_n", out var cn) && cn.TryGetInt32(out var cnv)) cached = cnv;
                if (timings.TryGetProperty("prompt_n", out var pn2) && pn2.TryGetInt32(out var pn2v)) processed = pn2v;
                if (timings.TryGetProperty("prompt_ms", out var pm) && pm.TryGetDouble(out var pmv)) pms = pmv;
            }
            if (string.IsNullOrEmpty(thinking)) thinking = null;
            if (text is null && thinking is null && finish is null && pt is null && at is null && tps is null) return null;
            return new ChatChunk(string.IsNullOrEmpty(text) ? null : text, finish, pt, at, tps, null, thinking, pps)
            {
                CachedTokens = cached, ProcessedTokens = processed, PromptMs = pms,
            };
        }
    }

    // ---------------------------------------------------------------- Windows: die with us

    void AttachToJob(Process p)
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            if (_job == IntPtr.Zero)
            {
                _job = Win32.CreateJobObject(IntPtr.Zero, null);
                if (_job == IntPtr.Zero) return;
                var info = new Win32.JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
                info.BasicLimitInformation.LimitFlags = Win32.JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
                int size = Marshal.SizeOf<Win32.JOBOBJECT_EXTENDED_LIMIT_INFORMATION>();
                var ptr = Marshal.AllocHGlobal(size);
                try
                {
                    Marshal.StructureToPtr(info, ptr, false);
                    Win32.SetInformationJobObject(_job, Win32.JobObjectExtendedLimitInformation, ptr, (uint)size);
                }
                finally { Marshal.FreeHGlobal(ptr); }
            }
            Win32.AssignProcessToJobObject(_job, p.Handle);
        }
        catch (Exception) { /* best effort: Dispose still kills it */ }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
        if (_job != IntPtr.Zero && OperatingSystem.IsWindows()) { Win32.CloseHandle(_job); _job = IntPtr.Zero; }
    }

    static class Win32
    {
        public const uint JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x2000;
        public const int JobObjectExtendedLimitInformation = 9;

        [StructLayout(LayoutKind.Sequential)]
        public struct JOBOBJECT_BASIC_LIMIT_INFORMATION
        {
            public long PerProcessUserTimeLimit;
            public long PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize;
            public UIntPtr MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass;
            public uint SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct IO_COUNTERS
        {
            public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount, ReadTransferCount, WriteTransferCount, OtherTransferCount;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
        {
            public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
            public IO_COUNTERS IoInfo;
            public UIntPtr ProcessMemoryLimit;
            public UIntPtr JobMemoryLimit;
            public UIntPtr PeakProcessMemoryUsed;
            public UIntPtr PeakJobMemoryUsed;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr CreateJobObject(IntPtr lpJobAttributes, string? lpName);
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool SetInformationJobObject(IntPtr hJob, int infoClass, IntPtr lpJobObjectInfo, uint cbJobObjectInfoLength);
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool AssignProcessToJobObject(IntPtr hJob, IntPtr hProcess);
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool CloseHandle(IntPtr hObject);
    }
}

/// <summary>A small, tolerant Server-Sent Events reader: "data:" lines (joined when split over several), comments and other fields ignored, CRLF or LF.</summary>
public static class Sse
{
    public static async IAsyncEnumerable<string> ReadDataAsync(Stream stream, [EnumeratorCancellation] CancellationToken ct)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, bufferSize: 4096, leaveOpen: true);
        var data = new StringBuilder();
        bool has = false;
        while (true)
        {
            var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
            if (line is null) break;
            if (line.Length == 0)
            {
                if (has) { yield return data.ToString(); data.Clear(); has = false; }
                continue;
            }
            if (line[0] == ':') continue; // comment / keep-alive
            if (line.StartsWith("data:", StringComparison.Ordinal))
            {
                var v = line.AsSpan(5);
                if (v.Length > 0 && v[0] == ' ') v = v[1..];
                if (has) data.Append('\n');
                data.Append(v);
                has = true;
                // Some servers don't send the blank line after "[DONE]" or a complete JSON object: hand it over now.
                if (data.Length > 0 && (data.ToString() == "[DONE]" || LooksComplete(data)))
                {
                    yield return data.ToString(); data.Clear(); has = false;
                }
            }
            // "event:", "id:", "retry:" are not used by the chat stream.
        }
        if (has) yield return data.ToString();
    }

    static bool LooksComplete(StringBuilder sb)
    {
        if (sb.Length < 2 || sb[0] != '{' || sb[^1] != '}') return false;
        try { using var _ = JsonDocument.Parse(sb.ToString()); return true; }
        catch (JsonException) { return false; }
    }
}
