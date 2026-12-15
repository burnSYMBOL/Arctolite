using System.Net.Http;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Arctolite.Core.Apps.Browser;
using Arctolite.Services;
using Arctolite.Services.Browser;

namespace Arctolite.UI.Browser;

/// <summary>
/// The address bar as an omnibox: suggestions from history, bookmarks and open tabs ranked by Core's Omnibox
/// (match quality × frecency), "Switch to this tab", inline completion of sites you visit, search shortcuts ("yt cats"),
/// paste and go, the engine's own suggestions (only when turned on, cached, never from private tabs), and keyboard
/// control (↑/↓, Enter, Alt+Enter for a new tab, Shift+Delete to forget a history entry). Rows are big touch targets.
/// </summary>
public sealed partial class BrowserWindow
{
    sealed record OmniRow(OmniKind Kind, string Title, string Url, string Glyph, string? Badge, Action Open, Action? OpenInTab, FrameworkElement Element);

    readonly List<OmniRow> _omniRows = new();
    int _omniSel = -1;
    bool _omniSetting, _omniDeleting;
    List<OmniCandidate>? _omniCache;
    readonly Dictionary<string, Tab> _omniTabs = new();
    static readonly HttpClient SuggestHttp = MakeSuggestHttp();
    static readonly Dictionary<string, List<string>> SuggestCache = new();
    readonly System.Windows.Threading.DispatcherTimer _suggestTimer = new() { Interval = TimeSpan.FromMilliseconds(180) };
    string _suggestFor = "";
    int _suggestGen;

    void HookOmnibox()
    {
        _address.PreviewKeyDown += OmniKey;
        _address.IsVisibleChanged += (_, _) => { if (!_address.IsVisible) { _omniCache = null; _omniRows.Clear(); _omniSel = -1; _suggestTimer.Stop(); } };
        _suggestTimer.Tick += (_, _) => { _suggestTimer.Stop(); _ = FetchSuggestions(_suggestFor); };
    }

