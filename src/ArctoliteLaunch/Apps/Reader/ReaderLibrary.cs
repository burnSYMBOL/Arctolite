using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Arctolite.Core.Apps.Reader;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Reader;

/// <summary>What kind of book a file is. The numbers are saved in books.json, so new kinds go at the end.</summary>
public enum BookKind { Pdf = 0, Epub = 1, Text = 2, Markdown = 3, Comic = 4, Fb2 = 5, Mobi = 6 }

/// <summary>
/// Page colours while reading. <see cref="Auto"/> (the default since 3.1) follows the app's look — Light, Dark or OLED,
/// and through "Match Windows" Windows' own setting; the others are fixed. The numbers are saved, so they never change.
/// </summary>
public enum ReadTheme { Light = 0, Sepia = 1, Dark = 2, Oled = 3, Auto = 4 }

/// <summary>A saved place in a book: a chapter and how far through it (ePub, text), or a page (PDF).</summary>
public sealed class BookPlace
{
    public int Chapter { get; set; }
    public double Fraction { get; set; }
    public int Page { get; set; }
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
    /// <summary>Highlights and notes (deleted ones kept as tombstones for sync; see <see cref="BookAnnotation.Deleted"/>).</summary>
    public List<BookAnnotation> Annotations { get; set; } = new();
    /// <summary>The same book on every device (content hash), for syncing; filled in the first time it's opened.</summary>
    public string? Fingerprint { get; set; }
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

    /// <summary>The page colours to use now: the chosen theme, or for Auto the app's look (following Windows when that's "Match Windows").</summary>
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
    /// <summary>ePub and text: scroll down instead of turning pages.</summary>
    public bool Scroll { get; set; }
    /// <summary>ePub and text pages: 0 Auto (two columns when the window is landscape and wide), or 1, 2 or 3 columns.</summary>
    public int Columns { get; set; }
    /// <summary>PDF scrolling column zoom (1 fits the window), kept between books.</summary>
    public double PdfZoom { get; set; } = 1;
    /// <summary>PDF: one long scrolling column instead of a page at a time.</summary>
    public bool PdfScroll { get; set; }
    /// <summary>PDF pages with light and dark swapped in the Dark and OLED themes.</summary>
    public bool PdfDark { get; set; }
    /// <summary>Shelf order: 0 recent, 1 title, 2 author.</summary>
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
    /// <summary>Auto-scroll speed in pixels a second.</summary>
    public double AutoScrollSpeed { get; set; } = AutoScrollMath.Default;
    /// <summary>The reading screen's own brightness (0.2 – 1; 1 untouched), a dark layer over the page.</summary>
    public double Brightness { get; set; } = 1;
    /// <summary>Warmth (0 – 1), an amber layer over the page.</summary>
    public double Warmth { get; set; }
    /// <summary>Sync reading progress and highlights through <see cref="SyncFolder"/> (off until turned on).</summary>
    public bool SyncEnabled { get; set; }
    /// <summary>The sync folder (OneDrive\Arctolite Reader Sync by default when OneDrive is set up).</summary>
    public string? SyncFolder { get; set; }
    /// <summary>The colour the "Note" button highlights in (the last one picked).</summary>
    public string LastHighlightColor { get; set; } = HighlightColors.Default;
}

/// <summary>
/// The shelf: books you've opened or added, their covers (an ePub's cover picture, a PDF's first page) and reading
/// positions. One instance is shared by every Reader window in the process.
/// </summary>
public sealed class ReaderLibrary
{
    public static readonly string[] Extensions = { ".pdf", ".epub", ".txt", ".md", ".markdown", ".cbz", ".cbr", ".cb7", ".cbt", ".fb2", ".fbz", ".mobi", ".azw3", ".azw", ".prc" };

    /// <summary>The file dialog filter for every kind of book.</summary>
    public const string DialogFilter = "Books|*.pdf;*.epub;*.mobi;*.azw3;*.azw;*.prc;*.fb2;*.fbz;*.fb2.zip;*.cbz;*.cbr;*.cb7;*.cbt;*.txt;*.md;*.markdown|Comics (CBZ, CBR)|*.cbz;*.cbr;*.cb7;*.cbt|All files|*.*";

    sealed class Store { public List<BookEntry> Books { get; set; } = new(); }

    static ReaderLibrary? _shared;
    public static ReaderLibrary Shared => _shared ??= new ReaderLibrary(ReaderApp.Info);

    readonly ArctoliteAppInfo _app;
    public List<BookEntry> Books { get; }
    public string CoverDir { get; }
    public string CacheDir { get; }
    public event Action? Changed;

    ReaderLibrary(ArctoliteAppInfo app)
    {
        _app = app;
        Books = AppHost.Load<Store>(app, "books.json").Books;
        CoverDir = System.IO.Path.Combine(AppHost.DataDir(app), "Covers");
        CacheDir = System.IO.Path.Combine(AppHost.DataDir(app), "Books");
    }

    public void Save() { AppHost.Save(_app, new Store { Books = Books }, "books.json"); }

    public void Notify() { Save(); Changed?.Invoke(); }

