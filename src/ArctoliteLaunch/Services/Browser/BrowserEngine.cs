using System.IO.Compression;
using System.Net.Http;
using System.Text.Json;
using Arctolite.Core.Apps.Browser;
using Microsoft.Web.WebView2.Core;

namespace Arctolite.Services.Browser;

/// <summary>
/// Arctolite Browser's engine: one WebView2 (Edge / Chromium) environment shared by every tab, with extensions switched
/// on. Also installs Chrome / Edge extensions from a store link or a file, and keeps bookmarks and history.
/// </summary>
public static class BrowserEngine
{
    /// <summary>Where the browser keeps everything (set by Arctolite Launch or the standalone app).</summary>
    public static string DataDir { get; set; } = Path.Combine(Storage.DataDir, "Browser");
    static string WebDir => Path.Combine(DataDir, "WebView2");
    static string ExtDir => Path.Combine(DataDir, "Extensions");
    static string ExtIndexFile => Path.Combine(DataDir, "extensions.json");

    static Task<CoreWebView2Environment>? _env;

    /// <summary>The shared environment (created once). Throws WebView2RuntimeNotFoundException without the Edge WebView2 runtime.</summary>
    public static Task<CoreWebView2Environment> Environment()
    {
        return _env ??= Create();
        static async Task<CoreWebView2Environment> Create()
        {
            Directory.CreateDirectory(WebDir);
            // A private session that ended abruptly (crash, power cut) never marked its throwaway profile for deletion: gone now.
            await Task.Run(DeleteLeftoverPrivateProfiles);
            var options = new CoreWebView2EnvironmentOptions { AreBrowserExtensionsEnabled = true };
            try { return await CoreWebView2Environment.CreateAsync(null, WebDir, options); }
            catch { _env = null; throw; }
        }
    }

    static void DeleteLeftoverPrivateProfiles()
    {
        try
        {
            var root = Path.Combine(WebDir, "EBWebView");
            if (!Directory.Exists(root)) return;
            foreach (var d in Directory.GetDirectories(root))
                if (PrivateProfiles.IsOurs(Path.GetFileName(d)))
                    try { Directory.Delete(d, true); } catch (Exception ex) { Log.Info("Old private profile: " + ex.Message); }
        }
        catch (Exception ex) { Log.Info("Old private profiles: " + ex.Message); }
    }

    // ───────── private sessions ─────────
    //
    // WebView2 can't run extensions in an InPrivate profile (there's no "allow in incognito" switch; WebView2Feedback
    // #5081). So while extensions are allowed in private tabs, a private session gets a throwaway, ordinary profile of its
    // own instead: the allowed extensions are added to it, nothing of it reaches history, and when the last private tab
    // closes its data is cleared and the profile deleted (the engine removes the folder; a leftover is removed at the next
    // start). Without extensions to run, private tabs stay true InPrivate, which never writes to disk.

    static string? _privateProfile;   // this session's throwaway profile name (null: InPrivate, or no session)
    static bool _privateDecided;      // the current session's kind is fixed by its first tab
    static int _privateTabs;
    static Task? _privateReady;
    static CoreWebView2Profile? _privateProfileObj;

    /// <summary>Private tabs open now use the throwaway profile (so their extensions and panels belong to it).</summary>
    public static bool PrivateUsesProfile => _privateProfile is not null;

    /// <summary>The options for a new private tab (or an extension panel shown for one). Counts the tab when <paramref name="tab"/>.</summary>
    public static CoreWebView2ControllerOptions PrivateOptions(CoreWebView2Environment env, bool tab)
    {
        if (tab) _privateTabs++;
        else if (_privateTabs == 0)
        {
            // A panel or bridge with no private tab open: never start a throwaway profile that no tab close would delete.
            var inPrivate = env.CreateCoreWebView2ControllerOptions();
            inPrivate.IsInPrivateModeEnabled = true;
            return inPrivate;
        }
        if (!_privateDecided)
        {
            _privateDecided = true;
            _privateProfile = ExtensionIndex.UseThrowawayProfile(LoadIndex(), Directory.Exists) ? PrivateProfiles.NewName(Guid.NewGuid()) : null;
            _privateReady = null;
            _privateProfileObj = null;
        }
        var opts = env.CreateCoreWebView2ControllerOptions();
        if (_privateProfile is { } name) { opts.ProfileName = name; opts.IsInPrivateModeEnabled = false; }
        else opts.IsInPrivateModeEnabled = true;
        return opts;
    }

