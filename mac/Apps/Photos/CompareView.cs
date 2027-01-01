using Arctolite.Services;

namespace Arctolite.UI.Photos;

/// <summary>
/// Two photos side by side (one above the other in a tall window) to compare them: pinch, double-click or scroll to
/// zoom and drag to look around, both at once while "Linked" is on. Drag the line between them to give one more room,
/// swap them, or step through the library on the right (or bottom) side with the arrow keys.
/// </summary>
public sealed class CompareView : Grid
{
    /// <summary>One side: the picture on a canvas that clips it.</summary>
    internal sealed class Pane
    {
        public readonly Canvas Host = new() { ClipToBounds = true, Background = Brushes.Black };
        public readonly Image Img = new() { Stretch = Stretch.Fill, RenderTransformOrigin = RelativePoint.TopLeft };
        public readonly MatrixTransform Zoom = new();
        public readonly TextBlock Name = Ui.Text("", 12.5, Brushes.White, FontWeight.SemiBold);
        public readonly Border Label;
        public PhotoItem? Item; public Size Natural; public double FitW, FitH, Tx, Ty; public bool Full; public CancellationTokenSource? Loading; public Bitmap? Own; public Thumbs.Small? Quick; public Point? Drag;
        // Where it's zoomed to: the scale and the point of the picture (0–1) in the middle of the pane.
        public double S = 1, Cx = 0.5, Cy = 0.5;
        public Pane()
        {
            Img.RenderTransform = Zoom; RenderOptions2.HighQuality(Img); Host.Children.Add(Img);
            Label = new Border { Child = Name, Padding = new Thickness(12, 5, 12, 6), CornerRadius = new CornerRadius(13), Background = new SolidColorBrush(Color.FromArgb(0xB0, 0x1C, 0x1C, 0x1E)), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(12, 0, 12, 16), IsHitTestVisible = false, MaxWidth = 420 };
        }
        public void Set(Bitmap? pic, Thumbs.Small? held) { var (own, quick) = (Own, Quick); Own = held is null ? pic : null; Quick = held; Img.Source = pic; if (!ReferenceEquals(own, pic)) own?.Dispose(); Thumbs.Release(quick); }
    }

    readonly Pane _a = new(), _b = new(); readonly Grid _split = new(); readonly Border _divider, _line, _top; readonly GlassButton _sync;
    IReadOnlyList<PhotoItem> _items = Array.Empty<PhotoItem>(); bool _linked = true; bool? _stacked; double _ratio = 0.5;

    public bool IsOpen { get; private set; }
    /// <summary>Linked zoom changed (remembered in the settings).</summary>
    public event Action<bool>? LinkedChanged; public event Action? Closed, Opened;
    internal Pane A => _a; internal Pane B => _b; internal bool Linked => _linked; internal bool Stacked => _stacked == true;

