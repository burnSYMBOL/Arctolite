using System.Collections.Concurrent;
using System.Globalization;
using System.IO.Enumeration;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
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
    public string Composer { get; set; } = "";
    public string Comment { get; set; } = "";
    public long DurationMs { get; set; }
    /// <summary>A part of a longer file: the sheet that says so (empty: it's inside the file). Null: an ordinary song.</summary>
    public string? Cue { get; set; }
    /// <summary>When the sheet beside the file was written, when it was last looked at (0: there was none).</summary>
    public long CueTime { get; set; }
    /// <summary>Where the part begins and ends, in 75ths of a second (To 0: at the end of the file).</summary>
    public int CueFrom { get; set; }
    public int CueTo { get; set; }
    /// <summary>The album's cover in the art cache (null: no artwork).</summary>
    public string? Art { get; set; }
    public DateTime Added { get; set; }
    /// <summary>The volume change its tags ask for (ReplayGain, in dB), for the song alone and for the whole album.</summary>
    public double? Gain { get; set; }
    public double? AlbumGain { get; set; }

    [JsonIgnore] public TimeSpan Duration => TimeSpan.FromMilliseconds(DurationMs);
    [JsonIgnore] public string ShownArtist => Artist.Length > 0 ? Artist : AlbumArtist.Length > 0 ? AlbumArtist : "Unknown Artist";
    [JsonIgnore] public string ShownAlbum => Album.Length > 0 ? Album : "Unknown Album";
    string? _key, _find;
    /// <summary>
    /// Songs with the same key are one album. A compilation keeps its tracks together by album artist, or, without one, by
    /// its folder ("Greatest Hits" by two bands is two albums; "CD 1" and "CD 2" beside each other are one).
    /// </summary>
    [JsonIgnore] public string AlbumKey => _key ??= AlbumArtist.Length > 0 ? AlbumArtist.ToUpperInvariant() + "\u0001" + ShownAlbum.ToUpperInvariant()
        : Album.Length > 0 ? "\u0001" + Album.ToUpperInvariant() + "\u0001" + Folder().ToUpperInvariant() : Artist.ToUpperInvariant() + "\u0001UNKNOWN ALBUM\u0001" + Folder().ToUpperInvariant();
    string Folder()
    {
        var d = System.IO.Path.GetDirectoryName(Path) ?? ""; var n = System.IO.Path.GetFileName(d).ToLowerInvariant();
        foreach (var p in new[] { "disc", "disk", "cd" }) if (n.StartsWith(p) && n[p.Length..].Trim(' ', '-', '_', '.') is { Length: > 0 and < 3 } r && r.All(char.IsAsciiDigit)) return System.IO.Path.GetDirectoryName(d) ?? d;
        return d;
    }
    /// <summary>What the search looks in: title, artist, album, genre and composer without accents and capitals.</summary>
    [JsonIgnore] public string Findable => _find ??= Words.Fold(Title + "\n" + ShownArtist + "\n" + AlbumArtist + "\n" + Album + "\n" + Genre + "\n" + Composer);
}

/// <summary>Comparing names the way people look for them: "björk" is "Bjork", and "Äther" sorts under A.</summary>
static class Words
{
    public static string Fold(string s)
    {
        if (System.Text.Ascii.IsValid(s)) return s.ToLowerInvariant();
        var b = new StringBuilder(s.Length); foreach (var c in s.Normalize(NormalizationForm.FormD)) if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) b.Append(c switch { 'ø' or 'Ø' => 'o', 'ß' => 's', 'ł' or 'Ł' => 'l', _ => char.ToLowerInvariant(c) }); return b.ToString();
    }
    /// <summary>"The Beatles" under B, accents ignored; empty names last.</summary>
    public static string Sort(string s) => QueueMath.SortKey(string.IsNullOrWhiteSpace(s) ? "" : Fold(s.TrimStart(' ', '"', '\'', '(', '[', '.', '…', '“', '‘', '¿', '¡')) is { Length: > 0 } f ? f : s);
    /// <summary>File names can spell "é" two ways; the library knows both as one.</summary>
    public static string Key(string path) => path.IsNormalized() ? path : path.Normalize();
    public static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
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

