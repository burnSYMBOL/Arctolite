using Arctolite.UI.Apps.Music;
using Arctolite.Core.Apps.News;
using Arctolite.Services;
using Arctolite.UI.Apps.Calendar;

namespace Arctolite.UI.Apps.News;

/// <summary>The reader: a story over the list, its tools, the page's full text, and reading aloud.</summary>
public sealed partial class NewsWindow
{
    readonly Grid _reader = new() { IsVisible = false };
    readonly ArticleView _article = new();
    readonly StackPanel _readerTools = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock _readerFeed = Ui.Text("", 14, weight: FontWeight.SemiBold);
    readonly DispatcherTimer _speaking = new() { Interval = TimeSpan.FromSeconds(1) }; // only while a story is read aloud
    GlassButton? _speakButton, _textButton;

    Article? _open;
    bool _full; // showing the page's own text instead of the feed's
    string? _fullHtml;

    internal ArticleView Reader => _article;

    void BuildReader()
    {
        _reader.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _reader.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _reader.RowDefinitions.Add(new RowDefinition());
        _reader.Background = P.Pane;
        // Back | feed name (takes what's left, trimmed) | tools, which scroll sideways in a narrow window.
        var bar = new Grid { Margin = new Thickness(14, 0, 14, 6) };
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bar.ColumnDefinitions.Add(new ColumnDefinition());
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _readerFeed.Margin = new Thickness(10, 0, 10, 0);
        Grid.SetColumn(_readerFeed, 1);
        bar.Children.Add(_readerFeed);
        var tools = new ScrollViewer { Content = _readerTools, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, HorizontalAlignment = HorizontalAlignment.Right };
        Grid.SetColumn(tools, 2);
        bar.Children.Add(tools);
        bar.SizeChanged += (_, e) => tools.MaxWidth = Math.Max(0, e.NewSize.Width - 34 - 60);
        _reader.Children.Add(bar);
        Grid.SetRow(_article, 2); BuildFind();
        _reader.Children.Add(_article);
        _article.LinkClicked += url => { if (_open is { } a && (IsSound(a) && url == a.EnclosureUrl || SoundFile(url))) PlaySound(a, url); else Mac.OpenUrl(url); };
        _article.MenuWanted += StoryMenu;
        _speaking.Tick += (_, _) => { if (!Mac.Speaking) StopReading(); };
    }

    void BuildReaderTools()
    {
        _readerTools.Children.Clear();
        _reader.Background = P.Pane;
        _readerFeed.Foreground = P.SubText;
        var bar = (Grid)_reader.Children[0];
        foreach (var old in bar.Children.OfType<GlassButton>().ToList()) bar.Children.Remove(old);
        var back = IconButton(_beside ? Glyph.Close : Glyph.Back, _beside ? "Close the story (Esc)" : "Back to the stories (Esc)", CloseReader);
        back.Margin = new Thickness(0);
        bar.Children.Add(back);
        if (_open is not { } a) return;
        GlassButton B(string glyph, string name, Action act, IBrush? on = null) { var b = IconButton(glyph, name, act); if (on is not null) b.SetForeground(on); _readerTools.Children.Add(b); return b; }
        B(Glyph.ChevronLeft, "Previous story (K)", () => Step(-1));
        B(Glyph.ChevronRight, "Next story (J)", () => Step(1));
        B(a.Starred ? "sf:star.fill" : "sf:star", a.Starred ? "Remove star (S)" : "Star (S)", () => ToggleStar(a), a.Starred ? Gold : null);
        B(a.ReadLater ? "sf:bookmark.fill" : "sf:bookmark", a.ReadLater ? "Remove from Read later (L)" : "Read later (L)", () => ToggleLater(a), a.ReadLater ? Orange : null);
        if (IsWeb(a.Link)) B(_full ? "sf:doc.plaintext.fill" : "sf:doc.plaintext", _full ? "Show the feed's version (R)" : "Reader view: the page's full text (R)", () => Go(ToggleFullText()), _full ? Unread : null);
        _speakButton = B(_speaking.IsEnabled ? "sf:stop.fill" : "sf:speaker.wave.2", _speaking.IsEnabled ? "Stop reading aloud (P)" : "Read aloud (P)", ReadAloud, _speaking.IsEnabled ? Unread : null);
        if (AskAI.Available) { GlassButton? ask = null; ask = B(Glyph.Smart, "Ask Arctolite AI", () => ShowMenu([new(Glyph.Smart, "Summarise with Arctolite AI", () => Go(AskArctolite(a, "Summarise this story."))), new("sf:text.bubble", "Ask about this story…", () => Go(AskArctolite(a, "")))], ask)); }
        if (IsSound(a)) B("sf:headphones", "Listen to the episode", () => PlaySound(a), _heard == a ? Unread : null);
        GlassButton? share = null; share = B("sf:square.and.arrow.up", "Share this story", () => ShareStory(a, share));
        _textButton = B("sf:textformat.size", "Text size, font and colours", () => TextMenu(_textButton));
        if (IsWeb(a.Link)) B("sf:safari", "Open original page (V)", () => OpenPage(a));
        GlassButton? more = null;
        more = B(Glyph.More, "More about this story", () => ArticleMenu(a, more));
    }

