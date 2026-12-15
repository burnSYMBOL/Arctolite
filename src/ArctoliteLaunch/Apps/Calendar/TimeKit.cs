using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Arctolite.UI.Apps.Calendar;

/// <summary>
/// Small touch-first building blocks shared by Arctolite Calendar, Reminders and Clock: an iOS segmented control,
/// grouped form rows, colour swatches, and big date and time pickers shown as sheets.
/// </summary>
public static class TimeKit
{
    /// <summary>The iOS system colours offered for calendars, lists and events.</summary>
    public static readonly string[] Colors =
        { "#FF3B30", "#FF9500", "#FFCC00", "#34C759", "#00C7BE", "#30B0C7", "#32ADE6", "#007AFF", "#5856D6", "#AF52DE", "#FF2D55", "#A2845E", "#8E8E93" };

    public static SolidColorBrush Brush(string? hex, Color? fallback = null)
    {
        var b = new SolidColorBrush(Theme.Parse(hex, fallback ?? Color.FromRgb(0x00, 0x7A, 0xFF)));
        b.Freeze();
        return b;
    }

    public static SolidColorBrush Brush(string? hex, byte alpha)
    {
        var c = Theme.Parse(hex, Color.FromRgb(0x00, 0x7A, 0xFF));
        var b = new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B));
        b.Freeze();
        return b;
    }

    public static readonly SolidColorBrush Red = Frozen(Color.FromRgb(0xFF, 0x3B, 0x30));
    public static readonly SolidColorBrush Green = Frozen(Color.FromRgb(0x34, 0xC7, 0x59));
    public static readonly SolidColorBrush Orange = Frozen(Color.FromRgb(0xFF, 0x95, 0x00));

    static SolidColorBrush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    public static bool Use24h => !CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern.Contains('t');
    public static string Time(DateTime t, bool? h24 = null) => t.ToString(h24 ?? Use24h ? "HH:mm" : "h:mm tt", CultureInfo.CurrentCulture);
    public static string Time(TimeSpan t, bool? h24 = null) => Time(DateTime.Today + t, h24);

    /// <summary>Monday or Sunday, as the region prefers.</summary>
    public static DayOfWeek FirstDay => CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek;
    public static DateTime WeekStart(DateTime d) => d.Date.AddDays(-(((int)d.DayOfWeek - (int)FirstDay + 7) % 7));

    /// <summary>A transparent, pressable row (a GlassButton holding any content).</summary>
    public static GlassButton Pressable(UIElement content, Action act, string name, Brush? rest = null)
    {
        var b = new GlassButton(null) { Child = content, HorizontalAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(0), CornerRadius = new CornerRadius(12) };
        b.SetRest(rest ?? Brushes.Transparent);
        b.BorderThickness = new Thickness(0);
        AutomationProperties.SetName(b, name);
        b.Click += act;
        return b;
    }

    /// <summary>A form row inside a sheet: label at the left, value (or a control) at the right.</summary>
    public static FrameworkElement Row(string label, UIElement? right, Action? tap = null, string? glyph = null, Brush? glyphColor = null)
    {
        var g = new Grid { MinHeight = 52 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (glyph is not null)
        {
            var ic = new Border { Width = 30, Height = 30, CornerRadius = new CornerRadius(8), Background = glyphColor ?? Theme.AccentBrush, Margin = new Thickness(0, 0, 12, 0), Child = Ui.Icon(glyph, 15, Brushes.White) };
            left.Children.Add(ic);
        }
        left.Children.Add(Ui.Text(label, 16));
        g.Children.Add(left);
        if (right is not null)
        {
            if (right is FrameworkElement fe) { fe.HorizontalAlignment = HorizontalAlignment.Right; fe.VerticalAlignment = VerticalAlignment.Center; }
            Grid.SetColumn(right, 1);
            g.Children.Add(right);
        }
        if (tap is not null)
        {
            var chev = Ui.Icon(Glyph.ChevronRight, 12, Theme.SubText);
            chev.Margin = new Thickness(10, 0, 0, 0);
            Grid.SetColumn(chev, 2);
            g.Children.Add(chev);
            var b = Pressable(g, tap, label);
            b.Padding = new Thickness(14, 0, 12, 0);
            return b;
        }
        return new Border { Child = g, Padding = new Thickness(14, 0, 14, 0) };
    }

    /// <summary>Rows grouped on a rounded card with hairlines between them (iOS grouped list).</summary>
    public static Border Group(params UIElement[] rows)
    {
        var s = new StackPanel();
        for (int i = 0; i < rows.Length; i++)
        {
            if (i > 0) s.Children.Add(new Rectangle { Height = 1, Fill = Theme.GlassStroke, Margin = new Thickness(14, 0, 0, 0) });
            s.Children.Add(rows[i]);
        }
        return new Border { Child = s, CornerRadius = new CornerRadius(14), Background = Theme.GlassFill, BorderBrush = Theme.GlassStroke, BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 0, 14) };
    }

    public static TextBlock Caption(string text)
    {
        var t = Ui.Text(text.ToUpper(CultureInfo.CurrentCulture), 12, Theme.SubText, FontWeights.SemiBold);
        t.Margin = new Thickness(14, 4, 0, 6);
        return t;
    }

    /// <summary>A sheet body that scrolls when it's taller than the window.</summary>
    public static ScrollViewer Scroll(UIElement content, double maxHeight = 620) => new()
    {
        Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly, MaxHeight = maxHeight,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
    };

    /// <summary>A row of big round colour swatches; the chosen one gets a ring.</summary>
    public static WrapPanel Swatches(string current, Action<string> picked, bool allowNone = false)
    {
        var wrap = new WrapPanel();
        var all = new List<(Border ring, string hex)>();
        void Select(string hex)
        {
            foreach (var (ring, h) in all) ring.BorderBrush = string.Equals(h, hex, StringComparison.OrdinalIgnoreCase) ? Theme.Text : Brushes.Transparent;
        }
        IEnumerable<string> options = allowNone ? new[] { "" }.Concat(Colors) : Colors;
        foreach (var hex in options)
        {
            var dot = new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(17), Background = hex == "" ? Theme.Track : Brush(hex) };
            if (hex == "") dot.Child = Ui.Icon("", 12, Theme.SubText);
            var ring = new Border { Width = 46, Height = 46, CornerRadius = new CornerRadius(23), BorderThickness = new Thickness(3), Child = dot, Background = Brushes.Transparent };
            var b = Pressable(ring, () => { Select(hex); picked(hex); }, hex == "" ? "Calendar colour" : "Colour " + hex);
            b.Width = 52; b.Height = 52; b.MinWidth = 52; b.CornerRadius = new CornerRadius(26);
            b.Margin = new Thickness(0, 0, 4, 4);
            wrap.Children.Add(b);
            all.Add((ring, hex));
        }
        Select(current);
        return wrap;
    }

    /// <summary>A small coloured circle (calendar or list colour).</summary>
    public static Ellipse Dot(string hex, double size = 12) => new() { Width = size, Height = size, Fill = Brush(hex), VerticalAlignment = VerticalAlignment.Center };

    // ───────── date and time sheets ─────────

    /// <summary>A month calendar for picking a day (swipe or arrows for other months).</summary>
    public static Task<DateTime?> PickDate(SheetHost sheets, DateTime initial, string title = "Date")
    {
        return sheets.Show<DateTime?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header(title));
            var grid = new MonthPicker(initial.Date);
            grid.Picked += d => done(d);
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
            var big = Ui.Text("", 44, Theme.Text, FontWeights.SemiBold);
            big.HorizontalAlignment = HorizontalAlignment.Center;
            big.Margin = new Thickness(0, 0, 0, 10);
            Typography.SetNumeralAlignment(big, FontNumeralAlignment.Tabular);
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
            return Scroll(s, 700);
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
                var tick = Ui.Icon(Glyph.Check, 16, Theme.AccentInk);
                tick.Visibility = i == current ? Visibility.Visible : Visibility.Hidden;
                rows.Add(Row(options[i], tick, null) is Border plain ? Pressable(plain, () => done(idx), options[i]) : new Border());
            }
            s.Children.Add(Group(rows.ToArray()));
            var cancel = new GlassButton(null, "Cancel");
            cancel.Click += () => done(null);
            s.Children.Add(SheetHost.Buttons(cancel));
            return Scroll(s, 640);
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
            var freq = new Segmented(freqNames, f, Theme.GlassFill, Theme.AccentBrush, Theme.Text) { Margin = new Thickness(0, 0, 0, 14) };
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
            var summary = Ui.Text("", 14, Theme.SubText, wrap: true);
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
            return TimeKit.Scroll(s, 700);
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
    readonly Brush _on, _off;
    public int Selected { get; private set; }
    public event Action<int>? Changed;

    public Segmented(IReadOnlyList<string> options, int selected, Brush track, Brush on, Brush text)
    {
        _on = on; _off = Brushes.Transparent;
        Background = track;
        CornerRadius = new CornerRadius(14);
        Padding = new Thickness(3);
        var g = new UniformGrid { Rows = 1 };
        for (int i = 0; i < options.Count; i++)
        {
            int idx = i;
            var b = new GlassButton(null, options[i]) { Padding = new Thickness(14, 0, 14, 0), MinHeight = 40, CornerRadius = new CornerRadius(11), BorderThickness = new Thickness(0) };
            b.SetForeground(text);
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
            _buttons[k].SetRest(k == Selected ? _on : _off);
            _buttons[k].BorderThickness = new Thickness(0);
            AutomationProperties.SetItemStatus(_buttons[k], k == Selected ? "Selected" : "");
        }
        if (raise) Changed?.Invoke(Selected);
    }
}

