using System.Text.Json;
using Arctolite.Core.Apps.Browser;
using Arctolite.Core.Settings;
using Arctolite.Services;
using Arctolite.Services.Browser;

namespace Arctolite.UI.Browser;

/// <summary>What the browser shows itself: the start page, problems, find on page, reader view, the source, pages for other apps.</summary>
public sealed partial class BrowserWindow
{
    // ───────── start page and problems ─────────

    void FillOver(Tab? t) { if (_gridOpen) return; _over.Children.Clear(); if (t is null) return; if (t.Problem is { } p) _over.Children.Add(ProblemPage(t, p)); else if (t.Url.Length == 0 && t.Pane is null or { Closed: true } || t.Url.Length == 0) _over.Children.Add(StartPage(t)); }

    Control StartPage(Tab t)
    {
        var s = new StackPanel { MaxWidth = 860, Margin = new Thickness(24, 26, 24, 40) }; TextBlock Head(string x) { var h = Ui.Text(x, 19, P.Text, FontWeight.Bold); h.Margin = new Thickness(4, 0, 0, 10); return h; }
        if (t.Private)
        {
            var c = new StackPanel { Margin = new Thickness(0, 60, 0, 0), MaxWidth = 520 }; var i = Ui.Icon("sf:eyeglasses", 52, Purple); i.Margin = new Thickness(0, 0, 0, 14); c.Children.Add(i); var h = Ui.Text("Private tab", 24, P.Text, FontWeight.Bold); h.HorizontalAlignment = HorizontalAlignment.Center; c.Children.Add(h); var x = Ui.Text("Pages you visit here aren't kept in your history, and their cookies and data go when the last private tab closes. Downloads stay. Websites, your network and whoever runs it can still see where you go.", 14, P.SubText, wrap: true); x.TextAlignment = TextAlignment.Center; x.Margin = new Thickness(0, 10, 0, 0); c.Children.Add(x); s.Children.Add(c); return new ScrollViewer { Content = s };
        }
        if (!Prefs.AdsAsked && !S.BlockAds || S.BlockAds && AdBlocker.Doing.Length > 0) s.Children.Add(BlockerOffer());
        var favs = BrowserData.Shared.Bookmarks.Where(b => b.Folder.Length == 0).Take(24).ToList(); if (favs.Count > 0) { s.Children.Add(Head("Favorites")); s.Children.Add(Tiles(favs, true)); } var often = BrowserData.Shared.Frequent(12, _profile).Where(f => favs.All(b => Names.Site(b.Url) != Names.Site(f.Url))).ToList(); if (often.Count > 0) { s.Children.Add(Head("Visited often")); s.Children.Add(Tiles(often, false)); }
        var later = Later_.Where(p => !p.Read).Take(4).ToList(); if (later.Count > 0) { s.Children.Add(Head("Reading list")); foreach (var p in later) s.Children.Add(Line(p.Url, p.Title.Length > 0 ? Names.Clean(p.Title) : Names.Site(p.Url), Names.Site(p.Url) + (p.Minutes > 0 ? $"  ·  {p.Minutes} min" : ""), () => OpenLater(p))); } var closed = Closed_.Take(5).ToList(); if (closed.Count > 0) { s.Children.Add(Head("Recently closed")); foreach (var k in closed) { var row = Line(k.Url, Names.Clean(k.Title) is { Length: > 0 } n ? n : Names.Site(k.Url), Names.Site(k.Url), () => { var empty = _cur; Reopen(k); if (empty is { Url.Length: 0 }) CloseTab(empty, false); }); s.Children.Add(row); } }
        if (favs.Count + often.Count + closed.Count == 0) { var w = new StackPanel { Margin = new Thickness(0, 40, 0, 0) }; w.Children.Add(Ui.Icon("sf:safari", 54, P.SubText)); var h = Ui.Text("Where to?", 24, P.Text, FontWeight.Bold); h.HorizontalAlignment = HorizontalAlignment.Center; h.Margin = new Thickness(0, 14, 0, 6); w.Children.Add(h); var x = Ui.Text("Type an address or a search above. Sites you star and visit often appear here.", 14, P.SubText, wrap: true); x.TextAlignment = TextAlignment.Center; w.Children.Add(x); var im = new GlassButton("sf:square.and.arrow.down", "Bring bookmarks from another browser…") { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 18, 0, 0) }; im.Click += () => _ = ImportSheet(); w.Children.Add(im); s.Children.Add(w); }
        return new ScrollViewer { Content = s, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    }
    Control BlockerOffer()
    {
        var g = new DockPanel(); var i = Ui.Icon("sf:shield", 26, P.AccentInk); i.Margin = new Thickness(2, 0, 14, 0); DockPanel.SetDock(i, Dock.Left); g.Children.Add(i); var c = Card(g, 16, new Thickness(16, 13)); c.Margin = new Thickness(0, 0, 0, 24); if (S.BlockAds) { g.Children.Add(Ui.Text(AdBlocker.Doing, 14, P.Text)); return c; }
        var no = new GlassButton(null, "Not now") { MinHeight = 38 }; no.Click += () => { Prefs.AdsAsked = true; BrowserEngine.Save(); FillOver(_cur); }; var yes = new GlassButton(null, "Turn on", accent: true) { MinHeight = 38, Margin = new Thickness(8, 0, 0, 0) }; yes.Click += () => SetBlocker(true); var b = Row(); b.Margin = new Thickness(14, 0, 0, 0); b.Children.Add(no); b.Children.Add(yes); DockPanel.SetDock(b, Dock.Right); g.Children.Add(b);
        var x = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; x.Children.Add(Ui.Text("Block ads and trackers?", 15, P.Text, FontWeight.SemiBold)); x.Children.Add(Ui.Text("Downloads EasyList, EasyPrivacy and Peter Lowe's list, and looks for newer ones every four days.", 12.5, P.SubText, wrap: true)); g.Children.Add(x); return c;
    }
    internal void SetBlocker(bool on) { S.BlockAds = on; Prefs.AdsAsked = true; BrowserEngine.Save(); _ready = AdBlocker.Ready; if (on) { _ = AdBlocker.EnsureLoaded(); if (AdBlocker.Ready) Renew(); } else Renew(); FillOver(_cur); }

