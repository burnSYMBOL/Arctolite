using System.Net;
using Arctolite.Core.Apps.Player;

namespace Arctolite.Tests;

public class PlayerLibraryTests
{
    static readonly string R = Path.DirectorySeparatorChar + "lib";
    static string P(params string[] parts) => Path.Combine(new[] { R }.Concat(parts).ToArray());

    [Theory]
    [InlineData("Blade.Runner.1982.1080p.BluRay.x264.mkv", "Blade Runner", 1982)]
    [InlineData("2001 A Space Odyssey (1968).mkv", "2001 A Space Odyssey", 1968)]
    [InlineData("Amelie.avi", "Amelie", null)]
    public void MovieTitle_FromFileNames(string file, string title, int? year)
    {
        var (t, y) = PlayerLibrary.MovieTitle(P("Movies", file));
        Assert.Equal(title, t);
        Assert.Equal(year, y);
    }

    [Fact]
    public void MovieTitle_GenericNameUsesFolder()
    {
        Assert.Equal(("Heat", 1995), PlayerLibrary.MovieTitle(P("Movies", "Heat (1995)", "movie.mkv")));
        Assert.Equal(("Heat", (int?)1995), PlayerLibrary.MovieTitle(P("Movies", "Heat (1995)", "VTS_01_1.vob")));
    }

    [Fact]
    public void Build_SplitsMoviesAndShows()
    {
        var files = new[]
        {
            P("Movies", "Heat (1995)", "Heat.1995.mkv"),
            P("Movies", "Amelie.avi"),
            P("TV", "Fargo", "Season 1", "Fargo.S01E02.mkv"),
            P("TV", "Fargo", "Season 1", "Fargo.S01E01.mkv"),
            P("TV", "Fargo", "Season 2", "Fargo.S02E01.mkv"),
        };
        var posters = new HashSet<string> { P("Movies", "Heat (1995)", "poster.jpg"), P("TV", "Fargo", "folder.jpg"), P("Movies", "folder.jpg") };
        var idx = PlayerLibrary.Build(files, posters.Contains);
        Assert.Equal(new[] { "Amelie", "Heat" }, idx.Movies.Select(m => m.Title));
        Assert.Null(idx.Movies[0].Poster); // Movies/folder.jpg isn't Amélie's own folder
        Assert.Equal(P("Movies", "Heat (1995)", "poster.jpg"), idx.Movies[1].Poster);
        var fargo = Assert.Single(idx.Shows);
        Assert.Equal("Fargo", fargo.Name);
        Assert.Equal(P("TV", "Fargo"), fargo.Folder);
        Assert.Equal(P("TV", "Fargo", "folder.jpg"), fargo.Poster);
        Assert.Equal(new[] { "S01E01", "S01E02", "S02E01" }, fargo.Episodes.Select(e => e.Info.Code));
        Assert.Equal(fargo.Episodes[1], PlayerLibrary.NextToWatch(fargo, p => p.EndsWith("S01E01.mkv")));
        Assert.Equal(fargo.Episodes[0], PlayerLibrary.NextToWatch(fargo, _ => true));
    }

    [Fact]
    public void ListVideos_SkipsExtrasSamplesAndHidden()
    {
        var tree = new Dictionary<string, (string[] files, string[] dirs)>
        {
            [R] = (new[] { P("a.mkv"), P("a-sample.mkv"), P("notes.txt") }, new[] { P("Extras"), P(".hidden"), P("Films") }),
            [P("Films")] = (new[] { P("Films", "b.mp4") }, Array.Empty<string>()),
            [P("Extras")] = (new[] { P("Extras", "c.mp4") }, Array.Empty<string>()),
            [P(".hidden")] = (new[] { P(".hidden", "d.mp4") }, Array.Empty<string>()),
        };
        var found = PlayerLibrary.ListVideos(new[] { R }, d => tree[d].files, d => tree[d].dirs, f => !f.EndsWith(".txt"));
        Assert.Equal(new[] { P("a.mkv"), P("Films", "b.mp4") }, found.OrderBy(x => x));
    }

    const string BladeRunnerJson = """
    {"query":{"pages":[
      {"pageid":1,"title":"Blade Runner 2049","index":2,"description":"2017 film by Denis Villeneuve"},
      {"pageid":2,"title":"Blade Runner (franchise)","index":3,"description":"American science fiction media franchise"},
      {"pageid":3,"title":"Blade Runner","index":1,"description":"1982 film by Ridley Scott","pageprops":{"wikibase_item":"Q184843"},
       "thumbnail":{"source":"https://upload.wikimedia.org/x.jpg","width":400,"height":600}}
    ]}}
    """;

    [Fact]
    public void Wiki_PicksTheRightFilm()
    {
        var m = WikiMetadata.Pick(BladeRunnerJson, "Blade Runner", 1982, show: false)!;
        Assert.Equal("Blade Runner", m.Title);
        Assert.Equal(1982, m.Year);
        Assert.Equal("Q184843", m.WikidataId);
        Assert.Equal("https://upload.wikimedia.org/x.jpg", m.ThumbUrl);
        Assert.Null(WikiMetadata.Pick(BladeRunnerJson, "Blade Runner", 1990, show: false)); // wrong year: no guess
        Assert.Null(WikiMetadata.Pick(BladeRunnerJson, "Blade Runner", null, show: true)); // not a series
        Assert.Contains("gsrsearch=Blade%20Runner%201982%20film", WikiMetadata.SearchUrl("Blade Runner", 1982, false));
        Assert.Contains("pilicense=free", WikiMetadata.SearchUrl("x", null, true));
    }

    sealed class Fake : HttpMessageHandler
    {
        public readonly List<HttpRequestMessage> Requests = new();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request);
            var body = request.RequestUri!.Host == "en.wikipedia.org" ? new StringContent(BladeRunnerJson) : (HttpContent)new ByteArrayContent(new byte[] { 0xFF, 0xD8, 0xFF });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = body });
        }
    }

    [Fact]
    public async Task Wiki_CachesAndSendsUserAgent()
    {
        var dir = Path.Combine(Path.GetTempPath(), "arcplayer-wiki-" + Guid.NewGuid().ToString("N"));
        try
        {
            var fake = new Fake();
            var wiki = new WikiMetadata(dir, new HttpClient(fake));
            var m = await wiki.LookUpAsync("Blade Runner", 1982, false);
            Assert.NotNull(m);
            Assert.True(File.Exists(m!.PosterFile));
            Assert.Equal(2, fake.Requests.Count); // the search and the picture
            Assert.All(fake.Requests, r => Assert.Contains("ArctolitePlayer", r.Headers.UserAgent.ToString() + string.Join("", r.Headers.GetValues("User-Agent"))));
            Assert.Null(await wiki.LookUpAsync("Nothing Like It", null, false)); // the same answer has no match: cached as not found
            int after = fake.Requests.Count;
            Assert.NotNull(await wiki.LookUpAsync("Blade Runner", 1982, false));
            Assert.Null(await wiki.LookUpAsync("Nothing Like It", null, false));
            Assert.Equal(after, fake.Requests.Count); // both from the cache
            var reopened = new WikiMetadata(dir, new HttpClient(fake));
            Assert.Equal("Blade Runner", reopened.Cached("Blade Runner", 1982, false)!.Title); // kept on disk
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}
