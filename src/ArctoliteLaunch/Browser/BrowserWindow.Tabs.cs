using System.Windows;
using Arctolite.Services;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Arctolite.Core.Settings;
using Arctolite.Services.Browser;
using Microsoft.Web.WebView2.Wpf;

namespace Arctolite.UI.Browser;

/// <summary>
/// Arctolite Browser's tabs, the Safari and Edge way: tab groups (switch them at the top of the tab grid), pinned tabs
/// (always first, and always back after a restart), recently closed tabs (Ctrl+Shift+T), sleeping tabs (unused tabs
/// are frozen, then unloaded, to save memory) and closing tabs you haven't looked at for a day, a week or a month.
/// </summary>
public sealed partial class BrowserWindow
{
    /// <summary>The tab group showing ("" = Tabs, the tabs in no group).</summary>
    string _group = "";
    readonly WrapPanel _groupBar = new() { Orientation = Orientation.Horizontal };
    GlassButton? _closedBtn;
    readonly System.Windows.Threading.DispatcherTimer _tabTimer = new() { Interval = TimeSpan.FromMinutes(1) };

    /// <summary>Last time's tabs: pinned ones always, the rest when "Reopen my tabs" is on. They load when you open them.</summary>
    void RestoreTabs()
    {
        _group = _s.TabGroups.Contains(_s.CurrentGroup) ? _s.CurrentGroup : "";
        // Older versions kept only the addresses.
        var saved = _s.Tabs.Count > 0 ? _s.Tabs.ToList() : _s.OpenTabs.Select(u => new SavedTab { Url = u, LastUsed = DateTime.Now }).ToList();
        var now = DateTime.Now;
        foreach (var st in saved)
        {
            if (!st.Pinned && !_s.RestoreTabs) continue;
            if (TabRules.ShouldClose(st.LastUsed, now, _s.CloseTabsAfter, st.Pinned, current: false)) { RememberClosed(st); continue; }
            var t = NewTab(st.Url, activate: false, group: _s.TabGroups.Contains(st.Group) ? st.Group : "", sleeping: true);
            t.Title = st.Title;
            t.Pinned = st.Pinned;
            t.LastUsed = st.LastUsed;
        }
        SortPinned();
    }

    /// <summary>Pinned tabs first (each keeps its order).</summary>
    void SortPinned()
    {
        var ordered = _tabs.Where(t => t.Pinned).Concat(_tabs.Where(t => !t.Pinned)).ToList();
        _tabs.Clear();
        _tabs.AddRange(ordered);
    }

    void TogglePin(Tab t)
    {
        if (t.Private) return;
        t.Pinned = !t.Pinned;
        SortPinned();
        RememberTabs();
        RefreshStrip();
        if (_overview.Visibility == Visibility.Visible) FillCards();
        Toast(t.Pinned ? "Pinned: this tab stays first and comes back every time" : "Unpinned");
    }

    // ───────── sleeping tabs and closing old ones ─────────

    /// <summary>Opening a sleeping tab: it loads again (or just unfreezes).</summary>
    void Wake(Tab t)
    {
        if (t.Sleeping)
        {
            t.Sleeping = false;
            t.Suspended = false;
            t.Init = InitTab(t, t.Url.Length > 0 ? t.Url : null);
        }
        else if (t.Suspended)
        {
            t.Suspended = false;
            try { t.Core?.Resume(); } catch { }
        }
    }

    /// <summary>Frozen by the engine: scripts and timers stop, memory can be paged out; it wakes instantly.</summary>
    async void Suspend(Tab t)
    {
        if (t.Suspended || t == _cur || t.Core is not { } core || t.View.Visibility == Visibility.Visible) return;
        try { t.Suspended = await core.TrySuspendAsync(); }
        catch (Exception ex) { Log.Info("Sleeping tab: " + ex.Message); }
    }

    /// <summary>Unloaded: the web view is closed; the address, title and picture stay for the tab grid.</summary>
    void Discard(Tab t)
    {
        if (t == _cur || t.Sleeping || t.Private) return;
        var old = t.View;
        int at = Math.Max(0, _pages.Children.IndexOf(old));
        _pages.Children.Remove(old);
        try { old.Dispose(); } catch { }
        t.View = new WebView2 { Visibility = Visibility.Collapsed };
        _pages.Children.Insert(Math.Min(at, _pages.Children.Count), t.View);
        t.ScriptIds.Clear();
        t.Init = null;
        t.Sleeping = true;
        t.Suspended = t.Loading = t.VideoPlaying = false;
        RefreshStrip();
    }

    void StartTabTimer()
    {
        _tabTimer.Tick += (_, _) => TabTick();
        _tabTimer.Start();
        TabTick();
    }