    /// <summary>Waits until the throwaway profile has its extensions (the first private tab adds them; the rest wait for it).</summary>
    public static Task PrivateReady(CoreWebView2Profile profile)
    {
        if (_privateProfile is null || !string.Equals(profile.ProfileName, _privateProfile, StringComparison.OrdinalIgnoreCase)) return Task.CompletedTask;
        _privateProfileObj ??= profile;
        return _privateReady ??= AddPrivateExtensions(profile);
    }

    static async Task AddPrivateExtensions(CoreWebView2Profile profile)
    {
        var folders = await Task.Run(() => ExtensionIndex.PrivateFolders(LoadIndex(), Directory.Exists));
        foreach (var f in folders)
        {
            try { await profile.AddBrowserExtensionAsync(f); }
            catch (Exception ex) { Log.Info("Private extension: " + ex.Message); }
        }
    }

    /// <summary>The last private tab closed (windows close their private-profile helpers).</summary>
    public static event Action? PrivateSessionEnded;

    /// <summary>A private tab closed. After the last one, the throwaway profile is cleared and deleted.</summary>
    public static void PrivateTabClosed()
    {
        if (_privateTabs > 0) _privateTabs--;
        if (_privateTabs > 0) return;
        var profile = _privateProfileObj;
        _privateDecided = false; _privateProfile = null; _privateReady = null; _privateProfileObj = null;
        try { PrivateSessionEnded?.Invoke(); } catch (Exception ex) { Log.Info("Private session: " + ex.Message); }
        if (profile is null) return;
        _ = Wipe(profile);
        static async Task Wipe(CoreWebView2Profile p)
        {
            try { await p.ClearBrowsingDataAsync(); } catch (Exception ex) { Log.Info("Private data: " + ex.Message); }
            try { p.Delete(); } catch (Exception ex) { Log.Info("Private profile: " + ex.Message); }
        }
    }

    /// <summary>
    /// "Allow in private tabs" changed during a private session with the throwaway profile: the extension is added to or
    /// removed from it now (its private copy and that copy's data go when the session ends either way).
    /// </summary>
    public static async Task ApplyPrivateAllowAsync(string id, bool allow)
    {
        if (_privateProfileObj is not { } profile) return;
        try
        {
            var have = (await profile.GetBrowserExtensionsAsync()).FirstOrDefault(e => e.Id == id);
            if (!allow) { if (have is not null) await have.RemoveAsync(); return; }
            if (have is null && LoadIndex().FirstOrDefault(e => e.Id == id) is { Folder.Length: > 0 } entry && Directory.Exists(entry.Folder))
                await profile.AddBrowserExtensionAsync(entry.Folder);
        }
        catch (Exception ex) { Log.Info("Private extension: " + ex.Message); }
    }

    /// <summary>Edge's WebView2 runtime is installed (always on Windows 11).</summary>
    public static bool RuntimeAvailable
    {
        get { try { return !string.IsNullOrEmpty(CoreWebView2Environment.GetAvailableBrowserVersionString()); } catch { return false; } }
    }

    // ───────── extensions ─────────

    /// <summary>One installed extension: the engine's id, its name, and the folder it was unpacked to (for its popup and options page).</summary>
    public sealed record ExtensionInfo(string Id, string Name, string Folder, string? Popup, string? Options, string? StoreId, bool Edge);

    static List<ExtensionIndexEntry> LoadIndex()
    {
        try { if (File.Exists(ExtIndexFile)) return ExtensionIndex.Parse(File.ReadAllText(ExtIndexFile)); } catch { }
        return new();
    }

