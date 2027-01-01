using Arctolite.Core.Apps.Calendar;
using Arctolite.Core.Apps.Clock;
using Arctolite.Core.Apps.Reminders;

namespace Arctolite.Tests;

public class RecurrenceTests
{
    static List<DateTime> Run(string rule, DateTime start, DateTime end) =>
        RecurrenceRule.Parse(rule)!.Expand(start, end).ToList();

    [Fact]
    public void Weekly_on_several_days_with_count()
    {
        var r = Run("FREQ=WEEKLY;BYDAY=MO,WE,FR;COUNT=5", new DateTime(2026, 12, 7, 9, 0, 0), new DateTime(2027, 12, 31));
        Assert.Equal(new[] { 7, 9, 11, 14, 16 }, r.Select(d => d.Day));
        Assert.All(r, d => Assert.Equal(9, d.Hour));
    }

    [Fact]
    public void Monthly_last_friday_and_second_tuesday()
    {
        var r = Run("FREQ=MONTHLY;BYDAY=-1FR;COUNT=3", new DateTime(2026, 1, 30, 18, 0, 0), new DateTime(2030, 1, 1));
        Assert.Equal(new[] { new DateTime(2026, 1, 30, 18, 0, 0), new DateTime(2026, 2, 27, 18, 0, 0), new DateTime(2026, 3, 27, 18, 0, 0) }, r);
        var t = Run("FREQ=MONTHLY;BYDAY=2TU;COUNT=2", new DateTime(2026, 12, 8), new DateTime(2030, 1, 1));
        Assert.Equal(new[] { new DateTime(2026, 12, 8), new DateTime(2027, 1, 12) }, t);
    }

    [Fact]
    public void Monthly_on_31st_skips_short_months()
    {
        var r = Run("FREQ=MONTHLY;COUNT=4", new DateTime(2026, 1, 31), new DateTime(2030, 1, 1));
        Assert.Equal(new[] { 1, 3, 5, 7 }, r.Select(d => d.Month));
    }

    [Fact]
    public void Yearly_thanksgiving_and_until()
    {
        var r = Run("FREQ=YEARLY;BYMONTH=11;BYDAY=4TH;UNTIL=20281231T000000Z", new DateTime(2026, 11, 26), new DateTime(2035, 1, 1));
        Assert.Equal(new[] { new DateTime(2026, 11, 26), new DateTime(2027, 11, 25), new DateTime(2028, 11, 23) }, r);
    }

    [Fact]
    public void Last_weekday_of_month_with_setpos()
    {
        var r = Run("FREQ=MONTHLY;BYDAY=MO,TU,WE,TH,FR;BYSETPOS=-1;COUNT=3", new DateTime(2026, 1, 30), new DateTime(2030, 1, 1));
        Assert.Equal(new[] { new DateTime(2026, 1, 30), new DateTime(2026, 2, 27), new DateTime(2026, 3, 31) }, r);
    }

    [Fact]
    public void Every_other_week_interval_and_skip_ahead_agree()
    {
        var rule = RecurrenceRule.Parse("FREQ=WEEKLY;INTERVAL=2;BYDAY=TU")!;
        var start = new DateTime(2020, 1, 7, 10, 0, 0);
        var all = rule.Expand(start, new DateTime(2027, 1, 1)).Where(d => d >= new DateTime(2026, 11, 1)).ToList();
        var fast = rule.Expand(start, new DateTime(2027, 1, 1), null, new DateTime(2026, 11, 1)).Where(d => d >= new DateTime(2026, 11, 1)).ToList();
        Assert.Equal(all, fast);
        Assert.All(all, d => Assert.Equal(0, (d - start).Days % 14));
    }

    [Fact]
    public void Round_trip_and_description()
    {
        var r = RecurrenceRule.Parse("RRULE:FREQ=WEEKLY;INTERVAL=2;BYDAY=MO,WE;COUNT=10")!;
        Assert.Equal("FREQ=WEEKLY;INTERVAL=2;BYDAY=MO,WE;COUNT=10", r.ToString());
        Assert.Equal("Every 2 weeks on Monday and Wednesday, 10 times", r.Describe(DateTime.Today));
        Assert.Equal("Every weekday", RecurrenceRule.Parse("FREQ=WEEKLY;BYDAY=MO,TU,WE,TH,FR")!.Describe(DateTime.Today));
        Assert.Null(RecurrenceRule.Parse("BYDAY=MO"));
    }

