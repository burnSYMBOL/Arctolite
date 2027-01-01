using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Arctolite.Core.Apps.AI;

namespace Arctolite.UI.Apps.AI;

/// <summary>Colours, sizes and callbacks a <see cref="MarkdownView"/> draws with.</summary>
public sealed class MdStyle
{
    public required AppPalette P { get; init; }
    public double Size { get; init; } = 15.5;
    /// <summary>The source for a citation number (null = not a known source: shown as plain text).</summary>
    public Func<int, AISource?> Source { get; init; } = _ => null;
    public Action<string> OpenLink { get; init; } = _ => { };
    public Action<string> Copy { get; init; } = _ => { };
    /// <summary>Code mode: Explain / Fix / Run on a code block (language, code, what). Null = no such buttons.</summary>
    public Action<string, string, CodeAction>? CodeAction { get; init; }
    /// <summary>An <c>```arctolite-action</c> block (a call to an app tool): the element to show instead of the code, or null to show the code.</summary>
    public Func<string, FrameworkElement?>? ActionBlock { get; init; }
    public FontFamily Mono { get; } = new("Cascadia Mono, Cascadia Code, Consolas, Courier New");
    /// <summary>Formulas: Cambria Math (part of Windows), else the monospace font.</summary>
    public FontFamily MathFont { get; } = new("Cambria Math, Cascadia Mono, Consolas");
    /// <summary>Readable accent for links and accents in text (never black on black): <see cref="AppPalette.AccentText"/>.</summary>
    public Brush Accent => P.AccentText;
    public Brush CodeBack => new SolidColorBrush(P.IsLight ? Color.FromArgb(0x10, 0, 0, 0) : Color.FromArgb(0x1C, 0xFF, 0xFF, 0xFF));
}

/// <summary>What a code block's buttons ask for.</summary>
public enum CodeAction { Explain, Fix, Run }

/// <summary>
/// Renders Markdown as WPF elements: headings, paragraphs with bold / italic / strikethrough / inline code / links,
/// fenced code blocks (with a copy button), bullet and numbered lists (nested), quotes, tables and rules. Citations
/// like [2] or [1, 3] become small glass chips that open the source and preview it on hover or press-and-hold.
/// <para>Made for streaming: <see cref="SetText"/> re-parses the whole text (cheap) but only rebuilds blocks whose
/// source changed, which while an answer streams is just the last one, so nothing above it flickers.</para>
/// </summary>
public sealed class MarkdownView : StackPanel
{
    readonly MdStyle _s;
    readonly List<(string key, FrameworkElement el)> _blocks = new();

    public MarkdownView(MdStyle style) { _s = style; }

    /// <summary>Forgets what's drawn (after the sources change, say) so the next <see cref="SetText"/> redraws everything.</summary>
    public void Invalidate() { _blocks.Clear(); Children.Clear(); }

    public void SetText(string markdown)
    {
        var blocks = Md.Parse(markdown);
        for (int i = 0; i < blocks.Count; i++)
        {
            var b = blocks[i];
            string key = b.Kind + "\u0001" + b.Raw;
            if (i < _blocks.Count && _blocks[i].key == key) continue;
            var el = Build(b);
            el.Margin = Spacing(b, i == 0);
            if (i < _blocks.Count) { _blocks[i] = (key, el); Children.RemoveAt(i); Children.Insert(i, el); }
            else { _blocks.Add((key, el)); Children.Add(el); }
        }
        while (_blocks.Count > blocks.Count) { _blocks.RemoveAt(_blocks.Count - 1); Children.RemoveAt(Children.Count - 1); }
    }

    static Thickness Spacing(Md.Block b, bool first)
    {
        double top = first ? 0 : b.Kind switch { Md.Kind.Heading => b.Level <= 2 ? 18 : 14, Md.Kind.Code or Md.Kind.Table or Md.Kind.Quote or Md.Kind.Math => 12, Md.Kind.Rule => 14, _ => 10 };
        return new Thickness(0, top, 0, 0);
    }

    FrameworkElement Build(Md.Block b) => b.Kind switch
    {
        Md.Kind.Heading => Heading(b),
        Md.Kind.Code when string.Equals(b.Info?.Trim(), Suite.AppTools.BlockLanguage, StringComparison.OrdinalIgnoreCase) && _s.ActionBlock?.Invoke(b.Text) is { } action => action,
        Md.Kind.Code => CodeBlock(b),
        Md.Kind.List => ListBlock(b),
        Md.Kind.Quote => Quote(b),
        Md.Kind.Table => Table(b),
        Md.Kind.Math => MathBlock(b),
        Md.Kind.Rule => new Border { Height = 1, Background = _s.P.Line, Margin = new Thickness(0, 6, 0, 6) },
        _ => Para(b.Text, _s.Size),
    };

