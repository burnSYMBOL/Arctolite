using System.Globalization;
using Arctolite.Core.Apps.Almanac;
using Arctolite.Core.Apps.Calendar;

namespace Arctolite.UI.Apps.Calendar;

public sealed partial class CalendarWindow
{
    static CultureInfo Ci => CultureInfo.CurrentCulture;

    Brush EventFill(string hex) => TimeKit.Brush(hex, P.IsLight ? (byte)0x33 : (byte)0x48);

    // ───────── month ─────────

    FrameworkElement BuildMonth(DateTime month)
    {
        var start = TimeKit.WeekStart(month);
        int weeks = (int)Math.Ceiling(((month - start).TotalDays + DateTime.DaysInMonth(month.Year, month.Month)) / 7.0);
        var occs = CalendarApp.Occurrences(start, start.AddDays(weeks * 7), LayerDetail.Month);
        var moons = CalendarLayers.MoonDays(start, start.AddDays(weeks * 7));
        var grid = new Grid { Margin = new Thickness(12, 0, 12, 12) }; _days.Clear(); MonthDrag(grid);
        bool wn = S.WeekNumbers;
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(wn ? 30 : 0) });
        for (int c = 0; c < 7; c++) grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (int r = 0; r < weeks; r++) grid.RowDefinitions.Add(new RowDefinition { MinHeight = 64 });
        for (int c = 0; c < 7; c++)
        {
            var dow = (DayOfWeek)(((int)TimeKit.FirstDay + c) % 7);
            var t = Text(Ci.DateTimeFormat.GetAbbreviatedDayName(dow), 13, sub: true, weight: FontWeights.SemiBold);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            t.Margin = new Thickness(0, 0, 0, 6);
            Grid.SetColumn(t, c + 1);
            grid.Children.Add(t);
        }
        for (int i = 0; i < weeks * 7; i++)
        {
            var d = start.AddDays(i);
            int row = i / 7 + 1, col = i % 7 + 1;
            if (wn && col == 1)
            {
                var w = Text(ISOWeek.GetWeekOfYear(d).ToString(Ci), 12, sub: true);
                w.VerticalAlignment = VerticalAlignment.Top;
                w.Margin = new Thickness(0, 10, 0, 0);
                Grid.SetRow(w, row);
                grid.Children.Add(w);
            }
            bool inMonth = d.Month == month.Month, today = d == DateTime.Today;
            var cell = new Grid();
            cell.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            cell.RowDefinitions.Add(new RowDefinition());
            var num = Ui.Text(d.Day.ToString(Ci), 16, today ? Brushes.White : inMonth ? P.Text : P.SubText, today ? FontWeights.Bold : FontWeights.SemiBold);
            num.HorizontalAlignment = HorizontalAlignment.Center;
            var badge = new Border { Width = 32, Height = 32, CornerRadius = new CornerRadius(16), Background = today ? TimeKit.Red : Brushes.Transparent, Child = num, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 2) };
            cell.Children.Add(badge);
            if (moons.TryGetValue(DateOnly.FromDateTime(d), out var mp))
            {
                var moon = MoonGlyph(mp.Phase, 14);
                moon.HorizontalAlignment = HorizontalAlignment.Right;
                moon.VerticalAlignment = VerticalAlignment.Top;
                moon.Margin = new Thickness(0, 6, 6, 0);
                moon.ToolTip = $"{MoonInfo.Name(mp.Phase)} {TimeKit.Time(mp.LocalTime)}";
                cell.Children.Add(moon);
            }
            var stack = new FitStack(P.SubText) { Margin = new Thickness(2, 0, 2, 2) };
            var dayOccs = occs.Where(o => o.OnDay(d)).OrderByDescending(o => o.AllDay || o.End - o.Start >= TimeSpan.FromDays(1)).ThenBy(o => o.Start).ToList();
            foreach (var o in dayOccs) stack.Add(MonthPill(o, d));
            Grid.SetRow(stack, 1);
            cell.Children.Add(stack);
            var frame = new Border { Child = cell, BorderBrush = P.Line, BorderThickness = new Thickness(0, 1, 0, 0), Opacity = inMonth ? 1 : 0.55, Background = Brushes.Transparent };
            _days[d] = (cell, stack);
            var b = TimeKit.Pressable(frame, () => PickDay(d), d.ToString("D", Ci) + (dayOccs.Count > 0 ? $", {dayOccs.Count} event{(dayOccs.Count == 1 ? "" : "s")}" : ""));
            b.CornerRadius = new CornerRadius(0);
            b.MinHeight = 0;
            b.VerticalAlignment = VerticalAlignment.Stretch;
            b.HorizontalContentAlignmentLeft = false;
            b.OnRightClick(() => _ = NewEvent(d.AddHours(9)));
            b.AddHandler(PointerPressedEvent, (_, e) =>
            {
                if (e.ClickCount != 2 || !e.GetCurrentPoint(b).Properties.IsLeftButtonPressed) return;
                e.Handled = true; _single?.Stop(); if (PillAt(d, e) is { } hit) _ = ShowDetails(hit); else _ = NewEvent(d.AddHours(9));
            }, RoutingStrategies.Tunnel);
            Grid.SetRow(b, row);
            Grid.SetColumn(b, col);
            grid.Children.Add(b);
        }
        var pager = Pager(grid, scrolls: false); pager.SwipeTargetAt = _ => _drag is null ? this : null;
        return pager;
    }

    /// <summary>A small moon for a principal phase (Almanac's moon drawing; lit on the right while waxing in the north).</summary>
    static FrameworkElement MoonGlyph(MoonPhase phase, double size)
    {
        bool south = CalendarLayers.Place?.Point.Latitude < 0;
        var disc = new Arctolite.UI.Apps.Almanac.MoonDisc(size);
        double illum = phase switch { MoonPhase.NewMoon => 0, MoonPhase.FullMoon => 1, _ => 0.5 };
        disc.Set(illum, MoonShape.CalendarAngle(phase is MoonPhase.NewMoon or MoonPhase.FirstQuarter, south), south ? 180 : 0, detail: false);
        disc.IsHitTestVisible = true; // for the tooltip
        return disc;
    }

    FrameworkElement MonthPill(Occurrence o, DateTime day)
    {
        var color = CalendarApp.ColorOf(o.Event);
        bool bar = o.AllDay || o.End - o.Start >= TimeSpan.FromDays(1);
        if (bar)
        {
            var t = Ui.Text(TitleOf(o.Event), 12, Brushes.White, FontWeights.SemiBold);
            return new Border { Background = TimeKit.Brush(color), CornerRadius = new CornerRadius(4), Padding = new Thickness(5, 1, 5, 1), Margin = new Thickness(0, 0, 0, 2), Child = t, IsHitTestVisible = false, Tag = o };
        }
        var row = new DockPanel { Margin = new Thickness(2, 0, 2, 1), IsHitTestVisible = false, Tag = o };
        var dot = TimeKit.Dot(color, 7);
        dot.Margin = new Thickness(0, 0, 5, 0);
        DockPanel.SetDock(dot, Dock.Left);
        row.Children.Add(dot);
        var time = Ui.Text(TimeKit.Time(o.Start), 11, P.SubText);
        time.Margin = new Thickness(4, 0, 0, 0);
        DockPanel.SetDock(time, Dock.Right);
        row.Children.Add(time);
        row.Children.Add(Ui.Text(TitleOf(o.Event), 12, P.Text));
        return row;
    }

    // ───────── year ─────────

    FrameworkElement BuildYear(int year)
    {
        var first = new DateTime(year, 1, 1);
        var busy = CalendarApp.Occurrences(first, first.AddYears(1)).SelectMany(o =>
        {
            var days = new List<DateTime>();
            for (var d = o.Start.Date; d < o.End && days.Count < 60; d = d.AddDays(1)) days.Add(d);
            if (days.Count == 0) days.Add(o.Start.Date);
            return days;
        }).ToHashSet();
        var grid = new UniformGrid { Columns = 4, Margin = new Thickness(16, 0, 16, 16) };
        for (int m = 1; m <= 12; m++)
        {
            var month = new DateTime(year, m, 1);
            var s = new StackPanel { Margin = new Thickness(10, 6, 10, 14) };
            bool current = year == DateTime.Today.Year && m == DateTime.Today.Month;
            var name = Ui.Text(month.ToString("MMMM", Ci), 18, current ? TimeKit.Red : P.Text, FontWeights.Bold);
            name.Margin = new Thickness(4, 0, 0, 6);
            s.Children.Add(name);
            var days = new UniformGrid { Columns = 7 };
            var start = TimeKit.WeekStart(month);
            for (int i = 0; i < 42; i++)
            {
                var d = start.AddDays(i);
                bool now = d == DateTime.Today && d.Month == m;
                var t = Ui.Text(d.Month == m ? d.Day.ToString(Ci) : "", 12, now ? Brushes.White : P.Text, busy.Contains(d) && d.Month == m ? FontWeights.Bold : FontWeights.Normal);
                t.HorizontalAlignment = HorizontalAlignment.Center;
                var cell = new Border { Height = 22, Width = 24, CornerRadius = new CornerRadius(11), Child = t, Background = now ? TimeKit.Red : Brushes.Transparent };
                if (busy.Contains(d) && d.Month == m && d != DateTime.Today) t.Foreground = P.AccentInk;
                days.Children.Add(cell);
            }
            s.Children.Add(days);
            var b = TimeKit.Pressable(s, () => ShowMonth(month), month.ToString("MMMM yyyy", Ci));
            b.VerticalAlignment = VerticalAlignment.Top;
            grid.Children.Add(b);
        }
        var pager = Pager(grid, scrolls: true);
        pager.SizeChanged += (_, e) => grid.Columns = e.NewSize.Width > 1050 ? 4 : e.NewSize.Width > 700 ? 3 : 2;
        return pager;
    }

    // ───────── day and week timelines ─────────

    /// <summary>All all-day bars shown (else the first three lanes and "+2").</summary>
    bool _allBars;
    Grid? _timelineBody;
    SwipeScroller? _timelineScroll;
    readonly List<UIElement> _zoomables = new();

    FrameworkElement BuildTimeline(DateTime first, int days)
    {
        _zoomables.Clear();
        var last = first.AddDays(days);
        var occs = CalendarApp.Occurrences(first, last, LayerDetail.Timeline);
        var second = TimeZoneMap.Find(S.SecondZone); if (second?.Id == TimeZoneInfo.Local.Id) second = null;
        double gutter = second is null ? 60 : 118;
        var outer = new Grid { Margin = new Thickness(8, 0, 12, 0) };
        outer.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        outer.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        outer.RowDefinitions.Add(new RowDefinition());
        Grid Columns()
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(gutter) });
            for (int i = 0; i < days; i++) g.ColumnDefinitions.Add(new ColumnDefinition());
            return g;
        }

        var weekMoons = CalendarLayers.MoonDays(TimeKit.WeekStart(first), TimeKit.WeekStart(first).AddDays(Math.Max(7, days)));
        void AddMoon(StackPanel s, DateTime d)
        {
            if (weekMoons.Count == 0) return;
            if (!weekMoons.TryGetValue(DateOnly.FromDateTime(d), out var mp)) { s.Children.Add(new Border { Height = 13 }); return; }
            var g = MoonGlyph(mp.Phase, 12);
            g.HorizontalAlignment = HorizontalAlignment.Center;
            g.Margin = new Thickness(0, 1, 0, 0);
            g.ToolTip = $"{MoonInfo.Name(mp.Phase)} {TimeKit.Time(mp.LocalTime)}";
            s.Children.Add(g);
        }

        // Header: the days (week), or the week strip with the chosen day (day).
        if (days > 1)
        {
            var head = Columns();
            if (second is not null) { var z = Text(Zones.City(second), 11, sub: true); z.VerticalAlignment = VerticalAlignment.Bottom; z.HorizontalAlignment = HorizontalAlignment.Left; z.Margin = new Thickness(4, 0, 2, 6); z.TextTrimming = TextTrimming.CharacterEllipsis; head.Children.Add(z); }
            for (int i = 0; i < days; i++)
            {
                var d = first.AddDays(i);
                bool today = d == DateTime.Today;
                var s = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
                var dn = Text(d.ToString("ddd", Ci), 13, sub: !today, weight: FontWeights.SemiBold);
                if (today) dn.Foreground = TimeKit.Red;
                dn.HorizontalAlignment = HorizontalAlignment.Center;
                s.Children.Add(dn);
                var num = Ui.Text(d.Day.ToString(Ci), 20, today ? Brushes.White : P.Text, FontWeights.SemiBold);
                num.HorizontalAlignment = HorizontalAlignment.Center;
                s.Children.Add(new Border { Width = 36, Height = 36, CornerRadius = new CornerRadius(18), Background = today ? TimeKit.Red : Brushes.Transparent, Child = num });
                AddMoon(s, d);
                var b = TimeKit.Pressable(s, () => ShowDay(d), d.ToString("D", Ci));
                b.Margin = new Thickness(2, 0, 2, 4);
                Grid.SetColumn(b, i + 1);
                head.Children.Add(b);
            }
            outer.Children.Add(head);
        }
        else
        {
            var strip = new UniformGrid { Rows = 1, Margin = new Thickness(gutter, 0, 0, 6) };
            var ws = TimeKit.WeekStart(first);
            for (int i = 0; i < 7; i++)
            {
                var d = ws.AddDays(i);
                bool sel = d == first, today = d == DateTime.Today;
                var s = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
                var dn = Text(Ci.DateTimeFormat.GetShortestDayName(d.DayOfWeek), 12, sub: true, weight: FontWeights.SemiBold);
                dn.HorizontalAlignment = HorizontalAlignment.Center;
                s.Children.Add(dn);
                Brush fg = sel ? (today || P.IsLight ? Brushes.White : Brushes.Black) : today ? TimeKit.Red : P.Text;
                var num = Ui.Text(d.Day.ToString(Ci), 18, fg, FontWeights.SemiBold);
                num.HorizontalAlignment = HorizontalAlignment.Center;
                s.Children.Add(new Border { Width = 36, Height = 36, CornerRadius = new CornerRadius(18), Background = sel ? (today ? TimeKit.Red : P.Text) : Brushes.Transparent, Child = num });
                AddMoon(s, d);
                var b = TimeKit.Pressable(s, () => ShowDay(d), d.ToString("D", Ci));
                strip.Children.Add(b);
            }
            outer.Children.Add(strip);
            if (second is not null) { var z = Text(Zones.City(second), 11, sub: true); z.VerticalAlignment = VerticalAlignment.Bottom; z.HorizontalAlignment = HorizontalAlignment.Left; z.Margin = new Thickness(4, 0, 0, 8); z.MaxWidth = gutter - 60; z.TextTrimming = TextTrimming.CharacterEllipsis; outer.Children.Add(z); }
        }

        // All-day and multi-day events: bars in lanes.
        var bars = occs.Where(o => o.AllDay || o.End - o.Start >= TimeSpan.FromDays(1)).OrderBy(o => o.Start).ThenByDescending(o => o.End - o.Start).ToList();
        if (bars.Count > 0)
        {
            var allDay = Columns();
            allDay.Margin = new Thickness(0, 0, 0, 6);
            var lanes = new List<DateTime>();
            int hidden = 0;
            foreach (var o in bars)
            {
                int c0 = Math.Max(0, (int)(o.Start.Date - first).TotalDays);
                var endDay = o.AllDay ? o.End.Date : (o.End.TimeOfDay == TimeSpan.Zero ? o.End.Date : o.End.Date.AddDays(1));
                int c1 = Math.Min(days, Math.Max(c0 + 1, (int)(endDay - first).TotalDays));
                int lane = lanes.FindIndex(endAt => endAt <= first.AddDays(c0));
                if (lane < 0) { lane = lanes.Count; lanes.Add(default); }
                lanes[lane] = first.AddDays(c1);
                if (lane >= 3 && !_allBars) { hidden++; continue; }
                while (allDay.RowDefinitions.Count <= lane) allDay.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var occ = o;
                var t = Ui.Text(o.Event.Title, 13, Brushes.White, FontWeights.SemiBold);
                var bar = TimeKit.Pressable(new Border { Child = t, Padding = new Thickness(8, 0, 8, 0) }, () => _ = ShowDetails(occ), o.Event.Title, TimeKit.Brush(CalendarApp.ColorOf(o.Event)));
                bar.MinHeight = 36; bar.Height = 36; bar.CornerRadius = new CornerRadius(6);
                bar.HorizontalContentAlignmentLeft = true; bar.OnRightClick(() => ShowMenu(EventMenu(occ), null)); if (days > 1) BarDrag(bar, occ, first, days, gutter);
                bar.Margin = new Thickness(2, 0, 2, 3);
                Grid.SetRow(bar, lane);
                Grid.SetColumn(bar, c0 + 1);
                Grid.SetColumnSpan(bar, c1 - c0);
                allDay.Children.Add(bar);
            }
            FrameworkElement label;
            if (hidden > 0 || _allBars && lanes.Count > 3)
            {
                label = TimeKit.Pressable(new Border { Child = Text(hidden > 0 ? $"+{hidden}" : "less", 13, weight: FontWeights.SemiBold), Padding = new Thickness(8, 0, 8, 0) }, () => { _allBars = !_allBars; Rebuild(); }, hidden > 0 ? $"{hidden} more all-day" : "Fewer all-day");
                label.MinHeight = 36;
            }
            else { label = Text("all-day", 11, sub: true); label.Margin = new Thickness(0, 10, 0, 0); }
            label.VerticalAlignment = VerticalAlignment.Top;
            Grid.SetRowSpan(label, Math.Max(1, allDay.RowDefinitions.Count));
            allDay.Children.Add(label);
            Grid.SetRow(allDay, 1);
            outer.Children.Add(allDay);
        }

        // The night, shaded when the Sun layer is on (sunset to sunrise, from Almanac's engine).
        var nights = new Dictionary<int, List<(double, double)>>();
        if (CalendarLayers.IsOn(CalendarLayer.Sun) && CalendarLayers.Place is { } sunPlace)
            for (int i = 0; i < days; i++)
            {
                var d = first.AddDays(i);
                var sd = SunTimes.Day(DateOnly.FromDateTime(d), sunPlace.Point, TimeZoneInfo.Local);
                double M(DateTime utc) => (LocalDay.ToLocal(utc, TimeZoneInfo.Local) - d).TotalMinutes;
                var bands = new List<(double, double)>();
                if (sd.PolarNight) bands.Add((0, 1440));
                else if (!sd.PolarDay)
                {
                    if (sd.Sunrise is { } r) bands.Add((0, M(r)));
                    if (sd.Sunset is { } st) bands.Add((M(st), 1440));
                }
                nights[i] = bands;
            }

        // The hours.
        var body = Columns();
        body.Height = 24 * S.HourHeight;
        _timelineBody = body;
        int todayCol = DateTime.Today >= first && DateTime.Today < last ? (int)(DateTime.Today - first).TotalDays : -1;
        var hours = new HourGrid(P.Line, P.SubText, gutter) { HourHeight = S.HourHeight, ShowNow = todayCol >= 0, Second = second, Day = first };
        Grid.SetColumnSpan(hours, days + 1);
        body.Children.Add(hours);
        _zoomables.Add(hours);
        for (int i = 0; i < days; i++)
        {
            var d = first.AddDays(i);
            var col = new DayColumn { HourHeight = S.HourHeight, Background = Brushes.Transparent, Day = d };
            if (days > 1) { col.LeftLine = P.Line; }
            var dayEvents = occs.Where(o => !(o.AllDay || o.End - o.Start >= TimeSpan.FromDays(1)) && o.OnDay(d)).OrderBy(o => o.Start).ThenByDescending(o => o.End).ToList();
            Layout(dayEvents, d, col);
            if (i == todayCol) col.AddNow();
            if (nights.TryGetValue(i, out var night)) col.Night = night;
            col.PointerPressed += (_, e) =>
            {
                if (e.ClickCount != 2 || e.Source != col || !e.GetCurrentPoint(col).Properties.IsLeftButtonPressed) return;
                e.Handled = true;
                int minutes = (int)(e.GetPosition(col).Y / S.HourHeight * 60) / 30 * 30;
                _ = NewEvent(d.AddMinutes(Math.Clamp(minutes, 0, 23 * 60 + 30)));
            };
            // Holding a finger there (or a right click) adds one too.
            col.OnRightClick(() => { if (this.TranslatePoint(MacApp.Pointer(this), col) is { } at) _ = NewEvent(d.AddMinutes(Math.Clamp((int)(at.Y / S.HourHeight * 60) / 30 * 30, 0, 23 * 60 + 30))); });
            Grid.SetColumn(col, i + 1);
            body.Children.Add(col); ShowWays(col, dayEvents, d);
            _zoomables.Add(col);
        }
        _nowTick = () => { hours.InvalidateVisual(); foreach (var c in _zoomables.OfType<DayColumn>()) c.Now?.InvalidateVisual(); };

        var scroll = new SwipeScroller { Content = body, SwipeTargetAt = _ => _drag is null or { On: false, What: null } || days == 1 && !_drag.On ? this : null, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };
        TimelineDrag(body, scroll);
        scroll.Pinch = (s, origin) => Zoom(s, origin);
        scroll.AddHandler(PointerWheelChangedEvent, (_, e) =>
        {
            if (e.KeyModifiers is not (KeyModifiers.Meta or KeyModifiers.Control)) return;
            e.Handled = true;
            Zoom(Math.Pow(1.15, Math.Clamp(e.Delta.Y, -1, 1)), e.GetPosition(scroll));
        }, RoutingStrategies.Tunnel);
        _timelineScroll = scroll;
        var keep = _keepHours;
        scroll.Loaded += (_, _) =>
        {
            double hour = todayCol >= 0 ? Math.Max(0, DateTime.Now.TimeOfDay.TotalHours - 1.5) : Math.Max(0, (occs.Where(o => !o.AllDay).Select(o => (double?)o.Start.TimeOfDay.TotalHours).Min() ?? 8) - 0.5);
            scroll.ScrollToVerticalOffset((keep ?? hour) * S.HourHeight);
        };
        Grid.SetRow(scroll, 2);
        outer.Children.Add(scroll);
        return outer;
    }

    /// <summary>Places a day's events side by side where they overlap (each overlapping group shares the width).</summary>
    void Layout(List<Occurrence> list, DateTime day, DayColumn col)
    {
        var cluster = new List<(Occurrence o, double s, double e, int lane)>();
        double clusterEnd = -1;
        void Flush()
        {
            int lanes = cluster.Count == 0 ? 1 : cluster.Max(x => x.lane) + 1;
            foreach (var (o, s, e, lane) in cluster) col.Add(EventBlock(o), s, e, lane, lanes, () => _ = ShowDetails(o));
            cluster.Clear();
        }
        foreach (var o in list)
        {
            double s = Math.Max(0, (o.Start - day).TotalMinutes);
            double e = Math.Min(1440, (o.End - day).TotalMinutes);
            if (e - s < 20) e = Math.Min(1440, s + 20);
            if (s >= clusterEnd && cluster.Count > 0) Flush();
            int lane = 0;
            while (cluster.Any(x => x.lane == lane && x.e > s)) lane++;
            cluster.Add((o, s, e, lane));
            clusterEnd = Math.Max(clusterEnd, e);
        }
        Flush();
    }

    FrameworkElement EventBlock(Occurrence o)
    {
        var color = CalendarApp.ColorOf(o.Event);
        var s = new StackPanel { Margin = new Thickness(6, 3, 4, 2) };
        var title = Ui.Text(o.Event.Title.Length > 0 ? o.Event.Title : "New Event", 13, P.Text, FontWeights.SemiBold);
        title.TextWrapping = TextWrapping.Wrap;
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        s.Children.Add(title);
        s.Children.Add(Ui.Text(o.End == o.Start ? TimeKit.Time(o.Start) : $"{TimeKit.Time(o.Start)} – {TimeKit.Time(o.End)}", 11, P.SubText));
        if (!string.IsNullOrEmpty(o.Event.Location)) s.Children.Add(Ui.Text(o.Event.Location!, 11, P.SubText));
        var inner = new Border { Child = s, BorderBrush = TimeKit.Brush(color), BorderThickness = new Thickness(3, 0, 0, 0), ClipToBounds = true, Opacity = o.Event.Tentative ? 0.7 : 1 };
        var b = TimeKit.Pressable(inner, () => _ = ShowDetails(o), $"{o.Event.Title}, {TimeKit.Time(o.Start)} to {TimeKit.Time(o.End)}", EventFill(color));
        b.MinHeight = 0; b.MinWidth = 0;
        b.CornerRadius = new CornerRadius(6);
        b.HorizontalContentAlignmentLeft = true;
        b.VerticalAlignment = VerticalAlignment.Stretch;
        b.ClipToBounds = true; b.Tag = o; b.OnRightClick(() => ShowMenu(EventMenu(o), null));
        return b;
    }

    /// <summary>Zooms the hours (pinch, ⌘ and scroll, + and −), keeping the time under the fingers in place.</summary>
    void Zoom(double factor, Point? at)
    {
        if (_view > 1 || _timelineBody is null || _timelineScroll is null) return;
        double old = S.HourHeight;
        double h = Math.Clamp(old * factor, 28, 220);
        if (Math.Abs(h - old) < 0.01) return;
        double anchor = at?.Y ?? _timelineScroll.ViewportHeight / 2;
        double minute = (_timelineScroll.VerticalOffset + anchor) / old;
        S.HourHeight = h;
        _timelineBody.Height = 24 * h;
        foreach (var z in _zoomables)
        {
            if (z is DayColumn c) { c.HourHeight = h; }
            else if (z is HourGrid g) { g.HourHeight = h; g.InvalidateVisual(); }
        }
        _timelineBody.UpdateLayout();
        _timelineScroll.ScrollToVerticalOffset(Math.Max(0, minute * h - anchor));
        _saveZoom ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _saveZoom.Tick -= SaveZoom;
        _saveZoom.Tick += SaveZoom;
        _saveZoom.Stop();
        _saveZoom.Start();
    }

    DispatcherTimer? _saveZoom;
    void SaveZoom(object? sender, EventArgs e) { _saveZoom?.Stop(); CalendarApp.SaveSettings(); }
}

