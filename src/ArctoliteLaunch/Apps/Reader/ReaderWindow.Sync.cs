using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Arctolite.Core.Apps.Reader;
using Arctolite.Services;
using Arctolite.UI.Apps.Music;

namespace Arctolite.UI.Apps.Reader;

/// <summary>
/// Reading progress and highlights synced through a folder (OneDrive by default): pulled before a book opens (so it
/// opens where you were on another PC), pushed a few seconds after you turn pages or change highlights, and when the
/// book closes. All file work is off the UI thread.
/// </summary>
public sealed partial class ReaderWindow
{
    DispatcherTimer? _syncTimer;
    /// <summary>Page moves right after opening are the book settling, not reading (they don't count as a new place).</summary>
    DateTime _openedAt;
    static readonly SemaphoreSlim SyncGate = new(1, 1);

    string? SyncFolder => _s.SyncEnabled && _s.SyncFolder is { Length: > 0 } f ? f : null;

    static string DeviceName => Environment.MachineName;

    /// <summary>This PC's copy of a book, for syncing (made on the UI thread; the lists are copies).</summary>
    static SyncedBook Snapshot(BookEntry b) => new()
    {
        Fingerprint = b.Fingerprint ?? "",
        Title = b.Title,
        Author = b.Author,
        Place = b.PlaceModified == default ? null : new SyncPlace
        {
            Chapter = b.Place.Chapter, Fraction = b.Place.Fraction, Page = b.Place.Page, Progress = b.Progress,
            Modified = b.PlaceModified, Device = DeviceName,
        },
        Annotations = b.Annotations.Select(a => a.Clone()).ToList(),
    };

    /// <summary>Called when the place changes: a real move (not the book settling as it opens) dates the place.</summary>
    void PlaceMoved(BookPlace before, BookPlace now)
    {
        if (_book is null || (DateTime.Now - _openedAt).TotalSeconds < 1.5) return;
        if (before.Chapter == now.Chapter && before.Page == now.Page && Math.Abs(before.Fraction - now.Fraction) < 0.0005) return;
        _book.PlaceModified = DateTime.UtcNow;
        SyncSoon();
    }

    void SyncSoon()
    {
        if (SyncFolder is null || _book is null) return;
        if (_syncTimer is null)
        {
            _syncTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            _syncTimer.Tick += (_, _) => { _syncTimer.Stop(); if (_book is { } b) _ = SyncBook(b, pull: false); };
        }
        _syncTimer.Stop();
        _syncTimer.Start();
    }

    /// <summary>Syncs a book now. <paramref name="pull"/>: before it opens (its place may move to where another PC was).</summary>
    async Task SyncBook(BookEntry b, bool pull, int timeoutMs = 0)
    {
        if (SyncFolder is not { } folder) return;
        try
        {
            if (b.Fingerprint is null)
            {
                var path = b.Path;
                var fp = Task.Run(() => ReaderSync.Fingerprint(path));
                // A cloud placeholder or slow drive mustn't hold the book up either.
                if (timeoutMs > 0 && await Task.WhenAny(fp, Task.Delay(timeoutMs)) != fp) { Log.Info("Reader sync: slow file, going on without it"); return; }
                b.Fingerprint = await fp;
            }
            var local = Snapshot(b);
            var work = Task.Run(async () =>
            {
                await SyncGate.WaitAsync();
                try { return ReaderSync.Sync(folder, local); }
                finally { SyncGate.Release(); }
            });
            if (timeoutMs > 0 && await Task.WhenAny(work, Task.Delay(timeoutMs)) != work) { Log.Info("Reader sync: slow folder, going on without it"); return; }
            var (merged, fromElsewhere) = await work;
            bool marks = ReaderSync.ApplyTo(b.Annotations, merged.Annotations);
            if (fromElsewhere && merged.Place is { } p)
            {
                b.Place = new BookPlace { Chapter = p.Chapter, Fraction = p.Fraction, Page = p.Page };
                b.Progress = p.Progress;
                b.PlaceModified = p.Modified;
                var where = p.Device.Length > 0 && !string.Equals(p.Device, DeviceName, StringComparison.OrdinalIgnoreCase) ? " on " + p.Device : "";
                if (pull) Toast($"Opened where you were{where} ({(int)Math.Round(p.Progress * 100)}%)");
                else if (_book == b && _view is { } v)
                {
                    var place = b.Place;
                    Toast($"You read further{where}: {(int)Math.Round(p.Progress * 100)}%", "Go there", () => { if (_view == v) v.GoTo(place); });
                }
            }
            if (marks || fromElsewhere) _lib.Save();
            if (marks && _book == b) Notable?.RefreshMarks();
        }
        catch (Exception ex) { Log.Info("Reader sync: " + ex.Message); }
    }

    /// <summary>The sync part of Reader Settings.</summary>
    void SyncSettings(StackPanel s)
    {
        s.Children.Add(Label("Sync"));
        var row = new DockPanel();
        var toggle = new ToggleSwitch(_s.SyncEnabled);
        DockPanel.SetDock(toggle, Dock.Right);
        row.Children.Add(toggle);
        row.Children.Add(Ui.Text("Sync reading progress and highlights", 16, Theme.Text, wrap: true));
        s.Children.Add(row);
        var where = Ui.Text("", 13, Theme.SubText, wrap: true);
        where.Margin = new Thickness(0, 6, 0, 0);
        s.Children.Add(where);
        var choose = new GlassButton(G.Folder, "Choose Folder…") { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) };
        s.Children.Add(choose);
        void Show()
        {
            where.Text = _s.SyncFolder is { Length: > 0 } f
                ? "Your place and highlights in each book are kept in " + f + ". Point Arctolite Reader on your other PCs at the same folder (OneDrive, or any folder a sync app keeps the same) and they'll stay in step. Only a small file per book is stored there, never the books."
                : "Choose a folder that a sync service keeps the same on your PCs (OneDrive, Dropbox, a network share). OneDrive is used when it's set up.";
            choose.Visibility = _s.SyncEnabled ? Visibility.Visible : Visibility.Collapsed;
        }
        bool PickFolder()
        {
            var dlg = new Arctolite.UI.ArctolitePicker.OpenFolderDialog { Title = "Folder to sync your reading through" };
            if (_s.SyncFolder is { Length: > 0 } cur && Directory.Exists(Path.GetDirectoryName(cur) ?? cur)) dlg.InitialDirectory = Directory.Exists(cur) ? cur : Path.GetDirectoryName(cur);
            if (dlg.ShowDialog(this) != true) return false;
            _s.SyncFolder = dlg.FolderName;
            return true;
        }
        toggle.Toggled += on =>
        {
            if (on && _s.SyncFolder is not { Length: > 0 })
            {
                _s.SyncFolder = ReaderSync.DefaultFolder(Environment.GetEnvironmentVariable);
                if (_s.SyncFolder is null && !PickFolder()) { toggle.IsOn = false; return; }
            }
            _s.SyncEnabled = on;
            SaveSoon();
            Show();
            if (on && _book is { } b) _ = SyncBook(b, pull: false);
        };
        choose.Click += () => { if (PickFolder()) { SaveSoon(); Show(); if (_book is { } b) _ = SyncBook(b, pull: false); } };
        Show();
    }
}
