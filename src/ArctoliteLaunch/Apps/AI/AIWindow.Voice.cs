using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Arctolite.Core.Apps.AI;
using Arctolite.Services;
using Arctolite.UI.Voices;

namespace Arctolite.UI.Apps.AI;

// Speech in and out: reading answers aloud (Windows voices by default, Piper as optional natural voices), reading
// along while an answer is written, dictation with tap or push-to-talk, voice chat and the wake phrase.
//
// Hooks the rest of the window calls (keep these when reworking the chat UI):
//   InitVoice()                   constructor, after the layout is built
//   RestyleVoice()                end of OnLookChanged
//   ShutDownVoice()               Closed
//   VoiceKey(e)                   first thing in OnKey (after the Handled check); true = handled
//   ReadAlongToken(turn, text)    RunAsync, for every AIToken
//   ReadAlongEnd(turn)            RunAsync's finally, after the turn is marked not streaming
//   WireMicButton(button)         RestyleComposer, on the mic button (push-to-talk); its Click calls MicClicked()
//   VoiceChatButton()             RestyleComposer: the button that opens voice chat
//   IsSpeaking / Speak / ReadingNow  IChatHost: the answer's read-aloud button and the sentence/word being read
//   BuildSpeechSettings(body, done)  the settings sheet's speech sections
internal sealed partial class AIWindow
{
    // ───────── reading aloud ─────────

    ISpeaker _speaker = MakeSpeaker();
    ChatTurn? _progressTurn;
    SentenceStream? _readAlong;
    ChatTurn? _readAlongTurn;

    /// <summary>The engine that reads: the one chosen here, or (Automatic) the natural voice shared by every app, else Windows.</summary>
    static Arctolite.Core.Speech.VoiceKind VoiceKindNow => AIVoice.Effective(Prefs).Kind;

    /// <summary>Reads with a natural voice (Piper or Kokoro), not a Windows voice.</summary>
    static bool UsePiper => VoiceKindNow != Arctolite.Core.Speech.VoiceKind.Windows;

    /// <summary>The natural voice that reads (when <see cref="UsePiper"/>): a Piper or a Kokoro key.</summary>
    static string PiperKey => AIVoice.Effective(Prefs).Key;

    static ISpeaker MakeSpeaker() => VoiceKindNow switch
    {
        Arctolite.Core.Speech.VoiceKind.Piper => new PiperSpeaker(),
        Arctolite.Core.Speech.VoiceKind.Kokoro => new KokoroSpeaker(),
        _ => new WindowsSpeaker(),
    };

    /// <summary>The speaker is the kind the settings want.</summary>
    bool SpeakerMatches() => VoiceKindNow switch
    {
        Arctolite.Core.Speech.VoiceKind.Piper => _speaker is PiperSpeaker,
        Arctolite.Core.Speech.VoiceKind.Kokoro => _speaker is KokoroSpeaker,
        _ => _speaker is WindowsSpeaker,
    };

    /// <summary>
    /// Applies the voice, speed and pitch from the settings (cheap; done before every reading). In Automatic the
    /// voice may have changed in another app (a natural voice downloaded in Bible): the speaker is swapped then.
    /// </summary>
    void ConfigureSpeaker()
    {
        if (!SpeakerMatches())
        {
            _speaker.Stop();
            UnwireSpeaker();
            _speaker.Dispose();
            _speaker = MakeSpeaker();
            WireSpeaker();
        }
        if (_speaker is WindowsSpeaker w) w.Configure(Prefs.WindowsVoice, Prefs.SpeechSpeed, Prefs.SpeechPitch);
        else if (_speaker is PiperSpeaker p) p.Configure(PiperKey, Prefs.SpeechSpeed);
        else if (_speaker is KokoroSpeaker k) k.Configure(PiperKey, Prefs.SpeechSpeed);
    }

    /// <summary>After the voice settings change: a different engine gets a new speaker.</summary>
    void ApplySpeechPrefs()
    {
        AIVoice.Forget();
        AIApp.SavePrefs();
        if (!SpeakerMatches())
        {
            _speaker.Stop();
            UnwireSpeaker();
            _speaker.Dispose();
            _speaker = MakeSpeaker();
            WireSpeaker();
        }
        else _speaker.Stop();
        ConfigureSpeaker();
    }

    void WireSpeaker()
    {
        _speaker.SpeakingChanged += OnSpeakingChanged;
        _speaker.Progress += OnSpeechProgress;
        _speaker.Failed += OnSpeechFailed;
    }

    void UnwireSpeaker()
    {
        _speaker.SpeakingChanged -= OnSpeakingChanged;
        _speaker.Progress -= OnSpeechProgress;
        _speaker.Failed -= OnSpeechFailed;
    }

    /// <summary>Hook: once, from the constructor.</summary>
    void InitVoice()
    {
        WireSpeaker();
        _holdTimer.Tick += (_, _) => { _holdTimer.Stop(); _micHeld = true; _ = ToggleDictation(hold: true); };
        Loaded += (_, _) => _ = UpdateWakeAsync();
        Arctolite.Core.Settings.MicrophoneGate.Changed += OnMicrophoneSwitch;
        _ = Task.Run(SpeechAssets.RemoveStaleVoices);
    }

    /// <summary>Settings › Privacy › Microphone was switched: off lets go of the microphone at once (dictation, voice chat, wake phrase).</summary>
    void OnMicrophoneSwitch(bool on)
    {
        if (!on)
        {
            _dictation?.Stop();
            _dictationCts?.Cancel();
            if (_voiceState != VoiceChatState.Off) _ = EndVoiceChat();
        }
        _ = UpdateWakeAsync();
    }

    /// <summary>Hook: after the look changed (the layout and top bar were rebuilt).</summary>
    void RestyleVoice()
    {
        _wakeBadge = null;
        UpdateWakeBadge();
        if (_voiceOverlay is { } old)
        {
            Root.Children.Remove(old);
            _voiceOverlay = null;
            ShowVoiceOverlay(animate: false);
        }
    }

    /// <summary>Hook: the window closed. Lets go of the microphone, the voices and the speech model.</summary>
    void ShutDownVoice()
    {
        _voiceClosing = true;
        Arctolite.Core.Settings.MicrophoneGate.Changed -= OnMicrophoneSwitch;
        _holdTimer.Stop();
        _dictation?.Stop();
        _dictationCts?.Cancel();
        _speaker.Stop();
        _speaker.Dispose();
        _voiceState = VoiceChatState.Off;
        var l = _voiceListener;
        _voiceListener = null;
        l?.Dispose();
        var w = _wake;
        _wake = null;
        w?.Dispose();
    }

    void OnSpeakingChanged(bool on)
    {
        foreach (var t in _turns) (t.View as AnswerView)?.RefreshSpeak();
        if (!on && _voiceState is VoiceChatState.Thinking or VoiceChatState.Speaking && _voiceAnswerDone) SetVoiceState(VoiceChatState.Listening);
    }

