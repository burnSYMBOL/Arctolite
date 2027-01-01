using Arctolite.Core.Power;
using Xunit;

namespace Arctolite.Tests;

public class TickerTests
{
    static readonly DateTime T0 = new(2026, 3, 4, 10, 15, 7, 300);

    [Theory]
    [InlineData(0.5, 0.5)]
    [InlineData(1, 1)]
    [InlineData(3, 5)]
    [InlineData(4, 5)]
    [InlineData(6, 10)]
    [InlineData(20, 30)]
    [InlineData(90, 120)]
    [InlineData(300, 300)]
    [InlineData(100000, 100000)]
    public void Buckets_round_up(double seconds, double expected) =>
        Assert.Equal(TimeSpan.FromSeconds(expected), TickerMath.Bucket(TimeSpan.FromSeconds(seconds)));

    [Fact]
    public void Boundaries_are_local_wall_clock_multiples()
    {
        Assert.Equal(new DateTime(2026, 3, 4, 10, 15, 8), TickerMath.NextBoundary(T0, TimeSpan.FromSeconds(1)));
        Assert.Equal(new DateTime(2026, 3, 4, 10, 15, 10), TickerMath.NextBoundary(T0, TimeSpan.FromSeconds(5)));
        Assert.Equal(new DateTime(2026, 3, 4, 10, 16, 0), TickerMath.NextBoundary(T0, TimeSpan.FromMinutes(1)));
        Assert.Equal(new DateTime(2026, 3, 4, 10, 30, 0), TickerMath.NextBoundary(T0, TimeSpan.FromMinutes(15)));
        // Exactly on a boundary: the next one (strictly after).
        Assert.Equal(new DateTime(2026, 3, 4, 10, 16, 0), TickerMath.NextBoundary(new DateTime(2026, 3, 4, 10, 15, 0), TimeSpan.FromMinutes(1)));
    }

    [Fact]
    public void Clocks_fire_at_the_next_boundary_others_within_their_interval()
    {
        var minute = TimeSpan.FromMinutes(1);
        Assert.Equal(new DateTime(2026, 3, 4, 10, 16, 0), TickerMath.FirstDue(T0, minute, TickKind.Clock));
        var late = new DateTime(2026, 3, 4, 10, 15, 50);
        Assert.Equal(new DateTime(2026, 3, 4, 10, 16, 0), TickerMath.FirstDue(late, minute, TickKind.Clock));
        // No shared boundary between half and the whole interval: fires at the interval (less tolerance), never later.
        var refresh = TickerMath.FirstDue(late, minute, TickKind.Refresh);
        Assert.InRange(refresh - late, TimeSpan.FromSeconds(30), minute);
        // A boundary in that range: joins it.
        Assert.Equal(new DateTime(2026, 3, 4, 10, 16, 0), TickerMath.FirstDue(T0, minute, TickKind.Status));
    }

    [Theory]
    [InlineData(TickKind.Critical, 300)] // Mail's 5-min sync, weather alerts (10 min below)
    [InlineData(TickKind.Critical, 600)]
    [InlineData(TickKind.Critical, 4)]   // the notification hub's check
    [InlineData(TickKind.Status, 30)]
    [InlineData(TickKind.Refresh, 90)]   // the AI suite's first check (bucketed to 2 min)
    [InlineData(TickKind.Refresh, 300)]
    public void First_fire_is_never_later_than_the_interval_asked_for(TickKind kind, int seconds)
    {
        var asked = TimeSpan.FromSeconds(seconds);
        for (int ms = 0; ms < 3_600_000; ms += 7_919) // starts all over an hour
        {
            var start = new DateTime(2026, 3, 4, 10, 0, 0).AddMilliseconds(ms);
            var s = new TickSchedule();
            var e = s.Add(asked, kind, start);
            Assert.True(e.Due + e.Tolerance <= start + asked, $"{kind} {seconds}s from {start:HH:mm:ss.fff}: due {e.Due:HH:mm:ss.fff}");
            Assert.True(e.Due > start);
            // Battery stretching (Refresh ×2) never delays the first fire either.
            var st = new TickSchedule().Add(asked, kind, start, stretch: 2);
            Assert.True(st.Due <= start + asked);
            // Later ticks are aligned to the bucket's boundaries.
            s.TakeDue(e.Due);
            Assert.Equal(0, (e.Due - e.Due.Date).Ticks % e.Period.Ticks);
            Assert.True(e.Due - start <= asked + e.Period);
        }
    }

