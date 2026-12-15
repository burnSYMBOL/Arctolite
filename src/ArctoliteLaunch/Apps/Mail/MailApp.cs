using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Arctolite.Core.Apps.Mail;
using Arctolite.Services;
using Arctolite.UI.Apps.News;
using MailKit;
using MimeKit;

namespace Arctolite.UI.Apps.Mail;

/// <summary>Arctolite Mail: an iOS-style mail app for Gmail, Outlook.com, Yahoo, iCloud and any IMAP account.</summary>
public static class MailApp
{
    public static ArctoliteAppInfo Info => ArctoliteApps.Get("mail");

    /// <summary>
    /// Opens Mail (inside Arctolite). The argument can be a "mailto:" link (opens a new
    /// message), an .eml file (shows it) or a cached message from search ("arctolite-mail:message/…": opens its
    /// folder and the message); otherwise the inbox opens.
    /// </summary>
    public static void Open(string? arg)
    {
        MailStore.RefreshIfStale();
        if (arg is not null && arg.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) && MailStore.Shared.Settings.Accounts.Count > 0)
        {
            ComposeWindow.OpenMailto(arg, null);
            return;
        }
        if (Arctolite.Core.Search.Universal.AppLinks.TryParseMail(arg, out var account, out var folder, out var uid))
        {
            if (Application.Current.Windows.OfType<MailWindow>().FirstOrDefault() is { } open)
            {
                if (open.WindowState == WindowState.Minimized) open.WindowState = WindowState.Normal;
                open.Activate();
                open.ShowMessage(account, folder, uid);
                return;
            }
            var mw = new MailWindow(null);
            mw.Loaded += (_, _) => mw.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => mw.ShowMessage(account, folder, uid));
            mw.Show();
            mw.Activate();
            return;
        }
        if (arg is not null && File.Exists(arg) && arg.EndsWith(".eml", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var msg = MimeMessage.Load(arg);
                var ew = new EmlWindow(msg, arg);
                ew.Show();
                ew.Activate();
                return;
            }
            catch (Exception ex) { Log.Warn("Open .eml: " + ex.Message); }
        }
        var w = new MailWindow(arg is not null && arg.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) ? arg : null);
        w.Show();
        w.Activate();
    }

    internal static AppLook ParseLook(string? s) => Looks.Parse(s);

    /// <summary>The look a new window starts with (a saved Frosted or Gray, no longer offered, is "match Windows").</summary>
    internal static AppLook StartLook()
    {
        var s = MailStore.Shared.Settings;
        s.Look = Looks.MigrateText(s.Look);
        return ParseLook(s.Look);
    }
}

/// <summary>What the list shows: every inbox, everything flagged, or one folder of one account.</summary>
sealed record Mailbox(MailboxKind Kind, string? AccountId = null, string? Folder = null);
enum MailboxKind { AllInboxes, Flagged, Folder }

sealed class MailWindow : MailWindowBase
{
    static MailStore Store => MailStore.Shared;
    static MailSettings Cfg => Store.Settings;
    static MailService Service => MailService.Instance;

    Mailbox _box = new(MailboxKind.AllInboxes);
    readonly Grid _layout = new();
    readonly Border _side = new();
    readonly StackPanel _sideList = new() { Margin = new Thickness(10, 0, 10, 24) };
    readonly Grid _drawer = new() { Visibility = Visibility.Collapsed };
    readonly Grid _listPane = new();
    readonly TextBlock _listTitle, _listSub;
    readonly GlassTextBox _search = new("Search");
    readonly ScrollViewer _listScroll;
    readonly StackPanel _listHost = new();
    readonly StackPanel _rows = new();
    /// <summary>The open message's glow / outline: one for the whole list, following the selection.</summary>
    readonly MailSelectionHighlight _highlight = new();
    internal MailSelectionHighlight Highlight => _highlight;
    /// <summary>
    /// 3.19.1: the open mailbox's glow / outline in the Mailboxes list (All Inboxes, Flagged, Inbox, Sent, Spam…): the
    /// same single overlay as the open message's (one element that moves to the selected row, never one per row) and
    /// the same Mail setting, so one choice styles both selections.
    /// </summary>
    readonly MailSelectionHighlight _folderHighlight = new();
    readonly Border _pull = new();
    readonly Border _empty = new() { Visibility = Visibility.Collapsed };
    readonly Grid _messagePane = new();
    readonly MessageView _view;
    readonly StackPanel _msgTools = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    readonly Border _msgPlaceholder = new();
    GlassButton? _backButton, _menuButton;
    // 3.18: shared wake-ups, never stretched (notifications). 3.19: with push (IMAP IDLE) live, a tick leaves that inbox
    // alone (safety net only); it polls inboxes without push and refreshes other shown folders on a slow schedule.
    readonly Ticker _timer = new(Arctolite.Core.Power.TickKind.Critical) { Interval = MailPushPolicy.PollInterval };
    readonly HashSet<string> _syncAgain = new();
    static bool _exitHooked;
    readonly Dictionary<string, string> _errors = new();
    readonly HashSet<string> _syncing = new();

    List<MailThread> _threads = new();
    List<MailHeader>? _searchResults;
    int _shown;
    readonly Dictionary<string, MailRow> _rowByKey = new();
    MailThread? _openThread;
    MailHeader? _openHeader;
    int _openGen;
    bool _narrow, _wide;
    readonly string? _pendingMailto;