    static HttpClient MakeSuggestHttp()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
        try { h.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) ArctoliteBrowser"); } catch { }
        return h;
    }

    /// <summary>What a typed line opens (Go): a search shortcut, an address or a search.</summary>
    string ResolveTyped(string text) => _s.SearchKeywords ? Omnibox.Resolve(text, _s.Search) : Omnibox.ToUrl(text) ?? Omnibox.SearchUrl(_s.Search, text);

    /// <summary>The part the user typed (an inline completion is the selected tail after it).</summary>
    string TypedText()
    {
        var full = _address.Text;
        if (_address.SelectionLength > 0 && _address.SelectionStart > 0 && _address.SelectionStart + _address.SelectionLength == full.Length) return full[.._address.SelectionStart];
        return full;
    }

    void OmniKey(object sender, KeyEventArgs e)
    {
        var mods = Keyboard.Modifiers;
        _omniDeleting = e.Key is Key.Back or Key.Delete;
        switch (e.Key)
        {
            case Key.Down when _omniRows.Count > 0: Select(Math.Min(_omniRows.Count - 1, _omniSel + 1)); e.Handled = true; break;
            case Key.Up when _omniRows.Count > 0: Select(Math.Max(-1, _omniSel - 1)); e.Handled = true; break;
            case Key.Enter when mods.HasFlag(ModifierKeys.Alt) || e.SystemKey == Key.Enter:
            {
                var url = _omniSel >= 0 ? _omniRows[_omniSel].Url : ResolveTyped(_address.Text);
                e.Handled = true;
                if (_address.Text.Trim().Length == 0 && _omniSel < 0) break;
                EndEdit();
                NewTab(url, isPrivate: _cur?.Private == true);
                break;
            }
            case Key.Enter when _omniSel >= 0: e.Handled = true; _omniRows[_omniSel].Open(); break;
            case Key.Delete when mods.HasFlag(ModifierKeys.Shift) && _omniSel >= 0 && _omniRows[_omniSel].Kind == OmniKind.History:
            {
                var url = _omniRows[_omniSel].Url;
                BrowserData.Shared.History.RemoveAll(h => h.Url == url);
                BrowserData.Shared.SaveSoon();
                _omniCache = null;
                e.Handled = true;
                ShowOmnibox();
                Toast("Removed from history");
                break;
            }
            case Key.V when mods == (ModifierKeys.Control | ModifierKeys.Shift): e.Handled = true; PasteAndGo(); break;
        }
    }

    void Select(int i)
    {
        _omniSel = i;
        for (int k = 0; k < _omniRows.Count; k++)
            if (_omniRows[k].Element is Border b) b.Background = k == i ? _pillFill : Brushes.Transparent;
        if (i >= 0) _omniRows[i].Element.BringIntoView();
    }

    void PasteAndGo()
    {
        string? clip = null;
        try { if (Clipboard.ContainsText()) clip = Clipboard.GetText(); } catch { }
        var url = _s.SearchKeywords ? Omnibox.PasteAndGo(clip, _s.Search) : clip is null ? null : ResolveTyped(clip.Replace('\n', ' ').Replace('\r', ' '));
        if (url is null) { Toast("Nothing to paste."); return; }
        if (_editing) EndEdit();
        Navigate(_cur ?? NewTab(null), url);
    }

    /// <summary>Rebuilds the suggestions for what's typed (the address box's TextChanged, and when editing starts).</summary>
    void ShowOmnibox()
    {
        if (_omniSetting) return;
        _suggest.Children.Clear();
        _omniRows.Clear();
        _omniSel = -1;
        var typed = TypedText();
        var text = typed.Trim();
        bool deleting = _omniDeleting;
        _omniDeleting = false;

        if (text.Length == 0 || _address.SelectionLength == _address.Text.Length && _address.Text.Length > 0)
        {
            // Nothing typed yet (or the old address all selected): paste and go, if there's something to paste.
            string? clip = null;
            try { if (Clipboard.ContainsText()) clip = Clipboard.GetText(); } catch { }
            if (!string.IsNullOrWhiteSpace(clip) && clip.Length < 2000 && clip.Trim() != _cur?.Url)
            {
                var c = clip.Trim().Replace('\n', ' ').Replace('\r', ' ');
                var go = ResolveTyped(c);
                AddRow(OmniKind.Url, "Paste and go", c.Length > 90 ? c[..90] + "…" : c, Glyph.Copy, null, () => { EndEdit(); Navigate(_cur ?? NewTab(null), go); }, null, go);
            }
            if (text.Length == 0) { Finish(); return; }
        }

        // 1. What Enter does: a shortcut search, an address, or a search.
        if (_s.SearchKeywords && Omnibox.ResolveKeyword(text) is { } k)
            AddRow(OmniKind.Keyword, $"Search {k.keyword.Name} for “{text[(text.IndexOf(' ') + 1)..].Trim()}”", k.keyword.Keyword + " — search shortcut", Glyph.Search, null, () => Go(text), null, k.url);
        else if (Omnibox.ToUrl(text) is { } url)
            AddRow(OmniKind.Url, Omnibox.Strip(url), "Go to this address", Glyph.Globe, null, () => Go(text), null, url);
        else
            AddRow(OmniKind.Search, text, "Search with " + Omnibox.EngineName(_s.Search), Glyph.Search, null, () => Go(text), null, Omnibox.SearchUrl(_s.Search, text));

        // 2. History, bookmarks and open tabs.
        _omniCache ??= BrowserLibrary.Candidates();
        _omniTabs.Clear();
        var candidates = new List<OmniCandidate>(_omniCache);
        int n = 0;
        foreach (var tab in _tabs.Where(x => x != _cur && x.Private == (_cur?.Private == true) && x.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase)))
        {
            var key = "t" + n++;
            _omniTabs[key] = tab;
            candidates.Add(new OmniCandidate(tab.Title, tab.Url, 0, tab.LastUsed, false, key));
        }
        var ranked = Omnibox.Rank(text, candidates, DateTime.Now, 7);
        foreach (var m in ranked)
        {
            var u = m.Url;
            if (m.Kind == OmniKind.OpenTab && m.TabKey is { } tk && _omniTabs.TryGetValue(tk, out var target))
                AddRow(m.Kind, m.Title.Length > 0 ? m.Title : Omnibox.Strip(u), Omnibox.Strip(u), Glyph.Grid, "Switch to this tab", () => { EndEdit(); if (_tabs.Contains(target)) Activate(target); }, null, u);
            else
                AddRow(m.Kind, m.Title.Length > 0 ? m.Title : Omnibox.Strip(u), Omnibox.Strip(u), m.Kind == OmniKind.Bookmark ? Glyph.StarFill : Glyph.History, null, () => Go(u), () => { EndEdit(); NewTab(u); }, u);
        }

        // 3. Inline completion of the best page (only when typing forwards, with the caret at the end).
        if (_s.InlineAutocomplete && !deleting && typed == _address.Text && _address.CaretIndex == _address.Text.Length)
        {
            var top = ranked.FirstOrDefault(x => x.Kind == OmniKind.Bookmark || x.Kind == OmniKind.OpenTab || _omniCache.Any(c => c.Url == x.Url && c.Visits >= 2));
            if (Omnibox.InlineCompletion(typed, top) is { } done)
            {
                _omniSetting = true;
                try { _address.Text = done; _address.Select(typed.Length, done.Length - typed.Length); }
                finally { _omniSetting = false; }
            }
        }

        // 4. The engine's suggestions, when turned on (debounced; not for addresses or private tabs).
        if (_s.SearchSuggestions && _cur?.Private != true && Omnibox.ToUrl(text) is null && text.Length >= 2)
        {
            var key = (int)_s.Search + "\n" + text.ToLowerInvariant();
            if (SuggestCache.TryGetValue(key, out var cached)) AddSuggestions(text, cached);
            else { _suggestFor = text; _suggestTimer.Stop(); _suggestTimer.Start(); }
        }
        Finish();
    }

    void Finish() => _suggest.Visibility = _suggest.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

    void AddRow(OmniKind kind, string title, string sub, string glyph, string? badge, Action open, Action? openInTab, string url)
    {
        var row = new Border { MinHeight = 50, CornerRadius = new CornerRadius(12), Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 0, 2), Background = Brushes.Transparent, Cursor = Cursors.Hand };
        var d = new DockPanel { LastChildFill = true };
        var icon = new TextBlock { Text = glyph, FontFamily = Theme.IconFont, FontSize = 15, Foreground = _sub, Width = 30, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(icon, Dock.Left);
        d.Children.Add(icon);
        if (badge is not null)
        {
            var b = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 4, 10, 4), Background = _pillFill, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
            b.Child = Ui.Text(badge, 12.5, BarInk, FontWeights.SemiBold);
            DockPanel.SetDock(b, Dock.Right);
            d.Children.Add(b);
        }
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var t1 = Ui.Text(title, 15, _fg, FontWeights.SemiBold);
        t1.TextTrimming = TextTrimming.CharacterEllipsis;
        texts.Children.Add(t1);
        if (sub.Length > 0 && sub != title)
        {
            var t2 = Ui.Text(sub, 12.5, _sub);
            t2.TextTrimming = TextTrimming.CharacterEllipsis;
            texts.Children.Add(t2);
        }
        d.Children.Add(texts);
        row.Child = d;
        AutomationProperties.SetName(row, (badge is not null ? badge + ": " : "") + title);
        row.MouseEnter += (_, _) => { if (_omniRows.FindIndex(r => r.Element == row) is var i && i != _omniSel) row.Background = _pillFill; };
        row.MouseLeave += (_, _) => { if (_omniRows.FindIndex(r => r.Element == row) != _omniSel) row.Background = Brushes.Transparent; };
        row.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            // Ctrl+click or middle-click style: a new tab.
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && openInTab is not null) openInTab(); else open();
        };
        _suggest.Children.Add(row);
        _omniRows.Add(new OmniRow(kind, title, url, glyph, badge, open, openInTab, row));
    }

    async Task FetchSuggestions(string text)
    {
        if (!_editing || !_s.SearchSuggestions) return;
        int gen = ++_suggestGen;
        var engine = _s.Search;
        var key = (int)engine + "\n" + text.ToLowerInvariant();
        try
        {
            var json = await SuggestHttp.GetStringAsync(Omnibox.SuggestUrl(engine, text));
            var list = await Task.Run(() => Omnibox.ParseSuggestions(json));
            lock (SuggestCache) { if (SuggestCache.Count > 300) SuggestCache.Clear(); SuggestCache[key] = list; }
            if (gen != _suggestGen || !_editing || TypedText().Trim() != text) return;
            AddSuggestions(text, list);
            Finish();
        }
        catch (Exception ex) { Log.Info("Search suggestions: " + ex.Message); }
    }

    void AddSuggestions(string text, List<string> list)
    {
        foreach (var s in list.Where(s => !s.Equals(text, StringComparison.OrdinalIgnoreCase)).Take(5))
        {
            var q = s;
            AddRow(OmniKind.Suggestion, q, "", Glyph.Search, null, () => Go(q), () => { EndEdit(); NewTab(Omnibox.SearchUrl(_s.Search, q)); }, Omnibox.SearchUrl(_s.Search, q));
        }
    }
}
