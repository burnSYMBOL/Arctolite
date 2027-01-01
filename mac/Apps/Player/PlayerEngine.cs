using System.Runtime.InteropServices;
using Arctolite.Services;
using LibVLCSharp.Shared;

namespace Arctolite.UI.Player;

/// <summary>
/// VLC, the engine: its own libraries lie in the app (Contents/Resources/vlc) and load in a few hundredths of a second.
/// Everything VLC plays, Arctolite Player plays.
/// </summary>
public static class PlayerEngine
{
    static Task<LibVLC>? _init;
    static readonly Lock InitGate = new();

    /// <summary>The shared LibVLC instance (made once). Throws with a readable message if the engine is missing.</summary>
    public static Task<LibVLC> GetAsync()
    {
        lock (InitGate)
        {
            // A failed start is retried next time instead of being remembered forever.
            if (_init is null || _init.IsFaulted || _init.IsCanceled) _init = Task.Run(() => { Ready(); return new LibVLC([.. BaseArgs, .. CheckArgs]); });
            return _init;
        }
    }

    /// <summary>How long each frame is handed to macOS before it's seen, in ms, so that it always makes its refresh; the sound waits as long. (ARCTOLITE_AHEAD: for measuring.)</summary>
    public static int Ahead { get; } = int.TryParse(Environment.GetEnvironmentVariable("ARCTOLITE_AHEAD"), out var ms) && ms is >= 0 and <= 200 ? ms : 34;

    static string? _dir;
    /// <summary>Loads VLC's libraries and the player's own part (quick; needed before the first video screen is made).</summary>
    public static void Ready()
    {
        lock (InitGate)
        {
            if (_dir is not null) return;
            var dir = Find() ?? throw new InvalidOperationException("The video engine isn't included in this copy.");
            _ = Native.setenv("VLC_PLUGIN_PATH", Path.Combine(dir, "plugins"), 1); // (the C library's own: VLC doesn't see .NET's)
            LibVLCSharp.Shared.Core.Initialize(Path.Combine(dir, "lib"));
            _dir = dir;
            Native.arc_ahead(Ahead);
        }
    }
    /// <summary>As the program loads: the window uses the player's own part before the engine is first asked for.</summary>
    [System.Runtime.CompilerServices.ModuleInitializer]
    internal static void Register() => System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(PlayerEngine).TypeHandle);
    static PlayerEngine() => NativeLibrary.SetDllImportResolver(typeof(PlayerEngine).Assembly, (name, _, _) =>
    {
        if (name != Native.Lib) return 0;
        var dir = _dir ?? Find() ?? "";
        NativeLibrary.Load(Path.Combine(dir, "lib", "libvlccore.dylib")); // (it leans on this, and finds it only once it's loaded)
        return NativeLibrary.Load(Path.Combine(dir, "plugins", "libarctolite_display_plugin.dylib"));
    });

    /// <summary>In the app; for the checks, where the build put it together.</summary>
    static string? Find()
    {
        var own = Path.Combine(Storage.Resources, "vlc"); if (Directory.Exists(own)) return own;
        for (var d = AppContext.BaseDirectory; d is not null; d = Path.GetDirectoryName(d.TrimEnd('/'))) { var p = Path.Combine(d, "Apps", "Player", "obj", "vlc"); if (Directory.Exists(p)) return p; }
        return null;
    }

    // time-stretch: voices keep their pitch at 0.25×–4×. The statistics are for the frame rate counter (frames VLC gave up on).
    static readonly string[] BaseArgs = { "--no-video-title-show", "--no-osd", "--quiet", "--stats", "--no-snapshot-preview", "--audio-time-stretch", "--audio-desync=" + Ahead };

    /// <summary>More of them, for the off-screen checks (no sound: somebody may be at the Mac).</summary>
    internal static string[] CheckArgs { get; set; } = [];

    /// <summary>
    /// A separate engine instance with extra options (subtitle look): VLC only reads those when an instance is made, so
    /// a window whose options differ from the defaults gets its own. The caller disposes it after its players.
    /// </summary>
    public static async Task<LibVLC> CreateAsync(IReadOnlyList<string> extraArgs)
    {
        await GetAsync().ConfigureAwait(false);
        return await Task.Run(() => new LibVLC([.. BaseArgs, .. CheckArgs, .. extraArgs])).ConfigureAwait(false);
    }
    public static void Dispose(LibVLC? vlc) => vlc?.Dispose();

    public static readonly string[] PlaylistExtensions = { ".m3u", ".m3u8", ".pls" };
    public static bool IsPlaylist(string path) => PlaylistExtensions.Contains(Path.GetExtension(path).ToLowerInvariant());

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

    /// <summary>Types offered as "Open with" and for the default player (leaves out the ambiguous ones).</summary>
    public static IEnumerable<string> AllExtensions => Video.Concat(Audio).Where(e => !Ambiguous.Contains(e));

    public static bool IsMedia(string path) { var e = Path.GetExtension(path); return Video.Contains(e) || Audio.Contains(e); }
    public static IReadOnlyCollection<string> AudioExtensions => Audio;
    public static bool IsAudio(string path) => Audio.Contains(Path.GetExtension(path));
    public static bool IsSubtitle(string path) => SubtitleExtensions.Contains(Path.GetExtension(path).ToLowerInvariant());
    /// <summary>For macOS' file window.</summary>
    public static string[] Pickable => Video.Concat(Audio).Concat(PlaylistExtensions).Select(e => e[1..]).ToArray();
}
