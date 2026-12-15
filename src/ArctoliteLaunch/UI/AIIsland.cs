using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Arctolite.Core.Apps.AI;
using Arctolite.Core.Apps.Center;
using Arctolite.Core.Persistence;
using Arctolite.Core.Settings;
using Arctolite.Core.Tints;
using Arctolite.Services;
using Arctolite.UI.Apps;
using Arctolite.UI.Apps.AI;
using Arctolite.UI.Apps.Edges;
using Arctolite.UI.Apps.News;
using N = Arctolite.UI.Apps.Edges.Input.InputNative;

namespace Arctolite.UI;

/// <summary>Arctolite Center's own settings beyond its tiles (center-extras.json): the AI island and Share.</summary>
internal static class CenterExtrasStore
{
    static readonly JsonStore<CenterExtras> Store = new(Path.Combine(Storage.DataDir, "center-extras.json"));
    static CenterExtras? _s;

    public static CenterExtras S
    {
        get
        {
            if (_s is not null) return _s;
            try { _s = Store.Load().Value; } catch (Exception ex) { Log.Warn("Center extras: " + ex.Message); _s = new CenterExtras(); }
            _s.Island ??= new IslandSettings();
            _s.Share ??= new ShareSettings();
            // 3.7: listening when the island opens became the default (turned on once; a later choice sticks).
            if (IslandLogic.Migrate(_s.Island))
            {
                var copy = _s;
                Task.Run(() => { try { Store.Save(copy); } catch (Exception ex) { Log.Warn("Center extras save: " + ex.Message); } });
            }
            return _s;
        }
    }

    /// <summary>Raised (UI thread) after a change was saved.</summary>
    public static event Action? Changed;

    public static void Update(Action<CenterExtras> change)
    {
        change(S);
        var copy = S;
        Task.Run(() => { try { Store.Save(copy); } catch (Exception ex) { Log.Warn("Center extras save: " + ex.Message); } });
        Changed?.Invoke();
    }
}

/// <summary>
/// The AI island: a small black pill at the top centre of the screen, like a phone's dynamic island, that expands into
/// a question row with a Siri-like glow around its edge while it listens and thinks. Answers appear in a compact card
/// under it (Markdown, scrollable, follow-ups keep the context), so the app you're in stays visible and keeps the
/// keyboard: the island never takes focus until you tap its text box (or open it with its shortcut, Ctrl+Alt+I).
/// <para>
/// Opened by Arctolite Center's "Ask AI (island)" tile, the action "ai.island" (Edges' handles, gestures, Orbit,
/// Assist) and the shortcut. The glow is its own brush (never a shared Theme brush), turned by a timer only while it
/// listens, thinks or answers, and still when animations are off or reduced.
/// </para>
/// </summary>
internal sealed class AIIsland : Window
{
    public const string ActionKey = "ai.island";
    static AIIsland? _win;
    /// <summary>The island is on screen (the interactive tutorial notices it opening).</summary>
    internal static bool IsOpen => _win is { IsVisible: true, _hiding: false };
    static bool _init;

    /// <summary>Registers the action and the shortcut (called with Arctolite Edges' features at start-up).</summary>
    public static void Init()
    {
        if (_init) return;
        _init = true;
        SystemActions.Register(new SystemAction(ActionKey, "Ask AI (island)", "System", "", () => Open(fromKeyboard: false)));
        EdgesApp.AddOwnedResident("ai.island.hotkey", StartHotkey, StopHotkey);
        CenterExtrasStore.Changed += ApplyHotkey;
    }

    /// <summary>Shows the island (or brings it back). <paramref name="fromKeyboard"/>: ready to type at once.</summary>
    public static void Open(bool fromKeyboard)
    {
        if (!Arctolite.Core.Settings.AIGate.Enabled) return; // "Use AI features" is off in Settings
        var w = _win ??= new AIIsland();
        w.ShowIsland(fromKeyboard);
    }

    /// <summary>"Use AI features" switched: off hides the island (and stops listening) and frees its shortcut; on brings the shortcut back.</summary>
    public static void ApplyGate()
    {
        if (!Arctolite.Core.Settings.AIGate.Enabled && _win is { } w)
        {
            w._dictation?.Stop();
            w._speechCts?.Cancel();
            w._ask.Stop();
            w.StopReading();
            if (w.IsVisible) w.HideIsland();
        }
        ApplyHotkey();
    }

    /// <summary>
    /// The interactive tutorial shows the island for a moment: never listening (even with "Listen when it opens") and
    /// never asking anything. False when it can't open (AI off).
    /// </summary>
    public static bool ShowForTour()
    {
        if (!Arctolite.Core.Settings.AIGate.Enabled) return false;
        var w = _win ??= new AIIsland();
        w.ShowIsland(fromKeyboard: false, quiet: true);
        return true;
    }

    /// <summary>Puts away the island the tutorial showed (keeps any chat).</summary>
    public static void HideForTour()
    {
        if (_win is { IsVisible: true, _hiding: false } w) w.HideIsland();
    }

    public static void Toggle(bool fromKeyboard)
    {
        if (_win is { IsVisible: true, _hiding: false } w) w.HideIsland();
        else Open(fromKeyboard);
    }

    // ───────── shortcut ─────────

    static HwndSource? _hotkeySource;
    static HotkeyService? _hotkey;
    public static string? HotkeyError { get; private set; }

    static void StartHotkey()
    {
        if (_hotkeySource is not null) return;
        _hotkeySource = new HwndSource(new HwndSourceParameters("Arctolite AI island hotkey") { ParentWindow = new IntPtr(-3), Width = 0, Height = 0, WindowStyle = 0 });
        _hotkey = new HotkeyService(_hotkeySource, 0x4149 /* "AI" */);
        _hotkey.Pressed += () => Toggle(fromKeyboard: true);
        ApplyHotkey();
    }

    static void StopHotkey()
    {
        _hotkey?.Dispose();
        _hotkey = null;
        _hotkeySource?.Dispose();
        _hotkeySource = null;
    }

    static void ApplyHotkey()
    {
        if (_hotkey is null) return;
        var s = CenterExtrasStore.S.Island;
        _hotkey.Apply(Arctolite.Core.Settings.AIGate.HotkeyActive(s.HotkeyEnabled), s.HotkeyModifiers, s.HotkeyKey);
        HotkeyError = _hotkey.LastError;
        if (HotkeyError is not null) Log.Note("AI island hotkey: " + HotkeyError);
    }

    // ───────── the window ─────────

