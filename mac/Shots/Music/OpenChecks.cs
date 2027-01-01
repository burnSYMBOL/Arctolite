using Avalonia.Headless;
using Avalonia.Input.Raw;
using Arctolite.Checks;
using Arctolite.Services;
using Arctolite.UI;
using Arctolite.UI.Apps;
using Arctolite.UI.Apps.Music;

namespace Arctolite.Checks;

/// <summary>1.2.1: songs from anywhere, with the Open button or dropped on the window.</summary>
static class OpenChecks
{
    public static async Task Run(Drive d, string music)
    {
        var w = (MusicWindow)d.W; var p = w.Player; var at = Path.Combine(d.Dir, "Downloads", "New"); Directory.CreateDirectory(at); TestMusic.Song(Path.Combine(at, "b.mp3"), 6, 330, null, "title=Second Song", "track=2"); TestMusic.Song(Path.Combine(at, "a.flac"), 6, 440, null, "title=First Song", "track=1"); File.WriteAllText(Path.Combine(at, "read me.txt"), "no music");
        d.Is(await d.Until(() => w.Library.Tracks.Count >= 19, 15000), "the library is found"); await d.Pump(300); int had = w.Library.Tracks.Count; bool There() => d.Sees("Drop to play");
        var kind = typeof(Avalonia.Platform.Storage.IStorageFile).Assembly.GetType("Avalonia.Platform.Storage.FileIO.BclStorageFile")!; var dir = typeof(Avalonia.Platform.Storage.IStorageFile).Assembly.GetType("Avalonia.Platform.Storage.FileIO.BclStorageFolder")!;
        DataTransfer Of(params string[] files) { var t = new DataTransfer(); foreach (var f in files) { var i = new DataTransferItem(); i.SetFile((Avalonia.Platform.Storage.IStorageItem)(Directory.Exists(f) ? Activator.CreateInstance(dir, new DirectoryInfo(f)) : Activator.CreateInstance(kind, new FileInfo(f)))!); t.Add(i); } return t; }
        DragDropEffects Hold(RawDragEventType what, Point q, DataTransfer t) { d.W.DragDrop(q, what, t, DragDropEffects.Copy); return 0; }
        // Over every part of the window: the list, the bar at the bottom, the bar at the top.
        foreach (var (q, where) in new[] { (new Point(500, 300), "the albums"), (new Point(500, d.W.Bounds.Height - 40), "the player at the bottom"), (new Point(400, 20), "the top"), (new Point(3, 300), "the edge") })
        {
            var t = Of(Path.Combine(at, "b.mp3")); Hold(RawDragEventType.DragEnter, q, t); Hold(RawDragEventType.DragOver, q, t); await d.Pump(60); d.Is(There(), "held over " + where + ": it says so"); if (where == "the albums") await d.Pic("90-drop"); Hold(RawDragEventType.DragLeave, q, t); await d.Pump(250); d.Is(!There(), "and not any more once it's gone");
        }
        { var t = Of(Path.Combine(at, "b.mp3")); Hold(RawDragEventType.DragEnter, new(300, 300), t); for (int x = 300; x < 900; x += 40) { Hold(RawDragEventType.DragOver, new(x, 300), t); await d.Pump(30); if (!There()) { d.Is(false, "it doesn't flicker while moving"); break; } }
          Hold(RawDragEventType.Drop, new(900, 300), t); await d.Until(() => p.Current?.EndsWith("b.mp3") == true, 4000); d.Is(p.Current?.EndsWith("b.mp3") == true && !There(), "dropped: it plays", p.Current); d.Is(await d.Until(() => p.Position.TotalSeconds > 0.3, 4000), "really"); d.Is(p.Queue.Count() == 2, "its folder goes on after it", p.Queue.Count().ToString()); d.Is(d.Toast?.Contains("Playing Second Song") == true && d.Named("Add “New” to the library") is not null, "it says what plays and offers to keep the folder", d.Toast); await d.Pic("91-dropped"); }
        await d.Click("Add “New” to the library"); d.Is(await d.Until(() => w.Library.Tracks.Count(x => x.Path.StartsWith(at)) == 2 && w.Settings.Folders.Contains(at), 8000), "kept: the folder is in the library", $"{had} → {w.Library.Tracks.Count}");
        { var t = Of(Path.Combine(at, "a.flac"), Path.Combine(at, "b.mp3")); Hold(RawDragEventType.DragEnter, new(300, 300), t); Hold(RawDragEventType.Drop, new(300, 300), t); await d.Until(() => p.Current?.EndsWith("a.flac") == true, 4000); d.Is(p.Current?.EndsWith("a.flac") == true && p.Queue.Count() == 2, "two dropped: both, in order", p.Current); d.Is(d.Toast == "Playing First Song", "in the library already: nothing is offered", d.Toast); }
        { var t = Of(Path.Combine(at, "read me.txt")); Hold(RawDragEventType.DragEnter, new(300, 300), t); Hold(RawDragEventType.Drop, new(300, 300), t); await d.Pump(300); d.Is(d.Toast?.Contains("plays songs, playlists and folders") == true, "something else: it says what it plays", d.Toast); }
        { var t = new DataTransfer(); t.Add(DataTransferItem.CreateText("hello")); Hold(RawDragEventType.DragEnter, new(300, 300), t); await d.Pump(60); d.Is(!There(), "text isn't offered a place"); }
        // The button, always there.
        Pick.Answer = _ => Path.Combine(at, "b.mp3"); foreach (var s in new[] { "Albums", "Songs", "Search" }) { await d.Click(s); d.Is(d.Named("Open songs") is { IsEffectivelyVisible: true }, "the Open button is there on " + s); }
        p.Pause(); await d.Click("Open songs"); d.Is(await d.Until(() => p.Current?.EndsWith("b.mp3") == true && p.IsPlaying, 4000), "it opens and plays a song", p.Current); await d.Pic("92-open-button");
    }
}
