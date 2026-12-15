using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Rectangle = System.Windows.Shapes.Rectangle;
using Arctolite.Core.Apps.Photos;

namespace Arctolite.UI.Photos;

/// <summary>
/// Arctolite Photos' editor, over the viewer: Crop (free or a shape, drag the corners and edges with a finger, turn,
/// flip, straighten), Light (exposure, brightness, contrast, highlights, shadows) and Colour (saturation, vibrance,
/// warmth, tint). Hold "Before" (or the \ key) to see the original. Non-destructive: Done keeps the edit as a sidecar
/// recipe beside the photo; "Save as copy" and "Save" bake it into a file, off the UI thread.
/// <para>The preview works on a screen-sized copy: the light and colour sliders are rendered in the background (the
/// newest one wins), while turning, straightening and cropping are shown with transforms, instantly.</para>
/// </summary>
public sealed class PhotoEditor : Grid
{
    const int ProxyPx = 1600;
    static readonly SolidColorBrush White = new(Colors.White);
    static readonly SolidColorBrush Dimmed = new(Color.FromArgb(0xA0, 0, 0, 0));
    static readonly SolidColorBrush Faint = new(Color.FromArgb(0x70, 0xFF, 0xFF, 0xFF));
    static readonly SolidColorBrush PanelBack = new(Color.FromArgb(0xF0, 0x16, 0x16, 0x18));

    readonly Canvas _stage = new() { ClipToBounds = true, Background = Brushes.Black };
    readonly Canvas _content = new();
    readonly Image _image = new() { Stretch = Stretch.Fill, RenderTransformOrigin = new Point(0.5, 0.5) };
    readonly MatrixTransform _view = new();
    readonly ScaleTransform _flip = new();
    readonly RotateTransform _turn = new();
    readonly Canvas _overlay = new() { IsHitTestVisible = false };
    readonly System.Windows.Shapes.Path _dim = new() { Fill = Dimmed };
    readonly Rectangle _frame = new() { Stroke = White, StrokeThickness = 1.5 };
    readonly System.Windows.Shapes.Path _thirds = new() { Stroke = Faint, StrokeThickness = 1 };
    readonly System.Windows.Shapes.Path _corners = new() { Stroke = White, StrokeThickness = 5, StrokeStartLineCap = PenLineCap.Square, StrokeEndLineCap = PenLineCap.Square };
    readonly Border _busy;
    readonly TextBlock _busyText = Ui.Text("Saving…", 17, White, FontWeights.SemiBold);
    readonly ContentControl _panel = new();
    readonly ChoiceChips _tabs;
    readonly GlassButton _save, _saveCopy, _done;
    readonly TextBlock _straightenValue = Ui.Text("0°", 14, White);
    readonly Dictionary<string, (GlassSlider slider, TextBlock value)> _sliders = new();
    ChoiceChips? _aspects;
    GlassSlider? _straighten;

    string? _path;
    BitmapSource? _proxy, _adjusted;
    byte[]? _proxyPx;
    int _pw, _ph;
    EditRecipe _recipe = EditRecipe.None, _initial = EditRecipe.None;
    int _tab;
    bool _before, _working;
    int _renderVersion;
    bool _rendering, _renderAgain;
    CancellationTokenSource? _load;

    // Dragging the crop frame.
    CropHandle _handle;
    CropRect _dragStart;
    Point _dragFrom;
    int _touchId = -1;

    public Action<string> Toast { get; set; } = _ => { };
    public Func<string, string, string, Task<bool>>? Confirm { get; set; }
    /// <summary>The edit was kept (Done) or a file was written (Save, Save as copy): the viewer should show it again.</summary>
    public event Action<string?>? Finished;
    public bool IsOpen => Visibility == Visibility.Visible;

