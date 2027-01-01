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
    /// <summary>Exchange rates may be fetched (once a day, while currencies are on screen). Off until asked for.</summary>
    public bool OnlineRates { get; set; }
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

    // 1.2: the other pages of the window, and how they were left.
    public CalcPage Page { get; set; } = CalcPage.Keys;
    /// <summary>Numbers with thousands separators.</summary>
    public bool Separators { get; set; } = true;
    /// <summary>Answers rounded to so many decimals; null: as they are.</summary>
    public int? Places { get; set; }
    public bool OnTop { get; set; }
    /// <summary>The notepad: the sheet last open, and decimals of its answers (null: as many as needed).</summary>
    public string Sheet { get; set; } = "";
    public int? NotePlaces { get; set; }
    /// <summary>The programmer's page: bits, sign, base.</summary>
    public int WordSize { get; set; } = 64;
    public bool Signed { get; set; } = true;
    public int Radix { get; set; } = 10;
    public List<string> RpnStack { get; set; } = new();
    public List<string> Graphs { get; set; } = new();
    public bool GraphDegrees { get; set; }
    public int Tool { get; set; }
    /// <summary>What was last written in each box of the everyday tools.</summary>
    public Dictionary<string, string> Tools { get; set; } = new();

    // From any app: an icon in the menu bar, a shortcut. Both off until asked for.
    public bool MenuBar { get; set; }
    public bool QuickSum { get; set; }
    internal static readonly KeyCombo UsualKeys = new(8, 0x1800); // ⌃⌥C
    public int QuickKey { get; set; } = UsualKeys.Code;
    public int QuickMods { get; set; } = UsualKeys.Mods;
    public string QuickKeyName { get; set; } = "C";
}

/// <summary>One finished calculation on the history tape.</summary>
public sealed class HistoryItem
{
    public string Expression { get; set; } = "";
    /// <summary>The answer in plain invariant form (see CalcValue.ToString).</summary>
    public string Result { get; set; } = "0";
    public DateTime When { get; set; } = DateTime.Now;
    /// <summary>How the answer was written, when it isn't a plain number (hexadecimal and the like).</summary>
    public string? Shown { get; set; }
}

/// <summary>The cached exchange rates (rates.json): the service's answer and when it was downloaded.</summary>
public sealed class RatesCache
{
    public DateTimeOffset Fetched { get; set; }
    public string Json { get; set; } = "";
}

/// <summary>
/// Arctolite Calculator: the iPhone calculator for the Mac. Big round keys that grow with the window, a
/// scientific keypad when the window is wide, a history tape, and unit and currency conversion.
/// </summary>
public static class CalculatorApp
{
    public static ArctoliteAppInfo Info => ArctoliteApps.Get("calculator");
}
