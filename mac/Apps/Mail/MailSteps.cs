using System.Text.Json;
using Arctolite.Core.Apps.Mail;
using Arctolite.Services;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Search;

namespace Arctolite.UI.Apps.Mail;

public enum MailStepKind { Flag, Move }

/// <summary>One change to one message that the mail server still has to hear of. It names the message as the server knows it: folder, edition of the folder, number.</summary>
public sealed class MailStep
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N"); public string AccountId { get; set; } = ""; public MailStepKind Kind { get; set; }
    public string Folder { get; set; } = ""; public uint Validity { get; set; } public uint Uid { get; set; }
    /// <summary>Read, flagged or answered (<see cref="MessageFlags"/>), and whether it's set or taken away.</summary>
    public int Flag { get; set; } public bool On { get; set; }
    /// <summary>Where it moves, and what the server's filter learns from it (junk, not junk, nothing).</summary>
    public string To { get; set; } = ""; public bool? Junk { get; set; }
    /// <summary>The number it's shown under in its new folder until the server has given it a real one.</summary>
    public uint Ghost { get; set; }
    /// <summary>The message as it stood in its folder, to put it back when the server refuses.</summary>
    public MailHeader? Header { get; set; }
    /// <summary>It was handed to the server once, so it may be done already: looked up before it's done again.</summary>
    public bool Tried { get; set; }
    /// <summary>The number the next message in the new folder would have got, just before: a copy made by this step has that one or a higher one.</summary>
    public uint? Next { get; set; } public uint NextValidity { get; set; }
    internal MailHeader? Shown;
    internal bool Same(MailStep s) => Same(s.AccountId, s.Folder, s.Validity, s.Uid); internal bool Same(string a, string f, uint v, uint u) => Uid == u && Validity == v && Folder == f && AccountId == a;
}

/// <summary>
/// Changes to messages (read, flagged, moved) on their way to the server. Shown at once, kept on disk in order, and made on the server when there is
/// a way to it; a step is marked on disk before it's handed over and looked up after a broken line, so nothing is done twice or to another message.
/// Nothing is asked over and over: a change, the network coming back, and every look for mail start it.
/// </summary>
public sealed class MailSteps
{
    /// <summary>A message that was moved here: where it's seen now, where it was, and the step that does it ("": taken back before it began).</summary>
    public sealed record Went(MailHeader Now, string From, string Step);
    readonly MailStore _store; readonly string _file; readonly object _lock = new(); readonly SemaphoreSlim _disk = new(1, 1); readonly Dictionary<string, SemaphoreSlim> _turns = new(); readonly List<MailStep> _all = new();
    readonly HashSet<string> _alone = new(), _lost = new(); readonly Dictionary<string, (string Folder, uint Was, uint Validity, uint Uid)> _went = new(); readonly Dictionary<string, int> _tries = new(); Timer? _again; uint _ghost = uint.MaxValue - 1; volatile bool _dead;

    /// <summary>Something for the person: a change the server refused, or that can't be made any more (any thread).</summary>
    public static event Action<string>? Said;
    /// <summary>For the checks: whether another try is waited for.</summary>
    internal bool Waits { get; private set; }

    internal MailSteps(MailStore store, string folder)
    {
        _store = store; _file = Path.Combine(folder, "changes.json"); try { if (File.Exists(_file)) _all = JsonSerializer.Deserialize<List<MailStep>>(File.ReadAllBytes(_file), AppHost.Json) ?? new(); } catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { Log.Warn("Mail changes: " + e.GetType().Name); try { File.Copy(_file, _file + ".broken", true); } catch (IOException) { } }
        foreach (var s in _all) { if (s.Header is { } h) _store.Numbered(h, s.Validity); if (s.Ghost != 0) _ghost = Math.Min(_ghost, s.Ghost); }
    }
    internal void Forget() { _dead = true; _again?.Dispose(); }

