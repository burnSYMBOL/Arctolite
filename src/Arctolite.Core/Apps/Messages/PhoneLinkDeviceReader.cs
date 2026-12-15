using Microsoft.Data.Sqlite;

namespace Arctolite.Core.Apps.Messages;

/// <summary>One database file in a phone's folder, as the diagnostics show it: never any contents, only names and sizes.</summary>
/// <param name="File">The file name ("phone.db"), or a path relative to the phone's folder when it's deeper.</param>
/// <param name="Tables">Table names (no columns, no rows).</param>
/// <param name="Messages">Messages found in it (-1: not read for messages).</param>
/// <param name="Header">What the file's first bytes say it is (null: not looked at).</param>
public sealed record DbFileInfo(string File, long Bytes, bool HasWal, IReadOnlyList<string> Tables, int Messages, string? Error, DbHeader? Header = null);

/// <summary>What reading one phone's folder found.</summary>
public sealed class DeviceRead
{
    /// <summary>The messages (null: no database held any and none could be read).</summary>
    public PhoneLinkData? Data { get; init; }
    /// <summary>The database the messages came from ("phone.db"), or null.</summary>
    public string? SourceFile { get; init; }
    public List<DbFileInfo> Files { get; } = new();
    /// <summary>The kind, now that the databases were looked at too.</summary>
    public PhoneKind Kind { get; init; }
    public string KindReason { get; init; } = "";
    /// <summary>
    /// Every database in the phone's folder is encrypted (no SQLite header, random bytes): newer Phone Link builds
    /// protect their stores, so nothing can be read from them and messages come from Phone Link's window only.
    /// </summary>
    public bool Encrypted => Files.Count > 0 && Files.All(f => f.Header == DbHeader.Encrypted);
}

/// <summary>
/// Reads one linked phone whatever kind it is. Android: phone.db (see <see cref="PhoneLinkReader"/>). iPhone: Phone
/// Link for iOS gets messages over Bluetooth (MAP) and nothing public says where (or whether) it keeps them, so every
/// other database in the phone's folder is tried with the same column-guessing schema discovery; the first one that
/// yields messages wins. When none does, the app falls back to reading Phone Link's window (UI side).
/// </summary>
public static class PhoneLinkDeviceReader
{
    /// <summary>Databases bigger than this aren't copied (thumbnail caches).</summary>
    const long MaxBytes = 300_000_000;

