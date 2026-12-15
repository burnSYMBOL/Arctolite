using System.IO;
using Arctolite.Core.Apps.Notes;
using Arctolite.Services;
using ICSharpCode.AvalonEdit.Document;

namespace Arctolite.UI.Apps.Notes;

/// <summary>Arctolite Notes' settings (settings.json in its data folder).</summary>
public sealed class NotesSettings : IAppLookSettings
{
    public AppLook Look { get; set; } = AppLook.Auto;
    public string FontFamily { get; set; } = "Cascadia Code, Cascadia Mono, Consolas, Courier New";
    public double FontSize { get; set; } = 15;
    public bool WordWrap { get; set; }
    public bool Minimap { get; set; } = true;
    public bool LineNumbers { get; set; } = true;
    public bool IndentGuides { get; set; } = true;
    public bool ShowWhitespace { get; set; }
    public bool HighlightLine { get; set; } = true;
    public int TabSize { get; set; } = 4;
    public bool UseSpaces { get; set; } = true;
    public bool AutoClose { get; set; } = true;
    /// <summary>
    /// Autosave (on by default since 3.13): saves a moment after you stop typing, on switching tabs, when the window
    /// loses focus, on closing and on signing out; untitled notes get a file in the Notes folder named after their
    /// first line. Closing never asks "Save changes?" while it's on.
    /// </summary>
    public bool AutoSave { get; set; } = true;
    /// <summary>Red squiggly underlines under misspelt words (Windows' spell checker, the keyboard's language). On by default.</summary>
    public bool SpellCheck { get; set; } = true;
    /// <summary>
    /// Settings-file version (0: before 3.1). Stays 0 in a file that doesn't have it, so <see cref="Migrate"/> can tell
    /// an old file from a new one.
    /// </summary>
    public int Version { get; set; }
    public const int CurrentVersion = 2;

    /// <summary>
    /// One-time moves for files saved by older versions. 3.1: spell check is on by default — before, it was off and
    /// files always saved it, so an old "off" is the old default and turns on (once; turning it off again sticks).
    /// 3.13: autosave likewise.
    /// Returns true when something changed (save the file).
    /// </summary>
    public bool Migrate()
    {
        if (Version >= CurrentVersion) return false;
        if (Version < 1) SpellCheck = true;
        if (Version < 2) AutoSave = true; // 3.13: notes save themselves (before, off was the default and always saved)
        Version = CurrentVersion;
        return true;
    }
    public bool SideBar { get; set; } = true;
    public double SideBarWidth { get; set; } = 250;
    public List<string> Recent { get; set; } = new();

    public void AddRecent(string path)
    {
        Recent.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
        Recent.Insert(0, path);
        if (Recent.Count > 40) Recent.RemoveRange(40, Recent.Count - 40);
    }
}

/// <summary>Hot exit: every open window's tabs, so unsaved and untitled text comes back after a restart.</summary>
public sealed class NotesSession
{
    public List<SessionWindow> Windows { get; set; } = new();
}

public sealed class SessionWindow
{
    public List<SessionTab> Tabs { get; set; } = new();
    public int Active { get; set; }
    public string? Folder { get; set; }
    public double Left { get; set; }
    public double Top { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
}

public sealed class SessionTab
{
    public string Id { get; set; } = "";
    public string? Path { get; set; }
    public string? Title { get; set; }
    /// <summary>True when the text is in buffers\&lt;Id&gt;.txt (unsaved changes or an untitled tab).</summary>
    public bool Buffered { get; set; }
    public bool Dirty { get; set; }
    public string Encoding { get; set; } = "UTF-8";
    public LineEnding Eol { get; set; } = LineEnding.CrLf;
    public string? Language { get; set; }
    public int Caret { get; set; }
    public double Scroll { get; set; }
    /// <summary>The file's last-write time when the tab last loaded or saved it (to notice changes made elsewhere).</summary>
    public long Stamp { get; set; }
}

/// <summary>One open buffer: its text (an AvalonEdit document with its own undo history), file and format.</summary>
public sealed class NotesTab
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public TextDocument Document { get; }
    public string? Path { get; private set; }
    /// <summary>A name for an untitled tab ("untitled 2").</summary>
    public string? UntitledName { get; set; }
    public string EncodingName { get; set; } = "UTF-8";
    public LineEnding Eol { get; set; } = LineEnding.CrLf;
    public NotesLanguage Language { get; set; } = NotesSyntax.Languages[0];
    public int CaretOffset { get; set; }
    public double ScrollY { get; set; }
    public long Stamp { get; set; }
    /// <summary>The file changed elsewhere while this tab had unsaved text: autosave leaves it alone until you save
    /// or reload (so it never overwrites the other change). Cleared by <see cref="MarkClean"/>.</summary>
    public bool ChangedOnDisk { get; set; }
    /// <summary>A locked note (encrypted on disk; never in the hot-exit buffers, the history or search).</summary>
    public bool IsLocked { get; set; }
    bool _forcedDirty;

