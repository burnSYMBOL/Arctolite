using System.Globalization;
using Arctolite.Core.Apps.Almanac;
using Arctolite.Services;
using Arctolite.UI.Apps.Calendar;
using Arctolite.UI.Apps.Music;

namespace Arctolite.UI.Apps.Almanac;

/// <summary>"Coming up": the year's events in one list, what can be done with each, and the reminders.</summary>
public sealed partial class AlmanacWindow
{
    static readonly string[] MomentFilters = ["All", "Full moons", "Meteors", "Eclipses", "Planets", "Seasons"];
    bool _allMoments;

    static string Glyph_(MomentKind k) => k switch { MomentKind.Moon => "sf:moonphase.full.moon", MomentKind.Shower => "sf:sparkles", MomentKind.Eclipse => "sf:circle.lefthalf.filled", MomentKind.Planet => "sf:globe.americas", _ => "sf:leaf" };

    FrameworkElement ComingUp(List<Moment> all)
    {
        var s = new StackPanel(); int filter = Math.Clamp(S.MomentFilter, 0, MomentFilters.Length - 1);
        var chips = new ChoiceChips(MomentFilters, filter) { Margin = new Thickness(0, 0, 0, 8) }; var list = new StackPanel(); s.Children.Add(chips); s.Children.Add(list); chips.SelectionChanged += i => { S.MomentFilter = i; AlmanacApp.Save(); _allMoments = false; Fill(); };
        void Fill()
        {
            list.Children.Clear(); var shown = all.Where(m => S.MomentFilter == 0 || (int)m.Kind == S.MomentFilter - 1).ToList();
            if (shown.Count == 0) list.Children.Add(Text("Nothing of this kind in the next twelve months.", 15, sub: true, wrap: true));
            foreach (var m in _allMoments ? shown : shown.Take(8)) list.Children.Add(MomentRow(m, () => { Fill(); }));
            if (shown.Count > 8 && !_allMoments) { var more = new GlassButton(null, $"Show all {shown.Count}") { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) }; more.Click += () => { _allMoments = true; Fill(); }; list.Children.Add(more); }
        }
        Fill(); return s;
    }

    FrameworkElement MomentRow(Moment m, Action changed)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("34,*,Auto,Auto"), MinHeight = 50, Margin = new Thickness(8, 4, 8, 4) };
        g.Children.Add(Ui.Icon(Glyph_(m.Kind), 18, m.Here ? GoldBrush : P.SubText)); var t = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 8, 0) }; t.Children.Add(Text(m.Title, 15, weight: FontWeights.SemiBold, wrap: true)); if (!m.Here && m.Kind != MomentKind.Planet) t.Children.Add(Text("Not visible from here", 12, sub: true)); Grid.SetColumn(t, 1); g.Children.Add(t);
        var when = Text(Moments.When(m, Tz, "ddd d MMM"), 14, sub: true); when.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(when, 2); g.Children.Add(when);
        if (Moments.Wanted(m)) { var bell = Ui.Icon("sf:bell.fill", 13, GoldBrush); bell.Margin = new Thickness(10, 0, 0, 0); Grid.SetColumn(bell, 3); g.Children.Add(bell); }
        return TimeKit.Pressable(g, async () => { await ShowMoment(m); changed(); }, m.Title + ", " + Moments.When(m, Tz, "ddd d MMM") + (Moments.Wanted(m) ? ", reminder set" : ""));
    }

    /// <summary>One event: what it is, and the reminder, the calendar and the star map.</summary>
    async Task ShowMoment(Moment m)
    {
        if (_place is not { } place) return;
        var what = await Sheets.Show<string>(done =>
        {
            var s = new StackPanel(); s.Children.Add(SheetHost.Header(m.Title, Moments.When(m, Tz, "dddd d MMMM yyyy"))); s.Children.Add(Ui.Text(m.Text, 15, Skin.Text, wrap: true));
            var told = Ui.Text("", 13, Skin.SubText, wrap: true); told.Margin = new Thickness(0, 12, 0, 0);
            var remind = new GlassButton("sf:bell", "Remind Me"); AutomationProperties.SetName(remind, "Remind Me");
            void Look()
            {
                bool set = Moments.Wanted(m), self = Moments.ByItself(m) && !S.Reminders.Contains(m.Id), late = Moments.TellUtc(m, Tz) <= DateTime.UtcNow; remind.GlyphText = set ? "sf:bell.fill" : "sf:bell"; remind.Text = set ? "Reminder On" : "Remind Me"; AutomationProperties.SetName(remind, remind.Text); remind.SetAccent(set); remind.IsEnabled = !self && (set || !late);
                told.Text = self ? "You are told about all events like this (Almanac settings, Reminders)." : set ? "You are told at " + TimeKit.Time(LocalDay.ToLocal(Moments.TellUtc(m, Tz), Tz)) + " on " + LocalDay.ToLocal(Moments.TellUtc(m, Tz), Tz).ToString("dddd d MMMM", CultureInfo.CurrentCulture) + (m.Kind == MomentKind.Eclipse && m.Here ? ", and an hour before it begins." : ".") : late ? "Too late for a reminder." : "";
                if (set && Notices.Leave == NoticeLeave.Refused) told.Text = "Notifications are off for Almanac in System Settings, so nothing would be shown.";
            }
            Look(); remind.Click += () => { if (!S.Reminders.Remove(m.Id)) S.Reminders.Add(m.Id); AlmanacApp.Save(); _ = Moments.Arrange(ask: true); Look(); };
            var cal = new GlassButton("sf:calendar.badge.plus", "Add to Calendar"); cal.Click += () => done("calendar"); var row = new WrapPanel { Margin = new Thickness(0, 16, 0, 0) }; foreach (var b in new[] { remind, cal }) { b.Margin = new Thickness(0, 0, 8, 8); row.Children.Add(b); }
            if (m.Look is not null && m.Here) { var map = new GlassButton("sf:sparkles", "Show on the Star Map") { Margin = new Thickness(0, 0, 8, 8) }; map.Click += () => done("map"); row.Children.Add(map); }
            s.Children.Add(row); s.Children.Add(told); var ok = new GlassButton(null, "Done"); ok.Click += () => done(null); s.Children.Add(SheetHost.Buttons(ok)); return s;
        }, 560);
        if (what == "calendar") ToCalendar([m], place, m.Title);
        else if (what == "map") MapShow(m.Look!, m.LookUtc ?? m.Utc);
    }

    void ToCalendar(IReadOnlyList<Moment> l, AlmanacPlace place, string name) => Toast(Moments.AddToCalendar(l, place, name) ? l.Count == 1 ? "Handed to your calendar app, which asks where to put it." : $"{l.Count} events handed to your calendar app, which asks where to put them." : "Couldn’t write the calendar file. Is the disk full?");

    /// <summary>From a clicked notification.</summary>
    async Task Told(string id)
    {
        if (id.EndsWith("/hour", StringComparison.Ordinal)) id = id[..^5]; if (_place is not { } place) return; ShowTab(3); var now = DateTime.UtcNow; var all = await Task.Run(() => Moments.Between(place, now.AddDays(-2), now.AddDays(40))); if (all.FirstOrDefault(m => m.Id == id) is { } m && !Sheets.IsOpen) await ShowMoment(m);
    }

    void BringForward() { if (MacApp.Headless) return; if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal; Show(); Activate(); }

    Task RemindersSheet() => Sheets.Show<object>(done =>
    {
        var s = new StackPanel(); s.Children.Add(SheetHost.Header("Reminders", "macOS shows them even when Almanac is closed. For anything else, open it under Coming up on the Sky page.")); var note = Ui.Text("", 13, TimeKit.Red, wrap: true);
        void Changed() { AlmanacApp.Save(); _ = Moments.Arrange(ask: true); Warn(); } void Warn() => note.Text = Moments.Any && Notices.Leave == NoticeLeave.Refused ? "Notifications are off for Almanac in System Settings, so nothing is shown." : "";
        s.Children.Add(SwitchRow("Full moons", "", S.RemindFullMoons, v => { S.RemindFullMoons = v; Changed(); })); s.Children.Add(SwitchRow("Meteor showers", "The best night of each one you can see", S.RemindShowers, v => { S.RemindShowers = v; Changed(); }));
        s.Children.Add(SwitchRow("Eclipses you can see", "Also an hour before they begin", S.RemindEclipses, v => { S.RemindEclipses = v; Changed(); })); s.Children.Add(SwitchRow("Planets", "Their best nights, and when two come close", S.RemindPlanets, v => { S.RemindPlanets = v; Changed(); }));
        var when = new ChoiceChips(["That day", "The day before"], S.RemindDayBefore ? 1 : 0) { Margin = new Thickness(0, 14, 0, 0) }; when.SelectionChanged += i => { S.RemindDayBefore = i == 1; Changed(); }; s.Children.Add(when);
        var time = new GlassButton("sf:clock", "At " + TimeKit.Time(TimeSpan.FromMinutes(S.RemindMinute))) { Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Left }; time.Click += async () => { if (await TimeKit.PickTime(Sheets, TimeSpan.FromMinutes(S.RemindMinute), "Tell me at") is { } t) { S.RemindMinute = (int)t.TotalMinutes; time.Text = "At " + TimeKit.Time(t); Changed(); } }; s.Children.Add(time);
        note.Margin = new Thickness(0, 10, 0, 0); s.Children.Add(note); Warn(); var open = new GlassButton(null, "Notification Settings"); open.Click += Notices.OpenSettings; var ok = new GlassButton(null, "Done", accent: true); ok.Click += () => done(null); s.Children.Add(SheetHost.Buttons(open, ok)); return s;
    }, 560).ContinueWith(_ => { if (_tab == 3) ShowTab(3); }, TaskScheduler.FromCurrentSynchronizationContext());

    /// <summary>A whole year of chosen events as one calendar file.</summary>
    async Task YearSheet()
    {
        if (_place is not { } place) { ChoosePlace(); return; }
        var on = new HashSet<MomentKind> { MomentKind.Moon, MomentKind.Shower, MomentKind.Eclipse, MomentKind.Planet, MomentKind.Season }; bool here = true;
        var how = await Sheets.Show<string>(done =>
        {
            var s = new StackPanel(); s.Children.Add(SheetHost.Header("Add a year to Calendar", $"The next twelve months for {place.Name}. Adding them again later updates them instead of doubling them.")); var go = new GlassButton("sf:calendar.badge.plus", "Add to Calendar", accent: true); var save = new GlassButton("sf:square.and.arrow.down", "Save a File…");
            void Kind(string name, MomentKind k) => s.Children.Add(SwitchRow(name, "", true, v => { if (v) on.Add(k); else on.Remove(k); go.IsEnabled = save.IsEnabled = on.Count > 0; })); Kind("Full moons", MomentKind.Moon); Kind("Meteor showers", MomentKind.Shower); Kind("Eclipses", MomentKind.Eclipse); Kind("Planets", MomentKind.Planet); Kind("Seasons", MomentKind.Season); s.Children.Add(SwitchRow("Only what can be seen from here", "", true, v => here = v));
            var no = new GlassButton(null, "Cancel"); no.Click += () => done(null); go.Click += () => done("go"); save.Click += () => done("save"); s.Children.Add(SheetHost.Buttons(no, save, go)); return s;
        }, 560);
        if (how is null) return; var now = DateTime.UtcNow; var l = (await Task.Run(() => Moments.Between(place, now, now.AddYears(1)))).Where(m => on.Contains(m.Kind) && (m.Here || !here)).ToList(); if (l.Count == 0) { Toast("Nothing to add."); return; }
        if (how == "go") { ToCalendar(l, place, "Almanac " + place.Name); return; }
        if (await Pick.Save(this, "Save for Calendar", "Almanac " + place.Name + ".ics", "ics") is not { } path) return;
        try { await File.WriteAllTextAsync(path, Moments.Ics(l, place)); Toast($"{l.Count} events saved."); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Toast("Couldn’t save there: " + e.Message); }
    }
}
