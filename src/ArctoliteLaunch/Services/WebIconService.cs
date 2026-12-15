using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Arctolite.Core.Icons;
using Arctolite.ViewModels;

namespace Arctolite.Services;

/// <summary>
/// Icons from iOS Icon Gallery and AppIcons.co, only ever on the person's own action: iOS Icon Gallery's search list
/// (cached a week), thumbnails and pictures (cached), every request at least a second apart, from the sites' image
/// servers only. A chosen icon is saved per app in the data folder's WebIcons folder as a PNG (App Store squares get
/// the iOS squircle shape) with where it came from in webicons.json. Nothing is bundled, shared or put in backups:
/// backups hold settings only, never the pictures.
/// </summary>
public static class WebIconService
{
    public static string Dir => Path.Combine(Storage.DataDir, "WebIcons");
    static string CacheDir => Path.Combine(Dir, "Cache");
    static string StoreFile => Path.Combine(Storage.DataDir, "webicons.json");
    static string IndexFile => Path.Combine(CacheDir, "iosicongallery-search.json");

    static readonly RequestPacer Pacer = new(WebIcons.MinInterval);
    static readonly SemaphoreSlim OneAtATime = new(1, 1);
    static readonly HttpClient Http = CreateHttp();

    static HttpClient CreateHttp()
    {
        var h = new HttpClient(new SocketsHttpHandler { AutomaticDecompression = System.Net.DecompressionMethods.All, AllowAutoRedirect = true, MaxAutomaticRedirections = 3 }) { Timeout = TimeSpan.FromSeconds(20) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd($"Arctolite/{Storage.Version} (personal icon picker)");
        return h;
    }

    // ----- the store (notice + credits) -----

    static WebIconStore? _store;
    static readonly object StoreLock = new();

    public static WebIconStore Store
    {
        get
        {
            lock (StoreLock)
            {
                if (_store is not null) return _store;
                string? json = null;
                try { if (File.Exists(StoreFile)) json = File.ReadAllText(StoreFile); } catch (Exception ex) { Log.Info("Web icons: " + ex.Message); }
                return _store = WebIconStore.Parse(json);
            }
        }
    }

    public static void SaveStore()
    {
        string json;
        lock (StoreLock) json = Store.Serialize();
        _ = Task.Run(() =>
        {
            try
            {
                lock (StoreLock)
                {
                    var tmp = StoreFile + ".tmp";
                    File.WriteAllText(tmp, json);
                    File.Move(tmp, StoreFile, true);
                }
            }
            catch (Exception ex) { Log.Warn("Web icons save: " + ex.Message); }
        });
    }

    public static WebIconCredit? CreditFor(string appId) => Store.Credits.TryGetValue(appId, out var c) ? c : null;

    // ----- network (paced, one at a time) -----

    static readonly AsyncLocal<bool> _cacheOnly = new();

    /// <summary>
    /// From here on in this async flow, nothing is downloaded: only what's cached (or bundled) is used. The interactive
    /// tutorial's "Change icon" demo previews the iOS icon this way. Call it at the top of an async method: the change
    /// stays inside that method's flow.
    /// </summary>
    public static void UseCacheOnly() => _cacheOnly.Value = true;

    static async Task<byte[]?> GetAsync(string url, long max, CancellationToken ct)
    {
        if (_cacheOnly.Value) return null;
        await OneAtATime.WaitAsync(ct);
        try
        {
            await Pacer.WaitAsync(ct);
            using var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!resp.IsSuccessStatusCode) { Log.Info($"Web icons: {(int)resp.StatusCode} for {url}"); return null; }
            if (resp.Content.Headers.ContentLength is long len && len > max) return null;
            await using var s = await resp.Content.ReadAsStreamAsync(ct);
            using var ms = new MemoryStream();
            var buf = new byte[81920];
            int n;
            while ((n = await s.ReadAsync(buf, ct)) > 0)
            {
                ms.Write(buf, 0, n);
                if (ms.Length > max) return null;
            }
            return ms.ToArray();
        }
        finally { OneAtATime.Release(); }
    }

