using System.Buffers.Binary;
using System.Text;

namespace Arctolite.Core.Apps.Memos;

/// <summary>A WAV file's format: 1 PCM, 3 float; and how many bytes of samples follow the header.</summary>
public sealed record WavFormat(int Format, int Channels, int SampleRate, int Bits, long DataLength)
{
    public double Duration => SampleRate > 0 && Channels > 0 && Bits > 0 ? DataLength / (double)(SampleRate * Channels * (Bits / 8)) : 0;
}

/// <summary>Mono audio as floats (-1..1) at a sample rate.</summary>
public sealed record PcmAudio(float[] Samples, int SampleRate)
{
    public double Duration => SampleRate > 0 ? Samples.Length / (double)SampleRate : 0;
}

/// <summary>
/// WAV files: reads 8/16/24/32-bit PCM and 32/64-bit float (any channel count, mixed down to mono) and writes 16-bit
/// mono PCM. Voice Memos decodes recordings to WAV with Windows' transcoder and reads them here.
/// </summary>
public static class Wav
{
    public static PcmAudio Read(byte[] data) => Read(new MemoryStream(data, false));

    public static PcmAudio Read(Stream s)
    {
        var f = Header(s);
        var bytes = new byte[(int)Math.Min(f.DataLength, int.MaxValue)];
        int got = 0;
        while (got < bytes.Length) { int n = s.Read(bytes, got, bytes.Length - got); if (n <= 0) break; got += n; }
        if (got < bytes.Length) Array.Resize(ref bytes, got);
        return new PcmAudio(ToMono(bytes, f.Format, f.Channels, f.Bits), f.SampleRate);
    }

    /// <summary>
    /// Reads the header and leaves the stream at the first sample. <see cref="WavFormat.DataLength"/> is what's
    /// actually there (files still being written, or written by a recorder that crashed, may say 0 or too much).
    /// </summary>
    public static WavFormat Header(Stream s)
    {
        using var r = new BinaryReader(s, Encoding.ASCII, leaveOpen: true);
        if (Tag(r) != "RIFF") throw new FormatException("Not a WAV file.");
        r.ReadUInt32();
        if (Tag(r) != "WAVE") throw new FormatException("Not a WAV file.");
        int format = 0, channels = 0, rate = 0, bits = 0;
        while (s.Position + 8 <= s.Length)
        {
            var id = Tag(r);
            long size = r.ReadUInt32();
            long next = s.Position + size + (size & 1);
            if (id == "fmt ")
            {
                format = r.ReadUInt16();
                channels = r.ReadUInt16();
                rate = r.ReadInt32();
                r.ReadInt32();
                r.ReadUInt16();
                bits = r.ReadUInt16();
                if (format == 0xFFFE && size >= 40)
                {
                    r.ReadUInt16(); r.ReadUInt16(); r.ReadUInt32();
                    format = r.ReadUInt16(); // the sub-format GUID starts with the real format tag
                }
            }
            else if (id == "data")
            {
                if (channels <= 0 || bits <= 0) throw new FormatException("The WAV file has no format.");
                long avail = Math.Min(size == 0 || size == uint.MaxValue ? s.Length - s.Position : size, s.Length - s.Position);
                return new WavFormat(format, channels, rate, bits, avail);
            }
            if (next > s.Length) break;
            s.Position = next;
        }
        throw new FormatException("The WAV file has no audio.");
    }

    /// <summary>
    /// Streams the samples (mono) in blocks, so long recordings never sit in memory whole: <paramref name="block"/>
    /// gets a buffer and how many samples in it are valid.
    /// </summary>
    public static WavFormat ReadBlocks(Stream s, Action<float[], int> block, int blockSamples = 65536)
    {
        var f = Header(s);
        int frame = f.Bits / 8 * f.Channels;
        if (frame <= 0) return f;
        var bytes = new byte[blockSamples * frame];
        long left = f.DataLength;
        while (left >= frame)
        {
            int want = (int)Math.Min(bytes.Length, left - left % frame);
            int got = 0;
            while (got < want) { int n = s.Read(bytes, got, want - got); if (n <= 0) break; got += n; }
            got -= got % frame;
            if (got <= 0) break;
            var mono = ToMono(got == bytes.Length ? bytes : bytes[..got], f.Format, f.Channels, f.Bits);
            block(mono, mono.Length);
            left -= got;
        }
        return f;
    }

    static string Tag(BinaryReader r) => Encoding.ASCII.GetString(r.ReadBytes(4));

