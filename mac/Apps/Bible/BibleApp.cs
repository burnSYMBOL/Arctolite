using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using Arctolite.Core.Apps.Bible;
using Arctolite.Services;
using Arctolite.UI.Apps.Calendar;

namespace Arctolite.UI.Apps.Bible;

/// <summary>Arctolite Bible's settings (settings.json in its data folder).</summary>
public sealed class BibleSettings : IAppLookSettings
{
    public AppLook Look { get; set; } = AppLook.Auto;
    /// <summary>The translation being read ("kjv"); empty until one is downloaded.</summary>
    public string Translation { get; set; } = "";
    /// <summary>The second translation for the side-by-side view.</summary>
    public string Parallel { get; set; } = "";
    public bool ParallelOn { get; set; }
    public int Book { get; set; } = 43;
    public int Chapter { get; set; } = 1;
    public int Tab { get; set; }
    public double FontSize { get; set; } = 21;
    public double LineSpacing { get; set; } = 1.6;
    /// <summary>The typeface: "newyork", "georgia", "charter", "iowan" or "sans" (San Francisco).</summary>
    public string Face { get; set; } = "newyork";
    public bool RedLetters { get; set; } = true;
    public bool VerseNumbers { get; set; } = true;
    /// <summary>One verse per line instead of paragraphs.</summary>
    public bool VersePerLine { get; set; }
    /// <summary>Column view: 0 Auto (two columns in a wide window), or 1, 2 or 3 columns (fewer when they don't fit).</summary>
    public int Columns { get; set; }
    /// <summary>The reading voice per language ("en" → a voice of this Mac); missing = automatic.</summary>
    public Dictionary<string, string> Voices { get; set; } = new();
    public double VoiceRate { get; set; } = 1;
    /// <summary>Carry on into the next chapter when reading aloud reaches the end.</summary>
    public bool KeepReading { get; set; } = true;
    /// <summary>On paper: letters 0 small, 1 medium, 2 large; verse numbers; a line for each verse.</summary>
    public int PrintSize { get; set; } = 1; public bool PrintNumbers { get; set; } = true; public bool PrintLines { get; set; }
    /// <summary>The share card's background (index into the styles).</summary>
    public int CardStyle { get; set; }
    /// <summary>A daily notification with the Verse of the Day at this time (null: off, as it is at first).</summary>
    public TimeOnly? DailyVerse { get; set; }
    /// <summary>macOS holds reminders of ours, so they need taking back when none are wanted any more.</summary>
    public bool RemindersUsed { get; set; }
    /// <summary>There's an ESV key in the Keychain (so it's only asked when it's needed).</summary>
    public bool EsvKeySaved { get; set; }
    /// <summary>The translators' footnotes: a small letter in the text, a click shows it.</summary>
    public bool Footnotes { get; set; } = true;
    /// <summary>The Bible inside the app was written out once (so it stays away when the reader removes it).</summary>
    public bool BuiltInAdded { get; set; }
}

/// <summary>
/// Arctolite Bible: the Bible like bible.com and the YouVersion app. Texts are public-domain translations downloaded
/// on a click (checked by SHA-256 and turned into a local SQLite file with a full-text index); highlights, notes,
/// bookmarks and reading-plan progress live in library.json.
/// </summary>
public static class BibleApp
{
    public static ArctoliteAppInfo Info => ArctoliteApps.Get("bible");

    static readonly SharedFile<BibleSettings> SettingsFile = new(Info, "settings.json");
    static readonly SharedFile<BibleLibrary> LibraryFile = new(Info, "library.json");
    public static BibleSettings Settings => SettingsFile.Value;
    public static BibleLibrary Library => LibraryFile.Value;
    static readonly SharedFile<BibleExtras> ExtrasFile = new(Info, "extras.json");
    /// <summary>Own plans, verses to learn, prayers and the days read.</summary>
    public static BibleExtras Extras => ExtrasFile.Value;
    public static void SaveExtras(bool quietly = false) { ExtrasFile.Save(); if (!quietly) LibraryChanged?.Invoke(); }
    static BibleApp() => BibleDownloader.KeepNotes = true;

    /// <summary>The library (highlights, notes, bookmarks, plans) changed: the window redraws what shows it.</summary>
    public static event Action? LibraryChanged;

    public static void Save() => SettingsFile.Save();
    public static void SaveLibrary() { LibraryFile.Save(); LibraryChanged?.Invoke(); }

    // ───────── highlights, notes, bookmarks and plans in and out ─────────

    /// <summary>Everything the reader made, as a file another Mac (or Arctolite on Windows) can take in.</summary>
    public static byte[] ExportLibrary() { var all = (JsonObject)JsonSerializer.SerializeToNode(Library, AppHost.Json)!; all["Extras"] = JsonSerializer.SerializeToNode(Extras, AppHost.Json); return JsonSerializer.SerializeToUtf8Bytes(all, AppHost.Json); }

