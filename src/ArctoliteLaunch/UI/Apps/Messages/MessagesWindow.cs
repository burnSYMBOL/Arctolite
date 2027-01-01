using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Arctolite.Core.Apps.Messages;
using Arctolite.Services;
using Arctolite.UI.Apps.Calendar;

namespace Arctolite.UI.Apps.Messages;

/// <summary>
/// An Arctolite Messages window: the conversation list at the left (search, pinned conversations as big avatars,
/// then the rest, newest first) and the open conversation at the right. Narrow windows show one at a time. When
/// Phone Link isn't ready, a setup screen explains what to do.
/// </summary>
public sealed class MessagesWindow : AppWindow
{
    static MessagesSettings S => MessagesApp.Settings;
    const double Wide = 760, ListWidth = 370;

    readonly Grid _split = new();
    readonly Grid _listPane = new();
    readonly Grid _chatHost = new();
    readonly Border _divider = new() { Width = 1 };
    readonly Grid _setup = new() { Visibility = Visibility.Collapsed };
    readonly StackPanel _banners = new();
    readonly SwipeScroller _scroll = new() { Padding = new Thickness(8, 0, 8, 12) };
    readonly StackPanel _rows = new();
    readonly TextBox _search = new();
    readonly TextBlock _searchHint;
    readonly Border _searchBox;
    // 3.18: Phone Link running or not comes from PhoneLinkProcess's events (was a GetProcessesByName every 15 s).
    IDisposable? _phoneLinkUse;

    ChatView? _chat;
    bool _narrow, _showSetup;
    (string Device, long Thread)? _want;
    bool _phoneLinkRunning = true;

