using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows.Threading;
using Arctolite.Core.Apps.Podcasts;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Podcasts;

/// <summary>Arctolite Podcasts' settings and listening state (settings.json).</summary>
public sealed class PodcastSettings : IAppLookSettings
{
    public AppLook Look { get; set; } = AppLook.Auto;
    /// <summary>Download this many of each show's newest episodes automatically (0: off).</summary>
    public int AutoDownload { get; set; } = 1;
    /// <summary>Only download automatically on Wi-Fi or a wired network (not a metered or mobile connection).</summary>
    public bool AutoDownloadUnmeteredOnly { get; set; } = true;
    /// <summary>3.18: only download automatically while plugged in (not on battery or battery saver).</summary>
    public bool AutoDownloadOnAcOnly { get; set; } = true;
    /// <summary>Most space downloads may use, in GB (0: no limit).</summary>
    public double StorageLimitGb { get; set; } = 5;
    /// <summary>Remove a played episode's download after this many days (-1: keep).</summary>
    public int DeletePlayedAfterDays { get; set; } = 1;
    public double DefaultSpeed { get; set; } = 1;
    /// <summary>Two-letter country for the charts and search (null: Windows' region).</summary>
    public string? Country { get; set; }
    /// <summary>Up Next (episode ids).</summary>
    public List<string> Queue { get; set; } = new();
    /// <summary>The episode in the player when the app closed.</summary>
    public string? NowPlaying { get; set; }
    /// <summary>Downloads you deleted: never downloaded again automatically.</summary>
    public HashSet<string> NoAutoDownload { get; set; } = new();
    /// <summary>0 Listen Now, 1 Library, 2 Discover, 3 Downloads.</summary>
    public int Tab { get; set; }
    public double Volume { get; set; } = 1;
}

/// <summary>A download in progress.</summary>
public sealed class DownloadJob
{
    public required Episode Episode { get; init; }
    public long Received { get; set; }
    public long Total { get; set; }
    public double Fraction => Total > 0 ? Math.Clamp(Received / (double)Total, 0, 1) : 0;
    public CancellationTokenSource Cancel { get; } = new();
    public bool Started { get; set; }
}

/// <summary>
/// The followed shows and their episodes (kept as JSON in the app's data folder: shows.json and one file per show
/// in "episodes"), feed refreshes with conditional GET, Apple's directory, downloads (two at a time, to a
/// ".part" file first) with the storage limit, artwork and chapters. Everything that changes the lists runs on the
/// UI thread; network and parsing run on the thread pool.
/// </summary>
public sealed class PodcastStore
{
    /// <summary>Episodes kept per show.</summary>
    const int Keep = 400;
    readonly ArctoliteAppInfo _app;
    readonly Dispatcher _ui;
    readonly SemaphoreSlim _downloadGate = new(2, 2);
    readonly HashSet<string> _dirty = new();
    readonly DispatcherTimer _saveTimer;
    readonly Dictionary<string, List<Chapter>> _chapters = new();
    public PodcastSettings Settings { get; }
    public List<Podcast> Shows { get; private set; } = new();
    readonly Dictionary<string, List<Episode>> _episodes = new();
    readonly Dictionary<string, Episode> _byId = new();
    public Dictionary<string, DownloadJob> Downloads { get; } = new();
    public bool Loaded { get; private set; }
    /// <summary>Your bookmarks (bookmarks.json).</summary>
    public BookmarkList Bookmarks { get; private set; } = new();
    bool _bookmarksDirty;
    /// <summary>A bookmark was added, changed or deleted (saved a moment later with everything else).</summary>
    public void BookmarksChanged() { _bookmarksDirty = true; _saveTimer.Stop(); _saveTimer.Start(); }
    public bool Refreshing { get; private set; }

    /// <summary>Shows or episodes changed (UI thread).</summary>
    public event Action? Changed;
    /// <summary>A download started, progressed, finished or failed (UI thread).</summary>
    public event Action<Episode>? DownloadChanged;
    public event Action<string>? Message;

    public static readonly HttpClient Http = CreateHttp();

