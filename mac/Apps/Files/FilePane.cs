using Arctolite.Core.Files;
using Arctolite.Core.Settings;
using Arctolite.Files;
using Arctolite.Services;
using Arctolite.UI.Apps;
using Arctolite.UI.Apps.Music;

namespace Arctolite.UI;

/// <summary>A tab: where it is, where it was, how it looks and what is selected in it.</summary>
public sealed class FileTab { public string At = Spots.Home; public readonly List<string> Back = [], Forward = []; public FilesView View = FilesApp.Settings.Files.View; public double Scroll; public List<string> Selected = []; }

/// <summary>One side of the window: its tabs, the way to its folder, what is in it, and a line about that.</summary>
public sealed partial class FilePane : Grid
{
    readonly FilesWindow _w; AppPalette P => _w.P; readonly Border _tabStrip = new(), _path = new(), _line = new() { Height = 38 }; readonly Grid _body = new(); readonly DockPanel _find = new(); readonly Watcher _watch; readonly DispatcherTimer _soon = new() { Interval = TimeSpan.FromMilliseconds(250) };
    public readonly List<FileTab> Tabs = [new()]; public int Tab { get; private set; } FileTab T => Tabs[Tab];
    FileGrid _grid; List<Entry> _all = []; CancellationTokenSource _run = new(), _sizes = new(); string _filter = "", _note = ""; bool _deep, _everywhere; int _tags; ArchiveListing? _zip; string _zipOf = ""; string? _zipPw; bool _zipWrong;
    /// <summary>The password an open archive was opened with: kept in memory for as long as it is open here.</summary>
    public string? PasswordOf(string archive) => _zipOf == archive ? _zipPw : null;
    public FileGrid Grid_ => _grid; public string At => T.At; public FilesView View => Own?.View ?? T.View;
    /// <summary>The look remembered for this folder; null: as everywhere.</summary>
    public FolderLook? Own => FilesApp.Settings.Looks.GetValueOrDefault(At);
    public (SortBy Sort, bool Down, GroupBy Group) Sorting => Own is { } o ? (o.Sort, o.Down, o.Group) : (FilesApp.Settings.Sort, FilesApp.Settings.Files.SortDescending, FilesApp.Settings.Group);
    /// <summary>The folder shown, when it is one that things can be put into; null for tags, searches, archives.</summary>
    public string? Folder => Place.IsFolder(At) && !_deep ? At : null;
    public bool InArchive => Place.IsZip(At); public bool Searching => _filter.Length > 0; public string Filter => _filter; public int TagFilter => _tags;
    public List<Entry> Chosen => _grid.Chosen; public event Action? Changed;

    public FilePane(FilesWindow w)
    {
        _w = w; RowDefinitions = new("Auto,Auto,Auto,*,Auto"); void Row(Control c, int r) { SetRow(c, r); Children.Add(c); } Row(_tabStrip, 0); Row(_path, 1); Row(_find, 2); Row(_body, 3); Row(_line, 4); _grid = Make();
        _watch = new(p => Dispatcher.UIThread.Post(() => { if (_soon.IsEnabled) return; _soon.Start(); })); _soon.Tick += (_, _) => { _soon.Stop(); _ = Load(true); };
        DragDrop.SetAllowDrop(this, true); DragDrop.AddDragOverHandler(this, Over); DragDrop.AddDropHandler(this, Drop); DragDrop.AddDragLeaveHandler(this, (_, _) => _grid.Target(null)); AddHandler(PointerPressedEvent, (_, _) => _w.Activate(this), RoutingStrategies.Tunnel);
    }
    public void Close() { _run.Cancel(); _sizes.Cancel(); _soon.Stop(); _watch.Dispose(); }

