using System.Windows;
using System.Windows.Controls;
using Arctolite.Core.Files;
using Arctolite.Services;

namespace Arctolite.UI;

/// <summary>
/// Arctolite Files: archives. Extract everything or just what's selected (from inside an archive, or an archive's own
/// menu), make a zip of the selection; each with a progress sheet and Cancel. Inside an archive nothing can be
/// changed (it's read-only): the commands that would say so.
/// </summary>
public sealed partial class FilesWindow
{
    /// <summary>True (with a note) when the current tab is inside an archive, where nothing can be changed.</summary>
    bool ReadOnlyHere()
    {
        if (!_active.IsArchive) return false;
        Toast("This is inside an archive, so it can't be changed here. Extract what you need first.");
        return true;
    }

    /// <summary>Extract from the archive that's open in this tab: the selection (or everything).</summary>
    async Task ExtractFromPane(bool all)
    {
        if (_active.ArchiveFile is not { } archive) return;
        var sel = _active.SelectedItems;
        if (!all && sel.Count == 0) { Toast("Select what to extract first, or choose Extract all."); return; }
        IReadOnlyCollection<string>? chosen = all ? null : sel.Select(i => _active.EntryOf(i.Path)).ToList();
        var strip = all ? "" : _active.ArchiveFolder;
        var dest = await PickExtractDestination(archive, all ? "Extract everything to…" : $"Extract {FilePane.Count(sel.Count)} to…");
        if (dest is null) return;
        await RunExtract(archive, dest, chosen, strip, intoNewFolder: all);
    }

    /// <summary>An archive's menu (outside it): "Extract here" (a folder next to it) or "Extract to…".</summary>
    async Task ExtractArchiveFile(string archive, bool choose)
    {
        string? dest = choose ? await PickExtractDestination(archive, "Extract to…") : Path.GetDirectoryName(archive);
        if (dest is null) return;
        await RunExtract(archive, dest, null, "", intoNewFolder: true);
    }

    async Task<string?> PickExtractDestination(string archive, string title)
    {
        var parent = Path.GetDirectoryName(archive)!;
        var options = new List<(string glyph, string text)> { (Glyph.Folder, $"Next to the archive, in “{Path.GetFileName(parent.TrimEnd('\\'))}”") };
        var targets = new List<Func<string?>> { () => parent };
        if (Other is { IsHome: false, IsSearch: false, IsArchive: false } other)
        {
            options.Add(("", "The other side: " + other.DisplayName));
            targets.Add(() => other.Path);
        }
        options.Add((Glyph.FolderOpen, "Choose a folder…"));
        targets.Add(() =>
        {
            var dlg = new Arctolite.UI.ArctolitePicker.OpenFolderDialog { Title = title, InitialDirectory = parent };
            return dlg.ShowDialog(this) == true ? dlg.FolderName : null;
        });
        int i = await Sheets.Pick(title, options);
        return i < 0 ? null : targets[i]();
    }

