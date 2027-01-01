using System.Text.Json;
using Arctolite.Core.Apps.Browser;
using Arctolite.Core.Settings;
using Arctolite.Services;
using Arctolite.Services.Browser;
using Arctolite.UI.Apps;

namespace Arctolite.UI.Browser;

/// <summary>
/// Arctolite Browser: the web with WebKit, under Arctolite's own bar. This part has the window and the tabs' lives:
/// opening, choosing, closing, resting and coming back. Everything a page says about itself (addresses, titles, names,
/// messages) is a stranger's word and shown through <see cref="Names"/>.
/// </summary>
public sealed partial class BrowserWindow : AppWindow
{
    internal static readonly List<BrowserWindow> Windows = new();
    static BrowserPrefs Prefs => BrowserEngine.Prefs; static BrowserSettings S => BrowserEngine.S;
    readonly List<Tab> _tabs = new(); Tab? _cur; string _group = ""; bool _closing;
    readonly Grid _pages = new() { ClipToBounds = true }; readonly Grid _over = new(); // (above the page: start page, problems, tab grid)
    internal IReadOnlyList<Tab> Tabs => _tabs; internal Tab? Current => _cur;

    public BrowserWindow() : this(null) { }
    /// <param name="open">Addresses for a further window (null: the first one, which brings back last time's tabs).</param>
    internal BrowserWindow(IReadOnlyList<string>? open, string profile = "", List<KeptTab>? kept = null, bool empty = false) : base(BrowserEngine.Info, Prefs.Look, 1180, 800)
    {
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent]; _profile = profile; bool first = Windows.Count == 0; Windows.Add(this); Extensions.Start(); Notices.Answered = (id, _) => NoteClicked(id); _group = S.TabGroups.Contains(S.CurrentGroup) ? S.CurrentGroup : "";
        Session.Gather = () => Windows.Count == 0 ? null : Windows.SelectMany(w => w._tabs.Where(t => !t.Private && !t.Special && t.Url.Length > 0).Select((t, i) => { var k = t.Keep(i, t == w._cur); k.Half = w.HalfOf(t); return k; })).ToList();
        BuildBar(); BuildStrip(); BuildFind(); _bookmarksBar = BuildBookmarksBar(); _status = BuildStatus();
        var rows = new DockPanel(); foreach (var c in new Control[] { _strip, _bookmarksBar, _findBar, _readerBar, _wordsBar, _saveBar }) { DockPanel.SetDock(c, Dock.Top); rows.Children.Add(c); if (c == _bookmarksBar) { DockPanel.SetDock(_side, Dock.Left); rows.Children.Add(_side); } }
        var area = new Grid(); area.Children.Add(_pages); area.Children.Add(_over); area.Children.Add(_status); area.Children.Add(_load); BuildSplit(area); rows.Children.Add(area); Body.Children.Add(rows); BuildSuggestions(); Root.Children.Insert(Root.Children.IndexOf(Menu), _suggest); BuildFiller();
        LookChanged += Repaint; AdBlocker.Changed += OnBlocker; Extensions.Changed += OnExtensions; Extensions.Wished += OnWish; SyncFile.Came += OnSynced; Activated += (_, _) => { TellExtensions(); _ = SyncFile.Look(); }; Downloads.Changed += OnDownloads; Downloads.Finished += OnFinished; KeyDown += (_, e) => { if (!e.Handled && Do(e.Key, e.KeyModifiers)) e.Handled = true; };
        AddHandler(KeyDownEvent, (_, e) => { if (e.Key == Key.Tab && e.KeyModifiers.HasFlag(KeyModifiers.Control) && Do(e.Key, e.KeyModifiers)) e.Handled = true; }, RoutingStrategies.Tunnel); // (before it moves the focus)
        PropertyChanged += (_, e) => { if (e.Property == WindowStateProperty) PlaceBar(); }; _sleep.Tick += (_, _) => { _sleep.Stop(); _ = Rest(); };
        Closing += (_, e) => { if (!_sure && Downloads.AnyRunning && Windows.Count == 1) { e.Cancel = true; _ = AskQuit(); } }; Closed += (_, _) => Gone();
        if (first) Start(); else if (empty) { } else if (kept is { Count: > 0 }) { Tab? show = null; foreach (var k in kept.Take(500)) { var t = Revive(k); if (k.Current || show is null) show = t; } if (!show!.Pinned) _group = show.Group; Activate(show); } else { foreach (var u in open ?? []) NewTab(u); if (_tabs.Count == 0) NewTab(); } Repaint();
        if (S.BlockAds) _ = AdBlocker.EnsureLoaded();
        if (S.StartFullScreen && first && !MacApp.Headless) Opened += (_, _) => { if (!IsFullScreen) ToggleFullScreen(); };
    }
    void OnSynced() { if (_closing) return; FillBookmarksBar(); RefreshBar(); if (_cur is { Url.Length: 0 }) FillOver(_cur); }
    bool _sure;
    async Task AskQuit() { if (Sheets.IsOpen) return; if (await Sheets.Confirm("Downloads are still running", "Closing the browser stops them.", "Close anyway", danger: true, cancel: "Keep going")) { _sure = true; Close(); } }

    void Start()
    {
        var now = Session.Now; bool crashed = now.Open; now.Open = true; now.Parked.AddRange(now.Tabs.Where(k => k.Profile.Length > 0)); var kept = now.Tabs.Where(k => k.Profile.Length == 0).Concat(now.Parked.Where(k => k.Profile.Length == 0)).ToList(); now.Parked.RemoveAll(k => k.Profile.Length == 0 || Its(k.Profile) is null); var (restore, open) = BrowserSession.Startup(S.Startup, S.StartupPages, S.HomePage);
        var old = DateTime.Now; kept.RemoveAll(k => TabRules.ShouldClose(k.LastUsed, old, S.CloseTabsAfter, k.Pinned, k.Current) && Closed(k)); bool Closed(KeptTab k) { Remember(k); return true; }
        void Back(IEnumerable<KeptTab> l) { Tab? show = null; Tab? one = null, two = null; foreach (var k in l.Take(500)) { var t = Revive(k); if (k.Current) show = t; if (k.Half == 1) one ??= t; else if (k.Half == 2) two ??= t; } if (one is not null && two is not null) { _left = one; _right = two; } if (show is not null) { if (show.Group != _group && !show.Pinned) _group = show.Group; Activate(show); } }
        if (restore) Back(kept); else { Back(kept.Where(k => k.Pinned).Select(k => { k.Current = false; return k; })); foreach (var u in open) NewTab(u); }
        if (_cur is null) { if (_tabs.LastOrDefault(Shown) is { } t && restore) Activate(t); else NewTab(); }
        var rest = kept.Where(k => !k.Pinned).ToList(); if (BrowserSession.OfferCrashRestore(crashed, restore, rest.Count)) Dispatcher.UIThread.Post(() => Toast("The browser didn't close properly last time.", rest.Count == 1 ? "Restore its tab" : $"Restore {rest.Count} tabs", () => Back(rest)), DispatcherPriority.Background);
        Session.Save(); SyncFile.Soon();
    }
    Tab Revive(KeptTab k) { var t = new Tab { Profile = _profile, Url = k.Url, Committed = k.Url, Title = k.Title, Group = S.TabGroups.Contains(k.Group) ? k.Group : "", Pinned = k.Pinned, LastUsed = k.LastUsed, State = k.State }; _tabs.Insert(k.Pinned ? _tabs.Count(x => x.Pinned) : _tabs.Count, t); _ = LoadIcon(t); StripChanged(); return t; }

    /// <summary>Everything ends with the window; the last one keeps its tabs for next time.</summary>
    void Gone()
    {
        _closing = true; if (Windows.Count == 1) { Session.Now.Open = false; Session.SaveNow(); BrowserEngine.SaveNow(); BrowserData.Flush(); Session.Gather = null; Windows.Remove(this); } else { Windows.Remove(this); var mine = _tabs.Where(t => !t.Private && !t.Special && t.Url.Length > 0).Select(t => t.Keep(-1, t == _cur)).ToList(); if (Windows.All(w => w._profile != _profile)) Session.Now.Parked.AddRange(mine); /* (the last window of a profile: its tabs wait for the next) */ else foreach (var k in mine) Remember(k); Session.Save(); }
        _sleep.Stop(); AdBlocker.Changed -= OnBlocker; Extensions.Changed -= OnExtensions; Extensions.Wished -= OnWish; SyncFile.Came -= OnSynced; Downloads.Changed -= OnDownloads; Downloads.Finished -= OnFinished; foreach (var t in _tabs) Drop(t); _tabs.Clear(); if (Windows.Count == 0) { foreach (var p in Keeping.ToList()) p.Close(); Keeping.Clear(); HomeTranslator.Forget(); }
        if (!Windows.Any(w => w._tabs.Any(t => t.Private))) Downloads.ForgetPrivate(); if (!MacApp.Headless && Windows.Count > 0) MacApp.Settings = () => Windows[^1].ShowSettings();
    }

    // ───────── tabs ─────────

    bool Shown(Tab t) => TabOrder.Shown(t.Private, t.Group, _group) || t.Pinned;
    List<Tab> ShownTabs => _tabs.Where(Shown).ToList();

    /// <param name="url">"" or null: the start page. Must be a web address (or a file the user chose).</param>
    internal Tab NewTab(string? url = null, bool activate = true, bool isPrivate = false, Tab? after = null, string? from = null, WebPane? ready = null)
    {
        var t = new Tab { Profile = _profile, Private = isPrivate, Group = isPrivate ? "" : _group, Opener = after }; int at = after is not null && _tabs.Contains(after) ? TabOrder.InsertIndexAfter(_tabs, after, x => x.Pinned) : _tabs.Count; _tabs.Insert(Math.Clamp(at, 0, _tabs.Count), t);
        if (string.IsNullOrEmpty(url) && ready is null && !isPrivate && S.NewTab != NewTabPage.Favorites) url = S.NewTab == NewTabPage.HomePage ? S.HomePage : S.NewTabUrl;
        if (ready is not null) { t.Pane = ready; Hook(t, ready, own: false); t.Url = ready.Url; }
        if (activate) Activate(t); if (ready is null && !string.IsNullOrEmpty(url)) Load(t, Omnibox.ToUrl(url) ?? url, from); StripChanged(); Session.Save(); return t;
    }

    internal void Activate(Tab t)
    {
        if (!_tabs.Contains(t)) return; if (_cur == t) { ShowGrid(false); return; } var old = _cur; if (old is not null) { old.LastUsed = DateTime.Now; _ = Snap(old); if (_editing) EndEdit(); CloseFind(); _filler.Close(); }
        _cur = t; t.LastUsed = DateTime.Now; if (!Shown(t)) _group = t.Group; ShowGrid(false); if (t.Pane is null && t.Reader is null && t.Url.Length > 0 && t.Problem is null) Wake(t); ShowPage(); Refresh(t); FillExtensionButtons(); StripChanged(); PlanRest(); Session.Save();
        if (t.Asks.Count > 0) _ = AnswerAsks(t); Title = t.Name; if (t.Pane is { } p && !MacApp.Headless) p.FocusPage();
    }
    /// <summary>A tab at rest comes back, with its way back when it's known.</summary>
    void Wake(Tab t) { if (t.Special && t.Again is { } again) { again(); return; } if (t.State is { } s) { var p = Need(t); t.Loading = true; _ = Go(); async Task Go() { await t.Ready; if (p.Closed) return; if (!p.Restore(s)) { t.State = null; p.Go(t.Url); } } } else Load(t, t.Url); }

    /// <summary>Only the tab in front is on screen; panes of others stay alive but hidden.</summary>
    void ShowPage()
    {
        var t = _cur; foreach (var c in _pages.Children) c.IsVisible = t is not null && t.Problem is null && (c == t.Reader || c == t.Pane && t.Reader is null) && !_gridOpen; _over.IsVisible = _gridOpen || t is null || t.Problem is not null || t.Url.Length == 0 && t.Pane is null; if (!_gridOpen) FillOver(t); _readerBar.IsVisible = t?.Reader is not null && !_gridOpen; FillWordsBar(); FillSaveBar(); ShowLoad(); ShowHalves();
    }

    WebPane Need(Tab t)
    {
        if (t.Pane is { Closed: false } have) return have; var kind = WebPane.Kind.Extensions | (S.DevTools ? WebPane.Kind.Inspector : 0) | (Prefs.PlaySoundByThemselves ? WebPane.Kind.Autoplay : 0) | (t.Private ? WebPane.Kind.Private : 0); if (t.Private) kind &= ~WebPane.Kind.Extensions;
        var beside = Windows.SelectMany(w => w._tabs).FirstOrDefault(x => x.Private == t.Private && x.Profile == t.Profile && x.Pane is { Closed: false })?.Pane; var p = new WebPane(kind, BrowserEngine.Agent, beside, Guid.TryParse(t.Profile, out var own) ? own : null); t.Pane = p; Hook(t, p, own: true); TellExtensions(); return p;
    }

    /// <summary>Sets a pane up for a tab. A popup's (<paramref name="own"/> false) shares its opener's scripts and rules.</summary>
    void Hook(Tab t, WebPane p, bool own)
    {
        p.IsVisible = false; _pages.Children.Add(p); p.Muted = t.Muted; p.Zoom = SiteZoom.For(S.SiteZoom, t.Url, S.DefaultZoom); p.Dark = PageDark; if (own) { p.WatchMenu(); Scripts(p, t); t.Ready = Rules(p); }
        p.Going += g => OnGoing(t, p, g); p.Changed += () => OnChanged(t, p); p.Progressed += v => { t.Progress = v; if (t == _cur) ShowLoad(); };
        p.Showing += u => { NotesGone(t); if (t == _cur) _filler.Close(); t.Committed = u; t.Waiting = false; t.Url = u == "about:blank" && t.Url.Length > 0 && t.Special ? t.Url : u; t.Problem = null; if (!t.Special) t.Title = ""; t.Typed = false; t.Video = false; t.Asked = 0; t.Silenced = false; t.Shot = null; t.WordsBefore = t.Words; if (t.Words is { } said) said.Stopped = true; t.Words = null; t.WordsOffer = ""; if (t.Reader is not null) CloseReader(t); p.Zoom = SiteZoom.For(S.SiteZoom, u, S.DefaultZoom); Mute(t); if (t == _cur) { ShowPage(); Status(""); } Refresh(t); };
        p.Shown += (u, code) => { if (!t.Private && !t.Special && code < 400) BrowserData.Shared.Visited(Names.Clean(p.Title, 300), u, t.Profile); _ = Settle(t, p); Session.Save(); if (code < 400) _ = OfferWords(t, p, t.WordsBefore); _ = AfterSent(t, p, code); };
        p.Failed += (u, words, code) => OnFailed(t, u, words, code); p.Distrusted += (k, n) => t.Distrust = (k, n);
        p.NewWindow = (u, clicked) => { if (!Allowed(u, popup: true) || _closing) return false; _asked = p.AskedSize; return true; }; p.Popup += pop => OnPopup(t, pop); p.CloseAsked += () => { if (t.Opener is not null || !p.CanGoBack) CloseTab(t); };
        p.Dialog += q => Ask(t, q); p.Login += q => Ask(t, q); p.Permission += q => _ = OnPermission(t, q); p.Inside += m => OnInside(t, p, m);
        p.Download += d => { t.Downloads++; d.Done += () => t.Downloads--; _ = Downloads.Take(d, t.Private, t.Committed, S.AskWhereToSave ? n => Pick.Save(this, "Save the download", n) : null); if (t.Committed.Length == 0 && !t.Special && t.Url == d.Url) DropEmpty(t); };
        p.Gone += () => { NotesGone(t); t.Problem = new("sf:exclamationmark.triangle", "This page stopped working", "It used too much memory or ran into an error. Other tabs aren't affected.", t.Url); if (t == _cur) ShowPage(); Refresh(t); }; p.FullScreenChanged += on => { if (!on && t == _cur) p.FocusPage(); };
        p.MenuItems = s => PageMenuItems(t, s); p.MenuChosen += (id, s) => PageMenuChosen(t, id, s); p.Shortcut = Do;
    }
    /// <summary>A tab opened only to download something: it closes, the download goes on.</summary>
    void DropEmpty(Tab t) { if (t.Pane?.CanGoBack == true) { t.Url = t.Committed; Refresh(t); } else if (_tabs.Count > 1) Dispatcher.UIThread.Post(() => CloseTab(t, remember: false)); else { t.Url = ""; t.Loading = false; ShowPage(); Refresh(t); } }
    (int Width, int Height) _asked;

    bool PageDarkOn => S.DarkPages && !P.IsLight; bool? PageDark => S.DarkPages ? !P.IsLight : null;
    static async Task Rules(WebPane p) { if (!S.BlockAds) return; await Task.WhenAll(AdBlocker.Now.Names.ToList().Select(n => p.Rules(n))); }
    static void Scripts(WebPane p, Tab t)
    {
        p.AddScript(NoteScript.Page(t.NoteStart), WebPane.World.Page); p.AddScript(NoteScript.Inside, WebPane.World.Inside);
        p.AddScript(PageScripts.Watch, WebPane.World.Inside, allFrames: true); p.AddScript(LoginScript.Code, WebPane.World.Inside, allFrames: true); p.LetAskWhere(); if (S.BlockAds && S.SkipYouTubeAds) p.AddScript(AdBlocker.YouTubeSkipper, WebPane.World.Inside, atEnd: true);
        if (S.UserScripts) foreach (var (code, page) in UserScripts.Injections()) p.AddScript(code, page ? WebPane.World.Page : WebPane.World.User, allFrames: true);
    }
    /// <summary>After a change of scripts or rules: pages use it from their next load on.</summary>
    static void Renew() { foreach (var t in Windows.SelectMany(w => w._tabs)) if (t.Pane is { Closed: false } p && !t.Special) { p.ClearScripts(); p.WatchMenu(); Scripts(p, t); p.ClearRules(); t.Ready = Rules(p); } }
    bool _ready = AdBlocker.Ready; void OnBlocker() { if (_closing) return; if (Windows[0] == this && AdBlocker.Doing.Length == 0) Renew(); if (AdBlocker.Doing.Length == 0 && S.BlockAds) { if (AdBlocker.Trouble is { } t) Toast(t, "Try again", () => _ = AdBlocker.Update()); else if (!_ready && AdBlocker.Ready) { _ready = true; Toast("The ad blocker is ready.", _cur?.IsWeb == true ? "Reload the page" : null, Reload); } } if (_cur is { Url.Length: 0 }) FillOver(_cur); _settingsBlocker?.Invoke(); }

    /// <summary>Opens an address the user chose (typed, clicked in the browser's own lists).</summary>
    internal void Load(Tab t, string url, string? from = null)
    {
        if (!Allowed(url, user: true)) { Toast("That address can't be opened here."); return; } t.Url = url; t.Title = ""; t.Waiting = true; t.Loading = true; t.Problem = null; t.State = null; t.Special = false; var p = Need(t); if (t == _cur) ShowPage(); Refresh(t); _ = Go();
        async Task Go() { await t.Ready; if (p.Closed || t.Url != url) return; if (Uri.TryCreate(url, UriKind.Absolute, out var u)) p.MayOpenWindows = MayPop(u.Host); if (u?.IsFile == true && await Task.Run(() => Downloads.WontOpen(u.LocalPath))) { if (p.Closed || t.Url != url) return; t.Loading = t.Waiting = false; t.Problem = new("sf:hand.raised", "This web archive came from the internet", "macOS doesn't open web archives from elsewhere, because they can pretend to be any site. Pages you save here with Save page open again.", url); if (t == _cur) ShowPage(); Refresh(t); return; }
            if (!p.Go(url, from)) OnFailed(t, url, "The address isn't valid.", 0); }
    }
    /// <summary>In the tab in front, or a new one when it's pinned to its site or there is none.</summary>
    internal void Open(string url, bool newTab = false) { if (newTab || _cur is null) NewTab(url, after: _cur, isPrivate: _cur?.Private == true); else Load(_cur, url); }

    /// <summary>From another app or Finder: into the empty tab in front, else a new one.</summary>
    internal void FromOutside(string url) { ShowGrid(false); if (_cur is { Url.Length: 0, Private: false } t) Load(t, url); else NewTab(url); if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal; if (!MacApp.Headless) Activate(); }

    /// <summary>What may be opened at all. Files only when the user names them; never javascript:, data: or other apps' addresses as pages.</summary>
    static bool Allowed(string url, bool user = false, bool popup = false) => popup && (url.Length == 0 || url == "about:blank") || Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.Scheme is "http" or "https" && u.Host.Length > 0 || url == "about:blank" || user && u.IsFile || popup && u.Scheme == "blob" || popup && IsOther(u.Scheme));
    static bool IsOther(string scheme) => scheme is not ("http" or "https" or "about" or "data" or "blob" or "javascript" or "file" or "ftp" or "view-source" or "webkit-extension" or "safari-web-extension") && !scheme.StartsWith("arctolite", StringComparison.Ordinal) && !scheme.StartsWith("x-apple", StringComparison.Ordinal) && !scheme.StartsWith("vnd", StringComparison.Ordinal);

    void OnGoing(Tab t, WebPane p, WebGoing g)
    {
        if (_closing) { g.Cancel = true; return; } if (!Uri.TryCreate(g.Url, UriKind.Absolute, out var u)) { g.Cancel = g.Main; return; } var s = u.Scheme;
        if (IsOther(s)) { g.Cancel = true; if (g.Main || g.Clicked || g.NewWindow) _ = OtherApp(t, g.Url); return; }
        if (!g.Main && !g.NewWindow) { if (s is "file" or "javascript") g.Cancel = true; return; }
        if (g.WantsTab && (s is "http" or "https")) { g.Cancel = true; NewTab(g.Url, activate: g.Shift, isPrivate: t.Private, after: t, from: t.Committed); if (!g.Shift && !StripShown) Toast("Opened in a new tab"); return; }
        if (s == "file" && g.Main && u.AbsolutePath.EndsWith(".crx", StringComparison.OrdinalIgnoreCase)) { g.Cancel = true; if (!Sheets.IsOpen) _ = AddExtension(u.LocalPath); return; } // (dropped on the page)
        if (s is "data" or "javascript" or "ftp" || s == "file" && !(t.Url == g.Url || t.Committed.StartsWith("file:", StringComparison.Ordinal)) || s.StartsWith("arctolite", StringComparison.Ordinal)) { g.Cancel = true; return; }
        t.Going = g.Url; var note = NoteStart(t, g.Url); if (t.Values != _values || t.NoteStart != note) { t.Values = _values; t.NoteStart = note; p.ClearScripts(); p.WatchMenu(); Scripts(p, t); } // (scripts carry their stored values, and the site's own answer about notifications: fresh ones for the next page)
        if (s is "http" or "https") { if (S.UserScripts && u.AbsolutePath.EndsWith(".user.js", StringComparison.OrdinalIgnoreCase) && !g.Reload) { g.Cancel = true; _ = InstallScript(g.Url); if (t.Committed.Length == 0) DropEmpty(t); return; } if (S.BlockAds && AdBlocker.Covers(S.AllowAdsOn, u.Host)) g.NoRules = true; p.MayOpenWindows = MayPop(u.Host); }
    }
    static bool MayPop(string host) => !S.BlockPopups || S.PopupsAllowedOn.Contains(BrowserSession.HostKey("https://" + host + "/"));

    void OnPopup(Tab from, WebPane pop) { var (w, h) = _asked; if (w > 0 && h > 0 && w < 1000) new PopWindow(this, from, pop, w, h).Show(); else NewTab(isPrivate: from.Private, after: from, ready: pop); }

    void OnChanged(Tab t, WebPane p)
    {
        if (t.Pane != p || _closing) return; t.Loading = p.Loading; if (p.Title.Length > 0 && !t.Special && t.Problem is null && p.Title != t.Title) { t.Title = p.Title; if (!t.Private) BrowserData.Shared.Named(p.Url, Names.Clean(p.Title, 300), t.Profile); }
        if (!p.Loading) t.Waiting = false; if (t.Problem is null && !t.Special && !t.Waiting && p.Url.Length > 0 && p.Url != t.Url && (!p.Loading || SameSite(p.Url, t.Committed))) { t.Url = t.Committed = p.Url; } else if (!p.Loading && t.Problem is null && t.Committed.Length > 0 && !t.Special) t.Url = t.Committed;
        if (!p.Playing) PlanRest(); if (t == _cur) { Title = t.Name; if (WebStore.Page(t.Committed) is not null || _saveBar.IsVisible && t.Sent is null) FillSaveBar(); } Refresh(t);
    }
    static bool SameSite(string a, string b) => Uri.TryCreate(a, UriKind.Absolute, out var x) && Uri.TryCreate(b, UriKind.Absolute, out var y) && x.Scheme == y.Scheme && x.Authority == y.Authority;

    /// <summary>A page is complete: its picture for the grid and its way back for later.</summary>
    async Task Settle(Tab t, WebPane p) { await Task.Delay(700); if (p.Closed || t.Pane != p) return; if (!t.Private && !t.Special) { t.State = await p.State(); Session.Save(); } if (t == _cur) await Snap(t); }
    async Task Snap(Tab t) { if (t.Pane is not { Closed: false } p || t.Problem is not null || t.Committed.Length == 0) return; var url = t.Committed; if (await p.Picture(420) is not { } png || t.Committed != url) return; var b = await Task.Run(() => Ui.Decode(png)); if (b is null || t.Committed != url) return; t.Shot = b; if (_gridOpen) FillGrid(); }

    void OnFailed(Tab t, string url, string words, int code)
    {
        t.Loading = false; t.Waiting = false; if (_closing) return; t.Title = ""; if (url.Length > 0 || t.Going.Length > 0) t.Url = url.Length > 0 ? url : t.Going; var site = Names.Site(t.Url); var (key, name) = t.Distrust; t.Distrust = default;
        t.Problem = code switch
        {
            -1009 or -1020 => new("sf:wifi.slash", "You're offline", "This Mac isn't connected to the internet.", t.Url),
            -1003 or -1006 => new("sf:questionmark.circle", "This site can't be found", $"There is no site called “{site}”. Check the address for typing mistakes.", t.Url),
            -1001 => new("sf:clock", "The site takes too long to answer", $"“{site}” may be busy or down. Try again in a moment.", t.Url),
            -1004 or -1005 => new("sf:bolt.horizontal.circle", "The site doesn't answer", $"“{site}” refused the connection or broke it off.", t.Url),
            <= -1201 and >= -1204 => new("sf:lock.trianglebadge.exclamationmark", "This connection isn't safe", (code switch { -1201 => $"The certificate of “{site}” has expired.", -1204 => $"The certificate of “{site}” isn't valid yet (is this Mac's clock right?).", -1203 => $"Nobody known vouches for the certificate of “{site}”.", _ => $"The certificate of “{site}” isn't valid for it." }) + " Someone may be pretending to be this site to read what you send: passwords, messages, card numbers. Don't go on unless you know why this happens, as with a device in your own network.", t.Url, key, Names.Clean(name, 80)),
            -1200 or -1205 or -1206 => new("sf:lock.slash", "No safe connection", $"“{site}” and this Mac couldn't agree on a safe connection.", t.Url),
            -1007 or -1010 => new("sf:arrow.triangle.2.circlepath", "The site goes round in circles", $"“{site}” keeps sending you from one address to the next. Clearing its cookies can help (the lock in the address bar).", t.Url),
            _ => new("sf:exclamationmark.triangle", "This page couldn't be opened", Names.Clean(words, 300), t.Url),
        };
        if (t == _cur) ShowPage(); Refresh(t);
    }

    void Reload() { if (_cur is not { } t) return; if (t.Problem is not null || t.Pane is null) { if (t.Url.Length > 0) { var had = t.State; t.Problem = null; Load(t, t.Url); t.State = had; } } else { t.Waiting = false; t.Pane.Reload(); } }
    void ReloadAfresh() { if (_cur?.Pane is { } p && _cur.Problem is null) p.Reload(true); else Reload(); }
    void StopOrReload() { if (_cur is { Loading: true } t) { t.Pane?.Stop(); t.Loading = false; if (t.Committed.Length > 0) { t.Url = t.Committed; t.Title = t.Pane?.Title ?? ""; } Refresh(t); } else Reload(); }
    void GoBack() { if (_cur is not { } t) return; if (t.Reader is not null) { CloseReader(t); return; } if (t.Problem is not null && t.Pane is not null && t.Committed.Length > 0) { t.Problem = null; t.Url = t.Committed; t.Title = t.Pane.Title; ShowPage(); Refresh(t); return; } if (t.Pane?.CanGoBack == true) t.Pane.Back(); else if (t.Opener is { } o && _tabs.Contains(o)) { CloseTab(t); Activate(o); } }
    void GoForward() { if (_cur?.Pane?.CanGoForward == true) _cur.Pane.Forward(); }

    /// <summary>Tabs' panes whose downloads still run after the tab closed.</summary>
    static readonly List<WebPane> Keeping = new();
    internal void CloseTab(Tab t, bool remember = true)
    {
        int at = _tabs.IndexOf(t); if (at < 0) return; if (remember && !t.Private && !t.Special && t.Url.Length > 0) Remember(t.Keep(at)); var shown = ShownTabs; int i = shown.IndexOf(t); var mate = Both ? Other : null; if (t == mate) mate = null; _tabs.Remove(t); Drop(t); if (t == _left || t == _right) { Unpair(); if (_cur != t) ShowPage(); }
        if (_cur == t) { _cur = null; var next = mate is not null ? mate : t.Opener is { } o && _tabs.Contains(o) && Shown(o) ? o : shown.Count > 1 && i >= 0 ? shown[i + 1 < shown.Count ? i + 1 : i - 1] : _tabs.LastOrDefault(); bool grid = _gridOpen; if (next is not null) Activate(next); else if (grid) { NewTab(); ShowGrid(true); } else if (Windows.Count > 1 || !MacApp.Headless) { Close(); return; } else NewTab(); if (grid) ShowGrid(true); }
        StripChanged(); if (_gridOpen) FillGrid(); PlanRest(); Session.Save(); if (t.Private && !Windows.Any(w => w._tabs.Any(x => x.Private))) Downloads.ForgetPrivate();
    }
    void Drop(Tab t) { NotesGone(t); while (t.Asks.TryDequeue(out var q)) q.No(); if (t.Reader is { } r) { _pages.Children.Remove(r); r.Close(); t.Reader = null; } if (t.Pane is not { } p) return; t.Pane = null; _pages.Children.Remove(p); if (t.Downloads > 0 && Windows.Count > 0) { Keeping.Add(p); p.PauseMedia(); p.Muted = true; p.Html(""); Downloads.Changed += Look; void Look() { if (t.Downloads > 0) return; Downloads.Changed -= Look; Keeping.Remove(p); p.Close(); } } else p.Close(); }
    List<KeptTab> Closed_ => Session.Now.Closed.Where(k => k.Profile == _profile).ToList(); static void Remember(KeptTab k) { Session.Now.Closed.Insert(0, k); if (Session.Now.Closed.Count > 25) Session.Now.Closed.RemoveRange(25, Session.Now.Closed.Count - 25); }
    void Reopen(KeptTab? k = null) { k ??= Closed_.FirstOrDefault(); if (k is null) { Toast("No closed tabs to reopen."); return; } Session.Now.Closed.Remove(k); k.Back = true; var t = Revive(k); _tabs.Remove(t); _tabs.Insert(TabOrder.ReopenIndex(k.Position, _tabs.Count, _tabs.Count(x => x.Pinned)), t); if (!t.Pinned) _group = t.Group; Activate(t); StripChanged(); }
    void Step(int by) { var l = ShownTabs; if (l.Count > 1 && _cur is { } c) Activate(l[TabOrder.Cycle(l.IndexOf(c), l.Count, by)]); }
    void Duplicate(Tab t) { var n = NewTab(null, false, t.Private, t); n.Url = t.Url; n.Title = t.Title; n.State = t.State; n.Icon = t.Icon; if (t.Pane is { } p && !t.Private) _ = Copy(); else Activate(n); async Task Copy() { n.State = await p.State(); Activate(n); } }
    void SetPin(Tab t, bool on) { if (t.Private) return; t.Pinned = on; _tabs.Remove(t); int n = _tabs.Count(x => x.Pinned); _tabs.Insert(n, t); StripChanged(); Session.Save(); }
    void Mute(Tab t) { if (t.Pane is { } p) p.Muted = t.Muted || S.MutedSites.Contains(BrowserSession.HostKey(t.Url)); }
    bool Silent(Tab t) => t.Muted || S.MutedSites.Contains(BrowserSession.HostKey(t.Url));

    // ───────── rest: tabs nobody looks at ─────────

    /// <summary>Rings once, when the next tab is due; there is none while no tab will be.</summary>
    readonly DispatcherTimer _sleep = new(); internal bool RestPlanned => _sleep.IsEnabled; internal static double MinuteMs { get; set; } = 60_000;
    bool MayRest(Tab t) => t != _cur && t != Other && t.Pane is not null && !t.Private && !t.Special && !t.Playing && !t.Loading && !t.Typed && t.Downloads == 0 && t.Problem is null && t.Asks.Count == 0 && !(t.IsWeb && MayNotify(t, SitePermissions.Origin(t.Url)) == PermissionState.Allow); /* (it would tell nothing while it rests) */
    TimeSpan RestAfter => TimeSpan.FromMilliseconds(S.SleepTabsMinutes * MinuteMs);
    internal void PlanRest() { _sleep.Stop(); if (S.SleepTabsMinutes <= 0 || _closing) return; var due = _tabs.Where(MayRest).Select(t => t.LastUsed + RestAfter - DateTime.Now).DefaultIfEmpty(TimeSpan.MaxValue).Min(); if (due == TimeSpan.MaxValue) return; _sleep.Interval = due < TimeSpan.FromMilliseconds(50) ? TimeSpan.FromMilliseconds(50) : due + TimeSpan.FromMilliseconds(20); _sleep.Start(); }
    async Task RestNow(Tab t) { if (!MayRest(t)) return; var p = t.Pane!; if (t.Shot is null) await Snap(t); var s = await p.State(); if (!MayRest(t) || t.Pane != p) return; t.State = s; t.Pane = null; _pages.Children.Remove(p); p.Close(); Refresh(t); Session.Save(); }
    async Task Rest()
    {
        foreach (var t in _tabs.Where(t => MayRest(t) && DateTime.Now - t.LastUsed >= RestAfter).ToList()) { var p = t.Pane!; if (t.Shot is null) await Snap(t); var s = await p.State(); if (!MayRest(t) || t.Pane != p) continue; t.State = s; t.Pane = null; _pages.Children.Remove(p); p.Close(); Refresh(t); }
        if (S.CloseTabsAfter != CloseOldTabs.Never) foreach (var t in _tabs.Where(t => !t.Private && TabRules.ShouldClose(t.LastUsed, DateTime.Now, S.CloseTabsAfter, t.Pinned, t == _cur)).ToList()) CloseTab(t); Session.Save(); PlanRest();
    }

    // ───────── what the browser's own scripts say ─────────

    void OnInside(Tab t, WebPane p, WebInside m)
    {
        try
        {
            using var d = JsonDocument.Parse(m.Json); var r = d.RootElement; if (r.ValueKind != JsonValueKind.Object) { m.Reply(); return; } var what = r.TryGetProperty("t", out var v) ? v.GetString() : null; string Str(string n) => r.TryGetProperty(n, out var x) && x.ValueKind == JsonValueKind.String ? x.GetString()! : "";
            if (m.FromUserScript) { OnUserScript(t, r, what, Str, m); return; }
            switch (what)
            {
                case "fill" or "fillkey" or "sent": if (OnLogins(_filler, t, p, m, r, what)) return; break; case "typed": t.Typed = true; break; case "here": if (t == Other) Activate(t); break; case "over": if (t == _cur) Status(Str("url")); break; case "icon": _ = LoadIcon(t, Str("url")); break; case "video": t.Video = r.GetProperty("on").GetBoolean(); if (t == _cur) RefreshBar(); break;
                case "words": MoreWords(t, p); break; case "where": _ = Where(t, m); return; case "noteask": _ = NoteAsk(t, m, r.TryGetProperty("click", out var cl) && cl.ValueKind == JsonValueKind.True); return; case "notewait": NoteWait(t, m, Str("id")); return; case "noteclose": if (Notes.TryGetValue(Str("id"), out var nn) && nn.Tab == t) NoteGone(nn); break;
                case "note": { var from = SitePermissions.Origin(m.Site); if (!m.Main || MayNotify(t, from) != PermissionState.Allow) break; NoteShow(t, m, from, Names.Site(from), Str("title"), Str("text"), Str("tag"), r.TryGetProperty("silent", out var si) && si.ValueKind == JsonValueKind.True); return; }
            }
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException) { } m.Reply();
    }
    /// <summary>Counts changes to user scripts' stored values.</summary>
    static int _values;
    void OnUserScript(Tab t, JsonElement r, string? what, Func<string, string> str, WebInside m)
    {
        switch (what)
        {
            case "gmset": UserScripts.SetValue(str("key"), str("name"), str("value")); _values++; break; case "gmdel": UserScripts.SetValue(str("key"), str("name"), null); _values++; break;
            case "gmcopy": if (t == _cur && IsActive) _ = Ui.Copy(this, str("text")); break; case "gmopen": if (Allowed(str("url"))) NewTab(str("url"), activate: false, t.Private, t); break;
            case "gmnote": _ = NoteFromScript(t, m, str("key"), str("title"), str("text"), str("tag"), r.TryGetProperty("silent", out var si) && si.ValueKind == JsonValueKind.True); return; case "notewait": NoteWait(t, m, str("id")); return; case "noteclose": if (Notes.TryGetValue(str("id"), out var nn) && nn.Tab == t) NoteGone(nn); break;
            case "gmxhr": { var copy = r.Clone(); _ = Fetch(); async Task Fetch() { var j = await UserScripts.Fetch(copy); m.Reply(j); } return; }
        }
        m.Reply();
    }

    static readonly System.Net.Http.HttpClient IconHttp = new(new System.Net.Http.SocketsHttpHandler { UseCookies = false, AutomaticDecompression = System.Net.DecompressionMethods.All, MaxAutomaticRedirections = 4 }) { Timeout = TimeSpan.FromSeconds(12), MaxResponseContentBufferSize = 400_000 };
    static readonly Dictionary<string, Bitmap?> Icons = new(); static string IconFile(string host) => Path.Combine(BrowserEngine.DataDir, "Icons", Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(host)))[..24] + ".png");
    /// <summary>A site's little picture: fetched without cookies, small, kept per site (never on disk for private tabs).</summary>
    async Task LoadIcon(Tab t, string? url = null)
    {
        var host = t.Host; if (host.Length == 0) { t.Icon = null; return; } if (Icons.TryGetValue(host, out var have)) { t.Icon = have; t.IconHost = host; Refresh(t); if (have is not null || url is null) return; }
        var file = IconFile(host); byte[]? data = null; Bitmap? b = await Task.Run(() => { try { return File.Exists(file) ? Ui.Decode(File.ReadAllBytes(file), 64) : null; } catch (IOException) { return null; } });
        if (b is null && url is { Length: > 0 } && Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme is "http" or "https") { try { data = await IconHttp.GetByteArrayAsync(url); } catch (Exception e) when (e is System.Net.Http.HttpRequestException or TaskCanceledException or InvalidOperationException) { } if (data is { Length: > 20 }) { b = await Task.Run(() => Ui.Decode(data, 64)); if (b is not null && !t.Private) { var keep = b; _ = Task.Run(() => { try { using var m = new MemoryStream(); keep.Save(m); Storage.Put(file, m.ToArray()); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }); } } }
        if (b is null && url is null) return; Icons[host] = b; if (t.Host == host) { t.Icon = b; t.IconHost = host; Refresh(t); }
    }
    internal static Bitmap? IconFor(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) && Icons.TryGetValue(u.IdnHost.ToLowerInvariant(), out var b) ? b : null;
    /// <summary>A site's icon for the browser's own lists, from memory or disk; never fetched for that.</summary>
    static Control SiteIcon(string url, double size, IBrush fg)
    {
        var g = new Grid { Width = size, Height = size }; if (IconFor(url) is { } b) { g.Children.Add(Picture(b, size)); return g; } g.Children.Add(Ui.Icon(Glyph.Globe, size * 0.85, fg)); if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.IdnHost.Length == 0) return g; var host = u.IdnHost.ToLowerInvariant(); var file = IconFile(host); if (!Icons.ContainsKey(host) && File.Exists(file)) _ = Load(); return g;
        async Task Load() { var p = await Task.Run(() => { try { return Ui.Decode(File.ReadAllBytes(file), 64); } catch (IOException) { return null; } }); if (p is null) return; Icons[host] = p; g.Children.Clear(); g.Children.Add(Picture(p, size)); }
    }
    static Image Picture(Bitmap b, double size) { var i = new Image { Source = b, Width = size, Height = size, Stretch = Stretch.Uniform }; RenderOptions2.HighQuality(i); return i; }
    /// <summary>A tab's look changed: its chip, the bar when it's in front.</summary>
    void Refresh(Tab t) { if (_closing) return; if (t.IconHost != t.Host) { t.Icon = null; t.IconHost = t.Host; _ = LoadIcon(t); } RefreshChip(t); if (t == _cur) RefreshBar(); if (Both && (t == _left || t == _right)) ShowHalves(); TellExtensions(); }
}

