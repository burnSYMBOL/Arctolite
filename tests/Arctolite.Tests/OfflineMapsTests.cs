using System.Net;
using System.Text.Json.Nodes;
using Arctolite.Core.Apps.Maps.Offline;

namespace Arctolite.Tests;

public class TileMathTests
{
    [Fact]
    public void Known_tiles()
    {
        Assert.Equal((0, 0), TileMath.Tile(10, 10, 0));
        // The Eiffel Tower at zoom 14 (checked against openstreetmap.org's tile numbering).
        Assert.Equal((8296, 5636), TileMath.Tile(48.8584, 2.2945, 14));
        Assert.Equal((1, 1), TileMath.Tile(-1, 1, 1));
    }

    [Fact]
    public void Mercator_round_trips()
    {
        foreach (var lat in new[] { -80.0, -33.9, 0, 48.85, 70 })
            Assert.Equal(lat, TileMath.Lat(TileMath.MercY(lat)), 6);
        Assert.Equal(2.29, TileMath.Lon(TileMath.MercX(2.29)), 9);
    }

    [Fact]
    public void Range_and_count()
    {
        var b = new GeoBounds(2.25, 48.83, 2.35, 48.88);
        var r = TileMath.Range(b, 14);
        Assert.True(r.MinX <= r.MaxX && r.MinY <= r.MaxY);
        Assert.Equal(TileMath.Ranges(b, 0, 14).Sum(x => x.Count), TileMath.Count(b, 0, 14));
        Assert.Equal(TileMath.Count(b, 0, 14), TileMath.Tiles(b, 0, 14).LongCount());
        // Lowest zooms first.
        Assert.Equal(0, TileMath.Tiles(b, 0, 14).First().Z);
    }

    [Fact]
    public void Viewport_matches_zoom()
    {
        // At zoom 0 a 256-pixel map shows the whole world.
        var w = TileMath.Viewport(0, 0, 0, 256, 256);
        Assert.Equal(-180, w.West, 6);
        Assert.Equal(180, w.East, 6);
        Assert.Equal(TileMath.MaxLat, w.North, 4);
        var city = TileMath.Viewport(48.8584, 2.2945, 14, 1000, 800);
        Assert.True(city.Contains(48.8584, 2.2945));
        var (wk, hk) = TileMath.SizeKm(city);
        Assert.InRange(wk, 5, 7); // ~6.3 km across at this latitude
        Assert.InRange(hk, 4, 6);
    }

    [Fact]
    public void Scale_keeps_centre()
    {
        var b = new GeoBounds(2, 48, 3, 49);
        var big = TileMath.Scale(b, 2);
        Assert.True(big.West < b.West && big.East > b.East && big.North > b.North && big.South < b.South);
        Assert.Equal(b.CenterLon, big.CenterLon, 6);
    }

    [Fact]
    public void Distance_paris_london()
    {
        var d = TileMath.DistanceM(48.8566, 2.3522, 51.5074, -0.1278);
        Assert.InRange(d, 340_000, 345_000);
    }
}

public class OfflinePlanTests
{
    [Fact]
    public void A_city_fits_a_country_does_not()
    {
        var paris = TileMath.Viewport(48.8584, 2.2945, 13, 1200, 800);
        Assert.True(OfflinePlan.Estimate(paris).Fits);
        var france = new GeoBounds(-5, 42, 8, 51);
        var est = OfflinePlan.Estimate(france);
        Assert.False(est.Fits);
        var fitted = OfflinePlan.FitToLimit(france);
        Assert.True(OfflinePlan.Estimate(fitted).Fits);
        Assert.True(OfflinePlan.Estimate(fitted).Tiles > OpenFreeMap.MaxTiles * 0.8);
        Assert.Equal(france.CenterLon, fitted.CenterLon, 3);
        Assert.Equal(paris, OfflinePlan.FitToLimit(paris));
    }

