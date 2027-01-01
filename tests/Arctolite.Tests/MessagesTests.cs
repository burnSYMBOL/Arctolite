using System.Globalization;
using Arctolite.Core.Apps.Messages;
using Microsoft.Data.Sqlite;

namespace Arctolite.Tests;

/// <summary>A fake Phone Link store in a temp folder: phone.db and contacts.db laid out the way Phone Link does.</summary>
sealed class PhoneLinkFixture : IDisposable
{
    public string Root { get; } = Path.Combine(Path.GetTempPath(), "arctolite-msg-" + Guid.NewGuid().ToString("N")[..10]);
    public string DbFolder { get; }
    public string PhoneDb => Path.Combine(DbFolder, "phone.db");
    public string ContactsDb => Path.Combine(DbFolder, "contacts.db");
    public const string DeviceId = "2f1c9a0e-77aa-4b8e-9d0c-0123456789ab";
    /// <summary>A fixed "now" for the fixture: 5 Dec 2026, 12:00 UTC.</summary>
    public static readonly DateTime Now = new(2026, 12, 5, 12, 0, 0, DateTimeKind.Utc);
    public static long Ft(DateTime utc) => utc.ToFileTimeUtc();

    public PhoneLinkFixture(bool create = true)
    {
        DbFolder = Path.Combine(Root, "Packages", PhoneLinkLocator.PackageFamily, "LocalCache", "Indexed", DeviceId, "System", "Database");
        Directory.CreateDirectory(DbFolder);
        if (create) { CreatePhone(); CreateContacts(); }
    }

    public string PackageFolder => Path.Combine(Root, "Packages", PhoneLinkLocator.PackageFamily);

    public static SqliteConnection Open(string path)
    {
        var c = new SqliteConnection($"Data Source={path};Pooling=False");
        c.Open();
        return c;
    }

