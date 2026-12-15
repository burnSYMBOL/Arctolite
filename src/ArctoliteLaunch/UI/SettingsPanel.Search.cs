using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Arctolite.Core.Search;
using Arctolite.Services;

namespace Arctolite.UI;

/// <summary>
/// Search in Settings: a box at the top of the list of pages. The index comes from the pages themselves — every
/// <c>Section</c>, <c>Row</c> (so every Toggle, Slider, Choice, Button…) and <c>Info</c> registers itself — built
/// page by page in the background (at Background priority, one page per turn) the first time you type after a page
/// changed. Results are grouped by page with the matched words highlighted; tapping one opens the page, scrolls to the
/// row and makes it glow for a moment. Matching and ranking are <see cref="SettingsSearch"/> (Core, tested).
/// </summary>
public sealed partial class SettingsPanel
{
    /// <summary>Non-null while the index is being built: rows register into it instead of <see cref="_targets"/>.</summary>
    SettingsSearch.Builder? _indexer;
    /// <summary>The rows on the page being shown, to scroll to: (kind, title, element), in order.</summary>
    readonly List<(SettingsEntryKind Kind, string Title, FrameworkElement Element)> _targets = new();
    IReadOnlyList<SettingsEntry>? _index;
    List<SettingsEntry>? _partial;
    int _indexVersion;
    bool _indexRunning;
    GlassTextBox? _searchBox;
    bool _quietSearch;

    bool Searching => _searchBox is { } b && b.Box.Text.Trim().Length > 0;

    void Register(SettingsEntryKind kind, string title, string? description, FrameworkElement element, IReadOnlyList<string>? keywords = null)
    {
        if (string.IsNullOrWhiteSpace(title)) return;
        if (_indexer is { } ix) ix.Add(title, description, kind, keywords: keywords);
        else _targets.Add((kind, title, element));
    }

    /// <summary>
    /// Things inside a sheet the row above opens (Arctolite AI's settings, Clock and date): searchable, and a result
    /// opens the page, shows the row and opens the sheet (<paramref name="items"/>' target, see <see cref="RunTarget"/>).
    /// </summary>
    void Inside(string parent, IEnumerable<(string Title, string? Target)> items)
    {
        if (_indexer is not { } ix) return;
        foreach (var (title, target) in items) ix.Add(title, null, SettingsEntryKind.SheetItem, parent, target: target);
    }

    /// <summary>
    /// The controls inside a custom-built row (the accent pickers in UI/AccentUi.cs: <see cref="SettingsExtras"/>):
    /// searchable, and a result scrolls to the row <paramref name="parent"/>.
    /// </summary>
    void Inside(string parent, IEnumerable<SettingsExtra> items)
    {
        if (_indexer is { } ix) SettingsExtras.AddTo(ix, parent, items);
    }

    // ───────── the box ─────────

