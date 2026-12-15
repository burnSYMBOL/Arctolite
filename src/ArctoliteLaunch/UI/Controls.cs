using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using ScrollBar = System.Windows.Controls.Primitives.ScrollBar;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace Arctolite.UI;

public static class Ui
{
    public static TextBlock Icon(string glyph, double size = 18, Brush? fg = null) => new()
    {
        Text = glyph,
        FontFamily = Theme.IconFont,
        FontSize = size,
        Foreground = fg ?? Theme.Text,
        VerticalAlignment = VerticalAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Center,
        TextAlignment = TextAlignment.Center,
    };

    public static TextBlock Text(string text, double size = 15, Brush? fg = null, FontWeight? weight = null, bool wrap = false) => new()
    {
        Text = text,
        FontFamily = Theme.UiFont,
        FontSize = Theme.Fs(size),
        Foreground = fg ?? Theme.Text,
        FontWeight = weight ?? FontWeights.Normal,
        TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
        TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis,
        VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>A liquid glass panel (blurred wallpaper, tint, sheen, specular rim) with a soft shadow.</summary>
    public static GlassPanel Glass(double radius = 24, bool strong = true, bool shadow = true) => new()
    {
        Background = strong ? Theme.GlassStrong : Theme.GlassFill,
        BorderBrush = Theme.GlassStroke,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(radius),
        Effect = shadow && !Anim.LowPower ? new DropShadowEffect { BlurRadius = 40, ShadowDepth = 10, Direction = 270, Opacity = Theme.IsDark ? 0.45 : 0.18, Color = Colors.Black, RenderingBias = RenderingBias.Performance } : null,
    };

    /// <summary>
    /// Arctolite Center's icon: three control sliders with knobs at different positions (vector, crisp at any size).
    /// </summary>
    public static FrameworkElement SlidersIcon(double size = 18, Brush? fg = null)
    {
        var brush = fg ?? Theme.Text;
        var c = new Canvas { Width = 24, Height = 24 };
        void Slider(double y, double knobX)
        {
            c.Children.Add(new System.Windows.Shapes.Line { X1 = 3, Y1 = y, X2 = 21, Y2 = y, Stroke = brush, StrokeThickness = 2, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, Opacity = 0.9 });
            var knob = new System.Windows.Shapes.Ellipse { Width = 7, Height = 7, Fill = brush, Stroke = Theme.IsDark ? Brushes.Black : Brushes.White, StrokeThickness = 1.2 };
            Canvas.SetLeft(knob, knobX - 3.5);
            Canvas.SetTop(knob, y - 3.5);
            c.Children.Add(knob);
        }
        Slider(6, 8); Slider(12, 16); Slider(18, 11);
        return new Viewbox { Width = size, Height = size, Child = c, IsHitTestVisible = false };
    }

    public static void Announce(UIElement element, string text)
    {
        AutomationProperties.SetName(element, text);
        if (AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
            UIElementAutomationPeer.CreatePeerForElement(element)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    /// <summary>
    /// The thin light outline around an accent fill that's too dark to see on the background (black on dark or OLED):
    /// <see cref="Theme.AccentOutline"/> in a pen made here (never frozen), inset half a pixel.
    /// </summary>
    public static void AccentOutline(DrawingContext dc, Size size, double radius)
    {
        var rect = new Rect(size);
        rect.Inflate(-0.5, -0.5);
        if (rect.Width <= 0 || rect.Height <= 0) return;
        double r = Math.Max(0, Math.Min(radius - 0.5, Math.Min(rect.Width, rect.Height) / 2));
        dc.DrawRoundedRectangle(null, new Pen(Theme.AccentOutline, 1), rect, r, r);
    }

    /// <summary>
    /// Fills <paramref name="b"/> with the shared accent and gives it the thin light outline a black (dark) accent needs
    /// on a dark app look (transparent otherwise; both brushes live, so it follows accent changes). One call for app
    /// code that draws its own accent shapes: <c>Ui.AccentFill(border, P)</c>.
    /// </summary>
    public static void AccentFill(Border b, Arctolite.UI.Apps.AppPalette p, double thickness = 1)
    {
        b.Background = Theme.AccentBrush;
        b.BorderBrush = p.AccentOutline;
        b.BorderThickness = new Thickness(thickness);
    }

    /// <summary>True when a mouse event actually came from a touch contact (WPF promotes touch to mouse).</summary>
    public static bool FromTouch(MouseEventArgs e) => e.StylusDevice is { } sd && sd.TabletDevice?.Type == TabletDeviceType.Touch;
}

/// <summary>A large, touch-friendly glass button (glyph and/or text). Mouse, touch, pen and keyboard all work.</summary>
public class GlassButton : Border
{
    readonly ScaleTransform _scale = new(1, 1);
    readonly StackPanel _content = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock? _glyph;
    readonly TextBlock? _label;
    bool _pressed;
    Brush _rest;
    bool _accent;
    bool _customAccent; // filled in a colour of its own (Arctolite Player): no accent glow
    bool _glow = true;
    GlowHalo? _halo;
    /// <summary>An accent (filled, coloured) button: it keeps its own text colour.</summary>
    public bool IsAccent => _accent;

    /// <summary>
    /// The accent glow around this button while it's an accent button (on unless turned off here, for buttons that
    /// already glow their own way or sit where a halo would be clipped).
    /// </summary>
    public bool AccentGlowAllowed
    {
        get => _glow;
        set { if (_glow == value) return; _glow = value; InvalidateVisual(); }
    }

    bool GlowActive => _glow && _accent && !_customAccent;

    void EnsureHalo()
    {
        if (_halo is null && GlowActive) _halo = AccentGlow.Create(this, () => GlowActive);
    }

    public event Action? Click;

    public GlassButton(string? glyph, string? text = null, bool accent = false, bool danger = false, double glyphSize = 18, bool circle = false)
    {
        Focusable = true;
        FocusVisualStyle = null;
        Cursor = Cursors.Hand;
        MinHeight = Theme.MinTarget;
        MinWidth = Theme.MinTarget;
        CornerRadius = new CornerRadius(circle ? Theme.MinTarget / 2 : 14);
        _accent = accent;
        _rest = accent ? Theme.AccentBrush : danger ? new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0x5A, 0x5F)) : Theme.GlassFill;
        Background = _rest;
        BorderBrush = RimBrush;
        AllButtons.Add(new WeakReference<GlassButton>(this));
        BorderThickness = new Thickness(accent ? 0 : 1);
        Padding = text is null ? new Thickness(0) : new Thickness(16, 0, 18, 0);
        RenderTransformOrigin = new Point(0.5, 0.5);
        RenderTransform = _scale;
        var fg = accent ? Theme.OnAccent : danger ? Theme.Danger : Theme.Text;
        if (glyph is not null)
        {
            _glyph = Ui.Icon(glyph, glyphSize, fg);
            _content.Children.Add(_glyph);
        }
        if (text is not null)
        {
            _label = Ui.Text(text, 15, fg, FontWeights.SemiBold);
            if (glyph is not null) _label.Margin = new Thickness(10, 0, 0, 0);
            _content.Children.Add(_label);
        }
        Child = _content;
        AutomationProperties.SetName(this, text ?? glyph ?? "Button");
        EnsureHalo();
    }

    public string? Text
    {
        get => _label?.Text;
        set { if (_label is not null) { _label.Text = value ?? ""; AutomationProperties.SetName(this, value ?? ""); } }
    }

    /// <summary>Puts a vector icon in front of the label (for icons that aren't in the icon font).</summary>
    public void SetIcon(UIElement icon)
    {
        if (_glyph is not null) _glyph.Visibility = Visibility.Collapsed;
        _content.Children.Insert(0, icon);
    }

    public string? GlyphText
    {
        get => _glyph?.Text;
        set { if (_glyph is not null) _glyph.Text = value ?? ""; }
    }

    /// <summary>The icon and text colour (for bars with a look of their own, like Arctolite Browser's light bar).</summary>
    public void SetForeground(Brush fg)
    {
        if (_glyph is not null) _glyph.Foreground = fg;
        if (_label is not null) _label.Foreground = fg;
    }

    /// <summary>The resting background (kept after presses and hovers), e.g. transparent buttons on a bar.</summary>
    public void SetRest(Brush b) { _rest = b; Background = b; }

    public void SetAccent(bool on) => SetAccent(on, null);

    /// <summary>Accent look in a colour of your own (Arctolite Player's button colour).</summary>
    public void SetAccent(bool on, SolidColorBrush? custom)
    {
        _accent = on;
        if (ReferenceEquals(custom, Theme.AccentBrush)) custom = null; // the shared accent: its text is the live OnAccent
        _customAccent = on && custom is not null;
        EnsureHalo();
        InvalidateVisual();
        if (_halo is not null && on) AccentFx.Refresh(); // a newly selected chip may get a turning glow
        _rest = on ? (Brush?)custom ?? Theme.AccentBrush : Theme.GlassFill;
        Background = _rest;
        var fg = on ? (custom is { } cb ? (Theme.Luma(cb.Color) > 0.6 ? Brushes.Black : Brushes.White) : Theme.OnAccent) : Theme.Text;
        if (_glyph is not null) _glyph.Foreground = fg;
        if (_label is not null) _label.Foreground = fg;
    }

    /// <summary>Left-align the glyph and text (list rows).</summary>
    public bool HorizontalContentAlignmentLeft
    {
        set
        {
            _content.HorizontalAlignment = value ? HorizontalAlignment.Left : HorizontalAlignment.Center;
            if (value && _content.Children.Count > 0 && _content.Children[0] is TextBlock g && _glyph == g) g.Width = 24;
        }
    }

    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        if (!Ui.FromTouch(e) && IsEnabled && !_accent) Background = Theme.Hover;
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        Background = _rest;
        if (!IsMouseCaptured) SetPressed(false);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (!IsEnabled) return;
        e.Handled = true;
        CaptureMouse();
        SetPressed(true);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (!IsMouseCaptured) return;
        var p = e.GetPosition(this);
        SetPressed(p.X >= 0 && p.Y >= 0 && p.X <= ActualWidth && p.Y <= ActualHeight);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!IsMouseCaptured) return;
        e.Handled = true;
        bool inside = _pressed;
        ReleaseMouseCapture();
        SetPressed(false);
        if (inside) Raise();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e) { base.OnLostMouseCapture(e); SetPressed(false); }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key is Key.Enter or Key.Space) { e.Handled = true; Raise(); }
        base.OnKeyDown(e);
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        BorderBrush = Theme.Focus;
        BorderThickness = new Thickness(Theme.ThickFocus ? 3 : 2);
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        BorderBrush = RimBrush;
        // Top bar buttons on fading glass keep no rim.
        BorderThickness = new Thickness(_accent || ReferenceEquals(_rest, Theme.HomeSurface) && Theme.GlassAmount < 0.5 ? 0 : 1);
    }

    static readonly List<WeakReference<GlassButton>> AllButtons = new();

    static GlassButton()
    {
        // Follow the Liquid glass setting and theme changes without rebuilding every button.
        Theme.Changed += () =>
        {
            AllButtons.RemoveAll(w => !w.TryGetTarget(out _));
            foreach (var w in AllButtons)
            {
                if (!w.TryGetTarget(out var b)) continue;
                if (!b.IsKeyboardFocused) b.BorderBrush = RimBrush;
                b.InvalidateVisual();
            }
        };
    }

    static Brush RimBrush => GlassBackdrop.Enabled && !Theme.HighContrast ? LiquidBrushes.Rim : Theme.GlassStroke;

    /// <summary>Liquid glass sheen over the button's own background (children draw on top).</summary>
    protected override void OnRender(DrawingContext dc)
    {
        // The accent glow first, so it sits behind the button's own background.
        _halo?.Render(dc, RenderSize, CornerRadius.TopLeft);
        base.OnRender(dc);
        if (Theme.HighContrast || ActualWidth < 4 || ActualHeight < 4) return;
        // A dark accent (black by default) is painted exactly as chosen: the sheen and rim below would turn it grey. On a
        // dark or OLED background it gets a thin light outline instead, so it doesn't vanish (AccentContrast).
        if (_accent && !_customAccent && Theme.AccentIsDark && ReferenceEquals(Background, Theme.AccentBrush))
        {
            if (Theme.AccentNeedsOutline) Ui.AccentOutline(dc, RenderSize, CornerRadius.TopLeft);
            return;
        }
        if (!GlassBackdrop.Enabled) return;
        if (Background is null || Background is SolidColorBrush { Color.A: 0 }) return; // invisible buttons get no sheen
        double amount = ReferenceEquals(Background, Theme.HomeSurface) ? Theme.GlassAmount : 1;
        if (amount < 0.01) return;
        var rect = new Rect(RenderSize);
        double r = Math.Min(CornerRadius.TopLeft, Math.Min(rect.Width, rect.Height) / 2);
        dc.PushOpacity(amount);
        dc.PushClip(new RectangleGeometry(rect, r, r));
        dc.DrawRectangle(LiquidBrushes.Sheen, null, new Rect(0, 0, rect.Width, rect.Height * 0.55));
        dc.Pop();
        dc.Pop();
        if (_accent)
        {
            var inner = rect; inner.Inflate(-0.6, -0.6);
            dc.DrawRoundedRectangle(null, new Pen(LiquidBrushes.Rim, 1.2), inner, Math.Max(0, r - 0.6), Math.Max(0, r - 0.6));
        }
    }

    void SetPressed(bool on)
    {
        if (_pressed == on) return;
        _pressed = on;
        Background = on ? Theme.Pressed : _rest;
        // Liquid squish: a touch wider than tall when pressed, then a springy rebound.
        Anim.To(_scale, ScaleTransform.ScaleXProperty, on ? 0.965 : 1, on ? 90 : 320, on ? Anim.EaseOut : Anim.Spring);
        Anim.To(_scale, ScaleTransform.ScaleYProperty, on ? 0.92 : 1, on ? 90 : 360, on ? Anim.EaseOut : Anim.Spring);
    }

    public void Raise()
    {
        if (IsEnabled) Click?.Invoke();
    }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == IsEnabledProperty) Opacity = IsEnabled ? 1 : 0.4;
    }

    /// <summary>The glow drawn outside the button isn't part of it: only the button itself takes clicks and taps.</summary>
    protected override HitTestResult? HitTestCore(PointHitTestParameters p) =>
        _halo is not null && !new Rect(RenderSize).Contains(p.HitPoint) ? null : base.HitTestCore(p);

    protected override AutomationPeer OnCreateAutomationPeer() => new GlassButtonPeer(this);

    sealed class GlassButtonPeer : FrameworkElementAutomationPeer, IInvokeProvider
    {
        public GlassButtonPeer(GlassButton owner) : base(owner) { }
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Button;
        protected override string GetClassNameCore() => "GlassButton";
        protected override bool IsControlElementCore() => true;
        public override object? GetPattern(PatternInterface p) => p == PatternInterface.Invoke ? this : base.GetPattern(p);
        public void Invoke() => ((GlassButton)Owner).Raise();
    }
}

