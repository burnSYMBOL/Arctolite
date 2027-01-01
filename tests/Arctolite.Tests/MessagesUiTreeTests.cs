using Arctolite.Core.Apps.Messages;

namespace Arctolite.Tests;

/// <summary>
/// Phone Link's window as UI Automation shows it (made-up trees shaped like a WinUI app's), the encrypted-database
/// check and the privacy-safe outline for the diagnostics.
/// </summary>
public class MessagesUiTreeTests
{
    /// <summary>Friday 4 Dec 2026, 15:30 local.</summary>
    static readonly DateTime Now = new(2026, 12, 4, 15, 30, 0, DateTimeKind.Local);
    static readonly PhoneLinkUiNames Names = new PhoneLinkUiNames().WithDefaults();
    static int _key;

    static UiNode N(string type, string name = "", string id = "", string cls = "", UiRect? at = null, bool? selected = null, bool editable = false, bool offscreen = false) =>
        new() { Key = _key++, Type = type, Name = name, AutomationId = id, ClassName = cls, Bounds = at ?? UiRect.Empty, Selected = selected, Editable = editable, Offscreen = offscreen };

    static UiNode Text(string s, UiRect? at = null) => N("Text", s, cls: "TextBlock", at: at);

    /// <summary>
    /// An iPhone Phone Link window: navigation on the left, a grouped and virtualised conversation list ("CVSListView",
    /// items named by their view model, words in Text children), the open thread's bubbles and the compose box.
    /// </summary>
    static UiNode Window(bool withThread = true)
    {
        var window = N("Window", "Phone Link", cls: "WinUIDesktopWin32WindowClass", at: new UiRect(0, 0, 1200, 800));
        var nav = N("List", id: "NavigationViewItems", cls: "NavigationViewList", at: new UiRect(0, 40, 60, 300)).Add(
            N("ListItem", "Messages", id: "MessagesNavItem", cls: "NavigationViewItem", selected: true),
            N("ListItem", "Calls", cls: "NavigationViewItem", selected: false));
        var convs = N("List", "", id: "CVSListView", cls: "ListView", at: new UiRect(60, 80, 340, 700)).Add(
            N("Group", "Pinned", cls: "ListViewHeaderItem").Add(
                N("ListItem", "Microsoft.YourPhone.ViewModels.ConversationViewModel", cls: "ListViewItem", at: new UiRect(60, 100, 340, 70), selected: true).Add(
                    N("Group", cls: "Grid").Add(Text("Anna Smith"), Text("See you at 6, ok?"), Text("10:42 AM")))),
            N("Group", "Today", cls: "ListViewHeaderItem").Add(
                N("ListItem", "", cls: "ListViewItem", at: new UiRect(60, 180, 340, 70), selected: false).Add(
                    Text("+1 555 123 4567"), Text("You: On my way"), Text("Yesterday"), N("Text", "Unread"))));
        var pane = N("Pane", cls: "Grid", at: new UiRect(400, 40, 800, 760));
        if (withThread)
        {
            var bubbles = N("List", id: "MessagesListView", cls: "ListView", at: new UiRect(400, 120, 800, 600)).Add(
                N("ListItem", "", cls: "ListViewItem", at: new UiRect(420, 130, 300, 30)).Add(Text("Today 9:41 AM")),
                N("ListItem", "", id: "ReceivedMessageBubble", cls: "ListViewItem", at: new UiRect(420, 170, 300, 40)).Add(Text("Are we still on?")),
                N("ListItem", "", id: "SentMessageBubble", cls: "ListViewItem", at: new UiRect(420, 220, 300, 40)).Add(Text("Yes, see you at 6")),
                N("ListItem", "", cls: "ListViewItem", at: new UiRect(880, 270, 300, 40)).Add(Text("Great")));
            pane.Add(Text("Anna Smith", new UiRect(420, 60, 200, 30)), bubbles,
                N("Document", "", id: "MessageInputBox", cls: "RichEditBox", at: new UiRect(420, 740, 700, 40), editable: true),
                N("Button", "Send", id: "SendButton"));
        }
        window.Add(
            N("Edit", "Search", id: "SearchBox", cls: "TextBox", at: new UiRect(60, 40, 340, 30), editable: true),
            nav, convs, pane);
        return window;
    }

