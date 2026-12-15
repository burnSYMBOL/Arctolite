using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Arctolite.Core.Apps.Notes;
using ICSharpCode.AvalonEdit;

namespace Arctolite.UI.Apps.Notes;

/// <summary>Small building blocks shared by Notes' panels.</summary>
static class NotesUi
{
    /// <summary>A text field in the window's colours, with a placeholder.</summary>
    public static (Border frame, TextBox box) Field(AppPalette p, string placeholder, double width = double.NaN, bool mono = false)
    {
        var box = new TextBox
        {
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = p.Text, CaretBrush = p.Text,
            FontFamily = mono ? new FontFamily("Cascadia Mono, Consolas") : Theme.UiFont, FontSize = 15, VerticalContentAlignment = VerticalAlignment.Center,
            Padding = new Thickness(10, 0, 10, 0), MinHeight = 40, SelectionBrush = Theme.AccentBrush,
        };
        AutomationProperties.SetName(box, placeholder);
        var hint = Ui.Text(placeholder, 15, p.SubText);
        hint.Margin = new Thickness(13, 0, 10, 0);
        hint.IsHitTestVisible = false;
        box.TextChanged += (_, _) => hint.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var g = new Grid();
        g.Children.Add(hint);
        g.Children.Add(box);
        var frame = new Border { Child = g, Background = p.Card, BorderBrush = p.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Width = width, MinHeight = 44 };
        box.GotKeyboardFocus += (_, _) => frame.BorderBrush = Theme.AccentBrush;
        box.LostKeyboardFocus += (_, _) => frame.BorderBrush = p.Line;
        return (frame, box);
    }

    /// <summary>A compact text button (for find options like ".*").</summary>
    public static GlassButton TextButton(AppPalette p, string text, string name, Action act)
    {
        var b = new GlassButton(null, text) { MinWidth = 44, MinHeight = 44, Height = 44, Margin = new Thickness(4, 0, 0, 0), Padding = new Thickness(10, 0, 10, 0) };
        b.SetRest(Brushes.Transparent);
        b.SetForeground(p.Text);
        b.ToolTip = name;
        AutomationProperties.SetName(b, name);
        b.Click += act;
        return b;
    }

    /// <summary>Press-and-hold with a finger (or a right click) runs <paramref name="act"/>; the tap that follows a hold is swallowed.</summary>
    public static void OnHold(FrameworkElement e, Action act)
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(520) };
        Point start = default;
        bool held = false;
        timer.Tick += (_, _) => { timer.Stop(); held = true; act(); };
        e.TouchDown += (_, a) => { held = false; start = a.GetTouchPoint(e).Position; timer.Start(); };
        e.TouchMove += (_, a) => { if ((a.GetTouchPoint(e).Position - start).Length > 12) timer.Stop(); };
        e.TouchUp += (_, a) => { timer.Stop(); if (held) a.Handled = true; };
        e.PreviewMouseLeftButtonUp += (_, a) => { if (held && Ui.FromTouch(a)) { a.Handled = true; held = false; } };
        e.MouseRightButtonUp += (_, a) => { a.Handled = true; act(); };
    }

    /// <summary>A TextBlock with the matched characters in bold (fuzzy-search results).</summary>
    public static TextBlock Highlighted(string text, int[] positions, double size, Brush fg, Brush strong)
    {
        var tb = new TextBlock { FontSize = size, Foreground = fg, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, FontFamily = Theme.UiFont };
        var set = new HashSet<int>(positions);
        int i = 0;
        while (i < text.Length)
        {
            bool on = set.Contains(i);
            int j = i;
            while (j < text.Length && set.Contains(j) == on) j++;
            var run = new Run(text[i..j]);
            if (on) { run.FontWeight = FontWeights.Bold; run.Foreground = strong; }
            tb.Inlines.Add(run);
            i = j;
        }
        return tb;
    }
}