/// <summary>Hour lines and labels behind the day columns, with the current time in red in the margin.</summary>
public sealed class HourGrid : Control
{
    readonly Brush _line, _text;
    readonly double _gutter;
    public double HourHeight { get; set; } = 60;
    public bool ShowNow { get; set; }
    /// <summary>A second time zone's hours, left of the others (as they are on <see cref="Day"/>).</summary>
    public TimeZoneInfo? Second { get; set; }
    public DateTime Day { get; set; }

    public HourGrid(Brush line, Brush text, double gutter) { _line = line; _text = text; _gutter = gutter; IsHitTestVisible = false; }

    static FormattedText Label(string text, FontWeight weight, IBrush brush) =>
        new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(Skin.UiFont, FontStyle.Normal, weight), Skin.Fs(11), brush);

    public override void Render(DrawingContext dc)
    {
        var pen = new Pen(_line, 1);
        double w = Bounds.Width;
        var now = DateTime.Now;
        double nowY = now.TimeOfDay.TotalHours * HourHeight;
        for (int h = 0; h <= 24; h++)
        {
            double y = Math.Round(h * HourHeight) + 0.5;
            dc.DrawLine(pen, new Point(_gutter - 4, y), new Point(w, y));
            if (h == 0 || h == 24) continue;
            if (Second is not null) { var there = Label(TimeKit.Time(TimeZoneMap.Convert(Day.AddHours(h), TimeZoneInfo.Local, Second)), FontWeight.Normal, _text); dc.DrawText(there, new Point(_gutter - 68 - there.Width, y - there.Height / 2)); }
            if (ShowNow && Math.Abs(y - nowY) < 12) continue; // the red time takes this spot
            var ft = Label(TimeKit.Time(TimeSpan.FromHours(h)), FontWeight.Normal, _text);
            dc.DrawText(ft, new Point(_gutter - 10 - ft.Width, y - ft.Height / 2));
        }
        if (HourHeight >= 90)
            using (dc.PushOpacity(0.4))
                for (int h = 0; h < 24; h++)
                {
                    double y = Math.Round((h + 0.5) * HourHeight) + 0.5;
                    dc.DrawLine(pen, new Point(_gutter, y), new Point(w, y));
                }
        if (ShowNow)
        {
            var ft = Label(TimeKit.Time(now), FontWeight.SemiBold, TimeKit.Red);
            dc.DrawText(ft, new Point(_gutter - 10 - ft.Width, nowY - ft.Height / 2));
        }
    }
}