    static string Hash(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)))[..20].ToLowerInvariant();

    static List<GalleryEntry>? _index;

    /// <summary>iOS Icon Gallery's search list: from memory, the cached copy (under a week old), or loaded once.</summary>
    public static async Task<List<GalleryEntry>> GalleryIndexAsync(CancellationToken ct = default)
    {
        if (_index is { Count: > 0 }) return _index;
        var cached = await Task.Run(() =>
        {
            try { return File.Exists(IndexFile) ? (File.ReadAllText(IndexFile), File.GetLastWriteTimeUtc(IndexFile)) : ((string, DateTime)?)null; }
            catch { return null; }
        }, ct);
        if (cached is { } c && DateTime.UtcNow - c.Item2 < WebIcons.IndexMaxAge)
        {
            var list = await Task.Run(() => WebIcons.ParseGalleryIndex(c.Item1), ct);
            if (list.Count > 0) return _index = list;
        }
        try
        {
            var bytes = await GetAsync(WebIcons.GallerySearchIndexUrl, 20_000_000, ct);
            if (bytes is not null)
            {
                var json = Encoding.UTF8.GetString(bytes);
                var list = await Task.Run(() => WebIcons.ParseGalleryIndex(json), ct);
                if (list.Count > 0)
                {
                    _ = Task.Run(() => { try { Directory.CreateDirectory(CacheDir); File.WriteAllText(IndexFile, json); } catch { } });
                    return _index = list;
                }
            }
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { Log.Info("iOS Icon Gallery list: " + ex.Message); }
        // Offline: an older copy is better than nothing.
        if (cached is { } old) { var list = await Task.Run(() => WebIcons.ParseGalleryIndex(old.Item1), ct); if (list.Count > 0) return _index = list; }
        return new();
    }

    /// <summary>A picture from the sites' image servers, from the cache or downloaded (paced). Null when not allowed or failed.</summary>
    public static async Task<byte[]?> ImageBytesAsync(string url, CancellationToken ct = default)
    {
        if (!WebIcons.IsAllowedImageUrl(url)) { Log.Info("Web icons: not an icon site's picture: " + url); return null; }
        var file = Path.Combine(CacheDir, Hash(url) + ".img");
        var hit = await Task.Run(() => { try { return File.Exists(file) ? File.ReadAllBytes(file) : null; } catch { return null; } }, ct);
        if (hit is { Length: > 0 }) return hit;
        try
        {
            var bytes = await GetAsync(url, WebIcons.MaxImageBytes, ct);
            if (bytes is { Length: > 0 })
                _ = Task.Run(() => { try { Directory.CreateDirectory(CacheDir); File.WriteAllBytes(file, bytes); } catch { } });
            return bytes;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { Log.Info("Web icon download: " + ex.Message); return null; }
    }

    /// <summary>
    /// One icon page (a pinned icon's, see <see cref="WebIcons.Pinned"/>): from the cache (under a month old) or
    /// downloaded once, paced like every request, then read for its picture and credit. Only icon pages of the two
    /// sites are fetched. Null when it can't be reached or read.
    /// </summary>
    public static async Task<WebIconPage?> IconPageAsync(IconSite site, string pageUrl, CancellationToken ct = default)
    {
        if (!WebIcons.TryParseIconPageUrl(pageUrl, out var s, out _) || s != site) { Log.Info("Web icons: not an icon page: " + pageUrl); return null; }
        var file = Path.Combine(CacheDir, Hash(pageUrl) + ".html");
        var cached = await Task.Run(() =>
        {
            try { return File.Exists(file) ? (File.ReadAllText(file), File.GetLastWriteTimeUtc(file)) : ((string, DateTime)?)null; }
            catch { return null; }
        }, ct);
        if (cached is { } c && DateTime.UtcNow - c.Item2 < WebIcons.PageMaxAge
            && await Task.Run(() => WebIcons.ParseIconPage(site, c.Item1, pageUrl), ct) is { } fromCache)
            return fromCache;
        try
        {
            var bytes = await GetAsync(pageUrl, WebIcons.MaxPageBytes, ct);
            if (bytes is not null)
            {
                var html = Encoding.UTF8.GetString(bytes);
                var page = await Task.Run(() => WebIcons.ParseIconPage(site, html, pageUrl), ct);
                if (page is not null)
                {
                    _ = Task.Run(() => { try { Directory.CreateDirectory(CacheDir); File.WriteAllText(file, html); } catch { } });
                    return page;
                }
                Log.Info("Web icons: no icon on " + pageUrl);
            }
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { Log.Info("Web icon page: " + ex.Message); }
        // Offline: an older copy still names the picture.
        return cached is { } old ? await Task.Run(() => WebIcons.ParseIconPage(site, old.Item1, pageUrl), ct) : null;
    }

    /// <summary>The key of an Arctolite app (or the Center tile) for the iOS icon mapping; null for other apps.</summary>
    public static string? IosKey(string appId)
    {
        var key = ArctoliteApps.FromShortcutId(appId)?.Key
            ?? (string.Equals(appId, ArctoliteApps.CenterTileId, StringComparison.OrdinalIgnoreCase) ? "center"
            : string.Equals(appId, ArctoliteApps.AssistTileId, StringComparison.OrdinalIgnoreCase) ? "assist" : null);
        return key is not null && WebIcons.IosStyleKeys.Contains(key) ? key : null;
    }

    /// <summary>
    /// The iOS icon for an Arctolite app by its key: its pinned page, else iOS Icon Gallery's match (list cached a week).
    /// Null: nothing suitable, or offline.
    /// </summary>
    public static async Task<IosIconChoice?> IosChoiceAsync(string key, CancellationToken ct = default)
    {
        if (WebIcons.Drawn(key) is not null || WebIcons.Pinned(key) is not null) return WebIcons.Choose(Array.Empty<GalleryEntry>(), key);
        var all = await GalleryIndexAsync(ct);
        return all.Count == 0 ? null : WebIcons.Choose(all, key);
    }

    /// <summary>A choice's page with its picture: a gallery entry straight away, a pinned page downloaded (or cached).</summary>
    public static async Task<WebIconPage?> ResolveAsync(IosIconChoice choice, CancellationToken ct = default)
    {
        if (choice.Drawn is { } d) return new WebIconPage(IconSite.Arctolite, d.PageUrl, d.PageUrl, d.Name, null, d.Developer);
        if (choice.Gallery is { } e) return new WebIconPage(IconSite.IosIconGallery, e.PageUrl, e.ImageUrl, e.Name, e.Designer, e.Developer);
        if (choice.Pin is { } pin) return await IconPageAsync(pin.Site, pin.PageUrl, ct);
        return null;
    }

    /// <summary>A small preview of a choice: the gallery's thumbnail, or a pinned page's picture (then cached for applying).</summary>
    public static async Task<BitmapSource?> ChoicePreviewAsync(IosIconChoice choice, int px = 128, CancellationToken ct = default)
    {
        if (choice.Drawn is { } d) return d.Kind == DrawnKind.Calendar ? UI.DrawnIcons.CalendarToday(ios: true) : UI.DrawnIcons.Settings();
        if (choice.Gallery is { } e) return await PreviewAsync(e.ThumbUrl, px, ct);
        return await ResolveAsync(choice, ct) is { } page ? await PreviewAsync(page.ImageUrl, px, ct) : null;
    }

    /// <summary>
    /// "Use the iOS icon" from one app's Change icon sheet: that app's mapped iOS icon, downloaded and applied. While
    /// iOS-style icons are on it's kept as the switch's icon; otherwise it's this app's own choice.
    /// </summary>
    public static async Task<bool> ApplyIosIconAsync(LauncherViewModel vm, string appId, IosIconChoice choice, CancellationToken ct = default)
    {
        var page = await ResolveAsync(choice, ct);
        if (page is null) return false;
        bool auto;
        lock (StoreLock) auto = WebIcons.UseIosIconForOne(Store, appId);
        bool ok = await ApplyAsync(vm, appId, page, ct, auto);
        SaveStore();
        return ok;
    }

    /// <summary>
    /// The iOS icon of an Arctolite app (by key) without going online, for the intro's preview: Arctolite's drawn ones,
    /// the icon the app already has from iOS Icon Gallery or AppIcons.co, else the gallery's list and thumbnail from the
    /// cache (any age). Null when nothing is cached. Reading and decoding happen off the UI thread.
    /// </summary>
    public static async Task<BitmapSource?> CachedIosPreviewAsync(string key, int px = 96, CancellationToken ct = default)
    {
        if (WebIcons.Drawn(key) is { } d) return d.Kind == DrawnKind.Calendar ? UI.DrawnIcons.CalendarToday(ios: true) : UI.DrawnIcons.Settings();
        var shortcut = ArctoliteApps.All.FirstOrDefault(a => a.Key == key)?.ShortcutId;
        string? file = shortcut is not null && Store.Credits.TryGetValue(shortcut, out var c) ? c.File : null;
        var all = _index;
        return await Task.Run(() =>
        {
            try
            {
                if (file is not null && File.Exists(file)) return Decode(File.ReadAllBytes(file), px);
                if (all is null && File.Exists(IndexFile)) all = WebIcons.ParseGalleryIndex(File.ReadAllText(IndexFile));
                if (all is { Count: > 0 } && WebIcons.Choose(all, key)?.Gallery is { } e)
                {
                    var img = Path.Combine(CacheDir, Hash(e.ThumbUrl) + ".img");
                    if (File.Exists(img)) return Decode(File.ReadAllBytes(img), px);
                }
            }
            catch (Exception ex) { Log.Info("Cached iOS preview: " + ex.Message); }
            return null;
        }, ct);
    }

    /// <summary>A small frozen preview of a picture (decoded off the UI thread).</summary>
    public static async Task<BitmapSource?> PreviewAsync(string url, int px = 128, CancellationToken ct = default)
    {
        var bytes = await ImageBytesAsync(url, ct);
        if (bytes is null) return null;
        return await Task.Run(() => Decode(bytes, px), ct);
    }

    /// <summary>PNG, JPEG, WebP … through Windows' own decoders (WIC), scaled to <paramref name="px"/> and frozen.</summary>
    static BitmapSource? Decode(byte[] bytes, int px)
    {
        try
        {
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bi.StreamSource = new MemoryStream(bytes);
            bi.DecodePixelWidth = px;
            bi.EndInit();
            bi.Freeze();
            BitmapSource b = bi;
            if (b.Format != PixelFormats.Bgra32)
            {
                var conv = new FormatConvertedBitmap(b, PixelFormats.Bgra32, null, 0);
                conv.Freeze();
                b = conv;
            }
            return b;
        }
        catch (Exception ex) { Log.Info("Web icon decode: " + ex.Message); return null; }
    }

    /// <summary>
    /// Downloads an icon page's picture and saves it as the app's icon: a 256 px PNG with the iOS squircle shape (App
    /// Store squares are cut; pictures already shaped are left as drawn), its credit kept next to it. Applied as drawn
    /// on Home, in the dock and the App Library. Returns false when it couldn't be downloaded or read.
    /// </summary>
    public static async Task<bool> ApplyAsync(LauncherViewModel vm, string appId, WebIconPage page, CancellationToken ct = default, bool auto = false)
    {
        // Drawn here (Calendar, Settings for Assist): nothing to download.
        var bytes = page.Site == IconSite.Arctolite
            ? WebIcons.DrawnKindOf(page.PageUrl) is { } kind ? UI.DrawnIcons.Png(kind) : null
            : await ImageBytesAsync(page.ImageUrl, ct);
        if (bytes is null) return false;
        var path = Path.Combine(Dir, $"{WebIcons.FileKey(appId)}-{Hash(page.ImageUrl)[..8]}.png");
        bool ok = await Task.Run(() =>
        {
            var src = Decode(bytes, Services.IconService.IconPixels);
            if (src is null) return false;
            // Square (or not), centred on a 256 px transparent square, straight BGRA.
            int size = Services.IconService.IconPixels;
            int w = src.PixelWidth, h = src.PixelHeight;
            var raw = new byte[w * h * 4];
            src.CopyPixels(raw, w * 4, 0);
            var px = new byte[size * size * 4];
            int ox = (size - w) / 2, oy = (size - h) / 2;
            for (int y = 0; y < h; y++)
            {
                int ty = y + oy;
                if (ty < 0 || ty >= size) continue;
                for (int x = 0; x < w; x++)
                {
                    int tx = x + ox;
                    if (tx < 0 || tx >= size) continue;
                    Buffer.BlockCopy(raw, (y * w + x) * 4, px, (ty * size + tx) * 4, 4);
                }
            }
            if (w == size && h == size && SquircleMask.HasOpaqueCorners(px, size, size)) SquircleMask.Apply(px, size);
            var bmp = BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgra32, null, px, size * 4);
            bmp.Freeze();
            try
            {
                Directory.CreateDirectory(Dir);
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(bmp));
                var tmp = path + ".tmp";
                using (var fs = File.Create(tmp)) enc.Save(fs);
                File.Move(tmp, path, true);
                return true;
            }
            catch (Exception ex) { Log.Warn("Web icon save: " + ex.Message); return false; }
        }, ct);
        if (!ok) return false;
        lock (StoreLock)
            Store.Credits[appId] = new WebIconCredit
            {
                AppId = appId, Site = page.Site, PageUrl = page.PageUrl, ImageUrl = page.ImageUrl, IconName = page.Name,
                Designer = page.Designer, Developer = page.Developer, File = path, SavedAt = DateTime.Now, Auto = auto,
            };
        vm.SetCustomIcon(appId, path, asIs: true);
        Prune(vm);
        return true;
    }

    /// <summary>Gives the app its original icon back (and forgets the downloaded one).</summary>
    public static void Reset(LauncherViewModel vm, string appId)
    {
        // While iOS-style icons are on, giving one app its Arctolite icon back is a per-app choice the switch keeps.
        if (Store.IosStyle && CreditFor(appId) is { Auto: true } c && string.Equals(vm.Data.User.Find(appId)?.CustomIconPath, c.File, StringComparison.OrdinalIgnoreCase))
            lock (StoreLock) Store.IosStyleExcluded.Add(appId);
        vm.SetCustomIcon(appId, null);
        Prune(vm);
    }

    /// <summary>Every Arctolite app gets its own Arctolite icon back. Returns how many changed.</summary>
    public static int ResetArctoliteApps(LauncherViewModel vm)
    {
        int n = 0;
        foreach (var t in IosStyleTargets())
            if (vm.Data.User.Find(t.AppId)?.CustomIconPath is not null) { vm.SetCustomIcon(t.AppId, null); n++; }
        lock (StoreLock) { Store.IosStyle = false; Store.IosStyleExcluded.Clear(); }
        Prune(vm);
        return n;
    }

    // ----- iOS-style icons for every Arctolite app (Settings › Icons) -----

    /// <summary>An app the switch gives an icon: its Home shortcut id, its key (for <see cref="WebIcons.AutoMatch"/>) and name.</summary>
    public sealed record IosStyleTarget(string AppId, string Key, string Label);

    /// <summary>Every Arctolite app (on Home or not, so one added later already has it) and the Center tile.</summary>
    public static IReadOnlyList<IosStyleTarget> IosStyleTargets() =>
        ArctoliteApps.All.Select(a => new IosStyleTarget(a.ShortcutId, a.Key, a.ShortLabel))
            .Append(new IosStyleTarget(ArctoliteApps.CenterTileId, "center", "Center"))
            .Append(new IosStyleTarget(ArctoliteApps.AssistTileId, "assist", "Assist"))
            .Where(t => WebIcons.IosStyleKeys.Contains(t.Key)).ToList();

    /// <summary>How a run of <see cref="ApplyIosStyleAsync"/> went.</summary>
    public sealed record IosStyleResult(int Applied, int Already, int Kept, int NoMatch, int Failed, bool Cancelled, bool Offline)
    {
        public int Total => Applied + Already + Kept + NoMatch + Failed;
    }

    /// <summary>
    /// Turns iOS-style icons on (or fills in the missing ones): iOS Icon Gallery's list (cached a week), then each
    /// app's icon one after another, at least a second apart (<see cref="RequestPacer"/>), skipping apps whose icon the
    /// person chose. Call on the UI thread: applying the icons touches the Home layout. Cancelling keeps what's done.
    /// </summary>
    public static async Task<IosStyleResult> ApplyIosStyleAsync(LauncherViewModel vm, IProgress<(int Done, int Total, string Label)>? progress, CancellationToken ct)
    {
        lock (StoreLock) Store.IosStyle = true;
        SaveStore();
        var targets = IosStyleTargets();
        int applied = 0, already = 0, kept = 0, none = 0, failed = 0, i = 0;
        List<GalleryEntry> all;
        try { all = await GalleryIndexAsync(ct); }
        catch (OperationCanceledException) { return new(0, 0, 0, 0, 0, true, false); }
        if (all.Count == 0) return new(0, 0, 0, 0, 0, false, true);
        try
        {
            foreach (var t in targets)
            {
                ct.ThrowIfCancellationRequested();
                progress?.Report((i++, targets.Count, t.Label));
                if (WebIcons.Choose(all, t.Key) is not { } m) { none++; continue; }
                switch (WebIcons.PlanIosStyle(Store, t.AppId, vm.Data.User.Find(t.AppId)?.CustomIconPath, m.PageUrl))
                {
                    case WebIcons.IosStyleStep.AlreadyDone: already++; continue;
                    case WebIcons.IosStyleStep.KeepOwnChoice or WebIcons.IosStyleStep.Excluded: kept++; continue;
                }
                bool ok;
                try
                {
                    // A pinned icon's page is read first (one page, paced); if it can't be, the gallery's match stands in.
                    var page = await ResolveAsync(m, ct);
                    if (page is null && m.Pin is not null && WebIcons.AutoMatch(all, t.Key) is { } g)
                        page = new WebIconPage(IconSite.IosIconGallery, g.Entry.PageUrl, g.Entry.ImageUrl, g.Entry.Name, g.Entry.Designer, g.Entry.Developer);
                    ok = page is not null && await ApplyAsync(vm, t.AppId, page, ct, auto: true);
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { Log.Warn("iOS-style icon for " + t.Label + ": " + ex.Message); ok = false; }
                if (ok) applied++; else failed++;
            }
            progress?.Report((targets.Count, targets.Count, ""));
            return new(applied, already, kept, none, failed, false, false);
        }
        catch (OperationCanceledException) { return new(applied, already, kept, none, failed, true, false); }
        finally { SaveStore(); }
    }

    /// <summary>
    /// While iOS-style icons are on: the icons Arctolite draws (Calendar, Settings for Assist) are put on the apps the
    /// switch looks after that don't have them yet (turned on before 3.11). Nothing is downloaded. Call on the UI thread.
    /// </summary>
    public static async Task ApplyDrawnAsync(LauncherViewModel vm)
    {
        if (!Store.IosStyle) return;
        bool any = false;
        foreach (var t in IosStyleTargets())
        {
            if (WebIcons.Drawn(t.Key) is null || WebIcons.Choose(Array.Empty<GalleryEntry>(), t.Key) is not { } m) continue;
            if (WebIcons.PlanIosStyle(Store, t.AppId, vm.Data.User.Find(t.AppId)?.CustomIconPath, m.PageUrl) != WebIcons.IosStyleStep.Apply) continue;
            try
            {
                if (await ResolveAsync(m) is { } page && await ApplyAsync(vm, t.AppId, page, default, auto: true)) any = true;
            }
            catch (Exception ex) { Log.Warn("Drawn icon for " + t.Label + ": " + ex.Message); }
        }
        if (any) SaveStore();
    }

    /// <summary>Turns iOS-style icons off: apps showing an icon the switch put there get their Arctolite icon back (per-app choices stay). Returns how many.</summary>
    public static int RemoveIosStyle(LauncherViewModel vm)
    {
        var ids = WebIcons.IosStyleToRestore(Store, id => vm.Data.User.Find(id)?.CustomIconPath);
        foreach (var id in ids) vm.SetCustomIcon(id, null);
        lock (StoreLock) { Store.IosStyle = false; Store.IosStyleExcluded.Clear(); }
        Prune(vm);
        return ids.Count;
    }

    /// <summary>
    /// Forgets credits (and deletes pictures) no app uses any more: after a reset, another icon picked, or an app
    /// removed. Call on the UI thread; the files go in the background.
    /// </summary>
    public static void Prune(LauncherViewModel vm)
    {
        var stale = new List<string>();
        lock (StoreLock)
        {
            foreach (var (id, c) in Store.Credits.ToList())
            {
                var current = vm.Data.User.Find(id)?.CustomIconPath;
                if (!string.Equals(current, c.File, StringComparison.OrdinalIgnoreCase)) { Store.Credits.Remove(id); stale.Add(c.File); }
            }
        }
        var keep = new HashSet<string>(Store.Credits.Values.Select(c => c.File), StringComparer.OrdinalIgnoreCase);
        // Also pictures left by an earlier session (crash between saving and applying).
        var inUse = new HashSet<string>(vm.Data.User.Apps.Values.Select(o => o.CustomIconPath).OfType<string>(), StringComparer.OrdinalIgnoreCase);
        SaveStore();
        _ = Task.Run(() =>
        {
            try
            {
                if (!Directory.Exists(Dir)) return;
                foreach (var f in Directory.GetFiles(Dir, "*.png"))
                    if (!keep.Contains(f) && !inUse.Contains(f)) File.Delete(f);
            }
            catch (Exception ex) { Log.Info("Web icons tidy: " + ex.Message); }
        });
    }

    /// <summary>Downloaded pictures and the search list kept for next time (not the icons in use).</summary>
    public static long CacheBytes()
    {
        try { return Directory.Exists(CacheDir) ? new DirectoryInfo(CacheDir).GetFiles().Sum(f => f.Length) : 0; } catch { return 0; }
    }

    public static void ClearCache()
    {
        _index = null;
        _ = Task.Run(() => { try { if (Directory.Exists(CacheDir)) Directory.Delete(CacheDir, true); } catch (Exception ex) { Log.Info("Web icons cache: " + ex.Message); } });
    }
}
