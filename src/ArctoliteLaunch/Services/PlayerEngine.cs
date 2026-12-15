using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using LibVLCSharp.Shared;

namespace Arctolite.Services;

/// <summary>
/// Gets the VLC engine ready for Arctolite Player: the first time, unpacks it (about 110 MB) from Arctolite.Media into
/// the data folder; after that it just loads. Everything VLC plays, Arctolite Player plays.
/// </summary>
public static class PlayerEngine
{
    /// <summary>Where the engine is unpacked (Arctolite's data folder).</summary>
    public static string DataDir { get; set; } = Storage.DataDir;

    static Task<LibVLC>? _init;
    static readonly object InitGate = new();
    /// <summary>Must match Arctolite.Media (kept here so the 50 MB engine assembly only loads when unpacking).</summary>
    const string EngineVersion = "3.0.24";

    /// <summary>The shared LibVLC instance (made once). Throws with a readable message if the engine is missing.</summary>
    public static Task<LibVLC> GetAsync()
    {
        lock (InitGate)
        {
            // A failed start (disk full, a locked file…) is retried next time instead of being remembered forever.
            if (_init is null || _init.IsFaulted || _init.IsCanceled) _init = Task.Run(Init);
            return _init;
        }
    }

    static LibVLC Init()
    {
        var arch = RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();
        var root = Path.Combine(DataDir, "libvlc");
        var dir = Path.Combine(root, EngineVersion + "-" + arch);
        var done = Path.Combine(dir, ".complete");
        if (!File.Exists(done))
        {
            // Several players may start at once (Explorer opens one per selected file): only one unpacks.
            using var mutex = new Mutex(false, @"Local\Arctolite-libvlc-" + EngineVersion + "-" + arch + "-" + new string(DataDir.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '_').TakeLast(120).ToArray()));
            try { mutex.WaitOne(TimeSpan.FromMinutes(3)); } catch (AbandonedMutexException) { }
            try
            {
                if (!File.Exists(done)) Unpack(root, dir, done);
            }
            finally { try { mutex.ReleaseMutex(); } catch { } }
        }
        LibVLCSharp.Shared.Core.Initialize(dir);
        var vlc = new LibVLC(BaseArgs);
        Platform.TimerResolution.AdoptVlc(vlc); // 3.19: no 5 ms timer while nothing plays
        return vlc;
    }

    static readonly string[] BaseArgs = { "--no-video-title-show", "--no-osd", "--quiet", "--no-stats", "--no-snapshot-preview", "--audio-time-stretch" }; // time-stretch: voices keep their pitch at 0.25×–4×

    /// <summary>
    /// A separate engine instance with extra options (subtitle look, deinterlacing): VLC only reads those when an
    /// instance is made, so a player window whose options differ from the defaults gets its own. Off the UI thread.
    /// The caller disposes it (after its players) with <see cref="Dispose"/>.
    /// </summary>
    public static async Task<LibVLC> CreateAsync(IReadOnlyList<string> extraArgs)
    {
        await GetAsync().ConfigureAwait(false); // unpacks and initializes the engine once
        return await Task.Run(() =>
        {
            var vlc = new LibVLC(BaseArgs.Concat(extraArgs).ToArray());
            Platform.TimerResolution.AdoptVlc(vlc); // 3.19: no 5 ms timer while nothing plays
            return vlc;
        }).ConfigureAwait(false);
    }

    /// <summary>Disposes an engine made by <see cref="CreateAsync"/> (keeps the timer-resolution bookkeeping balanced).</summary>
    public static void Dispose(LibVLC? vlc)
    {
        if (vlc is null) return;
        Platform.TimerResolution.BeforeVlcDispose(vlc);
        vlc.Dispose();
    }

    public static readonly string[] PlaylistExtensions = { ".m3u", ".m3u8" };
    public static bool IsPlaylist(string path) => PlaylistExtensions.Contains(Path.GetExtension(path).ToLowerInvariant());

    static void Unpack(string root, string dir, string done)
    {
        Assembly media;
        try { media = Assembly.Load("Arctolite.Media"); }
        catch { throw new InvalidOperationException("The video engine isn't included in this copy."); }
        using var zip = media.GetManifestResourceStream("libvlc.zip") ?? throw new InvalidOperationException("The video engine isn't included in this copy.");
        var tmp = dir + ".unpacking-" + Guid.NewGuid().ToString("N")[..8];
        ZipFile.ExtractToDirectory(zip, tmp, overwriteFiles: true);
        File.WriteAllText(Path.Combine(tmp, ".complete"), DateTime.Now.ToString("o"));
        if (Directory.Exists(dir))
        {
            // A half-finished folder from an earlier crash (no .complete): replace it if nothing has it open.
            try { Directory.Delete(dir, true); }
            catch { /* in use: keep it and use the fresh copy's files over it */ CopyOver(tmp, dir); try { Directory.Delete(tmp, true); } catch { } return; }
        }
        Directory.Move(tmp, dir);
        // Older engine versions (this architecture only) aren't needed any more; never touch folders being unpacked.
        foreach (var old in Directory.GetDirectories(root))
        {
            var name = Path.GetFileName(old);
            if (old.Equals(dir, StringComparison.OrdinalIgnoreCase) || name.Contains(".unpacking-") || !name.EndsWith("-" + Path.GetFileName(dir).Split('-').Last(), StringComparison.OrdinalIgnoreCase)) continue;
            try { Directory.Delete(old, true); } catch { }
        }
    }

    static void CopyOver(string from, string to)
    {
        foreach (var f in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var dest = Path.Combine(to, Path.GetRelativePath(from, f));
            try { Directory.CreateDirectory(Path.GetDirectoryName(dest)!); File.Copy(f, dest, true); } catch { }
        }
    }

    static readonly HashSet<string> Video = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".m4v", ".mkv", ".webm", ".avi", ".mov", ".wmv", ".flv", ".f4v", ".mpg", ".mpeg", ".m2v", ".ts", ".m2ts", ".mts", ".vob",
        ".3gp", ".3g2", ".ogv", ".rm", ".rmvb", ".divx", ".xvid", ".asf", ".hevc", ".h264", ".h265", ".mxf", ".y4m", ".dv", ".mjpeg", ".amv", ".nsv", ".wtv", ".dvr-ms",
    };
    static readonly HashSet<string> Audio = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".mp2", ".mp1", ".mpa", ".flac", ".wav", ".w64", ".m4a", ".m4b", ".m4r", ".aac", ".adts", ".ogg", ".oga", ".opus", ".spx", ".wma", ".alac",
        ".aif", ".aiff", ".aifc", ".ape", ".mka", ".wv", ".ac3", ".eac3", ".dts", ".thd", ".mlp", ".mpc", ".tta", ".tak", ".amr", ".awb", ".3ga", ".caf",
        ".au", ".snd", ".voc", ".ra", ".dsf", ".dff", ".shn", ".ofr", ".xm", ".mod", ".s3m", ".it", ".mtm", ".669", ".umx", ".vqf", ".weba",
    };
    public static readonly string[] SubtitleExtensions = { ".srt", ".ass", ".ssa", ".sub", ".idx", ".vtt", ".smi", ".sbv", ".txt" };

    /// <summary>Also used by programming tools (TypeScript .ts, Go .mod…): never claimed as Arctolite Player's type.</summary>
    static readonly HashSet<string> Ambiguous = new(StringComparer.OrdinalIgnoreCase) { ".ts", ".mod", ".it", ".au", ".snd" };

    /// <summary>Types offered to Windows for "Open with" and Default apps (leaves out the ambiguous ones).</summary>
    /// <summary>Video types offered to Windows' Default apps (Arctolite.Video).</summary>
    public static IEnumerable<string> VideoExtensions => Video.Where(e => !Ambiguous.Contains(e));
    public static IEnumerable<string> AllExtensions => Video.Concat(Audio).Where(e => !Ambiguous.Contains(e));

    /// <summary>
    /// Should opening this file (in Arctolite Files) start the player? Ambiguous types are checked by their contents:
    /// an MPEG transport stream starts with 0x47 every 188 bytes; tracker music has its own signature.
    /// </summary>
    public static bool ShouldPlay(string path)
    {
        var ext = Path.GetExtension(path);
        if (!IsMedia(path)) return false;
        if (!Ambiguous.Contains(ext)) return true;
        try
        {
            using var f = File.OpenRead(path);
            var buf = new byte[1084];
            int n = f.Read(buf, 0, buf.Length);
            switch (ext.ToLowerInvariant())
            {
                case ".ts": return n >= 377 && buf[0] == 0x47 && buf[188] == 0x47 && buf[376] == 0x47;
                case ".it": return n >= 4 && buf[0] == (byte)'I' && buf[1] == (byte)'M' && buf[2] == (byte)'P' && buf[3] == (byte)'M';
                case ".mod":
                    if (n < 1084) return false;
                    var tag = System.Text.Encoding.ASCII.GetString(buf, 1080, 4);
                    return tag is "M.K." or "M!K!" or "FLT4" or "FLT8" or "4CHN" or "6CHN" or "8CHN";
                default: return n >= 4 && buf[0] == (byte)'.' && buf[1] == (byte)'s' && buf[2] == (byte)'n' && buf[3] == (byte)'d'; // Sun/NeXT audio
            }
        }
        catch { return false; }
    }

    public static bool IsMedia(string path) { var e = Path.GetExtension(path); return Video.Contains(e) || Audio.Contains(e); }
    public static bool IsAudio(string path) => Audio.Contains(Path.GetExtension(path));
    public static bool IsSubtitle(string path) => SubtitleExtensions.Contains(Path.GetExtension(path).ToLowerInvariant());
    public static string DialogFilter =>
        "Videos and music|" + string.Join(";", Video.Concat(Audio).Select(e => "*" + e)) + "|All files|*.*";
}