    public static void Exec(SqliteConnection c, string sql, params (string, object?)[] args)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (k, v) in args) cmd.Parameters.AddWithValue(k, v ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    void CreatePhone()
    {
        using var c = Open(PhoneDb);
        Exec(c, """
            CREATE TABLE message (message_id INTEGER PRIMARY KEY, thread_id INTEGER, address TEXT, type INTEGER, timestamp INTEGER,
                status INTEGER, body TEXT, read INTEGER, seen INTEGER, pc_status INTEGER, sim_id INTEGER);
            CREATE TABLE mms (message_id INTEGER PRIMARY KEY, thread_id INTEGER, msg_box INTEGER, timestamp INTEGER, read INTEGER,
                subject TEXT, m_type INTEGER, content_location TEXT);
            CREATE TABLE mms_part (message_id INTEGER, part_id INTEGER, content_type TEXT, name TEXT, text TEXT, blob BLOB,
                PRIMARY KEY (message_id, part_id));
            CREATE TABLE mms_address (message_id INTEGER, address TEXT, type INTEGER, charset INTEGER);
            CREATE TABLE conversation (thread_id INTEGER PRIMARY KEY, recipient_list TEXT, summary TEXT, msg_count INTEGER,
                unread_count INTEGER, timestamp INTEGER);
            CREATE TABLE privacy_stream (id INTEGER PRIMARY KEY, value TEXT);
            """);
        var t0 = Now.AddDays(-1).AddHours(-3); // yesterday, 09:00
        // Thread 1: Anna (1:1), a run, then a reply an hour+ later.
        Sms(c, 1, 1, "+15551234567", 1, t0, "Are we still on for lunch?", read: 1);
        Sms(c, 2, 1, "+15551234567", 1, t0.AddMinutes(1), "Usual place?", read: 1);
        Sms(c, 3, 1, "+15551234567", 2, t0.AddMinutes(2), "Yes! 12:30", read: 1, status: 0);
        Sms(c, 4, 1, "+15551234567", 1, t0.AddHours(3), "Running 5 min late", read: 0);
        // Thread 2: Ben (number stored differently from the contact), one failed message.
        Sms(c, 5, 2, "555-987-6543", 2, t0.AddHours(1), "Did you get the tickets?", read: 1, status: 64);
        // Thread 3: a short code with no contact.
        Sms(c, 6, 3, "72975", 1, t0.AddHours(2), "Your code is 123456", read: 1);
        // A draft in thread 1 is never shown.
        Sms(c, 7, 1, "+15551234567", 3, t0.AddHours(5), "half-written", read: 1);
        Exec(c, "INSERT INTO conversation VALUES (1, '+15551234567', 'Running 5 min late', 5, 1, $t)", ("$t", Ft(t0.AddHours(3))));
        Exec(c, "INSERT INTO conversation VALUES (2, '5559876543', '', 1, 0, $t)", ("$t", Ft(t0.AddHours(1))));
        // Thread 4: a group MMS from Anna with a photo and text; my reply in the group.
        Exec(c, "INSERT INTO conversation VALUES (4, '+15551234567 +15559876543', '', 2, 1, $t)", ("$t", Ft(t0.AddHours(4))));
        Exec(c, "INSERT INTO mms VALUES (100, 4, 1, $t, 0, NULL, 132, NULL)", ("$t", Ft(t0.AddHours(4))));
        Exec(c, "INSERT INTO mms_part VALUES (100, 1, 'application/smil', 'smil.xml', '<smil/>', NULL)");
        Exec(c, "INSERT INTO mms_part VALUES (100, 2, 'image/jpeg', 'IMG_0001.jpg', NULL, $b)", ("$b", new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3 }));
        Exec(c, "INSERT INTO mms_part VALUES (100, 3, 'text/plain', 'text_0.txt', 'Look at this view', NULL)");
        Exec(c, "INSERT INTO mms_address VALUES (100, '+15551234567', 137, 106)");
        Exec(c, "INSERT INTO mms_address VALUES (100, 'insert-address-token', 151, 106)");
        Exec(c, "INSERT INTO mms_address VALUES (100, '+15559876543', 151, 106)");
        Exec(c, "INSERT INTO mms VALUES (101, 4, 2, $t, 1, 'NoSubject', 128, NULL)", ("$t", Ft(t0.AddHours(4).AddMinutes(1))));
        Exec(c, "INSERT INTO mms_part VALUES (101, 1, 'text/plain', NULL, 'Gorgeous!', NULL)");
        Exec(c, "INSERT INTO mms_address VALUES (101, 'insert-address-token', 137, 106)");
        Exec(c, "INSERT INTO mms_address VALUES (101, '+15551234567', 151, 106)");
    }

    static void Sms(SqliteConnection c, long id, long thread, string addr, int type, DateTime t, string body, int read, int status = -1) =>
        Exec(c, "INSERT INTO message (message_id, thread_id, address, type, timestamp, status, body, read, seen, pc_status) VALUES ($i,$th,$a,$ty,$t,$s,$b,$r,1,0)",
            ("$i", id), ("$th", thread), ("$a", addr), ("$ty", type), ("$t", Ft(t)), ("$s", status), ("$b", body), ("$r", read));

    void CreateContacts()
    {
        using var c = Open(ContactsDb);
        Exec(c, """
            CREATE TABLE contact (contact_id INTEGER PRIMARY KEY, display_name TEXT, nickname TEXT, thumbnail BLOB, last_updated_time INTEGER);
            CREATE TABLE phonenumber (phone_number_id INTEGER PRIMARY KEY, contact_id INTEGER, phone_number TEXT, display_phone_number TEXT, phone_number_type INTEGER);
            """);
        Exec(c, "INSERT INTO contact VALUES (1, 'Anna Smith', NULL, $p, 0)", ("$p", Enumerable.Range(0, 40).Select(i => (byte)i).ToArray()));
        Exec(c, "INSERT INTO contact VALUES (2, 'Ben Okafor', NULL, NULL, 0)");
        Exec(c, "INSERT INTO phonenumber VALUES (1, 1, '(555) 123-4567', '(555) 123-4567', 2)");
        Exec(c, "INSERT INTO phonenumber VALUES (2, 2, '+1 555 987 6543', '+1 555-987-6543', 2)");
    }

    public void Dispose()
    {
        try { Directory.Delete(Root, true); } catch { }
    }
}

