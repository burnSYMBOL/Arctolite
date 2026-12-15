using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Arctolite.Core.Apps.Calendar;

namespace Arctolite.UI.Apps.Calendar;

public sealed partial class CalendarWindow
{
    // ───────── event details ─────────

    static string WhenText(Occurrence o)
    {
        var ci = CultureInfo.CurrentCulture;
        if (!o.AllDay && o.End == o.Start) return o.Start.ToString("dddd d MMMM yyyy", ci) + $"\nat {TimeKit.Time(o.Start)}";
        if (o.AllDay)
        {
            var lastDay = o.End.AddDays(-1);
            return lastDay <= o.Start ? o.Start.ToString("dddd d MMMM yyyy", ci) + "\nAll day" : $"from {o.Start.ToString("ddd d MMM", ci)}\nto {lastDay.ToString("ddd d MMM yyyy", ci)}";
        }
        if (o.Start.Date == o.End.Date || o.End == o.Start.Date.AddDays(1))
            return o.Start.ToString("dddd d MMMM yyyy", ci) + $"\nfrom {TimeKit.Time(o.Start)} to {TimeKit.Time(o.End)}";
        return $"from {TimeKit.Time(o.Start)} {o.Start.ToString("ddd d MMM", ci)}\nto {TimeKit.Time(o.End)} {o.End.ToString("ddd d MMM yyyy", ci)}";
    }

    async Task ShowDetails(Occurrence o)
    {
        var e = o.Event;
        var cal = CalendarApp.Calendar(e.CalendarId);
        bool editable = cal is { ReadOnly: false } && CalendarApp.Data.Events.Contains(e);
        var master = CalendarApp.Master(e) ?? e;
        var action = await Sheets.Show<string?>(done =>
        {
            var s = new StackPanel();
            var title = Ui.Text(e.Title.Length > 0 ? e.Title : "New Event", 24, Theme.Text, FontWeights.Bold, wrap: true);
            s.Children.Add(title);
            if (!string.IsNullOrEmpty(e.Location))
            {
                var loc = Ui.Text(e.Location!, 16, Theme.SubText, wrap: true);
                loc.Margin = new Thickness(0, 4, 0, 0);
                s.Children.Add(loc);
            }
            var when = Ui.Text(WhenText(o), 16, Theme.Text, wrap: true);
            when.Margin = new Thickness(0, 12, 0, 0);
            s.Children.Add(when);
            if (master.Repeats)
            {
                var rep = Ui.Text(RepeatPicker.Describe(master.RRule, master.Start), 15, Theme.SubText, wrap: true);
                rep.Margin = new Thickness(0, 4, 0, 0);
                s.Children.Add(rep);
            }
            if (e.TimeZone is { } tzKey && !e.AllDay && TimeZoneMap.Find(tzKey) is { } tz && tz.Id != TimeZoneInfo.Local.Id && tz.BaseUtcOffset != TimeZoneInfo.Local.BaseUtcOffset)
            {
                var z = Ui.Text($"{TimeKit.Time(TimeZoneMap.Convert(o.Start, TimeZoneInfo.Local, tz))} in {tz.StandardName}", 14, Theme.SubText);
                s.Children.Add(z);
            }
            var rows = new List<UIElement>();
            if (cal is not null)
            {
                var right = new StackPanel { Orientation = Orientation.Horizontal };
                right.Children.Add(TimeKit.Dot(CalendarApp.ColorOf(e)));
                var n = Ui.Text(cal.Name, 15, Theme.SubText);
                n.Margin = new Thickness(8, 0, 0, 0);
                right.Children.Add(n);
                rows.Add(TimeKit.Row("Calendar", right));
            }
            if (e.Alerts.Count > 0) rows.Add(TimeKit.Row("Alert", Ui.Text(string.Join(", ", e.Alerts.OrderByDescending(m => m).Select(m => CalendarApp.AlertText(m, e.AllDay))), 15, Theme.SubText, wrap: true)));
            if (!string.IsNullOrEmpty(e.Url))
                rows.Add(TimeKit.Row("URL", Ui.Text(e.Url!, 15, P.AccentInk), () => OpenUrl(e.Url!)));
            if (rows.Count > 0) { var g = TimeKit.Group(rows.ToArray()); g.Margin = new Thickness(0, 16, 0, 0); s.Children.Add(g); }
            if (!string.IsNullOrWhiteSpace(e.Notes))
            {
                var notes = new TextBox { Text = e.Notes, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = Theme.Text, FontFamily = Theme.UiFont, FontSize = Theme.Fs(15), Margin = new Thickness(0, 14, 0, 0), MaxHeight = 220, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
                s.Children.Add(notes);
            }
            if (!editable && cal is not null)
            {
                var ro = Ui.Text(cal.Kind switch
                {
                    CalendarKind.Subscription => "From a subscribed calendar: change it at its source.",
                    CalendarKind.Layer => "A Sky & Earth layer: switch it off or change its colour in Calendars.",
                    _ => "Read-only calendar.",
                }, 13, Theme.SubText, wrap: true);
                ro.Margin = new Thickness(0, 12, 0, 0);
                s.Children.Add(ro);
            }
            var buttons = new List<GlassButton>();
            if (editable)
            {
                var del = new GlassButton(Glyph.Delete, "Delete", danger: true);
                del.Click += () => done("delete");
                buttons.Add(del);
            }
            else
            {
                var copy = new GlassButton(Glyph.Copy, "Copy to my calendar");
                copy.Click += () => done("copy");
                buttons.Add(copy);
            }
            if (cal?.Kind == CalendarKind.Layer)
            {
                var sky = new GlassButton(SkyGlyph, "Sky & Earth");
                sky.Click += () => done("sky");
                buttons.Add(sky);
            }
            var export = new GlassButton(Glyph.Upload, null, circle: true);
            AutomationProperties.SetName(export, "Export this event");
            export.ToolTip = "Export (.ics)";
            export.Click += () => done("export");
            buttons.Add(export);
            var close = new GlassButton(null, "Close");
            close.Click += () => done(null);
            buttons.Add(close);
            if (editable)
            {
                var edit = new GlassButton(Glyph.Edit, "Edit", accent: true);
                edit.Click += () => done("edit");
                buttons.Add(edit);
            }
            s.Children.Add(SheetHost.Buttons(buttons.ToArray()));
            return TimeKit.Scroll(s, 720);
        }, 560);

        switch (action)
        {
            case "edit": await EditExisting(o); break;
            case "sky": await ShowSkySheet(o.Start.Date); break;
            case "delete": await Delete(o); break;
            case "copy":
                var c = LocalCopy(o);
                c.Uid = Guid.NewGuid().ToString("N") + "@arctolite";
                c.CalendarId = CalendarApp.DefaultCalendar.Id;
                c.RRule = null; c.RecurrenceId = null; c.ExDates.Clear(); c.RDates.Clear();
                if (cal?.Kind == CalendarKind.Layer) { c.Color = null; if (!c.AllDay && c.End <= c.Start) c.End = c.Start.AddMinutes(30); }
                if (await EditEvent(c, "Copy Event") is { } saved) { CalendarApp.SaveEvent(saved, null, EditScope.AllEvents); Toast("Copied to " + CalendarApp.Calendar(saved.CalendarId)?.Name); }
                break;
            case "export":
                var dlg = new Arctolite.UI.ArctolitePicker.SaveFileDialog { Filter = "iCalendar (*.ics)|*.ics", FileName = Safe(e.Title.Length > 0 ? e.Title : "Event") + ".ics" };
                if (dlg.ShowDialog(this) == true)
                {
                    var all = cal?.Kind == CalendarKind.Layer ? new List<CalEvent> { e } : CalendarApp.VisibleEvents().Where(x => x.Uid == e.Uid && x.CalendarId == e.CalendarId);
                    try { await File.WriteAllTextAsync(dlg.FileName, IcsWriter.Write(all)); Toast("Exported"); } catch (Exception ex) { Toast("Couldn't export: " + ex.Message); }
                }
                break;
        }
    }

    static string Safe(string name) => string.Concat(name.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch)).Trim();