    public MailWindow(string? mailto) : base(MailApp.StartLook(), 1280, 840)
    {
        RegisterContext(() => _view.Message is { } cm && _openHeader is { } ch ? new AppContextInfo { SelectedText = $"From: {ch.Sender}\nSubject: {ch.Subject}\n\n{ComposeWindow.OriginalText(cm)}", Description = "the e-mail “" + ch.Subject + "”" } : null); // Ask AI / Send to
        _pendingMailto = mailto;
        _view = new MessageView(this);
        _view.MailtoClicked += url => ComposeWindow.OpenMailto(url, this);
        _view.ThreadMessagePicked += h => _ = OpenHeader(h, _openThread);
        _listTitle = Ui.Text("", 26, P.Text, FontWeights.Bold);
        _listTitle.FontFamily = Theme.DisplayFont;
        _listSub = Ui.Text("", 13, P.SubText);
        _listHost.Children.Add(_pull);
        // The rows, with the selection's highlight lying over them (it draws only round the selected row).
        var rowsLayer = new Grid();
        rowsLayer.Children.Add(_rows);
        rowsLayer.Children.Add(_highlight);
        _rows.SizeChanged += (_, _) => _highlight.InvalidateVisual(); // rows above it came or went
        _listHost.Children.Add(rowsLayer);
        _listScroll = new ScrollViewer { Content = _listHost, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly, Focusable = false };
        var pull = new PullToRefresh(_listScroll, _pull, P.SubText);
        pull.Refresh += () => _ = SyncCurrent(true);
        _listScroll.ScrollChanged += (_, e) =>
        {
            if (e.VerticalOffset + e.ViewportHeight > e.ExtentHeight - 600) { if (!AppendMore(60) && e.VerticalChange > 0) _ = LoadOlder(); }
        };

        BuildActions();
        BuildLayout();
        TitleText.Text = "Mail";

        Store.Changed += OnStoreChanged;
        LookChanged += Rebuild;
        Sheets.AllClosed += ThawIfIdle;
        Menu.Closed += ThawIfIdle;
        SizeChanged += (_, _) => UpdateLayoutMode();
        PreviewKeyDown += OnKey;
        _search.Box.TextChanged += (_, _) => { if (_search.Text.Length == 0) _searchResults = null; RenderList(); };
        _search.Box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; _ = ServerSearch(); }
            else if (e.Key == Key.Escape) { e.Handled = true; _search.Text = ""; _searchResults = null; RenderList(); }
        };
        _timer.Tick += (_, _) => TimerSync();
        _timer.Start();
        MailService.Woke += OnWoke;
        if (!_exitHooked && Application.Current is { } app) { _exitHooked = true; app.Exit += (_, _) => Service.StopAll(); }
        Closed += (_, _) =>
        {
            Store.Changed -= OnStoreChanged;
            MailService.Woke -= OnWoke;
            _timer.Stop();
            _view.Html.DisposeView();
            if (!Application.Current.Windows.OfType<MailWindow>().Any(w => w != this))
                foreach (var a in Cfg.Accounts) Service.For(a).StopWatching();
            Store.SaveAddresses();
        };
        Loaded += async (_, _) =>
        {
            UpdateLayoutMode();
            RenderSidebar();
            RenderList();
            if (Cfg.Accounts.Count == 0)
            {
                // The add-account sheet starts the new account itself.
                await AddAccount();
                if (_pendingMailto is not null && Cfg.Accounts.Count > 0) ComposeWindow.OpenMailto(_pendingMailto, this);
                return;
            }
            if (_pendingMailto is not null) ComposeWindow.OpenMailto(_pendingMailto, this);
            await StartAccounts();
        };
    }

    // ───────── layout ─────────

    void BuildActions()
    {
        Actions.Children.Clear();
        Leading.Children.Clear();
        _menuButton = IconButton("", "Mailboxes", () => ToggleDrawer(_drawer.Visibility != Visibility.Visible));
        _menuButton.Margin = new Thickness(0, 0, 8, 0);
        _backButton = IconButton(Glyph.Back, "Back (Esc)", CloseMessage);
        _backButton.Margin = new Thickness(0, 0, 8, 0);
        Leading.Children.Add(_backButton);
        Leading.Children.Add(_menuButton);
        AddAction(Glyph.Refresh, "Check for mail (F5)", () => _ = SyncCurrent(true));
        AddAction("", "New message (Ctrl+N)", () => Compose(ComposeMode.New));
        GlassButton? more = null;
        more = AddAction(Glyph.More, "More", () => _ = MoreMenu(more));
        UpdateLeading();
    }

    void BuildLayout()
    {
        _layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(260) });
        _layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(400) });
        _layout.ColumnDefinitions.Add(new ColumnDefinition());
        // The mailboxes, with the open one's highlight lying over them (like the message list's).
        var sideLayer = new Grid();
        sideLayer.Children.Add(_sideList);
        sideLayer.Children.Add(_folderHighlight);
        _sideList.SizeChanged += (_, _) => _folderHighlight.InvalidateVisual();
        var sideScroll = new ScrollViewer { Content = sideLayer, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly };
        sideScroll.ManipulationBoundaryFeedback += (_, e) => e.Handled = true;
        _side.Child = sideScroll;

        // List pane: title, search, rows.
        _listPane.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _listPane.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _listPane.RowDefinitions.Add(new RowDefinition());
        var head = new StackPanel { Margin = new Thickness(20, 0, 16, 8) };
        head.Children.Add(_listTitle);
        head.Children.Add(_listSub);
        _listPane.Children.Add(head);
        _search.Margin = new Thickness(14, 0, 14, 8);
        Grid.SetRow(_search, 1);
        _listPane.Children.Add(_search);
        Grid.SetRow(_listScroll, 2);
        _listPane.Children.Add(_listScroll);
        Grid.SetRow(_empty, 2);
        _listPane.Children.Add(_empty);
        Grid.SetColumn(_listPane, 1);
        _layout.Children.Add(_listPane);

        // Message pane: tools row and the message.
        _messagePane.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _messagePane.RowDefinitions.Add(new RowDefinition());
        var tools = new Border { Padding = new Thickness(14, 0, 14, 6), Child = _msgTools };
        _messagePane.Children.Add(tools);
        Grid.SetRow(_view, 1);
        _messagePane.Children.Add(_view);
        Grid.SetRow(_msgPlaceholder, 1);
        _messagePane.Children.Add(_msgPlaceholder);
        Grid.SetColumn(_messagePane, 2);
        _layout.Children.Add(_messagePane);

        var dim = new Border { Background = new SolidColorBrush(Color.FromArgb(0x66, 0, 0, 0)) };
        dim.MouseDown += (_, e) => { e.Handled = true; ToggleDrawer(false); };
        dim.TouchDown += (_, e) => { e.Handled = true; ToggleDrawer(false); };
        _drawer.Children.Add(dim);
        Grid.SetColumnSpan(_drawer, 3);
        _layout.Children.Add(_drawer);
        Body.Children.Add(_layout);
        ShowPlaceholder();
        ApplyColors();
    }

    void ApplyColors()
    {
        _side.BorderBrush = P.Line;
        _side.BorderThickness = new Thickness(0, 0, 1, 0);
        _side.Background = _narrow ? P.Solid : Brushes.Transparent;
        _listPane.Background = P.Pane;
        _messagePane.Background = P.Pane;
        _listTitle.Foreground = P.Text;
        _listSub.Foreground = P.SubText;
    }

    /// <summary>Wide: mailboxes | list | message. Medium: list | message (mailboxes slide in). Narrow: one at a time.</summary>
    void UpdateLayoutMode()
    {
        double w = ActualWidth;
        if (w <= 0) return;
        bool wide = w >= 1180, narrow = w < 820;
        if (wide == _wide && narrow == _narrow && _side.Parent is not null) { UpdateColumns(); return; }
        _wide = wide;
        _narrow = narrow;
        if (_side.Parent is Panel old) old.Children.Remove(_side);
        if (wide)
        {
            Grid.SetColumn(_side, 0);
            _side.Width = double.NaN;
            _layout.Children.Insert(0, _side);
            _drawer.Visibility = Visibility.Collapsed;
            ThawIfIdle();
        }
        else
        {
            _side.Width = 290;
            _side.HorizontalAlignment = HorizontalAlignment.Left;
            _drawer.Children.Add(_side);
        }
        ApplyColors();
        UpdateColumns();
    }

    bool MessageShowing => _openHeader is not null;

    void UpdateColumns()
    {
        var c = _layout.ColumnDefinitions;
        if (_wide) { c[0].Width = new GridLength(260); c[1].Width = new GridLength(Math.Min(440, Math.Max(340, ActualWidth * 0.3))); c[2].Width = new GridLength(1, GridUnitType.Star); }
        else if (!_narrow) { c[0].Width = new GridLength(0); c[1].Width = new GridLength(Math.Max(320, ActualWidth * 0.38)); c[2].Width = new GridLength(1, GridUnitType.Star); }
        else
        {
            // One pane at a time: the list, or the open message.
            c[0].Width = new GridLength(0);
            c[1].Width = MessageShowing ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
            c[2].Width = MessageShowing ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        }
        _listPane.Visibility = _narrow && MessageShowing ? Visibility.Collapsed : Visibility.Visible;
        _messagePane.Visibility = _narrow && !MessageShowing ? Visibility.Collapsed : Visibility.Visible;
        // Edge's page covers the message pane: notices show at the top when it's on screen.
        Toasts.VerticalAlignment = MessageShowing ? VerticalAlignment.Top : VerticalAlignment.Bottom;
        Toasts.Margin = MessageShowing ? new Thickness(0, 10, 0, 0) : new Thickness(0, 0, 0, 72);
        UpdateLeading();
    }

    void UpdateLeading()
    {
        if (_backButton is not null) _backButton.Visibility = _narrow && MessageShowing ? Visibility.Visible : Visibility.Collapsed;
        if (_menuButton is not null) _menuButton.Visibility = !_wide && !(_narrow && MessageShowing) ? Visibility.Visible : Visibility.Collapsed;
    }

    void ToggleDrawer(bool open)
    {
        if (_wide) return;
        if (open && MessageShowing) _ = _view.Html.FreezeAsync();
        _drawer.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        if (open) Anim.FadeIn(_drawer, 140);
        else ThawIfIdle();
    }

    void Rebuild()
    {
        Cfg.Look = P.Chosen.ToString();
        ApplyColors();
        BuildActions();
        RenderSidebar();
        RenderList(keepScroll: true);
        if (_openHeader is { } h) _ = OpenHeader(h, _openThread);
        else ShowPlaceholder();
    }

    // ───────── sheets and menus over the message page ─────────

    async Task Freeze() { if (MessageShowing) await _view.Html.FreezeAsync(); }

    void ThawIfIdle()
    {
        if (!Sheets.IsOpen && !Menu.IsOpen && _drawer.Visibility != Visibility.Visible) _view.Html.Thaw();
    }

    async Task Popup(IReadOnlyList<MenuItemSpec> items, FrameworkElement? anchor, string? title = null)
    {
        await Freeze();
        ShowMenu(items, anchor, title);
    }

    public override async Task<bool> Confirm(string title, string message, string ok, bool danger = false)
    {
        await Freeze();
        return await Sheets.Confirm(title, message, ok, danger);
    }

    // ───────── accounts ─────────

    async Task StartAccounts()
    {
        foreach (var a in Cfg.Accounts.ToList())
        {
            var client = Service.For(a);
            client.InboxChanged -= OnInboxChanged;
            client.InboxChanged += OnInboxChanged;
            _ = StartAccount(a, client);
        }
        await Task.CompletedTask;
    }

    async Task StartAccount(MailAccount a, MailAccountClient client)
    {
        try
        {
            SetBusy(a.Id, true);
            await client.ListFolders();
            _errors.Remove(a.Id);
            await SyncFolder(a, "INBOX", false);
            client.StartWatching();
        }
        catch (Exception ex)
        {
            _errors[a.Id] = MailService.Friendly(ex);
            Log.Info($"Mail {a.Email}: {ex.Message}");
        }
        finally { SetBusy(a.Id, false); RenderSidebar(); RenderList(keepScroll: true); }
    }

    void OnInboxChanged(MailAccountClient c, MailPushChange what) => Dispatcher.BeginInvoke(async () =>
    {
        try { await NewMailArrived(c); }
        catch (Exception ex) { Log.Info("Mail new-mail check: " + ex.GetType().Name); }
    });

    static string InboxOf(MailAccount a) => Store.Folders(a.Id).FirstOrDefault(f => f.Role == FolderRole.Inbox)?.FullName ?? "INBOX";

    /// <summary>
    /// The 5-minute timer (3.19): inboxes without live push are checked (with notifications), pushed ones only as a
    /// safety net, and other folders being shown on a slow schedule.
    /// </summary>
    void TimerSync()
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var a in Cfg.Accounts.ToList())
        {
            var c = Service.For(a);
            if (MailPushPolicy.ShouldSyncOnTick(true, c.PushLive, Store.Cache(a.Id, InboxOf(a)).Synced, now)) _ = SafeNewMail(c);
        }
        foreach (var (a, folder) in FoldersOf(_box).ToList())
        {
            if (folder == InboxOf(a)) continue;
            if (MailPushPolicy.ShouldSyncOnTick(false, false, Store.Cache(a.Id, folder).Synced, now)) _ = SyncFolder(a, folder, false);
        }
    }

    async Task SafeNewMail(MailAccountClient c)
    {
        try { await NewMailArrived(c); }
        catch (Exception ex) { Log.Info("Mail new-mail check: " + ex.GetType().Name); }
    }

    /// <summary>Network back or resume from sleep: catch up now (push accounts also reconnect and report by themselves).</summary>
    void OnWoke() => Dispatcher.BeginInvoke(() =>
    {
        if (!IsLoaded) return;
        foreach (var a in Cfg.Accounts.ToList())
        {
            var c = Service.For(a);
            if (!c.PushLive) _ = SafeNewMail(c);
        }
        foreach (var (a, folder) in FoldersOf(_box).ToList()) if (folder != InboxOf(a)) _ = SyncFolder(a, folder, false);
    });

    async Task NewMailArrived(MailAccountClient c)
    {
        if (!IsLoaded) return;
        var inbox = InboxOf(c.Account);
        var key = c.Account.Id + "/" + inbox;
        // A change while this inbox syncs: sync once more afterwards (the running sync may have missed it).
        if (_syncing.Contains(key)) { _syncAgain.Add(key); return; }
        var before = Store.Cache(c.Account.Id, inbox).Headers.Select(h => h.Uid).ToHashSet();
        do
        {
            _syncAgain.Remove(key);
            await SyncFolder(c.Account, inbox, false);
        }
        while (_syncAgain.Contains(key) && IsLoaded);
        var fresh = Store.Cache(c.Account.Id, inbox).Headers.Where(h => !before.Contains(h.Uid) && !h.Seen).OrderByDescending(h => h.Date).ToList();
        if (fresh.Count > 0)
        {
            // Small new messages open instantly: fetched ahead off the UI thread (never on a metered connection or saver).
            var facts = PowerWatch.Facts;
            var ahead = fresh.ToList();
            _ = Task.Run(() => c.Prefetch(ahead, facts));
        }
        if (fresh.Count > 0 && Cfg.NotifyNewMail && !IsActive)
        {
            // In the background: a notification through the hub (banner, Notification Center, Windows when away).
            var (title, body) = Arctolite.Core.Notifications.NotificationPrivacy.Mail(fresh[0].Sender, fresh[0].Subject, fresh.Count,
                Arctolite.UI.Notifications.NotificationHub.Settings.MailShowContent);
            Arctolite.UI.Notifications.NotificationHub.PostSimple("mail", title, body, tag: "inbox-" + c.Account.Id, kind: "message", sensitive: true);
        }
        if (fresh.Count > 0 && Cfg.NotifyNewMail && IsVisible)
        {
            var first = fresh[0];
            Toast(fresh.Count == 1 ? $"New mail from {first.Sender}: {first.Subject}" : $"{fresh.Count} new messages", "Open", () => _ = OpenHeader(first, null));
            if (!IsActive) FlashTaskbar();
        }
    }

    void FlashTaskbar()
    {
        try
        {
            var info = new FLASHWINFO { cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<FLASHWINFO>(), hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle, dwFlags = 2 | 12, uCount = 3 };
            FlashWindowEx(ref info);
        }
        catch { }
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct FLASHWINFO { public uint cbSize; public IntPtr hwnd; public uint dwFlags; public uint uCount; public uint dwTimeout; }
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool FlashWindowEx(ref FLASHWINFO info);

    void SetBusy(string key, bool on)
    {
        if (on) _syncing.Add(key); else _syncing.Remove(key);
        Arctolite.Core.Power.Busy.Set(this, "mail sync", _syncing.Count > 0); // 3.19: no efficiency mode mid-sync
        SetSubtitle(_syncing.Count > 0 ? "Checking for mail…" : null);
    }

    async Task<int> SyncFolder(MailAccount a, string folder, bool userAsked)
    {
        var key = a.Id + "/" + folder;
        if (_syncing.Contains(key)) return 0;
        SetBusy(key, true);
        try
        {
            int n = await Service.For(a).Sync(folder);
            _errors.Remove(a.Id);
            return n;
        }
        catch (Exception ex)
        {
            _errors[a.Id] = MailService.Friendly(ex);
            if (userAsked) Toast($"{a.Email}: {_errors[a.Id]}");
            return 0;
        }
        finally { SetBusy(key, false); }
    }

    async Task SyncCurrent(bool userAsked)
    {
        if (Cfg.Accounts.Count == 0) { if (userAsked) await AddAccount(); return; }
        var jobs = new List<Task<int>>();
        foreach (var (a, folder) in FoldersOf(_box)) jobs.Add(SyncFolder(a, folder, userAsked));
        // Folder lists (unread counts) too, now and then.
        if (userAsked) foreach (var a in Cfg.Accounts) _ = RefreshFolders(a);
        var counts = await Task.WhenAll(jobs);
        RenderSidebar();
        if (userAsked && _errors.Count == 0) Toast(counts.Sum() switch { 0 => "No new mail", 1 => "1 new message", var n => $"{n} new messages" });
    }

    async Task RefreshFolders(MailAccount a)
    {
        try { await Service.For(a).ListFolders(); _errors.Remove(a.Id); }
        catch (Exception ex) { _errors[a.Id] = MailService.Friendly(ex); }
        RenderSidebar();
    }

    /// <summary>The account folders a mailbox is made of.</summary>
    IEnumerable<(MailAccount, string)> FoldersOf(Mailbox box)
    {
        switch (box.Kind)
        {
            case MailboxKind.Folder:
                if (Cfg.Accounts.FirstOrDefault(a => a.Id == box.AccountId) is { } acct && box.Folder is not null) yield return (acct, box.Folder);
                break;
            default:
                foreach (var a in Cfg.Accounts) yield return (a, Store.Folders(a.Id).FirstOrDefault(f => f.Role == FolderRole.Inbox)?.FullName ?? "INBOX");
                break;
        }
    }

    void OnStoreChanged() => Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
    {
        if (_storeRefreshQueued) return;
        _storeRefreshQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () =>
        {
            _storeRefreshQueued = false;
            RenderSidebar();
            if (_searchResults is null) RenderList(keepScroll: true);
        });
    });

    bool _storeRefreshQueued;

    // ───────── sidebar ─────────

    void RenderSidebar()
    {
        _folderHighlight.Target = null;
        _sideList.Children.Clear();
        int unreadAll = Cfg.Accounts.Sum(a => Store.Cache(a.Id, Store.Folders(a.Id).FirstOrDefault(f => f.Role == FolderRole.Inbox)?.FullName ?? "INBOX").Headers.Count(h => !h.Seen));
        var title = Text("Mailboxes", 13, sub: true, weight: FontWeights.SemiBold);
        title.Margin = new Thickness(12, 4, 0, 6);
        _sideList.Children.Add(title);
        _sideList.Children.Add(SideRow("", "All Inboxes", unreadAll, _box.Kind == MailboxKind.AllInboxes, () => SelectBox(new Mailbox(MailboxKind.AllInboxes))));
        _sideList.Children.Add(SideRow("", "Flagged", 0, _box.Kind == MailboxKind.Flagged, () => SelectBox(new Mailbox(MailboxKind.Flagged))));
        foreach (var a in Cfg.Accounts)
        {
            var head = new DockPanel { Margin = new Thickness(12, 18, 4, 4) };
            var dot = new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(5), Background = new SolidColorBrush(Theme.Parse(a.Color, Theme.Accent)), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            head.Children.Add(dot);
            var edit = IconButton(Glyph.Settings, "Account settings", () => _ = EditAccount(a), 34);
            DockPanel.SetDock(edit, Dock.Right);
            head.Children.Add(edit);
            head.Children.Add(Text(a.Name.Length > 0 ? a.Name : a.Email, 13, sub: true, weight: FontWeights.SemiBold));
            _sideList.Children.Add(head);
            if (_errors.TryGetValue(a.Id, out var err))
            {
                var e = Text(err, 12, sub: true, wrap: true);
                e.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x9F, 0x0A));
                e.Margin = new Thickness(12, 0, 8, 6);
                _sideList.Children.Add(e);
                var fix = new GlassButton(null, "Fix account…") { Margin = new Thickness(12, 0, 8, 8), MinHeight = 38, HorizontalAlignment = HorizontalAlignment.Left };
                fix.Click += () => _ = EditAccount(a);
                _sideList.Children.Add(fix);
            }
            var folders = Store.Folders(a.Id);
            if (folders.Count == 0) folders = new List<MailFolderInfo> { new() { FullName = "INBOX", Name = "Inbox", Role = FolderRole.Inbox } };
            foreach (var f in folders)
            {
                var cache = Store.Cache(a.Id, f.FullName);
                int unread = f.Role is FolderRole.Sent or FolderRole.Drafts or FolderRole.Trash or FolderRole.All ? 0 : cache.Synced is null ? f.Unread : Math.Max(cache.Unread, 0);
                var row = SideRow(FolderGlyph(f.Role), f.Name, unread, _box.Kind == MailboxKind.Folder && _box.AccountId == a.Id && _box.Folder == f.FullName,
                    () => SelectBox(new Mailbox(MailboxKind.Folder, a.Id, f.FullName)));
                row.Margin = new Thickness(Math.Min(3, f.Depth) * 14, 0, 0, 2);
                _sideList.Children.Add(row);
            }
        }
        var add = new GlassButton(Glyph.Add, "Add account") { Margin = new Thickness(4, 20, 4, 0), HorizontalAlignment = HorizontalAlignment.Left };
        add.Click += () => _ = AddAccount();
        _sideList.Children.Add(add);
    }

    static string FolderGlyph(FolderRole r) => r switch
    {
        FolderRole.Inbox => "", FolderRole.Sent => "", FolderRole.Drafts => "", FolderRole.Trash => Glyph.Delete,
        FolderRole.Junk => "", FolderRole.Archive => "", FolderRole.All => "", FolderRole.Flagged => "", _ => Glyph.Folder,
    };

    Border SideRow(string glyph, string text, int count, bool selected, Action click)
    {
        var g = new Grid { MinHeight = 44 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var icon = Ui.Icon(glyph, 16, selected ? P.AccentInk : P.AccentInk);
        icon.HorizontalAlignment = HorizontalAlignment.Left;
        g.Children.Add(icon);
        var name = Ui.Text(text, 15, P.Text, selected ? FontWeights.SemiBold : FontWeights.Normal);
        Grid.SetColumn(name, 1);
        g.Children.Add(name);
        if (count > 0)
        {
            var c = Ui.Text(count.ToString(), 13, P.SubText);
            Grid.SetColumn(c, 2);
            g.Children.Add(c);
        }
        var b = new Border { Child = g, CornerRadius = new CornerRadius(MailSelectionHighlight.Radius), Padding = new Thickness(8, 0, 10, 0), Margin = new Thickness(0, 0, 0, 2), Cursor = Cursors.Hand, Background = selected ? MailSelectionHighlight.Fill() : Brushes.Transparent, Focusable = true, FocusVisualStyle = null };
        if (selected) _folderHighlight.Target = b; // the one glow moves to the open mailbox
        AutomationProperties.SetName(b, count > 0 ? $"{text}, {count} unread" : text);
        b.MouseEnter += (_, e) => { if (!selected && !Ui.FromTouch(e)) b.Background = P.CardHover; };
        b.MouseLeave += (_, _) => { if (!selected) b.Background = Brushes.Transparent; };
        b.MouseLeftButtonUp += (_, e) => { e.Handled = true; click(); };
        b.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space) { e.Handled = true; click(); } };
        return b;
    }

    void SelectBox(Mailbox box)
    {
        _box = box;
        _search.Text = "";
        _searchResults = null;
        ToggleDrawer(false);
        CloseMessage();
        RenderSidebar();
        RenderList();
        _listScroll.ScrollToTop();
        var ages = FoldersOf(box).Select(x => Store.Cache(x.Item1.Id, x.Item2).Synced).ToList();
        if (ages.Any(t => t is null || (DateTimeOffset.UtcNow - t.Value).TotalMinutes > 1)) _ = SyncCurrent(false);
    }

    // ───────── message list ─────────

    string BoxName => _box.Kind switch
    {
        MailboxKind.AllInboxes => Cfg.Accounts.Count == 1 ? "Inbox" : "All Inboxes",
        MailboxKind.Flagged => "Flagged",
        _ => Store.Folders(_box.AccountId ?? "").FirstOrDefault(f => f.FullName == _box.Folder)?.Name ?? _box.Folder ?? "",
    };

    bool IsDraftsBox => _box.Kind == MailboxKind.Folder && Store.Folders(_box.AccountId ?? "").FirstOrDefault(f => f.FullName == _box.Folder)?.Role == FolderRole.Drafts;
    bool IsSentBox => _box.Kind == MailboxKind.Folder && Store.Folders(_box.AccountId ?? "").FirstOrDefault(f => f.FullName == _box.Folder)?.Role == FolderRole.Sent;

    List<MailHeader> CurrentHeaders()
    {
        if (_searchResults is not null) return _searchResults;
        IEnumerable<MailHeader> all = _box.Kind == MailboxKind.Flagged
            ? Cfg.Accounts.SelectMany(a => Store.Folders(a.Id).Where(f => f.Role is not (FolderRole.Trash or FolderRole.Junk or FolderRole.All)).SelectMany(f => Store.Cache(a.Id, f.FullName).Headers)).Where(h => h.Flagged)
            : FoldersOf(_box).SelectMany(x => Store.Cache(x.Item1.Id, x.Item2).Headers);
        var q = _search.Text.Trim();
        if (q.Length > 0)
            all = all.Where(h => q.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(w =>
                h.Subject.Contains(w, StringComparison.CurrentCultureIgnoreCase) || h.FromName.Contains(w, StringComparison.CurrentCultureIgnoreCase) ||
                h.FromAddress.Contains(w, StringComparison.OrdinalIgnoreCase) || h.To.Contains(w, StringComparison.CurrentCultureIgnoreCase) || h.Preview.Contains(w, StringComparison.CurrentCultureIgnoreCase)));
        return all.ToList();
    }

    void RenderList(bool keepScroll = false)
    {
        double offset = _listScroll.VerticalOffset;
        var headers = CurrentHeaders();
        _threads = Cfg.Threaded && !IsDraftsBox ? MailText.Thread(headers) : headers.OrderByDescending(h => h.Date).Select(h => { var t = new MailThread(); t.Messages.Add(h); return t; }).ToList();
        _shown = 0;
        _highlight.Target = null;
        _rows.Children.Clear();
        _rowByKey.Clear();
        _listTitle.Text = _searchResults is not null ? "Search results" : BoxName;
        int unread = headers.Count(h => !h.Seen);
        _listSub.Text = _searchResults is not null ? $"{headers.Count} found on the server" : unread > 0 ? $"{unread} unread" : headers.Count > 0 ? "" : "";
        if (_threads.Count == 0) { ShowEmpty(); return; }
        _empty.Visibility = Visibility.Collapsed;
        _listScroll.Visibility = Visibility.Visible;
        AppendMore(keepScroll ? Math.Max(80, (int)(offset / 90) + 30) : 80);
        if (keepScroll && offset > 0) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => _listScroll.ScrollToVerticalOffset(offset));
    }

    void ShowEmpty()
    {
        _listScroll.Visibility = Visibility.Collapsed;
        _empty.Visibility = Visibility.Visible;
        var s = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(24), MaxWidth = 380 };
        void Line(string glyph, string title, string sub)
        {
            var i = Ui.Icon(glyph, 40, P.SubText);
            i.Margin = new Thickness(0, 0, 0, 12);
            s.Children.Add(i);
            var t = Text(title, 20, weight: FontWeights.SemiBold);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            s.Children.Add(t);
            var d = Text(sub, 14, sub: true, wrap: true);
            d.TextAlignment = TextAlignment.Center;
            d.Margin = new Thickness(0, 6, 0, 14);
            s.Children.Add(d);
        }
        if (Cfg.Accounts.Count == 0)
        {
            Line("", "Add your mail", "Gmail, Outlook.com, Yahoo, iCloud or any account with IMAP.");
            var b = new GlassButton(Glyph.Add, "Add account", accent: true) { HorizontalAlignment = HorizontalAlignment.Center };
            b.Click += () => _ = AddAccount();
            s.Children.Add(b);
        }
        else if (_search.Text.Length > 0)
        {
            Line(Glyph.Search, "No matches here", "Press Enter to search the server too.");
        }
        else if (_syncing.Count > 0) Line(Glyph.Refresh, "Checking for mail…", "");
        else Line("", _box.Kind == MailboxKind.Flagged ? "No flagged mail" : "No mail", _box.Kind == MailboxKind.Flagged ? "Flag a message (swipe or the flag button) to keep it here." : "Pull down or press F5 to check again.");
        _empty.Child = s;
    }

    bool AppendMore(int count)
    {
        if (_shown >= _threads.Count) return false;
        int end = Math.Min(_threads.Count, _shown + count);
        for (int i = _shown; i < end; i++)
        {
            var row = new MailRow(this, _threads[i], showAccount: _box.Kind != MailboxKind.Folder && Cfg.Accounts.Count > 1, showTo: IsSentBox);
            _rowByKey[_threads[i].Latest.Key] = row;
            if (_openThread is not null && _threads[i].Messages.Any(m => _openThread.Messages.Contains(m))) row.SetSelected(true);
            _rows.Children.Add(row.Element);
        }
        _shown = end;
        return true;
    }

    bool _loadingOlder;

    async Task LoadOlder()
    {
        if (_loadingOlder || _searchResults is not null || _box.Kind != MailboxKind.Folder || _search.Text.Length > 0) return;
        if (FoldersOf(_box).FirstOrDefault() is not (MailAccount a, string folder)) return;
        var cache = Store.Cache(a.Id, folder);
        if (cache.Headers.Count >= cache.ServerCount) return;
        _loadingOlder = true;
        try { await Service.For(a).LoadOlder(folder, 100); }
        catch (Exception ex) { Toast(MailService.Friendly(ex)); }
        finally { _loadingOlder = false; }
    }

    async Task ServerSearch()
    {
        var q = _search.Text.Trim();
        if (q.Length < 2) return;
        SetSubtitle("Searching the server…");
        try
        {
            var tasks = FoldersOf(_box.Kind == MailboxKind.Flagged ? new Mailbox(MailboxKind.AllInboxes) : _box).Select(x => Service.For(x.Item1).Search(x.Item2, q)).ToList();
            var results = await Task.WhenAll(tasks);
            _searchResults = results.SelectMany(r => r).OrderByDescending(h => h.Date).ToList();
            RenderList();
        }
        catch (Exception ex) { Toast("Search didn't work: " + MailService.Friendly(ex)); }
        finally { SetSubtitle(null); }
    }

    // ───────── actions on messages ─────────

    MailAccount? AccountOf(MailHeader h) => Cfg.Accounts.FirstOrDefault(a => a.Id == h.AccountId);

    internal async Task Act(SwipeAction action, MailThread t)
    {
        switch (action)
        {
            case SwipeAction.ToggleRead: await SetFlag(t.Messages, MessageFlags.Seen, t.AnyUnread); break;
            case SwipeAction.ToggleFlag: await SetFlag(new[] { t.Latest }, MessageFlags.Flagged, !t.AnyFlagged); break;
            case SwipeAction.Archive: await Archive(t.Messages); break;
            case SwipeAction.Trash: await Trash(t.Messages); break;
        }
    }

    internal async Task SetFlag(IReadOnlyList<MailHeader> headers, MessageFlags flag, bool on)
    {
        var changed = headers.Where(h => (flag == MessageFlags.Seen ? h.Seen : h.Flagged) != on).ToList();
        if (changed.Count == 0) return;
        foreach (var h in changed) { if (flag == MessageFlags.Seen) h.Seen = on; else h.Flagged = on; }
        RefreshRows(changed);
        foreach (var group in changed.GroupBy(h => h.AccountId))
        {
            if (Cfg.Accounts.FirstOrDefault(a => a.Id == group.Key) is not { } acct) continue;
            try { await Service.For(acct).SetFlags(group.ToList(), flag, on); }
            catch (Exception ex)
            {
                foreach (var h in group) { if (flag == MessageFlags.Seen) h.Seen = !on; else h.Flagged = !on; }
                RefreshRows(group.ToList());
                Toast("Couldn't change it on the server: " + MailService.Friendly(ex));
            }
        }
        RenderSidebar();
    }

    void RefreshRows(IEnumerable<MailHeader> headers)
    {
        var keys = headers.Select(h => h.Key).ToHashSet();
        foreach (var row in _rowByKey.Values) if (row.Thread.Messages.Any(m => keys.Contains(m.Key))) row.Update();
        if (_openHeader is not null && keys.Contains(_openHeader.Key)) BuildMessageTools();
    }

    void RemoveRows(IReadOnlyList<MailHeader> gone)
    {
        var keys = gone.Select(h => h.Key).ToHashSet();
        foreach (var (k, row) in _rowByKey.ToList())
            if (row.Thread.Messages.All(m => keys.Contains(m.Key))) { _rows.Children.Remove(row.Element); _rowByKey.Remove(k); }
        _searchResults?.RemoveAll(h => keys.Contains(h.Key));
        if (_openHeader is not null && keys.Contains(_openHeader.Key)) OpenNextAfter(gone);
    }

    void OpenNextAfter(IReadOnlyList<MailHeader> gone)
    {
        var keys = gone.Select(h => h.Key).ToHashSet();
        int i = _threads.FindIndex(t => t.Messages.Any(m => keys.Contains(m.Key)));
        var next = _threads.Skip(i + 1).FirstOrDefault(t => !t.Messages.All(m => keys.Contains(m.Key)));
        if (next is not null && !_narrow) _ = OpenThread(next);
        else CloseMessage();
    }

    async Task Archive(IReadOnlyList<MailHeader> headers)
    {
        foreach (var group in headers.GroupBy(h => h.AccountId).ToList())
        {
            if (AccountOf(group.First()) is not { } acct) continue;
            var target = Store.Folders(acct.Id).FirstOrDefault(f => f.Role == FolderRole.Archive) ?? Store.Folders(acct.Id).FirstOrDefault(f => f.Role == FolderRole.All);
            if (target is null) { Toast($"{acct.Email} has no Archive folder. Use Move to pick one."); continue; }
            var list = group.Where(h => h.Folder != target.FullName).ToList();
            if (list.Count == 0) continue;
            RemoveRows(list);
            try { await Service.For(acct).Move(list, target.FullName); Toast(list.Count == 1 ? "Archived" : $"Archived {list.Count} messages"); }
            catch (Exception ex) { Toast("Couldn't archive: " + MailService.Friendly(ex)); RenderList(true); }
        }
        RenderSidebar();
    }

    async Task Trash(IReadOnlyList<MailHeader> headers)
    {
        if (Cfg.ConfirmDelete && !await Confirm("Delete?", headers.Count == 1 ? "This message moves to the Trash." : $"{headers.Count} messages move to the Trash.", "Delete", danger: true)) return;
        foreach (var group in headers.GroupBy(h => h.AccountId).ToList())
        {
            if (AccountOf(group.First()) is not { } acct) continue;
            var trash = Store.Folders(acct.Id).FirstOrDefault(f => f.Role == FolderRole.Trash);
            var list = group.ToList();
            bool forever = trash is null || list.All(h => h.Folder == trash.FullName);
            if (forever && !await Confirm("Delete for good?", trash is null ? "This account has no Trash folder, so the message can't be recovered." : "Messages deleted from the Trash can't be recovered.", "Delete", danger: true)) continue;
            RemoveRows(list);
            try
            {
                if (forever) await Service.For(acct).DeleteForever(list);
                else await Service.For(acct).Move(list.Where(h => h.Folder != trash!.FullName).ToList(), trash!.FullName);
                Toast(forever ? "Deleted" : list.Count == 1 ? "Moved to Trash" : $"Moved {list.Count} messages to Trash");
            }
            catch (Exception ex) { Toast("Couldn't delete: " + MailService.Friendly(ex)); RenderList(true); }
        }
        RenderSidebar();
    }

    async Task MoveTo(IReadOnlyList<MailHeader> headers)
    {
        var acct = AccountOf(headers[0]);
        if (acct is null) return;
        var folders = Store.Folders(acct.Id).Where(f => f.FullName != headers[0].Folder).ToList();
        await Freeze();
        int i = await Sheets.Pick("Move to…", folders.Select(f => (FolderGlyph(f.Role), new string(' ', Math.Min(3, f.Depth) * 2) + f.Name)).ToList());
        if (i < 0) return;
        var list = headers.Where(h => h.AccountId == acct.Id).ToList();
        RemoveRows(list);
        try { await Service.For(acct).Move(list, folders[i].FullName); Toast("Moved to " + folders[i].Name); }
        catch (Exception ex) { Toast("Couldn't move: " + MailService.Friendly(ex)); RenderList(true); }
        RenderSidebar();
    }

    internal async void RowMenu(MailThread t, FrameworkElement anchor)
    {
        var h = t.Latest;
        await Popup(new List<MenuItemSpec>
        {
            new(t.AnyUnread ? "" : "", t.AnyUnread ? "Mark as read" : "Mark as unread", () => _ = SetFlag(t.Messages, MessageFlags.Seen, t.AnyUnread), Hint: "Ctrl+U"),
            new("", t.AnyFlagged ? "Remove flag" : "Flag", () => _ = SetFlag(new[] { h }, MessageFlags.Flagged, !t.AnyFlagged)),
            new("", "Reply", () => _ = ReplyTo(h, ComposeMode.Reply)),
            new("", "Reply all", () => _ = ReplyTo(h, ComposeMode.ReplyAll)),
            new("", "Forward", () => _ = ReplyTo(h, ComposeMode.Forward)),
            new("-", "-", null),
            new("", "Archive", () => _ = Archive(t.Messages), Hint: "E"),
            new("", "Move to…", () => _ = MoveTo(t.Messages)),
            new(Glyph.Delete, "Delete", () => _ = Trash(t.Messages), Danger: true, Hint: "Delete"),
        }, anchor, h.Subject);
    }

    // ───────── reading ─────────

    internal Task OpenThread(MailThread t)
    {
        // Open the newest message of the conversation (or the first unread one).
        var h = t.Messages.FirstOrDefault(m => !m.Seen) ?? t.Latest;
        return OpenHeader(h, t);
    }

    /// <summary>A message found by the launcher's search: its folder, then the message (from the local cache).</summary>
    internal void ShowMessage(string accountId, string folder, uint uid)
    {
        if (Cfg.Accounts.All(a => a.Id != accountId)) return;
        var cache = Store.Cache(accountId, folder);
        MailHeader? h;
        lock (cache) h = cache.Headers.FirstOrDefault(x => x.Uid == uid);
        SelectBox(new Mailbox(MailboxKind.Folder, accountId, folder));
        if (h is not null) _ = OpenHeader(h, null);
        else Toast("That message is no longer in this folder.");
    }

    async Task OpenHeader(MailHeader h, MailThread? thread)
    {
        if (IsDraftsBox && thread?.Messages.Count == 1 && AccountOf(h) is { } da)
        {
            // Drafts open in the editor.
            try
            {
                var draft = await Service.For(da).GetMessage(h);
                ComposeWindow.Open(ComposeMode.Draft, draft, h, this, da);
            }
            catch (Exception ex) { Toast("Couldn't open the draft: " + MailService.Friendly(ex)); }
            return;
        }
        int gen = ++_openGen;
        _openHeader = h;
        _openThread = thread ?? _threads.FirstOrDefault(t => t.Messages.Contains(h));
        foreach (var row in _rowByKey.Values) row.SetSelected(_openThread is not null && row.Thread == _openThread);
        UpdateColumns();
        BuildMessageTools();
        // Edge's page would cover the placeholder: hide it until the new message is ready.
        _view.Visibility = Visibility.Collapsed;
        _msgPlaceholder.Visibility = Visibility.Visible;
        _msgPlaceholder.Child = Center(Text("Loading…", 15, sub: true));
        var acct = AccountOf(h);
        if (acct is null) return;
        try
        {
            var msg = await Service.For(acct).GetMessage(h);
            if (gen != _openGen) return;
            _msgPlaceholder.Visibility = Visibility.Collapsed;
            _view.Visibility = Visibility.Visible;
            if (Sheets.IsOpen || Menu.IsOpen) await _view.Html.FreezeAsync();
            await _view.Show(msg, h, _openThread?.Messages.Count > 1 ? _openThread.Messages : null);
            foreach (var m in msg.From.Mailboxes) Store.Addresses.Seen(m.Name, m.Address, msg.Date);
            if (!h.Seen) await SetFlag(new[] { h }, MessageFlags.Seen, true);
        }
        catch (Exception ex)
        {
            if (gen != _openGen) return;
            _msgPlaceholder.Child = Center(Text("Couldn't open this message: " + MailService.Friendly(ex), 15, sub: true, wrap: true));
        }
    }

    static FrameworkElement Center(TextBlock t)
    {
        t.HorizontalAlignment = HorizontalAlignment.Center;
        t.VerticalAlignment = VerticalAlignment.Center;
        t.TextAlignment = TextAlignment.Center;
        t.Margin = new Thickness(30);
        return t;
    }

    void ShowPlaceholder()
    {
        _view.Visibility = Visibility.Collapsed;
        _msgPlaceholder.Visibility = Visibility.Visible;
        var s = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        var i = Ui.Icon("", 48, P.Line);
        s.Children.Add(i);
        var t = Text("No message selected", 17, sub: true);
        t.Margin = new Thickness(0, 12, 0, 0);
        s.Children.Add(t);
        _msgPlaceholder.Child = s;
        _msgTools.Children.Clear();
    }

    void CloseMessage()
    {
        _openGen++;
        _openHeader = null;
        _openThread = null;
        _view.Clear();
        foreach (var row in _rowByKey.Values) row.SetSelected(false);
        ShowPlaceholder();
        UpdateColumns();
    }

    void BuildMessageTools()
    {
        _msgTools.Children.Clear();
        var h = _openHeader;
        if (h is null) return;
        GlassButton B(string glyph, string name, Action act) { var b = IconButton(glyph, name, act, 44); b.Margin = new Thickness(0, 0, 4, 0); _msgTools.Children.Add(b); return b; }
        B("", "Reply (Ctrl+R)", () => _ = ReplyTo(h, ComposeMode.Reply));
        B("", "Reply all (Ctrl+Shift+R)", () => _ = ReplyTo(h, ComposeMode.ReplyAll));
        B("", "Forward (Ctrl+Shift+F)", () => _ = ReplyTo(h, ComposeMode.Forward));
        var flag = B("", h.Flagged ? "Remove flag" : "Flag", () => _ = SetFlag(new[] { h }, MessageFlags.Flagged, !h.Flagged));
        if (h.Flagged) flag.SetForeground(new SolidColorBrush(Color.FromRgb(0xFF, 0x9F, 0x0A)));
        B(h.Seen ? "" : "", h.Seen ? "Mark as unread (Ctrl+U)" : "Mark as read", () => _ = SetFlag(new[] { h }, MessageFlags.Seen, !h.Seen));
        B("", "Archive (E)", () => _ = Archive(new[] { h }));
        B("", "Move to…", () => _ = MoveTo(new[] { h }));
        B(Glyph.Delete, "Delete (Del)", () => _ = Trash(new[] { h }));
        GlassButton? more = null;
        more = B(Glyph.More, "More", () => _ = Popup(new List<MenuItemSpec>
        {
            new(Glyph.Smart, "Summarise this email", () => AskAIAboutMessage(h, "Summarise this email in a few sentences, and list anything I need to do."), _view.Message is not null && Arctolite.UI.Apps.AI.Suite.SuiteLink.Available),
            new(Glyph.Smart, "Draft a reply with Arctolite AI", () => AskAIAboutMessage(h, "Draft a short, friendly reply to this email. Write only the reply."), _view.Message is not null && Arctolite.UI.Apps.AI.Suite.SuiteLink.Available),
            new("-", "-", null),
            new("", "Print…", () => _view.Html.Print()),
            new("", "Save all attachments…", () => _ = _view.SaveAll(), _view.Message?.Attachments.Any() == true),
            new("", "Save as .eml file…", () => _ = SaveEml()),
            new(Glyph.Picture, "Load images", () => { _view.Html.AllowRemote = true; _view.Html.Reload(); }),
            new("\uE790", _view.ShowingDark ? "Show original colours" : "Show dark colours", () => _view.ToggleColours(), _view.CanToggleColours),
            new("", "Bigger text", () => _view.Html.ZoomBy(1.15), Hint: "Ctrl+wheel"),
            new("", "Smaller text", () => _view.Html.ZoomBy(1 / 1.15)),
        }, more));
    }

    /// <summary>Sends the open message (who, subject, text) to Arctolite AI with an instruction. Nothing leaves this PC.</summary>
    void AskAIAboutMessage(MailHeader h, string instruction)
    {
        if (_view.Message is not { } m) return;
        var body = ComposeWindow.OriginalText(m);
        if (body.Length > 20_000) body = body[..20_000] + "…";
        var text = $"From: {h.Sender}" + (h.FromAddress.Length > 0 && h.FromName.Length > 0 ? $" <{h.FromAddress}>" : "") + $"\nDate: {h.Date.LocalDateTime:f}\nSubject: {h.Subject}\n\n{body}";
        Arctolite.UI.Apps.AI.Suite.SuiteLink.AskAboutText(text, instruction);
    }

    async Task SaveEml()
    {
        var m = _view.Message;
        if (m is null) return;
        var dlg = new Arctolite.UI.ArctolitePicker.SaveFileDialog { Filter = "E-mail message (*.eml)|*.eml", FileName = MessageView.FileName(new MessagePart { Message = m }) };
        if (dlg.ShowDialog(this) != true) return;
        try { await m.WriteToAsync(dlg.FileName); Toast("Saved"); }
        catch (Exception ex) { Toast("Couldn't save: " + ex.Message); }
    }

    async Task ReplyTo(MailHeader h, ComposeMode mode)
    {
        var acct = AccountOf(h);
        if (acct is null) return;
        try
        {
            var msg = _openHeader?.Key == h.Key && _view.Message is { } shown ? shown : await Service.For(acct).GetMessage(h);
            var w = ComposeWindow.Open(mode, msg, h, this, acct);
            if (w is not null) w.Sent += _ => { Toast("Sent"); RefreshRows(new[] { h }); };
        }
        catch (Exception ex) { Toast("Couldn't open the message: " + MailService.Friendly(ex)); }
    }

    void Compose(ComposeMode mode)
    {
        var acct = _box.AccountId is { } id ? Cfg.Accounts.FirstOrDefault(a => a.Id == id) : null;
        var w = ComposeWindow.Open(mode, null, null, this, acct);
        if (w is not null) w.Sent += _ => Toast("Sent");
    }

    // ───────── keyboard ─────────

    void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Handled || Sheets.IsOpen || Menu.IsOpen) return;
        var mods = Keyboard.Modifiers;
        bool typing = Keyboard.FocusedElement is TextBox or PasswordBox;
        var h = _openHeader;
        if (mods == ModifierKeys.Control)
        {
            switch (e.Key)
            {
                case Key.N: Compose(ComposeMode.New); e.Handled = true; return;
                case Key.F: _search.Box.Focus(); _search.Box.SelectAll(); e.Handled = true; return;
                case Key.R when h is not null: _ = ReplyTo(h, ComposeMode.Reply); e.Handled = true; return;
                case Key.U when h is not null: _ = SetFlag(new[] { h }, MessageFlags.Seen, !h.Seen); e.Handled = true; return;
                case Key.P when h is not null: _view.Html.Print(); e.Handled = true; return;
            }
        }
        if (mods == (ModifierKeys.Control | ModifierKeys.Shift) && h is not null)
        {
            if (e.Key == Key.R) { _ = ReplyTo(h, ComposeMode.ReplyAll); e.Handled = true; return; }
            if (e.Key == Key.F) { _ = ReplyTo(h, ComposeMode.Forward); e.Handled = true; return; }
        }
        if (e.Key == Key.F5) { _ = SyncCurrent(true); e.Handled = true; return; }
        if (typing || mods != ModifierKeys.None) return;
        switch (e.Key)
        {
            case Key.Escape when h is not null: CloseMessage(); e.Handled = true; break;
            case Key.Down or Key.J: Step(1); e.Handled = true; break;
            case Key.Up or Key.K: Step(-1); e.Handled = true; break;
            case Key.Delete when h is not null: _ = Trash(new[] { h }); e.Handled = true; break;
            case Key.E when h is not null: _ = Archive(new[] { h }); e.Handled = true; break;
            case Key.S when h is not null: _ = SetFlag(new[] { h }, MessageFlags.Flagged, !h.Flagged); e.Handled = true; break;
        }
    }

    void Step(int dir)
    {
        if (_threads.Count == 0) return;
        var key = _openHeader?.Key;
        int i = key is null ? -1 : _threads.FindIndex(t => t.Messages.Any(m => m.Key == key));
        int j = Math.Clamp(i + dir, 0, _threads.Count - 1);
        if (i == j && i >= 0) return;
        if (j >= _shown) AppendMore(j - _shown + 40);
        _ = OpenThread(_threads[j]);
        if (_rowByKey.TryGetValue(_threads[j].Latest.Key, out var row)) row.Element.BringIntoView();
    }

    // ───────── menus, settings, accounts ─────────

    async Task MoreMenu(FrameworkElement? anchor)
    {
        await Popup(new List<MenuItemSpec>
        {
            new("", "New message", () => Compose(ComposeMode.New), Cfg.Accounts.Count > 0, Hint: "Ctrl+N"),
            new(Glyph.Add, "Add account…", () => _ = AddAccount()),
            new(Cfg.Threaded ? "" : "", Cfg.Threaded ? "Show messages one by one" : "Group into conversations", () => { Cfg.Threaded = !Cfg.Threaded; Store.SaveSettings(); RenderList(); }),
            new("-", "-", null),
            new(Glyph.Settings, "Settings…", () => _ = SettingsSheet()),
        }, anchor);
    }

    async Task SettingsSheet()
    {
        await Freeze();
        bool changed = false, darkChanged = false;
        await Sheets.Show<bool?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("Mail settings"));
            void Label(string t) { var l = Ui.Text(t, 13, Theme.SubText, FontWeights.SemiBold); l.Margin = new Thickness(0, 14, 0, 4); s.Children.Add(l); }
            void Note(string t) { var l = Ui.Text(t, 12, Theme.SubText, wrap: true); l.Margin = new Thickness(0, 2, 0, 4); s.Children.Add(l); }
            void Toggle(string title, string? detail, bool on, Action<bool> set)
            {
                var g = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
                var sw = new ToggleSwitch(on);
                sw.Toggled += v => { set(v); changed = true; };
                AutomationProperties.SetName(sw, title);
                DockPanel.SetDock(sw, Dock.Right);
                g.Children.Add(sw);
                var st = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
                st.Children.Add(Ui.Text(title, 15, Theme.Text));
                if (detail is not null) st.Children.Add(Ui.Text(detail, 12, Theme.SubText, wrap: true));
                g.Children.Add(st);
                s.Children.Add(g);
            }
            var swipeNames = new[] { "Nothing", "Read / unread", "Flag", "Archive", "Trash" };
            Label("ACCOUNTS");
            foreach (var a in Cfg.Accounts)
            {
                var b = new GlassButton("", a.Name.Length > 0 && a.Name != a.Email ? $"{a.Name}  ·  {a.Email}" : a.Email) { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignmentLeft = true, Margin = new Thickness(0, 0, 0, 6) };
                b.Click += () => { done(null); _ = EditAccount(a); };
                s.Children.Add(b);
            }
            var add = new GlassButton(Glyph.Add, "Add account") { HorizontalAlignment = HorizontalAlignment.Left };
            add.Click += () => { done(null); _ = AddAccount(); };
            s.Children.Add(add);
            Label("LOOK");
            var look = new LookChooser(MailApp.ParseLook(Cfg.Look));
            look.Chosen += l => { Cfg.Look = l.ToString(); changed = true; SetLook(l); };
            s.Children.Add(look);
            Label("DARK EMAIL BACKGROUNDS");
            var darkBodies = new ChoiceChips(new[] { "Automatic (follow theme)", "Always original" }, (int)MailDarkMode.Sanitize(Cfg.DarkBodies));
            darkBodies.SelectionChanged += i => { Cfg.DarkBodies = (MailDarkBodies)i; changed = true; darkChanged = true; };
            AutomationProperties.SetName(darkBodies, "Dark email backgrounds");
            s.Children.Add(darkBodies);
            Note("Automatic: in the Dark and OLED black looks, emails are shown on the theme's background with light text (pictures keep their colours). Always original: emails keep the sender's colours. Each email also has an Original colours / Dark colours button.");
            Label("SWIPE RIGHT");
            var right = new ChoiceChips(swipeNames, (int)Cfg.SwipeRight);
            right.SelectionChanged += i => { Cfg.SwipeRight = (SwipeAction)i; changed = true; };
            s.Children.Add(right);
            Label("SWIPE LEFT");
            var left = new ChoiceChips(swipeNames, (int)Cfg.SwipeLeft);
            left.SelectionChanged += i => { Cfg.SwipeLeft = (SwipeAction)i; changed = true; };
            s.Children.Add(left);
            Label("LIST");
            Toggle("Group into conversations", "Replies are shown together with the message they answer.", Cfg.Threaded, v => Cfg.Threaded = v);
            var lines = new ChoiceChips(new[] { "No preview", "1 line", "2 lines", "3 lines" }, Math.Clamp(Cfg.PreviewLines, 0, 3));
            lines.SelectionChanged += i => { Cfg.PreviewLines = i; changed = true; };
            s.Children.Add(lines);
            Label("SELECTED EMAIL AND MAILBOX HIGHLIGHT");
            var hl = new ChoiceChips(MailHighlightLogic.Choices.Select(c => c.Name).ToList(), MailHighlightLogic.IndexOf(Cfg.SelectedHighlight));
            hl.SelectionChanged += i => { Cfg.SelectedHighlight = MailHighlightLogic.At(i); changed = true; RefreshHighlight(); };
            AutomationProperties.SetName(hl, "Selected email and mailbox highlight");
            s.Children.Add(hl);
            Note("Glow: the AI island's accent glow round the open message and the open mailbox (it follows Settings › Appearance › Accent glow and Reduce motion; with the glow off, only the soft fill shows). Accent or White: an outline. None: only the soft fill.");
            var colourRow = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
            var swatch = new Border { Width = 40, Height = 40, CornerRadius = new CornerRadius(20), BorderThickness = new Thickness(1), BorderBrush = Theme.GlassStroke, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
            void PaintSwatch() => swatch.Background = new SolidColorBrush(Theme.Parse(Cfg.HighlightCustomColor, Theme.Accent));
            PaintSwatch();
            colourRow.Children.Add(swatch);
            var pickColour = new GlassButton(Glyph.Edit, "Pick a colour…", glyphSize: 15) { MinHeight = Math.Max(44, Theme.MinTarget), HorizontalAlignment = HorizontalAlignment.Left };
            colourRow.Children.Add(pickColour);
            var colourChips = new ChoiceChips(new[] { "Accent", "Custom colour" }, (int)Cfg.HighlightColor);
            AutomationProperties.SetName(colourChips, "Highlight colour");
            colourRow.Visibility = Cfg.HighlightColor == MailHighlightColor.Custom ? Visibility.Visible : Visibility.Collapsed;
            async Task PickColour()
            {
                var hex = await ColorPickerSheet.Show(Sheets, Cfg.HighlightCustomColor, "Highlight colour", Cfg.RecentColors);
                if (hex is null) { colourChips.Select((int)Cfg.HighlightColor, false); colourRow.Visibility = Cfg.HighlightColor == MailHighlightColor.Custom ? Visibility.Visible : Visibility.Collapsed; return; }
                Cfg.RecentColors = Arctolite.Core.Tints.ColorMath.AddRecent(Cfg.RecentColors, hex);
                Cfg.HighlightCustomColor = hex;
                Cfg.HighlightColor = MailHighlightColor.Custom;
                changed = true;
                PaintSwatch();
                colourRow.Visibility = Visibility.Visible;
                RefreshHighlight();
            }
            colourChips.SelectionChanged += i =>
            {
                if (i == 1 && !Arctolite.Core.Tints.ColorMath.TryParseHex(Cfg.HighlightCustomColor, out _)) { _ = PickColour(); return; }
                Cfg.HighlightColor = (MailHighlightColor)i;
                changed = true;
                colourRow.Visibility = i == 1 ? Visibility.Visible : Visibility.Collapsed;
                RefreshHighlight();
            };
            pickColour.Click += () => _ = PickColour();
            s.Children.Add(colourChips);
            s.Children.Add(colourRow);
            Label("PRIVACY AND SAFETY");
            Toggle("Load pictures from the internet", "Off: pictures are blocked until you tap Load images (senders use them to see when you open mail).", Cfg.LoadRemoteImages, v => Cfg.LoadRemoteImages = v);
            Toggle("Ask before deleting", null, Cfg.ConfirmDelete, v => Cfg.ConfirmDelete = v);
            Label("NOTIFICATIONS AND WRITING");
            Toggle("Show new mail while Mail is open", "A notice when new mail arrives (the inbox is watched live).", Cfg.NotifyNewMail, v => Cfg.NotifyNewMail = v);
            Toggle("Write in plain text", "Off: bold, italic, lists and links.", Cfg.PlainTextCompose, v => Cfg.PlainTextCompose = v);
            Label("STORAGE");
            int[] sizes = { 200, 500, 1000, 2000 };
            var cache = new ChoiceChips(new[] { "200", "500", "1,000", "2,000" }, Math.Max(0, Array.IndexOf(sizes, Cfg.CachePerFolder)));
            cache.SelectionChanged += i => { Cfg.CachePerFolder = sizes[i]; changed = true; };
            s.Children.Add(cache);
            Note("Recent messages kept on this PC per folder (older ones download as you scroll). Opened messages are kept up to about 400 MB in all.");
            Label("SIGN IN WITH GOOGLE OR MICROSOFT (OPTIONAL)");
            Note("App passwords work with every provider. To sign in with your Google or Microsoft account instead, Arctolite Mail needs an OAuth client id that you create (Google Cloud console: OAuth client of type “Desktop app”, Gmail API scope; Microsoft Entra: app registration with the “Mobile and desktop” redirect http://localhost and IMAP.AccessAsUser.All + SMTP.Send). Without one, use app passwords.");
            var gid = new GlassTextBox("Google client id", Cfg.GoogleClientId, 14) { Margin = new Thickness(0, 6, 0, 0) };
            var gsec = new GlassTextBox("Google client secret (from the same page)", Cfg.GoogleClientSecret, 14) { Margin = new Thickness(0, 6, 0, 0) };
            var mid = new GlassTextBox("Microsoft application (client) id", Cfg.MicrosoftClientId, 14) { Margin = new Thickness(0, 6, 0, 0) };
            s.Children.Add(gid);
            s.Children.Add(gsec);
            s.Children.Add(mid);
            var close = new GlassButton(null, "Done", accent: true);
            close.Click += () =>
            {
                if (gid.Text.Trim() != Cfg.GoogleClientId || gsec.Text.Trim() != Cfg.GoogleClientSecret || mid.Text.Trim() != Cfg.MicrosoftClientId) changed = true;
                Cfg.GoogleClientId = gid.Text.Trim();
                Cfg.GoogleClientSecret = gsec.Text.Trim();
                Cfg.MicrosoftClientId = mid.Text.Trim();
                done(true);
            };
            s.Children.Add(SheetHost.Buttons(close));
            return new ScrollViewer { Content = s, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly };
        }, 640);
        if (darkChanged && MessageShowing) _ = _view.Rerender();
        if (!changed) return;
        Store.SaveSettings();
        RenderList(keepScroll: true);
    }

    /// <summary>The highlight setting or colour changed: the glow's colours and the selected row's fill follow at once.</summary>
    void RefreshHighlight()
    {
        _highlight.ApplySettings();
        _folderHighlight.ApplySettings();
        foreach (var row in _rowByKey.Values) row.RefreshSelection();
        RenderSidebar(); // the open mailbox's fill
    }

    /// <summary>The add-account sheet: pick a provider, enter the address and an app password (or sign in), and it's checked before it's saved.</summary>
    async Task AddAccount() => await AccountSheet(null);

    async Task EditAccount(MailAccount a) => await AccountSheet(a);

    async Task AccountSheet(MailAccount? existing)
    {
        await Freeze();
        var result = await Sheets.Show<MailAccount?>(done => AccountForm(existing, done), 640, dismissable: true);
        if (result is null) return;
        if (existing is null)
        {
            Cfg.Accounts.Add(result);
            Store.SaveSettings();
            Toast($"Added {result.Email}");
        }
        else
        {
            int i = Cfg.Accounts.FindIndex(x => x.Id == existing.Id);
            if (i >= 0) Cfg.Accounts[i] = result;
            Store.SaveSettings();
            Service.Forget(result.Id);
        }
        _errors.Remove(result.Id);
        RenderSidebar();
        var client = Service.For(result);
        client.InboxChanged -= OnInboxChanged;
        client.InboxChanged += OnInboxChanged;
        _ = StartAccount(result, client);
    }

    FrameworkElement AccountForm(MailAccount? existing, Action<MailAccount?> done)
    {
        var a = existing is null ? new MailAccount() : Clone(existing);
        var s = new StackPanel();
        s.Children.Add(SheetHost.Header(existing is null ? "Add account" : "Account", existing is null ? "Choose your provider. Your password is checked with the server and kept encrypted by Windows on this PC." : a.Email));
        var providers = MailProviders.All;
        var chips = new ChoiceChips(providers.Select(p => p.Name).ToList(), Math.Max(0, providers.ToList().FindIndex(p => p.Key == a.Provider)));
        s.Children.Add(chips);
        var help = Ui.Text("", 13, Theme.SubText, wrap: true);
        help.Margin = new Thickness(0, 10, 0, 4);
        s.Children.Add(help);
        var helpLink = new GlassButton("", "Make an app password") { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 8), MinHeight = 38 };
        s.Children.Add(helpLink);

        GlassTextBox Field(string label, string value) { var f = new GlassTextBox(label, value, 15) { Margin = new Thickness(0, 6, 0, 0) }; s.Children.Add(f); return f; }
        var email = Field("Email address", a.Email);
        var pwLabel = Ui.Text("Password or app password", 13, Theme.SubText);
        pwLabel.Margin = new Thickness(2, 10, 0, 2);
        s.Children.Add(pwLabel);
        var pw = new PasswordBox
        {
            MinHeight = Theme.MinTarget, Background = Theme.GlassFill, Foreground = Theme.Text, CaretBrush = Theme.Text, BorderBrush = Theme.GlassStroke,
            Padding = new Thickness(12, 10, 12, 10), FontSize = Theme.Fs(15), VerticalContentAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetName(pw, "Password or app password");
        s.Children.Add(pw);
        if (existing is not null && a.Auth == MailAuth.Password) { var keep = Ui.Text("Leave empty to keep the saved password.", 12, Theme.SubText); keep.Margin = new Thickness(2, 4, 0, 0); s.Children.Add(keep); }
        var oauth = new GlassButton(null, "Sign in with Google") { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 0) };
        s.Children.Add(oauth);
        var oauthNote = Ui.Text("", 12, Theme.SubText, wrap: true);
        oauthNote.Margin = new Thickness(2, 4, 0, 0);
        s.Children.Add(oauthNote);
        MailSecret? oauthTokens = null;

        // Servers (shown for "Other", folded away for presets).
        var serverBox = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        var showServers = new GlassButton(null, "Server settings") { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 0), MinHeight = 38 };
        showServers.Click += () => serverBox.Visibility = serverBox.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        s.Children.Add(showServers);
        s.Children.Add(serverBox);
        GlassTextBox SField(string label, string value) { var f = new GlassTextBox(label, value, 14) { Margin = new Thickness(0, 6, 0, 0) }; serverBox.Children.Add(f); return f; }
        var imapHost = SField("IMAP server (imap.example.com)", a.ImapHost);
        var imapPort = SField("IMAP port (993)", a.ImapPort.ToString());
        var imapSec = new ChoiceChips(new[] { "SSL/TLS", "STARTTLS", "Automatic", "None" }, (int)a.ImapSecurity) { Margin = new Thickness(0, 4, 0, 0) };
        serverBox.Children.Add(imapSec);
        var smtpHost = SField("SMTP server (smtp.example.com)", a.SmtpHost);
        var smtpPort = SField("SMTP port (465 or 587)", a.SmtpPort.ToString());
        var smtpSec = new ChoiceChips(new[] { "SSL/TLS", "STARTTLS", "Automatic", "None" }, (int)a.SmtpSecurity) { Margin = new Thickness(0, 4, 0, 0) };
        serverBox.Children.Add(smtpSec);
        var user = SField("User name (usually the email address)", a.UserName);

        // 3.16.2: no name at setup (it isn't needed: mail goes out from the address alone); an optional display name is
        // in the account's settings, and existing accounts keep theirs.
        GlassTextBox? accName = null, signature = null, display = null;
        if (existing is not null)
        {
            var l = Ui.Text("NAME AND SIGNATURE", 13, Theme.SubText, FontWeights.SemiBold);
            l.Margin = new Thickness(0, 16, 0, 2);
            s.Children.Add(l);
            accName = Field("Account name in the sidebar", a.Name);
            display = Field("Display name (optional, shown on mail you send)", a.DisplayName);
            signature = Field("Signature", a.Signature);
            signature.Box.AcceptsReturn = true;
            signature.Box.TextWrapping = TextWrapping.Wrap;
            signature.Box.MinHeight = 80;
            signature.Box.VerticalContentAlignment = VerticalAlignment.Top;

            // 3.19: Push (instant) — IMAP IDLE on the inbox; off, or a server without IDLE: checked every 5 minutes.
            var pl = Ui.Text("NEW MAIL", 13, Theme.SubText, FontWeights.SemiBold);
            pl.Margin = new Thickness(0, 16, 0, 2);
            s.Children.Add(pl);
            var pushRow = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
            var pushSw = new ToggleSwitch(a.Push);
            pushSw.Toggled += v => a.Push = v;
            AutomationProperties.SetName(pushSw, "Push (instant)");
            DockPanel.SetDock(pushSw, Dock.Right);
            pushRow.Children.Add(pushSw);
            var pushText = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            pushText.Children.Add(Ui.Text("Push (instant)", 15, Theme.Text));
            var live = Service.For(existing);
            string pushDetail = live.ServerLacksIdle
                ? "This server can't push, so Mail checks every 5 minutes."
                : "New mail arrives the moment it's sent, using less battery than checking. Off: Mail checks every 5 minutes.";
            pushText.Children.Add(Ui.Text(pushDetail, 12, Theme.SubText, wrap: true));
            pushRow.Children.Add(pushText);
            s.Children.Add(pushRow);
        }

        var status = Ui.Text("", 13, Theme.SubText, wrap: true);
        status.Margin = new Thickness(2, 12, 0, 0);
        s.Children.Add(status);

        void ApplyProvider(bool fill)
        {
            var p = providers[chips.Selected];
            a.Provider = p.Key;
            help.Text = p.AppPasswordHelp;
            helpLink.Visibility = p.AppPasswordUrl is null ? Visibility.Collapsed : Visibility.Visible;
            bool other = p.Key == "other";
            serverBox.Visibility = other ? Visibility.Visible : Visibility.Collapsed;
            showServers.Visibility = other ? Visibility.Collapsed : Visibility.Visible;
            var auth = p.Key == "gmail" ? MailAuth.GoogleOAuth : p.Key == "outlook" ? MailAuth.MicrosoftOAuth : MailAuth.Password;
            oauth.Visibility = auth == MailAuth.Password ? Visibility.Collapsed : Visibility.Visible;
            oauthNote.Visibility = oauth.Visibility;
            if (auth != MailAuth.Password)
            {
                var provider = MailOAuth.For(auth)!;
                oauth.Text = "Sign in with " + provider.Name;
                bool hasId = MailOAuth.Client(Cfg, auth).id.Length > 0;
                oauth.IsEnabled = hasId;
                oauth.Opacity = hasId ? 1 : 0.5;
                oauthNote.Text = hasId ? "Or sign in in your browser instead of using an app password." : $"Signing in with {provider.Name} needs your own OAuth client id (Mail settings › Sign in). Until then, use an app password.";
                if (oauthTokens is not null || existing?.Auth == auth) oauthNote.Text = "Signed in with " + provider.Name + ". You can sign in again if mail stops working.";
            }
            if (fill && !other)
            {
                imapHost.Text = p.ImapHost; imapPort.Text = p.ImapPort.ToString(); imapSec.Select((int)p.ImapSecurity, false);
                smtpHost.Text = p.SmtpHost; smtpPort.Text = p.SmtpPort.ToString(); smtpSec.Select((int)p.SmtpSecurity, false);
                a.ServerSavesSent = p.ServerSavesSent;
            }
        }
        chips.SelectionChanged += _ => ApplyProvider(true);
        email.Box.LostKeyboardFocus += (_, _) =>
        {
            if (existing is not null || email.Text.Trim().Length == 0) return;
            var p = MailProviders.ForAddress(email.Text);
            if (p.Key != providers[chips.Selected].Key && p.Key != "other") { chips.Select(providers.ToList().IndexOf(p), false); ApplyProvider(true); }
            if (p.Key == "other" && imapHost.Text.Length == 0) { var (i, o) = MailProviders.Guess(email.Text); imapHost.Text = i; smtpHost.Text = o; }
        };
        helpLink.Click += () => { if (providers[chips.Selected].AppPasswordUrl is { } u) WebLinks.Open(u); };
        ApplyProvider(existing is null);

        bool busy = false;
        oauth.Click += async () =>
        {
            if (busy) return;
            var auth = a.Provider == "gmail" ? MailAuth.GoogleOAuth : MailAuth.MicrosoftOAuth;
            var p = MailOAuth.For(auth)!;
            var (id, secret) = MailOAuth.Client(Cfg, auth);
            busy = true;
            status.Text = $"Finish signing in in your browser ({p.Name})…";
            try
            {
                oauthTokens = await MailOAuth.SignIn(p, id, secret, email.Text.Trim(), CancellationToken.None);
                status.Text = "Signed in. Tap " + (existing is null ? "Add" : "Save") + " to finish.";
                oauthNote.Text = "Signed in with " + p.Name + ".";
                a.Auth = auth;
            }
            catch (Exception ex) { status.Text = ex.Message; }
            finally { busy = false; }
        };

        var cancel = new GlassButton(null, "Cancel");
        cancel.Click += () => done(null);
        var save = new GlassButton(null, existing is null ? "Add" : "Save", accent: true);
        save.Click += async () =>
        {
            if (busy) return;
            var addr = email.Text.Trim();
            if (!MailText.IsValidAddress(addr)) { status.Text = "Enter your full email address."; email.Box.Focus(); return; }
            a.Email = addr;
            a.DisplayName = MailSetup.DisplayName(a.DisplayName, display?.Text);
            a.ImapHost = imapHost.Text.Trim();
            a.SmtpHost = smtpHost.Text.Trim();
            a.ImapPort = int.TryParse(imapPort.Text.Trim(), out var ip) ? ip : 993;
            a.SmtpPort = int.TryParse(smtpPort.Text.Trim(), out var sp) ? sp : 465;
            a.ImapSecurity = (MailSecurity)Math.Max(0, imapSec.Selected);
            a.SmtpSecurity = (MailSecurity)Math.Max(0, smtpSec.Selected);
            a.UserName = user.Text.Trim().Length > 0 ? user.Text.Trim() : addr;
            if (a.Name.Length == 0 || existing is null) a.Name = providers[chips.Selected].Key == "other" ? addr : providers[chips.Selected].Name;
            if (accName is not null && accName.Text.Trim().Length > 0) a.Name = accName.Text.Trim();
            if (signature is not null) a.Signature = signature.Text.TrimEnd();
            if (MailSetup.Validate(a.Email, a.ImapHost, a.SmtpHost) == MailSetup.Problem.Servers) { serverBox.Visibility = Visibility.Visible; status.Text = "Enter the IMAP and SMTP servers."; return; }
            if (oauthTokens is not null) MailSecrets.Save(a.Id, oauthTokens);
            else if (pw.Password.Length > 0) { a.Auth = MailAuth.Password; MailSecrets.Save(a.Id, new MailSecret { Password = pw.Password }); }
            else if (existing is null || (existing.Auth == MailAuth.Password && MailSecrets.Load(a.Id).Password is null)) { status.Text = "Enter the password (or app password)."; pw.Focus(); return; }
            busy = true;
            save.IsEnabled = false;
            status.Text = "Checking with the server…";
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                await MailAccountClient.Test(a, Store, cts.Token);
                pw.Clear();
                done(a);
            }
            catch (Exception ex)
            {
                status.Text = MailService.Friendly(ex) + (a.Auth == MailAuth.Password && providers[chips.Selected].AppPasswordUrl is not null ? " " + providers[chips.Selected].Name + " needs an app password here, not your normal password." : "");
                if (existing is null) MailSecrets.Delete(a.Id);
            }
            finally { busy = false; save.IsEnabled = true; }
        };
        var buttons = existing is null ? SheetHost.Buttons(cancel, save) : SheetHost.Buttons(RemoveButton(existing, done), cancel, save);
        s.Children.Add(buttons);
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => (existing is null ? email.Box : (UIElement)pw).Focus());
        return new ScrollViewer { Content = s, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly };
    }

    GlassButton RemoveButton(MailAccount a, Action<MailAccount?> done)
    {
        var b = new GlassButton(null, "Remove account", danger: true);
        b.Click += async () =>
        {
            done(null);
            if (!await Confirm("Remove " + a.Email + "?", "Its mail stays on the server; this PC forgets the account, its saved password and its downloaded mail.", "Remove", danger: true)) return;
            Service.For(a).StopWatching();
            Service.For(a).InboxChanged -= OnInboxChanged;
            Service.Forget(a.Id);
            Cfg.Accounts.RemoveAll(x => x.Id == a.Id);
            Store.SaveSettings();
            MailSecrets.Delete(a.Id);
            Store.DropAccount(a.Id);
            _errors.Remove(a.Id);
            if (_box.AccountId == a.Id) _box = new Mailbox(MailboxKind.AllInboxes);
            CloseMessage();
            RenderSidebar();
            RenderList();
            Toast("Removed " + a.Email);
        };
        return b;
    }

    static MailAccount Clone(MailAccount a) => new()
    {
        Id = a.Id, Name = a.Name, Email = a.Email, DisplayName = a.DisplayName, Provider = a.Provider, ImapHost = a.ImapHost, ImapPort = a.ImapPort,
        ImapSecurity = a.ImapSecurity, SmtpHost = a.SmtpHost, SmtpPort = a.SmtpPort, SmtpSecurity = a.SmtpSecurity, UserName = a.UserName, Auth = a.Auth,
        Signature = a.Signature, Color = a.Color, ServerSavesSent = a.ServerSavesSent, Push = a.Push,
    };
}