    public PhotoEditor()
    {
        Visibility = Visibility.Collapsed;
        Background = Brushes.Black;
        Focusable = true;
        Stylus.SetIsPressAndHoldEnabled(this, false);
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition());
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // ── Top: cancel, title, reset, before, save as copy, save, done.
        var cancel = new GlassButton("", "Cancel") { Margin = new Thickness(0, 0, 10, 0) };
        cancel.Click += () => _ = Cancel();
        var reset = new GlassButton("", "Reset") { Margin = new Thickness(0, 0, 10, 0) };
        reset.ToolTip = "Back to the original (every edit)";
        reset.Click += Reset;
        var before = BeforeButton();
        _saveCopy = new GlassButton("", "Save as copy") { Margin = new Thickness(10, 0, 0, 0) };
        _saveCopy.ToolTip = "Writes a new picture next to this one with the edits in it";
        _saveCopy.Click += () => _ = Bake(replace: false);
        _save = new GlassButton("", "Save") { Margin = new Thickness(10, 0, 0, 0) };
        _save.ToolTip = "Writes the edits into this picture (the original is kept so you can revert)";
        _save.Click += () => _ = Bake(replace: true);
        _done = new GlassButton("", "Done", accent: true) { Margin = new Thickness(10, 0, 0, 0) };
        _done.ToolTip = "Keeps the edit (the original file isn't changed)";
        _done.Click += Done;
        var top = new DockPanel { Margin = new Thickness(18, 14, 18, 10), LastChildFill = false };
        DockPanel.SetDock(cancel, Dock.Left);
        DockPanel.SetDock(reset, Dock.Left);
        DockPanel.SetDock(before, Dock.Left);
        foreach (var b in new UIElement[] { _done, _save, _saveCopy }) DockPanel.SetDock(b, Dock.Right);
        top.Children.Add(cancel);
        top.Children.Add(reset);
        top.Children.Add(before);
        top.Children.Add(_done);
        top.Children.Add(_save);
        top.Children.Add(_saveCopy);
        Children.Add(top);

        // ── Middle: the picture.
        _image.RenderTransform = new TransformGroup { Children = { _flip, _turn } };
        _content.Children.Add(_image);
        _content.RenderTransform = _view;
        _stage.Children.Add(_content);
        _thirds.Data = new GeometryGroup();
        _overlay.Children.Add(_dim);
        _overlay.Children.Add(_thirds);
        _overlay.Children.Add(_frame);
        _overlay.Children.Add(_corners);
        _stage.Children.Add(_overlay);
        SetRow(_stage, 1);
        Children.Add(_stage);
        _stage.SizeChanged += (_, _) => Layout();
        _stage.MouseLeftButtonDown += (_, e) => { if (Ui.FromTouch(e)) return; if (Press(e.GetPosition(_stage))) { _stage.CaptureMouse(); e.Handled = true; } };
        _stage.MouseMove += (_, e) => { if (!Ui.FromTouch(e) && _stage.IsMouseCaptured) Move(e.GetPosition(_stage)); else if (!Ui.FromTouch(e)) HoverCursor(e.GetPosition(_stage)); };
        _stage.MouseLeftButtonUp += (_, e) => { if (_stage.IsMouseCaptured) { _stage.ReleaseMouseCapture(); Release(); } };
        _stage.TouchDown += (_, e) =>
        {
            if (_touchId >= 0) return;
            if (Press(e.GetTouchPoint(_stage).Position)) { _touchId = e.TouchDevice.Id; _stage.CaptureTouch(e.TouchDevice); e.Handled = true; }
        };
        _stage.TouchMove += (_, e) => { if (e.TouchDevice.Id == _touchId) { Move(e.GetTouchPoint(_stage).Position); e.Handled = true; } };
        _stage.TouchUp += (_, e) => { if (e.TouchDevice.Id == _touchId) { _stage.ReleaseTouchCapture(e.TouchDevice); _touchId = -1; Release(); e.Handled = true; } };
        _stage.LostTouchCapture += (_, e) => { if (e.TouchDevice.Id == _touchId) { _touchId = -1; Release(); } };