    [Fact]
    public void Clocks_have_no_tolerance_refreshes_a_loose_one()
    {
        Assert.Equal(TimeSpan.Zero, TickerMath.Tolerance(TickKind.Clock, TimeSpan.FromSeconds(1)));
        Assert.Equal(TimeSpan.FromSeconds(1), TickerMath.Tolerance(TickKind.Status, TimeSpan.FromSeconds(30)));
        Assert.Equal(TimeSpan.FromSeconds(30), TickerMath.Tolerance(TickKind.Refresh, TimeSpan.FromMinutes(15)));
        Assert.True(TickerMath.Tolerance(TickKind.Critical, TimeSpan.FromMinutes(5)) <= TimeSpan.FromMilliseconds(100));
    }

    [Fact]
    public void Stretching_never_touches_clocks_critical_or_visible_status()
    {
        var battery = new PowerFacts { OnBattery = true };
        var saver = new PowerFacts { OnBattery = true, EnergySaver = true };
        Assert.Equal(1, TickerPolicy.Stretch(TickKind.Clock, saver));
        Assert.Equal(1, TickerPolicy.Stretch(TickKind.Critical, saver));
        Assert.Equal(1, TickerPolicy.Stretch(TickKind.Status, saver, visible: true));
        Assert.Equal(2, TickerPolicy.Stretch(TickKind.Status, battery, visible: false));
        Assert.Equal(2, TickerPolicy.Stretch(TickKind.Refresh, battery));
        Assert.Equal(4, TickerPolicy.Stretch(TickKind.Refresh, saver));
        Assert.Equal(1, TickerPolicy.Stretch(TickKind.Refresh, PowerFacts.Default));
        Assert.Equal(1, TickerPolicy.Stretch(TickKind.Refresh, saver with { Compatibility = true }));
    }

    [Fact]
    public void Timers_with_similar_periods_share_one_wake_up()
    {
        var s = new TickSchedule();
        var a = s.Add(TimeSpan.FromSeconds(4), TickKind.Status, T0);   // → 5 s bucket
        var b = s.Add(TimeSpan.FromSeconds(5), TickKind.Status, T0.AddMilliseconds(100));
        Assert.Equal(TimeSpan.FromSeconds(5), a.Period);
        Assert.Equal(a.Due, b.Due); // same boundary
        var wake = s.NextWake()!.Value;
        var fired = s.TakeDue(wake);
        Assert.Equal(2, fired.Count);
        Assert.Equal(a.Due, b.Due);
        Assert.Equal(0, a.Due.Ticks % TimeSpan.FromSeconds(5).Ticks);
    }

    [Fact]
    public void Wake_up_is_delayed_within_tolerance_to_catch_a_neighbour()
    {
        var s = new TickSchedule();
        var now = new DateTime(2026, 3, 4, 10, 0, 0, 100);
        var clock = s.Add(TimeSpan.FromSeconds(1), TickKind.Clock, now);      // due 10:00:01
        var refresh = s.Add(TimeSpan.FromMinutes(15), TickKind.Refresh, now); // due by 10:15:00.1 (incl. 30 s tolerance)
        Assert.Equal(new DateTime(2026, 3, 4, 10, 0, 1), s.NextWake());
        Assert.Equal(new[] { clock }, s.TakeDue(new DateTime(2026, 3, 4, 10, 0, 1)));
        Assert.True(refresh.Due + refresh.Tolerance <= now + TimeSpan.FromMinutes(15));
        Assert.Equal(TimeSpan.FromSeconds(30), refresh.Tolerance);
    }

    [Fact]
    public void Firing_late_reschedules_to_the_next_boundary_without_drift()
    {
        var s = new TickSchedule();
        var e = s.Add(TimeSpan.FromMinutes(1), TickKind.Clock, T0);
        var late = e.Due.AddMilliseconds(40);
        Assert.Single(s.TakeDue(late));
        Assert.Equal(new DateTime(2026, 3, 4, 10, 17, 0), e.Due);
        Assert.Empty(s.TakeDue(late.AddSeconds(10)));
    }

    [Fact]
    public void Stretching_on_battery_lengthens_the_period_and_returns_on_ac()
    {
        var s = new TickSchedule();
        var e = s.Add(TimeSpan.FromMinutes(5), TickKind.Refresh, T0);
        s.SetStretch(e, 2, T0, plain: false);
        Assert.Equal(TimeSpan.FromMinutes(10), e.Period);
        Assert.Equal(0, e.Due.TimeOfDay.Ticks % TimeSpan.FromMinutes(10).Ticks);
        s.SetStretch(e, 1, T0, plain: false);
        Assert.Equal(TimeSpan.FromMinutes(5), e.Period);
        Assert.True(e.Due <= T0 + TimeSpan.FromMinutes(5));
    }