/// <summary>A month grid for picking a day: big cells, today in red, swipe or arrows for other months.</summary>
public sealed class MonthPicker : StackPanel
{
    DateTime _month;
    readonly DateTime _selected;
    readonly TextBlock _title = Ui.Text("", 18, Theme.Text, FontWeights.SemiBold);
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
            var t = Ui.Text(CultureInfo.CurrentCulture.DateTimeFormat.GetShortestDayName(d), 12, Theme.SubText, FontWeights.SemiBold);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            names.Children.Add(t);
        }
        Children.Add(names);
        Children.Add(_grid);
        Build();
        PreviewMouseWheel += (_, e) => { e.Handled = true; Go(e.Delta > 0 ? -1 : 1); };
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
            var label = Ui.Text(d.Day.ToString(CultureInfo.CurrentCulture), 16, sel ? Brushes.White : today ? TimeKit.Red : Theme.Text, sel || today ? FontWeights.SemiBold : FontWeights.Normal);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            var circle = new Border { Width = 40, Height = 40, CornerRadius = new CornerRadius(20), Background = sel ? (today ? TimeKit.Red : Theme.AccentBrush) : Brushes.Transparent, Child = label };
            var b = TimeKit.Pressable(circle, () => Picked?.Invoke(d), d.ToString("D", CultureInfo.CurrentCulture));
            b.Opacity = inMonth ? 1 : 0.35;
            b.MinWidth = 44;
            b.Height = 46;
            b.CornerRadius = new CornerRadius(23);
            _grid.Children.Add(b);
        }
    }
}