    void OnSpeechProgress(SpeechProgress? p)
    {
        var turn = p?.Owner as ChatTurn ?? _progressTurn;
        _progressTurn = p?.Owner as ChatTurn;
        (turn?.View as AnswerView)?.RefreshSpeak();
        if (_voiceOverlay is { } o && (p is null || ReferenceEquals(p.Owner, _voiceTurn)))
        {
            o.SetAnswer(p);
            if (p is not null && _voiceState == VoiceChatState.Thinking) SetVoiceState(VoiceChatState.Speaking);
        }
    }

    void OnSpeechFailed(string message) => Toast("Couldn't read aloud: " + message);

    public bool IsSpeaking(ChatTurn turn) => _speaker.IsSpeaking && ReferenceEquals(_speaker.Owner, turn);

    /// <summary>The sentence (and word) of this answer being read aloud right now, or null.</summary>
    public SpeechProgress? ReadingNow(ChatTurn turn) => _speaker.Current is { } c && ReferenceEquals(c.Owner, turn) ? c : null;

    public void Speak(ChatTurn turn)
    {
        if (IsSpeaking(turn)) { _speaker.Stop(); return; }
        _ = SpeakAsync(turn);
    }

    async Task SpeakAsync(ChatTurn turn)
    {
        try
        {
            if (!await EnsureVoiceAsync()) return;
            ConfigureSpeaker();
            _speaker.SpeakAll(turn.Text.ToString(), turn);
        }
        catch (Exception ex)
        {
            Log.Warn("Speak: " + ex);
            _speaker.Stop();
            Toast("Couldn't read aloud: " + ex.Message);
        }
    }

    /// <summary>The chosen voice can read right now, without a download.</summary>
    static bool VoiceReadyNow => VoiceKindNow switch
    {
        Arctolite.Core.Speech.VoiceKind.Piper => SpeechAssets.Piper.IsReady && SpeechAssets.Voice(PiperKey).IsReady,
        Arctolite.Core.Speech.VoiceKind.Kokoro => SpeechAssets.KokoroReady,
        _ => WindowsVoices.Available,
    };

    /// <summary>Makes sure the chosen voice can read: Windows voices are there or not; Piper may need a download.</summary>
    async Task<bool> EnsureVoiceAsync()
    {
        // The first time anything is read aloud with no natural voice on this PC: offer one (3.7).
        if (!Prefs.VoiceChosen && !UsePiper)
        {
            await VoiceFirstUse.AskAsync(Sheets, System.Globalization.CultureInfo.CurrentUICulture.Name);
            AIVoice.Forget();
            ConfigureSpeaker();
        }
        if (VoiceKindNow == Arctolite.Core.Speech.VoiceKind.Kokoro)
        {
            if (SpeechAssets.KokoroReady) return true;
            if (!SpeechAssets.KokoroSupported) { Toast("The HD voices need an x64 or ARM64 PC."); return false; }
            if (!await DownloadSpeech("Natural HD voices", "Kokoro's HD voices run on this PC through sherpa-onnx. They're one download for all of them.", SpeechAssets.KokoroParts)) return false;
            VoiceLibrary.Remember(Arctolite.Core.Speech.VoiceOption.KokoroId(PiperKey));
            AIVoice.Forget();
            return true;
        }
        if (!UsePiper)
        {
            if (WindowsVoices.Available) return true;
            Toast("No Windows voices are installed (Settings › Time & language › Speech adds them).", "Use natural voices", () => { Prefs.VoiceEngine = "Piper"; Prefs.VoiceChosen = true; ApplySpeechPrefs(); });
            return false;
        }
        var key = PiperKey;
        var parts = new[] { SpeechAssets.Piper, SpeechAssets.Voice(key) };
        if (parts.All(p => p.IsReady)) return true;
        if (!await DownloadSpeech("Natural voices", "Piper reads answers aloud on this PC with a natural voice. It's downloaded once.", parts)) return false;
        VoiceLibrary.Remember(Arctolite.Core.Speech.VoiceOption.PiperId(key)); // downloaded here: the other apps can read with it too
        AIVoice.Forget();
        return true;
    }

    /// <summary>
    /// Hook: every piece of an answer as it's written. With "Read answers aloud" on, or in voice chat, finished
    /// sentences are read while the rest is still being written.
    /// </summary>
    void ReadAlongToken(ChatTurn turn, string text)
    {
        if (!ReferenceEquals(_readAlongTurn, turn))
        {
            if (!(Prefs.AutoReadAnswers || _voiceState != VoiceChatState.Off) || !VoiceReadyNow) return;
            _readAlongTurn = turn;
            _readAlong = new SentenceStream();
            ConfigureSpeaker();
            _speaker.Begin(turn);
        }
        if (!IsSpeaking(turn) || _readAlong is null) return; // stopped by the reader
        foreach (var s in _readAlong.Append(text)) _speaker.Enqueue(s);
    }

    /// <summary>Hook: the answer is complete, stopped or failed.</summary>
    void ReadAlongEnd(ChatTurn turn)
    {
        if (ReferenceEquals(_readAlongTurn, turn))
        {
            if (IsSpeaking(turn) && _readAlong is not null)
            {
                foreach (var s in _readAlong.Complete()) _speaker.Enqueue(s);
                _speaker.EndOfText();
            }
            _readAlongTurn = null;
            _readAlong = null;
        }
        if (_voiceState != VoiceChatState.Off && ReferenceEquals(turn, _voiceTurn)) VoiceAnswerDone(turn);
    }

    // ───────── dictation and push-to-talk ─────────

    IDictation? _dictation;
    /// <summary>The running dictation (awaited before speech files are deleted).</summary>
    Task? _listening;
    CancellationTokenSource? _dictationCts;
    readonly DispatcherTimer _holdTimer = new() { Interval = TimeSpan.FromMilliseconds(380) };
    bool _micHeld, _suppressMicClick, _micBusy;

    static bool DictationReadyNow => SpeechRecognition.ReadyNow;

    /// <summary>Downloads what the chosen speech recognition needs (asks first); true when it's ready.</summary>
    async Task<bool> EnsureRecognitionAsync(Arctolite.Core.Speech.SpeechEngine engine, string title, string what)
    {
        if (SpeechRecognition.Ready(engine)) return true;
        string how = engine == Arctolite.Core.Speech.SpeechEngine.Accurate
            ? $"Speech recognition ({SpeechRecognition.Model.Name}) runs on this PC: nothing you say leaves it. It's downloaded once."
            : "Speech recognition (Vosk) runs on this PC: nothing you say leaves it. It's downloaded once.";
        return await DownloadSpeech(title, (what.Length > 0 ? what + " " : "") + how, SpeechRecognition.Parts(engine));
    }

