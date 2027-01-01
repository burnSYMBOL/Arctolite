using Arctolite.Core.Apps.Center;

namespace Arctolite.Tests;

/// <summary>Arctolite Center 3.17: event-driven refresh (coalescing, in-flight gating, safety refresh, timers, caching).</summary>
public class CenterLiveTests
{
    [Fact]
    public void Closed_queue_ignores_every_change()
    {
        var q = new CenterChangeQueue();
        Assert.False(q.Mark(CenterSources.Volume));
        Assert.Equal(CenterSources.None, q.Take());
    }

    [Fact]
    public void A_burst_schedules_one_flush_with_everything_merged()
    {
        var q = new CenterChangeQueue();
        q.Open();
        Assert.True(q.Mark(CenterSources.Volume));   // first change: schedule
        Assert.False(q.Mark(CenterSources.Volume));  // joins it
        Assert.False(q.Mark(CenterSources.Battery));
        Assert.Equal(CenterSources.Volume | CenterSources.Battery, q.Take());
        Assert.True(q.Mark(CenterSources.Volume));   // after the flush, a new one
    }

    [Fact]
    public void Closing_drops_pending_changes_and_reopening_starts_clean()
    {
        var q = new CenterChangeQueue();
        q.Open();
        q.Mark(CenterSources.Mixer);
        q.Close();
        Assert.Equal(CenterSources.None, q.Take());
        q.Open();
        Assert.True(q.Mark(CenterSources.Media)); // not stuck "scheduled" from before
        Assert.Equal(CenterSources.Media, q.Take());
    }

    [Fact]
    public void Empty_mark_schedules_nothing()
    {
        var q = new CenterChangeQueue();
        q.Open();
        Assert.False(q.Mark(CenterSources.None));
    }

    [Fact]
    public void Queue_is_thread_safe_and_never_loses_a_change()
    {
        var q = new CenterChangeQueue();
        q.Open();
        int schedules = 0;
        Parallel.For(0, 2000, i => { if (q.Mark(i % 2 == 0 ? CenterSources.Volume : CenterSources.Mixer)) Interlocked.Increment(ref schedules); });
        Assert.Equal(1, schedules);
        Assert.Equal(CenterSources.Volume | CenterSources.Mixer, q.Take());
    }

    [Fact]
    public void In_flight_source_is_read_again_once_after_it_finishes()
    {
        var g = new CenterInFlight();
        Assert.Equal(CenterSources.Mixer | CenterSources.Network, g.Begin(CenterSources.Mixer | CenterSources.Network));
        // Changes while both are being read: nothing new starts, both remembered.
        Assert.Equal(CenterSources.Battery, g.Begin(CenterSources.Mixer | CenterSources.Battery));
        Assert.Equal(CenterSources.None, g.Begin(CenterSources.Mixer));
        Assert.Equal(CenterSources.Mixer, g.End(CenterSources.Mixer | CenterSources.Network));
        Assert.Equal(CenterSources.None, g.End(CenterSources.Battery));
        // Finished: may start again.
        Assert.Equal(CenterSources.Mixer, g.Begin(CenterSources.Mixer));
    }

    [Fact]
    public void In_flight_reset_forgets_everything()
    {
        var g = new CenterInFlight();
        g.Begin(CenterSources.Media);
        g.Begin(CenterSources.Media);
        g.Reset();
        Assert.Equal(CenterSources.Media, g.Begin(CenterSources.Media));
    }

    [Fact]
    public void Safety_refresh_is_slow_unless_events_failed()
    {
        Assert.Equal(TimeSpan.FromSeconds(30), CenterLivePolicy.SafetyIntervalFor(CenterSources.None));
        Assert.Equal(TimeSpan.FromSeconds(30), CenterLivePolicy.SafetyIntervalFor(CenterSources.Brightness));
        Assert.Equal(TimeSpan.FromSeconds(2), CenterLivePolicy.SafetyIntervalFor(CenterSources.Volume));
        Assert.Equal(TimeSpan.FromSeconds(2), CenterLivePolicy.SafetyIntervalFor(CenterSources.Media));
    }

    [Fact]
    public void Safety_refresh_reads_unevented_sources_and_the_mixer_only_when_shown()
    {
        var s = CenterLivePolicy.SafetySources(CenterSources.None, mixerShown: false);
        Assert.True(s.HasFlag(CenterSources.Rotation));
        Assert.True(s.HasFlag(CenterSources.Battery));
        Assert.False(s.HasFlag(CenterSources.Mixer));
        Assert.False(s.HasFlag(CenterSources.Bluetooth)); // expensive; read on radio/device changes only (as in 3.16.3)
        Assert.True(CenterLivePolicy.SafetySources(CenterSources.None, mixerShown: true).HasFlag(CenterSources.Mixer));
        // Events failed: 3.16.3's full refresh.
        Assert.Equal(CenterSources.Live, CenterLivePolicy.SafetySources(CenterSources.Network, mixerShown: false));
    }

