using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace Arctolite.UI.Photos;

/// <summary>The app's own library (Native/ArctolitePhotos.m): videos, what a picture shows, Apple's Photos library. It lies beside the program.</summary>
static unsafe partial class Ph
{
    const string Lib = "arctolitephotos"; const StringMarshalling U8 = StringMarshalling.Utf8;
    [LibraryImport(Lib)] private static partial void ph_let_go(nint p);
    [LibraryImport(Lib)] public static partial void ph_pump();
    [LibraryImport(Lib, StringMarshalling = U8)] public static partial nint ph_video(string path, int most, int muted);
    [LibraryImport(Lib)] public static partial void ph_video_free(nint v);
    [LibraryImport(Lib)] public static partial int ph_video_state(nint v, out double length, out int w, out int h);
    [LibraryImport(Lib)] public static partial void ph_video_play(nint v, int on);
    [LibraryImport(Lib)] public static partial void ph_video_seek(nint v, double t);
    [LibraryImport(Lib)] public static partial double ph_video_at(nint v);
    [LibraryImport(Lib)] public static partial void ph_video_sound(nint v, double volume, double rate);
    [LibraryImport(Lib)] public static partial int ph_video_picture(nint v, byte* to, int w, int h);
    [LibraryImport(Lib, StringMarshalling = U8)] private static partial nint ph_trim(string from, string to, double a, double b);
    [LibraryImport(Lib, StringMarshalling = U8)] private static partial nint ph_video_facts(string path);
    [LibraryImport(Lib, StringMarshalling = U8)] public static partial int ph_music(string? path);
    [LibraryImport(Lib)] private static partial nint ph_look(byte* bgra, int w, int h, int words);
    [LibraryImport(Lib)] public static partial int ph_apple_leave();
    [LibraryImport(Lib)] private static partial void ph_apple_ask(delegate* unmanaged<int, void> told);
    [LibraryImport(Lib)] private static partial nint ph_apple_lists();
    [LibraryImport(Lib, StringMarshalling = U8)] private static partial nint ph_apple_small(string id, int px, out int length);
    [LibraryImport(Lib, StringMarshalling = U8)] private static partial int ph_apple_fetch(string id, string folder, byte* name, int room);
    [LibraryImport(Lib, StringMarshalling = U8)] private static partial int ph_photo_facts(string path, byte* taken, int room, out double lat, out double lon, out int w, out int h);

    static string? Take(nint p) { if (p == 0) return null; var s = Marshal.PtrToStringUTF8(p); ph_let_go(p); return s; }

    /// <summary>Writes a part of a video into a new file as it is (not compressed again). Null when it worked, else why not.</summary>
    public static string? Trim(string from, string to, double a, double b) => Take(ph_trim(from, to, a, b));

    public sealed record Facts(DateTime? Taken, double? Lat, double? Lon, int W, int H, double Seconds);
    public static Facts? Photo(string path)
    {
        var b = stackalloc byte[40]; int r = ph_photo_facts(path, b, 40, out var lat, out var lon, out var w, out var h); if (r == 0) return null; var t = Encoding.UTF8.GetString(MemoryMarshal.CreateReadOnlySpanFromNullTerminated(b));
        DateTime? at = DateTime.TryParseExact(t.Trim(), "yyyy:MM:dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var d) && d.Year is > 1825 and < 2200 ? d : null; bool place = r == 2 && (lat != 0 || lon != 0) && Math.Abs(lat) <= 90 && Math.Abs(lon) <= 180; return new(at, place ? lat : null, place ? lon : null, w, h, 0);
    }
    public static Facts? Video(string path)
    {
        if (Take(ph_video_facts(path)) is not { } s) return null; using var j = JsonDocument.Parse(s); double? N(string k) => j.RootElement.TryGetProperty(k, out var v) ? v.GetDouble() : null;
        DateTime? at = N("taken") is { } u and > 0 and < 7e9 ? DateTimeOffset.FromUnixTimeMilliseconds((long)(u * 1000)).LocalDateTime : null; return new(at, N("lat"), N("lon"), (int)(N("w") ?? 0), (int)(N("h") ?? 0), N("seconds") ?? 0);
    }

    /// <summary>What a picture shows, in Apple's words ("dog", "beach"), how many faces, and the text in it. Works on this Mac only.</summary>
    public static (string[] Labels, int Faces, string Text)? Look(Pixels p, bool words)
    {
        string? s; fixed (byte* b = p.Data) s = Take(ph_look(b, p.W, p.H, words ? 1 : 0)); if (s is null) return null; using var j = JsonDocument.Parse(s);
        return (j.RootElement.GetProperty("labels").EnumerateArray().Select(v => (v.GetString() ?? "").Replace('_', ' ')).ToArray(), j.RootElement.GetProperty("faces").GetInt32(), j.RootElement.GetProperty("text").GetString() ?? "");
    }

    static Action<bool>? _asked;
    [UnmanagedCallersOnly] static void Told(int ok) { var a = Interlocked.Exchange(ref _asked, null); Dispatcher.UIThread.Post(() => a?.Invoke(ok != 0)); }
    public static void AskApple(Action<bool> then) { _asked = then; ph_apple_ask(&Told); }
    public static string? AppleLists() => Take(ph_apple_lists());
    public static byte[]? AppleSmall(string id, int px) { var p = ph_apple_small(id, px, out var n); if (p == 0) return null; var b = new byte[n]; Marshal.Copy(p, b, 0, n); ph_let_go(p); return b; }
    public static string? AppleFetch(string id, string folder) { var b = stackalloc byte[300]; return ph_apple_fetch(id, folder, b, 300) != 0 ? Encoding.UTF8.GetString(MemoryMarshal.CreateReadOnlySpanFromNullTerminated(b)) : null; }
}
