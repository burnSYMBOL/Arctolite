using System.Globalization;
using Arctolite.Core.Settings;
using Xunit;

namespace Arctolite.Tests;

public class TopClockTests
{
    static readonly DateTime T = new(2026, 12, 7, 21, 41, 5);
    static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");
    static readonly CultureInfo Gb = CultureInfo.GetCultureInfo("en-GB");
    static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");

    [Fact]
    public void Defaults_match_what_older_versions_showed()
    {
        var s = new TopClockSettings();
        Assert.Equal(T.ToString("t", Us), TopClock.Time(T, s, Us));
        Assert.Equal("Monday, December 7", TopClock.Date(T, s, Us));
        Assert.Equal(34, s.Size);
    }

    [Theory]
    [InlineData(ClockHours.H24, false, "21:41")]
    [InlineData(ClockHours.H24, true, "21:41:05")]
    [InlineData(ClockHours.H12, false, "9:41 PM")]
    [InlineData(ClockHours.H12, true, "9:41:05 PM")]
    public void Forced_hours(ClockHours h, bool sec, string expected)
    {
        var s = new TopClockSettings { Hours = h, Seconds = sec };
        Assert.Equal(expected, TopClock.Time(T, s, Us));
    }

    [Fact]
    public void Follow_windows_uses_the_region_and_honours_the_seconds_switch()
    {
        Assert.Equal(T.ToString("t", Us), TopClock.Time(T, new TopClockSettings(), Us));
        Assert.Equal("21:41", TopClock.Time(T, new TopClockSettings(), De));
        Assert.Contains("05", TopClock.Time(T, new TopClockSettings { Seconds = true }, Us));
        Assert.True(TopClock.Uses12(TopClock.TimePattern(ClockHours.FollowWindows, true, Us)));
        Assert.False(TopClock.Uses12(TopClock.TimePattern(ClockHours.FollowWindows, true, De)));
        Assert.DoesNotContain("s", TopClock.TimePattern(ClockHours.FollowWindows, false, Gb));
    }

    [Theory]
    [InlineData(ClockDateStyle.Short, "Mon 7 Dec")]
    [InlineData(ClockDateStyle.Long, "Monday, December 7")]
    [InlineData(ClockDateStyle.DayMonthYear, "07/12/2026")]
    [InlineData(ClockDateStyle.MonthDayYear, "12/07/2026")]
    [InlineData(ClockDateStyle.Iso, "2026-12-07")]
    public void Date_presets(ClockDateStyle style, string expected)
    {
        Assert.Equal(expected, TopClock.Date(T, new TopClockSettings { DateStyle = style }, Us));
    }

    [Fact]
    public void Slash_presets_keep_a_real_slash_in_regions_with_another_separator()
    {
        Assert.Equal("07/12/2026", TopClock.Date(T, new TopClockSettings { DateStyle = ClockDateStyle.DayMonthYear }, De));
    }

    [Fact]
    public void Custom_pattern_is_used_when_valid_and_falls_back_when_not()
    {
        Assert.Equal("Mon 7 Dec 2026", TopClock.Date(T, new TopClockSettings { DateStyle = ClockDateStyle.Custom, CustomDate = "ddd d MMM yyyy" }, Us));
        Assert.Equal("Week of 7 Dec", TopClock.Date(T, new TopClockSettings { DateStyle = ClockDateStyle.Custom, CustomDate = "'Week of' d MMM" }, Us));
        Assert.Equal("Monday, December 7", TopClock.Date(T, new TopClockSettings { DateStyle = ClockDateStyle.Custom, CustomDate = "'unclosed d" }, Us));
    }

    [Theory]
    [InlineData("ddd d MMM yyyy", true)]
    [InlineData("d", true)]
    [InlineData("yyyy", true)]
    [InlineData("'Today is' dddd", true)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("HH:mm", false)]        // no date part
    [InlineData("'d M y'", false)]      // only quoted letters
    [InlineData("'unclosed d", false)]  // can't be formatted
    [InlineData("d %", false)]
    [InlineData("d\nM", false)]
    public void Validate_custom(string pattern, bool ok)
    {
        Assert.Equal(ok, TopClock.Validate(pattern) is null);
    }

