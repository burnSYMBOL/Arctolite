using System.Globalization;
using Arctolite.Core.Apps.AI;
using Arctolite.Services;

namespace Arctolite.UI.Apps.AI;

// Speech in and out: reading answers aloud with the Mac's voices (also while they're written), dictation with a click or by
// holding the button, and voice chat. The hooks the rest of the window calls:
//
//   InitVoice / ShutDownVoice      the window's constructor / Closed
//   StopVoice                      new chat, a new question, another chat, locking: nothing speaks or listens
//   WireMic                        the composer's new microphone button (holding it)
//   MicClicked, VoiceChatClicked   the composer's buttons (_micButton, _voiceButton)
//   ReadAlongToken / ReadAlongEnd  each piece of an answer as it's written / the answer is complete
//   Speak, IsSpeaking, ReadingNow  the "Read aloud" button under an answer, and the sentence shown while it's read
//   VoiceKey                       keys first (Space, M, Esc while voice chat is open); EscapeVoice: Esc stops speaking
//
// The microphone is open during dictation and voice chat only. There's no wake phrase here: it would have to listen all the time.
internal sealed partial class AIWindow
{
    internal const bool Speech = true;

    // ───────── reading aloud ─────────

    static Speaker Voice => SpeechIO.Speaker;
    SentenceStream? _readAlong;
    ChatTurn? _readAlongTurn, _readTurn, _missedTurn;
    int _missedFrom;
    bool _voiceWired;

    void InitVoice() => _holdTimer.Tick += (_, _) => { _holdTimer.Stop(); _micHeld = true; _ = Dictate(hold: true); };

    /// <summary>The first time anything is spoken: Apple's speech library isn't loaded before that.</summary>
    async Task ReadyToSpeak()
    {
        if (!_voiceWired) { _voiceWired = true; Voice.SpeakingChanged += OnSpeakingChanged; Voice.Progress += OnSpeechProgress; await SpeechIO.System.ReadVoicesAsync(); }
    }

    void ShutDownVoice()
    {
        _holdTimer.Stop();
        CancelDictation();
        _ = EndVoiceChat(closing: true);
        if (!_voiceWired) return;
        if (Voice.Owner is ChatTurn) Voice.Stop();
        Voice.SpeakingChanged -= OnSpeakingChanged; Voice.Progress -= OnSpeechProgress;
    }

    void StopVoice()
    {
        CancelDictation();
        if (_locked || !IsVisible) _ = EndVoiceChat(); // behind the cover nothing listens
        if (SpeechIO.Speaks && Voice.Owner is ChatTurn or "sample") Voice.Stop();
    }

    void RestyleVoice()
    {
        if (_dictation is not null) SetListening(true, _micHeld);
        if (_voiceOverlay is not { } old) return;
        Root.Children.Remove(old); ShowVoiceOverlay(animate: false);
    }

    void OnSpeakingChanged(bool on)
    {
        foreach (var t in _turns) (t.View as AnswerView)?.RefreshSpeak();
        if (!on && _voiceState is VoiceChatState.Thinking or VoiceChatState.Speaking && _voiceAnswerDone) SetVoiceState(VoiceChatState.Listening);
    }

    void OnSpeechProgress(SpeechProgress? p)
    {
        var turn = p?.Owner as ChatTurn ?? _readTurn;
        _readTurn = p?.Owner as ChatTurn;
        (turn?.View as AnswerView)?.RefreshSpeak();
        if (_voiceOverlay is { } o && (p is null || ReferenceEquals(p.Owner, _voiceTurn)))
        {
            o.SetAnswer(p);
            if (p is not null && _voiceState == VoiceChatState.Thinking) SetVoiceState(VoiceChatState.Speaking);
        }
    }

    public bool IsSpeaking(ChatTurn turn) => SpeechIO.Speaks && Voice.IsSpeaking && ReferenceEquals(Voice.Owner, turn);
    public SpeechProgress? ReadingNow(ChatTurn turn) => _voiceState == VoiceChatState.Off && SpeechIO.Speaks && Voice.Current is { } c && ReferenceEquals(c.Owner, turn) ? c : null;

