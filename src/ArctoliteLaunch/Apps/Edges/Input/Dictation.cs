using Arctolite.Core.Speech;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Arctolite.Core.Apps.AI;
using Arctolite.Core.Apps.Input;
using Arctolite.Services;
using Arctolite.UI.Apps.AI;

namespace Arctolite.UI.Apps.Edges.Input;

/// <summary>
/// Voice dictation into whatever text field has focus: a floating mic pill shows what's being heard live, and each
/// finished phrase is typed (with spoken punctuation and commands, <see cref="DictationComposer"/>). Stops after a
/// few seconds of silence, when the pill is tapped, or on "stop listening".
/// The speech engines are Arctolite AI's (UI/Apps/AI/VoiceInput.cs): Vosk on x64 (offline; the model is downloaded
/// once, the same files AI uses) or Windows' dictation (ARM64, or by choice; it needs Online speech recognition).
/// Their continuous listeners already end an utterance on a pause, which is exactly when dictation types it.
/// </summary>
internal static class DictationController
{
    static DictationPill? _pill;
    static IVoiceListener? _listener;
    static CancellationTokenSource? _cts;
    static DictationComposer _composer = new();
    static readonly DispatcherTimer Silence = new() { Interval = TimeSpan.FromMilliseconds(250) };
    static long _lastHeard;
    static bool _starting;

    public static bool Active => _listener is not null || _starting;
    public static event Action<bool>? ActiveChanged;

    static DictationController()
    {
        Silence.Tick += (_, _) => CheckSilence();
        // Settings › Privacy › Microphone switched off: stop listening at once.
        Arctolite.Core.Settings.MicrophoneGate.Changed += on => { if (!on && Active) _ = Stop(); };
    }

    public static Task Toggle(FocusedField? field = null) => Active ? Stop() : Start(field);

    /// <summary>
    /// The engine to use on this PC with these settings: Automatic follows the shared Speech recognition choice
    /// (Accurate by default); Vosk only exists for x64, sherpa-onnx for x64 and ARM64.
    /// </summary>
    public static SpeechEngine Engine => InputStore.S.Dictation.Engine switch
    {
        DictationEngine.Windows => SpeechEngine.Windows,
        DictationEngine.Vosk => SpeechRecognition.Resolve(SpeechEngine.Fast),
        DictationEngine.Accurate => SpeechRecognition.Resolve(SpeechEngine.Accurate),
        _ => SpeechRecognition.Effective,
    };

    public static async Task Start(FocusedField? field = null)
    {
        if (Active) return;
        field ??= FocusTracker.Instance.Current;
        _pill ??= new DictationPill();
        _pill.PlaceNear(field?.BoundsPx);
        if (field?.Kind == TextFieldKind.Password) { _pill.Message("Dictation doesn't type into password boxes."); return; }
        if (!Arctolite.Core.Settings.MicrophoneGate.Enabled) { _pill.Message(Arctolite.Core.Settings.MicrophoneGate.OffDetail); return; }
        if (!InputNative.HasMicrophone) { _pill.Message("No microphone found."); return; }
        _starting = true;
        ActiveChanged?.Invoke(true);
        var cts = _cts = new CancellationTokenSource();
        try
        {
            var engine = Engine;
            if (!SpeechRecognition.Ready(engine))
            {
                _pill.Status("Getting speech recognition ready…", $"A one-time download ({SpeechRecognition.DownloadSize(engine) / 1_000_000} MB), then it works offline.");
                var progress = new Progress<DownloadProgress>(p => _pill?.Status("Downloading speech recognition…", p.Total > 0 ? $"{p.Done * 100 / p.Total}%" : ""));
                await SpeechRecognition.EnsureAsync(engine, progress, cts.Token);
            }
            _composer = new DictationComposer
            {
                VoiceCommands = InputStore.S.Dictation.VoiceCommands,
                CapitalizeSentences = InputStore.S.Dictation.CapitalizeSentences,
            };
            _composer.Begin(field?.Value);
            IVoiceListener l = SpeechRecognition.MakeListener(engine, new VadSettings { SilenceMs = 800, NoSpeechTimeoutMs = 0, MaxUtteranceMs = 30_000 }, 800);
            var ui = Application.Current.Dispatcher;
            l.Partial += t => ui.BeginInvoke(() => { if (ReferenceEquals(l, _listener) && t.Length > 0) { _lastHeard = Environment.TickCount64; _pill?.Heard(_composer.Preview(t)); } });
            l.SpeechStarted += () => ui.BeginInvoke(() => _lastHeard = Environment.TickCount64);
            l.Level += v => ui.BeginInvoke(() => _pill?.Level(v));
            l.Utterance += t => ui.BeginInvoke(() => { if (ReferenceEquals(l, _listener)) Apply(t); });
            l.Failed += m => ui.BeginInvoke(() => { _pill?.Message(m); _ = Stop(keepMessage: true); });
            _listener = l;
            await l.StartAsync(cts.Token);
            _starting = false;
            _lastHeard = Environment.TickCount64;
            _pill.Listening(SpeechRecognition.Where(engine));
            Silence.Start();
        }
        catch (OperationCanceledException) { await Cleanup(); }
        catch (Exception ex)
        {
            Log.Warn("Dictation: " + ex.Message);
            await Cleanup();
            _pill?.Message(ex.Message.Length > 0 ? ex.Message : "Dictation couldn't start.");
        }
    }