/// <summary>Something that follows a sideways finger drag (a list row, a page of days).</summary>
public interface ISwipeTarget
{
    /// <summary>The finger has moved <paramref name="dx"/> pixels sideways since it went down.</summary>
    void Move(double dx);
    /// <summary>The finger lifted (velocity in pixels per millisecond).</summary>
    void End(double dx, double velocity);
}

/// <summary>
/// A touch scroll view that also understands sideways swipes (handed to an <see cref="ISwipeTarget"/> chosen
/// where the finger went down) and pinches, while vertical drags scroll as usual. The direction is decided after
/// the first few pixels, so a swipe never scrolls and a scroll never swipes.
/// </summary>
public class SwipeScroller : ScrollViewer
{
    enum Lock { None, Vertical, Horizontal, Pinch }
    Lock _lock;
    ISwipeTarget? _target;
    Point _origin;

    /// <summary>Picks what a sideways swipe starting at a point (in this scroll view) moves; null: nothing (it scrolls).</summary>
    public Func<Point, ISwipeTarget?>? SwipeTargetAt { get; set; }
    /// <summary>Pinch: scale factor change and the point between the fingers. Null: pinching does nothing.</summary>
    public Action<double, Point>? Pinch { get; set; }
    /// <summary>When the pinch ends.</summary>
    public Action? PinchEnded { get; set; }

