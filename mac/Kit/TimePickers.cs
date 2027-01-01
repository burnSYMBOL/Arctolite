using System.Globalization;

namespace Arctolite.UI.Apps.Calendar;

/// <summary>Date, time and repeat pickers shown as sheets, shared by Calendar, Reminders and Clock.</summary>
public static partial class TimeKit
{
    // ───────── date and time sheets ─────────

    /// <summary>A month calendar for picking a day (scroll or arrows for other months). With <paramref name="typed"/> there's a box too, for a date far away (between those two).</summary>
    public static Task<DateTime?> PickDate(SheetHost sheets, DateTime initial, string title = "Date", (DateTime From, DateTime To)? typed = null)
    {
        return sheets.Show<DateTime?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header(title));
            var grid = new MonthPicker(initial.Date);
            grid.Picked += d => done(d);
            if (typed is { } range)
            {
                var box = new GlassTextBox("Or type a date, like " + new DateTime(1969, 7, 20).ToString("d", CultureInfo.CurrentCulture), "") { Margin = new Thickness(0, 0, 0, 4) }; AutomationProperties.SetName(box.Box, "Type a date"); var say = Ui.Text("", 13, Skin.SubText, wrap: true); say.Margin = new Thickness(4, 0, 0, 6);
                DateTime? Read() => DateTime.TryParse(box.Text.Trim(), CultureInfo.CurrentCulture, DateTimeStyles.None, out var t) || DateTime.TryParse(box.Text.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.None, out t) ? t.Date : null; bool In(DateTime t) => t >= range.From && t <= range.To;
                box.Box.TextChanged += (_, _) => say.Text = box.Text.Trim().Length == 0 ? "" : Read() is not { } t ? "That doesn’t read as a date yet." : !In(t) ? $"Between the years {range.From.Year} and {range.To.Year}, please." : t.ToString("D", CultureInfo.CurrentCulture) + ": press Return to go there.";
                box.Box.KeyDown += (_, e) => { if (e.Key != Key.Enter) return; e.Handled = true; if (Read() is { } t && In(t)) done(t); }; s.Children.Add(box); s.Children.Add(say);
            }
            s.Children.Add(grid);
            var today = new GlassButton(null, "Today");
            today.Click += () => done(DateTime.Today);
            var cancel = new GlassButton(null, "Cancel");
            cancel.Click += () => done(null);
            s.Children.Add(SheetHost.Buttons(today, cancel));
            return s;
        }, 460);
    }

    /// <summary>Hours and minutes as big buttons (five-minute steps, with ±1 for exact minutes).</summary>
    public static Task<TimeSpan?> PickTime(SheetHost sheets, TimeSpan initial, string title = "Time", bool? h24 = null)
    {
        bool use24 = h24 ?? Use24h;
        return sheets.Show<TimeSpan?>(done =>
        {
            int hour = initial.Hours, minute = initial.Minutes;
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header(title));
            var big = Ui.Text("", 44, Skin.Text, FontWeights.SemiBold);
            big.HorizontalAlignment = HorizontalAlignment.Center;
            big.Margin = new Thickness(0, 0, 0, 10);
            s.Children.Add(big);
            var hours = new UniformGrid { Columns = 6 };
            var mins = new UniformGrid { Columns = 6 };
            var hourButtons = new List<GlassButton>();
            var minButtons = new List<GlassButton>();
            void Refresh()
            {
                big.Text = Time(new TimeSpan(hour, minute, 0), use24);
                for (int i = 0; i < 24; i++) hourButtons[i].SetAccent(i == hour);
                for (int i = 0; i < 12; i++) minButtons[i].SetAccent(i * 5 == minute);
            }
            for (int i = 0; i < 24; i++)
            {
                int h = i;
                string label = use24 ? h.ToString("00") : (h % 12 == 0 ? 12 : h % 12) + (h < 12 ? "a" : "p");
                var b = new GlassButton(null, label) { Margin = new Thickness(3), Padding = new Thickness(0) };
                b.Click += () => { hour = h; Refresh(); };
                hourButtons.Add(b);
                hours.Children.Add(b);
            }
            for (int i = 0; i < 12; i++)
            {
                int m = i * 5;
                var b = new GlassButton(null, ":" + m.ToString("00")) { Margin = new Thickness(3), Padding = new Thickness(0) };
                b.Click += () => { minute = m; Refresh(); };
                minButtons.Add(b);
                mins.Children.Add(b);
            }
            s.Children.Add(Caption("Hour"));
            s.Children.Add(hours);
            s.Children.Add(Caption("Minute"));
            s.Children.Add(mins);
            var fine = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0) };
            var minus = new GlassButton(Glyph.Minus, "1 min");
            var plus = new GlassButton(Glyph.Add, "1 min") { Margin = new Thickness(10, 0, 0, 0) };
            minus.Click += () => { int t = (hour * 60 + minute + 1439) % 1440; hour = t / 60; minute = t % 60; Refresh(); };
            plus.Click += () => { int t = (hour * 60 + minute + 1) % 1440; hour = t / 60; minute = t % 60; Refresh(); };
            fine.Children.Add(minus);
            fine.Children.Add(plus);
            s.Children.Add(fine);
            Refresh();
            var cancel = new GlassButton(null, "Cancel");
            var ok = new GlassButton(null, "Done", accent: true);
            cancel.Click += () => done(null);
            ok.Click += () => done(new TimeSpan(hour, minute, 0));
            s.Children.Add(SheetHost.Buttons(cancel, ok));
            return Sheet(s, 700);
        }, 520);
    }

    /// <summary>A list of choices with a tick next to the current one.</summary>
    public static async Task<int> PickOne(SheetHost sheets, string title, IReadOnlyList<string> options, int current, string? subtitle = null)
    {
        var r = await sheets.Show<int?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header(title, subtitle));
            var rows = new List<UIElement>();
            for (int i = 0; i < options.Count; i++)
            {
                int idx = i;
                var tick = Ui.Icon(Glyph.Check, 16, Skin.AccentInk);
                tick.Visibility = i == current ? Visibility.Visible : Visibility.Hidden;
                rows.Add(Row(options[i], tick, null) is Border plain ? Pressable(plain, () => done(idx), options[i]) : new Border());
            }
            s.Children.Add(Group(rows.ToArray()));
            var cancel = new GlassButton(null, "Cancel");
            cancel.Click += () => done(null);
            s.Children.Add(SheetHost.Buttons(cancel));
            return Sheet(s, 640);
        }, 460);
        return r ?? -1;
    }
}