    static float[] ToMono(byte[] b, int format, int channels, int bits)
    {
        int bps = bits / 8;
        int frame = bps * channels;
        if (frame <= 0) return Array.Empty<float>();
        int n = b.Length / frame;
        var o = new float[n];
        bool isFloat = format == 3;
        for (int i = 0; i < n; i++)
        {
            double sum = 0;
            int p = i * frame;
            for (int c = 0; c < channels; c++, p += bps)
            {
                sum += (isFloat, bits) switch
                {
                    (true, 32) => BitConverter.ToSingle(b, p),
                    (true, 64) => BitConverter.ToDouble(b, p),
                    (_, 8) => (b[p] - 128) / 128.0,
                    (_, 16) => BinaryPrimitives.ReadInt16LittleEndian(b.AsSpan(p)) / 32768.0,
                    (_, 24) => ((b[p] | b[p + 1] << 8 | (sbyte)b[p + 2] << 16)) / 8388608.0,
                    (_, 32) => BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(p)) / 2147483648.0,
                    _ => 0,
                };
            }
            o[i] = (float)Math.Clamp(sum / channels, -1, 1);
        }
        return o;
    }

    /// <summary>16-bit mono PCM WAV.</summary>
    public static byte[] Write(PcmAudio a)
    {
        using var ms = new MemoryStream(44 + a.Samples.Length * 2);
        using var w = new BinaryWriter(ms);
        int dataLen = a.Samples.Length * 2;
        w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + dataLen); w.Write(Encoding.ASCII.GetBytes("WAVE"));
        w.Write(Encoding.ASCII.GetBytes("fmt ")); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(a.SampleRate); w.Write(a.SampleRate * 2); w.Write((short)2); w.Write((short)16);
        w.Write(Encoding.ASCII.GetBytes("data")); w.Write(dataLen);
        foreach (var s in a.Samples) w.Write((short)Math.Round(Math.Clamp(s, -1f, 1f) * 32767));
        w.Flush();
        return ms.ToArray();
    }

    /// <summary>16-bit mono PCM bytes (no header), for speech recognition.</summary>
    public static byte[] Pcm16(float[] samples)
    {
        var b = new byte[samples.Length * 2];
        for (int i = 0; i < samples.Length; i++) BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(i * 2), (short)Math.Round(Math.Clamp(samples[i], -1f, 1f) * 32767));
        return b;
    }

    /// <summary>Linear resampling to another rate (good enough for speech recognition and waveforms).</summary>
    public static PcmAudio Resample(PcmAudio a, int rate)
    {
        if (a.SampleRate == rate || a.Samples.Length == 0) return a;
        int n = (int)((long)a.Samples.Length * rate / a.SampleRate);
        var o = new float[n];
        double step = a.SampleRate / (double)rate;
        for (int i = 0; i < n; i++)
        {
            double x = i * step;
            int j = (int)x;
            double f = x - j;
            float s0 = a.Samples[Math.Min(j, a.Samples.Length - 1)], s1 = a.Samples[Math.Min(j + 1, a.Samples.Length - 1)];
            o[i] = (float)(s0 + (s1 - s0) * f);
        }
        return new PcmAudio(o, rate);
    }
}

/// <summary>
/// The waveform: the loudest sample in each slice of the recording (<see cref="PerSecond"/> slices a second), cached
/// beside the memo, and drawn by squeezing those peaks into as many bars as fit.
/// </summary>
public static class Waveform
{
    public const int PerSecond = 50;

    /// <summary>Peak amplitude (0..1) of each slice of <c>rate / perSecond</c> samples.</summary>
    public static float[] Peaks(ReadOnlySpan<float> samples, int sampleRate, int perSecond = PerSecond)
    {
        if (sampleRate <= 0 || perSecond <= 0 || samples.Length == 0) return Array.Empty<float>();
        int slice = Math.Max(1, sampleRate / perSecond);
        int n = (samples.Length + slice - 1) / slice;
        var peaks = new float[n];
        for (int i = 0; i < n; i++)
        {
            int start = i * slice, end = Math.Min(samples.Length, start + slice);
            float max = 0;
            for (int j = start; j < end; j++) { float v = Math.Abs(samples[j]); if (v > max) max = v; }
            peaks[i] = Math.Min(1f, max);
        }
        return peaks;
    }

    /// <summary>Peaks of a WAV file read in blocks (any length).</summary>
    public static float[] PeaksFromWav(Stream wav, int perSecond = PerSecond)
    {
        long start = wav.Position;
        var acc = new PeakAccumulator(Wav.Header(wav).SampleRate, perSecond);
        wav.Position = start;
        Wav.ReadBlocks(wav, (buf, n) => acc.Add(buf.AsSpan(0, n)));
        return acc.Peaks.ToArray();
    }

