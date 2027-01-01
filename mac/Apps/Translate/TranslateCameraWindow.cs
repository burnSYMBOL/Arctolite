using Arctolite.Core.Apps.Translate;
using Arctolite.Services;
using Arctolite.UI.Apps.Camera;

namespace Arctolite.UI.Apps.Translate;

/// <summary>
/// Camera translation: the live camera picture with the text it sees read by macOS' own text recognition about once a
/// second and the translation drawn over each block of text, in place. Freeze keeps the current frame (and its
/// translation) still to read it; Text lists the original and the translation to copy. The camera is on only while the
/// window can be seen.
/// </summary>
sealed class TranslateCameraWindow : AppWindow
{
    readonly CameraEngine _camera = new();
    readonly TranslatedPicture _picture = new();
    readonly TranslateRunner _runner = new();
    readonly TranslateWindow _main;
    readonly Border _stage;
    readonly Sight _sight;
    readonly DispatcherTimer _ocrTimer = new() { Interval = TimeSpan.FromMilliseconds(1200) };
    readonly TextBlock _status;
    readonly StackPanel _message = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 460, Margin = new Thickness(24) };
    readonly GlassButton _freeze, _toButton, _switch;
    readonly Dictionary<string, string> _cache = new();
    Bitmap? _still;
    bool _frozen, _busy, _closed, _layer, _starting, _opened;
    int _version;
    List<CameraInfo> _cameras = [];
    string? _cameraId;
    List<OcrBlock> _blocks = [];
    string[] _translations = [];
    const string Hint = "Point the camera at text. Click Freeze to hold it still.";
    internal string Status => _status.Text ?? ""; internal IReadOnlyList<string> Translations => _translations; internal CameraEngine Engine => _camera; internal Sight Seen => _sight; internal bool Frozen => _frozen; internal string Message => string.Join("\n", _message.IsVisible ? _message.Children.OfType<TextBlock>().Select(t => t.Text) : []);

    public TranslateCameraWindow(TranslateWindow main) : base(TranslateApp.Info, TranslateApp.Settings.Look, 1000, 760, place: "translate.camera")
    {
        _main = main;
        // The live picture is macOS' own layer under the window, seen through a hole in it: the window itself is clear.
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Background = Brushes.Transparent;
        PropertyChanged += (_, e) => { if (e.Property == BackgroundProperty && !ReferenceEquals(Background, Brushes.Transparent)) Background = Brushes.Transparent; };
        Title = "Translate · Camera";
        SetSubtitle("Camera");
        MinWidth = 640;
        Body.RowDefinitions.Add(new RowDefinition());
        Body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var inside = new Grid();
        inside.Children.Add(_picture);
        inside.Children.Add(_message);
        _stage = new Border { Background = Brushes.Black, Child = inside, ClipToBounds = true };
        AutomationProperties.SetName(_picture, "What the camera sees, with its translation");
        Body.Children.Add(_stage);

        _status = Text("", 14, sub: true, wrap: true);
        _status.VerticalAlignment = VerticalAlignment.Center;
        _status.Margin = new Thickness(10, 0, 12, 0);
        AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);
        _freeze = new GlassButton("\uE769", "Freeze", accent: true) { Height = 40, MinWidth = 104, Margin = new Thickness(4), ToolTip = "Space" };
        _freeze.Click += ToggleFreeze;
        var textButton = new GlassButton(Glyph.Document, "Text") { Height = 40, Margin = new Thickness(4) };
        textButton.Click += () => _ = ShowText();
        _toButton = new GlassButton(Glyph.Globe, "") { Height = 40, Margin = new Thickness(4) };
        _toButton.Click += async () => { if (await TranslateRunner.PickTarget(Sheets)) { _cache.Clear(); UpdateTo(); if (_frozen) _ = Recognise(); } };
        _switch = new GlassButton("sf:arrow.triangle.2.circlepath.camera", "Switch camera") { Height = 40, Margin = new Thickness(4), IsVisible = false };
        _switch.Click += () => _ = SwitchCamera();
        var bar = new DockPanel { Margin = new Thickness(10, 8, 10, 10), LastChildFill = true };
        var right = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var b in new[] { _switch, _toButton, textButton, _freeze }) right.Children.Add(b);
        DockPanel.SetDock(right, Dock.Right);
        bar.Children.Add(right);
        bar.Children.Add(_status);
        _bar = new Border { Child = bar };
        Grid.SetRow(_bar, 1);
        Body.Children.Add(_bar);
        UpdateTo();
        Colour();
        LookChanged += Colour;

        _camera.FrameArrived += Present;
        _camera.Failed += async msg => { await StopCamera(); if (!_closed) Problem("The camera stopped", msg); };
        _camera.CamerasChanged += () => { if (_camera.Camera is null && !_starting) _ = StartCamera(); else if (!_starting) _ = CountCameras(); };
        _ocrTimer.Tick += (_, _) => { if (!_frozen) _ = Recognise(); };
        _sight = new Sight(this);
        _sight.Changed += () => { if (!_opened || _closed || _frozen) return; if (_sight.Seen) { if (_camera.Camera is null && !_starting) _ = StartCamera(); } else _ = StopCamera(); };
        _stage.SizeChanged += (_, _) => Place();
        Opened += async (_, _) => { _layer = !MacApp.Headless && _camera.Attach(this); _opened = true; Colour(); await StartCamera(); };
        this.OnPreviewKeyDown((_, e) => { if (!Sheets.IsOpen && e.Key == Key.Space && e.KeyModifiers == KeyModifiers.None && e.Source is not GlassButton) { ToggleFreeze(); e.Handled = true; } });
        Closed += async (_, _) =>
        {
            _closed = true;
            _ocrTimer.Stop();
            _runner.Dispose();
            await StopCamera();
            _camera.Dispose();
            _picture.SetPicture(null, 1, 1);
            _still?.Dispose();
        };
    }
    readonly Border _bar;

    void UpdateTo() => _toButton.Text = "To " + TranslateLanguages.Name(TranslateApp.Settings.To);
    /// <summary>The bars hide the clear window; the stage is a hole only while macOS' layer shows the picture.</summary>
    void Colour()
    {
        TopBar.Background = _bar.Background = P.Background;
        bool live = _layer && !_frozen && _camera.Camera is not null;
        _stage.Background = live ? Brushes.Transparent : Brushes.Black;
        _picture.SeeThrough = live;
    }
    /// <summary>The layer goes exactly where the picture would be drawn.</summary>
    void Place()
    {
        if (!_layer || _camera.Width <= 0 || _camera.Height <= 0 || _stage.Bounds.Width <= 0) return;
        double k = Math.Min(_stage.Bounds.Width / _camera.Width, _stage.Bounds.Height / _camera.Height), w = _camera.Width * k, h = _camera.Height * k;
        if (_stage.TranslatePoint(new Point((_stage.Bounds.Width - w) / 2, (_stage.Bounds.Height - h) / 2), this) is { } o) _camera.Place(new Rect(o, new Size(w, h)));
    }

    async Task CountCameras() { var l = await Task.Run(CameraEngine.List); if (!_closed) { _cameras = l; _switch.IsVisible = l.Count > 1; } }

    async Task StartCamera()
    {
        if (_closed || !_sight.Seen) return;
        int version = ++_version;
        _starting = true;
        try
        {
            if (CameraEngine.Access(false) == 0)
            {
                Problem("Waiting for macOS…", "If macOS asks whether Translate may use your camera, click Allow. The picture stays on this Mac.");
                await CameraEngine.AskAsync(false);
                if (version != _version || _closed) return;
            }
            if (CameraEngine.Access(false) != 2) { Problem("Camera access is turned off", "Switch Arctolite Translate on in System Settings › Privacy & Security › Camera, then open this window again. Or translate a photo instead.", "Open System Settings", () => Mac.OpenUrl("x-apple.systempreferences:com.apple.preference.security?Privacy_Camera")); return; }
            await CountCameras();
            if (version != _version || _closed) return;
            if (_cameras.Count == 0) { Problem("No camera found", "Connect one or bring an iPhone near this Mac. Or translate a photo or the screen instead."); return; }
            _status.Text = "Starting the camera…";
            // The cameras that face the text come first: an iPhone's, then the desk's.
            var cam = _cameras.FirstOrDefault(c => c.Id == _cameraId) ?? _cameras.FirstOrDefault(c => c.Kind == 1) ?? _cameras[0];
            _cameraId = cam.Id;
            await _camera.StartAsync(cam with { Kind = 3 }); // never mirrored: it's for reading
            if (version != _version || _closed || !_sight.Seen) { await _camera.StopAsync(); return; }
            _message.IsVisible = false;
            _picture.ClearBoxes();
            _picture.SetPicture(null, _camera.Width, _camera.Height);
            Colour();
            Place();
            _camera.Look(true);
            _status.Text = Hint;
            _ocrTimer.Start();
        }
        catch (CameraException ex) { if (version == _version && !_closed) Problem(ex.Problem == CameraProblem.InUse ? "The camera is busy" : "The camera couldn't start", ex.Message, "Try again", () => _ = StartCamera()); }
        finally { if (version == _version) _starting = false; }
    }
    async Task StopCamera() { ++_version; _starting = false; _ocrTimer.Stop(); await _camera.StopAsync(); if (!_closed) Colour(); }

    void Problem(string title, string text, string? button = null, Action? act = null)
    {
        _message.Children.Clear();
        _picture.ClearBoxes(); _picture.SetPicture(null, 1, 1);
        _status.Text = "";
        var t = Ui.Text(title, 18, Brushes.White, FontWeights.SemiBold, wrap: true); t.TextAlignment = TextAlignment.Center; _message.Children.Add(t);
        var d = Ui.Text(text, 14, new SolidColorBrush(Color.FromArgb(0xC0, 0xFF, 0xFF, 0xFF)), wrap: true); d.TextAlignment = TextAlignment.Center; d.Margin = new Thickness(0, 8, 0, 0); _message.Children.Add(d);
        if (button is not null) { var b = new GlassButton(null, button, accent: true) { HorizontalAlignment = HorizontalAlignment.Center, Height = 40, Margin = new Thickness(0, 14, 0, 0) }; b.Click += act; _message.Children.Add(b); }
        _message.IsVisible = true;
        Colour();
    }

    async Task SwitchCamera()
    {
        if (_cameras.Count < 2) return;
        _cameraId = _cameras[(_cameras.FindIndex(c => c.Id == _cameraId) + 1) % _cameras.Count].Id;
        _cache.Clear();
        if (_frozen) { _frozen = false; ShowFreeze(); }
        await StopCamera();
        await StartCamera();
    }

    /// <summary>Off screen, for the checks, the picture is drawn here; in the window macOS' layer shows it.</summary>
    void Present()
    {
        if (_layer || _frozen || _closed || _camera.Camera is null || _busy || Environment.TickCount64 - _drawn < 90) return;
        _drawn = Environment.TickCount64;
        if (Cam.Newest(_camera.Handle) is { } b) Show(b);
    }
    long _drawn;
    void Show(Bitmap b) { var was = _still; _still = b; _picture.SetPicture(b, b.PixelSize.Width, b.PixelSize.Height); if (!ReferenceEquals(was, b)) was?.Dispose(); }

    void ShowFreeze() { _freeze.Text = _frozen ? "Live" : "Freeze"; _freeze.GlyphText = _frozen ? "\uE768" : "\uE769"; }
    void ToggleFreeze()
    {
        if (!_frozen)
        {
            if (_camera.Camera is null || Cam.Newest(_camera.Handle) is not { } b) return;
            _frozen = true;
            Show(b);
            _ocrTimer.Stop();
            _status.Text = "Frozen. Click Live to continue, or Text to copy.";
            _ = StopCamera(); // its light goes out while you read
            _ = Again();
        }
        else { _frozen = false; _picture.ClearBoxes(); _ = StartCamera(); }
        ShowFreeze();
        Colour();
        // The frame on screen, read once more carefully (after the reading that may be under way).
        async Task Again() { while (_busy) await Task.Delay(60); if (_frozen && !_closed) await Recognise(); }
    }

    /// <summary>Reads the newest frame (or the frozen one), groups the text and translates new blocks.</summary>
    async Task Recognise()
    {
        if (_busy || _closed) return;
        _busy = true;
        try
        {
            bool frozen = _frozen;
            // (Encoding and reading the frame take a moment: both off the UI thread. A live frame is this method's own.)
            var frame = frozen ? _still : _camera.Camera is null ? null : Cam.Newest(_camera.Handle);
            if (frame is null) return;
            var from = TranslateApp.Settings.From;
            var (lines, noSpaces) = await Task.Run(() => { try { var p = TranslatePicture.From(frame); return TranslateOcr.Read(p.Data, frame.PixelSize.Width, frame.PixelSize.Height, from); } finally { if (!frozen) frame.Dispose(); } });
            if (frozen != _frozen) return;
            if (_closed) return;
            var blocks = OcrLayout.Group(lines, noSpaces);
            if (blocks.Count == 0)
            {
                _blocks = blocks;
                _translations = [];
                _picture.ClearBoxes();
                if (_frozen) _status.Text = "No text found in this picture.";
                return;
            }
            var todo = blocks.Select(b => b.Text).Where(t => !_cache.ContainsKey(t)).Distinct().ToList();
            if (todo.Count > 0)
            {
                var (result, _, _) = await _runner.TranslateAsync(todo, null, CancellationToken.None);
                for (int i = 0; i < todo.Count; i++) _cache[todo[i]] = result[i];
            }
            if (_closed || frozen != _frozen || !_frozen && _camera.Camera is null) return;
            _blocks = blocks;
            _translations = blocks.Select(b => _cache.GetValueOrDefault(b.Text, "")).ToArray();
            _picture.SetBoxes(_blocks, _translations);
            if (_cache.Count > 500) _cache.Clear();
            if (!_frozen) _status.Text = Hint;
        }
        catch (TranslateEngineException ex) { _status.Text = ex.Message; }
        catch (Exception ex)
        {
            if (_closed) return;
            Log.Warn("Translate camera: " + ex.GetType().Name);
            _status.Text = ex.Message;
        }
        finally { _busy = false; }
    }

    async Task ShowText()
    {
        if (_blocks.Count == 0) { Toast("No text read yet"); return; }
        var original = string.Join("\n\n", _blocks.Select(b => b.Text));
        var translated = string.Join("\n\n", _translations);
        await TranslateTextSheet.Show(Sheets, original, translated, text => { _main.Activate(); _main.TranslateText(text); });
    }
}

