using System.Globalization;

namespace Arctolite.Core.Apps.Recording;

public enum RecordQuality { Low, Standard, High }

/// <summary>What Arctolite Center's capture slot shows.</summary>
public enum CenterCaptureButton { Auto, Screenshot, Recording, Both }

/// <summary>What "record.toggle" records when it starts.</summary>
public enum RecordTarget { Ask, Screen, Window, Region }

/// <summary>Screen recording settings (recording.json).</summary>
public sealed class RecordingSettings
{
    /// <summary>Where recordings go ("" = Videos\Captures).</summary>
    public string Folder { get; set; } = "";
    public int Fps { get; set; } = 30;
    public RecordQuality Quality { get; set; } = RecordQuality.Standard;
    public bool SystemAudio { get; set; } = true;
    public bool Microphone { get; set; }
    public int CountdownSeconds { get; set; } = 3;
    public bool ShowCursor { get; set; } = true;
    /// <summary>Windows' yellow capture border (Windows 11 can turn it off; Windows 10 always shows it).</summary>
    public bool YellowBorder { get; set; } = true;
    /// <summary>Our own outline around a recorded region (never in the video).</summary>
    public bool RegionOutline { get; set; } = true;
    public RecordTarget Target { get; set; } = RecordTarget.Ask;
    public bool HotkeyEnabled { get; set; } = true;
    /// <summary>RegisterHotKey modifiers (1 Alt, 2 Ctrl, 4 Shift, 8 Win) and key: Ctrl+Alt+R.</summary>
    public int HotkeyModifiers { get; set; } = 3;
    public int HotkeyKey { get; set; } = 0x52;
    public CenterCaptureButton CenterButton { get; set; } = CenterCaptureButton.Auto;
}

/// <summary>Recording file names and places.</summary>
public static class RecordingFiles
{
    /// <summary>"Screen Recording 2026-12-05 at 14.03.22.mp4" (the same pattern as the Snipping Tool's).</summary>
    public static string FileName(DateTime when) =>
        "Screen Recording " + when.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + " at " + when.ToString("HH.mm.ss", CultureInfo.InvariantCulture) + ".mp4";

    /// <summary>A path in <paramref name="folder"/> that doesn't exist yet: "name.mp4", then "name (2).mp4", …</summary>
    public static string Unique(string folder, string fileName, Func<string, bool> exists)
    {
        var path = Path.Combine(folder, fileName);
        if (!exists(path)) return path;
        var stem = Path.GetFileNameWithoutExtension(fileName);
        var ext = Path.GetExtension(fileName);
        for (int i = 2; i < 10_000; i++)
        {
            path = Path.Combine(folder, $"{stem} ({i}){ext}");
            if (!exists(path)) return path;
        }
        return Path.Combine(folder, $"{stem} {Guid.NewGuid():N}{ext}");
    }

    /// <summary>The folder to use: the chosen one, else Videos\Captures.</summary>
    public static string FolderOrDefault(string? chosen, string videosFolder) =>
        string.IsNullOrWhiteSpace(chosen) ? Path.Combine(videosFolder, "Captures") : chosen;

    /// <summary>"0:07", "12:34", "1:02:03".</summary>
    public static string Elapsed(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        return t.TotalHours >= 1
            ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}"
            : $"{(int)t.TotalMinutes}:{t.Seconds:00}";
    }

    /// <summary>The video bit rate: bits per pixel per frame by quality, clamped to 2–80 Mbit/s.</summary>
    public static uint Bitrate(int width, int height, int fps, RecordQuality q)
    {
        double bpp = q switch { RecordQuality.Low => 0.05, RecordQuality.High => 0.16, _ => 0.09 };
        double bits = (double)width * height * Math.Clamp(fps, 1, 120) * bpp;
        return (uint)Math.Clamp(bits, 2_000_000, 80_000_000);
    }
}

/// <summary>Integer pixel rectangle.</summary>
public readonly record struct PixelRect(int X, int Y, int W, int H)
{
    public int Right => X + W;
    public int Bottom => Y + H;
}

/// <summary>Region and size maths for capture: H.264 wants even sizes; a region has to be inside one monitor.</summary>
public static class CaptureGeometry
{
    public const int MinSize = 64;