/// <summary>One day's events placed by time (and side by side when they overlap), with the red current-time line.</summary>
public sealed class DayColumn : Panel
{
    readonly Dictionary<Control, (double s, double e, int lane, int lanes)> _slots = new();
    double _hour = 60;
    public double HourHeight { get => _hour; set { _hour = value; InvalidateMeasure(); InvalidateArrange(); _back.InvalidateVisual(); Now?.InvalidateVisual(); } }
    public DateTime Day { get; set; }
    public Brush? LeftLine { get; set; }
    /// <summary>The way to an event (minutes from midnight) and its colour, drawn striped before it.</summary>
    public List<(double Start, double End, Brush Ink)> Ways { get; } = new();
    /// <summary>Night (minutes from midnight), drawn faintly behind the events.</summary>
    public List<(double Start, double End)>? Night { get; set; }
    static readonly Brush NightShade = new SolidColorBrush(Color.FromArgb(0x16, 0x30, 0x40, 0x80));
    readonly Back _back;

    public DayColumn() { _back = new Back(this); Children.Add(_back); }

    /// <summary>What's behind the events (a panel can't draw by itself).</summary>
    sealed class Back : Control
    {
        readonly DayColumn _c;
        public Back(DayColumn c) { _c = c; IsHitTestVisible = false; }
        public override void Render(DrawingContext dc)
        {
            if (_c.Night is not null)
                foreach (var (a, b) in _c.Night)
                    if (b > a) dc.DrawRectangle(NightShade, null, new Rect(0, a / 60 * _c.HourHeight, Bounds.Width, (b - a) / 60 * _c.HourHeight));
            foreach (var (a, b, ink) in _c.Ways)
            {
                var r = new Rect(4, a / 60 * _c.HourHeight + 1, Math.Max(0, Bounds.Width - 8), Math.Max(0, (b - a) / 60 * _c.HourHeight - 2)); using var clip = dc.PushClip(new RoundedRect(r, 5)); using var faint = dc.PushOpacity(0.35);
                var pen = new Pen(ink, 2); for (double x = r.Left - r.Height; x < r.Right; x += 9) dc.DrawLine(pen, new Point(x, r.Bottom), new Point(x + r.Height, r.Top));
            }
            if (_c.LeftLine is not null) dc.DrawRectangle(_c.LeftLine, null, new Rect(0, 0, 1, Bounds.Height));
        }
    }

