using System.Globalization;
using System.Text.RegularExpressions;

namespace Arctolite.UI.Apps.Music;

/// <summary>
/// Albums that are one long file with a cue sheet (a ".cue" beside it, or kept inside a FLAC or WavPack). Each song gets a
/// path of its own, "Album.flac#cue03.flac", which stands for a stretch of the file; whatever needs the real file asks
/// <see cref="Real"/>. Neither the sheet nor the file is ever changed.
/// </summary>
static partial class Cue
{
    /// <summary>A song in a sheet: where it starts, in 75ths of a second (as on a CD).</summary>
    public sealed class Song { public int Number, From; public string Title = "", Artist = "", Composer = ""; public double? Gain; }
    public sealed class Part { public string File = ""; public List<Song> Songs = new(); }
    public sealed class Sheet { public string Title = "", Artist = "", Composer = "", Genre = ""; public int Year, Disc; public double? Gain; public List<Part> Files = new(); }

    [GeneratedRegex(@"^(.+)#cue\d{2,3}\.\w+$", RegexOptions.Singleline | RegexOptions.RightToLeft)] private static partial Regex Own();
    public static string PathOf(string file, int number) => $"{file}#cue{number:00}{Path.GetExtension(file)}";
    public static bool IsPart(string path) => Own().IsMatch(path) && !File.Exists(path);
    /// <summary>The file a song is in (usually the song itself).</summary>
    public static string Real(string path) => Own().Match(path) is { Success: true } m && !File.Exists(path) ? m.Groups[1].Value : path;

    /// <summary>Where the library's parts of files begin and end (To 0: at the file's end), by <see cref="Words.Key"/>.</summary>
    public static IReadOnlyDictionary<string, (int From, int To)> Parts { get; set; } = new Dictionary<string, (int, int)>();
    public static (int From, int To)? Of(string path) => Parts.TryGetValue(Words.Key(path), out var p) ? p : null;
    public static bool Exists(string path) => File.Exists(path) || Of(path) is not null && File.Exists(Real(path));

