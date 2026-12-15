using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Arctolite.Services;
using Arctolite.UI.Apps.Music;

namespace Arctolite.UI.Apps.Reader;

/// <summary>Arctolite Reader: PDFs, ePub, Kindle (MOBI/AZW3, no DRM) and FB2 books, comics, text and Markdown, like Apple Books.</summary>
public static class ReaderApp
{
    public static ArctoliteAppInfo Info => ArctoliteApps.Get("reader");

    /// <summary>
    /// Opens a book (in a window showing the shelf if there is one, otherwise a new window, so two books can be open
    /// side by side), or with no file, brings the shelf forward.
    /// </summary>
    public static void Open(string? arg)
    {
        var shelf = ReaderWindow.All.FirstOrDefault(w => !w.IsReading);
        if (arg is null && ReaderWindow.All.Count > 0)
        {
            var w = shelf ?? ReaderWindow.All[^1];
            if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
            w.Activate();
            return;
        }
        if (shelf is not null && arg is not null)
        {
            if (shelf.WindowState == WindowState.Minimized) shelf.WindowState = WindowState.Normal;
            shelf.Activate();
            shelf.OpenPath(arg);
            return;
        }
        var win = new ReaderWindow(arg);
        win.Show();
        win.Activate();
    }
}

/// <summary>
/// Arctolite Reader's window: the shelf (recent books with their covers and progress), and the reading screen
/// (tap the middle for the bars, swipe or tap the edges to turn, Contents, bookmarks, search, and the "Aa" sheet for
/// theme, font, size, spacing, margins and layout). Your place in every book is remembered.
/// </summary>
public sealed partial class ReaderWindow : AppWindow
{
    public static readonly List<ReaderWindow> All = new();
    static readonly Color Accent = Color.FromRgb(0xFF, 0x95, 0x00);
    static readonly SolidColorBrush AccentBrush = new(Accent);

    readonly ReaderSettings _s;
    readonly ReaderLibrary _lib = ReaderLibrary.Shared;
    readonly Grid _shelfHost = new();
    readonly Grid _readHost = new() { Visibility = Visibility.Collapsed };
    readonly GlassButton _back;
    readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    IBookView? _view;
    BookEntry? _book;
    Border? _bottomBar;
    GlassSlider? _progress;
    TextBlock? _status, _footer, _percent;
    GlassButton? _bookmarkBtn;
    bool _chrome = true;
    DateTime _chromeShown;
    bool _dragging;
    string? _pending;
    string _searchText = "";
    AppLook _look;

    public bool IsReading => _book is not null;

