using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;

namespace Arctolite.UI;

/// <summary>A border that can paint more than itself (Avalonia's own Border doesn't allow it).</summary>
public class PaintedBorder : Decorator
{
    public static readonly StyledProperty<IBrush?> BackgroundProperty = Border.BackgroundProperty.AddOwner<PaintedBorder>(), BorderBrushProperty = Border.BorderBrushProperty.AddOwner<PaintedBorder>();
    public static readonly StyledProperty<Thickness> BorderThicknessProperty = Border.BorderThicknessProperty.AddOwner<PaintedBorder>();
    public static readonly StyledProperty<CornerRadius> CornerRadiusProperty = Border.CornerRadiusProperty.AddOwner<PaintedBorder>();
    static PaintedBorder() { AffectsRender<PaintedBorder>(BackgroundProperty, BorderBrushProperty, BorderThicknessProperty, CornerRadiusProperty); }
    public IBrush? Background { get => GetValue(BackgroundProperty); set => SetValue(BackgroundProperty, value); }
    public IBrush? BorderBrush { get => GetValue(BorderBrushProperty); set => SetValue(BorderBrushProperty, value); }
    public Thickness BorderThickness { get => GetValue(BorderThicknessProperty); set => SetValue(BorderThicknessProperty, value); }
    public CornerRadius CornerRadius { get => GetValue(CornerRadiusProperty); set => SetValue(CornerRadiusProperty, value); }
    protected double Radius => Math.Min(CornerRadius.TopLeft, Math.Min(Bounds.Width, Bounds.Height) / 2);
    public override void Render(DrawingContext dc)
    {
        var r = new Rect(Bounds.Size); double t = BorderThickness.Left; dc.DrawRectangle(Background ?? Brushes.Transparent, null, new RoundedRect(r, CornerRadius.TopLeft >= 100 ? new CornerRadius(Radius) : CornerRadius));
        if (t > 0 && BorderBrush is { } b) dc.DrawRectangle(null, new Pen(b, t), r.Deflate(t / 2), Radius, Radius);
    }
}

/// <summary>Arctolite's button: a glyph, text or any content; mouse, trackpad and keyboard; accent buttons glow.</summary>
public class GlassButton : PaintedBorder
{
    readonly ScaleTransform _scale = new(1, 1);
    readonly StackPanel _content = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock? _glyph, _label; bool _pressed, _down, _accent, _custom; IBrush _rest;
    public bool IsAccent => _accent;
    public bool AccentGlowAllowed { get; set; } = true;
    public event Action? Click;

