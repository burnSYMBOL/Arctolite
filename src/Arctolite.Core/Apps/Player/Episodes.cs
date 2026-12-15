using System.Globalization;
using System.Text.RegularExpressions;

namespace Arctolite.Core.Apps.Player;

/// <summary>One episode of a show, read from a file name and its folders.</summary>
public sealed record EpisodeInfo(string Show, int Season, int Episode, int? LastEpisode = null, string? Title = null)
{
    /// <summary>The show's name, normalised for comparing ("The.Office.US" = "the office us").</summary>
    public string ShowKey => EpisodeParser.ShowKey(Show);
    /// <summary>"S01E02" (or "S01E02-E03" for a double episode).</summary>
    public string Code => string.Create(CultureInfo.InvariantCulture, $"S{Season:00}E{Episode:00}") + (LastEpisode is { } l && l > Episode ? string.Create(CultureInfo.InvariantCulture, $"-E{l:00}") : "");
    /// <summary>The last episode this file covers (a double episode covers two).</summary>
    public int End => LastEpisode is { } l && l > Episode ? l : Episode;
}

/// <summary>
/// Recognises TV episodes from file names and folders: "Show.S01E02.Title", "show s1e2", "Show 1x02",
/// "Show - Episode 2", "Ep 2", and folder layouts like "Show/Season 1/02 - Title.mkv" or "Show/S01/E02.mkv".
/// Then finds the next episode among the files around it (the same folder and the other season folders).
/// </summary>
public static class EpisodeParser
{
    const RegexOptions O = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    static readonly Regex SxxEyy = new(@"(?<![a-z0-9])s(?<s>\d{1,2})[ ._-]?e(?<e>\d{1,3})(?:[ ._-]?(?:-[ ._]?)?e(?<e2>\d{1,3}))?(?![0-9])", O);
    static readonly Regex NxNN = new(@"(?<![a-z0-9])(?<s>\d{1,2})x(?<e>\d{2,3})(?![0-9a-z])", O);
    static readonly Regex EpisodeWord = new(@"(?<![a-z0-9])(?:episode|episodio|épisode|folge|ep\.?|e)[ ._-]?(?<e>\d{1,3})(?![0-9])", O);
    static readonly Regex LeadingNumber = new(@"^(?<e>\d{1,3})(?![0-9])(?:[ ._-]|$)", O);
    static readonly Regex SeasonFolder = new(@"^(?:season|series|staffel|saison|temporada|stagione|seizoen)[ ._-]*(?<s>\d{1,2})(?:\b.*)?$|^s(?<s>\d{1,2})$", O);
    static readonly Regex Brackets = new(@"\[[^\]]*\]|\{[^}]*\}", O);
    static readonly Regex YearTail = new(@"[ (]*(?:19|20)\d{2}\)?\s*$", O);
    static readonly Regex Junk = new(@"(?<![a-z0-9])(?:2160p|1080p|1080i|720p|576p|480p|4k|uhd|hdr|hdr10|dv|x264|x265|h ?264|h ?265|hevc|avc|aac|ac3|eac3|dts|ddp?5 ?1|web[ -]?dl|webrip|web|bluray|blu ?ray|bdrip|brrip|dvdrip|hdtv|amzn|nf|dsnp|hmax|proper|repack|internal|multi|subbed|dubbed)(?![a-z0-9]).*$", O);

    /// <summary>The episode a file is, or null when its name doesn't look like one.</summary>
    public static EpisodeInfo? Parse(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        var name = Path.GetFileNameWithoutExtension(path);
        var dir = SafeDir(path);
        var folder = dir is null ? "" : Path.GetFileName(dir.TrimEnd('/', '\\'));
        int? folderSeason = SeasonOf(folder);
        string ShowFromFolders()
        {
            if (folderSeason is not null) { var parent = dir is null ? null : SafeDir(dir.TrimEnd('/', '\\')); return Clean(parent is null ? "" : Path.GetFileName(parent.TrimEnd('/', '\\'))); }
            return Clean(folder);
        }
        string ShowFrom(string before) { var s = Clean(before); return s.Length > 0 ? s : ShowFromFolders(); }
        var clean = Brackets.Replace(name, " ");

        if (SxxEyy.Match(clean) is { Success: true } m)
        {
            int? e2 = m.Groups["e2"].Success ? Int(m.Groups["e2"].Value) : null;
            return new EpisodeInfo(ShowFrom(clean[..m.Index]), Int(m.Groups["s"].Value), Int(m.Groups["e"].Value), e2, TitleFrom(clean[(m.Index + m.Length)..]));
        }
        if (NxNN.Match(clean) is { Success: true } x)
            return new EpisodeInfo(ShowFrom(clean[..x.Index]), Int(x.Groups["s"].Value), Int(x.Groups["e"].Value), null, TitleFrom(clean[(x.Index + x.Length)..]));
        if (EpisodeWord.Match(clean) is { Success: true } w && !(w.Value.Length <= 4 && w.Value.StartsWith('e') && w.Index > 0 && char.IsLetter(clean[w.Index - 1])))
        {
            // "Episode 2", "Ep.02", "E02": the season comes from a "Season N" folder (or is 1).
            return new EpisodeInfo(ShowFrom(clean[..w.Index]), folderSeason ?? 1, Int(w.Groups["e"].Value), null, TitleFrom(clean[(w.Index + w.Length)..]));
        }
        if (folderSeason is { } fs && LeadingNumber.Match(clean.Trim()) is { Success: true } n)
            return new EpisodeInfo(ShowFromFolders(), fs, Int(n.Groups["e"].Value), null, TitleFrom(clean.Trim()[n.Length..]));
        return null;
    }