    TextBlock Para(string text, double size, FontWeight? weight = null)
    {
        var tb = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap, FontFamily = Theme.UiFont, FontSize = Theme.Fs(size), Foreground = _s.P.Text,
            LineHeight = Theme.Fs(size) * 1.5, LineStackingStrategy = LineStackingStrategy.MaxHeight,
            FontWeight = weight ?? FontWeights.Normal,
        };
        Inlines(tb.Inlines, text);
        return tb;
    }

    FrameworkElement Heading(Md.Block b)
    {
        double size = b.Level switch { 1 => 24, 2 => 20, 3 => 17.5, _ => 16 };
        var t = Para(b.Text, size, b.Level <= 3 ? FontWeights.Bold : FontWeights.SemiBold);
        t.FontFamily = Theme.DisplayFont;
        t.LineHeight = Theme.Fs(size) * 1.3;
        AutomationProperties.SetHeadingLevel(t, b.Level switch { 1 => AutomationHeadingLevel.Level1, 2 => AutomationHeadingLevel.Level2, 3 => AutomationHeadingLevel.Level3, _ => AutomationHeadingLevel.Level4 });
        return t;
    }

    FrameworkElement CodeBlock(Md.Block b)
    {
        var code = b.Text;
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition());
        var head = new DockPanel { Margin = new Thickness(14, 4, 4, 0) };
        var lang = Ui.Text(string.IsNullOrWhiteSpace(b.Info) ? "code" : b.Info, 12.5, _s.P.SubText, FontWeights.SemiBold);
        var copy = new GlassButton(Glyph.Copy, "Copy", glyphSize: 13) { MinHeight = 40, Padding = new Thickness(12, 0, 14, 0) };
        copy.SetRest(Brushes.Transparent);
        copy.BorderThickness = new Thickness(0);
        copy.SetForeground(_s.P.SubText);
        AutomationProperties.SetName(copy, "Copy code");
        copy.Click += () =>
        {
            _s.Copy(code);
            copy.Text = "Copied";
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.6) };
            t.Tick += (_, _) => { t.Stop(); copy.Text = "Copy"; };
            t.Start();
        };
        DockPanel.SetDock(copy, Dock.Right);
        head.Children.Add(copy);
        if (_s.CodeAction is { } act && code.Trim().Length > 0)
        {
            // Code mode: right of the language, left of Copy (each a finger-sized button with its name).
            var info = b.Info ?? "";
            GlassButton Btn(string glyph, string name, string tip, CodeAction what)
            {
                var x = new GlassButton(glyph, name, glyphSize: 13) { MinHeight = 40, Padding = new Thickness(12, 0, 14, 0) };
                x.SetRest(Brushes.Transparent);
                x.BorderThickness = new Thickness(0);
                x.SetForeground(_s.P.SubText);
                x.ToolTip = tip;
                AutomationProperties.SetName(x, tip);
                x.Click += () => act(info, code, what);
                DockPanel.SetDock(x, Dock.Right);
                return x;
            }
            if (Arctolite.Core.Apps.AI.PythonSandbox.IsPython(info)) head.Children.Add(Btn(Glyph.Play, "Run", "Run this Python code (asks first)", CodeAction.Run));
            head.Children.Add(Btn(Glyph.Repair, "Fix", "Ask Arctolite AI to find and fix problems in this code", CodeAction.Fix));
            head.Children.Add(Btn(Glyph.Info, "Explain", "Ask Arctolite AI to explain this code", CodeAction.Explain));
        }
        head.Children.Add(lang);
        grid.Children.Add(head);
        var text = new TextBlock { Text = code, FontFamily = _s.Mono, FontSize = Theme.Fs(13.5), Foreground = _s.P.Text, Margin = new Thickness(14, 2, 14, 14), LineHeight = Theme.Fs(13.5) * 1.45, LineStackingStrategy = LineStackingStrategy.MaxHeight };
        var scroll = new ScrollViewer { Content = text, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, PanningMode = PanningMode.HorizontalOnly, Focusable = false };
        scroll.ManipulationBoundaryFeedback += (_, e) => e.Handled = true;
        ChatUi.ForwardWheel(scroll);
        Grid.SetRow(scroll, 1);
        grid.Children.Add(scroll);
        AutomationProperties.SetName(text, "Code: " + code);
        return new Border { Background = _s.CodeBack, BorderBrush = _s.P.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14), Child = grid };
    }

    /// <summary>
    /// A display formula ($$…$$ or \[…\]): LaTeX turned into readable Unicode maths (no renderer), centred in a
    /// maths font on a soft panel, with Copy for the original LaTeX.
    /// </summary>
    FrameworkElement MathBlock(Md.Block b)
    {
        var latex = b.Text;
        var text = new TextBlock
        {
            Text = MathText.ToUnicode(latex), FontFamily = _s.MathFont, FontSize = Theme.Fs(_s.Size + 2), Foreground = _s.P.Text,
            TextWrapping = TextWrapping.NoWrap, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(16, 12, 16, 12),
        };
        AutomationProperties.SetName(text, "Formula: " + text.Text);
        var scroll = new ScrollViewer { Content = text, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, PanningMode = PanningMode.HorizontalOnly, Focusable = false };
        scroll.ManipulationBoundaryFeedback += (_, e) => e.Handled = true;
        ChatUi.ForwardWheel(scroll);
        var grid = new Grid();
        grid.Children.Add(scroll);
        var copy = new GlassButton(Glyph.Copy, null, circle: true, glyphSize: 12) { Width = 40, Height = 40, MinWidth = 40, MinHeight = 40, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 2, 0) };
        copy.SetRest(Brushes.Transparent);
        copy.BorderThickness = new Thickness(0);
        copy.SetForeground(_s.P.SubText);
        copy.ToolTip = "Copy the formula (LaTeX)";
        AutomationProperties.SetName(copy, "Copy formula");
        copy.Click += () => _s.Copy(latex.Trim());
        grid.Children.Add(copy);
        return new Border { Background = _s.CodeBack, BorderBrush = _s.P.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14), Child = grid, ToolTip = latex.Trim() };
    }

    FrameworkElement ListBlock(Md.Block b)
    {
        var panel = new StackPanel();
        int[] counters = new int[8];
        int last = 0;
        foreach (var it in b.Items!)
        {
            int lvl = Math.Clamp(it.Level, 0, 7);
            if (lvl < last) for (int k = lvl + 1; k < counters.Length; k++) counters[k] = 0;
            last = lvl;
            string mark;
            if (it.Ordered) { counters[lvl] = it.Number > 0 && counters[lvl] == 0 ? it.Number : counters[lvl] + 1; mark = counters[lvl] + "."; }
            else mark = lvl == 0 ? "•" : lvl == 1 ? "◦" : "▪";
            var row = new Grid { Margin = new Thickness(lvl * 22, panel.Children.Count == 0 ? 0 : 6, 0, 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(it.Ordered ? 30 : 22) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            var m = Ui.Text(mark, _s.Size, it.Ordered ? _s.P.SubText : _s.P.Text, it.Ordered ? FontWeights.SemiBold : FontWeights.Normal);
            m.VerticalAlignment = VerticalAlignment.Top;
            m.HorizontalAlignment = HorizontalAlignment.Left;
            m.LineHeight = Theme.Fs(_s.Size) * 1.5;
            m.LineStackingStrategy = LineStackingStrategy.MaxHeight;
            row.Children.Add(m);
            FrameworkElement body;
            if (it.Task is { } done)
            {
                var sp = new StackPanel { Orientation = Orientation.Horizontal };
                sp.Children.Add(Ui.Icon(done ? "" : "", 15, done ? _s.P.AccentText : _s.P.SubText));
                var p = Para(it.Text, _s.Size);
                p.Margin = new Thickness(8, 0, 0, 0);
                sp.Children.Add(p);
                body = sp;
            }
            else body = Para(it.Text, _s.Size);
            Grid.SetColumn(body, 1);
            row.Children.Add(body);
            panel.Children.Add(row);
        }
        return panel;
    }

    FrameworkElement Quote(Md.Block b)
    {
        var inner = new MarkdownView(_s);
        inner.SetText(b.Text);
        foreach (var t in inner.Children.OfType<TextBlock>()) t.Foreground = _s.P.SubText;
        return new Border { BorderBrush = _s.P.AccentText, BorderThickness = new Thickness(3, 0, 0, 0), Padding = new Thickness(14, 2, 0, 2), Child = inner };
    }

    FrameworkElement Table(Md.Block b)
    {
        var rows = b.Rows!;
        int cols = rows.Max(r => r.Length);
        var grid = new Grid();
        for (int c = 0; c < cols; c++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        for (int r = 0; r < rows.Count; r++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (int c = 0; c < cols; c++)
            {
                var cellText = c < rows[r].Length ? rows[r][c] : "";
                var t = Para(cellText, _s.Size - 1, r == 0 ? FontWeights.SemiBold : null);
                t.MaxWidth = 420;
                var cell = new Border
                {
                    Child = t, Padding = new Thickness(12, 8, 12, 8), BorderBrush = _s.P.Line,
                    BorderThickness = new Thickness(0, 0, c < cols - 1 ? 1 : 0, r < rows.Count - 1 ? 1 : 0),
                    Background = r == 0 ? _s.CodeBack : Brushes.Transparent,
                };
                Grid.SetRow(cell, r);
                Grid.SetColumn(cell, c);
                grid.Children.Add(cell);
            }
        }
        var frame = new Border { Child = grid, BorderBrush = _s.P.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), HorizontalAlignment = HorizontalAlignment.Left, ClipToBounds = true };
        var scroll = new ScrollViewer { Content = frame, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, PanningMode = PanningMode.HorizontalOnly, Focusable = false };
        scroll.ManipulationBoundaryFeedback += (_, e) => e.Handled = true;
        ChatUi.ForwardWheel(scroll);
        return scroll;
    }

    // ───────── inline ─────────

    static readonly Regex CiteRx = new(@"\G\[(\d{1,2}(?:\s*[,;]\s*\d{1,2})*)\]", RegexOptions.Compiled);
    static readonly Regex LinkRx = new(@"\G\[([^\]\n]+)\]\((<[^>\n]+>|[^)\s]+)(?:\s+""[^""]*"")?\)", RegexOptions.Compiled);
    static readonly Regex UrlRx = new(@"\Ghttps?://[^\s<>()\[\]""]+", RegexOptions.Compiled);
    static readonly Regex AutoLinkRx = new(@"\G<(https?://[^>\s]+)>", RegexOptions.Compiled);

    void Inlines(InlineCollection into, string s)
    {
        var sb = new StringBuilder();
        void Flush() { if (sb.Length > 0) { into.Add(new Run(sb.ToString())); sb.Clear(); } }
        int i = 0;
        while (i < s.Length)
        {
            char c = s[i];
            if ((c == '$' || c == '\\' && i + 1 < s.Length && s[i + 1] == '(') && MathText.TryInline(s, i, out int mlen, out var latex))
            {
                Flush();
                into.Add(new Run(MathText.ToUnicode(latex)) { FontFamily = _s.MathFont, FontSize = Theme.Fs(_s.Size + 0.5), ToolTip = latex.Trim() });
                i += mlen;
                continue;
            }
            if (c == '\\' && i + 1 < s.Length && char.IsPunctuation(s[i + 1]) || c == '\\' && i + 1 < s.Length && char.IsSymbol(s[i + 1]))
            {
                sb.Append(s[i + 1]);
                i += 2;
                continue;
            }
            if (c == '`')
            {
                int ticks = 1;
                while (i + ticks < s.Length && s[i + ticks] == '`') ticks++;
                int j = s.IndexOf(new string('`', ticks), i + ticks, StringComparison.Ordinal);
                if (j > i)
                {
                    Flush();
                    var code = s[(i + ticks)..j];
                    if (code.Length > 1 && code[0] == ' ' && code[^1] == ' ') code = code[1..^1];
                    into.Add(new Run(code) { FontFamily = _s.Mono, Background = _s.CodeBack, FontSize = Theme.Fs(_s.Size - 1.5) });
                    i = j + ticks;
                    continue;
                }
            }
            if ((c == '*' || c == '_') && i + 1 < s.Length && s[i + 1] == c && (c == '*' || i == 0 || !char.IsLetterOrDigit(s[i - 1])))
            {
                int j = s.IndexOf(new string(c, 2), i + 2, StringComparison.Ordinal);
                if (j > i + 2)
                {
                    Flush();
                    var bold = new Bold();
                    Inlines(bold.Inlines, s[(i + 2)..j]);
                    into.Add(bold);
                    i = j + 2;
                    continue;
                }
            }
            if ((c == '*' || c == '_' && (i == 0 || !char.IsLetterOrDigit(s[i - 1]))) && i + 1 < s.Length && !char.IsWhiteSpace(s[i + 1]))
            {
                int j = FindItalicEnd(s, c, i + 1);
                if (j > i + 1)
                {
                    Flush();
                    var it = new Italic();
                    Inlines(it.Inlines, s[(i + 1)..j]);
                    into.Add(it);
                    i = j + 1;
                    continue;
                }
            }
            if (c == '~' && i + 1 < s.Length && s[i + 1] == '~')
            {
                int j = s.IndexOf("~~", i + 2, StringComparison.Ordinal);
                if (j > i + 2)
                {
                    Flush();
                    var span = new Span { TextDecorations = TextDecorations.Strikethrough };
                    Inlines(span.Inlines, s[(i + 2)..j]);
                    into.Add(span);
                    i = j + 2;
                    continue;
                }
            }
            if (c == '[')
            {
                var cm = CiteRx.Match(s, i);
                if (cm.Success)
                {
                    var nums = cm.Groups[1].Value.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        .Select(x => int.TryParse(x, out var n) ? n : 0).ToList();
                    var known = nums.Select(n => _s.Source(n)).ToList();
                    if (known.All(k => k is not null))
                    {
                        Flush();
                        // A space before the chip reads better than glueing it to the word.
                        if (into.LastInline is Run r && r.Text.Length > 0 && !char.IsWhiteSpace(r.Text[^1])) into.Add(new Run(" "));
                        foreach (var src in known) into.Add(new InlineUIContainer(new CitationChip(src!, _s)) { BaselineAlignment = BaselineAlignment.Center });
                        i += cm.Length;
                        continue;
                    }
                }
                var lm = LinkRx.Match(s, i);
                if (lm.Success)
                {
                    Flush();
                    var url = lm.Groups[2].Value.Trim('<', '>');
                    into.Add(Link(lm.Groups[1].Value, url));
                    i += lm.Length;
                    continue;
                }
            }
            if (c == '<')
            {
                var am = AutoLinkRx.Match(s, i);
                if (am.Success) { Flush(); into.Add(Link(am.Groups[1].Value, am.Groups[1].Value, plain: true)); i += am.Length; continue; }
            }
            if (c == 'h' && (i == 0 || char.IsWhiteSpace(s[i - 1]) || s[i - 1] is '(' or '"' or '\''))
            {
                var um = UrlRx.Match(s, i);
                if (um.Success)
                {
                    var url = um.Value.TrimEnd('.', ',', ';', ':', '!', '?', '\'', '"');
                    Flush();
                    into.Add(Link(url, url, plain: true));
                    i += url.Length;
                    continue;
                }
            }
            sb.Append(c);
            i++;
        }
        Flush();
    }

    static int FindItalicEnd(string s, char c, int from)
    {
        for (int j = from; j < s.Length; j++)
        {
            if (s[j] == '\\') { j++; continue; }
            if (s[j] == '`') { int k = s.IndexOf('`', j + 1); if (k < 0) return -1; j = k; continue; }
            if (s[j] != c) continue;
            if (j + 1 < s.Length && s[j + 1] == c) { j++; continue; } // part of ** inside
            if (char.IsWhiteSpace(s[j - 1])) continue;
            if (c == '_' && j + 1 < s.Length && char.IsLetterOrDigit(s[j + 1])) continue;
            return j;
        }
        return -1;
    }

    Inline Link(string text, string url, bool plain = false)
    {
        var h = new Hyperlink { Foreground = _s.Accent, TextDecorations = null, Cursor = Cursors.Hand, ToolTip = url, Focusable = true };
        if (plain) h.Inlines.Add(new Run(ShortUrl(text)));
        else Inlines(h.Inlines, text);
        h.Click += (_, e) => { e.Handled = true; _s.OpenLink(url); };
        h.MouseEnter += (_, _) => h.TextDecorations = TextDecorations.Underline;
        h.MouseLeave += (_, _) => h.TextDecorations = null;
        AutomationProperties.SetName(h, text);
        return h;
    }

    static string ShortUrl(string url)
    {
        var u = url.Replace("https://", "").Replace("http://", "");
        if (u.StartsWith("www.", StringComparison.Ordinal)) u = u[4..];
        return u.Length > 48 ? u[..45] + "…" : u.TrimEnd('/');
    }
}

/// <summary>A citation like [2]: a small glass chip with the number. Tap opens the page; hover or press and hold previews it.</summary>
public sealed class CitationChip : Border
{
    readonly AISource _src;
    readonly MdStyle _s;
    readonly Border _face;
    readonly DispatcherTimer _hold = new() { Interval = TimeSpan.FromMilliseconds(480) };
    bool _held;
    Point _down;

    public CitationChip(AISource src, MdStyle s)
    {
        _src = src;
        _s = s;
        // The outer border is a bigger, invisible hit area around the visible 20 px chip (about 34 × 38 for a finger);
        // the negative margin keeps the line of text laid out exactly as before.
        Background = Brushes.Transparent;
        Padding = new Thickness(7, 9, 7, 9);
        Margin = new Thickness(-5, -8, -5, -8);
        Cursor = Cursors.Hand;
        Focusable = true;
        FocusVisualStyle = null;
        var num = Ui.Text(src.Number.ToString(), 11, s.P.Text, FontWeights.SemiBold);
        num.HorizontalAlignment = HorizontalAlignment.Center;
        _face = new Border
        {
            MinWidth = 20, Height = 20, CornerRadius = new CornerRadius(10), Padding = new Thickness(5, 0, 5, 0),
            Background = new SolidColorBrush(s.P.IsLight ? Color.FromArgb(0x16, 0, 0, 0) : Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF)),
            BorderBrush = new SolidColorBrush(s.P.IsLight ? Color.FromArgb(0x20, 0, 0, 0) : Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(1), Child = num,
        };
        Child = _face;
        AutomationProperties.SetName(this, $"Source {src.Number}: {src.Title}, {src.Site}");
        ToolTip = Preview();
        ToolTipService.SetInitialShowDelay(this, 250);
        ToolTipService.SetShowDuration(this, 20000);
        ToolTipService.SetPlacement(this, PlacementMode.Top);
        _hold.Tick += (_, _) =>
        {
            _hold.Stop();
            _held = true;
            if (ToolTip is ToolTip tt) { tt.PlacementTarget = this; tt.IsOpen = true; }
        };
        MouseEnter += (_, _) => _face.Background = Theme.AccentSoft;
        MouseLeave += (_, _) => { _face.Background = new SolidColorBrush(s.P.IsLight ? Color.FromArgb(0x16, 0, 0, 0) : Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF)); _hold.Stop(); };
        KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space) { e.Handled = true; _s.OpenLink(_src.Url); } };
    }

    ToolTip Preview()
    {
        var stack = new StackPanel { MaxWidth = 340 };
        var site = new StackPanel { Orientation = Orientation.Horizontal };
        site.Children.Add(SourceBadge.Make(_src, 18));
        var siteText = Ui.Text(_src.Site, 12.5, Theme.SubText, FontWeights.SemiBold);
        siteText.Margin = new Thickness(8, 0, 0, 0);
        site.Children.Add(siteText);
        stack.Children.Add(site);
        var title = Ui.Text(_src.Title, 14.5, Theme.Text, FontWeights.SemiBold, wrap: true);
        title.Margin = new Thickness(0, 6, 0, 0);
        stack.Children.Add(title);
        if (!string.IsNullOrWhiteSpace(_src.Snippet))
        {
            var sn = Ui.Text(_src.Snippet!.Length > 240 ? _src.Snippet[..240] + "…" : _src.Snippet, 13, Theme.SubText, wrap: true);
            sn.Margin = new Thickness(0, 4, 0, 0);
            stack.Children.Add(sn);
        }
        var card = Ui.Glass(16, shadow: false);
        card.Padding = new Thickness(14, 12, 14, 12);
        card.Child = stack;
        var tt = new ToolTip { Content = card, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(0), HasDropShadow = false };
        return tt;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        e.Handled = true;
        _held = false;
        _down = e.GetPosition(this);
        _hold.Start();
        CaptureMouse();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        _hold.Stop();
        if (IsMouseCaptured) ReleaseMouseCapture();
        e.Handled = true;
        var p = e.GetPosition(this);
        bool inside = p.X >= -8 && p.Y >= -8 && p.X <= ActualWidth + 8 && p.Y <= ActualHeight + 8;
        if (_held)
        {
            // Pressed and held: the preview stays up a moment after the finger lifts.
            if (ToolTip is ToolTip tt)
            {
                var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
                t.Tick += (_, _) => { t.Stop(); tt.IsOpen = false; };
                t.Start();
            }
            return;
        }
        if (inside && (p - _down).Length < 12) _s.OpenLink(_src.Url);
    }
}