    /// <param name="intoNewFolder">
    /// Everything from an archive goes into a new folder named after it, unless the archive already holds just one
    /// folder (then that folder comes out as it is).
    /// </param>
    async Task RunExtract(string archive, string destParent, IReadOnlyCollection<string>? chosen, string strip, bool intoNewFolder)
    {
        ArchiveListing listing;
        try { listing = await Task.Run(() => FilePane.Listing(archive)); }
        catch (Exception ex) { Toast("Can't read this archive: " + ex.Message); return; }
        if (listing.Encrypted) { Toast("This archive is password protected, which Arctolite Files can't open yet. Use Open with… instead."); return; }
        var dest = destParent;
        if (intoNewFolder)
        {
            var top = listing.Children("").ToList();
            if (!(top.Count == 1 && top[0].IsFolder))
            {
                var stem = Path.GetFileName(archive);
                foreach (var m in new[] { ".tar.gz", ".tar.bz2", ".tar.xz" }) if (stem.EndsWith(m, StringComparison.OrdinalIgnoreCase)) { stem = stem[..^m.Length]; break; }
                if (stem == Path.GetFileName(archive)) stem = Path.GetFileNameWithoutExtension(archive);
                dest = Path.Combine(destParent, ArchiveFiles.Unique(destParent, stem, isFolder: true));
            }
        }
        long need = listing.Entries.Where(e => !e.IsFolder && ArchiveFiles.IsChosen(e.Path, chosen)).Sum(e => e.Size);
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(destParent));
            if (root is { Length: > 0 } && new DriveInfo(root) is { IsReady: true } d && d.AvailableFreeSpace < need
                && !await Sheets.Confirm("Not enough space?", $"This needs {FileOps.Size(need)} but only {FileOps.Size(d.AvailableFreeSpace)} is free there. Try anyway?", "Extract")) return;
        }
        catch { }
        int skipped = 0;
        var result = await RunWithProgress($"Extracting {Path.GetFileName(archive)}", (p, ct) =>
        {
            var top = ArchiveFiles.Extract(archive, dest, chosen, strip, p, ct, out skipped);
            return top;
        });
        if (result is null) return;
        FolderSizes.Forget(destParent);
        var msg = $"Extracted {FilePane.Count(result.Count)} to {Path.GetFileName(dest.TrimEnd('\\'))}";
        if (skipped > 0) msg += $" · {skipped} unsafe item{(skipped == 1 ? " was" : "s were")} skipped";
        Toast(msg);
        foreach (var p in AllPanes) if (!p.IsArchive) _ = p.Reload(keepScroll: true);
        // Show what came out.
        if (!_active.IsArchive && FileOps.SameFolder(_active.Path, dest) && result.Count == 1) await _active.Reveal(Path.Combine(dest, result[0]));
        else if (!_active.IsArchive && FileOps.SameFolder(_active.Path, destParent) && dest != destParent) await _active.Reveal(dest);
    }

    /// <summary>"Compress to a zip": a zip of the selection next to it, with progress and Cancel.</summary>
    async Task CompressSelected(FilePane pane)
    {
        var sel = pane.Selected;
        if (sel.Count == 0 || pane.IsArchive) return;
        var folder = Path.GetDirectoryName(sel[0].TrimEnd('\\'))!;
        var name = sel.Count == 1 ? Path.GetFileNameWithoutExtension(sel[0].TrimEnd('\\')) + ".zip" : "Archive.zip";
        var zip = Path.Combine(folder, FileOps.UniqueName(folder, name));
        var ok = await RunWithProgress("Making " + Path.GetFileName(zip), (p, ct) => { ArchiveFiles.CreateZip(sel, zip, p, ct); return true; });
        if (ok != true) return;
        FolderSizes.Forget(folder);
        if (!pane.IsSearch) await pane.Reveal(zip); else Toast("Made " + Path.GetFileName(zip));
    }

    /// <summary>
    /// Runs archive work in the background behind a sheet with a progress bar, what's happening, and Cancel.
    /// Returns the result, or default when cancelled or failed (a toast says why).
    /// </summary>
    async Task<T?> RunWithProgress<T>(string title, Func<IProgress<ArchiveProgress>, CancellationToken, T> work)
    {
        var cts = new CancellationTokenSource();
        Task<T>? job = null;
        Exception? error = null;
        T? result = default;
        using var live = Arctolite.UI.Notifications.LiveActivities.Job("files.archive." + Environment.TickCount64, "files", title, "");
        await Sheets.Show<bool?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header(title, "This can take a while for big archives."));
            var status = Ui.Text("Starting…", 14, Theme.SubText);
            status.TextTrimming = TextTrimming.CharacterEllipsis;
            s.Children.Add(status);
            var fill = new Border { Background = Theme.AccentBrush, CornerRadius = new CornerRadius(4), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
            var track = new Grid { Height = 8, Margin = new Thickness(0, 10, 0, 6) };
            track.Children.Add(new Border { Background = Theme.Track, CornerRadius = new CornerRadius(4) });
            track.Children.Add(fill);
            s.Children.Add(track);
            var cancel = new GlassButton(Glyph.Close, "Cancel");
            cancel.Click += () => { cts.Cancel(); status.Text = "Stopping…"; };
            s.Children.Add(SheetHost.Buttons(cancel));
            var progress = new Progress<ArchiveProgress>(p =>
            {
                double f = p.Total > 0 ? Math.Min(1, p.Done / (double)p.Total) : 0;
                fill.Width = track.ActualWidth * f;
                live.Report(f, p.Current);
                status.Text = $"{FileOps.Size(p.Done)}{(p.Total > 0 ? " of " + FileOps.Size(p.Total) : "")} · {p.Current}";
            });
            job = Task.Run(() => work(progress, cts.Token), cts.Token);
            job.ContinueWith(t =>
            {
                if (t.Status == TaskStatus.RanToCompletion) result = t.Result;
                else if (!t.IsCanceled && t.Exception?.GetBaseException() is { } ex && ex is not OperationCanceledException) error = ex;
                done(true);
            }, TaskScheduler.FromCurrentSynchronizationContext());
            return s;
        }, 520, dismissable: false);
        if (cts.IsCancellationRequested && error is null) { Toast("Stopped."); return default; }
        if (error is not null)
        {
            Log.Info("Archive: " + error.Message);
            Toast(error is ArchiveLimitException ? error.Message : "That didn't work: " + error.Message);
            return default;
        }
        if (!IsActive) Arctolite.UI.Notifications.AppAlerts.Finished("files", title.TrimEnd('…', '.') + ": done", "Finished in Arctolite Files.");
        return result;
    }
}
