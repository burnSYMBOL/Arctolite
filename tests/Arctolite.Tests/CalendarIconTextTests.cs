using System.Globalization;
using Arctolite.Core.Icons;
using Xunit;

namespace Arctolite.Tests;

/// <summary>The live Calendar icon's text (3.11): today's weekday and day like iOS, and when to draw it again.</summary>
public class CalendarIconTextTests
{
    static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US");

    [Fact]
    public void Shows_the_real_weekday_and_day_like_ios()
    {
        var f = CalendarIconText.For(new DateTime(2026, 12, 7, 9, 30, 0), En); // a Monday
        Assert.Equal("MON", f.Weekday);
        Assert.Equal("7", f.Day);
        Assert.Equal(new DateOnly(2026, 12, 7), f.Date);
        Assert.Equal("Monday 7 December", f.Spoken);
        Assert.Equal("TUE", CalendarIconText.For(new DateTime(2026, 12, 1), En).Weekday);
        Assert.Equal("31", CalendarIconText.For(new DateTime(2026, 12, 31, 23, 59, 59), En).Day);
    }

    [Theory]
    [InlineData("fr-FR", "LUN")] // "lun." without the full stop
    [InlineData("de-DE", "MO")]
    [InlineData("nl-NL", "MA")]
    [InlineData("es-ES", "LUN")]
    public void Uses_the_persons_language(string culture, string expected) =>
        Assert.Equal(expected, CalendarIconText.For(new DateTime(2026, 12, 7), CultureInfo.GetCultureInfo(culture)).Weekday);

    [Fact]
    public void Long_weekdays_are_drawn_smaller()
    {
        Assert.Equal(1, CalendarIconText.WeekdayScale("MON"));
        Assert.Equal(1, CalendarIconText.WeekdayScale("SÖND"));
        Assert.Equal(0.5, CalendarIconText.WeekdayScale("MONTAGSTAG"));
        Assert.True(CalendarIconText.WeekdayScale("MONTAG") < 1);
    }

    [Fact]
    public void Checks_again_just_after_midnight_and_at_least_hourly()
    {
        Assert.Equal(new DateTime(2026, 12, 8), CalendarIconText.NextMidnight(new DateTime(2026, 12, 7, 23, 59, 0)));
        Assert.Equal(TimeSpan.FromSeconds(61), CalendarIconText.UntilNextCheck(new DateTime(2026, 12, 7, 23, 59, 0)));
        Assert.Equal(TimeSpan.FromHours(1), CalendarIconText.UntilNextCheck(new DateTime(2026, 12, 7, 9, 0, 0)));
        Assert.True(CalendarIconText.UntilNextCheck(new DateTime(2026, 12, 7, 23, 59, 59, 999)) >= TimeSpan.FromSeconds(1));
    }

    [Fact]
    public void Knows_when_the_icon_is_out_of_date()
    {
        var shown = new DateOnly(2026, 12, 7);
        Assert.False(CalendarIconText.IsStale(shown, new DateTime(2026, 12, 7, 23, 59, 59)));
        Assert.True(CalendarIconText.IsStale(shown, new DateTime(2026, 12, 8, 0, 0, 1)));
        Assert.True(CalendarIconText.IsStale(shown, new DateTime(2026, 12, 6, 22, 0, 0))); // time zone moved back a day
    }

    [Fact]
    public void Drawn_icon_addresses_round_trip()
    {
        Assert.Equal(DrawnKind.Settings, WebIcons.DrawnKindOf("arctolite:drawn/settings"));
        Assert.Equal(DrawnKind.Calendar, WebIcons.DrawnKindOf(WebIcons.Drawn("calendar")!.PageUrl));
        Assert.Null(WebIcons.DrawnKindOf("arctolite:drawn/Settings"));
        Assert.Null(WebIcons.DrawnKindOf("arctolite:drawn/0"));
        Assert.Null(WebIcons.DrawnKindOf("https://appicons.co/icons/155142"));
        Assert.Null(WebIcons.DrawnKindOf(null));
        Assert.Equal("drawn by Arctolite", WebIcons.Info(IconSite.Arctolite).Name);
        var credit = new WebIconCredit { IconName = "Settings", Developer = "Apple", Site = IconSite.Arctolite };
        Assert.Equal("Settings · Apple · drawn by Arctolite", credit.Line);
        // Saved by name, so older versions' files still read and the new value round-trips.
        var store = new WebIconStore();
        store.Credits["custom:arctoliteassist"] = credit;
        Assert.Equal(IconSite.Arctolite, WebIconStore.Parse(store.Serialize()).Credits["custom:arctoliteassist"].Site);
    }
}
