using System.Globalization;
using System.IO;
using Arctolite.Core.Apps.Calendar;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Calendar;

/// <summary>
/// One Arctolite Calendar window: Day / Week / Month / Year views, swipe (or ← →) for the previous and next,
/// Today, pinch or ⌘ and scroll to zoom hours. At the left the side bar. Keys: T today, G go to a date, D W M Y (or ⌘1–4) views, ⌘N new event, ⌘F search,
/// ⌘O import.
/// </summary>
public sealed partial class CalendarWindow : AppWindow, ISwipeTarget
{
    static CalendarSettings S => CalendarApp.Settings;
    static readonly string[] ViewNames = { "Day", "Week", "Month", "Year", "List" };

    DateTime _date = DateTime.Today;
    int _view;
    readonly Grid _host = new() { ClipToBounds = true };
    readonly TranslateTransform _slide = new();
    /// <summary>Says so when macOS isn't allowed to show the alerts.</summary>
    readonly Border _leave = new() { Margin = new Thickness(20, 0, 20, 10), IsVisible = false };
    Segmented _views;
    readonly DockPanel _bar;
    readonly DispatcherTimer _minute = new(DispatcherPriority.Background);
    readonly Sight _sight;
    internal Sight Sight => _sight;
    internal bool Ticks => _minute.IsEnabled;
    internal string? Heading => TitleText.Text;
    internal bool InSheet => Sheets.IsOpen;

    public CalendarWindow() : base(CalendarApp.Info, CalendarApp.Settings.Look, 1340, 820)
    {
        _view = Math.Clamp(S.View, 0, 4); CalFiles.Tidy(CalendarApp.Data);
        Body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Body.RowDefinitions.Add(new RowDefinition());
        SideBar();

        // Toolbar: ‹ Today ›   Day | Week | Month | Year
        var bar = _bar = new DockPanel { Margin = new Thickness(20, 0, 20, 10) };
        var nav = new StackPanel { Orientation = Orientation.Horizontal };
        var prev = IconButton(Glyph.ChevronLeft, "Previous", () => Go(-1), 44);
        prev.Margin = new Thickness(0);
        var today = new GlassButton(null, "Today") { Margin = new Thickness(6, 0, 6, 0), MinHeight = 44 };
        today.Click += GoToday;
        var next = IconButton(Glyph.ChevronRight, "Next", () => Go(1), 44);
        next.Margin = new Thickness(0);
        nav.Children.Add(prev);
        nav.Children.Add(today);
        nav.Children.Add(next);
        DockPanel.SetDock(nav, Dock.Left);
        bar.Children.Add(nav);
        _views = AddViews();
        Grid.SetColumn(bar, 1); Grid.SetColumn(_leave, 1); Grid.SetColumn(_host, 1);
        Body.Children.Add(bar);
        Grid.SetRow(_leave, 1);
        Body.Children.Add(_leave);
        Grid.SetRow(_host, 2);
        _host.RenderTransform = _slide;
        Body.Children.Add(_host);

        AddAction(Glyph.Search, "Search (⌘F)", () => _ = Search());
        AddAction("", "Calendars", () => _ = ManageCalendars());
        AddAction(SkyGlyph, "Sky & Earth: sun, moon, planets, tides, climate", ToggleSky);
        AddAction(Glyph.Add, "New event (⌘N)", () => _ = NewEvent(null));
        AddAction(Glyph.More, "More", MoreMenu);

        Action changed = () => { if (!Sheets.IsOpen) Rebuild(); else _dirty = true; };
        CalendarApp.Changed += changed;
        Sheets.AllClosed += () => { if (_dirty) { _dirty = false; Rebuild(); } };
        Closed += (_, _) => { CalendarApp.Changed -= changed; Notices.LeaveChanged -= changed; _minute.Stop(); };
        LookChanged += () => { _bar.Children.Remove(_views); _views = AddViews(); foreach (var b in nav.Children.OfType<GlassButton>()) b.SetForeground(P.Text); Rebuild(); };
        // The "now" line and the day change, just after each full minute, and only while somebody can see the window.
        _sight = new Sight(this);
        void Wait() { _minute.Stop(); if (!_sight.Seen) return; var now = DateTime.Now; _minute.Interval = TimeSpan.FromMilliseconds(60000 - now.Second * 1000 - now.Millisecond + 20); _minute.Start(); }
        void Minute() { _nowTick?.Invoke(); if (_lastToday != DateTime.Today && !Sheets.IsOpen) { _lastToday = DateTime.Today; Rebuild(); } Wait(); }
        _minute.Tick += (_, _) => Minute();
        _sight.Changed += Minute;
        Opened += (_, _) => Wait();
        Notices.LeaveChanged += changed;
        Bar = new MenuBar(() => Sheets.IsOpen)
            .Add("File", new("New Event…", () => _ = NewEvent(null), Key.N), new("Import .ics File…", () => _ = PickImport(), Key.O), new("Export Calendars…", () => _ = ExportSheet(), Key.E), new("Print…", Print, Key.P), new("Calendars…", () => _ = ManageCalendars(), Key.L))
            .Add("Edit", new("Undo", () => Text_(t => t.Undo(), () => _ = Back(null)), Key.Z), new("Redo", () => Text_(t => t.Redo(), () => _ = Again()), Key.Z, KeyModifiers.Meta | KeyModifiers.Shift))
            .Add("View", new("Day", () => SetView(0), Key.D1), new("Week", () => SetView(1), Key.D2), new("Month", () => SetView(2), Key.D3), new("Year", () => SetView(3), Key.D4), new("List", () => SetView(4), Key.D5), new("Go to Today", GoToday, Key.T), new("Go to Date…", () => _ = AskDate(), Key.T, KeyModifiers.Meta | KeyModifiers.Shift), new("Show or Hide the Side Bar", ToggleSide, Key.S, KeyModifiers.Meta | KeyModifiers.Alt), new("Search…", () => _ = Search(), Key.F), new("Refresh Subscriptions", () => _ = RefreshAll(), Key.R));
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        _host.SizeChanged += (_, e) =>
        {
            if (_view == 2 && (e.PreviousSize.Width >= DayPanelWidth) != (e.NewSize.Width >= DayPanelWidth) && !Sheets.IsOpen) { Rebuild(); return; }
            if (_view == 0 && S.SkyPanel && (e.PreviousSize.Width >= SkyDockWidth) != (e.NewSize.Width >= SkyDockWidth) && !Sheets.IsOpen) Rebuild();
        };
        Activated += (_, _) => Notices.Look();
        Rebuild();
    }

