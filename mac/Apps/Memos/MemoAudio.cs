using Arctolite.Core.Apps.Memos;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Memos;

/// <summary>
/// Voice Memos' file work, all off the UI thread, with macOS' own converters: decoding a recording to WAV for its waveform,
/// Enhance and transcription, and joining pieces of recordings (every edit is that). Nothing is ever held in memory whole.
/// </summary>
public static class MemoAudio
{
    /// <summary>The file's length (0 when macOS can't read it).</summary>
    public static Task<double> DurationOf(string path) => Task.Run(() => Mem.mem_length(path));

    /// <summary>A temporary file in the app's cache folder (deleted by the caller).</summary>
    public static string TempFile(string ext) => Path.Combine(CacheDir, "tmp-" + Guid.NewGuid().ToString("N")[..10] + ext);
    public static string CacheDir { get { var d = Path.Combine(AppHost.DataDir(MemosApp.Info), "cache"); try { Directory.CreateDirectory(d); } catch (IOException) { } return d; } }

    /// <summary>Decodes to a mono WAV at <paramref name="rate"/> and runs <paramref name="use"/> on it (the WAV is deleted after).</summary>
    public static Task<T> WithWav<T>(string source, int rate, Func<Stream, T> use, CancellationToken ct = default) => Task.Run(() =>
    {
        var tmp = TempFile(".wav");
        try { Mem.Convert(source, tmp, rate, false, 0, 0, ct); using var s = new FileStream(tmp, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16); return use(s); }
        finally { File.Delete(tmp); }
    }, ct);

    /// <summary>The waveform peaks (from the cache, else decoded at 8 kHz and cached).</summary>
    public static async Task<float[]> PeaksAsync(Memo m, string path)
    {
        var cache = PeaksPath(m);
        try { if (File.Exists(cache) && Waveform.Load(await File.ReadAllBytesAsync(cache)) is { } cached) return cached; } catch (IOException) { }
        var peaks = await WithWav(path, 8000, s => Waveform.PeaksFromWav(s));
        SavePeaks(m, peaks);
        return peaks;
    }

    public static string PeaksPath(Memo m) => Path.Combine(CacheDir, m.Id + ".peaks");
    public static string EnhancedPath(Memo m) => Path.Combine(CacheDir, m.Id + ".enhanced.m4a");
    public static void SavePeaks(Memo m, float[] peaks) { try { Storage.Put(PeaksPath(m), Waveform.Save(peaks)); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Info("Memo peaks: " + ex.Message); } }
    /// <summary>Forgets the cached waveform and enhanced copy (after the audio changed or the memo is gone).</summary>
    public static void DropCache(Memo m) { foreach (var p in new[] { PeaksPath(m), EnhancedPath(m) }) try { File.Delete(p); } catch (IOException) { } }

    /// <summary>How loud each moment is to be played for "Enhance": found by listening through the recording once.</summary>
    public static Task<float[]> GainsAsync(string path, CancellationToken ct = default) => WithWav(path, 32000, s => { var plan = new EnhancePlan(32000); Wav.ReadBlocks(s, (b, n) => { ct.ThrowIfCancellationRequested(); plan.Add(b.AsSpan(0, n)); }); return plan.Gains(); }, ct);

    /// <summary>Makes (or reuses) the enhanced copy used while "Enhance" is on.</summary>
    public static async Task<string> EnhancedAsync(Memo m, string path, CancellationToken ct = default)
    {
        var dest = EnhancedPath(m);
        if (File.Exists(dest)) { if (File.GetLastWriteTimeUtc(dest) >= File.GetLastWriteTimeUtc(path)) return dest; File.Delete(dest); }
        var gains = await GainsAsync(path, ct); var made = TempFile(".m4a");
        await JoinAsync([(path, 0, 0)], made, SoundKind.M4a, gains: gains, ct: ct);
        File.Move(made, dest, true);
        return dest;
    }

    /// <summary>Pieces of recordings into one new file, of any length, in little memory. A half-made file doesn't stay.</summary>
    public static Task JoinAsync(IReadOnlyList<(string Path, double Start, double End)> parts, string dest, SoundKind kind, string title = "", float[]? gains = null, IProgress<double>? progress = null, CancellationToken ct = default) => Task.Run(() => Mem.Join(parts, dest, kind, title, gains, progress, ct), ct);
}
