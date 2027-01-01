using Arctolite.Core.Apps.Clock;
using Arctolite.Services;
using Arctolite.UI.Apps.Calendar;

namespace Arctolite.UI.Apps.Clock;

/// <summary>
/// Clock in the menu bar: while an alarm or a timer is set, closing the window leaves it there, and the time left of the
/// next timer stands beside its icon. The text changes once a second only while a timer has less than an hour to go and
/// the item is shown; above that once a minute; otherwise nothing runs.
/// </summary>
static class ClockStay
{
    static ClockData D => ClockApp.Data; static DispatcherTimer? _tick;
    /// <summary>For the checks: whether the text is kept moving.</summary>
    internal static bool Ticking => _tick is { IsEnabled: true };
    /// <summary>Something will ring.</summary>
    static bool Set => ClockApp.Alarms.Any(a => a.Next(DateTime.Now) is not null) || D.Snoozes.Count > 0 || D.Timers.Any(t => t.Running || t.Paused) || D.Intervals!.Any(p => p.Active);
    public static void Wire(ClockWindow w) { Linger.Wire(w, () => D.StayOpen && Set, () => Update(true), () => Update()); w.Closed += (_, _) => _tick?.Stop(); Update(); }

    public static void Update(bool hiding = false)
    {
        _tick?.Stop(); if (ClockApp.Window is null) return; bool hidden = hiding || Linger.Hidden; var utc = DateTime.UtcNow;
        if (hidden && !hiding && !(D.StayOpen && Set) && !ClockApp.Window.IsRinging) { StatusItem.Remove(); Linger.Done(); return; }
        double? left = D.Timers.Where(t => t.Running).Select(t => (double?)t.Remaining(utc)).Concat(D.Intervals!.Where(p => p.Running).Select(p => (double?)p.Now(utc).Left)).Min(); if (!D.MenuCountdown) left = null;
        if (!hidden && left is null) { if (StatusItem.Shown) StatusItem.Remove(); return; }
        StatusItem.Set("alarm", left is { } l ? Short(l) : null, Items()); if (left is not { } sec) return;
        if (_tick is null) { _tick = new DispatcherTimer(); _tick.Tick += (_, _) => Update(); }
        double unit = sec > 3600 ? 60 : 1, wait = sec % unit; _tick.Interval = TimeSpan.FromSeconds((wait < 0.002 ? unit : wait) + 0.01); _tick.Start(); // just after the shown number is over
    }
    internal static string Short(double seconds) => seconds > 3600 ? $"{(int)Math.Ceiling(seconds / 60) / 60} h {(int)Math.Ceiling(seconds / 60) % 60:00}" : seconds == 3600 ? "60:00" : ClockText.Countdown(seconds);

    static List<BarItem> Items()
    {
        var i = new List<BarItem>(); void Show(int tab) { ClockApp.Window?.SelectTab(tab); ClockApp.Window?.BringForward(); }
        foreach (var t in D.Timers.Where(t => t.Running || t.Paused).Take(8)) i.Add(new((t.Label.Length > 0 ? t.Label : ClockApp.Length(t.DurationSeconds)) + (t.Running ? "  ends " + TimeKit.Time(t.EndsUtc!.Value.ToLocalTime(), ClockApp.Use24h) : "  paused"), () => Show(3)));
        foreach (var p in D.Intervals!.Where(p => p.Active)) { var all = p.All(); int at = p.Now(DateTime.UtcNow).Index; i.Add(new(p.Name + (at >= 0 ? $"  {all[at].Name}, round {all[at].Round} of {p.Rounds}" : "") + (p.Running ? "" : "  paused"), () => Show(3))); }
        if (i.Count > 0) i.Add(new(D.Timers.Any(t => t.Running) || D.Intervals!.Any(p => p.Running) ? "Pause" : "Go On", () => ClockApp.Window?.PauseAll()));
        if (i.Count > 0) i.Add(new("-")); var now = DateTime.Now; var next = ClockApp.Alarms.Select(a => (a, t: D.Snoozes.TryGetValue(a.Id, out var s) ? s : a.Next(now))).Where(x => x.t is not null).OrderBy(x => x.t).Take(3).ToList();
        foreach (var (a, t) in next) i.Add(new($"{(a.Label.Length > 0 ? a.Label : "Alarm")}  {(t!.Value.Date == now.Date ? "" : t.Value.ToString("ddd ", System.Globalization.CultureInfo.CurrentCulture))}{TimeKit.Time(t.Value, ClockApp.Use24h)}", () => Show(1))); if (next.Count > 0) i.Add(new("-"));
        foreach (var m in new[] { 5, 10, 25 }) i.Add(new($"Start {m} Minutes", () => { var t = new CountdownTimer { DurationSeconds = m * 60 }; t.Start(DateTime.UtcNow); D.Timers.Add(t); ClockApp.Save(); ClockApp.Reschedule(); })); i.Add(new("-")); i.Add(new("Open Clock", () => ClockApp.Window?.BringForward())); return i;
    }
}