    GridKind Kind_ => View switch { FilesView.Tiles => GridKind.Tiles, FilesView.List => GridKind.List, FilesView.Gallery => GridKind.Strip, _ => GridKind.Column };
    GridKind _made;
    FileGrid Make()
    {
        _made = Kind_;
        var g = new FileGrid(P, Kind_) { Picking = _w.Picking, InTrash = At == Place.Trash, DateName = At == Place.Trash ? "Thrown away" : At == Place.Recent ? "Opened" : "Date modified" }; g.Opened += e => _ = Open(e); g.SelectionChanged += () => { Line(); if (View == FilesView.Columns) Preview(); else if (View == FilesView.Gallery) Big(); _w.SelectionChanged(this); }; g.SortTapped += SortTap; (g.Sort, g.Down_, _) = Sorting;
        g.MenuWanted += e => _w.ItemMenu(this, e); g.OpenAside += (e, front) => AddTab(e.Path, front); g.DragOut += (press, files) => _ = _w.DragOut(this, press, files); return g;
    }

    // ───────── going places ─────────

    public Task Go(string place, string? select = null, bool history = true)
    {
        place = place.Length > 1 && Place.IsFolder(place) ? place.TrimEnd('/') : place; if (place.Length == 0) place = "/"; if (history && place != T.At) { T.Back.Add(T.At); if (T.Back.Count > 100) T.Back.RemoveAt(0); T.Forward.Clear(); } bool same = place == T.At; T.At = place; T.Selected = select is null ? [] : [select]; if (!same) T.Scroll = 0; ClearSearch(); _tags = 0; if (!same && (Kindful(place) || Kindful(T.Back.LastOrDefault() ?? "") || _made != Kind_)) _grid = Make(); return Load(false);
    }
    static bool Kindful(string p) => p is Place.Trash or Place.Recent;
    public Task Back() { if (_filter.Length > 0 || _deep) { ClearSearch(); return Load(false); } if (T.Back.Count == 0) return Task.CompletedTask; var from = T.At; var to = T.Back[^1]; T.Back.RemoveAt(T.Back.Count - 1); T.Forward.Add(from); return Go(to, from, false); }
    public Task Forward() { if (T.Forward.Count == 0) return Task.CompletedTask; var to = T.Forward[^1]; T.Forward.RemoveAt(T.Forward.Count - 1); T.Back.Add(T.At); return Go(to, null, false); }
    public Task Up() => Place.Up(At) is { } up ? Go(up, Place.IsZip(At) && Place.InZip(At) is var (a, i) && i.Length == 0 ? a : At) : Task.CompletedTask;
    /// <summary>Looks again when the window comes to the front: sizes and dates may have changed.</summary>
    public Task Refresh() => (Place.IsFolder(At) || At == Place.Trash) && !_deep ? Load(true) : Task.CompletedTask;
    public void Repick() => Line();
    public Task Reload() { _zip = null; FolderSizes.Forget(); return Load(true); }

    public async Task Open(Entry e, bool aside = false)
    {
        if (At == Place.Trash && !e.IsFolder) { _w.Toast("It's in the Trash. Put it back to open it, or press Space to look at it."); return; }
        if (InArchive) { var (a, inside) = Place.InZip(At); var p = (inside.Length > 0 ? inside + "/" : "") + e.Name; if (e.IsFolder) await Go(Place.Zip(a, p)); else await _w.OpenFromArchive(a, p); return; }
        if (e.Broken) { _w.Toast("What this link leads to isn't there any more."); return; } if (e.IsFolder) { var to = e.IsLink ? Disk.Real(e.Path) ?? e.Path : e.Path; if (aside) AddTab(to, true); else await Go(to); return; }
        if (Archives.Is(e.Path) && !e.IsPackage) { await Go(Place.Zip(e.Path)); return; } _w.OpenFiles_([e.Path]);
    }

    // ───────── reading ─────────