/// <summary>An iOS-style on/off switch.</summary>
/// <summary>A big, touch-friendly checkbox with a label and a line of detail. Tap anywhere on the row.</summary>
public sealed class GlassCheckBox : Border
{
    readonly Border _box;
    readonly TextBlock _tick;
    bool _on;
    public event Action<bool>? Changed;

    public GlassCheckBox(string text, string? detail, bool on)
    {
        _on = on;
        Cursor = Cursors.Hand;
        Focusable = true;
        FocusVisualStyle = null;
        Background = Brushes.Transparent;
        MinHeight = Theme.MinTarget;
        Padding = new Thickness(4, 6, 4, 6);
        CornerRadius = new CornerRadius(12);
        _box = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(2), Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
        _tick = Ui.Icon(Glyph.Check, 15, Brushes.White);
        _box.Child = _tick;
        var row = new DockPanel();
        DockPanel.SetDock(_box, Dock.Left);
        row.Children.Add(_box);
        var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        sp.Children.Add(Ui.Text(text, 15));
        if (detail is not null) sp.Children.Add(Ui.Text(detail, 12, Theme.SubText, wrap: true));
        row.Children.Add(sp);
        Child = row;
        AutomationProperties.SetName(this, text);
        // Only a press that starts and ends on the row counts (a scroll or drag ending here doesn't).
        MouseLeftButtonDown += (_, e) => { e.Handled = true; CaptureMouse(); };
        MouseLeftButtonUp += (_, e) =>
        {
            if (!IsMouseCaptured) return;
            ReleaseMouseCapture();
            e.Handled = true;
            var p = e.GetPosition(this);
            if (p.X >= 0 && p.Y >= 0 && p.X <= ActualWidth && p.Y <= ActualHeight) IsChecked = !IsChecked;
        };
        KeyDown += (_, e) => { if (e.Key is Key.Space or Key.Enter) { e.Handled = true; IsChecked = !IsChecked; } };
        MouseEnter += (_, _) => Background = Theme.Hover;
        MouseLeave += (_, _) => Background = Brushes.Transparent;
        Paint();
    }

