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
    public ListenPreference Listen { get; set; } = ListenPreference.Automatic;
    /// <summary>The reading voice per language ("es" → "piper:es_ES-davefx-medium" or "windows:…"); missing = automatic.</summary>
    public Dictionary<string, string> Voices { get; set; } = new();
    /// <summary>Languages already offered a natural voice (offered once).</summary>
    public List<string> NaturalVoiceOffered { get; set; } = new();
    public double SpeechRate { get; set; } = 1.0;
    public double TextSize { get; set; } = 26;
}

/// <summary>
/// Arctolite Translate: offline translation with Firefox Translations' engine (Mozilla Bergamot) and its models,
/// downloaded one language at a time; a face-to-face conversation mode with speech in and out; history and
/// favourites; photo translation with Windows' text recognition. The engine and the models live in
/// %LOCALAPPDATA%\Arctolite\Translate and are checked against their SHA-256 before they're used.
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
    public static readonly HttpClient Http = MakeHttp();

    static HttpClient MakeHttp()
    {
        var h = new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) }) { Timeout = Timeout.InfiniteTimeSpan };
        h.DefaultRequestHeaders.UserAgent.ParseAdd(RemoteSettings.UserAgent);
        return h;
    }

    /// <summary>The user's own language as a model code (Windows' display language).</summary>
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
        s.TextSize = Math.Clamp(s.TextSize, 18, 40);
    }

    public static void Remember(string code)
    {
        if (code == Detect) return;
        var r = Settings.Recent;
        r.Remove(code);
        r.Insert(0, code);
        if (r.Count > 6) r.RemoveRange(6, r.Count - 6);
    }

    /// <summary>Opens a window. The argument is text to translate, or a picture to read the text from.</summary>
    public static void Open(string? arg)
    {
        var w = new TranslateWindow();
        w.Show();
        w.Activate();
        if (!string.IsNullOrWhiteSpace(arg)) w.Dispatcher.BeginInvoke(() => w.OpenArgument(arg));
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

    /// <summary>Fetches the model list when it's a day old (or <paramref name="force"/>), in the background.</summary>
    public static Task RefreshCatalog(bool force = false)
    {
        if (_refreshing is { IsCompleted: false }) return _refreshing;
        if (!force && !Catalog.IsEmpty && DateTime.UtcNow - Store.CatalogFetched < TimeSpan.FromDays(1)) return Task.CompletedTask;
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
                CatalogError = "The language list couldn't be updated: " + ex.Message;
                Log.Info("Translate catalog: " + ex.Message);
            }
            finally { _refreshing = null; }
            ModelsChanged?.Invoke();
        }
    }

    public static bool IsInstalled(PairModel p) => Store.IsInstalled(p);

    // ───────── downloads (shared by every window) ─────────

    /// <summary>A language (key "de") or a speech model (key "speech:de") being downloaded.</summary>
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
        var catalog = Catalog;
        if (catalog.PackFor(code).Count == 0) throw new InvalidOperationException(TranslateLanguages.Name(code) + " isn't in the language list. Check your connection and try again.");
        if (!Store.EngineReady)
        {
            // The model list hasn't been fetched yet when the engine is: use the server's records then.
            await Store.EnsureEngineAsync(Http, Store.AttachmentsBase(), Store.WasmRecords(), p, ct);
        }
        await Store.DownloadLanguageAsync(Http, catalog, Store.AttachmentsBase(), code, p, ct);
    });

    /// <summary>Downloads Vosk (Arctolite AI's speech runtime) and a language's speech model.</summary>
    public static Task<bool> DownloadSpeech(string code) => Run("speech:" + code, async (ct, p) =>
    {
        if (TranslateVoice.UsesAccurate(code)) { await AI.SpeechRecognition.EnsureAsync(Arctolite.Core.Speech.SpeechEngine.Accurate, p, ct); return; }
        var parts = new List<AI.SpeechComponent>();
        if (!AI.SpeechAssets.VoskRuntime.IsReady) parts.Add(AI.SpeechAssets.VoskRuntime);
        if (code == TranslateLanguages.Pivot && !AI.SpeechAssets.VoskModel.IsReady) parts.Add(AI.SpeechAssets.VoskModel);
        if (parts.Count > 0) await AI.SpeechAssets.EnsureAsync(parts, p, ct);
        if (code != TranslateLanguages.Pivot && VoskModels.For(code) is { } m) await Store.DownloadVoskAsync(Http, m, p, ct);
    });

    static async Task<bool> Run(string key, Func<CancellationToken, IProgress<DownloadProgress>, Task> work)
    {
        if (Running.ContainsKey(key)) return false;
        var d = new Download { Key = key };
        Running[key] = d;
        ModelsChanged?.Invoke();
        string what = key.StartsWith("speech:", StringComparison.Ordinal) ? "Speech: " + TranslateLanguages.Name(key[7..]) : TranslateLanguages.Name(key);
        using var live = Arctolite.UI.Notifications.LiveActivities.Job("translate.dl." + key, "translate", "Downloading", what);
        // Created on the UI thread, so reports arrive there.
        var progress = new Progress<DownloadProgress>(p =>
        {
            if (p.Total > 0) live.Report((double)p.Done / p.Total);
            d.Total = p.Total;
            d.Fraction = p.Total > 0 ? Math.Clamp((double)p.Done / p.Total, 0, 1) : 0;
            ModelsChanged?.Invoke();
        });
        try
        {
            await Task.Run(() => work(d.Cancel.Token, progress));
            if (!Arctolite.UI.Notifications.AppAlerts.InFront("TranslateWindow"))
                Arctolite.UI.Notifications.AppAlerts.Finished("translate", what + " downloaded", "Ready to use offline.", "dl-" + key);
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

    public static void DeleteSpeech(string code)
    {
        Store.DeleteVosk(code);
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