        // ── Bottom: the tool panel and the tabs.
        _tabs = new ChoiceChips(new[] { "Crop", "Light", "Colour" }, 0) { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) };
        _tabs.SelectionChanged += i => { _tab = i; BuildPanel(); Layout(); };
        var bottom = new StackPanel { Margin = new Thickness(18, 8, 18, 16) };
        bottom.Children.Add(_panel);
        bottom.Children.Add(_tabs);
        var bottomBorder = new Border { Background = PanelBack, Child = bottom };
        SetRow(bottomBorder, 2);
        Children.Add(bottomBorder);

        _busy = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xB0, 0, 0, 0)), Visibility = Visibility.Collapsed,
            Child = _busyText,
        };
        _busyText.HorizontalAlignment = HorizontalAlignment.Center;
        SetRowSpan(_busy, 3);
        Children.Add(_busy);

        PreviewKeyDown += OnKey;
        PreviewKeyUp += (_, e) => { if (e.Key == Key.Oem5 && _before) { SetBefore(false); e.Handled = true; } };
    }

    FrameworkElement BeforeButton()
    {
        // Press and hold (finger, mouse or pen): the original; let go: the edit.
        var label = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        label.Children.Add(Ui.Icon("", 17, White));
        var t = Ui.Text("Hold for before", 15, White, FontWeights.SemiBold);
        t.Margin = new Thickness(10, 0, 0, 0);
        label.Children.Add(t);
        var b = new Border
        {
            Child = label, Padding = new Thickness(16, 0, 18, 0), MinHeight = Theme.MinTarget, CornerRadius = new CornerRadius(14),
            Background = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)), Cursor = Cursors.Hand, Focusable = true,
        };
        AutomationProperties.SetName(b, "Hold to see the original (or hold the \\ key)");
        b.ToolTip = "Hold to see the original (\\)";
        b.MouseLeftButtonDown += (_, e) => { e.Handled = true; b.CaptureMouse(); SetBefore(true); };
        b.MouseLeftButtonUp += (_, e) => { e.Handled = true; b.ReleaseMouseCapture(); SetBefore(false); };
        b.LostMouseCapture += (_, _) => SetBefore(false);
        b.TouchDown += (_, e) => { e.Handled = true; b.CaptureTouch(e.TouchDevice); SetBefore(true); };
        b.TouchUp += (_, e) => { e.Handled = true; b.ReleaseTouchCapture(e.TouchDevice); SetBefore(false); };
        b.LostTouchCapture += (_, _) => SetBefore(false);
        b.KeyDown += (_, e) => { if (e.Key is Key.Space or Key.Enter) { SetBefore(true); e.Handled = true; } };
        b.KeyUp += (_, e) => { if (e.Key is Key.Space or Key.Enter) { SetBefore(false); e.Handled = true; } };
        return b;
    }

    // ───────── open and close ─────────

    public void Open(string path)
    {
        _path = path;
        _initial = PhotoEditIo.LoadRecipe(path) ?? EditRecipe.None;
        _recipe = _initial;
        _proxy = _adjusted = null;
        _proxyPx = null;
        _image.Source = null;
        _tab = 0;
        _tabs.Select(0, raise: false);
        Visibility = Visibility.Visible;
        Anim.Set(this, OpacityProperty, 0);
        Anim.Fade(this, 1, 160);
        BuildPanel();
        Focus();
        _load?.Cancel();
        var cts = _load = new CancellationTokenSource();
        Busy("Opening…");
        Task.Run(() =>
        {
            var img = Arctolite.Services.PhotoLibrary.Load(path, ProxyPx);
            if (img is null) return default;
            var (px, w, h) = PhotoEditIo.ToBgra(img);
            return (img: PhotoEditIo.FromBgra(px, w, h), px, w, h);
        }, cts.Token).ContinueWith(t =>
        {
            if (cts.IsCancellationRequested || _path != path) return;
            Busy(null);
            if (t.Status != TaskStatus.RanToCompletion || t.Result.img is null) { Toast("This picture can't be edited."); Close(null); return; }
            (_proxy, _proxyPx, _pw, _ph) = (t.Result.img, t.Result.px, t.Result.w, t.Result.h);
            _image.Width = _pw;
            _image.Height = _ph;
            _adjusted = _proxy;
            RenderColour();
            Layout();
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    void Close(string? written)
    {
        _load?.Cancel();
        _renderVersion++;
        Anim.Fade(this, 0, 140, () => { Visibility = Visibility.Collapsed; _image.Source = null; _proxy = _adjusted = null; _proxyPx = null; });
        Finished?.Invoke(written);
    }

    async Task Cancel()
    {
        if (_working) return;
        if (_recipe != _initial && Confirm is not null && !await Confirm("Discard your changes?", "The picture stays as it was.", "Discard")) return;
        Close(null);
    }

    void Done()
    {
        if (_working || _path is null) return;
        if (_recipe != _initial)
        {
            PhotoEditIo.SaveRecipe(_path, _recipe);
            Toast(_recipe.IsIdentity ? "Edits removed" : "Edit kept — the original file isn't changed");
        }
        Close(_path);
    }

    void Reset()
    {
        _recipe = EditRecipe.None;
        BuildPanel();
        RenderColour();
        Layout();
    }

    async Task Bake(bool replace)
    {
        if (_working || _path is not { } path) return;
        if (_recipe.IsIdentity) { Toast("Nothing to save: make an edit first."); return; }
        if (replace)
        {
            if (!PhotoEditIo.CanReplace(path)) { Toast("This kind of picture can't be saved over — use Save as copy."); return; }
            if (Confirm is not null && !await Confirm("Save over this picture?", "The edits go into the file. The original is kept, so ⋯ › Revert to original brings it back.", "Save")) return;
        }
        var recipe = _recipe;
        _working = true;
        Busy("Saving…");
        string? problem = null;
        var dest = await Task.Run(() => PhotoEditIo.Bake(path, recipe, replace, out problem));
        _working = false;
        Busy(null);
        if (dest is null) { Toast(problem ?? "Couldn't save."); return; }
        if (!replace)
        {
            // The copy has the edits in it; the photo itself keeps its edit as before (if it was kept with Done).
            Toast("Saved " + System.IO.Path.GetFileName(dest));
        }
        else Toast("Saved. ⋯ › Revert to original brings the original back.");
        Close(dest);
    }

    void Busy(string? text)
    {
        _busyText.Text = text ?? "";
        _busy.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
        _save.IsEnabled = _saveCopy.IsEnabled = _done.IsEnabled = text is null;
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        if (!IsOpen) return;
        bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        if (e.OriginalSource is TextBox) return;
        switch (e.Key)
        {
            case Key.Escape: _ = Cancel(); break;
            case Key.Enter when !ctrl: Done(); break;
            case Key.S when ctrl && Keyboard.Modifiers.HasFlag(ModifierKeys.Shift): _ = Bake(false); break;
            case Key.S when ctrl: _ = Bake(true); break;
            case Key.Oem5: if (!_before) SetBefore(true); break;
            case Key.R when !ctrl: Change(_recipe.RotateOnScreen(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? -1 : 1)); break;
            case Key.C when !ctrl: _tabs.Select(0, true); break;
            case Key.L when !ctrl: _tabs.Select(1, true); break;
            default: return;
        }
        e.Handled = true;
    }

    // ───────── the panels ─────────

    void BuildPanel()
    {
        _sliders.Clear();
        _aspects = null;
        _straighten = null;
        var stack = new StackPanel();
        if (_tab == 0)
        {
            _aspects = new ChoiceChips(CropAspects.Order.Select(CropAspects.Name).ToList(), Array.IndexOf(CropAspects.Order, _recipe.Aspect)) { HorizontalAlignment = HorizontalAlignment.Center };
            _aspects.SelectionChanged += i =>
            {
                var a = CropAspects.Order[i];
                var (w2, h2) = Turned();
                var ratio = CropAspects.Ratio(a, w2, h2);
                var crop = ratio is null ? _recipe.Crop : CropMath.WithAspect(_recipe.Crop, ratio, w2, h2, _recipe.Straighten);
                Change(_recipe with { Aspect = a, Crop = crop }, rebuild: false);
            };
            stack.Children.Add(_aspects);

            var row = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0) };
            GlassButton Tool(string glyph, string text, Action act)
            {
                var b = new GlassButton(glyph, text) { Margin = new Thickness(0, 0, 10, 0) };
                b.Click += act;
                row.Children.Add(b);
                return b;
            }
            Tool("", "Rotate left", () => Change(_recipe.RotateOnScreen(-1)));
            Tool("", "Rotate right", () => Change(_recipe.RotateOnScreen(1)));
            Tool("", "Flip", () => Change(_recipe.FlipHorizontalOnScreen()));
            Tool("", "Flip vertical", () => Change(_recipe.FlipVerticalOnScreen()));
            Tool("", "Reset crop", () => Change(_recipe with { QuarterTurns = 0, FlipH = false, Straighten = 0, Crop = CropRect.Full, Aspect = CropAspect.Free }));
            stack.Children.Add(row);

            var straightRow = new DockPanel { Margin = new Thickness(0, 8, 0, 0), MaxWidth = 760 };
            var label = new GlassButton(null, "Straighten") { Width = 140 };
            label.SetRest(Brushes.Transparent);
            label.BorderThickness = new Thickness(0);
            label.ToolTip = "Tap to level it again (0°)";
            DockPanel.SetDock(label, Dock.Left);
            _straightenValue.Width = 64;
            _straightenValue.TextAlignment = TextAlignment.Right;
            DockPanel.SetDock(_straightenValue, Dock.Right);
            _straighten = new GlassSlider(-45, 45, _recipe.Straighten, 0.1);
            _straighten.ValueChanged += v =>
            {
                var (w2, h2) = Turned();
                // The frame shrinks just enough to stay on the turned picture (no empty corners).
                var crop = CropMath.FitInside(_recipe.Crop, w2, h2, v);
                // Coming back towards level: let it grow back to its shape's biggest.
                if (Math.Abs(v) < Math.Abs(_recipe.Straighten)) crop = Regrow(crop, w2, h2, v);
                _recipe = _recipe with { Straighten = Math.Round(v, 1), Crop = crop };
                ShowStraighten();
                Layout();
            };
            label.Click += () => { _straighten.Value = 0; Change(_recipe with { Straighten = 0, Crop = Regrow(_recipe.Crop, Turned().tw, Turned().th, 0) }, rebuild: false); ShowStraighten(); };
            AutomationProperties.SetName(_straighten, "Straighten (degrees)");
            straightRow.Children.Add(label);
            straightRow.Children.Add(_straightenValue);
            straightRow.Children.Add(_straighten);
            stack.Children.Add(straightRow);
            ShowStraighten();
        }
        else if (_tab == 1)
        {
            Slider(stack, "Exposure", -2, 2, 0.05, r => r.Exposure, (r, v) => r with { Exposure = v }, v => (v >= 0 ? "+" : "") + v.ToString("0.00", CultureInfo.CurrentCulture));
            Slider(stack, "Brightness", -100, 100, 1, r => r.Brightness, (r, v) => r with { Brightness = v });
            Slider(stack, "Contrast", -100, 100, 1, r => r.Contrast, (r, v) => r with { Contrast = v });
            Slider(stack, "Highlights", -100, 100, 1, r => r.Highlights, (r, v) => r with { Highlights = v });
            Slider(stack, "Shadows", -100, 100, 1, r => r.Shadows, (r, v) => r with { Shadows = v });
        }
        else
        {
            Slider(stack, "Saturation", -100, 100, 1, r => r.Saturation, (r, v) => r with { Saturation = v });
            Slider(stack, "Vibrance", -100, 100, 1, r => r.Vibrance, (r, v) => r with { Vibrance = v });
            Slider(stack, "Warmth", -100, 100, 1, r => r.Warmth, (r, v) => r with { Warmth = v });
            Slider(stack, "Tint", -100, 100, 1, r => r.Tint, (r, v) => r with { Tint = v });
        }
        _panel.Content = new ScrollViewer { Content = stack, MaxHeight = 300, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly };
    }

    /// <summary>The frame after the angle came back towards level: as big as its shape allows, about its middle.</summary>
    CropRect Regrow(CropRect crop, double tw, double th, double angle)
    {
        var ratio = CropAspects.Ratio(_recipe.Aspect, tw, th);
        if (ratio is null && _recipe.Aspect == CropAspect.Free)
        {
            // A free frame that was the whole picture before straightening grows back to the whole picture.
            if (Math.Abs(crop.X + crop.W / 2 - 0.5) > 0.01 || Math.Abs(crop.Y + crop.H / 2 - 0.5) > 0.01) return crop;
            ratio = crop.W * tw / (crop.H * th);
            if (Math.Abs(ratio.Value - tw / th) > 0.01) return crop;
        }
        var big = CropMath.Largest(ratio, tw, th, angle);
        return big.W > crop.W ? big : crop;
    }

    void ShowStraighten() => _straightenValue.Text = _recipe.Straighten.ToString("+0.0;−0.0;0", CultureInfo.CurrentCulture) + "°";

    void Slider(StackPanel stack, string name, double min, double max, double step, Func<EditRecipe, double> get, Func<EditRecipe, double, EditRecipe> set, Func<double, string>? format = null)
    {
        format ??= v => v.ToString("+0;−0;0", CultureInfo.CurrentCulture);
        var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2), MaxWidth = 760 };
        // The name is a button: tap it to put the slider back to 0.
        var label = new GlassButton(null, name) { Width = 140 };
        label.SetRest(Brushes.Transparent);
        label.BorderThickness = new Thickness(0);
        label.ToolTip = "Tap to reset " + name.ToLowerInvariant();
        DockPanel.SetDock(label, Dock.Left);
        var value = Ui.Text(format(get(_recipe)), 14, White);
        value.Width = 64;
        value.TextAlignment = TextAlignment.Right;
        DockPanel.SetDock(value, Dock.Right);
        var slider = new GlassSlider(min, max, get(_recipe), step);
        AutomationProperties.SetName(slider, name);
        slider.ValueChanged += v => { _recipe = set(_recipe, v); value.Text = format(v); RenderColour(); };
        label.Click += () => { slider.Value = 0; _recipe = set(_recipe, 0); value.Text = format(0); RenderColour(); };
        row.Children.Add(label);
        row.Children.Add(value);
        row.Children.Add(slider);
        stack.Children.Add(row);
        _sliders[name] = (slider, value);
    }

    void Change(EditRecipe r, bool rebuild = true)
    {
        var (tw, th) = r.TurnedSize(_pw, _ph);
        _recipe = r with { Crop = CropMath.FitInside(r.Crop, Math.Max(1, tw), Math.Max(1, th), r.Straighten) };
        if (rebuild) BuildPanel();
        Layout();
    }

    (double tw, double th) Turned()
    {
        var (tw, th) = _recipe.TurnedSize(Math.Max(1, _pw), Math.Max(1, _ph));
        return (tw, th);
    }

    // ───────── preview ─────────

    /// <summary>The light and colour sliders on the screen-sized copy, in the background; a newer change replaces an older one.</summary>
    void RenderColour()
    {
        if (_proxyPx is null || _proxy is null) return;
        if (_rendering) { _renderAgain = true; return; }
        var colour = _recipe.ColourOnly;
        if (colour.IsIdentity) { _adjusted = _proxy; Show(); return; }
        _rendering = true;
        int version = ++_renderVersion;
        var src = _proxyPx;
        int w = _pw, h = _ph;
        Task.Run(() =>
        {
            var px = (byte[])src.Clone();
            PhotoEdit.Adjust(px, colour);
            return PhotoEditIo.FromBgra(px, w, h);
        }).ContinueWith(t =>
        {
            _rendering = false;
            if (version == _renderVersion && t.Status == TaskStatus.RanToCompletion && _proxyPx == src) { _adjusted = t.Result; Show(); }
            if (_renderAgain) { _renderAgain = false; RenderColour(); }
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    void SetBefore(bool on)
    {
        if (_before == on) return;
        _before = on;
        Layout();
    }

    void Show() => _image.Source = _before ? _proxy : _adjusted ?? _proxy;

    /// <summary>Places the picture (turned, flipped, straightened) and, in Crop, the frame; in Light and Colour, the cropped picture fills the space.</summary>
    void Layout()
    {
        Show();
        if (_proxy is null || _pw < 1) { _overlay.Visibility = Visibility.Collapsed; return; }
        var r = _before ? EditRecipe.None : _recipe;
        var (tw, th) = r.TurnedSize(_pw, _ph);
        _content.Width = tw;
        _content.Height = th;
        Canvas.SetLeft(_image, (tw - _pw) / 2.0);
        Canvas.SetTop(_image, (th - _ph) / 2.0);
        _flip.ScaleX = r.FlipH ? -1 : 1;
        _turn.Angle = r.Turns * 90 + r.Straighten;

        bool cropping = _tab == 0 && !_before;
        var c = r.Crop;
        var region = cropping ? new Rect(0, 0, tw, th) : new Rect(c.X * tw, c.Y * th, c.W * tw, c.H * th);
        double W = _stage.ActualWidth, H = _stage.ActualHeight;
        double margin = cropping ? 34 : 12;
        if (W < 2 * margin + 10 || H < 2 * margin + 10) return;
        double k = Math.Min((W - 2 * margin) / region.Width, (H - 2 * margin) / region.Height);
        double ox = (W - region.Width * k) / 2 - region.X * k, oy = (H - region.Height * k) / 2 - region.Y * k;
        _view.Matrix = new Matrix(k, 0, 0, k, ox, oy);
        _content.Clip = cropping || _before ? null : new RectangleGeometry(region);

        if (!cropping) { _overlay.Visibility = Visibility.Collapsed; return; }
        _overlay.Visibility = Visibility.Visible;
        var screen = new Rect(ox + c.X * tw * k, oy + c.Y * th * k, c.W * tw * k, c.H * th * k);
        _dim.Data = new GeometryGroup { FillRule = FillRule.EvenOdd, Children = { new RectangleGeometry(new Rect(0, 0, W, H)), new RectangleGeometry(screen) } };
        Canvas.SetLeft(_frame, screen.X);
        Canvas.SetTop(_frame, screen.Y);
        _frame.Width = screen.Width;
        _frame.Height = screen.Height;
        var thirds = new GeometryGroup();
        for (int i = 1; i <= 2; i++)
        {
            double x = screen.X + screen.Width * i / 3, y = screen.Y + screen.Height * i / 3;
            thirds.Children.Add(new LineGeometry(new Point(x, screen.Y), new Point(x, screen.Bottom)));
            thirds.Children.Add(new LineGeometry(new Point(screen.X, y), new Point(screen.Right, y)));
        }
        _thirds.Data = thirds;
        // Corner brackets and edge bars, drawn just outside the frame: big enough to see under a finger.
        double L = Math.Min(28, Math.Min(screen.Width, screen.Height) / 3), o = 2.5;
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            void Poly(params Point[] pts) { ctx.BeginFigure(pts[0], false, false); for (int i = 1; i < pts.Length; i++) ctx.LineTo(pts[i], true, false); }
            double l = screen.Left - o, t = screen.Top - o, rr = screen.Right + o, b = screen.Bottom + o;
            Poly(new Point(l, t + L), new Point(l, t), new Point(l + L, t));
            Poly(new Point(rr - L, t), new Point(rr, t), new Point(rr, t + L));
            Poly(new Point(l, b - L), new Point(l, b), new Point(l + L, b));
            Poly(new Point(rr - L, b), new Point(rr, b), new Point(rr, b - L));
            double mx = screen.Left + screen.Width / 2, my = screen.Top + screen.Height / 2, e = Math.Min(16, L / 2);
            Poly(new Point(mx - e, t), new Point(mx + e, t));
            Poly(new Point(mx - e, b), new Point(mx + e, b));
            Poly(new Point(l, my - e), new Point(l, my + e));
            Poly(new Point(rr, my - e), new Point(rr, my + e));
        }
        _corners.Data = g;
    }

    // ───────── dragging the frame ─────────

    Point ToUnit(Point screen)
    {
        var (tw, th) = Turned();
        var m = _view.Matrix;
        return new Point((screen.X - m.OffsetX) / m.M11 / tw, (screen.Y - m.OffsetY) / m.M22 / th);
    }

    CropHandle HandleAt(Point screen)
    {
        if (_tab != 0 || _proxy is null || _before) return CropHandle.None;
        var (tw, th) = Turned();
        double k = _view.Matrix.M11;
        if (k <= 0) return CropHandle.None;
        var u = ToUnit(screen);
        // A finger-sized reach (about 24 px either side) around each edge.
        return CropMath.HitTest(_recipe.Crop, u.X, u.Y, 24 / k / tw, 24 / k / th);
    }

    bool Press(Point p)
    {
        Focus();
        var h = HandleAt(p);
        if (h == CropHandle.None) return false;
        _handle = h;
        _dragStart = _recipe.Crop;
        _dragFrom = ToUnit(p);
        return true;
    }

    void Move(Point p)
    {
        if (_handle == CropHandle.None) return;
        var (tw, th) = Turned();
        var u = ToUnit(p);
        var ratio = CropAspects.Ratio(_recipe.Aspect, tw, th);
        _recipe = _recipe with { Crop = CropMath.Drag(_dragStart, _handle, u.X - _dragFrom.X, u.Y - _dragFrom.Y, ratio, tw, th, _recipe.Straighten) };
        Layout();
    }

    void Release() => _handle = CropHandle.None;

    void HoverCursor(Point p)
    {
        var h = HandleAt(p);
        _stage.Cursor = h switch
        {
            CropHandle.TopLeft or CropHandle.BottomRight => Cursors.SizeNWSE,
            CropHandle.TopRight or CropHandle.BottomLeft => Cursors.SizeNESW,
            CropHandle.Left or CropHandle.Right => Cursors.SizeWE,
            CropHandle.Top or CropHandle.Bottom => Cursors.SizeNS,
            CropHandle.Move => Cursors.SizeAll,
            _ => null,
        };
    }
}
