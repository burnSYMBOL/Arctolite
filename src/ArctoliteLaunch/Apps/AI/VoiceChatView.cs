using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using Arctolite.Core.Apps.AI;

namespace Arctolite.UI.Apps.AI;

/// <summary>Where voice chat is in its loop.</summary>
internal enum VoiceChatState { Off, Starting, Listening, Thinking, Speaking }

/// <summary>
/// The sentence being read aloud, with the word being said picked out in the accent colour (when the voice reports
/// words; otherwise the whole sentence is shown as current). Used under an answer and in voice chat.
/// </summary>
internal sealed class SpokenCaption : TextBlock
{
    readonly AppPalette _p;
    SpeechProgress? _shown;

    public SpokenCaption(AppPalette p, double size = 15)
    {
        _p = p;
        TextWrapping = TextWrapping.Wrap;
        FontFamily = Theme.UiFont;
        FontSize = Theme.Fs(size);
        Foreground = p.SubText;
        LineHeight = Theme.Fs(size) * 1.45;
        LineStackingStrategy = LineStackingStrategy.MaxHeight;
        AutomationProperties.SetName(this, "Reading aloud");
    }

    public void Show(SpeechProgress? now)
    {
        if (now == _shown) return;
        _shown = now;
        Inlines.Clear();
        if (now is null) { Visibility = Visibility.Collapsed; return; }
        Visibility = Visibility.Visible;
        var t = now.Sentence.Text;
        int ws = now.WordStart, wl = now.WordLength;
        if (ws < 0 || ws >= t.Length || wl <= 0)
        {
            Inlines.Add(new Run(t) { Foreground = _p.Text });
        }
        else
        {
            wl = Math.Min(wl, t.Length - ws);
            Inlines.Add(new Run(t[..ws]) { Foreground = _p.Text });
            Inlines.Add(new Run(t.Substring(ws, wl))
            {
                Foreground = _p.AccentText, FontWeight = FontWeights.SemiBold,
                Background = Theme.AccentSoft,
            });
            Inlines.Add(new Run(t[(ws + wl)..]) { Foreground = _p.SubText });
        }
        // Screen readers get the sentence once, not every word.
        if (_lastAnnounced != now.Sentence.Index) { _lastAnnounced = now.Sentence.Index; AutomationProperties.SetName(this, "Reading: " + t); }
    }

    int _lastAnnounced = -1;
}

/// <summary>
/// The voice chat orb: a glowing accent sphere that swells with the microphone level while listening, breathes while
/// thinking and pulses with the words while speaking. Animates only while it's on screen (and not at all with
/// reduced motion: then it just changes brightness).
/// </summary>
internal sealed class VoiceOrb : Grid
{
    readonly ScaleTransform _scale = new(1, 1);
    readonly ScaleTransform _haloScale = new(1, 1);
    readonly RotateTransform _spin = new();
    readonly Ellipse _halo, _body, _ring;
    double _level, _shown, _pulse;
    VoiceChatState _state = VoiceChatState.Starting;
    bool _muted, _running;
    readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();