    static void OpenUrl(string url) => AppNotifier.OpenLink(url);

    /// <summary>A copy of an occurrence on this PC's clock (that's what the editor shows).</summary>
    static CalEvent LocalCopy(Occurrence o)
    {
        var c = o.Event.Clone();
        c.Start = o.Start;
        c.End = o.End;
        if (!c.AllDay && c.TimeZone is not null) c.TimeZone = TimeZoneMap.Key(TimeZoneInfo.Local);
        var master = CalendarApp.Master(o.Event);
        if (master is not null && o.Event.RecurrenceId is not null) c.RRule = master.RRule;
        return c;
    }

    async Task<EditScope?> AskScope(string verb)
    {
        int i = await TimeKit.PickOne(Sheets, "This is a repeating event", new[] { $"{verb} this event only", $"{verb} all future events", $"{verb} all events" }, -1);
        return i < 0 ? null : (EditScope)i;
    }

    async Task EditExisting(Occurrence o)
    {
        var master = CalendarApp.Master(o.Event) ?? o.Event;
        var edited = await EditEvent(LocalCopy(o), "Edit Event");
        if (edited is null) return;
        var scope = EditScope.AllEvents;
        if (master.Repeats || o.Event.RecurrenceId is not null)
        {
            if (await AskScope("Save for") is not { } s) return;
            scope = s;
        }
        CalendarApp.SaveEvent(edited, o, scope);
    }