    /// <summary>Invisible room around events drawn too low for a finger (36 points), under the other events.</summary>
    readonly Dictionary<Control, Control> _room = new();
    const double Finger = 36;

    public void Add(Control child, double startMinute, double endMinute, int lane, int lanes, Action open)
    {
        var room = new Border { Background = Brushes.Transparent };
        room.PointerReleased += (_, e) => { if (e.InitialPressMouseButton == MouseButton.Left && !e.Handled) { e.Handled = true; open(); } };
        _room[child] = room;
        Children.Insert(1, room);
        _slots[child] = (startMinute, endMinute, lane, lanes);
        Children.Add(child);
    }

    protected override Size MeasureOverride(Size available)
    {
        double w = double.IsInfinity(available.Width) ? 200 : available.Width;
        foreach (var c in Children)
            c.Measure(_slots.TryGetValue(c, out var s) ? new Size(Math.Max(0, w / s.lanes - 2), Math.Max(0, (s.e - s.s) / 60 * HourHeight - 2)) : new Size(w, 24 * HourHeight));
        return new Size(0, 24 * HourHeight);
    }

    protected override Size ArrangeOverride(Size final)
    {
        foreach (var c in Children)
        {
            if (!_slots.TryGetValue(c, out var s)) { if (!_room.ContainsValue(c)) c.Arrange(new Rect(final)); continue; }
            double colW = (final.Width - 4) / s.lanes;
            double y = s.s / 60 * HourHeight + 1;
            double h = Math.Max(18, (s.e - s.s) / 60 * HourHeight - 2);
            c.Arrange(new Rect(2 + s.lane * colW, y, Math.Max(0, colW - 2), h));
            var room = _room[c];
            room.IsVisible = h < Finger;
            room.Arrange(new Rect(2 + s.lane * colW, y + (h - Finger) / 2, Math.Max(0, colW - 2), Finger));
        }
        return final;
    }

