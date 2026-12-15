using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Arctolite.Core.Apps.Browser;
using Arctolite.Core.Settings;
using Arctolite.Services;
using Microsoft.Web.WebView2.Core;

namespace Arctolite.UI.Browser;

/// <summary>
/// 3.20: Arctolite Browser's tab strip (Chrome/Firefox-style, under the address bar) and Chrome's tab shortcuts.
/// Settings › Tab layout picks the strip (default) or the tab button with the grid (the older, Safari-style way); the
/// grid stays as the strip's "all tabs" overview. The strip shows the tabs of the group showing plus the private tabs,
/// in the window's tab order (<see cref="TabOrder"/>). Each tab's favicon, sound and history are followed here.
/// </summary>
public sealed partial class BrowserWindow
{
    sealed partial class Tab
    {
        public ImageSource? Favicon;
        /// <summary>Its pages (so a reopened tab can still go back).</summary>
        public readonly TabHistory History = new();
        /// <summary>Pages before it from when it was closed (Ctrl+Shift+T): Back goes through them once the engine's own history is used up.</summary>
        public List<string> RestoredBack = new();
        /// <summary>The address a restored Back is replacing the page with (not a new history entry).</summary>
        public string? Replacing;
        public TabHistory.Kind NextKind = TabHistory.Kind.Unknown;
        public bool Closed;
    }

    TabStripView? _strip;
    bool _stripQueued;
    /// <summary>Private tabs closed in this private session (never saved; forgotten when the last private tab closes).</summary>
    readonly List<(SavedTab Tab, DateTime At)> _privateClosed = new();

    bool StripMode => _s.TabLayout == BrowserTabLayout.Strip;

    /// <summary>Builds the strip in a row of its own right under the bar (the rows below move down one).</summary>
    void BuildTabStrip()
    {
        var strip = new TabStripView();
        _strip = strip;
        try
        {
            _root.RowDefinitions.Insert(1, new RowDefinition { Height = GridLength.Auto });
            foreach (UIElement c in _root.Children)
            {
                int r = Grid.GetRow(c), span = Grid.GetRowSpan(c);
                if (r >= 1) Grid.SetRow(c, r + 1);
                else if (r + span > 1) Grid.SetRowSpan(c, span + 1);
            }
            Grid.SetRow(strip, 1);
            // Just after the bar: drawn over it (the active tab's glow may reach up), under menus, sheets and messages.
            _root.Children.Insert(_root.Children.IndexOf(_chrome) + 1, strip);
        }
        catch (Exception ex) { Log.Warn("Tab strip: " + ex.Message); _strip = null; return; }

        strip.Activate += k => { if (k is Tab t && _tabs.Contains(t)) { HidePreview(); Activate(t); } };
        strip.Close += k => { if (k is Tab t && _tabs.Contains(t)) CloseTab(t); };
        strip.Mute += k => { if (k is Tab t) ToggleMute(t); };
        strip.Menu += (k, anchor) => { if (k is Tab t && _tabs.Contains(t)) _ = TabMenu(t, anchor); };
        strip.Move += (k, to) => { if (k is Tab t) MoveTab(t, to); };
        strip.NewTab += () => OpenNewTab(false);
        strip.Overview += () => { HidePreview(); _ = ShowOverview(); };
        strip.EmptyPressed += e =>
        {
            if (_mode == "full" || WindowButtons.IsMaximized(this)) return;
            try { DragMove(); } catch { }
        };
        strip.Hover += (k, anchor) => { if (k is Tab t && anchor is not null) ShowPreview(t, anchor); else HidePreview(); };
        _chrome.IsVisibleChanged += (_, _) => ApplyTabLayout();
        Deactivated += (_, _) => HidePreview();
        ApplyTabLayout();
    }

    /// <summary>Strip or tab button (Settings › Tab layout); the strip hides with the bar (full-screen video, the tab grid).</summary>
    void ApplyTabLayout()
    {
        if (_strip is null) return;
        bool strip = StripMode;
        _strip.Visibility = strip && _chrome.Visibility == Visibility.Visible && !_htmlFull && !_tabsTucked ? Visibility.Visible : Visibility.Collapsed;
        _tabsBtn.Visibility = strip ? Visibility.Collapsed : Visibility.Visible;
        if (_strip.Visibility != Visibility.Visible) HidePreview();
        RefreshStrip();
    }