    public async void Speak(ChatTurn turn)
    {
        if (IsSpeaking(turn)) { Voice.Stop(); return; }
        try
        {
            await ReadyToSpeak();
            if (_locked || _dictation is not null) return;
            Voice.SpeakAll(turn.Text.ToString(), turn);
        }
        catch (Exception ex) { Log.Warn("Speak: " + ex.Message); Toast("That couldn't be read aloud."); }
    }

    void ReadAlongToken(ChatTurn turn, string text)
    {
        if (!ReferenceEquals(_readAlongTurn, turn))
        {
            // Voice chat reads its own questions' answers only; it had the voices ready before it opened.
            if (!(Prefs.AutoReadAnswers && _voiceState == VoiceChatState.Off || _voiceState != VoiceChatState.Off && turn.Asked.Spoken) || _dictation is not null) return;
            if (!ReferenceEquals(_missedTurn, turn)) { _missedTurn = turn; _missedFrom = turn.Text.Length - text.Length; } // where it goes on, for a continued answer
            if (!_voiceWired) { _ = ReadyToSpeak(); return; } // the voices are only just being looked up…
            _readAlongTurn = turn;
            _readAlong = new SentenceStream();
            Voice.Begin(turn);
            text = turn.Text.ToString()[Math.Max(0, _missedFrom)..]; // …what came meanwhile is said first
        }
        if (!IsSpeaking(turn) || _readAlong is null) return; // stopped by the reader
        foreach (var s in _readAlong.Append(text)) Voice.Enqueue(s);
    }

    void ReadAlongEnd(ChatTurn turn)
    {
        if (ReferenceEquals(_readAlongTurn, turn))
        {
            if (IsSpeaking(turn) && _readAlong is not null)
            {
                foreach (var s in _readAlong.Complete()) Voice.Enqueue(s);
                Voice.EndOfText();
            }
            _readAlongTurn = null;
            _readAlong = null;
        }
        _missedTurn = null;
        if (_voiceState != VoiceChatState.Off && ReferenceEquals(turn, _voiceTurn)) VoiceAnswerDone(turn);
    }

    bool EscapeVoice()
    {
        if (_dictation is not null) { CancelDictation(); return true; }
        if (!SpeechIO.Speaks || !Voice.IsSpeaking) return false;
        Voice.Stop(); return true;
    }

    // ───────── dictation: a click, or holding the button ─────────

    Listener? _dictation;
    TaskCompletionSource<string?>? _dictated;
    readonly DispatcherTimer _holdTimer = new() { Interval = TimeSpan.FromMilliseconds(380) };
    bool _micHeld, _suppressMicClick, _micBusy;
    /// <summary>The microphone is open (for the checks).</summary>
    internal bool Hears => _dictation is not null || _listener is not null;

    void WireMic(GlassButton mic)
    {
        mic.AddHandler(PointerPressedEvent, (_, e) => { _suppressMicClick = false; if (e.GetCurrentPoint(mic).Properties.IsLeftButtonPressed && _dictation is null && _voiceState == VoiceChatState.Off && !_micBusy) _holdTimer.Start(); }, RoutingStrategies.Tunnel | RoutingStrategies.Bubble, true);
        mic.AddHandler(PointerReleasedEvent, (_, _) => ReleaseMic(), RoutingStrategies.Tunnel, true);
        mic.PointerCaptureLost += (_, _) => ReleaseMic();
        mic.ToolTip = MicTip;
    }
    const string MicTip = "Speak your question (⇧⌘D), or hold to talk and let go to send";

    void ReleaseMic()
    {
        _holdTimer.Stop();
        if (!_micHeld) return;
        _micHeld = false;
        _suppressMicClick = true; // letting go isn't a click
        _dictation?.EndNow();
    }

    void MicClicked()
    {
        if (_suppressMicClick) { _suppressMicClick = false; return; }
        _ = Dictate();
    }

    void CancelDictation() { _dictated?.TrySetResult(null); }