    public GlassButton(string? glyph, string? text = null, bool accent = false, bool danger = false, double glyphSize = 16, bool circle = false)
    {
        Focusable = true; Cursor = Cursors.Hand; MinHeight = Skin.MinTarget; MinWidth = Skin.MinTarget; CornerRadius = new CornerRadius(circle ? 100 : 11); _accent = accent;
        _rest = accent ? Skin.AccentBrush : danger ? new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0x5A, 0x5F)) : Skin.GlassFill; Background = _rest; BorderBrush = Brushes.Transparent; BorderThickness = new Thickness(0);
        Padding = text is null ? new Thickness(0) : new Thickness(14, 0, 15, 0); RenderTransformOrigin = RelativePoint.Center; RenderTransform = _scale;
        IBrush fg = accent ? Skin.OnAccent : danger ? Skin.Danger : Skin.Text;
        if (glyph is not null) { _glyph = Ui.Icon(glyph, glyphSize, fg); _content.Children.Add(_glyph); }
        if (text is not null) { _label = Ui.Text(text, 14, fg, FontWeight.SemiBold); if (glyph is not null) _label.Margin = new Thickness(8, 0, 0, 0); _content.Children.Add(_label); }
        Child = _content; AutomationProperties.SetName(this, text ?? ""); ClipToBounds = false;
    }
    public string? Text { get => _label?.Text; set { if (_label is not null) { _label.Text = value ?? ""; AutomationProperties.SetName(this, value ?? ""); } } }
    public string? GlyphText { get => _glyph?.Text; set { if (_glyph is not null) _glyph.Text = value ?? ""; } }
    public void SetIcon(Control icon) { if (_glyph is not null) _glyph.IsVisible = false; _content.Children.Insert(0, icon); }
    public void SetForeground(IBrush fg) { if (_glyph is not null) _glyph.Foreground = fg; if (_label is not null) _label.Foreground = fg; }
    /// <summary>The background at rest, kept after presses and hovers.</summary>
    public void SetRest(IBrush b) { _rest = b; Background = b; }
    public void SetAccent(bool on, SolidColorBrush? custom = null)
    {
        if (ReferenceEquals(custom, Skin.AccentBrush)) custom = null; _accent = on; _custom = on && custom is not null; _rest = on ? custom ?? Skin.AccentBrush : Skin.GlassFill; Background = _rest;
        SetForeground(on ? custom is { } c ? Skin.Luma(c.Color) > 0.6 ? Brushes.Black : Brushes.White : Skin.OnAccent : Skin.Text); InvalidateVisual();
    }
    public bool HorizontalContentAlignmentLeft { set { _content.HorizontalAlignment = value ? HorizontalAlignment.Left : HorizontalAlignment.Center; if (value && _glyph is not null) _glyph.Width = 24; } }
    public void Raise() { if (IsEffectivelyEnabled) Click?.Invoke(); }

    public override void Render(DrawingContext dc)
    {
        if (_accent && !_custom && AccentGlowAllowed) AccentGlow.Draw(dc, new Rect(Bounds.Size), Radius); base.Render(dc);
        if (_accent && Skin.AccentNeedsOutline) dc.DrawRectangle(null, new Pen(Skin.AccentOutline, 1), new Rect(Bounds.Size).Deflate(0.5), Radius, Radius);
        if (_ring) dc.DrawRectangle(null, new Pen(Skin.Focus, 2), new Rect(Bounds.Size).Deflate(1), Radius, Radius);
    }
    bool _ring;
    void SetPressed(bool on) { if (_pressed == on) return; _pressed = on; Background = on ? _accent ? _rest : Skin.Pressed : _rest; Anim.Scale(_scale, on ? 0.95 : 1, on ? 80 : 260, on ? Anim.EaseOut : Anim.Spring); }
    protected override void OnPointerEntered(PointerEventArgs e) { base.OnPointerEntered(e); if (!_accent && IsEffectivelyEnabled) Background = Skin.Hover; else if (_accent) Opacity = 0.88; }
    protected override void OnPointerExited(PointerEventArgs e) { base.OnPointerExited(e); Background = _rest; if (IsEnabled) Opacity = 1; }
    protected override void OnPointerPressed(PointerPressedEventArgs e) { base.OnPointerPressed(e); if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return; e.Handled = true; _down = true; SetPressed(true); }
    protected override void OnPointerMoved(PointerEventArgs e) { base.OnPointerMoved(e); if (_down) SetPressed(new Rect(Bounds.Size).Contains(e.GetPosition(this))); }
    protected override void OnPointerReleased(PointerReleasedEventArgs e) { base.OnPointerReleased(e); if (!_down) return; _down = false; e.Handled = true; bool inside = _pressed; SetPressed(false); if (inside) Raise(); }
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) { base.OnPointerCaptureLost(e); _down = false; SetPressed(false); }
    protected override void OnKeyDown(KeyEventArgs e) { if (e.Key is Key.Enter or Key.Space) { e.Handled = true; Raise(); } base.OnKeyDown(e); }
    protected override void OnGotFocus(FocusChangedEventArgs e) { base.OnGotFocus(e); _ring = e.NavigationMethod is NavigationMethod.Tab or NavigationMethod.Directional; InvalidateVisual(); }
    protected override void OnLostFocus(FocusChangedEventArgs e) { base.OnLostFocus(e); _ring = false; InvalidateVisual(); }
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs e) { base.OnPropertyChanged(e); if (e.Property == IsEnabledProperty) Opacity = IsEnabled ? 1 : 0.4; }
    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);
    sealed class Peer(GlassButton o) : ControlAutomationPeer(o), IInvokeProvider
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Button;
        protected override bool IsControlElementCore() => true;
        public void Invoke() => ((GlassButton)Owner).Raise();
    }
}

