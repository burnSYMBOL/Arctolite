using System.Globalization;
using Arctolite.Core.Apps.Player;
using Arctolite.Core.Settings;
using Arctolite.Services;
using Arctolite.UI.Apps;
using LibVLCSharp.Shared;
using MediaPlayer = LibVLCSharp.Shared.MediaPlayer;
using VlcMedia = LibVLCSharp.Shared.Media;

namespace Arctolite.UI.Player;

/// <summary>
/// Arctolite Player: a simple player for every video and music format VLC plays. Play/pause and skip buttons, a seek bar
/// that shows a picture of where you're dragging, repeat (one video or a whole folder), subtitles, picture in picture,
/// volume, speed, aspect ratio and pinch-to-zoom to fill the screen.
/// The video isn't drawn by this window: macOS shows it in a layer underneath (VideoScreen), and the window is
/// see-through there, so the controls never have to be drawn again for a frame.
/// The other parts of this class (PlayerWindow.*.cs): resume and cards, chapters and skip intro, subtitles, sound,
/// playlist and Up next, picture adjustments, video tools, home and library, casting.
/// </summary>
public sealed partial class PlayerWindow : AppWindow
{
    readonly PlayerSettings _s;
    readonly Grid _root = new() { Background = Brushes.Transparent };
    readonly Canvas _host = new() { ClipToBounds = true, Background = Brushes.Transparent };
    readonly Image _video = new() { Stretch = Stretch.Fill, IsHitTestVisible = false, IsVisible = false }; // only off-screen: the checks' picture of the video
    readonly Image _poster = new() { Stretch = Stretch.Uniform, IsVisible = false, IsHitTestVisible = false };
    readonly Grid _overlay = new();
    readonly Border _top, _bottom, _pipBar;
    readonly GlassButton _bigPlay, _play, _loop, _speed, _aspect, _mute, _full, _pip, _cc, _audio, _prev, _next, _chaptersBtn, _playlistBtn, _moreBtn, _homeBtn;
    readonly SeekBar _seek = new();
    readonly TextBlock _cur, _total, _title, _sub, _status, _flash;
    readonly GlassSlider _volume;
    readonly Border _preview;
    readonly Image _previewImg = new() { Stretch = Stretch.UniformToFill };
    readonly TextBlock _previewTime;
    readonly DispatcherTimer _poll = new() { Interval = TimeSpan.FromMilliseconds(250) };
    readonly DispatcherTimer _hide = new() { Interval = TimeSpan.FromSeconds(5) };
    long _lastMouseMoveAt;
    GlassButton _back = null!, _fwd = null!;
    bool _muted;
    Point _lastMouse = new(double.NaN, double.NaN);
    DateTime _quietUntil;          // automatic moves (repeat, next in folder) don't bring the controls back
    long _resumeAt;
    DateTime _lastPositionSave;
    readonly DispatcherTimer _previewTimer = new() { Interval = TimeSpan.FromMilliseconds(90) };
    readonly DispatcherTimer _saveSoon = new() { Interval = TimeSpan.FromSeconds(1) };

    // Every call into VLC goes through one queue, in order (tapping Next twice can't play the wrong file or a freed one).
    Task _queue = Task.CompletedTask;
    readonly object _queueGate = new();
    void Vlc(Action a) { lock (_queueGate) _queue = _queue.ContinueWith(_ => { try { a(); } catch (Exception ex) { Log.Warn("Player: " + ex.Message); } }, TaskScheduler.Default); }
    static readonly List<Task> Cleanups = new();
    /// <summary>The standalone app waits for VLC to stop before the process ends.</summary>
    public static void WaitForCleanup(TimeSpan max) { Task[] all; lock (Cleanups) all = Cleanups.ToArray(); try { Task.WaitAll(all, max); } catch { } }
    readonly List<string> _pendingSubs = new();
    int _errorsInARow;

    LibVLC? _vlc;
    MediaPlayer? _mp, _pv;
    VideoScreen? _screen, _pvScreen;
    bool _onScreen;               // the video has its own layer under the window (false in the off-screen checks)
    VlcMedia? _media, _pvMedia;
    readonly List<string> _list = new();
    int _index;
    bool _isAudio, _pvReady, _controlsShown = true;
    double _zoom = 1;
    double? _previewWanted;
    long _previewFrameAt;
    DateTime _previewAskedAt;
    string _mode = "window"; // window | full | pip
    (PixelPoint At, double W, double H)? _restore;
    bool _pipFromFull;
    PlayerAspect _aspectMode;

    string? _currentKey;          // the file the playing position belongs to (set once it's really playing)
    long _savedAt = -1;
    long _reopenAt;               // reopening for a repeat change: back to this spot, no message
    bool _pauseOnPlay;
    readonly List<string> _runtimeSubs = new();
    string? _loadedPath;