/// <summary>A conversation in the list: sender, date, subject, preview, unread dot, flag and paper clip; swipeable.</summary>
sealed class MailRow
{
    readonly MailWindow _w;
    public MailThread Thread { get; }
    public SwipeRow Element { get; }
    readonly Border _surface;
    readonly Grid _content;
    readonly Border _dot;
    readonly TextBlock _from, _flag;
    bool _selected;
    readonly bool _showTo;

    public MailRow(MailWindow w, MailThread t, bool showAccount, bool showTo)
    {
        _w = w;
        Thread = t;
        _showTo = showTo;
        var P = w.P;
        var h = t.Latest;
        var cfg = MailStore.Shared.Settings;
        var g = _content = new Grid { Margin = new Thickness(6, 10, 14, 10) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        _dot = new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(5), Background = Theme.AccentBrush, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(4, 6, 0, 0) };
        g.Children.Add(_dot);
        var col = new StackPanel();
        Grid.SetColumn(col, 1);
        g.Children.Add(col);

        var top = new DockPanel();
        var date = Ui.Text(MailText.ListDate(h.Date, DateTime.Now), 13, P.SubText);
        DockPanel.SetDock(date, Dock.Right);
        top.Children.Add(date);
        _flag = Ui.Icon("", 12, new SolidColorBrush(Color.FromRgb(0xFF, 0x9F, 0x0A)));
        _flag.Margin = new Thickness(6, 0, 6, 0);
        DockPanel.SetDock(_flag, Dock.Right);
        top.Children.Add(_flag);
        if (t.AnyAttachments)
        {
            var clip = Ui.Icon("", 12, P.SubText);
            clip.Margin = new Thickness(6, 0, 0, 0);
            DockPanel.SetDock(clip, Dock.Right);
            top.Children.Add(clip);
        }
        if (t.Messages.Count > 1)
        {
            var count = new Border { CornerRadius = new CornerRadius(8), Background = P.CardHover, Padding = new Thickness(6, 0, 6, 0), Margin = new Thickness(6, 0, 0, 0), Child = Ui.Text(t.Messages.Count.ToString(), 12, P.SubText) };
            DockPanel.SetDock(count, Dock.Right);
            top.Children.Add(count);
        }
        var senders = t.Messages.Select(m => showTo ? m.To : m.FromName.Length > 0 ? m.FromName.Split(' ')[0] : m.FromAddress).Distinct().Reverse().Take(3).ToList();
        string who = showTo ? "To: " + h.To : t.Messages.Count > 1 ? string.Join(", ", senders) : h.Sender;
        _from = Ui.Text(who, 16, P.Text, FontWeights.SemiBold);
        top.Children.Add(_from);
        col.Children.Add(top);
        var subject = Ui.Text(string.IsNullOrWhiteSpace(h.Subject) ? "(no subject)" : h.Subject, 14.5, P.Text);
        subject.Margin = new Thickness(0, 2, 0, 0);
        col.Children.Add(subject);
        if (cfg.PreviewLines > 0 && h.Preview.Length > 0)
        {
            var preview = Ui.Text(h.Preview, 14, P.SubText, wrap: true);
            preview.MaxHeight = Theme.Fs(14) * 1.4 * cfg.PreviewLines;
            preview.TextTrimming = TextTrimming.CharacterEllipsis;
            col.Children.Add(preview);
        }
        if (showAccount && cfg.Accounts.FirstOrDefault(a => a.Id == h.AccountId) is { } acct)
        {
            var at = Ui.Text(acct.Name.Length > 0 ? acct.Name : acct.Email, 11, new SolidColorBrush(Theme.Parse(acct.Color, Theme.Accent)), FontWeights.SemiBold);
            at.Margin = new Thickness(0, 3, 0, 0);
            col.Children.Add(at);
        }
        _surface = new Border { Child = g, BorderBrush = P.Line, BorderThickness = new Thickness(0, 0, 0, 1), Background = P.Pane, Margin = new Thickness(10, 0, 0, 0) };
        var wrap = new Border { Child = _surface, Background = P.Pane };
        Element = new SwipeRow(wrap, P.Pane, Spec(cfg.SwipeRight), Spec(cfg.SwipeLeft));
        Element.Tapped += () => _ = _w.OpenThread(Thread);
        Element.MenuRequested += anchor => _w.RowMenu(Thread, anchor);
        Element.MouseEnter += (_, e) => { if (!Ui.FromTouch(e) && !_selected) _surface.Background = P.CardHover; };
        Element.MouseLeave += (_, _) => { if (!_selected) _surface.Background = P.Pane; };
        // The list's one highlight is drawn over the rows where the card was: a swipe moves the card, so it follows.
        Element.FrontMoved += () => { if (_selected && ReferenceEquals(_w.Highlight.Target, _surface)) _w.Highlight.InvalidateVisual(); };
        AutomationProperties.SetName(Element, $"{who}, {h.Subject}, {MailText.ListDate(h.Date, DateTime.Now)}");
        Update();
    }

