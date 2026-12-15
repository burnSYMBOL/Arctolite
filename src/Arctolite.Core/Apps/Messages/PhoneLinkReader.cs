using Microsoft.Data.Sqlite;

namespace Arctolite.Core.Apps.Messages;

/// <summary>The phone's contacts, looked up by number.</summary>
public sealed class ContactBook
{
    readonly Dictionary<string, PhoneContact> _byKey = new();
    public List<PhoneContact> All { get; } = new();

    public void Add(PhoneContact c)
    {
        All.Add(c);
        foreach (var n in c.Numbers)
        {
            var k = PhoneNumbers.Key(n);
            if (k.Length > 0) _byKey.TryAdd(k, c);
        }
    }

    public PhoneContact? Find(string? address) => _byKey.TryGetValue(PhoneNumbers.Key(address), out var c) ? c : null;

    /// <summary>The contact's name, or the number made readable.</summary>
    public string NameFor(string? address) => Find(address) is { Name.Length: > 0 } c ? c.Name : PhoneNumbers.Display(address);
}

/// <summary>Everything read from one phone's databases at one moment.</summary>
public sealed class PhoneLinkData
{
    public required PhoneLinkSchema Schema { get; init; }
    public List<PhoneMessage> Messages { get; init; } = new();
    public Dictionary<long, List<PhoneMessage>> ByThread { get; init; } = new();
    public List<PhoneConversation> Conversations { get; init; } = new();
    public ContactBook Contacts { get; init; } = new();
    /// <summary>The private copy of phone.db that was read (attachments are read from it later). Null when read in place.</summary>
    public string? PhoneDbCopy { get; init; }
    public DateTime ReadAtUtc { get; init; } = DateTime.UtcNow;
    public DateTime? NewestUtc => Messages.Count == 0 ? null : Messages.Max(m => m.Time);

    public IReadOnlyList<PhoneMessage> Thread(long id) => ByThread.TryGetValue(id, out var l) ? l : Array.Empty<PhoneMessage>();

    /// <summary>An attachment's bytes (read on demand from the private copy). Null when it has none or the copy is gone.</summary>
    public byte[]? ReadAttachment(MessageAttachment a)
    {
        var p = Schema.Part;
        if (p?.Data is null || PhoneDbCopy is null || !File.Exists(PhoneDbCopy)) return null;
        try
        {
            using var c = PhoneLinkReader.Open(PhoneDbCopy);
            using var cmd = c.CreateCommand();
            cmd.CommandText = p.Id is null
                ? $"SELECT {Sql.Q(p.Data)} FROM {Sql.Q(p.Table.Name)} WHERE {Sql.Q(p.Message)} = $m AND {Sql.Col(p.ContentType)} = $ct LIMIT 1"
                : $"SELECT {Sql.Q(p.Data)} FROM {Sql.Q(p.Table.Name)} WHERE {Sql.Q(p.Message)} = $m AND {Sql.Q(p.Id)} = $p LIMIT 1";
            cmd.Parameters.AddWithValue("$m", a.MessageId);
            cmd.Parameters.AddWithValue("$p", a.PartId);
            cmd.Parameters.AddWithValue("$ct", a.ContentType);
            return cmd.ExecuteScalar() switch
            {
                byte[] b when b.Length > 0 => b,
                string s when s.Length > 0 && TryBase64(s) is { } b64 => b64,
                _ => null,
            };
        }
        catch (Exception) { return null; }
    }

    static byte[]? TryBase64(string s)
    {
        try { return Convert.FromBase64String(s); } catch (FormatException) { return null; }
    }
}

/// <summary>
/// Reads Phone Link's message store. It never writes to Phone Link's files: <see cref="Read"/> copies phone.db and
/// contacts.db (with their -wal logs, so the newest messages are there) into a private folder and reads the copies,
/// so Phone Link's locks don't matter and nothing can be damaged.
/// </summary>
public static class PhoneLinkReader
{
    /// <summary>Opens a database file this app owns (a copy). Read-write so SQLite can replay a copied -wal into it.</summary>
    public static SqliteConnection Open(string path, bool readOnly = false)
    {
        var cs = new SqliteConnectionStringBuilder { DataSource = path, Mode = readOnly ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWrite, Pooling = false }.ToString();
        var c = new SqliteConnection(cs);
        c.Open();
        return c;
    }

