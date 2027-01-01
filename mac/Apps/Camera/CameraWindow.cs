using Arctolite.Services;
using Arctolite.UI.Apps.Music;

namespace Arctolite.UI.Apps.Camera;

public static class CameraApp { public static ArctoliteAppInfo Info => ArctoliteApps.Get("camera"); }

/// <summary>Arctolite Camera's settings (settings.json).</summary>
public sealed class CameraSettings : IAppLookSettings
{
    public AppLook Look { get; set; } = AppLook.Auto;
    /// <summary>0 video, 1 photo, 2 QR code.</summary>
    public int Mode { get; set; } = 1;
    public bool Grid { get; set; }
    /// <summary>What you chose for a camera (by its id): mirrored on screen or not. Without a choice only the Mac's own camera is.</summary>
    public Dictionary<string, bool> Mirrors { get; set; } = [];
    /// <summary>Save mirrored pictures as the mirror image you saw (iOS "Mirror Front Camera").</summary>
    public bool MirrorFront { get; set; } = true;
    /// <summary>Self-timer: 0, 3 or 10 seconds.</summary>
    public int Timer { get; set; }
    public bool Flash { get; set; }
    public string? CameraId { get; set; }
    /// <summary>Photos as HEIC (half the size), else JPEG.</summary>
    public bool Heic { get; set; }
    /// <summary>Videos with sound.</summary>
    public bool Sound { get; set; } = true;
    /// <summary>The microphone for videos; null: the Mac's usual one.</summary>
    public string? MicId { get; set; }
    /// <summary>What the shutter takes: 0 one photo, 1 four on one picture, 2 a burst.</summary>
    public int Kind { get; set; }
    /// <summary>A small mirror in the menu bar, and the keys that open it from anywhere (no modifiers: none).</summary>
    public bool MenuMirror { get; set; }
    public int MirrorKey { get; set; } public int MirrorMods { get; set; } public string MirrorKeyName { get; set; } = ""; public int MirrorSize { get; set; }
}

/// <summary>
/// Arctolite Camera's window, like the iPhone's Camera: the live picture fills the window, the modes (VIDEO · PHOTO ·
/// QR) sit above a big shutter button (swipe the picture or click a mode to switch), the last shot is at the left
/// (click to see it in Arctolite Photos) and the switch-camera button at the right. Photos and videos go to
/// Pictures/Arctolite Camera. The picture lies in a layer of its own under this window (Native/ArctoliteCamera.m);
/// the camera is on only while the window can be seen.
/// </summary>
public sealed partial class CameraWindow : AppWindow
{
    static readonly Color Yellow = Color.FromRgb(0xFF, 0xD6, 0x0A);
    static readonly SolidColorBrush YellowBrush = new(Yellow);
    static readonly SolidColorBrush RedBrush = new(Color.FromRgb(0xFF, 0x3B, 0x30));
    static readonly string[] Modes = { "VIDEO", "PHOTO", "QR CODE" };

    readonly CameraSettings _s;
    readonly CameraEngine _engine = new();
    List<CameraInfo> _cameras = new();
    CameraInfo? _cam;
    int _version;
    readonly WindowSight _sight; bool _layer, _opened, _closing, _soundRefused; int _painting;
    internal CameraEngine Engine => _engine; internal WindowSight Sight => _sight; internal CameraSettings Settings => _s; internal bool Busy => _busy || _starting; internal int Counting => _countdown is null ? 0 : int.Parse(_count.Text!); internal bool TimerDrawn => _recTimer.IsEnabled; internal Rect Shown => PictureRect(); internal Rect? CodeAt => _codeBox.IsVisible ? new Rect(Canvas.GetLeft(_codeBox), Canvas.GetTop(_codeBox), _codeBox.Width, _codeBox.Height) : null; internal string? LastShot => _lastShot;
    /// <summary>What a card's button would have opened (the checks).</summary>
    internal static Action<string>? OpenedStandIn;
    bool _busy, _starting;
    string? _lastShot;
    DateTime _recordStart;
    CancellationTokenSource? _countdown;