/// <summary>
/// The find / replace bar (Ctrl+F, Ctrl+H) above the editor: regular expressions, match case and whole word,
/// "3 of 12" count, every match highlighted, Enter / Shift+Enter for next / previous, Alt+Enter selects them all.
/// </summary>
sealed class FindBar : Border
{
    readonly TextEditor _ed;
    readonly SearchHighlighter _marks;
    readonly MultiCaret _multi;
    readonly TextBox _find, _replace;
    readonly Border _findFrame, _replaceFrame;
    readonly StackPanel _replaceRow;
    readonly GlassButton _regexB, _caseB, _wordB;
    readonly TextBlock _count;
    readonly AppPalette _p;
    bool _regex, _case, _word;
    readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(150) };

    public event Action<string>? Message;
    public event Action? Closed;
    public bool IsOpen => Visibility == Visibility.Visible;

    public FindBar(AppWindow w, TextEditor ed, SearchHighlighter marks, MultiCaret multi)
    {
        _ed = ed; _marks = marks; _multi = multi; _p = w.P;
        Visibility = Visibility.Collapsed;
        Background = _p.Bar;
        BorderBrush = _p.Line;
        BorderThickness = new Thickness(0, 0, 0, 1);
        Padding = new Thickness(10, 6, 10, 6);

        (_findFrame, _find) = NotesUi.Field(_p, "Find", mono: true);
        (_replaceFrame, _replace) = NotesUi.Field(_p, "Replace with", mono: true);
        _regexB = NotesUi.TextButton(_p, ".*", "Regular expression (Alt+R)", () => { _regex = !_regex; Refresh(); });
        _caseB = NotesUi.TextButton(_p, "Aa", "Match case (Alt+C)", () => { _case = !_case; Refresh(); });
        _wordB = NotesUi.TextButton(_p, "W", "Whole word (Alt+W)", () => { _word = !_word; Refresh(); });
        _count = Ui.Text("", 13, _p.SubText);
        _count.Margin = new Thickness(10, 0, 6, 0);
        _count.MinWidth = 70;

        var row1 = new DockPanel { LastChildFill = true };
        var right1 = new StackPanel { Orientation = Orientation.Horizontal };
        right1.Children.Add(_regexB); right1.Children.Add(_caseB); right1.Children.Add(_wordB); right1.Children.Add(_count);
        right1.Children.Add(w.IconButton("", "Previous match (Shift+Enter)", () => Find(false), 44));
        right1.Children.Add(w.IconButton("", "Next match (Enter)", () => Find(true), 44));
        right1.Children.Add(NotesUi.TextButton(_p, "All", "Select all matches (Alt+Enter)", SelectAll));
        right1.Children.Add(w.IconButton(Glyph.Close, "Close (Esc)", Close, 44));
        DockPanel.SetDock(right1, Dock.Right);
        row1.Children.Add(right1);
        row1.Children.Add(_findFrame);

        var row2 = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 6, 0, 0) };
        var right2 = new StackPanel { Orientation = Orientation.Horizontal };
        right2.Children.Add(NotesUi.TextButton(_p, "Replace", "Replace (Ctrl+Shift+H)", ReplaceOne));
        right2.Children.Add(NotesUi.TextButton(_p, "Replace All", "Replace all (Ctrl+Alt+Enter)", ReplaceAll));
        DockPanel.SetDock(right2, Dock.Right);
        row2.Children.Add(right2);
        row2.Children.Add(_replaceFrame);
        _replaceRow = new StackPanel();
        _replaceRow.Children.Add(row2);

        var all = new StackPanel();
        all.Children.Add(row1);
        all.Children.Add(_replaceRow);
        Child = all;

        _debounce.Tick += (_, _) => { _debounce.Stop(); Refresh(incremental: true); };
        _find.TextChanged += (_, _) => { _debounce.Stop(); _debounce.Start(); };
        _find.PreviewKeyDown += KeyDownInBox;
        _replace.PreviewKeyDown += KeyDownInBox;
        _ed.TextChanged += (_, _) => { if (IsOpen) { _debounce.Stop(); _debounce.Start(); } };
    }

    void KeyDownInBox(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var m = Keyboard.Modifiers;
        if (key == Key.Enter && m == ModifierKeys.Alt) { e.Handled = true; SelectAll(); }
        else if (key == Key.Enter && m == (ModifierKeys.Control | ModifierKeys.Alt)) { e.Handled = true; ReplaceAll(); }
        else if (key == Key.Enter && sender == _replace && m == ModifierKeys.None) { e.Handled = true; ReplaceOne(); }
        else if (key == Key.Enter) { e.Handled = true; Find(!m.HasFlag(ModifierKeys.Shift)); }
        else if (key == Key.Escape) { e.Handled = true; Close(); }
        else if (m == ModifierKeys.Alt && key == Key.R) { e.Handled = true; _regex = !_regex; Refresh(); }
        else if (m == ModifierKeys.Alt && key == Key.C) { e.Handled = true; _case = !_case; Refresh(); }
        else if (m == ModifierKeys.Alt && key == Key.W) { e.Handled = true; _word = !_word; Refresh(); }
    }

    /// <summary>Opens the bar (with the replace row for Ctrl+H), starting from the selected text.</summary>
    public void Open(bool replace)
    {
        Visibility = Visibility.Visible;
        _replaceRow.Visibility = replace ? Visibility.Visible : Visibility.Collapsed;
        var sel = _ed.TextArea.Selection;
        if (!sel.IsEmpty && !sel.IsMultiline) _find.Text = _regex ? Regex.Escape(sel.GetText()) : sel.GetText();
        Refresh();
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            var target = replace && _find.Text.Length > 0 ? _replace : _find;
            target.Focus();
            target.SelectAll();
        });
    }

    public void Close()
    {
        Visibility = Visibility.Collapsed;
        _marks.Pattern = null;
        _ed.TextArea.TextView.InvalidateLayer(_marks.Layer);
        _ed.TextArea.Focus();
        Closed?.Invoke();
    }

    public void Recolor(AppPalette p)
    {
        Background = p.Bar;
        BorderBrush = p.Line;
    }

    Regex? Pattern()
    {
        var text = _find.Text;
        if (text.Length == 0) return null;
        var pat = _regex ? text : Regex.Escape(text);
        if (_word) pat = @"\b(?:" + pat + @")\b";
        var opts = RegexOptions.Multiline | RegexOptions.CultureInvariant;
        if (!_case) opts |= RegexOptions.IgnoreCase;
        try { return new Regex(pat, opts, TimeSpan.FromSeconds(1)); }
        catch (ArgumentException) { return null; }
    }

    void Refresh(bool incremental = false)
    {
        _regexB.SetAccent(_regex); _caseB.SetAccent(_case); _wordB.SetAccent(_word);
        var re = Pattern();
        bool bad = re is null && _find.Text.Length > 0;
        _findFrame.BorderBrush = bad ? Theme.Danger : _find.IsKeyboardFocused ? Theme.AccentBrush : _p.Line;
        _marks.Pattern = re;
        _ed.TextArea.TextView.InvalidateLayer(_marks.Layer);
        UpdateCount(re);
        // Typing in the box jumps to the first match from where you started (Sublime's incremental find).
        if (incremental && re is not null)
        {
            var sel = _ed.TextArea.Selection;
            int from = sel.IsEmpty ? _ed.CaretOffset : sel.SurroundingSegment.Offset;
            var m = Next(re, from, true);
            if (m is not null) Select(m);
        }
    }

    void UpdateCount(Regex? re)
    {
        if (re is null) { _count.Text = _find.Text.Length > 0 ? "No results" : ""; return; }
        try
        {
            var text = _ed.Document.Text;
            int n = 0, current = 0;
            var sel = _ed.TextArea.Selection;
            int selStart = sel.IsEmpty ? -1 : sel.SurroundingSegment.Offset;
            for (var m = re.Match(text); m.Success && n < 100_000; m = m.Length == 0 ? re.Match(text, Math.Min(text.Length, m.Index + 1)) : m.NextMatch())
            {
                if (m.Length == 0) { if (m.Index >= text.Length) break; continue; }
                n++;
                if (m.Index == selStart) current = n;
            }
            _count.Text = n == 0 ? "No results" : current > 0 ? $"{current} of {n}" : n == 1 ? "1 match" : $"{n:N0} matches";
        }
        catch (RegexMatchTimeoutException) { _count.Text = "Too slow"; }
    }

    Match? Next(Regex re, int from, bool forward)
    {
        var text = _ed.Document.Text;
        try
        {
            if (forward)
            {
                var m = re.Match(text, Math.Clamp(from, 0, text.Length));
                while (m.Success && m.Length == 0) m = m.Index < text.Length ? re.Match(text, m.Index + 1) : Match.Empty;
                if (m.Success) return m;
                m = re.Match(text, 0);
                while (m.Success && m.Length == 0) m = m.Index < text.Length ? re.Match(text, m.Index + 1) : Match.Empty;
                return m.Success ? m : null;
            }
            Match? last = null, lastAny = null;
            foreach (Match m in re.Matches(text))
            {
                if (m.Length == 0) continue;
                if (m.Index < from) last = m;
                lastAny = m;
            }
            return last ?? lastAny;
        }
        catch (RegexMatchTimeoutException) { Message?.Invoke("The search took too long."); return null; }
    }

    void Select(Match m)
    {
        _ed.Select(m.Index, m.Length);
        var loc = _ed.Document.GetLocation(m.Index);
        _ed.ScrollTo(loc.Line, loc.Column);
    }

    /// <summary>Next (or previous) match after the selection, wrapping round.</summary>
    public void Find(bool forward)
    {
        var re = Pattern();
        if (re is null) { if (!IsOpen) Open(false); return; }
        var sel = _ed.TextArea.Selection;
        int from = forward ? (sel.IsEmpty ? _ed.CaretOffset : sel.SurroundingSegment.EndOffset) : (sel.IsEmpty ? _ed.CaretOffset : sel.SurroundingSegment.Offset);
        var m = Next(re, from, forward);
        if (m is null) { _count.Text = "No results"; return; }
        Select(m);
        UpdateCount(re);
    }

    void ReplaceOne()
    {
        var re = Pattern();
        if (re is null) return;
        var sel = _ed.TextArea.Selection;
        if (!sel.IsEmpty)
        {
            var seg = sel.SurroundingSegment;
            var text = _ed.Document.Text;
            var m = re.Match(text, seg.Offset);
            if (m.Success && m.Index == seg.Offset && m.Length == seg.Length)
            {
                var with = _regex ? m.Result(_replace.Text) : _replace.Text;
                _ed.Document.Replace(seg.Offset, seg.Length, with);
                _ed.CaretOffset = seg.Offset + with.Length;
            }
        }
        Find(true);
    }

    void ReplaceAll()
    {
        var re = Pattern();
        if (re is null) return;
        var text = _ed.Document.Text;
        List<Match> matches;
        try { matches = re.Matches(text).Where(m => m.Length > 0).ToList(); }
        catch (RegexMatchTimeoutException) { Message?.Invoke("The search took too long."); return; }
        if (matches.Count == 0) { Message?.Invoke("Nothing to replace."); return; }
        var doc = _ed.Document;
        doc.BeginUpdate();
        try
        {
            for (int i = matches.Count - 1; i >= 0; i--)
            {
                var m = matches[i];
                doc.Replace(m.Index, m.Length, _regex ? m.Result(_replace.Text) : _replace.Text);
            }
        }
        finally { doc.EndUpdate(); }
        Message?.Invoke(matches.Count == 1 ? "Replaced 1 match" : $"Replaced {matches.Count:N0} matches");
        Refresh();
    }

    void SelectAll()
    {
        var re = Pattern();
        if (re is null) return;
        List<(int, int)> ranges;
        try { ranges = re.Matches(_ed.Document.Text).Where(m => m.Length > 0).Take(5000).Select(m => (m.Index, m.Index + m.Length)).ToList(); }
        catch (RegexMatchTimeoutException) { return; }
        if (ranges.Count == 0) return;
        _multi.SetSelections(ranges);
        Close();
        Message?.Invoke(ranges.Count == 1 ? "1 selection" : $"{ranges.Count:N0} selections");
    }
}

