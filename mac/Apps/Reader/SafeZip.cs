using System.IO.Compression;

namespace Arctolite.UI.Apps.Reader;

/// <summary>
/// Books come from anywhere: a zip may lie about its sizes, hold thousands of times more than it seems to, or name files
/// "../../somewhere". Everything unpacked is counted while it's unpacked, and nothing lands outside its own folder.
/// </summary>
public static class SafeZip
{
    /// <summary>The most a book may hold once unpacked, how many files, and the most in one file.</summary>
    public const long MaxTotal = 4L << 30, MaxFile = 1L << 30; public const int MaxEntries = 50_000;
    /// <summary>A book bigger than this unpacked must not be more than a hundred times its file (pictures and text never are).</summary>
    const long RatioFrom = 200L << 20; const int MaxRatio = 100;
    const string Bomb = "This file holds far more than a book would once it's unpacked, so it wasn't opened.";

    /// <summary>Looks at what the zip says about itself, before anything is unpacked.</summary>
    public static void Check(ZipArchive zip, long fileSize)
    {
        if (zip.Entries.Count > MaxEntries) throw new InvalidDataException(Bomb);
        long total = 0; foreach (var e in zip.Entries) { if (e.Length < 0 || e.Length > MaxFile) throw new InvalidDataException(Bomb); total += e.Length; }
        if (total > MaxTotal || total > RatioFrom && total / Math.Max(1, fileSize) > MaxRatio) throw new InvalidDataException(Bomb);
    }

    /// <summary>One file out of a zip, or an error when it's bigger than <paramref name="max"/> (whatever the zip says).</summary>
    public static byte[] Read(ZipArchiveEntry e, long max)
    {
        using var s = e.Open(); using var m = new MemoryStream(); Copy(s, m, max); return m.ToArray();
    }

    static long Copy(Stream from, Stream to, long max)
    {
        var buffer = new byte[128 << 10]; long n = 0; int r;
        while ((r = from.Read(buffer)) > 0) { n += r; if (n > max) throw new InvalidDataException(Bomb); to.Write(buffer, 0, r); }
        return n;
    }

    /// <summary>Unpacks a zip into <paramref name="dir"/>. Files that would land outside it are left out; so are links.</summary>
    public static void Extract(string path, string dir)
    {
        long size = new FileInfo(path).Length, left = Math.Min(MaxTotal, Math.Max(RatioFrom, size * MaxRatio)); using var zip = ZipFile.OpenRead(path); Check(zip, size);
        foreach (var e in zip.Entries)
        {
            if (e.FullName.EndsWith('/') || (e.ExternalAttributes >> 16 & 0xF000) == 0xA000 || Inside(dir, e.FullName) is not { } target) continue;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                using var s = e.Open(); using var f = File.Create(target); left -= Copy(s, f, Math.Min(left, MaxFile));
            }
            // One damaged picture (or two files whose names only differ in capitals) doesn't cost the whole book.
            catch (Exception x) when (x is IOException or NotSupportedException or UnauthorizedAccessException && x is not InvalidDataException) { Log.Info("Reader unpack: " + x.GetType().Name); }
            catch (InvalidDataException x) when (x.Message != Bomb) { Log.Info("Reader unpack: damaged file"); }
        }
    }

    /// <summary>Where a file named inside a book goes, or null when that's outside <paramref name="dir"/>.</summary>
    public static string? Inside(string dir, string name)
    {
        if (name.Length == 0 || name.Contains('\0') || name.Length > 900) return null;
        try { var root = Path.GetFullPath(dir) + Path.DirectorySeparatorChar; var t = Path.GetFullPath(Path.Combine(dir, name.Replace('\\', '/').TrimStart('/'))); return t.StartsWith(root, StringComparison.Ordinal) && t.Length > root.Length ? t : null; }
        catch (Exception x) when (x is ArgumentException or PathTooLongException) { return null; }
    }
}
