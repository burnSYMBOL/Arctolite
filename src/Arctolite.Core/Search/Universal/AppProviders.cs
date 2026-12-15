using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using Arctolite.Core.Apps.Calendar;
using Arctolite.Core.Apps.Mail;
using Arctolite.Core.Apps.Messages;
using Arctolite.Core.Apps.Reminders;
using Microsoft.Data.Sqlite;

namespace Arctolite.Core.Search.Universal;

/// <summary>Reads a JSON file once and again only after it changes on disk (by size and last-write time).</summary>
sealed class StampedFile<T> where T : class
{
    readonly ConcurrentDictionary<string, (long Ticks, long Size, T? Value)> _cache = new(StringComparer.OrdinalIgnoreCase);
    readonly Func<string, T?> _read;
    public StampedFile(Func<string, T?> read) => _read = read;

    public T? Get(string path)
    {
        try
        {
            var fi = new FileInfo(path);
            if (!fi.Exists) { _cache.TryRemove(path, out _); return null; }
            long ticks = fi.LastWriteTimeUtc.Ticks, size = fi.Length;
            if (_cache.TryGetValue(path, out var c) && c.Ticks == ticks && c.Size == size) return c.Value;
            var v = _read(path);
            _cache[path] = (ticks, size, v);
            return v;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    public static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    /// <summary>A JSON reader that shares the file with an app writing it, and gives null for a broken file.</summary>
    public static StampedFile<T> ForJson() => new(path =>
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return JsonSerializer.Deserialize<T>(fs, Json);
        }
        catch (JsonException) { return null; }
    });
}

static class When
{
    public static string Short(DateTime d, DateTime now)
    {
        var c = CultureInfo.CurrentCulture;
        if (d.Date == now.Date) return d.ToString("t", c);
        if (Math.Abs((d.Date - now.Date).TotalDays) < 7) return d.ToString("ddd", c) + " " + d.ToString("t", c);
        return d.Year == now.Year ? d.ToString("d MMM", c) : d.ToString("d MMM yyyy", c);
    }

    public static string Join(params string?[] parts) => string.Join(" · ", parts.Where(p => !string.IsNullOrWhiteSpace(p)));
}

// ─────────────────────────────────────────────────────────── Notes

/// <summary>
/// Arctolite Notes: the quick notes (Markdown and text files in its Notes folder) and its recent files that are
/// plain text. Matches titles and text; opens the file in Notes.
/// </summary>
public sealed class NotesSearchProvider : ISearchProvider
{
    readonly string _notesDir;
    readonly Func<IEnumerable<string>>? _recent;
    readonly ConcurrentDictionary<string, (long Ticks, string Title, string Text)> _files = new(StringComparer.OrdinalIgnoreCase);
    static readonly HashSet<string> TextExt = new(StringComparer.OrdinalIgnoreCase) { ".md", ".txt", ".markdown", ".text", ".log", ".csv", ".json", ".xml", ".ini", ".yaml", ".yml" };
    const int MaxFiles = 3000, MaxBytes = 256 * 1024;

    /// <param name="notesDir">The Notes folder (quick notes).</param>
    /// <param name="recent">Notes' recent files (any folder); only plain-text ones are read.</param>
    public NotesSearchProvider(string notesDir, Func<IEnumerable<string>>? recent = null) { _notesDir = notesDir; _recent = recent; }

    public string Key => "notes";
    public string Title => "Notes";
    public string AppKey => "notes";

    public Task<IReadOnlyList<SearchResult>> SearchAsync(SearchQuery q, CancellationToken ct)
    {
        var results = new List<SearchResult>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        IEnumerable<string> quick = Directory.Exists(_notesDir)
            ? Directory.EnumerateFiles(_notesDir).Where(f => TextExt.Contains(Path.GetExtension(f))).Take(MaxFiles)
            : Enumerable.Empty<string>();
        var recent = (_recent?.Invoke() ?? Enumerable.Empty<string>()).Where(f => TextExt.Contains(Path.GetExtension(f))).Take(60);
        foreach (var path in quick.Select(p => (p, true)).Concat(recent.Select(p => (p, false))))
        {
            ct.ThrowIfCancellationRequested();
            if (!seen.Add(path.p)) continue;
            if (Read(path.p, path.Item2) is not { } f) continue;
            var score = SearchText.Score(q, f.Title, f.Text, f.Modified, q.Now);
            if (score <= 0) continue;
            var folder = path.Item2 ? null : Path.GetDirectoryName(path.p);
            results.Add(new SearchResult(f.Title, When.Join(When.Short(f.Modified, q.Now), SearchText.Snippet(f.Text, q, 80), folder), "note", "notes", path.p, score, f.Modified));
        }
        return Task.FromResult<IReadOnlyList<SearchResult>>(results);
    }

