using System.Text.Json;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Music;

/// <summary>
/// "ArctoliteMusic --check folder": the packaged app tries its parts without a window or a sound (settings, tags, macOS' and
/// VLC's reading, the output), because what's trimmed away in the package only shows there. Prints one line per song.
/// </summary>
static class Check
{
    public static int Run(string folder)
    {
        AudioOut.Silent = true; int bad = 0; void Is(bool ok, string what) { if (!ok) bad++; Console.WriteLine((ok ? "ok   " : "FAIL ") + what); }
        var s = new MusicSettings { Look = AppLook.Oled, Repeat = RepeatMode.One, Playlists = { new Playlist { Name = "ä", Folder = "F", Paths = { "x" } } }, PlaylistFolders = { "F" }, Bands = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10] }; var back = JsonSerializer.Deserialize<MusicSettings>(JsonSerializer.Serialize(s, AppHost.Json), AppHost.Json)!; Is(back.Look == AppLook.Oled && back.Repeat == RepeatMode.One && back.Playlists[0] is { Name: "ä", Folder: "F" } && back.PlaylistFolders is ["F"] && back.Bands[9] == 10, "settings are written and read");
        var index = JsonSerializer.Deserialize<MusicLibrary.Index>(JsonSerializer.Serialize(new MusicLibrary.Index { Tracks = { new Track { Title = "Ü", DurationMs = 5, Composer = "ö", Cue = "", CueFrom = 7 } } }, AppHost.Json), AppHost.Json)!; Is(index.Tracks[0].Title == "Ü" && index.Tracks[0].DurationMs == 5 && index.Tracks[0] is { Composer: "ö", Cue: "", CueFrom: 7 } && index.Version == 2, "the library index too");
        var n = JsonSerializer.Deserialize<SongNotes.Book>(JsonSerializer.Serialize(new SongNotes.Book { Songs = { ["ä"] = new() { Favourite = true, Stars = 4, Plays = 3, Loud = -9.5 } } }, AppHost.Json), AppHost.Json)!; Is(n.Songs["ä"] is { Favourite: true, Stars: 4, Plays: 3, Loud: -9.5 }, "favourites and counts");
        var smart = JsonSerializer.Deserialize<MusicSettings>(JsonSerializer.Serialize(new MusicSettings { Crossfade = 4, Playlists = { new Playlist { Smart = new() { Any = true, Rules = [new() { Field = SmartField.Year, Test = SmartTest.More, Value = "2000" }] } } } }, AppHost.Json), AppHost.Json)!; Is(smart is { Crossfade: 4, Playlists: [{ Smart: { Any: true, Rules: [{ Field: SmartField.Year, Value: "2000" }] } }] }, "smart playlists");
        var copies = Directory.CreateTempSubdirectory("arctolite-check"); try { foreach (var f in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Where(f => MusicLibrary.Extensions.Contains(Path.GetExtension(f)) && !f.Contains("broken")).GroupBy(Path.GetExtension).Select(g => g.First())) { var c = Path.Combine(copies.FullName, "x" + Path.GetExtension(f)); File.Copy(f, c); string said = ""; try { TagEdit.Write(c, new SongEdit { Title = "Neu ü", Composer = "Ö", Comment = "c", Year = 2001, Lyrics = "la", Art = [0x89, (byte)'P', 1, 2, 3] }); } catch (IOException e) { said = e.Message; } Is(said == "", "tags are written: " + Path.GetExtension(f) + " " + said); } } finally { copies.Delete(true); }
        var outs = SoundOutputs.All(); Is(outs.All(x => x.Uid.Length > 0 && x.Name.Length > 0), $"{outs.Count} sound outputs; the Mac uses “{SoundOutputs.MacsOwn()}”");
        using var o = new AudioOut(); long id = 0; o.SetEqualizer(true, [3, 0, 0, 0, 0, 0, 0, 0, 0, 0]);
        foreach (var f in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Where(f => MusicLibrary.Extensions.Contains(Path.GetExtension(f))).Order())
        {
            string title = ""; try { using var t = TagLib.File.Create(f); title = t.Tag.Title ?? ""; } catch (Exception e) when (e is not OutOfMemoryException) { title = "(" + e.GetType().Name + ")"; }
            string why = ""; double length = 0; using var done = new ManualResetEventSlim(); long run = ++id; void L(long i, double s) { if (i == run) { length = s; done.Set(); } } void F(long i, string w) { if (i == run) { why = w; done.Set(); } } o.Loaded += L; o.Failed += F; o.Start(run, f, 0, true, () => false); done.Wait(15000); Thread.Sleep(250); double at = o.Position; o.Loaded -= L; o.Failed -= F;
            Is(at > 0.05 || Path.GetFileName(f).Contains("broken"), $"{Path.GetFileName(f)}: “{title}”, {length:0.0} s, at {at:0.00} {why}");
        }
        o.Stop(); o.Settle().Wait(2000); return bad == 0 ? 0 : 1;
    }
}