    [Fact]
    public void Impossible_rule_ends()
    {
        var r = Run("FREQ=YEARLY;BYMONTH=2;BYMONTHDAY=30", new DateTime(2026, 1, 1), new DateTime(9000, 1, 1));
        Assert.Single(r); // only DTSTART itself
    }
}

public class IcsTests
{
    const string Sample = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nX-WR-CALNAME:Work\r\nX-APPLE-CALENDAR-COLOR:#34C759FF\r\n" +
        "BEGIN:VTIMEZONE\r\nTZID:Custom Zone\r\nBEGIN:STANDARD\r\nDTSTART:16011028T030000\r\nRRULE:FREQ=YEARLY;BYMONTH=10;BYDAY=-1SU\r\nTZOFFSETFROM:+0200\r\nTZOFFSETTO:+0100\r\nEND:STANDARD\r\n" +
        "BEGIN:DAYLIGHT\r\nDTSTART:16010325T020000\r\nRRULE:FREQ=YEARLY;BYMONTH=3;BYDAY=-1SU\r\nTZOFFSETFROM:+0100\r\nTZOFFSETTO:+0200\r\nEND:DAYLIGHT\r\nEND:VTIMEZONE\r\n" +
        "BEGIN:VEVENT\r\nUID:standup@x\r\nSUMMARY:Stand-up\\, daily\r\nDESCRIPTION:Line one\\nLine two with a very long text that is folded across\r\n  two lines\r\n" +
        "DTSTART;TZID=America/New_York:20261201T093000\r\nDURATION:PT15M\r\nRRULE:FREQ=DAILY;COUNT=5\r\nEXDATE;TZID=America/New_York:20261203T093000\r\n" +
        "BEGIN:VALARM\r\nACTION:DISPLAY\r\nTRIGGER:-PT10M\r\nEND:VALARM\r\nEND:VEVENT\r\n" +
        "BEGIN:VEVENT\r\nUID:standup@x\r\nRECURRENCE-ID;TZID=America/New_York:20261204T093000\r\nSUMMARY:Stand-up (moved)\r\nDTSTART;TZID=America/New_York:20261204T110000\r\nDTEND;TZID=America/New_York:20261204T111500\r\nEND:VEVENT\r\n" +
        "BEGIN:VEVENT\r\nUID:standup@x\r\nRECURRENCE-ID;TZID=America/New_York:20261205T093000\r\nSTATUS:CANCELLED\r\nDTSTART;TZID=America/New_York:20261205T093000\r\nEND:VEVENT\r\n" +
        "BEGIN:VEVENT\r\nUID:holiday@x\r\nSUMMARY:Holiday\r\nDTSTART;VALUE=DATE:20261225\r\nDTEND;VALUE=DATE:20261227\r\nEND:VEVENT\r\n" +
        "BEGIN:VEVENT\r\nUID:custom@x\r\nSUMMARY:Custom zone\r\nDTSTART;TZID=Custom Zone:20260701T120000\r\nDTEND;TZID=Custom Zone:20260701T130000\r\nEND:VEVENT\r\n" +
        "BEGIN:VEVENT\r\nUID:utc@x\r\nSUMMARY:UTC\r\nDTSTART:20260115T120000Z\r\nDTEND:20260115T130000Z\r\nEND:VEVENT\r\n" +
        "BEGIN:VTODO\r\nUID:todo1\r\nSUMMARY:Buy milk\r\nDUE;VALUE=DATE:20261210\r\nPRIORITY:1\r\nSTATUS:NEEDS-ACTION\r\nEND:VTODO\r\n" +
        "END:VCALENDAR\r\n";

    static readonly TimeZoneInfo NewYork = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
    static readonly TimeZoneInfo Berlin = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");

