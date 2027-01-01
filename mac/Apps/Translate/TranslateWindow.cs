using Arctolite.UI.Apps.AI;
using Arctolite.Services;
using Avalonia.Input.Platform;
using System.IO;
using Arctolite.Core.Apps.Translate;
using Arctolite.UI.Apps.Calendar;

namespace Arctolite.UI.Apps.Translate;

/// <summary>
/// One Arctolite Translate window: Translate, Conversation, Saved (history and favourites) and Languages tabs at the
/// bottom, like Apple's Translate. Keys: 1–4 (⌘1–⌘4 while typing) switch tabs, ⌘↩ translates now, ⇧⌘S swaps languages.
/// </summary>
public sealed partial class TranslateWindow : AppWindow
{
    static TranslateSettings S => TranslateApp.Settings;
    static readonly string[] TabNames = { "Translate", "Conversation", "Saved", "Languages" };
    static readonly string[] TabGlyphs = { "sf:character.bubble", "sf:person.2", "sf:star", "sf:globe" };
    static SolidColorBrush Accent => Skin.AccentBrush; // the shared Arctolite accent
    static SolidColorBrush AccentSoft => Skin.AccentSoft; // the shared accent, soft (live)


    readonly Grid _page = new();
    readonly Grid _tabBar = new();
    readonly List<GlassButton> _tabs = new();
    int _tab;
    BergamotEngine? _engine;
    readonly TranslateVoice _voice = new();

    int _engineUsers;
    bool _closed;
    /// <summary>The engine (and its models, a few hundred MB) is let go after a while unused; the next translation starts it again.</summary>
    readonly DispatcherTimer _engineIdle = new() { Interval = TimeSpan.FromMinutes(5) };

    /// <summary>Translates through the window's engine, starting it if needed.</summary>
    Task<string> TranslateWithEngine(IReadOnlyList<InstalledPair> legs, string text) => Glossary.Run(text, legs[0].From, legs[^1].To, (t, html) => WithEngine(legs, t, html));
    async Task<string> WithEngine(IReadOnlyList<InstalledPair> legs, string text, bool html)
    {
        // A turn or a translation finishing after the window closed mustn't start a new hidden engine on it.
        if (_closed) throw new ObjectDisposedException(nameof(TranslateWindow), "The window was closed.");
        _engineIdle.Stop();
        _engineUsers++;
        try { return await (_engine ??= new BergamotEngine(TranslateApp.Store)).TranslateAsync(legs, text, html); }
        finally
        {
            _engineUsers--;
            if (!_closed) _engineIdle.Start();
        }
    }

    void EngineIdle()
    {
        _engineIdle.Stop();
        if (_engineUsers > 0 || _engine is null) return;
        _engine.Dispose();
        _engine = null;
    }

    public TranslateWindow() : base(TranslateApp.Info, TranslateApp.Settings.Look, 1060, 780)
    {
        MinWidth = 560;
        Body.RowDefinitions.Add(new RowDefinition());
        Body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Body.Children.Add(_page);
        Grid.SetRow(_tabBar, 1);
        Body.Children.Add(_tabBar);
        BuildTextPage();
        BuildConversationPage();
        BuildTabBar();
        LookChanged += () => { BuildTabBar(); RecolourText(); RecolourConversation(); ShowTab(_tab); };
        TranslateApp.ModelsChanged += OnModelsChanged;
        TranslateApp.HistoryChanged += OnHistoryChanged;
        _voice.SpeakingChanged += OnSpeakingChanged;
        _engineIdle.Tick += (_, _) => EngineIdle();
        this.OnPreviewKeyDown(OnKey);
        TranslateVoice.KnownChanged += OnVoicesKnown;
        Bar = new MenuBar(() => Sheets.IsOpen || Menu.IsOpen)
            .Add("File", new BarItem("New Text", () => { ShowTab(0); ClearInput(); }, Key.N), new BarItem("Open a Picture or Document…", () => _ = OpenAny(), Key.O), new BarItem("-"), new BarItem("Camera…", OpenCamera), new BarItem("Part of the Screen…", () => _ = ScreenTranslate.Start(this)))
            .Add("View", TabNames.Select((n, i) => new BarItem(n, () => ShowTab(i), Key.D1 + i)).ToArray())
            .Add("Translation", new BarItem("Translate Now", () => { ShowTab(0); TranslateSoon(immediately: true); }, Key.Enter), new BarItem("Swap Languages", () => { if (_tab == 1) SwapSides(); else { ShowTab(0); Swap(); } }, Key.S, KeyModifiers.Meta | KeyModifiers.Shift),
                new BarItem("Read the Translation Aloud", () => { ShowTab(0); SpeakSide(input: false); }, Key.R), new BarItem("Copy the Translation", () => { ShowTab(0); CommitHistory(); Copy(_output.Text ?? ""); }, Key.C, KeyModifiers.Meta | KeyModifiers.Shift), new BarItem("-"), new BarItem("Glossary…", () => _ = GlossarySheet(), Key.G), new BarItem("Search Saved Translations", FindSaved, Key.F));
        DragDrop.SetAllowDrop(this, true);
        DragDrop.AddDropHandler(this, (_, e) => { if (Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath(e.DataTransfer.TryGetFiles()?.FirstOrDefault()!) is { } f) { e.Handled = true; OpenFile(f); } });
        Closed += (_, _) =>
        {
            _closed = true;
            TranslateApp.ModelsChanged -= OnModelsChanged;
            TranslateApp.HistoryChanged -= OnHistoryChanged;
            CommitHistory();
            TranslateVoice.KnownChanged -= OnVoicesKnown;
            CloseOthers();
            StopListening();
            _inputDictation?.Drop();
            _voice.Dispose();
            _engineIdle.Stop();
            _engine?.Dispose();
            _debounce.Stop();
            _historyTimer.Stop();
        };
        Glossary.Changed += OnGlossary; Closed += (_, _) => Glossary.Changed -= OnGlossary; QuickTranslate.Wire(this);
        ShowTab(S.Tab);
    }

