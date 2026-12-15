using System.Diagnostics;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Arctolite.Core.Apps.AI;
using Arctolite.Services;
using Arctolite.UI.Apps.AI.Suite;

namespace Arctolite.UI.Apps.AI;

// Asking and the conversation: sending, streaming the engine's events into the turns, regenerate / another model /
// compare (versions), continue, private chats, branches, opening a stored conversation and scrolling.
internal sealed partial class AIWindow
{
    CancellationTokenSource? _askCts;
    ChatTurn? _dirty;
    /// <summary>A private chat: nothing saved, the earlier turns are sent from memory.</summary>
    bool _incognito;
    /// <summary>A branch: its earlier turns came from another chat, so they're sent from memory too.</summary>
    bool _seedHistory;
    string? _pendingBranchTitle;
    /// <summary>The answer the user just stopped: the send button offers Continue until something is typed.</summary>
    ChatTurn? _continueOffer;
    Border? _banner;
    bool _wideCompare;

    // ───────── asking ─────────

    /// <summary>Asks in this chat (follow-up chips, the sheets' "Try it"), or leaves it in the box while an answer streams.</summary>
    public void Ask(string question)
    {
        if (string.IsNullOrWhiteSpace(question)) return;
        if (StillAnswering()) { _input.Text = question; FocusComposer(); return; }
        Send(question);
    }

    /// <summary>
    /// After AIDone the engine may still be writing follow-up questions: a new question, Regenerate or Continue
    /// doesn't wait for them (they're dropped). True while an answer itself is still being written.
    /// </summary>
    bool StillAnswering()
    {
        if (_askCts is null) return false;
        if (_turns.Any(t => t.Streaming)) return true;
        _askCts.Cancel();
        _askCts = null;
        return false;
    }

    void Send(string text, bool? web = null)
    {
        if (StillAnswering()) return;
        var q = text.Trim();
        bool extras = _attachments.Count > 0 || _images.Count > 0 || _url is not null || _forcedTool is not null || _suiteImages is { Count: > 0 } || _suiteUrl is not null;
        if (q.Length == 0 && !extras) return;
        if (!_engine.IsInstalled)
        {
            _input.Text = q;
            _ = ShowSetup();
            return;
        }
        _speaker.Stop();
        _slashPanel.Visibility = Visibility.Collapsed;
        var docs = _attachments.ToList();
        _attachments.Clear();
        var choice = TakeChoice(q, out var question);
        question = question.Trim();
        if (question.Length == 0)
        {
            int pictures = choice.Images?.Count ?? _suiteImages?.Count ?? 0;
            question = pictures > 0 ? (pictures == 1 ? "What's in this picture?" : "What's in these pictures?")
                : choice.Url is not null || _suiteUrl is not null ? "Summarise this page."
                : docs.Count > 0 ? "Summarise " + (docs.Count == 1 ? "this document." : "these documents.")
                : choice.ForcedTool is { } tool ? ToolName(tool)
                : "";
            if (question.Length == 0) return;
        }
        _input.Text = "";
        _continueOffer = null;
        bool useWeb = web ?? _web;
        var imagePaths = choice.Images?.Select(i => i.Path).ToList() ?? new List<string>();
        var user = new ChatTurn { IsUser = true, Attachments = docs.Select(d => d.Name).ToList(), Asked = choice, WebSearch = useWeb, ImagePaths = imagePaths };
        user.Text.Append(question);
        var answer = new ChatTurn { Question = question, WebSearch = useWeb, Asked = choice, ImagePaths = imagePaths.ToList() };
        AddTurn(user);
        AddTurn(answer);
        RefreshLastActions();
        _stick = true;
        ScrollToEnd(animated: true);
        UpdatePlaceholder();
        _ = RunAsync(answer, docs.Select(d => d.Reading).ToList(), regenerate: false);
    }

    void Stop() => _askCts?.Cancel();

    public void Regenerate(ChatTurn turn) => Reask(turn, null, compare: false);

    /// <summary>
    /// Answers the last question again (the same model, another one, or another one side by side). The answer it
    /// replaces is kept as an earlier version (‹ 1/2 ›) in this window; history keeps the newest.
    /// </summary>
    void Reask(ChatTurn turn, string? modelKey, bool compare)
    {
        if (StillAnswering() || !IsLastAnswer(turn)) return;
        if (!_engine.IsInstalled) { _ = ShowSetup(); return; }
        _speaker.Stop();
        _continueOffer = null;
        bool hadAnswer = turn.Text.Length > 0 || turn.Tools.Count > 0;
        if (hadAnswer)
        {
            turn.Versions ??= new AnswerVersions<AnswerSnapshot>(turn.Snapshot());
            turn.Versions.ReplaceCurrent(turn.Snapshot());
            turn.CompareIndex = turn.Versions.Index;
        }
        turn.Comparing = compare && hadAnswer;
        turn.ClearAnswer();
        turn.Versions?.Add(turn.Snapshot());
        int i = _turns.IndexOf(turn);
        ReplaceView(turn);
        _stick = true;
        _ = RunAsync(turn, DocumentsFor(turn), regenerate: (_conversationId != 0 || _incognito) && i >= 0, modelKey: modelKey);
    }

    List<Task<AIDocument?>> DocumentsFor(ChatTurn turn)
    {
        if (turn.Documents is { } d) return d.Select(x => Task.FromResult<AIDocument?>(x)).ToList();
        // A reopened answer about documents: read them again (they may have moved or changed since).
        var present = turn.DocumentPaths.Where(File.Exists).ToList();
        var gone = turn.DocumentPaths.Count - present.Count;
        if (gone > 0) Toast(gone == turn.DocumentPaths.Count && gone == 1 ? $"{Path.GetFileName(turn.DocumentPaths[0])} isn't there any more, so it's answered without it." : $"{gone} of the files aren't there any more, so it's answered without them.");
        return present.Select(p => Task.Run(() => { try { return AIEngineFactory.Read(p); } catch { return null; } })).ToList();
    }

