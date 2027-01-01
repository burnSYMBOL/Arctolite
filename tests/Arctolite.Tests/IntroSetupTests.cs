using System.Text.Json;
using Arctolite.Core.Settings;
using Arctolite.UI;
using Arctolite.UI.Apps;

#pragma warning disable CS0618 // Frosted and Gray are saved in old files

namespace Arctolite.Tests;

/// <summary>The intro's live settings and the setup sheet: one look for every app, and nothing asked twice.</summary>
public class IntroSetupTests
{
    sealed class NumberLook : IAppLookSettings { public AppLook Look { get; set; } = AppLook.Auto; }
    sealed class TextLook : ITextLookSettings { public string Look { get; set; } = "Auto"; }

    [Fact]
    public void Look_choices_start_with_match_windows()
    {
        Assert.Equal(new[] { AppLook.Auto, AppLook.Light, AppLook.Dark, AppLook.Oled }, LookForAll.Choices);
        Assert.Equal(new[] { "Match Windows", "Light", "Dark", "OLED black" }, LookForAll.ChoiceNames);
        // A fresh setup shows Match Windows as chosen.
        Assert.Equal(0, LookForAll.IndexOf(LookForAll.Current(new AppSettings())));
        Assert.Equal(0, LookForAll.IndexOf(AppLook.Frosted));
        Assert.Equal(3, LookForAll.IndexOf(AppLook.Oled));
    }

    [Fact]
    public void Applying_to_the_launcher_sets_its_theme_and_the_apps_it_keeps()
    {
        var s = new AppSettings();
        LookForAll.ApplyToLauncher(s, AppLook.Dark);
        Assert.Equal(ThemeMode.Dark, s.General.Theme);
        Assert.Equal(FilesLook.Dark, s.Files.Look);
        Assert.Equal(BrowserLook.Dark, s.Browser.Look);
        Assert.Equal((int)AppLook.Dark, s.Player.Look);
        Assert.Equal((int)AppLook.Dark, s.Photos.Look);
        Assert.Equal(AppLook.Dark, LookForAll.Current(s));

        // OLED black brings the black wallpaper; leaving it brings the default wallpaper back.
        LookForAll.ApplyToLauncher(s, AppLook.Oled);
        Assert.Equal(ThemeMode.Oled, s.General.Theme);
        Assert.Equal(WallpaperMode.OledBlack, s.Wallpaper.Mode);
        LookForAll.ApplyToLauncher(s, AppLook.Auto);
        Assert.Equal(ThemeMode.Auto, s.General.Theme);
        Assert.Equal(WallpaperMode.BlurredWindowsWallpaper, s.Wallpaper.Mode);
        Assert.Equal(FilesLook.Auto, s.Files.Look);
        Assert.Equal((int)AppLook.Auto, s.Photos.Look);

        // A wallpaper picked by hand stays.
        s.Wallpaper.Mode = WallpaperMode.SolidColor;
        LookForAll.ApplyToLauncher(s, AppLook.Light);
        Assert.Equal(WallpaperMode.SolidColor, s.Wallpaper.Mode);
    }

    [Fact]
    public void Applying_to_app_settings_in_memory()
    {
        var n = new NumberLook();
        var t = new TextLook();
        Assert.True(LookForAll.ApplyTo(n, AppLook.Oled));
        Assert.True(LookForAll.ApplyTo(t, AppLook.Oled));
        Assert.Equal(AppLook.Oled, n.Look);
        Assert.Equal("Oled", t.Look);
        Assert.Equal(AppLook.Oled, Looks.Parse(t.Look));
        Assert.True(LookForAll.ApplyTo(n, AppLook.Gray)); // never a removed look
        Assert.Equal(AppLook.Auto, n.Look);
        Assert.False(LookForAll.ApplyTo(new object(), AppLook.Dark));
        Assert.False(LookForAll.ApplyTo(null, AppLook.Dark));
    }