    /// <summary>"Season 2", "Staffel 2", "S02" → 2.</summary>
    public static int? SeasonOf(string folderName)
    {
        var m = SeasonFolder.Match((folderName ?? "").Trim());
        return m.Success ? Int(m.Groups["s"].Value) : null;
    }

    /// <summary>A readable name from a release-style one: dots and underscores to spaces, no tags in brackets, no "1080p…".</summary>
    public static string Clean(string raw)
    {
        var s = Brackets.Replace(raw ?? "", " ");
        s = Regex.Replace(s, @"[._]+", " ");
        s = Junk.Replace(s, "");
        s = Regex.Replace(s, @"\(\s*\)", " ");
        s = Regex.Replace(s, @"\s+", " ").Trim(' ', '-', '–', '—', ',', '(', '#');
        return s;
    }

    /// <summary>For comparing show names: lower case letters and digits only, a trailing year and "the" ignored.</summary>
    public static string ShowKey(string show)
    {
        var s = YearTail.Replace(Clean(show), "").ToLowerInvariant();
        s = new string(s.Where(char.IsLetterOrDigit).ToArray());
        if (s.StartsWith("the", StringComparison.Ordinal) && s.Length > 6) s = s[3..];
        return s;
    }

    static string? TitleFrom(string after)
    {
        var t = Clean(after);
        return t.Length is > 0 and < 120 ? t : null;
    }

    static int Int(string s) => int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out var v) ? v : 0;

    static string? SafeDir(string path) { try { return Path.GetDirectoryName(path); } catch { return null; } }

    /// <summary>
    /// The folders where the next episode may be: this file's folder, and when it sits in a season folder, the
    /// other season folders next to it. (Listing them is the caller's job, off the UI thread.)
    /// </summary>
    public static IReadOnlyList<string> CandidateFolders(string path, Func<string, IEnumerable<string>> listDirs)
    {
        var dir = SafeDir(path);
        if (dir is null) return Array.Empty<string>();
        var list = new List<string> { dir };
        if (SeasonOf(Path.GetFileName(dir.TrimEnd('/', '\\'))) is not null && SafeDir(dir.TrimEnd('/', '\\')) is { } parent)
        {
            try { list.AddRange(listDirs(parent).Where(d => SeasonOf(Path.GetFileName(d.TrimEnd('/', '\\'))) is not null && !string.Equals(d.TrimEnd('/', '\\'), dir.TrimEnd('/', '\\'), StringComparison.OrdinalIgnoreCase))); }
            catch { }
        }
        return list;
    }

    /// <summary>
    /// The episode after <paramref name="current"/> among <paramref name="candidates"/>: same show (by name, or the
    /// same season-folder layout), the lowest season/episode after this one. Null when this isn't an episode or it's the last.
    /// </summary>
    public static string? NextEpisode(string current, IEnumerable<string> candidates)
    {
        if (Parse(current) is not { } cur) return null;
        var curKey = cur.ShowKey;
        string? best = null;
        (int s, int e) bestAt = (int.MaxValue, int.MaxValue);
        foreach (var c in candidates)
        {
            if (string.Equals(c, current, StringComparison.OrdinalIgnoreCase)) continue;
            if (Parse(c) is not { } ep) continue;
            if (!SameShow(cur, curKey, current, ep, c)) continue;
            bool after = ep.Season > cur.Season || (ep.Season == cur.Season && ep.Episode > cur.End);
            if (!after) continue;
            if (ep.Season < bestAt.s || (ep.Season == bestAt.s && ep.Episode < bestAt.e)) { best = c; bestAt = (ep.Season, ep.Episode); }
        }
        return best;
    }

    static bool SameShow(EpisodeInfo a, string aKey, string aPath, EpisodeInfo b, string bPath)
    {
        var bKey = b.ShowKey;
        if (aKey.Length > 0 && aKey == bKey) return true;
        // One name has the show and the other doesn't ("Show S01E01" next to "E02"): same folder counts.
        if ((aKey.Length == 0 || bKey.Length == 0) && string.Equals(SafeDir(aPath), SafeDir(bPath), StringComparison.OrdinalIgnoreCase)) return true;
        // Abbreviated or decorated names in the same folder ("Show US S01E01" / "Show S01E02").
        return aKey.Length >= 3 && bKey.Length >= 3 && (aKey.StartsWith(bKey, StringComparison.Ordinal) || bKey.StartsWith(aKey, StringComparison.Ordinal))
               && string.Equals(SafeDir(aPath), SafeDir(bPath), StringComparison.OrdinalIgnoreCase);
    }
}
