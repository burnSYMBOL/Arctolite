using Arctolite.Core.Apps.Center;
using Xunit;

namespace Arctolite.Tests;

public class CenterPanelLayoutTests
{
    /// <summary>Common screens: physical size, scaling, taskbar height (px) → the panel.</summary>
    public static TheoryData<int, int, double, int> Screens => new()
    {
        { 1280, 800, 1.25, 60 },
        { 1920, 1080, 1.0, 48 },
        { 1920, 1080, 1.5, 72 },
        { 2560, 1600, 2.0, 96 },
        { 2880, 1800, 1.0, 48 },
        { 2880, 1800, 2.0, 96 },
        { 1080, 1920, 1.5, 72 },   // portrait
        { 1600, 2560, 2.0, 96 },   // portrait tablet
        { 800, 1280, 1.5, 72 },    // small portrait tablet
        { 1366, 768, 1.0, 48 },
        { 1024, 600, 1.0, 40 },
    };

    [Theory, MemberData(nameof(Screens))]
    public void Panel_always_fits_the_screen_and_tiles_stay_usable(int w, int h, double scale, int taskbar)
    {
        var (dw, dh) = CenterPanelLayout.ToDip(w, h - taskbar, scale);
        var m = CenterPanelLayout.Compute(dw, dh);
        Assert.True(m.Width <= dw - 2 * CenterPanelLayout.SideGutter, $"width {m.Width} on {dw}");
        Assert.True(m.Width >= Math.Min(CenterPanelLayout.MinWidth, dw - 24));
        Assert.True(m.MaxHeight <= dh - CenterPanelLayout.TopGap - CenterPanelLayout.BottomGap + 0.5);
        Assert.True(m.ColumnTileWidth >= CenterPanelLayout.MinQuarterTile, $"tile {m.ColumnTileWidth}");
        Assert.InRange(m.TileHeight, CenterPanelLayout.MinTileHeight, CenterPanelLayout.MaxTileHeight);
        Assert.InRange(m.FontScale, 0.9, 1.25);
    }

    [Fact]
    public void Landscape_is_a_third_of_the_width_between_360_and_640()
    {
        Assert.Equal(360, CenterPanelLayout.Compute(1024, 592).Width);          // 1280×800 @125%
        Assert.Equal(640, CenterPanelLayout.Compute(1920, 1032).Width);         // 1920×1080 @100%
        Assert.Equal(435, CenterPanelLayout.Compute(1280, 672).Width);          // 1920×1080 @150%
        Assert.Equal(489, CenterPanelLayout.Compute(1440, 852).Width);          // 2880×1800 @200%
        Assert.False(CenterPanelLayout.Compute(1280, 672).Narrow);
    }

    [Fact]
    public void Portrait_and_narrow_use_nearly_the_whole_width()
    {
        var p = CenterPanelLayout.Compute(720, 1232);                          // 1080×1920 @150%
        Assert.True(p.Narrow);
        Assert.Equal(696, p.Width);
        Assert.Equal(720, CenterPanelLayout.Compute(1200, 1900).Width);         // capped
        Assert.Equal(476, CenterPanelLayout.Compute(500, 400).Width);           // narrow landscape window
    }

    [Fact]
    public void Height_is_what_the_screen_has_then_it_scrolls()
    {
        Assert.Equal(572, CenterPanelLayout.Compute(1024, 592).MaxHeight);
        Assert.Equal(1012, CenterPanelLayout.Compute(1920, 1032).MaxHeight);
    }

    [Fact]
    public void Very_narrow_screens_drop_to_two_columns()
    {
        Assert.Equal(4, CenterPanelLayout.Compute(360, 640).Columns);
        var m = CenterPanelLayout.Compute(300, 600);
        Assert.Equal(2, m.Columns);
        Assert.True(m.ColumnTileWidth >= CenterPanelLayout.MinQuarterTile);
        // Quarter tiles become halves, halves and wides full rows: proportions kept, nothing overflows.
        var tiles = new List<CenterTile> { new("a", CenterTileSize.Small), new("b", CenterTileSize.Small), new("c", CenterTileSize.Medium), new("d", CenterTileSize.Wide) };
        var places = CenterLayoutLogic.Place(tiles, m.Columns);
        Assert.Equal(new[] { 0, 0, 1, 2 }, places.Select(p => p.Row));
        Assert.All(places, p => Assert.True(p.Column + p.Span <= 2));
    }