/// <summary>A site's icon: a coloured letter badge, replaced by the site's favicon once it has loaded.</summary>
public static class SourceBadge
{
    /// <summary>
    /// Fetch each cited site's own /favicon.ico (directly from that site, never through a third-party service). Off by
    /// default: then every source gets a coloured letter badge and nothing extra goes online.
    /// </summary>
    public static bool FetchIcons { get; set; }

    const int MaxIconBytes = 64 * 1024;
    static readonly Dictionary<string, Task<byte[]?>> Loads = new(StringComparer.OrdinalIgnoreCase);
    static readonly Dictionary<string, ImageSource?> Decoded = new(StringComparer.OrdinalIgnoreCase);
    static readonly System.Net.Http.HttpClient Http = MakeHttp();

    static System.Net.Http.HttpClient MakeHttp()
    {
        var h = new System.Net.Http.HttpClient(new System.Net.Http.SocketsHttpHandler { MaxAutomaticRedirections = 3, ConnectTimeout = TimeSpan.FromSeconds(4) }) { Timeout = TimeSpan.FromSeconds(6) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd(Arctolite.Core.Apps.AI.Tools.ToolHttp.UserAgent);
        return h;
    }

    public static FrameworkElement Make(AISource src, double size)
    {
        bool web = AIWindow.IsWebUrl(src.Url);
        string site = string.IsNullOrWhiteSpace(src.Site) ? (web ? Host(src.Url) : Path.GetFileName(src.Url)) : src.Site;
        var g = new Grid { Width = size, Height = size };
        if (!web)
        {
            // A document source: a document icon instead of a letter.
            g.Children.Add(new Border { CornerRadius = new CornerRadius(size * 0.28), Background = new SolidColorBrush(Color.FromRgb(0x5E, 0x5C, 0xE6)), Child = Ui.Icon(Glyph.Document, size * 0.55, Brushes.White) });
            return g;
        }
        uint h = 2166136261;
        foreach (var ch in site) h = (h ^ ch) * 16777619;
        var bg = new SolidColorBrush(Hsl(h % 360, 0.55, 0.45));
        var letter = Ui.Text(site.Length > 0 ? char.ToUpperInvariant(site[0]).ToString() : "?", size * 0.55, Brushes.White, FontWeights.Bold);
        letter.HorizontalAlignment = HorizontalAlignment.Center;
        g.Children.Add(new Border { CornerRadius = new CornerRadius(size * 0.28), Background = bg, Child = letter });
        if (FetchIcons && Uri.TryCreate(src.Url, UriKind.Absolute, out var u) && Uri.CheckHostName(u.Host) == UriHostNameType.Dns)
            _ = ShowIcon(g, u.Host.ToLowerInvariant(), size);
        return g;
    }

    /// <summary>Puts the site's icon over the letter once it's loaded (on the UI thread; failures keep the letter).</summary>
    static async Task ShowIcon(Grid g, string host, double size)
    {
        try
        {
            if (!Decoded.TryGetValue(host, out var img))
            {
                if (!Loads.TryGetValue(host, out var load)) Loads[host] = load = Task.Run(() => LoadIcon(host));
                var bytes = await load;
                if (!Decoded.TryGetValue(host, out img))
                {
                    img = Decode(bytes);
                    Decoded[host] = img;
                }
            }
            if (img is null) return;
            var image = new Image { Source = img, Width = size, Height = size, Stretch = Stretch.UniformToFill };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            image.Clip = new RectangleGeometry(new Rect(0, 0, size, size), size * 0.28, size * 0.28);
            g.Children.Add(image);
        }
        catch (Exception ex) { Arctolite.Services.Log.Warn("Site icon: " + ex.Message); }
    }

    static ImageSource? Decode(byte[]? bytes)
    {
        if (bytes is not { Length: > 0 }) return null;
        try
        {
            var bi = new System.Windows.Media.Imaging.BitmapImage();
            bi.BeginInit();
            bi.StreamSource = new MemoryStream(bytes);
            bi.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            bi.DecodePixelWidth = 64;
            bi.EndInit();
            bi.Freeze();
            return bi;
        }
        catch { return null; }
    }

    /// <summary>https://host/favicon.ico, at most 64 KB, cached for a week in the AI data folder (an empty file = none).</summary>
    static async Task<byte[]?> LoadIcon(string host)
    {
        var dir = Path.Combine(Arctolite.Services.AppHost.DataDir(AIApp.Info), "favicons");
        var file = Path.Combine(dir, host + ".ico");
        try
        {
            var fi = new FileInfo(file);
            if (fi.Exists && DateTime.UtcNow - fi.LastWriteTimeUtc < TimeSpan.FromDays(7))
                return fi.Length is > 0 and <= MaxIconBytes ? await File.ReadAllBytesAsync(file) : null;
        }
        catch { }
        byte[]? data = null;
        try
        {
            using var resp = await Http.GetAsync("https://" + host + "/favicon.ico", System.Net.Http.HttpCompletionOption.ResponseHeadersRead);
            if (resp.IsSuccessStatusCode && resp.Content.Headers.ContentLength is null or <= MaxIconBytes
                && resp.Content.Headers.ContentType?.MediaType is not ("text/html" or "text/plain"))
            {
                await using var stream = await resp.Content.ReadAsStreamAsync();
                var buf = new byte[MaxIconBytes + 1];
                int total = 0, n;
                while (total < buf.Length && (n = await stream.ReadAsync(buf.AsMemory(total))) > 0) total += n;
                if (total is > 0 and <= MaxIconBytes) data = buf[..total];
            }
        }
        catch { }
        try
        {
            Directory.CreateDirectory(dir);
            await File.WriteAllBytesAsync(file, data ?? Array.Empty<byte>());
        }
        catch { }
        return data;
    }

    public static string Host(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" ? (u.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? u.Host[4..] : u.Host) : "";

    static Color Hsl(double h, double s, double l)
    {
        double c = (1 - Math.Abs(2 * l - 1)) * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = l - c / 2;
        (double r, double g, double b) = h switch { < 60 => (c, x, 0.0), < 120 => (x, c, 0.0), < 180 => (0.0, c, x), < 240 => (0.0, x, c), < 300 => (x, 0.0, c), _ => (c, 0.0, x) };
        return Color.FromRgb((byte)((r + m) * 255), (byte)((g + m) * 255), (byte)((b + m) * 255));
    }
}

/// <summary>A small Markdown block parser (line based, forgiving with half-written text while streaming).</summary>
public static class Md
{
    public enum Kind { Para, Heading, Code, List, Quote, Table, Rule, Math }
    public sealed record Item(int Level, bool Ordered, int Number, string Text, bool? Task);
    public sealed record Block(Kind Kind, string Raw, string Text, int Level = 0, string? Info = null, List<Item>? Items = null, List<string[]>? Rows = null);

    static readonly Regex HeadingRx = new(@"^\s{0,3}(#{1,6})\s+(.*?)\s*#*\s*$");
    static readonly Regex RuleRx = new(@"^\s{0,3}([-*_])(\s*\1){2,}\s*$");
    static readonly Regex ListRx = new(@"^(\s*)([-*+•]|\d{1,3}[.)])\s+(.*)$");
    static readonly Regex TableSepRx = new(@"^\s*\|?\s*:?-{2,}:?\s*(\|\s*:?-{2,}:?\s*)*\|?\s*$");
    static readonly Regex FenceRx = new(@"^\s{0,3}(`{3,}|~{3,})\s*([\w#+.-]*)");

    public static List<Block> Parse(string text)
    {
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var blocks = new List<Block>();
        int i = 0;
        while (i < lines.Length)
        {
            var line = lines[i];
            if (string.IsNullOrWhiteSpace(line)) { i++; continue; }
            int start = i;

            var fm = FenceRx.Match(line);
            if (fm.Success)
            {
                var fence = fm.Groups[1].Value;
                i++;
                var code = new List<string>();
                while (i < lines.Length && !lines[i].TrimStart().StartsWith(fence, StringComparison.Ordinal)) code.Add(lines[i++]);
                if (i < lines.Length) i++; // the closing fence
                blocks.Add(new Block(Kind.Code, Join(lines, start, i), string.Join("\n", code).TrimEnd('\n'), Info: fm.Groups[2].Value));
                continue;
            }
            if (MathText.IsBlockStart(line, out var sameLine, out var close))
            {
                if (sameLine is not null)
                {
                    i++;
                    blocks.Add(new Block(Kind.Math, line, sameLine.Trim()));
                    continue;
                }
                // Until the closing marker (or the end, while it streams).
                var open = line.Trim();
                var body = new List<string> { open[2..] };
                i++;
                while (i < lines.Length)
                {
                    var l = lines[i++];
                    int end = l.IndexOf(close, StringComparison.Ordinal);
                    if (end >= 0) { body.Add(l[..end]); break; }
                    body.Add(l);
                }
                blocks.Add(new Block(Kind.Math, Join(lines, start, i), string.Join("\n", body).Trim()));
                continue;
            }
            var hm = HeadingRx.Match(line);
            if (hm.Success)
            {
                i++;
                blocks.Add(new Block(Kind.Heading, line, hm.Groups[2].Value, hm.Groups[1].Value.Length));
                continue;
            }
            if (RuleRx.IsMatch(line))
            {
                i++;
                blocks.Add(new Block(Kind.Rule, line, ""));
                continue;
            }
            if (line.Contains('|') && i + 1 < lines.Length && TableSepRx.IsMatch(lines[i + 1]) && lines[i + 1].Contains('-'))
            {
                var rows = new List<string[]> { Cells(line) };
                i += 2;
                while (i < lines.Length && lines[i].Contains('|') && !string.IsNullOrWhiteSpace(lines[i])) rows.Add(Cells(lines[i++]));
                blocks.Add(new Block(Kind.Table, Join(lines, start, i), "", Rows: rows));
                continue;
            }
            if (line.TrimStart().StartsWith('>'))
            {
                var q = new List<string>();
                while (i < lines.Length && lines[i].TrimStart().StartsWith('>'))
                {
                    var t = lines[i++].TrimStart()[1..];
                    q.Add(t.StartsWith(' ') ? t[1..] : t);
                }
                blocks.Add(new Block(Kind.Quote, Join(lines, start, i), string.Join("\n", q)));
                continue;
            }
            if (ListRx.IsMatch(line))
            {
                var items = new List<Item>();
                int baseIndent = Indent(line);
                var indents = new List<int>();
                while (i < lines.Length)
                {
                    var l = lines[i];
                    var lm = ListRx.Match(l);
                    if (lm.Success && !RuleRx.IsMatch(l))
                    {
                        int ind = Indent(l);
                        // Levels from the indents seen so far (2, 3 or 4 spaces per level all work).
                        while (indents.Count > 0 && indents[^1] > ind) indents.RemoveAt(indents.Count - 1);
                        if (indents.Count == 0 || indents[^1] < ind) indents.Add(ind);
                        int level = Math.Max(0, indents.Count - 1);
                        if (ind <= baseIndent) { level = 0; indents.Clear(); indents.Add(ind); }
                        var marker = lm.Groups[2].Value;
                        bool ordered = char.IsDigit(marker[0]);
                        int number = ordered && int.TryParse(marker.TrimEnd('.', ')'), out var n) ? n : 0;
                        var body = lm.Groups[3].Value;
                        bool? task = null;
                        if (body.StartsWith("[ ] ", StringComparison.Ordinal)) { task = false; body = body[4..]; }
                        else if (body.StartsWith("[x] ", StringComparison.OrdinalIgnoreCase)) { task = true; body = body[4..]; }
                        items.Add(new Item(level, ordered, number, body, task));
                        i++;
                        continue;
                    }
                    if (string.IsNullOrWhiteSpace(l))
                    {
                        // A blank line inside a list: keep going only if another item follows.
                        int k = i + 1;
                        while (k < lines.Length && string.IsNullOrWhiteSpace(lines[k])) k++;
                        if (k < lines.Length && ListRx.IsMatch(lines[k]) && Indent(lines[k]) >= baseIndent) { i = k; continue; }
                        break;
                    }
                    // A continuation line (lazy or indented) joins the last item.
                    if (items.Count > 0 && (Indent(l) > baseIndent || !IsBlockStart(l)))
                    {
                        var last = items[^1];
                        items[^1] = last with { Text = last.Text + " " + l.Trim() };
                        i++;
                        continue;
                    }
                    break;
                }
                blocks.Add(new Block(Kind.List, Join(lines, start, i), "", Items: items));
                continue;
            }
            // A paragraph: until a blank line or the start of another block.
            var para = new List<string>();
            while (i < lines.Length && !string.IsNullOrWhiteSpace(lines[i]) && (para.Count == 0 || !IsBlockStart(lines[i])))
            {
                // Setext headings ("Title" over "===").
                if (para.Count > 0 && Regex.IsMatch(lines[i], @"^\s{0,3}(=+|-{2,})\s*$")) { break; }
                // A table straight after a paragraph line (no blank line between).
                if (para.Count > 0 && lines[i].Contains('|') && i + 1 < lines.Length && TableSepRx.IsMatch(lines[i + 1]) && lines[i + 1].Contains('-')) break;
                para.Add(lines[i++].Trim());
            }
            if (i < lines.Length && para.Count > 0 && Regex.IsMatch(lines[i], @"^\s{0,3}(=+|-{2,})\s*$"))
            {
                int lvl = lines[i].Trim()[0] == '=' ? 1 : 2;
                i++;
                blocks.Add(new Block(Kind.Heading, Join(lines, start, i), string.Join(" ", para), lvl));
                continue;
            }
            // A hard line break: two spaces at the end, or a backslash. Otherwise lines join with a space.
            var sb = new StringBuilder();
            for (int k = 0; k < para.Count; k++)
            {
                if (k > 0) sb.Append(lines[start + k - 1].EndsWith("  ", StringComparison.Ordinal) || para[k - 1].EndsWith('\\') ? "\n" : " ");
                sb.Append(para[k].TrimEnd('\\'));
            }
            blocks.Add(new Block(Kind.Para, Join(lines, start, i), sb.ToString()));
        }
        return blocks;
    }

    static bool IsBlockStart(string l) =>
        FenceRx.IsMatch(l) || MathText.IsBlockStart(l, out _, out _) || HeadingRx.IsMatch(l) || ListRx.IsMatch(l) || l.TrimStart().StartsWith('>') || l.Trim() is "---" or "***" or "___";

    static int Indent(string l)
    {
        int n = 0;
        foreach (var c in l) { if (c == ' ') n++; else if (c == '\t') n += 4; else break; }
        return n;
    }

    static string[] Cells(string line)
    {
        var t = line.Trim();
        if (t.StartsWith('|')) t = t[1..];
        if (t.EndsWith('|') && !t.EndsWith("\\|", StringComparison.Ordinal)) t = t[..^1];
        return Regex.Split(t, @"(?<!\\)\|").Select(c => c.Trim().Replace("\\|", "|")).ToArray();
    }

    static string Join(string[] lines, int from, int to) => string.Join("\n", lines, from, Math.Max(0, to - from));

    /// <summary>Plain text for speaking or copying: no Markdown marks, no citation numbers.</summary>
    public static string Plain(string markdown, bool keepCitations = false)
    {
        var sb = new StringBuilder();
        foreach (var b in Parse(markdown))
        {
            switch (b.Kind)
            {
                case Kind.Code: sb.Append(b.Text).Append("\n\n"); break;
                case Kind.Math: sb.Append(MathText.ToUnicode(b.Text)).Append("\n\n"); break;
                case Kind.Rule: break;
                case Kind.List:
                    foreach (var it in b.Items!) sb.Append(InlinePlain(it.Text, keepCitations)).Append(".\n");
                    sb.Append('\n');
                    break;
                case Kind.Table:
                    foreach (var r in b.Rows!) sb.Append(string.Join(", ", r.Select(c => InlinePlain(c, keepCitations)))).Append(".\n");
                    sb.Append('\n');
                    break;
                case Kind.Quote: sb.Append(Plain(b.Text, keepCitations)).Append('\n'); break;
                case Kind.Heading: sb.Append(InlinePlain(b.Text, keepCitations)).Append(".\n\n"); break;
                default: sb.Append(InlinePlain(b.Text, keepCitations)).Append("\n\n"); break;
            }
        }
        return sb.ToString().Trim();
    }

    static string InlinePlain(string s, bool keepCitations)
    {
        if (!keepCitations) s = Regex.Replace(s, @"\s?\[\d{1,2}(?:\s*[,;]\s*\d{1,2})*\]", "");
        s = Regex.Replace(s, @"\[([^\]]+)\]\([^)]+\)", "$1");
        s = Regex.Replace(s, @"(\*\*|__|~~|`)", "");
        s = Regex.Replace(s, @"(?<![\w*])[*_](?=\S)(.+?)(?<=\S)[*_](?![\w*])", "$1");
        return s;
    }
}
