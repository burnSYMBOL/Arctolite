using Arctolite.Core.Tints;
using Arctolite.Services;

namespace Arctolite.UI.Apps.AI;

/// <summary>Where voice chat is in its loop.</summary>
internal enum VoiceChatState { Off, Starting, Listening, Thinking, Speaking }

/// <summary>
/// The sentence being read aloud, with the word being said picked out in the accent colour (until the voice reports a
/// word, the whole sentence is shown as current). Used under an answer, in the quick-ask bar and in voice chat.
/// </summary>
internal sealed class SpokenCaption : TextBlock
{
    protected override Type StyleKeyOverride => typeof(TextBlock);
    readonly AppPalette _p;
    SpeechProgress? _shown;

    public SpokenCaption(AppPalette p, double size = 15)
    {
        _p = p;
        TextWrapping = TextWrapping.Wrap;
        FontFamily = Skin.UiFont;
        FontSize = Skin.Fs(size);
        Foreground = p.SubText;
        LineHeight = Skin.Fs(size) * 1.45;
        IsVisible = false;
        AutomationProperties.SetName(this, "Reading aloud");
    }

    public void Show(SpeechProgress? now)
    {
        if (now == _shown) return;
        _shown = now;
        Inlines!.Clear();
        IsVisible = now is not null;
        if (now is null) return;
        var t = now.Sentence.Text;
        int ws = now.WordStart, wl = now.WordLength;
        if (ws < 0 || ws >= t.Length || wl <= 0) Inlines.Add(new Run(t) { Foreground = _p.Text });
        else
        {
            wl = Math.Min(wl, t.Length - ws);
            // The same weight all through: bold words would push the others about as they're said.
            if (ws > 0) Inlines.Add(new Run(t[..ws]) { Foreground = _p.Text });
            Inlines.Add(new Run(t.Substring(ws, wl)) { Foreground = _p.AccentText, Background = Skin.AccentSoft });
            if (ws + wl < t.Length) Inlines.Add(new Run(t[(ws + wl)..]) { Foreground = _p.SubText });
        }
        // Screen readers get the sentence once, not every word.
        if (_announced != now.Sentence.Index) { _announced = now.Sentence.Index; AutomationProperties.SetName(this, "Reading: " + t); }
    }

    int _announced = -1;
}

