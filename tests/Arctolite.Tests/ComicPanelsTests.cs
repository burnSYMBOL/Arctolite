using Arctolite.Core.Apps.Reader;

namespace Arctolite.Tests;

public class ComicPanelsTests
{
    /// <summary>A synthetic page: a background with panels drawn as a border and a noisy (artwork-like) inside.</summary>
    sealed class Page
    {
        public readonly int W, H;
        public readonly byte[] Px;
        readonly Random _rng = new(7);
        public Page(int w, int h, byte bg = 255) { W = w; H = h; Px = Enumerable.Repeat(bg, w * h).ToArray(); }

        public Page Panel(int x, int y, int w, int h, byte border = 0, bool whiteInside = false)
        {
            for (int yy = y; yy < y + h; yy++)
                for (int xx = x; xx < x + w; xx++)
                {
                    bool edge = xx < x + 2 || yy < y + 2 || xx >= x + w - 2 || yy >= y + h - 2;
                    Px[yy * W + xx] = edge ? border : whiteInside ? (byte)255 : (byte)_rng.Next(30, 200);
                }
            return this;
        }

        public Page Speck(int x, int y, int size = 1, byte v = 0)
        {
            for (int yy = y; yy < y + size; yy++) for (int xx = x; xx < x + size; xx++) Px[yy * W + xx] = v;
            return this;
        }

        public List<PanelRect> Detect(bool rtl = false) => ComicPanels.Detect(Px, W, H, rtl);
    }

    static void Near(double expected, double actual, double tol = 0.03) => Assert.InRange(actual, expected - tol, expected + tol);

    /// <summary>A 2 × 3 grid: 200 × 300 page, 10 px margins and gutters.</summary>
    static Page Grid6()
    {
        var p = new Page(200, 300);
        for (int r = 0; r < 3; r++)
            for (int c = 0; c < 2; c++)
                p.Panel(10 + c * 95, 10 + r * 95, 85, 85);
        return p;
    }

    [Fact]
    public void Finds_a_grid_in_reading_order()
    {
        var panels = Grid6().Detect();
        Assert.Equal(6, panels.Count);
        // Row by row, left to right.
        for (int i = 0; i < 6; i++)
        {
            int r = i / 2, c = i % 2;
            Near((10 + c * 95 + 42.5) / 200.0, panels[i].CenterX);
            Near((10 + r * 95 + 42.5) / 300.0, panels[i].CenterY);
        }
    }

    [Fact]
    public void Manga_reads_each_tier_right_to_left()
    {
        var panels = Grid6().Detect(rtl: true);
        Assert.Equal(6, panels.Count);
        Assert.True(panels[0].CenterX > panels[1].CenterX);
        Assert.True(panels[0].CenterY < panels[2].CenterY);
        Assert.True(panels[2].CenterX > panels[3].CenterX);
    }

    [Fact]
    public void Mixed_tiers_wide_panel_then_three()
    {
        var p = new Page(300, 400)
            .Panel(10, 10, 280, 150)                                       // a wide establishing shot
            .Panel(10, 170, 85, 220).Panel(105, 170, 90, 220).Panel(205, 170, 85, 220);
        var panels = p.Detect();
        Assert.Equal(4, panels.Count);
        Assert.True(panels[0].W > 0.85);
        Assert.True(panels[1].CenterX < panels[2].CenterX && panels[2].CenterX < panels[3].CenterX);
        Assert.All(panels.Skip(1), q => Assert.True(q.CenterY > panels[0].Bottom));
    }

    [Fact]
    public void Nested_cut_a_tall_panel_beside_two_stacked()
    {
        var p = new Page(300, 300).Panel(10, 10, 135, 280).Panel(155, 10, 135, 135).Panel(155, 155, 135, 135);
        var panels = p.Detect();
        Assert.Equal(3, panels.Count);
        Assert.True(panels[0].H > 0.85); // the tall one first
        Assert.True(panels[1].CenterY < panels[2].CenterY);
    }

    [Fact]
    public void Black_background_pages_work_too()
    {
        var p = new Page(200, 300, bg: 0);
        p.Panel(10, 10, 180, 135, border: 255).Panel(10, 155, 180, 135, border: 255);
        Assert.Equal(2, p.Detect().Count);
    }

