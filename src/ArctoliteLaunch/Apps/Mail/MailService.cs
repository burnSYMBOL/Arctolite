using System.Security.Cryptography;
using System.Text;
using Arctolite.Core.Apps.Mail;
using Arctolite.Core.Apps.News;
using Arctolite.Services;
using Arctolite.UI.Apps.News;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Net.Smtp;
using MailKit.Search;
using MailKit.Security;
using MimeKit;

namespace Arctolite.UI.Apps.Mail;

/// <summary>
/// Talks to one account's mail server (IMAP for reading, SMTP for sending) with MailKit. One connection does the
/// work (one request at a time); a second one waits for new mail in the inbox (IMAP IDLE) while a window is open.
/// Headers are cached per folder and messages on disk (bounded), so lists open instantly and work offline.
/// </summary>
public sealed class MailAccountClient : IAsyncDisposable
{
    public MailAccount Account { get; }
    readonly MailStore _store;
    readonly SemaphoreSlim _gate = new(1, 1);
    ImapClient? _imap;
    CancellationTokenSource? _idleStop;
    Task? _idleTask;

    public MailAccountClient(MailAccount account, MailStore store)
    {
        Account = account;
        _store = store;
    }

    static SecureSocketOptions Socket(MailSecurity s) => s switch
    {
        MailSecurity.SslOnConnect => SecureSocketOptions.SslOnConnect,
        MailSecurity.StartTls => SecureSocketOptions.StartTls,
        MailSecurity.None => SecureSocketOptions.None,
        _ => SecureSocketOptions.Auto,
    };

    async Task Authenticate(MailService service, Func<SaslMechanism, CancellationToken, Task> sasl, Func<string, string, CancellationToken, Task> password, CancellationToken ct)
    {
        var a = Account;
        if (a.Auth == MailAuth.Password)
        {
            var secret = MailSecrets.Load(a.Id);
            if (string.IsNullOrEmpty(secret.Password)) throw new MailAuthException($"The password for {a.Email} is missing. Edit the account to enter it again.");
            await password(a.UserName.Length > 0 ? a.UserName : a.Email, secret.Password, ct);
        }
        else
        {
            var token = await MailOAuth.AccessToken(a, _store.Settings, ct);
            await sasl(new SaslMechanismOAuth2(a.UserName.Length > 0 ? a.UserName : a.Email, token), ct);
        }
    }

    async Task<ImapClient> Connect(CancellationToken ct)
    {
        var c = new ImapClient { Timeout = 60_000 };
        try
        {
            await c.ConnectAsync(Account.ImapHost, Account.ImapPort, Socket(Account.ImapSecurity), ct);
            await Authenticate(MailService.Instance, (m, t) => c.AuthenticateAsync(m, t), (u, p, t) => c.AuthenticateAsync(u, p, t), ct);
            return c;
        }
        catch
        {
            c.Dispose();
            throw;
        }
    }

