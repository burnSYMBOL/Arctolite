using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;
using Arctolite.Core.Apps.Player;
using Arctolite.Core.Settings;
using Arctolite.Platform;
using Arctolite.Services;
using Arctolite.UI.Apps;
using LibVLCSharp.Shared;
using MediaPlayer = LibVLCSharp.Shared.MediaPlayer;
using VlcMedia = LibVLCSharp.Shared.Media;

namespace Arctolite.UI.Player;

/// <summary>
/// Arctolite Player: a simple, touch-first player for every video and music format VLC plays. Huge play/pause and skip
/// buttons, a seek bar that shows a picture of where you're dragging, repeat (one video or a whole folder),
/// subtitles, picture-in-picture, volume, speed, aspect ratio and pinch-to-zoom to fill the screen.
/// The other parts of this class (PlayerWindow.*.cs): resume, touch gestures, chapters, subtitle look and download,
/// sound (delay, equalizer, night mode), playlist and Up next, picture adjustments, and skip intro.
/// </summary>
public sealed partial class PlayerWindow : Window
{
    public const string AppId = "Arctolite.Player";
    public static Action<IntPtr>? ApplyIdentity { get; set; }
    public static ImageSource? WindowIcon { get; set; }
    static readonly List<PlayerWindow> Open_ = new();

    readonly PlayerSettings _s;
    readonly Action _save;
    readonly Grid _root = new() { Background = Brushes.Black };
    readonly Canvas _host = new() { ClipToBounds = true, Background = Brushes.Black };
    readonly Image _video = new() { Stretch = Stretch.Fill };
    readonly Image _poster = new() { Stretch = Stretch.Uniform, Visibility = Visibility.Collapsed };
    readonly ScaleTransform _zoomT = new(1, 1);
    readonly TranslateTransform _panT = new();
    readonly Grid _overlay = new();
    readonly Border _top, _bottom, _pipBar;
    readonly GlassButton _bigPlay, _play, _loop, _speed, _aspect, _mute, _full, _pip, _cc, _audio, _prev, _next, _chaptersBtn, _playlistBtn, _moreBtn;
    readonly SeekBar _seek = new();
    readonly TextBlock _cur, _total, _title, _sub, _status, _flash;
    readonly GlassSlider _volume;
    readonly Border _preview;
    readonly Image _previewImg = new() { Stretch = Stretch.UniformToFill };
    readonly TextBlock _previewTime;
    readonly Grid _menuLayer = new() { Visibility = Visibility.Collapsed, Background = Brushes.Transparent };
    readonly Canvas _menuCanvas = new();
    readonly DispatcherTimer _poll = new() { Interval = TimeSpan.FromMilliseconds(250) };
    readonly DispatcherTimer _hide = new() { Interval = TimeSpan.FromSeconds(5) };
    long _lastMouseMoveAt;
    readonly SheetHost _sheets = new() { Surface = Theme.Surface };
    GlassButton _back = null!, _fwd = null!;
    bool _muted, _touchMode;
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
    static int _awakeWindows;
    bool _keepingAwake;
    readonly List<string> _pendingSubs = new();
    int _errorsInARow;

    LibVLC? _vlc;
    MediaPlayer? _mp, _pv;
    VideoFrames? _frames, _pvFrames;
    VlcMedia? _media, _pvMedia;
    readonly List<string> _list = new();
    int _index;
    bool _isAudio, _pvReady, _controlsShown = true;
    double _zoom = 1;
    double? _previewWanted;
    long _previewFrameAt;
    DateTime _previewAskedAt;
    string _mode = "window"; // window | full | pip
    Rect _restoreBounds;
    bool _pipFromFull;
    PlayerAspect _aspectMode;

    /// <param name="save">Apply and save settings.</param>
    /// <param name="saveQuietly">Save only (play positions): never re-applies the launcher's settings.</param>
    public static PlayerWindow OpenNew(PlayerSettings s, Action save, Action saveQuietly, IReadOnlyList<string> files)
    {
        var w = new PlayerWindow(s, save, saveQuietly, files);
        w.Show();
        w.Activate();
        return w;
    }

    public static bool IsPlayerWindow(IntPtr hwnd) => Open_.Any(w => new WindowInteropHelper(w).Handle == hwnd);

    readonly Action _saveQuietly;
    string? _currentKey;          // the file the playing position belongs to (set once it's really playing)
    long _savedAt = -1;
    long _reopenAt;               // reopening for a repeat change: back to this spot, no message
    bool _pauseOnPlay;
    // 3.19: the audio output was let go while paused and unseen (AudioIdle): the spot, length and speed to reopen at.
    long _releasedAt = -1, _releasedLen;
    float _releasedRate = 1;
    bool _restoring, _reopenStartPaused;
    long _reopenStartMs;
    Platform.AudioIdle? _audioIdle;
    readonly List<string> _runtimeSubs = new();
    string? _loadedPath;

