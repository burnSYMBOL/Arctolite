using System.Globalization;
using System.Text.RegularExpressions;

namespace Arctolite.Core.Apps.Player;

public sealed record MovieEntry(string Path, string Title, int? Year, string? Poster);

public sealed record ShowEpisode(string Path, EpisodeInfo Info);

public sealed record ShowEntry(string Key, string Name, string Folder, string? Poster, IReadOnlyList<ShowEpisode> Episodes);

public sealed record LibraryIndex(IReadOnlyList<MovieEntry> Movies, IReadOnlyList<ShowEntry> Shows)
{
    public static readonly LibraryIndex Empty = new(Array.Empty<MovieEntry>(), Array.Empty<ShowEntry>());
}

/// <summary>
/// Arctolite Player's library: the videos in your watched folders, split into movies and shows (episodes by
/// <see cref="EpisodeParser"/>), with titles, years and local posters (poster.jpg, folder.jpg, "Film-poster.jpg"…).
/// All disk access goes through the callbacks, so it's testable and the caller keeps it off the UI thread.
/// </summary>
public static class PlayerLibrary
{
    public const int MaxFiles = 20_000, MaxDepth = 8;
    static readonly Regex Year = new(@"(?<![0-9])(19[2-9]\d|20[0-4]\d)(?![0-9])", RegexOptions.CultureInvariant);
    static readonly Regex Skip = new(@"(?<![a-z])(sample|trailer|teaser)(?![a-z])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly Regex SkipDir = new(@"^(samples?|trailers?|featurettes?|extras|behind ?the ?scenes|deleted ?scenes|specials? features|bonus)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly Regex Generic = new(@"^(movie|film|video|main|feature|title ?\d*|vts_\d+_\d+|\d+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly string[] PosterNames = { "poster", "folder", "cover", "movie", "show", "default" };
    static readonly string[] PictureExts = { ".jpg", ".jpeg", ".png", ".webp" };

    /// <summary>Lists the video files under the roots (depth- and count-limited; unreadable folders are skipped).</summary>
    public static List<string> ListVideos(IEnumerable<string> roots, Func<string, IEnumerable<string>> files, Func<string, IEnumerable<string>> dirs, Func<string, bool> isVideo, CancellationToken ct = default)
    {
        var found = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in roots)
        {
            var stack = new Stack<(string dir, int depth)>();
            stack.Push((root, 0));
            while (stack.Count > 0 && found.Count < MaxFiles)
            {
                ct.ThrowIfCancellationRequested();
                var (dir, depth) = stack.Pop();
                if (!seen.Add(dir)) continue;
                try { found.AddRange(files(dir).Where(f => isVideo(f) && !Skip.IsMatch(System.IO.Path.GetFileNameWithoutExtension(f)))); } catch { }
                if (depth >= MaxDepth) continue;
                try
                {
                    foreach (var d in dirs(dir))
                    {
                        var name = System.IO.Path.GetFileName(d.TrimEnd('/', '\\'));
                        if (name.StartsWith('.') || name.StartsWith('$') || SkipDir.IsMatch(name)) continue; // hidden, system, extras
                        stack.Push((d, depth + 1));
                    }
                }
                catch { }
            }
        }
        return found.Distinct(StringComparer.OrdinalIgnoreCase).Take(MaxFiles).ToList();
    }

    /// <summary>Sorts the videos into shows and movies, finding titles, years and local posters.</summary>
    public static LibraryIndex Build(IEnumerable<string> videos, Func<string, bool> exists)
    {
        var movies = new List<MovieEntry>();
        var shows = new Dictionary<string, (string name, string folder, List<ShowEpisode> eps)>();
        foreach (var v in videos)
        {
            if (EpisodeParser.Parse(v) is { } ep)
            {
                var key = ep.ShowKey.Length > 0 ? ep.ShowKey : "dir:" + (ShowFolder(v) ?? "").ToLowerInvariant();
                if (!shows.TryGetValue(key, out var s)) shows[key] = s = (ep.Show.Length > 0 ? ep.Show : System.IO.Path.GetFileName(ShowFolder(v) ?? "") ?? "Show", ShowFolder(v) ?? "", new());
                s.eps.Add(new ShowEpisode(v, ep));
                continue;
            }
            var (title, year) = MovieTitle(v);
            movies.Add(new MovieEntry(v, title, year, MoviePoster(v, exists)));
        }
        var showList = shows.Select(kv => new ShowEntry(kv.Key, kv.Value.name, kv.Value.folder, FolderPoster(kv.Value.folder, exists),
                kv.Value.eps.OrderBy(e => e.Info.Season).ThenBy(e => e.Info.Episode).ThenBy(e => e.Path, StringComparer.OrdinalIgnoreCase).ToList()))
            .OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        movies.Sort((a, b) => string.Compare(a.Title, b.Title, StringComparison.CurrentCultureIgnoreCase));
        return new LibraryIndex(movies, showList);
    }

    /// <summary>The show's own folder: above "Season N", else the episode's folder.</summary>
    public static string? ShowFolder(string episodePath)
    {
        var dir = System.IO.Path.GetDirectoryName(episodePath);
        if (dir is null) return null;
        return EpisodeParser.SeasonOf(System.IO.Path.GetFileName(dir.TrimEnd('/', '\\'))) is not null ? System.IO.Path.GetDirectoryName(dir.TrimEnd('/', '\\')) ?? dir : dir;
    }

    /// <summary>
    /// "Blade.Runner.1982.1080p.mkv" → ("Blade Runner", 1982). A generic file name ("movie.mkv", "VTS_01_1") takes
    /// its folder's name instead ("Blade Runner (1982)/movie.mkv").
    /// </summary>
    public static (string title, int? year) MovieTitle(string path)
    {
        var raw = System.IO.Path.GetFileNameWithoutExtension(path) ?? "";
        if (Generic.IsMatch(raw.Trim()) && System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(path)?.TrimEnd('/', '\\') ?? "") is { Length: > 0 } folder) raw = folder;
        var spaced = raw.Replace('.', ' ').Replace('_', ' ');
        var y = Year.Matches(spaced).LastOrDefault(m => m.Index > 0); // "2001 A Space Odyssey 1968": the year is the later one
        int? year = y is null ? null : int.Parse(y.Value, CultureInfo.InvariantCulture);
        var name = y is null ? spaced : spaced[..y.Index];
        name = EpisodeParser.Clean(name);
        if (name.Length == 0) name = EpisodeParser.Clean(raw);
        if (name.Length == 0) name = raw;
        return (name, year);
    }