public class PhoneLinkReaderTests
{
    [Fact]
    public void Discovers_phone_link_schema()
    {
        using var f = new PhoneLinkFixture();
        using var pc = PhoneLinkFixture.Open(f.PhoneDb);
        using var cc = PhoneLinkFixture.Open(f.ContactsDb);
        var s = PhoneLinkSchema.Discover(DbSchema.Read(pc), DbSchema.Read(cc));
        Assert.Equal("message", s.Sms!.Table.Name);
        Assert.Equal(("message_id", "thread_id", "address", "body", "type", "timestamp", "read", "status"), (s.Sms.Id, s.Sms.Thread, s.Sms.Address, s.Sms.Body, s.Sms.Type, s.Sms.Time, s.Sms.Read, s.Sms.Status));
        Assert.Equal("mms", s.Mms!.Table.Name);
        Assert.Equal("msg_box", s.Mms.Box);
        Assert.Equal(("mms_part", "blob", "content_type"), (s.Part!.Table.Name, s.Part.Data, s.Part.ContentType));
        Assert.Equal("mms_address", s.MmsAddress!.Table.Name);
        Assert.Equal(("conversation", "recipient_list"), (s.Thread!.Table.Name, s.Thread.Recipients));
        Assert.Equal(("contact", "display_name", "thumbnail", "phonenumber"), (s.Contacts!.Table.Name, s.Contacts.Name, s.Contacts.Photo, s.Contacts.NumberTable!.Name));
        Assert.Contains("sms=message(", s.Describe());
    }