    [Fact]
    public void Finds_the_grouped_conversation_list_and_reads_items_from_their_text_children()
    {
        var found = PhoneLinkUiTree.FindConversationList(Window(), Names, Now);
        Assert.NotNull(found.List);
        Assert.Equal("CVSListView", found.List!.AutomationId);
        Assert.Equal(2, found.Items.Count); // inside groups; the group headers aren't items

        var first = PhoneLinkUiParse.ParseConversation(PhoneLinkUiTree.ItemText(found.Items[0]), Now)!;
        Assert.Equal("Anna Smith", first.Title);
        Assert.Equal("See you at 6, ok?", first.Preview); // a message's own commas stay (pieces are lines)
        Assert.Equal(new DateTime(2026, 12, 4, 10, 42, 0), first.Time);

        var second = PhoneLinkUiParse.ParseConversation(PhoneLinkUiTree.ItemText(found.Items[1]), Now)!;
        Assert.Equal("+1 555 123 4567", second.Title);
        Assert.True(second.Unread);
        Assert.Equal("You: On my way", second.Preview);

        Assert.Same(found.Items[1], PhoneLinkUiTree.ItemFor(found.Items, "(555) 123-4567", Now));
        Assert.Null(PhoneLinkUiTree.ItemFor(found.Items, "Ben", Now));
    }

    [Fact]
    public void Navigation_is_never_taken_for_conversations_and_an_empty_named_list_is_returned_to_realise()
    {
        var window = N("Window", at: new UiRect(0, 0, 1000, 700)).Add(
            N("List", cls: "ListView", at: new UiRect(0, 40, 60, 300)).Add(
                N("ListItem", "Messages", cls: "NavigationViewItem"), N("ListItem", "Calls", cls: "NavigationViewItem"), N("ListItem", "Photos", cls: "NavigationViewItem")),
            N("List", "Conversations", id: "CVSListView", cls: "ListView", at: new UiRect(60, 80, 300, 600))); // virtualised: nothing realised
        var found = PhoneLinkUiTree.FindConversationList(window, Names, Now);
        Assert.Equal("CVSListView", found.List?.AutomationId);
        Assert.Empty(found.Items);

        // An empty named list beats another list with items (it's realised next); a bubble list with many items loses to
        // an unnamed list of conversations.
        window.Add(N("List", cls: "ListView", at: new UiRect(700, 80, 300, 600)).Add(N("ListItem", "Recent app 1"), N("ListItem", "Recent app 2")));
        Assert.Equal("CVSListView", PhoneLinkUiTree.FindConversationList(window, Names, Now).List?.AutomationId);
        var two = N("Window").Add(
            N("List", id: "MessagesListView", at: new UiRect(400, 0, 600, 700)).Add(Enumerable.Range(0, 9).Select(i => N("ListItem", "bubble " + i)).ToArray()),
            N("List", at: new UiRect(0, 0, 300, 700)).Add(N("ListItem", "Anna, Hi, 10:42 AM"), N("ListItem", "Ben, Yo, 9:00 AM")));
        Assert.Equal("", PhoneLinkUiTree.FindConversationList(two, Names, Now).List?.AutomationId);

        var onlyNav = N("Window").Add(N("List").Add(N("ListItem", "Messages"), N("ListItem", "Calls")));
        Assert.Null(PhoneLinkUiTree.FindConversationList(onlyNav, Names, Now).List);
    }

    [Fact]
    public void Item_words()
    {
        // Name holds everything: it wins over a single text child.
        var a = N("ListItem", "Anna, Hi there, 10:42 AM").Add(Text("Anna"));
        Assert.Equal("Anna, Hi there, 10:42 AM", PhoneLinkUiTree.ItemText(a));
        // Name is just the contact; the rest is in texts.
        var b = N("ListItem", "Anna").Add(Text("Hi there"), Text("10:42 AM"));
        Assert.Equal("Anna\nHi there\n10:42 AM", PhoneLinkUiTree.ItemText(b));
        // Name joins the texts: the texts are used (lines keep a message's commas apart).
        var c = N("ListItem", "Anna Hi, there 10:42 AM").Add(Text("Anna"), Text("Hi, there"), Text("10:42 AM"));
        Assert.Equal("Anna\nHi, there\n10:42 AM", PhoneLinkUiTree.ItemText(c));
        // A view model's type name says nothing.
        Assert.Equal("", PhoneLinkUiTree.ItemText(N("ListItem", "Microsoft.YourPhone.Messaging.ConversationItem")));
        Assert.True(PhoneLinkUiTree.IsTypeName("Windows.UI.Xaml.Controls.ListViewItem"));
        Assert.False(PhoneLinkUiTree.IsTypeName("Anna Smith"));
        Assert.False(PhoneLinkUiTree.IsTypeName("J.R. Smith")); // a space: a person, not a type
    }