    /// <summary>
    /// Hook: the composer's mic button. A tap toggles dictation (<see cref="MicClicked"/>); holding it (touch or
    /// mouse) records while held and sends when let go.
    /// </summary>
    void WireMicButton(GlassButton mic)
    {
        // Touch and its promoted mouse events both arrive; pressing twice is harmless.
        // 3.18: pointing at (or touching) the mic warms the speech model and the AI model.
        mic.MouseEnter += (_, _) => WarmForMic();
        mic.PreviewStylusDown += (_, _) => WarmForMic();
        mic.PreviewTouchDown += (_, _) => WarmForMic();
        mic.PreviewMouseLeftButtonDown += (_, _) => PressMic();
        mic.PreviewTouchDown += (_, _) => PressMic();
        mic.PreviewMouseLeftButtonUp += (_, _) => ReleaseMic();
        mic.PreviewTouchUp += (_, _) => ReleaseMic();
        mic.LostMouseCapture += (_, _) => { if (_micHeld && Mouse.LeftButton == MouseButtonState.Released) ReleaseMic(); };
        mic.ToolTip = "Tap to speak, or hold to talk and let go to send";
    }

    void PressMic()
    {
        if (_micHeld) return;
        _suppressMicClick = false;
        if (_dictation is null && DictationReadyNow && _voiceState == VoiceChatState.Off && !_micBusy) _holdTimer.Start();
    }

    void ReleaseMic()
    {
        _holdTimer.Stop();
        if (!_micHeld) return;
        _micHeld = false;
        _suppressMicClick = true; // the button's own click on release isn't a tap
        _dictation?.Stop();
    }

    /// <summary>The mic button's click (a tap).</summary>
    void MicClicked()
    {
        if (_suppressMicClick) { _suppressMicClick = false; return; }
        _ = ToggleDictation();
    }

    async Task ToggleDictation(bool hold = false)
    {
        if (_dictation is not null) { _dictation.Stop(); return; }
        if (_voiceState != VoiceChatState.Off || _micBusy) return;
        if (!Arctolite.Core.Settings.MicrophoneGate.Enabled) { Toast(Arctolite.Core.Settings.MicrophoneGate.OffDetail); return; }
        _micBusy = true;
        try
        {
            var engine = SpeechRecognition.Effective;
            if (!await EnsureRecognitionAsync(engine, "Speak your questions", "")) return;
            IDictation dictation = SpeechRecognition.MakeDictation(engine);
            if (_dictation is not null) return;
            await UpdateWakeAsync(); // the wake phrase lets go of the microphone
            if (_locked) return; // locked meanwhile: don't open the microphone behind the cover
            dictation.Hold = hold;
            _dictation = dictation;
            var cts = _dictationCts = new CancellationTokenSource();
            string prefix = _input.Text.Length > 0 && !char.IsWhiteSpace(_input.Text[^1]) ? _input.Text + " " : _input.Text;
            SetListening(true, hold);
            dictation.Partial += partial => Dispatcher.BeginInvoke(() =>
            {
                if (_dictation != dictation) return;
                _input.Text = prefix + partial;
                _input.Box.CaretIndex = _input.Text.Length;
                _input.Box.ScrollToEnd();
            });
            dictation.Level += level => Dispatcher.BeginInvoke(() => { if (_dictation == dictation) _micButton.Opacity = 0.6 + 0.4 * level; });
            string text;
            var listening = dictation.ListenAsync(cts.Token);
            _listening = listening;
            if (hold && !_micHeld) dictation.Stop(); // let go while it was starting
            try { text = await listening; }
            finally
            {
                _dictation = null;
                if (_dictationCts == cts) _dictationCts = null;
                cts.Dispose();
                SetListening(false);
            }
            _input.Text = (prefix + text).TrimEnd();
            _input.Box.CaretIndex = _input.Text.Length;
            if (text.Trim().Length == 0) { Toast(hold ? "Didn't catch that. Hold the microphone while you speak." : "Didn't catch that. Tap the microphone and try again."); return; }
            if ((hold || Prefs.SendAfterDictation) && !_locked && !StillAnswering()) Send(_input.Text); // follow-ups still being written don't hold it back
            else FocusComposer();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            Log.Warn("Dictation: " + ex);
            Toast(ex.Message);
        }
        finally
        {
            _micBusy = false;
            _ = UpdateWakeAsync();
        }
    }

    void SetListening(bool on, bool hold = false)
    {
        _micButton.SetAccent(on);
        if (!on) { _micButton.SetRest(Brushes.Transparent); _micButton.SetForeground(P.Text); _micButton.Opacity = 1; }
        _micButton.ToolTip = on ? (hold ? "Let go to send" : "Stop listening") : "Tap to speak, or hold to talk and let go to send";
        AutomationProperties.SetName(_micButton, on ? "Stop listening" : "Speak your question");
        // Off: whatever the composer would show now (a tool, a page, pictures, files, a private chat).
        if (on) SetPlaceholder(hold ? "Listening… let go to send" : "Listening…");
        else UpdatePlaceholder();
    }

    // ───────── voice chat ─────────

    VoiceChatState _voiceState = VoiceChatState.Off;
    IVoiceListener? _voiceListener;
    VoiceChatOverlay? _voiceOverlay;
    ChatTurn? _voiceTurn;
    bool _voiceMuted, _voiceAnswerDone = true, _voiceClosing;

    /// <summary>Hook: the composer button that opens voice chat.</summary>
    GlassButton VoiceChatButton() => PillButton("", "Voice chat (Ctrl+Shift+V)", () => _ = StartVoiceChat());

    /// <summary>
    /// Opens voice chat: listen → end of speech → ask (same conversation, web search as the globe says) → read the
    /// answer while it's written → listen again.
    /// </summary>
    async Task StartVoiceChat()
    {
        if (_voiceState != VoiceChatState.Off || _micBusy || _locked) return; // never behind the lock (shortcut, wake phrase, "voice" from the suite)
        if (!_engine.IsInstalled) { _ = ShowSetup(); return; }
        if (_dictation is not null) { _dictation.Stop(); return; }
        if (!Arctolite.Core.Settings.MicrophoneGate.Enabled) { Toast(Arctolite.Core.Settings.MicrophoneGate.OffDetail); return; }
        _micBusy = true;
        try
        {
            // Answers are read aloud: with no natural voice yet, offer one first (3.7).
            if (!Prefs.VoiceChosen && !UsePiper)
            {
                await VoiceFirstUse.AskAsync(Sheets, System.Globalization.CultureInfo.CurrentUICulture.Name);
                AIVoice.Forget();
                ConfigureSpeaker();
            }
            var engine = SpeechRecognition.Effective;
            if (!await EnsureRecognitionAsync(engine, "Voice chat", "Talk with Arctolite AI and hear the answers.")) return;
            if (!await EnsureVoiceAsync() || _locked) return;
            _speaker.Stop();
            _voiceState = VoiceChatState.Starting;
            HoldForVoice(true);
            WarmModel();
            await UpdateWakeAsync(); // the wake phrase lets go of the microphone
            _voiceMuted = false;
            _voiceAnswerDone = true;
            ShowVoiceOverlay(animate: true);
            IVoiceListener l = SpeechRecognition.MakeListener(engine, VadSettings.VoiceChat(Prefs.VoiceChatPauseMs), Prefs.VoiceChatPauseMs);
            l.BargeInEnabled = Prefs.InterruptByTalking;
            _voiceListener = l;
            WireListener(l);
            try { await l.StartAsync(CancellationToken.None); }
            catch (Exception ex)
            {
                Log.Warn("Voice chat: " + ex);
                Toast("Voice chat couldn't start: " + ex.Message);
                await EndVoiceChat();
                return;
            }
            if (_voiceListener != l) return; // ended while starting
            SetVoiceState(VoiceChatState.Listening);
            if (_engine.Status.State is AIState.Stopped or AIState.Failed) _ = StartEngine(); // load while you speak
        }
        finally { _micBusy = false; }
    }

