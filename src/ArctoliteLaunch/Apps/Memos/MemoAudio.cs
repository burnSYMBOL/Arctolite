using System.Runtime.InteropServices;
using Arctolite.Core.Apps.Memos;
using Arctolite.Services;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage;

namespace Arctolite.UI.Apps.Memos;

/// <summary>
/// Voice Memos' file work, all off the UI thread, on Windows' own media stack: decoding a recording to WAV
/// (Windows.Media.Transcoding.MediaTranscoder) for its waveform, enhance and transcription; trimming without decoding
/// (the transcoder's trim); and encoding edited audio back to AAC (.m4a).
/// </summary>
public static class MemoAudio
{
    /// <summary>Recordings longer than this aren't decoded whole for Enhance / Delete Selection (memory).</summary>
    public static readonly TimeSpan EditLimit = TimeSpan.FromMinutes(45);
    /// <summary>Sample rate used when audio is decoded for editing (plenty for speech, a third of 48 kHz's memory).</summary>
    public const int EditRate = 32000;

    /// <summary>The voice-memo encoding: AAC in .m4a, mono, 128 kbit/s (falls back to Windows' stereo default if refused).</summary>
    public static MediaEncodingProfile M4a(bool mono = true)
    {
        var p = MediaEncodingProfile.CreateM4a(AudioEncodingQuality.High);
        if (mono && p.Audio is { } a) { a.ChannelCount = 1; a.Bitrate = 128000; }
        return p;
    }

    /// <summary>16-bit PCM WAV at a rate and channel count.</summary>
    public static MediaEncodingProfile WavProfile(int rate, int channels = 1)
    {
        var p = MediaEncodingProfile.CreateWav(AudioEncodingQuality.High);
        p.Audio = AudioEncodingProperties.CreatePcm((uint)rate, (uint)channels, 16);
        return p;
    }

    static async Task<StorageFile> CreateFile(string path)
    {
        var dir = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(dir);
        var folder = await StorageFolder.GetFolderFromPathAsync(dir);
        return await folder.CreateFileAsync(Path.GetFileName(path), CreationCollisionOption.ReplaceExisting);
    }

    /// <summary>Re-encodes <paramref name="source"/> into <paramref name="dest"/>, optionally keeping only start..end seconds.</summary>
    public static async Task Transcode(string source, string dest, MediaEncodingProfile profile, double? start = null, double? end = null, CancellationToken ct = default)
    {
        var src = await StorageFile.GetFileFromPathAsync(source);
        var dst = await CreateFile(dest);
        var t = new MediaTranscoder();
        if (start is > 0) t.TrimStartTime = TimeSpan.FromSeconds(start.Value);
        if (end is { } e)
        {
            // TrimStopTime is how much to cut off the end, measured from the end of the file.
            double length = await DurationOf(source);
            if (length > 0 && e < length) t.TrimStopTime = TimeSpan.FromSeconds(Math.Max(0, length - e));
        }
        var prep = await t.PrepareFileTranscodeAsync(src, dst, profile);
        if (!prep.CanTranscode)
        {
            try { await dst.DeleteAsync(); } catch { }
            throw new InvalidOperationException("Windows couldn't convert this recording (" + prep.FailureReason + ").");
        }
        await prep.TranscodeAsync().AsTask(ct);
    }

    /// <summary>The file's length from Windows' properties (0 when unknown).</summary>
    public static async Task<double> DurationOf(string path)
    {
        try
        {
            var f = await StorageFile.GetFileFromPathAsync(path);
            var props = await f.Properties.GetMusicPropertiesAsync();
            return props.Duration.TotalSeconds;
        }
        catch (Exception ex) { Log.Info("Memo length: " + ex.Message); return 0; }
    }

    /// <summary>A temporary file in the app's cache folder (deleted by the caller).</summary>
    public static string TempFile(string ext) => Path.Combine(CacheDir, "tmp-" + Guid.NewGuid().ToString("N")[..10] + ext);

    public static string CacheDir
    {
        get
        {
            var d = Path.Combine(AppHost.DataDir(MemosApp.Info), "cache");
            try { Directory.CreateDirectory(d); } catch { }
            return d;
        }
    }

