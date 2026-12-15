using System.Windows;
using Arctolite.Core.Apps.Almanac;
using Arctolite.Services;
using Arctolite.UI.Apps.AI.Suite;
using Arctolite.UI.Apps.Calendar;

namespace Arctolite.UI.Apps.Almanac;

/// <summary>Everything Arctolite Almanac saves (settings.json in its data folder).</summary>
public sealed class AlmanacSettings : IAppLookSettings
{
    public AppLook Look { get; set; } = AppLook.Auto;
    /// <summary>A place chosen in Almanac itself (null: Arctolite Weather's place).</summary>
    public string? PlaceName { get; set; }
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public int Tab { get; set; }
    /// <summary>Distances in miles (null: by region).</summary>
    public bool? Miles { get; set; }
    /// <summary>Eclipse list filter: 0 all, 1 solar, 2 lunar, 3 visible from here.</summary>
    public int EclipseFilter { get; set; }
}

/// <summary>A place to compute for, and where it came from.</summary>
public sealed record AlmanacPlace(string Name, GeoPoint Point, string Source);

/// <summary>
/// Arctolite Almanac: the Moon today (an accurate picture of the phase, rise and set, distance), the Sun's day with
/// every twilight, a month of moon phases, eclipses for decades ahead and whether you'll see them, seasons, full
/// moons, meteor showers and the planets tonight. Everything is computed on the PC (Meeus' Astronomical Algorithms);
/// only finding a place by name uses the internet.
/// </summary>
public static class AlmanacApp
{
    public static ArctoliteAppInfo Info => ArctoliteApps.Get("almanac");

    static readonly SharedFile<AlmanacSettings> File_ = new(Info, "settings.json");
    public static AlmanacSettings Settings => File_.Value;
    public static void Save() => File_.Save();

    static readonly List<AlmanacWindow> Windows = new();

    /// <summary>Opens a window (or brings one forward). The argument may be "today", "calendar", "eclipses" or "sky".</summary>
    public static void Open(string? arg)
    {
        File_.Refresh();
        int? tab = arg?.Trim().ToLowerInvariant() switch
        {
            "today" or "moon" => 0, "calendar" => 1, "eclipses" or "eclipse" => 2, "sky" or "planets" => 3, _ => null,
        };
        if (Windows.LastOrDefault() is { } open)
        {
            if (tab is { } t) open.SelectTab(t);
            if (open.WindowState == WindowState.Minimized) open.WindowState = WindowState.Normal;
            open.Activate();
            return;
        }
        var w = new AlmanacWindow(tab ?? Settings.Tab);
        Windows.Add(w);
        w.Closed += (_, _) => Windows.Remove(w);
        w.Show();
        w.Activate();
    }

    /// <summary>
    /// The place to use: the one chosen in Almanac, else Arctolite Weather's (its current location when it uses one,
    /// else its first city), else null (the window asks).
    /// </summary>
    public static AlmanacPlace? Place()
    {
        var s = Settings;
        if (s.Latitude is { } lat && s.Longitude is { } lon) return new AlmanacPlace(s.PlaceName ?? "Chosen place", new GeoPoint(lat, lon), "Chosen in Almanac");
        try
        {
            if (SuiteData.Default.WeatherPlaces().FirstOrDefault() is { } w)
                return new AlmanacPlace(w.Name.Length > 0 ? w.Name : "My Location", new GeoPoint(w.Latitude, w.Longitude), "From Arctolite Weather");
        }
        catch (Exception ex) { Log.Warn("Almanac: Weather's places: " + ex.Message); }
        return null;
    }

    public static void SetPlace(string name, double lat, double lon)
    {
        Settings.PlaceName = name;
        Settings.Latitude = lat;
        Settings.Longitude = lon;
        Save();
    }

    /// <summary>Back to following Arctolite Weather's place.</summary>
    public static void UseWeatherPlace()
    {
        Settings.PlaceName = null;
        Settings.Latitude = Settings.Longitude = null;
        Save();
    }

    public static bool Miles => Settings.Miles ?? !System.Globalization.RegionInfo.CurrentRegion.IsMetric;
}
