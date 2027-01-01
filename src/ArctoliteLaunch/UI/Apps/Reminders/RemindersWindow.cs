using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Arctolite.Core.Apps.Reminders;
using Arctolite.UI.Apps.Calendar;

namespace Arctolite.UI.Apps.Reminders;

/// <summary>
/// One Arctolite Reminders window: smart lists and your lists at the left, the chosen list at the right (one at a
/// time on a narrow window), quick add at the bottom. Swipe a reminder right to complete it, left to flag or delete
/// it; drag the handle to reorder. Ctrl+N new reminder, Ctrl+F search, Ctrl+Shift+N new list.
/// </summary>
public sealed class RemindersWindow : AppWindow
{
    static RemindersData D => RemindersApp.Data;
    static RemindersSettings S => RemindersApp.Settings;

    static readonly (SmartList list, string name, string glyph, string color)[] Smart =
    {
        (SmartList.Today, "Today", "", "#007AFF"),
        (SmartList.Scheduled, "Scheduled", "", "#FF3B30"),
        (SmartList.All, "All", "", "#5E5E63"),
        (SmartList.Flagged, "Flagged", "", "#FF9500"),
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
    readonly GlassTextBox _quick = new("New reminder — try “Call mom tomorrow at 5pm every week”", "", 16);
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
        _sidebarScroll = new ScrollViewer { Content = _sidebarOuter, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly };
        _split.Children.Add(_sidebarScroll);
        Grid.SetColumn(_content, 1);
        _split.Children.Add(_content);
        Body.Children.Add(_split);

        _content.RowDefinitions.Add(new RowDefinition());
        _content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _scroll.Content = _rows;
        _scroll.SwipeTargetAt = p => (_scroll.InputHitTest(p) as DependencyObject) is { } hit ? FindRow(hit) : null;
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

        _searchBox.Margin = new Thickness(0, 0, 0, 14);
        _searchBox.Box.TextChanged += (_, _) =>
        {
            if (_searchBox.Text.Trim().Length == 0 && S.Selected != "search") return;
            S.Selected = _searchBox.Text.Trim().Length > 0 ? "search" : "smart:Today";
            BuildContent();
            BuildSidebar();
            if (_narrow && _searchBox.Text.Trim().Length > 0 && !_searchBox.Box.IsKeyboardFocusWithin) ShowContent();
        };
        _searchBox.Box.KeyDown += (_, e) => { if (e.Key == Key.Enter) ShowContent(); };

        _back = IconButton(Glyph.ChevronLeft, "Lists", () => { _showContent = false; Layout(); });
        _back.Margin = new Thickness(0, 0, 8, 0);
        Leading.Children.Add(_back);
        AddAction(Glyph.Add, "New list (Ctrl+Shift+N)", () => _ = EditList(null));
        AddAction(Glyph.More, "More", () => MoreMenu());

        Action changed = () => { if (!Sheets.IsOpen) Refresh(); else _dirty = true; };
        Sheets.AllClosed += () => { if (_dirty) { _dirty = false; Refresh(); } };
        RemindersApp.Changed += changed;
        Closed += (_, _) => RemindersApp.Changed -= changed;
        LookChanged += Refresh;
        SizeChanged += (_, _) => Layout();
        PreviewKeyDown += OnKey;
        Activated += (_, _) => { if (RemindersApp.Reload()) RemindersApp.Reschedule(); };
        Refresh();
    }

