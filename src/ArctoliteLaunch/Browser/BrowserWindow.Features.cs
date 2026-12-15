using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Arctolite.Core.Apps.Browser;
using Arctolite.Core.Settings;
using Arctolite.Services;
using Arctolite.Services.Browser;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Arctolite.UI.Browser;

/// <summary>
/// 3.20 page features, Chrome/Firefox parity: keyboard shortcuts (reload, hard reload, stop, zoom, print, save, view
/// source, developer tools…), zoom remembered per site, more windows (Ctrl+N) and pop-up handling (sized pop-ups in a
/// small window, unrequested ones blocked), start-up choices with crash recovery, autofill and password-saving
/// switches, and the settings for all of it. Hooked into the window with one-line calls so the main file stays put.
/// </summary>
public sealed partial class BrowserWindow
{
    /// <summary>Another window (Ctrl+N): its tabs aren't the ones restored next time (unless it's the last one left).</summary>
    bool _secondaryWindow;
    bool _featuresBuilt, _applyingZoom;
    GlassButton? _siteBtn, _zoomBtn;

    // ───────── hooks ─────────

    /// <summary>End of the constructor: the extra bar buttons, the bookmarks bar, the address bar's keys, the session flag.</summary>
    void BuildFeatures()
    {
        try
        {
            BrowserLibrary.Normalize();
            // The site button (lock / not secure) at the start of the address pill, a zoom button at its end.
            _siteBtn = Round(Glyph.Lock, "Site information", () => _ = SiteInfo(), 40);
            _zoomBtn = Round("", "Zoom", () => _ = ZoomMenu(), 40);
            _zoomBtn.Visibility = Visibility.Collapsed;
            if (_aa.Parent is DockPanel pillRow)
            {
                DockPanel.SetDock(_siteBtn, Dock.Left);
                pillRow.Children.Insert(pillRow.Children.IndexOf(_aa) + 1, _siteBtn);
                DockPanel.SetDock(_zoomBtn, Dock.Right);
                pillRow.Children.Insert(pillRow.Children.IndexOf(_reload) + 1, _zoomBtn);
            }
            // The star asks which folder (Chrome's bookmark bubble) instead of just toggling.
            _star.Click -= ToggleFavorite;
            _star.Click += () => _ = EditBookmark(addIfMissing: true);
            BuildBookmarksBar();
            HookOmnibox();
            _address.IsVisibleChanged += (_, _) => UpdateFeatureChrome();
            _featuresBuilt = true;
            ApplyFeatureLook();
            Closed += (_, _) =>
            {
                // The last window closing is a clean exit (no "Restore tabs?" next time); another window takes over the tabs.
                if (Open_.Count == 0) { _s.SessionOpen = false; _saveQuietly(); }
                else if (!_secondaryWindow && Open_.All(w => w._secondaryWindow)) { var next = Open_[0]; next._secondaryWindow = false; next.RememberTabs(); }
            };
        }
        catch (Exception ex) { Log.Warn("Browser features: " + ex.Message); }
    }

    /// <summary>Each tab's engine: autofill, passwords, developer tools, permissions, per-site zoom, reader messages.</summary>
    void SetupFeatures(Tab t, CoreWebView2 core)
    {
        ApplyEngineSettings(core);
        core.PermissionRequested += (_, e) => OnPermissionRequested(t, e);
        var view = t.View;
        view.ZoomFactorChanged += (_, _) => OnZoomChanged(t, view);
        core.SourceChanged += (_, _) => ApplySiteZoom(t, view);
        core.WebMessageReceived += (_, e) => OnFeatureMessage(e);
        ApplySiteZoom(t, view);
    }

    void ApplyEngineSettings(CoreWebView2 core)
    {
        try
        {
            core.Settings.IsGeneralAutofillEnabled = _s.AutofillForms;
            core.Settings.IsPasswordAutosaveEnabled = _s.SavePasswords;
            core.Settings.AreDevToolsEnabled = _s.DevTools;
        }
        catch (Exception ex) { Log.Info("Browser engine settings: " + ex.Message); }
    }

    void ApplyEngineSettingsEverywhere() { foreach (var w in Open_) foreach (var t in w._tabs) if (t.Core is { } c) w.ApplyEngineSettings(c); }