    /// <summary>Peaks from 16-bit little-endian PCM bytes (mono), as captured from the microphone.</summary>
    public static float[] PeaksPcm16(ReadOnlySpan<byte> pcm, int sampleRate, int perSecond = PerSecond)
    {
        var f = new float[pcm.Length / 2];
        for (int i = 0; i < f.Length; i++) f[i] = BinaryPrimitives.ReadInt16LittleEndian(pcm.Slice(i * 2)) / 32768f;
        return Peaks(f, sampleRate, perSecond);
    }

    /// <summary>Squeezes (max of each group) or stretches peaks to exactly <paramref name="bars"/> values.</summary>
    public static float[] Bars(IReadOnlyList<float> peaks, int bars)
    {
        if (bars <= 0) return Array.Empty<float>();
        var o = new float[bars];
        if (peaks.Count == 0) return o;
        for (int b = 0; b < bars; b++)
        {
            int start = (int)((long)b * peaks.Count / bars);
            int end = Math.Max(start + 1, (int)((long)(b + 1) * peaks.Count / bars));
            float max = 0;
            for (int i = start; i < end && i < peaks.Count; i++) max = Math.Max(max, peaks[i]);
            o[b] = max;
        }
        return o;
    }

    /// <summary>Bar heights for display: quiet speech still shows (a gentle curve), silence is a dot.</summary>
    public static double Height(float peak, double max, double min = 2)
    {
        var v = Math.Sqrt(Math.Clamp(peak, 0, 1));
        return Math.Max(min, v * max);
    }

    /// <summary>The cached peaks file: a small header and one byte per peak.</summary>
    public static byte[] Save(float[] peaks)
    {
        var b = new byte[8 + peaks.Length];
        Encoding.ASCII.GetBytes("AWF1").CopyTo(b, 0);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(4), PerSecond);
        for (int i = 0; i < peaks.Length; i++) b[8 + i] = (byte)Math.Round(Math.Clamp(peaks[i], 0, 1) * 255);
        return b;
    }

    public static float[]? Load(byte[] b)
    {
        if (b.Length < 8 || Encoding.ASCII.GetString(b, 0, 4) != "AWF1" || BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(4)) != PerSecond) return null;
        var p = new float[b.Length - 8];
        for (int i = 0; i < p.Length; i++) p[i] = b[8 + i] / 255f;
        return p;
    }

    /// <summary>The input level meter (0..1) for a block of samples: RMS on a 60 dB scale.</summary>
    public static double Level(ReadOnlySpan<float> samples)
    {
        if (samples.Length == 0) return 0;
        double sum = 0;
        foreach (var s in samples) sum += s * s;
        double rms = Math.Sqrt(sum / samples.Length);
        if (rms <= 1e-6) return 0;
        double db = 20 * Math.Log10(rms);
        return Math.Clamp((db + 60) / 60, 0, 1);
    }
}

/// <summary>
/// Builds peaks from audio arriving in blocks of any size (the microphone while recording, a file being read):
/// one peak per <c>rate / perSecond</c> samples.
/// </summary>
public sealed class PeakAccumulator
{
    readonly int _perSecond;
    int _slice, _count;
    float _max;
    public List<float> Peaks { get; } = new();

    public PeakAccumulator(int sampleRate, int perSecond = Waveform.PerSecond)
    {
        _perSecond = perSecond;
        SampleRate = sampleRate;
    }

    /// <summary>The rate can be set once the first audio arrives (it isn't always known up front).</summary>
    public int SampleRate
    {
        get => _slice * _perSecond;
        set => _slice = Math.Max(1, value / _perSecond);
    }

    public void Add(ReadOnlySpan<float> mono)
    {
        foreach (var v in mono)
        {
            float a = Math.Abs(v);
            if (a > _max) _max = a;
            if (++_count >= _slice) { Peaks.Add(Math.Min(1f, _max)); _max = 0; _count = 0; }
        }
    }
}

/// <summary>Quiet stretches (for "Skip Silence"): found from the peaks, skipped while playing.</summary>
public static class Silence
{
    /// <summary>Runs of peaks below <paramref name="threshold"/> lasting at least <paramref name="minSeconds"/>, as (start, end) seconds.
    /// A little sound is kept at each edge (<paramref name="keep"/> seconds) so words aren't clipped.</summary>
    public static List<(double Start, double End)> Find(IReadOnlyList<float> peaks, int perSecond, double threshold = 0.03, double minSeconds = 1.0, double keep = 0.25)
    {
        var list = new List<(double, double)>();
        int i = 0;
        while (i < peaks.Count)
        {
            if (peaks[i] >= threshold) { i++; continue; }
            int j = i;
            while (j < peaks.Count && peaks[j] < threshold) j++;
            double s = i / (double)perSecond + (i == 0 ? 0 : keep), e = j / (double)perSecond - (j >= peaks.Count ? 0 : keep);
            if ((j - i) / (double)perSecond >= minSeconds && e > s) list.Add((s, e));
            i = j;
        }
        return list;
    }

