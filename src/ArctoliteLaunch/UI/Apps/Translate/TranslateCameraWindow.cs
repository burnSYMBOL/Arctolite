using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Arctolite.Core.Apps.Translate;
using Arctolite.Services;
using Arctolite.UI.Apps.Camera;

namespace Arctolite.UI.Apps.Translate;

/// <summary>
/// Camera translation: the live camera picture with the text it sees read by Windows' text recognition about once a
/// second and the translation drawn over each block of text, in place. Freeze keeps the current frame (and its
/// translation) still to read it; Text lists the original and the translation to copy.
/// </summary>
public sealed class TranslateCameraWindow : AppWindow
{
    readonly CameraEngine _camera = new();
    readonly TranslatedPicture _picture = new();
    readonly TranslateRunner _runner;
    readonly DispatcherTimer _ocrTimer = new() { Interval = TimeSpan.FromMilliseconds(1200) };
    readonly TextBlock _status;
    readonly GlassButton _freeze, _toButton;
    readonly Dictionary<string, string> _cache = new();
    WriteableBitmap? _bitmap;
    int _presentPending;
    bool _frozen, _busy, _closed;
    List<CameraInfo> _cameras = new();
    int _cameraIndex;
    List<OcrBlock> _blocks = new();
    string[] _translations = Array.Empty<string>();
    byte[]? _frameCopy;

    public TranslateCameraWindow() : base(TranslateApp.Info, TranslateApp.Settings.Look, 1000, 760)
    {
        _runner = new TranslateRunner(this);
        Title = "Translate · Camera";
        SetSubtitle("Camera");
        Body.RowDefinitions.Add(new RowDefinition());
        Body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var stage = new Border { Background = Brushes.Black, Child = _picture, ClipToBounds = true };
        Body.Children.Add(stage);

        _status = Text("Starting the camera…", 15, sub: true, wrap: true);
        _status.VerticalAlignment = VerticalAlignment.Center;
        _status.Margin = new Thickness(16, 0, 12, 0);
        _freeze = new GlassButton("", "Freeze", accent: true) { Height = 56, MinWidth = 140, Margin = new Thickness(6) };
        _freeze.Click += ToggleFreeze;
        var textButton = new GlassButton(Glyph.Document, "Text") { Height = 56, Margin = new Thickness(6) };
        textButton.Click += () => _ = ShowText();
        _toButton = new GlassButton(Glyph.Globe, "") { Height = 56, Margin = new Thickness(6) };
        _toButton.Click += async () => { if (await TranslateRunner.PickTarget(Sheets)) { _cache.Clear(); UpdateTo(); if (_frozen) _ = Recognise(); } };
        var switchCam = new GlassButton("", "Switch camera") { Height = 56, Margin = new Thickness(6) };
        switchCam.Click += () => _ = SwitchCamera();
        var bar = new DockPanel { Margin = new Thickness(10, 8, 10, 10), LastChildFill = true };
        var right = new StackPanel { Orientation = Orientation.Horizontal };
        right.Children.Add(switchCam);
        right.Children.Add(_toButton);
        right.Children.Add(textButton);
        right.Children.Add(_freeze);
        DockPanel.SetDock(right, Dock.Right);
        bar.Children.Add(right);
        bar.Children.Add(_status);
        Grid.SetRow(bar, 1);
        Body.Children.Add(bar);
        UpdateTo();

        _camera.FrameArrived += () =>
        {
            if (Interlocked.Exchange(ref _presentPending, 1) == 0) Dispatcher.BeginInvoke(DispatcherPriority.Render, Present);
        };
        _camera.Failed += msg => Dispatcher.BeginInvoke(() => _status.Text = "The camera stopped: " + msg);
        _ocrTimer.Tick += (_, _) => { if (!_frozen) _ = Recognise(); };
        Loaded += async (_, _) => await StartCamera();
        StateChanged += async (_, _) =>
        {
            if (WindowState == WindowState.Minimized) { _ocrTimer.Stop(); await _camera.StopAsync(); }
            else if (!_frozen && _camera.Camera is null) await StartCamera();
        };
        PreviewKeyDown += (_, e) =>
        {
            if (Sheets.IsOpen) return;
            if (e.Key == System.Windows.Input.Key.Space) { ToggleFreeze(); e.Handled = true; }
        };
        Closed += async (_, _) =>
        {
            _closed = true;
            _ocrTimer.Stop();
            _runner.Dispose();
            await _camera.StopAsync();
            _camera.Dispose();
        };
    }

    void UpdateTo() => _toButton.Text = "To " + TranslateLanguages.Name(TranslateApp.Settings.To);