    [Fact]
    public void Estimate_never_above_the_cap()
    {
        var est = OfflinePlan.Estimate(TileMath.Viewport(48.85, 2.29, 12, 1600, 1200));
        Assert.True(est.ApproxBytes <= OpenFreeMap.MaxBytes);
        Assert.Contains("km", est.Describe());
    }

    [Fact]
    public void Catalog_normalizes_and_covers()
    {
        var c = new OfflineCatalog();
        c.Areas.Add(new OfflineArea { Id = "a", West = 2, South = 48, East = 3, North = 49, Tiles = 10, MaxZoom = 14 });
        c.Areas.Add(new OfflineArea { Id = "a", West = 2.2, South = 48.8, East = 2.4, North = 48.9, Tiles = 10, MaxZoom = 12 });
        c.Areas.Add(new OfflineArea { Id = "bad", West = 3, South = 48, East = 2, North = 49 });
        c.Normalize();
        Assert.Equal(2, c.Areas.Count);
        Assert.NotEqual(c.Areas[0].Id, c.Areas[1].Id);
        Assert.All(c.Areas, a => Assert.False(string.IsNullOrEmpty(a.Name)));
        Assert.Equal(12, c.Covering(48.85, 2.3).First().MaxZoom); // smallest first
        Assert.Equal(12, c.OfflineMaxZoom);
        c.LatestVersion = "v2";
        c.Areas[0].Version = "v1";
        Assert.True(c.UpdateAvailable(c.Areas[0]));
    }
}

public class OfflineStyleTests
{
    const string Style = """
        {"version":8,"sources":{"ne2_shaded":{"type":"raster","tiles":["https://x/{z}/{x}/{y}.png"]},"openmaptiles":{"type":"vector","url":"https://tiles.openfreemap.org/planet"}},
         "glyphs":"https://tiles.openfreemap.org/fonts/{fontstack}/{range}.pbf","sprite":"https://tiles.openfreemap.org/sprites/ofm_f384/ofm",
         "layers":[{"id":"bg","type":"background"},{"id":"relief","type":"raster","source":"ne2_shaded"},{"id":"water","type":"fill","source":"openmaptiles","source-layer":"water"}]}
        """;

    [Fact]
    public void Rewrite_points_everything_at_the_local_scheme()
    {
        var o = JsonNode.Parse(OfflineStyle.Rewrite(Style, offlineOnly: false))!;
        Assert.Equal("arcto://tiles/{z}/{x}/{y}.pbf", o["sources"]!["openmaptiles"]!["tiles"]![0]!.GetValue<string>());
        Assert.Equal(14, o["sources"]!["openmaptiles"]!["maxzoom"]!.GetValue<int>());
        Assert.Equal("arcto://fonts/{fontstack}/{range}.pbf", o["glyphs"]!.GetValue<string>());
        Assert.Equal("arcto://sprites/ofm", o["sprite"]!.GetValue<string>());
        Assert.NotNull(o["sources"]!["ne2_shaded"]);
        Assert.Equal(3, o["layers"]!.AsArray().Count);
    }

    [Fact]
    public void Offline_only_drops_online_layers_and_caps_zoom()
    {
        var o = JsonNode.Parse(OfflineStyle.Rewrite(Style, offlineOnly: true, maxZoom: 12))!;
        Assert.Null(o["sources"]!["ne2_shaded"]);
        Assert.Equal(2, o["layers"]!.AsArray().Count);
        Assert.Equal(12, o["sources"]!["openmaptiles"]!["maxzoom"]!.GetValue<int>());
    }

