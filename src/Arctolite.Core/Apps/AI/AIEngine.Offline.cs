using System.Net.NetworkInformation;
using Arctolite.Core.Apps.AI.Offline;

namespace Arctolite.Core.Apps.AI;

/// <summary>
/// Working without the internet: whether we're offline (the setting, or no network at all), the downloadable offline
/// packs (places, offline Wikipedia) and the offline Wikipedia lookup that stands in for web search.
/// </summary>
public sealed partial class AIEngine
{
    /// <summary>&lt;data&gt;/offline: the offline packs.</summary>
    public string OfflineFolder => OfflinePacks.Folder(_dataDir);

    /// <summary>
    /// Whether this PC has a network at all (a connected adapter other than loopback). Replaceable for tests and the
    /// harness. With no network, answers go offline by themselves even when the "Offline" setting is off.
    /// </summary>
    public Func<bool> NetworkAvailable { get; set; } = DefaultNetworkAvailable;

    static bool DefaultNetworkAvailable()
    {
        try { return NetworkInterface.GetIsNetworkAvailable(); }
        catch (NetworkInformationException) { return true; }
    }

    /// <summary>Offline right now: the setting is on, or there's no network.</summary>
    public bool IsOffline => _settings.Offline || !SafeNetwork();

    bool SafeNetwork()
    {
        try { return NetworkAvailable(); } catch (Exception) { return true; }
    }

    /// <summary>The settings as tools and searches should see them: Offline on while there's no network.</summary>
    AISettings EffectiveSettings(AISettings s)
    {
        if (s.Offline || SafeNetwork()) return s;
        var c = Clone(s);
        c.Offline = true;
        return c;
    }

    // ───────── packs ─────────

    public IReadOnlyList<OfflinePackInfo> OfflinePacksAvailable => OfflinePacks.All;

    public bool IsOfflinePackInstalled(string key) => OfflinePacks.Find(key) is { } p && OfflinePacks.IsInstalled(OfflineFolder, p);

    public long OfflinePackBytesOnDisk(string key) => OfflinePacks.Find(key) is { } p ? OfflinePacks.BytesOnDisk(OfflineFolder, p) : 0;

    public async Task DownloadOfflinePackAsync(string key, IProgress<DownloadProgress>? progress, CancellationToken ct)
    {
        if (_settings.Offline) throw new InvalidOperationException(OfflineDownloadMessage);
        var p = OfflinePacks.Find(key) ?? throw new ArgumentException($"There's no offline pack called \"{key}\".", nameof(key));
        await Task.Run(() => OfflinePacks.DownloadAsync(_download, OfflineFolder, p, progress, ct), ct).ConfigureAwait(false);
        if (p.Kind == OfflinePackKind.Encyclopedia) CloseWikipedia();
    }

    public bool DeleteOfflinePack(string key)
    {
        if (OfflinePacks.Find(key) is not { } p) return false;
        if (p.Kind == OfflinePackKind.Encyclopedia) CloseWikipedia();
        return OfflinePacks.Delete(OfflineFolder, p);
    }

    // ───────── offline Wikipedia ─────────

    readonly object _wikiGate = new();
    OfflineWikipedia? _wiki;
    string? _wikiPath;

    /// <summary>The biggest installed offline Wikipedia, opened once (null when none is installed or it can't be read).</summary>
    internal OfflineWikipedia? Wikipedia()
    {
        var path = OfflinePacks.All.Where(p => p.Kind == OfflinePackKind.Encyclopedia)
            .Select(p => OfflinePacks.InstalledFile(OfflineFolder, p)).Where(f => f is not null)
            .OrderByDescending(f => new FileInfo(f!).Length).FirstOrDefault();
        lock (_wikiGate)
        {
            if (path is null) { CloseWikipediaLocked(); return null; }
            if (_wiki is not null && _wikiPath == path) return _wiki;
            CloseWikipediaLocked();
            try { _wiki = new OfflineWikipedia(path); _wikiPath = path; }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException)
            {
                System.Diagnostics.Debug.WriteLine("Offline Wikipedia: " + ex.Message);
                _wiki = null;
            }
            return _wiki;
        }
    }

    /// <summary>The name of the offline Wikipedia in use ("Best of Wikipedia (2026-09-14)"), or null.</summary>
    public string? OfflineEncyclopedia => Wikipedia() is { } w ? w.Name + (w.Date is { } d ? $" ({d})" : "") : null;

    void CloseWikipedia() { lock (_wikiGate) CloseWikipediaLocked(); }

    void CloseWikipediaLocked()
    {
        _wiki?.Dispose();
        _wiki = null;
        _wikiPath = null;
    }

    /// <summary>Builds the offline Wikipedia's title index in the background (so the first offline question is quick).</summary>
    public void WarmUpOffline() => _ = Task.Run(() =>
    {
        try { Wikipedia()?.EnsureIndex(); } catch (Exception ex) { System.Diagnostics.Debug.WriteLine("Offline Wikipedia warm-up: " + ex.Message); }
    });

    public const string OfflineSite = "Offline Wikipedia";

    /// <summary>Articles from the offline Wikipedia for a question, added as sources; returns how many.</summary>
    internal async Task<int> AddOfflineSourcesAsync(string question, List<SourceText> sources, Action<AIEvent> emit, CancellationToken ct)
    {
        var wiki = Wikipedia();
        if (wiki is null) return 0;
        emit(new AIStep("read", wiki.TitleCount == 0 ? "Offline — opening offline Wikipedia…" : "Offline — looking it up in offline Wikipedia…"));
        IReadOnlyList<OfflineArticle> found;
        try { found = await Task.Run(() => wiki.Search(question, max: 2), ct).ConfigureAwait(false); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException or ObjectDisposedException or ArgumentException or OverflowException or IndexOutOfRangeException)
        {
            // A damaged file (offsets out of range…) mustn't fail the whole answer.
            System.Diagnostics.Debug.WriteLine("Offline Wikipedia search: " + ex.Message);
            return 0;
        }
        var host = wiki.Archive.FilePath.Contains("en-simple", StringComparison.OrdinalIgnoreCase) ? "simple" : wiki.Language is "eng" or null || wiki.Language.Length < 2 ? "en" : wiki.Language[..2];
        foreach (var a in found)
            sources.Add(new SourceText(sources.Count + 1, a.Title + " — " + OfflineSite, OfflineUrl(a.Path, host), OfflineSite, null, a.Text,
                a.Text.Length > 280 ? a.Text[..280] + "…" : a.Text));
        return found.Count;
    }

    /// <summary>The online article for an offline one (opened only if the user taps it while online).</summary>
    public static string OfflineUrl(string path, string language = "en") => $"https://{language}.wikipedia.org/wiki/" + Uri.EscapeDataString(path).Replace("%2F", "/");

    /// <summary>What the model is told when it answers offline (added to the system prompt).</summary>
    public const string OfflineNote =
        "There is no internet connection, so you are answering offline. Use the numbered sources if there are any (they come from the offline Wikipedia and the built-in tools on this PC); otherwise answer from your own knowledge and say it may be out of date.";

    /// <summary>The start of every answer written offline (small models garble an instruction to say it, so the engine does).</summary>
    public const string OfflinePrefix = "*Answering offline.* ";
}