    async Task StartCamera()
    {
        try
        {
            if (_cameras.Count == 0) _cameras = await CameraEngine.ListAsync();
            if (_cameras.Count == 0) { _status.Text = "No camera found. Connect one, or translate a photo or the screen instead."; return; }
            // The back camera first on a tablet (it faces the text).
            if (_cameraIndex == 0 && _cameras.FindIndex(c => !c.FacesUser) is >= 0 and var back) _cameraIndex = back;
            await _camera.StartAsync(_cameras[_cameraIndex % _cameras.Count], audio: false);
            _status.Text = "Point the camera at text. Tap Freeze to hold it still.";
            _ocrTimer.Start();
        }
        catch (CameraException ex) { _status.Text = ex.Message; }
        catch (Exception ex) { Log.Info("Translate camera: " + ex.Message); _status.Text = "The camera couldn't start: " + ex.Message; }
    }

    async Task SwitchCamera()
    {
        if (_cameras.Count < 2) { Toast("There's only one camera"); return; }
        _cameraIndex = (_cameraIndex + 1) % _cameras.Count;
        _cache.Clear();
        if (_frozen) ToggleFreeze();
        await _camera.StopAsync();
        await StartCamera();
    }

    void Present()
    {
        Interlocked.Exchange(ref _presentPending, 0);
        if (_frozen || _closed) return;
        _camera.WithLatest((px, w, h) =>
        {
            if (_bitmap is null || _bitmap.PixelWidth != w || _bitmap.PixelHeight != h)
            {
                _bitmap = new WriteableBitmap(w, h, 96, 96, PixelFormats.Bgr32, null);
                _picture.SetPicture(_bitmap, w, h);
                _picture.ClearBoxes();
            }
            _bitmap.WritePixels(new Int32Rect(0, 0, w, h), px, w * 4, 0);
        });
    }

    void ToggleFreeze()
    {
        _frozen = !_frozen;
        _freeze.Text = _frozen ? "Live" : "Freeze";
        _freeze.GlyphText = _frozen ? "" : "";
        if (_frozen)
        {
            _ocrTimer.Stop();
            _status.Text = "Frozen. Tap Live to continue, or Text to copy.";
            _ = Recognise(); // the frame on screen, read once more carefully
        }
        else
        {
            _status.Text = "Point the camera at text. Tap Freeze to hold it still.";
            _ocrTimer.Start();
        }
    }

    /// <summary>Reads the newest frame (or the frozen one), groups the text and translates new blocks.</summary>
    async Task Recognise()
    {
        if (_busy || _closed) return;
        _busy = true;
        try
        {
            (byte[] px, int w, int h)? frame;
            if (_frozen && _bitmap is not null)
            {
                var (p, w, h) = TranslateOcr.Pixels(_bitmap);
                frame = (p, w, h);
            }
            else frame = _camera.CopyLatest(_frameCopy);
            if (frame is not { } f) return;
            if (!_frozen) _frameCopy = f.px;
            var from = TranslateApp.Settings.From;
            var (lines, noSpaces) = await Task.Run(() => TranslateOcr.ReadAsync(f.px, f.w, f.h, from));
            if (_closed) return;
            var blocks = OcrLayout.Group(lines, noSpaces);
            if (blocks.Count == 0)
            {
                _blocks = blocks;
                _translations = Array.Empty<string>();
                _picture.ClearBoxes();
                if (_frozen) _status.Text = "No text found in this picture.";
                return;
            }
            var todo = blocks.Select(b => b.Text).Where(t => !_cache.ContainsKey(t)).Distinct().ToList();
            if (todo.Count > 0)
            {
                var (result, _, _) = await _runner.TranslateAsync(todo, null, CancellationToken.None);
                for (int i = 0; i < todo.Count; i++) _cache[todo[i]] = result[i];
                if (_cache.Count > 500) _cache.Clear();
            }
            if (_closed) return;
            _blocks = blocks;
            _translations = blocks.Select(b => _cache.GetValueOrDefault(b.Text, "")).ToArray();
            _picture.SetBoxes(_blocks, _translations);
        }
        catch (TranslateEngineException ex) { _status.Text = ex.Message; }
        catch (Exception ex)
        {
            Log.Info("Translate camera OCR: " + ex.Message);
            _status.Text = ex.Message;
        }
        finally { _busy = false; }
    }

    async Task ShowText()
    {
        if (_blocks.Count == 0) { Toast("No text read yet"); return; }
        var original = string.Join("\n\n", _blocks.Select(b => b.Text));
        var translated = string.Join("\n\n", _translations);
        await TranslateTextSheet.Show(Sheets, original, translated, text => TranslateApp.Open(text));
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
                var copy = new GlassButton(Glyph.Copy, "Copy") { Height = 44 };
                copy.Click += () => { try { Clipboard.SetText(text); copy.Text = "Copied"; } catch { } };
                DockPanel.SetDock(copy, Dock.Right);
                head.Children.Add(copy);
                var t = Ui.Text(label, 14, Theme.SubText, FontWeights.SemiBold);
                t.VerticalAlignment = VerticalAlignment.Center;
                head.Children.Add(t);
                p.Children.Add(head);
                p.Children.Add(new TextBox
                {
                    Text = text, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, MaxHeight = 220, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    FontSize = Theme.Fs(16), Padding = new Thickness(10), Margin = new Thickness(0, 6, 0, 0), FontFamily = Theme.UiFont,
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
