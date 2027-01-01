using System.Text.Json;
using Arctolite.Core.Apps.Browser;
using Arctolite.Core.Settings;
using Arctolite.Services;
using Arctolite.Services.Browser;

namespace Arctolite.UI.Browser;

/// <summary>Questions: from pages (alert, confirm, prompt), sign-ins, permissions, other apps' addresses, and what a site may do.</summary>
public sealed partial class BrowserWindow
{
    // ───────── pages' own questions ─────────

    /// <summary>A question waits until its tab is in front; from the third on the page can be told to be quiet.</summary>
    void Ask(Tab t, WebAsk q) { if (t.Silenced && q.Kind != "login" || t.Asks.Count > 20) { q.No(); return; } t.Asks.Enqueue(q); if (t == _cur) _ = AnswerAsks(t); else Refresh(t); }
    bool _answering;
    async Task AnswerAsks(Tab t)
    {
        if (_answering) return; _answering = true;
        try
        {
            while (t == _cur && !_closing && t.Asks.TryDequeue(out var q))
            {
                if (t.Silenced && q.Kind != "login") { q.No(); continue; } if (q.Kind == "login") { await SignIn(q, t); continue; } t.Asked++; var site = Names.Site(t.Committed.Length > 0 ? t.Committed : q.Site); var text = q.Text.Length > 2000 ? q.Text[..2000] + "…" : q.Text; GlassCheckBox? hush = null; GlassTextBox? box = null;
                var yes = await Sheets.Show<bool?>(done =>
                {
                    var s = new StackPanel(); s.Children.Add(SheetHost.Header(q.Kind == "leave" ? "Leave this page?" : $"{site} says")); s.Children.Add(new ScrollViewer { MaxHeight = 280, Content = new SelectableTextBlock { Text = q.Kind == "leave" && text.Length == 0 ? "What you entered may not be saved." : text, TextWrapping = TextWrapping.Wrap, FontSize = Skin.Fs(14.5), Foreground = Skin.Text } });
                    if (q.Kind == "prompt") { box = new GlassTextBox("", q.Default.Length > 2000 ? q.Default[..2000] : q.Default) { Margin = new Thickness(0, 12, 0, 0) }; box.Box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; done(true); } }; box.Loaded += (_, _) => { box.Box.Focus(); box.Box.SelectAll(); }; s.Children.Add(box); }
                    if (t.Asked > 2) { hush = new GlassCheckBox("Don't let this page ask again", null, false) { Margin = new Thickness(-4, 10, 0, 0) }; s.Children.Add(hush); }
                    var ok = new GlassButton(null, q.Kind == "leave" ? "Leave" : "OK", accent: true); ok.Click += () => done(true); if (q.Kind == "alert") { s.Children.Add(SheetHost.Buttons(ok)); return s; } var no = new GlassButton(null, q.Kind == "leave" ? "Stay" : "Cancel"); no.Click += () => done(false); s.Children.Add(SheetHost.Buttons(no, ok)); return s;
                }, 460);
                if (hush?.IsChecked == true) t.Silenced = true; if (yes == true) q.Yes(box?.Text ?? ""); else q.No();
            }
        }
        finally { _answering = false; } if (_cur is { Asks.Count: > 0 } next && next != t) _ = AnswerAsks(next);
    }
    /// <summary>A site's own sign-in (HTTP). The name and password go to WebKit and nowhere else.</summary>
    async Task SignIn(WebAsk q, Tab t)
    {
        var plain = q.Site.StartsWith("http://", StringComparison.OrdinalIgnoreCase); GlassTextBox name = null!, word = null!; var ok = await Sheets.Show<bool?>(done => { var s = new StackPanel(); s.Children.Add(SheetHost.Header("Sign in to " + Names.Site(q.Site), int.TryParse(q.Default, out var n) && n > 0 ? "That name and password weren't right. Try again." : Names.Clean(q.Text, 120) is { Length: > 0 } r ? $"The site calls this “{r}”." : null)); if (plain) { var w = Ui.Text("This connection isn't encrypted: others on the way can read the password.", 13, Skin.Danger, wrap: true); w.Margin = new Thickness(0, 0, 0, 10); s.Children.Add(w); } name = new GlassTextBox("Name"); word = new GlassTextBox("Password") { Margin = new Thickness(0, 8, 0, 0) }; word.Box.PasswordChar = '•'; word.Box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; done(true); } }; name.Loaded += (_, _) => name.Box.Focus(); s.Children.Add(name); s.Children.Add(word); if (Prefs.PasswordsUsed && Filler.Origin(q.Site).Length > 0) { var saved = new GlassButton("sf:key", "Use a saved password") { Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Left }; int at = -1; saved.Click += () => _ = Fill(); s.Children.Add(saved); async Task Fill() { if (!await Vault.Open(again: true)) { saved.Text = Vault.Now == Vault.State.Broken ? "The passwords can't be read" : "macOS didn't open them. Try again"; return; } var l = Vault.For(Filler.Origin(q.Site)); if (l.Count == 0) { saved.Text = "None saved for this site"; saved.IsEnabled = false; return; } if (Prefs.TouchBeforeFilling && !await Unlock.Owner("fill in the password for " + Names.Site(q.Site))) return; at = (at + 1) % l.Count; name.Text = l[at].User; word.Text = l[at].Word; if (l.Count > 1) saved.Text = $"Another one ({at + 1} of {l.Count})"; } } var no = new GlassButton(null, "Cancel"); no.Click += () => done(false); var go = new GlassButton(null, "Sign in", accent: true); go.Click += () => done(true); s.Children.Add(SheetHost.Buttons(no, go)); return s; }, 440);
        if (ok == true) { if (!t.Private && Prefs.SavePasswords && word.Text.Length > 0 && Filler.Origin(q.Site) is { Length: > 0 } site) t.Sent = new() { Site = site, User = name.Text, Word = word.Text, Fresh = true }; q.Yes(name.Text + "\n" + word.Text); } else q.No(); word.Text = "";
    }
    internal void HookPop(PopWindow w, Tab from, WebPane p, Filler f)
    {
        p.Inside += m => { try { using var d = JsonDocument.Parse(m.Json); var r = d.RootElement; if (!m.FromUserScript && r.ValueKind == JsonValueKind.Object && r.TryGetProperty("t", out var v) && OnLogins(f, from, p, m, r, v.GetString())) return; } catch (Exception e) when (e is JsonException or InvalidOperationException) { } m.Reply(); }; p.Showing += u => { f.Close(); if (from.Sent is { Offered: false } s) _ = OfferSave(from, p, s); }; p.CloseAsked += () => { if (from.Sent is { Offered: false } s) _ = OfferSave(from, p, s); };
        p.Going += g => { if (!Uri.TryCreate(g.Url, UriKind.Absolute, out var u)) { g.Cancel = g.Main; return; } if (IsOther(u.Scheme)) { g.Cancel = true; if (g.Main) _ = OtherApp(from, g.Url); } else if (g.Main && u.Scheme is "data" or "javascript" or "file" or "ftp" || u.Scheme.StartsWith("arctolite", StringComparison.Ordinal)) g.Cancel = true; else if (S.BlockAds && AdBlocker.Covers(S.AllowAdsOn, u.Host)) g.NoRules = true; };
        int asked = 0; p.Dialog += async q => { if (w.Asking.IsOpen || ++asked > 12) { q.No(); return; } if (q.Kind == "prompt") { var r = await w.Asking.Prompt(Names.Site(p.Url) + " asks", Names.Clean(q.Text, 300), q.Default, "OK"); if (r is null) q.No(); else q.Yes(r); } else if (await w.Asking.Confirm(Names.Site(p.Url) + " says", q.Text.Length > 1000 ? q.Text[..1000] : q.Text)) q.Yes(); else q.No(); };
        p.NewWindow = (u, _) => { if (Allowed(u)) NewTab(u, isPrivate: from.Private); return false; }; p.Permission += q => _ = OnPermission(from, q); p.Download += d => _ = Downloads.Take(d, from.Private, p.Url, S.AskWhereToSave ? n => Pick.Save(w, "Save the download", n) : null); p.Shortcut = (k, m) => { if (k == Key.W && m == KeyModifiers.Meta) { w.Close(); return true; } return false; }; p.Failed += (_, words, _) => w.Toast(Names.Clean(words)); p.Zoom = S.DefaultZoom;
    }

    /// <summary>mailto:, tel:, zoom…: another app opens only after the user's yes, and never again and again.</summary>
    async Task OtherApp(Tab t, string url)
    {
        if (t.External || Sheets.IsOpen || t != _cur || url.Length > 8000) return; t.External = true; var scheme = url[..url.IndexOf(':')]; try { if (await Sheets.Confirm(scheme.Equals("mailto", StringComparison.OrdinalIgnoreCase) ? "Write an email?" : "Open another app?", $"{Names.Site(t.Committed.Length > 0 ? t.Committed : t.Url)} wants to open an app for “{Names.Clean(scheme, 30)}” addresses:\n{Names.Clean(url, 160)}", "Open")) OpenOther(url); } finally { t.External = false; } if (t.Committed.Length == 0 && t.Opener is not null && !t.Loading) CloseTab(t, false);
    }
    /// <summary>For the checks: what would have been opened.</summary>
    internal static Action<string>? OtherStandIn { get; set; }
    static void OpenOther(string url) { if (OtherStandIn is { } see) { see(url); return; } if (Mac.Quiet || !Uri.TryCreate(url, UriKind.Absolute, out var u)) return; var i = new System.Diagnostics.ProcessStartInfo("/usr/bin/open") { UseShellExecute = false }; i.ArgumentList.Add(u.AbsoluteUri); System.Diagnostics.Process.Start(i)?.Dispose(); }

    // ───────── permissions ─────────

    readonly SemaphoreSlim _permissionGate = new(1, 1); readonly HashSet<string> _once = new();
    /// <summary>What the user said before, or says now, about a site and a kind (camera, microphone, location).</summary>
    async Task<bool> MayUse(Tab t, string origin, string kind)
    {
        PermissionState Now() => _once.Contains(t.Id + kind + origin) ? PermissionState.Allow : SitePermissions.Decide(S.SitePermissions, origin, kind, t.Private); var state = Now(); if (state != PermissionState.Ask) return state == PermissionState.Allow; await _permissionGate.WaitAsync();
        try
        {
            state = Now(); if (state != PermissionState.Ask) return state == PermissionState.Allow; if (_closing || !_tabs.Contains(t)) return false; if (t != _cur) Activate(t); int? r = await Sheets.Show<int?>(done =>
            {
                var s = new StackPanel(); var i = Ui.Icon(PermissionIcon(kind), 30, Skin.AccentInk); i.HorizontalAlignment = HorizontalAlignment.Left; i.Margin = new Thickness(0, 0, 0, 10); s.Children.Add(i); s.Children.Add(SheetHost.Header(Names.Site(origin) + SitePermissions.Question(origin, kind) is var ask ? Names.Site(origin) + ask[ask.LastIndexOf(" wants", StringComparison.Ordinal)..] : "", t.Private ? "Private tab: the answer is forgotten when it closes." : "You can change this any time from the lock in the address bar.")); void Add(string icon, string text, int n, bool accent = false) { var b = new GlassButton(icon, text, accent) { MinHeight = 42, Margin = new Thickness(0, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Stretch }; b.Click += () => done(n); s.Children.Add(b); }
                if (!t.Private) Add(Glyph.Check, "Allow while visiting the site", 0, true); Add("sf:1.circle", t.Private ? "Allow" : "Allow this time", 1, t.Private); Add(Glyph.Close, "Never allow", 2); return s;
            }, 460);
            if (r is 1 || r is 0 && t.Private) _once.Add(t.Id + kind + origin); if (r is 0 or 2 && !t.Private) { SitePermissions.Set(S.SitePermissions, origin, kind, r == 0 ? PermissionState.Allow : PermissionState.Block); BrowserEngine.Save(); } return r is 0 or 1;
        }
        finally { _permissionGate.Release(); }
    }
    static string PermissionIcon(string kind) => kind switch { "camera" => "sf:video", "microphone" => "sf:mic", "location" => "sf:location", "notifications" => "sf:bell", _ => "sf:hand.raised" };
    async Task OnPermission(Tab t, WebAsk q) { var origin = SitePermissions.Origin(q.Site); bool ok = origin.Length > 0; foreach (var k in new[] { "camera", "microphone" }) if (ok && q.Text.Contains(k)) ok = await MayUse(t, origin, k); if (ok) q.Yes(); else q.No(); }
    async Task Where(Tab t, WebInside m)
    {
        var origin = SitePermissions.Origin(m.Site); if (!m.Main || origin.Length == 0 || !await MayUse(t, origin, "location")) { m.Reply("{\"code\":1}"); return; } var (lat, lon, acc, trouble) = await WebPane.WhereAmI(); if (trouble is not null) { m.Reply(trouble is "denied" or "off" ? "{\"code\":1}" : "{\"code\":2}"); if (trouble != "unknown") Toast(trouble == "off" ? "Location is off for this Mac." : "macOS doesn't let Arctolite Browser know where you are.", "Open settings", () => Mac.OpenUrl("x-apple.systempreferences:com.apple.preference.security?Privacy_LocationServices")); return; }
        m.Reply(FormattableString.Invariant($"{{\"lat\":{lat:R},\"lon\":{lon:R},\"acc\":{acc:R}}}"));
    }

    // ───────── the lock: this site ─────────

    async Task SiteInfo()
    {
        if (_cur is not { IsWeb: true } t) return; var origin = SitePermissions.Origin(t.Url); var key = BrowserSession.HostKey(t.Url); var host = t.Host; var cert = t.Pane?.Certificate; bool secure = t.Url.StartsWith("https:", StringComparison.OrdinalIgnoreCase) && t.Pane?.Secure != false && cert?.Accepted != true && t.Problem is null;
        var next = await Sheets.Show<Func<Task>?>(done =>
        {
            var root = new StackPanel(); root.Children.Add(SheetHost.Header(Names.Site(t.Url), Names.Host(host) != host || host.Contains("xn--") ? "Written out: " + host : null)); var conn = new DockPanel { Margin = new Thickness(0, 0, 0, 8) }; var ci = Ui.Icon(secure ? "sf:lock" : "sf:exclamationmark.triangle", 18, secure ? Skin.Text : Skin.Danger); ci.Width = 34; DockPanel.SetDock(ci, Dock.Left); conn.Children.Add(ci); var ct = new StackPanel(); ct.Children.Add(Ui.Text(secure ? "Connection is secure" : cert?.Accepted == true ? "Certificate not trusted" : "Not secure", 15, null, FontWeight.SemiBold));
            ct.Children.Add(Ui.Text(secure ? $"What you send to this site (passwords, card numbers) is private on the way there.{(cert is { Name.Length: > 0 } c ? $" Certificate for {Names.Clean(c.Name, 60)}{(c.Issuer.Length > 0 ? ", by " + Names.Clean(c.Issuer, 60) : "")}." : "")}" : "Don't type passwords or card details here: they can be read on the way.", 12.5, Skin.SubText, wrap: true)); conn.Children.Add(ct); root.Children.Add(conn); var list = new StackPanel { Margin = new Thickness(0, 0, 14, 0) };
            foreach (var k in new[] { "location", "camera", "microphone", "notifications" }) list.Children.Add(PermissionRow(origin, k, t.Private)); bool pop = MayPop(host); list.Children.Add(SwitchRow("Pop-ups", pop ? "The site may open windows by itself" : "Only when you click something", pop, on => { S.PopupsAllowedOn.Remove(key); if (on) S.PopupsAllowedOn.Add(key); BrowserEngine.Save(); if (t.Pane is { } p) p.MayOpenWindows = MayPop(host); }));
            list.Children.Add(SwitchRow("Sound", "", !S.MutedSites.Contains(key), on => { S.MutedSites.Remove(key); if (!on) S.MutedSites.Add(key); BrowserEngine.Save(); foreach (var w in Windows) foreach (var x in w._tabs) { w.Mute(x); w.Refresh(x); } })); if (t.Pane is not null) { var zr = new DockPanel { MinHeight = 44 }; var zi = Ui.Icon("sf:textformat.size", 16); zi.Width = 34; DockPanel.SetDock(zi, Dock.Left); zr.Children.Add(zi); var zt = Ui.Text(SiteZoom.Label(t.Pane.Zoom), 14); zt.MinWidth = 54; zt.TextAlignment = TextAlignment.Center; void Z(int by) { Zoom(by); zt.Text = SiteZoom.Label(t.Pane?.Zoom ?? 1); } var zp = Small(Glyph.Add, "Bigger", () => Z(1)); DockPanel.SetDock(zp, Dock.Right); zr.Children.Add(zp); DockPanel.SetDock(zt, Dock.Right); zr.Children.Add(zt); var zm = Small("sf:minus", "Smaller", () => Z(-1)); DockPanel.SetDock(zm, Dock.Right); zr.Children.Add(zm); zr.Children.Add(Ui.Text("Zoom", 15)); list.Children.Add(zr); }
            if (S.BlockAds) list.Children.Insert(0, SwitchRow("Block ads and trackers", "", !AdBlocker.Covers(S.AllowAdsOn, host), on => { AllowAds(host, !on); t.Pane?.Reload(); })); root.Children.Add(new ScrollViewer { Content = list, MaxHeight = Math.Max(200, Bounds.Height * 0.4) });
            var extra = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) }; void Add(string icon, string text, Func<Task> act) { var b = new GlassButton(icon, text, glyphSize: 13) { MinHeight = 38, Margin = new Thickness(0, 0, 8, 8) }; b.Click += () => done(act); extra.Children.Add(b); } if (t.Pane is { } q && Math.Abs(q.Zoom - S.DefaultZoom) > 0.005) Add(Glyph.Undo, "Reset zoom (" + SiteZoom.Label(q.Zoom) + ")", () => { Zoom(0); return Task.CompletedTask; }); if (t.Pane is not null) Add(Glyph.Delete, "Clear site data", () => ClearSite(t)); Add(Glyph.Settings, "Site settings", () => SiteSettingsSheet()); root.Children.Add(extra); var ok = new GlassButton(null, "Done", accent: true); ok.Click += () => done(null); root.Children.Add(SheetHost.Buttons(ok)); return root;
        }, 520); if (next is not null) await next();
    }
    static void AllowAds(string host, bool allow) { S.AllowAdsOn.RemoveAll(a => host.Equals(a, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + a, StringComparison.OrdinalIgnoreCase)); if (allow) S.AllowAdsOn.Add(host.StartsWith("www.", StringComparison.Ordinal) ? host[4..] : host); BrowserEngine.Save(); }
    Control PermissionRow(string origin, string kind, bool isPrivate)
    {
        var r = new DockPanel { Margin = new Thickness(0, 3) }; var i = Ui.Icon(PermissionIcon(kind), 16); i.Width = 34; DockPanel.SetDock(i, Dock.Left); r.Children.Add(i); var own = S.SitePermissions.FirstOrDefault(x => x.Kind == kind && x.Origin.Equals(origin, StringComparison.OrdinalIgnoreCase))?.State ?? PermissionState.Ask; var c = new ChoiceChips(["Ask", "Allow", "Block"], (int)own) { IsEnabled = !isPrivate }; AutomationProperties.SetName(c, SitePermissions.Name(kind)); c.SelectionChanged += n => { SitePermissions.Set(S.SitePermissions, origin, kind, (PermissionState)n); if (kind == "notifications") { foreach (var w in Windows) w._once.RemoveWhere(x => x.EndsWith(kind + origin, StringComparison.Ordinal)); NotesChanged(); } BrowserEngine.Save(); }; DockPanel.SetDock(c, Dock.Right); r.Children.Add(c); r.Children.Add(Ui.Text(SitePermissions.Name(kind), 15)); return r;
    }
    async Task ClearSite(Tab t) { var site = Names.Site(t.Url); if (t.Pane is not { } p || !await Sheets.Confirm($"Clear what {site} stored?", "You'll be signed out there, and its settings and offline data are gone.", "Clear", danger: true)) return; await p.ForgetSite(t.Host); p.Reload(true); Toast("Site data cleared"); }

    /// <summary>The defaults, and every site with rules of its own.</summary>
    async Task SiteSettingsSheet() => await Sheets.Show<bool?>(done =>
    {
        var root = new DockPanel(); var h = SheetHost.Header("Site settings", "What websites may do. A site's own rules go first."); DockPanel.SetDock(h, Dock.Top); root.Children.Add(h); var ok = new GlassButton(null, "Done", accent: true); ok.Click += () => done(true); var bs = SheetHost.Buttons(ok); DockPanel.SetDock(bs, Dock.Bottom); root.Children.Add(bs); var l = new StackPanel { Margin = new Thickness(0, 0, 16, 0) }; root.Children.Add(new ScrollViewer { Content = l }); void Fill()
        {
            l.Children.Clear(); l.Children.Add(SettingsCaption("For all sites")); foreach (var k in new[] { "location", "camera", "microphone", "notifications" }) { var kind = k; var state = S.SitePermissions.FirstOrDefault(x => x.Kind == k && x.Origin == "*")?.State ?? PermissionState.Ask; l.Children.Add(SwitchRow(SitePermissions.Name(k), state == PermissionState.Block ? "No site may ask" : "Sites may ask", state != PermissionState.Block, on => { SitePermissions.Set(S.SitePermissions, "*", kind, on ? PermissionState.Ask : PermissionState.Block); BrowserEngine.Save(); if (kind == "notifications") NotesChanged(); Fill(); })); } l.Children.Add(SwitchRow("Block pop-ups", "Windows that open without your click", S.BlockPopups, on => { S.BlockPopups = on; BrowserEngine.Save(); }));
            var rules = S.SitePermissions.Where(r => r.Origin != "*").ToList(); int n = rules.Count + S.PopupsAllowedOn.Count + S.AllowAdsOn.Count + S.MutedSites.Count + S.SiteZoom.Count; l.Children.Add(SettingsCaption(n == 0 ? "No site has rules of its own yet" : "Sites with rules of their own")); void Row_(string site, string what, Action gone) { var x = Small(Glyph.Close, $"Remove {what} for {site}", () => { gone(); BrowserEngine.Save(); Fill(); }); l.Children.Add(Line("https://" + site, site, what, () => { }, null, x)); }
            foreach (var r in rules) Row_(Names.Site(r.Origin), SitePermissions.Name(r.Kind) + (r.State == PermissionState.Allow ? ": allowed" : ": blocked"), () => { S.SitePermissions.Remove(r); if (r.Kind == "notifications") NotesChanged(); }); foreach (var x in S.PopupsAllowedOn.ToList()) Row_(x, "Pop-ups: allowed", () => S.PopupsAllowedOn.Remove(x)); foreach (var x in S.AllowAdsOn.ToList()) Row_(x, "Ads: allowed", () => S.AllowAdsOn.Remove(x)); foreach (var x in S.MutedSites.ToList()) Row_(x, "Sound: off", () => S.MutedSites.Remove(x)); foreach (var (x, z) in S.SiteZoom.ToList()) Row_(x, "Zoom: " + SiteZoom.Label(z), () => { S.SiteZoom.Remove(x); foreach (var y in Windows.SelectMany(w => w._tabs)) if (y.Pane is { } yp) yp.Zoom = SiteZoom.For(S.SiteZoom, y.Url, S.DefaultZoom); });
        } Fill(); return root;
    }, 560);
}
