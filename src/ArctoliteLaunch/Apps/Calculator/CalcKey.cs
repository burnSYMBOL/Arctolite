using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Arctolite.UI.Apps.Calculator;

/// <summary>The four kinds of calculator key, coloured like the iPhone's.</summary>
public enum KeyStyle { Digit, Function, Operator, Science }

/// <summary>
/// The key colours for one look. Operator keys are iOS orange by default (Calculator › More › Button colour); in the
/// Accent setting they're the shared accent colour (Settings › Appearance › Accent color): <see cref="AccentFill"/> / <see cref="AccentText"/> say the key shows the live <see cref="Theme.AccentBrush"/>
/// (and <see cref="Theme.OnAccent"/> text on it), so a changed or animated accent reaches it at once.
/// </summary>
public sealed record KeyColors(Color Fill, Color Pressed, Color Text, bool AccentFill = false, bool AccentText = false)
{
    /// <param name="operatorFill">The operator keys' fixed colour (orange by default, or a custom one); null: the live accent.</param>
    public static KeyColors For(KeyStyle style, bool light, bool selected = false, Color? operatorFill = null)
    {
        static Color Mix(Color x, Color y, double t) => Color.FromRgb((byte)(x.R + (y.R - x.R) * t), (byte)(x.G + (y.G - x.G) * t), (byte)(x.B + (y.B - x.B) * t));
        if (style == KeyStyle.Operator && operatorFill is { } f)
        {
            // iOS: white text on orange; selected (the pending operation) is a white key with the colour as text.
            var text = Arctolite.Core.Apps.Calculator.CalcKeyPaint.WhiteText(new(f.R, f.G, f.B)) ? Colors.White : Colors.Black;
            var ink = f.R > 0xF0 && f.G > 0xF0 && f.B > 0xF0 ? Colors.Black : f; // a white custom key's selected text
            return selected ? new(Colors.White, Mix(Colors.White, f, 0.25), ink) : new(f, Mix(f, Colors.White, 0.45), text);
        }
        if (style == KeyStyle.Operator)
        {
            var a = Theme.AccentBrush.Color;
            // Selected (the pending operation): white key with accent text, like the iPhone's.
            return selected ? new(Colors.White, Mix(Colors.White, a, 0.25), a, AccentText: true)
                            : new(a, Mix(a, Colors.White, 0.45), Theme.OnAccent.Color, AccentFill: true);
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
/// fades back when released, and fires on release; finger, pen, mouse and screen readers all work.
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
            Text = label, FontFamily = Theme.UiFont, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            TextAlignment = TextAlignment.Center, IsHitTestVisible = false,
        };
        Child = _label;
        _fill.Color = colors.Fill;
        Background = _fill;
        ApplyText();
        ApplyIdle();
        SnapsToDevicePixels = true;
        Cursor = Cursors.Hand;
        Focusable = false;
        AutomationProperties.SetName(this, name ?? label);
        Stylus.SetIsPressAndHoldEnabled(this, false);
        SizeChanged += (_, _) => Fit();

        MouseLeftButtonDown += (_, e) => { if (Ui.FromTouch(e)) return; e.Handled = true; CaptureMouse(); Press(); };
        MouseLeftButtonUp += (_, e) =>
        {
            if (!IsMouseCaptured) return;
            e.Handled = true;
            Release(Inside(e.GetPosition(this))); // before giving up the capture, which would cancel the press
            ReleaseMouseCapture();
        };
        LostMouseCapture += (_, _) => { if (_down && !AreAnyTouchesCaptured) Release(false); };
        TouchDown += (_, e) => { e.Handled = true; CaptureTouch(e.TouchDevice); Press(); };
        TouchUp += (_, e) =>
        {
            if (e.TouchDevice.Captured != this) return;
            e.Handled = true;
            Release(Inside(e.GetTouchPoint(this).Position));
            ReleaseTouchCapture(e.TouchDevice);
        };
        LostTouchCapture += (_, _) => { if (_down && !IsMouseCaptured) Release(false); };
    }

    bool Inside(Point p) => p.X >= -8 && p.Y >= -8 && p.X <= ActualWidth + 8 && p.Y <= ActualHeight + 8;

    /// <summary>At rest an accent key shows the shared, live accent brush itself; its own brush only while pressed.</summary>
    void ApplyIdle()
    {
        if (_down) return;
        Background = _colors.AccentFill ? Theme.AccentBrush : _fill;
    }

    void ApplyText() =>
        _label.Foreground = _colors.AccentText ? Theme.AccentInkOnLight /* on the white selected key */ : _colors.AccentFill ? Theme.OnAccent : new SolidColorBrush(_colors.Text);

    void Press()
    {
        _down = true;
        _fill.BeginAnimation(SolidColorBrush.ColorProperty, null);
        _fill.Color = _colors.Pressed;
        Background = _fill;
    }

    void Release(bool fire)
    {
        if (!_down) return;
        _down = false;
        var fade = new ColorAnimation(_colors.Fill, TimeSpan.FromMilliseconds(260)) { FillBehavior = FillBehavior.Stop };
        fade.Completed += (_, _) => ApplyIdle(); // back to the live accent once the flash has faded
        _fill.BeginAnimation(SolidColorBrush.ColorProperty, fade);
        _fill.Color = _colors.Fill;
        if (fire) Click?.Invoke();
    }

    /// <summary>Invokes the key from code (keyboard, screen reader), with the same flash as a tap.</summary>
    public void Flash(bool fire = true)
    {
        Press();
        Release(fire);
    }

    public string Label
    {
        get => _label.Text;
        set { _label.Text = value; AutomationProperties.SetName(this, value); }
    }

    public void SetColors(KeyColors c)
    {
        _colors = c;
        _fill.BeginAnimation(SolidColorBrush.ColorProperty, null);
        _fill.Color = _down ? c.Pressed : c.Fill;
        ApplyText();
        ApplyIdle();
    }

    /// <summary>Rounds the key into a circle or capsule and sizes its label to the key.</summary>
    void Fit()
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        CornerRadius = new CornerRadius(Math.Min(w, h) / 2);
        double size = Small ? Math.Min(h * 0.34, w / Math.Max(2.4, _label.Text.Length * 0.62)) : h * 0.42;
        _label.FontSize = Math.Max(10, size);
        _label.FontWeight = Small ? FontWeights.Medium : FontWeights.Normal;
        if (Wide)
        {
            _label.HorizontalAlignment = HorizontalAlignment.Left;
            _label.Margin = new Thickness(h / 2 - _label.FontSize * 0.3, 0, 0, 0);
        }
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    sealed class Peer : FrameworkElementAutomationPeer, IInvokeProvider
    {
        public Peer(CalcKey owner) : base(owner) { }
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Button;
        protected override string GetClassNameCore() => "CalcKey";
        public override object? GetPattern(PatternInterface p) => p == PatternInterface.Invoke ? this : base.GetPattern(p);
        public void Invoke() => ((CalcKey)Owner).Flash();
    }
}
