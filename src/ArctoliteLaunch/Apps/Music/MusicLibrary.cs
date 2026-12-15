using System.Security.Cryptography;
using System.Text;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Music;

/// <summary>One song in the library (saved in library.json, so a rescan only reads files that changed).</summary>
public sealed class Track
{
    public string Path { get; set; } = "";
    public long Size { get; set; }
    public long Modified { get; set; }
    public string Title { get; set; } = "";
    public string Artist { get; set; } = "";
    public string Album { get; set; } = "";
    public string AlbumArtist { get; set; } = "";
    public int Number { get; set; }
    public int Disc { get; set; }
    public int Year { get; set; }
    public string Genre { get; set; } = "";
    public long DurationMs { get; set; }
    /// <summary>The album's cover in the art cache (null: no artwork).</summary>
    public string? Art { get; set; }
    public DateTime Added { get; set; }

    public TimeSpan Duration => TimeSpan.FromMilliseconds(DurationMs);
    public string ShownArtist => Artist.Length > 0 ? Artist : AlbumArtist.Length > 0 ? AlbumArtist : "Unknown Artist";
    public string ShownAlbum => Album.Length > 0 ? Album : "Unknown Album";
    /// <summary>Songs with the same key are one album (a compilation keeps its tracks together by album artist).</summary>
    public string AlbumKey => (AlbumArtist.Length > 0 ? AlbumArtist : Album.Length > 0 ? "" : Artist).ToUpperInvariant() + "\u0001" + ShownAlbum.ToUpperInvariant() +
                              (Album.Length == 0 ? "\u0001" + (System.IO.Path.GetDirectoryName(Path) ?? "").ToUpperInvariant() : "");
}

/// <summary>An album: its songs in disc and track order.</summary>
public sealed class Album
{
    public required string Key { get; init; }
    public required string Title { get; init; }
    public required string Artist { get; init; }
    public int Year { get; init; }
    public string Genre { get; init; } = "";
    public required List<Track> Tracks { get; init; }
    public string? Art => Tracks.Select(t => t.Art).FirstOrDefault(a => a is not null);
    public TimeSpan Duration => TimeSpan.FromMilliseconds(Tracks.Sum(t => t.DurationMs));
    public DateTime Added => Tracks.Max(t => t.Added);
}

/// <summary>A playlist: songs by file path, in your order.</summary>
public sealed class Playlist
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Playlist";
    public List<string> Paths { get; set; } = new();
    public DateTime Created { get; set; } = DateTime.Now;
}

/// <summary>Arctolite Music's settings (settings.json in its data folder).</summary>
public sealed class MusicSettings : IAppLookSettings
{
    public AppLook Look { get; set; } = AppLook.Auto;
    /// <summary>Folders scanned besides the Music folder.</summary>
    public List<string> Folders { get; set; } = new();
    public bool IncludeMusicFolder { get; set; } = true;
    public double Volume { get; set; } = 0.8;
    public bool Shuffle { get; set; }
    public RepeatMode Repeat { get; set; }
    /// <summary>0 Albums, 1 Artists, 2 Songs, 3 Genres, 4 Playlists.</summary>
    public int Section { get; set; }
    /// <summary>Album grid order: 0 title, 1 artist, 2 recently added, 3 year.</summary>
    public int AlbumSort { get; set; }
    /// <summary>The queue when the app closed (resumed paused, at the same place).</summary>
    public List<string> Queue { get; set; } = new();
    public int QueueIndex { get; set; }
    public double Position { get; set; }
    /// <summary>Show the "Lyrics" view by default in Now Playing when a song has them.</summary>
    public bool AutoLyrics { get; set; }
    public List<Playlist> Playlists { get; set; } = new();
}

