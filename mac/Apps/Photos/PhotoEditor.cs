using System.Globalization;
using Arctolite.Core.Apps.Photos;
using Arctolite.Services;

namespace Arctolite.UI.Photos;

/// <summary>
/// Arctolite Photos' editor, over the viewer: one click for better light (Auto), Crop (free or a shape, turn, flip,
/// straighten, perspective), Filters, Light, Colour, Curves, Detail and Repair (spots and red eyes). Hold "Before" (or the
/// \ key) to see the original; ⌘Z takes back step by step. Non-destructive: Done keeps the edit as a sidecar recipe beside
/// the photo; "Save as copy" and "Save" bake it into a file, off the UI thread.
/// <para>The preview works on a screen-sized copy, made in the background (the newest change wins). While cropping, the
/// whole picture is shown and turned with transforms, instantly; everywhere else it is the finished picture.</para>
/// </summary>
public sealed partial class PhotoEditor : Grid
{
    const int ProxyPx = 2048;
    static readonly IBrush White = Brushes.White, Soft = new SolidColorBrush(Color.FromArgb(0xB0, 255, 255, 255)).ToImmutable();
    static readonly string[] Tabs = ["Crop", "Filters", "Light", "Colour", "Curves", "Detail", "Repair", "Markup"]; const int Crop = 0, Filters = 1, Light = 2, Colour = 3, Curves = 4, Detail = 5, Repair = 6, Drawn = 7;

    readonly Canvas _stage = new() { ClipToBounds = true, Background = Brushes.Black };
    readonly Canvas _content = new() { RenderTransformOrigin = RelativePoint.TopLeft, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    readonly Image _image = new() { Stretch = Stretch.Fill, RenderTransformOrigin = RelativePoint.Center };
    readonly MatrixTransform _view = new(); readonly ScaleTransform _flip = new(1, 1); readonly RotateTransform _turn = new();
    readonly CropFrame _overlay = new() { IsHitTestVisible = false }; readonly Ellipse _brush = new() { Stroke = White, StrokeThickness = 1.5, IsVisible = false, IsHitTestVisible = false };
    readonly Border _busy; readonly TextBlock _busyText = Ui.Text("Saving…", 16, White, FontWeight.SemiBold);
    readonly ContentControl _panel = new(); readonly ChoiceChips _tabs; readonly GlassButton _save, _saveCopy, _done, _undoBtn, _redoBtn; readonly TextBlock _straightenValue = Ui.Text("0°", 13, White); readonly WrapPanel _bar;
    GlassSlider? _straighten; CurveBox? _curve; int _channel, _brushKind; double _brushSize = 24;

    string? _path; EditRecipe _recipe = EditRecipe.None, _initial = EditRecipe.None; int _tab, _renderVersion; bool _before, _working, _rendering, _renderAgain, _picking, _opaque; CancellationTokenSource? _load; Matrix _m = Matrix.Identity;
    // The screen-sized original, the same with the repairs in it, and what was made of them last: the whole picture (for cropping) and the finished one.
    Bitmap? _proxy, _flat, _final; byte[]? _proxyPx, _mended; string _mendedFor = ""; int _pw, _ph; int[]? _tones; Bitmap[]? _looks; string _looksFor = "";
    double _zoom = 1; Vector _pan;   // looking closer (everywhere but in Crop)
    readonly List<EditRecipe> _undo = [], _redo = []; string _lastStep = ""; long _lastStepAt;
    // Dragging the crop frame.
    CropHandle _handle; CropRect _dragStart; Point _dragFrom;

    public Action<string> Toast { get; set; } = _ => { };
    public Func<string, string, string, Task<bool>>? Confirm { get; set; }
    /// <summary>An edit copied from another photo (its light, colour, filter and detail); null: none yet.</summary>
    public Func<EditRecipe?>? Copied { get; set; } public Action<EditRecipe>? CopyEdit { get; set; }
    /// <summary>Closed. With a path: the edit was kept (Done) or a file was written (Save, Save as copy).</summary>
    public event Action<string?>? Finished; public event Action? Opened;
    public bool IsOpen { get; private set; }
    internal EditRecipe Recipe => _recipe; internal bool Ready => _proxyPx is not null && !_working && !_rendering; internal Bitmap? Preview => _image.Source as Bitmap;
    internal Rect Frame => _overlay.Frame; internal Canvas Stage => _stage; internal double Zoom => _zoom; internal (int Undo, int Redo) Steps => (_undo.Count, _redo.Count); internal int Tab => _tab;

    public PhotoEditor()
    {
        IsVisible = false; Background = Brushes.Black; Focusable = true; FocusAdorner = null; RowDefinitions.Add(new RowDefinition(GridLength.Auto)); RowDefinitions.Add(new RowDefinition()); RowDefinitions.Add(new RowDefinition(GridLength.Auto)); RenderOptions2.HighQuality(_image);
        // ── Top: cancel, auto, undo, redo, reset, before, save as copy, save, done.
        GlassButton B(string glyph, string? text, string tip, Action act, bool accent = false) { var b = new GlassButton(glyph, text, accent, glyphSize: 13) { Margin = new Thickness(0, 0, 8, 6), MinHeight = 36 }; if (text is null) { b.MinWidth = 40; b.Padding = new Thickness(11, 0); } b.ToolTip = tip; if (text is null) AutomationProperties.SetName(b, tip.Split(" (")[0]); b.Click += act; return b; }
        _saveCopy = B("sf:plus.square.on.square", "Save as copy", "Writes a new picture next to this one with the edits in it (⇧⌘S)", () => _ = Bake(false)); _save = B("\uE74E", "Save", "Writes the edits into this picture (the original is kept so you can revert) (⌘S)", () => _ = Bake(true)); _done = B("\uE8FB", "Done", "Keeps the edit; the original file isn't changed (Return)", Done, true);
        _undoBtn = B("\uE7A7", null, "Undo (⌘Z)", Undo); _redoBtn = B("\uE7A6", null, "Redo (⇧⌘Z)", Redo);
        _bar = new WrapPanel { Margin = new Thickness(Apps.AppWindow.WindowControlsInset, 9, 10, 2) }; foreach (var c in new Control[] { B("\uE711", "Cancel", "Leaves the picture as it was (Esc)", () => _ = Cancel()), B("sf:wand.and.stars", "Auto", "Better light and colour with one click; every slider can still be changed (A)", Auto), _undoBtn, _redoBtn, B("\uE777", "Reset", "Back to the original (every edit)", Reset), BeforeButton(), _saveCopy, _save, _done }) _bar.Children.Add(c); Children.Add(_bar);
        // ── Middle: the picture.
        _image.RenderTransform = new TransformGroup { Children = { _flip, _turn } }; _content.Children.Add(_image); _content.RenderTransform = _view; _stage.Children.Add(_content); _stage.Children.Add(_overlay); _stage.Children.Add(_brush); _stage.Children.Add(_ink); SetRow(_stage, 1); Children.Add(_stage); _stage.SizeChanged += (_, _) => Layout(); bool down = false; Point last = default;
        UI.Touch.SetDrags(_stage, true); _stage.PointerPressed += (_, e) => { if (!e.GetCurrentPoint(_stage).Properties.IsLeftButtonPressed) return; e.Handled = true; last = e.GetPosition(_stage); if (e.ClickCount % 2 == 0 && _tab == Drawn && _tool == 0) { _ = ChangeWords(last); return; } if (e.ClickCount % 2 == 0 && _tab is not (Crop or Repair or Drawn) && !_picking) { ZoomTo(_zoom > 1.05 ? 1 : 2.5, last); return; } if (Press(last)) { down = true; e.Pointer.Capture(_stage); } };
        _stage.PointerMoved += (_, e) => { var p = e.GetPosition(_stage); if (down) Move(p, p - last); else HoverCursor(p); last = p; }; void Up() { if (down && _tab == Repair) Stroke(null); if (down && _tab == Drawn) InkDone(); down = false; _handle = CropHandle.None; } _stage.PointerReleased += (_, e) => { Up(); e.Pointer.Capture(null); }; _stage.PointerCaptureLost += (_, _) => Up(); _stage.PointerExited += (_, _) => _brush.IsVisible = false;
        _stage.PointerWheelChanged += (_, e) => { if (_tab == Crop) return; e.Handled = true; if ((e.KeyModifiers & (KeyModifiers.Meta | KeyModifiers.Control)) != 0 || _zoom <= 1.001 && e.Delta.X == 0) ZoomTo(_zoom * Math.Pow(1.15, e.Delta.Y), e.GetPosition(_stage)); else { _pan += e.Delta * 50; Layout(); } };
        _stage.AddHandler(PointerTouchPadGestureMagnifyEvent, (_, e) => { e.Handled = true; if (_tab != Crop) ZoomTo(_zoom * (1 + (e.Delta.X != 0 ? e.Delta.X : e.Delta.Y)), e.GetPosition(_stage)); });
        // ── Bottom: the tool panel and the tabs.
        _tabs = new ChoiceChips(Tabs, 0) { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(8, 4, 0, 0) }; _tabs.SelectionChanged += i => { _tab = i; _picking = false; _chosen = -1; _ink.Now = null; _zoom = 1; _pan = default; BuildPanel(); Render(); Layout(); }; var bottom = new StackPanel { Margin = new Thickness(16, 8, 16, 10) }; bottom.Children.Add(_panel); bottom.Children.Add(_tabs); var bb = new Border { Background = new SolidColorBrush(Color.FromRgb(0x16, 0x16, 0x18)), Child = bottom }; SetRow(bb, 2); Children.Add(bb);
        _busyText.HorizontalAlignment = HorizontalAlignment.Center; _busy = new Border { Background = new SolidColorBrush(Color.FromArgb(0xB0, 0, 0, 0)), IsVisible = false, Child = _busyText }; SetRowSpan(_busy, 3); Children.Add(_busy);
        AddHandler(KeyUpEvent, (_, e) => { if (e.Key == Key.Oem5 && _before) { SetBefore(false); e.Handled = true; } }, RoutingStrategies.Tunnel); LostFocus += (_, _) => { if (_before) SetBefore(false); }; bool wide = false, low = false; SizeChanged += (_, e) => { bool now = e.NewSize.Width >= 900; bool lowNow = e.NewSize.Height < 660; if (now != wide || lowNow != low) { wide = now; low = lowNow; if (IsOpen) BuildPanel(); } };
    }
    public Control TopRow => _bar; public void Inset(double left) => _bar.Margin = new Thickness(left, 9, 10, 2);

    Control BeforeButton()
    {
        // Press and hold: the original; let go: the edit.
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center }; row.Children.Add(Ui.Icon("\uE7B3", 13, White)); var t = Ui.Text("Hold for before", 14, White, FontWeight.SemiBold); t.Margin = new Thickness(8, 0, 0, 0); row.Children.Add(t);
        var b = new Border { Child = row, Padding = new Thickness(14, 0, 15, 0), MinHeight = 34, CornerRadius = new CornerRadius(11), Background = Skin.GlassFill, Cursor = Cursors.Hand, Margin = new Thickness(0, 0, 8, 6) }; AutomationProperties.SetName(b, "Hold to see the original"); b.ToolTip = "Hold to see the original (or hold the \\ key)";
        b.PointerPressed += (_, e) => { e.Handled = true; e.Pointer.Capture(b); SetBefore(true); }; b.PointerReleased += (_, e) => { e.Handled = true; e.Pointer.Capture(null); SetBefore(false); }; b.PointerCaptureLost += (_, _) => SetBefore(false); return b;
    }

