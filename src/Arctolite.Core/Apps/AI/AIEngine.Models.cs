using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Channels;

namespace Arctolite.Core.Apps.AI;

/// <summary>
/// The model side of the engine: which model answers (settings, per-question override, vision), downloading and
/// deleting models, thinking, answer length, battery saver, follow-up questions, Continue, plain generation, the
/// benchmark and the local API.
/// </summary>
public sealed partial class AIEngine
{
    /// <summary>The model a question is answered with: catalog key (or "custom"), its file and, when a picture is asked about, its vision part.</summary>
    public sealed record ModelChoice(string Key, string Name, string Path, AIModelInfo? Info, string? Projector);

    /// <summary>Everything decided about an answer before it starts.</summary>
    internal sealed record AnswerPlan(ModelChoice Model, AISettings Settings, bool? EnableThinking, bool Thinks, IReadOnlyList<AIImage>? Images);

    /// <summary>Largest picture accepted (the window downscales before sending).</summary>
    public const int MaxImageBytes = 8 * 1024 * 1024;
    public const int MaxImages = 4;
    /// <summary>Tokens a picture costs in Gemma 3's prompt (256 soft tokens plus markers).</summary>
    internal const int ImageTokens = 260;
    /// <summary>
    /// Draft while the vision part is loaded? b13002 can (it loads and runs), but the 1B draft model can't see the
    /// picture, so it guesses badly (8% of drafts accepted, 7 vs 17 tokens/s measured): no drafting with vision.
    /// </summary>
    internal const bool DraftWithVision = false;

    const string CustomKey = "custom";
    const string DraftKey = "gemma3-1b";
    const string DraftTargetKey = "gemma3-4b";

    // ---------------------------------------------------------------- files

    public static string ModelFile(string dataDir, AIModelInfo m) => Path.Combine(dataDir, m.File.Folder, m.File.Name);
    public static string? ProjectorFile(string dataDir, AIModelInfo m) => m.Projector is { } p ? Path.Combine(dataDir, p.Folder, p.Name) : null;

    public IReadOnlyList<AIModelInfo> Models => ModelCatalog.All;

    /// <summary>How llama-server runs right now (null when it doesn't): model, projector, draft, threads… (diagnostics).</summary>
    public LlamaOptions? RunningOptions => _server.IsRunning ? _running : null;

    /// <summary>The model the settings point at (null for a custom .gguf that exists).</summary>
    public AIModelInfo? CurrentModel => ChooseModel(_settings, null, false, _dataDir, File.Exists, out _)?.Info;

    public bool IsModelInstalled(string key, bool withVision = false)
    {
        if (ModelCatalog.Find(key) is not { } m) return false;
        if (!ModelComplete(_dataDir, m)) return false;
        return !withVision || (ProjectorFile(_dataDir, m) is { } p && File.Exists(p));
    }

    public long ModelBytesOnDisk(string key)
    {
        if (ModelCatalog.Find(key) is not { } m) return 0;
        long total = 0;
        foreach (var f in new[] { ModelFile(_dataDir, m), ProjectorFile(_dataDir, m) })
        {
            if (f is null) continue;
            foreach (var path in new[] { f, f + ".part" })
                try { if (File.Exists(path)) total += new FileInfo(path).Length; } catch (IOException) { }
        }
        return total;
    }

    const string OfflineDownloadMessage = "Arctolite AI is set to work offline, so nothing can be downloaded. Turn off \"Offline\" in settings to download.";

    public async Task DownloadModelAsync(string key, bool withVision, IProgress<DownloadProgress>? progress, CancellationToken ct)
    {
        if (_settings.Offline) throw new InvalidOperationException(OfflineDownloadMessage);
        var m = ModelCatalog.Find(key) ?? throw new ArgumentException($"There's no model called \"{key}\".", nameof(key));
        var tasks = new List<Task>();
        if (!ModelComplete(_dataDir, m))
            tasks.Add(Task.Run(() => AIDownloads.DownloadAsync(_download, m.File, ModelFile(_dataDir, m), progress, m.Name, ct), ct));
        if (withVision && m.Projector is { } proj && !File.Exists(ProjectorFile(_dataDir, m)))
            tasks.Add(Task.Run(() => AIDownloads.DownloadAsync(_download, proj, ProjectorFile(_dataDir, m)!, progress, m.Name + " (vision)", ct), ct));
        await Task.WhenAll(tasks).ConfigureAwait(false);
        if (_status.State == AIState.NotInstalled && IsInstalled) SetStatus(AIState.Stopped, "Ready to start");
    }

