using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Arctolite.Core.Apps.Bible;
using Arctolite.Core.Apps.Calendar;
using Arctolite.Core.Apps.Maps;
using Arctolite.Core.Apps.Memos;
using Arctolite.Core.Apps.News;
using Arctolite.Core.Apps.Photos;
using Arctolite.Core.Apps.Podcasts;
using Arctolite.Core.Apps.Reminders;
using Arctolite.Core.Install;

namespace Arctolite.Tests;

/// <summary>
/// "Export my data" (Uninstall, Reset everything, Settings › Backup): the plan finds each app's content where the
/// apps keep it, the zip has everyday formats (txt, png, pdf, jpg, ics, csv, opml, geojson, kml, html) plus a README
/// and manifest, Markdown and Arctolite's own files only as options, and caches, models, passwords, subscription
/// secrets and browser history never go in. Locked notes stay encrypted.
/// </summary>
public sealed class DataExportTests : IDisposable
{
    readonly string _root = Path.Combine(Path.GetTempPath(), "arctolite-export-test-" + Guid.NewGuid().ToString("N")[..8]);
    readonly ExportRoots _r;
    static readonly JsonSerializerOptions J = new() { WriteIndented = true };

    public DataExportTests()
    {
        _r = new ExportRoots(P("Local", "ArctoliteLaunch"), P("Local", "Arctolite"), P("Documents"), P("Pictures"));
        Directory.CreateDirectory(_r.LauncherData);
        Directory.CreateDirectory(_r.AppsData);
    }

    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    string P(params string[] parts) => Path.Combine(new[] { _root }.Concat(parts).ToArray());

