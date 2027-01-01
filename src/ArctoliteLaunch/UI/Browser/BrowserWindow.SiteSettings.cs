using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Arctolite.Core.Apps.Browser;
using Arctolite.Core.Settings;
using Arctolite.Services;
using Arctolite.Services.Browser;
using Microsoft.Web.WebView2.Core;

namespace Arctolite.UI.Browser;

/// <summary>
/// Site permissions and privacy, Chrome's way: an Arctolite prompt when a site asks for the camera, microphone,
/// location, notifications, clipboard, MIDI… (allow while visiting, allow this time, never allow), the site button
/// in the address bar (connection, permissions, pop-ups, ads, cookies, zoom, clear site data), Site settings (defaults
/// per kind and every exception) and Clear browsing data with time ranges.
/// </summary>
public sealed partial class BrowserWindow
{
    readonly SemaphoreSlim _permissionGate = new(1, 1);

    // ───────── permission requests ─────────

    /// <param name="t">The tab (null for a pop-up window).</param>
    async void OnPermissionRequested(Tab? t, CoreWebView2PermissionRequestedEventArgs e)
    {
        CoreWebView2Deferral? deferral = null;
        try
        {
            var kind = SitePermissions.FromEngine(e.PermissionKind.ToString());
            var origin = SitePermissions.Origin(e.Uri);
            if (kind is null || origin.Length == 0) return; // the engine's own default
            bool isPrivate = t?.Private == true;
            try { e.SavesInProfile = false; } catch { } // Arctolite remembers (so Site settings can show and change it)
            var state = SitePermissions.Decide(_s.SitePermissions, origin, kind, isPrivate, MicrophoneGate.Enabled);
            if (state != PermissionState.Ask) { e.State = state == PermissionState.Allow ? CoreWebView2PermissionState.Allow : CoreWebView2PermissionState.Deny; return; }
            deferral = e.GetDeferral();
            await _permissionGate.WaitAsync();
            try
            {
                // Asked again while waiting (camera and mic together): the answer may be in by now.
                state = SitePermissions.Decide(_s.SitePermissions, origin, kind, isPrivate, MicrophoneGate.Enabled);
                if (state == PermissionState.Ask)
                {
                    if (t is not null && t != _cur && _tabs.Contains(t)) Activate(t);
                    var (answer, remember) = await AskPermission(origin, kind, isPrivate);
                    state = answer;
                    if (remember && !isPrivate) { SitePermissions.Set(_s.SitePermissions, origin, kind, answer); _saveQuietly(); }
                }
            }
            finally { _permissionGate.Release(); }
            e.State = state == PermissionState.Allow ? CoreWebView2PermissionState.Allow : CoreWebView2PermissionState.Deny;
        }
        catch (Exception ex) { Log.Info("Permission request: " + ex.Message); }
        finally { deferral?.Complete(); }
    }

