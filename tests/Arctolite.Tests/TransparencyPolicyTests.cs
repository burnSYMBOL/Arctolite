using Arctolite.Core.Apps.Center;
using Arctolite.Core.Settings;

namespace Arctolite.Tests;

/// <summary>3.17: see-through windows composited by DWM when safe, the 3.16.3 layered path otherwise.</summary>
public class TransparencyPolicyTests
{
    [Fact]
    public void Healthy_hardware_PC_is_composited()
    {
        var c = new TransparencyConditions();
        Assert.Equal(TransparencyPath.Composited, TransparencyPolicy.Decide(c));
        Assert.Null(TransparencyPolicy.Reason(c));
    }

    [Theory]
    [InlineData("compat")]
    [InlineData("safe")]
    [InlineData("nodwm")]
    [InlineData("software")]
    [InlineData("tier1")]
    [InlineData("tier0")]
    [InlineData("remote")]
    [InlineData("probe")]
    [InlineData("clickthrough")]
    public void Every_fallback_takes_the_layered_path(string why)
    {
        var c = why switch
        {
            "compat" => new TransparencyConditions { Compatibility = true },
            "safe" => new TransparencyConditions { SafeMode = true },
            "nodwm" => new TransparencyConditions { DwmComposition = false },
            "software" => new TransparencyConditions { SoftwareRendering = true },
            "tier1" => new TransparencyConditions { RenderTier = 1 },
            "tier0" => new TransparencyConditions { RenderTier = 0 },
            "remote" => new TransparencyConditions { RemoteSession = true },
            "probe" => new TransparencyConditions { ProbeFailed = true },
            _ => new TransparencyConditions { NeedsClickThrough = true },
        };
        Assert.Equal(TransparencyPath.Layered, TransparencyPolicy.Decide(c));
        Assert.False(string.IsNullOrWhiteSpace(TransparencyPolicy.Reason(c)));
    }

    [Fact]
    public void Compatibility_wins_whatever_else_is_true()
    {
        var c = new TransparencyConditions { Compatibility = true, RenderTier = 2, DwmComposition = true };
        Assert.Equal(TransparencyPath.Layered, TransparencyPolicy.Decide(c));
        Assert.Contains("Compatibility", TransparencyPolicy.Reason(c));
    }

    /// <summary>
    /// 3.17 review: three branches each added the switch; there must be exactly one setting and one Settings toggle, and
    /// every new path (windows, glow, idle, Center) must read that one switch.
    /// </summary>
    [Fact]
    public void Compatibility_rendering_is_one_switch_for_every_new_path()
    {
        var root = RepoRoot();
        string Src(string rel) => File.ReadAllText(Path.Combine(root, "src", rel));
        int Count(string text, string what) => (text.Length - text.Replace(what, "").Length) / what.Length;
        Assert.Equal(1, Count(Src("Arctolite.Core/Settings/AppSettings.cs"), "public bool CompatibilityRendering"));
        Assert.Equal(1, Count(Src("ArctoliteLaunch/UI/SettingsPanel.cs"), "Toggle(\"Compatibility rendering\""));
        Assert.Contains("CompositedWindow.Compatibility = Settings.Advanced.CompatibilityRendering", Src("ArctoliteLaunch/Services/DataService.cs"));
        Assert.Contains("Presence.Compatibility = s.Advanced.CompatibilityRendering", Src("ArctoliteLaunch/UI/Theme.cs"));
        Assert.Contains("s.Advanced?.CompatibilityRendering", Src("ArctoliteLaunch/UI/AccentGlow.cs"));
        Assert.Contains("CompatibilityRendering => CompositedWindow.Compatibility", Src("ArctoliteLaunch/UI/GlassCenterWindow.Live.cs"));
    }

    static string RepoRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "AGENTS.md")) && Directory.Exists(Path.Combine(d.FullName, "src"))) return d.FullName;
        throw new InvalidOperationException("repo root not found");
    }

    [Fact]
    public void Compatibility_rendering_defaults_off_and_round_trips()
    {
        Assert.False(new AdvancedSettings().CompatibilityRendering);
        Assert.False(System.Text.Json.JsonSerializer.Deserialize<AdvancedSettings>("{}")!.CompatibilityRendering);
        var json = System.Text.Json.JsonSerializer.Serialize(new AdvancedSettings { CompatibilityRendering = true });
        Assert.True(System.Text.Json.JsonSerializer.Deserialize<AdvancedSettings>(json)!.CompatibilityRendering);
    }

    [Fact]
    public void Island_without_card_is_just_the_pill_and_its_glow_room()
    {
        double h = TransparencyPolicy.IslandHeight(false, 200, IslandLogic.GlowRoom, IslandLogic.PillOpenHeight, 10, 30, IslandLogic.WindowHeight);
        Assert.Equal(IslandLogic.GlowRoom * 2 + IslandLogic.PillOpenHeight, h);
        Assert.True(h < IslandLogic.WindowHeight);
    }

    [Fact]
    public void Island_with_card_grows_to_fit_card_and_shadow_but_never_past_the_old_window()
    {
        double small = TransparencyPolicy.IslandHeight(true, 120, IslandLogic.GlowRoom, IslandLogic.PillOpenHeight, 10, 30, IslandLogic.WindowHeight);
        Assert.Equal(IslandLogic.GlowRoom + IslandLogic.PillOpenHeight + 10 + 120 + 30, small);
        double full = TransparencyPolicy.IslandHeight(true, IslandLogic.CardMaxHeight, IslandLogic.GlowRoom, IslandLogic.PillOpenHeight, 10, 30, IslandLogic.WindowHeight);
        Assert.Equal(IslandLogic.WindowHeight, full);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(double.PositiveInfinity)]
    public void Island_ignores_a_card_without_a_real_height(double card)
    {
        double h = TransparencyPolicy.IslandHeight(true, card, IslandLogic.GlowRoom, IslandLogic.PillOpenHeight, 10, 30, IslandLogic.WindowHeight);
        Assert.Equal(IslandLogic.GlowRoom * 2 + IslandLogic.PillOpenHeight, h);
    }
}
