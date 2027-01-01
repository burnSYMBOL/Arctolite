using Arctolite.Core.Apps.Mail;
using Arctolite.Services;
using Arctolite.UI.Apps.Calendar;
using MailKit;
using MimeKit;

namespace Arctolite.UI.Apps.Mail;

/// <summary>
/// Mail's main window: mailboxes, the list and the message, side by side where there's room, one after the other where
/// there isn't. What was downloaded shows at once; the servers are asked once the window is open.
/// </summary>
public sealed partial class MailWindow : MailBase
{
    readonly Grid _grid = new() { Focusable = true, FocusAdorner = null, ColumnDefinitions = new("232,360,*") }; readonly Border _side = new(); readonly StackPanel _boxes = new() { Margin = new Thickness(10, 4, 10, 16), Spacing = 2 }; readonly DockPanel _list = new(), _message = new(); readonly SwipeScroller _scroll = new(); readonly StackPanel _rows = new() { Margin = new Thickness(0, 2, 0, 20) }; readonly GlassTextBox _search = new("Search", "", 14) { Height = 38, Margin = new Thickness(14, 4, 14, 8) };
    readonly TextBlock _title, _count; readonly StackPanel _tools = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 2, 12, 4) }; readonly GlassButton _backButton, _drawerButton, _refresh, _more, _flag, _read, _filter; readonly ChoiceChips _scope; readonly StackPanel _scopeRow = new() { IsVisible = false, Margin = new Thickness(14, -4, 14, 6) }; readonly Grid _drawer = new() { IsVisible = false }; readonly Border _drawerPanel = new() { Width = 272, HorizontalAlignment = HorizontalAlignment.Left }; readonly Border _line1 = new() { Width = 1, HorizontalAlignment = HorizontalAlignment.Right }, _line2 = new() { Width = 1, HorizontalAlignment = HorizontalAlignment.Right };
    internal MessageView View { get; } readonly Sight _sight; readonly DispatcherTimer _tick = new() { Interval = MailPushPolicy.PollInterval }, _typed = new() { Interval = TimeSpan.FromMilliseconds(220) };
    MailView _view = MailView.All; List<MailThread> _threads = new(); List<MailHeader>? _found; string _foundFor = ""; MailThread? _sel; MailHeader? _open; int _turn, _openTurn, _busy, _shown; bool _single, _reading, _loadingOlder, _closed; string _seen = "";
    readonly HashSet<string> _gone = new(), _hush = new(), _noOlder = new(); readonly Dictionary<string, string> _errors = new(); readonly Dictionary<string, MailHeader> _told = new(); readonly List<Notice> _notices = new(); List<Draft> _local = new();

    public MailWindow() : base(1280, 840, "mail")
    {
        MailApp.Main = this; MinWidth = 440; _title = Text("All Inboxes", 17, weight: FontWeight.Bold); _count = Text("", 12, sub: true); View = new(this) { Act = what => { if (View!.Message is { } m) Answer(what, m, _open); } }; _sight = new(this);
        _drawerButton = IconButton("sf:sidebar.left", "Mailboxes", () => Drawer(true)); _backButton = IconButton("sf:chevron.left", "Back to the list", Back); Leading.Children.Add(_drawerButton); Leading.Children.Add(_backButton);
        _refresh = AddAction("sf:arrow.clockwise", "Check for mail (⇧⌘N)", Refresh); AddAction("sf:square.and.pencil", "New message (⌘N)", () => Compose(null)); _more = AddAction(Glyph.More, "More", More);
        _side.Child = new ScrollViewer { Content = _boxes, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }; var head = new DockPanel { Margin = new Thickness(18, 4, 12, 4) }; _filter = IconButton("sf:line.3.horizontal.decrease.circle", "Filter and more for this mailbox", BoxMenu); DockPanel.SetDock(_filter, Dock.Right); head.Children.Add(_filter); _count.VerticalAlignment = _title.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(_count, Dock.Right); head.Children.Add(_count); head.Children.Add(_title); DockPanel.SetDock(head, Dock.Top); DockPanel.SetDock(_search, Dock.Top); _list.Children.Add(head); _list.Children.Add(_search); _scope = new ChoiceChips(["This mailbox", "Everywhere"], Store.Extra.SearchAll ? 1 : 0); AutomationProperties.SetName(_scope, "Where to search"); _scope.SelectionChanged += i => { Store.Extra.SearchAll = i == 1; Store.SaveSettings(); _found = null; _seen = ""; Go(Load(false)); }; _scopeRow.Children.Add(_scope); DockPanel.SetDock(_scopeRow, Dock.Top); _list.Children.Add(_scopeRow); DockPanel.SetDock(_bulk, Dock.Top); _list.Children.Add(_bulk); _scroll.Content = _rows; _list.Children.Add(_scroll);
        void T(string glyph, string name, Action act) => _tools.Children.Add(IconButton(glyph, name, act)); T("sf:arrowshape.turn.up.left", "Reply (⌘R)", () => View.Do("reply")); T("sf:arrowshape.turn.up.left.2", "Reply all (⇧⌘R)", () => View.Do("all")); T("sf:arrowshape.turn.up.right", "Forward (⇧⌘F)", () => View.Do("forward")); _flag = IconButton("sf:flag", "Flag (S)", ToggleFlag); _tools.Children.Add(_flag); _read = IconButton("sf:envelope.badge", "Mark as unread (⇧⌘U)", ToggleRead); _tools.Children.Add(_read); T("sf:archivebox", "Archive (E)", Archive); T("sf:folder", "Move to…", () => { if (_sel is { } t) Go(MoveTo([t])); }); T("sf:clock", "Put off until…", () => { if (_sel is { } t) SnoozeMenu([t], _tools.Children[7]); }); T("sf:trash", "Delete", Trash); T(Glyph.More, "More for this message", () => MessageMenu());
        DockPanel.SetDock(_tools, Dock.Top); _message.Children.Add(_tools); _message.Children.Add(View); Grid.SetColumn(_list, 1); Grid.SetColumn(_message, 2); Grid.SetColumn(_line2, 1); foreach (var c in new Control[] { _side, _list, _message, _line1, _line2 }) _grid.Children.Add(c); Body.Children.Add(_grid);
        var dim = new Border { Background = Skin.Dim }; dim.PointerPressed += (_, e) => { e.Handled = true; Drawer(false); }; _drawer.Children.Add(dim); _drawer.Children.Add(_drawerPanel); Body.Children.Add(_drawer); Body.Children.Add(_held); Linger.Wire(this, Stays, Stay, Hidden);
        _scroll.SwipeTargetAt = p => RowAt(p) is { } r && (Set.SwipeLeft != SwipeAction.None || Set.SwipeRight != SwipeAction.None) ? r : null; _scroll.ScrollChanged += (_, _) => { if (_scroll.Offset.Y + _scroll.Viewport.Height > _scroll.Extent.Height - 500) MoreRows(); };
        DragRows(); _search.Box.TextChanged += (_, _) => { _found = null; _scopeRow.IsVisible = _search.Text.Trim().Length > 0; _typed.Stop(); _typed.Start(); }; _typed.Tick += (_, _) => { _typed.Stop(); Go(Load(true)); }; _search.Box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Go(SearchServer()); } else if (e.Key == Key.Escape && _search.Text.Length > 0) { e.Handled = true; _search.Text = ""; } };
        _tick.Tick += (_, _) => Tick(); LookChanged += Recolor; SizeChanged += (_, _) => Arrange(); Recolor(); Arrange(); View.Say("sf:envelope", "No message selected"); Boxes();
        Opened += (_, _) => Start(); Closed += (_, _) => Stop(); _sight.Changed += Pace;
    }
    RowHit? RowAt(Point p) => _scroll.InputHitTest(p) is Visual v ? v.GetSelfAndVisualAncestors().OfType<MailRow>().FirstOrDefault() is { } r ? new(r) : null : null;
    /// <summary>(The list only hands swipes to rows.)</summary>
    sealed class RowHit(MailRow r) : ISwipeTarget { public void Move(double dx) => ((ISwipeTarget)r).Move(dx); public void End(double dx, double v) => ((ISwipeTarget)r).End(dx, v); }
    void Recolor() { _side.Background = P.Look == AppLook.Oled ? P.Background : P.Card; _drawerPanel.Background = P.Card; _line1.Background = _line2.Background = P.Line; _title.Foreground = P.Text; _count.Foreground = P.SubText; foreach (var b in _tools.Children.Concat(Actions.Children).Concat(Leading.Children).Append(_filter).OfType<GlassButton>()) b.SetForeground(P.Text); if (_picking) { Bulk(); Picks(); } Boxes(); foreach (var r in _rows.Children.OfType<MailRow>()) r.Fill(); Tools(); }

    // ───────── starting and stopping ─────────

    /// <summary>Only now, with the window there: accounts connect, the network and sleep are listened to, notifications are answered.</summary>
    void Start()
    {
        foreach (var a in Set.Accounts) Hook(a); MailService.Woke += OnWoke; MailService.PushStateChanged += OnPush; Drafts.Changed += OnDrafts; Outbox.Changed += OnOutbox; Outbox.Said += OnSaid; Outbox.Sent += OnSent; MailSteps.Said += OnStep; Store.Steps.Listen(); Notices.Answered = Told; Notices.ShowInFront = _ => !Windows().Any(w => w.IsActive); Go(Load(false)); if (Set.Accounts.Count > 0) Refresh(); Pace(); Go(Unfinished()); LaterDue(); if (!Store.Extra.SentSeen) Go(Suggestions());
    }
    /// <summary>Once: the people in Sent, so writing can suggest them from the start.</summary>
    async Task Suggestions() { if (Set.Accounts.Count == 0 || !MailService.Online) return; Store.Extra.SentSeen = true; Store.SaveSettings(); await Task.Delay(TimeSpan.FromSeconds(6)); foreach (var a in Set.Accounts.ToList()) if (!_closed && Store.Folders(a.Id).FirstOrDefault(f => f.Role == FolderRole.Sent) is { } s && Store.Ready(a.Id, s.FullName) is not { Synced: not null }) await Sync(a, s.FullName, false); }
    static IEnumerable<Window> Windows() => new Window?[] { MailApp.Main }.OfType<Window>().Concat(MailApp.Writing).Concat(MailApp.Reading);
    void Stop() { _closed = true; _tick.Stop(); _laterTimer?.Stop(); Outbox.Changed -= OnOutbox; Outbox.Said -= OnSaid; Outbox.Sent -= OnSent; MailSteps.Said -= OnStep; _typed.Stop(); MailService.Woke -= OnWoke; MailService.PushStateChanged -= OnPush; Drafts.Changed -= OnDrafts; foreach (var a in Set.Accounts) MailService.Instance.For(a).InboxChanged -= OnInbox; MailService.Instance.StopAll(); View.Close(); if (MailApp.Main == this) MailApp.Main = null; }
    void Hook(MailAccount a) { var c = MailService.Instance.For(a); c.InboxChanged -= OnInbox; c.InboxChanged += OnInbox; c.StartWatching(); }
    void Ui_(Action a) => Dispatcher.UIThread.Post(() => { if (!_closed) a(); });
    void OnWoke() => Ui_(() => { Away(); Go(Through(Set.Accounts.Where(a => Store.Steps.Any(a.Id)).Select(a => a.Id))); foreach (var a in Set.Accounts) if (!MailService.Instance.For(a).PushLive || !a.Push) Go(Sync(a, "INBOX", false)); if (_view.One && AccountOf(_view.Account) is { } v) Go(Sync(v, _view.Folder, false)); });
    void OnPush(MailAccountClient c) => Ui_(Pace); void OnDrafts() => Ui_(() => Go(Unfinished(false)));
    void OnInbox(MailAccountClient c, MailPushChange what) => Ui_(() => Go(Sync(c.Account, InboxOf(c.Account), false)));
    static string InboxOf(MailAccount a) => Store.Folders(a.Id).FirstOrDefault(f => f.Role == FolderRole.Inbox)?.FullName ?? "INBOX";

    /// <summary>The five-minute round runs only for accounts whose server can't push, or while another folder than an inbox is looked at.</summary>
    void Pace() { if (_closed) return; bool need = Set.Accounts.Any(a => !MailService.Instance.For(a).PushLive) || _view.One && _sight.Seen && _view.Folder != InboxOf(AccountOf(_view.Account)!); if (need == _tick.IsEnabled) return; if (need) _tick.Start(); else _tick.Stop(); }
    internal bool Ticking => _tick.IsEnabled;
    void Tick()
    {
        if (!MailService.Online) return; var now = DateTimeOffset.UtcNow; foreach (var a in Set.Accounts) if (MailPushPolicy.ShouldSyncOnTick(true, MailService.Instance.For(a).PushLive, Store.Ready(a.Id, InboxOf(a))?.Synced, now)) Go(Sync(a, InboxOf(a), false));
        if (_view.One && _sight.Seen && AccountOf(_view.Account) is { } v && _view.Folder != InboxOf(v) && MailPushPolicy.ShouldSyncOnTick(false, false, Store.Ready(v.Id, _view.Folder)?.Synced, now)) Go(Sync(v, _view.Folder, false));
    }

    /// <summary>Messages that were being written when Mail stopped open again; others kept here are in the side bar.</summary>
    async Task Unfinished(bool open = true)
    {
        var all = await Task.Run(Drafts.All); if (_closed) return; if (open) foreach (var d in all.Where(d => d.Out == MailOut.None && d.Open && d.Original is null && MailApp.Writing.All(w => w.Draft.Id != d.Id)).Take(5)) MacApp.Beside(new ComposeWindow(d)); Outbox.Load(all); _local = all.Where(d => d.Out == MailOut.None && Outbox.All.All(o => o.Id != d.Id) && MailApp.Writing.All(w => w.Draft.Id != d.Id)).ToList(); Boxes();
    }

    // ───────── the servers ─────────

    public void Refresh() { if (Set.Accounts.Count == 0) return; if (!MailService.Online) { Away(); Toast("This Mac isn't online right now."); return; } if (_view.One && AccountOf(_view.Account) is { } v) { Go(Sync(v, _view.Folder, true)); if (_view.Folder != InboxOf(v)) Go(Sync(v, InboxOf(v), false)); } else foreach (var a in Set.Accounts) Go(Sync(a, InboxOf(a), true)); }
    async Task Sync(MailAccount a, string folder, bool folders)
    {
        if (!MailService.Online) { Away(); return; } if (_busy++ == 0) SetSubtitle("Checking for mail…"); try
        {
            var c = MailService.Instance.For(a); if (folders) { await c.ListFolders(); if (folder == "INBOX") folder = InboxOf(a); } await Store.Steps.Run(a); int added = await c.Sync(folder); _errors.Remove(a.Id); if (added > 0 && folder == InboxOf(a)) await Arrived(a, folder, added);
        }
        catch (Exception e) { if (_closed || !Set.Accounts.Contains(a)) return; Log.Info($"Mail {a.Id}: {e.GetType().Name}"); if (e is not MailOfflineException) _errors[a.Id] = MailService.Friendly(e); }
        finally { if (--_busy == 0) Away(); }
        if (_closed) return; Boxes(); Pace(); if (_found is null) await Load(true);
    }
    internal void DraftsChanged(string account) { if (AccountOf(account) is { } a && Store.Folders(a.Id).FirstOrDefault(f => f.Role == FolderRole.Drafts) is { } d) Go(Sync(a, d.FullName, false)); }

    /// <summary>New mail: fetched ahead when it's small, and told about.</summary>
    async Task Arrived(MailAccount a, string folder, int added)
    {
        var fresh = Store.Headers(Store.Cache(a.Id, folder)).OrderByDescending(h => h.Uid).Take(added).Where(h => !h.Seen).ToList(); if (fresh.Count == 0) return; if (_hush.Contains(a.Id)) return; fresh = await Sorted(a, fresh); if (fresh.Count == 0 || _closed) return; _ = Task.Run(() => MailService.Instance.For(a).Prefetch(fresh)); if (!Set.NotifyNewMail) return; if (Store.Extra.NotifyImportantOnly && (fresh = fresh.Where(IsImportant).ToList()).Count == 0) return; var first = fresh[0];
        if (Windows().Any(w => w.IsActive)) { if (IsActive) Toast(fresh.Count > 1 ? $"{fresh.Count} new messages, the last from {first.Sender}" : $"New mail from {first.Sender}: {(first.Subject.Length > 0 ? first.Subject : "(no subject)")}", "Open", () => Go(OpenHeader(first))); return; }
        // macOS shows it: asked for the first time only now that there is something to tell.
        Notices.AskOnce(); var (title, body) = Arctolite.Core.Notifications.NotificationPrivacy.Mail(first.Sender, first.Subject, fresh.Count, Store.Extra.NotifyContent); var id = "mail-" + Guid.NewGuid().ToString("N"); _told[id] = first; Tell(new Notice(id, DateTime.Now.AddSeconds(2), title, body) { Moment = true });
    }
    void Told(string id, string button) { if (Linger.Hidden) Linger.Show(); Front(null); if (id.StartsWith("out-", StringComparison.Ordinal)) ShowOutbox(); else if (id.StartsWith("wait-", StringComparison.Ordinal)) ShowFollowUps(); else if (id.StartsWith("back-", StringComparison.Ordinal)) { LaterDue(); if (Store.Extra.Snoozed.FirstOrDefault(s => "back-" + s.Id == id) is { } b && Find(b.Key) is { } bh) Go(OpenHeader(bh)); } else if (_told.GetValueOrDefault(id) is { } h) Go(OpenHeader(h)); else Open(MailView.All); }
    async Task OpenHeader(MailHeader h)
    {
        if (!(_view == MailView.All && h.Folder == InboxOf(AccountOf(h)!)) && _view != new MailView(h.AccountId, h.Folder)) Open(MailView.All); _search.Text = ""; await Load(false); if (_threads.FirstOrDefault(t => t.Messages.Any(m => m.Key == h.Key)) is { } t) await OpenThread(t, t.Messages.First(m => m.Key == h.Key)); else Toast("That message is no longer in this folder.");
    }

    // ───────── the list ─────────

    internal MailAccount? AccountOf(MailHeader h) => AccountOf(h.AccountId); MailAccount? AccountOf(string id) => Set.Accounts.FirstOrDefault(a => a.Id == id); internal bool ShowsAccounts => !_view.One && Set.Accounts.Count > 1;
    FolderRole RoleOf(MailHeader h) => Store.Folders(h.AccountId).FirstOrDefault(f => f.FullName == h.Folder)?.Role ?? FolderRole.Other; internal bool IsOutgoing(MailHeader h) => _view.One && RoleOf(h) is FolderRole.Sent or FolderRole.Drafts;
    internal IReadOnlyList<MailThread> Threads => _threads; internal MailHeader? OpenMessage => _open; internal MailView Now => _view; internal bool Single => _single; internal IReadOnlyDictionary<string, string> Errors => _errors; internal int BusyCount => _busy;
    public void Open(MailView v) { Drawer(false); Unpick(); if (_single) { _reading = false; Arrange(); } if (v != _view) { _view = v; _found = null; _search.Text = ""; _sel = null; _open = null; _shown = 0; View.Say("sf:envelope", "No message selected"); _scroll.Offset = default; } Boxes(); Tools(); Go(Load(false)); if (v.One && AccountOf(v.Account) is { } a) Go(Sync(a, v.Folder, false)); else if (v != MailView.All && v != MailView.Snoozed) Go(CatchUp()); Pace(); }

    async Task Load(bool keep)
    {
        int turn = ++_turn; var v = _view; var ask = MailQuery.Parse(_search.Text, DateTime.Now); bool wide = !ask.Empty && Store.Extra.SearchAll; int only = _only; var open = _open?.Key; var x0 = Store.Extra; var lists = new Lists(x0.Important.ToHashSet(StringComparer.OrdinalIgnoreCase), Marks.Of(x0.Snoozed.Where(s => !s.Back)), x0.Searches.FirstOrDefault(s => v.Folder == "*q:" + s.Id)?.Query); var back = Marks.Of(x0.Snoozed.Where(s => s.Back)); var gone = _gone.ToHashSet(); var found = _found; bool group = Set.Threaded && found is null; var accounts = Set.Accounts.ToList();
        var (threads, unread, sig) = await Task.Run(() =>
        {
            var hs = found ?? (wide ? Once(Everywhere(accounts, r => r is not (FolderRole.Trash or FolderRole.Junk or FolderRole.Flagged))) : Of(v, accounts, open, lists)); var l = hs.Where(h => !gone.Contains(h.Key)).ToList(); if (found is null && !wide && v != MailView.Snoozed && lists.Off.Any) l = l.Where(h => !lists.Off.Has(h)).ToList(); int un = l.Count(h => !h.Seen);
            if (!ask.Empty && found is null) l = l.Where(ask.Match).ToList(); if (only > 0) l = l.Where(h => only == 1 ? !h.Seen || h.Key == open : only == 2 ? h.Flagged : h.HasAttachments).ToList();
            // (accounts are grouped apart: the same thread in two accounts stays two)
            var t = group ? l.GroupBy(h => h.AccountId).SelectMany(MailText.Thread).OrderByDescending(x => back.Any && x.Messages.Any(back.Has)).ThenByDescending(x => x.Latest.Date).ToList() : l.OrderByDescending(h => back.Any && back.Has(h)).ThenByDescending(h => h.Date).Select(h => { var x = new MailThread(); x.Messages.Add(h); return x; }).ToList(); var s = new HashCode(); s.Add(v); s.Add(DateTime.Today); s.Add(only); foreach (var x in t) foreach (var h in x.Messages) { s.Add(h.Key); s.Add(h.Seen); s.Add(h.Flagged); s.Add(h.Answered); } return (t, un, s.ToHashCode().ToString());
        });
        if (turn != _turn || _closed) return; _count.Text = found is not null ? $"{found.Count} found on the server" : unread > 0 ? $"{unread} unread" : ""; _title.Text = found is not null ? "Search results" : NameOf(v) is { } own ? own : Store.Folders(v.Account).FirstOrDefault(f => f.FullName == v.Folder) is { } fi ? MailUi.Name(fi.Role, fi.Name) : v.Folder;
        if (keep && sig == _seen && _threads.Count == threads.Count && threads.Count > 0) return; _seen = sig; _threads = threads; if (_picking) { _picks.RemoveWhere(k => threads.All(t => t.Latest.Key != k)); if (_picks.Count == 0) Pick(false); else Picks(); } if (_open is { } o0 && Store.Steps.KeyOf(o0) is var nk && nk != o0.Key && threads.SelectMany(t => t.Messages).FirstOrDefault(m => m.Key == nk) is { } moved) _open = moved; if (_open is { } o) _sel = threads.FirstOrDefault(t => t.Messages.Any(m => m.Key == o.Key)) ?? _sel; Rows(keep); Tools();
    }
    void Rows(bool keep)
    {
        int n = Math.Max(60, keep ? _shown : 0);
        if (keep && _threads.Count > 0)
        {
            // Rows that stay aren't made anew: new mail may come between pressing and letting go.
            var want = _threads.Take(n).ToList(); var keys = want.Select(t => t.Latest.Key).ToHashSet(); var have = new Dictionary<string, MailRow>(); foreach (var c in _rows.Children.ToList()) if (c is MailRow r && keys.Contains(r.Thread.Latest.Key) && have.TryAdd(r.Thread.Latest.Key, r)) { } else _rows.Children.Remove(c);
            for (int i = 0; i < want.Count; i++) { var t = want[i]; if (have.TryGetValue(t.Latest.Key, out var r)) { r.Renew(t); int at = _rows.Children.IndexOf(r); if (at != i) _rows.Children.Move(at, i); } else _rows.Children.Insert(i, r = new MailRow(this, t)); r.On = _sel is { } s && s.Messages.Any(m => m.Key == t.Latest.Key); }
            _shown = want.Count; return;
        }
        _rows.Children.Clear(); _shown = 0; if (!keep) _scroll.Offset = default; if (_threads.Count == 0) { _rows.Children.Add(Empty()); return; } Add(n);
    }
    void Add(int n) { foreach (var t in _threads.Skip(_shown).Take(n)) _rows.Children.Add(new MailRow(this, t) { On = _sel is { } s && s.Messages.Any(m => m.Key == t.Latest.Key) }); _shown = Math.Min(_threads.Count, _shown + n); }
    void MoreRows() { if (_shown < _threads.Count) { Add(80); return; } if (_loadingOlder || _found is not null || _search.Text.Length > 0 || _threads.Count == 0 || !_view.One && Set.Accounts.Count == 0 || !_view.One && _view != MailView.All || _scroll.Extent.Height <= _scroll.Viewport.Height || !MailService.Online) return; Go(Older()); }
    async Task Older()
    {
        _loadingOlder = true; try { var from = _view.One ? [(A: AccountOf(_view.Account)!, F: _view.Folder)] : Set.Accounts.Select(a => (A: a, F: InboxOf(a))).ToArray(); int got = 0; foreach (var (a, f) in from) { var k = a.Id + "/" + f; if (_noOlder.Contains(k)) continue; int n = await MailService.Instance.For(a).LoadOlder(f, 100); if (n == 0) _noOlder.Add(k); got += n; } if (got > 0) await Load(true); }
        catch (Exception e) { Log.Info("Mail older: " + e.GetType().Name); } finally { _loadingOlder = false; }
    }
    Control Empty()
    {
        var s = new StackPanel { Margin = new Thickness(24, 60, 24, 20), Spacing = 8 }; void Say(string glyph, string t, string d) { s.Children.Add(Ui.Icon(glyph, 34, P.SubText)); var a = Text(t, 15, weight: FontWeight.SemiBold, wrap: true); a.TextAlignment = TextAlignment.Center; s.Children.Add(a); var b = Text(d, 13, sub: true, wrap: true); b.TextAlignment = TextAlignment.Center; s.Children.Add(b); } void Act(string t, Action a) { var b = new GlassButton(null, t, accent: true) { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0) }; b.Click += a; s.Children.Add(b); }
        if (Set.Accounts.Count == 0) { Say("sf:envelope", "Add your first account", "Gmail, Outlook.com, Yahoo, iCloud or any account with IMAP."); Act("Add account…", () => Go(EditAccount(null))); }
        else if (_found is not null || _search.Text.Length > 0) { Say("sf:magnifyingglass", "No matches here", _found is null ? "Press Return to search the server too. You can also write from:anna, subject:trip, has:file, is:unread or after:2026-03-01." : "The server has none either."); if (_found is null) Act("Search the server", () => Go(SearchServer())); } else if (_busy > 0) Say("sf:tray", "Checking for mail…", ""); else if (_only > 0) { Say("sf:line.3.horizontal.decrease.circle", _only == 1 ? "No unread mail here" : _only == 2 ? "No flagged mail here" : "No mail with files here", "A filter is on."); Act("Show everything", () => { _only = 0; _filter.GlyphText = "sf:line.3.horizontal.decrease.circle"; _seen = ""; Go(Load(false)); }); } else if (_view == MailView.Unread) Say("sf:envelope.open", "Everything is read", ""); else if (_view == MailView.Today) Say("sf:sun.max", "No mail today", ""); else if (_view == MailView.Files) Say("sf:paperclip", "No mail with files", ""); else if (_view == MailView.Snoozed) Say("sf:clock", "Nothing is put off", "The clock above a message takes it out of the list until you want it."); else if (_view == MailView.Important) Say("sf:star", "Nothing from important people", "Mark someone in the ⋯ menu above a message."); else if (_view == MailView.Flagged) Say("sf:flag", "No flagged mail", "Flag a message (swipe or the flag button) to keep it here."); else Say("sf:tray", "Nothing here", "New mail shows up by itself. ⇧⌘N checks again."); return s;
    }
    internal void Repaint() { foreach (var r in _rows.Children.OfType<MailRow>()) { r.Fill(); r.On = _sel is { } s && s.Messages.Any(m => m.Key == r.Thread.Latest.Key); } _seen = ""; Tools(); }
    internal MailHeader? Find(string key) => Store.Steps.Find(key) ?? _threads.SelectMany(t => t.Messages).FirstOrDefault(m => m.Key == key) ?? Set.Accounts.SelectMany(a => Store.Folders(a.Id).Select(f => Store.Ready(a.Id, f.FullName)).OfType<FolderCache>()).SelectMany(Store.Headers).FirstOrDefault(h => h.Key == key);
    public void FocusSearch() { if (_single && _reading) Back(); _search.Box.Focus(); _search.Box.SelectAll(); }
    async Task SearchServer()
    {
        var text = _search.Text.Trim(); if (text.Length == 0) return; _typed.Stop(); _foundFor = text; _title.Text = "Searching the server…"; _count.Text = ""; try
        {
            var ask = MailQuery.Parse(text, DateTime.Now); (MailAccount, string)[] where = Store.Extra.SearchAll ? Set.Accounts.SelectMany(a => Everything(a).Select(f => (a, f))).ToArray() : _view.One ? [(AccountOf(_view.Account)!, _view.Folder)] : Set.Accounts.Select(a => (a, InboxOf(a))).ToArray(); var all = await Task.WhenAll(where.Select(w => MailService.Instance.For(w.Item1).Search(w.Item2, ask))); if (_foundFor != text || _search.Text.Trim() != text) return; _found = Once(all.SelectMany(x => x)).ToList(); await Load(false);
        }
        catch (Exception e) { Toast("Search didn't work: " + MailService.Friendly(e)); await Load(false); }
    }

    /// <summary>Where "everywhere" is: Gmail's All Mail holds everything; elsewhere every folder but Trash and Junk.</summary>
    static IEnumerable<string> Everything(MailAccount a) { var fs = Store.Folders(a.Id); return fs.FirstOrDefault(f => f.Role == FolderRole.All) is { } all ? [all.FullName] : fs.Count == 0 ? ["INBOX"] : fs.Where(f => f.Role is not (FolderRole.Trash or FolderRole.Junk or FolderRole.Flagged)).Take(60).Select(f => f.FullName); }

    // ───────── a message ─────────

    internal async Task OpenThread(MailThread t, MailHeader? which = null)
    {
        var h = which ?? t.Messages.FirstOrDefault(m => !m.Seen) ?? t.Latest; if (RoleOf(h) == FolderRole.Drafts) { await OpenDraft(h); return; } _sel = t; _open = h; if (IsBack(t)) { Store.Extra.Snoozed.RemoveAll(s => s.Back && t.Messages.Any(m => Is(s, m))); Store.SaveSettings(); Boxes(); } foreach (var r in _rows.Children.OfType<MailRow>()) r.On = r.Thread == t; if (IsActive || MacApp.Headless) _grid.Focus(); if (_single) { _reading = true; Arrange(); } View.Header = h; View.Above = t.Messages.Count > 1 ? Chips(t, h) : null; Tools(); int turn = ++_openTurn;
        var get = MailService.Instance.For(AccountOf(h)!).GetMessage(h); if (await Task.WhenAny(get, Task.Delay(180)) != get && turn == _openTurn) View.Say("sf:envelope", "Loading…"); try { var m = await get; if (turn != _openTurn) return; await View.Show(m, h.Key); } catch (Exception e) { if (turn == _openTurn) View.Say("sf:exclamationmark.triangle", "Couldn't open this message", MailService.Friendly(e)); return; }
        if (!h.Seen && turn == _openTurn) await Flags([h], MessageFlags.Seen, true);
    }
    Control Chips(MailThread t, MailHeader now)
    {
        var s = new StackPanel { Orientation = Orientation.Horizontal }; foreach (var m in t.Messages) { var b = new GlassButton(null, $"{(m.Seen ? "" : "● ")}{m.Sender} · {MailUi.When(m.Date)}", accent: m == now) { Margin = new Thickness(0, 4, 8, 4) }; b.Click += () => Go(OpenThread(t, m)); s.Children.Add(b); if (m == now) b.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(b.BringIntoView, DispatcherPriority.Background); } return new ScrollViewer { Content = s, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Margin = new Thickness(-6, 0, 0, 0), Padding = new Thickness(6, 2, 6, 6) };
    }
    async Task OpenDraft(MailHeader h)
    {
        if (Store.Steps.IsGhost(h)) { Toast("It's still on its way to Drafts. Open it once this Mac is online."); return; }
        if (MailApp.Writing.FirstOrDefault(w => w.Draft.AccountId == h.AccountId && w.Draft.ServerUid == h.Uid) is { } there) { there.Front(null); return; } if (_local.FirstOrDefault(d => d.AccountId == h.AccountId && d.ServerUid == h.Uid) is { } mine) { MacApp.Beside(new ComposeWindow(mine)); return; } // (the copy here is newer)
        try { var m = await MailService.Instance.For(AccountOf(h)!).GetMessage(h); MacApp.Beside(new ComposeWindow(await ComposeWindow.From(m, h))); } catch (Exception e) { Toast("Couldn't open the draft: " + MailService.Friendly(e)); }
    }
    public void Compose(Draft? d)
    {
        if (Set.Accounts.Count == 0) { Toast("Add an account first."); Go(EditAccount(null)); return; } d ??= new Draft(); if (AccountOf(d.AccountId) is null) d.AccountId = _view.One ? _view.Account : Set.Accounts[0].Id; var w = new ComposeWindow(d); if (Linger.Hidden) { Arctolite.UI.Front.InDock(true); w.Closed += (_, _) => { if (Linger.Hidden && MailApp.Writing.Count + MailApp.Reading.Count == 0) Arctolite.UI.Front.InDock(false); }; } MacApp.Beside(w); w.Activate();
    }
    public void Answer(string what, MimeMessage m, MailHeader? h) { if (what == "redirect") { Go(Redirect(m, h)); return; } if (Set.Accounts.Count == 0) { Compose(null); return; } var to = m.To.Mailboxes.Concat(m.Cc.Mailboxes).Select(a => a.Address).ToHashSet(StringComparer.OrdinalIgnoreCase); var a = h?.AccountId ?? (Set.Accounts.FirstOrDefault(x => MailAlias.Of(x).Any(to.Contains)) ?? Set.Accounts[0]).Id; Go(Make()); async Task Make() => Compose(await ComposeWindow.From(what, m, h, a)); }

    void Tools() { bool on = _sel is not null && _open is not null; _tools.IsVisible = on; if (!on) return; _flag.GlyphText = _sel!.AnyFlagged ? "sf:flag.fill" : "sf:flag"; _read.GlyphText = _open!.Seen ? "sf:envelope.badge" : "sf:envelope.open"; AutomationProperties.SetName(_read, _open.Seen ? "Mark as unread (⇧⌘U)" : "Mark as read (⇧⌘U)"); }
    void MessageMenu()
    {
        if (View.Message is not { } m) return; var l = new List<MenuItemSpec>(); if (AskAI.Available) { l.Add(new("sf:sparkles", "Summarise this email", () => Go(AskIt("Summarise this email in a few sentences, and list anything I need to do.")))); l.Add(new("sf:sparkles", "Draft a reply with Arctolite AI", () => Go(AskIt("Draft a short, friendly reply to this email. Write only the reply.")))); l.Add(new("-", "-", null)); }
        l.Add(new("sf:arrowshape.turn.up.forward", "Redirect…", () => View.Do("redirect"), Hint: "⇧⌘E")); if (View.CanLoadImages) l.Add(new("sf:photo", "Load images", View.LoadImages)); if (View.CanFlip) l.Add(new(View.IsDark ? "sf:sun.max" : "sf:moon", View.IsDark ? "Show original colours" : "Show dark colours", View.Flip, Hint: "⇧⌘D")); l.Add(new("sf:textformat.size.larger", "Bigger text", () => View.Bigger(1.15), Hint: "⌘+")); l.Add(new("sf:textformat.size.smaller", "Smaller text", () => View.Bigger(1 / 1.15), Hint: "⌘−")); l.Add(new("-", "-", null)); if (_sel is { } t && _open is { } h)
        {
            l.Add(new("sf:macwindow", "Open in its own window", () => Go(OpenOwn(t)))); if (h.FromAddress.Length > 0) { l.Add(new(IsImportant(h) ? "sf:star.slash" : "sf:star", IsImportant(h) ? "Not an important person" : "Important person", () => Important(h))); l.Add(new("sf:gearshape.2", "Make a rule from this…", () => Go(EditRule(new MailRule { Name = h.Sender, Conditions = { new() { Part = MailRulePart.From, Text = h.FromAddress } } }, true)))); bool off = Store.Extra.Blocked.Contains(h.FromAddress.ToLowerInvariant()); l.Add(new("sf:hand.raised", off ? "Unblock sender" : "Block sender…", () => Go(Block(h.FromAddress)))); }
            l.Add(new("sf:xmark.bin", InJunk([t]) ? "Not junk" : "Move to Junk", () => Go(Junk([t])))); l.Add(new("-", "-", null));
        }
        l.Add(new("sf:list.bullet.rectangle", View.ShowsHeaders ? "Hide technical details" : "Show technical details", View.FlipHeaders)); l.Add(new("sf:printer", "Print…", View.Print, Hint: "⌘P")); if (View.HasFiles) l.Add(new("sf:square.and.arrow.down", "Save all attachments…", () => Go(View.SaveAll()))); l.Add(new("sf:doc", "Save as .eml file…", () => Go(View.SaveMessage()))); ShowMenu(l, _tools.Children[^1]);
        async Task AskIt(string q) { var text = await Task.Run(() => MailBody.Plain(m)); if (!AskAI.Ask(View.Parts!.Subject, $"From: {_open?.Sender}\nSubject: {View.Parts.Subject}\n\n{text}", q)) Toast("Couldn't hand it to Arctolite AI."); }
    }

    // ───────── doing things with messages ─────────

    /// <summary>Answers from the list, without opening the message first: to the newest one that somebody else wrote.</summary>
    async Task AnswerRow(string what, MailThread t)
    {
        var h = t == _sel && _open is { } o ? o : t.Messages.LastOrDefault(m => !IsOutgoing(m)) ?? t.Latest; if (h == _open && View.Message is { } shown) { Answer(what, shown, h); return; } if (AccountOf(h) is not { } a) return; try { Answer(what, await MailService.Instance.For(a).GetMessage(h), h); } catch (Exception e) { Toast("The message couldn't be loaded: " + MailService.Friendly(e)); }
    }
    internal void RowMenu(MailThread t) => ShowMenu([.. RoleOf(t.Latest) == FolderRole.Drafts ? Array.Empty<MenuItemSpec>() : [new("sf:arrowshape.turn.up.left", "Reply", () => Go(AnswerRow("reply", t))), new("sf:arrowshape.turn.up.left.2", "Reply all", () => Go(AnswerRow("all", t))), new("sf:arrowshape.turn.up.right", "Forward", () => Go(AnswerRow("forward", t))), new("-", "-", null)], new(t.AnyUnread ? "sf:envelope.open" : "sf:envelope.badge", t.AnyUnread ? "Mark as read" : "Mark as unread", () => Swiped(SwipeAction.ToggleRead, t)), new("sf:flag", t.AnyFlagged ? "Remove flag" : "Flag", () => Swiped(SwipeAction.ToggleFlag, t)), new("sf:clock", PutOff(t) is null ? "Put off until…" : "Put off again or bring back…", () => Dispatcher.UIThread.Post(() => SnoozeMenu([t], null))), new("sf:archivebox", "Archive", () => Swiped(SwipeAction.Archive, t)), new("sf:folder", "Move to…", () => Go(MoveTo([t]))), new("sf:xmark.bin", InJunk([t]) ? "Not junk" : "Move to Junk", () => Go(Junk([t]))), new("sf:macwindow", "Open in its own window", () => Go(OpenOwn(t))), new("sf:checkmark.circle", "Choose several…", () => { Pick(true); if (!IsPicked(t)) RowClicked(t, KeyModifiers.None); }), new("-", "-", null), new("sf:trash", "Delete", () => Swiped(SwipeAction.Trash, t), Danger: true)], null);
    internal void Swiped(SwipeAction a, MailThread t) { switch (a) { case SwipeAction.ToggleRead: Go(Flags(t.AnyUnread ? t.Messages.Where(m => !m.Seen).ToList() : [t.Latest], MessageFlags.Seen, t.AnyUnread)); break; case SwipeAction.ToggleFlag: Go(Flags(t.AnyFlagged ? t.Messages.Where(m => m.Flagged).ToList() : [t.Latest], MessageFlags.Flagged, !t.AnyFlagged)); break; case SwipeAction.Archive: Go(ToArchive([t])); break; case SwipeAction.Trash: Go(ToTrash([t])); break; } }
    public void ToggleRead() { if (_open is { } h) Go(Flags([h], MessageFlags.Seen, !h.Seen)); } public void ToggleFlag() { if (_sel is { } t) Swiped(SwipeAction.ToggleFlag, t); } public void Archive() { if (_picking) { Go(ToArchive(Picked)); return; } if (_sel is { } t) Go(ToArchive([t])); } public void Trash() { if (_picking) { Go(ToTrash(Picked)); return; } if (_sel is { } t) Go(ToTrash([t])); }
    public void Snooze() { if (_picking) SnoozeMenu(Picked, _bulk); else if (_sel is { } t) SnoozeMenu([t], _tools.Children[7]); } public void JunkIt() { if (_picking) { if (_picks.Count > 0) Go(Junk(Picked)); } else if (_sel is { } t) Go(Junk([t])); }
    internal async Task OpenOwn(MailThread t) { var h = t == _sel && _open is { } o ? o : t.Latest; if (RoleOf(h) == FolderRole.Drafts) { await OpenDraft(h); return; } if (AccountOf(h) is not { } a) return; var m = await MailService.Instance.For(a).GetMessage(h); EmlWindow.Show(m, h.Subject.Length > 0 ? h.Subject : "Message", h); if (!h.Seen) await Flags([h], MessageFlags.Seen, true); }
    public void OpenOwn() { if (_sel is { } t) Go(OpenOwn(t)); } public void ShowRules() => Go(Rules()); public void ShowBlocked() => Go(BlockedSenders());
    async Task Flags(IReadOnlyList<MailHeader> hs, MessageFlags f, bool on)
    {
        if (hs.Count == 0) return; var kept = Store.Steps.Flag(hs, f, on); Repaint(); Boxes(); await kept; await Through(hs.Select(h => h.AccountId));
    }
    async Task ToArchive(IReadOnlyList<MailThread> ts)
    {
        if (ts.Count == 0) return; string? To(string a) { var fs = Store.Folders(a); return (fs.FirstOrDefault(f => f.Role == FolderRole.Archive) ?? fs.FirstOrDefault(f => f.Role == FolderRole.All))?.FullName; } if (ts.Any(t => To(t.Latest.AccountId) is null)) { Toast("This account has no Archive folder. Use Move to… instead."); return; } if (ts.All(t => t.Messages.All(m => m.Folder == To(m.AccountId)))) { Toast(ts.Count > 1 ? "They're in the archive already." : "It's in the archive already."); return; } int n = ts.Sum(t => t.Messages.Count); await Move(ts, To, n > 1 ? $"Archived {n} messages" : "Archived");
    }
    async Task ToTrash(IReadOnlyList<MailThread> all)
    {
        if (all.Count == 0) return; string? To(string a) => Store.Folders(a).FirstOrDefault(f => f.Role == FolderRole.Trash)?.FullName; bool Last(MailThread t) => To(t.Latest.AccountId) is not { } to || t.Latest.Folder == to; var gone = all.Where(Last).ToList(); var ts = all.Where(t => !Last(t)).ToList();
        if (gone.Count > 0)
        {
            if (!MailService.Online) { Toast("Deleting for good needs the internet. Nothing was deleted."); return; } int g = gone.Sum(t => t.Messages.Count); if (!await Sheets.Confirm(g > 1 ? $"Delete {g} messages for good?" : "Delete for good?", gone.Any(t => To(t.Latest.AccountId) is null) ? g > 1 ? "This account has no Trash folder, so they can't be recovered." : "This account has no Trash folder, so the message can't be recovered." : g > 1 ? $"These {g} messages can't be recovered." : "Messages deleted from the Trash can't be recovered.", "Delete", danger: true)) return;
            Hide(gone, true); try { foreach (var x in gone.SelectMany(t => t.Messages).GroupBy(h => h.AccountId)) { await Store.Steps.Run(AccountOf(x.Key)!); await MailService.Instance.For(AccountOf(x.Key)!).DeleteForever(x.ToList()); } Unhide(gone); Unpick(); Toast("Deleted for good"); await Load(true); } catch (Exception e) { Hide(gone, false); Toast("Couldn't delete: " + MailService.Friendly(e)); return; }
        }
        if (ts.Count == 0) return; int n = ts.Sum(t => t.Messages.Count); if (Set.ConfirmDelete && !await Sheets.Confirm(n > 1 ? $"Delete {n} messages?" : "Delete this message?", n > 1 ? "They move to the Trash." : "This message moves to the Trash.", "Delete", danger: true)) return; await Move(ts, To, n > 1 ? $"Moved {n} messages to Trash" : "Moved to Trash");
    }
    async Task MoveTo(IReadOnlyList<MailThread> ts)
    {
        if (ts.Count == 0) return; var a = ts[0].Latest.AccountId; if (ts.Any(t => t.Latest.AccountId != a)) { Toast("These are from different accounts. Move them one account at a time."); return; } var from = ts.Select(t => t.Latest.Folder).Distinct().ToList(); var fs = Store.Folders(a).Where(f => !(from.Count == 1 && f.FullName == from[0]) && f.Role is not (FolderRole.Flagged or FolderRole.All)).ToList(); int i = await Sheets.Pick("Move to", fs.Select(f => (MailUi.Glyph(f.Role), MailUi.Name(f.Role, f.Name))).ToList()); if (i >= 0 && i < fs.Count) await Move(ts, _ => fs[i].FullName, "Moved to " + MailUi.Name(fs[i].Role, fs[i].Name));
    }
    /// <summary>Gone from the list at once, moved on the server, and back again with Undo.</summary>
    async Task Move(IReadOnlyList<MailThread> ts, Func<string, string?> to, string said, bool? junk = null)
    {
        Hide(ts, true); int all = ts.Sum(t => t.Messages.Count); var went = new List<MailSteps.Went>(); foreach (var g in ts.SelectMany(t => t.Messages).GroupBy(h => h.AccountId).ToList()) if (to(g.Key) is { } f) went.AddRange(await Store.Steps.Move(g.ToList(), f, junk));
        Unhide(ts); Unpick(); Boxes(); await Load(true); if (went.Count == 0) { Toast("Check for mail first, then try again."); return; } Toast(said, "Undo", () => Go(Back())); await Through(went.Select(w => w.Now.AccountId));
        async Task Back()
        {
            var back = new List<MailSteps.Went>(); foreach (var g in went.GroupBy(w => (w.Now.AccountId, w.From))) back.AddRange(await Store.Steps.Move(g.Select(w => w.Now).ToList(), g.Key.From, junk is { } j ? !j : null)); Boxes(); await Load(true); await Through(went.Select(w => w.Now.AccountId)); int n = back.Count(b => b.Step.Length == 0 || !Store.Steps.Failed(b.Step)); Toast(n == went.Count ? "Put back" : $"Put back {n} of {went.Count}. The rest is still where it went, or gone.");
        }
    }
    /// <summary>Brings what was changed here to the server now, if there is a way; otherwise it waits.</summary>
    async Task Through(IEnumerable<string> accounts) { var l = accounts.Distinct().Select(AccountOf).OfType<MailAccount>().ToList(); if (l.Count == 0) return; Away(); await Task.WhenAll(l.Select(Store.Steps.Run)); if (_closed) return; Boxes(); Away(); await Load(true); }
    void Away() { int n = Store.Steps.Count; if (MailService.Online) { if (_busy == 0) SetSubtitle(null); } else SetSubtitle(n == 0 ? "Offline" : n == 1 ? "Offline · 1 change waiting" : $"Offline · {n} changes waiting"); }
    void OnStep(string what) => Ui_(() => { Boxes(); _seen = ""; Go(Load(true)); if (Windows().Any(w => w.IsActive)) Toast(what); else { Notices.AskOnce(); Tell(new Notice("step-" + Guid.NewGuid().ToString("N"), DateTime.Now.AddSeconds(1), "Mail couldn't make a change", Store.Extra.NotifyContent ? what : "Open Mail to see the message.") { Moment = true }); } });
    void Unhide(IReadOnlyList<MailThread> ts) { var keys = ts.SelectMany(t => t.Messages).Select(m => m.Key).ToHashSet(); _gone.ExceptWith(keys); if (_found is not null) _found = _found.Where(h => !keys.Contains(h.Key)).ToList(); }
    void Hide(IReadOnlyList<MailThread> ts, bool on)
    {
        foreach (var m in ts.SelectMany(t => t.Messages)) if (on) _gone.Add(m.Key); else _gone.Remove(m.Key); if (!on) { _seen = ""; Go(Load(true)); return; } foreach (var t in ts.ToList()) Leave(t, ts.Count == 1);
    }
    /// <summary>Takes a row out of the list; the message beside it changes to the next one.</summary>
    void Leave(MailThread t, bool next)
    {
        int i = _threads.IndexOf(t); if (_rows.Children.OfType<MailRow>().FirstOrDefault(r => r.Thread == t) is { } row) { _rows.Children.Remove(row); _shown--; } _threads.Remove(t); _seen = ""; _turn++; if (_threads.Count == 0) Rows(true);
        if (_sel != t) return; _sel = null; _open = null; _openTurn++; Tools(); View.Say("sf:envelope", "No message selected"); if (_single) Back(); else if (next && _threads.Count > 0) { var n = _threads[Math.Clamp(i, 0, _threads.Count - 1)]; if (RoleOf(n.Latest) != FolderRole.Drafts) Go(OpenThread(n)); }
    }

    // ───────── the side bar, narrow windows, keys ─────────

    void Boxes()
    {
        _boxes.Children.Clear(); int Unread(MailAccount a, MailFolderInfo f) => Store.Ready(a.Id, f.FullName) is { Synced: not null } c && f.Role == FolderRole.Inbox ? c.Unread : f.Unread; void Row(string glyph, string name, int n, bool on, Action act, int depth = 0, string? say = null, string unit = "unread", List<MenuItemSpec>? more = null, BoxAt? at = null)
        {
            var g = new DockPanel { VerticalAlignment = VerticalAlignment.Center }; if (n > 0) { var c = Text(n > 9999 ? "9999+" : n.ToString(), 12, sub: true, weight: FontWeight.SemiBold); DockPanel.SetDock(c, Dock.Right); g.Children.Add(c); } var i = Ui.Icon(glyph, 15, on ? P.Text : P.SubText); i.Width = 22; i.Margin = new Thickness(depth * 12, 0, 8, 0); DockPanel.SetDock(i, Dock.Left); g.Children.Add(i); g.Children.Add(Text(name, 14, weight: on ? FontWeight.SemiBold : null)); var b = new BoxRow(P, on) { Child = g, Height = 36, CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 0), Cursor = Cursors.Hand, Focusable = true, Tag = at }; b.OnClick(act); b.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space) { e.Handled = true; act(); } }; AutomationProperties.SetName(b, (say ?? name) + (n > 0 ? $", {n} {unit}" : "")); if (more is not null) b.PointerReleased += (_, e) => { if (e.InitialPressMouseButton == MouseButton.Right) { e.Handled = true; ShowMenu(more, b); } }; _boxes.Children.Add(b);
        }
        var acc = Set.Accounts; Row("sf:tray.2", "All Inboxes", acc.Sum(a => Store.Folders(a.Id).FirstOrDefault(f => f.Role == FolderRole.Inbox) is { } f ? Unread(a, f) : 0), _view == MailView.All, () => Open(MailView.All)); var x = Store.Extra;
        void View_(string glyph, MailView v, int n = 0, string unit = "unread") => Row(glyph, NameOf(v) ?? "Search", n, _view == v, () => Open(v), unit: unit); if (x.Smart) { View_("sf:envelope.badge", MailView.Unread); View_("sf:sun.max", MailView.Today); } View_("sf:flag", MailView.Flagged); if (x.Smart) View_("sf:paperclip", MailView.Files); if (x.Important.Count > 0) View_("sf:star", MailView.Important); if (x.Snoozed.Any(s => !s.Back) || _view == MailView.Snoozed) View_("sf:clock", MailView.Snoozed, x.Snoozed.Count(s => !s.Back && s.Sender.Length > 0), "put off"); foreach (var q in x.Searches) View_("sf:sparkle.magnifyingglass", new("", "*q:" + q.Id));
        if (Outbox.All.Count > 0) Row(Outbox.All.Any(d => d.Out is MailOut.Unsure or MailOut.Refused) ? "sf:exclamationmark.triangle" : "sf:tray.and.arrow.up", "Waiting to go out", Outbox.All.Count, false, () => { Drawer(false); ShowOutbox(); }, unit: "waiting"); if (x.FollowUps.Count > 0) Row("sf:bell", "Waiting for an answer", x.FollowUps.Count, false, () => { Drawer(false); ShowFollowUps(); }, unit: "waiting"); if (_local.Count > 0) Row("sf:pencil.and.outline", "Being written", 0, false, LocalMenu);
        foreach (var a in acc)
        {
            var g = new DockPanel { Margin = new Thickness(10, 14, 0, 2) }; var set = IconButton("sf:gearshape", "Settings of " + (a.Name.Length > 0 ? a.Name : a.Email), () => { Drawer(false); Go(EditAccount(a)); }); DockPanel.SetDock(set, Dock.Right); g.Children.Add(set); var dot = new Border { Width = 9, Height = 9, CornerRadius = new CornerRadius(4.5), Background = new SolidColorBrush(MailUi.ToColor(a.Color, Colors.SteelBlue)), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) }; DockPanel.SetDock(dot, Dock.Left); g.Children.Add(dot); g.Children.Add(Text(a.Name.Length > 0 ? a.Name : a.Email, 12.5, sub: true, weight: FontWeight.SemiBold)); _boxes.Children.Add(g);
            if (_errors.TryGetValue(a.Id, out var err)) { var e = new StackPanel { Margin = new Thickness(10, 0, 4, 6), Spacing = 6 }; e.Children.Add(Ui.Text(err, 12, Skin.Danger, wrap: true)); var fix = new GlassButton(null, "Fix account…") { HorizontalAlignment = HorizontalAlignment.Left }; fix.Click += () => { Drawer(false); Go(EditAccount(a)); }; e.Children.Add(fix); _boxes.Children.Add(e); }
            var fs = Store.Folders(a.Id); if (fs.Count == 0) fs = [new MailFolderInfo { FullName = "INBOX", Name = "Inbox", Role = FolderRole.Inbox }]; foreach (var f in fs) Row(MailUi.Glyph(f.Role), MailUi.Name(f.Role, f.Name), Unread(a, f), _view == new MailView(a.Id, f.FullName), () => Open(new(a.Id, f.FullName)), Math.Min(4, f.Depth), more: FolderItems(a, f), at: new(a.Id, f.FullName, f.Role, MailUi.Name(f.Role, f.Name)));
        }
        var add = new GlassButton(Glyph.Add, "Add account") { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 16, 0, 0) }; add.Click += () => { Drawer(false); Go(EditAccount(null)); }; _boxes.Children.Add(add); Stay();
    }
    sealed class BoxRow : PaintedBorder { readonly AppPalette _p; readonly bool _on; public BoxRow(AppPalette p, bool on) { _p = p; _on = on; ClipToBounds = false; Background = on ? MailUi.Fill(p) : Brushes.Transparent; PointerEntered += (_, _) => { if (!_on) Background = Skin.Hover; }; PointerExited += (_, _) => { if (!_on) Background = Brushes.Transparent; }; } public override void Render(DrawingContext dc) { if (_on) MailUi.Mark(dc, new Rect(Bounds.Size), _p); base.Render(dc); } }
    void LocalMenu() => ShowMenu(_local.Take(12).Select(d => new MenuItemSpec("sf:pencil", d.About.Length > 50 ? d.About[..50] + "…" : d.About, () => { Drawer(false); _local.Remove(d); if (d.Original is not null) Go(Redirect(d)); else MacApp.Beside(new ComposeWindow(d)); Boxes(); }, Hint: d.Changed.LocalDateTime.ToString("d MMM ") + TimeKit.Time(d.Changed.LocalDateTime))).ToList(), _boxes.Children.FirstOrDefault(c => AutomationProperties.GetName(c) == "Being written"), "Kept on this Mac");

    void Arrange()
    {
        double w = Bounds.Width > 0 ? Bounds.Width : Width; bool three = w >= 1180, one = w < 820; _single = one; if (three) Drawer(false); (_side.Parent as Panel)?.Children.Remove(_side); if (_drawerPanel.Child == _side) _drawerPanel.Child = null; if (three) _grid.Children.Insert(0, _side); else _drawerPanel.Child = _side; _side.IsVisible = true; _line1.IsVisible = three;
        _grid.ColumnDefinitions[0].Width = new GridLength(three ? 232 : 0); _grid.ColumnDefinitions[1].Width = one ? _reading ? new GridLength(0) : new GridLength(1, GridUnitType.Star) : new GridLength(three ? 368 : 340); _grid.ColumnDefinitions[2].Width = one && !_reading ? new GridLength(0) : new GridLength(1, GridUnitType.Star); _list.IsVisible = _line2.IsVisible = !one || !_reading; _message.IsVisible = !one || _reading; if (one) _line2.IsVisible = false; _drawerButton.IsVisible = !three && !(one && _reading); _backButton.IsVisible = one && _reading;
    }
    void Back() { if (!_single || !_reading) return; _reading = false; Arrange(); }
    void Drawer(bool on) { if (_drawer.IsVisible == on) return; _drawer.IsVisible = on; if (on) { _drawer.Opacity = 0; Anim.Fade(_drawer, 1, 130); } }
    internal bool DrawerOpen => _drawer.IsVisible;
    void More() => ShowMenu([new("sf:square.and.pencil", "New message", () => Compose(null), Hint: "⌘N"), new("sf:arrow.clockwise", "Check for mail", Refresh, Hint: "⇧⌘N"), new("sf:person.badge.plus", "Add account…", () => Go(EditAccount(null))), new("-", "-", null), new("sf:gearshape.2", "Rules…", () => Go(Rules())), new("sf:hand.raised", "Blocked senders…", () => Go(BlockedSenders())), new("-", "-", null), new(Set.Threaded ? "sf:list.bullet" : "sf:bubble.left.and.bubble.right", Set.Threaded ? "Show messages one by one" : "Group into conversations", () => { Set.Threaded = !Set.Threaded; Store.SaveSettings(); _seen = ""; Go(Load(false)); }), new(Glyph.Settings, "Settings…", () => Go(ShowSettings()), Hint: "⌘,")], _more);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e); if (!e.Handled && e.Key == Key.A && e.KeyModifiers == KeyModifiers.Meta && !Sheets.IsOpen && !Menu.IsOpen && FocusManager?.GetFocusedElement() is not TextBox and not SelectableTextBlock) { e.Handled = true; PickAll(); return; } if (e.Handled || Sheets.IsOpen || Menu.IsOpen || e.KeyModifiers != KeyModifiers.None || FocusManager?.GetFocusedElement() is TextBox) return; switch (e.Key)
        {
            case Key.J or Key.Down: Step(1); break; case Key.K or Key.Up: Step(-1); break; case Key.E: Archive(); break; case Key.S: ToggleFlag(); break; case Key.Delete or Key.Back: Trash(); break; case Key.F5: Refresh(); break; case Key.H: Snooze(); break; case Key.Escape: if (_picking) Pick(false); else if (_drawer.IsVisible) Drawer(false); else Back(); break; default: return;
        } e.Handled = true;
    }
    void Step(int by) { if (_threads.Count == 0) return; int i = _sel is { } s ? _threads.IndexOf(s) + by : 0; if (i < 0 || i >= _threads.Count) return; if (i >= _shown) Add(80); if (_rows.Children.OfType<MailRow>().ElementAtOrDefault(i) is { } r) r.BringIntoView(); var t = _threads[i]; if (RoleOf(t.Latest) == FolderRole.Drafts) { _sel = t; Repaint(); } else Go(OpenThread(t)); }
}
