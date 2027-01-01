using Arctolite.Core.Apps.AI;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Arctolite.Tests;

/// <summary>An ai.db written by Arctolite AI 2.1 opens in 2.2 with its history, search and documents intact.</summary>
public class AIStoreMigrationTests
{
    /// <summary>2.1's schema (AIStore at 1fa6952), with a little data in it.</summary>
    static string Make21Database()
    {
        var dir = Path.Combine(Path.GetTempPath(), "arct-21-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "ai.db");
        using var db = new SqliteConnection($"Data Source={path};Pooling=False");
        db.Open();
        using var c = db.CreateCommand();
        c.CommandText = """
            PRAGMA journal_mode=WAL;
            CREATE TABLE conversations(id INTEGER PRIMARY KEY, title TEXT NOT NULL, created INTEGER NOT NULL, updated INTEGER NOT NULL, pinned INTEGER NOT NULL DEFAULT 0);
            CREATE TABLE messages(id INTEGER PRIMARY KEY, conversation_id INTEGER NOT NULL REFERENCES conversations(id) ON DELETE CASCADE,
              role TEXT NOT NULL, text TEXT NOT NULL, sources TEXT, created INTEGER NOT NULL,
              prompt_tokens INTEGER NOT NULL DEFAULT 0, answer_tokens INTEGER NOT NULL DEFAULT 0, web INTEGER NOT NULL DEFAULT 0);
            CREATE INDEX messages_conv ON messages(conversation_id, id);
            CREATE VIRTUAL TABLE messages_fts USING fts5(text, content='messages', content_rowid='id', tokenize='unicode61 remove_diacritics 2');
            CREATE TRIGGER messages_ai AFTER INSERT ON messages BEGIN INSERT INTO messages_fts(rowid, text) VALUES (new.id, new.text); END;
            CREATE TRIGGER messages_ad AFTER DELETE ON messages BEGIN INSERT INTO messages_fts(messages_fts, rowid, text) VALUES ('delete', old.id, old.text); END;
            CREATE TRIGGER messages_au AFTER UPDATE OF text ON messages BEGIN
              INSERT INTO messages_fts(messages_fts, rowid, text) VALUES ('delete', old.id, old.text);
              INSERT INTO messages_fts(rowid, text) VALUES (new.id, new.text); END;
            CREATE TABLE documents(id INTEGER PRIMARY KEY, path TEXT NOT NULL UNIQUE, title TEXT NOT NULL, text TEXT NOT NULL, added INTEGER NOT NULL);
            CREATE VIRTUAL TABLE documents_fts USING fts5(title, text, content='documents', content_rowid='id', tokenize='unicode61 remove_diacritics 2');
            CREATE TRIGGER documents_ai AFTER INSERT ON documents BEGIN INSERT INTO documents_fts(rowid, title, text) VALUES (new.id, new.title, new.text); END;
            CREATE TRIGGER documents_ad AFTER DELETE ON documents BEGIN INSERT INTO documents_fts(documents_fts, rowid, title, text) VALUES ('delete', old.id, old.title, old.text); END;
            CREATE TABLE search_cache(key TEXT PRIMARY KEY, query TEXT NOT NULL, hits TEXT NOT NULL, created INTEGER NOT NULL);
            CREATE TABLE page_cache(url TEXT PRIMARY KEY, title TEXT NOT NULL, site TEXT NOT NULL, date TEXT, text TEXT NOT NULL, kind TEXT NOT NULL, created INTEGER NOT NULL);
            CREATE INDEX page_cache_created ON page_cache(created);
            CREATE TABLE provider_backoff(provider TEXT PRIMARY KEY, until INTEGER NOT NULL, failures INTEGER NOT NULL, reason TEXT);
            ALTER TABLE messages ADD COLUMN docs TEXT;
            INSERT INTO conversations(id, title, created, updated, pinned) VALUES (1, 'Old chat', 1700000000000, 1700000000000, 1);
            INSERT INTO messages(conversation_id, role, text, sources, created, web, docs) VALUES (1, 'user', 'when did the zeppelin first fly', NULL, 1700000000000, 1, '["C:\\Docs\\air.pdf"]');
            INSERT INTO messages(conversation_id, role, text, sources, created, web, docs) VALUES (1, 'assistant', 'The first zeppelin flew in 1900 [1].', '[{"Number":1,"Title":"LZ 1","Url":"https://en.wikipedia.org/wiki/LZ_1","Site":"wikipedia.org","Snippet":null}]', 1700000001000, 1, NULL);
            INSERT INTO documents(path, title, text, added) VALUES ('/docs/airships.txt', 'Airships', 'Rigid airships were built by Count Zeppelin.', 1700000000000);
            """;
        c.ExecuteNonQuery();
        return path;
    }

    [Fact]
    public void A_21_database_opens_with_history_search_and_documents()
    {
        var path = Make21Database();
        using (var store = new AIStore(path))
        {
            var conv = Assert.Single(store.Conversations());
            Assert.True(conv.Pinned);
            Assert.Equal("", conv.Folder);
            Assert.Empty(conv.Tags);
            var msgs = store.Messages(1);
            Assert.Equal(new[] { "user", "assistant" }, msgs.Select(m => m.Role));
            Assert.Equal(MessageExtras.None, msgs[0].Extras);
            Assert.Single(msgs[0].DocumentPaths);
            Assert.Equal("LZ 1", Assert.Single(msgs[1].Sources).Title);
            Assert.Single(store.Search("zeppelin"));

            // 2.2 writes on the old rows: Continue's text update keeps the FTS index right, extras and folders save.
            store.UpdateMessageText(msgs[1].Id, "LZ 1 flew over Lake Constance [1].");
            store.UpdateExtras(msgs[1].Id, new MessageExtras { ModelKey = "gemma3-1b", FollowUps = new() { "How fast was it?" } });
            Assert.Single(store.Search("constance"));
            Assert.Empty(store.Search("1900"));
            store.SetFolder(1, "History");
            Assert.Equal("gemma3-1b", store.Messages(1)[1].Extras.ModelKey);

            // The old attached document is still found, and isn't counted as a library file.
            Assert.Single(store.SearchDocuments("airships"));
            Assert.Equal(0, store.LibraryCount());
            store.IndexLibraryDocument(new AIDocument("/lib/balloons.txt", "Balloons", "Hot air balloons rise because warm air is lighter."), DateTime.UtcNow, 10);
            Assert.Equal(1, store.LibraryCount());
        }
        // Opening it again (columns already there) works too, and deleting the conversation cleans the FTS index.
        using (var store = new AIStore(path))
        {
            Assert.Equal("History", store.Conversations()[0].Folder);
            store.Delete(1);
            Assert.Empty(store.Search("constance"));
            Assert.Empty(store.Search("zeppelin"));
        }
    }
}