    public bool DeleteModel(string key)
    {
        if (ModelCatalog.Find(key) is not { } m) return false;
        var file = ModelFile(_dataDir, m);
        var proj = ProjectorFile(_dataDir, m);
        bool Uses(LlamaOptions? o) => o is not null && (PathEquals(o.ModelPath, file) || PathEquals(o.DraftModel, file) || PathEquals(o.Projector, proj));
        if (Uses(_server.IsRunning ? _running : null) || Uses(_loading))
            return false; // in use, or being loaded (a model switch)
        bool any = false;
        foreach (var f in new[] { file, file + ".part", proj, proj + ".part" })
        {
            if (f is null || !File.Exists(f)) continue;
            try { if (AIHost.RemoveFile is { } remove && !f.EndsWith(".part", StringComparison.Ordinal)) any |= remove(f); else { File.Delete(f); any = true; } } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        if (any && !IsInstalled && !_server.IsRunning) SetStatus(AIState.NotInstalled, "Needs a download for the chosen model");
        return any;
    }

    public bool DeletePartialDownload(string key)
    {
        if (ModelCatalog.Find(key) is not { } m) return false;
        bool any = false;
        foreach (var f in new[] { ModelFile(_dataDir, m), ProjectorFile(_dataDir, m) })
            try { if (f is not null && File.Exists(f + ".part")) { File.Delete(f + ".part"); any = true; } } catch (IOException) { } catch (UnauthorizedAccessException) { }
        return any;
    }

    /// <summary>What llama-server is starting with right now (null when it isn't starting).</summary>
    volatile LlamaOptions? _loading;

    /// <summary>
    /// Starts llama-server, remembering what is being loaded so it can't be deleted meanwhile. When it still won't
    /// start after its retries for a reason a fresh unpack can fix (access denied, a DLL missing or damaged), the
    /// llama.cpp runtime is unpacked again once (downloaded again if its archive is gone and we're online) and started
    /// once more.
    /// </summary>
    async Task StartServerAsync(LlamaOptions options, CancellationToken ct)
    {
        _loading = options;
        try
        {
            // Before starting: can we open every file it loads for running? A file Windows or an antivirus refuses
            // (or that's gone) is fixed by unpacking again as us, instead of a start that fails with 0xC0000022.
            if (OperatingSystem.IsWindows() && AIDownloads.RuntimeOf(_dataDir, options.ServerExe) is { } own)
            {
                // Every DLL it imports, found by name before starting: the Visual C++ runtime missing is said as such
                // (with Install it) instead of a start that dies with a misleading exit code; a DLL missing from the
                // folder is unpacked again.
                var dir = Path.GetDirectoryName(options.ServerExe)!;
                var deps = await Task.Run(() => RuntimeDependencies.ScanThisPc(dir, Path.GetFileName(options.ServerExe)), ct).ConfigureAwait(false);
                if (deps is { Clean: false })
                {
                    LlamaStartup.Note("AI: before start, import scan: " + deps.Summary);
                    var found = LlamaStartup.Diagnose(null, deps);
                    if (found == LlamaStartProblem.VcRuntimeMissing)
                        throw new LlamaStartException(LlamaStartProblem.VcRuntimeMissing, null, dir, "Import scan: " + deps.Summary, dependencies: deps);
                    if (found is { } f && RuntimeDependencies.RepairCanHelp(deps) && RuntimeProbe.ShouldRepair(f, _runtimeRepaired))
                    {
                        _runtimeRepaired = true;
                        await RepairRuntimeAsync(own, ct).ConfigureAwait(false);
                    }
                }
                var refused = await Task.Run(() => RuntimeProbe.Probe(Path.GetDirectoryName(options.ServerExe)!), ct).ConfigureAwait(false);
                var pre = RuntimeProbe.Decide(refused);
                if (pre is not null)
                {
                    LlamaStartup.Note($"AI: before start, {pre}: " + string.Join(", ", refused.Select(r => $"{r.File} (error {r.Error})")));
                    if (RuntimeProbe.ShouldRepair(pre, _runtimeRepaired))
                    {
                        _runtimeRepaired = true;
                        await RepairRuntimeAsync(own, ct).ConfigureAwait(false);
                    }
                }
            }
            try { await _server.StartAsync(options, ct).ConfigureAwait(false); }
            catch (LlamaStartException ex) when (LlamaStartup.CanRepair(ex.Problem) && RuntimeDependencies.RepairCanHelp(ex.Dependencies) && !_runtimeRepaired
                && AIDownloads.RuntimeOf(_dataDir, options.ServerExe) is { } rt)
            {
                _runtimeRepaired = true;
                if (!await RepairRuntimeAsync(rt, ct).ConfigureAwait(false)) throw;
                await _server.StartAsync(options, ct).ConfigureAwait(false);
            }
            _runtimeRepaired = false; // a later failure may repair again
        }
        finally { _loading = null; }
    }

    volatile bool _runtimeRepaired;

    /// <summary>Unpacks the llama.cpp runtime again (re-downloading its pinned archive when needed). False when it couldn't.</summary>
    async Task<bool> RepairRuntimeAsync(AIAsset rt, CancellationToken ct)
    {
        var archive = Path.Combine(_dataDir, "downloads", rt.Name);
        try
        {
            SetStatus(AIState.Starting, "Reinstalling the AI engine…");
            LlamaStartup.Note($"AI: llama-server still won't start; unpacking {rt.Name} again");
            await _server.StopAsync().ConfigureAwait(false);
            if (!File.Exists(archive) || new FileInfo(archive).Length != rt.Size)
            {
                if (_settings.Offline) { LlamaStartup.Note("AI: can't re-download the runtime while offline"); return false; }
                await AIDownloads.DownloadAsync(_download, rt, archive, null, "llama.cpp", ct).ConfigureAwait(false);
            }
            else if (!string.Equals(await AIDownloads.Sha256Async(archive, ct).ConfigureAwait(false), rt.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(archive);
                if (_settings.Offline) return false;
                await AIDownloads.DownloadAsync(_download, rt, archive, null, "llama.cpp", ct).ConfigureAwait(false);
            }
            await Task.Run(() =>
            {
                // Files another (e.g. elevated) process left with their own permissions get the folder's back, so they can be replaced.
                RuntimeProbe.ResetInheritance(AIDownloads.RuntimeDir(_dataDir, rt));
                AIDownloads.InstallRuntime(archive, rt, _dataDir);
            }, ct).ConfigureAwait(false);
            try { File.Delete(archive); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            // Give an antivirus a moment with the new files before running them.
            await Task.Delay(TimeSpan.FromSeconds(2), ct).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            LlamaStartup.Note("AI: reinstalling the runtime failed: " + ex);
            return false;
        }
    }

    static bool PathEquals(string? a, string? b) =>
        a is not null && b is not null && string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    // ---------------------------------------------------------------- choosing the model

    /// <summary>
    /// Which model answers: the per-question override (a catalog key), else a custom .gguf that exists, else the
    /// settings' catalog model. With <paramref name="needVision"/> the model must have its vision part on disk;
    /// otherwise the first downloaded vision model is used, else null with a message in <paramref name="error"/>.
    /// </summary>
    public static ModelChoice? ChooseModel(AISettings s, string? overrideKey, bool needVision, string dataDir, Func<string, bool> exists, out string? error)
    {
        error = null;
        ModelChoice? c;
        if (!string.IsNullOrWhiteSpace(overrideKey))
        {
            var m = ModelCatalog.Find(overrideKey);
            if (m is null) { error = $"There's no model called \"{overrideKey}\"."; return null; }
            if (!exists(ModelFile(dataDir, m))) { error = $"{m.Name} isn't downloaded yet — download it in Models first."; return null; }
            c = new ModelChoice(m.Key, m.Name, ModelFile(dataDir, m), m, null);
        }
        else if (!string.IsNullOrWhiteSpace(s.CustomModelPath) && exists(s.CustomModelPath))
            c = new ModelChoice(CustomKey, System.IO.Path.GetFileNameWithoutExtension(s.CustomModelPath), s.CustomModelPath, null, null);
        else
        {
            var m = ModelCatalog.Find(s.ModelKey) ?? ModelCatalog.Default;
            c = new ModelChoice(m.Key, m.Name, ModelFile(dataDir, m), m, null);
        }
        if (!needVision) return c;
        if (c.Info is { Vision: true } info && ProjectorFile(dataDir, info) is { } own && exists(own) && exists(c.Path))
            return c with { Projector = own };
        var vision = ModelCatalog.All.FirstOrDefault(m => m.Vision && exists(ModelFile(dataDir, m)) && exists(ProjectorFile(dataDir, m)!));
        if (vision is not null)
            return new ModelChoice(vision.Key, vision.Name, ModelFile(dataDir, vision), vision, ProjectorFile(dataDir, vision));
        var want = ModelCatalog.VisionModel;
        error = want is null ? "No model here can look at pictures."
            : $"{(c.Info?.Vision == true ? c.Name + " needs its vision part to look at pictures" : c.Name + " can't look at pictures")}. Download {want.Name} with vision in Models (about {want.DownloadBytes / 1e9:F1} GB), then ask again.";
        return null;
    }

    /// <summary>(chat_template_kwargs.enable_thinking to send, whether the model will think).</summary>
    public static (bool? Kwarg, bool Thinks) ThinkingFor(ThinkingSupport support, bool? asked, bool setting) => support switch
    {
        ThinkingSupport.Optional => (asked ?? setting, asked ?? setting),
        ThinkingSupport.Always => (null, true),
        _ => (null, false),
    };

    /// <summary>Tokens the model may write: Short 256, Normal the setting, Detailed 1.5×; thinking adds room for the reasoning.</summary>
    public static int MaxTokensFor(AnswerLength length, int setting, bool thinking)
    {
        setting = Math.Max(64, setting);
        int answer = length switch { AnswerLength.Short => Math.Min(256, setting), AnswerLength.Detailed => setting * 3 / 2, _ => setting };
        return thinking ? answer + Math.Max(1024, answer * 2) : answer;
    }

    /// <summary>Checks the pictures (count, type, size). Null when fine.</summary>
    public static string? CheckImages(IReadOnlyList<AIImage>? images)
    {
        if (images is not { Count: > 0 }) return null;
        if (images.Count > MaxImages) return $"Please attach at most {MaxImages} pictures to one question.";
        foreach (var img in images)
        {
            if (img.Data is not { Length: > 0 }) return $"{System.IO.Path.GetFileName(img.Path)} is empty.";
            if (!img.MimeType.StartsWith("image/", StringComparison.OrdinalIgnoreCase) || img.MimeType.Contains("svg", StringComparison.OrdinalIgnoreCase))
                return $"{System.IO.Path.GetFileName(img.Path)} isn't a picture the model can read (use JPEG, PNG, WebP, GIF or BMP).";
            if (img.Data.Length > MaxImageBytes) return $"{System.IO.Path.GetFileName(img.Path)} is too big ({img.Data.Length / 1e6:F1} MB); pictures can be up to {MaxImageBytes / 1024 / 1024} MB.";
        }
        return null;
    }

    /// <summary>The model, effective settings (length, thinking, context) and pictures for one question; null with a message when it can't be answered.</summary>
    internal AnswerPlan? PlanAnswer(AISettings s, AskOptions o, out string? error)
    {
        error = CheckImages(o.Images);
        if (error is not null) return null;
        bool vision = o.Images is { Count: > 0 } || AIHost.LongHistory && o.EarlierImages is { Count: > 0 };
        var model = ChooseModel(s, o.ModelKey, vision, _dataDir, File.Exists, out error);
        if (model is null) return null;
        var (kwarg, thinks) = ThinkingFor(model.Info?.Thinking ?? ThinkingSupport.None, o.Thinking, s.Thinking);
        var e = Clone(s);
        e.Length = o.Length ?? s.Length;
        e.Thinking = thinks;
        e.MaxAnswerTokens = MaxTokensFor(e.Length, s.MaxAnswerTokens, thinks);
        e.ContextSize = ContextFor(s, model.Info);
        return new AnswerPlan(model, e, kwarg, thinks, o.Images is { Count: > 0 } ? o.Images : null);
    }

    /// <summary>
    /// 8-bit V cache only where it pays: compact memory on, 8K+ context, and not Gemma 3 (sliding-window attention keeps
    /// its cache small already). It costs about half the generation speed on the CPU (see <see cref="LlamaOptions.CompactV"/>).
    /// </summary>
    public static bool CompactVFor(bool compactMemory, int context, string modelKey) =>
        compactMemory && context >= 8192 && !modelKey.StartsWith("gemma3", StringComparison.OrdinalIgnoreCase) && !modelKey.StartsWith("gemma4", StringComparison.OrdinalIgnoreCase);

    static int ContextFor(AISettings s, AIModelInfo? m) => Math.Clamp(s.ContextSize, 1024, Math.Min(131072, m?.MaxContext ?? 131072));

    static readonly System.Reflection.MethodInfo CloneMethod = typeof(object).GetMethod("MemberwiseClone", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
    /// <summary>A shallow copy of the settings (lists are shared, so only change plain values on it).</summary>
    internal static AISettings Clone(AISettings s) => (AISettings)CloneMethod.Invoke(s, null)!;

    // ---------------------------------------------------------------- battery, speed

    /// <summary>Whether battery saver is in effect right now (fewer threads, fewer pages, no follow-up suggestions).</summary>
    public bool SavingBattery => SystemUsage.BatterySaverOn(_settings.BatterySaver, _settings.BatterySaver == BatteryMode.Auto && SystemUsage.OnBattery());

    /// <summary>How many result pages to read: 3 in fast mode or while saving battery.</summary>
    internal int EffectivePagesToRead => _settings.FastMode || SavingBattery ? 3 : Math.Clamp(_settings.PagesToRead, 1, 10);

    // ---------------------------------------------------------------- local API

    /// <summary>The OpenAI-compatible address other apps can use (while <see cref="AISettings.LocalApi"/> is on and the model runs).</summary>
    public Uri? LocalApiAddress => _server.IsRunning && _running?.FixedPort is int p ? new Uri($"http://127.0.0.1:{p}/v1") : null;

    /// <summary>
    /// The local API's key. When <see cref="AISettings.LocalApiKey"/> is empty a random one is generated and stored
    /// in the settings object (the window saves the settings so it stays the same next time).
    /// </summary>
    public string LocalApiKey => EnsureLocalApiKey(_settings);

    static string EnsureLocalApiKey(AISettings s)
    {
        if (string.IsNullOrWhiteSpace(s.LocalApiKey)) s.LocalApiKey = "arct-" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(20));
        return s.LocalApiKey;
    }

    // ---------------------------------------------------------------- follow-ups

    /// <summary>Three short follow-up questions from the model's reply: list markers, numbering and quotes removed; only real questions.</summary>
    public static IReadOnlyList<string> ParseFollowUps(string text)
    {
        var list = new List<string>();
        foreach (var raw in text.Replace("\r", "").Split('\n'))
        {
            var line = raw.Trim();
            // "1. ", "2) ", "- ", "* ", "• ", "Q1: "
            line = System.Text.RegularExpressions.Regex.Replace(line, @"^(?:[-*•·]+|\(?\d{1,2}[.):]|Q\d?[:.)])\s*", "");
            line = line.Trim().Trim('"', '\'', '“', '”', '*', '`').Trim();
            if (line.Length < 8 || line.Length > 160 || !line.EndsWith('?')) continue;
            if (!line.Any(char.IsLetter)) continue;
            if (list.Any(x => string.Equals(x, line, StringComparison.OrdinalIgnoreCase))) continue;
            list.Add(line);
            if (list.Count == 3) break;
        }
        return list;
    }

    public static IReadOnlyList<ChatMessage> FollowUpPrompt(string question, string answer) => new[]
    {
        new ChatMessage("system", "You suggest follow-up questions. Reply with exactly three short questions, one per line, nothing else."),
        new ChatMessage("user", $"Question: {AIText.TruncateTokens(question, 80)}\n\nAnswer: {AIText.TruncateTokens(System.Text.RegularExpressions.Regex.Replace(answer, @"\[\d+\]", ""), 300)}\n\nWrite three short follow-up questions (under 12 words each) the user might ask next."),
    };

    /// <summary>After the answer: one short extra request for follow-up questions (emitted after AIDone; saved on the answer unless incognito).</summary>
    async Task SuggestFollowUpsAsync(Action<AIEvent> emit, AnswerPlan plan, long answerId, MessageExtras extras, string question, string answer, bool incognito, CancellationToken ct)
    {
        var s = _settings;
        if (!s.SuggestFollowUps || SavingBattery || ct.IsCancellationRequested || answer.Length < 20) return;
        if (plan.Model.Info?.Thinking == ThinkingSupport.Always) return; // it would spend the 60 tokens thinking
        try
        {
            var sb = new StringBuilder();
            await _answerGate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (!_server.IsRunning) return;
                var cs = new ChatSettings(60, 0.2) { Dry = false, EnableThinking = plan.Model.Info?.Thinking == ThinkingSupport.Optional ? false : null };
                await foreach (var c in _server.ChatAsync(FollowUpPrompt(question, answer), cs, ct).ConfigureAwait(false))
                {
                    if (c.Error is not null) return;
                    if (c.Text is { } t) sb.Append(t);
                }
            }
            finally { _answerGate.Release(); }
            var qs = ParseFollowUps(sb.ToString());
            if (qs.Count == 0) return;
            emit(new AIFollowUps(qs));
            if (!incognito && answerId > 0) _store.UpdateExtras(answerId, extras with { FollowUps = qs.ToList() });
        }
        catch (Exception ex) when (ex is OperationCanceledException or HttpRequestException or IOException or InvalidOperationException) { }
    }

    // ---------------------------------------------------------------- pictures

    /// <summary>Copies attached pictures into &lt;data&gt;/images/ (so the conversation still shows them later); returns their paths.</summary>
    List<string>? SaveImages(IReadOnlyList<AIImage>? images)
    {
        if (images is not { Count: > 0 }) return null;
        var dir = Path.Combine(_dataDir, "images");
        Directory.CreateDirectory(dir);
        var paths = new List<string>();
        foreach (var img in images)
        {
            var ext = Path.GetExtension(img.Path);
            if (string.IsNullOrEmpty(ext) || ext.Length > 6) ext = "." + img.MimeType.Split('/').Last().Replace("jpeg", "jpg");
            var path = Path.Combine(dir, $"{DateTime.Now:yyyyMMdd-HHmmss}-{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(4))}{ext.ToLowerInvariant()}");
            try { File.WriteAllBytes(path, img.Data); paths.Add(path); } catch (IOException) { }
        }
        return paths;
    }

    /// <summary>
    /// The pictures saved with a conversation's last question (for Regenerate), read again from &lt;data&gt;/images;
    /// missing files skipped; null when there are none.
    /// </summary>
    internal IReadOnlyList<AIImage>? SavedImages(long conversationId)
    {
        try
        {
            if (!_store.ConversationExists(conversationId)) return null;
            var question = _store.Messages(conversationId).LastOrDefault(m => m.Role == "user");
            if (question?.Extras.ImagePaths is not { Count: > 0 } paths) return null;
            var dir = Path.GetFullPath(Path.Combine(_dataDir, "images")) + Path.DirectorySeparatorChar;
            var list = new List<AIImage>();
            foreach (var p in paths.Take(MaxImages))
            {
                var full = Path.GetFullPath(p);
                if (!full.StartsWith(dir, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal) || !File.Exists(full)) continue;
                try
                {
                    var mime = Path.GetExtension(full).ToLowerInvariant() switch { ".png" => "image/png", ".gif" => "image/gif", ".webp" => "image/webp", ".bmp" => "image/bmp", _ => "image/jpeg" };
                    list.Add(new AIImage(full, File.ReadAllBytes(full), mime));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            return list.Count > 0 ? list : null;
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException) { return null; }
    }

    /// <summary>The pictures of earlier questions, by their place in <paramref name="previous"/>; null when there are none (or the app doesn't keep them).</summary>
    public static IReadOnlyDictionary<int, IReadOnlyList<AIImage>>? EarlierPicturesOf(IReadOnlyList<AIMessage> previous, AskOptions o)
    {
        if (!AIHost.LongHistory || o.EarlierImages is not { Count: > 0 } l) return null; var d = new Dictionary<int, IReadOnlyList<AIImage>>(); var asked = Enumerable.Range(0, previous.Count).Where(i => previous[i].Role == "user").ToList();
        foreach (var e in l) if (e.Back >= 1 && e.Back <= asked.Count && e.Images.Count > 0 && CheckImages(e.Images) is null) d[asked[^e.Back]] = e.Images;
        return d.Count > 0 ? d : null;
    }

    /// <summary>The pictures go with the question (the last user message).</summary>
    public static IReadOnlyList<ChatMessage> AttachImages(IReadOnlyList<ChatMessage> messages, IReadOnlyList<AIImage>? images)
    {
        if (images is not { Count: > 0 }) return messages;
        int i = -1;
        for (int k = messages.Count - 1; k >= 0; k--) if (messages[k].Role == "user") { i = k; break; }
        if (i < 0) return messages;
        var list = messages.ToList();
        list[i] = list[i] with { Images = images };
        return list;
    }

    /// <summary>What the question is saved with: how it was asked and its pictures.</summary>
    MessageExtras QuestionExtras(AskOptions o) => new()
    {
        ImagePaths = SaveImages(o.Images),
        Focus = o.Focus, Time = o.Time, Url = o.Url, ForcedTool = o.ForcedTool, UseLibrary = o.UseLibrary,
        AskedThinking = o.Thinking,
    };

    // ---------------------------------------------------------------- Continue

    /// <summary>A stopped answer is saved with this mark at the end; Continue takes it off.</summary>
    public const string StoppedMark = " …";

    public static string WithoutStoppedMark(string text) => text.EndsWith(StoppedMark, StringComparison.Ordinal) ? text[..^StoppedMark.Length] : text;

    /// <summary>
    /// Carries on the last answer: the same prompt (with the answer's sources as snippets), the answer so far as an
    /// assistant prefill, and only the new text streamed and appended to the stored answer.
    /// </summary>
    async Task ContinueAsync(ChannelWriter<AIEvent> output, long conv, AskOptions options, AnswerPlan plan, Stopwatch total, CancellationToken ct)
    {
        void Emit(AIEvent e) => output.TryWrite(e);
        var previous = options.Incognito ? (options.History?.ToList() ?? new()) : _store.Messages(conv).ToList();
        if (previous.Count == 0 || previous[^1].Role != "assistant") { Emit(new AIFailed("There's no answer to continue.")); return; }
        var last = previous[^1];
        int qi = previous.FindLastIndex(m => m.Role == "user");
        if (qi < 0) { Emit(new AIFailed("There's no answer to continue.")); return; }
        var question = previous[qi].Text;
        // The model that wrote it carries on, when it's still here.
        if (options.ModelKey is null && last.Extras.ModelKey is { } k && k != plan.Model.Key && IsModelInstalled(k)
            && PlanAnswer(_settings, options with { ModelKey = k, Images = AIHost.LongHistory ? options.Images : null }, out _) is { } same)
            plan = same;
        var s = plan.Settings;
        var prefix = WithoutStoppedMark(last.Text).TrimEnd();
        var sources = last.Sources.Select(x => new SourceText(x.Number, x.Title, x.Url, x.Site, null, x.Snippet ?? "", x.Snippet)).ToList();
        var built = PromptBuilder.Build(question, sources, previous.Take(qi).ToList(), s, DateTimeOffset.Now, last.DocumentPaths.Count > 0, pictures: EarlierPicturesOf(previous.Take(qi).ToList(), options));
        var messages = (AIHost.LongHistory ? AttachImages(built.Messages, plan.Images) : built.Messages).Append(new ChatMessage("assistant", prefix)).ToList();
        LastPrompt = messages;

        var added = new StringBuilder();
        int pt = 0, at = 0;
        double? tps = null, firstToken = null;
        bool stopped = false;
        string? failure = null;
        await _answerGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var used = await EnsureStartedAsync(ct, plan.Model, holdingAnswerGate: true).ConfigureAwait(false);
            Emit(new AIModelUsed(used.Key, used.Name));
            SetStatus(AIState.Busy, "Thinking…");
            int prefixTokens = AIText.EstimateTokens(string.Join("\n", messages.Select(m => m.Content)));
            int maxTokens = Math.Max(64, Math.Min(MaxTokensFor(s.Length, _settings.MaxAnswerTokens, false), s.ContextSize - prefixTokens - 16));
            // Carrying on the text itself: no thinking first.
            var cs = new ChatSettings(maxTokens, s.Temperature) { EnableThinking = plan.Model.Info?.Thinking == ThinkingSupport.Optional ? false : null, Dry = plan.Model.Info?.Steady != true };
            await foreach (var chunk in _server.ChatAsync(messages, cs, ct).ConfigureAwait(false))
            {
                if (chunk.Error is not null) { failure = chunk.Error; break; }
                if (chunk.Text is { } t)
                {
                    firstToken ??= total.Elapsed.TotalSeconds;
                    added.Append(t);
                    Emit(new AIToken(t));
                }
                if (chunk.PromptTokens is int p0) pt = p0;
                if (chunk.AnswerTokens is int a0) at = a0;
                if (chunk.TokensPerSecond is double r) tps = r;
            }
        }
        catch (OperationCanceledException) { stopped = true; }
        catch (Exception ex) when (ex is HttpRequestException or IOException) { failure = StoppedMessage; }
        finally
        {
            _answerGate.Release();
            StatusAfterWork();
        }
        if (!options.Incognito && (added.Length > 0 || stopped || failure is not null))
        {
            var text = (prefix + added.ToString()).TrimEnd();
            bool cut = stopped || failure is not null;
            _store.UpdateMessageText(last.Id, cut ? text + StoppedMark : text);
            _store.UpdateExtras(last.Id, last.Extras with { Stopped = cut });
        }
        if (stopped) ct.ThrowIfCancellationRequested();
        if (failure is not null) { Emit(new AIFailed(failure)); return; }
        LastAnswerStats = new AnswerStats(0, 0, firstToken, total.Elapsed.TotalSeconds, pt, at, tps, false);
        Emit(new AIDone(pt, at, total.Elapsed.TotalSeconds, false));
    }

    // ---------------------------------------------------------------- plain generation

    /// <summary>A plain one-off generation (system + user), sharing the answer gate so it never overlaps an answer. Nothing saved.</summary>
    public async IAsyncEnumerable<string> GenerateAsync(string system, string user, int maxTokens, [EnumeratorCancellation] CancellationToken ct)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _life.Token);
        var token = linked.Token;
        PreemptBackgroundWork(); // 3.19: a background speed test never makes this wait
        await _answerGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var used = await EnsureStartedAsync(token, null, holdingAnswerGate: true).ConfigureAwait(false);
            SetStatus(AIState.Busy, "Writing…");
            var s = _settings;
            var support = used.Info?.Thinking ?? ThinkingSupport.None;
            int ctx = ContextFor(s, used.Info);
            int max = Math.Clamp(maxTokens, 1, ctx / 2);
            if (support == ThinkingSupport.Always) max = Math.Min(ctx / 2 + ctx / 4, max + Math.Max(1024, max * 2));
            var messages = new List<ChatMessage>();
            if (!string.IsNullOrWhiteSpace(system)) messages.Add(new ChatMessage("system", system));
            messages.Add(new ChatMessage("user", user));
            var cs = new ChatSettings(max, s.Temperature) { EnableThinking = support == ThinkingSupport.Optional ? false : null, Dry = used.Info?.Steady != true };
            await foreach (var c in _server.ChatAsync(messages, cs, token).ConfigureAwait(false))
            {
                if (c.Error is not null) throw new InvalidOperationException(c.Error);
                if (c.Text is { } t) yield return t;
            }
        }
        finally
        {
            _answerGate.Release();
            StatusAfterWork();
        }
    }

