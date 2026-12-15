using System.Text;
using Arctolite.Core.Apps.AI;
using Arctolite.Services;
using Arctolite.UI.Apps.AI;
using Arctolite.UI.Apps.AI.Suite;

namespace Arctolite.UI;

/// <summary>
/// Arctolite Center's AI tile: questions go to the same engine as Arctolite AI and its quick-ask bar (short answers,
/// web search as set for the quick-ask bar), into one stored chat, "Arctolite Center", so follow-ups have context and
/// "Open in Arctolite AI" shows the whole conversation. Use from the UI thread.
/// </summary>
internal sealed class CenterAsk
{
    readonly string ConversationTitle;
    readonly string _stateName;
    string StatePath => Path.Combine(SuiteData.Default.AIDir, _stateName);

    /// <param name="title">The stored chat's title ("Arctolite Center"; the AI island keeps its own, "Ask AI island").</param>
    /// <param name="stateName">The file in Arctolite AI's folder that remembers which chat it is.</param>
    /// <param name="webSearch">
    /// Whether a question may search the web (read as it's asked). Null: as set for the quick-ask bar (Center's tile).
    /// When given and it says no, online tools are left out too (the AI island's globe).
    /// </param>
    public CenterAsk(string title = "Arctolite Center", string stateName = "center.json", Func<bool>? webSearch = null)
    {
        ConversationTitle = title;
        _stateName = stateName;
        _webSearch = webSearch;
    }

    readonly Func<bool>? _webSearch;

    sealed class State { public long Id { get; set; } }

    /// <summary>The turns shown in the tile this time (the stored chat keeps everything).</summary>
    public readonly List<(bool Mine, string Text)> Turns = new();
    public long Conversation { get; private set; }
    public bool Busy => _cts is not null;
    CancellationTokenSource? _cts;
    bool _startedEngine;
    /// <summary>Counts New taps, so a stopped answer that finishes later doesn't write into the fresh chat.</summary>
    int _chat;

    /// <summary>Raised (UI thread) while answering: status line (null = none) and the answer so far.</summary>
    public event Action<string?, string>? Progress;
    public event Action? Finished;

    public static bool Locked => QuickAskBar.AILocked;
    public const string LockedMessage = "Arctolite AI is locked. Tap “Open in AI” to unlock it.";

