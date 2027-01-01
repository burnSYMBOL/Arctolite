using System.Globalization;
using System.Text;
using Arctolite.Core.Apps.Calendar;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Calendar;

/// <summary>The month's chosen day, the list view, calendar sets, printing, sharing and settings.</summary>
public sealed partial class CalendarWindow
{
    const double DayPanelWidth = 860;
    /// <summary>The day chosen in the month (null: today, or the first).</summary>
    DateTime? _picked; StackPanel? _dayPanel; DispatcherTimer? _single;
    readonly Dictionary<DateTime, (Grid Cell, FitStack Items)> _days = new();
    int _listDays = 60;
    bool Wide => _host.Bounds.Width >= DayPanelWidth || _host.Bounds.Width <= 0 && Width >= DayPanelWidth + 40;
    internal byte[]? LastPrinted { get; private set; }

    // ───────── an event as a row ─────────

    static string RowTime(Occurrence o, DateTime? day = null)
    {
        if (o.AllDay) return "all day"; if (day is { } d && o.Start < d) return o.End.Date > d ? "all day" : "until " + TimeKit.Time(o.End); return o.End == o.Start ? TimeKit.Time(o.Start) : $"{TimeKit.Time(o.Start)} – {(o.End.Date > o.Start.Date && o.End.TimeOfDay > TimeSpan.Zero && o.End - o.Start > TimeSpan.FromHours(14) ? o.End.ToString("ddd ", CultureInfo.CurrentCulture) : "")}{TimeKit.Time(o.End)}";
    }
    Control EventRow(Occurrence o, Action open, bool date = false, bool sheet = false, DateTime? day = null)
    {
        var ink = sheet ? Skin.Text : P.Text; var sub = sheet ? Skin.SubText : P.SubText; var row = new DockPanel { Margin = new Thickness(10, 7, 10, 7) };
        var bar = new Border { Width = 5, CornerRadius = new CornerRadius(2.5), Background = TimeKit.Brush(CalendarApp.ColorOf(o.Event)), Margin = new Thickness(0, 0, 11, 0) }; DockPanel.SetDock(bar, Dock.Left); row.Children.Add(bar);
        var time = Ui.Text((date ? o.Start.ToString("ddd d MMM yyyy", CultureInfo.CurrentCulture) + (o.AllDay ? "" : "  " + TimeKit.Time(o.Start)) : RowTime(o, day)), 13, sub); time.VerticalAlignment = VerticalAlignment.Center; time.Margin = new Thickness(10, 0, 0, 0); if (date || day is null) { DockPanel.SetDock(time, Dock.Right); row.Children.Add(time); }
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; var own = sheet ? null : CalendarApp.TaskOf(o); var title = Ui.Text(own?.Title ?? TitleOf(o.Event), 15, own?.Completed == true ? sub : ink, FontWeights.SemiBold); title.TextTrimming = TextTrimming.CharacterEllipsis; texts.Children.Add(title); if (!date && day is not null) { time.Margin = default; texts.Children.Add(time); }
        if (!string.IsNullOrEmpty(o.Event.Location)) { var at = Ui.Text(o.Event.Location!.Replace('\n', ' '), 13, sub); at.TextTrimming = TextTrimming.CharacterEllipsis; texts.Children.Add(at); } row.Children.Add(texts);
        var b = TimeKit.Pressable(row, open, TitleOf(o.Event)); b.MinHeight = 44; b.HorizontalContentAlignmentLeft = true; if (!sheet) b.OnRightClick(() => ShowMenu(EventMenu(o), null));
        if (CalendarApp.TaskOf(o) is not { } task || sheet) return b; var both = new DockPanel(); var tick = TaskTick(task); DockPanel.SetDock(tick, Dock.Left); both.Children.Add(tick); both.Children.Add(b); return both;
    }

    // ───────── the month's day ─────────

