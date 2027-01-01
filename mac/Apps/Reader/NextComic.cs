using System.Text.RegularExpressions;
using Arctolite.Core.Apps.Reader;
namespace Arctolite.UI.Apps.Reader;

/// <summary>Which comic comes after one: the next number of its series (beside it or on the shelf), else the next one in its folder.</summary>
static class NextComic
{
    /// <summary>"Saga #012 (2013)" → ("saga", 12). Without a number the whole name is the series, and there's no next number.</summary>
    public static (string Series, double? Number) Of(string file)
    {
        var name = Regex.Replace(Path.GetFileNameWithoutExtension(file).Replace('_', ' '), @"\([^)]*\)|\[[^\]]*\]", " "); var all = Regex.Matches(name, @"\d+(\.\d+)?"); string Plain(string s) => Regex.Replace(Regex.Replace(s.ToLowerInvariant(), @"[\s#.,\-–—:]+", " ").Trim(), @" ?\b(v|vol|volume|no|nr|issue|ch|chapter|book|part|band|tome)$", "").Trim();
        if (all.Count == 0) return (Plain(name), null); var m = all[^1]; return (Plain(name[..m.Index]), double.TryParse(m.Value, System.Globalization.CultureInfo.InvariantCulture, out double n) ? n : null);
    }
    /// <summary>The path of the next one; null when this is the last. Looks into the folder, so call it in the background.</summary>
    public static (string Path, bool Series)? After(string file, IEnumerable<string> shelf)
    {
        List<string> beside; try { beside = Path.GetDirectoryName(file) is { } dir ? Directory.EnumerateFiles(dir).Where(f => !Path.GetFileName(f).StartsWith('.') && ReaderLibrary.KindOf(f) == BookKind.Comic).ToList() : []; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { beside = []; }
        var (series, number) = Of(file); if (number is { } n && beside.Concat(shelf.Where(File.Exists)).Select(f => (f, o: Of(f))).Where(x => x.o.Series == series && x.o.Number > n).OrderBy(x => x.o.Number).ThenBy(x => x.f, StringComparer.OrdinalIgnoreCase).Select(x => x.f).FirstOrDefault() is { } next) return (next, true);
        var mine = Path.GetFileName(file); var then = beside.Where(f => NaturalComparer.Instance.Compare(Path.GetFileName(f), mine) > 0).OrderBy(f => Path.GetFileName(f), NaturalComparer.Instance).FirstOrDefault(); return then is null ? null : (then, false);
    }
}
