using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Notes;

/// <summary>
/// Arctolite Notes: a Sublime Text-like editor that also works as a simple notes app. Opens with a file or folder
/// argument. Unsaved and untitled text is kept across restarts (hot exit): each running copy of Notes keeps its own
/// session file in the data folder, and the next copy to start picks up any session whose owner has gone.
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
        if (s.Migrate()) AppHost.Save(Info, s);
        return s;
    }

    /// <summary>Open Notes windows in this process.</summary>
    internal static readonly List<NotesWindow> Windows = new();
    internal static NotesWindow? LastActive;
    static bool _restored;

    /// <summary>
    /// Opens Notes: the first time in this process the last session comes back; a file opens in a tab (in the most
    /// recent window), a folder becomes the side bar's folder, and with nothing a new window opens.
    /// </summary>
    public static void Open(string? arg)
    {
        if (!_restored)
        {
            _restored = true;
            ClaimLock();
            Restore();
            HookExit();
            if (Windows.Count > 0)
            {
                var w = LastActive ?? Windows[^1];
                if (arg is not null) w.OpenPath(arg);
                w.Activate();
                return;
            }
        }
        if (arg is not null && (LastActive ?? Windows.LastOrDefault()) is { } win)
        {
            win.OpenPath(arg);
            if (win.WindowState == WindowState.Minimized) win.WindowState = WindowState.Normal;
            win.Activate();
            return;
        }
        var nw = NewWindow(empty: arg is not null);
        if (arg is not null) nw.OpenPath(arg);
    }

    /// <summary>A new window with an empty untitled tab.</summary>
    internal static NotesWindow NewWindow(bool empty)
    {
        var w = new NotesWindow();
        Windows.Add(w);
        LastActive = w;
        if (Windows.Count > 1)
        {
            w.Left += 30 * ((Windows.Count - 1) % 8);
            w.Top += 30 * ((Windows.Count - 1) % 8);
        }
        w.NewTab();
        w.Show();
        w.Activate();
        return w;
    }

    // ───────── hot exit ─────────

    static readonly string SessionId = Guid.NewGuid().ToString("N")[..12];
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
        catch (Exception ex) { Log.Warn("Notes session lock: " + ex.Message); }
    }

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>Saves every window's tabs (and the text of unsaved ones) so they come back next time.</summary>
    internal static void SaveSession()
    {
        try
        {
            var session = new NotesSession();
            foreach (var w in Windows) session.Windows.Add(w.ToSession());
            var path = SessionFile(SessionId);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(session, Json));
            File.Move(tmp, path, true);
        }
        catch (Exception ex) { Log.Warn("Notes session: " + ex.Message); }
    }

    internal static void WriteBuffer(NotesTab t)
    {
        try
        {
            var path = BufferPath(t.Id);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, t.Document.Text, new UTF8Encoding(false));
            File.Move(tmp, path, true);
        }
        catch (Exception ex) { Log.Warn("Notes buffer: " + ex.Message); }
    }

    internal static void DeleteBuffer(NotesTab t)
    {
        try { var p = BufferPath(t.Id); if (File.Exists(p)) File.Delete(p); } catch { }
    }

    /// <summary>Saves the session when the app shuts down (Arctolite Launch exiting, Windows signing out).</summary>
    static void HookExit()
    {
        var app = Application.Current;
        if (app is null) return;
        // Notes save themselves first (autosave), then the session keeps whatever's left (hot exit).
        app.Exit += (_, _) => { if (Windows.Count == 0) return; foreach (var w in Windows.ToList()) w.SaveForExit(); SaveSession(); };
        app.SessionEnding += (_, _) => { if (Windows.Count == 0) return; foreach (var w in Windows.ToList()) w.SaveForExit(); SaveSession(); };
    }

    /// <summary>Reopens the windows and tabs of every session whose Notes has closed (including this copy's last run).</summary>
    static void Restore()
    {
        var sessions = new List<NotesSession>();
        try
        {
            foreach (var file in Directory.GetFiles(Dir, "session-*.json"))
            {
                var id = Path.GetFileNameWithoutExtension(file)["session-".Length..];
                if (id == SessionId) continue;
                FileStream probe;
                try { probe = new FileStream(LockFile(id), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
                catch (IOException) { _othersRunning = true; continue; } // another copy of Notes is still using it
                try
                {
                    var s = JsonSerializer.Deserialize<NotesSession>(File.ReadAllText(file), Json);
                    if (s is not null) sessions.Add(s);
                    File.Delete(file);
                }
                catch (Exception ex) { Log.Warn("Notes session read: " + ex.Message); }
                finally { probe.Dispose(); try { File.Delete(LockFile(id)); } catch { } }
            }
        }
        catch (Exception ex) { Log.Warn("Notes sessions: " + ex.Message); }

        var restoredIds = new HashSet<string>();
        foreach (var sw in sessions.SelectMany(s => s.Windows))
        {
            var tabs = new List<NotesTab>();
            foreach (var st in sw.Tabs)
            {
                var tab = RestoreTab(st);
                if (tab is not null && restoredIds.Add(tab.Id)) tabs.Add(tab);
            }
            if (tabs.Count == 0 && sw.Folder is null) continue;
            var w = new NotesWindow();
            Windows.Add(w);
            LastActive = w;
            if (sw.Width > 300 && sw.Height > 200
                && sw.Left > SystemParameters.VirtualScreenLeft - sw.Width + 80 && sw.Left < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 80
                && sw.Top > SystemParameters.VirtualScreenTop - 20 && sw.Top < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 80)
            {
                w.Left = sw.Left; w.Top = sw.Top; w.Width = sw.Width; w.Height = sw.Height;
            }
            foreach (var t in tabs) { w.AddTab(t, activate: false); if (t.IsDirty || t.Path is null) w.MarkBuffered(t); }
            if (tabs.Count == 0) w.NewTab();
            else w.Activate(tabs[Math.Clamp(sw.Active, 0, tabs.Count - 1)]);
            if (sw.Folder is not null && Directory.Exists(sw.Folder)) w.SetFolder(sw.Folder);
            w.Show();
        }
        if (!_othersRunning) CleanBuffers(restoredIds);
        // Write our own session straight away, so the restored text belongs to this copy from now on.
        if (Windows.Count > 0) SaveSession();
    }

    static NotesTab? RestoreTab(SessionTab st)
    {
        try
        {
            if (st.Buffered && !string.IsNullOrEmpty(st.Id) && File.Exists(BufferPath(st.Id)))
            {
                var text = File.ReadAllText(BufferPath(st.Id));
                var tab = new NotesTab(text) { Id = st.Id, EncodingName = st.Encoding, Eol = st.Eol, CaretOffset = st.Caret, ScrollY = st.Scroll, Stamp = st.Stamp, UntitledName = st.Title };
                tab.Document.UndoStack.ClearAll();
                if (st.Path is not null) tab.SetPath(st.Path);
                tab.Language = NotesSyntax.Get(st.Language ?? tab.Language.Name);
                if (st.Path is not null) { if (st.Dirty) tab.MarkDirty(); else tab.MarkClean(); }
                return tab;
            }
            if (st.Path is not null && File.Exists(st.Path))
            {
                var tab = NotesTab.Load(st.Path, out _);
                if (tab is null) return null;
                tab.CaretOffset = st.Caret;
                tab.ScrollY = st.Scroll;
                if (st.Language is not null) tab.Language = NotesSyntax.Get(st.Language);
                return tab;
            }
        }
        catch (Exception ex) { Log.Warn("Notes restore tab: " + ex.Message); }
        return null;
    }

    /// <summary>Deletes leftover buffers nobody needs any more (only when no other copy of Notes is running).</summary>
    static void CleanBuffers(HashSet<string> keep)
    {
        try
        {
            foreach (var f in Directory.GetFiles(NotesStore.BuffersDir, "*.txt"))
                if (!keep.Contains(Path.GetFileNameWithoutExtension(f))) File.Delete(f);
        }
        catch { }
    }
}