    // ───────── what waits ─────────

    public bool Any(string account) { lock (_lock) return _all.Any(s => s.AccountId == account); }
    /// <summary>How many messages have a change waiting.</summary>
    public int Count { get { lock (_lock) return _all.Select(s => (s.AccountId, s.Folder, s.Validity, s.Uid)).Distinct().Count(); } }
    internal List<MailStep> All { get { lock (_lock) return _all.ToList(); } }
    /// <summary>Keeps listening for the network as long as something waits.</summary>
    public void Listen() { bool any; lock (_lock) any = _all.Count > 0; if (!_dead) MailService.Instance.Hold(any, "changes"); }

    static MailHeader Copy(MailHeader h, string folder, uint uid) => new() { AccountId = h.AccountId, Folder = folder, Uid = uid, MessageId = h.MessageId, InReplyTo = h.InReplyTo, References = h.References, FromName = h.FromName, FromAddress = h.FromAddress, To = h.To, ToAddresses = h.ToAddresses, Subject = h.Subject, Preview = h.Preview, Date = h.Date, Seen = h.Seen, Flagged = h.Flagged, Answered = h.Answered, HasAttachments = h.HasAttachments, Size = h.Size };
    MailHeader Seen(MailStep s) => s.Shown ??= Copy(s.Header!, s.To, s.Ghost);
    List<MailStep> Of((string A, string F, uint V, uint U) p) => _all.Where(s => s.Same(p.A, p.F, p.V, p.U)).ToList();
    static string Key(string a, string f, uint u) => $"{a}/{f}/{u}"; static string Ghost(string a, uint u) => $"{a}//{u}";

    /// <summary>Which message this is for the server: it may have moved since the list was drawn. Null: not known well enough to do anything to it.</summary>
    (string A, string F, uint V, uint U)? Place(MailHeader h)
    {
        lock (_lock)
        {
            if (_all.FirstOrDefault(s => s.Ghost != 0 && s.Ghost == h.Uid && s.AccountId == h.AccountId) is { } g) return (g.AccountId, g.Folder, g.Validity, g.Uid); string f = h.Folder; uint u = h.Uid; uint? v = _store.ValidityOf(h); if (_went.TryGetValue(Ghost(h.AccountId, u), out var w)) (f, v, u) = (w.Folder, w.Validity, w.Uid);
            for (int i = 0; i < 50 && _went.TryGetValue(Key(h.AccountId, f, u), out w) && w.Was == v; i++) (f, v, u) = (w.Folder, w.Validity, w.Uid); return v is { } x and not 0 ? (h.AccountId, f, x, u) : null;
        }
    }
    MailHeader At(MailHeader h, (string A, string F, uint V, uint U) p) => p.F == h.Folder && p.U == h.Uid ? h : _store.Numbered(Copy(h, p.F, p.U), p.V);
    /// <summary>The message as the server has it now (to download it).</summary>
    public MailHeader Real(MailHeader h) => Place(h) is { } p ? At(h, p) : h;
    /// <summary>The same, for what can't be undone: only when no move of it is on its way.</summary>
    public MailHeader Settled(MailHeader h) { if (Place(h) is not { } p) return h; lock (_lock) if (Of(p).Any(s => s.Kind == MailStepKind.Move)) throw new InvalidOperationException("An earlier change to it still has to reach the server. Try again in a moment."); return At(h, p); }
    /// <summary>The key it has in the lists now.</summary>
    public string KeyOf(MailHeader h) { if (Place(h) is not { } p) return h.Key; lock (_lock) return Of(p).LastOrDefault(s => s.Kind == MailStepKind.Move) is { } m ? Seen(m).Key : Key(p.A, p.F, p.U); }
    internal bool IsGhost(MailHeader h) { lock (_lock) return _all.Any(s => s.Ghost != 0 && s.Ghost == h.Uid && s.AccountId == h.AccountId); }
    internal MailHeader? Find(string key) { lock (_lock) return Arriving().Select(Seen).FirstOrDefault(h => h.Key == key); }
    /// <summary>It turned out that the message wasn't there any more, or the server refused.</summary>
    public bool Failed(string step) { lock (_lock) return _lost.Contains(step); }

