using Arctolite.Core.Apps.Translate;
using Arctolite.Services;
using Arctolite.UI.Apps.AI;
using Arctolite.UI.Apps.Calendar;

namespace Arctolite.UI.Apps.Translate;

/// <summary>
/// The Conversation tab: the window split in two, one half per person and language, each with a big microphone.
/// What one person says is heard in their language, translated, shown on both halves and spoken aloud in the other
/// language. Face to face turns the far half upside down for two people across a table; automatic turns listen for
/// the other person as soon as a translation has been spoken.
/// </summary>
public sealed partial class TranslateWindow
{
    sealed class Side
    {
        public int Index;
        public readonly Grid Root = new();
        public readonly StackPanel Bubbles = new();
        public readonly ScrollViewer Scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        public GlassButton Language = null!, Mic = null!, Keyboard = null!;
        public TextBlock Hint = null!;
        public Border? Live;
        public string Code => Index == 0 ? S.ConversationA : S.ConversationB;
    }

    readonly Grid _conversationPage = new();
    readonly Side[] _sides = { new() { Index = 0 }, new() { Index = 1 } };
    readonly StackPanel _convBar = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
    GlassButton _autoButton = null!, _faceButton = null!;
    DownloadStrip? _convDownload;
    Dictation? _listening;
    int _listeningSide = -1, _quiet;
    /// <summary>Bumped whenever the user takes over (a mic tap, a stop, a tab change): an older turn mustn't carry on.</summary>
    int _turn;
    bool _busy;
    /// <summary>The side to listen for once the translation now being read has finished (automatic turns).</summary>
    int _nextAfterSpeech = -1;

    void BuildConversationPage()
    {
        _conversationPage.RowDefinitions.Add(new RowDefinition());
        _conversationPage.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _conversationPage.RowDefinitions.Add(new RowDefinition());
        _conversationPage.Margin = new Thickness(16, 0, 16, 8);

        foreach (var side in _sides)
        {
            var s = side;
            var g = s.Root;
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition());
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            s.Language = LanguagePill(() => _ = PickSideLanguage(s), "Language");
            s.Language.HorizontalAlignment = HorizontalAlignment.Center;
            s.Language.MinWidth = 220;
            g.Children.Add(s.Language);
            s.Bubbles.Margin = new Thickness(4, 8, 4, 8);
            s.Scroll.Content = s.Bubbles;
            Grid.SetRow(s.Scroll, 1);
            g.Children.Add(s.Scroll);
            var foot = new Grid { Margin = new Thickness(0, 4, 0, 4) };
            foot.ColumnDefinitions.Add(new ColumnDefinition());
            foot.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            foot.ColumnDefinitions.Add(new ColumnDefinition());
            s.Hint = Ui.Text("", 14, P.SubText, wrap: true);
            s.Hint.VerticalAlignment = VerticalAlignment.Center;
            s.Hint.TextAlignment = TextAlignment.Right;
            s.Hint.Margin = new Thickness(0, 0, 16, 0);
            foot.Children.Add(s.Hint);
            s.Mic = new GlassButton(Glyph.Mic, null, accent: true, glyphSize: 26, circle: true) { Width = 68, Height = 68, MinWidth = 68 };
            s.Mic.SetAccent(true, Accent);
            s.Mic.Click += () => _ = MicPressed(s.Index);
            Grid.SetColumn(s.Mic, 1);
            foot.Children.Add(s.Mic);
            s.Keyboard = Tool(Glyph.Keyboard, "Type instead", () => _ = TypeTurn(s.Index), 44);
            s.Keyboard.HorizontalAlignment = HorizontalAlignment.Left;
            s.Keyboard.Margin = new Thickness(16, 0, 0, 0);
            Grid.SetColumn(s.Keyboard, 2);
            foot.Children.Add(s.Keyboard);
            Grid.SetRow(foot, 2);
            g.Children.Add(foot);
            var card = new Border { CornerRadius = new CornerRadius(24), Padding = new Thickness(14, 12, 14, 8), Child = g, Margin = new Thickness(0, 4, 0, 4) };
            Grid.SetRow(card, s.Index == 0 ? 2 : 0);
            _conversationPage.Children.Add(card);
        }