    /// <summary>The prompt: Allow while visiting (remembered), Allow this time, Never allow (remembered). Dismissed: no, this time.</summary>
    async Task<(PermissionState state, bool remember)> AskPermission(string origin, string kind, bool isPrivate)
    {
        var r = await Sheet<int?>(() => Sheets.Show<int?>(done =>
        {
            var root = new StackPanel();
            var icon = new TextBlock { Text = SitePermissions.GlyphOf(kind), FontFamily = Theme.IconFont, FontSize = 30, Foreground = Theme.AccentBrush, Margin = new Thickness(0, 0, 0, 10) };
            root.Children.Add(icon);
            root.Children.Add(SheetHost.Header(SitePermissions.Question(origin, kind), isPrivate ? "Private tab: the answer is forgotten when you leave." : "You can change this any time from the lock in the address bar."));
            var allow = new GlassButton(Glyph.Check, isPrivate ? "Allow" : "Allow while visiting the site", accent: true) { MinHeight = 48, Margin = new Thickness(0, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Stretch };
            allow.Click += () => done(0);
            var once = new GlassButton(null, "Allow this time") { MinHeight = 48, Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Stretch };
            once.Click += () => done(1);
            var never = new GlassButton(Glyph.Close, "Never allow") { MinHeight = 48, Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Stretch };
            never.Click += () => done(2);
            root.Children.Add(allow);
            if (!isPrivate) root.Children.Add(once);
            root.Children.Add(never);
            return root;
        }, 460));
        return r switch
        {
            0 => (PermissionState.Allow, !isPrivate),
            1 => (PermissionState.Allow, false),
            2 => (PermissionState.Block, true),
            _ => (PermissionState.Block, false),
        };
    }

    // ───────── the site button: what this site may do ─────────

    async Task SiteInfo()
    {
        var t = _cur;
        if (t is null || !t.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return;
        var origin = SitePermissions.Origin(t.Url);
        var host = BrowserSession.HostKey(t.Url);
        bool secure = t.Url.StartsWith("https:", StringComparison.OrdinalIgnoreCase);
        int cookies = -1;
        if (t.Core is { } core)
        {
            try { cookies = (await core.CookieManager.GetCookiesAsync(t.Url)).Count; } catch { }
        }
        var action = await Sheet<Func<Task>?>(() => Sheets.Show<Func<Task>?>(done =>
        {
            var root = new StackPanel();
            root.Children.Add(SheetHost.Header(host.Length > 0 ? host : origin));
            var conn = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var ci = new TextBlock { Text = secure ? Glyph.Lock : "", FontFamily = Theme.IconFont, FontSize = 18, Width = 34, VerticalAlignment = VerticalAlignment.Center, Foreground = secure ? Theme.Text : Brushes.OrangeRed };
            conn.Children.Add(ci);
            var ct = new StackPanel();
            ct.Children.Add(Ui.Text(secure ? "Connection is secure" : "Not secure", 15, null, FontWeights.SemiBold));
            ct.Children.Add(Ui.Text(secure ? "What you send to this site (passwords, card numbers) is private on the way there." : "Don't type passwords or card details here: they can be read on the way.", 12.5, Theme.SubText, wrap: true));
            conn.Children.Add(ct);
            root.Children.Add(conn);

            var list = new StackPanel();
            // This site's permissions: the ones it has a rule for, then the common ones.
            var shown = SitePermissions.ForSite(_s.SitePermissions, origin).Select(r => r.Kind).ToList();
            foreach (var k in new[] { "location", "camera", "microphone", "notifications" }) if (!shown.Contains(k)) shown.Add(k);
            foreach (var kind in shown) list.Children.Add(PermissionRow(origin, kind, t.Private));
            // Pop-ups and ads.
            list.Children.Add(SwitchRow("", "Pop-ups and redirects", _s.PopupsAllowedOn.Contains(host) || !_s.BlockPopups ? "Allowed" : "Blocked", _s.PopupsAllowedOn.Contains(host) || !_s.BlockPopups, on =>
            {
                _s.PopupsAllowedOn.Remove(host);
                if (on) _s.PopupsAllowedOn.Add(host);
                _saveQuietly();
                // The pop-up that was just blocked here opens now.
                if (on && _blockedPopup is { } bp && bp.host == host) { _blockedPopup = null; Dispatcher.BeginInvoke(() => NewTab(bp.url)); }
            }, enabled: _s.BlockPopups && host.Length > 0));
            if (_s.BlockAds && t.Host.Length > 0)
            {
                var tHost = t.Host;
                list.Children.Add(SwitchRow(Glyph.Shield, "Block ads and trackers", Allowed(tHost) ? "Off on this site" : "On", !Allowed(tHost), on =>
                {
                    if (on) _s.AllowAdsOn.RemoveAll(a => tHost.EndsWith(a, StringComparison.OrdinalIgnoreCase));
                    else _s.AllowAdsOn.Add(tHost.StartsWith("www.") ? tHost[4..] : tHost);
                    _saveQuietly();
                    try { t.Core?.Reload(); } catch { }
                }));
            }
            root.Children.Add(new ScrollViewer { Content = list, MaxHeight = Math.Max(220, ActualHeight * 0.45), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly });

            var extra = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            if (Math.Abs(t.View.ZoomFactor - _s.DefaultZoom) > 0.005 && !t.Sleeping)
            {
                var z = new GlassButton(Glyph.Undo, "Reset zoom (" + SiteZoom.Label(t.View.ZoomFactor) + ")", glyphSize: 13) { MinHeight = 44, Margin = new Thickness(0, 0, 8, 8) };
                z.Click += () => done(() => { Zoom(0); return Task.CompletedTask; });
                extra.Children.Add(z);
            }
            var clear = new GlassButton(Glyph.Delete, cookies >= 0 ? $"Clear site data ({cookies} cookie{(cookies == 1 ? "" : "s")})" : "Clear site data", glyphSize: 13) { MinHeight = 44, Margin = new Thickness(0, 0, 8, 8) };
            clear.Click += () => done(() => ClearSiteData(t, origin));
            extra.Children.Add(clear);
            var all = new GlassButton(Glyph.Settings, "Site settings", glyphSize: 13) { MinHeight = 44, Margin = new Thickness(0, 0, 8, 8) };
            all.Click += () => done(() => SiteSettingsSheet(origin));
            extra.Children.Add(all);
            root.Children.Add(extra);
            var ok = new GlassButton(null, "Done", accent: true);
            ok.Click += () => done(null);
            root.Children.Add(SheetHost.Buttons(ok));
            return root;
        }, 520));
        if (action is not null) await action();
    }

    /// <summary>One permission: Ask / Allow / Block chips, saved at once.</summary>
    FrameworkElement PermissionRow(string origin, string kind, bool isPrivate)
    {
        var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
        var icon = new TextBlock { Text = SitePermissions.GlyphOf(kind), FontFamily = Theme.IconFont, FontSize = 16, Width = 34, VerticalAlignment = VerticalAlignment.Center, Foreground = Theme.Text };
        DockPanel.SetDock(icon, Dock.Left);
        row.Children.Add(icon);
        var own = _s.SitePermissions.FirstOrDefault(r => r.Kind == kind && string.Equals(r.Origin, origin, StringComparison.OrdinalIgnoreCase))?.State ?? PermissionState.Ask;
        var chips = new ChoiceChips(new[] { "Ask", "Allow", "Block" }, (int)own) { IsEnabled = !isPrivate };
        chips.SelectionChanged += i => { SitePermissions.Set(_s.SitePermissions, origin, kind, (PermissionState)i); _saveQuietly(); };
        DockPanel.SetDock(chips, Dock.Right);
        row.Children.Add(chips);
        var name = Ui.Text(SitePermissions.Name(kind), 15);
        name.VerticalAlignment = VerticalAlignment.Center;
        if (kind == "microphone" && !MicrophoneGate.Enabled) name.Text += " (off in Arctolite Settings)";
        row.Children.Add(name);
        return row;
    }

    static FrameworkElement SwitchRow(string glyph, string text, string sub, bool on, Action<bool> set, bool enabled = true)
    {
        var row = new DockPanel { Margin = new Thickness(0, 6, 0, 6), IsEnabled = enabled, Opacity = enabled ? 1 : 0.6 };
        var icon = new TextBlock { Text = glyph, FontFamily = Theme.IconFont, FontSize = 16, Width = 34, VerticalAlignment = VerticalAlignment.Center, Foreground = Theme.Text };
        DockPanel.SetDock(icon, Dock.Left);
        row.Children.Add(icon);
        var sw = new ToggleSwitch(on);
        AutomationProperties.SetName(sw, text);
        sw.Toggled += set;
        DockPanel.SetDock(sw, Dock.Right);
        row.Children.Add(sw);
        var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        sp.Children.Add(Ui.Text(text, 15));
        sp.Children.Add(Ui.Text(sub, 12, Theme.SubText));
        row.Children.Add(sp);
        return row;
    }

    /// <summary>This site's cookies and storage (Chrome's "Delete data"): everything the engine keeps for the origin.</summary>
    async Task ClearSiteData(Tab t, string origin)
    {
        if (!await Sheet(() => Sheets.Confirm("Clear this site's data?", "Its cookies, storage and cache are deleted. You'll be signed out of it.", "Clear", danger: true))) return;
        if (t.Core is not { } core) return;
        try
        {
            await core.CallDevToolsProtocolMethodAsync("Storage.clearDataForOrigin", JsonSerializer.Serialize(new { origin, storageTypes = "all" }));
            var host = new Uri(origin).Host;
            foreach (var c in await core.CookieManager.GetCookiesAsync(t.Url)) core.CookieManager.DeleteCookie(c);
            // Cookies of the parent domain (".example.com") too.
            var bare = host.StartsWith("www.") ? host[4..] : host;
            foreach (var c in await core.CookieManager.GetCookiesAsync("https://" + bare)) if (bare.EndsWith(c.Domain.TrimStart('.'), StringComparison.OrdinalIgnoreCase)) core.CookieManager.DeleteCookie(c);
            Toast("Site data cleared");
            core.Reload();
        }
        catch (Exception ex) { Toast("Couldn't clear everything: " + ex.Message); }
    }

    // ───────── Site settings ─────────

    /// <summary>Defaults per kind and every site's exceptions (Settings › Browser › Site settings); with an origin, that site first.</summary>
    async Task SiteSettingsSheet(string? origin)
    {
        await Sheet<bool?>(() => Sheets.Show<bool?>(done =>
        {
            var root = new StackPanel();
            root.Children.Add(SheetHost.Header("Site settings", "What sites may use. “Ask” means a site asks first; sites you've answered are listed under each."));
            var body = new StackPanel();
            void Fill()
            {
                body.Children.Clear();
                if (origin is not null)
                {
                    var h = Ui.Text(new Uri(origin).Host, 16, null, FontWeights.SemiBold);
                    h.Margin = new Thickness(0, 4, 0, 4);
                    body.Children.Add(h);
                    foreach (var (kind, _, _) in SitePermissions.Kinds) body.Children.Add(PermissionRow(origin, kind, false));
                    var line = new Border { Height = 1, Background = Theme.GlassStroke, Margin = new Thickness(0, 12, 0, 8) };
                    body.Children.Add(line);
                }
                foreach (var (kind, name, glyph) in SitePermissions.Kinds)
                {
                    var head = new DockPanel { Margin = new Thickness(0, 10, 0, 2) };
                    var icon = new TextBlock { Text = glyph, FontFamily = Theme.IconFont, FontSize = 16, Width = 34, VerticalAlignment = VerticalAlignment.Center, Foreground = Theme.Text };
                    DockPanel.SetDock(icon, Dock.Left);
                    head.Children.Add(icon);
                    var def = _s.SitePermissions.FirstOrDefault(r => r.Origin == "*" && r.Kind == kind)?.State ?? SitePermissions.BuiltInDefault(kind);
                    var chips = new ChoiceChips(new[] { "Ask", "Allow", "Block" }, (int)def);
                    var k = kind;
                    chips.SelectionChanged += i => { SitePermissions.Set(_s.SitePermissions, "*", k, (PermissionState)i); _saveQuietly(); };
                    DockPanel.SetDock(chips, Dock.Right);
                    head.Children.Add(chips);
                    var label = Ui.Text(name, 15, null, FontWeights.SemiBold);
                    label.VerticalAlignment = VerticalAlignment.Center;
                    head.Children.Add(label);
                    body.Children.Add(head);
                    foreach (var r in _s.SitePermissions.Where(r => r.Kind == kind && r.Origin != "*").OrderBy(r => r.Origin).ToList())
                    {
                        var row = new DockPanel { Margin = new Thickness(34, 0, 0, 0) };
                        var del = new GlassButton(Glyph.Close, null, circle: true, glyphSize: 11) { Width = 40, Height = 40, MinWidth = 40, MinHeight = 40 };
                        AutomationProperties.SetName(del, "Forget " + r.Origin);
                        var rule = r;
                        del.Click += () => { _s.SitePermissions.Remove(rule); _saveQuietly(); Fill(); };
                        DockPanel.SetDock(del, Dock.Right);
                        row.Children.Add(del);
                        var txt = Ui.Text($"{new Uri(r.Origin).Host} — {(r.State == PermissionState.Allow ? "allowed" : "blocked")}", 13.5, Theme.SubText);
                        txt.VerticalAlignment = VerticalAlignment.Center;
                        row.Children.Add(txt);
                        body.Children.Add(row);
                    }
                }
                // Pop-ups.
                var ph = Ui.Text("Pop-ups allowed on", 15, null, FontWeights.SemiBold);
                ph.Margin = new Thickness(0, 14, 0, 2);
                body.Children.Add(ph);
                if (_s.PopupsAllowedOn.Count == 0) body.Children.Add(Ui.Text(_s.BlockPopups ? "No sites. Pop-ups no tap asked for are blocked." : "Every site (pop-up blocking is off).", 13, Theme.SubText));
                foreach (var host in _s.PopupsAllowedOn.ToList())
                {
                    var row = new DockPanel { Margin = new Thickness(34, 0, 0, 0) };
                    var del = new GlassButton(Glyph.Close, null, circle: true, glyphSize: 11) { Width = 40, Height = 40, MinWidth = 40, MinHeight = 40 };
                    var hh = host;
                    del.Click += () => { _s.PopupsAllowedOn.Remove(hh); _saveQuietly(); Fill(); };
                    DockPanel.SetDock(del, Dock.Right);
                    row.Children.Add(del);
                    var txt = Ui.Text(host, 13.5, Theme.SubText);
                    txt.VerticalAlignment = VerticalAlignment.Center;
                    row.Children.Add(txt);
                    body.Children.Add(row);
                }
            }
            Fill();
            root.Children.Add(new ScrollViewer { Content = body, MaxHeight = Math.Max(280, ActualHeight * 0.6), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly });
            var reset = new GlassButton(Glyph.Undo, "Reset all", danger: true);
            reset.Click += () => { _s.SitePermissions.Clear(); _s.PopupsAllowedOn.Clear(); _saveQuietly(); Fill(); Toast("Site settings reset"); };
            var ok = new GlassButton(null, "Done", accent: true);
            ok.Click += () => done(true);
            root.Children.Add(SheetHost.Buttons(reset, ok));
            return root;
        }, 640));
    }

    // ───────── Clear browsing data ─────────

    /// <summary>Chrome's dialog: a time range and what to clear (Ctrl+Shift+Del). Choices are remembered.</summary>
    async Task ClearDataDialog()
    {
        var go = await Sheet<bool?>(() => Sheets.Show<bool?>(done =>
        {
            var root = new StackPanel();
            root.Children.Add(SheetHost.Header("Clear browsing data", "From this PC's Arctolite Browser. Bookmarks, extensions and user scripts stay."));
            var rl = Ui.Text("Time range", 14, Theme.SubText, FontWeights.SemiBold);
            rl.Margin = new Thickness(0, 4, 0, 6);
            root.Children.Add(rl);
            var ranges = Enum.GetValues<ClearRange>();
            var range = new ChoiceChips(ranges.Select(BrowsingHistory.RangeName).ToArray(), Array.IndexOf(ranges, _s.ClearRange));
            var count = Ui.Text("", 12.5, Theme.SubText);
            void Count() { var n = BrowsingHistory.CountIn(BrowserData.Shared.History, h => h.When, _s.ClearRange, DateTime.Now); count.Text = $"{n:N0} history entr{(n == 1 ? "y" : "ies")} in this range"; }
            range.SelectionChanged += i => { _s.ClearRange = ranges[i]; Count(); };
            root.Children.Add(range);
            count.Margin = new Thickness(0, 4, 0, 6);
            root.Children.Add(count);
            Count();
            var kinds = new (ClearKinds kind, string name, string sub)[]
            {
                (ClearKinds.History, "Browsing history", "Pages you visited, and their suggestions in the address bar"),
                (ClearKinds.Cookies, "Cookies", "Signs you out of most sites"),
                (ClearKinds.SiteData, "Site data", "Storage sites keep on this PC (offline data, service workers)"),
                (ClearKinds.Cache, "Cached images and files", "Some sites load more slowly next time"),
                (ClearKinds.DownloadsList, "Download history", "The list in Downloads; the files themselves stay"),
                (ClearKinds.Autofill, "Autofill form data", "Names, addresses and other things typed into forms"),
                (ClearKinds.Passwords, "Saved passwords", "Passwords the browser saved itself (not Bitwarden's or iCloud's)"),
                (ClearKinds.SitePermissions, "Site settings", "Camera, location and other answers, pop-up exceptions and zoom levels (all time)"),
            };
            foreach (var (kind, name, sub) in kinds)
            {
                var k = kind;
                root.Children.Add(SwitchRow(kind switch { ClearKinds.History => Glyph.History, ClearKinds.Cookies => "", ClearKinds.Cache => Glyph.Picture, ClearKinds.DownloadsList => Glyph.Download, ClearKinds.Passwords => Glyph.Lock, ClearKinds.SitePermissions => Glyph.Shield, _ => Glyph.Document },
                    name, sub, _s.ClearKinds.HasFlag(kind), on => { if (on) _s.ClearKinds |= k; else _s.ClearKinds &= ~k; }));
            }
            var cancel = new GlassButton(null, "Cancel");
            cancel.Click += () => done(false);
            var clear = new GlassButton(Glyph.Delete, "Clear data", danger: true);
            clear.Click += () => done(true);
            root.Children.Add(SheetHost.Buttons(cancel, clear));
            return root;
        }, 560));
        _saveQuietly();
        if (go != true) return;
        var what = _s.ClearKinds;
        if (what == ClearKinds.None) { Toast("Nothing was chosen."); return; }
        try
        {
            var now = DateTime.Now;
            var since = BrowsingHistory.Since(_s.ClearRange, now);
            CoreWebView2BrowsingDataKinds engine = 0;
            if (what.HasFlag(ClearKinds.History)) engine |= CoreWebView2BrowsingDataKinds.BrowsingHistory;
            if (what.HasFlag(ClearKinds.Cookies)) engine |= CoreWebView2BrowsingDataKinds.Cookies;
            if (what.HasFlag(ClearKinds.SiteData)) engine |= CoreWebView2BrowsingDataKinds.AllDomStorage;
            if (what.HasFlag(ClearKinds.Cache)) engine |= CoreWebView2BrowsingDataKinds.DiskCache;
            if (what.HasFlag(ClearKinds.DownloadsList)) engine |= CoreWebView2BrowsingDataKinds.DownloadHistory;
            if (what.HasFlag(ClearKinds.Autofill)) engine |= CoreWebView2BrowsingDataKinds.GeneralAutofill;
            if (what.HasFlag(ClearKinds.Passwords)) engine |= CoreWebView2BrowsingDataKinds.PasswordAutosave;
            if (engine != 0)
            {
                if (await AnyNormalCore() is not { } core) { Toast("The browser engine isn't ready. Open a page, then try again."); return; }
                if (_s.ClearRange == ClearRange.AllTime) await core.Profile.ClearBrowsingDataAsync(engine);
                else await core.Profile.ClearBrowsingDataAsync(engine, since, now.AddMinutes(1));
            }
            if (what.HasFlag(ClearKinds.History))
            {
                BrowsingHistory.RemoveIn(BrowserData.Shared.History, h => h.When, _s.ClearRange, now);
                if (_s.ClearRange == ClearRange.AllTime) _s.RecentlyClosed.Clear();
                BrowserData.Shared.SaveSoon();
                _omniCache = null;
            }
            if (what.HasFlag(ClearKinds.DownloadsList)) Downloads.ClearFinished();
            if (what.HasFlag(ClearKinds.SitePermissions)) { _s.SitePermissions.Clear(); _s.PopupsAllowedOn.Clear(); _s.SiteZoom.Clear(); }
            _saveQuietly();
            Toast("Browsing data cleared (" + BrowsingHistory.RangeName(_s.ClearRange).ToLowerInvariant() + ")");
        }
        catch (Exception ex) { Log.Warn("Clear browsing data: " + ex.Message); Toast("Couldn't clear everything: " + ex.Message); }
    }
}
