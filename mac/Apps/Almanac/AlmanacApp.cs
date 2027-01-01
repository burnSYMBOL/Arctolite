using Arctolite.Core.Apps.Almanac;
using Arctolite.Services;
using Arctolite.UI.Apps.Calendar;

namespace Arctolite.UI.Apps.Almanac;

/// <summary>Everything Arctolite Almanac saves (settings.json in its data folder).</summary>
public sealed class AlmanacSettings : IAppLookSettings
{
    public AppLook Look { get; set; } = AppLook.Auto;
    /// <summary>A place chosen in Almanac itself (null: none yet).</summary>
    public string? PlaceName { get; set; }
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public int Tab { get; set; }
    /// <summary>Distances in miles (null: by region).</summary>
    public bool? Miles { get; set; }
    /// <summary>Eclipse list filter: 0 all, 1 solar, 2 lunar, 3 visible from here.</summary>
    public int EclipseFilter { get; set; }
    /// <summary>The chosen place's time zone ("Europe/Paris"; null: this Mac's).</summary>
    public string? Zone { get; set; }
    /// <summary>Every place kept, the chosen one too.</summary>
    public List<SavedPlace> Places { get; set; } = [];
    /// <summary>What to be told about by itself, and when.</summary>
    public bool RemindFullMoons { get; set; }
    public bool RemindShowers { get; set; }
    public bool RemindEclipses { get; set; }
    public bool RemindPlanets { get; set; }
    public bool RemindDayBefore { get; set; }
    public int RemindMinute { get; set; } = 18 * 60;
    /// <summary>Single things asked for ("eclipse/2027-08-02").</summary>
    public List<string> Reminders { get; set; } = [];
    /// <summary>What the star map shows.</summary>
    public bool MapLines { get; set; } = true;
    public bool MapNames { get; set; } = true;
    public bool MapMilkyWay { get; set; } = true;
    public bool MapClusters { get; set; } = true;
    public bool MapGrid { get; set; }
    public bool MapGround { get; set; } = true;
    public bool MapRed { get; set; }
    /// <summary>Which events the Sky page lists: 0 all, else a <see cref="MomentKind"/> + 1.</summary>
    public int MomentFilter { get; set; }
}

/// <summary>A place somebody keeps.</summary>
public sealed class SavedPlace
{
    public string Name { get; set; } = "";
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public string? Zone { get; set; }
    public bool Same(double lat, double lon) => Math.Abs(Latitude - lat) < 0.01 && Math.Abs(Longitude - lon) < 0.01;
}

/// <summary>A place to compute for, and where it came from.</summary>
public sealed record AlmanacPlace(string Name, GeoPoint Point, string Source)
{
    /// <summary>Whose clock the times are on: the place's own when it's known, else this Mac's.</summary>
    public TimeZoneInfo Tz { get; init; } = TimeZoneInfo.Local;
}

/// <summary>
/// Arctolite Almanac: the Moon today (an accurate picture of the phase, rise and set, distance), the Sun's day with
/// every twilight, a month of moon phases, eclipses for decades ahead and whether you'll see them, seasons, full
/// moons, meteor showers and the planets tonight. Everything is computed on the Mac (Meeus' Astronomical Algorithms);
/// only finding a place by name uses the internet.
/// </summary>
public static class AlmanacApp
{
    public static ArctoliteAppInfo Info => ArctoliteApps.Get("almanac");

    static SharedFile<AlmanacSettings> File_ = new(Info, "settings.json");
    public static AlmanacSettings Settings => File_.Value;
    public static void Save() => File_.Save();
    /// <summary>Reads the file again next time.</summary>
    internal static void Forget() => File_ = new(Info, "settings.json");

    /// <summary>
    /// The place to use: the one chosen in Almanac, else null (the window asks).
    /// </summary>
    public static AlmanacPlace? Place()
    {
        var s = Settings;
        if (s.Latitude is { } lat && s.Longitude is { } lon) return new AlmanacPlace(s.PlaceName ?? "Chosen place", new GeoPoint(lat, lon), "Chosen in Almanac") { Tz = PlaceList.Zone(s.Zone) ?? TimeZoneInfo.Local };
        return null;
    }

    public static void SetPlace(string name, double lat, double lon, string? zone = null)
    {
        Kept(); // the place from before 1.2 is kept too
        if (Settings.Places.FirstOrDefault(p => p.Same(lat, lon)) is { } had) { had.Name = name; had.Zone = zone; }
        else Settings.Places.Add(new SavedPlace { Name = name, Latitude = lat, Longitude = lon, Zone = zone });
        Settings.Zone = zone;
        Settings.PlaceName = name;
        Settings.Latitude = lat;
        Settings.Longitude = lon;
        Save();
    }

    /// <summary>The kept places (a place chosen before there was a list is put into it).</summary>
    public static List<SavedPlace> Kept()
    {
        var s = Settings;
        if (s.Latitude is { } lat && s.Longitude is { } lon && !s.Places.Any(p => p.Same(lat, lon))) s.Places.Insert(0, new SavedPlace { Name = s.PlaceName ?? "Chosen place", Latitude = lat, Longitude = lon, Zone = s.Zone });
        return s.Places;
    }

    /// <summary>Takes a place out of the list; the chosen one gives way to the first that is left.</summary>
    public static void RemovePlace(SavedPlace p)
    {
        Kept().Remove(p); var s = Settings;
        if (s.Latitude is { } lat && s.Longitude is { } lon && p.Same(lat, lon))
        {
            var next = s.Places.FirstOrDefault(); s.PlaceName = next?.Name; s.Latitude = next?.Latitude; s.Longitude = next?.Longitude; s.Zone = next?.Zone;
        }
        Save();
    }


    public static bool Miles => Settings.Miles ?? !System.Globalization.RegionInfo.CurrentRegion.IsMetric;
}
