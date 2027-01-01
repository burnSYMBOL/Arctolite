using System.Globalization;
using System.Net.Http;
using Arctolite.Core.Apps.AI;
using Arctolite.Core.Apps.Translate;
using Arctolite.Services;
using Arctolite.UI.Apps.Calendar;

namespace Arctolite.UI.Apps.Translate;

/// <summary>Everything Arctolite Translate saves (settings.json in its data folder).</summary>
public sealed class TranslateSettings : IAppLookSettings
{
    public AppLook Look { get; set; } = AppLook.Auto;
    /// <summary>The source language, or <see cref="TranslateApp.Detect"/>.</summary>
    public string From { get; set; } = TranslateApp.Detect;
    /// <summary>The target language: English unless you pick another (3.15; see <see cref="TranslateDefaults"/>).</summary>
    public string To { get; set; } = "";
    /// <summary>3.15's one-time move of an untouched old default target (Spanish on English Windows) to English.</summary>
    public bool TargetDefaultMigrated { get; set; }
    /// <summary>Languages picked lately (newest first), shown at the top of the pickers.</summary>
    public List<string> Recent { get; set; } = new();
    /// <summary>0 Translate, 1 Conversation, 2 Saved, 3 Languages.</summary>
    public int Tab { get; set; }
    public string ConversationA { get; set; } = "";
    public string ConversationB { get; set; } = "";
    /// <summary>Conversation mode with the top half upside down, for two people across a table.</summary>
    public bool FaceToFace { get; set; }
    /// <summary>Hands-free: after each translation is spoken, the other side listens.</summary>
    public bool AutoTurns { get; set; }
    public bool SpeakTranslations { get; set; } = true;
    /// <summary>The reading voice per language ("es" → macOS' name for it); missing = the best one here.</summary>
    public Dictionary<string, string> Voices { get; set; } = new();
    public double SpeechRate { get; set; } = 1.0;
    public double TextSize { get; set; } = 26;
    /// <summary>The shortcut that works in every app (1.2), as Carbon counts keys; -1: ⌃⇧T.</summary>
    public bool QuickKeys { get; set; } = true; public int QuickKey { get; set; } = -1; public int QuickMods { get; set; } public string QuickKeyName { get; set; } = "";
    /// <summary>It takes the selection itself (needs Accessibility: only when switched on).</summary>
    public bool ReadSelection { get; set; }
    public bool StayInMenuBar { get; set; } public bool KeepQuick { get; set; } = true;
    /// <summary>What macOS' dictionaries say about single words, under the translation.</summary>
    public bool Dictionary { get; set; } = true;
    /// <summary>How Japanese, Chinese, Russian and others sound, in Latin letters, under the text.</summary>
    public bool Latin { get; set; } = true;
}

/// <summary>
/// Arctolite Translate: offline translation with Firefox Translations' engine (Mozilla Bergamot) and its models,
/// downloaded one language at a time; a face-to-face conversation mode with speech in and out; history and
/// favourites; text in pictures, on the screen and in front of the camera with macOS' own text recognition. The engine and
/// the models live in the app's own folder and are checked against their SHA-256 before they're used. Nothing goes online
/// by itself: the language list and every download start with a click.
/// </summary>
public static class TranslateApp
{
    public static ArctoliteAppInfo Info => ArctoliteApps.Get("translate");
    /// <summary>The "Detect language" source choice.</summary>
    public const string Detect = "auto";

    static readonly SharedFile<TranslateSettings> SettingsFile = new(Info, "settings.json", Fix);
    static readonly SharedFile<TranslateHistory> HistoryFile = new(Info, "history.json");
    public static TranslateSettings Settings => SettingsFile.Value;
    public static TranslateHistory History => HistoryFile.Value;
    public static void SaveSettings() => SettingsFile.Save();
    public static void SaveHistory() { HistoryFile.Save(); HistoryChanged?.Invoke(); }
    public static event Action? HistoryChanged;