    async Task Dictate(bool hold = false)
    {
        if (_dictation is { } running) { running.EndNow(); return; }
        if (_voiceState != VoiceChatState.Off || _micBusy || _locked) return;
        _micBusy = true;
        try
        {
            if (SpeechIO.Speaks) Voice.Stop(); // it would hear itself
            await SpeechIO.ReadyToListenAsync();
            if (_locked || !IsVisible) return;
            var l = new Listener(SpeechIO.System.Ear, hold ? VadSettings.Hold : VadSettings.Dictation with { SilenceMs = Prefs.DictationPauseMs });
            var done = _dictated = new TaskCompletionSource<string?>();
            _dictation = l;
            string prefix = _input.Text.Length > 0 && !char.IsWhiteSpace(_input.Text[^1]) ? _input.Text + " " : _input.Text;
            SetListening(true, hold);
            l.Partial += t => { if (_dictation != l) return; _input.Text = prefix + t; _input.Box.CaretIndex = _input.Text.Length; };
            l.Level += v => { if (_dictation == l) _micButton.Opacity = 0.8 + 0.2 * v; };
            l.Utterance += t => done.TrySetResult(t);
            l.Silence += () => done.TrySetResult("");
            l.Failed += t => done.TrySetException(t);
            string? text = null;
            try
            {
                await l.OpenAsync(SpeechIO.Language, cancelEcho: false);
                WarmModel(); // it loads while you speak
                if (!done.Task.IsCompleted) l.SetMode(ListenMode.Listen);
                if (hold && !_micHeld) l.EndNow(); // let go while it was starting
                text = await done.Task;
            }
            finally
            {
                await l.CloseAsync();
                _dictation = null; _dictated = null;
                SetListening(false);
            }
            if (text is null) return; // sent by hand, another chat, locked: what's in the box stays as it is
            _input.Text = (prefix + text).TrimEnd();
            _input.Box.CaretIndex = _input.Text.Length;
            if (text.Length == 0) { Toast(hold ? "Didn't catch that. Hold the microphone while you speak." : "Didn't catch that. Click the microphone and try again."); return; }
            if ((hold || Prefs.SendAfterDictation) && !_locked && !StillAnswering()) Send(_input.Text);
            else FocusComposer();
        }
        catch (SpeechTrouble t) { await ShowTrouble(t); }
        catch (Exception ex) { Log.Warn("Dictation: " + ex); Toast("The microphone couldn't be used: " + ex.Message); }
        finally { _micBusy = false; }
    }

    void SetListening(bool on, bool hold = false)
    {
        _micButton.SetAccent(on);
        if (!on) { _micButton.SetRest(Brushes.Transparent); _micButton.SetForeground(P.Text); _micButton.Opacity = 1; }
        _micButton.ToolTip = on ? (hold ? "Let go to send" : "Stop listening") : MicTip;
        AutomationProperties.SetName(_micButton, on ? "Stop listening" : "Speak your question");
        if (on) SetPlaceholder(hold ? "Listening… let go to send" : "Listening…");
        else UpdatePlaceholder(); // whatever the box says now (a page, files, a private chat)
    }

    /// <summary>What went wrong with listening, and the page of System Settings that puts it right.</summary>
    async Task ShowTrouble(SpeechTrouble t)
    {
        if (_locked || Sheets.IsOpen) return;
        if (t.Page is null) { Toast(t.Title + ": " + t.Message); return; }
        if (await Sheets.Confirm(t.Title, t.Message, "Open System Settings", cancel: "Not now")) Mac.OpenUrl(t.Page);
    }

    // ───────── voice chat ─────────

    VoiceChatState _voiceState = VoiceChatState.Off;
    Listener? _listener;
    VoiceChatOverlay? _voiceOverlay;
    ChatTurn? _voiceTurn;
    IDisposable? _voiceHold;
    bool _voiceMuted, _voiceAnswerDone = true;
    internal VoiceChatState VoiceState => _voiceState;
    internal VoiceChatOverlay? VoiceLayer => _voiceOverlay;

    /// <summary>How answers are written in voice chat: to be heard, not read.</summary>
    internal const string SpokenStyle = "The user is talking with you by voice and hears your answer read aloud, so talk like a friendly person in a conversation: one to three short sentences in plain words. No lists, headings, tables, links, code or symbols; say numbers and units the way people say them. When there is much more to tell, offer it in a few words instead. The question comes from speech recognition: read past small mistakes in it.";