    public VoiceOrb(double size)
    {
        Width = Height = size * 1.6;
        var a = Theme.Accent;
        Color Shade(double f) => Color.FromRgb((byte)(a.R * f), (byte)(a.G * f), (byte)(a.B * f));
        Color Light(double f) => Color.FromRgb((byte)(a.R + (255 - a.R) * f), (byte)(a.G + (255 - a.G) * f), (byte)(a.B + (255 - a.B) * f));

        _halo = new Ellipse
        {
            Width = size * 1.5, Height = size * 1.5, IsHitTestVisible = false, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = _haloScale,
        };
        // The halo follows the live accent (it moves with the accent animation).
        _halo.Fill = AccentFx.Radial(_halo, FxMode.Solid, new[] { (0.35, (byte)0x70), (1.0, (byte)0x00) });
        _ring = new Ellipse
        {
            Width = size * 1.12, Height = size * 1.12, StrokeThickness = 3, IsHitTestVisible = false, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = _spin,
            Stroke = new LinearGradientBrush(new GradientStopCollection { new(Color.FromArgb(0xD0, Light(0.4).R, Light(0.4).G, Light(0.4).B), 0), new(Color.FromArgb(0, a.R, a.G, a.B), 0.6) }, 45),
            Opacity = 0,
        };
        _body = new Ellipse
        {
            Width = size, Height = size,
            Fill = new RadialGradientBrush(new GradientStopCollection { new(Light(0.55), 0), new(a, 0.55), new(Shade(0.55), 1) }) { GradientOrigin = new Point(0.35, 0.3), Center = new Point(0.45, 0.4), RadiusX = 0.65, RadiusY = 0.65 },
            Effect = Anim.LowPower ? null : new DropShadowEffect { BlurRadius = 50, ShadowDepth = 0, Color = a, Opacity = 0.7, RenderingBias = RenderingBias.Performance },
        };
        var sheen = new Ellipse
        {
            Width = size * 0.62, Height = size * 0.36, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, size * 0.1, 0, 0),
            Fill = new LinearGradientBrush(Color.FromArgb(0x90, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90),
        };
        var core = new Grid { Width = size, Height = size, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = _scale };
        core.Children.Add(_body);
        core.Children.Add(sheen);
        Children.Add(_halo);
        Children.Add(_ring);
        Children.Add(core);
        // 3.17: runs while loaded, visible and its window can be seen (minimised, covered, other desktop: still).
        Seen.PresenceWatch.Attach(this, Run);
    }

    public void SetLevel(double level) => _level = Math.Clamp(level, 0, 1);
    /// <summary>A word was said (speaking pulse).</summary>
    public void Pulse() => _pulse = 1;

    public void SetState(VoiceChatState s, bool muted)
    {
        _state = s;
        _muted = muted;
        if (Anim.Reduced || !Anim.Enabled)
        {
            Opacity = muted ? 0.45 : s == VoiceChatState.Listening ? 1 : 0.8;
            _ring.Opacity = s == VoiceChatState.Thinking ? 1 : 0;
        }
    }

    void Run(bool on)
    {
        if (on == _running) return;
        if (on && (Anim.Reduced || !Anim.Enabled)) return;
        _running = on;
        if (on) CompositionTarget.Rendering += Tick;
        else CompositionTarget.Rendering -= Tick;
    }

    void Tick(object? sender, EventArgs e)
    {
        double t = _clock.Elapsed.TotalSeconds;
        double target;
        switch (_state)
        {
            case VoiceChatState.Listening:
                target = _muted ? 0 : _level;
                _shown += (target - _shown) * (target > _shown ? 0.35 : 0.12);
                Set(1 + _shown * 0.32, 1 + _shown * 0.6, _muted ? 0.45 : 1, 0);
                break;
            case VoiceChatState.Thinking:
                double breathe = (Math.Sin(t * 2.4) + 1) / 2;
                Set(0.94 + breathe * 0.05, 1 + breathe * 0.12, 0.85, 1);
                _spin.Angle = t * 160 % 360;
                break;
            case VoiceChatState.Speaking:
                _pulse *= 0.9;
                double wave = (Math.Sin(t * 7) + 1) / 2 * 0.04;
                Set(1 + wave + _pulse * 0.08, 1.05 + _pulse * 0.25 + wave, 1, 0);
                break;
            default:
                Set(0.92, 0.9, 0.6, 0.6);
                _spin.Angle = t * 120 % 360;
                break;
        }
    }

    void Set(double scale, double halo, double opacity, double ring)
    {
        _scale.ScaleX = _scale.ScaleY = scale;
        _haloScale.ScaleX = _haloScale.ScaleY = halo;
        Opacity += (opacity - Opacity) * 0.2;
        _ring.Opacity += (ring - _ring.Opacity) * 0.15;
    }
}

/// <summary>
/// Voice chat: a full-window glass layer over the AI window. The orb in the middle (tap it to interrupt, or to say
/// you're done talking), what you're saying as you say it, the answer's sentence being read, and four big buttons:
/// mute, interrupt, keyboard and end.
/// </summary>
internal sealed class VoiceChatOverlay : Grid
{
    readonly AppPalette _p;
    readonly VoiceOrb _orb;
    readonly TextBlock _status, _you, _hint;
    readonly SpokenCaption _answer;
    readonly GlassButton _mute, _interrupt, _keyboard, _end;
    readonly TextBlock _muteLabel;
    VoiceChatState _state = VoiceChatState.Starting;
    bool _muted;

