using Arctolite.Core.Apps.Player;
using Arctolite.Core.Settings;

namespace Arctolite.Tests;

public class PlayerSeriesTests
{
    static string P(params string[] parts) => Path.Combine(new[] { Path.DirectorySeparatorChar + "tv" }.Concat(parts).ToArray());

    [Theory]
    [InlineData("The.Office.US.S02E05.Halloween.720p.WEB-DL.mkv", "The Office US", 2, 5, "Halloween")]
    [InlineData("show name s1e2.mp4", "show name", 1, 2, null)]
    [InlineData("Breaking Bad - 3x07 - One Minute.avi", "Breaking Bad", 3, 7, "One Minute")]
    [InlineData("[Group] Anime Title - Episode 12 [1080p].mkv", "Anime Title", 1, 12, null)]
    [InlineData("Lost.S01E01E02.Pilot.mkv", "Lost", 1, 1, "Pilot")]
    public void Parse_FileNames(string file, string show, int season, int episode, string? title)
    {
        var ep = EpisodeParser.Parse(P("x", file));
        Assert.NotNull(ep);
        Assert.Equal(show, ep!.Show);
        Assert.Equal(season, ep.Season);
        Assert.Equal(episode, ep.Episode);
        Assert.Equal(title, ep.Title);
    }

    [Fact]
    public void Parse_DoubleEpisodeAndCode()
    {
        var ep = EpisodeParser.Parse(P("Lost.S01E01-E02.mkv"))!;
        Assert.Equal(2, ep.End);
        Assert.Equal("S01E01-E02", ep.Code);
    }

    [Fact]
    public void Parse_FolderLayouts()
    {
        var a = EpisodeParser.Parse(P("Fargo", "Season 2", "03 - The Myth of Sisyphus.mkv"))!;
        Assert.Equal(("Fargo", 2, 3), (a.Show, a.Season, a.Episode));
        Assert.Equal("The Myth of Sisyphus", a.Title);
        var b = EpisodeParser.Parse(P("Fargo", "S03", "E04.mkv"))!;
        Assert.Equal(("Fargo", 3, 4), (b.Show, b.Season, b.Episode));
        var c = EpisodeParser.Parse(P("Cartoons", "Episode 7.mp4"))!;
        Assert.Equal(("Cartoons", 1, 7), (c.Show, c.Season, c.Episode));
    }

    [Theory]
    [InlineData("Movie.Name.2019.1080p.BluRay.x264.mkv")]
    [InlineData("Holiday 1920x1080.mp4")]
    [InlineData("Apollo 13.mkv")]
    [InlineData("Some Film.HEVC.mkv")]
    public void Parse_IgnoresMovies(string file) => Assert.Null(EpisodeParser.Parse(P("Movies", file)));

    [Fact]
    public void ShowKey_IgnoresPunctuationYearAndThe()
    {
        Assert.Equal(EpisodeParser.ShowKey("The.Office.US"), EpisodeParser.ShowKey("the office us"));
        Assert.Equal(EpisodeParser.ShowKey("Doctor Who (2005)"), EpisodeParser.ShowKey("Doctor.Who"));
        Assert.Equal(2, EpisodeParser.SeasonOf("Staffel 2"));
        Assert.Equal(10, EpisodeParser.SeasonOf("S10"));
        Assert.Null(EpisodeParser.SeasonOf("Extras"));
    }