    [Fact]
    public void White_panels_with_only_a_border_are_not_split()
    {
        var p = new Page(200, 300).Panel(10, 10, 180, 135, whiteInside: true).Panel(10, 155, 180, 135, whiteInside: true);
        var panels = p.Detect();
        Assert.Equal(2, panels.Count);
        Near(0.5, panels[0].CenterX);
    }

    [Fact]
    public void A_splash_page_or_blank_page_has_no_panels()
    {
        Assert.Empty(new Page(200, 300).Panel(10, 10, 180, 280).Detect());
        Assert.Empty(new Page(200, 300).Detect());
        Assert.Empty(ComicPanels.Detect(new byte[10], 2, 5, false));
    }

    [Fact]
    public void Page_numbers_and_specks_are_ignored()
    {
        var p = Grid6().Speck(98, 293, 3).Speck(100, 50).Speck(60, 100);
        var panels = p.Detect();
        Assert.Equal(6, panels.Count);
    }

    [Fact]
    public void A_sliver_is_merged_into_its_neighbour()
    {
        // A thin caption strip under the first panel joins it rather than becoming a panel of its own.
        var p = new Page(200, 300).Panel(10, 10, 180, 120).Panel(10, 136, 180, 8).Panel(10, 160, 180, 130);
        var panels = p.Detect();
        Assert.Equal(2, panels.Count);
        Assert.True(panels[0].Bottom > 140 / 300.0);
    }

    [Fact]
    public void Cache_lines_round_trip()
    {
        var panels = Grid6().Detect();
        var line = ComicPanels.Serialize(12, panels);
        Assert.True(ComicPanels.TryParse(line, out var page, out var back));
        Assert.Equal(12, page);
        Assert.Equal(panels.Count, back.Count);
        for (int i = 0; i < panels.Count; i++) Near(panels[i].X, back[i].X, 0.001);
        Assert.True(ComicPanels.TryParse(ComicPanels.Serialize(3, new List<PanelRect>()), out _, out var none));
        Assert.Empty(none);
        Assert.False(ComicPanels.TryParse("junk", out _, out _));
    }

    [Fact]
    public void Camera_frames_and_steps()
    {
        // A quarter-page panel in a 1000 × 1000 view of a 500 × 1000 page placed at (250, 0).
        var (z, ox, oy) = GuidedCamera.Frame(new PanelRect(0, 0, 0.5, 0.25), 250, 0, 500, 1000, 1000, 1000, margin: 0);
        Assert.Equal(4, z, 3);
        // The panel's centre (375, 125) lands in the middle of the view.
        Assert.Equal(500, 375 * z + ox, 3);
        Assert.Equal(500, 125 * z + oy, 3);
        Assert.True(GuidedCamera.Frame(new PanelRect(0, 0, 0.01, 0.01), 0, 0, 100, 100, 1000, 1000).Zoom <= GuidedCamera.MaxZoom);
        Assert.Equal(0, GuidedCamera.Ease(0), 6);
        Assert.Equal(1, GuidedCamera.Ease(1), 6);
        Assert.Equal(0.5, GuidedCamera.Ease(0.5), 6);
        Assert.True(GuidedCamera.Ease(0.1) < 0.1);
        Assert.Equal((1, 0), GuidedCamera.Step(0, 3, 1));
        Assert.Equal((0, 1), GuidedCamera.Step(2, 3, 1));
        Assert.Equal((-1, -1), GuidedCamera.Step(0, 3, -1));
        Assert.Equal((0, 1), GuidedCamera.Step(0, 0, 1)); // no panels: the page is one step
        Assert.InRange(GuidedCamera.DurationMs(1, 3, 400, 1400), 250, 650);
    }

    [Fact]
    public void Actual_size_fit_uses_the_dpi()
    {
        Assert.Equal((1000, 1500), ComicLayout.Fit(1000, 1500, 800, 600, ComicFit.Actual));
        var (w, h) = ComicLayout.Fit(1000, 1500, 800, 600, ComicFit.Actual, 1.5);
        Assert.Equal(1000 / 1.5, w, 3);
        Assert.Equal(1000, h, 3);
    }