    public ReaderWindow(string? arg) : base(ReaderApp.Info, AppHost.Load<ReaderSettings>(ReaderApp.Info).Look, 1120, 820)
    {
        RegisterContext(() => _book is { } cb ? new AppContextInfo { CurrentFile = cb.Path, Description = "“" + cb.Title + "”" } : null); // Ask AI / Send to
        AskContextAsync = AskContext;
        _s = AppHost.Load<ReaderSettings>(App);
        if (_s.Migrate()) AppHost.Save(App, _s);
        AppCommands.Register(this, null, (Core.Apps.Edges.AppCommandIds.PageNext, () => _view?.Next()), (Core.Apps.Edges.AppCommandIds.PagePrevious, () => _view?.Prev())); // edge swipes
        _look = _s.Look;
        _pending = arg;
        All.Add(this);
        AllowDrop = true;
        Body.Children.Add(_shelfHost);
        Body.Children.Add(_readHost);
        _back = IconButton(G.Back, "Library", CloseBook);
        _back.Margin = new Thickness(-10, 0, 8, 0);
        _back.Visibility = Visibility.Collapsed;
        Leading.Children.Add(_back);
        ShelfActions();
        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); _lib.Save(); AppHost.Save(App, _s); };
        _lib.Changed += OnLibraryChanged;
        LookChanged += () =>
        {
            foreach (var b in Actions.Children.OfType<GlassButton>().Append(_back)) b.SetForeground(P.Text);
            if (IsReading)
            {
                // A reading theme that follows the app (Auto) recolours the page too, e.g. when Windows turns dark.
                if (_s.Theme == ReadTheme.Auto) _view?.Apply(_s);
                ColorReadingChrome();
            }
            else BuildShelf();
        };
        Loaded += (_, _) =>
        {
            BuildShelf();
            if (_pending is { } p) { _pending = null; OpenPath(p); }
        };
        Closing += (_, _) => { SavePlace(); RestoreAutoLayout(); if (_book is { } b) { _syncTimer?.Stop(); _ = SyncBook(b, pull: false); } };
        Closed += (_, _) =>
        {
            All.Remove(this);
            _lib.Changed -= OnLibraryChanged;
            _saveTimer.Stop();
            _view?.Close();
            _lib.Save();
            AppHost.Save(App, _s);
        };
        PreviewKeyDown += OnKey;
        Drop += async (_, e) =>
        {
            if (e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
            e.Handled = true;
            var books = files.Where(f => ReaderLibrary.KindOf(f) is not null).ToList();
            foreach (var d in files.Where(Directory.Exists)) await _lib.AddFolderAsync(d);
            if (books.Count == 1) OpenPath(books[0]);
            else foreach (var b in books) await _lib.AddAsync(b);
        };
    }

    void OnLibraryChanged() { if (!IsReading && IsLoaded) BuildShelf(); }

    void Look(AppLook look)
    {
        if (look == _look) return;
        _look = look;
        SetLook(look);
    }

    // ───────── shelf ─────────

    void ShelfActions()
    {
        Actions.Children.Clear();
        GlassButton? add = null;
        add = AddAction(G.Add, "Add books", () => ShowMenu(new List<MenuItemSpec>
        {
            new(G.Open, "Add Books…", AddBooks, Hint: "PDF, ePub, MOBI, AZW3, FB2, comics, text"),
            new(G.Folder, "Add a Folder…", AddFolder, Hint: "Every book and comic in it"),
        }, add));
        AddAction(G.Settings, "Settings", ShowSettings);
        foreach (var b in Actions.Children.OfType<GlassButton>()) b.SetForeground(P.Text);
    }

    void BuildShelf()
    {
        _shelfHost.Children.Clear();
        TitleText.Text = "Library";
        SetSubtitle(null);
        var books = _s.Sort switch
        {
            1 => _lib.Books.OrderBy(b => b.Title, StringComparer.CurrentCultureIgnoreCase).ToList(),
            2 => _lib.Books.OrderBy(b => b.Author.Length == 0 ? "￿" : b.Author, StringComparer.CurrentCultureIgnoreCase).ThenBy(b => b.Title, StringComparer.CurrentCultureIgnoreCase).ToList(),
            _ => _lib.Books.OrderByDescending(b => b.LastOpened == default ? b.Added : b.LastOpened).ToList(),
        };
        if (books.Count == 0) { _shelfHost.Children.Add(EmptyShelf()); return; }
        var header = new StackPanel { Margin = new Thickness(0, 0, 0, 18) };
        var seg = Kit.Segmented(P, new[] { "Recent", "Title", "Author" }, _s.Sort, i => { _s.Sort = i; SaveSoon(); BuildShelf(); });
        seg.MaxWidth = 380;
        seg.HorizontalAlignment = HorizontalAlignment.Left;
        header.Children.Add(seg);
        var count = Text($"{books.Count} book{(books.Count == 1 ? "" : "s")}", 14, sub: true);
        count.Margin = new Thickness(0, 12, 0, 0);
        header.Children.Add(count);
        var grid = new VirtualGrid { Header = header, Pad = new Thickness(28, 4, 28, 40) };
        grid.Set(books.Count, i => BookTile(books[i]), w => w * 1.5 + 40, 150, 26);
        _shelfHost.Children.Add(grid);
    }

    FrameworkElement EmptyShelf()
    {
        var s = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 500, Margin = new Thickness(24, 0, 24, 60) };
        s.Children.Add(Ui.Icon(G.Book, 64, AccentBrush));
        var h = Text("Your shelf is empty", 26, weight: FontWeights.Bold);
        h.HorizontalAlignment = HorizontalAlignment.Center;
        h.Margin = new Thickness(0, 18, 0, 8);
        s.Children.Add(h);
        var t = Text("Add PDFs, ePub, Kindle (MOBI, AZW3) and FB2 books, comics (CBZ, CBR), text or Markdown files. Books you open from Explorer are added here too, and each one opens where you left off.", 16, sub: true, wrap: true);
        t.TextAlignment = TextAlignment.Center;
        s.Children.Add(t);
        var row = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 22, 0, 0) };
        var a = Kit.Pill(P, G.Open, "Add Books", Accent, AddBooks, filled: true);
        a.Margin = new Thickness(6);
        var f = Kit.Pill(P, G.Folder, "Add a Folder", Accent, AddFolder);
        f.Margin = new Thickness(6);
        row.Children.Add(a);
        row.Children.Add(f);
        s.Children.Add(row);
        return s;
    }

    FrameworkElement BookTile(BookEntry b)
    {
        var g = new Grid { Background = Brushes.Transparent };
        g.RowDefinitions.Add(new RowDefinition());
        g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(40) });
        var cover = Cover(b, 6);
        cover.VerticalAlignment = VerticalAlignment.Bottom;
        g.Children.Add(cover);
        var foot = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
        GlassButton? more = null;
        more = IconButton(G.More, "More for " + b.Title, () => BookMenu(b, more), 36);
        more.Margin = new Thickness(0);
        DockPanel.SetDock(more, Dock.Right);
        foot.Children.Add(more);
        bool fresh = b.LastOpened == default;
        var label = Text(fresh ? "NEW" : !File.Exists(b.Path) ? "Missing" : b.Progress >= 0.995 ? "Finished" : $"{Math.Max(1, (int)Math.Round(b.Progress * 100))}%", 13, sub: !fresh, weight: FontWeights.SemiBold);
        if (fresh) label.Foreground = AccentBrush;
        foot.Children.Add(label);
        Grid.SetRow(foot, 1);
        g.Children.Add(foot);
        AutomationProperties.SetName(g, $"{b.Title}{(b.Author.Length > 0 ? ", " + b.Author : "")}, {label.Text}");
        g.ToolTip = b.Title + (b.Author.Length > 0 ? "\n" + b.Author : "");
        Kit.Pressable(g, () => OpenBook(b), () => BookMenu(b, g));
        return g;
    }

    /// <summary>A book's cover: its picture, or a made-up one with the title (text books, PDFs before their first page is drawn).</summary>
    FrameworkElement Cover(BookEntry b, double radius)
    {
        var box = new Border { CornerRadius = new CornerRadius(radius), ClipToBounds = true };
        box.Effect = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 4, Direction = 270, Opacity = P.IsLight ? 0.22 : 0.5, RenderingBias = RenderingBias.Performance };
        int hash = (int)((uint)StringComparer.Ordinal.GetHashCode(b.Title) % 360);
        var made = new Grid { Background = new LinearGradientBrush(Hsl(hash, 0.45, 0.42), Hsl((hash + 40) % 360, 0.5, 0.26), 70) };
        var title = Ui.Text(b.Title, 17, Brushes.White, FontWeights.Bold, wrap: true);
        title.FontFamily = new FontFamily("Georgia");
        title.VerticalAlignment = VerticalAlignment.Top;
        title.Margin = new Thickness(14, 18, 14, 0);
        title.MaxHeight = 140;
        made.Children.Add(title);
        var kind = Ui.Text(b.Author.Length > 0 ? b.Author : ReaderLibrary.KindName(b.Kind), 12, new SolidColorBrush(Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF)), FontWeights.SemiBold, wrap: true);
        kind.VerticalAlignment = VerticalAlignment.Bottom;
        kind.Margin = new Thickness(14, 0, 14, 14);
        made.Children.Add(kind);
        var holder = new Grid();
        holder.Children.Add(made);
        if (b.Cover is { } file && File.Exists(file))
        {
            var art = new Border { CornerRadius = new CornerRadius(radius) };
            holder.Children.Add(art);
            Kit.SetArt(art, file, 320);
        }
        box.Child = holder;
        box.SizeChanged += (_, _) => box.Clip = new RectangleGeometry(new Rect(box.RenderSize), radius, radius);
        // Covers keep a book's shape (2:3), standing at the bottom of their cell.
        void Shape()
        {
            if (box.Parent is FrameworkElement p && p.ActualWidth > 0) { box.Width = p.ActualWidth; box.Height = Math.Min(p.ActualWidth * 1.5, Math.Max(40, p.ActualHeight - 40)); }
        }
        box.Loaded += (_, _) =>
        {
            Shape();
            if (box.Parent is FrameworkElement p) p.SizeChanged += (_, _) => Shape();
        };
        return box;
    }

    static Color Hsl(double h, double s, double l)
    {
        double c = (1 - Math.Abs(2 * l - 1)) * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = l - c / 2;
        var (r, g, b) = h < 60 ? (c, x, 0.0) : h < 120 ? (x, c, 0.0) : h < 180 ? (0.0, c, x) : h < 240 ? (0.0, x, c) : h < 300 ? (x, 0.0, c) : (c, 0.0, x);
        return Color.FromRgb((byte)((r + m) * 255), (byte)((g + m) * 255), (byte)((b + m) * 255));
    }

    void BookMenu(BookEntry b, FrameworkElement? anchor)
    {
        ShowMenu(new List<MenuItemSpec>
        {
            new(G.Book, "Read", () => OpenBook(b)),
            new(G.Refresh, "Start Over", () => { b.Place = new BookPlace(); b.Progress = 0; _lib.Notify(); OpenBook(b); }),
            new(G.Folder, "Show in Folder", () => ShowInFolder(b.Path)),
            Arctolite.UI.Apps.AI.Suite.SuiteLink.Available ? new(Glyph.Smart, "Ask Arctolite AI about this book", () => _ = Arctolite.UI.Apps.AI.Suite.SuiteLink.AskAboutBook(b.Path, b.Title)) : new("-", "-", null),
            new(G.Delete, "Remove from Library", async () =>
            {
                if (await Sheets.Confirm("Remove “" + b.Title + "”?", "The file itself stays where it is.", "Remove", danger: true)) _lib.Remove(b);
            }, Danger: true),
        }, anchor, b.Title);
    }

    static void ShowInFolder(string path)
    {
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true }); }
        catch (Exception ex) { Log.Warn("Show in folder: " + ex.Message); }
    }

    async void AddBooks()
    {
        var dlg = new Arctolite.UI.ArctolitePicker.OpenFileDialog { Filter = ReaderLibrary.DialogFilter, Multiselect = true, Title = "Add books" };
        if (dlg.ShowDialog(this) != true) return;
        if (dlg.FileNames.Length == 1) { OpenPath(dlg.FileNames[0]); return; }
        int n = 0;
        foreach (var f in dlg.FileNames) if (await _lib.AddAsync(f) is not null) n++;
        Toast($"Added {n} book{(n == 1 ? "" : "s")}");
    }

    async void AddFolder()
    {
        var dlg = new Arctolite.UI.ArctolitePicker.OpenFolderDialog { Title = "Add a folder of books" };
        if (dlg.ShowDialog(this) != true) return;
        SetSubtitle("Adding books…");
        int n = await _lib.AddFolderAsync(dlg.FolderName);
        SetSubtitle(null);
        if (!_s.Folders.Contains(dlg.FolderName, StringComparer.OrdinalIgnoreCase)) { _s.Folders.Add(dlg.FolderName); SaveSoon(); }
        Toast(n == 0 ? "No new books or comics in that folder" : $"Added {n} book{(n == 1 ? "" : "s")}");
    }

    /// <summary>Adds a file to the shelf and opens it.</summary>
    public async void OpenPath(string path)
    {
        // "C:\Docs\a.pdf#page=4" (Arctolite AI's page citations) opens at that page.
        var (file, page) = Arctolite.UI.Apps.AI.PageLink.SplitReaderArgument(path, p => File.Exists(p) || Directory.Exists(p));
        path = file;
        try
        {
            if (Directory.Exists(path)) { int n = await _lib.AddFolderAsync(path); Toast($"Added {n} book{(n == 1 ? "" : "s")}"); return; }
            if (ReaderLibrary.KindOf(path) is null) { Toast("Arctolite Reader opens PDF, ePub, MOBI, AZW3, FB2, comic (CBZ, CBR), text and Markdown files."); return; }
            if (!File.Exists(path)) { Toast("Couldn't find " + path); return; }
            var b = await _lib.AddAsync(path);
            if (b is null) { Toast("Couldn't add " + System.IO.Path.GetFileName(path)); return; }
            OpenBook(b, page);
        }
        catch (Exception ex) { Log.Error("Arctolite Reader open", ex); Toast("Couldn't open it: " + ex.Message); }
    }

    // ───────── reading ─────────

    async void OpenBook(BookEntry b, int? page = null)
    {
        if (!File.Exists(b.Path)) { Toast("The file has moved or been deleted: " + b.Path); return; }
        // Another window already reading it: bring that one forward instead.
        if (All.FirstOrDefault(w => w != this && w._book == b) is { } other) { other.Activate(); other.GoToPdfPage(page); return; }
        if (_book == b && _view is not null && page is not null) { GoToPdfPage(page); return; }
        if (IsReading) CloseBook();
        _book = b;
        b.LastOpened = DateTime.Now;
        _lib.Save();
        EnterReading();
        IBookView view = b.Kind switch
        {
            BookKind.Pdf => new PdfBookView(),
            BookKind.Comic => new ComicBookView(),
            _ => new WebBookView(this),
        };
        _view = view;
        var loading = Text("Opening…", 16, sub: true);
        loading.HorizontalAlignment = HorizontalAlignment.Center;
        _readHost.Children.Insert(0, view.Element);
        _readHost.Children.Insert(1, loading);
        view.Moved += OnMoved;
        view.CenterTapped += ToggleChrome;
        view.Failed += msg => Toast(msg);
        WireAnnotations(view);
        if (view is WebBookView wbv) wbv.ZoomRequested += ScaleText;
        if (view is PdfBookView pbv) pbv.ZoomChanged += SaveSoon;
        _openedAt = DateTime.Now;
        try
        {
            // Synced: open where you were on another PC (a slow sync folder doesn't hold the book up for long).
            if (SyncFolder is not null) await SyncBook(b, pull: true, timeoutMs: 2500);
            if (_view != view) return;
            if (view is PdfBookView pdf) await OpenPdf(pdf, b);
            else await view.OpenAsync(b, _s);
            _openedAt = DateTime.Now;
            if (_view != view) return; // closed meanwhile
            _readHost.Children.Remove(loading);
            GoToPdfPage(page);
            OnMoved();
            UpdateBookmarkButton();
            ShowChrome(true);
            GuidedHintOnce();
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () => view.Element.Focus());
        }
        catch (OperationCanceledException) { if (_view == view) CloseBook(); }
        catch (Arctolite.Core.Apps.Reader.MobiUnsupportedException ex)
        {
            Log.Info("Reader open " + b.Path + ": " + ex.Message);
            if (_view == view) CloseBook();
            await Sheets.Confirm(ex.Drm ? "This book is copy-protected" : "This Kindle format can't be opened", ex.Message);
        }
        catch (Exception ex)
        {
            Log.Warn("Reader open " + b.Path + ": " + ex);
            if (_view == view) CloseBook();
            Toast("Couldn't open “" + b.Title + "”: " + ex.Message);
        }
    }

    /// <summary>A PDF page (1-based), for "#page=N" opens.</summary>
    void GoToPdfPage(int? page)
    {
        if (page is int p && _view is PdfBookView pdf && pdf.PageCount > 0) pdf.GoToPage(Math.Clamp(p - 1, 0, pdf.PageCount - 1));
    }

    async Task OpenPdf(PdfBookView pdf, BookEntry b)
    {
        string? password = null;
        while (true)
        {
            try { await pdf.OpenAsync(b, _s, password); return; }
            catch (UnauthorizedAccessException)
            {
                password = await PasswordPrompt(password is null ? "This PDF is protected" : "That password didn't work");
                if (password is null) throw new OperationCanceledException();
            }
        }
    }

    Task<string?> PasswordPrompt(string title) => Sheets.Show<string?>(done =>
    {
        var s = new StackPanel();
        s.Children.Add(SheetHost.Header(title, "Enter the PDF's password to open it."));
        var box = new PasswordBox { FontSize = Theme.Fs(17), Padding = new Thickness(12, 10, 12, 10), Background = Theme.GlassFill, Foreground = Theme.Text, CaretBrush = Theme.Text, BorderBrush = Theme.GlassStroke, MinHeight = 48 };
        AutomationProperties.SetName(box, "Password");
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) done(box.Password); };
        s.Children.Add(box);
        var cancel = new GlassButton(null, "Cancel");
        cancel.Click += () => done(null);
        var ok = new GlassButton(null, "Open", accent: true);
        ok.Click += () => done(box.Password);
        s.Children.Add(SheetHost.Buttons(cancel, ok));
        box.Loaded += (_, _) => box.Focus();
        return s;
    }, 460);

    /// <summary>The reading screen: the page fills the window; the top bar and a bottom bar with the progress slider float over it.</summary>
    void EnterReading()
    {
        _shelfHost.Visibility = Visibility.Collapsed;
        _readHost.Visibility = Visibility.Visible;
        _readHost.Children.Clear();
        // The page goes under the top bar, so showing and hiding the bars never re-lays out the book.
        Grid.SetRow(Body, 0);
        Grid.SetRowSpan(Body, 2);
        Panel.SetZIndex(TopBar, 5);
        // …but menus, sheets (the "Aa" Appearance panel, Contents, Search) and toasts stay above the top bar, so its
        // buttons never draw over them.
        foreach (var layer in new UIElement[] { Menu, Sheets, Toasts }) Panel.SetZIndex(layer, 6);
        Look(ReadingLook());
        TitleText.Text = _book!.Title;
        TitleText.FontSize = Theme.Fs(20);
        SetSubtitle(_book.Author.Length > 0 ? _book.Author : null);
        _back.Visibility = Visibility.Visible;
        ReadingActions();

        // Brightness and warmth layers over the page (under the bars).
        BuildTintLayers();
        // Bottom bar: progress slider and where you are.
        _progress = new GlassSlider(0, 1, 0, 0) { Margin = new Thickness(-14, 0, -14, 0) };
        // Default accent fill: keeps the accent glow (SetFill turns it off).
        AutomationProperties.SetName(_progress, "Position in book");
        _progress.ValueChanged += v => { _dragging = true; if (_percent is not null) _percent.Text = $"{(int)Math.Round(v * 100)}%"; };
        _progress.Committed += v => { _dragging = false; _view?.GoToProgress(v); };
        _progress.LostMouseCapture += (_, _) => _dragging = false;
        _progress.LostTouchCapture += (_, _) => _dragging = false;
        _status = Text("", 13, sub: true);
        _percent = Text("", 13, sub: true);
        _percent.HorizontalAlignment = HorizontalAlignment.Right;
        var info = new Grid();
        info.Children.Add(_status);
        info.Children.Add(_percent);
        var bar = new StackPanel();
        bar.Children.Add(_progress);
        bar.Children.Add(info);
        _bottomBar = new Border { Child = bar, VerticalAlignment = VerticalAlignment.Bottom, Padding = new Thickness(28, 4, 28, 12) };
        _readHost.Children.Add(_bottomBar);
        // Always-there footer (while the bars are hidden): where you are, quietly.
        _footer = Text("", 12, sub: true);
        _footer.HorizontalAlignment = HorizontalAlignment.Center;
        _footer.VerticalAlignment = VerticalAlignment.Bottom;
        _footer.Margin = new Thickness(0, 0, 0, 16);
        _footer.IsHitTestVisible = false;
        _footer.Opacity = 0;
        _readHost.Children.Add(_footer);
        _selBar = BuildSelectionBar();
        _readHost.Children.Add(_selBar);
        ColorReadingChrome();
    }

    static AppLook LookFor(ReadTheme t) => t switch { ReadTheme.Dark => AppLook.Dark, ReadTheme.Oled => AppLook.Oled, _ => AppLook.Light };

    /// <summary>The reading themes as the Appearance panel and Settings offer them.</summary>
    static readonly ReadTheme[] ThemeOrder = { ReadTheme.Auto, ReadTheme.Light, ReadTheme.Sepia, ReadTheme.Dark, ReadTheme.Oled };
    static readonly string[] ThemeNames = { "Match app", "Light", "Sepia", "Dark", "OLED" };

    /// <summary>The window's look while reading: the app's own look for Auto (so "Match Windows" keeps following Windows), else the theme's.</summary>
    AppLook ReadingLook() => _s.Theme == ReadTheme.Auto ? _s.Look : LookFor(_s.Theme);

    void ColorReadingChrome()
    {
        if (_book is null) return;
        var bg = WebBookView.PageBackground(_s.PageTheme);
        var fg = new SolidColorBrush(WebBookView.PageForeground(_s.PageTheme));
        var bar = new SolidColorBrush(Color.FromArgb(0xEC, bg.R, bg.G, bg.B));
        TopBar.Background = bar;
        Background = new SolidColorBrush(bg);
        TitleText.Foreground = fg;
        if (_bottomBar is not null) _bottomBar.Background = bar;
        var sub = new SolidColorBrush(Color.FromArgb(0xA0, fg.Color.R, fg.Color.G, fg.Color.B));
        Subtitle.Foreground = sub;
        if (_status is not null) _status.Foreground = sub;
        if (_percent is not null) _percent.Foreground = sub;
        if (_footer is not null) _footer.Foreground = sub;
        foreach (var b in Actions.Children.OfType<GlassButton>().Append(_back)) if (b != _guidedBtn) b.SetForeground(fg);
        StyleGuidedPill();
        WindowControls.SetForeground(fg);
        ColorSelectionBar();
    }

    void ReadingActions()
    {
        Actions.Children.Clear();
        AddAction(G.List, "Contents and bookmarks (Ctrl+T)", ShowContents);
        AddAction(G.Search, "Search in book (Ctrl+F)", ShowSearch);
        _bookmarkBtn = AddAction(G.Bookmark, "Bookmark this page (Ctrl+D)", ToggleBookmark);
        if (_book?.Kind == BookKind.Pdf) _highlighterBtn = AddAction(HighlighterGlyph, "Highlighter (Ctrl+H)", ToggleHighlighter);
        if (_book?.Kind == BookKind.Comic)
        {
            // A labelled pill, not just an icon, so the guided view is easy to find (filled with the accent while on).
            _guidedBtn = new GlassButton(GuidedGlyph, "Guided view", glyphSize: 16)
            {
                Height = Theme.MinTarget, MinHeight = Theme.MinTarget, CornerRadius = new CornerRadius(Theme.MinTarget / 2),
                Padding = new Thickness(14, 0, 16, 0), Margin = new Thickness(6, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "Guided view: the camera moves panel to panel (G)",
            };
            AutomationProperties.SetName(_guidedBtn, "Guided view, panel by panel");
            _guidedBtn.Click += ToggleGuided;
            Actions.Children.Add(_guidedBtn);
            StyleGuidedPill();
            GlassButton? fit = null;
            fit = AddAction(G.ZoomIn, "Zoom and fit", () => ComicFitMenu(fit));
        }
        AddAction(G.FontSize, "Appearance", ShowAppearance);
        // Ask AI / Summarise: the window's one shared Ask AI button (AskContextAsync adds the selected passage).
    }

    /// <summary>The shared Ask AI button's subject: the selected passage when there is one, else the book.</summary>
    async Task<IAppContext?> AskContext()
    {
        if (_book is not { } book) return null;
        string selection = _view is WebBookView web ? (await web.SelectedTextAsync()).Trim() : "";
        if (selection.Length > 4000) selection = selection[..4000] + "…";
        return selection.Length > 0
            ? new AppContextInfo { SelectedText = $"A passage from “{book.Title}”:\n\n{selection}", Description = "a passage from “" + book.Title + "”" }
            : new AppContextInfo { CurrentFile = book.Path, Description = "“" + book.Title + "”" };
    }

    void CloseBook()
    {
        SavePlace();
        if (_book is { } closing) { _syncTimer?.Stop(); _ = SyncBook(closing, pull: false); }
        RestoreAutoLayout();
        _view?.Close();
        _view = null;
        _book = null;
        _bottomBar = null;
        _progress = null;
        _status = _footer = _percent = null;
        _bookmarkBtn = null;
        _highlighterBtn = null;
        _guidedBtn = null;
        _selBar = null;
        _autoBar = null;
        _autoSlider = null;
        _autoPause = null;
        _autoLabel = null;
        _dim = _warm = null;
        _readHost.Children.Clear();
        _readHost.Visibility = Visibility.Collapsed;
        _shelfHost.Visibility = Visibility.Visible;
        Grid.SetRow(Body, 1);
        Grid.SetRowSpan(Body, 1);
        Panel.SetZIndex(TopBar, 0);
        TopBar.Background = null;
        Anim.Set(TopBar, OpacityProperty, 1);
        TopBar.IsHitTestVisible = true;
        _chrome = true;
        TitleText.FontSize = Theme.Fs(30);
        _back.Visibility = Visibility.Collapsed;
        _look = (AppLook)(-1);
        Look(_s.Look);
        ShelfActions();
        BuildShelf();
    }

    void SavePlace()
    {
        if (_book is null || _view is null) return;
        _book.Place = _view.Place;
        _book.Progress = _view.Progress;
        _lib.Save();
    }

    void OnMoved()
    {
        if (_book is null || _view is null) return;
        var before = _book.Place;
        _book.Place = _view.Place;
        _book.Progress = _view.Progress;
        PlaceMoved(before, _book.Place);
        if (_status is not null) _status.Text = _view.Status;
        if (_percent is not null && !_dragging) _percent.Text = $"{(int)Math.Round(_view.Progress * 100)}%";
        if (_progress is not null && !_dragging) _progress.Value = _view.Progress;
        if (_footer is not null) _footer.Text = _view is PdfBookView ? _view.Status : $"{(int)Math.Round(_view.Progress * 100)}%";
        UpdateBookmarkButton();
        // Turning the page puts the bars away (like Books), once they've been up a moment.
        if (_chrome && !_dragging && (DateTime.Now - _chromeShown).TotalSeconds > 1.5 && !Sheets.IsOpen) ShowChrome(false);
        SaveSoon();
    }

    public void EndOfBook() => Toast("You've reached the end of “" + _book?.Title + "”.");

    /// <summary>Keys pressed while the page (web view) has the keyboard.</summary>
    public void KeyFromBook(string key)
    {
        if (key == "Escape") { if (Notable is { HasSelection: true } sel) sel.ClearSelection(); else if (_chrome) ShowChrome(false); else CloseBook(); }
    }

    void ToggleChrome() => ShowChrome(!_chrome);

    void ShowChrome(bool on)
    {
        _chrome = on;
        if (on) _chromeShown = DateTime.Now;
        Anim.Fade(TopBar, on ? 1 : 0, 180);
        TopBar.IsHitTestVisible = on;
        if (_bottomBar is not null)
        {
            Anim.Fade(_bottomBar, on ? 1 : 0, 180);
            _bottomBar.IsHitTestVisible = on;
        }
        if (_footer is not null) Anim.Fade(_footer, on ? 0 : 1, 180);
    }

    // ───────── bookmarks, contents, search ─────────

    BookPlace? BookmarkHere()
    {
        if (_book is null || _view is null) return null;
        var here = _view.Place;
        if (_book.Kind is BookKind.Pdf or BookKind.Comic) return _book.Bookmarks.FirstOrDefault(m => m.Page == here.Page);
        // Same chapter and within about a page.
        return _book.Bookmarks.FirstOrDefault(m => m.Chapter == here.Chapter && Math.Abs(m.Fraction - here.Fraction) < 0.02);
    }

    void UpdateBookmarkButton()
    {
        if (_bookmarkBtn is null) return;
        bool on = BookmarkHere() is not null;
        _bookmarkBtn.SetRest(on ? new SolidColorBrush(Color.FromArgb(0x60, Accent.R, Accent.G, Accent.B)) : Brushes.Transparent);
        AutomationProperties.SetItemStatus(_bookmarkBtn, on ? "Bookmarked" : "");
        AutomationProperties.SetName(_bookmarkBtn, on ? "Remove bookmark (Ctrl+D)" : "Bookmark this page (Ctrl+D)");
    }

    void ToggleBookmark()
    {
        if (_book is null || _view is null) return;
        if (BookmarkHere() is { } m) { _book.Bookmarks.Remove(m); Toast("Bookmark removed"); }
        else
        {
            var place = _view.Place;
            place.Label = _view.Status;
            place.Created = DateTime.Now;
            _book.Bookmarks.Add(place);
            Toast("Bookmarked");
        }
        UpdateBookmarkButton();
        SaveSoon();
    }

    async void ShowContents()
    {
        if (_view is null || _book is null) return;
        var view = _view;
        var book = _book;
        // A PDF's outline is read in the background: give it a moment if it isn't ready yet.
        if (view is PdfBookView waiting) await waiting.WhenTextReady();
        if (_view != view) return;
        await Sheets.Show<bool?>(done =>
        {
            var root = new StackPanel();
            root.Children.Add(SheetHost.Header(book.Title, book.Author.Length > 0 ? book.Author : null));
            var body = new Grid { Height = Math.Max(260, ActualHeight - 320) };
            // Tabs: Contents (when the book has them), Pages (PDF thumbnails), Bookmarks.
            var tabs = new List<(string name, Func<FrameworkElement> build)>();
            if (view.Contents.Count > 0 || view is WebBookView) tabs.Add(("Contents", () => TocList(view, done)));
            if (view is PdfBookView pdf) tabs.Add(("Pages", () => PageGrid(pdf.PageCount, pdf.Place.Page, p => pdf.Render(p, 220, false), pdf.GoToPage, done)));
            if (view is ComicBookView cb) tabs.Add(("Pages", () => PageGrid(cb.PageCount, cb.Place.Page, cb.Thumbnail, cb.GoToPage, done)));
            tabs.Add(($"Bookmarks ({book.Bookmarks.Count})", () => BookmarkList(book, view, done)));
            if (view is IAnnotatable) tabs.Add(($"Highlights ({book.Highlights.Count()})", () => HighlightList(book, view, done)));
            int tab = view.Contents.Count == 0 && view is WebBookView && book.Bookmarks.Count > 0 ? tabs.FindIndex(t => t.name.StartsWith("Bookmarks", StringComparison.Ordinal)) : 0;
            void Fill()
            {
                body.Children.Clear();
                body.Children.Add(tabs[tab].build());
            }
            var seg = Kit.Segmented(AppPalette.For(Theme.IsDark ? AppLook.Dark : AppLook.Light), tabs.Select(t => t.name).ToList(), tab, i => { tab = i; Fill(); });
            seg.Margin = new Thickness(0, 0, 0, 12);
            root.Children.Add(seg);
            root.Children.Add(body);
            Fill();
            var close = new GlassButton(null, "Done", accent: true);
            close.Click += () => done(null);
            root.Children.Add(SheetHost.Buttons(close));
            return root;
        }, 620);
    }

    FrameworkElement TocList(IBookView view, Action<bool?> done)
    {
        var list = new StackPanel();
        if (view.Contents.Count == 0)
        {
            list.Children.Add(Ui.Text("This book has no table of contents.", 15, Theme.SubText, wrap: true));
            return list;
        }
        // The entry you're in: for a PDF the last one starting on or before this page.
        bool pdf = view is PdfBookView;
        var current = view.Place.Chapter;
        var hereEntry = pdf ? view.Contents.LastOrDefault(c => c.Place.Page <= view.Place.Page) : view.Contents.FirstOrDefault(c => c.Place.Chapter == current);
        int currentRow = -1;
        foreach (var c in view.Contents)
        {
            bool here = ReferenceEquals(c, hereEntry) && currentRow < 0;
            if (here) currentRow = list.Children.Count;
            var t = Ui.Text(c.Title, c.Depth == 0 ? 17 : 15, here ? AccentBrush : Theme.Text, c.Depth == 0 ? FontWeights.SemiBold : FontWeights.Normal, wrap: true);
            var row = new Border { Child = t, Padding = new Thickness(12 + Math.Min(4, c.Depth) * 20, 12, 12, 12), CornerRadius = new CornerRadius(10), Background = Brushes.Transparent, MinHeight = 48 };
            AutomationProperties.SetName(row, c.Title);
            var link = c;
            Kit.Pressable(row, () => { done(true); if (view is WebBookView web) web.GoToLink(link); else view.GoTo(link.Place); }, pressed: Theme.Hover);
            list.Children.Add(row);
        }
        var sv = Kit.Scroller(list);
        if (currentRow > 2) sv.Loaded += (_, _) => { if (list.Children[currentRow] is FrameworkElement el) el.BringIntoView(); };
        return sv;
    }

    FrameworkElement BookmarkList(BookEntry book, IBookView view, Action<bool?> done)
    {
        var list = new StackPanel();
        if (book.Bookmarks.Count == 0)
        {
            list.Children.Add(Ui.Text("No bookmarks yet. Tap the bookmark button at the top (or press Ctrl+D) to mark a page.", 15, Theme.SubText, wrap: true));
            return list;
        }
        foreach (var m in book.Bookmarks.OrderBy(m => m.Chapter).ThenBy(m => m.Page).ThenBy(m => m.Fraction).ToList())
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var del = new GlassButton(G.Delete, null, danger: true) { Width = 44, Height = 44, MinWidth = 44, MinHeight = 44 };
            AutomationProperties.SetName(del, "Delete bookmark");
            var mark = m;
            del.Click += () => { book.Bookmarks.Remove(mark); SaveSoon(); UpdateBookmarkButton(); row.Visibility = Visibility.Collapsed; };
            DockPanel.SetDock(del, Dock.Right);
            row.Children.Add(del);
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(Ui.Text(m.Label.Length > 0 ? m.Label : book.Kind is BookKind.Pdf or BookKind.Comic ? $"Page {m.Page + 1}" : "Bookmark", 16, Theme.Text, FontWeights.SemiBold, wrap: true));
            text.Children.Add(Ui.Text(m.Created.ToString("d MMM yyyy, HH:mm"), 13, Theme.SubText));
            var tap = new Border { Child = text, Background = Brushes.Transparent, Padding = new Thickness(10, 6, 10, 6), CornerRadius = new CornerRadius(10) };
            Kit.Pressable(tap, () => { done(true); view.GoTo(mark); }, pressed: Theme.Hover);
            row.Children.Add(tap);
            list.Children.Add(row);
        }
        return Kit.Scroller(list);
    }

    /// <summary>A PDF's or comic's pages as thumbnails.</summary>
    FrameworkElement PageGrid(int count, int current, Func<int, Task<System.Windows.Media.Imaging.BitmapSource?>> thumb, Action<int> go, Action<bool?> done)
    {
        var grid = new VirtualGrid { Pad = new Thickness(0, 0, 0, 10) };
        grid.Set(count, i =>
        {
            var cell = new Grid { Background = Brushes.Transparent };
            cell.RowDefinitions.Add(new RowDefinition());
            cell.RowDefinitions.Add(new RowDefinition { Height = new GridLength(24) });
            var frame = new Border { Background = Brushes.White, BorderBrush = i == current ? AccentBrush : Theme.GlassStroke, BorderThickness = new Thickness(i == current ? 3 : 1), Margin = new Thickness(4) };
            var img = new Image { Stretch = Stretch.Uniform };
            frame.Child = img;
            cell.Children.Add(frame);
            var n = Ui.Text((i + 1).ToString(), 13, i == current ? AccentBrush : Theme.SubText, FontWeights.SemiBold);
            n.HorizontalAlignment = HorizontalAlignment.Center;
            Grid.SetRow(n, 1);
            cell.Children.Add(n);
            AutomationProperties.SetName(cell, "Page " + (i + 1));
            int page = i;
            Kit.Pressable(cell, () => { done(true); go(page); });
            _ = Thumb(thumb, page, img);
            return cell;
        }, w => w * 1.35 + 24, 110, 8);
        grid.Loaded += (_, _) => grid.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => grid.ScrollToItem(current));
        return grid;
    }

    static async Task Thumb(Func<int, Task<System.Windows.Media.Imaging.BitmapSource?>> thumb, int page, Image img)
    {
        var bmp = await thumb(page);
        if (bmp is not null) img.Source = bmp;
    }

    async void ShowSearch()
    {
        if (_view is null || _book is null) return;
        var view = _view;
        await Sheets.Show<bool?>(done =>
        {
            var root = new StackPanel();
            root.Children.Add(SheetHost.Header("Search"));
            var box = new GlassTextBox("Words or a phrase", _searchText, 17);
            root.Children.Add(box);
            var status = Ui.Text("", 13, Theme.SubText);
            status.Margin = new Thickness(4, 10, 0, 6);
            root.Children.Add(status);
            var results = new StackPanel();
            var scroll = Kit.Scroller(results);
            scroll.Height = Math.Max(220, ActualHeight - 380);
            root.Children.Add(scroll);
            int version = 0;
            async void Run()
            {
                var q = box.Text.Trim();
                _searchText = box.Text;
                int v = ++version;
                results.Children.Clear();
                if (q.Length < 2) { status.Text = "Type at least two letters."; return; }
                status.Text = "Searching…";
                List<BookHit> hits;
                var search = view.Search(q);
                if (search is null) { status.Text = view is ComicBookView ? "Comics are pictures, so there's no text to search." : "This PDF's text can't be read (it may be damaged or protected), so it can't be searched."; return; }
                try { hits = await search; }
                catch (OperationCanceledException) { return; }
                catch (Exception ex) { status.Text = "Search failed: " + ex.Message; return; }
                if (v != version) return;
                status.Text = hits.Count > 0 ? (hits.Count >= 300 ? "300+ results" : $"{hits.Count} result{(hits.Count == 1 ? "" : "s")}")
                    : view is PdfBookView { LooksScanned: true } ? "This PDF looks like scanned pictures with no text to search."
                    : $"No results for “{q}”.";
                foreach (var h in hits)
                {
                    var s = new StackPanel();
                    s.Children.Add(Ui.Text(h.Where, 12, Theme.SubText, FontWeights.SemiBold));
                    s.Children.Add(Ui.Text(h.Snippet, 15, Theme.Text, wrap: true));
                    var row = new Border { Child = s, Padding = new Thickness(10, 8, 10, 8), CornerRadius = new CornerRadius(10), Background = Brushes.Transparent };
                    var hit = h;
                    Kit.Pressable(row, () => { done(true); view.GoToHit(hit); }, pressed: Theme.Hover);
                    results.Children.Add(row);
                }
            }
            var debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
            debounce.Tick += (_, _) => { debounce.Stop(); Run(); };
            box.Box.TextChanged += (_, _) => { debounce.Stop(); debounce.Start(); };
            box.Box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { debounce.Stop(); Run(); } };
            box.Loaded += (_, _) => { box.Box.Focus(); box.Box.SelectAll(); if (box.Text.Trim().Length >= 2) Run(); };
            var close = new GlassButton(null, "Done", accent: true);
            close.Click += () => done(null);
            root.Children.Add(SheetHost.Buttons(close));
            return root;
        }, 640);
    }

    // ───────── appearance ─────────

    async void ShowAppearance()
    {
        if (_book is null) return;
        bool pdf = _book.Kind == BookKind.Pdf;
        bool comic = _book.Kind == BookKind.Comic;
        await Sheets.Show<bool?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("Appearance"));
            // Themes as round swatches.
            var themes = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            var swatches = new List<Border>();
            for (int i = 0; i < ThemeOrder.Length; i++)
            {
                var t = ThemeOrder[i];
                int at = i;
                Brush swatchBg;
                TextBlock label;
                if (t == ReadTheme.Auto)
                {
                    // Half light, half dark: "like the app".
                    var light = WebBookView.PageBackground(ReadTheme.Light);
                    var dark = WebBookView.PageBackground(ReadTheme.Dark);
                    var g = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
                    g.GradientStops.Add(new GradientStop(light, 0));
                    g.GradientStops.Add(new GradientStop(light, 0.5));
                    g.GradientStops.Add(new GradientStop(dark, 0.5));
                    g.GradientStops.Add(new GradientStop(dark, 1));
                    g.Freeze();
                    swatchBg = g;
                    label = Ui.Text("Auto", 12, new SolidColorBrush(Color.FromRgb(0x8E, 0x8E, 0x93)), FontWeights.Bold);
                }
                else
                {
                    swatchBg = new SolidColorBrush(WebBookView.PageBackground(t));
                    label = Ui.Text("Aa", 18, new SolidColorBrush(WebBookView.PageForeground(t)), FontWeights.SemiBold);
                }
                label.HorizontalAlignment = HorizontalAlignment.Center;
                label.VerticalAlignment = VerticalAlignment.Center;
                var sw = new Border
                {
                    Width = 56, Height = 56, CornerRadius = new CornerRadius(28), Margin = new Thickness(0, 0, 12, 0), Child = label,
                    Background = swatchBg, BorderThickness = new Thickness(_s.Theme == t ? 3 : 1),
                    BorderBrush = _s.Theme == t ? AccentBrush : Theme.GlassStroke,
                };
                AutomationProperties.SetName(sw, ThemeNames[i] + " theme");
                sw.ToolTip = ThemeNames[i];
                swatches.Add(sw);
                Kit.Pressable(sw, () =>
                {
                    _s.Theme = t;
                    for (int k = 0; k < swatches.Count; k++) { swatches[k].BorderThickness = new Thickness(k == at ? 3 : 1); swatches[k].BorderBrush = k == at ? AccentBrush : Theme.GlassStroke; }
                    ApplyReading();
                });
                themes.Children.Add(sw);
            }
            s.Children.Add(themes);

            if (comic) ComicOptions(s);
            if (!pdf && !comic)
            {
                var sizeRow = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
                var size = Ui.Text($"Text size {_s.FontSize}", 16, Theme.Text, FontWeights.SemiBold);
                var smaller = new GlassButton(null, "A−") { MinWidth = 64 };
                var bigger = new GlassButton(null, "A+") { MinWidth = 64, Margin = new Thickness(10, 0, 0, 0) };
                AutomationProperties.SetName(smaller, "Smaller text");
                AutomationProperties.SetName(bigger, "Bigger text");
                smaller.Click += () => { _s.FontSize = Math.Max(12, _s.FontSize - 1); size.Text = $"Text size {_s.FontSize}"; ApplyReading(); };
                bigger.Click += () => { _s.FontSize = Math.Min(44, _s.FontSize + 1); size.Text = $"Text size {_s.FontSize}"; ApplyReading(); };
                var buttons = new StackPanel { Orientation = Orientation.Horizontal };
                buttons.Children.Add(smaller);
                buttons.Children.Add(bigger);
                DockPanel.SetDock(buttons, Dock.Right);
                sizeRow.Children.Add(buttons);
                sizeRow.Children.Add(size);
                s.Children.Add(sizeRow);
                var pinchHint = Ui.Text("Pinch the page, or Ctrl + mouse wheel, to change the size.", 13, Theme.SubText, wrap: true);
                pinchHint.Margin = new Thickness(0, 6, 0, 0);
                s.Children.Add(pinchHint);

                s.Children.Add(Label("Font"));
                var fonts = new[] { "Original", "Georgia", "Palatino", "Charter", "Segoe UI", "Verdana" };
                var fontChips = new ChoiceChips(fonts, Math.Max(0, Array.IndexOf(fonts, _s.Font.Length == 0 ? "Original" : _s.Font)));
                fontChips.SelectionChanged += i => { _s.Font = i == 0 ? "" : fonts[i]; ApplyReading(); };
                s.Children.Add(fontChips);

                s.Children.Add(Label("Line spacing"));
                var spacings = new[] { 1.3, 1.55, 1.85 };
                int si = Array.FindIndex(spacings, v => Math.Abs(v - _s.LineSpacing) < 0.05);
                var sp = new ChoiceChips(new[] { "Compact", "Normal", "Relaxed" }, si >= 0 ? si : 1);
                sp.SelectionChanged += i => { _s.LineSpacing = spacings[i]; ApplyReading(); };
                s.Children.Add(sp);

                s.Children.Add(Label("Margins"));
                var margins = new ChoiceChips(new[] { "Narrow", "Normal", "Wide" }, Math.Clamp(_s.Margins, 0, 2));
                margins.SelectionChanged += i => { _s.Margins = i; ApplyReading(); };
                s.Children.Add(margins);

                var just = new DockPanel { Margin = new Thickness(0, 14, 0, 0) };
                var jt = new ToggleSwitch(_s.Justify);
                jt.Toggled += on => { _s.Justify = on; ApplyReading(); };
                DockPanel.SetDock(jt, Dock.Right);
                just.Children.Add(jt);
                just.Children.Add(Ui.Text("Justify text", 16, Theme.Text));
                s.Children.Add(just);
            }

            var layout = new ChoiceChips(new[] { "Pages", "Scroll" }, (pdf ? _s.PdfScroll : _s.Scroll) ? 1 : 0);
            if (!comic)
            {
                s.Children.Add(Label("Layout"));
                layout.SelectionChanged += i => { if (pdf) _s.PdfScroll = i == 1; else _s.Scroll = i == 1; ApplyReading(); };
                s.Children.Add(layout);
            }

            if (!pdf && !comic)
            {
                // Columns across a page (pages layout): Auto puts two side by side when the window is landscape and
                // wide enough, using the whole screen; a page turn moves by the whole spread.
                s.Children.Add(Label("Columns"));
                var cols = new ChoiceChips(new[] { "Auto", "1", "2", "3" }, Math.Clamp(_s.Columns, 0, 3));
                cols.SelectionChanged += i => { _s.Columns = i; if (_s.Scroll) { _s.Scroll = false; layout.Select(0, false); } ApplyReading(); };
                s.Children.Add(cols);
                var colHint = Ui.Text("Columns are used with the Pages layout. Auto shows two side by side when the window is wide and landscape.", 13, Theme.SubText, wrap: true);
                colHint.Margin = new Thickness(0, 6, 0, 0);
                s.Children.Add(colHint);
            }

            if (pdf && _view is PdfBookView pv)
            {
                var dark = new DockPanel { Margin = new Thickness(0, 14, 0, 0) };
                var dt = new ToggleSwitch(_s.PdfDark);
                dt.Toggled += on => { _s.PdfDark = on; ApplyReading(); };
                DockPanel.SetDock(dt, Dock.Right);
                dark.Children.Add(dt);
                dark.Children.Add(Ui.Text("Dark pages in the Dark and OLED themes", 16, Theme.Text, wrap: true));
                s.Children.Add(dark);
                s.Children.Add(Label("Zoom"));
                var zoom = new StackPanel { Orientation = Orientation.Horizontal };
                var zo = new GlassButton(G.ZoomOut, null) { Width = 56 };
                var zr = new GlassButton(null, "Fit") { Margin = new Thickness(10, 0, 10, 0) };
                var zi = new GlassButton(G.ZoomIn, null) { Width = 56 };
                AutomationProperties.SetName(zo, "Zoom out");
                AutomationProperties.SetName(zi, "Zoom in");
                AutomationProperties.SetName(zr, "Fit the page");
                zo.Click += () => pv.ZoomBy(1 / 1.25);
                zr.Click += pv.ZoomReset;
                zi.Click += () => pv.ZoomBy(1.25);
                zoom.Children.Add(zo);
                zoom.Children.Add(zr);
                zoom.Children.Add(zi);
                s.Children.Add(zoom);
                var hint = Ui.Text("Pinch, double-tap or Ctrl + mouse wheel to zoom.", 13, Theme.SubText, wrap: true);
                hint.Margin = new Thickness(0, 8, 0, 0);
                s.Children.Add(hint);
            }

            s.Children.Add(Label("Page turn"));
            var turn = new ChoiceChips(new[] { "Slide", "Curl", "None" }, Math.Clamp(_s.PageTurn, 0, 2));
            turn.SelectionChanged += i => { _s.PageTurn = i; ApplyReading(); };
            s.Children.Add(turn);
            var turnHint = Ui.Text("Swipe, tap the sides or use the arrow keys to turn. Used with the Pages layout.", 13, Theme.SubText, wrap: true);
            turnHint.Margin = new Thickness(0, 6, 0, 0);
            s.Children.Add(turnHint);
            ReadingAidOptions(s, done);

            var ok = new GlassButton(null, "Done", accent: true);
            ok.Click += () => done(true);
            s.Children.Add(SheetHost.Buttons(ok));
            return Kit.Scroller(s);
        }, 560);
        SaveSoon();
    }

    const string GuidedGlyph = "\uE8B3";
    GlassButton? _guidedBtn;

    /// <summary>The guided view (panel by panel) on or off: the top-bar button, G, and Aa › Guided view.</summary>
    void ToggleGuided()
    {
        if (_view is not ComicBookView cv) return;
        cv.SetGuided(!cv.Guided);
        StyleGuidedPill();
        SaveSoon();
        Toast(cv.Guided ? "Guided view: tap the right side, swipe or press → for the next panel" : "Guided view off: whole pages");
    }

    /// <summary>The top bar's Guided view pill: the accent fill while on, an outlined pill in the page's colours while off.</summary>
    void StyleGuidedPill()
    {
        if (_guidedBtn is not { } pill) return;
        bool on = _view is ComicBookView cv ? cv.Guided : _s.ComicGuided;
        pill.SetAccent(on);
        if (on) { pill.BorderThickness = new Thickness(0); return; }
        var fg = WebBookView.PageForeground(_s.PageTheme);
        pill.SetRest(Brushes.Transparent);
        pill.SetForeground(new SolidColorBrush(fg));
        pill.BorderBrush = new SolidColorBrush(Color.FromArgb(0x70, fg.R, fg.G, fg.B));
        pill.BorderThickness = new Thickness(1.5);
    }

    /// <summary>The first comic opened in the guided view: say what it is and how to drive it (once).</summary>
    void GuidedHintOnce()
    {
        if (_view is not ComicBookView { Guided: true } || _s.ComicGuidedHintShown) return;
        _s.ComicGuidedHintShown = true;
        SaveSoon();
        Toast("Guided view is on: the camera glides from panel to panel. Tap the right side, swipe or press → for the next one.", "Turn off", () =>
        {
            if (_view is ComicBookView { Guided: true }) ToggleGuided();
        });
    }

    static readonly string[] ComicFitNames = { "Fit screen", "Fit width", "Fit height", "Actual size" };

    /// <summary>The top bar's zoom button: the fits, zoom in and out, and the guided view, a tap away.</summary>
    void ComicFitMenu(FrameworkElement? anchor)
    {
        if (_view is not ComicBookView cv) return;
        var items = new List<MenuItemSpec>();
        for (int i = 0; i < ComicFitNames.Length; i++)
        {
            int fit = i;
            items.Add(new(_s.ComicFit == fit && !cv.Guided ? Glyph.Check : " ", ComicFitNames[i], () =>
            {
                _s.ComicFit = fit;
                if (cv.Guided) { cv.SetGuided(false); StyleGuidedPill(); }
                ApplyReading();
            }));
        }
        items.Add(new(G.ZoomIn, "Zoom in", () => cv.ZoomBy(1.4), Hint: "Ctrl +"));
        items.Add(new(G.ZoomOut, "Zoom out", () => cv.ZoomBy(1 / 1.4), Hint: "Ctrl −"));
        items.Add(new(G.Refresh, "Back to the whole page", cv.ResetZoom, Hint: "Ctrl 0"));
        items.Add(new(cv.Guided ? Glyph.Check : GuidedGlyph, "Guided view (panel by panel)", ToggleGuided, Hint: "G"));
        ShowMenu(items, anchor, "Zoom and fit");
    }

    /// <summary>The comic options in "Aa": fit, guided view, one or two pages, right to left.</summary>
    void ComicOptions(StackPanel s)
    {
        s.Children.Add(Label("Fit"));
        var fit = new ChoiceChips(new[] { "Screen", "Width", "Height", "Actual size" }, Math.Clamp(_s.ComicFit, 0, 3));
        fit.SelectionChanged += i => { _s.ComicFit = i; ApplyReading(); };
        s.Children.Add(fit);
        var zoomHint = Ui.Text("Pinch (on the screen or a touchpad), double-tap or Ctrl + mouse wheel to zoom; drag to move around.", 13, Theme.SubText, wrap: true);
        zoomHint.Margin = new Thickness(0, 6, 0, 0);
        s.Children.Add(zoomHint);
        var guided = new DockPanel { Margin = new Thickness(0, 14, 0, 0) };
        var gs = new ToggleSwitch(_s.ComicGuided);
        // What the guided view found on this page and whether the camera is moving (and if not, why).
        var diag = Ui.Text("", 13, P.AccentInk, FontWeights.SemiBold, wrap: true);
        diag.Margin = new Thickness(0, 8, 0, 0);
        void UpdateDiag() { if (_view is ComicBookView dv) diag.Text = dv.GuidedDiagnostic; }
        UpdateDiag();
        if (_view is ComicBookView watched)
        {
            Action onMoved = UpdateDiag;
            watched.Moved += onMoved;
            diag.Unloaded += (_, _) => watched.Moved -= onMoved;
        }
        gs.Toggled += on => { _s.ComicGuided = on; ApplyReading(); StyleGuidedPill(); UpdateDiag(); };
        DockPanel.SetDock(gs, Dock.Right);
        guided.Children.Add(gs);
        var gtext = new StackPanel();
        gtext.Children.Add(Ui.Text("Guided view (panel by panel)", 16, Theme.Text));
        gtext.Children.Add(Ui.Text("The camera glides from panel to panel, then on to the next page. Pages whose panels can't be told apart are shown in parts, in reading order.", 13, Theme.SubText, wrap: true));
        guided.Children.Add(gtext);
        s.Children.Add(guided);
        s.Children.Add(diag);
        // The guided camera: how quickly it moves, and the slow drift on big panels (Reduce motion: quick fades instead).
        var camLabel = Ui.Text("Camera", 14, Theme.SubText, FontWeights.SemiBold);
        camLabel.Margin = new Thickness(0, 10, 0, 2);
        s.Children.Add(camLabel);
        double[] camMs = { 900, 750, 600 };
        int camAt = Array.IndexOf(camMs, Arctolite.Core.Apps.Reader.GuidedCamera.ClampMoveMs(_s.ComicCameraMs));
        var cam = new ChoiceChips(new[] { "Gentle", "Normal", "Quick" }, camAt < 0 ? 1 : camAt);
        cam.SelectionChanged += i => { _s.ComicCameraMs = camMs[i]; SaveSoon(); };
        s.Children.Add(cam);
        var drift = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        var ds = new ToggleSwitch(_s.ComicDrift);
        ds.Toggled += on => { _s.ComicDrift = on; SaveSoon(); };
        DockPanel.SetDock(ds, Dock.Right);
        drift.Children.Add(ds);
        var dtext = new StackPanel();
        dtext.Children.Add(Ui.Text("Slow drift on big panels", 16, Theme.Text));
        dtext.Children.Add(Ui.Text("A gentle push in while you read a large panel. With Reduce motion on, panels change with a quick fade instead.", 13, Theme.SubText, wrap: true));
        drift.Children.Add(dtext);
        s.Children.Add(drift);
        s.Children.Add(Label("Pages"));
        var two = new ChoiceChips(new[] { "Auto", "One", "Two" }, Math.Clamp(_s.ComicSpreads, 0, 2));
        two.SelectionChanged += i => { _s.ComicSpreads = i; ApplyReading(); };
        s.Children.Add(two);
        var hint = Ui.Text("Auto shows two pages side by side when the window is landscape (the cover and double-page spreads stay on their own).", 13, Theme.SubText, wrap: true);
        hint.Margin = new Thickness(0, 6, 0, 0);
        s.Children.Add(hint);
        var rtl = new DockPanel { Margin = new Thickness(0, 14, 0, 0) };
        var rt = new ToggleSwitch(_s.ComicRtl);
        rt.Toggled += on => { _s.ComicRtl = on; ApplyReading(); };
        DockPanel.SetDock(rt, Dock.Right);
        rtl.Children.Add(rt);
        rtl.Children.Add(Ui.Text("Right to left (manga)", 16, Theme.Text));
        s.Children.Add(rtl);
    }

    static TextBlock Label(string text)
    {
        var t = Ui.Text(text, 15, Theme.SubText, FontWeights.SemiBold);
        t.Margin = new Thickness(0, 16, 0, 4);
        return t;
    }

    void ApplyReading()
    {
        if (_view is null) return;
        Look(ReadingLook());
        if (_view is PdfBookView { Highlighting: true } hp && _s.PdfScroll) { hp.Highlighting = false; UpdateHighlighterButton(); }
        _view.Apply(_s);
        // The page layout chosen while auto-scrolling: auto-scroll stops.
        if (Auto is { AutoScrolling: true } au && (_view is PdfBookView ? !_s.PdfScroll : !_s.Scroll))
        {
            au.SetAuto(false, au.AutoSpeed, false);
            au.AutoChanged -= OnAutoChanged;
            ShowAutoBar(false);
            _autoRestorePaged = false;
        }
        ColorReadingChrome();
        SaveSoon();
    }

    // ───────── settings ─────────

    async void ShowSettings()
    {
        await Sheets.Show<bool?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("Reader Settings"));
            s.Children.Add(Label("Library look"));
            var look = new LookChooser(_s.Look);
            look.Chosen += l => { _s.Look = l; Look(_s.Look); SaveSoon(); };
            s.Children.Add(look);
            s.Children.Add(Label("Reading theme"));
            var theme = new ChoiceChips(ThemeNames, Math.Max(0, Array.IndexOf(ThemeOrder, _s.Theme)));
            theme.SelectionChanged += i => { _s.Theme = ThemeOrder[i]; SaveSoon(); };
            s.Children.Add(theme);
            var note = Ui.Text("Font, size, spacing, margins and page layout are in the “Aa” button while reading. Scanned PDFs without a text layer can't be searched.", 13, Theme.SubText, wrap: true);
            note.Margin = new Thickness(0, 14, 0, 0);
            s.Children.Add(note);
            SyncSettings(s);
            if (_s.Folders.Count > 0)
            {
                s.Children.Add(Label("Folders added"));
                foreach (var f in _s.Folders.ToList())
                {
                    var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
                    var rescan = new GlassButton(G.Refresh, null) { Width = 44, Height = 44, MinWidth = 44, MinHeight = 44 };
                    AutomationProperties.SetName(rescan, "Look for new books in " + f);
                    rescan.Click += async () => { int n = await _lib.AddFolderAsync(f); Toast(n == 0 ? "No new books" : $"Added {n} book{(n == 1 ? "" : "s")}"); };
                    DockPanel.SetDock(rescan, Dock.Right);
                    row.Children.Add(rescan);
                    row.Children.Add(Ui.Text(f, 14, Theme.Text));
                    s.Children.Add(row);
                }
            }
            var ok = new GlassButton(null, "Done", accent: true);
            ok.Click += () => done(true);
            s.Children.Add(SheetHost.Buttons(ok));
            return Kit.Scroller(s);
        }, 540);
    }

    void SaveSoon() { _saveTimer.Stop(); _saveTimer.Start(); }

    // ───────── keyboard ─────────

    void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Handled || Sheets.IsOpen || Menu.IsOpen) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        if (!IsReading)
        {
            if (ctrl && key == Key.O) { AddBooks(); e.Handled = true; }
            return;
        }
        // The ePub page handles its own arrow keys while it has the keyboard.
        bool webHasKeys = _view is WebBookView wv && wv.IsKeyboardFocusWithin;
        if (ctrl && key == Key.F) { ShowSearch(); e.Handled = true; }
        else if (ctrl && key == Key.T) { ShowContents(); e.Handled = true; }
        else if (ctrl && key == Key.D) { ToggleBookmark(); e.Handled = true; }
        else if (ctrl && key == Key.H && _view is PdfBookView) { ToggleHighlighter(); e.Handled = true; }
        else if (key == Key.Escape && Notable is { HasSelection: true } sel) { sel.ClearSelection(); e.Handled = true; }
        else if (_view is ComicBookView zc && ctrl && key is Key.OemPlus or Key.Add) { zc.ZoomBy(1.25); e.Handled = true; }
        else if (_view is ComicBookView zo && ctrl && key is Key.OemMinus or Key.Subtract) { zo.ZoomBy(1 / 1.25); e.Handled = true; }
        else if (_view is ComicBookView zr && ctrl && key is Key.D0 or Key.NumPad0) { zr.ResetZoom(); e.Handled = true; }
        else if (_view is ComicBookView && !ctrl && key == Key.G && Keyboard.FocusedElement is not TextBox) { ToggleGuided(); e.Handled = true; }
        else if (ctrl && key is Key.OemPlus or Key.Add) { Bigger(1); e.Handled = true; }
        else if (ctrl && key is Key.OemMinus or Key.Subtract) { Bigger(-1); e.Handled = true; }
        else if (ctrl && key is Key.D0 or Key.NumPad0) { if (_view is PdfBookView p) p.ZoomReset(); else { _s.FontSize = 20; ApplyReading(); } e.Handled = true; }
        else if (key == Key.Escape) { if (_chrome) ShowChrome(false); else CloseBook(); e.Handled = true; }
        else if (!webHasKeys && Keyboard.FocusedElement is not TextBox)
        {
            if (key == Key.Back || (key == Key.Left && Keyboard.Modifiers == ModifierKeys.Alt)) { CloseBook(); e.Handled = true; }
            else if (_view is ComicBookView cv && (key is Key.PageDown or Key.Down || (key == Key.Space && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))) && cv.ScrollStep(1)) e.Handled = true;
            else if (_view is ComicBookView cu && (key is Key.PageUp or Key.Up || (key == Key.Space && Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))) && cu.ScrollStep(-1)) e.Handled = true;
            else if (_view is ComicBookView { } rv && _s.ComicRtl && key is Key.Left or Key.Right) { if (key == Key.Left) rv.Next(); else rv.Prev(); e.Handled = true; }
            else if (key is Key.Right or Key.PageDown or Key.Down || (key == Key.Space && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))) { _view!.Next(); e.Handled = true; }
            else if (key is Key.Left or Key.PageUp or Key.Up or Key.Space) { _view!.Prev(); e.Handled = true; }
            else if (key == Key.Home) { _view!.GoToProgress(0); e.Handled = true; }
            else if (key == Key.End) { _view!.GoToProgress(1); e.Handled = true; }
        }
    }

    /// <summary>A pinch or Ctrl + wheel over an ePub page: the text size scaled (at least one step), pages laid out again.</summary>
    void ScaleText(double factor)
    {
        if (_view is not WebBookView || Math.Abs(factor - 1) < 0.01) return;
        int old = _s.FontSize;
        int size = (int)Math.Round(old * factor);
        if (size == old) size += factor > 1 ? 1 : -1;
        size = Math.Clamp(size, 12, 44);
        if (size == old) return;
        _s.FontSize = size;
        ApplyReading();
        Toast($"Text size {size}");
    }

    void Bigger(int dir)
    {
        if (_view is PdfBookView p) { p.ZoomBy(dir > 0 ? 1.2 : 1 / 1.2); return; }
        _s.FontSize = Math.Clamp(_s.FontSize + dir, 12, 44);
        ApplyReading();
    }
}