    readonly Grid _stage = new() { Background = Brushes.Black, ClipToBounds = true };
    readonly Image _preview = new() { Stretch = Stretch.Fill, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    readonly ScaleTransform _mirror = new(1, 1);
    readonly Canvas _gridLines = new() { IsHitTestVisible = false };
    readonly Canvas _overlay = new() { IsHitTestVisible = false };
    readonly Border _codeBox = new() { BorderBrush = YellowBrush, BorderThickness = new Thickness(3), CornerRadius = new CornerRadius(10), IsVisible = false };
    readonly Border _flashFx = new() { Background = Brushes.White, Opacity = 0, IsHitTestVisible = false };
    readonly TextBlock _count = new() { FontSize = 160, FontWeight = FontWeights.Light, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsVisible = false, IsHitTestVisible = false };
    readonly StackPanel _message = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 520, Margin = new Thickness(24) };
    readonly Border _recPill = new() { CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 4, 12, 4), Background = RedBrush, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 12, 0, 0), IsVisible = false };
    readonly TextBlock _recTime = Ui.Text("00:00", 17, Brushes.White, FontWeights.SemiBold);
    readonly DispatcherTimer _recTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    readonly Border _bottom = new() { VerticalAlignment = VerticalAlignment.Bottom, Background = new SolidColorBrush(Color.FromArgb(0xB4, 0, 0, 0)), Padding = new Thickness(0, 10, 0, 18) };
    readonly Grid _modeStrip = new() { Height = 40, HorizontalAlignment = HorizontalAlignment.Center };
    readonly TranslateTransform _modeShift = new();
    readonly List<TextBlock> _modeLabels = new();
    readonly Border _shutter = new() { Width = 82, Height = 82, CornerRadius = new CornerRadius(41), BorderBrush = Brushes.White, BorderThickness = new Thickness(5), Background = Brushes.Transparent };
    readonly Border _shutterInner = new() { CornerRadius = new CornerRadius(32), Width = 64, Height = 64, Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    readonly Border _thumb = new() { Width = 58, Height = 58, CornerRadius = new CornerRadius(10), Background = new SolidColorBrush(Color.FromRgb(0x22, 0x22, 0x24)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x60, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1), ClipToBounds = true };
    readonly GlassButton _switch;
    readonly Border _codeCard = new() { VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 560, Margin = new Thickness(16, 0, 16, 190), CornerRadius = new CornerRadius(20), Padding = new Thickness(18, 14, 14, 14), Background = new SolidColorBrush(Color.FromArgb(0xEE, 0x1C, 0x1C, 0x1E)), IsVisible = false };
    GlassButton _moreBtn = null!, _zoomBtn = null!, _flashBtn = null!, _timerBtn = null!, _gridBtn = null!;
    string? _shownCode;
    DateTime _codeSeen;

    public CameraWindow() : base(CameraApp.Info, AppHost.Load<CameraSettings>(CameraApp.Info).Look, 1100, 780)
    {
        _s = AppHost.Load<CameraSettings>(App);
        _s.Mode = Math.Clamp(_s.Mode, 0, 2); _s.Kind = Math.Clamp(_s.Kind, 0, 2); _s.Mirrors ??= [];
        // The camera's picture lies in its own layer under this window: see-through, whatever colour the look gives the window.
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Background = Brushes.Transparent;
        PropertyChanged += (_, e) => { if (e.Property == BackgroundProperty && !ReferenceEquals(Background, Brushes.Transparent)) Background = Brushes.Transparent; };
        MinWidth = 420;
        MinHeight = 480;

        // Top bar: flash, timer, grid, settings.
        _flashBtn = AddAction(G.FlashOff, "Flash", ToggleFlash);
        _flashBtn.IsVisible = false;
        _timerBtn = AddAction(G.Clock, "Timer", CycleTimer);
        _kindBtn = AddAction(KindGlyph(_s.Kind), "What the shutter takes", ChooseKind);
        _gridBtn = AddAction("sf:grid", "Grid", ToggleGrid);
        _moreBtn = AddAction(G.More, "More", ShowMore);

        // The picture.
        _preview.RenderTransformOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative);
        _preview.RenderTransform = _mirror;
        AutomationProperties.SetName(_preview, "Camera preview");
        _stage.Children.Add(_preview);
        _stage.Children.Add(_gridLines);
        _overlay.Children.Add(_codeBox);
        _stage.Children.Add(_overlay);
        _stage.Children.Add(_count);
        _stage.Children.Add(_message);
        _stage.Children.Add(_flashFx);
        _stage.SizeChanged += (_, _) => { Lay(); FillStrip(); };
        Body.Children.Add(_stage);

        // Recording time.
        var recRow = new StackPanel { Orientation = Orientation.Horizontal };
        recRow.Children.Add(new Ellipse { Width = 10, Height = 10, Fill = Brushes.White, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
        recRow.Children.Add(_recTime);
        _recPill.Child = recRow;
        Body.Children.Add(_recPill);
        _recTimer.Tick += (_, _) => ShowTime();

        // Bottom: modes, then last shot · shutter · switch camera.
        var bottom = new StackPanel(); MakeShots(); bottom.Children.Add(MakeEffects());
        for (int i = 0; i < Modes.Length; i++)
        {
            _modeStrip.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
            int idx = i;
            var t = Ui.Text(Modes[i], 14, Brushes.White, FontWeights.SemiBold);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            var hit = new Border { Background = Brushes.Transparent, Child = t, Height = 40 };
            AutomationProperties.SetName(hit, Modes[i] + " mode");
            Kit.Pressable(hit, () => SetMode(idx));
            Grid.SetColumn(hit, i);
            _modeStrip.Children.Add(hit);
            _modeLabels.Add(t);
        }
        _modeStrip.RenderTransform = _modeShift;
        // How close: pinch or scroll on the picture, + and −, or this.
        _zoomBtn = new GlassButton(null, "1×") { MinWidth = 52, MinHeight = 36, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 2) };
        _zoomBtn.SetRest(new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF))); _zoomBtn.SetForeground(Brushes.White); AutomationProperties.SetName(_zoomBtn, "Zoom"); _zoomBtn.ToolTip = "Zoom: 1×, 2×, 3× (+ and −)"; _zoomBtn.Click += () => SetZoom(_engine.Zoom < 1.99 ? 2 : _engine.Zoom < 2.99 ? 3 : 1);
        bottom.Children.Add(_zoomBtn);
        bottom.Children.Add(_modeStrip);
        var controls = new Grid { Margin = new Thickness(24, 10, 24, 0), MaxWidth = 1500 };
        controls.ColumnDefinitions.Add(new ColumnDefinition());
        controls.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        controls.ColumnDefinitions.Add(new ColumnDefinition());
        AutomationProperties.SetName(_thumb, "Last photo or video");
        Kit.Pressable(_thumb, () => Look(_lastShot)); ToolTip.SetTip(_thumb, "Look at it here, share it or put it in the Trash");
        _thumb.PointerReleased += (_, e) => { if (e.InitialPressMouseButton == MouseButton.Right) { e.Handled = true; ShowMore(); } };
        var left = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left }; left.Children.Add(_thumb); left.Children.Add(_strip); controls.Children.Add(left);
        _shutter.Child = _shutterInner;
        AutomationProperties.SetName(_shutter, "Take photo");
        Kit.Pressable(_shutter, Shutter);
        Grid.SetColumn(_shutter, 1);
        controls.Children.Add(_shutter);
        _switch = new GlassButton(G.SwitchCam, null, circle: true, glyphSize: 22) { Width = 56, Height = 56, MinWidth = 56, MinHeight = 56, HorizontalAlignment = HorizontalAlignment.Right };
        _switch.SetRest(new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)));
        _switch.SetForeground(Brushes.White);
        AutomationProperties.SetName(_switch, "Switch camera");
        _switch.ToolTip = "Next camera (C). Right click: all cameras by name"; _switch.PointerReleased += (_, e) => { if (e.InitialPressMouseButton == MouseButton.Right) { e.Handled = true; ChooseCamera(); } };
        _switch.Click += SwitchCamera;
        _switch.IsVisible = false;
        _mirrorBtn = Round("sf:arrow.left.and.right.righttriangle.left.righttriangle.right", "Mirrored", ToggleMirror, 44); _fxBtn = Round("sf:camera.filters", "Effects", ToggleEffects, 44); _fxBtn.Margin = new Thickness(8, 0);
        var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right }; right.Children.Add(_mirrorBtn); right.Children.Add(_fxBtn); right.Children.Add(_switch); Grid.SetColumn(right, 2);
        controls.Children.Add(right);
        bottom.Children.Add(controls);
        _bottom.Child = bottom;
        // Messages appear above the shutter and a code's card, never on their buttons.
        void Lift() { if (Toasts.VerticalAlignment == VerticalAlignment.Bottom) Toasts.Margin = new Thickness(0, 0, 0, _codeCard.IsVisible ? _codeCard.Margin.Bottom + _codeCard.Bounds.Height - 8 : _view.IsVisible ? 96 : _bottom.Bounds.Height - 6); }
        foreach (var c in new Control[] { _bottom, _codeCard, _view }) c.PropertyChanged += (_, e) => { if (e.Property == BoundsProperty || e.Property == IsVisibleProperty) { Lift(); if (c == _bottom) Lay(); } };
        Body.Children.Add(_bottom);
        Body.Children.Add(_codeCard);
        Body.Children.Add(_view); Body.Children.Add(_light);

        // Swipe the picture sideways to change mode; pinch or scroll to come closer.
        Point down = default;
        bool pressed = false;
        UI.Touch.SetDrags(_stage, true); _stage.PointerPressed += (_, e) => { if (!e.GetCurrentPoint(_stage).Properties.IsLeftButtonPressed) return; down = e.GetPosition(_stage); pressed = true; };
        _stage.PointerReleased += (_, e) =>
        {
            if (!pressed) return;
            pressed = false;
            var dx = e.GetPosition(_stage).X - down.X;
            if (Math.Abs(dx) > 60 && !_engine.IsRecording) SetMode(_s.Mode + (dx < 0 ? 1 : -1));
        };
        _stage.AddHandler(PointerTouchPadGestureMagnifyEvent, (_, e) => { e.Handled = true; SetZoom(_engine.Zoom * (1 + (e.Delta.X != 0 ? e.Delta.X : e.Delta.Y))); });
        _stage.PointerWheelChanged += (_, e) => { if (Math.Abs(e.Delta.Y) < Math.Abs(e.Delta.X)) return; e.Handled = true; SetZoom(_engine.Zoom * Math.Pow(1.12, Math.Clamp(e.Delta.Y, -3, 3))); };

        _engine.FrameArrived += Paint;
        _engine.Failed += msg => { _ = WhenLost(msg); };
        _engine.CodeSeen += OnCode;
        _engine.CamerasChanged += async () => { if (_closing || _lent || !_sight!.Seen || _starting || _engine.IsRecording) return; if (_engine.Camera is null) { await Start(); return; } _cameras = await Task.Run(CameraEngine.List); _switch.IsVisible = _switch.IsEnabled = _cameras.Count > 1; };
        _engine.RecordingEnded += (path, seconds, why) => { ShowStopped(path); Toast(path is null ? "The video couldn't be recorded: " + why : (why.Length > 0 ? why.TrimEnd('.') + ". " : "") + "The video until then is kept."); if (!_sight!.Seen) _ = Stop(); };
        _sight = new WindowSight(this);
        _sight.Changed += OnSight;

        LookChanged += ColorChrome;
        ColorChrome();
        SetMode(_s.Mode);
        UpdateButtons();
        Opened += async (_, _) => { _layer = !MacApp.Headless && _engine.Attach(this); _stage.Background = _layer ? Brushes.Transparent : Brushes.Black; /* the layer is under the window: black here would hide it */ if (!_layer) { if (!MacApp.Headless) Log.Warn("The camera's own layer couldn't be put under the window."); } _opened = true; Lay(); ListShots(null); await Start(); };
        // With the mirror in the menu bar, closing the window leaves that; a video being recorded is finished first.
        Linger.Wire(this, () => _s.MenuMirror && !_engine.IsRecording, MenuMirror.Status, () => { ShowEffects(false); if (_view.IsVisible) _view.Close(); });
        Closing += async (_, e) =>
        {
            if (e.Cancel) return;
            _closing = true; _countdown?.Cancel();
            // A video is finished and the camera let go first, without holding up the window's thread.
            if (_engine.Camera is null && !_starting) return;
            e.Cancel = true;
            await StopRecording();
            await Stop();
            Dispatcher.UIThread.Post(Close);
        };
        Closed += (_, _) =>
        {
            _recTimer.Stop();
            _countdown?.Cancel();
            _fxLook.Stop(); MenuMirror.End(); _engine.Dispose();
            Save();
        };
        this.OnPreviewKeyDown(OnKey); MenuMirror.Apply(this);
    }
    /// <summary>The menu bar's mirror uses the camera now, or has given it back.</summary>
    internal void Lend(bool on) { if (_lent == on) return; _lent = on; if (_closing) return; if (on) { ShowEffects(false); ShowMessage("The mirror has the camera", "The picture comes back when you close it."); _ = Stop(); } else { HideMessage(); if (_opened && _sight.Seen) _ = Start(); } }
    bool _lent;
    internal void SaveSettings() { Save(); if (_engine.Camera is not null) _engine.Mirror(Mirrored); Lay(); UpdateButtons(); }

    /// <summary>The app's own menus in the menu bar.</summary>
    internal void FillMenuBar(NativeMenu bar)
    {
        void Add(string title, params (string Text, Action? Do, Key? Key)[] items)
        {
            var m = new NativeMenu();
            foreach (var (text, act, key) in items) { if (act is null) { m.Items.Add(new NativeMenuItemSeparator()); continue; } var i = new NativeMenuItem(text); if (key is { } k) i.Gesture = new KeyGesture(k, KeyModifiers.Meta); i.Click += (_, _) => { if (!Sheets.IsOpen) act(); }; m.Items.Add(i); }
            bar.Items.Add(new NativeMenuItem(title) { Menu = m });
        }
        Add("Camera", ("Take Photo, or Start or Stop a Video", Shutter, Key.Enter), ("-", null, null), ("Video", () => SetMode(0), Key.D1), ("Photo", () => SetMode(1), Key.D2), ("QR Code", () => SetMode(2), Key.D3), ("-", null, null), ("Switch Camera", SwitchCamera, null), ("Choose a Camera…", ChooseCamera, null), ("Timer", CycleTimer, null), ("Grid", ToggleGrid, Key.G), ("Mirrored", ToggleMirror, Key.R), ("Effects", ToggleEffects, Key.E), ("-", null, null), ("Zoom In", () => SetZoom(_engine.Zoom * 1.25), Key.OemPlus), ("Zoom Out", () => SetZoom(_engine.Zoom / 1.25), Key.OemMinus), ("-", null, null), ("Look at the Last Shots", () => { if (_view.IsVisible) _view.Close(); else Look(_lastShot); }, Key.L), ("Show Photos and Videos in Finder", ShowFolder, null), ("Mirror in a Small Window", MenuMirror.Show, null));
    }

    // ───────── on only while it's seen ─────────

    void OnSight()
    {
        if (!_opened || _closing || _lent) return;
        if (_sight.Seen) { if (_engine.IsRecording) { ShowTime(); _recTimer.Start(); } else if (_engine.Camera is null && !_starting) _ = Start(); return; }
        // Nobody can see it: the camera goes off right away. A video goes on until you stop it (that's what you asked for).
        _recTimer.Stop(); _countdown?.Cancel(); if (!_engine.IsRecording) _ = Stop();
    }
    void ShowTime() => _recTime.Text = (DateTime.Now - _recordStart) is { TotalHours: >= 1 } t ? t.ToString(@"h\:mm\:ss") : (DateTime.Now - _recordStart).ToString(@"mm\:ss");
    async Task WhenLost(string why) { await Stop(); if (!_closing) ShowProblem(CameraProblem.Failed, "The camera stopped: " + why); }

    /// <summary>The live picture itself is macOS' (in its layer). Off screen, for the checks, it's drawn here.</summary>
    void Paint() { if (_layer || _closing || Interlocked.Exchange(ref _painting, 1) == 1) return; try { if (Environment.TickCount64 - _painted < 90) return; _painted = Environment.TickCount64; if (_engine.Camera is not null && Cam.Newest(_engine.Handle) is { } b) { var was = _preview.Source as IDisposable; _preview.Source = b; was?.Dispose(); Lay(); } } finally { _painting = 0; } }
    long _painted;

    /// <summary>Where the picture is, for its layer, the grid and the code's frame.</summary>
    void Lay()
    {
        var r = PictureRect(); if (r.Width <= 0) return;
        if (_layer && _stage.TranslatePoint(default, this) is { } o) _engine.Place(r.Translate(o));
        else { _preview.Width = r.Width; _preview.Height = r.Height; _preview.Margin = new Thickness(r.X, r.Y, 0, 0); _mirror.ScaleY = _engine.Zoom; _mirror.ScaleX = _engine.Zoom * (Mirrored ? -1 : 1); _preview.Clip = new RectangleGeometry(new Rect(r.Width / 2 - r.Width / 2 / _engine.Zoom, r.Height / 2 - r.Height / 2 / _engine.Zoom, r.Width / _engine.Zoom, r.Height / _engine.Zoom)); }
        DrawGrid(); var under = new Thickness(0, 0, 0, Math.Max(0, _stage.Bounds.Height - r.Bottom)); _count.Margin = under;
    }
    void SetZoom(double z) { if (_engine.Camera is null) return; z = Math.Clamp(z, 1, 6); if (z < 1.03) z = 1; if (z == _engine.Zoom) return; _engine.Zoom = z; _zoomBtn.Text = z.ToString(z % 1 < 0.05 ? "0" : "0.0") + "×"; AutomationProperties.SetName(_zoomBtn, "Zoom"); _codeBox.IsVisible = false; Lay(); }
    void ToggleGrid() { _s.Grid = !_s.Grid; Save(); UpdateButtons(); DrawGrid(); }

    void ColorChrome()
    {
        // The viewfinder is always black; the top bar follows the Look (and hides the layer under the window).
        TopBar.Background = P.Background;
        foreach (var b in Actions.Children.OfType<GlassButton>()) b.SetForeground(P.Text);
        UpdateButtons();
    }

    void Save() => AppHost.Save(App, _s);

    // ───────── starting and stopping ─────────

    async Task Start()
    {
        if (_closing || _lent || !_sight.Seen) return;
        int version = ++_version;
        _countdown?.Cancel();
        _starting = true;
        try
        {
            if (CameraEngine.Access(false) == 0)
            {
                ShowMessage("Waiting for macOS…", "If macOS asks whether Camera may use your camera, click Allow.");
                await CameraEngine.AskAsync(false);
                if (version != _version) return;
            }
            else ShowMessage("Starting the camera…", null);
            if (CameraEngine.Access(false) != 2) { ShowProblem(CameraProblem.Denied, null); return; }
            _cameras = await Task.Run(CameraEngine.List);
            if (version != _version) return;
            if (_cameras.Count == 0) { ShowProblem(CameraProblem.NoCamera, null); return; }
            _cam = _cameras.FirstOrDefault(c => c.Id == _s.CameraId) ?? _cameras[0];
            _switch.IsVisible = _switch.IsEnabled = _cameras.Count > 1;
            SendEffect(); await _engine.StartAsync(_cam, Mirrored);
            if (version != _version || _closing || _lent || !_sight.Seen) { await _engine.StopAsync(); return; }
            HideMessage();
            Lay();
            UpdateButtons();
            _engine.Scan(_s.Mode == 2); if (_fxPanel.IsVisible) _engine.Look(true);
        }
        catch (CameraException ex) { if (version == _version) ShowProblem(ex.Problem, ex.Message); }
        finally { if (version == _version) _starting = false; }
    }

    async Task Stop()
    {
        ++_version;
        _starting = false;
        await _engine.StopAsync();
        _preview.Source = null;
        _codeBox.IsVisible = false;
    }

    // ───────── problems ─────────

    void ShowMessage(string text, string? detail)
    {
        _message.Children.Clear();
        var t = Ui.Text(text, 18, Brushes.White, FontWeights.SemiBold, wrap: true);
        t.TextAlignment = TextAlignment.Center;
        _message.Children.Add(t);
        if (detail is not null)
        {
            var d = Ui.Text(detail, 15, new SolidColorBrush(Color.FromArgb(0xB0, 0xFF, 0xFF, 0xFF)), wrap: true);
            d.TextAlignment = TextAlignment.Center;
            d.Margin = new Thickness(0, 10, 0, 0);
            _message.Children.Add(d);
        }
        _message.IsVisible = true;
    }

    void HideMessage() => _message.IsVisible = false;

    void ShowProblem(CameraProblem problem, string? detail)
    {
        _starting = false;
        _preview.Source = null;
        switch (problem)
        {
            case CameraProblem.NoCamera:
                ShowMessage("No camera found", "Connect a webcam or bring an iPhone near this Mac (Continuity Camera). It starts by itself when one is there.");
                break;
            case CameraProblem.Denied:
                ShowMessage("Camera access is turned off", "Turn on Arctolite Camera in System Settings › Privacy & Security › Camera, then click Try Again.");
                _message.Children.Add(MessageButton("Open Camera Settings", () => Mac.OpenUrl("x-apple.systempreferences:com.apple.preference.security?Privacy_Camera"), true));
                break;
            case CameraProblem.InUse:
                ShowMessage("The camera is busy", "Another app may be using it. Close that app, then click Try Again.");
                break;
            default:
                ShowMessage("The camera didn't start", detail);
                break;
        }
        _message.Children.Add(MessageButton("Try Again", () => _ = Start(), problem != CameraProblem.Denied));
    }

    static Control MessageButton(string text, Action act, bool accent)
    {
        var b = new GlassButton(null, text, accent: accent) { Margin = new Thickness(0, 16, 0, 0), HorizontalAlignment = HorizontalAlignment.Center, MinWidth = 220 };
        if (!accent) { b.SetRest(new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF))); b.SetForeground(Brushes.White); }
        b.Click += act;
        return b;
    }

    // ───────── modes ─────────

    void SetMode(int mode)
    {
        mode = Math.Clamp(mode, 0, Modes.Length - 1);
        if (_engine.IsRecording) return;
        _countdown?.Cancel(); _series?.Cancel();
        _s.Mode = mode; if (mode == 2) ShowEffects(false); SendEffect();
        Save();
        for (int i = 0; i < _modeLabels.Count; i++) _modeLabels[i].Foreground = i == mode ? YellowBrush : Brushes.White;
        // Slide the strip so the chosen mode sits in the middle.
        Anim.To(_modeShift, TranslateTransform.XProperty, (1 - mode) * 110, 280, Anim.Decelerate);
        bool qr = mode == 2;
        _shutter.Opacity = qr ? 0 : 1; _shutter.IsHitTestVisible = !qr;
        _shutterInner.Background = mode == 0 ? RedBrush : Brushes.White;
        AutomationProperties.SetName(_shutter, mode == 0 ? "Start recording" : "Take photo");
        _timerBtn.IsVisible = mode != 2; _kindBtn.IsVisible = mode == 1;
        _engine.Scan(qr);
        if (!qr) HideCode();
        UpdateButtons();
        Ui.Announce(_modeStrip, Modes[mode].ToLowerInvariant() + " mode");
    }

    void UpdateButtons()
    {
        bool torch = _engine.HasTorch;
        _flashBtn.IsVisible = _s.Mode == 1 || torch && _s.Mode == 0; _flashBtn.ToolTip = torch ? "Flash (F)" : "Flash: the screen lights up your face (F)";
        _flashBtn.GlyphText = _s.Flash ? G.Flash : G.FlashOff;
        _flashBtn.SetRest(_s.Flash ? new SolidColorBrush(Color.FromArgb(0x50, Yellow.R, Yellow.G, Yellow.B)) : Brushes.Transparent);
        AutomationProperties.SetName(_flashBtn, _s.Flash ? "Flash on" : "Flash off");
        _timerBtn.SetRest(_s.Timer > 0 ? new SolidColorBrush(Color.FromArgb(0x50, Yellow.R, Yellow.G, Yellow.B)) : Brushes.Transparent);
        AutomationProperties.SetName(_timerBtn, _s.Timer > 0 ? $"Timer {_s.Timer} seconds" : "Timer off");
        _timerBtn.ToolTip = _s.Timer > 0 ? $"Timer: {_s.Timer} s (T)" : "Timer: off (T)";
        _gridBtn.SetRest(_s.Grid ? new SolidColorBrush(Color.FromArgb(0x50, 0x80, 0x80, 0x80)) : Brushes.Transparent);
        AutomationProperties.SetName(_gridBtn, _s.Grid ? "Grid on" : "Grid off");
        _kindBtn.GlyphText = KindGlyph(_s.Kind); _kindBtn.SetRest(_s.Kind > 0 ? new SolidColorBrush(Color.FromArgb(0x50, Yellow.R, Yellow.G, Yellow.B)) : Brushes.Transparent); _kindBtn.ToolTip = "The shutter takes: " + Kinds[_s.Kind].ToLowerInvariant();
        _mirrorBtn.SetRest(Mirrored ? Lit : Soft); _mirrorBtn.ToolTip = Mirrored ? "Mirrored, as in a mirror (M)" : "Not mirrored, as others see it (M)"; AutomationProperties.SetItemStatus(_mirrorBtn, Mirrored ? "On" : "Off"); _fxBtn.SetRest(_effect != 0 || _fxPanel.IsVisible ? Lit : Soft); _fxBtn.IsVisible = _s.Mode != 2; _fxBtn.ToolTip = _effect == 0 ? "Effects (E)" : $"Effect: {CameraEffects.Name(_effect)} (E)";
        SetSubtitle(string.Join(" · ", new[] { _s.Mode == 1 && _s.Kind > 0 ? Kinds[_s.Kind] : null, _s.Mode != 2 && _s.Timer > 0 ? $"Timer {_s.Timer} s" : null, _s.Mode != 2 && _effect != 0 ? CameraEffects.Name(_effect) : null, Sounding() }.OfType<string>()));
    }
    string? Sounding() => _s.Mode == 0 && !_s.Sound ? "Videos without sound" : _s.Mode == 0 && _soundRefused ? "Videos without sound (no microphone access)" : null;

    void ToggleFlash() { _s.Flash = !_s.Flash; Save(); UpdateButtons(); Toast(_s.Flash ? "Flash on" : "Flash off"); }

    void CycleTimer()
    {
        _s.Timer = _s.Timer switch { 0 => 3, 3 => 10, _ => 0 };
        Save();
        UpdateButtons();
        Toast(_s.Timer == 0 ? "Timer off" : $"Timer: {_s.Timer} seconds");
    }

    /// <summary>Rule-of-thirds lines over the picture itself.</summary>
    void DrawGrid()
    {
        _gridLines.Children.Clear();
        if (!_s.Grid) return;
        var r = PictureRect();
        if (r.Width <= 0) return;
        var stroke = new SolidColorBrush(Color.FromArgb(0x80, 0xFF, 0xFF, 0xFF));
        for (int i = 1; i <= 2; i++)
        {
            _gridLines.Children.Add(new Line { StartPoint = new Point(r.X + r.Width * i / 3, r.Y), EndPoint = new Point(r.X + r.Width * i / 3, r.Bottom), Stroke = stroke, StrokeThickness = 1 });
            _gridLines.Children.Add(new Line { StartPoint = new Point(r.X, r.Y + r.Height * i / 3), EndPoint = new Point(r.Right, r.Y + r.Height * i / 3), Stroke = stroke, StrokeThickness = 1 });
        }
    }

    /// <summary>Where the picture is drawn inside the stage (it's letterboxed to keep its shape).</summary>
    Rect PictureRect()
    {
        double sw = _stage.Bounds.Width, sh = _stage.Bounds.Height;
        double fw = _engine.Width > 0 ? _engine.Width : 16, fh = _engine.Height > 0 ? _engine.Height : 9;
        if (sw <= 0 || sh <= 0) return default;
        // Above the shutter's bar when there's room for it, so nothing of the picture is hidden.
        double bar = _bottom.Bounds.Height; if (sh - bar >= 170) sh -= bar;
        double k = Math.Min(sw / fw, sh / fh);
        return new Rect((sw - fw * k) / 2, (sh - fh * k) / 2, fw * k, fh * k);
    }

    // ───────── shutter ─────────

    void Shutter()
    {
        if (_engine.Camera is null || _starting) return;
        if (_series is not null) { _series.Cancel(); return; }
        if (_countdown is not null) { _countdown.Cancel(); return; } // clicking again cancels the self-timer
        if (_s.Mode == 0) { if (_engine.IsRecording) _ = StopRecording(); else _ = StartRecording(); }
        else if (_s.Mode == 1) _ = TakePhoto();
    }

    async Task TakePhoto()
    {
        if (_busy) return;
        _busy = true;
        try
        {
            if (_s.Timer > 0 && !await Countdown(_s.Timer)) return;
            if (_engine.Camera is null) return;
            var stop = _s.Kind == 0 ? null : _series = new CancellationTokenSource(); string? path = null; bool lit = _s.Flash;
            if (lit) await Light(true);
            // A mirrored picture is saved the way it looked (or as others see you, if you chose that).
            try
            {
                if (_s.Kind == 1) path = await TakeFour(stop!.Token);
                else if (_s.Kind == 2) { FlashEffect(); path = await TakeBurst(stop!.Token); }
                else { var to = await Task.Run(() => NewPath("IMG", _s.Heic ? ".heic" : ".jpg")); if (!lit) FlashEffect(); await _engine.PhotoAsync(to, _s.Heic, SaveMirrored); path = to; }
            }
            finally { if (lit) await Light(false); _series = null; }
            if (path is null || _closing) return;
            Saved(path); var said = _s.Kind == 2 ? $"{_burst} photos saved" : "Photo saved";
            if (_s.Kind != 2 && ArctoliteApps.Installed("ai")) Toast(said, "Ask AI about this picture", () => ArctoliteApps.Open("ai", path)); else Toast(said);
        }
        catch (OperationCanceledException) { Toast("Stopped"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn("Camera photo: " + ex.Message); if (!_closing && _sight.Seen) Toast("Couldn't save the photo: " + ex.Message); }
        finally { _busy = false; }
    }

    void Saved(string path) { ShowThumb(path); ListShots(path); }
    /// <summary>A photo from the menu bar's mirror.</summary>
    internal async Task SaveFrom(CameraEngine e, bool mirrored)
    {
        try { var to = await Task.Run(() => NewPath("IMG", _s.Heic ? ".heic" : ".jpg")); await e.PhotoAsync(to, _s.Heic, mirrored && _s.MirrorFront); Saved(to); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn("Mirror photo: " + ex.Message); Toast("Couldn't save the photo: " + ex.Message); }
    }

    static string NewPath(string prefix, string ext)
    {
        var dir = Directory.CreateDirectory(CameraEngine.Folder).FullName;
        var name = $"{prefix}_{DateTime.Now:yyyyMMdd_HHmmss}";
        var path = Path.Combine(dir, name + ext);
        for (int i = 2; File.Exists(path); i++) path = Path.Combine(dir, $"{name}_{i}{ext}");
        return path;
    }

    void FlashEffect()
    {
        Anim.Set(_flashFx, OpacityProperty, 0.85);
        Anim.Fade(_flashFx, 0, 260);
        Anim.To(_shutterInner, WidthProperty, 64, 220, Anim.Spring, from: 52);
        Anim.To(_shutterInner, HeightProperty, 64, 220, Anim.Spring, from: 52);
    }

    /// <summary>The self-timer's big 3 – 2 – 1 (click the shutter to cancel). False when cancelled.</summary>
    async Task<bool> Countdown(int seconds)
    {
        var cts = _countdown = new CancellationTokenSource();
        try
        {
            _count.IsVisible = true;
            for (int i = seconds; i > 0; i--)
            {
                _count.Text = i.ToString();
                _count.Opacity = 1;
                Anim.Fade(_count, 0.25, 900);
                await Task.Delay(1000, cts.Token);
            }
            return true;
        }
        catch (TaskCanceledException) { Toast("Timer cancelled"); return false; }
        finally
        {
            _count.IsVisible = false;
            if (_countdown == cts) _countdown = null;
        }
    }

    async Task StartRecording()
    {
        if (_busy || _engine.IsRecording) return;
        _busy = true;
        try
        {
            if (_s.Timer > 0 && (!await Countdown(_s.Timer) || _engine.Camera is null)) return; ShowEffects(false);
            // The microphone is on only while a video is recorded, so this is when macOS asks for it.
            if (_s.Sound && CameraEngine.Access(true) == 0) { Toast("If macOS asks whether Camera may use the microphone, click Allow."); await CameraEngine.AskAsync(true); }
            bool sound = _s.Sound && CameraEngine.Access(true) == 2;
            _soundRefused = _s.Sound && !sound;
            UpdateButtons();
            if (_engine.Camera is null || _closing) return;
            if (_s.Flash && _engine.HasTorch) _engine.Torch(true);
            await _engine.RecordAsync(await Task.Run(() => NewPath("VID", ".mp4")), sound, SaveMirrored, _s.MicId);
            _recordStart = DateTime.Now;
            _recTime.Text = "00:00";
            _recPill.IsVisible = true;
            if (_sight.Seen) _recTimer.Start();
            _modeStrip.Opacity = 0.3;
            _thumb.Opacity = 0.3;
            _switch.IsEnabled = _mirrorBtn.IsEnabled = _fxBtn.IsEnabled = false; _strip.Opacity = 0.3;
            Anim.To(_shutterInner, WidthProperty, 32, 220, Anim.Spring);
            Anim.To(_shutterInner, HeightProperty, 32, 220, Anim.Spring);
            _shutterInner.CornerRadius = new CornerRadius(8);
            AutomationProperties.SetName(_shutter, "Stop recording");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _engine.Torch(false);
            Log.Warn("Camera record: " + ex.Message);
            Toast("Couldn't start recording: " + ex.Message);
        }
        finally { _busy = false; }
    }

    async Task StopRecording()
    {
        if (!_engine.IsRecording) return;
        var (path, _, why) = await _engine.StopRecordingAsync();
        ShowStopped(path);
        if (why.Length > 0) Toast(path is null ? "The video couldn't be finished: " + why : why);
        if (!_sight.Seen) await Stop();
    }

    void ShowStopped(string? path)
    {
        _engine.Torch(false);
        _recTimer.Stop();
        _recPill.IsVisible = false;
        _modeStrip.Opacity = 1;
        _thumb.Opacity = 1;
        _switch.IsEnabled = _cameras.Count > 1; _mirrorBtn.IsEnabled = _fxBtn.IsEnabled = true; _strip.Opacity = 1;
        Anim.To(_shutterInner, WidthProperty, 64, 220, Anim.Spring);
        Anim.To(_shutterInner, HeightProperty, 64, 220, Anim.Spring);
        _shutterInner.CornerRadius = new CornerRadius(32);
        AutomationProperties.SetName(_shutter, "Start recording");
        if (path is not null && File.Exists(path)) Saved(path);
    }

    async void SwitchCamera()
    {
        if (_cameras.Count < 2 || _engine.IsRecording || _starting || _busy) return;
        int i = _cam is null ? 0 : _cameras.FindIndex(c => c.Id == _cam.Id);
        _cam = _cameras[(i + 1) % _cameras.Count];
        _s.CameraId = _cam.Id;
        Save();
        // A quick fade while the other camera starts.
        Anim.Fade(_preview, 0, 120);
        await Start();
        Anim.Fade(_preview, 1, 200);
        Toast(_cam.Name);
    }

    /// <summary>All cameras by name; the one in use is marked. Looked up again, so one that was just plugged in is there too.</summary>
    internal async void ChooseCamera()
    {
        if (Sheets.IsOpen || _busy) return; if (_engine.IsRecording) { Toast("Stop the video first, then choose another camera."); return; } var l = await Task.Run(CameraEngine.List); if (_closing || _engine.IsRecording) return; _cameras = l; _switch.IsVisible = _switch.IsEnabled = l.Count > 1; if (l.Count == 0) { Toast("No camera is connected."); return; }
        ShowMenu(l.Select(c => new MenuItemSpec(c.Id == _cam?.Id ? G.Check : "", c.Name, () => _ = Use(c))).ToList(), _switch.IsEffectivelyVisible ? _switch : _moreBtn, "Cameras");
    }
    async Task Use(CameraInfo c)
    {
        if (c.Id == _cam?.Id && _engine.Camera is not null || _engine.IsRecording || _starting || _busy) return; _cam = c; _s.CameraId = c.Id; Save(); Anim.Fade(_preview, 0, 120); await Start(); Anim.Fade(_preview, 1, 200); if (_cam is { } now) Toast(now.Id == c.Id ? c.Name : $"“{c.Name}” isn't connected any more");
    }

    // ───────── last shot ─────────

    async void ShowThumb(string path)
    {
        _lastShot = path; FillStrip();
        Avalonia.Media.Imaging.Bitmap? img = null;
        try
        {
            img = IsVideo(path) ? await Task.Run(() => Cam.Thumb(path, 120)) : await Images.LoadAsync(path, 120);
        }
        catch (Exception ex) { Log.Info("Camera thumbnail: " + ex.Message); }
        if (_lastShot != path) return;
        if (img is null) { _thumb.Child = Ui.Icon(IsVideo(path) ? G.Video : G.Picture, 22, Brushes.White); return; }
        _thumb.Child = new Image { Source = img, Stretch = Stretch.UniformToFill };
        var pop = new ScaleTransform(0.6, 0.6);
        _thumb.RenderTransformOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative);
        _thumb.RenderTransform = pop;
        Anim.Scale(pop, 1, 320, Anim.Spring);
    }

    internal static bool IsVideo(string path) => Path.GetExtension(path).ToLowerInvariant() is ".mp4" or ".mov";
    static void ShowFolder() { Directory.CreateDirectory(CameraEngine.Folder); Mac.OpenFile(CameraEngine.Folder); }

    /// <summary>Shows the last shot in Arctolite Photos (or Player for a video) when it's installed, else in what macOS uses.</summary>
    void OpenLastShot()
    {
        if (_engine.IsRecording) return;
        if (_lastShot is null || !File.Exists(_lastShot)) { ShowFolder(); return; }
        OpenShot(_lastShot);
    }

    /// <summary>The ⋯ menu (and a right click on the last shot).</summary>
    void ShowMore()
    {
        var shot = _lastShot is { } l && File.Exists(l) ? l : null; var items = new List<MenuItemSpec>();
        items.Add(new("sf:photo.stack", "Look at the Last Shots", () => Look(shot), Enabled: shot is not null)); if (shot is not null) { items.Add(new("sf:square.and.arrow.up", IsVideo(shot) ? "Share Last Video…" : "Share Last Photo…", () => Share(shot, _moreBtn))); }
        if (shot is not null) { items.Add(new(IsVideo(shot) ? G.Video : G.Picture, IsVideo(shot) ? "Open Last Video" : "Open Last Photo", OpenLastShot)); if (!IsVideo(shot) && ArctoliteApps.Installed("ai")) items.Add(new("sf:sparkles", "Ask Arctolite AI About It", () => ArctoliteApps.Open("ai", shot))); }
        items.Add(new(G.Folder, "Show in Finder", () => { if (shot is not null) Mac.Reveal(shot); else ShowFolder(); }));
        if (_cameras.Count > 1) items.Add(new(G.SwitchCam, "Choose a Camera…", ChooseCamera, Hint: _cam?.Name, Enabled: !_engine.IsRecording));
        if (_engine.HasMacEffects) items.Add(new("sf:person.and.background.dotted", "macOS Video Effects…", Cam.cam_mac_effects_show, Hint: "Portrait, studio light"));
        items.Add(new("sf:web.camera", "Mirror in a Small Window", MenuMirror.Show));
        items.Add(new(G.Settings, "Settings…", ShowSettings));
        ShowMenu(items, _moreBtn);
    }

    /// <summary>Only ever after a click on a card's button. Phone numbers and texts go to the app macOS has for them.</summary>
    static void OpenLink(string uri)
    {
        if (OpenedStandIn is { } see) { see(uri); return; }
        if (uri.StartsWith("tel:") || uri.StartsWith("sms:")) { if (Mac.Quiet) return; var i = new System.Diagnostics.ProcessStartInfo("/usr/bin/open") { UseShellExecute = false }; i.ArgumentList.Add(uri); System.Diagnostics.Process.Start(i)?.Dispose(); }
        else Mac.OpenUrl(uri);
    }

    // ───────── QR codes ─────────

    /// <summary>Vision looked at the picture (a few times a second, only in this mode): what it found, or nothing.</summary>
    void OnCode(SeenCode? c)
    {
        if (_s.Mode != 2 || _engine.Camera is null) return;
        if (c is null) { if ((DateTime.Now - _codeSeen).TotalSeconds > 1.2) _codeBox.IsVisible = false; return; }
        _codeSeen = DateTime.Now;
        // A yellow box around the code on screen, where the picture is mirrored and zoomed.
        var r = PictureRect(); double z = _engine.Zoom, x = Mirrored ? 1 - c.At.Right : c.At.X; var at = new Rect(r.X + r.Width * (0.5 + (x - 0.5) * z), r.Y + r.Height * (0.5 + (c.At.Y - 0.5) * z), c.At.Width * r.Width * z, c.At.Height * r.Height * z);
        if (at.Height < 20) at = at.Inflate(new Thickness(0, 30)); at = at.Inflate(12).Intersect(r); Canvas.SetLeft(_codeBox, at.X); Canvas.SetTop(_codeBox, at.Y); _codeBox.Width = Math.Max(40, at.Width); _codeBox.Height = Math.Max(40, at.Height); _codeBox.IsVisible = true;
        if (c.Text != _shownCode) ShowCode(c);
    }
    static string KindName(string k) => k switch { "QR" or "MicroQR" => "QR code", "EAN13" => "EAN-13", "EAN8" => "EAN-8", "UPCE" => "UPC-E", "Code128" => "Code 128", "DataMatrix" => "Data Matrix", "PDF417" or "MicroPDF417" => "PDF417", "ITF14" or "I2of5" or "I2of5Checksum" => "ITF", _ => k.StartsWith("Code39") ? "Code 39" : k };

    void ShowCode(SeenCode r)
    {
        _shownCode = r.Text;
        var c = CodeContent.From(r.Text, r.Kind is "QR" or "MicroQR");
        var s = new StackPanel();
        var head = new DockPanel();
        var close = new GlassButton(G.Close, null, circle: true, glyphSize: 13) { Width = 40, Height = 40, MinWidth = 40, MinHeight = 40 };
        close.SetRest(new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)));
        close.SetForeground(Brushes.White);
        AutomationProperties.SetName(close, "Dismiss");
        close.Click += HideCode;
        DockPanel.SetDock(close, Dock.Right);
        head.Children.Add(close);
        head.Children.Add(Ui.Text(KindName(r.Kind) + " · " + c.Kind, 13, YellowBrush, FontWeights.SemiBold));
        s.Children.Add(head);
        var text = Ui.Text(c.Display, 17, Brushes.White, FontWeights.SemiBold, wrap: true);
        text.MaxHeight = 120;
        text.Margin = new Thickness(0, 4, 0, 12);
        s.Children.Add(text);
        var buttons = new WrapPanel();
        if (c.OpenUri is { } open)
        {
            var b = new GlassButton(c.Kind == "Wi-Fi network" ? G.Settings : G.Globe, c.Kind switch { "Website" => "Open Link", "Email" => "Write Email", "Phone number" => "Call", "Wi-Fi network" => "Wi-Fi Settings", "Location" => "Show on Map", "Product barcode" => "Search the Web", "Text message" => "Send Text", _ => "Open" }, accent: true) { Margin = new Thickness(0, 0, 10, 0) };
            b.Click += () => OpenLink(open);
            buttons.Children.Add(b);
        }
        if (c.SecondaryCopy is { } secret)
        {
            var p = new GlassButton(G.Copy, c.SecondaryLabel ?? "Copy") { Margin = new Thickness(0, 0, 10, 0) };
            p.SetRest(new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)));
            p.SetForeground(Brushes.White);
            p.Click += () => Copy(secret, "Password copied");
            buttons.Children.Add(p);
        }
        var copy = new GlassButton(G.Copy, "Copy");
        copy.SetRest(new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)));
        copy.SetForeground(Brushes.White);
        copy.Click += () => Copy(c.CopyText ?? r.Text, "Copied");
        buttons.Children.Add(copy);
        s.Children.Add(buttons);
        _codeCard.Child = s;
        _codeCard.IsVisible = true;
        var move = new TranslateTransform(0, 30);
        _codeCard.RenderTransform = move;
        _codeCard.Opacity = 0;
        Anim.Fade(_codeCard, 1, 160);
        Anim.To(move, TranslateTransform.YProperty, 0, 320, Anim.Spring);
        Ui.Announce(_codeCard, c.Kind + ": " + c.Display);
    }

    void HideCode()
    {
        _shownCode = null;
        _codeBox.IsVisible = false;
        if (_codeCard.IsVisible) Anim.Fade(_codeCard, 0, 140, () => { if (_shownCode is null) _codeCard.IsVisible = false; });
    }

    void Copy(string text, string done) { _ = Ui.Copy(this, text); Toast(done); }

    // ───────── settings ─────────

    internal async void ShowSettings()
    {
        if (Sheets.IsOpen || _engine.IsRecording) return;
        await SettingsSheet(_s.Look, l => { _s.Look = l; Save(); }, s =>
        {
            if (_cameras.Count > 1)
            {
                s.Children.Add(SettingsCaption("Camera"));
                var chips = new ChoiceChips(_cameras.Select(c => c.Name).ToList(), Math.Max(0, _cameras.FindIndex(c => c.Id == _cam?.Id)));
                chips.SelectionChanged += async i => { _s.CameraId = _cameras[i].Id; Save(); await Start(); };
                s.Children.Add(chips);
            }
            s.Children.Add(SettingsCaption("Photos"));
            var kind = new ChoiceChips(["JPEG (opens everywhere)", "HEIC (half the size)"], _s.Heic ? 1 : 0);
            kind.SelectionChanged += i => { _s.Heic = i == 1; Save(); };
            s.Children.Add(kind);
            s.Children.Add(SwitchRow("Mirror front camera", "A mirrored picture is saved the way you see it. Off: photos and videos are as others see you", _s.MirrorFront, on => { _s.MirrorFront = on; Save(); }));
            s.Children.Add(SwitchRow("Grid", "Lines that split the picture into thirds", _s.Grid, on => { _s.Grid = on; Save(); UpdateButtons(); DrawGrid(); }));
            s.Children.Add(SwitchRow("Sound in videos", "The microphone is on only while a video is recorded", _s.Sound, on => { _s.Sound = on; Save(); UpdateButtons(); }));
            var mics = CameraEngine.Mics(); if (mics.Count > 1) { s.Children.Add(SettingsCaption("Microphone")); var mic = new ChoiceChips(["The Mac's usual one", .. mics.Select(m => m.Name)], mics.FindIndex(m => m.Id == _s.MicId) + 1); mic.SelectionChanged += i => { _s.MicId = i == 0 ? null : mics[i - 1].Id; Save(); }; s.Children.Add(mic); }
            s.Children.Add(SettingsCaption("Menu bar")); var keys = new GlassButton(null, "") { IsVisible = _s.MenuMirror }; var trouble = Ui.Text("", 13, Skin.SubText, wrap: true); void Name() { keys.Text = MenuMirror.KeyLabel is { } k ? "Shortcut: " + k : "Choose a Shortcut…"; AutomationProperties.SetName(keys, "Shortcut for the mirror"); trouble.Text = MenuMirror.Trouble ?? ""; trouble.IsVisible = MenuMirror.Trouble is not null; keys.IsVisible = _s.MenuMirror; }
            s.Children.Add(SwitchRow("Mirror in the menu bar", "A small mirror for a look before a call, even when this window is closed. The camera is on only while it's open", _s.MenuMirror, on => { _s.MenuMirror = on; Save(); MenuMirror.Apply(this); Name(); }));
            keys.Margin = new Thickness(0, 10, 0, 0); keys.HorizontalAlignment = HorizontalAlignment.Left; keys.Click += async () => { if (await ShortcutPick.Ask(Sheets, MenuMirror.KeyLabel ?? "") is { } k) { _s.MirrorKey = k.Keys.Code; _s.MirrorMods = k.Keys.Mods; _s.MirrorKeyName = k.Name; Save(); } MenuMirror.Apply(this); Name(); }; s.Children.Add(keys); s.Children.Add(trouble); Name();
            s.Children.Add(SettingsCaption("Saved to"));
            var where = new DockPanel();
            var open = new GlassButton(G.Folder, "Show in Finder") { Margin = new Thickness(10, 0, 0, 0) };
            open.Click += ShowFolder;
            DockPanel.SetDock(open, Dock.Right);
            where.Children.Add(open);
            where.Children.Add(Ui.Text("Pictures › Arctolite Camera", 14, Skin.Text, wrap: true));
            s.Children.Add(where);
            var hint = Ui.Text("Space takes a photo or starts and stops a video, ← → change mode, + − zoom, C switches camera, M mirrors, E effects, B one, four or a burst, T timer, G grid, F flash, L the last shots.", 13, Skin.SubText, wrap: true);
            hint.Margin = new Thickness(0, 14, 0, 0);
            s.Children.Add(hint);
        });
    }

    // ───────── keyboard ─────────

    void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.Handled || Sheets.IsOpen || Menu.IsOpen || FocusManager?.GetFocusedElement() is TextBox) return;
        if (_view.IsVisible) { if (_view.Key_(e.Key, e.KeyModifiers)) e.Handled = true; return; }
        if (e.KeyModifiers is not (KeyModifiers.None or KeyModifiers.Shift)) return;
        switch (e.Key)
        {
            case Key.Space when e.Source is not StackPanel { Tag: int }:
            case Key.Enter when FocusManager?.GetFocusedElement() is not GlassButton:
                Shutter(); e.Handled = true; break;
            case Key.Left: SetMode(_s.Mode - 1); e.Handled = true; break;
            case Key.Right: SetMode(_s.Mode + 1); e.Handled = true; break;
            case Key.C: SwitchCamera(); e.Handled = true; break;
            case Key.OemPlus or Key.Add: SetZoom(_engine.Zoom * 1.25); e.Handled = true; break;
            case Key.OemMinus or Key.Subtract: SetZoom(_engine.Zoom / 1.25); e.Handled = true; break;
            case Key.G: ToggleGrid(); e.Handled = true; break;
            case Key.Escape when _fxPanel.IsVisible: ShowEffects(false); e.Handled = true; break;
            case Key.M: ToggleMirror(); e.Handled = true; break;
            case Key.E: ToggleEffects(); e.Handled = true; break;
            case Key.B when _s.Mode == 1: _s.Kind = (_s.Kind + 1) % 3; Save(); UpdateButtons(); Toast(Kinds[_s.Kind]); e.Handled = true; break;
            case Key.L: Look(_lastShot); e.Handled = true; break;
            case Key.T when _s.Mode != 2: CycleTimer(); e.Handled = true; break;
            case Key.F when _flashBtn.IsVisible: ToggleFlash(); e.Handled = true; break;
        }
    }
}
