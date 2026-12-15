using System.Text;
using Microsoft.Data.Sqlite;

namespace Arctolite.Core.Apps.Messages;

/// <summary>A table and its columns, as SQLite reports them (PRAGMA table_info).</summary>
public sealed class TableInfo
{
    public string Name { get; }
    public IReadOnlyList<string> Columns { get; }

    public TableInfo(string name, IReadOnlyList<string> columns) { Name = name; Columns = columns; }

    /// <summary>The first candidate column the table has (exact name, ignoring case), or null.</summary>
    public string? Find(params string[] candidates)
    {
        foreach (var c in candidates)
            if (Columns.FirstOrDefault(x => string.Equals(x, c, StringComparison.OrdinalIgnoreCase)) is { } hit) return hit;
        return null;
    }

    public bool Has(params string[] candidates) => Find(candidates) is not null;
    public override string ToString() => Name + "(" + string.Join(", ", Columns) + ")";
}

/// <summary>Every table in a database and its columns, read at runtime: nothing about Phone Link's layout is assumed fixed.</summary>
public sealed class DbSchema
{
    public IReadOnlyList<TableInfo> Tables { get; }

    DbSchema(IReadOnlyList<TableInfo> tables) { Tables = tables; }

    public static DbSchema Read(SqliteConnection c)
    {
        var names = new List<string>();
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT name FROM sqlite_master WHERE type IN ('table','view') AND name NOT LIKE 'sqlite_%' ORDER BY name";
            using var r = cmd.ExecuteReader();
            while (r.Read()) names.Add(r.GetString(0));
        }
        var tables = new List<TableInfo>();
        foreach (var n in names)
        {
            var cols = new List<string>();
            try
            {
                using var cmd = c.CreateCommand();
                cmd.CommandText = "PRAGMA table_info(" + Sql.Q(n) + ")";
                using var r = cmd.ExecuteReader();
                while (r.Read()) cols.Add(r.GetString(1));
            }
            catch (SqliteException) { continue; }
            tables.Add(new TableInfo(n, cols));
        }
        return new DbSchema(tables);
    }

    /// <summary>The first candidate table that exists (by name, ignoring case).</summary>
    public TableInfo? Table(params string[] candidates)
    {
        foreach (var c in candidates)
            if (Tables.FirstOrDefault(t => string.Equals(t.Name, c, StringComparison.OrdinalIgnoreCase)) is { } hit) return hit;
        return null;
    }

    /// <summary>A table by name, or else the first one whose columns pass <paramref name="looksRight"/>.</summary>
    public TableInfo? Table(string[] candidates, Func<TableInfo, bool> looksRight, IEnumerable<TableInfo>? exclude = null)
    {
        var skip = exclude?.Where(t => t is not null).Select(t => t.Name).ToHashSet(StringComparer.OrdinalIgnoreCase) ?? new HashSet<string>();
        var named = Table(candidates);
        if (named is not null && !skip.Contains(named.Name) && looksRight(named)) return named;
        return Tables.FirstOrDefault(t => !skip.Contains(t.Name) && looksRight(t));
    }

    public override string ToString() => string.Join("; ", Tables);
}

/// <summary>Quoting for names that come from the database itself.</summary>
public static class Sql
{
    public static string Q(string name) => "\"" + name.Replace("\"", "\"\"") + "\"";
    /// <summary>A column for a SELECT list, or NULL when the table hasn't got it.</summary>
    public static string Col(string? name) => name is null ? "NULL" : Q(name);
}

/// <summary>The SMS table and the columns found for each field (null: not there).</summary>
public sealed record SmsMap(TableInfo Table, string? Id, string? Thread, string? Address, string? Body, string? Type, string? Outgoing, string? Time, string? Read, string? Status);
/// <summary>The MMS table.</summary>
public sealed record MmsMap(TableInfo Table, string? Id, string? Thread, string? Box, string? Outgoing, string? Time, string? Read, string? Subject, string? Address);
/// <summary>MMS parts (pictures, text, SMIL layout).</summary>
public sealed record PartMap(TableInfo Table, string Message, string? Id, string? ContentType, string? Name, string? Text, string? Data);
/// <summary>MMS senders and recipients.</summary>
public sealed record MmsAddressMap(TableInfo Table, string Message, string Address, string? Type);
/// <summary>Threads (conversations) and their recipients.</summary>
public sealed record ThreadMap(TableInfo Table, string Id, string? Recipients);
/// <summary>Contacts, and where their numbers are (a separate table, or a column on the contact).</summary>
public sealed record ContactMap(TableInfo Table, string Id, string? Name, string? AltName, string? Photo, string? InlineNumbers,
    TableInfo? NumberTable, string? NumberContact, string? Number);