    /// <summary>Runs one job on the working connection (connecting or reconnecting when needed).</summary>
    async Task<T> Use<T>(Func<ImapClient, Task<T>> job, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        // 3.19 hook: active network work (not IDLE waiting) tells the process-wide busy registry, when one is wired up.
        using var busy = MailService.BeginBusy("mail");
        try
        {
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    if (_imap is null || !_imap.IsConnected || !_imap.IsAuthenticated)
                    {
                        _imap?.Dispose();
                        _imap = null;
                        _imap = await Connect(ct);
                    }
                    return await job(_imap);
                }
                catch (Exception ex) when (attempt == 0 && ex is IOException or ServiceNotConnectedException or ImapProtocolException or System.Net.Sockets.SocketException && !ct.IsCancellationRequested)
                {
                    // The server dropped the connection (sleep, network change): reconnect once.
                    Log.Info($"Mail {Account.Email}: reconnecting ({ex.GetType().Name})");
                    try { _imap?.Dispose(); } catch { }
                    _imap = null;
                }
            }
        }
        finally { _gate.Release(); }
    }

    Task Use(Func<ImapClient, Task> job, CancellationToken ct = default) => Use(async c => { await job(c); return true; }, ct);

    /// <summary>Checks that the settings work (signs in and out).</summary>
    public static async Task Test(MailAccount a, MailStore store, CancellationToken ct)
    {
        var client = new MailAccountClient(a, store);
        using var imap = await client.Connect(ct);
        await imap.DisconnectAsync(true, ct);
        using var smtp = new SmtpClient { Timeout = 30_000 };
        await smtp.ConnectAsync(a.SmtpHost, a.SmtpPort, Socket(a.SmtpSecurity), ct);
        await client.Authenticate(MailService.Instance, (m, t) => smtp.AuthenticateAsync(m, t), (u, p, t) => smtp.AuthenticateAsync(u, p, t), ct);
        await smtp.DisconnectAsync(true, ct);
    }

    // ───────── folders ─────────

    static FolderRole RoleOf(IMailFolder f)
    {
        var a = f.Attributes;
        if (f.FullName.Equals("INBOX", StringComparison.OrdinalIgnoreCase) || a.HasFlag(FolderAttributes.Inbox)) return FolderRole.Inbox;
        if (a.HasFlag(FolderAttributes.Sent)) return FolderRole.Sent;
        if (a.HasFlag(FolderAttributes.Drafts)) return FolderRole.Drafts;
        if (a.HasFlag(FolderAttributes.Trash)) return FolderRole.Trash;
        if (a.HasFlag(FolderAttributes.Junk)) return FolderRole.Junk;
        if (a.HasFlag(FolderAttributes.Archive)) return FolderRole.Archive;
        if (a.HasFlag(FolderAttributes.All)) return FolderRole.All;
        if (a.HasFlag(FolderAttributes.Flagged)) return FolderRole.Flagged;
        return MailFolderInfo.RoleFromName(f.FullName);
    }

    /// <summary>Lists the account's folders with unread counts (and caches the list).</summary>
    public Task<List<MailFolderInfo>> ListFolders(CancellationToken ct = default) => Use(async c =>
    {
        var list = new List<MailFolderInfo>();
        var ns = c.PersonalNamespaces.Count > 0 ? c.PersonalNamespaces[0] : new FolderNamespace('/', "");
        var folders = await c.GetFoldersAsync(ns, StatusItems.Unread, false, ct);
        if (!folders.Any(f => f.FullName.Equals("INBOX", StringComparison.OrdinalIgnoreCase)))
        {
            await c.Inbox.StatusAsync(StatusItems.Unread, ct);
            folders = folders.Prepend(c.Inbox).ToList();
        }
        foreach (var f in folders)
        {
            if (f.Attributes.HasFlag(FolderAttributes.NoSelect) || f.Attributes.HasFlag(FolderAttributes.NonExistent)) continue;
            int depth = f.DirectorySeparator == '\0' ? 0 : f.FullName.Count(ch => ch == f.DirectorySeparator);
            list.Add(new MailFolderInfo { FullName = f.FullName, Name = f.FullName.Equals("INBOX", StringComparison.OrdinalIgnoreCase) ? "Inbox" : f.Name, Role = RoleOf(f), Unread = f.Unread, Depth = depth });
        }
        // Gmail's "[Gmail]" parent isn't a real folder: don't indent its children under nothing.
        foreach (var f in list.Where(x => x.FullName.StartsWith("[Gmail]", StringComparison.OrdinalIgnoreCase) || x.FullName.StartsWith("[Google Mail]", StringComparison.OrdinalIgnoreCase))) f.Depth = 0;
        list = list.OrderBy(f => MailFolderInfo.Order(f.Role)).ThenBy(f => f.FullName, StringComparer.CurrentCultureIgnoreCase).ToList();
        _store.SaveFolders(Account.Id, list);
        return list;
    }, ct);

    public MailFolderInfo? Folder(FolderRole role) => _store.Folders(Account.Id).FirstOrDefault(f => f.Role == role);

    static readonly IFetchRequest SummaryRequest = new FetchRequest(MessageSummaryItems.UniqueId | MessageSummaryItems.Envelope | MessageSummaryItems.Flags |
        MessageSummaryItems.InternalDate | MessageSummaryItems.Size | MessageSummaryItems.BodyStructure | MessageSummaryItems.References | MessageSummaryItems.PreviewText);
    static readonly IFetchRequest FlagsRequest = new FetchRequest(MessageSummaryItems.UniqueId | MessageSummaryItems.Flags);

    MailHeader ToHeader(IMessageSummary s, string folder)
    {
        var env = s.Envelope;
        var from = env?.From.Mailboxes.FirstOrDefault();
        var flags = s.Flags ?? MessageFlags.None;
        bool attachments = false;
        try { attachments = s.Attachments?.Any() == true; } catch { }
        return new MailHeader
        {
            AccountId = Account.Id, Folder = folder, Uid = s.UniqueId.Id,
            MessageId = env?.MessageId, InReplyTo = env?.InReplyTo,
            References = s.References?.Count > 0 ? s.References.Take(30).ToList() : null,
            FromName = from?.Name ?? "", FromAddress = from?.Address ?? "",
            To = string.Join(", ", (env?.To.Mailboxes ?? Enumerable.Empty<MailboxAddress>()).Select(m => string.IsNullOrEmpty(m.Name) ? m.Address : m.Name).Take(6)),
            Subject = env?.Subject ?? "",
            Preview = HtmlText.Collapse(s.PreviewText ?? ""),
            Date = env?.Date ?? s.InternalDate ?? DateTimeOffset.Now,
            Seen = flags.HasFlag(MessageFlags.Seen), Flagged = flags.HasFlag(MessageFlags.Flagged), Answered = flags.HasFlag(MessageFlags.Answered),
            HasAttachments = attachments, Size = s.Size ?? 0,
        };
    }

    /// <summary>
    /// Brings a folder's cached headers up to date with as little traffic as possible (3.19, <see cref="MailChangePlanner"/>):
    /// new messages only when UIDNEXT moved past the newest cached UID, flags only when HIGHESTMODSEQ moved (CONDSTORE:
    /// just the changed ones), deletions only when the message count says some went away. An unchanged folder costs one
    /// SELECT and isn't written to disk. A recreated folder (new UIDVALIDITY) starts over. Returns how many new messages arrived.
    /// </summary>
    public Task<int> Sync(string folderName, CancellationToken ct = default) => Use(async c =>
    {
        var cache = _store.Cache(Account.Id, folderName);
        var folder = await c.GetFolderAsync(folderName, ct);
        await folder.OpenAsync(FolderAccess.ReadOnly, ct);
        try
        {
            int max = Math.Clamp(_store.Settings.CachePerFolder, 50, 5000);
            int added = 0;
            bool condStore = c.Capabilities.HasFlag(ImapCapabilities.CondStore) && folder.HighestModSeq > 0;
            var server = new MailFolderState(folder.UidValidity, folder.UidNext?.Id, folder.HighestModSeq, folder.Count);
            var plan = MailChangePlanner.Plan(cache, server, condStore);
            if (plan.NothingToFetch && MailChangePlanner.Expunged(cache.ServerCount, 0, folder.Count) == 0 && cache.HighestModSeq == (condStore ? folder.HighestModSeq : 0))
            {
                cache.Synced = DateTimeOffset.UtcNow; // nothing changed: no disk write, no redraw
                return 0;
            }
            if (plan.Empty) { cache.Headers.Clear(); cache.HighestUid = 0; cache.UidValidity = folder.UidValidity; }
            else
            {
                if (plan.Initial) { cache.Headers.Clear(); cache.HighestUid = 0; cache.UidValidity = folder.UidValidity; }
                var oldUids = cache.Headers.Select(h => h.Uid).ToList();
                IList<IMessageSummary> fresh = Array.Empty<IMessageSummary>();
                if (plan.Initial) fresh = await folder.FetchAsync(Math.Max(0, folder.Count - max), folder.Count - 1, SummaryRequest, ct);
                else if (plan.FetchNew) fresh = await folder.FetchAsync(new UniqueIdRange(new UniqueId(folder.UidValidity, plan.FetchFromUid), UniqueId.MaxValue), SummaryRequest, ct);
                var known = oldUids.ToHashSet();
                int newCount = 0;
                foreach (var s in fresh)
                {
                    // "n:*" also returns the newest message when nothing is above n: skip what's known.
                    if (known.Contains(s.UniqueId.Id)) continue;
                    if (!plan.Initial && s.UniqueId.Id < plan.FetchFromUid) continue;
                    newCount++;
                    var h = ToHeader(s, folderName);
                    cache.Headers.Add(h);
                    if (!plan.Initial || fresh.Count < 5) added++;
                    _store.Addresses.Seen(h.FromName, h.FromAddress, h.Date);
                }
                if (plan.Initial) added = 0; // first download: nothing is "new"
                // Flags (and, without CONDSTORE, deletions) for what was cached.
                if (oldUids.Count > 0 && plan.Flags != MailFlagSync.None)
                {
                    var uids = oldUids.Select(u => new UniqueId(folder.UidValidity, u)).ToList();
                    var request = plan.Flags == MailFlagSync.ChangedSince
                        ? new FetchRequest(MessageSummaryItems.UniqueId | MessageSummaryItems.Flags | MessageSummaryItems.ModSeq) { ChangedSince = plan.ChangedSince }
                        : FlagsRequest;
                    var flags = await folder.FetchAsync(uids, request, ct);
                    var byUid = new Dictionary<uint, IMessageSummary>();
                    foreach (var f in flags) byUid[f.UniqueId.Id] = f;
                    var oldSet = known;
                    if (plan.Flags == MailFlagSync.All) cache.Headers.RemoveAll(h => oldSet.Contains(h.Uid) && !byUid.ContainsKey(h.Uid));
                    foreach (var h in cache.Headers)
                    {
                        if (!byUid.TryGetValue(h.Uid, out var f) || f.Flags is not { } fl) continue;
                        h.Seen = fl.HasFlag(MessageFlags.Seen);
                        h.Flagged = fl.HasFlag(MessageFlags.Flagged);
                        h.Answered = fl.HasFlag(MessageFlags.Answered);
                    }
                }
                // Deletions when only the count shows them (CONDSTORE path or flags unchanged): one UID SEARCH.
                if (MailChangePlanner.NeedsDeletionCheck(plan, cache.ServerCount, newCount, folder.Count, oldUids.Count > 0))
                {
                    var still = await folder.SearchAsync(SearchQuery.Uids(oldUids.Select(u => new UniqueId(folder.UidValidity, u)).ToList()), ct);
                    var alive = still.Select(u => u.Id).ToHashSet();
                    var oldSet = known;
                    cache.Headers.RemoveAll(h => oldSet.Contains(h.Uid) && !alive.Contains(h.Uid));
                }
                cache.HighestUid = cache.Headers.Count == 0 ? 0 : Math.Max(cache.HighestUid, cache.Headers.Max(h => h.Uid));
            }
            cache.HighestModSeq = condStore ? folder.HighestModSeq : 0;
            cache.ServerCount = folder.Count;
            // Older messages loaded by scrolling stay (up to a limit); only the cache's growth from new mail is trimmed.
            cache.Trim(Math.Min(10_000, Math.Max(max, cache.LoadedOlder)));
            cache.Unread = cache.Headers.Count(h => !h.Seen);
            cache.Synced = DateTimeOffset.UtcNow;
            _store.SaveCache(Account.Id, folderName, cache);
            return added;
        }
        finally { try { await folder.CloseAsync(false, ct); } catch { } }
    }, ct);

    /// <summary>Downloads older messages than the oldest one cached (scrolling past the end of the list).</summary>
    public Task<int> LoadOlder(string folderName, int count, CancellationToken ct = default) => Use(async c =>
    {
        var cache = _store.Cache(Account.Id, folderName);
        if (cache.Headers.Count == 0) return 0;
        var folder = await c.GetFolderAsync(folderName, ct);
        await folder.OpenAsync(FolderAccess.ReadOnly, ct);
        try
        {
            uint oldest = cache.Headers.Min(h => h.Uid);
            if (oldest <= 1) return 0;
            var uids = await folder.SearchAsync(SearchQuery.Uids(new UniqueIdRange(new UniqueId(folder.UidValidity, 1), new UniqueId(folder.UidValidity, oldest - 1))), ct);
            var pick = uids.OrderByDescending(u => u.Id).Take(count).ToList();
            if (pick.Count == 0) return 0;
            var fresh = await folder.FetchAsync(pick, SummaryRequest, ct);
            foreach (var s in fresh) cache.Headers.Add(ToHeader(s, folderName));
            cache.LoadedOlder = cache.Headers.Count;
            _store.SaveCache(Account.Id, folderName, cache);
            return fresh.Count;
        }
        finally { try { await folder.CloseAsync(false, ct); } catch { } }
    }, ct);

    /// <summary>The whole message (from the disk cache, or downloaded and cached).</summary>
    public async Task<MimeMessage> GetMessage(MailHeader h, CancellationToken ct = default)
    {
        var cached = _store.LoadBody(h);
        if (cached is not null) return cached;
        var msg = await Use(async c =>
        {
            var folder = await c.GetFolderAsync(h.Folder, ct);
            await folder.OpenAsync(FolderAccess.ReadOnly, ct);
            try { return await folder.GetMessageAsync(new UniqueId(folder.UidValidity, h.Uid), ct); }
            finally { try { await folder.CloseAsync(false, ct); } catch { } }
        }, ct);
        _store.SaveBody(h, msg);
        return msg;
    }

    /// <summary>Adds or removes flags (read, flagged, answered) on the server and in the cache.</summary>
    public async Task SetFlags(IReadOnlyList<MailHeader> headers, MessageFlags flags, bool on, CancellationToken ct = default)
    {
        foreach (var group in headers.GroupBy(h => h.Folder))
        {
            await Use(async c =>
            {
                var folder = await c.GetFolderAsync(group.Key, ct);
                await folder.OpenAsync(FolderAccess.ReadWrite, ct);
                try
                {
                    var uids = group.Select(h => new UniqueId(folder.UidValidity, h.Uid)).ToList();
                    var request = new StoreFlagsRequest(on ? StoreAction.Add : StoreAction.Remove, flags) { Silent = true };
                    await folder.StoreAsync(uids, request, ct);
                }
                finally { try { await folder.CloseAsync(false, ct); } catch { } }
            }, ct);
            var cache = _store.Cache(Account.Id, group.Key);
            cache.Unread = cache.Headers.Count(h => !h.Seen);
            _store.SaveCache(Account.Id, group.Key, cache);
        }
    }

    /// <summary>Moves messages to another folder (Archive, Trash, Junk or any). They leave the cache of their folder.</summary>
    public async Task Move(IReadOnlyList<MailHeader> headers, string target, CancellationToken ct = default)
    {
        foreach (var group in headers.GroupBy(h => h.Folder))
        {
            if (group.Key == target) continue;
            await Use(async c =>
            {
                var folder = await c.GetFolderAsync(group.Key, ct);
                var dest = await c.GetFolderAsync(target, ct);
                await folder.OpenAsync(FolderAccess.ReadWrite, ct);
                try { await folder.MoveToAsync(group.Select(h => new UniqueId(folder.UidValidity, h.Uid)).ToList(), dest, ct); }
                finally { try { await folder.CloseAsync(false, ct); } catch { } }
            }, ct);
            Forget(group.Key, group.ToList());
        }
    }

    /// <summary>Deletes for good (used in Trash, or when there's no Trash folder).</summary>
    public async Task DeleteForever(IReadOnlyList<MailHeader> headers, CancellationToken ct = default)
    {
        foreach (var group in headers.GroupBy(h => h.Folder))
        {
            await Use(async c =>
            {
                var folder = await c.GetFolderAsync(group.Key, ct);
                await folder.OpenAsync(FolderAccess.ReadWrite, ct);
                try
                {
                    var uids = group.Select(h => new UniqueId(folder.UidValidity, h.Uid)).ToList();
                    await folder.StoreAsync(uids, new StoreFlagsRequest(StoreAction.Add, MessageFlags.Deleted) { Silent = true }, ct);
                    if (c.Capabilities.HasFlag(ImapCapabilities.UidPlus)) await folder.ExpungeAsync(uids, ct);
                    else await folder.ExpungeAsync(ct);
                }
                finally { try { await folder.CloseAsync(false, ct); } catch { } }
            }, ct);
            Forget(group.Key, group.ToList());
        }
    }

    void Forget(string folder, List<MailHeader> gone)
    {
        var cache = _store.Cache(Account.Id, folder);
        var keys = gone.Select(h => h.Uid).ToHashSet();
        cache.Headers.RemoveAll(h => keys.Contains(h.Uid));
        cache.Unread = cache.Headers.Count(h => !h.Seen);
        _store.SaveCache(Account.Id, folder, cache);
    }

    /// <summary>Searches a folder on the server (subject, people and text). Returns the newest matches.</summary>
    public Task<List<MailHeader>> Search(string folderName, string text, int max = 100, CancellationToken ct = default) => Use(async c =>
    {
        var folder = await c.GetFolderAsync(folderName, ct);
        await folder.OpenAsync(FolderAccess.ReadOnly, ct);
        try
        {
            var q = SearchQuery.SubjectContains(text).Or(SearchQuery.FromContains(text)).Or(SearchQuery.ToContains(text)).Or(SearchQuery.BodyContains(text));
            var uids = await folder.SearchAsync(q, ct);
            var pick = uids.OrderByDescending(u => u.Id).Take(max).ToList();
            if (pick.Count == 0) return new List<MailHeader>();
            var found = await folder.FetchAsync(pick, SummaryRequest, ct);
            return found.Select(s => ToHeader(s, folderName)).OrderByDescending(h => h.Date).ToList();
        }
        finally { try { await folder.CloseAsync(false, ct); } catch { } }
    }, ct);

    /// <summary>Saves a draft in the Drafts folder (replacing the previous copy). Returns the new copy's UID, if the server says.</summary>
    public Task<uint?> SaveDraft(MimeMessage message, uint? replace, CancellationToken ct = default) => Use<uint?>(async c =>
    {
        var draftsName = Folder(FolderRole.Drafts)?.FullName;
        IMailFolder drafts = draftsName is not null ? await c.GetFolderAsync(draftsName, ct) : c.GetFolder(SpecialFolder.Drafts) ?? throw new InvalidOperationException("This account has no Drafts folder.");
        await drafts.OpenAsync(FolderAccess.ReadWrite, ct);
        try
        {
            var uid = await drafts.AppendAsync(new AppendRequest(message, MessageFlags.Draft | MessageFlags.Seen), ct);
            if (replace is { } old)
            {
                var oldUid = new UniqueId(drafts.UidValidity, old);
                await drafts.StoreAsync(new[] { oldUid }, new StoreFlagsRequest(StoreAction.Add, MessageFlags.Deleted) { Silent = true }, ct);
                if (c.Capabilities.HasFlag(ImapCapabilities.UidPlus)) await drafts.ExpungeAsync(new[] { oldUid }, ct);
            }
            return uid?.Id;
        }
        finally { try { await drafts.CloseAsync(false, ct); } catch { } }
    }, ct);

    /// <summary>Removes a saved draft (after sending it).</summary>
    public Task DeleteDraft(uint uid, CancellationToken ct = default) => Use(async c =>
    {
        var name = Folder(FolderRole.Drafts)?.FullName;
        if (name is null) return;
        var drafts = await c.GetFolderAsync(name, ct);
        await drafts.OpenAsync(FolderAccess.ReadWrite, ct);
        try
        {
            var id = new UniqueId(drafts.UidValidity, uid);
            await drafts.StoreAsync(new[] { id }, new StoreFlagsRequest(StoreAction.Add, MessageFlags.Deleted) { Silent = true }, ct);
            if (c.Capabilities.HasFlag(ImapCapabilities.UidPlus)) await drafts.ExpungeAsync(new[] { id }, ct); else await drafts.ExpungeAsync(ct);
        }
        finally { try { await drafts.CloseAsync(false, ct); } catch { } }
    }, ct);

    /// <summary>Sends a message by SMTP, then files a copy in Sent (unless the server does that itself).</summary>
    public async Task Send(MimeMessage message, CancellationToken ct = default)
    {
        using (MailService.BeginBusy("mail send"))
        using (var smtp = new SmtpClient { Timeout = 60_000 })
        {
            await smtp.ConnectAsync(Account.SmtpHost, Account.SmtpPort, Socket(Account.SmtpSecurity), ct);
            await Authenticate(MailService.Instance, (m, t) => smtp.AuthenticateAsync(m, t), (u, p, t) => smtp.AuthenticateAsync(u, p, t), ct);
            await smtp.SendAsync(message, ct);
            await smtp.DisconnectAsync(true, ct);
        }
        foreach (var m in message.To.Mailboxes.Concat(message.Cc.Mailboxes).Concat(message.Bcc.Mailboxes)) _store.Addresses.Seen(m.Name, m.Address, DateTimeOffset.Now, 3);
        _store.SaveAddresses();
        if (Account.ServerSavesSent) return;
        try
        {
            await Use(async c =>
            {
                var sentName = Folder(FolderRole.Sent)?.FullName;
                IMailFolder? sent = sentName is not null ? await c.GetFolderAsync(sentName, ct) : c.GetFolder(SpecialFolder.Sent);
                if (sent is null) return;
                await sent.OpenAsync(FolderAccess.ReadWrite, ct);
                try { await sent.AppendAsync(new AppendRequest(message, MessageFlags.Seen), ct); }
                finally { try { await sent.CloseAsync(false, ct); } catch { } }
            }, ct);
        }
        catch (Exception ex) { Log.Warn("Mail: couldn't file a copy in Sent: " + ex.Message); }
    }

    // ───────── push: waiting for new mail (3.19) ─────────
    //
    // One dedicated connection per account sits in IMAP IDLE on the inbox (MailKit clients aren't thread-safe, so it never
    // touches the working connection above). It wakes only when the server speaks: new mail (EXISTS), deletions
    // (EXPUNGE/VANISHED) or flag changes, and then raises InboxChanged; the window syncs just what changed (the
    // MailChangePlanner plan). IDLE is re-issued every 20 minutes (9 on Gmail; RFC 2177). A dropped connection reconnects
    // after 1 s, 2 s, 4 s … up to 5 minutes, and at once when the network comes back or the PC wakes (MailService), then
    // catches up. A server without IDLE (or Push turned off for the account) falls back to the window's 5-minute timer.
    // Everything here runs on the thread pool and awaits (no busy waits); StopWatching/Dispose end it.

    readonly object _watchGate = new();
    CancellationTokenSource? _session;
    volatile CancellationTokenSource? _idleDone;
    int _changes;
    volatile bool _pushLive;
    long _lastKick;

    /// <summary>Something changed in the inbox (raised on a background thread; sync it to see what).</summary>
    public event Action<MailAccountClient, MailPushChange>? InboxChanged;

    /// <summary>True while the IDLE connection is up and waiting (the window's timer then leaves the inbox alone).</summary>
    public bool PushLive => _pushLive;

    /// <summary>Idle (push) or Poll (push off, the server can't IDLE, or not started yet).</summary>
    public MailWatchMode WatchMode { get; private set; } = MailWatchMode.Poll;

    /// <summary>The server lacked IDLE the last time we looked (shown in the account's settings).</summary>
    public bool ServerLacksIdle { get; private set; }

    /// <summary>Starts watching the inbox with IMAP IDLE (unless the account's Push is off: then the window's timer polls).</summary>
    public void StartWatching()
    {
        if (!Account.Push) { WatchMode = MailWatchMode.Poll; return; }
        lock (_watchGate)
        {
            if (_idleTask is not null) return;
            _idleStop = new CancellationTokenSource();
            var stop = _idleStop.Token;
            WatchMode = MailWatchMode.Idle;
            _idleTask = Task.Run(() => WatchLoop(stop));
        }
        MailService.Instance.Watching(this, true);
    }

    public void StopWatching()
    {
        lock (_watchGate)
        {
            try { _idleStop?.Cancel(); } catch { }
            _idleStop = null;
            _idleTask = null;
        }
        _pushLive = false;
        MailService.Instance.Watching(this, false);
    }

    /// <summary>
    /// The network came back or the PC woke up: drop the (probably dead) IDLE connection, reconnect now without waiting
    /// out the backoff, and catch up. Repeated kicks within 3 seconds count once.
    /// </summary>
    public void Kick()
    {
        long now = Environment.TickCount64;
        if (now - Interlocked.Read(ref _lastKick) < 3000) return;
        Interlocked.Exchange(ref _lastKick, now);
        lock (_watchGate) { try { _session?.Cancel(); } catch (ObjectDisposedException) { } }
    }

    void Signal(MailPushChange what)
    {
        Interlocked.Or(ref _changes, (int)what);
        try { _idleDone?.Cancel(); } catch (ObjectDisposedException) { } // ends this IDLE (DONE), the loop reports it
    }

    void Raise(MailPushChange what)
    {
        try { InboxChanged?.Invoke(this, what); }
        catch (Exception ex) { Log.Info("Mail push listener: " + ex.Message); }
    }

    async Task WatchLoop(CancellationToken stop)
    {
        int failures = 0;
        bool catchUp = true; // also on the first connect: covers mail that came between the window's sync and SELECT (an unchanged inbox costs one SELECT)
        while (!stop.IsCancellationRequested)
        {
            CancellationTokenSource session;
            lock (_watchGate)
            {
                if (stop.IsCancellationRequested) break;
                _session?.Dispose();
                _session = session = CancellationTokenSource.CreateLinkedTokenSource(stop);
            }
            var ct = session.Token;
            ImapClient? c = null;
            IMailFolder? inbox = null;
            void OnCount(object? s, EventArgs e) => Signal(MailPushChange.Count);
            void OnExpunged(object? s, MessageEventArgs e) => Signal(MailPushChange.Expunged);
            void OnVanished(object? s, MessagesVanishedEventArgs e) => Signal(MailPushChange.Expunged);
            void OnFlags(object? s, MessageFlagsChangedEventArgs e) => Signal(MailPushChange.Flags);
            try
            {
                c = await Connect(ct);
                if (!c.Capabilities.HasFlag(ImapCapabilities.Idle))
                {
                    // No push on this server: the window's 5-minute timer keeps checking (PushLive stays false).
                    Log.Info($"Mail {Account.Id}: the server has no IDLE; checking every {MailPushPolicy.PollInterval.TotalMinutes:0} minutes");
                    ServerLacksIdle = true;
                    WatchMode = MailWatchMode.Poll;
                    break;
                }
                ServerLacksIdle = false;
                inbox = c.Inbox;
                inbox.CountChanged += OnCount;
                inbox.MessageExpunged += OnExpunged;
                inbox.MessagesVanished += OnVanished;
                inbox.MessageFlagsChanged += OnFlags;
                await inbox.OpenAsync(FolderAccess.ReadOnly, ct);
                Interlocked.Exchange(ref _changes, 0);
                _pushLive = true;
                MailService.Instance.RaisePushState(this);
                if (catchUp) { catchUp = false; Raise(MailPushChange.CatchUp); }
                var restart = MailPushPolicy.IdleRestart(Account.ImapHost);
                while (!ct.IsCancellationRequested && c.IsConnected)
                {
                    using (var done = new CancellationTokenSource(restart))
                    {
                        _idleDone = done;
                        try
                        {
                            // Changes that came in between two IDLEs are reported straight away.
                            if (Volatile.Read(ref _changes) == 0) await c.IdleAsync(done.Token, ct);
                        }
                        finally { _idleDone = null; }
                    }
                    if (c.IsConnected) failures = 0; // a full IDLE round worked
                    var what = (MailPushChange)Interlocked.Exchange(ref _changes, 0);
                    if (what != MailPushChange.None) Raise(what);
                }
                // The server hung up without an error (BYE, idle timeout): back off like any failure, never a tight loop.
                if (!ct.IsCancellationRequested) throw new ServiceNotConnectedException("The IMAP server closed the push connection.");
                catchUp = true; // kicked between two IDLEs: reconnect and catch up
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { break; }
            catch (OperationCanceledException) when (session.IsCancellationRequested)
            {
                // Kicked (network back, resume): reconnect at once and catch up.
                catchUp = true;
                failures = 0;
            }
            catch (Exception ex)
            {
                failures++;
                catchUp = true;
                bool auth = ex is AuthenticationException or MailAuthException;
                var wait = MailPushPolicy.Backoff(failures, Random.Shared.NextDouble(), auth);
                // Never the message content: only the error type and the wait.
                Log.Info($"Mail push {Account.Id}: {ex.GetType().Name}; retrying in {wait.TotalSeconds:0} s");
                Cleanup();
                try { await Task.Delay(wait, ct); } // a Kick or Stop ends the wait early
                catch (OperationCanceledException) when (stop.IsCancellationRequested) { break; }
                catch (OperationCanceledException) { failures = 0; }
            }
            finally { Cleanup(); }

            void Cleanup()
            {
                bool wasLive = _pushLive;
                _pushLive = false;
                if (inbox is not null)
                {
                    inbox.CountChanged -= OnCount;
                    inbox.MessageExpunged -= OnExpunged;
                    inbox.MessagesVanished -= OnVanished;
                    inbox.MessageFlagsChanged -= OnFlags;
                    inbox = null;
                }
                if (c is not null)
                {
                    var dead = c;
                    c = null;
                    // Say goodbye in the background (it can take a while on a dead socket); never on the loop's path.
                    _ = Task.Run(async () =>
                    {
                        try { if (dead.IsConnected) { using var t = new CancellationTokenSource(5000); await dead.DisconnectAsync(true, t.Token); } } catch { }
                        dead.Dispose();
                    });
                }
                if (wasLive) MailService.Instance.RaisePushState(this);
            }
        }
        _pushLive = false;
        lock (_watchGate) { _session?.Dispose(); _session = null; }
    }

    /// <summary>
    /// Fetches the bodies of new small messages ahead of opening (so they open instantly). Never on a metered
    /// connection or battery saver, never big ones (attachments). Call off the UI thread.
    /// </summary>
    public async Task Prefetch(IReadOnlyList<MailHeader> fresh, Arctolite.Core.Power.PowerFacts facts, CancellationToken ct = default)
    {
        foreach (var h in fresh.Take(MailPushPolicy.PrefetchMaxMessages))
        {
            if (!MailPushPolicy.MayPrefetchBody(h.Size, facts.Metered, facts.EnergySaver)) continue;
            try { await GetMessage(h, ct); }
            catch (Exception ex) { Log.Info($"Mail prefetch {Account.Id}: {ex.GetType().Name}"); return; }
        }
    }

    public async ValueTask DisposeAsync()
    {
        StopWatching();
        await _gate.WaitAsync();
        try { if (_imap?.IsConnected == true) await _imap.DisconnectAsync(true); } catch { }
        finally { _imap?.Dispose(); _imap = null; _gate.Release(); }
    }
}