    /// <summary>Adds an exported file's own plans, verses to learn and prayers. (Before its plan progress, which names those plans.)</summary>
    static int ImportExtras(byte[] json)
    {
        BibleExtras? x; try { x = JsonNode.Parse(json) is JsonObject o && o["Extras"] is { } e ? e.Deserialize<BibleExtras>(AppHost.Json) : null; } catch (Exception e) when (e is JsonException or NotSupportedException or InvalidOperationException) { return 0; }
        if (x is null) return 0; int n = 0; static bool Real(int b, int c, int v) => b is >= 1 and <= 66 && c >= 1 && c <= BibleBooks.Get(b).Chapters && v is >= 1 and <= 200;
        foreach (var p in x.Plans ?? []) if (p is { Id.Length: > 0, Name.Length: > 0 } && Extras.Plans.All(q => q.Id != p.Id) && BiblePlans.Of(p) is not null) { Extras.Plans.Add(p); n++; }
        foreach (var m in x.Memory ?? []) if (m is not null && Real(m.Book, m.Chapter, m.Verse) && Extras.Memory.All(q => q.Reference != m.Reference)) { Extras.Memory.Add(m); n++; }
        foreach (var p in x.Prayers ?? []) if (p is { Text.Length: > 0 } && Extras.Prayers.All(q => q.Text != p.Text)) { Extras.Prayers.Add(p); n++; }
        foreach (var d in x.Days ?? []) if (!Extras.Days.Contains(d)) Extras.Days.Add(d); SaveExtras(quietly: true); return n;
    }

    /// <summary>
    /// Adds an exported file to what's here, never taking anything away: the newer of two highlights of a verse or of two
    /// versions of a note stays, plans keep every day ticked in either. Returns how much was new or changed.
    /// </summary>
    public static (int Highlights, int Notes, int Bookmarks, int Plans) ImportLibrary(byte[] json)
    {
        BibleLibrary? f; try { using var d = JsonDocument.Parse(json); if (d.RootElement.ValueKind != JsonValueKind.Object || !d.RootElement.EnumerateObject().Any(p => p.Name.ToLowerInvariant() is "highlights" or "notes" or "bookmarks" or "plans")) throw new InvalidDataException("This isn't a file exported from Arctolite Bible."); f = JsonSerializer.Deserialize<BibleLibrary>(json, AppHost.Json); }
        catch (Exception e) when (e is JsonException or NotSupportedException) { throw new InvalidDataException("This isn't a file exported from Arctolite Bible.", e); }
        static bool Real(int b, int c, int v) => b is >= 1 and <= 66 && c is >= 1 and <= 200 && v is >= 1 and <= 999;
        LastExtras = ImportExtras(json); var l = Library; int h = 0, n = 0, m = 0, p = 0; if (f is null) return default;
        foreach (var x in f.Highlights ?? []) { if (!Real(x.Book, x.Chapter, x.Verse) || !Color.TryParse(x.Color, out _)) continue; var old = l.HighlightOf(x.Book, x.Chapter, x.Verse); if (old is not null && (old.Color == x.Color || old.Created >= x.Created)) continue; if (old is not null) l.Highlights.Remove(old); l.Highlights.Add(x); h++; }
        foreach (var x in f.Notes ?? []) { if (!Real(x.Book, x.Chapter, x.Verse) || string.IsNullOrWhiteSpace(x.Text)) continue; x.Quote ??= ""; x.Translation ??= ""; var old = l.Notes.FirstOrDefault(o => o.Id == x.Id || o.Book == x.Book && o.Chapter == x.Chapter && o.Verse == x.Verse && o.Text == x.Text); if (old is not null && (old.Text == x.Text || old.Updated >= x.Updated)) continue; if (old is not null) l.Notes.Remove(old); l.Notes.Add(x); n++; }
        foreach (var x in f.Bookmarks ?? []) { if (!Real(x.Book, x.Chapter, x.Verse) || l.IsBookmarked(x.Book, x.Chapter, x.Verse)) continue; l.Bookmarks.Add(x); m++; }
        foreach (var x in f.Plans ?? []) { if (BiblePlans.Get(x.PlanId ?? "") is not { } plan) continue; x.Done = (x.Done ?? []).Where(d => d >= 1 && d <= plan.Length).Distinct().Order().ToList(); if (l.Plan(plan.Id) is not { } mine) { x.Reminder = null; l.Plans.Add(x); p++; } else { var both = mine.Done.Union(x.Done).Order().ToList(); if (both.Count != mine.Done.Count) { mine.Done = both; p++; } } }
        if (h + n + m + p + LastExtras > 0) SaveLibrary(); return (h, n, m, p);
    }

    /// <summary>How many own plans, verses to learn and prayers the last import brought.</summary>
    internal static int LastExtras { get; private set; }

    // ───────── translations ─────────

