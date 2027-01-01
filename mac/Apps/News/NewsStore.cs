using Arctolite.Core.Apps.News;
using Arctolite.Services;

namespace Arctolite.UI.Apps.News;

/// <summary>
/// Your subscriptions and their stories. Stories are kept per feed (articles/&lt;feed&gt;.json), so saving after a
/// refresh only writes the feeds that changed. Everything here is called on the UI thread; reading, merging and
/// writing happen beside it.
/// </summary>
public sealed class NewsStore
{
    static NewsStore? _shared;
    public static NewsStore Shared => _shared ??= new NewsStore();
    /// <summary>Forgets what's in memory, so the files are read again (the off-screen checks' restart).</summary>
    internal static void Forget() => _shared = null;

    public NewsSettings Settings { get; }
    public NewsSync Sync { get; }
    readonly Debouncer _sync = new(TimeSpan.FromSeconds(12));
    public List<Subscription> Feeds { get; }
    readonly Dictionary<string, List<Article>> _articles = new();
    readonly HashSet<string> _dirty = new(), _busy = new();
    readonly Debouncer _save = new(TimeSpan.FromSeconds(1.5));
    bool _feedsDirty, _settingsDirty;
    int _refreshing;
    Task _writing = Task.CompletedTask;

    /// <summary>Something changed (stories, marks, feeds): the window refreshes its lists.</summary>
    public event Action? Changed;
    /// <summary>Refreshing started or finished.</summary>
    public event Action? RefreshStateChanged;
    public bool IsRefreshing => _refreshing > 0;
    /// <summary>Done once the stored stories are in memory.</summary>
    public Task Loaded { get; }

    static ArctoliteAppInfo Info => NewsApp.Info;
    static string ArticleFile(string id) => Path.Combine("articles", id + ".json");

    NewsStore()
    {
        HtmlDom.MaxDepth = 400; // no feed or page can nest its HTML deep enough to do harm
        Settings = AppHost.Load<NewsSettings>(Info);
        Sync = new NewsSync(this);
        Feeds = AppHost.Load<List<Subscription>>(Info, "subscriptions.json");
        Feeds.RemoveAll(f => string.IsNullOrWhiteSpace(f.Url) || f.Id.Length == 0 || !f.Id.All(char.IsLetterOrDigit));
        foreach (var f in Feeds) { var clean = FeedKeys.Split(f.Url, out var had); if (clean != f.Url) { f.Url = clean; if (had is not null) _ = FeedKeys.Keep(had); MarkDirty(feeds: true); } FeedClient.Trust(f.Url); } // (an address with a password in it, from before)
        Loaded = Load();
    }

    /// <summary>Reads the stories beside the UI thread, so the window is there at once however many there are.</summary>
    async Task Load()
    {
        var ids = Feeds.Select(f => f.Id).ToList();
        var lists = await Task.Run(() =>
        {
            Directory.CreateDirectory(Path.Combine(AppHost.DataDir(Info), "articles"));
            return ids.AsParallel().AsOrdered().WithDegreeOfParallelism(4).Select(id => AppHost.Load<List<Article>>(Info, ArticleFile(id))).ToList();
        });
        for (int i = 0; i < ids.Count; i++) _articles[ids[i]] = lists[i];
        if (ids.Count > 0) Changed?.Invoke();
        _ = Task.Run(RemoteImages.Prune); // pictures not looked at for two weeks
    }

    public IEnumerable<Article> AllArticles => _articles.Values.SelectMany(a => a);
    public List<Article> ArticlesOf(string feedId) => _articles.TryGetValue(feedId, out var l) ? l : _articles[feedId] = new List<Article>();
    public Subscription? Feed(string id) => Feeds.FirstOrDefault(f => f.Id == id);

    public IEnumerable<string> FolderNames =>
        Feeds.Select(f => f.Folder).Where(f => !string.IsNullOrWhiteSpace(f)).Select(f => f!).Concat(Settings.Folders)
            .Distinct(StringComparer.CurrentCultureIgnoreCase).OrderBy(f => f, StringComparer.CurrentCultureIgnoreCase);

    public bool Hidden(Article a) => Settings.Rules.Count > 0 && NewsMerge.IsHidden(a, Settings.Rules);

    public int UnreadCount(string feedId) => ArticlesOf(feedId).Count(a => !a.Read && !Hidden(a));

    // ───────── saving ─────────

    public void MarkDirty(string? feedId = null, bool feeds = false, bool settings = false)
    {
        if (feedId is not null) _dirty.Add(feedId);
        _feedsDirty |= feeds;
        _settingsDirty |= settings;
        _save.Run(Save);
        if (feedId is not null || feeds) SyncSoon();
    }

