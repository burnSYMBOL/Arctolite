using Arctolite.Core.Discovery;
using Arctolite.Core.Layout;
using Arctolite.Core.Settings;

namespace Arctolite.Tests;

/// <summary>3.9 Home: automatic columns that fill the width beside the widgets, and the App Library's smart folders.</summary>
public class V39HomeTests
{
    // The widget column as the launcher sizes it (WidgetManager: (ColumnWidth + Gap) × scale + its 28 px left margin),
    // and the gap it leaves inside its own width.
    const double WidgetColumn = (146 * 2 + 10 + 10) + 28, WidgetInnerGap = 10;

    /// <summary>Lays Home out like the launcher does with widgets on the left only (screen in DIPs = pixels / scale).</summary>
    static (GridGeometry G, double PageW, double ML, double MR) LeftWidgetsOnly(double px, double py, double scale, LayoutSettings? l = null)
    {
        l ??= new LayoutSettings();
        double screenW = px / scale, screenH = py / scale;
        double pageW = screenW - WidgetColumn; // the right widget space is 0: nothing reserved there
        double pageH = screenH - 210;          // top bar, search and dock
        var (ml, mr) = HomeGridEdges.Margins(l.MarginHorizontal, leftReserved: true, rightReserved: false, WidgetSettings.DefaultIconGap, leftInnerGap: WidgetInnerGap);
        return (HomeGridGeometry.Compute(pageW, pageH, l, portrait: false, fontScale: 1, minTarget: 44, marginLeft: ml, marginRight: mr), pageW, ml, mr);
    }

    [Theory]
    [InlineData(1920, 1080, 1.0)]
    [InlineData(1920, 1080, 1.25)]
    [InlineData(1920, 1080, 1.5)]
    [InlineData(2560, 1600, 1.0)]
    [InlineData(2560, 1600, 1.25)]
    [InlineData(2560, 1600, 1.5)]
    public void Left_widgets_only_the_grid_fills_the_width_and_is_centred_between_widgets_and_screen_edge(int px, int py, double scale)
    {
        var (g, pageW, ml, mr) = LeftWidgetsOnly(px, py, scale);
        // Starts after the widget column's icon gap, ends at the screen edge minus the normal side margin.
        Assert.Equal(WidgetSettings.DefaultIconGap - WidgetInnerGap, ml);
        Assert.Equal(new LayoutSettings().MarginHorizontal, mr);
        double area = pageW - ml - mr;
        double leftGap = g.OriginX - ml, rightGap = pageW - mr - (g.OriginX + g.ContentW);
        // Centred in that area: equal gaps left and right (to the pixel), never outside it.
        Assert.True(Math.Abs(leftGap - rightGap) <= 1.01, $"left {leftGap} vs right {rightGap}");
        Assert.True(leftGap >= -0.5 && rightGap >= -0.5);
        // Filled: another column wouldn't fit, so the unused width is less than one column.
        Assert.True(area - g.ContentW < g.TileW + g.HSpacing, $"{area - g.ContentW} px unused with {g.Cols} columns");
        Assert.True(HomeGridGeometry.Fit(area, g.TileW, g.HSpacing) == g.Cols);
    }

    [Fact]
    public void Left_widgets_only_at_1080p_gets_more_than_the_old_fixed_seven_columns()
    {
        var (g, _, _, _) = LeftWidgetsOnly(1920, 1080, 1.0);
        Assert.True(g.Cols > 7, $"{g.Cols} columns");
        // 2560 wide has room for more still.
        Assert.True(LeftWidgetsOnly(2560, 1600, 1.0).G.Cols > g.Cols);
    }

    [Fact]
    public void A_column_count_you_set_is_kept()
    {
        var l = new LayoutSettings { FixedColumns = true, LandscapeColumns = 5 };
        var (g, pageW, ml, mr) = LeftWidgetsOnly(1920, 1080, 1.0, l);
        Assert.Equal(5, g.Cols);
        // Still centred between the widgets and the edge.
        double leftGap = g.OriginX - ml, rightGap = pageW - mr - (g.OriginX + g.ContentW);
        Assert.True(Math.Abs(leftGap - rightGap) <= 1.01);
    }

    [Fact]
    public void No_widgets_the_grid_is_centred_on_the_page()
    {
        var l = new LayoutSettings();
        var g = HomeGridGeometry.Compute(1920, 870, l, false, 1, 44);
        Assert.True(Math.Abs(g.OriginX - (1920 - g.OriginX - g.ContentW)) <= 1.01);
        Assert.True(1920 - 2 * l.MarginHorizontal - g.ContentW < g.TileW + g.HSpacing);
    }

