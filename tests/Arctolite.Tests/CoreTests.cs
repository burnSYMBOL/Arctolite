using Arctolite.Core.Discovery;
using Arctolite.Core.Layout;
using Arctolite.Core.Models;
using Arctolite.Core.Persistence;
using Arctolite.Core.Search;
using Arctolite.Core.Settings;

namespace Arctolite.Tests;

public class LayoutEngineTests
{
    static LayoutEngine Make(int apps, int capacity = 4, bool auto = true)
    {
        var e = new LayoutEngine(new LayoutDoc(), capacity, auto);
        e.Sync(Enumerable.Range(0, apps).Select(i => "app" + i));
        return e;
    }

    static string[] PageApps(LayoutEngine e, int p) => e.Page(p).Tiles.OrderBy(t => t.Slot).Select(t => t.AppId ?? "F:" + t.Folder!.Name).ToArray();

    [Fact]
    public void Shrinking_then_growing_the_grid_keeps_pages_full()
    {
        foreach (bool auto in new[] { true, false })
        {
            var e = Make(20, 20, auto);
            Assert.Equal(1, e.PageCount);
            e.SetCapacity(3);
            Assert.Equal(7, e.PageCount);
            e.SetCapacity(20);
            e.Pack(); // what the launcher does after you change rows or columns
            Assert.Equal(1, e.PageCount); // not 7 pages of 3
            Assert.Equal(Enumerable.Range(0, 20).Select(i => "app" + i).ToArray(), PageApps(e, 0));
        }
    }

    [Fact]
    public void Sync_paginates_new_apps()
    {
        var e = Make(10);
        Assert.Equal(3, e.PageCount);
        Assert.Equal(new[] { "app0", "app1", "app2", "app3" }, PageApps(e, 0));
        Assert.Equal(new[] { "app8", "app9" }, PageApps(e, 2));
    }

    [Fact]
    public void Smart_folders_survive_normalize_and_refuse_apps()
    {
        var e = Make(3);
        e.InsertTile(TileModel.ForSmartFolder("recent", "Recently used"), 0, 3);
        e.Normalize();
        var smart = e.Doc.Pages.SelectMany(p => p.Tiles).Single(t => t.Folder?.IsSmart == true);
        Assert.Empty(smart.Folder!.AppIds);
        Assert.False(e.AddToFolder(smart.Id, "app0"));
        Assert.NotNull(e.FindApp("app0"));
        // Sync never touches it, and a clone keeps the kind.
        e.Sync(new[] { "app0", "app1" });
        Assert.Equal("recent", e.FindTile(smart.Id)!.Value.Tile.DeepClone().Folder!.Smart);
    }

    [Fact]
    public void Sync_manual_mode_keeps_placed_apps_and_adds_only_requested()
    {
        var e = new LayoutEngine(new LayoutDoc(), 4, true);
        // Empty home: nothing requested, nothing added even though 3 apps are installed.
        Assert.False(e.Sync(new[] { "a", "b", "c" }, Array.Empty<string>()));
        Assert.Empty(e.Doc.AllAppIds());
        // Request two.
        Assert.True(e.Sync(new[] { "a", "b", "c" }, new[] { "b", "c" }));
        Assert.Equal(new[] { "b", "c" }, PageApps(e, 0));
        // b uninstalled: removed. c stays although no longer requested. A request for an uninstalled app is ignored.
        Assert.True(e.Sync(new[] { "a", "c" }, new[] { "zzz" }));
        Assert.Equal(new[] { "c" }, PageApps(e, 0));
    }

    [Fact]
    public void Sync_removes_uninstalled_and_appends_new()
    {
        var e = Make(5);
        e.Sync(new[] { "app0", "app2", "app3", "app4", "new" });
        // Like iPadOS: removing an app leaves a gap at the end of its page; it does not pull apps back from later pages.
        Assert.Equal(new[] { "app0", "app2", "app3" }, PageApps(e, 0));
        Assert.Equal(new[] { "app4", "new" }, PageApps(e, 1));
    }

