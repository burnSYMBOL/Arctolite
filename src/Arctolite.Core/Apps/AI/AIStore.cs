using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Data.Sqlite;

namespace Arctolite.Core.Apps.AI;

/// <summary>A page's readable text as cached.</summary>
public sealed record CachedPage(string Url, string Title, string Site, string? Date, string Text, string Kind, DateTimeOffset Fetched);

/// <summary>A provider's cool-down after it blocked or rate-limited us.</summary>
public sealed record ProviderBackoff(SearchProviderKind Provider, DateTimeOffset Until, int Failures, string Reason);

/// <summary>A document found by full-text search.</summary>
public sealed record DocumentMatch(string Path, string Title, string Snippet);

[JsonSerializable(typeof(List<AISource>))]
[JsonSerializable(typeof(List<SearchHit>))]
[JsonSerializable(typeof(List<string>))]
[JsonSerializable(typeof(MessageExtras))]
internal sealed partial class AIJson : JsonSerializerContext;

/// <summary>
/// Arctolite AI's one SQLite file (ai.db, WAL): conversations and messages (with an FTS5 index for history search),
/// attached documents (FTS5 too), the search-result and page-text caches, and each provider's back-off. One
/// connection, used under a lock — every call is short, and the engine calls it from background threads.
/// </summary>
public sealed class AIStore : IAIStore, IDisposable
{
    readonly SqliteConnection _db;
    readonly object _gate = new();
    readonly TimeProvider _time;
    int _putsSincePrune;

    /// <summary>The page cache is trimmed (oldest first) when its text grows past this.</summary>
    public long MaxPageCacheBytes { get; set; } = 200L * 1024 * 1024;