/// <summary>
/// The voice chat orb: a sphere in the accent colour, lit from behind by Arctolite's glow. It swells with your voice,
/// breathes while thinking and pulses with the words while speaking. It only moves while there's a reason to: in a quiet
/// room it stands still, and so it does when nobody can see it or with reduced motion.
/// </summary>
internal sealed class VoiceOrb : Control
{
    double _size;
    readonly DispatcherTimer _tick = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(28) };
    readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    readonly IBrush _halo, _body, _sheen, _arc;
    double _level, _shown, _pulse, _scale = 0.92, _glow = 0.9, _bright = 0.6, _ring;
    VoiceChatState _state = VoiceChatState.Starting;
    bool _muted;

    public VoiceOrb(double size)
    {
        Resize(size);
        var a = Skin.Accent;
        Color Shade(double f) => Color.FromRgb((byte)(a.R * f), (byte)(a.G * f), (byte)(a.B * f));
        Color Light(double f) => Color.FromRgb((byte)(a.R + (255 - a.R) * f), (byte)(a.G + (255 - a.G) * f), (byte)(a.B + (255 - a.B) * f));
        var conic = new ConicGradientBrush();
        foreach (var (c, at) in AccentGlowLogic.Stops(AccentGlowLogic.Palette(SharedSettings.Now.GlowColors, new Rgb(a.R, a.G, a.B)))) conic.GradientStops.Add(new GradientStop(Color.FromRgb(c.R, c.G, c.B), at));
        _halo = conic.ToImmutable();
        _body = new RadialGradientBrush { GradientOrigin = new RelativePoint(0.35, 0.28, RelativeUnit.Relative), Center = new RelativePoint(0.45, 0.42, RelativeUnit.Relative), RadiusX = new RelativeScalar(0.68, RelativeUnit.Relative), RadiusY = new RelativeScalar(0.68, RelativeUnit.Relative), GradientStops = { new(Light(Skin.AccentIsDark ? 0.34 : 0.55), 0), new(Skin.AccentIsDark ? Light(0.09) : a, 0.55), new(Shade(0.55), 1) } }.ToImmutable();
        _sheen = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative), GradientStops = { new(Color.FromArgb(0x3C, 255, 255, 255), 0), new(Color.FromArgb(0, 255, 255, 255), 1) } }.ToImmutable();
        _arc = new ConicGradientBrush { GradientStops = { new(Color.FromArgb(0, 255, 255, 255), 0), new(Color.FromArgb(0, 255, 255, 255), 0.45), new(Color.FromArgb(0xE0, 255, 255, 255), 1) } }.ToImmutable();
        _tick.Tick += (_, _) => Move();
        AttachedToVisualTree += (_, _) => Wake(); DetachedFromVisualTree += (_, _) => _tick.Stop();
    }

    /// <summary>The sphere's size at rest; the control is larger: room to glow, without taking it from the words.</summary>
    public void Resize(double size) { if (size == _size) return; _size = size; Width = Height = size * 2.5; Margin = new Thickness(-size * 0.45); InvalidateVisual(); }

    /// <summary>It's moving (for the checks).</summary>
    internal bool Moving => _tick.IsEnabled;
    public void SetLevel(double level) { _level = Math.Clamp(level, 0, 1); if (_level > 0.02) Wake(); }
    /// <summary>A word was said.</summary>
    public void Pulse() { _pulse = 1; Wake(); }
    public void SetState(VoiceChatState s, bool muted)
    {
        _state = s; _muted = muted; if (s != VoiceChatState.Listening || muted) _level = 0;
        if (Still) { _scale = 1; _glow = 1; _shown = 0; _bright = muted ? 0.45 : s == VoiceChatState.Listening ? 1 : 0.8; _ring = s is VoiceChatState.Thinking or VoiceChatState.Starting ? 1 : 0; InvalidateVisual(); return; }
        Wake();
    }
    static bool Still => Anim.Reduced || !Anim.Enabled;
    void Wake() { if (!_tick.IsEnabled && !Still && TopLevel.GetTopLevel(this) is Window { IsVisible: true } w && w.WindowState != WindowState.Minimized) _tick.Start(); }

    void Move()
    {
        if (TopLevel.GetTopLevel(this) is not Window { IsVisible: true } w || w.WindowState == WindowState.Minimized) { _tick.Stop(); return; }
        double t = _clock.Elapsed.TotalSeconds, scale, glow, bright, ring = 0; bool moves = true;
        switch (_state)
        {
            case VoiceChatState.Listening:
                _shown += (_level - _shown) * (_level > _shown ? 0.4 : 0.14);
                scale = 1 + _shown * 0.3; glow = 1 + _shown * 0.55; bright = _muted ? 0.45 : 1; moves = _level > 0.02 || _shown > 0.004;
                break;
            case VoiceChatState.Thinking:
                double breath = (Math.Sin(t * 2.4) + 1) / 2;
                scale = 0.94 + breath * 0.05; glow = 1 + breath * 0.12; bright = 0.85; ring = 1;
                break;
            case VoiceChatState.Speaking:
                _pulse *= 0.88; double wave = (Math.Sin(t * 7) + 1) / 2 * 0.03;
                scale = 1 + wave + _pulse * 0.07; glow = 1.05 + _pulse * 0.24 + wave; bright = 1;
                break;
            default: scale = 0.92; glow = 0.9; bright = 0.6; ring = 0.6; break;
        }
        _scale += (scale - _scale) * 0.5; _glow += (glow - _glow) * 0.5; _bright += (bright - _bright) * 0.2; _ring += (ring - _ring) * 0.16;
        if (!moves && Math.Abs(scale - _scale) < 0.002 && Math.Abs(bright - _bright) < 0.01 && _ring < 0.01) { _scale = scale; _glow = glow; _bright = bright; _ring = 0; _tick.Stop(); }
        InvalidateVisual();
    }

    public override void Render(DrawingContext dc)
    {
        var c = new Point(Bounds.Width / 2, Bounds.Height / 2); double r = _size / 2 * _scale, h = _size * 0.79 * _glow;
        dc.DrawEllipse(Brushes.Transparent, null, c, _size / 2, _size / 2); // what can be clicked
        using var all = dc.PushOpacity(Math.Clamp(_bright, 0, 1));
        // The glow comes from behind the sphere and fades out: the colours all round, let through by a soft disc.
        var box = new Rect(c.X - h, c.Y - h, h * 2, h * 2);
        var soft = new RadialGradientBrush { GradientStops = { new(Color.FromArgb(0, 0, 0, 0), 0), new(Color.FromArgb(0, 0, 0, 0), Math.Clamp(r / h - 0.05, 0.05, 0.85)), new(Color.FromArgb(0xD0, 0, 0, 0), Math.Clamp(r / h - 0.02, 0.1, 0.9)), new(Color.FromArgb(0x58, 0, 0, 0), Math.Clamp(r / h + 0.1, 0.2, 0.8)), new(Color.FromArgb(0x18, 0, 0, 0), Math.Clamp(r / h + 0.22, 0.3, 0.92)), new(Color.FromArgb(0, 0, 0, 0), 1) } };
        using (dc.PushOpacityMask(soft, box)) dc.DrawEllipse(_halo, null, c, h, h);
        dc.DrawEllipse(_body, null, c, r, r);
        dc.DrawEllipse(_sheen, null, new Point(c.X, c.Y - r * 0.5), r * 0.66, r * 0.42);
        if (_ring > 0.01)
        {
            double turn = Still ? 0 : _clock.Elapsed.TotalSeconds * 160 % 360 * Math.PI / 180;
            using (dc.PushOpacity(_ring)) using (dc.PushTransform(Matrix.CreateTranslation(-c.X, -c.Y) * Matrix.CreateRotation(turn) * Matrix.CreateTranslation(c.X, c.Y))) dc.DrawEllipse(null, new Pen(_arc, 3), c, r * 1.1, r * 1.1);
        }
    }
}

