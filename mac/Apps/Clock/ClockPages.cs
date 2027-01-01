using System.Globalization;
using Arctolite.Core.Apps.Clock;
using Arctolite.Services;
using Arctolite.UI.Apps.Calendar;

namespace Arctolite.UI.Apps.Clock;

public sealed partial class ClockWindow
{
    // ───────── World Clock ─────────

    void BuildWorld()
    {
        AddAction(_editing ? Glyph.Check : Glyph.Edit, _editing ? "Done" : "Edit", () => { _editing = !_editing; ShowTab(0); });
        AddAction(Glyph.Add, "Add a city", () => _ = AddCity());
        var cities = D.Cities.Select(Cities.Find).Where(c => c is not null).Select(c => c!).ToList();
        if (cities.Count == 0)
        {
            _page.Children.Add(EmptyState("", "No world clocks", "Add cities to see their time next to yours.", "Add a city", () => _ = AddCity()));
            return;
        }
        var list = new StackPanel();
        var updaters = new List<Action<DateTime>>();
        for (int i = 0; i < cities.Count; i++)
        {
            var city = cities[i];
            int index = i;
            var tz = city.TimeZone() ?? TimeZoneInfo.Local;
            var g = new Grid { MinHeight = 96 };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            if (_editing)
            {
                var del = new GlassButton(Glyph.Minus, null, circle: true) { Width = 40, Height = 40, MinWidth = 40, MinHeight = 40, Margin = new Thickness(0, 0, 14, 0), BorderThickness = new Thickness(0) };
                del.SetRest(TimeKit.Red);
                del.SetForeground(Brushes.White);
                AutomationProperties.SetName(del, "Remove " + city.Name);
                del.Click += () => { int at = D.Cities.IndexOf(city.Id); D.Cities.Remove(city.Id); ClockApp.Save(); Toast(city.Name + " removed", "Undo", () => { if (!D.Cities.Contains(city.Id)) D.Cities.Insert(Math.Clamp(at, 0, D.Cities.Count), city.Id); ClockApp.Save(); }); };
                g.Children.Add(del);
            }
            var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var offset = Text("", 14, sub: true);
            var name = Text(city.Name, 26, weight: FontWeights.SemiBold);
            name.FontFamily = Skin.DisplayFont;
            names.Children.Add(offset);
            names.Children.Add(name);
            Grid.SetColumn(names, 1);
            g.Children.Add(names);
            var sun = Ui.Icon("", 18, P.AccentInk);
            sun.Margin = new Thickness(0, 0, 14, 0);
            FrameworkElement face;
            TextBlock? digits = null;
            AnalogClock? analog = null;
            if (D.Analog)
            {
                analog = new AnalogClock { Width = 84, Height = 84, Accent = Skin.AccentIsDark ? TimeKit.Orange : Skin.AccentBrush };
                face = analog;
            }
            else
            {
                digits = Big("", 50);
                face = digits;
            }
            var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            right.Children.Add(sun);
            right.Children.Add(face);
            Grid.SetColumn(right, 2);
            g.Children.Add(right);
            if (_editing)
            {
                var moves = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                var up = IconButton("", "Move up", () => Move(index, -1), 44);
                var down = IconButton("", "Move down", () => Move(index, 1), 44);
                up.IsEnabled = index > 0;
                down.IsEnabled = index < cities.Count - 1;
                moves.Children.Add(up);
                moves.Children.Add(down);
                Grid.SetColumn(moves, 3);
                g.Children.Add(moves);
            }
            list.Children.Add(g);
            list.Children.Add(new Rectangle { Height = 1, Fill = P.Line });
            updaters.Add(now =>
            {
                var utc = _at ?? DateTime.UtcNow;
                var local = TimeZoneInfo.ConvertTimeFromUtc(utc, tz);
                offset.Text = ClockText.Offset(tz, utc) + (_at is null ? "" : local.Hour is >= 22 or < 7 ? " · asleep" : local.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && local.Hour is >= 9 and < 17 ? " · at work" : " · awake");
                bool day = ClockText.IsDay(local);
                sun.Text = day ? "" : "";
                sun.Foreground = day ? P.AccentInk : P.SubText;
                AutomationProperties.SetName(g, $"{city.Name}: {TimeKit.Time(local, ClockApp.Use24h)}, {offset.Text}");
                if (digits is not null) digits.Text = local.ToString(ClockApp.Use24h ? "HH:mm" : "h:mm", CultureInfo.CurrentCulture) + (ClockApp.Use24h ? "" : local.ToString(" tt", CultureInfo.CurrentCulture).ToLowerInvariant());
                if (analog is not null) { analog.Night = !day; analog.Time = local; }
            });
        }
        var both = new Grid(); both.RowDefinitions.Add(new RowDefinition()); both.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        both.Children.Add(ListScroll(list));
        var compare = CompareBar(cities, () => { foreach (var u in updaters) u(DateTime.Now); });
        Grid.SetRow(compare, 1);
        both.Children.Add(compare);
        _page.Children.Add(both);
        _tickPage = now => { if (_at is null) _showAt?.Invoke(); foreach (var u in updaters) u(now); };
        _pace = D.Analog ? Pace.Second : Pace.Minute;
    }