/// <summary>A small window for a page that asked for one of its own size (signing in, paying): the page that opened it keeps talking with it. Its address is always shown.</summary>
sealed class PopWindow : AppWindow
{
    public WebPane Pane { get; } /// <summary>All that are open.</summary>
    internal static List<PopWindow> Open { get; } = new();
    public PopWindow(BrowserWindow home, Tab from, WebPane pane, int w, int h) : base(BrowserEngine.Info with { Key = "browser-popup" }, BrowserEngine.Prefs.Look)
    {
        Pane = pane; Width = Math.Clamp(w, 420, 1000); Height = Math.Clamp(h + 52, 360, 900); // (what the page asked for, within reason)
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent]; TitleText.FontSize = Skin.Fs(14); TitleText.FontWeight = FontWeight.SemiBold; Body.Children.Add(pane);
        void Show() { var (site, rest) = Names.Address(pane.Url); TitleText.Text = site.Length > 0 ? site : "about:blank"; SetSubtitle(pane.Url.StartsWith("https:", StringComparison.OrdinalIgnoreCase) ? Names.Clean(pane.Title, 100) : pane.Url.Length == 0 || pane.Url == "about:blank" ? null : "Not secure"); Title = Names.Clean(pane.Title, 100); }
        pane.Changed += Show; pane.Showing += _ => Show(); pane.CloseAsked += Close; Open.Add(this); void With(object? _, EventArgs e) => Close(); home.Closed += With; Closed += (_, _) => { home.Closed -= With; Open.Remove(this); pane.Close(); }; home.HookPop(this, from, pane, new Filler(this, Root, Root.Children.IndexOf(Menu)) { OnManage = () => { home.Activate(); return home.PasswordsSheet(); }, Say = x => Toast(x) }); // (it goes with the window it belongs to)
        AddAction("sf:arrow.up.forward.app", "Open in a tab", () => { var u = pane.Url; if (u.Length > 0 && u != "about:blank") home.NewTab(u, isPrivate: from.Private); Close(); }); Show();
    }
    internal SheetHost Asking => Sheets;
}
