using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;

namespace Arctolite.UI.Apps.Calculator;

/// <summary>The four kinds of calculator key, coloured like the iPhone's.</summary>
public enum KeyStyle { Digit, Function, Operator, Science }

/// <summary>
/// The key colours for one look. Operator keys are iOS orange by default (Calculator › More › Button colour); in the
/// Accent setting they're the shared accent colour (Settings › Appearance › Accent color): <see cref="AccentFill"/> / <see cref="AccentText"/> say the key shows the live <see cref="Skin.AccentBrush"/>
/// (and <see cref="Skin.OnAccent"/> text on it), so a changed or animated accent reaches it at once.
/// </summary>
public sealed record KeyColors(Color Fill, Color Pressed, Color Text, bool AccentFill = false, bool AccentText = false)
{
    internal static Color Mix(Color x, Color y, double t) => Color.FromRgb((byte)(x.R + (y.R - x.R) * t), (byte)(x.G + (y.G - x.G) * t), (byte)(x.B + (y.B - x.B) * t));
    /// <param name="operatorFill">The operator keys' fixed colour (orange by default, or a custom one); null: the live accent.</param>
    public static KeyColors For(KeyStyle style, bool light, bool selected = false, Color? operatorFill = null)
    {
        if (style == KeyStyle.Operator && operatorFill is { } f)
        {
            // iOS: white text on orange; selected (the pending operation) is a white key with the colour as text.
            var text = Arctolite.Core.Apps.Calculator.CalcKeyPaint.WhiteText(new(f.R, f.G, f.B)) ? Colors.White : Colors.Black;
            var ink = f.R > 0xF0 && f.G > 0xF0 && f.B > 0xF0 ? Colors.Black : f; // a white custom key's selected text
            return selected ? new(Colors.White, Mix(Colors.White, f, 0.25), ink) : new(f, Mix(f, Colors.White, 0.45), text);
        }
        if (style == KeyStyle.Operator)
        {
            var a = Skin.AccentBrush.Color;
            // Selected (the pending operation): white key with accent text, like the iPhone's.
            return selected ? new(Colors.White, Mix(Colors.White, a, 0.25), a, AccentText: true)
                            : new(a, Mix(a, Colors.White, 0.45), Skin.OnAccent.Color, AccentFill: true);
        }
        if (light)
            return style switch
            {
                KeyStyle.Function => new(Color.FromRgb(0xD4, 0xD4, 0xD2), Color.FromRgb(0xB8, 0xB8, 0xB6), Colors.Black),
                KeyStyle.Science => selected ? new(Color.FromRgb(0xC7, 0xC7, 0xCC), Color.FromRgb(0xAE, 0xAE, 0xB2), Colors.Black)
                                             : new(Color.FromRgb(0xE5, 0xE5, 0xEA), Color.FromRgb(0xC7, 0xC7, 0xCC), Colors.Black),
                _ => new(Colors.White, Color.FromRgb(0xD1, 0xD1, 0xD6), Colors.Black),
            };
        return style switch
        {
            KeyStyle.Function => new(Color.FromRgb(0xA5, 0xA5, 0xA5), Color.FromRgb(0xD9, 0xD9, 0xD9), Colors.Black),
            KeyStyle.Science => selected ? new(Color.FromRgb(0x5A, 0x5A, 0x5E), Color.FromRgb(0x73, 0x73, 0x78), Colors.White)
                                         : new(Color.FromRgb(0x21, 0x21, 0x23), Color.FromRgb(0x4D, 0x4D, 0x50), Colors.White),
            _ => new(Color.FromRgb(0x33, 0x33, 0x33), Color.FromRgb(0x73, 0x73, 0x73), Colors.White),
        };
    }
}

/// <summary>
/// One round calculator key (a capsule when it's wider than tall, like the 0 key). It lights up while pressed and
/// fades back when released, and fires on release; mouse, keyboard and VoiceOver all work.
/// </summary>
public sealed class CalcKey : Border
{
    readonly TextBlock _label;
    readonly SolidColorBrush _fill = new();
    KeyColors _colors;
    bool _down;
    /// <summary>Text keys like "sin" are drawn smaller than digits.</summary>
    public bool Small { get; }
    /// <summary>The 0 key: its digit sits at the left like on an iPhone.</summary>
    public bool Wide { get; set; }
    public KeyStyle Kind { get; }
    public event Action? Click;