    void Move(int index, int delta)
    {
        int to = index + delta;
        if (to < 0 || to >= D.Cities.Count) return;
        (D.Cities[index], D.Cities[to]) = (D.Cities[to], D.Cities[index]);
        ClockApp.Save();
    }

    async Task AddCity()
    {
        var picked = await Sheets.Show<City?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("Choose a city"));
            var box = new GlassTextBox("Search", "", 17);
            s.Children.Add(box);
            var results = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
            var scroll = TimeKit.Scroll(results, 440);
            scroll.Height = 440;
            s.Children.Add(scroll);
            void Fill()
            {
                results.Children.Clear();
                var utc = DateTime.UtcNow;
                foreach (var c in Cities.Search(box.Text, 80))
                {
                    if (D.Cities.Contains(c.Id)) continue;
                    var tz = c.TimeZone();
                    var row = new DockPanel { Margin = new Thickness(12, 0, 12, 0), MinHeight = 50 };
                    var time = Ui.Text(tz is null ? "" : TimeKit.Time(TimeZoneInfo.ConvertTimeFromUtc(utc, tz), ClockApp.Use24h), 15, Skin.SubText);
                    DockPanel.SetDock(time, Dock.Right);
                    row.Children.Add(time);
                    var label = new TextBlock { VerticalAlignment = VerticalAlignment.Center, FontFamily = Skin.UiFont, FontSize = Skin.Fs(16), Foreground = Skin.Text, TextTrimming = TextTrimming.CharacterEllipsis };
                    label.Inlines!.Add(new Run(c.Name));
                    label.Inlines!.Add(new Run(", " + c.Country) { Foreground = Skin.SubText });
                    row.Children.Add(label);
                    var b = TimeKit.Pressable(row, () => done(c), c.Id);
                    results.Children.Add(b);
                }
                if (results.Children.Count == 0) results.Children.Add(Ui.Text("No cities found", 15, Skin.SubText));
            }
            box.Box.TextChanged += (_, _) => Fill();
            box.Box.KeyDown += (_, e) => { if (e.Key == Key.Enter && results.Children.OfType<GlassButton>().FirstOrDefault() is { } first) first.Raise(); };
            box.Loaded += (_, _) => box.Box.Focus();
            Fill();
            var cancel = new GlassButton(null, "Cancel");
            cancel.Click += () => done(null);
            s.Children.Add(SheetHost.Buttons(cancel));
            return s;
        }, 560);
        if (picked is null) return;
        D.Cities.Add(picked.Id);
        ClockApp.Save();
    }

    // ───────── Alarms ─────────

    void BuildAlarms()
    {
        AddAction(_editing ? Glyph.Check : Glyph.Edit, _editing ? "Done" : "Edit", () => { _editing = !_editing; ShowTab(1); });
        AddAction(Glyph.Add, "Add an alarm", () => _ = EditAlarm(null));
        if (D.Alarms.Count == 0 && !D.Sleep.On)
        {
            var none = (StackPanel)EmptyState("", "No alarms", "Alarms ring with Clock closed too: macOS then shows a notification with up to 30 seconds of sound.", "Add an alarm", () => _ = EditAlarm(null));
            var sleep = new GlassButton("sf:bed.double", "Sleep schedule…") { Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Center };
            sleep.Click += () => _ = EditSleep();
            none.Children.Add(sleep);
            _page.Children.Add(none);
            return;
        }
        var list = new StackPanel();
        if (LeaveNote() is { } note) list.Children.Add(note);
        var now = DateTime.Now;
        var next = ClockApp.Alarms.Where(a => a.Enabled).Select(a => (a, t: a.Next(now))).Where(x => x.t is not null).OrderBy(x => x.t).FirstOrDefault();
        if (next.a is not null)
        {
            var hint = Text("", 15, sub: true);
            _tickPage = at =>
            {
                var until = next.t!.Value - at;
                hint.Text = $"Next alarm in {(until.TotalHours >= 1 ? $"{(int)until.TotalHours} h {until.Minutes} min" : $"{Math.Max(1, (int)Math.Ceiling(until.TotalMinutes))} min")}";
            };
            _pace = Pace.Minute;
            hint.Margin = new Thickness(0, 0, 0, 8);
            list.Children.Add(hint);
        }
        list.Children.Add(SleepCard());
        foreach (var a in D.Alarms.OrderBy(a => a.Hour * 60 + a.Minute))
        {
            var g = new Grid { MinHeight = 104 };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            if (_editing)
            {
                var del = new GlassButton(Glyph.Minus, null, circle: true) { Width = 40, Height = 40, MinWidth = 40, MinHeight = 40, Margin = new Thickness(0, 0, 14, 0), BorderThickness = new Thickness(0) };
                del.SetRest(TimeKit.Red);
                del.SetForeground(Brushes.White);
                AutomationProperties.SetName(del, "Delete alarm");
                del.Click += () => DeleteAlarm(a);
                g.Children.Add(del);
            }
            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var time = new DateTime(2000, 1, 1, a.Hour, a.Minute, 0);
            var big = Big(time.ToString(ClockApp.Use24h ? "HH:mm" : "h:mm", CultureInfo.CurrentCulture), 56, a.Enabled ? P.Text : P.SubText);
            if (!ClockApp.Use24h)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                row.Children.Add(big);
                var ampm = Text(time.ToString(" tt", CultureInfo.CurrentCulture), 22, sub: !a.Enabled);
                ampm.VerticalAlignment = VerticalAlignment.Bottom;
                ampm.Margin = new Thickness(2, 0, 0, 12);
                row.Children.Add(ampm);
                texts.Children.Add(row);
            }
            else texts.Children.Add(big);
            string detail = a.Label + (a.Days != 0 ? ", " + Alarm.DaysText(a.Days) : "");
            if (a is { Enabled: true, Skip: { } skip }) detail += " · not on " + skip.ToString("ddd d MMM", CultureInfo.CurrentCulture);
            if (D.Snoozes.TryGetValue(a.Id, out var snoozed)) detail += " · snoozed until " + TimeKit.Time(snoozed, ClockApp.Use24h);
            texts.Children.Add(Text(detail, 15, sub: true));
            var tap = TimeKit.Pressable(texts, () => _ = EditAlarm(a), $"Alarm {TimeKit.Time(time, ClockApp.Use24h)} {a.Label}");
            tap.HorizontalContentAlignmentLeft = true;
            tap.OnRightClick(() => ShowMenu(AlarmMenu(a), tap, a.Label));
            Grid.SetColumn(tap, 1);
            g.Children.Add(tap);
            var sw = new ToggleSwitch(a.Enabled) { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            AutomationProperties.SetName(sw, "Alarm on");
            sw.Toggled += on =>
            {
                a.Enabled = on;
                a.OnceFor = null;
                a.Skip = null;
                if (on && a.Days == 0) a.OnceFor = a.Next(DateTime.Now);
                if (!on) D.Snoozes.Remove(a.Id);
                ClockApp.Save();
                ClockApp.Reschedule();
                if (on) Notices.AskOnce();
                if (on && a.Next(DateTime.Now) is { } t) Toast(UntilText(t));
            };
            Grid.SetColumn(sw, 2);
            g.Children.Add(sw);
            list.Children.Add(g);
            list.Children.Add(new Rectangle { Height = 1, Fill = P.Line });
        }
        _page.Children.Add(ListScroll(list));
    }

    static string UntilText(DateTime t)
    {
        var d = t - DateTime.Now;
        return d.TotalHours >= 1 ? $"Alarm set for {(int)d.TotalHours} hours and {d.Minutes} minutes from now" + Stays : $"Alarm set for {Math.Max(1, (int)Math.Ceiling(d.TotalMinutes))} minutes from now" + Stays;
    }

    void DeleteAlarm(Alarm a)
    {
        int at = D.Alarms.IndexOf(a);
        D.Alarms.Remove(a);
        D.Snoozes.Remove(a.Id);
        ClockApp.Save();
        ClockApp.Reschedule();
        Toast("Alarm deleted", "Undo", () => { D.Alarms.Insert(Math.Clamp(at, 0, D.Alarms.Count), a); ClockApp.Save(); ClockApp.Reschedule(); });
    }

    async Task EditAlarm(Alarm? existing)
    {
        var a = existing is null ? new Alarm { Hour = DateTime.Now.AddHours(1).Hour, Minute = 0 } : new Alarm
        {
            Id = existing.Id, Hour = existing.Hour, Minute = existing.Minute, Days = existing.Days, Label = existing.Label,
            Sound = existing.Sound, Snooze = existing.Snooze, SnoozeMinutes = existing.SnoozeMinutes, Enabled = true, Skip = existing.Skip,
        };
        var result = await Sheets.Show<string?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header(existing is null ? "Add Alarm" : "Edit Alarm"));
            var timeButton = new GlassButton(null, "") { Height = 96, HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 0, 0, 14) };
            void ShowTime()
            {
                timeButton.Text = TimeKit.Time(new TimeSpan(a.Hour, a.Minute, 0), ClockApp.Use24h);
                if (timeButton.Child is StackPanel sp) foreach (var t in sp.Children.OfType<TextBlock>()) { t.FontSize = 52; t.FontWeight = FontWeights.Light; }
            }
            ShowTime();
            timeButton.Click += async () =>
            {
                if (await TimeKit.PickTime(Sheets, new TimeSpan(a.Hour, a.Minute, 0), "Alarm time", ClockApp.Use24h) is { } t) { a.Hour = t.Hours; a.Minute = t.Minutes; ShowTime(); }
            };
            s.Children.Add(timeButton);

            s.Children.Add(TimeKit.Caption("Repeat"));
            var days = new UniformGrid { Rows = 1, Margin = new Thickness(0, 0, 0, 14) };
            for (int i = 0; i < 7; i++)
            {
                var dow = (DayOfWeek)(((int)TimeKit.FirstDay + i) % 7);
                var b = new GlassButton(null, CultureInfo.CurrentCulture.DateTimeFormat.GetShortestDayName(dow)) { Margin = new Thickness(2), Padding = new Thickness(0), CornerRadius = new CornerRadius(22) };
                b.SetAccent(a.RepeatsOn(dow));
                AutomationProperties.SetName(b, "Repeat on " + CultureInfo.CurrentCulture.DateTimeFormat.GetDayName(dow));
                b.Click += () => { a.Days ^= 1 << (int)dow; b.SetAccent(a.RepeatsOn(dow)); };
                days.Children.Add(b);
            }
            s.Children.Add(days);

            var label = new GlassTextBox("Label", a.Label, 16) { Width = 260 };
            var soundName = Ui.Text(ClockApp.SoundFor(a.Sound).Name, 15, Skin.SubText);
            var snoozeSwitch = new ToggleSwitch(a.Snooze);
            snoozeSwitch.Toggled += on => a.Snooze = on;
            var snoozeChips = new ChoiceChips(new[] { "5 min", "9 min", "10 min", "15 min" }, Array.IndexOf(new[] { 5, 9, 10, 15 }, a.SnoozeMinutes) is var si && si >= 0 ? si : 1);
            snoozeChips.SelectionChanged += i => a.SnoozeMinutes = new[] { 5, 9, 10, 15 }[i];
            s.Children.Add(TimeKit.Group(
                TimeKit.Row("Label", label),
                TimeKit.Row("Sound", soundName, async () =>
                {
                    if (await PickSound(a.Sound) is { } key) { a.Sound = key; soundName.Text = ClockApp.SoundFor(key).Name; }
                }),
                TimeKit.Row("Snooze", snoozeSwitch),
                TimeKit.Row("Snooze for", snoozeChips)));
            if (existing is { Enabled: true } && a.Days != 0) s.Children.Add(SkipRow(a));

            var buttons = new List<GlassButton>();
            if (existing is not null)
            {
                var del = new GlassButton(Glyph.Delete, "Delete", danger: true);
                del.Click += () => done("delete");
                buttons.Add(del);
            }
            var cancel = new GlassButton(null, "Cancel");
            cancel.Click += () => done(null);
            var save = new GlassButton(null, "Save", accent: true);
            save.Click += () => { a.Label = label.Text.Trim().Length > 0 ? label.Text.Trim() : "Alarm"; done("save"); };
            buttons.Add(cancel);
            buttons.Add(save);
            s.Children.Add(SheetHost.Buttons(buttons.ToArray()));
            return TimeKit.Sheet(s, 720);
        }, 600);
        Ringer.Stop();
        if (result == "delete" && existing is not null) { DeleteAlarm(existing); return; }
        if (result != "save") return;
        a.OnceFor = null;
        if (existing is not null && (existing.Hour != a.Hour || existing.Minute != a.Minute || existing.Days != a.Days)) a.Skip = null;
        if (a.Days == 0) a.OnceFor = a.Next(DateTime.Now);
        D.Snoozes.Remove(a.Id);
        int at = existing is null ? -1 : D.Alarms.IndexOf(existing);
        if (at < 0) D.Alarms.Add(a); else D.Alarms[at] = a;
        ClockApp.Save();
        ClockApp.Reschedule();
        Notices.AskOnce();
        if (a.Next(DateTime.Now) is { } next) Toast(UntilText(next));
    }

    /// <summary>Arctolite's alarm and ring sounds (each plays a short preview), or a sound file of your own.</summary>
    async Task<string?> PickSound(string current)
    {
        return await Sheets.Show<string?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("Sound", "Your own file plays while Clock is open; with Clock closed it's Alarm 1."));
            var rows = new List<UIElement>();
            string chosen = current;
            var ticks = new List<(TextBlock tick, string key)>();
            void Mark() { foreach (var (t, k) in ticks) t.Visibility = k == chosen ? Visibility.Visible : Visibility.Hidden; }
            foreach (var snd in ClockApp.Sounds)
            {
                var tick = Ui.Icon(Glyph.Check, 16, P.AccentInk);
                ticks.Add((tick, snd.Key));
                var row = TimeKit.Row(snd.Name, tick);
                rows.Add(TimeKit.Pressable(row, () => { chosen = snd.Key; Mark(); Ringer.Preview(snd.Key); }, snd.Name));
            }
            var name = Ui.Text(File.Exists(current) ? Path.GetFileName(current) : "", 14, Skin.SubText);
            var file = TimeKit.Row("Choose a file…", name, async () =>
            {
                if ((await Pick.Files(this, "Alarm sound", "Sounds", false, "wav", "mp3", "m4a", "aac", "flac", "aiff", "aif", "caf")).FirstOrDefault() is not { } f) return;
                chosen = f;
                name.Text = Path.GetFileName(f);
                Mark();
                Ringer.Preview(f);
            }, "", Skin.AccentBrush);
            rows.Insert(0, file);
            Mark();
            s.Children.Add(TimeKit.Group(rows.ToArray()));
            var cancel = new GlassButton(null, "Cancel");
            cancel.Click += () => { Ringer.Stop(); done(null); };
            var ok = new GlassButton(null, "Done", accent: true);
            ok.Click += () => { Ringer.Stop(); done(chosen); };
            s.Children.Add(SheetHost.Buttons(cancel, ok));
            return TimeKit.Sheet(s, 680);
        }, 500);
    }

    // ───────── Stopwatch ─────────

    void BuildStopwatch()
    {
        var sw = D.Stopwatch;
        var g = new Grid { Margin = new Thickness(20, 0, 20, 10) };
        g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1.1, GridUnitType.Star) });
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = 90 });
        var digits = Big("00:00.00", 120, P.Text, FontWeight.ExtraLight);
        digits.TextTrimming = TextTrimming.None;
        var box = new Viewbox { Child = digits, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Margin = new Thickness(10), MaxHeight = 220 };
        AutomationProperties.SetLiveSetting(digits, AutomationLiveSetting.Off);
        g.Children.Add(box);

        var buttons = new Grid { Margin = new Thickness(0, 0, 0, 16) };
        buttons.ColumnDefinitions.Add(new ColumnDefinition());
        buttons.ColumnDefinitions.Add(new ColumnDefinition());
        var gray = new SolidColorBrush(P.IsLight ? Color.FromRgb(0xE3, 0xE3, 0xE8) : Color.FromRgb(0x33, 0x33, 0x36));
        var left = RoundButton(sw.Running ? "Lap" : sw.Elapsed(DateTime.UtcNow) > 0 ? "Reset" : "Lap", gray, P.Text, LapOrReset);
        left.IsEnabled = sw.Running || sw.Elapsed(DateTime.UtcNow) > 0;
        left.HorizontalAlignment = HorizontalAlignment.Left;
        var right = RoundButton(sw.Running ? "Stop" : "Start",
            new SolidColorBrush(sw.Running ? Color.FromArgb(0x55, 0xFF, 0x3B, 0x30) : Color.FromArgb(0x55, 0x34, 0xC7, 0x59)),
            sw.Running ? TimeKit.Red : TimeKit.Green, StartStop);
        right.HorizontalAlignment = HorizontalAlignment.Right;
        Grid.SetColumn(right, 1);
        buttons.Children.Add(left);
        buttons.Children.Add(right);
        Grid.SetRow(buttons, 1);
        g.Children.Add(buttons);

        var laps = new StackPanel();
        var lengths = sw.LapLengths();
        var (best, worst) = StopwatchState.BestWorst(lengths);
        TextBlock? currentLap = null;
        if (sw.Running || sw.LapMarks.Count > 0 || sw.Elapsed(DateTime.UtcNow) > 0)
        {
            currentLap = LapRow(laps, lengths.Count + 1, 0, P.Text);
        }
        for (int i = lengths.Count - 1; i >= 0; i--)
            LapRow(laps, i + 1, lengths[i], i == best ? TimeKit.Green : i == worst ? TimeKit.Red : P.Text);
        var scroll = ListScroll(laps);
        scroll.Padding = new Thickness(0);
        Grid.SetRow(scroll, 2);
        g.Children.Add(scroll);
        _page.Children.Add(g);
        if (sw.Elapsed(DateTime.UtcNow) > 0) { GlassButton out_ = null!; out_ = AddAction("sf:square.and.arrow.up", "Share or save the times", () => LapsMenu(out_)); }

        double lastMark = sw.LapMarks.Count > 0 ? sw.LapMarks[^1] : 0;
        _tickPage = _ =>
        {
            double e = sw.Elapsed(DateTime.UtcNow);
            digits.Text = StopwatchState.Format(e);
            if (currentLap is not null) currentLap.Text = StopwatchState.Format(e - lastMark);
        };
        if (sw.Running) _pace = Pace.Frame;
    }

    TextBlock LapRow(StackPanel into, int n, double seconds, Brush fg)
    {
        var row = new DockPanel { MinHeight = 48 };
        var time = Big(StopwatchState.Format(seconds), 18, fg, FontWeights.Normal);
        DockPanel.SetDock(time, Dock.Right);
        row.Children.Add(time);
        row.Children.Add(Ui.Text("Lap " + n, 17, fg));
        into.Children.Add(row);
        into.Children.Add(new Rectangle { Height = 1, Fill = P.Line });
        return time;
    }

    void StartStop()
    {
        var sw = D.Stopwatch;
        if (sw.Running) sw.Stop(DateTime.UtcNow); else sw.Start(DateTime.UtcNow);
        ClockApp.Save();
    }

    void LapOrReset()
    {
        var sw = D.Stopwatch;
        if (sw.Running) sw.Lap(DateTime.UtcNow); else sw.Reset();
        ClockApp.Save();
    }

    // ───────── Timers ─────────

    static readonly int[] Presets = { 60, 180, 300, 600, 900, 1200, 1800, 2700, 3600, 7200 };
    string _newLabel = "";
    string _newSound = "Alarm02";

    static string Length(double seconds) => ClockApp.Length(seconds);

    void BuildTimers()
    {
        AddAction(Glyph.Add, "New timer", () => _ = CustomTimer());
        var s = new StackPanel();
        if (LeaveNote() is { } note) s.Children.Add(note);
        var active = D.Timers.Where(t => t.Running || t.Paused).ToList();
        var updaters = new List<Action<DateTime>>();
        if (D.Intervals!.FirstOrDefault(p => p.Active) is { } plan) s.Children.Add(IntervalCard(plan, updaters));
        if (active.Count > 0)
        {
            var wrap = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
            foreach (var t in active)
            {
                var card = new Grid { Width = 250, Margin = new Thickness(0, 0, 14, 14) };
                var ring = new RingProgress { Width = 210, Height = 210, Stroke = P.AccentInk, Track = P.Line, Thickness = 10 };
                var inner = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                var left = Big("", 44);
                left.HorizontalAlignment = HorizontalAlignment.Center;
                inner.Children.Add(left);
                var name = Text(t.Label.Length > 0 ? t.Label : Length(t.DurationSeconds), 14, sub: true);
                name.HorizontalAlignment = HorizontalAlignment.Center;
                name.MaxWidth = 160;
                inner.Children.Add(name);
                var ends = Text("", 13, sub: true);
                ends.HorizontalAlignment = HorizontalAlignment.Center;
                inner.Children.Add(ends);
                var face = new Grid { Width = 210, Height = 210 };
                face.Children.Add(ring);
                face.Children.Add(inner);
                var col = new StackPanel();
                col.Children.Add(face);
                var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0) };
                var cancel = IconButton(Glyph.Close, "Cancel timer", () =>
                {
                    D.Timers.Remove(t);
                    double was = t.Remaining(DateTime.UtcNow);
                    bool ran = t.Running;
                    ClockApp.Save();
                    ClockApp.Reschedule();
                    Toast("Timer cancelled", "Undo", () => { if (D.Timers.Contains(t)) return; if (ran && t.EndsUtc < DateTime.UtcNow) { t.EndsUtc = null; t.PausedRemaining = was; } D.Timers.Add(t); ClockApp.Save(); ClockApp.Reschedule(); });
                }, 54);
                var pause = IconButton(t.Running ? "" : "", t.Running ? "Pause" : "Resume", () =>
                {
                    if (t.Running) t.Pause(DateTime.UtcNow); else t.Start(DateTime.UtcNow);
                    ClockApp.Save();
                    ClockApp.Reschedule();
                }, 54);
                pause.SetRest(Skin.AccentSoft);
                pause.SetForeground(P.AccentText);
                GlassButton more = null!;
                more = IconButton(Glyph.More, "Timer options", () => TimerMenu(t, more), 54);
                row.Children.Add(cancel);
                row.Children.Add(pause);
                row.Children.Add(more);
                col.Children.Add(row);
                card.Children.Add(col);
                wrap.Children.Add(card);
                updaters.Add(_ =>
                {
                    var utc = DateTime.UtcNow;
                    double rem = t.Remaining(utc);
                    left.Text = ClockText.Countdown(rem);
                    ring.Value = t.DurationSeconds > 0 ? rem / t.DurationSeconds : 0;
                    ends.Text = t.Running ? "Ends " + TimeKit.Time(DateTime.Now.AddSeconds(rem), ClockApp.Use24h) : "Paused";
                    AutomationProperties.SetName(card, $"{name.Text}: {left.Text} left");
                });
            }
            s.Children.Add(wrap);
        }

        s.Children.Add(Caption("Start a timer"));
        s.Children.Add(TypeBar());
        var presets = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
        foreach (var p in D.Presets)
        {
            var b = new GlassButton("sf:star", p.Name.Length > 0 ? $"{p.Name}  ·  {Length(p.Seconds)}" : Length(p.Seconds)) { Margin = new Thickness(0, 0, 10, 10) };
            b.SetRest(P.Card);
            b.SetForeground(P.Text);
            AutomationProperties.SetName(b, "Start " + (p.Name.Length > 0 ? p.Name : Length(p.Seconds)));
            b.Click += () => StartTimer(p.Seconds, p.Name, p.Sound, false);
            b.OnRightClick(() => ShowMenu(PresetMenu(p), b, p.Name));
            presets.Children.Add(b);
        }
        foreach (var sec in D.Recent.Concat(Presets.Select(p => (double)p)).Distinct().Take(14))
        {
            var b = new GlassButton(null, Length(sec)) { Margin = new Thickness(0, 0, 10, 10), MinWidth = 96 };
            b.SetRest(P.Card);
            b.SetForeground(P.Text);
            b.Click += () => StartTimer(sec, _newLabel, _newSound);
            presets.Children.Add(b);
        }
        var custom = new GlassButton(Glyph.Add, "Custom…") { Margin = new Thickness(0, 0, 10, 10) };
        custom.SetRest(P.Card);
        custom.SetForeground(P.AccentText);
        custom.Click += () => _ = CustomTimer();
        presets.Children.Add(custom);
        if (D.Presets.Count > 0)
        {
            GlassButton edit = null!;
            edit = new GlassButton(Glyph.Edit, "Edit presets…") { Margin = new Thickness(0, 0, 10, 10) };
            edit.SetRest(P.Card);
            edit.SetForeground(P.AccentText);
            edit.Click += () => ShowMenu(D.Presets.Select(p => new MenuItemSpec("sf:star", (p.Name.Length > 0 ? p.Name + " · " : "") + Length(p.Seconds), () => ShowMenu(PresetMenu(p), edit, p.Name))).ToList(), edit, "Presets");
            presets.Children.Add(edit);
        }
        s.Children.Add(presets);

        var opts = new WrapPanel();
        var labelBox = new GlassTextBox("Label (optional)", _newLabel, 15) { Width = 260, Margin = new Thickness(0, 0, 10, 10) };
        labelBox.Box.TextChanged += (_, _) => _newLabel = labelBox.Text.Trim();
        opts.Children.Add(labelBox);
        var sound = new GlassButton("", "When done: " + ClockApp.SoundFor(_newSound).Name) { Margin = new Thickness(0, 0, 10, 10) };
        sound.SetRest(P.Card);
        sound.SetForeground(P.Text);
        sound.Click += async () => { if (await PickSound(_newSound) is { } k) { _newSound = k; sound.Text = "When done: " + ClockApp.SoundFor(k).Name; } };
        opts.Children.Add(sound);
        // "Test sound": plays the chosen sound for a few seconds exactly as a finished timer would (Stop ends it early).
        var test = new GlassButton(Glyph.Play, "Test sound") { Margin = new Thickness(0, 0, 10, 10) };
        test.SetRest(P.Card);
        test.SetForeground(P.Text);
        test.Click += () =>
        {
            if (Ringer.Playing) { Ringer.Stop(); test.Text = "Test sound"; return; }
            Ringer.Preview(_newSound, 5);
            test.Text = "Stop";
            DispatcherTimer.RunOnce(() => { if (!Ringer.Playing) test.Text = "Test sound"; }, TimeSpan.FromSeconds(5.2));
        };
        opts.Children.Add(test);
        s.Children.Add(opts);
        BuildIntervals(s);
        var hint = Text("Timers keep running with the window closed: Clock then waits in the menu bar and rings until you stop it. With Clock quit, macOS shows a notification with up to 30 seconds of sound.", 13, sub: true, wrap: true);
        hint.Margin = new Thickness(0, 14, 0, 0);
        s.Children.Add(hint);
        _page.Children.Add(ListScroll(s));
        _tickPage = now => { foreach (var u in updaters) u(now); };
        _pace = active.Any(t => t.Running) || D.Intervals!.Any(p => p.Running) ? Pace.Second : active.Count > 0 ? Pace.Minute : Pace.Never;
    }

    TextBlock Caption(string text)
    {
        var t = Text(text, 20, weight: FontWeights.SemiBold);
        t.Margin = new Thickness(0, 6, 0, 10);
        return t;
    }

    void StartTimer(double seconds, string label, string sound, bool recent = true)
    {
        if (seconds < 1) return;
        var t = new CountdownTimer { DurationSeconds = seconds, Label = label, Sound = sound };
        t.Start(DateTime.UtcNow);
        D.Timers.Add(t);
        if (recent) { D.Recent.Remove(seconds); D.Recent.Insert(0, seconds); }
        if (D.Recent.Count > 4) D.Recent.RemoveRange(4, D.Recent.Count - 4);
        // Finished timers that were never restarted are tidied away.
        D.Timers.RemoveAll(x => !x.Running && !x.Paused && !ReferenceEquals(x, t));
        ClockApp.Save();
        ClockApp.Reschedule();
        Notices.AskOnce();
        if (!D.ToldStays && D.StayOpen) { D.ToldStays = true; ClockApp.SaveQuietly(); Toast("You can close the window: Clock stays in the menu bar and rings when it's done."); }
    }

    /// <summary>Hours, minutes and seconds with big + and − buttons.</summary>
    async Task CustomTimer(TimerPreset? preset = null)
    {
        string label = preset?.Name ?? _newLabel, tone = preset?.Sound ?? _newSound;
        bool keep = preset is not null;
        var seconds = await Sheets.Show<double?>(done =>
        {
            int h = (int)(preset?.Seconds ?? 600) / 3600, m = (int)(preset?.Seconds ?? 600) / 60 % 60, sec = (int)(preset?.Seconds ?? 600) % 60;
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header(preset is null ? "New timer" : "Preset"));
            var cols = new UniformGrid { Columns = 3 };
            var labels = new TextBlock[3];
            void Show() { labels[0].Text = h.ToString("00"); labels[1].Text = m.ToString("00"); labels[2].Text = sec.ToString("00"); }
            string[] names = { "hours", "min", "sec" };
            for (int i = 0; i < 3; i++)
            {
                int idx = i;
                var col = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
                var up = new GlassButton("", null, circle: true) { Width = 56, Height = 56, HorizontalAlignment = HorizontalAlignment.Center };
                var down = new GlassButton("", null, circle: true) { Width = 56, Height = 56, HorizontalAlignment = HorizontalAlignment.Center };
                AutomationProperties.SetName(up, "More " + names[i]);
                AutomationProperties.SetName(down, "Fewer " + names[i]);
                labels[i] = Ui.Text("00", 54, Skin.Text, FontWeights.Light);
                labels[i].HorizontalAlignment = HorizontalAlignment.Center;
                var unit = Ui.Text(names[i], 13, Skin.SubText);
                unit.HorizontalAlignment = HorizontalAlignment.Center;
                void Step(int d)
                {
                    if (idx == 0) h = (h + d + 24) % 24;
                    else if (idx == 1) m = (m + d + 60) % 60;
                    else sec = (sec + d * 5 + 60) % 60;
                    Show();
                }
                up.Click += () => Step(1);
                down.Click += () => Step(-1);
                col.Children.Add(up);
                col.Children.Add(labels[i]);
                col.Children.Add(unit);
                col.Children.Add(down);
                cols.Children.Add(col);
            }
            Show();
            s.Children.Add(cols);
            var cancel = new GlassButton(null, "Cancel");
            cancel.Click += () => done(null);
            var named = new GlassTextBox("Name (optional)", label, 16) { Margin = new Thickness(0, 16, 0, 0) };
            named.Box.TextChanged += (_, _) => label = named.Text.Trim();
            s.Children.Add(named);
            var toneName = Ui.Text(ClockApp.SoundFor(tone).Name, 15, Skin.SubText);
            var rows = new List<UIElement> { TimeKit.Row("When done", toneName, async () => { if (await PickSound(tone) is { } k) { tone = k; toneName.Text = ClockApp.SoundFor(k).Name; } }) };
            if (preset is null) { var kept = new ToggleSwitch(false); kept.Toggled += on => keep = on; rows.Add(TimeKit.Row("Keep as a preset", kept)); }
            var group = TimeKit.Group(rows.ToArray());
            group.Margin = new Thickness(0, 12, 0, 0);
            s.Children.Add(group);
            var start = new GlassButton(preset is null ? "" : Glyph.Check, preset is null ? "Start" : "Save", accent: true);
            start.Click += () => done(h * 3600 + m * 60 + sec);
            s.Children.Add(SheetHost.Buttons(cancel, start));
            return TimeKit.Sheet(s, 720);
        }, 460);
        if (seconds is not { } sct || sct <= 0) return;
        if (preset is not null) { preset.Name = label; preset.Seconds = sct; preset.Sound = tone; ClockApp.Save(); return; }
        if (keep) D.Presets.Add(new TimerPreset { Name = label, Seconds = sct, Sound = tone });
        StartTimer(sct, label, tone, !keep);
    }
}

