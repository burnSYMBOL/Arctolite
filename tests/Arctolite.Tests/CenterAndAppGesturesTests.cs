using Arctolite.Core.Apps.Center;
using Arctolite.Core.Apps.Edges;

namespace Arctolite.Tests;

public class AppGestureMatchTests
{
    [Theory]
    [InlineData("chrome.exe", "exe:chrome")]
    [InlineData(@"C:\Program Files\Google\Chrome\Application\CHROME.EXE", "exe:chrome")]
    [InlineData("exe:Code.exe", "exe:code")]
    [InlineData("app:Reader", "app:reader")]
    [InlineData("  \"notepad.exe\" ", "exe:notepad")]
    [InlineData("", null)]
    [InlineData("app:", null)]
    [InlineData("exe:.exe", null)]
    public void Normalizes_matches(string input, string? expected) => Assert.Equal(expected, AppMatch.Normalize(input));

    [Fact]
    public void App_key_beats_exe_match()
    {
        var fg = ForegroundApp.FromArctolite("reader");
        Assert.Equal(2, AppMatch.Score("app:reader", fg));
        Assert.Equal(1, AppMatch.Score("exe:arctolite", fg));
        Assert.Equal(0, AppMatch.Score("app:player", fg));
        var s = new AppGestureSettings();
        s.Rules.Add(new AppGestureRule { Match = "exe:arctolite", Actions = { ["SwipeIn"] = "x" } });
        s.Rules.Add(new AppGestureRule { Match = "app:reader", Actions = { ["SwipeIn"] = "y" } });
        Assert.Equal("y", AppGestures.Resolve(s, fg, EdgeSide.Right, EdgeGesture.SwipeIn));
        Assert.Equal("x", AppGestures.Resolve(s, ForegroundApp.FromArctolite("notes"), EdgeSide.Right, EdgeGesture.SwipeIn));
    }

    [Fact]
    public void Exe_match_ignores_case_and_path()
    {
        var fg = ForegroundApp.FromExe(@"C:\Apps\SumatraPDF.exe");
        Assert.Equal("sumatrapdf", fg.Exe);
        Assert.Equal(1, AppMatch.Score("SumatraPDF.exe", fg));
    }
}

public class AppGestureResolveTests
{
    [Fact]
    public void Built_in_defaults_for_Arctolite_apps()
    {
        var s = new AppGestureSettings();
        var reader = ForegroundApp.FromArctolite("reader");
        Assert.Equal("cmd:page.next", AppGestures.Resolve(s, reader, EdgeSide.Right, EdgeGesture.SwipeIn, out var src));
        Assert.Equal(AppGestureSource.BuiltIn, src);
        Assert.Equal("cmd:page.prev", AppGestures.Resolve(s, reader, EdgeSide.Left, EdgeGesture.SwipeIn));
        Assert.Null(AppGestures.Resolve(s, reader, EdgeSide.Right, EdgeGesture.SlideUp)); // the handle's own action

        foreach (var media in new[] { "player", "music", "podcasts" })
        {
            var fg = ForegroundApp.FromArctolite(media);
            Assert.Equal("cmd:seek.forward", AppGestures.Resolve(s, fg, EdgeSide.Right, EdgeGesture.SwipeIn));
            Assert.Equal("cmd:seek.back", AppGestures.Resolve(s, fg, EdgeSide.Left, EdgeGesture.SwipeIn));
            Assert.Equal("cmd:track.next", AppGestures.Resolve(s, fg, EdgeSide.Right, EdgeGesture.LongSwipe));
        }
        Assert.Equal("cmd:photo.next", AppGestures.Resolve(s, ForegroundApp.FromArctolite("photos"), EdgeSide.Right, EdgeGesture.SwipeIn));
        Assert.Equal("cmd:nav.back", AppGestures.Resolve(s, ForegroundApp.FromArctolite("browser"), EdgeSide.Left, EdgeGesture.SwipeIn));
        Assert.Null(AppGestures.Resolve(s, ForegroundApp.FromArctolite("notes"), EdgeSide.Right, EdgeGesture.SwipeIn));
        Assert.Null(AppGestures.Resolve(s, ForegroundApp.FromExe("chrome.exe"), EdgeSide.Right, EdgeGesture.SwipeIn));
    }

    [Fact]
    public void Switches_turn_everything_or_built_ins_off()
    {
        var reader = ForegroundApp.FromArctolite("reader");
        Assert.Null(AppGestures.Resolve(new AppGestureSettings { Enabled = false }, reader, EdgeSide.Right, EdgeGesture.SwipeIn));
        Assert.Null(AppGestures.Resolve(new AppGestureSettings { BuiltIns = false }, reader, EdgeSide.Right, EdgeGesture.SwipeIn));
        Assert.Null(AppGestures.Resolve(new AppGestureSettings(), null, EdgeSide.Right, EdgeGesture.SwipeIn));
    }

