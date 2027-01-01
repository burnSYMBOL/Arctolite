using System.Net.Http;
using Arctolite.Core.Apps.Browser;
using Arctolite.Core.Settings;
using Arctolite.Services;
using Arctolite.Services.Browser;

namespace Arctolite.UI.Browser;

/// <summary>The bar: buttons in the order the user likes, the address, suggestions while typing, find, and where a link leads.</summary>
public sealed partial class BrowserWindow
{
    readonly Border _pill = new() { CornerRadius = new CornerRadius(19), Height = 38, Margin = new Thickness(8, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center, ClipToBounds = true, MinWidth = 150 };
    readonly StackPanel _pillStart = Row(), _pillEnd = Row(); readonly TextBlock _site = Ui.Text("", 14.5, null, FontWeight.SemiBold), _rest = Ui.Text("", 13.5); readonly TextBox _address = new(); readonly DockPanel _show = new() { Background = Brushes.Transparent }; readonly Dictionary<string, GlassButton> _buttons = new();
    readonly Border _suggest = new() { IsVisible = false, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(1), Padding = new Thickness(6) }; readonly StackPanel _suggestList = new();
    readonly Border _load = new() { Height = 2.5, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, IsVisible = false, IsHitTestVisible = false }; readonly Border _status; readonly TextBlock _statusText = Ui.Text("", 12); bool _editing;
    GlassButton? _siteButton; static StackPanel Row() => new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

    List<ToolbarSlot> Layout_ => S.Toolbar.Count > 0 ? S.Toolbar : ToolbarLayout.Defaults();
    /// <summary>What Windows' bar has and the Mac's doesn't need: a touch keyboard.</summary>
    internal static bool NotOnMac(string id) => id is ToolbarLayout.Keyboard;

    void BuildBar()
    {
        var old = (Panel)TopBar.Child!; old.Children.Clear(); _address.Classes.Add("plain"); _address.FontFamily = Skin.UiFont; _address.FontSize = Skin.Fs(14.5); _address.VerticalContentAlignment = VerticalAlignment.Center; _address.IsVisible = false; _address.Padding = new Thickness(4, 0); _address.MinHeight = 34; _address.PlaceholderText = "Search or enter an address"; AutomationProperties.SetName(_address, "Address");
        _rest.Margin = new Thickness(1, 1, 0, 0); DockPanel.SetDock(_site, Dock.Left); _show.Children.Add(_site); _show.Children.Add(_rest); _show.Cursor = new Cursor(StandardCursorType.Ibeam); AutomationProperties.SetName(_show, "Address bar"); var middle = new Grid(); middle.Children.Add(_show); middle.Children.Add(_address);
        var g = new DockPanel(); DockPanel.SetDock(_pillStart, Dock.Left); DockPanel.SetDock(_pillEnd, Dock.Right); g.Children.Add(_pillStart); g.Children.Add(_pillEnd); g.Children.Add(middle); _pill.Child = g;
        var row = new DockPanel { Background = Brushes.Transparent }; DockPanel.SetDock(Leading, Dock.Left); DockPanel.SetDock(Actions, Dock.Right); row.Children.Add(Leading); row.Children.Add(Actions); row.Children.Add(_pill); TopBar.Child = row;
        // A click edits the address; a swipe over it goes to the tab beside.
        Point? down = null; _show.PointerPressed += (_, e) => { if (e.GetCurrentPoint(_show).Properties.IsLeftButtonPressed) { down = e.GetPosition(this); e.Handled = true; e.Pointer.Capture(_show); } }; _show.PointerReleased += (_, e) => { if (e.InitialPressMouseButton == MouseButton.Right) { e.Handled = true; AddressMenu(); return; } if (down is not { } d) return; down = null; e.Handled = true; var by = e.GetPosition(this).X - d.X; if (Math.Abs(by) > 70) Step(by < 0 ? 1 : -1); else Edit(); }; _ = new WheelSwipe(_pill, 70, _ => { }, by => { if (by != 0 && !_editing) Step(by < 0 ? 1 : -1); });
        _address.TextChanged += (_, _) => Typing(); _address.AddHandler(KeyDownEvent, AddressKey, RoutingStrategies.Tunnel); _address.LostFocus += (_, _) => Dispatcher.UIThread.Post(() => { if (_editing && !_address.IsFocused && !_suggest.IsPointerOver) EndEdit(); }); SizeChanged += (_, _) => { FitBar(); PlaceSuggestions(); }; FillBar();
    }
    void PlaceBar() { TopBar.Padding = new Thickness(IsFullScreen ? 12 : WindowControlsInset, 7, 10, 7); }

    /// <summary>The bar's buttons as the user arranged them.</summary>
    void FillBar()
    {
        PlaceBar(); _buttons.Clear(); Leading.Children.Clear(); if (Prefs.Profiles.Count > 0) { GlassButton who = null!; who = new GlassButton(null, ProfileName[..1].ToUpperInvariant()) { Width = 30, MinWidth = 30, Height = 30, MinHeight = 30, Padding = new Thickness(0), CornerRadius = new CornerRadius(15), Margin = new Thickness(2, 3, 6, 3), AccentGlowAllowed = false }; who.SetRest(Its(_profile) is { } me ? Colour(me) : P.CardHover); who.SetForeground(_profile.Length > 0 ? Brushes.White : P.Text); who.ToolTip = "Profile: " + ProfileName; AutomationProperties.SetName(who, "Profile: " + ProfileName); who.Click += () => ProfileMenu(who); Leading.Children.Add(who); } Actions.Children.Clear(); _pillStart.Children.Clear(); _pillEnd.Children.Clear(); var l = Layout_;
        foreach (var (zone, into) in new[] { (ToolbarZone.Left, Leading), (ToolbarZone.AddressStart, _pillStart), (ToolbarZone.AddressEnd, _pillEnd), (ToolbarZone.Right, Actions) }) foreach (var id in ToolbarLayout.Shown(l, zone)) { if (NotOnMac(id)) continue; if (id == ToolbarLayout.ExtensionButtons) { (_extensionRow.Parent as Panel)?.Children.Remove(_extensionRow); into.Children.Add(_extensionRow); continue; } if (Item(id) is { } b) { _buttons[id] = b; into.Children.Add(b); } }
        _siteButton = Small("sf:lock", "About this site", () => _ = SiteInfo()); _pillStart.Children.Add(_siteButton); FillExtensionButtons(); FitBar(); RefreshBar();
    }
    GlassButton Small(string glyph, string name, Action act) { var b = IconButton(glyph, name, act, 36); b.Margin = new Thickness(0); return b; }
    GlassButton? Item(string id)
    {
        GlassButton b = null!; b = id switch
        {
            ToolbarLayout.Back => Small(Glyph.Back, "Back", GoBack), ToolbarLayout.Forward => Small(Glyph.Forward, "Forward", GoForward), ToolbarLayout.Tabs => Small("sf:square.on.square", "Tabs", () => ShowGrid(!_gridOpen)), ToolbarLayout.Home => Small(Glyph.Home, "Home", Home),
            ToolbarLayout.Menu => Small(Glyph.More, "Page menu", () => PageMenu(b)), ToolbarLayout.Translate => Small("sf:character.bubble", "Translate", TranslatePage), ToolbarLayout.Reader => Small("sf:doc.plaintext", "Reader view", () => _ = ToggleReader()), ToolbarLayout.Pip => Small("sf:pip.enter", "Picture in picture", () => _ = Pip()),
            ToolbarLayout.Star => Small(Glyph.Star, "Bookmark", () => _ = EditBookmark(true)), ToolbarLayout.Zoom => new GlassButton(null, "100 %") { MinHeight = 36, Height = 36, Padding = new Thickness(8, 0) }, ToolbarLayout.Reload => Small(Glyph.Refresh, "Reload", StopOrReload), ToolbarLayout.DarkMode => Small("sf:moon", "Dark websites", ToggleDark),
            ToolbarLayout.Downloads => Small("sf:arrow.down.circle", "Downloads", () => DownloadsSheet()), ToolbarLayout.Extensions => Small("sf:puzzlepiece.extension", "Extensions", () => _ = ExtensionsSheet()), ToolbarLayout.Share => Small("sf:square.and.arrow.up", "Share", () => ShareMenu(b)), ToolbarLayout.AI => Small("sf:sparkles", "Ask Arctolite AI", () => _ = AskAbout("")), ToolbarLayout.Passwords => Small("sf:key", "Passwords", () => _ = Passwords_()), ToolbarLayout.Library => Small("sf:book", "Bookmarks and history", () => LibrarySheet(0)), _ => null!,
        };
        if (id == ToolbarLayout.Zoom) { b.SetRest(Brushes.Transparent); b.Click += () => Zoom(0); b.ToolTip = "Back to the usual size"; }
        if (id is ToolbarLayout.Back or ToolbarLayout.Forward) b.OnRightClick(() => TrailMenu(b)); if (id == ToolbarLayout.Reload) b.OnRightClick(() => ShowMenu([new(Glyph.Refresh, "Reload without the cache", ReloadAfresh)], b)); return b;
    }
    /// <summary>A narrow window keeps the address readable: rarer buttons wait in the ⋯ menu.</summary>
    void FitBar() { double w = Bounds.Width; void Hide(string id, double below) { if (_buttons.TryGetValue(id, out var b)) b.IsVisible = w == 0 || w >= below; } Hide(ToolbarLayout.DarkMode, 820); Hide(ToolbarLayout.Extensions, 780); Hide(ToolbarLayout.Share, 720); Hide(ToolbarLayout.Translate, 820); Hide(ToolbarLayout.Library, 560); Hide(ToolbarLayout.Passwords, 900); Hide(ToolbarLayout.AI, 860); Hide(ToolbarLayout.Forward, 480); _extensionRow.IsVisible = w == 0 || w >= 700; }

    void RefreshBar()
    {
        if (_closing) return; var t = _cur; var (site, rest) = t is null || t.Url.Length == 0 ? ("", "") : t.Special ? ("", t.Title) : Names.Address(t.Url); bool web = t?.IsWeb == true, trouble = t?.Problem?.Key is not null || t?.Pane?.Certificate is { Accepted: true }; bool safe = web && !trouble && t!.Url.StartsWith("https:", StringComparison.OrdinalIgnoreCase) && (t.Loading || t.Pane is null || t.Pane.Secure || t.Problem is not null);
        _site.Text = site; _rest.Text = t is null || t.Url.Length == 0 ? t?.Private == true ? "Private tab: search or enter an address" : "Search or enter an address" : rest; _show.LastChildFill = true;
        if (_siteButton is { } sb) { sb.IsVisible = web && !_editing; sb.GlyphText = trouble ? "sf:lock.trianglebadge.exclamationmark" : safe ? "sf:lock" : "sf:exclamationmark.triangle"; sb.SetForeground(safe ? P.SubText : Skin.Danger); var say = trouble ? "The certificate isn't trusted" : safe ? "Safe connection" : "Not secure"; sb.ToolTip = say; AutomationProperties.SetHelpText(sb, say); }
        void On(string id, Action<GlassButton> f) { if (_buttons.TryGetValue(id, out var b)) f(b); }
        On(ToolbarLayout.Back, b => b.IsEnabled = t is not null && (t.Pane?.CanGoBack == true || t.Reader is not null || t.Problem is not null && t.Committed.Length > 0 || t.Opener is { } o && _tabs.Contains(o))); On(ToolbarLayout.Forward, b => b.IsEnabled = t?.Pane?.CanGoForward == true);
        On(ToolbarLayout.Reload, b => { b.IsVisible = t is not null && t.Url.Length > 0 && !_editing; b.GlyphText = t?.Loading == true ? Glyph.Close : Glyph.Refresh; var n = t?.Loading == true ? "Stop" : "Reload"; b.ToolTip = n; AutomationProperties.SetName(b, n); });
        On(ToolbarLayout.Star, b => { bool on = t is not null && BrowserLibrary.Find(t.Url) is not null; b.IsVisible = web && !_editing; b.GlyphText = on ? Glyph.StarFill : Glyph.Star; b.SetForeground(on ? P.AccentInk : P.SubText); });
        On(ToolbarLayout.Zoom, b => { var z = t?.Pane?.Zoom ?? 1; b.IsVisible = web && !_editing && Math.Abs(z - S.DefaultZoom) > 0.005; b.Text = SiteZoom.Label(z); AutomationProperties.SetName(b, "Zoom " + SiteZoom.Label(z)); }); On(ToolbarLayout.Pip, b => b.IsVisible = t?.Video == true && !_editing); On(ToolbarLayout.Reader, b => b.IsVisible = web && !_editing); On(ToolbarLayout.Translate, b => { b.IsEnabled = web; b.SetForeground(PageTranslated(t) ? P.AccentInk : P.Text); });
        On(ToolbarLayout.DarkMode, b => b.GlyphText = S.DarkPages ? "sf:moon.fill" : "sf:moon"); On(ToolbarLayout.Share, b => b.IsEnabled = web); On(ToolbarLayout.AI, b => b.IsVisible = AskAI.Available); On(ToolbarLayout.Downloads, b => b.IsVisible = Downloads.Items.Count > 0 && (Downloads.AnyRunning || Downloads.Items.Any(i => i.When > DateTime.Now.AddDays(-1))));
        _pill.BorderThickness = new Thickness(t?.Private == true || _editing ? 1.5 : 1); _pill.BorderBrush = _editing ? P.AccentInk : t?.Private == true ? Purple : P.Line; ShowLoad();
    }
    static readonly SolidColorBrush Purple = new(Color.FromRgb(0x9B, 0x6B, 0xFF));

    void Repaint()
    {
        _pill.Background = P.Card; _site.Foreground = P.Text; _rest.Foreground = P.SubText; _address.Foreground = P.Text; _address.CaretBrush = P.Text; _suggest.Background = Skin.Surface; _suggest.BorderBrush = P.Line; _suggest.BoxShadow = Ui.Shadow(30, 10); _load.Background = P.AccentInk; _status.Background = P.Card; _status.BorderBrush = P.Line; _statusText.Foreground = P.Text; TopBar.Background = P.Bar; _strip.Background = P.Bar; _side.Background = P.Bar; _bookmarksBar.Background = P.Bar; _findBar.Background = P.Bar; _readerBar.Background = P.Bar; _wordsBar.Background = P.Bar; _saveBar.Background = P.Bar; _over.Background = P.Background; _pages.Background = P.Background;
        foreach (var t in _tabs) if (t.Pane is { } p) p.Dark = PageDark; FillBar(); FillStrip(); FillBookmarksBar(); FillOver(_cur); RepaintFind(); FillWordsBar(); FillSaveBar(); if (_cur?.Reader is not null) ShowReader(_cur); if (_gridOpen) FillGrid(); FillHalves(); PlaceHalves();
    }
    void ShowLoad() { var t = _cur; _load.IsVisible = t is { Loading: true } && !_gridOpen; if (t is not null && _load.IsVisible) _load.Width = Math.Max(24, _pages.Bounds.Width * Math.Clamp(t.Progress, 0.05, 1)); }

    // ───────── where a link leads (bottom left, as browsers do) ─────────
    Border BuildStatus() { _statusText.MaxWidth = 620; return new Border { Child = _statusText, IsVisible = false, IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, CornerRadius = new CornerRadius(0, 8, 0, 0), BorderThickness = new Thickness(1), Padding = new Thickness(9, 4) }; }
    void Status(string url) { if (url.Length == 0) { _status.IsVisible = false; return; } var (site, rest) = Names.Address(url); _statusText.Text = site.Length > 0 ? site + rest : rest; _status.IsVisible = _statusText.Text.Length > 0; }

    // ───────── typing an address ─────────

    void Edit(string? text = null)
    {
        if (_cur is not { } t) return; ShowGrid(false); if (_editing && text is null) { _address.Focus(); _address.SelectAll(); return; } _editing = true; _quiet = true; _address.Text = text ?? (t.Special ? "" : t.Url); _quiet = false; _typed = _address.Text ?? ""; _show.IsVisible = false; _address.IsVisible = true; foreach (var c in _pillStart.Children.Concat(_pillEnd.Children)) if (c is GlassButton b && !_buttons.Where(x => x.Key == ToolbarLayout.Menu).Select(x => x.Value).Contains(b)) b.IsVisible = false;
        t.Pane?.LeavePage(); RefreshBar(); _address.Focus(); if (text is null) _address.SelectAll(); else { _address.CaretIndex = text.Length; Typing(); } if (text is null && t.Url.Length == 0) FillSuggestions();
    }
    void EndEdit(bool focusPage = false) { if (!_editing) return; _editing = false; _suggest.IsVisible = false; _later?.Cancel(); _show.IsVisible = true; _address.IsVisible = false; RefreshBar(); if (focusPage && _cur?.Pane is { } p && !MacApp.Headless) p.FocusPage(); else Focus(); }
    bool _quiet, _deleting; string _typed = ""; int _pick = -1; List<OmniMatch> _found = new(); List<string> _asking = new(); CancellationTokenSource? _later; (int Version, List<OmniCandidate> List) _known = (-1, new());

    void Typing()
    {
        if (_quiet || !_editing) return; _typed = _address.Text ?? ""; _asking.Clear(); FillSuggestions();
        if (S.InlineAutocomplete && !_deleting && _found.Count > 0 && _address.CaretIndex == _typed.Length && Omnibox.InlineCompletion(_typed, _found.FirstOrDefault(f => f.Kind is OmniKind.History or OmniKind.Bookmark or OmniKind.OpenTab)) is { Length: > 0 } more) { var whole = more.StartsWith(_typed, StringComparison.OrdinalIgnoreCase) ? _typed + more[_typed.Length..] : _typed + more; if (whole.Length > _typed.Length) { _quiet = true; _address.Text = whole; _address.SelectionStart = _typed.Length; _address.SelectionEnd = whole.Length; _quiet = false; } }
        _deleting = false; if (S.SearchSuggestions && _cur?.Private != true && _typed.Trim().Length > 1 && !Omnibox.LooksLikeUrl(_typed)) _ = AskEngine(_typed);
    }
    static readonly HttpClient SuggestHttp = new(new SocketsHttpHandler { UseCookies = false }) { Timeout = TimeSpan.FromSeconds(5), MaxResponseContentBufferSize = 200_000 };
    /// <summary>For the checks: the search engine's answer.</summary>
    internal static Func<string, Task<string>>? SuggestStandIn { get; set; }
    /// <summary>Only with "Search suggestions" switched on: what's typed goes to the search engine, after a short pause.</summary>
    async Task AskEngine(string text)
    {
        _later?.Cancel(); var c = _later = new(); try { await Task.Delay(220, c.Token); if (Engines.Suggest(text) is not { } url) return; var json = SuggestStandIn is { } f ? await f(url) : await SuggestHttp.GetStringAsync(url, c.Token); if (c.IsCancellationRequested || !_editing || _typed != text) return; _asking = Omnibox.ParseSuggestions(json); FillSuggestions(); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException) { }
    }

    List<OmniCandidate> Known() { var v = BrowserData.Shared.Version; if (_known.Version != v) _known = (v, BrowserLibrary.Candidates(_profile)); return _known.List; }
    void FillSuggestions()
    {
        var q = _typed.Trim(); _pick = -1; _suggestList.Children.Clear(); _found.Clear();
        if (q.Length > 0)
        {
            var open = _tabs.Where(t => t != _cur && t.Url.Length > 0 && !t.Special && t.Private == _cur?.Private).Select(t => new OmniCandidate(t.Name, t.Url, 1, t.LastUsed, false, t.Id.ToString())); var ranked = Omnibox.Rank(q, (_cur?.Private == true ? Known().Where(k => k.Bookmarked) : Known()).Concat(open), DateTime.Now, 7);
            if (Engines.ByKey(q) is { } k) _found.Add(new(OmniKind.Keyword, $"Search {k.keyword.Name}: {q[(q.IndexOf(' ') + 1)..]}", k.url, 0)); var first = Omnibox.ToUrl(q) is { } u ? new OmniMatch(OmniKind.Url, q, u, 0) : new OmniMatch(OmniKind.Search, q, Engines.Url(q), 0); _found.Add(first); _found.AddRange(ranked.Where(r => r.Url != first.Url)); foreach (var s in _asking.Where(s => !s.Equals(q, StringComparison.OrdinalIgnoreCase)).Take(5)) _found.Add(new(OmniKind.Suggestion, s, Engines.Url(s), 0));
        }
        for (int i = 0; i < _found.Count; i++) { int n = i; _suggestList.Children.Add(SuggestRow(_found[i], () => Choose(n, false))); }
        if (_suggestList.Children.Count > 0) { if (_suggest.Child is null) _suggest.Child = new ScrollViewer { Content = _suggestList, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }; PlaceSuggestions(); } _suggest.IsVisible = _suggestList.Children.Count > 0 && _editing;
    }
    Control SuggestRow(OmniMatch m, Action go)
    {
        var row = new DockPanel { VerticalAlignment = VerticalAlignment.Center }; Control icon = m.Kind is OmniKind.Search or OmniKind.Suggestion or OmniKind.Keyword ? Ui.Icon(Glyph.Search, 14, P.SubText) : SiteIcon(m.Url, 18, P.SubText); icon.Width = 26; icon.Margin = new Thickness(4, 0, 8, 0); DockPanel.SetDock(icon, Dock.Left); row.Children.Add(icon);
        var why = m.Kind switch { OmniKind.OpenTab => "Switch to this tab", OmniKind.Bookmark => "Bookmark", OmniKind.Search => Engines.Name, _ => "" }; if (why.Length > 0) { var w = Ui.Text(why, 12, m.Kind == OmniKind.OpenTab ? P.AccentInk : P.SubText); w.Margin = new Thickness(12, 0, 6, 0); DockPanel.SetDock(w, Dock.Right); row.Children.Add(w); }
        if (m.Kind == OmniKind.History) { var x = Small(Glyph.Close, "Forget this", () => { Past_.RemoveAll(h => h.Url == m.Url); BrowserData.Shared.SaveSoon(); FillSuggestions(); }); DockPanel.SetDock(x, Dock.Right); row.Children.Add(x); }
        var (site, rest) = Names.Address(m.Url); bool page = m.Kind is OmniKind.History or OmniKind.Bookmark or OmniKind.OpenTab; var title = Ui.Text(page && Names.Clean(m.Title) is { Length: > 0 } t ? t : m.Kind == OmniKind.Url ? site + rest : Names.Clean(m.Title), 14, P.Text); if (page) { var g = new Grid { ColumnDefinitions = new("*,Auto") }; title.Margin = new Thickness(0, 0, 10, 0); g.ColumnDefinitions = new("Auto,*"); title.MaxWidth = 330; g.Children.Add(title); var a = Ui.Text(site + rest, 12.5, P.SubText); Grid.SetColumn(a, 1); g.Children.Add(a); row.Children.Add(g); } else row.Children.Add(title);
        var b = new Border { Child = row, MinHeight = 38, CornerRadius = new CornerRadius(10), Background = Brushes.Transparent, Cursor = Cursors.Hand, Tag = m }; b.PointerEntered += (_, _) => Paint(_suggestList.Children.IndexOf(b)); b.PointerExited += (_, _) => Paint(_pick); b.PointerPressed += (_, e) => e.Handled = true; b.PointerReleased += (_, e) => { if (e.Handled) return; e.Handled = true; if (e.InitialPressMouseButton == MouseButton.Middle || e.KeyModifiers.HasFlag(KeyModifiers.Meta)) Choose(_found.IndexOf(m), true); else go(); }; AutomationProperties.SetName(b, Names.Clean(m.Title)); return b;
    }
    void Paint(int at) { for (int i = 0; i < _suggestList.Children.Count; i++) ((Border)_suggestList.Children[i]).Background = i == at ? P.CardHover : Brushes.Transparent; }
    void BuildSuggestions() { Grid.SetRowSpan(_suggest, 2); }
    void PlaceSuggestions() { if (_pill.TranslatePoint(default, Root) is not { } p || _pill.Bounds.Width < 10) return; double w = Math.Max(_pill.Bounds.Width, Math.Min(460, Bounds.Width - 24)); _suggest.Width = w; _suggest.MaxHeight = Math.Max(160, Bounds.Height - 90); _suggest.Margin = new Thickness(Math.Clamp(p.X, 12, Math.Max(12, Bounds.Width - w - 12)), p.Y + _pill.Bounds.Height + 6, 0, 0); }

    void Choose(int i, bool newTab)
    {
        if (i < 0 || i >= _found.Count) return; var m = _found[i]; EndEdit(); if (m.Kind == OmniKind.OpenTab && !newTab && _tabs.FirstOrDefault(t => t.Id.ToString() == m.TabKey) is { } t) { var empty = _cur is { Url.Length: 0 } c ? c : null; Activate(t); if (empty is not null) CloseTab(empty, false); return; } Open(m.Url, newTab);
    }
    void AddressKey(object? s, KeyEventArgs e)
    {
        var m = e.KeyModifiers; switch (e.Key)
        {
            case Key.Enter: e.Handled = true; if (_pick >= 0) { Choose(_pick, m.HasFlag(KeyModifiers.Meta) || m.HasFlag(KeyModifiers.Alt)); break; } var text = _address.Text ?? ""; EndEdit(true); if (Engines.Typed(text) is { } url) Open(url, m.HasFlag(KeyModifiers.Meta) || m.HasFlag(KeyModifiers.Alt)); break;
            case Key.Escape: e.Handled = true; if (_suggest.IsVisible && _pick >= 0) { _pick = -1; Paint(-1); _quiet = true; _address.Text = _typed; _quiet = false; } else EndEdit(true); break;
            case Key.Down or Key.Up or Key.Tab when _found.Count > 0 && (e.Key != Key.Tab || m == KeyModifiers.None): e.Handled = true; _pick = e.Key != Key.Up ? (_pick + 2) % (_found.Count + 1) - 1 : _pick < 0 ? _found.Count - 1 : _pick - 1; Paint(_pick); _quiet = true; _address.Text = _pick < 0 ? _typed : _found[_pick] is { Kind: OmniKind.Search or OmniKind.Suggestion } f ? f.Title : _found[_pick].Url; _address.CaretIndex = _address.Text!.Length; _quiet = false; break;
            case Key.Delete or Key.Back when m == KeyModifiers.Shift && _pick >= 0 && _found[_pick].Kind == OmniKind.History: e.Handled = true; var h = _found[_pick]; Past_.RemoveAll(x => x.Url == h.Url); BrowserData.Shared.SaveSoon(); FillSuggestions(); break;
            case Key.Delete or Key.Back: _deleting = true; break; case Key.V when m == (KeyModifiers.Meta | KeyModifiers.Shift): e.Handled = true; _ = PasteAndGo(); break;
        }
    }
    async Task<string> Pasteboard() => Clipboard is { } c ? await Avalonia.Input.Platform.ClipboardExtensions.TryGetTextAsync(c) ?? "" : "";
    async Task PasteAndGo() { var clip = Names.Clean(await Pasteboard(), 4000); if (Engines.Typed(clip, false) is { } u) { EndEdit(); Open(u); } else Toast("There is no text to paste."); }
    void AddressMenu() { var t = _cur; ShowMenu([new(Glyph.Copy, "Copy address", t?.Url.Length > 0 ? () => CopyLink(t.Url) : null), new("sf:doc.on.clipboard", "Paste and go", () => _ = PasteAndGo()), new(Glyph.Edit, "Edit address", () => Edit())], _pill); }
    /// <summary>A right click on Back or Forward.</summary>
    void TrailMenu(Control at) => ShowMenu([new(Glyph.Back, "Back", _cur?.Pane?.CanGoBack == true ? GoBack : null), new(Glyph.Forward, "Forward", _cur?.Pane?.CanGoForward == true ? GoForward : null), new("-", "-", null), new(Glyph.History, "History", () => LibrarySheet(1))], at);
    void Home() => Open(S.HomePage.Length > 0 ? Omnibox.ToUrl(S.HomePage) ?? S.HomePage : "https://www.google.com/");
    void ToggleDark() { S.DarkPages = !S.DarkPages; BrowserEngine.Save(); foreach (var w in Windows) foreach (var t in w._tabs) if (t.Pane is { } p) p.Dark = w.PageDark; RefreshBar(); Toast(S.DarkPages ? P.IsLight ? "Dark websites: on while the browser is dark" : "Dark websites: on, where the site has a dark look" : "Dark websites: off"); }

    // ───────── zoom ─────────
    void Zoom(int by) { if (_cur is not { Pane: { } p } t || !t.IsWeb) return; var z = by == 0 ? S.DefaultZoom : SiteZoom.Next(p.Zoom, by > 0); foreach (var x in Windows.SelectMany(w => w._tabs)) if (x.Pane is { } q && SiteZoom.Key(x.Url) == SiteZoom.Key(t.Url)) q.Zoom = z; if (!t.Private) { SiteZoom.Remember(S.SiteZoom, t.Url, z, S.DefaultZoom); BrowserEngine.Save(); } RefreshBar(); Toast("Zoom " + SiteZoom.Label(z)); }
}
