using System.Runtime.InteropServices;

namespace Arctolite.UI.Apps.Podcasts;

/// <summary>The app's own library (Native/ArctolitePodcasts.m): AVPlayer, Now Playing, power and network. It lies beside the program.</summary>
static unsafe partial class Pod
{
    const string Lib = "arctolitepodcasts";
    [LibraryImport(Lib)] public static partial nint pod_new(delegate* unmanaged<long, int, double, byte*, void> told, int muted);
    [LibraryImport(Lib)] public static partial void pod_free(nint p);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] public static partial int pod_open(nint p, long n, string where, int file, double at, int play, string? agent);
    /// <summary>The name and password for what's opened next, and the one host they're for (null: none).</summary>
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] public static partial void pod_login(nint p, string? host, int port, string? name, string? password);
    [LibraryImport(Lib)] public static partial void pod_let_go(nint p);
    [LibraryImport(Lib)] public static partial void pod_play(nint p);
    [LibraryImport(Lib)] public static partial void pod_pause(nint p);
    [LibraryImport(Lib)] public static partial void pod_rate(nint p, double r);
    [LibraryImport(Lib)] public static partial void pod_volume(nint p, double v);
    [LibraryImport(Lib)] public static partial void pod_seek(nint p, double at);
    [LibraryImport(Lib)] public static partial double pod_position(nint p);
    [LibraryImport(Lib)] public static partial double pod_running(nint p, int* keeps);
    [LibraryImport(Lib)] public static partial void pod_pump();
    [LibraryImport(Lib)] public static partial void pod_keys(delegate* unmanaged<int, double, void> pressed);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] public static partial void pod_now(string title, string show, string author, byte* art, int length);
    [LibraryImport(Lib)] public static partial void pod_now_at(int state, double at, double length, double rate);
    [LibraryImport(Lib)] public static partial int pod_facts();
    [LibraryImport(Lib)] public static partial void pod_skips(int back, int forward);
    [LibraryImport(Lib)] public static partial void pod_boost(nint p, int on);
    [LibraryImport(Lib)] public static partial double pod_boosted(nint p);
    [LibraryImport(Lib)] public static partial void pod_gaps(nint p, double* pairs, int count);
    [LibraryImport(Lib)] public static partial double pod_saved(nint p);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] public static partial void pod_watch(nint p, string title);
    [LibraryImport(Lib)] public static partial void pod_unwatch(nint p);
    [LibraryImport(Lib)] public static partial int pod_frame(nint p, nint to, int w, int h, int stride);
    [LibraryImport(Lib)] public static partial void pod_frames_off(nint p);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] private static partial int pod_silences(string path, double* pairs, int most, int* stop);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] private static partial nint pod_chapters(string where, int file, string? agent);
    [LibraryImport(Lib)] private static partial void pod_free_text(nint t);

    [LibraryImport(Lib)] public static partial int pod_speech_access();
    [LibraryImport(Lib)] private static partial void pod_speech_ask(long n, delegate* unmanaged<long, int, void> answered);
    [LibraryImport(Lib)] private static partial nint pod_speech_languages();
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] public static partial nint pod_ear_open(string path, out double seconds);
    [LibraryImport(Lib)] private static partial int pod_ear_read(nint ear, short* to, int want);
    [LibraryImport(Lib)] public static partial void pod_ear_close(nint ear);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] private static partial nint pod_speech(string language, short* samples, int count, out nint why);
    static string? Take(nint t) { if (t == 0) return null; var s = Marshal.PtrToStringUTF8(t); pod_free_text(t); return s; }
    static TaskCompletionSource<int>? _asked; [UnmanagedCallersOnly] static void Answered(long n, int a) => _asked?.TrySetResult(a);
    /// <summary>macOS asks whether the app may recognise speech: 1 no, 2 yes.</summary>
    public static Task<int> AskSpeech() { var t = _asked = new(TaskCreationOptions.RunContinuationsAsynchronously); pod_speech_ask(0, &Answered); return t.Task; }
    /// <summary>Languages recognised without the internet here ("en-US"). Takes a moment: not on the UI thread.</summary>
    public static List<string> SpeechLanguages() => (Take(pod_speech_languages()) ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList();
    public static int Read(nint ear, Span<short> to) { fixed (short* p = to) return pod_ear_read(ear, p, to.Length); }
    /// <summary>The words in a piece of 16 kHz sound, one a line: word, tab, start, tab, length. Waits: not on the UI thread.</summary>
    public static string? Speech(string language, ReadOnlySpan<short> s, out string? why) { fixed (short* p = s) { var r = Take(pod_speech(language, p, s.Length, out var no)); why = Take(no); return r; } }

    /// <summary>The pauses in a downloaded episode, as pairs of from and to; null when it can't be read. Takes some seconds: not on the UI thread.</summary>
    public static double[]? Silences(string path, CancellationToken stop)
    {
        const int Most = 20000; var all = new double[Most * 2]; int halt = 0; int* flag = &halt; nint at = (nint)flag; using var r = stop.Register(() => *(int*)at = 1);
        fixed (double* p = all) { int n = pod_silences(path, p, Most, flag); return n < 0 ? null : all[..(n * 2)]; }
    }
    /// <summary>Chapters inside an M4A or MP4 (a file or an address): start and title. Not on the UI thread.</summary>
    public static List<(double At, string Title)> ChaptersIn(string where, bool file, string? agent = null)
    {
        var t = pod_chapters(where, file ? 1 : 0, agent); if (t == 0) return []; var s = Marshal.PtrToStringUTF8(t) ?? ""; pod_free_text(t);
        return s.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split('\t', 2)).Where(l => l.Length == 2).Select(l => (double.Parse(l[0], System.Globalization.CultureInfo.InvariantCulture), l[1])).ToList();
    }
}