    public bool IsChecked
    {
        get => _on;
        set { if (_on == value) return; _on = value; Paint(); Changed?.Invoke(value); }
    }

    void Paint()
    {
        _box.Background = _on ? Theme.AccentBrush : Brushes.Transparent;
        _box.BorderBrush = _on ? Theme.AccentBrush : Theme.SubText;
        _tick.Visibility = _on ? Visibility.Visible : Visibility.Hidden;
        AutomationProperties.SetItemStatus(this, _on ? "Checked" : "Not checked");
    }
}

public sealed class ToggleSwitch : Border
{
    readonly Border _knob;
    readonly TranslateTransform _knobX = new();
    LinearGradientBrush? _onBrush;
    readonly GlowHalo _halo;
    bool _on;

    public event Action<bool>? Toggled;

    public ToggleSwitch(bool on)
    {
        Width = 56; Height = 32;
        Margin = new Thickness(0, (Theme.MinTarget - 32) / 2, 0, (Theme.MinTarget - 32) / 2);
        CornerRadius = new CornerRadius(16);
        Focusable = true;
        FocusVisualStyle = null;
        Cursor = Cursors.Hand;
        _knob = new Border
        {
            Width = 26, Height = 26, CornerRadius = new CornerRadius(13), Background = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(3, 0, 0, 0), RenderTransform = _knobX,
            Effect = new DropShadowEffect { BlurRadius = 6, ShadowDepth = 1, Opacity = 0.3, RenderingBias = RenderingBias.Performance },
        };
        Child = _knob;
        _on = on;
        _halo = AccentGlow.Create(this, () => _on);
        Update(false);
        // The accent outline comes and goes with the accent and the look.
        void Redraw() => InvalidateVisual();
        Loaded += (_, _) => { Theme.Changed -= Redraw; Theme.Changed += Redraw; };
        Unloaded += (_, _) => Theme.Changed -= Redraw;
    }

