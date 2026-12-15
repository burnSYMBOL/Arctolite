using Arctolite.Core.Tints;

namespace Arctolite.Core.Search;

/// <summary>A searchable control inside a custom Settings row (one not built from the Row/Section/Info helpers).</summary>
public sealed record SettingsExtra(string Title, string? Description = null, IReadOnlyList<string>? Keywords = null);

/// <summary>
/// The controls inside Settings' custom-built rows — the accent colour, accent animation and accent glow pickers
/// (UI/AccentUi.cs) — so Settings search finds them ("dock glow" → Glow on the dock). The pickers take their labels
/// from here, so what you see and what search finds can't drift apart. Registered as items inside their row: a result
/// scrolls to that row.
/// </summary>
public static class SettingsExtras
{
    public const string AccentColorRow = "Accent color";
    public const string AccentAnimationRow = "Accent animation";
    public const string AccentGlowRow = "Accent glow";

    // ───────── Accent glow (Settings › Appearance) ─────────

    public static readonly SettingsExtra GlowSwitch = new("Glow around accent buttons, switches and sliders",
        "Turns the accent glow on or off everywhere.", new[] { "accent glow on", "accent glow off", "halo", "shine" });
    public static readonly SettingsExtra IncludeAccent = new("Include accent colour",
        "Your accent joins the glow's colours, exactly as it is. Off: the glow is the AI island's own.", new[] { "accent in the glow", "glow colour", "glow color" });
    public static readonly SettingsExtra GlowOnTime = new("Glow on the time",
        "Round the time on Home's top bar (also in the clock's own settings).", new[] { "clock glow", "time glow", "top bar" });
    public static readonly SettingsExtra GlowOnWidgets = new("Glow on widgets",
        "Round every widget's card. Each widget can choose for itself too (touch and hold it › Accent glow).", new[] { "widget glow", "widget cards" });
    public static readonly SettingsExtra GlowOnWindowBar = new("Glow on the window bar",
        "Round the window you used last in Home's window bar.", new[] { "active window", "taskbar glow", "window bar glow" });
    public static readonly SettingsExtra GlowOnDock = new("Glow on the dock",
        "Round the dock at the bottom of Home.", new[] { "dock glow" });

    public static readonly SettingsExtra GlowPauseOnSaver = new("Pause glow animation in battery saver",
        "While Windows' battery saver or energy saver is on, the glow stays but stops turning.", new[] { "energy saver", "battery saver glow", "glow battery" });

    public static readonly SettingsExtra CalmBusyScreens = new("Calm busy screens",
        "While a screen shows many glowing controls at once (a settings menu), the accent and glows hold still while it's open. Colours stay the same; it stops the lag.", new[] { "lag", "choppy", "slow menus", "glow lag", "smooth" });

    public static readonly SettingsExtra StillMotion = new("Keep the accent and glow still",
        "The accent gradient and every glow keep their colours but never move. The smoothest choice for slower PCs.", new[] { "stop glow animation", "still glow", "no animation", "reduce lag", "performance" });

    /// <summary>The glow's on/off places (and the accent in it): one switch each in the Accent glow row.</summary>
    public static readonly IReadOnlyList<SettingsExtra> GlowSwitches = new[] { IncludeAccent, GlowOnTime, GlowOnWidgets, GlowOnWindowBar, GlowOnDock, GlowPauseOnSaver, CalmBusyScreens, StillMotion };

    public static readonly SettingsExtra GlowColours = new("Glow colours",
        "The glow's colourway: " + string.Join(", ", AccentGlowLogic.Choices.Select(c => c.Name)) + " (2–5 colours of your own).",
        AccentGlowLogic.Choices.Select(c => c.Name).Concat(new[] { "glow colors", "glow palette" }).ToArray());
    public static readonly SettingsExtra GlowStrength = new("Glow strength", "Subtle, Normal or Strong.", new[] { "subtle", "strong", "brightness of the glow" });
    public static readonly SettingsExtra GlowSpeed = new("Glow speed", "How fast the glow turns.", new[] { "glow animation speed", "turning speed" });

    /// <summary>Everything inside the Accent glow row.</summary>
    public static readonly IReadOnlyList<SettingsExtra> AccentGlow =
        new[] { GlowSwitch, GlowColours }.Concat(GlowSwitches).Concat(new[] { GlowStrength, GlowSpeed }).ToArray();

    // ───────── Accent colour and animation ─────────

    public static readonly IReadOnlyList<SettingsExtra> AccentColor = new[]
    {
        new SettingsExtra("Black accent", "The default accent.", new[] { "black", "default accent" }),
        new SettingsExtra("Arctolite blue", null, new[] { "blue accent" }),
        new SettingsExtra("Windows accent colour", "Follow the accent colour set in Windows.", new[] { "system accent", "windows accent color" }),
        new SettingsExtra("Accent swatches", "Orange, green, blue, indigo, purple and pink.", new[] { "orange", "green", "blue", "purple", "pink", "accent colour", "accent color" }),
        new SettingsExtra("Any colour…", "A colour picker: square, hue, red, green and blue, or a hex code.", new[] { "colour picker", "color picker", "custom colour", "custom color", "hex", "rgb" }),
    };

    static readonly string[] AnimationNames = { "Solid", "Rainbow", "Wave", "Pulse", "Breathe", "Aurora", "Shimmer", "Heartbeat", "Candle", "Gemini", "Sunset", "Ocean" };
    static readonly string[] PaletteNames = { "My accent", "Gemini", "Aurora", "Sunset", "Ocean", "Neon", "Forest", "Candy", "Fire", "Ice", "Pastel", "Custom" };

    public static readonly IReadOnlyList<SettingsExtra> AccentAnimation = new[]
    {
        new SettingsExtra("Accent animation style", string.Join(", ", AnimationNames) + ".", AnimationNames.Concat(new[] { "animated accent", "accent colour animation", "moving colour" }).ToArray()),
        new SettingsExtra("Accent animation colours", "The colours the accent moves through: " + string.Join(", ", PaletteNames) + ".", PaletteNames.Concat(new[] { "palette", "accent palette", "accent colors" }).ToArray()),
        new SettingsExtra("Accent animation speed", "How fast the accent moves.", new[] { "animation speed" }),
    };

    /// <summary>Adds <paramref name="items"/> to the index as items inside the row <paramref name="parent"/>.</summary>
    public static void AddTo(SettingsSearch.Builder builder, string parent, IEnumerable<SettingsExtra> items)
    {
        foreach (var x in items) builder.Add(x.Title, x.Description, SettingsEntryKind.SheetItem, parent, x.Keywords);
    }
}