public sealed record Artist(string Name, List<Album> Albums);

/// <summary>A playlist: songs by file path, in your order.</summary>
public sealed class Playlist
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Playlist";
    public List<string> Paths { get; set; } = new();
    public DateTime Created { get; set; } = DateTime.Now;
    /// <summary>The folder it's in (empty: none).</summary>
    public string Folder { get; set; } = "";
    /// <summary>Rules: the playlist fills itself (its <see cref="Paths"/> stay empty). Null: an ordinary one.</summary>
    public SmartRules? Smart { get; set; }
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
    public bool Equalizer { get; set; }
    /// <summary>Seconds two songs overlap (0: none).</summary>
    public int Crossfade { get; set; }
    /// <summary>The chosen sound output's lasting name (empty: the Mac's) and what it's called.</summary>
    public string Output { get; set; } = "";
    public string OutputName { get; set; } = "";
    /// <summary>All songs equally loud.</summary>
    public bool Level { get; set; }
    /// <summary>Closing the window while something plays leaves it playing, with a symbol in the menu bar.</summary>
    public bool StayOn { get; set; } = true;
    /// <summary>The symbol in the menu bar is there all the time.</summary>
    public bool MenuBar { get; set; }
    /// <summary>The small window stays in front of other windows.</summary>
    public bool SmallOnTop { get; set; } = true;
    public string SongSort { get; set; } = "title";
    public bool SongSortDown { get; set; }
    public List<string> Columns { get; set; } = ["artist", "album", "genre", "plays", "stars", "time"];
    /// <summary>The ten bands, in decibels.</summary>
    public double[] Bands { get; set; } = new double[10];
    public List<Playlist> Playlists { get; set; } = new();
    /// <summary>Folders for playlists, also empty ones.</summary>
    public List<string> PlaylistFolders { get; set; } = new();
}