    [Fact]
    public void Tiles_and_text_grow_on_big_panels()
    {
        var small = CenterPanelLayout.Compute(1024, 592);
        var big = CenterPanelLayout.Compute(1920, 1032);
        Assert.True(big.TileHeight > small.TileHeight);
        Assert.True(big.FontScale > small.FontScale);
        Assert.Equal(13, new CenterPanelMetrics(400, 600, 4, 80, 1, false).Scale(13));
        Assert.Equal(16.5, new CenterPanelMetrics(400, 600, 4, 80, 1.25, false).Scale(13));
    }

    [Fact]
    public void Bad_input_falls_back_sanely()
    {
        var m = CenterPanelLayout.Compute(double.NaN, 0);
        Assert.InRange(m.Width, CenterPanelLayout.MinWidth, CenterPanelLayout.MaxWidth);
        Assert.True(m.MaxHeight > 0);
        Assert.Equal((100.0, 50.0), CenterPanelLayout.ToDip(100, 50, 0));
    }

    [Fact]
    public void Fit_font_shrinks_only_when_a_word_does_not_fit()
    {
        Assert.Equal(13, CenterPanelLayout.FitFontSize(13, 9, 50, 60));
        Assert.Equal(11, CenterPanelLayout.FitFontSize(13, 9, 70, 60));       // 13×60/70 = 11.14 → 11
        Assert.Equal(9, CenterPanelLayout.FitFontSize(13, 9, 300, 60));       // never below the minimum (then it wraps)
        Assert.Equal(13, CenterPanelLayout.FitFontSize(13, 9, 70, double.PositiveInfinity));
        Assert.Equal(new[] { "Rotation", "lock" }, CenterPanelLayout.Words(" Rotation  lock "));
    }

    [Fact]
    public void Lists_get_at_most_about_half_the_panel()
    {
        Assert.Equal(360, CenterPanelLayout.ListMaxHeight(360, 1000));
        Assert.Equal(275, CenterPanelLayout.ListMaxHeight(360, 500));
        Assert.Equal(120, CenterPanelLayout.ListMaxHeight(360, 100));
    }
}

public class CenterFitTests
{
    const CenterTileSize S = CenterTileSize.Small, M = CenterTileSize.Medium, W = CenterTileSize.Wide;

    /// <summary>The layout a new user gets.</summary>
    static List<CenterTile> DefaultTiles() => CenterTiles.Default().Tiles;

    /// <summary>
    /// The user's 3.9 set: the default (Wi-Fi, Bluetooth, sound output, now playing, mixer, brightness and volume, AI,
    /// AI island, Share) plus the remaining small toggles.
    /// </summary>
    static List<CenterTile> UserTiles()
    {
        var t = DefaultTiles();
        t.Add(new(CenterTiles.NightLight, S));
        t.Add(new(CenterTiles.Focus, S));
        t.Add(new(CenterTiles.BatterySaver, S));
        return t;
    }

    /// <summary>The screens the user asked about: physical size, scaling, taskbar (px).</summary>
    public static TheoryData<string, int, int, double, int> Screens => new()
    {
        { "default", 1280, 800, 1.25, 60 },
        { "default", 1366, 768, 1.0, 48 },
        { "default", 1920, 1080, 1.0, 48 },
        { "default", 1920, 1080, 1.5, 72 },
        { "default", 2560, 1600, 2.0, 96 },
        { "default", 1080, 1920, 1.5, 72 },
        { "default", 1600, 2560, 2.0, 96 },
        { "user", 1280, 800, 1.25, 60 },
        { "user", 1366, 768, 1.0, 48 },
        { "user", 1920, 1080, 1.0, 48 },
        { "user", 1920, 1080, 1.5, 72 },
        { "user", 2560, 1600, 2.0, 96 },
        { "user", 1080, 1920, 1.5, 72 },
        { "user", 1600, 2560, 2.0, 96 },
    };

