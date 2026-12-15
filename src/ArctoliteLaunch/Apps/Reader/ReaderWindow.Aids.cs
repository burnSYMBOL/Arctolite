using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Arctolite.Core.Apps.Reader;
using Arctolite.Services;
using Arctolite.UI.Apps.Music;

namespace Arctolite.UI.Apps.Reader;

/// <summary>A book view that can scroll by itself (ePub/text in the scroll layout, PDFs in the scrolling column).</summary>
public interface IAutoScroll
{
    event Action? AutoChanged;
    bool AutoScrolling { get; }
    bool AutoPaused { get; }
    double AutoSpeed { get; }
    void SetAuto(bool on, double speed, bool paused);
}

/// <summary>Reading aids: auto-scroll, and the screen's own brightness and warmth.</summary>
public sealed partial class ReaderWindow
{
    Border? _dim, _warm, _autoBar;
    GlassSlider? _autoSlider;
    GlassButton? _autoPause;
    TextBlock? _autoLabel;
    /// <summary>Auto-scroll switched the book to the scrolling layout; the page layout comes back when it stops.</summary>
    bool _autoRestorePaged;

    IAutoScroll? Auto => _view as IAutoScroll;

    /// <summary>The dimming and warm layers over the page (they never take taps).</summary>
    void BuildTintLayers()
    {
        _dim = new Border { Background = new SolidColorBrush(Colors.Black), IsHitTestVisible = false, Opacity = 0 };
        _warm = new Border { IsHitTestVisible = false, Opacity = 0 };
        _readHost.Children.Add(_warm);
        _readHost.Children.Add(_dim);
        ApplyTint();
    }

    void ApplyTint()
    {
        if (_dim is not null) _dim.Opacity = ScreenTint.DimOpacity(_s.Brightness);
        if (_warm is not null)
        {
            var (r, g, b, o) = ScreenTint.Warm(_s.Warmth);
            _warm.Background = new SolidColorBrush(Color.FromRgb(r, g, b));
            _warm.Opacity = o;
        }
    }

    /// <summary>The Appearance panel's brightness and warmth sliders, and auto-scroll.</summary>
    void ReadingAidOptions(StackPanel s, Action<bool?> done)
    {
        s.Children.Add(Label("Brightness"));
        var bright = new GlassSlider(0.2, 1, Math.Clamp(_s.Brightness, 0.2, 1), 0.01);
        AutomationProperties.SetName(bright, "Brightness");
        bright.ValueChanged += v => { _s.Brightness = v; ApplyTint(); };
        bright.Committed += _ => SaveSoon();
        s.Children.Add(bright);
        s.Children.Add(Label("Warmth"));
        var warm = new GlassSlider(0, 1, Math.Clamp(_s.Warmth, 0, 1), 0.01);
        AutomationProperties.SetName(warm, "Warmth");
        warm.ValueChanged += v => { _s.Warmth = v; ApplyTint(); };
        warm.Committed += _ => SaveSoon();
        s.Children.Add(warm);
        var tintHint = Ui.Text("These dim and warm the page in Arctolite Reader only, on top of the screen's own brightness.", 13, Theme.SubText, wrap: true);
        tintHint.Margin = new Thickness(0, 6, 0, 0);
        s.Children.Add(tintHint);

        if (_view is IAutoScroll a)
        {
            s.Children.Add(Label("Auto-scroll"));
            bool running = a.AutoScrolling;
            var start = new GlassButton(running ? G.Stop : G.Play, running ? "Stop auto-scroll" : "Start auto-scroll", accent: !running) { HorizontalAlignment = HorizontalAlignment.Left };
            start.Click += () => { done(true); if (Auto?.AutoScrolling == true) StopAutoScroll(); else StartAutoScroll(); };
            s.Children.Add(start);
            var hint = Ui.Text("The page scrolls by itself. Swipe up to go faster and down to go slower (or use the slider); tap the page to pause.", 13, Theme.SubText, wrap: true);
            hint.Margin = new Thickness(0, 6, 0, 0);
            s.Children.Add(hint);
        }
    }

    void StartAutoScroll()
    {
        if (Auto is not { } auto || _book is null || auto.AutoScrolling) return;
        // Auto-scroll needs the scrolling layout.
        bool pdf = _view is PdfBookView;
        _autoRestorePaged = pdf ? !_s.PdfScroll : !_s.Scroll;
        if (_autoRestorePaged)
        {
            if (_view is PdfBookView { Highlighting: true } hp) { hp.Highlighting = false; UpdateHighlighterButton(); }
            if (pdf) _s.PdfScroll = true; else _s.Scroll = true;
            ApplyReading();
        }
        auto.AutoChanged -= OnAutoChanged;
        auto.AutoChanged += OnAutoChanged;
        auto.SetAuto(true, _s.AutoScrollSpeed, false);
        ShowAutoBar(true);
        ShowChrome(false);
    }