    /// <summary>Carries on a stopped or cut-off answer.</summary>
    public void Continue(ChatTurn turn)
    {
        if (StillAnswering() || !IsLastAnswer(turn) || !turn.CanContinue) return;
        if (!_engine.IsInstalled) { _ = ShowSetup(); return; }
        _speaker.Stop();
        _continueOffer = null;
        turn.Stopped = false;
        turn.CutOff = false;
        turn.Error = null;
        turn.Citations = null;
        _stick = true;
        _ = RunAsync(turn, DocumentsFor(turn), regenerate: false, cont: true);
    }

    public void SwitchVersion(ChatTurn turn, int delta)
    {
        if (turn.Streaming || turn.Versions is not { } v) return;
        StillAnswering(); // follow-ups still being written belong to the version being left: drop them
        v.ReplaceCurrent(turn.Snapshot());
        if (!v.Move(delta)) return;
        _speaker.Stop();
        turn.Restore(v.Current);
        ReplaceView(turn);
        RefreshLastActions();
    }

    public void EditQuestion(ChatTurn turn)
    {
        _input.Text = turn.Text.ToString();
        FocusComposer();
    }

    public bool IsLastQuestion(ChatTurn turn) => _turns.LastOrDefault(t => t.IsUser) == turn;

    /// <summary>Earlier turns, for private chats and branches (whose turns aren't all stored): up to the question being answered.</summary>
    List<AIMessage> HistoryFor(ChatTurn answer, bool cont)
    {
        int i = _turns.IndexOf(answer);
        int end = i < 0 ? _turns.Count : cont ? i + 1 : Math.Max(0, i - 1);
        var list = new List<AIMessage>();
        for (int k = 0; k < end && k < _turns.Count; k++)
        {
            var t = _turns[k];
            if (t.Text.Length == 0) continue;
            list.Add(new AIMessage(0, t.IsUser ? "user" : "assistant", t.Text.ToString(), t.IsUser ? Array.Empty<AISource>() : t.Sources, DateTimeOffset.Now)
            {
                WebSearch = t.WebSearch,
                Extras = t.IsUser ? MessageExtras.None : new MessageExtras { Stopped = t.Stopped, ModelKey = t.ModelKey },
            });
        }
        return list;
    }

