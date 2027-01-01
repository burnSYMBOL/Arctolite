using System.Globalization;
using Arctolite.Services;
using Arctolite.UI.Apps;
using Arctolite.UI.Apps.Music;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using Arctolite.Core.Apps.Photos;

namespace Arctolite.UI.Photos;

/// <summary>
/// Arctolite Photos: your pictures like on an iPhone. Library (every photo by the day it was taken, newest at the bottom, pinch for bigger or
/// smaller thumbnails) and Albums (your own, Favorites, Videos, Screenshots, Apple Photos' and each folder), and a full-window viewer with
/// pinch-to-zoom and swipe, an editor, and two photos side by side; plus IrfanView's handy extras.
/// </summary>
public sealed partial class PhotosWindow : AppWindow
{
    static PhotosPrefs S => PhotosApp.Settings;
    const string OnThisDay = "*day", People = "*people", Places = "*places", Edited = "*edited", HiddenKey = "*hidden", YearKey = "*year";
    const string Recents = "*recents", Favorites = "*favorites", VideosKey = "*videos", Screenshots = "*screenshots";

    readonly PhotoGrid _grid = new(); readonly VirtualGrid _albumsView = new() { IsVisible = false, Pad = new Thickness(24, 10, 24, 110) }; readonly PhotoViewer _viewer = new(); readonly CompareView _compare = new(); readonly FolderWatch _watch = new();
    readonly Border _tabBar, _pickBar; readonly GlassButton _back, _tools, _libraryTab, _albumsTab, _pickCompare, _pickTrash, _pickMove; readonly List<GlassButton> _pickButtons = new(); readonly TextBlock _pickText, _status; readonly StackPanel _statusBox; readonly GlassButton _statusButton; readonly GlassTextBox _search = new("Search") { Width = 190, IsVisible = false }; readonly Debouncer _typed = new(TimeSpan.FromMilliseconds(160));
    List<PhotoItem> _all = new(); string? _album; string _query = ""; bool _albums, _scanned, _stale, _dark; CancellationTokenSource? _scan; int _filter; Action? _statusAct;
    /// <summary>Choosing photos (null when not), and whether it is to compare two.</summary>
    HashSet<string>? _sel; bool _comparing; int _anchor = -1; List<PhotoLibrary.Gone> _gone = new();

    internal PhotoGrid Grid_ => _grid; internal PhotoViewer Viewer => _viewer; internal CompareView Compare => _compare; internal IReadOnlyList<PhotoItem> Library => _all; internal bool Scanned => _scanned && _scan is null; internal int Scans; internal TimeSpan ScanTime; internal IReadOnlyCollection<string>? Selection => _sel;

    internal WindowSight Sight { get; private set; } = null!;