    void VoiceChatClicked() => _ = StartVoiceChat();

    /// <summary>
    /// Opens voice chat: listen → a pause → ask (the same conversation, the web as the globe says) → read the answer while
    /// it's written → listen again.
    /// </summary>
    internal async Task StartVoiceChat()
    {
        if (_voiceState != VoiceChatState.Off || _micBusy || _locked) return;
        if (!_engine.IsInstalled) { _ = ShowSetup(); return; }
        if (_dictation is not null) { _dictation.EndNow(); return; }
        _micBusy = true;
        try
        {
            await SpeechIO.ReadyToListenAsync();
            await ReadyToSpeak();
            if (_locked || !IsVisible) return;
            Voice.Stop();
            _voiceState = VoiceChatState.Starting;
            _voiceHold ??= SafeHold("voice chat");
            WarmModel(); // it loads while you speak
            _voiceMuted = false;
            _voiceAnswerDone = true;
            ShowVoiceOverlay(animate: true);
            await OpenVoiceEar();
        }
        catch (SpeechTrouble t) { await EndVoiceChat(); await ShowTrouble(t); }
        catch (Exception ex) { Log.Warn("Voice chat: " + ex); await EndVoiceChat(); Toast("Voice chat couldn't start: " + ex.Message); }
        finally { _micBusy = false; }
    }

    async Task OpenVoiceEar()
    {
        var l = new Listener(SpeechIO.System.Ear, VadSettings.VoiceChat(Prefs.VoiceChatPauseMs) with { MaxUtteranceMs = 90_000, NoSpeechTimeoutMs = 180_000 }) { BargeIn = Prefs.InterruptByTalking, Saying = () => Voice.NowSaying };
        _listener = l;
        l.Level += v => { if (_listener == l && _voiceState == VoiceChatState.Listening) _voiceOverlay?.SetLevel(v); };
        l.Partial += t => { if (_listener == l && _voiceState == VoiceChatState.Listening) _voiceOverlay?.SetTranscript(t, final: false); };
        l.Utterance += t => { if (_listener == l) _ = OnVoiceUtterance(t); };
        l.TalkedOver += () => { if (_listener == l) InterruptVoice(); };
        l.Silence += () => { if (_listener == l) { _ = EndVoiceChat(); Toast("Voice chat ended: nobody said anything for a while."); } };
        l.Failed += t => { if (_listener == l) { _ = EndVoiceChat(); _ = ShowTrouble(t); } };
        await l.OpenAsync(SpeechIO.Language, cancelEcho: Prefs.InterruptByTalking);
        if (_listener != l) return; // ended or muted while it was opening
        SetVoiceState(_voiceState == VoiceChatState.Starting ? VoiceChatState.Listening : _voiceState);
    }

    void ShowVoiceOverlay(bool animate)
    {
        var o = new VoiceChatOverlay(P, this, _web);
        o.OrbClicked += VoiceOrbClicked;
        o.MuteClicked += ToggleVoiceMute;
        o.InterruptClicked += InterruptVoice;
        o.KeyboardClicked += () => _ = EndVoiceChat(keyboard: true);
        o.EndClicked += () => _ = EndVoiceChat();
        Grid.SetRowSpan(o, 2);
        int at = Root.Children.IndexOf(Menu);
        Root.Children.Insert(at < 0 ? Root.Children.Count : at, o);
        _voiceOverlay = o;
        o.SetState(_voiceState, _voiceMuted);
        if (animate) { o.Opacity = 0; Anim.FadeIn(o, 200); }
        Dispatcher.UIThread.Post(() => o.Focus(), DispatcherPriority.Input);
    }

    void SetVoiceState(VoiceChatState s)
    {
        if (_voiceState == VoiceChatState.Off) return;
        _voiceState = s;
        if (!_voiceMuted) _listener?.SetMode(s == VoiceChatState.Listening ? ListenMode.Listen : ListenMode.Answering);
        _voiceOverlay?.SetState(s, _voiceMuted);
        if (s == VoiceChatState.Listening) _voiceOverlay?.SetTranscript("", final: false);
    }

