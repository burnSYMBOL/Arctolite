using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Arctolite.Core.Apps.Almanac;
using Arctolite.Services;
using Arctolite.UI.Apps.AI.Suite;
using Arctolite.UI.Apps.Calendar;
using Arctolite.UI.Apps.Music;

namespace Arctolite.UI.Apps.Almanac;

/// <summary>
/// An Arctolite Almanac window: Today, Calendar, Eclipses and Sky tabs at the bottom (like iOS), the place in the top
/// bar (tap to change it), and keyboard shortcuts (1–4 switch tabs; ← → step days or months; T goes back to today).
/// </summary>
public sealed partial class AlmanacWindow : AppWindow
{
    static AlmanacSettings S => AlmanacApp.Settings;
    static readonly string[] TabNames = { "Today", "Calendar", "Eclipses", "Sky" };
    // Moon, calendar, sun (eclipse), stars.
    static readonly string[] TabGlyphs = { "", "", "", "" };
    static readonly Color Gold = Color.FromRgb(0xF5, 0xC2, 0x42);
    static readonly SolidColorBrush GoldBrush = Freeze(new SolidColorBrush(Gold));

    readonly Grid _page = new();
    readonly Grid _tabBar = new();
    readonly List<GlassButton> _tabs = new();
    readonly Ticker _clock = new(Arctolite.Core.Power.TickKind.Clock) { Interval = TimeSpan.FromMinutes(1) }; // 3.18: on the minute, shared
    int _tab;
    int _build; // bumps on every rebuild, so late background results for an old page are dropped
    DateOnly _day = DateOnly.FromDateTime(DateTime.Now);
    DateOnly _month = new(DateTime.Now.Year, DateTime.Now.Month, 1);
    AlmanacPlace? _place;

    static TimeZoneInfo Tz => TimeZoneInfo.Local;

    public AlmanacWindow(int tab) : base(AlmanacApp.Info, AlmanacApp.Settings.Look, 1040, 780)
    {
        Body.RowDefinitions.Add(new RowDefinition());
        Body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Body.Children.Add(_page);
        Grid.SetRow(_tabBar, 1);
        Body.Children.Add(_tabBar);
        _place = AlmanacApp.Place();
        BuildTabBar();
        LookChanged += () => { BuildTabBar(); ShowTab(_tab); };
        PreviewKeyDown += OnKey;
        // The Moon moves: refresh Today every minute, and roll over at midnight.
        _clock.Tick += (_, _) =>
        {
            var today = DateOnly.FromDateTime(DateTime.Now);
            if (_tab == 0 && !Sheets.IsOpen && (_day == today || _day == today.AddDays(-1) && DateTime.Now.Hour == 0)) { _day = today; ShowTab(0); }
        };
        _clock.Start();
        Closed += (_, _) => _clock.Stop();
        Activated += (_, _) =>
        {
            // Arctolite Weather's place may have changed meanwhile.
            var p = AlmanacApp.Place();
            if (p != _place) { _place = p; if (!Sheets.IsOpen) ShowTab(_tab); }
        };
        SetupSwipe();
        ShowTab(Math.Clamp(tab, 0, 3));
    }

    public void SelectTab(int tab) => ShowTab(Math.Clamp(tab, 0, 3));

    void OnKey(object sender, KeyEventArgs e)
    {
        if (Sheets.IsOpen || e.OriginalSource is TextBox) return;
        if (Keyboard.Modifiers == ModifierKeys.None && e.Key is >= Key.D1 and <= Key.D4) { ShowTab(e.Key - Key.D1); e.Handled = true; }
        else if (e.Key is Key.Left or Key.Right && Keyboard.Modifiers == ModifierKeys.None) { Step(e.Key == Key.Right ? 1 : -1); e.Handled = true; }
        else if (e.Key == Key.T && Keyboard.Modifiers == ModifierKeys.None) { _day = DateOnly.FromDateTime(DateTime.Now); _month = new(_day.Year, _day.Month, 1); ShowTab(_tab); e.Handled = true; }
    }