    [Fact]
    public void Reads_calendar_properties_text_and_todos()
    {
        var cal = IcsParser.Parse(Sample, NewYork);
        Assert.Equal("Work", cal.Name);
        Assert.Equal("#34C759", cal.Color);
        var master = cal.Events.Single(e => e.Uid == "standup@x" && e.RecurrenceId is null);
        Assert.Equal("Stand-up, daily", master.Title);
        Assert.Equal("Line one\nLine two with a very long text that is folded across two lines", master.Notes);
        Assert.Equal(TimeSpan.FromMinutes(15), master.Duration);
        Assert.Equal(new[] { 10 }, master.Alerts);
        var todo = Assert.Single(cal.Todos);
        Assert.Equal("Buy milk", todo.Title);
        Assert.Equal(new DateTime(2026, 12, 10), todo.Due);
        Assert.False(todo.DueHasTime);
        Assert.Equal(1, todo.Priority);
    }

    [Fact]
    public void Expands_with_exdate_override_and_cancellation_in_another_zone()
    {
        var cal = IcsParser.Parse(Sample, NewYork);
        var occ = EventExpander.Expand(cal.Events.Where(e => e.Uid == "standup@x"), new DateTime(2026, 11, 30), new DateTime(2026, 12, 10), Berlin);
        // 1st, 2nd, (3rd left out), 4th moved to 11:00, (5th cancelled).
        Assert.Equal(3, occ.Count);
        Assert.Equal(new DateTime(2026, 12, 1, 15, 30, 0), occ[0].Start); // 9:30 New York = 15:30 Berlin
        Assert.Equal(new DateTime(2026, 12, 2, 15, 30, 0), occ[1].Start);
        Assert.Equal("Stand-up (moved)", occ[2].Event.Title);
        Assert.Equal(new DateTime(2026, 12, 4, 17, 0, 0), occ[2].Start);
    }

    [Fact]
    public void All_day_custom_zone_and_utc()
    {
        var cal = IcsParser.Parse(Sample, NewYork);
        var holiday = cal.Events.Single(e => e.Uid == "holiday@x");
        Assert.True(holiday.AllDay);
        var occ = EventExpander.Expand(new[] { holiday }, new DateTime(2026, 12, 26), new DateTime(2026, 12, 27), Berlin);
        Assert.Single(occ);
        Assert.True(occ[0].OnDay(new DateTime(2026, 12, 26)));
        Assert.False(occ[0].OnDay(new DateTime(2026, 12, 27)));

        var custom = cal.Events.Single(e => e.Uid == "custom@x");
        var c = EventExpander.Expand(new[] { custom }, new DateTime(2026, 7, 1), new DateTime(2026, 7, 2), TimeZoneInfo.Utc).Single();
        Assert.Equal(new DateTime(2026, 7, 1, 10, 0, 0), c.Start); // summer: +02:00

        var utc = cal.Events.Single(e => e.Uid == "utc@x");
        var u = EventExpander.Expand(new[] { utc }, new DateTime(2026, 1, 15), new DateTime(2026, 1, 16), NewYork).Single();
        Assert.Equal(new DateTime(2026, 1, 15, 7, 0, 0), u.Start);
    }

    [Fact]
    public void Dst_keeps_wall_clock_time()
    {
        var e = new CalEvent { Start = new DateTime(2026, 3, 1, 9, 0, 0), End = new DateTime(2026, 3, 1, 10, 0, 0), TimeZone = "America/New_York", RRule = "FREQ=WEEKLY" };
        var occ = EventExpander.Expand(new[] { e }, new DateTime(2026, 3, 1), new DateTime(2026, 3, 20), NewYork);
        Assert.All(occ, o => Assert.Equal(9, o.Start.Hour));
        var inUtc = EventExpander.Expand(new[] { e }, new DateTime(2026, 3, 1), new DateTime(2026, 3, 20), TimeZoneInfo.Utc);
        Assert.Equal(14, inUtc[0].Start.Hour); // EST
        Assert.Equal(13, inUtc[2].Start.Hour); // EDT after 8 March
    }