    [Fact]
    public void Reads_the_iphone_thread_bubbles_with_sides_from_ids_and_place()
    {
        var w = Window();
        var conv = PhoneLinkUiTree.FindConversationList(w, Names, Now).List;
        var bubbles = PhoneLinkUiTree.ReadBubbles(w, conv, "Anna Smith", Names, Now);
        Assert.Equal(new[] { "Are we still on?", "Yes, see you at 6", "Great" }, bubbles.Select(b => b.Body));
        Assert.False(bubbles[0].FromMe);  // id says received
        Assert.True(bubbles[1].FromMe);   // id says sent
        Assert.True(bubbles[2].FromMe);   // no id: sits on the right
        Assert.Equal(new DateTime(2026, 12, 4, 9, 41, 0), bubbles[0].Time); // the heading above it
        Assert.Null(bubbles[1].Time);
    }

    [Fact]
    public void Bubbles_without_a_list_are_the_text_elements_right_of_the_conversations()
    {
        var w = N("Window", at: new UiRect(0, 0, 1000, 700)).Add(
            N("List", "Conversations", at: new UiRect(0, 0, 300, 700)).Add(N("ListItem", "Anna").Add(Text("Anna", new UiRect(10, 10, 100, 20)), Text("Hi", new UiRect(10, 30, 100, 20)))),
            Text("Anna", new UiRect(320, 10, 100, 20)),
            Text("Hello from Anna", new UiRect(320, 100, 200, 30)),
            Text("Hello back", new UiRect(760, 150, 200, 30)),
            N("Button", "Send", at: new UiRect(900, 650, 80, 40)).Add(Text("Send", new UiRect(900, 650, 80, 40))));
        var conv = PhoneLinkUiTree.FindConversationList(w, Names, Now).List;
        var bubbles = PhoneLinkUiTree.ReadBubbles(w, conv, "Anna", Names, Now);
        Assert.Equal(new[] { "Hello from Anna", "Hello back" }, bubbles.Select(b => b.Body));
        Assert.Equal(new bool?[] { false, true }, bubbles.Select(b => b.FromMe));
    }

    [Fact]
    public void Compose_box_in_the_thread_view_not_the_search_box()
    {
        var w = Window();
        var conv = PhoneLinkUiTree.FindConversationList(w, Names, Now).List;
        var boxes = PhoneLinkUiTree.MessageBoxCandidates(w, conv, Names);
        Assert.Equal("MessageInputBox", boxes[0].AutomationId);
        Assert.DoesNotContain(boxes, b => b.AutomationId == "SearchBox");

        // No name the app knows: the editable box in the conversation pane, lowest first.
        var w2 = N("Window", at: new UiRect(0, 0, 1000, 700)).Add(
            N("List", "Conversations", at: new UiRect(0, 0, 300, 700)).Add(N("ListItem", "Anna")),
            N("Edit", "", id: "Subject", at: new UiRect(320, 40, 600, 30), editable: true),
            N("Edit", "", id: "Box2", at: new UiRect(320, 640, 600, 40), editable: true),
            N("Edit", "", id: "Hidden", at: new UiRect(320, 680, 600, 40), editable: true, offscreen: true),
            N("Edit", "", id: "ReadOnly", at: new UiRect(320, 690, 600, 40)));
        var c2 = PhoneLinkUiTree.FindConversationList(w2, Names, Now).List;
        Assert.Equal("Box2", PhoneLinkUiTree.MessageBoxCandidates(w2, c2, Names)[0].AutomationId);
    }

