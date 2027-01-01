using System.Globalization;
using Arctolite.Core.Apps.Messages;

namespace Arctolite.Tests;

/// <summary>Phone Link with an iPhone: kind detection, other databases, the window reader's parsing, diagnostics.</summary>
public class MessagesIPhoneTests
{
    static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US");
    /// <summary>Friday 4 Dec 2026, 15:30 local.</summary>
    static readonly DateTime Now = new(2026, 12, 4, 15, 30, 0, DateTimeKind.Local);

    [Fact]
    public void Kind_from_metadata_name_and_tables()
    {
        Assert.Equal(PhoneKind.IPhone, PhoneKindDetector.FromText("iOS 18.2"));
        Assert.Equal(PhoneKind.Android, PhoneKindDetector.FromText("Android 15"));
        Assert.Equal(PhoneKind.Unknown, PhoneKindDetector.FromText("Windows"));
        Assert.Equal(PhoneKind.IPhone, PhoneKindDetector.FromName("Anna's iPhone"));
        Assert.Equal(PhoneKind.Unknown, PhoneKindDetector.FromName("Pixel 9"));

        const string json = """
        { "devices": [
            { "id": "aaaa-1111", "displayName": "Pixel 9", "osType": "Android", "apps": ["Apple Music"] },
            { "id": "bbbb-2222", "displayName": "Phone", "platform": "iOS", "osVersion": "18.1" } ] }
        """;
        Assert.Equal(PhoneKind.Android, PhoneKindDetector.FromMetadata(json, "aaaa-1111")); // the OS field wins over "Apple Music"
        Assert.Equal(PhoneKind.IPhone, PhoneKindDetector.FromMetadata(json, "BBBB-2222"));
        Assert.Equal(PhoneKind.Unknown, PhoneKindDetector.FromMetadata(json)); // both kinds in the file: can't tell
        Assert.Equal(PhoneKind.IPhone, PhoneKindDetector.FromMetadata("""{ "cccc": { "DeviceOs": "iPhone OS" } }""", "cccc"));
        Assert.Equal(PhoneKind.IPhone, PhoneKindDetector.FromMetadata("not json, model=iPhone15,2"));
        Assert.Equal(PhoneKind.Unknown, PhoneKindDetector.FromMetadata(""));

        Assert.Equal(PhoneKind.Android, PhoneKindDetector.FromTableNames(new[] { "message", "mms", "mms_part" }));
        Assert.Equal(PhoneKind.IPhone, PhoneKindDetector.FromTableNames(new[] { "map_message", "conversation" }));
        Assert.Equal(PhoneKind.Unknown, PhoneKindDetector.FromTableNames(new[] { "message" }));

        Assert.Equal(PhoneKind.Android, PhoneKindDetector.Decide(true, PhoneKind.IPhone, PhoneKind.Unknown, PhoneKind.Unknown).Kind);
        Assert.Equal(PhoneKind.IPhone, PhoneKindDetector.Decide(false, PhoneKind.Unknown, PhoneKind.IPhone, PhoneKind.Android).Kind);
        Assert.Equal(PhoneKind.Unknown, PhoneKindDetector.Decide(false, PhoneKind.Unknown, PhoneKind.Unknown, PhoneKind.Unknown).Kind);
    }

    [Fact]
    public void Finds_an_iphone_without_phone_db_and_reads_messages_from_another_database()
    {
        using var f = new PhoneLinkFixture(create: false);
        // A made-up iPhone layout: messages in their own file, Apple-epoch nanoseconds, a handle and an is_from_me flag.
        var iosDb = Path.Combine(f.DbFolder, "messaging.db");
        long Ns(DateTime utc) => (utc - new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc)).Ticks * 100;
        using (var c = PhoneLinkFixture.Open(iosDb))
        {
            PhoneLinkFixture.Exec(c, """
                CREATE TABLE map_message (id INTEGER PRIMARY KEY, handle TEXT, message_text TEXT, is_from_me INTEGER, date INTEGER, is_read INTEGER);
                CREATE TABLE sync_state (key TEXT, value TEXT);
                """);
            PhoneLinkFixture.Exec(c, "INSERT INTO map_message VALUES (1, '+15551234567', 'Hi from my iPhone', 0, $t, 0)", ("$t", Ns(PhoneLinkFixture.Now.AddMinutes(-5))));
            PhoneLinkFixture.Exec(c, "INSERT INTO map_message VALUES (2, '+15551234567', 'Hello!', 1, $t, 1)", ("$t", Ns(PhoneLinkFixture.Now)));
        }
        using (var c = PhoneLinkFixture.Open(Path.Combine(f.DbFolder, "settings.db")))
            PhoneLinkFixture.Exec(c, "CREATE TABLE settings (key TEXT, value TEXT)");