    public event Action? DirtyChanged;

    public NotesTab(string text = "")
    {
        Document = new TextDocument(text);
        Document.UndoStack.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(UndoStack.IsOriginalFile)) DirtyChanged?.Invoke(); };
    }

    /// <summary>True for a note in the Notes folder (always saved automatically).</summary>
    public bool IsQuickNote => Path is not null && NotesStore.IsQuickNote(Path);

    /// <summary>Unsaved changes (untitled tabs count as dirty once they have text).</summary>
    public bool IsDirty => _forcedDirty || (Path is null ? Document.TextLength > 0 : !Document.UndoStack.IsOriginalFile);

    public string Title
    {
        get
        {
            if (IsQuickNote) return NotesStore.NoteTitle(Document);
            if (Path is not null) return System.IO.Path.GetFileName(Path);
            if (Document.TextLength > 0)
            {
                // Like Sublime: an untitled tab is named after its first line.
                var first = Document.GetText(Document.GetLineByNumber(1)).Trim();
                if (first.Length > 0) return first.Length > 32 ? first[..32] + "…" : first;
            }
            return UntitledName ?? "untitled";
        }
    }

    /// <summary>Marks the current text as matching the file on disk.</summary>
    public void MarkClean()
    {
        _forcedDirty = false;
        ChangedOnDisk = false;
        Document.UndoStack.MarkAsOriginalFile();
        DirtyChanged?.Invoke();
    }

    /// <summary>Marks the text as changed (restored unsaved text, or a format change like line endings).</summary>
    public void MarkDirty()
    {
        _forcedDirty = true;
        DirtyChanged?.Invoke();
    }

    public void SetPath(string? path)
    {
        Path = path;
        if (path is not null) Language = NotesSyntax.Detect(path, Document.LineCount > 0 ? Document.GetText(Document.GetLineByNumber(1)) : null);
    }

    /// <summary>Reads a file into a new tab (null with a reason when it can't be opened as text).</summary>
    public static NotesTab? Load(string path, out string? error)
    {
        error = null;
        try
        {
            var info = new FileInfo(path);
            if (info.Length > 64L * 1024 * 1024) { error = "It's too big to open (over 64 MB)."; return null; }
            var bytes = File.ReadAllBytes(path);
            if (TextCodec.LooksBinary(bytes)) { error = "It isn't a text file."; return null; }
            var d = TextCodec.Decode(bytes);
            var tab = new NotesTab(d.Text) { EncodingName = d.EncodingName, Eol = d.Eol, Stamp = info.LastWriteTimeUtc.Ticks };
            tab.Document.UndoStack.ClearAll();
            tab.SetPath(path);
            tab.MarkClean();
            return tab;
        }
        catch (Exception ex) { error = ex.Message; return null; }
    }

    /// <summary>Writes the text to <paramref name="path"/> (in the tab's encoding and line endings) and remembers the file.</summary>
    public bool Save(string path, out string? error)
    {
        error = null;
        try
        {
            var dir = System.IO.Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            // A locked note is written encrypted, or not at all.
            var bytes = IsLocked ? NotesLock.Seal(Document.Text) : TextCodec.Encode(Document.Text, EncodingName, Eol);
            // Write through a temporary file so a crash mid-save never leaves half a file.
            var tmp = path + ".arctolite-tmp";
            File.WriteAllBytes(tmp, bytes);
            if (File.Exists(path))
            {
                try { File.Replace(tmp, path, null, true); }
                catch { File.Copy(tmp, path, true); File.Delete(tmp); }
            }
            else File.Move(tmp, path);
            bool renamed = !string.Equals(Path, path, StringComparison.OrdinalIgnoreCase);
            if (renamed) SetPath(path);
            Stamp = File.GetLastWriteTimeUtc(path).Ticks;
            MarkClean();
            return true;
        }
        catch (Exception ex) { error = ex.Message; return false; }
    }

    public SessionTab ToSession() => new()
    {
        Id = Id, Path = Path, Title = UntitledName, Dirty = IsDirty, Buffered = Path is null || IsDirty, Encoding = EncodingName, Eol = Eol,
        Language = Language.Name, Caret = CaretOffset, Scroll = ScrollY, Stamp = Stamp,
    };
}