    [Fact]
    public void User_rules_override_side_first_then_any_side_and_can_restore_the_handle()
    {
        var s = new AppGestureSettings();
        var r = AppGestures.GetOrAdd(s, "app:reader", "Arctolite Reader");
        var reader = ForegroundApp.FromArctolite("reader");
        // An empty rule keeps the built-ins.
        Assert.Equal("cmd:page.next", AppGestures.Resolve(s, reader, EdgeSide.Right, EdgeGesture.SwipeIn));
        r.Actions["SwipeIn"] = "media.playpause";
        Assert.Equal("media.playpause", AppGestures.Resolve(s, reader, EdgeSide.Right, EdgeGesture.SwipeIn, out var src));
        Assert.Equal(AppGestureSource.User, src);
        r.Actions["Right.SwipeIn"] = "keys:PageDown";
        Assert.Equal("keys:PageDown", AppGestures.Resolve(s, reader, EdgeSide.Right, EdgeGesture.SwipeIn));
        Assert.Equal("media.playpause", AppGestures.Resolve(s, reader, EdgeSide.Left, EdgeGesture.SwipeIn));
        r.Actions["Right.SwipeIn"] = AppActionKeys.HandleDefault;
        Assert.Null(AppGestures.Resolve(s, reader, EdgeSide.Right, EdgeGesture.SwipeIn));
        r.Enabled = false; // a switched-off rule: the built-ins again
        Assert.Equal("cmd:page.next", AppGestures.Resolve(s, reader, EdgeSide.Right, EdgeGesture.SwipeIn));
        Assert.Same(r, AppGestures.GetOrAdd(s, "APP:Reader", "x"));
    }

    [Fact]
    public void Effective_lists_user_over_built_in()
    {
        var s = new AppGestureSettings();
        var r = AppGestures.GetOrAdd(s, "app:player", "Player");
        r.Actions["Right.SwipeIn"] = "keys:Right";
        r.Actions["DoubleTap"] = "cmd:playpause";
        var eff = AppGestures.Effective(s, "app:player");
        Assert.Contains(eff, e => e.Slot == "Right.SwipeIn" && e.Action == "keys:Right" && e.Source == AppGestureSource.User);
        Assert.Contains(eff, e => e.Slot == "Left.SwipeIn" && e.Action == "cmd:seek.back" && e.Source == AppGestureSource.BuiltIn);
        Assert.Contains(eff, e => e.Slot == "DoubleTap" && e.Source == AppGestureSource.User);
        Assert.Equal(eff.Count, eff.Select(e => e.Slot).Distinct().Count());
    }

    [Theory]
    [InlineData("SwipeIn", true, null, EdgeGesture.SwipeIn)]
    [InlineData("right.longswipe", true, EdgeSide.Right, EdgeGesture.LongSwipe)]
    [InlineData("Draw", false, null, EdgeGesture.None)]
    [InlineData("None", false, null, EdgeGesture.None)]
    [InlineData("Middle.SwipeIn", false, null, EdgeGesture.None)]
    [InlineData("1.SwipeIn", false, null, EdgeGesture.None)]
    [InlineData("Left.Right.SwipeIn", false, null, EdgeGesture.None)]
    public void Parses_slots(string slot, bool ok, EdgeSide? side, EdgeGesture g)
    {
        Assert.Equal(ok, AppGestures.TryParseSlot(slot, out var s, out var gg));
        if (!ok) return;
        Assert.Equal(side, s);
        Assert.Equal(g, gg);
    }

    [Fact]
    public void Repair_cleans_rules_and_survives_round_trip()
    {
        var json = """
        { "Version": 2, "Apps": { "Enabled": true, "BuiltIns": false, "Rules": [
            { "Match": "Chrome.exe", "Name": "", "Actions": { "left.swipein": "keys:Alt+Left", "Bogus": "x", "SlideUp": "" } },
            { "Match": "exe:chrome", "Name": "dup", "Actions": {} },
            { "Match": "", "Actions": {} },
            null ] } }
        """;
        var c = EdgesConfigStore.Parse(json);
        Assert.False(c.Apps.BuiltIns);
        var r = Assert.Single(c.Apps.Rules);
        Assert.Equal("exe:chrome", r.Match);
        Assert.Equal("chrome", r.Name);
        Assert.Equal(new[] { "Left.SwipeIn" }, r.Actions.Keys.ToArray());
        var again = EdgesConfigStore.Parse(EdgesConfigStore.Serialize(c));
        Assert.Equal("keys:Alt+Left", again.Apps.Rules[0].Actions["Left.SwipeIn"]);
    }