    /// <summary>The last move of each message: that's where it's seen.</summary>
    IEnumerable<MailStep> Arriving() => _all.Where((s, i) => s is { Kind: MailStepKind.Move, Header: not null } && !_all.Skip(i + 1).Any(x => x.Kind == MailStepKind.Move && x.Same(s)));
    /// <summary>Messages on their way into a folder.</summary>
    public List<MailHeader> Arrivals(string account, string folder) { lock (_lock) return _all.Count == 0 ? [] : Arriving().Where(s => s.AccountId == account && s.To == folder).Select(Seen).ToList(); }

    static bool Get(MailHeader h, int f) => (MessageFlags)f == MessageFlags.Seen ? h.Seen : (MessageFlags)f == MessageFlags.Flagged ? h.Flagged : h.Answered;
    static void Put(MailHeader h, int f, bool on) { switch ((MessageFlags)f) { case MessageFlags.Seen: h.Seen = on; break; case MessageFlags.Flagged: h.Flagged = on; break; default: h.Answered = on; break; } }
    /// <summary>What was fetched from the server, with the changes it doesn't know of yet. Call with the folder's edition.</summary>
    internal void Paint(string account, string folder, uint validity, List<MailHeader> hs)
    {
        List<MailStep> mine; lock (_lock) { if (_all.Count == 0) return; mine = _all.Where(s => s.AccountId == account && s.Folder == folder && s.Validity == validity).ToList(); } if (mine.Count == 0) return; var gone = mine.Where(s => s.Kind == MailStepKind.Move).Select(s => s.Uid).ToHashSet(); hs.RemoveAll(h => gone.Contains(h.Uid));
        foreach (var s in mine.Where(s => s.Kind == MailStepKind.Flag)) if (hs.FirstOrDefault(h => h.Uid == s.Uid) is { } h) Put(h, s.Flag, s.On);
    }

    // ───────── changes ─────────

    /// <summary>Sets or takes away a flag: at once here, later on the server. A change that undoes one that hasn't begun takes that one away.</summary>
    public Task Flag(IReadOnlyList<MailHeader> hs, MessageFlags flag, bool on)
    {
        int f = (int)flag; var done = new List<((string A, string F, uint V, uint U) P, MailHeader H)>(); lock (_lock) foreach (var h in hs)
        {
            if (Get(h, f) == on || Place(h) is not { } p) continue; var mine = Of(p); done.Add((p, h)); if (mine.LastOrDefault(s => s is { Kind: MailStepKind.Flag, Tried: false } && s.Flag == f) is { } s) { if (s.On != on) _all.Remove(s); continue; }
            var n = new MailStep { AccountId = p.A, Folder = p.F, Validity = p.V, Uid = p.U, Flag = f, On = on }; if (mine.FirstOrDefault(s => s is { Kind: MailStepKind.Move, Tried: false }) is { } m) _all.Insert(_all.IndexOf(m), n); else _all.Add(n); // (before it moves: then its number is still the known one)
        }
        if (done.Count == 0) return Task.CompletedTask; foreach (var (p, h) in done) { Put(h, f, on); Local(p, f, on); } return Kept(done.Select(d => (d.P.A, d.P.F)));
    }
    void Local((string A, string F, uint V, uint U) p, int f, bool on)
    {
        lock (_lock) foreach (var s in Of(p)) { if (s.Header is { } h) Put(h, f, on); if (s.Shown is { } g) Put(g, f, on); } var c = _store.Cache(p.A, p.F); lock (c) if (c.UidValidity == p.V && c.Headers.FirstOrDefault(h => h.Uid == p.U) is { } h) Put(h, f, on);
    }