    /// <summary>The red current-time line (today's column only).</summary>
    public NowLine? Now { get; private set; }

    public void AddNow()
    {
        if (Now is not null) return;
        Now = new NowLine(this);
        Children.Add(Now);
    }
}

/// <summary>The current time: a red dot and line across today's column.</summary>
public sealed class NowLine : Control
{
    readonly DayColumn _col;
    public NowLine(DayColumn col) { _col = col; IsHitTestVisible = false; ZIndex = 100; }

    public override void Render(DrawingContext dc)
    {
        double y = DateTime.Now.TimeOfDay.TotalHours * _col.HourHeight;
        dc.DrawRectangle(TimeKit.Red, null, new Rect(0, y - 1, Bounds.Width, 2));
        dc.DrawEllipse(TimeKit.Red, null, new Point(0, y), 5, 5);
    }
}

/// <summary>A vertical list that shows as many items as fit and "+3 more" for the rest (month cells).</summary>
public sealed class FitStack : Panel
{
    readonly TextBlock _more;
    readonly List<UIElement> _items = new();

    public FitStack(Brush moreColor)
    {
        _more = Ui.Text("", 11, moreColor, FontWeights.SemiBold);
        _more.Margin = new Thickness(4, 0, 0, 0);
        Children.Add(_more);
        ClipToBounds = true;
        IsHitTestVisible = false;
    }

