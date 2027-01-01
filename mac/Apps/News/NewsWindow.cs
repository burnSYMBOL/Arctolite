using Arctolite.Core.Apps.News;
using Arctolite.Core.Notifications;
using Arctolite.Services;
using Arctolite.UI.Apps.Music;

namespace Arctolite.UI.Apps.News;

/// <summary>
/// Arctolite News' window: feeds and folders at the left, the stories as cards or a list, and a calm reader over both.
/// This part has the frame, the sidebar, the list, refreshing and the keys; NewsReader.cs the reader, NewsSheets.cs the rest.
/// </summary>
public sealed partial class NewsWindow : AppWindow
{
    enum ViewKind { All, Today, Unread, Starred, ReadLater, Folder, Feed }

    internal static readonly SolidColorBrush Unread = new(Skin.ArctoliteBlue), Gold = new(Color.FromRgb(0xFF, 0xB8, 0x00)), Orange = new(Color.FromRgb(0xFF, 0x9F, 0x0A));

    readonly NewsStore S = NewsStore.Shared;
    NewsSettings Cfg => S.Settings;

    ViewKind _kind = ViewKind.All;
    string? _key; // folder name or feed id
    string _query = "";

    readonly Grid _layout = new();
    readonly Border _side = new();
    readonly StackPanel _sideList = new() { Margin = new Thickness(10, 4, 10, 24) };
    readonly ScrollViewer _sideScroll;
    readonly Grid _drawer = new() { IsVisible = false };
    readonly Grid _main = new();
    readonly GlassTextBox _search = new("Search stories");
    readonly Border _searchRow = new() { IsVisible = false, Padding = new Thickness(18, 0, 18, 8) };
    readonly VirtualGrid _list = new() { Pad = new Thickness(12, 0, 12, 24), Focusable = false };
    readonly Border _empty = new() { IsVisible = false };
    readonly TextBlock _viewTitle, _viewSub;
    readonly Debouncer _searching = new(TimeSpan.FromMilliseconds(180)), _scrolled = new(TimeSpan.FromMilliseconds(250));
    GlassButton? _refreshButton, _sideButton, _moreButton, _sizeButton;

    List<Article> _items = new();
    readonly Dictionary<string, ArticleRow> _rows = new(); // the ones on screen
    int _seen; // stories before this one were scrolled past
    bool _narrow, _listStale;

    public NewsWindow() : base(NewsApp.Info, NewsStore.Shared.Settings.Look, 1240, 820)
    {
        _viewTitle = Ui.Text("", 24, P.Text, FontWeight.Bold);
        _viewSub = Ui.Text("", 13, P.SubText);
        _sideScroll = Kit.Scroller(_sideList);
        _list.ScrollChanged += (_, _) => { if (Cfg.MarkReadOnScroll) _scrolled.Run(MarkScrolledPast); };

        ((Control)_list.Content!).VerticalAlignment = VerticalAlignment.Top; // a few stories start at the top, not in the middle

        BuildActions();
        BuildLayout();
        BuildReader();

        _search.Box.TextChanged += (_, _) => _searching.Run(() => { if (_query == _search.Text.Trim()) return; _query = _search.Text.Trim(); RenderList(); _list.ScrollToTop(); });
        _search.Box.KeyDown += (_, e) => { if (e.Key == Key.Escape) { ToggleSearch(false); e.Handled = true; } };

        S.Changed += OnStoreChanged;
        S.RefreshStateChanged += OnRefreshState;
        LookChanged += Rebuild;
        SizeChanged += (_, _) => { UpdateNarrow(); Arrange(); };
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        // Pinching the trackpad, or ⌘ and scrolling, over the stories: bigger or smaller cards.
        AddHandler(PointerTouchPadGestureMagnifyEvent, (_, e) => { if (_open is null && !Sheets.IsOpen) { e.Handled = true; PinchSize(1 + e.Delta.X); } }, RoutingStrategies.Tunnel);
        _list.AddHandler(PointerWheelChangedEvent, (_, e) => { if (e.KeyModifiers.HasFlag(KeyModifiers.Meta)) { e.Handled = true; PinchSize(Math.Pow(1.25, e.Delta.Y)); } }, RoutingStrategies.Tunnel);
        SetupSound();
        SetupRefreshing();
        SetupDrop();
        Closed += (_, _) =>
        {
            S.Changed -= OnStoreChanged;
            S.RefreshStateChanged -= OnRefreshState;
            _due.Stop(); _speaking.Stop(); Mac.Hush();
            S.SaveNow();
        };
        RenderSidebar();
        RenderList();
    }

    /// <summary>Starts something and lets it run; an error in it is shown like any other.</summary>
    static async void Go(Task t) => await t;

    // ───────── layout ─────────

    void BuildActions()
    {
        Actions.Children.Clear();
        Leading.Children.Clear();
        _sideButton = IconButton("sf:sidebar.left", "Show feeds", () => ToggleDrawer(!_drawer.IsVisible));
        _sideButton.IsVisible = _narrow;
        _sideButton.Margin = new Thickness(0, 0, 10, 0);
        Leading.Children.Add(_sideButton);
        AddAction(Glyph.Search, "Search (⌘F)", () => ToggleSearch(!_searchRow.IsVisible));
        AddAction(Glyph.Add, "Add feeds (⌘N)", () => Go(AddSheet()));
        _refreshButton = AddAction(Glyph.Refresh, "Refresh (⌘R)", () => Go(RefreshAll(true)));
        _sizeButton = AddAction("sf:square.grid.2x2", "Card size (pinch the stories, or ⌘ and scroll)", () => SizeMenu(_sizeButton));
        AddAction("sf:checkmark.circle", "Mark all as read (⇧A)", () => Go(MarkAllRead()));
        _moreButton = AddAction(Glyph.More, "More", () => MoreMenu(_moreButton));
        OnRefreshState();
    }

