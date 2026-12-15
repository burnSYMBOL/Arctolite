using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Arctolite.Core.Apps.Bible;
using Arctolite.Core.Apps.Calendar;
using Arctolite.Core.Apps.Maps;
using Arctolite.Core.Apps.Memos;
using Arctolite.Core.Apps.News;
using Arctolite.Core.Apps.Notes;
using Arctolite.Core.Apps.Photos;
using Arctolite.Core.Apps.Podcasts;
using Arctolite.Core.Apps.Reminders;

namespace Arctolite.Core.Install;

/// <summary>
/// Where the export looks (see <see cref="ArctoliteFootprint.ExportRoots"/>): the launcher's data folder (Browser,
/// photo edits kept there), the apps' data folder (Notes, Voice Memos …), and Documents and Pictures (recordings,
/// edits saved beside photos).
/// </summary>
public sealed record ExportRoots(string LauncherData, string AppsData, string Documents, string Pictures);

/// <summary>
/// What goes in besides the everyday files (text, pictures, PDF, calendars, CSV …), which always do.
/// <see cref="AlsoMarkdown"/>: Markdown copies of notes and highlights. <see cref="AlsoOwnFiles"/>: Arctolite's own
/// files (boards, edit recipes, the apps' lists) in "Arctolite files", to restore into Arctolite later.
/// </summary>
public sealed record ExportOptions(bool AlsoMarkdown = false, bool AlsoOwnFiles = false)
{
    public static readonly ExportOptions Default = new();
}

/// <summary>Which files an entry belongs to: always in, only with Markdown, or only with Arctolite's own files.</summary>
public enum ExportPart { Readable, Markdown, Own }

/// <summary>
/// Drawing the export needs and Core can't do (it has no WPF): the app supplies it. Called on the thread that writes
/// the zip, never the UI thread; an implementation marshals to its own rendering thread. Null: it couldn't be drawn
/// (the entry's Arctolite file goes in instead).
/// </summary>
public interface IExportRenderer
{
    /// <summary>A board file (.arcboard) drawn as a PNG picture and a PDF.</summary>
    BoardPictures? RenderBoard(string boardFile, CancellationToken ct);

    /// <summary>The photo with the edit recipe in <paramref name="recipeFile"/> applied, as a JPEG.</summary>
    byte[]? RenderEditedPhoto(string photo, string recipeFile, CancellationToken ct);
}

/// <summary>A board drawn for the export: the whole board as one picture, and a PDF of it.</summary>
public sealed record BoardPictures(byte[] Png, byte[] Pdf);

/// <summary>
/// One file in the export: copied from <see cref="Source"/>, made by <see cref="Make"/> (UTF-8 text) or drawn by
/// <see cref="Render"/>. A drawing that fails puts <see cref="Fallback"/> (the app's own file) in at
/// <see cref="FallbackZipPath"/> instead, so nothing is lost.
/// </summary>
public sealed record ExportEntry(string App, string ZipPath, string? Source, Func<string>? Make, long Bytes)
{
    public ExportPart Part { get; init; }
    public Func<byte[]?>? Render { get; init; }
    public string? Fallback { get; init; }
    public string? FallbackZipPath { get; init; }
    /// <summary>A failed drawing isn't reported (its partner — a board's PDF beside its PNG — reports it).</summary>
    public bool Quiet { get; init; }
}

/// <summary>What "Export my data" will put in the zip, worked out before anything is written.</summary>
public sealed class ExportPlan
{
    /// <summary>Every possible entry; <see cref="Included"/> is what the <see cref="Options"/> put in.</summary>
    public List<ExportEntry> Entries { get; } = new();
    public ExportOptions Options { get; set; } = ExportOptions.Default;
    /// <summary>Locked notes copied still encrypted (README says how they open).</summary>
    public int LockedNotes { get; set; }
    /// <summary>Photo edits whose photo couldn't be found (only their recipes, with Arctolite's own files).</summary>
    public int UnmatchedPhotoEdits { get; set; }
    /// <summary>Things that couldn't be read while planning (a damaged file): listed in the README.</summary>
    public List<string> Problems { get; } = new();

    public List<ExportEntry> Included => Entries.Where(Wanted).ToList();
    public bool Wanted(ExportEntry e) => e.Part switch
    {
        ExportPart.Markdown => Options.AlsoMarkdown,
        ExportPart.Own => Options.AlsoOwnFiles,
        _ => true,
    };
    public long TotalBytes => Entries.Where(Wanted).Sum(e => e.Bytes);
    public bool IsEmpty => !Entries.Any(Wanted);
    /// <summary>Nothing in the everyday formats, but Arctolite's own files would add something.</summary>
    public bool OnlyOwnFiles => IsEmpty && Entries.Any(e => e.Part == ExportPart.Own);

    /// <summary>"Notes: 12 files" lines, in the export's app order.</summary>
    public List<(string App, int Files)> Summary()
    {
        var inc = Included;
        return DataExport.AppOrder.Select(a => (a, inc.Count(e => e.App == a))).Where(x => x.Item2 > 0).ToList();
    }
}

/// <summary>Progress while writing: files and bytes done, and the file being written.</summary>
public readonly record struct ExportProgress(int Files, int TotalFiles, long Bytes, long TotalBytes, string Current);

/// <summary>
/// "Export my data": the person's own content from every Arctolite app in one zip, with a README.txt and a
/// manifest.json, in formats any PC or phone opens: text (.txt), pictures (.png, .jpg), PDF, audio as recorded,
/// calendars and to-dos (.ics), spreadsheets (.csv), feeds (OPML), places (GeoJSON, KML) and a browser bookmarks file.
/// Markdown copies and Arctolite's own files (to restore into Arctolite) are options, off by default.
/// <para>
/// Only things people made or chose: never caches, downloaded models, voices, maps, Bibles from the catalogue, mail
/// (it stays on the mail server), browser history or cookies, passwords and keys. Locked notes go in still encrypted.
/// Offered by Uninstall, Settings › Advanced › Reset everything and Settings › Backup › Export my data.
/// </para>
/// </summary>
public static class DataExport
{
    public static readonly string[] AppOrder =
    {
        "Notes", "Voice Memos", "Whiteboard", "Reader", "Bible", "Calendar", "Reminders", "Photos", "Maps", "Podcasts", "News", "Browser",
    };

    /// <summary>The folder at the top of the zip that holds Arctolite's own files (the "restore" option).</summary>
    public const string OwnFolder = "Arctolite files";

    /// <summary>How deep and how many the search under Pictures looks (edit recipes beside photos, photos for kept edits).</summary>
    const int MaxPictureDepth = 8, MaxSidecars = 20_000, MaxPhotosScanned = 200_000;

    public static string DefaultFileName(DateTime now) => $"Arctolite data {now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}.zip";

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static ExportPlan Plan(ExportRoots r, CancellationToken ct = default) => Plan(r, ExportOptions.Default, null, ct);

