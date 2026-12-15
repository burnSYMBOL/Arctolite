using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Arctolite.Core.Apps.Translate;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Translate;

/// <summary>
/// Screen translation: a picture of the whole screen is taken, you drag over the part to translate (like a snipping
/// tool, with a finger, pen or mouse), and its text is read and shown translated over it. Also an action
/// ("translate.screen") for Edges' handles, gestures and Arctolite Center.
/// </summary>
public static class ScreenTranslate
{
    public const string ActionKey = "translate.screen";

    public static void Register() =>
        SystemActions.Register(new SystemAction(ActionKey, "Translate part of the screen", "Capture", "", () => _ = Start()));

    static bool _running;

    /// <summary>Takes the screen, lets you pick a region and opens its translation. <paramref name="hide"/> is minimised first so it isn't in the picture.</summary>
    public static async Task Start(Window? hide = null)
    {
        if (_running) return;
        _running = true;
        var restore = hide?.WindowState;
        try
        {
            if (hide is not null) { hide.WindowState = WindowState.Minimized; await Task.Delay(350); }
            else await Task.Delay(120); // let the menu or handle that started this close
            BitmapSource shot;
            try { shot = await Task.Run(CaptureScreen); }
            catch (Exception ex) { Log.Warn("Translate screen capture: " + ex.Message); return; }
            var region = await RegionPicker.Pick(shot);
            if (region is not { } r) return;
            var crop = new CroppedBitmap(shot, r);
            crop.Freeze();
            var w = new ScreenTranslateWindow(crop, "Screen");
            w.Show();
            w.Activate();
        }
        finally
        {
            _running = false;
            if (hide is not null && restore is { } st) hide.WindowState = st == WindowState.Minimized ? WindowState.Normal : st;
        }
    }

    /// <summary>The whole virtual screen in physical pixels (Arctolite is per-monitor DPI aware).</summary>
    static BitmapSource CaptureScreen()
    {
        var vs = System.Windows.Forms.SystemInformation.VirtualScreen;
        using var bmp = new System.Drawing.Bitmap(vs.Width, vs.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var g = System.Drawing.Graphics.FromImage(bmp)) g.CopyFromScreen(vs.Left, vs.Top, 0, 0, vs.Size, System.Drawing.CopyPixelOperation.SourceCopy);
        var data = bmp.LockBits(new System.Drawing.Rectangle(0, 0, vs.Width, vs.Height), System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        try
        {
            var src = BitmapSource.Create(vs.Width, vs.Height, 96, 96, PixelFormats.Bgra32, null, data.Scan0, data.Stride * vs.Height, data.Stride);
            src.Freeze();
            return src;
        }
        finally { bmp.UnlockBits(data); }
    }

    /// <summary>A picture file instead of the screen (a screenshot you already have).</summary>
    public static void OpenPicture(string path)
    {
        try
        {
            var b = new BitmapImage();
            b.BeginInit();
            b.CacheOption = BitmapCacheOption.OnLoad;
            b.UriSource = new Uri(path);
            b.EndInit();
            b.Freeze();
            var w = new ScreenTranslateWindow(b, Path.GetFileName(path));
            w.Show();
            w.Activate();
        }
        catch (Exception ex) { Log.Info("Translate picture: " + ex.Message); MessageBox.Show("That picture couldn't be opened: " + ex.Message, "Translate"); }
    }
}

/// <summary>A full-screen picture of the screen to drag a box over (Esc or Cancel to stop, Whole screen for all of it).</summary>
sealed class RegionPicker : Window
{
    readonly BitmapSource _shot;
    readonly Canvas _canvas = new() { Background = Brushes.Transparent };
    readonly Rectangle _top = Shade(), _bottom = Shade(), _left = Shade(), _right = Shade();
    readonly Rectangle _box = new() { Stroke = Brushes.White, StrokeThickness = 2, StrokeDashArray = new DoubleCollection { 4, 3 }, Visibility = Visibility.Collapsed };
    readonly TaskCompletionSource<Int32Rect?> _done = new();
    Point? _start;

    static Rectangle Shade() => new() { Fill = new SolidColorBrush(Color.FromArgb(0x88, 0, 0, 0)), IsHitTestVisible = false };