    [Fact]
    public void NextEpisode_SameFolderAndNextSeason()
    {
        var s1 = new[] { P("Show", "Season 1", "Show S01E01.mkv"), P("Show", "Season 1", "Show S01E02.mkv"), P("Show", "Season 1", "Show S01E10.mkv") };
        var s2 = new[] { P("Show", "Season 2", "Show S02E02.mkv"), P("Show", "Season 2", "Show S02E01.mkv") };
        var other = new[] { P("Show", "Season 1", "Other Show S01E03.mkv") };
        var all = s1.Concat(s2).Concat(other).ToList();
        Assert.Equal(s1[1], EpisodeParser.NextEpisode(s1[0], all));
        Assert.Equal(s1[2], EpisodeParser.NextEpisode(s1[1], all)); // 2 → 10, not "Other Show"
        Assert.Equal(s2[1], EpisodeParser.NextEpisode(s1[2], all)); // the next season's first
        Assert.Null(EpisodeParser.NextEpisode(s2[0], all));
        Assert.Null(EpisodeParser.NextEpisode(P("Movies", "Film.mkv"), all));
    }

    [Fact]
    public void NextEpisode_SkipsBothHalvesOfADoubleEpisode()
    {
        var files = new[] { P("L", "Lost.S01E01-E02.mkv"), P("L", "Lost.S01E02.mkv"), P("L", "Lost.S01E03.mkv") };
        Assert.Equal(files[2], EpisodeParser.NextEpisode(files[0], files));
    }

    [Fact]
    public void CandidateFolders_IncludeOtherSeasons()
    {
        var path = P("Show", "Season 1", "e1.mkv");
        var dirs = EpisodeParser.CandidateFolders(path, _ => new[] { P("Show", "Season 1"), P("Show", "Season 2"), P("Show", "Extras") });
        Assert.Equal(new[] { P("Show", "Season 1"), P("Show", "Season 2") }, dirs);
        Assert.Single(EpisodeParser.CandidateFolders(P("Flat", "e1.mkv"), _ => throw new Exception("not listed")));
    }

    [Fact]
    public void ContinueWatching_InProgressThenNextEpisodes()
    {
        var s = new PlayerSettings();
        var now = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var film = P("Movies", "Film.mkv");
        var gone = P("Movies", "Gone.mkv");
        s.Positions[film.ToLowerInvariant() + "|1|2"] = new PlayPosition { Ms = 60_000, LengthMs = 600_000, Used = now.AddHours(-2), Path = film };
        s.Positions[gone.ToLowerInvariant()] = new PlayPosition { Ms = 60_000, Used = now.AddHours(-1) };
        var e1 = P("Show", "Show S01E01.mkv");
        var e2 = P("Show", "Show S01E02.mkv");
        WatchHistory.SetWatched(s, e1, true, now);
        var items = WatchHistory.ContinueWatching(s, p => p != gone.ToLowerInvariant(), p => p == WatchHistory.WatchedKey(e1) ? e2 : null);
        Assert.Equal(2, items.Count);
        Assert.Equal(e2, items[0].Path);
        Assert.True(items[0].IsNextEpisode);
        Assert.Equal(film, items[1].Path);
        Assert.Equal(0.1, items[1].Fraction, 3);

        // Watching it removes the resume spot; the progress is then full.
        WatchHistory.SetWatched(s, film, true, now);
        Assert.Equal(1, WatchHistory.Progress(s, film));
        Assert.Null(WatchHistory.PositionFor(s, film));
        WatchHistory.SetWatched(s, film, false, now);
        Assert.Equal(0, WatchHistory.Progress(s, film));
    }

    [Fact]
    public void PlayPosition_RoundTripsPathAndLength()
    {
        var o = new System.Text.Json.JsonSerializerOptions();
        o.Converters.Add(new PlayPositionConverter());
        var json = System.Text.Json.JsonSerializer.Serialize(new PlayPosition { Ms = 5, Path = "C:\\a.mkv", LengthMs = 99, Used = DateTime.UnixEpoch }, o);
        var back = System.Text.Json.JsonSerializer.Deserialize<PlayPosition>(json, o)!;
        Assert.Equal(("C:\\a.mkv", 99L, 5L), (back.Path, back.LengthMs, back.Ms));
        Assert.Equal(7, System.Text.Json.JsonSerializer.Deserialize<PlayPosition>("7", o)!.Ms);
    }
}