    WrapPanel Tiles(IEnumerable<BrowserData.Entry> l, bool favorites)
    {
        var w = new WrapPanel { Margin = new Thickness(0, 0, 0, 22) }; foreach (var e in l)
        {
            var s = new StackPanel { Width = 92 }; var box = new Border { Width = 58, Height = 58, CornerRadius = new CornerRadius(15), Background = P.Card, HorizontalAlignment = HorizontalAlignment.Center }; box.Child = SiteIcon(e.Url, 28, P.SubText); ((Control)box.Child).HorizontalAlignment = HorizontalAlignment.Center; s.Children.Add(box); var name = favorites && e.Title.Length > 0 ? Names.Clean(e.Title, 40) : Names.Site(e.Url); var t = Ui.Text(name, 12, P.Text); t.HorizontalAlignment = HorizontalAlignment.Center; t.Margin = new Thickness(2, 7, 2, 0); s.Children.Add(t);
            var b = new Border { Child = s, Padding = new Thickness(4, 9), CornerRadius = new CornerRadius(14), Background = Brushes.Transparent, Margin = new Thickness(0, 0, 4, 4) }; AutomationProperties.SetName(b, name); ToolTip.SetTip(b, Names.Clean(e.Url, 200)); Kit.Pressable(b, () => Open(e.Url), () => { if (favorites) BookmarkMenu(e, b); else ShowMenu([new(Glyph.Add, "Open in new tab", () => Open(e.Url, true)), new(Glyph.Delete, "Forget this site", () => { var h = Names.Site(e.Url); Past_.RemoveAll(x => Names.Site(x.Url) == h); BrowserData.Shared.SaveSoon(); FillOver(_cur); })], b); }, P.CardHover); b.AddHandler(PointerReleasedEvent, (_, a) => { if (a.InitialPressMouseButton == MouseButton.Middle) { a.Handled = true; NewTab(e.Url, activate: false); } }); w.Children.Add(b);
        }
        return w;
    }
    /// <summary>A page in a list: icon, title, address.</summary>
    Border Line(string url, string title, string sub, Action go, Action? more = null, Control? right = null) => Line(SiteIcon(url, 20, P.SubText), title, sub, go, more, right);
    Border Line(Control icon, string title, string sub, Action go, Action? more = null, Control? right = null)
    {
        var r = new DockPanel(); icon.Margin = new Thickness(4, 0, 12, 0); DockPanel.SetDock(icon, Dock.Left); r.Children.Add(icon); if (right is not null) { DockPanel.SetDock(right, Dock.Right); r.Children.Add(right); } var x = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; x.Children.Add(Ui.Text(title, 14, Skin.Text)); if (sub.Length > 0) x.Children.Add(Ui.Text(sub, 12, Skin.SubText)); r.Children.Add(x); var b = new Border { Child = r, MinHeight = 46, Padding = new Thickness(8, 4), CornerRadius = new CornerRadius(11), Background = Brushes.Transparent }; AutomationProperties.SetName(b, title); Kit.Pressable(b, go, more, Skin.Hover); return b;
    }