        var device = Assert.Single(PhoneLinkLocator.FindDevices(f.PackageFolder));
        Assert.False(device.HasPhoneDb);
        var read = PhoneLinkDeviceReader.Read(device, Path.Combine(f.Root, "work"), inventory: true);
        Assert.Equal("messaging.db", read.SourceFile);
        Assert.Equal(PhoneKind.IPhone, read.Kind); // from the table name
        var conv = Assert.Single(read.Data!.Conversations);
        Assert.Equal(PhoneLinkFixture.Now, conv.LastTime); // Apple nanoseconds since 2001
        Assert.Equal(new[] { MessageDirection.Received, MessageDirection.Sent }, read.Data.Thread(conv.ThreadId).Select(m => m.Direction));
        Assert.Equal(1, conv.UnreadOnPhone);
        Assert.Equal(2, read.Files.Count);
        Assert.Contains(read.Files, x => x.File == "settings.db" && x.Tables.SequenceEqual(new[] { "settings" }));
    }

    [Fact]
    public void Two_phones_of_different_kinds_from_metadata()
    {
        using var f = new PhoneLinkFixture(); // an Android phone with phone.db
        var iphone = Path.Combine(f.PackageFolder, "LocalCache", "Indexed", "ffff0000-iphone", "System", "Database");
        Directory.CreateDirectory(iphone);
        using (var c = PhoneLinkFixture.Open(Path.Combine(iphone, "deviceData.db"))) PhoneLinkFixture.Exec(c, "CREATE TABLE device (id TEXT)");
        File.WriteAllText(Path.Combine(f.PackageFolder, "LocalCache", "DeviceMetadataStorage.json"),
            """{ "ffff0000-iphone": { "OsType": "iOS" }, "2f1c9a0e-77aa-4b8e-9d0c-0123456789ab": { "OsType": "Android" } }""");
        var devices = PhoneLinkLocator.FindDevices(f.PackageFolder);
        Assert.Equal(2, devices.Count);
        Assert.Equal(PhoneKind.IPhone, devices.Single(d => d.Id == "ffff0000-iphone").Kind);
        Assert.Equal(PhoneKind.Android, devices.Single(d => d.Id == PhoneLinkFixture.DeviceId).Kind);
        // The Android one still reads from phone.db.
        var read = PhoneLinkDeviceReader.Read(devices.Single(d => d.Id == PhoneLinkFixture.DeviceId), Path.Combine(f.Root, "w"));
        Assert.Equal("phone.db", read.SourceFile);
        Assert.Equal(PhoneKind.Android, read.Kind);
        Assert.Equal(4, read.Data!.Conversations.Count);
        // The iPhone has no messages in any database: the app falls back to Phone Link's window.
        var ir = PhoneLinkDeviceReader.Read(devices.Single(d => d.Id == "ffff0000-iphone"), Path.Combine(f.Root, "w2"));
        Assert.Null(ir.SourceFile);
        Assert.True(ir.Data is null || ir.Data.Messages.Count == 0);
    }

    [Fact]
    public void Diagnostics_list_tables_but_never_contents_numbers_or_names()
    {
        using var f = new PhoneLinkFixture();
        var device = PhoneLinkLocator.FindDevices(f.PackageFolder).Single() with { Name = "Anna's iPhone" };
        var read = PhoneLinkDeviceReader.Read(device, Path.Combine(f.Root, "w"), inventory: true);
        var d = new PhoneLinkDiagnostics
        {
            PackageFound = true, PackageFolder = Path.Combine(@"C:\Users\anna", "AppData"), PhoneLinkRunning = true,
            Devices = { new DeviceDiagnostics(PhoneLinkDiagnostics.ShortId(device.Id), read.Kind, read.KindReason, device.LastWriteUtc, read.Files, read.SourceFile, read.Data!.Messages.Count, read.Data.Conversations.Count) },
            LastError = "send to +1 (555) 123-4567 failed for anna@example.com",
        };
        var text = d.ToText();
        Assert.Contains("phone.db", text);
        Assert.Contains("mms_part", text);
        Assert.Contains("contacts.db", text);
        Assert.Contains("Android", text);
        Assert.Contains("…89ab", text);
        foreach (var secret in new[] { "lunch", "Anna", "anna", "555", "123-4567", "Ben", "Gorgeous", PhoneLinkFixture.DeviceId })
            Assert.False(text.Contains(secret), "found " + secret + " in:\n" + text);
        Assert.Contains("<number>", text);
        Assert.Contains("<email>", text);
        Assert.Equal(@"%USERPROFILE%\x", PhoneLinkDiagnostics.Scrub(@"C:\Users\anna\x", @"C:\Users\anna"));
    }

    [Fact]
    public void Times_as_phone_link_shows_them()
    {
        Assert.Equal(Now.Date.AddHours(10).AddMinutes(42), PhoneLinkUiParse.ParseTime("10:42 AM", Now, En));
        Assert.Equal(Now.Date.AddHours(9).AddMinutes(5), PhoneLinkUiParse.ParseTime("09:05", Now, En));
        Assert.Equal(Now.Date.AddDays(-1).AddHours(23), PhoneLinkUiParse.ParseTime("11:00 PM", Now, En)); // later than now: yesterday
        Assert.Equal(Now.Date.AddDays(-1).AddHours(12), PhoneLinkUiParse.ParseTime("Yesterday", Now, En));
        Assert.Equal(new DateTime(2026, 11, 30, 12, 0, 0), PhoneLinkUiParse.ParseTime("Mon", Now, En));
        Assert.Equal(new DateTime(2026, 11, 27, 12, 0, 0), PhoneLinkUiParse.ParseTime("Friday", Now, En)); // a week ago, not today
        Assert.Equal(new DateTime(2026, 3, 12, 12, 0, 0), PhoneLinkUiParse.ParseTime("3/12/2026", Now, En));
        Assert.Equal(new DateTime(2025, 12, 20, 12, 0, 0), PhoneLinkUiParse.ParseTime("Dec 20", Now, En)); // no year, in the future: last year's
        Assert.Null(PhoneLinkUiParse.ParseTime("Are we still on?", Now, En));
        Assert.Null(PhoneLinkUiParse.ParseTime("Room 12", Now, En));
        Assert.Null(PhoneLinkUiParse.ParseTime("", Now, En));
    }

    [Fact]
    public void Conversation_list_items()
    {
        var a = PhoneLinkUiParse.ParseConversation("Anna Smith, Are we still on, or not?, 10:42 AM, Unread", Now, En)!;
        Assert.Equal("Anna Smith", a.Title);
        Assert.Equal("Are we still on, or not?", a.Preview);
        Assert.Equal(Now.Date.AddHours(10).AddMinutes(42), a.Time);
        Assert.True(a.Unread);

        var b = PhoneLinkUiParse.ParseConversation("+1 (555) 987-6543\nYou: See you there\nYesterday", Now, En)!;
        Assert.Equal("+1 (555) 987-6543", b.Title);
        Assert.Equal("You: See you there", b.Preview);
        Assert.False(b.Unread);
        Assert.Equal(Now.Date.AddDays(-1).AddHours(12), b.Time);

        var c = PhoneLinkUiParse.ParseConversation("Unread message from Mum, Call me", Now, En)!;
        Assert.Equal("Mum", c.Title);
        Assert.True(c.Unread);
        Assert.Null(c.Time);
        Assert.Null(PhoneLinkUiParse.ParseConversation("  ", Now, En));
    }

    [Fact]
    public void Message_bubbles()
    {
        var m1 = PhoneLinkUiParse.ParseMessage("Anna Smith, Running 5 min late, 10:42 AM", "Anna Smith", Now, En)!;
        Assert.Equal(("Running 5 min late", (bool?)false), (m1.Body, m1.FromMe));
        Assert.Equal(Now.Date.AddHours(10).AddMinutes(42), m1.Time);

        var m2 = PhoneLinkUiParse.ParseMessage("You, No worries, see you soon, Delivered, 10:43 AM", "Anna Smith", Now, En)!;
        Assert.Equal(("No worries, see you soon", (bool?)true), (m2.Body, m2.FromMe));

        var m3 = PhoneLinkUiParse.ParseMessage("Message from Anna Smith: Ok. Received at 10:44 AM", "Anna Smith", Now, En)!;
        Assert.Equal(("Ok", (bool?)false), (m3.Body, m3.FromMe));
        Assert.Equal(Now.Date.AddHours(10).AddMinutes(44), m3.Time);

        var m4 = PhoneLinkUiParse.ParseMessage("Where are you?", "Anna Smith", Now, En)!;
        Assert.Null(m4.FromMe); // the caller decides from the bubble's side
        Assert.Null(m4.Time);

        var m5 = PhoneLinkUiParse.ParseMessage("Hello, Not sent", "Anna Smith", Now, En)!;
        Assert.True(m5.Failed);
        Assert.Equal(true, m5.FromMe);
        Assert.Null(PhoneLinkUiParse.ParseMessage("", "Anna", Now, En));
    }

    [Fact]
    public void Window_reads_become_conversations()
    {
        var list = new List<UiConversation>
        {
            new("Anna Smith", "Running late", Now.AddMinutes(-10), true),
            new("+1 555 987 6543", "You: ok", Now.AddDays(-1), false),
            new("Anna Smith", "duplicate row", null, false),
        };
        long anna = PhoneLinkUiParse.ThreadIdFor("Anna Smith");
        Assert.Equal(anna, PhoneLinkUiParse.ThreadIdFor(" anna smith "));
        Assert.Equal(PhoneLinkUiParse.ThreadIdFor("+1 555 987 6543"), PhoneLinkUiParse.ThreadIdFor("(555) 987-6543"));
        Assert.True(anna > 0);
        var threads = new Dictionary<long, IReadOnlyList<UiMessage>>
        {
            [anna] = new List<UiMessage> { new("Lunch?", true, null), new("Sure", false, Now.AddMinutes(-12)), new("Running late", false, null) },
        };
        var data = PhoneLinkUiParse.Build(list, threads, Now);
        Assert.Equal(2, data.Conversations.Count);
        var a = data.Conversations[0];
        Assert.Equal("Anna Smith", a.Title);
        Assert.Equal(3, data.Thread(anna).Count);
        Assert.Equal(new[] { "Lunch?", "Sure", "Running late" }, data.Thread(anna).Select(m => m.Body));
        Assert.True(data.Thread(anna).Zip(data.Thread(anna).Skip(1)).All(p => p.First.Time < p.Second.Time)); // order kept
        Assert.Equal(MessageDirection.Sent, data.Thread(anna)[0].Direction);
        Assert.False(data.Thread(anna)[2].Read);
        var b = data.Conversations[1];
        Assert.Equal("ok", data.Thread(b.ThreadId).Single().Body);
        Assert.True(b.LastFromMe);

        // Confirming a send without exact times: the newest message from me in the thread must be the text.
        var t = new SendTarget("Anna Smith", new[] { "Anna Smith" }, new[] { "Anna Smith" }, anna);
        Assert.Null(PhoneLinkSendLogic.FindSent(data.Messages, "Lunch?", DateTime.UtcNow, t)); // exact: too old
        Assert.NotNull(PhoneLinkSendLogic.FindSent(data.Messages, "Lunch?", DateTime.UtcNow, t, approximateTimes: true));
        Assert.Null(PhoneLinkSendLogic.FindSent(data.Messages, "Something else", DateTime.UtcNow, t, approximateTimes: true));
    }

    [Fact]
    public void Saved_automation_names_get_new_defaults()
    {
        var saved = new PhoneLinkUiNames { MessageBox = new() { "My custom box" }, SendButton = null! };
        var merged = saved.WithDefaults();
        Assert.Equal("My custom box", merged.MessageBox[0]);
        Assert.Contains("Send a message", merged.MessageBox);
        Assert.Contains("Send", merged.SendButton);
        Assert.Contains("MessageList", merged.MessageList);
        Assert.Equal(merged.MessageBox.Count, merged.MessageBox.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }
}