    FrameworkElement MonthWithDay(DateTime month)
    {
        _dayPanel = null; var view = BuildMonth(month); if (!Wide) { _picked = null; return view; }
        _picked ??= DateTime.Today.Year == month.Year && DateTime.Today.Month == month.Month ? DateTime.Today : month;
        var split = new Grid(); split.ColumnDefinitions.Add(new ColumnDefinition()); split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(288) }); split.Children.Add(view); _dayPanel = new StackPanel { Margin = new Thickness(12, 0, 16, 16) };
        var frame = new Border { BorderBrush = P.Line, BorderThickness = new Thickness(1, 0, 0, 0), Child = new ScrollViewer { Content = _dayPanel, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled } }; Grid.SetColumn(frame, 1); split.Children.Add(frame); FillDay(); return split;
    }
    void PickDay(DateTime d)
    {
        if (_dayPanel is not null) { _picked = d; FillDay(); return; }
        // Without room beside the month the day opens, unless a second click follows (that adds an event).
        _single?.Stop(); _single = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(280) }; _single.Tick += (_, _) => { _single!.Stop(); if (_view == 2 && !Sheets.IsOpen) ShowDay(d); }; _single.Start();
    }
    void FillDay()
    {
        if (_dayPanel is not { } s || _picked is not { } day) return; s.Children.Clear();
        foreach (var (d, (cell, _)) in _days) cell.Background = d == day ? P.Card : Brushes.Transparent;
        s.Children.Add(Text(day == DateTime.Today ? "Today" : day == DateTime.Today.AddDays(1) ? "Tomorrow" : day.ToString("dddd", Ci), 20, weight: FontWeights.Bold)); s.Children.Add(Text(day.ToString("d MMMM yyyy", Ci), 14, sub: true));
        var act = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 8) }; var add = new GlassButton(Glyph.Add, "Add") { MinHeight = 38 }; AutomationProperties.SetName(add, "Add an event on this day"); add.Click += () => _ = NewEvent(day.AddHours(day == DateTime.Today ? Math.Min(23, DateTime.Now.Hour + 1) : 9)); var open = new GlassButton(null, "Open day") { MinHeight = 38, Margin = new Thickness(8, 0, 0, 0) }; open.Click += () => ShowDay(day); act.Children.Add(add); act.Children.Add(open); s.Children.Add(act);
        var all = CalendarApp.Occurrences(day, day.AddDays(1), LayerDetail.Month).Where(o => o.OnDay(day)).OrderByDescending(o => o.AllDay).ThenBy(o => o.Start).ToList(); if (all.Count == 0) { var none = Text("Nothing planned. Double-click a day to add an event.", 14, sub: true, wrap: true); none.Margin = new Thickness(0, 8, 0, 0); s.Children.Add(none); return; }
        foreach (var o in all) { var row = EventRow(o, () => _ = ShowDetails(o), day: day); row.Margin = new Thickness(-8, 0, -6, 2); s.Children.Add(row); }
    }

    // ───────── list ─────────

    FrameworkElement BuildList()
    {
        var from = _date.Date; var to = from.AddDays(_listDays); var all = CalendarApp.Occurrences(from, to, LayerDetail.Month); var s = new StackPanel { Margin = new Thickness(20, 0, 20, 24), MaxWidth = 820 };
        GlassButton Wide_(string text, Action act) { var b = new GlassButton(null, text) { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 10) }; b.Click += act; return b; }
        s.Children.Add(Wide_("Earlier", () => { _date = _date.AddDays(-30); _listDays += 30; Rebuild(); }));
        for (var d = from; d < to; d = d.AddDays(1))
        {
            var day = d; var those = all.Where(o => o.OnDay(day) && (o.Start >= day || day == from || !o.AllDay || o.Start < day)).OrderByDescending(o => o.AllDay).ThenBy(o => o.Start).ToList(); if (those.Count == 0 && day != DateTime.Today) continue;
            var head = Ui.Text((day == DateTime.Today ? "Today · " : day == DateTime.Today.AddDays(1) ? "Tomorrow · " : "") + day.ToString(day.Year == DateTime.Today.Year ? "dddd d MMMM" : "dddd d MMMM yyyy", Ci) + (S.WeekNumbers && (day.DayOfWeek == TimeKit.FirstDay || day == from) ? $"  · week {ISOWeek.GetWeekOfYear(day)}" : ""), 15, day == DateTime.Today ? TimeKit.Red : P.Text, FontWeights.Bold);
            var press = TimeKit.Pressable(head, () => ShowDay(day), day.ToString("D", Ci)); press.HorizontalContentAlignmentLeft = true; press.MinHeight = 38; press.Margin = new Thickness(0, 8, 0, 2); press.Padding = new Thickness(6, 0, 6, 0); s.Children.Add(press);
            if (those.Count == 0) { var none = Text("Nothing planned", 14, sub: true); none.Margin = new Thickness(10, 0, 0, 6); s.Children.Add(none); continue; }
            var card = new StackPanel(); foreach (var o in those) card.Children.Add(EventRow(o, () => _ = ShowDetails(o), day: day)); s.Children.Add(Card(card, 14, new Thickness(4)));
        }
        if (all.Count == 0) { var none = Text("Nothing planned in these days. Click + to add an event.", 15, sub: true, wrap: true); none.Margin = new Thickness(10, 12, 0, 12); s.Children.Add(none); }
        s.Children.Add(Wide_("Later", () => { _listDays += 60; Rebuild(); })); var p = Pager(s, scrolls: true); double keep = _keepList; bool same = _listFor == from; _listFor = from; p.Loaded += (_, _) => { if (same) p.ScrollToVerticalOffset(keep); }; p.ScrollChanged += (_, _) => { if (p.IsLoaded) _keepList = p.VerticalOffset; }; return p;
    }
    double _keepList; DateTime _listFor;

    // ───────── calendar sets ─────────

    static List<string> ShownNow() => CalendarApp.Data.Calendars.Where(c => c.Visible).Select(c => c.Id).Concat(CalendarLayers.All.Where(CalendarLayers.IsOn).Select(l => CalendarLayers.Prefix + l)).ToList();
    static bool IsShown(CalendarSet x) { var have = CalendarApp.Data.Calendars.Select(c => c.Id).Concat(CalendarLayers.All.Select(l => CalendarLayers.Prefix + l)).ToHashSet(); return ShownNow().ToHashSet().SetEquals(x.Shown.Where(have.Contains)); }
    void UseSet(CalendarSet x) { var want = x.Shown.ToHashSet(); foreach (var c in CalendarApp.Data.Calendars) c.Visible = want.Contains(c.Id); foreach (var l in CalendarLayers.All) if (CalendarLayers.IsOn(l) != want.Contains(CalendarLayers.Prefix + l)) CalendarLayers.Pref(l).On = !CalendarLayers.IsOn(l); CalendarLayers.Invalidate(); CalendarApp.Save(); }
    void SetsMenu()
    {
        var items = S.Sets.Select(x => new MenuItemSpec(IsShown(x) ? Glyph.Check : "sf:square.stack", x.Name, () => { UseSet(x); Toast($"Showing “{x.Name}”"); })).ToList();
        if (items.Count > 0) items.Add(new("-", "-", null)); items.Add(new(Glyph.Add, "Save what's shown as a set…", () => _ = SaveSet())); if (S.Sets.Count > 0) items.Add(new(Glyph.Delete, "Delete a set…", () => _ = DeleteSet()));
        ShowMenu(items, Actions.Children.OfType<FrameworkElement>().LastOrDefault(), "Calendar sets");
    }
    async Task SaveSet()
    {
        if (await Sheets.Prompt("Save what's shown as a set", "Name, like Work or Family", "") is not { } n || n.Trim().Length == 0) return; n = n.Trim(); var had = S.Sets.FirstOrDefault(x => x.Name.Equals(n, StringComparison.CurrentCultureIgnoreCase)); if (had is not null && !await Sheets.Confirm("Replace the set?", $"“{had.Name}” is there already.", "Replace")) return;
        if (had is null) S.Sets.Add(had = new CalendarSet { Name = n }); had.Shown = ShownNow(); CalendarApp.SaveSettings(); Toast($"Saved “{n}”: choose it in ⋯ › Calendar sets");
    }
    async Task DeleteSet() { int i = await TimeKit.PickOne(Sheets, "Delete a set", S.Sets.Select(x => x.Name).ToList(), -1, "Its calendars stay as they are."); if (i < 0) return; var x = S.Sets[i]; S.Sets.RemoveAt(i); CalendarApp.SaveSettings(); Toast($"Deleted “{x.Name}”", "Undo", () => { S.Sets.Insert(Math.Min(i, S.Sets.Count), x); CalendarApp.SaveSettings(); }); }
    void SetChips(StackPanel into, Action again, Action save)
    {
        var wrap = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) }; foreach (var x in S.Sets) { bool on = IsShown(x); var b = new GlassButton(null, x.Name, accent: on) { Margin = new Thickness(0, 0, 8, 8) }; AutomationProperties.SetName(b, "Show " + x.Name + " only"); b.Click += () => { UseSet(x); again(); }; wrap.Children.Add(b); }
        var add = new GlassButton("sf:square.stack", "Save as a set…") { Margin = new Thickness(0, 0, 8, 8) }; add.Click += save; wrap.Children.Add(add); into.Children.Add(wrap);
    }

    // ───────── printing and sharing ─────────

    (DateTime From, DateTime To) Shown() => _view switch { 0 => (_date.Date, _date.Date.AddDays(1)), 1 => (TimeKit.WeekStart(_date), TimeKit.WeekStart(_date).AddDays(7)), 2 => (new DateTime(_date.Year, _date.Month, 1), new DateTime(_date.Year, _date.Month, 1).AddMonths(1)), 3 => (new DateTime(_date.Year, 1, 1), new DateTime(_date.Year + 1, 1, 1)), _ => (_date.Date, _date.Date.AddDays(_listDays)) };
    string ShownName() { var (a, b) = Shown(); return _view switch { 0 => a.ToString("D", Ci), 1 => $"Week {ISOWeek.GetWeekOfYear(_date)}, {a.ToString("d MMM", Ci)} – {b.AddDays(-1).ToString("d MMM yyyy", Ci)}", 2 => a.ToString("MMMM yyyy", Ci), 3 => a.Year.ToString(Ci), _ => $"{a.ToString("d MMM", Ci)} – {b.AddDays(-1).ToString("d MMM yyyy", Ci)}" }; }
    IEnumerable<(DateTime Day, List<Occurrence> Events)> ShownDays() { var (a, b) = Shown(); var all = CalendarApp.Occurrences(a, b, LayerDetail.Month); for (var d = a; d < b; d = d.AddDays(1)) { var day = d; var those = all.Where(o => o.OnDay(day)).OrderByDescending(o => o.AllDay).ThenBy(o => o.Start).ToList(); if (those.Count > 0) yield return (day, those); } }
    void Print()
    {
        var p = new Paper().Title(ShownName()); bool any = false;
        foreach (var (day, events) in ShownDays()) { any = true; p.Heading(day.ToString("dddd d MMMM", Ci)); foreach (var o in events) { p.Line(RowTime(o, day) + "   " + TitleOf(o.Event), "dot", 0, Skin.Parse(CalendarApp.ColorOf(o.Event), Avalonia.Media.Colors.Black) is var c ? 0xFF000000 | (uint)c.R << 16 | (uint)c.G << 8 | c.B : 0xFF000000); if (!string.IsNullOrEmpty(o.Event.Location)) p.Small(o.Event.Location!.Replace('\n', ' '), 1); } }
        if (!any) p.Line("Nothing planned."); var pdf = LastPrinted = p.Pdf(ShownName()); if (!Pdf.Print(pdf, ShownName(), this) && !MacApp.Headless) Toast("The print window couldn't be opened.");
    }
    void ShareShown()
    {
        var b = new StringBuilder(ShownName()).Append('\n'); bool any = false; foreach (var (day, events) in ShownDays()) { any = true; b.Append('\n').Append(day.ToString("dddd d MMMM", Ci)).Append('\n'); foreach (var o in events) b.Append("• ").Append(RowTime(o, day)).Append("  ").Append(TitleOf(o.Event)).Append(string.IsNullOrEmpty(o.Event.Location) ? "" : ", " + o.Event.Location!.Replace('\n', ' ')).Append('\n'); }
        if (!any) { Toast("There's nothing to share here."); return; } if (!ShareMenu.Text(Actions, b.ToString())) { _ = Ui.Copy(this, b.ToString()); Toast("Copied as text"); }
    }

    // ───────── settings ─────────

    static readonly int[] Lengths = { 15, 30, 45, 60, 90, 120 };
    public void ShowSettings() => _ = SettingsSheet(S.Look, SetAppLook, s =>
    {
        Control Line(string title, string detail, Control right) { var g = new DockPanel { Margin = new Thickness(0, 12, 0, 0) }; DockPanel.SetDock(right, Dock.Right); right.VerticalAlignment = VerticalAlignment.Center; g.Children.Add(right); var x = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) }; x.Children.Add(Ui.Text(title, 15)); if (detail != "") x.Children.Add(Ui.Text(detail, 13, Skin.SubText, wrap: true)); g.Children.Add(x); return g; }
        s.Children.Add(SettingsCaption("Alerts"));
        s.Children.Add(SwitchRow("Alerts before events", "macOS shows them with Calendar closed, too: up to 60 at a time, the next one of every event first, topped up when Calendar opens. A sleeping Mac isn't woken, and a Focus can hold them back.", S.Notifications, v => { S.Notifications = v; CalendarApp.Save(); }));
        if (Notices.Leave == NoticeLeave.Refused) s.Children.Add(Ui.Text("Notifications are off for Calendar in System Settings, so no alert is shown.", 13, TimeKit.Red, wrap: true));
        var open = new GlassButton(null, "Notification Settings…") { Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        open.Click += Notices.OpenSettings;
        s.Children.Add(open);
        s.Children.Add(SettingsCaption("Events and views"));
        var length = new GlassButton(null, Zones.Minutes(S.NewLength)); AutomationProperties.SetName(length, "Length of new events"); length.Click += async () => { int i = await TimeKit.PickOne(Sheets, "New events last", Lengths.Select(Zones.Minutes).ToList(), Array.IndexOf(Lengths, S.NewLength)); if (i < 0) return; S.NewLength = Lengths[i]; length.Text = Zones.Minutes(S.NewLength); AutomationProperties.SetName(length, "Length of new events"); CalendarApp.SaveSettings(); };
        s.Children.Add(Line("New events last", "", length));
        s.Children.Add(SwitchRow("Hide weekends", "In the week view.", S.HideWeekends, v => { S.HideWeekends = v; CalendarApp.SaveSettings(); CalendarApp.NotifyChanged(); }));
        s.Children.Add(SwitchRow("Week numbers", "In the month and the list.", S.WeekNumbers, v => { S.WeekNumbers = v; CalendarApp.SaveSettings(); CalendarApp.NotifyChanged(); }));
        string ZoneName() => TimeZoneMap.Find(S.SecondZone) is { } z ? Zones.City(z) : "None"; var zone = new GlassButton(null, ZoneName()); AutomationProperties.SetName(zone, "Second time zone"); zone.Click += async () => { if (S.SecondZone is not null && await Sheets.Pick("Second time zone", [("sf:globe", "Choose another…"), (Glyph.Close, "Show only this one's hours")]) is var w && w != 0) { if (w == 1) S.SecondZone = null; } else if (await Zones.Pick(Sheets, "Second time zone", TimeZoneMap.Find(S.SecondZone)) is { } z) S.SecondZone = TimeZoneMap.Key(z); zone.Text = ZoneName(); AutomationProperties.SetName(zone, "Second time zone"); CalendarApp.SaveSettings(); CalendarApp.NotifyChanged(); };
        s.Children.Add(Line("Second time zone", "Its hours stand beside yours in the day and week views.", zone));
        s.Children.Add(SwitchRow("Side bar", "A small month and your calendars, beside the days.", S.SideBar, v => { S.SideBar = v; CalendarApp.SaveSettings(); CalendarApp.NotifyChanged(); }));
        s.Children.Add(SwitchRow("Reminders", "Those with a date, from Arctolite Reminders. They can be ticked off here; everything else is changed there.", S.Reminders, CalendarApp.ShowTasks));
        s.Children.Add(SettingsCaption("Menu bar"));
        s.Children.Add(SwitchRow("Stay in the menu bar", "The next days behind a small icon, and a button to join a video call. Closing the window then leaves the app running.", S.MenuBar, v => { S.MenuBar = v; CalendarApp.SaveSettings(); CalendarStay.Update(); }));
        s.Children.Add(SwitchRow("Next event beside the icon", "Its name and how long until then.", S.MenuBarText, v => { S.MenuBarText = v; CalendarApp.SaveSettings(); CalendarStay.Update(); }));
        var keys = new GlassButton(null, CalendarStay.KeyLabel); AutomationProperties.SetName(keys, "Change the shortcut"); var trouble = Ui.Text("", 12, TimeKit.Red, wrap: true); void Told() { keys.Text = CalendarStay.KeyLabel; AutomationProperties.SetName(keys, "Change the shortcut"); trouble.Text = CalendarStay.Trouble ?? ""; trouble.IsVisible = CalendarStay.Trouble is not null; keys.IsEnabled = S.QuickEntry; }
        s.Children.Add(SwitchRow("Shortcut for a new event", "Opens a small bar over whatever you're doing: type “Lunch with Sam tomorrow 1–2pm”. Works while the app runs.", S.QuickEntry, v => { S.QuickEntry = v; CalendarApp.SaveSettings(); CalendarStay.TakeKeys(); CalendarStay.Update(); Told(); }));
        keys.Click += async () => { QuickKeys.Release(); if (await ShortcutSheet.Ask(Sheets, CalendarStay.Keys, S.QuickKeyName, CalendarSettings.UsualKeys, "K") is { } k) { S.QuickKey = k.Keys.Code; S.QuickMods = k.Keys.Mods; S.QuickKeyName = k.Name; CalendarApp.SaveSettings(); } CalendarStay.TakeKeys(true); CalendarStay.Update(); Told(); }; s.Children.Add(Line("Its keys", "", keys)); s.Children.Add(trouble); Told();
        s.Children.Add(SwitchRow("Open at login", "So the menu bar icon and the shortcut are there from the start.", AtLogin.On, v => { if (!AtLogin.Set(v)) Toast("macOS didn't allow it. You can add the app in System Settings › General › Login Items.", "Open", AtLogin.OpenSettings); }));
        s.Children.Add(SettingsCaption("Going online"));
        s.Children.Add(Ui.Text("Calendar goes online only for calendars you subscribe to, for a place you search for, and for the layers that say so (tides, weather history, other countries' holidays, the pressure forecast) once you switch them on. The Mac's calendars are kept in step by macOS itself.", 13, Skin.SubText, wrap: true));
    });
}