    async Task RunAsync(ChatTurn turn, List<Task<AIDocument?>> reading, bool regenerate, bool cont = false, string? modelKey = null)
    {
        var cts = new CancellationTokenSource();
        _askCts = cts;
        var ct = cts.Token;
        var asked = System.Diagnostics.Stopwatch.StartNew(); // for "Tell me when an answer is ready"
        bool answered = false;
        turn.Streaming = true;
        turn.Step = cont ? "Continuing…" : reading.Count > 0 ? "Reading your files…" : turn.Asked.Url is not null ? "Reading the page…" : turn.WebSearch ? "Searching the web…" : "Thinking…";
        UpdateSendButton();
        Render(turn);
        _renderTimer.Start();
        var a = turn.Asked;
        try
        {
            List<AIDocument>? docs = turn.Documents;
            if (docs is null && reading.Count > 0)
            {
                docs = new();
                foreach (var r in reading)
                {
                    try { if (await r is { } d) docs.Add(d); } catch { /* reported when it was attached */ }
                }
                turn.Documents = docs;
            }
            // A reopened question with pictures: read them again for Regenerate.
            var images = a.Images;
            if (images is null && turn.ImagePaths.Count > 0)
            {
                var paths = turn.ImagePaths.ToList();
                images = await Task.Run(() => paths.Where(File.Exists).Select(p =>
                {
                    try { return ImagePrep.ToJpeg(File.ReadAllBytes(p)) is { } j ? new AIImage(p, j, "image/jpeg") : null; }
                    catch { return null; }
                }).OfType<AIImage>().ToList());
                if (images.Count == 0) images = null;
            }
            ct.ThrowIfCancellationRequested();
            if (_engine.Status.State is not (AIState.Ready or AIState.Busy))
            {
                turn.Step = "Loading the model…";
                Render(turn);
                await _engine.StartAsync(ct);
            }
            _awaitingConversation = _conversationId == 0 && !_incognito;
            var options = new AskOptions(turn.WebSearch, docs is { Count: > 0 } ? docs : null, regenerate)
            {
                Focus = a.Focus, Time = a.Time, Url = a.Url, ForcedTool = a.ForcedTool, UseLibrary = a.UseLibrary, Thinking = a.Thinking, Length = a.Length,
                ModelKey = modelKey ?? a.ModelKey, Images = images, Incognito = _incognito, Continue = cont,
                History = _incognito || _seedHistory ? HistoryFor(turn, cont) : null,
            };
            options = WithSuiteContext(options, regenerate || cont); // suite hook: a page or pictures waiting for this question
            // No model here can see: Windows' text recognition reads the pictures into documents the model can cite.
            if (options.Images is { Count: > 0 } toRead && !CanSeePictures(options.ModelKey))
            {
                turn.Step = toRead.Count == 1 ? "Reading the text in the picture…" : $"Reading the text in {toRead.Count} pictures…";
                Render(turn);
                var read = await ImageOcr.AsDocumentsAsync(toRead, ct);
                options = options with { Images = null, Documents = (options.Documents ?? Array.Empty<AIDocument>()).Concat(read).ToList() };
            }
            await foreach (var ev in _engine.AskAsync(_conversationId, turn.Question, options, ct).WithCancellation(ct))
            {
                switch (ev)
                {
                    case AIConversationStarted created:
                        AdoptConversation(created.ConversationId);
                        break;
                    case AIStep step:
                        turn.Step = StepText(turn, step);
                        Render(turn);
                        break;
                    case AISourcesFound found:
                        turn.Sources = found.Sources.ToList();
                        Render(turn);
                        break;
                    case AIToolResult tool:
                        if (tool.Output.ToolKey != QuickAddTool.HintKey) turn.Tools.Add(tool.Output); // the app tools for the model: no card
                        Render(turn);
                        break;
                    case AIImagesFound pics:
                        turn.Images = pics.Images.ToList();
                        Render(turn);
                        break;
                    case AIModelUsed used:
                        turn.ModelKey = used.ModelKey;
                        turn.ModelName = used.Name;
                        break;
                    case AIThinking thinking:
                        turn.ThinkingStarted ??= DateTime.Now;
                        if (turn.Step is not null) { turn.Step = null; Render(turn); }
                        turn.Thinking.Append(thinking.Text);
                        _dirty = turn;
                        break;
                    case AIToken token:
                        if (turn.ThinkingStarted is { } started && turn.ThinkingSeconds is null) turn.ThinkingSeconds = (DateTime.Now - started).TotalSeconds;
                        if (turn.Step is not null) { turn.Step = null; Render(turn); }
                        turn.Text.Append(token.Text);
                        _dirty = turn;
                        ReadAlongToken(turn, token.Text); // speech hook: read it aloud as it's written
                        break;
                    case AIFollowUps follow:
                        // Comes after AIDone (it's written once the answer is finished).
                        turn.FollowUps = follow.Questions.Where(q => !string.IsNullOrWhiteSpace(q)).Take(3).ToList();
                        turn.Versions?.ReplaceCurrent(turn.Snapshot());
                        Render(turn);
                        break;
                    case AIDone done:
                        if (!answered) { answered = true; NotifyAnswerReady(turn, asked.Elapsed.TotalSeconds); }
                        turn.Meta = Meta(done);
                        turn.CutOff = !done.FromCache && ChatRules.CanContinue(false, done.AnswerTokens, AIApp.Settings.MaxAnswerTokens, turn.Text.Length > 0);
                        // The answer is complete: show its actions now, even while follow-ups are still being written.
                        if (turn.Streaming)
                        {
                            turn.Streaming = false;
                            turn.Step = null;
                            _renderTimer.Stop();
                            FlushRender();
                            FinishAnswer(turn);
                            // Speech hook too: the last sentence is read and voice chat listens again now, not
                            // after the follow-ups (a separate request that can take seconds).
                            ReadAlongEnd(turn);
                        }
                        break;
                    case AIFailed failed:
                        turn.Error = failed.Message;
                        if (failed.NeedsVcRuntime)
                        {
                            var failedTurn = turn;
                            _ = Dispatcher.InvokeAsync(async () => { if (await OfferVcRuntime(failed.Message) && _turns.Contains(failedTurn)) Regenerate(failedTurn); });
                        }
                        break;
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            if (turn.Streaming)
            {
                turn.Meta = turn.Text.Length > 0 ? "Stopped" : null;
                turn.Stopped = turn.Text.Length > 0;
                if (turn.Text.Length == 0 && turn.Tools.Count == 0) turn.Error = "Stopped before answering.";
                // Not for an answer that's no longer on screen (New chat or another chat stopped it).
                if (turn.Stopped && _turns.Contains(turn)) _continueOffer = turn;
            }
        }
        catch (Exception ex)
        {
            Log.Warn("AI ask: " + ex);
            turn.Error = ex.Message;
        }
        finally
        {
            bool wasStreaming = turn.Streaming;
            turn.Streaming = false;
            turn.Step = null;
            // A newer question may already be running (follow-ups were dropped for it): leave its state alone.
            bool current = _askCts == cts || _askCts is null;
            if (_askCts == cts) _askCts = null;
            cts.Dispose();
            if (current)
            {
                _dirty = null;
                _renderTimer.Stop();
            }
            ReadAlongEnd(turn); // speech hook: the rest is read, voice chat listens again
            if (wasStreaming) FinishAnswer(turn);
            else { turn.Versions?.ReplaceCurrent(turn.Snapshot()); Render(turn); }
            RefreshLastActions();
            UpdateSendButton();
            RefreshHistory();
            if (_stick) ScrollToEnd(false);
        }
    }

    /// <summary>The answer is written: check its citations, keep the version, show its actions.</summary>
    void FinishAnswer(ChatTurn turn)
    {
        if (turn.ThinkingStarted is { } st && turn.ThinkingSeconds is null) turn.ThinkingSeconds = (DateTime.Now - st).TotalSeconds;
        turn.Citations = turn.Sources.Count > 0 && turn.Text.Length > 0 && !turn.InstantOnly ? AIText.CitationProblems(turn.Text.ToString(), turn.Sources.Count) : null;
        turn.Versions?.ReplaceCurrent(turn.Snapshot());
        Render(turn);
        RefreshLastActions();
        UpdateSendButton();
    }

    static string StepText(ChatTurn turn, AIStep step)
    {
        switch (step.Stage)
        {
            case "search":
                turn.SearchSteps++;
                var who = string.IsNullOrWhiteSpace(step.Text) ? "the web" : step.Text;
                if (who.Contains(' ') && who.EndsWith('…')) return who; // already a sentence
                return turn.SearchSteps == 1 ? $"Searching {who}…" : $"Falling back to {who}…";
            case "read": return string.IsNullOrWhiteSpace(step.Text) ? "Reading pages…" : step.Text;
            case "rank": return string.IsNullOrWhiteSpace(step.Text) ? "Picking the best passages…" : step.Text;
            case "cache": return string.IsNullOrWhiteSpace(step.Text) ? "Using saved results…" : step.Text;
            case "think": return string.IsNullOrWhiteSpace(step.Text) ? "Thinking…" : step.Text;
            case "tool": return string.IsNullOrWhiteSpace(step.Text) ? "Using a tool…" : step.Text;
            default: return string.IsNullOrWhiteSpace(step.Text) ? "Working…" : step.Text;
        }
    }

    static string Meta(AIDone d)
    {
        var parts = new List<string> { d.Seconds < 10 ? $"{d.Seconds:0.0} s" : $"{d.Seconds:0} s" };
        if (d.AnswerTokens > 0 && d.Seconds > 0.2 && !d.FromCache) parts.Add($"{d.AnswerTokens / d.Seconds:0} tokens/s");
        if (d.FromCache) parts.Add("saved search");
        return string.Join(" · ", parts);
    }

    void FlushRender()
    {
        if (_dirty is { } t) { _dirty = null; Render(t); }
    }

    void Render(ChatTurn turn)
    {
        if (turn.View is AnswerView v) v.Update();
        if (_stick) ScrollToEnd(false);
    }

    void AddTurn(ChatTurn t)
    {
        _turns.Add(t);
        _chat.Children.Add(BuildTurnElement(t));
        _empty.Visibility = Visibility.Collapsed;
    }

    /// <summary>The element for a turn: its bubble or answer, or for a comparison the earlier version beside it.</summary>
    FrameworkElement BuildTurnElement(ChatTurn t)
    {
        t.Host = null;
        if (t.IsUser) return t.View = new UserBubble(t, this);
        if (t.Comparing && _wideCompare && t.Versions is { } v && t.CompareIndex >= 0 && t.CompareIndex < v.Count && t.CompareIndex != v.Index)
        {
            var grid = new Grid { Margin = new Thickness(0, 4, 0, 0) };
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            t.Host = grid;
            var other = t.CopyOf(v[t.CompareIndex]);
            var left = new StackPanel();
            left.Children.Add(CompareLabel(t.CompareIndex, v.Count, other.ModelName));
            var leftView = new AnswerView(other, this);
            other.View = leftView;
            left.Children.Add(leftView);
            var right = new StackPanel();
            right.Children.Add(CompareLabel(v.Index, v.Count, t.ModelName ?? (t.Streaming ? "answering…" : null)));
            var view = new AnswerView(t, this);
            t.View = view;
            right.Children.Add(view);
            grid.Children.Add(left);
            var line = new Border { Width = 1, Background = P.Line, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 8) };
            Grid.SetColumn(line, 1);
            grid.Children.Add(line);
            Grid.SetColumn(right, 2);
            grid.Children.Add(right);
            AutomationProperties.SetName(grid, "Two answers side by side");
            return grid;
        }
        return t.View = new AnswerView(t, this);
    }

    FrameworkElement CompareLabel(int index, int count, string? model)
    {
        var t = Ui.Text($"Version {index + 1} of {count}" + (string.IsNullOrEmpty(model) ? "" : " · " + model), 12.5, P.SubText, FontWeights.SemiBold);
        t.Margin = new Thickness(0, 8, 0, 0);
        return t;
    }

    void ReplaceView(ChatTurn turn)
    {
        var old = turn.Host ?? turn.View;
        var el = BuildTurnElement(turn);
        int at = old is null ? -1 : _chat.Children.IndexOf(old);
        if (at >= 0) { _chat.Children.RemoveAt(at); _chat.Children.Insert(at, el); }
        else _chat.Children.Add(el);
        UpdateChatWidth();
    }

    /// <summary>Comparisons get the window's width; everything else stays at reading width.</summary>
    void UpdateChatWidth() => _chat.MaxWidth = _turns.Any(t => t.Host is not null) ? 1500 : 820;

    /// <summary>On resize: side by side only when there's room for two columns.</summary>
    void UpdateCompareLayout()
    {
        bool wide = _main.ActualWidth >= 1000;
        if (wide == _wideCompare) return;
        _wideCompare = wide;
        if (_turns.Any(t => t.Comparing)) RenderChat();
    }

    /// <summary>Regenerate, Continue and follow-ups show on the last answer only.</summary>
    void RefreshLastActions()
    {
        foreach (var t in _turns) if (!t.IsUser && !t.Streaming) (t.View as AnswerView)?.RefreshActions();
    }

    /// <summary>Rebuilds every message view from the turns (after a look change or loading a conversation).</summary>
    void RenderChat()
    {
        _chat.Children.Clear();
        if (_banner is not null) _chat.Children.Add(_banner);
        foreach (var t in _turns) _chat.Children.Add(BuildTurnElement(t));
        UpdateChatWidth();
        _empty.Visibility = _turns.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    void NewChat()
    {
        Stop();
        _speaker.Stop();
        ForgetPrivatePictures(_turns);
        _conversationId = 0;
        _awaitingConversation = false;
        _conversationTitle = "";
        _turns.Clear();
        _incognito = false;
        _seedHistory = false;
        _pendingBranchTitle = null;
        _continueOffer = null;
        _banner = null;
        ClearSuiteContext();
        RenderChat();
        SetSubtitle(null);
        _web = AIApp.Settings.WebSearchByDefault;
        UpdateWebButton();
        ResetComposerChoices();
        UpdatePrivateLook();
        RenderHistory();
        if (_drawerOpen) ShowDrawer(false);
        FocusComposer();
    }

    // ───────── private chats and branches ─────────

    /// <summary>A private chat (Ctrl+Shift+N): nothing is saved and it never shows in the history.</summary>
    void StartPrivateChat()
    {
        NewChat();
        _incognito = true;
        SetBanner(MakeBanner("", "Private chat", "Nothing is saved: not the questions, the answers or your files, and it won't appear in your chats. It's gone when you start a new chat.", "End", NewChat));
        SetSubtitle("Private chat");
        UpdatePrivateLook();
        UpdatePlaceholder();
        Toast("Private chat: nothing is saved");
    }

    void TogglePrivate()
    {
        if (_incognito) NewChat();
        else StartPrivateChat();
    }

    /// <summary>
    /// A private chat ending: its pasted pictures and screenshots (temporary copies in %TEMP%, never saved anywhere else)
    /// are deleted now rather than lingering until the next clean-up.
    /// </summary>
    void ForgetPrivatePictures(IEnumerable<ChatTurn> turns)
    {
        if (!_incognito) return;
        ImagePrep.DeleteTemp(turns.SelectMany(t => t.ImagePaths).Concat(_images.Select(i => i.Path)).ToList());
    }

    void UpdatePrivateLook()
    {
        _composer.BorderBrush = _incognito ? P.AccentText : P.Line;
        _composer.BorderThickness = new Thickness(_incognito ? 1.5 : 1);
        if (_privateButton is { } b)
        {
            b.SetAccent(_incognito);
            if (!_incognito) { b.SetRest(Brushes.Transparent); b.SetForeground(P.Text); }
            AutomationProperties.SetItemStatus(b, _incognito ? "On" : "Off");
            b.ToolTip = _incognito ? "End the private chat" : "Private chat (Ctrl+Shift+N)";
        }
    }

    /// <summary>"Edit" on an earlier question: a new chat with the turns before it, the question in the box to change; the original stays.</summary>
    public void BranchFrom(ChatTurn question)
    {
        if (StillAnswering()) { Toast("Finish or stop the current answer first."); return; }
        int i = _turns.IndexOf(question);
        if (i < 0) return;
        _speaker.Stop();
        var keep = _turns.Take(i).ToList();
        ForgetPrivatePictures(_turns.Skip(i)); // a private chat's later turns are gone for good
        var title = ChatRules.BranchTitle(_conversationTitle, question.Text.ToString());
        var from = string.IsNullOrWhiteSpace(_conversationTitle) ? "this chat" : "“" + _conversationTitle + "”";
        bool wasPrivate = _incognito;
        _conversationId = 0;
        _awaitingConversation = false;
        _conversationTitle = wasPrivate ? "" : title;
        _turns.Clear();
        foreach (var t in keep) { t.Comparing = false; t.Host = null; }
        _turns.AddRange(keep);
        _seedHistory = true;
        _pendingBranchTitle = wasPrivate ? null : title;
        _continueOffer = null;
        // The question comes back into the box as it was asked.
        _web = question.WebSearch;
        _focus = question.Asked.Focus;
        _time = question.Asked.Time;
        _length = question.Asked.Length;
        _thinking = question.Asked.Thinking;
        _useLibrary = question.Asked.UseLibrary;
        _forcedTool = question.Asked.ForcedTool;
        _url = question.Asked.Url;
        _images.Clear();
        UpdateWebButton();
        RenderChips();
        RenderAttachments();
        _banner = MakeBanner("", "New branch", $"Started from {from} before this question. Change it and send: {(wasPrivate ? "this stays private." : "the original chat stays as it was.")}", null, null);
        RenderChat();
        SetSubtitle(wasPrivate ? "Private chat" : title);
        RenderHistory();
        _input.Text = question.Text.ToString();
        UpdatePlaceholder();
        _stick = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => ScrollToEnd(false));
        FocusComposer();
    }

    Border MakeBanner(string glyph, string title, string text, string? action, Action? act)
    {
        var row = new DockPanel();
        if (action is not null && act is not null)
        {
            var b = new GlassButton(null, action) { MinHeight = 44, Margin = new Thickness(12, 0, 0, 0) };
            b.SetForeground(P.Text);
            b.Click += act;
            DockPanel.SetDock(b, Dock.Right);
            row.Children.Add(b);
        }
        else
        {
            var x = ChatUi.SmallAction(P, Glyph.Close, "Hide this note", () => SetBanner(null));
            DockPanel.SetDock(x, Dock.Right);
            row.Children.Add(x);
        }
        var icon = Ui.Icon(glyph, 20, P.AccentText);
        icon.VerticalAlignment = VerticalAlignment.Top;
        icon.Margin = new Thickness(0, 2, 14, 0);
        DockPanel.SetDock(icon, Dock.Left);
        row.Children.Add(icon);
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(Ui.Text(title, 15, P.Text, FontWeights.SemiBold));
        var t = Ui.Text(text, 13.5, P.SubText, wrap: true);
        t.Margin = new Thickness(0, 3, 0, 0);
        words.Children.Add(t);
        row.Children.Add(words);
        var banner = new Border
        {
            Child = row, Background = Theme.AccentSoft, BorderBrush = P.AccentText, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(18),
            Padding = new Thickness(16, 12, 10, 12), Margin = new Thickness(0, 8, 0, 8),
        };
        AutomationProperties.SetName(banner, title + ". " + text);
        AutomationProperties.SetLiveSetting(banner, AutomationLiveSetting.Polite);
        return banner;
    }

    void SetBanner(Border? banner)
    {
        if (_banner is not null) _chat.Children.Remove(_banner);
        _banner = banner;
        if (banner is not null) _chat.Children.Insert(0, banner);
    }

    /// <summary>
    /// The conversation this window's question created (from its own answer stream, so a chat started at the same
    /// moment by the quick-ask bar or another caller is never taken by mistake).
    /// </summary>
    void AdoptConversation(long id)
    {
        if (!_awaitingConversation || _incognito) return;
        _awaitingConversation = false;
        _conversationId = id;
        if (_pendingBranchTitle is { } title)
        {
            _pendingBranchTitle = null;
            _conversationTitle = title;
            SetSubtitle(title);
            var store = _engine.Store;
            _ = Task.Run(() => { try { store.Rename(id, title); } catch (Exception ex) { Log.Warn("Branch title: " + ex.Message); } })
                .ContinueWith(_ => Dispatcher.BeginInvoke(RefreshHistory), TaskScheduler.Default);
        }
        RefreshHistory();
    }

    async Task LoadConversation(AIConversation c)
    {
        if (c.Id == _conversationId && _turns.Count > 0) { if (_drawerOpen) ShowDrawer(false); return; }
        Stop();
        _speaker.Stop();
        IReadOnlyList<AIMessage> messages;
        try
        {
            var store = _engine.Store;
            messages = await Task.Run(() => store.Messages(c.Id));
        }
        catch (Exception ex) { Toast("Couldn't open that chat: " + ex.Message); return; }
        ForgetPrivatePictures(_turns);
        _conversationId = c.Id;
        _awaitingConversation = false;
        _conversationTitle = c.Title;
        _incognito = false;
        _seedHistory = false;
        _pendingBranchTitle = null;
        _continueOffer = null;
        _banner = null;
        _turns.Clear();
        ChatTurn? lastUser = null;
        foreach (var m in messages)
        {
            bool user = m.Role == "user";
            var x = m.Extras ?? MessageExtras.None;
            var docPaths = (m.DocumentPaths.Count > 0 ? m.DocumentPaths : m.Sources.Select(s => LocalPath(s.Url)).OfType<string>()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var t = new ChatTurn
            {
                IsUser = user, Sources = m.Sources.ToList(),
                WebSearch = m.WebSearch || m.Sources.Any(s => IsWebUrl(s.Url)),
            };
            t.Text.Append(m.Text);
            if (user)
            {
                t.Asked = new AskChoice { Focus = x.Focus, Time = x.Time, Url = x.Url, ForcedTool = x.ForcedTool, UseLibrary = x.UseLibrary, Thinking = x.AskedThinking };
                t.ImagePaths = x.ImagePaths?.ToList() ?? new();
                t.Attachments = m.DocumentPaths.Select(Path.GetFileName).OfType<string>().ToList();
                t.DocumentPaths = docPaths;
                lastUser = t;
            }
            else
            {
                t.Question = lastUser?.Text.ToString() ?? "";
                t.Asked = lastUser?.Asked ?? new AskChoice();
                if (lastUser is not null) t.WebSearch = lastUser.WebSearch || t.WebSearch;
                t.ImagePaths = lastUser?.ImagePaths.ToList() ?? new();
                t.DocumentPaths = lastUser is { DocumentPaths.Count: > 0 } ? lastUser.DocumentPaths.ToList() : docPaths;
                if (x.Thinking is { Length: > 0 } th) t.Thinking.Append(th);
                t.ModelKey = x.ModelKey;
                t.ModelName = x.ModelName;
                t.Tools = x.Tools?.ToList() ?? new();
                t.Images = x.Images?.ToList() ?? new();
                t.FollowUps = x.FollowUps?.ToList() ?? new();
                t.Stopped = x.Stopped;
                if (t.Sources.Count > 0 && t.Text.Length > 0 && !t.InstantOnly) t.Citations = AIText.CitationProblems(m.Text, t.Sources.Count);
            }
            _turns.Add(t);
        }
        ResetComposerChoices();
        RenderChat();
        SetSubtitle(c.Title);
        UpdatePrivateLook();
        RenderHistory();
        if (_drawerOpen) ShowDrawer(false);
        _stick = true;
        await Dispatcher.InvokeAsync(() => ScrollToEnd(false), DispatcherPriority.Loaded);
    }

    // ───────── the answer's menu ─────────

    public void ShowAnswerMenu(ChatTurn turn, FrameworkElement anchor)
    {
        var items = new List<MenuItemSpec>();
        bool last = IsLastAnswer(turn) && !_turns.Any(t => t.Streaming);
        var current = turn.ModelKey ?? _engine.CurrentModel?.Key;
        var others = InstalledModels().Where(m => !string.Equals(m.Key, current, StringComparison.OrdinalIgnoreCase)).ToList();
        if (last && !turn.InstantOnly)
        {
            string? none = others.Count == 0 ? "Download another model first" : null;
            items.Add(new MenuItemSpec("", "Answer with another model…", () => PickModelThen(anchor, "Answer again with", m => Reask(turn, m.Key, compare: false)), Enabled: others.Count > 0, Hint: none));
            items.Add(new MenuItemSpec("", "Compare with another model…", () => PickModelThen(anchor, "Compare with", m => Reask(turn, m.Key, compare: true)), Enabled: others.Count > 0, Hint: none ?? (_wideCompare ? "Side by side" : "Side by side on a wider window")));
        }
        if (turn.Comparing) items.Add(new MenuItemSpec(Glyph.Close, "Stop comparing", () => { turn.Comparing = false; ReplaceView(turn); RefreshLastActions(); }));
        if (turn.Sources.Count > 0) items.Add(new MenuItemSpec("", "Copy with sources", () => Copy(AnswerWithSources(turn), "Copied with sources")));
        items.Add(new MenuItemSpec("", "Export as Markdown", () => Copy(AnswerMarkdown(turn), "Answer copied as Markdown"), Hint: "Copies it, ready to paste"));
        if (SuiteLink.Available && turn.Text.Length > 0)
        {
            var text = CitationTidy.DropUnknown(turn.Text.ToString(), turn.Sources.Count);
            var q = turn.Question;
            var sources = turn.Sources.ToList();
            items.Add(new MenuItemSpec("-", "-", null));
            items.Add(new MenuItemSpec("", "Save to Notes", () => RunAction(SuiteActions.SaveAnswerToNotes(q, text, sources))));
            items.Add(new MenuItemSpec("", "Make a reminder", () => RunAction(SuiteActions.ReminderFromAnswer(q, text))));
            items.Add(new MenuItemSpec("", "Add to calendar", () => RunAction(SuiteActions.EventFromAnswer(q, text))));
            items.Add(new MenuItemSpec("\uE715", "Draft an e-mail", () => RunAction(AppRequests.Mail(new MailPayload(null, q.Length > 80 ? q[..80] : q, SuiteRequests.Plain(text))))));
        }
        ShowMenu(items, anchor, null);
    }

    void PickModelThen(FrameworkElement anchor, string title, Action<AIModelInfo> act)
    {
        // After the first menu has closed.
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            var current = _engine.CurrentModel?.Key;
            var items = InstalledModels().Select(m => new MenuItemSpec(m.Key == current ? Glyph.Check : "", m.Name, () => act(m), Hint: m.Key == current ? "The chosen model" : m.Vision ? "Can see pictures" : null)).ToList();
            items.Add(new MenuItemSpec("-", "-", null));
            items.Add(new MenuItemSpec(Glyph.Download, "Get more models…", () => _ = ShowModels()));
            ShowMenu(items, anchor, title);
        });
    }

