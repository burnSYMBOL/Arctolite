using System.Text.Json;
using Arctolite.Core.Settings;
using Arctolite.UI.Apps;

#pragma warning disable CS0618 // the removed looks are used here on purpose: saved files still have them

namespace Arctolite.Tests;

public class LooksTests
{
    /// <summary>Runs <paramref name="test"/> with Windows' light/dark app setting faked.</summary>
    static void WithWindows(bool light, Action test)
    {
        var old = Looks.ReadWindowsLight;
        Looks.ReadWindowsLight = () => light;
        try { test(); }
        finally { Looks.ReadWindowsLight = old; }
    }

    [Fact]
    public void ChoosersOfferLightDarkAndOledOnly()
    {
        Assert.Equal(new[] { "Light", "Dark", "OLED black" }, Looks.Names);
        Assert.Equal(new[] { AppLook.Light, AppLook.Dark, AppLook.Oled }, Looks.Order);
        for (int i = 0; i < Looks.Order.Count; i++) Assert.Equal(i, Looks.IndexOf(Looks.At(i), windowsLight: false));
        Assert.Equal(AppLook.Auto, Looks.At(99));
        Assert.Equal(AppLook.Auto, Looks.At(-1));
        Assert.Equal("Match Windows", Looks.Name(AppLook.Auto));
        Assert.Equal("Match Windows", Looks.Name(AppLook.Frosted)); // never shown, but never "Frosted" either
    }

    [Fact]
    public void SavedNumbersNeverMove()
    {
        // Settings files keep these numbers: the removed looks keep theirs (so old files still read), Auto comes after.
        Assert.Equal(0, (int)AppLook.Dark);
        Assert.Equal(1, (int)AppLook.Light);
        Assert.Equal(2, (int)AppLook.Oled);
        Assert.Equal(3, (int)AppLook.Frosted);
        Assert.Equal(4, (int)AppLook.Gray);
        Assert.Equal(5, (int)AppLook.Auto);
        Assert.Equal(SettingsSanitizer.LookAuto, (int)AppLook.Auto);
        Assert.Equal(3, (int)FilesLook.Glass);
        Assert.Equal(4, (int)FilesLook.Gray);
        Assert.Equal(5, (int)FilesLook.Auto);
        Assert.Equal(3, (int)BrowserLook.Glass);
        Assert.Equal(4, (int)BrowserLook.Gray);
        Assert.Equal(5, (int)BrowserLook.Auto);
        Assert.Equal(0, (int)ThemeMode.Auto);
        Assert.Equal(2, (int)ThemeMode.Dark);
        Assert.Equal(3, (int)ThemeMode.Gray);
        Assert.Equal(4, (int)ThemeMode.Oled);
        Assert.Equal(11, (int)WallpaperMode.LiveBlur);
        Assert.Equal(1, (int)WallpaperMode.BlurredWindowsWallpaper);
    }

    [Fact]
    public void MatchingWindowsIsTheDefaultEverywhere()
    {
        Assert.Equal(AppLook.Auto, Looks.DefaultLook);
        Assert.Equal(AppLook.Auto, Looks.FromNumber(17));
        Assert.Equal((int)AppLook.Auto, new PhotosSettings().Look);
        Assert.Equal((int)AppLook.Auto, new PlayerSettings().Look);
        Assert.Equal(FilesLook.Auto, new FilesSettings().Look);
        Assert.Equal(BrowserLook.Auto, new BrowserSettings().Look);
        Assert.Equal(AppLook.Auto, Looks.Parse(new Arctolite.Core.Apps.Mail.MailSettings().Look));
        var fresh = SettingsSanitizer.Sanitize(new AppSettings());
        Assert.Equal(ThemeMode.Auto, fresh.General.Theme);
        Assert.Equal(WallpaperMode.BlurredWindowsWallpaper, fresh.Wallpaper.Mode);
    }

