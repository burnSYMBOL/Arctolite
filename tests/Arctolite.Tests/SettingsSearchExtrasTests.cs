using Arctolite.Core.Search;

namespace Arctolite.Tests;

/// <summary>3.15.1: the accent pickers' own controls (built outside the Row helpers) are in Settings search.</summary>
public class SettingsSearchExtrasTests
{
    /// <summary>Appearance as Settings registers it: the rows, then each picker's controls inside it.</summary>
    static IReadOnlyList<SettingsEntry> Appearance()
    {
        var b = new SettingsSearch.Builder();
        b.BeginCategory("Appearance");
        b.Add("Glass", null, SettingsEntryKind.Section);
        b.Add(SettingsExtras.AccentColorRow, "Buttons, switches, highlights and selections in every app.", SettingsEntryKind.Row);
        SettingsExtras.AddTo(b, SettingsExtras.AccentColorRow, SettingsExtras.AccentColor);
        b.Add(SettingsExtras.AccentAnimationRow, "Solid keeps one colour. Or let the accent move across every app.", SettingsEntryKind.Row);
        SettingsExtras.AddTo(b, SettingsExtras.AccentAnimationRow, SettingsExtras.AccentAnimation);
        b.Add(SettingsExtras.AccentGlowRow, "The AI island's glow, slowly turning, outside accent buttons — and, if you like, round the time, widgets, the dock and the active window in the window bar.", SettingsEntryKind.Row);
        SettingsExtras.AddTo(b, SettingsExtras.AccentGlowRow, SettingsExtras.AccentGlow);
        b.Add("Selected app highlight", "How an app you've selected stands out on Home, in folders, the dock and the App Library. Glow: the AI island's glow round it.", SettingsEntryKind.Row, keywords: new[] { "Glow", "Outline" });
        b.Add("Top bar", null, SettingsEntryKind.Section);
        b.Add("Dock", null, SettingsEntryKind.Section);
        b.Add("Show the dock", "Your favourite apps at the bottom of Home.", SettingsEntryKind.Row);
        return b.Entries;
    }

    [Fact]
    public void Dock_glow_finds_glow_on_the_dock_first()
    {
        var hits = SettingsSearch.Search(Appearance(), "dock glow");
        Assert.Equal("Glow on the dock", hits[0].Entry.Title);
        Assert.Equal(SettingsExtras.AccentGlowRow, hits[0].Entry.Parent);
        Assert.Equal("Glow on the dock", SettingsSearch.Search(Appearance(), "glow dock")[0].Entry.Title);
    }

    [Theory]
    [InlineData("halo dock", "Glow on the dock")]
    [InlineData("shine widgets", "Glow on widgets")]
    [InlineData("window bar glow", "Glow on the window bar")]
    [InlineData("taskbar glow", "Glow on the window bar")]
    [InlineData("glow time", "Glow on the time")]
    [InlineData("include accent", "Include accent colour")]
    [InlineData("glow speed", "Glow speed")]
    [InlineData("glow strength", "Glow strength")]
    [InlineData("glow colours", "Glow colours")]
    [InlineData("selected app highlight", "Selected app highlight")]
    [InlineData("colour picker", "Any colour…")]
    [InlineData("rainbow", "Accent animation style")]
    [InlineData("accent animation speed", "Accent animation speed")]
    public void Glow_and_accent_controls_are_found(string query, string title) =>
        Assert.Equal(title, SettingsSearch.Search(Appearance(), query)[0].Entry.Title);

    [Fact]
    public void Every_appearance_glow_control_has_an_index_entry()
    {
        var index = Appearance();
        string[] required =
        {
            "Glow on the dock", "Glow on the time", "Glow on widgets", "Glow on the window bar", "Include accent colour",
            "Glow colours", "Glow strength", "Glow speed", "Glow around accent buttons, switches and sliders",
        };
        foreach (var t in required)
            Assert.Contains(index, e => e.Title == t && e.Parent == SettingsExtras.AccentGlowRow && e.Description is { Length: > 0 });
        // Every switch the Accent glow row shows is in the index (the row takes its labels from SettingsExtras).
        foreach (var x in SettingsExtras.GlowSwitches)
            Assert.Contains(index, e => e.Title == x.Title && e.Kind == SettingsEntryKind.SheetItem);
    }

    [Fact]
    public void The_glow_row_builds_its_switches_from_the_index_labels()
    {
        // No glow switch label typed straight into AccentUi (it would bypass the index).
        var src = File.ReadAllText(Path.Combine(RepoRoot(), "src", "ArctoliteLaunch", "UI", "AccentUi.cs"));
        Assert.DoesNotContain("Option(\"", src);
        Assert.DoesNotContain("\"Glow on ", src);
        foreach (var x in SettingsExtras.GlowSwitches)
            Assert.Contains(x == SettingsExtras.IncludeAccent ? "SettingsExtras.IncludeAccent" : "SettingsExtras." + Member(x), src);
    }

    static string Member(SettingsExtra x) =>
        x == SettingsExtras.GlowOnTime ? "GlowOnTime" : x == SettingsExtras.GlowOnWidgets ? "GlowOnWidgets"
        : x == SettingsExtras.GlowOnWindowBar ? "GlowOnWindowBar" : x == SettingsExtras.GlowOnDock ? "GlowOnDock"
        : x == SettingsExtras.GlowPauseOnSaver ? "GlowPauseOnSaver"
        : x == SettingsExtras.CalmBusyScreens ? "CalmBusyScreens" : x == SettingsExtras.StillMotion ? "StillMotion" : "?";

    static string RepoRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "AGENTS.md")) && Directory.Exists(Path.Combine(d.FullName, "src"))) return d.FullName;
        throw new InvalidOperationException("repo root not found");
    }

    [Theory]
    [InlineData("halo")]
    [InlineData("shine")]
    [InlineData("accent glow")]
    public void Glow_synonyms(string word) => Assert.Contains("glow", SettingsSearch.Expand(SettingsSearch.Normalize(word)));
}