    public event Action? OrbTapped, MuteClicked, InterruptClicked, KeyboardClicked, EndClicked;

    public VoiceChatOverlay(AppPalette p, Window window, bool web)
    {
        _p = p;
        Focusable = true;
        FocusVisualStyle = null;
        var bg = p.Background.Color;
        var a = Theme.Accent;
        Background = new SolidColorBrush(Color.FromArgb(0xF2, bg.R, bg.G, bg.B));
        // A soft accent glow behind the orb: the "glass" lit from inside.
        var glow = new Border { IsHitTestVisible = false };
        var glowBrush = AccentFx.Radial(glow, FxMode.Solid, new[] { (0.0, p.IsLight ? (byte)0x30 : (byte)0x40), (1.0, (byte)0x00) });
        glowBrush.RadiusX = 0.6; glowBrush.RadiusY = 0.5; glowBrush.Center = new Point(0.5, 0.42); glowBrush.GradientOrigin = new Point(0.5, 0.42);
        glow.Background = glowBrush;
        Children.Add(glow);
        AutomationProperties.SetName(this, "Voice chat");

        var layout = new Grid { Margin = new Thickness(24, 0, 24, 24) };
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(64) });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Children.Add(layout);

        // Top strip: drag the window by it; a note of how questions are answered.
        var top = new DockPanel { Background = Brushes.Transparent };
        var mode = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        mode.Children.Add(Ui.Icon(web ? Glyph.Globe : Glyph.Lock, 15, p.SubText));
        var modeText = Ui.Text(web ? "Voice chat · answers search the web" : "Voice chat · answered on this PC", 14, p.SubText, FontWeights.SemiBold);
        modeText.Margin = new Thickness(8, 0, 0, 0);
        mode.Children.Add(modeText);
        top.Children.Add(mode);
        WindowButtons.EnableDrag(top, window, () => window is AppWindow w && !w.IsFullScreen);
        layout.Children.Add(top);

        // The orb, the status under it, and the words.
        var middle = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 760 };
        _orb = new VoiceOrb(190) { HorizontalAlignment = HorizontalAlignment.Center, Cursor = Cursors.Hand };
        var orbButton = new Border { Child = _orb, Background = Brushes.Transparent, Focusable = true, FocusVisualStyle = null, HorizontalAlignment = HorizontalAlignment.Center, Cursor = Cursors.Hand };
        orbButton.MouseLeftButtonUp += (_, e) => { e.Handled = true; OrbTapped?.Invoke(); };
        orbButton.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space) { e.Handled = true; OrbTapped?.Invoke(); } };
        AutomationProperties.SetName(orbButton, "Voice orb: tap to interrupt or to finish speaking");
        middle.Children.Add(orbButton);
        _status = Ui.Text("Starting…", 22, p.Text, FontWeights.SemiBold);
        _status.FontFamily = Theme.DisplayFont;
        _status.HorizontalAlignment = HorizontalAlignment.Center;
        _status.Margin = new Thickness(0, 6, 0, 4);
        AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Assertive);
        middle.Children.Add(_status);
        _hint = Ui.Text("", 14, p.SubText, wrap: true);
        _hint.TextAlignment = TextAlignment.Center;
        _hint.HorizontalAlignment = HorizontalAlignment.Center;
        middle.Children.Add(_hint);
        _you = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, FontFamily = Theme.UiFont, FontSize = Theme.Fs(19), Foreground = p.Text,
            Margin = new Thickness(0, 22, 0, 0), MaxHeight = Theme.Fs(19) * 4.5, TextTrimming = TextTrimming.CharacterEllipsis,
        };
        AutomationProperties.SetLiveSetting(_you, AutomationLiveSetting.Polite);
        middle.Children.Add(_you);
        _answer = new SpokenCaption(p, 19) { TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 16, 0, 0), Visibility = Visibility.Collapsed };
        AutomationProperties.SetLiveSetting(_answer, AutomationLiveSetting.Polite);
        middle.Children.Add(_answer);
        Grid.SetRow(middle, 1);
        layout.Children.Add(middle);

        // The buttons, big enough for a thumb, each with its label under it.
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 12, 0, 0) };
        (GlassButton b, TextBlock l) Big(string glyph, string label, string name, bool danger, Action act)
        {
            var b = new GlassButton(glyph, null, danger: danger, circle: true, glyphSize: 24) { Width = 72, Height = 72, MinWidth = 72, MinHeight = 72, CornerRadius = new CornerRadius(36) };
            if (!danger) { b.SetRest(p.Card); b.BorderBrush = p.Line; b.SetForeground(p.Text); }
            b.ToolTip = name;
            AutomationProperties.SetName(b, name);
            b.Click += act;
            var l = Ui.Text(label, 13, p.SubText);
            l.HorizontalAlignment = HorizontalAlignment.Center;
            l.Margin = new Thickness(0, 8, 0, 0);
            var col = new StackPanel { Margin = new Thickness(14, 0, 14, 0) };
            col.Children.Add(b);
            col.Children.Add(l);
            buttons.Children.Add(col);
            return (b, l);
        }
        (_mute, _muteLabel) = Big("", "Mute", "Mute the microphone (M)", false, () => MuteClicked?.Invoke());
        (_interrupt, _) = Big("", "Interrupt", "Interrupt (Space)", false, () => InterruptClicked?.Invoke());
        (_keyboard, _) = Big(Glyph.Keyboard, "Keyboard", "Switch to the keyboard (K)", false, () => KeyboardClicked?.Invoke());
        (_end, _) = Big("", "End", "End voice chat (Esc)", true, () => EndClicked?.Invoke());
        Grid.SetRow(buttons, 3);
        layout.Children.Add(buttons);
        SetState(VoiceChatState.Starting, false);
    }

    public VoiceChatState State => _state;

    public void SetState(VoiceChatState s, bool muted)
    {
        _state = s;
        _muted = muted;
        _orb.SetState(s, muted);
        var text = muted ? "Microphone off" : s switch
        {
            VoiceChatState.Starting => "Starting…",
            VoiceChatState.Listening => "Listening…",
            VoiceChatState.Thinking => "Thinking…",
            VoiceChatState.Speaking => "Speaking",
            _ => "",
        };
        if (_status.Text != text) Ui.Announce(_status, _status.Text = text);
        _hint.Text = muted ? "Tap Mute again to talk."
            : s == VoiceChatState.Listening ? "Ask anything. Pause when you're done, or tap the orb. Say \"goodbye\" to end."
            : s is VoiceChatState.Thinking or VoiceChatState.Speaking ? "Tap the orb or press Space to interrupt."
            : "";
        _interrupt.IsEnabled = s is VoiceChatState.Thinking or VoiceChatState.Speaking;
        _mute.GlyphText = muted ? "" : "";
        _muteLabel.Text = muted ? "Unmute" : "Mute";
        AutomationProperties.SetName(_mute, muted ? "Unmute the microphone (M)" : "Mute the microphone (M)");
        AutomationProperties.SetItemStatus(_mute, muted ? "Muted" : "On");
        _mute.SetRest(muted ? new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0x5A, 0x5F)) : _p.Card);
        if (s == VoiceChatState.Listening) _answer.Show(null);
    }

    public void SetLevel(double level) => _orb.SetLevel(level);

    /// <summary>What you're saying (live) or said.</summary>
    public void SetTranscript(string text, bool final)
    {
        _you.Text = text;
        _you.Foreground = final ? _p.Text : _p.SubText;
        _you.FontStyle = final ? FontStyles.Normal : FontStyles.Italic;
    }

    public void SetAnswer(SpeechProgress? now)
    {
        if (now is not null && now.WordStart >= 0) _orb.Pulse();
        _answer.Show(now);
    }

    public void ShowMessage(string text) => _hint.Text = text;

    public void FocusOrb() => Dispatcher.BeginInvoke(() => { Focus(); Keyboard.Focus(this); }, System.Windows.Threading.DispatcherPriority.Input);
}