    public CompareView()
    {
        IsVisible = false; Background = Brushes.Black; Focusable = true; FocusAdorner = null; Children.Add(_split);
        // The line between the two photos: thin to look at, wide to grab.
        _line = new Border { Background = new SolidColorBrush(Color.FromArgb(0xD0, 0xFF, 0xFF, 0xFF)) }; var icon = Ui.Icon("sf:arrow.left.and.right", 12, Brushes.White); _knobIcon = icon;
        var knob = new Border { Width = 32, Height = 32, CornerRadius = new CornerRadius(16), Background = new SolidColorBrush(Color.FromArgb(0xF0, 0x2C, 0x2C, 0x2E)), BorderBrush = Skin.GlassStroke, BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = icon };
        var grab = new Grid { Background = Brushes.Transparent }; grab.Children.Add(_line); grab.Children.Add(knob); _divider = new Border { Child = grab, Background = Brushes.Transparent }; AutomationProperties.SetName(_divider, "Divider: drag to resize"); bool moving = false;
        UI.Touch.SetDrags(_divider, true); _divider.PointerPressed += (_, e) => { if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return; e.Handled = true; moving = true; e.Pointer.Capture(_divider); }; _divider.PointerMoved += (_, e) => { if (moving) DragDivider(e.GetPosition(_split)); }; _divider.PointerReleased += (_, e) => { moving = false; e.Pointer.Capture(null); }; _divider.PointerCaptureLost += (_, _) => moving = false;
        foreach (var p in new[] { _a, _b })
        {
            p.Host.AddHandler(PointerTouchPadGestureMagnifyEvent, (_, e) => { e.Handled = true; ZoomAt(p, 1 + (e.Delta.X != 0 ? e.Delta.X : e.Delta.Y), e.GetPosition(p.Host)); });
            // Two fingers move a zoomed picture, a mouse wheel (or ⌘ + scroll) zooms.
            p.Host.PointerWheelChanged += (_, e) => { e.Handled = true; int d = (int)Math.Round(e.Delta.Y * 120); bool smooth = e.Delta.X != 0 || Core.Apps.Photos.PhotoFit.IsSmoothWheel(d); if (smooth && p.S > 1.001 && (e.KeyModifiers & (KeyModifiers.Meta | KeyModifiers.Control)) == 0) Pan(p, e.Delta * 50); else ZoomAt(p, Core.Apps.Photos.PhotoFit.WheelZoomFactor(d), e.GetPosition(p.Host)); };
            p.Host.PointerPressed += (_, e) => { if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return; e.Handled = true; Focus(); var at = e.GetPosition(p.Host); if (e.ClickCount == 2) { DoubleClick(p, at); return; } p.Drag = at; e.Pointer.Capture(p.Host); };
            p.Host.PointerMoved += (_, e) => { if (p.Drag is not { } from) return; var at = e.GetPosition(p.Host); Pan(p, at - from); p.Drag = at; };
            p.Host.PointerReleased += (_, e) => { p.Drag = null; e.Pointer.Capture(null); }; p.Host.PointerCaptureLost += (_, _) => p.Drag = null; p.Host.SizeChanged += (_, _) => { Fit(p); Place(p); };
        }
        // Top: back, title, linked zoom, swap.
        var back = Btn(Glyph.ChevronLeft, "Close compare", Close); _sync = Btn("\uE71B", "Linked zoom", ToggleLinked); var swap = Btn("\uE8AB", "Swap the photos (X)", Swap); var title = Ui.Text("Compare", 15, Brushes.White, FontWeight.SemiBold); title.HorizontalAlignment = HorizontalAlignment.Center;
        var row = new DockPanel { Background = Brushes.Transparent }; DockPanel.SetDock(back, Dock.Left); row.Children.Add(back); foreach (var b in new[] { swap, _sync }) { b.Margin = new Thickness(8, 0, 0, 0); DockPanel.SetDock(b, Dock.Right); row.Children.Add(b); } row.Children.Add(title);
        _top = new Border { Child = row, Padding = new Thickness(Apps.AppWindow.WindowControlsInset, 9, 14, 24), VerticalAlignment = VerticalAlignment.Top, Background = new LinearGradientBrush { StartPoint = new(0, 0, RelativeUnit.Relative), EndPoint = new(0, 1, RelativeUnit.Relative), GradientStops = { new(Color.FromArgb(0xC0, 0, 0, 0), 0), new(Color.FromArgb(0, 0, 0, 0), 1) } } }; Children.Add(_top); LinkedLook(); SizeChanged += (_, _) => Layout();
    }
    readonly TextBlock _knobIcon;
    public Control TopRow => _top.Child!; public void Inset(double left) => _top.Padding = new Thickness(left, 9, 14, 24);
    static GlassButton Btn(string glyph, string name, Action act) { var b = new GlassButton(glyph, null, circle: true, glyphSize: 14) { Width = 36, Height = 36 }; AutomationProperties.SetName(b, name); b.ToolTip = name; b.Click += act; return b; }

    /// <summary>Opens with two photos; <paramref name="items"/> is what the arrow keys step through on the second side.</summary>
    public void Open(PhotoItem first, PhotoItem second, IReadOnlyList<PhotoItem> items, bool linked)
    {
        _items = items.Where(p => !p.IsVideo && !p.InCloud).ToList(); _linked = linked; LinkedLook(); _ratio = 0.5; _stacked = null; IsOpen = true; IsVisible = true; Opened?.Invoke(); foreach (var p in new[] { _a, _b }) { p.S = 1; p.Cx = p.Cy = 0.5; } Anim.Set(this, OpacityProperty, 0); Anim.Fade(this, 1, 180); Layout(); Show(_a, first); Show(_b, second); Focus();
    }
    public void Close()
    {
        if (!IsOpen) return; IsOpen = false; _a.Loading?.Cancel(); _b.Loading?.Cancel(); Anim.Fade(this, 0, 160, () => { if (IsOpen) return; IsVisible = false; foreach (var p in new[] { _a, _b }) { p.Set(null, null); p.Item = null; } }); Closed?.Invoke();
    }

    // ───────── layout: side by side, or stacked in a tall window ─────────