    [Fact]
    public void AutoResolvesToLightOrDarkFromWindows()
    {
        Assert.Equal(AppLook.Light, Looks.Resolve(AppLook.Auto, windowsLight: true));
        Assert.Equal(AppLook.Dark, Looks.Resolve(AppLook.Auto, windowsLight: false));
        // A chosen look ignores Windows.
        foreach (var l in Looks.Order)
        {
            Assert.Equal(l, Looks.Resolve(l, windowsLight: true));
            Assert.Equal(l, Looks.Resolve(l, windowsLight: false));
        }
        // Looks no longer offered follow Windows too.
        Assert.Equal(AppLook.Light, Looks.Resolve(AppLook.Frosted, windowsLight: true));
        Assert.Equal(AppLook.Dark, Looks.Resolve(AppLook.Gray, windowsLight: false));
        Assert.Equal(AppLook.Dark, Looks.Resolve((AppLook)42, windowsLight: false));
        // The chooser highlights the look in effect.
        Assert.Equal(0, Looks.IndexOf(AppLook.Auto, windowsLight: true));  // Light
        Assert.Equal(1, Looks.IndexOf(AppLook.Auto, windowsLight: false)); // Dark
        Assert.Equal(2, Looks.IndexOf(AppLook.Oled, windowsLight: true));
    }

    [Fact]
    public void TheWindowsSettingIsReadThroughAReplaceableReader()
    {
        WithWindows(true, () =>
        {
            Assert.True(Looks.WindowsLight);
            Assert.Equal(AppLook.Light, Looks.Resolve(AppLook.Auto));
            Assert.Equal(0, Looks.IndexOf(AppLook.Auto));
            Assert.Equal(AppLook.Dark, Looks.Resolve(AppLook.Dark));
        });
        WithWindows(false, () =>
        {
            Assert.False(Looks.WindowsLight);
            Assert.Equal(AppLook.Dark, Looks.Resolve(AppLook.Auto));
            Assert.Equal(1, Looks.IndexOf(AppLook.Auto));
            Assert.Equal(AppLook.Light, Looks.Resolve(AppLook.Light));
        });
        // A reader that fails is dark, never a crash.
        var old = Looks.ReadWindowsLight;
        Looks.ReadWindowsLight = () => throw new InvalidOperationException("no registry");
        try
        {
            Assert.False(Looks.WindowsLight);
            Assert.Equal(AppLook.Dark, Looks.Resolve(AppLook.Auto));
        }
        finally { Looks.ReadWindowsLight = old; }
        // Off Windows (these tests' own machine, maybe) the real reader says dark rather than throwing.
        if (!OperatingSystem.IsWindows()) Assert.False(Looks.WindowsLight);
    }

    sealed class Numbered : IAppLookSettings { public AppLook Look { get; set; } }
    sealed class Texty : ITextLookSettings { public string Look { get; set; } = "Dark"; }

    [Theory]
    [InlineData(AppLook.Frosted, AppLook.Auto)]
    [InlineData(AppLook.Gray, AppLook.Auto)]
    [InlineData(AppLook.Auto, AppLook.Auto)]
    [InlineData(AppLook.Light, AppLook.Light)]
    [InlineData(AppLook.Dark, AppLook.Dark)]
    [InlineData(AppLook.Oled, AppLook.Oled)]
    [InlineData((AppLook)9, AppLook.Auto)]
    [InlineData((AppLook)(-1), AppLook.Auto)]
    public void SavedAppLooksMoveToMatchWindows(AppLook saved, AppLook expected)
    {
        var a = new Numbered { Look = saved };
        Looks.Migrate(a);
        Assert.Equal(expected, a.Look);
        // Running it again (every load) changes nothing, and a later choice sticks.
        Looks.Migrate(a);
        Assert.Equal(expected, a.Look);
        a.Look = AppLook.Dark;
        Looks.Migrate(a);
        Assert.Equal(AppLook.Dark, a.Look);
    }