/// <summary>Choosing how something repeats: the usual choices, or a custom rule (stored as RRULE text).</summary>
public static class RepeatPicker
{
    static readonly (string name, string? rule)[] Presets =
    {
        ("Never", null), ("Every Day", "FREQ=DAILY"), ("Every Weekday", "FREQ=WEEKLY;BYDAY=MO,TU,WE,TH,FR"), ("Every Week", "FREQ=WEEKLY"),
        ("Every 2 Weeks", "FREQ=WEEKLY;INTERVAL=2"), ("Every Month", "FREQ=MONTHLY"), ("Every Year", "FREQ=YEARLY"),
    };

    /// <summary>"Never", "Every Week", or the rule in plain English.</summary>
    public static string Describe(string? rule, DateTime start)
    {
        if (string.IsNullOrEmpty(rule)) return "Never";
        foreach (var (name, r) in Presets) if (r == rule) return name;
        return Arctolite.Core.Apps.Calendar.RecurrenceRule.Parse(rule)?.Describe(start) ?? "Custom";
    }

    /// <summary>The chosen rule; <c>ok</c> is false when the sheet was cancelled.</summary>
    public static async Task<(bool ok, string? rule)> Pick(SheetHost sheets, string? current, DateTime start)
    {
        var names = Presets.Select(p => p.name).Append("Custom…").ToList();
        int cur = Array.FindIndex(Presets, p => p.rule == current);
        if (cur < 0) cur = Presets.Length;
        int i = await TimeKit.PickOne(sheets, "Repeat", names, cur, string.IsNullOrEmpty(current) || cur < Presets.Length ? null : Describe(current, start));
        if (i < 0) return (false, current);
        if (i < Presets.Length) return (true, Presets[i].rule);
        var custom = await Custom(sheets, current, start);
        return custom is null ? (false, current) : (true, custom);
    }

