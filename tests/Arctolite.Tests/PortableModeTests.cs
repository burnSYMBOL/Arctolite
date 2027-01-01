using Arctolite.Core.Install;
using Arctolite.Core.Settings;

namespace Arctolite.Tests;

/// <summary>Portable mode: how a copy knows it's portable, where it keeps data, and what it never touches.</summary>
public class PortableModeTests
{
    static readonly string Usb = Path.Combine(Path.GetTempPath(), "pm-test", "USB", "Arctolite");
    static readonly string Local = Path.Combine(Path.GetTempPath(), "pm-test", "Local");

    static PortableTrigger Detect(string exe, string[]? files = null, string[]? dirs = null, string? installDir = null)
    {
        var f = new HashSet<string>((files ?? Array.Empty<string>()).Select(n => Path.Combine(Usb, n)), StringComparer.OrdinalIgnoreCase);
        var d = new HashSet<string>((dirs ?? Array.Empty<string>()).Select(n => Path.Combine(Usb, n)), StringComparer.OrdinalIgnoreCase);
        return PortableMode.Detect(Usb, exe, f.Contains, d.Contains, installDir);
    }

    [Fact]
    public void Plain_exe_without_markers_is_not_portable() =>
        Assert.Equal(PortableTrigger.None, Detect("Arctolite.exe"));

    [Theory]
    [InlineData("portable.txt")]
    [InlineData("PORTABLE.TXT")]
    [InlineData("portable")]
    [InlineData("portable.txt.txt")]
    public void Marker_file_beside_the_exe_makes_it_portable(string marker) =>
        Assert.Equal(PortableTrigger.MarkerFile, Detect("Arctolite.exe", files: new[] { marker }));

    [Fact]
    public void Older_marker_and_existing_data_folder_still_count()
    {
        Assert.Equal(PortableTrigger.LegacyMarkerFile, Detect("Arctolite.exe", files: new[] { "ArctoliteLaunch.portable" }));
        Assert.Equal(PortableTrigger.DataFolder, Detect("Arctolite.exe", dirs: new[] { "ArctoliteLaunchData" }));
        // A marker *folder* named portable.txt is not a marker file.
        Assert.Equal(PortableTrigger.None, Detect("Arctolite.exe", dirs: new[] { "portable.txt" }));
    }