    static void Apply(string heard)
    {
        _lastHeard = Environment.TickCount64;
        foreach (var op in _composer.Utterance(heard))
        {
            switch (op)
            {
                case DictationOp.Type t: KeyInjector.Type(t.Text); break;
                case DictationOp.Enter: KeyInjector.Press(KeyInjector.VK_RETURN); break;
                case DictationOp.Tab: KeyInjector.Press(KeyInjector.VK_TAB); break;
                case DictationOp.Backspace b: KeyInjector.Press(KeyInjector.VK_BACK, Mods.None, b.Count); break;
                case DictationOp.Stop: _ = Stop(); return;
            }
        }
        _pill?.Heard("");
    }

    static void CheckSilence()
    {
        int secs = InputStore.S.Dictation.StopAfterSilenceSeconds;
        if (_listener is null || secs <= 0) return;
        if (Environment.TickCount64 - _lastHeard > secs * 1000L) _ = Stop();
    }

    /// <summary>Stops: what was being said is finished and typed first.</summary>
    public static async Task Stop(bool keepMessage = false)
    {
        Silence.Stop();
        _cts?.Cancel();
        var l = _listener;
        if (l is not null)
        {
            try { l.EndUtteranceNow(); await Task.Delay(450); } catch { }
        }
        await Cleanup();
        if (!keepMessage) _pill?.Hide();
    }

    static async Task Cleanup()
    {
        var l = _listener;
        _listener = null;
        _starting = false;
        if (l is not null) { try { await l.StopAsync(); } catch { } l.Dispose(); }
        ActiveChanged?.Invoke(false);
    }
}