    protected override void OnRender(DrawingContext dc)
    {
        // The accent glow while it's on, behind the track.
        _halo.Render(dc, RenderSize, CornerRadius.TopLeft);
        base.OnRender(dc);
        // On: a black (dark) accent track on a dark background gets a thin light outline (AccentContrast).
        if (_on && Theme.AccentNeedsOutline) Ui.AccentOutline(dc, RenderSize, CornerRadius.TopLeft);
    }

    /// <summary>Only the switch itself takes clicks and taps, not its glow.</summary>
    protected override HitTestResult? HitTestCore(PointHitTestParameters p) =>
        !new Rect(RenderSize).Contains(p.HitPoint) ? null : base.HitTestCore(p);

    public bool IsOn
    {
        get => _on;
        set { if (_on == value) return; _on = value; Update(true); }
    }

    void Update(bool animate)
    {
        // On: its own gradient on the accent clock (the solid accent, or the accent animation flowing across).
        Background = _on ? _onBrush ??= AccentFx.Linear(this, FxMode.Follow) : Theme.Track;
        if (_on && _halo is not null) AccentFx.Refresh(); // a switch turned on may get a turning glow
        if (animate) Anim.To(_knobX, TranslateTransform.XProperty, _on ? 24 : 0, 220, Anim.Spring);
        else Anim.Set(_knobX, TranslateTransform.XProperty, _on ? 24 : 0);
        AutomationProperties.SetItemStatus(this, _on ? "On" : "Off");
    }

    void Flip()
    {
        IsOn = !_on;
        Toggled?.Invoke(_on);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { e.Handled = true; CaptureMouse(); }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!IsMouseCaptured) return;
        e.Handled = true;
        ReleaseMouseCapture();
        var p = e.GetPosition(this);
        if (p.X >= -8 && p.Y >= -8 && p.X <= ActualWidth + 8 && p.Y <= ActualHeight + 8) Flip();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key is Key.Space or Key.Enter) { e.Handled = true; Flip(); }
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e) { BorderBrush = Theme.Focus; BorderThickness = new Thickness(2); }
    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) { BorderThickness = new Thickness(0); }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    sealed class Peer : FrameworkElementAutomationPeer, IToggleProvider
    {
        public Peer(ToggleSwitch o) : base(o) { }
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.CheckBox;
        public override object? GetPattern(PatternInterface p) => p == PatternInterface.Toggle ? this : base.GetPattern(p);
        public ToggleState ToggleState => ((ToggleSwitch)Owner)._on ? ToggleState.On : ToggleState.Off;
        public void Toggle() => ((ToggleSwitch)Owner).Flip();
    }
}

/// <summary>A touch-friendly slider: big thumb, drag anywhere on the track, arrow keys, live and committed events.</summary>
public sealed class GlassSlider : Grid
{
    /// <summary>The colour of the filled part (Arctolite Player's custom colour: then no accent glow).</summary>
    public void SetFill(Brush b) { _fill.Background = b; _customFill = true; InvalidateVisual(); }
    bool _customFill;
    bool _glowCustom;
    /// <summary>Glow even with a fill set by <see cref="SetFill"/> (Arctolite Player's and Music's seek and volume bars).</summary>
    public bool GlowWithCustomFill
    {
        get => _glowCustom;
        set { if (_glowCustom == value) return; _glowCustom = value; InvalidateVisual(); AccentFx.Refresh(); }
    }
    readonly GlowHalo _halo;
    /// <summary>The colour of the round thumb (white unless set).</summary>
    public void SetThumb(Brush b) => _thumb.Background = b;

    readonly Border _track, _fill, _thumb;
    readonly TranslateTransform _thumbX = new();
    readonly double _min, _max, _step;
    double _value;

    public event Action<double>? ValueChanged;
    public event Action<double>? Committed;

