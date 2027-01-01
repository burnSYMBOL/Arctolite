using System.Globalization;
using Arctolite.Core.Apps.Clock;
using Arctolite.Services;
using Arctolite.UI.Apps.Calendar;

namespace Arctolite.UI.Apps.Clock;

/// <summary>Comparing times, the sleep schedule, named timers, intervals, and what the stopwatch gives away.</summary>
public sealed partial class ClockWindow
{
    static string Stays => D.StayOpen ? ". It rings with this window closed, too." : "";

    // ───────── what time is it there, when it is … here ─────────

    /// <summary>The moment compared; null: now.</summary>
    DateTime? _at; Action? _showAt;
    Control CompareBar(List<City> cities, Action show)
    {
        var words = Text("", 14, weight: FontWeights.SemiBold); var slide = new GlassSlider(-48, 96, 0, 1) { MinWidth = 160 }; AutomationProperties.SetName(slide, "Compare another time"); DateTime from = Quarter(DateTime.Now);
        static DateTime Quarter(DateTime t) => new DateTime(t.Ticks - t.Ticks % TimeSpan.FromMinutes(15).Ticks, DateTimeKind.Local);
        var now = new GlassButton(null, "Now"); var pick = IconButton("\uE787", "Choose a day and time", () => _ = Choose()); var copy = IconButton("\uE8C8", "Copy these times", () => _ = Copy());
        void Say() { words.Text = _at is { } a ? a.ToLocalTime().ToString("ddd d MMM, ", CultureInfo.CurrentCulture) + TimeKit.Time(a.ToLocalTime(), ClockApp.Use24h) + " here" : "Now, " + TimeKit.Time(DateTime.Now, ClockApp.Use24h) + " here"; now.IsEnabled = _at is not null; }
        slide.ValueChanged += v => { if (_at is null) from = Quarter(DateTime.Now); _at = v == 0 && from.Date == DateTime.Today ? null : from.AddMinutes(15 * v).ToUniversalTime(); Say(); show(); }; now.Click += () => { _at = null; from = Quarter(DateTime.Now); slide.Value = 0; Say(); show(); };
        async Task Choose() { var was = (_at ?? DateTime.UtcNow).ToLocalTime(); if (await TimeKit.PickDate(Sheets, was) is not { } d || await TimeKit.PickTime(Sheets, was.TimeOfDay, "Time here", ClockApp.Use24h) is not { } t) return; from = DateTime.SpecifyKind(d.Date + t, DateTimeKind.Local); _at = from.ToUniversalTime(); slide.Value = 0; Say(); show(); }
        async Task Copy() { var utc = _at ?? DateTime.UtcNow; string One(string name, DateTime t) => $"{name}: {t.ToString("ddd d MMM, ", CultureInfo.CurrentCulture)}{TimeKit.Time(t, ClockApp.Use24h)}"; await Ui.Copy(this, string.Join("\n", cities.Select(c => One(c.Name, TimeZoneInfo.ConvertTimeFromUtc(utc, c.TimeZone() ?? TimeZoneInfo.Local))).Prepend(One("Here", utc.ToLocalTime())))); Toast("Times copied"); }
        var g = new DockPanel { Margin = new Thickness(20, 4, 14, 6) }; var right = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 0, 0, 0) }; right.Children.Add(now); right.Children.Add(pick); right.Children.Add(copy); DockPanel.SetDock(right, Dock.Right); right.VerticalAlignment = VerticalAlignment.Bottom; g.Children.Add(right); var l = new StackPanel(); l.Children.Add(words); l.Children.Add(slide); g.Children.Add(l);
        if (_at is { } at) { from = at.ToLocalTime(); } _showAt = Say; Say(); return new Border { BorderBrush = P.Line, BorderThickness = new Thickness(0, 1, 0, 0), Child = g };
    }

    // ───────── sleep ─────────

    Control SleepCard()
    {
        var sl = D.Sleep; if (!sl.On) { var b = new GlassButton("sf:bed.double", "Sleep schedule…") { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 2, 0, 8) }; b.SetRest(P.Card); b.SetForeground(P.Text); b.Click += () => _ = EditSleep(); return b; }
        var g = new DockPanel(); var icon = Ui.Icon("sf:bed.double.fill", 24, P.AccentInk); icon.Margin = new Thickness(4, 0, 16, 0); DockPanel.SetDock(icon, Dock.Left); g.Children.Add(icon); var sw = new ToggleSwitch(true) { VerticalAlignment = VerticalAlignment.Center }; AutomationProperties.SetName(sw, "Sleep schedule on"); sw.Toggled += on => { sl.On = on; D.Snoozes.Remove("wake"); ClockApp.Save(); ClockApp.Reschedule(); }; DockPanel.SetDock(sw, Dock.Right); g.Children.Add(sw);
        var t = new StackPanel(); string bed = TimeKit.Time(TimeSpan.FromMinutes(sl.Bed), ClockApp.Use24h), up = TimeKit.Time(new TimeSpan(sl.Wake.Hour, sl.Wake.Minute, 0), ClockApp.Use24h); var big = Big($"{bed} – {up}", 30); big.TextTrimming = TextTrimming.CharacterEllipsis; t.Children.Add(big);
        t.Children.Add(Text($"Sleep · {ClockApp.Length(sl.Length.TotalSeconds)} · {Alarm.DaysText(sl.Wake.Days)}" + (sl.Wake.Skip is { } skip ? " · not on " + skip.ToString("ddd d MMM", CultureInfo.CurrentCulture) : "") + (D.Snoozes.TryGetValue("wake", out var z) ? " · snoozed until " + TimeKit.Time(z, ClockApp.Use24h) : ""), 14, sub: true, wrap: true)); g.Children.Add(TimeKit.Pressable(t, () => _ = EditSleep(), "Sleep schedule"));
        var c = Card(g, 16, new Thickness(12, 10)); c.Margin = new Thickness(0, 4, 0, 10); return c;
    }

    async Task EditSleep()
    {
        var o = D.Sleep; var a = new Alarm { Id = "wake", Hour = o.Wake.Hour, Minute = o.Wake.Minute, Days = o.Wake.Days, Label = o.Wake.Label, Sound = o.Wake.Sound, Snooze = o.Wake.Snooze, SnoozeMinutes = o.Wake.SnoozeMinutes, Skip = o.Wake.Skip }; var n = new SleepPlan { Bed = o.Bed, Remind = o.Remind, Wake = a };
        var ok = await Sheets.Show<bool?>(done =>
        {
            var s = new StackPanel(); s.Children.Add(SheetHost.Header("Sleep schedule", "The same times every night, a word before bedtime, and an alarm in the morning.")); var bed = new GlassButton(null, ""); var up = new GlassButton(null, ""); AutomationProperties.SetName(bed, "Bedtime"); AutomationProperties.SetName(up, "Get up"); var len = Ui.Text("", 15, Skin.SubText); var remind = Ui.Text("", 15, Skin.SubText); var save = new GlassButton(null, "Save", accent: true);
            void Say() { bed.Text = TimeKit.Time(TimeSpan.FromMinutes(n.Bed), ClockApp.Use24h); up.Text = TimeKit.Time(new TimeSpan(a.Hour, a.Minute, 0), ClockApp.Use24h); len.Text = ClockApp.Length(n.Length.TotalSeconds); remind.Text = n.Remind is { } m ? m == 0 ? "At bedtime" : m + " minutes before" : "Never"; save.IsEnabled = a.Days != 0; } Say();
            bed.Click += async () => { if (await TimeKit.PickTime(Sheets, TimeSpan.FromMinutes(n.Bed), "Bedtime", ClockApp.Use24h) is { } t) { n.Bed = (int)t.TotalMinutes; Say(); } }; up.Click += async () => { if (await TimeKit.PickTime(Sheets, new TimeSpan(a.Hour, a.Minute, 0), "Get up at", ClockApp.Use24h) is { } t) { a.Hour = t.Hours; a.Minute = t.Minutes; a.Skip = null; Say(); } };
            s.Children.Add(TimeKit.Group(TimeKit.Row("Bedtime", bed, null, "sf:bed.double.fill", TimeKit.Brush("#5856D6")), TimeKit.Row("Get up", up, null, "sf:sun.max.fill", TimeKit.Orange), TimeKit.Row("That is", len))); s.Children.Add(TimeKit.Caption("Days to get up")); s.Children.Add(Days(a, Say)); int?[] before = [null, 0, 15, 30, 45, 60];
            var snooze = new ToggleSwitch(a.Snooze); snooze.Toggled += v => a.Snooze = v; var sound = Ui.Text(ClockApp.SoundFor(a.Sound).Name, 15, Skin.SubText);
            s.Children.Add(TimeKit.Group(TimeKit.Row("Tell me about bedtime", remind, async () => { int i = await TimeKit.PickOne(Sheets, "Tell me about bedtime", before.Select(m => m is null ? "Never" : m == 0 ? "At bedtime" : m + " minutes before").ToList(), Array.IndexOf(before, n.Remind)); if (i >= 0) { n.Remind = before[i]; Say(); } }), TimeKit.Row("Sound", sound, async () => { if (await PickSound(a.Sound) is { } k) { a.Sound = k; sound.Text = ClockApp.SoundFor(k).Name; } }), TimeKit.Row("Snooze", snooze)));
            if (o.On) s.Children.Add(SkipRow(a)); var no = new GlassButton(null, "Cancel"); no.Click += () => done(false); save.Click += () => done(true); s.Children.Add(SheetHost.Buttons(no, save)); return TimeKit.Sheet(s, 720);
        }, 540);
        Ringer.Stop(); if (ok != true) return; n.On = true; if (a.Days != o.Wake.Days) a.Skip = null; D.Sleep = n; D.Snoozes.Remove("wake"); ClockApp.Save(); ClockApp.Reschedule(); Notices.AskOnce(); if (a.Next(DateTime.Now) is { } t) Toast(UntilText(t));
    }
    static UniformGrid Days(Alarm a, Action changed)
    {
        var days = new UniformGrid { Rows = 1, Margin = new Thickness(0, 0, 0, 14) };
        for (int i = 0; i < 7; i++) { var dow = (DayOfWeek)(((int)TimeKit.FirstDay + i) % 7); var b = new GlassButton(null, CultureInfo.CurrentCulture.DateTimeFormat.GetShortestDayName(dow)) { Margin = new Thickness(2), Padding = new Thickness(0), CornerRadius = new CornerRadius(22) }; b.SetAccent(a.RepeatsOn(dow)); AutomationProperties.SetName(b, "On " + CultureInfo.CurrentCulture.DateTimeFormat.GetDayName(dow)); b.Click += () => { a.Days ^= 1 << (int)dow; a.Skip = null; b.SetAccent(a.RepeatsOn(dow)); changed(); }; days.Children.Add(b); } return days;
    }
    /// <summary>"Not tomorrow": a repeating alarm stays silent once.</summary>
    static Control SkipRow(Alarm a)
    {
        var was = a.Skip; a.Skip = null; var next = a.Next(DateTime.Now); a.Skip = was; var sw = new ToggleSwitch(was is not null); AutomationProperties.SetName(sw, "Leave out the next one"); sw.Toggled += on => { a.Skip = null; if (on) a.Skip = a.Next(DateTime.Now); };
        return TimeKit.Group(TimeKit.Row($"Leave out {(was ?? next)?.ToString("dddd d MMMM", CultureInfo.CurrentCulture)}", sw));
    }
    List<MenuItemSpec> AlarmMenu(Alarm a) =>
    [
        new(Glyph.Edit, "Edit…", () => _ = EditAlarm(a)),
        new("sf:forward.end", a.Skip is null ? "Leave out the next one" : "Don't leave out any", () => { a.Skip = a.Skip is null ? a.Next(DateTime.Now) : null; ClockApp.Save(); ClockApp.Reschedule(); }, Enabled: a is { Enabled: true } && a.Days != 0),
        new("sf:doc.on.doc", "Duplicate", () => { var c = new Alarm { Hour = a.Hour, Minute = a.Minute, Days = a.Days, Label = a.Label, Sound = a.Sound, Snooze = a.Snooze, SnoozeMinutes = a.SnoozeMinutes, Enabled = false }; D.Alarms.Add(c); ClockApp.Save(); }),
        new("-", "-", null), new(Glyph.Delete, "Delete", () => DeleteAlarm(a), Danger: true),
    ];

    // ───────── stopwatch ─────────

    void LapsMenu(Control at)
    {
        var sw = D.Stopwatch; ShowMenu([new("\uE8C8", "Copy the times", async () => { await Ui.Copy(this, ClockWords.LapsText(sw, DateTime.UtcNow)); Toast("Times copied"); }), new("sf:square.and.arrow.up", "Share…", () => { if (!ShareMenu.Text(at, ClockWords.LapsText(sw, DateTime.UtcNow))) Toast("macOS couldn't open the share menu."); }),
            new(Glyph.Download, "Save as a table (.csv)…", async () => { if (await Pick.Save(this, "Save the times", $"Stopwatch {DateTime.Now:yyyy-MM-dd HH.mm}.csv", "csv") is not { } f) return; try { await File.WriteAllTextAsync(f, ClockWords.LapsCsv(sw, DateTime.UtcNow), new System.Text.UTF8Encoding(true)); Toast("Saved “" + Path.GetFileName(f) + "”"); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Toast("That folder can't be written to. Choose another one."); } })], at, "Times");
    }

    // ───────── timers ─────────

    /// <summary>"25 min tea" and Return.</summary>
    Control TypeBar()
    {
        var d = new DockPanel { Margin = new Thickness(0, 0, 0, 12), HorizontalAlignment = HorizontalAlignment.Left, Width = 560 }; var box = new GlassTextBox("Type a length, such as “25 min tea” or “1:30:00”", "", 16); var go = new GlassButton(Glyph.Play, "Start", accent: true) { Margin = new Thickness(8, 0, 0, 0), IsEnabled = false }; AutomationProperties.SetName(go, "Start typed timer"); DockPanel.SetDock(go, Dock.Right); d.Children.Add(go); d.Children.Add(box);
        void Go() { if (ClockWords.Duration(box.Text) is { } t) { box.Text = ""; StartTimer(t.Seconds, t.Name.Length > 0 ? t.Name : _newLabel, _newSound); } else if (box.Text.Trim().Length > 0) Toast("Say how long, such as “10 min” or “1h 20m”."); }
        box.Box.TextChanged += (_, _) => { var t = ClockWords.Duration(box.Text); go.IsEnabled = t is not null; go.Text = t is { } x ? "Start " + Length(x.Seconds) : "Start"; AutomationProperties.SetName(go, "Start typed timer"); }; box.Box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Go(); } }; go.Click += Go; return d;
    }
    void TimerMenu(CountdownTimer t, Control at)
    {
        void More(int s) { if (t.Running) t.EndsUtc = t.EndsUtc!.Value.AddSeconds(s); else t.PausedRemaining += s; t.DurationSeconds += s; ClockApp.Save(); ClockApp.Reschedule(); }
        ShowMenu([new(Glyph.Add, "1 minute more", () => More(60)), new(Glyph.Add, "5 minutes more", () => More(300)), new(Glyph.Refresh, "Start over", () => { t.Reset(); t.Start(DateTime.UtcNow); ClockApp.Save(); ClockApp.Reschedule(); }), new(Glyph.Edit, "Name…", async () => { if (await Sheets.Prompt("Timer", "Name", t.Label) is { } n) { t.Label = n.Trim(); ClockApp.Save(); ClockApp.Reschedule(); } }), new("sf:star", "Keep as a preset", () => { D.Presets.Add(new() { Name = t.Label, Seconds = t.DurationSeconds, Sound = t.Sound }); ClockApp.Save(); Toast("Kept under Start a timer"); })], at, t.Label.Length > 0 ? t.Label : Length(t.DurationSeconds));
    }
    List<MenuItemSpec> PresetMenu(TimerPreset p) => [new(Glyph.Play, "Start", () => StartTimer(p.Seconds, p.Name, p.Sound, false)), new(Glyph.Edit, "Edit…", () => _ = CustomTimer(p)), new("sf:chevron.up", "Move to the front", () => { D.Presets.Remove(p); D.Presets.Insert(0, p); ClockApp.Save(); }), new("-", "-", null), new(Glyph.Delete, "Delete", () => { int i = D.Presets.IndexOf(p); D.Presets.Remove(p); ClockApp.Save(); Toast("Preset deleted", "Undo", () => { D.Presets.Insert(Math.Clamp(i, 0, D.Presets.Count), p); ClockApp.Save(); }); }, Danger: true)];
    /// <summary>Everything that runs pauses; or, when nothing runs, everything paused goes on.</summary>
    internal void PauseAll()
    {
        var utc = DateTime.UtcNow; bool run = D.Timers.Any(t => t.Running) || D.Intervals!.Any(p => p.Running); foreach (var t in D.Timers) if (run) t.Pause(utc); else if (t.Paused) t.Start(utc); foreach (var p in D.Intervals!) if (run) p.Pause(utc); else if (p.Active) p.Start(utc); ClockApp.Save(); ClockApp.Reschedule();
    }

    // ───────── intervals ─────────

    static string Say(IntervalPlan p) => string.Join(" · ", p.Steps.Select(s => $"{Length(s.Seconds)} {s.Name.ToLower(CultureInfo.CurrentCulture)}".TrimEnd())) + $" · {p.Rounds} round{(p.Rounds == 1 ? "" : "s")}";
    void BuildIntervals(StackPanel s)
    {
        var head = Caption("Intervals"); head.Margin = new Thickness(0, 18, 0, 4); s.Children.Add(head); var what = Text("Several steps one after the other, in rounds: focus and break, work and rest.", 13, sub: true, wrap: true); what.Margin = new Thickness(0, 0, 0, 10); s.Children.Add(what); var wrap = new WrapPanel();
        foreach (var p in D.Intervals!)
        {
            var c = new DockPanel { Width = 306 }; GlassButton more = null!; more = IconButton(Glyph.More, p.Name + " options", () => PlanMenu(p, more)); more.VerticalAlignment = VerticalAlignment.Top; DockPanel.SetDock(more, Dock.Right); c.Children.Add(more); var go = new GlassButton(Glyph.Play, null, accent: true, circle: true) { Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center }; AutomationProperties.SetName(go, "Start " + p.Name); go.Click += () => StartPlan(p); DockPanel.SetDock(go, Dock.Left); c.Children.Add(go);
            var t = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; t.Children.Add(Text(p.Name, 16, weight: FontWeights.SemiBold)); t.Children.Add(Text(Say(p), 13, sub: true, wrap: true)); t.Children.Add(Text("Together " + Length(p.Total), 13, sub: true)); c.Children.Add(t); var card = Card(c, 16, new Thickness(14, 12, 8, 12)); card.Margin = new Thickness(0, 0, 12, 12); wrap.Children.Add(card);
        }
        var add = new GlassButton(Glyph.Add, "New intervals…") { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 12) }; add.SetRest(P.Card); add.SetForeground(P.AccentText); add.Click += () => _ = EditPlan(null); wrap.Children.Add(add); s.Children.Add(wrap);
    }
    void StartPlan(IntervalPlan p)
    {
        if (p.Total <= 0) return; foreach (var x in D.Intervals!) if (x != p) x.Reset(); p.Reset(); p.Start(DateTime.UtcNow); ClockApp.Save(); ClockApp.Reschedule(); Notices.AskOnce();
    }
    Control IntervalCard(IntervalPlan p, List<Action<DateTime>> updaters)
    {
        var name = Text("", 26, weight: FontWeights.SemiBold); name.FontFamily = Skin.DisplayFont; var left = Big("", 64); var where = Text("", 14, sub: true); var next = Text("", 14, sub: true); var ring = new RingProgress { Width = 84, Height = 84, Stroke = P.AccentInk, Track = P.Line, Thickness = 9, Margin = new Thickness(0, 0, 22, 0) }; var all = p.All();
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center }; void B(string glyph, string what, Action act, bool main = false) { var b = IconButton(glyph, what, () => { act(); ClockApp.Save(); ClockApp.Reschedule(); }, 48); if (main) { b.SetRest(Skin.AccentSoft); b.SetForeground(P.AccentText); } row.Children.Add(b); }
        B("sf:stop.fill", "Stop intervals", p.Reset); B("sf:backward.end.fill", "Step back", () => p.Skip(false, DateTime.UtcNow)); B(p.Running ? "sf:pause.fill" : "sf:play.fill", p.Running ? "Pause intervals" : "Go on", () => { if (p.Running) p.Pause(DateTime.UtcNow); else p.Start(DateTime.UtcNow); }, true); B("sf:forward.end.fill", "Next step", () => { if (p.Now(DateTime.UtcNow).Index == all.Count - 1) p.Reset(); else p.Skip(true, DateTime.UtcNow); });
        var t = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; t.Children.Add(where); t.Children.Add(name); t.Children.Add(left); t.Children.Add(next); t.Children.Add(row); var g = new StackPanel { Orientation = Orientation.Horizontal }; g.Children.Add(ring); g.Children.Add(t); var card = Card(g, 18, new Thickness(22, 16)); card.Margin = new Thickness(0, 0, 0, 16); card.HorizontalAlignment = HorizontalAlignment.Left; card.MinWidth = 420;
        updaters.Add(_ => { var (i, rem) = p.Now(DateTime.UtcNow); if (i < 0) { left.Text = "00:00"; return; } name.Text = all[i].Name; left.Text = ClockText.Countdown(rem); ring.Value = rem / all[i].Seconds; where.Text = $"{p.Name} · round {all[i].Round} of {p.Rounds}" + (p.Running ? "" : " · paused"); next.Text = i + 1 < all.Count ? $"Then {all[i + 1].Name}, {Length(all[i + 1].Seconds)}" + (p.Running ? " · all done " + TimeKit.Time(DateTime.Now.AddSeconds(p.Total - p.Elapsed(DateTime.UtcNow)), ClockApp.Use24h) : "") : "The last step"; AutomationProperties.SetName(card, $"{name.Text}: {left.Text} left"); }); return card;
    }
    void PlanMenu(IntervalPlan p, Control at) => ShowMenu([new(Glyph.Edit, "Edit…", () => _ = EditPlan(p)), new("sf:doc.on.doc", "Duplicate", () => { D.Intervals!.Add(new() { Name = p.Name + " 2", Steps = p.Steps.Select(s => new IntervalStep { Name = s.Name, Seconds = s.Seconds }).ToList(), Rounds = p.Rounds, LastSeconds = p.LastSeconds, Sound = p.Sound }); ClockApp.Save(); }), new("-", "-", null), new(Glyph.Delete, "Delete", () => { int i = D.Intervals!.IndexOf(p); D.Intervals.Remove(p); ClockApp.Save(); ClockApp.Reschedule(); Toast($"“{p.Name}” deleted", "Undo", () => { D.Intervals.Insert(Math.Clamp(i, 0, D.Intervals.Count), p); ClockApp.Save(); ClockApp.Reschedule(); }); }, Danger: true)], at, p.Name);

    async Task EditPlan(IntervalPlan? had)
    {
        var p = new IntervalPlan { Name = had?.Name ?? "", Rounds = had?.Rounds ?? 4, LastSeconds = had?.LastSeconds, Sound = had?.Sound ?? _newSound, Steps = had?.Steps.Select(s => new IntervalStep { Name = s.Name, Seconds = s.Seconds }).ToList() ?? [new() { Name = "Work", Seconds = 60 }, new() { Name = "Rest", Seconds = 30 }] };
        var ok = await Sheets.Show<bool?>(done =>
        {
            var s = new StackPanel(); s.Children.Add(SheetHost.Header(had is null ? "New intervals" : "Intervals")); var save = new GlassButton(null, "Save", accent: true); var sum = Ui.Text("", 14, Skin.SubText); var name = new GlassTextBox("Name", p.Name, 18); name.Box.TextChanged += (_, _) => { p.Name = name.Text.Trim(); Now(); }; name.Loaded += (_, _) => name.Box.Focus(); s.Children.Add(name);
            void Now() { sum.Text = p.Total > 0 ? "Together " + Length(p.Total) : "Give each step a length."; save.IsEnabled = p.Total > 0 && p.Name.Length > 0 && p.Steps.All(x => x.Seconds > 0); }
            s.Children.Add(TimeKit.Caption("Steps of one round")); var steps = new StackPanel(); s.Children.Add(steps); void Fill()
            {
                steps.Children.Clear(); foreach (var x in p.Steps.ToList())
                {
                    var d = new DockPanel { Margin = new Thickness(0, 0, 0, 8) }; var del = new GlassButton(Glyph.Close, null, circle: true) { Margin = new Thickness(6, 0, 0, 0), IsEnabled = p.Steps.Count > 1 }; AutomationProperties.SetName(del, "Remove step"); del.Click += () => { p.Steps.Remove(x); Fill(); Now(); }; DockPanel.SetDock(del, Dock.Right); d.Children.Add(del);
                    var len = new GlassTextBox("Length", Length(x.Seconds)) { Width = 130, Margin = new Thickness(8, 0, 0, 0) }; len.Box.TextChanged += (_, _) => { x.Seconds = ClockWords.Duration(len.Text)?.Seconds ?? 0; Now(); }; DockPanel.SetDock(len, Dock.Right); d.Children.Add(len); var n = new GlassTextBox("Step", x.Name); n.Box.TextChanged += (_, _) => x.Name = n.Text.Trim(); d.Children.Add(n); steps.Children.Add(d);
                }
            } Fill();
            var add = new GlassButton(Glyph.Add, "Add a step") { HorizontalAlignment = HorizontalAlignment.Left }; add.Click += () => { p.Steps.Add(new() { Seconds = 60 }); Fill(); Now(); }; s.Children.Add(add); s.Children.Add(new Border { Height = 12 });
            var rounds = Ui.Text(p.Rounds.ToString(CultureInfo.CurrentCulture), 17, Skin.Text, FontWeights.SemiBold); rounds.MinWidth = 34; rounds.TextAlignment = TextAlignment.Center; var r = new StackPanel { Orientation = Orientation.Horizontal }; void R(string g, string what, int d) { var b = new GlassButton(g, null, circle: true); AutomationProperties.SetName(b, what); b.Click += () => { p.Rounds = Math.Clamp(p.Rounds + d, 1, 99); rounds.Text = p.Rounds.ToString(CultureInfo.CurrentCulture); Now(); }; r.Children.Add(b); } R(Glyph.Minus, "Fewer rounds", -1); r.Children.Add(rounds); R(Glyph.Add, "More rounds", 1);
            var last = new GlassTextBox("As always", p.LastSeconds is { } l ? l == 0 ? "leave out" : Length(l) : "") { Width = 130 }; AutomationProperties.SetName(last.Box, "Last step at the very end"); last.Box.TextChanged += (_, _) => { var t = last.Text.Trim(); p.LastSeconds = t.Length == 0 ? null : ClockWords.Duration(t)?.Seconds ?? 0; Now(); }; var tone = Ui.Text(ClockApp.SoundFor(p.Sound).Name, 15, Skin.SubText);
            s.Children.Add(TimeKit.Group(TimeKit.Row("Rounds", r), TimeKit.Row("The very last step", last), TimeKit.Row("When all is done", tone, async () => { if (await PickSound(p.Sound) is { } k) { p.Sound = k; tone.Text = ClockApp.SoundFor(k).Name; } }))); s.Children.Add(Ui.Text("The very last step can be longer (a long break), or 0 to leave it out.", 12, Skin.SubText, wrap: true)); s.Children.Add(sum); Now(); var no = new GlassButton(null, "Cancel"); no.Click += () => done(false); save.Click += () => done(true); s.Children.Add(SheetHost.Buttons(no, save)); return TimeKit.Sheet(s, 720);
        }, 540);
        Ringer.Stop(); if (ok != true) return; if (had is null) D.Intervals!.Add(p); else { had.Reset(); had.Name = p.Name; had.Steps = p.Steps; had.Rounds = p.Rounds; had.LastSeconds = p.LastSeconds; had.Sound = p.Sound; } ClockApp.Save(); ClockApp.Reschedule();
    }
}