/// <summary>A round analog clock face (light by day, dark by night, like iOS).</summary>
public sealed class AnalogClock : FrameworkElement
{
    DateTime _time = DateTime.Now;
    bool _night;
    /// <summary>The second hand and centre dot: the shared, live accent by default.</summary>
    public Brush Accent { get; set; } = Skin.AccentBrush;
    public DateTime Time { get => _time; set { _time = value; InvalidateVisual(); } }
    public bool Night { get => _night; set { if (_night == value) return; _night = value; InvalidateVisual(); } }

    public override void Render(DrawingContext dc)
    {
        double size = Math.Min(Bounds.Width, Bounds.Height);
        if (size < 10) return;
        var c = new Point(Bounds.Width / 2, Bounds.Height / 2);
        double r = size / 2;
        var face = _night ? Brushes.Black : Brushes.White;
        var ink = _night ? Brushes.White : Brushes.Black;
        dc.DrawEllipse(face, new Pen(new SolidColorBrush(Color.FromArgb(0x40, 0x80, 0x80, 0x80)), 1), c, r - 0.5, r - 0.5);
        for (int i = 0; i < 12; i++)
        {
            double a = i * Math.PI / 6;
            var p1 = new Point(c.X + Math.Sin(a) * r * 0.78, c.Y - Math.Cos(a) * r * 0.78);
            var p2 = new Point(c.X + Math.Sin(a) * r * 0.9, c.Y - Math.Cos(a) * r * 0.9);
            dc.DrawLine(new Pen(ink, i % 3 == 0 ? 2.2 : 1.2), p1, p2);
        }
        void Hand(double angle, double length, double width, Brush b)
        {
            var end = new Point(c.X + Math.Sin(angle) * length, c.Y - Math.Cos(angle) * length);
            dc.DrawLine(new Pen(b, width) { LineCap = PenLineCap.Round }, c, end);
        }
        double h = (_time.Hour % 12 + _time.Minute / 60.0) * Math.PI / 6;
        double m = (_time.Minute + _time.Second / 60.0) * Math.PI / 30;
        double s = _time.Second * Math.PI / 30;
        Hand(h, r * 0.5, 3.2, ink);
        Hand(m, r * 0.74, 2.2, ink);
        Hand(s, r * 0.8, 1, Accent);
        dc.DrawEllipse(Accent, null, c, 2.5, 2.5);
    }
}