    /// <summary>
    /// Copies a database and its -wal into <paramref name="folder"/> (opening Phone Link's files with full sharing),
    /// trying again when Phone Link wrote while it was copying. The -shm index isn't copied: SQLite rebuilds it.
    /// Returns the copy's path, or null when the source isn't there.
    /// </summary>
    public static string? CopyDatabase(string source, string folder, Action<string>? log = null)
    {
        if (!File.Exists(source)) return null;
        Directory.CreateDirectory(folder);
        var dest = Path.Combine(folder, Path.GetFileName(source));
        for (int attempt = 1; attempt <= 4; attempt++)
        {
            var before = Stamp(source);
            try
            {
                foreach (var suffix in new[] { "-wal", "-shm", "-journal" }) TryDelete(dest + suffix);
                CopyShared(source, dest);
                if (File.Exists(source + "-wal")) CopyShared(source + "-wal", dest + "-wal");
                if (Stamp(source) == before) return dest;
                log?.Invoke($"{Path.GetFileName(source)} changed while copying (attempt {attempt})");
            }
            catch (IOException ex) { log?.Invoke($"copy {Path.GetFileName(source)} attempt {attempt}: {ex.Message}"); }
            Thread.Sleep(150 * attempt);
        }
        return File.Exists(dest) ? dest : null;
    }

    static string Stamp(string db)
    {
        static string One(string p) { var f = new FileInfo(p); return f.Exists ? f.Length + ":" + f.LastWriteTimeUtc.Ticks : "-"; }
        return One(db) + "|" + One(db + "-wal");
    }

    static void CopyShared(string from, string to)
    {
        using var src = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var dst = new FileStream(to, FileMode.Create, FileAccess.Write, FileShare.None);
        src.CopyTo(dst);
    }

