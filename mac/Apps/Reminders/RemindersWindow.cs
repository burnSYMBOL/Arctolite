using System.Globalization;
using Arctolite.Core.Apps.Reminders;
using Arctolite.Services;
using Arctolite.UI.Apps.Calendar;

namespace Arctolite.UI.Apps.Reminders;

/// <summary>
/// One Arctolite Reminders window: smart lists and your lists at the left, the chosen list at the right (one at a
/// time on a narrow window), quick add at the bottom. Swipe a reminder right to complete it, left to flag or delete
/// it; drag the handle to reorder, or onto a list to move it there. ⌘-click or Select chooses several.
/// ⌘N new reminder, ⌘F search, ⇧⌘N new list, ⌘1–6 the smart lists, ⌘Z takes the last change back.
/// </summary>
public sealed partial class RemindersWindow : AppWindow
{
    static RemindersData D => RemindersApp.Data;
    static RemindersSettings S => RemindersApp.Settings;

    static readonly (SmartList list, string name, string glyph, string color)[] Smart =
    {
        (SmartList.Today, "Today", "", "#007AFF"),
        (SmartList.Scheduled, "Scheduled", "", "#FF3B30"),
        (SmartList.All, "All", "", "#5E5E63"),
        (SmartList.Flagged, "Flagged", "", "#FF9500"),
        (SmartList.Anytime, "Anytime", "sf:tray", "#30B0C7"),
        (SmartList.Completed, "Completed", "", "#8E8E93"),
    };

    static readonly string[] ListIcons =
    {
        "", "", "", "", "", "", "", "", "", "", "", "",
        "", "", "", "", "", "", "", "", "", "", "", "",
    };

    readonly Grid _split = new();
    readonly StackPanel _sidebarOuter = new() { Margin = new Thickness(16, 0, 16, 16) };
    readonly StackPanel _sidebar = new();
    readonly ScrollViewer _sidebarScroll;
    readonly Grid _content = new();
    readonly SwipeScroller _scroll = new() { Padding = new Thickness(12, 0, 20, 12) };
    readonly StackPanel _rows = new();
    readonly GlassTextBox _quick = new("New reminder — try “Call mom tomorrow at 5pm every week #family”", "", 16);
    readonly TextBlock _quickHint = Ui.Text("", 13);
    readonly GlassTextBox _searchBox = new("Search", "", 15);
    readonly HashSet<string> _justCompleted = new();
    readonly GlassButton _back;
    bool _narrow, _showContent = true, _dirty;

