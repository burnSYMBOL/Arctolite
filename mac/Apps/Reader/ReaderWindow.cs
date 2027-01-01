namespace Arctolite.UI.Apps.Reader;

/// <summary>
/// Arctolite Reader's window: the shelf (books with their covers, progress and collections), and the reading screen
/// (tap the middle for the bars, swipe or tap the edges to turn, contents, bookmarks, search, and the "Aa" sheet for
/// theme, font, size, spacing, margins and layout). Your place in every book is remembered.
/// </summary>
public sealed partial class ReaderWindow : AppWindow
{
    public static readonly List<ReaderWindow> All = new(); internal static readonly Color Orange = Color.FromRgb(0xFF, 0x95, 0x00); static readonly SolidColorBrush AccentBrush = new(Orange);
    readonly ReaderSettings _s = ReaderApp.Settings; readonly ReaderLibrary _lib = ReaderLibrary.Shared; readonly Grid _shelfHost = new(), _readHost = new() { IsVisible = false }; readonly GlassButton _back; readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromSeconds(1) }; readonly Sight _sight;
    IBookView? _view; BookEntry? _book; Border? _bottomBar; GlassSlider? _progress; TextBlock? _status, _footer, _percent; GlassButton? _bookmarkBtn; bool _chrome = true, _dragging, _opening; long _chromeShown; string _searchText = ""; AppLook _look; string? _collection;
    readonly List<BookPlace> _from = new();

    internal bool SheetOpen => Sheets.IsOpen; public bool IsReading => _book is not null; public BookEntry? Reading => _book; internal bool Opening => _opening; internal IBookView? View => _view; internal bool ChromeShown => _chrome; internal Sight Eyes => _sight; internal bool Saving => _saveTimer.IsEnabled;
    /// <summary>Somebody can see the window (it isn't covered, minimized or hidden).</summary>
    public bool Seen => _sight.Seen;

    public ReaderWindow() : base(ReaderApp.Info, ReaderApp.Settings.Look, 1120, 820)
    {
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent]; _look = _s.Look; _sight = new Sight(this); All.Add(this); ReaderApp.Front ??= this; Activated += (_, _) => ReaderApp.Front = this;
        Body.Children.Add(_shelfHost); Body.Children.Add(_readHost); _back = IconButton(G.Back, "Library", CloseBook); _back.Margin = new Thickness(0, 0, 10, 0); _back.IsVisible = false; Leading.Children.Add(_back); ShelfActions();
        _saveTimer.Tick += (_, _) => SaveNow(); _lib.Changed += OnLibraryChanged; _sight.Changed += OnSight;
        LookChanged += () => { foreach (var b in Actions.Children.OfType<GlassButton>().Append(_back)) b.SetForeground(P.Text); if (IsReading) { if (_s.Theme == ReadTheme.Auto) _view?.Apply(_s); ColorReadingChrome(); } else if (IsLoaded) BuildShelf(); };
        Loaded += (_, _) => { if (!IsReading) BuildShelf(); if (ReaderApp.Asked is { } p) { ReaderApp.Asked = null; OpenPath(p); } };
        Closing += (_, _) => { _keepNote?.Invoke(); _aloud?.Stop(); SavePlace(); RestoreAutoLayout(); if (_book is { } b) { _syncTimer?.Stop(); _ = SyncBook(b, pull: false); } };
        Closed += (_, _) =>
        {
            All.Remove(this); if (ReaderApp.Front == this) ReaderApp.Front = All.LastOrDefault(); _lib.Changed -= OnLibraryChanged; _view?.Close(); SaveNow(); foreach (var w in All) if (!w.IsReading) w.OnLibraryChanged();
        };
        this.OnPreviewKeyDown(OnKey); DragDrop.SetAllowDrop(this, true); AddHandler(DragDrop.DragOverEvent, (_, e) => e.DragEffects = DragDropEffects.Copy);
        AddHandler(DragDrop.DropEvent, (_, e) => { var files = e.DataTransfer.TryGetFiles()?.Select(f => Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath(f)).OfType<string>().ToList(); if (files is { Count: > 0 }) { e.Handled = true; Dropped(files); } });
    }

    internal async void Dropped(IReadOnlyList<string> files)
    {
        var books = files.Where(f => ReaderLibrary.KindOf(f) is not null).ToList(); foreach (var d in files.Where(Directory.Exists)) await AddFolder(d); if (books.Count == 1) { OpenPath(books[0]); return; }
        int n = 0; foreach (var b in books) if (await _lib.AddAsync(b) is not null) n++; if (n > 0) Toast($"Added {n} books"); else if (!files.Any(Directory.Exists)) Toast(CantOpen);
    }
    const string CantOpen = "Arctolite Reader opens PDF, ePub, MOBI, AZW3, FB2, comic (CBZ, CBR, CB7, CBT), text and Markdown files.";
    public void BringForward() { if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal; Activate(); ReaderApp.Front = this; }
    void OnLibraryChanged() { if (!IsReading && IsLoaded) BuildShelf(); }
    /// <summary>Covered or minimized: nothing goes on moving that nobody sees. (Reading aloud does go on.)</summary>
    void OnSight()
    {
        if (_view is PdfBookView p) p.RunAuto(); else if (_view is ComicBookView c) { if (!Seen) c.Unseen(); } else if (_view is WebBookView w && w.AutoScrolling) { if (!Seen && !w.AutoPaused) { _autoUnseen = true; w.SetAuto(true, w.AutoSpeed, true); } else if (Seen && _autoUnseen) { _autoUnseen = false; w.SetAuto(true, w.AutoSpeed, false); } }
    }
    bool _autoUnseen;
    void Look(AppLook look) { if (look == _look) return; _look = look; SetLook(look); }
    void SaveSoon() { _saveTimer.Stop(); _saveTimer.Start(); }
    void SaveNow() { _saveTimer.Stop(); _lib.Save(); AppHost.Save(App, _s); }

    // ───────── shelf ─────────

    void ShelfActions()
    {
        Actions.Children.Clear(); GlassButton? add = null; add = AddAction(G.Add, "Add books", () => ShowMenu([new(G.Open, "Add Books…", AddBooks, Hint: "⌘O"), new(G.Folder, "Add a Folder…", () => AddFolder(), Hint: "⇧⌘O"), new("sf:folder.badge.plus", "New Collection…", () => NewCollection(null))], add)); AddAction(G.Settings, "Settings", ShowSettings);
        foreach (var b in Actions.Children.OfType<GlassButton>()) b.SetForeground(P.Text);
    }

    VirtualGrid? _shelf; string _find = ""; int _show; GlassTextBox? _finder; StackPanel? _shelfHead; static readonly string[] SortNames = ["Last read", "Title", "Author", "Newest on the shelf", "How far read"], ShowNames = ["All Books", "Reading", "Not started", "Finished"];
    static bool Done(BookEntry b) => b.Progress >= 0.995 || b.Finished is not null && b.Progress > 0.97; static string Plain(string s) => string.Concat(s.Normalize(System.Text.NormalizationForm.FormD).Where(c => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark)).ToLowerInvariant();
    /// <summary>What the shelf shows now: a collection, a kind of progress, words that were typed; in the order chosen.</summary>
    internal List<BookEntry> OnShelf()
    {
        var from = _lib.Books.Where(b => _collection is null || b.Collections.Contains(_collection)).Where(b => _show switch { 1 => b.LastOpened != default && !Done(b), 2 => b.LastOpened == default, 3 => Done(b), _ => true }); var words = Plain(_find).Split(' ', StringSplitOptions.RemoveEmptyEntries); if (words.Length > 0) from = from.Where(b => { var t = Plain($"{b.Title} {b.Author} {string.Join(' ', b.Collections)} {Path.GetFileName(b.Path)} {ReaderLibrary.KindName(b.Kind)}"); return words.All(t.Contains); });
        var by = StringComparer.CurrentCultureIgnoreCase; return (_s.Sort switch { 1 => from.OrderBy(b => b.Title, by), 2 => from.OrderBy(b => b.Author.Length == 0).ThenBy(b => b.Author, by).ThenBy(b => b.Title, by), 3 => from.OrderByDescending(b => b.Added), 4 => from.OrderByDescending(b => Done(b) ? -1 : b.Progress).ThenBy(b => b.Title, by), _ => from.OrderByDescending(b => b.LastOpened == default ? b.Added : b.LastOpened) }).ToList();
    }
    void BuildShelf()
    {
        double at = _shelf?.Offset.Y ?? 0; bool typing = _finder?.Box.IsFocused == true; _shelfHost.Children.Clear(); _shelf = null; TitleText.Text = "Library"; SetSubtitle(null); if (_collection is not null && !_lib.Collections.Contains(_collection)) _collection = null; if (_lib.Books.Count == 0) { _shelfHost.Children.Add(EmptyShelf()); return; }
        // Search, order and today's reading stay at the top; the books scroll under them.
        var box = _finder = new GlassTextBox("Search your books", _find) { Width = 230, Margin = new Thickness(0, 0, 10, 8) }; AutomationProperties.SetName(box.Box, "Search your books"); box.Box.TextChanged += (_, _) => { if (box.Text == _find) return; _find = box.Text; FillShelf(); }; box.Box.KeyDown += (_, e) => { if (e.Key == Key.Escape && _find.Length > 0) { e.Handled = true; box.Text = ""; } else if (e.Key == Key.Enter && _find.Length > 0 && OnShelf().FirstOrDefault() is { } first) { e.Handled = true; OpenBook(first); } };
        GlassButton? sort = null; sort = new GlassButton("sf:arrow.up.arrow.down", SortNames[Math.Clamp(_s.Sort, 0, 4)], glyphSize: 13) { Height = 36, Margin = new Thickness(0, 0, 10, 8) }; AutomationProperties.SetName(sort, "Order of the books"); sort.Click += () => ShowMenu(SortNames.Select((n, i) => new MenuItemSpec(_s.Sort == i ? Glyph.Check : " ", n, () => { _s.Sort = i; SaveSoon(); BuildShelf(); })).ToList(), sort, "Order"); var today = TodayButton(); today.Margin = new Thickness(0, 0, 0, 8);
        var tools = new WrapPanel { Children = { box, sort, today } };
        var row = new WrapPanel(); void Chip(string text, bool on, Action tap, Action? menu = null) { var b = new GlassButton(null, text, accent: on) { Margin = new Thickness(0, 0, 8, 8), CornerRadius = new CornerRadius(18) }; b.Click += tap; if (menu is not null) b.PointerReleased += (_, e) => { if (e.InitialPressMouseButton == MouseButton.Right) { e.Handled = true; menu(); } }; row.Children.Add(b); }
        for (int i = 0; i < ShowNames.Length; i++) { int n = i; Chip(ShowNames[i], _show == n && (n > 0 || _collection is null), () => { _show = _show == n ? 0 : n; if (n == 0) _collection = null; BuildShelf(); }); }
        foreach (var c in _lib.Collections) { var name = c; Chip(name, _collection == name, () => { _collection = _collection == name ? null : name; BuildShelf(); }, () => CollectionMenu(name)); } if (_collection is { } now) { GlassButton? more = null; more = IconButton(G.More, "More for this collection", () => CollectionMenu(now, more)); row.Children.Add(more); }
        _shelfHead = new StackPanel { Margin = new Thickness(28, 4, 28, 0), Children = { tools, row } }; var root = new DockPanel(); DockPanel.SetDock(_shelfHead, Dock.Top); root.Children.Add(_shelfHead); _shelfUnder = new Grid(); root.Children.Add(_shelfUnder); _shelfHost.Children.Add(root); FillShelf(at); if (typing) Dispatcher.UIThread.Post(() => { box.Box.Focus(); box.Box.CaretIndex = box.Text.Length; }, DispatcherPriority.Input);
    }
    Grid? _shelfUnder;
    void FillShelf(double at = 0)
    {
        if (_shelfUnder is not { } under) return; under.Children.Clear(); var books = OnShelf(); var count = Text(books.Count > 0 ? $"{books.Count} book{(books.Count == 1 ? "" : "s")}" : _find.Trim().Length > 0 ? $"No book here is called “{_find.Trim()}”." : _collection is not null && _show == 0 ? "Nothing in this collection yet. Use a book's ••• menu to put it here." : _show switch { 1 => "No book is being read at the moment.", 2 => "Every book here has been opened.", 3 => "No book has been finished yet.", _ => "0 books" }, 14, sub: true, wrap: true); count.Margin = new Thickness(0, 2, 0, 14);
        var grid = _shelf = new VirtualGrid { Header = count, Pad = new Thickness(28, 0, 28, 40) }; grid.Set(books.Count, i => BookTile(books[i]), w => w * 1.5 + 40, 150, 26); under.Children.Add(grid); if (at > 0) Dispatcher.UIThread.Post(() => grid.Offset = new Vector(0, at), DispatcherPriority.Background);
    }
    public void FindOnShelf() { if (IsReading) { ShowSearch(); return; } _finder?.Box.Focus(); _finder?.Box.SelectAll(); }

    Control EmptyShelf()
    {
        var s = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 500, Margin = new Thickness(24, 0, 24, 60) }; s.Children.Add(Ui.Icon(G.Book, 64, AccentBrush)); var h = Text("Your shelf is empty", 26, weight: FontWeight.Bold); h.HorizontalAlignment = HorizontalAlignment.Center; h.Margin = new Thickness(0, 18, 0, 8); s.Children.Add(h);
        var t = Text("Add PDFs, ePub, Kindle (MOBI, AZW3) and FB2 books, comics (CBZ, CBR), text or Markdown files, or drop them here. Books you open from Finder are added too, and each one opens where you left off.", 16, sub: true, wrap: true); t.TextAlignment = TextAlignment.Center; s.Children.Add(t);
        var row = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 22, 0, 0) }; var a = Kit.Pill(P, G.Open, "Add Books", Orange, AddBooks, filled: true); a.Margin = new Thickness(6); var f = Kit.Pill(P, G.Folder, "Add a Folder", Orange, () => AddFolder()); f.Margin = new Thickness(6); row.Children.Add(a); row.Children.Add(f); s.Children.Add(row); return s;
    }

    Control BookTile(BookEntry b)
    {
        var g = new Grid { Background = Brushes.Transparent }; g.RowDefinitions.Add(new RowDefinition(GridLength.Star)); g.RowDefinitions.Add(new RowDefinition(new GridLength(40))); g.Children.Add(Cover(b, 6)); var foot = new DockPanel { Margin = new Thickness(0, 4, 0, 0) }; GlassButton? more = null; more = IconButton(G.More, "More for " + b.Title, () => BookMenu(b, more)); more.Margin = default; DockPanel.SetDock(more, Dock.Right); foot.Children.Add(more);
        bool fresh = b.LastOpened == default, gone = !File.Exists(b.Path); var label = Text(gone ? "Missing" : fresh ? "NEW" : b.Progress >= 0.995 ? "Finished" : $"{Math.Max(1, (int)Math.Round(b.Progress * 100))}%", 13, sub: !fresh || gone, weight: FontWeight.SemiBold); if (fresh && !gone) label.Foreground = new SolidColorBrush(P.IsLight ? Color.FromRgb(0xB3, 0x5C, 0x00) : Orange); label.VerticalAlignment = VerticalAlignment.Center; foot.Children.Add(label); Grid.SetRow(foot, 1); g.Children.Add(foot);
        AutomationProperties.SetName(g, $"{b.Title}{(b.Author.Length > 0 ? ", " + b.Author : "")}, {label.Text}"); ToolTip.SetTip(g, b.Title + (b.Author.Length > 0 ? "\n" + b.Author : "")); Kit.Pressable(g, () => OpenBook(b), () => BookMenu(b, null)); return g;
    }

    /// <summary>A book's cover: its picture, or a made-up one with the title (text books, PDFs before their first page is drawn).</summary>
    Control Cover(BookEntry b, double radius)
    {
        int hash = 7; foreach (char c in b.Title) hash = unchecked(hash * 31 + c); hash = (int)((uint)hash % 360); var made = new Grid { Background = new LinearGradientBrush { StartPoint = RelativePoint.TopLeft, EndPoint = RelativePoint.BottomRight, GradientStops = { new GradientStop(HslColor.ToRgb(hash, 0.45, 0.42), 0), new GradientStop(HslColor.ToRgb((hash + 40) % 360, 0.5, 0.26), 1) } } };
        var title = Ui.Text(b.Title, 17, Brushes.White, FontWeight.Bold, wrap: true); title.FontFamily = Skin.SerifFont; title.VerticalAlignment = VerticalAlignment.Top; title.Margin = new Thickness(14, 18, 14, 0); title.MaxHeight = 140; made.Children.Add(title);
        var kind = Ui.Text(b.Author.Length > 0 ? b.Author : ReaderLibrary.KindName(b.Kind), 12, new SolidColorBrush(Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF)), FontWeight.SemiBold, wrap: true); kind.VerticalAlignment = VerticalAlignment.Bottom; kind.Margin = new Thickness(14, 0, 14, 14); kind.MaxHeight = 36; made.Children.Add(kind);
        var art = new Border { CornerRadius = new CornerRadius(radius) }; var holder = new Grid { Children = { made, art } }; if (b.Cover is { } file) Kit.SetArt(art, file, 400);
        return new Border { CornerRadius = new CornerRadius(radius), Child = new Border { CornerRadius = new CornerRadius(radius), ClipToBounds = true, Child = holder }, BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 4, Blur = 16, Color = Color.FromArgb((byte)(P.IsLight ? 0x38 : 0x80), 0, 0, 0) }) };
    }

    void BookMenu(BookEntry b, Control? anchor)
    {
        bool here = File.Exists(b.Path); var items = new List<MenuItemSpec> { here ? new(G.Book, "Read", () => OpenBook(b)) : new(G.Search, "Find the File…", () => Locate(b)) }; if (here) items.Add(new(Glyph.NewWindow, "Read in a New Window", () => ReaderApp.NewWindow().OpenBook(b)));
        items.Add(new(G.Refresh, "Start Over", () => StartOver(b), Enabled: here)); items.Add(Done(b) ? new("sf:circle", "Not Finished Yet", () => { b.Finished = null; b.Progress = Math.Min(b.Progress, 0.96); _lib.Notify(); }) : new("sf:checkmark.circle", "Mark as Finished", () => { b.Finished = DateTime.Now; b.Progress = 1; if (b.LastOpened == default) b.LastOpened = DateTime.Now; _lib.Notify(); })); items.Add(new(G.Library, "Collections…", () => ChooseCollections(b))); items.Add(new(G.Rename, "Title and Author…", () => EditBook(b))); if (here) items.Add(new("sf:square.and.arrow.up", "Share…", () => { if (!ShareMenu.Files(anchor ?? this, [b.Path])) Toast("macOS' share menu can't be shown here."); })); if (here) items.Add(new(G.Folder, "Show in Finder", () => Mac.Reveal(b.Path))); if (here && AskAI.Available) items.Add(new(Glyph.Smart, "Ask Arctolite AI about this book", () => ArctoliteApps.Open("ai", b.Path))); items.Add(new("-", "-", null)); items.Add(new(G.Delete, "Remove from Library…", () => Remove(b), Danger: true)); ShowMenu(items, anchor, b.Title);
    }
    void StartOver(BookEntry b) { var (place, progress) = (b.Place, b.Progress); b.Place = new BookPlace(); b.Progress = 0; b.PlaceModified = DateTime.UtcNow; _lib.Notify(); OpenBook(b); if (progress > 0.01) Toast("From the beginning", "Go back", () => { if (_book == b && _view is { } v) v.GoTo(place); else { b.Place = place; b.Progress = progress; _lib.Notify(); } }); }
    async void Remove(BookEntry b)
    {
        int marks = b.Highlights.Count(), pages = b.Bookmarks.Count; var goes = marks + pages == 0 ? "" : $" Your {(marks > 0 ? $"{marks} highlight{(marks == 1 ? "" : "s")}" : "")}{(marks > 0 && pages > 0 ? " and " : "")}{(pages > 0 ? $"{pages} bookmark{(pages == 1 ? "" : "s")}" : "")} in it will be deleted.";
        if (await Sheets.Confirm("Remove “" + b.Title + "”?", "The file itself stays where it is." + goes, "Remove", danger: true)) { if (All.FirstOrDefault(w => w._book == b) is { } reading) reading.CloseBook(); _lib.Remove(b); }
    }
    async void EditBook(BookEntry b)
    {
        if (await Sheets.Show<bool?>(done => { var t = new GlassTextBox("Title", b.Title, 15); var a = new GlassTextBox("Author", b.Author, 15) { Margin = new Thickness(0, 10, 0, 0) }; var no = new GlassButton(null, "Cancel"); no.Click += () => done(null); var ok = new GlassButton(null, "Save", accent: true); void Keep() { if (t.Text.Trim().Length == 0) return; b.Title = t.Text.Trim(); b.Author = a.Text.Trim(); done(true); } ok.Click += Keep; foreach (var x in new[] { t, a }) x.Box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Keep(); } }; t.Loaded += (_, _) => { t.Box.Focus(); t.Box.SelectAll(); }; return new StackPanel { Children = { SheetHost.Header("Title and author", "On the shelf only; the file isn't changed."), t, a, SheetHost.Buttons(no, ok) } }; }, 460) == true) _lib.Notify();
    }
    async void Locate(BookEntry b)
    {
        if ((await Pick.Files(this, "Find “" + b.Title + "”", "Books", false, ReaderLibrary.OpenTypes)).FirstOrDefault() is not { } f) return; if (ReaderLibrary.KindOf(f) != b.Kind) { Toast("That's another kind of file, so it can't be this book."); return; } if (_lib.Find(f) is { } other && other != b) { Toast("That file is on the shelf already."); return; } b.Path = Path.GetFullPath(f); b.Fingerprint = null; _lib.Notify(); OpenBook(b);
    }

    async void CollectionMenuRename(string name) { if (await Sheets.Prompt("Rename the collection", "Name", name) is not { } to || to.Trim().Length == 0) return; if (_collection == name) _collection = to.Trim(); _lib.RenameCollection(name, to.Trim()); }
    void CollectionMenu(string name, Control? anchor = null) => ShowMenu([new(G.Rename, "Rename…", () => CollectionMenuRename(name)), new(G.Delete, "Delete Collection…", async () => { if (await Sheets.Confirm("Delete “" + name + "”?", "Its books stay in the library.", "Delete", danger: true)) _lib.DeleteCollection(name); }, Danger: true)], anchor, name);
    async void NewCollection(BookEntry? with) { if ((await Sheets.Prompt("New collection", "Name", "", "Create"))?.Trim() is not { Length: > 0 } name) return; _lib.AddCollection(name); if (with is not null) { _lib.SetIn(with, name, true); Toast($"“{with.Title}” is in “{name}”"); } }
    async void ChooseCollections(BookEntry b)
    {
        if (_lib.Collections.Count == 0) { NewCollection(b); return; } bool make = await Sheets.Show<bool?>(done =>
        {
            var root = new StackPanel { Children = { SheetHost.Header("Collections", b.Title) } }; var list = new StackPanel(); foreach (var c in _lib.Collections.ToList()) { var name = c; var check = new GlassCheckBox(name, null, b.Collections.Contains(name)) { Margin = new Thickness(0, 0, 0, 6) }; check.Changed += on => _lib.SetIn(b, name, on); list.Children.Add(check); } var sv = Kit.Scroller(list); sv.MaxHeight = Math.Max(160, Bounds.Height - 260); root.Children.Add(sv);
            var n = new GlassButton(G.Add, "New Collection…"); n.Click += () => done(true); var ok = new GlassButton(null, "Done", accent: true); ok.Click += () => done(false); root.Children.Add(SheetHost.Buttons(n, ok)); return root;
        }, 440) == true; if (make) NewCollection(b);
    }

    public async void AddBooks()
    {
        var files = await Pick.Files(this, "Add books", "Books", true, ReaderLibrary.OpenTypes); if (files.Count == 1) { OpenPath(files[0]); return; } int n = 0; foreach (var f in files) if (await _lib.AddAsync(f) is not null) n++; if (files.Count > 0) Toast($"Added {n} book{(n == 1 ? "" : "s")}");
    }
    public async void AddFolder() { if (await Pick.Folder(this, "Add a folder of books") is { } f) await AddFolder(f); }
    async Task AddFolder(string folder)
    {
        if (!IsReading) SetSubtitle("Adding books…"); int n = await _lib.AddFolderAsync(folder); if (!IsReading) SetSubtitle(null); if (!_s.Folders.Contains(folder, StringComparer.OrdinalIgnoreCase)) { _s.Folders.Add(folder); SaveSoon(); } Toast(n == 0 ? "No new books or comics in that folder" : $"Added {n} book{(n == 1 ? "" : "s")}");
    }

    /// <summary>Adds a file to the shelf and opens it ("book.pdf#page=4": at that page).</summary>
    public async void OpenPath(string path)
    {
        var (file, page) = ReaderApp.Split(path, p => File.Exists(p) || Directory.Exists(p)); _opening = true;
        try
        {
            if (Directory.Exists(file)) { await AddFolder(file); return; } if (ReaderLibrary.KindOf(file) is null) { Toast(CantOpen); return; } if (!File.Exists(file)) { Toast("Couldn't find “" + Path.GetFileName(file) + "”."); return; }
            if (await _lib.AddAsync(file) is not { } b) { Toast("Couldn't add “" + Path.GetFileName(file) + "”."); return; } OpenBook(b, page);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn("Reader add: " + ex.GetType().Name); Toast("Couldn't open it: " + ex.Message); }
        finally { _opening = false; }
    }

    // ───────── settings ─────────

    static TextBlock Label(string text) { var t = Ui.Text(text, 13, Skin.SubText, FontWeight.SemiBold); t.Margin = new Thickness(0, 16, 0, 6); return t; }
    static TextBlock Hint(string text) { var t = Ui.Text(text, 13, Skin.SubText, wrap: true); t.Margin = new Thickness(0, 6, 0, 0); return t; }
    public void ShowSettings() => _ = SettingsSheet(_s.Look, l => { _s.Look = l; _look = l; SaveSoon(); if (IsReading) Dispatcher.UIThread.Post(() => { _look = (AppLook)(-1); Look(ReadingLook()); }); }, s =>
    {
        s.Children.Add(Label("Page colours")); var theme = new ChoiceChips(ThemeNames, Math.Max(0, Array.IndexOf(ThemeOrder, _s.Theme))); theme.SelectionChanged += i => { _s.Theme = ThemeOrder[i]; if (IsReading) ApplyReading(); SaveSoon(); }; s.Children.Add(theme); s.Children.Add(Hint("Font, size, spacing, margins and layout are in “Aa” while reading. Scanned PDFs without a text layer can't be searched."));
        VoiceOptions(s); SyncSettings(s); if (_s.Folders.Count == 0) return; s.Children.Add(Label("Folders added"));
        foreach (var f in _s.Folders.ToList())
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6) }; var scan = new GlassButton(G.Refresh, null) { Width = 36 }; AutomationProperties.SetName(scan, "Look for new books in " + f); scan.Click += async () => { int n = await _lib.AddFolderAsync(f); Toast(n == 0 ? "No new books" : $"Added {n} book{(n == 1 ? "" : "s")}"); };
            var drop = new GlassButton(G.Close, null) { Width = 36, Margin = new Thickness(6, 0, 0, 0) }; AutomationProperties.SetName(drop, "Forget the folder " + f); drop.Click += () => { _s.Folders.Remove(f); SaveSoon(); row.IsVisible = false; }; var both = new StackPanel { Orientation = Orientation.Horizontal, Children = { scan, drop } }; DockPanel.SetDock(both, Dock.Right); row.Children.Add(both); row.Children.Add(Ui.Text(f, 14, wrap: true)); s.Children.Add(row);
        }
    });
}
