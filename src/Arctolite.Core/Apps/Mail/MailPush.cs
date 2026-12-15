namespace Arctolite.Core.Apps.Mail;

/// <summary>How an account's inbox learns about new mail.</summary>
public enum MailWatchMode
{
    /// <summary>A dedicated connection waits in IMAP IDLE: the server tells us at once (cheap, instant).</summary>
    Idle,
    /// <summary>No push (turned off, or the server can't IDLE): the window's timer checks every few minutes.</summary>
    Poll,
}

/// <summary>What a folder sync must ask the server for (see <see cref="MailChangePlanner"/>).</summary>
public enum MailFlagSync
{
    /// <summary>Nothing changed (same HIGHESTMODSEQ), or nothing is cached.</summary>
    None,
    /// <summary>CONDSTORE: only the flags that changed since the cached mod-sequence (FETCH … CHANGEDSINCE).</summary>
    ChangedSince,
    /// <summary>No CONDSTORE: every cached message's flags (this also reveals deletions).</summary>
    All,
}

/// <summary>A folder as the server reports it on SELECT.</summary>
/// <param name="UidNext">UIDNEXT, when the server sent it (null: unknown, so new mail is always asked for).</param>
/// <param name="HighestModSeq">HIGHESTMODSEQ (0: the server has no CONDSTORE).</param>
public readonly record struct MailFolderState(uint UidValidity, uint? UidNext, ulong HighestModSeq, int Count);

/// <summary>The commands one folder sync needs.</summary>
public sealed record MailSyncPlan
{
    /// <summary>The folder is empty on the server: forget the cache.</summary>
    public bool Empty { get; init; }
    /// <summary>First download (or UIDVALIDITY changed): start over with the newest messages by sequence number.</summary>
    public bool Initial { get; init; }
    /// <summary>Fetch headers of messages with UID ≥ <see cref="FetchFromUid"/>.</summary>
    public bool FetchNew { get; init; }
    public uint FetchFromUid { get; init; }
    public MailFlagSync Flags { get; init; }
    /// <summary>For <see cref="MailFlagSync.ChangedSince"/>: the cached HIGHESTMODSEQ.</summary>
    public ulong ChangedSince { get; init; }

    /// <summary>Nothing at all to fetch (an unchanged folder costs one SELECT).</summary>
    public bool NothingToFetch => !Empty && !Initial && !FetchNew && Flags == MailFlagSync.None;
}

/// <summary>
/// 3.19: works out the smallest set of IMAP requests that brings a cached folder up to date, from the cached UIDs /
/// HIGHESTMODSEQ / message count and what the server reports on SELECT (UIDNEXT, HIGHESTMODSEQ with CONDSTORE, EXISTS).
/// Pure and unit-tested; MailAccountClient.Sync carries the plan out.
/// </summary>
public static class MailChangePlanner
{
    public static MailSyncPlan Plan(FolderCache cache, MailFolderState server, bool condStore)
    {
        if (server.Count <= 0) return new MailSyncPlan { Empty = true };
        if (cache.UidValidity != server.UidValidity || cache.HighestUid == 0)
            return new MailSyncPlan { Initial = true };
        // UIDs only grow: when UIDNEXT is no further than one past the newest cached UID, nothing new arrived.
        bool fetchNew = server.UidNext is not { } next || next > cache.HighestUid + 1;
        var flags = MailFlagSync.None;
        ulong since = 0;
        if (cache.Headers.Count > 0)
        {
            if (condStore && cache.HighestModSeq > 0 && server.HighestModSeq > 0)
            {
                if (server.HighestModSeq != cache.HighestModSeq) { flags = MailFlagSync.ChangedSince; since = cache.HighestModSeq; }
            }
            else flags = MailFlagSync.All;
        }
        return new MailSyncPlan { FetchNew = fetchNew, FetchFromUid = cache.HighestUid + 1, Flags = flags, ChangedSince = since };
    }

    /// <summary>
    /// How many of the previously known messages were deleted since the last sync: the old count plus the new ones
    /// fetched, minus what the server has now. Any non-zero answer (negative means the old count was stale) asks for a
    /// UID check of the cached messages; zero means nothing cached went away.
    /// </summary>
    public static int Expunged(int cachedServerCount, int freshCount, int serverCount) => cachedServerCount + freshCount - serverCount;

    /// <summary>Whether the cached UIDs must be checked against the server for deletions.</summary>
    public static bool NeedsDeletionCheck(MailSyncPlan plan, int cachedServerCount, int freshCount, int serverCount, bool hasCachedHeaders) =>
        hasCachedHeaders && !plan.Initial && !plan.Empty && plan.Flags != MailFlagSync.All && Expunged(cachedServerCount, freshCount, serverCount) != 0;
}