    [Fact]
    public void Applying_to_saved_settings_files_keeps_everything_else()
    {
        var numeric = JsonSerializer.Serialize(new { Volume = 0.5, Look = (int)AppLook.Light, Folders = new[] { "a", "b" } }, new JsonSerializerOptions { WriteIndented = true });
        var changed = LookForAll.ApplyToJson(numeric, AppLook.Oled);
        Assert.NotNull(changed);
        using (var doc = JsonDocument.Parse(changed!))
        {
            Assert.Equal((int)AppLook.Oled, doc.RootElement.GetProperty("Look").GetInt32());
            Assert.Equal(0.5, doc.RootElement.GetProperty("Volume").GetDouble());
            Assert.Equal(2, doc.RootElement.GetProperty("Folders").GetArrayLength());
        }

        // Saved as text (Weather, News, Mail, AI's window): stays text.
        var text = LookForAll.ApplyToJson("{ \"City\": \"Oslo\", \"Look\": \"Light\" }", AppLook.Dark);
        Assert.NotNull(text);
        using (var doc = JsonDocument.Parse(text!))
        {
            Assert.Equal("Dark", doc.RootElement.GetProperty("Look").GetString());
            Assert.Equal("Oslo", doc.RootElement.GetProperty("City").GetString());
        }

        // Already that look, no look, not a look, not settings: left alone.
        Assert.Null(LookForAll.ApplyToJson("{ \"Look\": 2 }", AppLook.Oled));
        Assert.Null(LookForAll.ApplyToJson("{ \"Look\": \"Oled\" }", AppLook.Oled));
        Assert.Null(LookForAll.ApplyToJson("{ \"Volume\": 3 }", AppLook.Dark));
        Assert.Null(LookForAll.ApplyToJson("{ \"Look\": 42 }", AppLook.Dark));
        Assert.Null(LookForAll.ApplyToJson("{ \"Look\": \"Standard\" }", AppLook.Dark));
        Assert.Null(LookForAll.ApplyToJson("[1, 2, 3]", AppLook.Dark));
        Assert.Null(LookForAll.ApplyToJson("not json", AppLook.Dark));
        Assert.Null(LookForAll.ApplyToJson("", AppLook.Dark));
        // A removed look saved long ago is replaced too.
        Assert.NotNull(LookForAll.ApplyToJson("{ \"Look\": 3 }", AppLook.Light));
        Assert.NotNull(LookForAll.ApplyToJson("{ \"Look\": \"Frosted\" }", AppLook.Light));
    }

    [Fact]
    public void The_look_for_apps_never_opened_round_trips()
    {
        foreach (var l in LookForAll.Choices) Assert.Equal(l, LookForAll.ReadDefault(LookForAll.WriteDefault(l)));
        Assert.Null(LookForAll.ReadDefault(null));
        Assert.Null(LookForAll.ReadDefault("{}"));
        Assert.Null(LookForAll.ReadDefault("{ \"Look\": \"Purple\" }"));
        Assert.Null(LookForAll.ReadDefault("broken"));
    }

    [Fact]
    public void Setup_asks_only_what_the_intro_did_not_show()
    {
        // No intro, or skipped on the first page: setup asks everything.
        Assert.Equal(Enum.GetValues<SetupSection>(), IntroCoverage.SetupSections(null));
        Assert.Equal(Enum.GetValues<SetupSection>(), IntroCoverage.SetupSections(new[] { IntroTopic.Welcome }));
        // Went through Home and Looks, then skipped: setup still asks about widgets and edges.
        var seen = new[] { IntroTopic.Welcome, IntroTopic.Home, IntroTopic.Looks };
        Assert.Equal(new[] { SetupSection.Widgets, SetupSection.Edges }, IntroCoverage.SetupSections(seen));
        Assert.False(IntroCoverage.SetupAsks(SetupSection.Home, seen));
        // Every page: nothing is asked twice.
        Assert.Empty(IntroCoverage.SetupSections(Enum.GetValues<IntroTopic>()));
    }

    [Fact]
    public void The_apps_page_answers_choose_your_apps()
    {
        var keys = new[] { "music", "notes", "maps" };
        var all = new HashSet<string>(keys);
        // Not seen: no answer, so the picker still comes after setup.
        Assert.Null(IntroCoverage.AppsAnswer(false, true, keys, all, all));
        // First run, seen: the answer counts even with nothing changed (the picker isn't shown again).
        var first = IntroCoverage.AppsAnswer(true, true, keys, all, all);
        Assert.NotNull(first);
        Assert.Equal(keys, first!.Shown);
        Assert.Equal(3, first.Ticked.Count);
        // Replayed: only a change is saved.
        Assert.Null(IntroCoverage.AppsAnswer(true, false, keys, all, new HashSet<string>(keys)));
        var less = IntroCoverage.AppsAnswer(true, false, keys, all, new HashSet<string> { "music" });
        Assert.Equal(new[] { "music" }, less!.Ticked);
        Assert.Null(IntroCoverage.AppsAnswer(true, true, Array.Empty<string>(), all, all));
    }
}