    async Task OnVoiceUtterance(string said)
    {
        if (_voiceState != VoiceChatState.Listening || _voiceMuted) return;
        if (said.Length == 0) { SetVoiceState(VoiceChatState.Listening); return; } // a cough: go on listening
        _voiceOverlay?.SetTranscript(said, final: true);
        if (VoiceCommands.Parse(said) == VoiceCommand.End) { await EndVoiceChat(); return; }
        _voiceTurn = null; // the last answer is over, even while its follow-ups are still being written: it mustn't be read again
        _voiceAnswerDone = false;
        SetVoiceState(VoiceChatState.Thinking);
        // A typed question still being answered: that one stops first.
        if (_askCts is not null)
        {
            Stop();
            for (int i = 0; i < 60 && _askCts is not null; i++) await Task.Delay(50);
            if (_voiceState != VoiceChatState.Thinking) return;
            if (_askCts is not null) { _voiceAnswerDone = true; SetVoiceState(VoiceChatState.Listening); return; }
        }
        var draft = _input.Text;
        int before = _turns.Count;
        Send(said, spoken: true);
        if (_turns.Count == before) { _voiceAnswerDone = true; SetVoiceState(VoiceChatState.Listening); return; }
        _input.Text = draft; // the box keeps whatever was being typed
        _voiceTurn = _turns[^1];
        // The ask can end before Send returns (the model couldn't start): then ReadAlongEnd came too early.
        if (!_voiceTurn.Streaming) VoiceAnswerDone(_voiceTurn);
    }

    /// <summary>The answer is written: listen again once it's been read, or say what went wrong.</summary>
    void VoiceAnswerDone(ChatTurn turn)
    {
        if (_voiceAnswerDone) return; // interrupted
        _voiceAnswerDone = true;
        if (IsSpeaking(turn)) return; // listening goes on when the reading ends
        // Answered by a tool at once (its text never came in pieces), or it failed.
        var say = turn.Text.Length > 0 ? turn.Text.ToString() : turn.Tools.FirstOrDefault(t => t.Instant) is { } i ? i.Markdown ?? i.Text : turn.Error is { } err ? "Sorry. " + err : "";
        if (say.Length > 0) { Voice.SpeakAll(say, turn); if (Voice.IsSpeaking) return; }
        if (_voiceState is VoiceChatState.Thinking or VoiceChatState.Speaking) SetVoiceState(VoiceChatState.Listening);
    }

    /// <summary>Stops the answer (writing and reading) and listens again.</summary>
    void InterruptVoice()
    {
        if (_voiceState is not (VoiceChatState.Thinking or VoiceChatState.Speaking)) return;
        _voiceAnswerDone = false; // so that the reading's end doesn't start listening a second time
        if (_askCts is not null && _voiceTurn is { Streaming: true }) Stop();
        Voice.Stop();
        _voiceAnswerDone = true;
        SetVoiceState(VoiceChatState.Listening);
    }

    void VoiceOrbClicked()
    {
        switch (_voiceState)
        {
            case VoiceChatState.Thinking or VoiceChatState.Speaking: InterruptVoice(); break;
            case VoiceChatState.Listening when _voiceMuted: ToggleVoiceMute(); break;
            case VoiceChatState.Listening: _listener?.EndNow(); break;
        }
    }

    /// <summary>Muted, the microphone is really closed: macOS' orange dot goes out.</summary>
    async void ToggleVoiceMute()
    {
        if (_voiceState is VoiceChatState.Off or VoiceChatState.Starting || _micBusy) return;
        _voiceMuted = !_voiceMuted; _micBusy = true;
        try
        {
            if (_voiceMuted) { var l = _listener; _listener = null; _voiceOverlay?.SetLevel(0); SetVoiceState(_voiceState); if (l is not null) await l.CloseAsync(); }
            else { _voiceOverlay?.SetState(_voiceState, false); await OpenVoiceEar(); }
        }
        catch (SpeechTrouble t) { await EndVoiceChat(); await ShowTrouble(t); }
        catch (Exception ex) { Log.Warn("Voice chat: " + ex); await EndVoiceChat(); Toast("The microphone couldn't be opened: " + ex.Message); }
        finally { _micBusy = false; }
    }

