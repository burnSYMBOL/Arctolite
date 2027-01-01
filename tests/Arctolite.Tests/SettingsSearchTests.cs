using Arctolite.Core.Search;

namespace Arctolite.Tests;

/// <summary>Search in Arctolite's Settings: matching, synonyms, ranking, highlights, grouping and the index builder.</summary>
public class SettingsSearchTests
{
    static IReadOnlyList<SettingsEntry> Index()
    {
        var b = new SettingsSearch.Builder();
        b.BeginCategory("General");
        b.Add("AI", null, SettingsEntryKind.Section);
        b.Add("Use AI features", "Arctolite AI, Ask AI in every app, the AI island and the morning briefing.", SettingsEntryKind.Row);
        b.Add("Arctolite AI settings", "Model, voice and answers.", SettingsEntryKind.Row);
        b.Add("Models", null, SettingsEntryKind.SheetItem, parent: "Arctolite AI settings", target: "ai:models");
        b.Add("Behavior", null, SettingsEntryKind.Section);
        b.Add("Confirm restart, shut down and sign out", null, SettingsEntryKind.Row);
        b.Add("Keep space maintained", "Something that says maintain, with the letters inside a word.", SettingsEntryKind.Row);
        b.BeginCategory("Appearance");
        b.Add("Glass", null, SettingsEntryKind.Section);
        b.Add("Accent color", "Buttons, switches and highlights in every app.", SettingsEntryKind.Row);
        b.Add("Symbol size", "How big each symbol is.", SettingsEntryKind.Row);
        b.Add("Symbol size", "The second one, for other icon shapes.", SettingsEntryKind.Row);
        b.BeginCategory("Touch & touchpad");
        b.Add("Arctolite Center", null, SettingsEntryKind.Section);
        b.Add("Arctolite Center", "Pull down from the top edge for brightness, Wi-Fi, Bluetooth and quick actions.", SettingsEntryKind.Row);
        b.BeginCategory("Notifications");
        b.Add("Do not disturb", "No banners or sounds.", SettingsEntryKind.Row);
        b.Add("Show banners", null, SettingsEntryKind.Row);
        b.BeginCategory("Accessibility");
        b.Add("Text size", null, SettingsEntryKind.Row);
        b.Add("Every control works with Narrator.", null, SettingsEntryKind.Note);
        return b.Entries;
    }

    static readonly string[] Order = { "General", "Appearance", "Touch & touchpad", "Notifications", "Accessibility" };

    [Theory]
    [InlineData("Wi-Fi", "wifi")]
    [InlineData("Café", "cafe")]
    [InlineData("  Do   not, disturb! ", "do not disturb")]
    [InlineData("It's", "its")]
    [InlineData("a - b", "a b")]
    public void Normalize_lowercases_joins_hyphens_and_strips_accents(string input, string expected) =>
        Assert.Equal(expected, SettingsSearch.Normalize(input));

    [Fact]
    public void Empty_query_finds_nothing()
    {
        Assert.Empty(SettingsSearch.Search(Index(), ""));
        Assert.Empty(SettingsSearch.Search(Index(), "  ,, "));
    }

