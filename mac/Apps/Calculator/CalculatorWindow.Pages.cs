using System.Globalization;
using System.Text;
using Arctolite.Core.Apps.Calculator;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Calculator;

/// <summary>The window's other pages, the sum written by hand, and what the pages ask of the window.</summary>
public sealed partial class CalculatorWindow
{
    PageView? _view; GlassButton? _pagesButton; DockPanel? _sumRow; TextBox? _editing; int _recall = -1; string _written = "";
    static readonly (CalcPage Page, string Name, string Glyph, string Hint)[] Pages = [(CalcPage.Notepad, "Notepad", "sf:note.text", "⌘4"), (CalcPage.Programmer, "Programmer", "sf:chevron.left.forwardslash.chevron.right", "⌘5"), (CalcPage.Rpn, "Reverse Polish", "sf:square.stack.3d.up", "⌘6"), (CalcPage.Graph, "Graph", "sf:chart.xyaxis.line", "⌘7"), (CalcPage.Tools, "Everyday sums", "sf:percent", "⌘8")];
    string PageName => _s.Converter ? "Convert" : _s.Page == CalcPage.Keys ? "Calculator" : Pages.First(p => p.Page == _s.Page).Name;
    /// <summary>The pages that write to the history.</summary>
    bool HasTape => _s.Page is CalcPage.Keys or CalcPage.Programmer or CalcPage.Rpn;

    void ShowPages()
    {
        bool sci = _scientificShown == true, keys = _s.Page == CalcPage.Keys && !_s.Converter; string On(bool on, string glyph) => on ? Glyph.Check : glyph;
        ShowMenu([new(On(keys && !sci, "sf:plus.forwardslash.minus"), "Basic", () => Keypad(CalcLayout.Basic), Hint: "⌘1"), new(On(keys && sci, "sf:function"), "Scientific", () => Keypad(CalcLayout.Scientific), Hint: "⌘2"), new(On(_s.Converter, "sf:arrow.left.arrow.right"), "Convert units and money", () => SetConverter(true), Hint: "⌘3"), .. Pages.Select(p => new MenuItemSpec(On(_s.Page == p.Page, p.Glyph), p.Name, () => Go(p.Page), Hint: p.Hint)), new("sf:atom", "Constants…", ShowConstants, Hint: "⌘K")], _pagesButton);
    }
    /// <summary>Opens one of the other pages.</summary>
    public void Go(CalcPage page)
    {
        if (page == CalcPage.Keys) { SetConverter(false); return; } if (_s.Page == page) return; _s.Page = page; _s.Converter = false; Save(); FocusManager?.Focus(null); BuildAll(); if (page == CalcPage.Notepad) _ = LoadRatesAsync(false);
    }
    PageView MakePage() => _s.Page switch { CalcPage.Notepad => new NotepadView(this), CalcPage.Programmer => new ProgrammerView(this), CalcPage.Rpn => new RpnView(this), CalcPage.Graph => new GraphView(this), _ => new ToolsView(this) };
    internal PageView? View => _view;

    // ───────── what the pages use ─────────

    internal CalculatorSettings Settings => _s; internal CurrencyRates? Rates => _rates;
    internal void SaveSettings() => AppHost.Save(CalculatorApp.Info, _s);
    internal void CopyText(string text, string? say = null) { _ = Ui.Copy(this, text); Toast(say ?? "Copied " + (text.Length > 60 || text.Contains('\n') ? "" : text)); }
    internal void Remember(string expression, CalcValue? value, string? shown = null) => Tape(new HistoryItem { Expression = expression, Result = (value ?? CalcValue.Zero).ToString(), Shown = shown });
    void Tape(HistoryItem item) { _history.Insert(0, item); if (_history.Count > CalcHistory.MaxItems) _history.RemoveRange(CalcHistory.MaxItems, _history.Count - CalcHistory.MaxItems); SaveHistory(); FillHistory(); }
    internal CalcValue? ReadNumber(string text) => CalcFormat.ParseNumber(text) ?? (text.Length < 400 ? NoteMath.Calculate(text, new NoteContext { Rates = _rates, Radians = _brain.Radians }, out _)?.Bare : null);
    internal string Show(CalcValue v) => Show(v, 16);
    string Show(CalcValue v, int digits) => Tidy(CalcFormat.Format(v, digits));
    /// <summary>A number as the settings want it: so many decimals, with or without separators.</summary>
    string Tidy(string shown)
    {
        if (_s.Places is { } p && !(_brain.IsTyping && shown == _brain.Display) && !shown.Contains('e', StringComparison.OrdinalIgnoreCase) && CalcFormat.ParseNumber(shown)?.ToDecimal() is { } d) shown = Math.Round(d, p, MidpointRounding.AwayFromZero).ToString("#,0." + new string('0', p), CultureInfo.CurrentCulture);
        var sep = CultureInfo.CurrentCulture.NumberFormat.NumberGroupSeparator; return _s.Separators || sep.Length == 0 || shown.Length == 0 || !char.IsAsciiDigit(shown[^1]) && !shown.Contains(sep) ? shown : shown.Replace(sep, "");
    }
    internal void GetRates() => _ = LoadRatesAsync(true);
    internal void ToKeys(CalcValue v) { SetConverter(false); _brain.Enter(v); Refresh(); }
    internal Task<string?> Ask(string title, string label, string now) => Sheets.Prompt(title, label, now);
    internal Task<DateTime?> PickDay(DateTime now, string title) => Calendar.TimeKit.PickDate(Sheets, now, title);
    void KeepOnTop(bool on) { _s.OnTop = on; Save(); if (!MacApp.Headless) Topmost = on; Toast(on ? "The window stays on top" : "The window goes behind others again"); }

