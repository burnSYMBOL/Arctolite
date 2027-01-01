using Arctolite.Core.Apps.Notes;
using Arctolite.Services;
using AvaloniaEdit.Document;

namespace Arctolite.UI.Apps.Notes;

/// <summary>Arctolite Notes' settings (settings.json in its data folder).</summary>
public sealed class NotesSettings : IAppLookSettings
{
    public AppLook Look { get; set; } = AppLook.Auto;
    public string FontFamily { get; set; } = "SF Mono, Menlo, Monaco";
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
    /// <summary>Words of the file are offered while code is typed.</summary>
    public bool Complete { get; set; } = true;
    /// <summary>
    /// Autosave (on by default since 3.13): saves a moment after you stop typing, on switching tabs, when the window
    /// loses focus, on closing and on logging out; untitled notes get a file in the Notes folder named after their
    /// first line. Closing never asks "Save changes?" while it's on.
    /// </summary>
    public bool AutoSave { get; set; } = true;
    /// <summary>Red squiggly underlines under misspelt words (macOS' own spell checker, in the languages it recognises). On by default.</summary>
    public bool SpellCheck { get; set; } = true;
    /// <summary>Folding arrows beside the line numbers.</summary>
    public bool Folding { get; set; } = true;
    /// <summary>The Markdown preview beside the text.</summary>
    public bool Preview { get; set; }
    public double PreviewWidth { get; set; } = 420;
    public bool SideBar { get; set; } = true;
    public double SideBarWidth { get; set; } = 250;
    public List<string> Recent { get; set; } = new();
    /// <summary>Long lines wrap in notes and Markdown, whatever <see cref="WordWrap"/> says about code.</summary>
    public bool WrapNotes { get; set; } = true;
    /// <summary>The letters of notes: "" as macOS', "serif", or "mono" as in the editor.</summary>
    public string NoteFont { get; set; } = "";
    /// <summary>Headings, check boxes and pictures show as what they are while writing.</summary>
    public bool NoteLook { get; set; } = true;
    /// <summary>Line numbers, minimap and folding arrows beside notes too, not only beside code.</summary>
    public bool NoteTools { get; set; }
    /// <summary>The row of buttons for bold, lists and so on, above notes.</summary>
    public bool FormatBar { get; set; } = true;
    /// <summary>Another folder for the notes (in iCloud Drive, say). Null: the usual one in Notes' own data.</summary>
    public string? NotesFolder { get; set; }
    /// <summary>"edited", "created" or "title".</summary>
    public string NoteOrder { get; set; } = "edited";
    /// <summary>Notes that stay at the top, as paths below the Notes folder.</summary>
    public List<string> Pinned { get; set; } = new();
    /// <summary>Folders shown open in the list.</summary>
    public List<string> OpenFolders { get; set; } = new();
    /// <summary>A shortcut that brings a new note from any app (off until switched on), and Notes' place in the menu bar.</summary>
    public bool QuickNote { get; set; }
    public int QuickKey { get; set; } = 0x2D;
    public int QuickMods { get; set; } = 0x1000 | 0x200;
    public string QuickKeyName { get; set; } = "N";
    public bool StayInMenuBar { get; set; }

