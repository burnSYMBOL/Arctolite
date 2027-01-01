using System.Runtime.InteropServices;
using Arctolite.Core.Apps.Memos;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Memos;

public enum SoundKind { Wav, M4a, Mp3 }

/// <summary>The app's own library (Native/ArctoliteMemos.m): microphone, sound files, speech to text. It lies beside the program.</summary>
static unsafe partial class Mem
{
    const string Lib = "arctolitememos";
    [LibraryImport(Lib)] internal static partial void mem_free(nint p);
    [LibraryImport(Lib)] public static partial int mem_access(int speech);
    [LibraryImport(Lib)] internal static partial void mem_ask(int speech, long n, delegate* unmanaged<long, int, void> f);
    [LibraryImport(Lib)] internal static partial nint mem_microphones();
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] public static partial nint mem_record(string path, string mic, string? stand, double speed, int channels, delegate* unmanaged<float*, int, byte*, void> f, out nint why);
    [LibraryImport(Lib)] internal static partial nint mem_pause(nint p, int on);
    [LibraryImport(Lib)] public static partial double mem_seconds(nint p);
    [LibraryImport(Lib)] public static partial void mem_stop(nint p);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] public static partial double mem_length(string path);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] internal static partial nint mem_convert(string from, string to, double rate, int aac, double start, double end, int* cancel);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] internal static partial nint mem_join(string[] from, double[] starts, double[] ends, int count, string to, int kind, string title, float[]? gains, int gainCount, double perSecond, int* state);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] internal static partial nint mem_reads(string path, double seconds);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] public static partial int mem_channels(string path);
    [LibraryImport(Lib)] internal static partial nint mem_languages();
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] internal static partial nint mem_live(string language, long n, delegate* unmanaged<long, byte*, void> f);
    [LibraryImport(Lib)] internal static partial void mem_live_hear(nint p, float* s, int n);
    [LibraryImport(Lib)] internal static partial void mem_live_end(nint p);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] public static partial int mem_speech_language(string language);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] internal static partial nint mem_speech(string language, short* samples, int count, out nint why);

    /// <summary>A text of the library's, then freed. Null: there is none.</summary>
    public static string? Take(nint p) { if (p == 0) return null; var s = Marshal.PtrToStringUTF8(p); mem_free(p); return s; }
    public static string? Pause(nint p, bool on) => Take(mem_pause(p, on ? 1 : 0));
    public static List<MicInfo> Microphones() => (Take(mem_microphones()) ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split('\t')).Where(p => p.Length == 3).Select(p => new MicInfo(p[0], p[1], p[2] == "1")).OrderByDescending(m => m.IsDefault).ThenBy(m => m.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    public static string? Speech(string language, ReadOnlySpan<short> samples, out string? why) { fixed (short* s = samples) { var r = Take(mem_speech(language, s, samples.Length, out var no)); why = Take(no); return r; } }
    public static void Convert(string from, string to, double rate, bool aac, double start, double end, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested(); var stop = (int*)NativeMemory.AllocZeroed(4);
        try { using var r = ct.Register(p => *(int*)(nint)p! = 1, (nint)stop); var why = Take(mem_convert(from, to, rate, aac ? 1 : 0, start, end, stop)); r.Dispose(); ct.ThrowIfCancellationRequested(); if (why is not null) throw new IOException(why); }
        finally { NativeMemory.Free(stop); }
    }

    /// <summary>Null: the file is about that long and can be read to its end. Else why not.</summary>
    public static string? Reads(string path, double seconds) => Take(mem_reads(path, seconds));
    /// <summary>Writes pieces of sound files into one new file, a little at a time. An end of 0: to the file's end.</summary>
    public static void Join(IReadOnlyList<(string Path, double Start, double End)> parts, string to, SoundKind kind, string title, float[]? gains, IProgress<double>? progress, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested(); var state = (int*)NativeMemory.AllocZeroed(8); using var tick = progress is null ? null : new Timer(p => progress.Report(((int*)(nint)p!)[1] / 1000.0), (nint)state, 250, 250);
        try { using var r = ct.Register(p => *(int*)(nint)p! = 1, (nint)state); var why = Take(mem_join(parts.Select(p => p.Path).ToArray(), parts.Select(p => p.Start).ToArray(), parts.Select(p => p.End).ToArray(), parts.Count, to, (int)kind, title, gains, gains?.Length ?? 0, EnhancePlan.PerSecond, state)); r.Dispose(); ct.ThrowIfCancellationRequested(); if (why is not null) throw new IOException(why); }
        finally { if (tick is not null) { using var over = new ManualResetEvent(false); if (tick.Dispose(over)) over.WaitOne(); } NativeMemory.Free(state); }
    }

    static readonly Dictionary<long, TaskCompletionSource<int>> Asked = new(); static long _n;
    /// <summary>Has macOS ask for the microphone or speech recognition (it asks once ever). 2: yes.</summary>
    public static Task<int> Ask(bool speech) { var t = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously); long n; lock (Asked) Asked[n = ++_n] = t; mem_ask(speech ? 1 : 0, n, &OnAnswer); return t.Task; }
    [UnmanagedCallersOnly] static void OnAnswer(long n, int access) { TaskCompletionSource<int>? t; lock (Asked) Asked.Remove(n, out t); t?.TrySetResult(access); }
}