    /// <summary>The app's own Bible is being written out (the first start only).</summary>
    public static Task? Preparing { get; private set; }
    /// <summary>Puts the Bible inside the app with the translations: on the first start, or when someone asks for it again.</summary>
    public static Task AddBuiltIn()
    {
        if (Preparing is { } running) return running; return Preparing = Run();
        async Task Run() { try { await Task.Run(() => BuiltIn.Write(TextsDir)); Settings.BuiltInAdded = true; if (BibleCatalog.Get(Settings.Translation) is not { } t || !IsInstalled(t)) Settings.Translation = BuiltIn.Id; Save(); } finally { Preparing = null; } }
    }

    /// <summary>Downloads a text again (an older download has no footnotes). The old one is read until the new one is there.</summary>
    public static async Task Again(BibleTranslation t, IProgress<double>? progress)
    {
        if (t.Id == BuiltIn.Id) await Task.Run(() => BuiltIn.Write(TextsDir)); else await InstallAsync(t, progress); if (Open_.Remove(t.Id, out var old)) old.Dispose();
    }

    public static string TextsDir => Path.Combine(AppHost.DataDir(Info), "texts");
    static string PathOf(BibleTranslation t) => Path.Combine(TextsDir, BibleCatalog.FileName(t));
    public static bool IsInstalled(BibleTranslation t) => File.Exists(PathOf(t));

    /// <summary>The downloaded translations, then the ones the user imported from their own EPUBs.</summary>
    public static List<BibleTranslation> Installed()
    {
        LoadImported();
        return BibleCatalog.All.Concat(BibleUserTranslations.All).Where(IsInstalled).ToList();
    }

    static bool _importedLoaded;

    /// <summary>Registers the user's imported translations (their files in the texts folder) the first time they're needed.</summary>
    public static void LoadImported()
    {
        if (_importedLoaded) return;
        _importedLoaded = true;
        try { BibleUserTranslations.LoadFrom(TextsDir); }
        catch (Exception ex) { Log.Warn("Bible imports: " + ex.Message); }
    }

    static readonly Dictionary<string, BibleText> Open_ = new();

    /// <summary>A downloaded translation's text (opened once and kept), or null.</summary>
    public static BibleText? Text(string? id)
    {
        LoadImported();
        if (string.IsNullOrEmpty(id) || BibleCatalog.Get(id) is not { } t || !IsInstalled(t)) return null;
        if (Open_.TryGetValue(t.Id, out var open)) return open;
        try
        {
            var text = BibleText.Open(PathOf(t));
            _ = text.VerseCount; // a damaged file says so here, not in the middle of a page
            Open_[t.Id] = text;
            return text;
        }
        catch (Exception ex) { Log.Warn($"Bible {t.Id}: " + ex.Message); return null; }
    }

    /// <summary>The translation being read: the chosen one when it's downloaded, else the first downloaded one.</summary>
    public static BibleTranslation? Current
    {
        get
        {
            LoadImported();
            if (BibleCatalog.Get(Settings.Translation) is { } t && IsInstalled(t)) return t;
            return Installed().FirstOrDefault();
        }
    }

    /// <summary>Used only for a download the user clicked. (The off-screen checks put a local file here.)</summary>
    internal static HttpClient Http { get; set; } = MakeHttp();

    static HttpClient MakeHttp()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("ArctoliteBible/1.0");
        return h;
    }

    static readonly Dictionary<string, Task> Installing = new();

    /// <summary>Downloads and installs a translation (a second call while it's running waits for the same download).</summary>
    public static Task InstallAsync(BibleTranslation t, IProgress<double>? progress, CancellationToken ct = default)
    {
        if (Installing.TryGetValue(t.Id, out var running)) return running;
        var task = Run();
        if (!task.IsCompleted) Installing[t.Id] = task;
        return task;

        async Task Run()
        {
            try
            {
                await BibleDownloader.InstallAsync(Http, t, TextsDir, progress, ct);
                if (Settings.Translation.Length == 0 || !IsInstalled(BibleCatalog.Get(Settings.Translation) ?? t)) { Settings.Translation = t.Id; Save(); }
            }
            finally { Installing.Remove(t.Id); }
        }
    }

    public static bool IsInstalling(BibleTranslation t) => Installing.ContainsKey(t.Id);

    /// <summary>Moves a translation's file to the Trash. False when macOS couldn't.</summary>
    public static bool Remove(BibleTranslation t)
    {
        if (Open_.Remove(t.Id, out var open)) open.Dispose();
        var p = PathOf(t);
        if (!Mac.Trash(p)) { if (!MacApp.Headless) return false; File.Delete(p); } // (the checks have no Trash)
        if (t.Imported) BibleUserTranslations.Unregister(t.Id);
        if (Settings.Translation == t.Id) Settings.Translation = Installed().FirstOrDefault()?.Id ?? "";
        if (Settings.Parallel == t.Id) { Settings.Parallel = ""; Settings.ParallelOn = false; }
        Save();
        return true;
    }
}