    Segmented AddViews()
    {
        var v = new Segmented(ViewNames, _view, P.Card, new SolidColorBrush(Color.FromArgb(0x60, 0x80, 0x80, 0x88)), P.Text) { HorizontalAlignment = HorizontalAlignment.Right };
        v.Changed += SetView;
        _bar.Children.Add(v);
        return v;
    }

    bool _dirty;
    DateTime _lastToday = DateTime.Today;
    Action? _nowTick;

    public void BringForward()
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    /// <summary>The menu bar and its ⌘ keys.</summary>
    public MenuBar Bar { get; }

    void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.Handled || Sheets.IsOpen || Bar.Handle(e) || e.Source is TextBox || e.KeyModifiers is not (KeyModifiers.None or KeyModifiers.Shift)) return;
        switch (e.Key)
        {
            case Key.Left or Key.PageUp: Go(-1); break;
            case Key.Right or Key.PageDown: Go(1); break;
            case Key.T: GoToday(); break;
            case Key.G: _ = AskDate(); break;
            case Key.D: SetView(0); break;
            case Key.W: SetView(1); break;
            case Key.M: SetView(2); break;
            case Key.Y: SetView(3); break;
            case Key.L: SetView(4); break;
            case Key.Enter when _view == 2 && _picked is { } day: ShowDay(day); break;
            case Key.OemPlus or Key.Add: Zoom(1.2, null); break;
            case Key.OemMinus or Key.Subtract: Zoom(1 / 1.2, null); break;
            default: return;
        }
        e.Handled = true;
    }

    /// <summary>⌘Z in a text field is the field's own.</summary>
    void Text_(Action<TextBox> field, Action else_) { if (FocusManager?.GetFocusedElement() is TextBox t) field(t); else else_(); }

    void SetView(int v)
    {
        _view = Math.Clamp(v, 0, 4); if (_view == 2) _picked = null;
        _views.Select(_view, false);
        S.View = _view;
        CalendarApp.SaveSettings();
        Rebuild();
    }

    void GoToday()
    {
        int dir = DateTime.Today.CompareTo(_date.Date);
        _date = DateTime.Today; _picked = null; _listDays = 60;
        Rebuild(dir);
    }

    /// <summary>Previous (-1) or next (+1) day, week, month or year.</summary>
    void Go(int dir)
    {
        _date = _view switch
        {
            0 => _date.AddDays(dir),
            1 => _date.AddDays(7 * dir),
            2 or 4 => new DateTime(_date.Year, _date.Month, 1).AddMonths(dir),
            _ => new DateTime(_date.Year + dir, Math.Min(_date.Month, 12), 1),
        };
        _picked = null; _listDays = 60; Rebuild(dir);
    }
    internal void OpenDay(DateTime d) => ShowDay(d);

    void ShowDay(DateTime d)
    {
        _date = d.Date;
        _view = 0;
        _views.Select(0, false);
        S.View = 0;
        CalendarApp.SaveSettings();
        Rebuild();
    }

    void ShowMonth(DateTime d)
    {
        _date = new DateTime(d.Year, d.Month, 1);
        _view = 2;
        _views.Select(2, false);
        S.View = 2;
        CalendarApp.SaveSettings();
        Rebuild();
    }

    /// <summary>Builds the current view again; <paramref name="slide"/> slides it in from the right (1) or left (-1).</summary>
    void Rebuild(int slide = 0)
    {
        Background = WindowBackground;
        foreach (var b in Actions.Children.OfType<GlassButton>()) b.SetForeground(P.Text);
        _leave.Child = LeaveNote();
        _leave.IsVisible = _leave.Child is not null;
        BuildSide();
        // The same hours stay in view when only the events changed.
        _keepHours = slide == 0 && _view < 2 && _shown == (_view, _date) ? _timelineScroll is { IsLoaded: true } t ? t.VerticalOffset / S.HourHeight : _keepHours : null;
        _shown = (_view, _date);
        _host.Children.Clear();
        _nowTick = null;
        var ci = CultureInfo.CurrentCulture;
        FrameworkElement view;
        switch (_view)
        {
            case 0:
                TitleText.Text = _date.ToString("d MMMM yyyy", ci);
                SetSubtitle(_date.ToString("dddd", ci) + (_date == DateTime.Today ? " · Today" : ""));
                view = BuildTimeline(_date, 1);
                if (S.SkyPanel && _host.Bounds.Width >= SkyDockWidth)
                {
                    // The Sky & Earth panel beside the day.
                    var split = new Grid();
                    split.ColumnDefinitions.Add(new ColumnDefinition());
                    split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(360) });
                    split.Children.Add(view);
                    var panel = new ScrollViewer
                    {
                        Content = SkyPanel(_date, P.Text, P.SubText, sheet: false), VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Padding = new Thickness(16, 0, 20, 16),
                    };
                    var frame = new Border { Child = panel, BorderBrush = P.Line, BorderThickness = new Thickness(1, 0, 0, 0) };
                    Grid.SetColumn(frame, 1);
                    split.Children.Add(frame);
                    view = split;
                }
                break;
            case 1:
                var ws = TimeKit.WeekStart(_date);
                var we = ws.AddDays(6);
                TitleText.Text = ws.Month == we.Month ? ws.ToString("MMMM yyyy", ci) : ws.Year == we.Year ? $"{ws:MMM} – {we:MMM yyyy}" : $"{ws:MMM yyyy} – {we:MMM yyyy}";
                SetSubtitle("Week " + ISOWeek.GetWeekOfYear(_date));
                view = S.HideWeekends ? BuildTimeline(ws.AddDays(((int)DayOfWeek.Monday - (int)ws.DayOfWeek + 7) % 7), 5) : BuildTimeline(ws, 7);
                break;
            case 2:
                TitleText.Text = _date.ToString("MMMM", ci);
                SetSubtitle(_date.Year.ToString(ci) + (CalendarLayers.NormalsText(_date.Month) is { } normals ? " · " + normals : ""));
                view = MonthWithDay(new DateTime(_date.Year, _date.Month, 1));
                break;
            case 3:
                TitleText.Text = _date.Year.ToString(ci);
                SetSubtitle(null);
                view = BuildYear(_date.Year);
                break;
            default:
                TitleText.Text = _date == DateTime.Today ? "From today" : "From " + _date.ToString("d MMMM", ci);
                SetSubtitle($"to {_date.AddDays(_listDays - 1).ToString("d MMMM yyyy", ci)}");
                view = BuildList();
                break;
        }
        TitleText.Foreground = P.Text;
        _host.Children.Add(view);
        if (slide != 0 && Anim.Active)
        {
            Anim.Set(_slide, TranslateTransform.XProperty, slide * Math.Max(80, _host.Bounds.Width * 0.25));
            view.Opacity = 0.3;
            Anim.To(_slide, TranslateTransform.XProperty, 0, 300, Anim.Spring);
            Anim.Fade(view, 1, 200);
        }
        else Anim.Set(_slide, TranslateTransform.XProperty, 0);
    }

    double? _keepHours;
    (int, DateTime) _shown = (-1, default);

    FrameworkElement? LeaveNote()
    {
        if (Notices.Leave != NoticeLeave.Refused || !S.Notifications || CalendarApp.Data.Events.All(e => e.Alerts.Count == 0)) return null;
        var row = new DockPanel();
        var b = new GlassButton(null, "Open Settings…") { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        b.Click += Notices.OpenSettings;
        DockPanel.SetDock(b, Dock.Right);
        row.Children.Add(b);
        row.Children.Add(Text("Notifications are off for Calendar, so macOS won't tell you before an event.", 14, wrap: true));
        return Card(row, 14, new Thickness(16, 12, 12, 12));
    }

    // ───────── swipe ─────────

    public void Move(double dx) => Anim.Set(_slide, TranslateTransform.XProperty, dx * 0.9);

    public void End(double dx, double velocity)
    {
        double w = Math.Max(1, _host.Bounds.Width);
        if (dx < -w * 0.18 || velocity < -0.7) Go(1);
        else if (dx > w * 0.18 || velocity > 0.7) Go(-1);
        else Anim.To(_slide, TranslateTransform.XProperty, 0, 260, Anim.Spring);
    }

    /// <summary>A scroll view that swipes this window's pages; vertical scrolling only when the content needs it.</summary>
    SwipeScroller Pager(UIElement content, bool scrolls)
    {
        var s = new SwipeScroller { Content = content, SwipeTargetAt = _ => this };
        if (!scrolls) s.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
        return s;
    }

    // ───────── more ─────────

    void MoreMenu()
    {
        var items = new List<MenuItemSpec>
        {
            new(Glyph.Download, "Import .ics file…", () => _ = PickImport(), Hint: "⌘O"),
            new(Glyph.Upload, "Export calendars…", () => _ = ExportSheet()),
            new("sf:printer", "Print…", Print, Hint: "⌘P"),
            new("sf:square.and.arrow.up", "Share this " + (_view switch { 0 => "day", 1 => "week", 2 => "month", 3 => "year", _ => "list" }), ShareShown),
            new(Glyph.Refresh, "Refresh subscriptions", () => _ = RefreshAll(), Enabled: CalendarApp.Data.Calendars.Any(c => c.Kind == CalendarKind.Subscription)),
            new("-", "-", null),
            new("sf:arrow.uturn.backward", "Undo", () => _ = Back(null), Enabled: CalPast.Last is not null, Hint: "⌘Z"),
            new("sf:calendar", "Go to date…", () => _ = AskDate(), Hint: "G"),
            new(S.SideBar ? Glyph.Check : "sf:sidebar.left", "Side bar", ToggleSide),
            new("sf:square.stack", "Calendar sets…", SetsMenu),
            new("", "Default alerts…", () => _ = DefaultAlerts()),
            new(S.Notifications ? Glyph.Check : "", "Alerts", () => { S.Notifications = !S.Notifications; CalendarApp.Save(); }),
            new(S.HideWeekends ? Glyph.Check : "", "Hide weekends", () => { S.HideWeekends = !S.HideWeekends; CalendarApp.SaveSettings(); Rebuild(); }),
            new(S.WeekNumbers ? Glyph.Check : "", "Week numbers", () => { S.WeekNumbers = !S.WeekNumbers; CalendarApp.SaveSettings(); Rebuild(); }),
            new(Glyph.Settings, "Settings…", ShowSettings, Hint: "⌘,"),
            new("-", "-", null),
        };
        items.AddRange(LookMenuItems(S.Look, SetAppLook));
        ShowMenu(items, Actions.Children.OfType<FrameworkElement>().LastOrDefault(), "Calendar");
    }

    void SetAppLook(AppLook look)
    {
        S.Look = look;
        CalendarApp.SaveSettings();
        SetLook(look);
    }

    async Task RefreshAll()
    {
        Toast("Refreshing…");
        int failed = 0;
        foreach (var c in CalendarApp.Data.Calendars.Where(c => c.Kind == CalendarKind.Subscription).ToList())
            if (await CalendarApp.Refresh(c, force: true) is not null) failed++;
        Toast(failed == 0 ? "Subscriptions are up to date" : $"{failed} subscription{(failed == 1 ? "" : "s")} couldn't be refreshed");
    }

    async Task PickImport()
    {
        if ((await Pick.Files(this, "Import events", "Calendar files", false, "ics", "ical", "ifb")).FirstOrDefault() is { } f) await ImportFile(f);
    }

    /// <summary>Imports an .ics file into a calendar you choose (or a new one named after the file).</summary>
    public async Task ImportFile(string path)
    {
        IcsCalendar cal;
        try { cal = await Task.Run(() => IcsParser.Parse(File.ReadAllText(path))); }
        catch (Exception ex) { await Sheets.Confirm("Couldn't read the file", ex.Message, "OK"); return; }
        int count = cal.Events.Count(e => e.RecurrenceId is null);
        if (count == 0) { await Sheets.Confirm("No events", cal.Todos.Count > 0 ? "This file has reminders, not events — open it with Arctolite Reminders." : "There are no events in this file.", "OK"); return; }
        var locals = CalendarApp.LocalCalendars.ToList();
        var newName = cal.Name ?? Path.GetFileNameWithoutExtension(path);
        var options = locals.Select(c => c.Name).Append($"New calendar “{newName}”").ToList();
        int i = await TimeKit.PickOne(Sheets, $"Import {count} event{(count == 1 ? "" : "s")}", options, -1, "Add them to:");
        if (i < 0) return;
        CalendarInfo into;
        if (i < locals.Count) into = locals[i];
        else
        {
            into = new CalendarInfo { Name = newName, Color = cal.Color ?? TimeKit.Colors[CalendarApp.Data.Calendars.Count % TimeKit.Colors.Length] };
            CalendarApp.Data.Calendars.Add(into);
        }
        int n = CalendarApp.Import(cal, into);
        if (cal.Events.FirstOrDefault(e => e.RecurrenceId is null) is { } first) { _date = first.Start.Date; Rebuild(); }
        Toast($"Imported {n} event{(n == 1 ? "" : "s")} into {into.Name}");
    }

    async Task ExportSheet()
    {
        var cals = CalendarApp.Data.Calendars.Where(c => c.Kind != CalendarKind.Windows).ToList();
        var options = cals.Select(c => c.Name).Prepend("All calendars").ToList();
        int i = await TimeKit.PickOne(Sheets, "Export", options, -1, "Save as an .ics file that other calendar apps can import.");
        if (i < 0) return;
        var chosen = i == 0 ? cals : new List<CalendarInfo> { cals[i - 1] };
        if (await Pick.Save(this, "Export", (i == 0 ? "Calendars" : Safe(chosen[0].Name)) + ".ics", "ics") is not { } to) return;
        try { await File.WriteAllTextAsync(to, CalendarApp.Export(chosen)); Toast("Exported"); }
        catch (Exception ex) { Toast("Couldn't export: " + ex.Message); }
    }

    async Task DefaultAlerts()
    {
        var timed = CalendarApp.TimedAlertChoices.Select(m => CalendarApp.AlertText(m, false)).Prepend("None").ToList();
        int cur = S.DefaultAlerts.Count == 0 ? 0 : Array.IndexOf(CalendarApp.TimedAlertChoices, S.DefaultAlerts[0]) + 1;
        int i = await TimeKit.PickOne(Sheets, "Default alert for events", timed, cur);
        if (i >= 0) S.DefaultAlerts = i == 0 ? new() : new() { CalendarApp.TimedAlertChoices[i - 1] };
        var allDay = CalendarApp.AllDayAlertChoices.Select(m => CalendarApp.AlertText(m, true)).Prepend("None").ToList();
        cur = S.DefaultAllDayAlerts.Count == 0 ? 0 : Array.IndexOf(CalendarApp.AllDayAlertChoices, S.DefaultAllDayAlerts[0]) + 1;
        i = await TimeKit.PickOne(Sheets, "Default alert for all-day events", allDay, cur);
        if (i >= 0) S.DefaultAllDayAlerts = i == 0 ? new() : new() { CalendarApp.AllDayAlertChoices[i - 1] };
        CalendarApp.SaveSettings();
    }

    /// <summary>Opens an event (from a notification): its day, then its details.</summary>
    public void ShowEvent(string uid, DateTime when)
    {
        ShowDay(when.Date);
        var occ = CalendarApp.Occurrences(when.Date.AddDays(-1), when.Date.AddDays(2)).FirstOrDefault(o => o.Event.Uid == uid && Math.Abs((o.Start - when).TotalMinutes) < 2)
                  ?? CalendarApp.Occurrences(when.Date, when.Date.AddDays(1)).FirstOrDefault(o => o.Event.Uid == uid);
        if (occ is not null) _ = ShowDetails(occ);
    }
}