    [Fact]
    public void Older_settings_get_per_app_defaults()
    {
        var c = EdgesConfigStore.Parse("""{ "Version": 2, "Handles": [] }""");
        Assert.NotNull(c.Apps);
        Assert.True(c.Apps.Enabled);
        Assert.True(c.Apps.BuiltIns);
        Assert.Empty(c.Apps.Rules);
    }
}

public class KeyComboTests
{
    [Theory]
    [InlineData("Alt+Left", "Alt+Left", new ushort[] { 0x12, 0x25 })]
    [InlineData("shift + ctrl + tab", "Ctrl+Shift+Tab", new ushort[] { 0x11, 0x10, 0x09 })]
    [InlineData("PageDown", "PageDown", new ushort[] { 0x22 })]
    [InlineData("pgdn", "PageDown", new ushort[] { 0x22 })]
    [InlineData("Ctrl++", "Ctrl+Plus", new ushort[] { 0x11, 0xBB })]
    [InlineData("control+w", "Ctrl+W", new ushort[] { 0x11, (ushort)'W' })]
    [InlineData("F11", "F11", new ushort[] { 0x7A })]
    [InlineData("MediaNext", "MediaNext", new ushort[] { 0xB0 })]
    public void Parses(string text, string normal, ushort[] vks)
    {
        var k = KeyCombo.Parse(text);
        Assert.NotNull(k);
        Assert.Equal(normal, k!.Text);
        Assert.Equal(vks, k.Keys.ToArray());
    }

    [Theory]
    [InlineData("")]
    [InlineData("Ctrl")]
    [InlineData("A+B")]
    [InlineData("Ctrl+Banana")]
    public void Rejects(string text) => Assert.Null(KeyCombo.Parse(text));

    [Fact]
    public void Every_preset_and_fallback_parses()
    {
        foreach (var (combo, _) in KeyCombo.Presets) Assert.NotNull(KeyCombo.Parse(combo));
        foreach (var c in AppCommandIds.All) Assert.NotNull(KeyCombo.Parse(c.FallbackKeys));
    }

    [Fact]
    public void Action_key_prefixes()
    {
        Assert.True(AppActionKeys.TryCommand("cmd:page.next", out var id));
        Assert.Equal("page.next", id);
        Assert.False(AppActionKeys.TryCommand("cmd:", out _));
        Assert.False(AppActionKeys.TryCommand("media.next", out _));
        Assert.True(AppActionKeys.TryKeys("keys:alt+left", out var k));
        Assert.Equal("Alt+Left", k.Text);
        Assert.False(AppActionKeys.TryKeys("keys:nope", out _));
    }
}

public class CenterLayoutTests
{
    [Fact]
    public void Default_layout_is_valid_and_unique()
    {
        var d = CenterTiles.Default();
        var r = CenterLayoutLogic.Repair(d);
        Assert.Equal(d.Tiles.Select(t => (t.Kind, t.Size)), r.Tiles.Select(t => (t.Kind, t.Size)));
        Assert.Equal(d.Tiles.Count, d.Tiles.Select(t => t.Kind).Distinct().Count());
        Assert.DoesNotContain(d.Tiles, t => t.Kind == CenterTiles.AI); // 3.15: retired (the island tile does it)
        Assert.Contains(d.Tiles, t => t.Kind == CenterTiles.Island);
        Assert.Contains(d.Tiles, t => t.Kind == CenterTiles.Mixer);
    }

    [Fact]
    public void Repair_drops_unknown_duplicate_and_fixes_sizes()
    {
        var l = new CenterLayout { Tiles = { new("wifi", CenterTileSize.Wide), new("wifi", CenterTileSize.Small), new("nope", CenterTileSize.Small), null!, new("brightness", CenterTileSize.Small) } };
        var r = CenterLayoutLogic.Repair(l);
        Assert.Equal(new[] { "wifi", "brightness" }, r.Tiles.Select(t => t.Kind));
        Assert.Equal(CenterTileSize.Wide, r.Tiles[0].Size);
        Assert.Equal(CenterTileSize.Wide, r.Tiles[1].Size); // brightness only comes wide
        Assert.NotEmpty(CenterLayoutLogic.Repair(null).Tiles);
        Assert.Empty(CenterLayoutLogic.Repair(new CenterLayout()).Tiles); // all removed on purpose stays empty
    }