    void StopAutoScroll()
    {
        if (Auto is { } auto)
        {
            auto.SetAuto(false, auto.AutoSpeed, false);
            auto.AutoChanged -= OnAutoChanged;
        }
        ShowAutoBar(false);
        if (_autoRestorePaged)
        {
            if (_view is PdfBookView) _s.PdfScroll = false; else _s.Scroll = false;
            ApplyReading();
        }
        _autoRestorePaged = false;
    }

    /// <summary>Auto-scroll had switched to the scrolling layout: the page layout comes back for next time.</summary>
    void RestoreAutoLayout()
    {
        if (!_autoRestorePaged) return;
        if (_book?.Kind == BookKind.Pdf) _s.PdfScroll = false; else _s.Scroll = false;
        _autoRestorePaged = false;
        AppHost.Save(App, _s);
    }

    void OnAutoChanged()
    {
        if (Auto is not { } auto) return;
        _s.AutoScrollSpeed = auto.AutoSpeed;
        SaveSoon();
        UpdateAutoBar();
    }

    Border BuildAutoBar()
    {
        var row = new DockPanel { LastChildFill = true };
        _autoPause = new GlassButton(G.Pause, null) { Width = 48, MinWidth = 48 };
        AutomationProperties.SetName(_autoPause, "Pause auto-scroll");
        _autoPause.Click += () => { if (Auto is { } a) { a.SetAuto(true, a.AutoSpeed, !a.AutoPaused); UpdateAutoBar(); } };
        DockPanel.SetDock(_autoPause, Dock.Left);
        row.Children.Add(_autoPause);
        var stop = new GlassButton(G.Close, null) { Width = 48, MinWidth = 48, Margin = new Thickness(6, 0, 0, 0) };
        AutomationProperties.SetName(stop, "Stop auto-scroll");
        stop.Click += StopAutoScroll;
        DockPanel.SetDock(stop, Dock.Right);
        row.Children.Add(stop);
        _autoLabel = Ui.Text("", 13, Theme.SubText, FontWeights.SemiBold);
        _autoLabel.VerticalAlignment = VerticalAlignment.Center;
        _autoLabel.Margin = new Thickness(10, 0, 4, 0);
        _autoLabel.MinWidth = 64;
        DockPanel.SetDock(_autoLabel, Dock.Right);
        row.Children.Add(_autoLabel);
        _autoSlider = new GlassSlider(0, 1, AutoScrollMath.ToSlider(_s.AutoScrollSpeed), 0) { MinWidth = 140, Margin = new Thickness(6, 0, 0, 0) };
        // Default accent fill: keeps the accent glow.
        AutomationProperties.SetName(_autoSlider, "Auto-scroll speed");
        _autoSlider.ValueChanged += v =>
        {
            if (Auto is not { } a) return;
            a.SetAuto(true, AutoScrollMath.FromSlider(v), a.AutoPaused);
            _s.AutoScrollSpeed = a.AutoSpeed;
            if (_autoLabel is not null && !a.AutoPaused) _autoLabel.Text = SpeedText(a.AutoSpeed);
        };
        _autoSlider.Committed += _ => SaveSoon();
        row.Children.Add(_autoSlider);
        var bar = new Border
        {
            Child = row, CornerRadius = new CornerRadius(30), Padding = new Thickness(8, 6, 8, 6), MaxWidth = 520,
            HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(24, 0, 24, 24),
            Visibility = Visibility.Collapsed,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 22, ShadowDepth = 3, Direction = 270, Opacity = 0.35 },
        };
        Panel.SetZIndex(bar, 4);
        return bar;
    }

    static string SpeedText(double speed) => $"{(int)Math.Round(speed)} px/s";

    void ShowAutoBar(bool on)
    {
        if (on && _autoBar is null)
        {
            _autoBar = BuildAutoBar();
            _readHost.Children.Add(_autoBar);
        }
        if (_autoBar is null) return;
        var bg = WebBookView.PageBackground(_s.PageTheme);
        bool light = bg.R + bg.G + bg.B > 380;
        _autoBar.Background = new SolidColorBrush(light ? Color.FromArgb(0xF0, 0xF2, 0xF2, 0xF5) : Color.FromArgb(0xF0, 0x2C, 0x2C, 0x2E));
        var fg = new SolidColorBrush(light ? Color.FromRgb(0x1C, 0x1C, 0x1E) : Color.FromRgb(0xF2, 0xF2, 0xF5));
        if (_autoBar.Child is Panel p) foreach (var b in p.Children.OfType<GlassButton>()) b.SetForeground(fg);
        if (_autoLabel is not null) _autoLabel.Foreground = fg;
        _autoBar.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        UpdateAutoBar();
    }

    void UpdateAutoBar()
    {
        if (Auto is not { } a || _autoBar is null) return;
        if (_autoPause is not null)
        {
            _autoPause.GlyphText = a.AutoPaused ? G.Play : G.Pause;
            AutomationProperties.SetName(_autoPause, a.AutoPaused ? "Go on scrolling" : "Pause auto-scroll");
        }
        if (_autoSlider is not null) _autoSlider.Value = AutoScrollMath.ToSlider(a.AutoSpeed);
        if (_autoLabel is not null) _autoLabel.Text = a.AutoPaused ? "Paused" : SpeedText(a.AutoSpeed);
    }
}