    /// <summary>The sheet in a text, or null when it makes no sense.</summary>
    public static Sheet? Parse(string text)
    {
        var s = new Sheet(); Part? file = null; Song? song = null; bool sound = false;
        foreach (var raw in text.Split('\n'))
        {
            var w = Split(raw.Trim('\r', ' ', '\t', '\uFEFF')); if (w.Count < 2) continue; var v = w[1].Trim();
            switch (w[0].ToUpperInvariant())
            {
                case "FILE": s.Files.Add(file = new() { File = v }); song = null; sound = false; break;
                case "TRACK": if (file is null) return null; sound = w.Count < 3 || w[2].Equals("AUDIO", StringComparison.OrdinalIgnoreCase); song = new() { From = -1, Number = int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n is > 0 and < 1000 ? n : file.Songs.Count + 1 }; if (sound) file.Songs.Add(song); break;
                case "TITLE": if (song is not null) song.Title = v; else if (file is null || s.Title.Length == 0) s.Title = v; break;
                case "PERFORMER": if (song is not null) song.Artist = v; else if (file is null || s.Artist.Length == 0) s.Artist = v; break;
                case "SONGWRITER": if (song is not null) song.Composer = v; else s.Composer = v; break;
                case "INDEX" when song is not null && w.Count > 2 && int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out var i) && i == 1: if (Time(w[2]) is not { } at) return null; song.From = at; break;
                case "REM" when w.Count > 2:
                    var x = string.Join(' ', w.Skip(2)).Trim(); double? db = double.TryParse(x.Split(' ')[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && Math.Abs(d) < 60 ? Math.Round(d, 2) : null;
                    switch (v.ToUpperInvariant())
                    {
                        case "GENRE": if (song is null) s.Genre = x; break; case "DATE" or "YEAR": if (song is null && Regex.Match(x, @"\b\d{4}\b") is { Success: true } y) s.Year = int.Parse(y.Value, CultureInfo.InvariantCulture); break; case "COMPOSER": if (song is not null) song.Composer = x; else s.Composer = x; break;
                        case "DISCNUMBER": if (int.TryParse(x, NumberStyles.None, CultureInfo.InvariantCulture, out var k) && k < 1000) s.Disc = k; break; case "REPLAYGAIN_ALBUM_GAIN": s.Gain = db; break; case "REPLAYGAIN_TRACK_GAIN": if (song is not null) song.Gain = db; break;
                    }
                    break;
            }
        }
        foreach (var f in s.Files) for (int i = 0; i < f.Songs.Count; i++) if (f.Songs[i].From < 0 || i > 0 && f.Songs[i].From <= f.Songs[i - 1].From || f.Songs.Count(o => o.Number == f.Songs[i].Number) > 1) return null;
        return s.Files.Any(f => f.Songs.Count > 0) ? s : null;
    }
    static List<string> Split(string line)
    {
        var l = new List<string>(); int i = 0;
        while (i < line.Length) { if (char.IsWhiteSpace(line[i])) { i++; continue; } int to; if (line[i] == '"') { to = line.IndexOf('"', i + 1); if (to < 0) to = line.Length; l.Add(line[(i + 1)..to]); i = to + 1; } else { to = i; while (to < line.Length && !char.IsWhiteSpace(line[to])) to++; l.Add(line[i..to]); i = to; } }
        return l;
    }
    static int? Time(string t) { var p = t.Split(':'); return p.Length == 3 && int.TryParse(p[0], NumberStyles.None, CultureInfo.InvariantCulture, out var m) && int.TryParse(p[1], NumberStyles.None, CultureInfo.InvariantCulture, out var s) && int.TryParse(p[2], NumberStyles.None, CultureInfo.InvariantCulture, out var f) && m < 6000 && s < 60 && f < 75 ? (m * 60 + s) * 75 + f : null; }

    /// <summary>A sheet beside a file and which of its files this is.</summary>
    public sealed record Link(string Cue, long Time, Sheet Sheet, Part Part);

    /// <summary>The sheets among these files, by the <see cref="Words.Key"/> of the sound file they cut up. Files with a single song stay as they are.</summary>
    public static Dictionary<string, Link> Links(IEnumerable<(string Path, long Time)> cues, Func<string, bool> there)
    {
        var d = new Dictionary<string, Link>(StringComparer.OrdinalIgnoreCase);
        foreach (var (cue, time) in cues.OrderBy(c => c.Path, StringComparer.Ordinal))
            if (Read(cue) is { } s) foreach (var p in s.Files.Where(p => p.Songs.Count > 1)) if (Sound(cue, s, p, there) is { } f) { bool named = Named(cue, f); if (!d.TryGetValue(Words.Key(f), out var had) || named && !Named(had.Cue, f)) d[Words.Key(f)] = new(cue, time, s, p); }
        return d;
    }
    static bool Named(string cue, string file) => Path.GetFileNameWithoutExtension(cue) is var c && (Words.Same(c, Path.GetFileNameWithoutExtension(file)) || Words.Same(c, Path.GetFileName(file)));
    static Sheet? Read(string cue) { try { return new FileInfo(cue).Length is > 0 and < 1_000_000 ? Parse(MusicLibrary.ReadText(cue)) : null; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; } }
    /// <summary>The sound file meant: by its name, by that name with another ending (made from the WAV later), or called like the sheet.</summary>
    static string? Sound(string cue, Sheet s, Part p, Func<string, bool> there)
    {
        var dir = Path.GetDirectoryName(cue) ?? ""; var name = Path.GetFileName(p.File.Replace('\\', '/')); if (name.Length == 0) return null; IEnumerable<string> Endings(string stem) => MusicLibrary.Extensions.Select(e => Path.Combine(dir, stem + e)); var all = Endings(Path.GetFileNameWithoutExtension(name)); if (MusicLibrary.Extensions.Contains(Path.GetExtension(name))) all = all.Prepend(Path.Combine(dir, name));
        if (s.Files.Count == 1) { var stem = Path.GetFileNameWithoutExtension(cue); all = all.Concat(Endings(stem)); if (MusicLibrary.Extensions.Contains(Path.GetExtension(stem))) all = all.Append(Path.Combine(dir, stem)); } return all.FirstOrDefault(there);
    }
    /// <summary>The sheet beside one file.</summary>
    public static Link? For(string file) { try { return Links(Directory.EnumerateFiles(Path.GetDirectoryName(file)!, "*.cue").Where(c => !Path.GetFileName(c).StartsWith('.')).Take(200).Select(c => (c, File.GetLastWriteTimeUtc(c).Ticks)), File.Exists).GetValueOrDefault(Words.Key(file)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; } }
    /// <summary>The sound files a sheet is about (somebody opened the sheet).</summary>
    public static List<string> Sounds(string cue) => Read(cue) is { } s ? s.Files.Select(p => Sound(cue, s, p, File.Exists)).OfType<string>().Distinct().ToList() : [];

    /// <summary>The songs of a file by its sheet; empty when the two don't fit together.</summary>
    public static List<Track> Cut(Track whole, string cue, Sheet s, Part p)
    {
        long all = whole.DurationMs * 75 / 1000; if (p.Songs.Count < 2 || all > 0 && p.Songs[^1].From >= all || all == 0) return []; var l = new List<Track>(); static string First(params string[] x) => x.FirstOrDefault(y => y.Length > 0) ?? "";
        for (int i = 0; i < p.Songs.Count; i++)
        {
            var o = p.Songs[i]; int to = i + 1 < p.Songs.Count ? p.Songs[i + 1].From : 0;
            l.Add(new Track
            {
                Path = PathOf(whole.Path, o.Number), Size = whole.Size, Modified = whole.Modified, Cue = cue, CueTime = whole.CueTime, CueFrom = o.From, CueTo = to, DurationMs = ((to > 0 ? to : all) - o.From) * 1000 / 75, Number = o.Number, Title = First(o.Title, $"Track {o.Number}"), Artist = First(o.Artist, s.Artist, whole.Artist), AlbumArtist = First(s.Artist, whole.AlbumArtist),
                Album = First(s.Title, whole.Album, Path.GetFileNameWithoutExtension(whole.Path)), Genre = First(s.Genre, whole.Genre), Composer = First(o.Composer, s.Composer, whole.Composer), Comment = whole.Comment, Year = s.Year > 0 ? s.Year : whole.Year, Disc = s.Disc > 0 ? s.Disc : whole.Disc, Art = whole.Art, Gain = o.Gain ?? whole.Gain, AlbumGain = s.Gain ?? whole.AlbumGain ?? whole.Gain,
            });
        }
        return l;
    }
}
