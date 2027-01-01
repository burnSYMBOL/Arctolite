using Arctolite.Core.Apps.Input;

namespace Arctolite.Tests;

/// <summary>3.20.2: deaf-touch detection and the sleep-aware UI hang watch.</summary>
public class InputHealthTests
{
    [Fact]
    public void HeardTapsNeverTrip()
    {
        var d = new TouchDeafness();
        for (int i = 0; i < 10; i++)
        {
            long s = 10_000 + i * 2000;
            d.Pressed(s + 20);
            Assert.False(d.Judge(s, s + 100, s + 100 + TouchDeafness.Grace));
        }
        Assert.Equal(0, d.Misses);
    }

    [Fact]
    public void ThreeMissedTapsInARowTripOnce()
    {
        var d = new TouchDeafness();
        d.Pressed(1000);
        Assert.False(d.Judge(10_000, 10_100, 11_600));
        Assert.False(d.Judge(12_000, 12_100, 13_600));
        Assert.True(d.Judge(14_000, 14_100, 15_600));
        Assert.False(d.Judge(16_000, 16_100, 17_600)); // only once
    }

    [Fact]
    public void AHeardTapResetsTheCount()
    {
        var d = new TouchDeafness();
        Assert.False(d.Judge(10_000, 10_100, 11_600));
        Assert.False(d.Judge(12_000, 12_100, 13_600));
        d.Pressed(14_050);
        Assert.False(d.Judge(14_000, 14_100, 15_600));
        Assert.Equal(0, d.Misses);
        Assert.False(d.Judge(16_000, 16_100, 17_600));
    }

    [Fact]
    public void MissesFarApartDontTrip()
    {
        var d = new TouchDeafness();
        Assert.False(d.Judge(0, 100, 1600));
        Assert.False(d.Judge(40_000, 40_100, 41_600));
        Assert.False(d.Judge(80_000, 80_100, 81_600));
        Assert.False(d.Tripped);
    }

    [Fact]
    public void JudgedTooEarlyIsNotAMiss()
    {
        var d = new TouchDeafness();
        Assert.False(d.Judge(10_000, 10_100, 10_200));
        Assert.Equal(0, d.Misses);
    }

    [Fact]
    public void PressJustBeforeTheTapStillCounts()
    {
        var d = new TouchDeafness();
        d.Pressed(10_000 - TouchDeafness.Lead + 10);
        Assert.False(d.Judge(10_000, 10_100, 11_600));
        Assert.Equal(0, d.Misses);
    }

    [Fact]
    public void HangWatchRestartsOnlyAfterLongAwakeSilence()
    {
        var t0 = new DateTime(2026, 12, 9, 12, 0, 0, DateTimeKind.Utc);
        var p = new HangPolicy(t0);
        HangPolicy.Verdict v = HangPolicy.Verdict.Fine;
        for (int s = 1; s <= 44; s++) v = p.Loop(t0.AddSeconds(s), out _, out _);
        Assert.Equal(HangPolicy.Verdict.Slow, v);
        v = p.Loop(t0.AddSeconds(45), out var silent, out var slept);
        Assert.False(slept);
        Assert.Equal(HangPolicy.Verdict.Hung, v);
        Assert.Equal(45, silent.TotalSeconds);
    }

    [Fact]
    public void SleepIsForgiven()
    {
        var t0 = new DateTime(2026, 12, 9, 12, 0, 0, DateTimeKind.Utc);
        var p = new HangPolicy(t0);
        p.Loop(t0.AddSeconds(1), out _, out _);
        // The PC slept for an hour: one loop took an hour.
        var v = p.Loop(t0.AddHours(1), out var silent, out var slept);
        Assert.True(slept);
        Assert.Equal(HangPolicy.Verdict.Fine, v);
        Assert.Equal(TimeSpan.Zero, silent);
        // Answering after the wake keeps it fine.
        p.Answered(t0.AddHours(1).AddSeconds(1));
        Assert.Equal(HangPolicy.Verdict.Fine, p.Loop(t0.AddHours(1).AddSeconds(2), out _, out _));
    }