    public PhotosWindow() : base(PhotosApp.Info, S.Look, 1180, 800)
    {
        TitleText.Text = "Library"; Toasts.Margin = new Thickness(12, 0, 12, 92); ((Control)_albumsView.Content!).VerticalAlignment = VerticalAlignment.Top; Body.Children.Add(_grid); Body.Children.Add(_albumsView);
        _grid.Columns = S.Columns; _grid.IsFavorite = IsFavorite; _grid.Stars = PhotoShelf.Stars; _grid.IsSelected = p => _sel?.Contains(p) == true; _grid.Opened += Clicked; _grid.MenuAsked += PhotoMenu; _grid.ColumnsChanged += c => { S.Columns = c; PhotosApp.Save(); }; _grid.MonthChanged += _ => Month();

        // Top: back (in an album), search, choose, compare, add a folder, settings.
        _back = IconButton(Glyph.ChevronLeft, "Back to albums", ShowAlbums); _back.Margin = new Thickness(0, 0, 8, 0); _back.IsVisible = false; Leading.Children.Add(_back);
        _search.Box.MinHeight = 32; _search.Box.TextChanged += (_, _) => _typed.Run(() => Search(_search.Text)); Actions.Children.Add(_search); AddAction(Glyph.Search, "Search (⌘F)", ToggleSearch); AddAction("sf:checkmark.circle", "Select photos", () => { if (_sel is null) StartPick(false); else EndPick(); }); AddAction("sf:rectangle.split.2x1", "Compare two photos side by side", () => StartPick(true)); AddAction(Glyph.Add, "Add a folder to the library", () => _ = AddFolder()); _tools = AddAction(Glyph.More, "Import, sort and more", () => ShowMenu(ToolsMenu(), _tools)); AddAction(Glyph.Settings, "Arctolite Photos settings (⌘,)", ShowSettings);

        // Bottom: the floating tab bar; in its place while choosing photos: what can be done with them.
        _libraryTab = Tab("\uE91B", "Library", () => ShowLibrary()); _albumsTab = Tab("\uE8F1", "Albums", ShowAlbums); var tabs = new StackPanel { Orientation = Orientation.Horizontal }; tabs.Children.Add(_libraryTab); tabs.Children.Add(_albumsTab); _tabBar = Floating(tabs); Body.Children.Add(_tabBar);
        _pickText = Ui.Text("", 14, P.Text, FontWeight.SemiBold); _pickText.Margin = new Thickness(12, 0, 8, 0); var pick = new StackPanel { Orientation = Orientation.Horizontal }; pick.Children.Add(_pickText); GlassButton Do(string glyph, string name, Action act) { var b = IconButton(glyph, name, act, 36); b.Margin = new Thickness(2, 0); pick.Children.Add(b); _pickButtons.Add(b); return b; }
        Do("\uEB51", "Favorite", () => { var all = Chosen(); bool on = all.Any(i => !IsFavorite(i.Path)); foreach (var i in all) if (IsFavorite(i.Path) != on && !AppleHeart(i.Path)) ToggleFavorite(i.Path); _grid.RefreshBadges(); Toast(on ? "Added to favorites" : "Removed from favorites"); }); Do("\uE8C8", "Copy", () => _ = Copy(Chosen())); Do("\uE72D", "Share", () => _ = Share(Chosen(), _pickBar!)); Do("sf:rectangle.stack.badge.plus", "Add to an album…", () => _ = AddToAlbum(Chosen())); _pickMove = Do("\uE8B7", "Move to a folder…", () => _ = MoveTo(Chosen())); _pickCompare = Do("sf:rectangle.split.2x1", "Compare", () => CompareChosen()); _pickTrash = Do(Glyph.Delete, "Move to the Trash", () => _ = Trash(Chosen()));
        GlassButton more = null!; more = Do(Glyph.More, "Edit, export, print…", () => ShowMenu(ManyMenu(Chosen()), more)); var end = new GlassButton(null, "Done") { MinHeight = 34, Margin = new Thickness(6, 0, 0, 0) }; end.Click += EndPick; pick.Children.Add(end); _pickBar = Floating(pick); _pickBar.IsVisible = false; Body.Children.Add(_pickBar);

        _status = Ui.Text("", 16, P.SubText, wrap: true); _status.TextAlignment = TextAlignment.Center; _status.MaxWidth = 460; _statusButton = new GlassButton(null, "") { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 16, 0, 0), IsVisible = false }; _statusButton.Click += () => _statusAct?.Invoke(); _statusBox = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(30, 0, 30, 60), IsVisible = false }; _statusBox.Children.Add(_status); _statusBox.Children.Add(_statusButton); _statusSecond.Click += () => _secondAct?.Invoke(); _statusBox.Children.Add(_statusSecond); Body.Children.Add(_statusBox);

        // Over everything but menus, sheets and messages: the viewer and two photos side by side.
        foreach (var c in new Control[] { _viewer, _compare }) { Grid.SetRowSpan(c, 2); Root.Children.Insert(Root.Children.IndexOf(Menu), c); } EnableDrag(_viewer.TopRow); EnableDrag(_compare.TopRow); EnableDrag(_viewer.Editor.TopRow);
        _viewer.IsFavorite = IsFavorite; _viewer.ToggleFavorite = ToggleFavorite; _viewer.Toast = m => Toast(m); _viewer.ShowMenu = (m, at) => ShowMenu(m, at); _viewer.Confirm = (t, m, ok) => Sheets.Confirm(t, m, ok); _viewer.DeletePhoto = i => Trash([i]); _viewer.Copy = i => Copy([i]); _viewer.FileActions = FileMenu; _viewer.EditActions = EditMenu; _viewer.EditWords = i => _ = Words([i]); _viewer.Words = i => (PhotoShelf.Now.Captions.GetValueOrDefault(i.Path), PhotoShelf.TagsOf(i.Path)); _viewer.Editor.Ask = (t, now) => Sheets.Prompt(t, "Words", now, "OK"); _viewer.Editor.Copied = () => _copiedEdit; _viewer.Editor.CopyEdit = r => _copiedEdit = r; _viewer.Rate = (i, n) => Rate([i], n); _viewer.StripOn = S.Strip; _viewer.StripChanged += on => { S.Strip = on; PhotosApp.Save(); }; _viewer.SlideFade = S.SlideFade; _viewer.SlideShuffle = S.SlideShuffle; _viewer.SlideMusic = S.SlideMusic; _grid.Drag = DragOut; _viewer.SlideSeconds = S.SlideSeconds; _viewer.ViewMode = S.ViewMode; _viewer.ViewModeChanged += m => { S.ViewMode = m; PhotosApp.Save(); };
        _viewer.CompareWith = first => { _viewer.Close(); StartPick(true, first); }; _viewer.Opened += () => { Toasts.Hide(); Dark(true); }; _viewer.Editor.Opened += () => Toasts.Hide(); _viewer.FavoriteChanged += _grid.RefreshBadges; _viewer.Changed += p => { _grid.Refresh(p); Reload(); };
        _viewer.Closed += i => { Dark(_compare.IsOpen); _grid.RefreshBadges(); if (i is not null && _grid.IndexOf(i.Path) is var n and >= 0) _grid.ScrollIntoView(n); if (_stale) Reload(); Focus(); };
        _compare.LinkedChanged += on => { S.CompareLinked = on; PhotosApp.Save(); }; _compare.Opened += () => Dark(true); _compare.Closed += () => { Dark(_viewer.IsOpen); Focus(); };

        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel); LookChanged += Recolour; MacApp.SystemLookChanged += Redark; DragDrop.SetAllowDrop(this, true); AddHandler(DragDrop.DropEvent, (_, e) => { var f = e.DataTransfer.TryGetFiles()?.Select(i => i.TryGetLocalPath()).OfType<string>().ToList(); if (f is { Count: > 0 }) OpenFiles(f); });
        _watch.Changed += () => { if (MacWindow.Seen(this)) Reload(); else _stale = true; };   // out of sight: looked at when the window comes back
        Activated += (_, _) => { _viewer.Wake(); if (_stale) Reload(); }; PointerEntered += (_, _) => _viewer.Wake(); PropertyChanged += (_, e) => { if (e.Property == WindowStateProperty) { double left = IsFullScreen ? 18 : WindowControlsInset; _viewer.Inset(left); _compare.Inset(left); _viewer.Wake(); } };
        PhotoShelf.Saved += Remember; PhotoMarks.Edited += Remember; var sight = new WindowSight(this); sight.Changed += () => { if (!sight.Seen) _viewer.StopSlideshow(); }; Sight = sight;   // nobody sees it: the slideshow ends and the screen may sleep
        Closed += (_, _) => { _gone_ = true; _ended.Cancel(); PhotoShelf.Saved -= Remember; PhotoMarks.Edited -= Remember; _scan?.Cancel(); _learn?.Cancel(); PhotoIndex.Save(); _watch.Dispose(); _viewer.Shutdown(); MacApp.SystemLookChanged -= Redark; };
        // The folders are only touched once the window is there: macOS may ask for permission.
        Opened += (_, _) => Dispatcher.UIThread.Post(() => { Reload(false); Task.Run(PhotoEditIo.Tidy); }, DispatcherPriority.Background); Recolour(); SelectTab();
    }

    // ───────── look ─────────

    static GlassButton Tab(string glyph, string name, Action act) { var b = new GlassButton(glyph, name, glyphSize: 15) { MinHeight = 40, MinWidth = 118, CornerRadius = new CornerRadius(20), Margin = new Thickness(2, 0) }; b.Click += act; return b; }
    static Border Floating(Control child) => new() { Child = child, Padding = new Thickness(6), CornerRadius = new CornerRadius(27), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(8, 0, 8, 20), BorderBrush = Skin.GlassStroke, BorderThickness = new Thickness(1), BoxShadow = Ui.Shadow(26, 6, 0x60) };
    void SelectTab() { foreach (var (b, on) in new[] { (_libraryTab, !_albums), (_albumsTab, _albums) }) { b.SetAccent(on); if (!on) b.SetRest(Brushes.Transparent); AutomationProperties.SetItemStatus(b, on ? "Selected" : ""); } }
    void Recolour()
    {
        _tabBar.Background = _pickBar.Background = P.Bar; _pickText.Foreground = P.Text; _status.Foreground = P.SubText; foreach (var b in Actions.Children.Concat(Leading.Children).OfType<GlassButton>().Concat(_pickButtons)) b.SetForeground(P.Text); SelectTab(); if (_albumsView.IsVisible) ShowAlbums(); Redark();
    }
    /// <summary>The viewer, compare and the editor are black in every look: menus, sheets and buttons over them are dark too.</summary>
    void Dark(bool on) { if (_dark == on) return; _dark = on; if (!P.IsLight) return; if (on) Redark(); else SetLook(S.Look); }
    void Redark() { if (_dark && P.IsLight) { Skin.Apply(true); RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark; } }

    // ───────── the library ─────────

    /// <summary>Reads the library's folders again (beside the UI thread). What is on screen only changes when something did.</summary>
    void Reload(bool keepView = true)
    {
        _stale = false; _scan?.Cancel(); var cts = _scan = new CancellationTokenSource(); if (!_scanned) Status("Finding your photos…"); bool apple = S.ApplePhotos; var clock = System.Diagnostics.Stopwatch.StartNew(); var dates = PhotoShelf.Now.Dates.ToDictionary(); var carriers = PhotoMarks.Carriers(S); var hidden = PhotoShelf.Now.Hidden.ToHashSet(StringComparer.Ordinal); var marks = new Dictionary<string, PhotoMark>(PhotoMarks.Now);
        Task.Run(() => { var roots = PhotoLibrary.Roots(S); var found = PhotoLibrary.Library(S, roots, cts.Token, dates); return (roots, found, again: cts.IsCancellationRequested ? null : PhotoMarks.Match(found.Items, found.Refused, found.Edited, carriers, hidden, marks, cts.Token)); }, cts.Token).ContinueWith(t =>
        {
            if (cts.IsCancellationRequested || _scan != cts) return; _scan = null; Scans++; ScanTime = clock.Elapsed; if (t.Status != TaskStatus.RanToCompletion) { Status("The library couldn't be read: " + t.Exception?.GetBaseException().Message); return; } var (roots, found, again) = t.Result; if (again is not null) found = found with { Items = Adopt(again, found.Items) }; Remember(); _watch.Set(roots); bool first = !_scanned; _scanned = true;
            if (first) Thumbs.Tidy(); bool same = !first && Same(_all, found.Items); TakeAll(found.Items); Learn(); ShowRefused(roots, found.Refused, apple, first); if (same) { Month(); return; }
            if (_viewer.IsOpen && _viewer.Current is { } c && _all.Any(i => i.Path == c.Path) && !_openedAlone) { var list = _album is null ? _all : AlbumItems(_album); _viewer.SetItems(_query == "" ? list : Match(list, _query, Fav)); }
            if (_albumsView.IsVisible) ShowAlbums(); else Show(scrollToEnd: !keepView);
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }
    static bool Same(List<PhotoItem> a, List<PhotoItem> b) { if (a.Count != b.Count) return false; for (int i = 0; i < a.Count; i++) if (a[i].Path != b[i].Path || a[i].Stamp != b[i].Stamp || a[i].InCloud != b[i].InCloud || a[i].Motion != b[i].Motion || a[i].Date != b[i].Date) return false; return true; }

    void ShowRefused(List<string> roots, List<string> refused, bool apple, bool first)
    {
        void Privacy() => Mac.OpenUrl("x-apple.systempreferences:com.apple.preference.security?Privacy_FilesAndFolders"); var no = refused.Where(r => roots.Contains(r)).Select(Path.GetFileName).ToList();
        if (_all.Count == 0 && no.Count > 0) { Status($"macOS doesn't let Arctolite Photos look into “{string.Join("”, “", no)}”.\nAllow it in System Settings › Privacy & Security › Files & Folders, then come back.", "Open Privacy settings", Privacy); _stale = true; }
        else if (_all.Count == 0) Status(roots.Count == 0 ? "There's no Pictures folder here.\nAdd a folder with your photos." : "No photos yet.\nPut pictures in your Pictures folder, or add another folder.", "Add a folder…", () => _ = AddFolder(), !apple && Directory.Exists(PhotosApp.AppleLibrary) || !apple && Mac.Quiet == false ? ("Show my Photos library", ShowApple) : null);
        else { Status(null); if (first && no.Count > 0) Toasts.Show(no.Contains("originals") ? "macOS doesn't let Arctolite Photos look into your Photos library." : $"macOS doesn't let Arctolite Photos look into “{no[0]}”.", "Settings", Privacy); }
    }
    void Status(string? text, string? button = null, Action? act = null, (string Text, Action Act)? second = null) { _statusSecond.IsVisible = second is not null; if (second is { } z) { _statusSecond.Text = z.Text; _secondAct = z.Act; } _statusBox.IsVisible = text is not null; _status.Text = text ?? ""; _statusButton.IsVisible = button is not null; if (button is not null) _statusButton.Text = button; _statusAct = act; }

    void Month() { if (_albumsView.IsVisible) { SetSubtitle(null); return; } int n = _grid.Items.Count; SetSubtitle(n == 0 ? _looking : _grid.Month + "  ·  " + (_album is null && _query == "" && S.Filter > 0 ? $"{Filters[S.Filter]}: {n:N0}" : _album is null && _query == "" ? $"{_photos:N0} photos, {n - _photos:N0} videos" : n == 1 ? "1 item" : $"{n:N0} items") + (_looking is null ? "" : "  ·  " + _looking)); }
    int _photos; readonly GlassButton _statusSecond = new(null, "") { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0), IsVisible = false }; Action? _secondAct;

    void ShowLibrary(bool scrollToEnd = true) { _album = null; _albums = false; Show(scrollToEnd); }
    void Show(bool scrollToEnd)
    {
        SelectTab(); TitleText.Text = _album is null ? "Library" : AlbumName(_album); _back.IsVisible = _album is not null; _albumsView.IsVisible = false; _grid.IsVisible = true; var from = _album is null ? _all : AlbumItems(_album);
        if (_query == "" && S.Sort == 0 && (S.Filter == 0 || _album is not null)) { Put(from); return; } int n = ++_filter; var q = _query; var fav = Fav.ToHashSet(); var shelf = Snap(); int sort = S.Sort, filter = _album is null ? S.Filter : 0; Task.Run(() => Sorted(Filtered(q == "" ? from : Match(from, q, fav, shelf), filter, shelf), sort, shelf)).ContinueWith(t => { if (n == _filter && t.Status == TaskStatus.RanToCompletion) Put(t.Result); }, TaskScheduler.FromCurrentSynchronizationContext());
        void Put(IReadOnlyList<PhotoItem> items) { _filter++; _photos = items.Count(p => !p.IsVideo); _grid.SetItems(items, scrollToEnd); if (_all.Count > 0) Status(items.Count > 0 ? null : _query != "" ? $"Nothing found for “{_query}”." : _album == Favorites ? "No favorites yet.\nClick the heart under a photo to keep it here." : _album?[0] == '+' ? "This album is empty.\nSelect photos in the library, then “Add to an album”." : _album is null && S.Filter > 0 ? $"No photos for “{Filters[S.Filter]}”." : "Nothing here.", _album is null && S.Filter > 0 && items.Count == 0 && _query == "" ? "Show all" : null, () => { S.Filter = 0; PhotosApp.Save(); Show(true); }); Month(); }
    }
    /// <summary>
    /// Every word has to be in the name, caption, tags, folder, the month or year ("march 2024"), or be "video", "live",
    /// "favorite"; or, once the pictures were looked at, be something in the picture ("dog", "beach") or a word written in it.
    /// </summary>
    internal static List<PhotoItem> Match(IReadOnlyList<PhotoItem> from, string query, HashSet<string> favorites, Shelf_? shelf = null)
    {
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries); var months = CultureInfo.CurrentCulture.DateTimeFormat.MonthNames; bool Has(string s, string w) => s.Contains(w, StringComparison.CurrentCultureIgnoreCase);
        bool Tag(string p, string w) => shelf?.Tags.TryGetValue(p, out var t) == true && (w[0] == '#' ? w.Length > 1 && t.Any(x => x.Replace(' ', '-').Equals(w[1..].Replace(' ', '-'), StringComparison.CurrentCultureIgnoreCase)) : t.Any(x => Has(x, w)));
        bool Inside(PhotoItem p, string w) => PhotoIndex.Get(p) is { Seen: true } f && (w.Length > 2 && f.Labels.Contains("|" + w, StringComparison.OrdinalIgnoreCase) || w.Length > 2 && w.EndsWith('s') && f.Labels.Contains("|" + w[..^1] + "|", StringComparison.OrdinalIgnoreCase) || w.Length > 1 && f.Text.Length > 0 && Has(f.Text, w) || f.Faces > 0 && w.Length > 3 && (Has("people", w) || Has("faces", w)));
        return from.Where(p => words.All(w => Has(p.Name, w) || Has(months[p.Date.Month - 1], w) || p.Date.Year.ToString(CultureInfo.InvariantCulture) == w || Has(Path.GetFileName(p.Folder), w) || p.IsVideo && Has("videos", w) && w.Length > 2 || p.Motion is not null && Has("live", w) && w.Length > 2 || w.Length > 2 && Has("favorites", w) && favorites.Contains(p.Path) || Tag(p.Path, w) || shelf?.Captions.TryGetValue(p.Path, out var c) == true && Has(c, w) || Inside(p, w))).ToList();
    }
    void Search(string q) { q = q.Trim(); if (q == _query) return; _query = q; if (_albumsView.IsVisible) { _album = null; _albums = false; } Show(scrollToEnd: true); }
    void ToggleSearch() { if (_search.IsVisible) { _typed.Cancel(); _search.IsVisible = false; _search.Text = ""; _typed.Cancel(); Search(""); Focus(); return; } _search.IsVisible = true; _search.Box.Focus(); OfferLooking(); }

    // ───────── albums ─────────

    string AlbumName(string key) => key switch { Recents => "Recents", Favorites => "Favorites", VideosKey => "Videos", Screenshots => "Screenshots", OnThisDay => "On this day", People => "People", Places => "With a place", Edited => "Edited", HiddenKey => "Hidden", _ when key.StartsWith(YearKey) => "Best of " + key[YearKey.Length..], _ when key[0] == '+' => PhotoShelf.Album(key)?.Name ?? "Album", _ when key[0] == '@' => key[1..], _ when PhotoLibrary.IsInPackage(key) => "Apple Photos", _ => Path.GetFileName(key) };
    // Apple Photos sorts its originals into 16 nameless folders: one album.
    static string FolderKey(PhotoItem p) => p.ReadOnly && p.Path.IndexOf("/originals/", StringComparison.Ordinal) is var i and > 0 ? p.Path[..(i + 10)] : p.Folder;
    // macOS puts screenshots on the Desktop or wherever they're set to go, named in the Mac's language; iPhone's are PNGs in "Screenshots" when exported.
    static bool IsScreenshot(PhotoItem p) => !p.IsVideo && (Path.GetFileName(p.Folder).Contains("Screenshot", StringComparison.OrdinalIgnoreCase) || p.Name.StartsWith("Screenshot", StringComparison.OrdinalIgnoreCase) || p.Name.StartsWith("Screen Shot", StringComparison.OrdinalIgnoreCase));
    List<PhotoItem> AlbumItems(string key) => key switch { Recents => _all, Favorites => _all.Where(p => IsFavorite(p.Path)).ToList(), VideosKey => _all.Where(p => p.IsVideo).ToList(), Screenshots => _all.Where(IsScreenshot).ToList(), _ when key[0] is '*' or '+' or '@' => MoreAlbum(key), _ => _all.Where(p => FolderKey(p) == key).ToList() };

    void ShowAlbums()
    {
        if (_sel is not null) EndPick(); if (_query != "" || _search.IsVisible) { _search.IsVisible = false; _typed.Cancel(); _search.Text = ""; _typed.Cancel(); _query = ""; } _filter++; _album = null; _albums = true; SelectTab(); TitleText.Text = "Albums"; _back.IsVisible = false; _grid.IsVisible = false; _albumsView.IsVisible = true; SetSubtitle(null); if (_scanned && _all.Count > 0) Status(null);
        _albumsView.Header = AlbumsHeader(); var cards = new List<(string Key, List<PhotoItem> Items)>(); foreach (var k in new[] { Recents, Favorites, VideosKey, Screenshots, OnThisDay, People, Places }) { var l = AlbumItems(k); if (l.Count > 0 || k == Favorites && _all.Count > 0) cards.Add((k, l)); }
        foreach (var a in PhotoShelf.Now.Albums) cards.Add(("+" + a.Id, AlbumItems("+" + a.Id))); if (AppleLists.Now is { } lib) foreach (var (name, _) in lib.Albums) { var l = AlbumItems("@" + name); if (l.Count > 0) cards.Add(("@" + name, l)); }
        foreach (var y in _all.Where(p => !p.IsVideo && !IsScreenshot(p)).GroupBy(p => p.Date.Year).Where(y => y.Count() >= 24 && y.Key < DateTime.Now.Year).Select(y => y.Key).OrderDescending().Take(3)) { var k = YearKey + y.ToString(CultureInfo.InvariantCulture); cards.Add((k, AlbumItems(k))); }
        cards.AddRange(_all.GroupBy(FolderKey).Select(g => (g.Key, Items: g.ToList())).OrderByDescending(g => g.Items[^1].Date)); if (_hiddenItems.Count > 0) cards.Add((HiddenKey, _hiddenItems)); _albumsView.Set(cards.Count, i => Card(cards[i].Key, cards[i].Items), w => w + 58, 168, 20);
    }
    Control Card(string key, List<PhotoItem> items)
    {
        var cover = new Border { CornerRadius = new CornerRadius(16), ClipToBounds = true, Background = P.Card }; var img = new Image { Stretch = Stretch.UniformToFill }; RenderOptions2.HighQuality(img); Thumbs.Small? held = null; bool gone = false;
        var g = new Grid(); g.Children.Add(Ui.Icon(key == HiddenKey ? "sf:eye.slash" : key[0] == '+' ? "sf:rectangle.stack" : items.Count == 0 ? "\uEB51" : Glyph.Picture, 40, P.SubText)); g.Children.Add(img); cover.Child = g; void Cover(int back) => Thumbs.Get(items[^back], 400, () => !gone, s => { if (gone || s?.Picture is null) { Thumbs.Release(s); if (!gone && back < 6 && back < items.Count) Cover(back + 1); return; } held = s; img.Source = s.Picture; }); if (items.Count > 0 && key != HiddenKey) Cover(1);   // the newest that has a picture
        var name = Ui.Text(AlbumName(key), 14.5, P.Text, FontWeight.SemiBold); name.Margin = new Thickness(2, 8, 0, 0); var count = Ui.Text(items.Count.ToString("N0", CultureInfo.CurrentCulture), 12.5, P.SubText); count.Margin = new Thickness(2, 1, 0, 0);
        var c = new DockPanel { Background = Brushes.Transparent }; DockPanel.SetDock(count, Dock.Bottom); DockPanel.SetDock(name, Dock.Bottom); c.Children.Add(count); c.Children.Add(name); c.Children.Add(cover); AutomationProperties.SetName(c, $"{AlbumName(key)}, {items.Count:N0} items"); if (key[0] == '@') c.ToolTip = "An album in your Photos library: only shown here"; else if (key[0] is not ('*' or '+')) c.ToolTip = PhotoLibrary.IsInPackage(key) ? "Your Photos library: only shown here, never changed" : key; c.DetachedFromVisualTree += (_, _) => { gone = true; img.Source = null; Thumbs.Release(held); held = null; };
        Kit.Pressable(c, () => OpenAlbum(key), key[0] == '+' ? () => ShowMenu(AlbumMenu(key), null, AlbumName(key)) : key[0] is '*' or '@' ? null : () => ShowMenu([new(Glyph.Folder, "Show in Finder", () => Mac.Reveal(key))], null)); return c;
    }
    void OpenAlbum(string key) { _album = key; _albums = true; Show(scrollToEnd: true); }

    // ───────── opening ─────────

    bool _openedAlone;
    void Clicked(int i, KeyModifiers keys)
    {
        var item = _grid.Items[i]; if (_sel is null && (keys & (KeyModifiers.Meta | KeyModifiers.Shift)) != 0) { StartPick(false); if (_grid.Focused >= 0) _anchor = _grid.Focused; } if (_sel is not null) { Pick(i, keys.HasFlag(KeyModifiers.Shift)); return; } _openedAlone = false; _grid.Focused = -1; _viewer.Open(_grid.Items, i);
    }

    /// <summary>Opening pictures from Finder ("Open with", or dropped here): straight to the viewer, with the arrows going through the folder. A dropped folder joins the library.</summary>
    public void OpenFiles(IReadOnlyList<string> files)
    {
        if (files.FirstOrDefault(Directory.Exists) is { } dir) { Join(dir); return; } var file = files.FirstOrDefault(f => PhotoLibrary.IsImage(f) || PhotoLibrary.IsVideo(f)); if (file is null) { Toast("Arctolite Photos opens pictures and videos."); return; } if (_compare.IsOpen) _compare.Close(); if (_viewer.Editor.IsOpen) { Toast("Finish or cancel the edit first."); return; }
        Task.Run(() => PhotoLibrary.Item(file)).ContinueWith(t =>
        {
            if (t.Status != TaskStatus.RanToCompletion || t.Result is not { } item) { Toast("That file isn't there any more, or macOS doesn't let Arctolite Photos read it."); return; } _openedAlone = true; _viewer.Open([item], 0);
            Task.Run(() => PhotoLibrary.Folder(item.Folder)).ContinueWith(l => { if (l.Status == TaskStatus.RanToCompletion && l.Result.Count > 1 && _viewer.IsOpen) _viewer.SetItems(l.Result); }, TaskScheduler.FromCurrentSynchronizationContext());
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }
    async Task OpenDialog() { var f = await Services.Pick.Files(this, "Open pictures", "Pictures and videos", false, PhotoLibrary.ImageExtensions.Concat(PhotoLibrary.VideoExtensions).ToArray()); if (f.Count > 0) OpenFiles(f); }

    // ───────── choosing photos ─────────

    /// <summary>Starts choosing photos; to compare, the second one opens both side by side (one may already be chosen).</summary>
    void StartPick(bool compare, PhotoItem? first = null)
    {
        if (_albumsView.IsVisible) ShowLibrary(false); _sel = new(StringComparer.Ordinal); _comparing = compare; _anchor = -1; if (first is { IsVideo: false }) _sel.Add(first.Path); _grid.Picking = true; _tabBar.IsVisible = false; _pickBar.IsVisible = true; PickText(); _grid.RefreshBadges(); if (first is not null) _grid.ScrollIntoView(_grid.IndexOf(first.Path));
    }
    void EndPick() { _sel = null; _comparing = false; _grid.Picking = false; _pickBar.IsVisible = false; _tabBar.IsVisible = true; _grid.RefreshBadges(); }
    void PickText()
    {
        int n = _sel?.Count ?? 0; _pickText.Text = _comparing ? n == 1 ? "Now select a second photo" : "Select two photos to compare" : n == 0 ? "Select photos" : n == 1 ? "1 selected" : $"{n:N0} selected"; bool own = n > 0 && Chosen().All(i => !i.ReadOnly); foreach (var b in _pickButtons) { b.IsVisible = !_comparing; b.IsEnabled = n > 0; } _pickTrash.IsEnabled = _pickMove.IsEnabled = own; _pickCompare.IsEnabled = n == 2 && Chosen().All(i => !i.IsVideo && !i.InCloud);
    }
    List<PhotoItem> Chosen() => _sel is null ? new() : _all.Where(i => _sel.Contains(i.Path)).ToList();
    void Pick(int index, bool range)
    {
        if (_sel is null || index < 0 || index >= _grid.Items.Count) return; var item = _grid.Items[index]; if (_comparing && (item.IsVideo || item.InCloud)) { Toast(item.IsVideo ? "Videos can't be compared: choose photos" : "This photo is in iCloud: open it once to download it"); return; }
        if (range && !_comparing && _anchor >= 0) for (int i = Math.Min(_anchor, index); i <= Math.Max(_anchor, index) && i < _grid.Items.Count; i++) _sel.Add(_grid.Items[i].Path); else { if (!_sel.Remove(item.Path)) _sel.Add(item.Path); _anchor = index; } _grid.RefreshBadges(); PickText(); if (_comparing && _sel.Count == 2) CompareChosen(item.Path);
    }
    void CompareChosen(string? second = null) { var two = Chosen(); if (two.Count != 2) return; if (second is not null && two[0].Path == second) two.Reverse(); EndPick(); _compare.Open(two[0], two[1], _grid.Items, S.CompareLinked); }

    // ───────── what can be done with a photo ─────────

    void PhotoMenu(int i, Control at)
    {
        var item = _grid.Items[i]; if (_sel?.Contains(item.Path) == true && _sel.Count > 1) { var all = Chosen(); bool own = all.All(x => !x.ReadOnly); ShowMenu([new("\uE8C8", "Copy", () => _ = Copy(all), Hint: "⌘C"), new("\uE72D", "Share…", () => _ = Share(all, at)), new("sf:rectangle.stack.badge.plus", "Add to an album…", () => _ = AddToAlbum(all)), new("\uE8B7", "Move to a folder…", () => _ = MoveTo(all), own), new("-", "-", null), .. ManyMenu(all), new("-", "-", null), new(Glyph.Delete, $"Move {all.Count:N0} to the Trash", () => _ = Trash(all), own, true, "⌘⌫")], null, $"{all.Count:N0} selected"); return; }
        bool fav = IsFavorite(item.Path); var m = new List<MenuItemSpec> { new(item.IsVideo ? "\uE768" : "\uE890", "Open", () => Clicked(i, KeyModifiers.None)), new(fav ? "\uEB52" : "\uEB51", fav ? "Remove from favorites" : "Favorite", () => { ToggleFavorite(item.Path); _grid.RefreshBadges(); }), new("sf:checkmark.circle", "Select", () => { if (_sel is null) StartPick(false); Pick(_grid.IndexOf(item.Path), false); }) };
        if (!item.IsVideo && !item.InCloud) m.Add(new("sf:rectangle.split.2x1", "Compare with…", () => StartPick(true, item))); m.Add(new("-", "-", null)); m.Add(new("\uE8C8", "Copy", () => _ = Copy([item]), Hint: "⌘C")); m.AddRange(FileMenu(item, at)); ShowMenu(m, null, item.Name);
    }
    IEnumerable<MenuItemSpec> FileMenu(PhotoItem i, Control at)
    {
        bool own = !i.ReadOnly; yield return new("\uE72D", "Share…", () => _ = Share([i], at)); yield return new("sf:rectangle.stack.badge.plus", "Add to an album…", () => _ = AddToAlbum([i])); if (_album is { } al && PhotoShelf.Album(al) is { } mine && mine.Photos.Contains(i.Path)) yield return new("sf:rectangle.stack.badge.minus", "Remove from this album", () => FromAlbum(mine, [i])); yield return new("sf:tag", "Caption and tags…", () => _ = Words([i]), Hint: "T"); yield return new("sf:star", PhotoShelf.Stars(i.Path) is > 0 and var st ? "Stars: " + new string('★', st) + "…" : "Stars…", () => StarsMenu([i], at), Hint: "1–5"); if (!i.IsVideo && !i.InCloud) { yield return new("sf:square.and.arrow.up.on.square", "Export…", () => _ = Export([i])); yield return new("\uE749", "Print…", () => _ = PrintSheet([i]), Hint: "⌘P"); } bool put = PhotoShelf.Now.Hidden.Contains(i.Path); yield return new(put ? "sf:eye" : "sf:eye.slash", put ? "Show in the library again" : "Hide", () => Hide([i], !put)); yield return new("\uE787", "Change the date…", () => _ = ChangeDate([i])); yield return new("-", "-", null); yield return new("\uE71B", "Copy file path", () => _ = CopyPath(i.Path)); yield return new(Glyph.Folder, "Show in Finder", () => Mac.Reveal(i.Path)); if (!i.IsVideo && !i.InCloud) yield return new("\uE7AC", "Open in Preview", () => OpenIn("Preview", i.Path));
        yield return new(Glyph.Rename, "Rename…", () => _ = Rename(i), own); yield return new("sf:folder.badge.plus", "Move to a folder…", () => _ = MoveTo([i]), own); yield return new("-", "-", null); yield return new(Glyph.Delete, "Move to the Trash", () => _ = _viewer.IsOpen ? DeleteInViewer() : Trash([i]), own, true);
    }
    Task DeleteInViewer() { _viewer.OnKey(new KeyEventArgs { Key = Key.Delete, RoutedEvent = KeyDownEvent }); return Task.CompletedTask; }
    static void OpenIn(string app, string path) { if (Mac.Quiet) return; var p = new System.Diagnostics.ProcessStartInfo("/usr/bin/open") { UseShellExecute = false }; foreach (var a in path == "" ? ["-a", app] : new[] { "-a", app, "--", path }) p.ArgumentList.Add(a); System.Diagnostics.Process.Start(p)?.Dispose(); }

    /// <summary>The picture itself and its file, so it can be pasted into a message, a document or a Finder folder.</summary>
    async Task Copy(IReadOnlyList<PhotoItem> items)
    {
        if (items.Count == 0 || Clipboard is not { } board) return;
        if (await Finished(items) is not { } files) return;
        try
        {
            var data = new DataTransfer(); if (files.Count == 0) { Toast("This photo is only in iCloud. Open it to download it first."); return; } foreach (var path in files) { var i = items[0]; var d = new DataTransferItem(); if (await StorageProvider.TryGetFileFromPathAsync(new Uri("file://" + Uri.EscapeDataString(path).Replace("%2F", "/"))) is { } f) d.SetFile(f); if (items.Count == 1 && !i.IsVideo && !i.InCloud && await Task.Run(() => Imaging.Load(path, 4096)?.ToBitmap()) is { } pic) d.SetBitmap(pic); if (d.Formats.Count > 0) data.Add(d); }
            await board.SetDataAsync(data); Toast(items.Count > 1 ? $"{items.Count:N0} copied" : items[0].IsVideo ? "Video copied" : "Picture copied: paste it into a message, a document or a folder");
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or NotSupportedException or System.Runtime.InteropServices.COMException) { Log.Note("Copy: " + e.GetType().Name); Toast("Couldn't use the clipboard right now."); }
    }
    async Task CopyPath(string path) { await Ui.Copy(this, path); Toast("Path copied"); }
    /// <summary>Shares the photos as they are shown here: an edited one goes as a finished copy.</summary>
    async Task Share(IReadOnlyList<PhotoItem> items, Control at)
    {
        if (items.Count == 0 || await Finished(items) is not { } files) return; if (files.Count == 0) { Toast("Photos that are only in iCloud can't be shared from here. Open one to download it first."); return; } if (!ShareMenu.Files(at.IsEffectivelyVisible ? at : this, files)) Toast("The share menu can't be shown right now. Use Copy instead.");
    }
    async Task<List<string>?> Finished(IReadOnlyList<PhotoItem> items)
    {
        string? why = null; var work = Task.Run(() => PhotoEditIo.Finished(items, out why)); if (await Task.WhenAny(work, Task.Delay(400)) != work) Toast("Getting your edits ready…"); var files = await work; if (why is not null) Toast(why); return why is not null && files.Count == 0 ? null : files;
    }

    async Task Rename(PhotoItem i)
    {
        string ext = Path.GetExtension(i.Path), stem = Path.GetFileNameWithoutExtension(i.Path); var name = await Sheets.Prompt("Rename", "Name", stem, "Rename"); if (name is null || (name = name.Trim()) == stem) return; if (name.EndsWith(ext, StringComparison.OrdinalIgnoreCase) && name.Length > ext.Length) name = name[..^ext.Length];
        if (name.Length == 0 || name[0] == '.' || name.IndexOfAny(['/', ':', '\0']) >= 0) { Toast("A name can't be empty, start with a dot, or have / or : in it."); return; } string? problem = null; var to = await Task.Run(() => PhotoLibrary.Move(i, Path.Combine(i.Folder, name + ext), out problem)); if (to is null) { Toast(problem ?? "Couldn't rename it."); return; } Moved(i.Path, to); Toast("Renamed to " + Path.GetFileName(to)); PhotosApp.Save(); Reload();
    }
    async Task MoveTo(IReadOnlyList<PhotoItem> items)
    {
        if (items.Count == 0) return; var dir = await Services.Pick.Folder(this, items.Count == 1 ? "Move the photo to…" : $"Move {items.Count:N0} photos to…"); if (dir is null) return; if (PhotoLibrary.IsInPackage(dir + "/")) { Toast("Photos can't be put into Apple Photos' library from here."); return; } int n = 0; string? why = null; var done = new List<(string, string)>();
        await Task.Run(() => { foreach (var i in items) { if (i.Folder == dir) continue; var to = PhotoLibrary.Move(i, Path.Combine(dir, PhotoLibrary.UniqueName(dir, i.Name)), out var p); if (to is null) why ??= p; else { done.Add((i.Path, to)); n++; } } }); foreach (var (a, b) in done) Moved(a, b); if (_sel is not null) EndPick(); PhotosApp.Save(); Toast(why ?? (n == 0 ? "They're already in that folder." : (n == 1 ? "Moved to " : $"{n:N0} moved to ") + Path.GetFileName(dir))); if (n > 0) Reload();
    }
    /// <summary>A photo was given another name or folder here.</summary>
    void Moved(string from, string to)
    {
        MovedAll([(from, to)]); if (PhotoMarks.Now.Remove(from, out var m)) PhotoMarks.Now[to] = m;
    }

    async Task<bool> Trash(IReadOnlyList<PhotoItem> items)
    {
        items = items.Where(i => !i.ReadOnly).ToList(); if (items.Count == 0) { Toast("Photos in Apple Photos' library are only shown here. Delete them in Photos."); return false; }
        if (!await Sheets.Confirm(items.Count > 1 ? $"Move {items.Count:N0} photos to the Trash?" : items[0].IsVideo ? "Move this video to the Trash?" : "Move this photo to the Trash?", items.Count > 1 ? "You can get them back from there." : "You can get it back from there.", "Move to Trash", danger: true)) return false;
        var gone = await Task.Run(() => PhotoLibrary.Trash(items)); if (gone.Count == 0) { Toast("macOS didn't let it go to the Trash."); return false; } _gone = gone; var paths = gone.Select(g => g.Path).ToHashSet(); int n = items.Count(i => paths.Contains(i.Path)); foreach (var p in paths) Thumbs.Forget(p); if (_sel is not null) EndPick();
        _all = _all.Where(i => !paths.Contains(i.Path)).ToList(); if (_albumsView.IsVisible) ShowAlbums(); else Show(false); Toasts.Show(n < items.Count ? $"{n:N0} of {items.Count:N0} moved to the Trash" : n == 1 ? "Moved to the Trash" : $"{n:N0} moved to the Trash", "Undo", () => _ = PutBack()); return true;
    }
    async Task PutBack() { if (_gone.Count == 0) return; var g = _gone; _gone = new(); bool ok = await Task.Run(() => PhotoLibrary.PutBack(g)); Toast(ok ? "Put back" : "Couldn't put everything back. Open the Trash in Finder and choose Put Back."); Reload(); }

    // ───────── favourites ─────────

    HashSet<string>? _fav; HashSet<string> Fav => _fav ??= new(S.Favorites, StringComparer.Ordinal);
    /// <summary>A heart here, or one from Apple Photos (while its library is shown).</summary>
    bool IsFavorite(string path) => Fav.Contains(path) || AppleHeart(path);
    static bool AppleHeart(string path) => AppleLists.Now is { } l && AppleLists.IdOf(path) is { } id && l.All.TryGetValue(id, out var o) && o.Favorite;
    void ToggleFavorite(string path) { if (AppleHeart(path)) { Toast("This heart comes from Apple Photos. Take it away there."); return; } if (Fav.Remove(path)) S.Favorites.Remove(path); else { Fav.Add(path); S.Favorites.Add(path); } PhotosApp.Save(); Remember(); }

    // ───────── folders and settings ─────────

    async Task AddFolder() { if (await Services.Pick.Folder(this, "Add a folder to your photo library") is { } dir) Join(dir); }
    void Join(string dir)
    {
        if (dir.EndsWith(".photoslibrary", StringComparison.OrdinalIgnoreCase) && !S.ApplePhotos) { ShowApple(); if (dir == PhotosApp.AppleLibrary) return; }
        dir = dir.Length > 1 ? dir.TrimEnd('/') : dir; bool apple = dir.EndsWith(".photoslibrary", StringComparison.OrdinalIgnoreCase); if (apple) S.ApplePhotos = true; else if (dir == PhotosApp.Pictures || S.Folders.Contains(dir)) { Toast($"“{Path.GetFileName(dir)}” is already in the library."); return; }
        if (!S.Folders.Contains(dir) && dir != PhotosApp.AppleLibrary) S.Folders.Add(dir); PhotosApp.Save(); Toast(apple ? "Your Photos library is shown too. Nothing in it is ever changed." : "Added " + Path.GetFileName(dir)); Reload(false);
    }

    public void ShowSettings() => _ = SettingsSheet(S.Look, l => { S.Look = l; PhotosApp.Save(); }, s =>
    {
        s.Children.Add(SettingsCaption("Folders in the library")); var list = new StackPanel(); s.Children.Add(list);
        void Fill()
        {
            list.Children.Clear(); list.Children.Add(Ui.Text("Your Pictures folder is always in the library. Add more here (a camera card, an external drive…).", 12.5, Skin.SubText, wrap: true));
            foreach (var f in S.Folders.ToList()) { var row = new DockPanel { Margin = new Thickness(0, 6, 0, 0) }; var remove = new GlassButton(Glyph.Minus, "Remove", danger: true, glyphSize: 12) { MinHeight = 32 }; AutomationProperties.SetName(remove, "Remove " + Path.GetFileName(f)); remove.ToolTip = "Takes it out of the library. The folder and its photos stay where they are."; remove.Click += () => { S.Folders.Remove(f); PhotosApp.Save(); Fill(); Reload(false); }; DockPanel.SetDock(remove, Dock.Right); row.Children.Add(remove); var t = Ui.Text(f, 13); t.ToolTip = f; t.TextTrimming = TextTrimming.PrefixCharacterEllipsis; t.Margin = new Thickness(0, 0, 10, 0); row.Children.Add(t); list.Children.Add(row); }
        }
        Fill(); var add = new GlassButton(Glyph.Add, "Add a folder…", glyphSize: 13) { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) }; add.Click += async () => { await AddFolder(); Fill(); }; s.Children.Add(add);
        s.Children.Add(SwitchRow("Show my Photos library", "Also shows the originals kept in Apple's Photos app. They are only looked at: nothing in there is ever changed, moved or deleted. macOS may ask you to allow it.", S.ApplePhotos, v => { if (v) ShowApple(); else { S.ApplePhotos = false; PhotosApp.Save(); Reload(false); } }));
        s.Children.Add(SettingsCaption("Search")); s.Children.Add(SwitchRow("Find photos by what's in them", "Looks at each picture once, so that “dog”, “beach” or a word on a sign finds it. This happens on this Mac only, in the background. A big library takes a few hours.", S.LookInside, v => { S.LookAsked = true; S.LookInside = v; PhotosApp.Save(); Learn(); }));
        s.Children.Add(SettingsCaption("Slideshow speed")); int[] secs = [2, 4, 6, 10]; var chips = new ChoiceChips(["2 s", "4 s", "6 s", "10 s"], Math.Max(0, Array.IndexOf(secs, S.SlideSeconds))); chips.SelectionChanged += i => { S.SlideSeconds = _viewer.SlideSeconds = secs[i]; PhotosApp.Save(); }; s.Children.Add(chips); SlideRows(s);
        s.Children.Add(SettingsCaption("Default photo viewer")); s.Children.Add(Ui.Text("To open pictures with a double click: click one in Finder, press ⌘I, choose Arctolite Photos under “Open with”, then “Change All…”.", 12.5, Skin.SubText, wrap: true));
    });

    // ───────── keys ─────────

    void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.Handled || Sheets.IsOpen || Menu.IsOpen) return; bool cmd = e.KeyModifiers.HasFlag(KeyModifiers.Meta), shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift), typing = e.Source is TextBox; void Did() => e.Handled = true;
        if (e.Key == Key.F11 || e.Key == Key.F && cmd && e.KeyModifiers.HasFlag(KeyModifiers.Control)) { ToggleFullScreen(); Did(); return; } if (cmd && e.Key == Key.OemComma) { ShowSettings(); Did(); return; } if (cmd && e.Key == Key.O && !_viewer.Editor.IsOpen) { _ = OpenDialog(); Did(); return; }
        if (typing) { if (e.Key == Key.Escape && _search.IsVisible) { ToggleSearch(); Did(); } else if (e.Key is Key.Enter or Key.Down && _search.IsVisible) { _typed.Flush(); Focus(); if (_grid.Items.Count > 0) _grid.Focused = _grid.Items.Count - 1; Did(); } return; }
        if (cmd && e.Key == Key.Z && !_viewer.Editor.IsOpen && _gone.Count > 0) { _ = PutBack(); Did(); return; } if (_compare.IsOpen) { _compare.OnKey(e); return; } if (_viewer.IsOpen) { if (!_viewer.Editor.IsOpen && _viewer.Current is { } now) { if (cmd && shift && e.Key == Key.C) { CopyEdit(now); Did(); return; } if (cmd && shift && e.Key == Key.V) { _ = PasteEdit([now]); Did(); return; } if (cmd && e.Key == Key.P) { _ = PrintSheet([now]); Did(); return; } } _viewer.OnKey(e); return; }
        if (cmd)
            switch (e.Key)
            {
                case Key.F: ToggleSearch(); Did(); return; case Key.OemPlus or Key.Add: _grid.ChangeColumns(-1); Did(); return; case Key.OemMinus or Key.Subtract: _grid.ChangeColumns(1); Did(); return; case Key.D1: ShowLibrary(false); Did(); return; case Key.D2: ShowAlbums(); Did(); return; case Key.R: Reload(); Did(); return; case Key.P when Targets() is { Count: > 0 } t: _ = PrintSheet(t); Did(); return; case Key.E when shift && Targets() is { Count: > 0 } t: _ = Export(t); Did(); return; case Key.N when !shift: _ = NewAlbum([]); Did(); return; case Key.C when shift: { if (Targets() is [var one]) CopyEdit(one); else Toast("Select one photo to copy its edits."); Did(); return; } case Key.V when shift && Targets() is { Count: > 0 } t: _ = PasteEdit(t); Did(); return;
                case Key.A when _grid.IsVisible: if (_sel is null || _comparing) StartPick(false); foreach (var i in _grid.Items) _sel!.Add(i.Path); _grid.RefreshBadges(); PickText(); Did(); return; case Key.C when Targets() is { Count: > 0 } t: _ = Copy(t); Did(); return; case Key.Back or Key.Delete when Targets() is { Count: > 0 } t: _ = Trash(t); Did(); return; default: return;
            }
        if (e.Key == Key.Escape) { if (_sel is not null) EndPick(); else if (_search.IsVisible) ToggleSearch(); else if (_album is not null) ShowAlbums(); else return; Did(); return; } if (!_grid.IsVisible || _grid.Items.Count == 0 || e.Source is GlassButton && e.Key is Key.Enter or Key.Space && e.Source is GlassButton) return;
        if (!cmd && e.KeyModifiers == KeyModifiers.None && e.Key is >= Key.D1 and <= Key.D5 && Targets() is { Count: > 0 } rated) { Rate(rated, e.Key - Key.D0); Did(); return; }
        int at = _grid.Focused, cols = _grid.Columns, last = _grid.Items.Count - 1, page = Math.Max(1, (int)(_grid.Viewport.Height / (_grid.Bounds.Width / cols))) * cols; int Step(int by) => at < 0 ? last : Math.Clamp(at + by, 0, last);
        int? to = e.Key switch { Key.Left => Step(-1), Key.Right => Step(1), Key.Up => at - cols < 0 && at >= 0 ? at : Step(-cols), Key.Down => Step(cols), Key.PageUp => Step(-page), Key.PageDown => Step(page), Key.Home => 0, Key.End => last, _ => null };
        if (to is { } n) { _grid.Focused = n; if (shift && !_comparing) { if (_sel is null) StartPick(false); if (at >= 0) _sel!.Add(_grid.Items[at].Path); _sel!.Add(_grid.Items[n].Path); _anchor = n; _grid.RefreshBadges(); PickText(); } Did(); }
        else if (at >= 0 && e.Key == Key.Enter && _sel is null || at >= 0 && e.Key == Key.Space) { if (_sel is not null) Pick(at, false); else { int f = at; Clicked(f, KeyModifiers.None); } Did(); }
    }
    /// <summary>What ⌘C and ⌘⌫ are about: the chosen photos, else the one the arrow keys are on.</summary>
    List<PhotoItem> Targets() => _sel is { Count: > 0 } ? Chosen() : _grid.Focused is var f and >= 0 && _grid.IsVisible ? [_grid.Items[f]] : [];
}
