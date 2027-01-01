using System.Globalization;
using Arctolite.Core.Apps.Messages;

namespace Arctolite.Tests;

/// <summary>Sent bubble colours (iMessage blue / SMS green / accent), grouped corners, read receipts and bubble sides.</summary>
public class MessagesBubbleStyleTests
{
    static readonly DateTime Now = new(2026, 12, 4, 15, 30, 0, DateTimeKind.Local);
    static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US");

    [Theory]
    [InlineData(MessageService.IMessage, MessageService.Unknown, PhoneKind.Android, SentFill.Blue)]
    [InlineData(MessageService.Sms, MessageService.Unknown, PhoneKind.IPhone, SentFill.Green)]
    [InlineData(MessageService.Unknown, MessageService.Sms, PhoneKind.IPhone, SentFill.Green)]
    [InlineData(MessageService.Unknown, MessageService.Unknown, PhoneKind.IPhone, SentFill.Blue)]
    [InlineData(MessageService.Unknown, MessageService.Unknown, PhoneKind.Unknown, SentFill.Blue)]
    [InlineData(MessageService.Unknown, MessageService.Unknown, PhoneKind.Android, SentFill.Green)]
    public void Automatic_colour_follows_message_then_thread_then_phone(MessageService m, MessageService t, PhoneKind k, SentFill want) =>
        Assert.Equal(want, BubbleStyle.Fill(m, t, k, SentBubbleColour.Automatic));

    [Fact]
    public void Accent_setting_wins() =>
        Assert.Equal(SentFill.Accent, BubbleStyle.Fill(MessageService.Sms, MessageService.Sms, PhoneKind.Android, SentBubbleColour.Accent));

    [Fact]
    public void Thread_service_is_the_newest_known()
    {
        var t0 = DateTime.UtcNow;
        var msgs = new[]
        {
            new PhoneMessage { Id = 1, Time = t0, Service = MessageService.IMessage },
            new PhoneMessage { Id = 2, Time = t0.AddMinutes(1), Service = MessageService.Sms },
            new PhoneMessage { Id = 3, Time = t0.AddMinutes(2) },
        };
        Assert.Equal(MessageService.Sms, BubbleStyle.ThreadService(msgs));
        Assert.Equal(MessageService.Unknown, BubbleStyle.ThreadService(Array.Empty<PhoneMessage>()));
    }

    [Fact]
    public void Corners_tighten_where_a_run_joins_and_at_the_tail()
    {
        Assert.Equal(new Corners(18, 18, 18, 18), BubbleStyle.For(true, BubblePosition.Single, false));
        Assert.Equal(new Corners(18, 18, 5, 18), BubbleStyle.For(true, BubblePosition.Single, true));
        Assert.Equal(new Corners(18, 18, 6, 18), BubbleStyle.For(true, BubblePosition.First, false));
        Assert.Equal(new Corners(18, 6, 6, 18), BubbleStyle.For(true, BubblePosition.Middle, false));
        Assert.Equal(new Corners(18, 6, 5, 18), BubbleStyle.For(true, BubblePosition.Last, true));
        // Received: the left side.
        Assert.Equal(new Corners(6, 18, 18, 6), BubbleStyle.For(false, BubblePosition.Middle, false));
        Assert.Equal(new Corners(6, 18, 18, 5), BubbleStyle.For(false, BubblePosition.Last, true));
    }

    [Fact]
    public void Parse_reads_service_and_receipts()
    {
        var a = PhoneLinkUiParse.ParseMessage("You, On my way, iMessage, Delivered", "Anna", Now, En)!;
        Assert.Equal("On my way", a.Body);
        Assert.True(a.FromMe);
        Assert.Equal(MessageService.IMessage, a.Service);
        Assert.Equal("Delivered", a.Receipt);

        var b = PhoneLinkUiParse.ParseMessage("You, Hi, Text Message, 10:43 AM", "Anna", Now, En)!;
        Assert.Equal(MessageService.Sms, b.Service);
        Assert.Equal("Hi", b.Body);

        var c = PhoneLinkUiParse.ParseMessage("You, Ok, Read 10:45 AM", "Anna", Now, En)!;
        Assert.Equal("Ok", c.Body);
        Assert.Equal("Read 10:45 AM", c.Receipt);
        Assert.True(c.FromMe);
    }