    async Task Load(bool again)
    {
        _run.Cancel(); var run = _run = new(); var tab = T; var at = At; var s = FilesApp.Settings.Files; if (!again) { Paint(); _body.Children.Clear(); _all = []; Line(); } if (again && _deep) return; string? trouble = null; int code = 0; bool locked = false; if (_zipPw is not null && !(Place.IsZip(at) && Place.InZip(at).Archive == _zipOf)) { _zipPw = null; _zip = null; } var words = "This folder is empty."; List<Entry> got = []; _watch.Set(Place.IsFolder(at) ? [at] : at == Place.Trash ? TrashCan.Folders() : Place.IsZip(at) ? [Disk.Parent(Place.InZip(at).Archive)] : []);
        bool added = ByAdded; var work = Task.Run(async () =>
        {
            if (Place.IsFolder(at)) { got = Listing.Read(at, s.ShowHidden, run.Token); Privacy.WasOpened(at); }
            else if (at == Place.Trash) { got = TrashCan.All(run.Token).Select(t => Entry.At(t.Path) is { } e ? new Entry { Path = e.Path, Seen = e.Seen, To = e.To, Tags = e.Tags, Labels = e.Labels, From = t.From, When = t.When } : null).OfType<Entry>().ToList(); words = "The Trash is empty.\nWhat you throw away waits here until you empty it."; }
            else if (at == Place.Recent) { got = await Finding.Recent(run.Token); words = "Nothing was opened lately.\nDocuments and pictures you open show up here."; }
            else if (at.StartsWith("tag:=")) { got = Listing.Of(await Files.Tags.Named(at[5..], run.Token), run.Token); words = $"Nothing on this Mac has the tag “{at[5..]}”."; }
            else if (at.StartsWith("tag:")) { int c = int.Parse(at[4..]); got = Listing.Of(await Files.Tags.Everywhere(c, run.Token), run.Token); words = $"Nothing on this Mac has the tag “{s.TagNames[c]}”."; }
            else if (at.StartsWith("smart:")) { if (Place.Smart(at) is { } f) (got, words) = await FilesWindow.RunSmart(f, run.Token); else words = "This smart folder isn't there any more."; }
            else if (at.StartsWith("find:")) { _note = await Finding.Search(at[5..], null, s.ShowHidden, l => { lock (got) got.AddRange(l); }, run.Token); words = "Nothing on this Mac has a name like that."; }
            else { var (a, inside) = Place.InZip(at); if (_zip is null || _zipOf != a) { if (_zipOf != a) _zipPw = null; _zipOf = a; _zip = null; _zip = await Archives.List(a, run.Token, _zipPw); } got = InZip(_zip, a, inside); words = "There's nothing in here."; }
            if (added) foreach (var e in got) { run.Token.ThrowIfCancellationRequested(); _ = e.Added; }
        }, CancellationToken.None);
        if (!again && await Task.WhenAny(work, Task.Delay(200)) != work && run == _run) Say("sf:hourglass", "Reading…", Place.IsFolder(at) ? "If macOS asks whether Files may look into this folder, click Allow." : "Looking through this Mac.");
        try { await work; } catch (OperationCanceledException) { return; } catch (LockedArchive e) { trouble = e.Message; locked = true; _zipWrong = e.Wrong; } catch (DiskError e) { trouble = e.Message; code = e.Errno; } catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { trouble = e.Message; code = e is UnauthorizedAccessException ? DiskError.Denied : 0; }
        if (run != _run || run.IsCancellationRequested || T != tab) return; if (!at.StartsWith("find:")) _note = "";
        if (trouble is not null)
        {
            if (again && code == DiskError.NoEntry && Place.IsFolder(at)) { for (var up = Place.Up(at); up is not null; up = Place.Up(up)) if (Disk.IsFolder(up)) { _ = Go(up, null, false); _w.Toast($"“{Place.Title(at)}” isn't there any more."); return; } }
            _all = []; Line(); if (locked) { Unlock(at, false); if (!again && _w.Active == this) Unlock(at, true); return; } if (at == Place.Trash && code is DiskError.NotPermitted or DiskError.Denied) Say("sf:trash", "macOS keeps the Trash private", "To show it here, with Put Back, macOS wants you to give Files “Full Disk Access” in System Settings › Privacy & Security. Without it, throwing away and Undo work all the same, and Finder can show the Trash.", ("Open System Settings", Native.FullDiskAccess), ("Open the Trash in Finder", Native.TrashInFinder), ("Try again", () => _ = Load(false))); else if (code == DiskError.NotPermitted) Say("sf:hand.raised", "macOS keeps this folder private", "Files may look into it once you allow it in System Settings › Privacy & Security: under Files & Folders for Desktop, Documents and Downloads, under Full Disk Access for everything else. You don't have to: all other folders work without it.", ("Open System Settings", Native.FullDiskAccess), ("Try again", () => _ = Load(false))); else Say("sf:exclamationmark.triangle", code == DiskError.Denied ? "You don't have permission to look into this folder" : "This can't be shown", code == DiskError.Denied ? "It belongs to somebody else on this Mac, or to macOS." : trouble, ("Try again", () => _ = Load(false))); return;
        }
        _all = got; _empty = words; Arrange(!again);
    }
    string _empty = "";
    /// <summary>An archive whose names are locked, too: nothing of it can be shown without the password.</summary>
    async void Unlock(string at, bool ask)
    {
        var archive = Place.InZip(at).Archive; if (!ask) { Say("sf:lock.doc", "This archive is locked", "Even the names of what's in it can only be seen with the password.", ("Enter the password…", () => Unlock(at, true))); return; }
        if (await _w.AskPassword(archive, _zipWrong, true) is not { } pw || At != at) return; _zipPw = pw; _zipOf = archive; _zip = null; await Load(false);
    }
    static List<Entry> InZip(ArchiveListing z, string archive, string inside)
    {
        var l = new List<Entry>(); foreach (var e in z.Children(inside)) { if (e.Name == "__MACOSX") continue; var ns = e.Modified is { } m && m.Year > 1970 ? (m.ToUniversalTime() - DateTime.UnixEpoch).Ticks * 100 : 0; var s = new Seen(e.IsFolder ? Kind.Folder : Kind.File, -1, 0, 0, 0, e.Size, 0, 0, ns, ns); l.Add(new Entry { Path = archive + "/" + e.Path, Seen = s, To = s }); } return l;
    }

