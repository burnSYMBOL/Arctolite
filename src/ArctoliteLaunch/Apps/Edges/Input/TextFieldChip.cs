using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Arctolite.Core.Apps.Input;

namespace Arctolite.UI.Apps.Edges.Input;

/// <summary>
/// The text-field helper: a small chip beside the focused text field with 🎤 (dictate into it) and ✍
/// (handwrite into it) — any app, including web inputs such as YouTube's search box in Edge, Chrome or Arctolite
/// Browser. It follows focus through <see cref="FocusTracker"/>, never takes focus, and doesn't flicker: when it shows
/// and hides is decided by <see cref="FieldPresence"/> (a short settle delay, moves between fields instead of hiding,
/// hides while you type on a hardware keyboard), and small layout jitter doesn't move it.
/// </summary>
internal sealed class TextFieldChip : NoActivateWindow
{
    static TextFieldChip? _instance;
    static readonly FieldPresence Presence = new();
    static System.Windows.Threading.DispatcherTimer? _tick;
    static bool _running;
    static Box? _lastBox;

    readonly Border _card = new() { CornerRadius = new CornerRadius(18), Padding = new Thickness(3), BorderThickness = new Thickness(1) };
    readonly StackPanel _row = new() { Orientation = Orientation.Horizontal };
    readonly Border _mic, _pen;

    const double ChipH = 40, Btn = 34;

    public static void Start()
    {
        if (_running) return;
        _running = true;
        FocusTracker.Instance.Use(typeof(TextFieldChip));
        HardwareKeyboardMonitor.Instance.Use(typeof(TextFieldChip));
        FocusTracker.Instance.FocusChanged += OnFocus;
        FocusTracker.Instance.BoundsChanged += OnBounds;
        HardwareKeyboardMonitor.Instance.KeyTyped += OnHardwareKey;
        DictationController.ActiveChanged += OnDictation;
        // 3.19: a one-shot timer armed only while a show/hide delay is running (it used to tick every 60 ms for as long
        // as the helper was on, focus or not).
        _tick = new System.Windows.Threading.DispatcherTimer();
        _tick.Tick += (_, _) => { _tick!.Stop(); Update(); };
        OnFocus(FocusTracker.Instance.Current);
    }

    public static void Stop()
    {
        if (!_running) return;
        _running = false;
        FocusTracker.Instance.FocusChanged -= OnFocus;
        FocusTracker.Instance.BoundsChanged -= OnBounds;
        HardwareKeyboardMonitor.Instance.KeyTyped -= OnHardwareKey;
        DictationController.ActiveChanged -= OnDictation;
        FocusTracker.Instance.Release(typeof(TextFieldChip));
        HardwareKeyboardMonitor.Instance.Release(typeof(TextFieldChip));
        _tick?.Stop();
        _instance?.Hide();
    }

    static void OnFocus(FocusedField? f)
    {
        bool usable = f is not null && (f.Kind == TextFieldKind.Text || InputStore.S.Helper.InPasswordFields);
        Presence.HideOnHardwareTyping = InputStore.S.Helper.HideWhileTyping;
        Presence.Focus(usable ? f!.Id : null, Environment.TickCount64);
        Update();
    }

    static void OnBounds(FocusedField f) { if (_instance is { IsVisible: true }) Position(f, force: false); }

    static void OnHardwareKey() { Presence.HardwareKey(); Update(); }

    static void OnDictation(bool on) { if (_instance is not null) _instance._mic.Background = on ? new SolidColorBrush(Color.FromRgb(0xFF, 0x45, 0x3A)) : Brushes.Transparent; }

    static void Update()
    {
        bool changed = Presence.Tick(Environment.TickCount64);
        ArmDelay();
        var f = FocusTracker.Instance.Current;
        if (!Presence.Visible || f is null || Presence.ShownFor != f.Id)
        {
            if (!Presence.Visible && _instance is { IsVisible: true }) { _instance.Hide(); _lastBox = null; }
            return;
        }
        if (!changed && _instance is { IsVisible: true }) return;
        _instance ??= new TextFieldChip();
        _instance.Refresh(f);
        Position(f, force: true);
        _instance.ShowQuietly();
    }

