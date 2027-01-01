using System.Globalization;
using Arctolite.Core.Apps.Calendar;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Calendar;

/// <summary>
/// The next event in the menu bar and the shortcut for the entry bar. One timer, set for the next moment the text
/// changes: once a minute in the last hour before an event, otherwise when something begins or ends, or the day turns.
/// </summary>
static class CalendarStay
{
    static CalendarSettings S => CalendarApp.Settings; static DispatcherTimer? _next; static string? _keys;
    /// <summary>For the checks: when it looks again (null: nothing waits).</summary>
    internal static TimeSpan? Waits => _next is { IsEnabled: true } t ? t.Interval : null;
    /// <summary>Why the shortcut doesn't work now; null: it does, or it's off.</summary>
    public static string? Trouble { get; private set; }
    public static KeyCombo Keys => new(S.QuickKey, S.QuickMods);
    public static string KeyLabel => QuickKeys.Label(Keys, S.QuickKeyName);

    public static void Wire(CalendarWindow w) { Linger.Wire(w, () => S.MenuBar, Update); w.Closed += (_, _) => _next?.Stop(); TakeKeys(true); Update(); }
    public static void TakeKeys(bool again = false)
    {
        var want = S.QuickEntry ? KeyLabel : null; if (want == _keys && !again) return; _keys = want; Trouble = null;
        if (want is null) QuickKeys.Release(); else if (!QuickKeys.Take(Keys, () => { if (!QuickBar.Dismiss()) Entry(); })) Trouble = $"{want} is taken by another app. Choose other keys.";
    }

    public static void Update()
    {
        _next?.Stop(); if (CalendarApp.Window is null) return; if (!S.MenuBar) { if (StatusItem.Shown) StatusItem.Remove(); return; }
        var now = DateTime.Now; var end = now.Date.AddDays(2); var all = CalendarApp.Occurrences(now.Date, end).Where(o => o.End > now || o.AllDay).ToList();
        var timed = all.Where(o => !o.AllDay && o.End - o.Start < TimeSpan.FromDays(1)).ToList(); var next = timed.Where(o => o.Start > now).MinBy(o => o.Start); var on = timed.Where(o => o.Start <= now && o.End > now).MaxBy(o => o.Start);
        string? text = null; if (S.MenuBarText) text = next is not null && (on is null || next.Start - now < TimeSpan.FromMinutes(15)) && next.Start - now < TimeSpan.FromHours(12) ? Short(Title(next), 24) + " " + In(next.Start - now) : on is not null ? Short(Title(on), 24) + " until " + TimeKit.Time(on.End) : null;
        var items = new List<BarItem> { new("New Event…" + (S.QuickEntry && Trouble is null ? "   " + KeyLabel : ""), Entry) };
        if (((on is not null ? CallLink.Find(on.Event) : null) ?? (next is not null && next.Start - now < TimeSpan.FromMinutes(20) ? CallLink.Find(next.Event) : null)) is { } call) items.Add(new($"Join {call.Name} Call", () => Mac.OpenUrl(call.Url)));
        for (int d = 0; d < 2; d++)
        {
            var day = now.Date.AddDays(d); var those = all.Where(o => o.OnDay(day)).OrderByDescending(o => o.AllDay).ThenBy(o => o.Start).ToList(); items.Add(new("-")); items.Add(new(d == 0 ? "Today" + (those.Count == 0 ? ": nothing more" : "") : "Tomorrow" + (those.Count == 0 ? ": nothing planned" : "")));
            foreach (var o in those.Take(8)) { var oo = o; items.Add(new((o.AllDay ? "all day" : TimeKit.Time(o.Start)) + "   " + Short(Title(o), 44), () => { Linger.Show(); CalendarApp.Window?.ShowEvent(oo.Event.Uid, oo.Start); })); }
            if (those.Count > 8) items.Add(new($"{those.Count - 8} more…", () => { Linger.Show(); CalendarApp.Window?.OpenDay(day); }));
        }
        items.Add(new("-")); items.Add(new("Open Calendar", Linger.Show)); StatusItem.Set("calendar", text, items);
        // When does any of this change next?
        var at = now.Date.AddDays(1); foreach (var o in timed) foreach (var t in new[] { o.Start, o.End }) if (t > now && t < at) at = t;
        if (S.MenuBarText && next is not null) { var left = next.Start - now; var t = left <= TimeSpan.FromHours(1) ? now.Date.AddMinutes(Math.Floor(now.TimeOfDay.TotalMinutes) + 1) : left < TimeSpan.FromHours(12) ? next.Start - TimeSpan.FromMinutes(Math.Ceiling(left.TotalMinutes / 30) * 30 - 30) : next.Start.AddHours(-12); if (t > now && t < at) at = t; }
        if (_next is null) { _next = new DispatcherTimer(DispatcherPriority.Background); _next.Tick += (_, _) => Update(); } _next.Interval = at - now + TimeSpan.FromMilliseconds(300); _next.Start();
    }
    static string Title(Occurrence o) => o.Event.Title.Length > 0 ? o.Event.Title : "Event";
    static string Short(string t, int most) => t.Length > most ? t[..(most - 1)].TrimEnd() + "…" : t;
    /// <summary>"in 12 min", "in 2½ h".</summary>
    internal static string In(TimeSpan t) { int m = (int)Math.Ceiling(t.TotalMinutes); if (m <= 60) return $"in {m} min"; double half = Math.Ceiling(t.TotalMinutes / 30) / 2; return $"in {(int)half}{(half % 1 > 0 ? "½" : "")} h"; }

