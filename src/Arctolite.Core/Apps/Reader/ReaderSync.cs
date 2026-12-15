using System.Security.Cryptography;
using System.Text.Json;

namespace Arctolite.Core.Apps.Reader;

// NO UI here: compiled into the tests.

/// <summary>Where you are in a book, as synced: chapter and fraction (ePub, text), or page (PDF, comics).</summary>
public sealed class SyncPlace
{
    public int Chapter { get; set; }
    public double Fraction { get; set; }
    public int Page { get; set; }
    /// <summary>0 – 1 through the whole book (for "54%" in messages).</summary>
    public double Progress { get; set; }
    /// <summary>When it was there (UTC); the newest place wins.</summary>
    public DateTime Modified { get; set; }
    /// <summary>The PC it was read on ("Kitchen tablet").</summary>
    public string Device { get; set; } = "";

    public bool SameSpot(SyncPlace o) => Chapter == o.Chapter && Page == o.Page && Math.Abs(Fraction - o.Fraction) < 0.005;
}

/// <summary>One book's synced file: its place and its highlights (deleted ones as tombstones).</summary>
public sealed class SyncedBook
{
    public int Version { get; set; } = 1;
    public string Fingerprint { get; set; } = "";
    public string Title { get; set; } = "";
    public string Author { get; set; } = "";
    public SyncPlace? Place { get; set; }
    public List<BookAnnotation> Annotations { get; set; } = new();
}

/// <summary>
/// Reading progress and highlights synced through a folder (OneDrive by default, or any folder a sync service
/// mirrors). Each book has one small JSON file named by its fingerprint (a hash of its contents, so the same book
/// matches on every PC whatever its file name or folder). Merging is per item, newest wins: the place by its time,
/// each highlight by its id and last change (a deletion is a change too).
/// </summary>
public static class ReaderSync
{
    public const string FolderName = "Arctolite Reader Sync";
    /// <summary>Tombstones older than this are dropped (every device has long since seen them).</summary>
    public static readonly TimeSpan TombstoneAge = TimeSpan.FromDays(365);

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>The book's fingerprint: SHA-256 of its length, first and last megabyte (fast for big PDFs), 24 hex digits.</summary>
    public static string Fingerprint(Stream s)
    {
        const int chunk = 1 << 20;
        long length = s.Length;
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        sha.AppendData(BitConverter.GetBytes(length));
        var buf = new byte[chunk];
        s.Position = 0;
        int n = ReadFull(s, buf, (int)Math.Min(chunk, length));
        sha.AppendData(buf, 0, n);
        if (length > chunk)
        {
            s.Position = Math.Max(chunk, length - chunk);
            n = ReadFull(s, buf, (int)Math.Min(chunk, length - s.Position));
            sha.AppendData(buf, 0, n);
        }
        return Convert.ToHexString(sha.GetHashAndReset())[..24].ToLowerInvariant();
    }

    public static string Fingerprint(string path)
    {
        using var f = File.OpenRead(path);
        return Fingerprint(f);
    }

    static int ReadFull(Stream s, byte[] buf, int count)
    {
        int total = 0;
        while (total < count) { int r = s.Read(buf, total, count - total); if (r <= 0) break; total += r; }
        return total;
    }

    /// <summary>The suggested folder: inside OneDrive when it's set up on this PC, otherwise null.</summary>
    public static string? DefaultFolder(Func<string, string?> env, Func<string, bool>? exists = null)
    {
        exists ??= Directory.Exists;
        foreach (var v in new[] { "OneDrive", "OneDriveConsumer", "OneDriveCommercial" })
            if (env(v) is { Length: > 0 } od && exists(od)) return Path.Combine(od, FolderName);
        return null;
    }

    public static string FileFor(string folder, string fingerprint) => Path.Combine(folder, fingerprint + ".json");

