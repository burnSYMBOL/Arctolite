using Avalonia.VisualTree;
namespace Arctolite.UI.Apps.Reader;

/// <summary>The reading screen: opening a book, the bars over it, bookmarks, contents, search and the keyboard.</summary>
public sealed partial class ReaderWindow
{
    internal async void OpenBook(BookEntry b, int? page = null)
    {
        if (!File.Exists(b.Path)) { Toast("“" + b.Title + "” has been moved or deleted.", "Find it…", () => Locate(b)); return; }
        if (All.FirstOrDefault(w => w != this && w._book == b) is { } other) { other.BringForward(); other.GoToPdfPage(page); return; } if (_book == b && _view is not null) { GoToPdfPage(page); return; } if (IsReading) CloseBook();
        _book = b; bool first = b.LastOpened == default; b.LastOpened = DateTime.Now; _lib.Save(); _endAt = -10000; EnterReading();
        IBookView view = b.Kind switch { BookKind.Pdf => new PdfBookView(this), BookKind.Comic => new ComicBookView(this), _ => new WebBookView(this) }; _view = view; var loading = Text("Opening…", 16, sub: true); loading.HorizontalAlignment = HorizontalAlignment.Center; loading.VerticalAlignment = VerticalAlignment.Center; loading.IsHitTestVisible = false; _readHost.Children.Insert(0, view.Element); _readHost.Children.Insert(1, loading);
        view.Moved += () => { if (_view == view) OnMoved(); }; view.CenterTapped += () => { if (_view == view) ToggleChrome(); }; view.Failed += m => { if (_view == view) Toast(m); }; WireAnnotations(view);
        if (view is WebBookView web) { web.ZoomRequested += ScaleText; web.MenuWanted += p => PageMenu(view, p); web.Jumped += Jumped; web.OverChanged += () => { if (_view == view && web.Over == "picture") ShowChrome(false); }; } if (view is PdfBookView pv) { pv.ZoomChanged += SaveSoon; pv.Scrolled += Scrolled; pv.MenuWanted += p => PageMenu(view, p); pv.Jumped += Jumped; pv.FieldsChanged += SaveSoon; pv.FormFound += () => { if (_view == view && !b.FormTold) { b.FormTold = true; SaveSoon(); Toast("This PDF is a form: click a field to fill it in. The file isn't changed; save a copy from the ••• menu."); } }; }
        _openedAt = Environment.TickCount64;
        try
        {
            if (SyncFolder is not null) await SyncBook(b, pull: true, timeoutMs: 2500); if (_view != view) return; if (view is PdfBookView pdf) await OpenPdf(pdf, b); else await view.OpenAsync(b, _s); _openedAt = Environment.TickCount64; if (_view != view) return; _readAt = Environment.TickCount64;
            _readHost.Children.Remove(loading); GoToPdfPage(page); OnMoved(); ShowChrome(true); GuidedHintOnce(); Dispatcher.UIThread.Post(() => { if (_view == view && !Sheets.IsOpen) TakeKeys(); }, DispatcherPriority.Input); Know(b);
        }
        catch (OperationCanceledException) { if (_view == view) CloseBook(); }
        catch (MobiUnsupportedException ex) { if (_view == view) CloseBook(); await Sheets.Confirm(ex.Drm ? "This book is copy-protected" : "This Kindle format can't be opened", ex.Message); }
        catch (Exception ex) { Log.Warn("Reader open (" + b.Kind + "): " + ex.GetType().Name); if (_view == view) CloseBook(); if (first) b.LastOpened = default; Toast("Couldn't open “" + b.Title + "”. " + (ex is InvalidDataException or IOException or InvalidOperationException ? ex.Message : "It may be damaged.")); }
    }
    /// <summary>The book's fingerprint, worked out in the background once: a file that's moved or renamed later is recognised by it.</summary>
    async void Know(BookEntry b) { if (b.Fingerprint is not null) return; var path = b.Path; try { var f = await Task.Run(() => ReaderSync.Fingerprint(path)); if (b.Path == path) { b.Fingerprint = f; SaveSoon(); } } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
    void TakeKeys() { if (_view is WebBookView w) w.TakeKeys(); else if (_view is PdfBookView p) p.Face.Focus(); else if (_view is ComicBookView c) c.Face.Focus(); }
    void GoToPdfPage(int? page) { if (page is int p && _view is PdfBookView { PageCount: > 0 } pdf) pdf.GoToPage(Math.Clamp(p - 1, 0, pdf.PageCount - 1)); }

    async Task OpenPdf(PdfBookView pdf, BookEntry b)
    {
        for (string? password = null; ;) { try { await pdf.OpenAsync(b, _s, password); return; } catch (UnauthorizedAccessException) { password = await AskPassword(password is null ? "This PDF is protected" : "That password didn't work") ?? throw new OperationCanceledException(); } }
    }
    Task<string?> AskPassword(string title) => Sheets.Show<string?>(done =>
    {
        var s = new StackPanel { Children = { SheetHost.Header(title, "Enter the PDF's password to open it. It isn't kept.") } }; var box = new GlassTextBox("Password", "", 16); box.Box.PasswordChar = '•'; box.Box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; done(box.Text); } }; s.Children.Add(box); var no = new GlassButton(null, "Cancel"); no.Click += () => done(null); var ok = new GlassButton(null, "Open", accent: true); ok.Click += () => done(box.Text); s.Children.Add(SheetHost.Buttons(no, ok)); box.Loaded += (_, _) => box.Box.Focus(); return s;
    }, 440);

    /// <summary>The page fills the window; the top bar and a bottom bar with the progress slider float over it, so showing and hiding them never lays the book out again.</summary>
    void EnterReading()
    {
        foreach (var c in _shelfHost.GetVisualDescendants().OfType<Control>()) if (ToolTip.GetIsOpen(c)) ToolTip.SetIsOpen(c, false); // (a book opened with the keyboard while the pointer rests on another)
        Toasts.Hide(true); _shelfHost.IsVisible = false; _readHost.IsVisible = true; _readHost.Children.Clear(); _from.Clear(); _hits.Clear(); _hit = -1; Grid.SetRow(Body, 0); Grid.SetRowSpan(Body, 2); TopBar.ZIndex = 5; foreach (var l in new Control[] { Menu, Sheets, Toasts }) l.ZIndex = 6; Look(ReadingLook()); TitleText.Text = _book!.Title; TitleText.FontSize = Skin.Fs(17); TitleText.TextTrimming = TextTrimming.CharacterEllipsis; Title = _book.Title; SetSubtitle(_book.Author.Length > 0 ? _book.Author : null); _back.IsVisible = true; ReadingActions(); BuildTintLayers();
        _progress = new GlassSlider(0, 1, 0, 0) { Margin = new Thickness(-14, 0) }; AutomationProperties.SetName(_progress, "Position in book"); Touch.SetDrags(_progress, true); BookPlace? before = null; _progress.ValueChanged += v => { if (!_dragging) before = _view?.Place; _dragging = true; if (_percent is not null) _percent.Text = $"{(int)Math.Round(v * 100)}%"; if (_status is not null && PageAt(v) is { } at) _status.Text = at; };
        _progress.Committed += v => { _dragging = false; if (before is { } p) Remember(p); _view?.GoToProgress(v); }; _progress.PointerCaptureLost += (_, _) => Dispatcher.UIThread.Post(() => { if (_dragging && _progress is { IsDragging: false }) { _dragging = false; OnMoved(); } });
        _status = Text("", 13, sub: true); _percent = Text("", 13, sub: true); _percent.HorizontalAlignment = HorizontalAlignment.Right; _bottomBar = new Border { Child = new StackPanel { Children = { _progress, new Grid { Children = { _status, _percent } } } }, VerticalAlignment = VerticalAlignment.Bottom, Padding = new Thickness(28, 4, 28, 12) }; _readHost.Children.Add(_bottomBar);
        _footer = Text("", 12, sub: true); _footer.HorizontalAlignment = HorizontalAlignment.Center; _footer.VerticalAlignment = VerticalAlignment.Bottom; _footer.Margin = new Thickness(0, 0, 0, 12); _footer.Padding = new Thickness(8, 2); _footer.IsHitTestVisible = false; _footer.Opacity = 0; _readHost.Children.Add(_footer); _selBar = BuildSelectionBar(); _readHost.Children.Add(_selBar); ColorReadingChrome();
    }
    string? PageAt(double v) => _view switch { PdfBookView p => $"Page {(int)Math.Round(v * Math.Max(0, p.PageCount - 1)) + 1} of {p.PageCount}", ComicBookView c => $"Page {(int)Math.Round(v * Math.Max(0, c.PageCount - 1)) + 1} of {c.PageCount}", _ => null };

    static AppLook LookFor(ReadTheme t) => t switch { ReadTheme.Dark => AppLook.Dark, ReadTheme.Oled => AppLook.Oled, _ => AppLook.Light };
    static readonly ReadTheme[] ThemeOrder = [ReadTheme.Auto, ReadTheme.Light, ReadTheme.Sepia, ReadTheme.Dark, ReadTheme.Oled]; static readonly string[] ThemeNames = ["Match app", "Light", "Sepia", "Dark", "OLED"];
    AppLook ReadingLook() => _s.Theme == ReadTheme.Auto ? _s.Look : LookFor(_s.Theme);
    void ColorReadingChrome()
    {
        if (_book is null) return; var bg = WebBookView.PageBackground(_s.PageTheme); var fg = new SolidColorBrush(WebBookView.PageForeground(_s.PageTheme)); var bar = new SolidColorBrush(Color.FromArgb(0xEC, bg.R, bg.G, bg.B)); TopBar.Background = bar; Background = new SolidColorBrush(bg); TitleText.Foreground = fg; if (_bottomBar is not null) _bottomBar.Background = bar; if (_footer is not null) _footer.Background = bar;
        var sub = new SolidColorBrush(Color.FromArgb(0xB8, fg.Color.R, fg.Color.G, fg.Color.B)); foreach (var t in new[] { Subtitle, _status, _percent, _footer }) if (t is not null) t.Foreground = sub; foreach (var b in Actions.Children.OfType<GlassButton>().Append(_back)) if (b != _guidedBtn) b.SetForeground(fg); StyleGuidedPill(); UpdateBookmarkButton(); foreach (var f in new[] { _selBar, _autoBar, _aloudBar }) ColorFloating(f);
    }
    /// <summary>The bars that float over the page (selection, auto-scroll, reading aloud): light on light pages, dark on dark ones.</summary>
    void ColorFloating(Border? bar)
    {
        if (bar is null) return; var bg = WebBookView.PageBackground(_s.PageTheme); bool light = bg.R + bg.G + bg.B > 380; bar.Background = new SolidColorBrush(light ? Color.FromRgb(0xF2, 0xF2, 0xF5) : Color.FromRgb(0x2C, 0x2C, 0x2E)); bar.BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 0x80, 0x80, 0x80)); bar.BorderThickness = new Thickness(1); var fg = new SolidColorBrush(light ? Color.FromRgb(0x1C, 0x1C, 0x1E) : Color.FromRgb(0xF2, 0xF2, 0xF5)); if (bar.Child is Panel p) foreach (var c in p.Children) if (c is GlassButton b) b.SetForeground(fg); else if (c is TextBlock t) t.Foreground = fg;
    }
    static Border Floating(Panel row, double bottom) => new() { Child = row, CornerRadius = new CornerRadius(26), Padding = new Thickness(10, 6), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(12, 0, 12, bottom), IsVisible = false, ZIndex = 4, BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 3, Blur = 22, Color = Color.FromArgb(0x59, 0, 0, 0) }) };

    void ReadingActions()
    {
        Actions.Children.Clear(); bool comic = _book?.Kind == BookKind.Comic; AddAction(G.List, "Contents, bookmarks and highlights (⌘T)", ShowContents); if (!comic) AddAction(G.Search, "Search in book (⌘F)", ShowSearch); _bookmarkBtn = AddAction(G.Bookmark, "Bookmark this page (⌘D)", ToggleBookmark);
        if (comic)
        {
            _guidedBtn = new GlassButton(GuidedGlyph, "Guided view", glyphSize: 15) { Height = 36, MinHeight = 36, CornerRadius = new CornerRadius(18), Padding = new Thickness(13, 0, 15, 0), Margin = new Thickness(6, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center }; AutomationProperties.SetName(_guidedBtn, "Guided view, panel by panel (G)"); ToolTip.SetTip(_guidedBtn, "Guided view: the camera moves panel to panel (G)"); _guidedBtn.Click += ToggleGuided; Actions.Children.Add(_guidedBtn); GlassButton? fit = null; fit = AddAction(G.ZoomIn, "Zoom and fit", () => ComicFitMenu(fit));
        }
        else AddAction("sf:speaker.wave.2", "Read aloud (⌥⌘S)", ReadAloudNow);
        AddAction(G.FontSize, "Appearance (⌥⌘T)", ShowAppearance); GlassButton? more = null; more = AddAction(G.More, "More", () => PageMenu(_view!, null, more));
    }

    public void CloseBook()
    {
        if (!IsReading) return; CountReading(true); Read_.Save(); _aloud?.Stop(); SavePlace(); if (_book is { } closing) { _syncTimer?.Stop(); _ = SyncBook(closing, pull: false); } RestoreAutoLayout(); _view?.Close(); _view = null; _book = null; _bottomBar = _selBar = _autoBar = _aloudBar = _dim = _warm = null; _progress = _autoSlider = null; _status = _footer = _percent = _autoLabel = _aloudLabel = null; _bookmarkBtn = _guidedBtn = _autoPause = _aloudPause = null; _aloud = null; _dragging = _autoUnseen = false; _searchText = "";
        _readHost.Children.Clear(); _readHost.IsVisible = false; _shelfHost.IsVisible = true; Grid.SetRow(Body, 1); Grid.SetRowSpan(Body, 1); TopBar.ZIndex = 0; TopBar.Background = Brushes.Transparent; Anim.Set(TopBar, OpacityProperty, 1); TopBar.IsHitTestVisible = true; _chrome = true; TitleText.FontSize = Skin.Fs(22); Title = App.Name; _back.IsVisible = false; _look = (AppLook)(-1); ShelfActions(); Look(_s.Look); BuildShelf(); Focus();
    }
    BookPlace ReadAt => _view is WebBookView w ? w.ReadingPlace : _view!.Place;
    void SavePlace() { if (_book is null || _view is null || !_settled) return; _book.Place = ReadAt; _book.Progress = _view.Progress; _lib.Save(); }
    /// <summary>The view has shown its place at least once (a book closed while it's still opening keeps the old one).</summary>
    bool _settled => _readHost.Children.Count > 0 && _view is { Status.Length: > 0 } and not WebBookView { Ready: false } and not PdfBookView { PageCount: 0 } and not ComicBookView { PageCount: 0 };

    void OnMoved()
    {
        if (_book is null || _view is null || !_settled) return; CountReading(); var before = _book.Place; _book.Place = ReadAt; _book.Progress = _view.Progress; PlaceMoved(before, _book.Place); if (!_dragging) { if (_status is not null) _status.Text = _view.Status; if (_percent is not null) _percent.Text = $"{(int)Math.Round(_view.Progress * 100)}%"; if (_progress is not null) _progress.Value = _view.Progress; }
        if (_footer is not null) _footer.Text = _view is WebBookView ? $"{(int)Math.Round(_view.Progress * 100)}%" : _view.Status; UpdateBookmarkButton(); if (_chrome && !_dragging && Environment.TickCount64 - _chromeShown > 1500 && !Sheets.IsOpen && !Menu.IsOpen && !Hovered) ShowChrome(false); SaveSoon();
    }
    bool Hovered => TopBar.IsPointerOver || _bottomBar is { IsPointerOver: true };
    /// <summary>The PDF column scrolled a little (the page may be the same): the place is saved, the bars go.</summary>
    void Scrolled() { if (_book is null || _view is null) return; if (Environment.TickCount64 - _readAt > 5000) CountReading(); _book.Place = _view.Place; SaveSoon(); if (_chrome && Environment.TickCount64 - _chromeShown > 1500 && !Hovered && !Sheets.IsOpen && !Menu.IsOpen) ShowChrome(false); }
    public void EndOfBook() { if (_book is { } b && Environment.TickCount64 - _endAt > 4000) { _endAt = Environment.TickCount64; if (b.Kind == BookKind.Comic) OfferNext(b); else Toast("You've reached the end of “" + b.Title + "”."); } } long _endAt = -10000;
    /// <summary>After a comic's last page: the next one of its series, or of its folder.</summary>
    async void OfferNext(BookEntry b)
    {
        var next = await NextOf(b); if (_book != b) return; if (next is not { } n) { Toast("You've reached the end of “" + b.Title + "”."); return; } Toast($"The end. Next {(n.Series ? "in the series" : "in this folder")}: “{Path.GetFileNameWithoutExtension(n.Path)}”", "Read it", () => { if (_book == b) OpenPath(n.Path); });
    }
    Task<(string Path, bool Series)?> NextOf(BookEntry b) { var shelf = _lib.Books.Where(o => o != b && o.Kind == BookKind.Comic).Select(o => o.Path).ToList(); return Task.Run(() => NextComic.After(b.Path, shelf)); }
    async void NextBook() { if (_book is not { } b) return; if (await NextOf(b) is not { } n) Toast("There's no next one in the series or the folder."); else if (_book == b) OpenPath(n.Path); }
    void ToggleChrome() => ShowChrome(!_chrome);
    /// <summary>The floating bars keep out of the way of the progress bar and of messages (which show 60 – 106 points up).</summary>
    void PlaceBars() { foreach (var b in new[] { _autoBar, _aloudBar }) if (b is not null) b.Margin = new Thickness(12, 0, 12, _chrome ? 114 : 5); }
    internal void ShowChrome(bool on)
    {
        _chrome = on; PlaceBars(); if (on) _chromeShown = Environment.TickCount64; Anim.Fade(TopBar, on ? 1 : 0, 180); TopBar.IsHitTestVisible = on; if (_bottomBar is not null) { Anim.Fade(_bottomBar, on ? 1 : 0, 180); _bottomBar.IsHitTestVisible = on; } if (_footer is not null) Anim.Fade(_footer, on ? 0 : 1, 180); if (!on && FocusManager?.GetFocusedElement() is GlassButton or GlassSlider) TakeKeys(); // (or Space would press a button nobody sees)
    }

    // ───────── links ─────────

    /// <summary>A link in the book to a web page or an address: it opens in the browser after a click, never by itself.</summary>
    public async void OpenOutside(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https" or "mailto")) return; var shown = u.AbsoluteUri.Length > 300 ? u.AbsoluteUri[..300] + "…" : u.AbsoluteUri; if (await Sheets.Confirm(u.Scheme == "mailto" ? "Write an email?" : "Open this link?", shown, "Open")) if (OpenStandIn is { } see) see(url); else Mac.OpenUrl(url);
    }
    internal static Action<string>? OpenStandIn { get; set; }
    void Remember(BookPlace p) { _from.Add(p); if (_from.Count > 50) _from.RemoveAt(0); }
    void Jumped(BookPlace from) { Remember(from); Toast("Followed a link", "Go back", GoBack); }
    public void GoBack() { if (_view is null || _from.Count == 0) return; var p = _from[^1]; _from.RemoveAt(_from.Count - 1); _view.GoTo(p); }

    // ───────── bookmarks ─────────

    BookPlace? BookmarkHere() { if (_book is null || _view is null) return null; var here = _view.Place; return _book.Kind is BookKind.Pdf or BookKind.Comic ? _book.Bookmarks.FirstOrDefault(m => m.Page == here.Page) : _book.Bookmarks.FirstOrDefault(m => m.Chapter == here.Chapter && Math.Abs(m.Fraction - here.Fraction) < 0.02); }
    void UpdateBookmarkButton() { if (_bookmarkBtn is null) return; bool on = BookmarkHere() is not null; _bookmarkBtn.SetRest(on ? new SolidColorBrush(Color.FromArgb(0x70, Orange.R, Orange.G, Orange.B)) : Brushes.Transparent); AutomationProperties.SetName(_bookmarkBtn, on ? "Remove bookmark (⌘D)" : "Bookmark this page (⌘D)"); }
    public void ToggleBookmark()
    {
        if (_book is not { } book || _view is null || !_settled) return; if (BookmarkHere() is { } m) { book.Bookmarks.Remove(m); Toast("Bookmark removed", "Undo", () => { book.Bookmarks.Add(m); UpdateBookmarkButton(); SaveSoon(); }); } else { var p = _view.Place; p.Label = _view.Status; p.Created = DateTime.Now; book.Bookmarks.Add(p); Toast("Bookmarked"); } UpdateBookmarkButton(); SaveSoon();
    }

    // ───────── contents ─────────

    public async void ShowContents()
    {
        if (_view is not { } view || _book is not { } book || Sheets.IsOpen) return; if (view is PdfBookView waiting) await waiting.WhenTextReady(); if (_view != view || Sheets.IsOpen) return;
        await Sheets.Show<bool?>(done =>
        {
            var body = new Grid(); var tabs = new List<(string Name, Func<Control> Build)>(); if (view.Contents.Count > 0 || view is WebBookView) tabs.Add(("Contents", () => TocList(view, done))); if (view is PdfBookView pdf) tabs.Add(("Pages", () => PageGrid(pdf.PageCount, pdf.Place.Page, pdf.Thumbnail, pdf.GoToPage, done))); if (view is ComicBookView cb) tabs.Add(("Pages", () => PageGrid(cb.PageCount, cb.Place.Page, cb.Thumbnail, cb.GoToPage, done)));
            tabs.Add(($"Bookmarks ({book.Bookmarks.Count})", () => BookmarkList(book, view, done))); if (view is IAnnotatable) tabs.Add(($"Highlights ({book.Highlights.Count()})", () => HighlightList(book, view, done))); int tab = view is WebBookView && view.Contents.Count == 0 && book.Bookmarks.Count > 0 ? 1 : 0; void Fill() { body.Children.Clear(); body.Children.Add(tabs[tab].Build()); }
            var seg = Kit.Segmented(P, tabs.Select(t => t.Name).ToList(), tab, i => { tab = i; Fill(); }); seg.Margin = new Thickness(0, 0, 0, 12); Fill(); var close = new GlassButton(null, "Done", accent: true); close.Click += () => done(null);
            var root = new DockPanel { Height = Math.Max(240, Bounds.Height - 150) }; foreach (var top in new Control[] { SheetHost.Header(book.Title, book.Author.Length > 0 ? book.Author : null), seg }) { DockPanel.SetDock(top, Dock.Top); root.Children.Add(top); } var end = SheetHost.Buttons(close); DockPanel.SetDock(end, Dock.Bottom); root.Children.Add(end); root.Children.Add(body); return root;
        }, 620);
    }
    Control TocList(IBookView view, Action<bool?> done)
    {
        if (view.Contents.Count == 0) return Ui.Text("This book has no table of contents.", 15, Skin.SubText, wrap: true); bool pdf = view is PdfBookView; int chapter = view.Place.Chapter, page = view.Place.Page, at = -1; for (int i = 0; i < view.Contents.Count; i++) { var p = view.Contents[i].Place; if (pdf ? p.Page <= page : p.Chapter == chapter && (at < 0 || view.Contents[at].Place.Chapter != chapter)) at = i; }
        var accent = new SolidColorBrush(P.IsLight ? Color.FromRgb(0xB3, 0x5C, 0x00) : Orange); var grid = new VirtualGrid { Pad = new Thickness(0, 0, 6, 10) }; grid.Set(view.Contents.Count, i =>
        {
            var c = view.Contents[i]; var t = Ui.Text(c.Title, c.Depth == 0 ? 15 : 14, i == at ? accent : Skin.Text, c.Depth == 0 ? FontWeight.SemiBold : FontWeight.Normal); t.TextTrimming = TextTrimming.CharacterEllipsis; t.VerticalAlignment = VerticalAlignment.Center; var line = new DockPanel(); if (pdf) { var n = Ui.Text((c.Place.Page + 1).ToString(), 13, Skin.SubText); n.VerticalAlignment = VerticalAlignment.Center; n.Margin = new Thickness(12, 0, 0, 0); DockPanel.SetDock(n, Dock.Right); line.Children.Add(n); } line.Children.Add(t);
            var row = new Border { Child = line, Padding = new Thickness(12 + Math.Min(4, c.Depth) * 20, 0, 12, 0), CornerRadius = new CornerRadius(8), Background = Brushes.Transparent }; AutomationProperties.SetName(row, c.Title); ToolTip.SetTip(row, c.Title); Kit.Pressable(row, () => { done(true); Remember(view.Place); if (view is WebBookView web) web.GoToLink(c); else if (view is PdfBookView p) p.GoToLink(c); else view.GoTo(c.Place); }, pressed: Skin.Hover); return row;
        }, _ => 40); if (at > 4) grid.Loaded += (_, _) => Dispatcher.UIThread.Post(() => grid.ScrollToItem(at), DispatcherPriority.Background); return grid;
    }
    Control BookmarkList(BookEntry book, IBookView view, Action<bool?> done)
    {
        if (book.Bookmarks.Count == 0) return Ui.Text("No bookmarks yet. Click the bookmark button at the top (or press ⌘D) to mark a page.", 15, Skin.SubText, wrap: true); var list = new StackPanel();
        foreach (var m in book.Bookmarks.OrderBy(m => m.Chapter).ThenBy(m => m.Page).ThenBy(m => m.Fraction).ToList())
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 6, 4) }; var del = new GlassButton(G.Delete, null, danger: true) { Width = 36, VerticalAlignment = VerticalAlignment.Center }; AutomationProperties.SetName(del, "Delete bookmark"); del.Click += () => { book.Bookmarks.Remove(m); SaveSoon(); UpdateBookmarkButton(); row.IsVisible = false; Toast("Bookmark removed", "Undo", () => { book.Bookmarks.Add(m); SaveSoon(); UpdateBookmarkButton(); row.IsVisible = true; }); }; DockPanel.SetDock(del, Dock.Right); row.Children.Add(del);
            var text = new StackPanel { Children = { Ui.Text(m.Label.Length > 0 ? m.Label : book.Kind is BookKind.Pdf or BookKind.Comic ? $"Page {m.Page + 1}" : "Bookmark", 15, Skin.Text, FontWeight.SemiBold, wrap: true), Ui.Text(m.Created.ToString("d MMM yyyy, HH:mm"), 13, Skin.SubText) } }; var tap = new Border { Child = text, Background = Brushes.Transparent, Padding = new Thickness(10, 6), CornerRadius = new CornerRadius(10) }; Kit.Pressable(tap, () => { done(true); Remember(view.Place); view.GoTo(m); }, pressed: Skin.Hover); row.Children.Add(tap); list.Children.Add(row);
        }
        return Kit.Scroller(list);
    }
    /// <summary>A PDF's or comic's pages as thumbnails; only those on screen are drawn.</summary>
    Control PageGrid(int count, int current, Func<int, Task<Bitmap?>> thumb, Action<int> go, Action<bool?> done)
    {
        var grid = new VirtualGrid { Pad = new Thickness(0, 0, 6, 10) }; grid.Set(count, i =>
        {
            var img = new Image { Stretch = Stretch.Uniform }; var frame = new Border { Background = Brushes.White, BorderBrush = i == current ? AccentBrush : Skin.GlassStroke, BorderThickness = new Thickness(i == current ? 3 : 1), Margin = new Thickness(4), Child = img, HorizontalAlignment = HorizontalAlignment.Center }; var n = Ui.Text((i + 1).ToString(), 13, Skin.SubText, FontWeight.SemiBold); n.HorizontalAlignment = HorizontalAlignment.Center; Grid.SetRow(n, 1);
            var cell = new Grid { Background = Brushes.Transparent, RowDefinitions = { new RowDefinition(GridLength.Star), new RowDefinition(new GridLength(24)) }, Children = { frame, n } }; AutomationProperties.SetName(cell, "Page " + (i + 1)); Kit.Pressable(cell, () => { done(true); if (_view is { } v) Remember(v.Place); go(i); }); Show(); return cell; async void Show() { await Task.Delay(40); if (cell.Parent is null) return; var b = await thumb(i); if (b is not null) { if (cell.Parent is null) b.Dispose(); else img.Source = b; } }
        }, w => w * 1.35 + 24, 110, 8); grid.Loaded += (_, _) => Dispatcher.UIThread.Post(() => grid.ScrollToItem(current), DispatcherPriority.Background); return grid;
    }

    // ───────── search ─────────

    List<BookHit> _hits = new(); int _hit = -1;
    public async void ShowSearch()
    {
        if (_view is not { } view || _book is null || Sheets.IsOpen) return; if (view is ComicBookView) { Toast("Comics are pictures, so there's no text to search."); return; } using var closed = new CancellationTokenSource();
        await Sheets.Show<bool?>(done =>
        {
            var box = new GlassTextBox("Words or a phrase", _searchText, 16); var status = Ui.Text("", 13, Skin.SubText, wrap: true); status.Margin = new Thickness(4, 10, 0, 6); var host = new Grid(); var tip = new Border(); CancellationTokenSource? now = null;
            async void Run()
            {
                var q = box.Text.Trim(); _searchText = box.Text; now?.Cancel(); host.Children.Clear(); if (q.Length < 2) { status.Text = "Type at least two letters."; return; } var mine = now = CancellationTokenSource.CreateLinkedTokenSource(closed.Token); status.Text = "Searching…"; List<BookHit> hits; if (view.Search(q, mine.Token) is not { } search) { status.Text = "This PDF's text can't be read (it may be damaged or protected), so it can't be searched."; return; }
                try { hits = await search; } catch (OperationCanceledException) { return; } catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException) { if (!mine.IsCancellationRequested) status.Text = "Search failed: " + ex.Message; return; } if (mine.IsCancellationRequested || _view != view) return;
                _hits = hits; _hit = -1; status.Text = hits.Count > 0 ? hits.Count >= 300 ? "300+ results" : $"{hits.Count} result{(hits.Count == 1 ? "" : "s")}" : view is PdfBookView { LooksScanned: true } ? "This PDF looks like scanned pictures with no text to search yet." : $"No results for “{q}”."; if (view is PdfBookView { SearchMissedScans: true } scan) Scanned(scan); else tip.Child = null; if (hits.Count == 0) return;
                var grid = new VirtualGrid { Pad = new Thickness(0, 0, 6, 10) }; grid.Set(hits.Count, i => { var h = hits[i]; var words = Ui.Text(h.Snippet, 14, Skin.Text, wrap: true); words.MaxLines = 2; words.TextTrimming = TextTrimming.CharacterEllipsis; var row = new Border { Child = new StackPanel { Children = { Ui.Text(h.Where, 12, Skin.SubText, FontWeight.SemiBold), words } }, Padding = new Thickness(10, 7), CornerRadius = new CornerRadius(10), Background = Brushes.Transparent }; AutomationProperties.SetName(row, h.Where + ": " + h.Snippet); Kit.Pressable(row, () => { done(true); Remember(view.Place); _hit = i; view.GoToHit(h); }, pressed: Skin.Hover); return row; }, _ => 70); host.Children.Add(grid);
            }
            // Pages that are only pictures: read on request, then the search goes on by itself.
            void Scanned(PdfBookView scan)
            {
                if (tip.Child is not null) return; var read = new GlassButton("sf:text.viewfinder", "Read the scanned pages") { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 8) }; ToolTip.SetTip(read, "Finds the words in the pictures of the pages, on this Mac"); tip.Child = read; bool going = false;
                read.Click += async () => { if (going) return; going = true; try { var pages = await scan.UnreadScans(closed.Token); read.Text = $"Reading page 1 of {pages.Count}…"; await scan.ReadScans(pages, n => read.Text = n < pages.Count ? $"Reading page {n + 1} of {pages.Count}…" : "Done", closed.Token); tip.Child = null; box.Box.Focus(); Run(); } catch (OperationCanceledException) { } };
            }
            var wait = new Debouncer(TimeSpan.FromMilliseconds(350)); box.Box.TextChanged += (_, _) => { if (box.Text != _searchText) wait.Run(Run); }; box.Box.KeyDown += (_, e) => { if (e.Key != Key.Enter) return; e.Handled = true; if (host.Children.Count > 0 && box.Text == _searchText && _hits.Count > 0) { done(true); Remember(view.Place); _hit = 0; view.GoToHit(_hits[0]); return; } wait.Cancel(); Run(); }; box.Loaded += (_, _) => { box.Box.Focus(); box.Box.SelectAll(); if (box.Text.Trim().Length >= 2) Run(); };
            var close = new GlassButton(null, "Done", accent: true); close.Click += () => done(null); var root = new DockPanel { Height = Math.Max(240, Bounds.Height - 150) }; foreach (var top in new Control[] { SheetHost.Header("Search", "⌘G goes to the next result afterwards."), box, status, tip }) { DockPanel.SetDock(top, Dock.Top); root.Children.Add(top); } var end = SheetHost.Buttons(close); DockPanel.SetDock(end, Dock.Bottom); root.Children.Add(end); root.Children.Add(host); return root;
        }, 640); closed.Cancel(); if (_view == view) TakeKeys();
    }
    public void NextHit(int dir) { if (_view is null) return; if (_hits.Count == 0) { ShowSearch(); return; } _hit = (_hit + dir + _hits.Count) % _hits.Count; if (_hit < 0) _hit = 0; _view.GoToHit(_hits[_hit]); Toast($"{_hit + 1} of {_hits.Count}{(_hits.Count >= 300 ? "+" : "")}"); }

    public async void AskPage()
    {
        if (_view is null || Sheets.IsOpen) return; int count = _view is PdfBookView p ? p.PageCount : _view is ComicBookView c ? c.PageCount : 0; var view = _view; var now = count > 0 ? (_view.Place.Page + 1).ToString() : ((int)Math.Round(_view.Progress * 100)).ToString(); if ((await Sheets.Prompt(count > 0 ? "Go to page" : "Go to", count > 0 ? $"1 – {count}" : "Percent of the book, 0 – 100", now, "Go"))?.Trim().TrimEnd('%') is not { Length: > 0 } text || _view != view) return;
        if (!double.TryParse(text, out double n)) { Toast("That isn't a number."); return; } Remember(view.Place); if (count == 0) view.GoToProgress(Math.Clamp(n / 100, 0, 1)); else { int to = Math.Clamp((int)n, 1, count) - 1; if (view is PdfBookView pdf) pdf.GoToPage(to); else ((ComicBookView)view).GoToPage(to); }
    }

    // ───────── what the menus do ─────────

    public void Turn(int dir) { if (dir > 0) _view?.Next(); else _view?.Prev(); }
    public void GoToEnd(double to) { if (_view is null) return; Remember(_view.Place); _view.GoToProgress(to); }
    public void Reveal() { if (_book is { } b) Mac.Reveal(b.Path); }
    public async void Print()
    {
        if (_book is not { } b) return; if (_view is WebBookView w) { Toast("Printing this chapter"); w.Print(); return; }
        if (_view is PdfBookView { Document: { } pdf }) { if (!pdf.AllowsPrinting) { Toast("The PDF's owner doesn't allow printing it."); return; } if (!pdf.Print(b.Title, this) && !MacApp.Headless) Toast("The PDF couldn't be printed."); return; }
        if (_view is ComicBookView { PageFile: { } file }) { var one = await Task.Run(() => PictureAsPdf(file)); if (one is null) Toast("This page couldn't be printed."); else if (!MacApp.Headless) Pdf.Print(one, b.Title, this); }
    }
    internal void ShowMenuAt(List<MenuItemSpec> items, Control on, Rect at) { if (on.TranslatePoint(at.TopLeft, Root) is { } p) Menu.Show(null, items, new Rect(p, at.Size)); }
    void ShareBook() { if (_book is { } b && !ShareMenu.Files(Actions, [b.Path])) Toast("macOS' share menu can't be shown here."); }
    /// <summary>The form with what was filled in as a file of its own; the one that was opened stays as it is.</summary>
    async void SaveFilled()
    {
        if (_view is not PdfBookView p || _book is not { } b) return; if (await Pick.Save(this, "Save the filled-in PDF", Path.GetFileNameWithoutExtension(b.Path) + " (filled in).pdf", "pdf") is not { } to) return; if (string.Equals(Path.GetFullPath(to), Path.GetFullPath(b.Path), StringComparison.OrdinalIgnoreCase)) { Toast("That's the original, which stays as it is. Choose another name."); return; }
        if (await p.SaveFilled(to)) Toast("Saved “" + Path.GetFileName(to) + "”", "Show in Finder", () => Mac.Reveal(to)); else Toast("The copy couldn't be saved there.");
    }
    async void EmptyForm() { if (_book is not { } b || !await Sheets.Confirm("Empty the form?", "What you filled in here is taken out again. The PDF itself was never changed.", "Empty", danger: true) || _book != b) return; CloseBook(); b.Fields.Clear(); _lib.Save(); OpenBook(b); }
    /// <summary>Reads the words in the pictures of scanned pages, so they can be searched, selected and read aloud.</summary>
    async void ReadScans()
    {
        if (_view is not PdfBookView p || Sheets.IsOpen) return; using var stop = new CancellationTokenSource(); await Sheets.Show<bool?>(done =>
        {
            var say = Ui.Text("Looking for pages that are only pictures…", 14, Skin.SubText, wrap: true); var bar = new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = Skin.Track, Margin = new Thickness(0, 14, 0, 4), IsVisible = false }; var fill = new Border { CornerRadius = new CornerRadius(3), Background = AccentBrush, HorizontalAlignment = HorizontalAlignment.Left, Width = 0 }; bar.Child = fill; var end = new GlassButton(null, "Stop", accent: true); end.Click += () => done(true);
            async void Go()
            {
                try { var pages = await p.UnreadScans(stop.Token); if (pages.Count == 0) { say.Text = "Every page here has words that can be searched and selected."; end.Text = "Done"; return; } bar.IsVisible = true; say.Text = $"Reading page 1 of {pages.Count}. You can stop at any time; what's been read is kept."; await p.ReadScans(pages, n => { say.Text = n < pages.Count ? $"Reading page {n + 1} of {pages.Count}. You can stop at any time; what's been read is kept." : $"{n} page{(n == 1 ? " has" : "s have")} been read. {(n == 1 ? "It" : "They")} can be searched, selected and read aloud now."; fill.Width = bar.Bounds.Width * n / pages.Count; }, stop.Token); end.Text = "Done"; } catch (OperationCanceledException) { }
            }
            say.Loaded += (_, _) => Go(); return new StackPanel { Children = { SheetHost.Header("Read scanned pages", "macOS finds the words in the pictures, on this Mac; nothing is sent anywhere."), say, bar, SheetHost.Buttons(end) } };
        }, 460); stop.Cancel();
    }
    /// <summary>One picture as a one-page PDF, for the print window.</summary>
    internal static byte[]? PictureAsPdf(string file)
    {
        try { using var pic = SkiaSharp.SKImage.FromEncodedData(file) ?? (Mac.Picture(File.ReadAllBytes(file)) is { Length: > 0 } png ? SkiaSharp.SKImage.FromEncodedData(png) : null); if (pic is null) return null; using var to = new MemoryStream(); using (var doc = SkiaSharp.SKDocument.CreatePdf(to)) { float w = 612, h = w * pic.Height / pic.Width; using var c = doc.BeginPage(w, h); c.DrawImage(pic, new SkiaSharp.SKRect(0, 0, w, h)); doc.EndPage(); doc.Close(); } return to.ToArray(); } catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { return null; }
    }
    /// <summary>The page's right-click menu (and the ••• button's): what's selected, or the page.</summary>
    void PageMenu(IBookView view, Point? at, Control? anchor = null)
    {
        if (_view != view || _book is not { } book) return; var items = new List<MenuItemSpec>(); void Line() { if (items.Count > 0 && items[^1].Text != "-") items.Add(new("-", "-", null)); } bool words = view is not ComicBookView; if (at is not null && view is WebBookView { OnPicture: true } shown) { items.Add(new("sf:plus.magnifyingglass", "See the Picture Large", shown.ShowPicture)); Line(); }
        if (Notable is { HasSelection: true }) { items.Add(new(G.Copy, "Copy", CopySelection, Hint: "⌘C")); items.Add(new("sf:character.book.closed", "Look Up", LookUp, Hint: "⌃⌘D")); items.Add(new(HighlighterGlyph, "Highlight", HighlightNow, Hint: "⌃⌘H")); items.Add(new(NoteGlyph, "Highlight with a Note…", NoteNow, Hint: "⌃⌘N")); if (AskAI.Available) items.Add(new(Glyph.Smart, "Ask Arctolite AI about the selection", () => _ = AskAbout(Part.Selection, "What does this mean?"))); Line(); }
        if (words) items.Add(new("sf:speaker.wave.2", _aloud is { On: true } ? "Stop Reading Aloud" : Notable is { HasSelection: true } ? "Read Aloud from Here" : "Read Aloud", () => { if (_aloud is { On: true } a) a.Stop(); else ReadAloudNow(); }, Hint: "⌥⌘S")); if (Auto is { } au) items.Add(new(G.Scroll, au.AutoScrolling ? "Stop Auto-scroll" : "Auto-scroll", ToggleAuto)); items.Add(new("sf:arrow.right.to.line", view is WebBookView ? "Go to…" : "Go to Page…", AskPage, Hint: "⌥⌘G")); if (_from.Count > 0) items.Add(new(G.Back, "Back to Where You Were", GoBack, Hint: "⌘[")); Line();
        if (AskAI.Available) { if (words) { items.Add(new(Glyph.Smart, view is WebBookView ? "Summarise this chapter with Arctolite AI" : "Explain this page with Arctolite AI", () => _ = AskAbout(Part.Page, view is WebBookView ? "Summarise this chapter." : "Explain this page."))); } items.Add(new("sf:text.bubble", "Ask Arctolite AI about this book", () => ArctoliteApps.Open("ai", book.Path))); Line(); }
        if (view is PdfBookView form) { if (form.HasFields || book.Fields.Count > 0) { items.Add(new("sf:square.and.arrow.down", "Save a Filled-In Copy…", SaveFilled)); if (book.Fields.Count > 0) items.Add(new("sf:eraser", "Empty the Form…", EmptyForm)); } items.Add(new("sf:text.viewfinder", "Read Scanned Pages…", ReadScans)); }
        if (view is PdfBookView turned) { items.Add(new("sf:rotate.right", "Turn This Page", () => TurnPages(turned, false))); items.Add(new("sf:rotate.right.fill", "Turn All Pages", () => TurnPages(turned, true))); } if (view is ComicBookView) items.Add(new("sf:forward.end", "Next Comic in the Series or Folder", NextBook));
        items.Add(new("sf:printer", view is WebBookView ? "Print Chapter…" : view is ComicBookView ? "Print Page…" : "Print…", Print, Hint: "⌘P")); items.Add(new("sf:square.and.arrow.up", "Share…", ShareBook)); items.Add(new(G.Folder, "Show in Finder", Reveal)); if (at is { } p && view.Element.TranslatePoint(p, Root) is { } r) Menu.Show(null, items, new Rect(r, new Size(1, 1))); else ShowMenu(items, anchor);
    }
    void TurnPages(PdfBookView v, bool all) { v.TurnPages(all ? -1 : v.Place.Page, 1); SaveSoon(); Toast(all ? "All pages turned to the right" : $"Page {v.Place.Page + 1} turned to the right", "Undo", () => { if (_view != v) return; v.TurnPages(all ? -1 : v.Place.Page, 3); SaveSoon(); }); }
    enum Part { Selection, Page }
    async Task AskAbout(Part part, string question)
    {
        if (_book is not { } b || _view is not { } v) return; string text = part == Part.Selection ? Notable?.SelectedText.Trim() ?? "" : v is WebBookView w ? w.ChapterText : v is PdfBookView p ? await p.TextHere() : ""; if (text.Trim().Length == 0) { Toast("There's no text here to ask about."); return; } var from = $"“{b.Title}”{(b.Author.Length > 0 ? " by " + b.Author : "")}, {v.Status}"; if (!AskAI.Ask(b.Title, $"From {from}:\n\n{text}", question)) Toast("It couldn't be handed to Arctolite AI.");
    }

    // ───────── keyboard ─────────

    /// <summary>Keys pressed while the web page has the keyboard and doesn't use them itself.</summary>
    public void KeyFromBook(string key) { if (key == "Escape") Escape(); }
    void Escape()
    {
        if (Menu.IsOpen) Menu.Close(); else if (_view is WebBookView { Over.Length: > 0 } web) web.CloseOver(); else if (Notable is { HasSelection: true } sel) sel.ClearSelection(); else if (_aloud is { On: true } a) a.Stop(); else if (Auto is { AutoScrolling: true }) StopAutoScroll(); else if (IsFullScreen) ToggleFullScreen(); else if (_chrome && Environment.TickCount64 - _chromeShown > 400) ShowChrome(false); else CloseBook();
    }
    void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.Handled || Sheets.IsOpen || Menu.IsOpen) return; if (ReaderApp.Bar.Handle(e)) return; bool cmd = e.KeyModifiers.HasFlag(KeyModifiers.Meta), shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift); if (!IsReading) return; bool typing = FocusManager?.GetFocusedElement() is TextBox;
        if (cmd && _view is WebBookView { Over: "picture" } big && e.Key is (Key.OemPlus or Key.Add or Key.OemMinus or Key.Subtract or Key.D0 or Key.NumPad0)) { big.KeyOver(e.Key is Key.OemPlus or Key.Add ? "+" : e.Key is Key.OemMinus or Key.Subtract ? "-" : "0"); e.Handled = true; return; }
        if (cmd) { switch (e.Key) { case Key.OemPlus or Key.Add: Bigger(1); break; case Key.OemMinus or Key.Subtract: Bigger(-1); break; case Key.NumPad0: SizeBack(); break; case Key.Up when !typing: GoToEnd(0); break; case Key.Down when !typing: GoToEnd(1); break; case Key.Left when !typing: GoBack(); break; default: return; } e.Handled = true; return; }
        if (e.KeyModifiers is not (KeyModifiers.None or KeyModifiers.Shift) || typing || _view is not { } v) return; if (e.Key == Key.Escape) { e.Handled = true; Escape(); return; } if (v is WebBookView { PageHasKeys: true }) return;
        if (v is WebBookView { Over: "picture" } large) { if (e.Key switch { Key.OemPlus or Key.Add => "+", Key.OemMinus or Key.Subtract => "-", Key.D0 or Key.NumPad0 => "0", Key.Left => "ArrowLeft", Key.Right => "ArrowRight", Key.Up => "ArrowUp", Key.Down => "ArrowDown", Key.Space => "Escape", _ => null } is { } k) large.KeyOver(k); e.Handled = true; return; } if (v is WebBookView { Over: "note" } noted) noted.CloseOver();
        if (FocusManager?.GetFocusedElement() is (GlassButton or GlassSlider) && e.Key is (Key.Space or Key.Enter or Key.Left or Key.Right)) return;
        var pdf = v as PdfBookView; var comic = v as ComicBookView; bool column = pdf is not null && _s.PdfScroll; int d = shift ? -1 : 1; e.Handled = true;
        switch (e.Key)
        {
            case Key.G when comic is not null: ToggleGuided(); break; case Key.S when comic is not null: comic.SetStrip(!comic.Strip); StyleGuidedPill(); SaveSoon(); Toast(comic.Strip ? "One long strip: scroll down to read" : "Page by page"); break;
            case Key.Space or Key.PageDown or Key.PageUp: if (e.Key != Key.Space) d = e.Key == Key.PageDown ? 1 : -1; if (comic is null || !comic.ScrollStep(d)) Turn(d); break;
            case Key.Down or Key.Up: d = e.Key == Key.Down ? 1 : -1; if (pdf is not null ? !pdf.Line(d) : comic is null || !comic.ScrollStep(d, 0.3)) Turn(d); break;
            case Key.Right or Key.Left: d = e.Key == Key.Right ? 1 : -1; if (column) pdf!.GoToPage(Math.Clamp(pdf.Place.Page + d, 0, pdf.PageCount - 1)); else if (comic is not null) { if (d > 0) comic.Right(); else comic.Left(); } else Turn(d); break;
            case Key.Home: GoToEnd(0); break; case Key.End: GoToEnd(1); break; case Key.Back: CloseBook(); break; default: e.Handled = false; break;
        }
    }
}
