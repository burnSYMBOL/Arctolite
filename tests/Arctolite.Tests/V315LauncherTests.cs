using System.Text.Json;
using Arctolite.Core.Apps.Center;
using Arctolite.Core.Layout;
using Arctolite.Core.Persistence;
using Arctolite.Core.Settings;
using Arctolite.Core.Tints;
using Xunit;

namespace Arctolite.Tests;

/// <summary>3.15 launcher: selection highlight, dock glow, the retired Ask AI tile, widget glow room, minimise.</summary>
public class V315LauncherTests
{
    [Fact]
    public void Selection_highlight_defaults_to_glow_and_is_repaired()
    {
        Assert.Equal(SelectionHighlight.Glow, SettingsSanitizer.Sanitize(new AppSettings()).General.SelectionHighlight);
        // A 3.14 settings file has no such property: it gets the glow.
        var old = Json.Deserialize<AppSettings>("{\"General\":{\"AccentGlow\":true}}")!;
        Assert.Equal(SelectionHighlight.Glow, SettingsSanitizer.Sanitize(old).General.SelectionHighlight);
        var bad = new AppSettings();
        bad.General.SelectionHighlight = (SelectionHighlight)42;
        Assert.Equal(SelectionHighlight.Glow, SettingsSanitizer.Sanitize(bad).General.SelectionHighlight);
        var picked = Json.Deserialize<AppSettings>("{\"General\":{\"SelectionHighlight\":2}}")!;
        Assert.Equal(SelectionHighlight.Accent, SettingsSanitizer.Sanitize(picked).General.SelectionHighlight);
    }

    [Fact]
    public void Saved_selection_highlight_numbers_never_change()
    {
        Assert.Equal(0, (int)SelectionHighlight.Glow);
        Assert.Equal(1, (int)SelectionHighlight.White);
        Assert.Equal(2, (int)SelectionHighlight.Accent);
        Assert.Equal(3, (int)SelectionHighlight.None);
        Assert.Equal(new[] { "Glow", "White outline", "Accent outline", "None" }, SelectionHighlightLogic.Choices.Select(c => c.Name));
    }

    [Theory]
    [InlineData(SelectionHighlight.Glow, true, false, SelectionLook.Glow)]
    [InlineData(SelectionHighlight.Glow, false, false, SelectionLook.WhiteOutline)] // accent glow off: never invisible
    [InlineData(SelectionHighlight.White, true, false, SelectionLook.WhiteOutline)]
    [InlineData(SelectionHighlight.Accent, true, false, SelectionLook.AccentOutline)]
    [InlineData(SelectionHighlight.Accent, false, false, SelectionLook.AccentOutline)]
    [InlineData(SelectionHighlight.None, true, false, SelectionLook.None)]
    [InlineData(SelectionHighlight.None, true, true, SelectionLook.WhiteOutline)] // high contrast always shows focus
    [InlineData(SelectionHighlight.Glow, true, true, SelectionLook.WhiteOutline)]
    public void Selection_highlight_resolves(SelectionHighlight choice, bool glowShows, bool highContrast, SelectionLook expected) =>
        Assert.Equal(expected, SelectionHighlightLogic.Resolve(choice, glowShows, highContrast));

    [Fact]
    public void Outline_sits_where_the_old_ring_did()
    {
        // 3.14's ring: a Border 6 outside the icon, drawn inward: its outer edge 6 outside, corner radius + 6.
        var (inflate, r) = SelectionHighlightLogic.OutlinePath(20, 3);
        Assert.Equal(4.5, inflate);
        Assert.Equal(24.5, r);
        Assert.Equal(SelectionHighlightLogic.OutlineOffset, inflate + 3 / 2.0);
        Assert.Equal(3, SelectionHighlightLogic.OutlineThickness(true));
        Assert.Equal(2, SelectionHighlightLogic.OutlineThickness(false));
        var (i2, r2) = SelectionHighlightLogic.OutlinePath(double.NaN, -1);
        Assert.Equal(5, i2);
        Assert.Equal(5, r2);
    }

    [Fact]
    public void Dock_glow_is_off_by_default()
    {
        Assert.False(SettingsSanitizer.Sanitize(new AppSettings()).General.AccentGlowDock);
        var on = Json.Deserialize<AppSettings>("{\"General\":{\"AccentGlowDock\":true}}")!;
        Assert.True(SettingsSanitizer.Sanitize(on).General.AccentGlowDock);
    }