    public GlassSlider(double min, double max, double value, double step)
    {
        _min = min; _max = max; _step = step;
        Height = Theme.MinTarget;
        MinWidth = 160;
        Focusable = true;
        FocusVisualStyle = null;
        Background = Brushes.Transparent;
        Cursor = Cursors.Hand;
        _track = new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = Theme.Track, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 14, 0) };
        _fill = new Border { Height = 6, CornerRadius = new CornerRadius(3), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(14, 0, 0, 0) };
        // Its own gradient on the accent clock: the solid accent, or the accent animation flowing along the fill.
        _fill.Background = AccentFx.Linear(_fill, FxMode.Follow);
        _thumb = new Border
        {
            Width = 28, Height = 28, CornerRadius = new CornerRadius(14), Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center, RenderTransform = _thumbX, BorderBrush = Theme.GlassStroke, BorderThickness = new Thickness(1),
            Effect = new DropShadowEffect { BlurRadius = 8, ShadowDepth = 1, Opacity = 0.35, RenderingBias = RenderingBias.Performance },
        };
        Children.Add(_track); Children.Add(_fill); Children.Add(_thumb);
        _value = Math.Clamp(value, min, max);
        // The accent glow round the filled part and the thumb (so a black accent's fill reads on a dark look).
        _halo = AccentGlow.Create(this, () => !_customFill || _glowCustom);
        SizeChanged += (_, _) => Layout();
        IsManipulationEnabled = false;
    }

    public double Value
    {
        get => _value;
        set { _value = Math.Clamp(value, _min, _max); Layout(); }
    }

    void Layout()
    {
        double w = Math.Max(0, ActualWidth - 28);
        double f = (_value - _min) / Math.Max(1e-9, _max - _min);
        _thumbX.X = f * w;
        _fill.Width = Math.Max(0, f * w);
        AutomationProperties.SetItemStatus(this, _value.ToString("0.##", CultureInfo.CurrentCulture));
        InvalidateVisual(); // the glow follows the fill
    }

    /// <summary>The glow first (a panel draws before its children), so it sits behind the track, fill and thumb.</summary>
    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        double cy = ActualHeight / 2;
        if (_fill.Width >= 2) _halo.Render(dc, new Rect(14, cy - 3, _fill.Width, 6), 3);
        _halo.Render(dc, new Rect(_thumbX.X, cy - 14, 28, 28), 14);
    }

    void SetFromX(double x)
    {
        double w = Math.Max(1, ActualWidth - 28);
        double f = Math.Clamp((x - 14) / w, 0, 1);
        double v = _min + f * (_max - _min);
        if (_step > 0) v = Math.Round((v - _min) / _step) * _step + _min;
        v = Math.Clamp(v, _min, _max);
        if (Math.Abs(v - _value) < 1e-9) return;
        _value = v;
        Layout();
        ValueChanged?.Invoke(v);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        e.Handled = true;
        CaptureMouse();
        Focus();
        SetFromX(e.GetPosition(this).X);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (IsMouseCaptured) SetFromX(e.GetPosition(this).X);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!IsMouseCaptured) return;
        ReleaseMouseCapture();
        Committed?.Invoke(_value);
    }

    // Touch: handle directly so horizontal drags on the slider are not taken by the scrolling settings page.
    protected override void OnTouchDown(TouchEventArgs e)
    {
        e.Handled = true;
        CaptureTouch(e.TouchDevice);
        SetFromX(e.GetTouchPoint(this).Position.X);
    }

    protected override void OnTouchMove(TouchEventArgs e)
    {
        if (e.TouchDevice.Captured != this) return;
        e.Handled = true;
        SetFromX(e.GetTouchPoint(this).Position.X);
    }

    protected override void OnTouchUp(TouchEventArgs e)
    {
        if (e.TouchDevice.Captured != this) return;
        e.Handled = true;
        ReleaseTouchCapture(e.TouchDevice);
        Committed?.Invoke(_value);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        double step = _step > 0 ? _step : (_max - _min) / 50;
        double v = _value;
        if (e.Key is Key.Left or Key.Down) v -= step;
        else if (e.Key is Key.Right or Key.Up) v += step;
        else if (e.Key == Key.Home) v = _min;
        else if (e.Key == Key.End) v = _max;
        else return;
        e.Handled = true;
        _value = Math.Clamp(v, _min, _max);
        Layout();
        ValueChanged?.Invoke(_value);
        Committed?.Invoke(_value);
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e) { _thumb.BorderBrush = Theme.AccentBrush; _thumb.BorderThickness = new Thickness(3); }
    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) { _thumb.BorderBrush = Theme.GlassStroke; _thumb.BorderThickness = new Thickness(1); }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    sealed class Peer : FrameworkElementAutomationPeer, IRangeValueProvider
    {
        public Peer(GlassSlider o) : base(o) { }
        GlassSlider S => (GlassSlider)Owner;
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider;
        public override object? GetPattern(PatternInterface p) => p == PatternInterface.RangeValue ? this : base.GetPattern(p);
        public double Value => S._value;
        public bool IsReadOnly => false;
        public double Maximum => S._max;
        public double Minimum => S._min;
        public double LargeChange => (S._max - S._min) / 10;
        public double SmallChange => S._step > 0 ? S._step : (S._max - S._min) / 50;
        public void SetValue(double value) { S.Value = value; S.ValueChanged?.Invoke(S._value); S.Committed?.Invoke(S._value); }
    }
}

/// <summary>A row of selectable chips (segmented control).</summary>
public sealed class ChoiceChips : WrapPanel
{
    readonly List<GlassButton> _buttons = new();
    int _selected;

    public event Action<int>? SelectionChanged;

    public ChoiceChips(IReadOnlyList<string> options, int selected)
    {
        _selected = selected;
        for (int i = 0; i < options.Count; i++)
        {
            int idx = i;
            var b = new GlassButton(null, options[i]) { Margin = new Thickness(0, 4, 8, 4) };
            b.Click += () => Select(idx, true);
            _buttons.Add(b);
            Children.Add(b);
        }
        Select(selected, false);
    }

    public int Selected => _selected;

    public void Select(int index, bool raise)
    {
        _selected = index;
        for (int i = 0; i < _buttons.Count; i++)
        {
            _buttons[i].SetAccent(i == index);
            AutomationProperties.SetItemStatus(_buttons[i], i == index ? "Selected" : "");
        }
        if (raise) SelectionChanged?.Invoke(index);
    }
}

/// <summary>Colour swatches plus a hex entry box.</summary>
/// <summary>
/// A colour picker made for fingers: a big saturation/brightness square and a thick hue bar (drag anywhere on them),
/// large swatches, a live preview and a hex box. The colour is applied when you lift your finger (not on every
/// move), so dragging stays smooth.
/// </summary>
public sealed class ColorPicker : StackPanel
{
    static readonly string[] Swatches =
    {
        "#FFFF3B30", "#FFFF9500", "#FFFFCC00", "#FF34C759", "#FF00C7BE", "#FF30B0C7", "#FF32ADE6", "#FF007AFF",
        "#FF5856D6", "#FFAF52DE", "#FFFF2D55", "#FFA2845E", "#FF4F8DFF", "#FF7B4DFF", "#FFE04FC8", "#FF2EC48D",
        "#FFFFFFFF", "#FFD1D1D6", "#FF8E8E93", "#FF48484A", "#FF1C1C1E", "#FF000000",
    };

    readonly TextBox _hex;
    readonly Border _preview;
    readonly Grid _square, _hueBar;
    readonly Border _squareHue;
    readonly Border _squareKnob, _hueKnob;
    readonly TranslateTransform _squareKnobT = new(), _hueKnobT = new();
    double _h, _s = 1, _v = 1;
    public event Action<string>? ColorChanged;