    public async Task AskAsync(string question)
    {
        question = question.Trim();
        if (question.Length == 0 || _cts is not null || !Arctolite.Core.Settings.AIGate.Enabled) return;
        Turns.Add((true, question));
        if (Locked)
        {
            // Never opens Arctolite AI by itself: "Open in AI" (which asks to unlock) is the user's choice.
            Turns.Add((false, LockedMessage));
            Progress?.Invoke(null, LockedMessage);
            Finished?.Invoke();
            return;
        }
        var engine = AIApp.Engine;
        var answer = new StringBuilder();
        Turns.Add((false, ""));
        int slot = Turns.Count - 1, chat = _chat;
        void Report(string? status)
        {
            if (chat != _chat || slot >= Turns.Count) return; // New was tapped meanwhile: this answer is gone from the card
            Turns[slot] = (false, answer.ToString());
            Progress?.Invoke(status, answer.ToString());
        }
        // A model already on disk (downloaded by the intro, or picked while the AI window was open) is used, never offered again.
        await AdoptInstalledModelAsync(engine);
        if (!engine.IsInstalled)
        {
            // The island offers the download right on its card (SetupNeeded); Center's tile still points to the app.
            Turns[slot] = (false, SetupNeeded is null ? "Arctolite AI needs its one-time setup first. Tap “Open in AI”." : SetupText);
            Progress?.Invoke(null, Turns[slot].Text);
            Finished?.Invoke();
            SetupNeeded?.Invoke(question);
            return;
        }
        var cts = _cts = new CancellationTokenSource();
        var ct = cts.Token;
        bool web = false;
        try { web = _webSearch is { } own ? own() : SuiteSettings.Load(SuiteData.Default).QuickAskWebSearch; } catch { }
        bool offlineTools = _webSearch is not null && !web;
        var created = new System.Collections.Concurrent.ConcurrentQueue<long>();
        (string Question, string Message, bool VcRuntime)? failedStart = null;
        void OnCreated(long id) => created.Enqueue(id);
        engine.ConversationCreated += OnCreated;
        try
        {
            if (engine.Status.State is not (AIState.Ready or AIState.Busy))
            {
                Report("Loading the model…");
                _startedEngine = true;
                await engine.StartAsync(ct);
            }
            if (Conversation <= 0) Conversation = await Task.Run(() => FindOrMake(engine), ct);
            Report(web ? "Searching the web…" : "Thinking…");
            var options = new AskOptions(web) { Length = AnswerLength.Short, OfflineToolsOnly = offlineTools };
            var last = DateTime.MinValue;
            await foreach (var ev in engine.AskAsync(Conversation, question, options, ct).WithCancellation(ct))
            {
                switch (ev)
                {
                    case AIStep step: Report(step.Stage == "search" ? $"Searching {step.Text}…" : step.Text); break;
                    case AIToolResult tool when tool.Output.Instant && tool.Output.Markdown is { } md: answer.Clear(); answer.Append(md); Report(null); break;
                    case AIToken token:
                        answer.Append(token.Text);
                        if ((DateTime.UtcNow - last).TotalMilliseconds > 80) { last = DateTime.UtcNow; Report(null); } // ~12 updates a second
                        break;
                    case AIFailed failed: if (answer.Length == 0) answer.Append(failed.Message); Report(null); break;
                }
            }
            Report(null);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { if (answer.Length == 0) answer.Append("Stopped."); Report(null); }
        catch (Exception ex) when (StartFailed is not null && answer.Length == 0 && (ex is LlamaStartException || engine.Status.State == AIState.Failed))
        {
            // Everything is downloaded but llama-server didn't start: say so (with Try again), never offer a download.
            Log.Warn("Center ask: the model didn't start: " + ex.Message);
            answer.Append(ex.Message);
            Report(null);
            failedStart = (question, ex.Message, LlamaStartup.NeedsVcRuntime(ex));
        }
        catch (Exception ex) { Log.Warn("Center ask: " + ex.Message); answer.Append(answer.Length > 0 ? "\n\n" : "").Append("That didn't work: " + ex.Message); Report(null); }
        finally
        {
            engine.ConversationCreated -= OnCreated;
            if (_cts == cts) _cts = null;
            cts.Dispose();
            if (Conversation == 0 && created.TryDequeue(out var id)) { Conversation = id; Remember(id); }
            Finished?.Invoke();
            if (failedStart is { } f) StartFailed?.Invoke(f.Question, f.Message, f.VcRuntime);
        }
    }

    /// <summary>
    /// Raised (UI thread) when everything is downloaded but the model couldn't be started: the question and the
    /// friendly reason. The handler offers Try again (it never offers a download); with the last argument true the
    /// engine needs Microsoft's Visual C++ runtime, so it offers Install it.
    /// </summary>
    public event Action<string, string, bool>? StartFailed;

    /// <summary>When the settings' model isn't downloaded but another one is, switches Arctolite AI to the downloaded one.</summary>
    static async Task AdoptInstalledModelAsync(IAIEngine engine)
    {
        try
        {
            var s = AIApp.Settings;
            string? key = await Task.Run(() => AISetup.AdoptInstalledModel(s.ModelKey,
                !string.IsNullOrWhiteSpace(s.CustomModelPath) && File.Exists(s.CustomModelPath),
                ModelCatalog.All.Select(m => m.Key), k => engine.IsModelInstalled(k)));
            if (key is null || string.Equals(key, s.ModelKey, StringComparison.OrdinalIgnoreCase)) return;
            Log.Note($"AI: {s.ModelKey} isn't downloaded; using the downloaded {key}");
            var next = AIApp.Clone(s);
            next.ModelKey = key;
            next.CustomModelPath = "";
            AIApp.SaveSettings(next);
            await engine.ApplySettingsAsync(AIApp.Settings);
        }
        catch (Exception ex) { Log.Warn("AI model check: " + ex.Message); }
    }

    public void Stop() => _cts?.Cancel();

    // ───────── first-run download from the card (the AI island) ─────────

    /// <summary>What the answer says while the download is offered (names only what's really missing).</summary>
    public static string SetupText => Needs.AnswerText;

    /// <summary>What is still missing (the llama.cpp runtime and/or the model), from what's on disk.</summary>
    public static AISetupNeeds Needs
    {
        get
        {
            try { return AIApp.Engine.SetupNeeds(); }
            catch (Exception ex)
            {
                Log.Warn("AI setup needs: " + ex.Message);
                return AISetupNeeds.For(ModelCatalog.Default.Name, ModelCatalog.Default.File.Size, false, false, 0);
            }
        }
    }

    /// <summary>
    /// Raised (UI thread) instead of answering when the model isn't downloaded yet, with the question that's waiting.
    /// With a handler the answer says so (no "Open in AI"); the handler downloads and then asks again.
    /// </summary>
    public event Action<string>? SetupNeeded;

    /// <summary>What the download gets: the model when it's missing ("Gemma 3 1B"), else "llama.cpp" (the model is already there).</summary>
    public static string SetupModelName => Needs.DownloadName;

    /// <summary>Bytes still to download (only what's missing: llama.cpp and/or the model).</summary>
    public static long SetupSize => Needs.MissingBytes;

    /// <summary>The download is a Gemma model whose terms haven't been accepted yet (show them with an Accept button).</summary>
    public static bool SetupNeedsTerms
    {
        get
        {
            try
            {
                var s = AIApp.Settings;
                if (!string.IsNullOrWhiteSpace(s.CustomModelPath) || AIApp.Prefs.GemmaTermsAccepted || !Needs.ModelMissing) return false;
                var m = ModelCatalog.Find(s.ModelKey) ?? ModelCatalog.Default;
                return m.License.Contains("Gemma", StringComparison.OrdinalIgnoreCase) || m.LicenseUrl == AIEngineFactory.GemmaTermsUrl;
            }
            catch { return true; }
        }
    }

    /// <summary>
    /// Downloads llama.cpp and the model (the same download as Arctolite AI's setup sheet), accepts Gemma's terms when
    /// <paramref name="acceptTerms"/>, and loads the model. Call from the UI thread; the engine works in the background.
    /// </summary>
    public async Task InstallAsync(bool acceptTerms, IProgress<DownloadProgress> progress, CancellationToken ct)
    {
        var engine = AIApp.Engine;
        if (engine.IsInstalled && engine.Status.State is not AIState.Failed) return;
        _startedEngine = true; // installed but failed to start: InstallAndStartAsync skips the downloads and tries the start again
        await engine.InstallAndStartAsync(progress, ct);
        if (acceptTerms && string.IsNullOrWhiteSpace(AIApp.Settings.CustomModelPath))
        {
            AIApp.Prefs.GemmaTermsAccepted = true;
            AIApp.SavePrefs();
        }
    }

    /// <summary>Takes back the last question and its answer (asked again once the model is there).</summary>
    public void ForgetLast()
    {
        if (_cts is not null) return;
        if (Turns.Count > 0 && !Turns[^1].Mine) Turns.RemoveAt(Turns.Count - 1);
        if (Turns.Count > 0 && Turns[^1].Mine) Turns.RemoveAt(Turns.Count - 1);
    }

    /// <summary>A fresh chat (the old one stays in Arctolite AI's history).</summary>
    public void NewChat()
    {
        _chat++;
        Stop();
        Turns.Clear();
        Conversation = -1; // -1: make a new one on the next question
    }

    IDisposable? _hold;
    DateTime _lastWarm;

    /// <summary>
    /// 3.18: the panel/island opened, or typing/speaking started: an unloaded model starts loading now so the load
    /// overlaps with the input, and it's held (never idle-unloaded) while the panel is open. Never throws, never
    /// downloads, nothing visible.
    /// </summary>
    public void Warm()
    {
        if (!Arctolite.Core.Settings.AIGate.Enabled || Locked) return;
        try
        {
            var engine = AIApp.Engine;
            if (!engine.IsInstalled) return;
            _startedEngine = true; // Release lets it go when the panel closes and nothing else uses it
            _hold ??= engine.HoldLoaded("island");
            var now = DateTime.UtcNow;
            if (now - _lastWarm < TimeSpan.FromSeconds(5)) return;
            _lastWarm = now;
            engine.Warm();
        }
        catch (Exception ex) { Log.Info("Center ask warm: " + ex.Message); }
    }

    /// <summary>The panel closed: stop answering, and let the engine go if Center started it and nothing else uses it.</summary>
    public void Release()
    {
        Stop();
        var hold = _hold;
        _hold = null;
        try { hold?.Dispose(); } catch (Exception ex) { Log.Info("Center ask hold: " + ex.Message); }
        if (!_startedEngine) return;
        _startedEngine = false;
        try { AIApp.ReleaseEngineIfUnused(); } catch (Exception ex) { Log.Info("Center ask release: " + ex.Message); }
    }

    public void OpenInAI(string? pendingQuestion)
    {
        Stop();
        if (Conversation > 0) AIApp.OpenConversation(Conversation);
        else AIApp.Open(string.IsNullOrWhiteSpace(pendingQuestion) ? null : "ask:" + pendingQuestion.Trim());
    }

    long FindOrMake(IAIEngine engine)
    {
        try
        {
            if (engine.Store is not AIStore store) return 0;
            if (Conversation != -1)
            {
                var saved = SuiteData.ReadJson<State>(StatePath)?.Id ?? 0;
                if (saved > 0 && store.ConversationExists(saved)) return saved;
            }
            var id = store.CreateConversation(ConversationTitle);
            Remember(id);
            return id;
        }
        catch (Exception ex) { Log.Info("Center chat: " + ex.Message); return 0; }
    }

    void Remember(long id)
    {
        try { SuiteFile.Write(StatePath, new State { Id = id }); } catch (Exception ex) { Log.Info("Center chat: " + ex.Message); }
    }
}

/// <summary>
/// Speaking a question in the AI island and Arctolite Center's AI tile: the shared speech recognition choice
/// (<see cref="SpeechRecognition"/>: Accurate by default, or Fast) when it's downloaded, its one-time download right there
/// (with progress), or Windows' speech recognition. Never opens Arctolite AI.
/// </summary>
internal static class AskSpeech
{
    /// <summary>The offline engine the shared setting picks on this PC (Windows when that's the choice or nothing else works).</summary>
    public static Arctolite.Core.Speech.SpeechEngine Engine => SpeechRecognition.Effective;

