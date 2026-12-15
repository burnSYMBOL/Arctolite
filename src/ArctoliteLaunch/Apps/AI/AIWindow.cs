using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Arctolite.Core.Apps.AI;
using Arctolite.Services;
using Arctolite.UI.Apps.AI.Suite;
using Arctolite.UI.Apps.News;

namespace Arctolite.UI.Apps.AI;

/// <summary>
/// Arctolite AI's window: history on the left (a drawer on narrow windows), the conversation in the middle and a
/// floating glass composer at the bottom. Talks to the engine only through <see cref="IAIEngine"/>.
/// </summary>
internal sealed partial class AIWindow : AppWindow, IChatHost
{
    static IAIEngine Engine => AIApp.Engine;
    static AIWindowPrefs Prefs => AIApp.Prefs;

    readonly IAIEngine _engine; // the engine this window subscribed to (events are removed from it on close)
    readonly List<ChatTurn> _turns = new();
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
    TouchKeyboardWatcher? _touchKeyboard;
    Border _statusPill = new();
    Ellipse _statusDot = new();
    TextBlock _statusText = new(), _usageText = new();

    readonly DispatcherTimer _usageTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    readonly DispatcherTimer _renderTimer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(40) };
    readonly Debouncer _searchDebounce = new(TimeSpan.FromMilliseconds(220));
    bool _usageBusy;
    ResourceUsage? _usage;
    int _historyVersion;

    public AIWindow() : base(AIApp.Info, AIApp.StartLook(), 1180, 820)
    {
        _engine = Engine;
        AllowDrop = true;
        SourceBadge.FetchIcons = Prefs.ShowSiteIcons;
        SpeechAssets.FinishPendingDelete();
        SetSubtitle(null);
        BuildComposer();
        BuildLayout();
        BuildActions();

        _engine.StatusChanged += OnStatusChanged;
        InitVoice(); // speech: read aloud, dictation, voice chat, wake phrase
        InitSheets(); // models, library, lock, auto-delete (AIWindow.Privacy.cs)
        InitIdle(); // 3.18: hold the model while in front / in voice chat, warm it on input (AIWindow.Idle.cs)
        AskFromSheet = Ask; // sheets hook: a tool's example asks in this chat
        _ = Platform.Eco.Run(ImagePrep.CleanTemp, Core.Power.EcoWork.Compaction);

        _usageTimer.Tick += (_, _) => RefreshUsage();
        // 3.17: streamed text isn't laid out while nobody can see the chat; it all appears at once when seen again.
        var seen = Seen.Presence.For(this);
        _renderTimer.Tick += (_, _) => { if (seen.IsSeen) FlushRender(); };
        seen.Changed += (_, _) => { if (seen.IsSeen) FlushRender(); UpdateUsageTimer(); };
        IsVisibleChanged += (_, _) => UpdateUsageTimer();
        StateChanged += (_, _) => UpdateUsageTimer();
        SizeChanged += (_, _) => { UpdateNarrow(); UpdateComposerHeight(); UpdateCompareLayout(); };
        LookChanged += OnLookChanged;
        PreviewKeyDown += OnKey;
        DragOver += OnDragOver;
        DragLeave += (_, _) => _dropHint.Visibility = Visibility.Collapsed;
        Drop += OnDrop;
        Loaded += (_, _) => OnLoaded();
        Closing += (_, _) => FlushDeletes();
        Closed += (_, _) =>
        {
            _askCts?.Cancel();
            ForgetPrivatePictures(_turns);
            _touchKeyboard?.Dispose();
            foreach (var w in _watchers.ToList()) w.Stop();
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
        try { _touchKeyboard = new TouchKeyboardWatcher(this, ApplyKeyboardInset); } // keeps the composer above the touch keyboard
        catch (Exception ex) { Log.Warn("Touch keyboard watch: " + ex.Message); }
        if (!_engine.IsInstalled) Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => _ = ShowSetup());
        else if (PreloadWanted && _engine.Status.State is AIState.Stopped or AIState.NotInstalled or AIState.Failed) _ = StartEngine(); // Settings › Performance
    }

    /// <summary>Loads the model in the background so the first answer doesn't wait for it.</summary>
    async Task StartEngine()
    {
        try { await _engine.StartAsync(CancellationToken.None); }
        catch (Exception ex) when (LlamaStartup.NeedsVcRuntime(ex))
        {
            Log.Warn("AI start: " + ex.Message);
            if (!await OfferVcRuntime(LlamaStartup.StartFailure(ex)!.Message)) return;
            try { await _engine.StartAsync(CancellationToken.None); } // once: no second offer in a loop
            catch (Exception again) { Log.Warn("AI start: " + again.Message); Toast("The model couldn't start: " + again.Message); }
        }
        catch (Exception ex) { Log.Warn("AI start: " + ex.Message); Toast("The model couldn't start: " + ex.Message); }
    }

    /// <summary>
    /// What the window was opened with: "ask:", "url:", "file:", "image:", "translate:", "text:", "briefing", "voice"
    /// or a file path (see <see cref="Suite.AIArgument"/>; handled in AIWindow.Suite.cs).
    /// </summary>
    public void HandleArgument(string arg) => HandleSuiteArgument(arg);

    // ───────── layout ─────────

    void BuildActions()
    {
        Leading.Children.Clear();
        Actions.Children.Clear();
        _sideButton = IconButton("", "Chats (Ctrl+K)", ToggleHistory);
        _sideButton.Margin = new Thickness(0, 0, 10, 0);
        Leading.Children.Add(_sideButton);

        AddModelChip(); // AIWindow.Models.cs
        BuildStatusPill();
        Actions.Children.Add(_statusPill);
        _privateButton = AddAction("", "Private chat (Ctrl+Shift+N)", TogglePrivate);
        AddAction("", "New chat (Ctrl+N)", NewChat);
        AddAction(Glyph.Settings, "Settings (Ctrl+,)", () => _ = ShowSettings());
        _moreButton = AddAction(Glyph.More, "More", () => MoreMenu(_moreButton));
        UpdatePrivateLook();
    }

    void BuildLayout()
    {
        Body.Children.Clear();
        _layout = new Grid();
        _layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(300) });
        _layout.ColumnDefinitions.Add(new ColumnDefinition());

        BuildHistoryPane();

        // The conversation.
        _main = new Grid();
        _chat = new StackPanel { MaxWidth = 820, Margin = new Thickness(24, 8, 24, 170) };
        _chatScroll = new ScrollViewer { Content = _chat, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, PanningMode = PanningMode.VerticalOnly, Focusable = false };
        _chatScroll.ManipulationBoundaryFeedback += (_, e) => e.Handled = true;
        _chatScroll.ScrollChanged += OnChatScroll;
        _main.Children.Add(_chatScroll);
        _empty = new Border { Child = BuildEmptyState(), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(24, 0, 24, 150) };
        _main.Children.Add(_empty);

        _jump = new GlassButton("", null, circle: true, glyphSize: 16) { Width = 44, Height = 44, MinWidth = 44, MinHeight = 44, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Visibility = Visibility.Collapsed };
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
            BorderBrush = P.AccentText, Background = Theme.AccentSoft, IsHitTestVisible = false,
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
        var dim = new Border { Background = new SolidColorBrush(Color.FromArgb(0x66, 0, 0, 0)) };
        dim.MouseDown += (_, e) => { e.Handled = true; ShowDrawer(false); };
        dim.TouchDown += (_, e) => { e.Handled = true; ShowDrawer(false); };
        _drawer.Children.Add(dim);
        Grid.SetColumnSpan(_drawer, 2);
        _layout.Children.Add(_drawer);
        Body.Children.Add(_layout);
        UpdateNarrow(force: true);
    }

    void OnLookChanged()
    {
        Prefs.Look = Enum.GetName(LookOf(P)) ?? "Dark";
        double offset = _chatScroll.VerticalOffset;
        BuildActions();
        BuildLayout();
        RenderChat();
        RenderHistory();
        UpdateStatus(_engine.Status);
        RestyleVoice();
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { if (_stick) ScrollToEnd(false); else _chatScroll.ScrollToVerticalOffset(offset); });
    }

    static AppLook LookOf(AppPalette p) => p.Chosen;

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
            _historyPane.RenderTransform = Transform.Identity; // the drawer's slide may have left it off to the side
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

    FrameworkElement BuildEmptyState()
    {
        var s = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 720 };
        var icon = ChatUi.Sparkle(54, P.AccentText);
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        s.Children.Add(icon);
        var title = Ui.Text("What do you want to know?", 28, P.Text, FontWeights.Bold);
        title.FontFamily = Theme.DisplayFont;
        title.HorizontalAlignment = HorizontalAlignment.Center;
        title.Margin = new Thickness(0, 16, 0, 6);
        s.Children.Add(title);
        var sub = Ui.Text("Private: answered on this PC. Turn on the globe to search the web and get sources.", 15, P.SubText, wrap: true);
        sub.TextAlignment = TextAlignment.Center;
        sub.HorizontalAlignment = HorizontalAlignment.Center;
        s.Children.Add(sub);
        var chips = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 24, 0, 0) };
        foreach (var (glyph, text, web) in Starters)
        {
            var b = new GlassButton(glyph, text, glyphSize: 15) { Margin = new Thickness(5), MinHeight = 48 };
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
        if (AIEngineFactory.IsDemo)
        {
            var demo = Ui.Text("Demo engine: answers are samples until the real engine is connected.", 12.5, P.SubText);
            demo.HorizontalAlignment = HorizontalAlignment.Center;
            demo.Margin = new Thickness(0, 20, 0, 0);
            s.Children.Add(demo);
        }
        return s;
    }

    static readonly (string glyph, string text, bool web)[] Starters =
    {
        ("", "What's new in Windows 11 this year?", true),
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
            Padding = new Thickness(14, 0, 14, 0), Height = 40, Margin = new Thickness(0, 0, 6, 0), Cursor = Cursors.Hand, Focusable = true, FocusVisualStyle = null,
        };
        _statusPill.MouseLeftButtonUp += (_, e) => { e.Handled = true; StatusMenu(); };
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
        _statusPill.ToolTip = string.IsNullOrWhiteSpace(s.Message) ? text : s.Message;
        AutomationProperties.SetName(_statusPill, "Model: " + text + (string.IsNullOrWhiteSpace(s.Message) ? "" : ". " + s.Message));
        UpdateUsageText();
    }

    void UpdateUsageTimer()
    {
        bool on = IsVisible && WindowState != WindowState.Minimized && Seen.Presence.For(this).IsSeen;
        if (on == _usageTimer.IsEnabled) return;
        if (on) { _usageTimer.Start(); RefreshUsage(); }
        else _usageTimer.Stop();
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
        if (u is null || ActualWidth < 760) { _usageText.Visibility = Visibility.Collapsed; return; }
        _usageText.Visibility = Visibility.Visible;
        bool running = u.ModelProcessBytes > 0 && _engine.Status.State is AIState.Ready or AIState.Busy or AIState.Starting;
        _usageText.Text = running ? $"{Bytes(u.ModelProcessBytes)} · CPU {u.ModelProcessCpuPercent:0}% · {Bytes(u.SystemFreeBytes)} free" : $"{Bytes(u.SystemFreeBytes)} free";
        _usageText.ToolTip = running
            ? $"Model memory: {Bytes(u.ModelProcessBytes)}\nModel processor use: {u.ModelProcessCpuPercent:0} %\nFree memory: {Bytes(u.SystemFreeBytes)} of {Bytes(u.SystemTotalBytes)}"
            : $"Free memory: {Bytes(u.SystemFreeBytes)} of {Bytes(u.SystemTotalBytes)}";
    }

    internal static string Bytes(long b) => b >= 1L << 30 ? $"{b / (double)(1L << 30):0.0} GB" : b >= 1L << 20 ? $"{b / (double)(1L << 20):0} MB" : $"{Math.Max(0, b) / 1024.0:0} KB";

    void StatusMenu()
    {
        var s = _engine.Status;
        var items = new List<MenuItemSpec>();
        if (!_engine.IsInstalled) items.Add(new MenuItemSpec(Glyph.Download, "Set up Arctolite AI…", () => _ = ShowSetup()));
        else if (s.State is AIState.Ready or AIState.Busy)
            items.Add(new MenuItemSpec(Glyph.Sleep, "Unload the model", () => _ = Fire(_engine.StopAsync(), "Unload"), Hint: "Frees its memory; it loads again when you ask"));
        else if (s.State is not AIState.Starting and not AIState.Downloading)
            items.Add(new MenuItemSpec(Glyph.Play, "Load the model", () => _ = StartEngine()));
        if (_usage is { } u)
        {
            items.Add(new MenuItemSpec("-", "-", null));
            items.Add(new MenuItemSpec("", $"Model: {Bytes(u.ModelProcessBytes)} · CPU {u.ModelProcessCpuPercent:0}%", null, Enabled: false));
            items.Add(new MenuItemSpec("", $"Free memory: {Bytes(u.SystemFreeBytes)} of {Bytes(u.SystemTotalBytes)}", null, Enabled: false));
        }
        ShowMenu(items, _statusPill, string.IsNullOrWhiteSpace(s.Message) ? _statusText.Text : s.Message);
    }

    async Task Fire(Task t, string what)
    {
        try { await t; }
        catch (Exception ex) { Log.Warn($"AI {what}: " + ex.Message); Toast(ex.Message); }
    }

    void MoreMenu(FrameworkElement? anchor)
    {
        bool hasChat = _turns.Count > 0;
        ShowMenu(new MenuItemSpec[]
        {
            new MenuItemSpec("", "New chat", NewChat, Hint: "Ctrl+N"),
            new MenuItemSpec("", _incognito ? "End the private chat" : "New private chat", TogglePrivate, Hint: "Ctrl+Shift+N"),
            new MenuItemSpec(Glyph.Search, "Search chats", () => FocusHistorySearch(), Hint: "Ctrl+K"),
            new MenuItemSpec(Glyph.Copy, "Copy this chat", () => Copy(ChatAsText(), "Chat copied"), Enabled: hasChat),
            new MenuItemSpec(Glyph.Upload, "Export this chat…", () => _ = ExportCurrentChat(), Enabled: hasChat && _conversationId != 0),
            new MenuItemSpec("-", "-", null),
            new MenuItemSpec("\uE950", "Models", () => _ = ShowModels(), Hint: CurrentModelName),
            new MenuItemSpec("\uE90F", "Tools", () => _ = ShowTools()),
            new MenuItemSpec(Glyph.Library, "Search my files", () => _ = ShowLibrary()),
            new MenuItemSpec("\uE709", "Offline features", () => _ = ShowSettings("offline"), Hint: "Answers without Wi-Fi"),
            new MenuItemSpec(Glyph.Lock, "Privacy", () => _ = ShowPrivacy()),
            new MenuItemSpec("-", "-", null),
            new MenuItemSpec(Glyph.Apps, "Your apps, briefing and topics", () => _ = ShowSuiteSettings()),
            new MenuItemSpec(Glyph.Keyboard, "Keyboard shortcuts", () => _ = ShowShortcuts(), Hint: "F1"),
            new MenuItemSpec(Glyph.Settings, "Settings", () => _ = ShowSettings(), Hint: "Ctrl+,"),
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

    void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Handled) return;
        if (_locked) return; // no shortcuts behind the lock (the PIN pad still gets its keys)
        if (VoiceKey(e)) return; // voice chat takes the keys while it's open
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var mods = Keyboard.Modifiers;
        if (Sheets.IsOpen || Menu.IsOpen) return;
        if (key == Key.Escape)
        {
            if (_slashPanel.Visibility == Visibility.Visible) { HideSlash(); e.Handled = true; }
            else if (_askCts is not null && _turns.Any(t => t.Streaming)) { Stop(); e.Handled = true; } // not just follow-ups being written
            else if (_dictation is not null) { _dictation.Stop(); e.Handled = true; }
            else if (_speaker.IsSpeaking) { _speaker.Stop(); e.Handled = true; }
            else if (_drawerOpen) { ShowDrawer(false); e.Handled = true; }
            return;
        }
        if (mods == ModifierKeys.Control)
        {
            switch (key)
            {
                case Key.N: NewChat(); e.Handled = true; break;
                case Key.K: FocusHistorySearch(); e.Handled = true; break;
                case Key.L: FocusComposer(); e.Handled = true; break;
                case Key.OemQuestion: case Key.Divide: ShowToolsList(); e.Handled = true; break;
                case Key.M: OneOffModelMenu(_composer); e.Handled = true; break;
                case Key.OemComma: _ = ShowSettings(); e.Handled = true; break;
            }
        }
        else if (mods == ModifierKeys.None && key == Key.F1)
        {
            _ = ShowShortcuts();
            e.Handled = true;
        }
        else if (mods == (ModifierKeys.Control | ModifierKeys.Shift) && key == Key.N)
        {
            StartPrivateChat();
            e.Handled = true;
        }
        else if (mods == (ModifierKeys.Control | ModifierKeys.Shift) && key == Key.OemQuestion)
        {
            _ = ShowShortcuts();
            e.Handled = true;
        }
        else if (mods == (ModifierKeys.Control | ModifierKeys.Shift) && key == Key.S)
        {
            ToggleWeb();
            e.Handled = true;
        }
        else if (mods == (ModifierKeys.Control | ModifierKeys.Shift) && key == Key.V)
        {
            _ = StartVoiceChat();
            e.Handled = true;
        }
    }

    /// <summary>Every kind of document Arctolite AI can read (the same list as "Search my files").</summary>
    static readonly string[] DocExts = Arctolite.Core.Apps.AI.DocumentReader.AttachExtensions;

    void OnDragOver(object sender, DragEventArgs e)
    {
        bool files = e.Data.GetDataPresent(DataFormats.FileDrop);
        e.Effects = files ? DragDropEffects.Copy : DragDropEffects.None;
        _dropHint.Visibility = files ? Visibility.Visible : Visibility.Collapsed;
        e.Handled = true;
    }

    void OnDrop(object sender, DragEventArgs e)
    {
        _dropHint.Visibility = Visibility.Collapsed;
        if (e.Data.GetData(DataFormats.FileDrop) is string[] paths && paths.Length > 0)
        {
            e.Handled = true;
            AttachFiles(paths);
            Activate();
            FocusComposer();
        }
    }

    // ───────── IChatHost ─────────

    public MdStyle MarkdownStyle(ChatTurn turn) => new()
    {
        P = P,
        Source = n => turn.Sources.FirstOrDefault(s => s.Number == n),
        OpenLink = OpenLink,
        Copy = t => Copy(t, "Copied"),
        CodeAction = OnCodeAction,
        ActionBlock = ActionButton,
    };

    /// <summary>A model's call to an app tool: a button that asks for confirmation (never acts by itself).</summary>
    FrameworkElement? ActionButton(string json)
    {
        if (Suite.AppTools.ParseBlock(json, DateTime.Now) is not { } action || !Suite.SuiteActions.CanExecute(action)) return null;
        var b = new GlassButton(Glyph.Check, action.Label + "…", accent: true, glyphSize: 14) { MinHeight = 44, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 4) };
        b.ToolTip = Suite.SuiteRequests.Describe(action, DateTime.Now);
        System.Windows.Automation.AutomationProperties.SetName(b, action.Label);
        b.Click += () => RunAction(action);
        return b;
    }

    /// <summary>Web addresses open in Arctolite Browser (or the default browser); a document source opens the file.</summary>
    public void OpenLink(string url)
    {
        if (IsWebUrl(url) || url.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)) { WebLinks.Open(url); return; }
        OpenDocument(url);
    }

    internal static bool IsWebUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme is "http" or "https";

    /// <summary>A local path (or file:// address) of a cited document: a PDF or ePub opens in Arctolite Reader when it's built in, anything else in its usual app.</summary>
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
        if (path is null) { Toast("That source can't be opened."); return; }
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (PhotoLibrary.IsImage(path) && File.Exists(path)) { SuiteLink.OpenApp("photos", path); return; } // "find my photos" results
        if (!DocExts.Contains(ext) && ext != ".epub") { Toast("That kind of file isn't opened from here."); return; }
        if (!File.Exists(path)) { Toast($"{Path.GetFileName(path)} isn't there any more."); return; }
        try
        {
            if (ext is ".pdf" or ".epub"
                && Application.Current?.Windows.OfType<LauncherWindow>().FirstOrDefault() is { } launcher)
            {
                launcher.OpenBuiltIn("reader", ext == ".pdf" ? PageLink.ReaderArgument(path, page) : path);
                return;
            }
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex) { Log.Warn("Open document: " + ex.Message); Toast("Couldn't open " + Path.GetFileName(path) + ": " + ex.Message); }
    }

    public void Copy(string text, string? toast = null)
    {
        try
        {
            Clipboard.SetText(text);
            if (toast is not null) Toast(toast);
        }
        catch (Exception ex) { Log.Warn("Copy: " + ex.Message); Toast("Couldn't copy: the clipboard is busy."); }
    }

    public bool IsLastAnswer(ChatTurn turn) => _turns.Count > 0 && _turns[^1] == turn && !turn.IsUser && turn.Question.Length > 0; // not the morning briefing

    public void ShowMenu(IReadOnlyList<MenuItemSpec> items, FrameworkElement anchor) => ShowMenu(items, anchor, null);
}
