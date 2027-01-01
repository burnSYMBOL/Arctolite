using System.Collections.Concurrent;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Music;

/// <summary>What you think of a song and how often you heard it. Kept by Arctolite Music (songs.json); the song's file isn't touched.</summary>
public sealed class Note
{
    public bool Favourite { get; set; }
    /// <summary>0 (none) to 5.</summary>
    public int Stars { get; set; }
    public int Plays { get; set; }
    public DateTime? Last { get; set; }
    /// <summary>How loud it is (LUFS), once measured, and the file size it was measured at.</summary>
    public double? Loud { get; set; }
    public long LoudFor { get; set; }
    internal bool Empty => !Favourite && Stars == 0 && Plays == 0 && Last is null && Loud is null;
}

public sealed class SongNotes
{
    internal sealed class Book { public Dictionary<string, Note> Songs { get; set; } = new(); }
    readonly ArctoliteAppInfo _app; readonly ConcurrentDictionary<string, Note> _all; static readonly Note None = new();
    public SongNotes(ArctoliteAppInfo app) { _app = app; _all = new(AppHost.Load<Book>(app, "songs.json").Songs.Where(n => n.Value is not null).DistinctBy(n => n.Key.ToUpperInvariant()), StringComparer.OrdinalIgnoreCase); }
    /// <summary>What's noted (never null; don't change it: see <see cref="Edit"/>).</summary>
    public Note Of(string path) => _all.GetValueOrDefault(Words.Key(path)) ?? None;
    public void Edit(string path, Action<Note> change) { var n = _all.GetOrAdd(Words.Key(path), _ => new()); lock (n) change(n); }
    public void Save() { try { AppHost.Save(_app, new Book { Songs = _all.Where(n => !n.Value.Empty).ToDictionary(n => n.Key, n => n.Value) }, "songs.json"); } catch (InvalidOperationException) { } }

    /// <summary>
    /// Songs that were moved or renamed: the same title, artist and length turn up at one new place while the old file is
    /// gone. Returns old path → new path, and takes the notes along.
    /// </summary>
    public Dictionary<string, string> Follow(IReadOnlyList<Track> before, IReadOnlyList<Track> now)
    {
        static string Id(Track t) => Words.Fold(t.Title + "\n" + t.ShownArtist + "\n" + t.Album) + "\n" + t.DurationMs / 200; var old = before.Select(t => Words.Key(t.Path)).ToHashSet(StringComparer.OrdinalIgnoreCase); var have = now.Select(t => Words.Key(t.Path)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var fresh = now.Where(t => !old.Contains(Words.Key(t.Path))).GroupBy(Id).Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.First().Path); var moved = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); if (fresh.Count == 0) return moved;
        foreach (var g in before.Where(t => !have.Contains(Words.Key(t.Path)) && !Cue.Exists(t.Path)).GroupBy(Id).Where(g => g.Count() == 1)) if (fresh.TryGetValue(g.Key, out var to)) { var from = Words.Key(g.First().Path); moved[from] = to; if (_all.TryRemove(from, out var n)) _all[Words.Key(to)] = n; }
        return moved;
    }
}

// ───────── playlists that fill themselves ─────────

public enum SmartField { Title, Artist, Album, Genre, Year, Plays, Stars, Favourite, Added, Played, Minutes, Kind, Composer, Comment }
public enum SmartTest { Contains, ContainsNot, Is, IsNot, More, Less, InDays, NotInDays }
public enum SmartOrder { Title, Artist, Album, NewestAdded, LastPlayed, MostPlayed, BestRated, Random, LeastPlayed }

public sealed class SmartRule { public SmartField Field { get; set; } public SmartTest Test { get; set; } public string Value { get; set; } = ""; }
/// <summary>The rules of a smart playlist.</summary>
public sealed class SmartRules
{
    public bool Any { get; set; }
    public List<SmartRule> Rules { get; set; } = new();
    public SmartOrder Order { get; set; }
    /// <summary>At most so many songs (0: all).</summary>
    public int Limit { get; set; }