    [Fact]
    public void Reads_conversations_contacts_and_mms()
    {
        using var f = new PhoneLinkFixture();
        var work = Path.Combine(f.Root, "work");
        var device = PhoneLinkLocator.FindDevices(f.PackageFolder).Single();
        var data = PhoneLinkReader.Read(device, work);
        Assert.StartsWith(work, data.PhoneDbCopy);

        Assert.Equal(new long[] { 4, 1, 3, 2 }, data.Conversations.Select(c => c.ThreadId)); // newest first
        var anna = data.Conversations.Single(c => c.ThreadId == 1);
        Assert.Equal("Anna Smith", anna.Title);
        Assert.Equal("Running 5 min late", anna.Preview);
        Assert.Equal(1, anna.UnreadOnPhone);
        Assert.Equal(4, anna.MessageCount); // the draft isn't counted
        Assert.NotNull(anna.AvatarPhoto);
        Assert.Equal(PhoneLinkFixture.Now.AddDays(-1), anna.LastTime); // 09:00 + 3 h, from FILETIME

        var ben = data.Conversations.Single(c => c.ThreadId == 2);
        Assert.Equal("Ben Okafor", ben.Title); // "555-987-6543" matched "+1 555 987 6543"
        Assert.Equal(MessageDirection.Failed, data.Thread(2).Single().Direction);

        var code = data.Conversations.Single(c => c.ThreadId == 3);
        Assert.Equal("72975", code.Title);

        var group = data.Conversations.Single(c => c.ThreadId == 4);
        Assert.True(group.IsGroup);
        Assert.Equal("Anna Smith & Ben Okafor", group.Title);
        Assert.Equal("Gorgeous!", group.Preview);
        Assert.True(group.LastFromMe);
        var photo = data.Thread(4)[0];
        Assert.True(photo.IsMms);
        Assert.Equal("+15551234567", photo.Address); // the "from" address, not the self token
        Assert.Equal("Look at this view", photo.Body);
        var img = Assert.Single(photo.Attachments); // the SMIL and text parts aren't attachments
        Assert.True(img.IsImage);
        Assert.True(img.HasData);
        Assert.Equal(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3 }, data.ReadAttachment(img));
        Assert.Null(data.Thread(4)[1].Subject); // "NoSubject" is no subject
        Assert.Equal(MessageDirection.Sent, data.Thread(4)[1].Direction);
    }

    [Fact]
    public void Copy_includes_uncheckpointed_wal_and_never_touches_the_original()
    {
        using var f = new PhoneLinkFixture();
        using var live = PhoneLinkFixture.Open(f.PhoneDb);
        PhoneLinkFixture.Exec(live, "PRAGMA journal_mode=WAL; PRAGMA wal_autocheckpoint=0;");
        PhoneLinkFixture.Exec(live, "INSERT INTO message (message_id, thread_id, address, type, timestamp, status, body, read) VALUES (50, 1, '+15551234567', 1, $t, -1, 'only in the wal', 0)",
            ("$t", PhoneLinkFixture.Ft(PhoneLinkFixture.Now)));
        Assert.True(File.Exists(f.PhoneDb + "-wal"));
        var before = File.ReadAllBytes(f.PhoneDb);
        var data = PhoneLinkReader.Read(PhoneLinkLocator.FindDevices(f.PackageFolder)[0], Path.Combine(f.Root, "work"));
        Assert.Contains(data.Messages, m => m.Body == "only in the wal");
        Assert.Equal(before, File.ReadAllBytes(f.PhoneDb));
    }

    [Fact]
    public void Falls_back_for_renamed_tables_and_columns()
    {
        using var f = new PhoneLinkFixture(create: false);
        using (var c = PhoneLinkFixture.Open(f.PhoneDb))
        {
            // A made-up future layout: other names, Unix milliseconds, an "is_outgoing" flag, no thread table, no contacts db.
            PhoneLinkFixture.Exec(c, """
                CREATE TABLE sms_items (_id INTEGER PRIMARY KEY, conversation_id INTEGER, phone_number TEXT, text TEXT, is_outgoing INTEGER, date INTEGER);
                CREATE TABLE contacts (id INTEGER PRIMARY KEY, name TEXT, phone_numbers TEXT);
                """);
            long ms = new DateTimeOffset(PhoneLinkFixture.Now).ToUnixTimeMilliseconds();
            PhoneLinkFixture.Exec(c, "INSERT INTO sms_items VALUES (1, 9, '+447700900123', 'Hello from the UK', 0, $t)", ("$t", ms - 60_000));
            PhoneLinkFixture.Exec(c, "INSERT INTO sms_items VALUES (2, 9, '+447700900123', 'Hi!', 1, $t)", ("$t", ms));
            PhoneLinkFixture.Exec(c, "INSERT INTO contacts VALUES (1, 'Chloe', '07700 900123; +44 20 7946 0958')");
        }
        var data = PhoneLinkReader.ReadFiles(f.PhoneDb, null);
        Assert.Equal("sms_items", data.Schema.Sms!.Table.Name);
        Assert.Null(data.Schema.Mms);
        Assert.Null(data.Schema.Thread);
        var conv = Assert.Single(data.Conversations);
        Assert.Equal("Chloe", conv.Title);
        Assert.Equal(PhoneLinkFixture.Now, conv.LastTime);
        Assert.Equal(new[] { MessageDirection.Received, MessageDirection.Sent }, data.Thread(9).Select(m => m.Direction));
        Assert.True(data.Thread(9).All(m => m.Read)); // no read column: nothing is unread
    }

    [Fact]
    public void Finds_devices_and_names_and_state()
    {
        using var f = new PhoneLinkFixture();
        using (var c = PhoneLinkFixture.Open(Path.Combine(f.DbFolder, "deviceData.db")))
        {
            PhoneLinkFixture.Exec(c, "CREATE TABLE device_info (id INTEGER, device_name TEXT, model TEXT)");
            PhoneLinkFixture.Exec(c, "INSERT INTO device_info VALUES (1, 'Pixel 9', 'GK2MP')");
        }
        // A second phone, older, without a name.
        var other = Path.Combine(f.PackageFolder, "LocalCache", "Indexed", "0000aaaa-bbbb", "System", "Database");
        Directory.CreateDirectory(other);
        File.Copy(f.PhoneDb, Path.Combine(other, "phone.db"));
        File.SetLastWriteTimeUtc(Path.Combine(other, "phone.db"), DateTime.UtcNow.AddDays(-30));
        var devices = PhoneLinkLocator.FindDevices(f.PackageFolder);
        Assert.Equal(2, devices.Count);
        Assert.Equal("Pixel 9", devices[0].Name);
        Assert.Equal(PhoneLinkFixture.DeviceId, devices[0].Id);
        Assert.Equal("Phone BBBB", devices[1].Name);

        Assert.Equal(PhoneLinkState.NotInstalled, PhoneLinkLocator.State(false, 0, 0));
        Assert.Equal(PhoneLinkState.NotPaired, PhoneLinkLocator.State(true, 0, 0));
        Assert.Equal(PhoneLinkState.NoMessages, PhoneLinkLocator.State(true, 1, 0));
        Assert.Equal(PhoneLinkState.Ready, PhoneLinkLocator.State(true, 1, 3));
        Assert.Empty(PhoneLinkLocator.FindDevices(Path.Combine(f.Root, "nothing-here")));
    }

    [Fact]
    public void Directions_and_timestamps()
    {
        Assert.Equal(MessageDirection.Received, PhoneLinkSchema.Direction(1L, null, -1L));
        Assert.Equal(MessageDirection.Sent, PhoneLinkSchema.Direction(2L, null, 0L));
        Assert.Equal(MessageDirection.Failed, PhoneLinkSchema.Direction(2L, null, 64L));
        Assert.Equal(MessageDirection.Sending, PhoneLinkSchema.Direction(2L, null, 32L));
        Assert.Equal(MessageDirection.Sending, PhoneLinkSchema.Direction(4L, null, null));
        Assert.Equal(MessageDirection.Failed, PhoneLinkSchema.Direction(5L, null, null));
        Assert.Equal(MessageDirection.Draft, PhoneLinkSchema.Direction(3L, null, null));
        Assert.Equal(MessageDirection.Sent, PhoneLinkSchema.Direction("sent", null, null));
        Assert.Equal(MessageDirection.Sent, PhoneLinkSchema.Direction(null, 1L, null));

        var t = new DateTime(2026, 12, 5, 12, 0, 0, DateTimeKind.Utc);
        Assert.Equal(t, MessageTimes.FromRaw(t.ToFileTimeUtc()));
        Assert.Equal(t, MessageTimes.FromRaw(new DateTimeOffset(t).ToUnixTimeMilliseconds()));
        Assert.Equal(t, MessageTimes.FromRaw(new DateTimeOffset(t).ToUnixTimeSeconds()));
        Assert.Equal(t, MessageTimes.FromRaw(new DateTimeOffset(t).ToUnixTimeMilliseconds() * 1000));
        Assert.Equal(t, MessageTimes.FromRaw(t.Ticks));
        Assert.Equal(t, MessageTimes.FromValue("2026-12-05T12:00:00Z"));
        Assert.Equal(DateTime.MinValue, MessageTimes.FromValue(null));
    }
}

