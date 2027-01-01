using Arctolite.Core.Files;
using Arctolite.Core.Settings;
using Arctolite.Files;
using Arctolite.Services;
using Arctolite.UI.Apps;
using Arctolite.UI.Apps.Music;

namespace Arctolite.UI;

/// <summary>
/// Arctolite Files: places at the left, one folder or two side by side, a bar for what is selected, one for what is copied,
/// one for what is being done. (Doing things with files is in FilesWindow.Work.cs, menus in FilesWindow.Menus.cs.)
/// </summary>
public sealed partial class FilesWindow : AppWindow
{
    static MacFilesSettings M => FilesApp.Settings; static FilesSettings S => FilesApp.Settings.Files; static readonly List<FilesWindow> Open_ = [];
    readonly Grid _page = new(), _panes = new(); readonly Border _side = new() { Width = 216 }; readonly StackPanel _bars = new(), _places = new(); readonly Border _bin = new() { Margin = new(8, 4, 4, 10) }; readonly GlassTextBox _search = new("Search") { Width = 210, VerticalAlignment = VerticalAlignment.Center }; readonly QuickLookLayer _look; readonly Watcher _drives; readonly GlassButton _undo, _viewButton, _two;
    readonly FilePane _left; FilePane? _right; FilePane _active; bool _quiet; List<Volume> _volumes = []; readonly DispatcherTimer _typing = new() { Interval = TimeSpan.FromMilliseconds(120) };
    public FilePane Active => _active; public FilePane Left => _left; public FilePane? Right => _right; public bool Picking { get; private set; } public bool Typing => _search.Box.IsFocused; internal QuickLookLayer Look_ => _look;