    /// <summary>Rounds down to even (H.264 4:2:0 needs even width and height), at least 2.</summary>
    public static int Even(int v) => Math.Max(2, v & ~1);

    /// <summary>
    /// A dragged selection (any corner order, screen pixels) → a region inside <paramref name="monitor"/>, relative to
    /// the monitor's top-left, with even width and height. Null when it's too small to record.
    /// </summary>
    public static PixelRect? Region(int x0, int y0, int x1, int y1, PixelRect monitor)
    {
        int l = Math.Max(Math.Min(x0, x1), monitor.X), t = Math.Max(Math.Min(y0, y1), monitor.Y);
        int r = Math.Min(Math.Max(x0, x1), monitor.Right), b = Math.Min(Math.Max(y0, y1), monitor.Bottom);
        int w = Even(r - l), h = Even(b - t);
        if (r - l < MinSize || b - t < MinSize) return null;
        return new PixelRect(l - monitor.X, t - monitor.Y, w, h);
    }

    /// <summary>
    /// The encoded video size: the captured size, scaled down (keeping its shape, even numbers) to fit within
    /// <paramref name="maxW"/> × <paramref name="maxH"/> — hardware H.264 encoders commonly stop at 4K.
    /// </summary>
    public static (int W, int H) FitWithin(int w, int h, int maxW = 3840, int maxH = 2160)
    {
        if (w <= 0 || h <= 0) return (Even(Math.Max(w, 2)), Even(Math.Max(h, 2)));
        // Compare as landscape so a portrait screen gets the same limit turned round.
        bool portrait = h > w;
        int lw = portrait ? h : w, lh = portrait ? w : h;
        double scale = Math.Min(1.0, Math.Min((double)maxW / lw, (double)maxH / lh));
        int ow = Even((int)Math.Floor(lw * scale)), oh = Even((int)Math.Floor(lh * scale));
        return portrait ? (oh, ow) : (ow, oh);
    }

    /// <summary>The part of a captured frame (contentW × contentH) to copy into an output of outW × outH at
    /// <paramref name="crop"/> (null: the top-left of the frame). Never outside either.</summary>
    public static PixelRect CopyBox(int contentW, int contentH, int outW, int outH, PixelRect? crop)
    {
        int x = crop?.X ?? 0, y = crop?.Y ?? 0;
        int w = Math.Min(outW, Math.Max(0, contentW - x));
        int h = Math.Min(outH, Math.Max(0, contentH - y));
        return new PixelRect(x, y, Math.Max(0, w), Math.Max(0, h));
    }
}

/// <summary>
/// The recording's clock: maps capture timestamps (one shared clock, e.g. QPC as TimeSpan) to the video's timeline,
/// leaving out paused time. Frames and audio from the same moment get the same position, which keeps them in sync.
/// </summary>
public sealed class RecordingTimeline
{
    TimeSpan _start, _pausedTotal, _pausedAt;
    bool _started;

    public bool Paused { get; private set; }
    public bool Started => _started;

    public void Start(TimeSpan now) { _start = now; _pausedTotal = TimeSpan.Zero; Paused = false; _started = true; }

    public void Pause(TimeSpan now) { if (!_started || Paused) return; Paused = true; _pausedAt = now; }

    public void Resume(TimeSpan now)
    {
        if (!Paused) return;
        Paused = false;
        _pausedTotal += now - _pausedAt;
    }

    /// <summary>The position in the video for something captured at <paramref name="t"/>; null while paused, before the
    /// start, or from inside a pause.</summary>
    public TimeSpan? Map(TimeSpan t)
    {
        if (!_started || Paused || t < _start) return null;
        var pos = t - _start - _pausedTotal;
        return pos < TimeSpan.Zero ? null : pos;
    }

    /// <summary>How long has been recorded (not counting pauses).</summary>
    public TimeSpan Elapsed(TimeSpan now)
    {
        if (!_started) return TimeSpan.Zero;
        var end = Paused ? _pausedAt : now;
        var e = end - _start - _pausedTotal;
        return e < TimeSpan.Zero ? TimeSpan.Zero : e;
    }
}

/// <summary>
/// Keeps frames at most at the chosen frame rate and their timestamps strictly increasing (the encoder rejects a
/// frame that isn't later than the one before). Windows only sends a frame when the screen changes, so the video has a
/// variable frame rate; that's fine in MP4.
/// </summary>
public sealed class FramePacer
{
    readonly TimeSpan _interval;
    TimeSpan? _last;