    public RemindersWindow() : base(RemindersApp.Info, RemindersApp.Settings.Look, 1100, 760)
    {
        _split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(320) });
        _split.ColumnDefinitions.Add(new ColumnDefinition());
        _sidebarOuter.Children.Add(_searchBox);
        _sidebarOuter.Children.Add(_sidebar);
        _sidebarScroll = new ScrollViewer { Content = _sidebarOuter, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        _split.Children.Add(_sidebarScroll);
        Grid.SetColumn(_content, 1);
        _split.Children.Add(_content);
        Body.Children.Add(_split);

        _content.RowDefinitions.Add(new RowDefinition());
        _content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _scroll.Content = _rows;
        _scroll.SwipeTargetAt = p => (_scroll.InputHitTest(p) as Visual)?.FindAncestorOfType<ReminderRow>(true);
        _content.Children.Add(_scroll);
        var quickBar = new StackPanel { Margin = new Thickness(20, 6, 20, 16) };
        // The shared accent glow round the quick-add field: subtle while idle, full while you type in it.
        quickBar.Children.Add(new GlowFrame(_quick, 12) { IdleOpacity = 0.4 });
        _quickHint.Margin = new Thickness(6, 6, 0, 0);
        _quickHint.Visibility = Visibility.Collapsed;
        quickBar.Children.Add(_quickHint);
        Grid.SetRow(quickBar, 1);
        _content.Children.Add(quickBar);
        _quick.Box.TextChanged += (_, _) => UpdateQuickHint();
        _quick.Box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; QuickAdd(); } };
        _quick.Box.PastingFromClipboard += (_, e) => { e.Handled = true; _ = PasteInto(); };
        quickBar.Children.Add(_selectBar);
        _quickBar = quickBar;

        _searchBox.Margin = new Thickness(0, 0, 0, 14);
        _searchBox.Box.TextChanged += (_, _) =>
        {
            if (_searchBox.Text.Trim().Length == 0 && S.Selected != "search") return;
            StopSelecting(false);
            S.Selected = _searchBox.Text.Trim().Length > 0 ? "search" : "smart:Today";
            BuildContent();
            BuildSidebar();
            if (_narrow && _searchBox.Text.Trim().Length > 0 && !_searchBox.Box.IsKeyboardFocusWithin) ShowContent();
        };
        _searchBox.Box.KeyDown += (_, e) => { if (e.Key == Key.Enter) ShowContent(); };

        Bar = new MenuBar(() => Sheets.IsOpen)
            .Add("File", new("New Reminder", () => { if (_quick.IsVisible == false) Select("smart:Today"); ShowContent(); _quick.Box.Focus(); }, Key.N), new("New List…", () => _ = EditList(null), Key.N, KeyModifiers.Meta | KeyModifiers.Shift),
                new("Import…", () => _ = PickImport(), Key.O), new("Export All as .ics…", () => _ = Export(null), Key.E), new("-"), new("Share List…", ShareShown), new("Print List…", PrintShown, Key.P))
            .Add("Edit", new("Undo", () => { if (Typing) (FocusManager?.GetFocusedElement() as TextBox)?.Undo(); else UndoLast(); }, Key.Z), new("Redo", () => { if (Typing) (FocusManager?.GetFocusedElement() as TextBox)?.Redo(); else if (!RemindersApp.Redo()) Toast("Nothing to redo"); }, Key.Z, KeyModifiers.Meta | KeyModifiers.Shift), new("-"), new("Select Reminders", () => StartSelecting(null), Key.L), new("-"), new("Change Title", () => { if (AtRow is { } r) Rename(r.What); else Toast("Choose a reminder with ↑ and ↓ first."); }), new("Details…", () => { if (AtRow is { } r) _ = EditReminder(r.What); else Toast("Choose a reminder with ↑ and ↓ first."); }, Key.I))
            .Add("View", new("Find", () => { if (_narrow) { _showContent = false; Layout(); } _searchBox.Box.Focus(); _searchBox.Box.SelectAll(); }, Key.F), new("Today", () => Select("smart:Today"), Key.D1), new("Scheduled", () => Select("smart:Scheduled"), Key.D2), new("All", () => Select("smart:All"), Key.D3), new("Flagged", () => Select("smart:Flagged"), Key.D4), new("Anytime", () => Select("smart:Anytime"), Key.D5), new("Completed", () => Select("smart:Completed"), Key.D6), new("Recently Deleted", () => Select("smart:Deleted")));

        _back = IconButton(Glyph.ChevronLeft, "Lists", () => { _showContent = false; Layout(); });
        _back.Margin = new Thickness(0, 0, 8, 0);
        Leading.Children.Add(_back);
        AddAction(Glyph.Add, "New list (⇧⌘N)", () => _ = EditList(null));
        AddAction(Glyph.More, "More", () => MoreMenu());

        Action changed = () => { if (!IsVisible) _dirty = true; else if (!Sheets.IsOpen) Refresh(); else _dirty = true; };
        Sheets.AllClosed += () => { if (_dirty) { _dirty = false; Refresh(); } AskApple(); };
        AddHandler(DragDrop.DropEvent, (_, e) => { if (Sheets.IsOpen) return; if (Avalonia.Input.DataTransferExtensions.TryGetText(e.DataTransfer) is { Length: > 0 } t) { e.Handled = true; AddLines(t); } });
        DragDrop.SetAllowDrop(this, true);
        RemindersApp.Changed += changed;
        Notices.LeaveChanged += changed;
        Closed += (_, _) => { RemindersApp.Changed -= changed; Notices.LeaveChanged -= changed; };
        LookChanged += Refresh;
        SizeChanged += (_, _) => Layout();
        AddHandler(KeyDownEvent, (_, e) => { if (e.Handled) return; if (e.Key == Key.Escape && _selecting && !Sheets.IsOpen && !Menu.IsOpen) { e.Handled = true; StopSelecting(); return; } if (e.Key == Key.Z && Typing && e.KeyModifiers.HasFlag(KeyModifiers.Meta)) return; if (RowKey(e)) { e.Handled = true; return; } Bar.Handle(e); }, RoutingStrategies.Tunnel);
        Activated += (_, _) => { Notices.Look(); AppleSync.Later(); if (!Sheets.IsOpen) Refresh(); }; // another day, or something overdue by now
        Refresh();
    }

    public void BringForward()
    {
        if (!IsVisible) { Linger.Show(); Refresh(); return; }
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }
    public void ShowToday() => Select("smart:Today");

    /// <summary>The menu bar and its ⌘ keys.</summary>
    public MenuBar Bar { get; }

    void Refresh()
    {
        Background = WindowBackground;
        foreach (var b in Actions.Children.Concat(Leading.Children).OfType<GlassButton>()) b.SetForeground(P.Text);
        BuildSidebar();
        BuildContent();
        Layout();
        AskApple();
    }

    void Layout()
    {
        bool was = _narrow; _narrow = Bounds.Width > 0 && Bounds.Width < 760; if (was != _narrow && _rows.Children.Count > 0) BuildContent(); // (the handles: no side bar, nothing to drag onto)
        if (_narrow)
        {
            _split.ColumnDefinitions[0].Width = _showContent ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
            _split.ColumnDefinitions[1].Width = _showContent ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
            _sidebarScroll.Visibility = _showContent ? Visibility.Collapsed : Visibility.Visible;
            _content.Visibility = _showContent ? Visibility.Visible : Visibility.Collapsed;
            _back.Visibility = _showContent ? Visibility.Visible : Visibility.Collapsed;
        }
        else
        {
            _split.ColumnDefinitions[0].Width = new GridLength(Math.Clamp(Bounds.Width * 0.3, 280, 360));
            _split.ColumnDefinitions[1].Width = new GridLength(1, GridUnitType.Star);
            _sidebarScroll.Visibility = Visibility.Visible;
            _content.Visibility = Visibility.Visible;
            _back.Visibility = Visibility.Collapsed;
        }
    }

    void ShowContent() { _showContent = true; Layout(); }

    void Select(string key)
    {
        _edit?.Invoke(true);
        StopSelecting(false);
        if (S.Selected != key) { _section = null; _scroll.Offset = default; }
        S.Selected = key;
        RemindersApp.SaveSettings();
        if (key != "search" && _searchBox.Text.Length > 0) _searchBox.Text = "";
        ShowContent();
        BuildSidebar();
        BuildContent();
    }

    /// <summary>Shows a reminder (from a notification): its list, and its details.</summary>
    public void Reveal(string id)
    {
        if (D.Items.FirstOrDefault(r => r.Id == id) is not { } r || Sheets.IsOpen) return;
        Select(r.ListId);
        _ = EditReminder(r);
    }

    // ───────── sidebar ─────────

    int CountSmart(SmartList l) => D.Items.Count(r => r.ParentId is null && ReminderLogic.InSmartList(r, l, DateTime.Now));

    void BuildSidebar()
    {
        _sidebar.Children.Clear();
        var tiles = new UniformGrid { Columns = 2, Margin = new Thickness(-5, 0, -5, 10) };
        foreach (var (list, name, glyph, color) in Smart)
        {
            string key = "smart:" + list;
            bool sel = S.Selected == key;
            var g = new Grid { Margin = new Thickness(12, 10, 12, 10) };
            g.RowDefinitions.Add(new RowDefinition());
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var circle = new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(17), Background = sel ? Brushes.White : TimeKit.Brush(color), HorizontalAlignment = HorizontalAlignment.Left, Child = Ui.Icon(glyph, 16, sel ? TimeKit.Brush(color) : Brushes.White) };
            g.Children.Add(circle);
            var count = Ui.Text(list == SmartList.Completed ? "" : CountSmart(list).ToString(CultureInfo.CurrentCulture), 24, sel ? Brushes.White : P.Text, FontWeights.Bold);
            count.HorizontalAlignment = HorizontalAlignment.Right;
            g.Children.Add(count);
            var label = Ui.Text(name, 15, sel ? Brushes.White : P.SubText, FontWeights.SemiBold);
            label.Margin = new Thickness(0, 8, 0, 0);
            Grid.SetRow(label, 1);
            g.Children.Add(label);
            var tile = TimeKit.Pressable(g, () => Select(key), name, sel ? TimeKit.Brush(color) : P.Card);
            tile.Margin = new Thickness(5);
            tile.CornerRadius = new CornerRadius(14);
            tiles.Children.Add(tile);
        }
        _sidebar.Children.Add(tiles);
        var my = Text("My Lists", 20, weight: FontWeights.Bold);
        my.Margin = new Thickness(4, 8, 0, 8);
        _sidebar.Children.Add(my);
        // Lists under their headings: those without one first.
        foreach (var group in D.Lists.OrderBy(l => l.Order).GroupBy(l => l.Group?.Trim() ?? "").OrderBy(g => g.Key.Length > 0).ToList())
        {
            if (group.Key.Length > 0) { var h = Text(group.Key, 14, sub: true, weight: FontWeights.SemiBold); h.Margin = new Thickness(8, 14, 0, 6); _sidebar.Children.Add(h); }
            var card = new StackPanel();
            var lists = group.ToList();
            for (int i = 0; i < lists.Count; i++)
            {
                var l = lists[i];
                bool sel = S.Selected == l.Id;
                var row = new DockPanel { Margin = new Thickness(10, 6, 4, 6) };
                var circle = new Border { Width = 32, Height = 32, CornerRadius = new CornerRadius(l.Rules is null ? 16 : 9), Background = TimeKit.Brush(l.Color), Child = Ui.Icon(l.Rules is null ? l.Icon : "sf:gearshape", 15, Brushes.White), Margin = new Thickness(0, 0, 12, 0) };
                DockPanel.SetDock(circle, Dock.Left);
                row.Children.Add(circle);
                GlassButton more = null!;
                more = IconButton(Glyph.More, "List options", () => ListMenu(l, more), 36);
                more.SetForeground(P.SubText);
                more.Margin = new Thickness(6, -2, 0, -2);
                DockPanel.SetDock(more, Dock.Right);
                row.Children.Add(more);
                var count = Text(D.Items.Count(r => !r.Completed && r.ParentId is null && (l.Rules is { } q ? q.Shows(r, DateTime.Now) : r.ListId == l.Id)).ToString(CultureInfo.CurrentCulture), 15, sub: true);
                DockPanel.SetDock(count, Dock.Right);
                row.Children.Add(count);
                if (AppleSync.Shared(l.Id)) { var shared = Ui.Icon("sf:arrow.triangle.2.circlepath", 12, P.SubText); shared.Margin = new Thickness(6, 0, 8, 0); shared.ToolTip = "Also in Apple Reminders"; DockPanel.SetDock(shared, Dock.Right); row.Children.Add(shared); }
                row.Children.Add(Text(l.Name, 16));
                var b = TimeKit.Pressable(row, () => Select(l.Id), l.Name, sel ? P.CardHover : Brushes.Transparent);
                b.Tag = l;
                b.OnRightClick(() => ListMenu(l, b));
                card.Children.Add(b);
                if (i < lists.Count - 1) card.Children.Add(new Rectangle { Height = 1, Fill = P.Line, Margin = new Thickness(54, 0, 0, 0) });
            }
            _sidebar.Children.Add(Card(card, 14, new Thickness(4)));
        }
        var add = new GlassButton(Glyph.Add, "Add List") { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 0) };
        add.SetRest(Brushes.Transparent);
        add.SetForeground(P.AccentText);
        add.BorderThickness = new Thickness(0);
        add.Click += () => AddMenu(add);
        _sidebar.Children.Add(add);
        if (RemindersApp.AllTags is { Count: > 0 } tags)
        {
            var h = Text("Tags", 20, weight: FontWeights.Bold);
            h.Margin = new Thickness(4, 14, 0, 6);
            _sidebar.Children.Add(h);
            var wrap = new WrapPanel();
            foreach (var t in tags)
            {
                var b = new GlassButton(null, "#" + t) { Margin = new Thickness(0, 0, 7, 7) };
                bool sel = S.Selected == "tag:" + t;
                if (sel) b.SetAccent(true); else { b.SetRest(P.Card); b.SetForeground(P.Text); }
                b.Click += () => Select("tag:" + t);
                b.OnRightClick(() => TagMenu(t, b));
                wrap.Children.Add(b);
            }
            _sidebar.Children.Add(wrap);
        }
    }

    void ListMenu(ReminderList l, FrameworkElement anchor)
    {
        var order = D.Lists.Where(x => (x.Group ?? "") == (l.Group ?? "")).OrderBy(x => x.Order).ToList();
        int at = order.IndexOf(l);
        void Swap(int other) { (order[other].Order, l.Order) = (l.Order, order[other].Order); if (order[other].Order == l.Order) for (int i = 0; i < order.Count; i++) order[i].Order = i; RemindersApp.Save(reschedule: false); }
        var items = new List<MenuItemSpec>
        {
            new(Glyph.Edit, "Edit list…", () => _ = l.Rules is null ? EditList(l) : EditSmart(l)),
            new(S.ShowCompleted.Contains(l.Id) ? Glyph.Hide : Glyph.View, S.ShowCompleted.Contains(l.Id) ? "Hide completed" : "Show completed", () => ToggleCompleted(l.Id)),
            new("sf:chevron.up", "Move up", () => Swap(at - 1), Enabled: at > 0),
            new("sf:chevron.down", "Move down", () => Swap(at + 1), Enabled: at < order.Count - 1),
            new("sf:square.and.arrow.up", "Share…", () => { Select(l.Id); ShareShown(); }),
            new("sf:printer", "Print…", () => { Select(l.Id); PrintShown(); }),
        };
        if (l.Rules is null)
        {
            items.Add(new("sf:doc.on.doc", "Save as template", () => SaveTemplate(l)));
            items.Add(new(Glyph.Upload, "Export list (.ics)…", () => _ = Export(l.Id)));
        }
        items.Add(new("-", "-", null));
        items.Add(new(Glyph.Delete, "Delete list", () => _ = DeleteList(l), Enabled: l.Rules is not null || RemindersApp.Lists.Count() > 1, Danger: true));
        ShowMenu(items, anchor, l.Name);
    }

    void ToggleCompleted(string key)
    {
        if (!S.ShowCompleted.Remove(key)) S.ShowCompleted.Add(key);
        RemindersApp.SaveSettings();
        BuildContent();
    }

    async Task DeleteList(ReminderList l)
    {
        int n = l.Rules is not null ? 0 : D.Items.Count(r => r.ListId == l.Id);
        if (!await Sheets.Confirm($"Delete “{l.Name}”?", l.Rules is not null ? "Its reminders stay in their own lists." : n == 0 ? "The list is empty." : $"Its {n} reminder{(n == 1 ? "" : "s")} go{(n == 1 ? "es" : "")} to Recently Deleted for 30 days." + (AppleSync.Shared(l.Id) ? " You'll be asked about the list in Apple Reminders." : ""), "Delete", danger: true)) return;
        D.Lists.Remove(l);
        if (l.Rules is null) foreach (var r in D.Items.Where(r => r.ListId == l.Id).ToList()) { D.Items.Remove(r); RemindersApp.Bin(r); }
        if (S.Selected == l.Id) S.Selected = "smart:Today";
        RemindersApp.Save();
        var step = RemindersApp.LastStep;
        Toast($"Deleted “{l.Name}”", "Undo", () => RemindersApp.Undo(step));
    }

    async Task EditList(ReminderList? existing)
    {
        string name = existing?.Name ?? "", group = existing?.Group ?? "", color = existing?.Color ?? TimeKit.Colors[(D.Lists.Count * 3) % TimeKit.Colors.Length], icon = existing?.Icon ?? ListIcons[0];
        var ok = await Sheets.Show<bool?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header(existing is null ? "New List" : "List Info"));
            var preview = new Border { Width = 84, Height = 84, CornerRadius = new CornerRadius(42), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 14) };
            var glyph = Ui.Icon(icon, 38, Brushes.White);
            preview.Child = glyph;
            void Paint() { preview.Background = TimeKit.Brush(color); glyph.Text = icon; }
            Paint();
            s.Children.Add(preview);
            var box = new GlassTextBox("List name", name, 18);
            box.Box.TextChanged += (_, _) => name = box.Text;
            box.Box.KeyDown += (_, e) => { if (e.Key == Key.Enter && name.Trim().Length > 0) done(true); };
            box.Loaded += (_, _) => { box.Box.Focus(); box.Box.SelectAll(); };
            s.Children.Add(box);
            s.Children.Add(TimeKit.Caption("Colour"));
            s.Children.Add(TimeKit.Swatches(color, c => { color = c; Paint(); }));
            s.Children.Add(TimeKit.Caption("Icon"));
            var icons = new UniformGrid { Columns = 8 };
            foreach (var g in ListIcons)
            {
                var b = new GlassButton(g, null, circle: true) { Margin = new Thickness(3) };
                b.Click += () => { icon = g; Paint(); };
                AutomationProperties.SetName(b, "Icon");
                icons.Children.Add(b);
            }
            s.Children.Add(icons);
            s.Children.Add(TimeKit.Caption("Heading in the sidebar (optional)"));
            var under = new GlassTextBox("Such as Home or Work", group, 15);
            under.Box.TextChanged += (_, _) => group = under.Text;
            s.Children.Add(under);
            var cancel = new GlassButton(null, "Cancel");
            cancel.Click += () => done(false);
            var save = new GlassButton(null, "Done", accent: true);
            save.Click += () => { if (name.Trim().Length > 0) done(true); };
            s.Children.Add(SheetHost.Buttons(cancel, save));
            return TimeKit.Sheet(s, 700);
        }, 520);
        if (ok != true) return;
        if (existing is null)
        {
            var l = new ReminderList { Name = name.Trim(), Color = color, Icon = icon, Group = group.Trim().Length > 0 ? group.Trim() : null, Order = D.Lists.Count == 0 ? 0 : D.Lists.Max(x => x.Order) + 1 };
            D.Lists.Add(l);
            S.Selected = l.Id;
        }
        else { existing.Name = name.Trim(); existing.Color = color; existing.Icon = icon; existing.Group = group.Trim().Length > 0 ? group.Trim() : null; }
        RemindersApp.Save();
    }

    // ───────── content ─────────

    /// <summary>What the right side shows.</summary>
    /// <param name="ListId">Where new ones go; null: none can be added here.</param>
    /// <param name="List">The list itself, when it is one.</param>
    sealed record Shown(string Title, Brush Color, List<Reminder> Items, string? ListId, bool Grouped, SmartList? Smart, ReminderList? List);

    Shown Current()
    {
        var now = DateTime.Now;
        bool showDone = S.ShowCompleted.Contains(S.Selected);
        if (S.Selected == "search")
        {
            var q = _searchBox.Text.Trim();
            var found = D.Items.Where(r => r.Title.Contains(q, StringComparison.CurrentCultureIgnoreCase) || (r.Notes?.Contains(q, StringComparison.CurrentCultureIgnoreCase) ?? false) || r.HasTag(q.TrimStart('#'))).OrderBy(r => r.Completed).ThenBy(r => r.Due ?? DateTime.MaxValue).ToList();
            return new($"Results for “{q}”", P.Text, found, null, false, null, null);
        }
        if (S.Selected.StartsWith("tag:"))
        {
            var tag = S.Selected[4..];
            var tagged = D.Items.Where(r => r.HasTag(tag) && (!r.Completed || showDone || _justCompleted.Contains(r.Id))).OrderBy(r => r.Completed).ThenBy(r => r.Due ?? DateTime.MaxValue).ThenBy(r => r.Order).ToList();
            return new("#" + tag, P.Text, tagged, RemindersApp.DefaultList.Id, false, null, null);
        }
        if (S.Selected == "smart:Deleted")
            return new("Recently Deleted", P.Text, (D.Deleted ?? []).Where(r => r.ParentId is null || D.Deleted!.All(p => p.Id != r.ParentId)).ToList(), null, false, SmartList.Deleted, null);
        if (S.Selected.StartsWith("smart:") && Enum.TryParse<SmartList>(S.Selected[6..], out var sl) && Smart.Any(x => x.list == sl))
        {
            var meta = Smart.First(x => x.list == sl);
            var items = D.Items.Where(r => r.ParentId is null && (ReminderLogic.InSmartList(r, sl, now) || _justCompleted.Contains(r.Id) || sl != SmartList.Completed && r.Completed && showDone && (sl == SmartList.All || sl == SmartList.Flagged && r.Flagged || sl == SmartList.Anytime && r.Due is null)));
            var sorted = sl == SmartList.Completed ? items.OrderByDescending(r => r.CompletedAt).ToList()
                : sl is SmartList.Today or SmartList.Scheduled ? items.OrderBy(r => r.Due!.Value.Date).ThenBy(r => r.HasTime).ThenBy(r => r.Due).ThenBy(r => r.Order).ToList()
                : items.OrderBy(r => RemindersApp.List(r.ListId)?.Order).ThenBy(r => r.Order).ToList();
            return new(meta.name, sl is SmartList.All or SmartList.Completed ? P.Text : TimeKit.Brush(meta.color), sorted, sl == SmartList.Completed ? null : RemindersApp.DefaultList.Id, sl is not (SmartList.Completed or SmartList.Flagged), sl, null);
        }
        var list = RemindersApp.List(S.Selected) ?? RemindersApp.DefaultList;
        var own = D.Items.Where(r => (list.Rules is { } rules ? rules.Shows(r, now) : r.ListId == list.Id && r.ParentId is null) && (!r.Completed || showDone || _justCompleted.Contains(r.Id)));
        return new(list.Name, TimeKit.Brush(list.Color), InOrder(list, own).ToList(), list.Rules is null ? list.Id : RemindersApp.DefaultList.Id, false, null, list);
    }

    static int SectionAt(ReminderList l, Reminder r) => l.Sections?.FindIndex(s => s.Id == r.SectionId) ?? -1;
    /// <summary>A list's own order: by section, then as chosen; the completed ones at the end.</summary>
    IEnumerable<Reminder> InOrder(ReminderList l, IEnumerable<Reminder> all)
    {
        var o = all.OrderBy(r => r.Completed && !_justCompleted.Contains(r.Id)).ThenBy(r => r.Completed && !_justCompleted.Contains(r.Id) ? -1 : SectionAt(l, r));
        return l.Sort switch
        {
            ReminderSort.Due => o.ThenBy(r => r.Due ?? DateTime.MaxValue).ThenBy(r => r.Order),
            ReminderSort.Created => o.ThenByDescending(r => r.Created),
            ReminderSort.Priority => o.ThenByDescending(r => r.Priority).ThenBy(r => r.Due ?? DateTime.MaxValue).ThenBy(r => r.Order),
            ReminderSort.Title => o.ThenBy(r => r.Title, StringComparer.CurrentCultureIgnoreCase),
            _ => o.ThenBy(r => l.Rules is null ? 0 : RemindersApp.List(r.ListId)?.Order ?? 0).ThenBy(r => r.Order),
        };
    }

    /// <summary>The heading a reminder stands under in a smart list.</summary>
    static string Heading(Reminder r, SmartList? smart, DateTime now)
    {
        if (smart is SmartList.All or SmartList.Anytime) return RemindersApp.List(r.ListId)?.Name ?? "";
        if (r.Due is not { } d) return "No date";
        if (d.Date < now.Date) return "Overdue";
        if (smart == SmartList.Today) return !r.HasTime ? "Today" : d.Hour < 12 ? "This Morning" : d.Hour < 18 ? "This Afternoon" : "Tonight";
        return d.Date == now.Date ? "Today" : d.Date == now.Date.AddDays(1) ? "Tomorrow" : d.Date < now.Date.AddDays(7) ? d.ToString("dddd", CultureInfo.CurrentCulture)
            : d.Date < now.Date.AddDays(30) ? d.ToString("dddd d MMMM", CultureInfo.CurrentCulture) : d.ToString(d.Year == now.Year ? "MMMM" : "MMMM yyyy", CultureInfo.CurrentCulture);
    }

    void BuildContent()
    {
        var v = Current();
        TitleText.Text = v.Title;
        TitleText.Foreground = v.Color;
        int open = v.Items.Count(r => !r.Completed);
        // A title being changed stays; the rows are made anew when it's done.
        if (_edit is not null) { _late = true; return; }
        int had = AtRow is { } at && _shownKey == S.Selected ? RowList.IndexOf(at) : -1; string? hadId = had < 0 ? null : RowList[had].What.Id;
        if (hadId is not null) Dispatcher.UIThread.Post(() => { if (FocusManager?.GetFocusedElement() is null or Window && RowList is { Count: > 0 } now_) (now_.FirstOrDefault(r => r.What.Id == hadId) ?? now_[Math.Min(had, now_.Count - 1)]).Choose(); });
        _shownKey = S.Selected;
        SetSubtitle(v.Smart == SmartList.Completed ? $"{v.Items.Count} completed" : v.Smart == SmartList.Deleted ? "Kept for 30 days" : open == 0 ? null : $"{open} reminder{(open == 1 ? "" : "s")}");
        bool canAdd = v.ListId is not null && S.Selected != "search" && !_selecting;
        _quick.Parent!.SetValue(IsVisibleProperty, canAdd);
        if (!canAdd) _quickHint.Visibility = Visibility.Collapsed; else UpdateQuickHint();
        BuildSelectBar(v);
        _rows.Children.Clear();
        if (LeaveNote() is { } note) _rows.Children.Add(note);
        if (AppleNote() is { } apple) _rows.Children.Add(apple);
        var sections = v.List is { Rules: null, Sections.Count: > 0 } own ? own.Sections! : null;
        if (v.Smart == SmartList.Deleted) { BuildDeleted(v.Items); return; }
        if (v.Items.Count == 0 && sections is null)
        {
            var empty = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 90, 0, 0) };
            var t = Text(v.Smart == SmartList.Today ? "Nothing due today" : S.Selected == "search" ? "No results" : "No Reminders", 22, sub: true, weight: FontWeights.SemiBold);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            empty.Children.Add(t);
            if (S.Selected != "search" && v.Smart != SmartList.Completed)
            {
                var h = Text(v.List?.Rules is not null ? "Reminders that fit this list's rules show up here by themselves." : "Type below to add one. Dates, times and repeats are understood as you type.", 14, sub: true, wrap: true);
                h.MaxWidth = 360;
                h.TextAlignment = TextAlignment.Center;
                h.Margin = new Thickness(0, 8, 0, 0);
                empty.Children.Add(h);
            }
            _rows.Children.Add(empty);
        }
        bool reorder = v.List is { Rules: null, Sort: ReminderSort.Manual } && !_selecting;
        var now = DateTime.Now;
        string? heading = null;
        bool showDone = S.ShowCompleted.Contains(S.Selected);
        void Add(Reminder r)
        {
            _rows.Children.Add(MakeRow(r, reorder, 0));
            if (r.ParentId is null && (!r.Completed || showDone) && !_selecting && !(r.Collapsed ?? false))
                foreach (var sub in D.Items.Where(x => x.ParentId == r.Id && (!x.Completed || showDone || _justCompleted.Contains(x.Id))).OrderBy(x => x.Order))
                    _rows.Children.Add(MakeRow(sub, false, 1));
        }
        if (sections is not null)
        {
            var open_ = v.Items.Where(r => !r.Completed || _justCompleted.Contains(r.Id)).ToList();
            foreach (var r in open_.Where(r => sections.All(x => x.Id != r.SectionId))) Add(r);
            foreach (var x in sections) { _rows.Children.Add(SectionHead(v.List!, x, v.Color)); foreach (var r in open_.Where(r => r.SectionId == x.Id)) Add(r); }
            foreach (var r in v.Items.Where(r => r.Completed && !_justCompleted.Contains(r.Id))) Add(r);
        }
        else foreach (var r in v.Items)
        {
            if (v.Grouped && !r.Completed && Heading(r, v.Smart, now) is var sec && sec != heading)
            {
                heading = sec;
                var h = Text(sec, 18, weight: FontWeights.Bold);
                h.Foreground = sec == "Overdue" ? TimeKit.Red : v.Smart is SmartList.All or SmartList.Anytime ? TimeKit.Brush(RemindersApp.List(r.ListId)?.Color) : P.Text;
                h.Margin = new Thickness(8, 16, 0, 4);
                _rows.Children.Add(h);
            }
            Add(r);
        }
        if (v.List is { } l)
        {
            int done = D.Items.Count(r => r.Completed && (l.Rules is { } q ? q.Shows(r, now) : r.ListId == l.Id && r.ParentId is null));
            if (done > 0)
            {
                var more = new GlassButton(null, showDone ? "Hide completed" : $"Show {done} completed") { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(8, 14, 0, 0) };
                more.SetRest(Brushes.Transparent);
                more.BorderThickness = new Thickness(0);
                more.SetForeground(P.AccentText);
                more.Click += () => ToggleCompleted(S.Selected);
                _rows.Children.Add(more);
            }
        }
    }

    /// <summary>Which list a reminder is in, where that isn't clear (search, tags, smart lists).</summary>
    internal string? ShowsList(Reminder r) => r.ParentId is null && (S.Selected is "search" or "smart:Today" or "smart:Scheduled" or "smart:Flagged" or "smart:Completed" || S.Selected.StartsWith("tag:") || RemindersApp.List(S.Selected)?.Rules is not null) ? RemindersApp.List(r.ListId)?.Name : null;

    ReminderRow MakeRow(Reminder r, bool reorder, int indent)
    {
        var list = RemindersApp.List(r.ListId);
        var row = new ReminderRow(this, r, TimeKit.Brush(list?.Color ?? "#007AFF"), reorder, indent);
        return row;
    }

    // ───────── actions used by rows ─────────

    internal void ToggleDone(Reminder r)
    {
        bool wasDone = r.Completed;
        bool moved = RemindersApp.Toggle(r);
        if (moved) { var back = RemindersApp.LastStep; Toast($"Next: {ReminderLogic.DueText(r, DateTime.Now, TimeKit.Use24h)}", "Undo", () => RemindersApp.Undo(back)); return; }
        if (!wasDone)
        {
            // Stay visible (ticked) for a moment, like iOS, then tidy away.
            _justCompleted.Add(r.Id);
            BuildContent();
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.6) };
            t.Tick += (_, _) => { t.Stop(); if (_justCompleted.Remove(r.Id)) BuildContent(); };
            t.Start();
            var step = RemindersApp.LastStep;
            Toast("Completed", "Undo", () => { _justCompleted.Remove(r.Id); RemindersApp.Undo(step); });
        }
    }

    internal void ToggleFlag(Reminder r)
    {
        r.Flagged = !r.Flagged;
        RemindersApp.Save(reschedule: false);
    }

    internal void Delete(Reminder r)
    {
        RemindersApp.Delete(r);
        var step = RemindersApp.LastStep;
        Toast($"Deleted “{r.Title}”", "Undo", () => RemindersApp.Undo(step));
    }

    internal void RowMenu(Reminder r, FrameworkElement? anchor)
    {
        if (_selecting) { Pick_(r, false); return; }
        var sections = RemindersApp.List(r.ListId)?.Sections;
        bool parent = D.Items.Any(x => x.ParentId == r.Id);
        void Due(DateTime? d) { r.Due = d is { } day && r.HasTime && r.Due is { } was ? day.Date + was.TimeOfDay : d; if (d is null) { r.HasTime = false; r.RRule = null; } RemindersApp.Save(); }
        var items = new List<MenuItemSpec>
        {
            new(Glyph.Edit, "Details…", () => _ = EditReminder(r)),
            new("sf:character.cursor.ibeam", "Change the title here", () => Rename(r)),
            new(Glyph.Check, r.Completed ? "Mark as not completed" : "Mark as completed", () => ToggleDone(r)),
            new("\uE7C1", r.Flagged ? "Unflag" : "Flag", () => ToggleFlag(r)),
            new("\uE787", "Due today", () => Due(DateTime.Today)),
            new("sf:sunrise", "Due tomorrow", () => Due(DateTime.Today.AddDays(1))),
            new("sf:calendar.badge.plus", "Due next week", () => Due(DateTime.Today.AddDays(((int)DayOfWeek.Monday - (int)DateTime.Today.DayOfWeek + 6) % 7 + 1))),
            new("sf:calendar.badge.minus", "No date", () => Due(null), Enabled: r.Due is not null),
            new("-", "-", null),
            new(Glyph.Add, "Add subtask…", () => _ = AddSubtask(r), Enabled: r.ParentId is null),
        };
        if (parent) items.Add(new(r.Collapsed == true ? "sf:chevron.down" : "sf:chevron.right", r.Collapsed == true ? "Show subtasks" : "Hide subtasks", () => { r.Collapsed = r.Collapsed == true ? null : true; RemindersApp.Save(reschedule: false); }));
        if (r.ParentId is not null) items.Add(new("sf:arrow.left.to.line", "Make it a reminder of its own", () => { r.ParentId = null; r.Order = RemindersApp.NextOrder(r.ListId); RemindersApp.Save(); }));
        else
        {
            items.Add(new("sf:folder", "Move to list…", () => _ = MoveTo([r]), Enabled: RemindersApp.Lists.Count() > 1));
            if (sections is { Count: > 0 }) items.Add(new("sf:rectangle.split.1x2", "Move to section…", () => _ = MoveToSection(r)));
        }
        items.Add(new("sf:doc.on.doc", "Duplicate", () => Duplicate(r)));
        items.Add(new("sf:square.and.arrow.up", "Share…", () => Share(anchor ?? this, ListText.Of([r]))));
        items.Add(new("sf:checkmark.circle", "Select…", () => StartSelecting(r)));
        items.Add(new("-", "-", null));
        items.Add(new(Glyph.Delete, "Delete", () => Delete(r), Danger: true));
        ShowMenu(items, anchor, r.Title);
    }

    async Task AddSubtask(Reminder parent)
    {
        var title = await Sheets.Prompt("Add subtask", "Subtask", "", "Add");
        if (string.IsNullOrWhiteSpace(title)) return;
        D.Items.Add(new Reminder { Title = title.Trim(), ListId = parent.ListId, ParentId = parent.Id, Order = RemindersApp.NextOrder(parent.ListId) });
        RemindersApp.Save();
    }

    /// <summary>Moves a reminder to another position in its list (drag handle).</summary>
    internal void Reorder(Reminder r, int steps)
    {
        if (steps == 0) return;
        // In the order they are shown, so the reminder also takes on the section it is dropped into.
        var siblings = RemindersApp.List(r.ListId) is { } l ? InOrder(l, D.Items.Where(x => x.ListId == r.ListId && x.ParentId is null && !x.Completed)).ToList() : [];
        int from = siblings.IndexOf(r);
        if (from < 0) return;
        int to = Math.Clamp(from + steps, 0, siblings.Count - 1);
        r.SectionId = siblings[to].SectionId;
        siblings.RemoveAt(from);
        siblings.Insert(to, r);
        for (int i = 0; i < siblings.Count; i++) siblings[i].Order = i;
        RemindersApp.Save(reschedule: false);
    }

    /// <summary>A reminder dragged onto a list in the sidebar.</summary>
    internal bool DropOnList(Reminder r, Point at)
    {
        if (ListAt(at) is not { Tag: ReminderList l }) return false;
        var all = Taken(r); if (all.All(x => x.ListId == l.Id)) return true;
        Move(all, l);
        return true;
    }
    GlassButton? ListAt(Point at) => this.InputHitTest(at) is Visual v && v.FindAncestorOfType<GlassButton>(true) is { Tag: ReminderList { Rules: null } } b ? b : null;
    /// <summary>What is dragged: the reminder, or all the chosen ones with it.</summary>
    List<Reminder> Taken(Reminder r) => _selecting && IsChosen(r) ? Chosen() : [r];
    /// <summary>There is a side bar to drag onto, and another list in it.</summary>
    internal bool Draggable => !_narrow && RemindersApp.Lists.Skip(1).Any() && S.Selected != "smart:Deleted";

    Border? _dragTag; GlassButton? _over;
    /// <summary>A reminder follows the mouse: over the side bar a small label shows what is carried, and the list under it lights up.</summary>
    internal void Dragged(Reminder r, Point at)
    {
        bool away = _sidebarScroll.IsVisible && at.X < _sidebarScroll.Bounds.Width || !RowReorders(r);
        if (!away) { DragEnded(); return; }
        if (_dragTag is null) { int n = Taken(r).Count; var t = Ui.Text(n > 1 ? $"{n} reminders" : r.Title, 14, P.OnAccent, FontWeights.SemiBold); t.TextTrimming = TextTrimming.CharacterEllipsis; _dragTag = new Border { Child = t, Background = P.Accent, CornerRadius = new CornerRadius(9), Padding = new Thickness(11, 7), MaxWidth = 240, IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, ZIndex = 900 }; Grid.SetRowSpan(_dragTag, 9); Grid.SetColumnSpan(_dragTag, 9); Root.Children.Add(_dragTag); }
        var p = this.TranslatePoint(at, Root) ?? at; _dragTag.Margin = new Thickness(Math.Max(0, p.X + 12), Math.Max(0, p.Y + 6), 0, 0);
        var b = ListAt(at); if (b == _over) return; Unlight(); _over = b; if (b is not null) { b.BorderBrush = P.AccentInk; b.BorderThickness = new Thickness(2); }
    }
    bool RowReorders(Reminder r) => RowList.Any(x => x.What == r && x.Reorderable);
    void Unlight() { if (_over is { } b) b.BorderThickness = new Thickness(0); _over = null; }
    internal void DragEnded() { Unlight(); if (_dragTag is { } t) Root.Children.Remove(t); _dragTag = null; }

    // ───────── with the keys ─────────

    List<ReminderRow> RowList => _rows.Children.OfType<ReminderRow>().ToList();
    ReminderRow? AtRow => FocusManager?.GetFocusedElement() as ReminderRow;
    void GoTo(ReminderRow r) { r.Choose(); r.BringIntoView(); }
    Action<bool>? _edit; bool _late; string? _shownKey;
    /// <summary>↑ ↓ go through the reminders, Space ticks off, Return changes the title, ⌫ deletes, ⌘I shows the details.</summary>
    bool RowKey(KeyEventArgs e)
    {
        if (Sheets.IsOpen || Menu.IsOpen || _edit is not null || !_content.IsVisible) return false; var at = AtRow; var focus = FocusManager?.GetFocusedElement(); bool quick = focus == _quick.Box;
        if (e.Key is Key.Up or Key.Down && e.KeyModifiers == KeyModifiers.None)
        {
            if (focus is TextBox && !(quick && e.Key == Key.Up)) return false; var rows = RowList; if (rows.Count == 0) return false;
            int i = at is not null ? rows.IndexOf(at) + (e.Key == Key.Up ? -1 : 1) : quick ? rows.Count - 1 : 0; if (i >= rows.Count) { if (_quickBar.IsVisible && _quick.IsEffectivelyVisible) _quick.Box.Focus(); } else GoTo(rows[Math.Max(0, i)]); return true;
        }
        if (at is null) return false; var r = at.What;
        switch (e.Key)
        {
            case Key.Space when e.KeyModifiers == KeyModifiers.None: if (_selecting) Pick_(r, false); else ToggleDone(r); return true;
            case Key.Enter when e.KeyModifiers == KeyModifiers.None: if (_selecting) Pick_(r, false); else Rename(r); return true;
            case Key.Back or Key.Delete when e.KeyModifiers is KeyModifiers.None or KeyModifiers.Meta && !_selecting: Delete(r); return true;
            case Key.Escape: _quick.Box.Focus(); return true;
        }
        return false;
    }
    void Rename(Reminder r)
    {
        _edit?.Invoke(true); if (RowList.FirstOrDefault(x => x.What == r) is not { } row) return; row.BringIntoView(); TextBox box = null!; bool focused = true;
        box = row.EditTitle(t =>
        {
            _edit = null; focused = FocusManager?.GetFocusedElement() is null or ReminderRow or Window || FocusManager?.GetFocusedElement() == box; bool late = _late; _late = false;
            if (t is { Length: > 0 } && t != r.Title && D.Items.Contains(r)) { r.Title = t; RemindersApp.Save(); } else if (late) BuildContent();
            if (focused) Dispatcher.UIThread.Post(() => { if (FocusManager?.GetFocusedElement() is null or Window or ReminderRow && RowList.FirstOrDefault(x => x.What.Id == r.Id) is { } again) again.Choose(); });
        });
        _edit = keep => { if (!keep) box.Text = r.Title; _quick.Box.Focus(); };
    }

    // ───────── quick add ─────────

    void UpdateQuickHint()
    {
        var text = _quick.Text.Trim();
        if (text.Length == 0) { _quickHint.Visibility = Visibility.Collapsed; return; }
        if (Adding.Say(Adding.Read(text)) is not { } said) { _quickHint.Visibility = Visibility.Collapsed; return; }
        _quickHint.Text = said;
        _quickHint.Foreground = P.SubText;
        _quickHint.Visibility = Visibility.Visible;
    }

    void QuickAdd()
    {
        var text = _quick.Text.Trim();
        if (text.Length == 0) return;
        AddOne(text, Current(), true);
        _quick.Text = "";
        _quick.Box.Focus();
        if (_section is null) Dispatcher.BeginInvoke(DispatcherPriority.Background, () => _scroll.ScrollToEnd());
    }

    /// <summary>A new reminder also gets what puts it into the list that is open (a date for Today, the tag…).</summary>
    void AddOne(string text, Shown v, bool save) => Adding.Add(Adding.Read(text), v.ListId ?? RemindersApp.DefaultList.Id, v.List?.Sections?.Any(x => x.Id == _section) == true ? _section : null, r =>
    {
        if (v.Smart == SmartList.Flagged) r.Flagged = true;
        if (v.Smart is SmartList.Today or SmartList.Scheduled && r.Due is null) r.Due = DateTime.Today;
        if (S.Selected.StartsWith("tag:") && !r.HasTag(S.Selected[4..])) (r.Tags ??= []).Add(S.Selected[4..]);
        if (v.List?.Rules is { AnyOf: false } q) { foreach (var t in q.Tags) if (!r.HasTag(t)) (r.Tags ??= []).Add(t); if (q.Flagged) r.Flagged = true; if (q.Priority > r.Priority) r.Priority = q.Priority; if (q.Lists.Count > 0 && !q.Lists.Contains(r.ListId) && RemindersApp.List(q.Lists[0]) is not null) r.ListId = q.Lists[0]; if (r.Due is null && q.Due is DueRule.Today or DueRule.NextDays or DueRule.Set) r.Due = DateTime.Today; if (r.Due is null && q.Due == DueRule.Tomorrow) r.Due = DateTime.Today.AddDays(1); }
    }, save);

    /// <summary>Several lines become several reminders.</summary>
    public void AddLines(string text)
    {
        var lines = text.Split('\n').Select(l => System.Text.RegularExpressions.Regex.Replace(l.Trim(), @"^(?:[-*•◦▪–]\s+|\[[ xX]?\]\s*|☐\s*|\d{1,3}[.)]\s+)+", "").Trim()).Where(l => l.Length > 0).Take(500).ToList();
        if (lines.Count == 0) return;
        var v = Current();
        foreach (var l in lines) AddOne(l, v, false);
        RemindersApp.Save();
        var step = RemindersApp.LastStep;
        Toast(lines.Count == 1 ? "Added a reminder" : $"Added {lines.Count} reminders", "Undo", () => RemindersApp.Undo(step));
    }
    async Task PasteInto()
    {
        var text = Clipboard is { } c ? await Avalonia.Input.Platform.ClipboardExtensions.TryGetTextAsync(c) : null;
        if (string.IsNullOrEmpty(text)) return;
        if (text.Trim().Contains('\n')) AddLines(text); else _quick.Box.SelectedText = text.Trim();
    }

    // ───────── menu, import, export ─────────

    void MoreMenu()
    {
        var key = S.Selected;
        var v = Current();
        bool canShow = v.Smart is null or SmartList.All or SmartList.Flagged or SmartList.Anytime && key != "search";
        var items = new List<MenuItemSpec>
        {
            new("sf:checkmark.circle", "Select reminders", () => StartSelecting(null), Enabled: v.Items.Count > 0 && v.Smart != SmartList.Deleted, Hint: "⌘L"),
            new(S.ShowCompleted.Contains(key) ? Glyph.Hide : Glyph.View, S.ShowCompleted.Contains(key) ? "Hide completed" : "Show completed", () => ToggleCompleted(key), Enabled: canShow),
        };
        if (v.List is { } l)
        {
            items.Add(new(Glyph.Sort, "Sort by " + SortName(l.Sort).ToLowerInvariant() + "…", () => _ = PickSort(l)));
            if (l.Rules is null) items.Add(new("sf:rectangle.split.1x2", "Add section…", () => _ = AddSection(l)));
            items.Add(new(Glyph.Edit, "Edit list…", () => _ = l.Rules is null ? EditList(l) : EditSmart(l)));
        }
        items.Add(new("sf:square.and.arrow.up", "Share…", ShareShown, Enabled: v.Items.Count > 0));
        items.Add(new("sf:printer", "Print…", PrintShown, Enabled: v.Items.Count > 0, Hint: "⌘P"));
        items.Add(new("-", "-", null));
        items.Add(new("sf:arrow.uturn.backward", "Undo", UndoLast, Enabled: Past.CanUndo, Hint: "⌘Z"));
        items.Add(new(Glyph.Delete, "Recently deleted", () => Select("smart:Deleted")));
        items.Add(new("sf:arrow.triangle.2.circlepath", "Apple Reminders…", () => _ = AppleSheet()));
        items.Add(new("sf:tray.and.arrow.down", "Files and templates…", () => ShowMenu(FilesMenu(), Actions.Children.OfType<FrameworkElement>().LastOrDefault(), "Files and templates")));
        items.Add(new(Glyph.Settings, "Settings…", ShowSettings, Hint: "⌘,"));
        items.Add(new("-", "-", null));
        items.AddRange(LookMenuItems(S.Look, SetAppLook));
        ShowMenu(items, Actions.Children.OfType<FrameworkElement>().LastOrDefault(), "Reminders");
    }

    List<MenuItemSpec> FilesMenu() =>
    [
        new("sf:doc.on.doc", "New list from template…", () => _ = PickTemplate()),
        new(Glyph.Download, "Import (.ics or backup)…", () => _ = PickImport()),
        new(Glyph.Upload, "Export all as .ics…", () => _ = Export(null)),
        new(Glyph.Upload, "Back up as JSON…", () => _ = ExportJson()),
    ];

    public void ShowSettings() => _ = SettingsSheet(S.Look, SetAppLook, s =>
    {
        s.Children.Add(SettingsCaption("Notifications"));
        s.Children.Add(SwitchRow("Notify about due reminders", "macOS shows them with this app closed, too. A sleeping Mac isn't woken, and a Focus can hold them back.", S.Notifications, v => { S.Notifications = v; RemindersApp.Save(); }));
        if (Notices.Leave == NoticeLeave.Refused) s.Children.Add(Ui.Text("Notifications are off for Reminders in System Settings, so nothing is shown.", 13, TimeKit.Red, wrap: true));
        var open = new GlassButton(null, "Notification Settings…") { Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        open.Click += Notices.OpenSettings;
        var time = new GlassButton(null, TimeKit.Time(TimeSpan.FromMinutes(S.AllDayAlertMinutes)));
        AutomationProperties.SetName(time, "Time for reminders without one");
        time.Click += async () => { if (await TimeKit.PickTime(Sheets, TimeSpan.FromMinutes(S.AllDayAlertMinutes), "Tell me at") is { } t) { S.AllDayAlertMinutes = (int)t.TotalMinutes; time.Text = TimeKit.Time(t); RemindersApp.Save(); } };
        s.Children.Add(Line("Reminders without a time", "Told about at this time of their day.", time));
        s.Children.Add(open);
        MoreSettings(s);
    });

    /// <summary>Says so when reminders come due that macOS isn't allowed to show.</summary>
    FrameworkElement? LeaveNote()
    {
        if (Notices.Leave != NoticeLeave.Refused || !S.Notifications || D.Items.All(r => r.Completed || r.Due is null)) return null;
        var row = new DockPanel();
        var b = new GlassButton(null, "Open Settings…") { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        b.Click += Notices.OpenSettings;
        DockPanel.SetDock(b, Dock.Right);
        row.Children.Add(b);
        row.Children.Add(Text("Notifications are off for Reminders, so macOS won't tell you when something is due.", 14, wrap: true));
        var card = Card(row, 14, new Thickness(16, 12, 12, 12));
        card.Margin = new Thickness(8, 0, 0, 10);
        return card;
    }

    void SetAppLook(AppLook look)
    {
        S.Look = look;
        RemindersApp.SaveSettings();
        SetLook(look);
    }

    async Task PickImport()
    {
        if ((await Pick.Files(this, "Import reminders", "Reminders", false, "ics", "json")).FirstOrDefault() is { } f) await Import(f);
    }

    /// <summary>Imports a file into the current list (or lists named after the file's categories).</summary>
    public async Task Import(string path)
    {
        await Task.Yield();
        try
        {
            var into = RemindersApp.List(S.Selected)?.Id;
            int n = RemindersApp.Import(path, into);
            Toast(n == 0 ? "Nothing new to import" : $"Imported {n} reminder{(n == 1 ? "" : "s")}");
        }
        catch (Exception ex) { await Sheets.Confirm("Couldn't import", ex.Message, "OK"); }
    }

    async Task Export(string? listId)
    {
        var name = listId is null ? "Reminders" : RemindersApp.List(listId)?.Name ?? "Reminders";
        if (await Pick.Save(this, "Export reminders", name + ".ics", "ics") is not { } to) return;
        try { RemindersApp.ExportIcs(to, listId); Toast("Exported"); }
        catch (Exception ex) { Toast("Couldn't export: " + ex.Message); }
    }

    async Task ExportJson()
    {
        if (await Pick.Save(this, "Back up reminders", "Reminders backup.json", "json") is not { } to) return;
        try { RemindersApp.ExportJson(to); Toast("Backed up"); }
        catch (Exception ex) { Toast("Couldn't save: " + ex.Message); }
    }
}

/// <summary>The shared accent glow round a field: subtle while idle, full while you type in it.</summary>
sealed class GlowFrame : PaintedBorder
{
    readonly double _radius;
    public double IdleOpacity { get; init; } = 1;
    public GlowFrame(Control field, double radius) { Child = field; _radius = radius; ClipToBounds = false; GotFocus += (_, _) => InvalidateVisual(); LostFocus += (_, _) => Dispatcher.UIThread.Post(InvalidateVisual); }
    public override void Render(DrawingContext dc) { using (dc.PushOpacity(IsKeyboardFocusWithin ? 1 : IdleOpacity)) AccentGlow.Draw(dc, new Rect(Bounds.Size), _radius); base.Render(dc); }
}