    [Fact]
    public void Move_into_full_page_cascades_overflow()
    {
        var e = Make(8);
        var tile = e.FindApp("app7")!.Value.Tile;
        e.MoveTile(tile.Id, 0, 1);
        Assert.Equal(new[] { "app0", "app7", "app1", "app2" }, PageApps(e, 0));
        Assert.Equal(new[] { "app3", "app4", "app5", "app6" }, PageApps(e, 1));
    }

    [Fact]
    public void Move_to_new_page_creates_it()
    {
        var e = Make(4);
        var tile = e.FindApp("app0")!.Value.Tile;
        e.MoveTile(tile.Id, 1, 0);
        Assert.Equal(2, e.PageCount);
        Assert.Equal(new[] { "app0" }, PageApps(e, 1));
        Assert.Equal(new[] { "app1", "app2", "app3" }, PageApps(e, 0));
    }

    [Fact]
    public void Free_mode_swaps_on_occupied_slot()
    {
        var e = Make(3, 4, auto: false);
        var a = e.FindApp("app0")!.Value.Tile;
        e.MoveTile(a.Id, 0, 2);
        Assert.Equal(new[] { "app2", "app1", "app0" }, PageApps(e, 0));
        var b = e.FindApp("app1")!.Value.Tile;
        e.MoveTile(b.Id, 0, 3);
        Assert.Equal(3, e.TileAt(0, 3) is null ? -1 : e.TileAt(0, 3)!.Slot);
        Assert.Null(e.TileAt(0, 1));
    }

    [Fact]
    public void Create_folder_add_and_collapse()
    {
        var e = Make(4);
        var target = e.FindApp("app1")!.Value.Tile;
        var folder = e.CreateFolder(target.Id, "app3", "Work")!;
        Assert.True(folder.IsFolder);
        Assert.Equal(new[] { "app1", "app3" }, folder.Folder!.AppIds);
        Assert.Equal(new[] { "app0", "F:Work", "app2" }, PageApps(e, 0));
        Assert.True(e.AddToFolder(folder.Id, "app0"));
        Assert.Equal(new[] { "F:Work", "app2" }, PageApps(e, 0));
        e.RemoveFromFolder(folder.Id, "app1");
        e.RemoveFromFolder(folder.Id, "app3");
        e.Normalize();
        Assert.Equal(new[] { "app0", "app2" }, PageApps(e, 0)); // single-app folder collapsed back to the app
    }

    [Fact]
    public void Capacity_shrink_reflows_all_tiles()
    {
        var e = Make(8, 4);
        e.SetCapacity(3);
        Assert.Equal(3, e.PageCount);
        Assert.Equal(8, e.Doc.AllAppIds().Count());
        Assert.All(e.Doc.Pages, p => Assert.True(p.Tiles.Count <= 3));
    }

    [Fact]
    public void Delete_page_keeps_its_apps()
    {
        var e = Make(8);
        e.DeletePage(0);
        Assert.Equal(8, e.Doc.AllAppIds().Count());
        Assert.Equal(new[] { "app4", "app5", "app6", "app7" }, PageApps(e, 0));
    }

    [Fact]
    public void Undo_redo_round_trip()
    {
        var e = Make(4);
        var h = new LayoutHistory();
        h.Record(e.Doc.DeepClone());
        e.MoveTile(e.FindApp("app3")!.Value.Tile.Id, 0, 0);
        var before = e.Doc.DeepClone();
        e.Replace(h.Undo(e.Doc)!);
        Assert.Equal(new[] { "app0", "app1", "app2", "app3" }, PageApps(e, 0));
        e.Replace(h.Redo(e.Doc)!);
        Assert.Equal(before.Pages[0].Tiles.Select(t => t.AppId), PageApps(e, 0));
    }