    static HttpClient CreateHttp()
    {
        var h = new HttpClient(new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            ConnectTimeout = TimeSpan.FromSeconds(20),
            MaxAutomaticRedirections = 12,
        }) { Timeout = Timeout.InfiniteTimeSpan };
        // Some hosts refuse unknown clients: look like a podcast app on a normal browser engine.
        h.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0 Safari/537.36 ArctolitePodcasts/1.0");
        return h;
    }

    public PodcastStore(ArctoliteAppInfo app)
    {
        _app = app;
        _ui = Dispatcher.CurrentDispatcher;
        Settings = AppHost.Load<PodcastSettings>(app);
        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); SaveNow(); };
    }

    string Dir => AppHost.DataDir(_app);
    string EpisodesDir { get { var d = Path.Combine(Dir, "episodes"); Directory.CreateDirectory(d); return d; } }
    public string DownloadsDir { get { var d = Path.Combine(Dir, "Downloads"); try { Directory.CreateDirectory(d); } catch { } return d; } }
    string ArtDir { get { var d = Path.Combine(Dir, "cache", "art"); Directory.CreateDirectory(d); return d; } }

    static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    /// <summary>Reads everything from disk (off the UI thread).</summary>
    public async Task LoadAsync()
    {
        var (shows, eps, marks) = await Task.Run(() =>
        {
            var shows = AppHost.Load<List<Podcast>>(_app, "shows.json");
            var marks = AppHost.Load<BookmarkList>(_app, "bookmarks.json");
            marks.Items ??= new();
            var eps = new Dictionary<string, List<Episode>>();
            foreach (var s in shows)
            {
                var file = Path.Combine(EpisodesDir, s.Id + ".json");
                try { eps[s.Id] = File.Exists(file) ? JsonSerializer.Deserialize<List<Episode>>(File.ReadAllText(file), Json) ?? new() : new(); }
                catch (Exception ex) { Log.Warn("Podcast episodes " + s.Title + ": " + ex.Message); eps[s.Id] = new(); }
            }
            return (shows, eps, marks);
        });
        Shows = shows;
        Bookmarks = marks;
        _episodes.Clear();
        _byId.Clear();
        foreach (var (id, list) in eps)
        {
            _episodes[id] = list;
            foreach (var e in list) _byId[e.Id] = e;
        }
        // Downloads whose file has gone (deleted outside the app) stream again.
        foreach (var e in _byId.Values.Where(e => e.File is not null && !File.Exists(e.File)).ToList()) { e.File = null; MarkDirty(e.PodcastId); }
        Loaded = true;
        Changed?.Invoke();
    }

    public IReadOnlyList<Episode> EpisodesOf(string showId) => _episodes.TryGetValue(showId, out var l) ? l : Array.Empty<Episode>();
    public IEnumerable<Episode> AllEpisodes => _byId.Values;
    public Episode? Episode(string? id) => id is not null && _byId.TryGetValue(id, out var e) ? e : null;
    public Podcast? Show(string? id) => Shows.FirstOrDefault(s => s.Id == id);
    public Podcast? ShowOf(Episode e) => Show(e.PodcastId);
    public bool IsFollowed(string feedUrl) => Shows.Any(s => PodcastOpml.Key(s.FeedUrl) == PodcastOpml.Key(feedUrl));
    public Podcast? FollowedByFeed(string feedUrl) => Shows.FirstOrDefault(s => PodcastOpml.Key(s.FeedUrl) == PodcastOpml.Key(feedUrl));

    public void MarkDirty(string showId) { _dirty.Add(showId); _saveTimer.Stop(); _saveTimer.Start(); }
    public void SaveSettingsSoon() { _saveTimer.Stop(); _saveTimer.Start(); }

    /// <summary>Writes the shows, changed episode lists and settings.</summary>
    public void SaveNow()
    {
        AppHost.Save(_app, Shows, "shows.json");
        foreach (var id in _dirty.ToList())
        {
            if (!_episodes.TryGetValue(id, out var list)) continue;
            try
            {
                var path = Path.Combine(EpisodesDir, id + ".json");
                File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(list, Json));
                File.Move(path + ".tmp", path, true);
            }
            catch (Exception ex) { Log.Warn("Podcast episodes save: " + ex.Message); }
        }
        _dirty.Clear();
        if (_bookmarksDirty) { _bookmarksDirty = false; AppHost.Save(_app, Bookmarks, "bookmarks.json"); }
        AppHost.Save(_app, Settings);
    }

    // ───────── feeds ─────────

    sealed record Fetched(byte[]? Body, string? ETag, string? LastModified, Uri FinalUri, bool NotModified);

    static async Task<Fetched> FetchFeed(string url, string? etag, string? lastModified, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        if (etag is { Length: > 0 }) req.Headers.TryAddWithoutValidation("If-None-Match", etag);
        if (lastModified is { Length: > 0 }) req.Headers.TryAddWithoutValidation("If-Modified-Since", lastModified);
        req.Headers.Accept.ParseAdd("application/rss+xml, application/xml;q=0.9, text/xml;q=0.8, */*;q=0.5");
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(45));
        using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token);
        var final = resp.RequestMessage?.RequestUri ?? new Uri(url);
        if (resp.StatusCode == HttpStatusCode.NotModified) return new(null, etag, lastModified, final, true);
        if (!resp.IsSuccessStatusCode) throw new HttpRequestException($"The feed answered {(int)resp.StatusCode} {resp.ReasonPhrase}.");
        // Feeds over 40 MB aren't podcast feeds (or aren't worth it).
        var body = await resp.Content.ReadAsByteArrayAsync(cts.Token);
        if (body.Length > 40_000_000) throw new HttpRequestException("The feed is too big.");
        return new(body, resp.Headers.ETag?.ToString(), resp.Content.Headers.LastModified?.ToString("R"), final, false);
    }

    /// <summary>Downloads and reads a feed without following it (for the show page from Discover).</summary>
    public async Task<(Podcast show, List<Episode> episodes)> PreviewAsync(string feedUrl, DirectoryShow? from = null, CancellationToken ct = default)
    {
        var f = await FetchFeed(feedUrl, null, null, ct);
        var parsed = await Platform.Eco.Run(() => PodcastFeed.Parse(f.Body!, f.FinalUri), Core.Power.EcoWork.Refresh, ct);
        var show = new Podcast { FeedUrl = feedUrl, ItunesId = from?.Id is > 0 ? from.Id : null, ArtworkUrl = from?.Artwork, ETag = f.ETag, LastModified = f.LastModified, LastChecked = DateTimeOffset.UtcNow };
        var eps = new List<Episode>();
        PodcastLibrary.Merge(show, eps, parsed, DateTimeOffset.UtcNow, firstFetch: true, Keep);
        if (from?.Artwork is { } art && string.IsNullOrEmpty(show.ArtworkUrl)) show.ArtworkUrl = art;
        if (string.IsNullOrEmpty(show.Title) && from is not null) show.Title = from.Title;
        return (show, eps);
    }

    /// <summary>Follows a show (from a preview, or fetched now).</summary>
    public async Task<Podcast> FollowAsync(string feedUrl, (Podcast show, List<Episode> episodes)? preview = null, DirectoryShow? from = null)
    {
        if (FollowedByFeed(feedUrl) is { } existing) return existing;
        var (show, eps) = preview ?? await PreviewAsync(feedUrl, from);
        if (FollowedByFeed(feedUrl) is { } raced) return raced;
        foreach (var e in eps) e.PodcastId = show.Id;
        Shows.Add(show);
        _episodes[show.Id] = eps;
        foreach (var e in eps) _byId[e.Id] = e;
        MarkDirty(show.Id);
        Changed?.Invoke();
        _ = AutoDownloadAsync(new[] { show });
        return show;
    }

    public void Unfollow(Podcast show)
    {
        foreach (var e in EpisodesOf(show.Id).ToList())
        {
            CancelDownload(e);
            if (e.File is not null) { try { File.Delete(e.File); } catch { } }
            _byId.Remove(e.Id);
        }
        _episodes.Remove(show.Id);
        Shows.Remove(show);
        if (Bookmarks.RemoveShow(show.Id) > 0) _bookmarksDirty = true;
        try { File.Delete(Path.Combine(EpisodesDir, show.Id + ".json")); } catch { }
        var q = new UpNextQueue(Settings.Queue);
        q.Prune(id => _byId.ContainsKey(id));
        Settings.Queue = q.Items.ToList();
        SaveNow();
        Changed?.Invoke();
    }

    /// <summary>Refreshes one show; returns how many new episodes arrived.</summary>
    public async Task<int> RefreshAsync(Podcast show, CancellationToken ct = default)
    {
        try
        {
            var f = await FetchFeed(show.FeedUrl, show.ETag, show.LastModified, ct);
            show.LastChecked = DateTimeOffset.UtcNow;
            if (f.NotModified) { show.Error = null; return 0; }
            var parsed = await Platform.Eco.Run(() => PodcastFeed.Parse(f.Body!, f.FinalUri), Core.Power.EcoWork.Refresh, ct);
            if (!Shows.Contains(show)) return 0;
            if (parsed.NewFeedUrl is { } moved && Uri.TryCreate(moved, UriKind.Absolute, out var mu) && mu.Scheme is "http" or "https" && PodcastOpml.Key(moved) != PodcastOpml.Key(show.FeedUrl))
            {
                Log.Info($"Podcast moved: {show.FeedUrl} → {moved}");
                show.FeedUrl = mu.AbsoluteUri;
                show.ETag = show.LastModified = null;
            }
            else { show.ETag = f.ETag; show.LastModified = f.LastModified; }
            var list = _episodes.TryGetValue(show.Id, out var l) ? l : _episodes[show.Id] = new();
            var before = list.Select(e => e.Id).ToHashSet();
            int added = PodcastLibrary.Merge(show, list, parsed, DateTimeOffset.UtcNow, firstFetch: false, Keep);
            foreach (var id in before.Where(id => !list.Any(e => e.Id == id))) _byId.Remove(id);
            foreach (var e in list) _byId[e.Id] = e;
            show.Error = null;
            MarkDirty(show.Id);
            return added;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            show.Error = ex is OperationCanceledException ? "The feed took too long to answer." : ex.Message;
            show.LastChecked = DateTimeOffset.UtcNow;
            Log.Info($"Podcast refresh {show.Title}: {ex.Message}");
            return 0;
        }
    }

    /// <summary>Refreshes every show (four at a time), then downloads new episodes. Returns how many arrived.</summary>
    public async Task<int> RefreshAllAsync(CancellationToken ct = default)
    {
        if (Refreshing) return 0;
        Refreshing = true;
        Changed?.Invoke();
        int total = 0;
        var known = AllEpisodes.Select(e => e.Id).ToHashSet();
        try
        {
            var gate = new SemaphoreSlim(4, 4);
            var tasks = Shows.ToList().Select(async s =>
            {
                await gate.WaitAsync(ct);
                try { return await RefreshAsync(s, ct); }
                finally { gate.Release(); }
            }).ToList();
            foreach (var n in await Task.WhenAll(tasks)) total += n;
        }
        finally
        {
            Refreshing = false;
            SaveNow();
            Changed?.Invoke();
        }
        if (total > 0)
            Arctolite.UI.Notifications.AppAlerts.PodcastEpisodes(AllEpisodes.Where(e => !known.Contains(e.Id)).OrderByDescending(e => e.Published).Select(e => (ShowOf(e)?.Title ?? "", e.Title)).ToList());
        _ = AutoDownloadAsync(Shows.ToList());
        return total;
    }

    /// <summary>Opening a show clears its "new" badge.</summary>
    public void Seen(Podcast show)
    {
        if (show.NewCount == 0) return;
        show.NewCount = 0;
        foreach (var e in EpisodesOf(show.Id)) e.IsNew = false;
        MarkDirty(show.Id);
        Changed?.Invoke();
    }

    public void SetPlayed(Episode e, bool played)
    {
        e.Played = played;
        e.IsNew = false;
        if (played) { e.Position = 0; e.LastPlayed ??= DateTimeOffset.UtcNow; }
        else e.Position = 0;
        if (ShowOf(e) is { } s) s.NewCount = EpisodesOf(s.Id).Count(x => x.IsNew);
        MarkDirty(e.PodcastId);
        Changed?.Invoke();
    }

    // ───────── directory ─────────

    public string Country => PodcastDirectory.Country(Settings.Country ?? System.Globalization.RegionInfo.CurrentRegion.TwoLetterISORegionName);

    static async Task<string> GetText(string url, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(25));
        return await Http.GetStringAsync(url, cts.Token);
    }

    public async Task<List<DirectoryShow>> SearchAsync(string term, CancellationToken ct = default)
    {
        // A feed address typed into search follows that feed directly.
        var json = await GetText(PodcastDirectory.SearchUrl(term, Country), ct);
        return await Task.Run(() => PodcastDirectory.ParseSearch(json), ct);
    }

    /// <summary>Top shows: Apple's marketing-tools chart, else the older iTunes chart.</summary>
    public async Task<List<DirectoryShow>> TopAsync(CancellationToken ct = default)
    {
        try
        {
            var json = await GetText(PodcastDirectory.TopUrl(Country, 50), ct);
            var list = PodcastDirectory.ParseTop(json);
            if (list.Count > 0) return list;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested) { Log.Info("Podcast charts: " + ex.Message); }
        var legacy = await GetText(PodcastDirectory.LegacyTopUrl(Country, 50), ct);
        return PodcastDirectory.ParseLegacyTop(legacy);
    }

    /// <summary>The feed address of a chart show (charts don't include it).</summary>
    public async Task<DirectoryShow?> LookupAsync(long id, CancellationToken ct = default)
    {
        var json = await GetText(PodcastDirectory.LookupUrl(id), ct);
        return PodcastDirectory.ParseSearch(json).FirstOrDefault();
    }

    // ───────── OPML ─────────

    public string ExportOpml() => PodcastOpml.Export(Shows);

    /// <summary>Follows every feed in an OPML file (or pasted addresses). Returns (followed, failed).</summary>
    public async Task<(int ok, int failed)> ImportAsync(string text, IProgress<string>? progress = null)
    {
        var feeds = PodcastOpml.Import(text, Shows.Select(s => s.FeedUrl));
        int ok = 0, failed = 0;
        var gate = new SemaphoreSlim(4, 4);
        await Task.WhenAll(feeds.Select(async f =>
        {
            await gate.WaitAsync();
            try
            {
                var preview = await PreviewAsync(f.Url);
                if (string.IsNullOrEmpty(preview.show.Title) && f.Title is { } t) preview.show.Title = t;
                await FollowAsync(f.Url, preview);
                ok++;
                progress?.Report(preview.show.Title);
            }
            catch (Exception ex) { failed++; Log.Info("OPML import " + f.Url + ": " + ex.Message); }
            finally { gate.Release(); }
        }));
        SaveNow();
        return (ok, failed);
    }

    // ───────── downloads ─────────

    public bool IsDownloading(Episode e) => Downloads.ContainsKey(e.Id);

    /// <summary>Total bytes of downloaded episodes.</summary>
    public long DownloadedBytes() => AllEpisodes.Where(e => e.File is not null).Sum(e => SizeOf(e.File!));

    static long SizeOf(string path) { try { return new FileInfo(path).Length; } catch { return 0; } }

    public void Download(Episode e, bool auto = false)
    {
        if (e.File is not null || Downloads.ContainsKey(e.Id) || string.IsNullOrEmpty(e.AudioUrl)) return;
        if (!auto) Settings.NoAutoDownload.Remove(e.Id);
        var job = new DownloadJob { Episode = e, Total = e.AudioBytes };
        Downloads[e.Id] = job;
        DownloadChanged?.Invoke(e);
        var show = ShowOf(e);
        var folder = Path.Combine(DownloadsDir, show is null ? "Other" : DownloadPlanner.FolderName(show));
        var dest = Path.Combine(folder, DownloadPlanner.FileName(e));
        // Off the UI thread: the copy loop shouldn't post a message per chunk.
        _ = Task.Run(() => RunDownload(job, dest));
    }

    public void CancelDownload(Episode e)
    {
        if (!Downloads.Remove(e.Id, out var job)) return;
        job.Cancel.Cancel();
        DownloadChanged?.Invoke(e);
    }

    /// <summary>Removes a download (it streams again) and stops it being downloaded automatically again.</summary>
    public void DeleteDownload(Episode e, bool byUser = true)
    {
        CancelDownload(e);
        if (e.File is null) return;
        try { File.Delete(e.File); } catch (Exception ex) { Log.Info("Delete download: " + ex.Message); }
        e.File = null;
        e.Downloaded = null;
        if (byUser) Settings.NoAutoDownload.Add(e.Id);
        MarkDirty(e.PodcastId);
        DownloadChanged?.Invoke(e);
        Changed?.Invoke();
    }

    async Task RunDownload(DownloadJob job, string dest)
    {
        var e = job.Episode;
        string? part = null;
        Arctolite.UI.Notifications.LiveJob? live = null; // the download's Live Activity (ends with it)
        try
        {
            await _downloadGate.WaitAsync(job.Cancel.Token);
            try
            {
                job.Started = true;
                await _ui.InvokeAsync(() => DownloadChanged?.Invoke(e));
                live = Arctolite.UI.Notifications.LiveActivities.Job("podcasts.dl." + e.Id, "podcasts", "Downloading", e.Title);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                part = dest + ".part";
                using var resp = await Http.GetAsync(e.AudioUrl, HttpCompletionOption.ResponseHeadersRead, job.Cancel.Token);
                resp.EnsureSuccessStatusCode();
                if (resp.Content.Headers.ContentLength is { } len && len > 0) job.Total = len;
                await using (var src = await resp.Content.ReadAsStreamAsync(job.Cancel.Token))
                await using (var dst = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true))
                {
                    Platform.Eco.LowIo(dst); // 3.18: the file writes at low I/O priority (the download itself isn't slowed)
                    var buf = new byte[1 << 16];
                    long lastReport = 0;
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    int n;
                    while ((n = await src.ReadAsync(buf, job.Cancel.Token)) > 0)
                    {
                        await dst.WriteAsync(buf.AsMemory(0, n), job.Cancel.Token);
                        job.Received += n;
                        if (sw.ElapsedMilliseconds - lastReport > 250)
                        {
                            lastReport = sw.ElapsedMilliseconds;
                            _ = _ui.BeginInvoke(() => DownloadChanged?.Invoke(e));
                            if (job.Total > 0) live?.Report((double)job.Received / job.Total);
                        }
                    }
                }
                if (job.Received < 1024) throw new IOException("The download was empty.");
                File.Move(part, dest, true);
                part = null;
                await _ui.InvokeAsync(() =>
                {
                    e.File = dest;
                    e.Downloaded = DateTimeOffset.UtcNow;
                    if (e.AudioBytes <= 0) e.AudioBytes = job.Received;
                    Downloads.Remove(e.Id);
                    MarkDirty(e.PodcastId);
                    DownloadChanged?.Invoke(e);
                    EnforceLimit();
                });
                Arctolite.UI.Notifications.AppAlerts.PodcastDownloaded(ShowOf(e)?.Title ?? "", e.Title, e.Id);
            }
            finally { _downloadGate.Release(); }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            Log.Info("Podcast download " + e.Title + ": " + ex.Message);
            await _ui.InvokeAsync(() =>
            {
                Downloads.Remove(e.Id);
                DownloadChanged?.Invoke(e);
                Message?.Invoke("Couldn't download “" + e.Title + "”: " + ex.Message);
            });
        }
        finally
        {
            live?.Dispose();
            if (part is not null) { try { File.Delete(part); } catch { } }
            if (job.Cancel.IsCancellationRequested) await _ui.InvokeAsync(() => { Downloads.Remove(e.Id); DownloadChanged?.Invoke(e); });
        }
    }

    /// <summary>Episodes that mustn't be deleted for space (playing, Up Next) — set by the window.</summary>
    public Func<ISet<string>> Protected { get; set; } = () => new HashSet<string>();

    /// <summary>Deletes played downloads after the chosen days, then the oldest ones over the storage limit.</summary>
    public void EnforceLimit()
    {
        var keep = Protected();
        foreach (var e in DownloadPlanner.PlayedToRemove(AllEpisodes, DateTimeOffset.UtcNow, Settings.DeletePlayedAfterDays, keep)) DeleteDownload(e, byUser: false);
        if (Settings.StorageLimitGb <= 0) return;
        var downloads = AllEpisodes.Where(e => e.File is not null).Select(e => (e, SizeOf(e.File!))).ToList();
        foreach (var e in DownloadPlanner.Evictions(downloads, (long)(Settings.StorageLimitGb * (1L << 30)), keep)) DeleteDownload(e, byUser: false);
    }

    /// <summary>True on Wi-Fi or a wired connection that isn't metered.</summary>
    public static bool Unmetered()
    {
        try
        {
            var p = Windows.Networking.Connectivity.NetworkInformation.GetInternetConnectionProfile();
            if (p is null) return false;
            if (p.IsWwanConnectionProfile) return false;
            var cost = p.GetConnectionCost();
            return cost.NetworkCostType == Windows.Networking.Connectivity.NetworkCostType.Unrestricted && !cost.Roaming && !cost.OverDataLimit;
        }
        catch { return true; }
    }

    /// <summary>Downloads each show's newest episodes (the setting), on unmetered networks unless allowed.</summary>
    public async Task AutoDownloadAsync(IEnumerable<Podcast> shows)
    {
        await Task.Yield();
        if (Settings.AutoDownload <= 0) return;
        if (Settings.AutoDownloadUnmeteredOnly && !Unmetered()) return;
        // 3.18: and only while plugged in, unless you allowed battery (battery saver: only with both allowed).
        if (!Arctolite.Core.Power.RefreshPolicy.MayDownloadBulk(PowerWatch.Facts, allowMetered: !Settings.AutoDownloadUnmeteredOnly, allowBattery: !Settings.AutoDownloadOnAcOnly)) return;
        foreach (var s in shows.Where(s => s.AutoDownload))
            foreach (var e in DownloadPlanner.AutoPicks(EpisodesOf(s.Id), Settings.AutoDownload, Settings.NoAutoDownload))
                Download(e, auto: true);
    }

    // ───────── artwork and chapters ─────────

    readonly Dictionary<string, Task<string?>> _art = new();

    /// <summary>A local copy of a picture (downloaded once into the cache), or null.</summary>
    public Task<string?> ArtAsync(string? url)
    {
        if (string.IsNullOrEmpty(url)) return Task.FromResult<string?>(null);
        if (_art.TryGetValue(url, out var t)) return t;
        return _art[url] = Task.Run(async () =>
        {
            var name = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(url)))[..20].ToLowerInvariant() + ".img";
            var path = Path.Combine(ArtDir, name);
            if (File.Exists(path) && new FileInfo(path).Length > 0) return path;
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                var bytes = await Http.GetByteArrayAsync(url, cts.Token);
                if (bytes.Length < 100 || bytes.Length > 15_000_000) return null;
                await File.WriteAllBytesAsync(path + ".tmp", bytes);
                File.Move(path + ".tmp", path, true);
                return path;
            }
            catch (Exception ex) { Log.Info("Podcast art: " + ex.Message); return (string?)null; }
        });
    }

    /// <summary>An episode's chapters: its Podcasting 2.0 chapters file, else ID3 CHAP frames at the start of an MP3.</summary>
    public async Task<List<Chapter>> ChaptersAsync(Episode e, CancellationToken ct = default)
    {
        if (_chapters.TryGetValue(e.Id, out var cached)) return cached;
        var list = new List<Chapter>();
        try
        {
            if (e.ChaptersUrl is { } url)
            {
                var json = await GetText(url, ct);
                list = Chapters.ParseJson(json);
            }
            else if (IsMp3(e))
            {
                var head = await Id3HeadAsync(e, ct);
                if (head is not null) list = Chapters.ParseId3(head);
            }
        }
        catch (Exception ex) when (!ct.IsCancellationRequested) { Log.Info("Podcast chapters: " + ex.Message); }
        _chapters[e.Id] = list;
        return list;
    }

    static bool IsMp3(Episode e) => e.AudioType?.Contains("mpeg", StringComparison.OrdinalIgnoreCase) == true || DownloadPlanner.Extension(e.AudioUrl, e.AudioType) == ".mp3";

    /// <summary>The ID3 tag at the start of the file (downloaded, or the first bytes over the network, at most 3 MB).</summary>
    async Task<byte[]?> Id3HeadAsync(Episode e, CancellationToken ct)
    {
        const int Max = 3_000_000;
        if (e.File is { } file && File.Exists(file))
        {
            return await Task.Run(() =>
            {
                using var fs = File.OpenRead(file);
                var header = new byte[10];
                if (fs.Read(header, 0, 10) < 10) return null;
                int len = Chapters.Id3Length(header);
                if (len <= 10 || len > Max) return null;
                var all = new byte[len];
                Array.Copy(header, all, 10);
                int got = 10;
                while (got < len) { int n = fs.Read(all, got, len - got); if (n <= 0) break; got += n; }
                return all;
            }, ct);
        }
        async Task<byte[]> Range(int count)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, e.AudioUrl);
            req.Headers.Range = new RangeHeaderValue(0, count - 1);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(30));
            using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token);
            resp.EnsureSuccessStatusCode();
            // A server that ignores Range sends the whole file: read only what's needed.
            await using var s = await resp.Content.ReadAsStreamAsync(cts.Token);
            var buf = new byte[count];
            int got = 0;
            while (got < count) { int n = await s.ReadAsync(buf.AsMemory(got, count - got), cts.Token); if (n <= 0) break; got += n; }
            return got == count ? buf : buf[..got];
        }
        var head = await Range(10);
        int length = Chapters.Id3Length(head);
        if (length <= 10 || length > Max) return null;
        return await Range(length);
    }
}