    void Layout()
    {
        if (Bounds.Width < 1) return; bool stacked = Bounds.Height > Bounds.Width * 1.05; if (stacked == _stacked) return; _stacked = stacked;   // only when the window turns between wide and tall
        _split.Children.Clear(); _split.RowDefinitions.Clear(); _split.ColumnDefinitions.Clear(); double r = Math.Clamp(_ratio, 0.15, 0.85); GridLength first = new(r, GridUnitType.Star), second = new(1 - r, GridUnitType.Star), thin = new(2);
        if (stacked) { foreach (var h in new[] { first, thin, second }) _split.RowDefinitions.Add(new RowDefinition(h)); SetRow(_b.Host, 2); SetColumn(_b.Host, 0); SetRow(_divider, 1); SetColumn(_divider, 0); _divider.Margin = new Thickness(0, -17); _line.Height = 2; _line.Width = double.NaN; _line.HorizontalAlignment = HorizontalAlignment.Stretch; _line.VerticalAlignment = VerticalAlignment.Center; _divider.Cursor = Cursors.SizeNS; _knobIcon.Text = "sf:arrow.up.and.down"; }
        else { foreach (var w in new[] { first, thin, second }) _split.ColumnDefinitions.Add(new ColumnDefinition(w)); SetColumn(_b.Host, 2); SetRow(_b.Host, 0); SetColumn(_divider, 1); SetRow(_divider, 0); _divider.Margin = new Thickness(-17, 0); _line.Width = 2; _line.Height = double.NaN; _line.VerticalAlignment = VerticalAlignment.Stretch; _line.HorizontalAlignment = HorizontalAlignment.Center; _divider.Cursor = Cursors.SizeWE; _knobIcon.Text = "sf:arrow.left.and.right"; }
        SetRow(_a.Host, 0); SetColumn(_a.Host, 0); _split.Children.Add(_a.Host); _split.Children.Add(_b.Host);
        foreach (var p in new[] { _a, _b }) { SetRow(p.Label, GetRow(p.Host)); SetColumn(p.Label, GetColumn(p.Host)); _split.Children.Add(p.Label); } _split.Children.Add(_divider);   // the names float at the bottom of each side
    }
    void DragDivider(Point at)
    {
        double total = Stacked ? _split.Bounds.Height : _split.Bounds.Width; if (total < 10) return; _ratio = Math.Clamp((Stacked ? at.Y : at.X) / total, 0.15, 0.85); GridLength first = new(_ratio, GridUnitType.Star), second = new(1 - _ratio, GridUnitType.Star);
        if (Stacked) { _split.RowDefinitions[0].Height = first; _split.RowDefinitions[2].Height = second; } else { _split.ColumnDefinitions[0].Width = first; _split.ColumnDefinitions[2].Width = second; }
    }

    // ───────── pictures ─────────

    void Show(Pane p, PhotoItem item)
    {
        p.Loading?.Cancel(); var cts = p.Loading = new CancellationTokenSource(); p.Item = item; p.Full = false; p.Name.Text = item.Name; if (!_linked) { p.S = 1; p.Cx = p.Cy = 0.5; } var quick = Thumbs.Take(item); p.Set(quick?.Picture, quick); if (quick?.Picture is { } q) { p.Natural = q.Size; Fit(p); Place(p); }
        int px = (int)(Math.Max(Math.Max(Bounds.Width, Bounds.Height), 800) * (TopLevel.GetTopLevel(this)?.RenderScaling ?? 2)); Load(p, item, px, cts);
    }
    static void Load(Pane p, PhotoItem item, int px, CancellationTokenSource cts) => Task.Run(() =>
    {
        if (PhotoEditIo.LoadRecipe(item.Path) is { IsIdentity: false } r) return Imaging.Load(item.Path, px) is { } e ? PhotoEditIo.Apply(e, r).ToBitmap() : null; return Imaging.Show(item.Path, px);
    }, cts.Token).ContinueWith(t =>
    {
        if (t.Status != TaskStatus.RanToCompletion || t.Result is not { } img) { if (!cts.IsCancellationRequested && p.Quick is null) p.Name.Text = item.Name + " (couldn't be opened)"; return; } if (cts.IsCancellationRequested || p.Item?.Path != item.Path) { img.Dispose(); return; } p.Set(img, null); p.Natural = img.Size; Fit(p); Place(p);
    }, TaskScheduler.FromCurrentSynchronizationContext());
    /// <summary>Zoomed in past the size it was decoded at: load the picture at full size (up to 10,000 pixels wide).</summary>
    static void FullIfZoomed(Pane p) { if (p.S < 1.6 || p.Full || p.Item is not { } item || p.Loading is not { } cts) return; p.Full = true; Load(p, item, 10_000, cts); }