    internal MenuBar Bar { get; }
    internal Task<bool> Ask(string title, string message, string ok, string cancel) => Sheets.Confirm(title, message, ok, cancel: cancel);
    void OnVoicesKnown() { if (_tab == 1) UpdateConversationHeaders(); if (_tab == 3) RefreshLanguagesPage(); }

    /// <summary>A picture to read or a PDF or Word document to translate (from the Finder, a drop, or the picker).</summary>
    public void OpenFile(string path)
    {
        var ext = Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
        if (TranslateOcr.Kinds.Contains(ext)) { ShowTab(0); _ = TranslatePhoto(path); }
        else if (FilesWork.Kinds.Contains(ext) || ext == "markdown") { ShowTab(0); _ = TranslateDocument(path); }
        else Toast("Translate opens pictures, PDF, Word, PowerPoint, Excel, EPUB, text, Markdown and subtitle files.");
    }
    async Task OpenAny() { if ((await Pick.Files(this, "Translate a picture or document", "Pictures and documents", false, [.. TranslateOcr.Kinds, .. FilesWork.Kinds])).FirstOrDefault() is { } f) OpenFile(f); }

    /// <summary>Puts text in the Translate tab and translates it.</summary>
    public void TranslateText(string text)
    {
        ShowTab(0);
        _input.Text = text;
        _input.CaretIndex = text.Length;
        TranslateSoon(immediately: true);
    }

    void OnKey(object? sender, KeyEventArgs e)
    {
        if (Sheets.IsOpen || Menu.IsOpen || Bar.Handle(e)) return;
        if (e.KeyModifiers == KeyModifiers.None && e.Key is >= Key.D1 and <= Key.D4 && e.Source is not TextBox) { ShowTab(e.Key - Key.D1); e.Handled = true; }
    }

