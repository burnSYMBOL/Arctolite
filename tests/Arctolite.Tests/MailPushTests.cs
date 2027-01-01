using Arctolite.Core.Apps.Mail;

namespace Arctolite.Tests;

public class MailPushTests
{
    static FolderCache Cache(uint validity, uint highest, ulong modseq, int serverCount, params uint[] uids)
    {
        var c = new FolderCache { UidValidity = validity, HighestUid = highest, HighestModSeq = modseq, ServerCount = serverCount };
        foreach (var u in uids) c.Headers.Add(new MailHeader { Uid = u });
        return c;
    }

    // ── reconnect backoff ──

    [Fact]
    public void Backoff_DoublesFromOneSecondToFiveMinutes()
    {
        Assert.Equal(TimeSpan.Zero, MailPushPolicy.Backoff(0));
        Assert.Equal(TimeSpan.FromSeconds(1), MailPushPolicy.Backoff(1));
        Assert.Equal(TimeSpan.FromSeconds(2), MailPushPolicy.Backoff(2));
        Assert.Equal(TimeSpan.FromSeconds(4), MailPushPolicy.Backoff(3));
        Assert.Equal(TimeSpan.FromSeconds(256), MailPushPolicy.Backoff(9));
        Assert.Equal(TimeSpan.FromMinutes(5), MailPushPolicy.Backoff(10));
        Assert.Equal(TimeSpan.FromMinutes(5), MailPushPolicy.Backoff(1000));
    }

    [Fact]
    public void Backoff_JitterStaysWithinBounds()
    {
        Assert.Equal(12.8, MailPushPolicy.Backoff(5, 0).TotalSeconds, 3); // attempt 5 → 16 s, −20 %
        Assert.Equal(19.2, MailPushPolicy.Backoff(5, 1).TotalSeconds, 3); // +20 %
        Assert.Equal(TimeSpan.FromMinutes(5), MailPushPolicy.Backoff(12, 1)); // never above the cap
    }

    [Theory]
    [InlineData(1, 0.0)] [InlineData(1, 1.0)] [InlineData(4, 0.0)] [InlineData(4, 1.0)] [InlineData(12, 1.0)] [InlineData(12, 0.0)]
    public void Backoff_JitterNeverLeavesOneSecondToFiveMinutes(int failures, double jitter)
    {
        var t = MailPushPolicy.Backoff(failures, jitter);
        Assert.InRange(t, TimeSpan.FromSeconds(1), TimeSpan.FromMinutes(5));
        var exact = MailPushPolicy.Backoff(failures);
        Assert.InRange(t.TotalSeconds, Math.Max(1, exact.TotalSeconds * 0.8) - 0.001, Math.Min(300, exact.TotalSeconds * 1.2) + 0.001);
    }

    [Fact]
    public void Backoff_RefusedSignInWaitsTheMaximum() =>
        Assert.Equal(MailPushPolicy.BackoffMax, MailPushPolicy.Backoff(1, 0.5, authFailure: true));

    // ── re-IDLE timing ──

    [Fact]
    public void IdleRestart_TwentyMinutesByDefault_NineOnGmail()
    {
        Assert.Equal(TimeSpan.FromMinutes(20), MailPushPolicy.IdleRestart("imap.example.com"));
        Assert.Equal(TimeSpan.FromMinutes(20), MailPushPolicy.IdleRestart("outlook.office365.com"));
        Assert.Equal(TimeSpan.FromMinutes(9), MailPushPolicy.IdleRestart("imap.gmail.com"));
        Assert.Equal(TimeSpan.FromMinutes(9), MailPushPolicy.IdleRestart("IMAP.GoogleMail.com."));
        Assert.Equal(TimeSpan.FromMinutes(20), MailPushPolicy.IdleRestart("notgmail.com"));
        Assert.Equal(TimeSpan.FromMinutes(20), MailPushPolicy.IdleRestart(null));
        Assert.True(MailPushPolicy.IdleRestart("x") < TimeSpan.FromMinutes(29)); // RFC 2177
    }

    [Fact]
    public void IdleRestart_RespectsAServerLimit()
    {
        Assert.Equal(TimeSpan.FromMinutes(14), MailPushPolicy.IdleRestart("imap.example.com", TimeSpan.FromMinutes(15)));
        Assert.Equal(TimeSpan.FromMinutes(20), MailPushPolicy.IdleRestart("imap.example.com", TimeSpan.FromMinutes(60)));
        Assert.Equal(TimeSpan.FromMinutes(1), MailPushPolicy.IdleRestart("imap.example.com", TimeSpan.FromSeconds(30)));
    }

    // ── capability fallback and timer ──

    [Fact]
    public void Mode_PushNeedsTheSettingAndIdle()
    {
        Assert.Equal(MailWatchMode.Idle, MailPushPolicy.Mode(true, true));
        Assert.Equal(MailWatchMode.Poll, MailPushPolicy.Mode(true, false));
        Assert.Equal(MailWatchMode.Poll, MailPushPolicy.Mode(false, true));
        Assert.Equal(TimeSpan.FromMinutes(5), MailPushPolicy.PollInterval);
    }

    [Fact]
    public void Timer_PollsInboxWithoutPush_LeavesPushedInboxAlone()
    {
        var now = DateTimeOffset.UtcNow;
        Assert.True(MailPushPolicy.ShouldSyncOnTick(true, false, now.AddMinutes(-1), now));
        Assert.False(MailPushPolicy.ShouldSyncOnTick(true, true, now.AddMinutes(-10), now));
        Assert.True(MailPushPolicy.ShouldSyncOnTick(true, true, now.AddMinutes(-31), now)); // safety net
        Assert.True(MailPushPolicy.ShouldSyncOnTick(true, true, null, now));
    }