/// <summary>A checkbox row with a label and a line of detail.</summary>
public sealed class GlassCheckBox : Border
{
    readonly Border _box; readonly TextBlock _tick; bool _on; public event Action<bool>? Changed;
    public GlassCheckBox(string text, string? detail, bool on)
    {
        _on = on; Cursor = Cursors.Hand; Focusable = true; Background = Brushes.Transparent; MinHeight = Skin.MinTarget; Padding = new Thickness(4, 6); CornerRadius = new CornerRadius(10);
        _box = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(2), Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center }; _tick = Ui.Icon(Glyph.Check, 12, Skin.OnAccent); _box.Child = _tick;
        var row = new DockPanel(); DockPanel.SetDock(_box, Dock.Left); row.Children.Add(_box); var s = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; s.Children.Add(Ui.Text(text, 14, wrap: true)); if (detail is not null) s.Children.Add(Ui.Text(detail, 12, Skin.SubText, wrap: true)); row.Children.Add(s); Child = row;
        AutomationProperties.SetName(this, text); this.OnClick(() => IsChecked = !IsChecked); KeyDown += (_, e) => { if (e.Key is Key.Space or Key.Enter) { e.Handled = true; IsChecked = !IsChecked; } }; PointerEntered += (_, _) => Background = Skin.Hover; PointerExited += (_, _) => Background = Brushes.Transparent; Paint();
    }
    public bool IsChecked { get => _on; set { if (_on == value) return; _on = value; Paint(); Changed?.Invoke(value); } }
    void Paint() { _box.Background = _on ? Skin.AccentBrush : Brushes.Transparent; _box.BorderBrush = _on ? Skin.AccentInk : Skin.SubText; _tick.IsVisible = _on; AutomationProperties.SetItemStatus(this, _on ? "Checked" : "Not checked"); }
}

/// <summary>An on/off switch; on, it glows.</summary>
public sealed class ToggleSwitch : PaintedBorder, Avalonia.Rendering.ICustomHitTest
{
    /// <summary>A finger needs a little more room than the switch shows.</summary>
    public bool HitTest(Point p) => new Rect(Bounds.Size).Inflate(new Thickness(4, 5)).Contains(p);
    readonly TranslateTransform _x = new(); bool _on; public event Action<bool>? Toggled;
    public ToggleSwitch(bool on)
    {
        Width = 44; Height = 26; Margin = new Thickness(0, 5); CornerRadius = new CornerRadius(13); Focusable = true; Cursor = Cursors.Hand; ClipToBounds = false; VerticalAlignment = VerticalAlignment.Center;
        Child = new Border { Width = 20, Height = 20, CornerRadius = new CornerRadius(10), Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(3, 0, 0, 0), RenderTransform = _x, BoxShadow = Ui.Shadow(5, 1, 0x50) }; _on = on; Paint(false);
        this.OnClick(Flip); KeyDown += (_, e) => { if (e.Key is Key.Space or Key.Enter) { e.Handled = true; Flip(); } };
    }
    public bool IsOn { get => _on; set { if (_on == value) return; _on = value; Paint(true); } }
    void Flip() { IsOn = !_on; Toggled?.Invoke(_on); }
    void Paint(bool move) { Background = _on ? Skin.AccentBrush : Skin.Track; if (move) Anim.To(_x, TranslateTransform.XProperty, _on ? 18 : 0, 200, Anim.Spring); else _x.X = _on ? 18 : 0; AutomationProperties.SetItemStatus(this, _on ? "On" : "Off"); InvalidateVisual(); }
    public override void Render(DrawingContext dc) { if (_on) AccentGlow.Draw(dc, new Rect(Bounds.Size), 13); base.Render(dc); if (_on && Skin.AccentNeedsOutline || IsFocused) dc.DrawRectangle(null, new Pen(IsFocused ? Skin.SubText : Skin.AccentOutline, 1), new Rect(Bounds.Size).Deflate(0.5), 13, 13); }
    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);
    sealed class Peer(ToggleSwitch o) : ControlAutomationPeer(o), IToggleProvider { protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.CheckBox; public ToggleState ToggleState => ((ToggleSwitch)Owner)._on ? ToggleState.On : ToggleState.Off; public void Toggle() => ((ToggleSwitch)Owner).Flip(); }
}