    static void TryDelete(string p) { try { if (File.Exists(p)) File.Delete(p); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

    /// <summary>Copies one phone's databases into <paramref name="workFolder"/> and reads them.</summary>
    public static PhoneLinkData Read(PhoneDevice device, string workFolder, Action<string>? log = null)
    {
        var phone = CopyDatabase(device.PhoneDb, workFolder, log) ?? throw new FileNotFoundException("phone.db isn't there", device.PhoneDb);
        var contacts = CopyDatabase(device.ContactsDb, workFolder, log);
        return ReadFiles(phone, contacts, log);
    }

    /// <summary>Reads databases this app owns (copies, or test fixtures).</summary>
    public static PhoneLinkData ReadFiles(string phoneDb, string? contactsDb, Action<string>? log = null)
    {
        using var pc = Open(phoneDb);
        SqliteConnection? cc = null;
        try
        {
            if (contactsDb is not null && File.Exists(contactsDb)) cc = Open(contactsDb);
            var phoneSchema = DbSchema.Read(pc);
            var contactSchema = cc is null ? null : DbSchema.Read(cc);
            var schema = PhoneLinkSchema.Discover(phoneSchema, contactSchema);
            log?.Invoke("schema: " + schema.Describe());
            var contactConn = schema.Contacts is not null && contactSchema?.Tables.Contains(schema.Contacts.Table) == true ? cc! : pc;
            var book = schema.Contacts is null ? new ContactBook() : ReadContacts(contactConn, schema.Contacts, log);
            var messages = new List<PhoneMessage>();
            if (schema.Sms is not null) messages.AddRange(ReadSms(pc, schema.Sms, log));
            if (schema.Mms is not null) messages.AddRange(ReadMms(pc, schema, log));
            var recipients = schema.Thread is null ? new Dictionary<long, List<string>>() : ReadThreads(pc, schema.Thread, log);
            var (byThread, conversations) = Assemble(messages, recipients, book);
            return new PhoneLinkData { Schema = schema, Messages = messages, ByThread = byThread, Conversations = conversations, Contacts = book, PhoneDbCopy = phoneDb };
        }
        finally { cc?.Dispose(); }
    }

    // ───────── tables ─────────

    static IEnumerable<PhoneMessage> ReadSms(SqliteConnection c, SmsMap m, Action<string>? log)
    {
        var list = new List<PhoneMessage>();
        using var cmd = c.CreateCommand();
        cmd.CommandText = $"SELECT {Sql.Col(m.Id)}, {Sql.Col(m.Thread)}, {Sql.Col(m.Address)}, {Sql.Col(m.Body)}, {Sql.Col(m.Type)}, {Sql.Col(m.Outgoing)}, {Sql.Col(m.Time)}, {Sql.Col(m.Read)}, {Sql.Col(m.Status)}, rowid FROM {Sql.Q(m.Table.Name)}";
        try
        {
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var v = new object?[10];
                for (int i = 0; i < 10; i++) v[i] = r.IsDBNull(i) ? null : r.GetValue(i);
                list.Add(new PhoneMessage
                {
                    Id = v[0] is null ? PhoneLinkSchema.ToLong(v[9]) : PhoneLinkSchema.ToLong(v[0]),
                    ThreadId = PhoneLinkSchema.ToLong(v[1]),
                    Address = PhoneLinkSchema.ToText(v[2]) ?? "",
                    Body = PhoneLinkSchema.ToText(v[3]) ?? "",
                    Direction = PhoneLinkSchema.Direction(v[4], v[5], v[8]),
                    Time = MessageTimes.FromValue(v[6]),
                    Read = m.Read is null || PhoneLinkSchema.Truthy(v[7]),
                });
            }
        }
        catch (SqliteException ex) { log?.Invoke("sms read failed: " + ex.Message); }
        return list;
    }

    static IEnumerable<PhoneMessage> ReadMms(SqliteConnection c, PhoneLinkSchema s, Action<string>? log)
    {
        var m = s.Mms!;
        var list = new Dictionary<long, PhoneMessage>();
        try
        {
            using var cmd = c.CreateCommand();
            cmd.CommandText = $"SELECT {Sql.Col(m.Id)}, {Sql.Col(m.Thread)}, {Sql.Col(m.Box)}, {Sql.Col(m.Outgoing)}, {Sql.Col(m.Time)}, {Sql.Col(m.Read)}, {Sql.Col(m.Subject)}, {Sql.Col(m.Address)}, rowid FROM {Sql.Q(m.Table.Name)}";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var v = new object?[9];
                for (int i = 0; i < 9; i++) v[i] = r.IsDBNull(i) ? null : r.GetValue(i);
                long id = v[0] is null ? PhoneLinkSchema.ToLong(v[8]) : PhoneLinkSchema.ToLong(v[0]);
                var subject = PhoneLinkSchema.ToText(v[6]);
                list[id] = new PhoneMessage
                {
                    Id = id, IsMms = true,
                    ThreadId = PhoneLinkSchema.ToLong(v[1]),
                    Direction = PhoneLinkSchema.Direction(v[2], v[3], null),
                    Time = MessageTimes.FromValue(v[4]),
                    Read = m.Read is null || PhoneLinkSchema.Truthy(v[5]),
                    // Android stores empty subjects as NULL; some phones put "NoSubject".
                    Subject = string.IsNullOrWhiteSpace(subject) || subject.Equals("NoSubject", StringComparison.OrdinalIgnoreCase) ? null : subject,
                    Address = PhoneLinkSchema.ToText(v[7]) ?? "",
                };
            }
        }
        catch (SqliteException ex) { log?.Invoke("mms read failed: " + ex.Message); return list.Values; }

        if (s.Part is { } p)
        {
            try
            {
                using var cmd = c.CreateCommand();
                // The bytes aren't read here (only whether there are any): pictures are read when they're shown.
                var hasData = p.Data is null ? "0" : $"(CASE WHEN {Sql.Q(p.Data)} IS NULL OR length({Sql.Q(p.Data)}) = 0 THEN 0 ELSE 1 END)";
                cmd.CommandText = $"SELECT {Sql.Q(p.Message)}, {Sql.Col(p.Id)}, {Sql.Col(p.ContentType)}, {Sql.Col(p.Name)}, {Sql.Col(p.Text)}, {hasData} FROM {Sql.Q(p.Table.Name)} ORDER BY {Sql.Q(p.Message)}, {(p.Id is null ? "rowid" : Sql.Q(p.Id))}";
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    long mid = PhoneLinkSchema.ToLong(r.GetValue(0));
                    if (!list.TryGetValue(mid, out var msg)) continue;
                    var ct = (PhoneLinkSchema.ToText(r.IsDBNull(2) ? null : r.GetValue(2)) ?? "application/octet-stream").Trim();
                    var text = PhoneLinkSchema.ToText(r.IsDBNull(4) ? null : r.GetValue(4));
                    if (ct.Contains("smil", StringComparison.OrdinalIgnoreCase)) continue; // the slide layout
                    if (ct.StartsWith("text/plain", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!string.IsNullOrEmpty(text)) msg.Body = msg.Body.Length == 0 ? text : msg.Body + "\n" + text;
                        continue;
                    }
                    msg.Attachments.Add(new MessageAttachment(mid, PhoneLinkSchema.ToLong(r.IsDBNull(1) ? null : r.GetValue(1)), ct,
                        PhoneLinkSchema.ToText(r.IsDBNull(3) ? null : r.GetValue(3)), PhoneLinkSchema.Truthy(r.GetValue(5))));
                }
            }
            catch (SqliteException ex) { log?.Invoke("mms parts read failed: " + ex.Message); }
        }