    [Fact]
    public void Structure_outline_has_types_classes_and_ids_but_no_names_or_text()
    {
        var w = Window();
        var list = (UiNode)w.Children[2];
        for (int i = 0; i < 12; i++) list.Add(N("ListItem", "Ben Jones " + i, cls: "ListViewItem").Add(Text("secret " + i)));
        list.Add(N("ListItem", "x", id: "+15551234567", cls: "ListViewItem"));
        var dump = PhoneLinkUiTree.StructureDump(w, 6);
        Assert.Contains("List class=ListView id=CVSListView children=", dump);
        Assert.Contains("Group class=ListViewHeaderItem", dump);
        Assert.Contains("named(type)", dump);
        Assert.Contains("more alike", dump);
        Assert.Contains("<12 chars>", dump); // an id that's a phone number
        Assert.Contains("selected", dump);
        Assert.Contains("editable", dump);
        foreach (var secret in new[] { "Anna", "Ben", "secret", "555", "See you", "On my way", "Pinned", "Today", "Are we still" })
            Assert.False(dump.Contains(secret), "found " + secret + " in:\n" + dump);
        // Depth-limited, with a count of what's below.
        Assert.Contains("deeper than 2", PhoneLinkUiTree.StructureDump(w, 2));
        Assert.Contains("cut at 5 lines", PhoneLinkUiTree.StructureDump(w, 6, 5));

        var diag = new PhoneLinkDiagnostics { WindowStructure = dump }.ToText();
        Assert.Contains("CVSListView", diag);
        Assert.DoesNotContain("Anna", diag);
    }

    [Fact]
    public void Typing_chunks_keep_new_lines_apart()
    {
        Assert.Equal(new[] { "Hi", "\n", "there" }, PhoneLinkSendLogic.TypingChunks("Hi\r\nthere"));
        Assert.Equal(new[] { "a", "\n", "\n", "b" }, PhoneLinkSendLogic.TypingChunks("a\n\rb"));
        Assert.Equal(new[] { "👋 hé" }, PhoneLinkSendLogic.TypingChunks("👋 hé"));
        Assert.Empty(PhoneLinkSendLogic.TypingChunks(""));
    }

    // ───────── encrypted databases ─────────

    [Fact]
    public void Database_headers()
    {
        var sqlite = new byte[4096];
        "SQLite format 3\0"u8.CopyTo(sqlite);
        Assert.Equal(DbHeader.Sqlite, DbFileCheck.Classify(sqlite));
        var random = new byte[4096];
        new Random(7).NextBytes(random);
        Assert.Equal(DbHeader.Encrypted, DbFileCheck.Classify(random));
        Assert.Equal(DbHeader.Zeroed, DbFileCheck.Classify(new byte[4096]));
        Assert.Equal(DbHeader.Empty, DbFileCheck.Classify(ReadOnlySpan<byte>.Empty));
        Assert.Equal(DbHeader.Other, DbFileCheck.Classify(System.Text.Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("{\"settings\": [1, 2, 3]} ", 100)))));
        Assert.True(DbFileCheck.Entropy(random) > 7.9);
    }

    [Fact]
    public void Encrypted_phone_link_databases_are_named_as_such_and_not_opened()
    {
        using var f = new PhoneLinkFixture(create: false);
        var rnd = new Random(42);
        foreach (var name in new[] { "settings.db", "calling.db", "contacts.db", "phoneapps.db" })
        {
            var bytes = new byte[name == "contacts.db" ? 64 * 1024 : 16 * 1024];
            rnd.NextBytes(bytes);
            File.WriteAllBytes(Path.Combine(f.DbFolder, name), bytes);
        }
        File.WriteAllBytes(Path.Combine(f.DbFolder, "calling.db-wal"), new byte[100]);
        var device = PhoneLinkLocator.FindDevices(f.PackageFolder).Single();
        foreach (var inventory in new[] { false, true })
        {
            var read = PhoneLinkDeviceReader.Read(device, Path.Combine(f.Root, "w" + inventory), inventory: inventory);
            Assert.True(read.Encrypted);
            Assert.Null(read.Data);
            Assert.Equal(4, read.Files.Count);
            Assert.All(read.Files, x => Assert.Equal(DbHeader.Encrypted, x.Header));
            Assert.All(read.Files, x => Assert.StartsWith("encrypted", x.Error));
            Assert.False(Directory.Exists(Path.Combine(f.Root, "w" + inventory, "contacts"))); // not even copied
            var text = new PhoneLinkDiagnostics { Devices = { new DeviceDiagnostics("…89ab", read.Kind, read.KindReason, device.LastWriteUtc, read.Files, null, 0, 0, read.Encrypted) } }.ToText();
            Assert.Contains("settings.db (16 KB), error: encrypted", text);
            Assert.Contains("Phone Link encrypts this phone's databases", text);
        }

        // One readable database among them: not "all encrypted".
        using (var c = PhoneLinkFixture.Open(Path.Combine(f.DbFolder, "settings2.db"))) PhoneLinkFixture.Exec(c, "CREATE TABLE s (k TEXT)");
        Assert.False(PhoneLinkDeviceReader.Read(device, Path.Combine(f.Root, "w3"), inventory: true).Encrypted);
    }
}
