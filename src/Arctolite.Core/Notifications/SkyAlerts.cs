using Arctolite.Core.Apps.Almanac;

namespace Arctolite.Core.Notifications;

/// <summary>One Almanac notification planned ahead (Windows rings it at <see cref="WhenLocal"/> even with Arctolite closed).</summary>
public sealed record SkyAlert(string Key, DateTime WhenLocal, string Title, string Body);

/// <summary>
/// Arctolite Almanac's notifications (opt-in): eclipses on the morning of the day, meteor shower peaks in the evening,
/// full and new moons in the evening of their day. Pure and unit-tested; the app hands them to Windows.
/// </summary>
public static class SkyAlerts
{
    public const int MorningHour = 8, EveningHour = 20;

    public static List<SkyAlert> Plan(DateTime nowUtc, TimeZoneInfo zone, int days = 45)
    {
        var list = new List<SkyAlert>();
        var end = nowUtc.AddDays(days);
        DateTime Local(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone);
        var nowLocal = Local(nowUtc);

        foreach (var e in Eclipses.Between(nowUtc, end))
        {
            var day = Local(e.GreatestUtc);
            var when = day.Date.AddHours(MorningHour);
            if (when > day) when = day.AddHours(-2); // an early-morning eclipse: two hours before
            list.Add(new SkyAlert("eclipse-" + e.GreatestUtc.ToString("yyyyMMddHH"), when, e.TypeName + " today",
                $"Greatest at {day:HH:mm}. It may not be visible from where you are: open Almanac for details."));
        }
        foreach (var (shower, peak, moon) in MeteorShowers.Upcoming(DateOnly.FromDateTime(nowLocal), zone))
        {
            var when = peak.ToDateTime(new TimeOnly(EveningHour, 0));
            if (when > nowLocal.AddDays(days)) continue;
            string sky = moon < 0.3 ? "Dark skies: a good night for it." : moon < 0.7 ? "Some moonlight tonight." : "A bright Moon will wash out the fainter ones.";
            list.Add(new SkyAlert("meteors-" + shower.Name + peak.Year, when, $"{shower.Name} peak tonight", $"Up to {shower.Zhr} meteors an hour. {sky}"));
        }
        foreach (var (phase, utc) in MoonInfo.PrincipalBetween(nowUtc, end))
        {
            if (phase is not (MoonPhase.FullMoon or MoonPhase.NewMoon)) continue;
            var local = Local(utc);
            var when = local.Date.AddHours(EveningHour);
            list.Add(new SkyAlert((phase == MoonPhase.FullMoon ? "full-" : "new-") + utc.ToString("yyyyMMdd"), when, MoonInfo.Name(phase) + " tonight",
                phase == MoonPhase.FullMoon ? $"Exactly full at {local:HH:mm}." : $"New at {local:HH:mm}: the darkest skies of the month."));
        }
        return list.Where(a => a.WhenLocal > nowLocal).OrderBy(a => a.WhenLocal).ToList();
    }
}