    /// <summary>
    /// Ends voice chat and closes the microphone. With <paramref name="keyboard"/> the answer being read carries on and the
    /// question box gets the focus.
    /// </summary>
    async Task EndVoiceChat(bool keyboard = false, bool closing = false)
    {
        if (_voiceState == VoiceChatState.Off) return;
        _voiceState = VoiceChatState.Off;
        _voiceHold?.Dispose(); _voiceHold = null;
        var l = _listener; _listener = null;
        if (!keyboard && _voiceTurn is not null && IsSpeaking(_voiceTurn)) Voice.Stop();
        _voiceTurn = null;
        _voiceAnswerDone = true;
        if (_voiceOverlay is { } o)
        {
            _voiceOverlay = null;
            o.IsHitTestVisible = false;
            if (closing) Root.Children.Remove(o); else Anim.Fade(o, 0, 150, () => Root.Children.Remove(o));
        }
        if (!closing) FocusComposer();
        if (l is not null) { try { await l.CloseAsync(); } catch (Exception ex) { Log.Warn("Voice chat stop: " + ex.Message); } }
    }

    /// <summary>Keys while voice chat is open: it takes them all, except those with ⌘ and Tab.</summary>
    bool VoiceKey(KeyEventArgs e)
    {
        if (e.Key == Key.D && e.KeyModifiers == (KeyModifiers.Meta | KeyModifiers.Shift) && !Sheets.IsOpen && _voiceOverlay is null) { e.Handled = true; _ = Dictate(); return true; }
        if (e.Key == Key.V && e.KeyModifiers == (KeyModifiers.Meta | KeyModifiers.Shift) && !Sheets.IsOpen) { e.Handled = true; if (_voiceOverlay is null) _ = StartVoiceChat(); else _ = EndVoiceChat(); return true; }
        if (_voiceOverlay is null || Sheets.IsOpen || Menu.IsOpen) return false;
        if (e.KeyModifiers.HasFlag(KeyModifiers.Meta) || e.Key == Key.Tab) return false;
        switch (e.Key)
        {
            case Key.Escape: _ = EndVoiceChat(); break;
            case Key.Space or Key.Enter when FocusManager?.GetFocusedElement() is GlassButton: return false;
            case Key.Space or Key.Enter: VoiceOrbClicked(); break;
            case Key.M: ToggleVoiceMute(); break;
            case Key.K: _ = EndVoiceChat(keyboard: true); break;
        }
        e.Handled = true;
        return true;
    }

    // ───────── settings ─────────

    void BuildSpeechSettings(StackPanel body, SettingsSession ss)
    {
        // Reading aloud
        var read = SettingsSection(body, "Reading aloud", "Every voice speaks on this Mac: nothing is sent anywhere. Under Choose… you can download natural and HD voices. A Siri voice works too: pick it under System Settings › Accessibility › Spoken Content › System voice, then choose “This Mac’s voice” here.");
        var voiceName = Ui.Text("…", 14, Skin.SubText);
        var choose = SmallButton(null, "Choose…", "Choose a voice");
        var hear = SmallButton("sf:play.fill", null, "Hear the voice");
        void Name() => voiceName.Text = SpeechIO.System.Voices.FirstOrDefault(v => v.Id == Prefs.Voice) is { } v ? VoiceLabel(v) : "Automatic" + (Speaker.VoiceFor(SpeechIO.System, "") is { } a ? $" ({VoiceLabel(a)})" : "");
        async void Load() { await SpeechIO.System.ReadVoicesAsync(); Name(); }
        hear.Click += () => _ = Sample(null);
        choose.Click += async () => { if (await PickVoice()) Name(); };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 }; row.Children.Add(hear); row.Children.Add(choose);
        var line = SettingsLine(read, "Voice", null, row);
        ((StackPanel)line.Children[1]).Children.Add(voiceName); voiceName.Margin = new Thickness(0, 3, 0, 0); voiceName.TextWrapping = TextWrapping.Wrap;
        Load();

