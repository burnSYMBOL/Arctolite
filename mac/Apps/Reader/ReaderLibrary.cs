using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace Arctolite.UI.Apps.Reader;

/// <summary>What kind of book a file is. The numbers are saved in books.json, so new kinds go at the end.</summary>
public enum BookKind { Pdf = 0, Epub = 1, Text = 2, Markdown = 3, Comic = 4, Fb2 = 5, Mobi = 6 }

/// <summary>
/// Page colours while reading. <see cref="Auto"/> (the default since 3.1) follows the app's look — Light, Dark or OLED,
/// and through "Match this Mac" the Mac's own setting; the others are fixed. The numbers are saved, so they never change.
/// </summary>
public enum ReadTheme { Light = 0, Sepia = 1, Dark = 2, Oled = 3, Auto = 4 }

/// <summary>A saved place in a book: a chapter and how far through it (ePub, text), or a page (PDF).</summary>
public sealed class BookPlace
{
    public int Chapter { get; set; }
    public double Fraction { get; set; }
    public int Page { get; set; }
    /// <summary>PDFs in the scrolling column: how far down the page the top of the window is (in page heights; also below 0).</summary>
    public double Within { get; set; }
    /// <summary>Ebooks: the character of the chapter the page starts with, so the place is the same with any text size (-1: not known).</summary>
    public int Offset { get; set; } = -1;
    public string Label { get; set; } = "";
    public DateTime Created { get; set; } = DateTime.Now;
}

/// <summary>A book on the shelf (books.json): where it is, its cover, where you are and your bookmarks.</summary>
public sealed class BookEntry
{
    public string Id { get; set; } = "";
    public string Path { get; set; } = "";
    public string Title { get; set; } = "";
    public string Author { get; set; } = "";
    public BookKind Kind { get; set; }
    public string? Cover { get; set; }
    public DateTime Added { get; set; } = DateTime.Now;
    public DateTime LastOpened { get; set; }
    /// <summary>How much has been read (0 – 1), for the shelf.</summary>
    public double Progress { get; set; }
    public BookPlace Place { get; set; } = new();
    public List<BookPlace> Bookmarks { get; set; } = new();
    public int PageCount { get; set; }
    /// <summary>When it was read to the end, and how long it has been read (seconds).</summary>
    public DateTime? Finished { get; set; }
    public double Seconds { get; set; }
    /// <summary>Comics: read as one long strip (null: when its pictures are drawn that way).</summary>
    public bool? Strip { get; set; }
    /// <summary>Highlights and notes (deleted ones kept as tombstones for sync; see <see cref="BookAnnotation.Deleted"/>).</summary>
    public List<BookAnnotation> Annotations { get; set; } = new();
    /// <summary>PDF forms: what was filled in ("page:field"); the file itself stays as it is.</summary>
    public Dictionary<string, string> Fields { get; set; } = new();
    public bool FormTold { get; set; }
    /// <summary>PDF pages turned by hand: quarter turns to the right by page (-1: every page). The file stays as it is.</summary>
    public Dictionary<int, int> Turns { get; set; } = new();
    public int TurnOf(int page) => (Turns.GetValueOrDefault(-1) + Turns.GetValueOrDefault(page)) % 4;
    /// <summary>The same book on every device (content hash), for syncing; filled in the first time it's opened.</summary>
    public string? Fingerprint { get; set; }
    /// <summary>The collections this book is in (their names).</summary>
    public List<string> Collections { get; set; } = new();
    /// <summary>When <see cref="Place"/> last changed (UTC), so the newest place wins when syncing.</summary>
    public DateTime PlaceModified { get; set; }

    /// <summary>The highlights still there, in reading order.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IEnumerable<BookAnnotation> Highlights => AnnotationAnchor.InOrder(Annotations);
}

/// <summary>Arctolite Reader's settings (settings.json).</summary>
public sealed class ReaderSettings : IAppLookSettings
{
    public AppLook Look { get; set; } = AppLook.Auto;
    /// <summary>The reading theme as chosen (Auto: like the app). Use <see cref="PageTheme"/> for the colours.</summary>
    public ReadTheme Theme { get; set; } = ReadTheme.Auto;
    /// <summary>Settings-file version (0: before 3.1, when a file always held the old default Theme = Light).</summary>
    public int Version { get; set; }
    public const int CurrentVersion = 1;