    void OnModelsChanged()
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(OnModelsChanged); return; }
        UpdateLanguageButtons();
        if (_tab == 0) TranslateSoon(immediately: true, onlyIfWaiting: true);
        if (_tab == 1) UpdateConversationHeaders();
        if (_tab == 3) RefreshLanguagesPage();
    }

    void OnHistoryChanged()
    {
        if (_tab == 2 && !Sheets.IsOpen) BuildSaved();
    }

    // ───────── tabs ─────────

    void BuildTabBar()
    {
        _tabBar.Children.Clear();
        _tabBar.ColumnDefinitions.Clear();
        _tabs.Clear();
        _tabBar.Background = P.Bar;
        for (int i = 0; i < TabNames.Length; i++)
        {
            int idx = i;
            _tabBar.ColumnDefinitions.Add(new ColumnDefinition());
            var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            stack.Children.Add(Ui.Icon(TabGlyphs[i], 22, P.SubText));
            var label = Ui.Text(TabNames[i], 12, P.SubText, FontWeights.SemiBold);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            label.Margin = new Thickness(0, 4, 0, 0);
            stack.Children.Add(label);
            var b = TimeKit.Pressable(stack, () => ShowTab(idx), TabNames[i]);
            b.Height = 60;
            b.MinWidth = 0;
            b.Margin = new Thickness(4, 4, 4, 6);
            Grid.SetColumn(b, i);
            _tabBar.Children.Add(b);
            _tabs.Add(b);
        }
    }

    void ShowTab(int tab)
    {
        tab = Math.Clamp(tab, 0, TabNames.Length - 1);
        if (_tab == 1 && tab != 1) StopListening();
        _tab = tab;
        if (S.Tab != tab) { S.Tab = tab; TranslateApp.SaveSettings(); }
        for (int i = 0; i < _tabs.Count; i++)
        {
            var fg = i == tab ? Skin.AccentInk : P.SubText;
            if (_tabs[i].Child is StackPanel sp) foreach (var t in sp.Children.OfType<TextBlock>()) t.Foreground = fg;
            AutomationProperties.SetItemStatus(_tabs[i], i == tab ? "Selected" : "");
        }
        Actions.Children.Clear();
        _page.Children.Clear();
        TitleText.Text = TabNames[tab];
        SetSubtitle(null);
        switch (tab)
        {
            case 0:
                _page.Children.Add(_textPage);
                AddAction("sf:photo", "Translate a photo", () => _ = PickPhoto());
                UpdateLanguageButtons();
                TranslateSoon(immediately: true);
                break;
            case 1:
                _page.Children.Add(_conversationPage);
                UpdateConversationHeaders();
                _ = TranslateVoice.LookAsync();
                break;
            case 2: BuildSaved(); break;
            default:
                AddAction(Glyph.Refresh, "Update the language list", () => _ = TranslateApp.RefreshCatalog());
                BuildLanguagesPage();
                _ = TranslateVoice.LookAsync();
                break;
        }
        AddAction(Glyph.More, "More", ShowMoreMenu);
    }

    void ShowMoreMenu()
    {
        var lang = _tab == 1 ? S.ConversationB : S.To;
        ShowMenu([
            new MenuItemSpec(Glyph.Volume, "Voice for " + TranslateLanguages.Name(lang) + "…", () => _ = PickVoices(lang)),
            new MenuItemSpec("sf:character.book.closed", "Glossary…", () => _ = GlossarySheet()),
            new MenuItemSpec(Glyph.Settings, "Settings…", ShowSettings),
            new MenuItemSpec("-", "-", null),
            new MenuItemSpec(Glyph.Info, "About the translations", () => _ = About()),
        ], Actions.Children.OfType<FrameworkElement>().LastOrDefault(), null);
    }

    static readonly double[] Rates = [0.75, 0.9, 1.0, 1.15, 1.3, 1.5], Sizes = [20, 26, 32, 38];

    /// <summary>⌘, and the ⋯ menu.</summary>
    public void ShowSettings() => _ = SettingsSheet(S.Look, v => { S.Look = v; TranslateApp.SaveSettings(); }, s =>
    {
        s.Children.Add(SettingsCaption("Text size"));
        var size = new ChoiceChips(["Small", "Medium", "Large", "Extra large"], Array.FindIndex(Sizes, x => Math.Abs(x - S.TextSize) < 0.5)); size.SelectionChanged += i => { S.TextSize = Sizes[i]; TranslateApp.SaveSettings(); RecolourText(); RecolourConversation(); }; s.Children.Add(size);
        s.Children.Add(SettingsCaption("Reading aloud"));
        s.Children.Add(SwitchRow("Speak translations in conversations", "Each translation is read to the other person.", S.SpeakTranslations, v => { S.SpeakTranslations = v; TranslateApp.SaveSettings(); }));
        var speed = Ui.Text("Speed", 14); speed.Margin = new Thickness(0, 12, 0, 0); s.Children.Add(speed);
        var rate = new ChoiceChips(Rates.Select(r => r.ToString("0.##", System.Globalization.CultureInfo.CurrentCulture) + "×").ToList(), Array.FindIndex(Rates, r => Math.Abs(r - S.SpeechRate) < 0.01)); rate.SelectionChanged += i => { S.SpeechRate = Rates[i]; TranslateApp.SaveSettings(); }; s.Children.Add(rate);
        var note = Ui.Text("Voices are macOS' own; choose one per language in Languages. Listening uses Apple's speech recognition on this Mac only.", 12, Skin.SubText, wrap: true); note.Margin = new Thickness(0, 8, 0, 0); s.Children.Add(note); MoreSettings(s);
    });

    Task About() => Sheets.Show<bool?>(done =>
    {
        var s = new StackPanel();
        s.Children.Add(SheetHost.Header("About the translations"));
        foreach (var para in new[]
        {
            "Translations run on this Mac with Firefox Translations' engine (Mozilla's Bergamot, MPL-2.0) and Mozilla's translation models (MPL-2.0), downloaded one language at a time from Mozilla's servers — the same files Firefox uses. Each file is checked against its SHA-256 before it's used. Once a language is downloaded, nothing you translate leaves this Mac.",
            "Languages pair with English; between two other languages the text goes through English (German → English → French), so it's a little less exact.",
            "Conversation mode listens with Apple's speech recognition, only in languages macOS has downloaded, and speaks with macOS' voices. Photos, the screen and the camera are read with macOS' own text recognition. All of it happens on this Mac.",
            "Machine translation makes mistakes. Don't rely on it for medical, legal or safety matters.",
        })
        {
            var t = Ui.Text(para, 15, Skin.Text, wrap: true);
            t.Margin = new Thickness(0, 0, 0, 12);
            s.Children.Add(t);
        }
        var ok = new GlassButton(null, "OK", accent: true);
        ok.Click += () => done(true);
        s.Children.Add(SheetHost.Buttons(ok));
        return s;
    }, 600);

    // ───────── shared bits ─────────

    /// <summary>A round icon button for the cards (48 px, touch sized).</summary>
    GlassButton Tool(string glyph, string name, Action act, double size = 40)
    {
        var b = new GlassButton(glyph, null, circle: true, glyphSize: size * 0.4) { Width = size, Height = size, MinWidth = size, MinHeight = size, Margin = new Thickness(0, 0, 2, 0) };
        b.SetRest(Brushes.Transparent);
        b.SetForeground(P.Text);
        AutomationProperties.SetName(b, name);
        b.ToolTip = name;
        b.Click += act;
        return b;
    }

    /// <summary>A big pill naming a language with a chevron: click to choose another.</summary>
    GlassButton LanguagePill(Action act, string name)
    {
        var b = new GlassButton(null, "") { Height = 48, MinWidth = 0, HorizontalAlignment = HorizontalAlignment.Stretch, CornerRadius = new CornerRadius(24), Padding = new Thickness(12, 0, 12, 0) };
        b.SetRest(P.Card);
        b.SetForeground(P.Text);
        AutomationProperties.SetName(b, name);
        b.Click += act;
        return b;
    }

    void SetPill(GlassButton b, string code, string? note = null)
    {
        var name = code == TranslateApp.Detect ? "Detect language" : TranslateLanguages.Name(code);
        var row = new DockPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var t = Ui.Text(name, 17, P.Text, FontWeights.SemiBold);
        t.TextTrimming = TextTrimming.CharacterEllipsis;
        if (note is not null) { t.Text = null; t.Inlines!.Add(new Run(name)); t.Inlines.Add(new Run(" · " + note) { Foreground = P.SubText, FontWeight = FontWeights.Normal, FontSize = Skin.Fs(15) }); }
        var chev = Ui.Icon("sf:chevron.down", 12, P.SubText);
        chev.Margin = new Thickness(8, 2, 0, 0);
        DockPanel.SetDock(chev, Dock.Right);
        row.Children.Add(chev);
        row.Children.Add(t);
        b.Child = row;
        AutomationProperties.SetName(b, name + (note is null ? "" : ", " + note) + ". Choose language");
    }

    TextBox BigTextBox(bool readOnly) => new()
    {
        AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Classes = { "plain" }, Foreground = P.Text, CaretBrush = P.Text, FontFamily = Skin.UiFont, FontSize = Skin.Fs(S.TextSize), IsReadOnly = readOnly,
        SelectionBrush = Skin.AccentSoft, Padding = new Thickness(2), MaxLength = readOnly ? 0 : LongText.Most, VerticalContentAlignment = VerticalAlignment.Top, MinHeight = 0,
    };

    async void Copy(string text, string what = "Copied")
    {
        if (string.IsNullOrEmpty(text)) return;
        try { await Ui.Copy(this, text); Toast(what); }
        catch (Exception ex) { Toast("Couldn't copy: " + ex.Message); }
    }

    /// <summary>macOS' share menu for some text.</summary>
    void Share(Control at, string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        if (!MacParts.Share(at, text)) Copy(text, "Sharing isn't available here: copied instead");
    }

    void OnSpeakingChanged(bool on, object? owner)
    {
        UpdateSpeakButtons();
        if (!on) ConversationSpeechEnded(owner);
    }
}