    // ───────── open and close ─────────

    public void Open(string path)
    {
        _path = path; _initial = _recipe = PhotoEditIo.LoadRecipe(path) ?? EditRecipe.None; Drop(); _undo.Clear(); _redo.Clear(); _lastStep = ""; _tab = 0; _chosen = -1; _ink.Now = null; _zoom = 1; _pan = default; _picking = false; _tabs.Select(0, false); Steps_(); IsOpen = true; IsVisible = true; Opened?.Invoke(); Anim.Set(this, OpacityProperty, 0); Anim.Fade(this, 1, 160); BuildPanel(); Layout(); Focus(); _save.IsVisible = PhotoEditIo.CanReplace(path); _load?.Cancel(); var cts = _load = new CancellationTokenSource(); Busy("Opening…");
        Task.Run(() => Imaging.Load(path, ProxyPx) is { } p ? (p.ToBitmap(), p) : default, cts.Token).ContinueWith(t =>
        {
            if (cts.IsCancellationRequested || _path != path || !IsOpen) { if (t.Status == TaskStatus.RanToCompletion) t.Result.Item1?.Dispose(); return; } Busy(null); if (t.Status != TaskStatus.RanToCompletion || t.Result.Item1 is not { } pic) { Toast("This picture can't be edited."); Close(null); return; }
            _proxy = _flat = _final = pic; _opaque = t.Result.p.Opaque; (_proxyPx, _pw, _ph) = (t.Result.p.Data, t.Result.p.W, t.Result.p.H); if (_tab is Filters or Curves) BuildPanel(); Render(); Layout();
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }
    void Drop()
    {
        _image.Source = null; foreach (var b in new[] { _flat, _final }.Distinct()) if (!ReferenceEquals(b, _proxy)) b?.Dispose(); _proxy?.Dispose(); _proxy = _flat = _final = null; _finalOf = null; _flatOf = null; _proxyPx = _mended = null; _mendedFor = ""; _tones = null; if (_looks is not null) foreach (var b in _looks) b.Dispose(); _looks = null; _looksFor = "";
    }
    void Close(string? written) { if (!IsOpen) return; IsOpen = false; _load?.Cancel(); _renderVersion++; _before = false; Anim.Fade(this, 0, 140, () => { if (IsOpen) return; IsVisible = false; _panel.Content = null; Drop(); }); Finished?.Invoke(written); }
    async Task Cancel() { if (_working) return; if (_picking) { _picking = false; BuildPanel(); return; } if (_recipe != _initial && Confirm is not null && !await Confirm("Discard your changes?", "The picture stays as it was.", "Discard")) return; Close(null); }
    void Done()
    {
        if (_working || _path is null || _proxyPx is null) return; if (_recipe == _initial) { Close(null); return; }
        try { PhotoEditIo.SaveRecipe(_path, _recipe); Toast(_recipe.IsIdentity ? "Edits removed" : "Edit kept — the original file isn't changed"); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Toast("Couldn't keep the edit: " + e.Message); return; } Close(_path);
    }
    void Reset() { if (_recipe.IsIdentity) return; Step("reset"); _recipe = EditRecipe.None; All(); }
    void Auto() { if (_proxyPx is null) return; var better = PhotoLook.Auto(Mended() ?? _proxyPx, _recipe); if (better == _recipe) { Toast("Auto has nothing more to improve."); return; } Step("auto"); _recipe = better; if (_tab is Crop or Repair or Filters) { _tabs.Select(Light, true); } All(); }
    void All() { BuildPanel(); Render(); Layout(); }

    // ───────── step by step ─────────

    /// <summary>Remembers how it is now, before a change. Many small changes of the same thing (a slider being dragged) are one step.</summary>
    void Step(string what) { long now = Environment.TickCount64; bool same = what == _lastStep && now - _lastStepAt < 900; _lastStep = what; _lastStepAt = now; if (same) return; _undo.Add(_recipe); if (_undo.Count > 200) _undo.RemoveAt(0); _redo.Clear(); Steps_(); }
    void Undo() { if (_undo.Count == 0) return; _redo.Add(_recipe); _recipe = _undo[^1]; _undo.RemoveAt(_undo.Count - 1); _chosen = -1; _lastStep = ""; Steps_(); All(); }
    void Redo() { if (_redo.Count == 0) return; _undo.Add(_recipe); _recipe = _redo[^1]; _redo.RemoveAt(_redo.Count - 1); _chosen = -1; _lastStep = ""; Steps_(); All(); }
    void Steps_() { _undoBtn.IsEnabled = _undo.Count > 0; _redoBtn.IsEnabled = _redo.Count > 0; }

    async Task Bake(bool replace)
    {
        if (_working || _path is not { } path || _proxyPx is null) return; if (_recipe.IsIdentity) { Toast("Nothing to save: make an edit first."); return; }
        if (replace) { if (!PhotoEditIo.CanReplace(path)) { Toast("This kind of picture can't be saved over — use Save as copy."); return; } if (Confirm is not null && !await Confirm("Save over this picture?", "The edits go into the file. The original is kept, so ⋯ › Revert to original brings it back.", "Save")) return; }
        var recipe = _recipe; _working = true; Busy("Saving…"); string? problem = null; var dest = await Task.Run(() => PhotoEditIo.Bake(path, recipe, replace, out problem)); _working = false; Busy(null); if (dest is null) { Toast(problem ?? "Couldn't save."); return; }
        Toast(replace ? "Saved. ⋯ › Revert to original brings the original back." : "Saved " + Path.GetFileName(dest)); Close(dest);   // a copy has the edits in it; the photo itself keeps its edit as before
    }
    void Busy(string? text) { _busyText.Text = text ?? ""; _busy.IsVisible = text is not null; _save.IsEnabled = _saveCopy.IsEnabled = _done.IsEnabled = text is null; }

    public void OnKey(KeyEventArgs e)
    {
        bool cmd = e.KeyModifiers.HasFlag(KeyModifiers.Meta), shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift); if (e.Source is TextBox || e.Source is GlassButton && e.Key is Key.Space or Key.Enter && e.Source is GlassButton) return; if (e.Source is CurveBox && !cmd && e.Key is Key.Left or Key.Right or Key.Up or Key.Down or Key.Delete or Key.Back) return;
        switch (e.Key)
        {
            case Key.Escape: _ = Cancel(); break; case Key.Enter when !cmd: Done(); break; case Key.S when cmd: _ = Bake(!shift); break; case Key.Oem5: SetBefore(true); break; case Key.Z when cmd: if (shift) Redo(); else Undo(); break;
            case Key.C when cmd && shift: CopyIt(); break; case Key.V when cmd && shift: PasteIt(); break; case Key.A when !cmd: Auto(); break;
            case Key.R when !cmd: Step("turn"); Change(_recipe.RotateOnScreen(shift ? -1 : 1)); break; case Key.C when !cmd: _tabs.Select(Crop, true); break; case Key.F when !cmd: _tabs.Select(Filters, true); break; case Key.L when !cmd: _tabs.Select(Light, true); break; case Key.O when !cmd: _tabs.Select(Colour, true); break; case Key.U when !cmd: _tabs.Select(Curves, true); break; case Key.D when !cmd: _tabs.Select(Detail, true); break; case Key.H when !cmd: _tabs.Select(Repair, true); break; case Key.M when !cmd: _tabs.Select(Drawn, true); break; case Key.Delete or Key.Back when _tab == Drawn && _chosen >= 0: TakeAway(); break;
            case Key.OemOpenBrackets when _tab == Repair: Size(_brushSize / 1.2); break; case Key.OemCloseBrackets when _tab == Repair: Size(_brushSize * 1.2); break; case Key.D0 when !cmd: ZoomTo(1, default); break; case Key.OemPlus when _tab != Crop: ZoomTo(_zoom * 1.3, Middle); break; case Key.OemMinus when _tab != Crop: ZoomTo(_zoom / 1.3, Middle); break; default: return;
        }
        e.Handled = true;
    }
    void CopyIt() { if (_recipe.Style.IsIdentity) { Toast("There's no light, colour or filter to copy yet."); return; } CopyEdit?.Invoke(_recipe.Style); Toast("Edits copied. Paste them on another photo (⇧⌘V)."); }
    void PasteIt() { if (Copied?.Invoke() is not { } c) { Toast("Copy the edits of a photo first (⇧⌘C)."); return; } Step("paste"); _recipe = _recipe.WithStyle(c); All(); Toast("Edits pasted"); }

    // ───────── the panels ─────────

    void BuildPanel()
    {
        _straighten = null; _curve = null; _stage.Cursor = null; _brush.IsVisible = false; bool low = Bounds.Height is > 0 and < 660; var stack = new StackPanel { Margin = new Thickness(0, 0, low ? 14 : 0, 0) }; double tall = low ? 128 : 230;
        switch (_tab)
        {
            case Crop: CropPanel(stack); break; case Filters: FilterPanel(stack); break; case Curves: CurvePanel(stack); break; case Repair: RepairPanel(stack); break; case Drawn: InkPanel(stack); break;
            case Light:
                Slider(stack, "Exposure", -2, 2, 0.05, r => r.Exposure, (r, v) => r with { Exposure = v }, v => (v >= 0 ? "+" : "") + v.ToString("0.00", CultureInfo.CurrentCulture)); Slider(stack, "Brightness", -100, 100, 1, r => r.Brightness, (r, v) => r with { Brightness = v }); Slider(stack, "Contrast", -100, 100, 1, r => r.Contrast, (r, v) => r with { Contrast = v });
                Slider(stack, "Highlights", -100, 100, 1, r => r.Highlights, (r, v) => r with { Highlights = v }); Slider(stack, "Shadows", -100, 100, 1, r => r.Shadows, (r, v) => r with { Shadows = v }); Slider(stack, "White point", -100, 100, 1, r => r.WhitePoint, (r, v) => r with { WhitePoint = v }); Slider(stack, "Black point", -100, 100, 1, r => r.BlackPoint, (r, v) => r with { BlackPoint = v }); break;
            case Colour:
                Slider(stack, "Saturation", -100, 100, 1, r => r.Saturation, (r, v) => r with { Saturation = v }); Slider(stack, "Vibrance", -100, 100, 1, r => r.Vibrance, (r, v) => r with { Vibrance = v }); Slider(stack, "Warmth", -100, 100, 1, r => r.Warmth, (r, v) => r with { Warmth = v }); Slider(stack, "Tint", -100, 100, 1, r => r.Tint, (r, v) => r with { Tint = v });
                var pick = new GlassButton("sf:eyedropper", _picking ? "Now click something that should be grey or white" : "White balance: pick a grey", glyphSize: 13) { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 2) }; pick.SetAccent(_picking); pick.Click += () => { _picking = !_picking; BuildPanel(); }; pick.ToolTip = "Click a part of the photo that is really grey or white; the colours are set to match"; stack.Children.Add(pick); break;
            case Detail:
                Slider(stack, "Sharpen", 0, 100, 1, r => r.Sharpen, (r, v) => r with { Sharpen = v }); Slider(stack, "Definition", -100, 100, 1, r => r.Definition, (r, v) => r with { Definition = v }); Slider(stack, "Less noise", 0, 100, 1, r => r.Noise, (r, v) => r with { Noise = v }); Slider(stack, "Vignette", -100, 100, 1, r => r.Vignette, (r, v) => r with { Vignette = v });
                var see = Ui.Text("Double-click the picture to look closer.", 12.5, Soft); see.HorizontalAlignment = HorizontalAlignment.Center; see.Margin = new Thickness(0, 4, 0, 2); stack.Children.Add(see); break;
        }
        Control content = stack; if (Bounds.Width >= 900 && _tab is Light or Colour or Detail && Bounds.Width >= 900) { // two columns when there is room
            var rows = stack.Children.OfType<DockPanel>().ToList(); var rest = stack.Children.Except(rows).ToList(); stack.Children.Clear(); var g = new Grid { ColumnDefinitions = { new(GridLength.Star), new(new GridLength(36)), new(GridLength.Star) }, MaxWidth = 1180 }; int half = (rows.Count + 1) / 2; for (int i = 0; i < half; i++) g.RowDefinitions.Add(new RowDefinition(GridLength.Auto)); for (int i = 0; i < rows.Count; i++) { SetColumn(rows[i], i < half ? 0 : 2); SetRow(rows[i], i % half); g.Children.Add(rows[i]); } var all = new StackPanel(); all.Children.Add(g); foreach (var c in rest) all.Children.Add(c); content = all; }
        _panel.Content = new ScrollViewer { Content = content, MaxHeight = tall, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    }

    void CropPanel(StackPanel stack)
    {
        var aspects = new ChoiceChips(CropAspects.Order.Select(CropAspects.Name).ToList(), Array.IndexOf(CropAspects.Order, _recipe.Aspect)) { HorizontalAlignment = HorizontalAlignment.Center };
        aspects.SelectionChanged += i => { Step("aspect"); var a = CropAspects.Order[i]; var (w2, h2) = Turned(); var ratio = CropAspects.Ratio(a, w2, h2); Change(_recipe with { Aspect = a, Crop = ratio is null ? _recipe.Crop : CropMath.WithAspect(_recipe.Crop, ratio, w2, h2, _recipe.Straighten) }, false); }; stack.Children.Add(aspects);
        var row = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0) }; void Tool(string glyph, string text, Action act) { var b = new GlassButton(glyph, text, glyphSize: 14) { Margin = new Thickness(0, 4, 8, 4) }; b.Click += () => { Step("turn"); act(); }; row.Children.Add(b); }
        Tool("sf:rotate.left", "Rotate left", () => Change(_recipe.RotateOnScreen(-1))); Tool("sf:rotate.right", "Rotate right", () => Change(_recipe.RotateOnScreen(1))); Tool("sf:arrow.left.and.right.righttriangle.left.righttriangle.right", "Flip", () => Change(_recipe.FlipHorizontalOnScreen())); Tool("sf:arrow.up.and.down.righttriangle.up.righttriangle.down", "Flip vertical", () => Change(_recipe.FlipVerticalOnScreen()));
        Tool("\uE777", "Reset crop", () => { Change(_recipe with { QuarterTurns = 0, FlipH = false, Straighten = 0, Crop = CropRect.Full, Aspect = CropAspect.Free, PerspectiveX = 0, PerspectiveY = 0 }); Render(); }); stack.Children.Add(row);
        _straighten = new GlassSlider(-45, 45, _recipe.Straighten, 0.1); _straighten.ValueChanged += v =>
        {
            Step("straighten"); var (w2, h2) = Turned(); var crop = CropMath.FitInside(_recipe.Crop, w2, h2, v);   // the frame shrinks just enough to stay on the turned picture (no empty corners)
            if (Math.Abs(v) < Math.Abs(_recipe.Straighten)) crop = Regrow(crop, w2, h2, v);     // coming back towards level: it grows back to its shape's biggest
            _recipe = _recipe with { Straighten = Math.Round(v, 1), Crop = crop }; ShowStraighten(); Layout();
        };
        stack.Children.Add(Row("Straighten", _straighten, _straightenValue, () => { Step("straighten"); _straighten.Value = 0; Change(_recipe with { Straighten = 0, Crop = Regrow(_recipe.Crop, Turned().W, Turned().H, 0) }, false); ShowStraighten(); }, "Click to level it again (0°)")); ShowStraighten();
        Slider(stack, "Upright", -100, 100, 1, r => PhotoRepair.OnScreen(r).V, (r, v) => PhotoRepair.WithScreen(r, PhotoRepair.OnScreen(r).H, v), tip: "For walls that lean together because the camera looked up or down"); Slider(stack, "Sideways", -100, 100, 1, r => PhotoRepair.OnScreen(r).H, (r, v) => PhotoRepair.WithScreen(r, v, PhotoRepair.OnScreen(r).V), tip: "For a front seen from the side");
    }

    void FilterPanel(StackPanel stack)
    {
        // Small pictures of this photo, one in each filter (made in the background).
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center }; var pics = new List<Image>(); void Add(string? key, string name)
        {
            bool on = _recipe.Filter == key; var img = new Image { Width = 74, Height = 74, Stretch = Stretch.UniformToFill }; pics.Add(img); var box = new Border { Child = img, CornerRadius = new CornerRadius(9), ClipToBounds = true, Background = Skin.GlassFill, BorderThickness = new Thickness(2.5), BorderBrush = on ? White : Brushes.Transparent }; var t = Ui.Text(name, 11.5, on ? White : Soft, on ? FontWeight.SemiBold : FontWeight.Normal); t.HorizontalAlignment = HorizontalAlignment.Center; t.Margin = new Thickness(0, 4, 0, 0); var s = new StackPanel { Width = 86, Background = Brushes.Transparent }; box.HorizontalAlignment = HorizontalAlignment.Center; s.Children.Add(box); s.Children.Add(t);
            AutomationProperties.SetName(s, "Filter: " + name); AutomationProperties.SetItemStatus(s, on ? "Selected" : ""); Apps.Music.Kit.Pressable(s, () => { Step("filter"); _recipe = _recipe with { Filter = key, FilterLess = 0 }; double x = (row.Parent as ScrollViewer)?.Offset.X ?? 0; BuildPanel(); if ((_panel.Content as ScrollViewer)?.Content is StackPanel { Children: [ScrollViewer sv, ..] }) Dispatcher.UIThread.Post(() => sv.Offset = new Vector(x, 0), DispatcherPriority.Loaded); Render(); }); row.Children.Add(s);
        }
        Add(null, "Original"); foreach (var f in PhotoLook.Filters) Add(f.Key, f.Name); stack.Children.Add(new ScrollViewer { Content = row, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Padding = new Thickness(0, 0, 0, 12) });
        if (_recipe.Filter is not null) Slider(stack, "Strength", 0, 100, 1, r => 100 - r.FilterLess, (r, v) => r with { FilterLess = 100 - v }, v => v.ToString("0", CultureInfo.CurrentCulture) + "%", rest: 100);
        if (_proxyPx is null) return; var like = (_recipe with { Filter = null, FilterLess = 0, Spots = null, RedEyes = null, Drawing = null, Sharpen = 0, Definition = 0, Noise = 0, Straighten = 0, PerspectiveX = 0, PerspectiveY = 0 }); var what = _path + like.ToJson(); void Show() { for (int i = 0; i < pics.Count && _looks is not null && i < _looks.Length; i++) pics[i].Source = _looks[i]; } if (what == _looksFor) { Show(); return; }
        var (src, w, h, opaque) = (_proxyPx, _pw, _ph, _opaque); Task.Run(() => { var (sp, sw, sh) = Smaller(src, w, h, 170); return PhotoLook.Filters.Select(f => (string?)f.Key).Prepend(null).Select(k => { var (o, ow, oh) = PhotoEdit.Render(sp, sw, sh, like with { Filter = k }); return new Pixels { Data = o, W = ow, H = oh, Opaque = opaque }.ToBitmap(); }).ToArray(); }).ContinueWith(t => { if (t.Status != TaskStatus.RanToCompletion) return; if (!IsOpen || _proxyPx != src) { foreach (var b in t.Result) b.Dispose(); return; } var old = _looks; _looks = t.Result; _looksFor = what; Show(); if (old is not null) Dispatcher.UIThread.Post(() => { foreach (var b in old) b.Dispose(); }, DispatcherPriority.Background); }, TaskScheduler.FromCurrentSynchronizationContext());
    }
    static (byte[] Px, int W, int H) Smaller(byte[] s, int w, int h, int most)
    {
        double k = Math.Min(1, (double)most / Math.Min(w, h)); int ow = Math.Max(1, (int)(w * k)), oh = Math.Max(1, (int)(h * k)); var o = new byte[ow * oh * 4]; for (int y = 0; y < oh; y++) for (int x = 0; x < ow; x++) { int x0 = (int)((long)x * w / ow), x1 = Math.Max(x0 + 1, (int)((long)(x + 1) * w / ow)), y0 = (int)((long)y * h / oh), y1 = Math.Max(y0 + 1, (int)((long)(y + 1) * h / oh)), n = 0, a = 0, b = 0, c = 0, d = 0; for (int j = y0; j < y1; j++) for (int i = x0; i < x1; i++) { int p = (j * w + i) * 4; a += s[p]; b += s[p + 1]; c += s[p + 2]; d += s[p + 3]; n++; } int q = (y * ow + x) * 4; o[q] = (byte)(a / n); o[q + 1] = (byte)(b / n); o[q + 2] = (byte)(c / n); o[q + 3] = (byte)(d / n); } return (o, ow, oh);
    }

    static readonly Color[] CurveInks = [Colors.White, Color.FromRgb(0xFF, 0x5B, 0x50), Color.FromRgb(0x4C, 0xD9, 0x64), Color.FromRgb(0x4F, 0x9D, 0xFF)];
    void CurvePanel(StackPanel stack)
    {
        var g = new Grid { HorizontalAlignment = HorizontalAlignment.Center, ColumnDefinitions = { new(GridLength.Auto), new(new GridLength(24)), new(GridLength.Auto) } }; _curve = new CurveBox(); g.Children.Add(_curve); var side = new StackPanel { Width = Math.Clamp(Bounds.Width - 330, 200, 420), VerticalAlignment = VerticalAlignment.Center }; SetColumn(side, 2); g.Children.Add(side);
        void Show() => _curve.Set(_channel switch { 1 => _recipe.CurveRed, 2 => _recipe.CurveGreen, 3 => _recipe.CurveBlue, _ => _recipe.Curve }, CurveInks[_channel], Tones()); var chips = new ChoiceChips(["All", "Red", "Green", "Blue"], _channel); chips.SelectionChanged += i => { _channel = i; Show(); }; side.Children.Add(chips);
        _curve.Changed += c => { Step("curve" + _channel); _recipe = _channel switch { 1 => _recipe with { CurveRed = c }, 2 => _recipe with { CurveGreen = c }, 3 => _recipe with { CurveBlue = c }, _ => _recipe with { Curve = c } }; Render(); };
        var row = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) }; void Preset(string name, string? c) { var b = new GlassButton(null, name) { Margin = new Thickness(0, 4, 8, 4) }; b.Click += () => { Step("preset"); _recipe = c == "" ? _recipe with { Curve = null, CurveRed = null, CurveGreen = null, CurveBlue = null } : _recipe with { Curve = c }; _channel = 0; BuildPanel(); Render(); }; row.Children.Add(b); }
        Preset("More contrast", "0,0;64,48;192,208;255,255"); Preset("Lighter", "0,0;110,140;255,255"); Preset("Darker", "0,0;140,112;255,255"); Preset("Straight", ""); side.Children.Add(row); var hint = Ui.Text("Click the line to add a point, then drag it. Left is dark, right is light.", 12.5, Soft, wrap: true); hint.Margin = new Thickness(2, 6, 0, 0); side.Children.Add(hint); Show(); stack.Children.Add(g);
    }
    int[]? Tones() { if (_tones is null && _proxyPx is { } p) { _tones = new int[256]; for (int i = 0; i + 3 < p.Length; i += 16) _tones[(p[i] * 7 + p[i + 1] * 72 + p[i + 2] * 21) / 100]++; } return _tones; }

    void RepairPanel(StackPanel stack)
    {
        var kind = new ChoiceChips(["Spots and small things", "Red eyes"], _brushKind) { HorizontalAlignment = HorizontalAlignment.Center }; kind.SelectionChanged += i => { _brushKind = i; BuildPanel(); }; stack.Children.Add(kind);
        var hint = Ui.Text(_brushKind == 0 ? "Click a spot, or brush over something small: it's covered with what is around it." : "Click each red eye, with the circle just bigger than the pupil.", 13, Soft, wrap: true); hint.HorizontalAlignment = HorizontalAlignment.Center; hint.TextAlignment = TextAlignment.Center; hint.Margin = new Thickness(0, 4, 0, 4); stack.Children.Add(hint);
        var value = Ui.Text(_brushSize.ToString("0"), 13, White); var s = new GlassSlider(6, 120, _brushSize, 1); s.ValueChanged += v => { _brushSize = v; value.Text = v.ToString("0"); }; _size = (s, value); stack.Children.Add(Row("Size", s, value, () => Size(24), "The circle's size ([ and ] keys)")); int n = _brushKind == 0 ? PhotoRepair.List(_recipe.Spots, 5).Count : PhotoRepair.List(_recipe.RedEyes, 3).Count; if (n == 0) return;
        var clear = new GlassButton("\uE777", _brushKind == 0 ? "Take all repairs back" : "Take all back", glyphSize: 13) { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 2) }; clear.Click += () => { Step("clear"); _recipe = _brushKind == 0 ? _recipe with { Spots = null } : _recipe with { RedEyes = null }; All(); }; stack.Children.Add(clear);
    }
    (GlassSlider S, TextBlock T)? _size; void Size(double v) { _brushSize = Math.Clamp(v, 6, 120); if (_size is { } z) { z.S.Value = _brushSize; z.T.Text = _brushSize.ToString("0"); } if (_brush.IsVisible) { var c = _brush.Bounds.Center; Ring(c); } }

    /// <summary>A slider with its name (a button: click it to put the slider back to 0) and value.</summary>
    Control Row(string name, GlassSlider slider, TextBlock value, Action reset, string tip)
    {
        (value.Parent as Panel)?.Children.Remove(value); var row = new DockPanel { MaxWidth = 720 }; var label = new GlassButton(null, name) { Width = 112, MinHeight = 32 }; label.SetRest(Brushes.Transparent); label.HorizontalContentAlignmentLeft = true; label.ToolTip = tip; label.Click += reset; DockPanel.SetDock(label, Dock.Left); value.Width = 54; value.TextAlignment = TextAlignment.Right; DockPanel.SetDock(value, Dock.Right); AutomationProperties.SetName(slider, name + " amount"); row.Children.Add(label); row.Children.Add(value); row.Children.Add(slider); return row;
    }
    void Slider(StackPanel stack, string name, double min, double max, double step, Func<EditRecipe, double> get, Func<EditRecipe, double, EditRecipe> set, Func<double, string>? format = null, double rest = 0, string? tip = null)
    {
        format ??= v => v.ToString(min >= 0 ? "0" : "+0;−0;0", CultureInfo.CurrentCulture); var value = Ui.Text(format(get(_recipe)), 13, White); var s = new GlassSlider(min, max, get(_recipe), step); s.ValueChanged += v => { Step(name); _recipe = set(_recipe, v); value.Text = format(v); Render(); };
        stack.Children.Add(Row(name, s, value, () => { Step("rest " + name); s.Value = rest; _recipe = set(_recipe, rest); value.Text = format(rest); Render(); }, (tip is null ? "" : tip + ". ") + "Click to reset " + name.ToLowerInvariant()));
    }
    /// <summary>The frame after the angle came back towards level: as big as its shape allows, about its middle.</summary>
    CropRect Regrow(CropRect crop, double tw, double th, double angle)
    {
        var ratio = CropAspects.Ratio(_recipe.Aspect, tw, th);
        if (ratio is null && _recipe.Aspect == CropAspect.Free)
        {
            // A free frame that was the whole picture before straightening grows back to the whole picture.
            if (Math.Abs(crop.X + crop.W / 2 - 0.5) > 0.01 || Math.Abs(crop.Y + crop.H / 2 - 0.5) > 0.01) return crop; ratio = crop.W * tw / (crop.H * th); if (Math.Abs(ratio.Value - tw / th) > 0.01) return crop;
        }
        var big = CropMath.Largest(ratio, tw, th, angle); return big.W > crop.W ? big : crop;
    }
    void ShowStraighten() => _straightenValue.Text = _recipe.Straighten.ToString("+0.0;−0.0;0", CultureInfo.CurrentCulture) + "°";
    void Change(EditRecipe r, bool rebuild = true) { var (tw, th) = r.TurnedSize(_pw, _ph); _recipe = r with { Crop = CropMath.FitInside(r.Crop, Math.Max(1, tw), Math.Max(1, th), r.Straighten) }; if (rebuild) BuildPanel(); if (_tab != Crop) Render(); Layout(); }
    (double W, double H) Turned() { var (w, h) = _recipe.TurnedSize(Math.Max(1, _pw), Math.Max(1, _ph)); return (w, h); }

    // ───────── preview ─────────

    EditRecipe? _flatOf, _finalOf; static string MendedKey(EditRecipe r) => $"{r.Spots}|{r.RedEyes}|{r.PerspectiveX:0.##}|{r.PerspectiveY:0.##}";
    byte[]? Mended() => _mended is not null && _mendedFor == MendedKey(_recipe) ? _mended : null;
    /// <summary>What the picture in Crop depends on: everything but the crop itself, the turns and the vignette (its corners aren't known yet).</summary>
    static EditRecipe Flat(EditRecipe r) => r with { QuarterTurns = 0, FlipH = false, Straighten = 0, Crop = CropRect.Full, Aspect = CropAspect.Free, Vignette = 0 };

    /// <summary>Makes the preview from the screen-sized copy, in the background; a newer change replaces an older one.</summary>
    void Render()
    {
        if (_proxyPx is null || _proxy is null) return; if (_rendering) { _renderAgain = true; return; } bool crop = _tab == Crop; var r = crop ? Flat(_recipe) : _recipe; if (crop ? r == _flatOf : r == _finalOf) return; if (r.IsIdentity) { Made(crop, _proxy, r); return; }
        _rendering = true; int version = ++_renderVersion; var src = _proxyPx; int w = _pw, h = _ph; bool opaque = _opaque; var key = MendedKey(r); var had = _mendedFor == key ? _mended : null;
        Task.Run(() => { var from = r.HasRepairs ? had ?? PhotoRepair.Apply(src, w, h, r) : src; var (o, ow, oh) = PhotoEdit.Render(from, w, h, r with { Spots = null, RedEyes = null, PerspectiveX = 0, PerspectiveY = 0 }); return (Markup.Draw(new Pixels { Data = o, W = ow, H = oh, Opaque = opaque }, r, w, h).ToBitmap(), from); }).ContinueWith(t => { _rendering = false; if (t.Status == TaskStatus.RanToCompletion) { if (version == _renderVersion && _proxyPx == src && IsOpen) { _mended = r.HasRepairs ? t.Result.from : null; _mendedFor = key; Made(crop, t.Result.Item1, r); } else t.Result.Item1.Dispose(); } else if (t.Exception is { } e) Log.Warn("Edit preview: " + e.GetBaseException().GetType().Name); if (_renderAgain) { _renderAgain = false; Render(); } }, TaskScheduler.FromCurrentSynchronizationContext());
    }
    void Made(bool crop, Bitmap b, EditRecipe of) { if (!_inking && of.Drawing == _recipe.Drawing) _ink.Now = null; var old = crop ? _flat : _final; if (crop) (_flat, _flatOf) = (b, of); else (_final, _finalOf) = (b, of); Layout(); if (!ReferenceEquals(old, _proxy) && !ReferenceEquals(old, b)) old?.Dispose(); }
    void SetBefore(bool on) { if (_before == on) return; _before = on; Layout(); }

    double _k; Rect _shown;   // the finished picture's scale and place in the window
    /// <summary>Places the picture: in Crop all of it, turned, flipped and straightened, under the frame; else the finished picture, fitted (or closer).</summary>
    void Layout()
    {
        if (_proxy is null || _pw < 1) { _overlay.IsVisible = false; return; } double W = _stage.Bounds.Width, H = _stage.Bounds.Height; bool cropping = _tab == Crop && !_before; double margin = cropping ? 28 : 12; if (W < 2 * margin + 10 || H < 2 * margin + 10) return;
        if (!cropping)
        {
            var pic = _before ? _proxy : _final ?? _proxy; _image.Source = pic; double w = pic.PixelSize.Width, h = pic.PixelSize.Height; _image.Width = w; _image.Height = h; Canvas.SetLeft(_image, 0); Canvas.SetTop(_image, 0); _flip.ScaleX = 1; _turn.Angle = 0; _content.Width = w; _content.Height = h; _overlay.IsVisible = false;
            double fit = Math.Min((W - 2 * margin) / w, (H - 2 * margin) / h), s = fit * _zoom, x = (W - w * s) / 2, y = (H - h * s) / 2; _pan = new Vector(w * s <= W ? 0 : Math.Clamp(_pan.X, W - margin - w * s - x, margin - x), h * s <= H ? 0 : Math.Clamp(_pan.Y, H - margin - h * s - y, margin - y)); x += _pan.X; y += _pan.Y; _view.Matrix = new Matrix(s, 0, 0, s, x, y); _k = s; _shown = new Rect(x, y, w * s, h * s); _ink.Width = W; _ink.Height = H; _ink.InvalidateVisual(); return;
        }
        _image.Source = _flat ?? _proxy; _image.Width = _pw; _image.Height = _ph; var r = _recipe; var (tw, th) = r.TurnedSize(_pw, _ph); _content.Width = tw; _content.Height = th; Canvas.SetLeft(_image, (tw - _pw) / 2.0); Canvas.SetTop(_image, (th - _ph) / 2.0); _flip.ScaleX = r.FlipH ? -1 : 1; _turn.Angle = r.Turns * 90 + r.Straighten; var c = r.Crop;
        double k = Math.Min((W - 2 * margin) / tw, (H - 2 * margin) / th), ox = (W - tw * k) / 2, oy = (H - th * k) / 2; _view.Matrix = _m = new Matrix(k, 0, 0, k, ox, oy); _overlay.IsVisible = true; _overlay.Width = W; _overlay.Height = H; _overlay.Frame = new Rect(ox + c.X * tw * k, oy + c.Y * th * k, c.W * tw * k, c.H * th * k); _overlay.InvalidateVisual();
    }
    Point Middle => new(_stage.Bounds.Width / 2, _stage.Bounds.Height / 2);
    void ZoomTo(double z, Point at) { if (_tab == Crop) return; z = Math.Clamp(z, 1, 8); double f = z / _zoom; if (z <= 1.001) { _zoom = 1; _pan = default; } else { var d = at - Middle; _pan = new Vector(d.X - (d.X - _pan.X) * f, d.Y - (d.Y - _pan.Y) * f); _zoom = z; } Layout(); if (_brush.IsVisible) Ring(at); }

    // ───────── repairing and picking on the picture ─────────

    /// <summary>A place in the window on the original (0–1); null beside the picture.</summary>
    (double X, double Y)? OnOriginal(Point p) { if (_shown.Width < 1 || !_shown.Contains(p)) return null; var (x, y) = PhotoRepair.Source(_recipe, _pw, _ph, (p.X - _shown.X) / _shown.Width, (p.Y - _shown.Y) / _shown.Height); return x is < 0 or > 1 || y is < 0 or > 1 ? null : (x, y); }
    void Ring(Point p) { double d = _brushSize; _brush.Width = _brush.Height = d; Canvas.SetLeft(_brush, p.X - d / 2); Canvas.SetTop(_brush, p.Y - d / 2); _brush.IsVisible = _shown.Contains(p); }
    Point? _strokeAt; long _strokes;
    void Stroke(Point? p)
    {
        if (p is not { } at) { if (_strokeAt is not null) { _strokeAt = null; _strokes++; _lastStep = ""; BuildPanel(); } return; } double r = _brushSize / 2; if (_strokeAt is { } l && ((Vector)(at - l)).Length < r * 1.1 || OnOriginal(at) is not { } o || _proxyPx is null) return; bool first = _strokeAt is null; _strokeAt = at; double side = Math.Max(_pw, _ph), rel = Math.Min(0.24, r / _k / side); // (the finished picture has the proxy's own scale)
        if (_brushKind == 1) { if (!first) return; Step("eye" + _strokes); _recipe = _recipe with { RedEyes = PhotoRepair.Text(PhotoRepair.List(_recipe.RedEyes, 3).Append([o.X, o.Y, rel])) }; Render(); return; }
        var list = PhotoRepair.List(_recipe.Spots, 5); if (list.Count >= 400) { Toast("That's as many repairs as one photo can keep."); return; } Step("spots" + _strokes); var (dx, dy) = PhotoRepair.FindSource(_recipe.HasPerspective ? _proxyPx : Mended() ?? _proxyPx, _pw, _ph, o.X * _pw, o.Y * _ph, rel * side); _recipe = _recipe with { Spots = PhotoRepair.Text(list.Append([o.X, o.Y, rel, dx / side, dy / side])) }; Render();
    }
    void PickGrey(Point p)
    {
        if (OnOriginal(p) is not { } o || (Mended() ?? _proxyPx) is not { } px) return; int cx = (int)(o.X * (_pw - 1)), cy = (int)(o.Y * (_ph - 1)), n = 0; double r = 0, g = 0, b = 0; for (int y = Math.Max(0, cy - 3); y <= Math.Min(_ph - 1, cy + 3); y++) for (int x = Math.Max(0, cx - 3); x <= Math.Min(_pw - 1, cx + 3); x++) { int i = (y * _pw + x) * 4; b += px[i]; g += px[i + 1]; r += px[i + 2]; n++; }
        if (Math.Max(r, Math.Max(g, b)) / n < 12) { Toast("That's too dark to tell its colour. Try something lighter."); return; } Step("grey"); var (w, t) = PhotoLook.Neutral(r / n, g / n, b / n); _recipe = _recipe with { Warmth = w, Tint = t }; _picking = false; BuildPanel(); Render();
    }

    /// <summary>What is around the crop, dimmed; the frame with thirds; corner brackets and edge bars just outside it, big enough to grab.</summary>
    sealed class CropFrame : Control
    {
        static readonly IBrush Dimmed = new SolidColorBrush(Color.FromArgb(0xA0, 0, 0, 0)).ToImmutable(); static readonly IPen Edge = new Pen(Brushes.White, 1.5).ToImmutable(), Thirds = new Pen(new SolidColorBrush(Color.FromArgb(0x70, 255, 255, 255)).ToImmutable(), 1).ToImmutable(), Thick = new Pen(Brushes.White, 4, lineCap: PenLineCap.Square).ToImmutable();
        public Rect Frame;
        public override void Render(DrawingContext dc)
        {
            double W = Bounds.Width, H = Bounds.Height; var f = Frame; dc.FillRectangle(Dimmed, new Rect(0, 0, W, Math.Max(0, f.Y))); dc.FillRectangle(Dimmed, new Rect(0, f.Bottom, W, Math.Max(0, H - f.Bottom))); dc.FillRectangle(Dimmed, new Rect(0, f.Y, Math.Max(0, f.X), f.Height)); dc.FillRectangle(Dimmed, new Rect(f.Right, f.Y, Math.Max(0, W - f.Right), f.Height));
            for (int i = 1; i <= 2; i++) { double x = f.X + f.Width * i / 3, y = f.Y + f.Height * i / 3; dc.DrawLine(Thirds, new Point(x, f.Y), new Point(x, f.Bottom)); dc.DrawLine(Thirds, new Point(f.X, y), new Point(f.Right, y)); } dc.DrawRectangle(null, Edge, f);
            double L = Math.Min(24, Math.Min(f.Width, f.Height) / 3), l = f.X - 2.5, t = f.Y - 2.5, r = f.Right + 2.5, b = f.Bottom + 2.5, e = Math.Min(14, L / 2); void Ln(double x1, double y1, double x2, double y2) => dc.DrawLine(Thick, new Point(x1, y1), new Point(x2, y2));
            Ln(l, t, l + L, t); Ln(l, t, l, t + L); Ln(r, t, r - L, t); Ln(r, t, r, t + L); Ln(l, b, l + L, b); Ln(l, b, l, b - L); Ln(r, b, r - L, b); Ln(r, b, r, b - L); Ln(f.Center.X - e, t, f.Center.X + e, t); Ln(f.Center.X - e, b, f.Center.X + e, b); Ln(l, f.Center.Y - e, l, f.Center.Y + e); Ln(r, f.Center.Y - e, r, f.Center.Y + e);
        }
    }

    // ───────── dragging the frame ─────────

    Point ToUnit(Point p) { var (tw, th) = Turned(); return new Point((p.X - _m.M31) / _m.M11 / tw, (p.Y - _m.M32) / _m.M22 / th); }
    CropHandle HandleAt(Point p) { if (_tab != Crop || _proxy is null || _before) return CropHandle.None; var (tw, th) = Turned(); double k = _m.M11; if (k <= 0) return CropHandle.None; var u = ToUnit(p); return CropMath.HitTest(_recipe.Crop, u.X, u.Y, 14 / k / tw, 14 / k / th); }
    bool Press(Point p) { Focus(); if (_picking) { PickGrey(p); return false; } if (_tab == Repair) { Stroke(p); return true; } if (_tab == Drawn) return InkStart(p); if (_tab != Crop) return _zoom > 1.001; var h = HandleAt(p); if (h == CropHandle.None) return false; _handle = h; _dragStart = _recipe.Crop; _dragFrom = ToUnit(p); Step("crop " + Environment.TickCount64); return true; }
    void Move(Point p, Vector by) { if (_tab == Repair) { Ring(p); Stroke(p); return; } if (_tab == Drawn && (_inking || _dragged is not null)) { InkMove(p); return; } if (_tab != Crop) { _pan += by; Layout(); return; } if (_handle == CropHandle.None) return; var (tw, th) = Turned(); var u = ToUnit(p); _recipe = _recipe with { Crop = CropMath.Drag(_dragStart, _handle, u.X - _dragFrom.X, u.Y - _dragFrom.Y, CropAspects.Ratio(_recipe.Aspect, tw, th), tw, th, _recipe.Straighten) }; Layout(); }
    static readonly Cursor NwSe = new(StandardCursorType.TopLeftCorner), NeSw = new(StandardCursorType.TopRightCorner);
    void HoverCursor(Point p) { if (_tab == Repair) { Ring(p); _stage.Cursor = _brush.IsVisible ? Cursors.None : null; } else if (_tab == Drawn) _stage.Cursor = !_shown.Contains(p) ? null : _tool > 0 ? Cursors.Cross : InkAt(p) >= 0 ? Cursors.SizeAll : null; else _stage.Cursor = _picking && _shown.Contains(p) ? Cursors.Cross : HandleAt(p) switch { CropHandle.TopLeft or CropHandle.BottomRight => NwSe, CropHandle.TopRight or CropHandle.BottomLeft => NeSw, CropHandle.Left or CropHandle.Right => Cursors.SizeWE, CropHandle.Top or CropHandle.Bottom => Cursors.SizeNS, CropHandle.Move => Cursors.SizeAll, _ => null }; }
}
