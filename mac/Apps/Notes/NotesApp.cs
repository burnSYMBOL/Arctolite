using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Arctolite.Services;
using Avalonia.Controls.ApplicationLifetimes;
using AvaloniaEdit.Document;

namespace Arctolite.UI.Apps.Notes;

/// <summary>
/// Arctolite Notes: a Sublime Text-like editor that also works as a simple notes app. Opens files and folders from
/// Finder. Unsaved and untitled text is kept across restarts and crashes (hot exit): each running copy of Notes keeps
/// its own session file in the data folder, and the next copy to start picks up any session whose owner has gone.
/// </summary>
public static class NotesApp
{
    public static ArctoliteAppInfo Info => ArctoliteApps.Get("notes");

    static NotesSettings? _settings;
    public static NotesSettings Settings => _settings ??= Load();

    static NotesSettings Load()
    {
        var s = AppHost.Load<NotesSettings>(Info);
        s.FontSize = Math.Clamp(s.FontSize, 8, 48);
        s.TabSize = s.TabSize is 2 or 4 or 8 ? s.TabSize : 4;
        if (string.IsNullOrWhiteSpace(s.FontFamily)) s.FontFamily = new NotesSettings().FontFamily;
        s.Recent ??= new();
        return s;
    }

    /// <summary>Open Notes windows.</summary>
    internal static readonly List<NotesWindow> Windows = new();
    internal static NotesWindow? LastActive;
    /// <summary>⌘Q or logging out: everything is saved already, the windows just go.</summary>
    internal static bool Quitting;
    static bool _started;
    static List<NotesWindow> _later = new();

    /// <summary>The first window: the last session comes back, or a fresh one with an empty tab. Further windows of the session show once this one is up.</summary>
    internal static NotesWindow Start()
    {
        if (!_started)
        {
            _started = true; NotesStore.Settle(); ClaimLock(); Restore(); HookExit(); ApplyQuick();
            if (Windows.Count > 0) { _later = Windows.Skip(1).ToList(); return LastActive = Windows[0]; }
        }
        return Add(new NotesWindow(), fresh: true);
    }
    /// <summary>Once the first window is on screen.</summary>
    internal static void ShowRest() { foreach (var w in _later) w.Show(); _later = new(); }

    static NotesWindow Add(NotesWindow w, bool fresh) { Windows.Add(w); LastActive = w; if (fresh) w.NewTab(); return w; }

    /// <summary>A new window with an empty untitled tab.</summary>
    internal static NotesWindow NewWindow()
    {
        var from = LastActive; var w = Add(new NotesWindow(), fresh: true);
        if (from is not null && !MacApp.Headless)
        {
            w.WindowStartupLocation = WindowStartupLocation.Manual; w.Width = from.Width; w.Height = from.Height; var at = from.Position + new PixelPoint(28, 28);
            w.Opened += (_, _) => w.Position = at; if (MacApp.Menus is { } add) { var m = new NativeMenu(); add(m); NativeMenu.SetMenu(w, m); }
        }
        w.Show(); w.Activate(); return w;
    }

    /// <summary>Files and folders from Finder: tabs in the window used last.</summary>
    internal static void OpenFiles(IReadOnlyList<string> files)
    {
        var w = LastActive ?? Windows.LastOrDefault(); if (w is null) return; foreach (var f in files) w.Go(w.OpenPath(f)); if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal; w.Activate();
    }

    // ───────── a note from anywhere ─────────

    internal static KeyCombo Keys => new(Settings.QuickKey, Settings.QuickMods); internal static string KeyLabel => QuickKeys.Label(Keys, Settings.QuickKeyName);
    /// <summary>Why the shortcut doesn't work. Null: it does, or it's off.</summary>
    internal static string? Trouble { get; private set; }
    /// <summary>The window put away while Notes stays in the menu bar.</summary>
    internal static NotesWindow? Hidden { get; private set; }