    /// <summary>The bar's look reaches the strip (called at the end of ApplyLook).</summary>
    void ApplyStripLook()
    {
        if (_strip is null) return;
        _strip.Background = _chrome.Background;
        _strip.ApplyLook(_fg, _sub, _pillFill.Color, LookDark);
        if (_previewCard is not null) PaintPreview();
    }

    /// <summary>The strip shows what changed (coalesced: many changes, one update).</summary>
    void RefreshStrip()
    {
        if (_strip is null || _stripQueued) return;
        _stripQueued = true;
        Dispatcher.BeginInvoke(() => { _stripQueued = false; FillStrip(); }, DispatcherPriority.Background);
    }

    /// <summary>Called whenever the bar updates (a tab chosen, its title or loading state): the strip and the tab's picture.</summary>
    void OnChromeUpdated()
    {
        RefreshStrip();
        if (_cur is { } c && c.Shot is null && !c.Loading && c.Url.Length > 0) ThumbSoon(c, ThumbReason.Loaded);
    }

    List<Tab> ShownTabs() => _tabs.Where(t => TabOrder.Shown(t.Private, t.Group, _group)).ToList();

    void FillStrip()
    {
        if (_strip is null || !StripMode) return;
        var items = new List<TabStripItem>();
        foreach (var t in ShownTabs())
        {
            bool playing = false, muted = false;
            try { if (t.Core is { } core) { playing = core.IsDocumentPlayingAudio; muted = core.IsMuted; } } catch { }
            items.Add(new TabStripItem
            {
                Key = t,
                Title = t.Title,
                Host = HostOf(t.Url),
                Icon = t.Favicon,
                Pinned = t.Pinned,
                Private = t.Private,
                Active = t == _cur,
                Loading = t.Loading && !t.Sleeping,
                Playing = playing || t.VideoPlaying && !muted,
                Muted = muted,
                Asleep = t.Sleeping || t.Suspended,
            });
        }
        _strip.SetItems(items);
    }

