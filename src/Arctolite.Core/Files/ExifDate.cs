using System.Globalization;

namespace Arctolite.Core.Files;

/// <summary>
/// Reads a photo's "date taken" (EXIF DateTimeOriginal, else the picture's DateTime) without decoding the image:
/// JPEG (the APP1 Exif block) and TIFF-based files (TIFF, DNG and most camera RAW: CR2, NEF, ARW, ORF, PEF, SRW).
/// Reads at most the first 256 KB. Null when there's no date or the file isn't one of these.
/// </summary>
public static class ExifDate
{
    const int MaxRead = 256 * 1024;

    public static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".jfif", ".jpe", ".tif", ".tiff", ".dng", ".cr2", ".nef", ".nrw", ".arw", ".srf", ".sr2", ".orf", ".pef", ".srw", ".3fr", ".erf", ".kdc", ".mos",
    };

    public static DateTime? TryRead(string path)
    {
        if (!Extensions.Contains(Path.GetExtension(path))) return null;
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 16 * 1024);
            var buf = new byte[(int)Math.Min(fs.Length, MaxRead)];
            int n = fs.ReadAtLeast(buf, buf.Length, throwOnEndOfStream: false);
            return TryRead(buf.AsSpan(0, n));
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    /// <summary>The date taken from the start of a JPEG or TIFF file's bytes.</summary>
    public static DateTime? TryRead(ReadOnlySpan<byte> b)
    {
        if (b.Length < 8) return null;
        if (b[0] == 0xFF && b[1] == 0xD8) return FromJpeg(b);
        if (b[0] == 'I' && b[1] == 'I' || b[0] == 'M' && b[1] == 'M') return FromTiff(b);
        return null;
    }

    static DateTime? FromJpeg(ReadOnlySpan<byte> b)
    {
        int i = 2;
        while (i + 4 <= b.Length)
        {
            if (b[i] != 0xFF) return null;
            byte marker = b[i + 1];
            if (marker == 0xFF) { i++; continue; } // padding
            if (marker is 0xD9 or 0xDA) return null; // end of image / start of the picture data: no Exif before it
            int len = b[i + 2] << 8 | b[i + 3];
            if (len < 2) return null;
            int start = i + 4, end = Math.Min(b.Length, i + 2 + len);
            if (marker == 0xE1 && end - start > 6 && b[start] == 'E' && b[start + 1] == 'x' && b[start + 2] == 'i' && b[start + 3] == 'f' && b[start + 4] == 0)
                return FromTiff(b[(start + 6)..end]);
            i += 2 + len;
        }
        return null;
    }

    static DateTime? FromTiff(ReadOnlySpan<byte> t)
    {
        if (t.Length < 8) return null;
        bool le = t[0] == 'I';
        if (!le && t[0] != 'M') return null;
        if (U16(t, 2, le) != 42) return null;
        long ifd0 = U32(t, 4, le);
        DateTime? fallback = null;
        long exifIfd = -1;
        foreach (var (tag, type, count, valueAt) in Entries(t, ifd0, le))
        {
            if (tag == 0x0132 && type == 2) fallback ??= Parse(t, valueAt, count, le);
            if (tag == 0x8769) exifIfd = U32(t, valueAt, le);
        }
        if (exifIfd > 0)
            foreach (var (tag, type, count, valueAt) in Entries(t, exifIfd, le))
                if ((tag == 0x9003 || tag == 0x9004) && type == 2 && Parse(t, valueAt, count, le) is { } d) return d;
        return fallback;
    }

    /// <summary>The entries of an IFD: tag, type, count and where the value (or its offset) is.</summary>
    static List<(int tag, int type, long count, int valueAt)> Entries(ReadOnlySpan<byte> t, long at, bool le)
    {
        var list = new List<(int, int, long, int)>();
        if (at < 8 || at + 2 > t.Length) return list;
        int n = U16(t, (int)at, le);
        for (int k = 0; k < n && k < 512; k++)
        {
            int e = (int)at + 2 + k * 12;
            if (e + 12 > t.Length) break;
            list.Add((U16(t, e, le), U16(t, e + 2, le), U32(t, e + 4, le), e + 8));
        }
        return list;
    }

    /// <summary>An ASCII "YYYY:MM:DD HH:MM:SS" value (inline when 4 bytes or less, else at an offset).</summary>
    static DateTime? Parse(ReadOnlySpan<byte> t, int valueAt, long count, bool le)
    {
        if (count < 19 || count > 64) return null;
        long off = U32(t, valueAt, le);
        if (off < 0 || off + 19 > t.Length) return null;
        var s = System.Text.Encoding.ASCII.GetString(t.Slice((int)off, 19));
        return DateTime.TryParseExact(s, "yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) && d.Year > 1900 ? d : null;
    }

    static int U16(ReadOnlySpan<byte> b, int i, bool le) => i + 2 > b.Length ? 0 : le ? b[i] | b[i + 1] << 8 : b[i] << 8 | b[i + 1];
    static long U32(ReadOnlySpan<byte> b, int i, bool le) => i + 4 > b.Length ? 0 : le ? (uint)(b[i] | b[i + 1] << 8 | b[i + 2] << 16 | b[i + 3] << 24) : (uint)(b[i] << 24 | b[i + 1] << 16 | b[i + 2] << 8 | b[i + 3]);
}
