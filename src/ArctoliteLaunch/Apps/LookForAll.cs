using System.Text.Json;
using System.Text.Json.Nodes;
using Arctolite.Core.Settings;

namespace Arctolite.UI.Apps;

// No WPF in this file: it's linked into the tests. One look for everything (the intro's Looks page and the setup
// sheet): the launcher's theme, the apps whose look lives in the launcher's settings (Files, Player, Photos, Browser),
// every other app's own settings file, and the look an app that has never been opened starts with.

#pragma warning disable CS0618 // Gray (a removed theme) is only read here

/// <summary>Light, Dark, OLED black or Match Windows for the launcher and every Arctolite app at once.</summary>
public static class LookForAll
{
    /// <summary>The choices, in the order the setup shows them: Match Windows first (the default), then the looks.</summary>
    public static readonly IReadOnlyList<AppLook> Choices = new[] { AppLook.Auto, AppLook.Light, AppLook.Dark, AppLook.Oled };
    public static readonly IReadOnlyList<string> ChoiceNames = Choices.Select(Looks.Name).ToArray();

    /// <summary>The look to show as chosen: the launcher's own theme (anything else, e.g. Gray, is Match Windows).</summary>
    public static AppLook Current(AppSettings s) => Looks.FromTheme(s.General.Theme);

    public static int IndexOf(AppLook look) => Math.Max(0, Choices.ToList().IndexOf(Looks.Normalize(look)));

    /// <summary>
    /// The launcher's theme (OLED black brings the black wallpaper too, and leaving it brings the default wallpaper
    /// back, as Settings › General does) and the looks kept in the launcher's settings: Files, Player, Photos, Browser.
    /// </summary>
    public static void ApplyToLauncher(AppSettings s, AppLook look)
    {
        look = Looks.Normalize(look);
        var theme = Looks.ToTheme(look);
        if (theme == ThemeMode.Oled) s.Wallpaper.Mode = WallpaperMode.OledBlack;
        else if (s.General.Theme == ThemeMode.Oled && s.Wallpaper.Mode == WallpaperMode.OledBlack) s.Wallpaper.Mode = WallpaperMode.BlurredWindowsWallpaper;
        s.General.Theme = theme;
        s.Files.Look = Looks.ToFiles(look);
        s.Browser.Look = Looks.ToBrowser(look);
        s.Player.Look = (int)look;
        s.Photos.Look = (int)look;
    }

    /// <summary>An app's settings object already in memory: true when it has a look (now <paramref name="look"/>).</summary>
    public static bool ApplyTo(object? settings, AppLook look)
    {
        look = Looks.Normalize(look);
        switch (settings)
        {
            case IAppLookSettings a: a.Look = look; return true;
            case ITextLookSettings t: t.Look = look.ToString(); return true;
            default: return false;
        }
    }

    /// <summary>
    /// An app's saved settings file: its top-level "Look" (a number for <see cref="AppLook"/>, text for apps that save
    /// it as a name) set to <paramref name="look"/>, everything else kept as it is. Null when the file has no look
    /// (or isn't a settings object, or already has that look), so it's left alone.
    /// </summary>
    public static string? ApplyToJson(string? json, AppLook look)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        look = Looks.Normalize(look);
        JsonNode? root;
        try { root = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }); }
        catch (JsonException) { return null; }
        if (root is not JsonObject obj) return null;
        // The property as saved (System.Text.Json writes "Look"; a hand-edited file might differ in case).
        var name = obj.Select(p => p.Key).FirstOrDefault(k => string.Equals(k, "Look", StringComparison.OrdinalIgnoreCase));
        if (name is null || obj[name] is not JsonValue v) return null;
        JsonNode replacement;
        if (v.TryGetValue<int>(out var n))
        {
            if (n < 0 || n > (int)AppLook.Auto) return null; // not an app look (some other kind of "Look")
            if (n == (int)look) return null;
            replacement = JsonValue.Create((int)look);
        }
        else if (v.TryGetValue<string>(out var s))
        {
            if (Looks.Parse(s, (AppLook)(-1)) == (AppLook)(-1)) return null; // text that isn't a look
            if (string.Equals(s, look.ToString(), StringComparison.Ordinal)) return null;
            replacement = JsonValue.Create(look.ToString());
        }
        else return null;
        obj[name] = replacement;
        return obj.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    // ───────── the look an app that has never been opened starts with (%LOCALAPPDATA%\Arctolite\look.json) ─────────

    /// <summary>The look chosen for every app, from look.json (null: never chosen, so apps start matching Windows).</summary>
    public static AppLook? ReadDefault(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("Look", out var l) || l.ValueKind != JsonValueKind.String) return null;
            var parsed = Looks.Parse(l.GetString(), (AppLook)(-1));
            return parsed == (AppLook)(-1) ? null : parsed;
        }
        catch (JsonException) { return null; }
    }

    public static string WriteDefault(AppLook look) =>
        JsonSerializer.Serialize(new Dictionary<string, string> { ["Look"] = Looks.Normalize(look).ToString() }, new JsonSerializerOptions { WriteIndented = true });
}