    [Fact]
    public void Cinematic_camera_eases_dollies_and_drifts()
    {
        Assert.Equal(0, GuidedCamera.EaseSine(0), 6);
        Assert.Equal(1, GuidedCamera.EaseSine(1), 6);
        Assert.Equal(0.5, GuidedCamera.EaseSine(0.5), 6);
        Assert.Equal(GuidedCamera.DefaultMoveMs, GuidedCamera.ClampMoveMs(double.NaN));
        Assert.Equal(600, GuidedCamera.ClampMoveMs(100));
        Assert.Equal(900, GuidedCamera.ClampMoveMs(5000));
        // A nudge is quicker than the base; a long trip slower, but bounded.
        Assert.True(GuidedCamera.CinematicMs(750, 0, 2, 2) < 750);
        Assert.True(GuidedCamera.CinematicMs(750, 3, 2, 3) > 750);
        Assert.True(GuidedCamera.CinematicMs(900, 50, 1, 5) <= 900 * 1.35 + 0.001);
        // Neighbours: no pull back. Far apart: pull back, up to 40 %.
        Assert.Equal(0, GuidedCamera.DollyPull(0.3));
        Assert.True(GuidedCamera.DollyPull(2) > 0.2);
        Assert.Equal(0.4, GuidedCamera.DollyPull(10), 6);
        // The dolly starts and ends on the shots, is wider in the middle, and never wider than the page.
        Assert.Equal(2, GuidedCamera.DollyZoom(2, 3, 0.3, 0), 6);
        Assert.Equal(3, GuidedCamera.DollyZoom(2, 3, 0.3, 1), 6);
        Assert.True(GuidedCamera.DollyZoom(2, 2, 0.3, 0.5) < 2);
        Assert.Equal(1, GuidedCamera.DollyZoom(1.1, 1.1, 0.4, 0.5, minZoom: 1), 6);
        Assert.True(GuidedCamera.Screens(2, 2, 600, 1200) > 0.9);
        // The drift: big panels only, gentle, along the reading direction.
        Assert.True(GuidedCamera.WantsDrift(new PanelRect(0, 0, 1, 0.4)));
        Assert.False(GuidedCamera.WantsDrift(new PanelRect(0, 0, 0.3, 0.3)));
        var (dz, dx, _) = GuidedCamera.Drift(1, 100, 100, rtl: false);
        Assert.InRange(dz, 1.04, 1.05);
        Assert.True(dx > 0);
        Assert.True(GuidedCamera.Drift(1, 100, 100, rtl: true).Dx < 0);
        Assert.Equal(1, GuidedCamera.Drift(0, 100, 100, false).Zoom, 6);
    }

    // ───── 3.8: robust detection, fallback tiles, motion policy ─────

    /// <summary>A colour page (Bgr32: blue, green, red, unused) with a gutter colour and panels of random colourful "art".</summary>
    sealed class ColorPage
    {
        public readonly int W, H;
        public readonly byte[] Px;
        readonly Random _rng = new(11);
        public ColorPage(int w, int h, (byte B, byte G, byte R) bg)
        {
            W = w; H = h; Px = new byte[w * h * 4];
            for (int i = 0; i < w * h; i++) { Px[i * 4] = bg.B; Px[i * 4 + 1] = bg.G; Px[i * 4 + 2] = bg.R; }
        }

        public ColorPage Panel(int x, int y, int w, int h)
        {
            for (int yy = y; yy < y + h; yy++)
                for (int xx = x; xx < x + w; xx++)
                {
                    int o = (yy * W + xx) * 4;
                    Px[o] = (byte)_rng.Next(0, 256); Px[o + 1] = (byte)_rng.Next(0, 256); Px[o + 2] = (byte)_rng.Next(0, 256);
                }
            return this;
        }

        public List<PanelRect> Detect(bool rtl = false) => ComicPanels.DetectColor(Px, W, H, rtl);
    }

