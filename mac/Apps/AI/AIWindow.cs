using Arctolite.Core.Apps.AI;
using Arctolite.Services;

namespace Arctolite.UI.Apps.AI;

/// <summary>
/// Arctolite AI's window: history on the left (a drawer on narrow windows), the conversation in the middle and a
/// floating glass composer at the bottom. Talks to the engine only through <see cref="IAIEngine"/>.
/// </summary>
internal sealed partial class AIWindow : AppWindow, IChatHost
{
    static AIWindowPrefs Prefs => AIApp.Prefs;

    double ActualWidth => Bounds.Width; double ActualHeight => Bounds.Height;
    readonly IAIEngine _engine; // the engine this window subscribed to (events are removed from it on close)
    readonly List<ChatTurn> _turns = new();
    /// <summary>The messages on screen (for the checks).</summary>
    internal IReadOnlyList<ChatTurn> Turns => _turns;
    long _conversationId;
    bool _awaitingConversation;
    string _conversationTitle = "";
    bool _narrow, _drawerOpen;
    bool _stick = true;

    // Built by BuildLayout (again when the look changes).
    Grid _layout = new();
    Border _historyPane = new();
    StackPanel _historyList = new();
    GlassTextBox _historySearch = new("Search chats");
    Grid _drawer = new();
    Grid _main = new();
    ScrollViewer _chatScroll = new();
    StackPanel _chat = new();
    Border _empty = new();
    GlassButton _jump = new(null);
    Border _dropHint = new();
    GlassButton? _sideButton, _moreButton, _privateButton;
    Border _statusPill = new();
    Ellipse _statusDot = new();
    TextBlock _statusText = new(), _usageText = new();