    [Fact]
    public void Add_remove_move_resize()
    {
        var l = new CenterLayout();
        Assert.True(CenterLayoutLogic.Add(l, "wifi"));
        Assert.False(CenterLayoutLogic.Add(l, "wifi"));
        Assert.False(CenterLayoutLogic.Add(l, "nope"));
        Assert.True(CenterLayoutLogic.Add(l, "lock"));
        Assert.True(CenterLayoutLogic.Add(l, "island", at: 0));
        Assert.Equal(new[] { "island", "wifi", "lock" }, l.Tiles.Select(t => t.Kind));
        Assert.Equal(CenterTileSize.Medium, l.Tiles[1].Size);
        Assert.True(CenterLayoutLogic.Move(l, 0, 2));
        Assert.Equal(new[] { "wifi", "lock", "island" }, l.Tiles.Select(t => t.Kind));
        Assert.False(CenterLayoutLogic.Move(l, 1, 1));
        Assert.False(CenterLayoutLogic.Move(l, 2, 99)); // already last
        // wifi: Small → Medium → Wide → Small
        Assert.True(CenterLayoutLogic.CycleSize(l, 0));
        Assert.Equal(CenterTileSize.Wide, l.Tiles[0].Size);
        Assert.True(CenterLayoutLogic.CycleSize(l, 0));
        Assert.Equal(CenterTileSize.Small, l.Tiles[0].Size);
        Assert.True(CenterLayoutLogic.Add(l, "brightness"));
        Assert.False(CenterLayoutLogic.CycleSize(l, l.Tiles.Count - 1));
        Assert.DoesNotContain(CenterLayoutLogic.Available(l), i => i.Kind == "wifi");
        Assert.True(CenterLayoutLogic.Remove(l, 0));
        Assert.False(CenterLayoutLogic.Remove(l, 10));
        Assert.Contains(CenterLayoutLogic.Available(l), i => i.Kind == "wifi");
    }

    [Fact]
    public void Places_tiles_in_rows()
    {
        var tiles = new List<CenterTile>
        {
            new("a", CenterTileSize.Small), new("b", CenterTileSize.Medium), new("c", CenterTileSize.Medium), // c doesn't fit row 0
            new("d", CenterTileSize.Small), new("e", CenterTileSize.Wide), new("f", CenterTileSize.Small),
        };
        var p = CenterLayoutLogic.Place(tiles);
        Assert.Equal(new TilePlacement(0, 0, 0, 1), p[0]);
        Assert.Equal(new TilePlacement(1, 0, 1, 2), p[1]);
        Assert.Equal(new TilePlacement(2, 1, 0, 2), p[2]);
        Assert.Equal(new TilePlacement(3, 1, 2, 1), p[3]);
        Assert.Equal(new TilePlacement(4, 2, 0, 4), p[4]);
        Assert.Equal(new TilePlacement(5, 3, 0, 1), p[5]);
    }
}

public class MixerLogicTests
{
    static AudioSessionInfo S(string id, int pid, string? exe, float vol = 0.5f, bool muted = false, AudioSessionStateKind st = AudioSessionStateKind.Active, bool sys = false, string? dn = null, string? pn = null)
        => new(id, pid, exe, dn, pn, sys, vol, muted, st);

    [Fact]
    public void Groups_by_app_and_orders()
    {
        var rows = MixerLogic.Group(new[]
        {
            S("1", 10, @"C:\x\chrome.exe", 0.3f, true, pn: "chrome"),
            S("2", 11, @"C:\X\CHROME.EXE", 0.8f, false, AudioSessionStateKind.Inactive, pn: "chrome"),
            S("3", 0, null, sys: true, dn: "@%SystemRoot%\\System32\\AudioSrv.Dll,-202"),
            S("4", 20, @"C:\s\spotify.exe", st: AudioSessionStateKind.Inactive, pn: "Spotify"),
            S("5", 30, @"C:\v\vlc.exe", st: AudioSessionStateKind.Expired),
            S("6", 40, null, dn: "Zoom audio"),
        }, exe => exe?.EndsWith("chrome.exe", StringComparison.OrdinalIgnoreCase) == true ? "Google Chrome" : null);
        Assert.Equal(new[] { "Google Chrome", "Zoom audio", "Spotify", "System sounds" }, rows.Select(r => r.Name));
        var chrome = rows[0];
        Assert.Equal(new[] { "1", "2" }, chrome.SessionIds);
        Assert.Equal(0.8f, chrome.Volume);
        Assert.False(chrome.Muted); // one session isn't muted
        Assert.True(chrome.Active);
        Assert.True(rows[^1].IsSystemSounds);
        Assert.DoesNotContain(rows, r => r.Name.Contains("vlc", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Names_and_signature()
    {
        Assert.Equal("Msedge", MixerLogic.Pretty("msedge.exe"));
        Assert.Equal(73, MixerLogic.Percent(0.7301f));
        Assert.Equal(100, MixerLogic.Percent(2f));
        var a = MixerLogic.Group(new[] { S("1", 1, "a.exe") });
        var b = MixerLogic.Group(new[] { S("1", 1, "a.exe", 0.9f) });
        Assert.Equal(MixerLogic.Signature(a), MixerLogic.Signature(b)); // only a volume changed: no rebuild
    }
}