    [Fact]
    public void Black_gutters_with_borderless_art_panels()
    {
        // Pure black gutters, art panels with no light frame (dark ink in the art too).
        var p = new Page(200, 300, bg: 0);
        for (int r = 0; r < 3; r++)
            for (int c = 0; c < 2; c++)
                p.Panel(10 + c * 95, 10 + r * 95, 85, 85, border: 90);
        var panels = p.Detect();
        Assert.Equal(6, panels.Count);
        Assert.True(panels[0].CenterX < panels[1].CenterX && panels[1].CenterY < panels[2].CenterY);
    }

    [Fact]
    public void Coloured_gutters_are_found_in_colour()
    {
        // A saturated blue gutter around colourful panels: a 2 × 2 grid.
        var p = new ColorPage(240, 320, (200, 70, 30));
        for (int r = 0; r < 2; r++)
            for (int c = 0; c < 2; c++)
                p.Panel(12 + c * 112, 12 + r * 150, 104, 140);
        var panels = p.Detect();
        Assert.Equal(4, panels.Count);
        Near((12 + 52) / 240.0, panels[0].CenterX);
        Near((12 + 112 + 52) / 240.0, panels[1].CenterX);
        Assert.True(panels[2].CenterY > panels[0].Bottom);
        // Manga order in colour too.
        var rtl = p.Detect(rtl: true);
        Assert.True(rtl[0].CenterX > rtl[1].CenterX);
    }

    [Fact]
    public void Coloured_gutter_of_the_same_brightness_as_the_art()
    {
        // Grey-equivalent art: every art pixel has roughly the gutter's brightness but another hue, so only colour tells them apart.
        var p = new ColorPage(200, 300, (40, 160, 160)); // a teal-ish gutter
        var rng = new Random(5);
        void Art(int x, int y, int w, int h)
        {
            for (int yy = y; yy < y + h; yy++)
                for (int xx = x; xx < x + w; xx++)
                {
                    int o = (yy * 200 + xx) * 4;
                    // Reds and magentas of a similar luma.
                    p.Px[o] = (byte)rng.Next(120, 200); p.Px[o + 1] = (byte)rng.Next(40, 90); p.Px[o + 2] = (byte)rng.Next(200, 256);
                }
        }
        Art(10, 10, 180, 135);
        Art(10, 155, 180, 135);
        Assert.Equal(2, p.Detect().Count);
    }

    [Fact]
    public void Full_bleed_art_falls_back_to_white_gutters()
    {
        // Two tiers that run off the page's edges, split by a white gutter: the border is mostly art, not gutter.
        // Dark, fairly even art (a night scene), so the commonest border shade is the art's, not the gutter's.
        var p = new Page(200, 300, bg: 255);
        var rng = new Random(9);
        for (int y = 0; y < 300; y++)
            for (int x = 0; x < 200; x++)
                if (y < 144 || y >= 156) p.Px[y * 200 + x] = (byte)rng.Next(50, 90);
        var panels = p.Detect();
        Assert.Equal(2, panels.Count);
        Assert.True(panels[0].CenterY < panels[1].CenterY);
        Assert.True(panels[0].W > 0.95);
    }

    [Fact]
    public void Noisy_scans_with_speckled_gutters()
    {
        // A scan: paper that isn't quite white and specks of dirt across the gutters.
        var p = Grid6();
        var rng = new Random(3);
        for (int i = 0; i < p.Px.Length; i++)
        {
            if (p.Px[i] == 255) p.Px[i] = (byte)rng.Next(225, 256);
            if (rng.NextDouble() < 0.025) p.Px[i] = (byte)rng.Next(0, 60);
        }
        var panels = p.Detect();
        Assert.Equal(6, panels.Count);
        Near((10 + 42.5) / 200.0, panels[0].CenterX, 0.05);
    }

    [Fact]
    public void Fallback_tiles_portrait_page_in_a_landscape_window()
    {
        // A 2:3 page in a 16:9 window: three full-width rows, top to bottom, a little overlap, covering the page.
        var tiles = ComicPanels.Tiles(2, 3, 1600, 900, rightToLeft: false);
        Assert.Equal(3, tiles.Count);
        Assert.All(tiles, t => Assert.True(t.W > 0.99));
        Assert.True(tiles[0].CenterY < tiles[1].CenterY && tiles[1].CenterY < tiles[2].CenterY);
        Assert.Equal(0, tiles[0].Y, 6);
        Assert.Equal(1, tiles[2].Bottom, 6);
        Assert.True(tiles[0].Bottom > tiles[1].Y); // overlap
    }

