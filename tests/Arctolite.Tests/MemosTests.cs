using System.Globalization;
using Arctolite.Core.Apps.Memos;

namespace Arctolite.Tests;

public class MemosTests
{
    static float[] Sine(int rate, double seconds, double amp, double freq = 440) =>
        Enumerable.Range(0, (int)(rate * seconds)).Select(i => (float)(amp * Math.Sin(2 * Math.PI * freq * i / rate))).ToArray();

    [Fact]
    public void Peaks_from_pcm()
    {
        // One second of silence, then one second at half volume, at 8 kHz.
        var samples = new float[8000].Concat(Sine(8000, 1, 0.5)).ToArray();
        var peaks = Waveform.Peaks(samples, 8000, 50);
        Assert.Equal(100, peaks.Length);
        Assert.All(peaks.Take(50), p => Assert.Equal(0, p));
        Assert.All(peaks.Skip(50), p => Assert.InRange(p, 0.45f, 0.5f));
        Assert.Empty(Waveform.Peaks(Array.Empty<float>(), 8000));
        // A partial last slice still counts.
        Assert.Equal(3, Waveform.Peaks(new float[] { 0.1f, -0.9f, 0.2f, 0.3f, 0.4f }, 100, 50).Length);
    }

    [Fact]
    public void Peaks_from_16_bit_bytes()
    {
        var pcm = Wav.Pcm16(new[] { 0f, 0.5f, -1f, 0.25f });
        var peaks = Waveform.PeaksPcm16(pcm, 4, 2);
        Assert.Equal(2, peaks.Length);
        Assert.Equal(0.5f, peaks[0], 2);
        Assert.Equal(1f, peaks[1], 2);
    }

    [Fact]
    public void Bars_squeeze_and_stretch()
    {
        var peaks = new float[] { 0.1f, 0.9f, 0.2f, 0.3f, 0.5f, 0.4f };
        Assert.Equal(new[] { 0.9f, 0.3f, 0.5f }, Waveform.Bars(peaks, 3));
        Assert.Equal(12, Waveform.Bars(peaks, 12).Length);
        Assert.Equal(0.1f, Waveform.Bars(peaks, 12)[0]);
        Assert.Equal(new float[4], Waveform.Bars(Array.Empty<float>(), 4));
        Assert.Equal(2, Waveform.Height(0, 50));
        Assert.Equal(50, Waveform.Height(1, 50));
    }

    [Fact]
    public void Peaks_cache_round_trip()
    {
        var p = new[] { 0f, 0.5f, 1f };
        var back = Waveform.Load(Waveform.Save(p))!;
        Assert.Equal(3, back.Length);
        Assert.Equal(0.5f, back[1], 2);
        Assert.Null(Waveform.Load(new byte[] { 1, 2, 3 }));
    }

    [Fact]
    public void Level_meter()
    {
        Assert.Equal(0, Waveform.Level(new float[100]));
        Assert.InRange(Waveform.Level(Sine(8000, 0.1, 0.7)), 0.85, 1.0);
        Assert.InRange(Waveform.Level(Sine(8000, 0.1, 0.01)), 0.1, 0.4);
    }