    void BuildLayout()
    {
        _layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(270) });
        _layout.ColumnDefinitions.Add(new ColumnDefinition()); _layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0) });
        _side.Child = _sideScroll;
        _side.BorderBrush = P.Line;
        _side.BorderThickness = new Thickness(0, 0, 1, 0);

        _main.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _main.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _main.RowDefinitions.Add(new RowDefinition());
        var head = new StackPanel { Margin = new Thickness(22, 4, 16, 10) };
        head.Children.Add(_viewTitle);
        head.Children.Add(_viewSub);
        _main.Children.Add(head);
        _searchRow.Child = _search;
        Grid.SetRow(_searchRow, 1);
        _main.Children.Add(_searchRow);
        Grid.SetRow(_list, 2);
        _main.Children.Add(_list);
        Grid.SetRow(_empty, 2);
        _main.Children.Add(_empty);
        Grid.SetColumn(_main, 1);
        _layout.Children.Add(_main);

        // The narrow-window drawer: the sidebar slides over the list.
        var dim = new Border { Background = new SolidColorBrush(Color.FromArgb(0x66, 0, 0, 0)) };
        dim.PointerPressed += (_, e) => { e.Handled = true; ToggleDrawer(false); };
        _drawer.Children.Add(dim);
        Grid.SetColumnSpan(_drawer, 3);
        _layout.Children.Add(_drawer);

        Body.Children.Add(_layout);
        BuildBeside();
        UpdateNarrow(force: true);
    }

    void UpdateNarrow(bool force = false)
    {
        bool narrow = Bounds.Width > 0 && Bounds.Width < 880;
        if (narrow == _narrow && !force) return;
        _narrow = narrow;
        if (_side.Parent is Panel old) old.Children.Remove(_side);
        if (narrow)
        {
            _layout.ColumnDefinitions[0].Width = new GridLength(0);
            _side.Width = 290;
            _side.HorizontalAlignment = HorizontalAlignment.Left;
            _side.Background = P.Solid;
            _drawer.Children.Add(_side);
        }
        else
        {
            _layout.ColumnDefinitions[0].Width = new GridLength(270);
            _side.Width = double.NaN;
            _side.HorizontalAlignment = HorizontalAlignment.Stretch;
            _side.Background = Brushes.Transparent;
            Grid.SetColumn(_side, 0);
            _layout.Children.Insert(0, _side);
            _drawer.IsVisible = false;
        }
        if (_sideButton is not null) _sideButton.IsVisible = narrow;
    }

    void ToggleDrawer(bool open)
    {
        if (!_narrow) return;
        if (open && _open is not null) CloseReader();
        _drawer.IsVisible = open;
        if (open) { _drawer.Opacity = 0; Anim.FadeIn(_drawer, 140); }
    }

    void Rebuild()
    {
        _side.BorderBrush = P.Line;
        if (_narrow) _side.Background = P.Solid;
        _viewTitle.Foreground = P.Text;
        _viewSub.Foreground = P.SubText;
        BuildActions();
        BuildReaderTools(); Arrange();
        RenderSidebar();
        RenderList();
        if (_open is not null) Go(ShowArticle(_open, keepPlace: true));
    }

    void ToggleSearch(bool on)
    {
        if (on && _open is not null && !_beside) CloseReader();
        _searchRow.IsVisible = on;
        if (on) Dispatcher.UIThread.Post(() => { _search.Box.Focus(); _search.Box.SelectAll(); }, DispatcherPriority.Input);
        else { _searching.Cancel(); _search.Text = ""; if (_query.Length > 0) { _query = ""; RenderList(); } _list.Focus(); }
    }

    // ───────── sidebar ─────────

    void RenderSidebar()
    {
        double at = _sideScroll.Offset.Y;
        _sideList.Children.Clear();
        int unread = S.AllArticles.Count(a => !a.Read && !S.Hidden(a)); DockCount(unread);
        _sideList.Children.Add(SideRow("sf:newspaper", "All articles", unread, _kind == ViewKind.All, () => Select(ViewKind.All, null)));
        _sideList.Children.Add(SideRow("sf:sun.max", "Today", S.AllArticles.Count(a => !a.Read && IsToday(a) && !S.Hidden(a)), _kind == ViewKind.Today, () => Select(ViewKind.Today, null)));
        _sideList.Children.Add(SideRow("sf:largecircle.fill.circle", "Unread", unread, _kind == ViewKind.Unread, () => Select(ViewKind.Unread, null)));
        _sideList.Children.Add(SideRow("sf:star", "Starred", S.AllArticles.Count(a => a.Starred), _kind == ViewKind.Starred, () => Select(ViewKind.Starred, null)));
        _sideList.Children.Add(SideRow("sf:bookmark", "Read later", S.AllArticles.Count(a => a.ReadLater), _kind == ViewKind.ReadLater, () => Select(ViewKind.ReadLater, null)));

        if (S.Feeds.Count == 0 && !S.FolderNames.Any())
        {
            var hint = Text("No feeds yet. Click + to add a site, pick popular feeds or import an OPML file.", 13, sub: true, wrap: true);
            hint.Margin = new Thickness(12, 18, 12, 0);
            _sideList.Children.Add(hint);
            return;
        }
        var label = Text("FEEDS", 12, sub: true, weight: FontWeight.SemiBold);
        label.Margin = new Thickness(14, 18, 0, 6);
        _sideList.Children.Add(label);

        foreach (var folder in S.FolderNames.ToList())
        {
            var feeds = InFolder(folder).OrderBy(f => f.DisplayName, StringComparer.CurrentCultureIgnoreCase).ToList();
            bool shut = Cfg.Collapsed.Contains(folder);
            _sideList.Children.Add(SideRow(shut ? "sf:chevron.right" : "sf:chevron.down", folder, feeds.Sum(f => S.UnreadCount(f.Id)), _kind == ViewKind.Folder && _key == folder, () => Select(ViewKind.Folder, folder), menu: () => FolderMenu(folder), glyphClick: () =>
            {
                if (!Cfg.Collapsed.Remove(folder)) Cfg.Collapsed.Add(folder);
                S.MarkDirty(settings: true);
                RenderSidebar();
            }));
            if (!shut) foreach (var f in feeds) _sideList.Children.Add(FeedRow(f, indent: true));
        }
        foreach (var f in S.Feeds.Where(f => string.IsNullOrWhiteSpace(f.Folder)).OrderBy(f => f.DisplayName, StringComparer.CurrentCultureIgnoreCase))
            _sideList.Children.Add(FeedRow(f, indent: false));
        if (at > 0) Dispatcher.UIThread.Post(() => _sideScroll.ScrollToVerticalOffset(at), DispatcherPriority.Loaded);
    }

    IEnumerable<Subscription> InFolder(string? folder) => S.Feeds.Where(f => string.Equals(f.Folder, folder, StringComparison.CurrentCultureIgnoreCase));

    Control FeedRow(Subscription f, bool indent)
    {
        var row = SideRow(null, f.DisplayName, S.UnreadCount(f.Id), _kind == ViewKind.Feed && _key == f.Id, () => Select(ViewKind.Feed, f.Id), menu: () => FeedMenu(f), icon: FeedIcon(f), error: f.Error);
        row.Margin = new Thickness(indent ? 20 : 0, 0, 0, 2);
        return row;
    }

    static Control FeedIcon(Subscription f)
    {
        var letter = f.DisplayName.Trim().FirstOrDefault(char.IsLetterOrDigit);
        uint seed = 0; foreach (var c in f.Url) seed = seed * 31 + c;
        var t = Ui.Text(letter == default ? "•" : char.ToUpperInvariant(letter).ToString(), 11, Brushes.White, FontWeight.Bold);
        t.HorizontalAlignment = HorizontalAlignment.Center;
        var square = new Border { Width = 20, Height = 20, CornerRadius = new CornerRadius(5), ClipToBounds = true, Background = new SolidColorBrush(HslColor.ToRgb(seed % 360, 0.5, 0.45)), Child = t };
        if (!Uri.TryCreate(f.SiteUrl ?? f.Url, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https")) return square;
        Go(LoadIcon(square, f.IconUrl is { Length: > 0 } icon && !icon.EndsWith(".svg", StringComparison.OrdinalIgnoreCase) && icon.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? icon : $"{u.Scheme}://{u.Authority}/favicon.ico"));
        return square;
    }

    /// <summary>Site icons already tried this session (null: the site has none we can show), so redraws don't ask again.</summary>
    static readonly Dictionary<string, Bitmap?> Icons = new();

    static async Task LoadIcon(Border square, string url)
    {
        if (!Icons.TryGetValue(url, out var bmp))
        {
            Icons[url] = null;
            bmp = await RemoteImages.Load(url, 48);
            Icons[url] = bmp = bmp is { PixelSize.Width: >= 8 } ? bmp : null;
        }
        if (bmp is null) return;
        var img = new Image { Source = bmp, Stretch = Stretch.UniformToFill }; RenderOptions2.HighQuality(img);
        square.Child = img; square.Background = Brushes.Transparent;
    }

    Border SideRow(string? glyph, string text, int count, bool selected, Action click, Action? menu = null, Control? icon = null, Action? glyphClick = null, string? error = null)
    {
        var g = new Grid { MinHeight = 34 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Control lead = icon ?? Ui.Icon(glyph ?? "", glyphClick is null ? 15 : 11, selected ? P.AccentInk : P.SubText);
        lead.HorizontalAlignment = glyphClick is null ? HorizontalAlignment.Left : HorizontalAlignment.Center;
        lead.VerticalAlignment = VerticalAlignment.Center;
        if (glyphClick is not null)
        {
            var hit = new Border { Background = Brushes.Transparent, Child = lead, Width = 26, HorizontalAlignment = HorizontalAlignment.Left, Cursor = Cursors.Hand };
            hit.OnClick(glyphClick);
            AutomationProperties.SetName(hit, "Open or close " + text);
            lead = hit;
        }
        g.Children.Add(lead);
        var name = Ui.Text(text, 14, P.Text, selected ? FontWeight.SemiBold : FontWeight.Normal);
        Grid.SetColumn(name, 1);
        g.Children.Add(name);
        if (error is not null)
        {
            var warn = Ui.Icon("sf:exclamationmark.triangle", 12, Orange);
            warn.ToolTip = error;
            warn.Margin = new Thickness(6, 0, 0, 0);
            Grid.SetColumn(warn, 2);
            g.Children.Add(warn);
        }
        else if (count > 0)
        {
            var c = Ui.Text(count > 9999 ? "9999+" : count.ToString(), 12, P.SubText);
            c.Margin = new Thickness(8, 0, 2, 0);
            Grid.SetColumn(c, 2);
            g.Children.Add(c);
        }
        var b = new Border { Child = g, CornerRadius = new CornerRadius(9), Padding = new Thickness(8, 0, 8, 0), Margin = new Thickness(0, 0, 0, 2), Background = selected ? P.CardHover : Brushes.Transparent };
        AutomationProperties.SetName(b, text);
        AutomationProperties.SetItemStatus(b, (count > 0 ? count + " unread" : "") + (error is null ? "" : " " + error));
        Kit.Pressable(b, click, menu, selected ? null : P.Card);
        return b;
    }

    void Select(ViewKind kind, string? key)
    {
        _kind = kind;
        _key = key;
        CloseReader();
        ToggleDrawer(false);
        RenderSidebar();
        RenderList(toTop: true);
    }

    // ───────── the story list ─────────

    string ViewName => _kind switch
    {
        ViewKind.Today => "Today",
        ViewKind.Unread => "Unread",
        ViewKind.Starred => "Starred",
        ViewKind.ReadLater => "Read later",
        ViewKind.Folder => _key ?? "Folder",
        ViewKind.Feed => S.Feed(_key ?? "")?.DisplayName ?? "Feed",
        _ => "All articles",
    };

    static bool IsToday(Article a) => a.Published.LocalDateTime.Date == DateTime.Today;

    /// <summary>Beside the list the open story keeps its place there, read or not.</summary>
    bool Shown(Article a) => _beside && a == _open;
    List<Article> ComputeItems()
    {
        IEnumerable<Article> src = _kind switch
        {
            ViewKind.Folder => InFolder(_key).SelectMany(f => S.ArticlesOf(f.Id)),
            ViewKind.Feed => S.ArticlesOf(_key ?? ""),
            _ => S.AllArticles,
        };
        src = src.Where(a => !S.Hidden(a));
        src = _kind switch
        {
            ViewKind.Today => src.Where(IsToday),
            ViewKind.Unread => src.Where(a => !a.Read || Shown(a)),
            ViewKind.Starred => src.Where(a => a.Starred),
            ViewKind.ReadLater => src.Where(a => a.ReadLater),
            ViewKind.Folder or ViewKind.Feed when Cfg.UnreadOnly => src.Where(a => !a.Read || Shown(a)),
            _ => src,
        };
        if (_query.Length > 0)
        {
            var names = S.Feeds.ToDictionary(f => f.Id, f => f.DisplayName);
            src = src.Where(a => NewsMerge.MatchesSearch(a, _query, names.GetValueOrDefault(a.FeedId)));
        }
        return (Cfg.OldestFirst ? src.OrderBy(a => a.Published) : src.OrderByDescending(a => a.Published)).ToList();
    }

    CardSize Size_ => CardSizes.All[SizeIndex];

    /// <summary>Shows the stories of the chosen view. The story at the top stays there, unless you were at the very top (then new ones show).</summary>
    void RenderList(bool toTop = false)
    {
        double y = _list.Offset.Y; Article? top = null; double by = 0;
        if (!toTop && y > 4 && _items.Count > 0) { int i = Math.Clamp(_list.TopIndex, 0, _items.Count - 1); top = _items[i]; by = y - _list.RowTop(i); }
        _items = ComputeItems();
        _rows.Clear();
        _viewTitle.Text = _query.Length > 0 ? $"“{_query}”" : ViewName;
        UpdateCounts();
        var size = Size_; double h = ArticleRow.HeightOf(size);
        _list.Set(_items.Count, i => Row(i, size), _ => h, size.List ? 0 : size.MinWidth);
        int at = top is null ? 0 : Math.Max(0, _items.IndexOf(top));
        if (top is null) { by = 0; if (toTop) _list.ScrollToTop(); }
        _seen = at;
        if (at > 0 || by != 0) { _list.ScrollToRow(at, by); Dispatcher.UIThread.Post(() => _list.ScrollToRow(at, by), DispatcherPriority.Loaded); }
        _empty.IsVisible = _items.Count == 0;
        _list.IsVisible = _items.Count > 0;
        if (_items.Count == 0) ShowEmpty();
    }

    Control Row(int i, CardSize size)
    {
        var row = new ArticleRow(this, _items[i], i, size);
        _rows[row.Article.Id] = row; row.Chosen = row.Article == _sel;
        return size.List ? row : new Border { Child = row };
    }

    /// <summary>The story at the top of the list (for the checks).</summary>
    internal string? TopStory => _items.ElementAtOrDefault(_list.TopIndex)?.Title;

    /// <summary>A row went out of sight.</summary>
    internal void Left(ArticleRow row) { if (_rows.TryGetValue(row.Article.Id, out var r) && r == row) _rows.Remove(row.Article.Id); }

    void ShowEmpty()
    {
        var s = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 760, Margin = new Thickness(24, 0, 24, 40) };
        _empty.Child = new ScrollViewer { Content = s, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        void Line(string glyph, string title, string sub)
        {
            var icon = Ui.Icon(glyph, 42, P.SubText);
            icon.Margin = new Thickness(0, 0, 0, 14);
            s.Children.Add(icon);
            var t = Text(title, 22, weight: FontWeight.SemiBold, wrap: true);
            t.HorizontalAlignment = HorizontalAlignment.Center; t.TextAlignment = TextAlignment.Center;
            s.Children.Add(t);
            var d = Text(sub, 14, sub: true, wrap: true);
            d.TextAlignment = TextAlignment.Center;
            d.HorizontalAlignment = HorizontalAlignment.Center; d.MaxWidth = 580;
            d.Margin = new Thickness(0, 8, 0, 18);
            s.Children.Add(d);
        }
        if (!S.Loaded.IsCompleted && S.Feeds.Count > 0) return; // the stories are on their way from disk
        if (S.Feeds.Count == 0)
        {
            Line("sf:newspaper", "Follow your favourite sites", "Nothing is followed until you choose it. Start with a pack, pick single feeds, add a website, or bring your subscriptions from another reader (an OPML file, or drop it here).");
            var packs = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 16) };
            foreach (var c in PopularFeeds.All)
            {
                var pack = new StackPanel { Width = 128, Margin = new Thickness(0, 12, 0, 10) };
                var i = Ui.Icon(PackGlyph(c.Name), 22, Unread); i.Margin = new Thickness(0, 0, 0, 8); pack.Children.Add(i);
                var n = Text(c.Name, 14, weight: FontWeight.SemiBold); n.HorizontalAlignment = HorizontalAlignment.Center; pack.Children.Add(n);
                var few = Text($"{Math.Min(PackSize, c.Feeds.Count)} feeds", 12, sub: true); few.HorizontalAlignment = HorizontalAlignment.Center; pack.Children.Add(few);
                var card = Card(pack, 14, new Thickness(6, 0)); card.Margin = new Thickness(5);
                card.ToolTip = string.Join(", ", c.Feeds.Take(PackSize).Select(f => f.Name));
                AutomationProperties.SetName(card, "Follow the " + c.Name + " pack");
                Kit.Pressable(card, () => Go(FollowPack(c)), null, P.CardHover);
                packs.Children.Add(card);
            }
            s.Children.Add(packs);
            var row = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center };
            void Big(string glyph, string text, bool accent, Func<Task> act) { var b = new GlassButton(glyph, text, accent: accent) { Margin = new Thickness(5) }; b.Click += () => Go(act()); row.Children.Add(b); }
            Big(Glyph.Add, "Add a site or feed", true, () => AddSheet());
            Big("sf:checklist", "Popular feeds", false, PopularSheet);
            Big("sf:square.and.arrow.down", "Import OPML or XML file", false, ImportOpml);
            s.Children.Add(row);
            return;
        }
        if (_query.Length > 0) Line(Glyph.Search, "No matches", "Nothing in this view mentions “" + _query + "”.");
        else switch (_kind)
        {
            case ViewKind.Starred: Line("sf:star", "No starred stories", "Star a story to keep it here (starred stories are never cleaned up)."); break;
            case ViewKind.ReadLater: Line("sf:bookmark", "Nothing saved for later", "Click the bookmark on a story, or press L while reading, to save it for later."); break;
            case ViewKind.Today: Line("sf:sun.max", "Nothing from today yet", S.IsRefreshing ? "Checking for new stories…" : "Stories published today show up here. Press ⌘R to check now."); break;
            case ViewKind.Feed when S.Feed(_key ?? "")?.Error is { } err: Line("sf:exclamationmark.triangle", "This feed isn't working", err); break;
            default: Line("sf:checkmark", "All caught up", S.IsRefreshing ? "Checking for new stories…" : "There's nothing new here. Press ⌘R to check again."); break;
        }
    }

    internal static string PackGlyph(string name) => "sf:" + name switch { "News" => "globe.americas", "Tech" => "cpu", "Apple" => "apple.logo", "Gaming" => "gamecontroller", "Science" => "atom", "Sports" => "sportscourt", "Business" => "chart.line.uptrend.xyaxis", "Entertainment" => "film", _ => "paintpalette" };

    // ───────── card size ─────────

    /// <summary>Where the feed is on the size scale (0 the compact list, then Small, Medium, Large, Extra large cards).</summary>
    int SizeIndex => CardSizes.Index(Cfg.Compact, Cfg.CardSize);
    double _pinched = 1;
    DateTime _pinchAt;

    /// <summary>Changes the card size (saved), keeping the story at the top of the feed in view.</summary>
    void SetCardSize(int index, bool toast = true)
    {
        index = CardSizes.Clamp(index);
        if (index == SizeIndex) return;
        int top = _items.Count > 0 ? _list.TopIndex : 0; bool away = _list.Offset.Y > 4;
        Cfg.Compact = index == 0;
        if (index > 0) Cfg.CardSize = index;
        S.MarkDirty(settings: true);
        RenderList(toTop: true);
        if (away) { _list.ScrollToRow(top); Dispatcher.UIThread.Post(() => _list.ScrollToRow(top), DispatcherPriority.Loaded); }
        // A quick fade so the new layout settles in rather than jumps.
        _list.Opacity = 0.35;
        Anim.Fade(_list, 1, 200);
        if (toast) Toast(Size_.List ? "Compact list" : Size_.Name + " cards");
    }

    void PinchSize(double scale)
    {
        if ((DateTime.Now - _pinchAt).TotalMilliseconds > 700) _pinched = 1;
        _pinchAt = DateTime.Now;
        int steps = CardSizes.Steps(ref _pinched, scale);
        if (steps != 0) SetCardSize(SizeIndex + steps);
    }

    void SizeMenu(Control? anchor)
    {
        int now = SizeIndex;
        ShowMenu(CardSizes.All.Select((c, k) => new MenuItemSpec(k == now ? Glyph.Check : c.List ? "sf:list.bullet" : "sf:square.grid.2x2", c.List ? "Compact list" : c.Name + " cards", () => SetCardSize(k, toast: false))).ToList(), anchor);
    }

    // ───────── marks ─────────

    void MarkScrolledPast()
    {
        if (!Cfg.MarkReadOnScroll || _open is not null || _items.Count == 0) return;
        int top = _list.TopIndex; bool any = false;
        for (int i = Math.Max(0, _seen); i < top && i < _items.Count; i++)
            if (!_items[i].Read) { _items[i].Read = true; S.MarkDirty(_items[i].FeedId); if (_rows.TryGetValue(_items[i].Id, out var r)) r.Update(); any = true; }
        _seen = Math.Max(_seen, top);
        if (any) { RenderSidebar(); UpdateCounts(); }
    }

    void UpdateCounts()
    {
        int unread = _items.Count(a => !a.Read);
        _viewSub.Text = _items.Count == 0 ? "" : unread > 0 ? $"{unread:N0} unread of {_items.Count:N0}" : _items.Count == 1 ? "1 story" : $"{_items.Count:N0} stories";
    }

    /// <summary>A story changed (read, star…): redraw its row and the counts, and save soon.</summary>
    void Changed(Article a)
    {
        if (_rows.TryGetValue(a.Id, out var row)) row.Update();
        S.MarkDirty(a.FeedId);
        RenderSidebar();
        UpdateCounts();
        if (_open == a) BuildReaderTools();
    }

    internal void ToggleRead(Article a) { a.Read = !a.Read; Changed(a); }
    internal void ToggleStar(Article a) { a.Starred = !a.Starred; Changed(a); Toast(a.Starred ? "Starred" : "Removed the star"); }
    internal void ToggleLater(Article a) { a.ReadLater = !a.ReadLater; Changed(a); Toast(a.ReadLater ? "Saved for later" : "Removed from Read later"); }

    internal string FeedName(Article a) => S.Feed(a.FeedId)?.DisplayName ?? "";

    static bool IsWeb(string? link) => link is not null && Uri.TryCreate(link, UriKind.Absolute, out var u) && u.Scheme is "http" or "https";

    internal void ArticleMenu(Article a, Control? anchor)
    {
        var items = new List<MenuItemSpec>();
        if (_open is null) items.Add(Cfg.OpenInBrowser ? new("sf:doc.plaintext", "Open here", () => OpenArticle(a)) : new("sf:safari", "Open in browser", () => OpenPage(a), IsWeb(a.Link)));
        items.AddRange([
            new(a.Read ? "sf:circle.fill" : "sf:checkmark", a.Read ? "Mark as unread" : "Mark as read", () => ToggleRead(a), Hint: "M"),
            new(a.Starred ? "sf:star.slash" : "sf:star", a.Starred ? "Remove star" : "Star", () => ToggleStar(a), Hint: "S"),
            new(a.ReadLater ? "sf:bookmark.slash" : "sf:bookmark", a.ReadLater ? "Remove from Read later" : "Read later", () => ToggleLater(a), Hint: "L"),
        ]);
        if (IsSound(a)) items.Add(new("sf:headphones", "Listen to the episode", () => PlaySound(a)));
        if (_open is not null) items.Add(new("sf:safari", "Open original page", () => OpenPage(a), IsWeb(a.Link), Hint: "V"));
        items.AddRange([
            new("sf:square.and.arrow.up", "Share…", () => ShareStory(a, anchor)),
            new(Glyph.Copy, "Copy link", () => { Go(Ui.Copy(this, a.Link!)); Toast("Link copied"); }, a.Link is not null),
        ]);
        if (AskAI.Available) items.AddRange([new("-", "-", null), new(Glyph.Smart, "Summarise with Arctolite AI", () => Go(AskArctolite(a, "Summarise this story."))), new("sf:text.bubble", "Ask Arctolite AI about this story…", () => Go(AskArctolite(a, "")))]);
        items.AddRange([
            new("-", "-", null),
            new("sf:arrow.up.to.line", "Mark all above as read", () => MarkBeside(a, true), _items.IndexOf(a) > 0),
            new("sf:arrow.down.to.line", "Mark all below as read", () => MarkBeside(a, false), _items.IndexOf(a) is >= 0 and var at && at < _items.Count - 1),
            new("sf:line.3.horizontal.decrease", "Filter this feed by a word…", () => Go(AddRuleSheet(a.FeedId))),
        ]);
        ShowMenu(items, anchor, a.Title.Length > 60 ? a.Title[..60] + "…" : a.Title);
    }

    /// <summary>Marks the stories above or below one in the list as read (that one stays as it is).</summary>
    void MarkBeside(Article a, bool above)
    {
        int at = _items.IndexOf(a); if (at < 0) return; var some = (above ? _items.Take(at) : _items.Skip(at + 1)).Where(x => !x.Read).ToList();
        if (some.Count == 0) { Toast(above ? "Nothing unread above it" : "Nothing unread below it"); return; }
        SetRead(some, true);
        Toast(some.Count == 1 ? "Marked 1 as read" : $"Marked {some.Count:N0} as read", "Undo", () => SetRead(some, false));
    }

    /// <summary>The Mac's share menu with the story's address and title.</summary>
    void ShareStory(Article a, Control? at)
    {
        if (IsWeb(a.Link) ? ShareMenu.Address(at ?? this, a.Link!, a.Title) : ShareMenu.Text(at ?? this, a.Title + "\n\n" + a.Preview)) return;
        Go(Ui.Copy(this, a.Link ?? a.Title)); Toast(a.Link is null ? "Couldn't share it; the title was copied instead" : "Couldn't share it; the link was copied instead");
    }

    /// <summary>The number of unread stories on the icon in the Dock.</summary>
    void DockCount(int unread)
    {
        var text = Cfg.DockCount && unread > 0 ? unread > 9999 ? "9999+" : unread.ToString() : ""; if (text == DockText) return; DockText = text; if (MacApp.Headless) return;
        Mac.Pool(() => { Mac.Send(Mac.Send(Mac.Send(Mac.C("NSApplication"), Mac.S("sharedApplication")), Mac.S("dockTile")), Mac.S("setBadgeLabel:"), text == "" ? 0 : Mac.Str(text)); return 0; });
    }
    internal string DockText { get; private set; } = "";

    // ───────── the keys in the list ─────────

    Article? _sel; int _selAt; bool _tabbing;
    internal string? Chosen => _sel?.Title;

    /// <summary>Puts the ring round a story and brings it into view.</summary>
    void Choose(int i, bool show = true)
    {
        if (i < 0 || i >= _items.Count) return;
        if (_sel is not null && _rows.TryGetValue(_sel.Id, out var old)) old.Chosen = false;
        _sel = _items[i]; _selAt = i;
        if (show && _list.IsVisible)
        {
            double top = _list.RowTop(i), h = Math.Max(40, _list.RowTop(i + _list.Columns) - top), y = _list.Offset.Y, view = _list.Viewport.Height;
            if (top < y) _list.ScrollToVerticalOffset(i < _list.Columns ? 0 : top - 8); else if (top + h > y + view) _list.ScrollToVerticalOffset(Math.Min(top - 8, top + h - view + 12));
        }
        if (_rows.TryGetValue(_sel.Id, out var now)) now.Chosen = true;
    }
    void ChooseBy(int by)
    {
        if (_items.Count == 0) return; int now = _sel is null ? -1 : _items.IndexOf(_sel);
        if (now < 0) { Choose(_sel is null ? Math.Clamp(_list.TopIndex, 0, _items.Count - 1) : Math.Min(_selAt, _items.Count - 1)); return; }
        int to = now + by; if (to < 0 || to >= _items.Count) { if (Math.Abs(by) == 1) return; to = to < 0 ? now : now / _list.Columns < (_items.Count - 1) / _list.Columns ? _items.Count - 1 : now; }
        Choose(to);
    }

    /// <summary>Opens the next story you haven't read: below this one, else from the top.</summary>
    void NextUnread()
    {
        int from = _open is not null ? _items.IndexOf(_open) : _sel is not null ? _items.IndexOf(_sel) : -1;
        int i = _items.FindIndex(Math.Min(from + 1, _items.Count), a => !a.Read); if (i < 0) i = _items.FindIndex(a => !a.Read && a != _open);
        if (i < 0) { Toast("Nothing unread left here"); return; }
        Choose(i); OpenArticle(_items[i]);
    }

    /// <summary>Keys for the list. False: not one of ours.</summary>
    bool ListKey(Key key, bool shift, KeyEventArgs e)
    {
        // Someone who went to a button with Tab means that button with Return and the space bar.
        if (_tabbing && key is Key.Enter or Key.Space && e.Source is not NewsWindow) return false;
        switch (key)
        {
            case Key.Down: ChooseBy(_list.Columns); return true;
            case Key.Up: ChooseBy(-_list.Columns); return true;
            case Key.Right: ChooseBy(1); return true;
            case Key.Left: ChooseBy(-1); return true;
            case Key.Home: Choose(0); return true;
            case Key.End: Choose(_items.Count - 1); return true;
            case Key.PageDown or Key.PageUp: _list.ScrollToVerticalOffset(_list.Offset.Y + (key == Key.PageUp ? -1 : 1) * (_list.Viewport.Height - 60)); return true;
            case Key.Enter or Key.Space: if (_items.Count == 0) return false; if (_sel is null || !_items.Contains(_sel)) ChooseBy(0); if (_sel is not null) OpenFromList(_sel); return true;
            case Key.N: NextUnread(); return true;
        }
        if (_sel is not { } a || !_items.Contains(a) || shift) return false;
        switch (key)
        {
            case Key.S: ToggleStar(a); return true;
            case Key.L: ToggleLater(a); return true;
            case Key.M: ToggleRead(a); return true;
            case Key.V when IsWeb(a.Link): OpenPage(a); return true;
        }
        return false;
    }

    void SetRead(List<Article> list, bool read)
    {
        foreach (var a in list) { a.Read = read; S.MarkDirty(a.FeedId); if (_rows.TryGetValue(a.Id, out var r)) r.Update(); }
        RenderSidebar();
        UpdateCounts();
        if (_open is not null) BuildReaderTools();
    }

    async Task MarkAllRead()
    {
        var unread = _items.Where(a => !a.Read).ToList();
        if (unread.Count == 0) { Toast("Nothing unread here"); return; }
        if (unread.Count > 20 && !await Sheets.Confirm("Mark all as read?", $"{unread.Count:N0} stories in “{ViewName}” will be marked as read.", "Mark as Read")) return;
        SetRead(unread, true);
        Toast($"Marked {unread.Count:N0} as read", "Undo", () => SetRead(unread, false));
    }

    // ───────── refreshing ─────────
    // News checks when it opens (unless switched off), when asked, and at the interval you choose. Nothing ticks
    // without an interval, and an interval waits while the window can't be seen (unless you want it not to).

    readonly DispatcherTimer _due = new();
    DateTime _lastRefresh = DateTime.UtcNow; // the interval counts from opening the window

    void SetupRefreshing()
    {
        _due.Tick += (_, _) => { _due.Stop(); if (Cfg.RefreshHidden || Seen()) Go(RefreshAll(false)); };
        PropertyChanged += (_, e) => { if (e.Property == WindowStateProperty || e.Property == IsVisibleProperty) PlanRefresh(); };
        Activated += (_, _) => { PlanRefresh(); if (S.Loaded.IsCompleted) _ = S.Sync.LookIfNewer(); };
        Opened += async (_, _) => { await S.Loaded; if (Cfg.SyncFolder is not null) await S.Sync.Run(); if (Cfg.RefreshAtStart && S.Feeds.Count > 0) await RefreshAll(false); else PlanRefresh(); };
    }

    /// <summary>The window is on screen and not wholly covered.</summary>
    bool Seen()
    {
        if (!IsVisible || WindowState == WindowState.Minimized) return false;
        if (MacApp.Headless || TryGetPlatformHandle() is not { HandleDescriptor: "NSWindow" } h) return true;
        return (Mac.Send(h.Handle, Mac.S("occlusionState")) & 2) != 0; // NSWindowOcclusionStateVisible
    }

    /// <summary>Sets the clock for the next refresh, or stops it.</summary>
    void PlanRefresh()
    {
        _due.Stop();
        if (Cfg.Every <= 0 || S.Feeds.Count == 0 || !IsVisible || !Cfg.RefreshHidden && WindowState == WindowState.Minimized) return;
        var wait = _lastRefresh.AddMinutes(Cfg.Every) - DateTime.UtcNow;
        _due.Interval = wait > TimeSpan.FromSeconds(1) ? wait : TimeSpan.FromSeconds(1);
        _due.Start();
    }
    internal bool ClockRunning => _due.IsEnabled;

    async Task RefreshAll(bool asked)
    {
        if (S.IsRefreshing) { if (asked) Toast("Already checking for new stories…"); return; }
        if (S.Feeds.Count == 0) { if (asked) Go(AddSheet()); return; }
        _lastRefresh = DateTime.UtcNow;
        var feeds = asked && _kind == ViewKind.Feed && S.Feed(_key ?? "") is { } one ? new List<Subscription> { one } : S.Feeds.ToList();
        var fresh = (await S.Refresh(feeds)).Where(f => !S.Hidden(f.Story)).ToList();
        PlanRefresh();
        if (!asked)
        {
            if (Cfg.Notify && (!IsActive || Elsewhere) && fresh.Where(f => !f.Story.Read && !Cfg.Quiet.Contains(f.Feed.Id)).OrderByDescending(f => f.Story.Published).Select(f => (f.Feed.DisplayName, f.Story.Title)).ToList() is { Count: > 0 } news)
            {
                var (title, text) = NotificationDigest.Stories(news);
                Announced = title; Mac.Notify(title, text);
            }
            return;
        }
        int broken = feeds.Count(f => f.Error is not null), added = fresh.Count;
        if (broken > 0 && added == 0) Toast(feeds.Count == 1 ? "This feed couldn't be refreshed: " + feeds[0].Error : broken == 1 ? "One feed couldn't be refreshed (marked with a triangle)" : $"{broken} feeds couldn't be refreshed (marked with a triangle)");
        else Toast(added == 0 ? "No new stories" : added == 1 ? "1 new story" : $"{added:N0} new stories");
    }
    /// <summary>What the clock does when it's time (for the checks), and the last notification sent.</summary>
    internal Task CheckNow() => RefreshAll(false);
    internal string? Announced { get; private set; }
    /// <summary>The checks can't put another app in front: they say so here.</summary>
    internal bool Elsewhere { get; set; }

    void OnRefreshState()
    {
        if (_refreshButton is not null) _refreshButton.Opacity = S.IsRefreshing ? 0.45 : 1;
        SetSubtitle(S.IsRefreshing ? "Checking for new stories…" : null);
    }

    void OnStoreChanged()
    {
        if (!_due.IsEnabled) PlanRefresh(); // the first feed starts the clock
        RenderSidebar(); Arrange();
        // Don't rebuild under the reader's feet; the list is redrawn when it closes.
        if (_open is not null && !_beside) { _listStale = true; return; }
        RenderList();
    }

    // ───────── keyboard, menu bar ─────────

    void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.Handled || Sheets.IsOpen || Menu.IsOpen) return;
        if (e.Key == Key.Tab) _tabbing = true; else if (e.Key is Key.Down or Key.Up or Key.Left or Key.Right) _tabbing = false;
        bool typing = e.Source is TextBox, reading = _open is not null; var key = e.Key;
        if (e.KeyModifiers is KeyModifiers.Meta or (KeyModifiers.Meta | KeyModifiers.Shift))
        {
            bool did = true;
            switch (key)
            {
                case Key.F: Once("find", Find); break;
                case Key.N: Once("add", () => Go(AddSheet())); break;
                case Key.R: Once("refresh", () => Go(RefreshAll(true))); break;
                case Key.O: Once("import", () => Go(ImportOpml())); break;
                // Reading: the story's text size. In the feed: the card size.
                case Key.OemPlus or Key.Add: Once("bigger", () => Bigger(1)); break;
                case Key.OemMinus or Key.Subtract: Once("smaller", () => Bigger(-1)); break;
                case Key.C when reading && !typing && _article.SelectedText is { Length: > 0 } text: Go(Ui.Copy(this, text)); break;
                case Key.A when reading && !typing: _article.SelectAll(); break;
                case Key.OemComma: ShowSettings(); break;
                default: did = false; break;
            }
            e.Handled = did; return;
        }
        if (key == Key.F5) { Go(RefreshAll(true)); e.Handled = true; return; }
        if (typing || e.KeyModifiers is not (KeyModifiers.None or KeyModifiers.Shift)) return;
        bool shift = e.KeyModifiers == KeyModifiers.Shift; e.Handled = true;
        switch (key)
        {
            case Key.Escape when reading && _findRow.IsVisible: ToggleFind(false); break;
            case Key.Escape or Key.Back when reading: CloseReader(); break;
            case Key.Escape when _drawer.IsVisible: ToggleDrawer(false); break;
            case Key.Escape when _searchRow.IsVisible: ToggleSearch(false); break;
            case Key.A when shift: Go(MarkAllRead()); break;
            case Key.J or Key.Right when reading: Step(1); break;
            case Key.K or Key.Left when reading: Step(-1); break;
            case Key.J when _items.Count > 0: if (_sel is null || !_items.Contains(_sel)) ChooseBy(0); OpenFromList(_sel!); break;
            case Key.S when reading: ToggleStar(_open!); break;
            case Key.L when reading: ToggleLater(_open!); break;
            case Key.M when reading: ToggleRead(_open!); break;
            case Key.R when reading: Go(ToggleFullText()); break;
            case Key.P when reading: ReadAloud(); break;
            case Key.V when reading && IsWeb(_open!.Link): OpenPage(_open); break;
            case Key.Space when reading && _tabbing && e.Source is GlassButton: e.Handled = false; break;
            case Key.Space when reading && !shift && _article.AtEnd: NextUnread(); break;
            case Key.Space when reading: _article.PageBy(shift ? -1 : 1); break;
            case Key.N when reading: NextUnread(); break;
            case Key.PageDown or Key.PageUp when reading: _article.PageBy(key == Key.PageUp ? -1 : 1); break;
            case Key.Down or Key.Up when reading && _beside && !_article.IsKeyboardFocusWithin: Step(key == Key.Up ? -1 : 1); break;
            case Key.Down or Key.Up when reading: _article.LineBy(key == Key.Up ? -60 : 60); break;
            case Key.Home or Key.End when reading: _article.ToEnd(key == Key.Home); break;
            case Key.OemQuestion or Key.Oem2 when !shift: ToggleSearch(true); break;
            default: e.Handled = !reading && ListKey(key, shift, e); break;
        }
    }

    /// <summary>⌘F: words in the open story, else stories.</summary>
    void Find() { if (_open is not null) ToggleFind(true); else ToggleSearch(true); }

    void Bigger(int by) { if (_open is null) SetCardSize(SizeIndex + by); else TextSize(by); }

    string _lastDone = ""; long _doneAt;
    /// <summary>A shortcut that is also in the menu bar can arrive both ways: it's done once.</summary>
    void Once(string what, Action act) { if (_lastDone == what && Environment.TickCount64 - _doneAt < 120) return; _lastDone = what; _doneAt = Environment.TickCount64; act(); }

    /// <summary>File, View and Story in the Mac's menu bar.</summary>
    internal void FillMenuBar(NativeMenu bar)
    {
        NativeMenu Top(string name) { var m = new NativeMenu(); bar.Items.Add(new NativeMenuItem(name) { Menu = m }); return m; }
        void Add(NativeMenu m, string text, Action act, Key key = Key.None, string? once = null) { var i = new NativeMenuItem(text); if (key != Key.None) i.Gesture = new KeyGesture(key, KeyModifiers.Meta); i.Click += (_, _) => { if (Sheets.IsOpen) return; if (once is null) act(); else Once(once, act); }; m.Items.Add(i); }
        var file = Top("File");
        Add(file, "Add Feeds…", () => Go(AddSheet()), Key.N, "add"); Add(file, "Popular Feeds…", () => Go(PopularSheet())); Add(file, "New Folder…", () => Go(NewFolder())); file.Items.Add(new NativeMenuItemSeparator());
        Add(file, "Import OPML or Feed File…", () => Go(ImportOpml()), Key.O, "import"); Add(file, "Export OPML…", () => Go(ExportOpml()));
        var view = Top("View");
        Add(view, "Refresh", () => Go(RefreshAll(true)), Key.R, "refresh"); Add(view, "Find…", Find, Key.F, "find"); view.Items.Add(new NativeMenuItemSeparator());
        Add(view, "Bigger", () => Bigger(1), Key.OemPlus, "bigger"); Add(view, "Smaller", () => Bigger(-1), Key.OemMinus, "smaller"); view.Items.Add(new NativeMenuItemSeparator()); Add(view, "List and Story Side by Side", () => SetBeside(!Cfg.Beside)); Add(view, "Full Screen", ToggleFullScreen);
        var story = Top("Story");
        void Story(string text, Action<Article> act) => Add(story, text, () => { if (_open is { } a) act(a); });
        Story("Next", _ => Step(1)); Story("Previous", _ => Step(-1)); story.Items.Add(new NativeMenuItemSeparator()); Story("Next Unread", _ => NextUnread()); Story("Star", ToggleStar); Story("Read Later", ToggleLater); Story("Mark as Read or Unread", ToggleRead); story.Items.Add(new NativeMenuItemSeparator());
        Story("Reader View", a => Go(ToggleFullText())); Story("Read Aloud", _ => ReadAloud()); if (AskAI.Available) Story("Summarise with Arctolite AI", a => Go(AskArctolite(a, "Summarise this story."))); Story("Open Original Page", OpenPage); Story("Share…", a => ShareStory(a, null)); story.Items.Add(new NativeMenuItemSeparator()); Add(story, "Mark All as Read", () => Go(MarkAllRead()));
    }
}
