using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Arctolite.Platform;

namespace Arctolite.UI;

/// <summary>
/// A small glass panel that drops down from a top-bar button (sound, brightness). Tap outside or press Esc to close.
/// </summary>
public sealed class QuickFlyout : Grid
{
    readonly GlassPanel _panel = new() { CornerRadius = new CornerRadius(24), Padding = new Thickness(18, 16, 18, 16) };
    readonly ScaleTransform _scale = new(1, 1);
    Action? _onClose;

    public bool IsOpen => Visibility == Visibility.Visible;
    public FrameworkElement? Root { get; set; }

    public QuickFlyout()
    {
        Visibility = Visibility.Collapsed;
        Background = Brushes.Transparent;
        Focusable = true;
        _panel.Background = Theme.GlassStrong;
        _panel.BorderBrush = Theme.GlassStroke;
        _panel.BorderThickness = new Thickness(1);
        _panel.HorizontalAlignment = HorizontalAlignment.Left;
        _panel.VerticalAlignment = VerticalAlignment.Top;
        _panel.RenderTransform = _scale;
        Children.Add(_panel);
    }

    public void Show(FrameworkElement content, Rect anchor, double width, Action? onClose = null)
    {
        Close();
        _onClose = onClose;
        _panel.Child = content;
        _panel.Width = width;
        Anim.Set(this, OpacityProperty, 1);
        Visibility = Visibility.Visible;
        double hostW = Root?.ActualWidth ?? 1400;
        double x = Math.Clamp(anchor.X + anchor.Width / 2 - width / 2, 16, Math.Max(16, hostW - width - 16));
        _panel.Margin = new Thickness(x, anchor.Bottom + 10, 0, 0);
        _panel.RenderTransformOrigin = new Point(Math.Clamp((anchor.X + anchor.Width / 2 - x) / width, 0, 1), 0);
        Anim.Set(_scale, ScaleTransform.ScaleXProperty, 0.9);
        Anim.Set(_scale, ScaleTransform.ScaleYProperty, 0.9);
        Anim.Set(_panel, OpacityProperty, 0);
        Anim.Scale(_scale, 1, 280, Anim.Spring);
        Anim.Fade(_panel, 1, 140);
        Keyboard.Focus(this);
    }

