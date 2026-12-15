using System.Collections.Concurrent;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace Arctolite.Services;

/// <summary>
/// Live Photos and motion photos: the few seconds of video that go with a picture.
///  • iPhone: a .MOV (or .MP4) with the same name next to the HEIC or JPG (how Photos and iCloud export them).
///  • Google Pixel and Samsung "motion photos": the MP4 is stored inside the JPG/HEIC, after the picture. Its place is
///    written in the picture's XMP (GCamera:MicroVideoOffset, or a Container item with Semantic="MotionPhoto"); older
///    Samsung phones mark it with "MotionPhoto_Data" instead.
/// </summary>
public static class MotionPhoto
{
    static readonly string[] PairedExtensions = { ".mov", ".MOV", ".mp4", ".MP4" };
    /// <summary>Already looked at (the grid asks again for every cell it draws).</summary>
    public static bool Known(string path, out bool live)
    {
        if (EmbeddedCache.TryGetValue(path, out var v)) { live = v > 0; return true; }
        live = false;
        return false;
    }

    static readonly ConcurrentDictionary<string, byte> DeepDone = new(StringComparer.OrdinalIgnoreCase);
    static readonly ConcurrentDictionary<string, long> EmbeddedCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Picture types that can be a Live Photo or a motion photo.</summary>
    public static bool CanHaveMotion(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".jpg" or ".jpeg" or ".heic" or ".heif";

    /// <summary>The iPhone-style video next to the picture (same name), or null.</summary>
    public static string? PairedVideo(string path)
    {
        if (!CanHaveMotion(path)) return null;
        var stem = Path.Combine(Path.GetDirectoryName(path) ?? "", Path.GetFileNameWithoutExtension(path));
        foreach (var ext in PairedExtensions)
        {
            var v = stem + ext;
            if (File.Exists(v)) return v;
        }
        return null;
    }

    /// <summary>Where the MP4 inside a motion photo starts (0 when there's none).</summary>
    /// <param name="deepSearch">Also look through the whole file (older Samsung phones): for the viewer, not the grid.</param>
    public static long EmbeddedOffset(string path, bool deepSearch = false)
    {
        if (!CanHaveMotion(path)) return 0;
        if (EmbeddedCache.TryGetValue(path, out var cached) && (cached > 0 || !deepSearch || DeepDone.ContainsKey(path))) return cached;
        long found = 0;
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16);
            long len = fs.Length;
            // The XMP sits in the first few kilobytes of a JPG; a HEIC's can be a little further in.
            var head = new byte[(int)Math.Min(len, deepSearch ? 1024 * 1024 : 192 * 1024)];
            int n = ReadFully(fs, head);
            found = OffsetFromXmp(head.AsSpan(0, n), len);
            if (found > 0) found = Verify(fs, found);
            if (found == 0 && deepSearch)
            {
                // Older Samsung phones: no XMP, just a marker before the video near the end of the file.
                long from = Math.Max(0, len - 16L * 1024 * 1024);
                fs.Position = from;
                var tail = new byte[(int)(len - from)];
                int t = ReadFully(fs, tail);
                long at = SamsungMarker(tail.AsSpan(0, t));
                if (at > 0) found = Verify(fs, from + at);
            }
        }
        catch { found = 0; }
        EmbeddedCache[path] = found;
        if (deepSearch) DeepDone[path] = 0;
        return found;
    }

    static int ReadFully(Stream s, byte[] buffer)
    {
        int total = 0, r;
        while (total < buffer.Length && (r = s.Read(buffer, total, buffer.Length - total)) > 0) total += r;
        return total;
    }

    /// <summary>The MP4 starts with a box whose type is "ftyp" (4 bytes in). Nudged a little if the numbers were off by padding.</summary>
    static long Verify(FileStream fs, long offset)
    {
        if (offset <= 0 || offset >= fs.Length - 16) return 0;
        long start = Math.Max(0, offset - 64);
        var buf = new byte[160];
        fs.Position = start;
        int n = ReadFully(fs, buf);
        int at = IndexOf(buf.AsSpan(0, n), "ftyp"u8);
        return at >= 4 ? start + at - 4 : 0;
    }

    static readonly Regex MicroVideoOffset = new(@"MicroVideoOffset\s*=\s*""(\d+)""|<GCamera:MicroVideoOffset>(\d+)<", RegexOptions.Compiled);
    static readonly Regex ContainerItem = new(@"<Container:Item\b[^>]*>", RegexOptions.Compiled | RegexOptions.Singleline);
    static readonly Regex Attr = new(@"Item:(\w+)\s*=\s*""([^""]*)""", RegexOptions.Compiled);

    /// <summary>
    /// The video's offset from the XMP in the start of the file: Google's Camera:MotionPhoto container (the last
    /// item, with Semantic="MotionPhoto", is the video and ends the file) or the older GCamera:MicroVideoOffset (bytes
    /// from the end). 0 when there's none.
    /// </summary>
    public static long OffsetFromXmp(ReadOnlySpan<byte> head, long fileLength)
    {
        if (fileLength <= 0) return 0;
        var text = Encoding.Latin1.GetString(head);
        if (!text.Contains("MicroVideo", StringComparison.Ordinal) && !text.Contains("MotionPhoto", StringComparison.Ordinal)) return 0;
        foreach (Match item in ContainerItem.Matches(text))
        {
            string? semantic = null, length = null;
            foreach (Match a in Attr.Matches(item.Value))
            {
                if (a.Groups[1].Value == "Semantic") semantic = a.Groups[2].Value;
                else if (a.Groups[1].Value == "Length") length = a.Groups[2].Value;
            }
            if (semantic == "MotionPhoto" && long.TryParse(length, out var l) && l > 0 && l < fileLength) return fileLength - l;
        }
        var m = MicroVideoOffset.Match(text);
        if (m.Success)
        {
            var v = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
            if (long.TryParse(v, out var off) && off > 0 && off < fileLength) return fileLength - off;
        }
        return 0;
    }

    /// <summary>The position just after Samsung's "MotionPhoto_Data" marker, or 0.</summary>
    public static long SamsungMarker(ReadOnlySpan<byte> data)
    {
        int at = data.LastIndexOf("MotionPhoto_Data"u8);
        return at >= 0 ? at + 16 : 0;
    }

    static int IndexOf(ReadOnlySpan<byte> data, ReadOnlySpan<byte> what) => data.IndexOf(what);

    /// <summary>
    /// A playable video file for the picture's motion: the paired video, or the embedded MP4 copied out to a
    /// temporary file (kept until the files are cleaned up). Null when the picture has no motion.
    /// </summary>
    public static string? VideoFor(string path)
    {
        if (PairedVideo(path) is { } paired) return paired;
        long offset = EmbeddedOffset(path, deepSearch: true);
        if (offset <= 0) return null;
        try
        {
            var fi = new FileInfo(path);
            var dir = Path.Combine(Path.GetTempPath(), "ArctolitePhotos", "Motion");
            Directory.CreateDirectory(dir);
            var key = $"{fi.FullName.ToLowerInvariant()}|{fi.Length}|{fi.LastWriteTimeUtc.Ticks}";
            var name = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(Encoding.UTF8.GetBytes(key)))[..20] + ".mp4";
            var dest = Path.Combine(dir, name);
            if (File.Exists(dest) && new FileInfo(dest).Length == fi.Length - offset) return dest;
            using (var src = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var outFs = File.Create(dest + ".tmp"))
            {
                src.Position = offset;
                src.CopyTo(outFs);
            }
            File.Move(dest + ".tmp", dest, true);
            return dest;
        }
        catch { return null; }
    }
}