    /// <summary>A story clicked in the list: the reader, or its page in your browser.</summary>
    internal void OpenFromList(Article a)
    {
        if (Cfg.OpenInBrowser && IsWeb(a.Link)) OpenPage(a); else OpenArticle(a);
    }

    /// <summary>The story's own page in your browser.</summary>
    void OpenPage(Article a)
    {
        if (!IsWeb(a.Link)) return;
        if (Cfg.MarkReadOnOpen && !a.Read) { a.Read = true; Changed(a); }
        LastOpened = a.Link; Mac.OpenUrl(a.Link);
    }
    internal string? LastOpened { get; private set; }

    internal void OpenArticle(Article a)
    {
        StopReading(); ToggleFind(false);
        _open = a; if (_items.IndexOf(a) is >= 0 and var at) Choose(at, show: false);
        _full = false;
        _fullHtml = null;
        if (Cfg.MarkReadOnOpen && !a.Read) { a.Read = true; Changed(a); }
        _reader.IsVisible = true;
        _layout.IsVisible = _beside; _pick.IsVisible = false;
        if (_beside) _list.Focus(); else _article.Focus();
        if (S.Feed(a.FeedId)?.ReaderByDefault == true && IsWeb(a.Link)) Go(ToggleFullText());
        else Go(ShowArticle(a));
    }

    async Task ShowArticle(Article a, bool keepPlace = false)
    {
        BuildReaderTools();
        _readerFeed.Text = FeedName(a);
        bool full = _full && _fullHtml is not null; var page = Page; _article.Background = page.Background;
        var video = full ? null : FeedAddresses.VideoId(a.Link);
        string body = full ? _fullHtml! : await Task.Run(() => ArticleHtml.Clean((video is null ? "" : ArticleHtml.YouTubeVideo(video)) + (a.Html ?? HtmlText.Escape(a.Preview)), a.Link));
        if (_open != a) return;
        var meta = string.Join(" · ", new[] { FeedName(a), a.Author?.Trim(), a.Published.LocalDateTime.ToString("d MMMM yyyy, ") + TimeKit.Time(a.Published.LocalDateTime) }.Where(x => !string.IsNullOrWhiteSpace(x)));
        bool audio = IsSound(a), film = a.EnclosureType?.StartsWith("video/", StringComparison.OrdinalIgnoreCase) == true;
        var head = new ArticleHead(meta, a.Title, IsWeb(a.Link) ? a.Link : null, a.Image is null || video is not null ? null : HtmlSanitizer.SafeUrl(a.Image, null, image: true),
            (audio || film) && IsWeb(a.EnclosureUrl) ? a.EnclosureUrl : null, audio ? "▶ Listen to the episode" : "▶ Watch the video", full ? "Reader view of the original page." : null);
        await _article.Show(head, body, page, Cfg.FontSize, Cfg.Font, keepPlace, Cfg.Lines, Cfg.Width);
    }