        _autoButton = new GlassButton("\uE8EE", "Automatic turns") { Margin = new Thickness(4), Height = 44 };
        _autoButton.Click += () => { S.AutoTurns = !S.AutoTurns; TranslateApp.SaveSettings(); UpdateConversationHeaders(); };
        _faceButton = new GlassButton("\uE7AD", "Face to face") { Margin = new Thickness(4), Height = 44 };
        _faceButton.Click += () => { S.FaceToFace = !S.FaceToFace; TranslateApp.SaveSettings(); UpdateConversationHeaders(); };
        var swap = new GlassButton("\uE8AB", "Swap") { Margin = new Thickness(4), Height = 44 };
        swap.Click += SwapSides;
        var clear = new GlassButton(Glyph.Delete, "Clear") { Margin = new Thickness(4), Height = 44 };
        clear.Click += () => { StopListening(); foreach (var s in _sides) s.Bubbles.Children.Clear(); };
        foreach (var b in new[] { _autoButton, _faceButton, swap, clear }) _convBar.Children.Add(b);
        var bar = new ScrollViewer { Content = _convBar, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
        // A language the conversation needs isn't downloaded: say so with the button right there.
        _convDownload = new DownloadStrip(this, ConversationMissing,
            m => (m.Count == 1 ? TranslateLanguages.Name(m[0]) + " isn't" : "Some languages aren't") + " on this Mac yet. Download to translate this conversation offline.", null, asksForList: true)
        { Margin = new Thickness(8, 6, 8, 4), HorizontalAlignment = HorizontalAlignment.Center };
        var middle = new StackPanel();
        middle.Children.Add(_convDownload);
        middle.Children.Add(bar);
        Grid.SetRow(middle, 1);
        _conversationPage.Children.Add(middle);
        RecolourConversation();
    }

    void SwapSides() { StopListening(); (S.ConversationA, S.ConversationB) = (S.ConversationB, S.ConversationA); TranslateApp.SaveSettings(); UpdateConversationHeaders(); }

    void RecolourConversation()
    {
        foreach (var s in _sides)
        {
            if (s.Root.Parent is Border card) card.Background = P.Card;
            s.Language.SetRest(P.Pane == Brushes.Transparent ? P.CardHover : P.Background);
            s.Hint.Foreground = P.SubText;
            s.Keyboard.SetForeground(P.Text);
            foreach (var b in s.Bubbles.Children.OfType<Border>()) RecolourBubble(b);
        }
        foreach (var b in _convBar.Children.OfType<GlassButton>()) b.SetForeground(P.Text);
        UpdateConversationHeaders();
    }

    void UpdateConversationHeaders()
    {
        if (_faceButton is null) return;
        foreach (var s in _sides)
        {
            SetPill(s.Language, s.Code);
            s.Language.SetForeground(P.Text);
            bool listening = _listeningSide == s.Index;
            s.Mic.GlyphText = listening ? "\uE71A" : Glyph.Mic;
            s.Mic.SetAccent(true, listening ? TimeKit.Red : Accent);
            AutomationProperties.SetName(s.Mic, listening ? "Stop listening" : "Speak " + TranslateLanguages.Name(s.Code));
            s.Hint.Text = listening ? "Listening…" : _busy ? "" : ListenHint(s.Code);
            // The far half faces the other person.
            if (s.Index == 1 && s.Root.Parent is Border card)
            {
                card.RenderTransformOrigin = RelativePoint.Center;
                card.RenderTransform = S.FaceToFace ? new RotateTransform(180) : null;
            }
        }
        _convDownload?.Refresh();
        _autoButton.SetAccent(S.AutoTurns, Accent);
        _faceButton.SetAccent(S.FaceToFace, Accent);
        if (!S.AutoTurns) _autoButton.SetForeground(P.Text);
        if (!S.FaceToFace) _faceButton.SetForeground(P.Text);
    }

    static string ListenHint(string code) => !TranslateVoice.Known ? "" : TranslateVoice.HeardAs(code) is not null ? "Click and speak"
        : TranslateVoice.CouldHear(code) ? "Click to set up listening" : "Type instead: no speech recognition for this language";