/// <summary>The account connections of this process (one per account, shared by every Mail window).</summary>
public sealed class MailService
{
    public static MailService Instance { get; } = new();
    readonly Dictionary<string, MailAccountClient> _clients = new();

    // ───────── 3.19 hooks ─────────

    /// <summary>
    /// Hook to the process-wide busy registry (3.19, <see cref="Arctolite.Core.Power.Busy"/>): called around each piece
    /// of active mail network work (sync, fetch, send…), never while the push connection only waits in IDLE, so
    /// whole-app efficiency mode stays off mid-sync but not while waiting. Null: nothing happens.
    /// </summary>
    public static Func<string, IDisposable?>? BusyHook = reason => Arctolite.Core.Power.Busy.Enter(reason);

    internal static IDisposable? BeginBusy(string what)
    {
        try { return BusyHook?.Invoke(what); } catch { return null; }
    }

    /// <summary>An account's push connection went up or down (any thread). For status badges and the efficiency-mode hook.</summary>
    public static event Action<MailAccountClient>? PushStateChanged;

    internal void RaisePushState(MailAccountClient c)
    {
        try { PushStateChanged?.Invoke(c); } catch (Exception ex) { Log.Info("Mail push state listener: " + ex.Message); }
    }

    /// <summary>
    /// The network came back or the PC resumed from sleep (any thread): push connections reconnect by themselves;
    /// windows catch up the accounts that poll.
    /// </summary>
    public static event Action? Woke;