    /// <summary>Examples in groups; a click takes one.</summary>
    internal Task InfoSheet(string title, string detail, IReadOnlyList<(string Head, string[] Lines)> groups, Action<string> pick) => Sheets.Show<bool?>(done =>
    {
        var s = new StackPanel(); s.Children.Add(SheetHost.Header(title, detail)); var list = new StackPanel(); foreach (var (head, lines) in groups)
        {
            list.Children.Add(SettingsCaption(head)); var w = new WrapPanel(); foreach (var l in lines) { var b = new GlassButton(null, l) { Margin = new Thickness(0, 0, 6, 6), Padding = new Thickness(12, 0, 12, 0) }; b.Click += () => { done(true); pick(l); }; w.Children.Add(b); } list.Children.Add(w);
        }
        s.Children.Add(new ScrollViewer { Content = list, MaxHeight = 430 }); var ok = new GlassButton(null, "Done", accent: true); ok.Click += () => done(null); s.Children.Add(SheetHost.Buttons(ok)); return s;
    }, 560);

    async Task SaveTape()
    {
        if (_history.Count == 0 || await Pick.Save(this, "Save the history", "Calculator history.txt", "txt", "csv") is not { } at) return; bool csv = at.EndsWith(".csv", StringComparison.OrdinalIgnoreCase); string Q(string s) => '"' + s.Replace("\"", "\"\"") + '"'; var b = new StringBuilder(csv ? "When,Calculation,Answer\n" : ""); foreach (var h in _history) { var r = h.Shown ?? CalcFormat.Format(CalcValue.TryParseInvariant(h.Result) ?? CalcValue.Zero, 16, false); b.Append(csv ? $"{h.When:yyyy-MM-dd HH:mm},{Q(h.Expression)},{Q(r)}\n" : $"{h.When.ToString("g", CultureInfo.CurrentCulture)}   {h.Expression} = {r}\n"); }
        try { await File.WriteAllTextAsync(at, b.ToString()); Toast("Saved", "Show in Finder", () => Mac.Reveal(at)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Toast("It couldn't be saved there: " + e.Message); }
    }

    // ───────── the sum, written by hand ─────────

    /// <summary>Works out a pasted or spoken sum ("12*(3+4)", "twelve times three") and shows it with its answer.</summary>
    bool TakeSum(string text)
    {
        var sum = text.TrimEnd('=', ' '); var c = new NoteContext { Rates = _rates, Radians = _brain.Radians }; var v = NoteMath.Calculate(sum, c, out _); if (v is null) { var said = SpokenSum.ToSum(text); if (said.Length == 0 || said == sum) return false; sum = said; v = NoteMath.Calculate(sum, c, out _); } if (v is null || v.IsDay) return false; _brain.Finish(Pretty(sum), v.Bare); Refresh(); return true;
    }
    static string Pretty(string s) { var b = new StringBuilder(); foreach (var ch in s.Trim()) b.Append(ch switch { '*' => " × ", '/' => " ÷ ", '-' => " − ", '+' => " + ", _ => ch }); return System.Text.RegularExpressions.Regex.Replace(b.ToString(), @"\s+", " ").Trim(); }

    void StartEdit() => StartEdit(null);
    void StartEdit(string? text)
    {
        SetConverter(false); if (_sumRow is null) return; StopEdit(); var now = text ?? _brain.Expression.TrimEnd('=', ' '); if (text is null && _brain.IsError) now = ""; if (text is null && now.Length == 0 && !_brain.Value.IsZero) now = CalcFormat.Format(_brain.Value, 16, false);
        var box = new TextBox { Text = now, FontFamily = Skin.UiFont, FontSize = Skin.Fs(20), Foreground = P.Text, CaretBrush = P.Text, SelectionBrush = Skin.AccentBrush, TextAlignment = TextAlignment.Right, VerticalContentAlignment = VerticalAlignment.Center, Background = P.Card, BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 4, 10, 4), MinHeight = 40, MaxLength = 400, PlaceholderText = "12 × (3 + 4)" }; AutomationProperties.SetName(box, "The sum");
        _expression.IsVisible = false; _sumRow.Children.Add(box); _editing = box; _recall = -1; box.TextChanged += (_, _) => Refresh(); box.CaretIndex = now.Length; Dispatcher.UIThread.Post(() => { box.Focus(); box.CaretIndex = box.Text?.Length ?? 0; }, DispatcherPriority.Loaded); box.Focus(); Refresh();
    }
    void StopEdit() { if (_editing is not { } b) return; _editing = null; (b.Parent as Panel)?.Children.Remove(b); _expression.IsVisible = true; FocusManager?.Focus(null); }
    string LiveAnswer() { var t = (_editing?.Text ?? "").Trim().TrimEnd('='); if (t.Length == 0) return "0"; var v = NoteMath.Calculate(t, new NoteContext { Rates = _rates, Radians = _brain.Radians }, out _); return v is null ? "…" : v.IsPlain ? Show(v.N) : NoteFormat.Text(v, _s.Places, _s.Separators); }
    void EditBoxKey(KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape: StopEdit(); Refresh(); e.Handled = true; break; case Key.Enter: FinishEdit(); e.Handled = true; break;
            case Key.Up or Key.Down: // earlier sums, like in a terminal
                var sums = _history.Where(h => h.Shown is null).Select(h => h.Expression).Distinct().ToList(); int to = _recall + (e.Key == Key.Up ? 1 : -1); e.Handled = true; if (to < -1 || to >= sums.Count) return; if (_recall < 0) _written = _editing!.Text ?? ""; _recall = to; _editing!.Text = to < 0 ? _written : sums[to]; _editing.CaretIndex = _editing.Text.Length; break;
        }
    }
    void FinishEdit()
    {
        var t = (_editing?.Text ?? "").Trim().TrimEnd('=', ' '); if (t.Length == 0) { StopEdit(); _brain.ResetAll(); Refresh(); return; } var v = NoteMath.Calculate(t, new NoteContext { Rates = _rates, Radians = _brain.Radians }, out var why); if (v is null) { Toast(why ?? "That isn't a sum yet"); return; } if (v.IsDay || v.Units.Length > 0) { Toast("That's one for the notepad", "Open it there", () => { Go(CalcPage.Notepad); (_view as NotepadView)?.New(t); }); return; }
        StopEdit(); _brain.Finish(Pretty(t), v.Bare); Refresh();
    }
    /// <summary>A key of the keypad while the sum is being written: it writes its sign.</summary>
    void EditKey(KeyDef k)
    {
        if (_editing is not { } b) return; string? put = null; switch (k.Name ?? k.Label)
        {
            case "Equals": FinishEdit(); return; case "Clear": b.Text = ""; b.Focus(); return; case "Second functions": k.Act(); return; case "Radians or degrees": k.Act(); Refresh(); return;
            case "Divide": put = " ÷ "; break; case "Multiply": put = " × "; break; case "Minus": put = " − "; break; case "Plus": put = " + "; break; case "Plus minus": put = "−"; break; case "Percent": put = "%"; break; case "Decimal point": put = CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator; break; case "Open bracket": put = "("; break; case "Close bracket": put = ")"; break;
            case "Square": put = "^2"; break; case "Cube": put = "^3"; break; case "Power": put = "^"; break; case "e to the power": put = "e^"; break; case "Ten to the power": put = "10^"; break; case "Two to the power": put = "2^"; break; case "Reciprocal": put = "1 ÷ "; break; case "Square root": put = "√("; break; case "Cube root": put = "cbrt("; break; case "Natural log": put = "ln("; break; case "Log base 10": put = "log("; break; case "Log base 2": put = "log2("; break; case "Absolute value": put = "abs("; break; case "Factorial": put = "!"; break; case "Pi": put = "π"; break; case "e": put = "e"; break; case "Times ten to the power": put = " × 10^"; break;
            case "Memory recall": put = _brain.Memory is { } m ? CalcFormat.Format(m, 16, false) : ""; break; case "Random number": put = CalcFormat.Format(CalcMath.Random(), 8, false); break; default: if (k.Label.StartsWith("sin") || k.Label.StartsWith("cos") || k.Label.StartsWith("tan")) put = (k.Label.Contains("⁻¹") ? "a" : "") + k.Label.Replace("⁻¹", "") + "("; else if (k.Label.Length == 1 && char.IsAsciiDigit(k.Label[0])) put = k.Label; break;
        }
        if (put is null) { Toast("That key can't be used while writing a sum"); return; } b.SelectedText = put; b.Focus();
    }
}