    /// <summary>Filters and sorts what was read and shows it.</summary>
    public void Arrange(bool fresh = false)
    {
        var s = FilesApp.Settings.Files; IEnumerable<Entry> l = _all; if (Finding.Asks(_sieve) && !_deep) l = l.Where(e => Finding.Passes(e, _sieve)); if (_filter.Length > 0 && !_deep && !_text) { var words = Finding.Words(_filter); l = l.Where(e => Finding.Fits(e.Shown, words)); } if (_tags != 0) l = l.Where(e => (e.Tags & _tags) != 0); var (by, down, _) = Sorting; var (list, groups) = Ordered(At == Place.Recent ? l.OrderByDescending(e => e.Shown_).ToList() : Listing.Sort(l, by, down)); (_grid.Sort, _grid.Down_) = (by, down);
        if (list.Count == 0) { _grid.Show([]); if (View == FilesView.Columns && Folder is not null) Columns(true); else Say(Sifting ? "sf:magnifyingglass" : At == Place.Trash ? "sf:trash" : "sf:folder", Sifting && !_deep ? "Nothing here matches" : _empty.Split('\n')[0], _filter.Length > 0 && !_deep && Folder is not null ? _text ? "Press Return to look for this in the files." : "Press Return to look in the folders inside too." : _empty.Contains('\n') ? _empty[(_empty.IndexOf('\n') + 1)..] : ""); Line(); _w.SelectionChanged(this); return; }
        _grid.Show(list, places: _deep || !Place.IsFolder(At) && !InArchive, fresh ? T.Scroll : null, groups); if (View == FilesView.Columns) Columns(fresh); else if (View == FilesView.Gallery) Gallery(); else if (_grid.Parent != _body) { _body.Children.Clear(); _body.Children.Add(_grid); }
        if (fresh && T.Selected.Count > 0) { _grid.Select(T.Selected, true); T.Selected = []; } Line(); _w.SelectionChanged(this); if (fresh && _w.Active == this && !_w.Typing) Dispatcher.UIThread.Post(() => _grid.Focus());
        _sizes.Cancel(); _sizes = new(); if (s.FolderSizes && !InArchive && (View is not (FilesView.Tiles or FilesView.Gallery) || by == SortBy.Size)) Sizes(list.Where(e => e.To.Kind == Kind.Folder && e.Size < 0).ToList(), _sizes.Token);
    }
    async void Sizes(List<Entry> folders, CancellationToken stop)
    {
        if (folders.Count == 0) return; await FolderSizes.Fill(folders, e => Dispatcher.UIThread.Post(() => { if (!stop.IsCancellationRequested) _grid.Update(e); }), stop); if (!stop.IsCancellationRequested && Sorting is { Sort: SortBy.Size } so && folders.Any(f => f.Size >= 0)) { var (l, g) = Ordered(Listing.Sort(_grid.Items, so.Sort, so.Down)); _grid.Show(l, _deep || !Place.IsFolder(At) && !InArchive, null, g); }
    }
    (List<Entry>, List<(int, string, int)>) Ordered(List<Entry> l) => Order.Group(l, View == FilesView.Gallery ? GroupBy.None : Sorting.Group);

