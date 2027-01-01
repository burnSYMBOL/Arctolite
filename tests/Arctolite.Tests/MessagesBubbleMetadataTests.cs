using System.Globalization;
using Arctolite.Core.Apps.Messages;

namespace Arctolite.Tests;

/// <summary>
/// 3.15.1: iPhone bubbles read through Phone Link's window showed their whole accessible name ("Message from Shannon
/// Charles, …, Dec 7, 2026 3:45PM. 12/7/2026 at 3:45PM., SC. Shannon Charles, 3:45PM.") instead of the message.
/// </summary>
public class MessagesBubbleMetadataTests
{
    static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US");
    /// <summary>Tuesday 8 Dec 2026, 10:00 local.</summary>
    static readonly DateTime Now = new(2026, 12, 8, 10, 0, 0, DateTimeKind.Local);
    static readonly DateTime At345 = new(2026, 12, 7, 15, 45, 0, DateTimeKind.Local);

    static UiMessage Parse(string s, string title = "Shannon Charles") => PhoneLinkUiParse.ParseMessage(s, title, Now, En)!;

    [Theory]
    [InlineData("Message from Shannon Charles, Are you coming tonight?, Dec 7, 2026 3:45PM. 12/7/2026 at 3:45PM., SC. Shannon Charles, 3:45PM.")]
    [InlineData("Message from Shannon Charles: Are you coming tonight?. Dec 7, 2026 3:45PM. 12/7/2026 at 3:45PM., SC. Shannon Charles, 3:45PM.")]
    [InlineData("Message from Shannon Charles…Are you coming tonight?…Dec 7, 2026 3:45PM. 12/7/2026 at 3:45PM., SC. Shannon Charles, 3:45PM.")]
    [InlineData("Message from Shannon Charles, Dec 7, 2026 3:45PM, Are you coming tonight?, SC. Shannon Charles, 3:45PM.")]
    public void Reported_accessible_name_gives_just_the_body(string name)
    {
        var m = Parse(name);
        Assert.Equal("Are you coming tonight?", m.Body);
        Assert.Equal(false, m.FromMe);
        Assert.Equal("Shannon Charles", m.Sender);
        Assert.Equal(At345, m.Time);
    }

    [Fact]
    public void Sent_by_me()
    {
        var m = Parse("Message from you, Running late, Dec 7, 2026 3:45PM. 12/7/2026 at 3:45PM., Delivered.");
        Assert.Equal(("Running late", (bool?)true, "Delivered"), (m.Body, m.FromMe, m.Receipt));
        Assert.Null(m.Sender);
        Assert.Equal(At345, m.Time);

        var said = Parse("You said: On my way 🚗. Dec 7, 2026 3:45 PM. Read.");
        Assert.Equal(("On my way 🚗", (bool?)true), (said.Body, said.FromMe));
        Assert.Equal(At345, said.Time);
    }

    [Fact]
    public void Group_sender_is_named_by_the_prefix_not_the_conversation()
    {
        var m = Parse("Message from Bob Lee, Pizza or tacos? 🍕🌮, Yesterday 3:45 PM. BL. Bob Lee, 3:45 PM.", "Family");
        Assert.Equal("Pizza or tacos? 🍕🌮", m.Body);
        Assert.Equal("Bob Lee", m.Sender);
        Assert.Equal(false, m.FromMe);
        Assert.Equal(At345, m.Time);
    }

    [Fact]
    public void Times_inside_the_message_stay()
    {
        var m = Parse("Message from Shannon Charles, meet at 3:45 PM?, Dec 7, 2026 3:45PM. SC. Shannon Charles, 3:45PM.");
        Assert.Equal("meet at 3:45 PM?", m.Body);
        Assert.Equal(At345, m.Time);

        var plain = Parse("Message from Shannon Charles, Let's meet at 3:45 PM, Dec 7, 2026 3:45PM.");
        Assert.Equal("Let's meet at 3:45 PM", plain.Body);

        // Words that only look like initials stay when they aren't the sender's.
        var ok = Parse("Message from Shannon Charles, Sounds good, OK, 3:45 PM.");
        Assert.Equal("Sounds good, OK", ok.Body);
        // A message that is only initials-like stays too.
        Assert.Equal("SC", Parse("Message from Shannon Charles, SC, 3:45 PM.").Body);
    }