    public AIStore(string dbPath, TimeProvider? time = null)
    {
        _time = time ?? TimeProvider.System;
        if (dbPath != ":memory:") Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(dbPath))!);
        _db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = dbPath, Pooling = false }.ToString());
        _db.Open();
        Exec("PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL; PRAGMA foreign_keys=ON; PRAGMA busy_timeout=3000; PRAGMA temp_store=MEMORY;");
        Exec("""
            CREATE TABLE IF NOT EXISTS conversations(
              id INTEGER PRIMARY KEY, title TEXT NOT NULL, created INTEGER NOT NULL, updated INTEGER NOT NULL, pinned INTEGER NOT NULL DEFAULT 0);
            CREATE TABLE IF NOT EXISTS messages(
              id INTEGER PRIMARY KEY, conversation_id INTEGER NOT NULL REFERENCES conversations(id) ON DELETE CASCADE,
              role TEXT NOT NULL, text TEXT NOT NULL, sources TEXT, created INTEGER NOT NULL,
              prompt_tokens INTEGER NOT NULL DEFAULT 0, answer_tokens INTEGER NOT NULL DEFAULT 0, web INTEGER NOT NULL DEFAULT 0);
            CREATE INDEX IF NOT EXISTS messages_conv ON messages(conversation_id, id);
            CREATE VIRTUAL TABLE IF NOT EXISTS messages_fts USING fts5(text, content='messages', content_rowid='id', tokenize='unicode61 remove_diacritics 2');
            CREATE TRIGGER IF NOT EXISTS messages_ai AFTER INSERT ON messages BEGIN
              INSERT INTO messages_fts(rowid, text) VALUES (new.id, new.text); END;
            CREATE TRIGGER IF NOT EXISTS messages_ad AFTER DELETE ON messages BEGIN
              INSERT INTO messages_fts(messages_fts, rowid, text) VALUES ('delete', old.id, old.text); END;
            CREATE TRIGGER IF NOT EXISTS messages_au AFTER UPDATE OF text ON messages BEGIN
              INSERT INTO messages_fts(messages_fts, rowid, text) VALUES ('delete', old.id, old.text);
              INSERT INTO messages_fts(rowid, text) VALUES (new.id, new.text); END;

            CREATE TABLE IF NOT EXISTS documents(
              id INTEGER PRIMARY KEY, path TEXT NOT NULL UNIQUE, title TEXT NOT NULL, text TEXT NOT NULL, added INTEGER NOT NULL);
            CREATE VIRTUAL TABLE IF NOT EXISTS documents_fts USING fts5(title, text, content='documents', content_rowid='id', tokenize='unicode61 remove_diacritics 2');
            CREATE TRIGGER IF NOT EXISTS documents_ai AFTER INSERT ON documents BEGIN
              INSERT INTO documents_fts(rowid, title, text) VALUES (new.id, new.title, new.text); END;
            CREATE TRIGGER IF NOT EXISTS documents_ad AFTER DELETE ON documents BEGIN
              INSERT INTO documents_fts(documents_fts, rowid, title, text) VALUES ('delete', old.id, old.title, old.text); END;

            CREATE TABLE IF NOT EXISTS search_cache(key TEXT PRIMARY KEY, query TEXT NOT NULL, hits TEXT NOT NULL, created INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS page_cache(
              url TEXT PRIMARY KEY, title TEXT NOT NULL, site TEXT NOT NULL, date TEXT, text TEXT NOT NULL, kind TEXT NOT NULL, created INTEGER NOT NULL);
            CREATE INDEX IF NOT EXISTS page_cache_created ON page_cache(created);
            CREATE TABLE IF NOT EXISTS provider_backoff(provider TEXT PRIMARY KEY, until INTEGER NOT NULL, failures INTEGER NOT NULL, reason TEXT);
            """);
        // Added in 2.1: the documents attached to a question.
        if (!HasColumn("messages", "docs")) Exec("ALTER TABLE messages ADD COLUMN docs TEXT;");
        // Added in 2.2: everything else about a message, as JSON (MessageExtras), and folders/tags on conversations.
        if (!HasColumn("messages", "extras")) Exec("ALTER TABLE messages ADD COLUMN extras TEXT;");
        if (!HasColumn("conversations", "folder")) Exec("ALTER TABLE conversations ADD COLUMN folder TEXT NOT NULL DEFAULT '';");
        if (!HasColumn("conversations", "tags")) Exec("ALTER TABLE conversations ADD COLUMN tags TEXT;");
        // Added in 2.2: the library ("search my files") keeps each file's modified time and size, so re-indexing skips unchanged ones.
        if (!HasColumn("documents", "library")) Exec("ALTER TABLE documents ADD COLUMN library INTEGER NOT NULL DEFAULT 0; ALTER TABLE documents ADD COLUMN modified INTEGER NOT NULL DEFAULT 0; ALTER TABLE documents ADD COLUMN size INTEGER NOT NULL DEFAULT 0;");
        Exec("CREATE INDEX IF NOT EXISTS documents_library ON documents(library); CREATE TABLE IF NOT EXISTS provider_status(provider TEXT PRIMARY KEY, last_success INTEGER NOT NULL);");
    }

    bool HasColumn(string table, string column)
    {
        lock (_gate)
        {
            using var c = Cmd($"SELECT 1 FROM pragma_table_info('{table}') WHERE name=$n", ("$n", column));
            return c.ExecuteScalar() is not null;
        }
    }

    long Now => _time.GetUtcNow().ToUnixTimeMilliseconds();
    static DateTimeOffset FromMs(long ms) => DateTimeOffset.FromUnixTimeMilliseconds(ms);

    void Exec(string sql)
    {
        lock (_gate)
        {
            using var c = _db.CreateCommand();
            c.CommandText = sql;
            c.ExecuteNonQuery();
        }
    }

    SqliteCommand Cmd(string sql, params (string Name, object? Value)[] args)
    {
        var c = _db.CreateCommand();
        c.CommandText = sql;
        foreach (var (n, v) in args) c.Parameters.AddWithValue(n, v ?? DBNull.Value);
        return c;
    }

    // ---------------------------------------------------------------- conversations

    public long CreateConversation(string title)
    {
        lock (_gate)
        {
            using var c = Cmd("INSERT INTO conversations(title, created, updated) VALUES ($t, $n, $n); SELECT last_insert_rowid();", ("$t", title), ("$n", Now));
            return (long)c.ExecuteScalar()!;
        }
    }

    public bool ConversationExists(long id)
    {
        lock (_gate)
        {
            using var c = Cmd("SELECT 1 FROM conversations WHERE id=$id", ("$id", id));
            return c.ExecuteScalar() is not null;
        }
    }

    public long AddMessage(long conversationId, string role, string text, IReadOnlyList<AISource>? sources = null, int promptTokens = 0, int answerTokens = 0, bool web = false, IReadOnlyList<string>? documents = null, MessageExtras? extras = null)
    {
        lock (_gate)
        {
            using var tx = _db.BeginTransaction();
            using var c = Cmd("INSERT INTO messages(conversation_id, role, text, sources, created, prompt_tokens, answer_tokens, web, docs, extras) VALUES ($c, $r, $t, $s, $n, $p, $a, $w, $d, $x); SELECT last_insert_rowid();",
                ("$c", conversationId), ("$r", role), ("$t", text), ("$s", sources is { Count: > 0 } ? JsonSerializer.Serialize(sources.ToList(), AIJson.Default.ListAISource) : null),
                ("$n", Now), ("$p", promptTokens), ("$a", answerTokens), ("$w", web ? 1 : 0),
                ("$d", documents is { Count: > 0 } ? JsonSerializer.Serialize(documents.ToList(), AIJson.Default.ListString) : null),
                ("$x", ExtrasJson(extras)));
            c.Transaction = tx;
            var id = (long)c.ExecuteScalar()!;
            using var u = Cmd("UPDATE conversations SET updated=$n WHERE id=$c", ("$n", Now), ("$c", conversationId));
            u.Transaction = tx;
            u.ExecuteNonQuery();
            tx.Commit();
            return id;
        }
    }

    public bool DeleteLastExchange(long conversationId)
    {
        var m = Messages(conversationId); int at = m.Count - 1; while (at >= 0 && m[at].Role != "user") at--; if (at < 0) return false;
        for (int i = m.Count - 1; i >= at; i--) DeleteMessage(m[i].Id); return true;
    }

    public bool DeleteExchange(long conversationId, int fromEnd)
    {
        var m = Messages(conversationId); var asked = Enumerable.Range(0, m.Count).Where(i => m[i].Role == "user").ToList(); if (fromEnd < 1 || fromEnd > asked.Count) return false;
        int at = asked[^fromEnd], end = fromEnd == 1 ? m.Count : asked[^(fromEnd - 1)]; for (int i = end - 1; i >= at; i--) DeleteMessage(m[i].Id); return true;
    }

    public void DeleteMessage(long messageId)
    {
        lock (_gate) { using var c = Cmd("DELETE FROM messages WHERE id=$id", ("$id", messageId)); c.ExecuteNonQuery(); }
    }

    public IReadOnlyList<AIConversation> Conversations(int limit = 200)
    {
        lock (_gate)
        {
            using var c = Cmd("SELECT id, title, updated, pinned, folder, tags FROM conversations ORDER BY pinned DESC, updated DESC LIMIT $l", ("$l", limit));
            using var r = c.ExecuteReader();
            var list = new List<AIConversation>();
            while (r.Read()) list.Add(ReadConversation(r));
            return list;
        }
    }

    /// <summary>
    /// Full-text search over every message (each word must appear; the last one may be a prefix), best conversation
    /// first, with a short snippet of the matching message.
    /// </summary>
    public IReadOnlyList<(AIConversation Conversation, string Snippet)> Search(string query, int limit = 50)
    {
        var fts = FtsQuery(query);
        if (fts.Length == 0) return Array.Empty<(AIConversation, string)>();
        lock (_gate)
        {
            using var c = Cmd("""
                SELECT c.id, c.title, c.updated, c.pinned, c.folder, c.tags, snippet(messages_fts, 0, '', '', '…', 14) AS snip, bm25(messages_fts) AS score
                FROM messages_fts JOIN messages m ON m.id = messages_fts.rowid JOIN conversations c ON c.id = m.conversation_id
                WHERE messages_fts MATCH $q ORDER BY score LIMIT 400
                """, ("$q", fts));
            using var r = c.ExecuteReader();
            var seen = new HashSet<long>();
            var list = new List<(AIConversation, string)>();
            while (r.Read() && list.Count < limit)
            {
                var id = r.GetInt64(0);
                if (!seen.Add(id)) continue;
                list.Add((ReadConversation(r), r.GetString(6)));
            }
            return list;
        }
    }

    /// <summary>Columns id, title, updated, pinned, folder, tags (in that order).</summary>
    static AIConversation ReadConversation(SqliteDataReader r) =>
        new(r.GetInt64(0), r.GetString(1), FromMs(r.GetInt64(2)), r.GetInt64(3) != 0)
        {
            Folder = r.IsDBNull(4) ? "" : r.GetString(4),
            Tags = ReadPaths(r.IsDBNull(5) ? null : r.GetString(5)),
        };

    public void SetFolder(long conversationId, string folder)
    {
        lock (_gate) { using var c = Cmd("UPDATE conversations SET folder=$f WHERE id=$id", ("$f", (folder ?? "").Trim()), ("$id", conversationId)); c.ExecuteNonQuery(); }
    }

    /// <summary>Replaces the tags (trimmed, without duplicates or empty ones; case kept as first typed).</summary>
    public void SetTags(long conversationId, IReadOnlyList<string> tags)
    {
        var clean = new List<string>();
        foreach (var t in tags ?? Array.Empty<string>())
        {
            var x = (t ?? "").Trim().TrimStart('#').Trim();
            if (x.Length > 0 && !clean.Contains(x, StringComparer.OrdinalIgnoreCase)) clean.Add(x);
        }
        lock (_gate)
        {
            using var c = Cmd("UPDATE conversations SET tags=$t WHERE id=$id", ("$t", clean.Count == 0 ? null : JsonSerializer.Serialize(clean, AIJson.Default.ListString)), ("$id", conversationId));
            c.ExecuteNonQuery();
        }
    }

    /// <summary>The folders in use, alphabetically.</summary>
    public IReadOnlyList<string> Folders()
    {
        lock (_gate)
        {
            using var c = Cmd("SELECT DISTINCT folder FROM conversations WHERE folder <> '' ORDER BY folder COLLATE NOCASE");
            using var r = c.ExecuteReader();
            var list = new List<string>();
            while (r.Read()) list.Add(r.GetString(0));
            return list;
        }
    }

    /// <summary>Deletes unpinned conversations not updated for <paramref name="days"/> days (0 or less: none); returns how many.</summary>
    public int DeleteOlderThan(int days)
    {
        if (days <= 0) return 0;
        long min = Now - (long)TimeSpan.FromDays(days).TotalMilliseconds;
        lock (_gate)
        {
            using var c = Cmd("DELETE FROM conversations WHERE pinned = 0 AND updated < $m", ("$m", min));
            return c.ExecuteNonQuery();
        }
    }

    /// <summary>The conversation as Markdown: title, each question and answer (tool cards first), sources as numbered links.</summary>
    public string ExportMarkdown(long conversationId)
    {
        AIConversation? conv;
        lock (_gate)
        {
            using var c = Cmd("SELECT id, title, updated, pinned, folder, tags FROM conversations WHERE id=$id", ("$id", conversationId));
            using var r = c.ExecuteReader();
            conv = r.Read() ? ReadConversation(r) : null;
        }
        if (conv is null) return "";
        var sb = new StringBuilder();
        sb.Append("# ").Append(conv.Title.Replace('\n', ' ')).Append("\n\n");
        var meta = new List<string> { conv.Updated.ToLocalTime().ToString("d MMMM yyyy HH:mm", System.Globalization.CultureInfo.InvariantCulture) };
        if (conv.Folder.Length > 0) meta.Add("Folder: " + conv.Folder);
        if (conv.Tags.Count > 0) meta.Add("Tags: " + string.Join(", ", conv.Tags.Select(t => "#" + t)));
        sb.Append('*').Append(string.Join(" · ", meta)).Append("*\n\n");
        foreach (var m in Messages(conversationId))
        {
            if (m.Role == "user")
            {
                sb.Append("## ").Append(OneLine(m.Text)).Append("\n\n");
                if (m.Text.Contains('\n')) sb.Append(Quote(m.Text)).Append("\n\n");
                foreach (var d in m.DocumentPaths) sb.Append("Attached: ").Append(Link(Path.GetFileName(d), FileUrl(d))).Append("\n\n");
                if (m.Extras.Url is { Length: > 0 } u) sb.Append("About: ").Append(Link(u, u)).Append("\n\n");
                continue;
            }
            if (m.Role != "assistant") continue;
            foreach (var t in m.Extras.Tools ?? new())
            {
                sb.Append("> **").Append(OneLine(t.Title)).Append("**\n");
                sb.Append(Quote((t.Markdown ?? t.Text).Trim())).Append("\n\n");
            }
            sb.Append(m.Text.Trim()).Append("\n\n");
            if (m.Sources.Count > 0)
            {
                sb.Append("**Sources**\n\n");
                foreach (var src in m.Sources) sb.Append(src.Number).Append(". ").Append(Link(src.Title.Length > 0 ? src.Title : src.Url, src.Url)).Append(src.Site.Length > 0 ? " — " + src.Site : "").Append('\n');
                sb.Append('\n');
            }
            if (m.Extras.Images is { Count: > 0 } imgs)
            {
                sb.Append("**Pictures**\n\n");
                foreach (var i in imgs) sb.Append("- ").Append(Link(i.Title.Length > 0 ? i.Title : i.PageUrl, i.PageUrl)).Append('\n');
                sb.Append('\n');
            }
        }
        return sb.ToString().TrimEnd() + "\n";

        static string OneLine(string s) { var l = s.Trim().Split('\n')[0].Trim(); return l.Length > 200 ? l[..200] + "…" : l; }
        static string Quote(string s) => string.Join("\n", s.Replace("\r\n", "\n").Split('\n').Select(l => "> " + l));
        static string Link(string text, string url) => "[" + text.Replace("[", "\\[").Replace("]", "\\]").Replace('\n', ' ') + "](" + url.Replace(" ", "%20").Replace(")", "%29").Replace("(", "%28") + ")";
        static string FileUrl(string path) => Uri.TryCreate(path, UriKind.Absolute, out var u) ? u.AbsoluteUri : path;
    }

    /// <summary>A safe FTS5 query from free text: every word quoted (so operators can't break it), the last as a prefix.</summary>
    public static string FtsQuery(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var words = new List<string>();
        var sb = new StringBuilder();
        foreach (var ch in text)
        {
            if (char.IsLetterOrDigit(ch) || ch == '_') sb.Append(ch);
            else if (sb.Length > 0) { words.Add(sb.ToString()); sb.Clear(); }
        }
        if (sb.Length > 0) words.Add(sb.ToString());
        if (words.Count == 0) return "";
        return string.Join(' ', words.Select((w, i) => "\"" + w + "\"" + (i == words.Count - 1 ? "*" : "")));
    }

    public IReadOnlyList<AIMessage> Messages(long conversationId)
    {
        lock (_gate)
        {
            using var c = Cmd("SELECT id, role, text, sources, created, web, docs, extras FROM messages WHERE conversation_id=$c ORDER BY id", ("$c", conversationId));
            using var r = c.ExecuteReader();
            var list = new List<AIMessage>();
            while (r.Read())
                list.Add(new AIMessage(r.GetInt64(0), r.GetString(1), r.GetString(2), ReadSources(r.IsDBNull(3) ? null : r.GetString(3)), FromMs(r.GetInt64(4)))
                {
                    WebSearch = r.GetInt64(5) != 0,
                    DocumentPaths = ReadPaths(r.IsDBNull(6) ? null : r.GetString(6)),
                    Extras = ReadExtras(r.IsDBNull(7) ? null : r.GetString(7)),
                });
            return list;
        }
    }

    /// <summary>Extras as JSON (null when there's nothing); a picture over 256 KB isn't kept.</summary>
    static string? ExtrasJson(MessageExtras? x)
    {
        if (x is null || x == MessageExtras.None) return null;
        if (x.Tools is { Count: > 0 } tools && tools.Any(t => t.Png is { Length: > 256 * 1024 }))
            x = x with { Tools = tools.Select(t => t.Png is { Length: > 256 * 1024 } ? t with { Png = null } : t).ToList() };
        return JsonSerializer.Serialize(x, AIJson.Default.MessageExtras);
    }

    static MessageExtras ReadExtras(string? json)
    {
        if (string.IsNullOrEmpty(json)) return MessageExtras.None;
        try { return JsonSerializer.Deserialize(json, AIJson.Default.MessageExtras) ?? MessageExtras.None; }
        catch (JsonException) { return MessageExtras.None; }
    }

    /// <summary>Replaces a message's text (Continue appends to an answer); the FTS trigger re-indexes it.</summary>
    public void UpdateMessageText(long messageId, string text)
    {
        lock (_gate) { using var c = Cmd("UPDATE messages SET text=$t WHERE id=$id", ("$t", text), ("$id", messageId)); c.ExecuteNonQuery(); }
    }

    public void UpdateExtras(long messageId, MessageExtras extras)
    {
        lock (_gate) { using var c = Cmd("UPDATE messages SET extras=$x WHERE id=$id", ("$x", ExtrasJson(extras)), ("$id", messageId)); c.ExecuteNonQuery(); }
    }

    static IReadOnlyList<string> ReadPaths(string? json)
    {
        if (string.IsNullOrEmpty(json)) return Array.Empty<string>();
        try { return JsonSerializer.Deserialize(json, AIJson.Default.ListString) ?? new(); }
        catch (JsonException) { return Array.Empty<string>(); }
    }

    static IReadOnlyList<AISource> ReadSources(string? json)
    {
        if (string.IsNullOrEmpty(json)) return Array.Empty<AISource>();
        try { return JsonSerializer.Deserialize(json, AIJson.Default.ListAISource) ?? new(); }
        catch (JsonException) { return Array.Empty<AISource>(); }
    }

    public void Rename(long conversationId, string title)
    {
        lock (_gate) { using var c = Cmd("UPDATE conversations SET title=$t WHERE id=$id", ("$t", title.Trim()), ("$id", conversationId)); c.ExecuteNonQuery(); }
    }

    public void SetPinned(long conversationId, bool pinned)
    {
        lock (_gate) { using var c = Cmd("UPDATE conversations SET pinned=$p WHERE id=$id", ("$p", pinned ? 1 : 0), ("$id", conversationId)); c.ExecuteNonQuery(); }
    }

    public void Delete(long conversationId)
    {
        lock (_gate) { using var c = Cmd("DELETE FROM conversations WHERE id=$id", ("$id", conversationId)); c.ExecuteNonQuery(); }
    }

    public void DeleteAll()
    {
        lock (_gate)
        {
            using var c = Cmd("DELETE FROM messages; DELETE FROM conversations; INSERT INTO messages_fts(messages_fts) VALUES('rebuild');");
            c.ExecuteNonQuery();
        }
        Vacuum();
    }

    /// <summary>Forgets cached searches and pages, and every provider's cool-down (history and documents stay).</summary>
    public void ClearCache()
    {
        lock (_gate) { using var c = Cmd("DELETE FROM search_cache; DELETE FROM page_cache; DELETE FROM provider_backoff;"); c.ExecuteNonQuery(); }
        Vacuum();
    }

    void Vacuum()
    {
        try { Exec("PRAGMA wal_checkpoint(TRUNCATE); VACUUM;"); } catch (SqliteException) { /* busy: next time */ }
    }

    // ---------------------------------------------------------------- documents

    /// <summary>Remembers a document's text (replacing an older copy of the same file) so it can be searched later.</summary>
    public void IndexDocument(AIDocument doc)
    {
        lock (_gate)
        {
            using var tx = _db.BeginTransaction();
            using (var d = Cmd("DELETE FROM documents WHERE path=$p", ("$p", doc.Path))) { d.Transaction = tx; d.ExecuteNonQuery(); }
            using (var i = Cmd("INSERT INTO documents(path, title, text, added) VALUES ($p, $t, $x, $n)", ("$p", doc.Path), ("$t", doc.Title), ("$x", doc.Text), ("$n", Now))) { i.Transaction = tx; i.ExecuteNonQuery(); }
            tx.Commit();
        }
    }

    public IReadOnlyList<DocumentMatch> SearchDocuments(string query, int limit = 20)
    {
        var fts = FtsQuery(query);
        if (fts.Length == 0) return Array.Empty<DocumentMatch>();
        lock (_gate)
        {
            using var c = Cmd("""
                SELECT d.path, d.title, snippet(documents_fts, 1, '', '', '…', 16)
                FROM documents_fts JOIN documents d ON d.id = documents_fts.rowid
                WHERE documents_fts MATCH $q ORDER BY bm25(documents_fts, 4.0, 1.0) LIMIT $l
                """, ("$q", fts), ("$l", limit));
            using var r = c.ExecuteReader();
            var list = new List<DocumentMatch>();
            while (r.Read()) list.Add(new DocumentMatch(r.GetString(0), r.GetString(1), r.GetString(2)));
            return list;
        }
    }

    public AIDocument? GetDocument(string path)
    {
        lock (_gate)
        {
            using var c = Cmd("SELECT path, title, text FROM documents WHERE path=$p", ("$p", path));
            using var r = c.ExecuteReader();
            return r.Read() ? new AIDocument(r.GetString(0), r.GetString(1), r.GetString(2)) : null;
        }
    }

    // ---------------------------------------------------------------- library ("search my files")

    /// <summary>Adds or replaces a library file's text, with its modified time and size (so unchanged files are skipped next time).</summary>
    public void IndexLibraryDocument(AIDocument doc, DateTime modifiedUtc, long size)
    {
        lock (_gate)
        {
            using var tx = _db.BeginTransaction();
            using (var d = Cmd("DELETE FROM documents WHERE path=$p", ("$p", doc.Path))) { d.Transaction = tx; d.ExecuteNonQuery(); }
            using (var i = Cmd("INSERT INTO documents(path, title, text, added, library, modified, size) VALUES ($p, $t, $x, $n, 1, $m, $s)",
                ("$p", doc.Path), ("$t", doc.Title), ("$x", doc.Text), ("$n", Now), ("$m", modifiedUtc.Ticks), ("$s", size))) { i.Transaction = tx; i.ExecuteNonQuery(); }
            tx.Commit();
        }
    }

    /// <summary>Every library file indexed, with the modified time (UTC ticks) and size it had then.</summary>
    public Dictionary<string, (long ModifiedTicks, long Size)> LibraryFiles()
    {
        lock (_gate)
        {
            using var c = Cmd("SELECT path, modified, size FROM documents WHERE library = 1");
            using var r = c.ExecuteReader();
            var map = new Dictionary<string, (long, long)>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
            while (r.Read()) map[r.GetString(0)] = (r.GetInt64(1), r.GetInt64(2));
            return map;
        }
    }

    /// <summary>
    /// The library files that best match a question (any of its words; ranked by FTS5's BM25 with titles weighted
    /// up), with their whole text for passage ranking.
    /// </summary>
    public IReadOnlyList<AIDocument> SearchLibrary(string question, int limit = 4)
    {
        var words = AIText.Keywords(question, 10);
        if (words.Count == 0) return Array.Empty<AIDocument>();
        var fts = string.Join(" OR ", words.Select(w => "\"" + w.Replace("\"", "") + "\"" + (w.Length >= 4 ? "*" : "")));
        lock (_gate)
        {
            using var c = Cmd("""
                SELECT d.path, d.title, d.text
                FROM documents_fts JOIN documents d ON d.id = documents_fts.rowid
                WHERE documents_fts MATCH $q AND d.library = 1 ORDER BY bm25(documents_fts, 4.0, 1.0) LIMIT $l
                """, ("$q", fts), ("$l", limit));
            using var r = c.ExecuteReader();
            var list = new List<AIDocument>();
            while (r.Read()) list.Add(new AIDocument(r.GetString(0), r.GetString(1), r.GetString(2)));
            return list;
        }
    }

    public int LibraryCount()
    {
        lock (_gate) { using var c = Cmd("SELECT COUNT(*) FROM documents WHERE library = 1"); return (int)(long)c.ExecuteScalar()!; }
    }

    // ---------------------------------------------------------------- provider status

    public void SetProviderSuccess(SearchProviderKind provider, DateTimeOffset when)
    {
        lock (_gate)
        {
            using var c = Cmd("INSERT OR REPLACE INTO provider_status(provider, last_success) VALUES ($p, $t)", ("$p", provider.ToString()), ("$t", when.ToUnixTimeMilliseconds()));
            c.ExecuteNonQuery();
        }
    }

    public Dictionary<SearchProviderKind, DateTimeOffset> ProviderSuccesses()
    {
        lock (_gate)
        {
            using var c = Cmd("SELECT provider, last_success FROM provider_status");
            using var r = c.ExecuteReader();
            var map = new Dictionary<SearchProviderKind, DateTimeOffset>();
            while (r.Read()) if (Enum.TryParse<SearchProviderKind>(r.GetString(0), out var p)) map[p] = FromMs(r.GetInt64(1));
            return map;
        }
    }

    public void RemoveDocument(string path)
    {
        lock (_gate) { using var c = Cmd("DELETE FROM documents WHERE path=$p", ("$p", path)); c.ExecuteNonQuery(); }
    }

    // ---------------------------------------------------------------- search and page cache

    public IReadOnlyList<SearchHit>? GetSearch(string key, TimeSpan maxAge)
    {
        lock (_gate)
        {
            using var c = Cmd("SELECT hits FROM search_cache WHERE key=$k AND created >= $min", ("$k", key), ("$min", Now - (long)maxAge.TotalMilliseconds));
            if (c.ExecuteScalar() is not string json) return null;
            try { return JsonSerializer.Deserialize(json, AIJson.Default.ListSearchHit); }
            catch (JsonException) { return null; }
        }
    }

    public void PutSearch(string key, string query, IReadOnlyList<SearchHit> hits)
    {
        lock (_gate)
        {
            using var c = Cmd("INSERT OR REPLACE INTO search_cache(key, query, hits, created) VALUES ($k, $q, $h, $n)",
                ("$k", key), ("$q", query), ("$h", JsonSerializer.Serialize(hits.ToList(), AIJson.Default.ListSearchHit)), ("$n", Now));
            c.ExecuteNonQuery();
        }
    }

    public CachedPage? GetPage(string url, TimeSpan maxAge)
    {
        lock (_gate)
        {
            using var c = Cmd("SELECT url, title, site, date, text, kind, created FROM page_cache WHERE url=$u AND created >= $min", ("$u", url), ("$min", Now - (long)maxAge.TotalMilliseconds));
            using var r = c.ExecuteReader();
            return r.Read() ? new CachedPage(r.GetString(0), r.GetString(1), r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3), r.GetString(4), r.GetString(5), FromMs(r.GetInt64(6))) : null;
        }
    }

    public void PutPage(CachedPage page)
    {
        lock (_gate)
        {
            using var c = Cmd("INSERT OR REPLACE INTO page_cache(url, title, site, date, text, kind, created) VALUES ($u, $t, $s, $d, $x, $k, $n)",
                ("$u", page.Url), ("$t", page.Title), ("$s", page.Site), ("$d", page.Date), ("$x", page.Text), ("$k", page.Kind), ("$n", Now));
            c.ExecuteNonQuery();
        }
        if (Interlocked.Increment(ref _putsSincePrune) >= 25) { _putsSincePrune = 0; PruneCache(TimeSpan.FromDays(7)); }
    }

    /// <summary>Drops cache entries older than <paramref name="maxAge"/> and trims the page cache to <see cref="MaxPageCacheBytes"/>.</summary>
    public void PruneCache(TimeSpan maxAge)
    {
        lock (_gate)
        {
            long min = Now - (long)maxAge.TotalMilliseconds;
            using (var c = Cmd("DELETE FROM search_cache WHERE created < $m; DELETE FROM page_cache WHERE created < $m;", ("$m", min))) c.ExecuteNonQuery();
            using var size = Cmd("SELECT COALESCE(SUM(length(text)), 0) FROM page_cache");
            long total = (long)size.ExecuteScalar()!;
            if (total <= MaxPageCacheBytes) return;
            // Oldest first until 80 % of the limit.
            using var r = Cmd("SELECT url, length(text) FROM page_cache ORDER BY created").ExecuteReader();
            var drop = new List<string>();
            while (r.Read() && total > MaxPageCacheBytes * 0.8) { drop.Add(r.GetString(0)); total -= r.GetInt64(1); }
            r.Close();
            foreach (var url in drop) { using var d = Cmd("DELETE FROM page_cache WHERE url=$u", ("$u", url)); d.ExecuteNonQuery(); }
        }
    }

    public long PageCacheBytes()
    {
        lock (_gate) { using var c = Cmd("SELECT COALESCE(SUM(length(text)), 0) FROM page_cache"); return (long)c.ExecuteScalar()!; }
    }

    // ---------------------------------------------------------------- provider back-off

    public ProviderBackoff? GetBackoff(SearchProviderKind provider)
    {
        lock (_gate)
        {
            using var c = Cmd("SELECT until, failures, reason FROM provider_backoff WHERE provider=$p", ("$p", provider.ToString()));
            using var r = c.ExecuteReader();
            return r.Read() ? new ProviderBackoff(provider, FromMs(r.GetInt64(0)), (int)r.GetInt64(1), r.IsDBNull(2) ? "" : r.GetString(2)) : null;
        }
    }

    public void SetBackoff(ProviderBackoff b)
    {
        lock (_gate)
        {
            using var c = Cmd("INSERT OR REPLACE INTO provider_backoff(provider, until, failures, reason) VALUES ($p, $u, $f, $r)",
                ("$p", b.Provider.ToString()), ("$u", b.Until.ToUnixTimeMilliseconds()), ("$f", b.Failures), ("$r", b.Reason));
            c.ExecuteNonQuery();
        }
    }

    public void ClearBackoff(SearchProviderKind provider)
    {
        lock (_gate) { using var c = Cmd("DELETE FROM provider_backoff WHERE provider=$p", ("$p", provider.ToString())); c.ExecuteNonQuery(); }
    }

    public void ClearAllBackoffs()
    {
        lock (_gate) { using var c = Cmd("DELETE FROM provider_backoff"); c.ExecuteNonQuery(); }
    }

    public IReadOnlyList<ProviderBackoff> Backoffs()
    {
        lock (_gate)
        {
            using var c = Cmd("SELECT provider, until, failures, reason FROM provider_backoff");
            using var r = c.ExecuteReader();
            var list = new List<ProviderBackoff>();
            while (r.Read())
                if (Enum.TryParse<SearchProviderKind>(r.GetString(0), out var p))
                    list.Add(new ProviderBackoff(p, FromMs(r.GetInt64(1)), (int)r.GetInt64(2), r.IsDBNull(3) ? "" : r.GetString(3)));
            return list;
        }
    }

    public void Dispose()
    {
        lock (_gate) { _db.Dispose(); }
    }
}