    public void Close()
    {
        if (!IsOpen) return;
        var cb = _onClose;
        _onClose = null;
        Anim.FadeOut(this, 120);
        cb?.Invoke();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (e.OriginalSource == this) { e.Handled = true; Close(); }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape) { e.Handled = true; Close(); }
    }

    // ───────── shared bits ─────────

    static DockPanel Header(string title, TextBlock? right = null)
    {
        var d = new DockPanel { Margin = new Thickness(2, 0, 2, 10) };
        if (right is not null) { DockPanel.SetDock(right, Dock.Right); d.Children.Add(right); }
        d.Children.Add(Ui.Text(title, 17, Theme.Text, FontWeights.SemiBold));
        return d;
    }

    static WrapPanel Links(params (string glyph, string text, Action act)[] links)
    {
        var w = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        foreach (var (g, t, a) in links)
        {
            var b = new GlassButton(g, t, glyphSize: 13) { Margin = new Thickness(0, 0, 8, 0), MinHeight = 40 };
            b.Click += a;
            w.Children.Add(b);
        }
        return w;
    }

    static string Pct(double v) => Math.Round(v).ToString("0", CultureInfo.CurrentCulture) + "%";

    // ───────── sound ─────────

    /// <summary>Volume slider, mute, and the list of playback devices to switch between.</summary>
    internal static FrameworkElement SoundPanel(Action<string> openUri, Action<float?, bool> volumeChanged)
    {
        var root = new StackPanel();
        var pct = Ui.Text("", 14, Theme.SubText);
        root.Children.Add(Header("Sound", pct));

        var row = new DockPanel();
        var mute = new GlassButton(Glyph.Volume, null, circle: true, glyphSize: 18) { Margin = new Thickness(0, 0, 10, 0) };
        var cur = SystemVolume.Get();
        var slider = new GlassSlider(0, 100, (cur?.level ?? 0) * 100, 1);
        AutomationProperties.SetName(slider, "Volume");
        DockPanel.SetDock(mute, Dock.Left);
        row.Children.Add(mute);
        row.Children.Add(slider);
        root.Children.Add(row);

        void Show(float? level, bool muted)
        {
            pct.Text = level is null ? "No output" : muted ? "Muted" : Pct(level.Value * 100);
            mute.GlyphText = level is null || muted || level < 0.005f ? Glyph.Mute : Glyph.Volume;
            AutomationProperties.SetName(mute, muted ? "Unmute" : "Mute");
            volumeChanged(level, muted);
        }
        Show(cur?.level, cur?.muted ?? false);
        slider.ValueChanged += v => { SystemVolume.Set((float)(v / 100)); Show((float)(v / 100), false); };
        mute.Click += () =>
        {
            var now = SystemVolume.Get();
            if (now is null) return;
            SystemVolume.SetMute(!now.Value.muted);
            Show(now.Value.level, !now.Value.muted);
        };

        var outLabel = Ui.Text("Output", 13, Theme.SubText, FontWeights.SemiBold);
        outLabel.Margin = new Thickness(2, 14, 0, 6);
        root.Children.Add(outLabel);
        var devices = new StackPanel();
        root.Children.Add(devices);

        void Fill()
        {
            devices.Children.Clear();
            var list = AudioOutputs.List();
            if (list.Count == 0) devices.Children.Add(Ui.Text("No playback devices are connected.", 14, Theme.SubText, wrap: true));
            foreach (var d in list)
            {
                var glyph = d.Kind switch
                {
                    AudioOutputKind.Bluetooth => Glyph.Bluetooth,
                    AudioOutputKind.Headphones => "",
                    AudioOutputKind.Display => Glyph.Monitor,
                    _ => Glyph.Volume,
                };
                var b = new GlassButton(d.IsDefault ? Glyph.Check : glyph, d.Name, glyphSize: 15, accent: d.IsDefault)
                {
                    HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignmentLeft = true, Margin = new Thickness(0, 0, 0, 6),
                };
                AutomationProperties.SetName(b, d.Name + (d.IsDefault ? " (in use)" : ""));
                var id = d.Id;
                b.Click += () =>
                {
                    if (!AudioOutputs.SetDefault(id)) { openUri("ms-settings:sound"); return; }
                    Fill();
                    var v = SystemVolume.Get(); // each device has its own volume
                    slider.Value = (v?.level ?? 0) * 100;
                    Show(v?.level, v?.muted ?? false);
                };
                devices.Children.Add(b);
            }
        }
        Fill();
        root.Children.Add(Links(
            (Glyph.Bluetooth, "Connect Bluetooth", () => openUri("ms-settings:bluetooth")),
            (Glyph.Settings, "Sound settings", () => openUri("ms-settings:sound")),
            (Glyph.Volume, "App volumes", () => openUri("ms-settings:apps-volume"))));
        return root;
    }

    // ───────── brightness ─────────

    /// <summary>A slider for each screen Arctolite Launch can control (found in the background).</summary>
    internal static FrameworkElement BrightnessPanel(DisplayBrightness displays, Action<string> openUri)
    {
        var root = new StackPanel();
        root.Children.Add(Header("Brightness"));
        var body = new StackPanel();
        body.Children.Add(Ui.Text("Checking your screens…", 14, Theme.SubText));
        root.Children.Add(body);
        root.Children.Add(Links(
            (Glyph.Brightness, "Night light", () => openUri("ms-settings:nightlight")),
            (Glyph.Monitor, "Display settings", () => openUri("ms-settings:display"))));

        var dispatcher = root.Dispatcher;
        Task.Run(() => { try { return displays.Discover(); } catch { return new List<BrightnessTarget>(); } }).ContinueWith(t =>
        {
            body.Children.Clear();
            var targets = t.Result;
            if (targets.Count == 0)
            {
                body.Children.Add(Ui.Text("Brightness can't be changed for these screens from Windows. For an external monitor, turn on DDC/CI in the monitor's own menu.", 14, Theme.SubText, wrap: true));
                return;
            }
            foreach (var target in targets)
            {
                var head = new DockPanel { Margin = new Thickness(2, 6, 2, 0) };
                var val = Ui.Text(Pct(target.Percent), 13, Theme.SubText);
                DockPanel.SetDock(val, Dock.Right);
                head.Children.Add(val);
                head.Children.Add(Ui.Text(target.Name, 14, Theme.Text));
                var row = new DockPanel();
                var icon = Ui.Icon(Glyph.Brightness, 18, Theme.SubText);
                icon.Margin = new Thickness(4, 0, 10, 0);
                DockPanel.SetDock(icon, Dock.Left);
                row.Children.Add(icon);
                var s = new GlassSlider(0, 100, target.Percent, 1);
                AutomationProperties.SetName(s, target.Name + " brightness");
                var tt = target;
                s.ValueChanged += v => { val.Text = Pct(v); displays.Set(tt, (int)Math.Round(v)); };
                row.Children.Add(s);
                body.Children.Add(head);
                body.Children.Add(row);
            }
        }, TaskScheduler.FromCurrentSynchronizationContext());
        return root;
    }
}
