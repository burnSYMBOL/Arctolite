namespace Arctolite.Core.Settings;

/// <summary>The Charging widget's own choices (3.19, per widget): which lines it shows. Null on the item = all on.</summary>
public sealed class ChargingWidgetOptions
{
    /// <summary>The wattage (charger estimate, battery charge rate or drain, labelled by what it measures).</summary>
    public bool ShowWatts { get; set; } = true;
    /// <summary>"Full in 1 h 12 min" / "3 h left".</summary>
    public bool ShowTime { get; set; } = true;
    /// <summary>The charge level.</summary>
    public bool ShowPercent { get; set; } = true;
    /// <summary>A sparkline of the last 15 minutes of watts (wide size only).</summary>
    public bool ShowGraph { get; set; } = true;
}