    /// <summary>Brings the shortcut and the menu bar item in line with the settings.</summary>
    internal static void ApplyQuick()
    {
        Trouble = null; if (!Settings.QuickNote) QuickKeys.Release(); else if (!QuickKeys.Take(Keys, QuickNote)) Trouble = $"{KeyLabel} is taken by another app. Choose other keys here."; MacApp.Reopened = () => Bring();
        if (!Settings.StayInMenuBar) { StatusItem.Remove(); return; } StatusItem.Set("note.text", null, [new("New Note" + (Settings.QuickNote && Trouble is null ? "   " + KeyLabel : ""), QuickNote), new("Search Notes…", () => { if (Bring() is { } w) w.Side.StartSearch(false); }), new("-", null), new("Open Arctolite Notes", () => Bring())]);
    }
    /// <summary>The shortcut, or the menu bar: Notes comes to the front with an empty note.</summary>
    internal static void QuickNote() { if (Bring() is { } w && !w.HasSheet) w.NewNote(); }
    internal static NotesWindow? Bring()
    {
        if (Hidden is { } h) { Hidden = null; Front.InDock(true); h.Show(); } var w = LastActive ?? Windows.LastOrDefault(); if (w is null) return null; if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal; w.Activate(); return w;
    }
    /// <summary>Closing the last window: with "Stay in the menu bar" it's only put away, everything saved and locked notes closed.</summary>
    internal static bool Stays(NotesWindow w, WindowClosingEventArgs e)
    {
        if (!Settings.StayInMenuBar || Quitting || Windows.Count > 1 || e.CloseReason is WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown) return false; e.Cancel = true; w.SaveForExit(); SaveSession(); if (w.HasUnsafeText) { w.SayUnsafe(); return true; }
        Dispatcher.UIThread.Post(() => { w.Go(w.PutAway()); if (w.WindowState == WindowState.FullScreen) w.WindowState = WindowState.Normal; Hidden = w; w.Hide(); Front.InDock(false); }); return true;
    }

    // ───────── hot exit ─────────

    static string SessionId = Guid.NewGuid().ToString("N")[..12];
    static FileStream? _lock;
    static bool _othersRunning;
    static string Dir => NotesStore.Dir;
    static string SessionFile(string id) => Path.Combine(Dir, $"session-{id}.json");
    static string LockFile(string id) => Path.Combine(Dir, $"session-{id}.lock");
    internal static string BufferPath(string id) => Path.Combine(NotesStore.BuffersDir, id + ".txt");