    (string Title, string Text, DateTime Modified)? Read(string path, bool quickNote)
    {
        try
        {
            var fi = new FileInfo(path);
            if (!fi.Exists || fi.Length > 4 * MaxBytes) return null;
            long ticks = fi.LastWriteTimeUtc.Ticks;
            if (!_files.TryGetValue(path, out var c) || c.Ticks != ticks)
            {
                string text;
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var r = new StreamReader(fs, detectEncodingFromByteOrderMarks: true))
                {
                    var buf = new char[MaxBytes];
                    int n = r.ReadBlock(buf, 0, buf.Length);
                    text = new string(buf, 0, n);
                }
                if (text.IndexOf('\0') >= 0) text = ""; // binary
                c = (ticks, quickNote ? NoteTitle(text) : Path.GetFileName(path), text);
                _files[path] = c;
            }
            return (c.Title, c.Text, fi.LastWriteTime);
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    /// <summary>A quick note's title: its first non-empty line without Markdown heading or list marks (as Notes shows it).</summary>
    public static string NoteTitle(string text)
    {
        int lines = 0;
        foreach (var raw in text.Split('\n'))
        {
            var t = raw.Trim().TrimStart('#', ' ', '-', '*').Trim();
            if (t.Length > 0) return t.Length > 60 ? t[..60] + "…" : t;
            if (++lines > 20) break;
        }
        return "New note";
    }
}

// ─────────────────────────────────────────────────────────── Mail

/// <summary>
/// Arctolite Mail's cached message headers (subject, sender, recipients and the preview line), from its
/// Cache\&lt;account&gt;\&lt;folder&gt;.json files. Nothing goes online.
/// </summary>
public sealed class MailSearchProvider : ISearchProvider
{
    readonly string _cacheRoot;
    readonly StampedFile<FolderCache> _files = StampedFile<FolderCache>.ForJson();

    /// <param name="cacheRoot">Mail's data folder\Cache.</param>
    public MailSearchProvider(string cacheRoot) => _cacheRoot = cacheRoot;

    public string Key => "mail";
    public string Title => "Mail";
    public string AppKey => "mail";

    public Task<IReadOnlyList<SearchResult>> SearchAsync(SearchQuery q, CancellationToken ct)
    {
        var best = new Dictionary<string, (SearchResult R, int Rank)>(StringComparer.Ordinal);
        if (!Directory.Exists(_cacheRoot)) return Task.FromResult<IReadOnlyList<SearchResult>>(Array.Empty<SearchResult>());
        foreach (var file in Directory.EnumerateFiles(_cacheRoot, "*.json", SearchOption.AllDirectories))
        {
            ct.ThrowIfCancellationRequested();
            if (Path.GetFileName(file).Equals("folders.json", StringComparison.OrdinalIgnoreCase)) continue;
            if (_files.Get(file) is not { } cache) continue;
            List<MailHeader> headers;
            lock (cache) headers = cache.Headers.ToList();
            foreach (var h in headers)
            {
                var role = MailFolderInfo.RoleFromName(h.Folder);
                if (role is FolderRole.Trash or FolderRole.Junk) continue;
                var date = h.Date.LocalDateTime;
                var score = SearchText.Score(q, h.Subject, h.FromName + " " + h.FromAddress + " " + h.To + " " + h.Preview, date, q.Now);
                if (score <= 0) continue;
                var r = new SearchResult(string.IsNullOrWhiteSpace(h.Subject) ? "(no subject)" : h.Subject,
                    When.Join(h.Sender, When.Short(date, q.Now), SearchText.Snippet(h.Preview, q, 70)),
                    "mail", "mail", AppLinks.Mail(h.AccountId, h.Folder, h.Uid), score, date);
                // The same message in two folders (Gmail's All Mail): keep the inbox copy.
                var key = h.MessageId ?? h.Key;
                int rank = role == FolderRole.Inbox ? 0 : role == FolderRole.All ? 2 : 1;
                if (!best.TryGetValue(key, out var have) || rank < have.Rank) best[key] = (r, rank);
            }
        }
        return Task.FromResult<IReadOnlyList<SearchResult>>(best.Values.Select(v => v.R).ToList());
    }
}

// ─────────────────────────────────────────────────────────── Messages

/// <summary>
/// Texts from Phone Link, as read by Arctolite Messages (the data is passed in: the app's own read, or a private
/// copy). One result per conversation: its best-matching message. Message text is never logged.
/// </summary>
public sealed class MessagesSearchProvider : ISearchProvider
{
    readonly Func<CancellationToken, Task<(PhoneLinkData Data, string DeviceId)?>> _data;

