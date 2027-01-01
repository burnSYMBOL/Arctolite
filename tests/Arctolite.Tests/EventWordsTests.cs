using Arctolite.Core.Apps.Calendar;

namespace Arctolite.Tests;

public class EventWordsTests
{
    static readonly DateTime Now = new(2026, 5, 4, 10, 0, 0); // a Monday
    static EventWordsResult P(string t) => EventWords.Parse(t, Now, ["Work", "Home", "Side project"], dayFirst: false);

    [Theory]
    [InlineData("Lunch with Sam tomorrow 1-2pm at Corner Café", "Lunch with Sam", "2026-05-05 13:00", "2026-05-05 14:00", "Corner Café")]
    [InlineData("Lunch at Corner Café tomorrow 11am to 1pm", "Lunch", "2026-05-05 11:00", "2026-05-05 13:00", "Corner Café")]
    [InlineData("Standup Tuesday from 9 to 9:30", "Standup", "2026-05-05 09:00", "2026-05-05 09:30", null)]
    [InlineData("Class Friday from 2 to 4", "Class", "2026-05-08 14:00", "2026-05-08 16:00", null)]
    [InlineData("Night shift tomorrow 22:00-06:00", "Night shift", "2026-05-05 22:00", "2026-05-06 06:00", null)]
    [InlineData("Brunch Sunday 11-1pm", "Brunch", "2026-05-10 11:00", "2026-05-10 13:00", null)]
    [InlineData("Call Ana tomorrow at 3pm for 90 minutes", "Call Ana", "2026-05-05 15:00", "2026-05-05 16:30", null)]
    [InlineData("Workshop tomorrow at 14:00 for half an hour in meeting room 4", "Workshop", "2026-05-05 14:00", "2026-05-05 14:30", "meeting room 4")]
    [InlineData("Dinner tomorrow 7pm @ home", "Dinner", "2026-05-05 19:00", null, "home")]
    public void Times(string text, string title, string start, string? end, string? place)
    {
        var r = P(text); Assert.Equal(title, r.Title); Assert.Equal(DateTime.Parse(start), r.Start); Assert.Equal(end is null ? null : DateTime.Parse(end), r.End); Assert.Equal(place, r.Location); Assert.False(r.AllDay);
    }

    [Theory]
    [InlineData("Trip to Oslo 14-18 May", "Trip to Oslo", "2026-05-14", "2026-05-19")]
    [InlineData("Conference May 14 - 16", "Conference", "2026-05-14", "2026-05-17")]
    [InlineData("Holiday from Dec 28 to Jan 3", "Holiday", "2026-12-28", "2027-01-04")]
    [InlineData("Training Wednesday to Friday", "Training", "2026-05-06", "2026-05-09")]
    [InlineData("Sam's birthday tomorrow", "Sam's birthday", "2026-05-05", "2026-05-06")]
    [InlineData("Retreat tomorrow for 3 days", "Retreat", "2026-05-05", "2026-05-08")]
    [InlineData("Moving house all day Saturday", "Moving house", "2026-05-09", "2026-05-10")]
    public void WholeDays(string text, string title, string start, string end)
    {
        var r = P(text); Assert.Equal(title, r.Title); Assert.True(r.AllDay); Assert.Equal(DateTime.Parse(start), r.Start); Assert.Equal(DateTime.Parse(end), r.End);
    }

    [Fact]
    public void RepeatsCalendarsAlertsAndLinks()
    {
        var r = P("Standup every weekday at 9:30 for 15 min /Work 10 minutes before https://meet.google.com/abc-defg-hij");
        Assert.Equal("Standup", r.Title); Assert.Equal("Work", r.Calendar); Assert.Equal(10, r.Alert); Assert.Equal("https://meet.google.com/abc-defg-hij", r.Url); Assert.Contains("MO,TU,WE,TH,FR", r.RRule); Assert.Equal(TimeSpan.FromMinutes(15), r.End - r.Start); Assert.Equal(new TimeSpan(9, 30, 0), r.Start!.Value.TimeOfDay);
    }

    [Theory]
    [InlineData("Lunch with Sam")]
    [InlineData("Look at photos")]
    [InlineData("Chapter 3-4")]
    [InlineData("Pick up the car")]
    public void PlainTitlesStay(string text) { var r = P(text); Assert.Equal(text, r.Title); Assert.False(r.FoundAnything); }

    [Theory]
    [InlineData("45 minutes", 45)] [InlineData("3 days before", 4320)] [InlineData("an hour", 60)] [InlineData("6 weeks", 60480)] [InlineData("20", 20)] [InlineData("soon", null)] [InlineData("0", null)]
    public void LengthsAlone(string text, int? minutes) => Assert.Equal(minutes, EventWords.Minutes(text));

    [Fact]
    public void InvitationsAndTravelSurviveAFile()
    {
        var cal = IcsParser.Parse("BEGIN:VCALENDAR\r\nMETHOD:REQUEST\r\nBEGIN:VEVENT\r\nUID:a1\r\nSEQUENCE:2\r\nSUMMARY:Plan\r\nDTSTART:20260505T130000Z\r\nDTEND:20260505T140000Z\r\nORGANIZER;CN=\"Lee, Kim\":mailto:kim@example.com\r\nATTENDEE;CN=Sam;PARTSTAT=ACCEPTED:mailto:sam@example.com\r\nATTENDEE;ROLE=OPT-PARTICIPANT;PARTSTAT=NEEDS-ACTION:mailto:me@example.com\r\nX-APPLE-TRAVEL-DURATION;VALUE=DURATION:PT30M\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n");
        var e = Assert.Single(cal.Events); Assert.Equal("REQUEST", cal.Method); Assert.Equal("Lee, Kim", e.Organizer); Assert.Equal(30, e.Travel); Assert.Equal(2, e.Sequence); Assert.Equal(["accepted", ""], e.Invitees!.Select(i => i.Status)); Assert.True(e.Invitees![1].Optional);
        var back = Assert.Single(IcsParser.Parse(IcsWriter.Write([e])).Events); Assert.Equal(30, back.Travel); Assert.Equal("kim@example.com", back.OrganizerEmail); Assert.Equal(["Sam", "me@example.com"], back.Invitees!.Select(i => i.Name));
        var reply = IcsParser.Parse(IcsWriter.Reply(e, "me@example.com", "Me", "accepted")); Assert.Equal("REPLY", reply.Method); var me = Assert.Single(Assert.Single(reply.Events).Invitees!); Assert.Equal("accepted", me.Status); Assert.Equal("a1", reply.Events[0].Uid); Assert.Equal(2, reply.Events[0].Sequence);
    }
}