public class MessagesLogicTests
{
    static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US");
    static int _id;

    static PhoneMessage M(MessageDirection d, DateTime t, string body = "hi", string addr = "+15551234567") =>
        new() { Id = ++_id, Direction = d, Time = t, Body = body, Address = addr, ThreadId = 1, Read = true };

    [Fact]
    public void Time_formats_like_messages()
    {
        var now = new DateTime(2026, 12, 5, 15, 0, 0); // a Saturday
        Assert.Equal("9:41 AM", MessageTimes.ListTime(new DateTime(2026, 12, 5, 9, 41, 0), now, false, En));
        Assert.Equal("09:41", MessageTimes.ListTime(new DateTime(2026, 12, 5, 9, 41, 0), now, true, En));
        Assert.Equal("Yesterday", MessageTimes.ListTime(new DateTime(2026, 12, 4, 23, 0, 0), now, false, En));
        Assert.Equal("Tuesday", MessageTimes.ListTime(new DateTime(2026, 12, 1, 8, 0, 0), now, false, En));
        Assert.Equal("11/28/2026", MessageTimes.ListTime(new DateTime(2026, 11, 28, 8, 0, 0), now, false, En));

        Assert.Equal("Today 9:41 AM", MessageTimes.Heading(new DateTime(2026, 12, 5, 9, 41, 0), now, false, En));
        Assert.Equal("Yesterday 9:41 PM", MessageTimes.Heading(new DateTime(2026, 12, 4, 21, 41, 0), now, false, En));
        Assert.Equal("Tuesday 8:00 AM", MessageTimes.Heading(new DateTime(2026, 12, 1, 8, 0, 0), now, false, En));
        Assert.Equal("Sat, Nov 28 at 8:00 AM", MessageTimes.Heading(new DateTime(2026, 11, 28, 8, 0, 0), now, false, En));
        Assert.Equal("Dec 24, 2025 at 18:30", MessageTimes.Heading(new DateTime(2025, 12, 24, 18, 30, 0), now, true, En));
    }

