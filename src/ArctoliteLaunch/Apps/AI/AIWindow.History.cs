using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Arctolite.Core.Apps.AI;
using Arctolite.Services;
using Arctolite.UI.Apps.News;

namespace Arctolite.UI.Apps.AI;

/// <summary>
/// The history pane: conversations (pinned first, then by day), search over every message, folders and tags (chips
/// at the top filter by them), rename, pin, move, tag, export, delete.
/// </summary>
internal sealed partial class AIWindow
{
    IReadOnlyList<AIConversation> _conversations = Array.Empty<AIConversation>();
    IReadOnlyList<(AIConversation Conversation, string Snippet)>? _searchHits;
    string _historyQuery = "";
    /// <summary>Deleted rows wait a few seconds (for Undo) before they're removed from the store.</summary>
    readonly Dictionary<long, DispatcherTimer> _pendingDeletes = new();
    /// <summary>The folder / tag the list is filtered by (null = any).</summary>
    string? _folderFilter, _tagFilter;
    IReadOnlyList<string> _knownFolders = Array.Empty<string>();
    StackPanel _historyFilters = new();
    ScrollViewer _historyFilterScroll = new();

    void BuildHistoryPane()
    {
        var text = _historySearch.Text;
        _historySearch = new GlassTextBox("Search chats", text, 15);
        _historySearch.Box.Foreground = P.Text;
        _historySearch.Box.CaretBrush = P.Text;
        if (_historySearch.Children[0] is Border f) { f.Background = P.Card; f.BorderBrush = P.Line; }
        if (_historySearch.Children[1] is TextBlock ph) ph.Foreground = P.SubText;
        _historySearch.Box.TextChanged += (_, _) =>
        {
            _historyQuery = _historySearch.Text.Trim();
            _searchDebounce.Run(RefreshHistory);
        };
        _historySearch.Box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && _historySearch.Text.Length > 0) { _historySearch.Text = ""; e.Handled = true; }
            else if (e.Key == Key.Down) { _historyList.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)); e.Handled = true; }
        };

        var newChat = new GlassButton("", "New chat") { HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 0, 0, 10) };
        newChat.SetRest(P.Card);
        newChat.BorderBrush = P.Line;
        newChat.SetForeground(P.Text);
        newChat.Click += NewChat;

        var top = new StackPanel { Margin = new Thickness(14, 2, 14, 8) };
        top.Children.Add(newChat);
        top.Children.Add(_historySearch);
        _historyFilters = new StackPanel { Orientation = Orientation.Horizontal };
        AutomationProperties.SetName(_historyFilters, "Filter chats by folder or tag");
        _historyFilterScroll = new ScrollViewer
        {
            Content = _historyFilters, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            PanningMode = PanningMode.HorizontalOnly, Focusable = false, Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed,
        };
        HorizontalScroll.Enable(_historyFilterScroll); // touch, touchpad swipes, wheel and Shift+wheel
        top.Children.Add(_historyFilterScroll);

        _historyList = new StackPanel { Margin = new Thickness(8, 0, 8, 24) };
        var scroll = new ScrollViewer { Content = _historyList, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly, Focusable = false };
        scroll.ManipulationBoundaryFeedback += (_, e) => e.Handled = true;

        var dock = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        dock.Children.Add(top);
        dock.Children.Add(scroll);
        _historyPane = new Border { Child = dock, BorderBrush = P.Line, BorderThickness = new Thickness(0, 0, 1, 0), Padding = new Thickness(0, 4, 0, 0) };
        AutomationProperties.SetName(_historyPane, "Chats");
    }

    void FocusHistorySearch()
    {
        if (_narrow) ShowDrawer(true);
        else if (!Prefs.HistoryOpen) { Prefs.HistoryOpen = true; UpdateNarrow(force: true); }
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => { _historySearch.Box.Focus(); _historySearch.Box.SelectAll(); });
    }

    /// <summary>Reads the list (or the search results) from the store on a worker thread, then draws it.</summary>
    async void RefreshHistory()
    {
        int version = ++_historyVersion;
        var q = _historyQuery;
        var store = _engine.Store;
        try
        {
            if (q.Length > 0)
            {
                var hits = await Task.Run(() => store.Search(q, 60));
                if (version != _historyVersion) return;
                _searchHits = hits;
            }
            else
            {
                var (list, folders) = await Task.Run(() => (store.Conversations(300), store.Folders()));
                if (version != _historyVersion) return;
                _conversations = list;
                _knownFolders = folders;
                _searchHits = null;
            }
            if (_conversationId != 0 && _conversations.FirstOrDefault(c => c.Id == _conversationId) is { } cur && cur.Title != _conversationTitle)
            {
                _conversationTitle = cur.Title;
                SetSubtitle(cur.Title);
            }
            RenderHistory();
        }
        catch (Exception ex) { Log.Warn("AI history: " + ex.Message); }
    }

    void RenderHistory()
    {
        _historyList.Children.Clear();
        RenderHistoryFilters();
        bool filtered = _folderFilter is not null || _tagFilter is not null;
        string where = FilterName();
        if (_searchHits is { } hits)
        {
            var shownHits = hits.Where(h => !_pendingDeletes.ContainsKey(h.Conversation.Id) && HistoryFilter.Apply(new[] { h.Conversation }, _folderFilter, _tagFilter).Count > 0).ToList();
            if (shownHits.Count == 0) { _historyList.Children.Add(Note($"Nothing found for “{_historyQuery}”{(filtered ? " in " + where : "")}.")); return; }
            _historyList.Children.Add(Header($"{shownHits.Count} {(shownHits.Count == 1 ? "chat" : "chats")}{(filtered ? " in " + where : "")}"));
            foreach (var (c, snippet) in shownHits) _historyList.Children.Add(Row(c, snippet));
            return;
        }
        var list = HistoryFilter.Apply(_conversations.Where(c => !_pendingDeletes.ContainsKey(c.Id)), _folderFilter, _tagFilter);
        if (list.Count == 0)
        {
            _historyList.Children.Add(Note(filtered ? $"No chats in {where}." : "Your chats will appear here. They're saved on this PC only."));
            return;
        }
        string? group = null;
        foreach (var c in list.OrderByDescending(c => c.Pinned).ThenByDescending(c => c.Updated))
        {
            var g = c.Pinned ? "Pinned" : Group(c.Updated);
            if (g != group) { group = g; _historyList.Children.Add(Header(g)); }
            _historyList.Children.Add(Row(c, null));
        }
    }

    static string Group(DateTimeOffset when)
    {
        var d = when.LocalDateTime.Date;
        var today = DateTime.Today;
        if (d == today) return "Today";
        if (d == today.AddDays(-1)) return "Yesterday";
        if (d > today.AddDays(-7)) return "Previous 7 days";
        if (d > today.AddDays(-30)) return "Previous 30 days";
        return d.Year == today.Year ? d.ToString("MMMM") : d.ToString("MMMM yyyy");
    }

    TextBlock Header(string text)
    {
        var t = Ui.Text(text, 12.5, P.SubText, FontWeights.SemiBold);
        t.Margin = new Thickness(12, 14, 0, 6);
        return t;
    }

    TextBlock Note(string text)
    {
        var t = Ui.Text(text, 14, P.SubText, wrap: true);
        t.Margin = new Thickness(12, 16, 12, 0);
        return t;
    }

    FrameworkElement Row(AIConversation c, string? snippet)
    {
        bool current = c.Id == _conversationId;
        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var titleRow = new DockPanel();
        if (c.Pinned)
        {
            var pin = Ui.Icon(Glyph.Pin, 12, P.SubText);
            pin.Margin = new Thickness(6, 0, 0, 0);
            DockPanel.SetDock(pin, Dock.Right);
            titleRow.Children.Add(pin);
        }
        var title = Ui.Text(string.IsNullOrWhiteSpace(c.Title) ? "New chat" : c.Title, 14.5, P.Text, current ? FontWeights.SemiBold : FontWeights.Normal);
        titleRow.Children.Add(title);
        stack.Children.Add(titleRow);
        var label = HistoryFilter.Label(c);
        if (label.Length > 0)
        {
            var l = Ui.Text(label, 12, P.SubText);
            l.TextTrimming = TextTrimming.CharacterEllipsis;
            l.Margin = new Thickness(0, 2, 0, 0);
            stack.Children.Add(l);
        }
        if (snippet is not null)
        {
            var s = Ui.Text(snippet, 12.5, P.SubText, wrap: true);
            s.MaxHeight = Theme.Fs(12.5) * 2.8;
            s.TextTrimming = TextTrimming.CharacterEllipsis;
            s.Margin = new Thickness(0, 3, 0, 0);
            stack.Children.Add(s);
        }
        // "⋯" on the right: the same menu as right-click or press-and-hold (shown on hover, always after touch).
        var line = new DockPanel();
        GlassButton? more = null;
        more = ChatUi.MoreButton(P, "Chat actions", null, a => RowMenu(c, a));
        more.VerticalAlignment = VerticalAlignment.Center;
        more.Margin = new Thickness(4, -6, -6, -6);
        DockPanel.SetDock(more, Dock.Right);
        line.Children.Add(more);
        line.Children.Add(stack);
        var content = new Border { Child = line, Padding = new Thickness(12, 10, 12, 10), MinHeight = 48, CornerRadius = new CornerRadius(12), Background = current ? P.CardHover : Brushes.Transparent };
        InputMode.RevealOnHover(content, more);
        var row = new SwipeRow(content, Brushes.Transparent,
            right: new SwipeSpec(Glyph.Pin, c.Pinned ? "Unpin" : "Pin", Color.FromRgb(0xFF, 0x9F, 0x0A), () => SetPinned(c, !c.Pinned)),
            left: new SwipeSpec(Glyph.Delete, "Delete", Color.FromRgb(0xFF, 0x3B, 0x30), () => DeleteConversation(c)))
        {
            Margin = new Thickness(0, 1, 0, 1),
        };
        row.ClipToBounds = true;
        AutomationProperties.SetName(row, (c.Pinned ? "Pinned. " : "") + c.Title + (label.Length > 0 ? ". " + label : "") + (current ? ". Open" : ""));
        content.MouseEnter += (_, _) => { if (c.Id != _conversationId) content.Background = P.Card; };
        content.MouseLeave += (_, _) => content.Background = c.Id == _conversationId ? P.CardHover : Brushes.Transparent;
        row.Tapped += () => _ = LoadConversation(c);
        row.MenuRequested += anchor => RowMenu(c, anchor);
        return row;
    }

    void RowMenu(AIConversation c, FrameworkElement anchor) => ShowMenu(new[]
    {
        new MenuItemSpec(Glyph.Rename, "Rename", () => _ = Rename(c)),
        new MenuItemSpec(Glyph.Pin, c.Pinned ? "Unpin" : "Pin", () => SetPinned(c, !c.Pinned)),
        new MenuItemSpec(Glyph.Folder, "Move to folder…", () => _ = MoveToFolder(c), Hint: string.IsNullOrWhiteSpace(c.Folder) ? null : c.Folder),
        new MenuItemSpec(TagGlyph, "Tags…", () => _ = EditTags(c), Hint: c.Tags.Count > 0 ? string.Join(", ", c.Tags) : null),
        new MenuItemSpec(Glyph.Upload, "Export…", () => _ = ExportConversation(c)),
        new MenuItemSpec("-", "-", null),
        new MenuItemSpec(Glyph.Delete, "Delete", () => DeleteConversation(c), Danger: true),
    }, anchor, c.Title);

    async Task Rename(AIConversation c)
    {
        var name = await Sheets.Prompt("Rename chat", "Name", c.Title, "Rename");
        if (string.IsNullOrWhiteSpace(name) || name.Trim() == c.Title) return;
        var store = _engine.Store;
        try { await Task.Run(() => store.Rename(c.Id, name.Trim())); }
        catch (Exception ex) { Toast("Couldn't rename: " + ex.Message); return; }
        if (c.Id == _conversationId) { _conversationTitle = name.Trim(); SetSubtitle(_conversationTitle); }
        RefreshHistory();
    }

    async void SetPinned(AIConversation c, bool pinned)
    {
        var store = _engine.Store;
        try { await Task.Run(() => store.SetPinned(c.Id, pinned)); }
        catch (Exception ex) { Toast("Couldn't change that: " + ex.Message); return; }
        RefreshHistory();
    }

    void DeleteConversation(AIConversation c)
    {
        if (_pendingDeletes.ContainsKey(c.Id)) return;
        if (c.Id == _conversationId) NewChat();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
        timer.Tick += (_, _) => { timer.Stop(); CommitDelete(c.Id); };
        _pendingDeletes[c.Id] = timer;
        timer.Start();
        RenderHistory();
        Toast("Chat deleted", "Undo", () =>
        {
            if (_pendingDeletes.Remove(c.Id, out var t)) t.Stop();
            RenderHistory();
        });
    }

    void CommitDelete(long id)
    {
        if (!_pendingDeletes.Remove(id, out var t)) return;
        t.Stop();
        var store = _engine.Store;
        _ = Task.Run(() =>
        {
            try { store.Delete(id); }
            catch (Exception ex) { Log.Warn("AI delete chat: " + ex.Message); }
        });
    }

    /// <summary>Deletes still waiting for Undo happen now (the window is closing).</summary>
    void FlushDeletes()
    {
        var store = _engine.Store;
        foreach (var (id, t) in _pendingDeletes.ToList())
        {
            t.Stop();
            try { store.Delete(id); } catch (Exception ex) { Log.Warn("AI delete chat: " + ex.Message); }
        }
        _pendingDeletes.Clear();
    }

    // ───────── folders and tags ─────────

    const string TagGlyph = "\uE8EC";

    string FilterName()
    {
        var parts = new List<string>();
        if (_folderFilter is not null) parts.Add("“" + _folderFilter + "”");
        if (_tagFilter is not null) parts.Add("#" + _tagFilter);
        return string.Join(" with ", parts);
    }

    /// <summary>The chips at the top of the history: All, each folder, each tag. Hidden while there are none.</summary>
    void RenderHistoryFilters()
    {
        _historyFilters.Children.Clear();
        var folders = HistoryFilter.Folders(_conversations, _knownFolders);
        var tags = HistoryFilter.Tags(_conversations);
        if (_folderFilter is not null && !folders.Contains(_folderFilter, StringComparer.CurrentCultureIgnoreCase)) _folderFilter = null;
        if (_tagFilter is not null && !tags.Contains(_tagFilter, StringComparer.CurrentCultureIgnoreCase)) _tagFilter = null;
        _historyFilterScroll.Visibility = folders.Count + tags.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (folders.Count + tags.Count == 0) return;

        void Chip(string? glyph, string text, bool on, Action act, string name)
        {
            var b = new GlassButton(glyph, text, glyphSize: 12) { MinHeight = 44, Margin = new Thickness(0, 0, 6, 0) };
            if (on) b.SetAccent(true);
            else { b.SetRest(P.Card); b.BorderBrush = P.Line; b.SetForeground(P.Text); }
            AutomationProperties.SetName(b, name + (on ? ", selected" : ""));
            AutomationProperties.SetItemStatus(b, on ? "Selected" : "");
            b.Click += act;
            _historyFilters.Children.Add(b);
        }
        Chip(null, "All", _folderFilter is null && _tagFilter is null, () => { _folderFilter = null; _tagFilter = null; RenderHistory(); }, "All chats");
        foreach (var f in folders)
        {
            var folder = f;
            bool on = string.Equals(_folderFilter, folder, StringComparison.CurrentCultureIgnoreCase);
            Chip(Glyph.Folder, folder, on, () => { _folderFilter = on ? null : folder; RenderHistory(); }, "Folder " + folder);
        }
        foreach (var t in tags)
        {
            var tag = t;
            bool on = string.Equals(_tagFilter, tag, StringComparison.CurrentCultureIgnoreCase);
            Chip(null, "#" + tag, on, () => { _tagFilter = on ? null : tag; RenderHistory(); }, "Tag " + tag);
        }
    }

    async Task MoveToFolder(AIConversation c)
    {
        var folders = HistoryFilter.Folders(_conversations, _knownFolders).Where(f => !string.Equals(f, c.Folder, StringComparison.CurrentCultureIgnoreCase)).ToList();
        var options = folders.Select(f => (Glyph.Folder, f)).ToList();
        options.Add((Glyph.Add, "New folder…"));
        bool inFolder = !string.IsNullOrWhiteSpace(c.Folder);
        if (inFolder) options.Add((Glyph.Close, "Take out of “" + c.Folder + "”"));
        int pick = await Sheets.Pick("Move to folder", options, string.IsNullOrWhiteSpace(c.Title) ? null : c.Title);
        if (pick < 0) return;
        string folder;
        if (pick < folders.Count) folder = folders[pick];
        else if (pick == folders.Count)
        {
            var name = await Sheets.Prompt("New folder", "Folder name, like Work or Recipes", "", "Move");
            if (string.IsNullOrWhiteSpace(name)) return;
            folder = name.Trim();
            if (folder.Length > 40) folder = folder[..40].Trim();
        }
        else folder = "";
        var store = _engine.Store;
        try { await Task.Run(() => store.SetFolder(c.Id, folder)); }
        catch (Exception ex) { Toast("Couldn't move it: " + ex.Message); return; }
        Toast(folder.Length == 0 ? "Taken out of its folder" : "Moved to " + folder);
        RefreshHistory();
    }

    async Task EditTags(AIConversation c)
    {
        var text = await Sheets.Prompt("Tags", "Tags, separated by commas (like work, ideas)", HistoryFilter.TagsText(c.Tags), "Save");
        if (text is null) return;
        var tags = HistoryFilter.ParseTags(text);
        var store = _engine.Store;
        try { await Task.Run(() => store.SetTags(c.Id, tags)); }
        catch (Exception ex) { Toast("Couldn't save the tags: " + ex.Message); return; }
        RefreshHistory();
    }
}
