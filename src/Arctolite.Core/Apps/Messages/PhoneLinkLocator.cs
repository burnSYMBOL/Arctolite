using Microsoft.Data.Sqlite;

namespace Arctolite.Core.Apps.Messages;

/// <summary>
/// Finds Phone Link's databases. Phone Link is the Store app "Microsoft.YourPhone" (package family
/// Microsoft.YourPhone_8wekyb3d8bbwe, process PhoneExperienceHost.exe). Each paired phone gets a folder
/// %LOCALAPPDATA%\Packages\Microsoft.YourPhone_8wekyb3d8bbwe\LocalCache\Indexed\&lt;device id&gt;\System\Database\
/// holding phone.db (messages) and contacts.db, among others. If that layout moves, any phone.db found deeper in
/// LocalCache or LocalState is used instead.
/// </summary>
public static class PhoneLinkLocator
{
    /// <summary>Databases that never hold texts (they're listed in the diagnostics, but not read for messages).</summary>
    public static readonly string[] NotMessageDbs = { "contacts.db", "photos.db", "calling.db", "notifications.db", "phoneapps.db", "phone_apps.db", "continuity.db" };

    public const string PackageFamily = "Microsoft.YourPhone_8wekyb3d8bbwe";
    /// <summary>Opens Phone Link: explorer.exe shell:AppsFolder\&lt;this&gt;.</summary>
    public const string AppUserModelId = PackageFamily + "!App";
    public const string ProcessName = "PhoneExperienceHost";