    readonly HashSet<MailAccountClient> _watching = new();
    bool _hooked;

    /// <summary>Keeps the network / resume hooks installed while any account is being watched.</summary>
    internal void Watching(MailAccountClient c, bool on)
    {
        bool hook, unhook;
        lock (_watching)
        {
            if (on) _watching.Add(c); else _watching.Remove(c);
            hook = _watching.Count > 0 && !_hooked;
            unhook = _watching.Count == 0 && _hooked;
            if (hook) _hooked = true;
            if (unhook) _hooked = false;
        }
        try
        {
            if (hook)
            {
                System.Net.NetworkInformation.NetworkChange.NetworkAvailabilityChanged += OnNetwork;
                Microsoft.Win32.SystemEvents.PowerModeChanged += OnPower;
            }
            else if (unhook)
            {
                System.Net.NetworkInformation.NetworkChange.NetworkAvailabilityChanged -= OnNetwork;
                Microsoft.Win32.SystemEvents.PowerModeChanged -= OnPower;
            }
        }
        catch (Exception ex) { Log.Info("Mail push hooks: " + ex.Message); }
    }

    void OnNetwork(object? sender, System.Net.NetworkInformation.NetworkAvailabilityEventArgs e)
    {
        if (e.IsAvailable) Wake("network");
    }