        FrameworkElement Slide(string name, double min, double max, double now, Func<double, string> say, Action<double> set)
        {
            var label = Ui.Text(say(now), 13.5, Skin.SubText); label.Width = 42; label.Margin = new Thickness(12, 0, 0, 0); label.VerticalAlignment = VerticalAlignment.Center;
            var s = new GlassSlider(min, max, now, 0.1) { Width = 200 }; AutomationProperties.SetName(s, name);
            s.ValueChanged += v => label.Text = say(v); s.Committed += v => set(Math.Round(v, 1));
            var r = new StackPanel { Orientation = Orientation.Horizontal }; r.Children.Add(s); r.Children.Add(label); return r;
        }
        SettingsLine(read, "Speed", null, Slide("Reading speed", 0.8, 2, Prefs.SpeechSpeed, v => $"{v:0.0}×", v => Prefs.SpeechSpeed = v));
        SettingsLine(read, "Pitch", "For Apple's listed voices. Siri, natural and HD voices keep their own.", Slide("Pitch", 0.6, 1.5, Prefs.SpeechPitch, v => $"{v:0.0}", v => Prefs.SpeechPitch = v));
        SettingsLine(read, "Read answers aloud by themselves", "Each answer is read as it's written, from its first sentence on. Esc stops it.", SettingsToggle(Prefs.AutoReadAnswers, v => Prefs.AutoReadAnswers = v));

        // Speaking
        var talk = SettingsSection(body, "Speaking to Arctolite AI", "Your words are recognised on this Mac and never leave it. The microphone is on only while you dictate or talk in voice chat; macOS then shows its orange dot.");
        var langName = Ui.Text(SpeechLanguageLabel(), 14, Skin.SubText, wrap: true); langName.Margin = new Thickness(0, 3, 0, 0);
        var lang = SmallButton(null, "Choose…", "Choose the language you speak");
        lang.Click += async () => { if (await PickSpeechLanguage()) langName.Text = SpeechLanguageLabel(); };
        ((StackPanel)SettingsLine(talk, "Language you speak", null, lang).Children[1]).Children.Add(langName);
        SettingsLine(talk, "Send when I stop speaking", "Off: the words stay in the box, so you can check them first. Holding the microphone button always sends when you let go.", SettingsToggle(Prefs.SendAfterDictation, v => Prefs.SendAfterDictation = v));
        double[] ends = [1000, 1500, 2500];
        SettingsLine(talk, "Pause that ends dictation", null, SettingsChips(["1 s", "1.5 s", "2.5 s"], Nearest(ends, Prefs.DictationPauseMs), i => Prefs.DictationPauseMs = (int)ends[i]));