    // ---------------------------------------------------------------- benchmark

    /// <summary>~300 tokens of fixed text for the benchmark.</summary>
    public const string BenchmarkPrompt =
        "Read this passage and then continue the story for as long as you can.\n\n" +
        "The lighthouse at Corran Point had stood on its black rock for one hundred and forty years, and in all that time it had " +
        "never once gone dark. The keepers changed, the lamps changed, the glass was replaced after the great storm of the winter " +
        "the harbour froze, but the light itself went on turning every night, sweeping the water in long white arms. The last " +
        "keeper was a woman called Isla Mercer. She had come to the point as a girl to help her uncle carry oil up the spiral stairs, " +
        "and she had stayed when he grew too old to climb them. She kept a logbook in a tidy hand: the wind, the sea, the ships that " +
        "passed, the birds that struck the glass on foggy nights and the ones that lived. She mended the radio with wire from the " +
        "fence and baked bread on Sundays in the small stove that smoked when the wind came from the east. In the autumn of her " +
        "thirtieth year a letter arrived from the harbour board. The light would be automated in the spring; a machine would wind " +
        "itself and a cable would carry its power from the mainland. She was thanked for her service and offered a cottage in the " +
        "town. Isla read the letter twice, folded it into the logbook, and climbed the stairs to light the lamp as she always did. " +
        "That night a fog rolled in thicker than any she had seen, and out in the grey she heard a ship's horn, close and lost.";