    public PlayerWindow(PlayerSettings s) : base(PlayerApp.Info, Looks.FromNumber(s.Look), 1180, 740)
    {
        _s = s;
        _aspectMode = s.Aspect;
        // The video lies in its own layer under this window: see-through, whatever colour the look gives the window.
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Background = Brushes.Transparent;
        PropertyChanged += (_, e) =>
        {
            if (e.Property == BackgroundProperty && !ReferenceEquals(Background, Brushes.Transparent)) Background = Brushes.Transparent;
            else if (e.Property == WindowStateProperty) OnWindowState();
        };
        MinWidth = 560; MinHeight = 360;
        TopBar.IsVisible = false; // the player has its own bar over the video
        Body.Children.Add(_root);
        Toasts.Margin = new Thickness(0, 0, 0, 210); // clear of the bar and the cards above it

        // ── picture ──
        RenderOptions2.HighQuality(_video);
        _host.Children.Add(_video); foreach (var m in _masks) _host.Children.Add(m);
        _root.Children.Add(_host);
        _poster.Margin = new Thickness(60, 70, 60, 170);
        _root.Children.Add(_poster);
        // A song without a cover.
        _noArt = new Border { Width = 220, Height = 220, CornerRadius = new CornerRadius(26), Background = new SolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x20)), Child = Ui.Icon("\uE8D6", 84, new SolidColorBrush(Color.FromArgb(0x80, 0xFF, 0xFF, 0xFF))), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 80), IsVisible = false, IsHitTestVisible = false };
        _root.Children.Add(_noArt);
        _host.SizeChanged += (_, _) => LayoutVideo();

        // ── top bar: title, Home, Open and settings ──
        _title = Ui.Text("Arctolite Player", 16, Brushes.White, FontWeights.SemiBold);
        _sub = Ui.Text("", 12, new SolidColorBrush(Color.FromArgb(0xC0, 0xFF, 0xFF, 0xFF)));
        _sub.IsVisible = false;
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(_title);
        titles.Children.Add(_sub);
        var topRow = new DockPanel { Background = Brushes.Transparent };
        EnableDrag(topRow);
        var gear = Btn(Glyph.Settings, "Player settings (⌘,)", () => _ = ShowSettings());
        _homeBtn = Btn(Glyph.Home, "Home: Continue watching and library", ToggleHome);
        var open = Btn("\uE8E5", "Open a video or song (⌘O)", OpenDialog);
        TopButtons = [gear, _homeBtn, open];
        foreach (var b in TopButtons) { b.Margin = new Thickness(8, 0, 0, 0); DockPanel.SetDock(b, Dock.Right); topRow.Children.Add(b); }
        topRow.Children.Add(titles);
        _top = new Border
        {
            Child = topRow, Padding = new Thickness(WindowControlsInset, 8, 14, 26), VerticalAlignment = VerticalAlignment.Top,
            Background = _shade = new LinearGradientBrush { StartPoint = RelativePoint.TopLeft, EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative), GradientStops = { new GradientStop(Color.FromArgb(0xA0, 0, 0, 0), 0), new GradientStop(Color.FromArgb(0, 0, 0, 0), 1) } },
        };
        _overlay.Children.Add(_top);

        // ── big button in the middle: only "Play again" at the end (a paused video stays clear; the bar has Play) ──
        _bigPlay = Btn("\uE768", "Play", TogglePlay, 96);
        _bigPlay.HorizontalAlignment = HorizontalAlignment.Center;
        _bigPlay.VerticalAlignment = VerticalAlignment.Center;
        _bigPlay.IsVisible = false;
        _overlay.Children.Add(_bigPlay);
        // A brief play / pause cue when it toggles: fades away by itself and never takes a click.
        _toggleCueGlyph = Ui.Icon("\uE769", 34, Brushes.White);
        _toggleCue = new Border
        {
            Width = 84, Height = 84, CornerRadius = new CornerRadius(42), Child = _toggleCueGlyph,
            Background = new SolidColorBrush(Color.FromArgb(0x70, 0, 0, 0)),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false, Opacity = 0, IsVisible = false,
        };
        _overlay.Children.Add(_toggleCue);

        // ── bottom bar: seek, time, buttons ──
        _cur = Ui.Text("0:00", 13, Brushes.White, FontWeights.SemiBold);
        _total = Ui.Text("0:00", 13, Brushes.White, FontWeights.SemiBold);
        _cur.Width = _total.Width = 60;
        _total.TextAlignment = TextAlignment.Right;
        var seekRow = new DockPanel();
        DockPanel.SetDock(_cur, Dock.Left);
        DockPanel.SetDock(_total, Dock.Right);
        seekRow.Children.Add(_cur);
        seekRow.Children.Add(_total);
        _seek.Margin = new Thickness(6, 0, 6, 0);
        seekRow.Children.Add(_seek);

        _prev = Btn("\uE892", "Previous", () => Step(-1));
        var back = _back = TextBtn("‹ 10", "Back 10 seconds", () => SkipBy(-_s.SkipSeconds));
        _play = Btn("\uE768", "Play", TogglePlay, 52);
        var fwd = _fwd = TextBtn("10 ›", "Forward 10 seconds", () => SkipBy(_s.SkipSeconds));
        _next = Btn("\uE893", "Next", () => Step(1));
        var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var b in new Control[] { _prev, back, _play, fwd, _next }) { b.Margin = new Thickness(0, 0, 7, 0); b.VerticalAlignment = VerticalAlignment.Center; left.Children.Add(b); }

        _loop = TextBtn("Off", "Repeat", CycleLoop, glyph: "\uE8ED");
        _speed = TextBtn("1×", "Speed", ShowSpeedMenu);
        _cc = Btn("\uE7F0", "Subtitles", ShowSubtitleMenu);
        _audio = Btn("sf:waveform", "Audio track", ShowAudioMenu);
        _aspect = TextBtn("Fit", "Picture size", ShowAspectMenu, glyph: "sf:aspectratio");
        _pip = Btn("sf:pip.enter", "Picture in picture, or a small music window (I)", TogglePip);
        _mute = Btn(Glyph.Volume, "Mute", ToggleMute);
        _volume = new GlassSlider(0, 125, s.Volume, 1) { Width = 104, MinWidth = 80, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(_volume, "Volume");
        _volume.ValueChanged += v => { _muted = false; if (_mp is not null) _mp.Volume = (int)v; _s.Volume = (int)v; _saveSoon.Stop(); _saveSoon.Start(); UpdateMuteGlyph(); };
        _full = Btn("\uE740", "Full screen (F)", ToggleFullScreen);
        _chaptersBtn = Btn("sf:list.bullet.rectangle", "Chapters", ShowChaptersMenu);
        _chaptersBtn.IsVisible = false; // only for videos that have chapters
        _playlistBtn = Btn("\uE8FD", "Playlist and Up next", () => _ = ShowPlaylist());
        _moreBtn = Btn(Glyph.More, "More: delays, equalizer, picture, intro", ShowMoreMenu);
        BuildTools();
        BuildCast();
        var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        foreach (var b in new Control[] { _chaptersBtn, _playlistBtn, _loop, _speed, _cc, _audio, _aspect, _toolsBtn, _castBtn, _moreBtn, _pip, _mute, _volume, _full }) { b.Margin = new Thickness(0, 4, b == _full ? 0 : b == _mute ? 0 : 6, 4); right.Children.Add(b); }

        var buttons = new DockPanel { Margin = new Thickness(0, 2, 0, 0) };
        DockPanel.SetDock(left, Dock.Left);
        buttons.Children.Add(left);
        buttons.Children.Add(right);
        var barStack = new StackPanel();
        barStack.Children.Add(seekRow);
        barStack.Children.Add(buttons);
        _bottom = new Border
        {
            Child = barStack, Padding = new Thickness(16, 6, 16, 9), Margin = new Thickness(16, 0, 16, 16), VerticalAlignment = VerticalAlignment.Bottom,
            CornerRadius = new CornerRadius(24), Background = new SolidColorBrush(Color.FromArgb(0xB8, 0x16, 0x18, 0x1E)), BorderBrush = Rim, BorderThickness = new Thickness(1),
            MaxWidth = 1300,
        };
        _overlay.Children.Add(_bottom);
        SizeChanged += (_, e) => FitBar(e.NewSize.Width);
        _bottom.SizeChanged += (_, _) => LayoutVideo();

        // ── seek preview: a picture of the moment you're dragging to ──
        _previewTime = Ui.Text("", 14, Brushes.White, FontWeights.SemiBold);
        _previewTime.HorizontalAlignment = HorizontalAlignment.Center;
        _previewTime.Margin = new Thickness(0, 5, 0, 0);
        _previewFrame = new Border { Width = 256, Height = 144, CornerRadius = new CornerRadius(10), ClipToBounds = true, Background = Brushes.Black, Child = _previewImg };
        var pvStack = new StackPanel();
        pvStack.Children.Add(_previewFrame);
        pvStack.Children.Add(_previewTime);
        _preview = new Border
        {
            Child = pvStack, Padding = new Thickness(5), CornerRadius = new CornerRadius(14), Background = new SolidColorBrush(Color.FromArgb(0xE0, 0x10, 0x12, 0x16)),
            BorderBrush = Rim, BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom,
            IsVisible = false, IsHitTestVisible = false,
        };
        _overlay.Children.Add(_preview);

        // ── picture in picture's own small controls ──
        var pipRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        _pipPlay = Btn("\uE768", "Play or pause", TogglePlay);
        var pipBack = Btn("sf:pip.exit", "Back to full size", TogglePip);
        var pipClose = Btn(Glyph.Close, "Close", Close);
        var pipRew = Btn("\uED3C", "Back 10 seconds", () => SkipBy(-10));
        var pipFwd = Btn("\uED3D", "Forward 10 seconds", () => SkipBy(10));
        foreach (var b in new[] { pipBack, pipRew, _pipPlay, pipFwd, pipClose }) { b.Margin = new Thickness(4); b.SetForeground(Brushes.White); b.SetRest(new SolidColorBrush(Color.FromArgb(0xB0, 0x16, 0x18, 0x1E))); pipRow.Children.Add(b); }
        _pipBar = new Border { Child = pipRow, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 8), IsVisible = false };
        _overlay.Children.Add(_pipBar);

        _status = Ui.Text("", 16, Brushes.White, FontWeights.SemiBold, wrap: true);
        _status.HorizontalAlignment = HorizontalAlignment.Center;
        _status.TextAlignment = TextAlignment.Center;
        _status.Margin = new Thickness(40, 0, 40, 120);
        _status.IsHitTestVisible = false;
        _flash = Ui.Text("", 24, Brushes.White, FontWeights.SemiBold);
        _flash.HorizontalAlignment = HorizontalAlignment.Center;
        _flashCard = new Border { Child = _flash, Background = new SolidColorBrush(Color.FromArgb(0x80, 0, 0, 0)), CornerRadius = new CornerRadius(14), Padding = new Thickness(18, 8), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(40, 0, 40, 0), Opacity = 0, IsVisible = false, IsHitTestVisible = false };
        BuildSecond(); _root.Children.Add(_secondBox);
        BuildHome();
        _root.Children.Add(_home);
        _root.Children.Add(_overlay);
        _root.Children.Add(_status);
        _root.Children.Add(_flashCard);
        BuildFloatingCards();
        _root.Children.Add(_castCard);
        BuildSmall(); BuildText(); _root.Children.Add(_words); _root.Children.Add(_wordBar);

        // ── input ──
        _seek.DragStarted += ShowControls;
        _seek.Previewing += ShowPreview;
        _seek.Seeked += SeekTo;
        _host.PointerPressed += OnVideoPressed;
        _host.PointerMoved += OnVideoMoved;
        _host.PointerReleased += OnVideoReleased;
        _host.PointerWheelChanged += OnVideoWheel;
        _host.AddHandler(PointerTouchPadGestureRotateEvent, (_, e) => { e.Handled = true; Turn(e.Delta.X); });
        _host.AddHandler(PointerTouchPadGestureMagnifyEvent, (_, e) => { e.Handled = true; Pinch(1 + e.Delta.X); });
        // Only a real move of the mouse shows the controls (a "move" is also reported when things change under a resting pointer).
        AddHandler(PointerMovedEvent, (_, e) =>
        {
            var p = e.GetPosition(this);
            if (!double.IsNaN(_lastMouse.X) && Distance(p, _lastMouse) < 3) return;
            _lastMouse = p;
            _lastMouseMoveAt = Environment.TickCount64;
            ShowControls();
        }, RoutingStrategies.Tunnel | RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, (_, e) => e.DragEffects = e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None);
        AddHandler(DragDrop.DropEvent, OnDrop);
        _poll.Tick += (_, _) => Poll();
        _hide.Tick += (_, _) => { _hide.Stop(); HideControls(); };
        _pvWait.Tick += (_, _) => PausePreview();
        _previewTimer.Tick += (_, _) => PreviewTick();
        _saveSoon.Tick += (_, _) => { _saveSoon.Stop(); _save(); };
        _paint.Tick += (_, _) => PaintOffScreen();
        Opened += async (_, _) => { ApplyFrameRate(); if (Environment.GetEnvironmentVariable("ARCTOLITE_ONTOP") is not null) Float(true); await Start(); }; // (on top: for live tests, macOS doesn't draw covered windows)
        Closed += (_, _) => Shutdown();
        LookChanged += ApplyLook;
        ApplyLook();
        UpdateLoopButton();
        UpdateAspectButton();
        ApplyPlayerSettings();
        UpdateMuteGlyph();
        ShowControls();
    }

    /// <summary>A hairline around the bars and cards.</summary>
    static readonly SolidColorBrush Rim = new(Color.FromArgb(0x2A, 0xFF, 0xFF, 0xFF));
    readonly Border _previewFrame, _flashCard, _noArt;
    readonly GlassButton[] TopButtons;
    readonly IBrush _shade;
    static void _save() => PlayerApp.Save();
    static void _saveQuietly() => PlayerApp.Save();
    static double Distance(Point a, Point b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    /// <summary>A narrow window keeps the buttons used most; the others are in the More menu.</summary>
    void FitBar(double w)
    {
        _tight = w < 1120; _tighter = w < 760;
        foreach (var b in new Control[] { _playlistBtn, _aspect, _audio, _castBtn }) b.IsVisible = !_tight;
        foreach (var b in new Control[] { _toolsBtn, _speed, _prev, _next }) b.IsVisible = !_tighter;
        _volume.IsVisible = w > 640;
        _chaptersBtn.IsVisible = _chapters.Length >= 2 && !_tight;
    }
    bool _tight, _tighter;

    SolidColorBrush? CustomAccent => string.IsNullOrEmpty(_s.AccentColor) ? null : new SolidColorBrush(Skin.Parse(_s.AccentColor, Skin.Accent));

    /// <summary>Colours, skip length and auto-hide from the player's settings.</summary>
    void ApplyPlayerSettings()
    {
        var accent = CustomAccent;
        _seek.SetFill(accent ?? Skin.AccentBrush);
        _volume.SetFill(accent ?? Skin.AccentBrush);
        _volume.GlowWithCustomFill = true; // the bars glow (the Player's own colour exempts only its buttons)
        // Play/pause and repeat are plain glass; the colour stays on the seek bar and volume.
        UpdateLoopButton();
        _back.Text = "‹ " + _s.SkipSeconds;
        _fwd.Text = _s.SkipSeconds + " ›";
        AutomationProperties.SetName(_back, $"Back {_s.SkipSeconds} seconds");
        AutomationProperties.SetName(_fwd, $"Forward {_s.SkipSeconds} seconds");
        _hide.Interval = TimeSpan.FromSeconds(Math.Max(1, _s.HideAfterSeconds));
    }

    GlassButton _pipPlay;

    // ───────── look ─────────

    /// <summary>
    /// The look of the controls, menus and panels. The video itself always sits on black; the control bar is a dark
    /// (or light) shade over the picture, menus are solid.
    /// </summary>
    void ApplyLook()
    {
        var bar = P.Look switch
        {
            AppLook.Light => new SolidColorBrush(Color.FromArgb(0xE8, 0xF7, 0xF7, 0xFA)),
            AppLook.Oled => new SolidColorBrush(Color.FromArgb(0xE8, 0, 0, 0)),
            _ => new SolidColorBrush(Color.FromArgb(0xD8, 0x16, 0x18, 0x1E)),
        };
        _bottom.Background = bar;
        foreach (var card in new[] { _resumePill, _upNextCard, _castCard }) { card.Background = bar; Recolor(card); }
        foreach (var b in new[] { _skipIntroBtn, _abPill }) { b.SetRest(bar); b.SetForeground(P.Text); }
        _preview.Background = P.Card;
        _previewTime.Foreground = P.Text;
        _seek.Light = P.IsLight;
        Recolor(_bottom);
        if (HomeShown) ApplyHomeLook();
    }

    /// <summary>Buttons and labels on a bar in the look's text colour (accent buttons keep theirs).</summary>
    void Recolor(Control root)
    {
        foreach (var child in Avalonia.LogicalTree.LogicalExtensions.GetLogicalChildren(root).OfType<Control>())
        {
            if (child is GlassButton b) { if (!b.IsAccent) b.SetForeground(P.Text); continue; }
            if (child is TextBlock t) t.Foreground = ReferenceEquals(t, _cur) || ReferenceEquals(t, _total) || ReferenceEquals(t, _upNextWhen) || ReferenceEquals(t, _castTime) ? P.SubText : P.Text;
            Recolor(child);
        }
    }

    /// <summary>The look chosen for the player (kept with its settings, by number, as on Windows).</summary>
    void ChooseLook(AppLook look) { _s.Look = (int)look; _saveQuietly(); }

    static GlassButton Btn(string glyph, string name, Action act, double size = 38, bool accent = false)
    {
        var b = new GlassButton(glyph, null, circle: true, glyphSize: size * 0.4, accent: accent) { Width = size, Height = size, MinWidth = size, MinHeight = size };
        AutomationProperties.SetName(b, name);
        b.ToolTip = name; b.Focusable = false;
        b.Click += act;
        return b;
    }

    static GlassButton TextBtn(string text, string name, Action act, string? glyph = null)
    {
        var b = new GlassButton(glyph, text.Length == 0 ? null : text, glyphSize: 14) { MinHeight = 38, MinWidth = 38, Padding = new Thickness(11, 0) };
        AutomationProperties.SetName(b, name);
        b.ToolTip = name; b.Focusable = false;
        b.Click += act;
        return b;
    }

    // ───────── start, open, play ─────────

    async Task Start()
    {
        try
        {
            // The video's own layer first, so that nothing flashes when the first frame comes.
            PlayerEngine.Ready();
            _screen = new VideoScreen(view: true);
            _onScreen = !MacApp.Headless && _screen.Attach(this);
            if (!_onScreen) { _screen.Dispose(); _screen = new VideoScreen(view: false); _host.Background = Brushes.Black; _paint.Start(); if (!MacApp.Headless) Log.Warn("The video's own layer couldn't be used: drawing it in the window"); }
            _screen.Started += OnFirstFrame;
            LayoutVideo();
            // The subtitle look is an engine option: a window with a look of its own gets its own engine.
            var args = EngineArgs();
            if (args.Count > 0)
            {
                try { _vlc = await PlayerEngine.CreateAsync(args); _ownVlc = true; _engineArgs = args; }
                catch (Exception ex) { Log.Warn("Player engine with subtitle look: " + ex.Message); } // carry on with the standard look
            }
            _vlc ??= await PlayerEngine.GetAsync();
        }
        catch (Exception ex)
        {
            Log.Error("Arctolite Player engine", ex);
            _status.Text = "The player couldn't start: " + ex.Message;
            return;
        }
        if (_closed) { if (_ownVlc) PlayerEngine.Dispose(_vlc); _vlc = null; return; }
        CreatePlayers();
        if (_s.StartFullScreen && !MacApp.Headless) WindowState = WindowState.FullScreen;
        if (_waiting is { } files) { _waiting = null; Open(files); }
        else ShowHome();
    }

    List<string>? _waiting;

    /// <summary>Files from Finder or the Dock play at once, where they were left. (macOS may hand them over before the engine is up.)</summary>
    public void OpenFromOutside(IReadOnlyList<string> files)
    {
        var all = files.SelectMany(f => !Links.Is(f) && Directory.Exists(f) ? InFolder(f) : [f]).ToList();
        if (all.Count == 0) return;
        if (_mp is null) { (_waiting ??= []).AddRange(all); return; }
        if (_mode == "pip") TogglePip();
        Open(all);
    }

    /// <summary>The media files in a folder, in Finder's order.</summary>
    static List<string> InFolder(string folder)
    {
        try { return Directory.EnumerateFiles(folder).Where(PlayerEngine.IsMedia).Where(f => !Path.GetFileName(f).StartsWith('.')).OrderBy(f => f, NaturalOrder).ToList(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Info("Folder: " + e.Message); return []; }
    }

    public void Open(IReadOnlyList<string> files)
    {
        var real = ExpandPlaylists(files.SelectMany(f => Directory.Exists(f) ? InFolder(f) : [f])).Where(Links.There).ToList();
        var subs = real.Where(PlayerEngine.IsSubtitle).ToList();
        // Anything else is worth a try: VLC looks at what's in a file, not at its name.
        var media = real.Where(f => !PlayerEngine.IsSubtitle(f)).ToList();
        if (media.Count == 0)
        {
            foreach (var s in subs) AddSubtitle(s);
            if (subs.Count == 0 && files.Count > 0) Toast(files.Count == 1 ? "There's nothing to play in “" + Path.GetFileName(files[0].TrimEnd('/')) + "”" : "There's nothing to play there");
            return;
        }
        _pendingSubs.Clear();
        _pendingSubs.AddRange(subs); // dropped or opened together with the video: attach them to it
        // A file you open always plays (and picks up where you stopped). Nothing from before may pause it: a reopen's
        // "start paused", or the double-click's own second click landing on the video.
        _openedAt = Environment.TickCount64;
        _clickTimer?.Stop();
        _pauseOnPlay = false; _pauseSoon?.Stop();
        _reopenAt = 0;
        _list.Clear();
        _index = 0;
        _errorsInARow = 0;
        _list.AddRange(media);
        Load();
        if (media.Count == 1 && !Links.Is(media[0])) _ = AddFolder(media[0]);
    }

    /// <summary>
    /// One file: its folder becomes the playlist (for next / previous and "repeat folder"). Read in the background, once
    /// the file is on its way: macOS may first ask whether the app may look into Downloads, and the film shouldn't wait for that.
    /// </summary>
    async Task AddFolder(string first)
    {
        var all = await Task.Run(() => InFolder(Path.GetDirectoryName(first)!));
        if (_closed || _list.Count != 1 || !SameFile(_list[0], first)) return;
        int at = all.FindIndex(f => SameFile(f, first));
        if (at < 0) return; // (a file with an unusual name stays on its own)
        _list.Clear(); _list.AddRange(all); _index = at;
        UpdateListText();
        _prev.Opacity = _list.Count > 1 ? 1 : 0.45;
    }
    static bool SameFile(string a, string b) => string.Equals(a.Normalize(), b.Normalize(), StringComparison.OrdinalIgnoreCase); // (ü can be written two ways)

    /// <summary>
    /// Makes the main player for the current engine, with its picture and events. Every event checks it still
    /// belongs to the current player (the engine can be rebuilt while the window is open), and VLC raises events on
    /// its own threads, so all of them hop to the UI thread first.
    /// </summary>
    void CreatePlayers()
    {
        if (_vlc is null) return;
        var mp = new MediaPlayer(_vlc) { Volume = _s.Volume };
        _mp = mp;
        if (_screen is { } screen) mp.NsObject = screen.Handle;
        void On(Action a) => Dispatcher.BeginInvoke(() => { if (ReferenceEquals(mp, _mp)) a(); });
        mp.Playing += (_, _) => On(() => { UpdatePlayState(); ReadAspect(); ApplyAudio(); ApplyOutput(); OnPlayingExtras(); });
        mp.Paused += (_, _) => On(UpdatePlayState);
        mp.Stopped += (_, _) => On(UpdatePlayState);
        mp.EndReached += (_, _) => On(OnEnded);
        mp.EncounteredError += (_, _) => On(OnError);
        mp.Vout += (_, e) => { if (e.Count > 0) On(() => { ReadAspect(); ApplyVideoAdjust(); }); }; // the picture filters belong to the video output
        mp.LengthChanged += (_, _) => On(() => { ReadChapters(); UpdateAB(); });
        ApplyEqualizer();
        ApplyDeinterlaceLive();
        EnsurePreview();
    }

    /// <summary>A second, silent player makes the seek-bar preview pictures (only while that setting is on).</summary>
    void EnsurePreview()
    {
        if (_vlc is null) return;
        if (!_s.SeekPreview)
        {
            var pv = _pv; var screen = _pvScreen; var m = _pvMedia;
            _pv = null; _pvScreen = null; _pvMedia = null; _pvReady = false;
            if (pv is not null) Vlc(() => { pv.Stop(); pv.Dispose(); m?.Dispose(); screen?.Dispose(); });
            return;
        }
        if (_pv is not null) return;
        // Silent through ":no-audio" on its media.
        _pv = new MediaPlayer(_vlc);
        _pvScreen = new VideoScreen(view: false);
        _pv.NsObject = _pvScreen.Handle;
        _pv.EndReached += (_, _) => Dispatcher.BeginInvoke(() => { var m = _pvMedia; if (m is null) return; _pvReady = false; Vlc(() => { _pv?.Stop(); _pv?.Play(m); }); });
        _pv.Playing += (_, _) => Dispatcher.BeginInvoke(() => { if (_pv is not null && !_pvReady && !_pvWait.IsEnabled) { _pvFrom = _pvScreen?.Facts.Frames ?? 0; _pvSince = Environment.TickCount64; _pvWait.Start(); } });
    }

    readonly DispatcherTimer _pvWait = new() { Interval = TimeSpan.FromMilliseconds(50) };
    long _pvFrom, _pvSince;

    /// <summary>
    /// The preview player stops at its first frame and waits there. Not sooner: paused before it has shown anything, VLC
    /// never shows anything until it plays again. Without a picture in it (a song in an .mp4) it's stopped.
    /// </summary>
    void PausePreview()
    {
        if (_pv is null || _pvScreen is null || _pvReady) { _pvWait.Stop(); return; }
        if (_pvScreen.Facts.Frames > _pvFrom) { _pvWait.Stop(); _pvReady = true; Vlc(() => _pv?.SetPause(true)); }
        else if (Environment.TickCount64 - _pvSince > 6000) { _pvWait.Stop(); Vlc(() => _pv?.Stop()); }
    }

    void Load(bool show = true)
    {
        if (_vlc is null || _mp is null || _list.Count == 0) return;
        RememberPosition(); // switching files: keep the spot in the one we're leaving
        _index = (_index % _list.Count + _list.Count) % _list.Count;
        var path = _list[_index];
        bool link = Links.Is(path); if (link && !LinkReady(path, show)) return; if (!link) { _finding?.Cancel(); _stream = null; _streamFor = ""; }
        _isAudio = link ? _stream!.AudioOnly : PlayerEngine.IsAudio(path); ForgetSteps(); CloseText(); _stationSays = "";
        HideHome(resume: false);
        Toasts.Hide();
        DetectEpisode(path);
        if (!SameFile(path, _loadedPath ?? "")) { _screen?.Clear(); _video.Source = null; } // no leftover picture from the last video
        var old = _media;
        _media = link ? LinkMedia(_stream!) : new VlcMedia(_vlc, path, FromType.FromPath);
        if (_s.Loop == PlayerLoop.One && !_episodeMode) _media.AddOption(":input-repeat=65535"); // (episodes end, so the next one can follow) // seamless repeat (reopened when repeat changes)
        foreach (var o in MediaOptions()) _media.AddOption(o);
        _resumeAt = LookUpResume(path);
        _currentKey = null;
        _savedAt = -1;
        // Subtitles added while the last file played stay with it if this is the same file (repeat change).
        if (!string.Equals(path, _loadedPath, StringComparison.OrdinalIgnoreCase)) { _runtimeSubs.Clear(); _runtimeSounds.Clear(); NewFileState(); _spuDelayMs = SavedSubtitleDelay(path); _crop = Whole; _cropName = ""; NewSecond(path); } // another file: its own subtitles, delays, chapters
        _loadedPath = path;
        foreach (var sub in _pendingSubs.Distinct().ToList())
        {
            try { if (_media.AddSlave(MediaSlaveType.Subtitle, 4, FileUrl(sub)) && !_runtimeSubs.Contains(sub)) _runtimeSubs.Add(sub); } catch { }
        }
        _pendingSubs.Clear();
        foreach (var sound in _pendingSounds.Distinct().ToList()) try { if (_media.AddSlave(MediaSlaveType.Audio, 4, FileUrl(sound)) && !_runtimeSounds.Contains(sound)) _runtimeSounds.Add(sound); } catch (Exception x) when (x is VLCException) { }
        _pendingSounds.Clear();
        _status.Text = ""; _failed = _everPlayed = false; _seek.Value = 0;
        _title.Text = Links.Name(path);
        UpdateListText();
        Title = _title.Text + " — Arctolite Player";
        _zoom = 1;
        _aspectMode = _s.Aspect; _panX = _panY = 0;
        UpdateAspectButton();
        // Music: show the album art (or the file's picture) instead of a black screen.
        if (!SameFile(path, _posterFor)) { _poster.Source = null; _posterFor = ""; }
        _poster.IsVisible = _isAudio; if (!_isAudio) _noArt.IsVisible = false;
        if (_isAudio && link) _noArt.IsVisible = true;
        else if (_isAudio && _poster.Source is null)
        {
            _posterFor = path;
            _ = ShowArtwork(path);
        }
        _prev.Opacity = _next.Opacity = _list.Count > 1 ? 1 : 0.45;
        UpdateNextButton(); // your Up next queue counts too
        NewTrack(path);
        CastFollowsNewFile(); if (_mode == "pip") FillSmall();
        var media = _media;
        Vlc(() => { _mp?.Play(media); old?.Dispose(); });

        // The preview player opens the same file, silently.
        EnsurePreview();
        if (_pv is not null && link) { _pvReady = false; _pvWait.Stop(); Vlc(() => _pv?.Stop()); } // (a link isn't opened twice)
        else if (_pv is not null && !_isAudio)
        {
            _pvReady = false; _pvWait.Stop();
            var oldPv = _pvMedia;
            _pvMedia = new VlcMedia(_vlc, path, FromType.FromPath, ":no-audio", ":no-spu", ":no-sub-autodetect-file", ":input-repeat=0");
            if (!_s.HardwareDecoding) _pvMedia.AddOption(":codec=avcodec,any");
            var pvm = _pvMedia;
            Vlc(() => { _pv?.Play(pvm); oldPv?.Dispose(); });
        }
        if (show) ShowControls(); else _quietUntil = DateTime.UtcNow.AddSeconds(3);
    }

    string _posterFor = "";
    async Task ShowArtwork(string path)
    {
        var art = await Pictures.Load(path, 720);
        if (_closed || _posterFor != path) return;
        _poster.Source = art;
        _noArt.IsVisible = _isAudio && art is null;
        ShowTrack(); if (SmallShown) FillSmall(); // Now Playing shows it too
    }

    /// <summary>A path as an address VLC takes: spaces, #, %, ü and emoji escaped.</summary>
    static string FileUrl(string path) => "file://" + string.Join('/', path.Split('/').Select(Uri.EscapeDataString));

    bool _failed, _everPlayed;
    void OnFirstFrame() { _everPlayed = true; _poster.IsVisible = false; ReadAspect(); }

    void OnEnded()
    {
        if (_mp is null) return;
        if (_mp.Length <= 0 && !_everPlayed) { OnError(); return; } // VLC went through it and found nothing to show or hear
        HideUpNext();
        if (_upNextCancelled) { _upNextCancelled = false; if (_s.Loop != PlayerLoop.One || _episodeMode) { UpdatePlayState(); ShowControls(); return; } } // "Cancel" on the Up next card
        if (_currentKey is not null) CheckWatched(_mp.Length, _mp.Length);
        if ((_s.Loop != PlayerLoop.One || _episodeMode) && TakeFromQueue()) { Quiet(); Load(show: false); return; } // your Up next queue comes first
        if (PlayNextEpisode()) { Quiet(); return; } // a series: on to the next episode, even in another season's folder
        switch (_s.Loop)
        {
            case PlayerLoop.One: Quiet(); Restart(); break;
            case PlayerLoop.Folder: Quiet(); if (_list.Count > 1) { _index++; Load(show: false); } else Restart(); break; // around and around
            default:
                if (_index < _list.Count - 1) { Quiet(); _index++; Load(show: false); } // keep going through the folder, then stop
                else { UpdatePlayState(); ShowControls(); }
                break;
        }
    }

    void OnError()
    {
        var name = _list.Count > 0 ? IsLink ? "“" + Links.Name(_list[_index]) + "”" : Path.GetFileName(_list[_index]) : "this file"; if (IsLink) _streamFor = ""; // (asked again next time)
        _status.Text = IsLink ? $"Couldn't play {name}. The connection may be down, or the link may have run out." : File.Exists(_list.Count > 0 ? _list[_index] : "") ? $"Couldn't play {name}. It may be damaged, or not a video or song." : $"{name} isn't there any more.";
        _errorsInARow++;
        _failed = true; _bigPlay.IsVisible = false; _seek.Value = 0;
        bool more = _s.Loop == PlayerLoop.Folder ? _list.Count > 1 : _index < _list.Count - 1;
        if (more && _errorsInARow < _list.Count) { var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) }; var failed = _list[_index]; t.Tick += (_, _) => { t.Stop(); if (!_closed && _list.Count > 0 && _list[_index] == failed) Step(1); }; t.Start(); }
        else ShowControls();
    }

    void Quiet() => _quietUntil = DateTime.UtcNow.AddSeconds(3);

    void Restart()
    {
        var media = _media;
        if (media is null) return;
        Vlc(() => { if (!ReferenceEquals(media, _media)) return; _mp?.Stop(); _mp?.Play(media); });
    }

    void Step(int delta)
    {
        if (delta > 0 && TakeFromQueue()) { Load(); return; } // Next plays your queue first
        if (delta > 0 && PlayNextEpisode()) { ShowControls(); return; }
        if (_list.Count <= 1) { if (delta < 0) SeekTo(0); return; }
        // "Previous" a few seconds in goes back to the start of this one, like any music player.
        if (delta < 0 && _mp is not null && _mp.Time > 4000) { SeekTo(0); return; }
        _index += delta;
        Load();
    }

    void TogglePlay()
    {
        if (_mp is null || _media is null) { OpenDialog(); return; }
        if (_mp.State is VLCState.Ended or VLCState.Stopped or VLCState.Error) { Restart(); return; }
        Vlc(() => _mp?.Pause());
        ShowControls();
    }

    void SkipBy(double seconds, bool flash = true)
    {
        if (Live && _mp is not null) { Flash("This is live"); return; }
        if (_mp is null || _mp.Length <= 0) return;
        long t = Math.Clamp(_mp.Time + (long)(seconds * 1000), 0, Math.Max(0, _mp.Length - 500));
        ForgetSteps(); _mp.Time = t;
        if (flash) Flash((seconds > 0 ? "› " : "‹ ") + Math.Abs(seconds) + " s");
        Poll(); SecondSoon();
        TrackSoon();
    }

    void SeekTo(double fraction)
    {
        if (_mp is null) return;
        long len = _mp.Length;
        if (len <= 0) return;
        if (_mp.State is VLCState.Ended or VLCState.Stopped)
        {
            var media = _media;
            Vlc(() => { if (!ReferenceEquals(media, _media)) return; _mp?.Stop(); _mp?.Play(media!); for (int i = 0; i < 40 && _mp?.IsPlaying != true; i++) Thread.Sleep(25); if (_mp is not null) _mp.Time = (long)(Math.Clamp(fraction, 0, 0.999) * len); });
            return;
        }
        ForgetSteps(); _mp.Time = (long)(Math.Clamp(fraction, 0, 0.999) * len); // (the time, not the position: exact, and 0 works for MKV too)
        Poll(); SecondSoon();
        TrackSoon();
    }
    /// <summary>After a jump, once VLC is there: the second subtitles for the new place.</summary>
    async void SecondSoon() { if (_second.Count == 0) return; await Task.Delay(160); if (!_closed) ShowSecond(); }

    string? _seekName;

    void Poll()
    {
        if (_mp is null) return;
        long len = _mp.Length, t = Math.Max(0, _mp.Time);
        if (t > 0) _everPlayed = true;
        if (_mp.IsPlaying && (DateTime.UtcNow - _lastPositionSave).TotalSeconds > 5) { _lastPositionSave = DateTime.UtcNow; RememberPosition(); }
        if (_bottom.IsVisible || !_mp.IsPlaying) // (nothing is redrawn while the controls are away)
        {
            _cur.Text = Fmt(t);
            _total.Text = len > 0 ? Fmt(len) : IsLink && _mp.IsPlaying ? "Live" : "--:--";
            if (len > 0 && !_seek.IsDragging) _seek.Value = (double)t / len;
            if (len <= 0 && IsLink) ReadStation(); var seekName = len > 0 || !IsLink ? $"Seek: {Fmt(t)} of {Fmt(len)}" : "Live: " + Fmt(t);
            if (seekName != _seekName) { _seekName = seekName; AutomationProperties.SetName(_seek, seekName); }
        }
        PollExtras(t, len); if (SmallShown) FillSmall();
        if (_mp.IsPlaying) CheckWatched(t, len);
    }

    /// <summary>
    /// Remembers the spot (per file: its path, size and date, so a replaced file starts fresh). Not in the first
    /// 10 seconds or the last 5%. Saved quietly, only when it moved; the 500 most recent files are kept.
    /// </summary>
    void RememberPosition()
    {
        if (_s.ResumeMode == PlayerResume.Never || _mp is null || _currentKey is null) return;
        long len = _mp.Length, t = Math.Max(0, _mp.Time);
        if (len <= 30_000) return;
        var key = ResumeKey(_currentKey);
        bool keep = t >= 10_000 && t < len * WatchHistory.WatchedAt;
        if (keep && _savedAt >= 0 && Math.Abs(t - _savedAt) < 5000) return;
        if (keep)
        {
            _s.Positions[key] = new PlayPosition { Ms = t, Used = DateTime.UtcNow, Path = _currentKey, LengthMs = len };
            _savedAt = t;
            if (_s.Positions.Count > 520)
                foreach (var old in _s.Positions.OrderByDescending(p => p.Value?.Used ?? DateTime.MinValue).Skip(500).Select(p => p.Key).ToList()) _s.Positions.Remove(old);
        }
        else
        {
            bool removed = _s.Positions.Remove(key);
            removed |= _s.Positions.Remove(_currentKey); // the older form (path only)
            if (!removed) return;
        }
        _saveQuietly();
    }

    static string Fmt(long ms)
    {
        var t = TimeSpan.FromMilliseconds(Math.Max(0, ms));
        return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture) : t.ToString(@"m\:ss", CultureInfo.InvariantCulture);
    }

    DispatcherTimer? _pauseSoon;

    /// <summary>
    /// A paused video that had to be opened again (another subtitle look, another repeat) pauses again once its picture is
    /// there: paused before that, VLC would show nothing. Silent until then.
    /// </summary>
    void PauseAt(long at)
    {
        if (_mp is not { } mp) return;
        long from = _screen?.Facts.Frames ?? 0, since = Environment.TickCount64;
        mp.Volume = 0;
        _pauseSoon?.Stop();
        _pauseSoon = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
        _pauseSoon.Tick += (s, _) =>
        {
            bool there = _isAudio || (_screen?.Facts.Frames ?? 0) > from + 1 && mp.Time >= at - 500;
            if (ReferenceEquals(mp, _mp) && !there && Environment.TickCount64 - since < 4000) return;
            ((DispatcherTimer)s!).Stop();
            if (ReferenceEquals(mp, _mp)) Vlc(() => { mp.SetPause(true); mp.Volume = _muted ? 0 : _s.Volume; });
        };
        _pauseSoon.Start();
    }

    readonly Border _toggleCue;
    readonly TextBlock _toggleCueGlyph;
    bool? _cuePlaying;

    /// <summary>Shows the play or pause cue in the middle for a moment, then fades it out.</summary>
    void ShowToggleCue(bool playing)
    {
        _toggleCueGlyph.Text = playing ? "\uE768" : "\uE769";
        _toggleCue.IsVisible = true;
        _toggleCue.Opacity = 0.95;
        Anim.Fade(_toggleCue, 0, 420, () => { if (_toggleCue.Opacity < 0.05) _toggleCue.IsVisible = false; }, 250);
    }

    void UpdatePlayState()
    {
        if (_mp is null) return;
        bool playing = _mp.IsPlaying;
        // The position is only asked for while something plays (one last time when it stops).
        if (playing) { if (!_poll.IsEnabled) _poll.Start(); }
        else if (_poll.IsEnabled) { _poll.Stop(); Poll(); }
        bool ended = _mp.State is VLCState.Ended or VLCState.Stopped;
        ShowTrack(); if (_mode == "pip") Dispatcher.BeginInvoke(FillSmall);
        string glyph = playing ? "\uE769" : ended ? "\uE72C" : "\uE768";
        string name = playing ? "Pause" : ended ? "Play again" : "Play";
        foreach (var b in new[] { _play, _bigPlay, _pipPlay }) { b.GlyphText = glyph; AutomationProperties.SetName(b, name); b.ToolTip = name; }
        _bigPlay.IsVisible = ended && !_failed && _media is not null && _mode != "pip" && !HomeShown;
        if (!ended && _mode != "pip" && !HomeShown && _cuePlaying is { } was && was != playing) ShowToggleCue(playing);
        _cuePlaying = ended ? null : playing;
        if (playing) RestartHideTimer();
        else if (DateTime.UtcNow > _quietUntil) ShowControls();
        if (playing) { ForgetSteps(); CloseText(); } if (playing && _currentKey is null && _list.Count > 0) { _currentKey = _list[_index]; KeepInHistory(_currentKey); } ShowSecond();
        if (!playing) RememberPosition();
        if (playing && _pauseOnPlay) { _pauseOnPlay = false; PauseAt(Math.Max(0, _reopenAt)); }
        if (playing && _reopenAt > 0)
        {
            long back = _reopenAt;
            _reopenAt = 0;
            _resumeAt = 0;
            Vlc(() => { if (_mp is not null) _mp.Time = back; });
            ShowTrack();
        }
        else if (playing && _resumeAt > 0)
        {
            // Pick up where you stopped last time (or offer to).
            long at = _resumeAt;
            _resumeAt = 0;
            OfferResume(at);
        }
        // Stay awake while a video plays (no screen saver or sleep).
        if (playing) _errorsInARow = 0;
        KeepAwake((playing && !_isAudio) || _cast?.Dlna is not null, casting: _cast?.Dlna is not null); // casting to a TV: this Mac serves the file
        if (playing && _cast?.Dlna is not null) { var mp = _mp; Vlc(() => mp.SetPause(true)); } // the TV plays it, not this window
    }

    /// <summary>The screen stays on while a video plays, not for music or a paused one (casting: only the Mac stays awake, the screen may sleep).</summary>
    static void KeepAwake(bool on, bool casting = false) { if (!Mac.Quiet) Native.arc_awake(!on ? 0 : casting ? 2 : 1); AwakeForChecks = on; }
    internal static bool AwakeForChecks { get; private set; }

    // ───────── seek preview ─────────

    void ShowPreview(double? fraction)
    {
        if (fraction is not { } f || _mp is null || _mp.Length <= 0)
        {
            _preview.IsVisible = false;
            _previewWanted = null;
            _previewTimer.Stop();
            return;
        }
        long t = Math.Max(0, Math.Min((long)(f * _mp.Length), _mp.Length - 1000)); // the very end would end the preview player
        _previewTime.Text = Fmt(t);
        bool picture = _pv is not null && !_isAudio && !IsLink;
        _previewFrame.IsVisible = picture;
        if (picture && _screen?.Facts is { Width: > 0, Height: > 0 } shape) _previewFrame.Width = Math.Clamp(144.0 * shape.Width / shape.Height, 90, 340);
        _preview.IsVisible = true;
        // Above the finger, kept on screen.
        {
            var p = _seek.PointTo(new Point(f * _seek.ActualWidth, 0), _overlay);
            _preview.Measure(Size.Infinity);
            double w = Math.Max(60, _preview.DesiredSize.Width - _preview.Margin.Left - _preview.Margin.Right);
            _preview.Margin = new Thickness(Math.Clamp(p.X - w / 2, 8, Math.Max(8, _overlay.ActualWidth - w - 8)), 0, 0, Math.Max(0, _overlay.ActualHeight - p.Y + 6));
        }
        if (!picture) return;
        _previewWanted = t; _previewIdleAt = DateTime.UtcNow;
        if (!_previewTimer.IsEnabled) _previewTimer.Start();
    }

    void PreviewTick()
    {
        if (!_preview.IsVisible) { _previewTimer.Stop(); return; }
        if (_pv is null || _pvScreen is null || !_pvReady) return;
        long frames = _pvScreen.Facts.Frames;
        if (_previewWanted is { } t)
        {
            _previewWanted = null;
            _previewFrameAt = frames;
            _previewAskedAt = DateTime.UtcNow;
            Vlc(() => { if (_pv is not null) _pv.Time = (long)t; });
        }
        else if (frames != _previewFrameAt) { _previewFrameAt = frames; _previewAskedAt = default; _previewImg.Source = _pvScreen.Picture(384, subtitles: false); }
        else if (_previewAskedAt != default && (DateTime.UtcNow - _previewAskedAt).TotalMilliseconds > 220)
        {
            // Paused players don't always draw after a seek: step one frame to make it.
            _previewAskedAt = DateTime.UtcNow;
            Vlc(() => _pv?.NextFrame());
        }
        // It's there (or won't come): nothing more to do until the pointer moves.
        if (_previewWanted is null && (DateTime.UtcNow - _previewIdleAt).TotalSeconds > (_previewAskedAt == default ? 1 : 4)) _previewTimer.Stop();
    }
    DateTime _previewIdleAt;

    // ───────── picture size, aspect, pinch to zoom ─────────

    double _natural = 16 / 9.0;

    /// <summary>The video's shape, turned upright and with its pixels' own shape taken into account.</summary>
    void ReadAspect()
    {
        if (_screen?.Facts is not { Width: > 0, Height: > 0 } f) return;
        double a = f.Width / (double)f.Height;
        if (f.SarNum > 0 && f.SarDen > 0) a *= f.SarNum / (double)f.SarDen;
        _natural = a;
        LayoutVideo();
    }

    void LayoutVideo()
    {
        double W = _host.ActualWidth, H = _host.ActualHeight;
        if (W < 1 || H < 1) return;
        bool sideways = _rotation % 180 != 0; // turned 90°: the picture on screen is as tall as it was wide
        double ratio = _aspectMode switch
        {
            PlayerAspect.R16x9 => 16 / 9.0, PlayerAspect.R4x3 => 4 / 3.0, PlayerAspect.R21x9 => 21 / 9.0, PlayerAspect.R1x1 => 1, _ => sideways ? 1 / _natural : _natural,
        };
        var crop = TurnedCrop(); bool cropped = crop != Whole; if (cropped) ratio *= crop.Width / crop.Height; // (the part that's wanted takes the place of the whole picture)
        double w, h;
        if (_aspectMode == PlayerAspect.Stretch) { w = W; h = H; }
        else
        {
            bool fill = _aspectMode == PlayerAspect.Fill; // no black bars: cover the screen (edges are cropped)
            bool wider = ratio > W / H;
            if (wider ^ fill) { w = W; h = W / ratio; } else { h = H; w = H * ratio; }
        }
        _shownW = w; _shownH = h;
        ClampPan(); double partW = w, partH = h; if (cropped) { w /= crop.Width; h /= crop.Height; }
        double shiftX = (0.5 - crop.X - crop.Width / 2) * w * _zoom, shiftY = (0.5 - crop.Y - crop.Height / 2) * h * _zoom;
        // Subtitles keep to the window, whole and unstretched, however the picture is cropped or zoomed.
        double upright = sideways ? 1 / _natural : _natural, sw = Math.Min(W, H * upright), sh = sw / upright; if (cropped) { sw = Math.Min(W, partW); sh = Math.Min(H, partH); }
        if (_aspectMode is PlayerAspect.Fill or PlayerAspect.Stretch || _zoom > 1.001) { sw = Math.Min(W, H * _natural); sh = sw / _natural; }
        var at = new Native.Place { W = sideways ? h : w, H = sideways ? w : h, Cx = W / 2 + _panX + shiftX, Cy = H / 2 + _panY + shiftY, Angle = _rotation, Zoom = _zoom, Sx = (W - sw) / 2, Sy = (H - sh) / 2, Sw = sw, Sh = sh, Scale = Math.Max(1, RenderScaling), Floor = _controlsShown && _bottom.IsVisible && _bottom.ActualHeight > 0 ? H - _bottom.ActualHeight - 22 : 0, Flip = (_flipX ? 1 : 0) + (_flipY ? 2 : 0) };
        _screen?.Put(at); _subArea = new Rect(at.Sx, at.Sy, sw, sh); _picture = new Rect(at.Cx - w * _zoom / 2, at.Cy - h * _zoom / 2, w * _zoom, h * _zoom);
        PlaceMasks(cropped ? new Rect(W / 2 + _panX - partW * _zoom / 2, H / 2 + _panY - partH * _zoom / 2, partW * _zoom, partH * _zoom) : null); PlaceWords(); if (_secondBox.IsVisible) PlaceSecond();
        if (_onScreen) return;
        _video.Width = at.W; _video.Height = at.H;
        Canvas.SetLeft(_video, at.Cx - at.W / 2);
        Canvas.SetTop(_video, at.Cy - at.H / 2);
        _video.RenderTransform = new TransformGroup { Children = { new RotateTransform(_rotation), new ScaleTransform(_flipX ? -_zoom : _zoom, _flipY ? -_zoom : _zoom) } };
    }

    double _panX, _panY; Rect _subArea, _picture;

    void ClampPan()
    {
        double extraX = Math.Max(0, (_shownW * _zoom - _host.ActualWidth) / 2), extraY = Math.Max(0, (_shownH * _zoom - _host.ActualHeight) / 2);
        _panX = Math.Clamp(_panX, -extraX, extraX);
        _panY = Math.Clamp(_panY, -extraY, extraY);
    }

    readonly DispatcherTimer _paint = new() { Interval = TimeSpan.FromMilliseconds(100) };
    long _painted = -1;
    /// <summary>Only when the video has no layer of its own (the off-screen checks): draws the newest frame here.</summary>
    void PaintOffScreen()
    {
        if (_screen is null) return;
        long n = _screen.Facts.Frames + _screen.Facts.Words * 1_000_000;
        if (n == _painted || _isAudio) { _video.IsVisible = !_isAudio && _video.Source is not null; return; }
        _painted = n; _video.Source = _screen.Picture(1600); _video.IsVisible = _video.Source is not null;
    }

    void ZoomBy(double factor)
    {
        // Pinching out from "Fit" first fills the screen (no black bars); pinching in from "Fill" goes back to fit.
        if (_aspectMode == PlayerAspect.Fit && _zoom <= 1.001 && factor > 1.08) { SetAspect(PlayerAspect.Fill, save: false); return; }
        if (_aspectMode == PlayerAspect.Fill && _zoom <= 1.001 && factor < 0.93) { SetAspect(PlayerAspect.Fit, save: false); return; }
        _zoom = Math.Clamp(_zoom * factor, 1, 5);
        if (_zoom <= 1.001) { _panX = _panY = 0; }
        LayoutVideo();
    }

    double _pinchAccum = 1;
    long _pinchedAt;

    /// <summary>A pinch on the trackpad. Switching between fit and fill needs a clear pinch; zooming follows the fingers.</summary>
    void Pinch(double s)
    {
        if (_isAudio || _mode == "pip" || !double.IsFinite(s) || Math.Abs(s - 1) < 0.0005) return;
        long now = Environment.TickCount64;
        if (now - _pinchedAt > 350) _pinchAccum = 1; // a new pinch
        _pinchedAt = now;
        _pinchAccum *= s;
        bool switching = _zoom <= 1.001 && _aspectMode is PlayerAspect.Fit or PlayerAspect.Fill;
        if (!switching) { ZoomBy(s); return; }
        if (_pinchAccum > 1.12 || _pinchAccum < 0.88) { ZoomBy(_pinchAccum); _pinchAccum = 1; }
    }

    // ───────── the mouse on the video ─────────

    Point? _pressed;
    Point _pressedPan;
    bool _dragged;
    PointerPressedEventArgs? _pressedArgs;

    void OnVideoPressed(object? sender, PointerPressedEventArgs e)
    {
        var at = e.GetCurrentPoint(_host).Properties;
        if (at.IsRightButtonPressed) { e.Handled = true; ShowVideoMenu(); return; }
        if (!at.IsLeftButtonPressed) return;
        e.Handled = true;
        if (e.ClickCount == 2)
        {
            _pressed = null;
            if (JustOpened) return; // the double-click that opened the file
            // It was a double-click: no pause (undone when the first click already paused).
            if (_clickTimer is { IsEnabled: true }) _clickTimer.Stop(); else if (Environment.TickCount64 - _clickToggledAt < 700) TogglePlay();
            _clickToggledAt = 0;
            if (_mode == "pip") TogglePip(); else ToggleFullScreen();
            return;
        }
        _pressed = e.GetPosition(_host); _pressedPan = new Point(_panX, _panY); _dragged = false; _pressedArgs = e;
    }

    /// <summary>Dragging: a zoomed picture moves under the pointer, otherwise the window itself does.</summary>
    void OnVideoMoved(object? sender, PointerEventArgs e)
    {
        if (_pressed is not { } from) return;
        var p = e.GetPosition(_host);
        if (!_dragged && Distance(p, from) < 5) return;
        _dragged = true;
        if (_zoom > 1.001) { _panX = _pressedPan.X + p.X - from.X; _panY = _pressedPan.Y + p.Y - from.Y; LayoutVideo(); return; }
        if (_mode == "full" || _pressedArgs is not { } press) return;
        _pressed = null; _pressedArgs = null;
        try { BeginMoveDrag(press); } catch (InvalidOperationException) { }
    }

    void OnVideoReleased(object? sender, PointerReleasedEventArgs e)
    {
        bool click = _pressed is not null && !_dragged && e.InitialPressMouseButton == MouseButton.Left;
        _pressed = null; _pressedArgs = null;
        if (!click || JustOpened || _mode == "pip") return;
        // One click: play / pause, like other players. It waits a moment, in case it's the first half of a double-click.
        if (_clickTimer is null)
        {
            _clickTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(Math.Clamp(MacApp.Headless ? 250 : Native.arc_double_click() * 1000, 180, 280)) };
            _clickTimer.Tick += (_, _) => { _clickTimer.Stop(); if (JustOpened) return; _clickToggledAt = Environment.TickCount64; TogglePlay(); };
        }
        _clickTimer.Stop();
        _clickTimer.Start();
    }

    /// <summary>Two fingers (or the wheel): volume; ⌘ zooms; a zoomed picture moves.</summary>
    void OnVideoWheel(object? sender, PointerWheelEventArgs e)
    {
        e.Handled = true;
        if (e.KeyModifiers.HasFlag(KeyModifiers.Meta) || e.KeyModifiers.HasFlag(KeyModifiers.Control)) { ZoomBy(Math.Clamp(1 + e.Delta.Y * 0.1, 0.8, 1.25)); return; }
        if (_zoom > 1.001) { _panX += e.Delta.X * 40; _panY += e.Delta.Y * 40; LayoutVideo(); return; }
        if (Math.Abs(e.Delta.Y) < Math.Abs(e.Delta.X)) { Sideways(e.Delta.X); return; } if (PlayerMore.Value.Scroll == 1 || Environment.TickCount64 - _sideAt < 250) return;
        _wheel += e.Delta.Y * 4;
        int by = (int)_wheel;
        if (by == 0) return;
        _wheel -= by;
        SetVolume(_volume.Value + by);
        Flash($"Volume {(int)_volume.Value}%");
    }
    double _wheel, _side, _turn; long _sideAt, _turnAt;

    /// <summary>Two fingers sideways: along the film, a few seconds at a time. (The film moves with the fingers: to the left goes on.)</summary>
    void Sideways(double dx)
    {
        if (!PlayerMore.Value.SidewaysSeeks || _mp is null || _mp.Length <= 0) return; long now = Environment.TickCount64; if (now - _sideAt > 400) _side = 0; _sideAt = now; _side -= dx * 1.5; int by = (int)_side; if (by == 0) return; _side -= by; SkipBy(by, flash: false); Flash($"{(by > 0 ? "›" : "‹")} {Fmt(Math.Max(0, _mp.Time))}");
    }
    /// <summary>Two fingers turning: the picture turns by a quarter once it's clearly meant.</summary>
    void Turn(double degrees)
    {
        if (!PlayerMore.Value.TurnRotates || _isAudio || _mode == "pip") return; long now = Environment.TickCount64; if (now - _turnAt > 500) _turn = 0; _turnAt = now; _turn += degrees; if (Math.Abs(_turn) < 35) return; int times = _turn < 0 ? 1 : 3; _turn = double.IsNegative(_turn) ? 1000 : -1000; for (int i = 0; i < times; i++) RotatePicture(); _turn = 0; _turnAt = now + 700;
    }

    /// <summary>A right-click on the video.</summary>
    void ShowVideoMenu()
    {
        var items = new List<MenuItemSpec>
        {
            new(_mp?.IsPlaying == true ? "\uE769" : "\uE768", _mp?.IsPlaying == true ? "Pause" : "Play", TogglePlay, Hint: "Space"),
            new(_mode == "full" ? "\uE73F" : "\uE740", _mode == "full" ? "Exit full screen" : "Full screen", ToggleFullScreen, Hint: "F"),
            new("sf:pip.enter", _mode == "pip" ? "Back to full size" : "Picture in picture", TogglePip, Hint: "I"),
            new("", "-", null),
            new("\uE722", "Screenshot", TakeScreenshot, !_isAudio && _media is not null, Hint: "S"),
        };
        items.Add(new("sf:text.viewfinder", TextShown ? "Close the text" : "Text in the picture", () => _ = ShowPictureText(), !_isAudio && _media is not null, Hint: "⌘T"));
        items.Add(new("sf:crop", "Crop…", ShowCropMenu, !_isAudio && _media is not null, Hint: "C"));
        items.Add(new("sf:pin", _onTop ? "Don't keep on top" : "Keep on top", ToggleOnTop, _mode != "pip", Hint: "T"));
        items.Add(new("", "-", null));
        if (_list.Count > 0) items.Add(new(Glyph.Info, "Information", () => _ = ShowInfo(), _media is not null, Hint: "⌘I"));
        if (_list.Count > 0 && !IsLink) items.Add(new(Glyph.Folder, "Show in Finder", RevealNow, Hint: "⌘R"));
        items.Add(new("\uE8E5", "Open…", OpenDialog, Hint: "⌘O"));
        items.Add(new("sf:link", "Open a link…", () => _ = OpenLinkSheet(), Hint: "⌘U"));
        ShowMenu(items, null);
    }

    DispatcherTimer? _clickTimer;
    long _openedAt, _clickToggledAt;

    /// <summary>A click this soon after a file was opened is the tail of the double-click that opened it.</summary>
    bool JustOpened => Environment.TickCount64 - _openedAt < 600;

    void SetAspect(PlayerAspect a, bool save = true)
    {
        _aspectMode = a;
        _zoom = 1;
        _panX = _panY = 0;
        if (save) { _s.Aspect = a; _save(); }
        UpdateAspectButton();
        LayoutVideo();
    }

    void UpdateAspectButton()
    {
        _aspect.Text = _aspectMode switch
        {
            PlayerAspect.Fit => "Fit", PlayerAspect.Fill => "Fill", PlayerAspect.Stretch => "Stretch", PlayerAspect.R16x9 => "16:9", PlayerAspect.R4x3 => "4:3", PlayerAspect.R21x9 => "21:9", _ => "1:1",
        };
        AutomationProperties.SetName(_aspect, "Picture size"); // (a button's text is its name otherwise)
    }

    // ───────── controls show / hide ─────────

    void ShowControls()
    {
        bool pip = _mode == "pip";
        RestartHideTimer();
        if (_controlsShown && _shownFor == _mode) return;
        _controlsShown = true; _shownFor = _mode;
        _top.IsVisible = !pip;
        _bottom.IsVisible = !pip && !HomeShown && !Casting;
        _pipBar.IsVisible = pip && !_isAudio;
        if (_bottom.IsVisible) Poll();
        foreach (var b in new Control[] { _top, _bottom, _pipBar }) if (b.IsVisible) Anim.Fade(b, 1, 150);
        _top.IsHitTestVisible = _bottom.IsHitTestVisible = _pipBar.IsHitTestVisible = true;
        Cursor = null;
        ShowWindowButtons(!pip);
        LayoutVideo(); // subtitles move above the bar
    }
    string _shownFor = "";

    void HideControls()
    {
        if (_s.HideAfterSeconds <= 0 && _mode != "pip") return; // "never"
        // A pointer that's only resting on the bar doesn't keep it up: only one that moved in the last 1.5 s does.
        bool hovering = (_bottom.IsPointerOver || _top.IsPointerOver || _pipBar.IsPointerOver) && Environment.TickCount64 - _lastMouseMoveAt < 1500;
        if (HomeShown || _mp is null || !_mp.IsPlaying || _isAudio && _mode != "pip" || _seek.IsDragging || Menu.IsOpen || Sheets.IsOpen || hovering) { if (_mp?.IsPlaying == true && !HomeShown && !_isAudio) RestartHideTimer(); return; } // (paused: it starts again when it plays)
        _controlsShown = false;
        _top.IsHitTestVisible = _bottom.IsHitTestVisible = _pipBar.IsHitTestVisible = false; // invisible buttons mustn't catch a click
        // Gone for real once faded, so nothing at all is drawn while the video plays.
        foreach (var b in new Control[] { _top, _bottom, _pipBar }) if (b.IsVisible) Anim.Fade(b, 0, 300, () => { if (!_controlsShown) b.IsVisible = false; });
        _preview.IsVisible = false; _previewTimer.Stop();
        if (_mode != "pip") Cursor = Cursors.None;
        ShowWindowButtons(false);
        LayoutVideo(); // and back down
    }

    void ShowWindowButtons(bool show) { if (!MacApp.Headless && TryGetPlatformHandle() is Avalonia.Platform.IMacOSTopLevelPlatformHandle { NSWindow: not 0 } h) Native.arc_window_buttons(h.NSWindow, show ? 1 : 0); }

    /// <summary>Counts only while something plays: paused, the controls stay and no timer runs.</summary>
    void RestartHideTimer() { _hide.Stop(); if (_mp?.IsPlaying == true) _hide.Start(); }

    void Flash(string text)
    {
        if (_mode == "pip") return;
        _flash.Text = text;
        _flashCard.IsVisible = true;
        Anim.Set(_flashCard, OpacityProperty, 1);
        Anim.Fade(_flashCard, 0, 500, () => { if (_flashCard.Opacity < 0.05) _flashCard.IsVisible = false; }, delayMs: 800);
    }

    // ───────── repeat, speed, subtitles, audio, aspect menus ─────────

    void CycleLoop() => SetLoop(_s.Loop switch { PlayerLoop.One => PlayerLoop.Folder, PlayerLoop.Folder => PlayerLoop.Off, _ => PlayerLoop.One });

    /// <summary>
    /// Changes the repeat mode. Seamless repeat-one is part of how a file is opened, so crossing in or out of it
    /// reopens the current file at the same spot (same picture size, subtitles, paused or playing).
    /// </summary>
    void SetLoop(PlayerLoop mode)
    {
        var was = _s.Loop;
        if (was == mode) return;
        _s.Loop = mode;
        _save();
        UpdateLoopButton();
        Flash(mode switch { PlayerLoop.One => "Repeat this video", PlayerLoop.Folder => "Repeat the whole folder", _ => "Repeat off" });
        bool crosses = (was == PlayerLoop.One) != (mode == PlayerLoop.One);
        if (!crosses || _mp is null || _list.Count == 0 || _mp.Length <= 0) return;
        long at = Math.Max(1, _mp.Time);
        bool paused = !_mp.IsPlaying;
        var aspect = _aspectMode;
        double zoom = _zoom;
        _pendingSubs.AddRange(_runtimeSubs); _pendingSounds.AddRange(_runtimeSounds);
        Load(show: true);
        _aspectMode = aspect; _zoom = zoom;
        UpdateAspectButton();
        LayoutVideo();
        _resumeAt = 0;
        _reopenAt = at;
        _pauseOnPlay = paused;
    }

    void UpdateLoopButton()
    {
        _loop.GlyphText = _s.Loop == PlayerLoop.One ? "\uE8ED" : "\uE8EE";
        _loop.Text = _s.Loop switch { PlayerLoop.One => "This", PlayerLoop.Folder => "Folder", _ => "Off" };
        _loop.Opacity = _s.Loop == PlayerLoop.Off ? 0.7 : 1;
        AutomationProperties.SetName(_loop, _s.Loop switch { PlayerLoop.One => "Repeat: this video", PlayerLoop.Folder => "Repeat: whole folder", _ => "Repeat: off" });
    }

    void ShowSpeedMenu()
    {
        float cur = _mp?.Rate ?? 1;
        var items = PlaybackRates.Menu
            .Select(r => (Math.Abs(r - cur) < 0.01 ? Glyph.Check : "", r == 1 ? "Normal (1×)" : PlaybackRates.Label(r), (Action)(() => SetRate(r)))).ToList();
        ShowMenu(_speed, "Speed (voices keep their pitch)", items);
    }

    void SetRate(float r)
    {
        if (_mp is null) return;
        r = PlaybackRates.Clamp(r);
        _mp.SetRate(r);
        _speed.Text = PlaybackRates.Label(r);
        AutomationProperties.SetName(_speed, "Speed");
        TrackSoon();
        Flash(_speed.Text);
    }

    void ShowSubtitleMenu()
    {
        var items = new List<(string, string, Action)>();
        if (_mp is not null)
        {
            int current = _mp.Spu;
            foreach (var t in _mp.SpuDescription)
            {
                var id = t.Id;
                items.Add((id == current ? Glyph.Check : "", t.Id == -1 ? "Off" : t.Name, () => { _mp?.SetSpu(id); }));
            }
        }
        if (items.Count == 0) items.Add(("", "No subtitles in this video", () => { }));
        if (IsLink && _stream?.Subtitles is { Count: > 0 } web) foreach (var (name, url) in web.Take(40)) items.Add(("sf:globe", name + " (from the page)", () => { if (_mp?.AddSlave(MediaSlaveType.Subtitle, url, true) == true) Flash("Subtitles: " + name); }));
        items.Add(("sf:captions.bubble", "Second subtitles…" + (_secondKey.Length > 0 ? " (on)" : ""), ShowSecondMenu));
        items.Add(("\uE8E5", "Load a subtitle file…", LoadSubtitleDialog));
        items.Add((Glyph.Search, "Search the web for subtitles…", SearchWebForSubtitles));
        items.Add((Glyph.Download, "Download from OpenSubtitles (your API key)…", () => _ = DownloadSubtitles()));
        items.Add((Glyph.Settings, $"Delay and look… ({FmtDelay(_spuDelayMs)})", () => _ = ShowSubtitleSheet()));
        ShowMenu(_cc, "Subtitles", items);
    }

    async void LoadSubtitleDialog()
    {
        var picked = await Pick.Files(this, "Choose subtitles", "Subtitles", many: false, PlayerEngine.SubtitleExtensions);
        if (picked.Count > 0) AddSubtitle(picked[0]);
    }

    void AddSubtitle(string path)
    {
        if (_mp is null) return;
        try
        {
            if (_mp.AddSlave(MediaSlaveType.Subtitle, FileUrl(path), true) && !_runtimeSubs.Contains(path)) _runtimeSubs.Add(path);
            if (_runtimeSubs.Contains(path)) Flash("Subtitles: " + Path.GetFileNameWithoutExtension(path));
            else Flash("Open a video first, then its subtitles");
        }
        catch (Exception ex) { Log.Warn("Subtitles: " + ex.Message); }
    }

    void ShowAudioMenu()
    {
        var items = new List<(string, string, Action)>();
        if (_mp is not null)
        {
            int current = _mp.AudioTrack;
            foreach (var t in SoundTracks())
            {
                var id = t.Id;
                items.Add((id == current ? Glyph.Check : "", t.Name, () => _mp?.SetAudioTrack(id)));
            }
        }
        if (items.Count == 0) items.Add(("", "Only one audio track", () => { }));
        if (!_isAudio && _media is not null) items.Add(("\uE8E5", "Load a separate sound file…", LoadSoundDialog));
        items.Add((Glyph.Settings, $"Delay and equalizer… ({FmtDelay(_audioDelayMs)})", () => _ = ShowSoundSheet()));
        ShowMenu(_audio.IsVisible ? _audio : _moreBtn, "Audio track", items);
    }

    void ShowAspectMenu()
    {
        (PlayerAspect a, string name)[] all =
        {
            (PlayerAspect.Fit, "Fit (whole picture)"), (PlayerAspect.Fill, "Fill screen (no black bars)"), (PlayerAspect.Stretch, "Stretch"),
            (PlayerAspect.R16x9, "16:9"), (PlayerAspect.R4x3, "4:3"), (PlayerAspect.R21x9, "21:9 (cinema)"), (PlayerAspect.R1x1, "1:1"),
        };
        var items = all.Select(x => (_aspectMode == x.a ? Glyph.Check : "", x.name, (Action)(() => SetAspect(x.a)))).ToList();
        items.Add(("sf:crop", "Crop…" + (_cropName.Length > 0 ? $" ({(_cropName == "bars" ? "no black bars" : _cropName)})" : ""), ShowCropMenu));
        items.Add(("", "Tip: pinch out on the trackpad to fill the screen", () => { }));
        ShowMenu(_aspect.IsVisible ? _aspect : _moreBtn, "Picture size", items);
    }

    /// <summary>Player settings (⌘,): the look and what all Arctolite apps share come from the kit.</summary>
    public async Task ShowSettings()
    {
        Menu.Close();
        if (Sheets.IsOpen) return;
        Action? next = null; // a button that leads to another sheet
        await SettingsSheet(P.Chosen, ChooseLook, page =>
        {
            void Label(string text) => page.Children.Add(SettingsCaption(text));
            void Chips(string label, string[] options, int selected, Action<int> set)
            {
                Label(label);
                var c = new ChoiceChips(options, selected);
                c.SelectionChanged += i => { set(i); _save(); ApplyPlayerSettings(); };
                page.Children.Add(c);
            }
            void Switch(string label, string detail, bool on, Action<bool> set) => page.Children.Add(SwitchRow(label, detail, on, v => { set(v); _save(); ApplyPlayerSettings(); }));
            void Note(string text) { var t = Ui.Text(text, 12, Skin.SubText, wrap: true); t.Margin = new Thickness(0, 4, 0, 0); page.Children.Add(t); }
            void Go(string glyph, string text, Action act) { var b = new GlassButton(glyph, text) { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0) }; b.Click += () => { next = act; Sheets.CancelTop(); }; page.Children.Add(b); }

            Label("Seek bar and volume colour");
            string[] kinds = ["The Arctolite accent", "My own"];
            var own = new ColorPicker(string.IsNullOrEmpty(_s.AccentColor) ? "#15CEEB" : _s.AccentColor) { IsVisible = !string.IsNullOrEmpty(_s.AccentColor), Margin = new Thickness(0, 8, 0, 0) };
            var kind = new ChoiceChips(kinds, string.IsNullOrEmpty(_s.AccentColor) ? 0 : 1);
            void Colour(string c) { _s.AccentColor = c; _save(); ApplyPlayerSettings(); UpdateMuteGlyph(); }
            kind.SelectionChanged += i => { own.IsVisible = i == 1; Colour(i == 1 ? "#15CEEB" : ""); };
            own.ColorChanged += Colour;
            page.Children.Add(kind); page.Children.Add(own);

            int[] hides = { 3, 5, 10, 0 };
            Chips("Hide the controls after", new[] { "3 s", "5 s", "10 s", "Never" }, Math.Max(0, Array.IndexOf(hides, _s.HideAfterSeconds)), i => { _s.HideAfterSeconds = hides[i]; ShowControls(); });
            int[] skips = { 5, 10, 15, 30 };
            Chips("Skip buttons jump", new[] { "5 s", "10 s", "15 s", "30 s" }, Math.Max(0, Array.IndexOf(skips, _s.SkipSeconds)), i => _s.SkipSeconds = skips[i]);
            Chips("Picture size for new videos", new[] { "Fit (whole picture)", "Fill (no black bars)" }, _s.Aspect == PlayerAspect.Fill ? 1 : 0, i => _s.Aspect = i == 1 ? PlayerAspect.Fill : PlayerAspect.Fit);
            Chips("Repeat", new[] { "This video", "Whole folder", "Off" }, (int)_s.Loop, i => SetLoop((PlayerLoop)i));
            Chips("Pick up where I stopped", new[] { "Ask", "Always", "Never" }, (int)_s.ResumeMode, i =>
            {
                _s.ResumeMode = (PlayerResume)i;
                _s.Resume = _s.ResumeMode != PlayerResume.Never;
                if (_s.ResumeMode == PlayerResume.Never) _s.Positions.Clear();
            });
            Note("Videos continue from where you stopped (not from the first 10 seconds or the last 5%). “Always” jumps there with a “Start over” button for a few seconds.");
            Switch("Start in full screen", "The player opens covering the whole screen.", _s.StartFullScreen, v => _s.StartFullScreen = v);
            Switch("Seek preview pictures", "A picture of the spot you're pointing at on the seek bar.", _s.SeekPreview, v => { _s.SeekPreview = v; EnsurePreview(); });
            Switch("Play the next episode", "For TV episodes (S01E02, 1x02, “Episode 2”, Season folders): the next one follows, even from the next season's folder, with a countdown card.", _s.AutoNextEpisode, v => _s.AutoNextEpisode = v);
            Switch("Up next card", "In the last seconds of a video, shows what plays next with a button to stop it.", _s.UpNextCard, v => _s.UpNextCard = v);
            Switch("Skip intro button", "For chapters called Intro or Opening, and for intros you mark (More › Intro starts here / ends here).", _s.SkipIntroButton, v => _s.SkipIntroButton = v);

            Label("Trackpad and keys"); var more = PlayerMore.Value;
            var scroll = new ChoiceChips(["Volume", "Nothing"], more.Scroll); scroll.SelectionChanged += i => { more.Scroll = i; PlayerMore.Save(); }; Note("Two fingers up and down over the video change:"); page.Children.Add(scroll);
            page.Children.Add(SwitchRow("Two fingers sideways move through the film", "", more.SidewaysSeeks, v => { more.SidewaysSeeks = v; PlayerMore.Save(); }));
            page.Children.Add(SwitchRow("Turning two fingers turns the picture", "By a quarter each time.", more.TurnRotates, v => { more.TurnRotates = v; PlayerMore.Save(); }));
            Go("sf:keyboard", "Keyboard shortcuts…", () => _ = ShowKeys());
            Go("\uE81C", "History…", () => _ = ShowHistory());

            Label("Video and sound");
            Switch("Hardware decoding", "The Mac's media engine decodes the video (smoother, cooler). Turn off if a video shows green blocks or a black picture. Applies to the next video.", _s.HardwareDecoding, v => _s.HardwareDecoding = v);
            Switch("Frame rate counter", "Shows the video's frame rate, the frames that reached the screen and dropped frames, top left. ⇧⌘F also turns it on or off.", _s.ShowFrameRate, v => { _s.ShowFrameRate = v; ApplyFrameRate(); });
            Go("\uE790", "Picture adjustments and deinterlacing…", () => _ = ShowPictureSheet());
            Go("\uE7F0", "Subtitle look, delay and downloads…", () => _ = ShowSubtitleSheet());
            Go("\uE8D6", "Equalizer, night mode and audio delay…", () => _ = ShowSoundSheet());

            Label("Default player");
            Note("Every video and music file macOS knows then opens in Arctolite Player with a double-click. To change it back: Get Info on a file in Finder › Open with › Change All.");
            Go("\uE768", "Make Arctolite Player the default…", () => _ = MakeDefault());
        });
        ApplyPlayerSettings();
        ShowControls();
        next?.Invoke();
    }

    async Task MakeDefault()
    {
        if (!await Sheets.Confirm("Make Arctolite Player the default?", "Videos and music you open in Finder will play in Arctolite Player instead of QuickTime Player, Music or another app.", "Make default")) return;
        int kinds = Mac.Quiet ? 1 : Native.arc_make_default(string.Join(',', PlayerEngine.AllExtensions.Select(e => e[1..])));
        Toast(kinds > 0 ? "Arctolite Player now opens your videos and music" : "macOS didn't accept that");
    }

    void ShowMenu(Control anchor, string title, List<(string glyph, string text, Action act)> items)
    {
        ShowControls(); Toasts.Hide();
        ShowMenu(items.Select(i => i.text == "-" ? new MenuItemSpec("", "-", null) : new MenuItemSpec(i.glyph, i.text, i.act)).ToList(), anchor, title);
    }

    void CloseMenu() => Menu.Close();

    // ───────── volume ─────────

    /// <summary>
    /// Once sound has started: unmute and set the volume explicitly. (VLC can only set them once its audio output
    /// exists.)
    /// </summary>
    void ApplyAudio()
    {
        int vol = _muted || _pauseSoon is { IsEnabled: true } ? 0 : (int)_volume.Value;
        Vlc(() =>
        {
            if (_mp is null) return;
            _mp.Mute = false;
            _mp.Volume = vol;
        });
    }

    /// <summary>Wheel and arrow keys: the slider alone wouldn't tell the player (and it unmutes).</summary>
    void SetVolume(double v)
    {
        v = Math.Clamp(v, 0, 125);
        _volume.Value = v;
        _muted = false;
        if (_mp is not null) _mp.Volume = (int)v;
        _s.Volume = (int)v;
        _saveSoon.Stop(); _saveSoon.Start();
        UpdateMuteGlyph();
    }

    void ToggleMute()
    {
        if (_mp is null) return;
        // Muting by volume works the same in every case (VLC's own mute is ignored before sound starts).
        _muted = !_muted;
        _mp.Volume = _muted ? 0 : (int)_volume.Value;
        UpdateMuteGlyph();
        Flash(_muted ? "Muted" : $"Volume {(int)_volume.Value}%");
    }

    void UpdateMuteGlyph()
    {
        _mute.GlyphText = _muted || _volume.Value < 1 ? Glyph.Mute : Glyph.Volume;
        _mute.SetAccent(_muted, CustomAccent);
        AutomationProperties.SetName(_mute, _muted ? "Unmute" : "Mute");
    }

    // ───────── full screen and picture in picture ─────────

    void ToggleFullScreen()
    {
        if (_mode == "pip") { TogglePip(); if (_mode == "full") return; }
        WindowState = WindowState == WindowState.FullScreen ? WindowState.Normal : WindowState.FullScreen;
        if (MacApp.Headless) OnWindowState();
    }

    /// <summary>However it happened: our button, F, the green button or a gesture.</summary>
    void OnWindowState()
    {
        if (_mode == "pip") return;
        _mode = WindowState == WindowState.FullScreen ? "full" : "window";
        bool full = _mode == "full";
        _full.GlyphText = full ? "\uE73F" : "\uE740";
        AutomationProperties.SetName(_full, full ? "Exit full screen" : "Full screen");
        _top.Padding = new Thickness(full ? 20 : WindowControlsInset, 8, 14, HomeShown ? 8 : 26);
        ShowControls();
    }

    /// <summary>Picture in picture: a small window that stays over every app, in the corner. Drag it anywhere; resize it from its edges.</summary>
    async void TogglePip()
    {
        CloseText();
        if (_mode == "pip")
        {
            RememberPipBounds();
            _mode = "window";
            Float(_onTop); _pipAudio = false;
            MinWidth = 560; MinHeight = 360;
            if (_restore is { } r) { Width = r.W; Height = r.H; Position = r.At; }
            _restore = null;
            if (_pipFromFull) { _pipFromFull = false; WindowState = WindowState.FullScreen; }
            Activate();
        }
        else
        {
            if (HomeShown) HideHome();
            Menu.Close();
            _pipFromFull = _mode == "full";
            if (_pipFromFull)
            {
                // macOS takes a moment to leave full screen; a window can't be moved before that.
                WindowState = WindowState.Normal;
                if (!MacApp.Headless) await Task.Delay(1100);
                if (_closed) return;
            }
            _restore = (Position, Width, Height);
            _mode = "pip";
            MinWidth = _isAudio ? 390 : 260; MinHeight = 140;
            var screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
            double k = screen?.Scaling ?? 1;
            var wa = screen is null ? new Rect(0, 0, 1440, 800) : new Rect(screen.WorkingArea.X / k, screen.WorkingArea.Y / k, screen.WorkingArea.Width / k, screen.WorkingArea.Height / k);
            double w = Math.Min(460, wa.Width * 0.33), h = Math.Clamp(w / Math.Max(0.5, _natural), 150, 420);
            if (_isAudio) { w = 430; h = 150; } var to = (_isAudio ? null : SavedPipBounds(wa)) ?? new Rect(wa.Right - w - 20, wa.Bottom - h - 20, w, h); // where you left it last time
            Width = to.Width; Height = to.Height;
            Position = new PixelPoint((int)(to.X * k), (int)(to.Y * k));
            Float(!_isAudio || PlayerMore.Value.MusicWindowOnTop); _pipAudio = _isAudio;
        }
        FillSmall(); _flashCard.IsVisible = false;
        _bigPlay.IsVisible = false;
        ShowControls();
        UpdatePlayState();
    }

    void Float(bool on) { Topmost = on; if (!MacApp.Headless && TryGetPlatformHandle() is Avalonia.Platform.IMacOSTopLevelPlatformHandle { NSWindow: not 0 } h) Native.arc_window_float(h.NSWindow, on ? 1 : 0); }

    /// <summary>Closed as picture in picture: next time the player opens at its normal size.</summary>
    protected override void OnClosing(WindowClosingEventArgs e)
    {
        RememberPipBounds();
        if (_mode == "pip" && _restore is { } r) { _mode = "window"; Width = r.W; Height = r.H; Position = r.At; }
        base.OnClosing(e);
    }

    // ───────── open, drop, keys ─────────

    async void OpenDialog()
    {
        var files = await Pick.Files(this, "Play videos or music", "Videos and music", many: true, PlayerEngine.Pickable);
        if (files.Count > 0) await OpenOrQueue(files);
    }

    void OnDrop(object? sender, DragEventArgs e)
    {
        var files = (e.DataTransfer.TryGetFiles() ?? []).Select(Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath).OfType<string>().ToList();
        if (files.Count == 0) return;
        e.Handled = true;
        _ = OpenOrQueue(files);
    }

    // ───────── Now Playing and the media keys ─────────

    string _trackTitle = "", _trackArtist = "", _trackAlbum = "";
    static PlayerWindow? _keysFor;

    void NewTrack(string path) { _trackTitle = _isAudio ? Links.Name(path) : DisplayName(path); _trackArtist = _trackAlbum = ""; }

    /// <summary>The song's own title, artist and album, once VLC has read them.</summary>
    void ReadTags()
    {
        if (_media is not { } m || !_isAudio) return;
        string Of(MetadataType t) => m.Meta(t)?.Trim() ?? ""; if (IsLink) { _trackArtist = Of(MetadataType.NowPlaying); if (_trackArtist.Length > 0) { _sub.Text = _trackArtist; _sub.IsVisible = true; } ShowTrack(); return; }
        if (Of(MetadataType.Title) is { Length: > 0 } title && !title.Equals(Path.GetFileName(_list[_index]), StringComparison.OrdinalIgnoreCase)) _trackTitle = title;
        _trackArtist = Of(MetadataType.Artist); _trackAlbum = Of(MetadataType.Album);
        _title.Text = _trackTitle;
        var by = string.Join(" · ", new[] { _trackArtist, _trackAlbum }.Where(t => t.Length > 0));
        if (by.Length > 0) { _sub.Text = by; _sub.IsVisible = true; }
        ShowTrack(); if (SmallShown) FillSmall();
    }

    /// <summary>Tells macOS what plays, where it is and how fast. Only when something changes: it counts on by itself.</summary>
    unsafe void ShowTrack()
    {
        if (Mac.Quiet || _mp is not { } mp || _media is null || _list.Count == 0 || _closed) return;
        _keysFor = this;
        int state = mp.State is VLCState.Ended or VLCState.Stopped or VLCState.Error ? 0 : mp.IsPlaying ? 1 : 2;
        byte[]? art = null;
        if (_poster.Source is Bitmap b && _isAudio) { using var m = new MemoryStream(); b.Save(m); art = m.ToArray(); }
        fixed (byte* p = art) Native.arc_now_playing(&MediaKey, _trackTitle, _trackArtist, _trackAlbum, Math.Max(0, mp.Length) / 1000.0, Math.Max(0, mp.Time) / 1000.0, mp.Rate, state, _isAudio ? 1 : 0, p, art?.Length ?? 0);
    }

    DispatcherTimer? _trackSoon;
    /// <summary>After a jump, once VLC is there.</summary>
    void TrackSoon()
    {
        if (Mac.Quiet) return;
        if (_trackSoon is null) { _trackSoon = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) }; _trackSoon.Tick += (_, _) => { _trackSoon.Stop(); ShowTrack(); }; }
        _trackSoon.Stop(); _trackSoon.Start();
    }

    [System.Runtime.InteropServices.UnmanagedCallersOnly]
    static void MediaKey(int what, double value) => Dispatcher.UIThread.Post(() => _keysFor?.OnMediaKey(what, value));

    internal void OnMediaKey(int what, double value)
    {
        if (_mp is null || _closed) return;
        switch (what)
        {
            case 0: if (!_mp.IsPlaying) TogglePlay(); break;
            case 1: if (_mp.IsPlaying) TogglePlay(); break;
            case 2: TogglePlay(); break;
            case 3: Step(1); break;
            case 4: Step(-1); break;
            case 5: SkipBy(value); break;
            case 6: if (_mp.Length > 0) SeekTo(value * 1000 / _mp.Length); break;
        }
    }

    // ───────── for the off-screen checks ─────────

    internal MediaPlayer? Engine => _mp;
    internal VideoScreen? Shown => _screen;
    internal bool ControlsShown => _controlsShown;
    internal string Mode => _mode;
    internal IReadOnlyList<string> Playing => _list;
    internal string? Now => _list.Count > 0 ? _list[_index] : null;
    internal bool PollRuns => _secondTimer.IsEnabled || _poll.IsEnabled || _previewTimer.IsEnabled || _hide.IsEnabled;

    // ───────── shut down ─────────

    void Shutdown()
    {
        if (_keysFor == this) { _keysFor = null; if (!Mac.Quiet) Native.arc_now_playing_end(); }
        _paint.Stop(); _poll.Stop(); _hide.Stop(); _previewTimer.Stop(); _pvWait.Stop(); _pauseSoon?.Stop(); _abTimer.Stop(); _secondTimer.Stop(); _finding?.Cancel();
        RememberPosition();
        if (_saveSoon.IsEnabled) { _saveSoon.Stop(); _save(); }
        KeepAwake(false);
        _clickTimer?.Stop();
        _closed = true;
        ShutdownExtras();
        ShutdownCast();
        var mp = _mp; var pv = _pv; var screen = _screen; var pvScreen = _pvScreen; var media = _media; var pvMedia = _pvMedia;
        var ownEngine = _ownVlc ? _vlc : null;
        // Stopping VLC can take a moment: it happens after everything already queued, off the UI thread.
        Vlc(() =>
        {
            try { mp?.Stop(); pv?.Stop(); } catch { }
            try { mp?.Dispose(); pv?.Dispose(); media?.Dispose(); pvMedia?.Dispose(); } catch { }
            screen?.Dispose(); pvScreen?.Dispose();
            try { PlayerEngine.Dispose(ownEngine); } catch { }
        });
        lock (_queueGate) lock (Cleanups) { Cleanups.RemoveAll(t => t.IsCompleted); Cleanups.Add(_queue); }
        _mp = _pv = null; _screen = _pvScreen = null;
    }

    /// <summary>Episode 2 before episode 10.</summary>
    static readonly StringComparer NaturalOrder = StringComparer.Create(CultureInfo.CurrentCulture, CompareOptions.IgnoreCase | CompareOptions.NumericOrdering);
}