    [Fact]
    public void A_clock_jumping_back_realigns_instead_of_waiting()
    {
        var s = new TickSchedule();
        var e = s.Add(TimeSpan.FromSeconds(30), TickKind.Status, T0);
        var back = T0.AddHours(-1);
        Assert.Empty(s.TakeDue(back));
        Assert.InRange(e.Due - back, TimeSpan.Zero, TimeSpan.FromSeconds(30));
    }

    [Fact]
    public void Plain_entries_behave_like_a_dispatcher_timer()
    {
        var s = new TickSchedule();
        var e = s.Add(TimeSpan.FromSeconds(4), TickKind.Status, T0, plain: true);
        Assert.Equal(TimeSpan.FromSeconds(4), e.Period);
        Assert.Equal(T0.AddSeconds(4), e.Due);
        Assert.Equal(TimeSpan.Zero, e.Tolerance);
    }

    [Fact]
    public void Empty_schedule_never_wakes()
    {
        var s = new TickSchedule();
        var e = s.Add(TimeSpan.FromSeconds(1), TickKind.Clock, T0);
        s.Remove(e);
        Assert.Null(s.NextWake());
    }
}

public class RefreshPolicyTests
{
    static readonly PowerFacts Ac = PowerFacts.Default;
    static readonly PowerFacts Battery = new() { OnBattery = true };
    static readonly PowerFacts Saver = new() { OnBattery = true, EnergySaver = true };
    static readonly PowerFacts Metered = new() { Metered = true };
    static readonly TimeSpan Fifteen = TimeSpan.FromMinutes(15);

    [Fact]
    public void Ac_and_unmetered_is_unchanged()
    {
        Assert.Equal(Fifteen, RefreshPolicy.Interval(RefreshKind.Normal, Fifteen, Ac));
        Assert.True(RefreshPolicy.TimerMayFetch(RefreshKind.Normal, Ac, visible: false));
        Assert.True(RefreshPolicy.MayDownloadBulk(Ac, allowMetered: false, allowBattery: false));
    }

    [Fact]
    public void Battery_doubles_saver_and_metered_quadruple()
    {
        Assert.Equal(TimeSpan.FromMinutes(30), RefreshPolicy.Interval(RefreshKind.Normal, Fifteen, Battery));
        Assert.Equal(TimeSpan.FromMinutes(60), RefreshPolicy.Interval(RefreshKind.Normal, Fifteen, Saver));
        Assert.Equal(TimeSpan.FromMinutes(60), RefreshPolicy.Interval(RefreshKind.Normal, Fifteen, Metered));
    }

    [Fact]
    public void Essential_fetches_are_never_stretched_or_skipped()
    {
        Assert.Equal(Fifteen, RefreshPolicy.Interval(RefreshKind.Essential, Fifteen, Saver));
        Assert.True(RefreshPolicy.TimerMayFetch(RefreshKind.Essential, Saver with { Metered = true }, visible: false));
    }

    [Fact]
    public void Hidden_windows_wait_for_the_user_when_constrained()
    {
        Assert.False(RefreshPolicy.TimerMayFetch(RefreshKind.Normal, Battery, visible: false));
        Assert.True(RefreshPolicy.TimerMayFetch(RefreshKind.Normal, Battery, visible: true));
        Assert.True(RefreshPolicy.TimerMayFetch(RefreshKind.Normal, Battery with { Compatibility = true }, visible: false));
    }

    [Fact]
    public void Opening_on_battery_uses_the_normal_staleness_but_metered_waits_longer()
    {
        var now = new DateTimeOffset(2026, 3, 4, 12, 0, 0, TimeSpan.Zero);
        var twenty = now.AddMinutes(-20);
        Assert.True(RefreshPolicy.StaleOnOpen(twenty, Fifteen, Battery, now));
        Assert.False(RefreshPolicy.StaleOnOpen(twenty, Fifteen, Metered, now));
        Assert.True(RefreshPolicy.StaleOnOpen(now.AddHours(-2), Fifteen, Metered, now));
    }

    [Fact]
    public void Due_uses_the_stretched_interval()
    {
        var now = new DateTimeOffset(2026, 3, 4, 12, 0, 0, TimeSpan.Zero);
        Assert.True(RefreshPolicy.Due(now.AddMinutes(-14), Fifteen, Ac, now));   // aligned tick a bit early: still due
        Assert.False(RefreshPolicy.Due(now.AddMinutes(-10), Fifteen, Ac, now));
        Assert.False(RefreshPolicy.Due(now.AddMinutes(-16), Fifteen, Battery, now));
        Assert.True(RefreshPolicy.Due(now.AddMinutes(-28), Fifteen, Battery, now));
    }