    public FramePacer(int fps) => _interval = TimeSpan.FromTicks(TimeSpan.TicksPerSecond / Math.Clamp(fps, 1, 240));

    /// <summary>Whether to keep a frame at <paramref name="t"/> (a little early is fine: 3/4 of an interval).</summary>
    public bool Take(TimeSpan t)
    {
        if (_last is { } l && t - l < TimeSpan.FromTicks(_interval.Ticks * 3 / 4)) return false;
        _last = t;
        return true;
    }

    public void Reset() => _last = null;
}

/// <summary>
/// Audio for the recording: converts each source (system sound, microphone) to 48 kHz stereo float, buffers it, and
/// mixes exactly as many samples as the recording's clock says are due, so audio never runs ahead of or behind the
/// video. A source that has nothing (Windows sends no loopback audio while nothing plays) contributes silence; a
/// source that runs ahead is trimmed so latency can't build up.
/// </summary>
public sealed class AudioMixer
{
    public const int Rate = 48000, Channels = 2;

    sealed class Source
    {
        public readonly Queue<float> Fifo = new();
        public Resampler? Resampler;
        public float Gain = 1;
        public bool Muted;
    }

    readonly Dictionary<string, Source> _sources = new();
    readonly object _gate = new();
    long _produced; // stereo frames produced so far

    /// <summary>A source keeps at most this much audio waiting (older audio is dropped).</summary>
    public int MaxLatencyMs { get; init; } = 300;

    public void SetMuted(string source, bool muted) { lock (_gate) Get(source).Muted = muted; }
    public void SetGain(string source, float gain) { lock (_gate) Get(source).Gain = gain; }

    Source Get(string name)
    {
        if (!_sources.TryGetValue(name, out var s)) _sources[name] = s = new Source();
        return s;
    }

    /// <summary>Adds captured audio: interleaved float samples at <paramref name="rate"/> with <paramref name="channels"/>.</summary>
    public void Write(string source, ReadOnlySpan<float> samples, int rate, int channels)
    {
        if (channels <= 0 || rate <= 0) return;
        var stereo = ToStereo(samples, channels);
        lock (_gate)
        {
            var s = Get(source);
            if (s.Resampler is null || s.Resampler.InRate != rate) s.Resampler = new Resampler(rate, Rate);
            var output = s.Resampler.Process(stereo);
            foreach (var f in output) s.Fifo.Enqueue(f);
            int max = Rate * Channels * MaxLatencyMs / 1000;
            while (s.Fifo.Count > max) { s.Fifo.Dequeue(); s.Fifo.Dequeue(); }
        }
    }

    /// <summary>Silence for <paramref name="frames"/> (a source that reported a gap).</summary>
    public void WriteSilence(string source, int frames, int rate)
    {
        if (frames <= 0) return;
        Write(source, new float[frames * 2], rate, 2);
    }

    /// <summary>Throws away what's waiting (after a pause, so old audio isn't played late).</summary>
    public void Flush()
    {
        lock (_gate) foreach (var s in _sources.Values) { s.Fifo.Clear(); s.Resampler?.Reset(); }
    }

    /// <summary>Frames due by <paramref name="position"/> on the recording's timeline, not yet produced.</summary>
    public int Due(TimeSpan position)
    {
        long want = (long)(position.TotalSeconds * Rate);
        return (int)Math.Max(0, Math.Min(int.MaxValue / 4, want - _produced));
    }

    /// <summary>The next block: <paramref name="frames"/> stereo frames mixed from every source, with its timestamp
    /// on the recording's timeline.</summary>
    public (float[] Samples, TimeSpan Timestamp) Mix(int frames)
    {
        var mix = new float[frames * Channels];
        lock (_gate)
        {
            foreach (var s in _sources.Values)
            {
                int n = Math.Min(mix.Length, s.Fifo.Count & ~1);
                for (int i = 0; i < n; i++)
                {
                    float v = s.Fifo.Dequeue();
                    if (!s.Muted) mix[i] += v * s.Gain;
                }
            }
        }
        for (int i = 0; i < mix.Length; i++) mix[i] = Math.Clamp(mix[i], -1f, 1f);
        var ts = TimeSpan.FromTicks(_produced * TimeSpan.TicksPerSecond / Rate);
        _produced += frames;
        return (mix, ts);
    }