    [Theory, MemberData(nameof(Screens))]
    public void Every_tile_fits_without_scrolling(string set, int w, int h, double scale, int taskbar)
    {
        var tiles = set == "user" ? UserTiles() : DefaultTiles();
        var (dw, dh) = CenterPanelLayout.ToDip(w, h - taskbar, scale);
        foreach (int screens in new[] { 1, 2 })
        {
            var m = CenterPanelLayout.Fit(dw, dh, tiles, brightnessScreens: screens);
            Assert.False(m.NeedsScroll, $"{set} {w}x{h}@{scale} ({screens} screens): {m.ContentHeight} > {m.MaxHeight} at {m.Width} wide, {m.Columns} columns");
            Assert.True(m.ContentHeight <= m.MaxHeight);
            Assert.True(m.Width <= dw - 2 * CenterPanelLayout.SideGutter + 0.5, $"width {m.Width} on {dw}");
            Assert.True(m.ColumnTileWidth >= CenterPanelLayout.MinQuarterTile, $"column {m.ColumnTileWidth}");
            Assert.True(m.FontScale >= CenterPanelLayout.MinShrinkScale);
            Assert.All(CenterLayoutLogic.Place(tiles, m.Columns), p => Assert.True(p.Column + p.Span <= m.Columns));
        }
    }

    [Theory, MemberData(nameof(Screens))]
    public void Bigger_text_still_fits(string set, int w, int h, double scale, int taskbar)
    {
        var tiles = set == "user" ? UserTiles() : DefaultTiles();
        var (dw, dh) = CenterPanelLayout.ToDip(w, h - taskbar, scale);
        var m = CenterPanelLayout.Fit(dw, dh, tiles, textScale: 1.15);
        Assert.False(m.NeedsScroll, $"{set} {w}x{h}@{scale}: {m.ContentHeight} > {m.MaxHeight}");
    }

    [Fact]
    public void Wi_Fi_and_Bluetooth_are_compact_toggles()
    {
        var m = CenterPanelLayout.Compute(1280, 672);
        double wifi = CenterPanelLayout.TileHeight(new(CenterTiles.WiFi, M), m);
        double small = CenterPanelLayout.TileHeight(new(CenterTiles.Airplane, S), m);
        Assert.True(wifi <= small, $"Wi-Fi {wifi} vs a small toggle {small}");
        Assert.True(wifi <= 72, $"Wi-Fi {wifi}");
        Assert.True(CenterPanelLayout.TileHeight(new(CenterTiles.Volume, W), m) <= 60);
        Assert.True(CenterPanelLayout.TileHeight(new(CenterTiles.Brightness, W), m) <= 60);
    }

    [Fact]
    public void Starts_at_the_base_width_and_only_grows_when_needed()
    {
        var few = new List<CenterTile> { new(CenterTiles.WiFi, M), new(CenterTiles.Bluetooth, M), new(CenterTiles.Volume, W) };
        var m = CenterPanelLayout.Fit(1024, 592, few);
        Assert.Equal(0, m.Step);
        Assert.Equal(CenterPanelLayout.Compute(1024, 592).Width, m.Width);
        Assert.Equal(4, m.Columns);
        Assert.True(m.ShowHint);

        var all = CenterPanelLayout.Fit(1024, 592, DefaultTiles());   // 1280×800 @125%
        Assert.True(all.Columns > 4, $"{all.Columns} columns");
        Assert.True(all.Width > m.Width);
        Assert.True(all.Width <= 1024 * CenterPanelLayout.MaxWideShare + 1);
    }

    [Fact]
    public void Plans_go_wider_then_smaller()
    {
        var plans = CenterPanelLayout.Plans(1024, 592);
        Assert.Equal(4, plans[0].Columns);
        for (int i = 1; i < plans.Count; i++)
        {
            Assert.True(plans[i].Columns >= plans[i - 1].Columns);
            Assert.True(plans[i].Width >= plans[i - 1].Width);
            Assert.Equal(i, plans[i].Step);
        }
        Assert.Equal(8, plans[^1].Columns);
        Assert.Equal(CenterPanelLayout.MinShrinkScale, plans[^1].FontScale, 3);
        // Small screens may use all their width.
        Assert.True(CenterPanelLayout.Plans(760, 560)[^1].Width > 760 * CenterPanelLayout.MaxWideShare);
    }

    [Fact]
    public void A_later_step_can_be_asked_for()
    {
        var first = CenterPanelLayout.Fit(1024, 592, DefaultTiles());
        var next = CenterPanelLayout.Fit(1024, 592, DefaultTiles(), fromStep: first.Step + 1);
        Assert.True(next.Step > first.Step);
    }

