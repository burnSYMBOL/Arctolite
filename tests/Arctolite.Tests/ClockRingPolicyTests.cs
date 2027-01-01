using Arctolite.Core.Apps.Clock;

namespace Arctolite.Tests;

/// <summary>Timers and alarms always ring audibly: in the app while Arctolite runs, else through Windows' toast.</summary>
public class ClockRingPolicyTests
{
    static readonly DateTime Now = new(2026, 12, 7, 12, 0, 0);

    [Fact]
    public void Without_Arctolite_running_Windows_keeps_every_toast()
    {
        Assert.True(ClockRingPolicy.KeepWindowsToast(appRings: false, TimeSpan.FromSeconds(5)));
        Assert.True(ClockRingPolicy.KeepWindowsToast(appRings: false, TimeSpan.FromHours(3)));
    }

    [Fact]
    public void While_Arctolite_runs_it_takes_the_last_minute_itself()
    {
        // A 1-minute timer: from the moment it starts the app owns the ring (no Windows toast to be muted).
        Assert.False(ClockRingPolicy.KeepWindowsToast(appRings: true, TimeSpan.FromSeconds(59.9)));
        Assert.True(ClockRingPolicy.KeepWindowsToast(appRings: true, TimeSpan.FromMinutes(5)));
    }

    [Fact]
    public void A_timer_that_ends_while_the_engine_watches_rings_in_app_without_a_Clock_window()
    {
        // No window, Do not disturb, app switched off — none of it is an input: only the engine's view.
        Assert.True(ClockRingPolicy.RingInApp(appRings: true, due: Now.AddSeconds(-0.2), lastCheck: Now.AddSeconds(-0.5), now: Now));
    }

    [Fact]
    public void Not_rung_twice_nor_when_Windows_had_it()
    {
        Assert.False(ClockRingPolicy.RingInApp(appRings: false, Now.AddSeconds(-0.2), Now.AddSeconds(-0.5), Now)); // Windows rang
        Assert.False(ClockRingPolicy.RingInApp(true, Now.AddSeconds(-1), Now.AddSeconds(-0.5), Now)); // already handled last tick
        Assert.False(ClockRingPolicy.RingInApp(true, Now.AddSeconds(5), Now.AddSeconds(-0.5), Now)); // not due yet
    }

    [Fact]
    public void After_sleep_rings_late_but_not_hours_late()
    {
        Assert.True(ClockRingPolicy.RingInApp(true, Now.AddMinutes(-10), Now.AddMinutes(-20), Now));
        Assert.False(ClockRingPolicy.RingInApp(true, Now.AddHours(-2), Now.AddHours(-3), Now));
    }
}
