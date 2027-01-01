using Arctolite.Services;

namespace Arctolite.Files;

/// <summary>
/// Songs open in Arctolite Music from here, whatever macOS itself would take for them (that isn't changed: Finder goes on as
/// before). Unless it isn't on this Mac, it's switched off in the settings, or the user gave that kind to another app.
/// </summary>
static class SongApp
{
    static readonly HashSet<string> Kinds_ = new(StringComparer.OrdinalIgnoreCase) { ".mp3", ".m4a", ".aac", ".flac", ".wav", ".aif", ".aiff", ".aifc", ".ogg", ".oga", ".opus", ".wma", ".alac", ".ape", ".wv", ".m3u", ".m3u8", ".cue" };
    public static bool Song(string path) => Kinds_.Contains(Path.GetExtension(path));
    /// <summary>Where Arctolite Music is: the one in Applications rather than one on an opened disk image.</summary>
    public static string? At
    {
        get
        {
            if (ArctoliteApps.InstalledStandIn is { } see) return see("music") ? "/Applications/Arctolite Music.app" : null;
            foreach (var p in new[] { "/Applications/Arctolite Music.app", Spots.Of("Applications/Arctolite Music.app") }) if (Directory.Exists(p)) return p;
            return Native.AppWithId(ArctoliteApps.Get("music").BundleId);
        }
    }
    public static bool Takes(string path) => FilesApp.Settings.SongsInMusic && Song(path) && !FilesApp.Settings.OtherPlayer.Contains(Path.GetExtension(path).ToLowerInvariant()) && At is not null;
    /// <summary>The apps for a file, the one that opens it here first.</summary>
    public static List<string> Apps(string path) { var l = Native.AppsFor(path); if (Song(path) && At is { } m) { l.RemoveAll(a => a == m || Path.GetFileName(a) == "Arctolite Music.app"); l.Insert(Takes(path) ? 0 : Math.Min(1, l.Count), m); } return l; }
    /// <summary>"Always open with" was used for a song: remembered here too.</summary>
    public static void Chosen(string app, string path)
    {
        if (!Song(path)) return; var k = Path.GetExtension(path).ToLowerInvariant(); var s = FilesApp.Settings; s.OtherPlayer.Remove(k); if (Path.GetFileName(app) == "Arctolite Music.app") s.SongsInMusic = true; else s.OtherPlayer.Add(k); FilesApp.Save();
    }
}