    async Task Delete(Occurrence o)
    {
        var master = CalendarApp.Master(o.Event) ?? o.Event;
        var scope = EditScope.AllEvents;
        if (master.Repeats || o.Event.RecurrenceId is not null)
        {
            if (await AskScope("Delete") is not { } s) return;
            scope = s;
        }
        else if (!await Sheets.Confirm("Delete event?", $"“{o.Event.Title}” will be deleted.", "Delete", danger: true)) return;
        CalendarApp.DeleteEvent(o, scope);
        Toast("Event deleted");
    }

    async Task NewEvent(DateTime? at)
    {
        // Next full hour when today is on screen, otherwise 9:00 on the first day shown.
        var now = DateTime.Now;
        var from = _view switch { 0 => _date.Date, 1 => TimeKit.WeekStart(_date), 2 => new DateTime(_date.Year, _date.Month, 1), _ => new DateTime(_date.Year, 1, 1) };
        var to = _view switch { 0 => from.AddDays(1), 1 => from.AddDays(7), 2 => from.AddMonths(1), _ => from.AddYears(1) };
        var start = at ?? (now >= from && now < to ? now.Date.AddHours(Math.Min(23, now.Hour + 1)) : from.AddHours(9));
        var e = new CalEvent
        {
            CalendarId = CalendarApp.DefaultCalendar.Id, Start = start, End = start.AddHours(1),
            TimeZone = TimeZoneMap.Key(TimeZoneInfo.Local), Alerts = new List<int>(S.DefaultAlerts),
        };
        if (await EditEvent(e, "New Event") is not { } saved) return;
        CalendarApp.SaveEvent(saved, null, EditScope.AllEvents);
        if (saved.Start.Date < (_view == 0 ? _date : _view == 1 ? TimeKit.WeekStart(_date) : new DateTime(_date.Year, _date.Month, 1))) { _date = saved.Start.Date; Rebuild(); }
        Toast($"Added “{(saved.Title.Length > 0 ? saved.Title : "New Event")}”");
    }

    /// <summary>The event editor. Works on a copy; returns it changed, or null when cancelled.</summary>
    async Task<CalEvent?> EditEvent(CalEvent e, string heading)
    {
        var ci = CultureInfo.CurrentCulture;
        var c = e.Clone();
        // The editor keeps all-day events as first and last day (inclusive).
        DateTime startDay = c.Start.Date, endDay = c.AllDay ? c.End.AddDays(-1).Date : c.End.Date;
        if (endDay < startDay) endDay = startDay;
        TimeSpan startTime = c.AllDay ? TimeSpan.FromHours(9) : c.Start.TimeOfDay, endTime = c.AllDay ? TimeSpan.FromHours(10) : c.End.TimeOfDay;
        bool allDay = c.AllDay;
        var ok = await Sheets.Show<bool?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header(heading));
            var title = new GlassTextBox("Title", c.Title, 18);
            var location = new GlassTextBox("Location or video call", c.Location ?? "", 15) { Margin = new Thickness(0, 8, 0, 14) };
            title.Loaded += (_, _) => { title.Box.Focus(); title.Box.SelectAll(); };
            s.Children.Add(title);
            s.Children.Add(location);

            var allDaySwitch = new ToggleSwitch(allDay);
            var startDate = new GlassButton(null, "") { MinWidth = 150 };
            var startClock = new GlassButton(null, "") { MinWidth = 96, Margin = new Thickness(8, 0, 0, 0) };
            var endDate = new GlassButton(null, "") { MinWidth = 150 };
            var endClock = new GlassButton(null, "") { MinWidth = 96, Margin = new Thickness(8, 0, 0, 0) };
            var repeat = Ui.Text("", 15, Theme.SubText);
            var warn = Ui.Text("", 13, TimeKit.Red);
            void Show()
            {
                startDate.Text = startDay.ToString("ddd d MMM yyyy", ci);
                endDate.Text = endDay.ToString("ddd d MMM yyyy", ci);
                startClock.Text = TimeKit.Time(startTime);
                endClock.Text = TimeKit.Time(endTime);
                startClock.Visibility = endClock.Visibility = allDay ? Visibility.Collapsed : Visibility.Visible;
                repeat.Text = RepeatPicker.Describe(c.RRule, startDay + startTime);
                bool bad = allDay ? endDay < startDay : endDay + endTime < startDay + startTime;
                warn.Text = bad ? "The event ends before it starts." : "";
            }
            allDaySwitch.Toggled += on => { allDay = on; Show(); };
            startDate.Click += async () =>
            {
                if (await TimeKit.PickDate(Sheets, startDay, "Starts") is not { } d) return;
                var shift = d - startDay;
                startDay = d;
                endDay += shift; // keep the length
                Show();
            };
            endDate.Click += async () => { if (await TimeKit.PickDate(Sheets, endDay, "Ends") is { } d) { endDay = d; Show(); } };
            startClock.Click += async () =>
            {
                if (await TimeKit.PickTime(Sheets, startTime, "Starts") is not { } t) return;
                var length = endDay + endTime - (startDay + startTime);
                startTime = t;
                var end = startDay + startTime + (length > TimeSpan.Zero ? length : TimeSpan.FromHours(1));
                endDay = end.Date; endTime = end.TimeOfDay;
                Show();
            };
            endClock.Click += async () => { if (await TimeKit.PickTime(Sheets, endTime, "Ends") is { } t) { endTime = t; if (endDay + endTime <= startDay + startTime) endDay = startDay.AddDays(endTime <= startTime ? 1 : 0); Show(); } };
            var startRow = new StackPanel { Orientation = Orientation.Horizontal };
            startRow.Children.Add(startDate);
            startRow.Children.Add(startClock);
            var endRow = new StackPanel { Orientation = Orientation.Horizontal };
            endRow.Children.Add(endDate);
            endRow.Children.Add(endClock);
            s.Children.Add(TimeKit.Group(
                TimeKit.Row("All-day", allDaySwitch),
                TimeKit.Row("Starts", startRow),
                TimeKit.Row("Ends", endRow),
                TimeKit.Row("Repeat", repeat, async () =>
                {
                    var (picked, rule) = await RepeatPicker.Pick(Sheets, c.RRule, startDay + startTime);
                    if (picked) { c.RRule = rule; Show(); }
                })));
            s.Children.Add(warn);