    [Fact]
    public void Windows_and_prefixed_zone_names_resolve()
    {
        Assert.NotNull(TimeZoneMap.Find("Eastern Standard Time"));
        Assert.NotNull(TimeZoneMap.Find("/mozilla.org/20050126_1/Europe/Berlin"));
        Assert.NotNull(TimeZoneMap.Find("(UTC-05:00) Eastern Time (US & Canada)"));
        Assert.Same(TimeZoneInfo.Utc, TimeZoneMap.Find("UTC"));
        Assert.Null(TimeZoneMap.Find("Nowhere/Special"));
    }

    [Fact]
    public void Writer_round_trips()
    {
        var e = new CalEvent
        {
            Uid = "rt@x", Title = "Lunch; with, friends", Location = "Café", Notes = "Line 1\nLine 2", AllDay = false,
            Start = new DateTime(2026, 12, 4, 12, 0, 0), End = new DateTime(2026, 12, 4, 13, 30, 0), TimeZone = "Europe/Berlin",
            RRule = "FREQ=WEEKLY;COUNT=3", Alerts = { 15, 0 }, ExDates = { new DateTime(2026, 12, 11, 12, 0, 0) },
        };
        var text = IcsWriter.Write(new[] { e }, "Mine", "#FF9500");
        Assert.All(text.Split("\r\n"), l => Assert.True(System.Text.Encoding.UTF8.GetByteCount(l) <= 75));
        var back = IcsParser.Parse(text).Events.Single();
        Assert.Equal(e.Title, back.Title);
        Assert.Equal(e.Notes, back.Notes);
        Assert.Equal(e.Start, back.Start);
        Assert.Equal(e.End, back.End);
        Assert.Equal(e.RRule, back.RRule);
        Assert.Equal(e.ExDates, back.ExDates);
        Assert.Equal(new[] { 15, 0 }, back.Alerts);
        Assert.Equal(2, EventExpander.Expand(new[] { back }, new DateTime(2026, 12, 1), new DateTime(2027, 1, 1), Berlin).Count);
    }

    [Fact]
    public void Survives_garbage()
    {
        var cal = IcsParser.Parse("BEGIN:VCALENDAR\nnonsense\nBEGIN:VEVENT\nSUMMARY:No start\nEND:VEVENT\nBEGIN:VEVENT\nDTSTART:20260101\nSUMMARY:Ok\n");
        Assert.Single(cal.Events);
        Assert.True(cal.Events[0].AllDay);
    }
}

public class QuickAddTests
{
    // Friday 4 December 2026, 10:00.
    static readonly DateTime Now = new(2026, 12, 4, 10, 0, 0);

    [Fact]
    public void Call_mom_tomorrow_at_5pm_every_week()
    {
        var r = QuickAddParser.Parse("Call mom tomorrow at 5pm every week", Now);
        Assert.Equal("Call mom", r.Title);
        Assert.Equal(new DateTime(2026, 12, 5, 17, 0, 0), r.Due);
        Assert.True(r.HasTime);
        Assert.Equal("FREQ=WEEKLY", r.RRule);
    }

    [Theory]
    [InlineData("Pay rent on the 1st", "Pay rent on the 1st", null, false)]
    [InlineData("Dentist next monday at 9:30", "Dentist", "2026-12-07 09:30", true)]
    [InlineData("Submit report friday", "Submit report", "2026-12-11 00:00", false)]
    [InlineData("Water plants in 3 days", "Water plants", "2026-12-07 00:00", false)]
    [InlineData("Check oven in 20 minutes", "Check oven", "2026-12-04 10:20", true)]
    [InlineData("Party dec 31 at 8pm", "Party", "2026-12-31 20:00", true)]
    [InlineData("Taxes 15 april", "Taxes", "2027-04-15 00:00", false)]
    [InlineData("Book flights 2027-01-20 17:45", "Book flights", "2027-01-20 17:45", true)]
    [InlineData("Lunch at noon", "Lunch", "2026-12-04 12:00", true)]
    [InlineData("Read tonight", "Read", "2026-12-04 20:00", true)]
    [InlineData("Run at 7", "Run", "2026-12-04 19:00", true)]
    [InlineData("Coffee 9am", "Coffee", "2026-12-05 09:00", true)]
    [InlineData("I sat down", "I sat down", null, false)]
    public void Dates_and_times(string text, string title, string? due, bool hasTime)
    {
        var r = QuickAddParser.Parse(text, Now, dayFirst: true);
        Assert.Equal(title, r.Title);
        Assert.Equal(due is null ? null : DateTime.Parse(due, System.Globalization.CultureInfo.InvariantCulture), r.Due);
        Assert.Equal(hasTime, r.HasTime);
    }