    [Fact]
    public void Ask_AI_tile_is_retired_from_defaults_and_old_layouts_once()
    {
        Assert.DoesNotContain(CenterTiles.Default().Tiles, t => t.Kind == CenterTiles.AI);
        Assert.Contains(CenterTiles.Default().Tiles, t => t.Kind == CenterTiles.Island);
        Assert.Equal(3, CenterLayout.CurrentVersion);

        // A 3.14 layout (version 2) with both: the Ask AI tile goes, the island stays, nothing else moves.
        var old = new CenterLayout { Version = 2, Tiles = { new("wifi", CenterTileSize.Medium), new("ai", CenterTileSize.Wide), new("island", CenterTileSize.Small) } };
        var r = CenterLayoutLogic.Repair(old);
        Assert.Equal(new[] { "wifi", "island" }, r.Tiles.Select(t => t.Kind));
        Assert.Equal(CenterTileSize.Small, r.Tiles[1].Size);
        Assert.Equal(CenterLayout.CurrentVersion, r.Version);

        // Version 1 layouts: still get the island and Share once, and lose Ask AI.
        var v1 = CenterLayoutLogic.Repair(new CenterLayout { Version = 1, Tiles = { new("ai", CenterTileSize.Medium) } });
        Assert.Equal(new[] { "island", "share" }, v1.Tiles.Select(t => t.Kind));

        // Already migrated: a layout that has it (edited by hand) keeps working; the code path still exists.
        var v3 = CenterLayoutLogic.Repair(new CenterLayout { Version = 3, Tiles = { new("ai", CenterTileSize.Medium) } });
        Assert.Single(v3.Tiles);
        Assert.NotNull(CenterTiles.Get(CenterTiles.AI));

        // It isn't offered again.
        var empty = new CenterLayout();
        Assert.DoesNotContain(CenterLayoutLogic.Available(empty), i => i.Kind == CenterTiles.AI);
        Assert.Contains(CenterLayoutLogic.Available(empty), i => i.Kind == CenterTiles.Island);
        Assert.False(CenterLayoutLogic.Add(empty, CenterTiles.AI));
        Assert.True(CenterLayoutLogic.Add(empty, CenterTiles.Island));
    }

    [Fact]
    public void Retired_tile_migration_survives_a_save_round_trip()
    {
        var old = Json.Deserialize<CenterLayout>("{\"Version\":2,\"Tiles\":[{\"Kind\":\"ai\",\"Size\":2},{\"Kind\":\"island\",\"Size\":2}]}")!;
        var once = CenterLayoutLogic.Repair(old);
        var again = CenterLayoutLogic.Repair(Json.Deserialize<CenterLayout>(Json.Serialize(once))!);
        Assert.Equal(new[] { "island" }, again.Tiles.Select(t => t.Kind));
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(0.8)]
    [InlineData(1.4)]
    public void Widget_columns_keep_glow_room_on_every_side_without_moving_the_cards(double scale)
    {
        double room = AccentGlowLogic.Room;
        // Left column: 28 from the screen edge, 26 under the top bar, 0 towards the apps, 10 above the bottom.
        var (l, t, r, b) = WidgetDefaults.GlowRoomMargin(28, 26, 0, 10, room, scale);
        // The column's content has `room` padding (scaled with the widgets): the cards start where they did.
        Assert.Equal(28, l + room * scale, 6);
        Assert.Equal(26, t + room * scale, 6);
        Assert.Equal(0, r + room * scale, 6);
        Assert.Equal(10, b + room * scale, 6);
        // The glow reaches Room past a card: that much is inside the column (its viewport) on every side.
        Assert.True(room >= AccentGlowLogic.SoftTo + AccentGlowLogic.EdgeWidth);
    }

    [Fact]
    public void Widget_glow_room_ignores_bad_numbers()
    {
        Assert.Equal((28.0, 26.0, 0.0, 10.0), WidgetDefaults.GlowRoomMargin(28, 26, 0, 10, double.NaN, 1));
        Assert.Equal((10.0, 8.0, -18.0, -8.0), WidgetDefaults.GlowRoomMargin(28, 26, 0, 10, 18, double.NaN));
        Assert.Equal((-18.0, -18.0, -18.0, -18.0), WidgetDefaults.GlowRoomMargin(double.NaN, double.PositiveInfinity, 0, 0, 18, 1));
    }

    [Fact]
    public void Search_band_stays_clear_of_the_minimise_and_close_pair()
    {
        // The minimise button shares the X's slot, so the right group starts one button (44) + gap (8) further left:
        // the search bar's right edge moves with it, keeping its gap.
        var (x1, w1) = SearchBandLayout.Fill(420, 1700);
        var (x2, w2) = SearchBandLayout.Fill(420, 1700 - 52);
        Assert.Equal(x1, x2);
        Assert.Equal(w1 - 52, w2);
        Assert.True(x2 + w2 <= 1700 - 52 - 12 + 1e-9);
        // Over the grid (widgets on the right): it narrows evenly to stay clear.
        var (gx, gw) = SearchBandLayout.Place(560, 1600, 420, 1500);
        Assert.True(gx + gw <= 1500 - 16 + 1e-9);
    }
}
