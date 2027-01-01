using Arctolite.Core.Apps.Mail;
using Xunit;

namespace Arctolite.Tests;

public class MailRulesTests
{
    static readonly DateTime Now = new(2026, 12, 9, 10, 20, 0);
    static MailHeader H(string from = "anna@example.com", string subject = "Boat trip to the island", bool files = false) => new() { AccountId = "a", FromName = "Anna Bell", FromAddress = from, To = "Me", ToAddresses = "me@example.com, team@example.com", Subject = subject, Preview = "Shall we go on Friday?", HasAttachments = files, Date = new DateTimeOffset(Now.AddDays(-3)) };

    [Theory]
    [InlineData("boat friday", true)] [InlineData("\"boat trip\"", true)] [InlineData("\"trip boat\"", false)] [InlineData("from:anna", true)] [InlineData("from:ben", false)] [InlineData("to:team@", true)] [InlineData("subject:friday", false)]
    [InlineData("has:file", false)] [InlineData("-has:file", true)] [InlineData("is:unread", true)] [InlineData("is:read", false)] [InlineData("-island", false)] [InlineData("after:2026-12-05", true)] [InlineData("before:2026-12-05", false)] [InlineData("on:2026-12-06", true)] [InlineData("after:week boat", true)] [InlineData("http://x", false)] [InlineData("", true)]
    public void Searching(string text, bool found) => Assert.Equal(found, MailQuery.Parse(text, Now).Match(H()));

    [Fact]
    public void Rules()
    {
        MailRule R(bool all, params (MailRulePart, string)[] c) => new() { All = all, Conditions = c.Select(x => new MailRule.Condition { Part = x.Item1, Text = x.Item2 }).ToList(), MoveTo = "X" };
        Assert.True(R(true, (MailRulePart.From, "ANNA"), (MailRulePart.Subject, "boat")).Match(H())); Assert.False(R(true, (MailRulePart.From, "anna"), (MailRulePart.Subject, "car")).Match(H())); Assert.True(R(false, (MailRulePart.From, "anna"), (MailRulePart.Subject, "car")).Match(H()));
        Assert.True(R(true, (MailRulePart.To, "team@example.com")).Match(H())); Assert.False(R(true).Match(H())); Assert.False(R(true, (MailRulePart.From, " ")).Match(H())); var r = R(true, (MailRulePart.From, "anna")); r.On = false; Assert.False(r.Match(H())); r.On = true; r.AccountId = "b"; Assert.False(r.Match(H())); Assert.True(new MailRule { OnlyWithFiles = true, Flag = true }.Match(H(files: true)));
    }

    [Fact]
    public void Unsubscribe()
    {
        var u = MailUnsubscribe.Parse("<mailto:leave@list.example?subject=stop>, <https://list.example/u/1>", "List-Unsubscribe=One-Click")!; Assert.Equal("https://list.example/u/1", u.Web); Assert.True(u.OneClick); Assert.StartsWith("mailto:leave@", u.Mailto);
        Assert.Null(MailUnsubscribe.Parse("<http://list.example/u>, <https://127.0.0.1/x>, <https://localhost/x>, <https://printer.local/x>, <javascript:alert(1)>", null)); Assert.Null(MailUnsubscribe.Parse(null, null)); Assert.False(MailUnsubscribe.Parse("<https://list.example/u>", null)!.OneClick);
    }

    [Fact]
    public void Times()
    {
        var o = MailTimes.Options(Now); Assert.All(o, x => Assert.True(x.At > Now)); Assert.Contains(o, x => x.Name == "This evening" && x.At == Now.Date.AddHours(18)); Assert.Contains(o, x => x.Name == "This weekend" && x.At.DayOfWeek == DayOfWeek.Saturday); Assert.Contains(o, x => x.Name == "Next week" && x.At == new DateTime(2026, 12, 14, 8, 0, 0));
        Assert.DoesNotContain(MailTimes.Options(new DateTime(2026, 12, 9, 22, 0, 0)), x => x.Name == "This evening"); for (int d = 0; d < 7; d++) Assert.All(MailTimes.Options(Now.AddDays(d)), x => Assert.True(x.At > Now.AddDays(d))); Assert.True(MailTimes.SpeaksOfFiles("The plan is attached.")); Assert.False(MailTimes.SpeaksOfFiles("I like it."));
    }
}