    /// <summary>Moves messages to a folder of their account: at once here, later on the server. Moving one back before it began takes the move away.</summary>
    public async Task<List<Went>> Move(IReadOnlyList<MailHeader> hs, string to, bool? junk = null)
    {
        var r = new List<Went>(); var leave = new List<(string A, string F, uint V, uint U)>(); var back = new List<MailHeader>(); lock (_lock) foreach (var h in hs)
        {
            if (Place(h) is not { } p) continue; var moves = Of(p).Where(s => s.Kind == MailStepKind.Move).ToList(); var last = moves.LastOrDefault(); var now = last?.To ?? p.F; if (now == to) continue; if (last is { Tried: false })
            {
                var before = moves.Count > 1 ? moves[^2] : null; if ((before?.To ?? p.F) == to) { _all.Remove(last); _went[Ghost(p.A, last.Ghost)] = (p.F, 0, p.V, p.U); if (before is null) { var o = _store.Numbered(Copy(last.Header!, p.F, p.U), p.V); back.Add(o); r.Add(new(o, now, "")); } else { before.Shown = null; before.Header = last.Header; r.Add(new(Seen(before), now, before.Id)); } continue; }
                last.To = to; last.Junk = junk ?? last.Junk; last.Shown = null; r.Add(new(Seen(last), now, last.Id)); continue;
            }
            var s = new MailStep { Kind = MailStepKind.Move, AccountId = p.A, Folder = p.F, Validity = p.V, Uid = p.U, To = to, Junk = junk, Ghost = --_ghost, Header = _store.Numbered(Copy(last?.Header ?? h, p.F, p.U), p.V) }; _all.Add(s); if (last is null) leave.Add(p); r.Add(new(Seen(s), now, s.Id));
        }
        foreach (var g in leave.GroupBy(p => (p.A, p.F))) { var c = _store.Cache(g.Key.A, g.Key.F); var out_ = g.Select(p => p.U).ToHashSet(); lock (c) c.Headers = c.Headers.Where(h => !out_.Contains(h.Uid)).ToList(); } foreach (var h in back) Return(h);
        await Kept(leave.Select(p => (p.A, p.F)).Concat(back.Select(h => (h.AccountId, h.Folder)))).ConfigureAwait(false); return r;
    }
    void Return(MailHeader h) { var c = _store.Cache(h.AccountId, h.Folder); lock (c) if (_store.ValidityOf(h) == c.UidValidity && c.Headers.All(x => x.Uid != h.Uid)) c.Headers = [.. c.Headers, h]; }