/// <summary>
/// The music library: finds songs in the Music folder and any folders you add, reads their tags with TagLib#, keeps
/// an index in the data folder (a rescan only opens new or changed files) and caches album covers as small files.
/// </summary>
public sealed class MusicLibrary
{
    public static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".m4a", ".aac", ".mp4", ".flac", ".ogg", ".oga", ".opus", ".wav", ".wma", ".alac", ".aif", ".aiff", ".ape", ".wv",
    };

    sealed class Index
    {
        public int Version { get; set; } = 1;
        public List<Track> Tracks { get; set; } = new();
    }

    readonly ArctoliteAppInfo _app;
    public IReadOnlyList<Track> Tracks { get; private set; } = Array.Empty<Track>();
    public IReadOnlyList<Album> Albums { get; private set; } = Array.Empty<Album>();
    Dictionary<string, Track> _byPath = new(StringComparer.OrdinalIgnoreCase);
    public string ArtDir { get; }

    public MusicLibrary(ArctoliteAppInfo app)
    {
        _app = app;
        ArtDir = System.IO.Path.Combine(AppHost.DataDir(app), "Art");
    }

    /// <summary>Loads the saved index (fast: no files are opened).</summary>
    public void LoadCached()
    {
        var idx = AppHost.Load<Index>(_app, "library.json");
        Set(idx.Tracks);
    }

    public Track? Find(string path) => _byPath.TryGetValue(path, out var t) ? t : null;

    void Set(List<Track> tracks)
    {
        Tracks = tracks;
        _byPath = tracks.GroupBy(t => t.Path, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        Albums = tracks.GroupBy(t => t.AlbumKey).Select(g =>
        {
            var list = g.OrderBy(t => t.Disc).ThenBy(t => t.Number == 0 ? int.MaxValue : t.Number).ThenBy(t => t.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
            var first = list[0];
            var artists = list.Select(t => t.ShownArtist).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var artist = first.AlbumArtist.Length > 0 ? first.AlbumArtist : artists.Count == 1 ? artists[0] : "Various Artists";
            return new Album
            {
                Key = g.Key, Title = first.ShownAlbum, Artist = artist, Year = list.Max(t => t.Year),
                Genre = list.Select(t => t.Genre).FirstOrDefault(x => x.Length > 0) ?? "", Tracks = list,
            };
        }).ToList();
    }

    /// <summary>Every folder that's scanned.</summary>
    public static List<string> Roots(MusicSettings s)
    {
        var roots = new List<string>();
        if (s.IncludeMusicFolder)
        {
            var music = Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);
            if (!string.IsNullOrEmpty(music)) roots.Add(music);
        }
        foreach (var f in s.Folders)
            if (!roots.Any(r => IsUnder(f, r))) roots.Add(f);
        return roots;
    }

    static bool IsUnder(string path, string root)
    {
        var p = System.IO.Path.TrimEndingDirectorySeparator(path);
        var r = System.IO.Path.TrimEndingDirectorySeparator(root);
        return p.Equals(r, StringComparison.OrdinalIgnoreCase) || p.StartsWith(r + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Rescans on a background thread: new and changed files are read, missing ones dropped. Songs opened from
    /// elsewhere (a file argument) are kept while the file exists. Progress reports how many files were looked at.
    /// </summary>
    public async Task<(int added, int removed)> ScanAsync(MusicSettings s, IProgress<int>? progress, CancellationToken ct)
    {
        var roots = Roots(s);
        var old = _byPath;
        var result = await Task.Run(() =>
        {
            var found = new List<Track>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int count = 0, added = 0;
            var opts = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.System | FileAttributes.Hidden };
            var folderArt = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            foreach (var root in roots)
            {
                if (!Directory.Exists(root)) continue;
                IEnumerable<string> files;
                try { files = Directory.EnumerateFiles(root, "*", opts); } catch { continue; }
                foreach (var file in files)
                {
                    ct.ThrowIfCancellationRequested();
                    if (!Extensions.Contains(System.IO.Path.GetExtension(file)) || !seen.Add(file)) continue;
                    if (++count % 50 == 0) progress?.Report(count);
                    try
                    {
                        var fi = new FileInfo(file);
                        if (old.TryGetValue(file, out var known) && known.Size == fi.Length && known.Modified == fi.LastWriteTimeUtc.Ticks && (known.Art is null || File.Exists(known.Art)))
                        {
                            found.Add(known);
                            continue;
                        }
                        var t = ReadTrack(file, fi, folderArt);
                        t.Added = known?.Added ?? DateTime.Now;
                        if (known is null) added++;
                        found.Add(t);
                    }
                    catch (Exception ex) { Log.Warn("Music scan " + file + ": " + ex.Message); }
                }
            }
            // Songs opened directly (not under a library folder) stay while they exist.
            foreach (var t in old.Values)
                if (!seen.Contains(t.Path) && !roots.Any(r => IsUnder(t.Path, r)) && File.Exists(t.Path)) { found.Add(t); seen.Add(t.Path); }
            int removed = old.Keys.Count(k => !seen.Contains(k));
            return (found, added, removed);
        }, ct);
        // Songs opened meanwhile (from Explorer, a playlist) outside the library folders stay.
        var found = result.found;
        var have = new HashSet<string>(found.Select(t => t.Path), StringComparer.OrdinalIgnoreCase);
        foreach (var t in _byPath.Values)
            if (!have.Contains(t.Path) && !roots.Any(r => IsUnder(t.Path, r)) && File.Exists(t.Path)) { found.Add(t); have.Add(t.Path); }
        Set(found);
        Save();
        return (result.added, result.removed);
    }

    public void Save() => AppHost.Save(_app, new Index { Tracks = Tracks.ToList() }, "library.json");

    /// <summary>Adds (or refreshes) single files, e.g. a song opened from Explorer. Runs the tag reading off the UI thread.</summary>
    public async Task<List<Track>> AddFilesAsync(IEnumerable<string> paths)
    {
        var list = paths.ToList();
        var tracks = await Task.Run(() =>
        {
            var art = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            var r = new List<Track>();
            foreach (var p in list)
            {
                if (_byPath.TryGetValue(p, out var known)) { r.Add(known); continue; }
                try { var t = ReadTrack(p, new FileInfo(p), art); t.Added = DateTime.Now; r.Add(t); }
                catch (Exception ex) { Log.Warn("Music file " + p + ": " + ex.Message); }
            }
            return r;
        });
        var fresh = tracks.Where(t => !_byPath.ContainsKey(t.Path)).ToList();
        if (fresh.Count > 0) { Set(Tracks.Concat(fresh).ToList()); Save(); }
        return tracks;
    }

    /// <summary>Reads one file's tags (and saves its cover to the art cache). Falls back to the file name.</summary>
    Track ReadTrack(string path, FileInfo fi, Dictionary<string, string?> folderArt)
    {
        var t = new Track { Path = path, Size = fi.Length, Modified = fi.LastWriteTimeUtc.Ticks };
        byte[]? picture = null;
        try
        {
            using var f = TagLib.File.Create(path);
            var tag = f.Tag;
            t.Title = tag.Title?.Trim() ?? "";
            t.Artist = (tag.JoinedPerformers ?? "").Trim();
            t.AlbumArtist = (tag.JoinedAlbumArtists ?? "").Trim();
            t.Album = tag.Album?.Trim() ?? "";
            t.Number = (int)tag.Track;
            t.Disc = (int)tag.Disc;
            t.Year = (int)tag.Year;
            t.Genre = (tag.JoinedGenres ?? "").Trim();
            t.DurationMs = (long)f.Properties.Duration.TotalMilliseconds;
            var pics = tag.Pictures;
            if (pics is { Length: > 0 })
            {
                var front = pics.FirstOrDefault(p => p.Type == TagLib.PictureType.FrontCover) ?? pics[0];
                picture = front.Data?.Data;
            }
        }
        catch (Exception ex) { Log.Warn("Music tags " + path + ": " + ex.Message); }
        if (t.Title.Length == 0) t.Title = System.IO.Path.GetFileNameWithoutExtension(path);

        var key = Hash(t.AlbumKey);
        var cached = System.IO.Path.Combine(ArtDir, key + ".img");
        if (File.Exists(cached)) t.Art = cached;
        else if (picture is { Length: > 64 })
        {
            try { Directory.CreateDirectory(ArtDir); File.WriteAllBytes(cached, picture); t.Art = cached; }
            catch (Exception ex) { Log.Warn("Music art: " + ex.Message); }
        }
        else
        {
            var dir = System.IO.Path.GetDirectoryName(path) ?? "";
            if (!folderArt.TryGetValue(dir, out var img))
            {
                img = null;
                try
                {
                    foreach (var name in new[] { "cover", "folder", "front", "album", "albumart" })
                    {
                        img = Directory.EnumerateFiles(dir, name + ".*").FirstOrDefault(p => System.IO.Path.GetExtension(p).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png");
                        if (img is not null) break;
                    }
                    img ??= Directory.EnumerateFiles(dir, "AlbumArt*.jpg").FirstOrDefault();
                }
                catch { }
                folderArt[dir] = img;
            }
            t.Art = img;
        }
        return t;
    }

    static string Hash(string s) => Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(s)))[..20];

    /// <summary>Lyrics for a song: a ".lrc" file beside it (or in a "Lyrics" folder), else lyrics stored in the file.</summary>
    public static string? LoadLyrics(string path)
    {
        try
        {
            var dir = System.IO.Path.GetDirectoryName(path) ?? "";
            var name = System.IO.Path.GetFileNameWithoutExtension(path);
            foreach (var candidate in new[] { System.IO.Path.Combine(dir, name + ".lrc"), System.IO.Path.Combine(dir, "Lyrics", name + ".lrc"), System.IO.Path.Combine(dir, name + ".txt") })
                if (File.Exists(candidate)) return File.ReadAllText(candidate);
            using var f = TagLib.File.Create(path);
            var lyrics = f.Tag.Lyrics;
            return string.IsNullOrWhiteSpace(lyrics) ? null : lyrics;
        }
        catch (Exception ex) { Log.Warn("Lyrics " + path + ": " + ex.Message); return null; }
    }

    /// <summary>The cover of a song that isn't in the library (read straight from the file).</summary>
    public static byte[]? EmbeddedArt(string path)
    {
        try
        {
            using var f = TagLib.File.Create(path);
            var pics = f.Tag.Pictures;
            if (pics is not { Length: > 0 }) return null;
            return (pics.FirstOrDefault(p => p.Type == TagLib.PictureType.FrontCover) ?? pics[0]).Data?.Data;
        }
        catch { return null; }
    }
}