    RegionPicker(BitmapSource shot)
    {
        _shot = shot;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth;
        Height = SystemParameters.VirtualScreenHeight;
        Cursor = Cursors.Cross;
        Background = Brushes.Black;
        var root = new Grid();
        root.Children.Add(new Image { Source = shot, Stretch = Stretch.Fill });
        foreach (var r in new[] { _top, _bottom, _left, _right }) _canvas.Children.Add(r);
        _canvas.Children.Add(_box);
        root.Children.Add(_canvas);

        var bar = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xEE, 0x20, 0x20, 0x24)), CornerRadius = new CornerRadius(28), Padding = new Thickness(20, 8, 8, 8),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 24, 0, 0), Cursor = Cursors.Arrow,
        };
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var hint = Ui.Text("Drag over the text to translate", 16, Brushes.White, FontWeights.SemiBold);
        hint.VerticalAlignment = VerticalAlignment.Center;
        hint.Margin = new Thickness(0, 0, 16, 0);
        row.Children.Add(hint);
        var whole = new GlassButton(null, "Whole screen") { Height = 48, Margin = new Thickness(4, 0, 4, 0) };
        whole.SetForeground(Brushes.White);
        whole.Click += () => Finish(new Int32Rect(0, 0, _shot.PixelWidth, _shot.PixelHeight));
        var cancel = new GlassButton(null, "Cancel") { Height = 48, Margin = new Thickness(4, 0, 0, 0) };
        cancel.SetForeground(Brushes.White);
        cancel.Click += () => Finish(null);
        row.Children.Add(whole);
        row.Children.Add(cancel);
        bar.Child = row;
        root.Children.Add(bar);
        Content = root;

        _canvas.MouseLeftButtonDown += (_, e) => { _start = e.GetPosition(_canvas); _canvas.CaptureMouse(); Update(_start.Value); e.Handled = true; };
        _canvas.MouseMove += (_, e) => { if (_start is not null) Update(e.GetPosition(_canvas)); };
        _canvas.MouseLeftButtonUp += (_, e) =>
        {
            if (_start is not { } s) return;
            _canvas.ReleaseMouseCapture();
            var p = e.GetPosition(_canvas);
            _start = null;
            var rect = new Rect(s, p);
            if (rect.Width < 12 || rect.Height < 12) { _box.Visibility = Visibility.Collapsed; Layout(Rect.Empty); return; }
            double kx = _shot.PixelWidth / ActualWidth, ky = _shot.PixelHeight / ActualHeight;
            int x = Math.Clamp((int)(rect.X * kx), 0, _shot.PixelWidth - 1), y = Math.Clamp((int)(rect.Y * ky), 0, _shot.PixelHeight - 1);
            int w = Math.Clamp((int)(rect.Width * kx), 1, _shot.PixelWidth - x), h = Math.Clamp((int)(rect.Height * ky), 1, _shot.PixelHeight - y);
            Finish(new Int32Rect(x, y, w, h));
        };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Finish(null); };
        Loaded += (_, _) => { Layout(Rect.Empty); Activate(); Focus(); };
        Closed += (_, _) => _done.TrySetResult(null);
    }

    void Update(Point p)
    {
        if (_start is not { } s) return;
        var r = new Rect(s, p);
        _box.Visibility = Visibility.Visible;
        Canvas.SetLeft(_box, r.X);
        Canvas.SetTop(_box, r.Y);
        _box.Width = r.Width;
        _box.Height = r.Height;
        Layout(r);
    }

    /// <summary>The shade around the box (all of it when there's no box yet).</summary>
    void Layout(Rect r)
    {
        double w = ActualWidth > 0 ? ActualWidth : Width, h = ActualHeight > 0 ? ActualHeight : Height;
        if (r.IsEmpty) r = new Rect(0, 0, 0, 0);
        void Put(Rectangle x, double l, double t, double ww, double hh) { Canvas.SetLeft(x, l); Canvas.SetTop(x, t); x.Width = Math.Max(0, ww); x.Height = Math.Max(0, hh); }
        Put(_top, 0, 0, w, r.Y);
        Put(_bottom, 0, r.Bottom, w, h - r.Bottom);
        Put(_left, 0, r.Y, r.X, r.Height);
        Put(_right, r.Right, r.Y, w - r.Right, r.Height);
    }

    void Finish(Int32Rect? r)
    {
        _done.TrySetResult(r);
        Close();
    }

    public static Task<Int32Rect?> Pick(BitmapSource shot)
    {
        var w = new RegionPicker(shot);
        w.Show();
        return w._done.Task;
    }
}