    public static readonly ModelStore Store = new(AppHost.DataDir(Info));
    public static HttpClient Http { get; private set; } = MakeHttp(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) });

    static HttpClient MakeHttp(HttpMessageHandler to) => new(new AsMac { InnerHandler = to }) { Timeout = Timeout.InfiniteTimeSpan };
    /// <summary>Core names the Windows app to Mozilla's servers: here it's the Mac's.</summary>
    sealed class AsMac : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            r.Headers.Remove("User-Agent"); r.Headers.TryAddWithoutValidation("User-Agent", RemoteSettings.UserAgent.Replace("for Windows", "for Mac")); return base.SendAsync(r, ct);
        }
    }
    /// <summary>For the checks: made-up servers, and everything as if the app had just been started.</summary>
    internal static void Pretend(HttpMessageHandler to) => Http = MakeHttp(to);
    internal static void Forget() { _catalog = null; CatalogError = null; }

    /// <summary>The user's own language as a model code (the Mac's language).</summary>
    public static string HomeLanguage => TranslateLanguages.FromCulture(CultureInfo.CurrentUICulture);

    static void Fix(TranslateSettings s)
    {
        var home = HomeLanguage;
        // 3.15: Detect language → English by default; a 3.14 default nobody changed (Spanish on English Windows) moves once.
        if (!s.TargetDefaultMigrated)
        {
            s.TargetDefaultMigrated = true;
            if (TranslateDefaults.MoveToEnglish(s.From, s.To, s.Recent, home)) s.To = TranslateDefaults.Target;
        }
        if (string.IsNullOrEmpty(s.From)) s.From = Detect;
        if (string.IsNullOrEmpty(s.To)) s.To = TranslateDefaults.NewTarget();
        if (string.IsNullOrEmpty(s.ConversationA)) s.ConversationA = home;
        if (string.IsNullOrEmpty(s.ConversationB)) s.ConversationB = home == "en" ? "es" : "en";
        s.Tab = Math.Clamp(s.Tab, 0, 3);
        s.SpeechRate = Math.Clamp(s.SpeechRate, 0.5, 2);
        s.TextSize = Math.Clamp(s.TextSize, 18, 40); s.QuickKeyName ??= "";
    }

    public static void Remember(string code)
    {
        if (code == Detect) return;
        var r = Settings.Recent;
        r.Remove(code);
        r.Insert(0, code);
        if (r.Count > 6) r.RemoveRange(6, r.Count - 6);
    }

    // ───────── the model list ─────────

    static LanguageCatalog? _catalog;
    static Task? _refreshing;
    /// <summary>The model list changed, or a download started, moved on or finished (raised on the UI thread).</summary>
    public static event Action? ModelsChanged;
    public static string? CatalogError { get; private set; }
    public static bool Refreshing => _refreshing is { IsCompleted: false };

    /// <summary>What's offered (the cached list until a fresh one arrives) plus what's downloaded.</summary>
    public static LanguageCatalog Catalog => _catalog ??= Store.LoadCatalog();

    /// <summary>The list is older than a day (or not here yet).</summary>
    public static bool Stale => Catalog.IsEmpty || DateTime.UtcNow - Store.CatalogFetched > TimeSpan.FromDays(1);

    /// <summary>Fetches the model list. Only ever after a click: the list button, or a download with an old list.</summary>
    public static Task RefreshCatalog()
    {
        if (_refreshing is { IsCompleted: false }) return _refreshing;
        _refreshing = Refresh();
        ModelsChanged?.Invoke();
        return _refreshing;

        static async Task Refresh()
        {
            try
            {
                _catalog = await Task.Run(() => Store.RefreshCatalogAsync(Http, CancellationToken.None));
                CatalogError = null;
            }
            catch (Exception ex)
            {
                CatalogError = "The language list couldn't be updated: " + Why(ex);
                Log.Warn("Translate catalog: " + ex.GetType().Name);
            }
            finally { _refreshing = null; }
            ModelsChanged?.Invoke();
        }
    }

    /// <summary>What went wrong while something was fetched, in plain words.</summary>
    internal static string Why(Exception ex) => ex switch
    {
        HttpRequestException { StatusCode: System.Net.HttpStatusCode.NotFound } => "It isn't on Mozilla's server any more. Update the language list and try again.",
        HttpRequestException { StatusCode: { } c } => $"Mozilla's server answered with an error ({(int)c}). Try again later.",
        HttpRequestException => "Mozilla's server couldn't be reached. Check your internet connection.",
        _ => ex.Message,
    };

    public static bool IsInstalled(PairModel p) => Store.IsInstalled(p);

    // ───────── downloads (shared by every window) ─────────

    /// <summary>A language (key "de") being downloaded.</summary>
    public sealed class Download
    {
        public required string Key { get; init; }
        public double Fraction { get; set; }
        public long Total { get; set; }
        public CancellationTokenSource Cancel { get; } = new();
    }

    static readonly Dictionary<string, Download> Running = new();
    public static Download? Downloading(string key) => Running.GetValueOrDefault(key);
    public static bool AnyDownloading => Running.Count > 0;

    /// <summary>Downloads a language (and the engine, the first time). Throws when it fails; false when cancelled.</summary>
    public static Task<bool> DownloadLanguage(string code) => Run(code, async (ct, p) =>
    {
        // An old list may name files that are gone: a fresh one first.
        if (Stale) { try { _catalog = await Store.RefreshCatalogAsync(Http, ct); } catch (Exception ex) when (ex is HttpRequestException or InvalidDataException && !Catalog.IsEmpty) { } }
        var catalog = Catalog;
        if (catalog.PackFor(code).Count == 0) throw new InvalidOperationException(TranslateLanguages.Name(code) + " isn't in the language list. Check your connection and try again.");
        if (!Store.EngineReady)
        {
            // The model list hasn't been fetched yet when the engine is: use the server's records then.
            await Store.EnsureEngineAsync(Http, Store.AttachmentsBase(), Store.WasmRecords(), p, ct);
        }
        await Store.DownloadLanguageAsync(Http, catalog, Store.AttachmentsBase(), code, p, ct);
    });

    static async Task<bool> Run(string key, Func<CancellationToken, IProgress<DownloadProgress>, Task> work)
    {
        if (Running.ContainsKey(key)) return false;
        var d = new Download { Key = key };
        Running[key] = d;
        ModelsChanged?.Invoke();
        // Created on the UI thread, so reports arrive there.
        var progress = new Progress<DownloadProgress>(p =>
        {
            d.Total = p.Total;
            d.Fraction = p.Total > 0 ? Math.Clamp((double)p.Done / p.Total, 0, 1) : 0;
            ModelsChanged?.Invoke();
        });
        try
        {
            await Task.Run(() => work(d.Cancel.Token, progress));
            return true;
        }
        catch (OperationCanceledException) { return false; }
        finally
        {
            Running.Remove(key);
            ModelsChanged?.Invoke();
        }
    }

    public static void CancelDownload(string key) { if (Running.TryGetValue(key, out var d)) d.Cancel.Cancel(); }

    public static void DeleteLanguage(string code)
    {
        Store.DeleteLanguage(code);
        ModelsChanged?.Invoke();
    }

    /// <summary>"65 MB".</summary>
    public static string Size(long bytes) => bytes >= 1_000_000_000 ? (bytes / 1e9).ToString("0.0", CultureInfo.CurrentCulture) + " GB"
        : bytes >= 1_000_000 ? Math.Round(bytes / 1e6).ToString("0", CultureInfo.CurrentCulture) + " MB"
        : Math.Max(1, Math.Round(bytes / 1e3)).ToString("0", CultureInfo.CurrentCulture) + " KB";

    /// <summary>"14:05" today, "Yesterday", a weekday this week, or a date.</summary>
    public static string When(DateTime t)
    {
        var d = (DateTime.Today - t.Date).Days;
        return d == 0 ? TimeKit.Time(t) : d == 1 ? "Yesterday" : t.ToString(d < 7 ? "dddd" : "d MMM yyyy", CultureInfo.CurrentCulture);
    }
}