/// <summary>The floating dictation pill: a mic that pulses with your voice, what's heard so far, and a stop button.
/// Tap anywhere on it to stop.</summary>
internal sealed class DictationPill : NoActivateWindow
{
    readonly Border _card = new() { CornerRadius = new CornerRadius(28), Padding = new Thickness(10, 6, 10, 6), BorderThickness = new Thickness(1) };
    readonly Ellipse _ring = new() { Width = 40, Height = 40, Fill = Theme.AccentBrush };
    readonly ScaleTransform _ringScale = new(1, 1);
    readonly TextBlock _title = new() { FontSize = 12, FontWeight = FontWeights.SemiBold };
    readonly TextBlock _text = new() { FontSize = 15, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly DispatcherTimer _hide = new() { Interval = TimeSpan.FromSeconds(4) };

    public DictationPill() : base(framed: true)
    {
        Title = "Arctolite Dictation";
        AutomationProperties.SetName(this, "Dictation");
        Width = 400; Height = 64;
        _card.BorderBrush = LiquidBrushes.Rim;
        var row = new DockPanel();
        var mic = new Grid { Width = 44, Height = 44, Margin = new Thickness(0, 0, 10, 0) };
        _ring.RenderTransformOrigin = new Point(0.5, 0.5);
        _ring.RenderTransform = _ringScale;
        mic.Children.Add(_ring);
        mic.Children.Add(Ui.Icon("", 18, Theme.OnAccent));
        ((TextBlock)mic.Children[1]).HorizontalAlignment = HorizontalAlignment.Center;
        ((TextBlock)mic.Children[1]).VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(mic, Dock.Left);
        row.Children.Add(mic);
        var stop = new Border { Width = 40, Height = 40, CornerRadius = new CornerRadius(20), Background = Theme.GlassFill, Margin = new Thickness(8, 0, 0, 0) };
        stop.Child = Ui.Icon("", 14);
        ((TextBlock)stop.Child).HorizontalAlignment = HorizontalAlignment.Center;
        ((TextBlock)stop.Child).VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetName(stop, "Stop dictation");
        DockPanel.SetDock(stop, Dock.Right);
        row.Children.Add(stop);
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(_title);
        texts.Children.Add(_text);
        row.Children.Add(texts);
        _card.Child = row;
        Content = _card;
        _hide.Tick += (_, _) => { _hide.Stop(); Hide(); };
        // Tap anywhere: stop (or dismiss a message).
        MouseLeftButtonUp += (_, _) => { if (DictationController.Active) _ = DictationController.Stop(); else Hide(); };
        TouchUp += (_, e) => { e.Handled = true; if (DictationController.Active) _ = DictationController.Stop(); else Hide(); };
        Paint();
    }

    protected override void GlassChanged() => Paint();

    void Paint()
    {
        _card.Background = CardTint();
        _title.Foreground = Theme.SubText;
        _text.Foreground = Theme.Text;
    }

    /// <summary>Below the field (or above it near the bottom), else the bottom middle of the screen above the keyboard.</summary>
    public void PlaceNear(Rect? fieldPx)
    {
        var (_, work, scale) = InputNative.TargetMonitor(fieldPx);
        int w = (int)(400 * scale), h = (int)(64 * scale), gap = (int)(8 * scale);
        int x, y;
        if (fieldPx is { IsEmpty: false } f)
        {
            x = (int)f.X;
            y = (int)f.Bottom + gap;
            if (y + h > work.Bottom) y = (int)f.Y - h - gap;
        }
        else
        {
            x = work.Left + (work.W - w) / 2;
            y = work.Bottom - h - (int)(40 * scale);
            if (KeyboardWindow.IsShown) y = KeyboardWindow.Instance.RectPx.Top - h - gap;
        }
        x = Math.Clamp(x, work.Left, Math.Max(work.Left, work.Right - w));
        y = Math.Clamp(y, work.Top, Math.Max(work.Top, work.Bottom - h));
        PlacePx(x, y, w, h);
    }

    public void Status(string title, string text)
    {
        _hide.Stop();
        _title.Text = title;
        _text.Text = text;
        _ring.Fill = Theme.GlassFill;
        ShowQuietly();
    }

    public void Listening(string engine)
    {
        _hide.Stop();
        _title.Text = "Listening · " + engine;
        _text.Text = "Speak — say “comma”, “period” or “new line” for punctuation";
        _ring.Fill = new SolidColorBrush(Color.FromRgb(0xFF, 0x45, 0x3A));
        ShowQuietly();
    }

    public void Heard(string preview)
    {
        if (preview.Length == 0) { _text.Text = "…"; return; }
        _text.Text = preview.Length > 60 ? "…" + preview[^60..] : preview;
    }

    public void Level(double v)
    {
        double s = 1 + Math.Clamp(v, 0, 1) * 0.35;
        _ringScale.ScaleX = _ringScale.ScaleY = s;
    }

    public void Message(string text)
    {
        _title.Text = "Dictation";
        _text.Text = text;
        _ring.Fill = Theme.GlassFill;
        ShowQuietly();
        _hide.Stop();
        _hide.Start();
    }
}