    [Fact]
    public void Timer_OtherFoldersOnASlowSchedule()
    {
        var now = DateTimeOffset.UtcNow;
        Assert.False(MailPushPolicy.ShouldSyncOnTick(false, false, now.AddMinutes(-5), now));
        Assert.False(MailPushPolicy.ShouldSyncOnTick(false, false, now.AddMinutes(-10), now));
        Assert.True(MailPushPolicy.ShouldSyncOnTick(false, false, now.AddMinutes(-15).AddSeconds(10), now)); // ticker jitter
        Assert.True(MailPushPolicy.ShouldSyncOnTick(false, false, null, now));
    }

    [Fact]
    public void Prefetch_NotOnMeteredOrSaver_SmallOnly()
    {
        Assert.True(MailPushPolicy.MayPrefetchBody(20_000, false, false));
        Assert.False(MailPushPolicy.MayPrefetchBody(20_000, true, false));
        Assert.False(MailPushPolicy.MayPrefetchBody(20_000, false, true));
        Assert.False(MailPushPolicy.MayPrefetchBody(5_000_000, false, false));
        Assert.False(MailPushPolicy.MayPrefetchBody(0, false, false));
    }

    // ── change ranges ──

    [Fact]
    public void Plan_FirstDownloadAndNewUidValidityStartOver()
    {
        Assert.True(MailChangePlanner.Plan(new FolderCache(), new MailFolderState(7, 100, 0, 50), false).Initial);
        var c = Cache(7, 90, 0, 50, 88, 89, 90);
        Assert.True(MailChangePlanner.Plan(c, new MailFolderState(8, 100, 0, 50), false).Initial);
        Assert.True(MailChangePlanner.Plan(c, new MailFolderState(7, 100, 0, 0), false).Empty);
    }

    [Fact]
    public void Plan_NewMailOnlyWhenUidNextMoved()
    {
        var c = Cache(7, 90, 0, 3, 88, 89, 90);
        var same = MailChangePlanner.Plan(c, new MailFolderState(7, 91, 0, 3), false);
        Assert.False(same.FetchNew);
        var moved = MailChangePlanner.Plan(c, new MailFolderState(7, 95, 0, 4), false);
        Assert.True(moved.FetchNew);
        Assert.Equal(91u, moved.FetchFromUid);
        // No UIDNEXT from the server: always ask.
        Assert.True(MailChangePlanner.Plan(c, new MailFolderState(7, null, 0, 3), false).FetchNew);
    }

    [Fact]
    public void Plan_WithoutCondStoreChecksAllFlags()
    {
        var c = Cache(7, 90, 0, 3, 88, 89, 90);
        var p = MailChangePlanner.Plan(c, new MailFolderState(7, 91, 0, 3), false);
        Assert.Equal(MailFlagSync.All, p.Flags);
        Assert.False(p.NothingToFetch);
    }

    [Fact]
    public void Plan_CondStoreFetchesOnlyChangedFlags()
    {
        var c = Cache(7, 90, 500, 3, 88, 89, 90);
        var unchanged = MailChangePlanner.Plan(c, new MailFolderState(7, 91, 500, 3), true);
        Assert.Equal(MailFlagSync.None, unchanged.Flags);
        Assert.True(unchanged.NothingToFetch);
        var changed = MailChangePlanner.Plan(c, new MailFolderState(7, 91, 512, 3), true);
        Assert.Equal(MailFlagSync.ChangedSince, changed.Flags);
        Assert.Equal(500ul, changed.ChangedSince);
        // CONDSTORE but no mod-sequence cached yet (first sync after the upgrade): all flags once.
        Assert.Equal(MailFlagSync.All, MailChangePlanner.Plan(Cache(7, 90, 0, 3, 90), new MailFolderState(7, 91, 512, 3), true).Flags);
    }

    [Fact]
    public void Expunged_FromCounts()
    {
        Assert.Equal(0, MailChangePlanner.Expunged(100, 2, 102));
        Assert.Equal(1, MailChangePlanner.Expunged(100, 2, 101));
        Assert.Equal(3, MailChangePlanner.Expunged(100, 0, 97));
        Assert.Equal(-1, MailChangePlanner.Expunged(100, 0, 101)); // stale count: check
    }

    [Fact]
    public void DeletionCheck_OnlyWhenCountsDisagreeAndFlagsDidNotCoverIt()
    {
        var c = Cache(7, 90, 500, 3, 88, 89, 90);
        var cond = MailChangePlanner.Plan(c, new MailFolderState(7, 91, 501, 2), true);
        Assert.True(MailChangePlanner.NeedsDeletionCheck(cond, 3, 0, 2, true));
        Assert.False(MailChangePlanner.NeedsDeletionCheck(cond, 3, 0, 3, true));
        var all = MailChangePlanner.Plan(Cache(7, 90, 0, 3, 88, 89, 90), new MailFolderState(7, 91, 0, 2), false);
        Assert.False(MailChangePlanner.NeedsDeletionCheck(all, 3, 0, 2, true)); // the full flag fetch already shows deletions
        Assert.False(MailChangePlanner.NeedsDeletionCheck(cond, 3, 0, 2, false));
    }

    [Fact]
    public void Settings_PushOnByDefault_AndForOldFiles()
    {
        Assert.True(new MailAccount().Push);
        var old = System.Text.Json.JsonSerializer.Deserialize<MailAccount>("{\"Email\":\"a@b.c\"}")!;
        Assert.True(old.Push);
        var cache = System.Text.Json.JsonSerializer.Deserialize<FolderCache>("{\"HighestUid\":5}")!;
        Assert.Equal(0ul, cache.HighestModSeq);
    }
}