    [Fact]
    public void Bulk_downloads_need_ac_and_unmetered_unless_allowed()
    {
        Assert.False(RefreshPolicy.MayDownloadBulk(Battery, allowMetered: false, allowBattery: false));
        Assert.True(RefreshPolicy.MayDownloadBulk(Battery, allowMetered: false, allowBattery: true));
        Assert.False(RefreshPolicy.MayDownloadBulk(Metered, allowMetered: false, allowBattery: true));
        Assert.True(RefreshPolicy.MayDownloadBulk(Metered, allowMetered: true, allowBattery: false));
        Assert.False(RefreshPolicy.MayDownloadBulk(Saver, allowMetered: false, allowBattery: true));
        Assert.True(RefreshPolicy.MayDownloadBulk(Saver, allowMetered: true, allowBattery: true));
    }
}

public class ConditionalCacheTests
{
    const string Url = "https://example.org/forecast";

    [Fact]
    public void Nothing_cached_means_no_validators()
    {
        var c = new ConditionalCache();
        Assert.Empty(c.Validators(Url));
    }

    [Fact]
    public void A_200_with_validators_is_stored_and_a_304_returns_it()
    {
        var c = new ConditionalCache();
        Assert.Equal("one", c.Resolve(Url, 200, "\"v1\"", "Wed, 04 Mar 2026 10:00:00 GMT", "one"));
        var v = c.Validators(Url);
        Assert.Contains(v, kv => kv.Key == "If-None-Match" && kv.Value == "\"v1\"");
        Assert.Contains(v, kv => kv.Key == "If-Modified-Since");
        Assert.Equal("one", c.Resolve(Url, 304, null, null, null));
    }

    [Fact]
    public void A_200_without_validators_forgets_the_url()
    {
        var c = new ConditionalCache();
        c.Resolve(Url, 200, "\"v1\"", null, "one");
        Assert.Equal("two", c.Resolve(Url, 200, null, null, "two"));
        Assert.Empty(c.Validators(Url));
        Assert.Null(c.Resolve(Url, 304, null, null, null)); // caller fetches again without validators
    }

    [Fact]
    public void Errors_dont_touch_the_cache()
    {
        var c = new ConditionalCache();
        c.Resolve(Url, 200, "\"v1\"", null, "one");
        Assert.Null(c.Resolve(Url, 503, null, null, "oops"));
        Assert.Equal("one", c.Resolve(Url, 304, null, null, null));
    }

    [Fact]
    public void Least_recently_used_goes_first()
    {
        var c = new ConditionalCache(capacity: 2);
        c.Resolve("a", 200, "1", null, "A");
        c.Resolve("b", 200, "1", null, "B");
        c.Resolve("a", 304, null, null, null); // a used again
        c.Resolve("c", 200, "1", null, "C");
        Assert.Equal(2, c.Count);
        Assert.Empty(c.Validators("b"));
        Assert.NotEmpty(c.Validators("a"));
    }

    [Fact]
    public void Huge_bodies_arent_kept()
    {
        var c = new ConditionalCache(maxBodyChars: 4);
        Assert.Equal("12345", c.Resolve(Url, 200, "x", null, "12345"));
        Assert.Equal(0, c.Count);
    }
}

public class EcoPolicyTests
{
    [Fact]
    public void Scans_run_full_speed_during_startup()
    {
        Assert.False(EcoPolicy.Throttle(EcoWork.Scan, PowerFacts.Default, TimeSpan.FromSeconds(5)));
        Assert.True(EcoPolicy.Throttle(EcoWork.Scan, PowerFacts.Default, TimeSpan.FromMinutes(1)));
    }

    [Fact]
    public void Thumbnails_only_on_battery()
    {
        Assert.False(EcoPolicy.Throttle(EcoWork.Thumbnail, PowerFacts.Default, TimeSpan.FromHours(1)));
        Assert.True(EcoPolicy.Throttle(EcoWork.Thumbnail, new PowerFacts { OnBattery = true }, TimeSpan.FromHours(1)));
    }

    [Fact]
    public void Compatibility_turns_it_all_off()
    {
        var compat = new PowerFacts { Compatibility = true, OnBattery = true };
        foreach (var w in Enum.GetValues<EcoWork>()) Assert.False(EcoPolicy.Throttle(w, compat, TimeSpan.FromHours(1)));
        Assert.True(EcoPolicy.Throttle(EcoWork.Index, PowerFacts.Default, TimeSpan.Zero));
    }

    [Fact]
    public void Without_a_hook_scopes_are_harmless()
    {
        BackgroundQos.EnterHook = null;
        using (BackgroundQos.Enter(EcoWork.Index)) { }
        BackgroundQos.EnterHook = _ => throw new InvalidOperationException();
        using (BackgroundQos.Enter(EcoWork.Index)) { }
        BackgroundQos.EnterHook = null;
    }
}