    /// <summary>Once a minute: background tabs fall asleep, and tabs unused for too long close (Settings).</summary>
    void TabTick()
    {
        var now = DateTime.Now;
        if (_cur is { } showing) showing.LastUsed = now;
        bool closedAny = false;
        foreach (var t in _tabs.ToList())
        {
            if (t == _cur) continue;
            // 3.20.4: a tab whose download is still running never sleeps, unloads or closes (unloading it cut the
            // download off from Arctolite: it never heard the end and sat at its last megabyte).
            if (t.Core is { } tc && WebViewSleep.Downloading(tc)) { t.LastUsed = now; continue; }
            if (TabRules.ShouldClose(t.LastUsed, now, _s.CloseTabsAfter, t.Pinned, current: false) && !t.Private)
            {
                CloseTab(t);
                closedAny = true;
                continue;
            }
            bool playing = t.VideoPlaying;
            try { playing |= t.Core?.IsDocumentPlayingAudio == true; } catch { }
            switch (TabRules.SleepState(now - t.LastUsed, _s.SleepTabsMinutes, playing, t.Private, t.Loading))
            {
                case TabRules.Rest.Discard: Discard(t); break;
                case TabRules.Rest.Suspend: Suspend(t); break;
            }
        }
        if (closedAny && _overview.Visibility == Visibility.Visible) FillCards();
        RefreshStrip(); // asleep tabs look dimmer in the strip
    }

    // ───────── recently closed ─────────