    static string AnswerWithSources(ChatTurn t)
    {
        var sb = new StringBuilder(Md.Plain(CitationTidy.DropUnknown(t.Text.ToString(), t.Sources.Count), keepCitations: true));
        sb.Append("\n\nSources:\n");
        foreach (var s in t.Sources) sb.Append('[').Append(s.Number).Append("] ").Append(s.Title).Append(" — ").Append(s.Url).Append('\n');
        return sb.ToString().TrimEnd();
    }

    /// <summary>The answer as Markdown: the question as a heading, the answer, then its sources as numbered links.</summary>
    static string AnswerMarkdown(ChatTurn t)
    {
        var sb = new StringBuilder();
        if (t.Question.Length > 0) sb.Append("## ").Append(t.Question.Replace("\n", " ").Trim()).Append("\n\n");
        var body = t.InstantOnly && t.Tools.FirstOrDefault(x => x.Instant) is { } i ? i.Markdown ?? i.Text : CitationTidy.DropUnknown(t.Text.ToString(), t.Sources.Count);
        sb.Append(AIText.StripPageMarkers(body).Trim()).Append('\n');
        if (t.Sources.Count > 0)
        {
            sb.Append("\n**Sources**\n\n");
            foreach (var s in t.Sources) sb.Append(s.Number).Append(". [").Append(s.Title.Replace("[", "(").Replace("]", ")")).Append("](").Append(s.Url.Replace(" ", "%20")).Append(")\n");
        }
        if (t.ModelName is { Length: > 0 } m) sb.Append("\n_").Append(m).Append(", Arctolite AI_\n");
        return sb.ToString().TrimEnd() + "\n";
    }