    /// <summary>The entry bar over whatever is in front.</summary>
    public static void Entry() => QuickBar.Open(S.Look, "calendar", "New event, like “Lunch with Sam tomorrow 1–2pm”", t => Typed.Say(Typed.Read(t)) ?? "Add a day or a time, like “tomorrow 3pm”", t =>
    {
        var e = Typed.Make(Typed.Read(t)); if (e is null) return null; var into = CalendarApp.Calendar(e.CalendarId)?.Name;
        _ = Send(e); return $"Added to {into} · {Typed.When(e)}";
        static async Task Send(CalEvent e) { if (await CalendarApp.Put(e, null, EditScope.AllEvents) is { } why) CalendarApp.Window?.Say(why); }
    });
}

/// <summary>From a typed line to an event: the editor and the entry bar do the same.</summary>
static class Typed
{
    static CalendarSettings S => CalendarApp.Settings;
    public static EventWordsResult Read(string text) => EventWords.Parse(text, DateTime.Now, CalendarApp.Writable.Select(c => c.Name));
    public static string When(CalEvent e)
    {
        var ci = CultureInfo.CurrentCulture; string Day(DateTime d) => d.Date == DateTime.Today ? "Today" : d.Date == DateTime.Today.AddDays(1) ? "Tomorrow" : d.ToString(d.Year == DateTime.Today.Year ? "ddd d MMM" : "ddd d MMM yyyy", ci);
        if (e.AllDay) return e.End.AddDays(-1) > e.Start ? $"{Day(e.Start)} – {Day(e.End.AddDays(-1))}" : Day(e.Start) + ", all day"; return $"{Day(e.Start)}, {TimeKit.Time(e.Start)} – {(e.End.Date > e.Start.Date && e.End - e.Start > TimeSpan.FromHours(14) ? Day(e.End) + " " : "")}{TimeKit.Time(e.End)}";
    }
    /// <summary>What was understood, in words; null when it's only a title.</summary>
    public static string? Say(EventWordsResult r)
    {
        if (!r.FoundAnything) return null; var parts = new List<string> { "“" + (r.Title.Length > 0 ? r.Title : "New Event") + "”" }; if (Make(r) is { } e) parts.Add(When(e));
        if (r.RRule is { } rule) parts.Add(RepeatPicker.Describe(rule, r.Start ?? DateTime.Today)); if (r.Location is { } l) parts.Add("at " + l); if (r.Alert is { } a) parts.Add("alert " + CalendarApp.AlertText(a, false)); if (r.Url is not null) parts.Add("with a link"); if (r.Calendar is { } c) parts.Add("in " + c); return string.Join("  ·  ", parts);
    }
    /// <summary>The event it describes; null without a day or a time.</summary>
    public static CalEvent? Make(EventWordsResult r) { if (r.Start is null) return null; var e = Blank(r.Start.Value); Fill(e, r); return e; }
    public static CalEvent Blank(DateTime start) => new() { CalendarId = CalendarApp.NewCalendar.Id, Start = start, End = start.AddMinutes(S.NewLength), TimeZone = TimeZoneMap.Key(TimeZoneInfo.Local), Alerts = new List<int>(S.DefaultAlerts) };
    /// <summary>Puts what the line says into an event; what it doesn't mention stays.</summary>
    /// <param name="keepTime">A day alone keeps the event's own hours (it was made by clicking on one).</param>
    public static void Fill(CalEvent e, EventWordsResult r, bool keepTime = false)
    {
        e.Title = r.Title; if (r.Location is not null) e.Location = r.Location; if (r.Url is not null) e.Url = r.Url; if (r.RRule is not null) e.RRule = r.RRule; if (r.Calendar is { } name && CalendarApp.Writable.FirstOrDefault(c => c.Name == name) is { } into) e.CalendarId = into.Id;
        if (r.Start is { } s)
        {
            var length = e.AllDay ? TimeSpan.FromMinutes(S.NewLength) : e.End - e.Start;
            if (r.AllDay && !(keepTime && r.End == s.AddDays(1))) { if (!e.AllDay) e.Alerts = new List<int>(S.DefaultAllDayAlerts); e.AllDay = true; e.Start = s.Date; e.End = r.End ?? s.Date.AddDays(1); e.TimeZone = null; }
            else if (r.AllDay) { e.Start = s.Date + e.Start.TimeOfDay; e.End = e.Start + length; }
            else { if (e.AllDay) e.Alerts = new List<int>(S.DefaultAlerts); e.AllDay = false; e.TimeZone ??= TimeZoneMap.Key(TimeZoneInfo.Local); e.Start = s; e.End = r.End ?? s + length; }
        }
        if (r.Alert is { } a) e.Alerts = [a];
    }
}
