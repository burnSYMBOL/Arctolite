using System.Text;
using Microsoft.Data.Sqlite;

namespace Arctolite.Core.Apps.Bible;

/// <summary>A verse as read back: number, text, words-of-Jesus ranges, paragraph start.</summary>
public sealed record Verse(int Book, int Chapter, int Number, string Text, IReadOnlyList<(int Start, int Length)> Red, bool Paragraph)
{
    public int Id => BibleText.Id(Book, Chapter, Number);
    public BibleReference Reference => new(Book, Chapter, Number);
}

/// <summary>A search hit: the verse and its text with the matched words between \u0002 and \u0003.</summary>
public sealed record SearchHit(Verse Verse, string Marked);

/// <summary>Which part of the Bible a search covers.</summary>
public sealed record SearchScope(int FirstBook = 1, int LastBook = 66)
{
    public static SearchScope Everything { get; } = new();
    public static SearchScope OldTestament { get; } = new(1, 39);
    public static SearchScope NewTestament { get; } = new(40, 66);
    public static SearchScope Book(int book) => new(book, book);
}

/// <summary>
/// One translation's SQLite file: the verses (id = book·1 000 000 + chapter·1000 + verse, so canonical order is id
/// order) with an FTS5 index (unicode61, accents folded: "dios" finds "Dios" and "Díos"), and a small metadata table.
/// </summary>
public sealed class BibleText : IDisposable
{
    public static int Id(int book, int chapter, int verse) => book * 1_000_000 + chapter * 1000 + verse;

    readonly SqliteConnection _db;
    readonly object _gate = new();
    public string Path { get; }

    BibleText(string path, SqliteConnection db) { Path = path; _db = db; }

    /// <summary>Opens a translation file read-only.</summary>
    public static BibleText Open(string path)
    {
        var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        db.Open();
        return new BibleText(path, db);
    }