    [Theory]
    [InlineData("https://arctolite-maps.example/tiles/14/8296/5636.pbf", LocalKind.Tile)]
    [InlineData("https://arctolite-maps.example/tiles/15/1/1.pbf", LocalKind.Unknown)]
    [InlineData("https://arctolite-maps.example/tiles/2/4/1.pbf", LocalKind.Unknown)]
    [InlineData("https://arctolite-maps.example/fonts/Noto%20Sans%20Regular/0-255.pbf", LocalKind.Font)]
    [InlineData("https://arctolite-maps.example/fonts/..%2F..%2Fx/0-255.pbf", LocalKind.Unknown)]
    [InlineData("https://arctolite-maps.example/fonts/Noto%20Sans%20Regular/1-256.pbf", LocalKind.Unknown)]
    [InlineData("https://arctolite-maps.example/sprites/ofm@2x.png", LocalKind.Sprite)]
    [InlineData("https://arctolite-maps.example/map.html?theme=dark", LocalKind.Page)]
    [InlineData("https://arctolite-maps.example/maplibre-gl.js", LocalKind.Page)]
    [InlineData("https://arctolite-maps.example/style/dark.json?1", LocalKind.Style)]
    [InlineData("https://arctolite-maps.example/offline.json", LocalKind.Unknown)]
    [InlineData("https://example.com/map.html", LocalKind.Outside)]
    [InlineData("http://arctolite-maps.example/map.html", LocalKind.Outside)]
    public void Classify(string uri, LocalKind kind) => Assert.Equal(kind, OfflineStyle.Classify(uri).Kind);

    [Fact]
    public void Classify_reads_tile_and_font()
    {
        var t = OfflineStyle.Classify("https://arctolite-maps.example/tiles/14/8296/5636.pbf");
        Assert.Equal((14, 8296, 5636), (t.Z, t.X, t.Y));
        var f = OfflineStyle.Classify("https://arctolite-maps.example/fonts/Noto%20Sans%20Regular,Noto%20Sans%20Bold/256-511.pbf");
        Assert.Equal("Noto Sans Regular,Noto Sans Bold", f.Name);
        Assert.Equal(256, f.Z);
        Assert.Equal(Path.Combine("Noto Sans Regular", "256-511.pbf"), OfflineStyle.FontFile(f.Name!, f.Z));
    }

    [Fact]
    public void TileJson()
    {
        var (t, v) = OfflineStyle.ParseTileJson("""{"tilejson":"3.0.0","tiles":["https://tiles.openfreemap.org/planet/20261122_124456_pt/{z}/{x}/{y}.pbf"]}""");
        Assert.Equal("20261122_124456_pt", v);
        Assert.Equal("https://tiles.openfreemap.org/planet/20261122_124456_pt/3/4/5.pbf", OfflineStyle.TileUrl(t, 3, 4, 5));
        Assert.Throws<InvalidDataException>(() => OfflineStyle.ParseTileJson("""{"tiles":["http://evil/{z}"]}"""));
    }
}