    /// <summary>Frequency, interval, weekdays (weekly), day or weekday of the month (monthly), and an end.</summary>
    static Task<string?> Custom(SheetHost sheets, string? current, DateTime start)
    {
        var rule = Arctolite.Core.Apps.Calendar.RecurrenceRule.Parse(current) ?? new Arctolite.Core.Apps.Calendar.RecurrenceRule { Freq = Arctolite.Core.Apps.Calendar.Frequency.Weekly };
        return sheets.Show<string?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("Custom repeat"));
            var freqNames = new[] { "Daily", "Weekly", "Monthly", "Yearly" };
            var freqs = new[] { Arctolite.Core.Apps.Calendar.Frequency.Daily, Arctolite.Core.Apps.Calendar.Frequency.Weekly, Arctolite.Core.Apps.Calendar.Frequency.Monthly, Arctolite.Core.Apps.Calendar.Frequency.Yearly };
            int f = Math.Max(0, Array.IndexOf(freqs, rule.Freq));
            var freq = new Segmented(freqNames, f, Skin.GlassFill, Skin.AccentBrush, Skin.Text) { Margin = new Thickness(0, 0, 0, 14) };
            s.Children.Add(freq);
            int interval = rule.Interval;
            var every = Ui.Text("", 16);
            var minus = new GlassButton(Glyph.Minus, null, circle: true);
            var plus = new GlassButton(Glyph.Add, null, circle: true) { Margin = new Thickness(8, 0, 0, 0) };
            AutomationProperties.SetName(minus, "Less often");
            AutomationProperties.SetName(plus, "More apart");
            var stepper = new StackPanel { Orientation = Orientation.Horizontal };
            stepper.Children.Add(minus);
            stepper.Children.Add(plus);
            s.Children.Add(TimeKit.Group(TimeKit.Row("Every", null) is Border row && row.Child is Grid rg ? WithRight(row, rg, every, stepper) : new Border()));

            // Weekly: weekdays.
            var days = new UniformGrid { Rows = 1, Margin = new Thickness(0, 0, 0, 14) };
            var chosenDays = new HashSet<DayOfWeek>(rule.ByDay.Select(d => d.Day));
            if (chosenDays.Count == 0) chosenDays.Add(start.DayOfWeek);
            for (int i = 0; i < 7; i++)
            {
                var dow = (DayOfWeek)(((int)TimeKit.FirstDay + i) % 7);
                var b = new GlassButton(null, CultureInfo.CurrentCulture.DateTimeFormat.GetShortestDayName(dow)) { Margin = new Thickness(2), Padding = new Thickness(0), CornerRadius = new CornerRadius(22) };
                b.SetAccent(chosenDays.Contains(dow));
                b.Click += () => { if (!chosenDays.Remove(dow)) chosenDays.Add(dow); if (chosenDays.Count == 0) chosenDays.Add(dow); b.SetAccent(chosenDays.Contains(dow)); };
                days.Children.Add(b);
            }
            s.Children.Add(days);

            // Monthly: the same date, or the same weekday of the month.
            int week = (start.Day - 1) / 7 + 1;
            bool last = start.AddDays(7).Month != start.Month;
            string nth = last && week >= 4 ? "last" : new[] { "", "first", "second", "third", "fourth", "fifth" }[week];
            var monthly = new ChoiceChips(new[] { $"On day {start.Day}", $"On the {nth} {start:dddd}" }, rule.ByDay.Count > 0 && rule.Freq == Arctolite.Core.Apps.Calendar.Frequency.Monthly ? 1 : 0) { Margin = new Thickness(0, 0, 0, 14) };
            s.Children.Add(monthly);