    void OnPower(object? sender, Microsoft.Win32.PowerModeChangedEventArgs e)
    {
        if (e.Mode == Microsoft.Win32.PowerModes.Resume) Wake("resume");
    }

    void Wake(string why)
    {
        List<MailAccountClient> all;
        lock (_watching) all = _watching.ToList();
        Log.Info($"Mail: {why}, reconnecting push and catching up");
        // 3.20.2: off the UI thread (power and network events arrive on it): cancelling a push connection runs its
        // cancel callbacks inline and waits for the connection's lock, which a stalled socket can hold after a wake.
        _ = Task.Run(() => { foreach (var c in all) { try { c.Kick(); } catch (Exception ex) { Log.Info("Mail kick: " + ex.Message); } } });
        try { Woke?.Invoke(); } catch (Exception ex) { Log.Info("Mail wake listener: " + ex.Message); }
    }

    /// <summary>Stops every push connection (Arctolite is closing).</summary>
    public void StopAll()
    {
        List<MailAccountClient> all;
        lock (_clients) all = _clients.Values.ToList();
        foreach (var c in all) c.StopWatching();
    }

    /// <summary>Closes every connection (the settings were read again from disk).</summary>
    public void Reset()
    {
        List<MailAccountClient> all;
        lock (_clients) { all = _clients.Values.ToList(); _clients.Clear(); }
        foreach (var c in all) _ = c.DisposeAsync().AsTask();
    }