    /// <summary>
    /// Works out the export: reads the apps' lists (which recordings, which calendars …) but writes or draws nothing
    /// (boards and photos are drawn by <paramref name="renderer"/> while writing). Call off the UI thread: it reads
    /// files and looks through Pictures for edited photos. Every option's files are planned; <see cref="ExportPlan.Options"/>
    /// (set from <paramref name="options"/>, changeable afterwards) picks what goes in.
    /// </summary>
    public static ExportPlan Plan(ExportRoots r, ExportOptions? options, IExportRenderer? renderer, CancellationToken ct = default)
    {
        var plan = new ExportPlan { Options = options ?? ExportOptions.Default };
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string Apps(params string[] p) => Path.Combine(new[] { r.AppsData }.Concat(p).ToArray());
        string Own(string app, string rest) => $"{OwnFolder}/{app}/{rest}";

        string? Copy(string app, string zipPath, string file, ExportPart part = ExportPart.Readable)
        {
            long len;
            try { var fi = new FileInfo(file); if (!fi.Exists || fi.Attributes.HasFlag(FileAttributes.ReparsePoint)) return null; len = fi.Length; }
            catch { return null; }
            var path = Unique(used, zipPath);
            plan.Entries.Add(new ExportEntry(app, path, file, null, len) { Part = part });
            return path;
        }
        void Make(string app, string zipPath, Func<string> make, long guess = 4096, ExportPart part = ExportPart.Readable) =>
            plan.Entries.Add(new ExportEntry(app, Unique(used, zipPath), null, make, guess) { Part = part });
        void Folder(string app, string zipFolder, string dir, string pattern = "*", bool recursive = true, ExportPart part = ExportPart.Readable)
        {
            foreach (var f in SafeFiles(dir, pattern, recursive, ct))
                Copy(app, zipFolder + "/" + Path.GetRelativePath(dir, f).Replace('\\', '/'), f, part);
        }
        // Markdown files as text (.txt), with the Markdown itself as an option and in Arctolite's own files.
        void MarkdownFolder(string app, string zipFolder, string ownFolder, string dir, string pattern, bool recursive)
        {
            foreach (var f in SafeFiles(dir, pattern, recursive, ct))
            {
                var rel = Path.GetRelativePath(dir, f).Replace('\\', '/');
                if (!f.EndsWith(".md", StringComparison.OrdinalIgnoreCase)) { Copy(app, $"{zipFolder}/{rel}", f); continue; }
                var stem = rel[..^3];
                var file = f;
                Make(app, $"{zipFolder}/{stem}.txt", () => MarkdownToText(ReadShared(file)), Size(f));
                Copy(app, $"{zipFolder} (Markdown)/{rel}", f, ExportPart.Markdown);
                Copy(app, Own(app, $"{ownFolder}/{rel}"), f, ExportPart.Own);
            }
        }
        T? Read<T>(string app, string file) where T : class
        {
            try { return File.Exists(file) ? JsonSerializer.Deserialize<T>(ReadShared(file)) : null; }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
            {
                // A damaged file is the only copy of what's in it: in as it is, whatever the options.
                plan.Problems.Add($"{app}: {Path.GetFileName(file)} couldn't be read ({ex.GetType().Name}); copied as it is.");
                Copy(app, $"{app}/{Path.GetFileName(file)}", file);
                return null;
            }
        }

        // ── Notes: quick notes and templates as text, locked notes (encrypted, with the vault that opens them), version history.
        var notes = Apps("Notes");
        MarkdownFolder("Notes", "Notes/Notes", "Notes", Path.Combine(notes, "Notes"), "*.md", recursive: false);
        var locked = SafeFiles(Path.Combine(notes, "Notes"), "*.mdlock", false, ct).ToList();
        foreach (var f in locked) Copy("Notes", "Notes/Locked notes (still encrypted)/" + Path.GetFileName(f), f);
        plan.LockedNotes = locked.Count;
        if (locked.Count > 0) Copy("Notes", "Notes/Locked notes (still encrypted)/vault.json", Path.Combine(notes, "vault.json"));
        MarkdownFolder("Notes", "Notes/Templates", "Templates", Path.Combine(notes, "Templates"), "*", recursive: true);
        Folder("Notes", "Notes/Version history", Path.Combine(notes, "History"));
        ct.ThrowIfCancellationRequested();

        // ── Voice Memos: the recordings as recorded (their own folder, Documents\Arctolite Voice Memos unless changed), transcripts.
        var memosDir = Apps("Memos");
        string recordings = Path.Combine(r.Documents, "Arctolite Voice Memos");
        try
        {
            var settingsFile = Path.Combine(memosDir, "settings.json");
            if (File.Exists(settingsFile))
            {
                using var doc = JsonDocument.Parse(ReadShared(settingsFile));
                if (doc.RootElement.TryGetProperty("Folder", out var f) && f.ValueKind == JsonValueKind.String && Path.IsPathRooted(f.GetString()!)) recordings = f.GetString()!;
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { }
        var memoData = Read<MemoData>("Voice Memos", Path.Combine(memosDir, "memos.json"));
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (memoData is not null)
        {
            // Recordings in Recently Deleted stay out (their files normally move to its own folder anyway).
            foreach (var m in memoData.Memos.Where(m => m.Deleted is not null && !string.IsNullOrWhiteSpace(m.File)))
                taken.Add(Path.GetFullPath(Path.IsPathRooted(m.File) ? m.File : Path.Combine(recordings, m.File)));
            foreach (var m in memoData.Memos.Where(m => m.Deleted is null && !string.IsNullOrWhiteSpace(m.File)))
            {
                var src = Path.IsPathRooted(m.File) ? m.File : Path.Combine(recordings, m.File);
                var title = SafeName(string.IsNullOrWhiteSpace(m.Title) ? Path.GetFileNameWithoutExtension(m.File) : m.Title);
                if (File.Exists(src)) { Copy("Voice Memos", $"Voice Memos/Recordings/{title}{Path.GetExtension(src)}", src); taken.Add(Path.GetFullPath(src)); }
                var tFile = Path.Combine(memosDir, "Transcripts", m.Id + ".json");
                if (File.Exists(tFile))
                {
                    var memo = m;
                    Make("Voice Memos", $"Voice Memos/Transcripts/{title}.txt", () =>
                    {
                        var t = JsonSerializer.Deserialize<MemoTranscript>(ReadShared(tFile));
                        return t is { Words.Count: > 0 } ? TranscriptText.Plain(t.Words, t.Speakers > 1) + "\n" : (memo.Transcript ?? "") + "\n";
                    });
                    Copy("Voice Memos", Own("Voice Memos", "Transcripts/" + Path.GetFileName(tFile)), tFile, ExportPart.Own);
                }
                else if (!string.IsNullOrWhiteSpace(m.Transcript))
                {
                    var text = m.Transcript!;
                    Make("Voice Memos", $"Voice Memos/Transcripts/{title}.txt", () => text + "\n");
                }
            }
            Copy("Voice Memos", Own("Voice Memos", "memos.json"), Path.Combine(memosDir, "memos.json"), ExportPart.Own);
        }
        // Recordings in the folder the list doesn't know (yet): kept too.
        foreach (var f in SafeFiles(recordings, "*", false, ct).Where(f => IsAudio(f) && !taken.Contains(Path.GetFullPath(f))))
            Copy("Voice Memos", "Voice Memos/Recordings/" + Path.GetFileName(f), f);
        ct.ThrowIfCancellationRequested();

        // ── Whiteboard: each board drawn as a picture (PNG) and a PDF; the board file itself with Arctolite's own files
        // (and instead of the pictures when a board can't be drawn).
        foreach (var f in SafeFiles(Apps("Whiteboard", "Boards"), "*.arcboard", false, ct))
        {
            var own = Copy("Whiteboard", Own("Whiteboard", "Boards/" + Path.GetFileName(f)), f, ExportPart.Own);
            if (own is null) continue;
            var name = SafeName(BoardName(f) ?? Path.GetFileNameWithoutExtension(f));
            var file = f;
            var pics = new Once<BoardPictures>(() => renderer?.RenderBoard(file, ct), 2);
            long size = Size(f);
            plan.Entries.Add(new ExportEntry("Whiteboard", Unique(used, $"Whiteboard/{name}.png"), null, null, size * 2) { Render = () => pics.Take()?.Png, Quiet = true });
            plan.Entries.Add(new ExportEntry("Whiteboard", Unique(used, $"Whiteboard/{name}.pdf"), null, null, size * 2) { Render = () => pics.Take()?.Pdf, Fallback = f, FallbackZipPath = own });
        }

        // ── Reader: the library list and every highlight and note (the books themselves are your own files).
        var booksFile = Apps("Reader", "books.json");
        if (File.Exists(booksFile))
        {
            Make("Reader", "Reader/Library.csv", () => ReaderCsv(ReadShared(booksFile)));
            Make("Reader", "Reader/Highlights and notes.txt", () => ReaderHighlightsText(ReadShared(booksFile)));
            Make("Reader", "Reader/Highlights and notes.md", () => ReaderHighlights(ReadShared(booksFile)), part: ExportPart.Markdown);
            Copy("Reader", Own("Reader", "books.json"), booksFile, ExportPart.Own);
        }

        // ── Bible: notes as text, highlights and bookmarks as CSV; Arctolite's library (plans too) and Bibles imported
        // from your own files (not catalogue downloads) with Arctolite's own files.
        var bibleLib = Apps("Bible", "library.json");
        if (Read<BibleLibrary>("Bible", bibleLib) is { } lib)
        {
            Copy("Bible", Own("Bible", "library.json"), bibleLib, ExportPart.Own);
            if (lib.Notes.Count > 0)
            {
                Make("Bible", "Bible/Notes.txt", () => MarkdownToText(lib.NotesMarkdown()));
                Make("Bible", "Bible/Notes.md", () => lib.NotesMarkdown(), part: ExportPart.Markdown);
            }
            if (lib.Highlights.Count > 0 || lib.Bookmarks.Count > 0) Make("Bible", "Bible/Highlights and bookmarks.csv", () => BibleCsv(lib));
        }
        Folder("Bible", Own("Bible", "Imported Bibles"), Apps("Bible", "texts"), "user-*", recursive: false, ExportPart.Own);
        ct.ThrowIfCancellationRequested();

        // ── Calendar: each of your own calendars as .ics (subscriptions are on the web already; their secret
        // addresses aren't exported).
        if (Read<CalendarData>("Calendar", Apps("Calendar", "calendars.json")) is { } cal)
            foreach (var c in cal.Calendars.Where(c => c.Kind == CalendarKind.Local))
            {
                var events = cal.Events.Where(e => e.CalendarId == c.Id).ToList();
                if (events.Count == 0) continue;
                var info = c;
                Make("Calendar", $"Calendar/{SafeName(c.Name)}.ics", () => IcsWriter.Write(events, info.Name, info.Color), events.Count * 400L);
            }

        // ── Reminders: every list as .ics to-dos and as a spreadsheet; Arctolite Reminders' own backup (Import reads it back).
        if (Read<RemindersData>("Reminders", Apps("Reminders", "reminders.json")) is { } rem && rem.Items.Count + rem.Lists.Count > 0)
        {
            Make("Reminders", "Reminders/Reminders.ics", () => RemindersIcs(rem), rem.Items.Count * 300L);
            Make("Reminders", "Reminders/Reminders.csv", () => RemindersCsv(rem), rem.Items.Count * 150L);
            Make("Reminders", Own("Reminders", "Arctolite Reminders backup.json"), () => JsonSerializer.Serialize(new { Format = "Arctolite Reminders 1", Data = rem }, Json), part: ExportPart.Own);
        }

        // ── Photos: each edited photo drawn with its edit as a .jpg copy (the originals are never changed and stay
        // where they are); the edit recipes themselves with Arctolite's own files.
        PlanPhotos(r, plan, renderer, used, ct);
        ct.ThrowIfCancellationRequested();

        // ── Maps: saved places (Home, Work, lists) as GeoJSON, KML and CSV, and photos added to places.
        var mapsFile = Apps("Maps", "maps.json");
        if (File.Exists(mapsFile))
        {
            MapsLibrary? mlib = null;
            try
            {
                using var doc = JsonDocument.Parse(ReadShared(mapsFile));
                if (doc.RootElement.TryGetProperty("Library", out var l)) mlib = l.Deserialize<MapsLibrary>();
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { plan.Problems.Add("Maps: maps.json couldn't be read."); Copy("Maps", "Maps/maps.json", mapsFile); }
            if (mlib is { Places.Count: > 0 })
            {
                var places = mlib.Places.ToList();
                var lists = mlib.Lists.ToList();
                Make("Maps", "Maps/Saved places.geojson", () => PlacesGeoJson.Export(places, "Arctolite Maps"), places.Count * 300L);
                Make("Maps", "Maps/Saved places.kml", () => PlacesKml(places, lists), places.Count * 300L);
                Make("Maps", "Maps/Saved places.csv", () => PlacesCsv(places, lists), places.Count * 150L);
                foreach (var p in places)
                    Folder("Maps", $"Maps/Place photos/{SafeName(string.IsNullOrWhiteSpace(p.Name) ? p.Id : p.Name)}", Apps("Maps", "Photos", SafeName(p.Id)), "*", recursive: false);
                Copy("Maps", Own("Maps", "maps.json"), mapsFile, ExportPart.Own);
            }
        }

        // ── Podcasts: the shows you follow (OPML, which every podcast app imports) and your bookmarks.
        if (Read<List<Podcast>>("Podcasts", Apps("Podcasts", "shows.json")) is { Count: > 0 } shows)
            Make("Podcasts", "Podcasts/Subscriptions.opml", () => PodcastOpml.Export(shows), shows.Count * 300L);
        var marksFile = Apps("Podcasts", "bookmarks.json");
        if (Read<BookmarkList>("Podcasts", marksFile) is { Items.Count: > 0 } marks)
        {
            Make("Podcasts", "Podcasts/Bookmarks.txt", () => MarkdownToText(PodcastBookmarks(marks)));
            Make("Podcasts", "Podcasts/Bookmarks.md", () => PodcastBookmarks(marks), part: ExportPart.Markdown);
            Copy("Podcasts", Own("Podcasts", "bookmarks.json"), marksFile, ExportPart.Own);
        }

        // ── News: the feeds you follow (OPML).
        if (Read<List<Subscription>>("News", Apps("News", "subscriptions.json")) is { Count: > 0 } feeds)
            Make("News", "News/Feeds.opml", () => Opml.Write(feeds.Select(f => new OpmlFeed(f.Url, f.Title, f.SiteUrl, f.Folder))), feeds.Count * 300L);

        // ── Browser: bookmarks as a bookmarks file (Edge, Chrome, Firefox and Safari import it). Not history.
        var browserFile = Path.Combine(r.LauncherData, "Browser", "data.json");
        if (File.Exists(browserFile))
        {
            try
            {
                var list = BrowserBookmarks(ReadShared(browserFile));
                if (list.Count > 0) Make("Browser", "Browser/Bookmarks.html", () => BookmarksHtml(list), list.Count * 200L);
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { plan.Problems.Add("Browser: bookmarks couldn't be read."); }
        }
        return plan;
    }

    /// <summary>
    /// Edited photos: a recipe beside a photo ("beach.jpg.arctolite-edit.json") is drawn as "beach (edited).jpg";
    /// a recipe kept in Arctolite's data folder (its name is a hash of the photo's path) is matched to a photo under
    /// Pictures. Each recipe also goes in with Arctolite's own files, and in place of the picture when drawing fails.
    /// </summary>
    static void PlanPhotos(ExportRoots r, ExportPlan plan, IExportRenderer? renderer, HashSet<string> used, CancellationToken ct)
    {
        void Edited(string photo, string recipe, string zipFolder, string ownPath)
        {
            var path = Unique(used, $"{zipFolder}{Path.GetFileNameWithoutExtension(photo)} (edited).jpg");
            plan.Entries.Add(new ExportEntry("Photos", path, null, null, Size(photo)) { Render = () => renderer?.RenderEditedPhoto(photo, recipe, ct), Fallback = recipe, FallbackZipPath = ownPath });
        }
        string? OwnCopy(string zipPath, string file)
        {
            if (!File.Exists(file)) return null;
            var path = Unique(used, zipPath);
            plan.Entries.Add(new ExportEntry("Photos", path, file, null, Size(file)) { Part = ExportPart.Own });
            return path;
        }

        int sidecars = 0;
        foreach (var f in Sidecars(r.Pictures, ct))
        {
            if (++sidecars > MaxSidecars) break;
            var rel = Path.GetRelativePath(r.Pictures, f).Replace('\\', '/');
            var own = OwnCopy($"{OwnFolder}/Photos/Edits beside photos/{rel}", f);
            if (own is null) continue;
            var photo = f[..^EditSidecar.Suffix.Length];
            if (!File.Exists(photo)) { plan.UnmatchedPhotoEdits++; continue; }
            var dir = Path.GetDirectoryName(rel.Replace('/', Path.DirectorySeparatorChar))?.Replace('\\', '/');
            Edited(photo, f, "Photos/Edited photos/" + (string.IsNullOrEmpty(dir) ? "" : dir + "/"), own);
        }

        var kept = SafeFiles(Path.Combine(r.LauncherData, "PhotoEdits"), "*.json", false, ct).ToList();
        if (kept.Count == 0) return;
        var byHash = new Dictionary<string, (string File, string Own)>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in kept)
            if (OwnCopy($"{OwnFolder}/Photos/Edits kept by Arctolite/{Path.GetFileName(f)}", f) is { } own)
                byHash[Path.GetFileNameWithoutExtension(f)] = (f, own);
        int scanned = 0;
        foreach (var photo in PictureFiles(r.Pictures, ct))
        {
            if (byHash.Count == 0 || ++scanned > MaxPhotosScanned) break;
            var hash = Path.GetFileNameWithoutExtension(EditSidecar.FallbackPath(photo, ""));
            if (!byHash.Remove(hash, out var k)) continue;
            var dir = Path.GetDirectoryName(Path.GetRelativePath(r.Pictures, photo))?.Replace('\\', '/');
            Edited(photo, k.File, "Photos/Edited photos/" + (string.IsNullOrEmpty(dir) ? "" : dir + "/"), k.Own);
        }
        plan.UnmatchedPhotoEdits += byHash.Count;
    }

    /// <summary>A board's name from its board.json (null when it can't be read).</summary>
    static string? BoardName(string file)
    {
        try
        {
            using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var zip = new ZipArchive(fs, ZipArchiveMode.Read);
            if (zip.GetEntry("board.json") is not { } e) return null;
            using var s = e.Open();
            using var doc = JsonDocument.Parse(s);
            return Str(doc.RootElement, "Name") is { Length: > 0 } n && n.Trim().Length > 0 ? n.Trim() : null;
        }
        catch { return null; }
    }

    /// <summary>A value made once and handed out <paramref name="uses"/> times, then let go (a board's PNG and PDF come from one drawing).</summary>
    sealed class Once<T>(Func<T?> make, int uses) where T : class
    {
        readonly object _gate = new();
        T? _value;
        bool _made;
        int _left = uses;

        public T? Take()
        {
            lock (_gate)
            {
                if (!_made)
                {
                    _made = true;
                    try { _value = make(); }
                    catch (OperationCanceledException) { throw; }
                    catch { _value = null; }
                }
                var v = _value;
                if (--_left <= 0) _value = null;
                return v;
            }
        }
    }

    /// <summary>
    /// Writes the zip: every included entry, then README.txt and manifest.json. Files in use are read shared. A file
    /// that can't be read is skipped and named in the README; a board or photo that can't be drawn goes in as its
    /// Arctolite file. Throws <see cref="OperationCanceledException"/> when cancelled (the caller deletes the partial file).
    /// </summary>
    public static void Write(ExportPlan plan, Stream output, DateTime now, string appVersion, IProgress<ExportProgress>? progress = null, CancellationToken ct = default)
    {
        var included = plan.Included;
        var written = new List<(ExportEntry Entry, long Bytes)>();
        var skipped = new List<string>(plan.Problems);
        var ownIncluded = included.Where(e => e.Part == ExportPart.Own).Select(e => e.ZipPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        long done = 0, total = Math.Max(1, included.Sum(e => e.Bytes));
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true, Encoding.UTF8))
        {
            int i = 0;
            foreach (var e in included)
            {
                ct.ThrowIfCancellationRequested();
                progress?.Report(new ExportProgress(i, included.Count, done, total, e.ZipPath));
                try
                {
                    long n;
                    if (e.Render is not null)
                    {
                        byte[]? bytes = null;
                        string? why = null;
                        try { bytes = e.Render(); }
                        catch (OperationCanceledException) { throw; }
                        catch (Exception ex) { why = ex.Message; }
                        ct.ThrowIfCancellationRequested();
                        if (bytes is { Length: > 0 })
                        {
                            AddBytes(zip, e.ZipPath, bytes, e.ZipPath.EndsWith(".png", StringComparison.OrdinalIgnoreCase) || e.ZipPath.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) ? CompressionLevel.NoCompression : CompressionLevel.Optimal);
                            n = bytes.Length;
                        }
                        else
                        {
                            if (e.Fallback is not null && e.FallbackZipPath is not null)
                            {
                                if (ownIncluded.Contains(e.FallbackZipPath))
                                    skipped.Add($"{e.ZipPath}: couldn't be drawn{(why is null ? "" : $" ({why})")}; its Arctolite file is in {e.FallbackZipPath}.");
                                else
                                {
                                    n = CopyInto(zip, e.FallbackZipPath, e.Fallback, ct);
                                    written.Add((e with { ZipPath = e.FallbackZipPath, Part = ExportPart.Own, Render = null }, n));
                                    done += n;
                                    skipped.Add($"{e.ZipPath}: couldn't be drawn{(why is null ? "" : $" ({why})")}; its Arctolite file is included instead ({e.FallbackZipPath}).");
                                }
                            }
                            else if (!e.Quiet) skipped.Add($"{e.ZipPath}: couldn't be drawn{(why is null ? "" : $" ({why})")}.");
                            i++;
                            continue;
                        }
                    }
                    else if (e.Make is not null)
                    {
                        var bytes = Encoding.UTF8.GetBytes(e.Make());
                        AddBytes(zip, e.ZipPath, bytes, CompressionLevel.Optimal);
                        n = bytes.Length;
                    }
                    else
                    {
                        long before = done;
                        n = CopyInto(zip, e.ZipPath, e.Source!, ct, read => progress?.Report(new ExportProgress(i, included.Count, before + read, total, e.ZipPath)));
                    }
                    written.Add((e, n));
                    done += n;
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { skipped.Add($"{e.ZipPath}: couldn't be read ({ex.Message})"); }
                i++;
            }
            ct.ThrowIfCancellationRequested();
            AddText(zip, "README.txt", Readme(plan, written.Select(w => w.Entry).ToList(), skipped, now, appVersion).Replace("\n", "\r\n"));
            AddText(zip, "manifest.json", Manifest(plan.Options, written, skipped, now, appVersion));
            progress?.Report(new ExportProgress(included.Count, included.Count, total, total, ""));
        }
    }

    static void AddBytes(ZipArchive zip, string name, byte[] bytes, CompressionLevel level)
    {
        using var s = zip.CreateEntry(name, level).Open();
        s.Write(bytes);
    }

    static long CopyInto(ZipArchive zip, string zipPath, string source, CancellationToken ct, Action<long>? progress = null)
    {
        using var src = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var z = zip.CreateEntry(zipPath, IsAudio(source) || IsPicture(source) ? CompressionLevel.NoCompression : CompressionLevel.Optimal);
        try { z.LastWriteTime = File.GetLastWriteTime(source); } catch { }
        using var s = z.Open();
        var buf = new byte[1 << 16];
        int read;
        long n = 0;
        while ((read = src.Read(buf, 0, buf.Length)) > 0)
        {
            ct.ThrowIfCancellationRequested();
            s.Write(buf, 0, read);
            n += read;
            progress?.Invoke(n);
        }
        return n;
    }

    static void AddText(ZipArchive zip, string name, string text) => AddBytes(zip, name, Encoding.UTF8.GetBytes(text), CompressionLevel.Optimal);

    /// <summary>The README.txt at the top of the zip: what's in it, how to use each part, and what isn't in it.</summary>
    public static string Readme(ExportPlan plan, IReadOnlyList<ExportEntry> written, IReadOnlyList<string> skipped, DateTime now, string appVersion)
    {
        var sb = new StringBuilder();
        sb.Append("Your Arctolite data\n===================\n\n");
        sb.Append("Exported from Arctolite ").Append(appVersion).Append(" on ").Append(now.ToString("d MMMM yyyy 'at' HH:mm", CultureInfo.InvariantCulture)).Append(".\n");
        sb.Append("Everything here is yours: notes, recordings, boards, highlights, calendars and lists you made in Arctolite's apps,\n");
        sb.Append("in everyday formats that open without Arctolite: text (.txt), pictures (.png, .jpg), PDF, audio, calendars (.ics),\n");
        sb.Append("spreadsheets (.csv), feeds (.opml), places (.geojson, .kml) and a bookmarks file (.html).\n\n");
        var readable = written.Where(e => e.Part != ExportPart.Own).ToList();
        var has = readable.Select(e => e.App).ToHashSet();
        bool md = plan.Options.AlsoMarkdown;
        void Part(string app, string text) { if (has.Contains(app)) sb.Append(app).Append(" (").Append(readable.Count(e => e.App == app)).Append(" files)\n").Append(text).Append("\n\n"); }
        Part("Notes", "  Notes/Notes: your notes as plain text (.txt); Notepad and any text editor open them." +
            (md ? "\n  Notes/Notes (Markdown): the same notes as Markdown (.md), with headings, lists and links marked up." : "") +
            "\n  Notes/Version history: earlier versions of your notes (one folder per note, source.txt says which).\n  Notes/Templates: your note templates." +
            (plan.LockedNotes > 0 ? $"\n  Notes/Locked notes (still encrypted): {plan.LockedNotes} locked note{(plan.LockedNotes == 1 ? " is" : "s are")} copied exactly as stored, still encrypted, with vault.json. They open only in Arctolite Notes on this PC under this Windows account, with your PIN: put the .mdlock files and vault.json back in Notes' data folder. To have a copy anyone can read, open each one in Notes and use More > Export." : ""));
        Part("Voice Memos", "  Voice Memos/Recordings: your recordings as recorded (.m4a, .mp3 or .wav), named by their titles. Any media player plays them.\n  Voice Memos/Transcripts: their transcripts as text (.txt).");
        Part("Whiteboard", "  Whiteboard: each board as a picture (.png) and as a PDF, ready to view, print or share.");
        Part("Reader", "  Reader/Library.csv: your books (title, author, where the file is, how far you've read); Excel and any spreadsheet open it. The books themselves are your own files and stay where they are.\n  Reader/Highlights and notes.txt: every highlight and note, by book." +
            (md ? "\n  Reader/Highlights and notes.md: the same as Markdown." : ""));
        Part("Bible", "  Bible/Notes.txt: your notes with the verses they're on." + (md ? "\n  Bible/Notes.md: the same as Markdown." : "") +
            "\n  Bible/Highlights and bookmarks.csv: highlighted and bookmarked verses.");
        Part("Calendar", "  Calendar: each of your calendars as an .ics file. Outlook, Google Calendar, Apple Calendar and Arctolite Calendar import them. (Calendars you subscribed to are on the web already and aren't included.)");
        Part("Reminders", "  Reminders/Reminders.ics: every reminder as a to-do (lists become categories); Outlook, Thunderbird and most to-do apps import it.\n  Reminders/Reminders.csv: the same as a spreadsheet.");
        Part("Photos", "  Photos/Edited photos: each photo you edited in Arctolite Photos, with the edit applied, as a .jpg copy (in the same folders as under Pictures). Your original photos were never changed and stay where they are.");
        Part("Maps", "  Maps/Saved places: Home, Work and saved places as .geojson (most map apps), .kml (Google Earth, Google My Maps) and .csv (spreadsheets).\n  Maps/Place photos: photos you added to places.");
        Part("Podcasts", "  Podcasts/Subscriptions.opml: the shows you follow. Every podcast app imports OPML.\n  Podcasts/Bookmarks.txt: your bookmarked moments with notes." + (md ? " (Bookmarks.md: the same as Markdown.)" : ""));
        Part("News", "  News/Feeds.opml: the sites and feeds you follow. Every feed reader imports OPML.");
        Part("Browser", "  Browser/Bookmarks.html: your bookmarks. Edge, Chrome, Firefox and Safari import this file.");
        if (written.Count == 0) sb.Append("There was nothing to export yet.\n\n");

        var own = written.Where(e => e.Part == ExportPart.Own).ToList();
        if (own.Count > 0)
        {
            sb.Append(OwnFolder).Append(" (").Append(own.Count).Append(" files)\n").Append(new string('-', OwnFolder.Length + 12)).Append('\n');
            sb.Append("Arctolite's own files, to restore into Arctolite later (other apps don't open them):\n");
            var apps = own.Select(e => e.App).ToHashSet();
            void OwnPart(string app, string text) { if (apps.Contains(app)) sb.Append("  ").Append(app).Append(": ").Append(text).Append('\n'); }
            OwnPart("Notes", "the notes and templates as Arctolite Notes keeps them (Markdown); copy them into Notes' Notes and Templates folders.");
            OwnPart("Voice Memos", "memos.json (titles, dates, favourites) and the transcripts with their word timings.");
            OwnPart("Whiteboard", "the boards (.arcboard). Open them with Whiteboard > Import.");
            OwnPart("Reader", "books.json: the library, reading places, highlights and notes for Arctolite Reader.");
            OwnPart("Bible", "library.json (highlights, notes, bookmarks and reading plans) and Bibles you imported from your own files.");
            OwnPart("Reminders", "Arctolite Reminders backup.json: lists, subtasks and flags; Reminders > Import reads it back.");
            OwnPart("Photos", "the edit recipes. Put a file from \"Edits beside photos\" back next to its photo to get the edit back.");
            OwnPart("Maps", "maps.json: saved places, lists and recent searches for Arctolite Maps.");
            OwnPart("Podcasts", "bookmarks.json: your bookmarks for Arctolite Podcasts.");
            sb.Append('\n');
        }
        else if (plan.Entries.Any(e => e.Part == ExportPart.Own))
            sb.Append("Arctolite's own files (boards as .arcboard, photo edit recipes, the apps' lists) aren't included: export again with\n\"Also include Arctolite's own files\" to have them for restoring into Arctolite.\n\n");
        if (plan.UnmatchedPhotoEdits > 0)
            sb.Append($"{plan.UnmatchedPhotoEdits} photo edit{(plan.UnmatchedPhotoEdits == 1 ? "" : "s")} couldn't be matched to {(plan.UnmatchedPhotoEdits == 1 ? "its photo" : "their photos")} (moved, deleted or outside Pictures),\nso there's no edited copy; {(plan.Options.AlsoOwnFiles ? $"the recipe{(plan.UnmatchedPhotoEdits == 1 ? " is" : "s are")} in {OwnFolder}/Photos." : "\"Also include Arctolite's own files\" keeps the recipes.")}\n\n");

        sb.Append("Not included\n------------\n");
        sb.Append("Passwords, PINs, mail account sign-ins and keys; mail (it stays on your mail server); browser history and cookies;\n");
        sb.Append("downloaded AI models, voices, offline maps and Bibles from the catalogue (download them again); caches and logs.\n");
        sb.Append("Arctolite's own settings and Home layout: use Settings > Backup > Export a backup for those.\n");
        if (skipped.Count > 0)
        {
            sb.Append("\nCouldn't be included as planned\n-------------------------------\n");
            foreach (var s in skipped) sb.Append("  ").Append(s).Append('\n');
        }
        return sb.ToString();
    }

    static string Manifest(ExportOptions options, List<(ExportEntry Entry, long Bytes)> written, List<string> skipped, DateTime now, string appVersion) =>
        JsonSerializer.Serialize(new
        {
            Format = "Arctolite data export 2",
            Exported = now.ToString("o", CultureInfo.InvariantCulture),
            Version = appVersion,
            Options = new { options.AlsoMarkdown, options.AlsoOwnFiles },
            Files = written.Select(w => new { Path = w.Entry.ZipPath, w.Entry.App, Kind = w.Entry.Part == ExportPart.Own ? "Arctolite" : w.Entry.Part == ExportPart.Markdown ? "Markdown" : "Readable", Bytes = w.Bytes }),
            Skipped = skipped,
        }, Json);

    // ───────── formats ─────────

    static readonly Regex MdHeading = new(@"^\s{0,3}(#{1,6})\s+(.*?)\s*#*\s*$", RegexOptions.Compiled);
    static readonly Regex MdRule = new(@"^\s{0,3}([-*_])(\s*\1){2,}\s*$", RegexOptions.Compiled);
    static readonly Regex MdTask = new(@"^(\s*)[-*+]\s+\[([ xX])\]\s*(.*)$", RegexOptions.Compiled);
    static readonly Regex MdBullet = new(@"^(\s*)[-*+]\s+(.*)$", RegexOptions.Compiled);
    static readonly Regex MdQuote = new(@"^(\s*)>\s?(.*)$", RegexOptions.Compiled);

    /// <summary>
    /// Markdown as plain text that reads well in Notepad: line by line (a note's line breaks are kept), headings
    /// underlined, bullets as •, tasks as [ ] / [x], **bold** / *italic* / ~~strike~~ / `code` marks taken off,
    /// links as "text (address)", code fences dropped (their lines kept as they are).
    /// </summary>
    public static string MarkdownToText(string md)
    {
        var sb = new StringBuilder();
        bool code = false;
        foreach (var raw in (md ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            var trimmed = raw.TrimStart();
            if (trimmed.StartsWith("```", StringComparison.Ordinal) || trimmed.StartsWith("~~~", StringComparison.Ordinal)) { code = !code; continue; }
            if (code) { sb.Append(raw.TrimEnd()).Append('\n'); continue; }
            var line = raw.TrimEnd();
            Match m;
            if ((m = MdHeading.Match(line)).Success)
            {
                var text = InlineText(m.Groups[2].Value);
                sb.Append(text).Append('\n');
                if (m.Groups[1].Length <= 2 && text.Length > 0) sb.Append(new string(m.Groups[1].Length == 1 ? '=' : '-', Math.Min(80, text.Length))).Append('\n');
                continue;
            }
            if (MdRule.IsMatch(line)) line = new string('-', 24);
            else if ((m = MdTask.Match(line)).Success) line = m.Groups[1].Value + (m.Groups[2].Value == " " ? "[ ] " : "[x] ") + InlineText(m.Groups[3].Value);
            else if ((m = MdBullet.Match(line)).Success) line = m.Groups[1].Value + "• " + InlineText(m.Groups[2].Value);
            else if ((m = MdQuote.Match(line)).Success) line = m.Groups[1].Value + "> " + InlineText(m.Groups[2].Value);
            else line = InlineText(line);
            sb.Append(line).Append('\n');
        }
        var s = sb.ToString();
        // One line end at the end, like the note itself.
        return s.TrimEnd('\n') + "\n";
    }

    /// <summary>A line's inline Markdown taken off; a link keeps its address after the text.</summary>
    static string InlineText(string s)
    {
        if (s.IndexOfAny(new[] { '*', '_', '`', '~', '[' }) < 0) return s;
        var sb = new StringBuilder();
        string? link = null;
        foreach (var run in NoteExport.Inline(s))
        {
            if (link is not null && run.Link != link) { Close(link); link = null; }
            sb.Append(run.Text);
            if (run.Link is not null) link = run.Link;
        }
        if (link is not null) Close(link);
        return sb.ToString();

        void Close(string url)
        {
            // "[https://x](https://x)" doesn't need its address twice.
            if (!sb.ToString().EndsWith(url, StringComparison.Ordinal)) sb.Append(" (").Append(url).Append(')');
        }
    }

    /// <summary>A Netscape bookmarks file (what every browser's "Import bookmarks from HTML file" reads).</summary>
    public static string BookmarksHtml(IEnumerable<(string Title, string Url, DateTime Added)> bookmarks)
    {
        var sb = new StringBuilder();
        sb.Append("<!DOCTYPE NETSCAPE-Bookmark-file-1>\n<!-- This is an automatically generated file. -->\n");
        sb.Append("<META HTTP-EQUIV=\"Content-Type\" CONTENT=\"text/html; charset=UTF-8\">\n<TITLE>Bookmarks</TITLE>\n<H1>Bookmarks</H1>\n<DL><p>\n");
        sb.Append("    <DT><H3>Arctolite Browser</H3>\n    <DL><p>\n");
        foreach (var (title, url, added) in bookmarks)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https" or "ftp" or "file")) continue;
            long secs = added == default ? 0 : new DateTimeOffset(added.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(added, DateTimeKind.Local) : added).ToUnixTimeSeconds();
            sb.Append("        <DT><A HREF=\"").Append(WebUtility.HtmlEncode(url)).Append('"');
            if (secs > 0) sb.Append(" ADD_DATE=\"").Append(secs.ToString(CultureInfo.InvariantCulture)).Append('"');
            sb.Append('>').Append(WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(title) ? url : title)).Append("</A>\n");
        }
        sb.Append("    </DL><p>\n</DL><p>\n");
        return sb.ToString();
    }

