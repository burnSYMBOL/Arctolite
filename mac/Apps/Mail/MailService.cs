#pragma warning disable CA1416 // file permissions: this only ever runs on macOS
using System.Net.Security;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Arctolite.Core.Apps.Mail;
using Arctolite.Core.Apps.News;
using Arctolite.Services;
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

    async Task Authenticate(IMailService server, MailSecurity asked, Func<SaslMechanism, CancellationToken, Task> sasl, Func<string, string, CancellationToken, Task> password, CancellationToken ct)
    {
        var a = Account;
        // "Automatic" uses what the server offers; a server that offers no encryption must not get the password for that.
        if (!server.IsSecure && asked != MailSecurity.None && !Local(a)) throw new MailAuthException("This server doesn't offer a secure connection, so the password wasn't sent. Check the port and security setting.");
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

    static bool Local(MailAccount a) => a.ImapHost is "127.0.0.1" or "::1" or "localhost";

    /// <summary>
    /// macOS decides whether a server's certificate is good. One thing is let through: that it couldn't be asked whether the
    /// certificate was withdrawn (many no longer offer that), as every browser does.
    /// </summary>
    static bool Trusted(object sender, X509Certificate? cert, X509Chain? chain, SslPolicyErrors errors) =>
        errors == SslPolicyErrors.None || errors == SslPolicyErrors.RemoteCertificateChainErrors && chain is { ChainStatus.Length: > 0 } && chain.ChainStatus.All(s => (s.Status & ~(X509ChainStatusFlags.RevocationStatusUnknown | X509ChainStatusFlags.OfflineRevocation)) == 0);

    async Task<ImapClient> Connect(CancellationToken ct)
    {
        var c = new ImapClient { Timeout = 60_000, ServerCertificateValidationCallback = Trusted };
        try
        {
            await c.ConnectAsync(Account.ImapHost, Account.ImapPort, Socket(Account.ImapSecurity), ct);
            await Authenticate(c, Account.ImapSecurity, (m, t) => c.AuthenticateAsync(m, t), (u, p, t) => c.AuthenticateAsync(u, p, t), ct);
            return c;
        }
        catch
        {
            c.Dispose();
            throw;
        }
    }

    volatile bool _stale; volatile CancellationTokenSource? _working;
    /// <summary>Longest a request may take: a dead connection never answers. Messages and sending get longer.</summary>
    static readonly TimeSpan Usual = TimeSpan.FromMinutes(2), Long = TimeSpan.FromMinutes(20);

    /// <summary>Runs one job on the working connection (connecting or reconnecting when needed), away from the UI thread.</summary>
    internal Task<T> Use<T>(Func<ImapClient, Task<T>> job, CancellationToken ct = default, TimeSpan? limit = null) => Task.Run(async () =>
    {
        if (!MailService.Online) throw new MailOfflineException();
        await _gate.WaitAsync(ct);
        try
        {
            for (int attempt = 0; ; attempt++)
            {
                using var time = CancellationTokenSource.CreateLinkedTokenSource(ct); time.CancelAfter(limit ?? Usual); _working = time;
                try
                {
                    if (_imap is null || _stale || !_imap.IsConnected || !_imap.IsAuthenticated)
                    {
                        _imap?.Dispose();
                        _imap = null; _stale = false;
                        _imap = await Connect(time.Token);
                    }
                    var c = _imap;
                    return await job(c).WaitAsync(time.Token); // (some calls don't look at their token while they wait for the server)
                }
                catch (Exception ex) when (ex is IOException or ServiceNotConnectedException or ImapProtocolException or System.Net.Sockets.SocketException or OperationCanceledException)
                {
                    // The server dropped the connection (sleep, network change): reconnect once.
                    try { _imap?.Dispose(); } catch (Exception e) when (e is IOException or ObjectDisposedException) { }
                    _imap = null; ct.ThrowIfCancellationRequested();
                    if (attempt > 0 || ex is OperationCanceledException && !_stale) { if (ex is OperationCanceledException) throw new TimeoutException(); throw; }
                    Log.Info($"Mail {Account.Id}: reconnecting ({ex.GetType().Name})");
                }
                finally { _working = null; }
            }
        }
        finally { _gate.Release(); }
    }, ct);

    Task Use(Func<ImapClient, Task> job, CancellationToken ct = default, TimeSpan? limit = null) => Use(async c => { await job(c); return true; }, ct, limit);

    /// <summary>The folder was made anew on the server since the list was read: its numbers now belong to other messages, so nothing may be done by number.</summary>
    void SameFolder(IMailFolder f, IEnumerable<MailHeader> headers) { if (headers.Any(h => _store.ValidityOf(h) is { } v && v != f.UidValidity)) throw new InvalidOperationException("This mailbox changed on the server. Check for mail, then try again."); }

    /// <summary>Checks that the settings work (signs in and out).</summary>
    public static async Task Test(MailAccount a, MailStore store, CancellationToken ct)
    {
        var client = new MailAccountClient(a, store);
        await Task.Run(async () =>
        {
        using var imap = await client.Connect(ct);
        await imap.DisconnectAsync(true, ct);
        using var smtp = new SmtpClient { Timeout = 30_000, ServerCertificateValidationCallback = Trusted };
        await smtp.ConnectAsync(a.SmtpHost, a.SmtpPort, Socket(a.SmtpSecurity), ct);
        await client.Authenticate(smtp, a.SmtpSecurity, (m, t) => smtp.AuthenticateAsync(m, t), (u, p, t) => smtp.AuthenticateAsync(u, p, t), ct);
        await smtp.DisconnectAsync(true, ct);
        }, ct).WaitAsync(ct);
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
        // Whoever you wrote to is worth suggesting, wherever it was written.
        if (env is not null && Folder(FolderRole.Sent)?.FullName == folder) lock (_store.Addresses) foreach (var m in env.To.Mailboxes.Concat(env.Cc.Mailboxes)) _store.Addresses.Seen(MailSafe.Line(m.Name, 120), m.Address, env.Date ?? DateTimeOffset.Now, 3);
        bool attachments = false;
        try { attachments = s.Attachments?.Any() == true; } catch { }
        return _store.Numbered(new MailHeader
        {
            AccountId = Account.Id, Folder = folder, Uid = s.UniqueId.Id,
            MessageId = env?.MessageId, InReplyTo = env?.InReplyTo,
            References = s.References?.Count > 0 ? s.References.Take(30).ToList() : null,
            FromName = MailSafe.Sender(from?.Name, from?.Address) is var who && who == from?.Address ? "" : who, FromAddress = MailSafe.Line(from?.Address, 200),
            To = MailSafe.Line(string.Join(", ", (env?.To.Mailboxes ?? Enumerable.Empty<MailboxAddress>()).Select(m => string.IsNullOrEmpty(m.Name) ? m.Address : m.Name).Take(6))),
            ToAddresses = env is null ? null : MailSafe.Line(string.Join(", ", env.To.Mailboxes.Concat(env.Cc.Mailboxes).Select(m => m.Address).Take(20)), 1000),
            Subject = MailSafe.Line(env?.Subject),
            Preview = MailSafe.Line(HtmlText.Collapse(s.PreviewText ?? "")),
            Date = env?.Date ?? s.InternalDate ?? DateTimeOffset.Now,
            Seen = flags.HasFlag(MessageFlags.Seen), Flagged = flags.HasFlag(MessageFlags.Flagged), Answered = flags.HasFlag(MessageFlags.Answered),
            HasAttachments = attachments, Size = s.Size ?? 0,
        }, s.UniqueId.Validity != 0 ? s.UniqueId.Validity : s.Folder?.UidValidity ?? 0);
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
            var oldUids = plan.Empty || plan.Initial ? [] : _store.Headers(cache).Select(h => h.Uid).ToList(); var known = oldUids.ToHashSet();
            IList<IMessageSummary> fresh = []; var byUid = new Dictionary<uint, IMessageSummary>(); HashSet<uint>? alive = null; var news = new List<MailHeader>();
            if (!plan.Empty)
            {
                if (plan.Initial) fresh = await folder.FetchAsync(Math.Max(0, folder.Count - max), folder.Count - 1, SummaryRequest, ct);
                else if (plan.FetchNew) fresh = await folder.FetchAsync(new UniqueIdRange(new UniqueId(folder.UidValidity, plan.FetchFromUid), UniqueId.MaxValue), SummaryRequest, ct);
                // "n:*" also returns the newest message when nothing is above n: skip what's known.
                foreach (var s in fresh) if (!known.Contains(s.UniqueId.Id) && (plan.Initial || s.UniqueId.Id >= plan.FetchFromUid)) news.Add(ToHeader(s, folderName));
                if (!plan.Initial) added = news.Count; // the first download: nothing is "new"
                // Flags (and, without CONDSTORE, deletions) for what was cached.
                if (oldUids.Count > 0 && plan.Flags != MailFlagSync.None)
                {
                    var request = plan.Flags == MailFlagSync.ChangedSince ? new FetchRequest(MessageSummaryItems.UniqueId | MessageSummaryItems.Flags | MessageSummaryItems.ModSeq) { ChangedSince = plan.ChangedSince } : FlagsRequest;
                    foreach (var f in await folder.FetchAsync(oldUids.Select(u => new UniqueId(folder.UidValidity, u)).ToList(), request, ct)) byUid[f.UniqueId.Id] = f;
                    if (plan.Flags == MailFlagSync.All) alive = byUid.Keys.ToHashSet();
                }
                // Deletions when only the count shows them (CONDSTORE path or flags unchanged): one UID SEARCH.
                if (MailChangePlanner.NeedsDeletionCheck(plan, cache.ServerCount, news.Count, folder.Count, oldUids.Count > 0))
                    alive = (await folder.SearchAsync(SearchQuery.Uids(oldUids.Select(u => new UniqueId(folder.UidValidity, u)).ToList()), ct)).Select(u => u.Id).ToHashSet();
            }
            lock (cache)
            {
                if (plan.Empty || plan.Initial) { if (cache.UidValidity != 0 && cache.UidValidity != folder.UidValidity) _store.DropBodies(Account.Id, folderName); cache.Headers = []; cache.HighestUid = 0; cache.LoadedOlder = 0; cache.UidValidity = folder.UidValidity; }
                var all = alive is null ? cache.Headers.ToList() : cache.Headers.Where(h => !known.Contains(h.Uid) || alive.Contains(h.Uid)).ToList();
                foreach (var h in all)
                {
                    if (!byUid.TryGetValue(h.Uid, out var f) || f.Flags is not { } fl) continue;
                    h.Seen = fl.HasFlag(MessageFlags.Seen); h.Flagged = fl.HasFlag(MessageFlags.Flagged); h.Answered = fl.HasFlag(MessageFlags.Answered);
                }
                all.AddRange(news); _store.Steps.Paint(Account.Id, folderName, folder.UidValidity, all); cache.Headers = all;
                cache.HighestUid = all.Count == 0 ? cache.HighestUid : Math.Max(cache.HighestUid, all.Max(h => h.Uid));
                cache.HighestModSeq = condStore ? folder.HighestModSeq : 0;
                cache.ServerCount = folder.Count;
                // Older messages loaded by scrolling stay (up to a limit); only the cache's growth from new mail is trimmed.
                cache.Trim(Math.Min(10_000, Math.Max(max, cache.LoadedOlder)));
                cache.Unread = cache.Headers.Count(h => !h.Seen);
                cache.Synced = DateTimeOffset.UtcNow;
            }
            lock (_store.Addresses) foreach (var h in news) _store.Addresses.Seen(h.FromName, h.FromAddress, h.Date); if (news.Count > 0) _store.SaveAddresses();
            _store.SaveCache(Account.Id, folderName, cache);
            return added;
        }
        finally { try { await folder.CloseAsync(false, ct); } catch { } }
    }, ct);

    /// <summary>Downloads older messages than the oldest one cached (scrolling past the end of the list).</summary>
    public Task<int> LoadOlder(string folderName, int count, CancellationToken ct = default) => Use(async c =>
    {
        var cache = _store.Cache(Account.Id, folderName);
        var had = _store.Headers(cache); if (had.Count == 0) return 0;
        var folder = await c.GetFolderAsync(folderName, ct);
        await folder.OpenAsync(FolderAccess.ReadOnly, ct);
        try
        {
            SameFolder(folder, had); uint oldest = had.Min(h => h.Uid);
            if (oldest <= 1) return 0;
            var uids = await folder.SearchAsync(SearchQuery.Uids(new UniqueIdRange(new UniqueId(folder.UidValidity, 1), new UniqueId(folder.UidValidity, oldest - 1))), ct);
            var pick = uids.OrderByDescending(u => u.Id).Take(count).ToList();
            if (pick.Count == 0) return 0;
            var fresh = await folder.FetchAsync(pick, SummaryRequest, ct);
            lock (cache) { var have = cache.Headers.Select(h => h.Uid).ToHashSet(); cache.Headers = [.. cache.Headers, .. fresh.Where(s => !have.Contains(s.UniqueId.Id)).Select(s => ToHeader(s, folderName))]; _store.Steps.Paint(Account.Id, folderName, folder.UidValidity, cache.Headers); cache.LoadedOlder = cache.Headers.Count; }
            _store.SaveCache(Account.Id, folderName, cache);
            return fresh.Count;
        }
        finally { try { await folder.CloseAsync(false, ct); } catch { } }
    }, ct);

    /// <summary>The whole message (from the disk cache, or downloaded and cached).</summary>
    public Task<MimeMessage> GetMessage(MailHeader h, CancellationToken ct = default) => Task.Run(async () =>
    {
        h = _store.Steps.Real(h); if (_store.LoadBody(h) is { } cached) return cached;
        var msg = await Use(async c =>
        {
            var folder = await c.GetFolderAsync(h.Folder, ct);
            await folder.OpenAsync(FolderAccess.ReadOnly, ct); SameFolder(folder, [h]);
            try { return await folder.GetMessageAsync(new UniqueId(folder.UidValidity, h.Uid), ct); }
            finally { try { await folder.CloseAsync(false, ct); } catch { } }
        }, ct, Long);
        _store.SaveBody(h, msg);
        return msg;
    }, ct);

    /// <summary>On old servers (no MOVE, no UIDPLUS) MailKit copies and only marks the original: here it goes too, and nothing else that's marked.</summary>
    internal static async Task<UniqueIdMap?> MoveIn(ImapClient c, IMailFolder folder, IList<UniqueId> uids, IMailFolder dest, CancellationToken ct)
    {
        var map = await folder.MoveToAsync(uids, dest, ct);
        if (!c.Capabilities.HasFlag(ImapCapabilities.Move) && !c.Capabilities.HasFlag(ImapCapabilities.UidPlus)) await folder.ExpungeAsync(uids, ct);
        return map;
    }

    /// <summary>Deletes for good (used in Trash, or when there's no Trash folder).</summary>
    public async Task DeleteForever(IReadOnlyList<MailHeader> headers, CancellationToken ct = default)
    {
        headers = headers.Select(_store.Steps.Settled).ToList();
        foreach (var group in headers.GroupBy(h => h.Folder))
        {
            await Use(async c =>
            {
                var folder = await c.GetFolderAsync(group.Key, ct);
                await folder.OpenAsync(FolderAccess.ReadWrite, ct); SameFolder(folder, group);
                try
                {
                    var uids = group.Select(h => new UniqueId(folder.UidValidity, h.Uid)).ToList();
                    await folder.StoreAsync(uids, new StoreFlagsRequest(StoreAction.Add, MessageFlags.Deleted) { Silent = true }, ct);
                    await folder.ExpungeAsync(uids, ct); // only these: without UIDPLUS MailKit keeps other marked ones out of it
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
        lock (cache) { int n = cache.Headers.Count; cache.Headers = cache.Headers.Where(h => !keys.Contains(h.Uid)).ToList(); cache.ServerCount = Math.Max(0, cache.ServerCount - (n - cache.Headers.Count)); cache.Unread = cache.Headers.Count(h => !h.Seen); }
        _ = Task.Run(() => _store.SaveCache(Account.Id, folder, cache));
    }

    static SearchQuery Ask(MailQuery q)
    {
        SearchQuery? all = null;
        foreach (var t in q.Terms)
        {
            var one = t.Kind switch
            {
                MailQuery.Kind.From => SearchQuery.FromContains(t.Text), MailQuery.Kind.To => SearchQuery.ToContains(t.Text).Or(SearchQuery.CcContains(t.Text)), MailQuery.Kind.Subject => SearchQuery.SubjectContains(t.Text), MailQuery.Kind.Unread => SearchQuery.NotSeen, MailQuery.Kind.Read => SearchQuery.Seen, MailQuery.Kind.Flagged => SearchQuery.Flagged, MailQuery.Kind.Answered => SearchQuery.Answered,
                MailQuery.Kind.After => SearchQuery.SentSince(t.Day), MailQuery.Kind.Before => SearchQuery.SentBefore(t.Day), MailQuery.Kind.File => SearchQuery.All, // (servers can't be asked for files: sorted out below)
                _ => SearchQuery.SubjectContains(t.Text).Or(SearchQuery.FromContains(t.Text)).Or(SearchQuery.ToContains(t.Text)).Or(SearchQuery.BodyContains(t.Text)),
            };
            if (t.Not && t.Kind != MailQuery.Kind.File) one = SearchQuery.Not(one); all = all is null ? one : all.And(one);
        }
        return all ?? SearchQuery.All;
    }
    /// <summary>Searches a folder on the server (subject, people and text). Returns the newest matches.</summary>
    public Task<List<MailHeader>> Search(string folderName, MailQuery query, int max = 100, CancellationToken ct = default) => Use(async c =>
    {
        var folder = await c.GetFolderAsync(folderName, ct);
        await folder.OpenAsync(FolderAccess.ReadOnly, ct);
        try
        {
            var uids = await folder.SearchAsync(Ask(query), ct); var file = query.Terms.FirstOrDefault(t => t.Kind == MailQuery.Kind.File);
            var pick = uids.OrderByDescending(u => u.Id).Take(file is null ? max : max * 5).ToList();
            if (pick.Count == 0) return new List<MailHeader>();
            var found = await folder.FetchAsync(pick, SummaryRequest, ct);
            var hs = found.Select(s => ToHeader(s, folderName)).ToList(); _store.Steps.Paint(Account.Id, folderName, folder.UidValidity, hs); return hs.Where(h => file is null || h.HasAttachments != file.Not).OrderByDescending(h => h.Date).Take(max).ToList();
        }
        finally { try { await folder.CloseAsync(false, ct); } catch { } }
    }, ct);

    /// <summary>Saves a draft in the Drafts folder (replacing the previous copy). Returns where the new copy is, if that can be found out.</summary>
    public Task<UniqueId?> SaveDraft(MimeMessage message, UniqueId? replace, CancellationToken ct = default) => Use<UniqueId?>(async c =>
    {
        var draftsName = Folder(FolderRole.Drafts)?.FullName;
        IMailFolder drafts = draftsName is not null ? await c.GetFolderAsync(draftsName, ct) : c.GetFolder(SpecialFolder.Drafts) ?? throw new InvalidOperationException("This account has no Drafts folder.");
        await drafts.OpenAsync(FolderAccess.ReadWrite, ct);
        try
        {
            // First the new copy, then the old one goes: there is always one.
            var uid = await drafts.AppendAsync(new AppendRequest(message, MessageFlags.Draft | MessageFlags.Seen), ct);
            if (uid is null && message.MessageId is { Length: > 0 } id) { await drafts.CheckAsync(ct); uid = (await drafts.SearchAsync(SearchQuery.HeaderContains("Message-ID", id), ct)).OrderByDescending(u => u.Id).Select(u => (UniqueId?)u).FirstOrDefault(); }
            if (replace is { } old && old.Id != uid?.Id) await Expunge(drafts, old, ct);
            return uid is { } n ? new UniqueId(drafts.UidValidity, n.Id) : null;
        }
        finally { try { await drafts.CloseAsync(false, ct); } catch { } }
    }, ct, Long);

    /// <summary>Removes a draft, unless its number belongs to an earlier edition of the folder: then it could be another message.</summary>
    static async Task Expunge(IMailFolder drafts, UniqueId uid, CancellationToken ct)
    {
        if (uid.Validity == 0 || uid.Validity != drafts.UidValidity) return;
        await drafts.StoreAsync(new[] { uid }, new StoreFlagsRequest(StoreAction.Add, MessageFlags.Deleted) { Silent = true }, ct);
        await drafts.ExpungeAsync(new[] { uid }, ct);
    }

    /// <summary>Removes a saved draft (after sending it).</summary>
    public Task DeleteDraft(UniqueId uid, CancellationToken ct = default) => Use(async c =>
    {
        var name = Folder(FolderRole.Drafts)?.FullName;
        if (name is null) return;
        var drafts = await c.GetFolderAsync(name, ct);
        await drafts.OpenAsync(FolderAccess.ReadWrite, ct);
        try { await Expunge(drafts, uid, ct); }
        finally { try { await drafts.CloseAsync(false, ct); } catch { } }
    }, ct);

    /// <summary>Hands a message to the mail server. <see cref="MailUnsureException"/>: it may have gone out. Any other error: it certainly didn't.</summary>
    public Task Submit(MimeMessage message, (MailboxAddress From, List<MailboxAddress> To)? envelope = null, CancellationToken ct = default) => Task.Run(async () =>
    {
        if (!MailService.Online) throw new MailOfflineException();
        using (var smtp = new SmtpClient { Timeout = 60_000, ServerCertificateValidationCallback = Trusted })
        using (var time = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            time.CancelAfter(Usual); var t = time.Token;
            await smtp.ConnectAsync(Account.SmtpHost, Account.SmtpPort, Socket(Account.SmtpSecurity), t).WaitAsync(t);
            await Authenticate(smtp, Account.SmtpSecurity, (m, x) => smtp.AuthenticateAsync(m, x), (u, p, x) => smtp.AuthenticateAsync(u, p, x), t).WaitAsync(t);
            time.CancelAfter(Long);
            try { await (envelope is { } e ? smtp.SendAsync(message, e.From, e.To, t) : smtp.SendAsync(message, t)).WaitAsync(t); }
            catch (Exception ex) when (ex is IOException or SmtpProtocolException or ServiceNotConnectedException or OperationCanceledException) { throw new MailUnsureException(ex); } // the answer is missing, not the message
            try { using var bye = new CancellationTokenSource(5000); await smtp.DisconnectAsync(true, bye.Token).WaitAsync(bye.Token); } catch (Exception) { } // it's sent, whatever happens to the goodbye
        }
        lock (_store.Addresses) foreach (var m in envelope?.To ?? message.To.Mailboxes.Concat(message.Cc.Mailboxes).Concat(message.Bcc.Mailboxes)) _store.Addresses.Seen(m.Name, m.Address, DateTimeOffset.Now, 3);
        _store.SaveAddresses();
    }, ct);

    IMailFolder? SentIn(ImapClient c) => Folder(FolderRole.Sent)?.FullName is { } name ? c.GetFolder(name) : c.GetFolder(SpecialFolder.Sent);
    /// <summary>Whether a message with this Message-ID is in Sent.</summary>
    public Task<bool> InSent(string id, string field = "Message-ID", CancellationToken ct = default) => Use(async c => { var sent = SentIn(c); if (sent is null) return false; await sent.OpenAsync(FolderAccess.ReadOnly, ct); try { return (await sent.SearchAsync(SearchQuery.HeaderContains(field, id), ct)).Count > 0; } finally { try { await sent.CloseAsync(false, ct); } catch { } } }, ct);
    /// <summary>Puts a copy of a message that went out into Sent, unless there is one (an earlier try whose answer got lost).</summary>
    public async Task FileSent(MimeMessage message, bool again, string id, string field = "Message-ID", CancellationToken ct = default)
    {
        if (Account.ServerSavesSent || again && await InSent(id, field, ct)) return;
        await Use(async c => { var sent = SentIn(c) ?? throw new InvalidOperationException("This account has no Sent folder."); await sent.AppendAsync(new AppendRequest(message, MessageFlags.Seen), ct); }, ct, Long);
    }

    // ───────── folders: made, renamed, emptied ─────────

    public Task CreateFolder(string? parent, string name, CancellationToken ct = default) => Use(async c =>
    {
        var ns = c.PersonalNamespaces.Count > 0 ? c.PersonalNamespaces[0] : new FolderNamespace('/', ""); var top = parent is null ? c.GetFolder(ns) : await c.GetFolderAsync(parent, ct); await top.CreateAsync(name, true, ct);
    }, ct);
    public Task RenameFolder(string folder, string name, CancellationToken ct = default) => Use(async c => { var f = await c.GetFolderAsync(folder, ct); await f.RenameAsync(f.ParentFolder ?? c.GetFolder(c.PersonalNamespaces[0]), name, ct); }, ct);
    /// <summary>Removes a folder, only when it's empty.</summary>
    public Task DeleteFolder(string folder, CancellationToken ct = default) => Use(async c =>
    {
        var f = await c.GetFolderAsync(folder, ct); await f.OpenAsync(FolderAccess.ReadOnly, ct); int n = f.Count; await f.CloseAsync(false, ct); if (n > 0) throw new InvalidOperationException($"There {(n == 1 ? "is a message" : $"are {n} messages")} in it. Move them first; only an empty folder can be deleted."); await f.DeleteAsync(ct);
    }, ct);
    /// <summary>Marks everything in a folder as read. Returns how many weren't.</summary>
    public async Task<int> ReadAll(string folder, CancellationToken ct = default)
    {
        int n = await Use(async c => { var f = await c.GetFolderAsync(folder, ct); await f.OpenAsync(FolderAccess.ReadWrite, ct); try { var u = await f.SearchAsync(SearchQuery.NotSeen, ct); if (u.Count > 0) await f.StoreAsync(u, new StoreFlagsRequest(StoreAction.Add, MessageFlags.Seen) { Silent = true }, ct); return u.Count; } finally { try { await f.CloseAsync(false, ct); } catch { } } }, ct);
        var cache = _store.Cache(Account.Id, folder); lock (cache) { foreach (var h in cache.Headers) h.Seen = true; cache.Unread = 0; } await Task.Run(() => _store.SaveCache(Account.Id, folder, cache), ct); return n;
    }
    /// <summary>How many messages a folder holds on the server.</summary>
    public Task<int> Count(string folder, CancellationToken ct = default) => Use(async c => { var f = await c.GetFolderAsync(folder, ct); await f.StatusAsync(StatusItems.Count, ct); return f.Count; }, ct);
    /// <summary>Deletes everything in a folder for good (Trash and Junk, after a question).</summary>
    public async Task Empty(string folder, CancellationToken ct = default)
    {
        await Use(async c => { var f = await c.GetFolderAsync(folder, ct); await f.OpenAsync(FolderAccess.ReadWrite, ct); try { var u = await f.SearchAsync(SearchQuery.All, ct); if (u.Count > 0) { await f.StoreAsync(u, new StoreFlagsRequest(StoreAction.Add, MessageFlags.Deleted) { Silent = true }, ct); await f.ExpungeAsync(u, ct); } } finally { try { await f.CloseAsync(false, ct); } catch { } } }, ct, Long);
        await Task.Run(() => { var cache = _store.Cache(Account.Id, folder); lock (cache) { cache.Headers = []; cache.Unread = 0; cache.ServerCount = 0; } _store.DropBodies(Account.Id, folder); _store.SaveCache(Account.Id, folder, cache); }, ct);
    }
    // ───────── push: waiting for new mail (3.19) ─────────
    //
    // One dedicated connection per account sits in IMAP IDLE on the inbox (MailKit clients aren't thread-safe, so it never
    // touches the working connection above). It wakes only when the server speaks: new mail (EXISTS), deletions
    // (EXPUNGE/VANISHED) or flag changes, and then raises InboxChanged; the window syncs just what changed (the
    // MailChangePlanner plan). IDLE is re-issued every 20 minutes (9 on Gmail; RFC 2177). A dropped connection reconnects
    // after 1 s, 2 s, 4 s … up to 5 minutes, and at once when the network comes back or the Mac wakes (MailService), then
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
    /// The network came back or the Mac woke up: drop the (probably dead) IDLE connection, reconnect now without waiting
    /// out the backoff, and catch up. Repeated kicks within 3 seconds count once.
    /// </summary>
    public void Kick()
    {
        _stale = true; try { _working?.Cancel(); } catch (ObjectDisposedException) { } // the working connection is just as dead
        long now = Environment.TickCount64;
        if (_pushLive && now - Interlocked.Read(ref _lastKick) < 3000) return;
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
                // Offline: nothing is tried until the network is back (that kicks).
                var wait = MailService.Online ? MailPushPolicy.Backoff(failures, Random.Shared.NextDouble(), auth) : Timeout.InfiniteTimeSpan; if (wait == Timeout.InfiniteTimeSpan) failures = 0;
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
    public async Task Prefetch(IReadOnlyList<MailHeader> fresh, CancellationToken ct = default)
    {
        foreach (var h in fresh.Take(MailPushPolicy.PrefetchMaxMessages))
        {
            if (!MailPushPolicy.MayPrefetchBody(h.Size, false, MailService.SavingPower)) continue;
            try { await GetMessage(h, ct); }
            catch (Exception ex) { Log.Info($"Mail prefetch {Account.Id}: {ex.GetType().Name}"); return; }
        }
    }

    public async ValueTask DisposeAsync()
    {
        StopWatching();
        try { _working?.Cancel(); } catch (ObjectDisposedException) { }
        await _gate.WaitAsync();
        try { using var t = new CancellationTokenSource(3000); if (_imap?.IsConnected == true) await _imap.DisconnectAsync(true, t.Token).WaitAsync(t.Token); } catch { }
        finally { _imap?.Dispose(); _imap = null; _gate.Release(); }
    }
}

/// <summary>The account connections of this process (one per account, shared by every Mail window).</summary>
public sealed partial class MailService
{
    public static MailService Instance { get; } = new();
    readonly Dictionary<string, MailAccountClient> _clients = new();

    [LibraryImport("/System/Library/Frameworks/SystemConfiguration.framework/SystemConfiguration")] private static partial nint SCNetworkReachabilityCreateWithAddress(nint allocator, byte[] address);
    [LibraryImport("/System/Library/Frameworks/SystemConfiguration.framework/SystemConfiguration")] private static partial byte SCNetworkReachabilityGetFlags(nint target, out uint flags);
    [LibraryImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")] private static partial void CFRelease(nint o);
    /// <summary>For the checks: whether the Mac is online.</summary>
    internal static bool? OnlineStandIn { get; set; }
    /// <summary>The Mac has a way out to the network right now (asks macOS, sends nothing).</summary>
    public static bool Online
    {
        get
        {
            if (OnlineStandIn is { } o) return o; if (Mac.Quiet) return true;
            try { var any = new byte[16]; any[0] = 16; any[1] = 2; var r = SCNetworkReachabilityCreateWithAddress(0, any); if (r == 0) return true; bool ok = SCNetworkReachabilityGetFlags(r, out var f) == 0 || (f & 2) != 0 && (f & 4) == 0; CFRelease(r); return ok; }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return true; }
        }
    }
    /// <summary>Low Power Mode is on: nothing is fetched ahead.</summary>
    public static bool SavingPower => !Mac.Quiet && Mac.Pool(() => (byte)Mac.Send(Mac.Send(Mac.C("NSProcessInfo"), Mac.S("processInfo")), Mac.S("isLowPowerModeEnabled")) != 0);

    /// <summary>An account's push connection went up or down (any thread). For status badges and the efficiency-mode hook.</summary>
    public static event Action<MailAccountClient>? PushStateChanged;

    internal void RaisePushState(MailAccountClient c)
    {
        try { PushStateChanged?.Invoke(c); } catch (Exception ex) { Log.Info("Mail push state listener: " + ex.Message); }
    }

    /// <summary>
    /// The network came back or the Mac woke up from sleep (any thread): push connections reconnect by themselves;
    /// windows catch up the accounts that poll.
    /// </summary>
    public static event Action? Woke;

    readonly HashSet<MailAccountClient> _watching = new();
    bool _hooked; readonly HashSet<string> _held = new();
    /// <summary>Keeps listening for the network and for waking up while messages wait to go out, even if no inbox is watched.</summary>
    internal void Hold(bool on, string who = "outbox") { lock (_watching) if (!(on ? _held.Add(who) : _held.Remove(who))) return; Watching(null, on); }

    /// <summary>Keeps the network / resume hooks installed while any account is being watched.</summary>
    internal void Watching(MailAccountClient? c, bool on)
    {
        bool hook, unhook;
        lock (_watching)
        {
            if (c is not null) { if (on) _watching.Add(c); else _watching.Remove(c); }
            hook = (_watching.Count > 0 || _held.Count > 0) && !_hooked;
            unhook = _watching.Count == 0 && _held.Count == 0 && _hooked;
            if (hook) _hooked = true;
            if (unhook) _hooked = false;
        }
        try
        {
            if (hook)
            {
                System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged += OnNetwork; // (macOS tells; nothing is asked over and over)
                Dispatcher.UIThread.Post(() => { Mac.Woke -= OnPower; Mac.Woke += OnPower; });
            }
            else if (unhook)
            {
                System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged -= OnNetwork;
                Dispatcher.UIThread.Post(() => { if (!_hooked) Mac.Woke -= OnPower; });
            }
        }
        catch (Exception ex) { Log.Info("Mail push hooks: " + ex.Message); }
    }

    void OnNetwork(object? sender, EventArgs e) { if (Online) Wake("network"); }
    void OnPower() => Wake("resume");
    /// <summary>For the checks: as if the network had come back.</summary>
    internal void PretendNetwork() => OnNetwork(null, EventArgs.Empty);

    void Wake(string why)
    {
        List<MailAccountClient> all;
        lock (_watching) all = _watching.ToList();
        Log.Info($"Mail: {why}, reconnecting push and catching up");
        // Off the UI thread (power and network events arrive on it): cancelling a push connection runs its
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
        ImapCommandException c => "The server said: " + MailSafe.Line(c.ResponseText, 300),
        SmtpCommandException s => "The mail server refused the message: " + MailSafe.Line(s.Message, 300),
        MailOfflineException => "This Mac isn't online right now.",
        MailUnsureException => "The connection broke while the message was going out, so it isn't certain whether it was sent. Look in Sent, or ask, before you send it again.",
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

    /// <summary>For the checks: forgets what's in memory, as if the app had been started again.</summary>
    internal static void Forget() { _shared?.Steps.Forget(); _shared = null; }

    public MailSettings Settings { get; }
    public AddressBook Addresses { get; }
    /// <summary>What only the Mac app has to remember.</summary>
    public MailExtra Extra { get; }
    /// <summary>Changes the server still has to hear of.</summary>
    public MailSteps Steps { get; }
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
        HtmlDom.MaxDepth = 120; // no message can nest its HTML deep enough to do harm
        Extra = AppHost.Load<MailExtra>(MailApp.Info, "mac.json"); Steps = new(this, Root);
        try { File.SetUnixFileMode(Root, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("Mail folder: " + e.Message); } // other people on this Mac can't read it
        _ = Task.Run(async () => { await Task.Delay(20_000); PruneBodies(); });
    }

    public void SaveSettings() { AppHost.Save(MailApp.Info, Settings); AppHost.Save(MailApp.Info, Extra, "mac.json"); }
    public void SaveAddresses() { lock (Addresses) { Addresses.Trim(); AppHost.Save(MailApp.Info, Addresses, "addresses.json"); } }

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
        Directory.CreateDirectory(CacheDir(accountId));
        AppHost.Save(MailApp.Info, list, Path.Combine("Cache", accountId, "folders.json"));
        Changed?.Invoke();
    }

    public FolderCache Cache(string accountId, string folder)
    {
        var key = accountId + "/" + folder;
        lock (_caches)
        {
            if (!_caches.TryGetValue(key, out var c))
            {
                _caches[key] = c = AppHost.Load<FolderCache>(MailApp.Info, Path.Combine("Cache", accountId, Hash(folder) + ".json"));
                foreach (var h in c.Headers) Numbered(h, c.UidValidity); Steps.Paint(accountId, folder, c.UidValidity, c.Headers);
            }
            return c;
        }
    }

    /// <summary>A copy of a folder's headers (the cache itself changes on other threads).</summary>
    public List<MailHeader> Headers(FolderCache c) { lock (c) return c.Headers.ToList(); }
    /// <summary>What a folder shows: its messages, and those on their way into it.</summary>
    public List<MailHeader> Headers(string accountId, string folder) { var l = Headers(Cache(accountId, folder)); l.AddRange(Steps.Arrivals(accountId, folder)); return l; }
    /// <summary>A folder's cache if it's in memory already (reading a big one takes a moment).</summary>
    public FolderCache? Ready(string accountId, string folder) { lock (_caches) return _caches.GetValueOrDefault(accountId + "/" + folder); }
    /// <summary>Which edition of its folder a message's number belongs to (UIDVALIDITY), as long as the header lives.</summary>
    readonly System.Runtime.CompilerServices.ConditionalWeakTable<MailHeader, object> _validity = new();
    internal MailHeader Numbered(MailHeader h, uint validity) { if (validity != 0) _validity.AddOrUpdate(h, validity); return h; }
    internal uint? ValidityOf(MailHeader h) => _validity.TryGetValue(h, out var v) ? (uint)v : null;
    static string BodyDir(string account, string folder) => Path.Combine(Root, "Messages", account, Hash(folder));
    /// <summary>The downloaded messages of a folder whose numbers don't count any more.</summary>
    public void DropBodies(string account, string folder) { try { if (Directory.Exists(BodyDir(account, folder))) Directory.Delete(BodyDir(account, folder), true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("Mail cache: " + e.Message); } }

    public void SaveCache(string accountId, string folder, FolderCache cache)
    {
        Directory.CreateDirectory(CacheDir(accountId));
        lock (cache) AppHost.Save(MailApp.Info, cache, Path.Combine("Cache", accountId, Hash(folder) + ".json"));
        Changed?.Invoke();
    }

    /// <summary>Forgets everything cached for an account (it was removed).</summary>
    public void DropAccount(string accountId)
    {
        Steps.DropAccount(accountId); lock (_caches) foreach (var k in _caches.Keys.Where(k => k.StartsWith(accountId + "/", StringComparison.Ordinal)).ToList()) _caches.Remove(k);
        lock (_folders) _folders.Remove(accountId);
        try { Directory.Delete(CacheDir(accountId), true); } catch { }
        try { Directory.Delete(Path.Combine(Root, "Messages", accountId), true); } catch { }
    }

    static string BodyFile(MailHeader h) => Path.Combine(Root, "Messages", h.AccountId, Hash(h.Folder), h.Uid + ".eml");

    /// <summary>A downloaded message goes along when it moves.</summary>
    internal void MoveBody(MailHeader from, MailHeader to) { try { var a = BodyFile(from); if (!File.Exists(a)) return; var b = BodyFile(to); Directory.CreateDirectory(Path.GetDirectoryName(b)!); File.Move(a, b, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Info("Mail cache: " + e.GetType().Name); } }

    public MimeMessage? LoadBody(MailHeader h)
    {
        var path = BodyFile(h);
        try
        {
            if (!File.Exists(path)) return null;
            File.SetLastAccessTimeUtc(path, DateTime.UtcNow);
            using var f = File.OpenRead(path); return MimeMessage.Load(f);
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

/// <summary>What the Mac app keeps besides Windows' settings.</summary>
public sealed class MailExtra
{
    /// <summary>Show where a link goes before the browser opens it.</summary>
    public bool AskLinks { get; set; } = true;
    /// <summary>Sender and subject in notifications; off: only that there's new mail.</summary>
    public bool NotifyContent { get; set; } = true;
    /// <summary>Seconds a message waits before it goes out, for a change of mind (0: it goes at once).</summary>
    public int UndoSeconds { get; set; } = 10;
    public List<MailRule> Rules { get; set; } = new();
    /// <summary>Senders whose mail goes straight to the Trash (or Junk).</summary>
    public List<string> Blocked { get; set; } = new(); public bool BlockedToJunk { get; set; }
    public List<string> Important { get; set; } = new(); public bool NotifyImportantOnly { get; set; }
    public List<Snooze> Snoozed { get; set; } = new();
    public List<FollowUp> FollowUps { get; set; } = new();
    public List<MailTemplate> Templates { get; set; } = new();
    public List<SavedSearch> Searches { get; set; } = new();
    /// <summary>What was answered to invitations ("accepted", …), by the event's id.</summary>
    public Dictionary<string, string> Answers { get; set; } = new();
    /// <summary>"unread", "today", "files": the smart mailboxes in the side bar.</summary>
    public bool Smart { get; set; } = true;
    public bool SentSeen { get; set; } public bool Badge { get; set; } = true; public bool MenuBar { get; set; } public bool SearchAll { get; set; }
    /// <summary>Asks when the text speaks of an attachment and there is none.</summary>
    public bool RemindFiles { get; set; } = true;
    /// <summary>Other addresses an account may send from ("Name &lt;address&gt;" or the address alone), by the account's id.</summary>
    public Dictionary<string, List<string>> Aliases { get; set; } = new();
}
/// <summary>A message put off: out of the list until its time, on this Mac.</summary>
public sealed class Snooze { public string Id { get; set; } = Guid.NewGuid().ToString("N"); public string Key { get; set; } = ""; public string? MessageId { get; set; } public string Sender { get; set; } = ""; public string Subject { get; set; } = ""; public DateTime Until { get; set; } /// <summary>Its time has come; it stands at the top until it's opened.</summary>
    public bool Back { get; set; } }
/// <summary>A message sent that an answer is wanted for.</summary>
public sealed class FollowUp { public string Id { get; set; } = Guid.NewGuid().ToString("N"); public string MessageId { get; set; } = ""; public string AccountId { get; set; } = ""; public string To { get; set; } = ""; public string Subject { get; set; } = ""; public DateTime Due { get; set; } public bool Told { get; set; } }
public sealed class MailTemplate { public string Name { get; set; } = ""; public string Subject { get; set; } = ""; public string Text { get; set; } = ""; public List<DraftRun> Runs { get; set; } = new(); }
public sealed class SavedSearch { public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12]; public string Name { get; set; } = ""; public string Query { get; set; } = ""; }

public sealed class MailOfflineException() : Exception("This Mac isn't online right now.");
/// <summary>The connection broke after the message was handed over: it may have been sent.</summary>
public sealed class MailUnsureException(Exception inner) : Exception("It isn't certain whether the message was sent.", inner);