/// <summary>A slider: drag anywhere on it, arrow keys, scroll. ValueChanged while it moves, Committed when let go.</summary>
public sealed class GlassSlider : Control
{
    readonly double _min, _max, _step; double _v; bool _drag; IBrush? _fill, _track; IBrush _thumb = Brushes.White;
    public event Action<double>? ValueChanged; public event Action<double>? Committed;
    public bool GlowWithCustomFill { get; set; }
    public GlassSlider(double min, double max, double value, double step) { _min = min; _max = max; _step = step; _v = Math.Clamp(value, min, max); Height = 32; MinWidth = 120; Focusable = true; Cursor = Cursors.Hand; ClipToBounds = false; }
    public void SetFill(IBrush b) { _fill = b; InvalidateVisual(); }
    public void SetThumb(IBrush b) { _thumb = b; InvalidateVisual(); }
    /// <summary>The part not reached yet, for sliders on their own background (null: the look's).</summary>
    public void SetTrack(IBrush b) { _track = b; InvalidateVisual(); }
    public bool IsDragging => _drag;
    public double Value { get => _v; set { value = Math.Clamp(value, _min, _max); if (value == _v || double.IsNaN(value)) return; _v = value; InvalidateVisual(); } }
    double Snap(double v) => Math.Clamp(_step > 0 ? _min + Math.Round((v - _min) / _step) * _step : v, _min, _max);
    void From(PointerEventArgs e) { double w = Bounds.Width - 20; if (w <= 0) return; var v = Snap(_min + (_max - _min) * Math.Clamp((e.GetPosition(this).X - 10) / w, 0, 1)); if (v == _v) return; Value = v; ValueChanged?.Invoke(_v); }
    protected override void OnPointerPressed(PointerPressedEventArgs e) { base.OnPointerPressed(e); if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return; e.Handled = true; _drag = true; e.Pointer.Capture(this); From(e); }
    protected override void OnPointerMoved(PointerEventArgs e) { base.OnPointerMoved(e); if (_drag) From(e); }
    protected override void OnPointerReleased(PointerReleasedEventArgs e) { base.OnPointerReleased(e); if (!_drag) return; _drag = false; e.Handled = true; Committed?.Invoke(_v); }
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) { base.OnPointerCaptureLost(e); if (_drag) { _drag = false; Committed?.Invoke(_v); } }
    protected override void OnKeyDown(KeyEventArgs e) { double s = _step > 0 ? _step : (_max - _min) / 50; double d = e.Key is Key.Right or Key.Up ? s : e.Key is Key.Left or Key.Down ? -s : 0; if (d != 0) { e.Handled = true; Value = Snap(_v + d); ValueChanged?.Invoke(_v); Committed?.Invoke(_v); } base.OnKeyDown(e); }
    public override void Render(DrawingContext dc)
    {
        double h = Bounds.Height, w = Math.Max(1, Bounds.Width - 20), y = h / 2, x = 10 + w * (_max > _min ? (_v - _min) / (_max - _min) : 0); dc.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size)); dc.DrawRectangle(_track ?? Skin.Track, null, new Rect(10, y - 2.5, w, 5), 2.5, 2.5);
        var f = new Rect(10, y - 2.5, Math.Max(5, x - 10), 5); if (_fill is null || GlowWithCustomFill) AccentGlow.Draw(dc, f, 2.5); dc.DrawRectangle(_fill ?? Skin.AccentBrush, null, f, 2.5, 2.5); dc.DrawEllipse(_thumb, new Pen(Skin.GlassStroke, 1), new Point(x, y), IsFocused ? 10 : 9, IsFocused ? 10 : 9);
    }
    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);
    sealed class Peer(GlassSlider o) : ControlAutomationPeer(o), IRangeValueProvider
    {
        GlassSlider S => (GlassSlider)Owner; protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider;
        public bool IsReadOnly => false; public double Minimum => S._min; public double Maximum => S._max; public double Value => S._v; public double LargeChange => (S._max - S._min) / 10; public double SmallChange => S._step; public void SetValue(double v) { S.Value = v; S.ValueChanged?.Invoke(S._v); S.Committed?.Invoke(S._v); }
    }
}