/// <summary>
/// Where things are in Phone Link's databases, found at runtime. Phone Link (package Microsoft.YourPhone) keeps,
/// per phone, an SQLite file phone.db with Android-style tables (message, mms, mms_part, mms_address,
/// conversation) and contacts.db (contact, phonenumber). Column names follow Android's Telephony provider. Each
/// field below lists the names seen in Phone Link and Android plus likely renames; anything missing is read as
/// NULL, so an update that renames a column degrades one detail instead of breaking the app.
/// </summary>
public sealed class PhoneLinkSchema
{
    public SmsMap? Sms { get; init; }
    public MmsMap? Mms { get; init; }
    public PartMap? Part { get; init; }
    public MmsAddressMap? MmsAddress { get; init; }
    public ThreadMap? Thread { get; init; }
    public ContactMap? Contacts { get; init; }

    static readonly string[] IdCols = { "message_id", "_id", "id", "msg_id" };
    static readonly string[] ThreadCols = { "thread_id", "conversation_id", "threadid", "conversationid", "chat_id" };
    static readonly string[] AddressCols = { "address", "from_address", "phone_number", "sender", "from", "recipient", "addr", "handle", "sender_address", "sender_number", "originator", "remote_address", "contact_address" };
    static readonly string[] BodyCols = { "body", "text", "content", "message_body", "message", "message_text", "body_text" };
    static readonly string[] TypeCols = { "type", "message_type", "msg_box", "box", "folder", "box_type" };
    static readonly string[] OutgoingCols = { "is_outgoing", "outgoing", "is_from_me", "is_sent", "from_me", "direction", "sent_by_me", "is_sent_by_me", "from_self" };
    static readonly string[] TimeCols = { "timestamp", "date", "time", "date_sent", "received_timestamp", "sent_timestamp", "last_updated_time", "date_received", "received_time", "sent_time", "message_time", "created_time", "creation_time" };
    static readonly string[] ReadCols = { "read", "is_read", "seen", "read_status" };
    static readonly string[] StatusCols = { "status", "delivery_status", "send_status", "pc_status" };