    Control ProblemPage(Tab t, Problem p)
    {
        var s = new StackPanel { MaxWidth = 560, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(28) }; var i = Ui.Icon(p.Icon, 50, p.Key is null ? P.SubText : Skin.Danger); i.Margin = new Thickness(0, 0, 0, 16); s.Children.Add(i); var h = Ui.Text(p.Title, 24, P.Text, FontWeight.Bold, wrap: true); h.TextAlignment = TextAlignment.Center; s.Children.Add(h); var x = Ui.Text(p.Text, 14.5, P.SubText, wrap: true); x.TextAlignment = TextAlignment.Center; x.Margin = new Thickness(0, 10, 0, 0); s.Children.Add(x);
        var b = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 22, 0, 0) }; GlassButton Add(string text, Action act, bool accent = false) { var g = new GlassButton(null, text, accent) { Margin = new Thickness(5) }; g.Click += act; b.Children.Add(g); return g; }
        if (p.Key is null) { Add("Try again", Reload, true); if (Later_.FirstOrDefault(x => x.Url == t.Url && x.Copy.Length > 0) is { } kept) Add("Read the kept copy", () => _ = ReadCopy(kept)); if (t.Url.StartsWith("https://", StringComparison.Ordinal) && Uri.TryCreate(t.Url, UriKind.Absolute, out var u) && p.Icon == "sf:questionmark.circle") Add("Search for it", () => Open(Engines.Url(u.IdnHost))); }
        else
        {
            Add("Go back", () => { if (t.Committed.Length > 0 && t.Committed != p.Url) GoBack(); else if (t.Opener is not null) CloseTab(t); else { t.Problem = null; t.Url = ""; ShowPage(); Refresh(t); } }, true);
            var why = new StackPanel { IsVisible = false, Margin = new Thickness(0, 14, 0, 0) }; Add("Details", () => why.IsVisible = !why.IsVisible); var d = Ui.Text((p.Certificate is { Length: > 0 } c ? $"The certificate is made out to “{c}”. " : "") + $"If you go on, macOS' warning is ignored for this certificate of {Names.Site(p.Url)} until you close the browser. What you send there may be read or changed on the way.", 13, P.SubText, wrap: true); d.TextAlignment = TextAlignment.Center; why.Children.Add(d);
            var go = new GlassButton(null, "Visit this website anyway…", danger: true) { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 12, 0, 0) }; go.Click += () => _ = Anyway(); why.Children.Add(go); s.Children.Add(b); s.Children.Add(why); return new ScrollViewer { Content = s };
            async Task Anyway() { if (!await Sheets.Confirm($"Visit {Names.Site(p.Url)} without a safe connection?", "Only do this when you know the site and why its certificate isn't trusted. Don't enter passwords or card numbers there.", "Visit anyway", danger: true, cancel: "Don't visit")) return; WebPane.Accept(p.Key!); Load(t, p.Url); }
        }
        s.Children.Add(b); return new ScrollViewer { Content = s };
    }

    // ───────── find on page ─────────

    readonly Border _findBar = new() { IsVisible = false, Padding = new Thickness(10, 3, 10, 6) }; TextBox _findBox = null!; readonly TextBlock _findCount = Ui.Text("", 12.5); bool _exact; int _findAt, _findAll; GlassButton _findCase = null!;
    void BuildFind()
    {
        var b = new GlassTextBox("Find on page"); _findBox = b.Box; b.Width = 260; b.HorizontalAlignment = HorizontalAlignment.Left; _findBox.TextChanged += (_, _) => _ = Find(0); _findBox.AddHandler(KeyDownEvent, (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; _ = Find(e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? -1 : 1); } else if (e.Key == Key.Escape) { e.Handled = true; CloseFind(true); } }, RoutingStrategies.Tunnel);
        var r = Row(); r.Children.Add(b); _findCount.Margin = new Thickness(12, 0, 8, 0); _findCount.MinWidth = 64; r.Children.Add(_findCount); _findBar.Child = r; r.Children.Add(Small("sf:chevron.up", "Previous match", () => _ = Find(-1))); r.Children.Add(Small("sf:chevron.down", "Next match", () => _ = Find(1))); _findCase = new GlassButton(null, "Match case") { MinHeight = 36, Margin = new Thickness(8, 0, 8, 0) }; _findCase.Click += () => { _exact = !_exact; _findCase.SetAccent(_exact); _ = Find(0); }; r.Children.Add(_findCase); r.Children.Add(Small(Glyph.Close, "Close find", () => CloseFind(true)));
    }
    void RepaintFind() { _findCount.Foreground = P.SubText; foreach (var b in ((Panel)_findBar.Child!).Children.OfType<GlassButton>()) if (b != _findCase) b.SetForeground(P.Text); }
    void OpenFind() { if (_cur?.Pane is null || _cur.Problem is not null) { Toast("Open a page first."); return; } if (_editing) EndEdit(); ShowGrid(false); _findBar.IsVisible = true; (_cur.Reader ?? _cur.Pane).LeavePage(); _findBox.Focus(); _findBox.SelectAll(); if (_findBox.Text?.Length > 0) _ = Find(0); }
    void CloseFind(bool page = false) { if (!_findBar.IsVisible) return; _findBar.IsVisible = false; if ((_cur?.Reader ?? _cur?.Pane) is { } p) { _ = p.Find(""); if (page && !MacApp.Headless) p.FocusPage(); } if (page) Focus(); }
    /// <param name="by">0: from the start (the text changed); 1 the next, -1 the one before.</param>
    async Task Find(int by)
    {
        if ((_cur?.Reader ?? _cur?.Pane) is not { } p || !_findBar.IsVisible) return; var q = _findBox.Text ?? ""; if (q.Length == 0) { _findCount.Text = ""; _findAll = 0; await p.Find(""); return; }
        if (by == 0 || _findAll == 0) { _ = int.TryParse(await p.Run(PageScripts.Count(q, _exact), inside: true), out _findAll); _findAt = 0; if (_findBox.Text != q) return; if (by == 0) await p.Run("getSelection().removeAllRanges()", inside: true); } bool found = await p.Find(q, by < 0, _exact); if (_findBox.Text != q) return;
        if (!found) { _findCount.Text = "Not found"; return; } _findAt = _findAll < 1 ? 1 : by < 0 ? (_findAt + _findAll - 2) % _findAll + 1 : _findAt % _findAll + 1; _findCount.Text = _findAll > 0 ? $"{_findAt} of {_findAll}" : "Found";
    }

    // ───────── reader view ─────────

    readonly Border _readerBar = new() { IsVisible = false, Padding = new Thickness(12, 2, 12, 6) };
    async Task ToggleReader()
    {
        if (_cur is not { } t) return; if (t.Reader is not null) { CloseReader(t); return; } if (t.Pane is not { } p || !t.IsWeb || t.Problem is not null) { Toast("Open an article first."); return; } var html = JsonSerializer.Deserialize<string?>(await p.Run("document.documentElement ? document.documentElement.outerHTML.slice(0, 6000000) : ''", inside: true)) ?? ""; var url = t.Committed; var a = await Task.Run(() => { try { return ReaderView.Extract(html, url); } catch (Exception e) when (e is InvalidOperationException or ArgumentException) { return null; } });
        if (t.Committed != url || t.Pane != p) return; if (a is null) { Toast("There's no article on this page to read."); return; } t.Article = a; ShowReader(t);
    }
    /// <summary>The article in a panel of its own without JavaScript: its text is the page's, everything else is the browser's.</summary>
    void ShowReader(Tab t)
    {
        if (t.Article is not { } a) return; if (t.Reader is null) { var r = t.Reader = new WebPane(WebPane.Kind.NoScripts | WebPane.Kind.Private) { Round = 0 }; _pages.Children.Add(r); r.Going += g => { if (g.Url is "about:blank" or "about:srcdoc") return; g.Cancel = true; if (!g.Clicked || !Allowed(g.Url)) return; Dispatcher.UIThread.Post(() => { if (g.WantsTab) NewTab(g.Url, g.Shift, t.Private, t); else { CloseReader(t); Load(t, g.Url); } }); }; r.Dark = !P.IsLight; r.Shortcut = Do; r.AddScript("addEventListener('pointerdown', e => { if (e.isTrusted) window.webkit.messageHandlers.arctolite.postMessage({ t: 'here' }).catch(() => {}); }, true)", WebPane.World.Inside); r.Inside += m => { m.Reply(); if (t == Other) Activate(t); }; } t.Reader.Dark = !P.IsLight;
        static string H(string x) => System.Net.WebUtility.HtmlEncode(Names.Clean(x, 500)); var c = P.AccentInk.Color; t.Reader.Html($"<!doctype html><html><head><meta charset=utf-8><meta http-equiv=Content-Security-Policy content=\"default-src 'none'; img-src https: http: data:; style-src 'unsafe-inline'\"><meta name=referrer content=no-referrer><title>{H(a.Title)}</title><style>{ReaderView.Css(!P.IsLight, P.Look == AppLook.Oled, S.ReaderFontSize, $"#{c.R:X2}{c.G:X2}{c.B:X2}").Replace("\"Segoe UI\"", "-apple-system")}</style></head><body style=\"margin:0\"><div class=\"rv\"><div class=\"col\" style=\"padding-top:36px\"><div class=\"site\">{H(a.Site)}</div><h1 class=\"title\">{H(a.Title)}</h1><div class=\"meta\">{H(string.Join(" · ", new[] { a.Byline, a.Minutes + " min read" }.Where(x => x.Length > 0)))}</div>{WithoutTitle(a.Html, a.Title)}</div></div></body></html>");
        var row = new DockPanel(); var done = new GlassButton(null, "Done", accent: true) { MinHeight = 36 }; done.Click += () => CloseReader(t); DockPanel.SetDock(done, Dock.Right); row.Children.Add(done); var l = Row(); GlassButton Size(string x, string name, int by) { var b = new GlassButton(null, x) { MinHeight = 36, MinWidth = 44, Margin = new Thickness(0, 0, 8, 0) }; AutomationProperties.SetName(b, name); b.Click += () => { S.ReaderFontSize = Math.Clamp(S.ReaderFontSize + by, 12, 40); BrowserEngine.Save(); ShowReader(t); }; return b; } l.Children.Add(Size("A−", "Smaller text", -2)); l.Children.Add(Size("A+", "Bigger text", 2)); l.Children.Add(Ui.Text("Reader view", 13, P.SubText)); row.Children.Add(l); _readerBar.Child = row; if (t == _cur) { CloseFind(); ShowPage(); RefreshBar(); }
    }
    /// <summary>The article often starts with its own title: it stands above already.</summary>
    static string WithoutTitle(string html, string title) { var m = System.Text.RegularExpressions.Regex.Match(html, @"<h1\b[^>]*>(.*?)</h1>", System.Text.RegularExpressions.RegexOptions.Singleline | System.Text.RegularExpressions.RegexOptions.IgnoreCase); return m.Success && m.Index < 1500 && title.StartsWith(System.Net.WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Replace(m.Groups[1].Value, "<[^>]*>", "")).Trim(), StringComparison.OrdinalIgnoreCase) ? html.Remove(m.Index, m.Length) : html; }
    void CloseReader(Tab t) { t.Article = null; if (t.Reader is not { } r) return; t.Reader = null; _pages.Children.Remove(r); r.Close(); if (t == _cur) { ShowPage(); RefreshBar(); } }

    // ───────── source, picture in picture, saving, printing, AI ─────────

    async Task ViewSource()
    {
        if (_cur is not { Pane: { } p } t || !t.IsWeb) { Toast("Open a page first."); return; } var url = t.Committed; var b = await p.Source(); var text = b is { Length: > 0 } ? System.Text.Encoding.UTF8.GetString(b.AsSpan(0, Math.Min(b.Length, 5_000_000))) : JsonSerializer.Deserialize<string?>(await p.Run("document.documentElement.outerHTML", inside: true)) ?? "";
        var n = NewTab(null, false, t.Private, t); n.Special = true; n.Url = "view-source:" + url; n.Title = "Source of " + Names.Site(url); var lines = text.Split('\n'); var h = new System.Text.StringBuilder("<!doctype html><meta charset=utf-8><meta http-equiv=Content-Security-Policy content=\"default-src 'none'; style-src 'unsafe-inline'\"><style>:root{color-scheme:light dark}body{margin:0;font:12.5px/1.55 ui-monospace,Menlo,monospace;counter-reset:n}div{white-space:pre-wrap;overflow-wrap:anywhere;padding-left:64px;position:relative;min-height:1.55em}div:before{counter-increment:n;content:counter(n);position:absolute;left:0;width:48px;text-align:right;opacity:.45}</style>"); foreach (var l in lines.Take(60_000)) h.Append("<div>").Append(System.Net.WebUtility.HtmlEncode(l.TrimEnd('\r'))).Append("</div>"); var all = h.ToString(); n.Again = Show; Show(); Activate(n); void Show() { var v = new WebPane(WebPane.Kind.NoScripts | WebPane.Kind.Private); n.Pane = v; Hook(n, v, own: false); v.Dark = !P.IsLight; v.Html(all); }
    }
    async Task Pip() { if (_cur?.Pane is not { } p || await p.Run(PageScripts.Pip, inside: true) != "true") Toast("Picture in picture isn't available here."); }
    void Print() { if ((_cur?.Reader ?? _cur?.Pane) is { } p && _cur!.Problem is null) p.Print(); else Toast("Open a page first."); }
    async Task SavePage(bool pdf)
    {
        if (_cur is not { Pane: { } p } t || !t.IsWeb || t.Problem is not null) { Toast("Open a page first."); return; } var name = Names.File(t.Name) + (pdf ? ".pdf" : ".webarchive"); if (await Pick.Save(this, pdf ? "Save as PDF" : "Save page", name, pdf ? "pdf" : "webarchive") is not { } path) return;
        var data = pdf ? await (t.Reader ?? p).Pdf() : await p.Archive(); if (data is null) { Toast("The page couldn't be saved."); return; } var why = await Task.Run(() => { try { Storage.Put(path, data); return null; /* (not marked as from the internet: WebKit never opens a marked archive, and this one WebKit has written itself) */ } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return e.Message; } }); Toast(why is null ? $"Saved “{Path.GetFileName(path)}”" : "The page couldn't be saved: " + why, why is null ? "Show in Finder" : null, () => Mac.Reveal(path));
    }
    /// <summary>Hands the page's text to Arctolite AI, which runs on this Mac.</summary>
    async Task AskAbout(string question, string? text = null) { if (_cur is not { Pane: { } p } t || !t.IsWeb) { Toast("Open a page first."); return; } text ??= JsonSerializer.Deserialize<string?>(await p.Run("(document.body ? document.body.innerText : '').slice(0, 400000)", inside: true)); if (string.IsNullOrWhiteSpace(text)) { Toast("There's no text on this page."); return; } if (!AskAI.Ask(t.Name, text, question, t.Private ? null : t.Url)) Toast("Arctolite AI couldn't be opened."); }
}