    public CalcKey(string label, KeyStyle style, KeyColors colors, string? name = null)
    {
        Kind = style;
        _colors = colors;
        Small = style == KeyStyle.Science;
        _label = new TextBlock
        {
            Text = label, FontFamily = Skin.UiFont, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            TextAlignment = TextAlignment.Center, IsHitTestVisible = false,
        };
        Child = _label;
        _fill.Color = colors.Fill;
        Background = _fill;
        ApplyText();
        ApplyIdle();
        Cursor = Cursors.Hand;
        Focusable = false;
        AutomationProperties.SetName(this, name ?? label);
        SizeChanged += (_, _) => Fit();
        PointerPressed += (_, e) => { if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return; e.Handled = true; _held = true; Press(); };
        PointerReleased += (_, e) => { if (!_held) return; _held = false; e.Handled = true; Release(Inside(e.GetPosition(this))); };
        PointerCaptureLost += (_, _) => { if (_held) { _held = false; Release(false); } };
    }

    bool _held;
    bool Inside(Point p) => p.X >= -8 && p.Y >= -8 && p.X <= Bounds.Width + 8 && p.Y <= Bounds.Height + 8;

    /// <summary>How much of the pressed colour is left while the key fades back (1: pressed, 0: at rest).</summary>
    static readonly StyledProperty<double> LitProperty = AvaloniaProperty.Register<CalcKey, double>("Lit");
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == LitProperty) _fill.Color = KeyColors.Mix(_colors.Fill, _colors.Pressed, Math.Clamp(GetValue(LitProperty), 0, 1));
    }

    /// <summary>At rest an accent key shows the shared, live accent brush itself; its own brush only while pressed.</summary>
    void ApplyIdle()
    {
        if (_down) return;
        Background = _colors.AccentFill ? Skin.AccentBrush : _fill;
    }

    void ApplyText() =>
        _label.Foreground = _colors.AccentText ? Skin.AccentInkOnLight /* on the white selected key */ : _colors.AccentFill ? Skin.OnAccent : new SolidColorBrush(_colors.Text);

    void Press()
    {
        _down = true;
        Anim.Set(this, LitProperty, 1);
        _fill.Color = _colors.Pressed;
        Background = _fill;
    }

    void Release(bool fire)
    {
        if (!_down) return;
        _down = false;
        Anim.To(this, LitProperty, 0, 260, done: () => { _fill.Color = _colors.Fill; ApplyIdle(); }); // back to the live accent once the flash has faded
        if (fire) Click?.Invoke();
    }

    /// <summary>Invokes the key from code (keyboard, screen reader), with the same flash as a click.</summary>
    public void Flash(bool fire = true)
    {
        Press();
        Release(fire);
    }

    public string Label
    {
        get => _label.Text ?? "";
        set { _label.Text = value; AutomationProperties.SetName(this, value); }
    }

    public void SetColors(KeyColors c)
    {
        if (_colors == c && !c.AccentFill) return;
        _colors = c;
        double lit = GetValue(LitProperty);
        _fill.Color = _down ? c.Pressed : KeyColors.Mix(c.Fill, c.Pressed, Math.Clamp(lit, 0, 1));
        ApplyText();
        if (lit <= 0) ApplyIdle();
    }

    /// <summary>Rounds the key into a circle or capsule and sizes its label to the key.</summary>
    void Fit()
    {
        double w = Bounds.Width, h = Bounds.Height;
        if (w <= 0 || h <= 0) return;
        CornerRadius = new CornerRadius(Math.Min(w, h) / 2);
        double size = Small ? Math.Min(h * 0.34, w / Math.Max(2.6, (_label.Text ?? "").Length * 0.74)) : h * 0.42;
        _label.FontSize = Math.Max(10, size);
        _label.FontWeight = Small ? FontWeights.Medium : FontWeights.Normal;
        if (Wide)
        {
            _label.HorizontalAlignment = HorizontalAlignment.Left;
            _label.Margin = new Thickness(h / 2 - _label.FontSize * 0.3, 0, 0, 0);
        }
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    sealed class Peer(CalcKey owner) : ControlAutomationPeer(owner), IInvokeProvider
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Button;
        protected override bool IsControlElementCore() => true;
        public void Invoke() => ((CalcKey)Owner).Flash();
    }
}
