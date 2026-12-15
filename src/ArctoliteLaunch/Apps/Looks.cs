using Arctolite.Core.Settings;

namespace Arctolite.UI.Apps;

// No WPF in this file: it's linked into the tests (the look rules, following Windows' light/dark setting, the saved
// looks that are no longer offered, the shared accent file).

#pragma warning disable CS0618 // the removed looks (Frosted, Gray) are only read here, to move them to Auto

/// <summary>
/// An app's look. Each app keeps its own choice. The numbers are saved in settings files, so they never change:
/// new looks go at the end (menus show them in <see cref="Looks.Order"/>, not in this order).
/// </summary>
public enum AppLook
{
    Dark = 0,
    Light = 1,
    Oled = 2,
    /// <summary>Removed in 3.0 (it was see-through blurred glass). Saved files with it load as <see cref="Auto"/>.</summary>
    [Obsolete("Frosted was removed in 3.0; Looks.Normalize turns it into Auto.")]
    Frosted = 3,
    /// <summary>Removed in 3.0. Saved files with it load as <see cref="Auto"/>.</summary>
    [Obsolete("Gray was removed in 3.0; Looks.Normalize turns it into Auto.")]
    Gray = 4,
    /// <summary>
    /// Match Windows: Light or Dark, whichever Windows' app mode (Settings › Personalization › Colors) is, following
    /// it live. The default everywhere, and what a look nobody picked (or one no longer offered) loads as.
    /// </summary>
    Auto = 5,
}

/// <summary>
/// Whether each Arctolite app opens full screen (covering the taskbar). Every app does by default; an app only opens
/// as a window when the user left full screen there last time. Saved in %LOCALAPPDATA%\Arctolite\windows.json as
/// { "music": false, … } (only apps the user left full screen in, or went back into it).
/// </summary>
public static class FullScreenPrefs
{
    /// <summary>Opens full screen unless the user left full screen last time.</summary>
    public static bool StartsFullScreen(IReadOnlyDictionary<string, bool> prefs, string key) =>
        string.IsNullOrWhiteSpace(key) || !prefs.TryGetValue(Norm(key), out var full) || full;

    /// <summary>Remembers the user's choice (true: full screen; false: they left it).</summary>
    public static void Remember(IDictionary<string, bool> prefs, string key, bool fullScreen)
    {
        if (string.IsNullOrWhiteSpace(key)) return;
        prefs[Norm(key)] = fullScreen;
    }

    static string Norm(string key) => key.Trim().ToLowerInvariant();

    /// <summary>The saved file (anything unreadable is "all full screen").</summary>
    public static Dictionary<string, bool> Parse(string? json)
    {
        var d = new Dictionary<string, bool>();
        if (string.IsNullOrWhiteSpace(json)) return d;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != System.Text.Json.JsonValueKind.Object) return d;
            foreach (var p in doc.RootElement.EnumerateObject())
                if (p.Value.ValueKind is System.Text.Json.JsonValueKind.True or System.Text.Json.JsonValueKind.False && !string.IsNullOrWhiteSpace(p.Name) && d.Count < 200)
                    d[Norm(p.Name)] = p.Value.GetBoolean();
        }
        catch (System.Text.Json.JsonException) { }
        return d;
    }

    public static string Serialize(IReadOnlyDictionary<string, bool> prefs) =>
        System.Text.Json.JsonSerializer.Serialize(prefs.OrderBy(p => p.Key, StringComparer.Ordinal).ToDictionary(p => p.Key, p => p.Value), new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
}

/// <summary>An app's settings with an <see cref="AppLook"/>: loading them moves a look that's no longer offered to Auto.</summary>
public interface IAppLookSettings
{
    AppLook Look { get; set; }
}

/// <summary>The same for settings that keep the look as text ("Dark", "Light", "Oled", "Auto").</summary>
public interface ITextLookSettings
{
    string Look { get; set; }
}

/// <summary>Arctolite Launch's accent choice, shared with every Arctolite app (%LOCALAPPDATA%\Arctolite\accent.json).</summary>
/// <param name="AccentMode">"Black", "Arctolite", "System" or "Custom".</param>
/// <param name="AccentColor">The custom colour (#AARRGGBB), used when <paramref name="AccentMode"/> is Custom.</param>
public sealed record AccentPrefs(string? AccentMode = null, string? AccentColor = null);