    [Theory]
    [InlineData("Gym every monday and thursday", "FREQ=WEEKLY;BYDAY=MO,TH", "2026-12-07")]
    [InlineData("Standup every weekday at 9", "FREQ=WEEKLY;BYDAY=MO,TU,WE,TH,FR", "2026-12-04")]
    [InlineData("Backup every 2 weeks", "FREQ=WEEKLY;INTERVAL=2", "2026-12-04")]
    [InlineData("Bins every other week", "FREQ=WEEKLY;INTERVAL=2", "2026-12-04")]
    [InlineData("Vitamins daily", "FREQ=DAILY", "2026-12-04")]
    [InlineData("Invoice monthly", "FREQ=MONTHLY", "2026-12-04")]
    public void Repeats(string text, string rrule, string date)
    {
        var r = QuickAddParser.Parse(text, Now);
        Assert.Equal(rrule, r.RRule);
        Assert.Equal(DateTime.Parse(date, System.Globalization.CultureInfo.InvariantCulture), r.Due!.Value.Date);
    }

    [Fact]
    public void Priority_and_flag()
    {
        var r = QuickAddParser.Parse("Fix the leak !!! flagged", Now);
        Assert.Equal("Fix the leak", r.Title);
        Assert.Equal(ReminderPriority.High, r.Priority);
        Assert.True(r.Flagged);
        Assert.Null(r.Due);
        Assert.Equal(ReminderPriority.Medium, QuickAddParser.Parse("Email Bob !!", Now).Priority);
    }

    [Fact]
    public void Slash_dates_follow_culture_order()
    {
        Assert.Equal(new DateTime(2027, 2, 3), QuickAddParser.Parse("x 3/2", Now, dayFirst: true).Due);
        Assert.Equal(new DateTime(2027, 3, 2), QuickAddParser.Parse("x 3/2", Now, dayFirst: false).Due);
        Assert.Equal(new DateTime(2026, 12, 25), QuickAddParser.Parse("x 25/12", Now, dayFirst: false).Due);
    }
}

public class ReminderLogicTests
{
    [Fact]
    public void Completing_a_repeat_moves_it_on()
    {
        var now = new DateTime(2026, 12, 4, 10, 0, 0);
        var r = new Reminder { Title = "Bins", Due = new DateTime(2026, 12, 4, 8, 0, 0), HasTime = true, RRule = "FREQ=WEEKLY" };
        Assert.True(ReminderLogic.Complete(r, now));
        Assert.False(r.Completed);
        Assert.Equal(new DateTime(2026, 12, 11, 8, 0, 0), r.Due);

        // Long overdue: skips to the first date from now on.
        var old = new Reminder { Due = new DateTime(2026, 11, 1), RRule = "FREQ=DAILY" };
        ReminderLogic.Complete(old, now);
        Assert.Equal(new DateTime(2026, 12, 4), old.Due);

        var once = new Reminder { Due = now };
        Assert.False(ReminderLogic.Complete(once, now));
        Assert.True(once.Completed);

        var ended = new Reminder { Due = new DateTime(2026, 12, 4), RRule = "FREQ=DAILY;COUNT=1" };
        ReminderLogic.Complete(ended, now);
        Assert.True(ended.Completed);
    }