    public void Add(UIElement e) { _items.Add(e); Children.Add(e); }
    /// <summary>The item shown at a point of this list; null: none.</summary>
    public Control? At(Point p) => _items.FirstOrDefault(c => c.Bounds.Height > 0 && c.Bounds.Contains(p));

    protected override Size MeasureOverride(Size available)
    {
        double w = double.IsInfinity(available.Width) ? 120 : available.Width;
        double total = 0;
        foreach (var c in Children) { c.Measure(new Size(w, double.PositiveInfinity)); if (c != _more) total += c.DesiredSize.Height; }
        return new Size(0, double.IsInfinity(available.Height) ? total : Math.Min(total, available.Height));
    }

    protected override Size ArrangeOverride(Size final)
    {
        double y = 0;
        double moreH = Math.Max(14, _more.DesiredSize.Height);
        int shown = 0;
        bool full = false;
        for (int i = 0; i < _items.Count; i++)
        {
            var c = _items[i];
            double h = c.DesiredSize.Height;
            bool lastOne = i == _items.Count - 1;
            if (!full && y + h <= final.Height - (lastOne ? 0 : moreH) + 0.5) { c.Arrange(new Rect(0, y, final.Width, h)); c.Opacity = 1; y += h; shown++; }
            else { full = true; c.Arrange(new Rect(0, 0, 0, 0)); c.Opacity = 0; }
        }
        // Everything after the first one that didn't fit is hidden too.
        int hidden = _items.Count - shown;
        string text = hidden > 0 ? $"+{hidden} more" : "";
        if (_more.Text != text) _more.Text = text;
        _more.Arrange(hidden > 0 ? new Rect(0, y, final.Width, moreH) : new Rect(0, 0, 0, 0));
        return final;
    }
}
