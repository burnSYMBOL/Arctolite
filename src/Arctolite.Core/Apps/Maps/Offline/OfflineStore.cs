using System.IO.Compression;
using System.Net;
using System.Text.Json;

namespace Arctolite.Core.Apps.Maps.Offline;

public readonly record struct OfflineProgress(long Done, long Total, long Bytes);

/// <summary>
/// Maps' offline folder: the areas (one MBTiles file each), the list of them (offline.json), the map styles, fonts
/// and icons. Downloads follow OpenFreeMap's offline rules (see <see cref="OpenFreeMap"/>); tiles are read for the map
/// page from any thread. No WPF.
/// </summary>
public sealed class OfflineStore
{
    readonly object _lock = new();
    readonly Dictionary<string, MbTiles> _readers = new();
    OfflineCatalog _catalog;

    public string Root { get; }
    public string AreasDir => Path.Combine(Root, "Areas");
    public string AssetsDir => Path.Combine(Root, "Assets");
    string CatalogPath => Path.Combine(Root, "offline.json");

    /// <summary>The live tile address template (from OpenFreeMap's TileJSON, remembered for a day).</summary>
    public string? TileTemplate { get; private set; }
    DateTime _templateFetched;

    public event Action? Changed;

    public OfflineStore(string root)
    {
        Root = root;
        _catalog = Load();
    }

    OfflineCatalog Load()
    {
        try
        {
            if (File.Exists(CatalogPath))
            {
                var c = JsonSerializer.Deserialize<OfflineCatalog>(File.ReadAllText(CatalogPath)) ?? new();
                c.Normalize();
                // Areas whose file is gone (deleted by hand) are forgotten.
                c.Areas.RemoveAll(a => !File.Exists(Path.Combine(AreasDir, a.FileName)) && a.Complete);
                return c;
            }
        }
        catch (Exception) { }
        return new OfflineCatalog();
    }

    /// <summary>A copy of the list (safe to read on any thread).</summary>
    public OfflineCatalog Snapshot()
    {
        lock (_lock) return JsonSerializer.Deserialize<OfflineCatalog>(JsonSerializer.Serialize(_catalog))!;
    }

    void Save()
    {
        Directory.CreateDirectory(Root);
        string json;
        lock (_lock) json = JsonSerializer.Serialize(_catalog, new JsonSerializerOptions { WriteIndented = true });
        var tmp = CatalogPath + ".tmp";
        File.WriteAllText(tmp, json);
        File.Move(tmp, CatalogPath, true);
        Changed?.Invoke();
    }

    public bool HasAreas { get { lock (_lock) return _catalog.HasAny; } }

    public void Rename(string id, string name)
    {
        lock (_lock) { if (_catalog.Get(id) is { } a && !string.IsNullOrWhiteSpace(name)) a.Name = name.Trim(); }
        Save();
    }

    public void Delete(string id)
    {
        lock (_lock)
        {
            if (_readers.Remove(id, out var r)) r.Dispose();
            _catalog.Areas.RemoveAll(a => a.Id == id);
        }
        TryDelete(Path.Combine(AreasDir, id + ".mbtiles"));
        TryDelete(Path.Combine(AreasDir, id + ".part"));
        Save();
    }