    /// <summary>A little after the last change, your other Macs hear of it.</summary>
    public void SyncSoon() { if (Settings.SyncFolder is not null) _sync.Run(() => _ = Sync.Run()); }
    public void Tell() => Changed?.Invoke();

    /// <summary>Marks changed: save soon and tell the window.</summary>
    public void Touch(string? feedId = null, bool feeds = false, bool settings = false)
    {
        MarkDirty(feedId, feeds, settings);
        Changed?.Invoke();
    }

    /// <summary>Writes what changed, one save after the other, beside the UI thread.</summary>
    void Save()
    {
        if (_settingsDirty) { AppHost.Save(Info, Settings); _settingsDirty = false; }
        if (_feedsDirty) { AppHost.Save(Info, Feeds, "subscriptions.json"); _feedsDirty = false; }
        if (_dirty.Count == 0) return;
        if (!Loaded.IsCompleted) { _save.Run(Save); return; } // never write a list that isn't read yet
        var write = _dirty.Where(id => Feeds.Any(f => f.Id == id)).Select(id => (id, list: ArticlesOf(id).ToList())).ToList();
        var gone = _dirty.Where(id => Feeds.All(f => f.Id != id)).ToList();
        _dirty.Clear();
        var before = _writing;
        _writing = Task.Run(async () =>
        {
            await before.ConfigureAwait(false);
            foreach (var (id, list) in write) AppHost.Save(Info, list, ArticleFile(id));
            foreach (var id in gone) try { File.Delete(Path.Combine(AppHost.DataDir(Info), ArticleFile(id))); } catch (IOException) { }
        });
    }

    /// <summary>Saves everything and waits for it (the window is closing).</summary>
    public void SaveNow()
    {
        _sync.Cancel(); Sync.Leave();
        _save.Flush();
        try { _writing.Wait(TimeSpan.FromSeconds(20)); } catch (AggregateException e) { Log.Warn("News save: " + e.GetBaseException().Message); }
    }

    // ───────── subscriptions ─────────

    public Subscription? FindByUrl(string url) => Feeds.FirstOrDefault(f => string.Equals(f.Url.TrimEnd('/'), url.TrimEnd('/'), StringComparison.OrdinalIgnoreCase));

    /// <summary>Adds a feed whose address is known to work (with its first stories).</summary>
    public Subscription Add(string url, string? title, string? folder, ParsedFeed? parsed, string? etag = null, string? lastModified = null)
    {
        url = FeedKeys.Split(url, out var had); if (had is not null) _ = FeedKeys.Keep(had); // (a list from another reader may have them in the address)
        var existing = FindByUrl(url);
        if (existing is not null) return existing;
        FeedClient.Trust(url);
        var sub = new Subscription { Url = url, Title = title ?? "", Folder = string.IsNullOrWhiteSpace(folder) ? null : folder, ETag = etag, LastModified = lastModified };
        Feeds.Add(sub);
        var list = ArticlesOf(sub.Id);
        if (parsed is not null)
        {
            Newest(parsed);
            NewsMerge.Merge(sub, list, parsed, Settings.Rules, DateTimeOffset.UtcNow);
            sub.LastChecked = DateTimeOffset.UtcNow;
        }
        // No title of its own: the list shows a short name made from the address (see Subscription.DisplayName).
        Touch(sub.Id, feeds: true);
        return sub;
    }

    /// <summary>
    /// Shows the stories of a feed saved as a file that doesn't say where it lives online. Importing the same file
    /// again updates it.
    /// </summary>
    public Subscription AddLocal(string fileName, ParsedFeed feed)
    {
        var url = Subscription.LocalScheme + Uri.EscapeDataString(fileName.ToLowerInvariant());
        var sub = FindByUrl(url);
        if (sub is null)
        {
            var title = string.IsNullOrWhiteSpace(feed.Title) ? Path.GetFileNameWithoutExtension(fileName) : feed.Title;
            sub = new Subscription { Url = url, Title = title, SiteUrl = feed.SiteUrl };
            Feeds.Add(sub);
        }
        Newest(feed);
        NewsMerge.Merge(sub, ArticlesOf(sub.Id), feed, Settings.Rules, DateTimeOffset.UtcNow);
        sub.LastChecked = DateTimeOffset.UtcNow;
        sub.Error = null;
        Touch(sub.Id, feeds: true);
        return sub;
    }

