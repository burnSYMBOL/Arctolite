using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Arctolite.Core.Apps.Translate;
using Arctolite.Services;
using Arctolite.UI.Voices;
using Arctolite.UI.Apps.AI;

namespace Arctolite.UI.Apps.Translate;

/// <summary>The Translate tab: two language pills with a swap button, the text, and its live translation.</summary>
public sealed partial class TranslateWindow
{
    readonly Grid _textPage = new();
    readonly Grid _cards = new();
    Border _inCard = null!, _outCard = null!;
    TextBox _input = null!, _output = null!;
    TextBlock _placeholder = null!, _count = null!, _status = null!, _outPlaceholder = null!;
    GlassButton _fromPill = null!, _toPill = null!, _swap = null!, _statusButton = null!, _speakOut = null!, _speakIn = null!, _star = null!, _micIn = null!;
    readonly StackPanel _inTools = new() { Orientation = Orientation.Horizontal }, _outTools = new() { Orientation = Orientation.Horizontal };
    readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(350) };
    readonly DispatcherTimer _historyTimer = new() { Interval = TimeSpan.FromSeconds(2.5) };

    /// <summary>What the output shows: the text, languages and result it was made from.</summary>
    (string text, string from, string to, string result)? _shown;
    bool _translating, _again, _waiting;
    string? _detected;
    HistoryEntry? _lastEntry;
    IDictation? _inputDictation;

    void BuildTextPage()
    {
        _textPage.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _textPage.RowDefinitions.Add(new RowDefinition());
        _textPage.Margin = new Thickness(20, 0, 20, 12);

        var bar = new Grid { Margin = new Thickness(0, 0, 0, 12), MaxWidth = 1100 };
        bar.ColumnDefinitions.Add(new ColumnDefinition());
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bar.ColumnDefinitions.Add(new ColumnDefinition());
        _fromPill = LanguagePill(() => _ = PickFrom(), "From");
        _toPill = LanguagePill(() => _ = PickTo(), "To");
        _swap = Tool("", "Swap languages", Swap, 52);
        _swap.Margin = new Thickness(10, 0, 10, 0);
        Grid.SetColumn(_swap, 1);
        Grid.SetColumn(_toPill, 2);
        bar.Children.Add(_fromPill);
        bar.Children.Add(_swap);
        bar.Children.Add(_toPill);
        _textPage.Children.Add(bar);

        // Input card.
        _input = BigTextBox(readOnly: false);
        _input.TextChanged += (_, _) => { _placeholder.Visibility = _input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; UpdateOutputPlaceholder(); UpdateCount(); TranslateSoon(); };
        _placeholder = Ui.Text("Enter text", S.TextSize, P.SubText);
        _placeholder.IsHitTestVisible = false;
        _placeholder.Margin = new Thickness(4, 2, 0, 0);
        _count = Ui.Text("", 13, P.SubText);
        _count.VerticalAlignment = VerticalAlignment.Center;
        _micIn = Tool(Glyph.Mic, "Speak the text", () => _ = DictateInput());
        _speakIn = Tool(Glyph.Volume, "Read the text aloud", () => SpeakSide(input: true));
        _inTools.Children.Add(_micIn);
        _inTools.Children.Add(_speakIn);
        _inTools.Children.Add(Tool("", "Paste", Paste));
        _inTools.Children.Add(Tool("", "Translate a photo", () => _ = PickPhoto()));
        _inTools.Children.Add(Tool("\uE722", "Camera: translate what the camera sees", OpenCamera));
        _inTools.Children.Add(Tool(Glyph.Monitor, "Translate part of the screen or a screenshot", () => _ = ScreenMenu()));
        _inTools.Children.Add(Tool(Glyph.Document, "Translate a document (PDF or Word)", () => _ = TranslateDocument()));
        _inTools.Children.Add(Tool(Glyph.Close, "Clear", () => { CommitHistory(); _input.Clear(); _input.Focus(); }));
        _inCard = CardWith(new UIElement[] { _placeholder, _input }, _inTools, _count, null);

        // Output card.
        _output = BigTextBox(readOnly: true);
        _output.Foreground = P.AccentInk;
        _outPlaceholder = Ui.Text("The translation appears here", S.TextSize, P.SubText);
        _outPlaceholder.IsHitTestVisible = false;
        _outPlaceholder.Margin = new Thickness(4, 2, 0, 0);
        _status = Ui.Text("", 14, P.SubText, wrap: true);
        _status.VerticalAlignment = VerticalAlignment.Center;
        _statusButton = new GlassButton(Glyph.Download, "Download", accent: true) { Visibility = Visibility.Collapsed, Margin = new Thickness(10, 0, 0, 0), Height = 44 };
        _statusButton.Click += () => _statusAction?.Invoke();
        var statusRow = new DockPanel { Margin = new Thickness(0, 0, 0, 8), Visibility = Visibility.Collapsed };
        DockPanel.SetDock(_statusButton, Dock.Right);
        statusRow.Children.Add(_statusButton);
        statusRow.Children.Add(_status);
        _speakOut = Tool(Glyph.Volume, "Read the translation aloud", () => SpeakSide(input: false));
        _star = Tool(Glyph.Star, "Save to favourites", ToggleStar);
        _outTools.Children.Add(_speakOut);
        _outTools.Children.Add(Tool(Glyph.Copy, "Copy the translation", () => { CommitHistory(); Copy(_output.Text); }));
        _outTools.Children.Add(Tool("", "Share the translation", () => { CommitHistory(); Share(TranslateLanguages.Name(S.To), _output.Text); }));
        _outTools.Children.Add(_star);
        _outCard = CardWith(new UIElement[] { _outPlaceholder, _output }, _outTools, null, statusRow);

        _cards.Children.Add(_inCard);
        _cards.Children.Add(_outCard);
        Grid.SetRow(_cards, 1);
        _textPage.Children.Add(_cards);
        _textPage.SizeChanged += (_, _) => LayoutCards();
        LayoutCards();

        _debounce.Tick += (_, _) => { _debounce.Stop(); _ = RunTranslation(); };
        _historyTimer.Tick += (_, _) => { _historyTimer.Stop(); CommitHistory(); };
        RecolourText();
    }

    Border CardWith(UIElement[] body, StackPanel tools, UIElement? right, UIElement? top)
    {
        var g = new Grid();
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        g.RowDefinitions.Add(new RowDefinition());
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        if (top is not null) g.Children.Add(top);
        var text = new Grid();
        foreach (var b in body) text.Children.Add(b);
        Grid.SetRow(text, 1);
        g.Children.Add(text);
        var foot = new DockPanel { Margin = new Thickness(-6, 8, 0, -6) };
        if (right is not null) { DockPanel.SetDock(right, Dock.Right); foot.Children.Add(right); }
        foot.Children.Add(tools);
        Grid.SetRow(foot, 2);
        g.Children.Add(foot);
        return new Border { CornerRadius = new CornerRadius(22), Padding = new Thickness(20, 16, 16, 12), Child = g };
    }

    /// <summary>Side by side when the window is wide, one above the other when it's narrow (a tablet held upright).</summary>
    void LayoutCards()
    {
        bool wide = _textPage.ActualWidth > 820;
        _cards.RowDefinitions.Clear();
        _cards.ColumnDefinitions.Clear();
        if (wide)
        {
            _cards.ColumnDefinitions.Add(new ColumnDefinition());
            _cards.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetRow(_inCard, 0); Grid.SetColumn(_inCard, 0);
            Grid.SetRow(_outCard, 0); Grid.SetColumn(_outCard, 1);
            _inCard.Margin = new Thickness(0, 0, 8, 0);
            _outCard.Margin = new Thickness(8, 0, 0, 0);
        }
        else
        {
            _cards.RowDefinitions.Add(new RowDefinition());
            _cards.RowDefinitions.Add(new RowDefinition());
            Grid.SetRow(_inCard, 0); Grid.SetColumn(_inCard, 0);
            Grid.SetRow(_outCard, 1); Grid.SetColumn(_outCard, 0);
            _inCard.Margin = new Thickness(0, 0, 0, 8);
            _outCard.Margin = new Thickness(0, 8, 0, 0);
        }
    }

    void RecolourText()
    {
        _inCard.Background = P.Card;
        _outCard.Background = P.Card;
        foreach (var t in new[] { _input, _output })
        {
            t.FontSize = Theme.Fs(S.TextSize);
            t.CaretBrush = P.Text;
        }
        _input.Foreground = P.Text;
        _output.Foreground = P.AccentInk /* the shared, live accent ink */;
        _placeholder.FontSize = _outPlaceholder.FontSize = Theme.Fs(S.TextSize);
        _placeholder.Foreground = _outPlaceholder.Foreground = _count.Foreground = _status.Foreground = P.SubText;
        foreach (var b in _inTools.Children.OfType<GlassButton>().Concat(_outTools.Children.OfType<GlassButton>()).Append(_swap)) b.SetForeground(P.Text);
        _fromPill.SetRest(P.Card);
        _toPill.SetRest(P.Card);
        UpdateLanguageButtons();
    }

    void UpdateCount() => _count.Text = _input.Text.Length == 0 ? "" : _input.Text.Length.ToString("N0", CultureInfo.CurrentCulture) + " / " + TranslateHistory.MaxText.ToString("N0", CultureInfo.CurrentCulture);

    void UpdateLanguageButtons()
    {
        if (_fromPill is null) return;
        SetPill(_fromPill, S.From, S.From == TranslateApp.Detect && _detected is not null ? TranslateLanguages.Name(_detected) : null);
        SetPill(_toPill, S.To);
        _fromPill.SetForeground(P.Text);
        _toPill.SetForeground(P.Text);
    }

    // ───────── languages ─────────

    async Task PickFrom()
    {
        var code = await PickLanguage("Translate from", S.From, allowDetect: true, source: true);
        if (code is null || code == S.From) return;
        CommitHistory();
        if (code == S.To && code != TranslateApp.Detect) S.To = S.From == TranslateApp.Detect ? (_detected ?? TranslateApp.HomeLanguage) : S.From;
        S.From = code;
        TranslateApp.Remember(code);
        TranslateApp.SaveSettings();
        UpdateLanguageButtons();
        TranslateSoon(immediately: true);
    }

    async Task PickTo()
    {
        var code = await PickLanguage("Translate into", S.To, allowDetect: false, source: false);
        if (code is null || code == S.To) return;
        CommitHistory();
        if (code == S.From) S.From = S.To;
        S.To = code;
        TranslateApp.Remember(code);
        TranslateApp.SaveSettings();
        UpdateLanguageButtons();
        TranslateSoon(immediately: true);
    }

    /// <summary>Swaps the languages and puts the translation in as the text (like Google Translate).</summary>
    void Swap()
    {
        CommitHistory();
        var from = S.From == TranslateApp.Detect ? _detected : S.From;
        if (from is null) { Toast("Type something first, or pick the language it's in."); return; }
        var result = _output.Text;
        S.From = S.To;
        S.To = from;
        TranslateApp.SaveSettings();
        UpdateLanguageButtons();
        if (result.Length > 0 && _shown is not null) { _input.Text = result; _input.CaretIndex = result.Length; }
        TranslateSoon(immediately: true);
    }

    // ───────── translating ─────────

    Action? _statusAction;

    void SetStatus(string text, string? button = null, Action? act = null, string glyph = "")
    {
        _status.Text = text;
        if (_status.Parent is FrameworkElement row) row.Visibility = text.Length > 0 || button is not null ? Visibility.Visible : Visibility.Collapsed;
        _statusAction = act;
        _statusButton.Visibility = button is null ? Visibility.Collapsed : Visibility.Visible;
        if (button is not null) { _statusButton.Text = button; _statusButton.GlyphText = glyph; }
    }

    /// <param name="onlyIfWaiting">Only when the last try was waiting for a download (the model list changed).</param>
    void TranslateSoon(bool immediately = false, bool onlyIfWaiting = false)
    {
        if (onlyIfWaiting && !_waiting) { ShowDownloadProgress(); return; }
        _debounce.Stop();
        if (immediately) _ = RunTranslation();
        else _debounce.Start();
    }

    /// <summary>The source language to use: the chosen one, or the detected one (among languages that can be translated from).</summary>
    string? SourceFor(string text)
    {
        if (S.From != TranslateApp.Detect) return S.From;
        // Prefer a language whose models are downloaded (and English, which needs none) when it scores nearly as well.
        var installed = TranslateApp.Store.InstalledLanguages().Append(TranslateLanguages.Pivot).ToHashSet();
        var guess = LanguageDetector.DetectSource(text, TranslateApp.Catalog.IsEmpty ? null : TranslateApp.Catalog.Sources, installed, S.To);
        _detected = guess?.Code;
        UpdateLanguageButtons();
        return _detected;
    }

    /// <summary>Translates what's typed, one request at a time: while one runs, the newest text waits and runs next.</summary>
    async Task RunTranslation()
    {
        if (_translating) { _again = true; return; }
        _translating = true;
        try
        {
            do
            {
                _again = false;
                await TranslateOnce();
            }
            while (_again && IsLoaded);
        }
        finally { _translating = false; }
    }

    async Task TranslateOnce()
    {
        var text = _input.Text;
        _waiting = false;
        if (string.IsNullOrWhiteSpace(text))
        {
            _shown = null;
            _output.Text = "";
            UpdateOutputPlaceholder();
            _detected = null;
            UpdateLanguageButtons();
            SetStatus("");
            UpdateSpeakButtons();
            return;
        }
        var from = SourceFor(text);
        var to = S.To;
        if (from is null) { ClearOutput(); SetStatus("Couldn't tell which language this is. Choose it above."); return; }
        if (_shown is { } s && s.text == text && s.from == from && s.to == to) return;

        var catalog = TranslateApp.Catalog;
        if (from == to)
        {
            Show(text, from, to, text);
            SetStatus(S.From == TranslateApp.Detect ? "This looks like " + TranslateLanguages.Name(to) + " already. If it isn't, choose its language above." : "");
            return;
        }
        var plan = PairPlanner.Plan(catalog, from, to, TranslateApp.IsInstalled);
        if (plan.Problem == PlanProblem.NeedsDownload)
        {
            _waiting = true;
            ShowDownloadProgress(plan);
            return;
        }
        if (!plan.CanRun)
        {
            if (catalog.IsEmpty)
            {
                _waiting = true;
                if (TranslateApp.Refreshing) SetStatus("Getting the list of languages…");
                else SetStatus(TranslateApp.CatalogError ?? "Connect to the internet once to download languages.", "Try again", () => _ = TranslateApp.RefreshCatalog(force: true), Glyph.Refresh);
            }
            else SetStatus(plan.Message);
            ClearOutput();
            return;
        }
        var legs = plan.Legs.Select(l => TranslateApp.Store.Installed(l.Key)).ToList();
        if (legs.Any(l => l is null)) { _waiting = true; ShowDownloadProgress(plan); return; }
        if (_shown is null) SetStatus("Translating…");
        try
        {
            var result = await TranslateWithEngine(legs!, text);
            // Text typed meanwhile is translated next; this result still shows (it's close) unless the languages changed.
            if (S.To != to || (S.From != TranslateApp.Detect && S.From != from)) return;
            Show(text, from, to, result);
            SetStatus(plan.Pivots ? "Translated through English." : "");
            _historyTimer.Stop();
            _historyTimer.Start();
        }
        catch (Exception ex)
        {
            // Say what failed, and don't leave an older translation (or an empty box) looking like the answer.
            Log.Warn($"Translate {from}→{to} ({string.Join(", ", legs.Select(l => l!.Key + "@" + l.Version))}): {ex}");
            ClearOutput();
            var what = ex is TranslateEngineException or ObjectDisposedException ? ex.Message : ex.GetType().Name + ": " + ex.Message;
            SetStatus("Couldn't translate " + TranslateLanguages.Name(from) + " → " + TranslateLanguages.Name(to) + ". " + what, "Try again", () => { _shown = null; TranslateSoon(immediately: true); }, Glyph.Refresh);
        }
    }

    void Show(string text, string from, string to, string result)
    {
        _shown = (text, from, to, result);
        _output.Text = result;
        UpdateOutputPlaceholder();
        _star.GlyphText = Glyph.Star;
        _lastEntry = null;
        UpdateSpeakButtons();
    }

    /// <summary>The status line while a needed language is missing or downloading.</summary>
    void ShowDownloadProgress(TranslationPlan? plan = null)
    {
        if (plan is null)
        {
            var from = S.From == TranslateApp.Detect ? _detected : S.From;
            if (from is null || string.IsNullOrWhiteSpace(_input.Text)) return;
            plan = PairPlanner.Plan(TranslateApp.Catalog, from, S.To, TranslateApp.IsInstalled);
            if (plan.Problem != PlanProblem.NeedsDownload) return;
        }
        var running = plan.Missing.Select(TranslateApp.Downloading).FirstOrDefault(d => d is not null);
        if (running is not null)
        {
            SetStatus($"Downloading {TranslateLanguages.Name(running.Key)}… {running.Fraction:P0}", "Cancel", () => TranslateApp.CancelDownload(running.Key), Glyph.Close);
            return;
        }
        long size = plan.Missing.Sum(TranslateApp.Catalog.PackSize) + (TranslateApp.Store.EngineReady ? 0 : EnginePins.WasmSize + EnginePins.GlueSize);
        var missing = plan.Missing.ToList();
        SetStatus(plan.Message, "Download " + string.Join(" and ", missing.Select(TranslateLanguages.Name)) + " (" + TranslateApp.Size(size) + ")", () => _ = DownloadLanguages(missing));
        ClearOutput();
    }

    /// <summary>No result to show (the reason is in the status line).</summary>
    void ClearOutput()
    {
        _shown = null;
        _output.Text = "";
        UpdateOutputPlaceholder();
        UpdateSpeakButtons();
    }

    /// <summary>
    /// The greyed "Translation" hint shows only while nothing is typed: with text typed and no result, the status line
    /// says why, so the hint can never be mistaken for a translation.
    /// </summary>
    void UpdateOutputPlaceholder() =>
        _outPlaceholder.Visibility = _input.Text.Length == 0 && _output.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

    async Task DownloadLanguages(IReadOnlyList<string> codes)
    {
        foreach (var code in codes)
        {
            try
            {
                if (!await TranslateApp.DownloadLanguage(code)) return;
                Toast(TranslateLanguages.Name(code) + " is ready to use offline.");
            }
            catch (Exception ex)
            {
                Log.Warn("Translate download: " + ex.Message);
                Toast("Couldn't download " + TranslateLanguages.Name(code) + ": " + ex.Message);
                return;
            }
        }
        TranslateSoon(immediately: true);
    }

    // ───────── history, favourites ─────────

    /// <summary>Saves what's shown to the history (merging with the entry being typed).</summary>
    HistoryEntry? CommitHistory()
    {
        _historyTimer.Stop();
        if (_shown is not { } s || s.from == s.to || string.IsNullOrWhiteSpace(s.result)) return null;
        var e = TranslateApp.History.Add(s.from, s.to, s.text, s.result, DateTime.Now);
        _lastEntry = e;
        TranslateApp.SaveHistory();
        return e;
    }

    void ToggleStar()
    {
        var e = CommitHistory();
        if (e is null) return;
        bool fav = TranslateApp.History.ToggleFavourite(e.Id);
        TranslateApp.SaveHistory();
        _star.GlyphText = fav ? Glyph.StarFill : Glyph.Star;
        Toast(fav ? "Saved to favourites" : "Removed from favourites");
    }

    // ───────── speech, paste ─────────

    void SpeakSide(bool input)
    {
        var owner = input ? (object)_input : _output;
        if (_voice.IsSpeaking && _voice.Owner == owner) { _voice.Stop(); return; }
        if (!input) CommitHistory();
        var text = input ? _input.Text : _output.Text;
        var lang = input ? (S.From == TranslateApp.Detect ? _detected : S.From) : S.To;
        if (lang is null || string.IsNullOrWhiteSpace(text)) return;
        Say(text, lang, owner);
    }

    async Task AskVoiceThenSay(string text, string lang, object owner)
    {
        await VoiceFirstUse.AskAsync(Sheets, TranslateLanguages.SpeechTag(lang));
        Say(text, lang, owner, ask: false);
    }

    /// <summary>
    /// Reads text aloud in a language with the voice for it. With no voice, offers the natural voice for the language
    /// (the voice chooser: sample, download with progress, cancel); reading with an older Windows voice, offers it once.
    /// </summary>
    void Say(string text, string lang, object owner) => Say(text, lang, owner, ask: true);

    void Say(string text, string lang, object owner, bool ask)
    {
        // The first reading with no natural voice for the language: offer one first (3.7).
        if (ask && VoiceLibrary.ShouldAskFirstUse(TranslateLanguages.SpeechTag(lang)))
        {
            _ = AskVoiceThenSay(text, lang, owner);
            return;
        }
        if (_voice.Speak(text, lang, owner) is { } problem)
        {
            if (TranslateVoice.Offer(lang, onlyWhenSilent: true) is { } v) Toast(problem, "Get " + v.Name, () => _ = PickVoices(lang, () => _voice.Speak(text, lang, owner)));
            else Toast(problem, "Settings", () => OpenSpeechSettings());
            return;
        }
        if (TranslateVoice.Offer(lang, onlyWhenSilent: false) is { } up)
        {
            S.NaturalVoiceOffered.Add(VoiceLibrary.LanguageKey(TranslateLanguages.SpeechTag(lang)));
            TranslateApp.SaveSettings();
            Toast($"Want a more human-sounding {TranslateLanguages.Name(lang)} voice? Try {up.Name} ({VoiceLibrary.Size(VoiceLibrary.DownloadSize(up.Key))}).", "Voices", () => _ = PickVoices(lang));
        }
    }

    /// <summary>The shared voice chooser for a language; <paramref name="then"/> runs after it closes when the language has a voice.</summary>
    async Task PickVoices(string lang, Action? then = null)
    {
        _voice.Stop();
        await VoicePicker.ShowAsync(Sheets, TranslateLanguages.SpeechTag(lang), S.Voices, S.SpeechRate, r => S.SpeechRate = r, TranslateApp.SaveSettings, m => Toast(m));
        TranslateApp.SaveSettings();
        if (_tab == 3) RefreshLanguagesPage();
        if (then is not null && TranslateVoice.CanSpeak(lang)) then();
    }

    void UpdateSpeakButtons()
    {
        if (_speakOut is null) return;
        _speakOut.GlyphText = _voice.IsSpeaking && _voice.Owner == _output ? "" : Glyph.Volume;
        _speakIn.GlyphText = _voice.IsSpeaking && _voice.Owner == _input ? "" : Glyph.Volume;
    }

    static void OpenSpeechSettings()
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:speech") { UseShellExecute = true }); } catch { }
    }

    void Paste()
    {
        try
        {
            if (!Clipboard.ContainsText()) { Toast("There's no text to paste."); return; }
            var t = Clipboard.GetText();
            _input.SelectedText = t;
            _input.CaretIndex = _input.SelectionStart + _input.SelectionLength;
            _input.SelectionLength = 0;
            _input.Focus();
        }
        catch (Exception ex) { Toast("Couldn't paste: " + ex.Message); }
    }

    /// <summary>Speech to text into the input box, in the source language.</summary>
    async Task DictateInput()
    {
        if (_inputDictation is not null) { _inputDictation.Stop(); return; }
        var lang = S.From == TranslateApp.Detect ? (_detected ?? TranslateApp.HomeLanguage) : S.From;
        var d = await EnsureDictation(lang);
        if (d is null) return;
        _inputDictation = d;
        _micIn.SetAccent(true);
        _micIn.GlyphText = "";
        var before = _input.Text.Length > 0 && !_input.Text.EndsWith(' ') && !_input.Text.EndsWith('\n') ? _input.Text + " " : _input.Text;
        d.Partial += p => Dispatcher.BeginInvoke(() => { if (_inputDictation == d) _input.Text = before + p; });
        try
        {
            var heard = await d.ListenAsync(CancellationToken.None);
            if (heard.Length > 0) _input.Text = before + heard;
            _input.CaretIndex = _input.Text.Length;
        }
        catch (Exception ex) { Toast(ex.Message); }
        finally
        {
            _inputDictation = null;
            _micIn.SetAccent(false);
            _micIn.GlyphText = Glyph.Mic;
            _micIn.SetForeground(P.Text);
        }
    }

    /// <summary>
    /// A listener for <paramref name="lang"/>, offering to download Vosk and the language's speech model when that's
    /// what's missing. Null (with a message shown) when this PC can't listen to it.
    /// </summary>
    async Task<IDictation?> EnsureDictation(string lang)
    {
        var engine = TranslateVoice.ListenerFor(lang);
        if (engine == ListenEngine.VoskNeedsDownload)
        {
            var size = TranslateVoice.SpeechDownloadSize(lang);
            if (TranslateApp.Downloading("speech:" + lang) is not null) { Toast("The " + TranslateLanguages.Name(lang) + " speech model is still downloading."); return null; }
            if (!await Sheets.Confirm("Listen in " + TranslateLanguages.Name(lang) + "?",
                $"Speech recognition for {TranslateLanguages.Name(lang)} works offline with a Vosk speech model ({TranslateApp.Size(size)} download, Apache-2.0). Download it now?", "Download")) return null;
            try
            {
                if (!await TranslateApp.DownloadSpeech(lang)) return null;
            }
            catch (Exception ex) { Toast("Couldn't download the speech model: " + ex.Message); return null; }
        }
        else if (engine == ListenEngine.None)
        {
            Toast($"This PC can't listen in {TranslateLanguages.Name(lang)} yet. Add its speech pack in Windows Settings › Time & language › Language & region.", "Settings", () =>
            {
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:regionlanguage") { UseShellExecute = true }); } catch { }
            });
            return null;
        }
        try { return TranslateVoice.Dictation(lang); }
        catch (Exception ex) { Toast(ex.Message); return null; }
    }
}
