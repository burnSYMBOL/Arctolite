using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Arctolite.Services;
using Arctolite.UI.Apps.Music;
using Windows.Storage;
using Windows.Storage.Streams;
using ZXing;
using ZXing.Common;

namespace Arctolite.UI.Apps.Camera;

/// <summary>Arctolite Camera: one window (a camera can only be used by one window at a time).</summary>
public static class CameraApp
{
    public static ArctoliteAppInfo Info => ArctoliteApps.Get("camera");
    static CameraWindow? _window;

    public static void Open(string? arg)
    {
        if (_window is { } w)
        {
            if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
            w.Activate();
            return;
        }
        _window = new CameraWindow();
        _window.Closed += (_, _) => _window = null;
        _window.Show();
        _window.Activate();
    }
}

/// <summary>Arctolite Camera's settings (settings.json).</summary>
public sealed class CameraSettings : IAppLookSettings
{
    public AppLook Look { get; set; } = AppLook.Auto;
    /// <summary>0 video, 1 photo, 2 QR code.</summary>
    public int Mode { get; set; } = 1;
    public bool Grid { get; set; }
    /// <summary>Save front-camera photos as the mirror image you saw (iOS "Mirror Front Camera").</summary>
    public bool MirrorFront { get; set; } = true;
    /// <summary>Self-timer: 0, 3 or 10 seconds.</summary>
    public int Timer { get; set; }
    public bool Flash { get; set; }
    public string? CameraId { get; set; }
}