    [Fact]
    public void Bubbles_group_into_runs_with_tails_and_headings()
    {
        var t = new DateTime(2026, 12, 5, 9, 0, 0, DateTimeKind.Utc);
        var msgs = new[]
        {
            M(MessageDirection.Received, t),
            M(MessageDirection.Received, t.AddMinutes(1)),
            M(MessageDirection.Received, t.AddMinutes(2)),
            M(MessageDirection.Sent, t.AddMinutes(3)),
            M(MessageDirection.Sent, t.AddMinutes(30)),         // > 10 min: a new run, no heading
            M(MessageDirection.Received, t.AddHours(2)),        // > 1 h: a heading
            M(MessageDirection.Draft, t.AddHours(3)),           // drafts aren't shown
        };
        var items = ChatLayout.Build(msgs, group: false);
        Assert.IsType<TimeHeading>(items[0]);
        var b = items.OfType<Bubble>().ToList();
        Assert.Equal(6, b.Count);
        Assert.Equal(new[] { BubblePosition.First, BubblePosition.Middle, BubblePosition.Last, BubblePosition.Single, BubblePosition.Single, BubblePosition.Single }, b.Select(x => x.Position));
        Assert.Equal(new[] { false, false, true, true, true, true }, b.Select(x => x.Tail));
        Assert.True(b[4].GapAbove);
        Assert.Equal(2, items.OfType<TimeHeading>().Count());
        Assert.IsType<TimeHeading>(items[items.IndexOf(b[5]) - 1]);
        // "Sent" only under my newest message.
        Assert.Null(b[3].Status);
        Assert.Equal("Sent", b[4].Status);
    }

    [Fact]
    public void Group_runs_split_by_sender_and_show_names()
    {
        var t = new DateTime(2026, 12, 5, 9, 0, 0, DateTimeKind.Utc);
        var a1 = M(MessageDirection.Received, t, addr: "+15551234567");
        var a2 = M(MessageDirection.Received, t.AddMinutes(1), addr: "(555) 123-4567"); // the same person written differently
        var b1 = M(MessageDirection.Received, t.AddMinutes(2), addr: "+15559876543");
        var f = M(MessageDirection.Failed, t.AddMinutes(3));
        var bubbles = ChatLayout.Build(new[] { a1, a2, b1, f }, group: true).OfType<Bubble>().ToList();
        Assert.Equal(new[] { BubblePosition.First, BubblePosition.Last, BubblePosition.Single, BubblePosition.Single }, bubbles.Select(x => x.Position));
        Assert.Equal(new[] { true, false, true, false }, bubbles.Select(x => x.ShowSender));
        Assert.Equal("Not Delivered", bubbles[3].Status);
    }

    [Fact]
    public void Text_helpers()
    {
        Assert.True(ChatLayout.IsBigEmoji("😂"));
        Assert.True(ChatLayout.IsBigEmoji("👍🏽❤️🇨🇦"));
        Assert.True(ChatLayout.IsBigEmoji("👨‍👩‍👧"));
        Assert.False(ChatLayout.IsBigEmoji("😂😂😂😂"));
        Assert.False(ChatLayout.IsBigEmoji("ok 👍"));
        Assert.False(ChatLayout.IsBigEmoji("123"));

        var parts = ChatLayout.SplitLinks("See https://example.com/a?b=1, or www.test.org.");
        Assert.Equal(new[] { ("See ", false), ("https://example.com/a?b=1", true), (", or ", false), ("www.test.org", true), (".", false) }, parts);
        Assert.Equal("https://example.com/a?b=1", ChatLayout.FirstLink("See https://example.com/a?b=1, or"));

        Assert.Equal("AS", ChatLayout.Initials("Anna Smith"));
        Assert.Equal("AO", ChatLayout.Initials("anna van okafor"));
        Assert.Equal("", ChatLayout.Initials("+1 (555) 123-4567"));
        Assert.Equal("Anna, Ben & 2 more", ChatLayout.JoinNames(new[] { "Anna", "Ben", "Chris", "Dee" }));

        var photo = new PhoneMessage { IsMms = true };
        photo.Attachments.Add(new MessageAttachment(1, 1, "image/jpeg", null, true));
        photo.Attachments.Add(new MessageAttachment(1, 2, "image/png", null, true));
        Assert.Equal("2 Photos", ChatLayout.PreviewText(photo));
        Assert.Equal("a\nb", ChatLayout.NormalizeBody(" a \r\nb\r\n"));
    }