    [Fact]
    public void Receipt_shows_under_the_last_sent_message()
    {
        var t0 = DateTime.UtcNow;
        var msgs = new List<PhoneMessage>
        {
            new() { Id = 1, Time = t0, Direction = MessageDirection.Sent, Receipt = "Delivered" },
            new() { Id = 2, Time = t0.AddMinutes(1), Direction = MessageDirection.Sent, Receipt = "Read 9:41 AM" },
        };
        var bubbles = ChatLayout.Build(msgs, false).OfType<Bubble>().ToList();
        Assert.Null(bubbles[0].Status);
        Assert.Equal("Read 9:41 AM", bubbles[1].Status);
    }

    [Fact]
    public void Build_carries_service_and_receipt_into_messages()
    {
        var conv = new UiConversation("Anna", "Hi", Now, false);
        var threads = new Dictionary<long, IReadOnlyList<UiMessage>>
        {
            [PhoneLinkUiParse.ThreadIdFor("Anna")] = new[] { new UiMessage("Hi", true, Now, Service: MessageService.Sms, Receipt: "Delivered") },
        };
        var data = PhoneLinkUiParse.Build(new[] { conv }, threads, Now);
        var m = Assert.Single(data.Messages);
        Assert.Equal(MessageService.Sms, m.Service);
        Assert.Equal("Delivered", m.Receipt);
    }

    static UiNode N(string type, string name, UiRect at) => new() { Type = type, Name = name, Bounds = at };

    [Fact]
    public void Full_width_items_get_their_side_from_where_the_words_sit()
    {
        // WinUI list items stretch across the pane; the bubble's text sits at one side.
        var mine = N("ListItem", "", new UiRect(400, 100, 800, 40)).Add(N("Text", "On my way", new UiRect(1050, 105, 130, 30)));
        var theirs = N("ListItem", "", new UiRect(400, 150, 800, 40)).Add(N("Text", "Ok", new UiRect(420, 155, 60, 30)));
        var wide = N("ListItem", "", new UiRect(400, 200, 800, 40)).Add(N("Text", "x", new UiRect(405, 205, 790, 30)));
        Assert.True(PhoneLinkUiTree.SideFromContent(mine));
        Assert.False(PhoneLinkUiTree.SideFromContent(theirs));
        Assert.Null(PhoneLinkUiTree.SideFromContent(wide));
    }

    // ───────── received bubbles in the accent colour ─────────

    static readonly Rgb IMessageBlueDark = new(0x0A, 0x84, 0xFF), IMessageBlueLight = new(0x00, 0x7A, 0xFF), SmsGreen = new(0x30, 0xD1, 0x58);

    [Fact]
    public void A_distinct_accent_is_used_as_is()
    {
        var cyan = new Rgb(0x15, 0xCE, 0xEB); // Arctolite blue
        Assert.Equal(cyan, BubbleStyle.ReceivedAccent(cyan, IMessageBlueDark, lightLook: false));
        var orange = new Rgb(0xFF, 0x8C, 0x00);
        Assert.Equal(orange, BubbleStyle.ReceivedAccent(orange, SmsGreen, lightLook: true));
    }

    [Theory]
    [InlineData(0x0A, 0x84, 0xFF, false)]
    [InlineData(0x00, 0x7A, 0xFF, true)]
    [InlineData(0x10, 0x80, 0xF0, false)]
    [InlineData(0x0A, 0x84, 0xFF, true)]
    public void An_accent_like_imessage_blue_is_tinted_so_sides_differ(byte r, byte g, byte b, bool light)
    {
        var sent = light ? IMessageBlueLight : IMessageBlueDark;
        var got = BubbleStyle.ReceivedAccent(new Rgb(r, g, b), sent, light);
        Assert.NotEqual(new Rgb(r, g, b), got);
        Assert.True(BubbleStyle.Distance(got, sent) >= BubbleStyle.MinSideDistance);
    }

    [Fact]
    public void Accent_on_both_sides_still_differs()
    {
        var accent = new Rgb(0x8E, 0x44, 0xAD);
        var got = BubbleStyle.ReceivedAccent(accent, accent, lightLook: false);
        Assert.True(BubbleStyle.Distance(got, accent) >= BubbleStyle.MinSideDistance);
    }

    [Fact]
    public void Text_contrast_follows_the_fill()
    {
        Assert.True(BubbleStyle.WhiteTextOn(IMessageBlueDark));
        Assert.False(BubbleStyle.WhiteTextOn(new Rgb(0xFF, 0xE0, 0x40))); // yellow: black text
        Assert.False(BubbleStyle.WhiteTextOn(new Rgb(0x15, 0xCE, 0xEB))); // Arctolite blue is light: black text
        Assert.Equal(0, BubbleStyle.Distance(SmsGreen, SmsGreen));
    }
}
