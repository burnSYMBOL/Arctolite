using Arctolite.Core.Apps.Photos;
using Arctolite.Services;

namespace Arctolite.UI.Photos;

/// <summary>
/// Says when pictures come, go or change in the library's folders. macOS tells it (FSEvents): nothing is polled, and
/// changes that come in a burst are told once, a moment after they stop.
/// </summary>
public sealed class FolderWatch : IDisposable
{
    readonly List<FileSystemWatcher> _all = new(); readonly DispatcherTimer _calm = new() { Interval = TimeSpan.FromMilliseconds(900) }; int _posted;
    public event Action? Changed;
    public FolderWatch() => _calm.Tick += (_, _) => { _calm.Stop(); Changed?.Invoke(); };

    /// <summary>Watches these folders (and what is in them) from now on.</summary>
    public void Set(IReadOnlyList<string> folders)
    {
        if (_all.Select(w => w.Path).SequenceEqual(folders)) return; Clear();
        foreach (var f in folders)
            try { var w = new FileSystemWatcher(f) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size }; w.Created += Saw; w.Changed += Saw; w.Deleted += Saw; w.Renamed += (_, e) => { if (Counts(e.FullPath) || Counts(e.OldFullPath)) Tell(); }; w.Error += (_, _) => Tell(); w.EnableRaisingEvents = true; _all.Add(w); }
            catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { Log.Note("Can't watch a folder: " + e.GetType().Name); }
    }
    void Saw(object _, FileSystemEventArgs e) { if (Counts(e.FullPath) && !(e.ChangeType == WatcherChangeTypes.Changed && Path.GetExtension(e.FullPath) == "")) Tell(); }
    /// <summary>Only pictures, videos, kept edits and folders matter; not what goes on inside Apple Photos' library.</summary>
    static bool Counts(string path) { if (PhotoLibrary.IsInPackage(path)) return path.Contains("/originals/"); var n = Path.GetFileName(path); if (n.EndsWith(EditSidecar.Suffix, StringComparison.Ordinal)) return true; return n.Length > 0 && n[0] != '.' && (PhotoLibrary.IsImage(n) || PhotoLibrary.IsVideo(n) || Path.GetExtension(n) == "" || Directory.Exists(path)); }
    void Tell() { if (Interlocked.Exchange(ref _posted, 1) == 1) return; Dispatcher.UIThread.Post(() => { _posted = 0; _calm.Stop(); _calm.Start(); }); }
    void Clear() { foreach (var w in _all) w.Dispose(); _all.Clear(); _calm.Stop(); }
    public void Dispose() => Clear();
}
