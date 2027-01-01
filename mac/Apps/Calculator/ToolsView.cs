using System.Globalization;
using Arctolite.Core.Apps.Calculator;

namespace Arctolite.UI.Apps.Calculator;

/// <summary>Ready-made calculations: tip, percentages, tax, dates, loan, savings. Each box takes a number or a sum.</summary>
sealed class ToolsView : PageView
{
    static readonly string[] Names = ["Tip", "Percentages", "Tax", "Dates", "Loan", "Savings"]; readonly CalculatorWindow _w; readonly StackPanel _in = new(), _out = new(); readonly TextBlock _hint; readonly Grid _both = new(); int _tab; readonly List<(string Id, GlassTextBox Box, TextBlock Why)> _boxes = []; AppPalette P => _w.P; Action _work = () => { };
    Dictionary<string, string> Kept => _w.Settings.Tools;
    public ToolsView(CalculatorWindow w)
    {
        _w = w; _tab = Math.Clamp(w.Settings.Tool, 0, Names.Length - 1); var tabs = new ChoiceChips(Names, _tab) { Margin = new Thickness(0, 0, 0, 8) }; tabs.SelectionChanged += i => { _tab = i; w.Settings.Tool = i; w.SaveSettings(); Fill(); }; _hint = w.Text("Each box takes a number or a sum. Click an answer to copy it.", 13, sub: true, wrap: true); _hint.Margin = new Thickness(2, 12, 0, 4);
        var left = new StackPanel(); left.Children.Add(_in); left.Children.Add(_hint); _both.Children.Add(left); _both.Children.Add(_out); var all = new StackPanel { Margin = new Thickness(20, 0, 20, 20), MaxWidth = 980 }; all.Children.Add(tabs); all.Children.Add(_both); Children.Add(new ScrollViewer { Content = all });
        SizeChanged += (_, _) => { bool wide = Bounds.Width >= 660; _both.ColumnDefinitions.Clear(); _both.RowDefinitions.Clear(); if (wide) { _both.ColumnDefinitions.Add(new(GridLength.Star)); _both.ColumnDefinitions.Add(new(GridLength.Star)); SetColumn(_out, 1); SetRow(_out, 0); _out.Margin = new Thickness(24, 0, 0, 0); } else { _both.RowDefinitions.Add(new(GridLength.Auto)); _both.RowDefinitions.Add(new(GridLength.Auto)); SetColumn(_out, 0); SetRow(_out, 1); _out.Margin = new Thickness(0, 10, 0, 0); } }; Fill();
    }
    void Fill() { _in.Children.Clear(); _out.Children.Clear(); _boxes.Clear(); _work = () => { }; switch (_tab) { case 0: Tip(); break; case 1: Percent(); break; case 2: Tax(); break; case 3: Dates(); break; case 4: Loan(); break; default: Savings(); break; } _hint.IsVisible = _tab != 3; _work(); }
    // ───────── pieces ─────────
    void Box(string id, string label, string first, string? unit = null, params string[] quick)
    {
        var l = _w.Text(label, 13, sub: true, weight: FontWeight.SemiBold); l.Margin = new Thickness(2, 8, 0, 4); _in.Children.Add(l); var b = new GlassTextBox("0", Kept.GetValueOrDefault(id, first), 18); AutomationProperties.SetName(b.Box, label); var d = new DockPanel(); if (unit is not null) { var u = _w.Text(unit, 15, sub: true); u.Margin = new Thickness(10, 0, 4, 0); u.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(u, Dock.Right); d.Children.Add(u); } d.Children.Add(b); _in.Children.Add(d);
        var why = _w.Text("", 12, wrap: true); why.Foreground = Skin.Danger; why.IsVisible = false; why.Margin = new Thickness(2, 2, 0, 0); _in.Children.Add(why); _boxes.Add((id, b, why)); b.Box.TextChanged += (_, _) => { Kept[id] = b.Text; _work(); };
        if (quick.Length > 0) { var r = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) }; foreach (var q in quick) { var c = new GlassButton(null, q + unit) { Margin = new Thickness(0, 0, 6, 4), Padding = new Thickness(12, 0, 12, 0) }; c.SetRest(P.Card); c.SetForeground(P.Text); c.Click += () => b.Text = q; r.Children.Add(c); } _in.Children.Add(r); }
    }
    decimal? V(string id, decimal low = decimal.MinValue, decimal high = 1_000_000_000_000m, bool whole = false)
    {
        var (_, box, why) = _boxes.First(b => b.Id == id); var t = box.Text.Trim(); why.IsVisible = false; if (t.Length == 0) return 0m < low ? null : 0m; void Say(string s) { why.Text = s; why.IsVisible = true; }
        if (_w.ReadNumber(t)?.ToDecimal() is not { } v) { Say("That isn't a number or a sum"); return null; } if (v < low) { Say(low == 0 ? "This can't be below zero" : $"At least {low:0.##}"); return null; } if (v > high) { Say($"At most {high:#,0}"); return null; } return whole ? Math.Round(v) : v;
    }
    static string M(decimal v) => v.ToString("#,0.00", CultureInfo.CurrentCulture); static string G(decimal v) => Math.Round(v, 6).ToString("#,0.######", CultureInfo.CurrentCulture);
    void Out(string label, string value, bool big = false)
    {
        var d = new DockPanel(); var v = _w.Text(value, big ? 30 : 19, weight: big ? FontWeight.SemiBold : FontWeight.Medium); v.TextAlignment = TextAlignment.Right; var box = new Viewbox { Child = v, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Right, MaxHeight = big ? 42 : 28 }; var l = _w.Text(label, 14, sub: true, wrap: true); l.VerticalAlignment = VerticalAlignment.Center; l.MaxWidth = 190; l.Margin = new Thickness(0, 0, 10, 0); DockPanel.SetDock(l, Dock.Left); d.Children.Add(l); d.Children.Add(box);
        var c = new Border { Child = d, Background = P.Card, CornerRadius = new CornerRadius(14), Padding = new Thickness(16, 8, 16, 8), MinHeight = big ? 62 : 46, Margin = new Thickness(0, 0, 0, 8) }; AutomationProperties.SetName(c, $"{label}: {value}"); Music.Kit.Pressable(c, () => _w.CopyText(value), pressed: P.CardHover); _out.Children.Add(c);
    }
    void Say(string text) { var t = _w.Text(text, 14, sub: true, wrap: true); t.Margin = new Thickness(4, 8, 4, 8); _out.Children.Add(t); }
    void Work(Action a) => _work = () => { _out.Children.Clear(); try { a(); } catch (Exception e) when (e is OverflowException or DivideByZeroException or ArgumentException) { Say("These numbers are too large for this"); } };
    // ───────── the tools ─────────
    void Tip()
    {
        Box("bill", "Bill", "48.50"); Box("tip", "Tip", "15", "%", "10", "12.5", "15", "18", "20"); Box("people", "People", "2", null, "1", "2", "3", "4", "5", "6"); bool up = Kept.GetValueOrDefault("round") == "1"; _in.Children.Add(AppWindow.SwitchRow("Round up", "Each pays whole money", up, on => { Kept["round"] = on ? "1" : "0"; _work(); }));
        Work(() => { if (V("bill", 0) is not { } b || V("tip", 0, 1000) is not { } t || V("people", 1, 1000, true) is not { } n) return; var r = CalcTools.Split(b, t, (int)n, Kept.GetValueOrDefault("round") == "1"); Out(n == 1 ? "To pay" : "Each pays", M(r.Each), true); Out("Tip", M(r.Tip)); if (n > 1) Out("Tip each", M(r.TipEach)); Out("Altogether", M(r.Total)); });
    }
    void Percent()
    {
        Box("pa", "Percent", "15", "%"); Box("pb", "Of this number", "80"); Box("pc", "From", "50"); Box("pd", "To", "75");
        Work(() => { if (V("pa") is { } p && V("pb") is { } b) { Out($"{G(p)}% of {G(b)}", G(b * p / 100), true); Out($"{G(b)} plus {G(p)}%", G(b + b * p / 100)); Out($"{G(b)} minus {G(p)}%", G(b - b * p / 100)); if (p != -100) Out($"{G(b)} was before plus {G(p)}%", G(b / (1 + p / 100))); if (b != 0) Out($"{G(p)} as a percentage of {G(b)}", G(p / b * 100) + "%"); } if (V("pc") is { } f && V("pd") is { } t) { if (CalcTools.Change(f, t) is { } c) Out($"From {G(f)} to {G(t)}", (c > 0 ? "+" : "") + G(Math.Round(c, 4)) + "%", true); else Say("From zero there's no percentage"); } });
    }
    void Tax()
    {
        Box("net", "Amount", "100"); Box("rate", "Tax", "20", "%", "5", "7", "10", "19", "20", "21", "25");
        Work(() => { if (V("net") is not { } a || V("rate", 0, 1000) is not { } r) return; var add = CalcTools.AddTax(a, r); var take = CalcTools.TakeTax(a, r); Out("With tax added", M(add.Gross), true); Out("The tax added", M(add.Tax)); Out("Without the tax in it", M(take.Net), true); Out("The tax in it", M(take.Tax)); });
    }
    DateTime D(string id, DateTime or) => DateTime.TryParseExact(Kept.GetValueOrDefault(id), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : or;
    static string L(DateTime d) => d.ToString("dddd, d MMMM yyyy", CultureInfo.CurrentCulture);
    void Day(string id, string label, DateTime first) { var l = _w.Text(label, 13, sub: true, weight: FontWeight.SemiBold); l.Margin = new Thickness(2, 8, 0, 4); _in.Children.Add(l); var b = new GlassButton("sf:calendar", L(D(id, first))) { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignmentLeft = true }; b.SetRest(P.Card); b.SetForeground(P.Text); AutomationProperties.SetName(b, label); b.Click += async () => { if (await _w.PickDay(D(id, first), label) is { } d) { Kept[id] = d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture); b.Text = L(d); AutomationProperties.SetName(b, label); _w.SaveSettings(); _work(); } }; _in.Children.Add(b); }
    void Dates()
    {
        var today = DateTime.Today; Day("da", "From", today); Day("db", "To", new DateTime(today.Year, 12, 31) is var e && e > today ? e : e.AddYears(1)); Box("dy", "Add or take off: years", "0"); Box("dm", "Months", "0"); Box("dd", "Days", "90");
        Work(() => { DateTime a = D("da", today), b = D("db", new DateTime(today.Year, 12, 31) is var e && e > today ? e : e.AddYears(1)); var g = CalcTools.Between(a, b); string S(int n, string w) => $"{n:#,0} {w}{(Math.Abs(n) == 1 ? "" : "s")}"; Out("Between them", S(g.Days, "day"), true); if (Math.Abs(g.Days) >= 7) Out("In weeks", S(g.Days / 7, "week") + (g.Days % 7 != 0 ? ", " + S(g.Days % 7, "day") : "")); if (g.Years != 0 || g.Months != 0) Out("In years, months, days", string.Join(", ", new[] { g.Years != 0 ? S(g.Years, "year") : "", g.Months != 0 ? S(g.Months, "month") : "", g.RestDays != 0 ? S(g.RestDays, "day") : "" }.Where(x => x.Length > 0))); Out("Working days (Mon–Fri)", $"{g.Workdays:#,0}");
            if (V("dy", -5000, 5000, true) is { } y && V("dm", -60000, 60000, true) is { } m && V("dd", -3_000_000, 3_000_000, true) is { } d) { if (CalcTools.Add(a, (int)y, (int)m, (int)d) is { } at) Out($"{L(a)}, moved", L(at), true); else Say("That date is outside the calendar"); } });
    }
    void Loan()
    {
        Box("la", "Amount borrowed", "200,000"); Box("lr", "Interest a year", "4.5", "%"); Box("ly", "Years", "25", null, "5", "10", "20", "30"); Box("lx", "Extra each month", "0");
        Work(() =>
        {
            if (V("la", 0) is not { } a || V("lr", 0, 100) is not { } r || V("ly", 0.1m, 100) is not { } y || V("lx", 0) is not { } x) return; var l = CalcTools.Repay(a, r, Math.Max(1, (int)Math.Round(y * 12)), x); if (l is null) { Say("With these numbers it's never paid back"); return; } Out("Each month", M(l.Monthly + x), true); Out("Interest altogether", M(l.Interest)); Out("Paid altogether", M(l.Paid)); if (x > 0 && CalcTools.Repay(a, r, Math.Max(1, (int)Math.Round(y * 12))) is { } plain) Out("Saved by the extra", M(plain.Interest - l.Interest));
            var g = new Grid { Margin = new Thickness(6, 8, 6, 0) }; foreach (var c in new[] { 0.6, 1, 1, 1.1 }) g.ColumnDefinitions.Add(new(new GridLength(c, GridUnitType.Star))); void Cell(int row, int col, string t, bool head) { var b = _w.Text(t, 13, sub: head || col == 0, weight: head ? FontWeight.SemiBold : null); b.HorizontalAlignment = col == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right; b.Margin = new Thickness(0, 4, 0, 4); SetRow(b, row); SetColumn(b, col); g.Children.Add(b); } g.RowDefinitions.Add(new(GridLength.Auto)); foreach (var (t, i) in new[] { "Year", "Interest", "Paid back", "Still owed" }.Select((t, i) => (t, i))) Cell(0, i, t, true); int n = 1; foreach (var yr in l.Years) { g.RowDefinitions.Add(new(GridLength.Auto)); Cell(n, 0, yr.Year.ToString(CultureInfo.CurrentCulture), false); Cell(n, 1, M(yr.Interest), false); Cell(n, 2, M(yr.Repaid), false); Cell(n, 3, M(yr.Left), false); n++; } _out.Children.Add(g);
            var copy = new GlassButton(Glyph.Copy, "Copy the table") { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) }; copy.SetRest(P.Card); copy.SetForeground(P.Text); copy.Click += () => _w.CopyText("Year\tInterest\tPaid back\tStill owed\n" + string.Join('\n', l.Years.Select(i => $"{i.Year}\t{M(i.Interest)}\t{M(i.Repaid)}\t{M(i.Left)}")), "Table copied"); _out.Children.Add(copy);
        });
    }
    void Savings()
    {
        Box("sa", "To start with", "1,000"); Box("sm", "Put in each month", "100"); Box("sr", "Interest a year", "3", "%"); Box("sy", "Years", "10", null, "1", "5", "10", "20");
        Work(() => { if (V("sa", 0) is not { } a || V("sm", 0) is not { } m || V("sr", 0, 100) is not { } r || V("sy", 0.1m, 100) is not { } y) return; if (CalcTools.Save(a, m, r, Math.Max(1, (int)Math.Round(y * 12))) is not { } s) { Say("These numbers are too large for this"); return; } Out("At the end", M(s.End), true); Out("Put in", M(s.PutIn)); Out("Interest", M(s.End - s.PutIn)); });
    }
    public override void Leave() => _w.SaveSettings();
}