    async Task ToggleFullText()
    {
        if (_open is not { } a || !IsWeb(a.Link)) return;
        StopReading();
        if (_full) { _full = false; await ShowArticle(a); return; }
        _full = true;
        if (_fullHtml is null)
        {
            await ShowArticle(a); // what the feed has, while the page is on its way
            SetSubtitle("Getting the full article…");
            string? problem = null;
            try
            {
                var (text, final) = await FeedClient.GetText(a.Link!);
                var page = await Task.Run(() => ArticleHtml.Extract(text, final));
                if (_open != a || !_full) return;
                if (page is null) problem = "Couldn't find the article's text on that page";
                else
                {
                    _fullHtml = page.Html;
                    if (a.Image is null && page.Image is not null) { a.Image = page.Image; S.MarkDirty(a.FeedId); }
                }
            }
            catch (Exception ex) { problem = "Couldn't load the page: " + FeedClient.Friendly(ex).Replace("The feed isn't", "The page isn't"); }
            finally { SetSubtitle(S.IsRefreshing ? "Checking for new stories…" : null); }
            if (_open != a) return;
            if (problem is not null) { _full = false; BuildReaderTools(); Toast(problem, "Open page", () => OpenPage(a)); return; }
        }
        await ShowArticle(a);
    }

    void Step(int dir)
    {
        if (_open is null) return;
        int i = _items.IndexOf(_open), j = i + dir;
        if (i < 0 || j < 0 || j >= _items.Count) { Toast(dir > 0 ? "That was the last story" : "This is the first story"); return; }
        OpenArticle(_items[j]);
        _list.ScrollToItem(j);
    }

    void CloseReader()
    {
        if (_open is null) return;
        StopReading();
        _reader.IsVisible = false;
        _layout.IsVisible = true; _pick.IsVisible = _beside;
        _open = null; ToggleFind(false);
        _fullHtml = null;
        _article.Clear();
        if (_listStale) { _listStale = false; RenderList(); }
    }

    // ───────── text, reading aloud, right click ─────────

    void TextMenu(Control? anchor) => ShowMenu(new List<MenuItemSpec>
    {
        new("sf:textformat.size.larger", "Bigger", () => TextSize(1), Cfg.FontSize < 30, Hint: "⌘+"),
        new("sf:textformat.size.smaller", "Smaller", () => TextSize(-1), Cfg.FontSize > 12, Hint: "⌘−"),
        new("-", "-", null),
        new(Cfg.Font == 0 ? Glyph.Check : "", "System", () => SetFont(0)),
        new(Cfg.Font == 1 ? Glyph.Check : "", "Serif", () => SetFont(1)),
        new(Cfg.Font == 2 ? Glyph.Check : "", "Monospaced", () => SetFont(2)),
        new("-", "-", null),
        new("sf:paintpalette", "Page colour, spacing and width…", () => Go(LookSheet())),
    }, anchor, $"Text size {Cfg.FontSize:0}");

    /// <summary>The colours stories are read in.</summary>
    AppPalette Page => Cfg.Page switch { 1 => AppPalette.For(AppLook.Light), 2 => AppPalette.Paper(), 3 => AppPalette.For(AppLook.Dark), 4 => AppPalette.For(AppLook.Oled), _ => P };