    [Fact]
    public void Sort_alphabetical_and_category_folders()
    {
        var e = new LayoutEngine(new LayoutDoc(), 10, true);
        e.Sync(new[] { "c", "a", "b", "d" });
        var info = new Dictionary<string, SortInfo>
        {
            ["a"] = new("Zeta", "Games", null, null, 0),
            ["b"] = new("Alpha", "Games", null, null, 5),
            ["c"] = new("Mid", "Office", null, null, 1),
            ["d"] = new("Beta", "Media", null, null, 2),
        };
        e.ApplyOrder(LayoutSorter.Sort(e.AllTilesInOrder(), SortMode.Alphabetical, id => info[id]));
        Assert.Equal(new[] { "b", "d", "c", "a" }, PageApps(e, 0));
        e.ApplyOrder(LayoutSorter.Sort(e.AllTilesInOrder(), SortMode.CategoryFolders, id => info[id]));
        Assert.Equal(new[] { "F:Games", "d", "c" }, PageApps(e, 0));
    }
}

public class SearchTests
{
    static SearchIndex Index()
    {
        var idx = new SearchIndex();
        SearchDoc D(string id, string name, string? exe = null, string? pub = null, int launches = 0, params string[] aliases) =>
            new(id, name, aliases, Array.Empty<string>(), "Other", exe, pub, launches, null, false);
        idx.Rebuild(new[]
        {
            D("vsc", "Visual Studio Code", "Code.exe", "Microsoft"),
            D("vs", "Visual Studio 2022", "devenv.exe", "Microsoft"),
            D("ff", "Firefox", "firefox.exe", "Mozilla"),
            D("np", "Notepad", "notepad.exe", "Microsoft", 0, "text editor"),
            D("od", "OneDrive"),
        });
        return idx;
    }

    [Fact] public void Prefix_beats_substring() => Assert.Equal("ff", Index().Search("fire")[0].Id);
    [Fact] public void Typo_tolerance() => Assert.Equal("ff", Index().Search("firefx")[0].Id);
    [Fact] public void Transposition() => Assert.Equal("np", Index().Search("ntoepad")[0].Id);
    [Fact] public void Initials() => Assert.Equal("vsc", Index().Search("vsc")[0].Id);
    [Fact] public void Executable_name() => Assert.Equal("vs", Index().Search("devenv")[0].Id);
    [Fact] public void Alias() => Assert.Equal("np", Index().Search("text editor")[0].Id);
    [Fact] public void CamelCase_word() => Assert.Equal("od", Index().Search("drive")[0].Id);
    [Fact] public void No_match_returns_empty() => Assert.Empty(Index().Search("zzzzqqq"));
}

public class PersistenceTests
{
    static string TempFile() => Path.Combine(Path.GetTempPath(), "lg-test-" + Guid.NewGuid().ToString("N"), "settings.json");

    [Fact]
    public void Save_then_load_round_trips_and_keeps_backup()
    {
        var path = TempFile();
        var store = new JsonStore<AppSettings>(path, Migrations.MigrateSettings);
        var s = new AppSettings(); s.Layout.IconSize = 120;
        store.Save(s);
        s.Layout.IconSize = 130;
        store.Save(s);
        var (loaded, outcome) = store.Load();
        Assert.Equal(LoadOutcome.Loaded, outcome);
        Assert.Equal(130, loaded.Layout.IconSize);
        Assert.True(File.Exists(store.BackupPath));
    }

    [Fact]
    public void Corrupt_file_recovers_from_backup()
    {
        var path = TempFile();
        var store = new JsonStore<AppSettings>(path, Migrations.MigrateSettings);
        var s = new AppSettings(); s.Layout.IconSize = 111;
        store.Save(s);
        s.Layout.IconSize = 122;
        store.Save(s);                     // backup now holds 111
        File.WriteAllText(path, "{ not json");
        var (loaded, outcome) = store.Load();
        Assert.Equal(LoadOutcome.RecoveredFromBackup, outcome);
        Assert.Equal(111, loaded.Layout.IconSize);
    }

