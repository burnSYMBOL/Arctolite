using Arctolite.Core.Apps.Edges;
using Arctolite.Core.Install;
using Arctolite.Core.Settings;
using Arctolite.Core.Tints;

namespace Arctolite.Tests;

/// <summary>The colour picker's arithmetic, the launcher handle off the top edge, and Arctolite's own shortcut left out of the library.</summary>
public class ColorPickerAndHandleTests
{
    // ───────── HSV ↔ RGB ─────────

    [Theory]
    [InlineData(0, 1, 1, 255, 0, 0)]
    [InlineData(120, 1, 1, 0, 255, 0)]
    [InlineData(240, 1, 1, 0, 0, 255)]
    [InlineData(60, 1, 1, 255, 255, 0)]
    [InlineData(180, 1, 1, 0, 255, 255)]
    [InlineData(300, 1, 1, 255, 0, 255)]
    [InlineData(0, 0, 1, 255, 255, 255)]
    [InlineData(0, 0, 0, 0, 0, 0)]
    [InlineData(200, 0, 0.5, 128, 128, 128)]
    [InlineData(360, 1, 1, 255, 0, 0)]
    [InlineData(-120, 1, 1, 0, 0, 255)]
    public void HsvToRgb(double h, double s, double v, int r, int g, int b) =>
        Assert.Equal(new Rgb((byte)r, (byte)g, (byte)b), ColorMath.ToRgb(new Hsv(h, s, v)));

    [Fact]
    public void RgbToHsvKnownColours()
    {
        var red = ColorMath.ToHsv(new Rgb(255, 0, 0));
        Assert.Equal(0, red.H, 3); Assert.Equal(1, red.S, 3); Assert.Equal(1, red.V, 3);
        var blue = ColorMath.ToHsv(new Rgb(0, 0, 255));
        Assert.Equal(240, blue.H, 3);
        var magenta = ColorMath.ToHsv(new Rgb(255, 0, 128));
        Assert.InRange(magenta.H, 329, 331);
        var grey = ColorMath.ToHsv(new Rgb(128, 128, 128));
        Assert.Equal(0, grey.S, 3);
        Assert.Equal(128 / 255.0, grey.V, 3);
        Assert.Equal(new Hsv(0, 0, 0), ColorMath.ToHsv(new Rgb(0, 0, 0)));
    }

    [Fact]
    public void RgbRoundTripsThroughHsv()
    {
        var rnd = new Random(7);
        for (int i = 0; i < 2000; i++)
        {
            var c = new Rgb((byte)rnd.Next(256), (byte)rnd.Next(256), (byte)rnd.Next(256));
            Assert.Equal(c, ColorMath.ToRgb(ColorMath.ToHsv(c)));
        }
    }

    [Fact]
    public void GreysKeepTheHueTheSliderShows()
    {
        Assert.Equal(210, ColorMath.ToHsv(new Rgb(40, 40, 40), 210).H);
        Assert.Equal(210, ColorMath.ToHsv(new Rgb(0, 0, 0), 210).H);
        Assert.Equal(0, ColorMath.ToHsv(new Rgb(255, 0, 0), 210).H, 3); // a real colour has its own hue
    }

    // ───────── hex ─────────

    [Theory]
    [InlineData("#FF9500", 0xFF, 0x95, 0x00)]
    [InlineData("ff9500", 0xFF, 0x95, 0x00)]
    [InlineData("  #007aff ", 0x00, 0x7A, 0xFF)]
    [InlineData("#FF15CEEB", 0x15, 0xCE, 0xEB)]
    [InlineData("#0F8", 0x00, 0xFF, 0x88)]
    public void ParsesHex(string text, int r, int g, int b)
    {
        Assert.True(ColorMath.TryParseHex(text, out var c));
        Assert.Equal(new Rgb((byte)r, (byte)g, (byte)b), c);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("#")]
    [InlineData("#12345")]
    [InlineData("#GGGGGG")]
    [InlineData("#1234567")]
    [InlineData("red")]
    [InlineData("#-12345")]
    public void RejectsBadHex(string? text) => Assert.False(ColorMath.TryParseHex(text, out _));

    [Fact]
    public void FormatsHex()
    {
        var c = new Rgb(0x0A, 0xBC, 0xFF);
        Assert.Equal("#0ABCFF", ColorMath.ToHex(c));
        Assert.Equal("#FF0ABCFF", ColorMath.ToArgbHex(c));
        Assert.True(ColorMath.SameColor("#FF007AFF", "#007aff"));
        Assert.False(ColorMath.SameColor("#FF007AFF", "#007AFE"));
        Assert.False(ColorMath.SameColor(null, "#007AFF"));
    }

    // ───────── recent colours ─────────

    [Fact]
    public void RecentColoursPutNewestFirstWithoutDuplicates()
    {
        var list = ColorMath.AddRecent(new[] { "#112233", "#FF445566", "nothex", "#112233" }, "#ff445566");
        Assert.Equal(new[] { "#445566", "#112233" }, list);
        var many = Enumerable.Range(0, 30).Select(i => $"#0000{i:X2}").ToList();
        Assert.Equal(ColorMath.MaxRecent, ColorMath.AddRecent(many, "#FFFFFF").Count);
        Assert.Equal("#FFFFFF", ColorMath.AddRecent(many, "#FFFFFF")[0]);
        Assert.Empty(ColorMath.AddRecent(null, "nope"));
    }