    /// <summary>
    /// Reads the phone. With <paramref name="inventory"/>, every database is opened (for the diagnostics' table list)
    /// instead of stopping at the first one with messages.
    /// </summary>
    public static DeviceRead Read(PhoneDevice device, string workFolder, Action<string>? log = null, bool inventory = false)
    {
        var files = Candidates(device);
        Directory.CreateDirectory(workFolder);
        var contacts = File.Exists(device.ContactsDb) && DbFileCheck.Inspect(device.ContactsDb) is null or DbHeader.Sqlite ? PhoneLinkReader.CopyDatabase(device.ContactsDb, Path.Combine(workFolder, "contacts"), log) : null;
        PhoneLinkData? best = null, phoneDbData = null;
        string? source = null;
        bool androidTexts = false;
        var infos = new List<DbFileInfo>();
        var tableNames = new List<string>();
        int i = 0;
        foreach (var f in files)
        {
            i++;
            var rel = Path.GetRelativePath(device.DatabaseFolder, f);
            var name = Path.GetFileName(f);
            long bytes = 0;
            try { bytes = new FileInfo(f).Length; } catch (IOException) { }
            bool hasWal = File.Exists(f + "-wal");
            // Only the first 4 KB: cheap enough for every file on every read.
            var header = DbFileCheck.Inspect(f);
            bool messageDb = !PhoneLinkLocator.NotMessageDbs.Contains(name, StringComparer.OrdinalIgnoreCase);
            if (best is not null && !inventory) { infos.Add(new DbFileInfo(rel, bytes, hasWal, Array.Empty<string>(), -1, null, header)); continue; }
            // Databases that never hold texts (photos, calls, notifications) aren't copied on an ordinary read: an iPhone
            // is read again every 15 s while Messages is on screen, and copying a big photos.db each time would be heavy.
            // The diagnostics (inventory) still open them for their table names.
            if (!messageDb && !inventory && !(name.Equals("contacts.db", StringComparison.OrdinalIgnoreCase) && contacts is not null))
            { infos.Add(new DbFileInfo(rel, bytes, hasWal, Array.Empty<string>(), -1, DbFileCheck.Describe(header ?? DbHeader.Sqlite), header)); continue; }
            if (bytes > MaxBytes) { infos.Add(new DbFileInfo(rel, bytes, hasWal, Array.Empty<string>(), -1, "too big to copy", header)); continue; }
            // SQLite says "file is not a database" (error 26) for an encrypted file: look at the header first, so an
            // encrypted store is named as such (and isn't copied every 15 s for nothing).
            if (header is { } h && h != DbHeader.Sqlite && !(h == DbHeader.Zeroed && hasWal))
            { infos.Add(new DbFileInfo(rel, bytes, hasWal, Array.Empty<string>(), -1, DbFileCheck.Describe(h), h)); continue; }
            string? copy;
            if (name.Equals("contacts.db", StringComparison.OrdinalIgnoreCase) && contacts is not null) copy = contacts;
            else copy = PhoneLinkReader.CopyDatabase(f, Path.Combine(workFolder, "db" + i), log);
            if (copy is null) { infos.Add(new DbFileInfo(rel, bytes, hasWal, Array.Empty<string>(), -1, "couldn't copy", header)); continue; }
            IReadOnlyList<string> tables;
            try
            {
                using var c = PhoneLinkReader.Open(copy);
                tables = DbSchema.Read(c).Tables.Select(t => t.Name).ToList();
            }
            catch (SqliteException ex)
            {
                // 26 = SQLITE_NOTADB. The source had a SQLite header, so look at the copy: a bad copy (torn or cut short)
                // says so instead of being blamed on the file.
                var notDb = "not readable: SQLite error " + ex.SqliteErrorCode;
                if (ex.SqliteErrorCode == 26 && DbFileCheck.Inspect(copy) is { } ch && ch != DbHeader.Sqlite) notDb += " (the copy has " + DbFileCheck.Describe(ch) + ")";
                infos.Add(new DbFileInfo(rel, bytes, hasWal, Array.Empty<string>(), -1, notDb, header));
                continue;
            }
            tableNames.AddRange(tables);
            int count = -1;
            string? error = null;
            if (messageDb && (best is null || inventory))
            {
                try
                {
                    var data = PhoneLinkReader.ReadFiles(copy, contacts, log);
                    count = data.Messages.Count;
                    if (name.Equals("phone.db", StringComparison.OrdinalIgnoreCase))
                    {
                        phoneDbData = data;
                        androidTexts = count > 0 && data.Schema.Mms is not null;
                    }
                    if (count > 0 && best is null) { best = data; source = rel; }
                }
                catch (Exception ex) when (ex is SqliteException or InvalidOperationException or IOException)
                {
                    error = ex is SqliteException se ? "SQLite error " + se.SqliteErrorCode : ex.GetType().Name;
                    log?.Invoke($"read {rel}: {ex.Message}");
                }
            }
            infos.Add(new DbFileInfo(rel, bytes, hasWal, tables, count, error, header));
        }
        var (kind, why) = PhoneKindDetector.Decide(androidTexts,
            device.KindReason == "Phone Link's device metadata" ? device.Kind : PhoneKind.Unknown,
            PhoneKindDetector.FromName(device.Name), PhoneKindDetector.FromTableNames(tableNames));
        var read = new DeviceRead { Data = best ?? phoneDbData, SourceFile = best is null ? (phoneDbData is null ? null : "phone.db") : source, Kind = kind, KindReason = why };
        read.Files.AddRange(infos);
        return read;
    }

    /// <summary>The phone's databases: phone.db first, then message-like names, then the rest (also a level or two below its folder).</summary>
    public static List<string> Candidates(PhoneDevice device)
    {
        var all = new List<string>();
        void Scan(string dir, int depth)
        {
            if (depth < 0 || !Directory.Exists(dir)) return;
            try
            {
                all.AddRange(Directory.GetFiles(dir, "*.db"));
                foreach (var d in Directory.GetDirectories(dir)) Scan(d, depth - 1);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        Scan(device.DatabaseFolder, 2);
        static int Rank(string f)
        {
            var n = Path.GetFileName(f).ToLowerInvariant();
            if (n == "phone.db") return 0;
            if (n.Contains("message") || n.Contains("sms") || n.Contains("chat") || n.Contains("map") || n.Contains("conversation")) return 1;
            if (PhoneLinkLocator.NotMessageDbs.Contains(n)) return 3;
            return 2;
        }
        return all.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(Rank).ThenBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
    }
}