        if (s.MmsAddress is { } a)
        {
            try
            {
                var addrs = new Dictionary<long, List<(string Address, long Type)>>();
                using var cmd = c.CreateCommand();
                cmd.CommandText = $"SELECT {Sql.Q(a.Message)}, {Sql.Q(a.Address)}, {Sql.Col(a.Type)} FROM {Sql.Q(a.Table.Name)}";
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    long mid = PhoneLinkSchema.ToLong(r.GetValue(0));
                    var addr = PhoneLinkSchema.ToText(r.IsDBNull(1) ? null : r.GetValue(1));
                    if (PhoneNumbers.IsSelfToken(addr)) continue;
                    if (!addrs.TryGetValue(mid, out var l)) addrs[mid] = l = new();
                    l.Add((addr!, PhoneLinkSchema.ToLong(r.IsDBNull(2) ? null : r.GetValue(2))));
                }
                foreach (var (mid, l) in addrs)
                {
                    if (!list.TryGetValue(mid, out var msg) || msg.Address.Length > 0) continue;
                    // PDU address types: 137 from, 151 to, 130 cc, 129 bcc.
                    var pick = msg.FromMe ? l.FirstOrDefault(x => x.Type == 151) : l.FirstOrDefault(x => x.Type == 137);
                    msg.Address = pick.Address ?? l[0].Address;
                }
            }
            catch (SqliteException ex) { log?.Invoke("mms addresses read failed: " + ex.Message); }
        }
        return list.Values;
    }

    static Dictionary<long, List<string>> ReadThreads(SqliteConnection c, ThreadMap t, Action<string>? log)
    {
        var result = new Dictionary<long, List<string>>();
        if (t.Recipients is null) return result;
        try
        {
            using var cmd = c.CreateCommand();
            cmd.CommandText = $"SELECT {Sql.Q(t.Id)}, {Sql.Q(t.Recipients)} FROM {Sql.Q(t.Table.Name)}";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var list = PhoneNumbers.SplitList(PhoneLinkSchema.ToText(r.IsDBNull(1) ? null : r.GetValue(1)))
                    .Where(x => !PhoneNumbers.IsSelfToken(x))
                    // A list of Android "canonical address" ids (plain small numbers) isn't usable: skip it.
                    .Where(x => !(x.All(char.IsDigit) && x.Length < 5)).ToList();
                if (list.Count > 0) result[PhoneLinkSchema.ToLong(r.GetValue(0))] = list;
            }
        }
        catch (SqliteException ex) { log?.Invoke("threads read failed: " + ex.Message); }
        return result;
    }

    static ContactBook ReadContacts(SqliteConnection c, ContactMap m, Action<string>? log)
    {
        var book = new ContactBook();
        var byId = new Dictionary<long, PhoneContact>();
        try
        {
            using var cmd = c.CreateCommand();
            cmd.CommandText = $"SELECT {Sql.Q(m.Id)}, {Sql.Col(m.Name)}, {Sql.Col(m.AltName)}, {Sql.Col(m.Photo)}, {Sql.Col(m.InlineNumbers)} FROM {Sql.Q(m.Table.Name)}";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var name = PhoneLinkSchema.ToText(r.IsDBNull(1) ? null : r.GetValue(1));
                if (string.IsNullOrWhiteSpace(name)) name = PhoneLinkSchema.ToText(r.IsDBNull(2) ? null : r.GetValue(2));
                var pc = new PhoneContact { Id = PhoneLinkSchema.ToLong(r.GetValue(0)), Name = (name ?? "").Trim() };
                if (!r.IsDBNull(3) && r.GetValue(3) is byte[] photo && photo.Length > 16) pc.Photo = photo;
                if (!r.IsDBNull(4)) pc.Numbers.AddRange(PhoneNumbers.SplitList(PhoneLinkSchema.ToText(r.GetValue(4))));
                byId[pc.Id] = pc;
            }
        }
        catch (SqliteException ex) { log?.Invoke("contacts read failed: " + ex.Message); return book; }
        if (m.NumberTable is { } nt && m.NumberContact is not null && m.Number is not null)
        {
            try
            {
                using var cmd = c.CreateCommand();
                cmd.CommandText = $"SELECT {Sql.Q(m.NumberContact)}, {Sql.Q(m.Number)} FROM {Sql.Q(nt.Name)}";
                using var r = cmd.ExecuteReader();
                while (r.Read())
                    if (byId.TryGetValue(PhoneLinkSchema.ToLong(r.GetValue(0)), out var pc) && PhoneLinkSchema.ToText(r.IsDBNull(1) ? null : r.GetValue(1)) is { Length: > 0 } n)
                        pc.Numbers.Add(n);
            }
            catch (SqliteException ex) { log?.Invoke("contact numbers read failed: " + ex.Message); }
        }
        foreach (var pc in byId.Values) book.Add(pc);
        return book;
    }

    // ───────── conversations ─────────

    /// <summary>Groups messages into conversations (by thread id; by number when there are no thread ids) and names them.</summary>
    public static (Dictionary<long, List<PhoneMessage>> ByThread, List<PhoneConversation> Conversations) Assemble(
        List<PhoneMessage> messages, Dictionary<long, List<string>> recipients, ContactBook book)
    {
        // No thread ids at all (or a message without one): one conversation per number, with made-up negative ids.
        var synthetic = new Dictionary<string, long>();
        foreach (var m in messages.Where(m => m.ThreadId == 0))
        {
            var k = PhoneNumbers.Key(m.Address);
            if (!synthetic.TryGetValue(k, out var id)) synthetic[k] = id = -(synthetic.Count + 1);
            m.ThreadId = id;
        }
        var byThread = messages.GroupBy(m => m.ThreadId)
            .ToDictionary(g => g.Key, g => g.OrderBy(m => m.Time).ThenBy(m => m.IsMms).ThenBy(m => m.Id).ToList());
        var conversations = new List<PhoneConversation>();
        foreach (var (id, list) in byThread)
        {
            var visible = list.Where(m => m.Direction != MessageDirection.Draft).ToList();
            if (visible.Count == 0) continue;
            var last = visible[^1];
            var c = new PhoneConversation
            {
                ThreadId = id,
                LastTime = last.Time,
                LastFromMe = last.FromMe,
                Preview = ChatLayout.PreviewText(last),
                UnreadOnPhone = visible.Count(m => m.Direction == MessageDirection.Received && !m.Read),
                MessageCount = visible.Count,
            };
            var addrs = recipients.TryGetValue(id, out var r) && r.Count > 0 ? r
                : visible.Select(m => m.Address).Where(a => !string.IsNullOrWhiteSpace(a) && !PhoneNumbers.IsSelfToken(a)).ToList();
            foreach (var a in addrs)
                if (!c.Addresses.Any(x => PhoneNumbers.Same(x, a) || x == a)) c.Addresses.Add(a);
            // Messages without their own number take the conversation's (a sent SMS in a 1:1 thread).
            if (c.Addresses.Count == 1) foreach (var m in list.Where(m => m.Address.Length == 0)) m.Address = c.Addresses[0];
            var names = c.Addresses.Select(book.NameFor).ToList();
            c.Title = names.Count == 0 ? "Unknown" : ChatLayout.JoinNames(names);
            c.AvatarName = names.FirstOrDefault() ?? "";
            if (c.Addresses.Count == 1) c.AvatarPhoto = book.Find(c.Addresses[0])?.Photo;
            conversations.Add(c);
        }
        conversations.Sort((a, b) => b.LastTime.CompareTo(a.LastTime));
        return (byThread, conversations);
    }
}