/// <summary>
/// The music library: finds songs in the Music folder and any folders you add, reads their tags with TagLib#, keeps
/// an index in the data folder (a rescan only opens new or changed files) and caches album covers as small files.
/// It only ever reads: no song, and nothing of the Music app's own library, is changed.
/// </summary>
public sealed class MusicLibrary
{
    public static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".m4a", ".aac", ".mp4", ".flac", ".ogg", ".oga", ".opus", ".wav", ".wma", ".alac", ".aif", ".aiff", ".aifc", ".ape", ".wv",
    };
    /// <summary>Folders that are really one document (the Music and Photos libraries, GarageBand and Logic songs, apps).</summary>
    static readonly HashSet<string> Closed = new(StringComparer.OrdinalIgnoreCase) { ".musiclibrary", ".tvlibrary", ".photoslibrary", ".imovielibrary", ".fcpbundle", ".band", ".logicx", ".als", ".app", ".aplibrary" };

    internal sealed class Index
    {
        /// <summary>2: with composers, comments and cue sheets.</summary>
        public int Version { get; set; } = 2;
        public List<Track> Tracks { get; set; } = new();
    }

    /// <summary>Everything worked out from one list of songs, off the UI thread.</summary>
    sealed class Shelf
    {
        public List<Track> Tracks = new(); public Dictionary<string, Track> ByPath = new(StringComparer.OrdinalIgnoreCase); public List<Album> Albums = new(); public Dictionary<string, Album> ByKey = new(); public List<Artist> Artists = new(); public List<Track> ByTitle = new(); public List<(string Name, int Count)> Genres = new();
        public Shelf() { }
        public Shelf(List<Track> tracks)
        {
            Arctolite.UI.Apps.Music.Cue.Parts = tracks.Where(t => t.Cue is not null).GroupBy(t => Words.Key(t.Path)).ToDictionary(g => g.Key, g => (g.First().CueFrom, g.First().CueTo), StringComparer.OrdinalIgnoreCase);
            Tracks = tracks; foreach (var t in tracks) ByPath.TryAdd(Words.Key(t.Path), t);
            foreach (var g in tracks.GroupBy(t => t.AlbumKey))
            {
                var list = g.OrderBy(t => t.Disc).ThenBy(t => t.Number == 0 ? int.MaxValue : t.Number).ThenBy(t => t.Title, StringComparer.CurrentCultureIgnoreCase).ToList(); var first = list[0]; var artists = list.Select(t => t.ShownArtist).Distinct(StringComparer.OrdinalIgnoreCase).Take(2).ToList();
                var a = new Album { Key = g.Key, Title = first.ShownAlbum, Artist = first.AlbumArtist.Length > 0 ? first.AlbumArtist : artists.Count == 1 ? artists[0] : "Various Artists", Year = list.Max(t => t.Year), Genre = list.Select(t => t.Genre).FirstOrDefault(x => x.Length > 0) ?? "", Tracks = list };
                Albums.Add(a); ByKey[a.Key] = a;
            }
            Artists = Albums.SelectMany(a => a.Tracks.Select(t => (Name: ArtistOf(t), Album: a))).GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase).Select(g => new Artist(g.First().Name, g.Select(x => x.Album).Distinct().ToList())).OrderBy(x => Words.Sort(x.Name), StringComparer.Ordinal).ToList();
            ByTitle = tracks.OrderBy(t => Words.Sort(t.Title), StringComparer.Ordinal).ToList();
            Genres = tracks.GroupBy(t => t.Genre.Length > 0 ? t.Genre : "Unknown Genre", StringComparer.OrdinalIgnoreCase).Select(g => (g.Key, g.Count())).OrderBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase).ToList();
            foreach (var t in tracks) _ = t.Findable;
        }
    }
    public static string ArtistOf(Track t) => t.AlbumArtist.Length > 0 ? t.AlbumArtist : t.ShownArtist;

    readonly ArctoliteAppInfo _app; Shelf _s = new();
    public IReadOnlyList<Track> Tracks => _s.Tracks;
    public IReadOnlyList<Album> Albums => _s.Albums;
    /// <summary>By name, "The" ignored.</summary>
    public IReadOnlyList<Artist> Artists => _s.Artists;
    public IReadOnlyList<Track> ByTitle => _s.ByTitle;
    public IReadOnlyList<(string Name, int Count)> Genres => _s.Genres;
    public string ArtDir { get; }
    /// <summary>Folders macOS didn't let the app look into the last time.</summary>
    public IReadOnlyList<string> Refused { get; private set; } = [];
    /// <summary>The Mac's Music folder (the checks use another).</summary>
    public static string MusicFolder { get; set; } = Storage.UserFolder("Music");

    public MusicLibrary(ArctoliteAppInfo app) { _app = app; ArtDir = Path.Combine(AppHost.DataDir(app), "Art"); }

    /// <summary>Loads the saved index (fast: no files are opened).</summary>
    public async Task LoadCached() => _s = await Task.Run(() => { var i = AppHost.Load<Index>(_app, "library.json"); if (i.Version < 2) foreach (var t in i.Tracks) t.Modified = 0; return new Shelf(i.Tracks); }); // (an index from before is read once more, for what it lacks)

    public Track? Find(string path) => _s.ByPath.TryGetValue(Words.Key(path), out var t) ? t : null;
    /// <summary>Songs that went to the Trash.</summary>
    public async Task DropAsync(IEnumerable<string> paths) { var gone = paths.Select(Words.Key).ToHashSet(StringComparer.OrdinalIgnoreCase); var all = _s.Tracks; _s = await Task.Run(() => new Shelf(all.Where(t => !gone.Contains(Words.Key(t.Path))).ToList())); await Save(); }
    public Album? FindAlbum(string key) => _s.ByKey.GetValueOrDefault(key);

    /// <summary>Every folder that's scanned.</summary>
    public static List<string> Roots(MusicSettings s)
    {
        var roots = new List<string>();
        if (s.IncludeMusicFolder) roots.Add(MusicFolder);
        foreach (var f in s.Folders) if (!roots.Any(r => IsUnder(f, r))) roots.Add(f);
        return roots;
    }

    static bool IsUnder(string path, string root)
    {
        var p = Path.TrimEndingDirectorySeparator(path); var r = Path.TrimEndingDirectorySeparator(root);
        return p.Equals(r, StringComparison.OrdinalIgnoreCase) || p.StartsWith(r + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    static IEnumerable<(string Path, long Size, long Modified)> Files(string root) => new FileSystemEnumerable<(string, long, long)>(root,
        (ref FileSystemEntry e) => (e.ToFullPath(), e.Length, e.LastWriteTimeUtc.UtcTicks), new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint })
    {
        ShouldIncludePredicate = (ref FileSystemEntry e) => !e.IsDirectory && Path.GetExtension(e.FileName).ToString() is var x && (Extensions.Contains(x) || x.Equals(".cue", StringComparison.OrdinalIgnoreCase)),
        ShouldRecursePredicate = (ref FileSystemEntry e) => !Closed.Contains(Path.GetExtension(e.FileName).ToString()),
    };

    /// <summary>
    /// Rescans on background threads: new and changed files are read, missing ones dropped. Songs opened from elsewhere (a
    /// file argument) are kept while the file exists, and songs on a drive that isn't connected stay until it is again.
    /// Progress reports how many files were looked at.
    /// </summary>
    public async Task<(int added, int removed, int changed)> ScanAsync(MusicSettings s, IProgress<int>? progress, CancellationToken ct)
    {
        var roots = Roots(s); var old = _s.ByPath; var refused = new List<string>();
        var (found, added, removed, changed) = await Task.Run(() =>
        {
            var found = new List<Track>(); var fresh = new List<(string Path, long Size, long Modified, Track? Known, Cue.Link? Cue)>(); var had = old.Values.GroupBy(t => Words.Key(t.Cue is null ? t.Path : Cue.Real(t.Path)), StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase); var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase); var away = new List<string>(); int count = 0;
            foreach (var root in roots)
            {
                if (!Directory.Exists(root)) { away.Add(root); continue; }
                try { using var any = Directory.EnumerateFileSystemEntries(root).GetEnumerator(); any.MoveNext(); } catch (Exception e) when (e is UnauthorizedAccessException or IOException) { refused.Add(root); away.Add(root); continue; }
                var files = Files(root).ToList(); static bool Sheet((string Path, long Size, long Modified) f) => f.Path.EndsWith(".cue", StringComparison.OrdinalIgnoreCase); var cues = new Dictionary<string, Cue.Link>(); if (files.Any(Sheet)) { var there = files.Where(f => !Sheet(f)).Select(f => Words.Key(f.Path)).ToHashSet(StringComparer.OrdinalIgnoreCase); cues = Cue.Links(files.Where(Sheet).Select(f => (f.Path, f.Modified)), p => there.Contains(Words.Key(p))); }
                foreach (var (file, size, time) in files)
                {
                    if (Sheet((file, size, time))) continue;
                    ct.ThrowIfCancellationRequested(); var key = Words.Key(file); if (!seen.Add(key)) continue; if (++count % 200 == 0) progress?.Report(count);
                    var cue = cues.GetValueOrDefault(key);
                    if (had.TryGetValue(key, out var known) && known.All(k => k.Size == size && (k.Modified == time || k.Modified == -time && Away.Is(file)) && k.CueTime == (cue?.Time ?? 0) && (k.Art is null || File.Exists(k.Art)))) { found.AddRange(known); foreach (var k in known) seen.Add(Words.Key(k.Path)); } else fresh.Add((file, size, time, known?[0], cue));
                }
            }
            var art = new ConcurrentDictionary<string, string?>(StringComparer.OrdinalIgnoreCase); var read = new List<Track>?[fresh.Count]; int done = 0;
            Parallel.For(0, fresh.Count, new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 4), CancellationToken = ct }, i =>
            {
                var (file, size, time, known, cue) = fresh[i]; if (Interlocked.Increment(ref done) % 50 == 0) progress?.Report(done);
                try { var l = ReadTracks(file, size, time, art, cue); foreach (var t in l) t.Added = (old.GetValueOrDefault(Words.Key(t.Path)) ?? known)?.Added ?? DateTime.Now; read[i] = l; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("Music scan: " + e.Message); }
            });
            foreach (var t in read.OfType<List<Track>>().SelectMany(l => l)) { found.Add(t); seen.Add(Words.Key(t.Path)); } int added = fresh.Count(f => f.Known is null), changed = fresh.Count - added;
            // Songs opened directly (not under a library folder) stay while they exist; those on a drive that's away stay too.
            foreach (var t in old.Values)
            {
                if (seen.Contains(Words.Key(t.Path))) continue; bool under = roots.Any(r => IsUnder(t.Path, r)), gone = under ? !away.Any(r => IsUnder(t.Path, r) && (refused.Contains(r) || r.StartsWith("/Volumes/"))) : !File.Exists(t.Cue is null ? t.Path : Cue.Real(t.Path));
                if (!gone) { found.Add(t); seen.Add(Words.Key(t.Path)); }
            }
            return (found, added, old.Keys.Count(k => !seen.Contains(k)), changed);
        }, ct);
        Refused = refused; if (added + removed + changed == 0) return (0, 0, 0);
        var known = _s.ByPath; // songs opened meanwhile (from Finder, a playlist) stay
        var shelf = await Task.Run(() => { var have = found.Select(t => Words.Key(t.Path)).ToHashSet(StringComparer.OrdinalIgnoreCase); foreach (var (k, t) in known) if (!old.ContainsKey(k) && have.Add(k)) found.Add(t); return new Shelf(found); }, ct);
        ct.ThrowIfCancellationRequested(); _s = shelf; await Save(); return (added, removed, changed);
    }

    static readonly SemaphoreSlim Saving = new(1);
    async Task Save() { var all = _s.Tracks; await Saving.WaitAsync(); try { await Task.Run(() => AppHost.Save(_app, new Index { Tracks = all }, "library.json")); } finally { Saving.Release(); } }

    /// <summary>Reads some songs again (their tags were changed here). <paramref name="art"/>: their album has a new cover.</summary>
    public async Task RereadAsync(IReadOnlyCollection<string> paths, bool art)
    {
        var want = paths.Select(Words.Key).ToHashSet(StringComparer.OrdinalIgnoreCase); var all = _s;
        var shelf = await Task.Run(() =>
        {
            var folder = new ConcurrentDictionary<string, string?>(StringComparer.OrdinalIgnoreCase); var fresh = new HashSet<string>(StringComparer.Ordinal); var next = new List<Track>(all.Tracks.Count);
            foreach (var t in all.Tracks)
            {
                if (t.Cue is not null || !want.Contains(Words.Key(t.Path))) { next.Add(t); continue; }
                try { var fi = new FileInfo(t.Path); var n = ReadTrack(t.Path, fi.Length, fi.LastWriteTimeUtc.Ticks, folder, art ? fresh : null); n.Added = t.Added; n.CueTime = t.CueTime; next.Add(n); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { next.Add(t); }
            }
            if (art) { var pictures = next.Where(t => want.Contains(Words.Key(t.Path))).GroupBy(t => t.AlbumKey).ToDictionary(g => g.Key, g => g.Last().Art); foreach (var t in next) if (pictures.TryGetValue(t.AlbumKey, out var a)) t.Art = a; } // the whole album shows it
            return new Shelf(next);
        });
        _s = shelf; await Save();
    }

    /// <summary>Adds single files, e.g. a song opened from Finder. Runs the tag reading off the UI thread.</summary>
    public async Task<List<Track>> AddFilesAsync(IEnumerable<string> paths)
    {
        var list = paths.ToList(); var known = _s.ByPath;
        var tracks = await Task.Run(() =>
        {
            var art = new ConcurrentDictionary<string, string?>(StringComparer.OrdinalIgnoreCase); var r = new List<Track>();
            foreach (var p in list)
            {
                if (known.TryGetValue(Words.Key(p), out var k)) { r.Add(k); continue; }
                var file = Cue.Real(p); try { var fi = new FileInfo(file); foreach (var t in ReadTracks(file, fi.Length, fi.LastWriteTimeUtc.Ticks, art, Cue.For(file))) { if (file != p && !Words.Same(Words.Key(t.Path), Words.Key(p))) continue; if (known.TryGetValue(Words.Key(t.Path), out var has)) { r.Add(has); continue; } t.Added = DateTime.Now; r.Add(t); } } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("Music file: " + e.Message); }
            }
            return r;
        });
        var all = _s; var fresh = tracks.Where(t => !all.ByPath.ContainsKey(Words.Key(t.Path))).DistinctBy(t => Words.Key(t.Path)).ToList(); if (fresh.Count > 0) { _s = await Task.Run(() => new Shelf(all.Tracks.Concat(fresh).ToList())); await Save(); }
        return tracks;
    }

    /// <summary>The songs of a file: one, or several when a cue sheet beside it or inside it says so.</summary>
    List<Track> ReadTracks(string path, long size, long modified, ConcurrentDictionary<string, string?> folderArt, Cue.Link? cue)
    {
        var t = ReadTrack(path, size, modified, folderArt); if (cue is not null) { t.CueTime = cue.Time; if (Cue.Cut(t, cue.Cue, cue.Sheet, cue.Part) is { Count: > 0 } l) return l; }
        if (_inside.TryRemove(path, out var text) && Cue.Parse(text) is { Files: [var only] } s && Cue.Cut(t, "", s, only) is { Count: > 0 } m) return m; return [t];
    }
    readonly ConcurrentDictionary<string, string> _inside = new();

    /// <summary>A song's comment; notes iTunes hides in the same place are none.</summary>
    internal static string CommentOf(TagLib.File f)
    {
        if (f.GetTag(TagLib.TagTypes.Xiph) is not null || f.GetTag(TagLib.TagTypes.Id3v2) is not TagLib.Id3v2.Tag id3) return f.Tag.Comment ?? ""; if (Comments(id3).FirstOrDefault(c => !string.IsNullOrWhiteSpace(c.Text)) is { } own) return own.Text;
        foreach (var k in OtherComments) if (f.GetTag(k)?.Comment is { Length: > 0 } c) return c; return "";
    }
    internal static readonly TagLib.TagTypes[] OtherComments = [TagLib.TagTypes.RiffInfo, TagLib.TagTypes.Ape, TagLib.TagTypes.Id3v1];
    internal static IEnumerable<TagLib.Id3v2.CommentsFrame> Comments(TagLib.Id3v2.Tag t) => t.GetFrames<TagLib.Id3v2.CommentsFrame>().Where(c => string.IsNullOrEmpty(c.Description) || c.Description.Equals("Comment", StringComparison.OrdinalIgnoreCase));

    /// <summary>Reads one file's tags (and saves its cover to the art cache). Falls back to the file name.</summary>
    Track ReadTrack(string path, long size, long modified, ConcurrentDictionary<string, string?> folderArt, HashSet<string>? newArt = null)
    {
        var t = new Track { Path = path, Size = size, Modified = modified }; byte[]? picture = null;
        if (Away.Is(path)) { t.Modified = -modified; t.Title = Path.GetFileNameWithoutExtension(path); return t; } // in iCloud: its name for now, and read when it's here
        try
        {
            using var f = TagLib.File.Create(path, TagLib.ReadStyle.Average); var tag = f.Tag;
            static string Clean(string? s) => (s ?? "").Replace("\0", "").Trim();
            t.Title = Clean(tag.Title); t.Artist = Clean(tag.JoinedPerformers); t.AlbumArtist = Clean(tag.JoinedAlbumArtists); t.Album = Clean(tag.Album); t.Number = (int)Math.Min(tag.Track, 9999); t.Disc = (int)Math.Min(tag.Disc, 999); t.Year = (int)Math.Min(tag.Year, 9999); t.Genre = Clean(tag.JoinedGenres); t.Composer = Clean(tag.JoinedComposers); t.Comment = Clean(CommentOf(f));
            if (((f.GetTag(TagLib.TagTypes.Xiph) as TagLib.Ogg.XiphComment)?.GetFirstField("CUESHEET") ?? (f.GetTag(TagLib.TagTypes.Ape) as TagLib.Ape.Tag)?.GetItem("Cuesheet")?.ToString()) is { Length: > 20 } sheet) _inside[path] = sheet; t.DurationMs = (long)(f.Properties?.Duration.TotalMilliseconds ?? 0);
            picture = Front(tag); static double? Db(double v) => double.IsFinite(v) && Math.Abs(v) < 60 ? Math.Round(v, 2) : null; t.Gain = Db(tag.ReplayGainTrackGain); t.AlbumGain = Db(tag.ReplayGainAlbumGain);
        }
        catch (Exception e) when (e is not OutOfMemoryException) { Log.Info("Music tags: " + e.Message); } // TagLib# throws all sorts of things at a damaged file; its name will do
        if (t.Title.Length == 0) t.Title = Path.GetFileNameWithoutExtension(path);
        if ((t.DurationMs == 0 || path.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase)) && AudioOut.LengthOf(path) is > 0 and var length) t.DurationMs = (long)(length * 1000);

        var cached = Path.Combine(ArtDir, Hash(t.AlbumKey) + ".img");
        if (newArt is not null) // a cover that was just changed gets a name of its own, so nobody shows the old one
        {
            if (picture is not { Length: > 64 }) return t; cached = Path.Combine(ArtDir, Hash(t.AlbumKey) + "-" + Convert.ToHexString(SHA1.HashData(picture))[..8] + ".img");
        }
        else if (Directory.Exists(ArtDir) && !File.Exists(cached) && Directory.EnumerateFiles(ArtDir, Hash(t.AlbumKey) + "-*.img").OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault() is { } changed) cached = changed;
        if (File.Exists(cached)) { t.Art = cached; return t; }
        if (picture is { Length: > 64 }) { try { lock (_app) if (!File.Exists(cached)) Storage.Put(cached, picture); t.Art = cached; return t; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("Music art: " + e.Message); } }
        t.Art = folderArt.GetOrAdd(Path.GetDirectoryName(path) ?? "", dir =>
        {
            try
            {
                var pics = Directory.EnumerateFiles(dir).Where(p => Path.GetExtension(p).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png").ToList();
                foreach (var name in new[] { "cover", "folder", "front", "album", "albumart" }) if (pics.FirstOrDefault(p => Path.GetFileNameWithoutExtension(p).Equals(name, StringComparison.OrdinalIgnoreCase)) is { } hit) return hit;
                return pics.FirstOrDefault(p => Path.GetFileName(p).StartsWith("AlbumArt", StringComparison.OrdinalIgnoreCase));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        });
        return t;
    }

    static byte[]? Front(TagLib.Tag tag) => tag.Pictures is { Length: > 0 } p ? (p.FirstOrDefault(x => x.Type == TagLib.PictureType.FrontCover) ?? p[0]).Data?.Data : null;
    static string Hash(string s) => Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(s)))[..20];

    /// <summary>The file beside a song its lyrics come from (null: they are in the song itself, or there are none).</summary>
    public static string? LyricsFile(string path) { if (Cue.IsPart(path)) return null; var dir = Path.GetDirectoryName(path) ?? ""; var name = Path.GetFileNameWithoutExtension(path); return new[] { Path.Combine(dir, name + ".lrc"), Path.Combine(dir, "Lyrics", name + ".lrc"), Path.Combine(dir, name + ".txt") }.FirstOrDefault(File.Exists); }

    /// <summary>Lyrics for a song: a ".lrc" file beside it (or in a "Lyrics" folder), else lyrics stored in the file.</summary>
    public static string? LoadLyrics(string path)
    {
        try
        {
            if (Cue.IsPart(path)) return null; if (LyricsFile(path) is { } beside) return ReadText(beside);
            using var f = TagLib.File.Create(path);
            // Timed lyrics in an MP3's own tag, told as an .lrc.
            if (f.GetTag(TagLib.TagTypes.Id3v2) is TagLib.Id3v2.Tag id3 && id3.GetFrames<TagLib.Id3v2.SynchronisedLyricsFrame>().FirstOrDefault(x => x.Format == TagLib.Id3v2.TimestampFormat.AbsoluteMilliseconds && x.Text.Length > 1) is { } timed)
                return string.Join('\n', timed.Text.Select(l => string.Create(CultureInfo.InvariantCulture, $"[{l.Time / 60000:00}:{l.Time / 1000 % 60:00}.{l.Time % 1000:000}]{l.Text.Trim()}")));
            return string.IsNullOrWhiteSpace(f.Tag.Lyrics) ? null : f.Tag.Lyrics;
        }
        catch (Exception e) when (e is not OutOfMemoryException) { Log.Info("Lyrics: " + e.Message); return null; }
    }
    /// <summary>UTF-8, or the old Western encoding many lyrics files still have.</summary>
    internal static string ReadText(string file) { var b = File.ReadAllBytes(file); try { using var r = new StreamReader(new MemoryStream(b), new UTF8Encoding(false, true), true); return r.ReadToEnd(); } catch (DecoderFallbackException) { return Encoding.Latin1.GetString(b); } }

    /// <summary>The cover of a song that isn't in the library (read straight from the file).</summary>
    public static byte[]? EmbeddedArt(string path) { try { using var f = TagLib.File.Create(Cue.Real(path)); return Front(f.Tag); } catch (Exception e) when (e is not OutOfMemoryException) { return null; } }

    // ───────── watching the folders ─────────

    readonly List<FileSystemWatcher> _watch = new(); string _watched = "";
    /// <summary>macOS tells when songs come, go or change (nothing is asked over and over); <paramref name="changed"/> runs on any thread.</summary>
    public void Watch(MusicSettings s, Action changed)
    {
        var roots = Roots(s).Where(r => Directory.Exists(r) && !Refused.Contains(r)).ToList(); var all = string.Join('\n', roots); if (all == _watched) return; Unwatch(); _watched = all;
        void Hit(string? name, WatcherChangeTypes kind) { var e = Path.GetExtension(name ?? ""); if (Extensions.Contains(e) || e.Equals(".cue", StringComparison.OrdinalIgnoreCase) || e.Length == 0 && kind != WatcherChangeTypes.Changed || e is ".jpg" or ".png") changed(); }
        foreach (var r in roots)
            try
            {
                var w = new FileSystemWatcher(r) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size };
                w.Created += (_, e) => Hit(e.Name, e.ChangeType); w.Deleted += (_, e) => Hit(e.Name, e.ChangeType); w.Changed += (_, e) => Hit(e.Name, e.ChangeType); w.Renamed += (_, e) => { Hit(e.OldName, e.ChangeType); Hit(e.Name, e.ChangeType); }; w.Error += (_, _) => changed(); w.EnableRaisingEvents = true; _watch.Add(w);
            }
            catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { Log.Note("Can't watch a music folder: " + e.Message); }
    }
    public void Unwatch() { foreach (var w in _watch) w.Dispose(); _watch.Clear(); _watched = ""; }
}