            // Calendar and colour.
            var locals = CalendarApp.LocalCalendars.ToList();
            var calRight = new StackPanel { Orientation = Orientation.Horizontal };
            var calDot = TimeKit.Dot(CalendarApp.Calendar(c.CalendarId)?.Color ?? "#007AFF");
            var calName = Ui.Text(CalendarApp.Calendar(c.CalendarId)?.Name ?? "", 15, Theme.SubText);
            calName.Margin = new Thickness(8, 0, 0, 0);
            calRight.Children.Add(calDot);
            calRight.Children.Add(calName);
            var colorRight = new StackPanel { Orientation = Orientation.Horizontal };
            var colorDot = TimeKit.Dot(c.Color ?? CalendarApp.Calendar(c.CalendarId)?.Color ?? "#007AFF");
            var colorName = Ui.Text(c.Color is null ? "Calendar colour" : "Custom", 15, Theme.SubText);
            colorName.Margin = new Thickness(8, 0, 0, 0);
            colorRight.Children.Add(colorDot);
            colorRight.Children.Add(colorName);
            s.Children.Add(TimeKit.Group(
                TimeKit.Row("Calendar", calRight, async () =>
                {
                    int i = await TimeKit.PickOne(Sheets, "Calendar", locals.Select(x => x.Name).ToList(), locals.FindIndex(x => x.Id == c.CalendarId));
                    if (i < 0) return;
                    c.CalendarId = locals[i].Id;
                    calDot.Fill = TimeKit.Brush(locals[i].Color);
                    calName.Text = locals[i].Name;
                    if (c.Color is null) colorDot.Fill = TimeKit.Brush(locals[i].Color);
                }),
                TimeKit.Row("Colour", colorRight, async () =>
                {
                    var picked = await Sheets.Show<string?>(d2 =>
                    {
                        var p = new StackPanel();
                        p.Children.Add(SheetHost.Header("Event colour"));
                        p.Children.Add(TimeKit.Swatches(c.Color ?? "", h => d2(h), allowNone: true));
                        var cancel = new GlassButton(null, "Cancel");
                        cancel.Click += () => d2(null);
                        p.Children.Add(SheetHost.Buttons(cancel));
                        return p;
                    }, 520);
                    if (picked is null) return;
                    c.Color = picked.Length == 0 ? null : picked;
                    colorDot.Fill = TimeKit.Brush(c.Color ?? CalendarApp.Calendar(c.CalendarId)?.Color);
                    colorName.Text = c.Color is null ? "Calendar colour" : "Custom";
                })));