    [Fact]
    public void Corrupt_without_backup_resets()
    {
        var path = TempFile();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "garbage");
        var (_, outcome) = new JsonStore<AppSettings>(path).Load();
        Assert.Equal(LoadOutcome.ResetToDefaults, outcome);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void Sanitizer_clamps_values()
    {
        var s = new AppSettings();
        s.Layout.IconSize = 99999; s.Layout.LandscapeRows = -3; s.General.AccentColor = "red"; s.Wallpaper.Blur = double.NaN;
        s.Keyboard.HotkeyModifiers = 0;
        SettingsSanitizer.Sanitize(s);
        Assert.Equal(220, s.Layout.IconSize);
        Assert.Equal(1, s.Layout.LandscapeRows);
        Assert.Equal("#FF15CEEB", s.General.AccentColor);
        Assert.Equal(40, s.Wallpaper.Blur);
        Assert.False(s.Keyboard.HotkeyEnabled);
    }

    [Fact]
    public void Sanitizer_repairs_glass_files_settings()
    {
        var s = new AppSettings { Files = null! };
        SettingsSanitizer.Sanitize(s);
        Assert.NotNull(s.Files);
        Assert.True(s.Files.UseGlassFiles);
        Assert.True(s.Files.OfferSideBySide);
        s.Files.TileSize = double.PositiveInfinity; s.Files.View = (FilesView)42; s.Files.Sort = (FilesSort)(-1);
        SettingsSanitizer.Sanitize(s);
        Assert.Equal(132, s.Files.TileSize);
        Assert.Equal(FilesView.Tiles, s.Files.View);
        Assert.Equal(FilesSort.Name, s.Files.Sort);
        s.Files.TileSize = 5000;
        SettingsSanitizer.Sanitize(s);
        Assert.Equal(220, s.Files.TileSize);
    }

    [Fact]
    public void Native_icons_are_the_default()
    {
        Assert.Equal(IconStyle.Native, new LayoutSettings().IconStyle);
        var s = SettingsSanitizer.Sanitize(new AppSettings());
        Assert.Equal(IconStyle.Native, s.Layout.IconStyle);
        s.Layout.IconStyle = (IconStyle)42; s.Layout.NativeMigrated = true;
        SettingsSanitizer.Sanitize(s);
        Assert.Equal(IconStyle.Native, s.Layout.IconStyle);
    }

    [Theory]
    [InlineData(false)] // a 1.4 file (before the squircle switch)
    [InlineData(true)]  // a 1.5 – 2.3 file (squircles)
    public void Sanitizer_switches_existing_setups_to_native_icons_once(bool squircleMigrated)
    {
        var s = new AppSettings();
        s.Layout.IconStyle = IconStyle.Squircle; s.Layout.SquircleMigrated = squircleMigrated; s.Layout.NativeMigrated = false;
        var profile = new LayoutProfile { Name = "Work", Layout = new LayoutSettings { IconStyle = IconStyle.Squircle } };
        s.Profiles.Add(profile);
        SettingsSanitizer.Sanitize(s);
        Assert.Equal(IconStyle.Native, s.Layout.IconStyle);
        Assert.True(s.Layout.NativeMigrated);
        Assert.Equal(IconStyle.Squircle, s.Profiles[0].Layout.IconStyle); // a saved profile keeps its own shape
        Assert.True(s.Profiles[0].Layout.NativeMigrated);
        s.Layout.IconStyle = IconStyle.Squircle; // a later choice sticks
        SettingsSanitizer.Sanitize(s);
        Assert.Equal(IconStyle.Squircle, s.Layout.IconStyle);
    }

    [Fact]
    public void Sanitizer_gives_widgets_more_vertical_room_once()
    {
        Assert.Equal(WidgetSettings.DefaultVerticalGap, new WidgetSettings().VerticalGap);
        var s = new AppSettings();
        s.Widgets.VerticalGap = 20; s.Widgets.VerticalGapMigrated = false; // a 2.3 file on the old default
        SettingsSanitizer.Sanitize(s);
        Assert.Equal(WidgetSettings.DefaultVerticalGap, s.Widgets.VerticalGap);
        s.Widgets.VerticalGap = 20; // picked afterwards: sticks
        SettingsSanitizer.Sanitize(s);
        Assert.Equal(20, s.Widgets.VerticalGap);

        var custom = new AppSettings();
        custom.Widgets.VerticalGap = 12; custom.Widgets.VerticalGapMigrated = false; // a gap picked before: untouched
        SettingsSanitizer.Sanitize(custom);
        Assert.Equal(12, custom.Widgets.VerticalGap);
        custom.Widgets.VerticalGap = double.NaN;
        SettingsSanitizer.Sanitize(custom);
        Assert.Equal(WidgetSettings.DefaultVerticalGap, custom.Widgets.VerticalGap);
    }

