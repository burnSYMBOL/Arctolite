using System.Diagnostics;
using Arctolite.Checks;
using Arctolite.UI;
using Arctolite.UI.Apps.Music;

namespace Arctolite.Checks;

/// <summary>1.2.2: a song double-clicked in Files plays at once, whatever its folder has to wait for (iCloud, a question from macOS).</summary>
static class AwayChecks
{
    public static async Task Run(Drive d, string music)
    {
        var w = (MusicWindow)d.W; var p = w.Player; await d.Until(() => w.Library.Tracks.Count >= 19, 15000); await d.Pump(900);
        string At(string dir, string name) { var f = Path.Combine(d.Dir, dir); Directory.CreateDirectory(f); return Path.Combine(f, name); } string Song(string dir, string name, int hz, params string[] tags) { var f = At(dir, name); TestMusic.Song(f, 8, hz, null, tags); return f; }
        async Task<bool> Plays(string f, int ms = 4000) => await d.Until(() => p.Current == f && p.IsPlaying && p.Position.TotalSeconds > 0.3, ms);
        // A neighbour that never finishes loading (a pipe nobody writes to): before, nothing played.
        var one = Song("Cloud", "Wanted.mp3", 330, "title=The Wanted One", "track=2"); Song("Cloud", "Before.mp3", 220, "title=Before", "track=1"); var never = At("Cloud", "Never.mp3"); Process.Start("mkfifo", [never])!.WaitForExit();
        var t = Stopwatch.StartNew(); w.OpenFilesFromFinder([one]); d.Is(await Plays(one), "a song plays though its neighbour never loads", $"{t.ElapsedMilliseconds} ms, {p.Current}"); d.Is(p.Queue.Count == 1, "alone for now"); d.Is(await d.Until(() => d.Sees("The Wanted One"), 3000), "with its own title");
        // Another double click meanwhile.
        var two = Song("Other", "Second.mp3", 440, "title=Second Wish", "track=2"); Song("Other", "First.mp3", 250, "title=First", "track=1"); var three = Song("Other", "Third.mp3", 260, "title=Third", "track=3"); w.OpenFilesFromFinder([two]); d.Is(await Plays(two), "another one plays meanwhile", p.Current); d.Is(await d.Until(() => p.Queue.Count == 3, 4000) && p.Index == 1, "and its folder goes around it", $"{p.Queue.Count} songs, at {p.Index}"); double was = p.Position.TotalSeconds; await d.Pump(400); d.Is(p.Current == two && p.Position.TotalSeconds > was, "without starting again", $"{was:0.0} → {p.Position.TotalSeconds:0.0}"); p.Next(); d.Is(await Plays(three), "Next goes on in the folder");
        using (var open = new FileStream(never, FileMode.Open, FileAccess.ReadWrite)) await d.Pump(500); File.Delete(never); // (lets the reader go)
        d.Is(p.Current == three, "the first folder, ready at last, changes nothing any more");
        // Songs in the cloud: the one that's wanted is fetched, the others aren't.
        var far = Song("iCloud", "Far.mp3", 300, "title=Far Away", "track=1"); var near = Song("iCloud", "Near.mp3", 350, "title=Near By", "track=2"); var gone = Song("iCloud", "Gone.mp3", 360, "title=Gone", "track=3"); var away = new System.Collections.Concurrent.ConcurrentDictionary<string, bool> { [far] = true, [gone] = true }; var asked = new System.Collections.Concurrent.ConcurrentQueue<string>(); var arrive = new ManualResetEventSlim();
        Away.StandIn = f => away.ContainsKey(f); Away.FetchStandIn = f => { asked.Enqueue(f); if (f == gone) return false; arrive.Wait(8000); away.TryRemove(f, out _); return true; };
        try
        {
            w.OpenFilesFromFinder([near]); d.Is(await Plays(near), "a song that's here plays beside ones in iCloud"); d.Is(await d.Until(() => p.Queue.Count == 3, 4000), "they're in the queue too", p.Queue.Count + " songs"); d.Is(w.Library.Find(far) is { } f0 && f0.Title == "Far" && w.Library.Find(gone)?.Title == "Gone", "by their names", w.Library.Find(far)?.Title); d.Is(p.Duration.TotalSeconds > 7, "its length is known");
            await d.Until(() => asked.Contains(far), 3000); d.Is(asked.Contains(far) && !asked.Contains(gone), "only the one that comes next is fetched, ahead", string.Join(", ", asked.Select(Path.GetFileName))); p.Pause(); d.Is(await d.Until(() => !p.IsPlaying, 1000), "Pause works meanwhile");
            w.OpenFilesFromFinder([far]); d.Is(await d.Until(() => d.Toast?.Contains("from iCloud") == true, 3000), "a song in iCloud: it says so", d.Toast); d.Is(p.Current == far && p.IsPlaying && asked.Count(x => x == far) == 1, "and fetches it, once", string.Join(", ", asked.Select(Path.GetFileName))); await d.Pic("95-from-icloud"); await d.Pump(300); arrive.Set(); d.Is(await Plays(far), "it plays as soon as it's here"); d.Is(await d.Until(() => w.Library.Find(far)?.Title == "Far Away" && d.Sees("Far Away"), 4000), "and then has its real title", w.Library.Find(far)?.Title);
            away[far] = true; arrive.Reset(); w.OpenFilesFromFinder([far]); await d.Pump(300); w.OpenFilesFromFinder([two]); d.Is(await Plays(two), "changed my mind while it's fetched: the other one plays"); arrive.Set(); await d.Pump(600); d.Is(p.Current == two, "and stays");
            w.OpenFilesFromFinder([gone]); d.Is(await d.Until(() => d.Toast?.Contains("couldn't be fetched") == true, 4000), "offline: it says why it doesn't play", d.Toast);
        }
        finally { Away.StandIn = null; Away.FetchStandIn = null; arrive.Set(); }
        // The start: last time's queue takes long to find (macOS asks something), the song was double-clicked just then.
        w.OpenFilesFromFinder([three]); await Plays(three); await d.Until(() => p.Queue.Count == 3, 3000); await d.Pump(1800); await d.Reopen(); w = (MusicWindow)d.W; p = w.Player; w.OpenFilesFromFinder([one]); d.Is(await Plays(one, 6000), "opened with the app closed: it plays, not last time's queue", p.Current); await d.Pump(1200); d.Is(p.Current == one && p.IsPlaying, "and goes on", p.Current);
        await d.Pump(1800); await d.Reopen(); w = (MusicWindow)d.W; p = w.Player; d.Is(await d.Until(() => p.Current == one, 4000) && !p.IsPlaying, "started on its own: last time's queue waits, paused", p.Current);
        await d.Until(() => w.Library.Tracks.Count > 0, 3000); foreach (var late in new[] { 0, 30, 120, 300 }) { await d.Reopen(); w = (MusicWindow)d.W; p = w.Player; await d.Pump(late); w.OpenFilesFromFinder([two]); d.Is(await Plays(two, 6000), $"double-clicked {late} ms into the start: it plays", p.Current); await d.Pump(700); d.Is(p.Current == two && p.IsPlaying, "and isn't taken back", p.Current); }
        // Shuffle: the song first, then the rest.
        p.Shuffle = true; w.OpenFilesFromFinder([three]); d.Is(await Plays(three) && await d.Until(() => p.Queue.Count == 3, 3000) && p.Index == 0, "with shuffle on: that song first", $"at {p.Index} of {p.Queue.Count}");
    }
}