    [Fact]
    public void SavedAppLooksMoveWhenReadFromJson()
    {
        // The newer apps save their look as a number (no enum converter): 3 was Frosted, 4 Gray.
        foreach (var (json, expected) in new[] { ("{\"Look\":3}", AppLook.Auto), ("{\"Look\":4}", AppLook.Auto), ("{\"Look\":2}", AppLook.Oled), ("{}", AppLook.Dark) })
        {
            var s = JsonSerializer.Deserialize<Numbered>(json)!;
            Looks.Migrate(s);
            Assert.Equal(expected, s.Look);
        }
        // 2.5's "done" flags in old files are simply ignored.
        var old = JsonSerializer.Deserialize<Numbered>("{\"Look\":3,\"FrostedMigrated\":true,\"FrostedMigrated2\":true}")!;
        Looks.Migrate(old);
        Assert.Equal(AppLook.Auto, old.Look);
    }

    [Theory]
    [InlineData("Frosted", "Auto")]
    [InlineData("Gray", "Auto")]
    [InlineData("Grey", "Auto")]
    [InlineData("Glass", "Auto")]
    [InlineData("nonsense", "Auto")]
    [InlineData(null, "Auto")]
    [InlineData("Auto", "Auto")]
    [InlineData("Dark", "Dark")]
    [InlineData("light", "Light")]
    [InlineData("Oled", "Oled")]
    public void TextLooksMoveToMatchWindows(string? saved, string expected)
    {
        var t = new Texty { Look = saved! };
        Looks.Migrate(t);
        Assert.Equal(expected, t.Look);
        Assert.Equal(expected, Looks.MigrateText(saved));
        Looks.Migrate(new object()); // anything else: nothing happens
    }

    [Theory]
    [InlineData("Dark", AppLook.Dark)]
    [InlineData("light", AppLook.Light)]
    [InlineData("Oled", AppLook.Oled)]
    [InlineData("Black", AppLook.Oled)]
    [InlineData("Auto", AppLook.Auto)]
    [InlineData("Match Windows", AppLook.Auto)]
    [InlineData("Frosted", AppLook.Auto)]
    [InlineData("Gray", AppLook.Auto)]
    [InlineData("Grey", AppLook.Auto)]
    [InlineData("Glass", AppLook.Auto)]
    [InlineData("3", AppLook.Auto)]
    [InlineData("1", AppLook.Light)]
    [InlineData("42", AppLook.Auto)]
    [InlineData("", AppLook.Auto)]
    [InlineData(null, AppLook.Auto)]
    [InlineData("nonsense", AppLook.Auto)]
    public void TextLooksParse(string? text, AppLook expected) => Assert.Equal(expected, Looks.Parse(text));

    [Fact]
    public void OlderAppsMapOntoTheThreeLooksAndAuto()
    {
        foreach (var l in Looks.Order.Append(AppLook.Auto))
        {
            Assert.Equal(l, Looks.FromFiles(Looks.ToFiles(l)));
            Assert.Equal(l, Looks.FromBrowser(Looks.ToBrowser(l)));
            Assert.Equal(l, Looks.FromTheme(Looks.ToTheme(l)));
        }
        Assert.Equal(AppLook.Auto, Looks.FromFiles(FilesLook.Glass));
        Assert.Equal(AppLook.Auto, Looks.FromFiles(FilesLook.Gray));
        Assert.Equal(AppLook.Auto, Looks.FromBrowser(BrowserLook.Glass));
        Assert.Equal(AppLook.Auto, Looks.FromBrowser(BrowserLook.Gray));
        Assert.Equal(AppLook.Auto, Looks.FromTheme(ThemeMode.Gray));
        Assert.Equal(ThemeMode.Auto, Looks.ToTheme(AppLook.Frosted));
        Assert.Equal(FilesLook.Auto, Looks.ToFiles(AppLook.Gray));
        Assert.Equal(AppLook.Auto, Looks.FromNumber(3));
        Assert.Equal(AppLook.Auto, Looks.FromNumber(4));
        Assert.Equal(AppLook.Oled, Looks.FromNumber(2));
    }

