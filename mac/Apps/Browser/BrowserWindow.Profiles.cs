using System.Text.Json;
using Arctolite.Core.Apps.Browser;
using Arctolite.Core.Settings;
using Arctolite.Services.Browser;

namespace Arctolite.UI.Browser;

/// <summary>Profiles, tabs that move between windows, finding a tab, and the reading list.</summary>
public sealed partial class BrowserWindow
{
    // ───────── profiles: other sign-ins, other history, other tabs ─────────

    string _profile = ""; internal string Profile => _profile; List<BrowserData.Entry> Past_ => BrowserData.Shared.HistoryOf(_profile);
    internal static readonly string[] Colours = ["#0A84FF", "#30B35A", "#FF7A00", "#E0457B", "#8E5CF7", "#00A3A3"]; static IBrush Colour(BrowserProfile p) => new SolidColorBrush(Color.TryParse(p.Colour, out var c) ? c : Color.Parse(Colours[0]));
    static BrowserProfile? Its(string id) => Prefs.Profiles.FirstOrDefault(p => p.Id == id); string ProfileName => Its(_profile)?.Name ?? "Personal";
    /// <summary>A further window of a profile; with its tabs from last time when it's the first one.</summary>
    internal BrowserWindow OpenProfile(string id, string? url = null)
    {
        if (url is null && Windows.LastOrDefault(w => w._profile == id) is { } there) { if (!MacApp.Headless) there.Activate(); return there; } var kept = Session.Now.Parked.Where(k => k.Profile == id).ToList(); Session.Now.Parked.RemoveAll(k => k.Profile == id);
        var w = new BrowserWindow(url is null ? [] : [url], id, kept); App_.Adopt(w); if (!MacApp.Headless) w.Position = new PixelPoint(Position.X + 40, Position.Y + 40); w.Show(); Session.Save(); return w;
    }
    void ProfileMenu(Control? at)
    {
        var l = new List<MenuItemSpec> { new(_profile.Length == 0 ? Glyph.Check : "sf:person.crop.circle", "Personal", () => OpenProfile("")) }; foreach (var p in Prefs.Profiles) l.Add(new(p.Id == _profile ? Glyph.Check : "sf:person.crop.circle", p.Name, () => OpenProfile(p.Id))); l.Add(new("-", "-", null)); l.Add(new("sf:macwindow.badge.plus", $"New window for {ProfileName}", () => NewWindow())); l.Add(new(Glyph.Add, "New profile…", () => _ = EditProfile(null))); if (Its(_profile) is { } me) { l.Add(new(Glyph.Edit, $"Edit “{me.Name}”…", () => _ = EditProfile(me))); l.Add(new(Glyph.Delete, $"Delete “{me.Name}”…", () => _ = DeleteProfile(me), Danger: true)); } ShowMenu(l, at, "Profiles");
    }
    async Task EditProfile(BrowserProfile? p)
    {
        if (p is null && !WebPane.StoresAvailable && !MacApp.Headless) { Toast("Profiles need macOS 14 or later."); return; } GlassTextBox name = null!; int colour = p is null ? (Prefs.Profiles.Count + 1) % Colours.Length : Math.Max(0, Array.IndexOf(Colours, p.Colour)); if (await Sheets.Show<bool?>(done =>
        {
            var s = new StackPanel(); s.Children.Add(SheetHost.Header(p is null ? "New profile" : "Edit profile", p is null ? "For work, or for somebody else: a window with sign-ins, history and tabs of its own. Bookmarks, passwords, extensions and settings are the same everywhere." : null)); name = new GlassTextBox("Name, such as Work", p?.Name ?? ""); name.Box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; done(true); } }; name.Loaded += (_, _) => name.Box.Focus(); s.Children.Add(name);
            var r = Row(); r.Margin = new Thickness(0, 12, 0, 0); void Fill() { r.Children.Clear(); for (int i = 0; i < Colours.Length; i++) { int n = i; var b = new GlassButton(i == colour ? Glyph.Check : "", null) { Width = 40, Height = 40, MinWidth = 40, Margin = new Thickness(0, 0, 8, 0), CornerRadius = new CornerRadius(20) }; b.SetRest(new SolidColorBrush(Color.Parse(Colours[i]))); b.SetForeground(Brushes.White); AutomationProperties.SetName(b, "Colour " + (i + 1)); b.Click += () => { colour = n; Fill(); }; r.Children.Add(b); } } Fill(); s.Children.Add(r); var no = new GlassButton(null, "Cancel"); no.Click += () => done(false); var ok = new GlassButton(null, p is null ? "Create" : "Save", accent: true); ok.Click += () => done(true); s.Children.Add(SheetHost.Buttons(no, ok)); return s;
        }, 480) != true) return; var n = Names.Clean(name.Text, 30); if (n.Length == 0) return; bool made = p is null; if (p is null) Prefs.Profiles.Add(p = new() { Id = Guid.NewGuid().ToString() }); p.Name = n; p.Colour = Colours[colour]; BrowserEngine.Save(); foreach (var w in Windows) w.FillBar(); if (made) OpenProfile(p.Id);
    }
    async Task DeleteProfile(BrowserProfile p)
    {
        if (!await Sheets.Confirm($"Delete “{p.Name}”?", "Its tabs, its history, and everything websites stored in it are deleted. Bookmarks and passwords stay.", "Delete", danger: true)) return; if (Windows.All(w => w._profile == p.Id)) OpenProfile(""); Prefs.Profiles.Remove(p); BrowserEngine.Save(); Session.Now.Parked.RemoveAll(k => k.Profile == p.Id); Session.Now.Closed.RemoveAll(k => k.Profile == p.Id); BrowserData.Shared.Others.Remove(p.Id); BrowserData.Shared.SaveSoon(); foreach (var w in Windows.Where(w => w._profile == p.Id).ToList()) { w._sure = true; w.Close(); } Session.Now.Parked.RemoveAll(k => k.Profile == p.Id); Session.Now.Closed.RemoveAll(k => k.Profile == p.Id); Session.Save(); if (Guid.TryParse(p.Id, out var g)) await WebPane.DropStore(g); foreach (var w in Windows) w.FillBar();
    }

    // ───────── a tab moves to another window, with its page as it is ─────────

    void MoveOut(Tab t, BrowserWindow? to = null)
    {
        if (!_tabs.Contains(t) || t.Special || to is null && _tabs.Count == 1) return; if (_editing) EndEdit(); if (t.Reader is not null) CloseReader(t); _filler.Close(); var pane = t.Pane; bool was = t == _cur; if (t == _left || t == _right) { Unpair(); if (!was) ShowPage(); } if (was) { var l = ShownTabs; int i = l.IndexOf(t); _cur = null; var next = l.Count > 1 ? l[i + 1 < l.Count ? i + 1 : i - 1] : _tabs.FirstOrDefault(x => x != t); if (next is not null) Activate(next); }
        _tabs.Remove(t); t.Opener = null; if (pane is { } p) { p.Unhook(); _pages.Children.Remove(p); } bool own = to is null; if (to is null) { to = new BrowserWindow([], _profile, empty: true); App_.Adopt(to); if (!MacApp.Headless) to.Position = new PixelPoint(Position.X + 50, Position.Y + 50); }
        t.Pinned = false; if (!own && t.Group != to._group && !t.Private) t.Group = to._group; if (t.Private) t.Group = ""; to._tabs.Add(t); if (pane is not null) to.Hook(t, pane, own: false); if (own) to.Show(); to.Activate(t); if (pane is { Loading: false }) t.Loading = false; if (_tabs.Count == 0) { _sure = true; Close(); } else { StripChanged(); if (_gridOpen) FillGrid(); PlanRest(); } to.StripChanged(); TellExtensions(); Session.Save(); if (!MacApp.Headless) to.Activate();
    }
    void ToggleSide() { Prefs.VerticalTabs = !Prefs.VerticalTabs; BrowserEngine.Save(); foreach (var w in Windows) w.StripChanged(); }
    internal static void Reveal(Tab t) { if (Windows.FirstOrDefault(w => w._tabs.Contains(t)) is not { } w) return; w.Activate(t); if (!MacApp.Headless) { if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal; w.Activate(); } }

    internal Task PageLink(Tab t, string url) { PageMenuChosen(t, "beside", new WebSpot(url, "", "", "", false)); return Task.CompletedTask; } internal bool CanRest(Tab t) => MayRest(t); internal void Renewed() => Renew(); internal void TabMenuOf(Tab t) => TabMenu(t, _strip.IsVisible ? _strip : _side); internal void SetPinned(string title) { if (_tabs.FirstOrDefault(t => t.Name == title) is { } t) SetPin(t, true); } internal void MoveTab(Tab t, BrowserWindow? to = null) => MoveOut(t, to); internal void ShowBars() => FillSaveBar(); internal Task RemoveProfile() => Its(_profile) is { } p ? DeleteProfile(p) : Task.CompletedTask; // (checks)

    // ───────── find a tab ─────────

    async Task FindTab()
    {
        if (Sheets.IsOpen) return; if (_editing) EndEdit(); var next = await Sheets.Show<Action?>(done =>
        {
            var root = new DockPanel { Height = Math.Clamp(Bounds.Height - 170, 260, 520) }; var h = SheetHost.Header("Find a tab"); DockPanel.SetDock(h, Dock.Top); root.Children.Add(h); var box = new GlassTextBox("Title or address"); DockPanel.SetDock(box, Dock.Top); root.Children.Add(box); var l = new StackPanel { Margin = new Thickness(0, 6, 14, 0) }; root.Children.Add(new ScrollViewer { Content = l, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }); var acts = new List<(Border Row, Action Do)>(); int at = 0; void Paint() { for (int i = 0; i < acts.Count; i++) acts[i].Row.Background = i == at ? Skin.Hover : Brushes.Transparent; if (at >= 0 && at < acts.Count) acts[at].Row.BringIntoView(); }
            void Fill()
            {
                l.Children.Clear(); acts.Clear(); at = 0; var q = box.Text.Trim(); bool Has(string a, string u) => q.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(w => a.Contains(w, StringComparison.OrdinalIgnoreCase) || u.Contains(w, StringComparison.OrdinalIgnoreCase)); var open = Windows.SelectMany(w => w._tabs.Select(t => (w, t))).Where(x => x.w == this || x.w._profile == _profile && !x.t.Private).Where(x => Has(x.t.Name, x.t.Url)).OrderByDescending(x => x.t == _cur ? DateTime.MinValue : x.t.LastUsed).Take(80).ToList();
                void Add(string url, string title, string sub, Control? right, Action go) { var r = Line(url, title, sub, () => done(go), null, right); acts.Add((r, go)); l.Children.Add(r); } foreach (var (w, t) in open) { var where = t.Private ? "Private" : w != this ? "Other window" : t.Group; Control? right = null; if (t.Playing) { right = Ui.Icon("sf:speaker.wave.2", 14, Skin.SubText); right.Margin = new Thickness(8, 0); } Add(t.Url, t.Name, (t.Url.Length > 0 ? Names.Site(t.Url) : "Start page") + (where.Length > 0 ? "  ·  " + where : ""), right, () => Reveal(t)); }
                var shut = Session.Now.Closed.Where(k => k.Profile == _profile && Has(k.Title, k.Url)).Take(12).ToList(); if (shut.Count > 0) { l.Children.Add(SettingsCaption("Closed lately")); foreach (var k in shut) Add(k.Url, Names.Clean(k.Title, 100) is { Length: > 0 } n ? n : Names.Site(k.Url), Names.Site(k.Url), null, () => Reopen(k)); } foreach (var mac in SyncFile.Now.Macs.Where(m => m.Key != Prefs.SyncId).OrderByDescending(m => m.Value.When)) { var far = mac.Value.Tabs.Where(t => Allowed(t.Url) && Has(t.Title, t.Url)).Take(q.Length > 0 ? 40 : 12).ToList(); if (far.Count == 0) continue; l.Children.Add(SettingsCaption("On " + Names.Clean(mac.Value.Name, 40))); foreach (var t in far) Add(t.Url, Names.Clean(t.Title, 100) is { Length: > 0 } n ? n : Names.Site(t.Url), Names.Site(t.Url), null, () => Open(t.Url, true)); } if (acts.Count == 0) { var n = Ui.Text("No tab matches.", 14, Skin.SubText); n.Margin = new Thickness(8, 16); l.Children.Add(n); } Paint();
            }
            box.Box.TextChanged += (_, _) => Fill(); box.Box.AddHandler(KeyDownEvent, (_, e) => { if (e.Key is Key.Down or Key.Up && acts.Count > 0) { e.Handled = true; at = (at + (e.Key == Key.Down ? 1 : acts.Count - 1)) % acts.Count; Paint(); } else if (e.Key == Key.Enter && at < acts.Count) { e.Handled = true; done(acts[at].Do); } }, RoutingStrategies.Tunnel); box.Loaded += (_, _) => box.Box.Focus(); Fill(); return root;
        }, 600); next?.Invoke();
    }

    // ───────── reading list ─────────

    static List<LaterPage> Later_ => LaterList.Now.Pages;
    /// <summary>Remembers a page for later. From an open tab the article's text is kept too, for reading without internet; a link is only remembered (nothing is loaded).</summary>
    async Task ReadLater(string url, string title, Tab? open = null)
    {
        if (!Allowed(url)) return; if (Later_.FirstOrDefault(p => p.Url == url) is { } have) { have.Read = false; Later_.Remove(have); Later_.Insert(0, have); LaterList.Save(); Toast("It's in the reading list already."); return; } var l = new LaterPage { Url = url, Title = Names.Clean(title, 300) }; Later_.Insert(0, l); if (Later_.Count > 1000) foreach (var old in Later_.Skip(1000).ToList()) LaterList.Remove(old); LaterList.Save(); Toast("Added to the reading list", "Show", () => LibrarySheet(2));
        if (open is { Pane: { } p, Private: false } && open.Committed == url && JsonSerializer.Deserialize<string?>(await p.Run("document.documentElement ? document.documentElement.outerHTML.slice(0, 6000000) : ''", inside: true)) is { Length: > 0 } html && open.Committed == url) { var ok = await Task.Run(() => { try { return ReaderView.Extract(html, url) is { } a && LaterList.Keep(l, a); } catch (Exception e) when (e is InvalidOperationException or ArgumentException) { return false; } }); if (ok) LaterList.Save(); }
    }
    internal void OpenLater(LaterPage p, bool tab = false) { if (!p.Read) { p.Read = true; LaterList.Save(); } Open(p.Url, tab); }
    /// <summary>The kept text, in reader view.</summary>
    async Task ReadCopy(LaterPage p) { if (await Task.Run(() => LaterList.Copy(p)) is not { } a) { Toast("The kept copy is gone."); return; } p.Read = true; LaterList.Save(); var t = _cur is { Problem: not null } c && c.Url == p.Url ? c : NewTab(); t.Problem = null; t.Special = true; t.Url = p.Url; t.Title = p.Title; t.Article = a; t.Again = () => { t.Article = a; ShowReader(t); }; ShowReader(t); ShowPage(); Refresh(t); }
}
