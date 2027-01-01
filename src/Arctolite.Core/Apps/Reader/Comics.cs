using System.Globalization;
using SharpCompress.Archives;

namespace Arctolite.Core.Apps.Reader;

// NO UI here: compiled into the tests.

/// <summary>"page2" before "page10": runs of digits compare as numbers, the rest ignoring case.</summary>
public sealed class NaturalComparer : IComparer<string>
{
    public static readonly NaturalComparer Instance = new();

    public int Compare(string? a, string? b)
    {
        if (ReferenceEquals(a, b)) return 0;
        if (a is null) return -1;
        if (b is null) return 1;
        int i = 0, j = 0;
        while (i < a.Length && j < b.Length)
        {
            if (char.IsDigit(a[i]) && char.IsDigit(b[j]))
            {
                int si = i, sj = j;
                while (i < a.Length && char.IsDigit(a[i])) i++;
                while (j < b.Length && char.IsDigit(b[j])) j++;
                var na = a[si..i].TrimStart('0');
                var nb = b[sj..j].TrimStart('0');
                if (na.Length != nb.Length) return na.Length.CompareTo(nb.Length);
                int c = string.CompareOrdinal(na, nb);
                if (c != 0) return c;
                // Same number: fewer leading zeros first ("1" before "01").
                c = (i - si).CompareTo(j - sj);
                if (c != 0) return c;
                continue;
            }
            int d = string.Compare(a[i].ToString(), b[j].ToString(), CultureInfo.InvariantCulture, CompareOptions.IgnoreCase);
            if (d != 0) return d;
            i++; j++;
        }
        int rest = (a.Length - i).CompareTo(b.Length - j);
        return rest != 0 ? rest : string.CompareOrdinal(a, b);
    }
}

/// <summary>How a comic page is fitted to the window: the whole page (screen), its width, its height, or one picture pixel per screen pixel.</summary>
public enum ComicFit { Page = 0, Width = 1, Height = 2, Actual = 3 }

/// <summary>The page arithmetic of the comic reader: spreads (two pages side by side) and fitting.</summary>
public static class ComicLayout
{
    /// <summary>
    /// The screens of a comic: one page each, or in two-page mode pairs, with the cover alone first (as printed) and
    /// a page that's already a double spread (wider than tall) alone. Each item is (first, second or -1).
    /// </summary>
    public static List<(int First, int Second)> Screens(int pageCount, bool twoPages, Func<int, bool>? isWide = null)
    {
        var list = new List<(int, int)>();
        if (pageCount <= 0) return list;
        if (!twoPages) { for (int i = 0; i < pageCount; i++) list.Add((i, -1)); return list; }
        list.Add((0, -1));
        int p = 1;
        while (p < pageCount)
        {
            if (isWide?.Invoke(p) == true || p + 1 >= pageCount || isWide?.Invoke(p + 1) == true) { list.Add((p, -1)); p++; continue; }
            list.Add((p, p + 1));
            p += 2;
        }
        return list;
    }

    /// <summary>The screen showing a page.</summary>
    public static int ScreenOf(IReadOnlyList<(int First, int Second)> screens, int page)
    {
        for (int i = 0; i < screens.Count; i++) if (screens[i].First == page || screens[i].Second == page) return i;
        return screens.Count == 0 ? 0 : page <= 0 ? 0 : screens.Count - 1;
    }

    /// <summary>Two pages side by side when the window is landscape (wider than tall by a margin).</summary>
    public static bool UseSpreads(double width, double height, int mode) => mode switch
    {
        1 => false,
        2 => true,
        _ => width > height * 1.15,
    };

    /// <summary>
    /// The size to draw content of (w × h) in a (vw × vh) window. For <see cref="ComicFit.Actual"/>, w × h are picture
    /// pixels and <paramref name="pixelsPerUnit"/> the screen's pixels per layout unit (the DPI scale).
    /// </summary>
    public static (double W, double H) Fit(double w, double h, double vw, double vh, ComicFit fit, double pixelsPerUnit = 1)
    {
        if (w <= 0 || h <= 0 || vw <= 0 || vh <= 0) return (0, 0);
        double k = fit switch
        {
            ComicFit.Width => vw / w,
            ComicFit.Height => vh / h,
            ComicFit.Actual => 1 / Math.Max(0.1, pixelsPerUnit),
            _ => Math.Min(vw / w, vh / h),
        };
        return (w * k, h * k);
    }
}

/// <summary>
/// A comic book archive: CBZ (zip), CBR (RAR), CB7 (7-Zip) or CBT (tar), read with SharpCompress. The pages are the
/// pictures inside, in natural order ("page2" before "page10"), skipping Mac resource forks and thumbnails folders.
/// One reader at a time (archives aren't thread-safe), so callers lock or use one per thread.
/// </summary>
public sealed class ComicArchive : IDisposable
{
    static readonly string[] ImageExtensions = { ".jpg", ".jpeg", ".png", ".gif", ".webp", ".bmp", ".tif", ".tiff", ".avif", ".jxl" };
    readonly IArchive _archive;
    readonly List<IArchiveEntry> _pages;
    readonly object _lock = new();

    public IReadOnlyList<string> Names { get; }
    public int PageCount => _pages.Count;