    void RememberClosed(Tab t)
    {
        if (!t.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return;
        // 3.20: its place and its Back pages come back too. Private tabs: only in memory, while their private session lasts.
        if (t.Private)
        {
            _privateClosed.Insert(0, (ClosedRecord(t), DateTime.Now));
            if (_privateClosed.Count > 25) _privateClosed.RemoveRange(25, _privateClosed.Count - 25);
            return;
        }
        RememberClosed(ClosedRecord(t));
    }

    void RememberClosed(SavedTab st)
    {
        st.Pinned = false;
        _s.RecentlyClosed.RemoveAll(x => x.Url == st.Url);
        _s.RecentlyClosed.Insert(0, st);
        if (_s.RecentlyClosed.Count > 25) _s.RecentlyClosed.RemoveRange(25, _s.RecentlyClosed.Count - 25);
    }

    /// <summary>Opens a recently closed tab again, in its group (0 = the last one closed).</summary>
    void ReopenClosed(int index)
    {
        if (index < 0 || index >= _s.RecentlyClosed.Count) { Toast("No recently closed tabs."); return; }
        var st = _s.RecentlyClosed[index];
        _s.RecentlyClosed.RemoveAt(index);
        var group = _s.TabGroups.Contains(st.Group) ? st.Group : "";
        if (_overview.Visibility == Visibility.Visible) { _overview.Visibility = Visibility.Collapsed; if (!_htmlFull) _chrome.Visibility = Visibility.Visible; }
        _group = group;
        var t = NewTab(st.Url, activate: true, group: group);
        t.Title = st.Title;
        t.RestoredBack = (st.BackUrls ?? new()).ToList();
        PutBack(t, st.Position);
        RememberTabs();
        _saveQuietly();
    }

    async Task RecentlyClosedSheet()
    {
        if (_s.RecentlyClosed.Count == 0) { Toast("No recently closed tabs."); return; }
        var options = _s.RecentlyClosed.Select(c => (Glyph.History, (c.Title.Length > 0 ? c.Title : c.Url) + (c.Group.Length > 0 ? "  ·  " + c.Group : ""))).ToList();
        int i = await Sheet(() => Sheets.Pick("Recently closed tabs", options, "Ctrl+Shift+T reopens the last one."));
        if (i >= 0) ReopenClosed(i);
    }

    // ───────── tab groups ─────────

    static Border Badge(string glyph, string name)
    {
        var b = new Border
        {
            Width = 28, Height = 28, CornerRadius = new CornerRadius(14), Margin = new Thickness(0, 0, 6, 0), Background = new SolidColorBrush(Color.FromArgb(0xB0, 0x1C, 0x1C, 0x1E)),
            Child = new TextBlock { FontFamily = Theme.IconFont, Text = glyph, FontSize = 13, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        AutomationProperties.SetName(b, name);
        return b;
    }

    /// <summary>The group chips at the top of the tab grid: Tabs, each group, and + for a new one.</summary>
    void FillGroups()
    {
        _groupBar.Children.Clear();
        if (_closedBtn is not null) _closedBtn.Opacity = _s.RecentlyClosed.Count > 0 ? 1 : 0.4;
        if (_privateMode) { _groupBar.Visibility = Visibility.Collapsed; return; }
        _groupBar.Visibility = Visibility.Visible;
        void Chip(string name, string label)
        {
            int n = _tabs.Count(t => !t.Private && t.Group == name);
            var b = new GlassButton(name.Length == 0 ? "" : "", $"{label}  {n}", glyphSize: 14) { MinHeight = 44, Margin = new Thickness(0, 0, 8, 8) };
            b.SetForeground(_fg);
            b.SetAccent(name == _group);
            b.Click += () => { if (_group == name) { if (name.Length > 0) _ = GroupMenu(name, b); return; } _group = name; FillCards(); };
            b.MouseRightButtonUp += (_, e) => { if (name.Length == 0) return; e.Handled = true; _ = GroupMenu(name, b); };
            AutomationProperties.SetName(b, $"{label}, {n} tabs" + (name == _group && name.Length > 0 ? ". Tap again to rename or delete" : ""));
            _groupBar.Children.Add(b);
        }
        Chip("", "Tabs");
        foreach (var g in _s.TabGroups) Chip(g, g);
        var add = new GlassButton(Glyph.Add, "New group", glyphSize: 14) { MinHeight = 44, Margin = new Thickness(0, 0, 8, 8) };
        add.SetForeground(_fg);
        add.Click += () => _ = NewGroup(null);
        _groupBar.Children.Add(add);
    }

    /// <summary>Asks for a name and makes the group (moving <paramref name="move"/> into it, if given). Null if cancelled.</summary>
    async Task<string?> NewGroup(Tab? move)
    {
        var name = (await Sheet(() => Sheets.Prompt("New tab group", "Name (Work, Holiday, Recipes…)", "", "Create")))?.Trim();
        if (string.IsNullOrEmpty(name)) return null;
        if (name.Length > 40) name = name[..40];
        var existing = _s.TabGroups.FirstOrDefault(g => g.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (existing is null) _s.TabGroups.Add(name); else name = existing;
        if (move is not null) { move.Group = name; }
        _group = name;
        RememberTabs();
        _saveQuietly();
        if (_overview.Visibility == Visibility.Visible) FillCards();
        return name;
    }

    async Task GroupMenu(string name, FrameworkElement anchor)
    {
        await Menu(name, new List<MenuItemSpec>
        {
            new(Glyph.Rename, "Rename…", async () =>
            {
                var to = (await Sheet(() => Sheets.Prompt("Rename group", "Name", name, "Rename")))?.Trim();
                if (string.IsNullOrEmpty(to) || to == name) return;
                if (to.Length > 40) to = to[..40];
                if (_s.TabGroups.Any(g => g.Equals(to, StringComparison.OrdinalIgnoreCase))) { Toast("There's already a group called " + to); return; }
                int i = _s.TabGroups.IndexOf(name);
                if (i >= 0) _s.TabGroups[i] = to;
                foreach (var t in _tabs.Where(t => t.Group == name)) t.Group = to;
                foreach (var c in _s.RecentlyClosed.Where(c => c.Group == name)) c.Group = to;
                if (_group == name) _group = to;
                RememberTabs();
                _saveQuietly();
                FillCards();
            }),
            new(Glyph.Delete, "Delete group…", async () =>
            {
                var inGroup = _tabs.Where(t => !t.Private && t.Group == name).ToList();
                if (inGroup.Count > 0 && !await Sheet(() => Sheets.Confirm($"Delete “{name}”?", $"Its {inGroup.Count} tab{(inGroup.Count == 1 ? "" : "s")} close too. You can reopen them from Recently closed.", "Delete", danger: true))) return;
                _s.TabGroups.Remove(name);
                if (_group == name) _group = "";
                foreach (var t in inGroup) CloseTab(t);
                RememberTabs();
                _saveQuietly();
                FillCards();
            }, Danger: true),
        }, anchor);
    }

    /// <summary>A tab card's menu (touch and hold, or right-click).</summary>
    async Task CardMenu(Tab t, FrameworkElement anchor)
    {
        var items = new List<MenuItemSpec>();
        if (!t.Private)
        {
            items.Add(new(Glyph.Pin, t.Pinned ? "Unpin tab" : "Pin tab", () => TogglePin(t)));
            items.Add(new("", "Move to group…", () => _ = MoveToGroup(t)));
        }
        if (t.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            items.Add(new(Glyph.Copy, "Copy link", () => { try { Clipboard.SetText(t.Url); Toast("Link copied"); } catch { } }));
        items.Add(new(Glyph.Close, "Close tab", () => { CloseTab(t); FillCards(); }, Danger: true));
        await Menu(t.Title.Length > 0 ? t.Title : t.Url, items, anchor);
    }

    async Task MoveToGroup(Tab t)
    {
        var options = new List<(string, string)> { ("", "Tabs (no group)") };
        options.AddRange(_s.TabGroups.Select(g => ("", g)));
        options.Add((Glyph.Add, "New group…"));
        int i = await Sheet(() => Sheets.Pick("Move to group", options));
        if (i < 0) return;
        if (i == options.Count - 1) { await NewGroup(t); return; }
        t.Group = i == 0 ? "" : _s.TabGroups[i - 1];
        RememberTabs();
        RefreshStrip();
        if (_overview.Visibility == Visibility.Visible) FillCards();
        Toast("Moved to " + (t.Group.Length > 0 ? t.Group : "Tabs"));
    }
}