    // ───────── suite actions, pictures ─────────

    /// <summary>A model that can look at pictures is downloaded (with its vision part): the chosen one, or any vision model the engine can switch to.</summary>
    bool CanSeePictures(string? modelKey)
    {
        try
        {
            var m = modelKey is { } k ? ModelCatalog.Find(k) : _engine.CurrentModel;
            if (m is { Vision: true } && _engine.IsModelInstalled(m.Key, withVision: true)) return true;
            return ModelCatalog.All.Any(x => x.Vision && _engine.IsModelInstalled(x.Key, withVision: true));
        }
        catch (Exception) { return true; } // the engine says what's wrong
    }

    /// <summary>Describe → confirm → do → a toast with "Show". Nothing changes without Confirm.</summary>
    public async void RunAction(ToolAction action)
    {
        try
        {
            if (Sheets.IsOpen) return;
            if (!SuiteActions.CanExecute(action)) { Toast("Arctolite AI can't do that yet."); return; }
            var text = await SuiteActions.DescribeAsync(action);
            if (!await Sheets.Confirm(action.Label, text, "Confirm")) return;
            var r = await SuiteActions.ExecuteAsync(action);
            if (r.Ok && r.App is not null) Toast(r.Message, "Show", () => SuiteActions.Show(r));
            else Toast(r.Message);
        }
        catch (Exception ex)
        {
            Log.Warn("Suite action: " + ex);
            Toast("That couldn't be done: " + ex.Message);
        }
    }