    [Theory]
    [InlineData(ThemeMode.Gray, ThemeMode.Auto)]
    [InlineData(ThemeMode.Auto, ThemeMode.Auto)]
    [InlineData(ThemeMode.Light, ThemeMode.Light)]
    [InlineData(ThemeMode.Dark, ThemeMode.Dark)]
    [InlineData(ThemeMode.Oled, ThemeMode.Oled)]
    [InlineData((ThemeMode)9, ThemeMode.Auto)]
    public void TheLaunchersGrayBecomesMatchWindows(ThemeMode saved, ThemeMode expected)
    {
        var s = new AppSettings();
        s.General.Theme = saved;
        SettingsSanitizer.Sanitize(s);
        Assert.Equal(expected, s.General.Theme);
        SettingsSanitizer.Sanitize(s); // again: no change
        Assert.Equal(expected, s.General.Theme);
    }

    [Fact]
    public void FilesBrowserPhotosAndPlayerLooksMoveOnLoad()
    {
        var s = new AppSettings();
        s.Files.Look = FilesLook.Glass;
        s.Browser.Look = BrowserLook.Gray;
        s.Photos.Look = 3; // Frosted
        s.Player.Look = 4; // Gray
        SettingsSanitizer.Sanitize(s);
        Assert.Equal(FilesLook.Auto, s.Files.Look);
        Assert.Equal(BrowserLook.Auto, s.Browser.Look);
        Assert.Equal(SettingsSanitizer.LookAuto, s.Photos.Look);
        Assert.Equal(SettingsSanitizer.LookAuto, s.Player.Look);

        // Chosen looks stay.
        var kept = new AppSettings();
        kept.Files.Look = FilesLook.Oled;
        kept.Browser.Look = BrowserLook.Light;
        kept.Photos.Look = 0;
        kept.Player.Look = 2;
        SettingsSanitizer.Sanitize(kept);
        Assert.Equal(FilesLook.Oled, kept.Files.Look);
        Assert.Equal(BrowserLook.Light, kept.Browser.Look);
        Assert.Equal(0, kept.Photos.Look);
        Assert.Equal(2, kept.Player.Look);

        Assert.Equal(SettingsSanitizer.LookAuto, SettingsSanitizer.LookNumber(-7));
        Assert.Equal(1, SettingsSanitizer.LookNumber(1));
    }

    [Fact]
    public void SavedLooksMoveWhenTheSettingsFileIsRead()
    {
        // A 2.5 settings file, as saved (enums by name).
        var json = "{ \"General\": { \"Theme\": \"Gray\", \"FrostedMigrated2\": true, \"LiveBlurMigrated\": true }, \"Wallpaper\": { \"Mode\": \"LiveBlur\" }, " +
                   "\"Files\": { \"Look\": \"Glass\" }, \"Browser\": { \"Look\": \"Glass\" }, \"Photos\": { \"Look\": 3 }, \"Player\": { \"Look\": 3 } }";
        var s = SettingsSanitizer.Sanitize(Arctolite.Core.Persistence.Json.Deserialize<AppSettings>(json));
        Assert.Equal(ThemeMode.Auto, s.General.Theme);
        Assert.Equal(WallpaperMode.BlurredWindowsWallpaper, s.Wallpaper.Mode);
        Assert.Equal(FilesLook.Auto, s.Files.Look);
        Assert.Equal(BrowserLook.Auto, s.Browser.Look);
        Assert.Equal(SettingsSanitizer.LookAuto, s.Photos.Look);
        Assert.Equal(SettingsSanitizer.LookAuto, s.Player.Look);
        // Written back, it reads the same.
        var again = SettingsSanitizer.Sanitize(Arctolite.Core.Persistence.Json.Deserialize<AppSettings>(Arctolite.Core.Persistence.Json.Serialize(s)));
        Assert.Equal(ThemeMode.Auto, again.General.Theme);
        Assert.Equal(FilesLook.Auto, again.Files.Look);
    }