public static class Looks
{
    /// <summary>The look every app starts with (and the fallback for an unknown saved look): match Windows.</summary>
    public const AppLook DefaultLook = AppLook.Auto;
    /// <summary>The looks every appearance chooser shows, in this order ("Match Windows" is offered beside them).</summary>
    public static readonly IReadOnlyList<AppLook> Order = new[] { AppLook.Light, AppLook.Dark, AppLook.Oled };
    public static readonly IReadOnlyList<string> Names = Order.Select(Name).ToArray();
    /// <summary>The option that goes back to following Windows.</summary>
    public const string MatchWindows = "Match Windows";
    /// <summary>The note shown while a look follows Windows.</summary>
    public const string MatchesWindows = "Matches Windows";

    public static string Name(AppLook look) => Normalize(look) switch
    {
        AppLook.Light => "Light",
        AppLook.Oled => "OLED black",
        AppLook.Dark => "Dark",
        _ => MatchWindows,
    };

    // ───────── following Windows ─────────

    /// <summary>
    /// Reads Windows' light/dark app setting (true: light). Replaceable for tests. The default reads
    /// HKCU\…\Themes\Personalize\AppsUseLightTheme (light when the value is missing, as Windows does; dark off Windows).
    /// </summary>
    public static Func<bool> ReadWindowsLight { get; set; } = ReadRegistry;

    /// <summary>Windows' light/dark app setting right now (dark if it can't be read).</summary>
    public static bool WindowsLight
    {
        get { try { return ReadWindowsLight(); } catch { return false; } }
    }

    static bool ReadRegistry()
    {
        if (!OperatingSystem.IsWindows()) return false;
        return Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is not int v || v != 0;
    }

    /// <summary>A look this build offers: Light, Dark, OLED black or Auto. Frosted, Gray and unknown values are Auto.</summary>
    public static AppLook Normalize(AppLook look) => look is AppLook.Light or AppLook.Dark or AppLook.Oled or AppLook.Auto ? look : AppLook.Auto;

    /// <summary>True when the look follows Windows (Auto, or a saved look that's no longer offered).</summary>
    public static bool FollowsWindows(AppLook look) => Normalize(look) == AppLook.Auto;

    /// <summary>The look actually drawn: Auto is Light or Dark from <paramref name="windowsLight"/>.</summary>
    public static AppLook Resolve(AppLook look, bool windowsLight)
    {
        var l = Normalize(look);
        return l == AppLook.Auto ? (windowsLight ? AppLook.Light : AppLook.Dark) : l;
    }

    /// <summary>The look actually drawn right now (Auto reads Windows' setting).</summary>
    public static AppLook Resolve(AppLook look) => FollowsWindows(look) ? Resolve(look, WindowsLight) : Normalize(look);

    /// <summary>The chooser's highlighted option: the look in effect (for Auto, whichever Windows is set to).</summary>
    public static int IndexOf(AppLook look, bool windowsLight) => Math.Max(0, Order.ToList().IndexOf(Resolve(look, windowsLight)));
    public static int IndexOf(AppLook look) => IndexOf(look, FollowsWindows(look) && WindowsLight);

    /// <summary>The look at a chooser position (Auto for anything else).</summary>
    public static AppLook At(int index) => index >= 0 && index < Order.Count ? Order[index] : DefaultLook;

    /// <summary>
    /// A look saved as text ("Dark", "oled", "Auto", "5"…). Frosted, Glass, Gray and Grey (no longer offered) are Auto;
    /// anything else unknown is <paramref name="fallback"/>.
    /// </summary>
    public static AppLook Parse(string? s, AppLook fallback = DefaultLook)
    {
        if (string.IsNullOrWhiteSpace(s)) return fallback;
        s = s.Trim();
        bool Is(string name) => s.Equals(name, StringComparison.OrdinalIgnoreCase);
        if (Is("Black")) return AppLook.Oled;
        if (Is("Glass") || Is("Grey") || Is("System") || Is(MatchWindows)) return AppLook.Auto;
        return Enum.TryParse<AppLook>(s, true, out var l) && Enum.IsDefined(l) ? Normalize(l) : fallback;
    }