    [Theory]
    [InlineData("Arctolite-Portable.exe", true)]
    [InlineData("ArctolitePortable.exe", true)]
    [InlineData("Arctolite-Portable-ARM64 (1).exe", true)]
    [InlineData(@"E:\Tools\arctolite-portable.EXE", true)]
    [InlineData("Arctolite.exe", false)]
    [InlineData("Arctolite-x64.exe", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Exe_name_can_ask_for_portable(string? name, bool portable)
    {
        Assert.Equal(portable, PortableMode.IsPortableExeName(name));
        if (!string.IsNullOrEmpty(name)) Assert.Equal(portable ? PortableTrigger.ExeName : PortableTrigger.None, Detect(name));
    }

    [Fact]
    public void Marker_wins_over_name_and_installed_copy_is_never_portable()
    {
        Assert.Equal(PortableTrigger.MarkerFile, Detect("Arctolite-Portable.exe", files: new[] { "portable.txt" }));
        // A stray marker (or a renamed exe) in the install folder doesn't turn the installed copy portable.
        Assert.Equal(PortableTrigger.None, Detect("Arctolite-Portable.exe", files: new[] { "portable.txt" }, installDir: Usb + Path.DirectorySeparatorChar));
    }

    [Fact]
    public void Detection_survives_a_failing_file_system()
    {
        var t = PortableMode.Detect(Usb, "Arctolite.exe", _ => throw new IOException("drive gone"), _ => throw new UnauthorizedAccessException());
        Assert.Equal(PortableTrigger.None, t);
        Assert.Equal(PortableTrigger.ExeName, PortableMode.Detect(Usb, "Arctolite-Portable.exe", _ => throw new IOException(), _ => throw new IOException()));
        Assert.Equal(PortableTrigger.None, PortableMode.Detect("", "Arctolite-Portable.exe", _ => true, _ => true));
    }

    [Fact]
    public void Data_lives_beside_a_portable_exe()
    {
        Assert.Equal(Path.Combine(Usb, "ArctoliteLaunchData"), PortableMode.DataDir(true, Usb, Local));
        Assert.Equal(Path.Combine(Local, "ArctoliteLaunch"), PortableMode.DataDir(false, Usb, Local));
    }

    [Fact]
    public void Apps_data_goes_beside_the_exe_for_new_portable_copies_and_stays_put_for_old_ones()
    {
        var data = Path.Combine(Usb, "ArctoliteLaunchData");
        var apps = Path.Combine(data, "Apps");
        var localApps = Path.Combine(Local, "Arctolite");
        // Installed / not portable: %LOCALAPPDATA%\Arctolite.
        Assert.Equal(localApps, PortableMode.AppsRoot(false, data, Local, _ => true, _ => true));
        // A brand-new portable copy (nothing yet): beside the exe.
        Assert.Equal(apps, PortableMode.AppsRoot(true, data, Local, _ => false, _ => false));
        // It has run since 3.8 (the Apps folder exists): beside the exe.
        Assert.Equal(apps, PortableMode.AppsRoot(true, data, Local, _ => true, d => d == apps));
        // A portable copy from before 3.8 (settings but no Apps folder): its notes and mail stay where they are.
        Assert.Equal(localApps, PortableMode.AppsRoot(true, data, Local, f => f == Path.Combine(data, "settings.json"), _ => false));
    }

    [Fact]
    public void Restrict_turns_off_startup_shortcuts_and_pin_prompts()
    {
        var s = new AppSettings();
        s.Startup.LaunchAtLogin = true;
        s.General.StartMenuShortcut = true;
        s.General.PendingTaskbarPin = true;
        s.General.PinPromptDone = false;
        Assert.True(PortableMode.Restrict(s));
        Assert.False(s.Startup.LaunchAtLogin);
        Assert.False(s.General.StartMenuShortcut);
        Assert.False(s.General.PendingTaskbarPin);
        Assert.True(s.General.PinPromptDone);
        Assert.False(PortableMode.Restrict(s)); // nothing left to change
    }

    [Fact]
    public void Marker_and_folder_names_match_the_release_zip()
    {
        // build.sh ships installer/portable/portable.txt beside Arctolite.exe; the data folder is ArctoliteLaunchData.
        Assert.Equal("portable.txt", PortableMode.MarkerFile);
        Assert.Equal("ArctoliteLaunchData", PortableMode.DataFolderName);
    }

    // Reset everything in a portable copy (e.g. on a USB stick) must never reach an installed copy's data on the PC.
    static List<FootprintItem> Footprint(string? portable, string? portableApps = null) =>
        ArctoliteFootprint.All(new FootprintRoots(Local, Path.Combine(Local, "Temp"), Path.Combine(Local, "Docs"), Path.Combine(Local, "Pics"), portable, portableApps),
            new[] { "Weather" }, Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>());

    [Fact]
    public void Portable_reset_only_removes_the_portable_copys_own_folders()
    {
        var data = Path.Combine(Usb, "ArctoliteLaunchData");
        var reset = ArctoliteFootprint.ForReset(Footprint(data, Path.Combine(data, "Apps")), deleteDocuments: false)
            .Where(i => i.Kind == FootprintKind.Folder).Select(i => i.Path).ToList();
        Assert.Equal(new[] { data }, reset);
        var roots = new FootprintRoots(Local, Path.Combine(Local, "Temp"), Path.Combine(Local, "Docs"), Path.Combine(Local, "Pics"), data);
        Assert.True(ArctoliteFootprint.IsSafeFolder(data, roots));

        // A pre-3.8 portable copy whose apps' data is still in %LOCALAPPDATA%\Arctolite: that folder too, nothing else local.
        var legacy = ArctoliteFootprint.ForReset(Footprint(data, Path.Combine(Local, "Arctolite")), deleteDocuments: false)
            .Where(i => i.Kind == FootprintKind.Folder).Select(i => i.Path).ToList();
        Assert.Equal(new[] { data, Path.Combine(Local, "Arctolite") }, legacy);
        Assert.DoesNotContain(Path.Combine(Local, "ArctoliteLaunch"), legacy);

        // Not portable: the usual local folders.
        Assert.Contains(Path.Combine(Local, "ArctoliteLaunch"), Footprint(null).Select(i => i.Path));
    }
}
