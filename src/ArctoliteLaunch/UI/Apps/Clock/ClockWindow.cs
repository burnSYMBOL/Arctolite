using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Arctolite.Core.Apps.Clock;
using Arctolite.UI.Apps.Calendar;

namespace Arctolite.UI.Apps.Clock;

/// <summary>
/// One Arctolite Clock window: World Clock, Alarms, Stopwatch and Timers tabs at the bottom (like iOS), a
/// full-window ringing screen, and keyboard shortcuts (1–4 switch tabs; Space starts/stops the stopwatch, L laps).
/// </summary>
public sealed partial class ClockWindow : AppWindow
{
    static ClockData D => ClockApp.Data;
    static readonly string[] TabNames = { "World Clock", "Alarms", "Stopwatch", "Timers" };
    static readonly string[] TabGlyphs = { "", "", "", "" };

    readonly Grid _page = new();
    readonly Grid _tabBar = new();
    readonly Grid _ring = new() { Visibility = Visibility.Collapsed };
    readonly List<GlassButton> _tabs = new();
    int _tab;
    bool _editing, _dirty;

    /// <summary>True while the full-window alarm is showing.</summary>
    public bool IsRinging => _ring.Visibility == Visibility.Visible;
    Action<DateTime>? _tickPage;
    readonly DispatcherTimer _fast = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };

    public ClockWindow(int tab) : base(ClockApp.Info, ClockApp.Data.Look, 980, 720)
    {
        Body.RowDefinitions.Add(new RowDefinition());
        Body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Body.Children.Add(_page);
        Grid.SetRow(_tabBar, 1);
        Body.Children.Add(_tabBar);
        Grid.SetRowSpan(_ring, 2);
        Root.Children.Add(_ring);
        BuildTabBar();
        _fast.Tick += (_, _) => _tickPage?.Invoke(DateTime.Now);
        // 3.17: the stopwatch digits and the page's clocks stop redrawing while nobody can see the window (alarms and
        // timers ring from ClockApp's engine regardless) and show the right time the moment it's seen again.
        Seen.PresenceTimers.Pause(_fast, this, resumed: () => _tickPage?.Invoke(DateTime.Now), stillWanted: () => _tab == 2 && D.Stopwatch.Running);
        Seen.Presence.For(this).Changed += (_, _) => { if (Seen.Presence.For(this).IsSeen) _tickPage?.Invoke(DateTime.Now); };
        LookChanged += () => { BuildTabBar(); ShowTab(_tab); };
        Action changed = () => { if (!Sheets.IsOpen) ShowTab(_tab); else _dirty = true; };
        Sheets.AllClosed += () => { if (_dirty) { _dirty = false; ShowTab(_tab); } };
        ClockApp.Changed += changed;
        Closed += (_, _) => { ClockApp.Changed -= changed; _fast.Stop(); };
        PreviewKeyDown += OnKey;
        Activated += (_, _) => { if (ClockApp.Reload()) ClockApp.RescheduleAll(); };
        ShowTab(Math.Clamp(tab, 0, 3));
    }

    public void SelectTab(int tab) => ShowTab(tab);

    public void BringForward()
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Show();
        Activate();
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        if (Sheets.IsOpen || e.OriginalSource is TextBox) return;
        if (Keyboard.Modifiers == ModifierKeys.None && e.Key is >= Key.D1 and <= Key.D4) { ShowTab(e.Key - Key.D1); e.Handled = true; }
        else if (_tab == 2 && e.Key == Key.Space) { StartStop(); e.Handled = true; }
        else if (_tab == 2 && e.Key == Key.L) { LapOrReset(); e.Handled = true; }
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.N) { AddForTab(); e.Handled = true; }
    }


    void BuildTabBar()
    {
        _tabBar.Children.Clear();
        _tabBar.ColumnDefinitions.Clear();
        _tabs.Clear();
        _tabBar.Background = P.Bar;
        for (int i = 0; i < 4; i++)
        {
            int idx = i;
            _tabBar.ColumnDefinitions.Add(new ColumnDefinition());
            var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            stack.Children.Add(Ui.Icon(TabGlyphs[i], 22, P.SubText));
            var label = Ui.Text(TabNames[i], 12, P.SubText, FontWeights.SemiBold);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            label.Margin = new Thickness(0, 4, 0, 0);
            stack.Children.Add(label);
            var b = TimeKit.Pressable(stack, () => ShowTab(idx), TabNames[i]);
            b.Height = 64;
            b.Margin = new Thickness(4, 4, 4, 6);
            Grid.SetColumn(b, i);
            _tabBar.Children.Add(b);
            _tabs.Add(b);
        }
    }

    void ShowTab(int tab)
    {
        _tab = tab;
        if (D.Tab != tab) { D.Tab = tab; ClockApp.SaveQuietly(); }
        for (int i = 0; i < _tabs.Count; i++)
        {
            var fg = i == tab ? Theme.AccentBrush : P.SubText;
            if (_tabs[i].Child is StackPanel s) foreach (var c in s.Children.OfType<TextBlock>()) c.Foreground = fg;
            AutomationProperties.SetItemStatus(_tabs[i], i == tab ? "Selected" : "");
        }
        Actions.Children.Clear();
        _page.Children.Clear();
        _tickPage = null;
        _fast.Stop();
        TitleText.Text = TabNames[tab];
        switch (tab)
        {
            case 0: BuildWorld(); break;
            case 1: BuildAlarms(); break;
            case 2: BuildStopwatch(); break;
            default: BuildTimers(); break;
        }
        AddAction(Glyph.More, "Clock settings", () => ShowSettingsMenu());
        _tickPage?.Invoke(DateTime.Now);
    }

    /// <summary>Called by the engine twice a second.</summary>
    public void Tick(DateTime now) { if (!_fast.IsEnabled && Seen.Presence.For(this).IsSeen) _tickPage?.Invoke(now); }

    void AddForTab()
    {
        if (_tab == 0) _ = AddCity();
        else if (_tab == 1) _ = EditAlarm(null);
        else if (_tab == 3) _ = CustomTimer();
    }

    void ShowSettingsMenu()
    {
        var items = LookMenuItems(D.Look, SetLookSetting);
        items.AddRange(new List<MenuItemSpec>
        {
            new("-", "-", null),
            new(ClockApp.Use24h ? Glyph.Check : "", "24-hour clock", () => { D.Use24h = !ClockApp.Use24h; ClockApp.Save(); }),
            new(D.Analog ? Glyph.Check : "", "Analog world clocks", () => { D.Analog = !D.Analog; ClockApp.Save(); }),
            new(D.KeepAwake ? Glyph.Check : "", "Keep the PC awake while timing", () => { D.KeepAwake = !D.KeepAwake; ClockApp.Save(); },
                Hint: "While a timer or the stopwatch runs and Clock is open"),
        });
        ShowMenu(items, Actions.Children.OfType<FrameworkElement>().LastOrDefault(), "Clock");
    }

    void SetLookSetting(AppLook look)
    {
        D.Look = look;
        ClockApp.Save();
        SetLook(look);
    }

    // ───────── shared bits ─────────

    TextBlock Big(string text, double size, Brush? fg = null, FontWeight? weight = null)
    {
        var t = Ui.Text(text, size, fg ?? P.Text, weight ?? FontWeights.Light);
        t.FontFamily = Theme.DisplayFont;
        Typography.SetNumeralAlignment(t, FontNumeralAlignment.Tabular);
        return t;
    }

    FrameworkElement EmptyState(string glyph, string title, string hint, string button, Action act)
    {
        var s = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 420 };
        s.Children.Add(Ui.Icon(glyph, 54, P.SubText));
        var t = Text(title, 22, weight: FontWeights.SemiBold);
        t.HorizontalAlignment = HorizontalAlignment.Center;
        t.Margin = new Thickness(0, 16, 0, 6);
        s.Children.Add(t);
        var h = Text(hint, 15, sub: true, wrap: true);
        h.TextAlignment = TextAlignment.Center;
        s.Children.Add(h);
        var b = new GlassButton(Glyph.Add, button, accent: true) { Margin = new Thickness(0, 20, 0, 0), HorizontalAlignment = HorizontalAlignment.Center };
        b.Click += act;
        s.Children.Add(b);
        return s;
    }

    ScrollViewer ListScroll(UIElement content) => new()
    {
        Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Padding = new Thickness(20, 4, 20, 20),
    };

    GlassButton RoundButton(string text, Brush fill, Brush fg, Action act, double size = 92)
    {
        var b = new GlassButton(null, text) { Width = size, Height = size, CornerRadius = new CornerRadius(size / 2), Padding = new Thickness(0), BorderThickness = new Thickness(0) };
        b.SetRest(fill);
        b.SetForeground(fg);
        b.Click += act;
        return b;
    }

    // ───────── ringing ─────────

    /// <summary>The full-window alarm: big time and label, Snooze (when allowed) and Stop. Brings the window to the front.</summary>
    public void ShowRinging(string title, string detail, int? snoozeMinutes, Action? snooze, Action stop, Action? repeat = null)
    {
        _ring.Children.Clear();
        _ring.Background = new SolidColorBrush(Color.FromArgb(0xF2, 0x0C, 0x0C, 0x0E));
        var s = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var icon = Ui.Icon("", 64, Theme.AccentInkOnDark); // the ring screen is always dark
        s.Children.Add(icon);
        var big = Ui.Text(detail, 84, Brushes.White, FontWeights.Light);
        big.FontFamily = Theme.DisplayFont;
        big.HorizontalAlignment = HorizontalAlignment.Center;
        big.Margin = new Thickness(0, 10, 0, 0);
        s.Children.Add(big);
        var t = Ui.Text(title, 28, new SolidColorBrush(Color.FromArgb(0xC8, 0xFF, 0xFF, 0xFF)), FontWeights.SemiBold);
        t.HorizontalAlignment = HorizontalAlignment.Center;
        s.Children.Add(t);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 40, 0, 0) };
        void Close() { _ring.Visibility = Visibility.Collapsed; _ring.Children.Clear(); Topmost = IsFullScreen; }
        if (snooze is not null && snoozeMinutes is { } m)
        {
            var sb = new GlassButton(null, $"Snooze {m} min") { MinWidth = 220, Height = 72, CornerRadius = new CornerRadius(36), Margin = new Thickness(10, 0, 10, 0), BorderThickness = new Thickness(0) };
            sb.SetRest(Theme.AccentBrush);
            sb.SetForeground(Theme.OnAccent);
            sb.Click += () => { Close(); snooze(); Toast($"Snoozed for {m} minutes"); };
            buttons.Children.Add(sb);
        }
        if (repeat is not null)
        {
            var rb = new GlassButton(Glyph.Refresh, "Repeat") { MinWidth = 180, Height = 72, CornerRadius = new CornerRadius(36), Margin = new Thickness(10, 0, 10, 0) };
            rb.Click += () => { Close(); repeat(); };
            buttons.Children.Add(rb);
        }
        var stopB = new GlassButton(null, "Stop") { MinWidth = 180, Height = 72, CornerRadius = new CornerRadius(36), Margin = new Thickness(10, 0, 10, 0), BorderThickness = new Thickness(0) };
        stopB.SetRest(new SolidColorBrush(Color.FromRgb(0x3A, 0x3A, 0x3C)));
        stopB.SetForeground(Brushes.White);
        stopB.Click += () => { Close(); stop(); };
        buttons.Children.Add(stopB);
        s.Children.Add(buttons);
        _ring.Children.Add(s);
        _ring.Visibility = Visibility.Visible;
        Anim.FadeIn(_ring, 200);
        BringForward();
        Topmost = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => stopB.Focus());
    }
}