    [Fact]
    public void Validate_rejects_very_long_patterns()
    {
        Assert.NotNull(TopClock.Validate(new string('d', TopClock.MaxPattern + 1)));
    }

    [Fact]
    public void Date_size_follows_the_time()
    {
        Assert.Equal(15, TopClock.DateSize(34));
        Assert.Equal(11, TopClock.DateSize(16));
        Assert.True(TopClock.DateSize(96) > 40);
    }

    [Fact]
    public void Centre_only_when_the_middle_is_free()
    {
        Assert.True(TopClock.Centred(ClockPlacement.Centre, searchInTopBar: false, editing: false));
        Assert.False(TopClock.Centred(ClockPlacement.Centre, searchInTopBar: true, editing: false));
        Assert.False(TopClock.Centred(ClockPlacement.Centre, searchInTopBar: false, editing: true));
        Assert.False(TopClock.Centred(ClockPlacement.Row, searchInTopBar: false, editing: false));
    }

    [Fact]
    public void MoveTo_puts_the_clock_at_either_end_once()
    {
        var l = new List<string>(TopBarKeys.DefaultLeft);
        var r = new List<string>(TopBarKeys.DefaultRight);
        TopClock.MoveTo(l, r, toRight: true);
        Assert.DoesNotContain(TopBarKeys.Clock, l);
        Assert.Equal(TopBarKeys.Clock, r[^1]);
        TopClock.MoveTo(l, r, toRight: false);
        Assert.Equal(TopBarKeys.Clock, l[0]);
        Assert.Single(l.Concat(r), k => k == TopBarKeys.Clock);
    }

    [Fact]
    public void Sanitize_repairs_bad_values()
    {
        var s = TopClock.Sanitize(new TopClockSettings
        {
            Hours = (ClockHours)99, DateStyle = ClockDateStyle.Custom, CustomDate = "'broken", Order = (ClockDateOrder)7,
            Weight = (ClockWeight)9, Size = double.NaN, ColorMode = (ClockColorMode)8, CustomColor = "red", Palette = (AccentPalette)77,
            Placement = (ClockPlacement)5, Font = "  ",
        });
        Assert.Equal(ClockHours.FollowWindows, s.Hours);
        Assert.Equal(ClockDateStyle.Long, s.DateStyle);
        Assert.Equal(ClockDateOrder.Below, s.Order);
        Assert.Equal(ClockWeight.SemiBold, s.Weight);
        Assert.Equal(TopClockSettings.DefaultSize, s.Size);
        Assert.Equal(ClockColorMode.Follow, s.ColorMode);
        Assert.Equal("#FFFFFFFF", s.CustomColor);
        Assert.Equal(AccentPalette.Gemini, s.Palette);
        Assert.Equal(ClockPlacement.Row, s.Placement);
        Assert.Null(s.Font);
        Assert.Equal(TopClockSettings.MaxSize, TopClock.Sanitize(new TopClockSettings { Size = 500 }).Size);
        Assert.NotNull(TopClock.Sanitize(null));
    }

    [Fact]
    public void Settings_sanitizer_fills_a_missing_clock_and_it_round_trips()
    {
        var a = new AppSettings { HomeClock = null! };
        SettingsSanitizer.Sanitize(a);
        Assert.NotNull(a.HomeClock);
        a.HomeClock.DateStyle = ClockDateStyle.Iso;
        a.HomeClock.Font = "Georgia";
        a.HomeClock.ColorMode = ClockColorMode.Animated;
        var json = System.Text.Json.JsonSerializer.Serialize(a);
        var b = SettingsSanitizer.Sanitize(System.Text.Json.JsonSerializer.Deserialize<AppSettings>(json));
        Assert.Equal(ClockDateStyle.Iso, b.HomeClock.DateStyle);
        Assert.Equal("Georgia", b.HomeClock.Font);
        Assert.Equal(ClockColorMode.Animated, b.HomeClock.ColorMode);
    }
}
