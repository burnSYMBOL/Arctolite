using Arctolite.Core.Apps.Input;
using Arctolite.Core.Power;
using Xunit;

namespace Arctolite.Tests;

public class EfficiencyModeTests
{
    static readonly DateTime T0 = new(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc);
    static readonly EfficiencyFacts Idle = new(Enabled: true, AnySeen: false, Busy: false);
    static readonly EfficiencyFacts Seen = Idle with { AnySeen = true };
    static readonly EfficiencyFacts Working = Idle with { Busy = true };
    static readonly EfficiencyFacts Off = Idle with { Enabled = false };

    static EfficiencyMachine Efficient()
    {
        var m = new EfficiencyMachine();
        m.Update(Idle, T0);
        Assert.True(m.Due(Idle, T0 + EfficiencyMachine.QuietPeriod).CheckAudio);
        Assert.True(m.AudioChecked(false, Idle, T0 + EfficiencyMachine.QuietPeriod).Enter);
        return m;
    }

    [Fact]
    public void Seen_or_busy_never_starts_waiting()
    {
        var m = new EfficiencyMachine();
        Assert.Equal(EfficiencyStep.None, m.Update(Seen, T0));
        Assert.Equal(EfficiencyStep.None, m.Update(Working, T0));
        Assert.Equal(EfficiencyStep.None, m.Update(Off, T0));
        Assert.Equal(EfficiencyState.Normal, m.State);
    }

