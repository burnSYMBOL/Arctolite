using Arctolite.Core.Layout;
using Arctolite.Core.Models;
using Arctolite.Core.Settings;

namespace Arctolite.Tests;

public class V38HomeTests
{
    static List<WidgetItem> OldDefaults() => new()
    {
        WidgetItem.Make(WidgetKind.Calendar, WidgetSize.Large, WidgetSide.Left),
        WidgetItem.Make(WidgetKind.Weather, WidgetSize.Medium, WidgetSide.Left),
        WidgetItem.Make(WidgetKind.NowPlaying, WidgetSize.Medium, WidgetSide.Right),
        WidgetItem.Make(WidgetKind.Notes, WidgetSize.Medium, WidgetSide.Right),
    };

    static AppSettings Old37File(List<WidgetItem> items, double gap = 36)
    {
        var s = new AppSettings();
        var w = s.Widgets;
        w.Items = items;
        w.DefaultsAdded = w.RightSideMigrated = w.VerticalGapMigrated = w.NotesFrostMigrated = w.NotesDarkMigrated = w.CalendarGrayMigrated = true;
        w.DefaultsV38Migrated = false; w.VerticalGapV38Migrated = false;
        w.VerticalGap = gap;
        return s;
    }

    [Fact]
    public void New_installs_get_date_weather_and_now_playing_on_the_left_without_a_note()
    {
        var s = new AppSettings();
        SettingsSanitizer.Sanitize(s);
        Assert.Equal(new[] { WidgetKind.Calendar, WidgetKind.Weather, WidgetKind.NowPlaying }, s.Widgets.Items.Select(i => i.Kind));
        Assert.All(s.Widgets.Items, i => Assert.Equal(WidgetSide.Left, i.Side));
        Assert.Equal(22, s.Widgets.VerticalGap);
        Assert.Equal(WidgetSettings.DefaultIconGap, s.Widgets.IconGap);
        Assert.True(s.Widgets.DefaultsV38Migrated);
    }

    [Fact]
    public void An_untouched_old_default_set_moves_to_the_new_one_once()
    {
        var items = OldDefaults();
        var np = items[2];
        var s = Old37File(items);
        SettingsSanitizer.Sanitize(s);
        Assert.Equal(new[] { WidgetKind.Calendar, WidgetKind.Weather, WidgetKind.NowPlaying }, s.Widgets.Items.Select(i => i.Kind));
        Assert.Same(np, s.Widgets.Items[2]); // the same widget, kept with its id
        Assert.Equal(WidgetSide.Left, np.Side);
        Assert.Equal(22, s.Widgets.VerticalGap);

        // Afterwards the person's own choices stick: a note added and now playing moved back to the right.
        np.Side = WidgetSide.Right;
        s.Widgets.Items.Add(WidgetItem.Make(WidgetKind.Notes, WidgetSize.Medium, WidgetSide.Right));
        s.Widgets.VerticalGap = 36;
        SettingsSanitizer.Sanitize(s);
        Assert.Equal(4, s.Widgets.Items.Count);
        Assert.Equal(WidgetSide.Right, np.Side);
        Assert.Equal(36, s.Widgets.VerticalGap);
    }

    [Fact]
    public void Explicit_widget_choices_are_kept()
    {
        var written = OldDefaults(); written[3].Text = "Buy milk";
        var moved = OldDefaults(); moved[2].Side = WidgetSide.Left;
        var extra = OldDefaults(); extra.Add(WidgetItem.Make(WidgetKind.Clock, WidgetSize.Small, WidgetSide.Left));
        var resized = OldDefaults(); resized[2].Size = WidgetSize.Small;
        var onePage = OldDefaults(); onePage[3].Page = 1;
        var pink = OldDefaults(); pink[3].Color = "#D9FF8FB1";
        foreach (var items in new[] { written, moved, extra, resized, onePage, pink })
        {
            int n = items.Count;
            var s = Old37File(items, gap: 30);
            SettingsSanitizer.Sanitize(s);
            Assert.Equal(n, s.Widgets.Items.Count);
            Assert.Contains(s.Widgets.Items, i => i.Kind == WidgetKind.Notes);
            Assert.Equal(30, s.Widgets.VerticalGap); // a gap picked by hand stays
        }
        // 1.5/1.6 files that had the calendar off still count as the old defaults.
        var noCalendar = OldDefaults(); noCalendar.RemoveAt(0);
        Assert.True(WidgetDefaults.IsOldDefaultSet(noCalendar));
        Assert.False(WidgetDefaults.IsOldDefaultSet(new List<WidgetItem>()));
    }