/// <summary>One row in Goto Anything or the Command Palette.</summary>
sealed record QuickItem(string Glyph, string Title, string? Detail, string? Hint, Action<string> Run, string? MatchText = null);

/// <summary>
/// The quick panel at the top of the window, used for Goto Anything (Ctrl+P: files) and the Command Palette
/// (Ctrl+Shift+P): type to fuzzy-filter, ↑/↓ and Enter (or tap) to pick, Esc to close.
/// </summary>
sealed class QuickPanel : Grid
{
    readonly Border _card;
    readonly TextBox _box;
    readonly StackPanel _list = new();
    readonly ScrollViewer _scroll;
    readonly TextBlock _empty;
    AppPalette _p;
    Func<string, IReadOnlyList<QuickItem>>? _source;
    List<(QuickItem item, int[] pos)> _shown = new();
    int _sel;
    bool _lineSuffix;
    IInputElement? _returnFocus;

    public bool IsOpen => Visibility == Visibility.Visible;

    public QuickPanel(AppPalette p)
    {
        _p = p;
        Visibility = Visibility.Collapsed;
        Background = Brushes.Transparent;
        var dim = new Border { Background = new SolidColorBrush(Color.FromArgb(0x30, 0, 0, 0)) };
        dim.MouseDown += (_, e) => { e.Handled = true; Close(); };
        dim.TouchDown += (_, e) => { e.Handled = true; Close(); };
        Children.Add(dim);

        var (frame, box) = NotesUi.Field(p, "");
        _box = box;
        _box.FontSize = 17;
        frame.Margin = new Thickness(0, 0, 0, 8);
        _scroll = new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly, MaxHeight = 460 };
        _empty = Ui.Text("No matches", 15, p.SubText);
        _empty.Margin = new Thickness(12, 10, 12, 10);
        var stack = new StackPanel();
        stack.Children.Add(frame);
        stack.Children.Add(_empty);
        stack.Children.Add(_scroll);
        _card = new Border
        {
            Child = stack, Background = p.Card, BorderBrush = p.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(16),
            Padding = new Thickness(10), Width = 640, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(16, 10, 16, 0),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 30, ShadowDepth = 8, Direction = 270, Opacity = 0.35 },
        };
        Children.Add(_card);
        SizeChanged += (_, _) => _card.Width = Math.Min(640, Math.Max(280, ActualWidth - 32));
        _box.TextChanged += (_, _) => Fill();
        _box.PreviewKeyDown += OnKey;
    }

    public void Recolor(AppPalette p)
    {
        _p = p;
        _card.Background = p.Card;
        _card.BorderBrush = p.Line;
        _box.Foreground = p.Text;
        _box.CaretBrush = p.Text;
        _empty.Foreground = p.SubText;
    }

    /// <summary>Shows the panel; <paramref name="source"/> gives the rows for what's typed.</summary>
    public void Show(string placeholder, Func<string, IReadOnlyList<QuickItem>> source, string initial = "", bool lineSuffix = false)
    {
        _source = source;
        _lineSuffix = lineSuffix;
        _returnFocus = Keyboard.FocusedElement;
        AutomationProperties.SetName(_box, placeholder);
        if (((Grid)_box.Parent).Children[0] is TextBlock hint) hint.Text = placeholder;
        Visibility = Visibility.Visible;
        _box.Text = initial;
        _box.CaretIndex = initial.Length;
        Fill();
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => _box.Focus());
    }

    public void Close()
    {
        if (!IsOpen) return;
        Visibility = Visibility.Collapsed;
        _list.Children.Clear();
        if (_returnFocus is UIElement u && u.IsVisible) u.Focus();
    }

    void Fill()
    {
        if (_source is null) return;
        var items = _source(_box.Text);
        var q = _box.Text;
        // Goto Anything: "name:42" filters on the name and goes to line 42.
        int colon = _lineSuffix ? q.LastIndexOf(':') : -1;
        if (colon >= 0) q = q[..colon];
        _shown = FuzzyMatcher.Filter(items, q.Trim(), i => i.MatchText ?? i.Title, 60)
            .Select(r => (r.item, TitlePositions(r.item, r.positions))).ToList();
        _sel = 0;
        _list.Children.Clear();
        for (int i = 0; i < _shown.Count; i++) _list.Children.Add(Row(i));
        _empty.Visibility = _shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _scroll.ScrollToTop();
        Highlight();
    }

    /// <summary>Match positions within the title (for files the match runs over the whole relative path).</summary>
    static int[] TitlePositions(QuickItem item, int[] pos)
    {
        if (item.MatchText is null) return pos;
        if (!item.MatchText.EndsWith(item.Title, StringComparison.Ordinal)) return Array.Empty<int>();
        int off = item.MatchText.Length - item.Title.Length;
        return pos.Where(p => p >= off).Select(p => p - off).ToArray();
    }

    FrameworkElement Row(int index)
    {
        var (item, pos) = _shown[index];
        var dock = new DockPanel { LastChildFill = true };
        var icon = Ui.Icon(item.Glyph, 16, _p.SubText);
        icon.Width = 28;
        DockPanel.SetDock(icon, Dock.Left);
        dock.Children.Add(icon);
        if (item.Hint is not null)
        {
            var hint = Ui.Text(item.Hint, 13, _p.SubText);
            hint.Margin = new Thickness(12, 0, 4, 0);
            DockPanel.SetDock(hint, Dock.Right);
            dock.Children.Add(hint);
        }
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(NotesUi.Highlighted(item.Title, pos, 15, _p.Text, Theme.AccentBrush));
        if (item.Detail is not null)
        {
            var d = Ui.Text(item.Detail, 12, _p.SubText);
            d.TextTrimming = TextTrimming.CharacterEllipsis;
            texts.Children.Add(d);
        }
        dock.Children.Add(texts);
        var row = new Border { Child = dock, MinHeight = 48, Padding = new Thickness(8, 4, 10, 4), CornerRadius = new CornerRadius(10), Background = Brushes.Transparent, Cursor = Cursors.Hand };
        AutomationProperties.SetName(row, item.Title);
        row.MouseEnter += (_, e) => { if (!Ui.FromTouch(e)) { _sel = index; Highlight(); } };
        row.MouseLeftButtonUp += (_, e) => { e.Handled = true; _sel = index; Accept(); };
        return row;
    }

    void Highlight()
    {
        for (int i = 0; i < _list.Children.Count; i++)
            ((Border)_list.Children[i]).Background = i == _sel ? (Brush)Theme.AccentSoft : Brushes.Transparent;
        if (_sel >= 0 && _sel < _list.Children.Count) ((FrameworkElement)_list.Children[_sel]).BringIntoView();
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down: e.Handled = true; if (_shown.Count > 0) { _sel = (_sel + 1) % _shown.Count; Highlight(); } break;
            case Key.Up: e.Handled = true; if (_shown.Count > 0) { _sel = (_sel - 1 + _shown.Count) % _shown.Count; Highlight(); } break;
            case Key.PageDown: e.Handled = true; if (_shown.Count > 0) { _sel = Math.Min(_shown.Count - 1, _sel + 8); Highlight(); } break;
            case Key.PageUp: e.Handled = true; if (_shown.Count > 0) { _sel = Math.Max(0, _sel - 8); Highlight(); } break;
            case Key.Enter: e.Handled = true; Accept(); break;
            case Key.Escape: e.Handled = true; Close(); break;
        }
    }

    void Accept()
    {
        var query = _box.Text;
        if (_sel < 0 || _sel >= _shown.Count)
        {
            // ":42" with no file picked: go to that line in the current file.
            var only = _source?.Invoke(query).FirstOrDefault(i => i.Title.StartsWith("Go to line"));
            if (only is null) return;
            Close();
            only.Run(query);
            return;
        }
        var item = _shown[_sel].item;
        Close();
        item.Run(query);
    }
}