    [Fact]
    public void Sanitizer_turns_default_yellow_notes_frosted_blue_once()
    {
        var s = new AppSettings();
        s.Widgets.DefaultsAdded = true; s.Widgets.NotesFrostMigrated = false; s.Widgets.NotesDarkMigrated = true; // 2.4's step on its own
        var plain = WidgetItem.Make(WidgetKind.Notes, WidgetSize.Medium, WidgetSide.Right); // never coloured = old yellow default
        var pink = WidgetItem.Make(WidgetKind.Notes, WidgetSize.Small, WidgetSide.Right); pink.Color = "#D9FF8FB1";
        var yellow = WidgetItem.Make(WidgetKind.Notes, WidgetSize.Small, WidgetSide.Right); yellow.Color = "#D9FFD54F"; // picked by hand
        var glass = WidgetItem.Make(WidgetKind.Notes, WidgetSize.Small, WidgetSide.Right); glass.Color = "none";
        var clock = WidgetItem.Make(WidgetKind.Clock, WidgetSize.Small, WidgetSide.Left);
        s.Widgets.Items.AddRange(new[] { plain, pink, yellow, glass, clock });
        SettingsSanitizer.Sanitize(s);
        Assert.Equal(WidgetItem.FrostNote, plain.Color);
        Assert.Equal("#D9FF8FB1", pink.Color);
        Assert.Equal("#D9FFD54F", yellow.Color);
        Assert.Equal("none", glass.Color);
        Assert.Null(clock.Color);
        Assert.True(s.Widgets.NotesFrostMigrated);
        plain.Color = "#D9FFD54F"; // switched back to yellow afterwards: sticks
        SettingsSanitizer.Sanitize(s);
        Assert.Equal("#D9FFD54F", plain.Color);
        glass.Color = WidgetItem.FrostNote; // "frost" survives the colour check
        SettingsSanitizer.Sanitize(s);
        Assert.Equal(WidgetItem.FrostNote, glass.Color);
    }

    [Fact]
    public void Sanitizer_opens_the_launcher_at_sign_in_once_and_then_respects_the_choice()
    {
        var s = new AppSettings();
        s.Startup.ShowAtLogin = false; s.Startup.ShowAtLoginMigrated = false; // a 2.2 settings file
        SettingsSanitizer.Sanitize(s);
        Assert.True(s.Startup.ShowAtLogin);
        s.Startup.ShowAtLogin = false; // turned off afterwards: sticks
        SettingsSanitizer.Sanitize(s);
        Assert.False(s.Startup.ShowAtLogin);
    }

    [Fact]
    public void Sanitizer_repairs_widget_settings()
    {
        var s = new AppSettings { Widgets = null! };
        SettingsSanitizer.Sanitize(s);
        Assert.True(s.Widgets.ShowCalendar && s.Widgets.ShowWeather);
        s.Widgets.Latitude = 200; s.Widgets.Longitude = double.NaN; s.Widgets.WeatherMode = (WeatherLocationMode)9;
        SettingsSanitizer.Sanitize(s);
        Assert.Null(s.Widgets.Latitude);
        Assert.Null(s.Widgets.Longitude);
        Assert.Equal(WeatherLocationMode.Network, s.Widgets.WeatherMode);
    }