    public void BringForward()
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        if (Sheets.IsOpen) return;
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.N) { ShowContent(); _quick.Box.Focus(); e.Handled = true; }
        else if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.N) { _ = EditList(null); e.Handled = true; }
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.F) { _showContent = false; Layout(); _searchBox.Box.Focus(); e.Handled = true; }
    }

    void Refresh()
    {
        Background = WindowBackground;
        BuildSidebar();
        BuildContent();
        Layout();
    }

    void Layout()
    {
        _narrow = ActualWidth > 0 && ActualWidth < 760;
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
            _split.ColumnDefinitions[0].Width = new GridLength(Math.Clamp(ActualWidth * 0.3, 280, 360));
            _split.ColumnDefinitions[1].Width = new GridLength(1, GridUnitType.Star);
            _sidebarScroll.Visibility = Visibility.Visible;
            _content.Visibility = Visibility.Visible;
            _back.Visibility = Visibility.Collapsed;
        }
    }

    void ShowContent() { _showContent = true; Layout(); }

    void Select(string key)
    {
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
        if (D.Items.FirstOrDefault(r => r.Id == id) is not { } r) return;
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
        var card = new StackPanel();
        var lists = D.Lists.OrderBy(l => l.Order).ToList();
        for (int i = 0; i < lists.Count; i++)
        {
            var l = lists[i];
            bool sel = S.Selected == l.Id;
            var row = new DockPanel { Margin = new Thickness(10, 6, 12, 6) };
            var circle = new Border { Width = 32, Height = 32, CornerRadius = new CornerRadius(16), Background = TimeKit.Brush(l.Color), Child = Ui.Icon(l.Icon, 15, Brushes.White), Margin = new Thickness(0, 0, 12, 0) };
            DockPanel.SetDock(circle, Dock.Left);
            row.Children.Add(circle);
            var count = Text(D.Items.Count(r => r.ListId == l.Id && !r.Completed && r.ParentId is null).ToString(CultureInfo.CurrentCulture), 15, sub: true);
            DockPanel.SetDock(count, Dock.Right);
            row.Children.Add(count);
            row.Children.Add(Text(l.Name, 16));
            var b = TimeKit.Pressable(row, () => Select(l.Id), l.Name, sel ? P.CardHover : Brushes.Transparent);
            b.MouseRightButtonUp += (_, e) => { e.Handled = true; ListMenu(l, b); };
            card.Children.Add(b);
            if (i < lists.Count - 1) card.Children.Add(new Rectangle { Height = 1, Fill = P.Line, Margin = new Thickness(54, 0, 0, 0) });
        }
        _sidebar.Children.Add(Card(card, 14, new Thickness(4)));
        var add = new GlassButton(Glyph.Add, "Add List") { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 0) };
        add.SetRest(Brushes.Transparent);
        add.SetForeground(P.AccentText);
        add.BorderThickness = new Thickness(0);
        add.Click += () => _ = EditList(null);
        _sidebar.Children.Add(add);
    }

    void ListMenu(ReminderList l, FrameworkElement anchor)
    {
        ShowMenu(new List<MenuItemSpec>
        {
            new(Glyph.Edit, "Edit list", () => _ = EditList(l)),
            new(S.ShowCompleted.Contains(l.Id) ? Glyph.Hide : Glyph.View, S.ShowCompleted.Contains(l.Id) ? "Hide completed" : "Show completed", () => ToggleCompleted(l.Id)),
            new(Glyph.Upload, "Export list (.ics)…", () => Export(l.Id)),
            new("-", "-", null),
            new(Glyph.Delete, "Delete list", () => _ = DeleteList(l), Enabled: D.Lists.Count > 1, Danger: true),
        }, anchor, l.Name);
    }

    void ToggleCompleted(string key)
    {
        if (!S.ShowCompleted.Remove(key)) S.ShowCompleted.Add(key);
        RemindersApp.SaveSettings();
        BuildContent();
    }

    async Task DeleteList(ReminderList l)
    {
        int n = D.Items.Count(r => r.ListId == l.Id);
        if (!await Sheets.Confirm($"Delete “{l.Name}”?", n == 0 ? "The list is empty." : $"This also deletes its {n} reminder{(n == 1 ? "" : "s")}.", "Delete", danger: true)) return;
        D.Lists.Remove(l);
        D.Items.RemoveAll(r => r.ListId == l.Id);
        if (S.Selected == l.Id) S.Selected = "smart:Today";
        RemindersApp.Save();
    }

    async Task EditList(ReminderList? existing)
    {
        string name = existing?.Name ?? "", color = existing?.Color ?? TimeKit.Colors[(D.Lists.Count * 3) % TimeKit.Colors.Length], icon = existing?.Icon ?? ListIcons[0];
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
            var cancel = new GlassButton(null, "Cancel");
            cancel.Click += () => done(false);
            var save = new GlassButton(null, "Done", accent: true);
            save.Click += () => { if (name.Trim().Length > 0) done(true); };
            s.Children.Add(SheetHost.Buttons(cancel, save));
            return TimeKit.Scroll(s, 700);
        }, 520);
        if (ok != true) return;
        if (existing is null)
        {
            var l = new ReminderList { Name = name.Trim(), Color = color, Icon = icon, Order = D.Lists.Count == 0 ? 0 : D.Lists.Max(x => x.Order) + 1 };
            D.Lists.Add(l);
            S.Selected = l.Id;
        }
        else { existing.Name = name.Trim(); existing.Color = color; existing.Icon = icon; }
        RemindersApp.Save();
    }

    // ───────── content ─────────

    /// <summary>What the right side shows: its title, colour, the reminders and whether new ones go into a list.</summary>
    (string title, Brush color, List<Reminder> items, string? listId, bool grouped, SmartList? smart) Current()
    {
        var now = DateTime.Now;
        if (S.Selected == "search")
        {
            var q = _searchBox.Text.Trim();
            var found = D.Items.Where(r => r.Title.Contains(q, StringComparison.CurrentCultureIgnoreCase) || (r.Notes?.Contains(q, StringComparison.CurrentCultureIgnoreCase) ?? false)).OrderBy(r => r.Completed).ThenBy(r => r.Due ?? DateTime.MaxValue).ToList();
            return ($"Results for “{q}”", P.Text, found, null, false, null);
        }
        if (S.Selected.StartsWith("smart:") && Enum.TryParse<SmartList>(S.Selected[6..], out var sl))
        {
            var meta = Smart.First(x => x.list == sl);
            var items = D.Items.Where(r => r.ParentId is null && (ReminderLogic.InSmartList(r, sl, now) || _justCompleted.Contains(r.Id) || sl != SmartList.Completed && r.Completed && S.ShowCompleted.Contains(S.Selected) && (sl == SmartList.All || sl == SmartList.Flagged && r.Flagged)));
            var sorted = sl == SmartList.Completed ? items.OrderByDescending(r => r.CompletedAt).ToList()
                : sl is SmartList.Today or SmartList.Scheduled ? items.OrderBy(r => r.Due).ThenBy(r => r.Order).ToList()
                : items.OrderBy(r => D.Lists.FindIndex(l => l.Id == r.ListId)).ThenBy(r => r.Order).ToList();
            return (meta.name, TimeKit.Brush(meta.color), sorted, sl == SmartList.Completed ? null : DefaultListFor(sl), sl is SmartList.Scheduled or SmartList.All or SmartList.Today, sl);
        }
        var list = RemindersApp.List(S.Selected) ?? RemindersApp.DefaultList;
        bool showDone = S.ShowCompleted.Contains(list.Id);
        var own = D.Items.Where(r => r.ListId == list.Id && r.ParentId is null && (!r.Completed || showDone || _justCompleted.Contains(r.Id)))
            .OrderBy(r => r.Completed && !_justCompleted.Contains(r.Id)).ThenBy(r => r.Order).ToList();
        return (list.Name, TimeKit.Brush(list.Color), own, list.Id, false, null);
    }

    static string? DefaultListFor(SmartList sl) => RemindersApp.DefaultList.Id;

    void BuildContent()
    {
        var (title, color, items, listId, grouped, smart) = Current();
        TitleText.Text = title;
        TitleText.Foreground = color;
        int open = items.Count(r => !r.Completed);
        SetSubtitle(smart == SmartList.Completed ? $"{items.Count} completed" : open == 0 ? null : $"{open} reminder{(open == 1 ? "" : "s")}");
        _quick.Visibility = smart == SmartList.Completed || S.Selected == "search" ? Visibility.Collapsed : Visibility.Visible;
        _rows.Children.Clear();
        if (items.Count == 0)
        {
            var empty = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 90, 0, 0) };
            var t = Text(smart == SmartList.Today ? "Nothing due today" : S.Selected == "search" ? "No results" : "No Reminders", 22, sub: true, weight: FontWeights.SemiBold);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            empty.Children.Add(t);
            if (S.Selected != "search" && smart != SmartList.Completed)
            {
                var h = Text("Type below to add one. Dates, times and repeats are understood as you type.", 14, sub: true, wrap: true);
                h.MaxWidth = 360;
                h.TextAlignment = TextAlignment.Center;
                h.Margin = new Thickness(0, 8, 0, 0);
                empty.Children.Add(h);
            }
            _rows.Children.Add(empty);
            return;
        }
        bool reorder = listId is not null && smart is null && S.Selected != "search";
        var now = DateTime.Now;
        string? section = null;
        foreach (var r in items)
        {
            if (grouped && !r.Completed)
            {
                string sec = r.Due is not { } d ? "No date" : d.Date < now.Date ? "Overdue" : d.Date == now.Date ? "Today" : d.Date == now.Date.AddDays(1) ? "Tomorrow"
                    : d.Date < now.Date.AddDays(7) ? d.ToString("dddd", CultureInfo.CurrentCulture) : d.ToString(d.Year == now.Year ? "MMMM" : "MMMM yyyy", CultureInfo.CurrentCulture);
                if (smart == SmartList.All) sec = RemindersApp.List(r.ListId)?.Name ?? "";
                if (sec != section)
                {
                    section = sec;
                    var h = Text(sec, 18, weight: FontWeights.Bold);
                    h.Foreground = sec == "Overdue" ? TimeKit.Red : smart == SmartList.All ? TimeKit.Brush(RemindersApp.List(r.ListId)?.Color) : P.Text;
                    h.Margin = new Thickness(8, 16, 0, 4);
                    _rows.Children.Add(h);
                }
            }
            _rows.Children.Add(MakeRow(r, reorder, 0));
            if (!r.Completed || S.ShowCompleted.Contains(S.Selected))
                foreach (var sub in D.Items.Where(x => x.ParentId == r.Id && (!x.Completed || S.ShowCompleted.Contains(S.Selected) || _justCompleted.Contains(x.Id))).OrderBy(x => x.Order))
                    _rows.Children.Add(MakeRow(sub, false, 1));
        }
        if (listId is not null && smart is null)
        {
            int done = D.Items.Count(r => r.ListId == listId && r.Completed && r.ParentId is null);
            if (done > 0)
            {
                var more = new GlassButton(null, S.ShowCompleted.Contains(listId) ? "Hide completed" : $"Show {done} completed") { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(8, 14, 0, 0) };
                more.SetRest(Brushes.Transparent);
                more.BorderThickness = new Thickness(0);
                more.SetForeground(P.AccentText);
                more.Click += () => ToggleCompleted(listId);
                _rows.Children.Add(more);
            }
        }
    }

    ReminderRow MakeRow(Reminder r, bool reorder, int indent)
    {
        var list = RemindersApp.List(r.ListId);
        var row = new ReminderRow(this, r, TimeKit.Brush(list?.Color ?? "#007AFF"), reorder, indent);
        return row;
    }

    static ReminderRow? FindRow(DependencyObject? d)
    {
        while (d is not null && d is not ReminderRow) d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        return d as ReminderRow;
    }

    // ───────── actions used by rows ─────────

    internal void ToggleDone(Reminder r)
    {
        bool wasDone = r.Completed;
        bool moved = RemindersApp.Toggle(r);
        if (moved) { Toast($"Next: {ReminderLogic.DueText(r, DateTime.Now, TimeKit.Use24h)}"); return; }
        if (!wasDone)
        {
            // Stay visible (ticked) for a moment, like iOS, then tidy away.
            _justCompleted.Add(r.Id);
            BuildContent();
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.6) };
            t.Tick += (_, _) => { t.Stop(); if (_justCompleted.Remove(r.Id)) BuildContent(); };
            t.Start();
            Toast("Completed", "Undo", () => { r.Completed = false; r.CompletedAt = null; _justCompleted.Remove(r.Id); RemindersApp.Save(); });
        }
    }

    internal void ToggleFlag(Reminder r)
    {
        r.Flagged = !r.Flagged;
        RemindersApp.Save(reschedule: false);
    }

    internal void Delete(Reminder r)
    {
        var copy = D.Items.Where(x => x.Id == r.Id || x.ParentId == r.Id).ToList();
        RemindersApp.Delete(r);
        Toast($"Deleted “{r.Title}”", "Undo", () => { D.Items.AddRange(copy); RemindersApp.Save(); });
    }

    internal void RowMenu(Reminder r, FrameworkElement? anchor)
    {
        var items = new List<MenuItemSpec>
        {
            new(Glyph.Edit, "Details…", () => _ = EditReminder(r)),
            new(Glyph.Check, r.Completed ? "Mark as not completed" : "Mark as completed", () => ToggleDone(r)),
            new("", r.Flagged ? "Unflag" : "Flag", () => ToggleFlag(r)),
            new(Glyph.Add, "Add subtask", () => _ = AddSubtask(r), Enabled: r.ParentId is null),
            new("", "Due today", () => { r.Due = DateTime.Today; r.HasTime = false; RemindersApp.Save(); }),
            new("", "Due tomorrow", () => { r.Due = DateTime.Today.AddDays(1); r.HasTime = false; RemindersApp.Save(); }),
            new("-", "-", null),
            new(Glyph.Delete, "Delete", () => Delete(r), Danger: true),
        };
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
        var siblings = D.Items.Where(x => x.ListId == r.ListId && x.ParentId is null && !x.Completed).OrderBy(x => x.Order).ToList();
        int from = siblings.IndexOf(r);
        if (from < 0) return;
        int to = Math.Clamp(from + steps, 0, siblings.Count - 1);
        siblings.RemoveAt(from);
        siblings.Insert(to, r);
        for (int i = 0; i < siblings.Count; i++) siblings[i].Order = i;
        RemindersApp.Save(reschedule: false);
    }

    // ───────── quick add ─────────

    void UpdateQuickHint()
    {
        var text = _quick.Text.Trim();
        if (text.Length == 0) { _quickHint.Visibility = Visibility.Collapsed; return; }
        var p = QuickAddParser.Parse(text, DateTime.Now);
        if (!p.FoundAnything) { _quickHint.Visibility = Visibility.Collapsed; return; }
        var parts = new List<string> { "“" + p.Title + "”" };
        if (p.Due is { } d) parts.Add(ReminderLogic.DueText(new Reminder { Due = d, HasTime = p.HasTime }, DateTime.Now, TimeKit.Use24h));
        if (p.RRule is { } rr) parts.Add(RepeatPicker.Describe(rr, p.Due ?? DateTime.Today));
        if (p.Priority > 0) parts.Add(p.Priority + " priority");
        if (p.Flagged) parts.Add("Flagged");
        _quickHint.Text = string.Join("  ·  ", parts);
        _quickHint.Foreground = P.SubText;
        _quickHint.Visibility = Visibility.Visible;
    }

    void QuickAdd()
    {
        var text = _quick.Text.Trim();
        if (text.Length == 0) return;
        var (_, _, _, listId, _, smart) = Current();
        var p = QuickAddParser.Parse(text, DateTime.Now);
        var target = listId ?? RemindersApp.DefaultList.Id;
        var r = new Reminder
        {
            Title = p.Title, ListId = target, Due = p.Due, HasTime = p.HasTime, RRule = p.RRule, Priority = p.Priority,
            Flagged = p.Flagged || smart == SmartList.Flagged, Order = RemindersApp.NextOrder(target),
        };
        if (smart == SmartList.Today && r.Due is null) r.Due = DateTime.Today;
        if (smart == SmartList.Scheduled && r.Due is null) r.Due = DateTime.Today;
        D.Items.Add(r);
        _quick.Text = "";
        RemindersApp.Save();
        _quick.Box.Focus();
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () => _scroll.ScrollToEnd());
    }

    // ───────── details ─────────

    internal async Task EditReminder(Reminder r)
    {
        var e = new Reminder
        {
            Id = r.Id, ListId = r.ListId, Title = r.Title, Notes = r.Notes, Url = r.Url, Due = r.Due, HasTime = r.HasTime, RRule = r.RRule,
            Priority = r.Priority, Flagged = r.Flagged, Completed = r.Completed, CompletedAt = r.CompletedAt, Created = r.Created, Order = r.Order, ParentId = r.ParentId,
        };
        var subtasks = D.Items.Where(x => x.ParentId == r.Id).OrderBy(x => x.Order).ToList();
        var newSubs = new List<string>();
        var result = await Sheets.Show<string?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("Details"));
            var title = new GlassTextBox("Title", e.Title, 18);
            var notes = new GlassTextBox("Notes", e.Notes ?? "", 15) { Margin = new Thickness(0, 8, 0, 0) };
            notes.Box.AcceptsReturn = true;
            notes.Box.TextWrapping = TextWrapping.Wrap;
            notes.Box.MinHeight = 80;
            notes.Box.VerticalContentAlignment = VerticalAlignment.Top;
            var url = new GlassTextBox("URL", e.Url ?? "", 15) { Margin = new Thickness(0, 8, 0, 14) };
            s.Children.Add(title);
            s.Children.Add(notes);
            s.Children.Add(url);

            var dateSwitch = new ToggleSwitch(e.Due is not null);
            var timeSwitch = new ToggleSwitch(e.Due is not null && e.HasTime);
            var dateButton = new GlassButton(null, "") { MinWidth = 150 };
            var timeButton = new GlassButton(null, "") { MinWidth = 110 };
            var repeatText = Ui.Text("", 15, Theme.SubText);
            void Show()
            {
                dateButton.Text = e.Due is { } d ? d.ToString("ddd d MMM yyyy", CultureInfo.CurrentCulture) : "";
                timeButton.Text = e.Due is { } t && e.HasTime ? TimeKit.Time(t) : "";
                dateButton.Visibility = e.Due is null ? Visibility.Collapsed : Visibility.Visible;
                timeButton.Visibility = e.HasTime && e.Due is not null ? Visibility.Visible : Visibility.Collapsed;
                repeatText.Text = RepeatPicker.Describe(e.RRule, e.Due ?? DateTime.Today);
            }
            dateSwitch.Toggled += on => { e.Due = on ? (e.Due ?? DateTime.Today) : null; if (!on) { e.HasTime = false; timeSwitch.IsOn = false; } Show(); };
            timeSwitch.Toggled += on =>
            {
                if (on) { e.Due = (e.Due ?? DateTime.Today).Date + (DateTime.Now.TimeOfDay.Hours + 1 is var h && h < 24 ? TimeSpan.FromHours(h) : TimeSpan.FromHours(9)); e.HasTime = true; dateSwitch.IsOn = true; }
                else { e.HasTime = false; if (e.Due is { } d) e.Due = d.Date; }
                Show();
            };
            dateButton.Click += async () => { if (await TimeKit.PickDate(Sheets, e.Due ?? DateTime.Today) is { } d) { e.Due = d.Date + (e.HasTime && e.Due is { } old ? old.TimeOfDay : TimeSpan.Zero); Show(); } };
            timeButton.Click += async () => { if (await TimeKit.PickTime(Sheets, e.Due?.TimeOfDay ?? TimeSpan.FromHours(9)) is { } t) { e.Due = (e.Due ?? DateTime.Today).Date + t; Show(); } };
            var dateRight = new StackPanel { Orientation = Orientation.Horizontal };
            dateRight.Children.Add(dateButton);
            dateButton.Margin = new Thickness(0, 0, 10, 0);
            dateRight.Children.Add(dateSwitch);
            var timeRight = new StackPanel { Orientation = Orientation.Horizontal };
            timeButton.Margin = new Thickness(0, 0, 10, 0);
            timeRight.Children.Add(timeButton);
            timeRight.Children.Add(timeSwitch);
            Show();
            s.Children.Add(TimeKit.Group(
                TimeKit.Row("Date", dateRight, null, "", TimeKit.Red),
                TimeKit.Row("Time", timeRight, null, "", TimeKit.Brush("#007AFF")),
                TimeKit.Row("Repeat", repeatText, async () =>
                {
                    var (ok, rule) = await RepeatPicker.Pick(Sheets, e.RRule, e.Due ?? DateTime.Today);
                    if (!ok) return;
                    e.RRule = rule;
                    if (rule is not null && e.Due is null) { e.Due = DateTime.Today; dateSwitch.IsOn = true; }
                    Show();
                }, "", TimeKit.Brush("#8E8E93"))));

            var flag = new ToggleSwitch(e.Flagged);
            flag.Toggled += on => e.Flagged = on;
            var prio = new Segmented(new[] { "None", "Low", "Medium", "High" }, (int)e.Priority, Theme.GlassFill, Theme.AccentBrush, Theme.Text);
            prio.Changed += i => e.Priority = (ReminderPriority)i;
            var lists = D.Lists.OrderBy(l => l.Order).ToList();
            var listName = Ui.Text(RemindersApp.List(e.ListId)?.Name ?? "", 15, Theme.SubText);
            s.Children.Add(TimeKit.Group(
                TimeKit.Row("Flag", flag, null, "", TimeKit.Orange),
                TimeKit.Row("Priority", prio, null, "", TimeKit.Red),
                TimeKit.Row("List", listName, e.ParentId is not null ? null : async () =>
                {
                    int i = await TimeKit.PickOne(Sheets, "List", lists.Select(l => l.Name).ToList(), lists.FindIndex(l => l.Id == e.ListId));
                    if (i >= 0) { e.ListId = lists[i].Id; listName.Text = lists[i].Name; }
                }, "", TimeKit.Brush(RemindersApp.List(e.ListId)?.Color))));

            if (e.ParentId is null)
            {
                s.Children.Add(TimeKit.Caption("Subtasks"));
                var subList = new StackPanel();
                void FillSubs()
                {
                    subList.Children.Clear();
                    foreach (var st in subtasks)
                    {
                        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
                        var check = new GlassCheckBox(st.Title, null, st.Completed);
                        check.Changed += on => { st.Completed = on; st.CompletedAt = on ? DateTime.Now : null; };
                        var del = new GlassButton(Glyph.Delete, null, circle: true);
                        AutomationProperties.SetName(del, "Delete subtask");
                        del.Click += () => { D.Items.Remove(st); subtasks.Remove(st); FillSubs(); };
                        DockPanel.SetDock(del, Dock.Right);
                        row.Children.Add(del);
                        row.Children.Add(check);
                        subList.Children.Add(row);
                    }
                    foreach (var n in newSubs) subList.Children.Add(Ui.Text("• " + n, 15));
                }
                FillSubs();
                s.Children.Add(subList);
                var addSub = new GlassTextBox("Add a subtask and press Enter", "", 15) { Margin = new Thickness(0, 4, 0, 14) };
                addSub.Box.KeyDown += (_, k) =>
                {
                    if (k.Key != Key.Enter || addSub.Text.Trim().Length == 0) return;
                    k.Handled = true;
                    newSubs.Add(addSub.Text.Trim());
                    addSub.Text = "";
                    FillSubs();
                };
                s.Children.Add(addSub);
            }

            var del = new GlassButton(Glyph.Delete, "Delete", danger: true);
            del.Click += () => done("delete");
            var cancel = new GlassButton(null, "Cancel");
            cancel.Click += () => done(null);
            var save = new GlassButton(null, "Done", accent: true);
            save.Click += () =>
            {
                e.Title = title.Text.Trim().Length > 0 ? title.Text.Trim() : e.Title;
                e.Notes = notes.Text.Trim().Length > 0 ? notes.Text.Trim() : null;
                e.Url = url.Text.Trim().Length > 0 ? url.Text.Trim() : null;
                done("save");
            };
            s.Children.Add(SheetHost.Buttons(del, cancel, save));
            title.Loaded += (_, _) => title.Box.Focus();
            return TimeKit.Scroll(s, 760);
        }, 620);
        if (result == "delete") { Delete(r); return; }
        if (result != "save") { RemindersApp.Save(reschedule: false); return; } // subtasks ticked in the sheet stay ticked
        r.Title = e.Title; r.Notes = e.Notes; r.Url = e.Url; r.Due = e.Due; r.HasTime = e.HasTime && e.Due is not null; r.RRule = e.RRule;
        r.Priority = e.Priority; r.Flagged = e.Flagged;
        if (r.ListId != e.ListId) { r.ListId = e.ListId; r.Order = RemindersApp.NextOrder(e.ListId); foreach (var st in D.Items.Where(x => x.ParentId == r.Id)) st.ListId = e.ListId; }
        foreach (var n in newSubs) D.Items.Add(new Reminder { Title = n, ListId = r.ListId, ParentId = r.Id, Order = RemindersApp.NextOrder(r.ListId) });
        RemindersApp.Save();
    }

    // ───────── menu, import, export ─────────

    void MoreMenu()
    {
        var key = S.Selected;
        bool canShow = !key.StartsWith("smart:Completed") && key != "search" && key != "smart:Today" && key != "smart:Scheduled";
        var items = new List<MenuItemSpec>
        {
            new(S.ShowCompleted.Contains(key) ? Glyph.Hide : Glyph.View, S.ShowCompleted.Contains(key) ? "Hide completed" : "Show completed", () => ToggleCompleted(key), Enabled: canShow),
            new("-", "-", null),
            new(Glyph.Download, "Import (.ics or backup)…", () => _ = PickImport()),
            new(Glyph.Upload, "Export all as .ics…", () => Export(null)),
            new(Glyph.Upload, "Back up as JSON…", ExportJson),
            new("-", "-", null),
            new(S.Notifications ? Glyph.Check : "", "Notifications", () => { S.Notifications = !S.Notifications; RemindersApp.Save(); },
                Hint: "Windows shows due reminders even when this app is closed"),
        };
        items.AddRange(LookMenuItems(S.Look, SetAppLook));
        ShowMenu(items, Actions.Children.OfType<FrameworkElement>().LastOrDefault(), "Reminders");
    }

    void SetAppLook(AppLook look)
    {
        S.Look = look;
        RemindersApp.SaveSettings();
        SetLook(look);
    }

    async Task PickImport()
    {
        var dlg = new Arctolite.UI.ArctolitePicker.OpenFileDialog { Filter = "Reminders (*.ics;*.json)|*.ics;*.json|All files|*.*", Title = "Import reminders" };
        if (dlg.ShowDialog(this) == true) await Import(dlg.FileName);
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

    void Export(string? listId)
    {
        var name = listId is null ? "Reminders" : RemindersApp.List(listId)?.Name ?? "Reminders";
        var dlg = new Arctolite.UI.ArctolitePicker.SaveFileDialog { Filter = "iCalendar (*.ics)|*.ics", FileName = name + ".ics", Title = "Export reminders" };
        if (dlg.ShowDialog(this) != true) return;
        try { RemindersApp.ExportIcs(dlg.FileName, listId); Toast("Exported"); }
        catch (Exception ex) { Toast("Couldn't export: " + ex.Message); }
    }

    void ExportJson()
    {
        var dlg = new Arctolite.UI.ArctolitePicker.SaveFileDialog { Filter = "Backup (*.json)|*.json", FileName = "Reminders backup.json", Title = "Back up reminders" };
        if (dlg.ShowDialog(this) != true) return;
        try { RemindersApp.ExportJson(dlg.FileName); Toast("Backed up"); }
        catch (Exception ex) { Toast("Couldn't save: " + ex.Message); }
    }
}
