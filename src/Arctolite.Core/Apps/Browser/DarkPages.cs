namespace Arctolite.Core.Apps.Browser;

/// <summary>
/// Arctolite Browser's dark websites: its own (built-in) dark page mode — pages that offer a dark look use it — and the
/// real Dark Reader extension, which darkens every site. Never both at once: with Dark Reader on, the built-in mode
/// stands aside so pages aren't darkened twice. (No WPF here: unit-tested.)
/// </summary>
public static class DarkPages
{
    /// <summary>Dark Reader's id in the Chrome Web Store.</summary>
    public const string DarkReaderStoreId = "eimadpbcbfnmbkopoojfekhnkhdbieeh";

    /// <summary>Its toolbar panel (on/off, per-site switches and all its settings) inside the extension.</summary>
    public const string DarkReaderPopup = "ui/popup/index.html";

    /// <summary>
    /// Whether an installed extension is Dark Reader: its store id (when Arctolite installed it), the engine's id (the
    /// same when it carries the store key), or its name (installed from a file or another way).
    /// </summary>
    public static bool IsDarkReader(string? id, string? name, string? storeId = null) =>
        string.Equals(storeId, DarkReaderStoreId, StringComparison.OrdinalIgnoreCase)
        || string.Equals(id, DarkReaderStoreId, StringComparison.OrdinalIgnoreCase)
        || Normalize(name) == "darkreader";

    /// <summary>
    /// Whether a suggested extension (store id and name) is already installed: by store id, engine id or name, so a
    /// Dark Reader added another way isn't offered again.
    /// </summary>
    public static bool IsInstalled(string suggestedId, string suggestedName, IEnumerable<(string id, string name, string? storeId)> installed) =>
        installed.Any(i => string.Equals(i.storeId, suggestedId, StringComparison.OrdinalIgnoreCase)
            || string.Equals(i.id, suggestedId, StringComparison.OrdinalIgnoreCase)
            || Normalize(i.name) == Normalize(suggestedName) && Normalize(suggestedName).Length > 0);

    /// <summary>The built-in dark page mode is in effect: switched on, and no Dark Reader doing the darkening.</summary>
    public static bool BuiltInActive(bool darkPagesSetting, bool darkReaderOn) => darkPagesSetting && !darkReaderOn;

    /// <summary>
    /// The prefers-color-scheme pages are given: "dark" or "light" (the browser's look) while the built-in mode is in
    /// effect, null otherwise (sites choose for themselves).
    /// </summary>
    public static string? Scheme(bool darkPagesSetting, bool darkReaderOn, bool lookDark) =>
        !BuiltInActive(darkPagesSetting, darkReaderOn) ? null : lookDark ? "dark" : "light";

    /// <summary>
    /// The DevTools "Emulation.setEmulatedMedia" parameters that give an open page <paramref name="scheme"/> at once.
    /// The profile's preferred colour scheme alone only reaches pages loaded in a new renderer — an open page (and its
    /// reload, which keeps the renderer) stayed light until you went to another site. Null clears the override.
    /// </summary>
    public static string EmulatedMediaParams(string? scheme) => scheme is "dark" or "light"
        ? "{\"features\":[{\"name\":\"prefers-color-scheme\",\"value\":\"" + scheme + "\"}]}"
        : "{\"features\":[]}";

    /// <summary>The page a "Dark Reader settings" button opens: its options page if its manifest names one, else its panel.</summary>
    public static string SettingsPage(string? options, string? popup) =>
        (options is { Length: > 0 } o ? o : popup is { Length: > 0 } p ? p : DarkReaderPopup).TrimStart('/');

    static string Normalize(string? s) => new((s ?? "").Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
}