    /// <summary>"Film.jpg", "Film-poster.jpg" beside it; poster.jpg / folder.jpg when the folder is the film's own.</summary>
    public static string? MoviePoster(string path, Func<string, bool> exists)
    {
        var dir = System.IO.Path.GetDirectoryName(path);
        if (dir is null) return null;
        var baseName = System.IO.Path.GetFileNameWithoutExtension(path);
        foreach (var suffix in new[] { "-poster", ".poster", "-cover", "" })
            foreach (var ext in PictureExts)
            {
                var p = System.IO.Path.Combine(dir, baseName + suffix + ext);
                if (exists(p)) return p;
            }
        // Only trust poster.jpg / folder.jpg when the folder looks like the film's own (its name has the title).
        var (title, _) = MovieTitle(path);
        var folderKey = EpisodeParser.ShowKey(System.IO.Path.GetFileName(dir.TrimEnd('/', '\\')));
        var titleKey = EpisodeParser.ShowKey(title);
        if (titleKey.Length > 0 && folderKey.StartsWith(titleKey, StringComparison.Ordinal)) return FolderPoster(dir, exists);
        return null;
    }

    public static string? FolderPoster(string? dir, Func<string, bool> exists)
    {
        if (string.IsNullOrEmpty(dir)) return null;
        foreach (var n in PosterNames)
            foreach (var ext in PictureExts)
            {
                var p = System.IO.Path.Combine(dir, n + ext);
                if (exists(p)) return p;
            }
        return null;
    }

    /// <summary>The episode to play for "Play": the first not watched (after the last one watched), else the first.</summary>
    public static ShowEpisode? NextToWatch(ShowEntry show, Func<string, bool> watched)
    {
        if (show.Episodes.Count == 0) return null;
        int last = -1;
        for (int i = 0; i < show.Episodes.Count; i++) if (watched(show.Episodes[i].Path)) last = i;
        for (int i = last + 1; i < show.Episodes.Count; i++) if (!watched(show.Episodes[i].Path)) return show.Episodes[i];
        return show.Episodes.FirstOrDefault(e => !watched(e.Path)) ?? show.Episodes[0];
    }
}
