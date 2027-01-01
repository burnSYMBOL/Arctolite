using Avalonia.Input.Platform;
using Arctolite.UI.Apps.Calendar;
using System.Globalization;
using Arctolite.Core.Apps.Translate;
using Arctolite.Services;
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
    readonly WrapPanel _inTools = new(), _outTools = new();
    DockPanel _statusRow = null!;
    string In => _input.Text ?? "";
    string Out => _output.Text ?? "";
    readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(350) };
    readonly DispatcherTimer _historyTimer = new() { Interval = TimeSpan.FromSeconds(2.5) };

    /// <summary>What the output shows: the text, languages and result it was made from.</summary>
    (string text, string from, string to, string result)? _shown;
    bool _translating, _again, _waiting;
    string? _detected;
    HistoryEntry? _lastEntry;
    Dictation? _inputDictation;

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
        _swap = Tool("\uE8AB", "Swap languages", Swap, 44);
        _swap.Margin = new Thickness(6, 0, 6, 0);
        Grid.SetColumn(_swap, 1);
        Grid.SetColumn(_toPill, 2);
        bar.Children.Add(_fromPill);
        bar.Children.Add(_swap);
        bar.Children.Add(_toPill);
        _textPage.Children.Add(bar);

        // Input card.
        _input = BigTextBox(readOnly: false);
        AutomationProperties.SetName(_input, "Text to translate");
        _input.PastingFromClipboard += (_, e) => { e.Handled = true; _ = PasteAnything(quiet: true); }; // a picture too
        _input.TextChanged += (_, _) => { _input.FlowDirection = TextFlow.Of(In); _placeholder.Visibility = In.Length == 0 ? Visibility.Visible : Visibility.Collapsed; UpdateOutputPlaceholder(); UpdateCount(); TranslateSoon(); };
        _placeholder = Ui.Text("Enter text", S.TextSize, P.SubText);
        _placeholder.IsHitTestVisible = false;
        _placeholder.VerticalAlignment = VerticalAlignment.Top;
        _placeholder.Margin = new Thickness(4, 2, 0, 0);
        _count = Ui.Text("", 13, P.SubText);
        _count.VerticalAlignment = VerticalAlignment.Center;
        _micIn = Tool(Glyph.Mic, "Speak the text", () => _ = DictateInput());
        _speakIn = Tool(Glyph.Volume, "Read the text aloud", () => SpeakSide(input: true));
        _inTools.Children.Add(_micIn);
        _inTools.Children.Add(_speakIn);
        _inTools.Children.Add(Tool("\uE77F", "Paste text or a picture", () => _ = PasteAnything(quiet: false)));
        _inTools.Children.Add(Tool("sf:photo", "Translate a photo", () => _ = PickPhoto()));
        _inTools.Children.Add(Tool("\uE722", "Camera: translate what the camera sees", OpenCamera));
        _inTools.Children.Add(Tool("sf:rectangle.dashed", "Translate part of the screen or a screenshot", () => _ = ScreenMenu()));
        _inTools.Children.Add(Tool(Glyph.Document, "Translate a document", () => _ = TranslateDocument()));
        _inTools.Children.Add(Tool(Glyph.Close, "Clear", ClearInput));
        _inCard = CardWith(new UIElement[] { _placeholder, _input }, _inTools, _count, null); BuildLatin(_inCard, _latinIn, "How the text sounds");

        // Output card.
        _output = BigTextBox(readOnly: true);
        AutomationProperties.SetName(_output, "Translation");
        _output.Foreground = P.AccentInk;
        _outPlaceholder = Ui.Text("The translation appears here", S.TextSize, P.SubText);
        _outPlaceholder.IsHitTestVisible = false;
        _outPlaceholder.VerticalAlignment = VerticalAlignment.Top;
        _outPlaceholder.Margin = new Thickness(4, 2, 0, 0);
        _status = Ui.Text("", 14, P.SubText, wrap: true);
        _status.VerticalAlignment = VerticalAlignment.Center;
        _statusButton = new GlassButton(Glyph.Download, "Download", accent: true) { Visibility = Visibility.Collapsed, Margin = new Thickness(10, 0, 0, 0), Height = 44 };
        _statusButton.Click += () => _statusAction?.Invoke();
        _statusRow = new DockPanel { Margin = new Thickness(0, 0, 0, 8), Visibility = Visibility.Collapsed };
        DockPanel.SetDock(_statusButton, Dock.Right);
        _statusRow.Children.Add(_statusButton);
        _statusRow.Children.Add(_status);
        _speakOut = Tool(Glyph.Volume, "Read the translation aloud", () => SpeakSide(input: false));
        _star = Tool(Glyph.Star, "Save to favourites", ToggleStar);
        _outTools.Children.Add(_speakOut);
        _outTools.Children.Add(Tool(Glyph.Copy, "Copy the translation", () => { CommitHistory(); Copy(Out); }));
        GlassButton share = null!;
        _outTools.Children.Add(share = Tool("\uE72D", "Share the translation", () => { CommitHistory(); Share(share, Out); }));
        _outTools.Children.Add(_star);
        _outTools.Children.Add(Tool("sf:square.and.arrow.down", "Save the translation as a text file", () => _ = SaveText()));
        BuildMeaning();
        _outCard = CardWith(new UIElement[] { _outPlaceholder, _output }, _outTools, null, _statusRow); ((Grid)((Grid)_outCard.Child!).Children.OfType<Grid>().First()).RowDefinitions = new RowDefinitions("*,Auto,Auto"); Grid.SetRow(_meaning, 2); ((Grid)_outCard.Child!).Children.OfType<Grid>().First().Children.Add(_meaning); BuildLatin(_outCard, _latinOut, "How the translation sounds");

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

    Border CardWith(UIElement[] body, WrapPanel tools, UIElement? right, UIElement? top)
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
        Dispatcher.UIThread.Post(PlaceMeaning, DispatcherPriority.Background);
    }

    void RecolourText()
    {
        _inCard.Background = P.Card;
        _outCard.Background = P.Card;
        foreach (var t in new[] { _input, _output })
        {
            t.FontSize = Skin.Fs(S.TextSize);
            t.CaretBrush = P.Text;
        }
        _input.Foreground = P.Text;
        _output.Foreground = P.AccentInk /* the shared, live accent ink */;
        _placeholder.FontSize = _outPlaceholder.FontSize = Skin.Fs(S.TextSize);
        _placeholder.Foreground = _outPlaceholder.Foreground = _count.Foreground = _status.Foreground = P.SubText;
        foreach (var b in _inTools.Children.OfType<GlassButton>().Concat(_outTools.Children.OfType<GlassButton>()).Append(_swap)) b.SetForeground(P.Text);
        _fromPill.SetRest(P.Card);
        _toPill.SetRest(P.Card);
        UpdateLanguageButtons();
    }

    void ClearInput() { CommitHistory(); _input.Clear(); _input.Focus(); }

    void UpdateCount() => _count.Text = In.Length == 0 ? "" : In.Length.ToString("N0", CultureInfo.CurrentCulture) + (In.Length > LongText.Most * 0.8 ? " / " + LongText.Most.ToString("N0", CultureInfo.CurrentCulture) : In.Length == 1 ? " character" : " characters");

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
        var result = Out;
        S.From = S.To;
        S.To = from;
        TranslateApp.SaveSettings();
        UpdateLanguageButtons();
        if (result.Length > 0 && _shown is not null) { _input.Text = result; _input.CaretIndex = result.Length; }
        TranslateSoon(immediately: true);
    }

    // ───────── translating ─────────

    Action? _statusAction;

    void SetStatus(string text, string? button = null, Action? act = null, string glyph = "\uE896")
    {
        _status.Text = text;
        _statusRow.Visibility = text.Length > 0 || button is not null ? Visibility.Visible : Visibility.Collapsed;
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
        var text = In;
        _waiting = false;
        if (string.IsNullOrWhiteSpace(text))
        {
            _shown = null;
            _output.Text = ""; NoMeaning();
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
                else SetStatus(TranslateApp.CatalogError ?? "Languages are downloaded one at a time and then work offline. The list of them comes from Mozilla.", TranslateApp.CatalogError is null ? "Get the language list" : "Try again", () => _ = TranslateApp.RefreshCatalog(), TranslateApp.CatalogError is null ? Glyph.Download : Glyph.Refresh);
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
            var result = LongText.Is(text) ? await _long.Translate(text, from + to + Glossary.Version, t => TranslateWithEngine(legs!, t), (sofar, k) => { if (_closed || In != text || S.To != to) return false; if (k < 1) { NoLatin(); _output.Text = sofar; UpdateOutputPlaceholder(); SetStatus($"Translating… {k:P0}"); } return true; }) : await TranslateWithEngine(legs!, text); if (result is null) { _again = true; return; }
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
            // (Never the message itself in the log: the engine quotes the text it was given.)
            Log.Warn($"Translate {from}→{to} ({string.Join(", ", legs.Select(l => l!.Key + "@" + l.Version))}): {ex.GetType().Name}");
            ClearOutput();
            var what = ex is TranslateEngineException or ObjectDisposedException ? ex.Message : ex.GetType().Name + ": " + ex.Message;
            SetStatus("Couldn't translate " + TranslateLanguages.Name(from) + " → " + TranslateLanguages.Name(to) + ". " + what, "Try again", () => { _shown = null; TranslateSoon(immediately: true); }, Glyph.Refresh);
        }
    }

    void Show(string text, string from, string to, string result)
    {
        _shown = (text, from, to, result);
        _output.FlowDirection = TextFlow.Of(result);
        _output.Text = result;
        UpdateOutputPlaceholder();
        _star.GlyphText = Glyph.Star;
        _lastEntry = null;
        UpdateSpeakButtons();
        _ = ShowMeaning(text, result); _ = ShowLatin(text, from, to, result);
    }

    /// <summary>The status line while a needed language is missing or downloading.</summary>
    void ShowDownloadProgress(TranslationPlan? plan = null)
    {
        if (plan is null)
        {
            var from = S.From == TranslateApp.Detect ? _detected : S.From;
            if (from is null || string.IsNullOrWhiteSpace(In)) return;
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
        NoMeaning();
    }

    /// <summary>
    /// The greyed "Translation" hint shows only while nothing is typed: with text typed and no result, the status line
    /// says why, so the hint can never be mistaken for a translation.
    /// </summary>
    void UpdateOutputPlaceholder() =>
        _outPlaceholder.Visibility = In.Length == 0 && Out.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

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
                Log.Warn("Translate download: " + ex.GetType().Name);
                Toast("Couldn't download " + TranslateLanguages.Name(code) + ": " + TranslateApp.Why(ex));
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
        if (_shown is not { } s || s.from == s.to || string.IsNullOrWhiteSpace(s.result) || s.text.Trim().Length > TranslateHistory.MaxText || s.result.Trim().Length > TranslateHistory.MaxText) return null;
        var e = TranslateApp.History.Add(s.from, s.to, s.text, s.result, DateTime.Now);
        _lastEntry = e;
        TranslateApp.SaveHistory();
        return e;
    }

    void ToggleStar()
    {
        var e = CommitHistory();
        if (e is null) { if (_shown is { text.Length: > TranslateHistory.MaxText }) Toast($"Texts over {TranslateHistory.MaxText:N0} characters aren't kept. Save the translation as a file instead."); return; }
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
        var text = input ? In : Out;
        var lang = input ? (S.From == TranslateApp.Detect ? _detected : S.From) : S.To;
        if (lang is null || string.IsNullOrWhiteSpace(text)) return;
        _ = Say(text, lang, owner);
    }

    /// <summary>Reads text aloud in a language with the voice for it. With no voice on this Mac, it says where macOS has more.</summary>
    async Task Say(string text, string lang, object owner)
    {
        await TranslateVoice.LookAsync();
        if (_closed) return;
        if (_voice.Speak(text, lang, owner) is { } problem) { Toast(problem, "System Settings", () => Mac.OpenUrl(SpeechTrouble.Voices)); if (owner is Border) ConversationSpeechEnded(owner); }
    }

    /// <summary>macOS' voices for a language: hear them, choose one, or get more in System Settings.</summary>
    async Task PickVoices(string lang)
    {
        _voice.Stop();
        await TranslateVoice.LookAsync(again: true);
        var all = TranslateVoice.VoicesFor(lang); var name = TranslateLanguages.Name(lang); var sample = "sample";
        await Sheets.Show<bool?>(done =>
        {
            var s = new DockPanel();
            var head = SheetHost.Header("Voice for " + name, all.Count == 0 ? $"This Mac has no {name} voice yet. macOS may offer one in System Settings › Accessibility › Spoken Content › System Voice › Manage Voices." : "These come with macOS. Better ones (Enhanced and Premium) can be downloaded in System Settings › Accessibility › Spoken Content.");
            DockPanel.SetDock(head, Dock.Top); s.Children.Add(head);
            var more = new GlassButton("sf:arrow.up.forward.app", "Get more voices…"); more.Click += () => Mac.OpenUrl(SpeechTrouble.Voices);
            var close = new GlassButton(null, "Done", accent: true); close.Click += () => done(true);
            var buttons = SheetHost.Buttons(more, close); DockPanel.SetDock(buttons, Dock.Bottom); s.Children.Add(buttons);
            var list = new StackPanel { Margin = new Thickness(2, 0, 12, 0) };
            s.Children.Add(new ScrollViewer { Content = list, MaxHeight = Math.Max(160, Bounds.Height - 320), HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
            void Fill()
            {
                list.Children.Clear(); var chosen = S.Voices.GetValueOrDefault(lang); if (all.All(v => v.Id != chosen)) chosen = null;
                if (all.Count > 0) Row(null, chosen is null);
                foreach (var v in all) Row(v, v.Id == chosen);
            }
            void Row(MacVoice? v, bool on)
            {
                var g = new DockPanel { Margin = new Thickness(0, 0, 0, 4) }; var label = v is null ? "Automatic: " + (TranslateVoice.VoicesFor(lang)[0] is { } best ? TranslateVoice.Label(best) : "") : TranslateVoice.Label(v) + (v.Language.Contains('-') ? " · " + SpeechNames.Language(v.Language) : "");
                if (v is not null) { var play = Tool("sf:play.fill", "Hear " + v.Name, () => { if (_voice.IsSpeaking && Equals(_voice.Owner, sample)) _voice.Stop(); else _voice.Speak(SampleText(lang), lang, sample, v); }); DockPanel.SetDock(play, Dock.Right); g.Children.Add(play); }
                var b = new GlassButton(on ? Glyph.Check : "", label, glyphSize: 13) { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignmentLeft = true, MinHeight = 40 }; b.SetRest(on ? Skin.AccentSoft : Brushes.Transparent); AutomationProperties.SetItemStatus(b, on ? "Selected" : "");
                b.Click += () => { if (v is null) S.Voices.Remove(lang); else S.Voices[lang] = v.Id; TranslateApp.SaveSettings(); Fill(); }; g.Children.Add(b); list.Children.Add(g);
            }
            Fill(); return s;
        }, 560);
        if (Equals(_voice.Owner, sample)) _voice.Stop();
        if (_tab == 3) RefreshLanguagesPage();
    }
    /// <summary>Something to say in a language: a greeting, or its own name.</summary>
    static string SampleText(string code) => code switch
    {
        "en" => "Hello! This is how translations will sound.", "de" => "Hallo! So klingen die Übersetzungen.", "fr" => "Bonjour ! Voici comment sonneront les traductions.", "es" => "¡Hola! Así sonarán las traducciones.", "it" => "Ciao! Ecco come suoneranno le traduzioni.", "pt" => "Olá! É assim que as traduções vão soar.", "nl" => "Hallo! Zo klinken de vertalingen.",
        _ => (TranslateLanguages.Find(code)?.Native ?? "Hello") + ". 1, 2, 3.",
    };

    void UpdateSpeakButtons()
    {
        if (_speakOut is null) return;
        _speakOut.GlyphText = _voice.IsSpeaking && _voice.Owner == _output ? "\uE71A" : Glyph.Volume;
        _speakIn.GlyphText = _voice.IsSpeaking && _voice.Owner == _input ? "\uE71A" : Glyph.Volume;
    }

    /// <summary>Puts the clipboard's text in the box; a picture on it is read instead. <paramref name="quiet"/>: from ⌘V.</summary>
    async Task PasteAnything(bool quiet)
    {
        try
        {
            if (Clipboard is not { } c) return;
            if (await c.TryGetTextAsync() is { Length: > 0 } t)
            {
                t = t.Replace("\r\n", "\n").Replace('\r', '\n'); int room = LongText.Most - (In.Length - Math.Abs(_input.SelectionEnd - _input.SelectionStart));
                if (t.Length > room) { t = t[..Math.Max(0, room)]; Toast($"Only the first {LongText.Most:N0} characters fit. For more, save it as a text file and open that."); }
                _input.SelectedText = t; _input.Focus(); return;
            }
            if ((await c.TryGetFilesAsync())?.Select(f => Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath(f)).OfType<string>().FirstOrDefault() is { } file) { OpenFile(file); return; }
            if (await c.TryGetBitmapAsync() is { } b) { await ReadPicture(() => TranslatePicture.From(b)); return; }
            if (!quiet) Toast("There's no text or picture to paste.");
        }
        catch (Exception ex) { Log.Warn("Translate paste: " + ex.GetType().Name); Toast("Couldn't paste: " + ex.Message); }
    }

    /// <summary>Speech to text into the input box, in the source language.</summary>
    async Task DictateInput()
    {
        if (_inputDictation is not null) { _inputDictation.Stop(); return; }
        var lang = S.From == TranslateApp.Detect ? (_detected ?? TranslateApp.HomeLanguage) : S.From;
        var d = await EnsureDictation(lang);
        if (d is null) return;
        _inputDictation = d;
        _micIn.SetAccent(true, TimeKit.Red);
        _micIn.GlyphText = "\uE71A";
        AutomationProperties.SetName(_micIn, "Stop listening");
        var before = In.Length > 0 && !In.EndsWith(' ') && !In.EndsWith('\n') ? In + " " : In;
        SetStatus("");
        d.Listening += () => _placeholder.Text = "Listening in " + TranslateLanguages.Name(lang) + "…";
        d.Partial += p => { if (_inputDictation == d) _input.Text = before + p; };
        try
        {
            var heard = await d.ListenAsync();
            if (heard.Length > 0) _input.Text = before + heard;
            _input.CaretIndex = In.Length;
        }
        catch (SpeechTrouble t) { await ShowTrouble(t); }
        catch (Exception ex) { Toast(ex.Message); }
        finally
        {
            _inputDictation = null;
            _placeholder.Text = "Enter text";
            AutomationProperties.SetName(_micIn, "Speak the text");
            _micIn.SetAccent(false);
            _micIn.SetRest(Brushes.Transparent);
            _micIn.GlyphText = Glyph.Mic;
            _micIn.SetForeground(P.Text);
        }
    }

    /// <summary>A listener for <paramref name="lang"/>. Null (after saying why, and where to change it) when this Mac can't listen to it.</summary>
    async Task<Dictation?> EnsureDictation(string lang)
    {
        try { return await TranslateVoice.DictationAsync(lang); }
        catch (SpeechTrouble t) { await ShowTrouble(t); }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { Log.Warn("Speech library: " + ex.Message); Toast("Listening isn't available in this copy of the app."); }
        return null;
    }
    async Task ShowTrouble(SpeechTrouble t)
    {
        if (_closed) return;
        if (t.Page is not { } page) { Toast(t.Title + ". " + t.Message); return; }
        if (await Sheets.Confirm(t.Title, t.Message, "Open System Settings", cancel: "Not now")) { Mac.OpenUrl(page); void Back(object? s, EventArgs e) { Activated -= Back; _ = TranslateVoice.LookAsync(again: true); } Activated += Back; }
    }
}