    static void SaveIndex(List<ExtensionIndexEntry> list)
    {
        try { Directory.CreateDirectory(DataDir); File.WriteAllText(ExtIndexFile, ExtensionIndex.Serialize(list)); } catch (Exception ex) { Log.Warn("Extensions index: " + ex.Message); }
    }

    /// <summary>Whether an extension may run in private tabs (default yes).</summary>
    public static bool AllowsPrivate(string id) => ExtensionIndex.AllowsPrivate(LoadIndex(), id);

    /// <summary>Sets "Allow in private tabs", and applies it to a private session that's open now.</summary>
    public static async Task SetAllowPrivateAsync(string id, bool allow)
    {
        await Task.Run(() => { var idx = LoadIndex(); if (ExtensionIndex.Set(idx, id, allowPrivate: allow)) SaveIndex(idx); });
        await ApplyPrivateAllowAsync(id, allow);
    }

    /// <summary>Mirrors the on/off switch (the engine keeps the real state in the normal profile).</summary>
    public static Task RememberEnabledAsync(string id, bool on) =>
        Task.Run(() => { var idx = LoadIndex(); if (idx.FirstOrDefault(e => e.Id == id) is { } e && e.Enabled != on) { e.Enabled = on; SaveIndex(idx); } });

    /// <summary>The installed extensions, with their popup and options pages.</summary>
    public static async Task<List<(CoreWebView2BrowserExtension ext, ExtensionInfo info)>> ListAsync(CoreWebView2Profile profile)
    {
        var result = new List<(CoreWebView2BrowserExtension, ExtensionInfo)>();
        var index = LoadIndex();
        bool changed = false;
        foreach (var e in await profile.GetBrowserExtensionsAsync())
        {
            var entry = index.FirstOrDefault(i => i.Id == e.Id);
            var (popup, options) = entry is null ? (null, null) : Pages(entry.Folder);
            // Dark Reader added another way (no folder of ours to read its manifest from): its panel is at a known place.
            if (popup is null && Arctolite.Core.Apps.Browser.DarkPages.IsDarkReader(e.Id, e.Name, entry?.StoreId)) popup = Arctolite.Core.Apps.Browser.DarkPages.DarkReaderPopup;
            result.Add((e, new ExtensionInfo(e.Id, e.Name, entry?.Folder ?? "", popup, options, entry?.StoreId, entry?.Edge ?? false)));
            if (entry is not null && entry.Enabled != e.IsEnabled && !profile.ProfileName.StartsWith(PrivateProfiles.Prefix, StringComparison.OrdinalIgnoreCase)) { entry.Enabled = e.IsEnabled; changed = true; }
        }
        if (changed) SaveIndex(index);
        return result;
    }

