using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Arctolite.Core.Apps.Memos;
using Arctolite.Services;
using Arctolite.UI.Apps.Podcasts;

namespace Arctolite.UI.Apps.Memos;

/// <summary>
/// "ArctoliteMemos --check": the packaged app tries its parts without a window, the microphone, a sound or a question from
/// macOS: what's saved, recording (from a made-up tone in place of the microphone), converting, trimming and playing (muted).
/// </summary>
static class SelfCheck
{
    static long _heard; static bool _playing; static string _trouble = "";
    [UnmanagedCallersOnly] static unsafe void OnHeard(float* s, int n, byte* t) { if (n == 0) _trouble = Marshal.PtrToStringUTF8((nint)t) ?? ""; Interlocked.Add(ref _heard, n); }
    [UnmanagedCallersOnly] static unsafe void OnTold(long n, int what, double v, byte* t) { if (what == 1 && v == 2) _playing = true; }

    public static unsafe int Run()
    {
        int bad = 0; void Is(bool ok, string what) { if (!ok) bad++; Console.WriteLine((ok ? "ok   " : "FAIL ") + what); }
        static T Back<T>(T x) => JsonSerializer.Deserialize<T>(JsonSerializer.SerializeToUtf8Bytes(x, AppHost.Json), AppHost.Json)!;
        var s = Back(new MemoSettings { Look = AppLook.Oled, Lossless = true, MicId = "ä" }); Is(s is { Look: AppLook.Oled, Lossless: true, MicId: "ä" }, "settings are written and read");
        var d = Back(new MemoData { Memos = { new Memo { Title = "Ü", Duration = 5, Favorite = true, Deleted = DateTimeOffset.Now } } }).Memos[0]; Is(d is { Title: "Ü", Duration: 5, Favorite: true, Deleted: not null }, "the recordings' details too");
        var t = Back(new MemoTranscript { Speakers = 2, Words = { new TranscriptWord { Word = "hé", Start = 1, End = 2, Speaker = 2 } } }); Is(t.Speakers == 2 && t.Words[0] is { Word: "hé", Start: 1, Speaker: 2 }, "and transcripts");
        var dir = Directory.CreateTempSubdirectory("arctolite-memos").FullName;
        try
        {
            var tone = new float[44100 * 6]; for (int i = 0; i < tone.Length; i++) tone[i] = (float)(0.3 * Math.Sin(i * 0.06)); var from = Path.Combine(dir, "tone.wav"); File.WriteAllBytes(from, Wav.Write(new PcmAudio(tone, 44100)));
            var rec = Path.Combine(dir, "rec.wav"); var p = Mem.mem_record(rec, "", from, 4, 1, &OnHeard, out var no); Is(p != 0, "recording starts " + Mem.Take(no)); Thread.Sleep(900); double sofar = Mem.mem_length(rec); Is(sofar > 1, $"what's recorded is readable while it goes on ({sofar:0.0} s): a crash loses nothing"); double seconds = Mem.mem_seconds(p); Mem.mem_stop(p);
            Is(Math.Abs(_heard / 48000.0 - Mem.mem_length(rec)) < 0.2 && seconds > 2 && _trouble == "", $"and complete at the end ({Mem.mem_length(rec):0.0} s)");
            var m4a = Path.Combine(dir, "a.m4a"); Mem.Convert(rec, m4a, 0, true, 0, 0, default); Is(Math.Abs(Mem.mem_length(m4a) - Mem.mem_length(rec)) < 0.1 && new FileInfo(m4a).Length < new FileInfo(rec).Length / 2, $"it becomes an .m4a ({Mem.mem_length(rec):0.00} → {Mem.mem_length(m4a):0.00} s, {new FileInfo(rec).Length / 1000} → {new FileInfo(m4a).Length / 1000} KB)"); var cut = Path.Combine(dir, "cut.m4a"); Mem.Convert(m4a, cut, 0, true, 0.5, 1.75, default); Is(Math.Abs(Mem.mem_length(cut) - 1.25) < 0.06, "and is trimmed");
            // Joining, stereo, MP3, subtitles
            var two = new float[44100 * 4]; for (int i = 0; i < two.Length / 2; i++) { two[i * 2] = (float)(0.3 * Math.Sin(i * 0.06)); two[i * 2 + 1] = (float)(0.2 * Math.Sin(i * 0.11)); } var side = Path.Combine(dir, "side.wav"); using (var f = File.Create(side)) { var h = Wav.Write(new PcmAudio(new float[two.Length], 44100)); h[22] = 2; BitConverter.GetBytes(44100 * 4).CopyTo(h, 28); h[32] = 4; for (int i = 0; i < two.Length; i++) BitConverter.GetBytes((short)(two[i] * 32767)).CopyTo(h, 44 + i * 2); f.Write(h); }
            foreach (var kind in new[] { SoundKind.Wav, SoundKind.M4a, SoundKind.Mp3 }) { var to = Path.Combine(dir, "joined." + kind); Mem.Join([(from, 1, 3), (side, 0, 0), (from, 5, 6)], to, kind, "Tön", null, null, default); var why = Mem.Reads(to, 5); Is(why is null && Mem.mem_channels(to) == 2, $"three parts become one .{kind.ToString().ToLowerInvariant()} in stereo ({Mem.mem_length(to):0.00} s, {new FileInfo(to).Length / 1000} KB) {why}"); }
            Is(Mem.Reads(m4a, 99) is not null, "a file that's too short is noticed"); var gains = MemoAudio.GainsAsync(from).Result; Is(gains.Length == 300 && gains[100] is > 2.5f and < 3.2f, $"Enhance finds the volume (×{(gains.Length > 100 ? gains[100] : 0):0.00})");
            var q = Pod.pod_new(&OnTold, 1); Pod.pod_rate(q, 2); Pod.pod_open(q, 1, m4a, 1, 0.5, 1, null); var w = Stopwatch.StartNew(); while (!_playing && w.ElapsedMilliseconds < 6000) { Pod.pod_pump(); Thread.Sleep(10); } int k; Is(_playing && Pod.pod_running(q, &k) == 2 && k == 1, "it plays, twice as fast with the voice's own pitch (muted)"); Pod.pod_free(q);
            Console.WriteLine($"     microphones: {Mem.Microphones().Count}; may use: {Mem.mem_access(0)}, speech {Mem.mem_access(1)} (0 not asked, 1 no, 2 yes); speech on this Mac: {MemoTranscriber.Language ?? "none"}, languages: {MemoTranscriber.Languages().Result.Count}");
        }
        finally { Directory.Delete(dir, true); }
        return bad == 0 ? 0 : 1;
    }
}