/// <summary>
/// Voice chat: a layer over the whole AI window. The orb in the middle (click it to interrupt, or to say you're done
/// talking), what you're saying as you say it, the sentence being read, and four buttons: mute, interrupt, keyboard, end.
/// </summary>
internal sealed class VoiceChatOverlay : Grid
{
    readonly AppPalette _p;
    readonly VoiceOrb _orb;
    readonly TextBlock _status, _you, _hint;
    readonly SpokenCaption _answer;
    readonly GlassButton _mute, _interrupt;
    readonly TextBlock _muteLabel;
    bool _small;

    public event Action? OrbClicked, MuteClicked, InterruptClicked, KeyboardClicked, EndClicked;
    internal VoiceOrb Orb => _orb;

    public VoiceChatOverlay(AppPalette p, AppWindow window, bool web)
    {
        _p = p;
        Focusable = true;
        Background = p.Background;
        AutomationProperties.SetName(this, "Voice chat");

        var layout = new Grid { Margin = new Thickness(24, 0, 24, 22) };
        layout.RowDefinitions.Add(new RowDefinition(new GridLength(52)));
        layout.RowDefinitions.Add(new RowDefinition(GridLength.Star));
        layout.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        Children.Add(layout);

        // Top strip: moves the window; how questions are answered.
        var top = new Border { Background = Brushes.Transparent };
        var mode = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        mode.Children.Add(Ui.Icon(web ? Glyph.Globe : Glyph.Lock, 13, p.SubText));
        var modeText = Ui.Text(web ? "Voice chat · answers may search the web" : "Voice chat · everything stays on this Mac", 13, p.SubText, FontWeights.SemiBold);
        modeText.Margin = new Thickness(8, 0, 0, 0);
        mode.Children.Add(modeText);
        top.Child = mode;
        window.EnableDrag(top);
        layout.Children.Add(top);

        // The orb, the status under it, and the words.
        var middle = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 720 };
        _orb = new VoiceOrb(170) { HorizontalAlignment = HorizontalAlignment.Center };
        var orbButton = new Border { Child = _orb, Background = Brushes.Transparent, HorizontalAlignment = HorizontalAlignment.Center, Cursor = Cursors.Hand };
        orbButton.OnClick(() => OrbClicked?.Invoke());
        AutomationProperties.SetName(orbButton, "Voice orb: click to interrupt or to finish speaking");
        middle.Children.Add(orbButton);
        _status = Ui.Text("Starting…", 21, p.Text, FontWeights.SemiBold);
        _status.FontFamily = Skin.DisplayFont;
        _status.HorizontalAlignment = HorizontalAlignment.Center;
        _status.Margin = new Thickness(0, 4, 0, 4);
        AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Assertive);
        middle.Children.Add(_status);
        _hint = Ui.Text("", 13.5, p.SubText, wrap: true);
        _hint.TextAlignment = TextAlignment.Center;
        _hint.HorizontalAlignment = HorizontalAlignment.Center;
        middle.Children.Add(_hint);
        // The words have room of their own, so the orb doesn't jump about as they come.
        var words = new StackPanel { Height = 142, Margin = new Thickness(0, 14, 0, 0) };
        _you = Ui.Text("", 18, p.Text, wrap: true);
        _you.TextAlignment = TextAlignment.Center; _you.MaxLines = 2; _you.TextTrimming = TextTrimming.CharacterEllipsis; _you.LineHeight = 25;
        AutomationProperties.SetLiveSetting(_you, AutomationLiveSetting.Polite);
        words.Children.Add(_you);
        _answer = new SpokenCaption(p, 17) { TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 12, 0, 0), MaxLines = 3, TextTrimming = TextTrimming.CharacterEllipsis };
        words.Children.Add(_answer);
        middle.Children.Add(words);
        SetRow(middle, 1);
        layout.Children.Add(middle);
        SizeChanged += (_, e) =>
        {
            bool small = e.NewSize.Height < 660; if (small == _small) return; _small = small;
            _orb.Resize(small ? 95 : 170); words.Height = small ? 112 : 142; words.Margin = new Thickness(0, small ? 6 : 14, 0, 0); _you.FontSize = Skin.Fs(small ? 16 : 18); _you.LineHeight = small ? 22 : 25;
        };

        // The buttons, each with its label under it.
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0) };
        (GlassButton b, TextBlock l) Big(string glyph, string label, string name, bool danger, Action act)
        {
            var b = new GlassButton(glyph, null, danger: danger, circle: true, glyphSize: 19) { Width = 54, Height = 54, HorizontalAlignment = HorizontalAlignment.Center };
            if (!danger) { b.SetRest(p.Card); b.BorderBrush = p.Line; b.BorderThickness = new Thickness(1); b.SetForeground(p.Text); }
            b.ToolTip = name;
            AutomationProperties.SetName(b, name);
            b.Click += act;
            var l = Ui.Text(label, 12.5, p.SubText);
            l.HorizontalAlignment = HorizontalAlignment.Center;
            l.Margin = new Thickness(0, 6, 0, 0);
            var col = new StackPanel { Width = 84 };
            col.Children.Add(b);
            col.Children.Add(l);
            buttons.Children.Add(col);
            return (b, l);
        }
        (_mute, _muteLabel) = Big("sf:mic", "Mute", "Turn the microphone off (M)", false, () => MuteClicked?.Invoke());
        (_interrupt, _) = Big("sf:hand.raised", "Interrupt", "Interrupt (Space)", false, () => InterruptClicked?.Invoke());
        Big(Glyph.Keyboard, "Keyboard", "Type instead (K)", false, () => KeyboardClicked?.Invoke());
        Big(Glyph.Close, "End", "End voice chat (Esc)", true, () => EndClicked?.Invoke());
        SetRow(buttons, 2);
        layout.Children.Add(buttons);
        SetState(VoiceChatState.Starting, false);
    }

    public void SetState(VoiceChatState s, bool muted)
    {
        _orb.SetState(s, muted);
        bool deaf = muted && s == VoiceChatState.Listening;
        _status.Text = deaf ? "Microphone off" : s switch
        {
            VoiceChatState.Starting => "Starting…",
            VoiceChatState.Listening => "Listening…",
            VoiceChatState.Thinking => "Thinking…",
            VoiceChatState.Speaking => "Speaking",
            _ => "",
        };
        _hint.Text = deaf ? "Click Unmute to talk again."
            : s == VoiceChatState.Listening ? "Ask anything. Pause when you're done, or click the orb. Say “goodbye” to end."
            : s is VoiceChatState.Thinking or VoiceChatState.Speaking ? "Click the orb or press Space to interrupt."
            : "";
        _interrupt.IsEnabled = s is VoiceChatState.Thinking or VoiceChatState.Speaking;
        _mute.GlyphText = muted ? "sf:mic.slash" : "sf:mic";
        _muteLabel.Text = muted ? "Unmute" : "Mute";
        _mute.ToolTip = muted ? "Turn the microphone on (M)" : "Turn the microphone off (M)";
        AutomationProperties.SetName(_mute, (string)_mute.ToolTip!);
        _mute.SetRest(muted ? new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0x5A, 0x5F)) : _p.Card);
        if (s == VoiceChatState.Listening) _answer.Show(null);
    }

    public void SetLevel(double level) => _orb.SetLevel(level);

    /// <summary>What you're saying (live) or said.</summary>
    public void SetTranscript(string text, bool final)
    {
        // While it's spoken, the end is what matters.
        _you.Text = !final && text.Length > 150 ? "…" + text[^148..] : text;
        _you.Foreground = final ? _p.Text : _p.SubText;
    }

    public void SetAnswer(SpeechProgress? now)
    {
        if (now is { WordStart: >= 0 }) _orb.Pulse();
        if (now is not null || _answer.IsVisible) _answer.Show(now);
    }
}