    // ───────── saved looks that are no longer offered (Frosted and Gray, 3.0) ─────────

    /// <summary>
    /// Loaded app settings: a saved Frosted, Gray or unknown look becomes Auto (match Windows); Light, Dark and OLED
    /// black stay. Running it again changes nothing (Auto stays Auto), so it needs no "done" flag. Anything else is
    /// left alone.
    /// </summary>
    public static void Migrate(object? settings)
    {
        switch (settings)
        {
            case IAppLookSettings a:
                a.Look = Normalize(a.Look);
                break;
            case ITextLookSettings t:
                t.Look = MigrateText(t.Look);
                break;
        }
    }

    /// <summary>A look saved as text: Light, Dark and Oled keep their names; everything else becomes "Auto".</summary>
    public static string MigrateText(string? saved) => Parse(saved).ToString();

    /// <summary>A look saved as a number (Arctolite Photos and Player): 3 (Frosted), 4 (Gray) or unknown are Auto.</summary>
    public static AppLook FromNumber(int n) => Normalize((AppLook)n);

    /// <summary>Arctolite Files' saved look (its old Glass was Frosted).</summary>
    public static AppLook FromFiles(FilesLook l) => l switch
    {
        FilesLook.Light => AppLook.Light,
        FilesLook.Dark => AppLook.Dark,
        FilesLook.Oled => AppLook.Oled,
        _ => AppLook.Auto,
    };

    public static FilesLook ToFiles(AppLook l) => Normalize(l) switch
    {
        AppLook.Light => FilesLook.Light,
        AppLook.Dark => FilesLook.Dark,
        AppLook.Oled => FilesLook.Oled,
        _ => FilesLook.Auto,
    };

    /// <summary>Arctolite Browser's saved look (its old Glass was Frosted).</summary>
    public static AppLook FromBrowser(BrowserLook l) => l switch
    {
        BrowserLook.Light => AppLook.Light,
        BrowserLook.Dark => AppLook.Dark,
        BrowserLook.Oled => AppLook.Oled,
        _ => AppLook.Auto,
    };

    public static BrowserLook ToBrowser(AppLook l) => Normalize(l) switch
    {
        AppLook.Light => BrowserLook.Light,
        AppLook.Dark => BrowserLook.Dark,
        AppLook.Oled => BrowserLook.Oled,
        _ => BrowserLook.Auto,
    };

    /// <summary>The launcher (and Arctolite Center): its Auto is "match Windows" too.</summary>
    public static AppLook FromTheme(ThemeMode m) => m switch
    {
        ThemeMode.Light => AppLook.Light,
        ThemeMode.Dark => AppLook.Dark,
        ThemeMode.Oled => AppLook.Oled,
        _ => AppLook.Auto,
    };

    public static ThemeMode ToTheme(AppLook l) => Normalize(l) switch
    {
        AppLook.Light => ThemeMode.Light,
        AppLook.Dark => ThemeMode.Dark,
        AppLook.Oled => ThemeMode.Oled,
        _ => ThemeMode.Auto,
    };

    // ───────── the shared accent file ─────────

    /// <summary>The shared accent.json (or the accent keys of 2.5's frosted.json); anything missing or invalid is null.</summary>
    public static AccentPrefs ReadAccent(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new AccentPrefs();
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            var r = doc.RootElement;
            if (r.ValueKind != System.Text.Json.JsonValueKind.Object) return new AccentPrefs();
            string? Str(string name) => r.TryGetProperty(name, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String ? v.GetString() : null;
            var mode = Str("AccentMode");
            if (mode is not null && !(Enum.TryParse<AccentMode>(mode, true, out var m) && Enum.IsDefined(m))) mode = null;
            var color = Str("AccentColor");
            if (color is not null && !SettingsSanitizer.IsColor(color)) color = null;
            return new AccentPrefs(mode, color);
        }
        catch (System.Text.Json.JsonException) { return new AccentPrefs(); }
    }

    public static string WriteAccent(AccentPrefs p)
    {
        var d = new Dictionary<string, string>();
        if (p.AccentMode is not null) d["AccentMode"] = p.AccentMode;
        if (p.AccentColor is not null) d["AccentColor"] = p.AccentColor;
        return System.Text.Json.JsonSerializer.Serialize(d, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
    }
}
