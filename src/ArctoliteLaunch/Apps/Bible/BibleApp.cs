using System.IO;
using System.Net.Http;
using System.Windows;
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
    public bool Serif { get; set; } = true;
    public bool RedLetters { get; set; } = true;
    public bool VerseNumbers { get; set; } = true;
    /// <summary>One verse per line instead of paragraphs.</summary>
    public bool VersePerLine { get; set; }
    /// <summary>Column view: 0 Auto (two columns in a wide landscape window), or 1, 2 or 3 columns (fewer when they don't fit).</summary>
    public int Columns { get; set; }
    /// <summary>Before 3.1: one Windows voice id for every language (moved into <see cref="Voices"/> when the voice is next chosen).</summary>
    public string Voice { get; set; } = "";
    /// <summary>The reading voice per language ("en" → "piper:en_US-lessac-medium" or "windows:…"); missing = automatic.</summary>
    public Dictionary<string, string> Voices { get; set; } = new();
    /// <summary>Languages already offered a natural voice (offered once).</summary>
    public List<string> NaturalVoiceOffered { get; set; } = new();
    public double VoiceRate { get; set; } = 1;
    /// <summary>Carry on into the next chapter when reading aloud reaches the end.</summary>
    public bool KeepReading { get; set; } = true;
    /// <summary>The share card's background (index into the styles).</summary>
    public int CardStyle { get; set; }
}

/// <summary>
/// Arctolite Bible: the Bible like bible.com and the YouVersion app. Texts are public-domain translations downloaded
/// on first use (checked by SHA-256 and turned into a local SQLite file with a full-text index); highlights, notes,
/// bookmarks and reading-plan progress live in library.json. Reading-plan reminders are Windows notifications
/// scheduled ahead, so they arrive with the app closed.
/// </summary>
public static class BibleApp
{
    public static ArctoliteAppInfo Info => ArctoliteApps.Get("bible");
    const string ReminderGroup = "plans";

    static readonly SharedFile<BibleSettings> SettingsFile = new(Info, "settings.json");
    static readonly SharedFile<BibleLibrary> LibraryFile = new(Info, "library.json");
    public static BibleSettings Settings => SettingsFile.Value;
    public static BibleLibrary Library => LibraryFile.Value;

    /// <summary>The library (highlights, notes, bookmarks, plans) changed: windows redraw what shows it.</summary>
    public static event Action? LibraryChanged;

    public static void Save() => SettingsFile.Save();

    public static void SaveLibrary()
    {
        LibraryFile.Save();
        LibraryChanged?.Invoke();
    }

    /// <summary>Reads the files again when another process (an older separate copy of the app) changed them.</summary>
    public static bool Reload()
    {
        bool a = SettingsFile.Refresh(), b = LibraryFile.Refresh();
        if (b) LibraryChanged?.Invoke();
        return a || b;
    }

    static readonly List<BibleWindow> Windows = new();

    /// <summary>
    /// Opens a window, or brings one forward. <paramref name="arg"/> may be a notification address
    /// ("arctolite-bible:plan/bible-year", "arctolite-bible:votd") or a reference ("John 3:16").
    /// </summary>
    public static void Open(string? arg)
    {
        Reload();
        LoadImported();
        string? plan = null;
        int? tab = null;
        BibleReference? reference = null;
        if (arg is not null)
        {
            var what = arg.StartsWith(AppNotifier.Scheme(Info) + ":", StringComparison.OrdinalIgnoreCase) ? arg[(arg.IndexOf(':') + 1)..].Trim('/') : arg.Trim();
            if (what.StartsWith("plan/", StringComparison.OrdinalIgnoreCase)) { plan = Uri.UnescapeDataString(what[5..]); tab = 2; }
            else if (what.Equals("votd", StringComparison.OrdinalIgnoreCase) || what.Equals("today", StringComparison.OrdinalIgnoreCase)) tab = 0;
            else if (what.StartsWith("read/", StringComparison.OrdinalIgnoreCase)) reference = BibleReference.Parse(Uri.UnescapeDataString(what[5..]));
            else reference = BibleReference.Parse(what);
        }
        var w = Windows.LastOrDefault();
        if (w is null)
        {
            w = new BibleWindow(tab ?? Settings.Tab);
            Windows.Add(w);
            var me = w;
            w.Closed += (_, _) => { Windows.Remove(me); Speech.StopIf(me); };
            w.Show();
        }
        else if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
        w.Activate();
        if (plan is not null) w.ShowPlan(plan);
        else if (reference is not null) w.GoTo(reference);
        else if (tab is { } t) w.SelectTab(t);
        RescheduleReminders();
    }

    // ───────── translations ─────────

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

    static readonly HttpClient Http = MakeHttp();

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
        Installing[t.Id] = task;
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

    /// <summary>Deletes a downloaded translation's file.</summary>
    public static void Remove(BibleTranslation t)
    {
        if (Open_.Remove(t.Id, out var open)) open.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { File.Delete(PathOf(t)); } catch (Exception ex) { Log.Warn("Bible remove: " + ex.Message); }
        if (t.Imported) BibleUserTranslations.Unregister(t.Id);
        if (Settings.Translation == t.Id) { Settings.Translation = Installed().FirstOrDefault()?.Id ?? ""; }
        if (Settings.Parallel == t.Id) { Settings.Parallel = ""; Settings.ParallelOn = false; }
        Save();
    }

    // ───────── reading-plan reminders ─────────

    /// <summary>Hands Windows the next two weeks of reading-plan reminders (one a day per plan that has a reminder time).</summary>
    public static void RescheduleReminders()
    {
        var wanted = new List<(string, DateTime, string)>();
        var now = DateTime.Now;
        foreach (var p in Library.Plans)
        {
            if (ReadingPlans.Get(p.PlanId) is not { } plan || p.Finished(plan.Length)) continue;
            foreach (var (when, day) in p.Reminders(now, plan.Length, 14))
                wanted.Add((p.PlanId + "/" + day, when, ReminderXml(plan, day)));
        }
        try { AppNotifier.Sync(Info, ReminderGroup, wanted); }
        catch (Exception ex) { Log.Warn("Bible reminders: " + ex.Message); }
    }

    static string ReminderXml(ReadingPlan plan, int day) =>
        $"<toast activationType=\"protocol\" launch=\"{AppNotifier.Scheme(Info)}:plan/{Uri.EscapeDataString(plan.Id)}\">" +
        "<visual><binding template=\"ToastGeneric\">" +
        $"<text>{AppNotifier.X(plan.Name)}</text><text>{AppNotifier.X($"Day {day}: {plan.Days[day - 1].Title}")}</text>" +
        "</binding></visual>" +
        $"<actions>{AppNotifier.DismissButton}</actions></toast>";
}