    /// <summary>End of UpdateChrome: the site button's lock, the zoom button, the bookmarks bar.</summary>
    void UpdateFeatureChrome()
    {
        if (!_featuresBuilt || _siteBtn is null || _zoomBtn is null) return;
        var t = _cur;
        bool web = t is not null && (t.Url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || t.Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase));
        bool secure = web && t!.Url.StartsWith("https:", StringComparison.OrdinalIgnoreCase);
        _siteBtn.Visibility = web && !_editing ? Visibility.Visible : Visibility.Collapsed;
        _siteBtn.GlyphText = secure ? Glyph.Lock : ""; // a warning sign for pages that aren't secure
        var tip = secure ? "Connection is secure · site settings" : "Not secure · site settings";
        _siteBtn.ToolTip = tip;
        AutomationProperties.SetName(_siteBtn, tip);
        double z = t is null || t.Sleeping ? 1 : t.View.ZoomFactor;
        bool zoomed = web && !_editing && Math.Abs(z - _s.DefaultZoom) > 0.005;
        _zoomBtn.Visibility = zoomed ? Visibility.Visible : Visibility.Collapsed;
        _zoomBtn.GlyphText = z > _s.DefaultZoom ? "" : "";
        _zoomBtn.ToolTip = "Zoom " + SiteZoom.Label(z);
        AutomationProperties.SetName(_zoomBtn, "Zoom " + SiteZoom.Label(z));
        RefreshBookmarksBarIfChanged();
    }

    /// <summary>End of ApplyLook: colours for this file's buttons and bars.</summary>
    void ApplyFeatureLook()
    {
        if (!_featuresBuilt) return;
        foreach (var b in new[] { _siteBtn, _zoomBtn })
        {
            if (b is null) continue;
            b.SetRest(Brushes.Transparent);
            b.BorderThickness = new Thickness(0);
            b.SetForeground(_fg);
        }
        ApplyBookmarksBarLook();
    }

    /// <summary>Small messages from pages that this file answers (Reader view's text size).</summary>
    void OnFeatureMessage(CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            var m = doc.RootElement;
            if (m.ValueKind != JsonValueKind.Object || !m.TryGetProperty("t", out var tp) || tp.GetString() != "arctoliteReaderFont") return;
            if (m.TryGetProperty("px", out var px) && px.TryGetDouble(out var v)) { _s.ReaderFontSize = Math.Clamp(v, 12, 40); _saveQuietly(); }
        }
        catch { }
    }

    // ───────── keyboard ─────────

    /// <summary>Chrome's shortcuts for page features (see BrowserShortcuts). True when handled.</summary>
    bool FeatureKey(KeyEventArgs e, Key key, ModifierKeys mods)
    {
        if (!_featuresBuilt || Sheets.IsOpen || _menu.IsOpen) return false;
        var m = BrowserShortcuts.Mods.None;
        if (mods.HasFlag(ModifierKeys.Control)) m |= BrowserShortcuts.Mods.Ctrl;
        if (mods.HasFlag(ModifierKeys.Shift)) m |= BrowserShortcuts.Mods.Shift;
        if (mods.HasFlag(ModifierKeys.Alt)) m |= BrowserShortcuts.Mods.Alt;
        var action = BrowserShortcuts.Match(key.ToString(), m);
        if (action is null) return false;
        var t = _cur;
        var core = t?.Core;
        switch (action)
        {
            case "reload": if (core is null) return false; core.Reload(); return true;
            case "hardReload": _ = HardReload(); return true;
            case "stop":
                // Only when nothing else uses Esc (typing, find, the tab grid, a full-screen video).
                if (_editing || _findOpen || _overview.Visibility == Visibility.Visible || _htmlFull || t?.Loading != true || core is null) return false;
                core.Stop();
                return true;
            case "back": if (core?.CanGoBack == true) core.GoBack(); else if (GoRestoredBack(t)) { } else if (t?.Return is not null) ReturnToApp(); return true; // same as the Back button
            case "forward": if (core?.CanGoForward == true) core.GoForward(); return true;
            case "home": Go(_s.HomePage); return true;
            case "address": if (_editing) { _address.Focus(); _address.SelectAll(); } else BeginEdit(); return true;
            case "search": if (!_editing) BeginEdit(); _address.Text = ""; _address.Focus(); return true;
            case "bookmark": _ = EditBookmark(addIfMissing: true); return true;
            case "bookmarksBar": ToggleBookmarksBar(); return true;
            case "bookmarkManager": _ = LibrarySheet(0); return true;
            case "history": _ = LibrarySheet(1); return true;
            case "clearData": _ = ClearDataDialog(); return true;
            case "newWindow": OpenNewWindow(null); return true;
            case "print": Print(); return true;
            case "save": _ = SavePage(); return true;
            case "viewSource": ViewSource(); return true;
            case "devTools" or "devToolsConsole": DevTools(); return true;
            case "zoomIn": Zoom(+1); return true;
            case "zoomOut": Zoom(-1); return true;
            case "zoomReset": Zoom(0); return true;
            case "reader": _ = ToggleReader(); return true;
            case "shortcuts": _ = ShortcutsSheet(); return true;
            case "pasteAndGo":
                if (!_editing) return false;
                PasteAndGo();
                return true;
        }
        return false;
    }

    // ───────── page actions ─────────

    async Task HardReload()
    {
        if (_cur?.Core is not { } core) return;
        try { await core.CallDevToolsProtocolMethodAsync("Page.reload", "{\"ignoreCache\":true}"); }
        catch { try { core.Reload(); } catch { } }
    }

    void Print()
    {
        if (_cur?.Core is not { } core || _cur.Url.Length == 0) { Toast("Open a page first."); return; }
        try { core.ShowPrintUI(CoreWebView2PrintDialogKind.Browser); } catch (Exception ex) { Toast("Couldn't print: " + ex.Message); }
    }

    /// <summary>Save page as (the engine's own dialog: complete page, HTML only or single file).</summary>
    async Task SavePage()
    {
        if (_cur?.Core is not { } core || _cur.Url.Length == 0) { Toast("Open a page first."); return; }
        try
        {
            var r = await core.ShowSaveAsUIAsync();
            if (r == CoreWebView2SaveAsUIResult.Success) Toast("Saving the page…");
            else if (r is CoreWebView2SaveAsUIResult.FileAlreadyExists) Toast("A file with that name already exists.");
            else if (r is CoreWebView2SaveAsUIResult.InvalidPath) Toast("That folder can't be used.");
        }
        catch (Exception ex) { Toast("This page can't be saved: " + ex.Message); }
    }

    void ViewSource()
    {
        var t = _cur;
        if (t is null || !t.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) { Toast("Open a web page first."); return; }
        NewTab("view-source:" + t.Url, isPrivate: t.Private);
    }

    void DevTools()
    {
        if (!_s.DevTools) { Toast("Developer tools are off: Browser settings › Developer tools."); return; }
        try { _cur?.Core?.OpenDevToolsWindow(); } catch (Exception ex) { Toast("Developer tools aren't available: " + ex.Message); }
    }

    // ───────── zoom, remembered per site ─────────

    /// <summary>+1 bigger, −1 smaller, 0 back to the default (Ctrl + / Ctrl − / Ctrl 0).</summary>
    void Zoom(int dir)
    {
        var t = _cur;
        if (t is null || t.Sleeping || t.Url.Length == 0) return;
        double z = dir == 0 ? _s.DefaultZoom : SiteZoom.Next(t.View.ZoomFactor, dir > 0);
        t.View.ZoomFactor = z; // remembered by OnZoomChanged
        Toast("Zoom " + SiteZoom.Label(z));
    }

    /// <summary>Private tabs' zoom: kept in memory only (they start from the normal tabs' zoom, like Chrome).</summary>
    readonly Dictionary<string, double> _privateZoom = new();

    void OnZoomChanged(Tab t, WebView2 view)
    {
        if (_applyingZoom || t.View != view) return;
        if (t.Private) { var k = SiteZoom.Key(t.Url); if (k.Length > 0) _privateZoom[k] = view.ZoomFactor; }
        else if (SiteZoom.Remember(_s.SiteZoom, t.Url, view.ZoomFactor, _s.DefaultZoom)) _saveQuietly();
        if (t == _cur) UpdateFeatureChrome();
    }

    double ZoomFor(Tab t) => t.Private && _privateZoom.TryGetValue(SiteZoom.Key(t.Url), out var pz) ? pz : SiteZoom.For(_s.SiteZoom, t.Url, _s.DefaultZoom);

    /// <summary>A page of another site: its own zoom (or the default).</summary>
    void ApplySiteZoom(Tab t, WebView2 view)
    {
        if (t.View != view) return;
        double want = ZoomFor(t);
        if (Math.Abs(view.ZoomFactor - want) < 0.005) return;
        _applyingZoom = true;
        try { view.ZoomFactor = want; } catch { }
        finally { _applyingZoom = false; }
        if (t == _cur) UpdateFeatureChrome();
    }

    async Task ZoomMenu()
    {
        var t = _cur;
        if (t is null) return;
        var items = new List<MenuItemSpec>
        {
            new("", "Zoom in", () => Zoom(+1), Hint: "Ctrl +"),
            new("", "Zoom out", () => Zoom(-1), Hint: "Ctrl −"),
            new(Glyph.Undo, "Reset to " + SiteZoom.Label(_s.DefaultZoom), () => Zoom(0), Hint: "Ctrl+0"),
        };
        await Menu("Zoom " + SiteZoom.Label(t.View.ZoomFactor), items, _zoomBtn ?? _aa);
    }

    // ───────── more windows and pop-ups ─────────

    /// <summary>A new browser window (Ctrl+N). It doesn't bring back last time's tabs; it opens a new tab or the address.</summary>
    void OpenNewWindow(string? url)
    {
        try
        {
            var w = new BrowserWindow(_s, _save, _saveQuietly, url) { _secondaryWindow = true };
            w.Show();
            w.Activate();
        }
        catch (Exception ex) { Log.Warn("New browser window: " + ex.Message); Toast("Couldn't open a new window: " + ex.Message); }
    }

    /// <summary>
    /// window.open: sized pop-ups (sign-in, payments, chat) get a small window of their own so the page that opened
    /// them keeps working; pop-ups no click asked for are blocked (a note offers to allow the site). False: a tab.
    /// </summary>
    bool HandleNewWindow(Tab t, CoreWebView2NewWindowRequestedEventArgs e)
    {
        try
        {
            if (!Uri.TryCreate(e.Uri, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https" or "about")) return false;
            var host = BrowserSession.HostKey(t.Url);
            var f = e.WindowFeatures;
            var action = BrowserSession.ForNewWindow(e.IsUserInitiated, f.HasSize, f.HasPosition, _s.BlockPopups, host.Length > 0 && _s.PopupsAllowedOn.Contains(host));
            if (action == NewWindowAction.Blocked)
            {
                e.Handled = true; // no window: window.open returns null
                if (t == _cur) PopupBlocked(host, e.Uri);
                return true;
            }
            if (action == NewWindowAction.PopupWindow && !t.Private)
            {
                var deferral = e.GetDeferral();
                _ = OpenPopupWindow(e, deferral, f.HasSize ? f.Width : 0, f.HasSize ? f.Height : 0);
                return true;
            }
        }
        catch (Exception ex) { Log.Info("Pop-up: " + ex.Message); }
        return false;
    }

    DateTime _lastPopupNote;
    /// <summary>The last pop-up blocked (its site and address): allowing pop-ups for that site opens it.</summary>
    (string host, string url)? _blockedPopup;

    void PopupBlocked(string host, string url)
    {
        _blockedPopup = (host, url);
        if (DateTime.UtcNow - _lastPopupNote < TimeSpan.FromSeconds(4)) return; // a page firing many: one note
        _lastPopupNote = DateTime.UtcNow;
        Toast("Pop-up blocked. To allow it, tap the lock › Pop-ups.");
    }

    async Task OpenPopupWindow(CoreWebView2NewWindowRequestedEventArgs e, CoreWebView2Deferral deferral, uint w, uint h)
    {
        try
        {
            var area = SystemParameters.WorkArea;
            var (pw, ph) = BrowserSession.PopupSize(w, h, area.Width, area.Height);
            var win = new BrowserPopupWindow(this, LookDark) { Width = pw, Height = ph + 44, Owner = this, Topmost = Topmost };
            win.Left = Left + Math.Max(0, (ActualWidth - win.Width) / 2);
            win.Top = Top + Math.Max(0, (ActualHeight - win.Height) / 2);
            win.Show();
            var core = await win.Ready();
            if (core is not null) { ApplyEngineSettings(core); core.PermissionRequested += (_, pe) => OnPermissionRequested(null, pe); e.NewWindow = core; }
            e.Handled = true;
        }
        catch (Exception ex) { Log.Info("Pop-up window: " + ex.Message); }
        finally { deferral.Complete(); }
    }

    /// <summary>Opens an address from a pop-up window as a tab here.</summary>
    internal void OpenFromPopup(string url) { NewTab(url); Activate(); }

    // ───────── start-up and crash recovery ─────────

    /// <summary>
    /// After last time's tabs are back (Start): the start-up pages of your choice, and — when the last session didn't
    /// close cleanly and its tabs weren't brought back — an offer to restore them.
    /// </summary>
    void StartupPages(string? url)
    {
        if (_secondaryWindow) { if (url is null) OpenNewTab(false); return; }
        bool crashed = _s.SessionOpen;
        _s.SessionOpen = true;
        _saveQuietly();
        if (url is null)
        {
            var (_, open) = BrowserSession.Startup(_s.Startup, _s.StartupPages, _s.HomePage);
            foreach (var p in open) NewTab(p, activate: false);
            if (_s.Startup == BrowserStartup.NewTab && _tabs.All(x => x.Pinned)) NewTab(null, activate: false);
        }
        var saved = _s.Tabs.Count(x => !x.Pinned);
        if (BrowserSession.OfferCrashRestore(crashed, _s.Startup == BrowserStartup.Continue, saved))
        {
            var lost = _s.Tabs.Where(x => !x.Pinned).Select(x => new SavedTab { Url = x.Url, Title = x.Title, Group = x.Group, LastUsed = x.LastUsed }).ToList();
            Dispatcher.BeginInvoke(async () =>
            {
                await Task.Delay(600);
                if (!IsLoaded) return;
                if (!await Sheet(() => Sheets.Confirm("Restore pages?", $"Arctolite Browser didn't close properly. Bring back the {lost.Count} tab{(lost.Count == 1 ? "" : "s")} you had open?", "Restore", cancel: "Not now"))) return;
                foreach (var st in lost) { var nt = NewTab(st.Url, activate: false, group: _s.TabGroups.Contains(st.Group) ? st.Group : "", sleeping: true); nt.Title = st.Title; }
                UpdateTabCount();
                RememberTabs();
                Toast($"{lost.Count} tab{(lost.Count == 1 ? "" : "s")} restored");
            }, System.Windows.Threading.DispatcherPriority.Background);
        }
    }

    // ───────── new tab page ─────────

    /// <summary>A big search box at the top of the new tab page (it opens the address bar, ready to type).</summary>
    void AddStartSearch(StackPanel root)
    {
        var box = new Border { CornerRadius = new CornerRadius(26), Height = 52, Background = _pillFill, Margin = new Thickness(6, 0, 6, 8), Cursor = Cursors.IBeam, MaxWidth = 640 };
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(20, 0, 20, 0) };
        row.Children.Add(new TextBlock { Text = Glyph.Search, FontFamily = Theme.IconFont, FontSize = 17, Foreground = _sub, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) });
        row.Children.Add(Ui.Text("Search " + Omnibox.EngineName(_s.Search) + " or type a web address", 16, _sub));
        box.Child = row;
        AutomationProperties.SetName(box, "Search or type a web address");
        box.MouseLeftButtonUp += (_, e) => { e.Handled = true; BeginEdit(); };
        root.Children.Add(box);
    }

    // ───────── page menu items ─────────

    /// <summary>The page menu's feature items (after Find on page).</summary>
    void AddFeatureMenuItems(List<MenuItemSpec> items, Tab t)
    {
        bool web = t.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase);
        if (web) items.Add(new("", "Reader view", () => _ = ToggleReader(), Hint: "F9"));
        items.Add(new("", "Zoom (" + SiteZoom.Label(t.View.ZoomFactor) + ")…", () => _ = ZoomMenu(), Hint: "Ctrl +/−"));
        items.Add(new("", "Print…", Print, Hint: "Ctrl+P"));
        if (web) items.Add(new(Glyph.Download, "Save page as…", () => _ = SavePage(), Hint: "Ctrl+S"));
        if (web) items.Add(new(Glyph.Lock, "Site settings…", () => _ = SiteInfo()));
        items.Add(new(Glyph.History, "History", () => _ = LibrarySheet(1), Hint: "Ctrl+H"));
        items.Add(new(Glyph.Star, "Bookmarks", () => _ = LibrarySheet(0), Hint: "Ctrl+Shift+O"));
        items.Add(new(Glyph.NewWindow, "New window", () => OpenNewWindow(null), Hint: "Ctrl+N"));
        if (web) items.Add(new(Glyph.Code, "View page source", ViewSource, Hint: "Ctrl+U"));
        if (_s.DevTools) items.Add(new(Glyph.Code, "Developer tools", DevTools, Hint: "F12"));
    }

    // ───────── settings ─────────

    /// <summary>The browser settings sheet's 3.20 sections.</summary>
    void AddFeatureSettings(StackPanel body, Action<Func<Task>?> done)
    {
        void Label(string text) { var l = Ui.Text(text, 15, null, FontWeights.SemiBold); l.Margin = new Thickness(0, 18, 0, 6); body.Children.Add(l); }
        void Note(string text) { var n = Ui.Text(text, 12, Theme.SubText, wrap: true); n.Margin = new Thickness(0, 0, 0, 4); body.Children.Add(n); }
        void Switch(string text, string? sub, bool value, Action<bool> set)
        {
            var d = new DockPanel { Margin = new Thickness(0, 6, 0, 6) };
            var sw = new ToggleSwitch(value);
            sw.Toggled += v => { set(v); _saveQuietly(); };
            AutomationProperties.SetName(sw, text);
            DockPanel.SetDock(sw, Dock.Right);
            d.Children.Add(sw);
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(Ui.Text(text, 15));
            if (sub is not null) sp.Children.Add(Ui.Text(sub, 12, Theme.SubText, wrap: true));
            d.Children.Add(sp);
            body.Children.Add(d);
        }
        GlassButton Button(string glyph, string text, Func<Task> act, WrapPanel? into = null)
        {
            var b = new GlassButton(glyph, text, glyphSize: 14) { Margin = new Thickness(0, 0, 8, 8), MinHeight = 44, HorizontalAlignment = HorizontalAlignment.Left };
            b.Click += () => done(act);
            (into ?? (Panel)body).Children.Add(b);
            return b;
        }

        Label("On start-up");
        var startup = new ChoiceChips(new[] { "Continue where I left off", "A new tab", "The home page", "Pages of my own" }, (int)_s.Startup);
        startup.SelectionChanged += i =>
        {
            _s.Startup = (BrowserStartup)i;
            _s.RestoreTabs = _s.Startup == BrowserStartup.Continue;
            _saveQuietly();
            if (_s.Startup == BrowserStartup.Pages && _s.StartupPages.Count == 0) done(() => EditStartupPages());
        };
        body.Children.Add(startup);
        Note("Pinned tabs always come back. If the browser doesn't close properly, it offers to restore your tabs.");
        Button(Glyph.Edit, "Start-up pages…", EditStartupPages);

        Label("Address bar");
        Switch("Search suggestions", $"As you type, ask {Omnibox.EngineName(_s.Search)} for suggestions. What you type is sent to it (never from private tabs).", _s.SearchSuggestions, v => _s.SearchSuggestions = v);
        Switch("Complete addresses as you type", "Sites you've been to finish themselves; keep typing or press Delete to ignore.", _s.InlineAutocomplete, v => _s.InlineAutocomplete = v);
        Switch("Search shortcuts", "Type a shortcut, a space, then your words: " + string.Join(", ", Omnibox.Keywords.Select(k => $"{k.Keyword} ({k.Name})")) + ".", _s.SearchKeywords, v => _s.SearchKeywords = v);

        Label("Bookmarks");
        Switch("Show the bookmarks bar", "Your favorites under the address bar (Ctrl+Shift+B).", _s.ShowBookmarksBar, v => { _s.ShowBookmarksBar = v; UpdateBookmarksBarVisibility(); });
        var bmRow = new WrapPanel();
        Button(Glyph.Star, "Bookmark manager", () => LibrarySheet(0), bmRow);
        Button(Glyph.Download, "Import from another browser…", ImportSheet, bmRow);
        Button(Glyph.Upload, "Export to a file…", ExportBookmarks, bmRow);
        body.Children.Add(bmRow);

        Label("Privacy and security");
        Switch("Block pop-ups", "Windows a site opens without you tapping anything. Allow a site from its lock button.", _s.BlockPopups, v => _s.BlockPopups = v);
        var privRow = new WrapPanel();
        Button(Glyph.Shield, "Site settings…", () => SiteSettingsSheet(null), privRow);
        Button(Glyph.Delete, "Clear browsing data…", ClearDataDialog, privRow);
        body.Children.Add(privRow);

        Label("Autofill and passwords");
        Switch("Fill in forms", "Names, addresses and other things you've typed into forms before, saved on this PC.", _s.AutofillForms, v => { _s.AutofillForms = v; ApplyEngineSettingsEverywhere(); });
        Switch("Offer to save passwords", "Off by default. A password manager keeps them safer and on all your devices: add Bitwarden or iCloud Passwords from Extensions. Passwords saved before stay fillable.", _s.SavePasswords, v => { _s.SavePasswords = v; ApplyEngineSettingsEverywhere(); });

        Label("Zoom");
        double[] zooms = { 0.8, 0.9, 1.0, 1.1, 1.25, 1.5 };
        int zi = Array.FindIndex(zooms, z => Math.Abs(z - _s.DefaultZoom) < 0.005);
        var zoomChips = new ChoiceChips(zooms.Select(SiteZoom.Label).ToArray(), zi < 0 ? 2 : zi);
        zoomChips.SelectionChanged += i => { _s.DefaultZoom = zooms[i]; _saveQuietly(); foreach (var t in _tabs.Where(x => !x.Sleeping)) ApplySiteZoom(t, t.View); };
        body.Children.Add(zoomChips);
        if (_s.SiteZoom.Count > 0)
        {
            Note($"{_s.SiteZoom.Count} site{(_s.SiteZoom.Count == 1 ? " has its" : "s have their")} own zoom (Ctrl + / Ctrl − on a page).");
            Button(Glyph.Undo, "Reset every site's zoom", () => { _s.SiteZoom.Clear(); _saveQuietly(); foreach (var t in _tabs.Where(x => !x.Sleeping)) ApplySiteZoom(t, t.View); Toast("Every site is back to " + SiteZoom.Label(_s.DefaultZoom)); return Task.CompletedTask; });
        }

        Label("Advanced");
        Switch("Developer tools", "F12, Ctrl+Shift+I and Inspect, for web developers.", _s.DevTools, v => { _s.DevTools = v; ApplyEngineSettingsEverywhere(); });
        Button(Glyph.Keyboard, "Keyboard shortcuts", ShortcutsSheet);
    }

    async Task EditStartupPages()
    {
        var current = _tabs.Where(x => !x.Private && x.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase)).Select(x => x.Url).Distinct().Take(20).ToList();
        var options = new List<(string, string)> { (Glyph.Grid, $"Use the tabs open now ({current.Count})"), (Glyph.Add, "Add an address…") };
        if (_s.StartupPages.Count > 0) options.Add((Glyph.Delete, "Remove all start-up pages"));
        int i = await Sheet(() => Sheets.Pick("Start-up pages", options, _s.StartupPages.Count == 0 ? "None yet." : string.Join("\n", _s.StartupPages)));
        if (i == 0 && current.Count > 0) _s.StartupPages = current;
        else if (i == 1)
        {
            var u = await Sheet(() => Sheets.Prompt("Add a start-up page", "Address", "", "Add"));
            if (u is not null && Omnibox.ToUrl(u) is { } url && url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) _s.StartupPages.Add(url);
            else if (u is not null) Toast("That isn't a web address.");
        }
        else if (i == 2) _s.StartupPages.Clear();
        else return;
        _s.Startup = _s.StartupPages.Count > 0 ? BrowserStartup.Pages : _s.Startup == BrowserStartup.Pages ? BrowserStartup.NewTab : _s.Startup;
        _s.RestoreTabs = _s.Startup == BrowserStartup.Continue;
        _saveQuietly();
        Toast(_s.StartupPages.Count > 0 ? $"{_s.StartupPages.Count} page{(_s.StartupPages.Count == 1 ? "" : "s")} open at start" : "No start-up pages");
    }

    /// <summary>Every shortcut, Chrome's list (Ctrl+/).</summary>
    async Task ShortcutsSheet()
    {
        var names = new Dictionary<string, string>
        {
            ["reload"] = "Reload", ["hardReload"] = "Reload without the cache", ["stop"] = "Stop loading", ["back"] = "Back", ["forward"] = "Forward",
            ["home"] = "Home page", ["address"] = "Address bar", ["search"] = "Search", ["bookmark"] = "Bookmark this page", ["bookmarksBar"] = "Show or hide the bookmarks bar",
            ["bookmarkManager"] = "Bookmark manager", ["history"] = "History", ["clearData"] = "Clear browsing data", ["newWindow"] = "New window", ["print"] = "Print",
            ["save"] = "Save page", ["viewSource"] = "View page source", ["devTools"] = "Developer tools", ["devToolsConsole"] = "Developer tools (console)",
            ["zoomIn"] = "Zoom in", ["zoomOut"] = "Zoom out", ["zoomReset"] = "Reset zoom", ["reader"] = "Reader view", ["shortcuts"] = "Keyboard shortcuts", ["pasteAndGo"] = "Paste and go",
            ["newTab"] = "New tab", ["newPrivateTab"] = "New private tab", ["closeTab"] = "Close tab", ["reopenTab"] = "Reopen closed tab", ["nextTab"] = "Next tab",
            ["previousTab"] = "Previous tab", ["goToTab"] = "Go to tab 1–8", ["lastTab"] = "Go to the last tab", ["moveTabLeft"] = "Move tab left", ["moveTabRight"] = "Move tab right",
            ["find"] = "Find on page", ["findNext"] = "Find next (Shift: previous)", ["downloads"] = "Downloads", ["fullScreen"] = "Full screen",
            ["openInNewTab"] = "Open in a new tab", ["removeSuggestion"] = "Remove a history suggestion",
        };
        await Sheet<bool?>(() => Sheets.Show<bool?>(done =>
        {
            var root = new StackPanel();
            root.Children.Add(SheetHost.Header("Keyboard shortcuts", "Chrome's shortcuts work here too."));
            var list = new StackPanel();
            void Row(string what, string keys)
            {
                var d = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
                var k = Ui.Text(keys, 13.5, Theme.SubText);
                DockPanel.SetDock(k, Dock.Right);
                d.Children.Add(k);
                d.Children.Add(Ui.Text(what, 14.5));
                list.Children.Add(d);
            }
            foreach (var (action, keys) in BrowserShortcuts.Help()) Row(names.GetValueOrDefault(action, action), keys);
            root.Children.Add(new ScrollViewer { Content = list, MaxHeight = Math.Max(260, ActualHeight * 0.6), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly });
            var ok = new GlassButton(null, "Done", accent: true);
            ok.Click += () => done(true);
            root.Children.Add(SheetHost.Buttons(ok));
            return root;
        }, 560));
    }

    /// <summary>A non-private tab's engine (woken if needed), for profile-wide work like clearing data.</summary>
    async Task<CoreWebView2?> AnyNormalCore()
    {
        var t = _tabs.FirstOrDefault(x => !x.Private && x.Core is not null) ?? _tabs.FirstOrDefault(x => !x.Private);
        if (t is null) { t = NewTab(null, activate: false); }
        Wake(t);
        if (t.Init is not null) { try { await t.Init; } catch { } }
        return t.Core;
    }
}

