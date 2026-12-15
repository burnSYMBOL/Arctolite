using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Arctolite.Core.Apps.Translate;
using Arctolite.UI.Apps.Calendar;

namespace Arctolite.UI.Apps.Translate;

/// <summary>
/// One Arctolite Translate window: Translate, Conversation, Saved (history and favourites) and Languages tabs at the
/// bottom, like Apple's Translate. Keys: 1–4 switch tabs, Ctrl+Enter translates now, Ctrl+Shift+S swaps languages.
/// </summary>
public sealed partial class TranslateWindow : AppWindow
{
    static TranslateSettings S => TranslateApp.Settings;
    static readonly string[] TabNames = { "Translate", "Conversation", "Saved", "Languages" };
    static readonly string[] TabGlyphs = { "", "", "", "" };
    static SolidColorBrush Accent => Theme.AccentBrush; // the shared Arctolite accent
    static SolidColorBrush AccentSoft => Theme.AccentSoft; // the shared accent, soft (live)


    readonly Grid _page = new();
    readonly Grid _tabBar = new();
    readonly List<GlassButton> _tabs = new();
    int _tab;
    BergamotEngine? _engine;
    readonly TranslateVoice _voice = new();

    int _engineUsers;
    bool _closed;
    /// <summary>The engine (and its models, a few hundred MB) is let go after a while unused; the next translation starts it again.</summary>
    readonly System.Windows.Threading.DispatcherTimer _engineIdle = new() { Interval = TimeSpan.FromMinutes(5) };

    /// <summary>Translates through the window's engine, starting it if needed.</summary>
    async Task<string> TranslateWithEngine(IReadOnlyList<InstalledPair> legs, string text)
    {
        // A turn or a translation finishing after the window closed mustn't start a new hidden engine on it.
        if (_closed) throw new ObjectDisposedException(nameof(TranslateWindow), "The window was closed.");
        _engineIdle.Stop();
        _engineUsers++;
        try { return await (_engine ??= new BergamotEngine(this, TranslateApp.Store)).TranslateAsync(legs, text); }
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
        MinWidth = 420;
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
        PreviewKeyDown += OnKey;
        Closed += (_, _) =>
        {
            _closed = true;
            TranslateApp.ModelsChanged -= OnModelsChanged;
            TranslateApp.HistoryChanged -= OnHistoryChanged;
            CommitHistory();
            StopListening();
            _voice.Dispose();
            _engineIdle.Stop();
            _engine?.Dispose();
            _debounce.Stop();
            _historyTimer.Stop();
        };
        ShowTab(S.Tab);
        Loaded += (_, _) => _ = TranslateApp.RefreshCatalog();
    }

    /// <summary>Text to translate, a picture to read, or a PDF / Word document to translate (from the command line or another app).</summary>
    public void OpenArgument(string arg)
    {
        var ext = Path.GetExtension(arg).ToLowerInvariant();
        if (ext is ".png" or ".jpg" or ".jpeg" or ".bmp" or ".gif" or ".tif" or ".tiff" or ".webp" && File.Exists(arg)) { ShowTab(0); _ = TranslatePhoto(arg); }
        else if (ext is ".pdf" or ".docx" && File.Exists(arg)) { ShowTab(0); _ = TranslateDocument(arg); }
        else TranslateText(arg);
    }