    const double SquareH = 190, HueH = 44, Knob = 34;

    public ColorPicker(string current)
    {
        var start = Theme.Parse(current, Color.FromRgb(0x4F, 0x8D, 0xFF));
        (_h, _s, _v) = ToHsv(start);

        // Preview + hex.
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        _preview = new Border { Width = 56, Height = 56, CornerRadius = new CornerRadius(28), BorderBrush = Theme.GlassStroke, BorderThickness = new Thickness(2), Margin = new Thickness(0, 0, 14, 0) };
        DockPanel.SetDock(_preview, Dock.Left);
        top.Children.Add(_preview);
        _hex = new TextBox
        {
            Text = current, Width = 170, FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = Theme.Fs(17), Padding = new Thickness(12, 10, 12, 10),
            Background = Theme.GlassFill, Foreground = Theme.Text, BorderBrush = Theme.GlassStroke, CaretBrush = Theme.Text,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetName(_hex, "Hex colour");
        _hex.LostFocus += (_, _) => CommitHex();
        _hex.KeyDown += (_, e) => { if (e.Key == Key.Enter) CommitHex(); };
        top.Children.Add(_hex);
        Children.Add(top);

        // Saturation (left → right) and brightness (top → bottom).
        _square = new Grid { Height = SquareH, Margin = new Thickness(0, 0, 0, 12), ClipToBounds = false, Cursor = Cursors.Hand };
        _squareHue = new Border { CornerRadius = new CornerRadius(16) };
        _square.Children.Add(_squareHue);
        _square.Children.Add(new Border { CornerRadius = new CornerRadius(16), Background = new LinearGradientBrush(Colors.White, Color.FromArgb(0, 255, 255, 255), 0) });
        _square.Children.Add(new Border { CornerRadius = new CornerRadius(16), Background = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Colors.Black, 90) });
        _squareKnob = MakeKnob(_squareKnobT);
        _square.Children.Add(_squareKnob);
        AutomationProperties.SetName(_square, "Saturation and brightness");
        Children.Add(_square);

        // Hue.
        _hueBar = new Grid { Height = HueH, Margin = new Thickness(0, 0, 0, 14), Cursor = Cursors.Hand };
        var rainbow = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        for (int k = 0; k <= 6; k++) rainbow.GradientStops.Add(new GradientStop(FromHsv(k * 60 % 360, 1, 1), k / 6.0));
        _hueBar.Children.Add(new Border { CornerRadius = new CornerRadius(HueH / 2), Background = rainbow });
        _hueKnob = MakeKnob(_hueKnobT);
        _hueBar.Children.Add(_hueKnob);
        AutomationProperties.SetName(_hueBar, "Hue");
        Children.Add(_hueBar);

        Drag(_square, p => { _s = Math.Clamp(p.X / Math.Max(1, _square.ActualWidth), 0, 1); _v = 1 - Math.Clamp(p.Y / SquareH, 0, 1); });
        Drag(_hueBar, p => { _h = Math.Clamp(p.X / Math.Max(1, _hueBar.ActualWidth), 0, 1) * 359.9; });
        _square.SizeChanged += (_, _) => Paint();
        _hueBar.SizeChanged += (_, _) => Paint();

        // Swatches: big circles.
        var wrap = new WrapPanel();
        foreach (var hexSwatch in Swatches)
        {
            var c = Theme.Parse(hexSwatch, Colors.Gray);
            var sw = new Border
            {
                Width = 48, Height = 48, CornerRadius = new CornerRadius(24), Background = new SolidColorBrush(c), Margin = new Thickness(0, 4, 10, 6),
                BorderBrush = Theme.GlassStroke, BorderThickness = new Thickness(2), Cursor = Cursors.Hand, Focusable = true,
            };
            AutomationProperties.SetName(sw, "Color " + hexSwatch);
            var hx = hexSwatch;
            sw.MouseLeftButtonUp += (_, e) => { e.Handled = true; SetColor(Theme.Parse(hx, Colors.Gray)); Commit(); };
            sw.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space) { SetColor(Theme.Parse(hx, Colors.Gray)); Commit(); } };
            wrap.Children.Add(sw);
        }
        Children.Add(wrap);
        Paint();
    }

    static Border MakeKnob(TranslateTransform t) => new()
    {
        Width = Knob, Height = Knob, CornerRadius = new CornerRadius(Knob / 2), BorderBrush = Brushes.White, BorderThickness = new Thickness(4),
        HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, RenderTransform = t, IsHitTestVisible = false,
        Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 8, ShadowDepth = 1, Opacity = 0.5 },
    };

    /// <summary>Mouse and finger dragging (the finger is captured, so the settings page doesn't scroll instead).</summary>
    void Drag(FrameworkElement area, Action<Point> set)
    {
        Stylus.SetIsPressAndHoldEnabled(area, false);
        area.MouseLeftButtonDown += (_, e) => { if (Ui.FromTouch(e)) return; e.Handled = true; area.CaptureMouse(); set(e.GetPosition(area)); Paint(); };
        area.MouseMove += (_, e) => { if (!area.IsMouseCaptured || Ui.FromTouch(e)) return; set(e.GetPosition(area)); Paint(); };
        area.MouseLeftButtonUp += (_, e) => { if (!area.IsMouseCaptured) return; area.ReleaseMouseCapture(); Commit(); };
        area.TouchDown += (_, e) => { e.Handled = true; area.CaptureTouch(e.TouchDevice); set(e.GetTouchPoint(area).Position); Paint(); };
        area.TouchMove += (_, e) => { if (e.TouchDevice.Captured != area) return; e.Handled = true; set(e.GetTouchPoint(area).Position); Paint(); };
        area.TouchUp += (_, e) => { if (e.TouchDevice.Captured != area) return; e.Handled = true; area.ReleaseTouchCapture(e.TouchDevice); Commit(); };
    }

    void SetColor(Color c) { (_h, _s, _v) = ToHsv(c); Paint(); }

    Color Current => FromHsv(_h, _s, _v);

    void Paint()
    {
        var c = Current;
        _preview.Background = new SolidColorBrush(c);
        _squareHue.Background = new SolidColorBrush(FromHsv(_h, 1, 1));
        _squareKnob.Background = new SolidColorBrush(c);
        _hueKnob.Background = new SolidColorBrush(FromHsv(_h, 1, 1));
        _squareKnobT.X = _s * _square.ActualWidth - Knob / 2;
        _squareKnobT.Y = (1 - _v) * SquareH - Knob / 2;
        _hueKnobT.X = _h / 360 * _hueBar.ActualWidth - Knob / 2;
        _hueKnobT.Y = (HueH - Knob) / 2;
        if (!_hex.IsKeyboardFocused) _hex.Text = Hex(c);
    }

    static string Hex(Color c) => $"#FF{c.R:X2}{c.G:X2}{c.B:X2}";

    void Commit() => ColorChanged?.Invoke(Hex(Current));

    void CommitHex()
    {
        var t = _hex.Text.Trim();
        if (!t.StartsWith('#')) t = "#" + t;
        if (t.Length == 7) t = "#FF" + t[1..];
        if (!Core.Settings.SettingsSanitizer.IsColor(t)) return;
        SetColor(Theme.Parse(t, Current));
        ColorChanged?.Invoke(t.ToUpperInvariant());
    }

    static (double h, double s, double v) ToHsv(Color c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
        double h = d == 0 ? 0 : max == r ? 60 * (((g - b) / d) % 6) : max == g ? 60 * ((b - r) / d + 2) : 60 * ((r - g) / d + 4);
        if (h < 0) h += 360;
        return (h, max == 0 ? 0 : d / max, max);
    }

    static Color FromHsv(double h, double s, double v)
    {
        double c = v * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = v - c;
        (double r, double g, double b) = h switch { < 60 => (c, x, 0.0), < 120 => (x, c, 0.0), < 180 => (0.0, c, x), < 240 => (0.0, x, c), < 300 => (x, 0.0, c), _ => (c, 0.0, x) };
        return Color.FromRgb((byte)Math.Round((r + m) * 255), (byte)Math.Round((g + m) * 255), (byte)Math.Round((b + m) * 255));
    }
}