/// <summary>Where Notes keeps its files: quick notes, hot-exit buffers and the session.</summary>
public static class NotesStore
{
    public static string Dir => AppHost.DataDir(NotesApp.Info);
    /// <summary>Quick notes ("New note"): plain Markdown files, saved automatically.</summary>
    public static string NotesDir { get { var d = System.IO.Path.Combine(Dir, "Notes"); try { Directory.CreateDirectory(d); } catch { } return d; } }
    public static string BuffersDir { get { var d = System.IO.Path.Combine(Dir, "Buffers"); try { Directory.CreateDirectory(d); } catch { } return d; } }

    public static bool IsQuickNote(string path) =>
        string.Equals(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path))?.TrimEnd('\\', '/'), NotesDir.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

    /// <summary>A quick note's title: its first non-empty line without Markdown heading marks.</summary>
    public static string NoteTitle(TextDocument doc)
    {
        foreach (var line in doc.Lines)
        {
            var t = doc.GetText(line).Trim().TrimStart('#', ' ', '-', '*').Trim();
            if (t.Length > 0) return t.Length > 40 ? t[..40] + "…" : t;
            if (line.LineNumber > 20) break;
        }
        return "New note";
    }

    static readonly Dictionary<string, (long stamp, string title)> Titles = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The first non-empty line of a note file (for the side bar), remembered until the file changes.</summary>
    public static string NoteTitle(string path)
    {
        long stamp = 0;
        try { stamp = File.GetLastWriteTimeUtc(path).Ticks; } catch { }
        if (Titles.TryGetValue(path, out var c) && c.stamp == stamp) return c.title;
        var title = ReadTitle(path);
        Titles[path] = (stamp, title);
        return title;
    }

    static string ReadTitle(string path)
    {
        try
        {
            using var r = new StreamReader(path);
            for (int i = 0; i < 20; i++)
            {
                var l = r.ReadLine();
                if (l is null) break;
                var t = l.Trim().TrimStart('#', ' ', '-', '*').Trim();
                if (t.Length > 0) return t.Length > 40 ? t[..40] + "…" : t;
            }
        }
        catch { }
        return "New note";
    }

    /// <summary>A new, empty quick-note file name ("Note 2026-12-04 15.30.12.md").</summary>
    public static string NewNotePath()
    {
        var baseName = "Note " + DateTime.Now.ToString("yyyy-MM-dd HH.mm.ss");
        var path = System.IO.Path.Combine(NotesDir, baseName + ".md");
        for (int i = 2; File.Exists(path); i++) path = System.IO.Path.Combine(NotesDir, $"{baseName} ({i}).md");
        return path;
    }

    public static IReadOnlyList<string> AllNotes()
    {
        try { return Directory.GetFiles(NotesDir, "*.md").OrderByDescending(File.GetLastWriteTimeUtc).ToList(); }
        catch { return Array.Empty<string>(); }
    }

    /// <summary>Every note for the side bar: plain notes and locked ones (".mdlock"), newest first.</summary>
    public static IReadOnlyList<string> AllNotesAndLocked()
    {
        try
        {
            return Directory.GetFiles(NotesDir, "*.md").Concat(Directory.GetFiles(NotesDir, "*" + NotesLock.Extension))
                .OrderByDescending(File.GetLastWriteTimeUtc).ToList();
        }
        catch { return Array.Empty<string>(); }
    }
}