        // Voice chat
        var chat = SettingsSection(body, "Voice chat", "A spoken conversation in the chat you have open: ask, hear the answer while it's written, and ask on. Everything said is kept in the chat like typed questions.");
        var start = new GlassButton("sf:waveform", "Start voice chat", accent: true);
        start.Click += () => { ss.AfterClose = () => _ = StartVoiceChat(); ss.Close(); };
        SettingsLine(chat, "Talk with Arctolite AI", "⇧⌘V. Say “goodbye” or press Esc to end.", start);
        double[] pauses = [500, 800, 1200, 2000];
        SettingsLine(chat, "Pause that ends a question", "How long you're quiet before it answers. Longer if it cuts you off.", SettingsChips(["0.5 s", "0.8 s", "1.2 s", "2 s"], Nearest(pauses, Prefs.VoiceChatPauseMs), i => Prefs.VoiceChatPauseMs = (int)pauses[i]), below: true);
        SettingsLine(chat, "Interrupt by talking", "Talk over the answer and it stops and listens. The Mac's own voice is taken out of what the microphone hears; if it still interrupts itself, turn this off. A click or Space always interrupts.", SettingsToggle(Prefs.InterruptByTalking, v => Prefs.InterruptByTalking = v));
    }

    static string VoiceLabel(MacVoice v) => v.Name.Replace(" (Premium)", "").Replace(" (Enhanced)", "") + " · " + SpeechNames.Language(v.Language) + (SpeechNames.Quality(v) is { Length: > 0 } q ? " · " + q : "");
    static string SpeechLanguageLabel() => Prefs.SpeakLanguage.Length == 0 ? "As the Mac: " + SpeechNames.Language(SpeechNames.Mine) : SpeechNames.Language(Prefs.SpeakLanguage);

    /// <summary>Reads a sentence with a voice (null: the one set).</summary>
    async Task Sample(MacVoice? v)
    {
        await ReadyToSpeak();
        if (Voice.IsSpeaking && Voice.Owner is "sample" && v?.Id == _sampled) { Voice.Stop(); return; }
        _sampled = v?.Id; v ??= Speaker.VoiceFor(SpeechIO.System, "");
        Voice.SpeakAll(SampleText(v), "sample", v?.Id);
    }
    string? _sampled;
    static string SampleText(MacVoice? v)
    {
        var name = v is null || v.Id == MacVoice.Own ? "your Mac's voice" : v.Name.Split(" (")[0];
        return (v?.Language.Split('-')[0] ?? "en") switch
        {
            "de" => $"Hallo! Ich bin {name}. So klingen die Antworten.", "fr" => $"Bonjour ! Je suis {name}. Voici comment sonneront les réponses.", "es" => $"¡Hola! Soy {name}. Así sonarán las respuestas.", "it" => $"Ciao! Sono {name}. Le risposte suoneranno così.",
            "pt" => $"Olá! Eu sou {name}. As respostas vão soar assim.", "nl" => $"Hallo! Ik ben {name}. Zo klinken de antwoorden.", "sv" => $"Hej! Jag heter {name}. Så här låter svaren.", "pl" => $"Cześć! Nazywam się {name}. Tak będą brzmiały odpowiedzi.",
            "en" => $"Hello! This is {name}. Answers will sound like this.", _ => name + ". 1, 2, 3.",
        };
    }

    /// <summary>The languages Apple can recognise: those on this Mac to choose from, the others with how to get them.</summary>
    async Task<bool> PickSpeechLanguage()
    {
        var all = await SpeechIO.System.LanguagesAsync();
        return await Sheets.Show<bool?>(done =>
        {
            var s = new DockPanel(); var head = SheetHost.Header("Language you speak", "Only languages whose speech model is on this Mac can be used: nothing you say is ever sent away."); DockPanel.SetDock(head, Dock.Top); s.Children.Add(head);
            var close = new GlassButton(null, "Cancel"); close.Click += () => done(null); var get = new GlassButton("sf:gearshape", "Add a language…"); get.Click += () => Mac.OpenUrl(SpeechTrouble.Dictation); get.ToolTip = "System Settings › Keyboard › Dictation";
            var buttons = SheetHost.Buttons(get, close); DockPanel.SetDock(buttons, Dock.Bottom); s.Children.Add(buttons);
            var list = new StackPanel { Margin = new Thickness(2, 0, 12, 0) }; s.Children.Add(new ScrollViewer { Content = list, MaxHeight = Math.Max(160, ActualHeight - 300), HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
            void Row(string id, string text, bool here)
            {
                bool on = Prefs.SpeakLanguage == id; var b = new GlassButton(on ? Glyph.Check : "", text, glyphSize: 13) { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignmentLeft = true, MinHeight = 34, Margin = new Thickness(0, 0, 0, 4) }; b.SetRest(on ? Skin.AccentSoft : Brushes.Transparent); b.IsEnabled = here;
                b.Click += () => { Prefs.SpeakLanguage = id; AIApp.SavePrefs(); done(true); }; list.Children.Add(b);
            }
            Row("", "As the Mac: " + SpeechNames.Language(SpeechNames.Mine), true);
            foreach (var l in all.Where(l => l.Here)) Row(l.Id, SpeechNames.Language(l.Id), true);
            var missing = all.Where(l => !l.Here).ToList();
            if (missing.Count > 0) { var n = Ui.Text("Not on this Mac yet: macOS downloads a language once it's added under Dictation.", 12.5, Skin.SubText, wrap: true); n.Margin = new Thickness(4, 12, 0, 8); list.Children.Add(n); foreach (var l in missing) Row(l.Id, SpeechNames.Language(l.Id), false); }
            return s;
        }, 520) == true;
    }
}