    public void AddRecent(string path)
    {
        Recent.RemoveAll(p => p == path);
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
    /// <summary>The tab shown beside the active one (its place in the list).</summary>
    public int? Beside { get; set; }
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
    public LineEnding Eol { get; set; } = LineEnding.Lf;
    /// <summary>The file has more than one kind of line ending, kept as they are.</summary>
    public bool Mixed { get; set; }
    public string? Language { get; set; }
    public int Caret { get; set; }
    public double Scroll { get; set; }
    /// <summary>The file's last-write time when the tab last loaded or saved it (to notice changes made elsewhere).</summary>
    public long Stamp { get; set; }
    public long Size { get; set; }
}

/// <summary>One open buffer: its text (an AvaloniaEdit document with its own undo history), file and format.</summary>
public sealed class NotesTab
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public TextDocument Document { get; private set; }
    public string? Path { get; private set; }
    /// <summary>A name for an untitled tab ("untitled 2").</summary>
    public string? UntitledName { get; set; }
    public string EncodingName { get; set; } = "UTF-8";
    public LineEnding Eol { get; set; } = LineEnding.Lf;
    /// <summary>More than one kind of line ending: kept as they are until one is chosen.</summary>
    public bool Mixed { get; set; }
    public NotesLanguage Language { get; set; } = NotesSyntax.Languages[0];
    public int CaretOffset { get; set; }
    public double ScrollY { get; set; }
    /// <summary>The file as this tab last read or wrote it.</summary>
    public FileStamp Stamp { get; set; }
    /// <summary>The file changed elsewhere while this tab had unsaved text: autosave leaves it alone until you save
    /// or reload (so it never overwrites the other change). Cleared by <see cref="MarkClean"/>.</summary>
    public bool ChangedOnDisk { get; set; }
    /// <summary>The file was moved, deleted or its disk is gone: autosave doesn't bring it back, saving does.</summary>
    public bool Missing { get; set; }
    public bool ReadOnly { get; set; }
    /// <summary>A locked note (encrypted on disk; never in the hot-exit buffers, the history or search).</summary>
    public bool IsLocked { get; set; }
    /// <summary>Still being read (or, after a restart, not looked at yet): what the session knew about it.</summary>
    internal SessionTab? Waiting { get; set; }
    internal Task? Reading { get; set; }
    /// <summary>A save is on its way; the next one waits for it.</summary>
    internal readonly Lock Gate = new();
    internal int SavesRunning;
    /// <summary>The text as the hot-exit buffer has it (null: not there).</summary>
    internal ITextSourceVersion? Buffered { get; set; }
    /// <summary>Counts changes to the format (encoding, line endings), which the text's own version doesn't show.</summary>
    internal int Format { get; private set; }
    bool _forcedDirty;

    public event Action? DirtyChanged;
    /// <summary>The text arrived (or was read again): there's a new <see cref="Document"/>.</summary>
    internal event Action<NotesTab>? Replaced;

    /// <summary>Text above this many characters is handled as big: found and folded in the background, coloured only around what's on screen.</summary>
    public const int Big = 1_000_000;
    public bool IsBig => Document.TextLength > Big;

    public NotesTab(string text = "") => Document = Watch(new TextDocument(text));
    NotesTab(TextDocument ready) => Document = Watch(ready);

    TextDocument Watch(TextDocument d) { d.UndoStack.PropertyChanged += OnUndo; return d; }
    void OnUndo(object? s, System.ComponentModel.PropertyChangedEventArgs e) { if (e.PropertyName == nameof(UndoStack.IsOriginalFile)) DirtyChanged?.Invoke(); }

    /// <summary>A tab for a file that isn't read yet.</summary>
    internal static NotesTab ForFile(string path, SessionTab? known = null)
    {
        var t = new NotesTab { Waiting = known ?? new SessionTab { Path = path } }; t.Path = path; t.Language = known?.Language is { } l ? NotesSyntax.Get(l) : NotesSyntax.Detect(path);
        if (known is not null) { t.CaretOffset = known.Caret; t.ScrollY = known.Scroll; } return t;
    }

    /// <summary>A document made away from the window's thread (a big one takes a while), free to be picked up by it.</summary>
    internal static TextDocument Make(string text) { var d = new TextDocument(text); d.UndoStack.ClearAll(); d.SetOwnerThread(null); return d; }

    /// <summary>Puts what was read into the tab.</summary>
    internal void Fill(TextDocument d, NoteFiles.Loaded f)
    {
        d.SetOwnerThread(Thread.CurrentThread); Document.UndoStack.PropertyChanged -= OnUndo; Document = Watch(d); EncodingName = f.Encoding; Eol = f.Eol; Mixed = f.Mixed; Stamp = f.Stamp; ReadOnly = f.ReadOnly; Missing = false;
        var known = Waiting; Waiting = null; Reading = null; if (known?.Language is null) Language = NotesSyntax.Detect(Path, FirstLine()); MarkClean(); Replaced?.Invoke(this);
    }

    /// <summary>True for a note in the Notes folder (always saved automatically).</summary>
    public bool IsQuickNote => Path is not null && NotesStore.IsQuickNote(Path);

    /// <summary>Unsaved changes (untitled tabs count as dirty once they have text).</summary>
    public bool IsDirty => Waiting is null && (_forcedDirty || (Path is null ? Document.TextLength > 0 : !Document.UndoStack.IsOriginalFile));

    string FirstLine() { var l = Document.GetLineByNumber(1); return Document.GetText(l.Offset, Math.Min(l.Length, 400)); }