    [Fact]
    public void An_invitation_reads_back_as_it_was_written()
    {
        var people = new[] { new Invitee { Name = "Kim Lee", Email = "kim@example.com", Status = "accepted" }, new Invitee { Email = "bo@example.com", Optional = true } };
        var e = new CalEvent { Title = "Plan; talk", Start = new(2031, 3, 12, 15, 0, 0), End = new(2031, 3, 12, 16, 0, 0), TimeZone = "Europe/Oslo", Alerts = [15], Notes = "Bring tea", Travel = 20, Sequence = 2 };
        var ics = IcsWriter.Request(e, "me@example.com", "Me", people); var one = ics.Replace("\r\n ", ""); var back = IcsParser.Parse(ics);
        Assert.Equal("REQUEST", back.Method); Assert.Contains("DTSTART:20310312T140000Z", one); Assert.Contains("RSVP=TRUE", one); Assert.Contains("ORGANIZER;CN=\"Me\":mailto:me@example.com", one); Assert.DoesNotContain("VALARM", one); Assert.DoesNotContain("TRAVEL", one); Assert.DoesNotContain("PARTSTAT=ACCEPTED", one); Assert.Equal(1, one.Split("BEGIN:VEVENT").Length - 1); Assert.Equal(1, one.Split("END:VCALENDAR").Length - 1);
        var ev = Assert.Single(back.Events); Assert.Equal(("Plan; talk", "Bring tea", 2, 2), (ev.Title, ev.Notes, ev.Sequence, ev.Invitees!.Count)); Assert.True(ev.Invitees[1].Optional); Assert.Equal(15, e.Alerts[0]);
        // A series keeps its clock time, and carries the zone's own rules.
        e.RRule = "FREQ=WEEKLY"; one = IcsWriter.Request(e, null, null, people).Replace("\r\n ", ""); Assert.Contains("DTSTART;TZID=Europe/Oslo:20310312T150000", one); Assert.Contains("BEGIN:DAYLIGHT\r\nDTSTART:19700329T020000\r\nRRULE:FREQ=YEARLY;BYMONTH=3;BYDAY=-1SU\r\nTZOFFSETFROM:+0100\r\nTZOFFSETTO:+0200", one); Assert.Contains("BYMONTH=10;BYDAY=-1SU", one); Assert.DoesNotContain("ORGANIZER", one);
        e.TimeZone = "America/New_York"; one = IcsWriter.Request(e, null, null, people); Assert.Contains("DTSTART:19700308T020000\r\nRRULE:FREQ=YEARLY;BYMONTH=3;BYDAY=2SU\r\nTZOFFSETFROM:-0500\r\nTZOFFSETTO:-0400", one); e.TimeZone = "Asia/Tokyo"; Assert.Contains("TZOFFSETTO:+0900", IcsWriter.Request(e, null, null, people)); e.AllDay = true; Assert.DoesNotContain("VTIMEZONE", IcsWriter.Request(e, null, null, people));
    }

    [Fact]
    public void A_repeat_can_count_from_when_it_was_done()
    {
        var now = new DateTime(2026, 12, 4, 10, 0, 0);
        var late = new Reminder { Due = new DateTime(2026, 12, 1, 18, 0, 0), HasTime = true, RRule = "FREQ=DAILY;INTERVAL=5", FromDone = true };
        Assert.True(ReminderLogic.Complete(late, now)); Assert.Equal(new DateTime(2026, 12, 9, 18, 0, 0), late.Due);
        var early = new Reminder { Due = new DateTime(2026, 12, 20), RRule = "FREQ=WEEKLY", FromDone = true };
        ReminderLogic.Complete(early, now); Assert.Equal(new DateTime(2026, 12, 11), early.Due);
        var hours = new Reminder { Due = new DateTime(2026, 12, 4, 7, 0, 0), HasTime = true, RRule = "FREQ=HOURLY;INTERVAL=3", FromDone = true };
        ReminderLogic.Complete(hours, now); Assert.Equal(new DateTime(2026, 12, 4, 13, 0, 0), hours.Due);
        var usual = new Reminder { Due = new DateTime(2026, 12, 1, 18, 0, 0), HasTime = true, RRule = "FREQ=DAILY;INTERVAL=5" };
        ReminderLogic.Complete(usual, now); Assert.Equal(new DateTime(2026, 12, 6, 18, 0, 0), usual.Due);
    }