    public SwipeScroller()
    {
        PanningMode = PanningMode.VerticalOnly;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        // No whole-window bounce at the ends (WPF's default boundary feedback).
        ManipulationBoundaryFeedback += (_, e) => e.Handled = true;
    }

    protected override void OnManipulationStarting(ManipulationStartingEventArgs e)
    {
        base.OnManipulationStarting(e);
        e.Mode |= ManipulationModes.TranslateX | ManipulationModes.TranslateY | (Pinch is not null ? ManipulationModes.Scale : 0);
        _lock = Lock.None;
        _target = null;
        _finished = false;
        _lastDx = 0;
        // A finger already captured by a control inside (a drag handle) isn't a scroll.
        if (e.Manipulators.OfType<TouchDevice>().Any(t => t.Captured is not null && t.Captured != this)) e.Cancel();
    }

    protected override void OnManipulationStarted(ManipulationStartedEventArgs e)
    {
        _origin = e.ManipulationOrigin;
        base.OnManipulationStarted(e);
    }

    protected override void OnManipulationDelta(ManipulationDeltaEventArgs e)
    {
        double s = (e.DeltaManipulation.Scale.X + e.DeltaManipulation.Scale.Y) / 2;
        if (Pinch is not null && double.IsFinite(s) && Math.Abs(s - 1) > 0.002 && _lock is Lock.None or Lock.Pinch or Lock.Vertical && e.Manipulators.Count() >= 2)
        {
            _lock = Lock.Pinch;
            Pinch(s, e.ManipulationOrigin);
            e.Handled = true;
            return;
        }
        if (_lock == Lock.Pinch) { e.Handled = true; if (e.IsInertial) e.Complete(); return; }
        var total = e.CumulativeManipulation.Translation;
        if (_lock == Lock.None && total.Length > 10)
        {
            if (Math.Abs(total.X) > Math.Abs(total.Y) * 1.3 && SwipeTargetAt?.Invoke(_origin) is { } t) { _lock = Lock.Horizontal; _target = t; }
            else _lock = Lock.Vertical;
        }
        if (_lock == Lock.Horizontal || _finished)
        {
            e.Handled = true;
            if (e.IsInertial || _finished) { e.Complete(); return; }
            _lastDx = total.X;
            _target?.Move(total.X);
            return;
        }
        if (_lock == Lock.None) { e.Handled = true; return; }
        base.OnManipulationDelta(e);
    }

    double _lastDx;

    /// <summary>
    /// Ends a swipe or pinch when the fingers lift. ScrollViewer itself would cancel the manipulation here (it never
    /// panned), which skips ManipulationCompleted and turns the swipe into a click under the finger.
    /// </summary>
    protected override void OnManipulationInertiaStarting(ManipulationInertiaStartingEventArgs e)
    {
        if (_lock is Lock.Horizontal or Lock.Pinch)
        {
            Finish(_lastDx, e.InitialVelocities.LinearVelocity.X);
            e.Handled = true;
            e.TranslationBehavior.DesiredDeceleration = 1; // ends almost at once; nothing else listens
            return;
        }
        base.OnManipulationInertiaStarting(e);
    }

    protected override void OnManipulationCompleted(ManipulationCompletedEventArgs e)
    {
        if (_lock is Lock.Horizontal or Lock.Pinch || _finished)
        {
            if (!_finished) Finish(e.TotalManipulation.Translation.X, e.FinalVelocities.LinearVelocity.X);
            _finished = false;
            _lock = Lock.None;
            e.Handled = true;
            return;
        }
        _lock = Lock.None;
        base.OnManipulationCompleted(e);
    }

    bool _finished;

    void Finish(double dx, double velocity)
    {
        if (_finished) return;
        _finished = true;
        var target = _target;
        var was = _lock;
        _target = null;
        if (was == Lock.Horizontal && target is not null) target.End(dx, velocity);
        if (was == Lock.Pinch) PinchEnded?.Invoke();
    }
}