    static string Put(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    string App(params string[] parts) => Path.Combine(new[] { _r.AppsData }.Concat(parts).ToArray());

    void Everything()
    {
        // Notes
        Put(App("Notes", "Notes", "Shopping.md"), "# Shopping\nmilk");
        Put(App("Notes", "Notes", "Diary.mdlock"), "ENCRYPTED-BLOB");
        Put(App("Notes", "vault.json"), "{\"Version\":1}");
        Put(App("Notes", "History", "abc123", "20261201T101010000.txt"), "old text");
        Put(App("Notes", "Buffers", "tab1.txt"), "unsaved buffer"); // hot-exit buffers: not exported
        Put(App("Notes", "settings.json"), "{}");
        // Voice Memos: one in a custom folder with a transcript, one deleted, one the list doesn't know.
        var rec = P("Recordings");
        Put(App("Memos", "settings.json"), JsonSerializer.Serialize(new { Folder = rec }));
        Put(Path.Combine(rec, "a.m4a"), "AUDIO-A");
        Put(Path.Combine(rec, "gone.m4a"), "AUDIO-GONE");
        Put(Path.Combine(rec, "loose.wav"), "AUDIO-LOOSE");
        var data = new MemoData();
        data.Memos.Add(new Memo { Id = "m1", File = "a.m4a", Title = "Idea: new song?" });
        data.Memos.Add(new Memo { Id = "m2", File = "gone.m4a", Title = "Deleted", Deleted = DateTimeOffset.Now });
        Put(App("Memos", "memos.json"), JsonSerializer.Serialize(data, J));
        Put(App("Memos", "Transcripts", "m1.json"), JsonSerializer.Serialize(new MemoTranscript { Words = { new TranscriptWord { Word = "hello" }, new TranscriptWord { Word = "world" } } }));
        Put(App("Memos", "cache", "enhanced.wav"), "CACHE");
        // Whiteboard
        using (var zfs = File.Create(Put(App("Whiteboard", "Boards", "20261201-board.arcboard"), "")))
        using (var bz = new ZipArchive(zfs, ZipArchiveMode.Create))
        {
            using var w = new StreamWriter(bz.CreateEntry("board.json").Open());
            w.Write("{\"Version\":2,\"Name\":\"Trip plan\",\"Items\":[]}");
        }
        // Reader
        Put(App("Reader", "books.json"), """{"Books":[{"Title":"Dune","Author":"Frank Herbert","Path":"C:\\Books\\dune.epub","Progress":0.5,"Added":"2026-01-02T00:00:00","Annotations":[{"Quote":"Fear is the mind-killer.","Note":"Litany","Page":3},{"Quote":"gone","Deleted":true}]},{"Title":"=cmd|' /C calc'!A0","Author":"x","Path":"y"}]}""");
        Put(App("Reader", "Covers", "c.jpg"), "COVER"); // cache
        // Bible
        var lib = new BibleLibrary();
        lib.Highlights.Add(new Highlight { Book = 43, Chapter = 3, Verse = 16 });
        lib.Notes.Add(new VerseNote { Book = 1, Chapter = 1, Verse = 1, Text = "In the beginning" });
        Put(App("Bible", "library.json"), JsonSerializer.Serialize(lib, J));
        Put(App("Bible", "texts", "user-nkjv.bible.db"), "IMPORTED");
        Put(App("Bible", "texts", "kjv.bible.db"), "CATALOGUE"); // downloaded: not exported
        // Calendar: one local calendar with an event, one subscription with a secret address.
        var cal = new CalendarData();
        cal.Calendars.Add(new CalendarInfo { Id = "home", Name = "Home/Family", Kind = CalendarKind.Local });
        cal.Calendars.Add(new CalendarInfo { Id = "sub", Name = "Work", Kind = CalendarKind.Subscription, Url = "https://outlook.office365.com/owa/calendar/SECRET-TOKEN/calendar.ics" });
        cal.Events.Add(new CalEvent { CalendarId = "home", Title = "Dentist", Start = new DateTime(2026, 12, 10, 9, 0, 0), End = new DateTime(2026, 12, 10, 10, 0, 0) });
        cal.Events.Add(new CalEvent { CalendarId = "sub", Title = "Standup" });
        Put(App("Calendar", "calendars.json"), JsonSerializer.Serialize(cal, J));
        Put(App("Calendar", "subscriptions", "sub.ics"), "BEGIN:VCALENDAR");
        // Reminders
        var rem = new RemindersData();
        rem.Lists.Add(new ReminderList { Id = "l1", Name = "Shopping" });
        rem.Items.Add(new Reminder { Id = "r1", ListId = "l1", Title = "Eggs", Order = 1 });
        rem.Items.Add(new Reminder { Id = "r2", ListId = "l1", Title = "Milk", Order = 2, Due = new DateTime(2026, 12, 9, 8, 30, 0), HasTime = true, Priority = ReminderPriority.High, Flagged = true, ParentId = "r1" });
        Put(App("Reminders", "reminders.json"), JsonSerializer.Serialize(rem, J));
        // Photos: one recipe kept by Arctolite, one beside a photo in Pictures (hidden, in a sub-folder).
        Put(Path.Combine(_r.LauncherData, "PhotoEdits", "abcdef.json"), "{\"Exposure\":0.3}"); // its photo is gone
        var kept = Put(P("Pictures", "Card", "kept.jpg"), "JPEG");
        Put(EditSidecar.FallbackPath(kept, Path.Combine(_r.LauncherData, "PhotoEdits")), "{\"Exposure\":1}");
        var side = Put(P("Pictures", "Holiday", "beach.jpg.arctolite-edit.json"), "{\"Crop\":1}");
        File.SetAttributes(side, FileAttributes.Hidden);
        Put(P("Pictures", "Holiday", "beach.jpg"), "JPEG"); // the photo itself: not exported
        // Maps
        var place = new SavedPlace { Id = "p1", Name = "Grandma's", Latitude = 51.5, Longitude = -0.1, ListIds = { "fam" } };
        Put(App("Maps", "maps.json"), JsonSerializer.Serialize(new { Look = 0, Library = new MapsLibrary { Places = { place }, Lists = { new PlaceList { Id = "fam", Name = "Family" } } } }, J));
        Put(App("Maps", "Photos", "p1", "porch.jpg"), "PORCH");
        Put(App("Maps", "Offline", "tiles.mbtiles"), "TILES"); // offline maps: not exported
        // Podcasts
        Put(App("Podcasts", "shows.json"), JsonSerializer.Serialize(new List<Podcast> { new() { FeedUrl = "https://feeds.example.com/show.xml", Title = "The Show" } }, J));
        var marks = new BookmarkList();
        marks.Items.Add(new Arctolite.Core.Apps.Podcasts.Bookmark { ShowTitle = "The Show", EpisodeTitle = "Ep 1", Position = 125, Note = "great bit" });
        Put(App("Podcasts", "bookmarks.json"), JsonSerializer.Serialize(marks, J));
        Put(App("Podcasts", "Downloads", "ep1.mp3"), "EPISODE"); // downloaded episodes: not exported
        // News
        Put(App("News", "subscriptions.json"), JsonSerializer.Serialize(new List<Subscription> { new() { Url = "https://example.com/feed", Title = "Example", Folder = "Tech" } }, J));
        Put(App("News", "articles", "x.json"), "[]");
        // Browser: bookmarks yes, history no.
        Put(Path.Combine(_r.LauncherData, "Browser", "data.json"), """{"Bookmarks":[{"Title":"A & B <site>","Url":"https://a.example/?q=1&r=2","When":"2026-05-01T10:00:00"},{"Title":"bad","Url":"javascript:alert(1)","When":"2026-05-01T10:00:00"}],"History":[{"Title":"Secret history","Url":"https://private.example/","When":"2026-05-01T10:00:00"}]}""");
        // Things never exported
        Put(App("AI", "models", "model.gguf"), "MODEL");
        Put(App("Translate", "models", "en-de.bin"), "MODEL");
        Put(App("Mail", "Secrets", "account.bin"), "PASSWORD");
        Put(Path.Combine(_r.LauncherData, "Voices", "voice.onnx"), "VOICE");
    }

    /// <summary>Stands in for the app's WPF drawing: fixed bytes, or nothing (a board or photo that can't be drawn).</summary>
    sealed class FakeRenderer(bool works = true) : IExportRenderer
    {
        public List<string> Boards { get; } = new();
        public List<(string Photo, string Recipe)> Photos { get; } = new();
        public BoardPictures? RenderBoard(string boardFile, CancellationToken ct) { Boards.Add(boardFile); return works ? new BoardPictures(Encoding.UTF8.GetBytes("PNG-PIXELS"), Encoding.UTF8.GetBytes("%PDF-PAGES")) : null; }
        public byte[]? RenderEditedPhoto(string photo, string recipeFile, CancellationToken ct) { Photos.Add((photo, recipeFile)); return works ? Encoding.UTF8.GetBytes("EDITED-PIXELS") : null; }
    }

    static Dictionary<string, string> Unzip(MemoryStream ms)
    {
        ms.Position = 0;
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
        return zip.Entries.ToDictionary(e => e.FullName, e => { using var r = new StreamReader(e.Open(), Encoding.UTF8); return r.ReadToEnd(); });
    }

    (ExportPlan Plan, Dictionary<string, string> Zip) Export(ExportOptions? options = null, IExportRenderer? renderer = null)
    {
        var plan = DataExport.Plan(_r, options, renderer ?? new FakeRenderer());
        using var ms = new MemoryStream();
        DataExport.Write(plan, ms, new DateTime(2026, 12, 7, 12, 0, 0), "3.9.0");
        return (plan, Unzip(ms));
    }

    [Fact]
    public void Exports_each_apps_content_in_everyday_formats()
    {
        Everything();
        var (plan, z) = Export();

        Assert.Equal("Shopping\n========\nmilk\n", z["Notes/Notes/Shopping.txt"]);
        Assert.Equal("old text", z["Notes/Version history/abc123/20261201T101010000.txt"]);
        Assert.Equal("AUDIO-A", z["Voice Memos/Recordings/Idea_ new song_.m4a"]);
        Assert.Equal("AUDIO-LOOSE", z["Voice Memos/Recordings/loose.wav"]);
        Assert.Contains("Hello world", z["Voice Memos/Transcripts/Idea_ new song_.txt"]);
        Assert.Equal("PNG-PIXELS", z["Whiteboard/Trip plan.png"]); // named by the board's own name
        Assert.Equal("%PDF-PAGES", z["Whiteboard/Trip plan.pdf"]);
        Assert.Contains("Dune,Frank Herbert", z["Reader/Library.csv"]);
        Assert.Contains("\"'=cmd", z["Reader/Library.csv"]); // a formula-looking title is quoted as text
        var highlights = z["Reader/Highlights and notes.txt"];
        Assert.Contains("“Fear is the mind-killer.”", highlights);
        Assert.Contains("Note: Litany", highlights);
        Assert.Contains("Page 4", highlights);
        Assert.DoesNotContain("gone", highlights);
        Assert.Contains("In the beginning", z["Bible/Notes.txt"]);
        Assert.DoesNotContain("# Bible notes", z["Bible/Notes.txt"]);
        Assert.StartsWith("Kind,Reference", z["Bible/Highlights and bookmarks.csv"]);
        var ics = z["Calendar/Home_Family.ics"];
        Assert.Contains("BEGIN:VEVENT", ics);
        Assert.Contains("SUMMARY:Dentist", ics);
        Assert.Contains("BEGIN:VTODO", z["Reminders/Reminders.ics"]);
        Assert.Contains("CATEGORIES:Shopping", z["Reminders/Reminders.ics"]);
        Assert.Contains("Shopping,Eggs", z["Reminders/Reminders.csv"]);
        Assert.Contains("Shopping,Milk,,2026-12-09,08:30,High,Yes,,,,,Eggs", z["Reminders/Reminders.csv"]);
        Assert.Equal("EDITED-PIXELS", z["Photos/Edited photos/Holiday/beach (edited).jpg"]);
        Assert.Equal("EDITED-PIXELS", z["Photos/Edited photos/Card/kept (edited).jpg"]); // a recipe kept by Arctolite, matched by its hash
        var geo = JsonDocument.Parse(z["Maps/Saved places.geojson"]).RootElement;
        Assert.Equal("FeatureCollection", geo.GetProperty("type").GetString());
        var kml = XDocument.Parse(z["Maps/Saved places.kml"]);
        XNamespace k = "http://www.opengis.net/kml/2.2";
        Assert.Equal("Grandma's", kml.Descendants(k + "Placemark").Single().Element(k + "name")!.Value);
        Assert.Equal("-0.1,51.5,0", kml.Descendants(k + "coordinates").Single().Value);
        Assert.Contains("Lists: Family", kml.Descendants(k + "description").Single().Value);
        Assert.Contains("Grandma's,Place,,51.5,-0.1,,Family,", z["Maps/Saved places.csv"]);
        Assert.Equal("PORCH", z["Maps/Place photos/Grandma's/porch.jpg"]);
        var opml = XDocument.Parse(z["Podcasts/Subscriptions.opml"]);
        Assert.Contains(opml.Descendants("outline"), o => (string?)o.Attribute("xmlUrl") == "https://feeds.example.com/show.xml");
        Assert.Contains("• Ep 1 at 2:05: great bit", z["Podcasts/Bookmarks.txt"]);
        Assert.Contains(XDocument.Parse(z["News/Feeds.opml"]).Descendants("outline"), o => (string?)o.Attribute("xmlUrl") == "https://example.com/feed");
        var html = z["Browser/Bookmarks.html"];
        Assert.StartsWith("<!DOCTYPE NETSCAPE-Bookmark-file-1>", html);
        Assert.Contains("HREF=\"https://a.example/?q=1&amp;r=2\"", html);
        Assert.Contains("A &amp; B &lt;site&gt;", html);
        Assert.DoesNotContain("javascript:", html);

        Assert.True(z.ContainsKey("README.txt"));
        var manifest = JsonDocument.Parse(z["manifest.json"]).RootElement;
        Assert.Equal("Arctolite data export 2", manifest.GetProperty("Format").GetString());
        Assert.False(manifest.GetProperty("Options").GetProperty("AlsoOwnFiles").GetBoolean());
        Assert.Equal(plan.Included.Count, manifest.GetProperty("Files").GetArrayLength());
        Assert.All(manifest.GetProperty("Files").EnumerateArray(), f => Assert.Equal("Readable", f.GetProperty("Kind").GetString()));
        Assert.Equal(DataExport.AppOrder, plan.Summary().Select(s => s.App).ToArray()); // every app has something
    }

    [Fact]
    public void By_default_only_widely_readable_formats_go_in()
    {
        Everything();
        var (_, z) = Export();
        var allowed = new[] { ".txt", ".m4a", ".wav", ".png", ".pdf", ".jpg", ".csv", ".ics", ".geojson", ".kml", ".opml", ".html" };
        var odd = z.Keys.Where(k => k is not ("README.txt" or "manifest.json") && !k.StartsWith("Notes/Locked notes (still encrypted)/") && !allowed.Contains(Path.GetExtension(k)))
            .ToList();
        Assert.True(odd.Count == 0, "not an everyday format: " + string.Join(", ", odd));
        Assert.DoesNotContain(z.Keys, k => k.StartsWith(DataExport.OwnFolder + "/"));
        Assert.Contains("aren't included", z["README.txt"]); // says how to get Arctolite's own files
    }

    [Fact]
    public void Markdown_and_arctolites_own_files_are_options()
    {
        Everything();
        var (plan, z) = Export(new ExportOptions(AlsoMarkdown: true, AlsoOwnFiles: true));
        Assert.Equal("# Shopping\nmilk", z["Notes/Notes (Markdown)/Shopping.md"]);
        Assert.Contains("> Fear is the mind-killer.", z["Reader/Highlights and notes.md"]);
        Assert.Contains("# Bible notes", z["Bible/Notes.md"]);
        Assert.Contains("- Ep 1 at 2:05", z["Podcasts/Bookmarks.md"]);
        Assert.StartsWith("PK", z["Arctolite files/Whiteboard/Boards/20261201-board.arcboard"]); // the board file itself (a zip)
        Assert.Equal("# Shopping\nmilk", z["Arctolite files/Notes/Notes/Shopping.md"]);
        Assert.True(z.ContainsKey("Arctolite files/Voice Memos/memos.json"));
        Assert.True(z.ContainsKey("Arctolite files/Voice Memos/Transcripts/m1.json"));
        Assert.True(z.ContainsKey("Arctolite files/Reader/books.json"));
        Assert.True(z.ContainsKey("Arctolite files/Bible/library.json"));
        Assert.Equal("IMPORTED", z["Arctolite files/Bible/Imported Bibles/user-nkjv.bible.db"]);
        Assert.Contains("\"Arctolite Reminders 1\"", z["Arctolite files/Reminders/Arctolite Reminders backup.json"]);
        Assert.Equal("{\"Crop\":1}", z["Arctolite files/Photos/Edits beside photos/Holiday/beach.jpg.arctolite-edit.json"]);
        Assert.True(z.ContainsKey("Arctolite files/Maps/maps.json"));
        Assert.True(z.ContainsKey("Arctolite files/Podcasts/bookmarks.json"));
        Assert.Equal("PNG-PIXELS", z["Whiteboard/Trip plan.png"]); // the everyday files are still there
        var manifest = JsonDocument.Parse(z["manifest.json"]).RootElement;
        Assert.Contains(manifest.GetProperty("Files").EnumerateArray(), f => f.GetProperty("Kind").GetString() == "Arctolite");
        Assert.Contains(manifest.GetProperty("Files").EnumerateArray(), f => f.GetProperty("Kind").GetString() == "Markdown");
        Assert.Contains("Arctolite files (", z["README.txt"]);

        // The same plan, options changed afterwards (the sheet's switches): nothing is read again.
        plan.Options = ExportOptions.Default;
        Assert.DoesNotContain(plan.Included, e => e.Part != ExportPart.Readable);
        Assert.True(plan.Entries.Count > plan.Included.Count);
    }

    [Fact]
    public void A_board_or_photo_that_cant_be_drawn_goes_in_as_its_arctolite_file()
    {
        Everything();
        var renderer = new FakeRenderer(works: false);
        var (_, z) = Export(renderer: renderer);
        Assert.Single(renderer.Boards); // drawn once for its PNG and PDF
        Assert.False(z.ContainsKey("Whiteboard/Trip plan.png"));
        Assert.True(z.ContainsKey("Arctolite files/Whiteboard/Boards/20261201-board.arcboard"));
        Assert.Equal("{\"Crop\":1}", z["Arctolite files/Photos/Edits beside photos/Holiday/beach.jpg.arctolite-edit.json"]);
        Assert.Contains("Whiteboard/Trip plan.pdf: couldn't be drawn; its Arctolite file is included instead", z["README.txt"]);

        // With Arctolite's own files on, it isn't put in twice.
        var (_, z2) = Export(new ExportOptions(AlsoOwnFiles: true), new FakeRenderer(works: false));
        Assert.Single(z2.Keys, k => k.EndsWith(".arcboard"));
        Assert.Contains("its Arctolite file is in Arctolite files/Whiteboard/Boards/20261201-board.arcboard", z2["README.txt"]);
    }

    [Fact]
    public void Photo_edits_are_drawn_from_the_photo_and_its_recipe()
    {
        Everything();
        var renderer = new FakeRenderer();
        var plan = DataExport.Plan(_r, null, renderer);
        using var ms = new MemoryStream();
        DataExport.Write(plan, ms, DateTime.Now, "3.12.0");
        Assert.Contains(renderer.Photos, p => p.Photo == P("Pictures", "Holiday", "beach.jpg") && p.Recipe.EndsWith("beach.jpg.arctolite-edit.json"));
        Assert.Contains(renderer.Photos, p => p.Photo == P("Pictures", "Card", "kept.jpg"));
        Assert.Equal(1, plan.UnmatchedPhotoEdits); // the recipe whose photo is gone
        Assert.Contains("couldn't be matched", Unzip(ms)["README.txt"]);
    }

    [Theory]
    [InlineData("# Title\nText", "Title\n=====\nText\n")]
    [InlineData("## Sub\n### Small", "Sub\n---\nSmall\n")]
    [InlineData("- [ ] milk\n- [x] eggs\n* bread", "[ ] milk\n[x] eggs\n• bread\n")]
    [InlineData("  - nested", "  • nested\n")]
    [InlineData("**bold** and *it* and ~~old~~ and `code`", "bold and it and old and code\n")]
    [InlineData("see [the site](https://x.example/a) now", "see the site (https://x.example/a) now\n")]
    [InlineData("[https://x.example](https://x.example)", "https://x.example\n")]
    [InlineData("```\n**raw** # kept\n```", "**raw** # kept\n")]
    [InlineData("> quoted *line*", "> quoted line\n")]
    [InlineData("---", "------------------------\n")]
    [InlineData("plain line\r\nnext", "plain line\nnext\n")]
    public void Markdown_becomes_plain_text(string md, string text) => Assert.Equal(text, DataExport.MarkdownToText(md));

    [Fact]
    public void Never_exports_caches_models_passwords_history_or_secrets()
    {
        Everything();
        var (_, z) = Export();
        var all = string.Join("\n", z.Keys) + "\n" + string.Join("\n", z.Where(kv => kv.Key != "README.txt").Select(kv => kv.Value));
        foreach (var bad in new[] { "MODEL", "PASSWORD", "VOICE", "CACHE", "COVER", "TILES", "EPISODE", "CATALOGUE", "unsaved buffer", "Secret history", "private.example", "SECRET-TOKEN", "Standup", "AUDIO-GONE", "JPEG" })
            Assert.False(all.Contains(bad), "exported: " + bad);
        Assert.DoesNotContain(z.Keys, k => k.Contains("settings.json") || k.Contains("Buffers") || k.Contains("subscriptions/"));
    }

    [Fact]
    public void Locked_notes_go_in_encrypted_with_their_vault_and_the_readme_says_so()
    {
        Everything();
        var (plan, z) = Export();
        Assert.Equal(1, plan.LockedNotes);
        Assert.Equal("ENCRYPTED-BLOB", z["Notes/Locked notes (still encrypted)/Diary.mdlock"]);
        Assert.True(z.ContainsKey("Notes/Locked notes (still encrypted)/vault.json"));
        var readme = z["README.txt"];
        Assert.Contains("still encrypted", readme);
        Assert.Contains("Not included", readme);
        Assert.Contains("Passwords", readme);
        Assert.Contains("\r\n", readme); // Notepad-friendly line ends
    }

    [Fact]
    public void Nothing_stored_yet_still_makes_a_readme()
    {
        var plan = DataExport.Plan(_r);
        Assert.True(plan.IsEmpty);
        using var ms = new MemoryStream();
        DataExport.Write(plan, ms, DateTime.Now, "3.9.0");
        ms.Position = 0;
        using var zip = new ZipArchive(ms);
        Assert.Equal(new[] { "README.txt", "manifest.json" }, zip.Entries.Select(e => e.FullName).ToArray());
    }

    [Fact]
    public void Cancelling_stops_the_export()
    {
        Everything();
        var plan = DataExport.Plan(_r);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        using var ms = new MemoryStream();
        Assert.ThrowsAny<OperationCanceledException>(() => DataExport.Write(plan, ms, DateTime.Now, "3.9.0", null, cts.Token));
        Assert.ThrowsAny<OperationCanceledException>(() => DataExport.Plan(_r, cts.Token));
    }

    [Fact]
    public void Progress_reaches_the_end_and_a_damaged_file_is_named_not_fatal()
    {
        Everything();
        Put(App("Calendar", "calendars.json"), "{ not json");
        var plan = DataExport.Plan(_r);
        var seen = new List<ExportProgress>();
        using var ms = new MemoryStream();
        DataExport.Write(plan, ms, DateTime.Now, "3.9.0", new SyncProgress(seen.Add));
        Assert.Equal(plan.Included.Count, seen[^1].Files);
        Assert.Equal(seen[^1].TotalBytes, seen[^1].Bytes);
        ms.Position = 0;
        using var zip = new ZipArchive(ms);
        Assert.NotNull(zip.GetEntry("Calendar/calendars.json")); // copied as it is
        using var r = new StreamReader(zip.GetEntry("README.txt")!.Open());
        Assert.Contains("calendars.json couldn't be read", r.ReadToEnd());
    }

    [Fact]
    public void Default_recordings_folder_is_in_documents()
    {
        Put(P("Documents", "Arctolite Voice Memos", "rec.m4a"), "AUDIO");
        var plan = DataExport.Plan(_r);
        Assert.Contains(plan.Entries, e => e.ZipPath == "Voice Memos/Recordings/rec.m4a");
    }

    [Theory]
    [InlineData("Shopping list", "Shopping list")]
    [InlineData("a/b\\c:d*e?f\"g<h>i|j", "a_b_c_d_e_f_g_h_i_j")]
    [InlineData("CON", "_CON")]
    [InlineData("com1.txt", "_com1.txt")]
    [InlineData("  trailing. ", "trailing")]
    [InlineData("", "Untitled")]
    [InlineData("///", "Untitled")]
    public void Safe_file_names(string name, string expected) => Assert.Equal(expected, DataExport.SafeName(name));

    [Fact]
    public void Same_names_get_numbered()
    {
        var rec = P("Documents", "Arctolite Voice Memos");
        Put(Path.Combine(rec, "a.m4a"), "1");
        Put(Path.Combine(rec, "b.m4a"), "2");
        var data = new MemoData();
        data.Memos.Add(new Memo { Id = "1", File = "a.m4a", Title = "Same" });
        data.Memos.Add(new Memo { Id = "2", File = "b.m4a", Title = "same" });
        Put(App("Memos", "memos.json"), JsonSerializer.Serialize(data));
        var names = DataExport.Plan(_r).Entries.Select(e => e.ZipPath).Where(p => p.StartsWith("Voice Memos/Recordings/")).ToList();
        Assert.Equal(new[] { "Voice Memos/Recordings/Same.m4a", "Voice Memos/Recordings/same (2).m4a" }, names);
    }

    [Fact]
    public void Roots_come_from_the_footprint()
    {
        var installed = new FootprintRoots(@"C:\U\AppData\Local", @"C:\T", @"C:\U\Documents", @"C:\U\Pictures");
        var r = ArctoliteFootprint.ExportRoots(installed);
        Assert.Equal(Path.Combine(@"C:\U\AppData\Local", "ArctoliteLaunch"), r.LauncherData);
        Assert.Equal(Path.Combine(@"C:\U\AppData\Local", "Arctolite"), r.AppsData);
        var portable = installed with { PortableData = @"D:\Arctolite\ArctoliteLaunchData" };
        var p = ArctoliteFootprint.ExportRoots(portable, @"D:\Arctolite\ArctoliteLaunchData\Apps");
        Assert.Equal(@"D:\Arctolite\ArctoliteLaunchData", p.LauncherData);
        Assert.Equal(@"D:\Arctolite\ArctoliteLaunchData\Apps", p.AppsData);
        Assert.Equal("Arctolite data 2026-12-07.zip", DataExport.DefaultFileName(new DateTime(2026, 12, 7)));
    }

    sealed class SyncProgress(Action<ExportProgress> a) : IProgress<ExportProgress> { public void Report(ExportProgress v) => a(v); }
}