    /// <summary>Two copies made one: the newer place, and for each highlight the newer version.</summary>
    public static SyncedBook Merge(SyncedBook a, SyncedBook b, DateTime? now = null)
    {
        var m = new SyncedBook
        {
            Fingerprint = a.Fingerprint.Length > 0 ? a.Fingerprint : b.Fingerprint,
            Title = a.Title.Length > 0 ? a.Title : b.Title,
            Author = a.Author.Length > 0 ? a.Author : b.Author,
            Place = Newer(a.Place, b.Place),
        };
        var byId = new Dictionary<string, BookAnnotation>(StringComparer.Ordinal);
        foreach (var x in a.Annotations.Concat(b.Annotations))
        {
            if (x.Id.Length == 0) continue;
            if (!byId.TryGetValue(x.Id, out var have) || x.Modified > have.Modified || (x.Modified == have.Modified && x.Deleted && !have.Deleted))
                byId[x.Id] = x;
        }
        var cutoff = (now ?? DateTime.UtcNow) - TombstoneAge;
        m.Annotations = byId.Values.Where(x => !(x.Deleted && x.Modified < cutoff)).Select(x => x.Clone())
            .OrderBy(x => x.Created).ThenBy(x => x.Id, StringComparer.Ordinal).ToList();
        return m;
    }

    static SyncPlace? Newer(SyncPlace? a, SyncPlace? b) => a is null ? b : b is null ? a : b.Modified > a.Modified ? b : a;

    /// <summary>True when the two hold the same things (nothing to write).</summary>
    public static bool Same(SyncedBook a, SyncedBook b) =>
        JsonSerializer.Serialize(Normal(a)) == JsonSerializer.Serialize(Normal(b));

    static object Normal(SyncedBook s) => new
    {
        s.Place?.Chapter, s.Place?.Fraction, s.Place?.Page, s.Place?.Modified,
        A = s.Annotations.OrderBy(x => x.Id, StringComparer.Ordinal).Select(x => new { x.Id, x.Modified, x.Deleted }),
    };

    /// <summary>
    /// Puts merged highlights back into this PC's list in place (so open menus and the page keep the same objects):
    /// newer versions are copied over, new ones added, expired tombstones removed. True when anything changed.
    /// </summary>
    public static bool ApplyTo(List<BookAnnotation> local, IEnumerable<BookAnnotation> merged)
    {
        bool changed = false;
        var byId = local.Where(x => x.Id.Length > 0).GroupBy(x => x.Id).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var keep = new HashSet<string>(StringComparer.Ordinal);
        foreach (var m in merged)
        {
            keep.Add(m.Id);
            if (!byId.TryGetValue(m.Id, out var l)) { local.Add(m.Clone()); changed = true; continue; }
            if (m.Modified > l.Modified || (m.Modified == l.Modified && m.Deleted != l.Deleted && m.Deleted))
            {
                l.Quote = m.Quote; l.Prefix = m.Prefix; l.Suffix = m.Suffix; l.Offset = m.Offset;
                l.Chapter = m.Chapter; l.ChapterHref = m.ChapterHref; l.Page = m.Page; l.Rects = m.Clone().Rects;
                l.Color = m.Color; l.Note = m.Note; l.Label = m.Label; l.Created = m.Created; l.Modified = m.Modified; l.Deleted = m.Deleted;
                changed = true;
            }
        }
        // Tombstones the merge dropped (too old) go here too.
        if (local.RemoveAll(x => x.Deleted && !keep.Contains(x.Id)) > 0) changed = true;
        return changed;
    }

    public static SyncedBook? Load(string file)
    {
        try
        {
            if (!File.Exists(file)) return null;
            return JsonSerializer.Deserialize<SyncedBook>(File.ReadAllText(file));
        }
        catch { return null; } // half-synced or damaged: treated as missing, rewritten from this PC
    }

    /// <summary>Writes through a temporary file, so a sync service never picks up half a file.</summary>
    public static void Save(string file, SyncedBook book)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var tmp = file + ".tmp-" + Environment.ProcessId;
        File.WriteAllText(tmp, JsonSerializer.Serialize(book, Json));
        File.Move(tmp, file, true);
    }

    /// <summary>
    /// Reads the folder's copy, merges this PC's into it and writes the result when it differs. Returns the merged
    /// book (to put back on this PC) and whether the place came from elsewhere.
    /// </summary>
    public static (SyncedBook Merged, bool PlaceFromElsewhere) Sync(string folder, SyncedBook local, DateTime? now = null)
    {
        var file = FileFor(folder, local.Fingerprint);
        var remote = Load(file);
        var merged = remote is null ? Merge(local, new SyncedBook(), now) : Merge(local, remote, now);
        if (remote is null || !Same(merged, remote)) Save(file, merged);
        bool fromElsewhere = merged.Place is not null && local.Place is not null && merged.Place.Modified > local.Place.Modified && !merged.Place.SameSpot(local.Place)
                             || merged.Place is not null && local.Place is null;
        return (merged, fromElsewhere);
    }
}