    public MessagesSearchProvider(Func<CancellationToken, Task<(PhoneLinkData Data, string DeviceId)?>> data) => _data = data;

    public string Key => "messages";
    public string Title => "Messages";
    public string AppKey => "messages";

    public async Task<IReadOnlyList<SearchResult>> SearchAsync(SearchQuery q, CancellationToken ct)
    {
        if (await _data(ct).ConfigureAwait(false) is not { } d) return Array.Empty<SearchResult>();
        return Search(d.Data, d.DeviceId, q, ct);
    }

    public static IReadOnlyList<SearchResult> Search(PhoneLinkData data, string deviceId, SearchQuery q, CancellationToken ct = default)
    {
        var titles = data.Conversations.ToDictionary(c => c.ThreadId, c => c.Title);
        var best = new Dictionary<long, SearchResult>();
        // A conversation's name matches: its newest message.
        foreach (var c in data.Conversations)
        {
            var s = SearchText.Score(q, c.Title, null, c.LastTime.ToLocalTime(), q.Now);
            if (s > 0) best[c.ThreadId] = new SearchResult(c.Title, When.Join(When.Short(c.LastTime.ToLocalTime(), q.Now), SearchText.Collapse(c.Preview, 90)),
                "message", "messages", AppLinks.MessagesThread(deviceId, c.ThreadId), s, c.LastTime.ToLocalTime());
        }
        int n = 0;
        foreach (var m in data.Messages)
        {
            if ((++n & 1023) == 0) ct.ThrowIfCancellationRequested();
            if (string.IsNullOrEmpty(m.Body) && string.IsNullOrEmpty(m.Subject)) continue;
            var title = titles.TryGetValue(m.ThreadId, out var t) ? t : m.Address;
            var local = m.Time.ToLocalTime();
            var s = SearchText.Score(q, null, (m.Subject + " " + m.Body).Trim(), local, q.Now);
            if (s <= 0 || best.TryGetValue(m.ThreadId, out var have) && have.Score >= s) continue;
            best[m.ThreadId] = new SearchResult(title, When.Join((m.FromMe ? "You: " : "") + SearchText.Snippet(m.Body, q, 80), When.Short(local, q.Now)),
                "message", "messages", AppLinks.MessagesThread(deviceId, m.ThreadId), s, local);
        }
        return best.Values.ToList();
    }
}

// ─────────────────────────────────────────────────────────── Calendar

/// <summary>Arctolite Calendar's own events (calendars.json): title, place and notes. Opens the event at its next time.</summary>
public sealed class CalendarSearchProvider : ISearchProvider
{
    readonly string _file;
    readonly StampedFile<CalendarData> _data = StampedFile<CalendarData>.ForJson();

    /// <param name="calendarsJson">Calendar's data folder\calendars.json.</param>
    public CalendarSearchProvider(string calendarsJson) => _file = calendarsJson;

    public string Key => "calendar";
    public string Title => "Calendar";
    public string AppKey => "calendar";

    public Task<IReadOnlyList<SearchResult>> SearchAsync(SearchQuery q, CancellationToken ct) =>
        Task.FromResult(Search(_data.Get(_file)?.Events ?? new List<CalEvent>(), q, ct));