    public MailAccountClient For(MailAccount a)
    {
        lock (_clients)
        {
            if (_clients.TryGetValue(a.Id, out var c)) return c; // edits replace the client through Forget
            _clients[a.Id] = c = new MailAccountClient(a, MailStore.Shared);
            return c;
        }
    }

    /// <summary>Drops an account's connection (after its settings change or it's removed).</summary>
    public void Forget(string accountId)
    {
        MailAccountClient? c;
        lock (_clients) { _clients.Remove(accountId, out c); }
        if (c is not null) _ = c.DisposeAsync().AsTask();
    }

    /// <summary>Readable text for a connection or sign-in problem.</summary>
    public static string Friendly(Exception ex) => ex switch
    {
        MailAuthException a => a.Message,
        AuthenticationException => "The server refused the sign-in. Check the password (many providers need an app password) and try again.",
        SslHandshakeException => "A secure connection couldn't be made. Check the server name, port and security setting.",
        System.Net.Sockets.SocketException s => "Couldn't reach the mail server (" + s.Message + "). Check the server name and your connection.",
        ImapCommandException c => "The server said: " + c.ResponseText,
        SmtpCommandException s => "The mail server refused the message: " + s.Message,
        FolderNotFoundException => "That folder isn't on the server any more.",
        OperationCanceledException or TimeoutException => "The server took too long to answer.",
        _ => ex.Message,
    };
}

