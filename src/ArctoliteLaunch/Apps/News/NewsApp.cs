using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Arctolite.Core.Apps.News;
using Arctolite.Services;

namespace Arctolite.UI.Apps.News;

/// <summary>Arctolite News: an Inoreader-style reader for RSS, Atom and JSON feeds.</summary>
public static class NewsApp
{
    public static ArctoliteAppInfo Info => ArctoliteApps.Get("news");

    /// <summary>
    /// Opens a window (inside Arctolite). The argument can be an OPML file to import or
    /// a feed / website address to subscribe to.
    /// </summary>
    public static void Open(string? arg)
    {
        NewsStore.RefreshIfStale();
        var w = new NewsWindow();
        w.Show();
        w.Activate();
        if (!string.IsNullOrWhiteSpace(arg)) w.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => w.HandleArgument(arg));
    }

    internal static AppLook ParseLook(string? s) => Looks.Parse(s);

    /// <summary>The look a new window starts with (a saved Frosted or Gray, no longer offered, is "match Windows").</summary>
    internal static AppLook StartLook()
    {
        var s = NewsStore.Shared.Settings;
        Looks.Migrate(s);
        return ParseLook(s.Look);
    }

    /// <summary>"5m", "3h", "Yesterday", "Mon", "4 Dec".</summary>
    internal static string Ago(DateTimeOffset when)
    {
        var d = DateTimeOffset.Now - when;
        if (d.TotalMinutes < 1) return "now";
        if (d.TotalMinutes < 60) return $"{(int)d.TotalMinutes}m";
        if (d.TotalHours < 24) return $"{(int)d.TotalHours}h";
        var local = when.LocalDateTime;
        if (local.Date == DateTime.Today.AddDays(-1)) return "Yesterday";
        if (d.TotalDays < 7) return local.ToString("ddd");
        return local.Year == DateTime.Now.Year ? local.ToString("d MMM") : local.ToString("d MMM yyyy");
    }
}

sealed class NewsWindow : AppWindow
{
    enum ViewKind { All, Unread, Starred, ReadLater, Folder, Feed }

    static NewsStore S => NewsStore.Shared;
    NewsSettings Cfg => S.Settings;

    ViewKind _kind = ViewKind.All;
    string? _key; // folder name or feed id
    string _query = "";

    readonly Grid _layout = new();
    readonly Border _side = new();
    readonly StackPanel _sideList = new() { Margin = new Thickness(10, 4, 10, 24) };
    readonly ScrollViewer _sideScroll;
    readonly Grid _drawer = new() { Visibility = Visibility.Collapsed };
    readonly Grid _main = new();
    readonly GlassTextBox _search = new("Search stories");
    readonly Border _searchRow = new() { Visibility = Visibility.Collapsed, Padding = new Thickness(16, 0, 16, 8) };
    readonly ScrollViewer _listScroll;
    readonly WrapPanel _cards = new() { Margin = new Thickness(12, 0, 12, 24) };
    readonly StackPanel _rows = new() { Margin = new Thickness(12, 0, 12, 24) };
    readonly StackPanel _listHost = new();
    readonly Border _pull = new();
    readonly Border _empty = new() { Visibility = Visibility.Collapsed };
    readonly TextBlock _viewTitle;
    readonly TextBlock _viewSub;
    readonly Grid _reader = new() { Visibility = Visibility.Collapsed };
    readonly HtmlView _html;
    readonly StackPanel _readerTools = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock _readerFeed = new();
    ScrollViewer _readerToolsScroll = null!;
    GlassButton? _refreshButton, _sideButton, _moreButton, _sizeButton;
    RefreshGate _refresh = null!; // 3.18: shared ticker, battery/metered/visibility rules (UI/RefreshGate.cs)
    readonly DispatcherTimer _scrollCheck = new() { Interval = TimeSpan.FromMilliseconds(250) };

    List<Article> _items = new();
    int _shown;
    readonly Dictionary<string, ArticleRow> _rowsById = new();
    Article? _open;
    bool _readerFull; // showing the page's own text instead of the feed's
    string? _fullHtml;
    bool _narrow;
    DateTime _lastRefresh = DateTime.MinValue;

    public NewsWindow() : base(NewsApp.Info, NewsApp.StartLook(), 1240, 820)
    {
        RegisterContext(() => _open is { Link: { } cl } ca && Uri.TryCreate(cl, UriKind.Absolute, out var cu) ? new AppContextInfo { CurrentUrl = cu, Description = "“" + ca.Title + "”" } : null); // Ask AI / Send to
        _html = new HtmlView(AppHost.DataDir(NewsApp.Info)) { AllowRemote = true };
        _viewTitle = Ui.Text("", 24, P.Text, FontWeights.Bold);
        _viewTitle.FontFamily = Theme.DisplayFont;
        _viewSub = Ui.Text("", 13, P.SubText);
        _sideScroll = new ScrollViewer { Content = _sideList, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly };
        _sideScroll.ManipulationBoundaryFeedback += (_, e) => e.Handled = true;
        _listHost.Children.Add(_pull);
        _listScroll = new ScrollViewer { Content = _listHost, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, PanningMode = PanningMode.VerticalOnly, Focusable = false };
        var pull = new PullToRefresh(_listScroll, _pull, P.SubText);
        pull.Refresh += () => _ = RefreshAll(true);
        _listScroll.ScrollChanged += (_, e) =>
        {
            if (e.VerticalOffset + e.ViewportHeight > e.ExtentHeight - 900) AppendMore(40);
            if (e.ViewportWidthChange != 0) LayoutCards();
            if (Cfg.MarkReadOnScroll && e.VerticalChange > 0) { _scrollCheck.Stop(); _scrollCheck.Start(); }
        };
        _scrollCheck.Tick += (_, _) => { _scrollCheck.Stop(); MarkScrolledPast(); };

        BuildActions();
        BuildLayout();
        BuildReader();
        WirePinch();

        _search.Box.TextChanged += (_, _) => { _query = _search.Text.Trim(); RenderList(); };
        _search.Box.KeyDown += (_, e) => { if (e.Key == Key.Escape) { ToggleSearch(false); e.Handled = true; } };

        S.Changed += OnStoreChanged;
        S.RefreshStateChanged += OnRefreshState;
        LookChanged += Rebuild;
        Sheets.AllClosed += ThawIfIdle;
        Menu.Closed += ThawIfIdle;
        SizeChanged += (_, _) => { UpdateNarrow(); LayoutCards(); };
        PreviewKeyDown += OnKey;
        Closed += (_, _) =>
        {
            S.Changed -= OnStoreChanged;
            S.RefreshStateChanged -= OnRefreshState;
            _refresh.Stop();
            _html.DisposeView();
            S.SaveNow();
        };
        // Activated or seen again with stale stories: refresh (as in 3.17; on saver/metered "stale" is ×4 longer).
        _refresh = new RefreshGate(this, Arctolite.Core.Power.RefreshKind.Normal,
            () => Cfg.RefreshMinutes > 0 ? TimeSpan.FromMinutes(Cfg.RefreshMinutes) : null,
            () => _lastRefresh == DateTime.MinValue ? DateTimeOffset.MinValue : new DateTimeOffset(_lastRefresh),
            () => { if (S.Feeds.Count > 0) _ = RefreshAll(false); });
        SetupTimer();
        SetupDrop();
        RenderSidebar();
        RenderList();
    }

    // ───────── layout ─────────

    void BuildActions()
    {
        Actions.Children.Clear();
        Leading.Children.Clear();
        _sideButton = IconButton("\uE700", "Show feeds", () => ToggleDrawer(_drawer.Visibility != Visibility.Visible));
        _sideButton.Visibility = _narrow ? Visibility.Visible : Visibility.Collapsed;
        _sideButton.Margin = new Thickness(0, 0, 10, 0);
        Leading.Children.Add(_sideButton);
        AddAction(Glyph.Search, "Search (Ctrl+F)", () => ToggleSearch(_searchRow.Visibility != Visibility.Visible));
        AddAction(Glyph.Add, "Add feeds (Ctrl+N)", () => _ = AddSheet());
        _refreshButton = AddAction(Glyph.Refresh, "Refresh (F5)", () => _ = RefreshAll(true));
        _sizeButton = AddAction("\uE8A9", "Card size (pinch the feed, or Ctrl + wheel)", () => SizeMenu(_sizeButton));
        AddAction("\uE8FB", "Mark all as read (Shift+A)", () => _ = MarkAllRead());
        _moreButton = AddAction(Glyph.More, "More", () => MoreMenu(_moreButton));
    }