    /// <summary>Writes a translation file from imported verses (replacing any file at <paramref name="path"/>).</summary>
    public static void Create(string path, IEnumerable<ImportedVerse> verses, IReadOnlyDictionary<string, string> meta)
    {
        if (File.Exists(path)) File.Delete(path);
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = false }.ToString());
        db.Open();
        Exec(db, """
            PRAGMA journal_mode = OFF;
            PRAGMA synchronous = OFF;
            CREATE TABLE meta(key TEXT PRIMARY KEY, value TEXT NOT NULL);
            CREATE TABLE verses(id INTEGER PRIMARY KEY, book INTEGER NOT NULL, chapter INTEGER NOT NULL, verse INTEGER NOT NULL, text TEXT NOT NULL, red TEXT NOT NULL DEFAULT '', para INTEGER NOT NULL DEFAULT 0);
            CREATE VIRTUAL TABLE verses_fts USING fts5(text, content='verses', content_rowid='id', tokenize='unicode61 remove_diacritics 2');
            """);
        using (var tx = db.BeginTransaction())
        {
            using var cmd = db.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT OR REPLACE INTO verses(id, book, chapter, verse, text, red, para) VALUES ($id, $b, $c, $v, $t, $r, $p)";
            var pid = cmd.Parameters.Add("$id", SqliteType.Integer);
            var pb = cmd.Parameters.Add("$b", SqliteType.Integer);
            var pc = cmd.Parameters.Add("$c", SqliteType.Integer);
            var pv = cmd.Parameters.Add("$v", SqliteType.Integer);
            var pt = cmd.Parameters.Add("$t", SqliteType.Text);
            var pr = cmd.Parameters.Add("$r", SqliteType.Text);
            var pp = cmd.Parameters.Add("$p", SqliteType.Integer);
            int n = 0;
            var noted = new List<ImportedVerse>();
            foreach (var v in verses)
            {
                if (v.Notes is { Count: > 0 }) noted.Add(v);
                pid.Value = Id(v.Book, v.Chapter, v.Verse);
                pb.Value = v.Book; pc.Value = v.Chapter; pv.Value = v.Verse;
                pt.Value = v.Text; pr.Value = v.Red; pp.Value = v.Paragraph ? 1 : 0;
                cmd.ExecuteNonQuery();
                n++;
            }
            WriteNotes(db, tx, noted);
            using var m = db.CreateCommand();
            m.Transaction = tx;
            m.CommandText = "INSERT OR REPLACE INTO meta(key, value) VALUES ($k, $v)";
            var pk = m.Parameters.Add("$k", SqliteType.Text);
            var pval = m.Parameters.Add("$v", SqliteType.Text);
            foreach (var (k, val) in meta.Append(new KeyValuePair<string, string>("verses", n.ToString())))
            {
                pk.Value = k; pval.Value = val;
                m.ExecuteNonQuery();
            }
            tx.Commit();
        }
        Exec(db, "INSERT INTO verses_fts(verses_fts) VALUES('rebuild'); INSERT INTO verses_fts(verses_fts) VALUES('optimize');");
    }

    /// <summary>The footnotes, in a table of their own that's only there when a text brings some.</summary>
    static void WriteNotes(SqliteConnection db, SqliteTransaction tx, List<ImportedVerse> noted)
    {
        if (noted.Count == 0) return;
        using var c = db.CreateCommand();
        c.Transaction = tx;
        c.CommandText = "CREATE TABLE notes(id INTEGER NOT NULL, at INTEGER NOT NULL, text TEXT NOT NULL); CREATE INDEX notes_id ON notes(id);";
        c.ExecuteNonQuery();
        c.CommandText = "INSERT INTO notes(id, at, text) VALUES ($id, $at, $t)";
        var id = c.Parameters.Add("$id", SqliteType.Integer);
        var at = c.Parameters.Add("$at", SqliteType.Integer);
        var text = c.Parameters.Add("$t", SqliteType.Text);
        foreach (var v in noted)
            foreach (var n in v.Notes!)
            {
                id.Value = Id(v.Book, v.Chapter, v.Verse); at.Value = n.At; text.Value = n.Text;
                c.ExecuteNonQuery();
            }
    }

    /// <summary>A chapter's footnotes by verse number (none for texts without them, or saved before they were kept).</summary>
    public ILookup<int, VerseFootnote> Footnotes(int book, int chapter)
    {
        var list = new List<(int Verse, VerseFootnote Note)>();
        lock (_gate)
        {
            try
            {
                using var c = _db.CreateCommand();
                c.CommandText = "SELECT id, at, text FROM notes WHERE id BETWEEN $a AND $b ORDER BY id, at, rowid";
                c.Parameters.AddWithValue("$a", Id(book, chapter, 0));
                c.Parameters.AddWithValue("$b", Id(book, chapter, 999));
                using var r = c.ExecuteReader();
                while (r.Read()) list.Add((r.GetInt32(0) % 1000, new VerseFootnote(r.GetInt32(1), r.GetString(2))));
            }
            catch (SqliteException) { }
        }
        return list.ToLookup(x => x.Verse, x => x.Note);
    }

    /// <summary>This text has footnotes.</summary>
    public bool HasFootnotes
    {
        get { lock (_gate) { using var c = _db.CreateCommand(); c.CommandText = "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = 'notes'"; return c.ExecuteScalar() is not null; } }
    }

    static void Exec(SqliteConnection db, string sql)
    {
        using var c = db.CreateCommand();
        c.CommandText = sql;
        c.ExecuteNonQuery();
    }

    public string? Meta(string key)
    {
        lock (_gate)
        {
            using var c = _db.CreateCommand();
            c.CommandText = "SELECT value FROM meta WHERE key = $k";
            c.Parameters.AddWithValue("$k", key);
            return c.ExecuteScalar() as string;
        }
    }

    public int VerseCount => int.TryParse(Meta("verses"), out var n) ? n : 0;

    static Verse Read(SqliteDataReader r) => new(r.GetInt32(0), r.GetInt32(1), r.GetInt32(2), r.GetString(3), ParseRed(r.GetString(4)), r.GetInt32(5) != 0);

    const string Columns = "book, chapter, verse, text, red, para";

    /// <summary>"12:5,40:3" → ranges.</summary>
    public static IReadOnlyList<(int Start, int Length)> ParseRed(string red)
    {
        if (red.Length == 0) return Array.Empty<(int, int)>();
        var list = new List<(int, int)>();
        foreach (var part in red.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            int colon = part.IndexOf(':');
            if (colon > 0 && int.TryParse(part[..colon], out var s) && int.TryParse(part[(colon + 1)..], out var l)) list.Add((s, l));
        }
        return list;
    }

    /// <summary>A chapter's verses in order (empty when this translation doesn't have it).</summary>
    public List<Verse> Chapter(int book, int chapter) => Range(Id(book, chapter, 0), Id(book, chapter, 999));

    /// <summary>The verses of a reference (a chapter, a verse or a range).</summary>
    public List<Verse> Passage(BibleReference r) => Range(r.StartId, r.EndId);

    List<Verse> Range(int from, int to)
    {
        lock (_gate)
        {
            using var c = _db.CreateCommand();
            c.CommandText = $"SELECT {Columns} FROM verses WHERE id BETWEEN $a AND $b ORDER BY id";
            c.Parameters.AddWithValue("$a", from);
            c.Parameters.AddWithValue("$b", to);
            using var r = c.ExecuteReader();
            var list = new List<Verse>();
            while (r.Read()) list.Add(Read(r));
            return list;
        }
    }

    /// <summary>The number of chapters this translation has for a book.</summary>
    public int Chapters(int book)
    {
        lock (_gate)
        {
            using var c = _db.CreateCommand();
            c.CommandText = "SELECT MAX(chapter) FROM verses WHERE id BETWEEN $a AND $b";
            c.Parameters.AddWithValue("$a", Id(book, 0, 0));
            c.Parameters.AddWithValue("$b", Id(book, 999, 999));
            return c.ExecuteScalar() is long n ? (int)n : 0;
        }
    }

    /// <summary>
    /// Full-text search. Words must all appear (any order; the last may be the start of a word); text in double
    /// quotes is a phrase. Results in Bible order (or best match first), with the total number of matches.
    /// </summary>
    public (List<SearchHit> Hits, int Total) Search(string query, SearchScope? scope = null, int limit = 300, bool bestFirst = false)
    {
        var fts = FtsQuery(query);
        if (fts.Length == 0) return (new(), 0);
        scope ??= SearchScope.Everything;
        lock (_gate)
        {
            try
            {
                using var count = _db.CreateCommand();
                count.CommandText = "SELECT COUNT(*) FROM verses_fts WHERE verses_fts MATCH $q AND rowid BETWEEN $a AND $b";
                count.Parameters.AddWithValue("$q", fts);
                count.Parameters.AddWithValue("$a", Id(scope.FirstBook, 0, 0));
                count.Parameters.AddWithValue("$b", Id(scope.LastBook, 999, 999));
                int total = Convert.ToInt32(count.ExecuteScalar());
                using var c = _db.CreateCommand();
                c.CommandText = $"""
                    SELECT v.book, v.chapter, v.verse, v.text, v.red, v.para, highlight(verses_fts, 0, char(2), char(3))
                    FROM verses_fts JOIN verses v ON v.id = verses_fts.rowid
                    WHERE verses_fts MATCH $q AND verses_fts.rowid BETWEEN $a AND $b
                    ORDER BY {(bestFirst ? "bm25(verses_fts)" : "verses_fts.rowid")} LIMIT $n
                    """;
                c.Parameters.AddWithValue("$q", fts);
                c.Parameters.AddWithValue("$a", Id(scope.FirstBook, 0, 0));
                c.Parameters.AddWithValue("$b", Id(scope.LastBook, 999, 999));
                c.Parameters.AddWithValue("$n", limit);
                using var r = c.ExecuteReader();
                var hits = new List<SearchHit>();
                while (r.Read()) hits.Add(new SearchHit(Read(r), r.GetString(6)));
                return (hits, total);
            }
            catch (SqliteException) { return (new(), 0); }
        }
    }

    /// <summary>
    /// A safe FTS5 query from what someone typed: each word quoted (operators can't break it), the last one also as a
    /// prefix; "quoted text" stays a phrase.
    /// </summary>
    public static string FtsQuery(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var parts = new List<string>();
        var phrases = text.Split('"');
        for (int i = 0; i < phrases.Length; i++)
        {
            var words = Words(phrases[i]);
            if (words.Count == 0) continue;
            if (i % 2 == 1) parts.Add("\"" + string.Join(' ', words) + "\"");
            else parts.AddRange(words.Select(w => "\"" + w + "\""));
        }
        if (parts.Count == 0) return "";
        // Typing as you search: the last plain word also matches longer words.
        if (!text.TrimEnd().EndsWith('"') && parts[^1].Length > 3) parts[^1] += "*";
        return string.Join(' ', parts);

        static List<string> Words(string s)
        {
            var list = new List<string>();
            var sb = new StringBuilder();
            foreach (var ch in s)
            {
                // Apostrophes split words, as the index does ("don’t" is "don" + "t").
                if (char.IsLetterOrDigit(ch)) sb.Append(ch);
                else if (sb.Length > 0) { list.Add(sb.ToString()); sb.Clear(); }
            }
            if (sb.Length > 0) list.Add(sb.ToString());
            return list;
        }
    }

    public void Dispose()
    {
        lock (_gate) _db.Dispose();
    }
}
