using System.Diagnostics;
using Arctolite.Checks;
using Arctolite.Services;
using Arctolite.UI.Apps.Music;
using Track = Arctolite.UI.Apps.Music.Track;

// The engine sample by sample (rendered, not heard), the longest formats table, and a library of 20,000 songs.
const int Many = 20000; string tones = "", music = "";
return Drive.Run("music", args, Arctolite.Program.Window, async d =>
{
    // Each pair is one unbroken 441 Hz tone (100 samples a period) cut in two: any gap or click at the join shows as a difference from the period before.
    async Task<(float[] R, List<string> Said)> Render(double at, bool eq, params string[] files) => await RenderAt(at, eq, false, files);
    // (paced: a little time between the stretches, as in real playing, where a part from the middle of a file is read long before its turn)
    async Task<(float[] R, List<string> Said)> RenderAt(double at, bool eq, bool paced, params string[] files)
    {
        using var o = new AudioOut { Offline = true }; var said = new List<string>(); o.Failed += (i, w) => said.Add(w); o.SetEqualizer(eq, [0, 0, 0, -12, -12, 0, 0, 0, 0, 0]); o.Start(1, files[0], at, true, () => false); if (files.Length > 1) { o.Prepare(2, files[1]); o.Follow(); } await o.Settle(); if (paced) { var all = new List<float>(); while (all.Count < 44100 * 8) { await Task.Delay(8); all.AddRange(await o.Render(4096)); } return ([.. all], said); } return (await o.Render(44100 * 4), said);
    }
    static (int Sound, double Break) Look(float[] r) { int n = r.Length / 2, a = 0, b = n - 1; while (a < n && Math.Abs(r[a * 2]) < .05) a++; while (b > 0 && Math.Abs(r[b * 2]) < .05) b--; double worst = 0; for (int i = a + 200; i < b - 200; i++) worst = Math.Max(worst, Math.Abs(r[i * 2] - r[(i - 100) * 2])); return (b - a + 1, worst); }
    foreach (var (kind, limit) in new[] { ("wav", 0.002), ("flac", 0.002), ("aiff", 0.002), ("alac.m4a", 0.002), ("m4a", 0.05), ("mp3", 0.05), ("opus", 0.05), ("48.flac", 0.01) }) { var (r, said) = await Render(0, false, Path.Combine(tones, "1." + kind), Path.Combine(tones, "2." + kind)); var (n, b) = Look(r); d.Is(Math.Abs(n - 88200) < 60 && b < limit, $"{kind}: no gap between two songs", $"{n} samples of 88200, largest break {b:0.0000} {string.Join(' ', said)}"); }
    { var (r, _) = await Render(0, false, Path.Combine(tones, "1.flac"), Path.Combine(tones, "2.mp3")); var l = Look(r); d.Is(l.Sound > 88000 && l.Break < 0.05, "no gap from a FLAC to an MP3"); }
    {
        // Parts of one file (a cue sheet): played one after the other they are the file, sample for sample. Noise, so that every place is told from every other.
        foreach (var kind in new[] { "wav", "flac", "alac.m4a", "mp3", "wv" })
        {
            var f = Path.Combine(tones, "noise." + kind); string A(int i) => Cue.PathOf(f, i); var bad = new List<string>(); float[] whole = (await Render(0, false, f)).R;
            foreach (var (a, b) in new[] { (20, 41), (20, 71), (1, 30), (33, 62), (50, 119) })
            {
                Cue.Parts = new Dictionary<string, (int, int)> { [Words.Key(A(1))] = (a, b), [Words.Key(A(2))] = (b, 0) }; var (two, said) = await RenderAt(0, false, true, A(1), A(2)); int skip = a * 588, n = 44100 * 2, at = (b - a) * 588; if (said.Count > 0) bad.Add(string.Join(", ", said)); double off = 0; for (int i = 0; i < n; i++) off = Math.Max(off, Math.Abs(two[i * 2] - whole[(i + skip) * 2]));
                if (off > 0.0002) { int Where(int i) { for (int k = 0; k < whole.Length / 2 - 300; k++) { int m = 0; while (m < 300 && Math.Abs(two[(i + m) * 2] - whole[(k + m) * 2]) < 0.002) m++; if (m == 300) return k - skip - i; } return -999999; } bad.Add($"{a}-{b}: {off:0.000} off, shifted by {Where(500)} and {Where(at + 500)}, later {Where(at + 9000)}"); }
            }
            d.Is(bad.Count == 0, kind + ": two parts of a file follow each other without a seam", string.Join("; ", bad));
        }
        { var f = Path.Combine(tones, "1.m4a"); string A(int i) => Cue.PathOf(f, i); Cue.Parts = new Dictionary<string, (int, int)> { [Words.Key(A(1))] = (5, 41), [Words.Key(A(2))] = (41, 0) }; var l = Look((await RenderAt(0, false, true, A(1), A(2))).R); d.Is(l.Break < 0.05 && Math.Abs(l.Sound - 70 * 588) < 100, "m4a: two parts of a file follow each other without a seam", $"{l.Sound} samples of {70 * 588}, largest break {l.Break:0.0000}"); }
    }
    foreach (var kind in new[] { "wv", "wma" }) { var (r, _) = await Render(0, false, Path.Combine(tones, "1." + kind), Path.Combine(tones, "2." + kind)); int n = Look(r).Sound; d.Is(n > 78000, $"{kind}: plays through VLC", $"{n} samples of 88200"); }
    { var (r, _) = await Render(0.5, false, Path.Combine(tones, "1.wav")); d.Is(Math.Abs(Look(r).Sound - 22050) < 30, "starting in the middle"); var (e, _) = await Render(0, true, Path.Combine(tones, "1.wav")); double Loud(float[] x) => Math.Sqrt(x.Skip(20000).Take(20000).Average(v => v * v)); var (f, _) = await Render(0, false, Path.Combine(tones, "1.wav")); d.Is(Loud(e) < Loud(f) * 0.4, "the equalizer turns 441 Hz down", $"{Loud(e):0.000} from {Loud(f):0.000}"); }
    { var (r, s) = await Render(0, false, Path.Combine(tones, "six.flac")); d.Is(Look(r).Sound > 40000, "a surround recording plays in stereo", string.Join(' ', s)); }
    // 20,000 songs.
    var w = (MusicWindow)d.W; d.Is(await d.Until(() => w.Library.Tracks.Count == Many, 8000), "20,000 songs are loaded", $"{w.Library.Tracks.Count}"); var t = Stopwatch.StartNew(); await w.Library.LoadCached(); Console.WriteLine($"     index read in {t.ElapsedMilliseconds} ms"); d.Is(t.ElapsedMilliseconds < 2500, "quickly");
    async Task Timed(string what, int limit, Func<Task> act, int settle) { t.Restart(); await act(); var ms = t.ElapsedMilliseconds - settle; d.Is(ms < limit, what, ms + " ms"); }
    await Timed("albums open", 500, () => d.Key(Key.D1, RawInputModifiers.Meta), 150); await d.Pic("1-albums"); await Timed("artists open", 500, () => d.Key(Key.D2, RawInputModifiers.Meta), 150); await Timed("songs open", 500, () => d.Key(Key.D3, RawInputModifiers.Meta), 150);
    var list = d.All<VirtualGrid>().First(); double end = list.Extent.Height; await Timed("scrolling to 40 places", 1500, async () => { for (int i = 1; i <= 40; i++) { list.ScrollToVerticalOffset(end * i / 40); await d.Pump(0); } }, 40 * 20); await d.Pic("2-songs-end"); d.Is(d.All<Border>(b => AutomationProperties.GetName(b)?.Contains("Song ") == true).Count() < 60, "only the rows on screen exist");
    await d.Key(Key.F, RawInputModifiers.Meta); await Timed("search", 700, async () => { await d.Type("song 19999"); await d.Pump(260); }, 400); d.Is(d.Sees("Song 19999"), "and it finds it"); await d.Pic("3-search");
    await Timed("a queue of 20,000", 900, async () => { w.Player.PlayList(w.Library.Tracks.Select(x => x.Path).ToList(), 5, autoplay: false); await d.Pump(100); }, 120); await Timed("shuffled", 600, async () => { w.Player.Shuffle = true; await d.Pump(100); }, 120); w.NowPlaying.Show(2); await d.Pic("4-queue", 700); await d.Key(Key.Escape);
    // What it costs: nothing while idle, little while playing.
    await d.Pump(1500); double Cpu(TimeSpan a) => (Process.GetCurrentProcess().TotalProcessorTime - a).TotalMilliseconds; var c = Process.GetCurrentProcess().TotalProcessorTime; await Task.Delay(4000); Console.WriteLine($"     idle: {Cpu(c) / 40:0.00} % of one core"); d.Is(Cpu(c) < 80, "idle is idle");
    w.Player.PlayList([Path.Combine(tones, "long.m4a")], 0); await d.Until(() => w.Player.Position.TotalSeconds > 1); w.Sight.Pretend(true); c = Process.GetCurrentProcess().TotalProcessorTime; await Task.Delay(5000); Console.WriteLine($"     playing an AAC song, window covered: {Cpu(c) / 50:0.00} % of one core"); w.Sight.Pretend(false); c = Process.GetCurrentProcess().TotalProcessorTime; await Task.Delay(5000); Console.WriteLine($"     playing, window seen (without drawing): {Cpu(c) / 50:0.00} % of one core"); Console.WriteLine($"     memory {Process.GetCurrentProcess().WorkingSet64 / 1048576} MB"); w.Player.Pause(); w.Close();
}, d =>
{
    tones = Path.Combine(d.Dir, "Tones"); Directory.CreateDirectory(tones); void Ff(params string[] a) { var i = new ProcessStartInfo("/opt/homebrew/bin/ffmpeg"); foreach (var x in new[] { "-v", "error", "-y", "-nostdin" }.Concat(a)) i.ArgumentList.Add(x); using var p = Process.Start(i)!; p.WaitForExit(); } string T(string n) => Path.Combine(tones, n); foreach (var k in new[] { "wav", "flac", "alac.m4a", "m4a", "mp3", "wv" }) Ff([.. new[] { "-f", "lavfi", "-i", "anoisesrc=r=44100:d=5:a=0.3:seed=7", "-ac", "2" }, .. k == "alac.m4a" ? new[] { "-c:a", "alac" } : [], T("noise." + k)]);
    Ff("-f", "lavfi", "-i", "aevalsrc=0.5*sin(2*PI*441*t)|0.5*sin(2*PI*441*t):s=44100:d=2", T("all.wav")); Ff("-i", T("all.wav"), "-af", "atrim=end_sample=44100", T("1.wav")); Ff("-i", T("all.wav"), "-af", "atrim=start_sample=44100,asetpts=PTS-STARTPTS", T("2.wav"));
    foreach (var i in new[] { "1", "2" }) { foreach (var k in new[] { "flac", "aiff", "m4a", "mp3", "opus", "wv", "wma" }) Ff("-i", T(i + ".wav"), "-b:a", "192k", T(i + "." + k)); Ff("-i", T(i + ".wav"), "-c:a", "alac", T(i + ".alac.m4a")); Ff("-i", T(i + ".wav"), "-ar", "48000", T(i + ".48.flac")); } Ff("-i", T("1.wav"), "-af", "pan=5.1|c0=c0|c1=c1|c2=0.5*c0|c4=0.3*c0|c5=0.3*c1", T("six.flac")); Ff("-f", "lavfi", "-i", "aevalsrc=0.3*sin(2*PI*300*t)|0.3*sin(2*PI*300*t):s=44100:d=60", T("long.m4a"));
    music = Path.Combine(d.Dir, "Nowhere"); MusicLibrary.MusicFolder = music; // not there: the made-up songs below are kept
    var r = new Random(1); string[] a1 = ["The", "Young", "Silent", "Northern", "Golden", "Blue", "Électrique", "Kleine"], a2 = ["Rivers", "Foxes", "Harbour", "Parade", "Öl", "Machines", "Letters", "Sisters"]; var cover = Path.Combine(d.Dir, "c.jpg"); TestMusic.Cover(cover, "0x18C6E8", "0x7030A0");
    var tracks = Enumerable.Range(0, Many).Select(i => { int al = i / 11, ar = al / 3; var artist = $"{a1[ar % 8]} {a2[ar / 8 % 8]} {ar / 64}"; return new Track { Path = $"/Volumes/Made up/{artist}/{al}/{i}.mp3", Title = $"Song {i}", Artist = artist, AlbumArtist = artist, Album = $"Album {al}", Number = i % 11 + 1, Year = 1960 + al % 65, Genre = new[] { "Rock", "Pop", "Jazz", "Klassik" }[ar % 4], DurationMs = 120000 + r.Next(200000), Art = cover, Added = DateTime.Now.AddMinutes(-i) }; }).ToList();
    AppHost.Save(ArctoliteApps.Get("music"), new MusicLibrary.Index { Tracks = tracks }, "library.json"); AppHost.Save(ArctoliteApps.Get("music"), new MusicSettings { Folders = ["/Volumes/Made up"], IncludeMusicFolder = false });
});