    void WireListener(IVoiceListener l)
    {
        l.Level += v => Dispatcher.BeginInvoke(() => { if (_voiceListener == l) _voiceOverlay?.SetLevel(v); });
        l.Partial += t => Dispatcher.BeginInvoke(() => { if (_voiceListener == l && _voiceState == VoiceChatState.Listening) _voiceOverlay?.SetTranscript(t, final: false); });
        l.SpeechStarted += () => Dispatcher.BeginInvoke(() => { if (_voiceListener == l && _voiceState == VoiceChatState.Listening) _voiceOverlay?.SetAnswer(null); });
        l.Utterance += t => Dispatcher.BeginInvoke(() => { if (_voiceListener == l) _ = OnVoiceUtterance(t); });
        l.BargeIn += () => Dispatcher.BeginInvoke(() => { if (_voiceListener == l && Prefs.InterruptByTalking) InterruptVoice(); });
        l.Failed += m => Dispatcher.BeginInvoke(async () =>
        {
            if (_voiceListener != l) return;
            Toast("Voice chat stopped: " + m);
            await EndVoiceChat();
        });
    }

    void ShowVoiceOverlay(bool animate)
    {
        var o = new VoiceChatOverlay(P, this, _web);
        o.OrbTapped += VoiceOrbTapped;
        o.MuteClicked += ToggleVoiceMute;
        o.InterruptClicked += InterruptVoice;
        o.KeyboardClicked += () => _ = EndVoiceChat(keyboard: true);
        o.EndClicked += () => _ = EndVoiceChat();
        Grid.SetRowSpan(o, 2);
        int at = Root.Children.IndexOf(Menu);
        Root.Children.Insert(at < 0 ? Root.Children.Count : at, o);
        _voiceOverlay = o;
        o.SetState(_voiceState, _voiceMuted);
        if (animate && !Anim.Reduced) { o.Opacity = 0; Anim.FadeIn(o, 220); }
        o.FocusOrb();
    }

    void SetVoiceState(VoiceChatState s)
    {
        if (_voiceState == VoiceChatState.Off) return;
        _voiceState = s;
        HoldForVoice(true);
        if (_voiceListener is { } l) l.Mode = _voiceMuted ? ListenMode.Muted : s == VoiceChatState.Listening ? ListenMode.Listen : ListenMode.Speaking;
        _voiceOverlay?.SetState(s, _voiceMuted);
        if (s == VoiceChatState.Listening) _voiceOverlay?.SetTranscript("", final: false);
    }

    async Task OnVoiceUtterance(string said)
    {
        said = said.Trim();
        if (_voiceState != VoiceChatState.Listening || _voiceMuted || said.Length == 0) return;
        _voiceOverlay?.SetTranscript(said, final: true);
        if (VoiceCommands.Parse(said) == VoiceCommand.End) { await EndVoiceChat(); return; }
        _voiceAnswerDone = false;
        SetVoiceState(VoiceChatState.Thinking);
        // A typed question still being answered: stop it first (Send waits for nothing).
        if (_askCts is not null)
        {
            Stop();
            for (int i = 0; i < 60 && _askCts is not null; i++) await Task.Delay(50);
            if (_askCts is not null || _voiceState != VoiceChatState.Thinking) { _voiceAnswerDone = true; SetVoiceState(VoiceChatState.Listening); return; }
        }
        var draft = _input.Text;
        int before = _turns.Count;
        Send(said);
        if (_turns.Count == before) { _voiceAnswerDone = true; SetVoiceState(VoiceChatState.Listening); return; }
        _input.Text = draft; // the composer keeps whatever was being typed
        _voiceTurn = _turns[^1];
        // The ask can end before Send returns (the model failed to start straight away): ReadAlongEnd ran before
        // _voiceTurn was set, so finish here or voice chat would wait in "Thinking" for ever.
        if (!_voiceTurn.Streaming) VoiceAnswerDone(_voiceTurn);
    }

    /// <summary>The answer finished writing: listen again once it's been read (or say what went wrong).</summary>
    void VoiceAnswerDone(ChatTurn turn)
    {
        if (_voiceAnswerDone) return; // interrupted
        _voiceAnswerDone = true;
        if (IsSpeaking(turn)) return; // OnSpeakingChanged goes back to listening when the reading ends
        if (turn.Text.Length == 0 && turn.Error is { } err && VoiceReadyNow)
        {
            ConfigureSpeaker();
            _speaker.SpeakAll("Sorry. " + err, turn);
            return;
        }
        SetVoiceState(VoiceChatState.Listening);
    }

    /// <summary>Stops the answer (writing and reading) and listens again.</summary>
    void InterruptVoice()
    {
        if (_voiceState is not (VoiceChatState.Thinking or VoiceChatState.Speaking)) return;
        _voiceAnswerDone = true;
        if (_askCts is not null && _voiceTurn is { Streaming: true }) Stop();
        _speaker.Stop();
        SetVoiceState(VoiceChatState.Listening);
    }

    void VoiceOrbTapped()
    {
        switch (_voiceState)
        {
            case VoiceChatState.Thinking or VoiceChatState.Speaking: InterruptVoice(); break;
            case VoiceChatState.Listening when _voiceMuted: ToggleVoiceMute(); break;
            case VoiceChatState.Listening: _voiceListener?.EndUtteranceNow(); break;
        }
    }

    void ToggleVoiceMute()
    {
        if (_voiceState == VoiceChatState.Off) return;
        _voiceMuted = !_voiceMuted;
        SetVoiceState(_voiceState);
        if (_voiceMuted) _voiceOverlay?.SetLevel(0);
    }

    /// <summary>
    /// Ends voice chat and lets go of the microphone and the speech model. With <paramref name="keyboard"/> the
    /// answer being read carries on and the question box gets the focus.
    /// </summary>
    async Task EndVoiceChat(bool keyboard = false)
    {
        if (_voiceState == VoiceChatState.Off) return;
        _voiceState = VoiceChatState.Off;
        HoldForVoice(false);
        var l = _voiceListener;
        _voiceListener = null;
        if (!keyboard && _voiceTurn is not null && IsSpeaking(_voiceTurn)) _speaker.Stop();
        _voiceTurn = null;
        _voiceAnswerDone = true;
        if (_voiceOverlay is { } o)
        {
            _voiceOverlay = null;
            if (Anim.Reduced) Root.Children.Remove(o);
            else Anim.Fade(o, 0, 160, () => Root.Children.Remove(o));
            o.IsHitTestVisible = false;
        }
        if (l is not null)
        {
            try { await l.StopAsync(); } catch (Exception ex) { Log.Warn("Voice chat stop: " + ex.Message); }
            l.Dispose();
        }
        if (_voiceClosing) return;
        FocusComposer();
        await UpdateWakeAsync();
    }