    PlayerWindow(PlayerSettings s, Action save, Action saveQuietly, IReadOnlyList<string> files)
    {
        _s = s;
        _save = save;
        _saveQuietly = saveQuietly;
        _aspectMode = s.Aspect;
        Title = "Arctolite Player";
        WindowStyle = WindowStyle.None; // our own controls only (no Windows title bar or caption buttons)
        ResizeMode = ResizeMode.CanResize;
        Background = Brushes.Black;
        AllowDrop = true;
        FontFamily = Theme.UiFont;
        if ((WindowIcon ?? AppIcons.Window("Player")) is { } icon) Icon = icon;
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 0, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(0), UseAeroCaptionButtons = false });
        Stylus.SetIsPressAndHoldEnabled(this, false);
        var wa = SystemParameters.WorkArea;
        Left = wa.Left; Top = wa.Top; Width = wa.Width; Height = wa.Height; // fills the screen above the taskbar
        Content = _root;

        // ── picture ──
        _video.RenderTransformOrigin = new Point(0.5, 0.5);
        _video.RenderTransform = new TransformGroup { Children = { _rotT, _zoomT, _panT } };
        RenderOptions.SetBitmapScalingMode(_video, BitmapScalingMode.Linear);
        _host.Children.Add(_video);
        _root.Children.Add(_host);
        _poster.Margin = new Thickness(80, 80, 80, 200);
        _poster.IsHitTestVisible = false;
        _root.Children.Add(_poster);
        _host.IsManipulationEnabled = true;
        _host.SizeChanged += (_, _) => LayoutVideo();
        _dim.IsHitTestVisible = false;
        _root.Children.Add(_dim); // software dimming when the screen's own brightness can't be changed

        // ── top bar: title and close ──
        _title = Ui.Text("Arctolite Player", 20, Brushes.White, FontWeights.SemiBold);
        _title.TextTrimming = TextTrimming.CharacterEllipsis;
        _sub = Ui.Text("", 13, new SolidColorBrush(Color.FromArgb(0xC0, 0xFF, 0xFF, 0xFF)));
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
        titles.Children.Add(_title);
        titles.Children.Add(_sub);
        var topRow = new DockPanel();
        // Full screen, minimize, maximize and close.
        var winButtons = _winButtons = new WindowButtons(this, ToggleFullScreen, () => _mode == "full", 46);
        WindowButtons.KeepAboveTaskbarWhileActive(this, () => _mode == "full");
        winButtons.SetForeground(Brushes.White);
        DockPanel.SetDock(winButtons, Dock.Right);
        topRow.Children.Add(winButtons);
        WindowButtons.EnableDrag(topRow, this, () => _mode == "window");
        topRow.Background = Brushes.Transparent;
        var gear = Btn(Glyph.Settings, "Player settings", () => _ = ShowSettings(), 52);
        gear.Margin = new Thickness(0, 0, 10, 0);
        DockPanel.SetDock(gear, Dock.Right);
        topRow.Children.Add(gear);
        var homeBtn = Btn(Glyph.Home, "Home: Continue watching and library", ToggleHome, 52);
        homeBtn.Margin = new Thickness(0, 0, 10, 0);
        DockPanel.SetDock(homeBtn, Dock.Right);
        topRow.Children.Add(homeBtn);
        var open = Btn("", "Open a video or song", () => OpenDialog(), 52);
        open.Margin = new Thickness(0, 0, 10, 0);
        DockPanel.SetDock(open, Dock.Right);
        topRow.Children.Add(open);
        topRow.Children.Add(titles);
        _top = new Border
        {
            Child = topRow, Padding = new Thickness(24, 18, 20, 40), VerticalAlignment = VerticalAlignment.Top,
            Background = new LinearGradientBrush(Color.FromArgb(0xA0, 0, 0, 0), Color.FromArgb(0, 0, 0, 0), 90),
        };
        _overlay.Children.Add(_top);

        // ── big button in the middle: only "Play again" at the end (a paused video stays clear; the bar has Play) ──
        _bigPlay = Btn("", "Play", TogglePlay, 120);
        _bigPlay.HorizontalAlignment = HorizontalAlignment.Center;
        _bigPlay.VerticalAlignment = VerticalAlignment.Center;
        _overlay.Children.Add(_bigPlay);
        // A brief play / pause cue when it toggles: fades away by itself and never takes a tap.
        _toggleCueGlyph = Ui.Icon("", 40, Brushes.White);
        _toggleCueGlyph.HorizontalAlignment = HorizontalAlignment.Center;
        _toggleCueGlyph.VerticalAlignment = VerticalAlignment.Center;
        _toggleCue = new Border
        {
            Width = 96, Height = 96, CornerRadius = new CornerRadius(48), Child = _toggleCueGlyph,
            Background = new SolidColorBrush(Color.FromArgb(0x70, 0, 0, 0)),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false, Opacity = 0, Visibility = Visibility.Collapsed,
        };
        _overlay.Children.Add(_toggleCue);

        // ── bottom bar: seek, time, big buttons ──
        _cur = Ui.Text("0:00", 15, Brushes.White, FontWeights.SemiBold);
        _total = Ui.Text("0:00", 15, Brushes.White, FontWeights.SemiBold);
        _cur.Width = _total.Width = 76;
        _cur.VerticalAlignment = _total.VerticalAlignment = VerticalAlignment.Center;
        _total.TextAlignment = TextAlignment.Right;
        var seekRow = new DockPanel();
        DockPanel.SetDock(_cur, Dock.Left);
        DockPanel.SetDock(_total, Dock.Right);
        seekRow.Children.Add(_cur);
        seekRow.Children.Add(_total);
        _seek.Margin = new Thickness(8, 0, 8, 0);
        seekRow.Children.Add(_seek);

        _prev = Btn("", "Previous", () => Step(-1));
        var back = _back = TextBtn("‹ 10", "Back 10 seconds", () => SkipBy(-_s.SkipSeconds));
        _play = Btn("", "Play", TogglePlay, 80);
        var fwd = _fwd = TextBtn("10 ›", "Forward 10 seconds", () => SkipBy(_s.SkipSeconds));
        _next = Btn("", "Next", () => Step(1));
        var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var b in new FrameworkElement[] { _prev, back, _play, fwd, _next }) { b.Margin = new Thickness(0, 0, 12, 0); left.Children.Add(b); }

        _loop = TextBtn("", "Repeat", CycleLoop, glyph: "");
        _speed = TextBtn("1×", "Speed", ShowSpeedMenu);
        _cc = Btn("", "Subtitles", ShowSubtitleMenu);
        _audio = Btn("", "Audio track", ShowAudioMenu);
        _aspect = TextBtn("Fit", "Picture size", ShowAspectMenu, glyph: "");
        _pip = Btn("", "Picture in picture", TogglePip);
        _mute = Btn(Glyph.Volume, "Mute", ToggleMute);
        _volume = new GlassSlider(0, 125, s.Volume, 1) { Width = 150, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 12, 0) };
        AutomationProperties.SetName(_volume, "Volume");
        _volume.ValueChanged += v => { _muted = false; if (_mp is not null) _mp.Volume = (int)v; _s.Volume = (int)v; _saveSoon.Stop(); _saveSoon.Start(); UpdateMuteGlyph(); };
        _full = Btn("", "Full screen", ToggleFullScreen);
        _chaptersBtn = Btn("\uE8EC", "Chapters", ShowChaptersMenu);
        _chaptersBtn.Visibility = Visibility.Collapsed; // only for videos that have chapters
        _playlistBtn = Btn("\uE8FD", "Playlist and Up next", () => _ = ShowPlaylist());
        _moreBtn = Btn(Glyph.More, "More: delays, equalizer, picture, intro", ShowMoreMenu);
        BuildTools();
        BuildCast();
        var right = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        foreach (var b in new FrameworkElement[] { _chaptersBtn, _playlistBtn, _loop, _speed, _cc, _audio, _aspect, _toolsBtn, _castBtn, _moreBtn, _pip, _mute, _volume, _full }) { b.Margin = new Thickness(b.Margin.Left, 4, b == _volume ? 12 : 8, 4); right.Children.Add(b); }

        var buttons = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
        DockPanel.SetDock(left, Dock.Left);
        buttons.Children.Add(left);
        buttons.Children.Add(right);
        var barStack = new StackPanel();
        barStack.Children.Add(seekRow);
        barStack.Children.Add(buttons);
        _bottom = new Border
        {
            Child = barStack, Padding = new Thickness(20, 8, 20, 14), Margin = new Thickness(24, 0, 24, 24), VerticalAlignment = VerticalAlignment.Bottom,
            CornerRadius = new CornerRadius(30), Background = new SolidColorBrush(Color.FromArgb(0xB8, 0x16, 0x18, 0x1E)), BorderBrush = LiquidBrushes.Rim, BorderThickness = new Thickness(1),
            MaxWidth = 1500,
        };
        _overlay.Children.Add(_bottom);

        // ── seek preview: a picture of the moment you're dragging to ──
        _previewTime = Ui.Text("", 16, Brushes.White, FontWeights.SemiBold);
        _previewTime.HorizontalAlignment = HorizontalAlignment.Center;
        _previewTime.Margin = new Thickness(0, 6, 0, 0);
        var pvStack = new StackPanel();
        var pvFrame = new Border { Width = 288, Height = 162, CornerRadius = new CornerRadius(14), ClipToBounds = true, Background = Brushes.Black, Child = _previewImg };
        pvStack.Children.Add(pvFrame);
        pvStack.Children.Add(_previewTime);
        _preview = new Border
        {
            Child = pvStack, Padding = new Thickness(6), CornerRadius = new CornerRadius(18), Background = new SolidColorBrush(Color.FromArgb(0xE0, 0x10, 0x12, 0x16)),
            BorderBrush = LiquidBrushes.Rim, BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom,
            Visibility = Visibility.Collapsed, IsHitTestVisible = false,
        };
        _overlay.Children.Add(_preview);

        // ── picture-in-picture mini controls ──
        var pipRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        var pipPlay = Btn("", "Play or pause", TogglePlay, 48);
        _pipPlay = pipPlay;
        var pipBack = Btn("", "Back to full size", TogglePip, 48);
        var pipClose = Btn(Glyph.Close, "Close", Close, 48);
        var pipRew = Btn("\uED3C", "Back 10 seconds", () => SkipBy(-10), 48);
        var pipFwd = Btn("\uED3D", "Forward 10 seconds", () => SkipBy(10), 48);
        foreach (var b in new[] { pipBack, pipRew, pipPlay, pipFwd, pipClose }) { b.Margin = new Thickness(6); pipRow.Children.Add(b); }
        _pipBar = new Border { Child = pipRow, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 10), Visibility = Visibility.Collapsed };
        _overlay.Children.Add(_pipBar);

        _status = Ui.Text("", 18, Brushes.White, FontWeights.SemiBold, wrap: true);
        _status.HorizontalAlignment = HorizontalAlignment.Center;
        _status.VerticalAlignment = VerticalAlignment.Center;
        _status.TextAlignment = TextAlignment.Center;
        _status.Margin = new Thickness(40, 0, 40, 180);
        _status.IsHitTestVisible = false;
        _flash = Ui.Text("", 28, Brushes.White, FontWeights.SemiBold);
        _flash.HorizontalAlignment = HorizontalAlignment.Center;
        _flash.VerticalAlignment = VerticalAlignment.Center;
        _flash.Opacity = 0;
        _flash.Visibility = Visibility.Hidden; // 3.21.1: only drawn while it shows
        DpiChanged += (_, _) => RecacheForDpi(); // 3.21.2
        _flash.IsHitTestVisible = false;
        _flash.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 12, ShadowDepth = 0, Opacity = 0.8 };
        _root.Children.Add(_gestureLayer);
        BuildHome();
        _root.Children.Add(_home);
        _root.Children.Add(_overlay);
        _root.Children.Add(_status);
        _root.Children.Add(_flash);
        Loaded += (_, _) => ApplyFrameRate(); // 3.22: the counter, if it's on
        BuildFloatingCards();
        _menuLayer.Children.Add(_menuCanvas);
        _menuLayer.MouseDown += (_, e) => { if (e.OriginalSource == _menuLayer || e.OriginalSource == _menuCanvas) CloseMenu(); };
        _root.Children.Add(_castCard);
        _root.Children.Add(_toast);
        _root.Children.Add(_menuLayer);
        _root.Children.Add(_sheets);

        // ── input ──
        _seek.DragStarted += ShowControls;
        _seek.Previewing += f => ShowPreview(f);
        _seek.Seeked += SeekTo;
        _host.ManipulationStarting += (_, e) => { e.ManipulationContainer = _host; e.Mode = ManipulationModes.All; };
        _host.ManipulationStarted += OnTouchStarted;
        _host.ManipulationDelta += OnPinch;
        _host.ManipulationCompleted += OnTouchDone;
        _host.PreviewTouchDown += OnHostTouchDown;
        _host.PreviewTouchUp += OnHostTouchUp;
        _holdTimer.Tick += (_, _) => OnHoldTick();
        _skipTapTimer.Tick += (_, _) => { _skipTapTimer.Stop(); HideSkipRipple(); };
        _host.MouseLeftButtonDown += OnVideoClick;
        _host.MouseWheel += (_, e) =>
        {
            e.Handled = true;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) { ZoomBy(e.Delta > 0 ? 1.1 : 1 / 1.1); return; } // touchpad pinch arrives as Ctrl + wheel
            SetVolume(_volume.Value + (e.Delta > 0 ? 5 : -5));
            Flash($"Volume {(int)_volume.Value}%");
        };
        // Only a real move of the mouse shows the controls (WPF also reports "moves" when things change under a
        // resting pointer, which would keep the controls from ever fading).
        MouseMove += (_, e) =>
        {
            if (Ui.FromTouch(e)) return;
            var p = e.GetPosition(this);
            if (!double.IsNaN(_lastMouse.X) && (p - _lastMouse).Length < 3) return;
            _lastMouse = p;
            _lastMouseMoveAt = Environment.TickCount64;
            _touchMode = false;
            ShowControls();
        };
        PreviewTouchDown += (_, _) => _touchMode = true;
        PreviewKeyDown += OnKey;
        Arctolite.UI.Apps.AppCommands.Register(this, "player", (Core.Apps.Edges.AppCommandIds.SeekForward, () => SkipBy(10)), (Core.Apps.Edges.AppCommandIds.SeekBack, () => SkipBy(-10)),
            (Core.Apps.Edges.AppCommandIds.TrackNext, () => Step(1)), (Core.Apps.Edges.AppCommandIds.TrackPrevious, () => Step(-1)), (Core.Apps.Edges.AppCommandIds.PlayPause, TogglePlay)); // edge swipes
        Drop += OnDrop;
        _poll.Tick += (_, _) => Poll();
        _hide.Tick += (_, _) => { _hide.Stop(); HideControls(); };
        _previewTimer.Tick += (_, _) => PreviewTick();
        _saveSoon.Tick += (_, _) => { _saveSoon.Stop(); _save(); };
        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            if (ApplyIdentity is { } apply) apply(h); else AppIdentity.ApplyToWindow(h, AppId, "Arctolite Player", "--player");
            // Windows' media controls: Now Playing (widget and Arctolite Center), the volume flyout and media keys.
            _session = new PlayerMediaSession(h);
            _session.PlayPressed += () => { if (_mp is not null && !_mp.IsPlaying) TogglePlay(); };
            _session.PausePressed += () => { if (_mp is not null && _mp.IsPlaying) TogglePlay(); };
            _session.StopPressed += () => { if (_mp is not null && _mp.IsPlaying) TogglePlay(); };
            _session.NextPressed += () => Step(1);
            _session.PreviousPressed += () => Step(-1);
        };
        Loaded += async (_, _) => await Start(files);
        Closed += (_, _) => Shutdown();
        // 3.19: paused for 5 s while the window can't be seen (and not casting): VLC lets go of the audio output; the
        // window reopens the file paused at the same spot the moment it's seen again (or plays from there at once when
        // play is pressed from the media keys or Arctolite Center).
        _audioIdle = new Platform.AudioIdle("Player", Dispatcher,
            playing: () => _mp?.IsPlaying == true,
            loaded: () => _mp is not null && _media is not null && _releasedAt < 0 && _mp.State == VLCState.Paused,
            kind: () => Platform.AudioIdle.KindOf(_list.Count > 0 && _index >= 0 && _index < _list.Count ? _list[_index] : null),
            release: ReleaseAudio,
            allowed: () => !Arctolite.UI.Seen.Presence.For(this).IsSeen && _cast is null);
        Arctolite.UI.Seen.Presence.For(this).Changed += (_, _) =>
        {
            if (_closed) return;
            if (Arctolite.UI.Seen.Presence.For(this).IsSeen && _releasedAt >= 0) RestoreReleased(play: false);
            _audioIdle?.Update();
        };
        SystemTheme.Hook();
        SystemTheme.Changed += ApplyLook;
        Closed += (_, _) => SystemTheme.Changed -= ApplyLook;
        Open_.Add(this);
        ApplyLook();
        UpdateLoopButton();
        UpdateAspectButton();
        ApplyPlayerSettings();
        ShowControls();
    }

    SolidColorBrush? CustomAccent => string.IsNullOrEmpty(_s.AccentColor) ? null : new SolidColorBrush(Theme.Parse(_s.AccentColor, Theme.Accent));

    /// <summary>Colours, skip length and auto-hide from the player's settings.</summary>
    void ApplyPlayerSettings()
    {
        var accent = CustomAccent;
        _seek.SetFill(accent ?? Theme.AccentBrush);
        _volume.SetFill(accent ?? Theme.AccentBrush);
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

    AppPalette _p = AppPalette.For(AppLook.Dark);
    AppLook Look => Looks.FromNumber(_s.Look);
    /// <summary>Menus and the seek preview: solid, in the look's colours.</summary>
    Brush _menuFill = new SolidColorBrush(Color.FromRgb(0x1A, 0x1C, 0x22));

    /// <summary>
    /// The look of the controls, menus and panels. The video itself always sits on black; the control bar is a dark
    /// (or light) shade over the picture, menus are solid.
    /// </summary>
    void ApplyLook()
    {
        _p = AppPalette.For(Look);
        Brush bar = _p.Look switch
        {
            AppLook.Light => new SolidColorBrush(Color.FromArgb(0xE8, 0xF7, 0xF7, 0xFA)),
            AppLook.Oled => new SolidColorBrush(Color.FromArgb(0xE8, 0, 0, 0)),
            _ => new SolidColorBrush(Color.FromArgb(0xD8, 0x16, 0x18, 0x1E)),
        };
        _menuFill = _p.Look switch
        {
            AppLook.Light => new SolidColorBrush(Colors.White),
            AppLook.Oled => new SolidColorBrush(Color.FromRgb(0x0A, 0x0A, 0x0C)),
            _ => new SolidColorBrush(Color.FromRgb(0x1A, 0x1C, 0x22)),
        };
        _bottom.Background = bar;
        _preview.Background = _menuFill;
        _previewTime.Foreground = _p.Text;
        Recolor(_bottom);
        if (HomeShown) ApplyHomeLook();
    }

    /// <summary>Buttons and labels on a bar in the look's text colour (accent buttons keep theirs).</summary>
    void Recolor(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is GlassButton b) { if (!b.IsAccent) b.SetForeground(_p.Text); continue; }
            if (child is TextBlock t) t.Foreground = ReferenceEquals(t, _cur) || ReferenceEquals(t, _total) ? _p.SubText : _p.Text;
            Recolor(child);
        }
    }

    void SetLook(AppLook look)
    {
        _s.Look = (int)look;
        _saveQuietly();
        foreach (var w in Open_) w.ApplyLook();
    }

    static GlassButton Btn(string glyph, string name, Action act, double size = 56, bool accent = false)
    {
        var b = new GlassButton(glyph, null, circle: true, glyphSize: size * 0.36, accent: accent) { Width = size, Height = size, MinWidth = size, MinHeight = size };
        AutomationProperties.SetName(b, name);
        b.ToolTip = name;
        b.Click += act;
        return b;
    }

    static GlassButton TextBtn(string text, string name, Action act, string? glyph = null)
    {
        var b = new GlassButton(glyph, text.Length == 0 ? null : text, glyphSize: 18) { MinHeight = 56, MinWidth = 56, Padding = new Thickness(16, 0, 16, 0) };
        AutomationProperties.SetName(b, name);
        b.ToolTip = name;
        b.Click += act;
        return b;
    }

    // ───────── start, open, play ─────────

    async Task Start(IReadOnlyList<string> files)
    {
        _status.Text = "Getting the player ready…";
        try
        {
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
        _status.Text = "";
        CreatePlayers();
        _poll.Start();
        // Full screen by default (covering the taskbar), unless the user left it last time.
        if (WindowButtons.StartsFullScreen("player") && _mode == "window") ToggleFullScreen(remember: false);
        if (files.Count > 0) Open(files);
        else { _status.Text = "Drop a video or song here, or tap Open."; ShowHome(); }
    }

    public void Open(IReadOnlyList<string> files)
    {
        var real = ExpandPlaylists(files).Where(File.Exists).ToList();
        var media = real.Where(f => !PlayerEngine.IsSubtitle(f)).ToList();
        var subs = real.Where(PlayerEngine.IsSubtitle).ToList();
        if (media.Count == 0)
        {
            foreach (var s in subs) AddSubtitle(s);
            return;
        }
        _pendingSubs.Clear();
        _pendingSubs.AddRange(subs); // dropped or opened together with the video: attach them to it
        // 3.21.6: a file you open always plays (and picks up where you stopped). Nothing from before may pause it: an
        // idle release waiting to be restored paused, a reopen's "start paused", or the double-click's own second
        // click or tap landing on the video as the window appears (a tap on the video pauses since 3.21.5).
        _openedAt = Environment.TickCount64;
        _toggledAt = 0;
        _tapTimer?.Stop();
        _clickTimer?.Stop();
        _pauseOnPlay = false;
        _reopenAt = 0;
        _reopenStartMs = 0;
        _reopenStartPaused = false;
        if (_releasedAt >= 0) { _releasedAt = -1; _audioIdle?.Reset(); }
        _list.Clear();
        _index = 0;
        if (media.Count > 1) _list.AddRange(media);
        else
        {
            // One file: its folder becomes the playlist (for next / previous and "repeat folder").
            var first = media[0];
            try
            {
                var folder = Path.GetDirectoryName(first)!;
                _list.AddRange(Directory.EnumerateFiles(folder).Where(PlayerEngine.IsMedia).OrderBy(f => f, new NaturalOrder()));
            }
            catch { }
            if (!_list.Contains(first, StringComparer.OrdinalIgnoreCase)) _list.Insert(0, first);
            _index = _list.FindIndex(f => string.Equals(f, first, StringComparison.OrdinalIgnoreCase));
        }
        Load();
    }

    /// <summary>
    /// Makes the main player for the current engine, with its picture and events. Every event checks it still
    /// belongs to the current player (the engine can be rebuilt while the window is open), and VLC raises events on
    /// its own threads, so all of them hop to the UI thread first.
    /// </summary>
    void CreatePlayers()
    {
        if (_vlc is null) return;
        var mp = new MediaPlayer(_vlc) { Volume = _s.Volume };
        var frames = new VideoFrames(mp, Dispatcher, VideoFrames.ScreenMaxWidth()); // 3.21.5: no wider than the widest screen
        _mp = mp;
        _frames = frames;
        frames.SizeChanged += () => { if (!ReferenceEquals(frames, _frames)) return; _video.Source = frames.Bitmap; ReadAspect(); };
        frames.Frame += () => { if (_poster.Visibility == Visibility.Visible && !_isAudio) _poster.Visibility = Visibility.Collapsed; };
        void On(Action a) => Dispatcher.BeginInvoke(() => { if (ReferenceEquals(mp, _mp)) a(); });
        mp.Playing += (_, _) => On(() => { UpdatePlayState(); ReadAspect(); ApplyAudio(); OnPlayingExtras(); });
        mp.Paused += (_, _) => On(UpdatePlayState);
        mp.Stopped += (_, _) => On(UpdatePlayState);
        mp.EndReached += (_, _) => On(OnEnded);
        mp.EncounteredError += (_, _) => On(OnError);
        mp.Vout += (_, e) => { if (e.Count > 0) On(ApplyVideoAdjust); }; // the picture filters belong to the video output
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
            var pv = _pv; var frames = _pvFrames; var m = _pvMedia;
            _pv = null; _pvFrames = null; _pvMedia = null; _pvReady = false;
            if (pv is not null) Vlc(() => { pv.Stop(); pv.Dispose(); m?.Dispose(); frames?.Dispose(); });
            return;
        }
        if (_pv is not null) return;
        // Silent through ":no-audio" on its media. (Never mute it: VLC's Windows audio mutes the whole app's sound
        // session, which silenced the real player.)
        _pv = new MediaPlayer(_vlc);
        _pvFrames = new VideoFrames(_pv, Dispatcher, 480);
        var f = _pvFrames;
        f.SizeChanged += () => _previewImg.Source = f.Bitmap;
        _pv.EndReached += (_, _) => Dispatcher.BeginInvoke(() => { var m = _pvMedia; if (m is null) return; _pvReady = false; Vlc(() => { _pv?.Stop(); _pv?.Play(m); }); });
        _pv.Playing += (_, _) => Dispatcher.BeginInvoke(() => { if (_pv is not null && !_pvReady) { _pvReady = true; Vlc(() => _pv?.SetPause(true)); } });
    }

    void Load(bool show = true)
    {
        if (_vlc is null || _mp is null || _list.Count == 0) return;
        RememberPosition(); // switching files: keep the spot in the one we're leaving
        if (!_restoring && _releasedAt >= 0) { _releasedAt = -1; _audioIdle?.Reset(); } // another file (the spot was saved when it was let go)
        _index = (_index % _list.Count + _list.Count) % _list.Count;
        var path = _list[_index];
        _isAudio = PlayerEngine.IsAudio(path);
        HideHome(resume: false);
        DetectEpisode(path);
        if (_isAudio) _video.Source = null; // music: no leftover picture from the last video
        var old = _media;
        _media = new VlcMedia(_vlc, path, FromType.FromPath);
        if (_s.Loop == PlayerLoop.One && !_episodeMode) _media.AddOption(":input-repeat=65535"); // (episodes end, so the next one can follow) // seamless repeat (reopened when repeat changes)
        foreach (var o in MediaOptions()) _media.AddOption(o);
        if (_reopenStartMs > 0)
        {
            // 3.19: back from an idle release — start exactly at the spot (and paused, so not a sound plays).
            _media.AddOption(":start-time=" + (_reopenStartMs / 1000.0).ToString("0.###", CultureInfo.InvariantCulture));
            if (_reopenStartPaused) _media.AddOption(":start-paused");
            _reopenStartMs = 0;
            _reopenStartPaused = false;
        }
        _resumeAt = LookUpResume(path);
        _currentKey = null;
        _savedAt = -1;
        // Subtitles added while the last file played stay with it if this is the same file (repeat change).
        if (!string.Equals(path, _loadedPath, StringComparison.OrdinalIgnoreCase)) { _runtimeSubs.Clear(); NewFileState(); _spuDelayMs = SavedSubtitleDelay(path); } // another file: its own subtitles, delays, chapters
        _loadedPath = path;
        foreach (var sub in _pendingSubs.Distinct().ToList())
        {
            try { if (_media.AddSlave(MediaSlaveType.Subtitle, 4, new Uri(sub).AbsoluteUri) && !_runtimeSubs.Contains(sub)) _runtimeSubs.Add(sub); } catch { }
        }
        _pendingSubs.Clear();
        _status.Text = "";
        _title.Text = Path.GetFileNameWithoutExtension(path);
        _sub.Text = _list.Count > 1 ? $"{_index + 1} of {_list.Count} · {Path.GetFileName(Path.GetDirectoryName(path))}" : "";
        Title = _title.Text + " — Arctolite Player";
        _zoom = 1;
        _aspectMode = _s.Aspect;
        UpdateAspectButton();
        // Music: show the album art (or the file's picture) instead of a black screen. (Not when reopening after an idle
        // release: the same picture or last frame stays.)
        if (!_restoring)
        {
            _poster.Source = null;
            _poster.Visibility = Visibility.Visible;
            _ = Task.Run(() => { try { return Shell.GetImage(path, 720, iconOnly: false); } catch { return null; } })
                .ContinueWith(t => { if (_list.Count > 0 && _list[_index] == path) _poster.Source = t.Result; }, TaskScheduler.FromCurrentSynchronizationContext());
        }
        _prev.Opacity = _next.Opacity = _list.Count > 1 ? 1 : 0.45;
        UpdateNextButton(); // your Up next queue counts too
        _session?.SetTrack(path, _isAudio, _list.Count > 1);
        CastFollowsNewFile();
        var media = _media;
        Vlc(() => { _mp?.Play(media); old?.Dispose(); });

        // The preview player opens the same file, silently.
        EnsurePreview();
        if (_pv is not null && !_isAudio)
        {
            _pvReady = false;
            var oldPv = _pvMedia;
            _pvMedia = new VlcMedia(_vlc, path, FromType.FromPath, ":no-audio", ":no-spu", ":input-repeat=0");
            var pvm = _pvMedia;
            Vlc(() => { _pv?.Play(pvm); oldPv?.Dispose(); });
        }
        if (show) ShowControls(); else _quietUntil = DateTime.UtcNow.AddSeconds(3);
    }

    void OnEnded()
    {
        if (_mp is null) return;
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
        var name = _list.Count > 0 ? Path.GetFileName(_list[_index]) : "this file";
        _status.Text = $"Couldn't play {name}.";
        _errorsInARow++;
        bool more = _s.Loop == PlayerLoop.Folder ? _list.Count > 1 : _index < _list.Count - 1;
        if (more && _errorsInARow < _list.Count) { var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) }; t.Tick += (_, _) => { t.Stop(); Step(1); }; t.Start(); }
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
        _toggledAt = Environment.TickCount64; // 3.21.6: you chose play or pause (the open guard leaves it alone)
        if (_mp is null) { OpenDialog(); return; }
        if (_releasedAt >= 0) { RestoreReleased(play: true); ShowControls(); return; }
        if (_mp.State is VLCState.Ended or VLCState.Stopped or VLCState.Error) { Restart(); return; }
        Vlc(() => _mp?.Pause());
        ShowControls();
    }

    void SkipBy(double seconds, bool flash = true)
    {
        if (_releasedAt >= 0) { _releasedAt = Math.Clamp(_releasedAt + (long)(seconds * 1000), 1, Math.Max(1, _releasedLen - 500)); return; }
        if (_mp is null || _mp.Length <= 0) return;
        long t = Math.Clamp(_mp.Time + (long)(seconds * 1000), 0, Math.Max(0, _mp.Length - 500));
        _mp.Time = t;
        if (flash) Flash((seconds > 0 ? "› " : "‹ ") + Math.Abs(seconds) + " s");
        Poll();
    }

    void SeekTo(double fraction)
    {
        if (_releasedAt >= 0) { if (_releasedLen > 0) _releasedAt = Math.Max(1, (long)(Math.Clamp(fraction, 0, 0.999) * _releasedLen)); return; }
        if (_mp is null) return;
        long len = _mp.Length;
        if (len <= 0) return;
        if (_mp.State is VLCState.Ended or VLCState.Stopped)
        {
            var media = _media;
            Vlc(() => { if (!ReferenceEquals(media, _media)) return; _mp?.Stop(); _mp?.Play(media!); Thread.Sleep(150); if (_mp is not null) _mp.Position = (float)Math.Clamp(fraction, 0, 0.999); });
            return;
        }
        _mp.Position = (float)Math.Clamp(fraction, 0, 0.999);
        Poll();
    }

    string? _seekName;

    void Poll()
    {
        if (_mp is null || _releasedAt >= 0) return; // let go while paused: the labels keep the spot
        long len = _mp.Length, t = Math.Max(0, _mp.Time);
        _cur.Text = Fmt(t);
        if (_mp.IsPlaying && (DateTime.UtcNow - _lastPositionSave).TotalSeconds > 5) { _lastPositionSave = DateTime.UtcNow; RememberPosition(); }
        _total.Text = len > 0 ? Fmt(len) : "--:--";
        if (len > 0 && !_seek.IsDragging) _seek.Value = (double)t / len;
        var seekName = $"Seek: {Fmt(t)} of {Fmt(len)}";
        if (seekName != _seekName) { _seekName = seekName; AutomationProperties.SetName(_seek, seekName); } // (once a second, not 4×)
        PollExtras(t, len);
        if (_mp.IsPlaying) CheckWatched(t, len);
    }

    /// <summary>
    /// Remembers the spot (per file: its path, size and date, so a replaced file starts fresh). Not in the first
    /// 10 seconds or the last 5%. Saved quietly, only when it moved; the 500 most recent files are kept.
    /// </summary>
    void RememberPosition()
    {
        if (_releasedAt >= 0) return; // the player is stopped; the spot was saved when it was let go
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

    readonly Border _toggleCue;
    readonly TextBlock _toggleCueGlyph;
    bool? _cuePlaying;

    /// <summary>Shows the play or pause cue in the middle for a moment, then fades it out.</summary>
    void ShowToggleCue(bool playing)
    {
        _toggleCueGlyph.Text = playing ? "" : "";
        _toggleCue.Visibility = Visibility.Visible;
        _toggleCue.Opacity = 0.95;
        Anim.Fade(_toggleCue, 0, 420, () => { if (_toggleCue.Opacity < 0.05) _toggleCue.Visibility = Visibility.Collapsed; }, 250);
    }

    void UpdatePlayState()
    {
        if (_mp is null) return;
        // 3.19: the Stopped event of an idle release: it still looks (and is, to the user) paused.
        if (_releasedAt >= 0) { Platform.TimerResolution.Hold(this, false); _audioIdle?.Update(); UpdateVideoLoad(); return; }
        bool playing = _mp.IsPlaying;
        UpdateVideoLoad();
        // 3.19: VLC's 5 ms timer only while playing (it asked for it for the engine's whole life); the position poll
        // only while playing too (one last update when it stops).
        Platform.TimerResolution.Hold(this, playing);
        if (playing) { if (!_poll.IsEnabled) _poll.Start(); }
        else if (_poll.IsEnabled) { _poll.Stop(); Poll(); }
        _audioIdle?.Update();
        bool ended = _mp.State is VLCState.Ended or VLCState.Stopped;
        _session?.SetPlaying(playing ? true : ended ? null : false);
        string glyph = playing ? "" : ended ? "" : "";
        string name = playing ? "Pause" : ended ? "Play again" : "Play";
        foreach (var b in new[] { _play, _bigPlay, _pipPlay }) { b.GlyphText = glyph; AutomationProperties.SetName(b, name); b.ToolTip = name; }
        _bigPlay.Visibility = !ended || _mode == "pip" || HomeShown ? Visibility.Collapsed : Visibility.Visible;
        if (!ended && _mode != "pip" && !HomeShown && _cuePlaying is { } was && was != playing) ShowToggleCue(playing);
        _cuePlaying = ended ? null : playing;
        if (playing) RestartHideTimer();
        else if (DateTime.UtcNow > _quietUntil) ShowControls();
        if (playing && _currentKey is null && _list.Count > 0) _currentKey = _list[_index];
        if (!playing) RememberPosition();
        if (playing && _pauseOnPlay) { _pauseOnPlay = false; Vlc(() => _mp?.SetPause(true)); }
        // 3.21.6: a file you just opened came up paused without you pausing it: play it.
        else if (!playing && _mp.State == VLCState.Paused && Environment.TickCount64 - _openedAt < 5000 && _toggledAt < _openedAt && _cast is null)
        {
            Services.Log.Note("Player: an opened file came up paused; playing it");
            Vlc(() => _mp?.SetPause(false));
        }
        if (playing && _reopenAt > 0)
        {
            long back = _reopenAt;
            _reopenAt = 0;
            _resumeAt = 0;
            Vlc(() => { if (_mp is not null) _mp.Time = back; });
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
        KeepAwake((playing && !_isAudio) || _cast?.Dlna is not null); // casting to a TV: this PC serves the file
        if (playing && _cast?.Dlna is not null) { var mp = _mp; Vlc(() => mp.SetPause(true)); } // the TV plays it, not this window
    }

    [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint flags);

    /// <summary>The PC stays awake while any player window is playing a video.</summary>
    void KeepAwake(bool on)
    {
        if (on == _keepingAwake) return;
        _keepingAwake = on;
        _awakeWindows += on ? 1 : -1;
        SetThreadExecutionState(_awakeWindows > 0 ? 0x80000003u /* CONTINUOUS | SYSTEM | DISPLAY */ : 0x80000000u);
    }

    // ───────── seek preview ─────────

    void ShowPreview(double? fraction)
    {
        if (fraction is not { } f || _mp is null || _mp.Length <= 0)
        {
            _preview.Visibility = Visibility.Collapsed;
            _previewWanted = null;
            _previewTimer.Stop();
            return;
        }
        long t = Math.Max(0, Math.Min((long)(f * _mp.Length), _mp.Length - 1000)); // the very end would end the preview player
        _previewTime.Text = Fmt(t);
        bool picture = _pv is not null && !_isAudio;
        ((FrameworkElement)((StackPanel)_preview.Child).Children[0]).Visibility = picture ? Visibility.Visible : Visibility.Collapsed;
        _preview.Visibility = Visibility.Visible;
        // Above the finger, kept on screen.
        try
        {
            var p = _seek.TranslatePoint(new Point(f * _seek.ActualWidth, 0), _overlay);
            _preview.UpdateLayout();
            double w = Math.Max(120, _preview.ActualWidth);
            _preview.Margin = new Thickness(Math.Clamp(p.X - w / 2, 8, Math.Max(8, _overlay.ActualWidth - w - 8)), 0, 0, Math.Max(0, _overlay.ActualHeight - p.Y + 14));
        }
        catch { }
        if (!picture) return;
        _previewWanted = t;
        if (!_previewTimer.IsEnabled) _previewTimer.Start();
    }

    void PreviewTick()
    {
        if (_preview.Visibility != Visibility.Visible) { _previewTimer.Stop(); return; }
        if (_pv is null || _pvFrames is null || !_pvReady) return;
        if (_previewWanted is { } t)
        {
            _previewWanted = null;
            _previewFrameAt = _pvFrames.FrameCount;
            _previewAskedAt = DateTime.UtcNow;
            Vlc(() => { if (_pv is not null) _pv.Time = (long)t; });
        }
        else if (_pvFrames.FrameCount == _previewFrameAt && (DateTime.UtcNow - _previewAskedAt).TotalMilliseconds > 220 && _previewAskedAt != default)
        {
            // Paused players don't always draw after a seek: step one frame to make it.
            _previewAskedAt = default;
            Vlc(() => _pv?.NextFrame());
        }
        else if (_preview.Visibility != Visibility.Visible) _previewTimer.Stop();
    }

    // ───────── picture size, aspect, pinch to zoom ─────────

    double _natural = 16 / 9.0;

    void ReadAspect()
    {
        if (_frames is null || _frames.Width == 0) return;
        double a = _frames.Width / (double)_frames.Height;
        try
        {
            var v = _media?.Tracks.FirstOrDefault(tr => tr.TrackType == TrackType.Video);
            if (v is { } track && track.Data.Video.SarNum > 0 && track.Data.Video.SarDen > 0) a *= track.Data.Video.SarNum / (double)track.Data.Video.SarDen;
        }
        catch { }
        _natural = a;
        LayoutVideo();
    }

    void LayoutVideo()
    {
        double W = _host.ActualWidth, H = _host.ActualHeight;
        if (W < 1 || H < 1) return;
        if (_frames is { Width: > 0 } f && _natural <= 0) _natural = f.Width / (double)f.Height;
        double ratio = _aspectMode switch
        {
            PlayerAspect.R16x9 => 16 / 9.0, PlayerAspect.R4x3 => 4 / 3.0, PlayerAspect.R21x9 => 21 / 9.0, PlayerAspect.R1x1 => 1, _ => _natural,
        };
        bool sideways = _rotation % 180 != 0; // turned 90°: the picture on screen is as tall as it was wide
        if (sideways && ratio > 0) ratio = 1 / ratio;
        double w, h;
        if (_aspectMode == PlayerAspect.Stretch) { w = W; h = H; }
        else
        {
            bool fill = _aspectMode == PlayerAspect.Fill; // no black bars: cover the screen (edges are cropped)
            bool wider = ratio > W / H;
            if (wider ^ fill) { w = W; h = W / ratio; } else { h = H; w = H * ratio; }
        }
        _shownW = w; _shownH = h;
        if (sideways) (w, h) = (h, w); // the image is laid out unturned, then turned around its centre
        _rotT.Angle = _rotation;
        _video.Width = w; _video.Height = h;
        Canvas.SetLeft(_video, (W - w) / 2);
        Canvas.SetTop(_video, (H - h) / 2);
        _zoomT.ScaleX = _zoomT.ScaleY = _zoom;
        ClampPan();
    }

    void ClampPan()
    {
        double W = _host.ActualWidth, H = _host.ActualHeight;
        double extraX = Math.Max(0, (_shownW * _zoom - W) / 2), extraY = Math.Max(0, (_shownH * _zoom - H) / 2);
        _panT.X = Math.Clamp(_panT.X, -extraX, extraX);
        _panT.Y = Math.Clamp(_panT.Y, -extraY, extraY);
    }

    void ZoomBy(double factor)
    {
        // Pinching out from "Fit" first fills the screen (no black bars); pinching in from "Fill" goes back to fit.
        if (_aspectMode == PlayerAspect.Fit && _zoom <= 1.001 && factor > 1.08) { SetAspect(PlayerAspect.Fill, save: false); return; }
        if (_aspectMode == PlayerAspect.Fill && _zoom <= 1.001 && factor < 0.93) { SetAspect(PlayerAspect.Fit, save: false); return; }
        _zoom = Math.Clamp(_zoom * factor, 1, 5);
        if (_zoom <= 1.001) { _panT.X = _panT.Y = 0; }
        _zoomT.ScaleX = _zoomT.ScaleY = _zoom;
        ClampPan();
    }

    double _pinchAccum = 1;

    void OnPinch(object? sender, ManipulationDeltaEventArgs e)
    {
        e.Handled = true;
        if (GestureDelta(e)) return; // a one-finger swipe (brightness, volume, seek) took this move
        double s = (e.DeltaManipulation.Scale.X + e.DeltaManipulation.Scale.Y) / 2;
        if (double.IsFinite(s) && Math.Abs(s - 1) > 0.0005)
        {
            _pinchAccum *= s;
            // Mode switches need a clear pinch; zooming within a mode follows the fingers.
            bool switching = _zoom <= 1.001 && ((_aspectMode == PlayerAspect.Fit && _pinchAccum > 1.1) || (_aspectMode == PlayerAspect.Fill && _pinchAccum < 0.9));
            if (switching) { ZoomBy(_pinchAccum); _pinchAccum = 1; }
            // At normal size in Fit or Fill, pinches only count towards switching mode (no tiny zooms that block it).
            else if (!(_zoom <= 1.001 && _aspectMode is PlayerAspect.Fit or PlayerAspect.Fill)) ZoomBy(s);
            else if (_aspectMode == PlayerAspect.Fill && _pinchAccum > 1.05) { ZoomBy(_pinchAccum); _pinchAccum = 1; }
        }
        if (_zoom > 1.001)
        {
            _panT.X += e.DeltaManipulation.Translation.X;
            _panT.Y += e.DeltaManipulation.Translation.Y;
            ClampPan();
        }
    }

    DateTime _lastTap;
    Point _lastTapAt;

    void OnTouchDone(object? sender, ManipulationCompletedEventArgs e)
    {
        _pinchAccum = 1;
        if (GestureDone()) return; // a swipe or a touch-and-hold ended: not a tap
        var total = e.TotalManipulation;
        bool tap = total.Translation.Length < 12 && Math.Abs(total.Scale.X - 1) < 0.05;
        if (!tap) return;
        var p = e.ManipulationOrigin;
        if (ContinueSkipTaps(p)) return; // more taps on the same side after a double tap: jump further
        if ((DateTime.UtcNow - _lastTap).TotalMilliseconds < 350 && (p - _lastTapAt).Length < 80) { _tapTimer?.Stop(); _lastTap = default; DoubleTap(p, touch: true); return; }
        _lastTap = DateTime.UtcNow;
        _lastTapAt = p;
        _controlsBeforeTap = _controlsShown;
        if (_mode == "pip") { if (_controlsShown) HideControls(); else ShowControls(); return; }
        // 3.21.5: a tap on the video plays or pauses, like a click (and shows the controls, so you see which). It waits
        // a moment first, in case it's the first half of a double tap (skip or full screen).
        _tapTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(360) };
        _tapTimer.Tick -= OnSingleTap;
        _tapTimer.Tick += OnSingleTap;
        _tapTimer.Stop();
        _tapTimer.Start();
    }

    /// <summary>
    /// Double tap / double-click the video: full screen on or off (picture in picture: back to the window).
    /// With touch, the left and right thirds jump back and forward instead (like phone players).
    /// </summary>
    void DoubleTap(Point p, bool touch = false)
    {
        if (_mode == "pip") { TogglePip(); return; }
        if (touch && TrySideSkip(p)) return;
        ToggleFullScreen();
    }

    void OnVideoClick(object sender, MouseButtonEventArgs e)
    {
        if (Ui.FromTouch(e)) return; // touch is handled by the pinch / tap code
        if (JustOpened) return; // 3.21.6: the double-click that opened the file
        var p = e.GetPosition(_host);
        if (_mode == "pip" && e.ClickCount == 1) { try { DragMove(); } catch { } return; }
        if (e.ClickCount == 2)
        {
            _clickTimer?.Stop(); // it was a double-click: no pause
            DoubleTap(p, touch: false);
            return;
        }
        // One click: play / pause, like other desktop players (waits a moment, in case it's a double-click).
        _clickTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(System.Windows.Forms.SystemInformation.DoubleClickTime) };
        _clickTimer.Tick -= OnSingleClick;
        _clickTimer.Tick += OnSingleClick;
        _clickTimer.Stop();
        _clickTimer.Start();
    }

    DispatcherTimer? _clickTimer, _tapTimer;
    long _openedAt, _toggledAt;

    /// <summary>3.21.6: a click or tap this soon after a file was opened is the tail of the double-click that opened it.</summary>
    bool JustOpened => Environment.TickCount64 - _openedAt < 800;

    /// <summary>3.21.5: a single tap on the video (no second one followed): play or pause, with the controls shown.</summary>
    void OnSingleTap(object? sender, EventArgs e)
    {
        _tapTimer?.Stop();
        if (JustOpened) { ShowControls(); return; }
        TogglePlay();
        ShowControls();
    }
    void OnSingleClick(object? sender, EventArgs e) { _clickTimer?.Stop(); if (JustOpened) return; TogglePlay(); }

    void SetAspect(PlayerAspect a, bool save = true)
    {
        _aspectMode = a;
        _zoom = 1;
        _panT.X = _panT.Y = 0;
        if (save) { _s.Aspect = a; _save(); }
        UpdateAspectButton();
        LayoutVideo();
    }

    void UpdateAspectButton() => _aspect.Text = _aspectMode switch
    {
        PlayerAspect.Fit => "Fit", PlayerAspect.Fill => "Fill", PlayerAspect.Stretch => "Stretch", PlayerAspect.R16x9 => "16:9", PlayerAspect.R4x3 => "4:3", PlayerAspect.R21x9 => "21:9", _ => "1:1",
    };

    // ───────── controls show / hide ─────────

    void ShowControls()
    {
        _controlsShown = true;
        bool pip = _mode == "pip";
        // 3.21.1: back from "hidden for real while faded out" (Collapsed on Home, casting or in PiP stays as it is).
        if (_top.Visibility == Visibility.Hidden) _top.Visibility = Visibility.Visible;
        if (_bottom.Visibility == Visibility.Hidden) _bottom.Visibility = Visibility.Visible;
        Anim.Fade(_top, pip ? 0 : 1, 150);
        Anim.Fade(_bottom, pip ? 0 : 1, 150);
        _top.IsHitTestVisible = _bottom.IsHitTestVisible = !pip;
        _pipBar.IsHitTestVisible = pip;
        _pipBar.Visibility = pip ? Visibility.Visible : Visibility.Collapsed;
        Anim.Fade(_pipBar, 1, 150);
        Cursor = null;
        RestartHideTimer();
    }

    void HideControls()
    {
        if (_s.HideAfterSeconds <= 0) return; // "never"
        // After a tap the pointer "rests" on the bar: that doesn't count. 3.21.4: neither does a mouse that's just resting
        // there (it was left on Open after choosing a video, and the controls never went away): only one that moved in
        // the last 1.5 s keeps them up.
        bool hovering = !_touchMode && (_bottom.IsMouseOver || _top.IsMouseOver) && Environment.TickCount64 - _lastMouseMoveAt < 1500;
        if (_mp is null || !_mp.IsPlaying || _seek.IsDragging || _menuLayer.Visibility == Visibility.Visible || _sheets.IsOpen || hovering) { RestartHideTimer(); return; }
        _controlsShown = false;
        Anim.Fade(_top, 0, 300);
        Anim.Fade(_bottom, 0, 300);
        Anim.Fade(_pipBar, 0, 300);
        _top.IsHitTestVisible = _bottom.IsHitTestVisible = false;
        _pipBar.IsHitTestVisible = false; // invisible buttons mustn't catch the tap that brings them back
        HideFadedSoon(_top, _bottom); // 3.21.1: not drawn over every video frame once they're gone
        _preview.Visibility = Visibility.Collapsed;
        if (_mode != "pip") Cursor = Cursors.None;
    }

    void RestartHideTimer() { _hide.Stop(); _hide.Start(); }

    void Flash(string text)
    {
        _flash.Text = text;
        _flash.Visibility = Visibility.Visible;
        HideFlashSoon();
        Anim.Set(_flash, OpacityProperty, 1);
        Anim.Fade(_flash, 0, 900, delayMs: 500);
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
        _pendingSubs.AddRange(_runtimeSubs);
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
        _loop.GlyphText = _s.Loop == PlayerLoop.One ? "" : "";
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
        items.Add(("", "Load a subtitle file…", LoadSubtitleDialog));
        items.Add((Glyph.Search, "Search the web for subtitles…", SearchWebForSubtitles));
        items.Add(("\uE896", "Load from Downloads…", () => LoadSubtitleDialog(Downloads())));
        items.Add((Glyph.Download, "Download from OpenSubtitles (your API key)…", () => _ = DownloadSubtitles()));
        items.Add((Glyph.Settings, $"Delay and look… ({FmtDelay(_spuDelayMs)})", () => _ = ShowSubtitleSheet()));
        ShowMenu(_cc, "Subtitles", items);
    }

    void LoadSubtitleDialog() => LoadSubtitleDialog(null);

    void LoadSubtitleDialog(string? folder)
    {
        var dlg = new Arctolite.UI.ArctolitePicker.OpenFileDialog { Title = "Choose subtitles", Filter = "Subtitles|" + string.Join(";", PlayerEngine.SubtitleExtensions.Select(e => "*" + e)) + "|All files|*.*" };
        if (folder is not null) dlg.InitialDirectory = folder;
        else if (_list.Count > 0) dlg.InitialDirectory = Path.GetDirectoryName(_list[_index]);
        if (dlg.ShowDialog(this) == true) AddSubtitle(dlg.FileName);
    }

    void AddSubtitle(string path)
    {
        if (_mp is null) return;
        try
        {
            if (_mp.AddSlave(MediaSlaveType.Subtitle, new Uri(path).AbsoluteUri, true) && !_runtimeSubs.Contains(path)) _runtimeSubs.Add(path);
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
            foreach (var t in _mp.AudioTrackDescription)
            {
                if (t.Id == -1) continue;
                var id = t.Id;
                items.Add((id == current ? Glyph.Check : "", t.Name, () => _mp?.SetAudioTrack(id)));
            }
        }
        if (items.Count == 0) items.Add(("", "Only one audio track", () => { }));
        items.Add((Glyph.Settings, $"Delay and equalizer… ({FmtDelay(_audioDelayMs)})", () => _ = ShowSoundSheet()));
        ShowMenu(_audio, "Audio track", items);
    }

    void ShowAspectMenu()
    {
        (PlayerAspect a, string name)[] all =
        {
            (PlayerAspect.Fit, "Fit (whole picture)"), (PlayerAspect.Fill, "Fill screen (no black bars)"), (PlayerAspect.Stretch, "Stretch"),
            (PlayerAspect.R16x9, "16:9"), (PlayerAspect.R4x3, "4:3"), (PlayerAspect.R21x9, "21:9 (cinema)"), (PlayerAspect.R1x1, "1:1"),
        };
        var items = all.Select(x => (_aspectMode == x.a ? Glyph.Check : "", x.name, (Action)(() => SetAspect(x.a)))).ToList();
        items.Add(("", "Tip: pinch out on the video to fill the screen", () => { }));
        ShowMenu(_aspect, "Picture size", items);
    }

    /// <summary>How the app registering file types runs Arctolite Player (Arctolite Launch: "--player"; the standalone app sets its own).</summary>
    public static (string exe, string args, string? icon) Launcher { get; set; } = (PinService.PinTarget, "--player", AppIdentity.IconFile);

    /// <summary>Player settings: colours, auto-hide, skip length, picture size, preview, resume, full screen, default player.</summary>
    async Task ShowSettings()
    {
        CloseMenu();
        await _sheets.Show<bool?>(done =>
        {
            var page = new StackPanel();
            page.Children.Add(SheetHost.Header("Arctolite Player settings"));
            void Label(string text)
            {
                var t = Ui.Text(text, 15, Theme.Text, FontWeights.SemiBold);
                t.Margin = new Thickness(0, 14, 0, 6);
                page.Children.Add(t);
            }
            ChoiceChips Chips(string label, string[] options, int selected, Action<int> set)
            {
                Label(label);
                var c = new ChoiceChips(options, selected);
                c.SelectionChanged += i => { set(i); _save(); ApplyPlayerSettings(); };
                page.Children.Add(c);
                return c;
            }
            void Switch(string label, string detail, bool on, Action<bool> set)
            {
                var row = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
                var sw = new ToggleSwitch(on);
                sw.Toggled += v => { set(v); _save(); ApplyPlayerSettings(); };
                DockPanel.SetDock(sw, Dock.Right);
                row.Children.Add(sw);
                var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                sp.Children.Add(Ui.Text(label, 15));
                sp.Children.Add(Ui.Text(detail, 12, Theme.SubText, wrap: true));
                row.Children.Add(sp);
                page.Children.Add(row);
            }

            Label("Look");
            var looks = new LookChooser(Look);
            looks.Chosen += SetLook;
            page.Children.Add(looks);
            Label("Seek bar and volume color");
            var picker = new ColorPicker(string.IsNullOrEmpty(_s.AccentColor) ? Theme.ToHex(Theme.Accent) : _s.AccentColor);
            picker.ColorChanged += c => { _s.AccentColor = c; _save(); ApplyPlayerSettings(); UpdateMuteGlyph(); };
            page.Children.Add(picker);
            var reset = new GlassButton(Glyph.Refresh, "Use the Arctolite accent color") { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 0) };
            reset.Click += () => { _s.AccentColor = ""; _save(); ApplyPlayerSettings(); UpdateMuteGlyph(); };
            page.Children.Add(reset);

            // 3.22
            Switch("Smooth video", "While a video plays, Arctolite's animations hold still everywhere so nothing competes with the frames: the accent gradient and glows keep their colours (only the motion stops), and a moving wallpaper pauses. Everything moves again when the video stops.",
                _s.SmoothVideo, v => { _s.SmoothVideo = v; UpdateVideoLoad(force: true); });
            Switch("Frame rate counter", "Shows the video's frame rate, the frames that reached the screen, the screen's refresh and dropped frames, top left. Ctrl+Shift+F also turns it on or off.",
                _s.ShowFrameRate, v => { _s.ShowFrameRate = v; ApplyFrameRate(); });
            int[] hides = { 3, 5, 10, 0 };
            Chips("Hide the controls after", new[] { "3 s", "5 s", "10 s", "Never" }, Math.Max(0, Array.IndexOf(hides, _s.HideAfterSeconds)), i => _s.HideAfterSeconds = hides[i]);
            int[] skips = { 5, 10, 15, 30 };
            Chips("Skip buttons jump", new[] { "5 s", "10 s", "15 s", "30 s" }, Math.Max(0, Array.IndexOf(skips, _s.SkipSeconds)), i => _s.SkipSeconds = skips[i]);
            Chips("Picture size for new videos", new[] { "Fit (whole picture)", "Fill (no black bars)" }, _s.Aspect == PlayerAspect.Fill ? 1 : 0, i => _s.Aspect = i == 1 ? PlayerAspect.Fill : PlayerAspect.Fit);
            Chips("Repeat", new[] { "This video", "Whole folder", "Off" }, (int)_s.Loop, i => SetLoop((PlayerLoop)i));
            Switch("Seek preview pictures", "A picture of the spot you're dragging to (from the next video on).", _s.SeekPreview, v => { _s.SeekPreview = v; EnsurePreview(); });
            Chips("Pick up where I stopped", new[] { "Ask", "Always", "Never" }, (int)_s.ResumeMode, i =>
            {
                _s.ResumeMode = (PlayerResume)i;
                _s.Resume = _s.ResumeMode != PlayerResume.Never;
                if (_s.ResumeMode == PlayerResume.Never) _s.Positions.Clear();
            });
            page.Children.Add(Ui.Text("Videos continue from where you stopped (not from the first 10 seconds or the last 5%). “Always” jumps there with a “Start over” button for a few seconds.", 12, Theme.SubText, wrap: true));
            Switch("Start in full screen", "Videos open covering the whole screen, taskbar too (the player also remembers when you leave full screen).", WindowButtons.StartsFullScreen("player"), v => WindowButtons.RememberFullScreen("player", v));
            Switch("Play the next episode", "For TV episodes (S01E02, 1x02, “Episode 2”, Season folders): the next one follows, even from the next season's folder, with a countdown card.", _s.AutoNextEpisode, v => _s.AutoNextEpisode = v);
            Switch("Up next card", "In the last seconds of a video, shows what plays next with a button to stop it.", _s.UpNextCard, v => _s.UpNextCard = v);
            Switch("Skip intro button", "For chapters called Intro or Opening, and for intros you mark (More › Intro starts here / ends here).", _s.SkipIntroButton, v => _s.SkipIntroButton = v);

            Label("Touch gestures");
            page.Children.Add(Ui.Text("For fingers only: the mouse still clicks to pause and double-clicks for full screen.", 12, Theme.SubText, wrap: true));
            Switch("Swipe up and down", "Left half: screen brightness. Right half: volume.", _s.SwipeBrightnessVolume, v => _s.SwipeBrightnessVolume = v);
            Switch("Swipe sideways to seek", "Shows how far you're jumping (“+0:35”) and goes there when you let go.", _s.SwipeSeek, v => _s.SwipeSeek = v);
            Switch("Double tap the sides to skip", "Left third: back, right third: forward, by the skip buttons' length. Keep tapping to jump further. The middle still toggles full screen.", _s.DoubleTapSkip, v => _s.DoubleTapSkip = v);
            Switch("Touch and hold for 2× speed", "Plays at double speed while your finger stays down.", _s.HoldForSpeed, v => _s.HoldForSpeed = v);

            Label("Video");
            Switch("Hardware decoding", "Lets the graphics card decode video (smoother, cooler). Turn off if a video shows green blocks or a black picture. Applies to the next video.", _s.HardwareDecoding, v => _s.HardwareDecoding = v);
            var picture = new GlassButton("\uE790", "Picture adjustments and deinterlacing…") { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 0) };
            picture.Click += () => _ = ShowPictureSheet();
            page.Children.Add(picture);

            Label("Subtitles and sound");
            var subs = new GlassButton("\uE7F0", "Subtitle look, delay and downloads…") { HorizontalAlignment = HorizontalAlignment.Left };
            subs.Click += () => _ = ShowSubtitleSheet();
            page.Children.Add(subs);
            var sound = new GlassButton("\uE8D6", "Equalizer, night mode and audio delay…") { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) };
            sound.Click += () => _ = ShowSoundSheet();
            page.Children.Add(sound);

            Label("Default player");
            page.Children.Add(Ui.Text("Show Arctolite Player in “Open with” for every video and music type, then choose it as the default in Windows Settings (Windows asks you to confirm that there).", 12.5, Theme.SubText, wrap: true));
            var def = new GlassButton("\uE768", "Make Arctolite Player the default…", accent: true) { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) };
            def.Click += () =>
            {
                var (exe, args, icon) = Launcher;
                if (AppAssociations.Player.Register(exe, args, icon)) { AppAssociations.Player.OpenDefaultAppsSettings(); Flash("Choose Arctolite Player in Settings"); }
                else Flash("Couldn't register the file types");
            };
            page.Children.Add(def);

            var ok = new GlassButton(null, "Done", accent: true);
            ok.Click += () => done(true);
            var dock = new DockPanel();
            var buttons = SheetHost.Buttons(ok);
            DockPanel.SetDock(buttons, Dock.Bottom);
            dock.Children.Add(buttons);
            dock.Children.Add(new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly });
            return dock;
        }, 560);
        ApplyPlayerSettings();
        ShowControls();
    }

    void ShowMenu(FrameworkElement anchor, string title, List<(string glyph, string text, Action act)> items)
    {
        CloseMenu();
        var stack = new StackPanel();
        var t = Ui.Text(title, 13, _p.SubText, FontWeights.SemiBold);
        t.Margin = new Thickness(12, 4, 12, 8);
        stack.Children.Add(t);
        foreach (var (glyph, text, act) in items)
        {
            var b = new GlassButton(glyph.Length > 0 ? glyph : " ", text, glyphSize: 15) { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignmentLeft = true, MinHeight = 48, Background = Brushes.Transparent, BorderThickness = new Thickness(0) };
            b.SetForeground(_p.Text);
            var a = act;
            b.Click += () => { CloseMenu(); a(); };
            stack.Children.Add(b);
        }
        var card = new Border
        {
            Child = new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly },
            Width = 300, Padding = new Thickness(6), CornerRadius = new CornerRadius(20), Background = _menuFill,
            BorderBrush = LiquidBrushes.Rim, BorderThickness = new Thickness(1), MaxHeight = Math.Max(200, ActualHeight - 120),
        };
        _menuCanvas.Children.Add(card);
        CacheNewMenu(card);
        _menuLayer.Visibility = Visibility.Visible;
        card.Measure(new Size(300, card.MaxHeight));
        Point at;
        try { at = anchor.TranslatePoint(new Point(anchor.ActualWidth / 2, 0), _root); } catch { at = new Point(ActualWidth / 2, ActualHeight / 2); }
        Canvas.SetLeft(card, Math.Clamp(at.X - 150, 8, Math.Max(8, _root.ActualWidth - 308)));
        Canvas.SetTop(card, Math.Clamp(at.Y - card.DesiredSize.Height - 10, 8, Math.Max(8, _root.ActualHeight - card.DesiredSize.Height - 8)));
        ShowControls();
    }

    void CloseMenu() { _menuCanvas.Children.Clear(); _menuLayer.Visibility = Visibility.Collapsed; }

    // ───────── volume ─────────

    /// <summary>
    /// Once sound has started: unmute and set the volume explicitly. (VLC can only set them once its audio output
    /// exists, and Windows may remember an earlier mute of this app's sound in its volume mixer.)
    /// </summary>
    void ApplyAudio()
    {
        int vol = _muted ? 0 : (int)_volume.Value;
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

    Rect ScreenRect(bool work)
    {
        var h = new WindowInteropHelper(this).Handle;
        var screen = System.Windows.Forms.Screen.FromHandle(h);
        var r = work ? screen.WorkingArea : screen.Bounds;
        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        return new Rect(r.X / dpi, r.Y / dpi, r.Width / dpi, r.Height / dpi);
    }

    void Place(Rect r) { Left = r.X; Top = r.Y; Width = r.Width; Height = r.Height; }

    WindowButtons? _winButtons;

    void ToggleFullScreen() => ToggleFullScreen(remember: true);

    /// <summary>Full screen (taskbar too), or a maximized window. <paramref name="remember"/>: the player opens that way next time.</summary>
    void ToggleFullScreen(bool remember)
    {
        if (_mode == "pip") TogglePip();
        if (_mode == "full") { _mode = "window"; Topmost = false; WindowButtons.Place(this, ScreenRect(work: true)); _full.GlyphText = ""; }
        else { _mode = "full"; WindowButtons.Place(this, ScreenRect(work: false)); Topmost = IsActive || !IsVisible; _full.GlyphText = ""; }
        AutomationProperties.SetName(_full, _mode == "full" ? "Exit full screen" : "Full screen");
        _winButtons?.Refresh();
        if (remember) WindowButtons.RememberFullScreen("player", _mode == "full");
        ShowControls();
    }

    /// <summary>Picture in picture: a small window that stays on top in the corner. Drag it anywhere; resize from its edges.</summary>
    void TogglePip()
    {
        if (_mode == "pip")
        {
            RememberPipBounds();
            _bottom.Visibility = _top.Visibility = Visibility.Visible;
            if (_pipFromFull) { _mode = "window"; Topmost = false; ToggleFullScreen(remember: false); }
            else
            {
                _mode = "window";
                Topmost = false;
                Place(_restoreBounds.Width > 0 ? _restoreBounds : ScreenRect(work: true));
            }
        }
        else
        {
            _pipFromFull = _mode == "full";
            if (_mode == "full") { _mode = "window"; _full.GlyphText = ""; }
            _restoreBounds = new Rect(Left, Top, Width, Height);
            _mode = "pip";
            var wa = ScreenRect(work: true);
            double w = Math.Min(520, wa.Width * 0.33), h = Math.Clamp(w / Math.Max(0.5, _natural), 160, 420);
            Place(SavedPipBounds(wa) ?? new Rect(wa.Right - w - 24, wa.Bottom - h - 24, w, h)); // where you left it last time
            Topmost = true;
            _bottom.Visibility = _top.Visibility = Visibility.Collapsed;
            _bigPlay.Visibility = Visibility.Collapsed;
        }
        CloseMenu();
        ShowControls();
        UpdatePlayState();
    }

    // ───────── open, drop, keys ─────────

    void OpenDialog()
    {
        var dlg = new Arctolite.UI.ArctolitePicker.OpenFileDialog { Title = "Play videos or music", Filter = PlayerEngine.DialogFilter, Multiselect = true };
        if (_list.Count > 0) dlg.InitialDirectory = Path.GetDirectoryName(_list[_index]);
        if (dlg.ShowDialog(this) == true) _ = OpenOrQueue(dlg.FileNames);
    }

    void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files) { e.Handled = true; _ = OpenOrQueue(files); }
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        if (e.OriginalSource is TextBox) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var mods = Keyboard.Modifiers;
        if (HomeShown && !_sheets.IsOpen && _menuLayer.Visibility != Visibility.Visible)
        {
            // On the home page only a few keys do anything (no playing behind it).
            if (key == Key.Escape && _homeBack.Visibility == Visibility.Visible) { HideHome(); e.Handled = true; }
            else if (key == Key.O && mods == ModifierKeys.Control) { OpenDialog(); e.Handled = true; }
            else if (key is Key.F11 or Key.F) { ToggleFullScreen(); e.Handled = true; }
            return;
        }
        bool handled = true;
        switch (key)
        {
            case Key.F4 when mods == ModifierKeys.Alt: Close(); break;
            case Key.Space or Key.K: TogglePlay(); break;
            case Key.MediaPlayPause when _session is null: TogglePlay(); break; // otherwise Windows' media controls deliver it
            case Key.Left: SkipBy(mods.HasFlag(ModifierKeys.Control) ? -60 : mods.HasFlag(ModifierKeys.Shift) ? -30 : -5); break;
            case Key.Right: SkipBy(mods.HasFlag(ModifierKeys.Control) ? 60 : mods.HasFlag(ModifierKeys.Shift) ? 30 : 5); break;
            case Key.J: SkipBy(-10); break;
            case Key.L: SkipBy(10); break;
            case Key.Up: SetVolume(_volume.Value + 5); Flash($"Volume {(int)_volume.Value}%"); break;
            case Key.Down: SetVolume(_volume.Value - 5); Flash($"Volume {(int)_volume.Value}%"); break;
            case Key.M or Key.VolumeMute: ToggleMute(); break;
            case Key.F when mods == (ModifierKeys.Control | ModifierKeys.Shift): ToggleFrameRate(); break; // 3.22
            case Key.F or Key.F11: ToggleFullScreen(); break;
            case Key.Enter when mods == ModifierKeys.Alt: ToggleFullScreen(); break;
            case Key.I: TogglePip(); break;
            case Key.N or Key.PageDown or Key.MediaNextTrack: Step(1); break;
            case Key.P or Key.PageUp or Key.MediaPreviousTrack: Step(-1); break;
            case Key.R: CycleLoop(); break;
            case Key.A: SetAspect(_aspectMode == PlayerAspect.Fill ? PlayerAspect.Fit : PlayerAspect.Fill); break;
            case Key.OemCloseBrackets: SetRate(PlaybackRates.Step(_mp?.Rate ?? 1, 1)); break;
            case Key.OemOpenBrackets: SetRate(PlaybackRates.Step(_mp?.Rate ?? 1, -1)); break;
            case Key.S when mods == ModifierKeys.None: TakeScreenshot(); break;
            case Key.B when mods == ModifierKeys.None: ABButton(); break;
            case Key.OemPeriod when mods == ModifierKeys.None: FrameStepBy(1); break;
            case Key.OemComma when mods == ModifierKeys.None: FrameStepBy(-1); break;
            case Key.Home: SeekTo(0); break;
            case Key.G: NudgeSubtitleDelay(-50); break;
            case Key.H: NudgeSubtitleDelay(50); break;
            case Key.OemComma when mods == ModifierKeys.Shift: Chapter(-1); break;
            case Key.OemPeriod when mods == ModifierKeys.Shift: Chapter(1); break;
            case Key.O when mods == ModifierKeys.Control: OpenDialog(); break;
            case Key.Escape:
                if (_menuLayer.Visibility == Visibility.Visible) CloseMenu();
                else if (_mode == "full") ToggleFullScreen(remember: false); // Esc leaves for now; the button or F remembers
                else if (_mode == "pip") TogglePip();
                else handled = false;
                break;
            default: handled = false; break;
        }
        if (handled) { e.Handled = true; ShowControls(); }
    }

    // ───────── idle audio release (3.19) ─────────

    /// <summary>Paused for a while and unseen: stop VLC (it lets go of the audio output and decoders), keep the spot.</summary>
    void ReleaseAudio()
    {
        if (_mp is null || _media is null || _mp.IsPlaying || _releasedAt >= 0) return;
        RememberPosition();
        _releasedAt = Math.Max(1, _mp.Time);
        _releasedLen = _mp.Length;
        _releasedRate = _mp.Rate;
        var mp = _mp;
        Vlc(() => mp.Stop());
    }

    /// <summary>Reopens a released file at its spot: paused (the window is seen again) or playing (play was pressed).</summary>
    void RestoreReleased(bool play)
    {
        long at = _releasedAt;
        if (at < 0) return;
        if (_mp is null || _vlc is null || _list.Count == 0) { _releasedAt = -1; return; }
        _reopenStartMs = at;
        _reopenStartPaused = !play;
        _restoring = true;
        try { ReopenHere(at, paused: false, _releasedRate); }
        finally { _restoring = false; }
        _reopenAt = 0; // :start-time already starts it there (no second seek)
        _releasedAt = -1;
        _audioIdle?.Restored();
    }

    // ───────── shut down ─────────

    PlayerMediaSession? _session;

    void Shutdown()
    {
        Open_.Remove(this);
        _session?.Dispose();
        _session = null;
        _poll.Stop(); _hide.Stop(); _previewTimer.Stop(); _abTimer.Stop();
        _audioIdle?.Dispose();
        Platform.TimerResolution.Hold(this, false);
        RememberPipBounds();
        RememberPosition();
        if (_saveSoon.IsEnabled) { _saveSoon.Stop(); _save(); }
        KeepAwake(false);
        _clickTimer?.Stop();
        _closed = true;
        UpdateVideoLoad();
        ShutdownExtras();
        ShutdownCast();
        var mp = _mp; var pv = _pv; var frames = _frames; var pvFrames = _pvFrames; var media = _media; var pvMedia = _pvMedia;
        var ownEngine = _ownVlc ? _vlc : null;
        // Stopping VLC can take a moment: it happens after everything already queued, off the UI thread.
        Vlc(() =>
        {
            try { mp?.Stop(); pv?.Stop(); } catch { }
            try { mp?.Dispose(); pv?.Dispose(); media?.Dispose(); pvMedia?.Dispose(); } catch { }
            frames?.Dispose(); pvFrames?.Dispose();
            try { PlayerEngine.Dispose(ownEngine); } catch { }
        });
        lock (_queueGate) lock (Cleanups) { Cleanups.RemoveAll(t => t.IsCompleted); Cleanups.Add(_queue); }
        _mp = _pv = null;
    }

    /// <summary>Episode 2 before episode 10.</summary>
    sealed class NaturalOrder : IComparer<string>
    {
        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)] static extern int StrCmpLogicalW(string a, string b);
        public int Compare(string? a, string? b) => StrCmpLogicalW(a ?? "", b ?? "");
    }
}
