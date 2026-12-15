using static Arctolite.Core.Apps.Almanac.AstroMath;

namespace Arctolite.Core.Apps.Almanac;

/// <summary>
/// Everything the Almanac's Today page (and a launcher widget) shows for a day at a place. Times are UTC; convert
/// with <see cref="LocalDay.ToLocal"/>.
/// </summary>
public sealed record AlmanacTodayCard(
    DateOnly Date, DateTime NowUtc, MoonState Moon, MoonDay MoonDay, SunDay SunDay,
    DateTime NextNewMoon, DateTime NextFirstQuarter, DateTime NextFullMoon, DateTime NextLastQuarter,
    (DateTime Utc, double DistanceKm) NextPerigee, (DateTime Utc, double DistanceKm) NextApogee, string DistanceNote)
{
    /// <summary>A one-line summary: "Waning Gibbous · 82% lit · sunset 16:51".</summary>
    public string Summary(TimeZoneInfo tz, Func<DateTime, string> time) =>
        $"{Moon.PhaseName} · {Moon.Illumination * 100:0}% lit" + (SunDay.Sunset is { } s ? " · sunset " + time(LocalDay.ToLocal(s, tz)) : "");
}

public static class AlmanacToday
{
    /// <summary>
    /// The Today card for <paramref name="nowUtc"/> at a place (pure: the launcher's widgets can call it). The moon
    /// state is for this moment; rise/set times for the local day in <paramref name="tz"/>.
    /// </summary>
    public static AlmanacTodayCard Card(DateTime nowUtc, GeoPoint at, TimeZoneInfo tz)
    {
        nowUtc = Utc(nowUtc);
        var date = LocalDay.DateOf(nowUtc, tz);
        var moon = MoonInfo.At(nowUtc, at);
        var perigee = MoonInfo.NextApsis(nowUtc, perigee: true);
        var apogee = MoonInfo.NextApsis(nowUtc, perigee: false);
        return new AlmanacTodayCard(date, nowUtc, moon, MoonInfo.Day(date, at, tz), SunTimes.Day(date, at, tz),
            MoonInfo.Next(MoonPhase.NewMoon, nowUtc), MoonInfo.Next(MoonPhase.FirstQuarter, nowUtc),
            MoonInfo.Next(MoonPhase.FullMoon, nowUtc), MoonInfo.Next(MoonPhase.LastQuarter, nowUtc),
            perigee, apogee, DistanceNote(moon.DistanceKm, nowUtc, perigee.Utc, apogee.Utc));
    }

    /// <summary>"Near perigee (closest)", "Near apogee (farthest)", "Moving closer", "Moving away".</summary>
    public static string DistanceNote(double km, DateTime nowUtc, DateTime nextPerigee, DateTime nextApogee)
    {
        if ((nextPerigee - nowUtc).TotalDays < 1.5 || km < 365000) return "Near perigee: about as close as it gets";
        if ((nextApogee - nowUtc).TotalDays < 1.5 || km > 403000) return "Near apogee: about as far as it gets";
        return nextPerigee < nextApogee ? "Getting closer (perigee next)" : "Moving away (apogee next)";
    }
}

/// <summary>The outline of the Moon's lit part, for drawing (no WPF: points only).</summary>
public static class MoonShape
{
    /// <summary>
    /// The lit region of a disc of radius 1 centred on (0,0), as a closed polygon in screen coordinates (x right,
    /// y down). <paramref name="illumination"/> is the lit fraction (0–1), <paramref name="screenAngle"/> the bright
    /// limb's direction in degrees counter-clockwise from straight up (<see cref="MoonState.ScreenAngle"/>).
    /// The region is the bright half-disc plus or minus the half-ellipse of the terminator.
    /// </summary>
    public static List<(double X, double Y)> LitOutline(double illumination, double screenAngle, int segments = 64)
    {
        illumination = Math.Clamp(illumination, 0, 1);
        // Terminator half-width: +1 (new: hugging the bright limb) … 0 (quarter) … −1 (full: the far limb).
        double k = 1 - 2 * illumination;
        var pts = new List<(double, double)>(segments * 2 + 2);
        // In the moon's own frame the bright limb points to +x: the limb from top (−y) round the right to bottom.
        for (int i = 0; i <= segments; i++)
        {
            double a = -Math.PI / 2 + Math.PI * i / segments;
            pts.Add((Math.Cos(a), Math.Sin(a)));
        }
        // Back along the terminator, bottom to top: x = k·cos.
        for (int i = segments; i >= 0; i--)
        {
            double a = -Math.PI / 2 + Math.PI * i / segments;
            pts.Add((k * Math.Cos(a), Math.Sin(a)));
        }
        // The moon frame's +x (bright limb) goes to the screen direction θ counter-clockwise from up: (−sin θ, −cos θ)
        // with y down; its +y goes to the perpendicular, so the shape isn't mirrored.
        double bx = -Math.Sin(screenAngle * Rad), by = -Math.Cos(screenAngle * Rad);
        double px = -by, py = bx;
        return pts.Select(p => (p.Item1 * bx + p.Item2 * px, p.Item1 * by + p.Item2 * py)).ToList();
    }

    /// <summary>
    /// The bright limb's direction for a small calendar moon: on the right while waxing as seen from the north (on
    /// the left from the south), the other side while waning.
    /// </summary>
    public static double CalendarAngle(bool waxing, bool southern) => waxing ^ southern ? 270 : 90;

    /// <summary>The area of a polygon (shoelace).</summary>
    public static double Area(IReadOnlyList<(double X, double Y)> pts)
    {
        double a = 0;
        for (int i = 0; i < pts.Count; i++)
        {
            var (x1, y1) = pts[i];
            var (x2, y2) = pts[(i + 1) % pts.Count];
            a += x1 * y2 - x2 * y1;
        }
        return Math.Abs(a) / 2;
    }
}