    /// <summary>Sorts by something; once more turns it round. In a folder with a look of its own it's for that one only.</summary>
    public void SortTap(SortBy by) { var (now, down, _) = Sorting; down = now == by ? !down : Order.StartsDown(by); if (Own is { } o) (o.Sort, o.Down) = (by, down); else { FilesApp.Settings.Sort = by; FilesApp.Settings.Files.SortDescending = down; } FilesApp.Save(); _w.EachPane(p => p.Again()); }
    public void GroupTap(GroupBy by) { if (Own is { } o) o.Group = by; else FilesApp.Settings.Group = by; FilesApp.Save(); _w.EachPane(p => p.Again()); }
    bool ByAdded => Sorting is { Sort: SortBy.Added } or { Group: GroupBy.Added } || FilesApp.Settings.AddedColumn;
    /// <summary>Arranges again; the dates things were added are asked for in the background first (slow on servers).</summary>
    async void Again() { if (ByAdded) { var l = _all; await Task.Run(() => { foreach (var e in l) _ = e.Added; }); if (l != _all) return; } Arrange(); }
    /// <summary>Keeps how this folder looks now for this folder only, or lets it look like the others again.</summary>
    public void Remember(bool on)
    {
        var m = FilesApp.Settings; if (on == Own is not null) return; if (on) { var (s, d, g) = Sorting; m.Looks[At] = new() { View = View, Sort = s, Down = d, Group = g }; } else m.Looks.Remove(At); FilesApp.Save(); _w.EachPane(p => { if (p.At == At) p.Repaint(); });
    }
    void Say(string icon, string title, string text, params (string Text, Action Act)[] buttons)
    {
        _body.Children.Clear(); var s = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 440, Margin = new(24) }; var i = Ui.Icon(icon, 40, P.SubText); i.Opacity = 0.6; s.Children.Add(i); var t = Ui.Text(title, 17, P.Text, FontWeight.SemiBold, wrap: true); t.TextAlignment = TextAlignment.Center; t.Margin = new(0, 14, 0, 6); s.Children.Add(t); if (text.Length > 0) { var d = Ui.Text(text, 13, P.SubText, wrap: true); d.TextAlignment = TextAlignment.Center; s.Children.Add(d); }
        if (buttons.Length > 0) { var r = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new(0, 14, 0, 0) }; foreach (var (x, act) in buttons) { var b = new GlassButton(null, x, accent: r.Children.Count == 0) { Margin = new(4) }; b.Click += act; r.Children.Add(b); } s.Children.Add(r); } var box = new Border { Background = Brushes.Transparent, Child = s }; box.OnRightClick(() => _w.ItemMenu(this, null)); _body.Children.Add(box);
    }

    public void SetTagFilter(int mask) { _tags = mask; Arrange(); Paint(); }
    public void SetView(FilesView v) { if (View == v) return; if (Own is { } o) { o.View = v; FilesApp.Save(); } else T.View = v; T.Selected = Chosen.Select(c => c.Path).ToList(); var keep = _all; _grid = Make(); _body.Children.Clear(); _all = keep; T.Scroll = 0; Arrange(true); _w.SelectionChanged(this); }

    // ───────── the way, the tabs, the line below ─────────

    public void Paint() { Tabs_(); Path_(); Under(); Changed?.Invoke(); }
    /// <summary>New colours: everything is built again.</summary>
    public void Repaint() { T.Scroll = _grid.Scroll; T.Selected = Chosen.Select(c => c.Path).ToList(); _grid = Make(); _body.Children.Clear(); Paint(); Arrange(true); }
    GlassButton Small(string glyph, string name, Action act, bool on = true) { var b = _w.IconButton(glyph, name, act, 36); b.Margin = new(0, 0, 2, 0); b.IsEnabled = on; return b; }

    void Path_()
    {
        var d = new DockPanel { Margin = new(8, 2, 8, 4), Height = 38 }; void Left(Control c) { DockPanel.SetDock(c, Dock.Left); d.Children.Add(c); } void Right(Control c) { DockPanel.SetDock(c, Dock.Right); d.Children.Add(c); } Left(Small("sf:chevron.left", "Back", () => _ = Back(), T.Back.Count > 0)); Left(Small("sf:chevron.right", "Forward", () => _ = Forward(), T.Forward.Count > 0)); Left(Small("sf:arrow.up", "Up one folder", () => _ = Up(), Place.Up(At) is not null)); Right(Small("sf:plus", "New tab", () => AddTab(Folder ?? Spots.Home, true)));
        if (InArchive) { var b = new GlassButton("sf:archivebox", "Unpack…") { Margin = new(4, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center }; b.Click += () => _ = _w.UnpackMenu(this, b); Right(b); } if (_tags != 0) { var b = new GlassButton("sf:tag", "Tagged only") { Margin = new(4, 0, 6, 0) }; b.SetAccent(true); b.ToolTip = "Show everything again"; b.Click += () => SetTagFilter(0); Right(b); }
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center }; var way = Place.Way(At);
        for (int i = 0; i < way.Count; i++)
        {
            var to = way[i]; if (i > 0) { var a = Ui.Icon("sf:chevron.right", 9, P.SubText); a.Margin = new(1, 0); row.Children.Add(a); } bool last = i == way.Count - 1; var c = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center }; if (i == 0 || last && !Place.IsFolder(to)) { var ic = Ui.Icon(Place.Icon(to), 13, last ? P.Text : P.SubText); ic.Margin = new(0, 0, 6, 0); c.Children.Add(ic); } var t = Ui.Text(Place.Title(to), 13, last ? P.Text : P.SubText, last ? FontWeight.SemiBold : FontWeight.Medium); t.MaxWidth = 240; t.TextTrimming = TextTrimming.CharacterEllipsis; c.Children.Add(t);
            var b = new Border { Child = c, Height = 36, Padding = new(7, 0), CornerRadius = new(8), Background = Brushes.Transparent }; AutomationProperties.SetName(b, "Go to " + Place.Title(to)); Kit.Pressable(b, () => { if (last) _ = GoTo(); else _ = Go(to, way[way.IndexOf(to) + 1]); }, () => PathMenu(to), Skin.Hover); if (last) b.ToolTip = "Type a location (⇧⌘G)"; if (Place.IsFolder(to)) _w.TakesDrops(b, to); row.Children.Add(b);
        }
        var sv = new ScrollViewer { Content = row, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Margin = new(4, 0) }; d.Children.Add(sv); sv.SizeChanged += (_, _) => sv.Offset = new(sv.Extent.Width, 0); sv.ScrollChanged += (_, e) => { if (e.ExtentDelta.X != 0) sv.Offset = new(sv.Extent.Width, 0); }; _path.Child = d;
    }
    void PathMenu(string to) { if (!Place.IsFolder(to)) return; _w.ShowMenu([new("sf:plus.square.on.square", "Open in a new tab", () => AddTab(to, true)), new("sf:doc.on.clipboard", "Copy path", () => _ = _w.CopyPaths([to])), new("sf:macwindow", "Show in Finder", () => Native.Reveal(to))], null); }
    /// <summary>Goes to a typed location.</summary>
    public async Task GoTo()
    {
        var typed = await _w.Ask("Go to a folder", "Like ~/Documents or /Users", Place.IsFolder(At) ? Names.Shown(Spots.Short(At)) : "~", "Go"); if (string.IsNullOrWhiteSpace(typed)) return; var p = Spots.Long(typed); if (!p.StartsWith('/') && Place.IsFolder(At)) p = Path.Combine(At, p); p = Path.GetFullPath(p); var s = await Task.Run(() => Disk.Through(p)); if (!s.Exists) { var q = p.Replace(':', '/'); _w.Toast($"There's nothing at “{typed.Trim()}”."); return; } if (s.Kind == Kind.Folder && !Packages.Is(p)) await Go(p); else await Go(Disk.Parent(p), p);
    }

    void Tabs_()
    {
        if (Tabs.Count < 2) { _tabStrip.Child = null; return; } var row = new Grid { Height = 36, Margin = new(8, 2, 8, 2) };
        for (int i = 0; i < Tabs.Count; i++)
        {
            int n = i; var t = Tabs[i]; row.ColumnDefinitions.Add(new(GridLength.Star) { MaxWidth = 230 }); bool on = i == Tab; var d = new DockPanel(); var x = _w.IconButton("sf:xmark", "Close tab", () => CloseTab(n), 28); x.Margin = new(0); DockPanel.SetDock(x, Dock.Right); d.Children.Add(x); var ic = Ui.Icon(Place.Icon(t.At), 12, on ? P.Text : P.SubText); ic.Margin = new(10, 0, 6, 0); DockPanel.SetDock(ic, Dock.Left); d.Children.Add(ic); var name = Ui.Text(Place.Title(t.At), 12.5, on ? P.Text : P.SubText, on ? FontWeight.SemiBold : FontWeight.Medium); name.TextTrimming = TextTrimming.CharacterEllipsis; d.Children.Add(name);
            var b = new Border { Child = d, CornerRadius = new(9), Margin = new(0, 0, 4, 0), Background = on ? P.Card : Brushes.Transparent, BorderBrush = P.Line, BorderThickness = new(on ? 1 : 0) }; AutomationProperties.SetName(b, "Tab " + Place.Title(t.At)); AutomationProperties.SetItemStatus(b, on ? "Selected" : ""); b.ToolTip = Place.IsFolder(t.At) ? Spots.Short(t.At) : null; Kit.Pressable(b, () => ShowTab(n), () => TabMenu(n), on ? null : Skin.Hover); SetColumn(b, i); row.Children.Add(b);
            UI.Touch.SetDrags(b, true); b.PointerPressed += (_, e) => { if (e.GetCurrentPoint(b).Properties.IsMiddleButtonPressed) { e.Handled = true; CloseTab(n); } };
            b.PointerMoved += (_, e) => { if (!e.GetCurrentPoint(b).Properties.IsLeftButtonPressed || row.ColumnDefinitions.Count == 0) return; double w = b.Bounds.Width + 4; double px = e.GetPosition(row).X; int to = Math.Clamp((int)(px / w), 0, Tabs.Count - 1); if (to == n || Math.Abs(px - (n + 0.5) * w) < w * 0.6) return; var cur = Tabs[Tab]; Tabs.Remove(t); Tabs.Insert(to, t); Tab = Tabs.IndexOf(cur); Tabs_(); Changed?.Invoke(); }; // drag to reorder
        }
        _tabStrip.Child = row;
    }
    void TabMenu(int n) { var t = Tabs[n]; _w.ShowMenu([new("sf:plus.square.on.square", "Duplicate tab", () => { ShowTab(n); AddTab(t.At, true); }), new("sf:rectangle.split.2x1", "Open on the other side", () => _w.OpenOther(this, t.At)), new("", "-", null), new("sf:xmark", "Close tab", () => CloseTab(n)), new("sf:xmark.square", "Close other tabs", () => { Tabs.RemoveAll(x => x != t); Tab = 0; Restore(); }, Tabs.Count > 1)], null); }
    void Keep() { T.Scroll = _grid.Scroll; T.Selected = Chosen.Select(c => c.Path).ToList(); }
    void Restore() { ClearSearch(); _tags = 0; _zip = null; _grid = Make(); _ = Load(false); }
    public void AddTab(string at, bool front) { Keep(); Tabs.Insert(front ? Tab + 1 : Tabs.Count, new FileTab { At = at, View = T.View }); if (front) { Tab++; Restore(); } else Paint(); }
    public void ShowTab(int n) { if (n == Tab || n < 0 || n >= Tabs.Count) return; Keep(); Tab = n; Restore(); }
    public void NextTab(int by) { if (Tabs.Count > 1) ShowTab((Tab + by + Tabs.Count) % Tabs.Count); }
    /// <summary>False: it was the last one.</summary>
    public bool CloseTab(int n = -1) { if (n < 0) n = Tab; if (Tabs.Count < 2) return false; if (n == Tab) Keep(); Tabs.RemoveAt(n); if (n < Tab) Tab--; else if (n == Tab) { Tab = Math.Min(Tab, Tabs.Count - 1); Restore(); return true; } Paint(); return true; }
    public void SetTabs(List<FileTab> tabs, int at) { Tabs.Clear(); Tabs.AddRange(tabs); Tab = Math.Clamp(at, 0, tabs.Count - 1); Restore(); }

    async void Line()
    {
        var sel = Chosen; var d = new DockPanel { Margin = new(14, 0, 8, 0) }; var pick = new GlassButton(null, _w.Picking ? "Done" : "Select") { VerticalAlignment = VerticalAlignment.Center, Padding = new(12, 0), CornerRadius = new(9) }; if (_w.Picking) pick.SetAccent(true); else { pick.SetRest(Brushes.Transparent); pick.SetForeground(P.SubText); } pick.ToolTip = _w.Picking ? null : "Choose several with check marks"; pick.Click += () => _w.SetPicking(!_w.Picking); DockPanel.SetDock(pick, Dock.Right); if (_all.Count > 0) d.Children.Add(pick);
        long size = sel.Where(s => s.Size > 0).Sum(s => s.Size); var parts = new List<string>(); int shown = _grid.Items.Count; if (sel.Count > 0) parts.Add($"{sel.Count:N0} of {shown:N0} selected" + (size > 0 ? $", {Words.Size(size)}" : "")); else if (_all.Count > 0) parts.Add(shown != _all.Count ? $"{shown:N0} of {_all.Count:N0}" : Words.Count(shown)); if (_note.Length > 0 && (_deep || At.StartsWith("find:"))) parts.Add(_note); var t = Ui.Text(string.Join(" · ", parts), 12, P.SubText); t.TextTrimming = TextTrimming.CharacterEllipsis; d.Children.Add(t); _line.Child = d;
        if (Folder is { } f && sel.Count == 0) { long free = await Task.Run(() => Disk.Room(f)); if (_line.Child == d && free > 0 && free < long.MaxValue) t.Text = string.Join(" · ", parts.Append(Words.Size(free) + " free")); }
    }

    // ───────── things dragged here ─────────

    void Over(object? _, DragEventArgs e) { e.Handled = true; if (Folder is not { } f) { e.DragEffects = DragDropEffects.None; return; } var into = _grid.Target(e.GetPosition(_grid))?.Path ?? f; e.DragEffects = _w.EffectOf(e, into); if (e.DragEffects == DragDropEffects.None) _grid.Target(null); }
    void Drop(object? _, DragEventArgs e) { e.Handled = true; if (Folder is not { } f) return; var into = _grid.Target(e.GetPosition(_grid))?.Path ?? f; _grid.Target(null); var files = FilesWindow.FilesOf(e); var how = _w.EffectOf(e, into); if (files.Count > 0) Dispatcher.UIThread.Post(() => _ = _w.DropInto(files, into, how == DragDropEffects.Move)); }
}