            // Alerts.
            var alerts = new StackPanel();
            void FillAlerts()
            {
                alerts.Children.Clear();
                foreach (int m in c.Alerts.OrderByDescending(x => x).ToList())
                {
                    var row = new DockPanel { Margin = new Thickness(14, 2, 6, 2) };
                    var remove = new GlassButton(Glyph.Close, null, circle: true) { Width = 40, Height = 40, MinWidth = 40, MinHeight = 40 };
                    AutomationProperties.SetName(remove, "Remove alert");
                    remove.Click += () => { c.Alerts.Remove(m); FillAlerts(); };
                    DockPanel.SetDock(remove, Dock.Right);
                    row.Children.Add(remove);
                    row.Children.Add(Ui.Text(CalendarApp.AlertText(m, allDay), 15));
                    alerts.Children.Add(row);
                }
                if (c.Alerts.Count < 5)
                {
                    var add = new GlassButton("", c.Alerts.Count == 0 ? "Add an alert" : "Add another alert") { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(6) };
                    add.SetRest(Brushes.Transparent);
                    add.BorderThickness = new Thickness(0);
                    add.SetForeground(P.AccentText);
                    add.Click += async () =>
                    {
                        var choices = allDay ? CalendarApp.AllDayAlertChoices : CalendarApp.TimedAlertChoices;
                        int i = await TimeKit.PickOne(Sheets, "Alert", choices.Select(x => CalendarApp.AlertText(x, allDay)).ToList(), -1);
                        if (i >= 0 && !c.Alerts.Contains(choices[i])) { c.Alerts.Add(choices[i]); FillAlerts(); }
                    };
                    alerts.Children.Add(add);
                }
            }
            allDaySwitch.Toggled += on =>
            {
                // Alerts make sense differently for all-day events: switch to the defaults for the kind.
                c.Alerts = new List<int>(on ? S.DefaultAllDayAlerts : S.DefaultAlerts);
                FillAlerts();
            };
            FillAlerts();
            s.Children.Add(TimeKit.Caption("Alerts"));
            s.Children.Add(TimeKit.Group(alerts));

            var url = new GlassTextBox("URL", c.Url ?? "", 15);
            var notes = new GlassTextBox("Notes", c.Notes ?? "", 15) { Margin = new Thickness(0, 8, 0, 0) };
            notes.Box.AcceptsReturn = true;
            notes.Box.TextWrapping = TextWrapping.Wrap;
            notes.Box.MinHeight = 90;
            notes.Box.VerticalContentAlignment = VerticalAlignment.Top;
            s.Children.Add(url);
            s.Children.Add(notes);
            Show();