/// <summary>
/// Arctolite Mail's files: settings, the folder list and header cache of each account, downloaded messages (bounded
/// to about 400 MB, oldest opened first out) and the addresses you've used.
/// </summary>
public sealed class MailStore
{
    static MailStore? _shared;
    public static MailStore Shared => _shared ??= new MailStore();

    static readonly string[] Files = { "settings.json", "addresses.json", "Cache**" };
    (long, int) _fingerprint;
    bool _retired;

    /// <summary>
    /// Called before a Mail window opens: when no Mail window is open here and ArctoliteMail.exe (or Arctolite Launch)
    /// has saved since we loaded, the files are read again (and the connections restarted) so their newer data isn't
    /// overwritten with a stale copy.
    /// </summary>
    public static void RefreshIfStale()
    {
        if (_shared is not { } s || !DataFingerprint.NoWindowsOpen(MailApp.Info)) return;
        if (DataFingerprint.Of(MailApp.Info, Files) == s._fingerprint) return;
        s._retired = true; // late saves from the old copy are dropped
        MailService.Instance.Reset();
        _shared = new MailStore();
    }

    void Saved() => _fingerprint = DataFingerprint.Of(MailApp.Info, Files);

    public MailSettings Settings { get; }
    public AddressBook Addresses { get; }
    readonly Dictionary<string, FolderCache> _caches = new();
    readonly Dictionary<string, List<MailFolderInfo>> _folders = new();
    const long BodyCacheLimit = 400L * 1024 * 1024;