    /// <summary>The popup (toolbar button) and options pages named in an extension's manifest.</summary>
    static (string? popup, string? options) Pages(string folder)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "manifest.json")));
            var root = doc.RootElement;
            string? popup = null, options = null;
            foreach (var key in new[] { "action", "browser_action", "page_action" })
                if (root.TryGetProperty(key, out var a) && a.ValueKind == JsonValueKind.Object && a.TryGetProperty("default_popup", out var p) && p.GetString() is { Length: > 0 } ps) { popup = ps; break; }
            if (root.TryGetProperty("options_ui", out var ou) && ou.ValueKind == JsonValueKind.Object && ou.TryGetProperty("page", out var op)) options = op.GetString();
            else if (root.TryGetProperty("options_page", out var op2)) options = op2.GetString();
            return (popup, options);
        }
        catch { return (null, null); }
    }

    /// <summary>The extension's toolbar icon (the size nearest 32 px), from its manifest.</summary>
    public static string? IconPath(string folder)
    {
        if (string.IsNullOrEmpty(folder)) return null; // added another way: no folder of ours to look in
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "manifest.json")));
            var root = doc.RootElement;
            static string? Pick(JsonElement el)
            {
                if (el.ValueKind == JsonValueKind.String) return el.GetString();
                if (el.ValueKind != JsonValueKind.Object) return null;
                var best = el.EnumerateObject().Select(p => (size: int.TryParse(p.Name, out var n) ? n : 0, path: p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString() : null))
                    .Where(p => p.path is not null).OrderBy(p => Math.Abs(p.size - 32)).FirstOrDefault();
                return best.path;
            }
            string? rel = null;
            foreach (var key in new[] { "action", "browser_action", "page_action" })
                if (root.TryGetProperty(key, out var a) && a.ValueKind == JsonValueKind.Object && a.TryGetProperty("default_icon", out var di) && Pick(di) is { } p) { rel = p; break; }
            if (rel is null && root.TryGetProperty("icons", out var icons)) rel = Pick(icons);
            if (rel is null) return null;
            var full = Path.GetFullPath(Path.Combine(folder, rel.TrimStart('/')));
            return full.StartsWith(Path.GetFullPath(folder), StringComparison.OrdinalIgnoreCase) && File.Exists(full) ? full : null;
        }
        catch { return null; }
    }

    /// <summary>A Chrome Web Store or Edge Add-ons link (or a bare 32-letter id): which store, and the id.</summary>
    public static (string id, bool edge)? ParseStoreLink(string text) => StoreLinks.Parse(text);

    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(60) };

    /// <summary>Downloads an extension from the Chrome Web Store or Edge Add-ons, unpacks it and installs it.</summary>
    public static async Task<CoreWebView2BrowserExtension> InstallFromStoreAsync(CoreWebView2Profile profile, string id, bool edge)
    {
        string version = "143.0.0.0"; // only if the runtime can't say; Bitwarden needs 134+
        try { version = CoreWebView2Environment.GetAvailableBrowserVersionString()?.Split(' ')[0] ?? version; } catch { }
        string url = edge
            ? $"https://edge.microsoft.com/extensionwebstorebase/v1/crx?response=redirect&x=id%3D{id}%26installsource%3Dondemand%26uc"
            : $"https://clients2.google.com/service/update2/crx?response=redirect&prodversion={version}&acceptformat=crx2,crx3&x=id%3D{id}%26uc";
        byte[] crx;
        try { crx = await Http.GetByteArrayAsync(url); }
        catch (Exception ex) { throw new InvalidOperationException("Couldn't download it from the " + (edge ? "Edge Add-ons" : "Chrome Web Store") + " (" + ex.Message + ")."); }
        if (crx.Length < 16) throw new InvalidOperationException("The store didn't send an extension. Check the link.");
        // Installed before (an update): the old copy goes first, so there's only ever one.
        foreach (var old in LoadIndex().Where(i => i.StoreId == id).ToList())
        {
            _privateChoice[id] = old.AllowPrivate;
            try { foreach (var e in await profile.GetBrowserExtensionsAsync()) if (e.Id == old.Id) await e.RemoveAsync(); } catch { }
            try { Directory.Delete(old.Folder, true); } catch { }
            var idx = LoadIndex(); idx.RemoveAll(i => i.Id == old.Id); SaveIndex(idx);
        }
        return await InstallPackageAsync(profile, crx, id, edge);
    }

    /// <summary>Installs a .crx or .zip file, or an unpacked extension folder.</summary>
    public static async Task<CoreWebView2BrowserExtension> InstallFromPathAsync(CoreWebView2Profile profile, string path)
    {
        if (Directory.Exists(path))
        {
            if (!File.Exists(Path.Combine(path, "manifest.json"))) throw new InvalidOperationException("That folder has no manifest.json, so it isn't an unpacked extension.");
            // Copy it in: the engine removes an extension whose files change, so it gets its own copy.
            var dest = Path.Combine(ExtDir, "local-" + Guid.NewGuid().ToString("N")[..8]);
            CopyDir(path, dest);
            return await AddAsync(profile, dest, null, false);
        }
        return await InstallPackageAsync(profile, await File.ReadAllBytesAsync(path), null, false);
    }

    static async Task<CoreWebView2BrowserExtension> InstallPackageAsync(CoreWebView2Profile profile, byte[] bytes, string? storeId, bool edge)
    {
        int zipAt = ZipOffset(bytes);
        // A store extension always unpacks to the same folder (so an update keeps its id and settings).
        var dest = Path.Combine(ExtDir, storeId ?? "file-" + DateTime.UtcNow.Ticks.ToString("x"));
        try { if (Directory.Exists(dest)) Directory.Delete(dest, true); } catch { }
        try
        {
            using var ms = new MemoryStream(bytes, zipAt, bytes.Length - zipAt);
            using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
            var root = Path.GetFullPath(dest) + Path.DirectorySeparatorChar;
            foreach (var e in zip.Entries)
            {
                var target = Path.GetFullPath(Path.Combine(dest, e.FullName));
                if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue; // no escaping the folder
                if (e.FullName.EndsWith('/')) { Directory.CreateDirectory(target); continue; }
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                e.ExtractToFile(target, true);
            }
        }
        catch (InvalidDataException) { try { Directory.Delete(dest, true); } catch { } throw new InvalidOperationException("That file isn't an extension package (.crx or .zip)."); }
        if (!File.Exists(Path.Combine(dest, "manifest.json"))) { try { Directory.Delete(dest, true); } catch { } throw new InvalidOperationException("The package has no manifest.json."); }
        return await AddAsync(profile, dest, storeId, edge);
    }

    static async Task<CoreWebView2BrowserExtension> AddAsync(CoreWebView2Profile profile, string folder, string? storeId, bool edge)
    {
        CoreWebView2BrowserExtension ext;
        try { ext = await profile.AddBrowserExtensionAsync(folder); }
        catch (Exception ex)
        {
            try { Directory.Delete(folder, true); } catch { }
            throw new InvalidOperationException("The browser engine refused it: " + ex.Message);
        }
        var index = LoadIndex();
        if (index.FirstOrDefault(i => i.Id == ext.Id) is { } same) _privateChoice[storeId ?? ext.Id] = same.AllowPrivate;
        foreach (var old in index.Where(i => i.Id == ext.Id && i.Folder != folder).ToList())
        {
            try { Directory.Delete(old.Folder, true); } catch { }
            index.Remove(old);
        }
        index.RemoveAll(i => i.Id == ext.Id);
        // An update keeps the user's private-tabs choice.
        bool allowPrivate = LoadIndexPrivateChoice(storeId, ext.Id);
        _privateChoice.Remove(storeId ?? ext.Id);
        index.Add(new ExtensionIndexEntry { Id = ext.Id, Folder = folder, StoreId = storeId, Edge = edge, AllowPrivate = allowPrivate, Enabled = ext.IsEnabled });
        SaveIndex(index);
        return ext;
    }

    public static async Task RemoveAsync(CoreWebView2BrowserExtension ext)
    {
        await ext.RemoveAsync();
        var index = LoadIndex();
        foreach (var e in index.Where(i => i.Id == ext.Id).ToList())
        {
            try { Directory.Delete(e.Folder, true); } catch { }
            index.Remove(e);
        }
        SaveIndex(index);
    }

    /// <summary>Where the zip starts inside a .crx (version 2 or 3); 0 for a plain .zip.</summary>
    static int ZipOffset(byte[] b)
    {
        if (b.Length < 16 || b[0] != (byte)'C' || b[1] != (byte)'r' || b[2] != (byte)'2' || b[3] != (byte)'4') return 0;
        int version = BitConverter.ToInt32(b, 4);
        if (version == 3) return 12 + BitConverter.ToInt32(b, 8);
        if (version == 2) return 16 + BitConverter.ToInt32(b, 8) + BitConverter.ToInt32(b, 12);
        throw new InvalidOperationException("Unknown extension package version.");
    }

    static void CopyDir(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true);
        foreach (var d in Directory.GetDirectories(from)) CopyDir(d, Path.Combine(to, Path.GetFileName(d)));
    }

    /// <summary>The extensions offered with one tap (Chrome Web Store ids).</summary>
    public static IEnumerable<(string name, string id, string what)> Suggested => KnownExtensions.Suggested.Select(x => (x.Name, x.Id, x.What));

    static readonly Dictionary<string, bool> _privateChoice = new();
    static bool LoadIndexPrivateChoice(string? storeId, string id) =>
        _privateChoice.TryGetValue(storeId ?? id, out var v) ? v : true;
}

