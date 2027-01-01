using System.Globalization;
using Arctolite.Core.Apps.Clock;
using Arctolite.Services;
using Arctolite.UI.Apps.Calendar;

namespace Arctolite.UI.Apps.Clock;

/// <summary>
/// One Arctolite Clock window: World Clock, Alarms, Stopwatch and Timers tabs at the bottom (like iOS), a
/// full-window ringing screen, and keyboard shortcuts (1–4 or ⌘1–4 switch tabs; ⌘N adds; Space starts/stops the stopwatch, L laps).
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
    /// <summary>How often the page has to change while it can be seen: every frame (the stopwatch), second (timers, second hands) or minute.</summary>
    enum Pace { Never, Frame, Second, Minute }
    Pace _pace;
    readonly DispatcherTimer _beat = new(DispatcherPriority.Render);
    readonly Sight _sight;
    /// <summary>For the checks: whether anybody could see the window, and whether something is redrawn regularly.</summary>
    internal Sight Sight => _sight;
    internal bool Beating => _beat.IsEnabled;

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
        // Nothing is redrawn while nobody can see the window; everything is worked out from start and end times, so it's right the moment it's seen again.
        _sight = new Sight(this);
        _sight.Changed += Refresh;
        _beat.Tick += (_, _) => { _tickPage?.Invoke(DateTime.Now); if (_pace != Pace.Frame) Beat(); };
        Bar = new MenuBar(() => Sheets.IsOpen || IsRinging)
            .Add("File", new BarItem("New…", AddForTab, Key.N))
            .Add("Timers", new("Start the Last Timer Again", () => { if (D.Recent.Count > 0) StartTimer(D.Recent[0], "", _newSound); }, Key.R), new("Pause or Go On", PauseAll, Key.P))
            .Add("View", new("World Clock", () => ShowTab(0), Key.D1), new("Alarms", () => ShowTab(1), Key.D2), new("Stopwatch", () => ShowTab(2), Key.D3), new("Timers", () => ShowTab(3), Key.D4));
        LookChanged += () => { BuildTabBar(); ShowTab(_tab); };
        Action changed = () => { if (!Sheets.IsOpen) ShowTab(_tab); else _dirty = true; };
        Sheets.AllClosed += () => { if (_dirty) { _dirty = false; ShowTab(_tab); } };
        ClockApp.Changed += changed;
        Notices.LeaveChanged += changed;
        Closed += (_, _) => { ClockApp.Changed -= changed; _beat.Stop(); Notices.LeaveChanged -= changed; };
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        Activated += (_, _) => Notices.Look(); // allowed or refused in System Settings meanwhile?
        ShowTab(Math.Clamp(tab, 0, 3));
    }

    /// <summary>The menu bar and its ⌘ keys.</summary>
    public MenuBar Bar { get; }

    public void SelectTab(int tab) => ShowTab(tab);

    /// <summary>Shows the right times now, and keeps them right for as long as they can be seen.</summary>
    public void Refresh()
    {
        _tickPage?.Invoke(DateTime.Now);
        Beat();
    }

    void Beat()
    {
        _beat.Stop();
        if (_pace == Pace.Never || !_sight.Seen) return;
        var now = DateTime.Now;
        // Just after the next full second or minute.
        _beat.Interval = _pace == Pace.Frame ? TimeSpan.FromMilliseconds(33) : TimeSpan.FromMilliseconds((_pace == Pace.Second ? 1000 - now.Millisecond : 60000 - now.Second * 1000 - now.Millisecond) + 15);
        _beat.Start();
    }

    public void BringForward()
    {
        if (!IsVisible && Linger.Hidden) { Linger.Show(); return; }
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Show();
        Activate();
    }

    void OnKey(object? sender, KeyEventArgs e)
    {
        if (IsRinging) { if (e.Key == Key.Escape || e.Key is Key.Enter or Key.Space && e.Source is not GlassButton) { e.Handled = true; _stopRing?.Invoke(); } return; }
        if (e.Handled || Sheets.IsOpen || Bar.Handle(e) || e.Source is TextBox) return;
        if (e.KeyModifiers == KeyModifiers.None && e.Key is >= Key.D1 and <= Key.D4) { ShowTab(e.Key - Key.D1); e.Handled = true; }
        else if (_tab == 2 && e.Key == Key.Space) { StartStop(); e.Handled = true; }
        else if (_tab == 2 && e.Key == Key.L && e.KeyModifiers == KeyModifiers.None) { LapOrReset(); e.Handled = true; }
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
            b.Height = 52;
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
            var fg = i == tab ? P.AccentInk : P.SubText;
            if (_tabs[i].Child is StackPanel s) foreach (var c in s.Children.OfType<TextBlock>()) c.Foreground = fg;
            AutomationProperties.SetItemStatus(_tabs[i], i == tab ? "Selected" : "");
        }
        Actions.Children.Clear();
        _page.Children.Clear();
        _tickPage = null;
        _pace = Pace.Never;
        TitleText.Text = TabNames[tab];
        switch (tab)
        {
            case 0: BuildWorld(); break;
            case 1: BuildAlarms(); break;
            case 2: BuildStopwatch(); break;
            default: BuildTimers(); break;
        }
        AddAction(Glyph.More, "Clock settings", () => ShowSettingsMenu());
        Refresh();
    }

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
            new(D.KeepAwake ? Glyph.Check : "", "Keep the Mac awake while timing", () => { D.KeepAwake = !D.KeepAwake; ClockApp.Save(); }),
            new(Glyph.Settings, "Settings…", ShowSettings, Hint: "⌘,"),
        });
        ShowMenu(items, Actions.Children.OfType<FrameworkElement>().LastOrDefault(), "Clock");
    }

    public void ShowSettings()
    {
        if (IsRinging) return;
        _ = SettingsSheet(D.Look, l => { D.Look = l; ClockApp.Save(); }, s =>
        {
            s.Children.Add(SwitchRow("24-hour clock", "", ClockApp.Use24h, v => { D.Use24h = v; ClockApp.Save(); ClockApp.Reschedule(); }));
            s.Children.Add(SwitchRow("Analog world clocks", "", D.Analog, v => { D.Analog = v; ClockApp.Save(); }));
            s.Children.Add(SwitchRow("Keep the Mac awake while timing", "While a timer or the stopwatch runs and Clock is open.", D.KeepAwake, v => { D.KeepAwake = v; ClockApp.Save(); }));
            s.Children.Add(SwitchRow("Alarms get louder slowly", "They begin quietly and reach full loudness after 20 seconds.", D.Louder, v => { D.Louder = v; ClockApp.Save(); }));
            s.Children.Add(SettingsCaption("With the window closed"));
            s.Children.Add(SwitchRow("Stay in the menu bar while something is set", "With an alarm or a timer on, closing the window leaves Clock running, so it rings until you stop it.", D.StayOpen, v => { D.StayOpen = v; ClockApp.Save(); }));
            s.Children.Add(SwitchRow("Time left in the menu bar", "While a timer runs, also with the window open.", D.MenuCountdown, v => { D.MenuCountdown = v; ClockApp.Save(); }));
            s.Children.Add(SwitchRow("Open at login", "So alarms ring in Clock itself after you restart the Mac.", AtLogin.On, v => { if (!AtLogin.Set(v)) Toast("macOS didn't allow it. You can add Clock in System Settings › General › Login Items.", "Open", AtLogin.OpenSettings); }));
            s.Children.Add(SettingsCaption("With Clock quit"));
            s.Children.Add(Ui.Text(ClosedText, 13, Skin.SubText, wrap: true));
            var open = new GlassButton(null, "Notification Settings…") { Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
            open.Click += Notices.OpenSettings;
            s.Children.Add(open);
        });
    }

    const string ClosedText = "macOS shows a notification with up to 30 seconds of sound. A Focus can hold it back, and a sleeping Mac isn't woken: it rings when the Mac wakes up. For an alarm you can't miss, leave Clock running (closing its window is fine) and the Mac awake.";

    /// <summary>Says so when macOS isn't allowed to ring with Clock closed (null when all is well).</summary>
    FrameworkElement? LeaveNote()
    {
        if (Notices.Leave is not NoticeLeave.Refused) return null;
        var row = new DockPanel();
        var b = new GlassButton(null, "Open Settings…") { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        b.Click += Notices.OpenSettings;
        DockPanel.SetDock(b, Dock.Right);
        row.Children.Add(b);
        row.Children.Add(Text("Notifications are off for Clock, so alarms and timers ring only while Clock runs.", 14, wrap: true));
        var card = Card(row, 14, new Thickness(16, 12, 12, 12));
        card.Margin = new Thickness(0, 0, 0, 14);
        return card;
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
        t.FontFamily = Skin.DisplayFont;
        t.FontFeatures = [FontFeature.Parse("tnum")];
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
        Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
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

    /// <summary>One thing that rings: what it says, its sound, and what its buttons do.</summary>
    public sealed record Ringing(string Key, string Title, string Detail, Action Play, Action Stop, int? SnoozeMinutes = null, Action? Snooze = null, Action? Repeat = null);

    Action? _stopRing;
    /// <summary>The one on the screen first, then those that came due meanwhile: each gets its turn and its own buttons.</summary>
    readonly List<Ringing> _rings = new();
    TextBlock? _alsoRings;

    /// <summary>Something rings. While another one does, it waits for that one's Snooze or Stop (and is named below it).</summary>
    public void Ring(Ringing r)
    {
        int at = _rings.FindIndex(x => x.Key == r.Key);
        if (at > 0) _rings[at] = r; else if (at == 0) _rings[0] = r; else _rings.Add(r);
        if (at == 0 || _rings.Count == 1) ShowRinging(r); else { AlsoRings(); BringForward(); }
    }

    void AlsoRings()
    {
        if (_alsoRings is null) return;
        _alsoRings.Visibility = _rings.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        _alsoRings.Text = _rings.Count > 1 ? "Then: " + string.Join(", ", _rings.Skip(1).Take(3).Select(x => $"{x.Title} ({x.Detail})")) + (_rings.Count > 4 ? $" and {_rings.Count - 4} more" : "") : "";
    }

    /// <summary>This one is answered: the next has its turn, or the window is as before.</summary>
    void NextRing()
    {
        if (_rings.Count > 0) _rings.RemoveAt(0);
        if (_rings.Count > 0) { ShowRinging(_rings[0]); return; }
        _ring.Visibility = Visibility.Collapsed; _ring.Children.Clear(); _alsoRings = null; Topmost = false; _stopRing = null; Refresh();
    }

    /// <summary>The full-window alarm: big time and label, Snooze (when allowed) and Stop. Brings the window to the front.</summary>
    void ShowRinging(Ringing r)
    {
        var (title, detail) = (r.Title, r.Detail);
        r.Play();
        _ring.Children.Clear();
        _ring.Background = new SolidColorBrush(Color.FromArgb(0xF2, 0x0C, 0x0C, 0x0E));
        var s = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var icon = Ui.Icon("", 64, Skin.AccentInkOnDark); // the ring screen is always dark
        s.Children.Add(icon);
        var big = Ui.Text(detail, detail.Length > 12 ? 48 : 84, Brushes.White, FontWeights.Light, wrap: true);
        big.TextAlignment = TextAlignment.Center;
        big.FontFamily = Skin.DisplayFont;
        big.HorizontalAlignment = HorizontalAlignment.Center;
        big.Margin = new Thickness(0, 10, 0, 0);
        s.Children.Add(big);
        var t = Ui.Text(title, 28, new SolidColorBrush(Color.FromArgb(0xC8, 0xFF, 0xFF, 0xFF)), FontWeights.SemiBold);
        t.HorizontalAlignment = HorizontalAlignment.Center;
        s.Children.Add(t);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 40, 0, 0) };
        if (r.Snooze is { } snooze && r.SnoozeMinutes is { } m)
        {
            var sb = new GlassButton(null, $"Snooze {m} min") { MinWidth = 220, Height = 60, CornerRadius = new CornerRadius(30), Margin = new Thickness(10, 0, 10, 0), BorderThickness = new Thickness(0) };
            sb.SetRest(Skin.AccentBrush);
            sb.SetForeground(Skin.OnAccent);
            sb.Click += () => { snooze(); NextRing(); Toast($"Snoozed for {m} minutes"); };
            buttons.Children.Add(sb);
        }
        if (r.Repeat is { } repeat)
        {
            var rb = new GlassButton(Glyph.Refresh, "Repeat") { MinWidth = 180, Height = 60, CornerRadius = new CornerRadius(30), Margin = new Thickness(10, 0, 10, 0) };
            rb.Click += () => { repeat(); NextRing(); };
            buttons.Children.Add(rb);
        }
        var stopB = new GlassButton(null, "Stop") { MinWidth = 180, Height = 60, CornerRadius = new CornerRadius(30), Margin = new Thickness(10, 0, 10, 0), BorderThickness = new Thickness(0) };
        stopB.SetRest(new SolidColorBrush(Color.FromRgb(0x3A, 0x3A, 0x3C)));
        stopB.SetForeground(Brushes.White);
        _stopRing = () => { r.Stop(); NextRing(); };
        stopB.Click += () => _stopRing?.Invoke();
        buttons.Children.Add(stopB);
        s.Children.Add(buttons);
        _alsoRings = Ui.Text("", 16, new SolidColorBrush(Color.FromArgb(0xC8, 0xFF, 0xFF, 0xFF)), wrap: true);
        _alsoRings.TextAlignment = TextAlignment.Center; _alsoRings.HorizontalAlignment = HorizontalAlignment.Center; _alsoRings.MaxWidth = 560; _alsoRings.Margin = new Thickness(20, 26, 20, 0);
        s.Children.Add(_alsoRings);
        AlsoRings();
        _ring.Children.Add(s);
        _ring.Visibility = Visibility.Visible;
        Anim.FadeIn(_ring, 200);
        BringForward();
        Topmost = true;
        Sheets.CancelTop();
        Menu.Close(false);
        Beat();
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => stopB.Focus());
    }
}