    [Fact]
    public void Rows_stay_as_set_and_shrinking_to_fit_the_height_adds_columns_not_margin()
    {
        var l = new LayoutSettings { LandscapeRows = 6 };
        var g = HomeGridGeometry.Compute(1400, 500, l, false, 1, 44);
        Assert.Equal(6, g.Rows);
        Assert.True(g.ContentH <= 500 - 2 * l.MarginVertical + 0.5);
        Assert.True(1400 - 2 * l.MarginHorizontal - g.ContentW < g.TileW + g.HSpacing);
    }

    [Fact]
    public void Migration_keeps_a_picked_column_count_and_turns_the_library_on()
    {
        var picked = new LayoutSettings { LandscapeColumns = 9, AppLibrary = false };
        SettingsSanitizer.MigrateGridV39(picked);
        Assert.True(picked.FixedColumns);
        Assert.True(picked.AppLibrary);
        var defaults = new LayoutSettings { AppLibrary = false };
        SettingsSanitizer.MigrateGridV39(defaults);
        Assert.False(defaults.FixedColumns);
        // Once only: turning the library off later sticks.
        defaults.AppLibrary = false;
        SettingsSanitizer.MigrateGridV39(defaults);
        Assert.False(defaults.AppLibrary);
        Assert.True(new LayoutSettings().AppLibrary);
    }

    [Fact]
    public void Library_off_removes_its_page()
    {
        Assert.Equal(3, LibraryPagePosition.Count(3, false));
        Assert.Equal(new int?[] { 0, 1, 2 }, Enumerable.Range(0, 3).Select(i => LibraryPagePosition.PageAt(i, 3, false)));
        Assert.Equal(4, LibraryPagePosition.Count(3, true));
    }

    // ───────── App Library: de-duplication ─────────

    [Fact]
    public void Same_app_from_start_menu_desktop_taskbar_and_app_paths_is_listed_once()
    {
        var items = new[]
        {
            new DedupeItem("apppath:c:\\program files\\mozilla firefox\\firefox.exe", "Firefox", @"C:\Program Files\Mozilla Firefox\firefox.exe", null, null, "AppPaths"),
            new DedupeItem("desktop:firefox.lnk", "Firefox - Shortcut", @"""C:/Program Files/Mozilla Firefox/firefox.exe""", null, null, "Desktop"),
            new DedupeItem("taskbar:firefox.lnk", "Firefox", @"c:\program files\mozilla firefox\FIREFOX.EXE", null, null, "Taskbar"),
            new DedupeItem("shell:308046B0AF4A39CB", "Firefox", @"C:\Program Files\Mozilla Firefox\firefox.exe", null, "308046B0AF4A39CB", "StartMenu"),
        };
        var (kept, dropped) = AppDedupe.Merge(items);
        Assert.Single(kept);
        Assert.Equal("shell:308046B0AF4A39CB", kept[0].Id); // the Start menu entry wins
        Assert.Equal(3, dropped.Count);
        Assert.All(dropped.Values, v => Assert.Equal("shell:308046B0AF4A39CB", v));
    }

    [Fact]
    public void Store_apps_merge_by_app_user_model_id()
    {
        var (kept, _) = AppDedupe.Merge(new[]
        {
            new DedupeItem("shell:Microsoft.WindowsCalculator_8wekyb3d8bbwe!App", "Calculator", null, null, "Microsoft.WindowsCalculator_8wekyb3d8bbwe!App", "Store"),
            new DedupeItem("taskbar:calc", "Windows Calculator", null, null, "microsoft.windowscalculator_8wekyb3d8bbwe!app", "Taskbar"),
        });
        Assert.Single(kept);
    }

    [Fact]
    public void Different_programs_with_one_name_and_arctolites_own_apps_stay_apart()
    {
        var (kept, _) = AppDedupe.Merge(new[]
        {
            new DedupeItem("custom:photos", "Photos", @"C:\Arctolite\Arctolite.exe", "--photos", null, "Custom", Protected: true),
            new DedupeItem("custom:music", "Music", @"C:\Arctolite\Arctolite.exe", "--music", null, "Custom", Protected: true),
            new DedupeItem("shell:Microsoft.Windows.Photos_8wekyb3d8bbwe!App", "Photos", null, null, "Microsoft.Windows.Photos_8wekyb3d8bbwe!App", "Store"),
            new DedupeItem("lnk:a", "Updater", @"C:\A\update.exe", null, null, "StartMenu"),
            new DedupeItem("lnk:b", "Updater", @"C:\B\update.exe", null, null, "StartMenu"),
            new DedupeItem("desktop:chrome-work", "Chrome (Work)", @"C:\Chrome\chrome.exe", "--profile-directory=\"Profile 1\"", null, "Desktop"),
            new DedupeItem("lnk:chrome", "Google Chrome", @"C:\Chrome\chrome.exe", null, null, "StartMenu"),
        });
        Assert.Equal(7, kept.Count);
    }