    [Fact]
    public void SanitizerKeepsRecentColoursTidy()
    {
        var s = new AppSettings();
        s.General.RecentColors = new List<string> { "#abcdef", "junk", "#ABCDEF", "#123456" };
        SettingsSanitizer.Sanitize(s);
        Assert.Equal(new[] { "#ABCDEF", "#123456" }, s.General.RecentColors);
        s.General.RecentColors = null!;
        SettingsSanitizer.Sanitize(s);
        Assert.NotNull(s.General.RecentColors);
    }

    // ───────── flowing swatches ─────────

    [Fact]
    public void FlowStartsAndEndsOnTheSwatchColour()
    {
        var c = new Rgb(0xFF, 0x95, 0x00);
        var flow = ColorMath.Flow(c);
        Assert.True(flow.Count >= 3);
        Assert.Equal(c, flow[0]);
        Assert.Equal(c, flow[^1]); // loops seamlessly
        Assert.Contains(flow, x => x != c);
        Assert.Equal(ColorMath.Aurora[0], ColorMath.Aurora[^1]);
        // A grey stays grey (no invented hue).
        foreach (var g in ColorMath.Flow(new Rgb(90, 90, 90))) Assert.True(g.R == g.G && g.G == g.B);
    }

    // ───────── the launcher's handle isn't on the top edge ─────────

    [Fact]
    public void TopIsNotOffered()
    {
        Assert.DoesNotContain(EdgeHandle.Top, LauncherHandleRules.Offered);
        Assert.Equal(LauncherHandleRules.Offered.Count, LauncherHandleRules.Names.Count);
        Assert.Equal(1, LauncherHandleRules.IndexOf(EdgeHandle.Top)); // shown as Left until it's moved
        Assert.Equal(2, LauncherHandleRules.IndexOf(EdgeHandle.Right));
        Assert.Equal(0, LauncherHandleRules.IndexOf(EdgeHandle.Off));
    }

    [Theory]
    [InlineData(EdgeHandle.Top, false, false, EdgeHandle.Left)]
    [InlineData(EdgeHandle.Top, true, false, EdgeHandle.Right)]
    [InlineData(EdgeHandle.Top, true, true, EdgeHandle.Off)]
    [InlineData(EdgeHandle.Left, true, true, EdgeHandle.Left)]
    [InlineData(EdgeHandle.Right, false, false, EdgeHandle.Right)]
    [InlineData(EdgeHandle.Off, false, false, EdgeHandle.Off)]
    public void SavedTopMovesOff(EdgeHandle saved, bool leftTaken, bool rightTaken, EdgeHandle expected) =>
        Assert.Equal(expected, LauncherHandleRules.MoveOffTop(saved, leftTaken, rightTaken));

    [Fact]
    public void EdgesHandlesDecideWhichSideIsTaken()
    {
        var c = new EdgesConfig();
        c.Handles.Add(EdgesConfig.DefaultLeft());
        c.Handles.Add(EdgesConfig.DefaultRight());
        // 3.21.1: the right handle is off by default, so the right side is free for the launcher's handle.
        Assert.False(c.Handles[1].Enabled);
        Assert.Equal(EdgeHandle.Right, LauncherHandleRules.MoveOffTop(EdgeHandle.Top, c));
        c.Handles[1].Enabled = true;
        Assert.Equal(EdgeHandle.Off, LauncherHandleRules.MoveOffTop(EdgeHandle.Top, c));
        c.Handles[0].Enabled = false;
        Assert.Equal(EdgeHandle.Left, LauncherHandleRules.MoveOffTop(EdgeHandle.Top, c));
        c.Handles[0].Enabled = true;
        c.Handles[0].Position = 10; c.Handles[0].Length = 10; // a short handle near the top leaves the middle free
        Assert.Equal(EdgeHandle.Left, LauncherHandleRules.MoveOffTop(EdgeHandle.Top, c));
        c.Enabled = false; // Edges switched off: nothing is taken
        Assert.Equal(EdgeHandle.Left, LauncherHandleRules.MoveOffTop(EdgeHandle.Top, c));
        Assert.Equal(EdgeHandle.Left, LauncherHandleRules.MoveOffTop(EdgeHandle.Top, (EdgesConfig?)null));
    }

    // ───────── Arctolite's own shortcut isn't a tile ─────────

    [Theory]
    [InlineData(@"C:\Users\me\AppData\Local\Programs\ArctoliteLaunch\Arctolite.exe", null, null, true)]
    [InlineData(@"D:\Downloads\Arctolite-x64.exe", "", null, true)]
    [InlineData(@"D:\Downloads\Arctolite (1).exe", null, null, true)]
    [InlineData(@"C:\Old\ArctoliteLaunch.exe", null, null, true)]
    [InlineData(@"C:\Old\ArctoliteHome.exe", null, null, true)]
    [InlineData("\"C:\\x\\Arctolite.exe\"", null, null, true)]
    [InlineData(null, null, "shell:ArctoliteLaunch", true)]
    [InlineData(@"C:\x\Arctolite.exe", "--music", null, false)]
    [InlineData(@"C:\x\ArctoliteFiles.exe", null, null, false)]
    [InlineData(@"C:\x\Arctolite-Setup.exe", null, null, false)]
    [InlineData(@"C:\Program Files\Spotify\Spotify.exe", null, null, false)]
    [InlineData(null, null, "shell:Microsoft.WindowsCalculator_8wekyb3d8bbwe!App", false)]
    [InlineData(@"C:\x\Arctolite.lnk", null, null, false)]
    public void RecognisesArctoliteItself(string? exe, string? args, string? id, bool expected) =>
        Assert.Equal(expected, ExeNames.IsLauncherEntry(exe, args, id));
}
