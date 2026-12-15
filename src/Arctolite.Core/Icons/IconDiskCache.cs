using System.Security.Cryptography;
using System.Text;
using Arctolite.Core.Imaging;

namespace Arctolite.Core.Icons;

/// <summary>
/// 3.18 memory: the app-icon disk cache (PNG files in the local data folder's IconCache). An extracted icon (exe, lnk,
/// Store app, styled) is saved once at 256 px; the sizes Home actually shows are saved beside it, keyed by the source
/// identity (path + its last-write time + style, see IconService) + pixel size + DPI, so Home decodes a small PNG
/// instead of a 256 px one and a changed exe gets a new key (re-extracted). The folder is kept under
/// <see cref="MaxBytes"/> by evicting the least recently used files.
/// </summary>
public static class IconDiskCache
{
    /// <summary>The folder's budget; cleanup trims to <see cref="TargetBytes"/> (hysteresis, so it doesn't run every time).</summary>
    public const long MaxBytes = 64L * 1024 * 1024;
    public const long TargetBytes = 48L * 1024 * 1024;

    /// <summary>Headroom over the shown size (pressed and dragged tiles grow a little): never upscaled on screen.</summary>
    public const double Headroom = 1.25;

    /// <summary>The full-size file (the 3.17 name: existing caches stay valid).</summary>
    public static string FullName(string key) => Hash(key) + ".png";

    /// <summary>A sized file: the key + pixel size + DPI.</summary>
    public static string SizedName(string key, int pixels, int dpi) => Hash($"{key}|{pixels}px@{dpi}") + $".{pixels}.png";

    /// <summary>
    /// The pixel size to cache for an icon shown <paramref name="dips"/> wide at <paramref name="dpiScale"/> (rounded up to
    /// 8 px so small layout changes share a file), or 0 for "use the full 256 px" (big icons, unknown sizes).
    /// </summary>
    public static int Pixels(double dips, double dpiScale, int full = 256)
    {
        int px = DecodeSize.Pixels(dips, dpiScale, Headroom);
        if (px <= 0) return 0;
        px = (px + 7) / 8 * 8;
        return px >= full * 0.85 ? 0 : px; // close to full: not worth a second file
    }

    public static string Hash(string s) => Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(s)))[..24];

    /// <summary>One cached file as cleanup sees it.</summary>
    public readonly record struct Entry(string Name, long Bytes, DateTime LastUse);

    /// <summary>
    /// The files to delete so the folder fits: nothing while it's within <paramref name="max"/>; otherwise least recently
    /// used first (files used this session — <paramref name="inUse"/> — never) until it's at or below
    /// <paramref name="target"/>.
    /// </summary>
    public static IReadOnlyList<string> Evict(IEnumerable<Entry> files, ISet<string> inUse, long max = MaxBytes, long target = TargetBytes)
    {
        var list = files.ToList();
        long total = list.Sum(f => Math.Max(0, f.Bytes));
        if (total <= max) return Array.Empty<string>();
        var gone = new List<string>();
        foreach (var f in list.Where(f => !inUse.Contains(f.Name)).OrderBy(f => f.LastUse).ThenBy(f => f.Name, StringComparer.Ordinal))
        {
            if (total <= target) break;
            gone.Add(f.Name);
            total -= Math.Max(0, f.Bytes);
        }
        return gone;
    }
}