    /// <summary>Finds the tables for messages (phone.db) and, optionally, contacts (contacts.db, or phone.db in older versions).</summary>
    public static PhoneLinkSchema Discover(DbSchema phone, DbSchema? contacts = null)
    {
        var smsT = phone.Table(new[] { "message", "messages", "sms", "sms_message", "text_message" },
            t => t.Has(BodyCols) && (t.Has(AddressCols) || t.Has(ThreadCols)) && t.Has(TimeCols) && !t.Name.Contains("part", StringComparison.OrdinalIgnoreCase));
        SmsMap? sms = smsT is null ? null : new SmsMap(smsT, smsT.Find(IdCols), smsT.Find(ThreadCols), smsT.Find(AddressCols), smsT.Find(BodyCols),
            smsT.Find(TypeCols), smsT.Find(OutgoingCols), smsT.Find(TimeCols), smsT.Find(ReadCols), smsT.Find(StatusCols));

        var mmsT = phone.Table(new[] { "mms", "mms_message", "mms_messages", "multimedia_message", "pdu" },
            t => t.Has(ThreadCols) && t.Has(TimeCols) && t.Has("msg_box", "m_type", "box", "type", "subject", "sub") && t.Name.Contains("mms", StringComparison.OrdinalIgnoreCase)
                 && !t.Name.Contains("part", StringComparison.OrdinalIgnoreCase) && !t.Name.Contains("addr", StringComparison.OrdinalIgnoreCase),
            new[] { smsT! });
        MmsMap? mms = mmsT is null ? null : new MmsMap(mmsT, mmsT.Find(IdCols), mmsT.Find(ThreadCols), mmsT.Find("msg_box", "box", "type", "message_type", "box_type"),
            mmsT.Find(OutgoingCols), mmsT.Find(TimeCols), mmsT.Find(ReadCols), mmsT.Find("subject", "sub"), mmsT.Find("from_address", "address", "sender"));

        var partT = phone.Table(new[] { "mms_part", "part", "mms_parts", "parts", "attachment", "attachments" },
            t => t.Has("message_id", "mms_id", "mid", "msg_id") && t.Has("content_type", "ct", "mime_type", "mimetype"));
        PartMap? part = partT is null || partT.Find("message_id", "mms_id", "mid", "msg_id") is not { } pm ? null
            : new PartMap(partT, pm, partT.Find("part_id", "_id", "id"), partT.Find("content_type", "ct", "mime_type", "mimetype"),
                partT.Find("name", "file_name", "filename", "cl", "fn", "content_location"), partT.Find("text", "body"),
                partT.Find("blob", "data", "content", "file_data", "bytes", "thumbnail"));

        var addrT = phone.Table(new[] { "mms_address", "mms_addr", "addr", "mms_addresses", "address" },
            t => t.Has("message_id", "msg_id", "mms_id") && t.Has("address", "addr", "phone_number"));
        MmsAddressMap? addr = addrT is null ? null
            : new MmsAddressMap(addrT, addrT.Find("message_id", "msg_id", "mms_id")!, addrT.Find("address", "addr", "phone_number")!, addrT.Find("type", "address_type", "kind"));

        var threadT = phone.Table(new[] { "conversation", "conversations", "thread", "threads" },
            t => t.Has(ThreadCols.Concat(new[] { "_id", "id" }).ToArray()) && t.Has("recipient_list", "recipients", "recipient_ids", "addresses", "participants", "address"),
            new[] { smsT!, mmsT!, partT!, addrT! });
        ThreadMap? thread = threadT is null || threadT.Find(ThreadCols.Concat(new[] { "_id", "id" }).ToArray()) is not { } tid ? null
            : new ThreadMap(threadT, tid, threadT.Find("recipient_list", "recipients", "addresses", "participants", "address", "recipient_ids"));

        var contactMap = FindContacts(contacts) ?? FindContacts(phone);
        return new PhoneLinkSchema { Sms = sms, Mms = mms, Part = part, MmsAddress = addr, Thread = thread, Contacts = contactMap };
    }

    static ContactMap? FindContacts(DbSchema? db)
    {
        if (db is null) return null;
        var ct = db.Table(new[] { "contact", "contacts", "people", "person" },
            t => t.Has("contact_id", "_id", "id") && t.Has("display_name", "name", "full_name", "displayname"));
        if (ct is null || ct.Find("contact_id", "_id", "id") is not { } id) return null;
        var nt = db.Table(new[] { "phonenumber", "phone_number", "phonenumbers", "phone_numbers", "contact_phone_number", "number", "numbers" },
            t => t.Has("contact_id", "raw_contact_id", "person_id") && t.Has("phone_number", "number", "display_phone_number", "normalized_number", "value"),
            new[] { ct });
        return new ContactMap(ct, id, ct.Find("display_name", "name", "full_name", "displayname"), ct.Find("nickname", "given_name", "first_name"),
            ct.Find("thumbnail", "photo", "photo_thumbnail", "avatar", "picture", "thumbnail_data"),
            ct.Find("phone_numbers", "numbers", "phone_number", "phones"),
            nt, nt?.Find("contact_id", "raw_contact_id", "person_id"), nt?.Find("phone_number", "number", "display_phone_number", "normalized_number", "value"));
    }