    [Fact]
    public void Names_compare_without_trademarks_bitness_or_shortcut_suffix()
    {
        Assert.Equal("adobe photoshop 2025", AppDedupe.NormalizeName("Adobe® Photoshop™ 2025 (x64) - Shortcut"));
        Assert.Equal("cafe", AppDedupe.NormalizeName("Café"));
        Assert.Equal("notepad++", AppDedupe.NormalizeName("Notepad++"));
        Assert.Equal(@"c:\a\b.exe|--x 1", AppDedupe.ExeKey(@" ""C:/A//B.exe"" ", "--x   1"));
    }

    [Fact]
    public void Result_keeps_the_original_order()
    {
        var (kept, _) = AppDedupe.Merge(new[]
        {
            new DedupeItem("1", "Zed", @"C:\z.exe", null, null, "AppPaths"),
            new DedupeItem("2", "Alpha", @"C:\a.exe", null, null, "Desktop"),
            new DedupeItem("3", "Zed", @"C:\z.exe", null, null, "StartMenu"),
        });
        Assert.Equal(new[] { "2", "3" }, kept.Select(k => k.Id));
    }

    // ───────── App Library: categories ─────────

    [Theory]
    [InlineData("Microsoft Word", null, null, null, null, null, "Productivity")]
    [InlineData("Google Chrome", null, null, null, null, null, "Internet")]
    [InlineData("WhatsApp", null, null, null, null, null, "Communication")]
    [InlineData("VLC media player", null, null, null, null, null, "Media")]
    [InlineData("Steam", null, null, null, null, null, "Games")]
    [InlineData("GIMP 2.10", null, null, null, null, null, "Creativity")]
    [InlineData("Visual Studio Code", null, null, null, null, null, "Development")]
    [InlineData("7-Zip File Manager", null, null, null, null, null, "Utilities")]
    [InlineData("Task Manager", null, null, null, null, null, "System")]
    [InlineData("Duolingo", null, null, null, null, null, "Education")]
    [InlineData("Zzqx", null, null, null, null, null, "Other")]
    // The exe's description tells what an oddly named shortcut is.
    [InlineData("FF", null, null, null, "Mozilla Firefox", null, "Internet")]
    // Start menu folders.
    [InlineData("Character Thing", null, null, null, null, "Windows Accessories", "Utilities")]
    [InlineData("Zzqx Helper", null, null, null, null, "Windows Administrative Tools", "System")]
    [InlineData("Zzqx Lab", null, null, null, null, "Microsoft Office Tools", "Productivity")]
    // "Program Files" alone says nothing (it used to put everything in Utilities).
    [InlineData("Zzqx", null, null, @"C:\Program Files\Zzqx\zzqx.exe", null, null, "Other")]
    public void Sorts_into_smart_folders(string name, string? cat, string? pub, string? path, string? desc, string? folder, string expected) =>
        Assert.Equal(expected, LibraryCategories.Of(name, cat, pub, path, description: desc, startMenuFolder: folder));

    [Fact]
    public void Old_folder_names_a_user_picked_map_to_the_new_ones()
    {
        Assert.Equal("Communication", LibraryCategories.Of("X", null, null, null, userCategory: "Social"));
        Assert.Equal("Media", LibraryCategories.Of("X", null, null, null, userCategory: "Entertainment"));
        Assert.Equal("Development", LibraryCategories.Of("X", null, null, null, userCategory: "Developer Tools"));
        Assert.Equal(11, LibraryCategories.Order.Length);
    }

    // ───────── App Library: one page of folders ─────────

    [Theory]
    [InlineData(11, 1580, 700)]
    [InlineData(12, 900, 500)]
    [InlineData(4, 1200, 600)]
    [InlineData(1, 800, 600)]
    [InlineData(9, 700, 1100)]
    public void Folders_fill_one_page(int n, double w, double h)
    {
        const double gap = 18, label = 26;
        var (cols, rows, cw, ch) = LibraryFolderGrid.Fit(n, w, h, gap, label);
        Assert.True(cols * rows >= n);
        Assert.True((rows - 1) * cols < n); // no empty row
        Assert.True(cols * cw + (cols - 1) * gap <= w + 0.5);
        Assert.True(rows * (ch + label) + (rows - 1) * gap <= h + 0.5);
        // Big cards: at least one side uses most of its cell.
        double cellW = (w - (cols - 1) * gap) / cols, cellH = (h - (rows - 1) * gap) / rows - label;
        Assert.True(cw >= cellW - 1 || ch >= cellH - 1);
        var (ic, ir) = LibraryFolderGrid.Inner(cw, ch);
        Assert.True(ic >= 2 && ir >= 2);
    }
}
