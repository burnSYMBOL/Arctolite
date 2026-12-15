using System.Diagnostics;
using Arctolite.Core.Models;
using Arctolite.Core.Settings;

namespace Arctolite.Services;

/// <summary>
/// File actions behind drag and drop: open files with an app, and move/copy files into a folder using Windows' own
/// progress, "replace or skip" and undo-able Recycle Bin dialogs.
/// </summary>
public static class FileDrops
{
    /// <summary>Opens the files with an app (its exe gets the paths as arguments, like dropping on its icon in Explorer).</summary>
    public static bool OpenWith(AppEntry app, IReadOnlyList<string> files, out string? note)
    {
        note = null;
        try
        {
            var exe = app.ExecutablePath;
            if (exe is not null && File.Exists(exe) && !Path.GetFileName(exe).Equals("explorer.exe", StringComparison.OrdinalIgnoreCase))
            {
                // A trailing backslash before the closing quote would escape it ("D:\"), so double it.
                var args = string.Join(" ", files.Select(f => $"\"{(f.EndsWith('\\') ? f + "\\" : f)}\""));
                Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(files[0]) ?? "" });
                return true;
            }
            // Store apps and shortcuts without a known program: open each file with its usual app instead.
            foreach (var f in files) Process.Start(new ProcessStartInfo(f) { UseShellExecute = true });
            note = $"{app.Name} doesn't accept dropped files, so they opened in their usual apps.";
            return true;
        }
        catch (Exception ex) { note = ex.Message; return false; }
    }

    /// <summary>Same drive moves, another drive copies — like File Explorer. Ctrl forces copy, Shift forces move.</summary>
    public static bool ShouldMove(IReadOnlyList<string> files, string destFolder, FolderDropMode mode, bool ctrl, bool shift)
    {
        if (ctrl) return false;
        if (shift) return true;
        return mode switch
        {
            FolderDropMode.Move => true,
            FolderDropMode.Copy => false,
            _ => files.All(f => string.Equals(Path.GetPathRoot(f), Path.GetPathRoot(destFolder), StringComparison.OrdinalIgnoreCase)),
        };
    }

    /// <summary>
    /// Moves or copies on a background thread with Windows' standard dialogs (progress, name conflicts).
    /// Returns how many items were handled. Items already in the folder are skipped.
    /// </summary>
    public static Task<int> TransferAsync(IReadOnlyList<string> files, string destFolder, bool move)
    {
        var tcs = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var t = new Thread(() =>
        {
            int done = 0;
            foreach (var src in files)
            {
                try
                {
                    var name = Path.GetFileName(src.TrimEnd('\\'));
                    if (string.IsNullOrEmpty(name)) continue;
                    var dest = Path.Combine(destFolder, name);
                    var srcParent = Path.GetDirectoryName(src.TrimEnd('\\')) ?? "";
                    if (string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(srcParent)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(destFolder)), StringComparison.OrdinalIgnoreCase)) continue; // already there
                    var ui = Microsoft.VisualBasic.FileIO.UIOption.AllDialogs;
                    var cancel = Microsoft.VisualBasic.FileIO.UICancelOption.DoNothing;
                    if (Directory.Exists(src))
                    {
                        if (dest.StartsWith(src.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)) continue; // into itself
                        if (move) Microsoft.VisualBasic.FileIO.FileSystem.MoveDirectory(src, dest, ui, cancel);
                        else Microsoft.VisualBasic.FileIO.FileSystem.CopyDirectory(src, dest, ui, cancel);
                    }
                    else if (File.Exists(src))
                    {
                        if (move) Microsoft.VisualBasic.FileIO.FileSystem.MoveFile(src, dest, ui, cancel);
                        else Microsoft.VisualBasic.FileIO.FileSystem.CopyFile(src, dest, ui, cancel);
                    }
                    else continue;
                    // Cancel/Skip in Windows' dialog doesn't throw: only count what actually arrived.
                    bool arrived = File.Exists(dest) || Directory.Exists(dest);
                    bool gone = !move || (!File.Exists(src) && !Directory.Exists(src));
                    if (arrived && gone) done++;
                }
                catch (Exception ex) { Log.Warn("File drop: " + ex.Message); }
            }
            tcs.TrySetResult(done);
        }) { IsBackground = true, Name = $"{Brand.Name} file transfer" };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        return tcs.Task;
    }
}
