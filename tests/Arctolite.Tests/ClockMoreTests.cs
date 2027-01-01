using Arctolite.Core.Apps.Clock;
using Xunit;

namespace Arctolite.Tests;

public class ClockMoreTests
{
    [Theory]
    [InlineData("1h 20m", 4800, "")] [InlineData("90 s", 90, "")] [InlineData("12:30", 750, "")] [InlineData("1:30:00", 5400, "")] [InlineData("25", 1500, "")]
    [InlineData("tea 4 min", 240, "tea")] [InlineData("half an hour nap", 1800, "nap")] [InlineData("1,5 hours", 5400, "")] [InlineData("Pasta for 9 minutes and 30 seconds", 570, "Pasta")] [InlineData("10 pizza", 600, "pizza")] [InlineData("1h30m", 5400, "")]
    public void Durations(string text, double seconds, string name) => Assert.Equal((seconds, name), ClockWords.Duration(text));
    [Theory] [InlineData("")] [InlineData("tea")] [InlineData("0 min")] [InlineData("999 hours")] public void NoDuration(string text) => Assert.Null(ClockWords.Duration(text));

    [Fact]
    public void Intervals()
    {
        var p = IntervalPlan.Usual()[0]; Assert.Equal(8, p.All().Count); Assert.Equal((4 * 25 + 3 * 5 + 15) * 60, p.Total); var t = new DateTime(2026, 1, 5, 8, 0, 0, DateTimeKind.Utc); p.Start(t);
        Assert.Equal((1, 240.0), p.Now(t.AddMinutes(26))); p.Pause(t.AddMinutes(26)); Assert.Equal((1, 240.0), p.Now(t.AddHours(5))); p.Start(t.AddHours(5)); Assert.Equal(2, p.Now(t.AddHours(5).AddMinutes(5)).Index);
        p.Skip(true, t.AddHours(5)); Assert.Equal((2, 1500.0), p.Now(t.AddHours(5))); p.Skip(false, t.AddHours(5)); Assert.Equal(1, p.Now(t.AddHours(5)).Index); p.Skip(false, t.AddHours(5).AddMinutes(2)); Assert.Equal((1, 300.0), p.Now(t.AddHours(5).AddMinutes(2)));
        Assert.Equal(-1, p.Now(t.AddDays(1)).Index); Assert.Equal(15, IntervalPlan.Usual()[1].All().Count); // the last rest is left out
    }

    [Fact]
    public void SkippedOnce()
    {
        var a = new Alarm { Hour = 7, Days = 127 }; var now = new DateTime(2026, 1, 5, 8, 0, 0); a.Skip = a.Next(now); Assert.Equal(new DateTime(2026, 1, 7, 7, 0, 0), a.Next(now)); Assert.DoesNotContain(a.Skip!.Value, a.Upcoming(now, now.AddDays(5))); a.Days = 2; a.Skip = a.Next(now); Assert.Equal(new DateTime(2026, 1, 19, 7, 0, 0), a.Next(now));
    }

    [Fact]
    public void Bedtime()
    {
        var s = new SleepPlan { On = true }; var now = new DateTime(2026, 1, 5, 20, 0, 0); Assert.Equal(8, s.Length.TotalHours); Assert.Equal(new DateTime(2026, 1, 5, 22, 30, 0), s.Bedtimes(now, 3).First()); s.Wake.Days = 1 << (int)DayOfWeek.Saturday; Assert.Equal(new DateTime(2026, 1, 9, 22, 30, 0), Assert.Single(s.Bedtimes(now, 1)));
        s.Bed = 60; Assert.Equal(6, s.Length.TotalHours); Assert.Equal(new DateTime(2026, 1, 10, 0, 30, 0), Assert.Single(s.Bedtimes(now, 1)));
    }

    [Fact]
    public void Laps()
    {
        var s = new StopwatchState { AccumulatedSeconds = 10, LapMarks = [4, 7.5] }; var csv = ClockWords.LapsCsv(s, DateTime.UtcNow).Split("\r\n"); Assert.Equal("2,00:03.50,00:07.50,3.50,7.50", csv[2]); Assert.Equal("3,00:02.50,00:10.00,2.50,10.00", csv[3]); Assert.Contains("Lap 3  00:02.50", ClockWords.LapsText(s, DateTime.UtcNow));
    }
}