    [Fact]
    public void Search_fills_the_bar_between_center_and_status_icons_without_right_widgets()
    {
        // Center button ends at 420, the Wi-Fi/status icons start at 1700; the icons span 560..1600.
        var (x, w) = SearchBandLayout.For(hasRightWidgets: false, 560, 1600, 420, 1700);
        Assert.Equal(432, x);
        Assert.Equal(1700 - 12 - 432, w);
        // With right-side widgets it stays centred over the icon grid.
        var (gx, gw) = SearchBandLayout.For(hasRightWidgets: true, 560, 1600, 420, 1700);
        Assert.Equal(1080, gx + gw / 2, 3);
        Assert.Equal(1040, gw, 3);
        // Hardly any room: the minimum width, centred in what there is.
        var (tx, tw) = SearchBandLayout.Fill(400, 500);
        Assert.Equal(160, tw);
        Assert.Equal(450, tx + tw / 2, 3);
    }

    [Fact]
    public void Grid_margins_hug_widget_columns_and_keep_the_grid_margin_elsewhere()
    {
        Assert.Equal((96.0, 96.0), HomeGridEdges.Margins(96, false, false, 24));
        Assert.Equal((14.0, 96.0), HomeGridEdges.Margins(96, true, false, 24, leftInnerGap: 10));
        Assert.Equal((96.0, 24.0), HomeGridEdges.Margins(96, false, true, 24));
        Assert.Equal((0.0, 0.0), HomeGridEdges.Margins(96, true, true, 4, leftInnerGap: 10, rightInnerGap: 8));
        Assert.Equal((0.0, 0.0), HomeGridEdges.Margins(double.NaN, false, false, 24));
    }

    [Fact]
    public void Sanitizer_clamps_the_icon_gap()
    {
        var s = new AppSettings();
        s.Widgets.IconGap = double.NaN;
        SettingsSanitizer.Sanitize(s);
        Assert.Equal(WidgetSettings.DefaultIconGap, s.Widgets.IconGap);
        s.Widgets.IconGap = 999;
        SettingsSanitizer.Sanitize(s);
        Assert.Equal(160, s.Widgets.IconGap);
    }

    [Fact]
    public void Starter_dock_apps_follow_the_home_choice()
    {
        var manual = new LayoutSettings { HomeMode = HomeContents.Manual };
        var all = new LayoutSettings { HomeMode = HomeContents.AllApps };
        Assert.False(DockSeeding.MaySeed(manual, isCustom: false, belongsOnHome: true));
        Assert.True(DockSeeding.MaySeed(manual, isCustom: true, belongsOnHome: false));
        Assert.True(DockSeeding.MaySeed(all, isCustom: false, belongsOnHome: true));
        Assert.False(DockSeeding.MaySeed(all, isCustom: false, belongsOnHome: false)); // left out by the source filter

        var dock = new List<string> { "custom:glassbrowser", "edge", "chrome", "mine", "stack:C:\\Downloads", "firefox" };
        var auto = new[] { "edge", "chrome", "firefox" };
        bool Custom(string id) => id.StartsWith("custom:") || id.StartsWith("stack:");
        bool OnHome(string id) => id == "firefox"; // put on Home by hand: stays in the dock too
        Assert.Equal(new[] { "edge", "chrome" }, DockSeeding.AutoAddedToRemove(manual, dock, auto, Custom, OnHome));
        Assert.Empty(DockSeeding.AutoAddedToRemove(all, dock, auto, Custom, OnHome));
    }

