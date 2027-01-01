using Arctolite.Core.Apps.Calendar;

namespace Arctolite.UI.Apps.Calendar;

/// <summary>
/// Dragging with the mouse: an event to another time or day, its lower edge to make it longer, up or down over empty
/// hours to make a new one; in the month and the all-day row to another day. Sideways over empty space still turns the
/// page. Everything here can also be done in the event's editor.
/// </summary>
public sealed partial class CalendarWindow
{
    sealed class Dragging { public Occurrence? What; public Point From; public bool On, Resize; public DateTime Start, End; public TimeSpan Grip; public Border? Ghost; public TextBlock? Words; public DateTime? Day; /* (the day whose block was grabbed: an event over midnight has one on each) */ }
    Dragging? _drag; DispatcherTimer? _roll;
    const double Edge = 9;
    static readonly Cursor UpDown = new(StandardCursorType.SizeNorthSouth);

    static string StaysPut(Occurrence o) => CalendarApp.TaskOf(o) is not null ? "Its date is changed in Reminders" : CalendarApp.Calendar(o.Event.CalendarId)?.Kind == CalendarKind.Layer ? "This is computed and can't be moved" : "This calendar can only be read";
    static bool Moves(PointerEventArgs e) => e.Pointer.Type == PointerType.Mouse;
    static double Snap(double minutes, double step = 15) => Math.Round(minutes / step) * step;
    void StopDrag(Grid? on = null) { _roll?.Stop(); if (_drag?.Ghost is { Parent: Panel p } g) p.Children.Remove(g); _drag = null; }

