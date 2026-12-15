using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Arctolite.Services;

namespace Arctolite.UI;

/// <summary>
/// The Arctolite apps' icons as drawn by tools/IconGen (assets/apps/Arctolite&lt;App&gt;.ico, embedded as
/// "AppIcons.Arctolite&lt;App&gt;.ico"). Every size from 16 to 256 px is its own drawing (the small ones simplified and
/// lined up with the pixel grid), so windows, the taskbar, Home and the dock show the size drawn for them instead of
/// a big picture scaled down.
/// </summary>
public static class AppIcons
{
    /// <summary>
    /// Bumped whenever the icons change: it's part of the .ico file names written for shortcuts and pins (so Windows'
    /// own icon cache can't keep showing the old ones) and of Home's icon cache key.
    /// </summary>
    public const int Version = 8;

    static readonly Dictionary<string, byte[]?> Bytes = new(StringComparer.OrdinalIgnoreCase);
    static readonly Dictionary<string, List<BitmapSource>> Frames = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The app's .ico file ("Music" → ArctoliteMusic.ico), or null when this build doesn't have it.</summary>
    public static byte[]? Ico(string pascal)
    {
        lock (Bytes)
        {
            if (Bytes.TryGetValue(pascal, out var b)) return b;
            try
            {
                var asm = typeof(AppIcons).Assembly;
                // The launcher's own icon is also in as "Arctolite.ico".
                using var s = asm.GetManifestResourceStream($"AppIcons.Arctolite{pascal}.ico")
                    ?? (pascal.Equals("Launch", StringComparison.OrdinalIgnoreCase) ? asm.GetManifestResourceStream("Arctolite.ico") : null);
                if (s is not null)
                {
                    using var ms = new MemoryStream();
                    s.CopyTo(ms);
                    b = ms.ToArray();
                }
            }
            catch (Exception ex) { Log.Warn($"Icon {pascal}: " + ex.Message); }
            return Bytes[pascal] = b;
        }
    }

    /// <summary>Every size in the app's icon, smallest first (frozen, so any thread can use them).</summary>
    static List<BitmapSource> All(string pascal)
    {
        lock (Frames)
        {
            if (Frames.TryGetValue(pascal, out var list)) return list;
            list = Decode(Ico(pascal));
            return Frames[pascal] = list;
        }
    }

    static List<BitmapSource> Decode(byte[]? ico)
    {
        var list = new List<BitmapSource>();
        if (ico is null) return list;
        try
        {
            var dec = new IconBitmapDecoder(new MemoryStream(ico), BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
            foreach (var f in dec.Frames.OrderBy(f => f.PixelWidth))
            {
                BitmapSource b = f.Format == PixelFormats.Bgra32 || f.Format == PixelFormats.Pbgra32 ? f : new FormatConvertedBitmap(f, PixelFormats.Bgra32, null, 0);
                // 96 dpi, so a 32 px frame is 32 device-independent units (some decoders report other dpi values).
                if (Math.Abs(b.DpiX - 96) > 0.5 || Math.Abs(b.DpiY - 96) > 0.5)
                {
                    int stride = b.PixelWidth * 4;
                    var px = new byte[stride * b.PixelHeight];
                    b.CopyPixels(px, stride, 0);
                    b = BitmapSource.Create(b.PixelWidth, b.PixelHeight, 96, 96, b.Format, null, px, stride);
                }
                b.Freeze();
                list.Add(b);
            }
        }
        catch (Exception ex) { Log.Warn("Icon decode: " + ex.Message); }
        return list;
    }

    /// <summary>
    /// The drawing made for <paramref name="px"/> device pixels: the smallest size at least that big (so it's only
    /// ever scaled down a little, never up), or the largest there is.
    /// </summary>
    public static BitmapSource? Get(string pascal, int px)
    {
        var all = All(pascal);
        return all.FirstOrDefault(f => f.PixelWidth >= px) ?? all.LastOrDefault();
    }

    /// <summary>
    /// For <see cref="System.Windows.Window.Icon"/>: the whole .ico, so Windows takes the 16/20/24/32 px drawings for the
    /// title bar, taskbar and Alt+Tab instead of shrinking the 256 px one.
    /// </summary>
    public static ImageSource? Window(string pascal)
    {
        var ico = Ico(pascal);
        if (ico is null) return null;
        try { return BitmapFrame.Create(new MemoryStream(ico), BitmapCreateOptions.None, BitmapCacheOption.OnLoad); }
        catch (Exception ex) { Log.Warn($"Icon {pascal}: " + ex.Message); return null; }
    }

    /// <summary>The app's .ico (every size) as a file, for shortcuts and taskbar pins; rewritten only when it changed.</summary>
    public static string? WriteIco(string pascal, string dir)
    {
        var data = Ico(pascal);
        var path = Path.Combine(dir, $"Arctolite{pascal}-{Version}.ico");
        if (data is null) return File.Exists(path) ? path : null;
        try
        {
            Directory.CreateDirectory(dir);
            // Windows and the other Arctolite process may be reading it: left alone when it's already right.
            if (File.Exists(path) && new FileInfo(path).Length == data.Length && File.ReadAllBytes(path).AsSpan().SequenceEqual(data)) return path;
            var tmp = path + ".tmp";
            File.WriteAllBytes(tmp, data);
            File.Move(tmp, path, true);
            return path;
        }
        catch (Exception ex) { Log.Warn($"Icon file {pascal}: " + ex.Message); return File.Exists(path) ? path : null; }
    }

    /// <summary>
    /// Arctolite's own icons are finished objects on a transparent background (5.0, skeuomorphic, no tile): Home and the
    /// dock show them exactly as drawn, with no frosted glass, plate or rounded clip. Set once by the launcher (app id →
    /// shows its own icon).
    /// </summary>
    public static Func<string, bool>? OwnIconLookup { get; set; }

    /// <summary>The app shows its own Arctolite icon (not a custom one), so it is shown as is: nothing behind it, no clip.</summary>
    public static bool ShowsOwn(string? appId) => appId is not null && OwnIconLookup?.Invoke(appId) == true;

    /// <summary>This launcher's own icon (Arctolite Launch, or Arctolite Home in that build) at <paramref name="px"/> pixels.</summary>
    public static BitmapSource? Launcher(int px) => Get("Launch", px);
}