/// <summary>
/// The side bar: quick notes at the top, then the open folder as a tree (folders first, lazily loaded; .git,
/// node_modules, bin and obj are skipped). Tap a file to open it; press and hold (or right-click) for more.
/// </summary>
sealed class SideBar : Border
{
    sealed class Node
    {
        public string Path = "";
        public bool IsDir;
        public int Depth;
        public bool Expanded;
        public List<Node>? Children;
    }

    static readonly HashSet<string> Skip = new(StringComparer.OrdinalIgnoreCase) { ".git", ".hg", ".svn", "node_modules", "bin", "obj", ".vs", ".idea", "__pycache__", ".DS_Store", "Thumbs.db" };

    readonly AppWindow _w;
    readonly StackPanel _rows = new();
    readonly ScrollViewer _scroll;
    Node? _root;
    AppPalette P => _w.P;
    bool _notesOpen = true;

    public Action<string>? OpenFile;
    public Action? NewNote, OpenFolderRequested, CloseFolderRequested;
    public Func<string, Task>? DeleteNote;
    public Action<string, IReadOnlyList<MenuItemSpec>, FrameworkElement>? ShowMenu;
    public string? Folder => _root?.Path;
    public string? ActivePath { get; set; }

    public SideBar(AppWindow w)
    {
        _w = w;
        _scroll = new ScrollViewer { Content = _rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, PanningMode = PanningMode.VerticalOnly };
        Child = _scroll;
        Padding = new Thickness(6, 6, 0, 6);
        Recolor();
    }