    /// <summary>Decodes to a mono WAV at <paramref name="rate"/> and runs <paramref name="use"/> on it (the WAV is deleted after).</summary>
    public static async Task<T> WithWav<T>(string source, int rate, Func<Stream, T> use, CancellationToken ct = default)
    {
        var tmp = TempFile(".wav");
        try
        {
            await Transcode(source, tmp, WavProfile(rate), ct: ct);
            return await Task.Run(() =>
            {
                using var s = new FileStream(tmp, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
                return use(s);
            }, ct);
        }
        finally { try { File.Delete(tmp); } catch { } }
    }

    /// <summary>The waveform peaks (from the cache, else decoded at 8 kHz and cached).</summary>
    public static async Task<float[]> PeaksAsync(Memo m, string path)
    {
        var cache = PeaksPath(m);
        try { if (File.Exists(cache) && Waveform.Load(await File.ReadAllBytesAsync(cache)) is { } cached) return cached; }
        catch { }
        var peaks = await WithWav(path, 8000, s => Waveform.PeaksFromWav(s));
        SavePeaks(m, peaks);
        return peaks;
    }

    public static string PeaksPath(Memo m) => Path.Combine(CacheDir, m.Id + ".peaks");
    public static string EnhancedPath(Memo m) => Path.Combine(CacheDir, m.Id + ".enhanced.m4a");

    public static void SavePeaks(Memo m, float[] peaks)
    {
        try { File.WriteAllBytes(PeaksPath(m), Waveform.Save(peaks)); }
        catch (Exception ex) { Log.Info("Memo peaks: " + ex.Message); }
    }

    /// <summary>Forgets the cached waveform and enhanced copy (after the audio changed or the memo is gone).</summary>
    public static void DropCache(Memo m)
    {
        foreach (var p in new[] { PeaksPath(m), EnhancedPath(m) }) { try { File.Delete(p); } catch { } }
    }

    /// <summary>Decodes the whole recording (for edits). Throws when it's longer than <see cref="EditLimit"/>.</summary>
    public static async Task<PcmAudio> DecodeAsync(string path, CancellationToken ct = default)
    {
        var length = await DurationOf(path);
        if (length > EditLimit.TotalSeconds) throw new InvalidOperationException($"This recording is longer than {EditLimit.TotalMinutes:0} minutes, too long to edit this way.");
        return await WithWav(path, EditRate, Wav.Read, ct);
    }

    /// <summary>Encodes mono samples to an .m4a file.</summary>
    public static async Task EncodeAsync(PcmAudio audio, string dest, CancellationToken ct = default)
    {
        var tmp = TempFile(".wav");
        try
        {
            await File.WriteAllBytesAsync(tmp, await Task.Run(() => Wav.Write(audio), ct), ct);
            try { await Transcode(tmp, dest, M4a(), ct: ct); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Log.Info("Mono AAC refused, using the default: " + ex.Message);
                await Transcode(tmp, dest, M4a(mono: false), ct: ct);
            }
        }
        finally { try { File.Delete(tmp); } catch { } }
    }

    /// <summary>Makes (or reuses) the enhanced copy used while "Enhance" is on.</summary>
    public static async Task<string> EnhancedAsync(Memo m, string path, CancellationToken ct = default)
    {
        var dest = EnhancedPath(m);
        if (File.Exists(dest) && File.GetLastWriteTimeUtc(dest) >= File.GetLastWriteTimeUtc(path)) return dest;
        var pcm = await DecodeAsync(path, ct);
        var cleaned = await Task.Run(() => new PcmAudio(Enhance.Process(pcm.Samples, pcm.SampleRate), pcm.SampleRate), ct);
        await EncodeAsync(cleaned, dest, ct);
        return dest;
    }

    /// <summary>Keeps start..end (no decoding: the transcoder trims and re-encodes).</summary>
    public static Task TrimAsync(string source, string dest, double start, double end, CancellationToken ct = default) =>
        TranscodeWithFallback(source, dest, start, end, ct);

    static async Task TranscodeWithFallback(string source, string dest, double? start, double? end, CancellationToken ct)
    {
        try { await Transcode(source, dest, M4a(), start, end, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.Info("Trim with mono AAC: " + ex.Message);
            await Transcode(source, dest, M4a(mono: false), start, end, ct);
        }
    }

    /// <summary>Removes start..end and joins what's either side.</summary>
    public static async Task DeleteRangeAsync(string source, string dest, double start, double end, CancellationToken ct = default)
    {
        var pcm = await DecodeAsync(source, ct);
        int a = Math.Clamp((int)(start * pcm.SampleRate), 0, pcm.Samples.Length);
        int b = Math.Clamp((int)(end * pcm.SampleRate), a, pcm.Samples.Length);
        var joined = new float[pcm.Samples.Length - (b - a)];
        Array.Copy(pcm.Samples, 0, joined, 0, a);
        Array.Copy(pcm.Samples, b, joined, a, pcm.Samples.Length - b);
        // A 10 ms fade out and in at the joint so it doesn't click.
        int ramp = Math.Min(pcm.SampleRate / 100, Math.Min(a, joined.Length - a));
        for (int i = 0; i < ramp; i++)
        {
            float g = i / (float)ramp;
            if (a - 1 - i >= 0) joined[a - 1 - i] *= g;
            if (a + i < joined.Length) joined[a + i] *= g;
        }
        await EncodeAsync(new PcmAudio(joined, pcm.SampleRate), dest, ct);
    }

    // ───────── reading microphone frames ─────────

    [ComImport, Guid("5B0D3235-4DBA-4D44-865E-8F1D0E4FD04D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMemoryBufferByteAccess
    {
        void GetBuffer(out IntPtr buffer, out uint capacity);
    }

    /// <summary>
    /// Copies an AudioGraph frame (32-bit float, interleaved) out as mono floats. Returns the number of mono samples
    /// written to <paramref name="mono"/> (resized as needed).
    /// </summary>
    public static int ReadFrame(Windows.Media.AudioFrame frame, int channels, ref float[] mono, ref float[] raw)
    {
        using var buffer = frame.LockBuffer(Windows.Media.AudioBufferAccessMode.Read);
        using var reference = buffer.CreateReference();
        var access = WinRT.CastExtensions.As<IMemoryBufferByteAccess>(reference);
        access.GetBuffer(out var ptr, out var capacity);
        int bytes = (int)Math.Min(capacity, buffer.Length);
        int floats = bytes / 4;
        if (floats <= 0 || ptr == IntPtr.Zero) return 0;
        if (raw.Length < floats) raw = new float[floats];
        Marshal.Copy(ptr, raw, 0, floats);
        channels = Math.Max(1, channels);
        int n = floats / channels;
        if (mono.Length < n) mono = new float[n];
        for (int i = 0; i < n; i++)
        {
            float sum = 0;
            for (int c = 0; c < channels; c++) sum += raw[i * channels + c];
            mono[i] = sum / channels;
        }
        return n;
    }
}
