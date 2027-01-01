using Arctolite.Core.Speech;

namespace Arctolite.Tests;

/// <summary>3.18: speech models load on first use and are let go after 3 idle minutes, never while in use.</summary>
public class SpeechIdleTests
{
    static readonly DateTimeOffset T0 = new(2026, 12, 8, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Idle_time_is_three_minutes() => Assert.Equal(TimeSpan.FromMinutes(3), SpeechIdle.ModelIdle);

    [Fact]
    public void Released_only_after_idle_with_no_users()
    {
        Assert.False(SpeechIdle.ShouldRelease(0, false, T0, T0.AddMinutes(2)));
        Assert.True(SpeechIdle.ShouldRelease(0, false, T0, T0.AddMinutes(3)));
        Assert.False(SpeechIdle.ShouldRelease(1, false, T0, T0.AddHours(1)));  // listening
        Assert.False(SpeechIdle.ShouldRelease(0, true, T0, T0.AddHours(1)));   // speaking
    }

    [Fact]
    public void Recheck_waits_for_the_rest_of_the_idle_time()
    {
        Assert.Equal(TimeSpan.FromMinutes(1), SpeechIdle.Recheck(T0, T0.AddMinutes(2)));
        Assert.Equal(TimeSpan.FromSeconds(5), SpeechIdle.Recheck(T0, T0.AddMinutes(10)));
    }

    [Fact]
    public void Warm_only_when_useful()
    {
        Assert.True(SpeechIdle.ShouldWarm(loaded: false, ready: true, warming: false, micAllowed: true));
        Assert.False(SpeechIdle.ShouldWarm(true, true, false, true));
        Assert.False(SpeechIdle.ShouldWarm(false, false, false, true)); // not downloaded: never downloads by itself
        Assert.False(SpeechIdle.ShouldWarm(false, true, true, true));
        Assert.False(SpeechIdle.ShouldWarm(false, true, false, false)); // microphone off in Settings
    }
}