    [Fact]
    public void Phone_numbers_match_and_display()
    {
        Assert.True(PhoneNumbers.Same("+1 (555) 123-4567", "5551234567"));
        Assert.True(PhoneNumbers.Same("+44 7700 900123", "07700 900123"));
        Assert.False(PhoneNumbers.Same("72975", "+15551234567"));
        Assert.Equal("amazon", PhoneNumbers.Key("AMAZON"));
        Assert.Equal("(555) 123-4567", PhoneNumbers.Display("5551234567"));
        Assert.Equal("+1 (555) 123-4567", PhoneNumbers.Display("+15551234567"));
        Assert.Equal(new[] { "+15551234567", "+15559876543" }, PhoneNumbers.SplitList("+15551234567 +15559876543"));
        Assert.Equal(new[] { "+44 20 7946 0958" }, PhoneNumbers.SplitList("+44 20 7946 0958"));
        Assert.Equal(new[] { "a@b.com", "5551234567" }, PhoneNumbers.SplitList("a@b.com;5551234567"));
    }

    sealed class Marks : IConversationMarks
    {
        public List<string> Pinned { get; } = new();
        public Dictionary<string, long> Hidden { get; } = new();
        public Dictionary<string, long> ReadUpTo { get; } = new();
        public HashSet<string> MarkedUnread { get; } = new();
    }

    static PhoneConversation C(long id, string title, DateTime last, string preview = "", params string[] addrs)
    {
        var c = new PhoneConversation { ThreadId = id, Title = title, LastTime = last, Preview = preview };
        c.Addresses.AddRange(addrs);
        return c;
    }

    [Fact]
    public void Pins_hiding_unread_and_search()
    {
        var t = new DateTime(2026, 12, 5, 9, 0, 0, DateTimeKind.Utc);
        var all = new[] { C(1, "Anna", t, "lunch?", "+15551234567"), C(2, "Ben", t.AddHours(1), "", "+15559876543"), C(3, "72975", t.AddHours(2), "code") };
        var marks = new Marks();
        ConversationLogic.TogglePin(marks, ConversationLogic.Key("d", 1));
        ConversationLogic.Hide(marks, ConversationLogic.Key("d", 3), t.AddHours(2));
        var (pinned, others) = ConversationLogic.Arrange(all, "d", marks, null);
        Assert.Equal(new long[] { 1 }, pinned.Select(c => c.ThreadId));
        Assert.Equal(new long[] { 2 }, others.Select(c => c.ThreadId));
        // A new message brings a hidden conversation back.
        all[2].LastTime = t.AddHours(3);
        Assert.Equal(new long[] { 3, 2 }, ConversationLogic.Arrange(all, "d", marks, null).Others.Select(c => c.ThreadId));
        // Search by name, text and number however it's typed.
        Assert.Equal(new long[] { 2 }, ConversationLogic.Arrange(all, "d", marks, "555-987").Others.Select(c => c.ThreadId));
        Assert.Equal(new long[] { 1 }, ConversationLogic.Arrange(all, "d", marks, "LUNCH").Pinned.Select(c => c.ThreadId));

        var key = ConversationLogic.Key("d", 1);
        var msgs = new[] { M(MessageDirection.Received, t), M(MessageDirection.Received, t.AddMinutes(1)) };
        foreach (var m in msgs) typeof(PhoneMessage).GetProperty(nameof(PhoneMessage.Read))!.SetValue(m, false);
        Assert.Equal(2, ConversationLogic.Unread(marks, key, msgs));
        ConversationLogic.MarkRead(marks, key, t.AddMinutes(1));
        Assert.Equal(0, ConversationLogic.Unread(marks, key, msgs));
        ConversationLogic.MarkUnread(marks, key);
        Assert.Equal(1, ConversationLogic.Unread(marks, key, msgs));
    }

    [Fact]
    public void New_incoming_is_announced_once_and_not_on_first_read()
    {
        var t = new DateTime(2026, 12, 5, 9, 0, 0, DateTimeKind.Utc);
        var old = M(MessageDirection.Received, t);
        var fresh = M(MessageDirection.Received, t.AddMinutes(5));
        typeof(PhoneMessage).GetProperty(nameof(PhoneMessage.Read))!.SetValue(fresh, false);
        var mine = M(MessageDirection.Sent, t.AddMinutes(6));
        var announced = new HashSet<string>();
        Assert.Empty(ConversationLogic.NewIncoming(null, new[] { old, fresh }, announced));
        Assert.Equal(new[] { fresh }, ConversationLogic.NewIncoming(t, new[] { old, fresh, mine }, announced));
        Assert.Empty(ConversationLogic.NewIncoming(t, new[] { old, fresh, mine }, announced));
    }
}

