using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Arctolite.Core.Apps.Podcasts;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Podcasts;

/// <summary>Arctolite Podcasts' settings and listening state (settings.json).</summary>
public sealed class PodcastSettings : IAppLookSettings
{
    /// <summary>Hosts with a name and password in the Keychain (only which ones: "https://feeds.example.com:443").</summary>
    public List<string> Logins { get; set; } = new();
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
    /// <summary>Two-letter country for the charts and search (null: the Mac's region).</summary>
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

    // ── 1.2.0 ──
    /// <summary>Episodes with a star (ids).</summary>
    public HashSet<string> Starred { get; set; } = new();
    /// <summary>Your playlists: episodes put in by hand, or rules that fill them.</summary>
    public List<EpisodeList> Playlists { get; set; } = new();
    /// <summary>What's set for single shows (by the show's id).</summary>
    public Dictionary<string, ShowExtra> Extras { get; set; } = new();
    /// <summary>Jump over the pauses in the talk (downloaded episodes; what you stream is downloaded for it).</summary>
    public bool TrimSilence { get; set; }
    /// <summary>Quiet voices louder, loud ones not.</summary>
    public bool VoiceBoost { get; set; }
    public int SkipBack { get; set; } = 15;
    public int SkipForward { get; set; } = 30;
    /// <summary>Up Next is empty: go on with the show's next episode.</summary>
    public bool ContinueShow { get; set; }
    /// <summary>Look for new episodes with the window closed (the icon in the menu bar stays).</summary>
    public bool Background { get; set; }
    /// <summary>0 newest episode first, 1 by name, 2 when followed.</summary>
    public int LibrarySort { get; set; }
    /// <summary>Seconds listened, and seconds saved by speed and trimmed pauses.</summary>
    public double Listened { get; set; }
    public double Saved { get; set; }
    public DateTimeOffset? ListenedSince { get; set; }
}

/// <summary>What's set for one show.</summary>
public sealed class ShowExtra
{
    /// <summary>The language its transcripts are made in ("de-DE"); null: the Mac's.</summary>
    public string? Spoken { get; set; }
    /// <summary>Tell about new episodes.</summary>
    public bool Notify { get; set; }
    /// <summary>New episodes go to Up Next by themselves.</summary>
    public bool UpNext { get; set; }
    /// <summary>Seconds to leave out at the start and the end (an intro, the credits).</summary>
    public double SkipStart { get; set; }
    public double SkipEnd { get; set; }
    /// <summary>Of its own (null: as everywhere).</summary>
    public bool? TrimSilence { get; set; }
    public bool? VoiceBoost { get; set; }
}