/// <summary>The picked region (or a picture) with its text translated over it, and the text to copy.</summary>
public sealed class ScreenTranslateWindow : AppWindow
{
    readonly BitmapSource _picture;
    readonly TranslatedPicture _view = new();
    readonly TranslateRunner _runner;
    readonly TextBlock _status;
    readonly GlassButton _toggle, _toButton;
    List<OcrBlock> _blocks = new();
    string[] _translations = Array.Empty<string>();
    bool _showing = true;

    public ScreenTranslateWindow(BitmapSource picture, string what) : base(TranslateApp.Info, TranslateApp.Settings.Look,
        Math.Clamp(picture.PixelWidth + 80, 560, 1400), Math.Clamp(picture.PixelHeight + 200, 420, 1000))
    {
        _picture = picture;
        _runner = new TranslateRunner(this);
        Title = "Translate · " + what;
        SetSubtitle(what);
        Body.RowDefinitions.Add(new RowDefinition());
        Body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _view.SetPicture(picture, picture.PixelWidth, picture.PixelHeight);
        _view.Margin = new Thickness(16, 0, 16, 0);
        Body.Children.Add(_view);

        _status = Text("Reading the text…", 15, sub: true, wrap: true);
        _status.VerticalAlignment = VerticalAlignment.Center;
        _status.Margin = new Thickness(16, 0, 12, 0);
        _toggle = new GlassButton(Glyph.View, "Original") { Height = 56, Margin = new Thickness(6) };
        _toggle.Click += () =>
        {
            _showing = !_showing;
            _view.ShowTranslations = _showing;
            if (_showing) _view.SetBoxes(_blocks, _translations); else _view.ClearBoxes();
            _toggle.Text = _showing ? "Original" : "Translation";
        };
        _toButton = new GlassButton(Glyph.Globe, "") { Height = 56, Margin = new Thickness(6) };
        _toButton.Click += async () => { if (await TranslateRunner.PickTarget(Sheets)) { UpdateTo(); await Run(); } };
        var text = new GlassButton(Glyph.Document, "Text", accent: true) { Height = 56, Margin = new Thickness(6) };
        text.Click += () => _ = TranslateTextSheet.Show(Sheets, string.Join("\n\n", _blocks.Select(b => b.Text)), string.Join("\n\n", _translations), t => TranslateApp.Open(t));
        var again = new GlassButton("", "New region") { Height = 56, Margin = new Thickness(6) };
        again.Click += () => { Close(); _ = ScreenTranslate.Start(); };
        var right = new StackPanel { Orientation = Orientation.Horizontal };
        right.Children.Add(again);
        right.Children.Add(_toButton);
        right.Children.Add(_toggle);
        right.Children.Add(text);
        var bar = new DockPanel { Margin = new Thickness(10, 8, 10, 10) };
        DockPanel.SetDock(right, Dock.Right);
        bar.Children.Add(right);
        bar.Children.Add(_status);
        Grid.SetRow(bar, 1);
        Body.Children.Add(bar);
        UpdateTo();
        Loaded += async (_, _) => await Run();
        Closed += (_, _) => _runner.Dispose();
    }

    void UpdateTo() => _toButton.Text = "To " + TranslateLanguages.Name(TranslateApp.Settings.To);

    async Task Run()
    {
        _status.Text = "Reading the text…";
        try
        {
            var (px, w, h) = TranslateOcr.Pixels(_picture);
            var from = TranslateApp.Settings.From;
            var (lines, noSpaces) = await Task.Run(() => TranslateOcr.ReadAsync(px, w, h, from));
            _blocks = OcrLayout.Group(lines, noSpaces);
            if (_blocks.Count == 0) { _status.Text = "No text found there."; _view.ClearBoxes(); return; }
            _status.Text = "Translating…";
            var (result, src, to) = await _runner.TranslateAsync(_blocks.Select(b => b.Text).ToList(), null, CancellationToken.None);
            _translations = result;
            if (_showing) _view.SetBoxes(_blocks, _translations);
            _status.Text = src == to ? "This is already " + TranslateLanguages.Name(to) + "." : $"{TranslateLanguages.Name(src)} → {TranslateLanguages.Name(to)} · {_blocks.Count} block{(_blocks.Count == 1 ? "" : "s")} of text";
        }
        catch (TranslateEngineException ex) { _status.Text = ex.Message; }
        catch (Exception ex)
        {
            Log.Info("Translate screen: " + ex.Message);
            _status.Text = "Couldn't translate that: " + ex.Message;
        }
    }
}
