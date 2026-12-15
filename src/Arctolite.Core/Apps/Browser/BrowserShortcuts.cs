namespace Arctolite.Core.Apps.Browser;

/// <summary>
/// Chrome's keyboard shortcuts that Arctolite Browser's page features answer (tabs and downloads have their own
/// handlers, listed in <see cref="Elsewhere"/> for the help sheet). Keys are WPF key names ("R", "F5", "OemPlus", "Add", "D0", "Left"…) so the table is tested without WPF
/// and the window just looks the action up. One table, also shown in the help sheet.
/// </summary>
public static class BrowserShortcuts
{
    [Flags] public enum Mods { None = 0, Ctrl = 1, Shift = 2, Alt = 4 }

    public sealed record Shortcut(string Action, Mods Mods, string Key, string Label);

    public static readonly IReadOnlyList<Shortcut> All = new Shortcut[]
    {
        new("reload", Mods.None, "F5", "F5"),
        new("reload", Mods.Ctrl, "R", "Ctrl+R"),
        new("hardReload", Mods.Ctrl | Mods.Shift, "R", "Ctrl+Shift+R"),
        new("hardReload", Mods.Ctrl, "F5", "Ctrl+F5"),
        new("hardReload", Mods.Shift, "F5", "Shift+F5"),
        new("stop", Mods.None, "Escape", "Esc"),
        new("back", Mods.Alt, "Left", "Alt+Left"),
        new("forward", Mods.Alt, "Right", "Alt+Right"),
        new("back", Mods.None, "BrowserBack", "Back key"),
        new("forward", Mods.None, "BrowserForward", "Forward key"),
        new("home", Mods.Alt, "Home", "Alt+Home"),
        new("address", Mods.Ctrl, "L", "Ctrl+L"),
        new("address", Mods.Alt, "D", "Alt+D"),
        new("address", Mods.None, "F6", "F6"),
        new("search", Mods.Ctrl, "K", "Ctrl+K"),
        new("search", Mods.Ctrl, "E", "Ctrl+E"),
        new("bookmark", Mods.Ctrl, "D", "Ctrl+D"),
        new("bookmarksBar", Mods.Ctrl | Mods.Shift, "B", "Ctrl+Shift+B"),
        new("bookmarkManager", Mods.Ctrl | Mods.Shift, "O", "Ctrl+Shift+O"),
        new("history", Mods.Ctrl, "H", "Ctrl+H"),
        new("clearData", Mods.Ctrl | Mods.Shift, "Delete", "Ctrl+Shift+Del"),
        new("newWindow", Mods.Ctrl, "N", "Ctrl+N"),
        new("print", Mods.Ctrl, "P", "Ctrl+P"),
        new("save", Mods.Ctrl, "S", "Ctrl+S"),
        new("viewSource", Mods.Ctrl, "U", "Ctrl+U"),
        new("devTools", Mods.None, "F12", "F12"),
        new("devTools", Mods.Ctrl | Mods.Shift, "I", "Ctrl+Shift+I"),
        new("devToolsConsole", Mods.Ctrl | Mods.Shift, "J", "Ctrl+Shift+J"),
        new("zoomIn", Mods.Ctrl, "OemPlus", "Ctrl +"),
        new("zoomIn", Mods.Ctrl | Mods.Shift, "OemPlus", "Ctrl +"),
        new("zoomIn", Mods.Ctrl, "Add", "Ctrl +"),
        new("zoomOut", Mods.Ctrl, "OemMinus", "Ctrl −"),
        new("zoomOut", Mods.Ctrl, "Subtract", "Ctrl −"),
        new("zoomReset", Mods.Ctrl, "D0", "Ctrl+0"),
        new("zoomReset", Mods.Ctrl, "NumPad0", "Ctrl+0"),
        new("reader", Mods.None, "F9", "F9"),
        new("reader", Mods.Ctrl | Mods.Alt, "R", "Ctrl+Alt+R"),
        new("shortcuts", Mods.Ctrl, "OemQuestion", "Ctrl+/"),
        new("shortcuts", Mods.Ctrl | Mods.Shift, "OemQuestion", "Ctrl+?"),
        new("pasteAndGo", Mods.Ctrl | Mods.Shift, "V", "Ctrl+Shift+V (in the address bar)"),
    };

    /// <summary>
    /// Shortcuts the window answers elsewhere (tabs: TabShortcuts; find, downloads, full screen, address bar keys), listed
    /// here only so the help sheet shows every shortcut. <see cref="Match"/> never returns these.
    /// </summary>
    public static readonly IReadOnlyList<Shortcut> Elsewhere = new Shortcut[]
    {
        new("newTab", Mods.Ctrl, "T", "Ctrl+T"),
        new("newPrivateTab", Mods.Ctrl | Mods.Shift, "N", "Ctrl+Shift+N"),
        new("closeTab", Mods.Ctrl, "W", "Ctrl+W"),
        new("closeTab", Mods.Ctrl, "F4", "Ctrl+F4"),
        new("reopenTab", Mods.Ctrl | Mods.Shift, "T", "Ctrl+Shift+T"),
        new("nextTab", Mods.Ctrl, "Tab", "Ctrl+Tab"),
        new("nextTab", Mods.Ctrl, "PageDown", "Ctrl+PgDn"),
        new("previousTab", Mods.Ctrl | Mods.Shift, "Tab", "Ctrl+Shift+Tab"),
        new("previousTab", Mods.Ctrl, "PageUp", "Ctrl+PgUp"),
        new("goToTab", Mods.Ctrl, "D1", "Ctrl+1 … Ctrl+8"),
        new("lastTab", Mods.Ctrl, "D9", "Ctrl+9"),
        new("moveTabLeft", Mods.Ctrl | Mods.Shift, "PageUp", "Ctrl+Shift+PgUp"),
        new("moveTabRight", Mods.Ctrl | Mods.Shift, "PageDown", "Ctrl+Shift+PgDn"),
        new("find", Mods.Ctrl, "F", "Ctrl+F"),
        new("findNext", Mods.None, "F3", "F3"),
        new("downloads", Mods.Ctrl, "J", "Ctrl+J"),
        new("fullScreen", Mods.None, "F11", "F11"),
        new("openInNewTab", Mods.Alt, "Return", "Alt+Enter (in the address bar)"),
        new("removeSuggestion", Mods.Shift, "Delete", "Shift+Delete (on a suggestion)"),
    };

    /// <summary>The action for a key press, or null (only <see cref="All"/>; <see cref="Elsewhere"/> is answered by other handlers).</summary>
    public static string? Match(string key, Mods mods) => All.FirstOrDefault(s => s.Key == key && s.Mods == mods)?.Action;

    /// <summary>One line per action for the help sheet ("Reload: F5, Ctrl+R"): tabs and the rest first, then page features.</summary>
    public static IEnumerable<(string action, string keys)> Help() =>
        Elsewhere.Concat(All).GroupBy(s => s.Action).Select(g => (g.Key, string.Join(", ", g.Select(s => s.Label).Distinct())));
}
