using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace Arctolite.Core.Apps.Browser;

/// <summary>A bookmark read from another browser or a bookmarks file. Folder "" = the favorites (bookmarks bar).</summary>
public sealed record ImportedBookmark(string Title, string Url, string Folder, DateTime Added);

/// <summary>A history entry read from another browser.</summary>
public sealed record ImportedVisit(string Title, string Url, int Visits, DateTime LastVisit);

/// <summary>Another browser's profile Arctolite can import from.</summary>
public sealed record BrowserProfileSource(string Browser, string Profile, string Folder, string? BookmarksFile, string? HistoryFile, bool Firefox);

/// <summary>
/// Importing and exporting bookmarks and history: Chrome / Edge / Brave profile files (the <c>Bookmarks</c> JSON and the
/// <c>History</c> SQLite database), Firefox's <c>places.sqlite</c>, and the Netscape bookmarks HTML every browser
/// imports and exports. Folders are paths joined with " / " ("" is the favorites bar). Files that browsers keep open
/// are copied first (shared read) so they can be read while the other browser runs.
/// </summary>
public static partial class BookmarkImport
{
    public const string FolderSep = " / ";
    static readonly DateTime ChromeEpoch = new(1601, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>Chrome's timestamps: microseconds since 1601 (UTC), as text in the JSON.</summary>
    public static DateTime FromChromeTime(long micro) => micro <= 0 ? default : SafeAdd(ChromeEpoch, micro).ToLocalTime();
    /// <summary>Firefox's: microseconds since 1970 (UTC).</summary>
    public static DateTime FromUnixMicro(long micro) => micro <= 0 ? default : SafeAdd(DateTime.UnixEpoch, micro).ToLocalTime();

    static DateTime SafeAdd(DateTime epoch, long micro)
    {
        try { return epoch.AddTicks(checked(micro * 10)); } catch { return default; }
    }

    static bool WebUrl(string? url) => Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" or "ftp" or "file";

    // ───────── Chrome / Edge / Brave: Bookmarks JSON ─────────

    /// <summary>Reads Chromium's Bookmarks file: the bar becomes the favorites, "Other" and "Mobile" become folders.</summary>
    public static List<ImportedBookmark> ParseChromeJson(string json)
    {
        var list = new List<ImportedBookmark>();
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true });
        if (!doc.RootElement.TryGetProperty("roots", out var roots) || roots.ValueKind != JsonValueKind.Object) return list;
        foreach (var root in roots.EnumerateObject())
        {
            if (root.Value.ValueKind != JsonValueKind.Object) continue;
            string folder = root.Name switch
            {
                "bookmark_bar" => "",
                "other" => "Other bookmarks",
                "synced" => "Mobile bookmarks",
                _ => Clean(Str(root.Value, "name")),
            };
            Walk(root.Value, folder, list, 0);
        }
        return list;
    }

    static void Walk(JsonElement node, string folder, List<ImportedBookmark> list, int depth)
    {
        if (depth > 30 || !node.TryGetProperty("children", out var kids) || kids.ValueKind != JsonValueKind.Array) return;
        foreach (var k in kids.EnumerateArray())
        {
            var type = Str(k, "type");
            var name = Str(k, "name");
            long.TryParse(Str(k, "date_added"), out var added);
            if (type == "url")
            {
                var url = Str(k, "url");
                if (WebUrl(url)) list.Add(new(name.Length > 0 ? name : url, url, folder, FromChromeTime(added)));
            }
            else if (type == "folder") Walk(k, Join(folder, Clean(name)), list, depth + 1);
        }
    }

    static string Str(JsonElement e, string p) => e.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    /// <summary>A folder name safe for a path (no separators, trimmed, not empty).</summary>
    public static string Clean(string name)
    {
        var n = (name ?? "").Replace(FolderSep.Trim(), "-").Replace('\n', ' ').Replace('\r', ' ').Trim();
        if (n.Length > 60) n = n[..60];
        return n.Length == 0 ? "Folder" : n;
    }

    public static string Join(string parent, string child) => parent.Length == 0 ? child : parent + FolderSep + child;

    // ───────── Netscape bookmarks HTML (Firefox / Chrome / Edge / Safari export) ─────────

    [GeneratedRegex(@"<(?<close>/?)(?<tag>dl|h3|a)\b(?<attrs>[^>]*)>", RegexOptions.IgnoreCase)]
    private static partial Regex TagRx();
    [GeneratedRegex(@"(?<name>[A-Za-z_]+)\s*=\s*(?:""(?<v>[^""]*)""|'(?<v>[^']*)'|(?<v>[^\s>]+))")]
    private static partial Regex AttrRx();

    /// <summary>
    /// Reads a bookmarks HTML file. Its loose markup (&lt;DT&gt; and &lt;P&gt; never closed) is read tag by tag:
    /// &lt;H3&gt; names the next &lt;DL&gt; folder, &lt;A HREF&gt; is a bookmark. The toolbar folder
    /// (PERSONAL_TOOLBAR_FOLDER, or the first top-level folder named like a bar) becomes the favorites.
    /// </summary>
    public static List<ImportedBookmark> ParseNetscapeHtml(string html)
    {
        var list = new List<ImportedBookmark>();
        var stack = new Stack<string>();
        string current = "";
        string? pending = null;
        bool started = false;
        int pos = 0;
        foreach (Match m in TagRx().Matches(html))
        {
            if (m.Index < pos) continue;
            var tag = m.Groups["tag"].Value.ToLowerInvariant();
            bool close = m.Groups["close"].Value == "/";
            var attrs = Attrs(m.Groups["attrs"].Value);
            if (tag == "dl" && !close)
            {
                stack.Push(current);
                if (!started) { started = true; pending = null; continue; } // the outer list: the root
                current = pending is null ? current : pending;
                pending = null;
            }
            else if (tag == "dl" && close)
            {
                current = stack.Count > 0 ? stack.Pop() : "";
                pending = null;
            }
            else if (tag == "h3" && !close)
            {
                int end = html.IndexOf("</h3", m.Index + m.Length, StringComparison.OrdinalIgnoreCase);
                if (end < 0) continue;
                var name = Text(html[(m.Index + m.Length)..end]);
                bool bar = attrs.ContainsKey("personal_toolbar_folder") && stack.Count <= 1 ||
                           stack.Count <= 1 && current.Length == 0 && name is "Bookmarks bar" or "Bookmarks Bar" or "Bookmarks Toolbar" or "Favorites bar" or "Favorites Bar" or "Favourites bar";
                pending = bar ? "" : Join(current, Clean(name));
                pos = end;
            }
            else if (tag == "a" && !close && attrs.TryGetValue("href", out var href))
            {
                int end = html.IndexOf("</a", m.Index + m.Length, StringComparison.OrdinalIgnoreCase);
                var title = end < 0 ? "" : Text(html[(m.Index + m.Length)..end]);
                href = WebUtility.HtmlDecode(href).Trim();
                long.TryParse(attrs.GetValueOrDefault("add_date"), out var secs);
                DateTime added = secs > 0 && secs < 253402300799 ? DateTimeOffset.FromUnixTimeSeconds(secs).LocalDateTime : default;
                if (WebUrl(href)) list.Add(new(title.Length > 0 ? title : href, href, current, added));
                if (end > 0) pos = end;
            }
        }
        return list;
    }

    static Dictionary<string, string> Attrs(string s)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match a in AttrRx().Matches(s)) d[a.Groups["name"].Value.ToLowerInvariant()] = a.Groups["v"].Value;
        return d;
    }

    static string Text(string inner) => WebUtility.HtmlDecode(Regex.Replace(inner, "<[^>]*>", "")).Trim();

    /// <summary>Writes the Netscape bookmarks HTML every browser imports (favorites as the toolbar folder).</summary>
    public static string ExportNetscapeHtml(IEnumerable<ImportedBookmark> items)
    {
        var sb = new StringBuilder();
        sb.Append("<!DOCTYPE NETSCAPE-Bookmark-file-1>\n<!-- This is an automatically generated file.\n     It will be read and overwritten.\n     DO NOT EDIT! -->\n");
        sb.Append("<META HTTP-EQUIV=\"Content-Type\" CONTENT=\"text/html; charset=UTF-8\">\n<TITLE>Bookmarks</TITLE>\n<H1>Bookmarks</H1>\n<DL><p>\n");
        var all = items.ToList();
        // A tree of folders, in the order they first appear. The favorites go in a toolbar folder.
        var node = new FolderNode("");
        foreach (var b in all)
        {
            var n = node;
            var path = b.Folder.Length == 0 ? new[] { "\u0001bar" } : b.Folder.Split(FolderSep);
            foreach (var part in path) n = n.Child(part);
            n.Items.Add(b);
        }
        void Write(FolderNode f, int depth)
        {
            var pad = new string(' ', depth * 4);
            foreach (var b in f.Items)
            {
                long secs = b.Added == default ? 0 : new DateTimeOffset(b.Added).ToUnixTimeSeconds();
                sb.Append(pad).Append("<DT><A HREF=\"").Append(WebUtility.HtmlEncode(b.Url)).Append('"');
                if (secs > 0) sb.Append(" ADD_DATE=\"").Append(secs).Append('"');
                sb.Append('>').Append(WebUtility.HtmlEncode(b.Title)).Append("</A>\n");
            }
            foreach (var c in f.Children)
            {
                bool bar = c.Name == "\u0001bar";
                sb.Append(pad).Append("<DT><H3").Append(bar ? " PERSONAL_TOOLBAR_FOLDER=\"true\"" : "").Append('>')
                  .Append(WebUtility.HtmlEncode(bar ? "Favorites bar" : c.Name)).Append("</H3>\n");
                sb.Append(pad).Append("<DL><p>\n");
                Write(c, depth + 1);
                sb.Append(pad).Append("</DL><p>\n");
            }
        }
        Write(node, 1);
        sb.Append("</DL><p>\n");
        return sb.ToString();
    }

    sealed class FolderNode(string name)
    {
        public string Name { get; } = name;
        public List<FolderNode> Children { get; } = new();
        public List<ImportedBookmark> Items { get; } = new();
        public FolderNode Child(string n)
        {
            var c = Children.FirstOrDefault(x => x.Name == n);
            if (c is null) { c = new FolderNode(n); Children.Add(c); }
            return c;
        }
    }

    // ───────── Firefox: places.sqlite ─────────

    /// <summary>Firefox's bookmarks: the toolbar is the favorites; the menu, other and mobile roots are folders.</summary>
    public static List<ImportedBookmark> ReadFirefoxBookmarks(string placesPath)
    {
        var list = new List<ImportedBookmark>();
        WithCopy(placesPath, db =>
        {
            // Folders first (id → path).
            var folders = new Dictionary<long, (long parent, string title, string guid)>();
            using (var cmd = db.CreateCommand())
            {
                cmd.CommandText = "SELECT id, parent, IFNULL(title,''), IFNULL(guid,'') FROM moz_bookmarks WHERE type = 2";
                using var r = cmd.ExecuteReader();
                while (r.Read()) folders[r.GetInt64(0)] = (r.GetInt64(1), r.GetString(2), r.GetString(3));
            }
            var paths = new Dictionary<long, string?>();
            string? PathOf(long id, int depth = 0)
            {
                if (paths.TryGetValue(id, out var p)) return p;
                if (depth > 40 || !folders.TryGetValue(id, out var f)) return null;
                string? result = f.guid switch
                {
                    "root________" => null,
                    "toolbar_____" => "",
                    "menu________" => "Bookmarks menu",
                    "unfiled_____" => "Other bookmarks",
                    "mobile______" => "Mobile bookmarks",
                    "tags________" => null,
                    _ => PathOf(f.parent, depth + 1) is { } parent ? Join(parent, Clean(f.title)) : null,
                };
                paths[id] = result;
                return result;
            }
            using var c2 = db.CreateCommand();
            c2.CommandText = "SELECT b.parent, IFNULL(b.title,''), p.url, IFNULL(b.dateAdded,0) FROM moz_bookmarks b JOIN moz_places p ON p.id = b.fk WHERE b.type = 1 ORDER BY b.parent, b.position";
            using var rd = c2.ExecuteReader();
            while (rd.Read())
            {
                var folder = PathOf(rd.GetInt64(0));
                if (folder is null) continue; // tags and other non-folders
                var url = rd.GetString(2);
                var title = rd.GetString(1);
                if (WebUrl(url)) list.Add(new(title.Length > 0 ? title : url, url, folder, FromUnixMicro(rd.GetInt64(3))));
            }
        });
        return list;
    }

    /// <summary>Firefox's history: the most recently visited pages.</summary>
    public static List<ImportedVisit> ReadFirefoxHistory(string placesPath, int max = 5000)
    {
        var list = new List<ImportedVisit>();
        WithCopy(placesPath, db =>
        {
            using var cmd = db.CreateCommand();
            cmd.CommandText = "SELECT url, IFNULL(title,''), visit_count, IFNULL(last_visit_date,0) FROM moz_places WHERE visit_count > 0 AND hidden = 0 ORDER BY last_visit_date DESC LIMIT $max";
            cmd.Parameters.AddWithValue("$max", max);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var url = r.GetString(0);
                if (WebUrl(url) && !url.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) list.Add(new(r.GetString(1), url, (int)Math.Min(int.MaxValue, r.GetInt64(2)), FromUnixMicro(r.GetInt64(3))));
            }
        });
        return list;
    }

    /// <summary>Chrome / Edge / Brave history (the <c>History</c> database's urls table).</summary>
    public static List<ImportedVisit> ReadChromeHistory(string historyPath, int max = 5000)
    {
        var list = new List<ImportedVisit>();
        WithCopy(historyPath, db =>
        {
            using var cmd = db.CreateCommand();
            cmd.CommandText = "SELECT url, IFNULL(title,''), visit_count, last_visit_time FROM urls WHERE hidden = 0 ORDER BY last_visit_time DESC LIMIT $max";
            cmd.Parameters.AddWithValue("$max", max);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var url = r.GetString(0);
                if (WebUrl(url) && !url.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) list.Add(new(r.GetString(1), url, (int)Math.Min(int.MaxValue, r.GetInt64(2)), FromChromeTime(r.GetInt64(3))));
            }
        });
        return list;
    }

    /// <summary>
    /// Opens a copy of a database another browser may hold open (and its -wal journal, so recent changes are in it),
    /// read only, then deletes the copy.
    /// </summary>
    static void WithCopy(string path, Action<SqliteConnection> read)
    {
        var dir = Path.Combine(Path.GetTempPath(), "ArctoliteImport-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var copy = Path.Combine(dir, "db.sqlite");
            CopyShared(path, copy);
            if (File.Exists(path + "-wal")) CopyShared(path + "-wal", copy + "-wal");
            using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = copy, Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString());
            db.Open();
            read(db);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    /// <summary>Copies a file the other browser has open (shared read/write/delete).</summary>
    public static void CopyShared(string from, string to)
    {
        using var src = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var dst = File.Create(to);
        src.CopyTo(dst);
    }

    /// <summary>Reads a Chromium Bookmarks file the other browser may have open.</summary>
    public static List<ImportedBookmark> ReadChromeBookmarks(string path)
    {
        using var src = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var sr = new StreamReader(src);
        return ParseChromeJson(sr.ReadToEnd());
    }

    // ───────── finding the other browsers' profiles ─────────

    /// <summary>
    /// Chrome, Edge, Brave, Vivaldi and Opera profiles under %LOCALAPPDATA% / %APPDATA% and Firefox profiles under
    /// %APPDATA%\Mozilla\Firefox\Profiles, with their display names where the browser keeps them.
    /// </summary>
    public static List<BrowserProfileSource> FindProfiles(string localAppData, string roamingAppData)
    {
        var found = new List<BrowserProfileSource>();
        var chromium = new (string name, string dir)[]
        {
            ("Google Chrome", Path.Combine(localAppData, "Google", "Chrome", "User Data")),
            ("Microsoft Edge", Path.Combine(localAppData, "Microsoft", "Edge", "User Data")),
            ("Brave", Path.Combine(localAppData, "BraveSoftware", "Brave-Browser", "User Data")),
            ("Vivaldi", Path.Combine(localAppData, "Vivaldi", "User Data")),
            ("Opera", Path.Combine(roamingAppData, "Opera Software", "Opera Stable")),
        };
        foreach (var (name, dir) in chromium)
        {
            try
            {
                if (!Directory.Exists(dir)) continue;
                var names = ProfileNames(Path.Combine(dir, "Local State"));
                // Opera keeps one profile in the folder itself.
                var candidates = new List<string> { dir };
                candidates.AddRange(Directory.GetDirectories(dir).Where(d => Path.GetFileName(d) is "Default" || Path.GetFileName(d).StartsWith("Profile ", StringComparison.Ordinal)).OrderBy(d => d == Path.Combine(dir, "Default") ? 0 : 1).ThenBy(d => d, StringComparer.Ordinal));
                foreach (var p in candidates)
                {
                    var bm = Path.Combine(p, "Bookmarks");
                    var hi = Path.Combine(p, "History");
                    if (!File.Exists(bm) && !File.Exists(hi)) continue;
                    var key = Path.GetFileName(p);
                    var display = names.TryGetValue(key, out var n) && n.Length > 0 ? n : p == dir ? "Default" : key;
                    found.Add(new(name, display, p, File.Exists(bm) ? bm : null, File.Exists(hi) ? hi : null, false));
                }
            }
            catch (Exception) { }
        }
        try
        {
            var ff = Path.Combine(roamingAppData, "Mozilla", "Firefox", "Profiles");
            if (Directory.Exists(ff))
                foreach (var p in Directory.GetDirectories(ff).OrderBy(d => d, StringComparer.Ordinal))
                {
                    var places = Path.Combine(p, "places.sqlite");
                    if (!File.Exists(places)) continue;
                    var key = Path.GetFileName(p);
                    int dot = key.IndexOf('.');
                    found.Add(new("Firefox", dot >= 0 ? key[(dot + 1)..] : key, p, places, places, true));
                }
        }
        catch (Exception) { }
        return found;
    }

    /// <summary>Chromium's profile names ("Default" → "Person 1"), from Local State.</summary>
    public static Dictionary<string, string> ProfileNames(string localStatePath)
    {
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            if (!File.Exists(localStatePath)) return d;
            using var src = new FileStream(localStatePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var doc = JsonDocument.Parse(src);
            if (doc.RootElement.TryGetProperty("profile", out var p) && p.TryGetProperty("info_cache", out var ic) && ic.ValueKind == JsonValueKind.Object)
                foreach (var e in ic.EnumerateObject()) d[e.Name] = Str(e.Value, "name");
        }
        catch (Exception) { }
        return d;
    }

    // ───────── merging ─────────

    /// <summary>
    /// The imported bookmarks that aren't already there (same address in the same folder), and the folder they go in:
    /// imports into the favorites keep their folders; with <paramref name="intoFolder"/> everything goes under it.
    /// </summary>
    public static List<ImportedBookmark> NewOnes(IEnumerable<ImportedBookmark> existing, IEnumerable<ImportedBookmark> imported, string intoFolder = "")
    {
        var have = new HashSet<string>(existing.Select(e => e.Folder + "\n" + e.Url), StringComparer.OrdinalIgnoreCase);
        var list = new List<ImportedBookmark>();
        foreach (var b in imported)
        {
            var folder = intoFolder.Length == 0 ? b.Folder : b.Folder.Length == 0 ? intoFolder : Join(intoFolder, b.Folder);
            var x = b with { Folder = folder };
            if (have.Add(x.Folder + "\n" + x.Url)) list.Add(x);
        }
        return list;
    }
}
