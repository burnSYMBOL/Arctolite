using Arctolite.Core.Install;

namespace Arctolite.Tests;

/// <summary>Arctolite 3.0 taking over from ArctoliteLaunch.exe, and which earlier installs may be removed.</summary>
public class LegacyInstallsTests
{
    // A real absolute %LOCALAPPDATA% on any OS (the rules refuse relative ones).
    static readonly string Local = Path.Combine(Path.GetTempPath(), "arctolite-legacy-tests", "AppData", "Local");
    static readonly (string key, string pascal, string name)[] Apps =
    {
        ("music", "Music", "Arctolite Music"), ("clock", "Clock", "Arctolite Clock"), ("ai", "AI", "Arctolite AI"), ("bible", "Bible", "Arctolite Bible"),
    };
    static IEnumerable<string> Pascals => Apps.Select(a => a.pascal);
    static string P(params string[] parts) => Path.Combine(new[] { Local }.Concat(parts).ToArray());

    // ───────────── processes and versions ─────────────

    [Theory]
    [InlineData("Arctolite", true)]
    [InlineData("arctolite", true)]
    [InlineData("Arctolite.exe", true)]
    [InlineData("ArctoliteLaunch", true)]
    [InlineData("ArctoliteLaunch (1)", true)]
    [InlineData("Arctolite-x64", true)]
    [InlineData("Arctolite-ARM64 (1)", true)]
    [InlineData("Arctolite (2)", true)]
    [InlineData("ArctoliteFiles", false)]
    [InlineData("ArctoliteHome", false)]
    [InlineData("Arctolite.Core", false)]
    [InlineData("ArctoliteMusic", false)]
    [InlineData("ArctoliteLaunchSetup", false)]
    [InlineData("Arctolite Setup", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void OnlyTheLauncherIsTakenOver(string? name, bool launcher) => Assert.Equal(launcher, ExeNames.IsLauncherProcess(name));

    [Theory]
    [InlineData("…\"Arctolite/3.0.0\": {…} \"Arctolite.Core/1.0.0\"", "3.0.0")]
    [InlineData("…\"ArctoliteLaunch/2.5.1\": {…}", "2.5.1")]
    [InlineData("\"ArctoliteFiles/1.6.0\" \"ArctoliteLaunch/2.5.1\"", "2.5.1")]
    [InlineData("\"ArctoliteFiles/1.6.0\" \"Arctolite.Core/1.0.0\"", null)]
    [InlineData("\"ArctoliteHome/2.5.0\"", null)]
    public void ReadsTheLauncherVersionInABundle(string text, string? version) => Assert.Equal(version, ExeNames.VersionInBundleText(text));

    // ───────────── command lines ─────────────

    [Theory]
    [InlineData("\"C:\\Apps\\ArctoliteClock.exe\" \"%1\"", "C:\\Apps\\ArctoliteClock.exe")]
    [InlineData("C:\\Apps\\ArctoliteClock.exe %1", "C:\\Apps\\ArctoliteClock.exe")]
    [InlineData("\"C:\\L\\ArctoliteLaunch.exe\" --clock \"%1\"", "C:\\L\\ArctoliteLaunch.exe")]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void ReadsTheExeOfACommand(string? cmd, string? exe) => Assert.Equal(exe, ExeNames.CommandExe(cmd));

    [Theory]
    [InlineData("\"C:\\L\\ArctoliteLaunch.exe\" --clock \"%1\"", true)]
    [InlineData("\"C:\\X\\ArctoliteClock.exe\" \"%1\"", true)]
    [InlineData("\"C:\\X\\ArctoliteHome.exe\" --uninstall-app music", true)]
    [InlineData("\"C:\\L\\Arctolite.exe\" --clock \"%1\"", false)]
    [InlineData("\"C:\\X\\SomethingElse.exe\" \"%1\"", false)]
    [InlineData("\"C:\\X\\ArctoliteGarden.exe\" \"%1\"", false)] // not one of ours
    public void KnowsTheRetiredExes(string cmd, bool retired) =>
        Assert.Equal(retired, ExeNames.StartsRetiredExe(cmd, new[] { "ArctoliteClock", "ArctoliteMusic" }));

    [Fact]
    public void ToastLinksStartArctoliteWithTheAppsSwitch() =>
        Assert.Equal("\"C:\\L\\Arctolite.exe\" --bible \"%1\"", ExeNames.ProtocolCommand("C:\\L\\Arctolite.exe", "--bible"));

    [Theory]
    [InlineData("\"C:\\L\\ArctoliteLaunch.exe\" --uninstall-app music", "\"C:\\L\\Arctolite.exe\" --uninstall-app music")]
    [InlineData("\"c:\\l\\arctolitelaunch.exe\" --startup", "\"C:\\L\\Arctolite.exe\" --startup")]
    [InlineData("C:\\L\\ArctoliteLaunch.exe --startup", "\"C:\\L\\Arctolite.exe\" --startup")]
    [InlineData("\"C:\\L\\ArctoliteLaunch.exe\"", "\"C:\\L\\Arctolite.exe\"")]
    [InlineData("\"C:\\Other\\ArctoliteLaunch.exe\" --startup", null)]
    [InlineData(null, null)]
    public void RepointsCommandsKeepingTheirArguments(string? cmd, string? expected) =>
        Assert.Equal(expected, ExeNames.Repoint(cmd, "C:\\L\\ArctoliteLaunch.exe", "C:\\L\\Arctolite.exe"));

    // ───────────── earlier installs ─────────────

    [Fact]
    public void KnowsWhereEarlierVersionsInstalled()
    {
        var l = new LegacyLayout(Local);
        var c = l.Candidates(Apps);
        Assert.Equal(Apps.Length + 1, c.Count);
        var music = c.Single(x => x.Key == "music");
        Assert.Equal(LegacyKind.App, music.Kind);
        Assert.Equal(P("Programs", "Arctolite", "Music"), music.Folder);
        Assert.Equal(P("Programs", "Arctolite", "Music", "ArctoliteMusic.exe"), music.Exe);
        Assert.Equal("Arctolite.Music", music.UninstallKey);
        Assert.Equal("Arctolite Music.lnk", music.LinkName);
        var home = c.Single(x => x.Kind == LegacyKind.Home);
        Assert.Equal(P("Programs", "ArctoliteHome"), home.Folder);
        Assert.Equal(P("Programs", "ArctoliteHome", "ArctoliteHome.exe"), home.Exe);
        Assert.Equal("ArctoliteHome", home.UninstallKey);
        Assert.Equal(P("Programs", "ArctoliteLaunch", "ArctoliteLaunch.exe"), l.OldLauncherExe);
    }

    [Fact]
    public void OnlyArctolitesOwnInstallFoldersAreRemovable()
    {
        var l = new LegacyLayout(Local);
        Assert.True(l.IsRemovableFolder(P("Programs", "Arctolite", "Music"), Pascals));
        Assert.True(l.IsRemovableFolder(P("Programs", "Arctolite", "music") + Path.DirectorySeparatorChar, Pascals)); // case, trailing separator
        Assert.True(l.IsRemovableFolder(P("Programs", "ArctoliteHome"), Pascals));

        Assert.False(l.IsRemovableFolder(P("Programs", "Arctolite"), Pascals));                 // the root itself
        Assert.False(l.IsRemovableFolder(P("Programs", "Arctolite", "Garden"), Pascals));       // not an app of ours
        Assert.False(l.IsRemovableFolder(P("Programs", "Arctolite", "Music", "Sub"), Pascals)); // deeper
        Assert.False(l.IsRemovableFolder(P("Programs", "ArctoliteLaunch"), Pascals));           // Arctolite's own install
        Assert.False(l.IsRemovableFolder(P("Arctolite", "Music"), Pascals));                    // the app's data
        Assert.False(l.IsRemovableFolder(P("ArctoliteHome"), Pascals));                         // Arctolite Home's data
        Assert.False(l.IsRemovableFolder(P("ArctoliteLaunch"), Pascals));                       // Arctolite's data
        Assert.False(l.IsRemovableFolder(P("Programs", "Arctolite", "..", "ArctoliteHome"), Pascals)); // no ".."
        Assert.False(l.IsRemovableFolder(Path.Combine("Programs", "Arctolite", "Music"), Pascals));    // relative
        Assert.False(l.IsRemovableFolder(Local, Pascals));
        Assert.False(l.IsRemovableFolder("", Pascals));
        Assert.False(l.IsRemovableFolder(null, Pascals));
    }

    [Theory]
    [InlineData("")]
    [InlineData("AppData\\Local")]
    public void AnUnusableLocalAppDataRemovesNothing(string local)
    {
        var l = new LegacyLayout(local);
        Assert.Empty(l.Candidates(Apps));
        Assert.False(l.IsRemovableFolder(Path.Combine(local, "Programs", "Arctolite", "Music"), Pascals));
        Assert.False(l.IsSeparateAppCopy(Path.Combine(local, "Programs", "Arctolite", "Music", "ArctoliteMusic.exe")));
    }

    [Fact]
    public void OnlyTheExpectedExeCounts()
    {
        var music = new LegacyLayout(Local).Candidates(Apps).Single(x => x.Key == "music");
        Assert.True(LegacyLayout.IsExpectedExe(music, P("Programs", "Arctolite", "Music", "ArctoliteMusic.exe")));
        Assert.False(LegacyLayout.IsExpectedExe(music, P("Programs", "Arctolite", "Music", "Other.exe")));
        Assert.False(LegacyLayout.IsExpectedExe(music, P("Downloads", "ArctoliteMusic.exe")));
        Assert.False(LegacyLayout.IsExpectedExe(music, "ArctoliteMusic.exe"));
        Assert.False(LegacyLayout.IsExpectedExe(music, null));
    }

    [Fact]
    public void AnUninstallEntryMustBeThatInstalls()
    {
        var c = new LegacyLayout(Local).Candidates(Apps);
        var music = c.Single(x => x.Key == "music");
        var home = c.Single(x => x.Kind == LegacyKind.Home);
        var homeExe = $"\"{home.Exe}\"";
        // By its location.
        Assert.True(LegacyLayout.UninstallEntryMatches(music, music.Folder, $"{homeExe} --uninstall-app music"));
        Assert.True(LegacyLayout.UninstallEntryMatches(music, music.Folder + Path.DirectorySeparatorChar, null));
        Assert.False(LegacyLayout.UninstallEntryMatches(music, P("Downloads"), $"{homeExe} --uninstall-app music"));
        // Without a location: its own exe, or the app manager's --uninstall-app for that key.
        Assert.True(LegacyLayout.UninstallEntryMatches(music, null, $"\"{music.Exe}\" --uninstall"));
        Assert.True(LegacyLayout.UninstallEntryMatches(music, null, $"{homeExe} --uninstall-app music --quiet"));
        Assert.True(LegacyLayout.UninstallEntryMatches(music, "", "\"C:\\L\\ArctoliteLaunch.exe\" --uninstall-app music"));
        Assert.False(LegacyLayout.UninstallEntryMatches(music, null, $"{homeExe} --uninstall-app musical"));
        Assert.False(LegacyLayout.UninstallEntryMatches(music, null, "\"C:\\Evil\\Tool.exe\" --uninstall-app music"));
        Assert.False(LegacyLayout.UninstallEntryMatches(music, null, null));
        // Arctolite Home's own entry.
        Assert.True(LegacyLayout.UninstallEntryMatches(home, home.Folder, $"{homeExe} --uninstall"));
        Assert.True(LegacyLayout.UninstallEntryMatches(home, null, $"{homeExe} --uninstall"));
    }

    [Fact]
    public void SeparateCopiesDontGetASecondTile()
    {
        var l = new LegacyLayout(Local);
        Assert.True(l.IsSeparateAppCopy(P("Programs", "Arctolite", "Music", "ArctoliteMusic.exe")));
        Assert.False(l.IsSeparateAppCopy(P("Programs", "ArctoliteLaunch", "Arctolite.exe")));
        Assert.False(l.IsSeparateAppCopy(P("Programs", "ArctoliteOther", "x.exe")));
        Assert.False(l.IsSeparateAppCopy(null));
    }

    [Fact]
    public void ListsNamesForTheOffer()
    {
        Assert.Equal("", LegacyLayout.ListText(Array.Empty<string>()));
        Assert.Equal("Arctolite Home", LegacyLayout.ListText(new[] { "Arctolite Home" }));
        Assert.Equal("A, B and C", LegacyLayout.ListText(new[] { "A", "B", "C" }));
    }
}