    void BuildLayout()
    {
        _layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(290) });
        _layout.ColumnDefinitions.Add(new ColumnDefinition());
        _side.Child = _sideScroll;
        _side.BorderBrush = P.Line;
        _side.BorderThickness = new Thickness(0, 0, 1, 0);

        _main.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _main.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _main.RowDefinitions.Add(new RowDefinition());
        var head = new StackPanel { Margin = new Thickness(26, 4, 16, 10) };
        head.Children.Add(_viewTitle);
        head.Children.Add(_viewSub);
        _main.Children.Add(head);
        _searchRow.Child = _search;
        Grid.SetRow(_searchRow, 1);
        _main.Children.Add(_searchRow);
        Grid.SetRow(_listScroll, 2);
        _main.Children.Add(_listScroll);
        Grid.SetRow(_empty, 2);
        _main.Children.Add(_empty);
        Grid.SetColumn(_main, 1);
        _layout.Children.Add(_main);

        // The narrow-window drawer: the sidebar slides over the list.
        var dim = new Border { Background = new SolidColorBrush(Color.FromArgb(0x66, 0, 0, 0)) };
        dim.MouseDown += (_, e) => { e.Handled = true; ToggleDrawer(false); };
        dim.TouchDown += (_, e) => { e.Handled = true; ToggleDrawer(false); };
        _drawer.Children.Add(dim);
        Grid.SetColumnSpan(_drawer, 2);
        _layout.Children.Add(_drawer);

        Body.Children.Add(_layout);
        Body.Children.Add(_reader);
        UpdateNarrow(force: true);
    }

    void UpdateNarrow(bool force = false)
    {
        bool narrow = ActualWidth > 0 && ActualWidth < 880;
        if (narrow == _narrow && !force) return;
        _narrow = narrow;
        if (_side.Parent is Panel old) old.Children.Remove(_side);
        if (narrow)
        {
            _layout.ColumnDefinitions[0].Width = new GridLength(0);
            _side.Width = 300;
            _side.HorizontalAlignment = HorizontalAlignment.Left;
            _side.Background = P.Solid;
            _drawer.Children.Add(_side);
        }
        else
        {
            _layout.ColumnDefinitions[0].Width = new GridLength(290);
            _side.Width = double.NaN;
            _side.Background = Brushes.Transparent;
            Grid.SetColumn(_side, 0);
            _layout.Children.Insert(0, _side);
            _drawer.Visibility = Visibility.Collapsed;
        }
        if (_sideButton is not null) _sideButton.Visibility = narrow ? Visibility.Visible : Visibility.Collapsed;
    }

    void ToggleDrawer(bool open)
    {
        if (!_narrow) return;
        _drawer.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        if (open) Anim.FadeIn(_drawer, 140);
    }

    void Rebuild()
    {
        _side.BorderBrush = P.Line;
        if (_narrow) _side.Background = P.Solid;
        _viewTitle.Foreground = P.Text;
        _viewSub.Foreground = P.SubText;
        BuildActions();
        BuildReaderTools();
        RenderSidebar();
        RenderList(keepScroll: true);
        if (_open is not null) _ = ShowArticle(_open, keepMode: true);
    }

    void ToggleSearch(bool on)
    {
        _searchRow.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (on) Dispatcher.BeginInvoke(DispatcherPriority.Input, () => { _search.Box.Focus(); _search.Box.SelectAll(); });
        else if (_query.Length > 0) { _search.Text = ""; _query = ""; RenderList(); }
    }

    void SetupTimer() => _refresh.Restart();

    // ───────── sidebar ─────────

    void RenderSidebar()
    {
        _sideList.Children.Clear();
        int unreadAll = S.AllArticles.Count(a => !a.Read && !S.Hidden(a));
        _sideList.Children.Add(SideRow("\uE8A9", "All articles", unreadAll, _kind == ViewKind.All, () => Select(ViewKind.All, null)));
        _sideList.Children.Add(SideRow("\uE715", "Unread", unreadAll, _kind == ViewKind.Unread, () => Select(ViewKind.Unread, null)));
        _sideList.Children.Add(SideRow(Glyph.StarFill, "Starred", S.AllArticles.Count(a => a.Starred), _kind == ViewKind.Starred, () => Select(ViewKind.Starred, null)));
        _sideList.Children.Add(SideRow("\uE7BC", "Read later", S.AllArticles.Count(a => a.ReadLater), _kind == ViewKind.ReadLater, () => Select(ViewKind.ReadLater, null)));

        if (S.Feeds.Count == 0 && !S.FolderNames.Any())
        {
            var hint = Text("No feeds yet. Tap + to add a site, pick popular feeds or import an OPML file.", 13, sub: true, wrap: true);
            hint.Margin = new Thickness(12, 18, 12, 0);
            _sideList.Children.Add(hint);
            return;
        }
        var label = Text("FEEDS", 12, sub: true, weight: FontWeights.SemiBold);
        label.Margin = new Thickness(14, 18, 0, 6);
        _sideList.Children.Add(label);

        foreach (var folder in S.FolderNames.ToList())
        {
            var feeds = S.Feeds.Where(f => string.Equals(f.Folder, folder, StringComparison.CurrentCultureIgnoreCase)).OrderBy(f => f.DisplayName, StringComparer.CurrentCultureIgnoreCase).ToList();
            bool collapsed = Cfg.Collapsed.Contains(folder);
            int unread = feeds.Sum(f => S.UnreadCount(f.Id));
            var row = SideRow(collapsed ? "\uE76C" : "\uE70D", folder, unread, _kind == ViewKind.Folder && _key == folder, () => Select(ViewKind.Folder, folder), menu: anchor => FolderMenu(folder, anchor), glyphClick: () =>
            {
                if (!Cfg.Collapsed.Remove(folder)) Cfg.Collapsed.Add(folder);
                S.MarkDirty(settings: true);
                RenderSidebar();
            });
            _sideList.Children.Add(row);
            if (collapsed) continue;
            foreach (var f in feeds) _sideList.Children.Add(FeedRow(f, indent: true));
        }
        foreach (var f in S.Feeds.Where(f => string.IsNullOrWhiteSpace(f.Folder)).OrderBy(f => f.DisplayName, StringComparer.CurrentCultureIgnoreCase))
            _sideList.Children.Add(FeedRow(f, indent: false));
    }

    FrameworkElement FeedRow(Subscription f, bool indent)
    {
        var row = SideRow(null, f.DisplayName, S.UnreadCount(f.Id), _kind == ViewKind.Feed && _key == f.Id, () => Select(ViewKind.Feed, f.Id),
            menu: anchor => FeedMenu(f, anchor), icon: FeedIcon(f), error: f.Error);
        row.Margin = new Thickness(indent ? 22 : 0, 0, 0, 2);
        return row;
    }

    static FrameworkElement FeedIcon(Subscription f)
    {
        if (!Uri.TryCreate(f.SiteUrl ?? f.Url, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https")) u = null;
        var name = f.DisplayName;
        var letter = name.Trim().FirstOrDefault(char.IsLetterOrDigit);
        int hue = (int)((uint)StringComparer.OrdinalIgnoreCase.GetHashCode(f.Url) % 360);
        var square = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(6), Background = new SolidColorBrush(FromHue(hue, 0.55, 0.5)) };
        var t = Ui.Text(letter == default ? "•" : char.ToUpperInvariant(letter).ToString(), 12, Brushes.White, FontWeights.Bold);
        t.HorizontalAlignment = HorizontalAlignment.Center;
        square.Child = t;
        var img = new Image { Width = 22, Height = 22, Stretch = Stretch.UniformToFill };
        var g = new Grid { Width = 22, Height = 22 };
        g.Children.Add(square);
        g.Children.Add(img);
        if (u is not null)
        {
            var url = f.IconUrl is { Length: > 0 } icon && !icon.EndsWith(".svg", StringComparison.OrdinalIgnoreCase) ? icon : $"{u.Scheme}://{u.Host}/favicon.ico";
            _ = LoadIcon(img, square, url);
        }
        return g;
    }

    /// <summary>Site icons already tried this session (null: the site has none we can show), so redraws don't ask again.</summary>
    static readonly Dictionary<string, System.Windows.Media.Imaging.BitmapSource?> Icons = new();

    static async Task LoadIcon(Image img, Border fallback, string url)
    {
        if (!Icons.TryGetValue(url, out var bmp))
        {
            Icons[url] = null;
            bmp = await RemoteImages.Load(url, 44);
            if (bmp is not null && bmp.PixelWidth < 8) bmp = null;
            Icons[url] = bmp;
        }
        if (bmp is null) return;
        img.Source = bmp;
        fallback.Visibility = Visibility.Hidden;
    }

    static Color FromHue(double h, double s, double l)
    {
        double c = (1 - Math.Abs(2 * l - 1)) * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = l - c / 2;
        (double r, double g, double b) = h switch { < 60 => (c, x, 0.0), < 120 => (x, c, 0.0), < 180 => (0.0, c, x), < 240 => (0.0, x, c), < 300 => (x, 0.0, c), _ => (c, 0.0, x) };
        return Color.FromRgb((byte)((r + m) * 255), (byte)((g + m) * 255), (byte)((b + m) * 255));
    }

    Border SideRow(string? glyph, string text, int count, bool selected, Action click, Action<FrameworkElement>? menu = null, FrameworkElement? icon = null, Action? glyphClick = null, string? error = null)
    {
        var g = new Grid { MinHeight = 44 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        FrameworkElement lead = icon ?? Ui.Icon(glyph ?? "", 16, selected ? P.AccentInk : P.SubText);
        lead.HorizontalAlignment = HorizontalAlignment.Left;
        lead.VerticalAlignment = VerticalAlignment.Center;
        if (glyphClick is not null)
        {
            var hit = new Border { Background = Brushes.Transparent, Child = lead, Width = 36, Height = 44, Cursor = Cursors.Hand };
            hit.MouseLeftButtonUp += (_, e) => { e.Handled = true; glyphClick(); };
            AutomationProperties.SetName(hit, "Open or close folder");
            lead = hit;
        }
        g.Children.Add(lead);
        var name = Ui.Text(text, 15, P.Text, selected ? FontWeights.SemiBold : FontWeights.Normal);
        Grid.SetColumn(name, 1);
        g.Children.Add(name);
        if (error is not null)
        {
            var warn = Ui.Icon("\uE7BA", 13, new SolidColorBrush(Color.FromRgb(0xFF, 0x9F, 0x0A)));
            warn.ToolTip = error;
            warn.Margin = new Thickness(6, 0, 0, 0);
            Grid.SetColumn(warn, 2);
            g.Children.Add(warn);
        }
        else if (count > 0)
        {
            var c = Ui.Text(count > 9999 ? "9999+" : count.ToString(), 13, P.SubText);
            c.Margin = new Thickness(8, 0, 4, 0);
            Grid.SetColumn(c, 2);
            g.Children.Add(c);
        }
        var b = new Border
        {
            Child = g, CornerRadius = new CornerRadius(12), Padding = new Thickness(8, 0, 8, 0), Margin = new Thickness(0, 0, 0, 2), Cursor = Cursors.Hand,
            Background = selected ? Theme.AccentSoft : Brushes.Transparent, Focusable = true, FocusVisualStyle = null,
        };
        AutomationProperties.SetName(b, count > 0 ? $"{text}, {count}" : text);
        b.MouseEnter += (_, e) => { if (!selected && !Ui.FromTouch(e)) b.Background = P.CardHover; };
        b.MouseLeave += (_, _) => { if (!selected) b.Background = Brushes.Transparent; };
        bool held = false;
        b.MouseLeftButtonUp += (_, e) => { e.Handled = true; if (held) { held = false; return; } click(); };
        b.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space) { e.Handled = true; click(); } };
        if (menu is not null)
        {
            b.MouseRightButtonUp += (_, e) => { e.Handled = true; menu(b); };
            var hold = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(550) };
            hold.Tick += (_, _) => { hold.Stop(); held = true; menu(b); };
            Point start = default;
            b.PreviewTouchDown += (_, e) => { held = false; start = e.GetTouchPoint(b).Position; hold.Start(); };
            b.PreviewTouchMove += (_, e) => { if ((e.GetTouchPoint(b).Position - start).Length > 10) hold.Stop(); };
            b.PreviewTouchUp += (_, _) => hold.Stop();
            b.TouchLeave += (_, _) => hold.Stop();
        }
        return b;
    }

    void Select(ViewKind kind, string? key)
    {
        _kind = kind;
        _key = key;
        CloseReader();
        ToggleDrawer(false);
        RenderSidebar();
        RenderList();
        _listScroll.ScrollToTop();
    }

    // ───────── the story list ─────────

    string ViewName => _kind switch
    {
        ViewKind.Unread => "Unread",
        ViewKind.Starred => "Starred",
        ViewKind.ReadLater => "Read later",
        ViewKind.Folder => _key ?? "Folder",
        ViewKind.Feed => S.Feed(_key ?? "")?.DisplayName ?? "Feed",
        _ => "All articles",
    };

    List<Article> ComputeItems()
    {
        IEnumerable<Article> src = _kind switch
        {
            ViewKind.Folder => S.Feeds.Where(f => string.Equals(f.Folder, _key, StringComparison.CurrentCultureIgnoreCase)).SelectMany(f => S.ArticlesOf(f.Id)),
            ViewKind.Feed => S.ArticlesOf(_key ?? ""),
            _ => S.AllArticles,
        };
        src = src.Where(a => !S.Hidden(a));
        src = _kind switch
        {
            ViewKind.Unread => src.Where(a => !a.Read),
            ViewKind.Starred => src.Where(a => a.Starred),
            ViewKind.ReadLater => src.Where(a => a.ReadLater),
            ViewKind.Folder or ViewKind.Feed when Cfg.UnreadOnly => src.Where(a => !a.Read),
            _ => src,
        };
        if (_query.Length > 0) src = src.Where(a => NewsMerge.MatchesSearch(a, _query, S.Feed(a.FeedId)?.DisplayName));
        return (Cfg.OldestFirst ? src.OrderBy(a => a.Published) : src.OrderByDescending(a => a.Published)).ToList();
    }

    void RenderList(bool keepScroll = false)
    {
        double offset = _listScroll.VerticalOffset;
        _items = ComputeItems();
        _shown = 0;
        _rowsById.Clear();
        _cards.Children.Clear();
        _rows.Children.Clear();
        while (_listHost.Children.Count > 1) _listHost.Children.RemoveAt(1);
        _listHost.Children.Add(Cfg.Compact ? _rows : _cards);
        _builtSize = SizeIndex;
        _viewTitle.Text = _query.Length > 0 ? $"“{_query}”" : ViewName;
        UpdateCounts();
        if (_items.Count == 0) { ShowEmpty(); return; }
        _empty.Visibility = Visibility.Collapsed;
        _listScroll.Visibility = Visibility.Visible;
        AppendMore(keepScroll ? Math.Max(60, (int)(offset / 110) + 30) : 60);
        if (keepScroll && offset > 0) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => _listScroll.ScrollToVerticalOffset(offset));
    }

    void ShowEmpty()
    {
        _listScroll.Visibility = Visibility.Collapsed;
        _empty.Visibility = Visibility.Visible;
        var s = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 520, Margin = new Thickness(24) };
        _empty.Child = s;
        void Line(string glyph, string title, string sub)
        {
            var icon = Ui.Icon(glyph, 44, P.SubText);
            icon.Margin = new Thickness(0, 0, 0, 14);
            s.Children.Add(icon);
            var t = Text(title, 22, weight: FontWeights.SemiBold);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            s.Children.Add(t);
            var d = Text(sub, 15, sub: true, wrap: true);
            d.TextAlignment = TextAlignment.Center;
            d.HorizontalAlignment = HorizontalAlignment.Center;
            d.Margin = new Thickness(0, 8, 0, 18);
            s.Children.Add(d);
        }
        if (S.Feeds.Count == 0)
        {
            Line("\uE789", "Follow your favourite sites", "Add a website or feed address, pick from popular feeds, or bring your subscriptions from another reader (OPML file — or drop it here).");
            GlassButton Big(string glyph, string text, bool accent, Func<Task> act)
            {
                var b = new GlassButton(glyph, text, accent: accent) { Margin = new Thickness(0, 0, 0, 10), MinWidth = 260 };
                b.Click += () => _ = act();
                s.Children.Add(b);
                return b;
            }
            Big(Glyph.Add, "Add a site or feed", true, () => AddSheet());
            Big(Glyph.StarFill, "Popular feeds", false, PopularSheet);
            Big("\uE8B5", "Import OPML or XML file", false, ImportOpml);
            return;
        }
        if (_query.Length > 0) Line(Glyph.Search, "No matches", "Nothing in this view mentions “" + _query + "”.");
        else switch (_kind)
        {
            case ViewKind.Starred: Line(Glyph.Star, "No starred stories", "Star a story to keep it here (starred stories are never cleaned up)."); break;
            case ViewKind.ReadLater: Line("\uE7BC", "Nothing saved for later", "Swipe left on a story, or tap the bookmark while reading, to save it for later."); break;
            case ViewKind.Feed when S.Feed(_key ?? "")?.Error is { } err: Line("\uE7BA", "This feed isn't working", err); break;
            default: Line("\uE73E", "All caught up", S.IsRefreshing ? "Checking for new stories…" : "There's nothing new here. Pull down or press F5 to check again."); break;
        }
    }

    void AppendMore(int count)
    {
        if (_shown >= _items.Count) return;
        int end = Math.Min(_items.Count, _shown + count);
        for (int i = _shown; i < end; i++)
        {
            var a = _items[i];
            var row = new ArticleRow(this, a, CardSizes.All[SizeIndex]);
            _rowsById[a.Id] = row;
            (Cfg.Compact ? (Panel)_rows : _cards).Children.Add(row.Element);
        }
        _shown = end;
        if (!Cfg.Compact) LayoutCards();
    }

    /// <summary>Cards fill the width: as many columns (at least the card size's width) as fit.</summary>
    void LayoutCards()
    {
        if (Cfg.Compact) return;
        double w = (_listScroll.ViewportWidth > 0 ? _listScroll.ViewportWidth : Math.Max(320, _main.ActualWidth)) - 24;
        if (w < 200) return;
        int cols = CardSizes.Columns(SizeIndex, w);
        double cw = Math.Floor(w / cols);
        foreach (FrameworkElement c in _cards.Children) c.Width = cw - 12; // each card has a 6 px margin
    }

    // ───────── card size ─────────

    /// <summary>Where the feed is on the size scale (0 the compact list, then Small, Medium, Large, Extra large cards).</summary>
    int SizeIndex => CardSizes.Index(Cfg.Compact, Cfg.CardSize);
    int _builtSize = -1;
    double _pinchGathered = 1;
    DateTime _pinchAt;

    /// <summary>Changes the card size (saved), keeping the story at the top of the feed in view.</summary>
    void SetCardSize(int index, bool toast = true)
    {
        index = CardSizes.Clamp(index);
        if (index == SizeIndex && index == _builtSize) return;
        // The first story showing now stays at the top after the cards are rebuilt at the new size.
        string? anchor = null;
        foreach (var a in _items.Take(_shown))
        {
            if (!_rowsById.TryGetValue(a.Id, out var row) || !row.Element.IsVisible) continue;
            try
            {
                var p = row.Element.TranslatePoint(new Point(0, row.Element.ActualHeight), _listScroll);
                if (p.Y > 8) { anchor = a.Id; break; }
            }
            catch (InvalidOperationException) { }
        }
        Cfg.Compact = index == 0;
        if (index > 0) Cfg.CardSize = index;
        S.MarkDirty(settings: true);
        RenderList(keepScroll: anchor is null);
        if (anchor is not null)
        {
            int at = _items.FindIndex(a => a.Id == anchor);
            if (at >= _shown) AppendMore(at - _shown + 20);
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
            {
                if (!_rowsById.TryGetValue(anchor, out var row)) return;
                try
                {
                    var p = row.Element.TranslatePoint(new Point(0, 0), _listHost);
                    _listScroll.ScrollToVerticalOffset(Math.Max(0, p.Y - 6));
                }
                catch (InvalidOperationException) { }
            });
        }
        // A quick fade so the new layout settles in rather than jumps.
        _listHost.Opacity = 0.35;
        Anim.Fade(_listHost, 1, 200);
        if (toast) Toast(CardSizes.All[index].List ? "Compact list" : CardSizes.All[index].Name + " cards");
    }

    /// <summary>Pinch the feed (fingers on the screen or the touchpad, or Ctrl + wheel): spread for bigger cards, pinch in for smaller.</summary>
    void PinchSize(double scale)
    {
        if ((DateTime.Now - _pinchAt).TotalMilliseconds > 700) _pinchGathered = 1;
        _pinchAt = DateTime.Now;
        int steps = CardSizes.Steps(ref _pinchGathered, scale);
        if (steps != 0) SetCardSize(SizeIndex + steps);
    }

    void WirePinch()
    {
        // The feed scrolls with a finger; a second finger's pinch is added to the scroller's own manipulation.
        _listScroll.AddHandler(ManipulationStartingEvent, new EventHandler<ManipulationStartingEventArgs>((_, e) => e.Mode |= ManipulationModes.Scale), true);
        _listScroll.AddHandler(ManipulationDeltaEvent, new EventHandler<ManipulationDeltaEventArgs>((_, e) =>
        {
            double k = e.DeltaManipulation.Scale.X;
            if (Math.Abs(k - 1) > 0.0005) PinchSize(k);
        }), true);
        // A precision touchpad's pinch reaches WPF as Ctrl + wheel (as does a mouse wheel with Ctrl held).
        _listScroll.PreviewMouseWheel += (_, e) =>
        {
            if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
            e.Handled = true;
            PinchSize(Math.Pow(1.25, e.Delta / 120.0));
        };
    }

    async void SizeMenu(FrameworkElement? anchor)
    {
        await FreezeIfReading();
        int now = SizeIndex;
        var items = new List<MenuItemSpec>();
        for (int i = 0; i < CardSizes.All.Count; i++)
        {
            int k = i;
            var c = CardSizes.All[i];
            items.Add(new MenuItemSpec(k == now ? Glyph.Check : (c.List ? "\uEA37" : "\uF0E2"), c.List ? "Compact list" : c.Name + " cards", () => SetCardSize(k, toast: false),
                Hint: k == 0 ? "Pinch or Ctrl + wheel on the feed" : null));
        }
        ShowMenu(items, anchor);
    }

    void MarkScrolledPast()
    {
        if (!Cfg.MarkReadOnScroll || _reader.Visibility == Visibility.Visible) return;
        bool any = false;
        foreach (var row in _rowsById.Values)
        {
            if (row.Article.Read || !row.Element.IsVisible) continue;
            try
            {
                var p = row.Element.TranslatePoint(new Point(0, row.Element.ActualHeight), _listScroll);
                if (p.Y < 0) { row.Article.Read = true; row.Update(); S.MarkDirty(row.Article.FeedId); any = true; }
            }
            catch (InvalidOperationException) { }
        }
        if (any) { RenderSidebar(); UpdateCounts(); }
    }

    void UpdateCounts()
    {
        int unread = _items.Count(a => !a.Read);
        _viewSub.Text = _items.Count == 0 ? "" : unread > 0 ? $"{unread} unread of {_items.Count}" : $"{_items.Count} stories";
    }

    /// <summary>A story changed (read, star…): redraw its row and the counts, and save soon.</summary>
    internal void Changed(Article a)
    {
        if (_rowsById.TryGetValue(a.Id, out var row)) row.Update();
        S.MarkDirty(a.FeedId);
        RenderSidebar();
        UpdateCounts();
        if (_open == a) BuildReaderTools();
    }

    internal void ToggleRead(Article a) { a.Read = !a.Read; Changed(a); }
    internal void ToggleStar(Article a) { a.Starred = !a.Starred; Changed(a); Toast(a.Starred ? "Starred" : "Removed the star"); }
    internal void ToggleLater(Article a) { a.ReadLater = !a.ReadLater; Changed(a); Toast(a.ReadLater ? "Saved for later" : "Removed from Read later"); }

    internal string FeedName(Article a) => S.Feed(a.FeedId)?.DisplayName ?? "";

    internal async void ArticleMenu(Article a, FrameworkElement anchor)
    {
        await FreezeIfReading();
        var feed = S.Feed(a.FeedId);
        ShowMenu(new List<MenuItemSpec>
        {
            new(a.Read ? "\uE715" : "\uE8C3", a.Read ? "Mark as unread" : "Mark as read", () => ToggleRead(a), Hint: "M"),
            new(a.Starred ? Glyph.StarFill : Glyph.Star, a.Starred ? "Remove star" : "Star", () => ToggleStar(a), Hint: "S"),
            new("\uE7BC", a.ReadLater ? "Remove from Read later" : "Read later", () => ToggleLater(a), Hint: "L"),
            Cfg.OpenInBrowser
                ? new("\uE8A1", "Open in reader view", () => OpenArticle(a), true)
                : new("\uE8A7", "Open in Browser", () => { if (!OpenInBrowser(a)) WebLinks.Open(a.Link!); }, IsWeb(a.Link)),
            new("\uE8A7", "Open original page", () => { if (a.Link is not null) WebLinks.Open(a.Link); }, a.Link is not null, Hint: "V"),
            new(Glyph.Copy, "Copy link", () => { if (a.Link is not null) try { Clipboard.SetText(a.Link); Toast("Link copied"); } catch { } }, a.Link is not null),
            new(Glyph.Smart, "Summarise article", () => SummariseArticle(a), IsWeb(a.Link) && Arctolite.UI.Apps.AI.Suite.SuiteLink.Available),
            new(Glyph.Smart, "Ask Arctolite AI about this article", () => { if (IsWeb(a.Link)) Arctolite.UI.Apps.AI.Suite.SuiteLink.AskAboutUrl(a.Link!); }, IsWeb(a.Link) && Arctolite.UI.Apps.AI.Suite.SuiteLink.Available),
            new("-", "-", null),
            new("\uE70D", "Mark older as read", () => MarkOlderRead(a)),
            new("\uE71C", "Filter this feed by a word…", () => _ = AddRuleSheet(feed?.Id)),
        }, anchor, a.Title);
    }

    static bool IsWeb(string? link) => link is not null && Uri.TryCreate(link, UriKind.Absolute, out var u) && u.Scheme is "http" or "https";

    /// <summary>"Summarise article": Arctolite AI reads the story's page and summarises it.</summary>
    static void SummariseArticle(Article a)
    {
        if (IsWeb(a.Link)) Arctolite.UI.Apps.AI.Suite.SuiteLink.AskAboutUrl(a.Link!, "Summarise this article.");
    }

    void MarkOlderRead(Article a)
    {
        foreach (var x in _items.Where(x => x.Published <= a.Published && !x.Read)) { x.Read = true; S.MarkDirty(x.FeedId); if (_rowsById.TryGetValue(x.Id, out var r)) r.Update(); }
        RenderSidebar();
        UpdateCounts();
    }

    async Task MarkAllRead()
    {
        var unread = _items.Where(a => !a.Read).ToList();
        if (unread.Count == 0) { Toast("Nothing unread here"); return; }
        if (unread.Count > 20)
        {
            await FreezeIfReading();
            if (!await Sheets.Confirm("Mark all as read?", $"{unread.Count} stories in “{ViewName}” will be marked as read.", "Mark as read")) return;
        }
        void Set(bool read)
        {
            foreach (var a in unread) { a.Read = read; S.MarkDirty(a.FeedId); }
            foreach (var r in _rowsById.Values) r.Update();
            RenderSidebar();
            UpdateCounts();
        }
        Set(true);
        Toast($"Marked {unread.Count} as read", "Undo", () => Set(false));
    }

    // ───────── refreshing ─────────

    async Task RefreshAll(bool userAsked)
    {
        if (S.IsRefreshing) { if (userAsked) Toast("Already checking for new stories…"); return; }
        if (S.Feeds.Count == 0) { if (userAsked) _ = AddSheet(); return; }
        _lastRefresh = DateTime.Now;
        var feeds = userAsked && _kind == ViewKind.Feed && S.Feed(_key ?? "") is { } one ? new List<Subscription> { one } : S.Feeds.ToList();
        var known = feeds.ToDictionary(f => f.Id, f => S.ArticlesOf(f.Id).Select(x => x.Id).ToHashSet());
        int added = await S.Refresh(feeds);
        if (added > 0 && !userAsked && !IsActive) Arctolite.UI.Notifications.NewsAlerts.Announce(feeds, known, S);
        if (!userAsked) return;
        int broken = feeds.Count(f => f.Error is not null);
        if (broken > 0 && added == 0) Toast(broken == 1 ? "One feed couldn't be refreshed (marked with !)" : $"{broken} feeds couldn't be refreshed (marked with !)");
        else Toast(added == 0 ? "No new stories" : added == 1 ? "1 new story" : $"{added} new stories");
    }

    void OnRefreshState()
    {
        if (_refreshButton is not null) _refreshButton.Opacity = S.IsRefreshing ? 0.45 : 1;
        SetSubtitle(S.IsRefreshing ? "Checking for new stories…" : null);
    }

    void OnStoreChanged()
    {
        RenderSidebar();
        // Don't rebuild under the reader's feet; the list is redrawn when it closes.
        if (_reader.Visibility == Visibility.Visible) { _listStale = true; return; }
        RenderList(keepScroll: true);
    }

    bool _listStale;

    // ───────── reader ─────────

    void BuildReader()
    {
        _reader.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _reader.RowDefinitions.Add(new RowDefinition());
        _reader.Background = P.Pane;
        // Back | feed name (takes what's left, trimmed) | tools. A grid, so the name can never run under the buttons,
        // and the tools scroll sideways in a narrow window instead of pushing over the back button.
        var bar = new Grid { Margin = new Thickness(14, 0, 14, 8), ClipToBounds = true };
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 0 });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var back = IconButton(Glyph.Back, "Back to the list (Esc)", CloseReader);
        back.Margin = new Thickness(0);
        bar.Children.Add(back);
        _readerFeed.Margin = new Thickness(10, 0, 10, 0);
        _readerFeed.VerticalAlignment = VerticalAlignment.Center;
        _readerFeed.FontFamily = Theme.UiFont;
        _readerFeed.FontSize = Theme.Fs(14);
        _readerFeed.FontWeight = FontWeights.SemiBold;
        _readerFeed.TextTrimming = TextTrimming.CharacterEllipsis;
        _readerFeed.TextWrapping = TextWrapping.NoWrap;
        Grid.SetColumn(_readerFeed, 1);
        bar.Children.Add(_readerFeed);
        _readerToolsScroll = new ScrollViewer
        {
            Content = _readerTools, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            PanningMode = PanningMode.HorizontalOnly, Focusable = false, HorizontalAlignment = HorizontalAlignment.Right,
        };
        _readerToolsScroll.ManipulationBoundaryFeedback += (_, e) => e.Handled = true;
        Grid.SetColumn(_readerToolsScroll, 2);
        bar.Children.Add(_readerToolsScroll);
        // The tools never take more than what's left after the back button and a little of the name.
        bar.SizeChanged += (_, e) => _readerToolsScroll.MaxWidth = Math.Max(0, e.NewSize.Width - back.Width - 60);
        _reader.Children.Add(bar);
        Grid.SetRow(_html, 1);
        _reader.Children.Add(_html);
        _html.LinkClicked += url => WebLinks.Open(url);
    }

    void BuildReaderTools()
    {
        _readerTools.Children.Clear();
        _reader.Background = P.Pane;
        _readerFeed.Foreground = P.SubText;
        var a = _open;
        if (a is null) return;
        GlassButton B(string glyph, string name, Action act) { var b = IconButton(glyph, name, act); _readerTools.Children.Add(b); return b; }
        B(Glyph.ChevronLeft, "Previous story (K)", () => Step(-1));
        B(Glyph.ChevronRight, "Next story (J)", () => Step(1));
        var star = B(a.Starred ? Glyph.StarFill : Glyph.Star, a.Starred ? "Remove star (S)" : "Star (S)", () => ToggleStar(a));
        if (a.Starred) star.SetForeground(new SolidColorBrush(Color.FromRgb(0xFF, 0xCC, 0x00)));
        var later = B("\uE7BC", a.ReadLater ? "Remove from Read later (L)" : "Read later (L)", () => ToggleLater(a));
        if (a.ReadLater) later.SetForeground(P.AccentText);
        var reader = B("\uE736", _readerFull ? "Show the feed's version (R)" : "Reader view: the page's full text (R)", () => _ = ToggleFullText());
        if (_readerFull) reader.SetForeground(P.AccentText);
        B("\uE8A7", "Open original page (V)", () => { if (a.Link is not null) WebLinks.Open(a.Link); });
        // (Summarise / Ask: the window's one shared Ask AI button, with the story's page as its subject.)
        GlassButton? more = null;
        more = B(Glyph.More, "More", () => ArticleMenu(a, more!));
    }

    /// <summary>
    /// A story tapped in the list: its page in Arctolite Browser (the default; the list stays where it was, and the
    /// browser's "‹ News" brings you back to it), or the reader view.
    /// </summary>
    internal void OpenFromList(Article a)
    {
        if (Cfg.OpenInBrowser && IsWeb(a.Link) && OpenInBrowser(a)) return;
        OpenArticle(a);
    }

    /// <summary>Opens the story's page in a new Arctolite Browser tab that knows its way back here. False when the browser isn't available.</summary>
    bool OpenInBrowser(Article a)
    {
        if (!Uri.TryCreate(a.Link, UriKind.Absolute, out var u)) return false;
        if (Application.Current?.Windows.OfType<LauncherWindow>().FirstOrDefault() is not { } launcher || !Brand.HasCompanions) return false;
        if (Cfg.MarkReadOnOpen && !a.Read) { a.Read = true; Changed(a); }
        var url = u.AbsoluteUri;
        var me = this;
        Arctolite.UI.Browser.BrowserWindow.ExpectReturn(url, new Arctolite.UI.Browser.BrowserReturn(NewsApp.Info.ShortLabel, () =>
        {
            if (!me.IsLoaded) { NewsApp.Open(null); return; } // this window was closed meanwhile: a new one
            if (me.WindowState == WindowState.Minimized) me.WindowState = WindowState.Normal;
            me.Activate();
            if (_rowsById.TryGetValue(a.Id, out var row)) row.Update();
        }));
        try { launcher.OpenBuiltIn("browser", url); }
        catch (Exception ex) { Log.Warn("News: open in browser: " + ex.Message); return false; }
        return true;
    }

    internal void OpenArticle(Article a)
    {
        _open = a;
        _readerFull = false;
        _fullHtml = null;
        if (Cfg.MarkReadOnOpen && !a.Read) { a.Read = true; Changed(a); }
        _reader.Visibility = Visibility.Visible;
        // Hide the list (its big feed title, cards) so it can't show under the reader's bar and the page while it
        // loads or is frozen for a sheet.
        _layout.Visibility = Visibility.Hidden;
        _html.Thaw();
        // The story's page covers the lower part of the window (and WPF can't draw over it): notices go at the top.
        Toasts.VerticalAlignment = VerticalAlignment.Top;
        Toasts.Margin = new Thickness(0, 10, 0, 0);
        if (S.Feed(a.FeedId)?.ReaderByDefault == true && a.Link is not null) _ = ToggleFullText();
        else _ = ShowArticle(a);
    }

    async Task ShowArticle(Article a, bool keepMode = false)
    {
        BuildReaderTools();
        _readerFeed.Text = FeedName(a);
        _html.SetBackground(P.Solid.Color);
        Uri? baseUri = Uri.TryCreate(a.Link, UriKind.Absolute, out var u) ? u : null;
        string body = keepMode && _readerFull && _fullHtml is not null ? _fullHtml : HtmlSanitizer.Clean(a.Html ?? HtmlText.Escape(a.Preview), new SanitizeOptions { BaseUri = baseUri });
        var head = new System.Text.StringBuilder();
        head.Append("<div class=\"meta\">").Append(HtmlText.Escape(FeedName(a)));
        if (!string.IsNullOrWhiteSpace(a.Author)) head.Append(" · ").Append(HtmlText.Escape(a.Author));
        head.Append(" · ").Append(HtmlText.Escape(a.Published.LocalDateTime.ToString("d MMMM yyyy, HH:mm"))).Append("</div>");
        head.Append("<h1 style=\"margin:.3em 0 .6em\">");
        if (a.Link is not null) head.Append("<a style=\"color:inherit;text-decoration:none\" href=\"").Append(HtmlText.Escape(a.Link)).Append("\">");
        head.Append(HtmlText.Escape(a.Title));
        if (a.Link is not null) head.Append("</a>");
        head.Append("</h1>");
        // The feed's picture on top when the story itself has none.
        if (a.Image is not null && !body.Contains("<img", StringComparison.OrdinalIgnoreCase) && HtmlSanitizer.SafeUrl(a.Image, null, image: true) is { } img)
            head.Append("<img src=\"").Append(HtmlText.Escape(img)).Append("\" alt=\"\" style=\"width:100%;max-height:420px;object-fit:cover;margin-bottom:1em\">");
        if (a.EnclosureUrl is not null && a.EnclosureType is { } et && (et.StartsWith("audio/", StringComparison.OrdinalIgnoreCase) || et.StartsWith("video/", StringComparison.OrdinalIgnoreCase)))
            head.Append("<p><a href=\"").Append(HtmlText.Escape(a.EnclosureUrl)).Append("\">").Append(et.StartsWith("audio/", StringComparison.OrdinalIgnoreCase) ? "▶ Listen to the episode" : "▶ Watch the video").Append("</a></p>");
        if (keepMode && _readerFull) head.Append("<p class=\"meta\">Reader view of the original page.</p>");
        await _html.ShowAsync(HtmlView.Document(head + body, P, Cfg.FontSize, extraCss: "body{max-width:760px;margin:0 auto;}"));
    }

    async Task ToggleFullText()
    {
        var a = _open;
        if (a?.Link is null) return;
        if (_readerFull) { _readerFull = false; await ShowArticle(a); return; }
        _readerFull = true;
        BuildReaderTools();
        if (_fullHtml is null)
        {
            SetSubtitle("Getting the full article…");
            try
            {
                var (text, _, final) = await FeedClient.GetText(a.Link);
                var page = await Task.Run(() => Arctolite.Core.Apps.News.Readability.Extract(text, final));
                if (_open != a) return;
                if (page is null)
                {
                    _readerFull = false;
                    await ShowArticle(a);
                    Toast("Couldn't find the article text on that page", "Open page", () => WebLinks.Open(a.Link));
                    return;
                }
                _fullHtml = page.Html;
                if (a.Image is null && page.Image is not null) { a.Image = page.Image; S.MarkDirty(a.FeedId); }
            }
            catch (Exception ex)
            {
                if (_open != a) return;
                _readerFull = false;
                await ShowArticle(a);
                Toast("Couldn't load the page: " + FeedClient.Friendly(ex));
                return;
            }
            finally { SetSubtitle(S.IsRefreshing ? "Checking for new stories…" : null); }
        }
        if (_open == a) await ShowArticle(a, keepMode: true);
    }

    void Step(int dir)
    {
        if (_open is null) return;
        int i = _items.IndexOf(_open);
        int j = i + dir;
        if (i < 0 || j < 0 || j >= _items.Count) { Toast(dir > 0 ? "That was the last story" : "This is the first story"); return; }
        if (j >= _shown) AppendMore(j - _shown + 20);
        OpenArticle(_items[j]);
        if (_rowsById.TryGetValue(_items[j].Id, out var row)) row.Element.BringIntoView();
    }

    void CloseReader()
    {
        if (_reader.Visibility != Visibility.Visible) return;
        _reader.Visibility = Visibility.Collapsed;
        _layout.Visibility = Visibility.Visible;
        Toasts.VerticalAlignment = VerticalAlignment.Bottom;
        Toasts.Margin = new Thickness(0, 0, 0, 72);
        _open = null;
        _html.Clear();
        if (_listStale) { _listStale = false; RenderList(keepScroll: true); }
    }

    async Task FreezeIfReading()
    {
        if (_reader.Visibility == Visibility.Visible) await _html.FreezeAsync();
    }

    void ThawIfIdle()
    {
        if (!Sheets.IsOpen && !Menu.IsOpen) _html.Thaw();
    }

    // ───────── keyboard ─────────

    void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Handled || Sheets.IsOpen || Menu.IsOpen) return;
        bool typing = Keyboard.FocusedElement is TextBox;
        var mods = Keyboard.Modifiers;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (mods == ModifierKeys.Control)
        {
            switch (key)
            {
                case Key.F: ToggleSearch(true); e.Handled = true; return;
                case Key.N: _ = AddSheet(); e.Handled = true; return;
                case Key.R: _ = RefreshAll(true); e.Handled = true; return;
                // Reading: the story's text size. In the feed: the card size.
                case Key.OemPlus or Key.Add: if (_open is null) SetCardSize(SizeIndex + 1); else TextSize(1); e.Handled = true; return;
                case Key.OemMinus or Key.Subtract: if (_open is null) SetCardSize(SizeIndex - 1); else TextSize(-1); e.Handled = true; return;
            }
        }
        if (key == Key.F5) { _ = RefreshAll(true); e.Handled = true; return; }
        if (typing || (mods != ModifierKeys.None && mods != ModifierKeys.Shift)) return;
        bool reading = _open is not null;
        switch (key)
        {
            case Key.Escape or Key.Back when reading: CloseReader(); e.Handled = true; break;
            case Key.J or Key.Right when reading: Step(1); e.Handled = true; break;
            case Key.K or Key.Left when reading: Step(-1); e.Handled = true; break;
            case Key.J when _items.Count > 0: OpenFromList(_items[0]); e.Handled = true; break;
            case Key.S when reading: ToggleStar(_open!); e.Handled = true; break;
            case Key.L when reading: ToggleLater(_open!); e.Handled = true; break;
            case Key.M when reading: ToggleRead(_open!); e.Handled = true; break;
            case Key.R when reading: _ = ToggleFullText(); e.Handled = true; break;
            case Key.V when _open?.Link is not null: WebLinks.Open(_open.Link); e.Handled = true; break;
            case Key.A when mods == ModifierKeys.Shift: _ = MarkAllRead(); e.Handled = true; break;
            case Key.OemQuestion: ToggleSearch(true); e.Handled = true; break;
        }
    }

    void TextSize(int delta)
    {
        Cfg.FontSize = Math.Clamp(Cfg.FontSize + delta, 12, 30);
        S.MarkDirty(settings: true);
        if (_open is not null) _ = ShowArticle(_open, keepMode: true);
        Toast($"Text size {Cfg.FontSize:0}");
    }

    // ───────── adding feeds ─────────

    internal void HandleArgument(string arg)
    {
        if (File.Exists(arg) && IsImportable(arg))
            _ = ImportFile(arg);
        else if (arg.Contains('.') || arg.StartsWith("feed:", StringComparison.OrdinalIgnoreCase))
            _ = AddSheet(arg);
    }

    async Task AddSheet(string? initial = null)
    {
        await FreezeIfReading();
        string? action = null;
        var input = await Sheets.Show<string?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("Add feeds", "Type a website (theverge.com) or a feed address: Arctolite News finds the site's feed for you."));
            var box = new GlassTextBox("Website or feed address", initial ?? "", 17);
            s.Children.Add(box);
            var folders = S.FolderNames.ToList();
            var folderBox = new GlassTextBox("Folder (optional)", _kind == ViewKind.Folder ? _key ?? "" : "", 15) { Margin = new Thickness(0, 10, 0, 0) };
            s.Children.Add(folderBox);
            if (folders.Count > 0)
            {
                var chips = new ChoiceChips(folders, -1) { Margin = new Thickness(0, 4, 0, 0) };
                chips.SelectionChanged += i => folderBox.Text = folders[i];
                s.Children.Add(chips);
            }
            void Submit() => done(box.Text + "\n" + folderBox.Text);
            box.Box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Submit(); } };
            folderBox.Box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Submit(); } };
            var or = Ui.Text("OR", 12, Theme.SubText, FontWeights.SemiBold);
            or.Margin = new Thickness(0, 18, 0, 8);
            s.Children.Add(or);
            var row = new WrapPanel();
            void Opt(string glyph, string text, string act)
            {
                var b = new GlassButton(glyph, text) { Margin = new Thickness(0, 0, 8, 8) };
                b.Click += () => { action = act; done(null); };
                row.Children.Add(b);
            }
            Opt("\uE8B5", "Import OPML or XML file", "opml");
            Opt("\uE77F", "Paste a list", "paste");
            Opt(Glyph.StarFill, "Popular feeds", "packs");
            s.Children.Add(row);
            var cancel = new GlassButton(null, "Cancel");
            var go = new GlassButton(null, "Add", accent: true);
            cancel.Click += () => done(null);
            go.Click += Submit;
            s.Children.Add(SheetHost.Buttons(cancel, go));
            box.Loaded += (_, _) => box.Box.Focus();
            return s;
        }, 600);
        switch (action)
        {
            case "opml": await ImportOpml(); return;
            case "paste": await PasteSheet(); return;
            case "packs": await PopularSheet(); return;
        }
        if (string.IsNullOrWhiteSpace(input)) return;
        var parts = input.Split('\n');
        var address = parts[0].Trim();
        var folder = parts.Length > 1 ? parts[1].Trim() : "";
        if (address.Length == 0) return;
        await Subscribe(address, folder.Length > 0 ? folder : null);
    }

    async Task Subscribe(string address, string? folder)
    {
        SetSubtitle("Looking for the feed…");
        try
        {
            var found = await FeedClient.Discover(address);
            var pick = found[0];
            if (found.Count > 1)
            {
                await FreezeIfReading();
                int i = await Sheets.Pick("This site has more than one feed", found.Select(f => ("\uE8A5", FeedNames.Display(f.title, f.url))).ToList(), "Pick the one to follow.");
                if (i < 0) return;
                pick = found[i];
            }
            if (S.FindByUrl(pick.url) is { } existing) { Toast($"You already follow {existing.DisplayName}"); Select(ViewKind.Feed, existing.Id); return; }
            var feed = pick.feed;
            string? etag = null, mod = null;
            if (feed is null)
            {
                var r = await FeedClient.Fetch(pick.url, null, null);
                feed = r.Feed;
                etag = r.ETag;
                mod = r.LastModified;
            }
            var sub = S.Add(pick.url, feed?.Title is { Length: > 0 } t ? t : pick.title, folder, feed, etag, mod);
            Toast($"Following {sub.DisplayName}");
            Select(ViewKind.Feed, sub.Id);
        }
        catch (Exception ex) { Toast("Couldn't add it: " + FeedClient.Friendly(ex)); }
        finally { SetSubtitle(null); }
    }

    async Task PasteSheet()
    {
        await FreezeIfReading();
        var text = await Sheets.Show<string?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("Paste a list", "One website or feed address per line (or any text with links in it)."));
            var box = new TextBox
            {
                AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 200, MaxHeight = 360, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Background = Theme.GlassFill, Foreground = Theme.Text, CaretBrush = Theme.Text, BorderBrush = Theme.GlassStroke, Padding = new Thickness(10),
                FontFamily = Theme.UiFont, FontSize = Theme.Fs(15),
            };
            AutomationProperties.SetName(box, "Addresses");
            try { if (Clipboard.ContainsText()) { var c = Clipboard.GetText(); if (Opml.UrlsInText(c).Count > 0) box.Text = c; } } catch { }
            s.Children.Add(box);
            var cancel = new GlassButton(null, "Cancel");
            var go = new GlassButton(null, "Add all", accent: true);
            cancel.Click += () => done(null);
            go.Click += () => done(box.Text);
            s.Children.Add(SheetHost.Buttons(cancel, go));
            box.Loaded += (_, _) => box.Focus();
            return s;
        }, 620);
        if (string.IsNullOrWhiteSpace(text)) return;
        var urls = Opml.UrlsInText(text);
        if (urls.Count == 0) { Toast("No web addresses found in that text"); return; }
        int ok = 0, failed = 0, finished = 0;
        using var gate = new SemaphoreSlim(4);
        // Each task resumes on the UI thread, so the counters and the store are only touched there.
        var tasks = urls.Select(async url =>
        {
            await gate.WaitAsync();
            try
            {
                var found = await FeedClient.Discover(url);
                var pick = found[0];
                var feed = pick.feed ?? (await FeedClient.Fetch(pick.url, null, null)).Feed;
                if (S.FindByUrl(pick.url) is null) { S.Add(pick.url, feed?.Title is { Length: > 0 } t ? t : pick.title, null, feed); ok++; }
            }
            catch { failed++; }
            finally
            {
                gate.Release();
                finished++;
                SetSubtitle($"Adding feeds… {finished} of {urls.Count}");
            }
        });
        await Task.WhenAll(tasks);
        SetSubtitle(null);
        Toast(failed == 0 ? $"Added {ok} feeds" : $"Added {ok} feeds; {failed} didn't have a feed we could find");
    }

    /// <summary>
    /// Popular feeds by topic: tap a feed to follow it (it goes in a folder named after the topic), tap again to
    /// unfollow. Stays open so several can be picked.
    /// </summary>
    async Task PopularSheet()
    {
        await FreezeIfReading();
        var added = new List<Subscription>();
        int category = 0;
        await Sheets.Show<bool?>(done =>
        {
            var dock = new DockPanel();
            var top = new StackPanel();
            top.Children.Add(SheetHost.Header("Popular feeds", "Tap to follow, tap again to unfollow. Each topic gets its own folder."));
            var chips = new ChoiceChips(PopularFeeds.All.Select(c => c.Name).ToList(), 0) { Margin = new Thickness(0, 0, 0, 10) };
            top.Children.Add(chips);
            DockPanel.SetDock(top, Dock.Top);
            dock.Children.Add(top);
            var close = new GlassButton(null, "Done", accent: true);
            close.Click += () => done(true);
            var buttons = SheetHost.Buttons(close);
            DockPanel.SetDock(buttons, Dock.Bottom);
            dock.Children.Add(buttons);
            var list = new StackPanel();
            var scroll = new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, PanningMode = PanningMode.VerticalOnly };
            scroll.ManipulationBoundaryFeedback += (_, e) => e.Handled = true;
            dock.Children.Add(scroll);

            void Fill()
            {
                list.Children.Clear();
                var cat = PopularFeeds.All[category];
                foreach (var feed in cat.Feeds) list.Children.Add(PopularRow(feed, cat.Name, added));
                scroll.ScrollToTop();
            }
            chips.SelectionChanged += i => { category = i; Fill(); };
            Fill();
            return dock;
        }, 620);
        added.RemoveAll(f => S.Feed(f.Id) is null);
        if (added.Count == 0) return;
        Toast(added.Count == 1 ? $"Following {added[0].DisplayName}" : $"Following {added.Count} new feeds");
        await S.Refresh(added);
    }

    /// <summary>One feed in the popular list: name, what it is, and a follow / following button.</summary>
    FrameworkElement PopularRow(PopularFeeds.Feed feed, string folder, List<Subscription> added)
    {
        var g = new Grid { MinHeight = 60, Margin = new Thickness(0, 0, 0, 2) };
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 6, 12, 6) };
        var name = Ui.Text(feed.Name, 16, Theme.Text, FontWeights.SemiBold);
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        text.Children.Add(name);
        var blurb = Ui.Text(feed.Blurb, 13, Theme.SubText);
        blurb.TextTrimming = TextTrimming.CharacterEllipsis;
        text.Children.Add(blurb);
        g.Children.Add(text);
        var button = new GlassButton(Glyph.Add, "Follow") { MinWidth = 132, MinHeight = 44, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(button, 1);
        g.Children.Add(button);
        void Show()
        {
            bool on = S.FindByUrl(feed.Url) is not null;
            button.GlyphText = on ? Glyph.Check : Glyph.Add;
            button.Text = on ? "Following" : "Follow";
            button.SetAccent(on);
            AutomationProperties.SetName(button, (on ? "Unfollow " : "Follow ") + feed.Name);
        }
        button.Click += async () =>
        {
            if (S.FindByUrl(feed.Url) is { } existing)
            {
                // Starred and read-later stories go with the feed: ask first when there are any.
                if (S.ArticlesOf(existing.Id).Any(a => a.Starred || a.ReadLater)
                    && !await Sheets.Confirm("Unfollow " + existing.DisplayName + "?", "Its starred and read-later stories are removed too.", "Unfollow", danger: true)) return;
                S.Remove(existing);
                added.Remove(existing);
                if (_kind == ViewKind.Feed && _key == existing.Id) Select(ViewKind.All, null);
            }
            else added.Add(S.Add(feed.Url, feed.Name, folder, null));
            Show();
        };
        Show();
        return g;
    }

    static readonly string[] ImportExtensions = { ".opml", ".xml", ".rss", ".atom", ".json" };
    static bool IsImportable(string path) => ImportExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    async Task ImportOpml()
    {
        var dlg = new Arctolite.UI.ArctolitePicker.OpenFileDialog
        {
            Filter = "Subscriptions and feeds (*.opml;*.xml;*.rss;*.atom)|*.opml;*.xml;*.rss;*.atom|OPML (*.opml)|*.opml|Feeds (*.xml;*.rss;*.atom;*.json)|*.xml;*.rss;*.atom;*.json|All files|*.*",
            Title = "Import subscriptions or a feed",
            Multiselect = true,
        };
        if (dlg.ShowDialog(this) != true) return;
        foreach (var f in dlg.FileNames) await ImportFile(f);
    }

    /// <summary>
    /// Imports an OPML subscription list, or a single feed saved as a file: followed by its own address when it
    /// names one, otherwise its stories are shown as a local feed.
    /// </summary>
    async Task ImportFile(string path)
    {
        NewsImport import;
        try
        {
            var info = new FileInfo(path);
            if (info.Length > 20 * 1024 * 1024) { Toast("That file is too big to import"); return; }
            var bytes = await File.ReadAllBytesAsync(path);
            var text = FeedClient.Decode(bytes, null);
            import = await Task.Run(() => Opml.ReadImport(text));
        }
        catch (Exception ex) { Toast("Couldn't import " + Path.GetFileName(path) + ": " + ex.Message); return; }
        if (import.LocalFeed is { } local)
        {
            var sub = S.AddLocal(Path.GetFileName(path), local);
            Toast($"Imported {local.Items.Count} stories from {sub.DisplayName} (a saved feed with no web address, so it won't update)");
            Select(ViewKind.Feed, sub.Id);
            return;
        }
        var feeds = import.Feeds;
        var added = new List<Subscription>();
        foreach (var f in feeds)
            if (S.FindByUrl(f.Url) is null) added.Add(S.Add(f.Url, f.Title, f.Folder, null));
        if (added.Count == 0) { Toast(feeds.Count == 0 ? "That file has no feeds in it" : feeds.Count == 1 ? "You already follow this feed" : "You already follow all of these"); return; }
        Toast(added.Count == 1 ? $"Following {added[0].DisplayName}; getting its stories…" : $"Imported {added.Count} feeds; getting their stories…");
        if (added.Count == 1) Select(ViewKind.Feed, added[0].Id); else Select(ViewKind.All, null);
        await S.Refresh(added);
    }

    /// <summary>Files dropped on the window: OPML subscription lists and saved feeds (.xml, .rss, .atom) are imported.</summary>
    void SetupDrop()
    {
        AllowDrop = true;
        void Over(object sender, DragEventArgs e)
        {
            if (e.Data.GetData(DataFormats.FileDrop) is not string[] files) return; // text drags keep their usual targets
            e.Effects = files.Any(IsImportable) && !Sheets.IsOpen ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }
        PreviewDragEnter += Over;
        PreviewDragOver += Over;
        PreviewDrop += async (_, e) =>
        {
            if (e.Data.GetData(DataFormats.FileDrop) is not string[] files || Sheets.IsOpen) return;
            e.Handled = true;
            var ok = files.Where(IsImportable).ToList();
            if (ok.Count == 0) { Toast("Drop an OPML file (.opml) or a saved feed (.xml, .rss, .atom)"); return; }
            foreach (var f in ok) await ImportFile(f);
        };
    }

    async Task ExportOpml()
    {
        var dlg = new Arctolite.UI.ArctolitePicker.SaveFileDialog { Filter = "OPML (*.opml)|*.opml", FileName = "Arctolite News subscriptions.opml", Title = "Export subscriptions" };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            // Feeds imported from a file have no address to follow, so they aren't exported.
            var feeds = S.Feeds.Where(f => !f.IsLocal).ToList();
            await File.WriteAllTextAsync(dlg.FileName, Opml.Write(feeds.Select(f => new OpmlFeed(f.Url, f.DisplayName, f.SiteUrl, f.Folder))));
            Toast($"Exported {feeds.Count} feeds");
        }
        catch (Exception ex) { Toast("Couldn't save: " + ex.Message); }
    }

    // ───────── feed and folder menus ─────────

    async void FeedMenu(Subscription f, FrameworkElement anchor)
    {
        await FreezeIfReading();
        ShowMenu(new List<MenuItemSpec>
        {
            new("\uE8FB", "Mark all as read", () => { foreach (var a in S.ArticlesOf(f.Id)) a.Read = true; S.Touch(f.Id); }),
            new(Glyph.Refresh, "Refresh", () => _ = S.Refresh(new[] { f }), !f.IsLocal),
            new(Glyph.Rename, "Rename…", () => _ = RenameFeed(f)),
            new(Glyph.Folder, "Move to folder…", () => _ = MoveFeed(f)),
            new("\uE736", f.ReaderByDefault ? "Show the feed's text" : "Always open in reader view", () => { f.ReaderByDefault = !f.ReaderByDefault; S.Touch(feeds: true); }, Hint: "For feeds that only send a summary"),
            new(Glyph.Globe, "Open website", () => WebLinks.Open(f.SiteUrl ?? f.Url), f.SiteUrl is not null || !f.IsLocal),
            new(Glyph.Copy, "Copy feed address", () => { try { Clipboard.SetText(f.Url); Toast("Feed address copied"); } catch { } }, !f.IsLocal),
            new("-", "-", null),
            new(Glyph.Delete, "Unfollow", () => _ = Unfollow(f), Danger: true),
        }, anchor, f.Error is null ? f.DisplayName : f.DisplayName + " — " + f.Error);
    }

    async Task Unfollow(Subscription f)
    {
        if (!await Sheets.Confirm("Unfollow " + f.DisplayName + "?", "Its stories are removed too (starred ones included).", "Unfollow", danger: true)) return;
        S.Remove(f);
        if (_kind == ViewKind.Feed && _key == f.Id) Select(ViewKind.All, null);
        Toast("Unfollowed " + f.DisplayName);
    }

    async Task RenameFeed(Subscription f)
    {
        var name = await Sheets.Prompt("Rename feed", "Name", f.DisplayName);
        if (string.IsNullOrWhiteSpace(name)) return;
        f.Title = name.Trim();
        S.Touch(feeds: true);
    }

    async Task MoveFeed(Subscription f)
    {
        var folders = S.FolderNames.ToList();
        var options = new List<(string, string)> { (Glyph.Add, "New folder…"), ("\uE711", "No folder") };
        options.AddRange(folders.Select(x => (Glyph.Folder, x)));
        int i = await Sheets.Pick("Move " + f.DisplayName, options);
        if (i < 0) return;
        string? target;
        if (i == 0)
        {
            target = await Sheets.Prompt("New folder", "Folder name", "");
            if (string.IsNullOrWhiteSpace(target)) return;
            target = target.Trim();
        }
        else target = i == 1 ? null : folders[i - 2];
        f.Folder = target;
        S.Touch(feeds: true);
    }

    async void FolderMenu(string folder, FrameworkElement anchor)
    {
        await FreezeIfReading();
        var feeds = S.Feeds.Where(f => string.Equals(f.Folder, folder, StringComparison.CurrentCultureIgnoreCase)).ToList();
        ShowMenu(new List<MenuItemSpec>
        {
            new("\uE8FB", "Mark all as read", () => { foreach (var f in feeds) { foreach (var a in S.ArticlesOf(f.Id)) a.Read = true; S.MarkDirty(f.Id); } S.Touch(); }),
            new(Glyph.Refresh, "Refresh", () => _ = S.Refresh(feeds)),
            new(Glyph.Rename, "Rename folder…", () => _ = RenameFolder(folder)),
            new(Glyph.Add, "Add a feed here…", () => { _kind = ViewKind.Folder; _key = folder; _ = AddSheet(); }),
            new("-", "-", null),
            new(Glyph.Delete, "Delete folder (keep its feeds)", () =>
            {
                foreach (var f in feeds) f.Folder = null;
                Cfg.Folders.RemoveAll(x => string.Equals(x, folder, StringComparison.CurrentCultureIgnoreCase));
                S.Touch(feeds: true, settings: true);
                if (_kind == ViewKind.Folder && _key == folder) Select(ViewKind.All, null);
            }, Danger: true),
        }, anchor, folder);
    }

    async Task RenameFolder(string folder)
    {
        var name = await Sheets.Prompt("Rename folder", "Folder name", folder);
        if (string.IsNullOrWhiteSpace(name)) return;
        name = name.Trim();
        foreach (var f in S.Feeds.Where(f => string.Equals(f.Folder, folder, StringComparison.CurrentCultureIgnoreCase))) f.Folder = name;
        for (int i = 0; i < Cfg.Folders.Count; i++) if (string.Equals(Cfg.Folders[i], folder, StringComparison.CurrentCultureIgnoreCase)) Cfg.Folders[i] = name;
        if (Cfg.Collapsed.Remove(folder)) Cfg.Collapsed.Add(name);
        if (_kind == ViewKind.Folder && _key == folder) _key = name;
        S.Touch(feeds: true, settings: true);
    }

    // ───────── more: settings, rules, export ─────────

    async void MoreMenu(FrameworkElement? anchor)
    {
        await FreezeIfReading();
        ShowMenu(new List<MenuItemSpec>
        {
            new(Cfg.Compact ? "\uF0E2" : "\uEA37", Cfg.Compact ? "Show as cards" : "Show as a compact list", () => SetCardSize(Cfg.Compact ? CardSizes.Index(false, Cfg.CardSize) : 0, toast: false)),
            new(Glyph.Sort, Cfg.OldestFirst ? "Newest first" : "Oldest first", () => { Cfg.OldestFirst = !Cfg.OldestFirst; S.MarkDirty(settings: true); RenderList(); }),
            new("\uE71C", "Filters and rules…", () => _ = RulesSheet()),
            new(Glyph.Folder, "New folder…", () => _ = NewFolder()),
            new("-", "-", null),
            new("\uE8B5", "Import OPML or feed file…", () => _ = ImportOpml()),
            new("\uEDE1", "Export OPML…", () => _ = ExportOpml(), S.Feeds.Any(f => !f.IsLocal)),
            new(Glyph.StarFill, "Popular feeds…", () => _ = PopularSheet()),
            new("-", "-", null),
            new(Glyph.Settings, "Settings…", () => _ = SettingsSheet()),
        }, anchor);
    }

    async Task NewFolder()
    {
        var name = await Sheets.Prompt("New folder", "Folder name", "");
        if (string.IsNullOrWhiteSpace(name)) return;
        if (!Cfg.Folders.Contains(name.Trim())) Cfg.Folders.Add(name.Trim());
        S.Touch(settings: true);
    }

    async Task SettingsSheet()
    {
        await Sheets.Show<bool?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("News settings"));
            void Label(string t) { var l = Ui.Text(t, 13, Theme.SubText, FontWeights.SemiBold); l.Margin = new Thickness(0, 12, 0, 4); s.Children.Add(l); }
            void Toggle(string title, string? detail, bool on, Action<bool> set)
            {
                var g = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
                var sw = new ToggleSwitch(on);
                sw.Toggled += set;
                AutomationProperties.SetName(sw, title);
                DockPanel.SetDock(sw, Dock.Right);
                g.Children.Add(sw);
                var st = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
                st.Children.Add(Ui.Text(title, 15, Theme.Text));
                if (detail is not null) st.Children.Add(Ui.Text(detail, 12, Theme.SubText, wrap: true));
                g.Children.Add(st);
                s.Children.Add(g);
            }
            Label("LOOK");
            var look = new LookChooser(NewsApp.ParseLook(Cfg.Look));
            look.Chosen += l => { Cfg.Look = l.ToString(); S.MarkDirty(settings: true); SetLook(l); };
            s.Children.Add(look);
            Label("LAYOUT");
            var layout = new ChoiceChips(CardSizes.All.Select(c => c.List ? "Compact list" : c.Name).ToArray(), SizeIndex);
            layout.SelectionChanged += i => SetCardSize(i, toast: false);
            s.Children.Add(layout);
            var pinchNote = Ui.Text("Or pinch the feed (touchscreen or touchpad), or Ctrl + mouse wheel, to change the card size.", 12, Theme.SubText, wrap: true);
            pinchNote.Margin = new Thickness(0, 4, 0, 0);
            s.Children.Add(pinchNote);
            Label("CHECK FOR NEW STORIES WHILE OPEN");
            int[] mins = { 0, 15, 30, 60, 180 };
            var refresh = new ChoiceChips(new[] { "Off", "15 min", "30 min", "1 hour", "3 hours" }, Math.Max(0, Array.IndexOf(mins, Cfg.RefreshMinutes)));
            refresh.SelectionChanged += i => { Cfg.RefreshMinutes = mins[i]; S.MarkDirty(settings: true); SetupTimer(); };
            s.Children.Add(refresh);
            Label("OPEN STORIES IN");
            var openIn = new ChoiceChips(new[] { "Browser", "Reader view" }, Cfg.OpenInBrowser ? 0 : 1);
            openIn.SelectionChanged += i => { Cfg.OpenInBrowser = i == 0; S.MarkDirty(settings: true); };
            s.Children.Add(openIn);
            var openNote = Ui.Text("Browser opens the story's own page in a new tab; its “‹ News” button brings you back here. Reader view shows it inside News.", 12.5, Theme.SubText, wrap: true);
            openNote.Margin = new Thickness(0, 6, 0, 0);
            s.Children.Add(openNote);
            Label("READING");
            Toggle("Mark as read when opened", null, Cfg.MarkReadOnOpen, v => { Cfg.MarkReadOnOpen = v; S.MarkDirty(settings: true); });
            Toggle("Mark as read when scrolled past", "Stories that scroll off the top of the list count as read.", Cfg.MarkReadOnScroll, v => { Cfg.MarkReadOnScroll = v; S.MarkDirty(settings: true); });
            Toggle("Only unread in feeds and folders", null, Cfg.UnreadOnly, v => { Cfg.UnreadOnly = v; S.MarkDirty(settings: true); RenderList(); });
            Toggle("Oldest first", null, Cfg.OldestFirst, v => { Cfg.OldestFirst = v; S.MarkDirty(settings: true); RenderList(); });
            Label("TEXT SIZE IN STORIES");
            var size = new GlassSlider(12, 30, Cfg.FontSize, 1);
            size.Committed += v => { Cfg.FontSize = Math.Round(v); S.MarkDirty(settings: true); };
            s.Children.Add(size);
            var close = new GlassButton(null, "Done", accent: true);
            close.Click += () => done(true);
            s.Children.Add(SheetHost.Buttons(close));
            return new ScrollViewer { Content = s, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly };
        }, 600);
        if (_open is not null) _ = ShowArticle(_open, keepMode: true);
    }

    async Task RulesSheet()
    {
        await FreezeIfReading();
        while (true)
        {
            var options = Cfg.Rules.Select(r => ("\uE71C", r.Describe() + (r.FeedId is { } fid ? $" (only {S.Feed(fid)?.DisplayName ?? "a removed feed"})" : ""))).ToList();
            options.Insert(0, (Glyph.Add, "Add a rule…"));
            int i = await Sheets.Pick("Filters and rules", options, Cfg.Rules.Count == 0 ? "Hide, mark read or star stories that mention a word." : "Tap a rule to remove it.");
            if (i < 0) return;
            if (i == 0) { await AddRuleSheet(null); continue; }
            var rule = Cfg.Rules[i - 1];
            if (await Sheets.Confirm("Remove this rule?", rule.Describe(), "Remove", danger: true))
            {
                Cfg.Rules.Remove(rule);
                S.Touch(settings: true);
            }
        }
    }

    async Task AddRuleSheet(string? feedId)
    {
        await FreezeIfReading();
        var rule = await Sheets.Show<NewsRule?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("New rule", feedId is null ? "Applies to every feed." : "Only for " + (S.Feed(feedId)?.DisplayName ?? "this feed") + "."));
            var word = new GlassTextBox("Word or phrase", "", 17);
            s.Children.Add(word);
            var l1 = Ui.Text("LOOK IN", 13, Theme.SubText, FontWeights.SemiBold); l1.Margin = new Thickness(0, 14, 0, 4); s.Children.Add(l1);
            var field = new ChoiceChips(new[] { "Title and text", "Title only", "Author" }, 0);
            s.Children.Add(field);
            var l2 = Ui.Text("THEN", 13, Theme.SubText, FontWeights.SemiBold); l2.Margin = new Thickness(0, 14, 0, 4); s.Children.Add(l2);
            var act = new ChoiceChips(new[] { "Hide the story", "Mark it read", "Star it" }, 0);
            s.Children.Add(act);
            var cancel = new GlassButton(null, "Cancel");
            var go = new GlassButton(null, "Add rule", accent: true);
            cancel.Click += () => done(null);
            go.Click += () =>
            {
                if (word.Text.Trim().Length == 0) { word.Box.Focus(); return; }
                done(new NewsRule { Keyword = word.Text.Trim(), Field = (RuleField)field.Selected, Action = (RuleAction)act.Selected, FeedId = feedId });
            };
            s.Children.Add(SheetHost.Buttons(cancel, go));
            word.Loaded += (_, _) => word.Box.Focus();
            return s;
        }, 560);
        if (rule is null) return;
        Cfg.Rules.Add(rule);
        // Mark-read and star rules also apply to what's already here.
        if (rule.Action != RuleAction.Hide)
            foreach (var a in S.AllArticles.Where(rule.Matches).ToList())
            {
                if (rule.Action == RuleAction.MarkRead) a.Read = true; else a.Starred = true;
                S.MarkDirty(a.FeedId);
            }
        S.Touch(settings: true);
        Toast("Rule added: " + rule.Describe());
    }
}