/// <summary>A playlist: episodes in your order, or (<see cref="Smart"/>) every episode the rules let in.</summary>
public sealed class EpisodeList
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];
    public string Name { get; set; } = "";
    public bool Smart { get; set; }
    public List<string> Episodes { get; set; } = new();
    /// <summary>0 any, 1 unplayed, 2 in progress, 3 played.</summary>
    public int State { get; set; }
    public bool Downloaded { get; set; }
    public bool Starred { get; set; }
    public bool Video { get; set; }
    /// <summary>Only these shows (ids; none: every show you follow).</summary>
    public List<string> Shows { get; set; } = new();
    /// <summary>Published in the last days (0: whenever).</summary>
    public int Days { get; set; }
    /// <summary>At most and at least this long, in minutes (0: any length).</summary>
    public int MaxMinutes { get; set; }
    public int MinMinutes { get; set; }
    public bool OldestFirst { get; set; }

    public bool Lets(Episode e, ISet<string> starred, DateTimeOffset now) =>
        (State switch { 1 => !e.Played, 2 => !e.Played && e.Position > 5, 3 => e.Played, _ => true }) && (!Downloaded || e.File is not null) && (!Starred || starred.Contains(e.Id)) && (!Video || PodcastStore.IsVideo(e))
        && (Shows.Count == 0 || Shows.Contains(e.PodcastId)) && (Days <= 0 || e.Published >= now.AddDays(-Days)) && (MaxMinutes <= 0 || e.Duration > 0 && e.Duration <= MaxMinutes * 60) && (MinMinutes <= 0 || e.Duration >= MinMinutes * 60);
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
    const int MostKept = 400;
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
    /// <summary>Shows you don't follow, but of whose episodes something is kept (started, played, downloaded, starred, in a list).</summary>
    public List<Podcast> Others { get; private set; } = new();
    /// <summary>Shows being looked at, not followed: their episodes can be played and queued too.</summary>
    readonly List<(Podcast Show, List<Episode> Episodes)> _looked = new();
    public Dictionary<string, DownloadJob> Downloads { get; } = new();
    public bool Loaded { get; private set; }
    /// <summary>The window is closed: nothing new starts.</summary>
    public bool Closed { get; set; }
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

    static HttpClient Http => PodcastWeb.Http;

    public PodcastStore(ArctoliteAppInfo app)
    {
        _app = app;
        _ui = Dispatcher.UIThread;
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
        var (shows, others, eps, marks) = await Task.Run(() =>
        {
            var shows = AppHost.Load<List<Podcast>>(_app, "shows.json");
            var others = AppHost.Load<List<Podcast>>(_app, "others.json");
            var marks = AppHost.Load<BookmarkList>(_app, "bookmarks.json");
            marks.Items ??= new();
            var eps = new Dictionary<string, List<Episode>>();
            foreach (var s in shows.Concat(others))
            {
                var file = Path.Combine(EpisodesDir, s.Id + ".json");
                try { eps[s.Id] = File.Exists(file) ? JsonSerializer.Deserialize<List<Episode>>(File.ReadAllText(file), Json) ?? new() : new(); }
                catch (Exception ex) { Log.Warn("Podcast episodes: " + ex.Message); eps[s.Id] = new(); }
            }
            return (shows, others, eps, marks);
        });
        Shows = shows;
        Others = others;
        foreach (var s in shows) PodcastWeb.Trust(s.FeedUrl);
        PodcastLogins.Start(Settings.Logins ??= new());
        foreach (var s in shows.Where(s => s.FeedUrl.Contains('@')).ToList()) { var clean = PodcastLogins.Take(s.FeedUrl); if (clean == s.FeedUrl) continue; s.FeedUrl = clean; await KeepLogin(s); if (eps.TryGetValue(s.Id, out var old)) PodcastLogins.Clean(old); MarkDirty(s.Id); } // from before there was the Keychain for it
        Bookmarks = marks;
        _episodes.Clear();
        _byId.Clear();
        foreach (var (id, list) in eps)
        {
            _episodes[id] = list;
            foreach (var e in list) _byId[e.Id] = e;
        }
        // Downloads whose file has gone (deleted outside the app) stream again.
        foreach (var e in _byId.Values.Where(e => e.File is not null && !File.Exists(e.File)).ToList()) { e.File = null; DropMade(e); MarkDirty(e.PodcastId); }
        TidyOthers();
        Loaded = true;
        Changed?.Invoke();
    }

    public IReadOnlyList<Episode> EpisodesOf(string showId) => _episodes.TryGetValue(showId, out var l) ? l : Array.Empty<Episode>();
    public IEnumerable<Episode> AllEpisodes => _byId.Values;
    /// <summary>Episodes of the shows you follow (<see cref="AllEpisodes"/> has kept ones of others too).</summary>
    public IEnumerable<Episode> FollowedEpisodes => Shows.SelectMany(s => EpisodesOf(s.Id));
    public Episode? Episode(string? id) => id is not null && _byId.TryGetValue(id, out var e) ? e : null;
    public Podcast? Show(string? id) => Shows.FirstOrDefault(s => s.Id == id) ?? Others.FirstOrDefault(s => s.Id == id) ?? _looked.FirstOrDefault(p => p.Show.Id == id).Show;
    public bool Follows(Podcast s) => Shows.Contains(s);
    public ShowExtra Extra(string showId) => Settings.Extras.TryGetValue(showId, out var x) ? x : new();
    public void SetExtra(string showId, Action<ShowExtra> change) { if (!Settings.Extras.TryGetValue(showId, out var x)) x = Settings.Extras[showId] = new(); change(x); SaveSettingsSoon(); }
    public static bool IsVideo(Episode e) => e.AudioType?.StartsWith("video/", StringComparison.OrdinalIgnoreCase) == true || DownloadPlanner.Extension(e.AudioUrl, e.AudioType) is ".mp4" or ".m4v" or ".mov";

    // ───────── episodes of shows you don't follow ─────────

    /// <summary>
    /// Something is about to be remembered about an episode (its place, a download, a star, Up Next…). Of a show you don't
    /// follow it's kept with its show from now on; of one you follow it is already.
    /// </summary>
    public void Keep(Episode e)
    {
        if (_byId.ContainsKey(e.Id)) return; var show = Show(e.PodcastId); if (show is null) return;
        if (!Shows.Contains(show) && !Others.Contains(show)) Others.Add(show);
        if (!_episodes.TryGetValue(show.Id, out var list)) list = _episodes[show.Id] = new(); list.Add(e); _byId[e.Id] = e; e.IsNew = false; MarkDirty(show.Id);
    }
    HashSet<string> Wanted() { var w = new HashSet<string>(Settings.Queue); w.UnionWith(Settings.Starred); foreach (var l in Settings.Playlists) w.UnionWith(l.Episodes); if (Settings.NowPlaying is { } n) w.Add(n); w.UnionWith(Bookmarks.Items.Select(b => b.EpisodeId)); return w; }
    /// <summary>Forgets kept episodes nothing is remembered about any more, and shows without any.</summary>
    void TidyOthers()
    {
        var wanted = Wanted();
        foreach (var s in Others.ToList())
        {
            if (Shows.Any(f => f.Id == s.Id)) { Others.Remove(s); continue; } if (!_episodes.TryGetValue(s.Id, out var list)) list = _episodes[s.Id] = new();
            foreach (var e in list.Where(e => e.File is null && !e.Played && e.Position <= 5 && !wanted.Contains(e.Id)).ToList()) { list.Remove(e); _byId.Remove(e.Id); }
            if (list.Count > 0) continue; Others.Remove(s); _episodes.Remove(s.Id); try { File.Delete(Path.Combine(EpisodesDir, s.Id + ".json")); } catch (IOException) { }
        }
    }
    /// <summary>What's known about a show's episodes goes into a fresh list of them (the same objects, so a page and the player agree).</summary>
    void TakeOver(Podcast show, List<Episode> eps)
    {
        var had = Others.FirstOrDefault(o => PodcastOpml.Key(o.FeedUrl) == PodcastOpml.Key(show.FeedUrl)) ?? _looked.FirstOrDefault(p => PodcastOpml.Key(p.Show.FeedUrl) == PodcastOpml.Key(show.FeedUrl)).Show; if (had is null) { _looked.Insert(0, (show, eps)); if (_looked.Count > 12) _looked.RemoveAt(12); return; }
        show.Id = had.Id; int at = Others.IndexOf(had); if (at >= 0) Others[at] = show; _looked.RemoveAll(p => p.Show.Id == had.Id);
        for (int i = 0; i < eps.Count; i++) if (_byId.TryGetValue(eps[i].Id, out var known)) { known.Notes = eps[i].Notes ?? known.Notes; known.TranscriptUrl = eps[i].TranscriptUrl ?? known.TranscriptUrl; known.TranscriptType = eps[i].TranscriptType ?? known.TranscriptType; known.ChaptersUrl = eps[i].ChaptersUrl ?? known.ChaptersUrl; known.AudioUrl = eps[i].AudioUrl; eps[i] = known; } else eps[i].PodcastId = had.Id;
        _looked.Insert(0, (show, eps));
    }

    // ───────── stars and playlists ─────────

    public bool IsStarred(Episode e) => Settings.Starred.Contains(e.Id);
    public void Star(Episode e, bool on) { if (on) { Keep(e); Settings.Starred.Add(e.Id); } else Settings.Starred.Remove(e.Id); SaveSettingsSoon(); Changed?.Invoke(); }
    public List<Episode> InList(EpisodeList l)
    {
        if (!l.Smart) return l.Episodes.Select(Episode).OfType<Episode>().ToList(); var now = DateTimeOffset.UtcNow;
        var all = (l.Shows.Count > 0 || l.Starred || l.Downloaded || l.State >= 2 ? AllEpisodes : FollowedEpisodes).Where(e => l.Lets(e, Settings.Starred, now)); return (l.OldestFirst ? all.OrderBy(e => e.Published) : all.OrderByDescending(e => e.Published)).Take(1000).ToList();
    }
    public void ListsChanged() { SaveSettingsSoon(); Changed?.Invoke(); }
    public Podcast? ShowOf(Episode e) => Show(e.PodcastId);
    public bool IsFollowed(string feedUrl) => Shows.Any(s => PodcastOpml.Key(s.FeedUrl) == PodcastOpml.Key(feedUrl));
    public Podcast? FollowedByFeed(string feedUrl) => Shows.FirstOrDefault(s => PodcastOpml.Key(s.FeedUrl) == PodcastOpml.Key(feedUrl));

    public void MarkDirty(string showId) { _dirty.Add(showId); _saveTimer.Stop(); _saveTimer.Start(); }
    public void SaveSettingsSoon() { _saveTimer.Stop(); _saveTimer.Start(); }

    /// <summary>Writes the shows, changed episode lists and settings.</summary>
    public void SaveNow()
    {
        AppHost.Save(_app, Shows, "shows.json");
        AppHost.Save(_app, Others, "others.json");
        foreach (var id in _dirty.ToList())
        {
            if (!_episodes.TryGetValue(id, out var list)) continue;
            try
            {
                Storage.Put(Path.Combine(EpisodesDir, id + ".json"), JsonSerializer.SerializeToUtf8Bytes(list, Json));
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
        using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
        var final = resp.RequestMessage?.RequestUri ?? new Uri(url);
        if (resp.StatusCode == HttpStatusCode.NotModified) return new(null, etag, lastModified, final, true);
        resp.EnsureSuccessStatusCode();
        // Feeds over 40 MB aren't podcast feeds (or aren't worth it).
        var body = await PodcastWeb.ReadCapped(resp, 40_000_000, "The feed is too big.", cts.Token).ConfigureAwait(false);
        return new(body, resp.Headers.ETag?.ToString(), resp.Content.Headers.LastModified?.ToString("R"), final, false);
    }

    /// <summary>Downloads and reads a feed without following it (for the show page from Discover).</summary>
    public async Task<(Podcast show, List<Episode> episodes)> PreviewAsync(string feedUrl, DirectoryShow? from = null, CancellationToken ct = default)
    {
        var f = await FetchFeed(feedUrl, null, null, ct);
        var parsed = await Task.Run(() => PodcastFeed.Parse(f.Body!, f.FinalUri), ct);
        var show = new Podcast { FeedUrl = feedUrl, ItunesId = from?.Id is > 0 ? from.Id : null, ArtworkUrl = from?.Artwork, ETag = f.ETag, LastModified = f.LastModified, LastChecked = DateTimeOffset.UtcNow };
        var eps = new List<Episode>();
        PodcastLibrary.Merge(show, eps, parsed, DateTimeOffset.UtcNow, firstFetch: true, MostKept); PodcastLogins.Clean(eps);
        if (from?.Artwork is { } art && string.IsNullOrEmpty(show.ArtworkUrl)) show.ArtworkUrl = art;
        if (string.IsNullOrEmpty(show.Title) && from is not null) show.Title = from.Title;
        if (!IsFollowed(feedUrl)) TakeOver(show, eps);
        return (show, eps);
    }

    /// <summary>Follows a show (from a preview, or fetched now).</summary>
    public async Task<Podcast> FollowAsync(string feedUrl, (Podcast show, List<Episode> episodes)? preview = null, DirectoryShow? from = null)
    {
        if (FollowedByFeed(feedUrl) is { } existing) return existing;
        var (show, eps) = preview ?? await PreviewAsync(feedUrl, from);
        if (FollowedByFeed(feedUrl) is { } raced) return raced;
        foreach (var e in eps) e.PodcastId = show.Id;
        // What you had started, downloaded or starred before you followed it stays, also when it has left the feed.
        eps.AddRange(EpisodesOf(show.Id).Where(k => !eps.Any(e => e.Id == k.Id)));
        Others.RemoveAll(o => o.Id == show.Id);
        _looked.RemoveAll(p => p.Show.Id == show.Id);
        Shows.Add(show);
        _episodes[show.Id] = eps;
        foreach (var e in eps) _byId[e.Id] = e;
        MarkDirty(show.Id);
        Changed?.Invoke();
        await KeepLogin(show);
        _ = AutoDownloadAsync(new[] { show });
        return show;
    }

    /// <summary>The name and password a show was opened with go to the Keychain.</summary>
    public async Task KeepLogin(Podcast show)
    {
        if (!PodcastLogins.Has(show.FeedUrl)) return; bool no = false; var o = await Task.Run(() => PodcastLogins.Keep(show.FeedUrl, out no)); if (no) Message?.Invoke("macOS didn't put the password in the Keychain. It's only known until you quit.");
        if (o is not null && !Settings.Logins.Contains(o)) { Settings.Logins.Add(o); SaveSettingsSoon(); }
    }

    public void Unfollow(Podcast show)
    {
        // Starred episodes and those in a playlist of yours stay, as ones of a show you don't follow.
        var lists = Settings.Playlists.SelectMany(l => l.Episodes).Concat(Settings.Starred).ToHashSet();
        var stay = new List<Episode>();
        foreach (var e in EpisodesOf(show.Id).ToList())
        {
            CancelDownload(e);
            if (e.File is not null) { RemoveFile(e.File); e.File = null; e.Downloaded = null; DropMade(e); }
            if (lists.Contains(e.Id)) { e.IsNew = false; stay.Add(e); } else _byId.Remove(e.Id);
        }
        Shows.Remove(show);
        if (Settings.Logins.Count > 0) foreach (var o in Settings.Logins.Where(o => !Shows.Any(s => Uri.TryCreate(s.FeedUrl, UriKind.Absolute, out var u) && PodcastLogins.Origin(u) == o)).ToList()) { Settings.Logins.Remove(o); _ = Task.Run(() => PodcastLogins.Forget(o)); } // the last show from there
        Settings.Extras.Remove(show.Id);
        if (Bookmarks.RemoveShow(show.Id) > 0) _bookmarksDirty = true;
        if (stay.Count > 0) { show.NewCount = 0; Others.Add(show); _episodes[show.Id] = stay; MarkDirty(show.Id); }
        else { _episodes.Remove(show.Id); try { File.Delete(Path.Combine(EpisodesDir, show.Id + ".json")); } catch { } }
        var q = new UpNextQueue(Settings.Queue);
        q.Prune(id => _byId.ContainsKey(id));
        Settings.Queue = q.Items.ToList();
        SaveNow();
        Changed?.Invoke();
    }

    /// <summary>Episodes that came since the window last looked (it tells about them and empties this).</summary>
    public List<Episode> Arrived { get; } = new();

    /// <summary>Refreshes one show; returns how many new episodes arrived.</summary>
    public async Task<int> RefreshAsync(Podcast show, CancellationToken ct = default)
    {
        try
        {
            var f = await FetchFeed(show.FeedUrl, show.ETag, show.LastModified, ct);
            show.LastChecked = DateTimeOffset.UtcNow;
            if (f.NotModified) { show.Error = null; return 0; }
            var parsed = await Task.Run(() => PodcastFeed.Parse(f.Body!, f.FinalUri), ct);
            if (!Shows.Contains(show)) return 0;
            if (parsed.NewFeedUrl is { } moved && Uri.TryCreate(moved, UriKind.Absolute, out var mu) && mu.Scheme is "http" or "https" && PodcastOpml.Key(moved) != PodcastOpml.Key(show.FeedUrl) && Arctolite.Core.Apps.AI.NetGuard.IsPublicUrl(moved))
            {
                show.FeedUrl = PodcastLogins.Strip(mu.AbsoluteUri, out _);
                show.ETag = show.LastModified = null;
            }
            else { show.ETag = f.ETag; show.LastModified = f.LastModified; }
            var list = _episodes.TryGetValue(show.Id, out var l) ? l : _episodes[show.Id] = new();
            var before = list.ToList();
            int added = PodcastLibrary.Merge(show, list, parsed, DateTimeOffset.UtcNow, firstFetch: false, MostKept); PodcastLogins.Clean(list);
            var wanted = Wanted(); // the oldest ones are forgotten, but not what's in a list of yours
            list.AddRange(before.Where(e => wanted.Contains(e.Id) && !list.Contains(e)));
            var ids = before.Select(e => e.Id).ToHashSet(); if (added > 0) Arrived.AddRange(list.Where(e => e.IsNew && !ids.Contains(e.Id)));
            var now = list.Select(e => e.Id).ToHashSet(); foreach (var id in ids.Where(id => !now.Contains(id))) _byId.Remove(id);
            foreach (var e in list) _byId[e.Id] = e;
            show.Error = null;
            MarkDirty(show.Id);
            return added;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            show.Error = PodcastWeb.Kind(ex);
            show.LastChecked = DateTimeOffset.UtcNow;
            Log.Info("Podcast refresh: " + ex.Message);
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
        Keep(e);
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
        if (PodcastWeb.Reroute is { } other) url = other(url);
        using var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        return Encoding.UTF8.GetString(await PodcastWeb.ReadCapped(resp, 12_000_000, "The answer is too big.", cts.Token).ConfigureAwait(false));
    }

    public async Task<List<DirectoryShow>> SearchAsync(string term, CancellationToken ct = default)
    {
        // A feed address typed into search follows that feed directly.
        var json = await GetText(PodcastDirectory.SearchUrl(term, Country), ct);
        return await Task.Run(() => PodcastDirectory.ParseSearch(json), ct);
    }

    /// <summary>Single episodes from Apple's directory.</summary>
    public async Task<List<FoundEpisode>> SearchEpisodesAsync(string term, CancellationToken ct = default)
    {
        var json = await GetText("https://itunes.apple.com/search?media=podcast&entity=podcastEpisode&limit=60&country=" + Country + "&term=" + Uri.EscapeDataString(term.Trim()), ct);
        return await Task.Run(() => FoundEpisode.Parse(json), ct);
    }

    /// <summary>The episode a search found: from its show's feed when it's still there, else as Apple tells about it.</summary>
    public async Task<Episode> OpenFoundAsync(FoundEpisode f)
    {
        Podcast show; IReadOnlyList<Episode> eps; if (FollowedByFeed(f.FeedUrl) is { } mine) { show = mine; eps = EpisodesOf(mine.Id); } else { var p = await PreviewAsync(f.FeedUrl, new DirectoryShow(f.ShowId, f.Show, "", f.FeedUrl, f.Artwork, null)); show = p.show; eps = p.episodes; }
        if ((eps.FirstOrDefault(e => f.Guid.Length > 0 && e.Guid == f.Guid) ?? eps.FirstOrDefault(e => e.AudioUrl == f.Url) ?? eps.FirstOrDefault(e => e.Title == f.Title && Math.Abs((e.Published - f.Published).TotalDays) < 3)) is { } hit) return hit;
        var id = PodcastLibrary.EpisodeId(show.FeedUrl, f.Guid.Length > 0 ? f.Guid : f.Url); if (Episode(id) is { } known) return known;
        return new Episode { Id = id, PodcastId = show.Id, Guid = f.Guid, Title = f.Title, Published = f.Published, Duration = f.Seconds, AudioUrl = f.Url, AudioType = f.Type, Notes = f.Text, Image = null };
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

    /// <summary>The top shows of one of Apple's categories (only the older chart has those).</summary>
    public async Task<List<DirectoryShow>> TopInAsync(int genre, CancellationToken ct = default) => PodcastDirectory.ParseLegacyTop(await GetText(PodcastDirectory.LegacyTopUrl(Country, 100, genre), ct));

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
        var feeds = PodcastOpml.Import(text, Shows.Select(s => s.FeedUrl)).Select(f => f with { Url = PodcastLogins.Take(f.Url) }).ToList();
        int ok = 0, failed = 0;
        foreach (var f in feeds) PodcastWeb.Trust(f.Url); // it's your own file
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
            catch (Exception ex) { failed++; Log.Info("OPML import: " + ex.Message); }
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
        Keep(e);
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

    /// <summary>Deletes a download of ours (it can be downloaded again); never a file from anywhere else, and an emptied folder with it.</summary>
    void RemoveFile(string path)
    {
        try
        {
            if (!Path.GetFullPath(path).StartsWith(DownloadsDir + "/", StringComparison.Ordinal)) return;
            File.Delete(path);
            var folder = Path.GetDirectoryName(path)!;
            if (folder != DownloadsDir && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { Log.Info("Delete download: " + ex.Message); }
    }

    /// <summary>Removes a download (it streams again) and stops it being downloaded automatically again.</summary>
    public void DeleteDownload(Episode e, bool byUser = true)
    {
        CancelDownload(e);
        if (e.File is null) return;
        RemoveFile(e.File);
        e.File = null;
        e.Downloaded = null;
        DropMade(e);
        if (byUser) Settings.NoAutoDownload.Add(e.Id);
        MarkDirty(e.PodcastId);
        DownloadChanged?.Invoke(e);
        Changed?.Invoke();
    }

    async Task RunDownload(DownloadJob job, string dest)
    {
        var e = job.Episode;
        string? part = null;
        try
        {
            await _downloadGate.WaitAsync(job.Cancel.Token);
            try
            {
                job.Started = true;
                await _ui.InvokeAsync(() => DownloadChanged?.Invoke(e));
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                part = dest + ".part";
                using var resp = await Http.GetAsync(e.AudioUrl, HttpCompletionOption.ResponseHeadersRead, job.Cancel.Token);
                resp.EnsureSuccessStatusCode();
                if (resp.Content.Headers.ContentLength is { } len && len > 0) job.Total = len;
                await using (var src = await resp.Content.ReadAsStreamAsync(job.Cancel.Token))
                await using (var dst = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true))
                {
                    var buf = new byte[1 << 16];
                    long lastReport = 0;
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    int n;
                    // A server that stops sending doesn't hold the place in the queue for ever.
                    using var silence = CancellationTokenSource.CreateLinkedTokenSource(job.Cancel.Token);
                    async Task<int> Next()
                    {
                        silence.CancelAfter(TimeSpan.FromSeconds(60));
                        try { return await src.ReadAsync(buf, silence.Token); }
                        catch (OperationCanceledException) when (!job.Cancel.IsCancellationRequested) { throw new IOException("The connection went quiet."); }
                    }
                    long space = Space(dest);
                    while ((n = await Next()) > 0)
                    {
                        if (job.Received + n > space) throw new IOException("The disk is almost full.");
                        await dst.WriteAsync(buf.AsMemory(0, n), job.Cancel.Token);
                        job.Received += n;
                        if (sw.ElapsedMilliseconds - lastReport > 250)
                        {
                            lastReport = sw.ElapsedMilliseconds;
                            _ui.Post(() => DownloadChanged?.Invoke(e), DispatcherPriority.Background);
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
                Message?.Invoke("Couldn't download “" + e.Title + "”: " + PodcastWeb.Kind(ex));
            });
        }
        finally
        {
            if (part is not null) { try { File.Delete(part); } catch { } }
            if (job.Cancel.IsCancellationRequested) await _ui.InvokeAsync(() => { Downloads.Remove(e.Id); DownloadChanged?.Invoke(e); });
        }
    }

    /// <summary>How much may be written (half a gigabyte stays free).</summary>
    static long Space(string at) { try { return new DriveInfo(at).AvailableFreeSpace - (512L << 20); } catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException) { return long.MaxValue; } }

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

    /// <summary>Downloads each show's newest episodes (the setting), on unmetered networks unless allowed.</summary>
    public async Task AutoDownloadAsync(IEnumerable<Podcast> shows)
    {
        if (Settings.AutoDownload <= 0) return;
        // Not on a costly network or on battery, unless you allowed it (Low Power Mode: only with both allowed).
        if (!Arctolite.Core.Power.RefreshPolicy.MayDownloadBulk(await MacPower.Facts(), allowMetered: !Settings.AutoDownloadUnmeteredOnly, allowBattery: !Settings.AutoDownloadOnAcOnly) || Closed) return;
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
                using var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cts.Token);
                resp.EnsureSuccessStatusCode();
                var bytes = await PodcastWeb.ReadCapped(resp, 15_000_000, "The picture is too big.", cts.Token);
                if (bytes.Length < 100) return null;
                Storage.Put(path, bytes);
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
            else if (DownloadPlanner.Extension(e.AudioUrl, e.AudioType) is ".m4a" or ".m4b" or ".mp4" or ".m4v" or ".mov")
            {
                // Apple's own reader asks for the few parts of the file it needs.
                bool file = e.File is { } f && File.Exists(f); var where = file ? e.File! : await PodcastWeb.PlayableAsync(e.AudioUrl);
                list = Chapters.Normalise((await Task.Run(() => Pod.ChaptersIn(where, file, PodcastWeb.Agent), ct)).Select((c, i) => new Chapter(c.At, c.Title.Trim() is { Length: > 0 } t ? t : $"Chapter {i + 1}")).ToList());
            }
        }
        catch (Exception ex) when (!ct.IsCancellationRequested) { Log.Info("Podcast chapters: " + ex.Message); }
        _chapters[e.Id] = list;
        return list;
    }

    readonly Dictionary<string, List<Cue>> _transcripts = new();
    /// <summary>What's said in an episode, from the text its show offers. Throws when it can't be had; empty when there's nothing readable in it.</summary>
    public async Task<List<Cue>> TranscriptAsync(Episode e, CancellationToken ct = default)
    {
        if (_transcripts.TryGetValue(e.Id, out var had)) return had; if (HasMade(e) && await Task.Run(() => LoadMade(e), ct) is { Count: > 0 } mine) return _transcripts[e.Id] = mine; if (e.TranscriptUrl is not { } url) return [];
        var text = await GetText(url, ct); var cues = await Task.Run(() => Transcript.Parse(text, e.TranscriptType, url), ct); if (cues.Count > 0) _transcripts[e.Id] = cues; if (_transcripts.Count > 8) _transcripts.Remove(_transcripts.Keys.First()); return cues;
    }

    // Transcripts this Mac made. Each lies in a file of its own and goes when its episode's download does (their times fit that very file).
    string MadeDir => Path.Combine(Dir, "transcripts"); string MadeFile(Episode e) => Path.Combine(MadeDir, e.Id + ".json");
    internal sealed class Made { public string Language { get; set; } = ""; public List<Cue> Cues { get; set; } = new(); }
    /// <summary>Whether this Mac made a transcript of it.</summary>
    public bool HasMade(Episode e) => File.Exists(MadeFile(e));
    List<Cue> LoadMade(Episode e) { try { return JsonSerializer.Deserialize<Made>(File.ReadAllText(MadeFile(e)), AppHost.Json)?.Cues ?? []; } catch (Exception x) when (x is IOException or UnauthorizedAccessException or JsonException) { return []; } }
    public void SaveMade(Episode e, string language, List<Cue> cues) { Directory.CreateDirectory(MadeDir); Storage.Put(MadeFile(e), JsonSerializer.SerializeToUtf8Bytes(new Made { Language = language, Cues = cues }, AppHost.Json)); _transcripts.Remove(e.Id); }
    public void DropMade(Episode e) { bool had = HasMade(e); try { if (had) File.Delete(MadeFile(e)); } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { } if (had) _transcripts.Remove(e.Id); DownloadGone?.Invoke(e); }
    /// <summary>An episode's file went, and with it the transcript made from it.</summary>
    public event Action<Episode>? DownloadGone;

    readonly Dictionary<string, double[]> _pauses = new();
    /// <summary>The pauses in a downloaded episode (found once, kept while the app runs); null when there's no file or it can't be read.</summary>
    public async Task<double[]?> PausesAsync(Episode e, CancellationToken stop)
    {
        if (_pauses.TryGetValue(e.Id, out var had)) return had; if (e.File is not { } f || !File.Exists(f)) return null;
        var p = await Task.Run(() => Pod.Silences(f, stop)); if (p is not null) _pauses[e.Id] = p; return p;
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
