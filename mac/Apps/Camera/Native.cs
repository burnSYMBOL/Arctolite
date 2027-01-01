using System.Runtime.InteropServices;

namespace Arctolite.UI.Apps.Camera;

/// <summary>The app's own library (Native/ArctoliteCamera.m), beside the program.</summary>
static unsafe partial class Cam
{
    const string Lib = "arctolitecamera";
    public const int Started = 1, Failed = 2, PhotoDone = 3, PhotoFailed = 4, RecBegan = 5, RecEnded = 6, Code = 7, Frame = 8, Cameras = 9, Stopped = 10;
    [LibraryImport(Lib)] internal static partial void cam_free_text(nint p);
    [LibraryImport(Lib)] public static partial int cam_access(int sound);
    [LibraryImport(Lib)] internal static partial void cam_ask(int sound, long n, delegate* unmanaged<long, int, void> f);
    [LibraryImport(Lib)] internal static partial nint cam_list();
    [LibraryImport(Lib)] internal static partial nint cam_new(long tag, delegate* unmanaged<long, int, double, double, byte*, void> told);
    [LibraryImport(Lib)] public static partial void cam_watch(nint p);
    [LibraryImport(Lib)] public static partial void cam_free(nint p);
    [LibraryImport(Lib)] public static partial int cam_attach(nint p, nint view);
    [LibraryImport(Lib)] public static partial void cam_place(nint p, double x, double y, double w, double h);
    [LibraryImport(Lib)] public static partial void cam_zoom(nint p, double z);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] public static partial void cam_start(nint p, string id, string? stand, int mirror);
    [LibraryImport(Lib)] public static partial void cam_stop(nint p);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] public static partial void cam_stand(nint p, string picture);
    [LibraryImport(Lib)] public static partial void cam_scan(nint p, int on);
    [LibraryImport(Lib)] public static partial void cam_look(nint p, int on);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] public static partial void cam_photo(nint p, string to, int heic, int mirror);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] public static partial void cam_record(nint p, string to, int sound);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] public static partial void cam_photo_quick(nint p, string to, int heic, int mirror);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] public static partial void cam_effect(nint p, int effect, string? behind);
    [LibraryImport(Lib)] public static partial void cam_mirror(nint p, int on);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] public static partial void cam_next_video(nint p, int mirror, string? mic);
    [LibraryImport(Lib)] private static partial nint cam_mics();
    [LibraryImport(Lib)] internal static partial int cam_rehearse(int times, int old);
    [LibraryImport(Lib)] public static partial int cam_mac_effects(nint p);
    [LibraryImport(Lib)] public static partial void cam_mac_effects_show();
    [LibraryImport(Lib)] private static partial nint cam_try(nint p, int effect, int max, out int w, out int h);
    [LibraryImport(Lib)] public static partial void cam_record_stop(nint p);
    [LibraryImport(Lib)] public static partial void cam_torch(nint p, int on);
    [LibraryImport(Lib)] internal static partial nint cam_frame(nint p, out int w, out int h);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] internal static partial nint cam_thumb(string path, int max, out int w, out int h);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] internal static partial nint cam_film(string path);

    static string Take(nint p) { var s = Marshal.PtrToStringUTF8(p) ?? ""; cam_free_text(p); return s; }
    public static List<CameraInfo> List() => Take(cam_list()).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split('\t')).Where(p => p.Length == 3).Select(p => new CameraInfo(p[0], p[1], int.Parse(p[2]))).OrderBy(c => c.Kind).ToList();
    public static List<(string Id, string Name)> Mics() => Take(cam_mics()).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split('\t')).Where(p => p.Length == 2).Select(p => (p[0], p[1])).ToList();
    /// <summary>The newest picture with an effect tried on it, small. Not on the UI thread.</summary>
    public static Avalonia.Media.Imaging.Bitmap? Try(nint c, int effect, int max) { var p = cam_try(c, effect, max, out int w, out int h); return Picture(p, w, h); }
    /// <summary>Whether an effect works (for the packaged app's own check, which has no window to show it in).</summary>
    public static bool Works(nint c, int effect, int max) { var p = cam_try(c, effect, max, out int w, out int h); if (p == 0) return false; cam_free_text(p); return w > 0 && h > 0; }
    /// <summary>A video's length, size and seconds of sound; null when it can't be played.</summary>
    public static (double Seconds, int W, int H, double Sound)? Film(string path) => Take(cam_film(path)).Split('\t') is { Length: 4 } p ? (double.Parse(p[0], System.Globalization.CultureInfo.InvariantCulture), int.Parse(p[1]), int.Parse(p[2]), double.Parse(p[3], System.Globalization.CultureInfo.InvariantCulture)) : null;
    static Avalonia.Media.Imaging.Bitmap? Picture(nint p, int w, int h) { if (p == 0) return null; var b = new Avalonia.Media.Imaging.Bitmap(Avalonia.Platform.PixelFormat.Bgra8888, Avalonia.Platform.AlphaFormat.Opaque, p, new PixelSize(w, h), new Vector(96, 96), w * 4); cam_free_text(p); return b; }
    public static Avalonia.Media.Imaging.Bitmap? Newest(nint c) { var p = cam_frame(c, out int w, out int h); return Picture(p, w, h); }
    public static Avalonia.Media.Imaging.Bitmap? Thumb(string film, int max) { var p = cam_thumb(film, max, out int w, out int h); return Picture(p, w, h); }

    static readonly Dictionary<long, TaskCompletionSource<int>> Asked = new(); static long _n;
    /// <summary>Has macOS ask for the camera or the microphone (it asks once ever). 2: yes.</summary>
    public static Task<int> Ask(bool sound) { var t = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously); long n; lock (Asked) Asked[n = ++_n] = t; cam_ask(sound ? 1 : 0, n, &OnAnswer); return t.Task; }
    [UnmanagedCallersOnly] static void OnAnswer(long n, int access) { TaskCompletionSource<int>? t; lock (Asked) Asked.Remove(n, out t); t?.TrySetResult(access); }
}