/// <summary>
/// 3.19 "Instant Mail with less battery": timing rules for IMAP IDLE push, its reconnects and the polling fallback.
/// Pure and unit-tested.
/// </summary>
public static class MailPushPolicy
{
    /// <summary>Polling fallback for inboxes without push (as in 3.18; the timer is a Critical ticker).</summary>
    public static readonly TimeSpan PollInterval = TimeSpan.FromMinutes(5);
    /// <summary>Folders other than the inbox (not pushed): refreshed on open and at most this often while shown.</summary>
    public static readonly TimeSpan OtherFolderInterval = TimeSpan.FromMinutes(15);
    /// <summary>A pushed inbox is synced by the timer anyway when it hasn't been for this long (a silent dead connection).</summary>
    public static readonly TimeSpan PushSafetyNet = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan BackoffMin = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan BackoffMax = TimeSpan.FromMinutes(5);
    /// <summary>RFC 2177: servers may drop IDLE after 30 minutes; re-issue well before.</summary>
    public static readonly TimeSpan DefaultIdleRestart = TimeSpan.FromMinutes(20);
    /// <summary>Gmail ends IDLE after about 10 minutes.</summary>
    public static readonly TimeSpan GmailIdleRestart = TimeSpan.FromMinutes(9);
    static readonly TimeSpan MinIdleRestart = TimeSpan.FromMinutes(1);
    /// <summary>Bodies of new mail are fetched ahead (instant opening) only up to this size each, and this many per change.</summary>
    public const long PrefetchMaxBytes = 256 * 1024;
    public const int PrefetchMaxMessages = 10;

    public static MailWatchMode Mode(bool pushEnabled, bool serverCanIdle) => pushEnabled && serverCanIdle ? MailWatchMode.Idle : MailWatchMode.Poll;

    public static bool IsGmail(string? host)
    {
        var h = (host ?? "").Trim().TrimEnd('.').ToLowerInvariant();
        return h is "gmail.com" or "googlemail.com" || h.EndsWith(".gmail.com", StringComparison.Ordinal) || h.EndsWith(".googlemail.com", StringComparison.Ordinal);
    }

    /// <summary>
    /// How long one IDLE may last before it's re-issued: 20 minutes (9 on Gmail), and a minute under a limit the
    /// server advertised, never under a minute.
    /// </summary>
    public static TimeSpan IdleRestart(string? host, TimeSpan? serverLimit = null)
    {
        var t = IsGmail(host) ? GmailIdleRestart : DefaultIdleRestart;
        if (serverLimit is { } lim && lim > TimeSpan.Zero)
        {
            var under = lim - TimeSpan.FromMinutes(1);
            if (under < t) t = under;
        }
        return t < MinIdleRestart ? MinIdleRestart : t;
    }

    /// <summary>
    /// The wait before reconnect attempt number <paramref name="failures"/> (1, 2, …): 1 s doubling to 5 minutes, spread
    /// ±20 % by <paramref name="jitter"/> (0…1; 0.5 is exact) so many PCs don't reconnect in step. A refused sign-in
    /// waits the maximum (retrying fast could lock the account).
    /// </summary>
    public static TimeSpan Backoff(int failures, double jitter = 0.5, bool authFailure = false)
    {
        if (authFailure) return BackoffMax;
        if (failures <= 0) return TimeSpan.Zero;
        double secs = BackoffMin.TotalSeconds * Math.Pow(2, Math.Min(failures - 1, 20));
        secs = Math.Min(secs, BackoffMax.TotalSeconds);
        secs *= 0.8 + 0.4 * Math.Clamp(jitter, 0, 1);
        secs = Math.Clamp(secs, BackoffMin.TotalSeconds, BackoffMax.TotalSeconds);
        return TimeSpan.FromSeconds(secs);
    }

    /// <summary>
    /// Whether the window's timer syncs this folder now: an inbox without live push every tick (the polling fallback),
    /// a pushed inbox only as a safety net, other folders on the slow schedule.
    /// </summary>
    public static bool ShouldSyncOnTick(bool isInbox, bool pushLive, DateTimeOffset? lastSynced, DateTimeOffset now)
    {
        var age = lastSynced is { } t ? now - t : TimeSpan.MaxValue;
        if (isInbox) return !pushLive || age >= PushSafetyNet;
        // Leave a little slack so a 5-minute ticker doesn't miss the 15-minute mark by a few milliseconds.
        return age >= OtherFolderInterval - TimeSpan.FromSeconds(30);
    }

    /// <summary>New mail's bodies may be fetched ahead of opening: not on a metered connection or battery saver, small messages only.</summary>
    public static bool MayPrefetchBody(long size, bool metered, bool energySaver) =>
        !metered && !energySaver && size > 0 && size <= PrefetchMaxBytes;
}

/// <summary>What the IDLE connection heard (several may come together).</summary>
[Flags]
public enum MailPushChange
{
    None = 0,
    /// <summary>EXISTS grew: new mail (or a message moved in).</summary>
    Count = 1,
    /// <summary>EXPUNGE / VANISHED: messages went away.</summary>
    Expunged = 2,
    /// <summary>FETCH FLAGS: read, flagged… changed elsewhere.</summary>
    Flags = 4,
    /// <summary>Reconnected after a drop, sleep or a network change: anything may have happened meanwhile.</summary>
    CatchUp = 8,
}