    /// <summary>How stories look: for the settings and for the sheet of its own.</summary>
    void LookRows(StackPanel s)
    {
        void Chips(string title, string[] names, int now, Action<int> set) { s.Children.Add(SettingsCaption(title)); var c = new ChoiceChips(names, now); c.SelectionChanged += i => { set(i); S.MarkDirty(settings: true); Sample(); }; s.Children.Add(c); }
        var words = Ui.Text("The harbour wakes slowly. Boats knock against the quay, and somewhere a radio is playing.", 14, wrap: true); var box = new Border { Child = words, CornerRadius = new CornerRadius(10), Padding = new Thickness(16, 12), BorderBrush = Skin.Hover, BorderThickness = new Thickness(1) };
        void Sample() { var p = Page; box.Background = p.Background; words.Foreground = p.Text; words.FontFamily = Cfg.Font switch { 1 => Skin.SerifFont, 2 => Skin.MonoFont, _ => Skin.UiFont }; words.FontSize = Cfg.FontSize; words.LineHeight = Math.Round(Cfg.FontSize * 1.55 * (Cfg.Lines == 0 ? 0.88 : Cfg.Lines == 2 ? 1.18 : 1)); }
        Sample(); s.Children.Add(box);
        var size = new GlassSlider(12, 30, Cfg.FontSize, 1); AutomationProperties.SetName(size, "Text size in stories");
        size.ValueChanged += v => words.FontSize = v; size.Committed += v => { Cfg.FontSize = Math.Round(v); S.MarkDirty(settings: true); Sample(); };
        s.Children.Add(SettingsCaption("Text size")); s.Children.Add(size);
        Chips("Font", ["System", "Serif", "Monospaced"], Cfg.Font, i => Cfg.Font = i);
        Chips("Page colour", ["Like the window", "White", "Paper", "Grey", "Black"], Cfg.Page, i => Cfg.Page = i);
        Chips("Space between lines", ["Tight", "Normal", "Wide"], Cfg.Lines, i => Cfg.Lines = i);
        Chips("Width of the text", ["Narrow", "Normal", "Wide"], Cfg.Width, i => Cfg.Width = i);
    }
    async Task LookSheet()
    {
        await Sheets.Show<bool?>(done => { var s = new StackPanel(); s.Children.Add(SheetHost.Header("How stories look", "For every story you read here.")); LookRows(s); var ok = new GlassButton(null, "Done", accent: true); ok.Click += () => done(true); s.Children.Add(SheetHost.Buttons(ok)); return Kit.Scroller(s); }, 560);
        if (_open is not null) Go(ShowArticle(_open, keepPlace: true));
    }

    // ───────── words in the story (⌘F) ─────────