    SwipeSpec? Spec(SwipeAction a) => a switch
    {
        SwipeAction.ToggleRead => new SwipeSpec("", "Read / unread", Color.FromRgb(0x0A, 0x84, 0xFF), () => _ = _w.Act(a, Thread)),
        SwipeAction.ToggleFlag => new SwipeSpec("", "Flag", Color.FromRgb(0xFF, 0x9F, 0x0A), () => _ = _w.Act(a, Thread)),
        SwipeAction.Archive => new SwipeSpec("", "Archive", Color.FromRgb(0x5E, 0x5C, 0xE6), () => _ = _w.Act(a, Thread)),
        SwipeAction.Trash => new SwipeSpec(Glyph.Delete, "Trash", Color.FromRgb(0xFF, 0x3B, 0x30), () => _ = _w.Act(a, Thread)),
        _ => null,
    };

    /// <summary>
    /// Selected: the row becomes a rounded card with the soft fill, and the list's one highlight (glow or outline) goes
    /// round it. The card's margins swap with the content's so the row keeps its exact size (the list never jumps).
    /// </summary>
    public void SetSelected(bool on)
    {
        _selected = on;
        RefreshSelection();
        if (on) _w.Highlight.Target = _surface;
        else if (ReferenceEquals(_w.Highlight.Target, _surface)) _w.Highlight.Target = null;
    }