public sealed class ChoiceChips : WrapPanel
{
    readonly List<GlassButton> _b = new(); int _sel; public event Action<int>? SelectionChanged; public int Selected => _sel;
    public ChoiceChips(IReadOnlyList<string> options, int selected) { for (int i = 0; i < options.Count; i++) { int n = i; var b = new GlassButton(null, options[i]) { Margin = new Thickness(0, 4, 8, 4) }; b.Click += () => Select(n, true); _b.Add(b); Children.Add(b); } ClipToBounds = false; Select(selected, false); }
    public void Select(int index, bool raise) { _sel = index; for (int i = 0; i < _b.Count; i++) { _b[i].SetAccent(i == index); AutomationProperties.SetItemStatus(_b[i], i == index ? "Selected" : ""); } if (raise) SelectionChanged?.Invoke(index); }
}

/// <summary>Swatches and a hex box.</summary>
public sealed class ColorPicker : StackPanel
{
    static readonly string[] Swatches = { "#FF3B30", "#FF9500", "#FFCC00", "#34C759", "#00C7BE", "#30B0C7", "#32ADE6", "#007AFF", "#5856D6", "#AF52DE", "#FF2D55", "#A2845E", "#15CEEB", "#7B4DFF", "#E04FC8", "#FFFFFF", "#D1D1D6", "#8E8E93", "#48484A", "#1C1C1E", "#000000" };
    public event Action<string>? ColorChanged;
    public ColorPicker(string current)
    {
        var show = new Border { Width = 36, Height = 36, CornerRadius = new CornerRadius(10), Background = new SolidColorBrush(Skin.Parse(current, Colors.Black)), BorderBrush = Skin.GlassStroke, BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 10, 0) }; var hex = new GlassTextBox("#RRGGBB", current) { Width = 140 };
        void Set(string c, bool typed) { if (!Color.TryParse(c, out var v)) return; show.Background = new SolidColorBrush(v); if (!typed) hex.Text = c; ColorChanged?.Invoke($"#{v.R:X2}{v.G:X2}{v.B:X2}"); }
        hex.Box.TextChanged += (_, _) => { if (hex.Box.IsFocused && hex.Text.Length is 7 or 9) Set(hex.Text, true); }; var top = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) }; top.Children.Add(show); top.Children.Add(hex); Children.Add(top);
        var w = new WrapPanel(); foreach (var c in Swatches) { var d = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(14), Background = new SolidColorBrush(Color.Parse(c)), BorderBrush = Skin.GlassStroke, BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 8, 8), Cursor = Cursors.Hand }; AutomationProperties.SetName(d, "Colour " + c); d.OnClick(() => Set(c, false)); w.Children.Add(d); } Children.Add(w);
    }
}

public sealed class GlassTextBox : Grid
{
    public TextBox Box { get; }
    public GlassTextBox(string placeholder, string text = "", double fontSize = 14)
    {
        Box = new TextBox { Text = text, PlaceholderText = placeholder, FontFamily = Skin.UiFont, FontSize = Skin.Fs(fontSize), VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(11, 7), CornerRadius = new CornerRadius(10), MinHeight = Skin.MinTarget, Foreground = Skin.Text, CaretBrush = Skin.Text }; AutomationProperties.SetName(Box, placeholder); Children.Add(Box);
    }
    public string Text { get => Box.Text ?? ""; set => Box.Text = value; }
}
