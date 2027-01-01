using Arctolite.Core.Apps.Whiteboard;
using Arctolite.Services;

namespace Arctolite.UI.Whiteboard;

/// <summary>The gallery's search, folders and favourites, and the user's own things to use again.</summary>
public sealed partial class WhiteboardWindow
{
    const string StarGlyph = "sf:star", StarredGlyph = "sf:star.fill", FolderGlyph = "sf:folder", BoxGlyph = "sf:shippingbox";
    GlassTextBox? _searchBox; readonly WrapPanel _folderRow = new(); readonly TextBlock _nothing = new(); List<BoardListing> _boards = [];
    /// <summary>What the gallery shows: null all boards, "*" the favourites, else a folder.</summary>
    string? _folder;

    BoardPlace PlaceOf(BoardListing b) => _s.Places.TryGetValue(Path.GetFileName(b.Path), out var p) ? p : new BoardPlace();
    void SetPlace(BoardListing b, Action<BoardPlace> change)
    {
        var k = Path.GetFileName(b.Path); var p = PlaceOf(b); change(p); if (p.Folder is null && !p.Favorite) _s.Places.Remove(k); else _s.Places[k] = p; WhiteboardApp.SaveSettings();
        foreach (var w in WhiteboardApp.Windows) if (!w._inBoard) w.ShowCards();
    }

