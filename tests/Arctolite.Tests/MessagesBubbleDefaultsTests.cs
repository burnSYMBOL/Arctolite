using Arctolite.Core.Apps.Messages;
using Xunit;

namespace Arctolite.Tests;

public class MessagesBubbleDefaultsTests
{
    [Fact]
    public void DefaultsAreBlueReceivedGreySent()
    {
        Assert.Equal(ReceivedBubbleColour.Blue, BubbleDefaults.Received);
        Assert.Equal(SentBubbleColour.Grey, BubbleDefaults.Sent);
    }

    [Fact]
    public void The38DefaultMovesToBlueAndGrey() =>
        Assert.Equal((SentBubbleColour.Grey, ReceivedBubbleColour.Blue), BubbleDefaults.Migrate(SentBubbleColour.Automatic, ReceivedBubbleColour.Accent));

    [Fact]
    public void AnAccentSentChoiceStays() =>
        Assert.Equal((SentBubbleColour.Accent, ReceivedBubbleColour.Blue), BubbleDefaults.Migrate(SentBubbleColour.Accent, ReceivedBubbleColour.Accent));

    [Theory]
    [InlineData(SentBubbleColour.Automatic, ReceivedBubbleColour.Grey)]
    [InlineData(SentBubbleColour.Accent, ReceivedBubbleColour.Grey)]
    [InlineData(SentBubbleColour.Grey, ReceivedBubbleColour.Blue)]
    public void NonDefaultReceivedChoicesStay(SentBubbleColour sent, ReceivedBubbleColour received) =>
        Assert.Equal((sent, received), BubbleDefaults.Migrate(sent, received));

    [Theory]
    [InlineData(SentBubbleColour.Grey, SentFill.Grey)]
    [InlineData(SentBubbleColour.Blue, SentFill.Blue)]
    [InlineData(SentBubbleColour.Green, SentFill.Green)]
    [InlineData(SentBubbleColour.Accent, SentFill.Accent)]
    [InlineData(SentBubbleColour.Custom, SentFill.Custom)]
    public void FixedSentChoicesIgnoreTheService(SentBubbleColour setting, SentFill want) =>
        Assert.Equal(want, BubbleStyle.Fill(MessageService.Sms, MessageService.IMessage, PhoneKind.IPhone, setting));

    [Fact]
    public void IPhoneBlueTakesWhiteText() => Assert.True(BubbleStyle.WhiteTextOn(new Rgb(0x0A, 0x84, 0xFF)) && BubbleStyle.WhiteTextOn(new Rgb(0x00, 0x7A, 0xFF)));
}