/// <summary>Bookmarks and history, saved as JSON in the browser's folder.</summary>
public sealed class BrowserData
{
    public sealed record Entry(string Title, string Url, DateTime When)
    {
        /// <summary>A bookmark's folder ("" = Favorites, the bookmarks bar; nested folders joined with " / "). 3.20.</summary>
        public string Folder { get; init; } = "";
    }

    public List<Entry> Bookmarks { get; set; } = new();
    public List<Entry> History { get; set; } = new();
    /// <summary>Bookmark folders, including empty ones, in display order (3.20; see BrowserLibrary).</summary>
    public List<string> Folders { get; set; } = new();

    static string FilePath => Path.Combine(BrowserEngine.DataDir, "data.json");
    static BrowserData? _shared;
    static readonly System.Windows.Threading.DispatcherTimer SaveTimer = new() { Interval = TimeSpan.FromSeconds(2) };

    public static BrowserData Shared
    {
        get
        {
            if (_shared is not null) return _shared;
            try { if (File.Exists(FilePath)) _shared = JsonSerializer.Deserialize<BrowserData>(File.ReadAllText(FilePath)); } catch (Exception ex) { Log.Warn("Browser data: " + ex.Message); }
            _shared ??= new BrowserData();
            _shared.Bookmarks ??= new();
            _shared.History ??= new();
            SaveTimer.Tick += (_, _) => { SaveTimer.Stop(); _shared?.SaveNow(); };
            return _shared;
        }
    }