            // End.
            var endChips = new ChoiceChips(new[] { "Never ends", "After a number of times", "On a date" }, rule.Count is not null ? 1 : rule.Until is not null ? 2 : 0);
            s.Children.Add(TimeKit.Caption("Ends"));
            s.Children.Add(endChips);
            var countBox = new GlassTextBox("Times", (rule.Count ?? 10).ToString(CultureInfo.CurrentCulture), 16) { Width = 120, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) };
            DateTime until = rule.Until?.Date ?? start.Date.AddMonths(3);
            var untilButton = new GlassButton(null, until.ToString("D", CultureInfo.CurrentCulture)) { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) };
            untilButton.Click += async () => { if (await TimeKit.PickDate(sheets, until, "Ends on") is { } d) { until = d; untilButton.Text = d.ToString("D", CultureInfo.CurrentCulture); } };
            s.Children.Add(countBox);
            s.Children.Add(untilButton);
            var summary = Ui.Text("", 14, Skin.SubText, wrap: true);
            summary.Margin = new Thickness(0, 14, 0, 0);
            s.Children.Add(summary);

            Arctolite.Core.Apps.Calendar.RecurrenceRule Build()
            {
                var r = new Arctolite.Core.Apps.Calendar.RecurrenceRule { Freq = freqs[freq.Selected], Interval = interval };
                if (r.Freq == Arctolite.Core.Apps.Calendar.Frequency.Weekly && !(chosenDays.Count == 1 && chosenDays.Contains(start.DayOfWeek)))
                    foreach (var d in chosenDays.OrderBy(d => ((int)d + 6) % 7)) r.ByDay.Add((0, d));
                if (r.Freq == Arctolite.Core.Apps.Calendar.Frequency.Monthly && monthly.Selected == 1) r.ByDay.Add((nth == "last" ? -1 : week, start.DayOfWeek));
                if (endChips.Selected == 1 && int.TryParse(countBox.Text, out int n) && n > 0) r.Count = Math.Min(n, 999);
                if (endChips.Selected == 2) { r.Until = until.Date; r.UntilIsDate = true; }
                return r;
            }
            void Update()
            {
                var unit = new[] { "day", "week", "month", "year" }[freq.Selected];
                every.Text = interval == 1 ? unit : $"{interval} {unit}s";
                days.Visibility = freq.Selected == 1 ? Visibility.Visible : Visibility.Collapsed;
                monthly.Visibility = freq.Selected == 2 ? Visibility.Visible : Visibility.Collapsed;
                countBox.Visibility = endChips.Selected == 1 ? Visibility.Visible : Visibility.Collapsed;
                untilButton.Visibility = endChips.Selected == 2 ? Visibility.Visible : Visibility.Collapsed;
                summary.Text = Build().Describe(start);
            }
            minus.Click += () => { interval = Math.Max(1, interval - 1); Update(); };
            plus.Click += () => { interval = Math.Min(99, interval + 1); Update(); };
            freq.Changed += _ => Update();
            monthly.SelectionChanged += _ => Update();
            endChips.SelectionChanged += _ => Update();
            countBox.Box.TextChanged += (_, _) => Update();
            foreach (var b in days.Children.OfType<GlassButton>()) b.Click += Update;
            Update();
            var cancel = new GlassButton(null, "Cancel");
            cancel.Click += () => done(null);
            var ok = new GlassButton(null, "Done", accent: true);
            ok.Click += () => done(Build().ToString());
            s.Children.Add(SheetHost.Buttons(cancel, ok));
            return TimeKit.Sheet(s, 700);
        }, 560);
    }

    static Border WithRight(Border row, Grid g, TextBlock text, StackPanel stepper)
    {
        var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        text.Margin = new Thickness(0, 0, 12, 0);
        right.Children.Add(text);
        right.Children.Add(stepper);
        Grid.SetColumn(right, 1);
        g.Children.Add(right);
        return row;
    }
}

/// <summary>An iOS segmented control: one pill with a highlighted choice.</summary>
public sealed class Segmented : Border
{
    readonly List<GlassButton> _buttons = new();
    readonly Brush _on, _off, _text;
    public int Selected { get; private set; }
    public event Action<int>? Changed;

    public Segmented(IReadOnlyList<string> options, int selected, Brush track, Brush on, Brush text)
    {
        _on = on; _off = Brushes.Transparent; _text = text;
        Background = track;
        CornerRadius = new CornerRadius(14);
        Padding = new Thickness(3);
        var g = new UniformGrid { Rows = 1 };
        for (int i = 0; i < options.Count; i++)
        {
            int idx = i;
            var b = new GlassButton(null, options[i]) { Padding = new Thickness(14, 0, 14, 0), MinHeight = 36, CornerRadius = new CornerRadius(11), BorderThickness = new Thickness(0) };
            b.Click += () => Select(idx, true);
            _buttons.Add(b);
            g.Children.Add(b);
        }
        Child = g;
        Select(selected, false);
    }