    public static string PackageFolder(string? localAppData = null) =>
        Path.Combine(localAppData ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages", PackageFamily);

    /// <summary>
    /// Every linked phone, the most recently updated first: each folder under LocalCache\Indexed with a
    /// System\Database folder holding any database (an iPhone may have no phone.db), with its kind when it can be told.
    /// </summary>
    public static List<PhoneDevice> FindDevices(string packageFolder, Action<string>? log = null)
    {
        var found = new Dictionary<string, PhoneDevice>(StringComparer.OrdinalIgnoreCase);
        var indexed = Path.Combine(packageFolder, "LocalCache", "Indexed");
        try
        {
            if (Directory.Exists(indexed))
                foreach (var dir in Directory.EnumerateDirectories(indexed))
                {
                    var db = Path.Combine(dir, "System", "Database");
                    if (File.Exists(Path.Combine(db, "phone.db")) || HasDatabases(db)) Add(found, Path.GetFileName(dir), db);
                }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { log?.Invoke("scan Indexed: " + ex.Message); }
        if (found.Count == 0)
        {
            // Fallback: the layout changed. Look a few levels deep for phone.db.
            foreach (var root in new[] { "LocalCache", "LocalState" })
                foreach (var db in Search(Path.Combine(packageFolder, root), "phone.db", 6))
                {
                    var folder = Path.GetDirectoryName(db)!;
                    Add(found, GuessId(folder, packageFolder), folder);
                }
            if (found.Count > 0) log?.Invoke("phone.db found outside LocalCache\\Indexed: " + found.Count + " folder(s)");
        }
        if (found.Count > 0)
        {
            // The kind from Phone Link's device metadata, else the name (the databases are weighed when they're read).
            var meta = MetadataFiles(packageFolder).Select(f => { try { return File.ReadAllText(f); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ""; } }).ToList();
            foreach (var id in found.Keys.ToList())
            {
                var d = found[id];
                var fromMeta = meta.Select(m => PhoneKindDetector.FromMetadata(m, id)).FirstOrDefault(k => k != PhoneKind.Unknown);
                var (kind, why) = PhoneKindDetector.Decide(false, fromMeta, PhoneKindDetector.FromName(d.Name), PhoneKind.Unknown);
                found[id] = d with { Kind = kind, KindReason = why };
            }
        }
        return found.Values.OrderByDescending(d => d.LastWriteUtc).ToList();
    }

    static bool HasDatabases(string folder)
    {
        try { return Directory.Exists(folder) && Directory.EnumerateFiles(folder, "*.db").Any(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>
    /// Phone Link's small JSON files about the linked phones (DeviceMetadataStorage.json and the like), anywhere in
    /// its LocalCache, LocalState or Settings folders (a few levels deep, under 2 MB).
    /// </summary>
    public static List<string> MetadataFiles(string packageFolder)
    {
        var list = new List<string>();
        foreach (var root in new[] { "LocalCache", "LocalState", "Settings", "RoamingState" })
            foreach (var f in SearchPattern(Path.Combine(packageFolder, root), "*.json", 5))
            {
                var n = Path.GetFileName(f);
                if (!(n.Contains("device", StringComparison.OrdinalIgnoreCase) || n.Contains("metadata", StringComparison.OrdinalIgnoreCase))) continue;
                try { if (new FileInfo(f).Length > 2_000_000) continue; } catch (IOException) { continue; }
                list.Add(f);
            }
        return list;
    }

    static IEnumerable<string> SearchPattern(string root, string pattern, int depth)
    {
        if (depth < 0 || !Directory.Exists(root)) yield break;
        string[] files, dirs;
        try { files = Directory.GetFiles(root, pattern); dirs = Directory.GetDirectories(root); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { yield break; }
        foreach (var f in files) yield return f;
        foreach (var d in dirs)
            foreach (var f in SearchPattern(d, pattern, depth - 1)) yield return f;
    }

    static void Add(Dictionary<string, PhoneDevice> found, string id, string folder)
    {
        if (found.ContainsKey(id)) return;
        found[id] = new PhoneDevice(id, folder, DeviceName(folder, id), LastWrite(folder));
    }

    /// <summary>The device id: the folder under Indexed (or the first folder below the package's cache).</summary>
    static string GuessId(string folder, string packageFolder)
    {
        var rel = Path.GetRelativePath(packageFolder, folder).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        int i = Array.FindIndex(rel, s => s.Equals("Indexed", StringComparison.OrdinalIgnoreCase));
        return i >= 0 && i + 1 < rel.Length ? rel[i + 1] : string.Join("_", rel.Take(Math.Max(1, rel.Length - 1)));
    }

    static IEnumerable<string> Search(string root, string file, int depth)
    {
        if (depth < 0 || !Directory.Exists(root)) yield break;
        string[] files, dirs;
        try { files = Directory.GetFiles(root, file); dirs = Directory.GetDirectories(root); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { yield break; }
        foreach (var f in files) yield return f;
        foreach (var d in dirs)
            foreach (var f in Search(d, file, depth - 1)) yield return f;
    }

    /// <summary>When any of the phone's databases (or their logs) last changed.</summary>
    static DateTime LastWrite(string folder)
    {
        DateTime best = DateTime.MinValue;
        try
        {
            foreach (var f in Directory.EnumerateFiles(folder))
            {
                if (!(f.EndsWith(".db", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".db-wal", StringComparison.OrdinalIgnoreCase))) continue;
                try { var t = File.GetLastWriteTimeUtc(f); if (t > best) best = t; } catch (IOException) { }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return best;
    }

    /// <summary>
    /// The phone's name, when one of Phone Link's small settings databases next to phone.db has it (a column such as
    /// device_name); otherwise "Phone" and the id's last four characters.
    /// </summary>
    public static string DeviceName(string folder, string id)
    {
        var fallback = "Phone " + (id.Length > 4 ? id[^4..] : id).ToUpperInvariant();
        string[] files;
        try { files = Directory.GetFiles(folder, "*.db"); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return fallback; }
        var tmp = Path.Combine(Path.GetTempPath(), "ArctoliteMessages-name-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            foreach (var f in files.OrderBy(f => Path.GetFileName(f).Contains("device", StringComparison.OrdinalIgnoreCase) ? 0 : 1))
            {
                var name = Path.GetFileName(f).ToLowerInvariant();
                if (name is "phone.db" or "contacts.db" or "photos.db" or "notifications.db" or "calling.db") continue;
                try { if (new FileInfo(f).Length > 8_000_000) continue; } catch (IOException) { continue; }
                var copy = PhoneLinkReader.CopyDatabase(f, tmp);
                if (copy is null) continue;
                try
                {
                    using var c = PhoneLinkReader.Open(copy);
                    if (FindName(c) is { } n) return n;
                }
                catch (SqliteException) { }
            }
        }
        finally { try { Directory.Delete(tmp, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } }
        return fallback;
    }

    /// <summary>A device's name from a settings database: a name-like column in a device-like table.</summary>
    public static string? FindName(SqliteConnection c)
    {
        var schema = DbSchema.Read(c);
        foreach (var t in schema.Tables.OrderBy(t => t.Name.Contains("device", StringComparison.OrdinalIgnoreCase) ? 0 : 1))
        {
            var col = t.Find("device_name", "friendly_name", "phone_name", "devicename", "display_name", "model_name", "model");
            if (col is null) continue;
            if (col.Equals("display_name", StringComparison.OrdinalIgnoreCase) && !t.Name.Contains("device", StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                using var cmd = c.CreateCommand();
                cmd.CommandText = $"SELECT {Sql.Q(col)} FROM {Sql.Q(t.Name)} WHERE {Sql.Q(col)} IS NOT NULL AND {Sql.Q(col)} <> '' LIMIT 1";
                if (cmd.ExecuteScalar() is string s && s.Trim().Length is > 0 and < 64) return s.Trim();
            }
            catch (SqliteException) { }
        }
        // A key/value settings table: key "device_name" or similar.
        foreach (var t in schema.Tables)
        {
            var k = t.Find("key", "name", "setting", "setting_name");
            var v = t.Find("value", "setting_value", "data");
            if (k is null || v is null) continue;
            try
            {
                using var cmd = c.CreateCommand();
                cmd.CommandText = $"SELECT {Sql.Q(v)} FROM {Sql.Q(t.Name)} WHERE lower({Sql.Q(k)}) IN ('device_name','devicename','friendly_name','phone_name','devicefriendlyname') LIMIT 1";
                if (cmd.ExecuteScalar() is string s && s.Trim().Length is > 0 and < 64) return s.Trim();
            }
            catch (SqliteException) { }
        }
        return null;
    }

    /// <summary>How far set up Phone Link is, from what's on disk (the message count comes from reading the phone's database).</summary>
    public static PhoneLinkState State(bool packageFolderExists, int deviceCount, int messageCount) =>
        !packageFolderExists ? PhoneLinkState.NotInstalled
        : deviceCount == 0 ? PhoneLinkState.NotPaired
        : messageCount == 0 ? PhoneLinkState.NoMessages
        : PhoneLinkState.Ready;
}

/// <summary>
/// Watches a phone's database folder and says when Phone Link wrote something, once things are quiet for a moment
/// (Phone Link writes in bursts). A slow poll backs the watcher up, since file notifications can be missed.
/// Events come on a worker thread.
/// </summary>
public sealed class PhoneLinkWatcher : IDisposable
{
    readonly string _folder;
    readonly TimeSpan _quiet;
    readonly FileSystemWatcher? _fsw;
    readonly Timer _debounce, _poll;
    string _stamp;
    bool _disposed;

    public event Action? Changed;

    public PhoneLinkWatcher(string folder, TimeSpan? quiet = null, TimeSpan? poll = null)
    {
        _folder = folder;
        _quiet = quiet ?? TimeSpan.FromMilliseconds(1200);
        _stamp = Stamp();
        _debounce = new Timer(_ => Fire(), null, Timeout.Infinite, Timeout.Infinite);
        var p = poll ?? TimeSpan.FromSeconds(20);
        _poll = new Timer(_ => { if (Stamp() != _stamp) Poke(); }, null, p, p);
        try
        {
            _fsw = new FileSystemWatcher(folder)
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName | NotifyFilters.CreationTime,
                IncludeSubdirectories = false,
                Filter = "*",
            };
            _fsw.Changed += OnFs;
            _fsw.Created += OnFs;
            _fsw.Renamed += OnFs;
            _fsw.Error += (_, _) => Poke();
            _fsw.EnableRaisingEvents = true;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or PlatformNotSupportedException) { _fsw = null; }
    }

    void OnFs(object sender, FileSystemEventArgs e)
    {
        var n = e.Name ?? "";
        if (n.Contains(".db", StringComparison.OrdinalIgnoreCase) && !n.StartsWith("photos.db", StringComparison.OrdinalIgnoreCase)) Poke();
    }

    /// <summary>Something changed: wait for quiet, then raise <see cref="Changed"/>.</summary>
    public void Poke()
    {
        if (_disposed) return;
        try { _debounce.Change(_quiet, Timeout.InfiniteTimeSpan); } catch (ObjectDisposedException) { }
    }

    void Fire()
    {
        if (_disposed) return;
        _stamp = Stamp();
        Changed?.Invoke();
    }

    string Stamp()
    {
        static string One(string p) { try { var f = new FileInfo(p); return f.Exists ? f.Length + ":" + f.LastWriteTimeUtc.Ticks : "-"; } catch (IOException) { return "?"; } }
        try
        {
            // Every database and log but the photos (an iPhone's messages may be in another file than phone.db).
            return string.Join("|", Directory.EnumerateFiles(_folder)
                .Where(f => (f.EndsWith(".db", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".db-wal", StringComparison.OrdinalIgnoreCase))
                            && !Path.GetFileName(f).StartsWith("photos.db", StringComparison.OrdinalIgnoreCase))
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase).Select(One));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return "?"; }
    }

    public void Dispose()
    {
        _disposed = true;
        _fsw?.Dispose();
        _debounce.Dispose();
        _poll.Dispose();
    }
}