    [Fact]
    public void Nothing_updates_while_closed_and_only_the_clock_in_edit_mode()
    {
        Assert.Equal(CenterSources.None, CenterLivePolicy.Allowed(CenterSources.All, open: false, editing: false));
        Assert.Equal(CenterSources.Clock, CenterLivePolicy.Allowed(CenterSources.All, open: true, editing: true));
        Assert.Equal(CenterSources.All, CenterLivePolicy.Allowed(CenterSources.All, open: true, editing: false));
    }

    [Fact]
    public void Clock_wakes_just_after_the_minute()
    {
        var now = new DateTime(2026, 12, 8, 10, 15, 42, 300);
        var wait = CenterLivePolicy.UntilNextMinute(now);
        Assert.Equal(new DateTime(2026, 12, 8, 10, 16, 0).AddMilliseconds(50), now + wait);
        Assert.True(CenterLivePolicy.UntilNextMinute(new DateTime(2026, 12, 31, 23, 59, 59, 999)) > TimeSpan.Zero);
    }

    [Fact]
    public void Counter_wakes_at_its_next_whole_second()
    {
        Assert.Equal(TimeSpan.FromMilliseconds(270), CenterLivePolicy.UntilNextSecond(TimeSpan.FromMilliseconds(12750)));
        Assert.Equal(TimeSpan.FromMilliseconds(1020), CenterLivePolicy.UntilNextSecond(TimeSpan.Zero));
        Assert.Equal(TimeSpan.FromMilliseconds(520), CenterLivePolicy.UntilNextSecond(TimeSpan.Zero, rate: 2));
        Assert.True(CenterLivePolicy.UntilNextSecond(TimeSpan.Zero, rate: 0.1) <= TimeSpan.FromSeconds(2)); // slow playback: capped
    }

    [Fact]
    public void Position_is_estimated_forward_only_while_playing_and_clamped()
    {
        var at = new DateTime(2026, 1, 1, 12, 0, 0);
        var later = at.AddSeconds(5);
        Assert.Equal(TimeSpan.FromSeconds(15), CenterLivePolicy.Extrapolate(TimeSpan.FromSeconds(10), TimeSpan.FromMinutes(3), at, later, playing: true));
        Assert.Equal(TimeSpan.FromSeconds(10), CenterLivePolicy.Extrapolate(TimeSpan.FromSeconds(10), TimeSpan.FromMinutes(3), at, later, playing: false));
        Assert.Equal(TimeSpan.FromSeconds(12), CenterLivePolicy.Extrapolate(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(12), at, later, playing: true));
        Assert.Equal(TimeSpan.FromSeconds(20), CenterLivePolicy.Extrapolate(TimeSpan.FromSeconds(10), TimeSpan.FromMinutes(3), at, later, playing: true, rate: 2));
    }

    [Fact]
    public void User_slider_wins_over_windows_echo_for_a_moment()
    {
        var t = new DateTime(2026, 1, 1);
        Assert.True(CenterLivePolicy.HoldForUser(true, DateTime.MinValue, t));
        Assert.True(CenterLivePolicy.HoldForUser(false, t, t.AddSeconds(1)));
        Assert.False(CenterLivePolicy.HoldForUser(false, t, t.AddSeconds(2)));
    }

    [Theory]
    [InlineData(CenterLivePolicy.WlanSourceMsm, 8u, CenterSources.Network)]                           // signal quality
    [InlineData(CenterLivePolicy.WlanSourceMsm, 7u, CenterSources.Network | CenterSources.Radios)]    // radio switched
    [InlineData(CenterLivePolicy.WlanSourceAcm, 10u, CenterSources.Network)]                          // connected
    [InlineData(CenterLivePolicy.WlanSourceAcm, 21u, CenterSources.Network)]                          // disconnected
    [InlineData(CenterLivePolicy.WlanSourceAcm, 7u, CenterSources.None)]                              // scan complete
    [InlineData(0x01u, 10u, CenterSources.None)]                                                      // other source
    public void Wlan_notifications_map_to_what_center_shows(uint source, uint code, CenterSources expected) =>
        Assert.Equal(expected, CenterLivePolicy.WlanChange(source, code));

    [Fact]
    public void Only_small_static_textless_parts_are_cached()
    {
        Assert.True(CenterLivePolicy.ShouldCache(48, 48, animatedGlow: false, hasText: false, compatibility: false));
        Assert.False(CenterLivePolicy.ShouldCache(400, 300, false, false, false));   // a container
        Assert.False(CenterLivePolicy.ShouldCache(48, 48, true, false, false));      // animated glow
        Assert.False(CenterLivePolicy.ShouldCache(20, 20, false, true, false));      // text loses ClearType
        Assert.False(CenterLivePolicy.ShouldCache(48, 48, false, false, true));      // compatibility rendering
        Assert.False(CenterLivePolicy.ShouldCache(double.NaN, 48, false, false, false));
    }
}