    public void Select(int i, bool raise)
    {
        Selected = Math.Clamp(i, 0, _buttons.Count - 1);
        for (int k = 0; k < _buttons.Count; k++)
        {
            bool sel = k == Selected;
            _buttons[k].SetAccent(sel && ReferenceEquals(_on, Skin.AccentBrush)); // (its own text colour and outline)
            if (!sel || !_buttons[k].IsAccent) { _buttons[k].SetRest(sel ? _on : _off); _buttons[k].SetForeground(_text); }
            _buttons[k].BorderThickness = new Thickness(0);
            AutomationProperties.SetItemStatus(_buttons[k], k == Selected ? "Selected" : "");
        }
        if (raise) Changed?.Invoke(Selected);
    }
}

/// <summary>A month grid for picking a day: roomy cells, today in red, scroll or arrows for other months.</summary>
public sealed class MonthPicker : StackPanel
{
    DateTime _month;
    long _turned; // a trackpad sends many small steps for one swipe
    readonly DateTime _selected;
    readonly TextBlock _title = Ui.Text("", 18, Skin.Text, FontWeights.SemiBold);
    readonly UniformGrid _grid = new() { Columns = 7 };
    public event Action<DateTime>? Picked;

    public MonthPicker(DateTime selected)
    {
        _selected = selected;
        _month = new DateTime(selected.Year, selected.Month, 1);
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        var prev = new GlassButton(Glyph.ChevronLeft, null, circle: true);
        var next = new GlassButton(Glyph.ChevronRight, null, circle: true) { Margin = new Thickness(8, 0, 0, 0) };
        AutomationProperties.SetName(prev, "Previous month");
        AutomationProperties.SetName(next, "Next month");
        prev.Click += () => Go(-1);
        next.Click += () => Go(1);
        DockPanel.SetDock(next, Dock.Right);
        DockPanel.SetDock(prev, Dock.Right);
        head.Children.Add(next);
        head.Children.Add(prev);
        head.Children.Add(_title);
        Children.Add(head);
        var names = new UniformGrid { Columns = 7 };
        for (int i = 0; i < 7; i++)
        {
            var d = (DayOfWeek)(((int)TimeKit.FirstDay + i) % 7);
            var t = Ui.Text(CultureInfo.CurrentCulture.DateTimeFormat.GetShortestDayName(d), 12, Skin.SubText, FontWeights.SemiBold);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            names.Children.Add(t);
        }
        Children.Add(names);
        Children.Add(_grid);
        Build();
        PointerWheelChanged += (_, e) => { e.Handled = true; if (Math.Abs(e.Delta.Y) < 0.3 || Environment.TickCount64 - _turned < 250) return; _turned = Environment.TickCount64; Go(e.Delta.Y > 0 ? -1 : 1); };
    }

    void Go(int months) { _month = _month.AddMonths(months); Build(); }

    void Build()
    {
        _title.Text = _month.ToString("MMMM yyyy", CultureInfo.CurrentCulture);
        _grid.Children.Clear();
        var start = TimeKit.WeekStart(_month);
        for (int i = 0; i < 42; i++)
        {
            var d = start.AddDays(i);
            bool inMonth = d.Month == _month.Month;
            bool sel = d == _selected, today = d == DateTime.Today;
            var label = Ui.Text(d.Day.ToString(CultureInfo.CurrentCulture), 16, sel ? Brushes.White : today ? TimeKit.Red : Skin.Text, sel || today ? FontWeights.SemiBold : FontWeights.Normal);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            var circle = new Border { Width = 40, Height = 40, CornerRadius = new CornerRadius(20), Background = sel ? (today ? TimeKit.Red : Skin.AccentBrush) : Brushes.Transparent, Child = label };
            var b = TimeKit.Pressable(circle, () => Picked?.Invoke(d), d.ToString("D", CultureInfo.CurrentCulture));
            b.Opacity = inMonth ? 1 : 0.35;
            b.MinWidth = 44;
            b.Height = 46;
            b.CornerRadius = new CornerRadius(23);
            _grid.Children.Add(b);
        }
    }
}