    [Fact]
    public void Fallback_tiles_portrait_window_and_manga()
    {
        // A 2:3 page in a 9:16 window: a 2 × 2 grid in reading order.
        var tiles = ComicPanels.Tiles(2, 3, 900, 1600, rightToLeft: false);
        Assert.Equal(4, tiles.Count);
        Assert.True(tiles[0].CenterX < tiles[1].CenterX);
        Assert.True(tiles[1].CenterY < tiles[2].CenterY);
        var manga = ComicPanels.Tiles(2, 3, 900, 1600, rightToLeft: true);
        Assert.True(manga[0].CenterX > manga[1].CenterX);
        // A double-page spread in a landscape window: columns.
        var wide = ComicPanels.Tiles(3, 2, 1600, 900, rightToLeft: false);
        Assert.InRange(wide.Count, 2, 6);
        Assert.True(wide[0].CenterX < wide[1].CenterX);
        // Every layout covers the whole page and gives the camera at least two moves.
        foreach (var (pw, ph, vw, vh) in new[] { (2.0, 3.0, 1600.0, 900.0), (1.0, 1.0, 800.0, 800.0), (5.0, 1.0, 400.0, 900.0), (1.0, 6.0, 1920.0, 1080.0) })
        {
            var t = ComicPanels.Tiles(pw, ph, vw, vh, false);
            Assert.InRange(t.Count, 2, 6);
            Assert.Equal(0, t.Min(r => r.X), 6);
            Assert.Equal(0, t.Min(r => r.Y), 6);
            Assert.Equal(1, t.Max(r => r.Right), 6);
            Assert.Equal(1, t.Max(r => r.Bottom), 6);
        }
    }

    [Fact]
    public void Camera_moves_unless_Arctolites_own_switches_say_otherwise()
    {
        // Windows' animation effects and the battery aren't inputs: only Arctolite's Animations and Reduce motion.
        Assert.Equal(GuidedMotion.Glide, GuidedCamera.MotionFor(animationsOn: true, reduceMotion: false));
        Assert.Equal(GuidedMotion.Fade, GuidedCamera.MotionFor(true, true));
        Assert.Equal(GuidedMotion.Cut, GuidedCamera.MotionFor(false, false));
        // Battery saver lowers the frame rate, it doesn't stop the camera or the drift.
        Assert.Equal(0, GuidedCamera.FrameIntervalMs(false));
        Assert.InRange(GuidedCamera.FrameIntervalMs(true), 30, 40);
        Assert.True(GuidedCamera.DriftAllowed(GuidedMotion.Glide, driftOn: true));
        Assert.False(GuidedCamera.DriftAllowed(GuidedMotion.Fade, true));
        Assert.False(GuidedCamera.DriftAllowed(GuidedMotion.Glide, false));
    }

    [Fact]
    public void Diagnostic_line_says_what_was_found_and_why_the_camera_stops()
    {
        Assert.Equal("Guided view: 6 panels on this page · camera running", GuidedCamera.Describe(true, false, 6, false, GuidedMotion.Glide, false));
        Assert.Contains("3 parts", GuidedCamera.Describe(true, false, 3, true, GuidedMotion.Glide, false));
        Assert.Contains("paused because Reduce motion", GuidedCamera.Describe(true, false, 4, false, GuidedMotion.Fade, false));
        Assert.Contains("paused because animations are off", GuidedCamera.Describe(true, false, 4, false, GuidedMotion.Cut, false));
        Assert.Contains("battery saver", GuidedCamera.Describe(true, false, 4, false, GuidedMotion.Glide, true));
        Assert.Contains("finding", GuidedCamera.Describe(true, true, 1, false, GuidedMotion.Glide, false));
        Assert.StartsWith("Guided view is off", GuidedCamera.Describe(false, false, 1, false, GuidedMotion.Glide, false));
    }
}