/// <summary>A glass text box with a placeholder.</summary>
public sealed class GlassTextBox : Grid
{
    public TextBox Box { get; }
    readonly TextBlock _placeholder;

    public GlassTextBox(string placeholder, string text = "", double fontSize = 15)
    {
        var border = new Border { Background = Theme.GlassFill, BorderBrush = Theme.GlassStroke, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), MinHeight = Theme.MinTarget };
        Box = new TextBox
        {
            Text = text, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = Theme.Text, CaretBrush = Theme.Text,
            FontFamily = Theme.UiFont, FontSize = Theme.Fs(fontSize), VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(12, 8, 12, 8),
            SelectionBrush = Theme.AccentInk, // readable on the look even when the accent is black
        };
        AutomationProperties.SetName(Box, placeholder);
        _placeholder = Ui.Text(placeholder, fontSize, Theme.SubText);
        _placeholder.Margin = new Thickness(16, 0, 12, 0);
        _placeholder.IsHitTestVisible = false;
        Children.Add(border);
        Children.Add(_placeholder);
        Children.Add(Box);
        Box.TextChanged += (_, _) => _placeholder.Visibility = Box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        _placeholder.Visibility = text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Box.GotKeyboardFocus += (_, _) => border.BorderBrush = Theme.AccentBrush;
        Box.LostKeyboardFocus += (_, _) => border.BorderBrush = Theme.GlassStroke;
    }

    public string Text { get => Box.Text; set => Box.Text = value; }
}

/// <summary>
/// The modern scroll bar: a slim rounded thumb on a clear track (no arrows, no grey gutter) that widens under the mouse.
/// <see cref="Apply"/> makes it the implicit ScrollBar style for a whole window, so every ScrollViewer, list and text box
/// in it — including ones created later (a folder opened, a view switched, search results) — uses it, never the classic
/// Windows bar. <see cref="ApplyGlobally"/> does the same for every window of an app.
/// </summary>
public static class ScrollBars
{
    /// <summary>The resource key of the thumb's colour (a <see cref="Theme"/> brush, so it follows light/dark).</summary>
    public const string ThumbBrushKey = "Arctolite.ScrollBarThumb";

    static Style? _style;
    static bool _built;
    /// <summary>The modern style, or null when it couldn't be built (then the default Windows bar is kept — a XAML
    /// parse failure here must never take an app down at startup).</summary>
    public static Style? Style
    {
        get
        {
            if (_built) return _style;
            _built = true;
            try { _style = Build(); }
            catch (Exception ex) { _style = null; System.Diagnostics.Debug.WriteLine("ScrollBars: " + ex); }
            return _style;
        }
    }

    /// <summary>Every ScrollBar inside <paramref name="root"/> (a window, usually) gets the modern look.</summary>
    public static T Apply<T>(T root) where T : FrameworkElement
    {
        if (Style is not { } style) return root;
        root.Resources[typeof(ScrollBar)] = style;
        Track(root.Resources);
        return root;
    }

    /// <summary>
    /// 3.16.2: the modern look inside <paramref name="root"/> with the thumb in <paramref name="thumb"/> (an app window's
    /// own look, e.g. a subtle grey on OLED black, instead of Home's text colour). Call again when the look changes.
    /// Light/dark changes at Home leave this colour alone.
    /// </summary>
    public static T Apply<T>(T root, Color thumb) where T : FrameworkElement
    {
        if (Style is not { } style) return root;
        root.Resources[typeof(ScrollBar)] = style;
        Custom.AddOrUpdate(root.Resources, new object());
        root.Resources[ThumbBrushKey] = ThumbBrush(thumb);
        return root;
    }

    /// <summary>Dictionaries whose thumb colour the app chose (<see cref="Refresh"/> skips them).</summary>
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ResourceDictionary, object> Custom = new();

    /// <summary>Every window of the app gets the modern look (call once the Application exists).</summary>
    public static void ApplyGlobally(Application app)
    {
        if (Style is not { } style) return;
        app.Resources[typeof(ScrollBar)] = style;
        Track(app.Resources);
    }