    /// <summary>Repaints the selected state (the highlight colour may have changed).</summary>
    public void RefreshSelection()
    {
        bool on = _selected;
        _surface.Background = on ? MailSelectionHighlight.Fill() : _w.P.Pane;
        _surface.CornerRadius = new CornerRadius(on ? MailSelectionHighlight.Radius : 0);
        _surface.BorderThickness = on ? new Thickness(0) : new Thickness(0, 0, 0, 1);
        // Same outer size both ways: 10 left + 6 + 14 inside, 10 + 10 + 1 line high (unselected) = 10 + 8 left/right
        // + 6 + 6 inside, 3 + 7 + 8 + 3 high (selected).
        _surface.Margin = on ? new Thickness(10, 3, 8, 3) : new Thickness(10, 0, 0, 0);
        _content.Margin = on ? new Thickness(6, 7, 6, 8) : new Thickness(6, 10, 14, 10);
    }

    public void Update()
    {
        bool unread = Thread.AnyUnread;
        _dot.Visibility = unread ? Visibility.Visible : Visibility.Hidden;
        _from.FontWeight = unread ? FontWeights.Bold : FontWeights.SemiBold;
        _flag.Visibility = Thread.AnyFlagged ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetItemStatus(Element, (unread ? "Unread" : "Read") + (Thread.AnyFlagged ? ", flagged" : "") + (Thread.AnyAttachments ? ", has attachments" : ""));
    }
}