    async Task PickSideLanguage(Side s)
    {
        var code = await PickLanguage(s.Index == 0 ? "Your language" : "Their language", s.Code, allowDetect: false, source: true);
        if (code is null || code == s.Code) return;
        StopListening();
        if (s.Index == 0) { if (code == S.ConversationB) S.ConversationB = S.ConversationA; S.ConversationA = code; }
        else { if (code == S.ConversationA) S.ConversationA = S.ConversationB; S.ConversationB = code; }
        TranslateApp.Remember(code);
        TranslateApp.SaveSettings();
        UpdateConversationHeaders();
    }

    // ───────── a turn ─────────

    async Task MicPressed(int side)
    {
        _nextAfterSpeech = -1;
        if (_listeningSide == side) { _listening?.Stop(); return; }
        StopListening();
        _voice.Stop();
        await Listen(side);
    }

    void StopListening()
    {
        _turn++;
        _nextAfterSpeech = -1;
        _quiet = 0;
        _listening?.Drop();
    }

    async Task Listen(int side)
    {
        var s = _sides[side];
        int turn = _turn;
        var d = await EnsureDictation(s.Code);
        if (d is null || _tab != 1 || turn != _turn) { UpdateConversationHeaders(); return; }
        _listening = d;
        _listeningSide = side;
        var live = Bubble(s, "…", own: true, live: true);
        s.Live = live;
        UpdateConversationHeaders();
        d.Partial += p => { if (s.Live == live && live.Child is TextBlock t) t.Text = p.Length > 0 ? p : "…"; };
        string heard = "";
        SpeechTrouble? trouble = null;
        try { heard = await d.ListenAsync(); }
        catch (SpeechTrouble t) { trouble = t; }
        catch (Exception ex) { Toast(ex.Message); trouble = new SpeechTrouble("", ""); }
        finally
        {
            if (_listening == d) { _listening = null; _listeningSide = -1; }
            s.Bubbles.Children.Remove(live);
            s.Live = null;
            UpdateConversationHeaders();
        }
        // Stopped by swapping, clearing, changing a language or closing the window: what was heard is dropped.
        if (turn != _turn) return;
        if (trouble is not null) { if (trouble.Title.Length > 0) await ShowTrouble(trouble); return; }
        if (heard.Length > 0) await Exchange(side, heard);
        if (!S.AutoTurns || _tab != 1 || !IsLoaded || turn != _turn) return;
        int next = ConversationLogic.NextTurn(side, heard.Length > 0, ref _quiet);
        if (next < 0) { Toast("Automatic turns paused: nobody spoke."); return; }
        // Wait for the translation to be read before the other person's turn.
        if (_voice.IsSpeaking) _nextAfterSpeech = next;
        else await Listen(next);
    }

    async void ConversationSpeechEnded(object? owner)
    {
        if (owner is not Border || _nextAfterSpeech < 0 || _tab != 1) return;
        int next = _nextAfterSpeech;
        _nextAfterSpeech = -1;
        await Task.Delay(250);
        if (_listening is null) await Listen(next);
    }

    async Task TypeTurn(int side)
    {
        StopListening();
        var s = _sides[side];
        var text = await Sheets.Prompt("Type in " + TranslateLanguages.Name(s.Code), "What to say", "", "Translate");
        if (!string.IsNullOrWhiteSpace(text)) await Exchange(side, text.Trim());
    }

    /// <summary>Shows what one side said on their half, translates it for the other half, and reads it aloud there.</summary>
    async Task Exchange(int side, string text)
    {
        var me = _sides[side];
        var them = _sides[1 - side];
        Bubble(me, text, own: true);
        var pending = Bubble(them, "…", own: false);
        await TranslateTurn(me, them, text, pending);
    }