    /// <summary>Always the black OLED look, like a phone's island, whatever the launcher's look.</summary>
    readonly AppPalette P = AppPalette.For(AppLook.Oled);
    readonly CenterAsk _ask = new("Ask AI island", "island.json", () => CenterExtrasStore.S.Island.WebSearch);
    readonly Grid _pillHost = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top };
    readonly Border _pill, _glowSoft, _glowEdge, _card;
    readonly Grid _row = new();
    readonly TextBlock _spark;
    readonly GlassTextBox _box = new("Ask anything");
    readonly GlassButton _mic, _send, _close;
    readonly StackPanel _turns = new();
    readonly ScrollViewer _scroll;
    readonly TextBlock _status;
    /// <summary>
    /// The card's bottom row, outside everything that scrolls so it's never cut off: Copy, Open in AI and New on the left
    /// (wrapping to a second line with big text), the globe, speaker and settings always at the right.
    /// </summary>
    readonly DockPanel _footer = new() { Margin = new Thickness(12, 6, 12, 6) };
    readonly WrapPanel _actions = new();
    readonly StackPanel _tools = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 6) };
    readonly StackPanel _settings = new() { Margin = new Thickness(12, 4, 12, 8), Visibility = Visibility.Collapsed };
    /// <summary>The settings scroll on their own (they're taller than the card), in place of the chat while open.</summary>
    readonly ScrollViewer _settingsScroll;
    /// <summary>The speech, voice and model download panels: scroll when they're tall, so the chat and the bottom row keep room.</summary>
    readonly ScrollViewer _panelsScroll;
    /// <summary>The globe: whether questions may search the web (off by default), and its little sign in the pill when on.</summary>
    GlassButton _web = null!;
    readonly TextBlock _webBadge;
    /// <summary>While listening: "Listening — tap to stop" and the quick auto-listen switch.</summary>
    readonly WrapPanel _listenRow = new() { Margin = new Thickness(12, 10, 12, 0), Visibility = Visibility.Collapsed };
    /// <summary>Speaking needs the offline engine: download it here, or use Windows' speech recognition.</summary>
    readonly StackPanel _speechPanel = new() { Margin = new Thickness(14, 10, 14, 0), Visibility = Visibility.Collapsed };
    /// <summary>Arctolite AI isn't downloaded yet: its download (Gemma's terms, progress, cancel) right on the card.</summary>
    readonly StackPanel _setupPanel = new() { Margin = new Thickness(14, 10, 14, 0), Visibility = Visibility.Collapsed };
    CancellationTokenSource? _setupCts;
    /// <summary>The question waiting for the download (asked as soon as the model is there).</summary>
    string? _setupQuestion;
    GlassButton? _autoListen;
    GlassButton _readAloud = null!;
    CancellationTokenSource? _speechCts;
    MarkdownView? _answerView;

    // The glow: its own brush, turned by its own timer.
    readonly LinearGradientBrush _glowBrush;
    readonly RotateTransform _glowTurn = new(0, 0.5, 0.5);
    readonly DispatcherTimer _glowTick = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
    readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromMilliseconds(450) };
    readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    double _angle, _lastTick, _level;
    IslandState _state = IslandState.Idle;

    IntPtr _hwnd, _otherApp;
    readonly bool _composited;
    DateTime _shownAt;
    bool _typing, _hiding;
    IDictation? _dictation;

    AIIsland()
    {
        Title = "Ask AI";
        WindowStyle = WindowStyle.None;
        Background = Brushes.Transparent; // see-through around the pill and card
        // Composited by DWM when it can be (no per-frame read-back for the glow). Then the whole window takes input, so
        // it's only as tall as the pill and the card (FitHeight): the space under them stays click-through.
        _composited = CompositedWindow.Setup(this, "AI island") == TransparencyPath.Composited;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Width = IslandLogic.WindowWidth;
        Height = IslandLogic.WindowHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        FontFamily = Theme.UiFont;

        // The glow: the shared recipe (GlowRenderer), so every accent glow looks exactly like this one.
        _glowBrush = GlowRenderer.NewBrush(_glowTurn);
        GlowRenderer.Fill(_glowBrush, AccentGlowLogic.IslandColors);

        // ── the pill ──
        (_glowSoft, _glowEdge) = GlowRenderer.Layers(_glowBrush, 26);
        _pill = new Border
        {
            CornerRadius = new CornerRadius(26), Background = new SolidColorBrush(Colors.Black), Margin = new Thickness(2), ClipToBounds = true,
        };
        _row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _row.ColumnDefinitions.Add(new ColumnDefinition());
        _row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _mic = PillButton(Glyph.Mic, "Speak your question (tap again to stop)", () => _ = Dictate(tapped: true));
        Grid.SetColumn(_mic, 0);
        _row.Children.Add(_mic);
        _box.Box.FontSize = 15;
        _box.Box.Foreground = P.Text;
        _box.Box.CaretBrush = P.Text;
        if (_box.Children[0] is Border frame) { frame.Background = Brushes.Transparent; frame.BorderThickness = new Thickness(0); }
        if (_box.Children[1] is TextBlock placeholder) { placeholder.Foreground = P.SubText; placeholder.FontSize = 15; }
        _box.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(_box, 1);
        _row.Children.Add(_box);
        // Web search is on: a small globe next to Send (the switch itself is the globe on the card).
        _webBadge = Ui.Icon(Glyph.Globe, 14, P.AccentText);
        _webBadge.VerticalAlignment = VerticalAlignment.Center;
        _webBadge.Margin = new Thickness(4, 0, 2, 0);
        _webBadge.ToolTip = "Web search is on";
        AutomationProperties.SetName(_webBadge, "Web search is on");
        Grid.SetColumn(_webBadge, 2);
        _row.Children.Add(_webBadge);
        _send = PillButton("", "Send", SendOrStop);
        Grid.SetColumn(_send, 3);
        _row.Children.Add(_send);
        _close = PillButton(Glyph.Close, "Close (Esc)", HideIsland);
        Grid.SetColumn(_close, 4);
        _row.Children.Add(_close);
        _spark = Ui.Icon(Glyph.Smart, 16, P.Text);
        _spark.HorizontalAlignment = HorizontalAlignment.Center;
        _spark.VerticalAlignment = VerticalAlignment.Center;
        _spark.IsHitTestVisible = false;
        var inside = new Grid();
        inside.Children.Add(_row);
        inside.Children.Add(_spark);
        _pill.Child = inside;
        _pillHost.Children.Add(_glowSoft);
        _pillHost.Children.Add(_glowEdge);
        _pillHost.Children.Add(_pill);
        _pillHost.Width = IslandLogic.PillClosedWidth;
        _pillHost.Height = IslandLogic.PillClosedHeight;

        // ── the answer card ──
        _status = Ui.Text("", 12, P.SubText);
        _status.Margin = new Thickness(14, 10, 14, 0);
        _status.Visibility = Visibility.Collapsed;
        _status.TextWrapping = TextWrapping.Wrap;
        _scroll = new ScrollViewer
        {
            Content = _turns, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, PanningMode = PanningMode.VerticalOnly, Padding = new Thickness(14, 10, 10, 0), Focusable = false,
        };
        _settingsScroll = new ScrollViewer
        {
            Content = _settings, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Visibility = Visibility.Collapsed,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, PanningMode = PanningMode.VerticalOnly, Focusable = false,
        };
        var panels = new StackPanel();
        panels.Children.Add(_speechPanel);
        panels.Children.Add(_setupPanel);
        _panelsScroll = new ScrollViewer
        {
            Content = panels, MaxHeight = IslandLogic.CardMaxHeight / 2, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, PanningMode = PanningMode.VerticalOnly, Focusable = false,
        };

        // The bottom row: text buttons wrap on the left, the icon buttons stay at the right edge.
        var copy = CardButton(Glyph.Copy, null, CopyAnswer);
        copy.ToolTip = "Copy the answer";
        AutomationProperties.SetName(copy, "Copy the answer");
        _actions.Children.Add(copy);
        var open = CardButton(Glyph.NewWindow, "Open in AI", OpenInAI);
        open.Padding = new Thickness(12, 0, 14, 0);
        _actions.Children.Add(open);
        var fresh = CardButton(Glyph.Add, "New", NewChat);
        fresh.Padding = new Thickness(12, 0, 14, 0);
        fresh.ToolTip = "A new chat (starts listening when auto-listen is on)";
        AutomationProperties.SetName(fresh, "New chat");
        _actions.Children.Add(fresh);
        foreach (FrameworkElement b in _actions.Children) b.Margin = new Thickness(0, 0, 6, 6);
        _web = CardButton(Glyph.Globe, null, ToggleWeb);
        UpdateWebButton();
        _tools.Children.Add(_web);
        _readAloud = CardButton(Glyph.Volume, null, ToggleReadAloud);
        UpdateReadAloudButton();
        _tools.Children.Add(_readAloud);
        var gear = CardButton(Glyph.Settings, null, ToggleSettings);
        gear.Margin = new Thickness(0);
        gear.ToolTip = "Island settings";
        AutomationProperties.SetName(gear, "Island settings");
        _tools.Children.Add(gear);
        DockPanel.SetDock(_tools, Dock.Right);
        _footer.Children.Add(_tools);
        _footer.Children.Add(_actions);

        // Docked in this order so the bottom row gets its room first (after the one-line status), then the listening
        // row and the panels; the chat (or the settings) fills what's left of the card's height and scrolls.
        var cardStack = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(_status, Dock.Top);
        DockPanel.SetDock(_footer, Dock.Bottom);
        DockPanel.SetDock(_listenRow, Dock.Top);
        DockPanel.SetDock(_panelsScroll, Dock.Top);
        BuildListenRow();
        cardStack.Children.Add(_status);
        cardStack.Children.Add(_footer);
        cardStack.Children.Add(_listenRow);
        cardStack.Children.Add(_panelsScroll);
        var body = new Grid();
        body.Children.Add(_scroll);
        body.Children.Add(_settingsScroll);
        cardStack.Children.Add(body);
        _card = new Border
        {
            Child = cardStack, Width = IslandLogic.CardMaxWidth, MaxHeight = IslandLogic.CardMaxHeight, CornerRadius = new CornerRadius(24),
            Background = new SolidColorBrush(Color.FromArgb(0xF7, 0x0C, 0x0C, 0x0E)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(1), Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
            Visibility = Visibility.Collapsed, RenderTransformOrigin = new Point(0.5, 0), RenderTransform = new ScaleTransform(1, 1),
            Effect = new DropShadowEffect { BlurRadius = 24, ShadowDepth = 6, Opacity = 0.45, Color = Colors.Black, Direction = 270 },
        };

        var stack = new StackPanel { Margin = new Thickness(0, IslandLogic.GlowRoom, 0, 0), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top };
        stack.Children.Add(_pillHost);
        stack.Children.Add(_card);
        Content = stack;
        if (_composited)
        {
            stack.SizeChanged += (_, _) => FitHeight();
            // The stack is clipped to the window, so it may not change size when only the card grows or appears:
            // follow the card itself too (otherwise the window stays short and cuts the card off).
            _card.SizeChanged += (_, _) => FitHeight();
            _card.IsVisibleChanged += (_, _) => FitHeight();
            FitHeight();
        }
        SetOpen(false, animate: false);

        // Typing: tapping the text box is what lets the island take the keyboard.
        _box.Box.PreviewMouseDown += (_, _) => BeginTyping();
        _box.Box.PreviewStylusDown += (_, _) => BeginTyping();
        _box.Box.PreviewTouchDown += (_, _) => BeginTyping();
        _box.Box.PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None) { e.Handled = true; Ask(_box.Text); } };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            if (_ask.Busy) _ask.Stop();
            else if (_speaker?.IsSpeaking == true) StopReading();
            else HideIsland();
        };
        Deactivated += (_, _) =>
        {
            if (!_typing) return;
            EndTyping();
            if (IsVisible && !_hiding && IslandLogic.CloseOnClickAway(CenterExtrasStore.S.Island, Working)) HideIsland();
            else _otherApp = N.GetForegroundWindow();
        };
        _glowTick.Tick += (_, _) => TickGlow();
        // 3.17: the display turning off or the PC locking stops the glow; back on, it carries on.
        GlowWatch.Changed += () => { if (IsVisible && !_hiding) SetState(_state); };
        _watch.Tick += (_, _) => WatchForeground();
        // 3.17: no foreground checks while nobody can see the island (display off, locked, other desktop).
        Seen.PresenceTimers.Pause(_watch, this, resumed: WatchForeground, stillWanted: () => IsVisible && !_hiding);
        _ask.Progress += OnProgress;
        _ask.Finished += OnFinished;
        _ask.SetupNeeded += ShowSetup;
        _ask.StartFailed += ShowStartProblem;
        Closing += (_, e) => { e.Cancel = true; HideIsland(); }; // Alt+F4 while typing: hide, keep the chat
        // Settings › Privacy › Microphone switched off: stop listening (or downloading) at once.
        Arctolite.Core.Settings.MicrophoneGate.Changed += on => { if (!on) { _dictation?.Stop(); _speechCts?.Cancel(); } };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        SetNoActivate(true);
        HwndSource.FromHwnd(_hwnd)?.AddHook(Hook);
    }

    /// <summary>
    /// Composited path: the window is the pill and its glow room, plus the card and its shadow while it shows (never
    /// taller than 3.16.3's fixed window). The top stays put, so nothing on screen moves.
    /// </summary>
    void FitHeight()
    {
        if (!_composited) return;
        double h = TransparencyPolicy.IslandHeight(_card.Visibility == Visibility.Visible, _card.ActualHeight, IslandLogic.GlowRoom,
            IslandLogic.PillOpenHeight, _card.Margin.Top, CardShadowRoom, IslandLogic.WindowHeight);
        if (Math.Abs(Height - h) >= 0.5) Height = h;
    }

    /// <summary>How far the card's drop shadow reaches below it (blur 24 + depth 6).</summary>
    const double CardShadowRoom = 30;

    /// <summary>Answering, listening or downloading the model: clicking another app doesn't close it.</summary>
    bool Working => _ask.Busy || _dictation is not null || _setupCts is not null;

    void SetNoActivate(bool on)
    {
        if (_hwnd == IntPtr.Zero) return;
        long ex = (long)N.GetWindowLongPtr(_hwnd, N.GWL_EXSTYLE) | N.WS_EX_TOOLWINDOW;
        ex = on ? ex | N.WS_EX_NOACTIVATE : ex & ~(long)N.WS_EX_NOACTIVATE;
        N.SetWindowLongPtr(_hwnd, N.GWL_EXSTYLE, new IntPtr(ex));
    }

    /// <summary>Clicks and taps don't take focus from the app in front, except on the text box (see <see cref="BeginTyping"/>).</summary>
    IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (_typing) return IntPtr.Zero;
        switch (msg)
        {
            case N.WM_MOUSEACTIVATE: handled = true; return new IntPtr(N.MA_NOACTIVATE);
            case N.WM_POINTERACTIVATE: handled = true; return new IntPtr(N.PA_NOACTIVATE);
        }
        return IntPtr.Zero;
    }

    /// <summary>3.18: warm the AI model and (when the microphone is allowed) the offline recogniser.</summary>
    void WarmForInput()
    {
        if (!IsVisible || _hiding) return;
        _ask.Warm();
        if (Arctolite.Core.Settings.MicrophoneGate.Enabled && AskSpeech.OfflineSupported && !CenterExtrasStore.S.Island.UseWindowsSpeech)
            SpeechRecognition.Warm(AskSpeech.Engine);
    }

    void BeginTyping()
    {
        _ask.Warm();
        if (_typing) return;
        _typing = true;
        SetNoActivate(false);
        Activate(); // allowed: this process just got the click or tap
        Dispatcher.BeginInvoke(() => { _box.Box.Focus(); Keyboard.Focus(_box.Box); }, DispatcherPriority.Input);
    }

    void EndTyping()
    {
        _typing = false;
        SetNoActivate(true);
    }

    GlassButton PillButton(string glyph, string tip, Action click)
    {
        var b = new GlassButton(glyph, null, circle: true, glyphSize: 15) { Width = 40, Height = 40, MinWidth = 40, MinHeight = 40, Margin = new Thickness(4, 0, 2, 0), VerticalAlignment = VerticalAlignment.Center };
        b.SetRest(Brushes.Transparent);
        b.BorderThickness = new Thickness(0);
        b.SetForeground(P.Text);
        b.ToolTip = tip;
        AutomationProperties.SetName(b, tip);
        b.Click += click;
        return b;
    }

    GlassButton CardButton(string glyph, string? text, Action click)
    {
        var b = new GlassButton(glyph, text, glyphSize: 13) { MinHeight = 40, MinWidth = 40, Margin = new Thickness(0, 0, 6, 0) };
        b.SetRest(P.Card);
        b.BorderBrush = P.Line;
        b.SetForeground(P.Text);
        b.Click += click;
        return b;
    }

    // ───────── showing and hiding ─────────

    void ShowIsland(bool fromKeyboard, bool quiet = false)
    {
        _hiding = false;
        var area = SystemParameters.WorkArea;
        var (left, top) = IslandLogic.Place(area.Left, area.Top, area.Width);
        Left = left;
        Top = top;
        bool wasVisible = IsVisible;
        _otherApp = N.GetForegroundWindow();
        _shownAt = DateTime.UtcNow;
        _pillHost.BeginAnimation(OpacityProperty, null); // a hide that was still fading out
        _pillHost.Opacity = 1;
        if (!wasVisible)
        {
            _pillHost.Width = IslandLogic.PillClosedWidth;
            _pillHost.Height = IslandLogic.PillClosedHeight;
            Show();
        }
        if (_hwnd != IntPtr.Zero) N.SetWindowPos(_hwnd, N.HWND_TOPMOST, 0, 0, 0, 0, N.SWP_NOACTIVATE | N.SWP_NOMOVE | N.SWP_NOSIZE | N.SWP_SHOWWINDOW);
        SetOpen(true, animate: !wasVisible);
        _card.Visibility = _ask.Turns.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        SetState(_ask.Busy ? IslandState.Thinking : _ask.Turns.Count > 0 ? IslandState.Done : IslandState.Idle);
        _watch.Start();
        // 3.18: an idle-unloaded model (and the offline speech model) start loading as the island opens.
        if (!wasVisible) Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(WarmForInput));
        // The keyboard shortcut means the hands are on the keyboard: ready to type. Anything else leaves the app in front alone.
        if (fromKeyboard) BeginTyping();
        else if (!quiet && !wasVisible && CenterExtrasStore.S.Island.ListenOnOpen && _dictation is null && !_ask.Busy && Arctolite.Core.Settings.MicrophoneGate.Enabled)
            Dispatcher.BeginInvoke(() => _ = Dictate(tapped: false), DispatcherPriority.Loaded);
    }

    void HideIsland()
    {
        if (!IsVisible || _hiding) return;
        _hiding = true;
        StopReading();
        _dictation?.Stop();
        _speechCts?.Cancel();
        _speechPanel.Visibility = Visibility.Collapsed;
        _watch.Stop();
        if (_typing) EndTyping();
        void Done()
        {
            if (!_hiding) return; // opened again meanwhile
            _hiding = false;
            _glowTick.Stop();
            StopGlowAnimation();
            ShowSettingsPane(false);
            Hide();
            if (!_ask.Busy && _setupCts is null) _ask.Release(); // a model download carries on (and asks when it's done)
        }
        if (!Anim.Active) { Done(); return; }
        _card.Visibility = Visibility.Collapsed;
        SetOpen(false, animate: true);
        Anim.Fade(_pillHost, 0, 200, Done, delayMs: 120);
    }

    /// <summary>Not typing: close when another app comes to the front (unless set to stay open, or still answering).</summary>
    void WatchForeground()
    {
        if (!IsVisible || _typing || _hiding) return;
        var fg = N.GetForegroundWindow();
        if (fg == _otherApp || fg == _hwnd || fg == IntPtr.Zero) return;
        // Just opened from Arctolite Center (which closes as the island opens): the app under it comes back to the front.
        if (DateTime.UtcNow - _shownAt < TimeSpan.FromMilliseconds(900)) { _otherApp = fg; return; }
        if (IslandLogic.CloseOnClickAway(CenterExtrasStore.S.Island, Working)) HideIsland();
        else _otherApp = fg;
    }

    /// <summary>The pill grows from the small closed island into the question row (and back), smoothly.</summary>
    void SetOpen(bool open, bool animate)
    {
        double w = open ? IslandLogic.PillOpenWidth : IslandLogic.PillClosedWidth, h = open ? IslandLogic.PillOpenHeight : IslandLogic.PillClosedHeight;
        _row.Visibility = open ? Visibility.Visible : Visibility.Hidden;
        _spark.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
        if (animate && Anim.Active)
        {
            Anim.To(_pillHost, WidthProperty, w, 340, Anim.Spring, from: _pillHost.ActualWidth > 0 ? _pillHost.ActualWidth : _pillHost.Width);
            Anim.To(_pillHost, HeightProperty, h, 300, Anim.Spring, from: _pillHost.ActualHeight > 0 ? _pillHost.ActualHeight : _pillHost.Height);
            if (open) { _row.Opacity = 0; Anim.Fade(_row, 1, 200, delayMs: 120); }
        }
        else
        {
            _pillHost.BeginAnimation(WidthProperty, null);
            _pillHost.BeginAnimation(HeightProperty, null);
            _pillHost.Width = w;
            _pillHost.Height = h;
            _row.BeginAnimation(OpacityProperty, null);
            _row.Opacity = 1;
        }
    }

    // ───────── the glow ─────────

    void SetState(IslandState state)
    {
        _state = state;
        var glow = IslandLogic.Glow(state, Anim.Enabled && !Anim.Reduced, _level);
        // 3.17: nothing turns while the display is off or the PC is locked.
        bool moving = glow.Moving && IsVisible && !GlowPlayback.NobodyLooking(GlowWatch.DisplayOn, GlowWatch.SessionLocked);
        // Thinking and answering turn at a fixed speed: WPF animations on the glow's own transform and soft layer, so
        // a busy UI thread doesn't make it stutter. Listening follows the microphone's level, so it keeps its tick
        // (as does Compatibility rendering).
        if (moving && state != IslandState.Listening && !AccentGlow.Legacy && StartGlowAnimation(glow)) _glowTick.Stop();
        else
        {
            StopGlowAnimation();
            _glowSoft.Opacity = glow.Opacity;
            if (moving) { _lastTick = _clock.Elapsed.TotalSeconds; _glowTick.Start(); }
            else _glowTick.Stop();
        }
        _glowEdge.Opacity = AccentGlowLogic.EdgeOpacity(glow.Opacity);
    }

    (double Dps, double Opacity)? _glowAnim; // the running glow animation's speed and opacity (null: none)

    /// <summary>Turns and breathes the glow by WPF animations from where it is now. False if WPF refused (the tick takes over).</summary>
    bool StartGlowAnimation(IslandGlow glow)
    {
        if (_glowAnim is { } run && run.Dps == glow.DegreesPerSecond && run.Opacity == glow.Opacity) return true;
        try
        {
            StopGlowAnimation();
            double now = _clock.Elapsed.TotalSeconds;
            var turn = new System.Windows.Media.Animation.DoubleAnimation(_angle, _angle + 360, new Duration(TimeSpan.FromSeconds(360 / glow.DegreesPerSecond)))
            { RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever };
            System.Windows.Media.Animation.Timeline.SetDesiredFrameRate(turn, GlowPlayback.FrameRate);
            turn.Freeze();
            // IslandLogic.Breathe: opacity × (1 + 0.03 sin(2π now / 2.4)), continued from now.
            var breathe = new System.Windows.Media.Animation.DoubleAnimation(glow.Opacity, glow.Opacity * (1 + GlowPlayback.BreatheDepth),
                new Duration(TimeSpan.FromSeconds(GlowPlayback.BreathePeriod)))
            {
                RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever,
                EasingFunction = new GlowBreatheEase(GlowPlayback.BreatheFraction(now, 0)),
            };
            System.Windows.Media.Animation.Timeline.SetDesiredFrameRate(breathe, GlowPlayback.FrameRate);
            breathe.Freeze();
            _glowTurn.BeginAnimation(RotateTransform.AngleProperty, turn);
            _glowSoft.BeginAnimation(OpacityProperty, breathe);
            _glowAnim = (glow.DegreesPerSecond, glow.Opacity);
            return true;
        }
        catch (Exception ex)
        {
            Log.Note("AI island glow animation: " + ex.Message);
            StopGlowAnimation();
            return false;
        }
    }

    /// <summary>Stops the glow's animations, keeping the angle it reached (the tick or a later animation carries on from it).</summary>
    void StopGlowAnimation()
    {
        if (_glowAnim is null) return;
        _glowAnim = null;
        try
        {
            double a = _glowTurn.Angle;
            _glowTurn.BeginAnimation(RotateTransform.AngleProperty, null);
            _angle = double.IsFinite(a) ? ((a % 360) + 360) % 360 : _angle;
            _glowTurn.Angle = _angle;
            _glowSoft.BeginAnimation(OpacityProperty, null);
        }
        catch (Exception ex) { Log.Note("AI island glow animation: " + ex.Message); }
    }

    void TickGlow()
    {
        double now = _clock.Elapsed.TotalSeconds, dt = now - _lastTick;
        _lastTick = now;
        var glow = IslandLogic.Glow(_state, Anim.Enabled && !Anim.Reduced, _level);
        if (!glow.Moving || !IsVisible) { _glowTick.Stop(); return; }
        _angle = IslandLogic.Turn(_angle, glow, dt);
        _glowTurn.Angle = _angle;
        _glowSoft.Opacity = glow.Opacity * IslandLogic.Breathe(now, glow);
    }

    // ───────── asking ─────────

    void SendOrStop()
    {
        if (_ask.Busy) { _ask.Stop(); return; }
        if (_dictation is not null) { _dictation.Stop(); return; }
        Ask(_box.Text);
    }

    void Ask(string q)
    {
        q = q.Trim();
        if (q.Length == 0 || _ask.Busy) return;
        if (_setupCts is not null) { _setupQuestion = q; _box.Text = ""; Flash("It's asked as soon as the download is done"); return; }
        _setupPanel.Visibility = Visibility.Collapsed;
        _box.Text = "";
        SetPlaceholder("Ask a follow-up");
        _send.GlyphText = "";
        AutomationProperties.SetName(_send, "Stop");
        SetState(IslandState.Thinking);
        StartReading(); // a new question: whatever was being read stops
        // A Live Activity while it answers (seen in the pill and Notification Center if the island is put away).
        Arctolite.UI.Notifications.LiveActivities.Start("ai.island", "ai", "AI is answering", q.Length > 60 ? q[..60] + "…" : q, indeterminate: true, link: "action:" + ActionKey,
            actions: new[] { new Arctolite.Core.Notifications.LiveAction("stop", "Stop") }, onAction: _ => _ask.Stop());
        var run = _ask.AskAsync(q); // adds the question and an empty answer right away
        RenderTurns();
        ShowCard();
        _ = run;
    }

    void OnProgress(string? status, string text)
    {
        _status.Text = status ?? "";
        _status.Visibility = string.IsNullOrEmpty(status) ? Visibility.Collapsed : Visibility.Visible;
        if (text.Length > 0 && _state != IslandState.Answering) SetState(IslandState.Answering);
        if (_answerView is null) RenderTurns();
        _answerView?.SetText(text);
        _scroll.ScrollToEnd();
        FeedReading(text, final: false);
    }

    void OnFinished()
    {
        _status.Visibility = Visibility.Collapsed;
        _send.GlyphText = "";
        AutomationProperties.SetName(_send, "Send");
        SetState(_ask.Turns.Count > 0 ? IslandState.Done : IslandState.Idle);
        if (_listenAfterAnswer)
        {
            _listenAfterAnswer = false;
            if (IsVisible && !_hiding && _ask.Turns.Count == 0)
                Dispatcher.BeginInvoke(() => { if (IsVisible && !_hiding && _dictation is null && !_ask.Busy) _ = Dictate(tapped: false); }, DispatcherPriority.Loaded);
        }
        if (_ask.Turns.LastOrDefault() is { Mine: false } last) { _answerView?.SetText(last.Text); FeedReading(last.Text, final: true); }
        else StopReading();
        Arctolite.UI.Notifications.LiveActivities.End("ai.island");
        if (!IsVisible && _ask.Turns.LastOrDefault() is { Mine: false } answer && answer.Text.Length > 0)
        {
            // Put away while it answered: say the answer is ready (tap brings the island back).
            var t = answer.Text.Trim();
            Arctolite.UI.Notifications.NotificationHub.PostSimple("ai", "The island's answer is ready", t.Length > 140 ? t[..140] + "…" : t, "action:" + ActionKey, "island", "answer");
        }
        if (!IsVisible) _ask.Release(); // hidden while it answered: let the model go now
    }

    void ShowCard()
    {
        if (_card.Visibility == Visibility.Visible) return;
        _card.Visibility = Visibility.Visible;
        if (Anim.Active && _card.RenderTransform is ScaleTransform st)
        {
            _card.Opacity = 0;
            Anim.Fade(_card, 1, 180);
            st.ScaleY = 0.9;
            Anim.Scale(st, 1, 260, Anim.Spring);
        }
    }

    /// <summary>The chat as the card shows it: each question small and dim, each answer as Markdown.</summary>
    void RenderTurns()
    {
        _turns.Children.Clear();
        _answerView = null;
        foreach (var (mine, text) in _ask.Turns)
        {
            if (mine)
            {
                var q = Ui.Text(text, 13, P.SubText, FontWeights.SemiBold, wrap: true);
                q.Margin = new Thickness(0, _turns.Children.Count == 0 ? 0 : 14, 0, 6);
                _turns.Children.Add(q);
                continue;
            }
            var md = new MarkdownView(new MdStyle { P = P, Size = 14, OpenLink = url => WebLinks.Open(url), Copy = Copy });
            md.SetText(text.Length == 0 ? "…" : text);
            _turns.Children.Add(md);
            _answerView = md;
        }
        _scroll.ScrollToEnd();
    }

    void NewChat()
    {
        StopReading();
        bool wasBusy = _ask.Busy;
        _ask.NewChat();
        if (_setupCts is null) { _setupPanel.Visibility = Visibility.Collapsed; _setupQuestion = null; }
        _turns.Children.Clear();
        _answerView = null;
        _status.Visibility = Visibility.Collapsed;
        ShowSettingsPane(false);
        if (_dictation is null && _speechCts is null) _card.Visibility = Visibility.Collapsed;
        SetPlaceholder("Ask anything");
        if (_dictation is null) SetState(IslandState.Idle);
        // A fresh chat starts listening right away (as when the island opens), unless auto-listen is off. A stopped
        // answer finishes first (Busy until then): OnFinished starts listening for it.
        if (!IslandLogic.ListenAfterNew(CenterExtrasStore.S.Island, Arctolite.Core.Settings.AIGate.Enabled, Arctolite.Core.Settings.MicrophoneGate.Enabled,
                _dictation is not null, _speechCts is not null)) return;
        if (wasBusy || _ask.Busy) _listenAfterAnswer = true;
        else Dispatcher.BeginInvoke(() => { if (IsVisible && !_hiding && _dictation is null && !_ask.Busy) _ = Dictate(tapped: false); }, DispatcherPriority.Loaded);
    }

    /// <summary>New was tapped while an answer was still stopping: listen once it has.</summary>
    bool _listenAfterAnswer;

    void OpenInAI()
    {
        var pending = _box.Text;
        HideIsland();
        _ask.OpenInAI(pending);
    }

    void CopyAnswer()
    {
        var last = _ask.Turns.LastOrDefault(t => !t.Mine).Text;
        if (!string.IsNullOrWhiteSpace(last)) Copy(Md.Plain(last));
    }

    void Copy(string text)
    {
        if (text.Trim().Length == 0) return;
        try { Clipboard.SetText(text); Flash("Copied"); }
        catch { Flash("The clipboard is busy. Try again."); }
    }

    void Flash(string text)
    {
        _status.Text = text;
        _status.Visibility = Visibility.Visible;
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.6) };
        t.Tick += (_, _) => { t.Stop(); if (_status.Text == text) _status.Visibility = Visibility.Collapsed; };
        t.Start();
    }

    void SetPlaceholder(string text) { if (_box.Children[1] is TextBlock t) t.Text = text; }

    // ───────── Arctolite AI's first download, on the card ─────────

    /// <summary>The question needs the model: offer its download here instead of "Open in AI".</summary>
    void ShowSetup(string question)
    {
        _setupQuestion = question;
        if (_setupCts is not null) return; // already downloading: the newest question is asked when it's done
        BuildSetupOffer(null);
    }

    /// <summary>
    /// Everything is downloaded but the model didn't start (an antivirus blocking llama-server, …): the reason and
    /// Try again, which asks the question again. Never a download offer.
    /// </summary>
    void ShowStartProblem(string question, string message, bool vcRuntime)
    {
        if (_setupCts is not null) return;
        _setupQuestion = null;
        if (vcRuntime)
        {
            // The engine can't run without Microsoft's Visual C++ runtime: offer to install it, then ask again.
            ShowVcRuntimeOffer(message, () =>
            {
                if (_ask.Busy) return;
                _ask.ForgetLast();
                RenderTurns();
                Ask(question);
            });
            return;
        }
        ShowCard();
        _setupPanel.Children.Clear();
        _setupPanel.Children.Add(Ui.Text("The AI engine didn't start", 14, P.Text, FontWeights.SemiBold, wrap: true));
        var row = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        var again = CardButton(Glyph.Refresh, "Try again", () =>
        {
            _setupPanel.Visibility = Visibility.Collapsed;
            if (_ask.Busy) return;
            _ask.ForgetLast(); // the failed answer goes; the question is asked again
            RenderTurns();
            Ask(question);
        });
        again.SetAccent(true);
        again.Margin = new Thickness(0, 0, 6, 6);
        AutomationProperties.SetName(again, "Try again to start the AI engine");
        row.Children.Add(again);
        var later = CardButton(Glyph.Close, "Not now", () => _setupPanel.Visibility = Visibility.Collapsed);
        later.Margin = new Thickness(0, 0, 6, 6);
        row.Children.Add(later);
        _setupPanel.Children.Add(row);
        _setupPanel.Visibility = Visibility.Visible;
        Ui.Announce(_setupPanel, message);
    }

    /// <summary>
    /// The Visual C++ runtime offer: why, what Install it does (consent), Install it / Microsoft's page / Not now. Install
    /// it downloads Microsoft's signed installer, runs it through Windows' permission prompt and, when it worked, calls
    /// <paramref name="retry"/> to start the engine again.
    /// </summary>
    void ShowVcRuntimeOffer(string message, Action retry)
    {
        ShowCard();
        _setupPanel.Children.Clear();
        _setupPanel.Children.Add(Ui.Text("The AI engine needs the Microsoft Visual C++ Runtime", 14, P.Text, FontWeights.SemiBold, wrap: true));
        var why = Ui.Text(message, 13, P.Text, wrap: true);
        why.Margin = new Thickness(0, 4, 0, 4);
        _setupPanel.Children.Add(why);
        var consent = Ui.Text(VcRedist.ConsentText, 12, P.SubText, wrap: true);
        consent.Margin = new Thickness(0, 0, 0, 6);
        _setupPanel.Children.Add(consent);
        var row = new WrapPanel();
        var install = CardButton(Glyph.Download, "Install it", () => _ = InstallVcRuntime(retry));
        install.SetAccent(true);
        install.Margin = new Thickness(0, 0, 6, 6);
        AutomationProperties.SetName(install, "Install the Microsoft Visual C++ Runtime");
        row.Children.Add(install);
        var page = CardButton(Glyph.NewWindow, "Microsoft's link", () => WebLinks.Open(VcRuntimeInstaller.Url));
        page.Margin = new Thickness(0, 0, 6, 6);
        row.Children.Add(page);
        var later = CardButton(Glyph.Close, "Not now", () => _setupPanel.Visibility = Visibility.Collapsed);
        later.Margin = new Thickness(0, 0, 6, 6);
        row.Children.Add(later);
        _setupPanel.Children.Add(row);
        _setupPanel.Visibility = Visibility.Visible;
        Ui.Announce(_setupPanel, message);
    }

    async Task InstallVcRuntime(Action retry)
    {
        if (_setupCts is not null) return;
        var cts = _setupCts = new CancellationTokenSource();
        _setupPanel.Children.Clear();
        var line = Ui.Text("Downloading the Microsoft Visual C++ Runtime…", 13, P.Text, FontWeights.SemiBold, wrap: true);
        _setupPanel.Children.Add(line);
        var hint = Ui.Text("Windows asks for your permission before it installs.", 12, P.SubText, wrap: true);
        hint.Margin = new Thickness(0, 2, 0, 6);
        _setupPanel.Children.Add(hint);
        var cancel = CardButton(Glyph.Close, "Cancel", () => cts.Cancel());
        cancel.Margin = new Thickness(0, 0, 6, 6);
        _setupPanel.Children.Add(cancel);
        _setupPanel.Visibility = Visibility.Visible;
        SetState(IslandState.Thinking);
        VcInstallResult? result = null;
        try
        {
            result = await VcRuntimeInstaller.InstallAsync(new Progress<string>(t => line.Text = t), cts.Token);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Log.Warn("AI island VC++ runtime: " + ex.Message); }
        finally
        {
            if (_setupCts == cts) _setupCts = null;
            cts.Dispose();
            if (_state == IslandState.Thinking && !_ask.Busy) SetState(_ask.Turns.Count > 0 ? IslandState.Done : IslandState.Idle);
        }
        if (result is { Succeeded: true })
        {
            _setupPanel.Visibility = Visibility.Collapsed;
            Flash(result.Message);
            retry();
            return;
        }
        ShowVcRuntimeOffer(result?.Message ?? "The installation was stopped. " + VcRedist.ManualText(VcRuntimeInstaller.Url), retry);
    }

    /// <summary>What the download is, Gemma's terms (when they apply) and the button that downloads.</summary>
    void BuildSetupOffer(string? problem, bool resume = false, string? goLabel = null)
    {
        ShowCard();
        _setupPanel.Children.Clear();
        var needs = CenterAsk.Needs; // only what's really missing: a model already on disk is never offered again
        string name = needs.DownloadName, size = IslandLogic.SizeText(needs.MissingBytes);
        bool terms = CenterAsk.SetupNeedsTerms;
        if (problem is not null)
        {
            var p = Ui.Text(problem, 13, P.Text, wrap: true);
            p.Margin = new Thickness(0, 0, 0, 4);
            _setupPanel.Children.Add(p);
        }
        _setupPanel.Children.Add(Ui.Text(needs.Title(IslandLogic.SizeText), 14, P.Text, FontWeights.SemiBold, wrap: true));
        var body = Ui.Text(needs.Explanation, 12, P.SubText, wrap: true);
        body.Margin = new Thickness(0, 2, 0, 6);
        _setupPanel.Children.Add(body);
        if (terms)
        {
            var t = new TextBlock { TextWrapping = TextWrapping.Wrap, FontFamily = Theme.UiFont, FontSize = Theme.Fs(12), Foreground = P.SubText, Margin = new Thickness(0, 0, 0, 8) };
            t.Inlines.Add(new System.Windows.Documents.Run("Gemma is Google's model. By downloading you agree to the "));
            t.Inlines.Add(Link("Gemma Terms of Use", AIEngineFactory.GemmaTermsUrl));
            t.Inlines.Add(new System.Windows.Documents.Run(" and the "));
            t.Inlines.Add(Link("Prohibited Use Policy", Arctolite.Core.Apps.AI.AIDownloads.GemmaProhibitedUseUrl));
            t.Inlines.Add(new System.Windows.Documents.Run(". llama.cpp is MIT licensed."));
            _setupPanel.Children.Add(t);
        }
        var row = new WrapPanel();
        var go = CardButton(Glyph.Download, goLabel ?? (resume ? "Resume download" : terms ? "Accept and download" : "Download"), () => _ = RunSetup(terms));
        go.SetAccent(true);
        go.Margin = new Thickness(0, 0, 6, 6);
        AutomationProperties.SetName(go, terms ? $"Accept the Gemma terms and download {name}, {size}" : $"Download {name}, {size}");
        row.Children.Add(go);
        if (terms)
        {
            var read = CardButton(Glyph.NewWindow, "Gemma terms", () => WebLinks.Open(AIEngineFactory.GemmaTermsUrl));
            read.Margin = new Thickness(0, 0, 6, 6);
            row.Children.Add(read);
        }
        var later = CardButton(Glyph.Close, "Not now", () => { _setupPanel.Visibility = Visibility.Collapsed; _setupQuestion = null; });
        later.Margin = new Thickness(0, 0, 6, 6);
        row.Children.Add(later);
        _setupPanel.Children.Add(row);
        _setupPanel.Visibility = Visibility.Visible;
    }

    System.Windows.Documents.Hyperlink Link(string text, string url)
    {
        var h = new System.Windows.Documents.Hyperlink(new System.Windows.Documents.Run(text)) { Foreground = P.AccentText };
        h.Click += (_, e) => { e.Handled = true; WebLinks.Open(url); };
        return h;
    }

    /// <summary>Downloads llama.cpp and the model on the card (progress and Cancel), then asks the waiting question.</summary>
    async Task RunSetup(bool acceptTerms)
    {
        if (_setupCts is not null) return;
        if (Arctolite.UI.IntroSettings.IntroAIDownload.Running)
        {
            BuildSetupOffer("The model is already downloading from the welcome screen. Ask again when it's done.");
            return;
        }
        var cts = _setupCts = new CancellationTokenSource();
        _setupPanel.Children.Clear();
        var line = Ui.Text("Starting the download…", 13, P.Text, FontWeights.SemiBold, wrap: true);
        _setupPanel.Children.Add(line);
        var fill = new ColumnDefinition { Width = new GridLength(0.0001, GridUnitType.Star) };
        var rest = new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) };
        var bar = new Grid { Height = 6, Margin = new Thickness(0, 8, 0, 6) };
        bar.ColumnDefinitions.Add(fill);
        bar.ColumnDefinitions.Add(rest);
        var track = new Border { CornerRadius = new CornerRadius(3), Background = new SolidColorBrush(Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF)) };
        Grid.SetColumnSpan(track, 2);
        bar.Children.Add(track);
        bar.Children.Add(new Border { CornerRadius = new CornerRadius(3), Background = Theme.AccentBrush });
        _setupPanel.Children.Add(bar);
        var hint = Ui.Text("Resumes where it stopped if it's interrupted. You can close the island: it keeps going.", 12, P.SubText, wrap: true);
        hint.Margin = new Thickness(0, 0, 0, 6);
        _setupPanel.Children.Add(hint);
        var cancel = CardButton(Glyph.Close, "Cancel download", () => cts.Cancel());
        cancel.Margin = new Thickness(0, 0, 6, 6);
        _setupPanel.Children.Add(cancel);
        _setupPanel.Visibility = Visibility.Visible;
        ShowCard();
        SetState(IslandState.Thinking);
        var needs = CenterAsk.Needs;
        long total = Math.Max(1, needs.MissingBytes);
        string what = needs.ModelMissing ? needs.ModelName : "the AI engine";
        var parts = new Dictionary<string, long>();
        var progress = new Progress<DownloadProgress>(p =>
        {
            parts[p.What] = p.Done;
            long done = parts.Values.Sum();
            double f = Math.Clamp(done / (double)Math.Max(total, done), 0, 1);
            fill.Width = new GridLength(Math.Max(f, 0.0001), GridUnitType.Star);
            rest.Width = new GridLength(Math.Max(1 - f, 0.0001), GridUnitType.Star);
            line.Text = $"Downloading {what}… {f:P0} ({done / 1_000_000} of {total / 1_000_000} MB)";
        });
        try
        {
            await _ask.InstallAsync(acceptTerms, progress, cts.Token);
            _setupPanel.Visibility = Visibility.Collapsed;
            Flash("Arctolite AI is ready");
            var q = _setupQuestion;
            _setupQuestion = null;
            if (q is not null && !_ask.Busy)
            {
                _ask.ForgetLast(); // "needs its model first" goes; the question is asked for real
                RenderTurns();
                if (_setupCts == cts) _setupCts = null;
                Ask(q);
            }
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            BuildSetupOffer("Download paused.", resume: true);
        }
        catch (Exception ex)
        {
            Log.Warn("AI island setup: " + ex.Message);
            if (LlamaStartup.NeedsVcRuntime(ex)) ShowVcRuntimeOffer(LlamaStartup.StartFailure(ex)?.Message ?? ex.Message, () => _ = RunSetup(acceptTerms));
            else BuildSetupOffer(Arctolite.Core.Apps.AI.AIEngineStartException.Describe(ex), resume: true,
                goLabel: ex is Arctolite.Core.Apps.AI.AIEngineStartException ? "Try again" : null);
        }
        finally
        {
            if (_setupCts == cts) _setupCts = null;
            cts.Dispose();
            if (_state == IslandState.Thinking && !_ask.Busy) SetState(_ask.Turns.Count > 0 ? IslandState.Done : IslandState.Idle);
            if (!IsVisible && !_ask.Busy) _ask.Release();
        }
    }

    // ───────── speaking ─────────

    /// <summary>
    /// Listens for a question in the island itself. <paramref name="tapped"/>: you tapped the microphone (false: it opened
    /// listening). Speaking never opens Arctolite AI: the offline engine is downloaded right on the card (with
    /// progress), or Windows' speech recognition is used; only "Open in AI" goes to the app.
    /// </summary>
    async Task Dictate(bool tapped)
    {
        _ask.Warm();
        if (_dictation is not null) { _dictation.Stop(); return; } // tap to stop
        if (_speechCts is not null) { _speechCts.Cancel(); return; } // tapped again while downloading: stop the download
        if (_ask.Busy) return;
        var plan = AskSpeech.Plan(CenterExtrasStore.S.Island.UseWindowsSpeech, tapped);
        switch (plan)
        {
            case IslandSpeechPlan.MicrophoneOff:
                ShowCard();
                Flash(Arctolite.Core.Settings.MicrophoneGate.OffMessage);
                return;
            case IslandSpeechPlan.Offer:
                ShowSpeechOffer();
                return;
            case IslandSpeechPlan.Download:
                if (!await DownloadSpeech()) return;
                plan = AskSpeech.Plan(CenterExtrasStore.S.Island.UseWindowsSpeech, tapped: true);
                if (plan is not (IslandSpeechPlan.Offline or IslandSpeechPlan.Windows)) return;
                break;
        }
        _speechPanel.Visibility = Visibility.Collapsed;
        StopReading(); // the microphone mustn't hear the answer being read
        IDictation d = AskSpeech.Make(plan);
        _dictation = d;
        _mic.SetAccent(true);
        AutomationProperties.SetName(_mic, "Stop listening");
        SetState(IslandState.Listening);
        SetPlaceholder("Listening… tap the microphone to stop");
        ShowListenRow(true);
        string prefix = _box.Text.Length > 0 && !char.IsWhiteSpace(_box.Text[^1]) ? _box.Text + " " : _box.Text;
        d.Partial += p => Dispatcher.BeginInvoke(() => { if (_dictation == d) _box.Text = prefix + p; });
        d.Level += level => Dispatcher.BeginInvoke(() => { if (_dictation == d) _level = level; });
        string text = "";
        try { text = await d.ListenAsync(CancellationToken.None); }
        catch (Exception ex)
        {
            Log.Warn("AI island dictation: " + ex.Message);
            ShowCard();
            Flash(ex.Message);
            // Windows' recognizer isn't set up and the offline one can be downloaded: offer that on the card.
            if (plan == IslandSpeechPlan.Windows && AskSpeech.OfflineSupported && !AskSpeech.OfflineReady) ShowSpeechOffer();
        }
        finally
        {
            if (_dictation == d) _dictation = null;
            _level = 0;
            _mic.SetAccent(false);
            _mic.SetRest(Brushes.Transparent);
            _mic.SetForeground(P.Text);
            AutomationProperties.SetName(_mic, "Speak your question (tap again to stop)");
            ShowListenRow(false);
            SetPlaceholder(_ask.Turns.Count > 0 ? "Ask a follow-up" : "Ask anything");
            if (_state == IslandState.Listening) SetState(_ask.Turns.Count > 0 ? IslandState.Done : IslandState.Idle);
        }
        if (!IsVisible) return;
        var q = (prefix + text).Trim();
        _box.Text = q;
        if (text.Trim().Length > 0) Ask(q);
    }

    /// <summary>Downloads the offline speech engine on the card; true when it's ready.</summary>
    async Task<bool> DownloadSpeech()
    {
        var cts = _speechCts = new CancellationTokenSource();
        ShowCard();
        _speechPanel.Children.Clear();
        var line = Ui.Text(IslandLogic.DownloadStatus(0, 0), 13, P.Text, wrap: true);
        _speechPanel.Children.Add(line);
        var hint = Ui.Text("One time, then speaking works offline. Tap the microphone again to stop.", 12, P.SubText, wrap: true);
        hint.Margin = new Thickness(0, 2, 0, 6);
        _speechPanel.Children.Add(hint);
        var row = new WrapPanel();
        row.Children.Add(CardButton(Glyph.Close, "Cancel", () => cts.Cancel()));
        row.Children.Add(CardButton(Glyph.Mic, "Use Windows speech", () => { UseWindowsSpeech(); cts.Cancel(); }));
        _speechPanel.Children.Add(row);
        _speechPanel.Visibility = Visibility.Visible;
        _mic.SetAccent(true);
        SetState(IslandState.Thinking);
        try
        {
            await AskSpeech.DownloadAsync(t => line.Text = t, cts.Token);
            _speechPanel.Visibility = Visibility.Collapsed;
            return IsVisible;
        }
        catch (OperationCanceledException)
        {
            _speechPanel.Visibility = Visibility.Collapsed;
            // "Use Windows speech" cancels the download and listens with Windows' recognizer instead.
            if (CenterExtrasStore.S.Island.UseWindowsSpeech && IsVisible) _ = Dispatcher.BeginInvoke(() => _ = Dictate(tapped: true), DispatcherPriority.Background);
            return false;
        }
        catch (Exception ex)
        {
            Log.Warn("AI island speech download: " + ex.Message);
            ShowSpeechOffer("The download didn't work: " + ex.Message);
            return false;
        }
        finally
        {
            if (_speechCts == cts) _speechCts = null;
            cts.Dispose();
            _mic.SetAccent(false);
            _mic.SetRest(Brushes.Transparent);
            _mic.SetForeground(P.Text);
            if (_state == IslandState.Thinking && !_ask.Busy) SetState(_ask.Turns.Count > 0 ? IslandState.Done : IslandState.Idle);
        }
    }

    /// <summary>The card's offer: download offline speech recognition here, or use Windows' (never opens Arctolite AI).</summary>
    void ShowSpeechOffer(string? problem = null)
    {
        ShowCard();
        _speechPanel.Children.Clear();
        _speechPanel.Children.Add(Ui.Text(problem ?? "Speaking needs speech recognition", 13, P.Text, FontWeights.SemiBold, wrap: true));
        var body = Ui.Text($"Download {AskSpeech.EngineName} once ({AskSpeech.SizeText}) and it works offline, on this PC. Or use Windows' speech recognition (needs Online speech recognition in Windows Settings).", 12, P.SubText, wrap: true);
        body.Margin = new Thickness(0, 2, 0, 6);
        _speechPanel.Children.Add(body);
        var row = new WrapPanel();
        var get = CardButton(Glyph.Download, "Download", () => _ = Dictate(tapped: true));
        get.SetAccent(true);
        row.Children.Add(get);
        row.Children.Add(CardButton(Glyph.Mic, "Use Windows speech", () => { UseWindowsSpeech(); _ = Dictate(tapped: true); }));
        _speechPanel.Children.Add(row);
        _speechPanel.Visibility = Visibility.Visible;
    }

    static void UseWindowsSpeech() => CenterExtrasStore.Update(x => x.Island.UseWindowsSpeech = true);

    /// <summary>The listening row: a big "tap to stop" and the auto-listen quick switch.</summary>
    void BuildListenRow()
    {
        var stop = CardButton(Glyph.Mic, "Listening — tap to stop", () => _dictation?.Stop());
        stop.SetAccent(true);
        stop.Margin = new Thickness(0, 0, 6, 6);
        _listenRow.Children.Add(stop);
        _autoListen = CardButton("", "", ToggleAutoListen);
        _autoListen.Margin = new Thickness(0, 0, 6, 6);
        UpdateAutoListen();
        _listenRow.Children.Add(_autoListen);
    }

    void ToggleAutoListen()
    {
        CenterExtrasStore.Update(x => x.Island.ListenOnOpen = !x.Island.ListenOnOpen);
        UpdateAutoListen();
        Flash(CenterExtrasStore.S.Island.ListenOnOpen ? "It listens as soon as it opens" : "It won't listen until you tap the microphone");
    }

    void UpdateAutoListen()
    {
        if (_autoListen is null) return;
        bool on = CenterExtrasStore.S.Island.ListenOnOpen;
        _autoListen.GlyphText = on ? Glyph.Check : "";
        _autoListen.Text = on ? "Auto-listen on" : "Auto-listen off";
        AutomationProperties.SetName(_autoListen, "Start listening when it opens");
        AutomationProperties.SetItemStatus(_autoListen, on ? "On" : "Off");
    }

    void ShowListenRow(bool on)
    {
        if (on) { UpdateAutoListen(); _listenRow.Visibility = Visibility.Visible; ShowCard(); }
        else
        {
            _listenRow.Visibility = Visibility.Collapsed;
            // The card was only open for listening: it folds away again.
            if (_ask.Turns.Count == 0 && _settings.Visibility != Visibility.Visible && _speechPanel.Visibility != Visibility.Visible && _setupPanel.Visibility != Visibility.Visible && _status.Visibility != Visibility.Visible)
                _card.Visibility = Visibility.Collapsed;
        }
    }

    // ───────── reading answers aloud ─────────

    ISpeaker? _speaker;
    /// <summary>The answer being read: cut into sentences as it streams in (null: nothing is being read).</summary>
    SentenceStream? _reading;
    string _readFed = "";
    /// <summary>Sentences cut before the voice was ready (it may be asking about a natural voice first).</summary>
    readonly List<SpokenSentence> _readWaiting = new();
    bool _readReady, _readEnded;
    int _readRun;

    /// <summary>A new answer is coming: read it as it arrives (when "Read answers aloud" is on).</summary>
    void StartReading()
    {
        StopReading();
        if (!IslandLogic.ShouldReadAloud(CenterExtrasStore.S.Island, Arctolite.Core.Settings.AIGate.Enabled)) return;
        _reading = new SentenceStream();
        _readFed = "";
        int run = _readRun;
        _ = PrepareVoice(run);
    }

    /// <summary>Stops reading (the island closed, a new question, listening, or the switch turned off).</summary>
    void StopReading()
    {
        _readRun++;
        // A "read with Heart?" question still open: the reading it held up is over (it's asked again next time).
        if (_heartAsk is { } ask) { _heartAsk = null; ask.TrySetResult(); }
        _reading = null;
        _readFed = "";
        _readWaiting.Clear();
        _readReady = _readEnded = false;
        try { _speaker?.Stop(); } catch (Exception ex) { Log.Warn("AI island speech: " + ex.Message); }
    }

    /// <summary>Gives the reader what's new in the answer; <paramref name="final"/>: the answer is complete.</summary>
    void FeedReading(string answer, bool final)
    {
        if (_reading is null) return;
        if (answer == CenterAsk.LockedMessage) { StopReading(); return; } // not an answer
        var (add, restart) = IslandLogic.ReadAloudDelta(_readFed, answer);
        if (restart)
        {
            // The answer was replaced (an error, say): read the new text from the start, if nothing was said yet.
            if (_readFed.Length > 0) { StopReading(); return; }
        }
        _readFed = answer;
        foreach (var x in _reading.Append(add)) Say(x);
        if (!final) return;
        foreach (var x in _reading.Complete()) Say(x);
        _readEnded = true;
        if (_readReady) _speaker?.EndOfText();
    }

    void Say(SpokenSentence x)
    {
        if (_readReady) _speaker?.Enqueue(x);
        else _readWaiting.Add(x);
    }

    /// <summary>
    /// Gets the voice ready: the one shared by every app (as Arctolite AI's quick-ask bar uses it). The first time, with
    /// no natural voice on this PC, it offers one (a small window); a natural voice that isn't downloaded falls back to
    /// Windows' voice. Sentences that arrive meanwhile wait.
    /// </summary>
    async Task PrepareVoice(int run)
    {
        try
        {
            var prefs = AIApp.Prefs;
            string language = System.Globalization.CultureInfo.CurrentUICulture.Name;
            // 3.9: Heart (HD) is the island's default and recommended voice; a voice picked for the island, or in
            // Arctolite AI's settings, is kept. Heart not downloaded yet: asked once, here on the card (Heart first,
            // Joe and Windows' voice as the alternatives).
            var plan = PlanVoice(prefs, language);
            if (plan == IslandVoicePlan.OfferHeart)
            {
                await AskHeart(language);
                if (run != _readRun) return;
                plan = PlanVoice(prefs, language);
            }
            string? windowsVoice = prefs.WindowsVoice;
            Arctolite.Core.Speech.VoiceKind kind;
            string key;
            switch (plan)
            {
                case IslandVoicePlan.IslandChoice when IslandVoice.Parse(CenterExtrasStore.S.Island.Voice) is { } chosen:
                    (kind, key) = chosen;
                    if (kind == Arctolite.Core.Speech.VoiceKind.Windows && key.Length > 0) windowsVoice = key;
                    break;
                case IslandVoicePlan.Heart:
                    (kind, key) = (Arctolite.Core.Speech.VoiceKind.Kokoro, IslandVoice.HeartKey);
                    break;
                default:
                    (kind, key) = AIVoice.Effective(prefs);
                    // Heart is downloading for the island: this answer is read with what's here now, without asking about Joe.
                    if (plan == IslandVoicePlan.Shared && !prefs.VoiceChosen && kind == Arctolite.Core.Speech.VoiceKind.Windows && !HeartDownloading)
                    {
                        await Arctolite.UI.Voices.VoiceFirstUse.AskAsync(null, language);
                        if (run != _readRun) return;
                        AIVoice.Forget();
                        (kind, key) = AIVoice.Effective(prefs);
                    }
                    break;
            }
            if (kind == Arctolite.Core.Speech.VoiceKind.Piper && (!SpeechAssets.Piper.IsReady || !SpeechAssets.Voice(key).IsReady)
                || kind == Arctolite.Core.Speech.VoiceKind.Kokoro && !SpeechAssets.KokoroReady)
                kind = Arctolite.Core.Speech.VoiceKind.Windows; // its download isn't here (any more): Windows' voice reads instead
            bool match = kind switch
            {
                Arctolite.Core.Speech.VoiceKind.Piper => _speaker is PiperSpeaker,
                Arctolite.Core.Speech.VoiceKind.Kokoro => _speaker is Arctolite.UI.Voices.KokoroSpeaker,
                _ => _speaker is WindowsSpeaker,
            };
            if (_speaker is null || !match)
            {
                _speaker?.Dispose();
                ISpeaker sp = kind switch
                {
                    Arctolite.Core.Speech.VoiceKind.Piper => new PiperSpeaker(),
                    Arctolite.Core.Speech.VoiceKind.Kokoro => new Arctolite.UI.Voices.KokoroSpeaker(),
                    _ => new WindowsSpeaker(),
                };
                sp.Failed += _ => Dispatcher.BeginInvoke(() => Flash("Reading aloud didn't work."));
                sp.SpeakingChanged += _ => Dispatcher.BeginInvoke(UpdateReadAloudButton);
                _speaker = sp;
            }
            if (_speaker is WindowsSpeaker w) w.Configure(windowsVoice, prefs.SpeechSpeed, prefs.SpeechPitch);
            else if (_speaker is PiperSpeaker p) p.Configure(key, prefs.SpeechSpeed);
            else if (_speaker is Arctolite.UI.Voices.KokoroSpeaker k) k.Configure(key, prefs.SpeechSpeed);
            if (run != _readRun || _reading is null) return;
            _speaker.Begin(this);
            _readReady = true;
            foreach (var x in _readWaiting) _speaker.Enqueue(x);
            _readWaiting.Clear();
            if (_readEnded) _speaker.EndOfText();
        }
        catch (Exception ex)
        {
            Log.Warn("AI island speech: " + ex.Message);
            if (run == _readRun) { StopReading(); Flash("Reading aloud didn't work."); }
        }
    }

    // ───────── the island's voice (3.9: Heart HD by default) ─────────

    static bool HeartDownloading => Arctolite.UI.Voices.VoiceLibrary.Downloading(Arctolite.UI.Voices.VoiceLibrary.KokoroKey) is not null;

    static IslandVoicePlan PlanVoice(AIWindowPrefs prefs, string language) =>
        IslandVoice.Plan(CenterExtrasStore.S.Island, prefs.VoiceChosen, language, SpeechAssets.KokoroReady, SpeechAssets.KokoroSupported, HeartDownloading);

    TaskCompletionSource? _heartAsk;

    /// <summary>
    /// The one-time question on the card: read answers with Heart (HD, recommended; one download), or Joe, or Windows'
    /// voice, or not now. Returns once it's answered; a download carries on in the background (this answer is read with
    /// what's on the PC now, and Heart or Joe reads from the next one).
    /// </summary>
    Task AskHeart(string language)
    {
        if (_heartAsk is { } open) return open.Task;
        // Continues after the button's own work (a download is under way before the reading picks its voice).
        var tcs = _heartAsk = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Answer() { if (_heartAsk == tcs) _heartAsk = null; Arctolite.UI.Voices.VoiceSample.Stop(); tcs.TrySetResult(); }
        ShowCard();
        _speechPanel.Children.Clear();
        var heart = Arctolite.Core.Speech.KokoroCatalog.Find(IslandVoice.HeartKey)!;
        _speechPanel.Children.Add(Ui.Text("Read answers aloud with Heart?", 13, P.Text, FontWeights.SemiBold, wrap: true));
        var body = Ui.Text($"Heart (HD) · Recommended — a natural voice that runs on this PC. One download ({Arctolite.UI.Voices.VoiceLibrary.Size(SpeechAssets.KokoroDownloadSize)}); "
            + "until it's done, answers are read with the voice you have now.", 12, P.SubText, wrap: true);
        body.Margin = new Thickness(0, 2, 0, 6);
        _speechPanel.Children.Add(body);
        var row = new WrapPanel();
        var get = CardButton(Glyph.Download, "Heart (HD) · Recommended", () => { Answer(); StartIslandVoiceDownload(IslandVoice.HeartId); });
        get.SetAccent(true);
        get.Margin = new Thickness(0, 0, 6, 6);
        AutomationProperties.SetName(get, "Download Heart, the recommended voice");
        row.Children.Add(get);
        if (Arctolite.Core.Speech.KokoroCatalog.SampleUrl(heart) is { } sample)
        {
            var play = CardButton(Glyph.Play, "Sample", () =>
            {
                if (Arctolite.UI.Voices.VoiceSample.Playing == heart.Key) Arctolite.UI.Voices.VoiceSample.Stop();
                else Arctolite.UI.Voices.VoiceSample.Play(heart.Key, sample);
            });
            play.Margin = new Thickness(0, 0, 6, 6);
            AutomationProperties.SetName(play, "Play a sample of Heart");
            row.Children.Add(play);
        }
        var joe = CardButton(Glyph.Volume, "Joe", () => { Answer(); SetIslandVoice(Arctolite.Core.Speech.VoiceOption.PiperId(IslandVoice.JoeKey)); });
        joe.Margin = new Thickness(0, 0, 6, 6);
        row.Children.Add(joe);
        var win = CardButton(Glyph.Volume, "Windows voice", () => { Answer(); SetIslandVoice(Arctolite.Core.Speech.VoiceOption.WindowsPrefix); });
        win.Margin = new Thickness(0, 0, 6, 6);
        row.Children.Add(win);
        var later = CardButton(Glyph.Close, "Not now", () =>
        {
            CenterExtrasStore.Update(x => x.Island.HeartOffered = true);
            Arctolite.UI.Voices.VoiceLibrary.FirstUseAnswered(language); // and no "Joe?" question after this one
            _speechPanel.Visibility = Visibility.Collapsed;
            Answer();
        });
        later.Margin = new Thickness(0, 0, 6, 6);
        row.Children.Add(later);
        _speechPanel.Children.Add(row);
        _speechPanel.Visibility = Visibility.Visible;
        return tcs.Task;
    }

    /// <summary>Picks the island's voice (null: automatic, Heart) and downloads it if it isn't on this PC yet.</summary>
    void SetIslandVoice(string? id)
    {
        CenterExtrasStore.Update(x => x.Island.Voice = id);
        _speechPanel.Visibility = Visibility.Collapsed;
        var parsed = IslandVoice.Parse(id ?? IslandVoice.HeartId);
        bool missing = parsed switch
        {
            ({ } k, var key) when k == Arctolite.Core.Speech.VoiceKind.Kokoro => !SpeechAssets.KokoroReady && SpeechAssets.KokoroSupported,
            ({ } k, var key) when k == Arctolite.Core.Speech.VoiceKind.Piper => !Arctolite.UI.Voices.VoiceLibrary.IsDownloaded(key),
            _ => false,
        };
        if (missing) StartIslandVoiceDownload(id ?? IslandVoice.HeartId);
    }

    /// <summary>Downloads Heart (the HD voices) or a Piper voice in the background, with progress on the card.</summary>
    async void StartIslandVoiceDownload(string id)
    {
        if (IslandVoice.Parse(id) is not { } v) return;
        bool hd = v.Kind == Arctolite.Core.Speech.VoiceKind.Kokoro;
        string name = hd ? "Heart (HD)" : Arctolite.Core.Speech.VoiceCatalog.Find(v.Key)?.Name ?? v.Key;
        string dlKey = hd ? Arctolite.UI.Voices.VoiceLibrary.KokoroKey : v.Key;
        _speechPanel.Children.Clear();
        var line = Ui.Text($"Downloading {name}…", 13, P.Text, wrap: true);
        _speechPanel.Children.Add(line);
        var hint = Ui.Text("One time. Answers are read with the voice you have now until it's done.", 12, P.SubText, wrap: true);
        hint.Margin = new Thickness(0, 2, 0, 6);
        _speechPanel.Children.Add(hint);
        var cancel = CardButton(Glyph.Close, "Cancel download", () => Arctolite.UI.Voices.VoiceLibrary.Cancel(dlKey));
        cancel.Margin = new Thickness(0, 0, 6, 6);
        _speechPanel.Children.Add(cancel);
        ShowCard();
        _speechPanel.Visibility = Visibility.Visible;
        void Progress()
        {
            if (Arctolite.UI.Voices.VoiceLibrary.Downloading(dlKey) is { } d) line.Text = $"Downloading {name}… {d.Fraction:P0}";
        }
        Arctolite.UI.Voices.VoiceLibrary.Changed += Progress;
        try
        {
            bool ok = hd ? await Arctolite.UI.Voices.VoiceLibrary.DownloadKokoroAsync(IslandVoice.HeartKey) : await Arctolite.UI.Voices.VoiceLibrary.DownloadAsync(v.Key);
            AIVoice.Forget();
            _speechPanel.Visibility = Visibility.Collapsed;
            if (ok) Flash($"{name} is ready: it reads the next answer");
        }
        catch (Exception ex)
        {
            Log.Warn("AI island voice download: " + ex.Message);
            line.Text = "The download didn't finish: " + ex.Message;
            hint.Text = "Answers are read with the voice you have now. Pick a voice again in the island's settings to try again.";
            cancel.Visibility = Visibility.Collapsed;
        }
        finally { Arctolite.UI.Voices.VoiceLibrary.Changed -= Progress; }
    }

    /// <summary>The island's voice choices for its settings: Heart (recommended) first, then Joe and Windows' voice.</summary>
    void AddVoiceChoices(StackPanel into)
    {
        var label = Ui.Text("Voice for reading aloud", 12, P.SubText, FontWeights.SemiBold);
        label.Margin = new Thickness(4, 6, 0, 4);
        into.Children.Add(label);
        string? current = CenterExtrasStore.S.Island.Voice;
        bool aiChosen = AIApp.Prefs.VoiceChosen;
        var choices = new List<(string? Id, string Text)>();
        if (SpeechAssets.KokoroSupported) choices.Add((IslandVoice.HeartId, "Heart (HD) · Recommended" + (SpeechAssets.KokoroReady ? "" : " · download")));
        choices.Add((Arctolite.Core.Speech.VoiceOption.PiperId(IslandVoice.JoeKey), "Joe" + (Arctolite.UI.Voices.VoiceLibrary.IsDownloaded(IslandVoice.JoeKey) ? "" : " · download")));
        choices.Add((Arctolite.Core.Speech.VoiceOption.WindowsPrefix, "Windows voice"));
        choices.Add((null, aiChosen ? "Same as Arctolite AI" : SpeechAssets.KokoroSupported ? "Automatic (Heart when downloaded)" : "Automatic"));
        foreach (var (id, text) in choices)
        {
            bool on = id is null ? IslandVoice.Parse(current) is null
                : IslandVoice.Parse(current) is { } c && IslandVoice.Parse(id) is { } me && c.Kind == me.Kind && (c.Kind == Arctolite.Core.Speech.VoiceKind.Windows || c.Key == me.Key);
            var b = new GlassButton(on ? Glyph.Check : "", text, glyphSize: 14) { MinHeight = 40, HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 0, 0, 4), HorizontalContentAlignmentLeft = true };
            b.SetRest(P.Card);
            b.BorderBrush = IslandVoice.IsRecommended(id) ? P.AccentText : P.Line;
            b.SetForeground(P.Text);
            AutomationProperties.SetItemStatus(b, on ? "Selected" : "");
            var pick = id;
            b.Click += () =>
            {
                StopReading();
                SetIslandVoice(pick);
                RefreshSettings(); // show the choices again with the new tick
                if (_speechPanel.Visibility != Visibility.Visible) Flash("Voice: " + text.Split(" · ")[0]);
            };
            into.Children.Add(b);
        }
    }

    /// <summary>The card's speaker button: turns "Read answers aloud" on or off (off stops the reading at once).</summary>
    void ToggleReadAloud()
    {
        // Speaking right now: the first tap just stops this answer (the setting stays).
        if (_speaker?.IsSpeaking == true || _reading is not null && !_readEnded) { StopReading(); UpdateReadAloudButton(); Flash("Stopped reading"); return; }
        SetReadAloud(!CenterExtrasStore.S.Island.ReadAloud, announce: true);
    }

    void SetReadAloud(bool on, bool announce)
    {
        CenterExtrasStore.Update(x => x.Island.ReadAloud = on);
        if (!on) StopReading();
        UpdateReadAloudButton();
        if (announce) Flash(on ? "Answers will be read aloud" : "Answers won't be read aloud");
    }

    void UpdateReadAloudButton()
    {
        bool on = CenterExtrasStore.S.Island.ReadAloud, speaking = _speaker?.IsSpeaking == true;
        _readAloud.GlyphText = on ? Glyph.Volume : Glyph.Mute;
        string tip = speaking ? "Stop reading this answer" : on ? "Reading answers aloud (tap to turn off)" : "Not reading answers aloud (tap to turn on)";
        _readAloud.ToolTip = tip;
        AutomationProperties.SetName(_readAloud, speaking ? "Stop reading" : "Read answers aloud");
        AutomationProperties.SetItemStatus(_readAloud, on ? "On" : "Off");
        _readAloud.SetAccent(speaking);
        if (!speaking) { _readAloud.SetRest(P.Card); _readAloud.SetForeground(P.Text); }
    }

    // ───────── settings ─────────

    void ToggleSettings()
    {
        if (_settings.Visibility == Visibility.Visible) { ShowSettingsPane(false); return; }
        _settings.Children.Clear();
        var s = CenterExtrasStore.S.Island;
        _settings.Children.Add(Option("Stay open when I use another app", s.StayOpen, v => CenterExtrasStore.Update(x => x.Island.StayOpen = v)));
        _settings.Children.Add(Option("Search the web (slower; off: answers come from this PC)", s.WebSearch, v => SetWebSearch(v, announce: false)));
        _settings.Children.Add(Option("Start listening when it opens", s.ListenOnOpen, v => { CenterExtrasStore.Update(x => x.Island.ListenOnOpen = v); UpdateAutoListen(); }));
        AddSpeechChoices(_settings);
        _settings.Children.Add(Option("Read answers aloud", s.ReadAloud, v => SetReadAloud(v, announce: false)));
        AddVoiceChoices(_settings);
        _settings.Children.Add(Option("Open with Ctrl+Alt+I", s.HotkeyEnabled, v => CenterExtrasStore.Update(x => x.Island.HotkeyEnabled = v)));
        if (HotkeyError is not null) { var e = Ui.Text(HotkeyError, 11, P.SubText, wrap: true); e.Margin = new Thickness(4, 2, 0, 0); _settings.Children.Add(e); }
        ShowSettingsPane(true);
        _card.Visibility = Visibility.Visible;
    }

    /// <summary>The settings take the chat's place on the card while they're open (both scroll; the bottom row stays).</summary>
    void ShowSettingsPane(bool on)
    {
        _settings.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        _settingsScroll.Visibility = _settings.Visibility;
        _scroll.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        if (on) _settingsScroll.ScrollToTop();
        else _scroll.ScrollToEnd();
    }

    /// <summary>Builds the open settings again (a new tick) where they were scrolled to.</summary>
    void RefreshSettings()
    {
        double y = _settingsScroll.VerticalOffset;
        ShowSettingsPane(false);
        ToggleSettings();
        Dispatcher.BeginInvoke(() => _settingsScroll.ScrollToVerticalOffset(y), DispatcherPriority.Loaded);
    }

    // ───────── web search (the globe) ─────────

    void ToggleWeb() => SetWebSearch(!CenterExtrasStore.S.Island.WebSearch, announce: true);

    /// <summary>Questions from now on may (or may not) search the web and use online tools; the one being answered carries on.</summary>
    void SetWebSearch(bool on, bool announce)
    {
        CenterExtrasStore.Update(x => x.Island.WebSearch = on);
        UpdateWebButton();
        if (!announce) return;
        if (_settings.Visibility == Visibility.Visible) RefreshSettings(); // its "Search the web" tick follows
        ShowCard();
        Flash(IslandLogic.WebSearchFlash(on));
    }

    void UpdateWebButton()
    {
        bool on = CenterExtrasStore.S.Island.WebSearch;
        _web.ToolTip = IslandLogic.WebSearchText(on);
        AutomationProperties.SetName(_web, "Search the web");
        AutomationProperties.SetItemStatus(_web, on ? "On" : "Off");
        _web.SetAccent(on);
        if (!on) { _web.SetRest(P.Card); _web.SetForeground(P.Text); }
        _webBadge.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    /// The shared speech recognition choice (every app's dictation follows it): Accurate, Fast and Windows as the PC
    /// offers them. Picking one also clears the island's own "use Windows speech" fallback.
    /// </summary>
    void AddSpeechChoices(StackPanel into)
    {
        var label = Ui.Text("Speech recognition", 12, P.SubText, FontWeights.SemiBold);
        label.Margin = new Thickness(4, 6, 0, 4);
        into.Children.Add(label);
        var island = CenterExtrasStore.S.Island;
        var now = island.UseWindowsSpeech ? Arctolite.Core.Speech.SpeechEngine.Windows : SpeechRecognition.Effective;
        foreach (var (engine, name) in SpeechRecognition.Choices)
        {
            bool on = engine == now;
            string text = engine switch
            {
                Arctolite.Core.Speech.SpeechEngine.Accurate => $"Accurate · {SpeechRecognition.Model.Name}" + (SpeechRecognition.Ready(engine) ? "" : " · download"),
                Arctolite.Core.Speech.SpeechEngine.Fast => "Fast · Vosk" + (SpeechRecognition.Ready(engine) ? "" : " · download"),
                _ => "Windows speech recognition",
            };
            var b = new GlassButton(on ? Glyph.Check : "", text, glyphSize: 14) { MinHeight = 40, HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 0, 0, 4), HorizontalContentAlignmentLeft = true };
            b.SetRest(P.Card);
            b.BorderBrush = engine == Arctolite.Core.Speech.SpeechEngine.Accurate ? P.AccentText : P.Line;
            b.SetForeground(P.Text);
            AutomationProperties.SetItemStatus(b, on ? "Selected" : "");
            var pick = engine;
            b.Click += () =>
            {
                SpeechRecognition.Set(pick);
                CenterExtrasStore.Update(x => x.Island.UseWindowsSpeech = false);
                RefreshSettings(); // the choices again, with the new tick
                Flash("Speech recognition: " + name);
            };
            into.Children.Add(b);
        }
    }

    /// <summary>A check row drawn in the island's own colours (it's black in every look).</summary>
    GlassButton Option(string text, bool on, Action<bool> set)
    {
        var b = new GlassButton(on ? Glyph.Check : "", text, glyphSize: 14) { MinHeight = 40, HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 0, 0, 4), HorizontalContentAlignmentLeft = true };
        b.SetRest(P.Card);
        b.BorderBrush = P.Line;
        b.SetForeground(P.Text);
        AutomationProperties.SetItemStatus(b, on ? "On" : "Off");
        b.Click += () =>
        {
            on = !on;
            b.GlyphText = on ? Glyph.Check : "";
            AutomationProperties.SetItemStatus(b, on ? "On" : "Off");
            set(on);
        };
        return b;
    }
}