    [Fact]
    public void Wav_round_trip_and_formats()
    {
        var a = new PcmAudio(Sine(16000, 0.5, 0.8), 16000);
        var bytes = Wav.Write(a);
        var back = Wav.Read(bytes);
        Assert.Equal(16000, back.SampleRate);
        Assert.Equal(a.Samples.Length, back.Samples.Length);
        Assert.Equal(0.5, back.Duration, 3);
        for (int i = 0; i < 100; i++) Assert.InRange(Math.Abs(a.Samples[i] - back.Samples[i]), 0, 1e-4);

        // Stereo 32-bit float with an extra chunk before the data: mixed to mono.
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, System.Text.Encoding.ASCII, true))
        {
            var frames = new[] { (0.5f, -0.5f), (1f, 0f) };
            int data = frames.Length * 8;
            w.Write("RIFF"u8.ToArray()); w.Write(4 + 24 + 8 + 4 + 8 + data); w.Write("WAVE"u8.ToArray());
            w.Write("fmt "u8.ToArray()); w.Write(16); w.Write((short)3); w.Write((short)2); w.Write(48000); w.Write(48000 * 8); w.Write((short)8); w.Write((short)32);
            w.Write("LIST"u8.ToArray()); w.Write(3); w.Write(new byte[] { 1, 2, 3, 0 }); // odd size + pad byte
            w.Write("data"u8.ToArray()); w.Write(data);
            foreach (var (l, r) in frames) { w.Write(l); w.Write(r); }
        }
        var st = Wav.Read(ms.ToArray());
        Assert.Equal(48000, st.SampleRate);
        Assert.Equal(new[] { 0f, 0.5f }, st.Samples);
        Assert.Throws<FormatException>(() => Wav.Read(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12 }));
    }

    [Fact]
    public void Streaming_peaks_match_whole_file_peaks()
    {
        var a = new PcmAudio(new float[8000].Concat(Sine(16000, 3, 0.6)).ToArray(), 16000);
        var whole = Waveform.Peaks(Wav.Read(Wav.Write(a)).Samples, 16000);
        var streamed = Waveform.PeaksFromWav(new MemoryStream(Wav.Write(a)));
        Assert.Equal(whole.Length, streamed.Length);
        for (int i = 0; i < whole.Length; i++) Assert.Equal(whole[i], streamed[i], 4);
        var fmt = Wav.Header(new MemoryStream(Wav.Write(a)));
        Assert.Equal(3.5, fmt.Duration, 3);
        // Microphone blocks of odd sizes give the same peaks.
        var acc = new PeakAccumulator(16000);
        for (int i = 0; i < a.Samples.Length; i += 441) acc.Add(a.Samples.AsSpan(i, Math.Min(441, a.Samples.Length - i)));
        Assert.Equal(Waveform.Peaks(a.Samples, 16000), acc.Peaks);
    }

    [Fact]
    public void Resample_keeps_length_in_time()
    {
        var a = new PcmAudio(Sine(48000, 1, 0.5), 48000);
        var r = Wav.Resample(a, 16000);
        Assert.Equal(16000, r.SampleRate);
        Assert.Equal(16000, r.Samples.Length);
        Assert.Equal(1, r.Duration, 3);
    }

    [Fact]
    public void Silence_found_and_skipped()
    {
        // 50 peaks a second: 1 s loud, 2 s quiet, 1 s loud, 0.4 s quiet (too short), 1 s loud, 1.5 s quiet to the end.
        var peaks = Enumerable.Repeat(0.5f, 50).Concat(Enumerable.Repeat(0.001f, 100)).Concat(Enumerable.Repeat(0.5f, 50))
            .Concat(Enumerable.Repeat(0.001f, 20)).Concat(Enumerable.Repeat(0.5f, 50)).Concat(Enumerable.Repeat(0.0f, 75)).ToList();
        var q = Silence.Find(peaks, 50);
        Assert.Equal(2, q.Count);
        Assert.Equal(1.25, q[0].Start, 3);
        Assert.Equal(2.75, q[0].End, 3);
        Assert.Equal(5.65, q[1].Start, 3);
        Assert.Equal(6.9, q[1].End, 3); // the end isn't padded
        Assert.Equal(2.75, Silence.SkipTarget(q, 1.5));
        Assert.Null(Silence.SkipTarget(q, 1.0));
        Assert.Null(Silence.SkipTarget(q, 3.0));
        Assert.Equal(2.75, Silence.Saved(q), 3);
    }

    [Fact]
    public void Enhance_normalises_and_gates()
    {
        int rate = 8000;
        // Quiet hiss, then quiet speech-like tone, then hiss.
        var rnd = new Random(1);
        float Hiss() => (float)((rnd.NextDouble() - 0.5) * 0.004);
        var input = Enumerable.Range(0, rate).Select(_ => Hiss())
            .Concat(Sine(rate, 1, 0.2)).Concat(Enumerable.Range(0, rate).Select(_ => Hiss())).ToArray();
        var o = Enhance.Process(input, rate);
        Assert.Equal(input.Length, o.Length);
        Assert.InRange(o.Max(Math.Abs), 0.85f, 0.9f); // normalised to about -1 dBFS
        // The hiss is turned down relative to the speech.
        double inRatio = Rms(input, rate + 4000, 2000) / Rms(input, rate * 2 + 4000, 2000);
        double outRatio = Rms(o, rate + 4000, 2000) / Rms(o, rate * 2 + 4000, 2000);
        Assert.True(outRatio > inRatio * 3, $"{outRatio} vs {inRatio}");
        Assert.Empty(Enhance.Process(Array.Empty<float>(), rate));
        Assert.All(Enhance.Process(new float[100], rate), s => Assert.Equal(0, s));
    }

    static double Rms(float[] a, int start, int n) => Math.Sqrt(a.Skip(start).Take(n).Average(x => x * (double)x));

    [Fact]
    public void Trim_maths()
    {
        Assert.Equal(5, TrimMath.TimeAt(50, 100, 10));
        Assert.Equal(10, TrimMath.TimeAt(500, 100, 10));
        Assert.Equal(0, TrimMath.TimeAt(-5, 100, 10));
        Assert.Equal(25, TrimMath.XAt(2.5, 100, 10));
        Assert.Equal(0, TrimMath.MoveStart(-1, 8, 10));
        Assert.Equal(7.5, TrimMath.MoveStart(9, 8, 10)); // keeps half a second
        Assert.Equal(10, TrimMath.MoveEnd(12, 2, 10));
        Assert.Equal(2.5, TrimMath.MoveEnd(1, 2, 10));
        Assert.True(TrimMath.IsValid(1, 9, 10));
        Assert.False(TrimMath.IsValid(0, 10, 10)); // nothing removed
        Assert.False(TrimMath.IsValid(5, 5.2, 10)); // too short
        Assert.Equal(6, TrimMath.LengthAfterDelete(2, 6, 10));
        var peaks = Enumerable.Range(0, 500).Select(i => i / 500f).ToArray();
        var cut = TrimMath.TrimPeaks(peaks, 50, 1, 3);
        Assert.Equal(100, cut.Length);
        Assert.Equal(50 / 500f, cut[0]);
    }

    [Fact]
    public void Recently_deleted_expiry()
    {
        var now = new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);
        var keep = new Memo { Title = "kept" };
        var fresh = new Memo { Title = "fresh", Deleted = now.AddDays(-1) };
        var old = new Memo { Title = "old", Deleted = now.AddDays(-30) };
        var older = new Memo { Title = "older", Deleted = now.AddDays(-45) };
        Assert.False(RecentlyDeleted.IsExpired(keep, now));
        Assert.False(RecentlyDeleted.IsExpired(fresh, now));
        Assert.True(RecentlyDeleted.IsExpired(old, now));
        Assert.Equal(29, RecentlyDeleted.DaysLeft(fresh, now));
        Assert.Equal("29 days", RecentlyDeleted.Label(fresh, now));
        Assert.Equal("1 day", RecentlyDeleted.Label(new Memo { Deleted = now.AddDays(-29.5) }, now));
        Assert.Equal(0, RecentlyDeleted.DaysLeft(older, now));
        var list = new List<Memo> { keep, fresh, old, older };
        var gone = RecentlyDeleted.Purge(list, now);
        Assert.Equal(new[] { "old", "older" }, gone.Select(m => m.Title));
        Assert.Equal(new[] { "kept", "fresh" }, list.Select(m => m.Title));
    }

    [Fact]
    public void Names_and_times()
    {
        var en = CultureInfo.GetCultureInfo("en-US");
        // ICU puts a narrow no-break space before AM/PM.
        static string N(string s) => s.Replace('\u202F', ' ').Replace('\u00A0', ' ');
        var now = new DateTime(2026, 12, 5, 18, 0, 0);
        Assert.Equal("December 5 at 3:42 PM", N(MemoNames.DefaultTitle(new DateTime(2026, 12, 5, 15, 42, 0), now, en)));
        Assert.Equal("November 2, 2025 at 9:05 AM", N(MemoNames.DefaultTitle(new DateTime(2025, 11, 2, 9, 5, 0), now, en)));
        var gb = CultureInfo.GetCultureInfo("en-GB");
        Assert.Equal("5 December at 15:42", MemoNames.DefaultTitle(new DateTime(2026, 12, 5, 15, 42, 0), now, gb));
        var taken = new HashSet<string> { "Recording 2026-12-05 15.42.10.m4a" };
        Assert.Equal("Recording 2026-12-05 15.42.10 2.m4a", MemoNames.FileName(new DateTime(2026, 12, 5, 15, 42, 10), ".m4a", taken.Contains));
        Assert.Equal("a-b-c", MemoNames.SafeFileName("a/b:c"));
        Assert.Equal("Idea copy 2", MemoNames.CopyTitle("Idea", new[] { "Idea", "Idea copy" }));
        Assert.Equal("00:42.37", MemoTime.Timer(42.375));
        Assert.Equal("1:02:03.50", MemoTime.Timer(3723.5));
        Assert.Equal("0:42", MemoTime.Clock(42.9));
        Assert.Equal("12:03", MemoTime.Clock(723));
        Assert.Equal("Yesterday", MemoTime.ListDate(now.AddDays(-1), now, en));
        Assert.Equal("Thursday", MemoTime.ListDate(new DateTime(2026, 12, 3, 9, 0, 0), now, en));
        Assert.Equal("11/2/2026", MemoTime.ListDate(new DateTime(2026, 11, 2), now, en));
    }
}