/// <summary>
/// Arctolite Camera's window, like the iPhone's Camera: the live picture fills the window, the modes (VIDEO · PHOTO ·
/// QR) sit above a big shutter button (swipe the picture or tap a mode to switch), the last shot is at the left
/// (tap to see it in Arctolite Photos) and the switch-camera button at the right. Photos and videos go to
/// Pictures\Camera Roll, like Windows' Camera app.
/// </summary>
public sealed class CameraWindow : AppWindow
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
    int _presentPending;
    WriteableBitmap? _bitmap;
    bool _busy, _recording, _starting;
    bool _audioRefused;
    string? _lastShot;
    DateTime _recordStart;
    CancellationTokenSource? _countdown;

    readonly Grid _stage = new() { Background = Brushes.Black, ClipToBounds = true };
    readonly Image _preview = new() { Stretch = Stretch.Uniform };
    readonly ScaleTransform _mirror = new(1, 1);
    readonly Canvas _gridLines = new() { IsHitTestVisible = false };
    readonly Canvas _overlay = new() { IsHitTestVisible = false };
    readonly Border _codeBox = new() { BorderBrush = YellowBrush, BorderThickness = new Thickness(3), CornerRadius = new CornerRadius(10), Visibility = Visibility.Collapsed };
    readonly Border _flashFx = new() { Background = Brushes.White, Opacity = 0, IsHitTestVisible = false };
    readonly TextBlock _count = new() { FontSize = 160, FontWeight = FontWeights.Light, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed, IsHitTestVisible = false };
    readonly StackPanel _message = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 520, Margin = new Thickness(24) };
    readonly Border _recPill = new() { CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 4, 12, 4), Background = RedBrush, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 12, 0, 0), Visibility = Visibility.Collapsed };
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
    readonly Border _codeCard = new() { VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 560, Margin = new Thickness(16, 0, 16, 190), CornerRadius = new CornerRadius(20), Padding = new Thickness(18, 14, 14, 14), Background = new SolidColorBrush(Color.FromArgb(0xEE, 0x1C, 0x1C, 0x1E)), Visibility = Visibility.Collapsed };
    GlassButton _flashBtn = null!, _timerBtn = null!, _gridBtn = null!;
    readonly DispatcherTimer _scanTimer = new() { Interval = TimeSpan.FromMilliseconds(280) };
    readonly DispatcherTimer _settle = new() { Interval = TimeSpan.FromMilliseconds(700) };
    readonly BarcodeReaderGeneric _reader = new()
    {
        AutoRotate = true,
        Options = new DecodingOptions
        {
            TryHarder = false,
            PossibleFormats = new List<BarcodeFormat>
            {
                BarcodeFormat.QR_CODE, BarcodeFormat.DATA_MATRIX, BarcodeFormat.AZTEC, BarcodeFormat.PDF_417,
                BarcodeFormat.EAN_13, BarcodeFormat.EAN_8, BarcodeFormat.UPC_A, BarcodeFormat.UPC_E,
                BarcodeFormat.CODE_128, BarcodeFormat.CODE_39, BarcodeFormat.ITF,
            },
        },
    };
    byte[]? _scanBuf;
    bool _scanning;
    string? _shownCode;
    DateTime _codeSeen;

    public CameraWindow() : base(CameraApp.Info, AppHost.Load<CameraSettings>(CameraApp.Info).Look, 1100, 780)
    {
        _s = AppHost.Load<CameraSettings>(App);
        _s.Mode = Math.Clamp(_s.Mode, 0, 2);
        MinWidth = 420;
        MinHeight = 480;

        // Top bar: flash, timer, grid, settings.
        _flashBtn = AddAction(G.FlashOff, "Flash", ToggleFlash);
        _flashBtn.Visibility = Visibility.Collapsed;
        _timerBtn = AddAction(G.Clock, "Timer", CycleTimer);
        _gridBtn = AddAction(G.Grid, "Grid", () => { _s.Grid = !_s.Grid; Save(); UpdateButtons(); DrawGrid(); });
        AddAction(G.Settings, "Settings", ShowSettings);

        // The picture.
        _preview.RenderTransformOrigin = new Point(0.5, 0.5);
        _preview.RenderTransform = _mirror;
        RenderOptions.SetBitmapScalingMode(_preview, BitmapScalingMode.Linear);
        AutomationProperties.SetName(_preview, "Camera preview");
        _stage.Children.Add(_preview);
        _stage.Children.Add(_gridLines);
        _overlay.Children.Add(_codeBox);
        _stage.Children.Add(_overlay);
        _stage.Children.Add(_count);
        _stage.Children.Add(_message);
        _stage.Children.Add(_flashFx);
        _stage.SizeChanged += (_, _) => DrawGrid();
        Body.Children.Add(_stage);

        // Recording time.
        var recRow = new StackPanel { Orientation = Orientation.Horizontal };
        recRow.Children.Add(new Ellipse { Width = 10, Height = 10, Fill = Brushes.White, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
        recRow.Children.Add(_recTime);
        _recPill.Child = recRow;
        Body.Children.Add(_recPill);
        _recTimer.Tick += (_, _) => _recTime.Text = (DateTime.Now - _recordStart).ToString(@"mm\:ss");

        // Bottom: modes, then last shot · shutter · switch camera.
        var bottom = new StackPanel();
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
        bottom.Children.Add(_modeStrip);
        var controls = new Grid { Margin = new Thickness(24, 10, 24, 0), MaxWidth = 520 };
        controls.ColumnDefinitions.Add(new ColumnDefinition());
        controls.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        controls.ColumnDefinitions.Add(new ColumnDefinition());
        _thumb.HorizontalAlignment = HorizontalAlignment.Left;
        AutomationProperties.SetName(_thumb, "Last photo or video");
        Kit.Pressable(_thumb, OpenLastShot);
        // Right-click the last photo: ask Arctolite AI about it.
        _thumb.MouseRightButtonUp += (_, e) =>
        {
            if (_lastShot is not { } shot || !File.Exists(shot) || !Arctolite.UI.Apps.AI.Suite.SuiteLink.IsImage(shot) || !Arctolite.UI.Apps.AI.Suite.SuiteLink.Available) return;
            e.Handled = true;
            ShowMenu(new List<MenuItemSpec> { new(Glyph.Smart, "Ask Arctolite AI about this picture", () => Arctolite.UI.Apps.AI.Suite.SuiteLink.AskAboutImage(shot)), new(G.Picture, "Open", OpenLastShot) }, _thumb);
        };
        controls.Children.Add(_thumb);
        _shutter.Child = _shutterInner;
        AutomationProperties.SetName(_shutter, "Take photo");
        Kit.Pressable(_shutter, Shutter);
        Grid.SetColumn(_shutter, 1);
        controls.Children.Add(_shutter);
        _switch = new GlassButton(G.SwitchCam, null, circle: true, glyphSize: 22) { Width = 56, Height = 56, MinWidth = 56, MinHeight = 56, HorizontalAlignment = HorizontalAlignment.Right };
        _switch.SetRest(new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)));
        _switch.SetForeground(Brushes.White);
        AutomationProperties.SetName(_switch, "Switch camera");
        _switch.ToolTip = "Switch camera (C)";
        _switch.Click += SwitchCamera;
        _switch.Visibility = Visibility.Hidden;
        Grid.SetColumn(_switch, 2);
        controls.Children.Add(_switch);
        bottom.Children.Add(controls);
        _bottom.Child = bottom;
        Body.Children.Add(_bottom);
        Body.Children.Add(_codeCard);

        // Swipe the picture sideways to change mode.
        Point down = default;
        bool pressed = false;
        _stage.MouseLeftButtonDown += (_, e) => { down = e.GetPosition(_stage); pressed = true; };
        _stage.MouseLeftButtonUp += (_, e) =>
        {
            if (!pressed) return;
            pressed = false;
            var dx = e.GetPosition(_stage).X - down.X;
            if (Math.Abs(dx) > 60 && !_recording) SetMode(_s.Mode + (dx < 0 ? 1 : -1));
        };

        _engine.FrameArrived += () =>
        {
            if (Interlocked.Exchange(ref _presentPending, 1) == 0) Dispatcher.BeginInvoke(DispatcherPriority.Render, Present);
        };
        _engine.Failed += msg => Dispatcher.BeginInvoke(() => { if (!_starting) ShowProblem(CameraProblem.Failed, "The camera stopped: " + msg); });
        _scanTimer.Tick += (_, _) => Scan();
        _settle.Tick += (_, _) => { _settle.Stop(); _ = MatchAudioToMode(); };

        LookChanged += ColorChrome;
        ColorChrome();
        SetMode(_s.Mode, restart: false);
        UpdateButtons();
        Loaded += async (_, _) => { LoadLastShot(); await Start(); };
        StateChanged += async (_, _) =>
        {
            // Let go of the camera while minimized (the light goes off); start again when you come back.
            if (WindowState == WindowState.Minimized && !_recording) await Stop();
            else if (WindowState != WindowState.Minimized && _engine.Camera is null && !_starting && _cam is not null) await Start();
        };
        Closing += async (_, e) =>
        {
            if (!_recording) return;
            e.Cancel = true;
            await StopRecording();
            Close();
        };
        // Settings › Privacy › Microphone switched: a video with sound stops (and is kept), and the camera restarts with or without sound.
        Action<bool> micSwitch = on => Dispatcher.BeginInvoke(async () =>
        {
            if (!on && _recording && _engine.HasAudio) await StopRecording();
            if (!_recording) await MatchAudioToMode();
        });
        Arctolite.Core.Settings.MicrophoneGate.Changed += micSwitch;
        Closed += (_, _) =>
        {
            Arctolite.Core.Settings.MicrophoneGate.Changed -= micSwitch;
            _scanTimer.Stop();
            _recTimer.Stop();
            _countdown?.Cancel();
            _ = _engine.StopAsync();
            Save();
        };
        PreviewKeyDown += OnKey;
    }

    void ColorChrome()
    {
        // The viewfinder is always black; the top bar follows the Look.
        foreach (var b in Actions.Children.OfType<GlassButton>()) b.SetForeground(P.Text);
        UpdateButtons();
    }

    void Save() => AppHost.Save(App, _s);

    // ───────── starting and stopping ─────────

    async Task Start()
    {
        int version = ++_version;
        _countdown?.Cancel();
        _starting = true;
        ShowMessage("Starting the camera…", null);
        try
        {
            _cameras = await CameraEngine.ListAsync();
            if (version != _version) return;
            if (_cameras.Count == 0) { ShowProblem(CameraProblem.NoCamera, null); return; }
            _cam = _cameras.FirstOrDefault(c => c.GroupId == _s.CameraId) ?? _cam ?? _cameras[0];
            _switch.Visibility = _cameras.Count > 1 ? Visibility.Visible : Visibility.Hidden;
            await _engine.StopAsync();
            bool audio = Arctolite.Core.Settings.MicrophoneGate.AllowAudio(_s.Mode == 0 && !_audioRefused);
            await _engine.StartAsync(_cam, audio);
            if (audio && !_engine.HasAudio) _audioRefused = true;
            if (version != _version) return;
            _mirror.ScaleX = _cam.FacesUser ? -1 : 1;
            HideMessage();
            UpdateButtons();
            if (_s.Mode == 2) _scanTimer.Start();
        }
        catch (CameraException ex) { if (version == _version) ShowProblem(ex.Problem, ex.Message); }
        catch (Exception ex)
        {
            Log.Warn("Camera start: " + ex);
            if (version == _version) ShowProblem(CameraProblem.Failed, ex.Message);
        }
        finally { if (version == _version) _starting = false; }
    }

    async Task Stop()
    {
        ++_version;
        _starting = false;
        _scanTimer.Stop();
        await _engine.StopAsync();
        _bitmap = null;
        _preview.Source = null;
    }

    /// <summary>Video needs the microphone; photos and codes don't (so the microphone light stays off).</summary>
    async Task MatchAudioToMode()
    {
        if (_recording || _starting || _engine.Camera is null) return;
        bool want = Arctolite.Core.Settings.MicrophoneGate.AllowAudio(_s.Mode == 0 && !_audioRefused);
        if (want == _engine.HasAudio) return;
        await Start();
    }

    void Present()
    {
        Interlocked.Exchange(ref _presentPending, 0);
        _engine.WithLatest((px, w, h) =>
        {
            if (_bitmap is null || _bitmap.PixelWidth != w || _bitmap.PixelHeight != h)
            {
                _bitmap = new WriteableBitmap(w, h, 96, 96, PixelFormats.Bgr32, null);
                _preview.Source = _bitmap;
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, DrawGrid);
            }
            _bitmap.WritePixels(new Int32Rect(0, 0, w, h), px, w * 4, 0);
        });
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
        _message.Visibility = Visibility.Visible;
    }

    void HideMessage() => _message.Visibility = Visibility.Collapsed;

    void ShowProblem(CameraProblem problem, string? detail)
    {
        _starting = false;
        _scanTimer.Stop();
        _preview.Source = null;
        _bitmap = null;
        switch (problem)
        {
            case CameraProblem.NoCamera:
                ShowMessage("No camera found", "Connect a webcam (or turn on the built-in one: some laptops have a switch or a key for it), then try again. If one is connected, check that it's enabled in Device Manager.");
                break;
            case CameraProblem.Denied:
                ShowMessage("Camera access is turned off", "Open Settings › Privacy & security › Camera, then turn on “Camera access” and “Let desktop apps access your camera”. Come back and tap Try Again.");
                _message.Children.Add(MessageButton("Open Camera Settings", () => OpenUri("ms-settings:privacy-webcam"), true));
                break;
            case CameraProblem.InUse:
                ShowMessage("The camera is busy", "Another app (a video call, Windows Camera) is using it. Close that app, then tap Try Again.");
                break;
            default:
                ShowMessage("The camera didn't start", detail);
                break;
        }
        _message.Children.Add(MessageButton("Try Again", () => _ = Start(), problem != CameraProblem.Denied));
    }

    static FrameworkElement MessageButton(string text, Action act, bool accent)
    {
        var b = new GlassButton(null, text, accent: accent) { Margin = new Thickness(0, 16, 0, 0), HorizontalAlignment = HorizontalAlignment.Center, MinWidth = 220 };
        if (!accent) { b.SetRest(new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF))); b.SetForeground(Brushes.White); }
        b.Click += act;
        return b;
    }

    // ───────── modes ─────────

    void SetMode(int mode, bool restart = true)
    {
        mode = Math.Clamp(mode, 0, Modes.Length - 1);
        if (_recording) return;
        _countdown?.Cancel();
        _s.Mode = mode;
        Save();
        for (int i = 0; i < _modeLabels.Count; i++) _modeLabels[i].Foreground = i == mode ? YellowBrush : Brushes.White;
        // Slide the strip so the chosen mode sits in the middle.
        Anim.To(_modeShift, TranslateTransform.XProperty, (1 - mode) * 110, 280, Anim.Decelerate);
        bool qr = mode == 2;
        _shutter.Visibility = qr ? Visibility.Hidden : Visibility.Visible;
        _shutterInner.Background = mode == 0 ? RedBrush : Brushes.White;
        AutomationProperties.SetName(_shutter, mode == 0 ? "Start recording" : "Take photo");
        _timerBtn.Visibility = mode == 1 ? Visibility.Visible : Visibility.Collapsed;
        if (qr) { if (_engine.Camera is not null) _scanTimer.Start(); }
        else { _scanTimer.Stop(); HideCode(); }
        UpdateButtons();
        Ui.Announce(_modeStrip, Modes[mode].ToLowerInvariant() + " mode");
        if (restart) { _settle.Stop(); _settle.Start(); }
    }

    void UpdateButtons()
    {
        bool torch = _engine.TorchSupported;
        _flashBtn.Visibility = torch && _s.Mode != 2 ? Visibility.Visible : Visibility.Collapsed;
        _flashBtn.GlyphText = _s.Flash ? G.Flash : G.FlashOff;
        _flashBtn.SetRest(_s.Flash ? new SolidColorBrush(Color.FromArgb(0x50, Yellow.R, Yellow.G, Yellow.B)) : Brushes.Transparent);
        AutomationProperties.SetName(_flashBtn, _s.Flash ? "Flash on" : "Flash off");
        _timerBtn.SetRest(_s.Timer > 0 ? new SolidColorBrush(Color.FromArgb(0x50, Yellow.R, Yellow.G, Yellow.B)) : Brushes.Transparent);
        AutomationProperties.SetName(_timerBtn, _s.Timer > 0 ? $"Timer {_s.Timer} seconds" : "Timer off");
        _timerBtn.ToolTip = _s.Timer > 0 ? $"Timer: {_s.Timer} s (T)" : "Timer: off (T)";
        _gridBtn.SetRest(_s.Grid ? new SolidColorBrush(Color.FromArgb(0x50, 0x80, 0x80, 0x80)) : Brushes.Transparent);
        AutomationProperties.SetName(_gridBtn, _s.Grid ? "Grid on" : "Grid off");
        SetSubtitle(_s.Mode == 1 && _s.Timer > 0 ? $"Timer {_s.Timer} s" : _s.Mode == 0 && _engine.Camera is not null && !_engine.HasAudio ? (Arctolite.Core.Settings.MicrophoneGate.Enabled ? "Videos without sound (no microphone access)" : "Videos without sound (" + Arctolite.Core.Settings.MicrophoneGate.OffMessage + ")") : null);
    }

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
            _gridLines.Children.Add(new Line { X1 = r.Left + r.Width * i / 3, X2 = r.Left + r.Width * i / 3, Y1 = r.Top, Y2 = r.Bottom, Stroke = stroke, StrokeThickness = 1 });
            _gridLines.Children.Add(new Line { X1 = r.Left, X2 = r.Right, Y1 = r.Top + r.Height * i / 3, Y2 = r.Top + r.Height * i / 3, Stroke = stroke, StrokeThickness = 1 });
        }
    }

    /// <summary>Where the picture is drawn inside the stage (it's letterboxed to keep its shape).</summary>
    Rect PictureRect()
    {
        double sw = _stage.ActualWidth, sh = _stage.ActualHeight;
        double fw = _bitmap?.PixelWidth ?? 16, fh = _bitmap?.PixelHeight ?? 9;
        if (sw <= 0 || sh <= 0) return Rect.Empty;
        double k = Math.Min(sw / fw, sh / fh);
        return new Rect((sw - fw * k) / 2, (sh - fh * k) / 2, fw * k, fh * k);
    }

    // ───────── shutter ─────────

    void Shutter()
    {
        if (_engine.Camera is null || _starting) return;
        if (_countdown is not null) { _countdown.Cancel(); return; } // tapping again cancels the self-timer
        if (_s.Mode == 0) { if (_recording) _ = StopRecording(); else _ = StartRecording(); }
        else if (_s.Mode == 1) _ = TakePhoto();
    }

    async Task TakePhoto()
    {
        if (_busy) return;
        _busy = true;
        try
        {
            if (_s.Timer > 0 && !await Countdown(_s.Timer)) return;
            bool torch = _s.Flash && _engine.TorchSupported;
            if (torch) { _engine.SetTorch(true); await Task.Delay(450); }
            var frame = _engine.CopyLatest();
            if (torch) _engine.SetTorch(false);
            if (frame is not { } f) { Toast("No picture yet. Wait a moment and try again."); return; }
            FlashEffect();
            var path = NewPath("IMG", ".jpg");
            bool mirror = _cam?.FacesUser == true && _s.MirrorFront;
            await Task.Run(() => SaveJpeg(f.pixels, f.w, f.h, path, mirror));
            ShowThumb(path);
            if (Arctolite.UI.Apps.AI.Suite.SuiteLink.Available)
                Toast("Photo saved", "Ask AI about this picture", () => Arctolite.UI.Apps.AI.Suite.SuiteLink.AskAboutImage(path));
        }
        catch (Exception ex) { Log.Warn("Camera photo: " + ex); Toast("Couldn't save the photo: " + ex.Message); }
        finally { _busy = false; }
    }

    static void SaveJpeg(byte[] px, int w, int h, string path, bool mirror)
    {
        BitmapSource src = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, px, w * 4);
        // The preview of a camera facing you is a mirror image; save it the way it looked (or as others see you).
        if (mirror) src = new TransformedBitmap(src, new ScaleTransform(-1, 1));
        var enc = new JpegBitmapEncoder { QualityLevel = 93 };
        enc.Frames.Add(BitmapFrame.Create(src));
        var tmp = path + ".part";
        using (var f = File.Create(tmp)) enc.Save(f);
        File.Move(tmp, path);
    }

    string NewPath(string prefix, string ext)
    {
        var dir = CameraEngine.CameraRoll();
        var name = $"{prefix}_{DateTime.Now:yyyyMMdd_HHmmss}";
        var path = System.IO.Path.Combine(dir, name + ext);
        for (int i = 2; File.Exists(path); i++) path = System.IO.Path.Combine(dir, $"{name}_{i}{ext}");
        return path;
    }

    void FlashEffect()
    {
        Anim.Set(_flashFx, OpacityProperty, 0.85);
        Anim.Fade(_flashFx, 0, 260);
        Anim.To(_shutterInner, WidthProperty, 64, 220, Anim.Spring, from: 52);
        Anim.To(_shutterInner, HeightProperty, 64, 220, Anim.Spring, from: 52);
    }

    /// <summary>The self-timer's big 3 – 2 – 1 (tap the shutter to cancel). False when cancelled.</summary>
    async Task<bool> Countdown(int seconds)
    {
        var cts = _countdown = new CancellationTokenSource();
        try
        {
            _count.Visibility = Visibility.Visible;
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
            _count.Visibility = Visibility.Collapsed;
            if (_countdown == cts) _countdown = null;
        }
    }

    async Task StartRecording()
    {
        if (_busy || _recording) return;
        _busy = true;
        try
        {
            if (_s.Flash && _engine.TorchSupported) _engine.SetTorch(true);
            var path = await _engine.StartRecordingAsync(CameraEngine.CameraRoll(), $"VID_{DateTime.Now:yyyyMMdd_HHmmss}.mp4");
            _lastRecording = path;
            _recording = true;
            _recordStart = DateTime.Now;
            _recTime.Text = "00:00";
            _recPill.Visibility = Visibility.Visible;
            _recTimer.Start();
            _modeStrip.Opacity = 0.3;
            _thumb.Opacity = 0.3;
            _switch.IsEnabled = false;
            Anim.To(_shutterInner, WidthProperty, 32, 220, Anim.Spring);
            Anim.To(_shutterInner, HeightProperty, 32, 220, Anim.Spring);
            _shutterInner.CornerRadius = new CornerRadius(8);
            AutomationProperties.SetName(_shutter, "Stop recording");
        }
        catch (Exception ex)
        {
            _engine.SetTorch(false);
            Log.Warn("Camera record: " + ex);
            Toast("Couldn't start recording: " + ex.Message);
        }
        finally { _busy = false; }
    }

    string? _lastRecording;

    async Task StopRecording()
    {
        if (!_recording) return;
        _recording = false;
        _recTimer.Stop();
        _recPill.Visibility = Visibility.Collapsed;
        _modeStrip.Opacity = 1;
        _thumb.Opacity = 1;
        _switch.IsEnabled = true;
        Anim.To(_shutterInner, WidthProperty, 64, 220, Anim.Spring);
        Anim.To(_shutterInner, HeightProperty, 64, 220, Anim.Spring);
        _shutterInner.CornerRadius = new CornerRadius(32);
        AutomationProperties.SetName(_shutter, "Start recording");
        try
        {
            await _engine.StopRecordingAsync();
            _engine.SetTorch(false);
            if (_lastRecording is { } p && File.Exists(p)) ShowThumb(p);
        }
        catch (Exception ex) { Toast("The video couldn't be finished: " + ex.Message); }
    }

    async void SwitchCamera()
    {
        if (_cameras.Count < 2 || _recording || _starting) return;
        int i = _cam is null ? 0 : _cameras.FindIndex(c => c.GroupId == _cam.GroupId);
        _cam = _cameras[(i + 1) % _cameras.Count];
        _s.CameraId = _cam.GroupId;
        Save();
        // A quick fade while the other camera starts.
        Anim.Fade(_preview, 0, 120);
        await Start();
        Anim.Fade(_preview, 1, 200);
        Toast(_cam.Label);
    }

    // ───────── last shot ─────────

    async void LoadLastShot()
    {
        var last = await Task.Run(() =>
        {
            try
            {
                return new DirectoryInfo(CameraEngine.CameraRoll()).EnumerateFiles()
                    .Where(f => f.Extension.ToLowerInvariant() is ".jpg" or ".jpeg" or ".png" or ".heic" or ".mp4")
                    .OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault()?.FullName;
            }
            catch { return null; }
        });
        if (last is not null && _lastShot is null) ShowThumb(last);
    }

    async void ShowThumb(string path)
    {
        _lastShot = path;
        BitmapSource? img = null;
        try
        {
            if (System.IO.Path.GetExtension(path).Equals(".mp4", StringComparison.OrdinalIgnoreCase))
            {
                var file = await StorageFile.GetFileFromPathAsync(path);
                using var thumb = await file.GetThumbnailAsync(Windows.Storage.FileProperties.ThumbnailMode.VideosView, 120);
                if (thumb is not null && thumb.Size > 0)
                {
                    var bytes = new byte[thumb.Size];
                    using (var reader = new DataReader(thumb.GetInputStreamAt(0)))
                    {
                        await reader.LoadAsync((uint)thumb.Size);
                        reader.ReadBytes(bytes);
                    }
                    img = await Images.LoadAsync(null, 120, bytes);
                }
            }
            else img = await Images.LoadAsync(path, 120);
        }
        catch (Exception ex) { Log.Info("Camera thumbnail: " + ex.Message); }
        if (_lastShot != path) return;
        if (img is null) { _thumb.Child = Ui.Icon(System.IO.Path.GetExtension(path).Equals(".mp4", StringComparison.OrdinalIgnoreCase) ? G.Video : G.Picture, 22, Brushes.White); return; }
        _thumb.Child = new Image { Source = img, Stretch = Stretch.UniformToFill };
        _thumb.Clip = new RectangleGeometry(new Rect(0, 0, 58, 58), 10, 10);
        var pop = new ScaleTransform(0.6, 0.6);
        _thumb.RenderTransformOrigin = new Point(0.5, 0.5);
        _thumb.RenderTransform = pop;
        Anim.Scale(pop, 1, 320, Anim.Spring);
    }

    /// <summary>Shows the last shot in Arctolite Photos (or Player for a video), else Windows' own viewer.</summary>
    void OpenLastShot()
    {
        if (_lastShot is null || !File.Exists(_lastShot)) { OpenUri(CameraEngine.CameraRoll()); return; }
        OpenMedia(_lastShot);
    }

    public static void OpenMedia(string path)
    {
        bool video = System.IO.Path.GetExtension(path).Equals(".mp4", StringComparison.OrdinalIgnoreCase);
        try
        {
            // Arctolite's built-in Photos (or Player).
            if (Application.Current?.Windows.OfType<LauncherWindow>().FirstOrDefault() is { } launcher)
            {
                launcher.OpenBuiltIn(video ? "player" : "photos", path);
                return;
            }
        }
        catch (Exception ex) { Log.Warn("Open in Photos: " + ex.Message); }
        OpenUri(path);
    }

    static void OpenUri(string uri)
    {
        try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Warn("Open " + uri + ": " + ex.Message); }
    }

    // ───────── QR codes ─────────

    /// <summary>Decodes the newest frame on a background thread (one at a time, a few times a second).</summary>
    async void Scan()
    {
        if (_scanning || _s.Mode != 2) return;
        var frame = _engine.CopyLatest(_scanBuf);
        if (frame is not { } f) return;
        _scanBuf = f.pixels;
        _scanning = true;
        Result? result = null;
        try { result = await Task.Run(() => _reader.Decode(f.pixels, f.w, f.h, RGBLuminanceSource.BitmapFormat.BGR32)); }
        catch (Exception ex) { Log.Info("Code scan: " + ex.Message); }
        finally { _scanning = false; }
        if (_s.Mode != 2) return;
        if (result is null || string.IsNullOrEmpty(result.Text))
        {
            if ((DateTime.Now - _codeSeen).TotalSeconds > 1.2) _codeBox.Visibility = Visibility.Collapsed;
            return;
        }
        _codeSeen = DateTime.Now;
        MarkCode(result, f.w, f.h);
        if (result.Text != _shownCode) ShowCode(result);
    }

    /// <summary>A yellow box around the code on screen.</summary>
    void MarkCode(Result r, int fw, int fh)
    {
        var pts = r.ResultPoints?.Where(p => p is not null).ToList();
        if (pts is null || pts.Count == 0) return;
        var rect = PictureRect();
        double k = rect.Width / fw;
        double X(float x) => rect.Left + (_mirror.ScaleX < 0 ? fw - x : x) * k;
        double Y(float y) => rect.Top + y * k;
        double x0 = pts.Min(p => X(p.X)), x1 = pts.Max(p => X(p.X)), y0 = pts.Min(p => Y(p.Y)), y1 = pts.Max(p => Y(p.Y));
        double pad = Math.Max(16, (x1 - x0) * 0.18);
        if (y1 - y0 < 20) { y0 -= 30; y1 += 30; } // 1-D barcodes come back as a line
        Canvas.SetLeft(_codeBox, x0 - pad);
        Canvas.SetTop(_codeBox, y0 - pad);
        _codeBox.Width = Math.Max(40, x1 - x0 + 2 * pad);
        _codeBox.Height = Math.Max(40, y1 - y0 + 2 * pad);
        _codeBox.Visibility = Visibility.Visible;
    }

    void ShowCode(Result r)
    {
        _shownCode = r.Text;
        var c = CodeContent.From(r.Text, r.BarcodeFormat == BarcodeFormat.QR_CODE);
        var s = new StackPanel();
        var head = new DockPanel();
        var close = new GlassButton(G.Close, null, circle: true, glyphSize: 13) { Width = 40, Height = 40, MinWidth = 40, MinHeight = 40 };
        close.SetRest(new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)));
        close.SetForeground(Brushes.White);
        AutomationProperties.SetName(close, "Dismiss");
        close.Click += HideCode;
        DockPanel.SetDock(close, Dock.Right);
        head.Children.Add(close);
        head.Children.Add(Ui.Text((r.BarcodeFormat == BarcodeFormat.QR_CODE ? "QR code" : r.BarcodeFormat.ToString().Replace('_', ' ')) + " · " + c.Kind, 13, YellowBrush, FontWeights.SemiBold));
        s.Children.Add(head);
        var text = Ui.Text(c.Display, 17, Brushes.White, FontWeights.SemiBold, wrap: true);
        text.MaxHeight = 120;
        text.Margin = new Thickness(0, 4, 0, 12);
        s.Children.Add(text);
        var buttons = new WrapPanel();
        if (c.OpenUri is { } open)
        {
            var b = new GlassButton(c.Kind == "Wi-Fi network" ? G.Settings : G.Globe, c.Kind switch { "Website" => "Open Link", "Email" => "Write Email", "Phone number" => "Call", "Wi-Fi network" => "Wi-Fi Settings", "Location" => "Show on Map", "Product barcode" => "Search the Web", "Text message" => "Send Text", _ => "Open" }, accent: true) { Margin = new Thickness(0, 0, 10, 0) };
            b.Click += () => OpenUri(open);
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
        _codeCard.Visibility = Visibility.Visible;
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
        _codeBox.Visibility = Visibility.Collapsed;
        if (_codeCard.Visibility == Visibility.Visible) Anim.Fade(_codeCard, 0, 140, () => { if (_shownCode is null) _codeCard.Visibility = Visibility.Collapsed; });
    }

    void Copy(string text, string done)
    {
        try { Clipboard.SetText(text); Toast(done); }
        catch (Exception ex) { Toast("Couldn't copy: " + ex.Message); }
    }

    // ───────── settings ─────────

    async void ShowSettings()
    {
        await Sheets.Show<bool?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("Camera Settings"));
            s.Children.Add(Label("Look"));
            var look = new LookChooser(_s.Look);
            look.Chosen += l => { _s.Look = l; SetLook(_s.Look); Save(); };
            s.Children.Add(look);
            if (_cameras.Count > 1)
            {
                s.Children.Add(Label("Camera"));
                var chips = new ChoiceChips(_cameras.Select(c => c.Label).ToList(), Math.Max(0, _cameras.FindIndex(c => c.GroupId == _cam?.GroupId)));
                chips.SelectionChanged += async i =>
                {
                    if (_recording) return;
                    _cam = _cameras[i];
                    _s.CameraId = _cam.GroupId;
                    Save();
                    await Start();
                };
                s.Children.Add(chips);
            }
            s.Children.Add(Toggle("Mirror front camera", "Save selfies the way the preview shows them", _s.MirrorFront, on => { _s.MirrorFront = on; Save(); }));
            s.Children.Add(Toggle("Grid", "Lines that split the picture into thirds", _s.Grid, on => { _s.Grid = on; Save(); UpdateButtons(); DrawGrid(); }));
            s.Children.Add(Label("Saved to"));
            var roll = CameraEngine.CameraRoll();
            var where = new DockPanel();
            var open = new GlassButton(G.Folder, "Open") { Margin = new Thickness(10, 0, 0, 0) };
            open.Click += () => OpenUri(roll);
            DockPanel.SetDock(open, Dock.Right);
            where.Children.Add(open);
            where.Children.Add(Ui.Text(roll, 14, Theme.Text, wrap: true));
            s.Children.Add(where);
            var hint = Ui.Text("Shortcuts: Space takes a photo or starts and stops a video, ← → change mode, C switches camera, T timer, G grid, F flash.", 13, Theme.SubText, wrap: true);
            hint.Margin = new Thickness(0, 14, 0, 0);
            s.Children.Add(hint);
            var ok = new GlassButton(null, "Done", accent: true);
            ok.Click += () => done(true);
            s.Children.Add(SheetHost.Buttons(ok));
            return Kit.Scroller(s);
        }, 540);
    }

    static TextBlock Label(string text)
    {
        var t = Ui.Text(text, 15, Theme.SubText, FontWeights.SemiBold);
        t.Margin = new Thickness(0, 16, 0, 4);
        return t;
    }

    static FrameworkElement Toggle(string title, string detail, bool on, Action<bool> changed)
    {
        var row = new DockPanel { Margin = new Thickness(0, 16, 0, 0) };
        var sw = new ToggleSwitch(on);
        sw.Toggled += changed;
        AutomationProperties.SetName(sw, title);
        DockPanel.SetDock(sw, Dock.Right);
        row.Children.Add(sw);
        var text = new StackPanel();
        text.Children.Add(Ui.Text(title, 16, Theme.Text));
        text.Children.Add(Ui.Text(detail, 13, Theme.SubText, wrap: true));
        row.Children.Add(text);
        return row;
    }

    // ───────── keyboard ─────────

    void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Handled || Sheets.IsOpen || Menu.IsOpen || Keyboard.FocusedElement is TextBox) return;
        if (Keyboard.Modifiers != ModifierKeys.None) return;
        switch (e.Key)
        {
            case Key.Space:
            case Key.Enter when Keyboard.FocusedElement is not GlassButton:
                Shutter(); e.Handled = true; break;
            case Key.Left: SetMode(_s.Mode - 1); e.Handled = true; break;
            case Key.Right: SetMode(_s.Mode + 1); e.Handled = true; break;
            case Key.C: SwitchCamera(); e.Handled = true; break;
            case Key.G: _s.Grid = !_s.Grid; Save(); UpdateButtons(); DrawGrid(); e.Handled = true; break;
            case Key.T when _s.Mode == 1: CycleTimer(); e.Handled = true; break;
            case Key.F when _engine.TorchSupported: ToggleFlash(); e.Handled = true; break;
        }
    }
}