    [Fact]
    public void Home_sources_are_cleaned_and_all_means_no_filter()
    {
        var s = new AppSettings();
        s.Layout.HomeSources = new() { "Store", "Nope", "Store", "Games" };
        SettingsSanitizer.Sanitize(s);
        Assert.Equal(new[] { "Store", "Games" }, s.Layout.HomeSources);
        s.Layout.HomeSources = HomeSource.All.ToList();
        SettingsSanitizer.Sanitize(s);
        Assert.Null(s.Layout.HomeSources);
        Assert.Equal(HomeSource.Games, HomeSource.Of("Steam"));
        Assert.Equal(HomeSource.StartMenu, HomeSource.Of("Portable"));
        Assert.Null(HomeSource.Of("Custom"));
    }

    [Fact]
    public void Old_default_label_font_moves_to_the_ios_font()
    {
        var s = new AppSettings();
        s.Layout.LabelFont = "Segoe UI Variable Text";
        SettingsSanitizer.Sanitize(s);
        Assert.Equal("iOS (San Francisco)", s.Layout.LabelFont);
        s.Layout.LabelFont = "Comic Sans MS";
        SettingsSanitizer.Sanitize(s);
        Assert.Equal("Comic Sans MS", s.Layout.LabelFont);
        s.Layout.IconGlass = 5;
        SettingsSanitizer.Sanitize(s);
        Assert.Equal(0.8, s.Layout.IconGlass);
    }

    [Fact]
    public void Widgets_get_the_default_set_once_and_are_cleaned()
    {
        var s = new AppSettings();
        SettingsSanitizer.Sanitize(s);
        Assert.Equal(new[] { WidgetKind.Calendar, WidgetKind.Weather, WidgetKind.NowPlaying }, s.Widgets.Items.Select(i => i.Kind));
        Assert.All(s.Widgets.Items, i => Assert.Equal(WidgetSide.Left, i.Side));
        s.Widgets.Items.Clear(); // the user removed them all: they don't come back
        SettingsSanitizer.Sanitize(s);
        Assert.Empty(s.Widgets.Items);
        var bad = new WidgetItem { Id = "x", Kind = (WidgetKind)99, Size = (WidgetSize)7, Page = -4, Color = "nope" };
        s.Widgets.Items.Add(bad);
        s.Widgets.Items.Add(new WidgetItem { Id = "x", Kind = WidgetKind.Timer });
        s.Widgets.Scale = 9;
        SettingsSanitizer.Sanitize(s);
        Assert.Equal(WidgetKind.Notes, bad.Kind);
        Assert.Equal(WidgetSize.Medium, bad.Size);
        Assert.Null(bad.Page);
        Assert.Null(bad.Color);
        Assert.Equal(2, s.Widgets.Items.Select(i => i.Id).Distinct().Count());
        Assert.Equal(1.4, s.Widgets.Scale);
    }

    [Fact]
    public void Old_widget_switches_carry_over()
    {
        var s = new AppSettings();
        s.Widgets.ShowWeather = false;
        SettingsSanitizer.Sanitize(s);
        Assert.DoesNotContain(s.Widgets.Items, i => i.Kind == WidgetKind.Weather);
        Assert.Contains(s.Widgets.Items, i => i.Kind == WidgetKind.Calendar);
    }

    [Fact]
    public void Old_player_positions_still_load()
    {
        var json = "{\"Player\":{\"Positions\":{\"C:\\\\a.mkv\":123456}}}";
        var s = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(json)!;
        Assert.Equal(123456, s.Player.Positions["C:\\a.mkv"].Ms);
        var round = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(System.Text.Json.JsonSerializer.Serialize(s))!;
        Assert.Equal(123456, round.Player.Positions["C:\\a.mkv"].Ms);
    }

    [Fact]
    public void Backup_import_drops_invalid_shortcuts()
    {
        var data = new UserData();
        data.CustomEntries.Add(new AppEntry { Id = "custom:1", Name = "Good", Kind = EntryKind.Website, Target = "https://example.com", IsCustom = true });
        data.CustomEntries.Add(new AppEntry { Id = "custom:2", Name = "Bad", Kind = EntryKind.Uri, Target = "javascript:alert(1)", IsCustom = true });
        data.CustomEntries.Add(new AppEntry { Id = "custom:3", Name = "Bad\nname", Kind = EntryKind.Executable, Target = "C:\\x.exe", IsCustom = true });
        var json = BackupBundle.Export(new AppSettings(), new LayoutStore(), data, "1.0.0");
        Assert.True(BackupBundle.TryImport(json, out var b, out var msg));
        Assert.Single(b!.UserData.CustomEntries);
        Assert.Contains("2 invalid", msg);
        Assert.False(BackupBundle.TryImport("{\"Format\":\"other\"}", out _, out _));
    }
}