            var cancelB = new GlassButton(null, "Cancel");
            cancelB.Click += () => done(false);
            var save = new GlassButton(null, heading == "New Event" ? "Add" : "Done", accent: true);
            void Commit()
            {
                if (allDay ? endDay < startDay : endDay + endTime < startDay + startTime) { Show(); return; }
                c.Title = title.Text.Trim();
                c.Location = location.Text.Trim().Length > 0 ? location.Text.Trim() : null;
                c.Url = url.Text.Trim().Length > 0 ? url.Text.Trim() : null;
                c.Notes = notes.Text.Trim().Length > 0 ? notes.Text.TrimEnd() : null;
                done(true);
            }
            save.Click += Commit;
            title.Box.KeyDown += (_, k) => { if (k.Key == Key.Enter) Commit(); };
            s.Children.Add(SheetHost.Buttons(cancelB, save));
            return TimeKit.Scroll(s, 780);
        }, 640);
        if (ok != true) return null;
        c.AllDay = allDay;
        if (allDay)
        {
            c.Start = startDay;
            c.End = endDay.AddDays(1);
            c.TimeZone = null;
        }
        else
        {
            c.Start = startDay + startTime;
            c.End = endDay + endTime;
            if (c.End <= c.Start) c.End = c.Start.AddMinutes(30);
            c.TimeZone ??= TimeZoneMap.Key(TimeZoneInfo.Local);
        }
        return c;
    }

    // ───────── search ─────────

    async Task Search()
    {
        var picked = await Sheets.Show<Occurrence?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("Search"));
            var box = new GlassTextBox("Events, places and notes", "", 17);
            s.Children.Add(box);
            var results = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
            var scroll = TimeKit.Scroll(results, 460);
            scroll.Height = 460;
            s.Children.Add(scroll);
            List<Occurrence>? pool = null;
            void Fill()
            {
                results.Children.Clear();
                var q = box.Text.Trim();
                if (q.Length < 2) { results.Children.Add(Ui.Text("Type at least two letters.", 15, Theme.SubText)); return; }
                pool ??= CalendarApp.Occurrences(DateTime.Today.AddYears(-1), DateTime.Today.AddYears(2), LayerDetail.Month);
                bool Match(string? t) => t is not null && t.Contains(q, StringComparison.CurrentCultureIgnoreCase);
                var found = pool.Where(o => Match(o.Event.Title) || Match(o.Event.Location) || Match(o.Event.Notes))
                    .OrderBy(o => o.Start < DateTime.Today ? 1 : 0).ThenBy(o => o.Start < DateTime.Today ? -o.Start.Ticks : o.Start.Ticks).Take(120).ToList();
                if (found.Count == 0) { results.Children.Add(Ui.Text("No events found.", 15, Theme.SubText)); return; }
                bool pastHeader = false;
                foreach (var o in found)
                {
                    if (o.Start < DateTime.Today && !pastHeader) { pastHeader = true; results.Children.Add(TimeKit.Caption("Past")); }
                    var row = new DockPanel { Margin = new Thickness(10, 6, 10, 6) };
                    var dot = TimeKit.Dot(CalendarApp.ColorOf(o.Event), 10);
                    dot.Margin = new Thickness(0, 0, 12, 0);
                    DockPanel.SetDock(dot, Dock.Left);
                    row.Children.Add(dot);
                    var when = Ui.Text(o.Start.ToString("ddd d MMM yyyy", CultureInfo.CurrentCulture) + (o.AllDay ? "" : "  " + TimeKit.Time(o.Start)), 13, Theme.SubText);
                    DockPanel.SetDock(when, Dock.Right);
                    row.Children.Add(when);
                    var texts = new StackPanel();
                    texts.Children.Add(Ui.Text(o.Event.Title, 16));
                    if (!string.IsNullOrEmpty(o.Event.Location)) texts.Children.Add(Ui.Text(o.Event.Location!, 13, Theme.SubText));
                    row.Children.Add(texts);
                    var occ = o;
                    results.Children.Add(TimeKit.Pressable(row, () => done(occ), o.Event.Title));
                }
            }
            box.Box.TextChanged += (_, _) => Fill();
            box.Loaded += (_, _) => box.Box.Focus();
            Fill();
            var close = new GlassButton(null, "Close");
            close.Click += () => done(null);
            s.Children.Add(SheetHost.Buttons(close));
            return s;
        }, 620);
        if (picked is null) return;
        ShowDay(picked.Start.Date);
        await ShowDetails(picked);
    }

    // ───────── calendars ─────────

    async Task ManageCalendars()
    {
        while (true)
        {
            var next = await Sheets.Show<string?>(done =>
            {
                var s = new StackPanel();
                s.Children.Add(SheetHost.Header("Calendars"));
                void Section(string caption, IEnumerable<CalendarInfo> cals)
                {
                    var list = cals.ToList();
                    if (list.Count == 0) return;
                    s.Children.Add(TimeKit.Caption(caption));
                    var rows = new List<UIElement>();
                    foreach (var cal in list)
                    {
                        var g = new Grid { MinHeight = 56, Margin = new Thickness(14, 0, 8, 0) };
                        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                        g.ColumnDefinitions.Add(new ColumnDefinition());
                        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                        var dot = TimeKit.Dot(cal.Color, 14);
                        dot.Margin = new Thickness(0, 0, 12, 0);
                        g.Children.Add(dot);
                        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                        texts.Children.Add(Ui.Text(cal.Name + (cal.Kind == CalendarKind.Local && cal == CalendarApp.DefaultCalendar ? "  (default)" : ""), 16));
                        string? detail = cal.Kind switch
                        {
                            CalendarKind.Subscription => cal.LastError is { } err ? "⚠ " + err : $"{CalendarApp.FeedCount(cal)} events · " + (cal.LastRefreshUtc is { } r ? "updated " + Ago(r) : "not downloaded yet"),
                            CalendarKind.Windows => CalendarApp.WindowsStatus,
                            _ => $"{CalendarApp.FeedCount(cal)} events",
                        };
                        if (detail is not null) texts.Children.Add(Ui.Text(detail, 12, cal.LastError is not null && cal.Kind == CalendarKind.Subscription ? TimeKit.Red : Theme.SubText));
                        var tap = TimeKit.Pressable(texts, () => done("edit:" + cal.Id), "Edit " + cal.Name);
                        tap.HorizontalContentAlignmentLeft = true;
                        Grid.SetColumn(tap, 1);
                        g.Children.Add(tap);
                        var sw = new ToggleSwitch(cal.Visible);
                        AutomationProperties.SetName(sw, "Show " + cal.Name);
                        sw.Toggled += on => { cal.Visible = on; CalendarApp.Save(); };
                        Grid.SetColumn(sw, 2);
                        g.Children.Add(sw);
                        rows.Add(g);
                    }
                    s.Children.Add(TimeKit.Group(rows.ToArray()));
                }
                Section("On this PC", CalendarApp.Data.Calendars.Where(c => c.Kind == CalendarKind.Local));
                Section("Subscribed", CalendarApp.Data.Calendars.Where(c => c.Kind == CalendarKind.Subscription));
                Section("Windows", CalendarApp.Data.Calendars.Where(c => c.Kind == CalendarKind.Windows));
                LayerSection(s, id => done("layer:" + id));
                var add = new GlassButton(Glyph.Add, "Add Calendar");
                add.Click += () => done("add");
                var sub = new GlassButton(Glyph.Globe, "Subscribe…");
                sub.Click += () => done("subscribe");
                var close = new GlassButton(null, "Done", accent: true);
                close.Click += () => done(null);
                s.Children.Add(SheetHost.Buttons(add, sub, close));
                return TimeKit.Scroll(s, 760);
            }, 600);
            if (next is null) return;
            if (next == "add") await EditCalendar(null);
            else if (next == "subscribe") { await Subscribe(null); }
            else if (next.StartsWith("edit:") && CalendarApp.Calendar(next[5..]) is { } cal) await EditCalendar(cal);
            else if (next.StartsWith("layer:") && Enum.TryParse<Arctolite.Core.Apps.Calendar.CalendarLayer>(next[6..], out var layer)) await EditLayer(layer);
        }
    }

    static string Ago(DateTime utc)
    {
        var d = DateTime.UtcNow - utc;
        return d.TotalMinutes < 1 ? "just now" : d.TotalMinutes < 60 ? $"{(int)d.TotalMinutes} min ago" : d.TotalHours < 24 ? $"{(int)d.TotalHours} h ago" : utc.ToLocalTime().ToString("d MMM", CultureInfo.CurrentCulture);
    }

    static readonly (string label, int minutes)[] RefreshChoices = { ("Every 15 minutes", 15), ("Every hour", 60), ("Every 6 hours", 360), ("Every day", 1440), ("Every week", 10080) };

    async Task EditCalendar(CalendarInfo? existing)
    {
        var c = existing ?? new CalendarInfo { Name = "", Color = TimeKit.Colors[(CalendarApp.Data.Calendars.Count * 4) % TimeKit.Colors.Length] };
        string name = c.Name, color = c.Color, url = c.Url ?? "";
        int refresh = c.RefreshMinutes;
        bool alerts = c.Alerts, makeDefault = existing is not null && existing.Kind == CalendarKind.Local && existing == CalendarApp.DefaultCalendar;
        var result = await Sheets.Show<string?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header(existing is null ? "New Calendar" : c.Kind == CalendarKind.Subscription ? "Subscription" : "Calendar"));
            var box = new GlassTextBox("Name", name, 18);
            box.Box.TextChanged += (_, _) => name = box.Text;
            box.Loaded += (_, _) => { if (existing is null) box.Box.Focus(); };
            s.Children.Add(box);
            s.Children.Add(TimeKit.Caption("Colour"));
            s.Children.Add(TimeKit.Swatches(color, h => color = h));
            if (c.Kind == CalendarKind.Subscription)
            {
                var urlBox = new GlassTextBox("Address (https:// or webcal://)", url, 14) { Margin = new Thickness(0, 10, 0, 10) };
                urlBox.Box.TextChanged += (_, _) => url = urlBox.Text;
                s.Children.Add(urlBox);
                var chips = new ChoiceChips(RefreshChoices.Select(r => r.label).ToList(), Math.Max(0, Array.FindIndex(RefreshChoices, r => r.minutes == refresh)));
                chips.SelectionChanged += i => refresh = RefreshChoices[i].minutes;
                s.Children.Add(TimeKit.Caption("Refresh"));
                s.Children.Add(chips);
                var alertSwitch = new ToggleSwitch(alerts);
                alertSwitch.Toggled += on => alerts = on;
                s.Children.Add(TimeKit.Group(TimeKit.Row("Alerts from this calendar", alertSwitch)));
                if (c.LastError is not null) s.Children.Add(Ui.Text("Last refresh: " + c.LastError, 13, TimeKit.Red, wrap: true));
            }
            if (c.Kind == CalendarKind.Local)
            {
                var def = new ToggleSwitch(makeDefault);
                def.Toggled += on => makeDefault = on;
                var g = TimeKit.Group(TimeKit.Row("Default for new events", def));
                g.Margin = new Thickness(0, 12, 0, 0);
                s.Children.Add(g);
            }
            var buttons = new List<GlassButton>();
            if (existing is not null && (existing.Kind != CalendarKind.Local || CalendarApp.LocalCalendars.Count() > 1))
            {
                var del = new GlassButton(Glyph.Delete, existing.Kind == CalendarKind.Subscription ? "Unsubscribe" : existing.Kind == CalendarKind.Windows ? "Hide" : "Delete", danger: true);
                del.Click += () => done("delete");
                buttons.Add(del);
            }
            if (existing?.Kind == CalendarKind.Subscription)
            {
                var r = new GlassButton(Glyph.Refresh, null, circle: true);
                AutomationProperties.SetName(r, "Refresh now");
                r.ToolTip = "Refresh now";
                r.Click += () => done("refresh");
                buttons.Add(r);
            }
            var cancel = new GlassButton(null, "Cancel");
            cancel.Click += () => done(null);
            var save = new GlassButton(null, "Done", accent: true);
            save.Click += () => { if (name.Trim().Length > 0) done("save"); };
            buttons.Add(cancel);
            buttons.Add(save);
            s.Children.Add(SheetHost.Buttons(buttons.ToArray()));
            return TimeKit.Scroll(s, 720);
        }, 560);
        if (result is null) return;
        if (result == "delete" && existing is not null)
        {
            if (existing.Kind == CalendarKind.Windows) { existing.Visible = false; S.WindowsCalendars = false; CalendarApp.Save(); return; }
            int n = CalendarApp.FeedCount(existing);
            if (!await Sheets.Confirm(existing.Kind == CalendarKind.Subscription ? $"Unsubscribe from “{existing.Name}”?" : $"Delete “{existing.Name}”?",
                    existing.Kind == CalendarKind.Subscription ? "Its events disappear from this PC; the calendar itself isn't changed." : $"Its {n} event{(n == 1 ? "" : "s")} will be deleted too.", existing.Kind == CalendarKind.Subscription ? "Unsubscribe" : "Delete", danger: true)) return;
            CalendarApp.RemoveCalendar(existing);
            return;
        }
        c.Name = name.Trim().Length > 0 ? name.Trim() : c.Name;
        c.Color = color;
        bool urlChanged = c.Kind == CalendarKind.Subscription && url.Trim().Length > 0 && url.Trim() != c.Url;
        if (c.Kind == CalendarKind.Subscription) { c.RefreshMinutes = refresh; c.Alerts = alerts; if (urlChanged) { c.Url = url.Trim(); c.ETag = null; } }
        if (existing is null) CalendarApp.Data.Calendars.Add(c);
        if (c.Kind == CalendarKind.Local && makeDefault) S.DefaultCalendarId = c.Id;
        else if (c.Kind == CalendarKind.Local && !makeDefault && S.DefaultCalendarId == c.Id) S.DefaultCalendarId = null;
        CalendarApp.Save();
        if (result == "refresh" || urlChanged)
        {
            Toast("Refreshing " + c.Name + "…");
            var err = await CalendarApp.Refresh(c, force: true);
            Toast(err is null ? $"{c.Name}: {CalendarApp.FeedCount(c)} events" : "Couldn't refresh: " + err);
        }
    }

    static readonly (string name, string id)[] Holidays =
    {
        ("United States", "en.usa"), ("United Kingdom", "en.uk"), ("Canada", "en.canadian"), ("Australia", "en.australian"),
        ("Ireland", "en.irish"), ("India", "en.indian"), ("Germany", "de.german"), ("France", "fr.french"), ("Spain", "es.spain"),
        ("Italy", "it.italian"), ("Netherlands", "nl.dutch"), ("Brazil", "pt.brazilian"), ("Japan", "ja.japanese"), ("Mexico", "es.mexican"),
    };

    /// <summary>Subscribes to a calendar on the web (Outlook / Google / iCloud links, webcal://, holidays).</summary>
    public async Task Subscribe(string? url)
    {
        string address = url ?? "", name = "";
        string color = TimeKit.Colors[(CalendarApp.Data.Calendars.Count * 5 + 3) % TimeKit.Colors.Length];
        var go = await Sheets.Show<bool?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("Subscribe to a calendar",
                "Paste a calendar's address. Outlook: Settings › Calendar › Shared calendars › Publish (ICS link). Google: a calendar's settings › Secret address in iCal format. iCloud: share the calendar as a Public Calendar."));
            var box = new GlassTextBox("https://… or webcal://…", address, 15);
            box.Box.TextChanged += (_, _) => address = box.Text;
            box.Loaded += (_, _) => box.Box.Focus();
            s.Children.Add(box);
            var nameBox = new GlassTextBox("Name (optional — taken from the calendar)", name, 15) { Margin = new Thickness(0, 8, 0, 0) };
            nameBox.Box.TextChanged += (_, _) => name = nameBox.Text;
            s.Children.Add(nameBox);
            s.Children.Add(TimeKit.Caption("Colour"));
            s.Children.Add(TimeKit.Swatches(color, h => color = h));
            s.Children.Add(TimeKit.Caption("Holidays"));
            var wrap = new WrapPanel();
            foreach (var (country, id) in Holidays)
            {
                var b = new GlassButton(null, country) { Margin = new Thickness(0, 0, 8, 8) };
                b.Click += () =>
                {
                    box.Text = $"https://calendar.google.com/calendar/ical/{id}%23holiday%40group.v.calendar.google.com/public/basic.ics";
                    nameBox.Text = "Holidays in " + country;
                };
                wrap.Children.Add(b);
            }
            s.Children.Add(wrap);
            var cancel = new GlassButton(null, "Cancel");
            cancel.Click += () => done(false);
            var ok = new GlassButton(null, "Subscribe", accent: true);
            ok.Click += () => { if (address.Trim().Length > 6) done(true); };
            box.Box.KeyDown += (_, k) => { if (k.Key == Key.Enter && address.Trim().Length > 6) done(true); };
            s.Children.Add(SheetHost.Buttons(cancel, ok));
            return TimeKit.Scroll(s, 760);
        }, 620);
        if (go != true) return;
        Toast("Downloading the calendar…");
        var (cal, err) = await CalendarApp.AddSubscription(address, name, color);
        if (err is not null)
        {
            if (await Sheets.Confirm("Couldn't subscribe", err + "\n\nKeep the subscription and try again later?", "Keep it")) return;
            CalendarApp.RemoveCalendar(cal);
            return;
        }
        Toast($"Subscribed to {cal.Name}: {CalendarApp.FeedCount(cal)} events");
    }
}