public class OfflineStoreTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "arcto-offline-" + Guid.NewGuid().ToString("N"));

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    sealed class FakeServer : HttpMessageHandler
    {
        public int Running, MaxRunning, Tiles;
        public int TileBytes = 100;
        public readonly List<string> Agents = new();
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = request.RequestUri!.ToString();
            lock (Agents) Agents.Add(request.Headers.UserAgent.ToString());
            if (url == OpenFreeMap.TileJson)
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"tiles":["https://tiles.openfreemap.org/planet/v9/{z}/{x}/{y}.pbf"]}""") };
            if (url.Contains("/planet/v9/"))
            {
                int now = Interlocked.Increment(ref Running);
                lock (Agents) MaxRunning = Math.Max(MaxRunning, now);
                await Task.Delay(2, ct);
                Interlocked.Decrement(ref Running);
                Interlocked.Increment(ref Tiles);
                if (url.Contains("/planet/v9/0/")) return new HttpResponseMessage(HttpStatusCode.NoContent);
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[TileBytes]) };
            }
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[] { 1, 2, 3 }) };
        }
    }

    static HttpClient Client(FakeServer s)
    {
        var h = new HttpClient(s);
        h.DefaultRequestHeaders.UserAgent.ParseAdd("ArctoliteMaps/3.5");
        return h;
    }

    [Fact]
    public async Task Downloads_an_area_within_the_rules()
    {
        var server = new FakeServer();
        var store = new OfflineStore(_dir);
        var b = TileMath.Viewport(48.8584, 2.2945, 14, 900, 700);
        var area = await store.DownloadAsync(Client(server), b, "Paris", null, null, CancellationToken.None);
        Assert.True(area.Complete);
        Assert.False(area.Trimmed);
        Assert.Equal(14, area.MaxZoom);
        Assert.Equal(TileMath.Count(b, 0, 14), area.Tiles);
        Assert.Equal("v9", area.Version);
        Assert.InRange(server.MaxRunning, 1, OpenFreeMap.MaxParallel);
        Assert.All(server.Agents, a => Assert.StartsWith("ArctoliteMaps/", a));

        var (x, y) = TileMath.Tile(48.8584, 2.2945, 14);
        Assert.Equal(100, store.ReadTile(14, x, y)!.Length);
        Assert.Empty(store.ReadTile(0, 0, 0)!); // the server had nothing: kept as empty
        Assert.Null(store.ReadTile(14, 0, 0));
        Assert.NotNull(store.ReadAsset(OfflineStore.StyleAsset("light")));
        Assert.NotNull(store.ReadAsset(OfflineStore.FontAsset("Noto Sans Regular", 0)));

        // A new store reads the list back; deleting removes the file.
        store.CloseReaders();
        var again = new OfflineStore(_dir);
        Assert.Single(again.Snapshot().Areas);
        again.Delete(area.Id);
        Assert.Empty(again.Snapshot().Areas);
        Assert.False(File.Exists(Path.Combine(again.AreasDir, area.FileName)));
    }

    [Fact]
    public async Task Refuses_more_than_one_download_allows()
    {
        var store = new OfflineStore(_dir);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            store.DownloadAsync(Client(new FakeServer()), new GeoBounds(-5, 42, 8, 51), "France", null, null, CancellationToken.None));
    }

    [Fact]
    public async Task Stops_at_fifty_megabytes_keeping_whole_zooms()
    {
        var server = new FakeServer { TileBytes = 6_000_000 };
        var store = new OfflineStore(_dir);
        var b = new GeoBounds(2.29, 48.85, 2.2901, 48.8501); // one tile per zoom
        var area = await store.DownloadAsync(Client(server), b, "Tiny", null, null, CancellationToken.None);
        Assert.True(area.Trimmed);
        Assert.True(area.MaxZoom < 14);
        Assert.True(server.Tiles * 6_000_000L < OpenFreeMap.MaxBytes + 6_000_000L * OpenFreeMap.MaxParallel);
    }

    [Fact]
    public async Task Cancelled_update_keeps_the_old_area()
    {
        var store = new OfflineStore(_dir);
        var b = new GeoBounds(2.29, 48.85, 2.2901, 48.8501);
        var area = await store.DownloadAsync(Client(new FakeServer()), b, "Tiny", null, null, CancellationToken.None);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.DownloadAsync(Client(new FakeServer()), b, "Tiny", area.Id, null, cts.Token));
        Assert.Single(store.Snapshot().Areas);
        Assert.True(File.Exists(Path.Combine(store.AreasDir, area.FileName)));
    }

    [Fact]
    public void MbTiles_round_trip_uses_tms_rows()
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, "t.mbtiles");
        using (var w = MbTiles.Open(path, write: true))
        {
            w.SetMeta("name", "x");
            w.Put(3, 1, 2, new byte[] { 9 });
            w.Commit();
        }
        using var r = MbTiles.Open(path, write: false);
        Assert.Equal(new byte[] { 9 }, r.Get(3, 1, 2));
        Assert.Null(r.Get(3, 1, 5));
        Assert.Equal("x", r.GetMeta("name"));
        Assert.Equal(1, r.Count());
    }
}