    [Theory]
    [InlineData("Dec 7, 2026 3:45PM", true, true)]
    [InlineData("12/7/2026 at 3:45PM", true, true)]
    [InlineData("3:45 PM", false, true)]
    [InlineData("Today", true, false)]
    [InlineData("Yesterday 9:41 AM", true, true)]
    [InlineData("Monday", true, false)]
    [InlineData("Mon, Dec 7, 2026 3:45 PM", true, true)]
    public void Stamps(string s, bool date, bool clock)
    {
        Assert.NotNull(PhoneLinkUiParse.ParseStamp(s, Now, En, out var hasDate, out var hasClock));
        Assert.Equal((date, clock), (hasDate, hasClock));
    }

    [Theory]
    [InlineData("meet at 3:45 PM?")]
    [InlineData("Dec 7 is my birthday")]
    [InlineData("Shannon")]
    public void Not_stamps(string s) => Assert.Null(PhoneLinkUiParse.ParseStamp(s, Now, En, out _, out _));

    [Fact]
    public void Old_shapes_still_parse()
    {
        var a = Parse("Shannon Charles, Running 5 min late, 10:42 AM");
        Assert.Equal(("Running 5 min late", (bool?)false), (a.Body, a.FromMe));
        var b = Parse("Message from Shannon Charles: Ok. Received at 9:44 AM");
        Assert.Equal(("Ok", (bool?)false), (b.Body, b.FromMe));
        Assert.Equal(Now.Date.AddHours(9).AddMinutes(44), b.Time);
    }

    static int _key;
    static UiNode N(string type, string name = "", string cls = "", UiRect? at = null) =>
        new() { Key = _key++, Type = type, Name = name, ClassName = cls, Bounds = at ?? UiRect.Empty };

    [Fact]
    public void Bubble_body_comes_from_its_message_text_not_the_labels()
    {
        const string full = "Message from Shannon Charles, Are you coming tonight?, Dec 7, 2026 3:45PM. 12/7/2026 at 3:45PM., SC. Shannon Charles, 3:45PM.";
        var list = N("List", "Messages", "ListView", new UiRect(400, 80, 800, 600)).Add(
            N("ListItem", full, "ListViewItem", new UiRect(400, 100, 800, 80)).Add(
                N("Text", "SC", "TextBlock", new UiRect(410, 110, 30, 30)),
                N("Text", "Shannon Charles", "TextBlock", new UiRect(450, 105, 120, 16)),
                N("Text", "Are you coming tonight?", "TextBlock", new UiRect(450, 125, 200, 20)),
                N("Text", "3:45 PM", "TextBlock", new UiRect(450, 150, 60, 14))));
        var bubbles = PhoneLinkUiTree.ReadBubblesIn(list, "Shannon Charles", Now);
        var m = Assert.Single(bubbles);
        Assert.Equal("Are you coming tonight?", m.Body);
        Assert.Equal(false, m.FromMe);
        Assert.Equal(At345, m.Time);

        // Only the combined name (no Text children): parsed.
        var bare = N("List", "Messages", "ListView", new UiRect(400, 80, 800, 600)).Add(N("ListItem", full, "ListViewItem", new UiRect(400, 100, 800, 80)));
        Assert.Equal("Are you coming tonight?", Assert.Single(PhoneLinkUiTree.ReadBubblesIn(bare, "Shannon Charles", Now)).Body);
    }
}

public class MessagesIconGlyphTests
{
    [Xunit.Fact]
    public void Info_icon_glyph_after_text_is_removed_but_emoji_kept()
    {
        Xunit.Assert.Equal("See you soon 👍", Arctolite.Core.Apps.Messages.PhoneLinkUiParse.StripIcons("See you soon 👍 "));
        Xunit.Assert.Equal("Hi 👨‍👩‍👧", Arctolite.Core.Apps.Messages.PhoneLinkUiParse.StripIcons("Hi 👨‍👩‍👧￼"));
        Xunit.Assert.Equal("", Arctolite.Core.Apps.Messages.PhoneLinkUiParse.StripIcons(""));
    }
}