    /// <summary>First the steps go to disk, then the lists: a crash in between leaves a list that is put right when it's read.</summary>
    async Task Kept(IEnumerable<(string A, string F)> folders)
    {
        var l = folders.Distinct().ToList(); foreach (var (a, f) in l) Count_(_store.Cache(a, f)); Listen();
        await Task.Run(async () => { try { await Save().ConfigureAwait(false); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("Mail changes: " + e.GetType().Name); Said?.Invoke("This change couldn't be kept on the disk. It only reaches the server while Mail stays open."); } foreach (var (a, f) in l) Lists(a, f); }).ConfigureAwait(false);
    }
    static void Count_(FolderCache c) { lock (c) c.Unread = c.Headers.Count(h => !h.Seen); }
    void Lists(string a, string f) { if (_dead) return; var c = _store.Cache(a, f); Count_(c); _store.SaveCache(a, f, c); }
    /// <summary>The steps as they are now, beside and then in place. Only this user can read them.</summary>
    async Task Save()
    {
        await _disk.WaitAsync().ConfigureAwait(false); try
        {
            if (_dead) return; byte[]? data; lock (_lock) data = _all.Count == 0 ? null : JsonSerializer.SerializeToUtf8Bytes(_all, AppHost.Json); if (data is null) { File.Delete(_file); return; }
            var t = _file + ".new"; using (var f = new FileStream(t, new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write, UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite })) { f.Write(data); f.Flush(true); } File.Move(t, _file, true);
        }
        finally { _disk.Release(); }
    }
    /// <summary>Waits for what's being written (quitting).</summary>
    public void Finish() { if (_disk.Wait(4000)) _disk.Release(); }
    /// <summary>The account was removed: its changes have nowhere to go.</summary>
    internal void DropAccount(string account) { lock (_lock) if (_all.RemoveAll(s => s.AccountId == account) == 0) return; Listen(); _ = Task.Run(async () => { try { await Save(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("Mail changes: " + e.GetType().Name); } }); }

    // ───────── on the server ─────────

    sealed class Turn { public bool Inside; }
    /// <summary>Makes an account's changes on the server, in order, as far as it gets. Never throws: what can't be done now stays.</summary>
    public Task Run(MailAccount a) => Any(a.Id) && MailService.Online ? Task.Run(async () =>
    {
        SemaphoreSlim turn; lock (_lock) if (!_turns.TryGetValue(a.Id, out turn!)) _turns[a.Id] = turn = new(1, 1); await turn.WaitAsync(); var no = new List<(MailStep S, string Why)>(); try
        {
            string was = ""; bool stuck = false; while (!_dead && MailService.Online && Next(a.Id) is { } b)
            {
                if (b[0].Id == was && b.Count == 1) { Log.Warn("Mail changes: a step didn't end"); break; } was = b.Count == 1 ? b[0].Id : ""; var t = new Turn(); try { await Do(MailService.Instance.For(a), b, t); }
                catch (Exception e)
                {
                    Log.Info($"Mail changes {a.Id}: {e.GetType().Name}"); if (!t.Inside || Passing(e)) { stuck = true; break; } if (b.Count > 1) { lock (_lock) foreach (var s in b) _alone.Add(s.Id); continue; } // (one of them: which?)
                    Refused(b[0]); var why = MailService.Friendly(e).TrimEnd(); no.Add((b[0], why.Length > 0 && why[^1] is '.' or '!' or '?' ? why : why + ".")); await Saved();
                }
            }
            Later(a, stuck && MailService.Online);
        }
        finally { turn.Release(); Listen(); }
        if (no.Count == 0 || _dead) return; var x = no[0].S; var what = x.Kind == MailStepKind.Flag ? "changed" : "moved"; var one = x.Header?.Subject is { Length: > 0 } sub ? $"“{(sub.Length > 40 ? sub[..40].TrimEnd() + "…" : sub)}”" : "A message";
        Said?.Invoke(no.Count == 1 ? $"{one} couldn't be {what}. {no[0].Why} {(x.Kind == MailStepKind.Move ? "It's back where it was." : "It's as it was before.")}" : $"{no.Count} messages couldn't be changed or moved. {no[0].Why} They're back as they were.");
    }) : Task.CompletedTask;
    async Task Saved() { try { await Save(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("Mail changes: " + e.GetType().Name); } }
    /// <summary>Online, but the server didn't answer: tried again after a minute, then less and less often. Offline there is no timer.</summary>
    void Later(MailAccount a, bool stuck)
    {
        lock (_lock) { if (!stuck) { _tries.Remove(a.Id); if (_tries.Count == 0) { _again?.Dispose(); _again = null; Waits = false; } return; } int n = _tries.GetValueOrDefault(a.Id); _tries[a.Id] = n + 1; if (_dead) return; int[] min = [1, 2, 5, 15, 30, 60]; Waits = true; _again?.Dispose(); _again = new Timer(_ => { Waits = false; if (_dead) return; foreach (var x in _store.Settings.Accounts.ToList()) if (Any(x.Id)) _ = Run(x); }, null, TimeSpan.FromMinutes(min[Math.Min(n, min.Length - 1)]), Timeout.InfiniteTimeSpan); }
    }
    static bool Passing(Exception e) => e is MailOfflineException or IOException or UnauthorizedAccessException or System.Net.Sockets.SocketException or TimeoutException or OperationCanceledException or ObjectDisposedException or ServiceNotConnectedException or ServiceNotAuthenticatedException or ImapProtocolException or MailKit.Security.AuthenticationException or MailAuthException;

    /// <summary>The first step, with the ones right behind it that the server can do in the same breath.</summary>
    List<MailStep>? Next(string account)
    {
        lock (_lock)
        {
            var l = _all.Where(s => s.AccountId == account).ToList(); if (l.Count == 0) return null; var h = l[0]; var b = new List<MailStep> { h }; if (_alone.Contains(h.Id)) return b;
            foreach (var s in l.Skip(1).Take(199)) if (s.Kind == h.Kind && s.Folder == h.Folder && s.Validity == h.Validity && s.To == h.To && s.Flag == h.Flag && s.On == h.On && s.Junk == h.Junk && s.Tried == h.Tried && s.Next == h.Next && s.NextValidity == h.NextValidity && !_alone.Contains(s.Id) && b.All(x => x.Uid != s.Uid)) b.Add(s); else break; return b;
        }
    }

    /// <summary>
    /// One batch. The connection may break anywhere and this may be run again on a new one: it always looks first what is still there and,
    /// once a move was handed over, what already arrived.
    /// </summary>
    Task Do(MailAccountClient client, List<MailStep> b, Turn turn) => client.Use(async c =>
    {
        turn.Inside = true; var ct = CancellationToken.None; var h = b[0]; bool move = h.Kind == MailStepKind.Move; var came = move && h.Tried ? await Copies(c, h, b, ct) : []; IMailFolder? f = null; try { f = await c.GetFolderAsync(h.Folder, ct); await f.OpenAsync(FolderAccess.ReadWrite, ct); } catch (FolderNotFoundException) { f = null; }
        bool anew = f is not null && f.UidValidity != h.Validity; try
        {
            var alive = f is null || anew ? [] : (await f.SearchAsync(SearchQuery.Uids(b.Select(s => new UniqueId(h.Validity, s.Uid)).ToList()), ct)).Select(u => u.Id).ToHashSet(); UniqueId U(MailStep s) => new(h.Validity, s.Uid);
            if (!move)
            {
                var live = b.Where(s => alive.Contains(s.Uid)).ToList(); if (live.Count > 0) { await Mark(live, null, 0); await f!.StoreAsync(live.Select(U).ToList(), new StoreFlagsRequest(h.On ? StoreAction.Add : StoreAction.Remove, (MessageFlags)h.Flag) { Silent = true }, ct); } lock (_lock) foreach (var s in live) _all.Remove(s); foreach (var s in b.Except(live)) if (!anew) Gone(s);
            }
            else
            {
                var done = new List<(MailStep S, uint? Uid, uint V)>(); var left = new List<MailStep>(); var todo = new List<MailStep>(); foreach (var s in b) { bool live = alive.Contains(s.Uid); var at = came.FindIndex(x => Fits(s, x)); if (at >= 0) { done.Add((s, came[at].Uid, came[at].V)); came.RemoveAt(at); if (live) left.Add(s); } else if (live) todo.Add(s); else if (!anew) Gone(s); }
                // Copied before the line broke, but the original still stands there: only that goes.
                if (left.Count > 0) { var us = left.Select(U).ToList(); await f!.StoreAsync(us, new StoreFlagsRequest(StoreAction.Add, MessageFlags.Deleted) { Silent = true }, ct); await f.ExpungeAsync(us, ct); } foreach (var d in done) Done(d.S, d.Uid, d.V);
                if (todo.Count > 0)
                {
                    var dest = await c.GetFolderAsync(h.To, ct); await dest.StatusAsync(StatusItems.UidNext | StatusItems.UidValidity, ct); await Mark(todo, dest.UidNext?.Id, dest.UidValidity); var us = todo.Select(U).ToList();
                    if (h.Junk is { } junk) try { await f!.StoreAsync(us, new StoreFlagsRequest(StoreAction.Add, new[] { junk ? "$Junk" : "$NotJunk" }) { Silent = true }, ct); await f.StoreAsync(us, new StoreFlagsRequest(StoreAction.Remove, new[] { junk ? "$NotJunk" : "$Junk" }) { Silent = true }, ct); } catch (ImapCommandException) { } // (a server without a filter says no: that doesn't matter)
                    var map = await MailAccountClient.MoveIn(c, f!, us, dest, ct); if (map is { Count: > 0 }) { var to = map.ToDictionary(p => p.Key.Id, p => p.Value); foreach (var s in todo) if (to.TryGetValue(s.Uid, out var n)) Done(s, n.Id, n.Validity != 0 ? n.Validity : dest.UidValidity); else Gone(s); }
                    else { var now = await Copies(c, todo[0], todo, ct); foreach (var s in todo) { var at = now.FindIndex(x => Fits(s, x)); Done(s, at >= 0 ? now[at].Uid : null, at >= 0 ? now[at].V : 0); if (at >= 0) now.RemoveAt(at); } }
                }
            }
            if (anew) Anew(h);
        }
        finally { try { if (f is { IsOpen: true }) await f.CloseAsync(false, ct); } catch (Exception e) { Log.Info("Mail changes: " + e.GetType().Name); } await Saved(); }
        return true;
    });
    /// <summary>On disk before it's handed over. If that fails, it isn't.</summary>
    async Task Mark(List<MailStep> b, uint? next, uint validity) { lock (_lock) foreach (var s in b) { s.Tried = true; s.Next = next; s.NextValidity = validity; } await Save().ConfigureAwait(false); }

    sealed record Came(uint Uid, uint V, string? Id, uint? Size);
    static bool Fits(MailStep s, Came c) { var id = s.Header?.MessageId; long size = s.Header?.Size ?? 0; bool same = c.Size is not { } n || size == 0 || n == size; return string.IsNullOrEmpty(id) || string.IsNullOrEmpty(c.Id) ? string.IsNullOrEmpty(id) && string.IsNullOrEmpty(c.Id) && c.Size > 0 && c.Size == size : id == c.Id && same; }
    /// <summary>What came into the new folder since the move was handed over.</summary>
    static async Task<List<Came>> Copies(ImapClient c, MailStep h, List<MailStep> b, CancellationToken ct)
    {
        IMailFolder to; try { to = await c.GetFolderAsync(h.To, ct); } catch (FolderNotFoundException) { return []; } await to.OpenAsync(FolderAccess.ReadOnly, ct); try
        {
            var l = new List<Came>(); uint v = to.UidValidity; if (h.Next is { } n && v == h.NextValidity) { if (to.Count > 0) foreach (var s in await to.FetchAsync(new UniqueIdRange(new UniqueId(v, n), UniqueId.MaxValue), MessageSummaryItems.UniqueId | MessageSummaryItems.Envelope | MessageSummaryItems.Size, ct)) if (s.UniqueId.Id >= n) l.Add(new(s.UniqueId.Id, v, s.Envelope?.MessageId, s.Size)); return l; }
            foreach (var id in b.Select(s => s.Header?.MessageId).Where(i => !string.IsNullOrEmpty(i)).Distinct()) foreach (var u in (await to.SearchAsync(SearchQuery.HeaderContains("Message-ID", id!), ct)).OrderByDescending(u => u.Id).Take(1)) l.Add(new(u.Id, v, id, null)); return l;
        }
        finally { try { await to.CloseAsync(false, ct); } catch (Exception e) { Log.Info("Mail changes: " + e.GetType().Name); } }
    }

    /// <summary>It moved. Later changes to it follow it to its new number (unknown: they can't).</summary>
    void Done(MailStep s, uint? uid, uint validity)
    {
        MailHeader? now = null; bool stays; lock (_lock)
        {
            if (!_all.Contains(s)) return; var rest = _all.Where(x => x != s && x.Same(s)).ToList(); stays = rest.All(x => x.Kind != MailStepKind.Move); if (uid is { } u && validity != 0) { now = _store.Numbered(Copy(s.Header!, s.To, u), validity); _went[Ghost(s.AccountId, s.Ghost)] = (s.To, 0, validity, u); _went[Key(s.AccountId, s.Folder, s.Uid)] = (s.To, s.Validity, validity, u); }
        }
        var from = _store.Cache(s.AccountId, s.Folder); lock (from) if (from.UidValidity == s.Validity) { from.Headers = from.Headers.Where(h => h.Uid != s.Uid).ToList(); from.ServerCount = Math.Max(0, from.ServerCount - 1); }
        if (now is not null) { _store.MoveBody(s.Header!, now); var c = _store.Cache(s.AccountId, s.To); lock (c) if (c.UidValidity == validity && c.Headers.All(h => h.Uid != now.Uid)) { if (stays) c.Headers = [.. c.Headers, now]; c.ServerCount++; } }
        lock (_lock) { _all.Remove(s); foreach (var x in _all.Where(x => x.Same(s)).ToList()) if (now is null) { _all.Remove(x); _lost.Add(x.Id); } else { x.Folder = s.To; x.Validity = validity; x.Uid = now.Uid; if (x.Header is { } h) x.Header = _store.Numbered(Copy(h, s.To, now.Uid), validity); } } Lists(s.AccountId, s.Folder); if (now is not null) Lists(s.AccountId, s.To);
    }
    /// <summary>Deleted or moved elsewhere meanwhile: nothing is left to do, and that's no error.</summary>
    void Gone(MailStep s) { lock (_lock) foreach (var x in _all.Where(x => x.Same(s)).ToList()) { _all.Remove(x); _lost.Add(x.Id); } }
    /// <summary>The folder was made anew: its numbers belong to other messages now, so nothing may be done by them.</summary>
    void Anew(MailStep h)
    {
        int n; lock (_lock) { var l = _all.Where(s => s.AccountId == h.AccountId && s.Folder == h.Folder && s.Validity == h.Validity).ToList(); n = l.Select(s => s.Uid).Distinct().Count(); foreach (var s in l) { _all.Remove(s); _lost.Add(s.Id); } } if (n > 0) Said?.Invoke($"{(n == 1 ? "A change to a message wasn't" : $"Changes to {n} messages weren't")} made: the folder “{h.Folder}” was set up anew on the server. Check for mail, then do it again.");
    }
    /// <summary>The server said no: back as it was, unless it was changed again meanwhile.</summary>
    void Refused(MailStep s)
    {
        var p = (s.AccountId, s.Folder, s.Validity, s.Uid); bool back = false; lock (_lock)
        {
            if (!_all.Remove(s)) return; _lost.Add(s.Id); _alone.Remove(s.Id); var rest = Of(p); if (s.Kind == MailStepKind.Move) { back = rest.All(x => x.Kind != MailStepKind.Move); _went[Ghost(s.AccountId, s.Ghost)] = (s.Folder, 0, s.Validity, s.Uid); } else if (rest.FirstOrDefault(x => x.Kind == MailStepKind.Flag && x.Flag == s.Flag) is { } other) _all.Remove(other); // (it asked for what the server has anyway)
        }
        if (s.Kind == MailStepKind.Flag) Local(p, s.Flag, !s.On); else if (back) Return(_store.Numbered(s.Header!, s.Validity)); Lists(s.AccountId, s.Folder);
    }
}
