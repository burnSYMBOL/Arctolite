using Arctolite.Core.Install;

namespace Arctolite.Tests;

/// <summary>Uninstall › delete everything / Reset everything, and Arctolite in Windows' Default apps.</summary>
public class FootprintAndDefaultAppsTests
{
    static readonly string Root = Path.Combine(Path.GetTempPath(), "fp-test");
    static FootprintRoots Roots(string? portable = null) => new(
        Path.Combine(Root, "Local"), Path.Combine(Root, "Temp"), Path.Combine(Root, "Docs"), Path.Combine(Root, "Pics"), portable);

    static IReadOnlyList<DefaultAppType> Types() => DefaultApps.Types(new[] { ".jpg", ".png" }, new[] { ".mp4", ".mkv" }, new[] { ".mp3", ".mp4", ".flac" });

    static List<FootprintItem> All(string? portable = null)
    {
        var t = Types();
        return ArctoliteFootprint.All(Roots(portable), new[] { "Weather", "Player", "AI" },
            DefaultApps.KeysToRemove(t), DefaultApps.RegisteredNamesToRemove(), DefaultApps.ProgIdsToRemove(t));
    }

    static string L(string name) => Path.Combine(Root, "Local", name);

    [Fact]
    public void Footprint_lists_every_data_folder_including_legacy_names()
    {
        var folders = All().Where(i => i.Kind == FootprintKind.Folder && i.Scope == FootprintScope.Data).Select(i => i.Path).ToList();
        foreach (var name in new[] { "ArctoliteLaunch", "Arctolite", "LaunchGlass", "ArctoliteHome", "ArctoliteWeather", "ArctolitePlayer", "GlassPlayer", "GlassBrowser" })
            Assert.Contains(L(name), folders);
        // Temporary folders the apps make.
        Assert.Contains(All(), i => i.Kind == FootprintKind.TempPrefix && Path.GetFileName(i.Path) == "ArctoliteMail");
    }

    [Fact]
    public void Documents_are_kept_unless_ticked()
    {
        var all = All();
        var memos = Path.Combine(Root, "Docs", "Arctolite Voice Memos");
        Assert.DoesNotContain(ArctoliteFootprint.ForUninstall(all, deleteData: true, deleteDocuments: false), i => i.Path == memos);
        Assert.Contains(ArctoliteFootprint.ForUninstall(all, deleteData: true, deleteDocuments: true), i => i.Path == memos);
        Assert.DoesNotContain(ArctoliteFootprint.ForReset(all, deleteDocuments: false), i => i.Path == memos);
        Assert.Contains(ArctoliteFootprint.ForReset(all, deleteDocuments: true), i => i.Path == memos);
    }

    [Fact]
    public void Uninstall_keeping_settings_removes_only_windows_integration()
    {
        var keep = ArctoliteFootprint.ForUninstall(All(), deleteData: false, deleteDocuments: true);
        Assert.All(keep, i => Assert.Equal(FootprintScope.System, i.Scope));
        Assert.Contains(keep, i => i.Kind == FootprintKind.RegistryValue && i.Name == "ArctoliteLaunch"); // start at sign-in
        Assert.Contains(keep, i => i.Kind == FootprintKind.RegistryKey && i.Path == DefaultApps.BrowserClientKey);
        Assert.Contains(keep, i => i.Kind == FootprintKind.RegistryValue && i.Name == DefaultApps.RegisteredName);
        Assert.Contains(keep, i => i.Kind == FootprintKind.OpenWithValues && i.Name == "ArctolitePlayer.Media");
        Assert.Contains(keep, i => i.Kind == FootprintKind.ScheduledNotifications);
    }

    [Fact]
    public void Reset_everything_never_touches_windows_integration()
    {
        Assert.DoesNotContain(ArctoliteFootprint.ForReset(All(), true), i => i.Scope == FootprintScope.System);
    }

