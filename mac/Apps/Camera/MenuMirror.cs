using Arctolite.Services;
using Arctolite.UI.Apps.Music;

namespace Arctolite.UI.Apps.Camera;

/// <summary>
/// The mirror in the menu bar: a small window with the camera's picture, for a look before a call. The camera is on only
/// while it's open; it closes when you click elsewhere. The menu bar item itself costs nothing.
/// </summary>
static class MenuMirror
{
    static MirrorWindow? _open; static CameraWindow? _main; internal static MirrorWindow? Window => _open; internal static string? Trouble;
    static CameraSettings S => _main!.Settings; static KeyCombo Keys => new(S.MirrorKey, S.MirrorMods); internal static string? KeyLabel => S.MirrorMods == 0 ? null : QuickKeys.Label(Keys, S.MirrorKeyName);
    /// <summary>Puts the item and the shortcut in place, or takes them away, as the settings say.</summary>
    public static void Apply(CameraWindow main)
    {
        _main = main; Trouble = null; if (!S.MenuMirror) { QuickKeys.Release(); StatusItem.Remove(); _open?.Close(); return; }
        if (KeyLabel is not { } k) QuickKeys.Release(); else if (!QuickKeys.Take(Keys, Toggle)) Trouble = $"{k} is taken by another app. Choose other keys."; Status();
    }
    public static void Status() => StatusItem.Set("web.camera", null, [new("Show Mirror" + (KeyLabel is { } k && Trouble is null ? "   " + k : ""), Show), new("Open Camera", Linger.Show)]);
    public static void Toggle() { if (_open is { } w) w.Close(); else Show(); }
    public static void Show()
    {
        if (_open is { } w) { w.Activate(); return; } if (_main is not { } m) return; if (m.Engine.IsRecording) { m.Toast("The mirror opens when the video is done."); return; }
        m.Lend(true); _open = new MirrorWindow(m); _open.Closed += (_, _) => { _open = null; m.Lend(false); }; _open.Show(); if (!MacApp.Headless) Front.Float(_open); _open.Activate();
    }
    public static void End() { _open?.Close(); QuickKeys.Release(); _main = null; }
}

sealed class MirrorWindow : Window
{
    protected override Type StyleKeyOverride => typeof(Window);
    static readonly double[] Sizes = { 360, 520, 760 }; const double Bar = 52;
    readonly CameraWindow _m; readonly CameraEngine _e = new(); readonly Grid _stage = new() { ClipToBounds = true, Background = Brushes.Black }; readonly Image _pic = new() { Stretch = Stretch.Fill, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top }; readonly TextBlock _say = Ui.Text("Starting the camera…", 14, Brushes.White, FontWeights.SemiBold, wrap: true); readonly Border _flash = new() { Background = Brushes.White, Opacity = 0, IsHitTestVisible = false };
    readonly GlassButton _mirror, _zoom, _size, _shoot; CameraInfo? _cam; bool _layer, _asking, _closing, _gone, _busy; long _drawn; internal CameraEngine Engine => _e; internal bool Mirrored => _cam is { } c && (_m.Settings.Mirrors.TryGetValue(c.Id, out var on) ? on : c.FacesUser); internal string Says => _say.IsVisible ? _say.Text ?? "" : "";