    [Fact]
    public void Absurd_layouts_fall_back_to_scrolling()
    {
        var tiles = CenterTiles.All.Select(i => new CenterTile(i.Kind, i.Sizes.Max())).ToList();
        var m = CenterPanelLayout.Fit(800, 400, tiles, brightnessScreens: 4);
        Assert.True(m.NeedsScroll);
        Assert.Equal(m.Steps - 1, m.Step);
        Assert.False(m.ShowHint);
    }
}

public class IslandVoiceTests
{
    static IslandSettings S(string? voice = null, bool offered = false) => new() { Voice = voice, HeartOffered = offered };

    [Fact]
    public void Heart_is_the_default_when_downloaded()
    {
        Assert.Equal(IslandVoicePlan.Heart, IslandVoice.Plan(S(), false, "en-US", kokoroReady: true, kokoroSupported: true));
        Assert.Equal(IslandVoicePlan.Heart, IslandVoice.Plan(S(), false, "en-GB", true, true));
        Assert.Equal(IslandVoicePlan.Heart, IslandVoice.Plan(S(), false, "", true, true));
        Assert.Equal(IslandVoicePlan.Heart, IslandVoice.Plan(S(offered: true), false, "en-US", true, true)); // "Not now" was only about downloading
    }

    [Fact]
    public void Not_downloaded_offers_Heart_first_once()
    {
        Assert.Equal(IslandVoicePlan.OfferHeart, IslandVoice.Plan(S(), false, "en-US", false, true));
        Assert.Equal(IslandVoicePlan.Shared, IslandVoice.Plan(S(offered: true), false, "en-US", false, true));
        Assert.Equal(IslandVoicePlan.Shared, IslandVoice.Plan(S(), false, "en-US", false, kokoroSupported: false));
        Assert.Equal(IslandVoicePlan.Shared, IslandVoice.Plan(S(), false, "en-US", false, true, heartDownloading: true));
    }

    [Fact]
    public void Explicit_choices_are_kept()
    {
        Assert.Equal(IslandVoicePlan.IslandChoice, IslandVoice.Plan(S("piper:" + IslandVoice.JoeKey), false, "en-US", true, true));
        Assert.Equal(IslandVoicePlan.IslandChoice, IslandVoice.Plan(S("windows:"), true, "en-US", true, true));
        Assert.Equal(IslandVoicePlan.AIChoice, IslandVoice.Plan(S(), aiVoiceChosen: true, "en-US", true, true));
        Assert.Equal(IslandVoicePlan.AIChoice, IslandVoice.Plan(S("nonsense"), true, "en-US", true, true)); // unknown island voice ignored
    }

    [Fact]
    public void Other_languages_keep_the_shared_voice()
    {
        Assert.Equal(IslandVoicePlan.Shared, IslandVoice.Plan(S(), false, "es-ES", true, true));
        Assert.Equal(IslandVoicePlan.Shared, IslandVoice.Plan(S(), false, "de", false, true));
    }

    [Fact]
    public void Parse_voice_ids()
    {
        Assert.Equal((Arctolite.Core.Speech.VoiceKind.Kokoro, "af_heart"), IslandVoice.Parse(IslandVoice.HeartId));
        Assert.Equal((Arctolite.Core.Speech.VoiceKind.Piper, IslandVoice.JoeKey), IslandVoice.Parse("piper:" + IslandVoice.JoeKey));
        Assert.Equal((Arctolite.Core.Speech.VoiceKind.Windows, ""), IslandVoice.Parse("windows:"));
        Assert.Equal((Arctolite.Core.Speech.VoiceKind.Windows, "abc"), IslandVoice.Parse("windows:abc"));
        Assert.Null(IslandVoice.Parse(null));
        Assert.Null(IslandVoice.Parse("kokoro:nobody"));
        Assert.Null(IslandVoice.Parse("piper:nobody"));
        Assert.True(IslandVoice.IsRecommended("kokoro:af_heart"));
        Assert.False(IslandVoice.IsRecommended("piper:" + IslandVoice.JoeKey));
    }

    [Fact]
    public void Old_settings_files_load_as_automatic()
    {
        var x = System.Text.Json.JsonSerializer.Deserialize<CenterExtras>("{\"Island\":{\"ReadAloud\":true}}")!;
        Assert.Null(x.Island.Voice);
        Assert.False(x.Island.HeartOffered);
    }
}