    public FilesWindow() : base(FilesApp.Info, FilesApp.Settings.Look, 1180, 760)
    {
        TitleText.IsVisible = Subtitle.IsVisible = false; _left = _active = new FilePane(this); Body.RowDefinitions = new("*,Auto"); Body.Children.Add(_page); Grid.SetRow(_bars, 1); Body.Children.Add(_bars); _page.ColumnDefinitions = new("Auto,*"); { var s = new DockPanel(); DockPanel.SetDock(_bin, Dock.Bottom); s.Children.Add(_bin); s.Children.Add(new ScrollViewer { Content = _places, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }); _side.Child = s; } _page.Children.Add(_side); Grid.SetColumn(_panes, 1); _page.Children.Add(_panes); _look = new(this); Grid.SetRowSpan(_look, 2); Root.Children.Insert(2, _look);
        _look.Stepped += by => { if (_active.Grid_.Step(by) && _active.Chosen is [var e]) _look.Show(e); }; _look.OpenWanted += e => _ = _active.Open(e); _look.ShareWanted += (e, at) => Share([e.Path], at);
        Leading.Children.Add(IconButton("sf:sidebar.left", "Side bar", () => { S.ShowSidebar = !S.ShowSidebar; FilesApp.Save(); Fit(); })); Actions.Children.Add(_search); _undo = AddAction("sf:arrow.uturn.backward", "Undo", () => _ = Undo()); AddAction("sf:folder.badge.plus", "New folder", () => _ = NewFolder()); _viewButton = AddAction("sf:square.grid.2x2", "View", () => ViewMenu(_viewButton!)); _two = AddAction("sf:rectangle.split.2x1", "Two panes", () => ShowTwo(_right is null)); GlassButton more = null!; more = AddAction("sf:ellipsis", "More", () => MoreMenu(more));
        _search.Box.TextChanged += (_, _) => { if (_quiet) return; _typing.Stop(); _typing.Start(); }; _typing.Tick += (_, _) => { _typing.Stop(); _active.Type(_search.Text); }; _search.Box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; _typing.Stop(); _active.Type(_search.Text); _ = _active.Deep(e.KeyModifiers.HasFlag(KeyModifiers.Alt)); } else if (e.Key is Key.Down or Key.Tab) { e.Handled = true; _active.Grid_.Focus(); if (_active.Grid_.Selected.Count == 0 && _active.Grid_.Items.Count > 0) _active.Grid_.Select([_active.Grid_.Items[0].Path], true); } };
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel); LookChanged += () => { foreach (var b in Leading.Children.Concat(Actions.Children).OfType<GlassButton>()) b.SetForeground(P.Text); BuildSidebar(); foreach (var p in Panes) p.Repaint(); Lay(); Bars(); }; SizeChanged += (_, _) => Fit(); _drives = new(p => Dispatcher.UIThread.Post(() => _ = ReadDrives())); _drives.Set(["/Volumes"]); FilesApp.History.Changed += Undoable;
        Activated += (_, _) => { foreach (var p in Panes) if (Environment.TickCount64 - _left_ > 1500) _ = p.Refresh(); }; Deactivated += (_, _) => _left_ = Environment.TickCount64; Closing += OnClosing; Closed += (_, _) => { Open_.Remove(this); FilesApp.History.Changed -= Undoable; _drives.Dispose(); _typing.Stop(); foreach (var p in Panes) p.Close(); _look.Close(); };
        _left.Changed += Titles; Lay(); BuildSidebar(); Undoable(); bool first = Open_.Count == 0; Open_.Add(this); if (!(first && S.RestoreTabs && Restore())) _ = _left.Go(Spots.Home, null, false); _ = ReadDrives(); if (first) _ = Task.Run(Unfinished.TidyUp);
    }
    long _left_; public IEnumerable<FilePane> Panes => _right is null ? [_left] : [_left, _right]; public void EachPane(Action<FilePane> f) { foreach (var w in Open_) foreach (var p in w.Panes) f(p); }
    /// <summary>The one made last (it asks for its menu bar while it is made).</summary>
    internal static FilesWindow? Newest => Open_.LastOrDefault();
    /// <summary>The window in front.</summary>
    public static FilesWindow? Front => Open_.FirstOrDefault(w => w.IsActive) ?? Open_.LastOrDefault();

    // ───────── tabs that come back ─────────

    bool Restore()
    {
        var l = S.SavedTabs.Where(t => t.Path.Length > 0).ToList(); if (l.Count == 0) return false;
        void Put(FilePane p, int side) { var mine = l.Where(t => t.Pane == side).ToList(); if (mine.Count > 0) p.SetTabs(mine.Select(t => new FileTab { At = t.Path, View = t.View }).ToList(), Math.Max(0, mine.FindIndex(t => t.Active))); else _ = p.Go(Spots.Home, null, false); } Put(_left, 0); if (l.Any(t => t.Pane == 1)) { MakeRight(); Put(_right!, 1); } Titles(); return true;
    }
    void SaveTabs() { S.SavedTabs = Panes.SelectMany((p, i) => p.Tabs.Select((t, n) => new FilesSavedTab { Pane = i, Path = t.At, View = t.View, Active = n == p.Tab })).ToList(); FilesApp.Save(); }

    /// <summary>Folders and files opened with the app.</summary>
    public async void OpenPaths(IReadOnlyList<string> paths) { foreach (var p in paths) { if (Disk.IsFolder(p) && !Packages.Is(p)) _active.AddTab(p.TrimEnd('/') is { Length: > 0 } x ? x : "/", true); else if (Archives.Is(p)) _active.AddTab(Place.Zip(p), true); else { _active.AddTab(Disk.Parent(p), true); await _active.Go(Disk.Parent(p), p, false); } } Titles(); }

    // ───────── how it's laid out ─────────

    void Fit() { _side.IsVisible = S.ShowSidebar && Bounds.Width >= 620; _search.Width = Bounds.Width < 760 ? 150 : 210; bool stacked = _right is not null && Bounds.Width < 760; if (stacked != _stacked) Lay(); Bars(); }
    bool _stacked;
    void Lay()
    {
        _panes.Children.Clear(); _panes.ColumnDefinitions.Clear(); _panes.RowDefinitions.Clear(); _stacked = _right is not null && Bounds.Width is > 0 and < 760; Border Box(FilePane p) { (p.Parent as Border)?.Child = null; return new Border { Child = p, CornerRadius = new(12), Margin = new(4), BorderBrush = P.Line, BorderThickness = new(_right is null ? 0 : 1), Background = P.IsLight ? P.Bar : Brushes.Transparent }; } var a = Box(_left); _panes.Children.Add(a); if (_right is null) return;
        var b = Box(_right); var grip = new GridSplitter { Background = Brushes.Transparent, ResizeBehavior = GridResizeBehavior.PreviousAndNext }; AutomationProperties.SetName(grip, "Move the divider"); grip.Margin = _stacked ? new(0, -3) : new(-3, 0); grip.ZIndex = 1; double k = M.Split; if (_stacked) { _panes.RowDefinitions = [new(k, GridUnitType.Star), new(14, GridUnitType.Pixel), new(1 - k, GridUnitType.Star)]; Grid.SetRow(grip, 1); Grid.SetRow(b, 2); grip.ResizeDirection = GridResizeDirection.Rows; } else { _panes.ColumnDefinitions = [new(k, GridUnitType.Star), new(14, GridUnitType.Pixel), new(1 - k, GridUnitType.Star)]; Grid.SetColumn(grip, 1); Grid.SetColumn(b, 2); grip.ResizeDirection = GridResizeDirection.Columns; }
        grip.DragCompleted += (_, _) => { double x = _stacked ? _left.Bounds.Height : _left.Bounds.Width, y = _stacked ? _right!.Bounds.Height : _right!.Bounds.Width; if (x + y > 0) { M.Split = Math.Clamp(x / (x + y), 0.2, 0.8); FilesApp.Save(); } }; grip.DoubleTapped += (_, _) => { M.Split = 0.5; FilesApp.Save(); Lay(); }; _panes.Children.Add(grip); _panes.Children.Add(b); Mark();
    }
    void Mark() { foreach (var p in Panes) if (p.Parent is Border b && _right is not null) b.BorderBrush = p == _active ? P.AccentInk : P.Line; }
    void MakeRight() { if (_right is not null) return; _right = new FilePane(this); _right.Changed += Titles; Lay(); }
    public void ShowTwo(bool on, string? at = null) { if (on) { bool fresh = _right is null; MakeRight(); if (fresh || at is not null) _ = _right!.Go(at ?? _left.Folder ?? Spots.Home, null, !fresh); } else if (_right is { } r) { Activate(_left); (r.Parent as Border)?.Child = null; r.Close(); _right = null; Lay(); } Titles(); Bars(); }
    public void OpenOther(FilePane from, string at) { if (from == _right) _ = _left.Go(at); else ShowTwo(true, at); }
    public FilePane? Other => _right is null ? null : _active == _left ? _right : _left;
    public void Activate(FilePane p) { if (_active == p) return; _active = p; Mark(); SetSearch(p.Filter); Titles(); Bars(); }
    void SetSearch(string t) { if (_search.Text == t) return; _quiet = true; _search.Text = t; _quiet = false; } public void SearchCleared(FilePane p) { if (p == _active) { _typing.Stop(); SetSearch(""); } }
    void Titles() { Title = Place.Title(_active.At) + " – Files"; _viewButton.GlyphText = _active.View switch { FilesView.Tiles => "sf:square.grid.2x2", FilesView.List => "sf:list.bullet", FilesView.Gallery => "sf:rectangle.bottomthird.inset.filled", _ => "sf:rectangle.split.3x1" }; _two.SetForeground(_right is null ? P.Text : P.AccentInk); Lit(); }
    void Undoable() => Dispatcher.UIThread.Post(() => { var n = FilesApp.History.Next; _undo.IsEnabled = n is not null; _undo.ToolTip = n is null ? "Nothing to undo" : "Undo: " + n.Label + " (⌘Z)"; });
    public void SetPicking(bool on) { Picking = on; foreach (var p in Panes) { p.Grid_.Picking = on; if (!on) p.Grid_.SelectNone(); p.Repick(); } Bars(); }
    public void SelectionChanged(FilePane p) { if (p != _active) return; Bars(); if (_look.IsOpen && p.Chosen is [var e] && _look.Now?.Path != e.Path) _look.Show(e); }

    // ───────── the side bar ─────────

    readonly List<(string At, Border Row, TextBlock Name, TextBlock Icon)> _rows = [];
    async Task ReadDrives() { var v = await Task.Run(Drives.All); if (v.SequenceEqual(_volumes)) return; var gone = _volumes.Where(o => !v.Any(n => n.Path == o.Path)).ToList(); _volumes = v; BuildSidebar(); foreach (var g in gone) foreach (var p in Panes) if (p.At == g.Path || p.At.StartsWith(g.Path + "/")) { _ = p.Go(Spots.Home); Toast($"“{g.Name}” isn't connected any more."); } }
    internal static string TagCalled(int i) => S.TagNames[i];
    static Control Dot(int tag, double size) => new Ellipse { Width = size, Height = size, Fill = new SolidColorBrush(Files.Tags.Colours[tag].Color), VerticalAlignment = VerticalAlignment.Center };
    void BuildSidebar()
    {
        _places.Children.Clear(); _rows.Clear(); _places.Margin = new(8, 0, 4, 12);
        void Head(string t, Action? edit = null, string icon = "sf:ellipsis", string? does = null) { var d = new DockPanel { Margin = new(10, _places.Children.Count == 0 ? 0 : 12, 0, 2), Height = edit is null ? 22 : 36 }; if (edit is not null) { var b = IconButton(icon, does ?? "Change " + t.ToLowerInvariant(), edit, 36); DockPanel.SetDock(b, Dock.Right); d.Children.Add(b); } d.Children.Add(Ui.Text(t, 12, P.SubText, FontWeight.SemiBold)); _places.Children.Add(d); }
        Border Row(string at, string name, string icon, Control? lead = null, Control? tail = null, Action? menu = null, string? tip = null)
        {
            var d = new DockPanel(); var ic = Ui.Icon(icon, 14, P.SubText); Control l = lead ?? ic; l.Width = lead is null ? 20 : l.Width; l.Margin = lead is null ? new(0, 0, 8, 0) : new(4, 0, 12, 0); DockPanel.SetDock(l, Dock.Left); d.Children.Add(l); if (tail is not null) { DockPanel.SetDock(tail, Dock.Right); d.Children.Add(tail); } var t = Ui.Text(name, 13, P.Text); t.TextTrimming = TextTrimming.CharacterEllipsis; d.Children.Add(t);
            var b = new Border { Child = d, Height = 36, Padding = new(10, 0, 4, 0), CornerRadius = new(9), Background = Brushes.Transparent }; AutomationProperties.SetName(b, name); b.ToolTip = tip; Kit.Pressable(b, () => { if (Keyboard.Modifiers.HasFlag(KeyModifiers.Meta)) _active.AddTab(at, true); else _ = _active.Go(at); }, menu, Skin.Hover); _rows.Add((at, b, t, ic)); _places.Children.Add(b);
            if (Place.IsFolder(at)) TakesDrops(b, at); return b;
        }
        void Fav(string at, string name, string icon, bool own = false) => Row(at, name, icon, menu: () => ShowMenu([new("sf:plus.square.on.square", "Open in a new tab", () => _active.AddTab(at, true)), new("sf:rectangle.split.2x1", "Open on the other side", () => ShowTwo(true, at)), new("sf:chart.pie", "Storage map", () => _ = StorageMap(at)), new("sf:arrow.left.arrow.right.circle", "Compare with this side…", () => _ = Compare(_active.Folder, at), _active.Folder is not null && _active.Folder != at), .. own ? new MenuItemSpec[] { new("sf:minus.circle", "Remove from the side bar", () => { M.Pinned.Remove(at); FilesApp.Save(); EachWindow(w => w.BuildSidebar()); }) } : []], null), tip: Spots.Short(at));
        Head("Favourites"); Fav(Spots.Home, "Home", "sf:house"); Row(Place.Recent, "Recent", "sf:clock", tip: "Files you opened in the last 30 days"); foreach (var (n, i) in new[] { ("Desktop", "sf:menubar.dock.rectangle"), ("Documents", "sf:doc"), ("Downloads", "sf:arrow.down.circle") }) Fav(Spots.Of(n), n, i); Fav("/Applications", "Applications", "sf:square.grid.3x3"); if (Directory.Exists(Spots.Cloud)) Fav(Spots.Cloud, "iCloud Drive", "sf:icloud"); foreach (var p in M.Pinned.ToList()) Fav(p, Place.Title(p), "sf:folder", true);
        Head("Drives", () => _ = ConnectSheet(), "sf:plus", "Connect to a server"); foreach (var v in _volumes) { GlassButton? out_ = null; if (v.CanEject) { out_ = IconButton("sf:eject", "Eject " + v.Name, () => _ = Eject(v), 34); } Row(v.Path, v.Name, v.Network ? "sf:network" : v.Path == "/" ? "sf:internaldrive" : "sf:externaldrive", tail: out_, menu: () => ShowMenu([new("sf:chart.pie", "Storage map", () => _ = StorageMap(v.Path)), new("sf:eject", "Eject", () => _ = Eject(v), v.CanEject)], null), tip: v.Total > 0 ? $"{Words.Size(v.Free)} free of {Words.Size(v.Total)}" : null); }
        foreach (var v in M.Servers.Where(v => !_volumes.Any(o => o.Network && ServerAddress.Title(v.Url).StartsWith(o.Name + " on ", StringComparison.OrdinalIgnoreCase))).Take(6).ToList()) { var ic = Ui.Icon("sf:network", 14, P.SubText); ic.Width = 20; ic.Margin = new(0, 0, 8, 0); var d = new DockPanel(); d.Children.Add(ic); var t = Ui.Text(v.Name, 13, P.SubText); t.TextTrimming = TextTrimming.CharacterEllipsis; d.Children.Add(t); var b = new Border { Child = d, Height = 36, Padding = new(10, 0, 4, 0), CornerRadius = new(9), Background = Brushes.Transparent }; AutomationProperties.SetName(b, "Connect to " + v.Name); b.ToolTip = v.Url + " (not connected)"; Kit.Pressable(b, () => _ = Connect(v.Url), () => ShowMenu([new("sf:network", "Connect", () => _ = Connect(v.Url)), new("sf:minus.circle", "Forget this server", () => { M.Servers.Remove(v); FilesApp.Save(); Sidebars(); })], null), Skin.Hover); _places.Children.Add(b); }
        Head("Tags", () => _ = TagNames()); for (int t = 0; t < 7; t++) Row("tag:" + t, TagCalled(t), "", Dot(t, 12)); foreach (var o in M.OtherTags.ToList()) Row("tag:=" + o, o, "sf:tag", menu: () => ShowMenu([new("sf:plus.square.on.square", "Open in a new tab", () => _active.AddTab("tag:=" + o, true)), new("sf:minus.circle", "Remove from the side bar", () => { M.OtherTags.Remove(o); FilesApp.Save(); Sidebars(); })], null)); Head("Smart folders", () => _ = EditSmartFolders()); foreach (var f in SmartList) Row("smart:" + f.Name, f.Name, SmartGlyph, tip: SmartFolders.Describe(f));
        var tr = new Border { Height = 36, Padding = new(10, 0), CornerRadius = new(9), Background = Brushes.Transparent }; var td = new DockPanel(); var ti = Ui.Icon("sf:trash", 14, P.SubText); ti.Width = 20; ti.Margin = new(0, 0, 8, 0); td.Children.Add(ti); td.Children.Add(Ui.Text("Trash", 13, P.Text)); tr.Child = td; AutomationProperties.SetName(tr, "Trash"); Kit.Pressable(tr, () => { if (Keyboard.Modifiers.HasFlag(KeyModifiers.Meta)) _active.AddTab(Place.Trash, true); else _ = _active.Go(Place.Trash); }, TrashMenu, Skin.Hover); _rows.Add((Place.Trash, tr, (TextBlock)td.Children[1], ti)); DragDrop.SetAllowDrop(tr, true); DragDrop.AddDragOverHandler(tr, (_, e) => { e.Handled = true; e.DragEffects = DragDropEffects.Move; }); DragDrop.AddDropHandler(tr, (_, e) => { e.Handled = true; var f = FilesOf(e); Dispatcher.UIThread.Post(() => _ = Trash(f)); }); _bin.Child = tr; Lit();
    }
    static void EachWindow(Action<FilesWindow> f) { foreach (var w in Open_.ToList()) f(w); }
    void Lit() { var at = _active.At; foreach (var (to, row, name, icon) in _rows) { bool on = to == at; row.Background = on ? P.Card : Brushes.Transparent; row.BorderBrush = P.Line; row.BorderThickness = new(on ? 1 : 0); name.FontWeight = on ? FontWeight.SemiBold : FontWeight.Normal; icon.Foreground = on ? P.Text : P.SubText; } }
    async Task Eject(Volume v) { foreach (var p in Panes) if (p.At == v.Path || p.At.StartsWith(v.Path + "/")) await p.Go(Spots.Home); var no = await Task.Run(() => Drives.Eject(v.Path)); Toast(no ?? $"“{v.Name}” can be unplugged now."); _ = ReadDrives(); }

    // ───────── the bars at the bottom ─────────

    void Bars()
    {
        _bars.Children.Clear(); if (Jobs() is { } jobs) _bars.Children.Add(jobs); var sel = _active.Chosen; if (sel.Count > 0) _bars.Children.Add(SelectionBar(sel)); else if (_copied.Count > 0 && !_active.InTrash) _bars.Children.Add(PasteBar());
    }
    Border Bar(Control c) => new() { Child = c, Background = P.Card, CornerRadius = new(14), Margin = new(12, 0, 12, 12), Padding = new(8, 6), BorderBrush = P.Line, BorderThickness = new(1), ClipToBounds = false };
    Control SelectionBar(List<Entry> sel)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 }; bool words = Bounds.Width > 1000, zip = _active.InArchive; GlassButton Add(string icon, string text, Action act, bool on = true, bool danger = false) { var b = new GlassButton(icon, words ? text : null, danger: danger, glyphSize: 15) { Height = 40, MinWidth = 40, IsEnabled = on, Padding = words ? new(10, 0, 12, 0) : new(0) }; if (!danger) b.SetRest(Brushes.Transparent); AutomationProperties.SetName(b, text); b.ToolTip = words ? null : text; b.Click += act; row.Children.Add(b); return b; }
        if (zip) { Add("sf:archivebox", "Unpack here", () => _ = Unpack(_active, false)); Add("sf:folder", "Unpack to…", () => _ = Unpack(_active, true)); return Bar(row); }
        if (_active.InTrash) { Add("sf:arrow.uturn.backward", "Put back", () => _ = PutBack()); Add("sf:folder", "Put back to…", () => _ = PutBack(true)); Add("sf:eye", "Quick Look", QuickLook); Add("sf:trash.slash", "Delete immediately…", () => _ = DeleteNow(), danger: true); return Bar(row); }
        Add("sf:doc.on.doc", "Copy", () => _ = Copy(false)); Add("sf:scissors", "Cut", () => _ = Copy(true)); Add("sf:folder.badge.plus", "Copy to…", () => _ = SendTo(false)); Add("sf:arrow.right.doc.on.clipboard", "Move to…", () => _ = SendTo(true)); Add("sf:pencil", "Rename", () => _ = Rename()); Add("sf:trash", "Trash", () => _ = Trash(sel.Select(s => s.Path).ToList()), danger: false); Add("sf:eye", "Quick Look", QuickLook); GlassButton share = null!; share = Add("sf:square.and.arrow.up", "Share", () => Share(sel.Select(s => s.Path).ToList(), share)); GlassButton tag = null!; tag = Add("sf:tag", "Tags", () => TagMenu(sel, tag)); GlassButton more = null!; more = Add("sf:ellipsis", "More", () => ShowMenu(ItemItems(_active, sel), more)); var sv = new ScrollViewer { Content = row, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled }; return Bar(sv);
    }
    Control PasteBar()
    {
        var d = new DockPanel(); var x = IconButton("sf:xmark", "Forget it", () => { Forget(); Bars(); }, 36); DockPanel.SetDock(x, Dock.Right); d.Children.Add(x); void Add(string text, bool accent, Action act, bool on = true) { var b = new GlassButton(null, text, accent: accent) { Margin = new(6, 0, 0, 0), IsEnabled = on }; b.Click += act; DockPanel.SetDock(b, Dock.Right); d.Children.Add(b); } bool here = _active.Folder is not null;
        if (_right is null && S.OfferSideBySide && Bounds.Width > 700) Add("Side by side", false, () => ShowTwo(true)); if (!_cut) Add("Move here", false, () => _ = Paste(true), here); Add(_cut ? "Move here" : "Paste here", true, () => _ = Paste(_cut), here); var i = Ui.Icon(_cut ? "sf:scissors" : "sf:doc.on.doc", 15, P.SubText); i.Margin = new(8, 0, 10, 0); DockPanel.SetDock(i, Dock.Left); d.Children.Add(i); var t = Ui.Text((_copied.Count == 1 ? $"“{Names.Shown(Disk.Name(_copied[0]))}”" : Words.Count(_copied.Count)) + (_cut ? " to move" : " copied"), 13, P.Text); t.TextTrimming = TextTrimming.CharacterEllipsis; d.Children.Add(t); return Bar(d);
    }

    // ───────── keys ─────────

    string _once = ""; long _onceAt;
    /// <summary>A shortcut that is in the menu bar too may arrive twice, once from each.</summary>
    void Once(string what, Action act) { if (_once == what && Environment.TickCount64 - _onceAt < 80) return; _once = what; _onceAt = Environment.TickCount64; act(); }
    static (Action?, string?) K(Action a, string? once) => (a, once);
    void OnKey(object? _, KeyEventArgs e)
    {
        if (e.Handled || Sheets.IsOpen || Menu.IsOpen) return; bool typing = FocusManager?.GetFocusedElement() is TextBox { IsReadOnly: false }; var m = e.KeyModifiers; bool cmd = m == KeyModifiers.Meta, shift = m == (KeyModifiers.Meta | KeyModifiers.Shift), alt = m == (KeyModifiers.Meta | KeyModifiers.Alt), none = m == KeyModifiers.None; Action? act = null; string? once = null;
        if (_look.IsOpen) { if (none && e.Key is Key.Space or Key.Escape || cmd && e.Key == Key.Y) act = _look.Close; else if (none && e.Key is Key.Right or Key.Down) act = () => Step(1); else if (none && e.Key is Key.Left or Key.Up) act = () => Step(-1); else if (cmd && e.Key is Key.O or Key.Down && _look.Now is { } n) act = () => { _look.Close(); _ = _active.Open(n); }; if (act is not null) { e.Handled = true; act(); } return; void Step(int by) { if (_active.Grid_.Step(by) && _active.Chosen is [var x]) _look.Show(x); } }
        if (none && e.Key == Key.Escape) act = () => { if (_active.Searching) { _active.Type(""); SetSearch(""); _active.Grid_.Focus(); } else if (Picking) SetPicking(false); else _active.Grid_.SelectNone(); };
        else if (m == KeyModifiers.Control && e.Key == Key.Tab) act = () => _active.NextTab(1); else if (m == (KeyModifiers.Control | KeyModifiers.Shift) && e.Key == Key.Tab) act = () => _active.NextTab(-1);
        else if (shift) { (act, once) = e.Key switch { Key.N => K(() => _ = NewFolder(), "folder"), Key.OemPeriod => K(() => ToggleHidden(), "hidden"), Key.G => K(() => _ = _active.GoTo(), "goto"), Key.Z when !typing => K(() => _ = Redo(), null), Key.OemCloseBrackets => K(() => _active.NextTab(1), null), Key.OemOpenBrackets => K(() => _active.NextTab(-1), null), Key.H => K(() => _ = _active.Go(Spots.Home), "home"), Key.D => K(() => _ = _active.Go(Spots.Of("Desktop")), "desktop"), Key.O => K(() => _ = _active.Go(Spots.Of("Documents")), "documents"), Key.A => K(() => _ = _active.Go("/Applications"), "apps"), Key.F => K(() => { _search.Box.Focus(); _ = _active.Deep(true); }, null), Key.Back when !typing => K(() => _ = EmptyTrash(), "empty"), Key.R => K(() => _ = _active.Go(Place.Recent), "recent"), _ => ((Action?)null, null) }; if (act is null && e.Key == Key.Oem4) act = () => _active.NextTab(-1); if (act is null && e.Key == Key.Oem6) act = () => _active.NextTab(1); }
        else if (alt) { (act, once) = e.Key switch { Key.V when !typing => K(() => _ = Paste(true), null), Key.C when !typing => K(() => _ = CopyPaths(_active.Chosen.Select(c => c.Path).ToList()), null), Key.L => K(() => _ = _active.Go(Spots.Of("Downloads")), "downloads"), Key.S => K(() => { S.ShowSidebar = !S.ShowSidebar; FilesApp.Save(); Fit(); }, "side"), Key.D2 => K(() => ShowTwo(_right is null), "two"), Key.Back when !typing => K(() => _ = DeleteNow(), null), Key.F => K(() => _active.OpenFilters(), "filters"), _ => ((Action?)null, null) }; }
        else if (cmd)
        {
            (act, once) = e.Key switch
            {
                Key.C when !typing => K(() => _ = Copy(false), null), Key.X when !typing => K(() => _ = Copy(true), null), Key.V when !typing => K(() => _ = Paste(false), null), Key.A when !typing => K(() => _active.Grid_.SelectAll(), null), Key.Z when !typing => K(() => _ = Undo(), null), Key.Back when !typing => K(() => { var c = _active.Chosen; if (_active.InTrash) _ = PutBack(); else if (c.Count > 0 && !_active.InArchive) _ = Trash(c.Select(x => x.Path).ToList()); }, null), Key.D when !typing => K(() => _ = Duplicate(), "duplicate"),
                Key.Up => K(() => _ = _active.Up(), "up"), Key.Down or Key.O => K(() => OpenChosen(), "open"), Key.OemOpenBrackets => K(() => _ = _active.Back(), "back"), Key.OemCloseBrackets => K(() => _ = _active.Forward(), "forward"), Key.D1 => K(() => SetView(FilesView.Tiles), "v1"), Key.D2 => K(() => SetView(FilesView.List), "v2"), Key.D3 => K(() => SetView(FilesView.Columns), "v3"), Key.D4 => K(() => SetView(FilesView.Gallery), "v4"), Key.K => K(() => _ = ConnectSheet(), "server"), Key.L when !typing => K(() => _ = MakeLinks(), "link"), Key.T => K(() => _active.AddTab(_active.Folder ?? Spots.Home, true), "tab"), Key.N => K(() => MacApp.Another(), "window"), Key.F => K(() => { _search.Box.Focus(); _search.Box.SelectAll(); }, "find"), Key.R => K(() => _ = _active.Reload(), "reload"), Key.I => K(() => _ = GetInfo(), "info"), Key.Y => K(QuickLook, "look"), Key.OemPlus => K(() => _active.Grid_.Zoom(S.TileSize + 24), "bigger"), Key.OemMinus => K(() => _active.Grid_.Zoom(S.TileSize - 24), "smaller"), Key.OemComma => K(ShowSettings, "settings"), _ => ((Action?)null, null)
            };
        }
        else if (!typing && none) act = e.Key switch { Key.Space when _active.Chosen.Count > 0 && _active.Grid_.IsFocused => QuickLook, Key.F2 => () => _ = Rename(), Key.Enter when _active.Grid_.IsFocused && _active.Chosen.Count > 0 => () => _ = Rename(), Key.Back => () => _ = _active.Back(), Key.F5 => () => _ = _active.Reload(), Key.Tab when _right is not null && _active.Grid_.IsFocused => () => { Activate(Other!); _active.Grid_.Focus(); }, Key.Left when _active.Grid_.IsFocused && _active.View == FilesView.Columns => () => _active.Sideways(false), Key.Right when _active.Grid_.IsFocused && _active.View == FilesView.Columns => () => _active.Sideways(true), _ => null };
        if (act is null) return; e.Handled = true; if (once is null) act(); else Once(once, act);
    }
    protected override bool CloseTab() { if (Sheets.IsOpen) return true; return _active.CloseTab(); }
    public void SetView(FilesView v) { _active.SetView(v); if (_active.Own is null) S.View = v; FilesApp.Save(); Titles(); } void ToggleHidden() { S.ShowHidden = !S.ShowHidden; FilesApp.Save(); EachPane(p => _ = p.Reload()); Toast(S.ShowHidden ? "Hidden files are shown" : "Hidden files are hidden again"); }
    void OpenChosen() { var c = _active.Chosen; if (c is [var one]) { _ = _active.Open(one); return; } if (c.Count > 20) { Toast("That's a lot to open at once: choose up to 20."); return; } foreach (var f in c.Where(x => x.IsFolder)) _active.AddTab(f.Path, false); if (c.Where(x => !x.IsFolder).Select(x => x.Path).ToList() is { Count: > 0 } files && !_active.InArchive) OpenFiles_(files); }
    public void QuickLook() { if (_look.IsOpen) { _look.Close(); return; } if (_active.Chosen is [var e, ..] && !_active.InArchive) _look.Show(e); }
}