    /// <summary>A day forward or back on Today, a month on Calendar.</summary>
    void Step(int by)
    {
        if (_tab == 0) { _day = _day.AddDays(by); ShowTab(0); }
        else if (_tab == 1) { _month = _month.AddMonths(by); ShowTab(1, slide: by); }
    }

    /// <summary>A sideways swipe on Today or Calendar steps (touch; the arrow buttons and keys do the same).</summary>
    void SetupSwipe()
    {
        int id = -1;
        Point start = default;
        _page.PreviewTouchDown += (_, e) => { if (id < 0 && _tab is 0 or 1) { id = e.TouchDevice.Id; start = e.GetTouchPoint(_page).Position; } };
        _page.PreviewTouchUp += (_, e) =>
        {
            if (e.TouchDevice.Id != id) return;
            id = -1;
            var p = e.GetTouchPoint(_page).Position;
            double dx = p.X - start.X, dy = p.Y - start.Y;
            if (Math.Abs(dx) > 80 && Math.Abs(dx) > 2 * Math.Abs(dy)) { Step(dx < 0 ? 1 : -1); e.Handled = true; }
        };
        _page.LostTouchCapture += (_, e) => { if (e.TouchDevice.Id == id && e.TouchDevice.Captured is null) id = -1; };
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
            b.Height = 64;
            b.Margin = new Thickness(4, 4, 4, 6);
            Grid.SetColumn(b, i);
            _tabBar.Children.Add(b);
            _tabs.Add(b);
        }
    }

    void ShowTab(int tab, int slide = 0)
    {
        _tab = tab;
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
        // A place far from this PC's time zone: say whose clock the times are on.
        SetSubtitle(_place is null ? "Choose a place"
            : LocalDay.FarFromZone(_place.Point.Longitude, Tz, DateTime.UtcNow) ? _place.Name + " · times in " + LocalDay.OffsetLabel(Tz, DateTime.UtcNow) + " (this PC)"
            : _place.Name);
        AddAction("", "Place", ChoosePlace);
        if (_place is null) { _page.Children.Add(NoPlace()); AddAction(Glyph.More, "Almanac settings", ShowSettingsMenu); return; }
        FrameworkElement content = tab switch
        {
            0 => TodayPage(_place),
            1 => CalendarPage(_place),
            2 => EclipsesPage(_place),
            _ => SkyPage(_place),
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

    void ShowSettingsMenu()
    {
        var items = LookMenuItems(S.Look, l => { S.Look = l; AlmanacApp.Save(); SetLook(l); });
        items.Add(new MenuItemSpec("", "-", null));
        items.Add(new MenuItemSpec(AlmanacApp.Miles ? Glyph.Check : "", "Distances in miles", () => { S.Miles = !AlmanacApp.Miles; AlmanacApp.Save(); ShowTab(_tab); }));
        items.Add(new MenuItemSpec("", "Change place…", ChoosePlace));
        if (S.Latitude is not null) items.Add(new MenuItemSpec("", "Use Arctolite Weather's place", () => { AlmanacApp.UseWeatherPlace(); _place = AlmanacApp.Place(); ShowTab(_tab); }));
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
        var h = Text("Moonrise, sunrise and whether you'll see an eclipse depend on where you are. Add a place in Arctolite Weather, or choose one here.", 15, sub: true, wrap: true);
        h.TextAlignment = TextAlignment.Center;
        h.Margin = new Thickness(0, 8, 0, 18);
        s.Children.Add(h);
        var b = Kit.Pill(P, "", "Choose a Place", Gold, ChoosePlace, filled: true);
        b.HorizontalAlignment = HorizontalAlignment.Center;
        s.Children.Add(b);
        return s;
    }

    async void ChoosePlace()
    {
        var picked = await Sheets.Show<(string Name, double Lat, double Lon)?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("Place", _place is null ? "Search for a town or city." : $"Now: {_place.Name} · {_place.Source}"));
            var box = new GlassTextBox("City or town", "", 17);
            s.Children.Add(box);
            var status = Ui.Text("", 14, Theme.SubText, wrap: true);
            status.Margin = new Thickness(4, 8, 0, 4);
            s.Children.Add(status);
            var results = new StackPanel();
            s.Children.Add(new ScrollViewer { Content = results, MaxHeight = 320, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly });
            int search = 0;
            async void Find()
            {
                int mine = ++search;
                var text = box.Text.Trim();
                results.Children.Clear();
                if (text.Length < 2) { status.Text = ""; return; }
                status.Text = "Searching…";
                try
                {
                    var found = await WeatherService.SearchCity(text);
                    if (mine != search) return;
                    status.Text = found.Count == 0 ? "No places found." : "";
                    foreach (var p in found)
                    {
                        var b = new GlassButton("", p.Detail.Length > 0 ? $"{p.Name}, {p.Detail}" : p.Name) { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignmentLeft = true, Margin = new Thickness(0, 0, 0, 8) };
                        b.Click += () => done((p.Name, p.Lat, p.Lon));
                        results.Children.Add(b);
                    }
                }
                catch (Exception ex) { if (mine == search) status.Text = "Couldn't search: " + ex.Message; }
            }
            var debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
            debounce.Tick += (_, _) => { debounce.Stop(); Find(); };
            box.Box.TextChanged += (_, _) => { debounce.Stop(); debounce.Start(); };
            box.Box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { debounce.Stop(); Find(); } };
            var here = new GlassButton("", "Use My Location");
            here.Click += async () =>
            {
                status.Text = "Asking Windows where this PC is…";
                try
                {
                    var (name, lat, lon) = await WeatherService.CurrentLocationAsync(precise: true);
                    done((name.Length > 0 ? name : "My Location", lat, lon));
                }
                catch (Exception ex) { status.Text = ex.Message; }
            };
            var cancel = new GlassButton(null, "Cancel");
            cancel.Click += () => done(null);
            var buttons = new List<GlassButton> { here };
            if (S.Latitude is not null && AlmanacPlaceFromWeather() is { } w)
            {
                var useWeather = new GlassButton(null, "Use " + w);
                useWeather.Click += () => done(("\u0001", 0, 0));
                buttons.Add(useWeather);
            }
            buttons.Add(cancel);
            s.Children.Add(SheetHost.Buttons(buttons.ToArray()));
            box.Loaded += (_, _) => box.Box.Focus();
            return s;
        }, 560);
        if (picked is not { } p) return;
        if (p.Name == "\u0001") AlmanacApp.UseWeatherPlace();
        else AlmanacApp.SetPlace(p.Name, p.Lat, p.Lon);
        _place = AlmanacApp.Place();
        ShowTab(_tab);
    }

    /// <summary>Arctolite Weather's place name (to offer going back to it), or null.</summary>
    static string? AlmanacPlaceFromWeather()
    {
        try { return SuiteData.Default.WeatherPlaces().FirstOrDefault() is { } w ? (w.Name.Length > 0 ? w.Name : "My Location") : null; }
        catch { return null; }
    }

    // ───────── shared bits ─────────

    static SolidColorBrush Freeze(SolidColorBrush b) { b.Freeze(); return b; }

    string T(DateTime? utc) => utc is { } u ? TimeKit.Time(LocalDay.ToLocal(u, Tz)) : "—";
    static string D(DateTime utc, string format = "ddd d MMM") => LocalDay.ToLocal(utc, Tz).ToString(format, CultureInfo.CurrentCulture);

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
        System.Windows.Documents.Typography.SetNumeralAlignment(v, FontNumeralAlignment.Tabular);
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
        t.HorizontalAlignment = HorizontalAlignment.Center;
        mid.Children.Add(t);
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