    [Fact]
    public void A_dock_filled_before_38_is_cleaned_once_in_only_apps_i_add_mode()
    {
        var manual = new LayoutSettings { HomeMode = HomeContents.Manual };
        var dock = new List<string> { "custom:glassbrowser", "edge", "chrome", "brave", "vlc", "spotify" };
        var names = new Dictionary<string, string> { ["edge"] = "Microsoft Edge", ["chrome"] = "Google Chrome", ["brave"] = "Brave", ["vlc"] = "VLC media player", ["spotify"] = "Spotify" };
        string? Name(string id) => names.GetValueOrDefault(id);
        var removed = DockSeeding.LegacyAutoSeeded(manual, dock, Name, onHome: id => id == "spotify", favorite: id => id == "brave");
        Assert.Equal(new[] { "edge", "chrome" }, removed); // not VLC (never a starter), Spotify (on Home), Brave (favourite) or Arctolite's own
        Assert.Empty(DockSeeding.LegacyAutoSeeded(new LayoutSettings(), dock, Name, _ => false, _ => false));
    }

    [Fact]
    public void App_library_is_the_last_page()
    {
        // 3.10: three Home pages and the library: page 1, page 2, page 3, library (the fourth).
        Assert.Equal(4, LibraryPagePosition.Count(3, true));
        Assert.Equal(3, LibraryPagePosition.LibraryIndex(3));
        Assert.Equal(new[] { 0, 1, 2 }, Enumerable.Range(0, 3).Select(p => LibraryPagePosition.IndexOf(p, 3, true)));
        Assert.Equal(new int?[] { 0, 1, 2, null }, Enumerable.Range(0, 4).Select(i => LibraryPagePosition.PageAt(i, 3, true)));
        // One page: the library is page 2. Library off: pages are their own indexes.
        Assert.Equal(new int?[] { 0, null }, Enumerable.Range(0, 2).Select(i => LibraryPagePosition.PageAt(i, 1, true)));
        Assert.Equal(new[] { 0, 1, 2 }, Enumerable.Range(0, 3).Select(p => LibraryPagePosition.IndexOf(p, 3, false)));
        Assert.Equal(2, LibraryPagePosition.PageAt(9, 3, false));
        Assert.Null(LibraryPagePosition.PageAt(9, 3, true)); // past the end: the library
        Assert.Null(LibraryPagePosition.PageAt(0, 0, true));
        Assert.Equal(0, LibraryPagePosition.LibraryIndex(0));
    }

    [Fact]
    public void Resume_positions_saved_with_the_library_after_page_one_are_remapped()
    {
        // 3.9 strip with 3 pages: [page 1, library, page 2, page 3] → 3.10: [page 1, page 2, page 3, library].
        Assert.Equal(new[] { 0, 3, 1, 2 }, Enumerable.Range(0, 4).Select(i => LibraryPagePosition.RemapLegacyResume(i, 3, true)));
        // One page: [page 1, library] → same positions.
        Assert.Equal(new[] { 0, 1 }, Enumerable.Range(0, 2).Select(i => LibraryPagePosition.RemapLegacyResume(i, 1, true)));
        // Library off: indexes were pages already.
        Assert.Equal(new[] { 0, 1, 2 }, Enumerable.Range(0, 3).Select(i => LibraryPagePosition.RemapLegacyResume(i, 3, false)));
        // Out of range or nonsense: clamped.
        Assert.Equal(2, LibraryPagePosition.RemapLegacyResume(9, 3, true));
        Assert.Equal(0, LibraryPagePosition.RemapLegacyResume(-4, 3, true));
        Assert.Equal(2, LibraryPagePosition.RemapLegacyResume(7, 3, false));
        Assert.False(new LayoutStore().ResumeLibraryLast);
    }
}