    [Fact]
    public void Folder_guard_only_allows_arctolite_folders_directly_in_a_root()
    {
        var r = Roots(Path.Combine(Root, "Usb", "ArctoliteLaunchData"));
        Assert.True(ArctoliteFootprint.IsSafeFolder(L("ArctoliteLaunch"), r));
        Assert.True(ArctoliteFootprint.IsSafeFolder(L("LaunchGlass"), r));
        Assert.True(ArctoliteFootprint.IsSafeFolder(L("GlassFiles"), r));
        Assert.True(ArctoliteFootprint.IsSafeFolder(Path.Combine(Root, "Temp", "arctolite-python-abc"), r));
        Assert.True(ArctoliteFootprint.IsSafeFolder(Path.Combine(Root, "Usb", "ArctoliteLaunchData"), r));
        Assert.False(ArctoliteFootprint.IsSafeFolder(Path.Combine(Root, "Local"), r)); // a root itself
        Assert.False(ArctoliteFootprint.IsSafeFolder(L("Microsoft"), r));
        Assert.False(ArctoliteFootprint.IsSafeFolder(Path.Combine(L("Microsoft"), "Arctolite"), r)); // not directly in a root
        Assert.False(ArctoliteFootprint.IsSafeFolder(Path.Combine(Root, "Elsewhere", "Arctolite"), r));
        Assert.False(ArctoliteFootprint.IsSafeFolder(L("Arctolite") + Path.DirectorySeparatorChar + ".." + Path.DirectorySeparatorChar + "Other", r));
        Assert.False(ArctoliteFootprint.IsSafeFolder("relative/Arctolite", r));
        // Every folder the footprint lists passes its own guard.
        Assert.All(All(Path.Combine(Root, "Usb", "ArctoliteLaunchData")).Where(i => i.Kind == FootprintKind.Folder), i => Assert.True(ArctoliteFootprint.IsSafeFolder(i.Path, r), i.Path));
    }

    [Fact]
    public void Describe_lists_only_what_is_there_once()
    {
        var all = All();
        var lines = ArctoliteFootprint.Describe(all.Where(i => i.Scope == FootprintScope.Data), i => i.Path == L("ArctoliteLaunch") || i.Kind == FootprintKind.TempPrefix);
        Assert.Equal(2, lines.Count); // settings, and one "Temporary files" for all the temp folders
    }