    public void Remove(Subscription sub)
    {
        Feeds.Remove(sub);
        _articles.Remove(sub.Id); if (Uri.TryCreate(sub.Url, UriKind.Absolute, out var site) && site.Scheme is "http" or "https" && FeedKeys.Ready(site) is not null && Feeds.All(f => !Uri.TryCreate(f.Url, UriKind.Absolute, out var o) || FeedKeys.Site(o) != FeedKeys.Site(site))) _ = FeedKeys.Forget(site); // its site's password goes with the last of its feeds
        Touch(sub.Id, feeds: true);
    }

    /// <summary>
    /// Tidies a feed before it's merged. A huge one is cut to the stories that will be kept: otherwise the ones trimmed last time
    /// would come back as new with every refresh (and, without dates, push out the newest).
    /// </summary>
    static void Newest(ParsedFeed feed)
    {
        // The picture that only counts readers isn't the story's picture: take the first real one.
        foreach (var i in feed.Items)
            if (i.Image is not null && (i.Content ?? i.Summary) is { } html && html.Contains("<img", StringComparison.OrdinalIgnoreCase))
            {
                var all = HtmlDom.Parse(html).Elements("img").Select(n => (Counts: ArticleHtml.IsTracker(n), Url: HtmlSanitizer.SafeUrl(n.Attr("src"), Uri.TryCreate(i.Link, UriKind.Absolute, out var u) ? u : null, image: true))).ToList();
                if (all.Any(x => x.Counts && x.Url == i.Image)) i.Image = all.FirstOrDefault(x => !x.Counts && x.Url?.StartsWith("http", StringComparison.OrdinalIgnoreCase) == true).Url;
            }
        if (feed.Items.Count <= NewsMerge.DefaultKeep) return;
        var keep = feed.Items.Any(i => i.Published is not null)
            ? feed.Items.OrderByDescending(i => i.Published ?? DateTimeOffset.MinValue).Take(NewsMerge.DefaultKeep).ToList()
            : feed.Items.Take(NewsMerge.DefaultKeep).ToList();
        feed.Items.Clear();
        feed.Items.AddRange(keep);
    }

    // ───────── refreshing ─────────

    /// <summary>Refreshes feeds, six at a time. Returns the stories that are new.</summary>
    public async Task<List<(Subscription Feed, Article Story)>> Refresh(IReadOnlyList<Subscription> feeds, CancellationToken ct = default)
    {
        var fresh = new List<(Subscription, Article)>();
        // Feeds imported from a file have nothing to download.
        feeds = feeds.Where(f => !f.IsLocal && _busy.Add(f.Id)).ToList();
        if (feeds.Count == 0) return fresh;
        _refreshing++;
        RefreshStateChanged?.Invoke();
        try
        {
            await Loaded;
            using var gate = new SemaphoreSlim(6);
            await Task.WhenAll(feeds.Select(async sub =>
            {
                await gate.WaitAsync(ct);
                try
                {
                    var r = await FeedClient.Fetch(sub.Url, sub.ETag, sub.LastModified, ct);
                    // Back on the UI thread (the await resumes there): merge and mark.
                    if (Feed(sub.Id) is null) return; // unfollowed while it was downloading
                    sub.LastChecked = DateTimeOffset.UtcNow;
                    sub.Error = null;
                    if (r.NotModified) return;
                    var parsed = r.Feed ?? throw new NotAFeedException("This address doesn't have a feed any more.");
                    var had = ArticlesOf(sub.Id).Select(a => a.Id).ToHashSet();
                    var list = ArticlesOf(sub.Id).ToList();
                    var rules = Settings.Rules.ToList();
                    await Task.Run(() => { Newest(parsed); NewsMerge.Merge(sub, list, parsed, rules, DateTimeOffset.UtcNow); }, ct);
                    if (Feed(sub.Id) is null) return;
                    _articles[sub.Id] = list;
                    sub.ETag = r.ETag;
                    sub.LastModified = r.LastModified;
                    fresh.AddRange(list.Where(a => !had.Contains(a.Id)).Select(a => (sub, a)));
                    MarkDirty(sub.Id);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
                catch (Exception ex)
                {
                    sub.Error = FeedClient.Friendly(ex);
                    Log.Info("News refresh: " + ex.Message);
                }
                finally { gate.Release(); }
            }));
        }
        finally
        {
            foreach (var f in feeds) _busy.Remove(f.Id);
            _refreshing--;
            MarkDirty(feeds: true);
            RefreshStateChanged?.Invoke();
            Changed?.Invoke();
            if (Settings.SyncFolder is not null) { _sync.Cancel(); await Sync.Run(); } // what you've read elsewhere is read here too
        }
        return fresh;
    }
}