/// <summary>One story in the list: a magazine card or a compact row, swipeable (right: read/unread, left: read later).</summary>
sealed class ArticleRow
{
    readonly NewsWindow _w;
    readonly bool _compact;
    public Article Article { get; }
    public SwipeRow Element { get; }
    readonly TextBlock _title;
    readonly Border _dot;
    readonly TextBlock _star;
    readonly TextBlock _later;
    readonly Border _surface;

    public ArticleRow(NewsWindow w, Article a, CardSize size)
    {
        _w = w;
        bool compact = size.List;
        _compact = compact;
        Article = a;
        var p = w.P;
        _title = Ui.Text(a.Title, size.TitleSize, p.Text, FontWeights.SemiBold, wrap: true);
        _title.MaxHeight = Theme.Fs(size.TitleSize) * 1.4 * size.TitleLines;
        _title.TextTrimming = TextTrimming.CharacterEllipsis;
        _dot = new Border { Width = 9, Height = 9, CornerRadius = new CornerRadius(5), Background = Theme.AccentBrush, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        _star = Ui.Icon(Glyph.StarFill, 12, new SolidColorBrush(Color.FromRgb(0xFF, 0xCC, 0x00)));
        _star.Margin = new Thickness(6, 0, 0, 0);
        _later = Ui.Icon("\uE7BC", 12, p.AccentInk);
        _later.Margin = new Thickness(6, 0, 0, 0);

        var meta = new StackPanel { Orientation = Orientation.Horizontal };
        meta.Children.Add(_dot);
        var source = Ui.Text(w.FeedName(a), 13, p.SubText, FontWeights.SemiBold);
        source.MaxWidth = 220;
        meta.Children.Add(source);
        meta.Children.Add(Ui.Text("  ·  " + NewsApp.Ago(a.Published), 13, p.SubText));
        meta.Children.Add(_star);
        meta.Children.Add(_later);

        var preview = Ui.Text(a.Preview, size.PreviewSize, p.SubText, wrap: true);
        preview.TextTrimming = TextTrimming.CharacterEllipsis;
        preview.MaxHeight = Theme.Fs(size.PreviewSize) * 1.4 * size.PreviewLines;

        if (compact)
        {
            var g = new Grid { Margin = new Thickness(14, 10, 14, 10) };
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var text = new StackPanel();
            text.Children.Add(meta);
            _title.Margin = new Thickness(0, 4, 0, 2);
            text.Children.Add(_title);
            if (a.Preview.Length > 0) text.Children.Add(preview);
            g.Children.Add(text);
            if (a.Image is not null)
            {
                var img = new Image { Width = 72, Height = 72, Stretch = Stretch.UniformToFill };
                var frame = new Border { Width = 72, Height = 72, Margin = new Thickness(12, 0, 0, 0), Background = p.CardHover, Child = img, VerticalAlignment = VerticalAlignment.Top };
                frame.Clip = new RectangleGeometry(new Rect(0, 0, 72, 72), 10, 10);
                Grid.SetColumn(frame, 1);
                g.Children.Add(frame);
                _ = Load(img, frame, a.Image, 160);
            }
            _surface = new Border { Child = g, BorderBrush = p.Line, BorderThickness = new Thickness(0, 0, 0, 1), Background = p.Pane };
            Element = new SwipeRow(_surface, p.Pane, Right(), Left());
        }
        else
        {
            var stack = new StackPanel();
            if (a.Image is not null)
            {
                var img = new Image { Stretch = Stretch.UniformToFill, Height = size.ImageHeight };
                var frame = new Border { Height = size.ImageHeight, Background = p.CardHover, Child = img, ClipToBounds = true };
                stack.Children.Add(frame);
                _ = Load(img, frame, a.Image, size.MinWidth >= 440 ? 1000 : 640);
            }
            var inner = new StackPanel { Margin = new Thickness(16, 12, 16, 16) };
            inner.Children.Add(meta);
            _title.Margin = new Thickness(0, 6, 0, 6);
            inner.Children.Add(_title);
            if (a.Preview.Length > 0) inner.Children.Add(preview);
            stack.Children.Add(inner);
            _surface = new Border { Child = stack, Background = p.Card };
            Element = new SwipeRow(_surface, p.Card, Right(), Left()) { Margin = new Thickness(6), VerticalAlignment = VerticalAlignment.Top };
            Element.SizeChanged += (_, e) => Element.Clip = new RectangleGeometry(new Rect(e.NewSize), 18, 18);
        }
        Element.Tapped += () => _w.OpenFromList(Article);
        Element.MenuRequested += anchor => _w.ArticleMenu(Article, anchor);
        AutomationProperties.SetName(Element, a.Title);
        var rest = _surface.Background;
        Element.MouseEnter += (_, e) => { if (!Ui.FromTouch(e)) _surface.Background = p.CardHover; };
        Element.MouseLeave += (_, _) => _surface.Background = rest;
        Update();
    }

    SwipeSpec Right() => new("\uE8C3", "Read / unread", Color.FromRgb(0x0A, 0x84, 0xFF), () => _w.ToggleRead(Article));
    SwipeSpec Left() => new("\uE7BC", "Read later", Color.FromRgb(0xFF, 0x9F, 0x0A), () => _w.ToggleLater(Article));

    static async Task Load(Image img, Border frame, string url, int width)
    {
        var bmp = await RemoteImages.Load(url, width);
        if (bmp is null || bmp.PixelWidth < 40) { frame.Visibility = Visibility.Collapsed; return; }
        img.Source = bmp;
        img.Opacity = 0;
        Anim.Fade(img, 1, 200);
    }

    public void Update()
    {
        var p = _w.P;
        _dot.Visibility = Article.Read ? Visibility.Collapsed : Visibility.Visible;
        _title.Foreground = Article.Read ? p.SubText : p.Text;
        _title.FontWeight = Article.Read ? FontWeights.Normal : FontWeights.SemiBold;
        _star.Visibility = Article.Starred ? Visibility.Visible : Visibility.Collapsed;
        _later.Visibility = Article.ReadLater ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetItemStatus(Element, (Article.Read ? "Read" : "Unread") + (Article.Starred ? ", starred" : "") + (Article.ReadLater ? ", read later" : ""));
    }
}