/// <summary>
/// A pop-up window (sign-in, payment, chat) opened by a page with window.open and a size: a slim bar with the site
/// (and whether it's secure), "Open as tab" and close, over the page. It shares the browser's profile, so sign-ins
/// carry over and window.opener works.
/// </summary>
sealed class BrowserPopupWindow : Window
{
    readonly WebView2 _view = new();
    readonly TextBlock _site;
    readonly TaskCompletionSource<CoreWebView2?> _ready = new();
    readonly BrowserWindow _owner;

    public BrowserPopupWindow(BrowserWindow owner, bool dark)
    {
        _owner = owner;
        Title = "Arctolite Browser";
        ShowInTaskbar = true;
        FontFamily = Theme.UiFont;
        var fg = new SolidColorBrush(dark ? Colors.White : Color.FromRgb(0x1C, 0x1C, 0x1E));
        var bg = new SolidColorBrush(dark ? Color.FromRgb(0x1C, 0x1C, 0x1E) : Color.FromRgb(0xF7, 0xF7, 0xF9));
        Background = bg;
        _site = Ui.Text("", 13.5, fg, FontWeights.SemiBold);
        _site.VerticalAlignment = VerticalAlignment.Center;
        _site.TextTrimming = TextTrimming.CharacterEllipsis;
        _site.Margin = new Thickness(12, 0, 8, 0);
        var asTab = new GlassButton(Glyph.Open, "Open as tab", glyphSize: 13) { MinHeight = 36, Margin = new Thickness(0, 4, 6, 4) };
        asTab.SetForeground(fg);
        asTab.Click += () => { var u = _view.CoreWebView2?.Source; if (!string.IsNullOrEmpty(u)) { _owner.OpenFromPopup(u); Close(); } };
        var bar = new DockPanel { Height = 44, Background = bg };
        DockPanel.SetDock(asTab, Dock.Right);
        bar.Children.Add(asTab);
        bar.Children.Add(_site);
        var root = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top);
        root.Children.Add(bar);
        root.Children.Add(_view);
        Content = root;
        Closed += (_, _) => { try { _view.Dispose(); } catch { } _ready.TrySetResult(null); };
        Loaded += async (_, _) =>
        {
            try
            {
                var env = await BrowserEngine.Environment();
                await _view.EnsureCoreWebView2Async(env);
                var core = _view.CoreWebView2;
                core.WindowCloseRequested += (_, _) => Close();
                core.DocumentTitleChanged += (_, _) => Title = string.IsNullOrWhiteSpace(core.DocumentTitle) ? "Arctolite Browser" : core.DocumentTitle;
                core.SourceChanged += (_, _) => ShowSite(core.Source);
                core.NewWindowRequested += (_, e) => { e.Handled = true; if (!string.IsNullOrEmpty(e.Uri)) _owner.OpenFromPopup(e.Uri); };
                _ready.TrySetResult(core);
            }
            catch (Exception ex) { Log.Info("Pop-up window: " + ex.Message); _ready.TrySetResult(null); Close(); }
        };
    }

    public Task<CoreWebView2?> Ready() => _ready.Task;

    void ShowSite(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) { _site.Text = ""; return; }
        _site.Text = (u.Scheme == "https" ? "\U0001F512 " : "Not secure · ") + u.Host;
    }
}
