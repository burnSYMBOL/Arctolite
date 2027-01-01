using Arctolite.Core.Apps.Calculator;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Calculator;

/// <summary>Which keypad to show: scientific when the window is wide enough (Auto), or always one of them.</summary>
public enum CalcLayout { Auto, Basic, Scientific }

/// <summary>Arctolite Calculator's settings (settings.json in its data folder).</summary>
public sealed class CalculatorSettings : IAppLookSettings
{
    public AppLook Look { get; set; } = AppLook.Auto;
    public CalcLayout Layout { get; set; } = CalcLayout.Auto;
    public bool Radians { get; set; }
    public bool ShowHistory { get; set; }
    /// <summary>True: the window opens in unit and currency conversion.</summary>
    public bool Converter { get; set; }
    public string Category { get; set; } = "length";
    /// <summary>The last "from" and "to" unit of each category.</summary>
    public Dictionary<string, string[]> Pairs { get; set; } = new();
    /// <summary>The memory (m+, m−), kept between sessions.</summary>
    public string? Memory { get; set; }
    /// <summary>
    /// 3.15: the operator keys' colour. Orange (iOS) by default; 3.3 – 3.14 always used the accent and had no setting,
    /// so their settings files (no KeyColour) read as Orange: the one-time move to the new default.
    /// </summary>
    public CalcKeyColour KeyColour { get; set; } = CalcKeyPaint.Default;
    /// <summary>The custom operator key colour (#AARRGGBB), used when <see cref="KeyColour"/> is Custom.</summary>
    public string? KeyCustomColour { get; set; }
    /// <summary>Colours picked lately in the button colour picker.</summary>
    public List<string> RecentKeyColours { get; set; } = new();
}

/// <summary>One finished calculation on the history tape.</summary>
public sealed class HistoryItem
{
    public string Expression { get; set; } = "";
    /// <summary>The answer in plain invariant form (see CalcValue.ToString).</summary>
    public string Result { get; set; } = "0";
    public DateTime When { get; set; } = DateTime.Now;
}

/// <summary>The cached exchange rates (rates.json): the service's answer and when it was downloaded.</summary>
public sealed class RatesCache
{
    public DateTimeOffset Fetched { get; set; }
    public string Json { get; set; } = "";
}

/// <summary>
/// Arctolite Calculator: the iPhone calculator for Windows touch screens. Big round keys that grow with the window, a
/// scientific keypad when the window is wide, a history tape, and unit and currency conversion.
/// </summary>
public static class CalculatorApp
{
    public static ArctoliteAppInfo Info => ArctoliteApps.Get("calculator");

    /// <summary>Opens a window (inside Arctolite). The argument is unused.</summary>
    public static void Open(string? arg)
    {
        var w = new CalculatorWindow();
        w.Show();
        w.Activate();
    }
}