    /// <summary>
    /// Translates one turn into its bubble. When a language is missing, the bubble gets a Download button (size, then
    /// progress and Cancel) and the turn is translated and spoken as soon as the download finishes.
    /// </summary>
    async Task TranslateTurn(Side me, Side them, string text, Border pending)
    {
        _busy = true;
        UpdateConversationHeaders();
        try
        {
            var plan = PairPlanner.Plan(TranslateApp.Catalog, me.Code, them.Code, TranslateApp.IsInstalled);
            if (plan.Problem == PlanProblem.NeedsDownload)
            {
                string from = me.Code, to = them.Code;
                pending.Child = new DownloadStrip(this,
                    () => from == me.Code && to == them.Code ? PairPlanner.Plan(TranslateApp.Catalog, from, to, TranslateApp.IsInstalled).Missing : Array.Empty<string>(),
                    m => "Download " + string.Join(" and ", m.Select(TranslateLanguages.Name)) + " to translate this offline.",
                    () =>
                    {
                        // Languages changed meanwhile: this turn is left as it was.
                        if (!Shown(pending)) return;
                        if (from != me.Code || to != them.Code) { SetBubble(pending, "Not translated: the languages changed."); return; }
                        pending.Child = BubbleText("…", own: false);
                        _ = TranslateTurn(me, them, text, pending);
                    });
                return;
            }
            if (!plan.CanRun) { SetBubble(pending, plan.Message); return; }
            var legs = plan.Legs.Select(l => TranslateApp.Store.Installed(l.Key)!).ToList();
            var result = await TranslateWithEngine(legs, text);
            SetBubble(pending, result);
            if (TranslateApp.History.Add(me.Code, them.Code, text, result, DateTime.Now) is not null) TranslateApp.SaveHistory();
            if (S.SpeakTranslations && !_closed) await Say(result, them.Code, pending);
        }
        catch (Exception ex)
        {
            Log.Warn("Translate conversation: " + ex.GetType().Name);
            SetBubble(pending, "Couldn't translate: " + ex.Message);
        }
        finally
        {
            _busy = false;
            UpdateConversationHeaders();
        }

        bool Shown(Border b) => _sides.Any(x => x.Bubbles.Children.Contains(b));
    }

    TextBlock BubbleText(string text, bool own) =>
        Ui.Text(text, own ? Math.Max(16, S.TextSize * 0.7) : S.TextSize, P.Text, own ? FontWeights.Normal : FontWeights.SemiBold, wrap: true).Also(t => t.FlowDirection = TextFlow.Of(text));

    Border Bubble(Side s, string text, bool own, bool live = false)
    {
        var t = BubbleText(text, own);
        var b = new Border
        {
            Child = t, CornerRadius = new CornerRadius(20), Padding = new Thickness(16, 10, 16, 12), Margin = new Thickness(own ? 60 : 0, 4, own ? 0 : 60, 4),
            HorizontalAlignment = own ? HorizontalAlignment.Right : HorizontalAlignment.Left, Tag = own, Opacity = live ? 0.7 : 1,
        };
        if (!own && !live)
        {
            // Click a translation to hear it again.
                        Music.Kit.Pressable(b, () => { if (b.Child is TextBlock tb && tb.Text != "…") _ = Say(tb.Text ?? "", s.Code, b); }, () => { if (b.Child is TextBlock tb && tb.Text != "…") ShowMenu([new MenuItemSpec(Glyph.Volume, "Hear it again", () => _ = Say(tb.Text ?? "", s.Code, b)), new MenuItemSpec(Glyph.Copy, "Copy", () => Copy(tb.Text ?? ""))], b); });
            AutomationProperties.SetHelpText(b, "Click to hear it again");
        }
        RecolourBubble(b);
        s.Bubbles.Children.Add(b);
        while (s.Bubbles.Children.Count > 80) s.Bubbles.Children.RemoveAt(0);
        ScrollDown(s);
        return b;
    }

    static void ScrollDown(Side s) => Dispatcher.UIThread.Post(s.Scroll.ScrollToEnd, DispatcherPriority.Background);

    void SetBubble(Border b, string text)
    {
        if (b.Child is not TextBlock) b.Child = BubbleText(text, b.Tag is true);
        if (b.Child is TextBlock t) { t.FlowDirection = TextFlow.Of(text); t.Text = text; }
        foreach (var s in _sides) if (s.Bubbles.Children.Contains(b)) ScrollDown(s);
    }

    void RecolourBubble(Border b)
    {
        bool own = b.Tag is true;
        if (b.Child is DownloadStrip strip) strip.Refresh();
        b.Background = own ? (P.IsLight ? new SolidColorBrush(Color.FromArgb(0x14, 0, 0, 0)) : new SolidColorBrush(Color.FromArgb(0x1C, 0xFF, 0xFF, 0xFF))) : AccentSoft;
        if (b.Child is TextBlock t) t.Foreground = P.Text;
    }
}