    public void Recolor()
    {
        Background = P.Card;
        BorderBrush = P.Line;
        BorderThickness = new Thickness(0, 0, 1, 0);
        Rebuild();
    }

    public void SetFolder(string? path)
    {
        _root = path is not null && Directory.Exists(path) ? new Node { Path = path, IsDir = true, Depth = 0, Expanded = true } : null;
        if (_root is not null) Load(_root);
        Rebuild();
    }

    /// <summary>Re-reads the open folders (after a file was added, renamed or deleted).</summary>
    public void Refresh()
    {
        if (_root is null) { Rebuild(); return; }
        var open = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Collect(Node n) { if (n.Expanded) open.Add(n.Path); foreach (var c in n.Children ?? new()) Collect(c); }
        Collect(_root);
        void Reload(Node n) { Load(n); foreach (var c in n.Children ?? new()) if (c.IsDir && open.Contains(c.Path)) { c.Expanded = true; Reload(c); } }
        Reload(_root);
        Rebuild();
    }

    static void Load(Node n)
    {
        var list = new List<Node>();
        try
        {
            var di = new DirectoryInfo(n.Path);
            foreach (var d in di.EnumerateDirectories().Where(d => !Skip.Contains(d.Name) && !d.Attributes.HasFlag(FileAttributes.Hidden)).OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase))
                list.Add(new Node { Path = d.FullName, IsDir = true, Depth = n.Depth + 1 });
            foreach (var f in di.EnumerateFiles().Where(f => !Skip.Contains(f.Name) && !f.Attributes.HasFlag(FileAttributes.Hidden)).OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase))
                list.Add(new Node { Path = f.FullName, IsDir = false, Depth = n.Depth + 1 });
        }
        catch (Exception ex) { Arctolite.Services.Log.Warn("Notes folder: " + ex.Message); }
        n.Children = list;
    }

    public void Rebuild()
    {
        _rows.Children.Clear();
        // Quick notes.
        var notes = NotesStore.AllNotesAndLocked();
        _rows.Children.Add(Header(_notesOpen ? "" : "", "NOTES", () => { _notesOpen = !_notesOpen; Rebuild(); },
            (Glyph.Add, "New note (Ctrl+Alt+N)", () => NewNote?.Invoke())));
        if (_notesOpen)
        {
            if (notes.Count == 0)
            {
                var t = Ui.Text("Tap + for a quick note. Notes save themselves.", 13, P.SubText, wrap: true);
                t.Margin = new Thickness(14, 2, 10, 8);
                _rows.Children.Add(t);
            }
            foreach (var n in notes.Take(200))
            {
                var path = n;
                if (NotesLock.IsLockedFile(n))
                {
                    // Locked: no title, no preview, no copy — just that it's there and when it changed.
                    string when;
                    try { when = File.GetLastWriteTime(n).ToString("d MMM"); } catch { when = ""; }
                    var lockedRow = Row(Glyph.Lock, "Locked note", 0, path, when);
                    lockedRow.ToolTip = "Locked note — tap to unlock";
                    lockedRow.MouseLeftButtonUp += (_, e) => { e.Handled = true; OpenFile?.Invoke(path); };
                    NotesUi.OnHold(lockedRow, () => ShowMenu?.Invoke("Locked note", new MenuItemSpec[]
                    {
                        new(Glyph.Lock, "Unlock and open", () => OpenFile?.Invoke(path)),
                        new(Glyph.Delete, "Delete note", () => DeleteNote?.Invoke(path), Danger: true),
                    }, lockedRow));
                    _rows.Children.Add(lockedRow);
                    continue;
                }
                var title = NotesStore.NoteTitle(n);
                string date;
                try { date = File.GetLastWriteTime(n).ToString("d MMM"); } catch { date = ""; }
                var row = Row("", title, 0, path, date);
                row.MouseLeftButtonUp += (_, e) => { e.Handled = true; OpenFile?.Invoke(path); };
                NotesUi.OnHold(row, () => ShowMenu?.Invoke(title, new MenuItemSpec[]
                {
                    new(Glyph.Open, "Open", () => OpenFile?.Invoke(path)),
                    new(Glyph.Copy, "Copy text", () => { try { Clipboard.SetText(File.ReadAllText(path)); } catch { } }),
                    new(Glyph.Delete, "Delete note", () => DeleteNote?.Invoke(path), Danger: true),
                }, row));
                _rows.Children.Add(row);
            }
        }

        // The folder.
        if (_root is null)
        {
            _rows.Children.Add(Header("", "FOLDER", null, (Glyph.FolderOpen, "Open folder", () => OpenFolderRequested?.Invoke())));
            var t = Ui.Text("Open a folder to see its files here, and to find them with Ctrl+P.", 13, P.SubText, wrap: true);
            t.Margin = new Thickness(14, 2, 10, 8);
            _rows.Children.Add(t);
            var open = new GlassButton(Glyph.FolderOpen, "Open Folder…") { Margin = new Thickness(10, 4, 10, 10), HorizontalAlignment = HorizontalAlignment.Left };
            open.SetForeground(P.Text);
            open.Click += () => OpenFolderRequested?.Invoke();
            _rows.Children.Add(open);
            return;
        }
        _rows.Children.Add(Header("", System.IO.Path.GetFileName(_root.Path.TrimEnd('\\', '/')).ToUpperInvariant(), null,
            (Glyph.Refresh, "Refresh", Refresh), (Glyph.Close, "Close folder", () => CloseFolderRequested?.Invoke())));
        foreach (var c in _root.Children ?? new()) AddNode(c);
    }

    void AddNode(Node n)
    {
        var glyph = n.IsDir ? (n.Expanded ? "" : "") : "";
        var row = Row(glyph, System.IO.Path.GetFileName(n.Path), n.Depth - 1, n.Path, null, n.IsDir ? (n.Expanded ? "" : "") : null);
        row.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            if (n.IsDir)
            {
                n.Expanded = !n.Expanded;
                if (n.Expanded && n.Children is null) Load(n);
                Rebuild();
            }
            else OpenFile?.Invoke(n.Path);
        };
        NotesUi.OnHold(row, () => ShowMenu?.Invoke(System.IO.Path.GetFileName(n.Path), ItemMenu(n), row));
        _rows.Children.Add(row);
        if (n.IsDir && n.Expanded) foreach (var c in n.Children ?? new()) AddNode(c);
    }

    IReadOnlyList<MenuItemSpec> ItemMenu(Node n)
    {
        var dir = n.IsDir ? n.Path : System.IO.Path.GetDirectoryName(n.Path)!;
        var list = new List<MenuItemSpec>();
        if (!n.IsDir) list.Add(new(Glyph.Open, "Open", () => OpenFile?.Invoke(n.Path)));
        list.Add(new(Glyph.Add, "New file here…", () => _ = NewFile(dir)));
        list.Add(new(Glyph.Folder, "New folder here…", () => _ = NewFolder(dir)));
        list.Add(new(Glyph.Rename, "Rename…", () => _ = Rename(n)));
        list.Add(new(Glyph.Copy, "Copy path", () => { try { Clipboard.SetText(n.Path); } catch { } }));
        list.Add(new(Glyph.FolderOpen, "Show in File Explorer", () => Reveal(n.Path)));
        list.Add(new(Glyph.Delete, "Delete", () => _ = Delete(n), Danger: true));
        return list;
    }

    public Func<string, string, string, Task<string?>>? Prompt;
    public Func<string, string, Task<bool>>? Confirm;
    public Action<string>? Toast;

    async Task NewFile(string dir)
    {
        if (Prompt is null) return;
        var name = await Prompt("New file", "File name", "");
        if (string.IsNullOrWhiteSpace(name)) return;
        var path = System.IO.Path.Combine(dir, name.Trim());
        try { if (!File.Exists(path)) { Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!); File.WriteAllText(path, ""); } }
        catch (Exception ex) { Toast?.Invoke(ex.Message); return; }
        Refresh();
        OpenFile?.Invoke(path);
    }

    async Task NewFolder(string dir)
    {
        if (Prompt is null) return;
        var name = await Prompt("New folder", "Folder name", "");
        if (string.IsNullOrWhiteSpace(name)) return;
        try { Directory.CreateDirectory(System.IO.Path.Combine(dir, name.Trim())); } catch (Exception ex) { Toast?.Invoke(ex.Message); return; }
        Refresh();
    }

    public Action<string, string>? Renamed;

    async Task Rename(Node n)
    {
        if (Prompt is null) return;
        var old = System.IO.Path.GetFileName(n.Path);
        var name = await Prompt("Rename", "New name", old);
        if (string.IsNullOrWhiteSpace(name) || name == old) return;
        var target = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(n.Path)!, name.Trim());
        try
        {
            if (n.IsDir) Directory.Move(n.Path, target);
            else File.Move(n.Path, target);
        }
        catch (Exception ex) { Toast?.Invoke(ex.Message); return; }
        Renamed?.Invoke(n.Path, target);
        Refresh();
    }

    async Task Delete(Node n)
    {
        if (Confirm is null) return;
        if (!await Confirm($"Delete {System.IO.Path.GetFileName(n.Path)}?", "It goes to the Recycle Bin, so you can get it back.")) return;
        if (!await Arctolite.Services.FileOps.RecycleAsync(new[] { n.Path }, IntPtr.Zero) && (File.Exists(n.Path) || Directory.Exists(n.Path)))
            Toast?.Invoke("Couldn't delete it.");
        Refresh();
    }

    static void Reveal(string path)
    {
        try { System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{path}\""); } catch { }
    }

    FrameworkElement Header(string chevron, string text, Action? toggle, params (string glyph, string name, Action act)[] buttons)
    {
        var dock = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 8, 4, 2), Background = Brushes.Transparent };
        foreach (var (g, name, act) in buttons.Reverse())
        {
            var b = _w.IconButton(g, name, act, 40);
            b.Margin = new Thickness(2, 0, 0, 0);
            DockPanel.SetDock(b, Dock.Right);
            dock.Children.Add(b);
        }
        var label = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        if (chevron.Length > 0) { var c = Ui.Icon(chevron, 10, P.SubText); c.Margin = new Thickness(0, 0, 6, 0); label.Children.Add(c); }
        var t = Ui.Text(text, 12, P.SubText, FontWeights.Bold);
        label.Children.Add(t);
        dock.Children.Add(label);
        if (toggle is not null) { dock.Cursor = Cursors.Hand; label.MouseLeftButtonUp += (_, e) => { e.Handled = true; toggle(); }; }
        return dock;
    }

    Border Row(string glyph, string text, int depth, string path, string? right, string? chevron = null)
    {
        bool active = ActivePath is not null && string.Equals(path, ActivePath, StringComparison.OrdinalIgnoreCase);
        var dock = new DockPanel { LastChildFill = true };
        var chev = Ui.Icon(chevron ?? "", 9, P.SubText);
        chev.Width = 16;
        DockPanel.SetDock(chev, Dock.Left);
        dock.Children.Add(chev);
        var icon = Ui.Icon(glyph, 15, P.SubText);
        icon.Width = 24;
        DockPanel.SetDock(icon, Dock.Left);
        dock.Children.Add(icon);
        if (right is not null)
        {
            var r = Ui.Text(right, 12, P.SubText);
            r.Margin = new Thickness(6, 0, 10, 0);
            DockPanel.SetDock(r, Dock.Right);
            dock.Children.Add(r);
        }
        var name = Ui.Text(text, 14, P.Text, active ? FontWeights.SemiBold : FontWeights.Normal);
        name.Margin = new Thickness(4, 0, 0, 0);
        dock.Children.Add(name);
        var row = new Border
        {
            Child = dock, MinHeight = 40, Padding = new Thickness(4 + depth * 14, 0, 0, 0), Margin = new Thickness(0, 0, 6, 0), CornerRadius = new CornerRadius(8),
            Background = active ? Theme.AccentSoft : Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = path,
        };
        AutomationProperties.SetName(row, text);
        row.MouseEnter += (_, e) => { if (!Ui.FromTouch(e) && !active) row.Background = P.CardHover; };
        row.MouseLeave += (_, _) => { if (!active) row.Background = Brushes.Transparent; };
        return row;
    }
}