    public static BookKind? KindOf(string path)
    {
        if (path.EndsWith(".fb2.zip", StringComparison.OrdinalIgnoreCase)) return BookKind.Fb2;
        return System.IO.Path.GetExtension(path).ToLowerInvariant() switch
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

    public static string IdFor(string path) => Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(System.IO.Path.GetFullPath(path).ToUpperInvariant())))[..16];

    public BookEntry? Find(string path) => Books.FirstOrDefault(b => string.Equals(b.Path, path, StringComparison.OrdinalIgnoreCase));

    /// <summary>Adds a book (or returns the one already there). Title, author and an ePub's cover are read off the UI thread; a PDF cover is made later by the reader.</summary>
    public async Task<BookEntry?> AddAsync(string path)
    {
        path = System.IO.Path.GetFullPath(path);
        if (Find(path) is { } known) return known;
        if (KindOf(path) is not { } kind || !File.Exists(path)) return null;
        var entry = new BookEntry { Id = IdFor(path), Path = path, Kind = kind, Title = System.IO.Path.GetFileNameWithoutExtension(path) };
        await Task.Run(() =>
        {
            try
            {
                if (kind == BookKind.Epub)
                {
                    using var zip = ZipFile.OpenRead(path);
                    var book = EpubBook.Read(zip);
                    if (book.Title.Length > 0 && book.Title != "Untitled") entry.Title = book.Title;
                    entry.Author = book.Author;
                    if (book.Cover is not null && EpubBook.Entry(zip, book.Cover) is { } ce)
                    {
                        Directory.CreateDirectory(CoverDir);
                        var file = System.IO.Path.Combine(CoverDir, entry.Id + ".img");
                        using (var src = ce.Open()) using (var dst = File.Create(file)) src.CopyTo(dst);
                        entry.Cover = file;
                    }
                }
                else if (kind == BookKind.Markdown)
                {
                    var first = File.ReadLines(path).FirstOrDefault(l => l.TrimStart().StartsWith("# ", StringComparison.Ordinal));
                    if (first is not null) entry.Title = first.Trim().TrimStart('#').Trim();
                }
                else if (kind == BookKind.Fb2)
                {
                    var fb = Fb2Book.Open(path);
                    if (fb.Title.Length > 0 && fb.Title != "Untitled") entry.Title = fb.Title;
                    entry.Author = fb.Author;
                    if (fb.CoverId is { } cid && fb.Images.TryGetValue(cid, out var img)) entry.Cover = SaveCover(entry.Id, img.Data);
                }
                else if (kind == BookKind.Mobi)
                {
                    var mobi = MobiBook.ReadInfo(File.ReadAllBytes(path));
                    if (mobi.Title.Length > 0 && mobi.Title != "Untitled") entry.Title = mobi.Title;
                    entry.Author = mobi.Author;
                    if (mobi.Cover is { } c && mobi.Files.TryGetValue(c, out var data)) entry.Cover = SaveCover(entry.Id, data);
                }
                else if (kind == BookKind.Comic)
                {
                    // The first page is the cover (a zip is read directly; other archives when the comic is opened).
                    if (string.Equals(System.IO.Path.GetExtension(path), ".cbz", StringComparison.OrdinalIgnoreCase))
                    {
                        using var comic = ComicArchive.Open(path);
                        if (comic.PageCount > 0) entry.Cover = SaveCover(entry.Id, comic.ReadPage(0));
                        entry.PageCount = comic.PageCount;
                    }
                }
            }
            catch (Exception ex) { Log.Warn("Reader add " + path + ": " + ex.Message); }
        });
        if (Find(path) is { } raced) return raced;
        Books.Add(entry);
        Notify();
        return entry;
    }

    string SaveCover(string id, byte[] data)
    {
        Directory.CreateDirectory(CoverDir);
        var file = System.IO.Path.Combine(CoverDir, id + ".img");
        File.WriteAllBytes(file, data);
        return file;
    }

    /// <summary>Adds every book in a folder (and its subfolders).</summary>
    public async Task<int> AddFolderAsync(string folder)
    {
        var files = await Task.Run(() =>
        {
            try
            {
                return Directory.EnumerateFiles(folder, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })
                    .Where(f => KindOf(f) is BookKind.Pdf or BookKind.Epub or BookKind.Comic or BookKind.Fb2 or BookKind.Mobi).Take(2000).ToList();
            }
            catch { return new List<string>(); }
        });
        int n = 0;
        foreach (var f in files) if (Find(f) is null && await AddAsync(f) is not null) n++;
        return n;
    }

    public void Remove(BookEntry b)
    {
        Books.Remove(b);
        try { if (b.Cover is not null && b.Cover.StartsWith(CoverDir, StringComparison.OrdinalIgnoreCase)) File.Delete(b.Cover); } catch { }
        try { var dir = System.IO.Path.Combine(CacheDir, b.Id); if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
        Notify();
    }

    /// <summary>
    /// Unpacks an ePub into the cache (once; again when the file changes) so the web view can show it from a private
    /// address. Refuses entries that would land outside the folder.
    /// </summary>
    public string Unpack(BookEntry b)
    {
        var dir = System.IO.Path.Combine(CacheDir, b.Id);
        var stamp = System.IO.Path.Combine(dir, ".arctolite-stamp");
        var want = new FileInfo(b.Path).LastWriteTimeUtc.Ticks.ToString();
        if (File.Exists(stamp) && File.ReadAllText(stamp) == want) return dir;
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        Directory.CreateDirectory(dir);
        var root = System.IO.Path.GetFullPath(dir) + System.IO.Path.DirectorySeparatorChar;
        using (var zip = ZipFile.OpenRead(b.Path))
        {
            foreach (var e in zip.Entries)
            {
                if (e.FullName.EndsWith('/')) continue;
                var target = System.IO.Path.GetFullPath(System.IO.Path.Combine(dir, e.FullName));
                if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(target)!);
                e.ExtractToFile(target, true);
            }
        }
        File.WriteAllText(stamp, want);
        return dir;
    }
}