public class DiscoveryLogicTests
{
    [Theory]
    [InlineData("Uninstall Foo", @"C:\Foo\unins000.exe", true)]
    [InlineData("Foo Readme", @"C:\Foo\readme.txt", true)]
    [InlineData("Foo Website", "https://foo.example", true)]
    [InlineData("Foo", @"C:\Foo\foo.exe", false)]
    [InlineData("Foo Updater", @"C:\Foo\updater.exe", true)]
    public void Junk_filter(string name, string target, bool junk) => Assert.Equal(junk, AppClassifier.IsJunk(name, target));

    [Fact]
    public void Category_guess()
    {
        Assert.Equal("Browsers", AppClassifier.GuessCategory("Firefox", "Mozilla", null, null));
        Assert.Equal("Games", AppClassifier.GuessCategory("Hades", null, null, "Steam"));
        Assert.Equal("Development", AppClassifier.GuessCategory("Visual Studio Code", "Microsoft", null, null));
        Assert.Equal("Other", AppClassifier.GuessCategory("Zyxw", null, null, null));
    }

    [Fact]
    public void Vdf_parses_library_folders()
    {
        var text = """
        "libraryfolders"
        {
            "0"
            {
                "path"		"C:\\Program Files (x86)\\Steam"
                "apps" { "228980" "123" "570" "456" }
            }
            "1" { "path" "D:\\SteamLibrary" }
        }
        """;
        var root = VdfNode.Parse(text).Child("libraryfolders")!;
        Assert.Equal(@"C:\Program Files (x86)\Steam", root.Child("0")!["path"]);
        Assert.Equal(@"D:\SteamLibrary", root.Child("1")!["path"]);
        Assert.Equal("456", root.Child("0")!.Child("apps")!["570"]);
    }

    [Fact]
    public void Validator_rules()
    {
        Assert.True(ShortcutValidator.TryValidate(new AppEntry { Name = "x", Kind = EntryKind.Uri, Target = "ms-settings:display" }, out _));
        Assert.False(ShortcutValidator.TryValidate(new AppEntry { Name = "x", Kind = EntryKind.Website, Target = "ftp://a" }, out _));
        Assert.False(ShortcutValidator.TryValidate(new AppEntry { Name = "x", Kind = EntryKind.NetworkLocation, Target = "server" }, out _));
        Assert.True(ShortcutValidator.TryValidate(new AppEntry { Name = "x", Kind = EntryKind.RemoteDesktop, Target = "my-pc" }, out _));
    }

    [Fact]
    public void Sanitizer_keeps_every_top_bar_item_once()
    {
        var s = new AppSettings();
        s.Layout.TopBarLeft = new() { "close", "clock", "bogus", "clock" };
        s.Layout.TopBarRight = new() { "clock", "search" };
        s.Widgets.LeftTop = double.NaN;
        s.Widgets.RightBottom = 9999;
        SettingsSanitizer.Sanitize(s);
        var all = s.Layout.TopBarLeft.Concat(s.Layout.TopBarRight).ToList();
        Assert.Equal(TopBarKeys.All.Length, all.Count);
        Assert.Equal(TopBarKeys.All.OrderBy(k => k), all.OrderBy(k => k));
        Assert.Equal(new[] { "close", "clock" }, s.Layout.TopBarLeft.Take(2)); // the user's order survives
        Assert.Equal("search", s.Layout.TopBarRight[0]);
        Assert.Equal(26, s.Widgets.LeftTop);
        Assert.Equal(240, s.Widgets.RightBottom);
    }
}