    /// <summary>The bookmarks in Arctolite Browser's data.json ({"Bookmarks":[{"Title","Url","When"}], "History": […]}); history is ignored.</summary>
    public static List<(string Title, string Url, DateTime Added)> BrowserBookmarks(string json)
    {
        var list = new List<(string, string, DateTime)>();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("Bookmarks", out var b) || b.ValueKind != JsonValueKind.Array) return list;
        foreach (var e in b.EnumerateArray())
        {
            if (e.ValueKind != JsonValueKind.Object) continue;
            var url = Str(e, "Url");
            if (string.IsNullOrWhiteSpace(url)) continue;
            DateTime when = e.TryGetProperty("When", out var w) && w.ValueKind == JsonValueKind.String && w.TryGetDateTime(out var d) ? d : default;
            list.Add((Str(e, "Title") ?? url, url, when));
        }
        return list;
    }

    static string? Str(JsonElement e, string p) => e.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    /// <summary>Reader's books.json as CSV: title, author, file, progress, added, last opened.</summary>
    public static string ReaderCsv(string booksJson)
    {
        var sb = new StringBuilder("Title,Author,File,Read,Added,Last opened,Highlights\r\n");
        foreach (var b in Books(booksJson))
        {
            int marks = b.TryGetProperty("Annotations", out var a) && a.ValueKind == JsonValueKind.Array ? a.EnumerateArray().Count(x => !Bool(x, "Deleted")) : 0;
            double progress = b.TryGetProperty("Progress", out var p) && p.ValueKind == JsonValueKind.Number ? p.GetDouble() : 0;
            sb.Append(Csv(Str(b, "Title"))).Append(',').Append(Csv(Str(b, "Author"))).Append(',').Append(Csv(Str(b, "Path"))).Append(',')
              .Append(Math.Round(Math.Clamp(progress, 0, 1) * 100).ToString(CultureInfo.InvariantCulture)).Append("%,")
              .Append(Csv(Date(b, "Added"))).Append(',').Append(Csv(Date(b, "LastOpened"))).Append(',').Append(marks.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
        }
        return sb.ToString();
    }

    /// <summary>Each book with its live (not deleted) highlights, in reading order.</summary>
    static IEnumerable<(JsonElement Book, List<JsonElement> Items)> Annotated(string booksJson)
    {
        foreach (var b in Books(booksJson))
        {
            if (!b.TryGetProperty("Annotations", out var a) || a.ValueKind != JsonValueKind.Array) continue;
            var items = a.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Object && !Bool(x, "Deleted"))
                .OrderBy(x => Int(x, "Chapter")).ThenBy(x => Int(x, "Page")).ThenBy(x => Int(x, "Offset")).ToList();
            if (items.Count > 0) yield return (b, items);
        }
    }

    /// <summary>Every Reader highlight and note as Markdown: a heading per book, each highlight quoted with its note.</summary>
    public static string ReaderHighlights(string booksJson)
    {
        var sb = new StringBuilder("# Highlights and notes\n");
        foreach (var (b, items) in Annotated(booksJson))
        {
            sb.Append("\n## ").Append(Str(b, "Title") is { Length: > 0 } t ? t : "Untitled");
            if (Str(b, "Author") is { Length: > 0 } au) sb.Append(" — ").Append(au);
            sb.Append('\n');
            foreach (var x in items)
            {
                var quote = (Str(x, "Quote") ?? "").Trim();
                var note = (Str(x, "Note") ?? "").Trim();
                int page = Int(x, "Page");
                sb.Append('\n');
                if (quote.Length > 0) sb.Append("> ").Append(quote.Replace("\n", "\n> ")).Append('\n');
                if (note.Length > 0) sb.Append(quote.Length > 0 ? "\n" : "").Append(note).Append('\n');
                sb.Append(page >= 0 ? $"\n*Page {page + 1}*\n" : "");
            }
        }
        return sb.ToString();
    }

    /// <summary>Every Reader highlight and note as plain text: the book underlined, each highlight in quotes with its note and page.</summary>
    public static string ReaderHighlightsText(string booksJson)
    {
        var sb = new StringBuilder("Highlights and notes\n====================\n");
        foreach (var (b, items) in Annotated(booksJson))
        {
            var head = (Str(b, "Title") is { Length: > 0 } t ? t : "Untitled") + (Str(b, "Author") is { Length: > 0 } au ? " — " + au : "");
            sb.Append('\n').Append(head).Append('\n').Append(new string('-', Math.Min(80, head.Length))).Append('\n');
            foreach (var x in items)
            {
                var quote = (Str(x, "Quote") ?? "").Trim();
                var note = (Str(x, "Note") ?? "").Trim();
                int page = Int(x, "Page");
                sb.Append('\n');
                if (quote.Length > 0) sb.Append('“').Append(quote).Append("”\n");
                if (note.Length > 0) sb.Append("Note: ").Append(note.Replace("\n", "\n      ")).Append('\n');
                if (page >= 0) sb.Append("Page ").Append((page + 1).ToString(CultureInfo.InvariantCulture)).Append('\n');
            }
        }
        return sb.ToString();
    }

    static IEnumerable<JsonElement> Books(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var arr = root.ValueKind == JsonValueKind.Array ? root : root.TryGetProperty("Books", out var b) ? b : default;
        if (arr.ValueKind != JsonValueKind.Array) return Array.Empty<JsonElement>();
        return arr.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object).Select(e => e.Clone()).ToList();
    }

    static bool Bool(JsonElement e, string p) => e.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.True;
    static int Int(JsonElement e, string p) => e.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? i : 0;
    static string? Date(JsonElement e, string p) => e.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.String && v.TryGetDateTime(out var d) && d.Year > 1 ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : null;

    static string Csv(string? s)
    {
        s ??= "";
        // A cell starting with = + - @ would be run as a formula by spreadsheet apps: quote it as text.
        if (s.Length > 0 && "=+-@".Contains(s[0])) s = "'" + s;
        return s.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0 || s.StartsWith('\'') ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
    }

    static string Num(double v) => v.ToString("0.#######", CultureInfo.InvariantCulture);

    static string BibleCsv(BibleLibrary lib)
    {
        var sb = new StringBuilder("Kind,Reference,Book,Chapter,Verse,Colour,Created\r\n");
        foreach (var h in lib.Highlights.OrderBy(h => h.Book).ThenBy(h => h.Chapter).ThenBy(h => h.Verse))
            sb.Append("Highlight,").Append(Csv(SafeRef(() => h.Reference.ToString()))).Append(',').Append(h.Book).Append(',').Append(h.Chapter).Append(',').Append(h.Verse).Append(',').Append(Csv(h.Color)).Append(',').Append(h.Created.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append("\r\n");
        foreach (var b in lib.Bookmarks.OrderBy(b => b.Book).ThenBy(b => b.Chapter).ThenBy(b => b.Verse))
            sb.Append("Bookmark,").Append(Csv(SafeRef(() => b.Reference.ToString()))).Append(',').Append(b.Book).Append(',').Append(b.Chapter).Append(',').Append(b.Verse).Append(",,").Append(b.Created.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append("\r\n");
        return sb.ToString();
    }

    static string SafeRef(Func<string> f) { try { return f(); } catch { return ""; } }

    static string RemindersIcs(RemindersData d)
    {
        var w = IcsWriter.Begin("Reminders", null);
        foreach (var r in d.Items)
            IcsWriter.Todo(w, new IcsTodo
            {
                Uid = r.Id, Title = r.Title, Notes = r.Notes, Url = r.Url, Due = r.Due, DueHasTime = r.HasTime, Completed = r.Completed,
                CompletedUtc = r.CompletedAt?.ToUniversalTime(), Priority = ReminderLogic.ToIcs(r.Priority), RRule = r.RRule,
                ParentUid = r.ParentId, Category = d.Lists.FirstOrDefault(l => l.Id == r.ListId)?.Name, Flagged = r.Flagged,
            });
        return IcsWriter.End(w);
    }

    /// <summary>Every reminder as a spreadsheet row, by list (in the app's order), subtasks naming their parent.</summary>
    public static string RemindersCsv(RemindersData d)
    {
        var sb = new StringBuilder("List,Title,Notes,Due,Time,Priority,Flagged,Completed,Completed on,Repeats,Link,Subtask of\r\n");
        var lists = d.Lists.Select((l, i) => (l, i)).ToDictionary(x => x.l.Id, x => (x.l.Name, x.i));
        var titles = d.Items.GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.First().Title);
        foreach (var r in d.Items.OrderBy(r => lists.TryGetValue(r.ListId, out var l) ? l.i : int.MaxValue).ThenBy(r => r.Completed).ThenBy(r => r.Order))
        {
            var list = lists.TryGetValue(r.ListId, out var li) ? li.Name : "";
            sb.Append(Csv(list)).Append(',').Append(Csv(r.Title)).Append(',').Append(Csv(r.Notes)).Append(',')
              .Append(r.Due?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append(',')
              .Append(r.Due is { } due && r.HasTime ? due.ToString("HH:mm", CultureInfo.InvariantCulture) : "").Append(',')
              .Append(r.Priority == ReminderPriority.None ? "" : r.Priority.ToString()).Append(',')
              .Append(r.Flagged ? "Yes" : "").Append(',').Append(r.Completed ? "Yes" : "").Append(',')
              .Append(r.CompletedAt?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append(',')
              .Append(Csv(r.RRule)).Append(',').Append(Csv(r.Url)).Append(',')
              .Append(Csv(r.ParentId is { } p && titles.TryGetValue(p, out var pt) ? pt : "")).Append("\r\n");
        }
        return sb.ToString();
    }

    /// <summary>Saved places as KML 2.2 (Google Earth, Google My Maps, most GPS apps): a placemark each, with the address and notes.</summary>
    public static string PlacesKml(IEnumerable<SavedPlace> places, IReadOnlyList<PlaceList>? lists = null)
    {
        XNamespace k = "http://www.opengis.net/kml/2.2";
        var doc = new XElement(k + "Document", new XElement(k + "name", "Arctolite Maps"));
        foreach (var p in places)
        {
            var pm = new XElement(k + "Placemark", new XElement(k + "name", string.IsNullOrWhiteSpace(p.Name) ? p.RouteText : p.Name));
            var desc = new List<string>();
            if (p.Kind != PlaceKind.Place) desc.Add(p.Kind.ToString());
            if (p.Notes.Trim().Length > 0) desc.Add(p.Notes.Trim());
            var inLists = ListNames(p, lists);
            if (inLists.Length > 0) desc.Add("Lists: " + inLists);
            if (desc.Count > 0) pm.Add(new XElement(k + "description", string.Join("\n", desc)));
            if (p.Query.Trim().Length > 0) pm.Add(new XElement(k + "address", p.Query.Trim()));
            if (p.HasPoint) pm.Add(new XElement(k + "Point", new XElement(k + "coordinates", $"{Num(p.Longitude!.Value)},{Num(p.Latitude!.Value)},0")));
            doc.Add(pm);
        }
        var x = new XDocument(new XDeclaration("1.0", "UTF-8", null), new XElement(k + "kml", doc));
        using var w = new Utf8Writer();
        x.Save(w);
        return w.ToString();
    }

    sealed class Utf8Writer : StringWriter { public override Encoding Encoding => new UTF8Encoding(false); }

    /// <summary>Saved places as a spreadsheet: name, kind, address, coordinates, notes, lists, when added and a map link.</summary>
    public static string PlacesCsv(IEnumerable<SavedPlace> places, IReadOnlyList<PlaceList>? lists = null)
    {
        var sb = new StringBuilder("Name,Kind,Address,Latitude,Longitude,Notes,Lists,Added,Map link\r\n");
        foreach (var p in places)
            sb.Append(Csv(p.Name)).Append(',').Append(p.Kind).Append(',').Append(Csv(p.Query.Trim())).Append(',')
              .Append(p.HasPoint ? Num(p.Latitude!.Value) : "").Append(',').Append(p.HasPoint ? Num(p.Longitude!.Value) : "").Append(',')
              .Append(Csv(p.Notes.Trim())).Append(',').Append(Csv(ListNames(p, lists))).Append(',')
              .Append(p.Added.Year > 1 ? p.Added.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "").Append(',').Append(Csv(p.Url)).Append("\r\n");
        return sb.ToString();
    }

    static string ListNames(SavedPlace p, IReadOnlyList<PlaceList>? lists) =>
        lists is null ? "" : string.Join("; ", p.ListIds.Select(id => lists.FirstOrDefault(l => l.Id == id)?.Name).Where(n => !string.IsNullOrWhiteSpace(n)));

    static string PodcastBookmarks(BookmarkList marks)
    {
        var sb = new StringBuilder("# Podcast bookmarks\n");
        foreach (var show in marks.Items.GroupBy(b => string.IsNullOrWhiteSpace(b.ShowTitle) ? "Podcast" : b.ShowTitle).OrderBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase))
        {
            sb.Append("\n## ").Append(show.Key).Append('\n');
            foreach (var b in show.OrderBy(b => b.EpisodeTitle).ThenBy(b => b.Position))
            {
                var t = TimeSpan.FromSeconds(Math.Max(0, b.Position));
                sb.Append("\n- ").Append(string.IsNullOrWhiteSpace(b.EpisodeTitle) ? "Episode" : b.EpisodeTitle).Append(" at ")
                  .Append(t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture) : t.ToString(@"m\:ss", CultureInfo.InvariantCulture));
                if (!string.IsNullOrWhiteSpace(b.Note)) sb.Append(": ").Append(b.Note!.Trim().Replace("\n", " "));
            }
            sb.Append('\n');
        }
        return sb.ToString();
    }

    // ───────── files ─────────

    /// <summary>A name safe for a file in the zip on Windows (no \ / : * ? " &lt; &gt; |, no trailing dots, not CON …), at most 80 characters.</summary>
    public static string SafeName(string? name)
    {
        var s = new string((name ?? "").Select(c => c < 32 || "\\/:*?\"<>|".Contains(c) ? '_' : c).ToArray()).Trim().TrimEnd('.', ' ');
        if (s.Length > 80) s = s[..80].TrimEnd('.', ' ');
        if (s.Length == 0 || s.Trim('_').Length == 0) s = "Untitled";
        var stem = s.Split('.')[0].ToUpperInvariant();
        if (stem is "CON" or "PRN" or "AUX" or "NUL" || stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && char.IsDigit(stem[3])) s = "_" + s;
        return s;
    }

    /// <summary>The path, or "name (2).ext" when the zip already has one by that name (case-insensitive, like Windows).</summary>
    static string Unique(HashSet<string> used, string path)
    {
        path = path.Replace('\\', '/');
        if (used.Add(path)) return path;
        var dir = path.Contains('/') ? path[..(path.LastIndexOf('/') + 1)] : "";
        var file = path[dir.Length..];
        var ext = Path.GetExtension(file);
        var stem = file[..^ext.Length];
        for (int i = 2; ; i++)
        {
            var p = $"{dir}{stem} ({i}){ext}";
            if (used.Add(p)) return p;
        }
    }

    static long Size(string file) { try { return new FileInfo(file).Length; } catch { return 4096; } }

    static readonly string[] AudioExt = { ".m4a", ".wav", ".mp3", ".aac", ".ogg", ".opus", ".flac", ".wma", ".webm" };
    static bool IsAudio(string f) => AudioExt.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase);

    static readonly string[] PictureExt = { ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".tif", ".tiff", ".webp", ".heic", ".heif", ".avif", ".jxr", ".dng", ".cr2", ".cr3", ".nef", ".arw", ".orf", ".rw2" };
    static bool IsPicture(string f) => PictureExt.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase);

    /// <summary>Files in a folder (optionally below it), never following links or junctions out of it. Missing folder: none.</summary>
    static IEnumerable<string> SafeFiles(string dir, string pattern, bool recursive, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) yield break;
        var stack = new Stack<string>();
        stack.Push(dir);
        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var d = stack.Pop();
            string[] files = Array.Empty<string>(), dirs = Array.Empty<string>();
            try
            {
                files = Directory.GetFiles(d, pattern).Where(f => !f.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToArray();
                if (recursive) dirs = Directory.GetDirectories(d).Where(x => !new DirectoryInfo(x).Attributes.HasFlag(FileAttributes.ReparsePoint)).ToArray();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            foreach (var f in files) yield return f;
            foreach (var x in dirs.Reverse()) stack.Push(x);
        }
    }

    /// <summary>Files under Pictures matching <paramref name="pattern"/>, at most <see cref="MaxPictureDepth"/> folders down, skipping links and system folders.</summary>
    static IEnumerable<string> PicturesWalk(string pictures, string pattern, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(pictures) || !Directory.Exists(pictures)) yield break;
        var stack = new Stack<(string Dir, int Depth)>();
        stack.Push((pictures, 0));
        var options = new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System, IgnoreInaccessible = true, RecurseSubdirectories = false };
        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var (d, depth) = stack.Pop();
            string[] files = Array.Empty<string>(), dirs = Array.Empty<string>();
            try
            {
                files = Directory.GetFiles(d, pattern, options);
                if (depth < MaxPictureDepth) dirs = Directory.GetDirectories(d, "*", options);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            foreach (var f in files.OrderBy(f => f, StringComparer.OrdinalIgnoreCase)) yield return f;
            foreach (var x in dirs.OrderByDescending(x => x, StringComparer.OrdinalIgnoreCase)) stack.Push((x, depth + 1));
        }
    }

    /// <summary>Photos' edit recipes saved beside photos under Pictures ("photo.jpg.arctolite-edit.json").</summary>
    static IEnumerable<string> Sidecars(string pictures, CancellationToken ct) => PicturesWalk(pictures, "*" + EditSidecar.Suffix, ct);

    /// <summary>Pictures under Pictures (to match edits Arctolite kept in its own folder to their photos).</summary>
    static IEnumerable<string> PictureFiles(string pictures, CancellationToken ct) => PicturesWalk(pictures, "*", ct).Where(IsPicture);

    /// <summary>Reads a file another process may have open for writing (the app saving as we read).</summary>
    static string ReadShared(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var r = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return r.ReadToEnd();
    }
}