    /// <summary>Holds this process's lock file open, so other copies of Notes leave its session alone.</summary>
    static void ClaimLock()
    {
        try { _lock = new FileStream(LockFile(SessionId), FileMode.Create, FileAccess.ReadWrite, FileShare.None); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn("Notes session lock: " + ex.Message); }
    }

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals };
    static readonly Lock Writing = new(); static Task _writer = Task.CompletedTask; static int _asked; static bool _told;

    sealed record Buffer(NotesTab Tab, ITextSource Text, ITextSourceVersion Version);

    /// <summary>
    /// Keeps every window's tabs (and the text of unsaved ones) so they come back next time. In the background, one after the
    /// other; <paramref name="now"/>: finished when this returns (closing). True when everything is on the disk.
    /// </summary>
    internal static bool SaveSession(bool now = false)
    {
        var session = new NotesSession(); var buffers = new List<Buffer>(); var keep = new HashSet<string>();
        foreach (var w in Windows) session.Windows.Add(w.ToSession(t => { if (!t.Same(t.Buffered)) buffers.Add(new(t, t.Document.CreateSnapshot(), t.Document.Version)); }, keep));
        int turn = ++_asked;
        bool Write()
        {
            lock (Writing)
            {
                try
                {
                    // First the text, then the list that points to it, so the list never promises what isn't there.
                    foreach (var b in buffers) { Put(BufferPath(b.Tab.Id), b.Text); b.Tab.Buffered = b.Version; }
                    if (turn < _asked && !now) return true; // a newer list is on its way
                    Storage.Put(SessionFile(SessionId), JsonSerializer.SerializeToUtf8Bytes(session, Json));
                    foreach (var t in session.Windows.SelectMany(w => w.Tabs)) if (!t.Buffered && File.Exists(BufferPath(t.Id))) File.Delete(BufferPath(t.Id));
                    _told = false; return true;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Log.Warn("Notes session: " + ex.Message); if (!_told) { _told = true; Dispatcher.UIThread.Post(() => LastActive?.Toast("Unsaved text can't be kept safe right now: " + NoteFiles.Say(ex))); } return false;
                }
            }
        }
        if (now) return Write(); _writer = _writer.ContinueWith(_ => { Write(); }, TaskScheduler.Default); return true;
    }
    /// <summary>For the checks: what was asked for is written.</summary>
    internal static Task Written => _writer;

    static void Put(string path, ITextSource text)
    { var tmp = path + ".new"; using (var f = new FileStream(tmp, FileMode.Create, FileAccess.Write)) { using (var w = new StreamWriter(f, new UTF8Encoding(false), 1 << 16, true)) text.WriteTextTo(w); f.Flush(true); } File.Move(tmp, path, true); }

    internal static void DeleteBuffer(NotesTab t)
    {
        t.Buffered = null; var p = BufferPath(t.Id); _writer = _writer.ContinueWith(_ => { lock (Writing) try { File.Delete(p); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }, TaskScheduler.Default);
    }

    static bool _hooked;
    /// <summary>Quitting (⌘Q, logging out, shutting down) saves everything first, then the windows close without a question.</summary>
    static void HookExit()
    {
        if (_hooked || Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime d) return; _hooked = true;
        d.ShutdownMode = ShutdownMode.OnLastWindowClose;
        d.ShutdownRequested += (_, e) => { if (Windows.Count == 0 || Quitting) return; if (ReadyToQuit(out var stop)) Quitting = true; else { e.Cancel = true; stop!.SayUnsafe(); } };
    }
    /// <summary>Saves what saves itself and keeps the rest for next time. False when text would be lost (a locked note that can't be saved, or a full disk).</summary>
    internal static bool ReadyToQuit(out NotesWindow? stop)
    {
        foreach (var w in Windows.ToList()) w.SaveForExit(); stop = Windows.FirstOrDefault(w => w.HasUnsafeText); if (stop is not null) return false;
        if (SaveSession(now: true)) return true; stop = Windows.FirstOrDefault(w => w.Tabs.Any(t => t.IsDirty)); return stop is null;
    }

    /// <summary>Reopens the windows and tabs of every session whose Notes has closed or crashed.</summary>
    static void Restore()
    {
        var sessions = new List<NotesSession>(); var used = new List<string>(); bool damaged = false;
        try
        {
            foreach (var file in Directory.GetFiles(Dir, "session-*.json"))
            {
                var id = Path.GetFileNameWithoutExtension(file)["session-".Length..];
                if (id == SessionId) continue;
                FileStream probe;
                try { probe = new FileStream(LockFile(id), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
                catch (IOException) { _othersRunning = true; continue; } // another copy of Notes is still using it
                try { if (JsonSerializer.Deserialize<NotesSession>(File.ReadAllText(file), Json) is { } s) sessions.Add(s); used.Add(file); }
                catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { Log.Warn("Notes session read: " + ex.Message); damaged = true; try { File.Move(file, file + ".broken", true); } catch (IOException) { } }
                finally { probe.Dispose(); try { File.Delete(LockFile(id)); } catch (IOException) { } }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn("Notes sessions: " + ex.Message); }

        var restored = new HashSet<string>();
        foreach (var sw in sessions.SelectMany(s => s.Windows))
        {
            var tabs = new List<NotesTab>(); NotesTab? front = null;
            for (int i = 0; i < sw.Tabs.Count; i++) { if (RestoreTab(sw.Tabs[i]) is { } t && restored.Add(t.Id)) { tabs.Add(t); if (i <= sw.Active || front is null) front = t; } }
            if (tabs.Count == 0 && sw.Folder is null) continue;
            var w = Add(new NotesWindow(), fresh: false); w.Place(sw);
            foreach (var t in tabs) w.AddTab(t, activate: false, atEnd: true);
            if (front is null) w.NewTab(); else w.Activate(front); if (sw.Beside is { } at && at >= 0 && at < sw.Tabs.Count && tabs.FirstOrDefault(t => t != front && t.Path is not null && t.Path == sw.Tabs[at].Path) is { } other) w.ShowBeside(other);
            if (sw.Folder is not null) w.Go(w.SetFolder(sw.Folder));
        }
        // The list was damaged: whatever unsaved text is still there comes back as untitled tabs.
        if (damaged) Recover(restored);
        // Our own session straight away, so the restored text belongs to this copy from now on; only then the old lists go.
        if (Windows.Count == 0 || SaveSession(now: true)) foreach (var f in used) try { File.Delete(f); } catch (IOException) { }
        if (!_othersRunning) CleanBuffers(restored);
    }

    static void Recover(HashSet<string> restored)
    {
        try
        {
            foreach (var f in Directory.GetFiles(NotesStore.BuffersDir, "*.txt"))
            {
                var id = Path.GetFileNameWithoutExtension(f); if (new FileInfo(f).Length == 0 || !restored.Add(id)) continue;
                var w = Windows.FirstOrDefault() ?? Add(new NotesWindow(), fresh: false); var t = new NotesTab(File.ReadAllText(f)) { Id = id, UntitledName = "Recovered text" }; t.Document.UndoStack.ClearAll(); t.Buffered = t.Document.Version; w.AddTab(t);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn("Notes recovery: " + ex.Message); }
    }

    static NotesTab? RestoreTab(SessionTab st)
    {
        try
        {
            if (st.Buffered && !string.IsNullOrEmpty(st.Id) && st.Id.All(char.IsAsciiLetterOrDigit) && File.Exists(BufferPath(st.Id)))
            {
                var tab = new NotesTab(File.ReadAllText(BufferPath(st.Id))) { Id = st.Id, EncodingName = st.Encoding, Eol = st.Eol, Mixed = st.Mixed, CaretOffset = st.Caret, ScrollY = st.Scroll, Stamp = new(st.Stamp, st.Size), UntitledName = st.Title };
                tab.Document.UndoStack.ClearAll();
                if (st.Path is not null) tab.SetPath(st.Path);
                tab.Language = NotesSyntax.Get(st.Language ?? tab.Language.Name);
                if (st.Path is not null) { if (st.Dirty) tab.MarkDirty(); else tab.MarkClean(); }
                tab.Buffered = tab.Document.Version;
                return tab;
            }
            // Files are read when their tab is looked at (macOS may ask first for some folders).
            if (st.Path is not null) return NotesTab.ForFile(st.Path, st);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn("Notes restore tab: " + ex.Message); }
        return null;
    }

    /// <summary>Deletes leftover buffers nobody needs any more; those of the last month stay, just in case.</summary>
    static void CleanBuffers(HashSet<string> keep)
    {
        try { foreach (var f in Directory.GetFiles(NotesStore.BuffersDir)) if (!keep.Contains(Path.GetFileNameWithoutExtension(f)) && DateTime.UtcNow - File.GetLastWriteTimeUtc(f) > TimeSpan.FromDays(30)) File.Delete(f); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn("Notes buffers: " + ex.Message); }
    }

    /// <summary>For the checks: as if the app had just been started (after a clean end, or after a crash).</summary>
    internal static void Forget(bool crash = false) { if (crash) Windows.Clear(); _lock?.Dispose(); _lock = null; _started = false; Quitting = false; NoteLibrary.Forget(); Hidden = null; _settings = null; LastActive = null; _othersRunning = false; SessionId = Guid.NewGuid().ToString("N")[..12]; }
}