    /// <summary>This PC can listen offline with the chosen engine (so a download can be offered).</summary>
    public static bool OfflineSupported => Engine != Arctolite.Core.Speech.SpeechEngine.Windows;

    public static bool OfflineReady => OfflineSupported && SpeechRecognition.Ready(Engine);

    public static Arctolite.Core.Apps.Center.IslandSpeechPlan Plan(bool preferWindows, bool tapped) =>
        Arctolite.Core.Apps.Center.IslandLogic.SpeechPlan(Arctolite.Core.Settings.MicrophoneGate.Enabled, OfflineSupported, OfflineReady, preferWindows, tapped);

    public static string SizeText => Arctolite.Core.Apps.Center.IslandLogic.SizeText(SpeechRecognition.DownloadSize(Engine));

    /// <summary>"Parakeet 110M" / "Vosk": what the download is.</summary>
    public static string EngineName => Engine == Arctolite.Core.Speech.SpeechEngine.Accurate ? SpeechRecognition.Model.Name : "Vosk";

    /// <summary>Downloads (and checks) the offline engine; progress is reported as the card's status line.</summary>
    public static Task DownloadAsync(Action<string> status, CancellationToken ct)
    {
        var progress = new Progress<Arctolite.Core.Apps.AI.DownloadProgress>(p => status(Arctolite.Core.Apps.Center.IslandLogic.DownloadStatus(p.Done, p.Total)));
        status(Arctolite.Core.Apps.Center.IslandLogic.DownloadStatus(0, 0));
        return SpeechRecognition.EnsureAsync(Engine, progress, ct);
    }

    public static IDictation Make(Arctolite.Core.Apps.Center.IslandSpeechPlan plan) =>
        plan == Arctolite.Core.Apps.Center.IslandSpeechPlan.Offline ? SpeechRecognition.MakeDictation(Engine) : new WindowsDictation();
}