    public static IReadOnlyList<SearchResult> Search(IReadOnlyList<CalEvent> events, SearchQuery q, CancellationToken ct = default)
    {
        var results = new List<SearchResult>();
        foreach (var e in events)
        {
            ct.ThrowIfCancellationRequested();
            if (e.RecurrenceId is not null) continue; // a changed repeat: its series is found instead
            // Upcoming first: the next time it happens (or the last time, for past events).
            DateTime start = e.Start;
            if (e.Repeats)
            {
                try { if (EventExpander.NextAfter(e, events, q.Now) is { } next) start = next.Start; }
                catch (Exception) { }
            }
            // Recency from the event's time; anything ahead counts as close.
            var score = SearchText.Score(q, e.Title, (e.Location ?? "") + " " + (e.Notes ?? ""), start > q.Now ? q.Now : start, q.Now);
            if (score <= 0) continue;
            if (start >= q.Now.Date) score += 5;
            var time = e.AllDay ? start.ToString("ddd d MMM yyyy", CultureInfo.CurrentCulture) : start.ToString("ddd d MMM yyyy", CultureInfo.CurrentCulture) + " " + start.ToString("t", CultureInfo.CurrentCulture);
            results.Add(new SearchResult(string.IsNullOrWhiteSpace(e.Title) ? "(no title)" : e.Title, When.Join(time, e.Location, e.Repeats ? "repeats" : null),
                "event", "calendar", AppLinks.CalendarEvent(e.Uid, start), score, start));
        }
        return results;
    }
}

// ─────────────────────────────────────────────────────────── Reminders

/// <summary>Arctolite Reminders (reminders.json): title and notes; open ones above completed ones.</summary>
public sealed class RemindersSearchProvider : ISearchProvider
{
    readonly string _file;
    readonly StampedFile<RemindersData> _data = StampedFile<RemindersData>.ForJson();

    public RemindersSearchProvider(string remindersJson) => _file = remindersJson;

    public string Key => "reminders";
    public string Title => "Reminders";
    public string AppKey => "reminders";

    public Task<IReadOnlyList<SearchResult>> SearchAsync(SearchQuery q, CancellationToken ct) =>
        Task.FromResult(_data.Get(_file) is { } d ? Search(d, q) : (IReadOnlyList<SearchResult>)Array.Empty<SearchResult>());

    public static IReadOnlyList<SearchResult> Search(RemindersData d, SearchQuery q)
    {
        var lists = d.Lists.ToDictionary(l => l.Id, l => l.Name);
        var results = new List<SearchResult>();
        foreach (var r in d.Items)
        {
            var score = SearchText.Score(q, r.Title, r.Notes, r.Due ?? r.Created, q.Now);
            if (score <= 0) continue;
            if (r.Completed) score *= 0.6;
            var due = r.Due is { } dd ? (r.HasTime ? dd.ToString("ddd d MMM", CultureInfo.CurrentCulture) + " " + dd.ToString("t", CultureInfo.CurrentCulture) : dd.ToString("ddd d MMM", CultureInfo.CurrentCulture)) : null;
            results.Add(new SearchResult(r.Title, When.Join(lists.TryGetValue(r.ListId, out var ln) ? ln : null, r.Completed ? "Completed" : due, SearchText.Snippet(r.Notes, q, 60)),
                "reminder", "reminders", AppLinks.Reminder(r.Id), score, r.Due ?? r.Created));
        }
        return results;
    }
}

// ─────────────────────────────────────────────────────────── Arctolite AI

/// <summary>
/// Arctolite AI's chat history (ai.db): conversation titles and the text of every message, through the database's
/// own full-text index. Opened read-only, so it never gets in the app's way.
/// </summary>
public sealed class AIChatSearchProvider : ISearchProvider
{
    readonly string _db;
    public AIChatSearchProvider(string dbPath) => _db = dbPath;

    public string Key => "ai";
    public string Title => "Arctolite AI chats";
    public string AppKey => "ai";