    /// <summary>Wakes up when the next show/hide delay runs out (nothing pending: no timer).</summary>
    static void ArmDelay()
    {
        var t = _tick;
        if (t is null || !_running) return;
        if (Presence.NextChangeAt is not { } due) { t.Stop(); return; }
        long wait = Math.Max(10, due - Environment.TickCount64 + 5);
        t.Stop();
        t.Interval = TimeSpan.FromMilliseconds(wait);
        t.Start();
    }

    static void Position(FocusedField f, bool force)
    {
        var w = _instance;
        if (w is null) return;
        var (_, work, scale) = InputNative.TargetMonitor(f.BoundsPx);
        int buttons = (InputStore.S.Helper.ShowMic && f.Kind == TextFieldKind.Text ? 1 : 0) + (InputStore.S.Helper.ShowHandwriting ? 1 : 0);
        double chipW = (Btn * Math.Max(1, buttons) + 8 + (buttons - 1) * 2) * scale, chipH = ChipH * scale;
        var field = new Box(f.BoundsPx.X, f.BoundsPx.Y, f.BoundsPx.Width, f.BoundsPx.Height);
        var area = new Box(work.Left, work.Top, work.W, work.H);
        var place = ChipPlacement.Place(field, area, chipW, chipH);
        if (place is not { } p) { w.Hide(); _lastBox = null; return; }
        if (!force && _lastBox is { } last && !ChipPlacement.ShouldMove(last, p)) return;
        _lastBox = p;
        w.PlacePx((int)p.X, (int)p.Y, (int)p.W, (int)p.H);
    }

    TextFieldChip() : base(framed: true)
    {
        Title = "Arctolite text field helper";
        AutomationProperties.SetName(this, "Text field helper");
        _card.BorderBrush = LiquidBrushes.Rim;
        _mic = Button("", "Dictate into this field", () => _ = DictationController.Toggle(FocusTracker.Instance.Current));
        _pen = Button("", "Handwrite into this field", () => HandwritingWindow.Toggle(FocusTracker.Instance.Current));
        _row.Children.Add(_mic);
        _row.Children.Add(_pen);
        _card.Child = _row;
        Content = _card;
        Paint();
    }

    protected override void GlassChanged() => Paint();

    void Paint() => _card.Background = CardTint();

    Border Button(string glyph, string name, Action act)
    {
        var icon = Ui.Icon(glyph, 15);
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        icon.VerticalAlignment = VerticalAlignment.Center;
        var b = new Border { Width = Btn, Height = Btn, CornerRadius = new CornerRadius(Btn / 2), Background = Brushes.Transparent, Child = icon, Cursor = Cursors.Hand, ToolTip = name, Margin = new Thickness(1, 0, 1, 0) };
        AutomationProperties.SetName(b, name);
        b.MouseEnter += (_, _) => { if (b.Background == Brushes.Transparent) b.Background = Theme.Hover; };
        b.MouseLeave += (_, _) => { if (b.Background == Theme.Hover) b.Background = Brushes.Transparent; };
        b.MouseLeftButtonUp += (_, e) => { if (Ui.FromTouch(e)) return; e.Handled = true; act(); };
        b.TouchDown += (_, e) => e.Handled = true;
        b.TouchUp += (_, e) => { e.Handled = true; act(); };
        return b;
    }

    void Refresh(FocusedField f)
    {
        _mic.Visibility = InputStore.S.Helper.ShowMic && f.Kind == TextFieldKind.Text ? Visibility.Visible : Visibility.Collapsed;
        _pen.Visibility = InputStore.S.Helper.ShowHandwriting ? Visibility.Visible : Visibility.Collapsed;
    }
}
