using System.Runtime.InteropServices;
using Arctolite.Services;

namespace Arctolite.UI.Player;

/// <summary>The player's own native part (Display/*.m, one library that is also VLC's picture module).</summary>
static unsafe partial class Native
{
    public const string Lib = "arctolite_display";
    [StructLayout(LayoutKind.Sequential)] public struct Place { public double W, H, Cx, Cy, Angle, Zoom, Sx, Sy, Sw, Sh, Scale, Floor, Flip; }
    [StructLayout(LayoutKind.Sequential)] public struct Facts { public long Frames, Late, Dropped, Words; public int Width, Height, Hdr, SarNum, SarDen, Hardware; public double Worst; }

    [LibraryImport("libc", StringMarshalling = StringMarshalling.Utf8)] public static partial int setenv(string name, string value, int over);
    [LibraryImport(Lib)] public static partial void arc_ahead(int ms);
    [LibraryImport(Lib)] public static partial nint arc_screen_new(int view);
    [LibraryImport(Lib)] public static partial void arc_screen_free(nint s);
    [LibraryImport(Lib)] public static partial int arc_screen_attach(nint s, nint view);
    [LibraryImport(Lib)] public static partial void arc_screen_place(nint s, Place* p);
    [LibraryImport(Lib)] public static partial void arc_screen_clear(nint s);
    [LibraryImport(Lib)] public static partial void arc_screen_first(nint s, delegate* unmanaged<nint, void> tell, nint arg);
    [LibraryImport(Lib)] public static partial void arc_screen_facts(nint s, Facts* f);
    [LibraryImport(Lib)] public static partial byte* arc_screen_picture(nint s, int max, int words, int* w, int* h);
    [LibraryImport(Lib)] public static partial void arc_free(void* p);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] public static partial void arc_now_playing(delegate* unmanaged<int, double, void> tell, string title, string artist, string album, double length, double at, double rate, int state, int audio, byte* art, int artLength);
    [LibraryImport(Lib)] public static partial void arc_now_playing_end();
    [LibraryImport(Lib)] public static partial void arc_awake(int how);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] public static partial int arc_secret_put(string name, string value);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] public static partial byte* arc_secret_get(string name, int* code);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] public static partial byte* arc_preview(string path, int px, int* length);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] public static partial int arc_save(string path, byte* px, int w, int h, int jpeg);
    [LibraryImport(Lib)] public static partial void arc_window_buttons(nint window, int show);
    [LibraryImport(Lib)] public static partial void arc_window_float(nint window, int on);
    [LibraryImport(Lib)] public static partial double arc_double_click();
    [LibraryImport(Lib)] public static partial void arc_screen_hold(nint screen, int on);
    [LibraryImport(Lib)] public static partial int arc_screen_rate(nint window);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] public static partial int arc_make_default(string extensions);
}

/// <summary>
/// Where one VLC player's picture goes. On screen it's a layer under the app's window that macOS shows by itself (see
/// Display/ArctoliteDisplay.m); without a window it only keeps the newest frame, for the seek preview, the library's
/// pictures and screenshots.
/// </summary>
public sealed unsafe class VideoScreen : IDisposable
{
    readonly GCHandle _me; bool _gone;
    public nint Handle { get; private set; }
    /// <summary>A video's first frame is there (UI thread).</summary>
    public event Action? Started;

    public VideoScreen(bool view)
    {
        _me = GCHandle.Alloc(this); Handle = Native.arc_screen_new(view ? 1 : 0); Native.arc_screen_first(Handle, &First, GCHandle.ToIntPtr(_me));
    }
    [UnmanagedCallersOnly] static void First(nint me) { if (GCHandle.FromIntPtr(me).Target is VideoScreen s) Dispatcher.UIThread.Post(() => { if (!s._gone) s.Started?.Invoke(); }); }

    /// <summary>Puts it under the window's own view; false when that isn't possible (off-screen).</summary>
    public bool Attach(Window w) => w.TryGetPlatformHandle() is Avalonia.Platform.IMacOSTopLevelPlatformHandle { NSView: not 0 } h && Native.arc_screen_attach(Handle, h.NSView) == 1;
    internal void Put(Native.Place p) { if (!_gone) Native.arc_screen_place(Handle, &p); }
    internal Native.Facts Facts { get { Native.Facts f = default; if (!_gone) Native.arc_screen_facts(Handle, &f); return f; } }
    public void Clear() { if (!_gone) Native.arc_screen_clear(Handle); }