    /// <summary>Hook: keys while voice chat is open (it takes them all except Tab, Enter on buttons and F11). True when handled.</summary>
    bool VoiceKey(KeyEventArgs e)
    {
        if (_voiceOverlay is null || Sheets.IsOpen || Menu.IsOpen) return false;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var mods = Keyboard.Modifiers;
        if (mods.HasFlag(ModifierKeys.Alt) || key is Key.Tab or Key.F11) return false;
        bool onButton = Keyboard.FocusedElement is GlassButton;
        switch (key)
        {
            case Key.Escape:
                if (_voiceState is VoiceChatState.Thinking or VoiceChatState.Speaking) InterruptVoice();
                else _ = EndVoiceChat();
                break;
            case Key.Space or Key.Enter when onButton: return false;
            case Key.Space or Key.Enter: VoiceOrbTapped(); break;
            case Key.M: ToggleVoiceMute(); break;
            case Key.K: _ = EndVoiceChat(keyboard: true); break;
        }
        e.Handled = true;
        return true;
    }

    // ───────── wake phrase ─────────

    IWakeListener? _wake;
    bool _wakeBusy, _wakeAgain;
    Border? _wakeBadge;

    bool WakeWanted => Prefs.WakePhrase && Arctolite.Core.Settings.MicrophoneGate.Enabled && IsLoaded && !_voiceClosing && _voiceState == VoiceChatState.Off && _dictation is null && !_micBusy
        && (!SpeechAssets.VoskSupported || SpeechAssets.VoskRuntime.IsReady && SpeechAssets.VoskModel.IsReady);

    /// <summary>Starts or stops listening for "Hey Arctolite" to match the settings and whoever else needs the microphone.</summary>
    async Task UpdateWakeAsync()
    {
        if (_wakeBusy) { _wakeAgain = true; return; }
        _wakeBusy = true;
        try
        {
            do
            {
                _wakeAgain = false;
                if (WakeWanted && _wake is null)
                {
                    IWakeListener w = SpeechAssets.VoskSupported ? new VoskWakeListener() : new WindowsWakeListener();
                    w.Woke += () => Dispatcher.BeginInvoke(OnWake);
                    w.Failed += m => Dispatcher.BeginInvoke(() =>
                    {
                        if (_wake != w) return;
                        _wake = null;
                        w.Dispose();
                        UpdateWakeBadge();
                        Toast(m);
                    });
                    try { await w.StartAsync(); _wake = w; }
                    catch (Exception ex)
                    {
                        w.Dispose();
                        Log.Warn("Wake phrase: " + ex);
                        Toast("The wake phrase couldn't start: " + ex.Message);
                        break;
                    }
                    UpdateWakeBadge();
                }
                else if (!WakeWanted && _wake is { } running)
                {
                    _wake = null;
                    UpdateWakeBadge();
                    await running.StopAsync();
                    running.Dispose();
                }
            } while (_wakeAgain);
        }
        finally
        {
            _wakeBusy = false;
            UpdateWakeBadge();
        }
    }

    void OnWake()
    {
        if (_wake is null || _voiceState != VoiceChatState.Off || _dictation is not null || Sheets.IsOpen || _locked) return;
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        _ = StartVoiceChat();
    }