    public static bool IsText(SmartField f) => f is SmartField.Title or SmartField.Artist or SmartField.Album or SmartField.Genre or SmartField.Kind or SmartField.Composer or SmartField.Comment; public static bool IsDate(SmartField f) => f is SmartField.Added or SmartField.Played;
    public static SmartTest[] Tests(SmartField f) => IsText(f) ? [SmartTest.Contains, SmartTest.ContainsNot, SmartTest.Is, SmartTest.IsNot] : IsDate(f) ? [SmartTest.InDays, SmartTest.NotInDays] : f == SmartField.Favourite ? [SmartTest.Is, SmartTest.IsNot] : [SmartTest.Is, SmartTest.More, SmartTest.Less, SmartTest.IsNot];
    static bool Fits(SmartRule r, Track t, Note n)
    {
        if (IsText(r.Field)) { var have = Words.Fold(r.Field switch { SmartField.Title => t.Title, SmartField.Artist => t.Artist + "\n" + t.AlbumArtist, SmartField.Album => t.Album, SmartField.Genre => t.Genre, SmartField.Composer => t.Composer, SmartField.Comment => t.Comment, _ => Kind(t.Path) }); var want = Words.Fold(r.Value.Trim()); return r.Test switch { SmartTest.Contains => have.Contains(want), SmartTest.ContainsNot => !have.Contains(want), SmartTest.IsNot => !have.Split('\n').Contains(want), _ => have.Split('\n').Contains(want) }; }
        if (r.Field == SmartField.Favourite) return n.Favourite == (r.Test != SmartTest.IsNot);
        if (!double.TryParse(r.Value.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v)) return false;
        if (IsDate(r.Field)) { var at = r.Field == SmartField.Added ? t.Added : n.Last; bool within = at is { } d && DateTime.Now - d < TimeSpan.FromDays(Math.Clamp(v, 0, 36500)); return within == (r.Test == SmartTest.InDays); }
        double x = r.Field switch { SmartField.Year => t.Year, SmartField.Plays => n.Plays, SmartField.Stars => n.Stars, _ => t.DurationMs / 60000.0 }; return r.Test switch { SmartTest.More => x > v, SmartTest.Less => x < v, SmartTest.IsNot => Math.Abs(x - v) > 0.001, _ => r.Field == SmartField.Minutes ? Math.Floor(x) == v : Math.Abs(x - v) < 0.001 };
    }
    public static string Kind(string path) => Path.GetExtension(path).TrimStart('.').ToUpperInvariant() switch { "M4A" or "MP4" => "AAC or Apple Lossless", "AIF" or "AIFC" => "AIFF", "OGA" => "OGG", "WV" => "WavPack", "APE" => "Monkey's Audio", var k => k };

    public List<Track> Songs(MusicLibrary l, SongNotes notes)
    {
        var all = l.ByTitle.Where(t => { if (Rules.Count == 0) return true; var n = notes.Of(t.Path); return Any ? Rules.Any(r => Fits(r, t, n)) : Rules.All(r => Fits(r, t, n)); });
        all = Order switch
        {
            SmartOrder.Artist => all.OrderBy(t => Words.Sort(t.ShownArtist), StringComparer.Ordinal).ThenBy(t => Words.Sort(t.Album), StringComparer.Ordinal).ThenBy(t => t.Disc).ThenBy(t => t.Number), SmartOrder.Album => all.OrderBy(t => Words.Sort(t.Album), StringComparer.Ordinal).ThenBy(t => t.Disc).ThenBy(t => t.Number), SmartOrder.NewestAdded => all.OrderByDescending(t => t.Added), SmartOrder.LastPlayed => all.OrderByDescending(t => notes.Of(t.Path).Last ?? default),
            SmartOrder.MostPlayed => all.OrderByDescending(t => notes.Of(t.Path).Plays), SmartOrder.LeastPlayed => all.OrderBy(t => notes.Of(t.Path).Plays), SmartOrder.BestRated => all.OrderByDescending(t => notes.Of(t.Path).Stars), SmartOrder.Random => all.OrderBy(t => HashCode.Combine(t.Path, DateTime.Today)), _ => all,
        };
        return (Limit > 0 ? all.Take(Limit) : all).ToList();
    }

    /// <summary>Always there, at the top of Playlists.</summary>
    public static readonly (string Name, string Glyph, SmartRules Rules, string Empty)[] Ready =
    [
        ("Favourites", "sf:heart", new() { Rules = [new() { Field = SmartField.Favourite, Test = SmartTest.Is }], Order = SmartOrder.Artist }, "No favourites yet. Click the heart in a song's “…” menu or on the Now Playing page."),
        ("Recently Played", "sf:clock.arrow.circlepath", new() { Rules = [new() { Field = SmartField.Played, Test = SmartTest.InDays, Value = "90" }], Order = SmartOrder.LastPlayed, Limit = 200 }, "Songs appear here once you've heard at least half of them."),
        ("Recently Added", "sf:calendar.badge.plus", new() { Rules = [new() { Field = SmartField.Added, Test = SmartTest.InDays, Value = "90" }], Order = SmartOrder.NewestAdded, Limit = 500 }, "Nothing new in the last 90 days."),
        ("Most Played", "sf:chart.bar", new() { Rules = [new() { Field = SmartField.Plays, Test = SmartTest.More, Value = "0" }], Order = SmartOrder.MostPlayed, Limit = 100 }, "The songs you hear most appear here."),
        ("Top Rated", "sf:star", new() { Rules = [new() { Field = SmartField.Stars, Test = SmartTest.More, Value = "3" }], Order = SmartOrder.BestRated }, "Songs you give four or five stars appear here."),
    ];
}