    public MirrorWindow(CameraWindow m)
    {
        _m = m; Title = "Mirror"; WindowDecorations = WindowDecorations.None; Background = Brushes.Transparent; TransparencyLevelHint = [WindowTransparencyLevel.Transparent]; CanResize = false; ShowInTaskbar = false; Topmost = true; WindowStartupLocation = WindowStartupLocation.Manual; RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark; FontFamily = Skin.UiFont;
        GlassButton B(string? glyph, string? text, string name, Action act) { var b = new GlassButton(glyph, text, circle: text is null, glyphSize: 15) { Width = text is null ? 38 : double.NaN, Height = 38, MinWidth = 38, MinHeight = 38, Margin = new Thickness(3, 0) }; b.SetRest(new SolidColorBrush(Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF))); b.SetForeground(Brushes.White); AutomationProperties.SetName(b, name); b.ToolTip = name; b.Click += act; return b; }
        _mirror = B("sf:arrow.left.and.right.righttriangle.left.righttriangle.right", null, "Mirrored", () => { if (_cam is not { } c) return; _m.Settings.Mirrors[c.Id] = !Mirrored; _m.SaveSettings(); _e.Mirror(Mirrored); Lay(); Mark(); }); _zoom = B(null, "1×", "Zoom", () => { _e.Zoom = _e.Zoom < 1.9 ? 2 : _e.Zoom < 2.9 ? 3 : 1; _zoom!.Text = _e.Zoom.ToString("0") + "×"; AutomationProperties.SetName(_zoom, "Zoom"); Lay(); }); _size = B("sf:arrow.up.left.and.arrow.down.right", null, "Size", () => { _m.Settings.MirrorSize = (_m.Settings.MirrorSize + 1) % Sizes.Length; _m.SaveSettings(); Fit(); }); _shoot = B("sf:camera.fill", null, "Take a photo", () => _ = Shoot());
        var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center }; foreach (var b in new[] { _mirror, _zoom, _size, _shoot }) left.Children.Add(b); var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center }; right.Children.Add(B("sf:macwindow", null, "Open Camera", () => { Close(); Linger.Show(); })); right.Children.Add(B(G.Close, null, "Close (Esc)", Close));
        var bar = new DockPanel { Height = Bar, Background = new SolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x1E)) }; left.Margin = right.Margin = new Thickness(7, 0); DockPanel.SetDock(left, Dock.Left); DockPanel.SetDock(right, Dock.Right); bar.Children.Add(left); bar.Children.Add(right); bar.Children.Add(new Border());
        _say.TextAlignment = TextAlignment.Center; _say.HorizontalAlignment = HorizontalAlignment.Center; _say.VerticalAlignment = VerticalAlignment.Center; _say.Margin = new Thickness(20); _stage.Children.Add(_pic); _stage.Children.Add(_say); _stage.Children.Add(_flash); var g = new Grid { RowDefinitions = new RowDefinitions("*,Auto") }; g.Children.Add(_stage); Grid.SetRow(bar, 1); g.Children.Add(bar); Content = g; Fit(); _stage.SizeChanged += (_, _) => Lay();
        g.PointerPressed += (_, e) => { if (!e.Handled && e.GetCurrentPoint(g).Properties.IsLeftButtonPressed) BeginMoveDrag(e); };
        KeyDown += (_, e) => { if (e.Key == Key.Escape || e.Key == Key.W && e.KeyModifiers == KeyModifiers.Meta) { e.Handled = true; Close(); } else if (e.Key == Key.Space && e.Source is not GlassButton) { e.Handled = true; _ = Shoot(); } };
        Deactivated += (_, _) => { if (!MacApp.Headless && !_asking && !_closing) Close(); }; _e.FrameArrived += Paint; _e.Failed += w => Say("The camera stopped: " + w);
        Opened += async (_, _) => { _layer = !MacApp.Headless && _e.Attach(this); if (_layer) _stage.Background = Brushes.Transparent; Lay(); await Start(); };
        Closing += async (_, e) => { if (_gone) return; e.Cancel = true; if (_closing) return; _closing = true; await _e.StopAsync(); _gone = true; Dispatcher.UIThread.Post(Close); }; Closed += (_, _) => _e.Dispose();
    }
    /// <summary>Under the menu bar, at the right, where the item is.</summary>
    void Fit() { double shape = _e.Width > 0 ? (double)_e.Height / _e.Width : 9 / 16.0; Width = Sizes[Math.Clamp(_m.Settings.MirrorSize, 0, 2)]; Height = Math.Round(Width * shape) + Bar; if ((Screens.Primary ?? Screens.All.FirstOrDefault()) is { } s) { var a = s.WorkingArea; Position = new PixelPoint(a.X + a.Width - (int)((Width + 14) * s.Scaling), a.Y + (int)(10 * s.Scaling)); } }
    void Say(string t) { _say.Text = t; _say.IsVisible = true; }
    async Task Start()
    {
        try
        {
            if (CameraEngine.Access(false) == 0) { Say("If macOS asks whether Camera may use your camera, click Allow."); _asking = true; await CameraEngine.AskAsync(false); _asking = false; Activate(); } if (_closing) return;
            if (CameraEngine.Access(false) != 2) { Say("Camera access is turned off. Turn it on in System Settings › Privacy & Security › Camera."); return; } var all = await Task.Run(CameraEngine.List); if (all.Count == 0) { Say("No camera found."); return; }
            var cam = all.FirstOrDefault(c => c.Id == _m.Settings.CameraId) ?? all[0]; _cam = cam; await _e.StartAsync(cam, Mirrored); if (_closing) { await _e.StopAsync(); return; } _say.IsVisible = false; Fit(); Lay(); Mark();
        }
        catch (CameraException ex) { Say(ex.Problem == CameraProblem.InUse ? "The camera is busy. Another app may be using it." : "The camera didn't start: " + ex.Message); }
    }
    void Mark() { _mirror.SetRest(Mirrored ? new SolidColorBrush(Color.FromArgb(0x70, 0xFF, 0xD6, 0x0A)) : new SolidColorBrush(Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF))); AutomationProperties.SetItemStatus(_mirror, Mirrored ? "On" : "Off"); }
    void Lay() { double w = _stage.Bounds.Width, h = _stage.Bounds.Height, z = _e.Zoom; if (w < 1) return; if (_layer && _stage.TranslatePoint(default, this) is { } o) { _e.Place(new Rect(o, _stage.Bounds.Size)); return; } _pic.Width = w; _pic.Height = h; _pic.RenderTransformOrigin = RelativePoint.Center; _pic.RenderTransform = new ScaleTransform(Mirrored ? -z : z, z); }
    void Paint() { if (_layer || _closing || Environment.TickCount64 - _drawn < 90) return; _drawn = Environment.TickCount64; if (_e.Camera is not null && Cam.Newest(_e.Handle) is { } b) { var was = _pic.Source as IDisposable; _pic.Source = b; was?.Dispose(); } }
    async Task Shoot()
    {
        if (_busy || _e.Camera is null) return; _busy = true; try { Anim.Set(_flash, OpacityProperty, 0.85); Anim.Fade(_flash, 0, 260); await _m.SaveFrom(_e, Mirrored); } finally { _busy = false; }
    }
}