    /// <summary>The newest frame as it stands (upright, with subtitles if asked), at most <paramref name="max"/> wide; null when there's none.</summary>
    public Bitmap? Picture(int max, bool subtitles = true)
    {
        if (_gone) return null; int w, h; var px = Native.arc_screen_picture(Handle, max, subtitles ? 1 : 0, &w, &h); if (px is null) return null;
        try { return new Bitmap(Avalonia.Platform.PixelFormat.Bgra8888, Avalonia.Platform.AlphaFormat.Opaque, (nint)px, new PixelSize(w, h), new Vector(96, 96), w * 4); } finally { Native.arc_free(px); }
    }
    /// <summary>On: the screen keeps the picture it shows while the player looks for another frame. Off: the newest one appears.</summary>
    internal void Hold(bool on) { if (!_gone) Native.arc_screen_hold(Handle, on ? 1 : 0); }
    /// <summary>A number for how the newest frame looks: the same frame gives the same number.</summary>
    internal ulong Look()
    {
        if (_gone) return 0; int w, h; var px = Native.arc_screen_picture(Handle, 480, 0, &w, &h); if (px is null) return 0; ulong k = 14695981039346656037; try { var p = (ulong*)px; for (long i = 0, n = (long)w * h / 2; i < n; i++) k = (k ^ p[i]) * 1099511628211; } finally { Native.arc_free(px); } return k;
    }
    /// <summary>The part of the newest frame that isn't black, in parts of it; null when there's hardly anything to see.</summary>
    internal Rect? Lit()
    {
        if (_gone) return null; int w0, h0; var px = Native.arc_screen_picture(Handle, 960, 0, &w0, &h0); if (px is null) return null; int w = w0, h = h0;
        try
        {
            bool Row(int y) { int n = 0; for (int x = 0; x < w; x += 2) { var p = px + (y * w + x) * 4; if (p[0] + p[1] + p[2] > 72) n++; } return n > w / 200 + 1; } bool Column(int x) { int n = 0; for (int y = 0; y < h; y += 2) { var p = px + (y * w + x) * 4; if (p[0] + p[1] + p[2] > 72) n++; } return n > h / 200 + 1; }
            int t = 0, b = h - 1, l = 0, r = w - 1; while (t < h && !Row(t)) t++; if (t >= h - 1) return null; while (b > t && !Row(b)) b--; while (l < w && !Column(l)) l++; while (r > l && !Column(r)) r--; if (r <= l || b <= t) return null; if (t > 0) t++; if (b < h - 1) b--; if (l > 0) l++; if (r < w - 1) r--; // (the line where picture and bar meet is a mix of both)
            return new Rect((double)l / w, (double)t / h, (r - l + 1.0) / w, (b - t + 1.0) / h);
        }
        finally { Native.arc_free(px); }
    }
    /// <summary>Writes the newest frame to a file (off the UI thread is fine). False when there's none or it couldn't be written.</summary>
    public bool Save(string path, int max = 0, bool subtitles = true, bool jpeg = false)
    {
        if (_gone) return false; int w, h; var px = Native.arc_screen_picture(Handle, max, subtitles ? 1 : 0, &w, &h); if (px is null) return false;
        try { return Native.arc_save(path, px, w, h, jpeg ? 1 : 0) == 1; } finally { Native.arc_free(px); }
    }
    /// <summary>After its player has stopped.</summary>
    public void Dispose() { if (_gone) return; _gone = true; Native.arc_screen_first(Handle, null, 0); var h = Handle; Handle = 0; Dispatcher.UIThread.Post(() => { Native.arc_screen_free(h); _me.Free(); }); }
}

/// <summary>Secrets (an API key, a password) in the Mac's Keychain, never in a file.</summary>
static unsafe class Secrets
{
    static readonly Dictionary<string, string> Off = new(); // the off-screen checks never touch the real Keychain
    public static bool Put(string name, string value) { if (Mac.Quiet) { Off[name] = value; return true; } int c = Native.arc_secret_put(name, value); if (c != 0) Log.Warn("Keychain: " + c); return c == 0; }
    public static string Get(string name)
    {
        if (Mac.Quiet) return Off.GetValueOrDefault(name, ""); int c; var p = Native.arc_secret_get(name, &c); if (p is null) { if (c != -25300) Log.Warn("Keychain: " + c); return ""; }
        try { return Marshal.PtrToStringUTF8((nint)p) ?? ""; } finally { Native.arc_free(p); }
    }
}