    static void TryDelete(string path) { try { if (File.Exists(path)) File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

    /// <summary>Lets go of open area files (before the window closes).</summary>
    public void CloseReaders()
    {
        lock (_lock)
        {
            foreach (var r in _readers.Values) r.Dispose();
            _readers.Clear();
        }
    }

    // ───────── reading ─────────

    /// <summary>A tile from the downloaded areas (an empty array for "nothing there"), or null when none has it.</summary>
    public byte[]? ReadTile(int z, int x, int y)
    {
        int n = 1 << z;
        var tile = new GeoBounds(TileMath.Lon((double)x / n), TileMath.Lat((double)(y + 1) / n), TileMath.Lon((double)(x + 1) / n), TileMath.Lat((double)y / n));
        lock (_lock)
        {
            foreach (var a in _catalog.Areas)
            {
                if (a.Tiles == 0 || z > a.MaxZoom || !a.Bounds.Intersects(tile)) continue;
                try
                {
                    if (!_readers.TryGetValue(a.Id, out var r))
                    {
                        var path = Path.Combine(AreasDir, a.FileName);
                        if (!File.Exists(path)) continue;
                        _readers[a.Id] = r = MbTiles.Open(path, write: false);
                    }
                    if (r.Get(z, x, y) is { } data) return data;
                }
                catch (Exception) { }
            }
        }
        return null;
    }

    /// <summary>A cached font range, sprite or style file, or null.</summary>
    public byte[]? ReadAsset(string relative)
    {
        var path = Path.GetFullPath(Path.Combine(AssetsDir, relative));
        if (!path.StartsWith(Path.GetFullPath(AssetsDir) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return null;
        try { return File.Exists(path) ? File.ReadAllBytes(path) : null; } catch (IOException) { return null; }
    }

    public void WriteAsset(string relative, byte[] data)
    {
        var path = Path.GetFullPath(Path.Combine(AssetsDir, relative));
        if (!path.StartsWith(Path.GetFullPath(AssetsDir) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
        File.WriteAllBytes(tmp, data);
        File.Move(tmp, path, true);
    }

    public static string StyleAsset(string name) => Path.Combine("styles", name + ".json");
    public static string SpriteAsset(string file) => Path.Combine("sprites", file);
    public static string FontAsset(string stack, int start) => Path.Combine("fonts", OfflineStyle.FontFile(stack, start));

    // ───────── online ─────────

    /// <summary>OpenFreeMap's current tile address (fetched at most once a day).</summary>
    public async Task<string> TileTemplateAsync(HttpClient http, CancellationToken ct)
    {
        if (TileTemplate is { } t && DateTime.UtcNow - _templateFetched < TimeSpan.FromDays(1)) return t;
        var json = await http.GetStringAsync(OpenFreeMap.TileJson, ct);
        var (template, version) = OfflineStyle.ParseTileJson(json);
        TileTemplate = template;
        _templateFetched = DateTime.UtcNow;
        bool changed;
        lock (_lock)
        {
            changed = _catalog.LatestVersion != version;
            _catalog.LatestVersion = version;
            _catalog.LatestChecked = DateTime.UtcNow;
        }
        if (changed) Save();
        return template;
    }

    /// <summary>Fetches one file, counting the bytes that came over the wire; gzip is unpacked here.</summary>
    static async Task<(byte[]? Data, long Wire)> Fetch(HttpClient http, string url, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.AcceptEncoding.ParseAdd("gzip");
        using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        if (resp.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.NoContent) return (Array.Empty<byte>(), 0);
        resp.EnsureSuccessStatusCode();
        var raw = await resp.Content.ReadAsByteArrayAsync(ct);
        if (resp.Content.Headers.ContentEncoding.Contains("gzip") || raw.Length > 2 && raw[0] == 0x1F && raw[1] == 0x8B)
        {
            using var gz = new GZipStream(new MemoryStream(raw), CompressionMode.Decompress);
            using var ms = new MemoryStream();
            await gz.CopyToAsync(ms, ct);
            return (ms.ToArray(), raw.Length);
        }
        return (raw, raw.Length);
    }

    /// <summary>One tile from OpenFreeMap for the live map (not kept), or null when it can't be had.</summary>
    public async Task<byte[]?> FetchLiveTileAsync(HttpClient http, int z, int x, int y, CancellationToken ct)
    {
        var template = await TileTemplateAsync(http, ct);
        return (await Fetch(http, OfflineStyle.TileUrl(template, z, x, y), ct)).Data;
    }

    /// <summary>A font range or sprite file: the cached copy, or fetched (and cached) when online.</summary>
    public async Task<byte[]?> AssetAsync(HttpClient http, string relative, string url, bool online, CancellationToken ct)
    {
        if (ReadAsset(relative) is { } cached) return cached;
        if (!online) return null;
        var (data, _) = await Fetch(http, url, ct);
        if (data is { Length: > 0 }) WriteAsset(relative, data);
        return data;
    }

    public static string FontUrl(string stack, int start) =>
        $"https://tiles.openfreemap.org/fonts/{Uri.EscapeDataString(stack.Split(',')[0].Trim())}/{start}-{start + 255}.pbf";

    public const string SpriteBase = "https://tiles.openfreemap.org/sprites/ofm_f384/";

    /// <summary>
    /// The styles, icons and the usual font ranges, so the map draws without the internet. Already-present files are
    /// kept unless <paramref name="refresh"/>. A handful of small files, one at a time.
    /// </summary>
    public async Task EnsureAssetsAsync(HttpClient http, bool refresh, CancellationToken ct)
    {
        var jobs = new List<(string rel, string url)>
        {
            (StyleAsset("light"), OpenFreeMap.LightStyle),
            (StyleAsset("dark"), OpenFreeMap.DarkStyle),
        };
        foreach (var f in new[] { "ofm.json", "ofm.png", "ofm@2x.json", "ofm@2x.png" }) jobs.Add((SpriteAsset(f), SpriteBase + f));
        foreach (var font in OpenFreeMap.Fonts)
            foreach (var start in OpenFreeMap.GlyphRangeStarts)
                jobs.Add((FontAsset(font, start), FontUrl(font, start)));
        foreach (var (rel, url) in jobs)
        {
            if (!refresh && ReadAsset(rel) is not null) continue;
            var (data, _) = await Fetch(http, url, ct);
            if (data is { Length: > 0 }) WriteAsset(rel, data);
        }
    }

    // ───────── downloading an area ─────────

    /// <summary>
    /// Downloads (or updates, with <paramref name="updateId"/>) an area: every tile from zoom 0 to 14, lowest zooms
    /// first, with at most four requests at a time. A box over 3,000 tiles is refused; the download stops at 50 MB
    /// (the closer zooms are then drawn from the ones below). Cancelling leaves an area being updated as it was.
    /// </summary>
    public async Task<OfflineArea> DownloadAsync(HttpClient http, GeoBounds bounds, string name, string? updateId, IProgress<OfflineProgress>? progress, CancellationToken ct)
    {
        if (!bounds.IsValid) throw new ArgumentException("That area can't be downloaded.");
        var est = OfflinePlan.Estimate(bounds);
        if (!est.Fits) throw new InvalidOperationException($"That area needs {est.Tiles:N0} tiles; one download can have {OpenFreeMap.MaxTiles:N0}. Zoom in or pick a smaller area.");
        await EnsureAssetsAsync(http, refresh: updateId is not null, ct);
        var template = await TileTemplateAsync(http, ct);
        string version;
        lock (_lock) version = _catalog.LatestVersion;

        var area = new OfflineArea
        {
            Name = string.IsNullOrWhiteSpace(name) ? OfflinePlan.DefaultName(bounds) : name.Trim(),
            West = bounds.West, South = bounds.South, East = bounds.East, North = bounds.North,
            Version = version,
        };
        if (updateId is not null) area.Id = updateId;
        Directory.CreateDirectory(AreasDir);
        var part = Path.Combine(AreasDir, area.Id + ".part");
        TryDelete(part);

        var tiles = TileMath.Tiles(bounds, 0, OpenFreeMap.MaxZoom).ToList();
        long done = 0, wire = 0, stored = 0;
        int maxZoomDone = -1;
        var writeLock = new object();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        bool trimmed = false;
        try
        {
            using (var db = MbTiles.Open(part, write: true))
            {
                db.SetMeta("name", area.Name);
                db.SetMeta("format", "pbf");
                db.SetMeta("type", "baselayer");
                db.SetMeta("version", "1.3");
                db.SetMeta("minzoom", "0");
                db.SetMeta("maxzoom", OpenFreeMap.MaxZoom.ToString(System.Globalization.CultureInfo.InvariantCulture));
                db.SetMeta("bounds", string.Join(",", new[] { bounds.West, bounds.South, bounds.East, bounds.North }.Select(MapsUrls.Coord)));
                db.SetMeta("attribution", OpenFreeMap.Attribution);
                db.SetMeta("openfreemap_version", version);

                // Zoom by zoom, so a stop at the size cap keeps whole zoom levels.
                foreach (var level in tiles.GroupBy(t => t.Z))
                {
                    await Parallel.ForEachAsync(level, new ParallelOptions { MaxDegreeOfParallelism = OpenFreeMap.MaxParallel, CancellationToken = stop.Token }, async (t, c) =>
                    {
                        var (data, bytes) = await Fetch(http, OfflineStyle.TileUrl(template, t.Z, t.X, t.Y), c);
                        lock (writeLock)
                        {
                            db.Put(t.Z, t.X, t.Y, data ?? Array.Empty<byte>());
                            wire += bytes;
                            stored += data?.Length ?? 0;
                            done++;
                            if (done % 100 == 0) db.Commit();
                            if (wire >= OpenFreeMap.MaxBytes) { trimmed = true; stop.Cancel(); }
                        }
                        progress?.Report(new OfflineProgress(Interlocked.Read(ref done), tiles.Count, Interlocked.Read(ref wire)));
                    }).ConfigureAwait(false);
                    db.Commit();
                    maxZoomDone = level.Key;
                }
            }
        }
        catch (OperationCanceledException) when (trimmed && !ct.IsCancellationRequested)
        {
            // The size cap: keep the complete zooms below.
        }
        catch
        {
            TryDelete(part);
            throw;
        }
        if (maxZoomDone < 0) { TryDelete(part); throw new InvalidOperationException("Nothing could be downloaded."); }

        area.MaxZoom = maxZoomDone;
        area.Trimmed = trimmed;
        area.Complete = true;
        area.Downloaded = DateTime.UtcNow;
        var final = Path.Combine(AreasDir, area.FileName);
        lock (_lock)
        {
            if (_readers.Remove(area.Id, out var old)) old.Dispose();
            File.Move(part, final, true);
            area.Bytes = new FileInfo(final).Length;
            using (var check = MbTiles.Open(final, write: false)) area.Tiles = check.Count();
            _catalog.Areas.RemoveAll(a => a.Id == area.Id);
            _catalog.Areas.Insert(0, area);
        }
        Save();
        return area;
    }
}