    [Fact]
    public void Cleanup_script_waits_retries_escapes_and_relaunches()
    {
        var s = ArctoliteFootprint.CleanupScript(new[] { @"C:\Users\a\AppData\Local\Arctolite", @"C:\100%\Arctolite" }, @"C:\P\ArctoliteLaunch", @"C:\P\Arctolite.exe", "--show");
        Assert.Equal(2, s.Split('\n').Count(l => l.Contains(@"rmdir /s /q ""C:\Users\a\AppData\Local\Arctolite""")));
        Assert.Contains(@"""C:\100%%\Arctolite""", s);
        Assert.Contains("ping 127.0.0.1", s);
        Assert.Contains("chcp 65001", s); // the script is UTF-8: non-ASCII user names must survive
        Assert.Contains(@"start """" ""C:\P\Arctolite.exe"" --show", s);
        Assert.DoesNotContain("start", ArctoliteFootprint.CleanupScript(new[] { "x" }, null, null).Replace("@echo", ""));
    }

    [Fact]
    public void Default_apps_cover_the_requested_types()
    {
        var t = Types().ToDictionary(x => x.ProgId);
        Assert.Equal("browser", t["Arctolite.Browser.HTML"].AppKey);
        Assert.Contains("https", t["Arctolite.Browser.HTML"].Protocols);
        Assert.Contains(".pdf", t["Arctolite.PDF"].Extensions);
        Assert.Equal("reader", t["Arctolite.PDF"].AppKey);
        Assert.Equal("reader", t["Arctolite.EPUB"].AppKey);
        Assert.Contains(".cbz", t["Arctolite.CBZ"].Extensions);
        Assert.Equal("photos", t["Arctolite.Image"].AppKey);
        Assert.Equal("player", t["Arctolite.Video"].AppKey);
        Assert.Equal("music", t["Arctolite.Audio"].AppKey);
        Assert.DoesNotContain(".mp4", t["Arctolite.Audio"].Extensions); // a video type stays with Player
        Assert.Equal("notes", t["Arctolite.Text"].AppKey);
        Assert.Contains(".ics", t["Arctolite.Calendar"].Extensions);
        Assert.Contains("mailto", t["Arctolite.Mail"].Protocols);
        Assert.Contains(".eml", t["Arctolite.Mail"].Extensions);
        // No extension is claimed twice.
        var exts = Types().SelectMany(x => x.Extensions).ToList();
        Assert.Equal(exts.Count, exts.Distinct().Count());
    }

    [Fact]
    public void Registration_plan_has_capabilities_progids_and_the_browser_entry()
    {
        var plan = DefaultApps.Plan(@"C:\P\Arctolite.exe", @"C:\P\a.ico,0", Types());
        string? V(string key, string name) => plan.LastOrDefault(w => w.Key == key && w.Name == name)?.Value;
        Assert.Equal(DefaultApps.CapabilitiesKey, V(DefaultApps.RegisteredApplicationsKey, "Arctolite"));
        Assert.Equal("Arctolite.PDF", V(DefaultApps.CapabilitiesKey + @"\FileAssociations", ".pdf"));
        Assert.Equal("Arctolite.Browser.HTML", V(DefaultApps.CapabilitiesKey + @"\URLAssociations", "https"));
        Assert.Equal("Arctolite.Mail", V(DefaultApps.CapabilitiesKey + @"\URLAssociations", "mailto"));
        Assert.Equal(@"""C:\P\Arctolite.exe"" --browser ""%1""", V(@"Software\Classes\Arctolite.Browser.HTML\shell\open\command", ""));
        Assert.Equal(@"""C:\P\Arctolite.exe"" --reader ""%1""", V(@"Software\Classes\Arctolite.PDF\shell\open\command", ""));
        Assert.Equal(@"C:\P\a.ico,0", V(@"Software\Classes\Arctolite.Image\DefaultIcon", ""));
        Assert.Equal("Arctolite Browser", V(DefaultApps.BrowserClientKey, ""));
        Assert.Equal(@"""C:\P\Arctolite.exe"" --browser", V(DefaultApps.BrowserClientKey + @"\shell\open\command", ""));
        Assert.Equal(DefaultApps.BrowserClientKey + @"\Capabilities", V(DefaultApps.RegisteredApplicationsKey, "Arctolite Browser"));
        Assert.Equal("Arctolite.Browser.HTML", V(DefaultApps.BrowserClientKey + @"\Capabilities\URLAssociations", "http"));
        Assert.Contains(plan, w => w.Key == @"Software\Classes\.pdf\OpenWithProgids" && w.Name == "Arctolite.PDF");
        Assert.Equal("ms-settings:defaultapps?registeredAppUser=Arctolite", DefaultApps.SettingsUri);
    }

    [Fact]
    public void Status_reads_windows_choice_including_older_progids()
    {
        var t = Types().ToDictionary(x => x.ProgId);
        var choices = new Dictionary<string, string> { ["https"] = "Arctolite.Browser.HTML", ["http"] = "ChromeHTML", [".jpg"] = "ArctolitePhotos.Image", [".png"] = "Arctolite.Image" };
        string? C(string k) => choices.TryGetValue(k, out var v) ? v : null;
        Assert.Equal((2, 2), DefaultApps.Status(t["Arctolite.Image"], C));
        var browser = DefaultApps.Status(t["Arctolite.Browser.HTML"], C);
        Assert.Equal(1, browser.ours);
        Assert.Equal(0, DefaultApps.Status(t["Arctolite.PDF"], C).ours);
        Assert.False(DefaultApps.IsArctoliteChoice(null, t["Arctolite.PDF"]));
    }

    [Fact]
    public void Arguments_from_windows_go_to_the_right_app()
    {
        var t = Types();
        Assert.Equal(new[] { "--browser", "https://example.com/a?b=1" }, DefaultApps.Normalize(new[] { "https://example.com/a?b=1" }, t));
        Assert.Equal(new[] { "--mail", "mailto:a@b.c" }, DefaultApps.Normalize(new[] { "mailto:a@b.c" }, t));
        Assert.Equal(new[] { "--reader", @"C:\Books\A Book.PDF" }, DefaultApps.Normalize(new[] { @"C:\Books\A Book.PDF" }, t));
        Assert.Equal(new[] { "--reader", "x.cbz" }, DefaultApps.Normalize(new[] { "x.cbz" }, t));
        Assert.Equal(new[] { "--photos", "a.png" }, DefaultApps.Normalize(new[] { "a.png" }, t));
        Assert.Equal(new[] { "--player", "a.mp4", "b.mkv" }, DefaultApps.Normalize(new[] { "a.mp4", "b.mkv" }, t));
        Assert.Equal(new[] { "--music", "a.flac" }, DefaultApps.Normalize(new[] { "a.flac" }, t));
        Assert.Equal(new[] { "--notes", "readme.txt" }, DefaultApps.Normalize(new[] { "readme.txt" }, t));
        Assert.Equal(new[] { "--calendar", "x.ics" }, DefaultApps.Normalize(new[] { "x.ics" }, t));
        Assert.Equal(new[] { "--mail", "m.eml" }, DefaultApps.Normalize(new[] { "m.eml" }, t));
        Assert.Equal(new[] { "--files", "D:\\Stuff" }, DefaultApps.Normalize(new[] { "D:\\Stuff" }, t, _ => true));
        // A command line with a switch (the registered commands, shortcuts, toasts) is left as it is.
        Assert.Equal(new[] { "--reader", "a.pdf" }, DefaultApps.Normalize(new[] { "--reader", "a.pdf" }, t));
        Assert.Equal(new[] { "arctolite-clock:alarm" }, DefaultApps.Normalize(new[] { "arctolite-clock:alarm" }, t));
        Assert.Equal(new[] { "unknown.xyz" }, DefaultApps.Normalize(new[] { "unknown.xyz" }, t));
        Assert.Equal("https://a.b/", DefaultApps.BrowserTarget("https://a.b/"));
    }
}