    // The thumb colour is a frozen copy of Theme.Text, never Theme.Text itself: WPF freezes brushes kept in an
    // application's resources, and Theme.Apply changes Theme.Text in place — doing that to a frozen brush throws
    // ("Cannot set a property on object '#FFFFFFFF' because it is in a read-only state"), which stopped Arctolite
    // Launch 2.5 and Arctolite 3.0.0 from starting. Theme.Apply calls Refresh to put in a new copy instead.
    static readonly List<WeakReference<ResourceDictionary>> Dictionaries = new();

    static void Track(ResourceDictionary d)
    {
        Dictionaries.RemoveAll(w => !w.TryGetTarget(out var t) || ReferenceEquals(t, d));
        Dictionaries.Add(new WeakReference<ResourceDictionary>(d));
        d[ThumbBrushKey] = ThumbBrush();
    }

    static SolidColorBrush ThumbBrush() => ThumbBrush(Theme.Text.Color);

    static SolidColorBrush ThumbBrush(Color c)
    {
        var b = new SolidColorBrush(c); // its own brush, frozen: never a shared Theme brush
        b.Freeze();
        return b;
    }

    /// <summary>Light/dark changed: every dictionary the bar's colour was put in gets the new colour.</summary>
    public static void Refresh()
    {
        Dictionaries.RemoveAll(w => !w.TryGetTarget(out _));
        foreach (var w in Dictionaries)
            if (w.TryGetTarget(out var d) && !Custom.TryGetValue(d, out _))
                try { d[ThumbBrushKey] = ThumbBrush(); } catch { }
    }

    // The template has to be XAML (Track's parts are objects, not factories); the colour stays a DynamicResource so
    // the shared Theme brushes are never frozen by the style.
    const string Part = """
        <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                         xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="ScrollBar">
          <Grid Background="Transparent" SnapsToDevicePixels="True">
            <Track x:Name="PART_Track" Orientation="{ORIENT}" IsDirectionReversed="{REVERSED}">
              <Track.DecreaseRepeatButton>
                <RepeatButton Command="{x:Static {DECREASE}}" Focusable="False" IsTabStop="False">
                  <RepeatButton.Template><ControlTemplate TargetType="RepeatButton"><Border Background="Transparent"/></ControlTemplate></RepeatButton.Template>
                </RepeatButton>
              </Track.DecreaseRepeatButton>
              <Track.Thumb>
                <Thumb Focusable="False" IsTabStop="False">
                  <Thumb.Template>
                    <ControlTemplate TargetType="Thumb">
                      <Border x:Name="Bar" CornerRadius="3" {SIZE}="6" Margin="{MARGIN}" {ALIGN}="Center"
                              Background="{DynamicResource Arctolite.ScrollBarThumb}" Opacity="0.38"/>
                      <ControlTemplate.Triggers>
                        <Trigger Property="IsMouseOver" Value="True">
                          <Setter TargetName="Bar" Property="{SIZE}" Value="9"/>
                          <Setter TargetName="Bar" Property="CornerRadius" Value="4.5"/>
                          <Setter TargetName="Bar" Property="Opacity" Value="0.6"/>
                        </Trigger>
                        <Trigger Property="IsDragging" Value="True">
                          <Setter TargetName="Bar" Property="{SIZE}" Value="9"/>
                          <Setter TargetName="Bar" Property="CornerRadius" Value="4.5"/>
                          <Setter TargetName="Bar" Property="Opacity" Value="0.75"/>
                        </Trigger>
                      </ControlTemplate.Triggers>
                    </ControlTemplate>
                  </Thumb.Template>
                </Thumb>
              </Track.Thumb>
              <Track.IncreaseRepeatButton>
                <RepeatButton Command="{x:Static {INCREASE}}" Focusable="False" IsTabStop="False">
                  <RepeatButton.Template><ControlTemplate TargetType="RepeatButton"><Border Background="Transparent"/></ControlTemplate></RepeatButton.Template>
                </RepeatButton>
              </Track.IncreaseRepeatButton>
            </Track>
          </Grid>
        </ControlTemplate>
        """;

    static ControlTemplate Template(bool vertical) => (ControlTemplate)System.Windows.Markup.XamlReader.Parse(Part
        .Replace("{ORIENT}", vertical ? "Vertical" : "Horizontal")
        .Replace("{REVERSED}", vertical ? "True" : "False")
        .Replace("{DECREASE}", vertical ? "ScrollBar.PageUpCommand" : "ScrollBar.PageLeftCommand")
        .Replace("{INCREASE}", vertical ? "ScrollBar.PageDownCommand" : "ScrollBar.PageRightCommand")
        .Replace("{SIZE}", vertical ? "Width" : "Height")
        .Replace("{ALIGN}", vertical ? "HorizontalAlignment" : "VerticalAlignment")
        .Replace("{MARGIN}", vertical ? "0,3" : "3,0"));

    static Style Build()
    {
        var s = new Style(typeof(ScrollBar));
        s.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
        s.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0)));
        s.Setters.Add(new Setter(UIElement.FocusableProperty, false));
        s.Setters.Add(new Setter(Control.IsTabStopProperty, false));
        s.Setters.Add(new Setter(FrameworkElement.WidthProperty, 12.0));
        s.Setters.Add(new Setter(FrameworkElement.MinWidthProperty, 12.0));
        s.Setters.Add(new Setter(FrameworkElement.HeightProperty, double.NaN));
        s.Setters.Add(new Setter(Control.TemplateProperty, Template(vertical: true)));
        var horizontal = new Trigger { Property = ScrollBar.OrientationProperty, Value = Orientation.Horizontal };
        horizontal.Setters.Add(new Setter(FrameworkElement.WidthProperty, double.NaN));
        horizontal.Setters.Add(new Setter(FrameworkElement.MinWidthProperty, 0.0));
        horizontal.Setters.Add(new Setter(FrameworkElement.HeightProperty, 12.0));
        horizontal.Setters.Add(new Setter(FrameworkElement.MinHeightProperty, 12.0));
        horizontal.Setters.Add(new Setter(Control.TemplateProperty, Template(vertical: false)));
        s.Triggers.Add(horizontal);
        s.Seal();
        return s;
    }
}