public class PhoneLinkSendLogicTests
{
    static readonly SendTarget Anna = new("Anna Smith", new[] { "+15551234567" }, new[] { "Anna Smith" }, 1);

    [Fact]
    public void Picks_the_right_conversation_or_none()
    {
        var items = new[] { "Annabel Lee, See you, 9:00 AM", "Anna Smith, Running 5 min late, 9:41 AM", "(555) 987-6543, ok" };
        Assert.Equal(1, PhoneLinkSendLogic.PickConversation(items, Anna));
        // By number when Phone Link shows no name.
        var byNumber = new SendTarget("(555) 987-6543", new[] { "5559876543" }, new[] { "(555) 987-6543" });
        Assert.Equal(2, PhoneLinkSendLogic.PickConversation(items, byNumber));
        // "Ann" must not pick "Anna Smith".
        Assert.Equal(-1, PhoneLinkSendLogic.PickConversation(items, new SendTarget("Ann", new[] { "+15550000000" }, new[] { "Ann" })));
        // Two equally good matches: don't guess.
        Assert.Equal(-1, PhoneLinkSendLogic.PickConversation(new[] { "Anna Smith, hi", "Anna Smith, hello" }, Anna));
        // A group needs every person.
        var group = new SendTarget("Anna & Ben", new[] { "+15551234567", "+15559876543" }, new[] { "Anna Smith", "Ben Okafor" });
        Assert.Equal(1, PhoneLinkSendLogic.PickConversation(new[] { "Anna Smith, hi", "Anna Smith, Ben Okafor, Gorgeous!" }, group));
    }

    [Fact]
    public void Matches_controls_by_name_or_id()
    {
        var ui = new PhoneLinkUiNames();
        Assert.True(PhoneLinkSendLogic.MatchesControl("Send", null, ui.SendButton));
        Assert.True(PhoneLinkSendLogic.MatchesControl("", "SendButton", ui.SendButton));
        Assert.True(PhoneLinkSendLogic.MatchesControl("To:", null, ui.Recipient));
        Assert.False(PhoneLinkSendLogic.MatchesControl("Send feedback", null, ui.SendButton));
    }

    [Fact]
    public void Confirms_the_sent_message_in_the_store()
    {
        var start = new DateTime(2026, 12, 5, 9, 0, 0, DateTimeKind.Utc);
        var msgs = new List<PhoneMessage>
        {
            new() { Id = 1, ThreadId = 1, Address = "+15551234567", Body = "On my way", Direction = MessageDirection.Sent, Time = start.AddHours(-1) }, // older: not it
            new() { Id = 2, ThreadId = 1, Address = "+15551234567", Body = "On my way", Direction = MessageDirection.Received, Time = start.AddSeconds(5) }, // not mine
        };
        Assert.Null(PhoneLinkSendLogic.FindSent(msgs, "On my way", start, Anna));
        msgs.Add(new() { Id = 3, ThreadId = 7, Address = "5551234567", Body = "On my way\n", Direction = MessageDirection.Sending, Time = start.AddSeconds(-30) });
        Assert.Equal(3, PhoneLinkSendLogic.FindSent(msgs, "On my way\r\n", start, Anna)!.Id);
        Assert.True(PhoneLinkSendLogic.BoxHolds("On my way\r", "On my way"));
        Assert.Equal("+15551234567", PhoneLinkSendLogic.RecipientText(Anna));
    }

    [Fact]
    public void Link_preview_reads_open_graph()
    {
        var html = "<html><head><title>Fallback</title><meta property='og:title' content='A &amp; B'><meta property='og:site_name' content='Example'></head></html>";
        var p = LinkPreview.Parse(html, "https://www.example.com/x")!;
        Assert.Equal(("A & B", "Example"), (p.Title, p.Site));
        var q = LinkPreview.Parse("<title>Only title</title>", "www.test.org/page")!;
        Assert.Equal(("Only title", "test.org"), (q.Title, q.Site));
    }
}