    [Fact]
    public void AnswersKeepItFine()
    {
        var t0 = new DateTime(2026, 12, 9, 12, 0, 0, DateTimeKind.Utc);
        var p = new HangPolicy(t0);
        for (int s = 1; s <= 120; s++)
        {
            p.Answered(t0.AddSeconds(s - 0.5));
            Assert.Equal(HangPolicy.Verdict.Fine, p.Loop(t0.AddSeconds(s), out _, out _));
        }
    }

    [Fact]
    public void AfterAWakeItIsLessPatient()
    {
        var t0 = new DateTime(2026, 12, 9, 12, 0, 0, DateTimeKind.Utc);
        var p = new HangPolicy(t0);
        p.Loop(t0.AddSeconds(1), out _, out _);
        var wake = t0.AddHours(1);
        Assert.True(p.Loop(wake, out _, out var slept) == HangPolicy.Verdict.Fine && slept);
        HangPolicy.Verdict v = HangPolicy.Verdict.Fine;
        for (int s = 1; s < 15; s++) v = p.Loop(wake.AddSeconds(s), out _, out _);
        Assert.Equal(HangPolicy.Verdict.Slow, v);
        Assert.Equal(HangPolicy.Verdict.Hung, p.Loop(wake.AddSeconds(15), out _, out _));
    }

    [Fact]
    public void AnUnlockAlsoShortensThePatienceThenItRelaxes()
    {
        var t0 = new DateTime(2026, 12, 9, 12, 0, 0, DateTimeKind.Utc);
        var p = new HangPolicy(t0);
        p.Woke(t0);
        Assert.Equal(HangPolicy.RestartAfterWake, p.Patience(t0.AddMinutes(1)));
        Assert.Equal(HangPolicy.RestartAfter, p.Patience(t0.AddMinutes(4)));
        // Long after the unlock (answered every second until then), 20 s of silence is only slow.
        int at = 1;
        for (; at <= 240; at++) { p.Answered(t0.AddSeconds(at - 0.5)); p.Loop(t0.AddSeconds(at), out _, out _); }
        HangPolicy.Verdict v = HangPolicy.Verdict.Fine;
        for (int s = 0; s < 20; s++) v = p.Loop(t0.AddSeconds(at + s), out _, out _);
        Assert.Equal(HangPolicy.Verdict.Slow, v);
    }

    [Fact]
    public void AnUnlockGivesAFreshStart()
    {
        var t0 = new DateTime(2026, 12, 9, 12, 0, 0, DateTimeKind.Utc);
        var p = new HangPolicy(t0);
        for (int s = 1; s <= 30; s++) p.Loop(t0.AddSeconds(s), out _, out _); // silent while locked
        p.Woke(t0.AddSeconds(30));
        Assert.Equal(HangPolicy.Verdict.Fine, p.Loop(t0.AddSeconds(31), out var silent, out _));
        Assert.Equal(1, silent.TotalSeconds);
    }

    [Fact]
    public void LockWatchSeesUnlocksOnly()
    {
        var w = new LockWatch();
        Assert.False(w.Sample(false));
        Assert.False(w.Sample(true));
        Assert.False(w.Sample(null)); // unknown changes nothing
        Assert.True(w.Sample(false));
        Assert.False(w.Sample(false));
    }

    [Fact]
    public void LockWatchHealsAStuckLockAfterTwoSamples()
    {
        var w = new LockWatch();
        Assert.False(w.ShouldHeal(false, true));
        Assert.True(w.ShouldHeal(false, true));
        Assert.False(w.ShouldHeal(false, true)); // counts again from zero
        Assert.False(w.ShouldHeal(true, true));  // really locked: never
        Assert.False(w.ShouldHeal(null, true));  // unknown: never
        Assert.False(w.ShouldHeal(false, true));
        Assert.False(w.ShouldHeal(false, false)); // agreeing resets
        Assert.False(w.ShouldHeal(false, true));
    }
}