    public string Title
    {
        get
        {
            if (IsLocked) return "Locked note";
            if (IsQuickNote) return Waiting is null ? NotesStore.NoteTitle(Document) : NotesStore.NoteTitle(Path!);
            if (Path is not null) return System.IO.Path.GetFileName(Path);
            if (Document.TextLength > 0)
            {
                // Like Sublime: an untitled tab is named after its first line.
                var first = FirstLine().Trim();
                if (first.Length > 0) return NotesStore.Cut(first, 32);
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
        _forcedDirty = true; Format++;
        DirtyChanged?.Invoke();
    }

    public void SetPath(string? path)
    {
        Path = path;
        if (path is not null) Language = NotesSyntax.Detect(path, FirstLine());
    }

    // ───────── saving ─────────

    /// <summary>What a save needs, taken on the window's thread; <see cref="Write"/> then works on any.</summary>
    internal sealed record Shot(NotesTab Tab, string Path, ITextSource Text, ITextSourceVersion Version, int Format, string Encoding, LineEnding Eol, bool Mixed, FileStamp? Expected, bool Force, bool Create)
    {
        /// <summary>The encoding it was really written in ("Western" can't hold everything).</summary>
        public string Used { get; private set; } = Encoding; public string? Written { get; private set; }
        /// <summary>Writes it (whole, or not at all).</summary>
        public SaveResult Write(Action<string>? before = null)
        {
            lock (Tab.Gate)
            {
                try
                {
                    // A save that ran meanwhile changed the file's stamp: that was us.
                    var expected = Expected is null ? (FileStamp?)null : Tab.Path == Path ? Tab.LastWritten ?? Expected : Expected;
                    var text = Text.Text; before?.Invoke(Path); if (!Tab.IsLocked && !NoteFiles.Fits(text, Encoding)) Used = "UTF-8";
                    // A locked note is written encrypted, or not at all.
                    var bytes = Tab.IsLocked ? NotesLock.Seal(text) : NoteFiles.Encode(text, Used, Eol, Mixed);
                    var r = NoteFiles.Write(Path, bytes, expected, Force, Create); if (r.End == SaveEnd.Ok) { Written = text; Tab.LastWritten = r.Stamp; } return r;
                }
                catch (Exception e) when (e is InvalidOperationException or OutOfMemoryException) { return new(SaveEnd.Failed, Why: e.Message); }
            }
        }
    }
    FileStamp? LastWritten { get; set; }
    /// <param name="ask">The user said "overwrite": whatever is there now goes.</param>
    internal Shot Take(string path, bool ask = false, bool force = false, bool create = true)
    { if (SavesRunning == 0) LastWritten = null; return new(this, path, Document.CreateSnapshot(), Document.Version, Format, EncodingName, Eol, Mixed, ask || path != Path ? null : Stamp, force, create); }

    /// <summary>After a save that worked: remembers the file; clean only when nothing was typed meanwhile.</summary>
    internal void Saved(Shot s, FileStamp stamp)
    {
        if (Path != s.Path) SetPath(s.Path); Stamp = stamp; Missing = ReadOnly = false; ChangedOnDisk = false; if (EncodingName == s.Encoding) EncodingName = s.Used;
        if (Same(s.Version) && Format == s.Format) MarkClean(); else DirtyChanged?.Invoke();
    }
    internal bool Same(ITextSourceVersion? v) => v is not null && Document.Version.BelongsToSameDocumentAs(v) && Document.Version.CompareAge(v) == 0;

    internal SessionTab ToSession()
    {
        if (Waiting is { } w) return new() { Id = Id, Path = Path, Title = UntitledName, Encoding = w.Encoding, Eol = w.Eol, Language = Language.Name == NotesSyntax.PlainText ? w.Language : Language.Name, Caret = CaretOffset, Scroll = ScrollY };
        return new()
        {
            Id = Id, Path = Path, Title = UntitledName, Dirty = IsDirty, Buffered = Path is null || IsDirty, Encoding = EncodingName, Eol = Eol, Mixed = Mixed,
            Language = Language.Name, Caret = CaretOffset, Scroll = ScrollY, Stamp = Stamp.Ticks, Size = Stamp.Size,
        };
    }
}

/// <summary>Where Notes keeps its files: quick notes, hot-exit buffers and the session.</summary>
public static class NotesStore
{
    public static string Dir => AppHost.DataDir(NotesApp.Info);
    /// <summary>Quick notes ("New note"): plain Markdown files, saved automatically.</summary>
    public static string NotesDir { get { var d = System.IO.Path.Combine(Dir, "Notes"); try { Directory.CreateDirectory(d); } catch { } return d; } }
    public static string BuffersDir { get { var d = System.IO.Path.Combine(Dir, "Buffers"); try { Directory.CreateDirectory(d); } catch { } return d; } }

    /// <summary>A note: in the Notes folder or a folder inside it (not among its attachments). In a folder of the user's own only text files count.</summary>
    public static bool IsQuickNote(string path)
    {
        if (System.IO.Path.GetDirectoryName(path) is not { } d) return false; bool own = _chosen is null; if (own && (d == NotesPath || d == Here)) return true; return (d == Here || d.StartsWith(Here + "/", StringComparison.Ordinal)) && NoteLibrary.IsNote(path) && !path.AsSpan(Here.Length).Contains("/" + NoteLibrary.Attachments + "/", StringComparison.Ordinal);
    }
    static string NotesPath => System.IO.Path.Combine(Storage.AppsRoot, NotesApp.Info.Pascal, "Notes");
    static string? _real, _chosen; internal static string Folder => Here;
    static string Here => _chosen ?? _real ?? NotesDir;
    /// <summary>The user's own folder isn't there (a disk that isn't connected, iCloud Drive switched off): notes go to the usual one meanwhile.</summary>
    internal static string? Gone { get; private set; }
    internal static bool IsChosen => _chosen is not null;
    internal static void Settle()
    {
        _real = NoteFiles.Real(NotesDir); _chosen = Gone = null; if (NotesApp.Settings.NotesFolder is not { Length: > 0 } f) return; if (Directory.Exists(f)) _chosen = NoteFiles.Real(f).TrimEnd('/'); else Gone = f;
    }
    /// <summary>A note's path below the Notes folder.</summary>
    internal static string Rel(string path) => path.StartsWith(Here + "/", StringComparison.Ordinal) ? path[(Here.Length + 1)..] : path;

    /// <summary>At most so many characters, never half an emoji.</summary>
    internal static string Cut(string t, int most) => t.Length <= most ? t : t[..(char.IsHighSurrogate(t[most - 1]) ? most - 1 : most)] + "…";

    /// <summary>A line without its Markdown marks, for titles and lists. A line that is only a picture is nothing.</summary>
    internal static string Plain(string line)
    {
        var t = line.Trim().TrimStart('#', ' ', '-', '*', '>').Trim(); if (t.Length > 3 && t[0] == '[' && t[2] == ']' && t[1] is ' ' or 'x' or 'X') t = t[3..].Trim(); if (t.IndexOfAny(['*', '`', '[', '~']) < 0) return t;
        t = System.Text.RegularExpressions.Regex.Replace(t, @"!\[[^\]]*\]\([^)]*\)", ""); t = System.Text.RegularExpressions.Regex.Replace(t, @"\[([^\]]+)\]\([^)]*\)", "$1"); return t.Replace("**", "").Replace("~~", "").Replace("`", "").TrimEnd('*', ' ').Trim();
    }

    /// <summary>A quick note's title: its first non-empty line without Markdown heading marks.</summary>
    public static string NoteTitle(TextDocument doc)
    {
        foreach (var line in doc.Lines)
        {
            var t = Plain(doc.GetText(line.Offset, Math.Min(line.Length, 400)));
            if (t.Length > 0) return Cut(t, 40);
            if (line.LineNumber > 20) break;
        }
        return "New note";
    }

    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (long stamp, string title)> Titles = new();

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
            using var r = new StreamReader(path); var start = new char[8000]; int got = r.ReadBlock(start);
            foreach (var l in new string(start, 0, got).Split('\n').Take(20))
            {
                var t = Plain(l);
                if (t.Length > 0) return Cut(t, 40);
            }
        }
        catch { }
        return "New note";
    }

    /// <summary>A new, empty quick-note file name ("Note 2026-12-04 15.30.12.md").</summary>
    public static string NewNotePath(string? folder = null)
    {
        folder ??= Here;
        var baseName = "Note " + DateTime.Now.ToString("yyyy-MM-dd HH.mm.ss");
        var path = System.IO.Path.Combine(folder, baseName + ".md");
        for (int i = 2; File.Exists(path); i++) path = System.IO.Path.Combine(folder, $"{baseName} ({i}).md");
        return path;
    }
}