    readonly DispatcherTimer _usageTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    readonly DispatcherTimer _renderTimer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(40) };
    readonly Debouncer _searchDebounce = new(TimeSpan.FromMilliseconds(220));
    bool _usageBusy;
    ResourceUsage? _usage;
    int _historyVersion;

    public AIWindow() : base(AIApp.Info, Prefs.Look, 1180, 820)
    {
        _engine = AIApp.Engine;
        MinWidth = 480;
        SourceBadge.FetchIcons = Prefs.ShowSiteIcons;
        SetSubtitle(null);
        BuildComposer();
        BuildLayout();
        BuildActions();

        _engine.StatusChanged += OnStatusChanged;
        InitVoice(); // AIWindow.Voice.cs
        InitQuick(); // the quick-ask bar, staying in the menu bar (AIWindow.Quick.cs)
        InitSheets(); // models, library, lock, auto-delete (AIWindow.Privacy.cs)
        InitIdle(); // hold the model while in front, warm it on input (AIWindow.Idle.cs)
        AskFromSheet = Ask; // sheets hook: a tool's example asks in this chat
        _ = Task.Run(ImagePrep.CleanTemp);

        _usageTimer.Tick += (_, _) => RefreshUsage();
        // Streamed text isn't laid out while nobody can see the chat; it all appears at once when seen again.
        _renderTimer.Tick += (_, _) => { if (WindowState != WindowState.Minimized) FlushRender(); };
        PropertyChanged += (_, e) => { if (e.Property == WindowStateProperty || e.Property == IsVisibleProperty) { if (WindowState != WindowState.Minimized) FlushRender(); UpdateUsageTimer(); } };
        SizeChanged += (_, _) => { UpdateNarrow(); PlacePage(); UpdateComposerHeight(); UpdateCompareLayout(); UpdateUsageText(); };
        LookChanged += OnLookChanged;
        this.OnPreviewKeyDown(OnKey);
        DragDrop.SetAllowDrop(this, true);
        DragDrop.AddDragOverHandler(this, OnDragOver);
        DragDrop.AddDragLeaveHandler(this, (_, _) => _dropHint.Visibility = Visibility.Collapsed);
        DragDrop.AddDropHandler(this, OnDrop);
        Opened += (_, _) => OnLoaded();
        Closing += (_, _) => { FlushDeletes(); ClosePage(quiet: true); };
        Closed += (_, _) =>
        {
            _askCts?.Cancel();
            ForgetPrivatePictures(_turns);
            ShutDownVoice();
            _usageTimer.Stop();
            _renderTimer.Stop();
            _engine.StatusChanged -= OnStatusChanged;
            AIApp.SavePrefs();
        };
        UpdateStatus(_engine.Status);
        RenderChat();
        RefreshHistory();
    }

    void OnLoaded()
    {
        UpdateNarrow(force: true);
        UpdateComposerHeight();
        UpdateCompareLayout();
        UpdateUsageTimer();
        FocusComposer();
        if (!_engine.IsInstalled) Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => _ = ShowSetup());
        else if (PreloadWanted && _engine.Status.State is AIState.Stopped or AIState.NotInstalled or AIState.Failed) _ = StartEngine(); // Settings › Performance
    }

    /// <summary>Loads the model in the background so the first answer doesn't wait for it.</summary>
    async Task StartEngine()
    {
        try { await _engine.StartAsync(CancellationToken.None); }
        catch (Exception ex) { Log.Warn("AI start: " + ex.Message); Toast("The model couldn't start: " + MacEngine.Say(ex.Message.Split('\n')[0])); }
    }

    /// <summary>Files opened with the app (Finder, the Dock): attached to a new question.</summary>
    internal void OpenFiles(IReadOnlyList<string> files) { AIApp.ShowWindow(); WhenUnlocked(() => { AttachFiles(files); FocusComposer(); }); }

    internal void OpenSettings() { if (!_locked) _ = ShowSettings(); }

    /// <summary>The menu bar: what the buttons do, with their keys. (Keys that belong to typing stay with the text box.)</summary>
    internal void FillMenuBar(NativeMenu bar)
    {
        NativeMenuItem Item(string text, Action act, Key key = Key.None, KeyModifiers mods = KeyModifiers.Meta)
        {
            var i = new NativeMenuItem(text); if (key != Key.None) i.Gesture = new KeyGesture(key, mods);
            i.Click += (_, _) => { if (!_locked && !Sheets.IsOpen) act(); }; return i;
        }
        void Menu(string title, params NativeMenuItemBase[] items) { var m = new NativeMenu(); foreach (var i in items) m.Items.Add(i); bar.Items.Add(new NativeMenuItem(title) { Menu = m }); }
        const KeyModifiers shift = KeyModifiers.Meta | KeyModifiers.Shift;
        Menu("Chat", Item("New Chat", NewChat, Key.N), Item("New Private Chat", StartPrivateChat, Key.N, shift), new NativeMenuItemSeparator(), Item("Attach Files…", () => _ = PickFiles(), Key.O), Item("Export Chat…", () => _ = ExportCurrentChat(), Key.E), new NativeMenuItemSeparator(), Item("Find in This Chat", FindInChat, Key.F), Item("Search Chats", FocusHistorySearch, Key.K), Item("Show or Hide Chats", ToggleHistory, Key.S, KeyModifiers.Meta | KeyModifiers.Control));
        Menu("Answer", Item("Web Search On or Off", ToggleWeb, Key.S, shift), Item("Tools…", ShowToolsList, Key.OemQuestion), Item("Speak Your Question", () => _ = Dictate(), Key.D, shift), Item("Voice Chat", () => _ = StartVoiceChat(), Key.V, shift), new NativeMenuItemSeparator(), Item("Answer with Another Model…", () => OneOffModelMenu(_composer), Key.M, shift), new NativeMenuItemSeparator(), Item("Answer Again", () => { if (_turns.LastOrDefault() is { IsUser: false } t) Regenerate(t); }, Key.R), Item("Copy the Last Answer", CopyLastAnswer, Key.C, shift));
        Menu("Go", Item("Models", () => _ = ShowModels()), Item("Tools", () => _ = ShowTools()), Item("Search My Files", () => _ = ShowLibrary()), Item("Privacy and Network Log", () => _ = ShowPrivacy()), Item("Keyboard Shortcuts", () => _ = ShowShortcuts(), Key.OemQuestion, shift));
    }

    void CopyLastAnswer() { if (_turns.LastOrDefault(t => !t.IsUser && t.Text.Length > 0) is { } t) Copy(Md.Plain(CitationTidy.DropUnknown(t.Text.ToString(), t.Sources.Count), keepCitations: true), "Copied"); }

    // ───────── layout ─────────

    void BuildActions()
    {
        Leading.Children.Clear();
        Actions.Children.Clear();
        _sideButton = IconButton("sf:sidebar.left", "Chats (⌘K to search)", ToggleHistory);
        _sideButton.Margin = new Thickness(0, 0, 10, 0);
        Leading.Children.Add(_sideButton);

        AddModelChip(); // AIWindow.Models.cs
        BuildStatusPill();
        Actions.Children.Add(_statusPill);
        _privateButton = AddAction("sf:eye.slash", "Private chat (⇧⌘N)", TogglePrivate);
        AddAction("sf:square.and.pencil", "New chat (⌘N)", NewChat);
        AddAction(Glyph.Settings, "Settings (⌘,)", () => _ = ShowSettings());
        _moreButton = AddAction(Glyph.More, "More", () => MoreMenu(_moreButton));
        UpdatePrivateLook();
    }

    void BuildLayout()
    {
        Body.Children.Clear();
        _layout = new Grid();
        _layout.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(300)));
        _layout.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));

        BuildHistoryPane();

        // The conversation.
        _main = new Grid(); _findAgain = _findBar is not null; _findBar = null; _findBox = null; _hits.Clear(); _hit = -1;
        _chat = new StackPanel { MaxWidth = 820, Margin = new Thickness(24, 8, 24, 170) };
        _chatScroll = new ScrollViewer { Content = _chat, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
        _chatScroll.ScrollChanged += OnChatScroll;
        _main.Children.Add(_chatScroll);
        _empty = new Border { Child = BuildEmptyState(), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(24, 0, 24, 150) };
        _main.Children.Add(_empty);

        _jump = new GlassButton("", null, circle: true, glyphSize: 16) { Width = 34, Height = 34, MinWidth = 34, MinHeight = 34, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Visibility = Visibility.Collapsed };
        _jump.SetRest(P.Bar);
        _jump.BorderBrush = P.Line;
        _jump.SetForeground(P.Text);
        _jump.ToolTip = "Jump to the latest";
        AutomationProperties.SetName(_jump, "Jump to the latest");
        _jump.Click += () => { _stick = true; ScrollToEnd(animated: true); };
        _main.Children.Add(_jump);

        _composerHost.HorizontalAlignment = HorizontalAlignment.Stretch;
        _composerHost.VerticalAlignment = VerticalAlignment.Bottom;
        if (_composerHost.Parent is Panel old) old.Children.Remove(_composerHost);
        RestyleComposer();
        _main.Children.Add(_composerHost);

        _dropHint = new Border
        {
            Visibility = Visibility.Collapsed, Margin = new Thickness(16), CornerRadius = new CornerRadius(28), BorderThickness = new Thickness(2),
            BorderBrush = P.AccentText, Background = Skin.AccentSoft, IsHitTestVisible = false,
        };
        var dropText = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        dropText.Children.Add(Ui.Icon("", 34, P.Text));
        var dt = Ui.Text("Drop to ask about these files", 18, P.Text, FontWeights.SemiBold);
        dt.Margin = new Thickness(0, 10, 0, 0);
        dropText.Children.Add(dt);
        _dropHint.Child = dropText;
        _main.Children.Add(_dropHint);

        Grid.SetColumn(_main, 1);
        _layout.Children.Add(_historyPane);
        _layout.Children.Add(_main);

        // On narrow windows the history slides over the chat.
        _drawer = new Grid { Visibility = Visibility.Collapsed };
        var dim = new Border { Background = Skin.Dim };
        dim.OnClick(() => ShowDrawer(false));
        _drawer.Children.Add(dim);
        Grid.SetColumnSpan(_drawer, 3);
        _layout.Children.Add(_drawer);
        Body.Children.Add(_layout); if (_page is not null) ShowPage();
        UpdateNarrow(force: true);
    }

    void OnLookChanged()
    {
        Prefs.Look = P.Chosen;
        double offset = _chatScroll.VerticalOffset;
        BuildActions();
        BuildLayout();
        RenderChat(); if (_findAgain) Dispatcher.UIThread.Post(FindInChat, DispatcherPriority.Loaded);
        RenderHistory();
        UpdateStatus(_engine.Status);
        RestyleVoice();
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { if (_stick) ScrollToEnd(false); else _chatScroll.ScrollToVerticalOffset(offset); });
    }

    void UpdateNarrow(bool force = false)
    {
        bool narrow = ActualWidth > 0 && ActualWidth < 900;
        if (narrow == _narrow && !force) return;
        _narrow = narrow;
        _drawer.Children.Remove(_historyPane);
        _layout.Children.Remove(_historyPane);
        if (_narrow)
        {
            _layout.ColumnDefinitions[0].Width = new GridLength(0);
            _historyPane.HorizontalAlignment = HorizontalAlignment.Left;
            _historyPane.Width = Math.Min(320, Math.Max(260, ActualWidth - 60));
            _historyPane.Background = P.Solid;
            _historyPane.Visibility = Visibility.Visible;
            _drawer.Children.Add(_historyPane);
            _drawer.Visibility = _drawerOpen ? Visibility.Visible : Visibility.Collapsed;
        }
        else
        {
            _drawerOpen = false;
            _drawer.Visibility = Visibility.Collapsed;
            _historyPane.Width = double.NaN;
            _historyPane.RenderTransform = null; // the drawer's slide may have left it off to the side
            _historyPane.HorizontalAlignment = HorizontalAlignment.Stretch;
            _historyPane.Background = Brushes.Transparent;
            _layout.Children.Add(_historyPane);
            Grid.SetColumn(_historyPane, 0);
            _layout.ColumnDefinitions[0].Width = Prefs.HistoryOpen ? new GridLength(300) : new GridLength(0);
            _historyPane.Visibility = Prefs.HistoryOpen ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    void ToggleHistory()
    {
        if (_narrow) { ShowDrawer(!_drawerOpen); return; }
        Prefs.HistoryOpen = !Prefs.HistoryOpen;
        UpdateNarrow(force: true);
    }

    void ShowDrawer(bool open)
    {
        _drawerOpen = open;
        if (!_narrow) return;
        if (open)
        {
            _drawer.Visibility = Visibility.Visible;
            var move = new TranslateTransform(-_historyPane.Width, 0);
            _historyPane.RenderTransform = move;
            Anim.To(move, TranslateTransform.XProperty, 0, 280, Anim.Decelerate);
        }
        else if (_historyPane.RenderTransform is TranslateTransform t && _drawer.Visibility == Visibility.Visible)
            Anim.To(t, TranslateTransform.XProperty, -_historyPane.ActualWidth, 200, Anim.EaseIn, () => { if (!_drawerOpen) _drawer.Visibility = Visibility.Collapsed; });
        else _drawer.Visibility = Visibility.Collapsed;
    }

    Control? _emptyIcon;
    FrameworkElement BuildEmptyState()
    {
        var s = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 720 };
        var icon = _emptyIcon = ChatUi.Sparkle(54, P.AccentText);
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        s.Children.Add(icon);
        var title = Ui.Text("What do you want to know?", 28, P.Text, FontWeights.Bold);
        title.FontFamily = Skin.DisplayFont;
        title.HorizontalAlignment = HorizontalAlignment.Center;
        title.Margin = new Thickness(0, 16, 0, 6);
        s.Children.Add(title);
        var sub = Ui.Text("Private: answered on this Mac. Turn on the globe to search the web and get sources.", 15, P.SubText, wrap: true);
        sub.TextAlignment = TextAlignment.Center;
        sub.HorizontalAlignment = HorizontalAlignment.Center;
        s.Children.Add(sub);
        var chips = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 24, 0, 0) };
        foreach (var (glyph, text, web) in Starters)
        {
            var b = new GlassButton(glyph, text, glyphSize: 15) { Margin = new Thickness(5), MinHeight = 38 };
            b.SetRest(P.Card);
            b.BorderBrush = P.Line;
            b.SetForeground(P.Text);
            b.Click += () =>
            {
                if (web != _web) { _web = web; UpdateWebButton(); }
                Send(text);
            };
            chips.Children.Add(b);
        }
        s.Children.Add(chips);
        return s;
    }

    static readonly (string glyph, string text, bool web)[] Starters =
    {
        ("", "What's in the news today?", true),
        ("", "Explain how a heat pump works, simply", false),
        ("", "Write a Python script that renames photos by date", false),
        ("", "Help me write a polite email declining a meeting", false),
        ("", "Plan a 3-day trip to Lisbon", true),
        ("", "Summarise the pros and cons of electric cars", true),
    };

    // ───────── status pill and resource monitor ─────────

    void BuildStatusPill()
    {
        _statusDot = new Ellipse { Width = 9, Height = 9, VerticalAlignment = VerticalAlignment.Center };
        _statusText = Ui.Text("", 13, P.Text, FontWeights.SemiBold);
        _statusText.Margin = new Thickness(8, 0, 0, 0);
        _usageText = Ui.Text("", 12, P.SubText);
        _usageText.Margin = new Thickness(10, 0, 0, 0);
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(_statusDot);
        row.Children.Add(_statusText);
        row.Children.Add(_usageText);
        _statusPill = new Border
        {
            Child = row, Background = P.Card, BorderBrush = P.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(20),
            Padding = new Thickness(14, 0, 14, 0), Height = 30, Margin = new Thickness(0, 0, 6, 0), Cursor = Cursors.Hand, Focusable = true,
        };
        _statusPill.OnClick(StatusMenu);
        _statusPill.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space) { e.Handled = true; StatusMenu(); } };
        AutomationProperties.SetLiveSetting(_statusPill, AutomationLiveSetting.Polite);
    }

    void OnStatusChanged(AIStatus s) => Dispatcher.BeginInvoke(() => UpdateStatus(s));

    void UpdateStatus(AIStatus s)
    {
        (string text, Color color) = s.State switch
        {
            AIState.NotInstalled => ("Not installed", Color.FromRgb(0x8E, 0x8E, 0x93)),
            AIState.Downloading => (s.Progress is { } p ? $"Downloading {p:P0}" : "Downloading", Color.FromRgb(0x0A, 0x84, 0xFF)),
            AIState.Starting => ("Loading", Color.FromRgb(0xFF, 0x9F, 0x0A)),
            AIState.Ready => ("Ready", Color.FromRgb(0x30, 0xD1, 0x58)),
            AIState.Busy => ("Busy", Color.FromRgb(0x0A, 0x84, 0xFF)),
            AIState.Stopped => ("Asleep", Color.FromRgb(0x8E, 0x8E, 0x93)),
            _ => ("Error", Color.FromRgb(0xFF, 0x45, 0x3A)),
        };
        _statusText.Text = text;
        _statusDot.Fill = new SolidColorBrush(color);
        _statusPill.ToolTip = string.IsNullOrWhiteSpace(s.Message) ? text : MacEngine.Say(s.Message);
        UpdateUsageTimer();
        AutomationProperties.SetName(_statusPill, "Model: " + text + (string.IsNullOrWhiteSpace(s.Message) ? "" : ". " + s.Message));
        UpdateUsageText();
    }

    void UpdateUsageTimer()
    {
        bool on = IsVisible && IsActive && WindowState != WindowState.Minimized && _engine.Status.State is AIState.Busy or AIState.Starting; // a number that changes only while the model works
        if (on == _usageTimer.IsEnabled) return;
        if (on) _usageTimer.Start(); else _usageTimer.Stop();
        RefreshUsage();
    }

    async void RefreshUsage()
    {
        if (_usageBusy) return;
        _usageBusy = true;
        try
        {
            var engine = _engine;
            _usage = await Task.Run(engine.Usage);
            UpdateUsageText();
        }
        catch (Exception ex) { Log.Warn("AI usage: " + ex.Message); }
        finally { _usageBusy = false; }
    }

    void UpdateUsageText()
    {
        var u = _usage;
        if (u is null || ActualWidth < 1000) { _usageText.Visibility = Visibility.Collapsed; return; }
        bool running = u.ModelProcessBytes > 0 && _engine.Status.State is AIState.Ready or AIState.Busy or AIState.Starting;
        _usageText.Text = running ? Bytes(u.ModelProcessBytes) : "";
        _usageText.ToolTip = running
            ? $"Model memory: {Bytes(u.ModelProcessBytes)}\nFree memory: {Bytes(u.SystemFreeBytes)} of {Bytes(u.SystemTotalBytes)}"
            : $"Free memory: {Bytes(u.SystemFreeBytes)} of {Bytes(u.SystemTotalBytes)}";
        _usageText.Visibility = _usageText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    internal static string Bytes(long b) => b >= 1L << 30 ? $"{b / (double)(1L << 30):0.0} GB" : b >= 1L << 20 ? $"{b / (double)(1L << 20):0} MB" : $"{Math.Max(0, b) / 1024.0:0} KB";

    void StatusMenu()
    {
        var s = _engine.Status;
        var items = new List<MenuItemSpec>();
        if (!_engine.IsInstalled) items.Add(new MenuItemSpec(Glyph.Download, "Set up Arctolite AI…", () => _ = ShowSetup()));
        else if (s.State is AIState.Ready or AIState.Busy)
            items.Add(new MenuItemSpec(Glyph.Sleep, "Unload the model", () => _ = Fire(_engine.StopAsync(), "Unload"), Hint: "Frees its memory"));
        else if (s.State is not AIState.Starting and not AIState.Downloading)
            items.Add(new MenuItemSpec(Glyph.Play, "Load the model", () => _ = StartEngine()));
        if (_usage is { } u)
        {
            items.Add(new MenuItemSpec("-", "-", null));
            items.Add(new MenuItemSpec("", $"Model: {Bytes(u.ModelProcessBytes)}", null, Enabled: false));
            items.Add(new MenuItemSpec("", $"Free memory: {Bytes(u.SystemFreeBytes)} of {Bytes(u.SystemTotalBytes)}", null, Enabled: false));
        }
        ShowMenu(items, _statusPill, string.IsNullOrWhiteSpace(s.Message) ? _statusText.Text : MacEngine.Say(s.Message));
    }

    async Task Fire(Task t, string what)
    {
        try { await t; }
        catch (Exception ex) { Log.Warn($"AI {what}: " + ex.Message); Toast(MacEngine.Say(ex.Message)); }
    }

    void MoreMenu(FrameworkElement? anchor)
    {
        bool hasChat = _turns.Count > 0;
        ShowMenu(new MenuItemSpec[]
        {
            new MenuItemSpec("sf:square.and.pencil", "New chat", NewChat, Hint: "⌘N"),
            new MenuItemSpec("sf:eye.slash", _incognito ? "End the private chat" : "New private chat", TogglePrivate, Hint: "⇧⌘N"),
            new MenuItemSpec(Glyph.Search, "Search chats", () => FocusHistorySearch(), Hint: "⌘K"),
            new MenuItemSpec("sf:text.magnifyingglass", "Find in this chat", FindInChat, Enabled: _turns.Count > 0, Hint: "⌘F"),
            new MenuItemSpec(Glyph.Copy, "Copy this chat", () => Copy(ChatAsText(), "Chat copied"), Enabled: hasChat),
            new MenuItemSpec("sf:folder.badge.gearshape", "Projects", () => _ = ShowProjects(), Hint: "⇧⌘J"),
            new MenuItemSpec("sf:text.book.closed", "Prompts", () => _ = ShowPrompts(), Hint: "⇧⌘P"),
            new MenuItemSpec(Glyph.Upload, "Export this chat…", () => _ = ExportCurrentChat(), Enabled: hasChat && _conversationId != 0, Hint: "⌘E"),
            new MenuItemSpec("-", "-", null),
            new MenuItemSpec("sf:waveform", "Voice chat", () => _ = StartVoiceChat(), Hint: "⇧⌘V"),
            new MenuItemSpec("\uE950", "Models", () => _ = ShowModels(), Hint: CurrentModelName),
            new MenuItemSpec("\uE90F", "Tools", () => _ = ShowTools()),
            new MenuItemSpec("sf:brain.head.profile", "Memory", () => _ = ShowMemory()),
            new MenuItemSpec(Glyph.Library, "Search my files", () => _ = ShowLibrary()),
            new MenuItemSpec("\uE709", "Offline features", () => _ = ShowSettings("offline"), Hint: "Answers without Wi-Fi"),
            new MenuItemSpec(Glyph.Lock, "Privacy", () => _ = ShowPrivacy()),
            new MenuItemSpec("-", "-", null),
            new MenuItemSpec(Glyph.Keyboard, "Keyboard shortcuts", () => _ = ShowShortcuts(), Hint: "⇧⌘/"),
            new MenuItemSpec(Glyph.Settings, "Settings", () => _ = ShowSettings(), Hint: "⌘,"),
        }, anchor, null);
    }

    string ChatAsText()
    {
        var sb = new System.Text.StringBuilder();
        foreach (var t in _turns)
        {
            sb.Append(t.IsUser ? "You: " : "Arctolite AI: ").Append(t.IsUser ? t.Text.ToString() : Md.Plain(t.Text.ToString(), keepCitations: true)).Append("\n\n");
            if (!t.IsUser && t.Sources.Count > 0)
            {
                foreach (var s in t.Sources) sb.Append('[').Append(s.Number).Append("] ").Append(s.Title).Append(" — ").Append(s.Url).Append('\n');
                sb.Append('\n');
            }
        }
        return sb.ToString().TrimEnd();
    }

    // ───────── keyboard, drag and drop ─────────

    void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.Handled) return;
        if (_locked) return; // no shortcuts behind the lock (the PIN pad still gets its keys)
        if (VoiceKey(e)) return; // voice chat takes the keys while it's open
        var key = e.Key;
        var mods = e.KeyModifiers;
        if (Sheets.IsOpen || Menu.IsOpen) return;
        if (key == Key.Escape)
        {
            if (_slashPanel.Visibility == Visibility.Visible) { HideSlash(); e.Handled = true; }
            else if (_askCts is not null && _turns.Any(t => t.Streaming)) { Stop(); e.Handled = true; } // not just follow-ups being written
            else if (_findBar is not null) { CloseFind(); e.Handled = true; }
            else if (EscapeVoice()) e.Handled = true;
            else if (_page is not null) { ClosePage(); e.Handled = true; }
            else if (_drawerOpen) { ShowDrawer(false); e.Handled = true; }
            return;
        }
        if (mods == KeyModifiers.Meta)
        {
            switch (key)
            {
                case Key.N: NewChat(); e.Handled = true; break;
                case Key.F: FindInChat(); e.Handled = true; break;
                case Key.G when _findBar is not null: FindGo(1); e.Handled = true; break;
                case Key.K: FocusHistorySearch(); e.Handled = true; break;
                case Key.O: _ = PickFiles(); e.Handled = true; break;
                case Key.E: _ = ExportCurrentChat(); e.Handled = true; break;
                case Key.R when _turns.LastOrDefault() is { IsUser: false } last: Regenerate(last); e.Handled = true; break;
                case Key.L: FocusComposer(); e.Handled = true; break;
                case Key.OemQuestion: case Key.Divide: ShowToolsList(); e.Handled = true; break;
                case Key.OemComma: _ = ShowSettings(); e.Handled = true; break;
            }
        }
        else if (mods == (KeyModifiers.Meta | KeyModifiers.Shift) && key == Key.N)
        {
            StartPrivateChat();
            e.Handled = true;
        }
        else if (mods == (KeyModifiers.Meta | KeyModifiers.Shift) && key == Key.OemQuestion)
        {
            _ = ShowShortcuts();
            e.Handled = true;
        }
        else if (mods == (KeyModifiers.Meta | KeyModifiers.Shift) && key == Key.S)
        {
            ToggleWeb();
            e.Handled = true;
        }
        else if (mods == (KeyModifiers.Meta | KeyModifiers.Shift) && key == Key.P) { _ = ShowPrompts(); e.Handled = true; }
        else if (mods == (KeyModifiers.Meta | KeyModifiers.Shift) && key == Key.J) { _ = ShowProjects(); e.Handled = true; }
        else if (mods == (KeyModifiers.Meta | KeyModifiers.Shift) && key == Key.M) { OneOffModelMenu(_composer); e.Handled = true; }
        else if (mods == (KeyModifiers.Meta | KeyModifiers.Shift) && key == Key.C) { CopyLastAnswer(); e.Handled = true; }
    }

    /// <summary>Every kind of document Arctolite AI can read (the same list as "Search my files").</summary>
    static readonly string[] DocExts = Arctolite.Core.Apps.AI.DocumentReader.AttachExtensions;

    void OnDragOver(object? sender, DragEventArgs e)
    {
        bool take = !_locked && !Sheets.IsOpen && (e.DataTransfer.Contains(DataFormat.File) || e.DataTransfer.Contains(DataFormat.Bitmap));
        e.DragEffects = take ? DragDropEffects.Copy : DragDropEffects.None;
        _dropHint.Visibility = take ? Visibility.Visible : Visibility.Collapsed;
        e.Handled = true;
    }

    void OnDrop(object? sender, DragEventArgs e)
    {
        _dropHint.Visibility = Visibility.Collapsed;
        if (_locked || Sheets.IsOpen) return;
        var paths = e.DataTransfer.TryGetFiles()?.Select(f => Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath(f)).OfType<string>().ToList() ?? new();
        if (paths.Count > 0) AttachFiles(paths);
        else if (e.DataTransfer.TryGetBitmap() is { } picture) _ = AddImageBytes(Png(picture), "Dropped picture"); // from a web page or Preview
        else return;
        e.Handled = true;
        Activate();
        FocusComposer();
    }

    // ───────── IChatHost ─────────

    public MdStyle MarkdownStyle(ChatTurn turn) => new()
    {
        P = P,
        Source = n => turn.Sources.FirstOrDefault(s => s.Number == n),
        OpenLink = OpenLink,
        Copy = t => Copy(t, "Copied"),
        CodeAction = OnCodeAction,
    };

    /// <summary>Web addresses open in the Mac's own browser; a document source opens the file.</summary>
    public void OpenLink(string url)
    {
        if (IsWebUrl(url) || url.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)) { Mac.OpenUrl(url); return; }
        OpenDocument(url);
    }

    internal static bool IsWebUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme is "http" or "https";

    /// <summary>A local path (or file:// address) of a cited document: it opens in its usual app.</summary>
    internal static string? LocalPath(string url)
    {
        if (string.IsNullOrWhiteSpace(url) || IsWebUrl(url)) return null;
        if (Uri.TryCreate(url, UriKind.Absolute, out var u) && u.IsFile) return u.LocalPath;
        return Path.IsPathFullyQualified(url) ? url : null;
    }

    void OpenDocument(string url)
    {
        // "file:///…/a.pdf#page=4" (a library passage): Reader opens it at that page.
        var link = PageLink.Parse(url);
        var path = link?.Path ?? LocalPath(url);
        int? page = link?.Page;
        if (url.StartsWith(DocName.Scheme, StringComparison.Ordinal)) { Toast($"“{DocName.Of(url)}” came from another app."); return; }
        if (path is null) { Toast("That source can't be opened."); return; }
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (!DocExts.Contains(ext) && ext != ".epub" && !IsImage(path)) { Toast("That kind of file isn't opened from here."); return; }
        if (!File.Exists(path)) { Toast($"{Path.GetFileName(path)} isn't there any more."); return; }
        Mac.OpenFile(path);
        if (page is > 1) Toast($"It's on page {page}.");
    }

    internal static bool IsImage(string path) => Path.GetExtension(path).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png" or ".gif" or ".bmp" or ".webp" or ".tif" or ".tiff" or ".heic" or ".heif" or ".avif";

    public async void Copy(string text, string? toast = null)
    {
        try { await Ui.Copy(this, text); if (toast is not null) Toast(toast); }
        catch (Exception ex) { Log.Warn("Copy: " + ex.Message); Toast("Couldn't copy it."); }
    }

    public bool IsLastAnswer(ChatTurn turn) => _turns.Count > 0 && _turns[^1] == turn && !turn.IsUser && turn.Question.Length > 0; // not the morning briefing

    public void ShowMenu(IReadOnlyList<MenuItemSpec> items, FrameworkElement anchor) => ShowMenu(items, anchor, null);
}