    /// <summary>Puts text in the Translate tab and translates it.</summary>
    public void TranslateText(string text)
    {
        ShowTab(0);
        _input.Text = text;
        _input.CaretIndex = _input.Text.Length;
        TranslateSoon(immediately: true);
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        if (Sheets.IsOpen) return;
        var mods = Keyboard.Modifiers;
        if (mods == ModifierKeys.Alt && e.SystemKey is >= Key.D1 and <= Key.D4) { ShowTab(e.SystemKey - Key.D1); e.Handled = true; }
        else if (mods == ModifierKeys.None && e.Key is >= Key.D1 and <= Key.D4 && e.OriginalSource is not TextBox) { ShowTab(e.Key - Key.D1); e.Handled = true; }
        else if (mods == ModifierKeys.Control && e.Key == Key.Enter && _tab == 0) { TranslateSoon(immediately: true); e.Handled = true; }
        else if (mods == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.S && _tab == 0) { Swap(); e.Handled = true; }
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
            b.Height = 64;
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
            var fg = i == tab ? Accent : P.SubText;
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
                AddAction("", "Translate a photo", () => _ = PickPhoto());
                UpdateLanguageButtons();
                TranslateSoon(immediately: true);
                break;
            case 1:
                _page.Children.Add(_conversationPage);
                UpdateConversationHeaders();
                break;
            case 2: BuildSaved(); break;
            default:
                AddAction(Glyph.Refresh, "Update the language list", () => _ = TranslateApp.RefreshCatalog(force: true));
                BuildLanguagesPage();
                break;
        }
        AddAction(Glyph.More, "Translate settings", ShowSettingsMenu);
    }

    void ShowSettingsMenu()
    {
        var items = LookMenuItems(S.Look, look => { S.Look = look; TranslateApp.SaveSettings(); SetLook(look); });
        items.Add(new MenuItemSpec("-", "-", null));
        items.Add(new MenuItemSpec(S.SpeakTranslations ? Glyph.Check : "", "Speak translations in conversations", () => { S.SpeakTranslations = !S.SpeakTranslations; TranslateApp.SaveSettings(); }));
        var voiceLang = _tab == 1 ? S.ConversationB : S.To;
        items.Add(new MenuItemSpec(Glyph.Volume, "Voices (" + TranslateLanguages.Name(voiceLang) + ")…", () => _ = PickVoices(voiceLang),
            Hint: TranslateVoice.VoiceFor(voiceLang) is { } v ? "Reading with " + v.Name : "No voice yet: natural voices can be downloaded"));
        items.Add(new MenuItemSpec("", "Listening: " + ListenName(S.Listen) + "…", () => _ = PickListen()));
        items.Add(new MenuItemSpec("", "Speaking speed: " + S.SpeechRate.ToString("0.0#", System.Globalization.CultureInfo.CurrentCulture) + "×…", () => _ = PickRate()));
        items.Add(new MenuItemSpec("", "Text size…", () => _ = PickTextSize()));
        items.Add(new MenuItemSpec("-", "-", null));
        items.Add(new MenuItemSpec(Glyph.Info, "About the translations", () => _ = About()));
        ShowMenu(items, Actions.Children.OfType<FrameworkElement>().LastOrDefault(), "Translate");
    }

    static string ListenName(ListenPreference p) => p switch
    {
        ListenPreference.Windows => "Windows speech recognition",
        ListenPreference.Vosk => "Vosk (offline)",
        _ => "Automatic",
    };

    async Task PickListen()
    {
        var opts = new[] { ListenPreference.Automatic, ListenPreference.Vosk, ListenPreference.Windows };
        int i = await TimeKit.PickOne(Sheets, "Listening", opts.Select(ListenName).ToList(), Array.IndexOf(opts, S.Listen),
            "Automatic uses a downloaded Vosk model (fully offline) when there is one, otherwise Windows speech recognition (which needs Online speech recognition switched on in Windows Settings › Privacy & security › Speech).");
        if (i < 0) return;
        S.Listen = opts[i];
        TranslateApp.SaveSettings();
        UpdateConversationHeaders();
    }

    async Task PickRate()
    {
        var rates = new[] { 0.75, 0.9, 1.0, 1.15, 1.3, 1.5 };
        int i = await TimeKit.PickOne(Sheets, "Speaking speed", rates.Select(r => r.ToString("0.0#", System.Globalization.CultureInfo.CurrentCulture) + "×").ToList(),
            Array.FindIndex(rates, r => Math.Abs(r - S.SpeechRate) < 0.01));
        if (i < 0) return;
        S.SpeechRate = rates[i];
        TranslateApp.SaveSettings();
    }

    async Task PickTextSize()
    {
        var sizes = new[] { 20.0, 26, 32, 38 };
        int i = await TimeKit.PickOne(Sheets, "Text size", new[] { "Small", "Medium", "Large", "Extra large" }, Array.FindIndex(sizes, x => Math.Abs(x - S.TextSize) < 0.5));
        if (i < 0) return;
        S.TextSize = sizes[i];
        TranslateApp.SaveSettings();
        RecolourText();
        RecolourConversation();
    }

    Task About() => Sheets.Show<bool?>(done =>
    {
        var s = new StackPanel();
        s.Children.Add(SheetHost.Header("About the translations"));
        foreach (var para in new[]
        {
            "Translations run on this PC with Firefox Translations' engine (Mozilla's Bergamot, MPL-2.0) and Mozilla's translation models (MPL-2.0), downloaded one language at a time from Mozilla's servers — the same files Firefox uses. Each file is checked against its SHA-256 before it's used. Once a language is downloaded, nothing you translate leaves this PC.",
            "Languages pair with English; between two other languages the text goes through English (German → English → French), so it's a little less exact.",
            "Conversation mode listens with Vosk (Apache-2.0 models, downloaded per language) or Windows speech recognition, and speaks with Windows' voices (or Arctolite AI's Piper voice for English). Photos are read with Windows' own text recognition.",
            "Machine translation makes mistakes. Don't rely on it for medical, legal or safety matters.",
        })
        {
            var t = Ui.Text(para, 15, Theme.Text, wrap: true);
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
    GlassButton Tool(string glyph, string name, Action act, double size = 48)
    {
        var b = new GlassButton(glyph, null, circle: true, glyphSize: size * 0.4) { Width = size, Height = size, MinWidth = size, MinHeight = size, Margin = new Thickness(0, 0, 6, 0) };
        b.SetRest(Brushes.Transparent);
        b.SetForeground(P.Text);
        AutomationProperties.SetName(b, name);
        b.ToolTip = name;
        b.Click += act;
        return b;
    }

    /// <summary>A big pill naming a language with a chevron: tap to choose another.</summary>
    GlassButton LanguagePill(Action act, string name)
    {
        var b = new GlassButton(null, "") { Height = 52, HorizontalAlignment = HorizontalAlignment.Stretch, CornerRadius = new CornerRadius(26), Padding = new Thickness(16, 0, 16, 0) };
        b.SetRest(P.Card);
        b.SetForeground(P.Text);
        AutomationProperties.SetName(b, name);
        b.Click += act;
        return b;
    }

    void SetPill(GlassButton b, string code, string? note = null)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var name = code == TranslateApp.Detect ? "Detect language" : TranslateLanguages.Name(code);
        var t = Ui.Text(name, 17, P.Text, FontWeights.SemiBold);
        t.TextTrimming = TextTrimming.CharacterEllipsis;
        row.Children.Add(t);
        if (note is not null)
        {
            var n = Ui.Text(" · " + note, 15, P.SubText);
            n.TextTrimming = TextTrimming.CharacterEllipsis;
            row.Children.Add(n);
        }
        var chev = Ui.Icon("", 12, P.SubText);
        chev.Margin = new Thickness(8, 2, 0, 0);
        row.Children.Add(chev);
        b.Child = row;
        AutomationProperties.SetName(b, name + (note is null ? "" : ", " + note) + ". Choose language");
    }

    TextBox BigTextBox(bool readOnly)
    {
        var t = new TextBox
        {
            AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, BorderThickness = new Thickness(0), Background = Brushes.Transparent,
            Foreground = P.Text, CaretBrush = P.Text, FontFamily = Theme.UiFont, FontSize = Theme.Fs(S.TextSize), IsReadOnly = readOnly,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            SelectionBrush = Accent, Padding = new Thickness(2), MaxLength = TranslateHistory.MaxText,
        };
        ScrollViewer.SetPanningMode(t, PanningMode.VerticalOnly);
        return t;
    }

    void Copy(string text, string what = "Copied")
    {
        if (string.IsNullOrEmpty(text)) return;
        try { Clipboard.SetText(text); Toast(what); }
        catch (Exception ex) { Toast("Couldn't copy: " + ex.Message); }
    }

    /// <summary>Windows' Share sheet for some text.</summary>
    void Share(string title, string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        try
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            var dtm = Windows.ApplicationModel.DataTransfer.DataTransferManagerInterop.GetForWindow(hwnd);
            void Handler(Windows.ApplicationModel.DataTransfer.DataTransferManager sender, Windows.ApplicationModel.DataTransfer.DataRequestedEventArgs e)
            {
                e.Request.Data.Properties.Title = title;
                e.Request.Data.SetText(text);
                sender.DataRequested -= Handler;
            }
            dtm.DataRequested += Handler;
            Windows.ApplicationModel.DataTransfer.DataTransferManagerInterop.ShowShareUIForWindow(hwnd);
        }
        catch (Exception ex)
        {
            Arctolite.Services.Log.Info("Translate share: " + ex.Message);
            Copy(text, "Sharing isn't available here: copied instead");
        }
    }

    void OnSpeakingChanged(bool on, object? owner)
    {
        UpdateSpeakButtons();
        if (!on) ConversationSpeechEnded(owner);
    }
}