    static string HostOf(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Host.Length > 0 ? (u.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? u.Host[4..] : u.Host) : "";

    // ───────── one tab's engine events (favicon, sound, history, pictures) ─────────

    /// <summary>Hooked once per web view (Setup), after the window's own handlers.</summary>
    void HookTabEvents(Tab t, CoreWebView2 core)
    {
        try
        {
            core.NavigationStarting += (_, e) =>
            {
                if (e.Cancel) return;
                t.NextKind = e.NavigationKind switch
                {
                    CoreWebView2NavigationKind.Reload => TabHistory.Kind.Reload,
                    CoreWebView2NavigationKind.BackOrForward => TabHistory.Kind.BackOrForward,
                    _ => TabHistory.Kind.New,
                };
                // Another page: its picture goes at once (the favicon shows until the new page is captured).
                if (TabThumbPolicy.InvalidateOnNavigation(t.ShotUrl, e.Uri)) DropThumb(t);
                RefreshStrip();
            };
            core.SourceChanged += (_, _) =>
            {
                var url = core.Source ?? "";
                if (t.Replacing is { } r && TabThumbPolicy.PageKey(r) == TabThumbPolicy.PageKey(url)) { t.History.Replaced(url); t.Replacing = null; }
                else if (url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) t.History.Navigated(url, t.NextKind); // web pages only (Back can't go to an extension page)
                t.NextKind = TabHistory.Kind.Unknown;
                if (!TabThumbPolicy.Matches(t.ShotUrl, url)) DropThumb(t);
                ApplyMutedSite(t, core);
                if (t == _cur) ThumbSoon(t, ThumbReason.PageChanged);
                RefreshStrip();
            };
            core.HistoryChanged += (_, _) => { if (t == _cur) ThumbSoon(t, ThumbReason.PageChanged); };
            core.DOMContentLoaded += (_, _) => { if (t == _cur) ThumbSoon(t, ThumbReason.PageChanged); };
            core.NavigationCompleted += (_, _) => { if (t == _cur) ThumbSoon(t, ThumbReason.Loaded); RefreshStrip(); };
            core.DocumentTitleChanged += (_, _) => RefreshStrip();
            core.FaviconChanged += (_, _) => _ = LoadFavicon(t, core);
            core.IsDocumentPlayingAudioChanged += (_, _) => RefreshStrip();
            core.IsMutedChanged += (_, _) => RefreshStrip();
        }
        catch (Exception ex) { Log.Info("Tab events: " + ex.Message); }
    }

    /// <summary>The site's icon, decoded small off the UI thread.</summary>
    async Task LoadFavicon(Tab t, CoreWebView2 core)
    {
        try
        {
            var uri = core.FaviconUri;
            if (string.IsNullOrEmpty(uri)) { t.Favicon = null; RefreshStrip(); return; }
            byte[] bytes;
            using (var s = await core.GetFaviconAsync(CoreWebView2FaviconImageFormat.Png))
            {
                if (s is null) return;
                using var ms = new MemoryStream();
                await s.CopyToAsync(ms);
                bytes = ms.ToArray();
            }
            var img = await Task.Run(() => DecodeIcon(bytes));
            if (t.Closed || img is null || core.FaviconUri != uri) return;
            t.Favicon = img;
            RefreshStrip();
        }
        catch (Exception ex) { Log.Info("Favicon: " + ex.Message); }
    }

    static BitmapSource? DecodeIcon(byte[] bytes)
    {
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bmp.StreamSource = new MemoryStream(bytes);
            bmp.DecodePixelWidth = 32;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }

    // ───────── sound: mute a tab, or a whole site ─────────

    void ToggleMute(Tab t)
    {
        if (t.Core is not { } core) { Toast("This tab is asleep."); return; }
        try { core.IsMuted = !core.IsMuted; } catch (Exception ex) { Log.Info("Mute: " + ex.Message); }
        RefreshStrip();
    }

    static string SiteOf(string host) => host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? host[4..].ToLowerInvariant() : host.ToLowerInvariant();

    bool SiteMuted(string host) => host.Length > 0 && _s.MutedSites.Contains(SiteOf(host));

    void ApplyMutedSite(Tab t, CoreWebView2 core)
    {
        try { if (SiteMuted(t.Host) && !core.IsMuted) core.IsMuted = true; } catch { }
    }

    void ToggleMuteSite(Tab t)
    {
        var site = SiteOf(t.Host);
        if (site.Length == 0) return;
        bool mute = !_s.MutedSites.Contains(site);
        if (mute) _s.MutedSites.Add(site); else _s.MutedSites.Remove(site);
        _saveQuietly();
        foreach (var x in _tabs.Where(x => SiteOf(x.Host) == site))
            try { if (x.Core is { } c) c.IsMuted = mute; } catch { }
        RefreshStrip();
        Toast(mute ? site + " is muted" : site + " can play sound again");
    }

    // ───────── order, new tabs to the right, duplicate ─────────

    void MoveTab(Tab t, int to)
    {
        if (!TabOrder.Move(_tabs, t, to, x => TabOrder.Shown(x.Private, x.Group, _group), x => x.Pinned)) return;
        RememberTabs();
        RefreshStrip();
    }

    /// <summary>Puts <paramref name="nt"/> (just opened, at the end) right after <paramref name="anchor"/>.</summary>
    void PlaceRightOf(Tab nt, Tab anchor)
    {
        if (!_tabs.Remove(nt)) return;
        _tabs.Insert(Math.Min(_tabs.Count, TabOrder.InsertIndexAfter(_tabs, anchor, x => x.Pinned)), nt);
        RememberTabs();
        RefreshStrip();
    }

    void NewTabRightOf(Tab t)
    {
        int before = _tabs.Count;
        OpenNewTab(t.Private);
        if (_tabs.Count > before) PlaceRightOf(_tabs[^1], t);
    }

    void Duplicate(Tab t)
    {
        if (t.Url.Length == 0) { NewTabRightOf(t); return; }
        var nt = NewTab(t.Url, activate: true, isPrivate: t.Private, group: t.Group);
        nt.Title = t.Title;
        nt.Favicon = t.Favicon;
        nt.RestoredBack = TabHistory.Combine(t.RestoredBack, t.History.Back);
        PlaceRightOf(nt, t);
    }

    void CloseMany(IEnumerable<Tab> tabs)
    {
        foreach (var x in tabs.ToList()) if (_tabs.Contains(x)) CloseTab(x);
        if (_overview.Visibility == Visibility.Visible) FillCards();
    }

    // ───────── reopening closed tabs (with their place and their Back pages) ─────────

    /// <summary>What a closing tab leaves behind (called from CloseTab): its picture and timers go.</summary>
    void ForgetTab(Tab t)
    {
        t.Closed = true;
        t.ThumbTimer?.Stop();
        t.Shot = null;
        t.ShotUrl = null;
        t.Favicon = null;
        if (_previewTab == t) HidePreview();
        if (t.Private && !_tabs.Any(x => x.Private && x != t)) _privateClosed.Clear(); // the private session is over
    }

    SavedTab ClosedRecord(Tab t) => new()
    {
        Url = t.Url, Title = t.Title, Group = t.Group, LastUsed = DateTime.Now,
        Position = _tabs.IndexOf(t),
        BackUrls = TabHistory.Combine(t.RestoredBack, t.History.Back),
    };

    /// <summary>Ctrl+Shift+T: the tab closed last (a private one only while its private session lasts).</summary>
    void ReopenLast()
    {
        if (_privateClosed.Count > 0 && (_s.RecentlyClosed.Count == 0 || _privateClosed[0].At >= _s.RecentlyClosed[0].LastUsed))
        {
            var (st, _) = _privateClosed[0];
            _privateClosed.RemoveAt(0);
            if (_overview.Visibility == Visibility.Visible) HideOverviewForNewTab();
            var t = NewTab(st.Url, activate: true, isPrivate: true);
            t.Title = st.Title;
            t.RestoredBack = st.BackUrls.ToList();
            PutBack(t, st.Position);
            return;
        }
        ReopenClosed(0);
    }

    void PutBack(Tab t, int position)
    {
        if (!_tabs.Remove(t)) return;
        _tabs.Insert(TabOrder.ReopenIndex(position, _tabs.Count, _tabs.Count(x => x.Pinned)), t);
        RefreshStrip();
    }

    void HideOverviewForNewTab()
    {
        _overview.Visibility = Visibility.Collapsed;
        if (!_htmlFull) _chrome.Visibility = Visibility.Visible;
    }

    /// <summary>Back with the engine's history used up: the pages from before the tab was closed (the page is replaced, no new entry).</summary>
    bool GoRestoredBack(Tab? t)
    {
        if (t is null || t.RestoredBack.Count == 0 || t.Core?.CanGoBack == true) return false;
        var url = t.RestoredBack[^1];
        t.RestoredBack.RemoveAt(t.RestoredBack.Count - 1);
        _ = ReplaceWith(t, url);
        return true;
    }

    async Task ReplaceWith(Tab t, string url)
    {
        try
        {
            if (t.Core is { } core && t.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                t.Replacing = url;
                await core.ExecuteScriptAsync("location.replace(" + JsonSerializer.Serialize(url) + ")");
                return;
            }
        }
        catch (Exception ex) { Log.Info("Restored back: " + ex.Message); }
        t.Replacing = null;
        Navigate(t, url);
    }

    static bool HasRestoredBack(Tab? t) => t is { RestoredBack.Count: > 0 };

    // ───────── a tab's menu (right-click, or touch and hold) ─────────

    async Task TabMenu(Tab t, FrameworkElement anchor)
    {
        HidePreview();
        var shown = ShownTabs();
        var items = new List<MenuItemSpec>
        {
            new(Glyph.Add, "New tab to the right", () => NewTabRightOf(t)),
            new(Glyph.Refresh, "Reload", () => { if (t.Sleeping) Activate(t); else try { t.Core?.Reload(); } catch { } }, Hint: t == _cur ? "Ctrl+R" : null),
            new(Glyph.Copy, "Duplicate", () => Duplicate(t)),
        };
        if (!t.Private)
        {
            items.Add(new(Glyph.Pin, t.Pinned ? "Unpin" : "Pin", () => TogglePin(t)));
            items.Add(new("", "Move to group…", () => _ = MoveToGroup(t)));
        }
        if (t.Core is { } core)
        {
            bool muted = false;
            try { muted = core.IsMuted; } catch { }
            items.Add(new(muted ? Glyph.Volume : Glyph.Mute, muted ? "Unmute tab" : "Mute tab", () => ToggleMute(t)));
        }
        if (SiteOf(t.Host) is { Length: > 0 } site)
            items.Add(new(SiteMuted(t.Host) ? Glyph.Volume : Glyph.Mute, SiteMuted(t.Host) ? "Unmute site" : "Mute site", () => ToggleMuteSite(t)));
        if (t.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            items.Add(new(Glyph.Copy, "Copy link", () => { try { Clipboard.SetText(t.Url); Toast("Link copied"); } catch { } }));
        items.Add(new("-", "-", null));
        items.Add(new(Glyph.Close, "Close", () => CloseTab(t), Hint: t == _cur ? "Ctrl+W" : null));
        var others = TabOrder.Others(shown, t, x => x.Pinned);
        items.Add(new(Glyph.Close, "Close other tabs", () => CloseMany(others), Enabled: others.Count > 0));
        var right = TabOrder.ToTheRight(shown, t, x => x.Pinned);
        items.Add(new(Glyph.Close, "Close tabs to the right", () => CloseMany(right), Enabled: right.Count > 0));
        bool canReopen = _s.RecentlyClosed.Count > 0 || _privateClosed.Count > 0;
        items.Add(new(Glyph.History, "Reopen closed tab", ReopenLast, Enabled: canReopen, Hint: "Ctrl+Shift+T"));
        await Menu(t.Title.Length > 0 ? t.Title : HostOf(t.Url) is { Length: > 0 } h ? h : "New tab", items, anchor);
    }

    // ───────── keyboard: Chrome's tab shortcuts ─────────

    static TabKey ToTabKey(Key k) => k switch
    {
        Key.T => TabKey.T,
        Key.W => TabKey.W,
        Key.F4 => TabKey.F4,
        Key.Tab => TabKey.Tab,
        Key.PageUp => TabKey.PageUp,
        Key.PageDown => TabKey.PageDown,
        >= Key.D1 and <= Key.D9 => TabKey.D1 + (k - Key.D1),
        >= Key.NumPad1 and <= Key.NumPad9 => TabKey.D1 + (k - Key.NumPad1),
        _ => TabKey.Other,
    };

    /// <summary>Tab shortcuts (Chrome's), in both layouts. Called first from OnKey; true when handled.</summary>
    bool TabShortcutKey(Key key, ModifierKeys mods)
    {
        if (Sheets.IsOpen || _menu.IsOpen || _overview.Visibility == Visibility.Visible) return false;
        var (cmd, digit) = TabShortcuts.Map(ToTabKey(key), mods.HasFlag(ModifierKeys.Control), mods.HasFlag(ModifierKeys.Shift), mods.HasFlag(ModifierKeys.Alt));
        if (cmd == TabCommand.None) return false;
        var shown = ShownTabs();
        int i = _cur is null ? -1 : shown.IndexOf(_cur);
        switch (cmd)
        {
            case TabCommand.NewTab: OpenNewTab(false); break;
            case TabCommand.CloseTab: if (_cur is not null) CloseTab(_cur); break;
            case TabCommand.ReopenClosed: ReopenLast(); break;
            case TabCommand.Next or TabCommand.Previous:
                if (shown.Count > 1) Activate(shown[TabOrder.Cycle(i, shown.Count, cmd == TabCommand.Next ? 1 : -1)]);
                break;
            case TabCommand.GoTo:
                if (TabOrder.DigitTarget(digit, shown.Count) is var at and >= 0) Activate(shown[at]);
                break;
            case TabCommand.MoveLeft or TabCommand.MoveRight:
                if (_cur is not null && i >= 0) MoveTab(_cur, i + (cmd == TabCommand.MoveRight ? 1 : -1));
                break;
        }
        if (_editing && cmd is not (TabCommand.NewTab or TabCommand.CloseTab or TabCommand.ReopenClosed)) EndEdit();
        return true;
    }

    // ───────── settings ─────────

    /// <summary>Settings › Tab layout: the strip under the address bar, or only the tab button (the grid).</summary>
    void TabLayoutSetting(Panel body)
    {
        var l = Ui.Text("Tab layout", 15);
        l.Margin = new Thickness(0, 14, 0, 6);
        body.Children.Add(l);
        var chips = new ChoiceChips(new[] { "Tab strip", "Tab button (grid)" }, (int)_s.TabLayout);
        chips.SelectionChanged += i =>
        {
            _s.TabLayout = (BrowserTabLayout)i;
            _saveQuietly();
            ApplyTabLayout();
        };
        AutomationProperties.SetName(chips, "Tab layout");
        body.Children.Add(chips);
        var hint = Ui.Text("Tab strip: your tabs in a row under the address bar, like Chrome and Firefox (the grid button at its end shows them all). Tab button: the tabs button in the bar opens the grid of tabs.", 12, Theme.SubText, wrap: true);
        hint.Margin = new Thickness(0, 4, 0, 0);
        body.Children.Add(hint);
    }
}