    void InitGallery()
    {
        var top = new DockPanel { Margin = new Thickness(26, 6, 26, 6) }; _searchBox = new GlassTextBox("Search names and words", "", 14) { Width = 240, VerticalAlignment = VerticalAlignment.Top }; AutomationProperties.SetName(_searchBox.Box, "Search boards"); DockPanel.SetDock(_searchBox, Dock.Right); top.Children.Add(_searchBox); top.Children.Add(_folderRow);
        _searchBox.Box.TextChanged += (_, _) => ShowCards(); _searchBox.Box.AddHandler(KeyDownEvent, (_, e) => { if (e.Key == Key.Escape && _searchBox.Text.Length > 0) { e.Handled = true; _searchBox.Text = ""; } }, RoutingStrategies.Tunnel);
        _galleryView.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); _galleryView.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var cards = new ScrollViewer { Content = _cards, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }; Grid.SetRow(cards, 1); _galleryView.Children.Add(top); _galleryView.Children.Add(cards);
        _galleryView.SizeChanged += (_, e) => { bool narrow = e.NewSize.Width < 640; DockPanel.SetDock(_searchBox, narrow ? Dock.Top : Dock.Right); _searchBox.Width = narrow ? double.NaN : 240; _searchBox.Margin = new Thickness(0, 0, 0, narrow ? 6 : 0); };
    }

    void BuildFolders()
    {
        _folderRow.Children.Clear(); if (_folder is not null and not "*" && !_s.Folders.Contains(_folder)) _folder = null;
        void Chip(string? id, string name, string? glyph)
        {
            var b = new GlassButton(glyph, name, glyphSize: 13) { MinHeight = 38, Margin = new Thickness(0, 0, 6, 6) }; bool on = _folder == id; b.SetAccent(on); AutomationProperties.SetName(b, id is null or "*" ? name : id); AutomationProperties.SetItemStatus(b, on ? "Selected" : "");
            b.Click += () => { if (_folder == id && id is not null and not "*") { ShowMenu(FolderMenu(id), b, id); return; } _folder = id; ShowCards(); }; if (id is not null and not "*") b.OnRightClick(() => ShowMenu(FolderMenu(id), b, id)); _folderRow.Children.Add(b);
        }
        Chip(null, "All boards", null); Chip("*", "Favourites", StarredGlyph); foreach (var f in _s.Folders) Chip(f, _folder == f ? f + " ▾" : f, FolderGlyph);
        var add = IconButton("sf:folder.badge.plus", "New folder", () => _ = NewFolder(null), 38); _folderRow.Children.Add(add);
    }

    List<MenuItemSpec> FolderMenu(string f) => [new(Glyph.Rename, "Rename folder…", () => _ = RenameFolder(f)), new(Glyph.Delete, "Remove folder", () => { _s.Folders.Remove(f); foreach (var p in _s.Places.Values) if (p.Folder == f) p.Folder = null; _folder = null; WhiteboardApp.SaveSettings(); ShowCards(); Toast("The folder is gone; its boards are under All boards"); })];

    async Task NewFolder(BoardListing? forBoard)
    {
        var n = (await Sheets.Prompt("New folder", "Folder name", ""))?.Trim(); if (string.IsNullOrEmpty(n)) return; if (_s.Folders.Any(f => f.Equals(n, StringComparison.CurrentCultureIgnoreCase)) || n == "*") { Toast("There's already a folder with that name"); return; }
        _s.Folders.Add(n); _s.Folders.Sort(StringComparer.CurrentCultureIgnoreCase); WhiteboardApp.SaveSettings(); if (forBoard is not null) SetPlace(forBoard, p => p.Folder = n); else { _folder = n; ShowCards(); }
    }
    async Task RenameFolder(string f)
    {
        var n = (await Sheets.Prompt("Rename folder", "Folder name", f))?.Trim(); if (string.IsNullOrEmpty(n) || n == f) return; if (_s.Folders.Any(x => x != f && x.Equals(n, StringComparison.CurrentCultureIgnoreCase))) { Toast("There's already a folder with that name"); return; }
        _s.Folders[_s.Folders.IndexOf(f)] = n; _s.Folders.Sort(StringComparer.CurrentCultureIgnoreCase); foreach (var p in _s.Places.Values) if (p.Folder == f) p.Folder = n; _folder = n; WhiteboardApp.SaveSettings(); ShowCards();
    }

    void MoveMenu(BoardListing b)
    {
        var now = PlaceOf(b).Folder; var m = new List<MenuItemSpec> { new(now is null ? Glyph.Check : "", "No folder", () => SetPlace(b, p => p.Folder = null)) }; foreach (var f in _s.Folders) m.Add(new(now == f ? Glyph.Check : FolderGlyph, f, () => SetPlace(b, p => p.Folder = f))); m.Add(new(Glyph.Add, "New folder…", () => _ = NewFolder(b))); ShowMenu(m, null, "Move to");
    }

    /// <summary>Shows the boards that fit the folder and the search.</summary>
    void ShowCards()
    {
        if (_inBoard) return; BuildFolders(); var find = _searchBox!.Text.Trim(); _cards.Children.Clear(); if (find.Length == 0 && _folder != "*") _cards.Children.Add(NewCard());
        IEnumerable<BoardListing> list = _boards.Where(b => _folder is null || (_folder == "*" ? PlaceOf(b).Favorite : PlaceOf(b).Folder == _folder)); if (find.Length > 0) list = list.Where(b => b.Name.Contains(find, StringComparison.CurrentCultureIgnoreCase) || b.Words.Contains(find, StringComparison.CurrentCultureIgnoreCase));
        if (_s.SortByName) list = list.OrderBy(b => b.Name, StringComparer.CurrentCultureIgnoreCase); int n = 0; foreach (var b in list) { _cards.Children.Add(BoardCard(b)); n++; }
        if (n > 0) return; var hint = Text(find.Length > 0 ? $"No board has “{find}” in its name or on it." : _folder == "*" ? "No favourites yet: click the star on a board." : _folder is not null ? "Nothing in this folder yet. New boards made here go in it; others are moved with ⋯ on their card." : "No boards yet. Click New board to start drawing — with a pen, your finger or the mouse.", 16, sub: true, wrap: true); hint.Width = 300; hint.Margin = new Thickness(16, 60, 0, 0); hint.VerticalAlignment = VerticalAlignment.Top; _cards.Children.Add(hint);
    }

    // ───────── my things ─────────

    static string ThingsDir { get { var d = Path.Combine(AppHost.DataDir(WhiteboardApp.Info), "Things"); Directory.CreateDirectory(d); return d; } }

    async Task KeepThing()
    {
        if (!_canvas.HasSelection) return; var name = (await Sheets.Prompt("Keep to use again", "Name", _canvas.SelectedItems.FirstOrDefault(i => i.Data.Text.Trim().Length > 0)?.Data.Text.Split('\n', '\t')[0].Trim() is { Length: > 0 } t ? t[..Math.Min(40, t.Length)] : "My shape", "Keep"))?.Trim(); if (string.IsNullOrEmpty(name) || !_canvas.HasSelection) return;
        var path = Path.Combine(ThingsDir, DateTime.Now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N")[..6] + BoardStore.Extension); var snap = _canvas.Keepsake(path, name); var wrong = await Task.Run(() => BoardStore.Write(snap));
        Toast(wrong is null ? $"“{name}” is under Insert › My things" : "Couldn't keep it: " + wrong, wrong is null ? "Show" : null, wrong is null ? () => _ = MyThings() : null);
    }

    async Task MyThings()
    {
        var things = await Task.Run(() => { var l = new List<BoardListing>(); foreach (var f in Directory.GetFiles(ThingsDir, "*" + BoardStore.Extension)) if (BoardStore.Listing(f) is { } b) l.Add(b); return l.OrderByDescending(b => b.Path, StringComparer.Ordinal).ToList(); });
        var pick = await Sheets.Show<string>(done =>
        {
            var s = new StackPanel(); s.Children.Add(SheetHost.Header("My things", things.Count == 0 ? "Nothing here yet. Select something on a board, then ⋯ › Keep to use again: a logo, a stamp, a set of shapes. It can be put on any board from here." : "Click one to put it on the board.")); var wrap = new WrapPanel();
            foreach (var b in things)
            {
                var c = new StackPanel { Width = 150 }; var pic = new Border { Height = 94, CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), BorderBrush = P.Line, ClipToBounds = true, Background = P.CardHover }; if (b.Thumb is not null) pic.Child = new Image { Source = b.Thumb, Stretch = Stretch.Uniform }; c.Children.Add(pic); var row = new DockPanel();
                var bin = IconButton(Glyph.Delete, "Remove " + b.Name, () => { }, 36); DockPanel.SetDock(bin, Dock.Right); row.Children.Add(bin); var t = Ui.Text(b.Name, 13, Skin.Text); t.VerticalAlignment = VerticalAlignment.Center; t.Margin = new Thickness(4, 0, 0, 0); t.TextTrimming = TextTrimming.CharacterEllipsis; row.Children.Add(t); c.Children.Add(row);
                var card = new Border { Child = c, Margin = new Thickness(5), Cursor = Cursors.Hand, Focusable = true, Background = Brushes.Transparent }; AutomationProperties.SetName(card, b.Name); pic.OnClick(() => done(b.Path)); card.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space && e.Source == card) { e.Handled = true; done(b.Path); } };
                bin.Click += () => { if (Mac.Trash(b.Path, out _)) wrap.Children.Remove(card); else Toast("That couldn't be moved to the Trash"); }; wrap.Children.Add(card);
            }
            s.Children.Add(wrap); var no = new GlassButton(null, things.Count == 0 ? "Close" : "Cancel"); no.Click += () => done(null); s.Children.Add(SheetHost.Buttons(no)); return new ScrollViewer { Content = s, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        }, 580);
        foreach (var b in things) b.Thumb?.Dispose(); if (pick is null) return; var board = BoardPath;
        try { var b = await Task.Run(() => BoardStore.Load(pick)); if (_inBoard && BoardPath == board) _canvas.InsertBoard(b); } catch (Exception e) when (e is IOException or InvalidDataException or System.Text.Json.JsonException or UnauthorizedAccessException) { Toast("That couldn't be opened"); }
    }
}