    public bool LoadWebImages => !AIApp.Settings.Offline;

    public string ToolName(string key)
    {
        try { return _engine.Tools.FirstOrDefault(t => string.Equals(t.Key, key, StringComparison.OrdinalIgnoreCase))?.Name ?? key; }
        catch { return key; }
    }

    public void OpenImage(ImageHit hit) => _ = ShowImage(hit);

    /// <summary>A search picture, large, with "Open page".</summary>
    async Task ShowImage(ImageHit hit)
    {
        if (Sheets.IsOpen) return;
        var host = SourceBadge.Host(hit.PageUrl);
        await Sheets.Show<bool?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header(string.IsNullOrWhiteSpace(hit.Title) ? host : hit.Title, host));
            double h = Math.Max(200, Math.Min(560, ActualHeight - 280));
            var frame = new Border { Height = h, CornerRadius = new CornerRadius(16), Background = Theme.GlassFill, ClipToBounds = true, Margin = new Thickness(0, 4, 0, 0) };
            var loading = Ui.Text(LoadWebImages ? "Loading…" : "Pictures aren't loaded while offline.", 14, Theme.SubText);
            loading.HorizontalAlignment = HorizontalAlignment.Center;
            frame.Child = loading;
            s.Children.Add(frame);
            if (!string.IsNullOrWhiteSpace(hit.Credit))
            {
                var credit = Ui.Text(hit.Credit, 11.5, Theme.SubText);
                credit.TextWrapping = TextWrapping.Wrap;
                credit.Margin = new Thickness(4, 6, 4, 0);
                s.Children.Add(credit);
            }
            if (LoadWebImages) _ = LoadLarge();
            async Task LoadLarge()
            {
                var bmp = await WebImages.LoadAsync(hit.ImageUrl, 1600) ?? await WebImages.LoadAsync(hit.ThumbnailUrl, 600);
                if (bmp is null) { loading.Text = "The picture couldn't be loaded."; return; }
                var img = new Image { Source = bmp, Stretch = Stretch.Uniform };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                AutomationProperties.SetName(img, string.IsNullOrWhiteSpace(hit.Title) ? "Picture" : hit.Title);
                frame.Child = img;
                // Pinch (or Ctrl+wheel) to zoom, drag to look around, double-tap to zoom in or back out.
                PinchZoom.Attach(frame, img);
                frame.ToolTip = "Pinch, double-tap or Ctrl+wheel to zoom";
                Anim.FadeIn(img, 160);
            }
            var close = new GlassButton(null, "Close");
            close.Click += () => done(null);
            var open = new GlassButton(Glyph.Globe, "Open page", accent: true);
            open.Click += () => { done(true); OpenLink(hit.PageUrl); };
            open.IsEnabled = IsWebUrl(hit.PageUrl);
            s.Children.Add(SheetHost.Buttons(close, open));
            return s;
        }, 820);
    }

    /// <summary>An attached picture: Arctolite Photos (or the usual app).</summary>
    public void OpenPicture(string path)
    {
        if (!File.Exists(path)) { Toast("That picture isn't there any more."); return; }
        try
        {
            if (SuiteLink.Available) SuiteLink.OpenApp("photos", path);
            else Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex) { Log.Warn("Open picture: " + ex.Message); Toast("Couldn't open it: " + ex.Message); }
    }

    public void SavePng(byte[] png, string name)
    {
        var safe = string.Concat((name.Length > 0 ? name : "Picture").Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch)).Trim();
        var dlg = new Arctolite.UI.ArctolitePicker.SaveFileDialog { Title = "Save picture", FileName = (safe.Length > 60 ? safe[..60] : safe) + ".png", Filter = "PNG picture|*.png", DefaultExt = ".png" };
        if (dlg.ShowDialog(this) != true) return;
        try { File.WriteAllBytes(dlg.FileName, png); Toast("Saved " + Path.GetFileName(dlg.FileName)); }
        catch (Exception ex) { Toast("Couldn't save it: " + ex.Message); }
    }

    public void CopyPng(byte[] png)
    {
        try
        {
            if (ChatUi.FromBytes(png) is not { } bmp) return;
            Clipboard.SetImage(bmp);
            Toast("Picture copied");
        }
        catch (Exception ex) { Log.Warn("Copy picture: " + ex.Message); Toast("Couldn't copy: the clipboard is busy."); }
    }

    // ───────── scrolling ─────────

    void OnChatScroll(object sender, ScrollChangedEventArgs e)
    {
        // Only the reader's own scrolling changes "stick to the bottom"; new content growing the list doesn't.
        if (e.ExtentHeightChange == 0 && e.ViewportHeightChange == 0)
        {
            if (_scrollTick is null) _stick = e.VerticalOffset >= _chatScroll.ScrollableHeight - 32;
        }
        else if (_stick && e.ExtentHeightChange > 0) ScrollToEnd(animated: e.ExtentHeightChange > 80);
        bool showJump = !_stick && _chatScroll.ScrollableHeight - e.VerticalOffset > 200 && _turns.Count > 0;
        var want = showJump ? Visibility.Visible : Visibility.Collapsed;
        if (_jump.Visibility != want)
        {
            _jump.Visibility = want;
            if (showJump) Anim.FadeIn(_jump, 160);
        }
    }

    EventHandler? _scrollTick;

    /// <summary>To the bottom; eased (~260 ms) for big jumps like a card or picture strip arriving, so it never lurches.</summary>
    void ScrollToEnd(bool animated)
    {
        if (!animated || Anim.Reduced || !Anim.Enabled)
        {
            if (_scrollTick is null) _chatScroll.ScrollToEnd();
            return;
        }
        double from = _chatScroll.VerticalOffset;
        if (_chatScroll.ScrollableHeight - from < 4) return;
        if (_scrollTick is not null) CompositionTarget.Rendering -= _scrollTick;
        var sw = Stopwatch.StartNew();
        EventHandler? tick = null;
        tick = (_, _) =>
        {
            double t = Math.Min(1, sw.Elapsed.TotalMilliseconds / 260);
            double eased = 1 - Math.Pow(1 - t, 3);
            _chatScroll.ScrollToVerticalOffset(from + (_chatScroll.ScrollableHeight - from) * eased);
            if (t >= 1) { CompositionTarget.Rendering -= tick; if (_scrollTick == tick) _scrollTick = null; }
        };
        _scrollTick = tick;
        CompositionTarget.Rendering += tick;
    }
}