    [Theory]
    [InlineData(WallpaperMode.LiveBlur, WallpaperMode.BlurredWindowsWallpaper)]
    [InlineData(WallpaperMode.BlurredWindowsWallpaper, WallpaperMode.BlurredWindowsWallpaper)]
    [InlineData(WallpaperMode.Image, WallpaperMode.Image)]
    [InlineData(WallpaperMode.SystemMica, WallpaperMode.SystemMica)]
    [InlineData(WallpaperMode.OledBlack, WallpaperMode.OledBlack)]
    [InlineData((WallpaperMode)99, WallpaperMode.BlurredWindowsWallpaper)]
    public void TheSeeThroughBackgroundBecomesTheBlurredWallpaper(WallpaperMode saved, WallpaperMode expected)
    {
        var s = new AppSettings();
        s.Wallpaper.Mode = saved;
        SettingsSanitizer.Sanitize(s);
        Assert.Equal(expected, s.Wallpaper.Mode);
    }

    [Fact]
    public void SharedAccentFileReadsAndWrites()
    {
        // 2.5's frosted.json: the accent keys are read, the blur keys ignored.
        var old = Looks.ReadAccent("{ \"Blur\": \"Strong\", \"Frost\": 20, \"AccentMode\": \"Custom\", \"AccentColor\": \"#FF112233\" }");
        Assert.Equal(new AccentPrefs("Custom", "#FF112233"), old);
        var p = new AccentPrefs("Arctolite", "#FF15CEEB");
        Assert.Equal(p, Looks.ReadAccent(Looks.WriteAccent(p)));
        Assert.DoesNotContain("Blur", Looks.WriteAccent(p));
        // Bad values are dropped.
        Assert.Equal(new AccentPrefs(), Looks.ReadAccent("{ \"AccentMode\": \"Purple\", \"AccentColor\": \"red\" }"));
        Assert.Equal(new AccentPrefs(), Looks.ReadAccent("not json"));
        Assert.Equal(new AccentPrefs(), Looks.ReadAccent(null));
        Assert.Equal(new AccentPrefs(), Looks.ReadAccent("[1,2]"));
    }

    [Fact]
    public void EveryAppOpensFullScreenUntilTheUserLeavesIt()
    {
        var prefs = FullScreenPrefs.Parse(null);
        Assert.True(FullScreenPrefs.StartsFullScreen(prefs, "music"));
        FullScreenPrefs.Remember(prefs, "Music", false);
        Assert.False(FullScreenPrefs.StartsFullScreen(prefs, "music"));
        Assert.True(FullScreenPrefs.StartsFullScreen(prefs, "podcasts"));
        var back = FullScreenPrefs.Parse(FullScreenPrefs.Serialize(prefs));
        Assert.False(FullScreenPrefs.StartsFullScreen(back, "MUSIC"));
        FullScreenPrefs.Remember(back, "music", true);
        Assert.True(FullScreenPrefs.StartsFullScreen(back, "music"));
        // Junk is ignored (full screen).
        var junk = FullScreenPrefs.Parse("{ \"files\": \"no\", \"photos\": 0, \"notes\": false }");
        Assert.True(FullScreenPrefs.StartsFullScreen(junk, "files"));
        Assert.True(FullScreenPrefs.StartsFullScreen(junk, "photos"));
        Assert.False(FullScreenPrefs.StartsFullScreen(junk, "notes"));
        Assert.Empty(FullScreenPrefs.Parse("garbage"));
    }