    /// <summary>The page colours to use now: the chosen theme, or for Auto the app's look (following the Mac when that's "Match this Mac").</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public ReadTheme PageTheme => Theme switch
    {
        ReadTheme.Light or ReadTheme.Sepia or ReadTheme.Dark or ReadTheme.Oled => Theme,
        _ => FromLook(Looks.Resolve(Look)),
    };

    /// <summary>The reading theme that matches an app look.</summary>
    public static ReadTheme FromLook(AppLook look) => Looks.Normalize(look) switch
    {
        AppLook.Light => ReadTheme.Light,
        AppLook.Oled => ReadTheme.Oled,
        _ => ReadTheme.Dark,
    };

    /// <summary>
    /// One-time moves for older files. 3.1: the reading theme follows the app by default. Older files always saved
    /// Theme (Light unless changed), so an old Light — the old default — becomes Auto (it stays light while the app
    /// is light); Sepia, Dark and OLED were real choices and stay. Returns true when the file should be saved.
    /// </summary>
    public bool Migrate()
    {
        if (Version >= CurrentVersion) return false;
        if (Version < 1 && Theme == ReadTheme.Light) Theme = ReadTheme.Auto;
        if (!Enum.IsDefined(Theme)) Theme = ReadTheme.Auto;
        Version = CurrentVersion;
        return true;
    }
    public int FontSize { get; set; } = 20;
    public double LineSpacing { get; set; } = 1.55;
    /// <summary>0 narrow, 1 normal, 2 wide page margins.</summary>
    public int Margins { get; set; } = 1;
    /// <summary>"" keeps the book's own font.</summary>
    public string Font { get; set; } = "Georgia";
    public bool Justify { get; set; } = true;
    /// <summary>Space beside the text in points (0: what <see cref="Margins"/> says), between letters and between words (parts of the text size), and heavier letters.</summary>
    public int MarginWidth { get; set; }
    public double LetterSpace { get; set; }
    public double WordSpace { get; set; }
    public bool Bold { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public int Beside => MarginWidth > 0 ? Math.Clamp(MarginWidth, 12, 220) : Margins switch { 0 => 22, 2 => 96, _ => 52 };
    /// <summary>ePub and text: scroll down instead of turning pages.</summary>
    public bool Scroll { get; set; }
    /// <summary>ePub and text pages: 0 Auto (two columns when the window is landscape and wide), or 1, 2 or 3 columns.</summary>
    public int Columns { get; set; }
    /// <summary>PDF zoom in the scrolling column (1 fits the width), kept between books.</summary>
    public double PdfZoom { get; set; } = 1;
    /// <summary>PDF: one long scrolling column instead of a page at a time. On the Mac the usual way, as in Preview.</summary>
    public bool PdfScroll { get; set; } = true;
    /// <summary>PDF: two pages side by side (in the pages layout; the first page alone, as printed).</summary>
    public bool PdfTwo { get; set; }
    /// <summary>Reading aloud: the voice (its macOS identifier; "" picks one for the book's language) and how fast (0.5 – 2).</summary>
    public string Voice { get; set; } = "";
    public double VoiceRate { get; set; } = 1;
    /// <summary>PDF pages with light and dark swapped in the Dark and OLED themes.</summary>
    public bool PdfDark { get; set; }
    /// <summary>Shelf order: 0 recent, 1 title, 2 author, 3 newest on the shelf, 4 how far read.</summary>
    public int Sort { get; set; }
    public List<string> Folders { get; set; } = new();
    /// <summary>Page turns: 0 slide, 1 curl, 2 none (<see cref="Arctolite.Core.Apps.Reader.PageTurn"/>).</summary>
    public int PageTurn { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public PageTurn Turn => Enum.IsDefined((PageTurn)PageTurn) ? (PageTurn)PageTurn : Arctolite.Core.Apps.Reader.PageTurn.Slide;
    /// <summary>Comics: 0 fit the screen (the whole page), 1 fit the width, 2 fit the height, 3 actual size.</summary>
    public int ComicFit { get; set; }
    /// <summary>
    /// Comics: the guided view, panel by panel (the camera glides from one panel to the next). On by default since 3.8;
    /// saved under a new name so the old saved default ("off", which nobody chose) doesn't carry over.
    /// </summary>
    [System.Text.Json.Serialization.JsonPropertyName("ComicGuidedView")]
    public bool ComicGuided { get; set; } = true;
    /// <summary>Comics: the first-time "Guided view is on" hint has been shown.</summary>
    public bool ComicGuidedHintShown { get; set; }
    /// <summary>Comics, guided view: how long a camera move takes (600 – 900 ms; gentle, normal, quick).</summary>
    public double ComicCameraMs { get; set; } = Arctolite.Core.Apps.Reader.GuidedCamera.DefaultMoveMs;
    /// <summary>Comics, guided view: a slow "Ken Burns" drift while resting on a big panel.</summary>
    public bool ComicDrift { get; set; } = true;
    /// <summary>Comics: 0 two pages side by side when the window is landscape, 1 always one, 2 always two.</summary>
    public int ComicSpreads { get; set; }
    /// <summary>Comics read right to left (manga).</summary>
    public bool ComicRtl { get; set; }
    /// <summary>Comics: light, contrast, colours and sharpness of the pictures as they're shown (-1 to 1, 0 as drawn), and yellowed paper made white.</summary>
    public double ComicLight { get; set; }
    public double ComicContrast { get; set; }
    public double ComicColour { get; set; }
    public double ComicSharp { get; set; }
    public bool ComicPaper { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public ComicTone Tone => new(ComicLight, ComicContrast, ComicColour, ComicSharp, ComicPaper);
    /// <summary>Auto-scroll speed in pixels a second.</summary>
    public double AutoScrollSpeed { get; set; } = AutoScrollMath.Default;
    /// <summary>The reading screen's own brightness (0.2 – 1; 1 untouched), a dark layer over the page.</summary>
    public double Brightness { get; set; } = 1;
    /// <summary>Warmth (0 – 1), an amber layer over the page.</summary>
    public double Warmth { get; set; }
    /// <summary>Sync reading progress and highlights through <see cref="SyncFolder"/> (off until turned on).</summary>
    public bool SyncEnabled { get; set; }
    /// <summary>The sync folder (any folder a sync service keeps the same: iCloud Drive, Dropbox, OneDrive).</summary>
    public string? SyncFolder { get; set; }
    /// <summary>The colour the "Note" button highlights in (the last one picked).</summary>
    public string LastHighlightColor { get; set; } = HighlightColors.Default;
}

/// <summary>
/// The shelf: books you've opened or added, their covers, reading positions, highlights and collections. Everything is
/// in Reader's own folder; the books themselves are only ever read. One instance is shared by every window.
/// </summary>
public sealed class ReaderLibrary
{
    /// <summary>What the Open window shows.</summary>
    public static readonly string[] OpenTypes = { "pdf", "epub", "mobi", "azw3", "azw", "prc", "fb2", "fbz", "zip", "cbz", "cbr", "cb7", "cbt", "txt", "md", "markdown" };

    public sealed class Store { public List<BookEntry> Books { get; set; } = new(); public List<string> Collections { get; set; } = new(); }

    static ReaderLibrary? _shared;
    public static ReaderLibrary Shared => _shared ??= new ReaderLibrary(ReaderApp.Info);
    /// <summary>For the checks: read the file again, as a new start would.</summary>
    internal static void Forget() => _shared = null;

    readonly ArctoliteAppInfo _app; readonly Store _store;
    public List<BookEntry> Books => _store.Books;
    /// <summary>The collections' names, in the order they were made.</summary>
    public List<string> Collections => _store.Collections;
    public string CoverDir { get; }
    public string CacheDir { get; }
    public event Action? Changed;
    string At => Path.Combine(AppHost.DataDir(_app), "books.json"); string Backup => Path.Combine(AppHost.DataDir(_app), "books.backup.json");

    ReaderLibrary(ArctoliteAppInfo app)
    {
        _app = app; _store = Read(At) ?? new Store();
        foreach (var b in _store.Books) { b.Place ??= new(); b.Bookmarks ??= new(); b.Annotations ??= new(); b.Collections ??= new(); }
        _store.Books.RemoveAll(b => b.Path is not { Length: > 0 });
        // A shelf that was read well is kept beside it at each start, for the day the file is damaged.
        if (_whole) try { File.Copy(At, Backup, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("Reader shelf copy: " + e.GetType().Name); }
        CoverDir = Path.Combine(AppHost.DataDir(app), "Covers"); CacheDir = Path.Combine(AppHost.DataDir(app), "Books");
    }

    /// <summary>The shelf's file; when it's damaged it's kept beside it, and the copy from the last start is used.</summary>
    bool _whole; Store? Read(string path)
    {
        if (!File.Exists(path)) return path == At && File.Exists(Backup) ? Read(Backup) : null;
        try { var s = System.Text.Json.JsonSerializer.Deserialize<Store>(File.ReadAllBytes(path), AppHost.Json); _whole = s is not null && path == At; return s; }
        catch (Exception e) when (e is System.Text.Json.JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            Log.Warn("Reader shelf: " + e.GetType().Name); if (path != At) return null;
            try { File.Copy(path, path + ".broken", true); } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
            return Read(Backup);
        }
    }

    public void Save()
    {
        AppHost.Save(_app, _store, "books.json");
    }

    public void Notify() { Save(); Changed?.Invoke(); }

    public static BookKind? KindOf(string path)
    {
        if (path.EndsWith(".fb2.zip", StringComparison.OrdinalIgnoreCase)) return BookKind.Fb2;
        return Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".pdf" => BookKind.Pdf,
            ".epub" => BookKind.Epub,
            ".txt" => BookKind.Text,
            ".md" or ".markdown" => BookKind.Markdown,
            ".cbz" or ".cbr" or ".cb7" or ".cbt" => BookKind.Comic,
            ".fb2" or ".fbz" => BookKind.Fb2,
            ".mobi" or ".azw3" or ".azw" or ".prc" => BookKind.Mobi,
            _ => null,
        };
    }

    /// <summary>"PDF", "Comic"… for a made-up cover.</summary>
    public static string KindName(BookKind k) => k switch
    {
        BookKind.Pdf => "PDF", BookKind.Markdown => "Markdown", BookKind.Text => "Text", BookKind.Comic => "Comic",
        BookKind.Fb2 => "FictionBook", BookKind.Mobi => "Kindle book", _ => "Book",
    };

    public static string IdFor(string path) => Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(path).ToUpperInvariant())))[..16];

