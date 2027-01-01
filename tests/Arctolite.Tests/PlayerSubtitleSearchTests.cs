using Arctolite.Core.Apps.Player;

namespace Arctolite.Tests;

public class PlayerSubtitleSearchTests
{
    [Fact]
    public void Query_ForEpisodesAndMovies()
    {
        Assert.Equal("The Office US S02E05 subtitles English", SubtitleSearch.WebQuery(Path.Combine("tv", "The.Office.US.S02E05.720p.mkv"), "en"));
        Assert.Equal("Blade Runner 1982 subtitles Spanish srt", SubtitleSearch.WebQuery(Path.Combine("m", "Blade.Runner.1982.1080p.BluRay.x264.mkv"), "es,en"));
        Assert.Equal("Holiday video subtitles English srt", SubtitleSearch.WebQuery(Path.Combine("m", "Holiday_video.mp4")));
    }

    [Fact]
    public void Url_IsEscaped()
    {
        Assert.Equal("https://duckduckgo.com/?q=a%20%26%20b", SubtitleSearch.SearchUrl("a & b"));
        Assert.Equal("xx-nope", SubtitleSearch.LanguageName("xx-nope"));
    }
}