    [Fact]
    public void Ai_finds_ai_rows_but_not_words_that_merely_contain_it()
    {
        var hits = SettingsSearch.Search(Index(), "ai");
        var titles = hits.Select(h => h.Entry.Title).ToList();
        Assert.Contains("Use AI features", titles);
        Assert.Contains("Arctolite AI settings", titles);
        Assert.Contains("Models", titles); // via the synonym "model" and its parent
        Assert.DoesNotContain("Keep space maintained", titles);
        // The best results are about AI.
        Assert.Contains("AI", hits[0].Entry.Title, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Wifi_finds_arctolite_center()
    {
        var hits = SettingsSearch.Search(Index(), "wifi");
        Assert.Contains(hits, h => h.Entry.Title == "Arctolite Center" && h.Entry.Kind == SettingsEntryKind.Row);
    }

    [Fact]
    public void Dark_finds_the_appearance_page()
    {
        var hits = SettingsSearch.Search(Index(), "dark");
        Assert.Contains(hits, h => h.Entry.Kind == SettingsEntryKind.Category && h.Entry.Category == "Appearance");
    }

    [Fact]
    public void Every_word_must_match()
    {
        Assert.Contains(SettingsSearch.Search(Index(), "accent colour"), h => h.Entry.Title == "Accent color"); // colour → color synonym
        Assert.DoesNotContain(SettingsSearch.Search(Index(), "accent banana"), h => h.Entry.Title == "Accent color");
    }

    [Fact]
    public void Title_matches_rank_above_description_matches()
    {
        var hits = SettingsSearch.Search(Index(), "banners");
        Assert.Equal("Show banners", hits[0].Entry.Title);
        Assert.Contains(hits, h => h.Entry.Title == "Do not disturb");
    }

    [Fact]
    public void Prefix_typing_matches_title_words()
    {
        Assert.Contains(SettingsSearch.Search(Index(), "disturb"), h => h.Entry.Title == "Do not disturb");
        Assert.Contains(SettingsSearch.Search(Index(), "distu"), h => h.Entry.Title == "Do not disturb");
        Assert.Contains(SettingsSearch.Search(Index(), "do"), h => h.Entry.Title == "Do not disturb");
    }

    [Fact]
    public void Whole_phrase_synonym_matches_when_words_dont()
    {
        // "dnd" is a synonym for do not disturb.
        Assert.Contains(SettingsSearch.Search(Index(), "dnd"), h => h.Entry.Title == "Do not disturb");
        // "dark mode": no row says "mode", but the phrase means the looks.
        Assert.Contains(SettingsSearch.Search(Index(), "dark mode"), h => h.Entry.Category == "Appearance");
    }

    [Fact]
    public void Highlights_point_at_the_original_text()
    {
        var hit = SettingsSearch.Search(Index(), "wifi").First(h => h.Entry.Kind == SettingsEntryKind.Row);
        var desc = hit.Entry.Description!;
        Assert.Contains(hit.DescriptionSpans, s => desc.Substring(s.Start, s.Length) == "Wi-Fi");

        var ai = SettingsSearch.Search(Index(), "ai").First(h => h.Entry.Title == "Use AI features");
        Assert.Equal("AI", ai.Entry.Title.Substring(ai.TitleSpans[0].Start, ai.TitleSpans[0].Length));
    }

    [Fact]
    public void Spans_merge_overlaps_and_skip_short_inner_matches()
    {
        var spans = SettingsSearch.Spans("Do not disturb", new[] { "do not", "not disturb" });
        Assert.Single(spans);
        Assert.Equal(new TextSpan(0, 14), spans[0]);
        Assert.Empty(SettingsSearch.Spans("maintain", new[] { "ai" }));
    }

    [Fact]
    public void Builder_numbers_repeated_titles_and_tracks_sections()
    {
        var sizes = Index().Where(e => e.Title == "Symbol size").ToList();
        Assert.Equal(new[] { 0, 1 }, sizes.Select(e => e.Occurrence));
        Assert.All(sizes, e => Assert.Equal("Glass", e.Section));
        Assert.Equal("Behavior", Index().First(e => e.Title == "Confirm restart, shut down and sign out").Section);
        Assert.Equal(5, Index().Count(e => e.Kind == SettingsEntryKind.Category));
    }

    [Fact]
    public void Group_orders_pages_and_hits()
    {
        var hits = SettingsSearch.Search(Index(), "size");
        var groups = SettingsSearch.Group(hits, Order, bestFirst: false);
        Assert.Equal(new[] { "Appearance", "Accessibility" }, groups.Select(g => g.Category));
        Assert.Equal(2, groups[0].Hits.Count);
        var best = SettingsSearch.Group(SettingsSearch.Search(Index(), "ai"), Order);
        Assert.Equal("General", best[0].Category);
    }

    [Fact]
    public void Max_limits_results()
    {
        Assert.True(SettingsSearch.Search(Index(), "a", max: 2).Count <= 2);
    }

    [Fact]
    public void Synonym_keys_are_normalised()
    {
        foreach (var k in SettingsSearch.Synonyms.Keys) Assert.Equal(SettingsSearch.Normalize(k), k);
        Assert.True(SettingsSearch.Synonyms.ContainsKey("wifi"));
        Assert.Contains("arctolite ai", SettingsSearch.Expand("ai"));
    }
}
