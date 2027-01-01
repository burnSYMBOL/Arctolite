using System.Globalization;
using System.Text.RegularExpressions;
using Arctolite.Core.Apps.Calendar;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Calendar;

/// <summary>
/// The side bar: a small month to move about with, "Go to date…", and every calendar with a tick to show or hide it. In a
/// narrow window it lies over the days and goes away with a click beside it.
/// </summary>
public sealed partial class CalendarWindow
{
    const double SideWidth = 276, SideNeeds = 960;
    readonly StackPanel _sideRows = new() { Margin = new Thickness(12, 0, 12, 20) }; Border _side = null!, _sideShade = null!; bool _sideOver; DateTime _mini; (int, DateTime) _miniFor;
    bool SideFits => Bounds.Width <= 0 || Bounds.Width >= SideNeeds;
    internal bool SideShown => _side.IsVisible;

    void SideBar()
    {
        Body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); Body.ColumnDefinitions.Add(new ColumnDefinition());
        _side = new Border { Width = SideWidth, BorderThickness = new Thickness(0, 0, 1, 0), ZIndex = 41, Child = new ScrollViewer { Content = _sideRows, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled } }; Grid.SetRowSpan(_side, 3); Body.Children.Add(_side);
        _sideShade = new Border { Background = new SolidColorBrush(Color.FromArgb(0x40, 0, 0, 0)), ZIndex = 40, IsVisible = false }; AutomationProperties.SetName(_sideShade, "Close the side bar"); Grid.SetRowSpan(_sideShade, 3); Grid.SetColumnSpan(_sideShade, 2); _sideShade.OnClick(() => { _sideOver = false; PlaceSide(); }); Body.Children.Add(_sideShade);
        var toggle = IconButton("sf:sidebar.left", "Show or hide the side bar (⌥⌘S)", ToggleSide); toggle.Margin = new Thickness(0, 0, 8, 0); Leading.Children.Add(toggle);
        SizeChanged += (_, e) => { if (e.PreviousSize.Width >= SideNeeds != e.NewSize.Width >= SideNeeds) { _sideOver = false; PlaceSide(); } }; Activated += (_, _) => CalendarApp.LookForTasks();
    }
    void ToggleSide() { if (SideFits) { S.SideBar = !S.SideBar; CalendarApp.SaveSettings(); } else _sideOver = !_sideOver; PlaceSide(); }
    void PlaceSide()
    {
        bool fits = SideFits, was = _side.IsVisible; _side.IsVisible = fits ? S.SideBar : _sideOver; _sideShade.IsVisible = !fits && _sideOver; Grid.SetColumnSpan(_side, fits ? 1 : 2); _side.HorizontalAlignment = HorizontalAlignment.Left; _side.Background = fits ? Brushes.Transparent : P.Pane; _side.BorderBrush = P.Line; if (_side.IsVisible && !was) BuildSide();
    }

    void BuildSide()
    {
        foreach (var b in Leading.Children.OfType<GlassButton>()) b.SetForeground(P.Text);
        if (_miniFor != (_view, _date)) { _miniFor = (_view, _date); var at = _view == 2 && _picked is { } p ? p : _date; _mini = new DateTime(at.Year, at.Month, 1); }
        PlaceSide(); if (!_side.IsVisible) return; _sideRows.Children.Clear(); MiniMonth();
        var go = new GlassButton("sf:calendar", "Go to date…") { HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(4, 8, 4, 6) }; go.Click += () => _ = AskDate(); _sideRows.Children.Add(go);
        void Head(string t) { var h = Text(t, 13, sub: true, weight: FontWeights.SemiBold); h.Margin = new Thickness(6, 14, 0, 2); _sideRows.Children.Add(h); }
        void Line(string name, string color, bool on, Action<bool> set, Action edit)
        {
            var d = new DockPanel { Margin = new Thickness(6, 0, 6, 0) }; var box = new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(5), BorderThickness = new Thickness(2), BorderBrush = TimeKit.Brush(color), Background = on ? TimeKit.Brush(color) : Brushes.Transparent, Child = on ? Ui.Icon(Glyph.Check, 10, Brushes.White) : null, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center }; DockPanel.SetDock(box, Dock.Left); d.Children.Add(box);
            var t = Text(name, 14, sub: !on); t.VerticalAlignment = VerticalAlignment.Center; t.TextTrimming = TextTrimming.CharacterEllipsis; d.Children.Add(t); var b = TimeKit.Pressable(d, () => set(!on), (on ? "Hide " : "Show ") + name); b.MinHeight = 36; b.Height = 36; b.HorizontalContentAlignmentLeft = true; b.ToolTip = (on ? "Click to hide " : "Click to show ") + name; b.OnRightClick(edit); _sideRows.Children.Add(b);
        }
        void Group(string head, CalendarKind kind) { var all = CalendarApp.Data.Calendars.Where(c => c.Kind == kind).ToList(); if (all.Count == 0) return; Head(head); foreach (var c in all) Line(c.Name, c.Color, c.Visible, on => { c.Visible = on; CalendarApp.Save(); }, () => _ = EditCalendar(c)); }
        Group("On this Mac", CalendarKind.Local); Group("Subscribed", CalendarKind.Subscription); Group("From the Mac's Calendar", CalendarKind.Windows);
        if (CalendarApp.TasksThere) { Head("Arctolite Reminders"); Line("Reminders", "#FF9500", S.Reminders, CalendarApp.ShowTasks, () => _ = ManageCalendars()); }
        Head("Sky & Earth"); foreach (var l in CalendarLayers.All) { var layer = l; Line(SkyEarthLayers.Name(l), CalendarLayers.Color(l), CalendarLayers.IsOn(l), on => CalendarLayers.Set(layer, on), () => _ = EditLayer(layer)); }
        var more = new GlassButton(null, "Edit calendars…") { HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(4, 12, 4, 0) }; more.Click += () => _ = ManageCalendars(); _sideRows.Children.Add(more);
    }

    void MiniMonth()
    {
        var head = new DockPanel { Margin = new Thickness(6, 0, 0, 2) }; GlassButton Turn(string glyph, string name, int by) { var b = IconButton(glyph, name, () => { if (_mini.Year is > 1801 and < 2399) _mini = _mini.AddMonths(by); BuildSide(); }, 36); b.Margin = default; DockPanel.SetDock(b, Dock.Right); return b; }
        head.Children.Add(Turn(Glyph.ChevronRight, "Next month in the side bar", 1)); head.Children.Add(Turn(Glyph.ChevronLeft, "Previous month in the side bar", -1)); var title = Text(_mini.ToString("MMMM yyyy", Ci), 15, weight: FontWeights.Bold); title.VerticalAlignment = VerticalAlignment.Center; head.Children.Add(title); _sideRows.Children.Add(head);
        var names = new UniformGrid { Columns = 7 }; for (int i = 0; i < 7; i++) { var t = Text(Ci.DateTimeFormat.GetShortestDayName((DayOfWeek)(((int)TimeKit.FirstDay + i) % 7)), 11, sub: true); t.HorizontalAlignment = HorizontalAlignment.Center; names.Children.Add(t); } _sideRows.Children.Add(names);
        var start = TimeKit.WeekStart(_mini); int weeks = (int)Math.Ceiling(((_mini - start).TotalDays + DateTime.DaysInMonth(_mini.Year, _mini.Month)) / 7.0); var end = start.AddDays(weeks * 7); var busy = new HashSet<DateTime>(); foreach (var o in CalendarApp.Occurrences(start, end)) { int n = 0; for (var d = o.Start.Date; n++ < 45 && (d < o.End || d == o.Start.Date); d = d.AddDays(1)) busy.Add(d); }
        var days = new UniformGrid { Columns = 7 }; var week = TimeKit.WeekStart(_date);
        for (var x = start; x < end; x = x.AddDays(1))
        {
            var d = x; bool today = d == DateTime.Today, here = _view switch { 0 or 4 => d == _date.Date, 1 => TimeKit.WeekStart(d) == week, 2 => d == _picked, _ => false }, inside = d.Month == _mini.Month;
            var num = Ui.Text(d.Day.ToString(Ci), 13, today ? Brushes.White : inside ? P.Text : P.SubText, today || here ? FontWeights.Bold : FontWeights.Normal); num.HorizontalAlignment = HorizontalAlignment.Center; num.VerticalAlignment = VerticalAlignment.Center;
            var cell = new Grid(); cell.Children.Add(new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(14), Background = today ? TimeKit.Red : here ? P.CardHover : Brushes.Transparent, BorderThickness = new Thickness(today && here ? 2 : 0), BorderBrush = P.Text, Child = num, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            if (busy.Contains(d)) cell.Children.Add(new Ellipse { Width = 4, Height = 4, Fill = P.SubText, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 1) });
            var b = TimeKit.Pressable(cell, () => Goto(d), "Go to " + d.ToString("D", Ci)); b.MinWidth = b.MinHeight = b.Height = 36; b.Padding = default; b.Opacity = inside ? 1 : 0.55; days.Children.Add(b);
        }
        _sideRows.Children.Add(days);
    }

    /// <summary>Shows a day the way things are shown now: in its day, week, month or list (from the year: the day itself).</summary>
    void Goto(DateTime d)
    {
        _sideOver = false; d = d.Date; if (_view is 0 or 3) { ShowDay(d); return; } int dir = d.CompareTo(_date.Date); _date = d; _listDays = 60; _picked = _view == 2 ? d : null; Rebuild(dir);
    }

    static DateTime? DateIn(string text)
    {
        text = text.Trim(); if (text.Length == 0) return null; DateTime? got = Regex.IsMatch(text, @"^\d{4}$") ? new DateTime(Math.Clamp(int.Parse(text, CultureInfo.InvariantCulture), 1, 9999), 1, 1) : DateTime.TryParse(text, Ci, DateTimeStyles.AllowWhiteSpaces, out var d) && text.Any(char.IsLetterOrDigit) && !Regex.IsMatch(text, @"^\d{1,2}(:\d\d)?\s*([ap]m)?$", RegexOptions.IgnoreCase) ? d.Date : Typed.Read("x " + text) is { Start: { } s, Title: "x" } ? s.Date : null;
        return got is { Year: >= 1800 and <= 2400 } ? got : null;
    }
    async Task AskDate()
    {
        var to = await Sheets.Show<DateTime?>(done =>
        {
            var s = new StackPanel(); s.Children.Add(SheetHost.Header("Go to a date")); var box = new GlassTextBox("Such as 12 March 2028, next Friday or in 3 weeks", "", 17); s.Children.Add(box); var say = Ui.Text("", 15, Skin.SubText, wrap: true); say.Margin = new Thickness(4, 10, 0, 0); s.Children.Add(say); var go = new GlassButton(null, "Go", accent: true) { IsEnabled = false };
            void Read() { var d = DateIn(box.Text); go.IsEnabled = d is not null; say.Text = d is { } x ? x.ToString("dddd d MMMM yyyy", Ci) : box.Text.Trim().Length < 3 ? "" : "That isn't a date yet (years from 1800 to 2400)."; } box.Box.TextChanged += (_, _) => Read(); box.Loaded += (_, _) => box.Box.Focus(); box.Box.KeyDown += (_, e) => { if (e.Key == Key.Enter && DateIn(box.Text) is { } d) { e.Handled = true; done(d); } };
            go.Click += () => done(DateIn(box.Text)); var pick = new GlassButton("sf:calendar", "Choose…"); pick.Click += async () => { if (await TimeKit.PickDate(Sheets, _date, "Go to") is { } d) done(d); }; var no = new GlassButton(null, "Cancel"); no.Click += () => done(null); s.Children.Add(SheetHost.Buttons(pick, no, go)); return s;
        }, 480);
        if (to is { } day) Goto(day);
    }
}