    [Fact]
    public void Unseen_and_idle_waits_the_quiet_period_then_checks_audio_then_enters()
    {
        var m = new EfficiencyMachine();
        var s = m.Update(Idle, T0);
        Assert.Equal(EfficiencyMachine.QuietPeriod, s.Arm);
        Assert.Equal(EfficiencyState.Waiting, m.State);
        // A repeat update doesn't restart the period.
        Assert.Equal(TimeSpan.FromSeconds(6), m.Update(Idle, T0.AddSeconds(4)).Arm);
        // Fired early: arm for the rest.
        Assert.Equal(TimeSpan.FromSeconds(2), m.Due(Idle, T0.AddSeconds(8)).Arm);
        Assert.True(m.Due(Idle, T0.AddSeconds(10)).CheckAudio);
        Assert.Equal(EfficiencyState.CheckingAudio, m.State);
        var e = m.AudioChecked(false, Idle, T0.AddSeconds(10.1));
        Assert.True(e.Enter);
        Assert.Equal(EfficiencyState.Efficient, m.State);
        Assert.Equal(1, m.Entries);
        Assert.Equal(EfficiencyStep.None, m.Update(Idle, T0.AddSeconds(20)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(null)]
    public void Active_or_unknown_audio_keeps_normal_and_retries(bool? audio)
    {
        var m = new EfficiencyMachine();
        m.Update(Idle, T0);
        m.Due(Idle, T0.AddSeconds(10));
        var s = m.AudioChecked(audio, Idle, T0.AddSeconds(10));
        Assert.False(s.Enter);
        Assert.Equal(EfficiencyMachine.AudioRetry, s.Arm);
        Assert.Equal(EfficiencyState.Waiting, m.State);
        Assert.True(m.Due(Idle, T0.AddSeconds(40)).CheckAudio);
    }

    [Fact]
    public void Becoming_seen_while_waiting_cancels()
    {
        var m = new EfficiencyMachine();
        m.Update(Idle, T0);
        var s = m.Update(Seen, T0.AddSeconds(3));
        Assert.False(s.Exit);
        Assert.Null(s.Arm);
        Assert.Equal(EfficiencyState.Normal, m.State);
        // The stale timer firing later does nothing.
        Assert.False(m.Due(Seen, T0.AddSeconds(10)).CheckAudio);
        // Unseen again: a fresh full period.
        Assert.Equal(EfficiencyMachine.QuietPeriod, m.Update(Idle, T0.AddSeconds(5)).Arm);
    }

    [Fact]
    public void A_change_during_the_audio_check_wins()
    {
        var m = new EfficiencyMachine();
        m.Update(Idle, T0);
        m.Due(Idle, T0.AddSeconds(10));
        m.Update(Seen, T0.AddSeconds(10.05)); // a window came back while the check ran
        Assert.Equal(EfficiencyStep.None, m.AudioChecked(false, Seen, T0.AddSeconds(10.1)));
        Assert.Equal(EfficiencyState.Normal, m.State);
        Assert.Equal(0, m.Entries);

        var w = new EfficiencyMachine();
        w.Update(Idle, T0);
        w.Due(Idle, T0.AddSeconds(10));
        w.Wake(Idle, T0.AddSeconds(10.05)); // an Edges touch meanwhile
        Assert.False(w.AudioChecked(false, Idle, T0.AddSeconds(10.1)).Enter);
        Assert.Equal(EfficiencyState.Waiting, w.State);
    }

    [Fact]
    public void Seen_busy_or_disabled_exits_at_once()
    {
        foreach (var f in new[] { Seen, Working, Off })
        {
            var m = Efficient();
            var s = m.Update(f, T0.AddMinutes(1));
            Assert.True(s.Exit);
            Assert.Equal(EfficiencyState.Normal, m.State);
            Assert.Equal(1, m.Exits);
        }
    }

    [Fact]
    public void Wake_exits_and_restarts_the_quiet_period()
    {
        var m = Efficient();
        var s = m.Wake(Idle, T0.AddMinutes(1));
        Assert.True(s.Exit);
        Assert.Equal(EfficiencyMachine.QuietPeriod, s.Arm);
        Assert.Equal(EfficiencyState.Waiting, m.State);
        Assert.Equal(T0.AddMinutes(1) + EfficiencyMachine.QuietPeriod, m.DueAt);
        // And re-enters after another quiet period.
        Assert.True(m.Due(Idle, T0.AddMinutes(1).AddSeconds(10)).CheckAudio);
        Assert.True(m.AudioChecked(false, Idle, T0.AddMinutes(1).AddSeconds(10)).Enter);
        Assert.Equal(2, m.Entries);
        Assert.Equal(1, m.Exits);
    }

    [Fact]
    public void Wake_while_waiting_restarts_without_an_exit()
    {
        var m = new EfficiencyMachine();
        m.Update(Idle, T0);
        var s = m.Wake(Idle, T0.AddSeconds(8));
        Assert.False(s.Exit);
        Assert.Equal(T0.AddSeconds(18), m.DueAt);
        Assert.Equal(0, m.Exits);
        // Wake while seen: nothing to do.
        var n = new EfficiencyMachine();
        Assert.Equal(EfficiencyStep.None, n.Wake(Seen, T0));
    }

    [Fact]
    public void Transitions_are_logged_by_count()
    {
        Assert.True(EfficiencyMachine.ShouldLog(1));
        Assert.True(EfficiencyMachine.ShouldLog(3));
        Assert.False(EfficiencyMachine.ShouldLog(4));
        Assert.False(EfficiencyMachine.ShouldLog(49));
        Assert.True(EfficiencyMachine.ShouldLog(50));
        Assert.True(EfficiencyMachine.ShouldLog(100));
    }
}

public class BusyRegistryTests
{
    [Fact]
    public void Scopes_and_holds_count_and_raise_events_on_the_calling_thread()
    {
        var b = new BusyRegistry();
        var entered = new List<string>();
        int idle = 0;
        b.Entered += r => entered.Add(r);
        b.Idle += () => idle++;
        var a = b.Enter("download");
        var owner = new object();
        b.Set(owner, "music playing", true);
        b.Set(owner, "music playing", true); // idempotent
        Assert.Equal(2, b.Count);
        Assert.Equal(new[] { "download", "music playing" }, entered);
        Assert.Contains("download", b.Reasons);
        a.Dispose();
        a.Dispose(); // twice is fine
        Assert.Equal(0, idle);
        Assert.True(b.Any);
        b.Set(owner, "music playing", false);
        Assert.Equal(1, idle);
        Assert.False(b.Any);
        b.Set(owner, "music playing", false); // never entered: nothing
        Assert.Equal(1, idle);
    }

    [Fact]
    public void Concurrent_scopes_balance()
    {
        var b = new BusyRegistry();
        Parallel.For(0, 200, i => { using (b.Enter("job " + i)) { } });
        Assert.Equal(0, b.Count);
    }
}

public class AudioIdleTests
{
    static readonly DateTime T0 = new(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Playing_never_arms()
    {
        var t = new AudioIdleTracker();
        Assert.Null(t.Update(playing: true, loaded: true, AudioSourceKind.Local, T0));
        Assert.False(t.ShouldRelease(true, true, T0.AddMinutes(5)));
    }

    [Fact]
    public void Paused_local_file_releases_after_five_seconds()
    {
        var t = new AudioIdleTracker();
        Assert.Equal(AudioIdleTracker.LocalDelay, t.Update(false, true, AudioSourceKind.Local, T0));
        // Another state change while still paused doesn't restart the wait.
        Assert.Equal(TimeSpan.FromSeconds(3), t.Update(false, true, AudioSourceKind.Local, T0.AddSeconds(2)));
        Assert.False(t.ShouldRelease(false, true, T0.AddSeconds(4)));
        Assert.True(t.ShouldRelease(false, true, T0.AddSeconds(5)));
        t.MarkReleased();
        Assert.True(t.Released);
        Assert.Equal(1, t.Releases);
        // Released: nothing more to arm until it plays again.
        Assert.Null(t.Update(false, true, AudioSourceKind.Local, T0.AddSeconds(6)));
        Assert.False(t.ShouldRelease(false, true, T0.AddSeconds(30)));
    }

    [Fact]
    public void Playing_again_resets_the_wait()
    {
        var t = new AudioIdleTracker();
        t.Update(false, true, AudioSourceKind.Local, T0);
        t.Update(true, true, AudioSourceKind.Local, T0.AddSeconds(4));
        Assert.False(t.ShouldRelease(false, true, T0.AddSeconds(5)));
        Assert.Equal(AudioIdleTracker.LocalDelay, t.Update(false, true, AudioSourceKind.Local, T0.AddSeconds(6)));
        Assert.True(t.ShouldRelease(false, true, T0.AddSeconds(11)));
    }

    [Fact]
    public void Streams_wait_longer()
    {
        var t = new AudioIdleTracker();
        Assert.Equal(AudioIdleTracker.StreamDelay, t.Update(false, true, AudioSourceKind.Stream, T0));
        Assert.False(t.ShouldRelease(false, true, T0.AddSeconds(5)));
        Assert.True(t.ShouldRelease(false, true, T0 + AudioIdleTracker.StreamDelay));
    }

    [Fact]
    public void Nothing_loaded_or_not_allowed_keeps_it()
    {
        var t = new AudioIdleTracker();
        Assert.Null(t.Update(false, false, AudioSourceKind.Local, T0));
        Assert.Null(t.Update(false, true, AudioSourceKind.Local, T0, allowed: false));
        Assert.False(t.ShouldRelease(false, true, T0.AddMinutes(1), allowed: false));
        // Allowed later: the wait starts then.
        Assert.Equal(AudioIdleTracker.LocalDelay, t.Update(false, true, AudioSourceKind.Local, T0.AddSeconds(20)));
        Assert.False(t.ShouldRelease(false, true, T0.AddSeconds(21)));
    }

    [Fact]
    public void Restored_after_release_can_release_again()
    {
        var t = new AudioIdleTracker();
        t.Update(false, true, AudioSourceKind.Local, T0);
        t.MarkReleased();
        t.MarkRestored(); // reopened paused (ready to play)
        Assert.False(t.Released);
        Assert.Equal(AudioIdleTracker.LocalDelay, t.Update(false, true, AudioSourceKind.Local, T0.AddSeconds(10)));
        Assert.True(t.ShouldRelease(false, true, T0.AddSeconds(15)));
    }

    [Fact]
    public void Timer_ledger_pairs_begin_and_end()
    {
        var l = new TimerResolutionLedger();
        var a = new object();
        var b = new object();
        Assert.Equal(1, l.Set(a, true));
        Assert.Equal(0, l.Set(a, true));
        Assert.Equal(1, l.Set(b, true));
        Assert.Equal(2, l.Held);
        Assert.Equal(-1, l.Set(a, false));
        Assert.Equal(0, l.Set(a, false));
        Assert.Equal(-1, l.Set(b, false));
        Assert.Equal(0, l.Held);
    }
}

public class FieldPresenceDelayTests
{
    [Fact]
    public void Next_change_is_known_so_no_polling_is_needed()
    {
        var p = new FieldPresence { ShowDelayMs = 100, HideDelayMs = 300 };
        Assert.Null(p.NextChangeAt); // nothing focused, nothing shown
        p.Focus("a", 1000);
        Assert.Equal(1100, p.NextChangeAt);
        Assert.True(p.Tick(1100));
        Assert.Null(p.NextChangeAt); // shown: only an event changes it now
        p.Focus(null, 2000);
        Assert.Equal(2300, p.NextChangeAt);
        Assert.True(p.Tick(2300));
        Assert.False(p.Visible);
        Assert.Null(p.NextChangeAt);
        p.Focus("b", 3000);
        p.HardwareKey();
        Assert.Null(p.NextChangeAt); // suppressed for this field
    }
}