    public MessagesWindow() : base(MessagesApp.Info, MessagesApp.Settings.Look, 1100, 760)
    {
        MinWidth = 400;
        _split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ListWidth) });
        _split.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _split.ColumnDefinitions.Add(new ColumnDefinition());
        _split.Children.Add(_listPane);
        Grid.SetColumn(_divider, 1);
        _split.Children.Add(_divider);
        Grid.SetColumn(_chatHost, 2);
        _split.Children.Add(_chatHost);
        Body.Children.Add(_split);
        Body.Children.Add(_setup);

        // ───────── the list pane ─────────
        _listPane.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _listPane.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _listPane.RowDefinitions.Add(new RowDefinition());
        _search.BorderThickness = new Thickness(0);
        _search.Background = Brushes.Transparent;
        _search.FontFamily = Theme.UiFont;
        _search.FontSize = Theme.Fs(16);
        _search.VerticalContentAlignment = VerticalAlignment.Center;
        _search.Padding = new Thickness(36, 0, 10, 0);
        AutomationProperties.SetName(_search, "Search conversations");
        _searchHint = Ui.Text("Search", 16, P.SubText);
        _searchHint.Margin = new Thickness(38, 0, 0, 0);
        _searchHint.VerticalAlignment = VerticalAlignment.Center;
        _searchHint.IsHitTestVisible = false;
        var glass = Ui.Icon(Glyph.Search, 15, P.SubText);
        glass.Margin = new Thickness(13, 0, 0, 0);
        glass.HorizontalAlignment = HorizontalAlignment.Left;
        glass.VerticalAlignment = VerticalAlignment.Center;
        glass.IsHitTestVisible = false;
        var sg = new Grid();
        sg.Children.Add(glass);
        sg.Children.Add(_searchHint);
        sg.Children.Add(_search);
        _searchBox = new Border { CornerRadius = new CornerRadius(12), Height = 44, Margin = new Thickness(16, 2, 16, 8), Child = sg };
        _listPane.Children.Add(_searchBox);
        _search.TextChanged += (_, _) => { _searchHint.Visibility = _search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; RenderList(); };
        _search.KeyDown += (_, e) => { if (e.Key == Key.Escape && _search.Text.Length > 0) { _search.Clear(); e.Handled = true; } };
        Grid.SetRow(_banners, 1);
        _listPane.Children.Add(_banners);
        _scroll.Content = _rows;
        _scroll.SwipeTargetAt = p => (_scroll.InputHitTest(p) as DependencyObject) is { } hit ? FindRow(hit) : null;
        Grid.SetRow(_scroll, 2);
        _listPane.Children.Add(_scroll);

        AddAction("", "New message", () => _ = NewMessage());
        AddAction(Glyph.More, "Messages settings", ShowSettingsMenu);

        ApplyColors();
        LookChanged += () => { ApplyColors(); Render(); };
        MessagesStore.Changed += OnStore;
        // The received bubbles (and accent sent bubbles) follow the accent: redraw when it changes.
        _accentSeen = Theme.Accent;
        Theme.Changed += OnThemeChanged;
        Closed += (_, _) => { MessagesStore.Changed -= OnStore; Theme.Changed -= OnThemeChanged; PhoneLinkProcess.Changed -= OnPhoneLinkProcess; _phoneLinkUse?.Dispose(); _phoneLinkUse = null; };
        SizeChanged += (_, _) => Layout();
        PhoneLinkProcess.Changed += OnPhoneLinkProcess;
        _phoneLinkUse = PhoneLinkProcess.Use(promptStart: true);
        PreviewKeyDown += OnKey;
        Activated += (_, _) => { if (_chat is not null) MarkOpenRead(); };
        Loaded += (_, _) => { CheckHealth(); Render(); };
    }

    void ApplyColors()
    {
        _divider.Background = P.Line;
        _searchBox.Background = MessagesUi.Field(P);
        _search.Foreground = P.Text;
        _search.CaretBrush = P.Text;
        _searchHint.Foreground = P.SubText;
        _listPane.Background = Brushes.Transparent;
    }

    public void BringForward()
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Show();
        Activate();
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        if (Sheets.IsOpen) return;
        var mods = Keyboard.Modifiers;
        if (mods == ModifierKeys.Control && e.Key == Key.N) { e.Handled = true; _ = NewMessage(); }
        else if (mods == ModifierKeys.Control && e.Key == Key.F) { e.Handled = true; if (_narrow && _chat is not null) Back(); _search.Focus(); }
        else if (mods == ModifierKeys.Control && e.Key == Key.R || e.Key == Key.F5) { e.Handled = true; _ = MessagesStore.Refresh(rescan: true); }
        else if (e.Key == Key.Escape && _narrow && _chat is not null && e.OriginalSource is not TextBox) { e.Handled = true; Back(); }
    }

    // ───────── state ─────────

    void OnStore() => Render();

    Color _accentSeen;

    void OnThemeChanged() => Dispatcher.BeginInvoke(() =>
    {
        if (Theme.Accent == _accentSeen) return;
        _accentSeen = Theme.Accent;
        if (S.ReceivedBubbles == ReceivedBubbleColour.Accent || S.SentBubbles == SentBubbleColour.Accent) Render();
    });

    void Render()
    {
        bool ready = MessagesStore.State == PhoneLinkState.Ready && MessagesStore.Data is not null;
        _setup.Visibility = !MessagesStore.Loading && (!ready || _showSetup) ? Visibility.Visible : Visibility.Collapsed;
        _split.Visibility = _setup.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        if (_setup.Visibility == Visibility.Visible) BuildSetup();
        SetSubtitle(MessagesStore.Devices.Count > 1 && MessagesStore.Device is { } d ? d.Name : null);
        RenderBanners();
        RenderList();
        // A conversation asked for (a notification) once its phone is loaded.
        if (_want is { } w && MessagesStore.Device?.Id == w.Device && MessagesStore.Data is { } data)
        {
            _want = null;
            if (data.Conversations.FirstOrDefault(c => c.ThreadId == w.Thread) is { } c) ShowConversation(c);
        }
        if (_chat is not null)
        {
            if (_chat.DeviceId != MessagesStore.Device?.Id) CloseChat();
            else
            {
                var fresh = MessagesStore.Data?.Conversations.FirstOrDefault(c => c.ThreadId == _chat.ThreadId);
                _chat.Update(MessagesStore.Data, fresh);
                if (IsActive) MarkOpenRead();
            }
        }
        else if (!_narrow && ready && _chatHost.Children.Count == 0) ShowEmptyChat();
        Layout();
    }

    void Layout()
    {
        bool narrow = ActualWidth > 0 && ActualWidth < Wide;
        if (narrow != _narrow)
        {
            _narrow = narrow;
            if (_chat is not null) { var c = _chat.Conversation; var draft = _chat.Draft; var pending = _chat.Pending.ToList(); OpenChat(c, draft, pending); }
        }
        if (_narrow)
        {
            bool chat = _chat is not null;
            _split.ColumnDefinitions[0].Width = chat ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
            _split.ColumnDefinitions[2].Width = chat ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
            _listPane.Visibility = chat ? Visibility.Collapsed : Visibility.Visible;
            _chatHost.Visibility = chat ? Visibility.Visible : Visibility.Collapsed;
            _divider.Visibility = Visibility.Collapsed;
        }
        else
        {
            _split.ColumnDefinitions[0].Width = new GridLength(Math.Min(ListWidth, Math.Max(300, ActualWidth * 0.36)));
            _split.ColumnDefinitions[2].Width = new GridLength(1, GridUnitType.Star);
            _listPane.Visibility = _chatHost.Visibility = _divider.Visibility = Visibility.Visible;
            if (_chat is null && _chatHost.Children.Count == 0 && MessagesStore.Data is not null) ShowEmptyChat();
        }
    }

    void OnPhoneLinkProcess() => Dispatcher.BeginInvoke(CheckHealth, DispatcherPriority.Background);

    void CheckHealth()
    {
        bool running = MessagesApp.PhoneLinkRunning;
        if (running == _phoneLinkRunning) return;
        _phoneLinkRunning = running;
        RenderBanners();
        if (running) _ = MessagesStore.Refresh(rescan: true);
    }

    void RenderBanners()
    {
        _banners.Children.Clear();
        if (!_phoneLinkRunning && MessagesStore.State == PhoneLinkState.Ready)
            _banners.Children.Add(Banner("Phone Link isn't running", "New messages won't arrive and sending won't work until it is.", "Open Phone Link", MessagesApp.OpenPhoneLink));
        if (MessagesStore.Problem is { } p && MessagesStore.State == PhoneLinkState.Ready)
            _banners.Children.Add(Banner("Couldn't read Phone Link's messages", p, "Try again", () => _ = MessagesStore.Refresh(rescan: true)));
    }

    Border Banner(string title, string text, string button, Action act)
    {
        var s = new StackPanel();
        s.Children.Add(Text(title, 14, weight: FontWeights.SemiBold));
        s.Children.Add(Text(text, 13, sub: true, wrap: true));
        var b = new GlassButton(null, button, accent: true) { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) };
        b.Click += act;
        s.Children.Add(b);
        var card = Card(s, 14, new Thickness(14, 10, 14, 12));
        card.Margin = new Thickness(16, 0, 16, 8);
        return card;
    }

    // ───────── the list ─────────

    void RenderList()
    {
        _rows.Children.Clear();
        var data = MessagesStore.Data;
        var device = MessagesStore.Device;
        if (data is null || device is null)
        {
            if (MessagesStore.Loading)
            {
                var t = Text("Reading Phone Link's messages…", 15, sub: true);
                t.HorizontalAlignment = HorizontalAlignment.Center;
                t.Margin = new Thickness(0, 40, 0, 0);
                _rows.Children.Add(t);
            }
            return;
        }
        var (pinned, others) = ConversationLogic.Arrange(data.Conversations, device.Id, S, _search.Text, S.ShowHidden);
        if (pinned.Count > 0)
        {
            var wrap = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 10) };
            foreach (var c in pinned) wrap.Children.Add(PinnedTile(c, device.Id, data));
            _rows.Children.Add(wrap);
        }
        foreach (var c in others)
        {
            var key = ConversationLogic.Key(device.Id, c.ThreadId);
            bool selected = _chat?.ThreadId == c.ThreadId && !_narrow;
            var row = new ConversationRow(this, c, ConversationLogic.Unread(S, key, data.Thread(c.ThreadId)), false, selected);
            if (ConversationLogic.IsHidden(S, key, c.LastTime)) row.Opacity = 0.55;
            _rows.Children.Add(row);
        }
        if (pinned.Count + others.Count == 0)
        {
            var t = Text(string.IsNullOrWhiteSpace(_search.Text) ? "No conversations." : "No results.", 15, sub: true);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            t.Margin = new Thickness(0, 40, 0, 0);
            _rows.Children.Add(t);
        }
    }

    FrameworkElement PinnedTile(PhoneConversation c, string deviceId, PhoneLinkData data)
    {
        int unread = ConversationLogic.Unread(S, ConversationLogic.Key(deviceId, c.ThreadId), data.Thread(c.ThreadId));
        var s = new StackPanel { Width = 96 };
        var ag = new Grid { HorizontalAlignment = HorizontalAlignment.Center };
        ag.Children.Add(AvatarFor(c, 68));
        if (unread > 0) ag.Children.Add(new Ellipse { Width = 16, Height = 16, Fill = MessagesUi.Blue(P), Stroke = P.Solid, StrokeThickness = 2, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top });
        s.Children.Add(ag);
        var name = Ui.Text(c.Title, 13, unread > 0 ? P.Text : P.SubText, unread > 0 ? FontWeights.SemiBold : FontWeights.Normal);
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        name.HorizontalAlignment = HorizontalAlignment.Center;
        name.Margin = new Thickness(0, 6, 0, 0);
        s.Children.Add(name);
        var b = TimeKit.Pressable(s, () => ShowConversation(c), c.Title + ", pinned" + (unread > 0 ? ", unread" : ""));
        b.Padding = new Thickness(4, 8, 4, 8);
        b.Margin = new Thickness(2);
        TouchHold.Attach(b, () => RowMenu(c, b));
        return b;
    }

    static ConversationRow? FindRow(DependencyObject? d)
    {
        while (d is not null)
        {
            if (d is ConversationRow r) return r;
            d = d is Visual || d is System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }
        return null;
    }

    /// <summary>A conversation's avatar: the contact's photo or initials; two faces for a group.</summary>
    public FrameworkElement AvatarFor(PhoneConversation c, double size)
    {
        if (!c.IsGroup) return MessagesUi.Avatar(c.AvatarName, c.AvatarPhoto, size, "t" + MessagesStore.Device?.Id + c.ThreadId);
        var book = MessagesStore.Data?.Contacts;
        var people = c.Addresses.Take(2).Select(a => { var pc = book?.Find(a); return (pc?.Name ?? PhoneNumbers.Display(a), pc?.Photo, "c" + PhoneNumbers.Key(a)); }).ToList();
        return MessagesUi.GroupAvatar(people, size);
    }

    // ───────── conversation actions ─────────

    string KeyOf(PhoneConversation c) => ConversationLogic.Key(MessagesStore.Device?.Id ?? "", c.ThreadId);
    IReadOnlyList<PhoneMessage> MessagesOf(PhoneConversation c) => MessagesStore.Data?.Thread(c.ThreadId) ?? Array.Empty<PhoneMessage>();

    public void ToggleRead(PhoneConversation c)
    {
        var key = KeyOf(c);
        if (ConversationLogic.Unread(S, key, MessagesOf(c)) > 0) ConversationLogic.MarkRead(S, key, c.LastTime);
        else ConversationLogic.MarkUnread(S, key);
        MessagesApp.Save();
        RenderList();
    }

    public void TogglePin(PhoneConversation c)
    {
        ConversationLogic.TogglePin(S, KeyOf(c));
        MessagesApp.Save();
        RenderList();
    }

    /// <summary>Hides a conversation here (it stays on the phone, and comes back with its next message).</summary>
    public void Hide(PhoneConversation c)
    {
        var key = KeyOf(c);
        bool wasPinned = S.Pinned.Contains(key);
        ConversationLogic.Hide(S, key, c.LastTime);
        MessagesApp.Save();
        if (_chat?.ThreadId == c.ThreadId) CloseChat();
        RenderList();
        Toast("Hidden here. It stays on your phone and comes back with a new message.", "Undo", () =>
        {
            S.Hidden.Remove(key);
            if (wasPinned && !S.Pinned.Contains(key)) S.Pinned.Add(key);
            MessagesApp.Save();
            RenderList();
        });
    }

    public void RowMenu(PhoneConversation c, FrameworkElement anchor)
    {
        var key = KeyOf(c);
        bool unread = ConversationLogic.Unread(S, key, MessagesOf(c)) > 0;
        bool hidden = ConversationLogic.IsHidden(S, key, c.LastTime);
        var items = new List<MenuItemSpec>
        {
            new(Glyph.Pin, S.Pinned.Contains(key) ? "Unpin" : "Pin", () => TogglePin(c)),
            new(unread ? "" : "", unread ? "Mark as Read" : "Mark as Unread", () => ToggleRead(c)),
            hidden ? new(Glyph.View, "Show again", () => { S.Hidden.Remove(key); MessagesApp.Save(); RenderList(); })
                   : new(Glyph.Hide, "Hide", () => Hide(c), Hint: "Only here: Phone Link can't delete messages on the phone"),
            new("-", "-", null),
        };
        if (c.Addresses.Count == 1) items.Add(new(Glyph.Copy, "Copy number", () => PhoneLinkSender.CopyToClipboard(c.Addresses[0])));
        items.Add(new(Glyph.Open, "Open Phone Link", MessagesApp.OpenPhoneLink));
        ShowMenu(items, anchor, c.Title);
    }

    // ───────── the open conversation ─────────

    public bool ShowsThread(string device, long thread) => _chat is not null && _chat.DeviceId == device && _chat.ThreadId == thread && (!_narrow || _chatHost.Visibility == Visibility.Visible);

    /// <summary>Opens a conversation from a notification (switching phones if needed).</summary>
    public void OpenThread(string device, long thread)
    {
        _showSetup = false;
        if (MessagesStore.Device?.Id != device && MessagesStore.Devices.Any(d => d.Id == device)) { _want = (device, thread); MessagesStore.SelectDevice(device); return; }
        if (MessagesStore.Data?.Conversations.FirstOrDefault(c => c.ThreadId == thread) is { } conv) ShowConversation(conv);
        else _want = (device, thread);
    }

    public void ShowConversation(PhoneConversation c)
    {
        if (_chat?.ThreadId == c.ThreadId && c.ThreadId != 0) { if (_narrow) Layout(); _chat.FocusBox(); return; }
        OpenChat(c, "", new());
        RenderList();
        _chat?.FocusBox();
    }

    void OpenChat(PhoneConversation c, string draft, List<PendingSend> pending)
    {
        _chatHost.Children.Clear();
        _chat = new ChatView(this, c, MessagesStore.Device?.Id ?? "", _narrow, Back);
        _chat.Pending.AddRange(pending);
        _chat.Draft = draft;
        _chatHost.Children.Add(_chat);
        _chat.Update(MessagesStore.Data, null);
        MarkOpenRead();
        Layout();
        // An iPhone's bubbles are read off Phone Link's window for the open conversation only.
        MessagesStore.OpenThreadTitle = c.ThreadId != 0 ? c.Title : null;
    }

    void MarkOpenRead()
    {
        if (_chat is null || _chat.ThreadId == 0 || MessagesStore.Device is null) return;
        var key = KeyOf(_chat.Conversation);
        bool had = ConversationLogic.Unread(S, key, MessagesOf(_chat.Conversation)) > 0;
        ConversationLogic.MarkRead(S, key, _chat.Conversation.LastTime);
        if (had) { MessagesApp.Save(); RenderList(); }
    }

    void Back()
    {
        CloseChat();
        RenderList();
        Layout();
    }

    void CloseChat()
    {
        _chat = null;
        MessagesStore.OpenThreadTitle = null;
        _chatHost.Children.Clear();
        if (!_narrow && MessagesStore.Data is not null) ShowEmptyChat();
    }

    void ShowEmptyChat()
    {
        _chatHost.Children.Clear();
        var s = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 380 };
        var icon = Ui.Icon("", 54, P.SubText);
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        s.Children.Add(icon);
        var t = Text("Pick a conversation", 20, weight: FontWeights.SemiBold);
        t.HorizontalAlignment = HorizontalAlignment.Center;
        t.Margin = new Thickness(0, 14, 0, 4);
        s.Children.Add(t);
        var h = Text("Or start a new message to anyone in your phone's contacts.", 14, sub: true, wrap: true);
        h.TextAlignment = TextAlignment.Center;
        s.Children.Add(h);
        if (MessagesStore.Source == MessageSource.PhoneLinkWindow)
        {
            var ios = Text(IPhoneLimits, 13, sub: true, wrap: true);
            ios.TextAlignment = TextAlignment.Center;
            ios.Margin = new Thickness(0, 12, 0, 0);
            s.Children.Add(ios);
        }
        var b = new GlassButton("", "New message", accent: true) { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 18, 0, 0) };
        b.Click += () => _ = NewMessage();
        s.Children.Add(b);
        _chatHost.Children.Add(s);
    }

    public void ChatMenu(ChatView view, FrameworkElement anchor)
    {
        var c = view.Conversation;
        var items = new List<MenuItemSpec>();
        if (c.ThreadId != 0)
        {
            var key = KeyOf(c);
            items.Add(new(Glyph.Pin, S.Pinned.Contains(key) ? "Unpin" : "Pin", () => TogglePin(c)));
            items.Add(new(Glyph.Hide, "Hide conversation", () => Hide(c), Hint: "Only here: it stays on your phone"));
        }
        foreach (var a in c.Addresses.Take(6)) items.Add(new(Glyph.Copy, "Copy " + PhoneNumbers.Display(a), () => PhoneLinkSender.CopyToClipboard(a)));
        items.Add(new("-", "-", null));
        items.Add(new(Glyph.Open, "Open Phone Link", MessagesApp.OpenPhoneLink));
        ShowMenu(items, anchor, c.Title);
    }

    public void BubbleMenu(ChatView view, PhoneMessage m, FrameworkElement anchor, Action showTime)
    {
        var items = new List<MenuItemSpec>();
        if (m.Body.Trim().Length > 0) items.Add(new(Glyph.Copy, "Copy", () => PhoneLinkSender.CopyToClipboard(m.Body)));
        if (ChatLayout.FirstLink(m.Body) is { } link)
        {
            items.Add(new(Glyph.Globe, "Open link", () => AppNotifier.OpenLink(link)));
            items.Add(new(Glyph.Copy, "Copy link", () => PhoneLinkSender.CopyToClipboard(link)));
        }
        if (MessagesStore.Data is { } d)
            foreach (var a in m.Attachments.Where(a => a.HasData))
                items.Add(new(Glyph.Download, "Save " + (a.IsImage ? "picture" : a.IsVideo ? "video" : "attachment") + "…", () => SaveAttachment(d, a)));
        items.Add(new(Glyph.History, "Show time", showTime));
        if (m.Direction == MessageDirection.Failed) items.Add(new(Glyph.Refresh, "Send again", () => FailedMenu(view, m.Body)));
        ShowMenu(items, anchor);
    }

    public void FailedMenu(ChatView view, string body)
    {
        ShowMenu(new List<MenuItemSpec>
        {
            new(Glyph.Refresh, "Send again", () =>
            {
                var p = new PendingSend { Text = body };
                view.Pending.Add(p);
                view.RenderPending();
                view.ScrollToEnd();
                _ = SendPending(view, p);
            }),
            new(Glyph.Copy, "Copy text", () => PhoneLinkSender.CopyToClipboard(body)),
        }, null, "Not delivered by the phone");
    }

    public void PendingMenu(ChatView view, PendingSend p)
    {
        ShowMenu(new List<MenuItemSpec>
        {
            new(Glyph.Refresh, "Try again", () => view.Retry(p)),
            new(Glyph.Open, "Open in Phone Link", () => { PhoneLinkSender.CopyToClipboard(p.Text); MessagesApp.OpenPhoneLink(); Toast("The message is on the clipboard: paste it in Phone Link."); }),
            new(Glyph.Copy, "Copy text", () => PhoneLinkSender.CopyToClipboard(p.Text)),
            new(Glyph.Delete, "Remove", () => { view.Pending.Remove(p); view.RenderPending(); }, Danger: true),
        }, null, p.Error ?? "Not confirmed");
    }

    // ───────── sending ─────────

    public SendTarget TargetFor(PhoneConversation c)
    {
        var book = MessagesStore.Data?.Contacts;
        var names = c.Addresses.Select(a => book?.Find(a)?.Name is { Length: > 0 } n ? n : PhoneNumbers.Display(a)).ToList();
        if (names.Count == 0) names.Add(c.Title);
        return new SendTarget(c.Title, c.Addresses.ToList(), names, c.ThreadId);
    }

    /// <summary>The first time: says how sending works (and that it's unofficial). False if the user backs out.</summary>
    public async Task<bool> ConfirmSendingWorks()
    {
        if (S.SendNoteShown) return true;
        bool ok = await Sheets.Confirm("Sending goes through Phone Link",
            "Messages opens Phone Link, types your message into it and presses Send, then puts Phone Link away again (you may see it flash). " +
            "Phone Link must stay set up and running.\n\nThis is unofficial: a Phone Link update can stop it working. If a message can't be sent, you'll get an \"Open in Phone Link\" button with your text on the clipboard.",
            "Send");
        if (ok) { S.SendNoteShown = true; MessagesApp.Save(); }
        return ok;
    }

    /// <summary>Sends a pending message through Phone Link and follows it until it's in Phone Link's store.</summary>
    public async Task SendPending(ChatView view, PendingSend p)
    {
        var target = TargetFor(view.Conversation);
        p.State = PendingSend.Stage.Sending;
        p.StartedUtc = DateTime.UtcNow;
        view.RenderPending();
        var result = await PhoneLinkSender.SendAsync(target, p.Text, S.Automation);
        // Phone Link may have come to the front: come back.
        if (WindowState != WindowState.Minimized) Activate();
        if (!result.Ok)
        {
            p.State = PendingSend.Stage.Failed;
            p.Error = result.Message;
            view.RenderPending();
            await SendFailed(view, p);
            return;
        }
        p.State = PendingSend.Stage.Confirming;
        view.RenderPending();
        var sent = await MessagesStore.WaitForSent(p.Text, p.StartedUtc, target, TimeSpan.FromSeconds(15));
        if (sent is not null)
        {
            view.Pending.Remove(p);
            // A new conversation: switch to the thread the phone put it in.
            if (view.ThreadId == 0 && ReferenceEquals(view, _chat) && MessagesStore.Data?.Conversations.FirstOrDefault(c => c.ThreadId == sent.ThreadId) is { } conv)
            {
                var draft = view.Draft;
                OpenChat(conv, draft, view.Pending.ToList());
                RenderList();
            }
            else view.Update(MessagesStore.Data, null);
            return;
        }
        p.State = PendingSend.Stage.Unconfirmed;
        p.Error = "Phone Link took the message, but it hasn't shown up from the phone yet.";
        view.RenderPending();
        Toast("Not confirmed yet: check Phone Link (is the phone connected?).", "Open", MessagesApp.OpenPhoneLink);
    }

    async Task SendFailed(ChatView view, PendingSend p)
    {
        PhoneLinkSender.CopyToClipboard(p.Text);
        int choice = await Sheets.Show<int>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("Couldn't send through Phone Link", p.Error));
            var t = Text("Your message is on the clipboard: open Phone Link and paste it there. If this keeps happening, a Phone Link update may have changed its window; \"Copy send log\" in the ⋯ menu helps fix it.", 14, sub: true, wrap: true);
            t.Margin = new Thickness(0, 4, 0, 14);
            s.Children.Add(t);
            var close = new GlassButton(null, "Close");
            close.Click += () => done(0);
            var retry = new GlassButton(Glyph.Refresh, "Try again");
            retry.Click += () => done(1);
            var open = new GlassButton(Glyph.Open, "Open in Phone Link", accent: true);
            open.Click += () => done(2);
            s.Children.Add(SheetHost.Buttons(close, retry, open));
            return s;
        }, 520);
        if (choice == 1) view.Retry(p);
        else if (choice == 2) MessagesApp.OpenPhoneLink();
    }

    // ───────── new message ─────────

    async Task NewMessage()
    {
        if (Sheets.IsOpen) return;
        var data = MessagesStore.Data;
        if (data is null) { Toast("Phone Link's messages aren't loaded yet."); return; }
        var pick = await Sheets.Show<(string Address, string Name)?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("New Message", "To a name or number from your phone"));
            var box = new TextBox { FontFamily = Theme.UiFont, FontSize = Theme.Fs(17), Foreground = P.Text, CaretBrush = P.Text, Background = MessagesUi.Field(P), BorderBrush = P.Line, BorderThickness = new Thickness(1), Padding = new Thickness(12, 10, 12, 10), MinHeight = 48 };
            AutomationProperties.SetName(box, "To");
            InputMethod.SetPreferredImeState(box, InputMethodState.Off);
            s.Children.Add(box);
            var results = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
            var scroll = new ScrollViewer { Content = results, MaxHeight = 340, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly };
            s.Children.Add(scroll);
            void Fill()
            {
                results.Children.Clear();
                var q = box.Text.Trim();
                var digits = PhoneNumbers.Digits(q);
                var people = data.Contacts.All.Where(c => c.Numbers.Count > 0 && c.Name.Length > 0)
                    .Where(c => q.Length == 0 || c.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase) || digits.Length >= 3 && c.Numbers.Any(n => PhoneNumbers.Digits(n).Contains(digits)))
                    .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).Take(q.Length == 0 ? 30 : 12);
                foreach (var c in people)
                    foreach (var n in c.Numbers.Distinct().Take(3))
                    {
                        var row = new StackPanel { Orientation = Orientation.Horizontal };
                        var av = MessagesUi.Avatar(c.Name, c.Photo, 36, "c" + PhoneNumbers.Key(n));
                        av.Margin = new Thickness(0, 0, 12, 0);
                        row.Children.Add(av);
                        var tx = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                        tx.Children.Add(Text(c.Name, 16));
                        tx.Children.Add(Text(PhoneNumbers.Display(n), 13, sub: true));
                        row.Children.Add(tx);
                        var b = TimeKit.Pressable(row, () => done((n, c.Name)), c.Name + " " + n);
                        b.HorizontalContentAlignmentLeft = true;
                        b.Padding = new Thickness(8, 6, 8, 6);
                        b.MinHeight = 48;
                        results.Children.Add(b);
                    }
                if (digits.Length >= 3 && !q.Any(char.IsLetter))
                {
                    var b = new GlassButton("", "Send to " + PhoneNumbers.Display(q)) { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0) };
                    b.Click += () => done((q, PhoneNumbers.Display(q)));
                    results.Children.Add(b);
                }
            }
            box.TextChanged += (_, _) => Fill();
            box.KeyDown += (_, e) =>
            {
                if (e.Key != Key.Enter) return;
                e.Handled = true;
                var q = box.Text.Trim();
                if (PhoneNumbers.Digits(q).Length >= 3 && !q.Any(char.IsLetter)) done((q, PhoneNumbers.Display(q)));
            };
            Fill();
            var cancel = new GlassButton(null, "Cancel");
            cancel.Click += () => done(null);
            s.Children.Add(SheetHost.Buttons(cancel));
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () => box.Focus());
            return s;
        }, 520);
        if (pick is not { } p) return;
        _showSetup = false;
        // An existing one-to-one conversation with them: open it.
        if (data.Conversations.FirstOrDefault(c => c.Addresses.Count == 1 && PhoneNumbers.Same(c.Addresses[0], p.Address)) is { } existing)
        {
            if (ConversationLogic.IsHidden(S, KeyOf(existing), existing.LastTime)) { S.Hidden.Remove(KeyOf(existing)); MessagesApp.Save(); }
            ShowConversation(existing);
            return;
        }
        var contact = data.Contacts.Find(p.Address);
        var fresh = new PhoneConversation { ThreadId = 0, Title = p.Name, AvatarName = p.Name, AvatarPhoto = contact?.Photo };
        fresh.Addresses.Add(p.Address);
        OpenChat(fresh, "", new());
        _chat?.FocusBox();
    }

    // ───────── pictures ─────────

    public void ShowPicture(PhoneLinkData data, MessageAttachment a, byte[] bytes)
    {
        if (Sheets.IsOpen) return;
        _ = Sheets.Show<bool?>(done =>
        {
            var s = new StackPanel();
            double h = Math.Max(220, Math.Min(640, ActualHeight - 220));
            var frame = new Border { Height = h, CornerRadius = new CornerRadius(16), ClipToBounds = true, Background = P.IsLight ? new SolidColorBrush(Color.FromRgb(0xF2, 0xF2, 0xF7)) : Brushes.Black };
            var bmp = MessagesUi.Decode(bytes, 2400);
            if (bmp is not null)
            {
                var img = new Image { Source = bmp, Stretch = Stretch.Uniform };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                AutomationProperties.SetName(img, "Photo");
                frame.Child = img;
                PinchZoom.Attach(frame, img);
                frame.ToolTip = "Pinch, double-tap or Ctrl+wheel to zoom";
            }
            s.Children.Add(frame);
            var close = new GlassButton(null, "Close");
            close.Click += () => done(null);
            var save = new GlassButton(Glyph.Download, "Save…", accent: true);
            save.Click += () => { done(true); SaveAttachment(data, a, bytes); };
            s.Children.Add(SheetHost.Buttons(close, save));
            return s;
        }, 900);
    }

    public void SaveAttachment(PhoneLinkData data, MessageAttachment a, byte[]? bytes = null)
    {
        bytes ??= data.ReadAttachment(a);
        if (bytes is null) { Toast("That attachment isn't on this PC. Open it in Phone Link."); return; }
        var ext = a.ContentType.ToLowerInvariant() switch
        {
            "image/jpeg" or "image/jpg" => ".jpg", "image/png" => ".png", "image/gif" => ".gif", "image/heic" => ".heic", "image/webp" => ".webp",
            "video/mp4" => ".mp4", "video/3gpp" => ".3gp", "audio/amr" => ".amr", "audio/mpeg" => ".mp3", "text/x-vcard" or "text/vcard" => ".vcf",
            _ => System.IO.Path.GetExtension(a.Name ?? "") is { Length: > 1 } e ? e : ".bin",
        };
        var name = string.IsNullOrWhiteSpace(a.Name) ? "Message " + DateTime.Now.ToString("yyyy-MM-dd HHmmss") + ext : a.Name!;
        foreach (var c in System.IO.Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        if (!System.IO.Path.HasExtension(name)) name += ext;
        var dlg = new Arctolite.UI.ArctolitePicker.SaveFileDialog
        {
            FileName = name,
            InitialDirectory = Environment.GetFolderPath(a.IsImage ? Environment.SpecialFolder.MyPictures : Environment.SpecialFolder.MyDocuments),
            Filter = "This type (*" + ext + ")|*" + ext + "|All files (*.*)|*.*",
        };
        if (dlg.ShowDialog(this) != true) return;
        try { File.WriteAllBytes(dlg.FileName, bytes); Toast("Saved."); }
        catch (Exception ex) { Toast("Couldn't save: " + ex.Message); }
    }

    // ───────── settings ─────────

    void ShowSettingsMenu()
    {
        var items = LookMenuItems(S.Look, l => { S.Look = l; MessagesApp.Save(); SetLook(l); });
        items.Add(new("-", "-", null));
        if (MessagesStore.Devices.Count > 1)
            items.Add(new("", "Phone: " + (MessagesStore.Device?.Name ?? "?") + "…", () => Dispatcher.BeginInvoke(ShowDeviceMenu)));
        items.Add(new(S.Notifications ? Glyph.Check : "", "Notifications", () => { S.Notifications = !S.Notifications; MessagesApp.Save(); MessagesStore.NotificationsChanged(); },
            Hint: $"New messages while Messages or {Brand.Name} is open"));
        items.Add(new(S.NotificationText ? Glyph.Check : "", "Show text in notifications", () => { S.NotificationText = !S.NotificationText; MessagesApp.Save(); }));
        items.Add(new(S.LinkPreviews ? Glyph.Check : "", "Link previews", () => { S.LinkPreviews = !S.LinkPreviews; MessagesApp.Save(); Render(); },
            Hint: "Fetches each link's title: the site can tell the link was opened"));
        items.Add(new("", "Bubble colours…", () => Dispatcher.BeginInvoke(ShowBubbleColourMenu),
            Hint: "Received: " + BubbleDefaults.Label(S.ReceivedBubbles) + " · Sent: " + BubbleDefaults.Label(S.SentBubbles)));
        items.Add(new(S.EnterSends ? Glyph.Check : "", "Enter sends", () => { S.EnterSends = !S.EnterSends; MessagesApp.Save(); },
            Hint: S.EnterSends ? "Shift+Enter for a new line" : "Ctrl+Enter sends"));
        items.Add(new(S.ShowHidden ? Glyph.Check : "", "Show hidden conversations", () => { S.ShowHidden = !S.ShowHidden; MessagesApp.Save(); RenderList(); }));
        if (S.Hidden.Count > 0) items.Add(new(Glyph.View, $"Unhide all ({S.Hidden.Count})", () => { S.Hidden.Clear(); MessagesApp.Save(); RenderList(); }));
        items.Add(new("-", "-", null));
        items.Add(new(Glyph.Refresh, "Refresh", () => _ = MessagesStore.Refresh(rescan: true), Hint: "F5"));
        items.Add(new(Glyph.Open, "Open Phone Link", MessagesApp.OpenPhoneLink));
        items.Add(new(Glyph.Info, "Phone Link setup…", () => { _showSetup = true; Render(); }));
        items.Add(new(Glyph.Info, "Diagnostics…", () => _ = ShowDiagnostics(), Hint: "What Messages can see of Phone Link (no messages, numbers or names)"));
        items.Add(new(Glyph.Copy, "Copy send log", () => { PhoneLinkSender.CopyToClipboard(PhoneLinkSender.LogText.Length > 0 ? PhoneLinkSender.LogText : "(nothing sent yet)"); Toast("The send log is on the clipboard."); },
            Hint: "For reporting a sending problem"));
        ShowMenu(items, Actions.Children.OfType<FrameworkElement>().LastOrDefault(), "Messages");
    }

    static readonly ReceivedBubbleColour[] ReceivedChoices = { ReceivedBubbleColour.Blue, ReceivedBubbleColour.Green, ReceivedBubbleColour.Grey, ReceivedBubbleColour.Accent, ReceivedBubbleColour.Custom };
    static readonly SentBubbleColour[] SentChoices = { SentBubbleColour.Grey, SentBubbleColour.Automatic, SentBubbleColour.Blue, SentBubbleColour.Green, SentBubbleColour.Accent, SentBubbleColour.Custom };

    /// <summary>
    /// Settings › Bubble colours: a sheet with a live preview and two rows of choices. Received (the other people):
    /// iPhone blue (default), SMS green, grey, accent or custom; sent (you): grey (default), iMessage blue / SMS green,
    /// iPhone blue, SMS green, accent or custom. Custom opens the colour picker.
    /// </summary>
    async void ShowBubbleColourMenu()
    {
        if (Sheets.IsOpen) return;
        await Sheets.Show<bool>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("Bubble colours", "Other people's messages are iPhone blue and yours are grey, so the two sides never look alike. Pick any colour for either side."));

            var preview = new StackPanel { Margin = new Thickness(0, 6, 0, 14) };
            s.Children.Add(preview);
            void Preview()
            {
                preview.Children.Clear();
                var sent = BubbleStyle.Fill(MessageService.Unknown, MessageService.Unknown, MessagesStore.Device?.Kind ?? PhoneKind.Unknown, S.SentBubbles);
                Border Bubble(string text, bool right)
                {
                    var t = new TextBlock { Text = text, FontFamily = Theme.UiFont, FontSize = Theme.Fs(16), TextWrapping = TextWrapping.Wrap,
                        Foreground = right ? MessagesUi.SentText(sent, P) : MessagesUi.ReceivedInk(S.ReceivedBubbles, sent, P) };
                    return new Border
                    {
                        Child = t, CornerRadius = new CornerRadius(18), Padding = new Thickness(14, 9, 14, 9), Margin = new Thickness(0, 3, 0, 3), MaxWidth = 320,
                        Background = right ? MessagesUi.SentBrush(sent, P) : MessagesUi.ReceivedFill(S.ReceivedBubbles, sent, P),
                        HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                    };
                }
                preview.Children.Add(Bubble("Are we still on for tonight?", false));
                preview.Children.Add(Bubble("Yes! See you at 7", true));
            }
            Preview();

            ChoiceChips? receivedChips = null, sentChips = null;
            void Changed() { MessagesApp.Save(); Preview(); Render(); }
            async void PickCustom(bool received)
            {
                var start = (received ? S.ReceivedCustomColour : S.SentCustomColour) ?? (received ? "#FF0A84FF" : "#FF3A3A3C");
                var hex = await Arctolite.UI.ColorPickerSheet.Show(Sheets, start, received ? "Received bubble colour" : "Sent bubble colour", S.RecentBubbleColours);
                if (hex is null)
                {
                    // Cancelled: back to what was chosen before.
                    receivedChips?.Select(Array.IndexOf(ReceivedChoices, S.ReceivedBubbles), false);
                    sentChips?.Select(Array.IndexOf(SentChoices, S.SentBubbles), false);
                    return;
                }
                S.RecentBubbleColours = Arctolite.Core.Tints.ColorMath.AddRecent(S.RecentBubbleColours, hex);
                if (received) { S.ReceivedCustomColour = hex; S.ReceivedBubbles = ReceivedBubbleColour.Custom; }
                else { S.SentCustomColour = hex; S.SentBubbles = SentBubbleColour.Custom; }
                Changed();
            }

            var rl = Text("Received (other people)", 15, weight: FontWeights.SemiBold);
            s.Children.Add(rl);
            receivedChips = new ChoiceChips(ReceivedChoices.Select(c => BubbleDefaults.Label(c) + (c == ReceivedBubbleColour.Custom ? "…" : c == BubbleDefaults.Received ? " (default)" : "")).ToList(),
                Math.Max(0, Array.IndexOf(ReceivedChoices, S.ReceivedBubbles))) { Margin = new Thickness(0, 4, 0, 4) };
            receivedChips.SelectionChanged += i =>
            {
                var c = ReceivedChoices[i];
                if (c == ReceivedBubbleColour.Custom) { PickCustom(true); return; }
                S.ReceivedBubbles = c;
                Changed();
            };
            s.Children.Add(receivedChips);
            var rh = Text("Accent follows your " + Brand.Name + " accent, tinted if it would look like your own bubbles.", 13, sub: true, wrap: true);
            rh.Margin = new Thickness(0, 0, 0, 12);
            s.Children.Add(rh);

            var sl = Text("Sent (you)", 15, weight: FontWeights.SemiBold);
            s.Children.Add(sl);
            sentChips = new ChoiceChips(SentChoices.Select(c => BubbleDefaults.Label(c) + (c == SentBubbleColour.Custom ? "…" : c == BubbleDefaults.Sent ? " (default)" : "")).ToList(),
                Math.Max(0, Array.IndexOf(SentChoices, S.SentBubbles))) { Margin = new Thickness(0, 4, 0, 4) };
            sentChips.SelectionChanged += i =>
            {
                var c = SentChoices[i];
                if (c == SentBubbleColour.Custom) { PickCustom(false); return; }
                S.SentBubbles = c;
                Changed();
            };
            s.Children.Add(sentChips);
            var sh = Text("iMessage blue / SMS green colours each message by how it was sent, like an iPhone.", 13, sub: true, wrap: true);
            sh.Margin = new Thickness(0, 0, 0, 12);
            s.Children.Add(sh);

            var ok = new GlassButton(null, "Done", accent: true) { MinWidth = 120 };
            ok.Click += () => done(true);
            s.Children.Add(SheetHost.Buttons(ok));
            return new ScrollViewer { Content = s, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly, Focusable = false, MaxHeight = 640 };
        }, 600);
    }

    void ShowDeviceMenu()
    {
        var items = MessagesStore.Devices.Select(d => new MenuItemSpec(d.Id == MessagesStore.Device?.Id ? Glyph.Check : "", d.Name + (d.Kind == PhoneKind.IPhone && !d.Name.Contains("iPhone", StringComparison.OrdinalIgnoreCase) ? " (iPhone)" : ""),
            () => { CloseChat(); MessagesStore.SelectDevice(d.Id); }, Hint: d.LastWriteUtc > DateTime.MinValue ? "Updated " + d.LastWriteUtc.ToLocalTime().ToString("g") : null)).ToList();
        ShowMenu(items, Actions.Children.OfType<FrameworkElement>().LastOrDefault(), "Phone");
    }

    // ───────── iPhone and diagnostics ─────────

    /// <summary>What Phone Link for iPhone can't do (Microsoft's own limits), said plainly.</summary>
    internal const string IPhoneLimits =
        "Phone Link for iPhone works over Bluetooth and has limits Messages can't get around: it only has messages sent and received while the iPhone " +
        "was connected to this PC (no older history), it doesn't show group conversations, and it doesn't send or show pictures, videos or other media. " +
        "iMessage features such as reactions and effects don't come through.";

    /// <summary>What Messages found (no message text, numbers or names), with a button to copy it for a bug report.</summary>
    async Task ShowDiagnostics()
    {
        if (Sheets.IsOpen) return;
        var box = new TextBox
        {
            IsReadOnly = true, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = Theme.Fs(12),
            Foreground = P.Text, Background = MessagesUi.Field(P), BorderBrush = P.Line, BorderThickness = new Thickness(1), Padding = new Thickness(10),
            Text = "Looking at Phone Link…", VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Height = Math.Max(240, Math.Min(460, ActualHeight - 260)),
        };
        AutomationProperties.SetName(box, "Diagnostics");
        string report = "";
        var copy = new GlassButton(Glyph.Copy, "Copy diagnostics", accent: true) { IsEnabled = false };
        var shown = Sheets.Show<bool?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("Diagnostics", "What Messages can see of Phone Link. It holds no message text, phone numbers or names: copy it and send it if Messages still doesn't work."));
            s.Children.Add(box);
            var close = new GlassButton(null, "Close");
            close.Click += () => done(null);
            copy.Click += () => { if (report.Length == 0) return; PhoneLinkSender.CopyToClipboard(report); Toast("Diagnostics copied."); };
            s.Children.Add(SheetHost.Buttons(close, copy));
            return s;
        }, 720);
        try
        {
            var d = await MessagesStore.Diagnose();
            report = d.ToText();
        }
        catch (Exception ex) { report = "Diagnostics failed: " + PhoneLinkDiagnostics.Scrub(ex.Message); }
        box.Text = report;
        copy.IsEnabled = true;
        await shown;
    }

    // ───────── setup ─────────

    void BuildSetup()
    {
        _setup.Children.Clear();
        var state = MessagesStore.State;
        bool installed = MessagesApp.PackageInstalled;
        bool running = MessagesApp.PhoneLinkRunning;
        var s = new StackPanel { MaxWidth = 620, Margin = new Thickness(24, 8, 24, 24) };
        var icon = Ui.Icon("", 52, MessagesUi.Blue(P));
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        s.Children.Add(icon);
        var title = Text(state == PhoneLinkState.Ready ? "Phone Link is set up" : "Set up Phone Link", 26, weight: FontWeights.Bold);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        title.Margin = new Thickness(0, 12, 0, 6);
        s.Children.Add(title);
        // Encrypted databases (newer Phone Link builds) are read like an iPhone's: off Phone Link's window.
        bool encrypted = MessagesStore.DatabasesEncrypted;
        bool iphone = MessagesStore.Device?.Kind == PhoneKind.IPhone || encrypted && MessagesStore.Device?.Kind != PhoneKind.Android;
        var intro = Text("Messages shows the texts that Microsoft Phone Link syncs from your phone (Android, or iPhone), and sends through Phone Link. " +
                         "It's unofficial: Phone Link must be set up and running, and a Phone Link update could stop it working.", 15, sub: true, wrap: true);
        intro.TextAlignment = TextAlignment.Center;
        intro.Margin = new Thickness(0, 0, 0, 18);
        s.Children.Add(intro);

        s.Children.Add(Step(1, "Install Phone Link", installed ? "Installed." : "Get Phone Link from the Microsoft Store (it comes with most Windows 11 PCs).",
            installed, installed ? null : ("Open Microsoft Store", MessagesApp.OpenStore)));
        bool paired = state is PhoneLinkState.NoMessages or PhoneLinkState.Ready;
        s.Children.Add(Step(2, "Pair your phone", paired
                ? (MessagesStore.Devices.Count > 1 ? $"{MessagesStore.Devices.Count} phones paired." : "Paired" + (MessagesStore.Device is { } d ? ": " + d.Name + (d.Kind == PhoneKind.IPhone ? " (iPhone)" : d.Kind == PhoneKind.Android ? " (Android)" : "") + "." : "."))
                : "Open Phone Link and choose Android (scan the QR code with the Link to Windows app) or iPhone (pair over Bluetooth).",
            paired, paired ? null : ("Open Phone Link", MessagesApp.OpenPhoneLink)));
        bool synced = state == PhoneLinkState.Ready;
        s.Children.Add(Step(3, "Let Phone Link see your messages", synced
                ? $"{MessagesStore.Data?.Conversations.Count ?? 0} conversations" + (MessagesStore.Source == MessageSource.PhoneLinkWindow ? " read from Phone Link's window." : " synced.")
                : iphone
                    ? "On the iPhone, open Settings › Bluetooth, tap ⓘ next to your PC and switch on Show Notifications and Sync Contacts. Then keep Phone Link open on its Messages page " +
                      "(behind other windows is fine; minimised, it may show Messages nothing): " +
                      (encrypted
                          ? "this version of Phone Link encrypts its files, so Messages can't read them and reads your conversations from Phone Link's window while you have Messages open."
                          : "Phone Link doesn't keep iPhone messages in a file Messages can read, so Messages reads them from Phone Link's window while you have Messages open.") +
                      (MessagesStore.WindowProblem is { } wp ? "\n\nRight now: " + wp : "")
                    : encrypted
                    ? "This version of Phone Link encrypts its files, so Messages can't read them. Keep Phone Link open on its Messages page (behind other windows is fine; minimised, it may show Messages nothing): " +
                      "Messages then reads your conversations from Phone Link's window while you have Messages open." +
                      (MessagesStore.WindowProblem is { } wp2 ? "\n\nRight now: " + wp2 : "")
                    : "On the phone, allow Link to Windows to read SMS (Settings › Apps › Link to Windows › Permissions › SMS). Then open Messages in Phone Link once so it syncs.",
            synced, synced ? null : ("Open Phone Link", MessagesApp.OpenPhoneLink)));
        s.Children.Add(Step(4, "Keep Phone Link running", running
                ? "Phone Link is running. Keep it allowed to run in the background (Settings › Apps › Installed apps › Phone Link › Advanced options) for new messages and sending."
                : "Phone Link isn't running now. New messages only arrive and sending only works while it runs.",
            running, running ? null : ("Open Phone Link", MessagesApp.OpenPhoneLink)));

        if (iphone || MessagesStore.Devices.Any(dv => dv.Kind == PhoneKind.IPhone))
        {
            var lim = new StackPanel();
            lim.Children.Add(Text("About iPhone messages", 15, weight: FontWeights.SemiBold));
            var lt = Text(IPhoneLimits, 14, sub: true, wrap: true);
            lt.Margin = new Thickness(0, 4, 0, 0);
            lim.Children.Add(lt);
            var card = Card(lim, 16, new Thickness(16, 12, 16, 14));
            card.Margin = new Thickness(0, 4, 0, 10);
            s.Children.Add(card);
        }
        if (MessagesStore.Problem is { } problem)
        {
            var pr = Text("Last read failed: " + problem, 13, sub: true, wrap: true);
            pr.Margin = new Thickness(4, 6, 4, 0);
            s.Children.Add(pr);
        }
        var again = new GlassButton(Glyph.Refresh, "Check again", accent: true);
        again.Click += () => { _ = MessagesStore.Refresh(rescan: true); CheckHealth(); };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 18, 0, 0) };
        if (state == PhoneLinkState.Ready)
        {
            var done = new GlassButton(null, "Done");
            done.Margin = new Thickness(0, 0, 10, 0);
            done.Click += () => { _showSetup = false; Render(); };
            buttons.Children.Add(done);
        }
        buttons.Children.Add(again);
        var diag = new GlassButton(Glyph.Info, "Diagnostics") { Margin = new Thickness(10, 0, 0, 0) };
        diag.Click += () => _ = ShowDiagnostics();
        buttons.Children.Add(diag);
        s.Children.Add(buttons);
        _setup.Children.Add(new ScrollViewer { Content = s, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly });
    }

    FrameworkElement Step(int n, string title, string text, bool done, (string Text, Action Act)? button)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        var badge = new Grid { Width = 34, Height = 34, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 14, 0) };
        badge.Children.Add(new Ellipse { Fill = done ? new SolidColorBrush(Color.FromRgb(0x34, 0xC7, 0x59)) : MessagesUi.Blue(P) });
        var mark = done ? Ui.Icon(Glyph.Check, 15, Brushes.White) : Ui.Text(n.ToString(), 15, Brushes.White, FontWeights.Bold);
        mark.HorizontalAlignment = HorizontalAlignment.Center;
        mark.VerticalAlignment = VerticalAlignment.Center;
        badge.Children.Add(mark);
        g.Children.Add(badge);
        var s = new StackPanel();
        s.Children.Add(Text(title, 17, weight: FontWeights.SemiBold));
        var t = Text(text, 14, sub: true, wrap: true);
        t.Margin = new Thickness(0, 2, 0, 0);
        s.Children.Add(t);
        if (button is { } b)
        {
            // The step's action is the thing to do next: an accent button, with the shared accent glow (it follows the
            // global Accent glow switch by itself).
            var gb = new GlassButton(b.Text == "Open Phone Link" ? Glyph.Open : null, b.Text, accent: true) { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 0) };
            gb.Click += b.Act;
            s.Children.Add(gb);
        }
        Grid.SetColumn(s, 1);
        g.Children.Add(s);
        var card = Card(g, 16, new Thickness(16, 14, 16, 14));
        card.Margin = new Thickness(0, 0, 0, 10);
        return card;
    }
}