/// <summary>A sheet with the read text and its translation, each with Copy, and "Open in Translate".</summary>
public static class TranslateTextSheet
{
    public static Task Show(SheetHost sheets, string original, string translated, Action<string> openInTranslate) =>
        sheets.Show<bool?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("Text", "What was read, and its translation."));
            FrameworkElement Box(string label, string text)
            {
                var p = new StackPanel { Margin = new Thickness(0, 6, 0, 6) };
                var head = new DockPanel();
                var copy = new GlassButton(Glyph.Copy, "Copy") { Height = 36 };
                AutomationProperties.SetName(copy, "Copy: " + label.ToLowerInvariant());
                copy.Click += async () => { try { await Ui.Copy(copy, text); copy.Text = "Copied"; } catch (Exception) { copy.Text = "Couldn't copy"; } };
                DockPanel.SetDock(copy, Dock.Right);
                head.Children.Add(copy);
                var t = Ui.Text(label, 14, Skin.SubText, FontWeights.SemiBold);
                t.VerticalAlignment = VerticalAlignment.Center;
                head.Children.Add(t);
                p.Children.Add(head);
                p.Children.Add(new TextBox
                {
                    Text = text, IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MaxHeight = Math.Clamp(((sheets.Parent as Control)?.Bounds.Height ?? 700) / 2 - 190, 70, 220), FlowDirection = TextFlow.Of(text), Foreground = Skin.Text,
                    FontSize = Skin.Fs(16), Padding = new Thickness(10), Margin = new Thickness(0, 6, 0, 0), FontFamily = Skin.UiFont,
                });
                return p;
            }
            s.Children.Add(Box("TRANSLATION", translated));
            s.Children.Add(Box("ORIGINAL", original));
            var open = new GlassButton(null, "Open in Translate");
            open.Click += () => { done(null); openInTranslate(original); };
            var ok = new GlassButton(null, "Done", accent: true);
            ok.Click += () => done(null);
            s.Children.Add(SheetHost.Buttons(open, ok));
            return s;
        }, 640);
}