    /// <summary>For the log: what was found ("message(id=message_id, …)" or "missing").</summary>
    public string Describe()
    {
        var sb = new StringBuilder();
        sb.Append("sms=").Append(Sms is null ? "missing" : $"{Sms.Table.Name}(id={Sms.Id},thread={Sms.Thread},addr={Sms.Address},body={Sms.Body},type={Sms.Type},out={Sms.Outgoing},time={Sms.Time},read={Sms.Read},status={Sms.Status})");
        sb.Append("; mms=").Append(Mms is null ? "missing" : $"{Mms.Table.Name}(id={Mms.Id},thread={Mms.Thread},box={Mms.Box},time={Mms.Time},read={Mms.Read})");
        sb.Append("; part=").Append(Part is null ? "missing" : $"{Part.Table.Name}(msg={Part.Message},ct={Part.ContentType},data={Part.Data})");
        sb.Append("; mmsaddr=").Append(MmsAddress is null ? "missing" : MmsAddress.Table.Name);
        sb.Append("; thread=").Append(Thread is null ? "missing" : $"{Thread.Table.Name}(id={Thread.Id},recipients={Thread.Recipients})");
        sb.Append("; contacts=").Append(Contacts is null ? "missing" : $"{Contacts.Table.Name}(name={Contacts.Name},photo={Contacts.Photo},numbers={Contacts.NumberTable?.Name ?? Contacts.InlineNumbers})");
        return sb.ToString();
    }

    // ───────── mapping values ─────────

    /// <summary>
    /// Android's SMS "type" (1 inbox, 2 sent, 3 draft, 4 outbox, 5 failed, 6 queued) and MMS "msg_box" (1 inbox,
    /// 2 sent, 3 drafts, 4 outbox, 5 failed), with SMS "status" 64+ meaning failed and an explicit "is outgoing"
    /// column when there's no type. Text values ("inbox", "sent", "incoming") work too.
    /// </summary>
    public static MessageDirection Direction(object? type, object? outgoing, object? status)
    {
        var dir = type switch
        {
            long l => FromCode(l),
            int i => FromCode(i),
            string s when long.TryParse(s, out var n) => FromCode(n),
            string s => FromWord(s),
            _ => (MessageDirection?)null,
        };
        if (dir is null && outgoing is not null and not DBNull)
            dir = outgoing switch
            {
                long l => l != 0 ? MessageDirection.Sent : MessageDirection.Received,
                string s when s.Equals("out", StringComparison.OrdinalIgnoreCase) || s.Equals("outgoing", StringComparison.OrdinalIgnoreCase) || s == "1" || s.Equals("true", StringComparison.OrdinalIgnoreCase) => MessageDirection.Sent,
                _ => MessageDirection.Received,
            };
        var d = dir ?? MessageDirection.Received;
        // Android SMS status: -1 none, 0 complete, 32 pending, 64 failed.
        if (d == MessageDirection.Sent && status is long st && st >= 64) d = MessageDirection.Failed;
        if (d == MessageDirection.Sent && status is long sp && sp == 32) d = MessageDirection.Sending;
        return d;
    }

    static MessageDirection? FromCode(long code) => code switch
    {
        1 => MessageDirection.Received,
        2 => MessageDirection.Sent,
        3 => MessageDirection.Draft,
        4 or 6 => MessageDirection.Sending,
        5 => MessageDirection.Failed,
        // MMS m_type values that leaked into a type column: 132 retrieve-conf (received), 128 send-req (sent).
        132 or 130 => MessageDirection.Received,
        128 => MessageDirection.Sent,
        _ => null,
    };

    static MessageDirection? FromWord(string s) => s.Trim().ToLowerInvariant() switch
    {
        "inbox" or "received" or "incoming" or "in" => MessageDirection.Received,
        "sent" or "outgoing" or "out" => MessageDirection.Sent,
        "draft" or "drafts" => MessageDirection.Draft,
        "outbox" or "queued" or "pending" or "sending" => MessageDirection.Sending,
        "failed" or "error" => MessageDirection.Failed,
        _ => null,
    };

    public static bool Truthy(object? v) => v switch
    {
        long l => l != 0,
        int i => i != 0,
        double d => d != 0,
        bool b => b,
        string s => s == "1" || s.Equals("true", StringComparison.OrdinalIgnoreCase) || s.Equals("yes", StringComparison.OrdinalIgnoreCase),
        _ => false,
    };

    public static long ToLong(object? v) => v switch
    {
        long l => l,
        int i => i,
        double d => (long)d,
        string s when long.TryParse(s, out var n) => n,
        _ => 0,
    };

    public static string? ToText(object? v) => v switch
    {
        null or DBNull => null,
        string s => s,
        byte[] b => Encoding.UTF8.GetString(b),
        _ => Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture),
    };
}