    /// <summary>Where to jump to when <paramref name="position"/> is inside a quiet stretch (null: keep playing).</summary>
    public static double? SkipTarget(IReadOnlyList<(double Start, double End)> quiet, double position)
    {
        foreach (var (s, e) in quiet)
        {
            if (position >= s && position < e - 0.05) return e;
            if (s > position) break;
        }
        return null;
    }

    /// <summary>Seconds saved by skipping.</summary>
    public static double Saved(IReadOnlyList<(double Start, double End)> quiet) => quiet.Sum(q => q.End - q.Start);
}

/// <summary>
/// "Enhance": a gentle cleanup for speech. A noise gate turns down the background between words (the floor is
/// estimated from the quietest tenth of the recording), then the whole recording is normalised so its loudest
/// point is just under full scale.
/// </summary>
public static class Enhance
{
    public static float[] Process(float[] input, int sampleRate, double targetPeak = 0.89, double gateReduction = 0.15)
    {
        if (input.Length == 0) return input;
        var o = (float[])input.Clone();
        int frame = Math.Max(1, sampleRate / 50); // 20 ms
        int frames = (o.Length + frame - 1) / frame;
        var rms = new double[frames];
        for (int f = 0; f < frames; f++)
        {
            int s = f * frame, e = Math.Min(o.Length, s + frame);
            double sum = 0;
            for (int i = s; i < e; i++) sum += o[i] * (double)o[i];
            rms[f] = Math.Sqrt(sum / Math.Max(1, e - s));
        }
        var sorted = rms.OrderBy(x => x).ToArray();
        double floor = sorted[Math.Min(sorted.Length - 1, sorted.Length / 10)];
        double loud = sorted[Math.Min(sorted.Length - 1, sorted.Length * 9 / 10)];
        // Only gate when there's a clear gap between background and speech.
        if (loud > floor * 3 && loud > 1e-4)
        {
            double open = floor * 2.5;
            double gain = 1, attack = 0.5, release = 0.08;
            for (int f = 0; f < frames; f++)
            {
                double want = rms[f] >= open ? 1 : gateReduction;
                gain += (want - gain) * (want > gain ? attack : release);
                int s = f * frame, e = Math.Min(o.Length, s + frame);
                for (int i = s; i < e; i++) o[i] = (float)(o[i] * gain);
            }
        }
        float peak = 0;
        foreach (var v in o) peak = Math.Max(peak, Math.Abs(v));
        if (peak > 1e-4)
        {
            // Never boost more than 20× (it would only lift noise).
            double g = Math.Min(targetPeak / peak, 20);
            for (int i = 0; i < o.Length; i++) o[i] = (float)Math.Clamp(o[i] * g, -1, 1);
        }
        return o;
    }
}

/// <summary>The trim handles on the waveform: dragging, clamping and pixel/time conversion.</summary>
public static class TrimMath
{
    /// <summary>The shortest recording a trim may leave.</summary>
    public const double MinLength = 0.5;

    public static double TimeAt(double x, double width, double duration) =>
        width <= 0 || duration <= 0 ? 0 : Math.Clamp(x / width, 0, 1) * duration;

    public static double XAt(double time, double width, double duration) =>
        duration <= 0 ? 0 : Math.Clamp(time / duration, 0, 1) * width;

    /// <summary>Moves the start handle: stays at 0 or later and at least <see cref="MinLength"/> before the end.</summary>
    public static double MoveStart(double wanted, double end, double duration) =>
        Math.Clamp(wanted, 0, Math.Max(0, Math.Min(end, duration) - MinLength));

    /// <summary>Moves the end handle: stays within the recording and at least <see cref="MinLength"/> after the start.</summary>
    public static double MoveEnd(double wanted, double start, double duration) =>
        Math.Clamp(wanted, Math.Min(duration, start + MinLength), duration);

    /// <summary>A trim worth doing: it removes something and leaves enough.</summary>
    public static bool IsValid(double start, double end, double duration) =>
        duration > 0 && start >= 0 && end <= duration + 0.001 && end - start >= MinLength - 0.001 && (start > 0.05 || end < duration - 0.05);

    /// <summary>"Delete" the selection instead of keeping it: what's left is two pieces (start..a and b..end).</summary>
    public static double LengthAfterDelete(double start, double end, double duration) => Math.Max(0, duration - (end - start));

    /// <summary>The peaks for a trimmed recording (so the waveform doesn't need decoding again).</summary>
    public static float[] TrimPeaks(float[] peaks, int perSecond, double start, double end)
    {
        int a = Math.Clamp((int)Math.Floor(start * perSecond), 0, peaks.Length);
        int b = Math.Clamp((int)Math.Ceiling(end * perSecond), a, peaks.Length);
        return peaks[a..b];
    }
}
