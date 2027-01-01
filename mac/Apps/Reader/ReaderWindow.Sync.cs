namespace Arctolite.UI.Apps.Reader;

/// <summary>
/// Reading progress and highlights synced through a folder the person chose (iCloud Drive, Dropbox…): pulled before a book
/// opens, so it opens where you were on another computer, and pushed a few seconds after you turn pages or change
/// highlights and when the book closes. Off until it's turned on. All file work is off the UI thread.
/// </summary>
public sealed partial class ReaderWindow
{
    DispatcherTimer? _syncTimer; long _openedAt; static readonly SemaphoreSlim SyncGate = new(1, 1); string? SyncFolder => _s.SyncEnabled && _s.SyncFolder is { Length: > 0 } f ? f : null; static string DeviceName => Environment.MachineName;
    static SyncedBook Snapshot(BookEntry b) => new() { Fingerprint = b.Fingerprint ?? "", Title = b.Title, Author = b.Author, Place = b.PlaceModified == default ? null : new SyncPlace { Chapter = b.Place.Chapter, Fraction = b.Place.Fraction, Page = b.Place.Page, Progress = b.Progress, Modified = b.PlaceModified, Device = DeviceName }, Annotations = b.Annotations.Select(a => a.Clone()).ToList() };
    /// <summary>A real move (not the book settling as it opens) dates the place.</summary>
    void PlaceMoved(BookPlace before, BookPlace now) { if (_book is null || Environment.TickCount64 - _openedAt < 1500 || before.Chapter == now.Chapter && before.Page == now.Page && Math.Abs(before.Fraction - now.Fraction) < 0.0005) return; _book.PlaceModified = DateTime.UtcNow; SyncSoon(); }
    void SyncSoon() { if (SyncFolder is null || _book is null) return; if (_syncTimer is null) { _syncTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) }; _syncTimer.Tick += (_, _) => { _syncTimer.Stop(); if (_book is { } b) _ = SyncBook(b, pull: false); }; } _syncTimer.Stop(); _syncTimer.Start(); }

    internal async Task SyncBook(BookEntry b, bool pull, int timeoutMs = 0)
    {
        if (SyncFolder is not { } folder) return;
        try
        {
            if (b.Fingerprint is null) { var path = b.Path; var fp = Task.Run(() => ReaderSync.Fingerprint(path)); if (timeoutMs > 0 && await Task.WhenAny(fp, Task.Delay(timeoutMs)) != fp) { Log.Info("Reader sync: slow file, going on without it"); return; } b.Fingerprint = await fp; }
            var local = Snapshot(b); var work = Task.Run(async () => { await SyncGate.WaitAsync(); try { return ReaderSync.Sync(folder, local); } finally { SyncGate.Release(); } }); if (timeoutMs > 0 && await Task.WhenAny(work, Task.Delay(timeoutMs)) != work) { Log.Info("Reader sync: slow folder, going on without it"); return; }
            var (merged, elsewhere) = await work; bool marks = ReaderSync.ApplyTo(b.Annotations, merged.Annotations);
            // (Moved on here while the folder answered: the newer place stays.)
            if (elsewhere && merged.Place is { } p && p.Modified > b.PlaceModified)
            {
                var place = new BookPlace { Chapter = p.Chapter, Fraction = p.Fraction, Page = p.Page }; var where = p.Device.Length > 0 && !p.Device.Equals(DeviceName, StringComparison.OrdinalIgnoreCase) ? " on " + p.Device : "";
                if (pull || _book != b) { b.Place = place; b.Progress = p.Progress; b.PlaceModified = p.Modified; if (pull) Toast($"Opened where you were{where} ({(int)Math.Round(p.Progress * 100)}%)"); } else if (_view is { } v) Toast($"You read further{where}: {(int)Math.Round(p.Progress * 100)}%", "Go there", () => { if (_view == v) { Remember(v.Place); v.GoTo(place); } });
            }
            if (marks || elsewhere) _lib.Save(); if (marks && _book == b) Notable?.RefreshMarks();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException) { Log.Info("Reader sync: " + ex.GetType().Name); }
    }

    void SyncSettings(StackPanel s)
    {
        s.Children.Add(Label("Sync")); var row = new DockPanel(); var toggle = new ToggleSwitch(_s.SyncEnabled); AutomationProperties.SetName(toggle, "Sync reading progress and highlights"); DockPanel.SetDock(toggle, Dock.Right); row.Children.Add(toggle); row.Children.Add(Ui.Text("Sync reading progress and highlights", 14, wrap: true)); s.Children.Add(row); var where = Hint(""); s.Children.Add(where); var choose = new GlassButton(G.Folder, "Choose Folder…") { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) }; s.Children.Add(choose);
        void Show() { where.Text = _s.SyncFolder is { Length: > 0 } f ? "Your place and highlights are kept in “" + Path.GetFileName(f.TrimEnd('/')) + "”. Point Arctolite Reader on your other computers at the same folder. Only a small file per book is stored there, never the books." : "Choose a folder that a sync service keeps the same on your computers (iCloud Drive, Dropbox, a shared drive)."; choose.IsVisible = _s.SyncEnabled; ToolTip.SetTip(where, _s.SyncFolder); }
        async Task<bool> Choose() { if (await Pick.Folder(this, "Folder to sync your reading through") is not { } f) return false; _s.SyncFolder = f; return true; } void Now() { SaveSoon(); Show(); if (_s.SyncEnabled && _book is { } b) _ = SyncBook(b, pull: false); }
        toggle.Toggled += async on => { if (on && _s.SyncFolder is not { Length: > 0 } && !await Choose()) { toggle.IsOn = false; return; } _s.SyncEnabled = on; Now(); }; choose.Click += async () => { if (await Choose()) Now(); }; Show();
    }
}