    public BookEntry? Find(string path) => Books.FirstOrDefault(b => string.Equals(b.Path, path, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Adds a book (or returns the one already there). Title, author and cover are read off the UI thread. A book that was
    /// moved or renamed is recognised by what's in it, and keeps its place, bookmarks and highlights.
    /// </summary>
    public async Task<BookEntry?> AddAsync(string path)
    {
        path = Path.GetFullPath(path);
        if (Find(path) is { } known) return known;
        if (KindOf(path) is not { } kind || !File.Exists(path)) return null;
        var lost = Books.Where(b => b.Kind == kind && b.Fingerprint is not null).Select(b => (b, b.Path)).ToList();
        var entry = new BookEntry { Id = IdFor(path), Path = path, Kind = kind, Title = Path.GetFileNameWithoutExtension(path) };
        if (Books.Any(b => b.Id == entry.Id)) entry.Id = Guid.NewGuid().ToString("N")[..16].ToUpperInvariant();
        string? print = null; BookEntry? moved = null;
        await Task.Run(() =>
        {
            var gone = lost.Where(l => !File.Exists(l.Path)).ToList();
            if (gone.Count > 0) try { print = ReaderSync.Fingerprint(path); moved = gone.FirstOrDefault(g => g.b.Fingerprint == print).b; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            if (moved is null) try { Describe(entry); } catch (Exception ex) { Log.Warn("Reader add (" + kind + "): " + ex.GetType().Name); }
        });
        if (Find(path) is { } raced) return raced;
        if (moved is not null && Books.Contains(moved) && !File.Exists(moved.Path)) { moved.Path = path; Notify(); return moved; }
        entry.Fingerprint = print; Books.Add(entry);
        Notify();
        return entry;
    }

    void Describe(BookEntry entry)
    {
        var path = entry.Path;
        void Named(string title, string author) { if (title.Length > 0 && title != "Untitled") entry.Title = title.Length > 300 ? title[..300] : title; entry.Author = author.Length > 300 ? author[..300] : author; }
        switch (entry.Kind)
        {
            case BookKind.Pdf:
                using (var pdf = Pdf.Open(path))
                    if (pdf is { Locked: false } && pdf.Count > 0)
                    {
                        entry.PageCount = pdf.Count; if (pdf.Title is { Length: > 3 } t) entry.Title = t; entry.Author = pdf.Author ?? "";
                        PdfCover(entry, pdf);
                    }
                break;
            case BookKind.Epub:
                using (var zip = ZipFile.OpenRead(path))
                {
                    SafeZip.Check(zip, new FileInfo(path).Length); var book = EpubBook.Read(zip); Named(book.Title, book.Author);
                    if (book.Cover is not null && EpubBook.Entry(zip, book.Cover) is { } ce) entry.Cover = SaveCover(entry.Id, SafeZip.Read(ce, 100 << 20));
                }
                break;
            case BookKind.Markdown:
                if (File.ReadLines(path).Take(200).FirstOrDefault(l => l.TrimStart().StartsWith("# ", StringComparison.Ordinal)) is { } first) Named(first.Trim().TrimStart('#').Trim(), "");
                break;
            case BookKind.Fb2:
                var fb = OpenFb2(path); Named(fb.Title, fb.Author);
                if (fb.CoverId is { } cid && fb.Images.TryGetValue(cid, out var img)) entry.Cover = SaveCover(entry.Id, img.Data);
                break;
            case BookKind.Mobi:
                var mobi = MobiBook.ReadInfo(File.ReadAllBytes(path)); Named(mobi.Title, mobi.Author);
                if (mobi.Cover is { } c && mobi.Files.TryGetValue(c, out var data)) entry.Cover = SaveCover(entry.Id, data);
                break;
            // The first page is the cover (a zip is read directly; other archives when the comic is opened).
            case BookKind.Comic when IsZip(path):
                using (var comic = ComicArchive.Open(path)) { if (comic.PageCount > 0) entry.Cover = SaveCover(entry.Id, comic.ReadPage(0, SafeZip.MaxFile / 4)); entry.PageCount = comic.PageCount; }
                break;
        }
    }

    internal static bool IsZip(string path) { try { using var f = File.OpenRead(path); return f.ReadByte() == 'P' && f.ReadByte() == 'K'; } catch (IOException) { return false; } }

    /// <summary>A FictionBook, zipped or not, with the zip counted while it's unpacked.</summary>
    internal static Fb2Book OpenFb2(string path)
    {
        if (!IsZip(path)) return Fb2Book.Open(path);
        using var zip = ZipFile.OpenRead(path); SafeZip.Check(zip, new FileInfo(path).Length);
        var e = zip.Entries.FirstOrDefault(x => x.FullName.EndsWith(".fb2", StringComparison.OrdinalIgnoreCase)) ?? throw new InvalidDataException("There's no .fb2 book in this zip.");
        return Fb2Book.Read(SafeZip.Read(e, 300 << 20));
    }

    /// <summary>The PDF's first page as its cover (also after a password was given: then no picture of it is kept).</summary>
    internal void PdfCover(BookEntry b, Pdf pdf)
    {
        var (w, h) = pdf.SizeOf(0); if (w < 1 || h < 1) return;
        using var pic = pdf.Render(0, Math.Min(480 / w, 720 / h)); if (pic is null) return;
        Directory.CreateDirectory(CoverDir); var file = Path.Combine(CoverDir, b.Id + ".png"); using (var f = File.Create(file)) pic.Save(f); b.Cover = file;
    }

    /// <summary>Keeps a cover, no bigger than the shelf needs it.</summary>
    internal string? SaveCover(string id, byte[] data)
    {
        if (data.Length == 0) return null;
        Directory.CreateDirectory(CoverDir); var file = Path.Combine(CoverDir, id + ".img"); File.WriteAllBytes(file, data);
        if (Mac.Thumbnail(file, 640, true) is { Length: > 0 } small) File.WriteAllBytes(file, small); else { File.Delete(file); return null; }
        return file;
    }

    /// <summary>Adds every book in a folder (and its subfolders); text files aren't, they're seldom books.</summary>
    public async Task<int> AddFolderAsync(string folder)
    {
        var files = await Task.Run(() =>
        {
            try
            {
                return Directory.EnumerateFiles(folder, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint })
                    .Where(f => KindOf(f) is BookKind.Pdf or BookKind.Epub or BookKind.Comic or BookKind.Fb2 or BookKind.Mobi).Take(2000).ToList();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return new List<string>(); }
        });
        int n = 0;
        foreach (var f in files) if (Find(f) is null && await AddAsync(f) is not null) n++;
        return n;
    }

    /// <summary>Takes a book off the shelf (its place, bookmarks and highlights with it). The file isn't touched.</summary>
    public void Remove(BookEntry b)
    {
        Books.Remove(b);
        Quietly(() => { if (b.Cover is not null && b.Cover.StartsWith(CoverDir + "/", StringComparison.Ordinal)) File.Delete(b.Cover); });
        Quietly(() => ScanText.Forget(b.Id)); Quietly(() => { var dir = Path.Combine(CacheDir, b.Id); if (Directory.Exists(dir)) Directory.Delete(dir, true); });
        Notify();
    }
    static void Quietly(Action a) { try { a(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }

    // ───────── collections ─────────

    public void AddCollection(string name) { if (name.Length > 0 && !Collections.Contains(name)) { Collections.Add(name); Notify(); } }
    public void RenameCollection(string from, string to)
    {
        if (to.Length == 0 || from == to) return; int i = Collections.IndexOf(from); if (i < 0) return;
        if (Collections.Contains(to)) Collections.RemoveAt(i); else Collections[i] = to;
        foreach (var b in Books) if (b.Collections.Remove(from) && !b.Collections.Contains(to)) b.Collections.Add(to);
        Notify();
    }
    /// <summary>The collection goes; its books stay on the shelf.</summary>
    public void DeleteCollection(string name) { Collections.Remove(name); foreach (var b in Books) b.Collections.Remove(name); Notify(); }
    public void SetIn(BookEntry b, string collection, bool on) { if (on) { if (!b.Collections.Contains(collection)) b.Collections.Add(collection); } else b.Collections.Remove(collection); Notify(); }

    /// <summary>
    /// Unpacks an ePub into the cache (once; again when the file changes) so the web panel can show it from a private
    /// address. Nothing lands outside the folder, and never more than a book can hold.
    /// </summary>
    public string Unpack(BookEntry b)
    {
        var dir = Path.Combine(CacheDir, b.Id); var stamp = Path.Combine(dir, ".arctolite-stamp"); var want = Stamp(b.Path);
        if (File.Exists(stamp) && File.ReadAllText(stamp) == want) return dir;
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        Directory.CreateDirectory(dir);
        try { SafeZip.Extract(b.Path, dir); } catch { Quietly(() => Directory.Delete(dir, true)); throw; }
        File.WriteAllText(stamp, want);
        return dir;
    }
    /// <summary>
    /// Unpacked books are only copies: when they take more than about 3 GB, those not opened for longest go (never the
    /// one being opened, nor one opened in the last day). They're unpacked again when they're read again.
    /// </summary>
    internal void Prune(string keep, long limit = 3L << 30)
    {
        Quietly(() =>
        {
            var all = Directory.EnumerateDirectories(CacheDir).Select(d => (Dir: d, At: Directory.GetLastWriteTimeUtc(d), Size: new DirectoryInfo(d).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length))).OrderBy(d => d.At).ToList(); long total = all.Sum(d => d.Size);
            foreach (var d in all) { if (total <= limit) break; if (d.Dir == keep || DateTime.UtcNow - d.At < TimeSpan.FromDays(1)) continue; Directory.Delete(d.Dir, true); total -= d.Size; }
        });
    }
    internal static string Stamp(string path) { var f = new FileInfo(path); return f.LastWriteTimeUtc.Ticks + "|" + f.Length + "|1"; }
}