    /// <summary>Cached headers or folders changed (any thread may raise it; handlers go to their window's thread).</summary>
    public event Action? Changed;

    static string Root => AppHost.DataDir(MailApp.Info);

    MailStore()
    {
        Settings = AppHost.Load<MailSettings>(MailApp.Info);
        MailHighlightLogic.Sanitize(Settings);
        Addresses = AppHost.Load<AddressBook>(MailApp.Info, "addresses.json");
        _fingerprint = DataFingerprint.Of(MailApp.Info, Files);
        Platform.Eco.Run(PruneBodies, Core.Power.EcoWork.Compaction);
    }

    public void SaveSettings() { if (_retired) return; AppHost.Save(MailApp.Info, Settings); Saved(); }
    public void SaveAddresses() { if (_retired) return; lock (Addresses) { Addresses.Trim(); AppHost.Save(MailApp.Info, Addresses, "addresses.json"); } Saved(); }

    static string Hash(string s) => Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(s))).ToLowerInvariant()[..16];
    static string CacheDir(string account) => Path.Combine(Root, "Cache", account);

    public List<MailFolderInfo> Folders(string accountId)
    {
        lock (_folders)
        {
            if (!_folders.TryGetValue(accountId, out var list))
                _folders[accountId] = list = AppHost.Load<List<MailFolderInfo>>(MailApp.Info, Path.Combine("Cache", accountId, "folders.json"));
            return list;
        }
    }

    public void SaveFolders(string accountId, List<MailFolderInfo> list)
    {
        lock (_folders) _folders[accountId] = list;
        if (_retired) return;
        Directory.CreateDirectory(CacheDir(accountId));
        AppHost.Save(MailApp.Info, list, Path.Combine("Cache", accountId, "folders.json"));
        Saved();
        Changed?.Invoke();
    }

    public FolderCache Cache(string accountId, string folder)
    {
        var key = accountId + "/" + folder;
        lock (_caches)
        {
            if (!_caches.TryGetValue(key, out var c))
                _caches[key] = c = AppHost.Load<FolderCache>(MailApp.Info, Path.Combine("Cache", accountId, Hash(folder) + ".json"));
            return c;
        }
    }

    public void SaveCache(string accountId, string folder, FolderCache cache)
    {
        if (_retired) return;
        Directory.CreateDirectory(CacheDir(accountId));
        lock (cache) AppHost.Save(MailApp.Info, cache, Path.Combine("Cache", accountId, Hash(folder) + ".json"));
        Saved();
        Changed?.Invoke();
    }

    /// <summary>Forgets everything cached for an account (it was removed).</summary>
    public void DropAccount(string accountId)
    {
        lock (_caches) foreach (var k in _caches.Keys.Where(k => k.StartsWith(accountId + "/", StringComparison.Ordinal)).ToList()) _caches.Remove(k);
        lock (_folders) _folders.Remove(accountId);
        try { Directory.Delete(CacheDir(accountId), true); } catch { }
        try { Directory.Delete(Path.Combine(Root, "Messages", accountId), true); } catch { }
    }

    static string BodyFile(MailHeader h) => Path.Combine(Root, "Messages", h.AccountId, Hash(h.Folder), h.Uid + ".eml");

    public MimeMessage? LoadBody(MailHeader h)
    {
        var path = BodyFile(h);
        try
        {
            if (!File.Exists(path)) return null;
            File.SetLastAccessTimeUtc(path, DateTime.UtcNow);
            return MimeMessage.Load(path);
        }
        catch (Exception ex) { Log.Info("Mail cache read: " + ex.Message); try { File.Delete(path); } catch { } return null; }
    }

    public void SaveBody(MailHeader h, MimeMessage m)
    {
        try
        {
            var path = BodyFile(h);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            m.WriteTo(path + ".tmp");
            File.Move(path + ".tmp", path, true);
        }
        catch (Exception ex) { Log.Info("Mail cache write: " + ex.Message); }
    }

    /// <summary>Keeps downloaded messages under the size limit (the least recently opened go first).</summary>
    public static void PruneBodies()
    {
        try
        {
            var dir = Path.Combine(Root, "Messages");
            if (!Directory.Exists(dir)) return;
            var files = new DirectoryInfo(dir).EnumerateFiles("*.eml", SearchOption.AllDirectories).OrderByDescending(f => f.LastAccessTimeUtc > f.LastWriteTimeUtc ? f.LastAccessTimeUtc : f.LastWriteTimeUtc).ToList();
            long total = 0;
            foreach (var f in files)
            {
                total += f.Length;
                if (total > BodyCacheLimit) try { f.Delete(); } catch { }
            }
        }
        catch { }
    }

    public void RaiseChanged() => Changed?.Invoke();
}