    public static bool IsImageName(string name)
    {
        var n = name.Replace('\\', '/');
        if (n.Contains("__MACOSX/", StringComparison.OrdinalIgnoreCase)) return false;
        var file = n[(n.LastIndexOf('/') + 1)..];
        if (file.StartsWith("._", StringComparison.Ordinal) || file.StartsWith('.')) return false;
        return ImageExtensions.Contains(Path.GetExtension(file).ToLowerInvariant());
    }

    /// <summary>The picture names in reading order.</summary>
    public static List<string> Order(IEnumerable<string> names) =>
        names.Where(IsImageName).OrderBy(n => n.Replace('\\', '/'), NaturalComparer.Instance).ToList();

    ComicArchive(IArchive archive)
    {
        _archive = archive;
        var entries = archive.Entries.Where(e => !e.IsDirectory && e.Key is not null && IsImageName(e.Key)).ToList();
        var order = Order(entries.Select(e => e.Key!));
        var byName = new Dictionary<string, IArchiveEntry>(StringComparer.Ordinal);
        foreach (var e in entries) byName.TryAdd(e.Key!, e);
        _pages = order.Select(n => byName[n]).ToList();
        Names = order;
        if (entries.Any(e => e.IsEncrypted)) throw new InvalidDataException("This comic is password-protected, so it can't be opened.");
    }

    public static ComicArchive Open(string path) => new(ArchiveFactory.OpenArchive(path));

    public static ComicArchive Open(Stream stream) => new(ArchiveFactory.OpenArchive(stream));

    /// <summary>A page's picture bytes (an error when it unpacks to more than <paramref name="max"/> bytes, whatever the archive says).</summary>
    public byte[] ReadPage(int index, long max = long.MaxValue)
    {
        lock (_lock)
        {
            using var s = _pages[index].OpenEntryStream();
            using var ms = new MemoryStream();
            s.CopyTo(new Counted(ms, max));
            return ms.ToArray();
        }
    }

    /// <summary>Counts what's written through it and stops at a limit: archives can lie about their sizes.</summary>
    sealed class Counted(Stream to, long max) : Stream
    {
        long _n;
        public override void Write(byte[] b, int o, int c) => Write(b.AsSpan(o, c));
        public override void Write(ReadOnlySpan<byte> b)
        {
            _n += b.Length;
            if (_n > max) throw new InvalidDataException("This comic holds far more than its pages would once it's unpacked, so it wasn't opened.");
            to.Write(b);
        }
        public override void Flush() => to.Flush();
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => _n;
        public override long Position { get => _n; set => throw new NotSupportedException(); }
        public override int Read(byte[] b, int o, int c) => throw new NotSupportedException();
        public override long Seek(long o, SeekOrigin w) => throw new NotSupportedException();
        public override void SetLength(long v) => throw new NotSupportedException();
    }

    public void Dispose() => _archive.Dispose();

    /// <summary>The name a page gets when unpacked: "p00012.jpg".</summary>
    public static string PageFile(int index, string name) => "p" + index.ToString("00000", CultureInfo.InvariantCulture) + Path.GetExtension(name).ToLowerInvariant();

    /// <summary>
    /// Unpacks every page into <paramref name="dir"/> in one pass (RAR and 7-Zip archives are often "solid": a page
    /// can only be reached by unpacking everything before it, so pages aren't read one at a time). Returns the files
    /// in reading order. No more than <paramref name="max"/> bytes are ever written.
    /// </summary>
    public static List<string> ExtractAll(string path, string dir, IProgress<double>? progress = null, CancellationToken ct = default, long max = long.MaxValue)
    {
        long left = max;
        Directory.CreateDirectory(dir);
        using var archive = ArchiveFactory.OpenArchive(path);
        var all = archive.Entries.Where(e => !e.IsDirectory && e.Key is not null).ToList();
        if (all.Any(e => e.IsEncrypted && IsImageName(e.Key!))) throw new InvalidDataException("This comic is password-protected, so it can't be opened.");
        var order = Order(all.Select(e => e.Key!));
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < order.Count; i++) index.TryAdd(order[i], i);
        var files = order.Select((n, i) => Path.Combine(dir, PageFile(i, n))).ToList();
        int done = 0;
        if (!archive.IsSolid && archive.Type != SharpCompress.Common.ArchiveType.SevenZip)
        {
            // Random access works: one entry at a time.
            foreach (var e in all)
            {
                ct.ThrowIfCancellationRequested();
                if (!index.TryGetValue(e.Key!, out var i)) continue;
                var tmp = files[i] + ".part";
                using (var src = e.OpenEntryStream()) using (var f = File.Create(tmp)) { var c = new Counted(f, left); src.CopyTo(c); left -= c.Length; }
                File.Move(tmp, files[i], true);
                progress?.Report(++done / (double)Math.Max(1, order.Count));
            }
            return files;
        }
        using var reader = archive.ExtractAllEntries();
        while (reader.MoveToNextEntry())
        {
            ct.ThrowIfCancellationRequested();
            var e = reader.Entry;
            if (e.IsDirectory || e.Key is null || !index.TryGetValue(e.Key, out var i)) continue;
            var target = files[i];
            var tmp = target + ".part";
            using (var f = File.Create(tmp)) { var c = new Counted(f, left); reader.WriteEntryTo(c); left -= c.Length; }
            File.Move(tmp, target, true);
            progress?.Report(++done / (double)Math.Max(1, order.Count));
        }
        return files;
    }
}