    static void Fit(Pane p)
    {
        double W = p.Host.Bounds.Width, H = p.Host.Bounds.Height; if (W < 1 || H < 1 || p.Natural.Width < 1) return; double k = Math.Min(W / p.Natural.Width, H / p.Natural.Height); p.FitW = p.Natural.Width * k; p.FitH = p.Natural.Height * k; p.Img.Width = p.FitW; p.Img.Height = p.FitH; Canvas.SetLeft(p.Img, 0); Canvas.SetTop(p.Img, 0);
    }
    /// <summary>Puts the picture where its zoom says, kept from sliding off the pane.</summary>
    static void Place(Pane p)
    {
        double W = p.Host.Bounds.Width, H = p.Host.Bounds.Height; if (W < 1 || H < 1 || p.FitW < 1) return; double sw = p.FitW * p.S, sh = p.FitH * p.S, tx = W / 2 - p.Cx * sw, ty = H / 2 - p.Cy * sh; tx = sw <= W ? (W - sw) / 2 : Math.Clamp(tx, W - sw, 0); ty = sh <= H ? (H - sh) / 2 : Math.Clamp(ty, H - sh, 0);
        p.Zoom.Matrix = new Matrix(p.S, 0, 0, p.S, tx, ty); (p.Tx, p.Ty) = (tx, ty); p.Cx = (W / 2 - tx) / sw; p.Cy = (H / 2 - ty) / sh;   // what's really in the middle now
    }
    /// <summary>The other side follows when the zoom is linked.</summary>
    void Follow(Pane from) { if (!_linked) return; var o = from == _a ? _b : _a; o.S = from.S; o.Cx = from.Cx; o.Cy = from.Cy; Place(o); FullIfZoomed(o); }
    void ZoomAt(Pane p, double factor, Point at)
    {
        if (p.FitW < 1 || !double.IsFinite(factor)) return; double ux = (at.X - p.Tx) / (p.FitW * p.S), uy = (at.Y - p.Ty) / (p.FitH * p.S), s = Math.Clamp(p.S * factor, 1, 12), tx = at.X - ux * p.FitW * s, ty = at.Y - uy * p.FitH * s; p.S = s; p.Cx = (p.Host.Bounds.Width / 2 - tx) / (p.FitW * s); p.Cy = (p.Host.Bounds.Height / 2 - ty) / (p.FitH * s); Place(p); FullIfZoomed(p); Follow(p);
    }
    void Pan(Pane p, Vector by) { if (p.S <= 1.0001 || p.FitW < 1) return; p.Cx -= by.X / (p.FitW * p.S); p.Cy -= by.Y / (p.FitH * p.S); Place(p); Follow(p); }
    void DoubleClick(Pane p, Point at) { if (p.S > 1.05) { p.S = 1; p.Cx = p.Cy = 0.5; Place(p); Follow(p); } else ZoomAt(p, 2.5, at); }

    // ───────── buttons and keys ─────────

    void ToggleLinked() { _linked = !_linked; LinkedLook(); if (_linked) Follow(_a); LinkedChanged?.Invoke(_linked); }
    void LinkedLook() { _sync.SetAccent(_linked); _sync.GlyphText = _linked ? "\uE71B" : "sf:rectangle.split.2x1"; AutomationProperties.SetName(_sync, _linked ? "Linked zoom on: both photos zoom together (L)" : "Linked zoom off: each photo zooms on its own (L)"); _sync.ToolTip = AutomationProperties.GetName(_sync); }
    void Swap() { if (_a.Item is not { } a || _b.Item is not { } b) return; (_a.S, _b.S) = (_b.S, _a.S); (_a.Cx, _b.Cx) = (_b.Cx, _a.Cx); (_a.Cy, _b.Cy) = (_b.Cy, _a.Cy); Show(_a, b); Show(_b, a); }
    /// <summary>The second photo steps to the next or previous one in the library (or album).</summary>
    void Step(int delta)
    {
        if (_b.Item is not { } cur || _items.Count == 0) return; int i = -1; for (int k = 0; k < _items.Count; k++) if (_items[k].Path == cur.Path) { i = k; break; } int next = i < 0 ? 0 : i + delta; if (next < 0 || next >= _items.Count) return; if (_a.Item is { } a && _items[next].Path == a.Path) next += delta; if (next < 0 || next >= _items.Count) return; Show(_b, _items[next]);   // skips the one already on the other side
    }
    public void OnKey(KeyEventArgs e)
    {
        if (!IsOpen || e.Source is GlassButton && e.Key is Key.Space or Key.Enter) return; Point mid = new(_a.Host.Bounds.Width / 2, _a.Host.Bounds.Height / 2);
        switch (e.Key)
        {
            case Key.Right or Key.Down or Key.PageDown: Step(1); break; case Key.Left or Key.Up or Key.PageUp: Step(-1); break; case Key.Escape or Key.Back: Close(); break; case Key.L: ToggleLinked(); break; case Key.X: Swap(); break;
            case Key.OemPlus or Key.Add: ZoomAt(_a, 1.25, mid); break; case Key.OemMinus or Key.Subtract: ZoomAt(_a, 0.8, mid); break; case Key.D0 or Key.NumPad0: foreach (var p in new[] { _a, _b }) { p.S = 1; p.Cx = p.Cy = 0.5; Place(p); } break; default: return;
        }
        e.Handled = true;
    }
}