    /// <summary>A clear "the microphone is on" badge in the top bar while the wake phrase listens.</summary>
    void UpdateWakeBadge()
    {
        bool on = _wake is not null;
        if (on && (_wakeBadge is null || _wakeBadge.Parent != Actions))
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(new System.Windows.Shapes.Ellipse { Width = 8, Height = 8, Fill = Theme.Danger, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
            row.Children.Add(Ui.Icon(Glyph.Mic, 14, P.Text));
            var t = Ui.Text("“" + WakePhrase.Display + "”", 13, P.Text, FontWeights.SemiBold);
            t.Margin = new Thickness(6, 0, 0, 0);
            row.Children.Add(t);
            var badge = new Border
            {
                Child = row, Background = P.Card, BorderBrush = Theme.Danger, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(20),
                Padding = new Thickness(12, 0, 14, 0), Height = 40, Margin = new Thickness(0, 0, 6, 0), Cursor = Cursors.Hand, Focusable = true, FocusVisualStyle = null,
                ToolTip = $"The microphone is on, listening for \"{WakePhrase.Display}\" (on this PC only). Click to turn it off.",
            };
            AutomationProperties.SetName(badge, $"Microphone on: listening for {WakePhrase.Display}");
            void Menu() => ShowMenu(new[]
            {
                new MenuItemSpec("", "Start voice chat", () => _ = StartVoiceChat()),
                new MenuItemSpec(Glyph.Mute, "Stop listening for the wake phrase", () => { Prefs.WakePhrase = false; AIApp.SavePrefs(); _ = UpdateWakeAsync(); }),
            }, badge, "Wake phrase");
            badge.MouseLeftButtonUp += (_, e) => { e.Handled = true; Menu(); };
            badge.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space) { e.Handled = true; Menu(); } };
            if (_wakeBadge?.Parent is Panel old) old.Children.Remove(_wakeBadge);
            _wakeBadge = badge;
            Actions.Children.Insert(0, badge);
        }
        else if (!on && _wakeBadge is not null)
        {
            if (_wakeBadge.Parent is Panel p) p.Children.Remove(_wakeBadge);
            _wakeBadge = null;
        }
    }

    // ───────── settings ─────────

    static StackPanel SpeechSection(StackPanel body, string title, string? note = null)
    {
        var t = Ui.Text(title, 13, Theme.SubText, FontWeights.SemiBold);
        t.Margin = new Thickness(0, body.Children.Count == 0 ? 0 : 22, 0, 8);
        body.Children.Add(t);
        var card = new StackPanel();
        body.Children.Add(new Border { Child = card, Background = Theme.GlassFill, BorderBrush = Theme.GlassStroke, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(16), Padding = new Thickness(16, 6, 16, 6) });
        if (note is not null)
        {
            var n = Ui.Text(note, 12.5, Theme.SubText, wrap: true);
            n.Margin = new Thickness(4, 6, 4, 0);
            body.Children.Add(n);
        }
        return card;
    }

    static FrameworkElement SpeechLine(StackPanel card, string label, string? detail, FrameworkElement? control, bool below = false)
    {
        var g = new DockPanel { Margin = new Thickness(0, 8, 0, 8), MinHeight = 44 };
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(Ui.Text(label, 15, Theme.Text, wrap: true));
        if (detail is not null)
        {
            var d = Ui.Text(detail, 12.5, Theme.SubText, wrap: true);
            d.Margin = new Thickness(0, 3, 0, 0);
            text.Children.Add(d);
        }
        if (control is not null && !below)
        {
            control.VerticalAlignment = VerticalAlignment.Center;
            control.Margin = new Thickness(16, 0, 0, 0);
            DockPanel.SetDock(control, Dock.Right);
            g.Children.Add(control);
            if (AutomationProperties.GetName(control) is "" or null) AutomationProperties.SetName(control, label);
        }
        g.Children.Add(text);
        if (card.Children.Count > 0) card.Children.Add(new Border { Height = 1, Background = Theme.GlassStroke });
        card.Children.Add(g);
        if (control is not null && below)
        {
            control.Margin = new Thickness(0, 0, 0, 10);
            card.Children.Add(control);
            if (AutomationProperties.GetName(control) is "" or null) AutomationProperties.SetName(control, label);
        }
        return g;
    }

    static ToggleSwitch SpeechToggle(bool on, Action<bool> set)
    {
        var t = new ToggleSwitch(on);
        t.Toggled += v => set(v);
        return t;
    }

    /// <summary>
    /// The shared "Speech recognition" choice (Accurate / Fast / Windows) and, for Accurate, its model; a choice that
    /// needs a download offers it at once.
    /// </summary>
    void BuildRecognitionChoice(StackPanel card)
    {
        var choices = SpeechRecognition.Choices;
        var engines = new ChoiceChips(choices.Select(c => c.Label).ToList(), Math.Max(0, choices.ToList().FindIndex(c => c.Engine == SpeechRecognition.Effective)));
        AutomationProperties.SetName(engines, "Speech recognition");
        var models = new ChoiceChips(Arctolite.Core.Speech.AsrCatalog.All.Select(m => m.Short).ToList(),
            Math.Max(0, Arctolite.Core.Speech.AsrCatalog.All.ToList().FindIndex(m => m.Key == SpeechRecognition.Model.Key)));
        AutomationProperties.SetName(models, "Speech recognition model");
        var modelNote = Ui.Text(SpeechRecognition.Model.Detail, 12.5, Theme.SubText, wrap: true);
        modelNote.Margin = new Thickness(0, 2, 0, 6);
        var modelBox = new StackPanel();
        modelBox.Children.Add(models);
        modelBox.Children.Add(modelNote);
        void Show() => modelBox.Visibility = SpeechRecognition.Effective == Arctolite.Core.Speech.SpeechEngine.Accurate ? Visibility.Visible : Visibility.Collapsed;
        async Task Pick(Arctolite.Core.Speech.SpeechEngine engine, string? model)
        {
            if (_dictation is not null || _voiceState != VoiceChatState.Off) { Toast("Stop listening first"); return; }
            var before = (SpeechRecognition.S.Engine, SpeechRecognition.S.Model);
            SpeechRecognition.Set(engine, model);
            modelNote.Text = SpeechRecognition.Model.Detail;
            Show();
            if (engine != Arctolite.Core.Speech.SpeechEngine.Windows && !SpeechRecognition.Ready(engine)
                && !await EnsureRecognitionAsync(engine, "Speech recognition", ""))
            {
                // Not downloaded: keep what worked before.
                SpeechRecognition.Set(before.Item1, before.Item2);
                modelNote.Text = SpeechRecognition.Model.Detail;
                engines.Select(Math.Max(0, choices.ToList().FindIndex(c => c.Engine == SpeechRecognition.Effective)), false);
                models.Select(Math.Max(0, Arctolite.Core.Speech.AsrCatalog.All.ToList().FindIndex(m => m.Key == SpeechRecognition.Model.Key)), false);
                Show();
            }
        }
        engines.SelectionChanged += i => _ = Pick(choices[i].Engine, null);
        models.SelectionChanged += i => _ = Pick(Arctolite.Core.Speech.SpeechEngine.Accurate, Arctolite.Core.Speech.AsrCatalog.All[i].Key);
        Show();
        SpeechLine(card, "Speech recognition", "Accurate understands far more than Fast, also in noise. Both work offline.", engines, below: true);
        card.Children.Add(modelBox);
    }

    /// <summary>Hook: the speech sections of the settings sheet (reading aloud, speaking, voice chat).</summary>
    void BuildSpeechSettings(StackPanel body, Action<bool?> done)
    {
        // Reading aloud
        var read = SpeechSection(body, "Reading aloud", "Windows voices are part of Windows: nothing to download. Natural voices (Piper) sound more human and run on this PC; each is a one-time download of about 60 MB.");
        var voices = new StackPanel();
        var pitchLine = new StackPanel();
        void RenderVoices()
        {
            voices.Children.Clear();
            if (!Prefs.VoiceChosen)
            {
                var (kind, key) = AIVoice.Effective(Prefs);
                voices.Children.Add(Ui.Text(kind != Arctolite.Core.Speech.VoiceKind.Windows
                    ? $"Reads with {AIVoice.Name(Prefs)}, the natural voice you downloaded or picked last (in Arctolite AI, Bible or Translate). Pick or download another one in any app and it's used here too."
                    : "Reads with your Windows voice: no natural voice is downloaded yet. Download one (Joe is recommended for English) here, in Bible or in Translate, and every app reads with it.",
                    13.5, Theme.SubText, wrap: true));
                voices.Children.Add(MoreVoicesButton());
                return;
            }
            if (!UsePiper)
            {
                var all = WindowsVoices.All;
                if (all.Count == 0)
                {
                    voices.Children.Add(Ui.Text("No Windows voices are installed. Add one in Windows Settings › Time & language › Speech, or use the natural voices.", 13.5, Theme.SubText, wrap: true));
                    return;
                }
                var shown = all.Take(12).ToList();
                var id = string.IsNullOrEmpty(Prefs.WindowsVoice) ? WindowsVoices.DefaultId : Prefs.WindowsVoice;
                int sel = Math.Max(0, shown.FindIndex(v => v.Id == id));
                var chips = new ChoiceChips(shown.Select(v => $"{v.Name} ({v.Language})").ToArray(), sel);
                AutomationProperties.SetName(chips, "Windows voice");
                chips.SelectionChanged += i => { Prefs.WindowsVoice = shown[i].Id; ApplySpeechPrefs(); };
                voices.Children.Add(chips);
                return;
            }
            if (VoiceKindNow == Arctolite.Core.Speech.VoiceKind.Kokoro)
            {
                var all = Arctolite.Core.Speech.KokoroCatalog.All;
                int sel = Math.Max(0, all.ToList().FindIndex(v => v.Key == PiperKey));
                var chips = new ChoiceChips(all.Select(v => $"{v.Name} ({(v.British ? "UK" : "US")}, {v.Grade})").ToArray(), sel);
                AutomationProperties.SetName(chips, "HD voice");
                chips.SelectionChanged += i =>
                {
                    Prefs.KokoroVoice = all[i].Key;
                    if (SpeechAssets.KokoroReady) VoiceLibrary.Remember(all[i].Id);
                    ApplySpeechPrefs();
                };
                voices.Children.Add(chips);
                voices.Children.Add(Ui.Text(SpeechAssets.KokoroReady ? "Downloaded. Grades are Kokoro's own (A is best)."
                    : SpeechAssets.KokoroSupported ? $"One download for every HD voice: {Bytes(SpeechAssets.KokoroDownloadSize)}. \"Hear it\" downloads it." : "The HD voices need an x64 or ARM64 PC.",
                    12.5, Theme.SubText, wrap: true));
                voices.Children.Add(MoreVoicesButton());
                return;
            }
            var current = SpeechAssets.FindVoice(Prefs.Voice).Key;
            // English voices here (and the chosen one), recommended first; every language, with samples, is in the shared voice chooser.
            var english = Arctolite.Core.Speech.VoiceCatalog.ForLanguage("en").Select(n => n.Key).ToList();
            foreach (var v in SpeechAssets.VoiceList.Where(v => v.Key == current || english.Contains(v.Key))
                         .OrderBy(v => english.IndexOf(v.Key) is var i && i < 0 ? int.MaxValue : i))
            {
                var voice = v;
                bool on = v.Key == current;
                bool have = SpeechAssets.Voice(v.Key).IsReady;
                var g = new DockPanel();
                var check = Ui.Icon(on ? Glyph.Check : "", 16, P.AccentText);
                check.Width = 24;
                DockPanel.SetDock(check, Dock.Left);
                g.Children.Add(check);
                var size = Ui.Text(have ? "Downloaded" : Bytes(v.OnnxSize + v.JsonSize), 12.5, Theme.SubText);
                DockPanel.SetDock(size, Dock.Right);
                size.Margin = new Thickness(12, 0, 0, 0);
                g.Children.Add(size);
                var names = new StackPanel { Margin = new Thickness(8, 0, 0, 0) };
                bool recommended = Arctolite.Core.Speech.VoiceCatalog.RecommendedKey("en") == v.Key;
                names.Children.Add(Ui.Text($"{v.Name} · {v.Accent}, {v.Gender}" + (recommended ? " · Recommended" : ""), 14.5, Theme.Text, FontWeights.SemiBold));
                var lic = Ui.Text(v.License, 12.5, v.Commercial ? Theme.SubText : new SolidColorBrush(Color.FromRgb(0xFF, 0x9F, 0x0A)), wrap: true);
                names.Children.Add(lic);
                g.Children.Add(names);
                var row = new GlassButton(null) { HorizontalContentAlignmentLeft = true, Padding = new Thickness(10, 8, 12, 8), MinHeight = 56, Margin = new Thickness(0, 0, 0, 6) };
                row.Child = g;
                row.SetRest(on ? Theme.AccentSoft : Brushes.Transparent);
                AutomationProperties.SetName(row, $"{v.Name}, {v.Accent}, {v.Gender}. {v.License}." + (on ? " Selected." : "") + (have ? " Downloaded." : ""));
                row.Click += () =>
                {
                    Prefs.Voice = voice.Key;
                    if (SpeechAssets.Piper.IsReady && SpeechAssets.Voice(voice.Key).IsReady) VoiceLibrary.Remember(Arctolite.Core.Speech.VoiceOption.PiperId(voice.Key));
                    ApplySpeechPrefs();
                    RenderVoices();
                };
                voices.Children.Add(row);
            }
            voices.Children.Add(MoreVoicesButton());
        }
        GlassButton MoreVoicesButton()
        {
            var more = new GlassButton(Glyph.Globe, "Samples, more voices and languages…") { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 0) };
            more.Click += async () =>
            {
                var key = Prefs.VoiceChosen ? SpeechAssets.FindVoice(Prefs.Voice).Key : VoiceKindNow == Arctolite.Core.Speech.VoiceKind.Piper ? PiperKey : SpeechAssets.FindVoice(Prefs.Voice).Key;
                var lang = SpeechAssets.FindVoice(key).Locale.Split('_')[0];
                var chosen = new Dictionary<string, string> { [lang] = VoiceKindNow == Arctolite.Core.Speech.VoiceKind.Kokoro
                    ? Arctolite.Core.Speech.VoiceOption.KokoroId(PiperKey) : Arctolite.Core.Speech.VoiceOption.PiperId(key) };
                var before = chosen.ToDictionary(k => k.Key, k => k.Value);
                await Arctolite.UI.Voices.VoicePicker.ShowAsync(Sheets, lang, chosen, Prefs.SpeechSpeed, v => Prefs.SpeechSpeed = v, ApplySpeechPrefs,
                    m => Toast(m), naturalOnly: true);
                // (The picker remembers a picked or downloaded voice for every app; Automatic follows that.)
                var picked = chosen.FirstOrDefault(k => !before.TryGetValue(k.Key, out var b) || b != k.Value).Value;
                if (Prefs.VoiceChosen && picked is not null && picked.StartsWith(Arctolite.Core.Speech.VoiceOption.PiperPrefix, StringComparison.Ordinal))
                { Prefs.Voice = picked[Arctolite.Core.Speech.VoiceOption.PiperPrefix.Length..]; Prefs.VoiceEngine = "Piper"; }
                else if (Prefs.VoiceChosen && Arctolite.Core.Speech.KokoroCatalog.FromId(picked) is { } hd)
                { Prefs.KokoroVoice = hd.Key; Prefs.VoiceEngine = "Kokoro"; }
                ApplySpeechPrefs();
                RenderVoices();
            };
            return more;
        }
        var engine = new ChoiceChips(new[] { "Automatic", "Windows voices", "Natural voices (Piper)", "Natural HD (Kokoro)" },
            !Prefs.VoiceChosen ? 0 : VoiceKindNow switch { Arctolite.Core.Speech.VoiceKind.Piper => 2, Arctolite.Core.Speech.VoiceKind.Kokoro => 3, _ => 1 });
        AutomationProperties.SetHelpText(engine, "Automatic reads with the natural voice you downloaded in any Arctolite app, or a Windows voice when there's none.");
        engine.SelectionChanged += i =>
        {
            Prefs.VoiceChosen = i > 0;
            if (i > 0) Prefs.VoiceEngine = i switch { 2 => "Piper", 3 => "Kokoro", _ => "Windows" };
            ApplySpeechPrefs();
            RenderVoices();
            pitchLine.Visibility = UsePiper ? Visibility.Collapsed : Visibility.Visible;
        };
        SpeechLine(read, "Voice engine", null, engine, below: true);
        RenderVoices();
        SpeechLine(read, "Voice", null, voices, below: true);

        var speedLabel = Ui.Text($"{Prefs.SpeechSpeed:0.0}×", 13.5, Theme.SubText);
        var speed = new GlassSlider(0.7, 1.8, Prefs.SpeechSpeed, 0.1) { Width = 220 };
        AutomationProperties.SetName(speed, "Reading speed");
        speed.ValueChanged += v => speedLabel.Text = $"{v:0.0}×";
        speed.Committed += v => { Prefs.SpeechSpeed = Math.Round(v, 1); ApplySpeechPrefs(); };
        var speedRow = new StackPanel { Orientation = Orientation.Horizontal };
        speedRow.Children.Add(speed);
        speedLabel.Margin = new Thickness(12, 0, 0, 0);
        speedRow.Children.Add(speedLabel);
        SpeechLine(read, "Speed", null, speedRow);

        var pitchLabel = Ui.Text($"{Prefs.SpeechPitch:0.0}", 13.5, Theme.SubText);
        var pitch = new GlassSlider(0.5, 1.5, Prefs.SpeechPitch, 0.1) { Width = 220 };
        AutomationProperties.SetName(pitch, "Pitch");
        pitch.ValueChanged += v => pitchLabel.Text = $"{v:0.0}";
        pitch.Committed += v => { Prefs.SpeechPitch = Math.Round(v, 1); ApplySpeechPrefs(); };
        var pitchRow = new StackPanel { Orientation = Orientation.Horizontal };
        pitchRow.Children.Add(pitch);
        pitchLabel.Margin = new Thickness(12, 0, 0, 0);
        pitchRow.Children.Add(pitchLabel);
        var pitchCard = new StackPanel();
        SpeechLine(pitchCard, "Pitch", "Windows voices only.", pitchRow);
        pitchLine.Children.Add(new Border { Height = 1, Background = Theme.GlassStroke });
        pitchLine.Children.Add(pitchCard);
        read.Children.Add(pitchLine);
        pitchLine.Visibility = UsePiper ? Visibility.Collapsed : Visibility.Visible;

        var sample = new GlassButton("", "Hear it");
        sample.Click += async () =>
        {
            if (!await EnsureVoiceAsync()) return;
            ConfigureSpeaker();
            RenderVoices();
            var name = AIVoice.Name(Prefs);
            _speaker.SpeakAll($"Hello! This is {name}. Answers will sound like this.", "sample");
        };
        SpeechLine(read, "Try the voice", null, sample);
        ToggleSwitch? autoRead = null;
        autoRead = SpeechToggle(Prefs.AutoReadAnswers, async v =>
        {
            if (v && !VoiceReadyNow && !await EnsureVoiceAsync()) { autoRead!.IsOn = false; return; }
            Prefs.AutoReadAnswers = v;
            RenderVoices();
        });
        SpeechLine(read, "Read answers aloud", "Each answer is read as it's written, starting with its first sentence.", autoRead);

        // Speaking
        var talk = SpeechSection(body, "Speaking to Arctolite AI", SpeechRecognition.Explain + " The choice is shared by every Arctolite app that listens. Tap the microphone to speak, or hold it and let go to send.");
        BuildRecognitionChoice(talk);
        SpeechLine(talk, "Send when I stop speaking", "Off: the words stay in the box so you can check them.", SpeechToggle(Prefs.SendAfterDictation, v => Prefs.SendAfterDictation = v));

        // Voice chat
        var chat = SpeechSection(body, "Voice chat", "A spoken conversation in this chat: ask, hear the answer while it's written, and ask again. The microphone is only on while voice chat (or the wake phrase) is on.");
        var start = new GlassButton("", "Start voice chat", accent: true);
        start.Click += () => { done(true); Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => _ = StartVoiceChat()); };
        SpeechLine(chat, "Talk with Arctolite AI", "Ctrl+Shift+V. Say \"goodbye\" or press Esc to end.", start);
        var pauses = new[] { 500, 800, 1200, 2000 };
        int pi = Array.IndexOf(pauses, Prefs.VoiceChatPauseMs);
        var pauseChips = new ChoiceChips(new[] { "0.5 s", "0.8 s", "1.2 s", "2 s" }, pi < 0 ? 1 : pi);
        AutomationProperties.SetName(pauseChips, "Pause that ends a question");
        pauseChips.SelectionChanged += i => Prefs.VoiceChatPauseMs = pauses[i];
        SpeechLine(chat, "Pause that ends a question", "How long you're quiet before it answers. Longer if it cuts you off.", pauseChips, below: true);
        SpeechLine(chat, "Interrupt by talking", "Talking over the answer stops it and listens. Use with headphones: through speakers the voice can interrupt itself.",
            SpeechToggle(Prefs.InterruptByTalking, v => { Prefs.InterruptByTalking = v; if (_voiceListener is { } l) l.BargeInEnabled = v; }));
        ToggleSwitch? wakeToggle = null;
        wakeToggle = SpeechToggle(Prefs.WakePhrase, async v =>
        {
            if (v && SpeechAssets.VoskSupported && !(SpeechAssets.VoskRuntime.IsReady && SpeechAssets.VoskModel.IsReady))
            {
                var parts = new[] { SpeechAssets.VoskRuntime, SpeechAssets.VoskModel };
                if (!await DownloadSpeech("Wake phrase", $"Listens for \"{WakePhrase.Display}\" on this PC while Arctolite AI is open. Speech recognition (Vosk) is downloaded once.", parts))
                {
                    wakeToggle!.IsOn = false;
                    return;
                }
            }
            Prefs.WakePhrase = v;
            await UpdateWakeAsync();
        });
        SpeechLine(chat, $"Say \"{WakePhrase.Display}\"", "Starts voice chat hands-free while this window is open (never when it's closed). The microphone stays on, shown by a badge at the top; nothing leaves this PC.", wakeToggle);

        // Files
        var files = SpeechSection(body, "Speech files");
        long speechBytes = SpeechAssets.BytesOnDisk();
        bool canDelete = speechBytes > 0 && _dictation is null && _voiceState == VoiceChatState.Off;
        var delSpeech = new GlassButton(Glyph.Delete, "Delete") { IsEnabled = canDelete, Opacity = canDelete ? 1 : 0.4 };
        SpeechLine(files, "Downloaded speech files", _dictation is not null || _voiceState != VoiceChatState.Off ? "In use: stop listening first" : speechBytes > 0 ? Bytes(speechBytes) + " on this PC" : "Nothing downloaded", delSpeech);
        delSpeech.Click += async () =>
        {
            if (!delSpeech.IsEnabled) return;
            delSpeech.IsEnabled = false;
            delSpeech.Opacity = 0.4;
            try
            {
                // Nothing may be using the files: stop listening, the wake phrase and reading aloud, and wait until they've ended.
                _dictation?.Stop();
                _dictationCts?.Cancel();
                if (_listening is { } l) { try { await Task.WhenAny(l, Task.Delay(5000)); } catch { } }
                bool wake = Prefs.WakePhrase;
                Prefs.WakePhrase = false;
                await UpdateWakeAsync();
                Prefs.WakePhrase = wake && !SpeechAssets.VoskSupported;
                await _speaker.StopAsync();
                if (_listening is { IsCompleted: false }) { Toast("Speech is still in use. Try again in a moment."); delSpeech.IsEnabled = true; delSpeech.Opacity = 1; return; }
                VoskDictation.Unload();
                bool all = await Task.Run(SpeechAssets.DeleteAll);
                RenderVoices();
                Toast(all ? "Speech files deleted" : "Speech files deleted. The rest is removed the next time Arctolite AI opens.");
            }
            catch (Exception ex) { Log.Warn("Speech delete: " + ex); Toast("Couldn't delete the speech files: " + ex.Message); }
        };
    }
}