    public void SaveSoon() { SaveTimer.Stop(); SaveTimer.Start(); }

    public void SaveNow()
    {
        try
        {
            Directory.CreateDirectory(BrowserEngine.DataDir);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this));
            File.Move(tmp, FilePath, true);
        }
        catch (Exception ex) { Log.Warn("Browser data: " + ex.Message); }
    }

    public bool IsBookmarked(string url) => Bookmarks.Any(b => b.Url == url);

    public void ToggleBookmark(string title, string url)
    {
        if (Bookmarks.RemoveAll(b => b.Url == url) == 0) Bookmarks.Add(new Entry(string.IsNullOrWhiteSpace(title) ? url : title, url, DateTime.Now));
        SaveSoon();
    }

    public void Visited(string title, string url)
    {
        if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return;
        if (History.Count > 0 && History[^1].Url == url) History[^1] = History[^1] with { Title = title, When = DateTime.Now };
        else History.Add(new Entry(title, url, DateTime.Now));
        if (History.Count > 3000) History.RemoveRange(0, History.Count - 3000);
        SaveSoon();
    }

    /// <summary>Sites you visit most (for the start page).</summary>
    public IReadOnlyList<Entry> Frequent(int n) => History
        .Where(h => Uri.TryCreate(h.Url, UriKind.Absolute, out _))
        .GroupBy(h => new Uri(h.Url).Host)
        .OrderByDescending(g => g.Count())
        .Take(n)
        .Select(g => g.OrderByDescending(x => x.When).First() with { Url = new Uri(g.First().Url).GetLeftPart(UriPartial.Authority) + "/" })
        .ToList();

    /// <summary>Bookmarks and history matching what you're typing.</summary>
    public IReadOnlyList<Entry> Suggest(string text, int n)
    {
        if (string.IsNullOrWhiteSpace(text)) return Array.Empty<Entry>();
        bool Hit(Entry e) => e.Url.Contains(text, StringComparison.OrdinalIgnoreCase) || e.Title.Contains(text, StringComparison.OrdinalIgnoreCase);
        return Bookmarks.Where(Hit).Concat(Enumerable.Reverse(History).Where(Hit)).DistinctBy(e => e.Url).Take(n).ToList();
    }
}