/// <summary>A circular progress ring (a timer's time left), drawn clockwise from the top.</summary>
public sealed class RingProgress : FrameworkElement
{
    double _value = 1;
    /// <summary>The ring: the shared, live accent by default (drawn with an unfrozen pen, so a changed accent shows).</summary>
    public Brush Stroke { get; set; } = Skin.AccentBrush;
    public Brush Track { get; set; } = Brushes.Gray;
    public double Thickness { get; set; } = 8;
    public double Value { get => _value; set { _value = Math.Clamp(value, 0, 1); InvalidateVisual(); } }

    public override void Render(DrawingContext dc)
    {
        double size = Math.Min(Bounds.Width, Bounds.Height);
        if (size < Thickness * 2) return;
        var c = new Point(Bounds.Width / 2, Bounds.Height / 2);
        double r = size / 2 - Thickness / 2;
        dc.DrawEllipse(null, new Pen(Track, Thickness), c, r, r);
        if (_value <= 0.0005) return;
        var pen = new Pen(Stroke, Thickness) { LineCap = PenLineCap.Round };
        if (_value >= 0.9995) { dc.DrawEllipse(null, pen, c, r, r); return; }
        double angle = _value * 2 * Math.PI;
        var start = new Point(c.X, c.Y - r);
        var end = new Point(c.X + Math.Sin(angle) * r, c.Y - Math.Cos(angle) * r);
        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(start, false);
            ctx.ArcTo(end, new Size(r, r), 0, angle > Math.PI, SweepDirection.Clockwise);
            ctx.EndFigure(false);
        }
        geo.Freeze();
        dc.DrawGeometry(null, pen, geo);
    }
}
