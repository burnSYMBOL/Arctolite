using Arctolite.Core.Apps.Reminders;
using Xunit;

namespace Arctolite.Tests;

public class QuickWordsTests
{
    static readonly DateTime Now = new(2026, 12, 9, 10, 0, 0); // a Wednesday
    static QuickWordsResult P(string s) => QuickWords.Parse(s, Now, ["Shopping", "Work", "Shopping Extra"], true);

    [Fact] public void Tags() { var r = P("Buy paint #home #DIY tomorrow"); Assert.Equal(["home", "DIY"], r.Tags); Assert.Equal("Buy paint", r.Title); Assert.Equal(new DateTime(2026, 12, 10), r.Due); }
    [Fact] public void A_number_is_no_tag() => Assert.Empty(P("Ticket #42").Tags);
    [Theory] [InlineData("Milk /Shopping")] [InlineData("Milk in the shopping list")] public void Lists(string s) { var r = P(s); Assert.Equal("Shopping", r.List); Assert.Equal("Milk", r.Title); }
    [Fact] public void The_longest_list_wins() => Assert.Equal("Shopping Extra", P("Milk /Shopping Extra").List);
    [Fact] public void Early() { var r = P("Dentist friday at 3pm, remind me 30 minutes before"); Assert.Equal(30, r.Early); Assert.Equal(new DateTime(2026, 12, 11, 15, 0, 0), r.Due); Assert.Equal("Dentist", r.Title); }
    [Theory]
    [InlineData("Team lunch every first monday of the month", "FREQ=MONTHLY;BYDAY=1MO", 2027, 1, 4)]
    [InlineData("Bins every last friday", "FREQ=MONTHLY;BYDAY=-1FR", 2026, 12, 25)]
    [InlineData("Pay rent every month on the 15th", "FREQ=MONTHLY;BYMONTHDAY=15", 2026, 12, 15)]
    [InlineData("Pay rent on the 1st of every month", "FREQ=MONTHLY;BYMONTHDAY=1", 2027, 1, 1)]
    [InlineData("Invoices every last day of the month", "FREQ=MONTHLY;BYMONTHDAY=-1", 2026, 12, 31)]
    public void Months(string s, string rule, int y, int m, int d) { var r = P(s); Assert.Equal(rule, r.RRule); Assert.Equal(new DateTime(y, m, d), r.Due); Assert.DoesNotContain("every", r.Title); }
    [Fact] public void Month_with_a_time() => Assert.Equal(new DateTime(2026, 12, 15, 17, 0, 0), P("Pay rent every month on the 15th at 5pm").Due);
    [Fact] public void Hours() { var r = P("Stretch every 2 hours"); Assert.Equal("FREQ=HOURLY;INTERVAL=2", r.RRule); Assert.Equal(new DateTime(2026, 12, 9, 12, 0, 0), r.Due); Assert.True(r.HasTime); }
    [Fact] public void Evenings() { var r = P("Take the pill every evening"); Assert.Equal("FREQ=DAILY", r.RRule); Assert.Equal(new DateTime(2026, 12, 9, 18, 0, 0), r.Due); Assert.Equal("Take the pill", r.Title); }
    [Fact] public void Until() { var r = P("Water every day until 24 dec"); Assert.Equal("FREQ=DAILY;UNTIL=20261224", r.RRule); Assert.Equal("Water", r.Title); }
    [Fact] public void Times() => Assert.Equal("FREQ=DAILY;COUNT=10", P("Exercise every day for 10 times").RRule);
    [Fact] public void Plain_lines_are_as_before() { var r = P("Call mom tomorrow at 5pm every week !!"); Assert.Equal(("Call mom", "FREQ=WEEKLY", ReminderPriority.Medium), (r.Title, r.RRule, r.Base.Priority)); Assert.Equal(new DateTime(2026, 12, 10, 17, 0, 0), r.Due); }

    [Fact] public void An_ignored_daily_reminder_comes_again()
    {
        var r = new Reminder { Due = new DateTime(2026, 12, 7, 8, 0, 0), HasTime = true, RRule = "FREQ=DAILY" };
        Assert.Equal([new(2026, 12, 10, 8, 0, 0), new(2026, 12, 11, 8, 0, 0)], ReminderLogic.Again(r, Now, 2));
        var d = new Reminder { Due = new DateTime(2026, 12, 8), RRule = "FREQ=DAILY" }; Assert.Equal(new DateTime(2026, 12, 9), ReminderLogic.Again(d, Now, 1, TimeSpan.FromHours(11)).First()); Assert.Equal(new DateTime(2026, 12, 10), ReminderLogic.Again(d, Now, 1, TimeSpan.FromHours(9)).First());
        r.RRule = "FREQ=DAILY;COUNT=2"; Assert.Empty(ReminderLogic.Again(r, Now, 3)); r.RRule = null; Assert.Empty(ReminderLogic.Again(r, Now, 3));
    }
    [Fact] public void Smart_rules()
    {
        var r = new Reminder { Title = "Paint", Tags = ["Home"], Flagged = true, Due = Now.Date.AddDays(2), ListId = "a" };
        Assert.True(new SmartRules { Tags = { "home" }, Due = DueRule.NextDays, Days = 3 }.Shows(r, Now)); Assert.False(new SmartRules { Tags = { "home", "x" } }.Shows(r, Now)); Assert.True(new SmartRules { Tags = { "home", "x" }, AnyTag = true }.Shows(r, Now)); Assert.True(new SmartRules { AnyOf = true, Lists = { "b" }, Flagged = true }.Shows(r, Now)); Assert.False(new SmartRules().Shows(r, Now));
    }
}