    void TimelineDrag(Grid body, SwipeScroller scroll)
    {
        List<DayColumn> Cols() => body.Children.OfType<DayColumn>().ToList();
        DayColumn? ColAt(double x) => Cols().Where(c => c.Bounds.Width > 0).MinBy(c => x < c.Bounds.Left ? c.Bounds.Left - x : x > c.Bounds.Right ? x - c.Bounds.Right : 0);
        Control? BlockAt(PointerEventArgs e) => (e.Source as Visual)?.GetSelfAndVisualAncestors().TakeWhile(v => v != body).OfType<GlassButton>().FirstOrDefault(b => b.Tag is Occurrence);
        // The lower edge, where the event really ends (not where midnight cuts it).
        bool Low(Control block, Occurrence o, DayColumn col, PointerEventArgs e) => block.Bounds.Height >= 24 && e.GetPosition(block).Y > block.Bounds.Height - Edge && o.End > col.Day && o.End <= col.Day.AddDays(1);
        double Minutes(double y) => Math.Clamp(y / S.HourHeight * 60, 0, 1440);
        void Ghost(DayColumn col)
        {
            var d = _drag!; if (d.Ghost is null)
            {
                d.Words = Ui.Text("", 12, Brushes.White, FontWeights.SemiBold, wrap: true); d.Words.Margin = new Thickness(7, 3, 5, 2); var hex = d.What is null ? CalendarApp.NewCalendar.Color : CalendarApp.ColorOf(d.What.Event);
                d.Ghost = new Border { Background = TimeKit.Brush(hex), Opacity = 0.88, CornerRadius = new CornerRadius(6), Child = d.Words, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Stretch, ZIndex = 200 }; body.Children.Add(d.Ghost);
            }
            Grid.SetColumn(d.Ghost, Grid.GetColumn(col)); double top = (d.Start - col.Day).TotalHours * S.HourHeight; d.Ghost.Margin = new Thickness(2, Math.Max(0, top), 2, 0); d.Ghost.Height = Math.Clamp((d.End - (d.Start < col.Day ? col.Day : d.Start)).TotalHours * S.HourHeight, 18, Math.Max(18, 24 * S.HourHeight - Math.Max(0, top)));
            d.Words!.Text = $"{TimeKit.Time(d.Start)} – {TimeKit.Time(d.End)}" + (d.What is null ? "" : "\n" + TitleOf(d.What.Event));
        }
        void Follow(Point p)
        {
            var d = _drag!; if (ColAt(p.X) is not { } col) return;
            if (d.What is null) { double a = Math.Floor(d.From.Y / S.HourHeight * 4) * 15, b = Snap(Minutes(p.Y)); col = ColAt(d.From.X)!; if (b < a) (a, b) = (b, a + 15); d.Start = col.Day.AddMinutes(a); d.End = col.Day.AddMinutes(Math.Max(b, a + 15)); }
            else if (d.Resize) { d.Start = d.What.Start; var day = d.Day ?? d.What.Start.Date; var end = day.AddMinutes(Snap(Minutes(p.Y))); d.End = end < d.Start.AddMinutes(15) ? d.Start.AddMinutes(15) : end; col = Cols().FirstOrDefault(c => c.Day == day) ?? col; }
            else { d.Start = col.Day.AddMinutes(Math.Clamp(Snap(p.Y / S.HourHeight * 60 - d.Grip.TotalMinutes), -1440 * Math.Max(0, ((d.Day ?? d.What.Start.Date) - d.What.Start.Date).Days), 1425)); d.End = d.Start + (d.What.End - d.What.Start); }
            Ghost(col);
        }
        Point last = default;
        void Near() // at the upper or lower edge the hours roll on, as long as the mouse stays there
        {
            double y = last.Y - scroll.VerticalOffset, by = y < 26 ? -10 : y > scroll.ViewportHeight - 26 ? 10 : 0; if (by == 0 || _drag is not { On: true }) { _roll?.Stop(); return; }
            if (_roll is null) { _roll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) }; } _roll.Stop(); _roll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) }; _roll.Tick += (_, _) => { double was = scroll.VerticalOffset; scroll.ScrollToVerticalOffset(Math.Clamp(was + by, 0, Math.Max(0, body.Height - scroll.ViewportHeight))); if (_drag is not { On: true } || scroll.VerticalOffset == was) { _roll!.Stop(); return; } last += new Vector(0, scroll.VerticalOffset - was); Follow(last); }; _roll.Start();
        }
        body.AddHandler(PointerPressedEvent, (_, e) =>
        {
            StopDrag(); if (!Moves(e) || e.ClickCount > 1 || !e.GetCurrentPoint(body).Properties.IsLeftButtonPressed || e.KeyModifiers != KeyModifiers.None) return; var p = e.GetPosition(body); if (ColAt(p.X) is not { } col || p.X < col.Bounds.Left - 2) return; var block = BlockAt(e);
            if (block is { Tag: Occurrence o }) { _drag = new() { What = o, From = p, Day = col.Day, Resize = Low(block, o, col, e), Grip = TimeSpan.FromMinutes((p.Y / S.HourHeight * 60) - (o.Start - col.Day).TotalMinutes) }; }
            else if (e.Source == col || e.Source is Control { Parent: DayColumn } r && r is not GlassButton) _drag = new() { From = p };
        }, RoutingStrategies.Tunnel);
        body.AddHandler(PointerMovedEvent, (_, e) =>
        {
            var p = last = e.GetPosition(body);
            if (_drag is not { } d) { if (BlockAt(e) is { Tag: Occurrence over } b) { var low = ColAt(p.X) is { } c && Low(b, over, c, e) && CalendarApp.CanChange(over.Event); b.Cursor = low ? UpDown : Cursors.Hand; } return; }

            if (!d.On)
            {
                var by = p - d.From; if (d.What is null) { if (Math.Sqrt(by.X * by.X + by.Y * by.Y) < 9) return; if (Math.Abs(by.X) > Math.Abs(by.Y) * 1.3) { _drag = null; return; } } else if (Math.Abs(by.X) < 6 && Math.Abs(by.Y) < 6 || Cols().Count == 1 && Math.Abs(by.X) > Math.Abs(by.Y) * 1.3) return; // (one day only: sideways turns the page)
                if (d.What is { } o && !CalendarApp.CanChange(o.Event)) { _drag = null; Toast(StaysPut(o)); return; }
                d.On = true; e.Pointer.Capture(body);
            }
            e.Handled = true; Follow(p); Near();
        }, RoutingStrategies.Tunnel, true);
        body.AddHandler(PointerReleasedEvent, (_, e) =>
        {
            if (_drag is not { } d) return; bool on = d.On; StopDrag(); if (!on) return; e.Handled = true; e.Pointer.Capture(null);
            if (d.What is null) _ = NewEvent(d.Start, d.End); else if (d.Start != d.What.Start || d.End != d.What.End) _ = Moved(d.What, d.Start, d.End, d.Resize);
        }, RoutingStrategies.Tunnel, true);
        body.PointerCaptureLost += (_, e) => { if (_drag is { On: true } && e.Source == body && e.Pointer.Captured != body) StopDrag(); };
    }

    /// <summary>An event was dropped at another time, or made longer or shorter.</summary>
    async Task Moved(Occurrence o, DateTime start, DateTime end, bool resized)
    {
        var c = CalendarApp.Editable(o); c.Start += start - o.Start; c.End = c.Start + (end - start); if (c.AllDay) c.TimeZone = null;
        bool day = start.Date != o.Start.Date; string to = o.AllDay ? start.ToString("ddd d MMM", Ci) : (day ? start.ToString("ddd d MMM ", Ci) : "") + (resized ? $"{TimeKit.Time(start)} – {TimeKit.Time(end)}" : TimeKit.Time(start));
        await SaveChanged(c, o, resized ? "Change" : "Move", (resized ? "Now " : "Moved to ") + to);
    }

    /// <summary>All-day bars in the week: to another day.</summary>
    void BarDrag(Control bar, Occurrence o, DateTime first, int days, double gutter)
    {
        double w() => bar.Parent is Grid g ? (g.Bounds.Width - gutter) / days : 100; Point from = default; bool down = false, on = false; int by = 0; var move = new TranslateTransform();
        bar.AddHandler(PointerPressedEvent, (_, e) => { down = Moves(e) && e.GetCurrentPoint(bar).Properties.IsLeftButtonPressed; on = false; by = 0; from = e.GetPosition(this); }, RoutingStrategies.Tunnel);
        bar.AddHandler(PointerMovedEvent, (_, e) =>
        {
            if (!down) return; double dx = e.GetPosition(this).X - from.X; if (!on && Math.Abs(dx) < 8) return; if (!on) { if (!CalendarApp.CanChange(o.Event)) { down = false; Toast(StaysPut(o)); return; } on = true; bar.RenderTransform = move; bar.Opacity = 0.8; bar.ZIndex = 50; e.Pointer.Capture(bar); }
            by = (int)Math.Round(dx / w()); move.X = by * w(); e.Handled = true;
        }, RoutingStrategies.Tunnel, true);
        bar.AddHandler(PointerReleasedEvent, (_, e) => { bool was = on; down = on = false; if (!was) return; e.Handled = true; e.Pointer.Capture(null); bar.Opacity = 1; bar.RenderTransform = null; if (by != 0) _ = Moved(o, o.Start.AddDays(by), o.End.AddDays(by), false); }, RoutingStrategies.Tunnel, true);
    }

    // ───────── month ─────────

    Occurrence? PillAt(DateTime day, PointerEventArgs e) => _days.TryGetValue(day, out var x) ? x.Items.At(e.GetPosition(x.Items))?.Tag as Occurrence : null;
    DateTime? DayAt(PointerEventArgs e) { foreach (var (d, (cell, _)) in _days) if (new Rect(cell.Bounds.Size).Contains(e.GetPosition(cell))) return d; return null; }
    void MonthDrag(Grid grid)
    {
        void Mark(DateTime? day) { foreach (var (d, (cell, _)) in _days) cell.Background = d == day ? P.Line : d == _picked && _dayPanel is not null ? P.Card : (IBrush)Brushes.Transparent; }
        grid.AddHandler(PointerPressedEvent, (_, e) => { StopDrag(); if (!Moves(e) || e.ClickCount > 1 || !e.GetCurrentPoint(grid).Properties.IsLeftButtonPressed || DayAt(e) is not { } day || PillAt(day, e) is not { } o) return; _drag = new() { What = o, From = e.GetPosition(grid), Day = day }; }, RoutingStrategies.Tunnel);
        grid.AddHandler(PointerMovedEvent, (_, e) =>
        {
            if (_drag is not { What: { } o } d) return; var p = e.GetPosition(grid);
            if (!d.On)
            {
                if (Math.Abs(p.X - d.From.X) < 7 && Math.Abs(p.Y - d.From.Y) < 7) return; if (!CalendarApp.CanChange(o.Event)) { _drag = null; Toast(StaysPut(o)); return; }
                d.On = true; e.Pointer.Capture(grid); d.Words = Ui.Text(TitleOf(o.Event), 12, Brushes.White, FontWeights.SemiBold); d.Ghost = new Border { Background = TimeKit.Brush(CalendarApp.ColorOf(o.Event)), CornerRadius = new CornerRadius(5), Padding = new Thickness(7, 3), MaxWidth = 170, Child = d.Words, IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Opacity = 0.92, ZIndex = 200 }; Grid.SetColumnSpan(d.Ghost, 8); Grid.SetRowSpan(d.Ghost, grid.RowDefinitions.Count); grid.Children.Add(d.Ghost);
            }
            e.Handled = true; d.Ghost!.Margin = new Thickness(Math.Max(0, p.X - 20), Math.Max(0, p.Y - 10), 0, 0); Mark(DayAt(e));
        }, RoutingStrategies.Tunnel, true);
        grid.AddHandler(PointerReleasedEvent, (_, e) => { if (_drag is not { } d) return; var to = d.On ? DayAt(e) : null; bool on = d.On; StopDrag(); if (!on) return; e.Handled = true; e.Pointer.Capture(null); Mark(null); if (to is { } day && day != d.Day && d.What is { } o) { var by = day - d.Day!.Value; _ = Moved(o, o.Start + by, o.End + by, false); } }, RoutingStrategies.Tunnel, true);
        grid.PointerCaptureLost += (_, e) => { if (_drag is { On: true } && e.Source == grid && e.Pointer.Captured != grid) { StopDrag(); Mark(null); } };
    }

    /// <summary>The way to each event, striped before it.</summary>
    static void ShowWays(DayColumn col, List<Occurrence> events, DateTime day) { foreach (var o in events) if (o.Event.Travel is > 0 and var way && o.Start.Date == day) col.Ways.Add((Math.Max(0, (o.Start - day).TotalMinutes - way), (o.Start - day).TotalMinutes, TimeKit.Brush(CalendarApp.ColorOf(o.Event)))); }
}
