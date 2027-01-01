using System.Globalization;
using Arctolite.Core.Apps.Almanac;
using Arctolite.Core.Apps.Calendar;
using Arctolite.Services;
using Arctolite.UI.Apps.Calendar;

namespace Arctolite.UI.Apps.Almanac;

public enum MomentKind { Moon, Shower, Eclipse, Planet, Season }

/// <summary>Something in the sky with a date: a full moon, a meteor shower's peak, an eclipse, a planet's best night, a season's start.</summary>
public sealed record Moment(string Id, MomentKind Kind, DateTime Utc, string Title, string Text)
{
    /// <summary>When it ends (eclipses).</summary>
    public DateTime? EndUtc { get; init; }
    /// <summary>It belongs to a day, not to a minute.</summary>
    public bool AllDay { get; init; }
    /// <summary>Whether it can be seen from the place.</summary>
    public bool Here { get; init; } = true;
    /// <summary>What to look for on the star map, and when it's best seen.</summary>
    public string? Look { get; init; }
    public DateTime? LookUtc { get; init; }
}

/// <summary>What is coming in the sky, as calendar entries (.ics) and as notifications that macOS keeps (Almanac needn't be open).</summary>
public static class Moments
{
    /// <summary>Everything from a moment on, in time order. Takes a moment itself: call it off the UI thread.</summary>
    public static List<Moment> Between(AlmanacPlace place, DateTime from, DateTime to)
    {
        var tz = place.Tz; var at = place.Point; bool south = at.Latitude < 0; var l = new List<Moment>();
        string Day(DateTime u) => LocalDay.ToLocal(u, tz).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture); string Time(DateTime u) => TimeKit.Time(LocalDay.ToLocal(u, tz));
        DateTime Evening(DateOnly d, double hour = 21) => LocalDay.StartOf(d, tz).AddHours(hour);
        foreach (var f in MoonInfo.FullMoons(from, to, tz))
        {
            var more = new List<string>(); if (f.Supermoon) more.Add("a supermoon, closer and a little bigger than usual"); if (f.Micromoon) more.Add("a micromoon, farther and a little smaller than usual"); if (f.BlueMoon is { } b) more.Add(b);
            l.Add(new Moment("moon/" + Day(f.Utc), MomentKind.Moon, f.Utc, f.TraditionalName is { } n ? "Full moon: " + n : f.BlueMoon is not null ? "Full moon: Blue Moon" : "Full moon", $"Exactly full at {Time(f.Utc)}" + (more.Count > 0 ? ": " + string.Join("; ", more) : "") + ". It rises around sunset and is up all night.") { Look = "Moon", LookUtc = Evening(DateOnly.FromDateTime(LocalDay.ToLocal(f.Utc, tz)), 22) });
        }
        // A whole day either side: a peak belongs to a date, and today's hasn't passed.
        foreach (var (s, peak, light) in MeteorShowers.Upcoming(LocalDay.DateOf(from, tz), tz))
        {
            var night = Evening(peak, 23); if (night > to) continue; bool seen = south ? s.RadiantDec < 40 : s.RadiantDec > -30;
            l.Add(new Moment($"shower/{s.Name}/{peak:yyyy-MM-dd}", MomentKind.Shower, LocalDay.StartOf(peak, tz), s.Name, $"The best night for these meteors: up to {s.Zhr} an hour under a dark sky, best seen from: {s.BestFrom}. They seem to come from {s.Radiant}. The Moon is {light * 100:0}% lit{(light > 0.6 ? ", so the fainter ones are lost" : "")}." + (seen ? "" : $" Low or not visible from {place.Name}.")) { AllDay = true, Here = seen, Look = s.Radiant, LookUtc = LocalDay.StartOf(peak, tz).AddHours(26) });
        }
        foreach (var e in Eclipses.Between(from.AddHours(-6), to))
        {
            var id = "eclipse/" + e.GreatestUtc.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (e.Kind == EclipseKind.Lunar)
            {
                var (v, alt) = Eclipses.LunarVisibility(e, at); var half = e.Type == EclipseType.Penumbral ? e.PenumbralSemiDuration : e.PartialSemiDuration; if (e.GreatestUtc + half < from) continue;
                l.Add(new Moment(id, MomentKind.Eclipse, e.GreatestUtc - half, e.TypeName, $"From {Time(e.GreatestUtc - half)} to {Time(e.GreatestUtc + half)}, deepest at {Time(e.GreatestUtc)}. " + v switch { Eclipses.Visibility.Yes => $"All of it can be seen from {place.Name}, the Moon {alt:0}° up at its deepest.", Eclipses.Visibility.Partly => $"Partly visible from {place.Name}: the Moon rises or sets during it.", _ => $"Not visible from {place.Name}: the Moon is below the horizon." }) { EndUtc = e.GreatestUtc + half, Here = v != Eclipses.Visibility.No, Look = "Moon", LookUtc = e.GreatestUtc });
            }
            else
            {
                var s = Eclipses.SolarFromPlace(e, at); var (a, z) = s is { Visible: true, StartUtc: { } s0, EndUtc: { } e0 } ? (s0, e0) : (e.GreatestUtc.AddHours(-1), e.GreatestUtc.AddHours(1)); if (z < from) continue;
                l.Add(new Moment(id, MomentKind.Eclipse, a, e.TypeName, s.Visible ? $"From {place.Name}: {Time(a)} to {Time(z)}, {s.Obscuration * 100:0}% of the Sun covered at {(s.MaxUtc is { } m ? Time(m) : "its deepest")}. Never look at the Sun without proper eclipse glasses." : $"Not visible from {place.Name}." + (e.Nasa is { } n ? " Seen from: " + n.Regions + "." : "")) { EndUtc = z, Here = s.Visible, Look = "Sun", LookUtc = s.MaxUtc ?? e.GreatestUtc });
            }
        }
        foreach (var p in Planets.Events(from, to))
        {
            var night = LocalDay.DateOf(p.Utc, tz); bool morning = p.Kind == Planets.EventKind.GreatestWestern || p.Kind == Planets.EventKind.PlanetConjunction && !Planets.Detail(p.Planet, p.Utc).East, lost = p.Kind is Planets.EventKind.Conjunction or Planets.EventKind.InferiorConjunction or Planets.EventKind.SuperiorConjunction;
            var sun = SunTimes.Day(night, at, tz); var look = morning ? sun.CivilDawn ?? Evening(night, 6) : p.Kind == Planets.EventKind.Opposition ? Evening(night, 23) : sun.CivilDusk ?? Evening(night, 19);
            l.Add(new Moment($"planet/{p.Kind}/{p.Planet}/{p.Other}/{Day(p.Utc)}", MomentKind.Planet, LocalDay.StartOf(night, tz), Say(p), p.Description + (p.Kind == Planets.EventKind.PlanetConjunction ? morning ? " In the morning, before sunrise." : " In the evening, after sunset." : "")) { AllDay = true, Here = !lost, Look = p.Planet.ToString(), LookUtc = look });
        }
        foreach (var (e, t) in Seasons.Between(from, to)) l.Add(new Moment("season/" + Day(t), MomentKind.Season, t, Seasons.Name(e, south), $"At {Time(t)}.") { Look = "Sun", LookUtc = t });
        return l.OrderBy(m => m.Utc).ToList();
    }

    /// <summary>The same events as Core names them, in ordinary words.</summary>
    static string Say(Planets.SkyEvent e) => e.Kind switch
    {
        Planets.EventKind.Opposition => $"{e.Planet} at its best (opposition)", Planets.EventKind.GreatestEastern => $"{e.Planet} highest in the evening", Planets.EventKind.GreatestWestern => $"{e.Planet} highest in the morning",
        Planets.EventKind.PlanetConjunction => $"{e.Planet} and {e.Other} close together ({e.Separation:0.0}°)", _ => $"{e.Planet} lost in the Sun’s glare",
    };

    public static string When(Moment m, TimeZoneInfo tz, string day = "ddd d MMM yyyy") => LocalDay.ToLocal(m.Utc, tz) is var t && m.AllDay ? t.ToString(day, CultureInfo.CurrentCulture) : t.ToString(day, CultureInfo.CurrentCulture) + ", " + TimeKit.Time(t);

    // ───────── calendar files ─────────

    public static string Ics(IEnumerable<Moment> moments, AlmanacPlace place)
    {
        return IcsWriter.Write(moments.Select(m =>
        {
            var day = LocalDay.ToLocal(m.Utc, place.Tz).Date;
            var e = new CalEvent { Uid = "almanac-" + string.Concat(m.Id.Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-')) + "@arctolite", Title = m.Title, Notes = m.Text, AllDay = m.AllDay };
            if (m.AllDay) { e.Start = day; e.End = day.AddDays(1); } else { e.Start = Whole(m.Utc); e.End = Whole(m.EndUtc ?? m.Utc.AddMinutes(30)); e.TimeZone = "UTC"; }
            return e;
        }), "Almanac");
        static DateTime Whole(DateTime t) => new(t.Year, t.Month, t.Day, t.Hour, t.Minute, 0);
    }

    /// <summary>Hands a file to the calendar app, which asks where it goes. True when the file could be written.</summary>
    public static bool AddToCalendar(IReadOnlyList<Moment> moments, AlmanacPlace place, string name)
    {
        try
        {
            var dir = Path.Combine(AppHost.DataDir(AlmanacApp.Info), "For Calendar"); Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, string.Concat(name.Split(Path.GetInvalidFileNameChars())).Replace(":", "").Trim() + ".ics"); File.WriteAllText(path, Ics(moments, place)); LastFile = path; Mac.OpenFile(path); return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("For Calendar: " + e.Message); return false; }
    }
    /// <summary>The file handed over last (the checks read it).</summary>
    internal static string? LastFile { get; private set; }

    // ───────── reminders ─────────

    static AlmanacSettings S => AlmanacApp.Settings;
    public static bool Wanted(Moment m) => S.Reminders.Contains(m.Id) || ByItself(m);
    public static bool ByItself(Moment m) => m.Here && m.Kind switch { MomentKind.Moon => S.RemindFullMoons, MomentKind.Shower => S.RemindShowers, MomentKind.Eclipse => S.RemindEclipses, MomentKind.Planet => S.RemindPlanets, _ => false };
    public static bool Any => S.RemindFullMoons || S.RemindShowers || S.RemindEclipses || S.RemindPlanets || S.Reminders.Count > 0;

    /// <summary>When to tell about it: that day (or the day before) at the chosen time, and always before it begins.</summary>
    public static DateTime TellUtc(Moment m, TimeZoneInfo tz)
    {
        var day = LocalDay.DateOf(m.Utc, tz); if (S.RemindDayBefore) day = day.AddDays(-1);
        var t = LocalDay.StartOf(day, tz).AddMinutes(S.RemindMinute); while (m.Kind is MomentKind.Eclipse or MomentKind.Season && t >= m.Utc) { day = day.AddDays(-1); t = LocalDay.StartOf(day, tz).AddMinutes(S.RemindMinute); }
        return t;
    }

    public static List<Notice> Told(IEnumerable<Moment> moments, AlmanacPlace place)
    {
        var l = new List<Notice>(); var now = DateTime.UtcNow;
        foreach (var m in moments.Where(Wanted))
        {
            var t = TellUtc(m, place.Tz); if (t > now) l.Add(new Notice(m.Id, t.ToLocalTime(), m.Title, When(m, place.Tz, "ddd d MMM") + ". " + m.Text) { Moment = true });
            if (m.Kind == MomentKind.Eclipse && m.Here && m.Utc.AddHours(-1) is var h && h > now && (h - t).Duration() > TimeSpan.FromMinutes(30)) l.Add(new Notice(m.Id + "/hour", h.ToLocalTime(), m.Title + " in an hour", m.Text) { Moment = true });
        }
        return l;
    }

    static int _turn;
    /// <summary>Gives macOS the reminders for the coming year (worked out off the UI thread). Nothing is asked of macOS while none is wanted.</summary>
    public static async Task Arrange(bool ask = false)
    {
        int turn = ++_turn; if (!Any || AlmanacApp.Place() is not { } place) { if (Notices.Placed.Count > 0 || ask) Notices.Set([]); return; }
        var now = DateTime.UtcNow; var all = await Task.Run(() => Between(place, now, now.AddYears(1))); if (turn != _turn) return;
        // What is over is forgotten; a place change can move a date, so only old ones go.
        var today = now.AddDays(-2).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture); if (S.Reminders.RemoveAll(id => string.CompareOrdinal(id[(id.LastIndexOf('/') + 1)..], today) < 0) > 0) AlmanacApp.Save();
        var l = Told(all, place); Notices.Set(l); if (ask && l.Count > 0) Notices.AskOnce();
    }
}