    /// <summary>Interleaved float → interleaved stereo (mono doubled; more than two channels: the first two).</summary>
    public static float[] ToStereo(ReadOnlySpan<float> samples, int channels)
    {
        int frames = samples.Length / channels;
        var o = new float[frames * 2];
        for (int f = 0; f < frames; f++)
        {
            float l = samples[f * channels];
            float r = channels > 1 ? samples[f * channels + 1] : l;
            o[f * 2] = l;
            o[f * 2 + 1] = r;
        }
        return o;
    }

    /// <summary>Float → 16-bit little-endian PCM bytes (clipped).</summary>
    public static byte[] ToPcm16(ReadOnlySpan<float> samples)
    {
        var b = new byte[samples.Length * 2];
        for (int i = 0; i < samples.Length; i++)
        {
            short s = (short)Math.Round(Math.Clamp(samples[i], -1f, 1f) * short.MaxValue);
            b[i * 2] = (byte)s;
            b[i * 2 + 1] = (byte)(s >> 8);
        }
        return b;
    }

    /// <summary>16-bit PCM → float.</summary>
    public static float[] FromPcm16(ReadOnlySpan<byte> bytes)
    {
        var f = new float[bytes.Length / 2];
        for (int i = 0; i < f.Length; i++) f[i] = (short)(bytes[i * 2] | bytes[i * 2 + 1] << 8) / 32768f;
        return f;
    }
}

/// <summary>Streaming linear resampler for interleaved stereo (good enough for speech and system sound in a screen
/// recording; keeps its position between blocks so there are no clicks at block edges).</summary>
public sealed class Resampler
{
    public int InRate { get; }
    public int OutRate { get; }
    double _pos;           // position in input frames, relative to the current block (may be negative: -1 = the previous block's last frame)
    float _prevL, _prevR;
    bool _hasPrev;

    public Resampler(int inRate, int outRate) { InRate = inRate; OutRate = outRate; }

    public void Reset() { _pos = 0; _hasPrev = false; }

    public float[] Process(float[] stereo)
    {
        int frames = stereo.Length / 2;
        if (InRate == OutRate) return stereo;
        if (frames == 0) return Array.Empty<float>();
        double step = (double)InRate / OutRate;
        var o = new List<float>((int)(frames / step) * 2 + 4);
        if (!_hasPrev) { _prevL = stereo[0]; _prevR = stereo[1]; _hasPrev = true; _pos = 0; }
        // Frame index -1 is the previous block's last frame.
        float L(int i) => i < 0 ? _prevL : stereo[i * 2];
        float R(int i) => i < 0 ? _prevR : stereo[i * 2 + 1];
        while (_pos <= frames - 1)
        {
            int i = (int)Math.Floor(_pos);
            double frac = _pos - i;
            int j = Math.Min(i + 1, frames - 1);
            o.Add((float)(L(i) + (L(j) - L(i)) * frac));
            o.Add((float)(R(i) + (R(j) - R(i)) * frac));
            _pos += step;
        }
        _prevL = stereo[(frames - 1) * 2];
        _prevR = stereo[(frames - 1) * 2 + 1];
        _pos -= frames; // relative to the next block (between -1 and 0 means between our last frame and its first)
        return o.ToArray();
    }
}

/// <summary>Which capture buttons Arctolite Center shows in its quick-action row.</summary>
public static class CenterCapture
{
    /// <summary>The narrowest quick-action button that still fits its label ("Record").</summary>
    public const double MinButtonWidth = 70;

    /// <returns>Screenshot button, recording button, and whether long-pressing the screenshot button records.</returns>
    public static (bool Screenshot, bool Record, bool LongPressRecords) Buttons(CenterCaptureButton choice, double rowWidth, int otherButtons)
    {
        switch (choice)
        {
            case CenterCaptureButton.Screenshot: return (true, false, true);
            case CenterCaptureButton.Recording: return (false, true, false);
            case CenterCaptureButton.Both: return (true, true, false);
            default:
                bool room = rowWidth / (otherButtons + 2) >= MinButtonWidth;
                return room ? (true, true, false) : (true, false, true);
        }
    }
}