    public Task<IReadOnlyList<BenchmarkResult>> BenchmarkAsync(CancellationToken ct) => BenchmarkCoreAsync(ct, background: false);

    /// <summary>
    /// <paramref name="background"/> (the automatic check): never waits for the answer gate (busy: cancelled, tried
    /// again later), and <paramref name="ct"/> is cancelled the moment a question comes in (<see cref="PreemptBackgroundWork"/>).
    /// </summary>
    async Task<IReadOnlyList<BenchmarkResult>> BenchmarkCoreAsync(CancellationToken ct, bool background)
    {
        var results = new List<BenchmarkResult>();
        if (!background) await _answerGate.WaitAsync(ct).ConfigureAwait(false);
        else if (!await _answerGate.WaitAsync(0, CancellationToken.None).ConfigureAwait(false)) throw new OperationCanceledException(ct);
        else if (ct.IsCancellationRequested) { _answerGate.Release(); ct.ThrowIfCancellationRequested(); }
        var before = _server.IsRunning ? _running : null;
        try
        {
            var s = _settings;
            var model = ChooseModel(s, null, false, _dataDir, File.Exists, out var error) ?? throw new InvalidOperationException(error);
            var modes = new List<bool> { AIHost.BundledRuntime is not null }; // the app's own runtime: only as it's always used
            if (AIHost.BundledRuntime is null && AIDownloads.RuntimeFor(true) is { } gpuRt && AIDownloads.RuntimeInstalled(_dataDir, gpuRt)) modes.Add(true);
            foreach (var gpu in modes)
            {
                ct.ThrowIfCancellationRequested();
                SetStatus(AIState.Busy, gpu ? "Timing the graphics chip…" : "Timing the processor…");
                try
                {
                    var opts = OptionsFor(s, model, gpu, runtimeGpu: gpu);
                    await _startGate.WaitAsync(ct).ConfigureAwait(false);
                    try
                    {
                        if (!(_server.IsRunning && _running == opts)) { _running = null; await StartServerAsync(opts, ct).ConfigureAwait(false); _running = opts; }
                    }
                    finally { _startGate.Release(); }
                    var msgs = new[] { new ChatMessage("user", BenchmarkPrompt) };
                    // A short warm-up (first-use costs), then the timed run without the prompt cache.
                    await foreach (var _ in _server.ChatAsync(msgs, new ChatSettings(4, 0) { Dry = false, CachePrompt = false, EnableThinking = model.Info?.Thinking == ThinkingSupport.Optional ? false : null }, ct).ConfigureAwait(false)) { }
                    double pps = 0, tps = 0;
                    string? err = null;
                    await foreach (var c in _server.ChatAsync(msgs, new ChatSettings(64, 0) { Dry = false, CachePrompt = false, EnableThinking = model.Info?.Thinking == ThinkingSupport.Optional ? false : null }, ct).ConfigureAwait(false))
                    {
                        if (c.Error is not null) err = c.Error;
                        if (c.PromptTokensPerSecond is double p) pps = p;
                        if (c.TokensPerSecond is double g) tps = g;
                    }
                    results.Add(new BenchmarkResult(gpu, pps, tps, err));
                }
                catch (Exception ex) when (ex is not OperationCanceledException && !ct.IsCancellationRequested)
                {
                    results.Add(new BenchmarkResult(gpu, 0, 0, FirstLine(ex.Message)));
                }
            }
            ct.ThrowIfCancellationRequested(); // stopped part-way: nothing is remembered (a cut-short run isn't a measurement)
            RememberBenchmark(model, results); // Processor = Automatic follows the latest measurement
        }
        finally
        {
            // Put back what ran before (or nothing).
            await _startGate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (before is null) { await _server.StopAsync().ConfigureAwait(false); _running = null; }
                else if (!(_server.IsRunning && _running == before)) { _running = null; await StartServerAsync(before, _life.Token).ConfigureAwait(false); _running = before; }
            }
            catch (Exception) { _running = null; }
            finally { _startGate.Release(); }
            _answerGate.Release();
            SetStatus(_server.IsRunning ? AIState.Ready : (IsInstalled ? AIState.Stopped : AIState.NotInstalled), _server.IsRunning ? "Ready" : "Model unloaded");
        }
        return results;
    }
}
