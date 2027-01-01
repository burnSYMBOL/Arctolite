using System.Globalization;
using Arctolite.Core.Apps.Almanac;
using Arctolite.Services;
using Arctolite.UI.Apps.Calendar;
using Arctolite.UI.Apps.Music;

namespace Arctolite.UI.Apps.Almanac;

/// <summary>
/// An Arctolite Almanac window: Today, Calendar, Eclipses and Sky tabs at the bottom (like iOS), the place in the top
/// bar (tap to change it), and keyboard shortcuts (1–5 switch tabs; ← → step days or months; T goes back to today).
/// </summary>
public sealed partial class AlmanacWindow : AppWindow
{
    static AlmanacSettings S => AlmanacApp.Settings;
    static readonly string[] TabNames = { "Today", "Calendar", "Eclipses", "Sky", "Star Map" };
    // Moon, calendar, sun (eclipse), stars.
    static readonly string[] TabGlyphs = { "", "", "", "", "sf:sparkles" };
    static readonly Color Gold = Color.FromRgb(0xF5, 0xC2, 0x42);
    static readonly SolidColorBrush GoldBrush = Freeze(new SolidColorBrush(Gold));

    readonly Grid _page = new();
    readonly Grid _tabBar = new();
    readonly List<GlassButton> _tabs = new();
    readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromMinutes(1) }; // 3.18: on the minute, shared
    int _tab;
    int _build; // bumps on every rebuild, so late background results for an old page are dropped
    DateOnly _day = DateOnly.FromDateTime(DateTime.Now);
    DateOnly _month = new(DateTime.Now.Year, DateTime.Now.Month, 1);
    AlmanacPlace? _place;

    /// <summary>The place's clock (this Mac's when its time zone isn't known), and what it shows now.</summary>
    TimeZoneInfo Tz => _place?.Tz ?? TimeZoneInfo.Local;
    DateTime Now => LocalDay.ToLocal(DateTime.UtcNow, Tz);
    DateOnly Today => DateOnly.FromDateTime(Now);

    public AlmanacWindow(int tab) : base(AlmanacApp.Info, AlmanacApp.Settings.Look, 1040, 780)
    {
        Body.RowDefinitions.Add(new RowDefinition());
        Body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Body.Children.Add(_page);
        Grid.SetRow(_tabBar, 1);
        Body.Children.Add(_tabBar);
        _place = AlmanacApp.Place(); _day = Today; _month = new(_day.Year, _day.Month, 1);
        BuildTabBar();
        LookChanged += () => { BuildTabBar(); ShowTab(_tab); };
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        // The Moon moves: refresh Today every minute, and roll over at midnight.
        _clock.Tick += (_, _) =>
        {
            var today = Today; if (_tab == 4) { MapTick(); return; }
            if (_tab == 0 && !Sheets.IsOpen && (_day == today || _day == today.AddDays(-1) && Now.Hour == 0)) { _day = today; ShowTab(0); }
        };
        _clock.Start();
        Closed += (_, _) => _clock.Stop();
        ShowTab(Math.Clamp(tab, 0, 4));
        void Leave() { if (_tab == 3 && !Sheets.IsOpen) ShowTab(3); } Notices.LeaveChanged += Leave; Closed += (_, _) => Notices.LeaveChanged -= Leave;
        Notices.Answered = (id, button) => { BringForward(); _ = Told(id); }; _ = Moments.Arrange();
    }

    /// <summary>Shows the page again after the place changed.</summary>
    public void Reload() { _place = AlmanacApp.Place(); _day = Today; _month = new(_day.Year, _day.Month, 1); _ = Moments.Arrange(); ShowTab(_tab); }
    public void SelectTab(int tab) => ShowTab(Math.Clamp(tab, 0, 4));

    MenuBar? _bar;
    /// <summary>The menu bar: the pages and the days. Its plain keys (1-5, arrows, G, T) are in <see cref="OnKey"/>; ⌘ ones are here.</summary>
    internal MenuBar Bar => _bar ??= new MenuBar(() => Sheets.IsOpen)
        .Add("View", TabNames.Select((n, i) => new BarItem(n, () => ShowTab(i), Key.D1 + i)).ToArray())
        .Add("Go", new BarItem("Today’s Date", GoToday, Key.T), new BarItem("Go to Date…", () => { if (_tab is not (0 or 1)) ShowTab(0); _ = GoToDate(); }, Key.G), new BarItem("-"),
            new BarItem("Forward", () => { if (_tab is 0 or 1) Step(1); else { _day = _day.AddDays(1); ShowTab(0); } }, Key.Right), new BarItem("Back", () => { if (_tab is 0 or 1) Step(-1); else { _day = _day.AddDays(-1); ShowTab(0); } }, Key.Left), new BarItem("-"), new BarItem("Choose a Place…", () => ChoosePlace()), new BarItem("Add a Year to Calendar…", () => _ = YearSheet()));
    void GoToday() { _day = Today; _month = new(_day.Year, _day.Month, 1); ShowTab(_tab); }

    void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.Source is not TextBox && Bar.Handle(e)) return;
        if (Sheets.IsOpen || e.Source is TextBox) return;
        if (e.KeyModifiers == ModifierKeys.None && e.Key is >= Key.D1 and <= Key.D5) { ShowTab(e.Key - Key.D1); e.Handled = true; }
        else if (e.Key is Key.Left or Key.Right && e.KeyModifiers == ModifierKeys.None && _tab is 0 or 1) { Step(e.Key == Key.Right ? 1 : -1); e.Handled = true; }
        else if (e.Key == Key.G && e.KeyModifiers == ModifierKeys.None && _tab is 0 or 1) { _ = GoToDate(); e.Handled = true; }
        else if (e.Key == Key.T && e.KeyModifiers == ModifierKeys.None) { GoToday(); e.Handled = true; }
    }

    /// <summary>Any date, from the calendar or typed: that day on Today, its month on Calendar.</summary>
    async Task GoToDate()
    {
        int tab = _tab; var at = tab == 1 && (_day.Year != _month.Year || _day.Month != _month.Month) ? _month : _day;
        if (await TimeKit.PickDate(Sheets, at.ToDateTime(default), "Go to a date", (new(1600, 1, 1), new(2400, 12, 31))) is not { } t || _tab != tab) return; _day = DateOnly.FromDateTime(t); _month = new(_day.Year, _day.Month, 1); ShowTab(tab);
    }

    /// <summary>A day forward or back on Today, a month on Calendar.</summary>
    void Step(int by)
    {
        if (_tab == 0) { _day = _day.AddDays(by); ShowTab(0); }
        else if (_tab == 1) { _month = _month.AddMonths(by); ShowTab(1, slide: by); }
    }

    void BuildTabBar()
    {
        _tabBar.Children.Clear();
        _tabBar.ColumnDefinitions.Clear();
        _tabs.Clear();
        _tabBar.Background = P.Bar;
        for (int i = 0; i < TabNames.Length; i++)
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

    bool _redLook;
    void ShowTab(int tab, int slide = 0)
    {
        // The red night light needs a dark window around the map; the chosen look comes back after it.
        if ((tab == 4 && S.MapRed) != _redLook) { _redLook = !_redLook; _tab = tab; SetLook(_redLook ? AppLook.Oled : S.Look); return; }
        _tab = tab; _tabBar.Opacity = 1;
        _build++;
        if (S.Tab != tab) { S.Tab = tab; AlmanacApp.Save(); }
        for (int i = 0; i < _tabs.Count; i++)
        {
            var fg = i == tab ? GoldBrush : P.SubText;
            if (_tabs[i].Child is StackPanel s) foreach (var c in s.Children.OfType<TextBlock>()) c.Foreground = fg;
            AutomationProperties.SetItemStatus(_tabs[i], i == tab ? "Selected" : "");
        }
        Actions.Children.Clear();
        _page.Children.Clear();
        TitleText.Text = TabNames[tab];
        // A place far from this Mac's time zone: say whose clock the times are on.
        SetSubtitle(_place is null ? "Choose a place"
            : Tz.GetUtcOffset(DateTime.UtcNow) != TimeZoneInfo.Local.GetUtcOffset(DateTime.UtcNow) ? _place.Name + " · times there (" + LocalDay.OffsetLabel(Tz, DateTime.UtcNow) + ")"
            : S.Zone is null && LocalDay.FarFromZone(_place.Point.Longitude, Tz, DateTime.UtcNow) ? _place.Name + " · times in " + LocalDay.OffsetLabel(Tz, DateTime.UtcNow) + " (this Mac)"
            : _place.Name);
        AddAction("", "Place", PlaceMenu);
        if (_place is null) { _page.Children.Add(NoPlace()); AddAction(Glyph.More, "Almanac settings", ShowSettingsMenu); return; }
        FrameworkElement content = tab switch
        {
            0 => TodayPage(_place),
            1 => CalendarPage(_place),
            2 => EclipsesPage(_place),
            3 => SkyPage(_place),
            _ => MapPage(_place),
        };
        _page.Children.Add(content);
        if (slide != 0 && !Anim.Reduced)
        {
            var tt = new TranslateTransform(slide * 60, 0);
            content.RenderTransform = tt;
            content.Opacity = 0;
            Anim.To(tt, TranslateTransform.XProperty, 0, 260, Anim.EaseOut);
            Anim.Fade(content, 1, 200);
        }
        AddAction(Glyph.More, "Almanac settings", ShowSettingsMenu);
    }

    public void ShowSettings() => _ = SettingsSheet(S.Look, l => { S.Look = l; AlmanacApp.Save(); }, s => { s.Children.Add(SwitchRow("Distances in miles", "", AlmanacApp.Miles, v => { S.Miles = v; AlmanacApp.Save(); ShowTab(_tab); })); s.Children.Add(SettingsCaption(StarSky.Credit + " Towns: built in, and the time zone list of macOS (public domain).")); });

    void ShowSettingsMenu()
    {
        var items = LookMenuItems(S.Look, l => { S.Look = l; AlmanacApp.Save(); SetLook(l); });
        items.Add(new MenuItemSpec("", "-", null));
        items.Add(new MenuItemSpec(AlmanacApp.Miles ? Glyph.Check : "", "Distances in miles", () => { S.Miles = !AlmanacApp.Miles; AlmanacApp.Save(); ShowTab(_tab); }));
        items.Add(new MenuItemSpec("", "Places…", PlaceMenu));
        items.Add(new MenuItemSpec("sf:bell", "Reminders…", () => _ = RemindersSheet()));
        items.Add(new MenuItemSpec("sf:calendar.badge.plus", "Add a year to Calendar…", () => _ = YearSheet()));
        items.Add(new MenuItemSpec(Glyph.Settings, "Settings…", ShowSettings));
        ShowMenu(items, Actions.Children.OfType<FrameworkElement>().LastOrDefault(), "Almanac");
    }

    // ───────── place ─────────

    FrameworkElement NoPlace()
    {
        var s = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 460, Margin = new Thickness(24) };
        var moon = new MoonDisc(150) { Margin = new Thickness(0, 0, 0, 20) };
        var now = MoonInfo.At(DateTime.UtcNow);
        moon.Set(now.Illumination, MoonShape.CalendarAngle(now.Waxing, false));
        s.Children.Add(moon);
        var t = Text("Where are you?", 24, weight: FontWeights.Bold);
        t.HorizontalAlignment = HorizontalAlignment.Center;
        s.Children.Add(t);
        var h = Text("Moonrise, sunrise and whether you'll see an eclipse depend on where you are. Choose a place to begin.", 15, sub: true, wrap: true);
        h.TextAlignment = TextAlignment.Center;
        h.Margin = new Thickness(0, 8, 0, 18);
        s.Children.Add(h);
        var b = Kit.Pill(P, "", "Choose a Place", Gold, ChoosePlace, filled: true);
        b.HorizontalAlignment = HorizontalAlignment.Center;
        s.Children.Add(b);
        return s;
    }

    // ───────── shared bits ─────────

    static SolidColorBrush Freeze(SolidColorBrush b) { b.Freeze(); return b; }

    string T(DateTime? utc) => utc is { } u ? TimeKit.Time(LocalDay.ToLocal(u, Tz)) : "—";
    string D(DateTime utc, string format = "ddd d MMM") => LocalDay.ToLocal(utc, Tz).ToString(format, CultureInfo.CurrentCulture);

    string Km(double km) => AlmanacApp.Miles ? $"{km * 0.621371:N0} mi" : $"{km:N0} km";

    static string Span(TimeSpan t) => $"{(int)t.TotalHours} h {t.Minutes:00} min";

    ScrollViewer Scroller(UIElement content)
    {
        var sv = Kit.Scroller(content);
        sv.Padding = new Thickness(20, 4, 20, 24);
        return sv;
    }

    /// <summary>A card with a small caption and content.</summary>
    Border Section(string caption, UIElement content, string? glyph = null)
    {
        var s = new StackPanel();
        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
        if (glyph is not null) { var i = Ui.Icon(glyph, 14, GoldBrush); i.Margin = new Thickness(0, 0, 8, 0); head.Children.Add(i); }
        head.Children.Add(Text(caption.ToUpper(CultureInfo.CurrentCulture), 12, sub: true, weight: FontWeights.SemiBold));
        s.Children.Add(head);
        s.Children.Add(content);
        var card = Card(s, 20, new Thickness(18, 16, 18, 16));
        card.Margin = new Thickness(0, 0, 0, 14);
        return card;
    }

    /// <summary>Label at the left, value at the right.</summary>
    FrameworkElement Line(string label, string value, string? note = null)
    {
        var g = new Grid { Margin = new Thickness(0, 3, 0, 3) };
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var l = new StackPanel();
        l.Children.Add(Text(label, 15, sub: true));
        if (note is not null) l.Children.Add(Text(note, 12, sub: true, wrap: true));
        g.Children.Add(l);
        var v = Text(value, 16, weight: FontWeights.SemiBold);
        v.HorizontalAlignment = HorizontalAlignment.Right;
        Grid.SetColumn(v, 1);
        g.Children.Add(v);
        return g;
    }

    /// <summary>Cards side by side when there's room, stacked when the window is narrow.</summary>
    static FrameworkElement Columns(params UIElement[] cards)
    {
        var grid = new Grid();
        void Layout(double width)
        {
            int cols = width > 760 ? Math.Min(cards.Length, 2) : 1;
            grid.Children.Clear();
            grid.ColumnDefinitions.Clear();
            grid.RowDefinitions.Clear();
            for (int c = 0; c < cols; c++) grid.ColumnDefinitions.Add(new ColumnDefinition());
            for (int i = 0; i < cards.Length; i++)
            {
                if (i % cols == 0) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                if (cards[i] is FrameworkElement fe) fe.Margin = new Thickness(i % cols == 0 ? 0 : 7, 0, i % cols == cols - 1 ? 0 : 7, 14);
                Grid.SetColumn(cards[i], i % cols);
                Grid.SetRow(cards[i], i / cols);
                grid.Children.Add(cards[i]);
            }
        }
        grid.SizeChanged += (_, e) => { if ((e.PreviousSize.Width > 760) != (e.NewSize.Width > 760) || e.PreviousSize.Width == 0) Layout(e.NewSize.Width); };
        Layout(0);
        return grid;
    }

    /// <summary>Runs heavy computing off the UI thread, then shows the result in <paramref name="host"/> (if the page is still current).</summary>
    void Later<T>(Grid host, Func<T> compute, Func<T, UIElement> show)
    {
        int build = _build;
        host.Children.Add(Spinner());
        Task.Run(compute).ContinueWith(t => Dispatcher.BeginInvoke(() =>
        {
            if (build != _build) return;
            host.Children.Clear();
            if (t.IsFaulted) { Log.Warn("Almanac: " + t.Exception?.GetBaseException().Message); host.Children.Add(Text("Couldn't compute this: " + t.Exception?.GetBaseException().Message, 15, sub: true, wrap: true)); return; }
            host.Children.Add(show(t.Result));
        }));
    }

    FrameworkElement Spinner()
    {
        var t = Text("Working it out…", 15, sub: true);
        t.HorizontalAlignment = HorizontalAlignment.Center;
        t.Margin = new Thickness(0, 30, 0, 30);
        return t;
    }

    /// <summary>Round ◀ ▶ buttons and a title between them.</summary>
    FrameworkElement Stepper(string title, string? sub, Action back, Action forward, Action? today)
    {
        var g = new Grid { Margin = new Thickness(0, 0, 0, 14) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var prev = IconButton(Glyph.ChevronLeft, "Previous", back, 48);
        prev.Margin = new Thickness(0);
        g.Children.Add(prev);
        var mid = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var t = Text(title, 20, weight: FontWeights.SemiBold);
        t.VerticalAlignment = VerticalAlignment.Center;
        var pick = Ui.Icon("sf:chevron.down", 12, P.SubText); pick.Margin = new Thickness(8, 2, 0, 0); pick.VerticalAlignment = VerticalAlignment.Center;
        var go = TimeKit.Pressable(new StackPanel { Orientation = Orientation.Horizontal, Children = { t, pick } }, () => _ = GoToDate(), title + ": go to a date", Brushes.Transparent);
        go.HorizontalAlignment = HorizontalAlignment.Center; go.MinHeight = 36; go.Padding = new Thickness(12, 4); ToolTip.SetTip(go, "Go to a date (G)");
        mid.Children.Add(go);
        if (sub is not null)
        {
            var st = Text(sub, 13, sub: true);
            st.HorizontalAlignment = HorizontalAlignment.Center;
            mid.Children.Add(st);
        }
        if (today is not null)
        {
            var b = new GlassButton(null, "Today") { Margin = new Thickness(0, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Center, Height = 40, MinHeight = 40 };
            b.SetForeground(GoldBrush);
            b.Click += today;
            mid.Children.Add(b);
        }
        Grid.SetColumn(mid, 1);
        g.Children.Add(mid);
        var next = IconButton(Glyph.ChevronRight, "Next", forward, 48);
        next.Margin = new Thickness(0);
        Grid.SetColumn(next, 2);
        g.Children.Add(next);
        return g;
    }
}