    readonly GlassTextBox _find = new("Find in this story"); readonly Border _findRow = new() { IsVisible = false, Padding = new Thickness(18, 0, 14, 8) }; readonly TextBlock _findCount = Ui.Text("", 13);
    List<(int Text, int Char)> _places = new(); int _place;
    void BuildFind()
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto,Auto") }; g.Children.Add(_find); _findCount.Margin = new Thickness(12, 0, 6, 0);
        void Put(Control c, int at) { Grid.SetColumn(c, at); g.Children.Add(c); } Put(_findCount, 1); Put(IconButton("sf:chevron.up", "Previous place", () => { FindStep(-1); _find.Box.Focus(); }), 2); Put(IconButton("sf:chevron.down", "Next place", () => { FindStep(1); _find.Box.Focus(); }), 3); Put(IconButton(Glyph.Close, "Close find", () => ToggleFind(false)), 4);
        _findRow.Child = g; Grid.SetRow(_findRow, 1); _reader.Children.Add(_findRow);
        _find.Box.TextChanged += (_, _) => { _places = _findRow.IsVisible ? _article.Find(_find.Text.Trim()) : []; _place = -1; if (_places.Count > 0) FindStep(1); else FindSay(); };
        _find.Box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; FindStep(e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? -1 : 1); } else if (e.Key == Key.Escape) { e.Handled = true; ToggleFind(false); } };
    }
    void ToggleFind(bool on)
    {
        if (on == _findRow.IsVisible && !on) return; _findRow.IsVisible = on; _find.Text = ""; _places = []; FindSay();
        if (on) Dispatcher.UIThread.Post(() => _find.Box.Focus(), DispatcherPriority.Input); else if (_open is not null) _article.Focus();
    }
    void FindStep(int by) { if (_places.Count == 0) return; _place = ((_place < 0 && by < 0 ? 0 : _place) + by + _places.Count) % _places.Count; if (_places[_place].Text >= _article.Texts.Count) return; _article.GoTo(_places[_place], _find.Text.Trim().Length); FindSay(); }
    void FindSay() { _findCount.Foreground = P.SubText; _findCount.Text = _find.Text.Trim().Length == 0 ? "" : _places.Count == 0 ? "Not in this story" : $"{_place + 1} of {_places.Count}"; }

    void SetFont(int font) { Cfg.Font = font; S.MarkDirty(settings: true); if (_open is not null) Go(ShowArticle(_open, keepPlace: true)); }

    void TextSize(int delta)
    {
        Cfg.FontSize = Math.Clamp(Cfg.FontSize + delta, 12, 30);
        S.MarkDirty(settings: true);
        if (_open is not null) Go(ShowArticle(_open, keepPlace: true));
        Toast($"Text size {Cfg.FontSize:0}");
    }

    /// <summary>The Mac's voice reads the story, or what's selected; again stops it.</summary>
    void ReadAloud()
    {
        if (_speaking.IsEnabled) { StopReading(); return; }
        var text = _article.SelectedText is { Length: > 0 } some ? some : _article.PlainText;
        if (text.Trim().Length == 0) return;
        LastSpoken = text;
        Mac.Speak(text);
        if (_sound.Playing) ToggleSound();
        _speaking.Start();
        BuildReaderTools();
    }
    internal string? LastSpoken { get; private set; }

    /// <summary>
    /// Arctolite AI opens with the story's text attached and the question in its box. A feed that only gives the first
    /// lines: the page's own text, fetched as the reader view does.
    /// </summary>
    async Task AskArctolite(Article a, string question)
    {
        var text = _open == a ? _article.PlainText : await Task.Run(() => HtmlText.ToPlain(ArticleHtml.Clean(a.Html ?? HtmlText.Escape(a.Preview), a.Link)));
        if (text.Length < 900 && IsWeb(a.Link))
        {
            SetSubtitle("Getting the full article…");
            try
            {
                var (page, final) = await FeedClient.GetText(a.Link!);
                if (await Task.Run(() => ArticleHtml.Extract(page, final)) is { } full && HtmlText.ToPlain(full.Html) is { } whole && whole.Length > text.Length) text = whole;
            }
            catch (Exception ex) { Log.Info("Ask Arctolite AI: " + FeedClient.Friendly(ex)); } // then with what the feed has
            finally { SetSubtitle(S.IsRefreshing ? "Checking for new stories…" : null); }
        }
        HandOver(a, text, question);
    }
    void HandOver(Article a, string text, string question)
    {
        if (text.Trim().Length == 0) { Toast("There's no text in this story to ask about."); return; }
        var from = string.Join(", ", new[] { FeedName(a), a.Author?.Trim(), a.Published.LocalDateTime.ToString("d MMMM yyyy") }.Where(x => !string.IsNullOrWhiteSpace(x)));
        if (!AskAI.Ask(a.Title, $"{a.Title}\n{from}\n\n{text}", question, IsWeb(a.Link) ? a.Link : null)) Toast("The story couldn't be handed over.");
    }

    void StopReading() { if (!_speaking.IsEnabled) return; _speaking.Stop(); Mac.Hush(); if (_open is not null) BuildReaderTools(); }

    /// <summary>A right click in the story: what it was on, else the story's own menu.</summary>
    void StoryMenu(ArticleHit hit)
    {
        if (_open is not { } a) return;
        var items = new List<MenuItemSpec>();
        if (_article.SelectedText is { Length: > 0 } text)
        {
            items.Add(new(Glyph.Copy, "Copy", () => Go(Ui.Copy(this, text)), Hint: "⌘C"));
            if (!_speaking.IsEnabled) items.Add(new("sf:speaker.wave.2", "Read the selection aloud", ReadAloud));
            if (AskAI.Available) items.Add(new(Glyph.Smart, "Ask Arctolite AI about the selection…", () => HandOver(a, text, "What does this mean?")));
        }
        if (hit.Link is { } link)
        {
            bool mail = link.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase);
            items.Add(new(mail ? "sf:envelope" : "sf:safari", mail ? "Write email" : "Open link", () => Mac.OpenUrl(link)));
            items.Add(new("sf:link", mail ? "Copy address" : "Copy link", () => Go(Ui.Copy(this, mail ? link[7..] : link))));
        }
        if (hit.Picture is { } pic && IsWeb(pic))
        {
            items.Add(new("sf:photo", "Open picture in browser", () => Mac.OpenUrl(pic)));
            items.Add(new(Glyph.Copy, "Copy picture address", () => Go(Ui.Copy(this, pic))));
        }
        if (items.Count > 0) ShowMenu(items, null); else ArticleMenu(a, null);
    }
}