    FrameworkElement BuildSearchBox()
    {
        _searchBox = new GlassTextBox("Search settings") { Margin = new Thickness(14, 18, 14, 2) };
        AutomationProperties.SetName(_searchBox.Box, "Search settings");
        var icon = Ui.Icon(Glyph.Search, 14, Theme.SubText);
        icon.HorizontalAlignment = HorizontalAlignment.Right;
        icon.VerticalAlignment = VerticalAlignment.Center;
        icon.Margin = new Thickness(0, 0, 14, 0);
        icon.IsHitTestVisible = false;
        _searchBox.Children.Add(icon);
        _searchBox.Box.Padding = new Thickness(12, 8, 34, 8);
        // Typed words in the text colour (never the accent: a black accent was unreadable on a dark look), and a
        // selection in the readable accent ink. Plain property values.
        _searchBox.Box.Foreground = Theme.Text;
        _searchBox.Box.CaretBrush = Theme.Text;
        _searchBox.Box.SelectionBrush = Theme.AccentInk;
        _searchBox.Box.TextChanged += (_, _) =>
        {
            if (_quietSearch) return;
            if (Searching) ShowResults();
            else ShowCategory(_current);
        };
        _searchBox.Box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && Searching)
            {
                e.Handled = true;
                var first = Results().FirstOrDefault();
                if (first is not null) GoTo(first.Hits[0].Entry);
            }
            else if (e.Key == Key.Down && Searching)
            {
                // Into the results (they're focusable buttons).
                e.Handled = true;
                _page.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
            }
        };
        return _searchBox;
    }

    /// <summary>Escape: clears the search first, then closes Settings.</summary>
    public void Escape()
    {
        if (Searching) ClearSearch(); else Close();
    }

    void ClearSearch(bool show = true)
    {
        if (_searchBox is null) return;
        _quietSearch = true;
        _searchBox.Box.Text = "";
        _quietSearch = false;
        if (show) ShowCategory(_current);
    }

    // ───────── the index ─────────

    void InvalidateIndex()
    {
        if (_indexer is not null) return; // building: a page built for the index doesn't count
        _index = null;
        _indexVersion++;
        _indexRunning = false;
    }

    /// <summary>Builds the index one page per dispatcher turn (Background priority), then shows the results again.</summary>
    void EnsureIndex()
    {
        if (_index is not null || _indexRunning) return;
        _indexRunning = true;
        int version = _indexVersion;
        var builder = new SettingsSearch.Builder();
        _partial = new List<SettingsEntry>();
        var names = Categories.Select(c => c.name).ToList();
        int i = 0;
        void Step()
        {
            if (version != _indexVersion || !IsOpen) { if (version == _indexVersion) _indexRunning = false; return; }
            if (i < names.Count)
            {
                IndexCategory(builder, names[i++]);
                _partial = builder.Entries.ToList();
                Dispatcher.BeginInvoke(Step, DispatcherPriority.Background);
                return;
            }
            _index = builder.Entries.ToList();
            _partial = null;
            _indexRunning = false;
            if (Searching) ShowResults();
        }
        Dispatcher.BeginInvoke(Step, DispatcherPriority.Background);
    }

    /// <summary>Runs one page's builder into a scratch panel with registration going to <paramref name="builder"/>.</summary>
    void IndexCategory(SettingsSearch.Builder builder, string name)
    {
        var real = _page;
        var preview = _centerPreview;
        _page = new StackPanel();
        _indexer = builder;
        try
        {
            builder.BeginCategory(name);
            BuildCategory(name);
        }
        catch (Exception ex) { Log.Warn($"Settings search index ({name}): " + ex.Message); }
        finally
        {
            _indexer = null;
            _page.Children.Clear();
            _page = real;
            _centerPreview = preview;
        }
    }

    IReadOnlyList<SettingsHitGroup> Results()
    {
        var entries = _index ?? (IReadOnlyList<SettingsEntry>?)_partial ?? Array.Empty<SettingsEntry>();
        var hits = SettingsSearch.Search(entries, _searchBox?.Box.Text);
        return SettingsSearch.Group(hits, Categories.Select(c => c.name).ToList());
    }

    // ───────── results ─────────

    void ShowResults()
    {
        EnsureIndex();
        _title.Text = "Search";
        foreach (var kv in _navButtons) kv.Value.SetAccent(false);
        _page.Children.Clear();
        _targets.Clear();
        var groups = Results();
        bool building = _index is null;
        if (groups.Count == 0)
        {
            var none = Ui.Text(building ? "Searching…" : $"No settings match “{_searchBox!.Box.Text.Trim()}”.", 15, Theme.SubText, wrap: true);
            none.Margin = new Thickness(6, 16, 6, 4);
            _page.Children.Add(none);
            if (!building)
            {
                var tip = Ui.Text("Try another word: “dark”, “wifi”, “ai”, “icons”, “clock”…", 13, Theme.SubText, wrap: true);
                tip.Margin = new Thickness(6, 4, 6, 4);
                _page.Children.Add(tip);
            }
            _pageScroll.ScrollToTop();
            return;
        }
        foreach (var g in groups)
        {
            var glyph = Categories.FirstOrDefault(c => c.name == g.Category).glyph ?? Glyph.Settings;
            var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4, _page.Children.Count == 0 ? 6 : 22, 0, 6) };
            head.Children.Add(Ui.Icon(glyph, 13, Theme.SubText));
            var ht = Ui.Text(g.Category.ToUpperInvariant(), 12, Theme.SubText, FontWeights.SemiBold);
            ht.Margin = new Thickness(8, 0, 0, 0);
            head.Children.Add(ht);
            _page.Children.Add(head);
            foreach (var h in g.Hits) _page.Children.Add(ResultCard(h));
        }
        _pageScroll.ScrollToTop();
    }

    FrameworkElement ResultCard(SettingsHit h)
    {
        var e = h.Entry;
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        bool note = e.Kind == SettingsEntryKind.Note;
        string title = e.Kind switch
        {
            SettingsEntryKind.Category => e.Title,
            SettingsEntryKind.Note => e.Section ?? e.Category,
            _ => e.Title,
        };
        var t = Highlighted(title, note ? Array.Empty<TextSpan>() : h.TitleSpans, 15, Theme.Text);
        text.Children.Add(t);
        var where = e.Kind switch
        {
            SettingsEntryKind.Category => "Page",
            SettingsEntryKind.Section => "Section",
            SettingsEntryKind.SheetItem => e.Parent is { } p ? $"{(e.Section is { } s1 ? s1 + " › " : "")}{p} ›" : null,
            _ => e.Section,
        };
        if (where is not null)
        {
            var w = Ui.Text(where, 12, Theme.SubText);
            w.Margin = new Thickness(0, 1, 0, 0);
            text.Children.Insert(0, w);
        }
        var body = note ? e.Title : e.Description;
        var spans = note ? h.TitleSpans : h.DescriptionSpans;
        if (!string.IsNullOrEmpty(body))
        {
            var d = Highlighted(body, spans, 12.5, Theme.SubText);
            d.TextWrapping = TextWrapping.Wrap;
            d.TextTrimming = TextTrimming.CharacterEllipsis;
            d.MaxHeight = Theme.Fs(12.5) * 1.4 * 2;
            d.Margin = new Thickness(0, 2, 0, 0);
            text.Children.Add(d);
        }
        var chevron = Ui.Icon("", 12, Theme.SubText);
        chevron.VerticalAlignment = VerticalAlignment.Center;
        chevron.Margin = new Thickness(12, 0, 0, 0);
        DockPanel.SetDock(chevron, Dock.Right);
        var dock = new DockPanel();
        dock.Children.Add(chevron);
        dock.Children.Add(text);
        var card = new Border
        {
            Background = Theme.GlassFill, BorderBrush = Theme.GlassStroke, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14),
            Padding = new Thickness(18, 10, 14, 10), Margin = new Thickness(0, 3, 0, 3), MinHeight = 52, Child = dock, Cursor = Cursors.Hand, Focusable = true,
        };
        AutomationProperties.SetName(card, $"{title}, {e.Category}");
        card.MouseEnter += (_, _) => card.Background = Theme.Hover;
        card.MouseLeave += (_, _) => card.Background = Theme.GlassFill;
        bool down = false;
        card.MouseLeftButtonDown += (_, ev) => { down = true; ev.Handled = true; };
        card.MouseLeave += (_, _) => down = false;
        card.MouseLeftButtonUp += (_, ev) => { if (!down) return; down = false; ev.Handled = true; GoTo(e); };
        card.KeyDown += (_, ev) => { if (ev.Key is Key.Enter or Key.Space) { ev.Handled = true; GoTo(e); } };
        return card;
    }

    /// <summary>A text block with the matched words in the readable accent ink and semibold.</summary>
    static TextBlock Highlighted(string text, IReadOnlyList<TextSpan> spans, double size, Brush fg)
    {
        var tb = Ui.Text("", size, fg, wrap: true);
        tb.Inlines.Clear();
        int at = 0;
        foreach (var s in spans)
        {
            if (s.Start < at || s.Start + s.Length > text.Length) continue;
            if (s.Start > at) tb.Inlines.Add(new Run(text[at..s.Start]));
            // The readable accent ink (a black accent on a dark look is near-white), as a plain property value (never in
            // a style, frozen or animated).
            tb.Inlines.Add(new Run(text.Substring(s.Start, s.Length)) { Foreground = Theme.AccentInk, FontWeight = FontWeights.SemiBold });
            at = s.Start + s.Length;
        }
        if (at < text.Length) tb.Inlines.Add(new Run(text[at..]));
        return tb;
    }

    // ───────── going to a result ─────────

    void GoTo(SettingsEntry e)
    {
        ClearSearch(show: false);
        ShowCategory(e.Category);
        if (e.Kind == SettingsEntryKind.Category) { _navButtons.GetValueOrDefault(e.Category)?.Focus(); return; }
        // Sheet items: the row that opens the sheet.
        var (kind, title, nth) = e.Kind == SettingsEntryKind.SheetItem && e.Parent is { } p ? (SettingsEntryKind.Row, p, 0) : (e.Kind, e.Title, e.Occurrence);
        Dispatcher.BeginInvoke(() =>
        {
            var el = _targets.Where(t => t.Kind == kind && t.Title == title).Select(t => t.Element).Skip(nth).FirstOrDefault()
                ?? _targets.Where(t => t.Kind == kind && t.Title == title).Select(t => t.Element).FirstOrDefault();
            if (el is null) return;
            try
            {
                _page.UpdateLayout();
                var y = el.TransformToAncestor(_page).Transform(new Point(0, 0)).Y;
                _pageScroll.ScrollToVerticalOffset(Math.Max(0, y - 24));
            }
            catch (InvalidOperationException) { el.BringIntoView(); }
            Flash(el);
            if (e.Target is { } target) Dispatcher.BeginInvoke(() => RunTarget(target), DispatcherPriority.Background);
        }, DispatcherPriority.Loaded);
    }

    /// <summary>A short accent glow round a row (its own brushes; only the overlay's opacity is animated).</summary>
    void Flash(FrameworkElement el)
    {
        if (el is Grid g)
        {
            var c = Theme.Accent;
            var fill = new SolidColorBrush(Color.FromArgb(0x30, c.R, c.G, c.B));
            var ring = new SolidColorBrush(c);
            var overlay = new Border
            {
                BorderBrush = ring, BorderThickness = new Thickness(2.5), Background = fill, CornerRadius = new CornerRadius(14),
                IsHitTestVisible = false, Opacity = 0,
            };
            g.Children.Add(overlay);
            void Remove() => g.Children.Remove(overlay);
            if (!Anim.Active) { overlay.Opacity = 1; Later(1600, Remove); return; }
            Anim.Fade(overlay, 1, 180);
            Later(1500, () => Anim.Fade(overlay, 0, 500, Remove));
            return;
        }
        if (el is TextBlock tb)
        {
            var old = tb.Foreground;
            tb.Foreground = Theme.AccentInk;
            Later(1600, () => tb.Foreground = old);
        }
    }

    void Later(int ms, Action a)
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
        timer.Tick += (_, _) => { timer.Stop(); try { a(); } catch (Exception ex) { Log.Warn("Settings search: " + ex.Message); } };
        timer.Start();
    }

    /// <summary>Opens what a sheet item lives in: "ai:&lt;section&gt;" Arctolite AI's settings at that section, "clock" the clock sheet.</summary>
    void RunTarget(string target)
    {
        try
        {
            if (target.StartsWith("ai:", StringComparison.Ordinal)) OpenAISettings(target[3..]);
            else if (target == "clock") _ = HomeClockSheet.Show(_host);
        }
        catch (Exception ex) { Log.Warn("Settings search target: " + ex.Message); }
    }

    /// <summary>Arctolite AI's settings sheet (at <paramref name="section"/>, or where it was left).</summary>
    void OpenAISettings(string? section)
    {
        if (!Core.Settings.AIGate.Enabled) { _host.Toast("Turn on Use AI features first"); return; }
        Arctolite.UI.Apps.AI.AIApp.Open(null);
        if (Arctolite.UI.Apps.AI.AIApp.Window is { } w)
            w.Dispatcher.BeginInvoke(() => { if (w.IsVisible) _ = w.ShowSettings(section); }, DispatcherPriority.ApplicationIdle);
    }
}