    public Task<IReadOnlyList<SearchResult>> SearchAsync(SearchQuery q, CancellationToken ct)
    {
        if (!File.Exists(_db)) return Task.FromResult<IReadOnlyList<SearchResult>>(Array.Empty<SearchResult>());
        var found = new Dictionary<long, SearchResult>();
        using var c = Open(_db);
        using (var busy = c.CreateCommand()) { busy.CommandText = "PRAGMA busy_timeout=1500"; busy.ExecuteNonQuery(); }
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT id, title, updated FROM conversations ORDER BY updated DESC LIMIT 3000";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var when = DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(2)).LocalDateTime;
                var title = r.GetString(1);
                var s = SearchText.Score(q, title, null, when, q.Now);
                if (s > 0) found[r.GetInt64(0)] = new SearchResult(title, When.Short(when, q.Now), "chat", "ai", AppLinks.AIConversation(r.GetInt64(0)), s, when);
            }
        }
        ct.ThrowIfCancellationRequested();
        var fts = Apps.AI.AIStore.FtsQuery(q.Text);
        if (fts.Length > 0)
        {
            try
            {
                using var cmd = c.CreateCommand();
                cmd.CommandText = """
                    SELECT c.id, c.title, c.updated, m.text
                    FROM messages_fts JOIN messages m ON m.id = messages_fts.rowid JOIN conversations c ON c.id = m.conversation_id
                    WHERE messages_fts MATCH $q ORDER BY bm25(messages_fts) LIMIT 200
                    """;
                cmd.Parameters.AddWithValue("$q", fts);
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    ct.ThrowIfCancellationRequested();
                    long id = r.GetInt64(0);
                    var when = DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(2)).LocalDateTime;
                    var text = r.GetString(3);
                    var s = SearchText.Score(q, r.GetString(1), text, when, q.Now);
                    if (s <= 0) s = 30; // the index matched a word form the plain match doesn't (prefix of the last word)
                    if (found.TryGetValue(id, out var have) && have.Score >= s) continue;
                    found[id] = new SearchResult(r.GetString(1), When.Join(When.Short(when, q.Now), SearchText.Snippet(text, q, 80)), "chat", "ai", AppLinks.AIConversation(id), s, when);
                }
            }
            catch (SqliteException) { } // an old database without the index
        }
        return Task.FromResult<IReadOnlyList<SearchResult>>(found.Values.ToList());
    }

    /// <summary>Read-only; a WAL database whose shared-memory file is missing may refuse that, so then plain (still only read).</summary>
    static SqliteConnection Open(string path)
    {
        var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        try { c.Open(); return c; }
        catch (SqliteException)
        {
            c.Dispose();
            c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString());
            c.Open();
            return c;
        }
    }
}

// ─────────────────────────────────────────────────────────── Bible

/// <summary>
/// Arctolite Bible: a typed reference ("john 3 16") goes straight to the passage; words find verses in the
/// translation being read (its own full-text index). Verses rank below personal data.
/// </summary>
public sealed class BibleSearchProvider : ISearchProvider
{
    readonly Func<string?> _textPath;
    public BibleSearchProvider(Func<string?> textPath) => _textPath = textPath;

    public string Key => "bible";
    public string Title => "Bible";
    public string AppKey => "bible";

    public Task<IReadOnlyList<SearchResult>> SearchAsync(SearchQuery q, CancellationToken ct)
    {
        var results = new List<SearchResult>();
        var path = _textPath();
        Apps.Bible.BibleText? text = null;
        try
        {
            if (path is not null && File.Exists(path)) text = Apps.Bible.BibleText.Open(path);
            if (LooksLikeReference(q.Text) && Apps.Bible.BibleReference.Parse(q.Text) is { } reference)
            {
                string? verse = null;
                try { verse = text?.Passage(reference) is { Count: > 0 } v ? string.Join(" ", v.Take(3).Select(x => x.Text)) : null; } catch (SqliteException) { }
                results.Add(new SearchResult(reference.ToString(), verse is null ? "Open in Bible" : SearchText.Collapse(verse, 110), "verse", "bible", AppLinks.Bible(reference.ToString()), 95));
                return Task.FromResult<IReadOnlyList<SearchResult>>(results);
            }
            // Words: only when they're specific enough (two letters match half the Bible).
            if (text is null || q.Terms.All(t => t.Length < 4)) return Task.FromResult<IReadOnlyList<SearchResult>>(results);
            ct.ThrowIfCancellationRequested();
            var (hits, _) = text.Search(q.Text, null, 8, bestFirst: true);
            int i = 0;
            foreach (var h in hits)
            {
                var r = h.Verse.Reference;
                // Below a note or mail with the same words: 40 down to 33.
                results.Add(new SearchResult(r.ToString(), SearchText.Snippet(h.Verse.Text, q, 100), "verse", "bible", AppLinks.Bible(r.ToString()), 40 - i++));
            }
        }
        catch (SqliteException) { }
        finally { text?.Dispose(); }
        return Task.FromResult<IReadOnlyList<SearchResult>>(results);
    }

    /// <summary>A book name and a chapter number ("john 3", "1 cor 13:4", "ps 23") — not just any words.</summary>
    public static bool LooksLikeReference(string text)
    {
        var t = text.Trim();
        return t.Length is > 2 and < 40 && char.IsDigit(t[^1]) && t.Any(char.IsLetter) && t.Count(char.IsLetter) >= 2;
    }
}