    [Fact]
    public void Smart_lists()
    {
        var now = new DateTime(2026, 12, 4, 10, 0, 0);
        var overdue = new Reminder { Due = new DateTime(2026, 12, 1) };
        var later = new Reminder { Due = new DateTime(2026, 12, 9), Flagged = true };
        var none = new Reminder();
        Assert.True(ReminderLogic.InSmartList(overdue, SmartList.Today, now));
        Assert.False(ReminderLogic.InSmartList(later, SmartList.Today, now));
        Assert.True(ReminderLogic.InSmartList(later, SmartList.Flagged, now));
        Assert.False(ReminderLogic.InSmartList(none, SmartList.Scheduled, now));
        Assert.True(ReminderLogic.InSmartList(none, SmartList.All, now));
        Assert.True(overdue.IsOverdue(now));
    }
}

public class ClockTests
{
    [Fact]
    public void Alarm_next_and_repeat_days()
    {
        var fri = new DateTime(2026, 12, 4, 10, 0, 0);
        var a = new Alarm { Hour = 7, Minute = 30 };
        Assert.Equal(new DateTime(2026, 12, 5, 7, 30, 0), a.Next(fri));
        a.Days = 0b0111110; // weekdays
        Assert.Equal(new DateTime(2026, 12, 7, 7, 30, 0), a.Next(fri));
        Assert.Equal("Weekdays", Alarm.DaysText(a.Days));
        Assert.Equal(5, a.Upcoming(fri, fri.AddDays(7)).Count());
        a.Enabled = false;
        Assert.Null(a.Next(fri));

        // A one-time alarm rings once: after its day it has no next time.
        var once = new Alarm { Hour = 7, Minute = 30, OnceFor = new DateTime(2026, 12, 5, 7, 30, 0) };
        Assert.Equal(once.OnceFor, once.Next(fri));
        Assert.Null(once.Next(fri.AddDays(1)));
    }

    [Fact]
    public void Stopwatch_laps_best_and_worst()
    {
        var t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var s = new StopwatchState();
        s.Start(t0);
        s.Lap(t0.AddSeconds(10));
        s.Lap(t0.AddSeconds(15));
        s.Lap(t0.AddSeconds(27));
        Assert.Equal(new[] { 10.0, 5.0, 12.0 }, s.LapLengths());
        Assert.Equal((1, 2), StopwatchState.BestWorst(s.LapLengths()));
        s.Stop(t0.AddSeconds(30));
        Assert.Equal(30, s.Elapsed(t0.AddHours(5)));
        Assert.Equal("00:30.00", StopwatchState.Format(30));
    }

    [Fact]
    public void Timer_pause_and_resume()
    {
        var t0 = DateTime.UtcNow;
        var t = new CountdownTimer { DurationSeconds = 60 };
        t.Start(t0);
        Assert.Equal(40, t.Remaining(t0.AddSeconds(20)), 3);
        t.Pause(t0.AddSeconds(20));
        Assert.True(t.Paused);
        t.Start(t0.AddSeconds(100));
        Assert.Equal(t0.AddSeconds(140), t.EndsUtc);
    }

    [Fact]
    public void All_cities_have_zones_and_search_works()
    {
        Assert.True(Cities.All.Count >= 400);
        var missing = Cities.All.Where(c => c.TimeZone() is null).Select(c => c.Id).ToList();
        Assert.Empty(missing);
        Assert.Equal("Paris", Cities.Search("pari")[0].Name);
        var tokyo = Cities.All.First(c => c.Name == "Tokyo").TimeZone()!;
        var utc = new DateTime(2026, 12, 4, 12, 0, 0, DateTimeKind.Utc);
        Assert.Equal("Today, +9 h", ClockText.Offset(tokyo, utc, TimeZoneInfo.Utc));
        var kathmandu = Cities.All.First(c => c.Name == "Kathmandu").TimeZone()!;
        Assert.Equal("Tomorrow, +5 h 45 min", ClockText.Offset(kathmandu, new DateTime(2026, 12, 4, 20, 0, 0, DateTimeKind.Utc), TimeZoneInfo.Utc));
    }
}