    [Fact]
    public void AccentDefaultsToBlackAndFollowWindowsMovesOnce()
    {
        var fresh = SettingsSanitizer.Sanitize(new AppSettings());
        Assert.Equal(AccentMode.Black, fresh.General.AccentMode);
        Assert.True(fresh.General.AccentBlackMigrated);
        Assert.Equal("#FF000000", GeneralSettings.BlackAccent);
        Assert.Equal("#FF15CEEB", GeneralSettings.ArctoliteAccent);
        // 2.5: an existing setup still on "follow Windows" (the old default) moved to Arctolite blue once…
        var old = new AppSettings();
        old.General.AccentMode = AccentMode.System;
        old.General.AccentMigrated = false;
        old.General.AccentBlackMigrated = true;
        SettingsSanitizer.Sanitize(old);
        Assert.Equal(AccentMode.Arctolite, old.General.AccentMode);
        Assert.True(old.General.AccentMigrated);
        // …and picking the Windows accent afterwards sticks.
        old.General.AccentMode = AccentMode.System;
        SettingsSanitizer.Sanitize(old);
        Assert.Equal(AccentMode.System, old.General.AccentMode);
        // A custom colour is kept.
        var custom = new AppSettings();
        custom.General.AccentMode = AccentMode.Custom;
        custom.General.AccentColor = "#FFFF0000";
        SettingsSanitizer.Sanitize(custom);
        Assert.Equal(AccentMode.Custom, custom.General.AccentMode);
        Assert.Equal("#FFFF0000", custom.General.AccentColor);
        // Saved numbers never move.
        Assert.Equal(0, (int)AccentMode.System);
        Assert.Equal(1, (int)AccentMode.Custom);
        Assert.Equal(2, (int)AccentMode.Arctolite);
        Assert.Equal(3, (int)AccentMode.Black);
        // An unknown value becomes the default.
        var weird = new AppSettings();
        weird.General.AccentMode = (AccentMode)9;
        SettingsSanitizer.Sanitize(weird);
        Assert.Equal(AccentMode.Black, weird.General.AccentMode);
    }

    [Fact]
    public void ArctoliteBlueMovesToBlackOnceAndOtherChoicesStay()
    {
        // 3.11: a setup still on Arctolite blue (the old default) becomes black once…
        var blue = new AppSettings();
        blue.General.AccentMode = AccentMode.Arctolite;
        blue.General.AccentMigrated = true;
        blue.General.AccentBlackMigrated = false;
        SettingsSanitizer.Sanitize(blue);
        Assert.Equal(AccentMode.Black, blue.General.AccentMode);
        Assert.True(blue.General.AccentBlackMigrated);
        // …and picking Arctolite blue again afterwards sticks.
        blue.General.AccentMode = AccentMode.Arctolite;
        SettingsSanitizer.Sanitize(blue);
        Assert.Equal(AccentMode.Arctolite, blue.General.AccentMode);
        // Windows' accent and a custom colour (even the old blue picked as a colour) are kept.
        foreach (var (mode, color) in new[] { (AccentMode.System, "#FF15CEEB"), (AccentMode.Custom, "#FF15CEEB"), (AccentMode.Custom, "#FF34C759") })
        {
            var s = new AppSettings();
            s.General.AccentMode = mode;
            s.General.AccentColor = color;
            s.General.AccentMigrated = true;
            s.General.AccentBlackMigrated = false;
            SettingsSanitizer.Sanitize(s);
            Assert.Equal(mode, s.General.AccentMode);
            Assert.Equal(color, s.General.AccentColor);
        }
        // A very old setup (2.x, following Windows, never migrated) ends on black in one go.
        var ancient = new AppSettings();
        ancient.General.AccentMode = AccentMode.System;
        ancient.General.AccentMigrated = false;
        ancient.General.AccentBlackMigrated = false;
        SettingsSanitizer.Sanitize(ancient);
        Assert.Equal(AccentMode.Black, ancient.General.AccentMode);
        // A settings file saved before 3.11 (no flag, Arctolite as a name or a number) reads as black.
        foreach (var json in new[] { "{\"General\":{\"AccentMode\":\"Arctolite\",\"AccentMigrated\":true}}", "{\"General\":{\"AccentMode\":2,\"AccentMigrated\":true}}" })
        {
            var opts = new JsonSerializerOptions { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };
            var loaded = JsonSerializer.Deserialize<AppSettings>(json, opts)!;
            Assert.False(loaded.General.AccentBlackMigrated);
            SettingsSanitizer.Sanitize(loaded);
            Assert.Equal(AccentMode.Black, loaded.General.AccentMode);
        }
    }
}
