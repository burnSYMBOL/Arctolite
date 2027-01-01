using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Arctolite.Core.Apps.Podcasts;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Podcasts;

/// <summary>
/// "ArctolitePodcasts --check": the packaged app tries its parts without a window, a sound or the internet, because what's
/// trimmed away or not allowed in the package only shows there: what's saved, Apple's player at double speed (muted), power and network.
/// </summary>
static class SelfCheck
{
    static readonly List<(long N, int What, double V, string Text)> Told = new();
    [UnmanagedCallersOnly] static unsafe void OnTold(long n, int what, double v, byte* t) => Told.Add((n, what, v, t is null ? "" : Marshal.PtrToStringUTF8((nint)t) ?? ""));

    public static int Run(string[] args)
    {
        int bad = 0; void Is(bool ok, string what) { if (!ok) bad++; Console.WriteLine((ok ? "ok   " : "FAIL ") + what); }
        static T Back<T>(T x) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(x, AppHost.Json), AppHost.Json)!;
        var s = Back(new PodcastSettings { Look = AppLook.Oled, Queue = { "ä" }, NoAutoDownload = { "x" }, DefaultSpeed = 1.5 }); Is(s.Look == AppLook.Oled && s.Queue[0] == "ä" && s.NoAutoDownload.Contains("x") && s.DefaultSpeed == 1.5, "settings are written and read");
        var show = Back(new List<Podcast> { new() { Title = "Ü", Speed = 2, ItunesId = 7 } })[0]; var ep = Back(new List<Episode> { new() { Title = "É", Position = 12.5, Played = true, File = "/f" } })[0]; Is(show is { Title: "Ü", Speed: 2, ItunesId: 7 } && ep is { Title: "É", Position: 12.5, Played: true, File: "/f" }, "shows and episodes too");
        var more = Back(new PodcastSettings { Extras = { ["x"] = new ShowExtra { Notify = true, SkipStart = 20, VoiceBoost = false } }, Playlists = { new EpisodeList { Name = "Ö", Smart = true, MaxMinutes = 30, Shows = { "x" } } }, Starred = { "é" } }); Is(more.Extras["x"] is { Notify: true, SkipStart: 20, VoiceBoost: false } && more.Playlists[0] is { Name: "Ö", Smart: true, MaxMinutes: 30 } && more.Starred.Contains("é"), "playlists, stars and each show's own settings too");
        Is(Transcript.Parse("{\"segments\":[{\"speaker\":\"A\",\"startTime\":1,\"endTime\":2,\"body\":\"Hello.\"}]}", "application/json") is [{ Who: "A", Text: "Hello." }], "a transcript is read");
        var feed = PodcastFeed.Parse("<rss version=\"2.0\"><channel><title>T</title><item><title>E</title><guid>1</guid><enclosure url=\"https://example.com/a.mp3\" type=\"audio/mpeg\"/></item></channel></rss>"u8.ToArray(), new Uri("https://example.com/f")); Is(feed is not null, "a feed is read");
        // "--check --speech file language": tries the real recognition, without ever asking for permission.
        if (args is ["--speech", var spoken, ..]) { int may = Pod.pod_speech_access(); var all = Pod.SpeechLanguages(); Console.WriteLine($"     speech: {may} (0 not asked, 1 no, 2 yes); on this Mac: {string.Join(' ', all)}"); var ear = Pod.pod_ear_open(spoken, out var long_); var b = new short[16000 * 40]; int n = ear == 0 ? 0 : Pod.Read(ear, b); if (ear != 0) Pod.pod_ear_close(ear); string? why = null; var text = may == 2 && all.Count > 0 ? Pod.Speech(args.ElementAtOrDefault(2) ?? "en-US", b.AsSpan(0, n), out why) : null; Console.WriteLine($"     {long_:0.0} s, {n} samples read\n{text ?? (may == 2 ? "nothing: " + why : "not tried: it was never allowed")}"); return text is null ? 1 : 0; }
        var back = Back(new PodcastStore.Made { Language = "de-DE", Cues = { new(1, 2, null, "Ü") } }); Is(back is { Language: "de-DE", Cues: [{ From: 1, To: 2, Text: "Ü" }] }, "a made transcript is kept");
        string Held() { using var t = Process.Start(new ProcessStartInfo("/usr/bin/pmset", "-g assertions") { RedirectStandardOutput = true })!; var all = t.StandardOutput.ReadToEnd(); t.WaitForExit(); return string.Join("\n", all.Split('\n').Where(l => l.Contains($"pid {Environment.ProcessId}("))); }
        Mac.StayUp(Mac.Stay.Awake, "Playing a video episode"); var held = Held(); Mac.StayUp(Mac.Stay.Nothing, ""); Is(held.Contains("DisplaySleep") && !Held().Contains("DisplaySleep"), "macOS keeps the display on while asked, and not after");
        Is(Keychain.Ready, "the Keychain's parts are there (nothing in it is touched)"); Is(Back(new PodcastSettings { Logins = { "https://a:443" } }).Logins is ["https://a:443"], "which hosts need a name is kept");
        var dir = Directory.CreateTempSubdirectory("arctolite-podcasts").FullName;
        try
        {
            var wav = args.FirstOrDefault() ?? Path.Combine(dir, "tone.wav"); if (args.Length == 0) File.WriteAllBytes(wav, Tone(12));
            unsafe
            {
                var p = Pod.pod_new(&OnTold, 1); Pod.pod_rate(p, 2); Pod.pod_open(p, 5, wav, 1, 3, 1, null); Wait(() => Told.Any(t => t is { What: 1, V: 2 } or { What: 4 }), 8000); double a = Pod.pod_position(p); var t0 = Stopwatch.StartNew(); Wait(() => false, 1500); double b = Pod.pod_position(p), took = t0.Elapsed.TotalSeconds; int k; double r = Pod.pod_running(p, &k);
                Is(a is > 2.9 and < 4 && Math.Abs((b - a) / took - 2) < 0.25 && r == 2 && k == 1, $"Apple's player: from 3 s, twice as fast with voices keeping their pitch ({a:0.0} to {b:0.0} s in {took:0.0} s; {string.Join(", ", Told.Where(x => x.What == 4).Select(x => x.Text))})");
                Pod.pod_seek(p, 11.5); Wait(() => Told.Any(t => t.What == 3), 4000); Is(Told.Any(t => t is { N: 5, What: 3 }), "it says when an episode ends"); Told.Clear();
                File.WriteAllText(Path.Combine(dir, "no.mp3"), "not sound"); Pod.pod_open(p, 6, Path.Combine(dir, "no.mp3"), 1, 0, 1, null); Wait(() => Told.Any(t => t.What == 4), 6000); Is(Told.Any(t => t is { N: 6, What: 4 }), "and when a file can't be played"); Pod.pod_free(p);
            }
            var gap = Path.Combine(dir, "gap.wav"); File.WriteAllBytes(gap, Tone(12, 4, 7)); var found = Pod.Silences(gap, default); Is(found is [> 3.8 and < 4.4, > 6.6 and < 7.2], "a pause is found (" + string.Join("–", found ?? []) + ")");
            int f = Pod.pod_facts(); Is(f is >= 0 and < 16, "power and network: " + ((f & 1) != 0 ? "battery" : "plugged in") + ((f & 2) != 0 ? ", Low Power Mode" : "") + ((f & 4) != 0 ? ", costly network" : "") + ((f & 8) != 0 ? ", offline" : ""));
        }
        finally { Directory.Delete(dir, true); }
        return bad == 0 ? 0 : 1;
    }
    static void Wait(Func<bool> done, int ms) { var t = Stopwatch.StartNew(); while (t.ElapsedMilliseconds < ms) { Pod.pod_pump(); if (done()) return; Thread.Sleep(10); } }
    static byte[] Tone(int seconds, double quietFrom = 0, double quietTo = 0)
    {
        int n = 22050 * seconds; using var m = new MemoryStream(); using var w = new BinaryWriter(m); w.Write("RIFF"u8); w.Write(36 + n * 2); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(22050); w.Write(44100); w.Write((short)2); w.Write((short)16); w.Write("data"u8); w.Write(n * 2);
        for (int i = 0; i < n; i++) w.Write((short)(i / 22050.0 >= quietFrom && i / 22050.0 < quietTo ? 0 : 3000 * Math.Sin(i * 0.1))); return m.ToArray();
    }
}
