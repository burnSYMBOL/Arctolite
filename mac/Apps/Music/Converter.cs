using System.Diagnostics;
using System.Runtime.InteropServices;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Music;

/// <summary>
/// For the few kinds of file macOS can't read (WMA, WavPack, Monkey's Audio, and Ogg on older versions) and for surround
/// recordings: VLC's libraries turn the song into a plain stereo WAV in the temporary folder, many times faster than it
/// plays, and that is played like any other song: gapless, with the equalizer. VLC is only loaded when it's needed.
/// </summary>
static unsafe partial class Converter
{
    const string Vlc = "vlc-in-the-app";
    [LibraryImport(Vlc)] private static partial nint libvlc_new(int argc, nint argv);
    [LibraryImport(Vlc, StringMarshalling = StringMarshalling.Utf8)] private static partial nint libvlc_media_new_path(nint vlc, string path);
    [LibraryImport(Vlc, StringMarshalling = StringMarshalling.Utf8)] private static partial void libvlc_media_add_option(nint media, string option);
    [LibraryImport(Vlc)] private static partial void libvlc_media_release(nint media);
    [LibraryImport(Vlc)] private static partial nint libvlc_media_player_new_from_media(nint media);
    [LibraryImport(Vlc)] private static partial int libvlc_media_player_play(nint player);
    [LibraryImport(Vlc)] private static partial int libvlc_media_player_get_state(nint player);
    [LibraryImport(Vlc)] private static partial void libvlc_media_player_stop(nint player);
    [LibraryImport(Vlc)] private static partial void libvlc_media_player_release(nint player);

    static nint _vlc; static int _n; static bool _tried;
    static string Temp => Path.Combine(Path.GetTempPath(), "ArctoliteMusic-" + Environment.ProcessId);
    /// <summary>VLC's folder: in the app, or beside the source for the checks.</summary>
    static string? Folder()
    {
        var inApp = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "Resources", "vlc")); if (Directory.Exists(inApp)) return inApp;
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent) { var v = Path.Combine(d.FullName, "vendor", "vlc"); if (Directory.Exists(Path.Combine(v, "plugins"))) return v; }
        return null;
    }
    static bool Start()
    {
        if (_tried) return _vlc != 0; _tried = true; if (Folder() is not { } f) { Log.Warn("VLC's libraries aren't in the app."); return false; }
        try
        {
            Native.setenv("VLC_PLUGIN_PATH", Path.Combine(f, "plugins"), 1); NativeLibrary.Load(Path.Combine(f, "lib", "libvlccore.dylib")); var lib = NativeLibrary.Load(Path.Combine(f, "lib", "libvlc.dylib"));
            NativeLibrary.SetDllImportResolver(typeof(Converter).Assembly, (name, _, _) => name == Vlc ? lib : 0);
            string[] a = ["--intf=dummy", "--no-video", "--quiet", "--no-metadata-network-access"]; var argv = stackalloc nint[a.Length]; for (int i = 0; i < a.Length; i++) argv[i] = Marshal.StringToCoTaskMemUTF8(a[i]);
            _vlc = libvlc_new(a.Length, (nint)argv); for (int i = 0; i < a.Length; i++) Marshal.FreeCoTaskMem(argv[i]);
        }
        catch (Exception e) when (e is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException) { Log.Warn("VLC: " + e.Message); }
        return _vlc != 0;
    }

    /// <summary>The song as a stereo WAV (delete it with <see cref="Drop"/>), or null when VLC can't read it either. Blocks; <paramref name="stop"/> gives up.</summary>
    public static string? ToWav(string path, Func<bool> stop)
    {
        if (!Start()) return null; Directory.CreateDirectory(Temp); var to = Path.Combine(Temp, $"{++_n}.wav"); bool fine = Path.GetExtension(path).ToLowerInvariant() is ".ape" or ".wv" or ".flac" or ".wav" or ".aiff" or ".aif" or ".m4a" or ".alac"; var t = Stopwatch.StartNew(); long size = -1, at = 0;
        var m = libvlc_media_new_path(_vlc, path); if (m == 0) return null;
        libvlc_media_add_option(m, $":sout=#transcode{{vcodec=none,acodec={(fine ? "s24l" : "s16l")},channels=2}}:std{{access=file,mux=wav,dst=\"{to}\"}}"); libvlc_media_add_option(m, ":no-sout-video");
        var p = libvlc_media_player_new_from_media(m); libvlc_media_release(m); bool ok = false;
        try
        {
            libvlc_media_player_play(p);
            while (!stop())
            {
                int st = libvlc_media_player_get_state(p); if (st is 5 or 6) { ok = true; break; } if (st == 7) break; Thread.Sleep(10); // 5 stopped, 6 ended, 7 error
                if (t.ElapsedMilliseconds - at < 8000) continue; long now = File.Exists(to) ? new FileInfo(to).Length : 0; if (now == size) break; size = now; at = t.ElapsedMilliseconds; // nothing came for 8 seconds
            }
        }
        finally { libvlc_media_player_stop(p); libvlc_media_player_release(p); }
        if (ok && File.Exists(to) && new FileInfo(to).Length > 1000) { Log.Info($"Converted in {t.ElapsedMilliseconds} ms"); return to; }
        Drop(to); return null;
    }
    static readonly Dictionary<string, int> Shared = new();
    /// <summary>One more song uses it: it stays until that is dropped too.</summary>
    public static string Share(string wav) { lock (Shared) Shared[wav] = Shared.GetValueOrDefault(wav) + 1; return wav; }
    public static void Drop(string? wav) { if (wav is null) return; lock (Shared) if (Shared.TryGetValue(wav, out int n)) { if (n > 1) Shared[wav] = n - 1; else Shared.Remove(wav); return; } try { File.Delete(wav); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
    /// <summary>Removes this run's temporary songs, and those a crash left behind.</summary>
    public static void Clean(bool mine)
    {
        try
        {
            foreach (var d in Directory.EnumerateDirectories(Path.GetTempPath(), "ArctoliteMusic-*"))
            {
                bool own = d.EndsWith("-" + Environment.ProcessId); if (own != mine) continue;
                if (!own && int.TryParse(d[(d.LastIndexOf('-') + 1)..], out var id)) { try { using var other = Process.GetProcessById(id); continue; } catch (ArgumentException) { } }
                Directory.Delete(d, true);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
