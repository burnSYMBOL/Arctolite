using System.Globalization;
using System.Text;
using Arctolite.Core.Apps.Calculator;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Calculator;

/// <summary>A saved sheet (sheets.json).</summary>
public sealed class SheetFile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    /// <summary>The name given to it; empty: its first line.</summary>
    public string Name { get; set; } = "";
    public string Text { get; set; } = "";
    public DateTime Changed { get; set; } = DateTime.Now;
    public bool Pinned { get; set; }
    internal string Title => Name.Length > 0 ? Name : Text.Split('\n').Select(l => l.Trim().TrimStart('#').Trim()).FirstOrDefault(l => l.Length > 0) is { } t ? t.Length > 60 ? t[..60] + "…" : t : "New sheet";
}

/// <summary>Sums written like notes, answers beside them; as many sheets as wanted, kept as they're typed.</summary>
sealed class NotepadView : PageView
{
    const string FileName = "sheets.json"; internal const double SideWidth = 216;
    const string Example = "# Weekend in Lisbon\nFlights: 2 × 118 €\nHotel = 3 nights × 95 €\nFood = 40 €/day × 3 days\ncity tax = 4% of Hotel\nsum\nprev / 2 people\n\n# Handy\n20% off $80\n8 km in miles\n5 ft 10 in in cm\n1 h 45 min + 50 min\ndays until 24 Dec";
    readonly CalculatorWindow _w; readonly List<SheetFile> _sheets; SheetFile _now; readonly NoteEditor _box; readonly Canvas _answers = new() { ClipToBounds = false }; readonly Grid _page = new(); readonly ScrollViewer _scroll; readonly Border _side = new(); readonly StackPanel _names = new(); readonly GlassTextBox _find; readonly TextBlock _title, _total, _hint; readonly GlassButton _list, _more; readonly Border _rates; readonly StackPanel _empty;
    readonly Debouncer _save = new(TimeSpan.FromMilliseconds(700)), _slow = new(TimeSpan.FromMilliseconds(180)); IReadOnlyList<NoteResult> _r = []; string _was = ""; bool _setting; string _filter = ""; bool? _sideOpen; AppPalette P => _w.P;
    int? Places => _w.Settings.NotePlaces;

    public NotepadView(CalculatorWindow w)
    {
        _w = w; _sheets = AppHost.Load<List<SheetFile>>(CalculatorApp.Info, FileName); _sheets.RemoveAll(s => s is null); if (_sheets.Count == 0) _sheets.Add(new()); _now = _sheets.FirstOrDefault(s => s.Id == w.Settings.Sheet) ?? _sheets[0];
        var ink = P.IsLight ? ("#B25A00", "#0B7285", "#8A8A90") : ("#FFB454", "#6FD3E8", "#8E8E96"); IBrush B(string c) => new SolidColorBrush(Color.Parse(c));
        _box = new NoteEditor { FontFamily = Skin.UiFont, FontSize = Skin.Fs(17), LineHeight = Skin.Fs(36), Foreground = P.Text, CaretBrush = P.Text, SelectionBrush = new SolidColorBrush(P.IsLight ? Color.FromArgb(0x40, 0x2F, 0x7F, 0xE0) : Color.FromArgb(0x66, 0x4F, 0x8F, 0xE8)), Padding = new Thickness(0, 4, 0, 40), Inks = (B(ink.Item1), B(ink.Item2), B(ink.Item3), B(ink.Item3)), MaxLength = 200_000 }; AutomationProperties.SetName(_box, "Sheet");
        _box.TextChanged += (_, _) => Typed(); _box.Moved += Place; _box.PropertyChanged += (_, e) => { if (e.Property == TextBox.SelectionStartProperty || e.Property == TextBox.SelectionEndProperty || e.Property == TextBox.CaretIndexProperty) ShowTotal(); };
        // Heading row: the list, the sheet's name, share and more.
        _list = w.IconButton("sf:sidebar.left", "Sheets", () => { _sideOpen = !SideShown; Arrange(); }); _title = w.Text("", 15, weight: FontWeight.SemiBold); _title.Margin = new Thickness(8, 0, 8, 0); _title.VerticalAlignment = VerticalAlignment.Center;
        var share = w.IconButton("\uE72D", "Share", Share); _more = w.IconButton(Glyph.More, "More for this sheet", MoreMenu); var add = w.IconButton(Glyph.Add, "New sheet", () => New()); var bar = new DockPanel { Margin = new Thickness(12, 0, 12, 2) }; DockPanel.SetDock(_list, Dock.Left); foreach (var b in new[] { _more, share, add }) { DockPanel.SetDock(b, Dock.Right); bar.Children.Add(b); } bar.Children.Add(_list); bar.Children.Add(_title);
        // The page: text at the left, answers at the right, scrolling together.
        _page.ColumnDefinitions.Add(new(GridLength.Star)); _page.ColumnDefinitions.Add(new(new GridLength(170))); SetColumn(_answers, 1); _page.Children.Add(_box); _page.Children.Add(_answers); _page.Margin = new Thickness(22, 0, 22, 0); _hint = w.Text("", 14, sub: true, wrap: true);
        _empty = new StackPanel { Margin = new Thickness(2, 48, 0, 0), VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left }; SetColumnSpan(_empty, 2); foreach (var t in new[] { "Write sums as you'd say them; the answers appear at the right.", "Rent = 1,200 €", "200 + 10%", "5 km in miles", "today + 3 weeks" }) { var x = w.Text(t, 15, sub: true, wrap: true); x.Margin = new Thickness(0, 2, 0, 2); _empty.Children.Add(x); }
        var show = new GlassButton("sf:text.badge.plus", "Show me an example") { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 14, 0, 0) }; show.SetRest(P.Card); show.SetForeground(P.Text); show.Click += () => { Set(Example); _box.Focus(); }; _empty.Children.Add(show); _page.Children.Add(_empty);
        _scroll = new ScrollViewer { Content = _page }; _scroll.PointerPressed += (_, e) => { if (!e.Handled) _box.Focus(); }; _scroll.ScrollChanged += (_, _) => Place(); _scroll.SizeChanged += (_, _) => { _box.MinHeight = Math.Max(0, _scroll.Bounds.Height - 12); _page.ColumnDefinitions[1].Width = new GridLength(Math.Clamp(_scroll.Bounds.Width * 0.36, 110, 320)); };
        // Below: what everything (or what's selected) adds up to.
        _total = w.Text("", 14, sub: true); var totals = new Border { Background = P.Card, CornerRadius = new CornerRadius(12), Margin = new Thickness(14, 6, 14, 12), Padding = new Thickness(14, 0, 14, 0), MinHeight = 38, Child = _total }; Music.Kit.Pressable(totals, () => { if (_sum is { } s) w.CopyText(Bare(s)); }); AutomationProperties.SetName(totals, "Sum of the sheet");
        var get = new GlassButton(null, "Get exchange rates", accent: true); get.Click += () => w.GetRates(); var ask = new DockPanel { Margin = new Thickness(12, 6, 6, 6) }; DockPanel.SetDock(get, Dock.Right); ask.Children.Add(get); ask.Children.Add(w.Text("This sheet changes money into another currency. The rates come from open.er-api.com, once a day; nothing about you is sent.", 13, sub: true, wrap: true)); _rates = new Border { Child = ask, Background = P.Card, CornerRadius = new CornerRadius(14), Margin = new Thickness(14, 4, 14, 0), IsVisible = false };
        var main = new Grid(); foreach (var h in new[] { GridLength.Auto, GridLength.Star, GridLength.Auto, GridLength.Auto }) main.RowDefinitions.Add(new(h)); void Row(Control c, int r) { SetRow(c, r); main.Children.Add(c); } Row(bar, 0); Row(_scroll, 1); Row(_rates, 2); Row(totals, 3);
        // The list of sheets.
        _find = new GlassTextBox("Search sheets") { Margin = new Thickness(10, 10, 10, 6) }; _find.Box.TextChanged += (_, _) => { _filter = _find.Text.Trim(); FillNames(); }; var side = new DockPanel(); DockPanel.SetDock(_find, Dock.Top); side.Children.Add(_find); side.Children.Add(new ScrollViewer { Content = _names, Padding = new Thickness(8, 0, 8, 10) }); _side.Child = side; _side.Background = P.Card; _side.CornerRadius = new CornerRadius(18); _side.Margin = new Thickness(12, 0, 4, 12); _side.Width = SideWidth;
        ColumnDefinitions.Add(new(GridLength.Auto)); ColumnDefinitions.Add(new(GridLength.Star)); SetColumn(main, 1); Children.Add(main); Children.Add(_side); SizeChanged += (_, _) => Arrange(); Load(_now); Arrange(); FillNames(); _box.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() => { _box.Focus(); _box.CaretIndex = _box.Text?.Length ?? 0; }, DispatcherPriority.Loaded);
    }
    bool Wide => Bounds.Width >= 720; bool SideShown => _sideOpen ?? Wide;
    void Arrange() { if (Bounds.Width <= 0) return; bool over = !Wide; _side.IsVisible = SideShown; SetColumn(_side, 0); SetColumnSpan(_side, over ? 2 : 1); _side.HorizontalAlignment = HorizontalAlignment.Left; _side.Margin = over ? new Thickness(12, 42, 12, 12) : new Thickness(12, 0, 4, 12); _side.BoxShadow = over ? Ui.Shadow(30, 6, 0x59) : default; }

    // ───────── answers ─────────

    void Load(SheetFile s) { _now = s; _w.Settings.Sheet = s.Id; _setting = true; _box.Text = s.Text.Replace("\r", ""); _was = _box.Text; _setting = false; _box.CaretIndex = _was.Length; Work(); Titles(); }
    /// <summary>Puts a whole text in, as if it had been typed.</summary>
    internal void Set(string text) { _box.SelectAll(); _box.SelectedText = text; _box.CaretIndex = _box.Text?.Length ?? 0; }
    void Typed()
    {
        if (_setting) return; var text = (_box.Text ?? "").Replace("\r", ""); if (text == _was) return;
        var moved = NoteSheet.MoveReferences(_was, text); if (moved != text) { int at = _box.CaretIndex + (moved.Length - text.Length) * (_box.CaretIndex >= text.Length ? 1 : 0); _setting = true; _box.Text = moved; _box.CaretIndex = Math.Clamp(at, 0, moved.Length); _setting = false; text = moved; }
        _was = text; _now.Text = text; _now.Changed = DateTime.Now; _save.Run(Save); if (text.Length < 20_000) Work(); else _slow.Run(Work); Titles();
    }
    void Work()
    {
        var text = _box.Text ?? ""; _r = NoteSheet.Work(text, _w.Rates, radians: _w.Settings.Radians); _box.SetNames(_r.Where(x => x.Name is not null && x.Value is not null).Select(x => x.Name!)); _empty.IsVisible = text.Length == 0;
        _rates.IsVisible = _w.Rates is null && _r.Any(x => x.Error == "Exchange rates are needed for this"); _live.Clear(); _answers.Children.Clear(); Dispatcher.UIThread.Post(Place, DispatcherPriority.Loaded); ShowTotal();
    }
    /// <summary>New exchange rates, or another number of decimals.</summary>
    public void Again() => Work();
    readonly Dictionary<int, Border> _live = [];
    /// <summary>Puts the answers beside their lines; only those in view are there.</summary>
    void Place()
    {
        if (Bounds.Width <= 0) return; var lines = _box.Lines(); double top = _scroll.Offset.Y - 80, end = _scroll.Offset.Y + _scroll.Bounds.Height + 80, width = _page.ColumnDefinitions[1].ActualWidth; if (width <= 0) return;
        foreach (var (i, c) in _live.ToList()) if (i >= lines.Count || lines[i].Y > end || lines[i].Y + lines[i].Height < top) { _answers.Children.Remove(c); _live.Remove(i); }
        for (int i = 0; i < Math.Min(lines.Count, _r.Count); i++)
        {
            if (_r[i] is not { } r || r.Value is null && r.Error is null) continue; var (y, h) = lines[i]; if (y > end || y + h < top) continue;
            if (!_live.TryGetValue(i, out var c)) { c = Answer(i, r); _live[i] = c; _answers.Children.Add(c); }
            c.Width = width; c.Height = _box.LineHeight; Canvas.SetTop(c, y); Canvas.SetLeft(c, 0);
        }
    }
    Border Answer(int line, NoteResult r)
    {
        var text = r.Value is { } v ? NoteFormat.Text(v, Places, _w.Settings.Separators) : r.Error!; var t = _w.Text(text, r.Value is null ? 13 : 17, sub: r.Value is null, weight: r.IsTotal ? FontWeight.Bold : FontWeight.Medium); t.HorizontalAlignment = HorizontalAlignment.Right; t.TextAlignment = TextAlignment.Right; if (r.Value is null) t.Foreground = P.SubText;
        var b = new Border { Child = r.Value is null ? t : new Viewbox { Child = t, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center }, CornerRadius = new CornerRadius(8), Padding = new Thickness(6, 0, 6, 0), Background = Brushes.Transparent, BorderBrush = P.Line, BorderThickness = new Thickness(0, r.IsTotal ? 1 : 0, 0, 0) }; if (r.Value is null) { t.TextTrimming = TextTrimming.CharacterEllipsis; b.ToolTip = r.Error; }
        AutomationProperties.SetName(b, $"Line {line + 1}: {text}"); Music.Kit.Pressable(b, () => AnswerMenu(line, b), () => AnswerMenu(line, b), P.CardHover); return b;
    }
    string Bare(NoteValue v) => v.IsDay ? NoteFormat.Text(v) : v.Places is { } p ? NoteFormat.Text(NoteValue.Number(v.N), p, false) : CalcFormat.Format(v.Kind == NoteKind.Percent ? v.N : v.N, 15, false) + (v.Kind == NoteKind.Percent ? "%" : "");
    void AnswerMenu(int line, Control at)
    {
        if (line >= _r.Count) return; if (_r[line] is { Value: null } bad) { _w.Toast(bad.Error ?? ""); return; } var v = _r[line].Value!; var name = _r[line].Name ?? $"line {line + 1}"; bool can = _box.LineAt(_box.CaretIndex) > line; var full = NoteFormat.Text(v, Places);
        _w.ShowMenu([new(Glyph.Copy, "Copy " + (full.Length > 24 ? "the answer" : full), () => _w.CopyText(full)), new(Glyph.Copy, "Copy only the number", () => _w.CopyText(Bare(v)), !v.IsDay), new("sf:arrow.turn.down.left", $"Use it where the cursor is ({name})", () => Insert(name), can, Hint: can ? null : "below it"), new("sf:plus.forwardslash.minus", "Go on in the calculator", () => _w.ToKeys(v.Bare), !v.IsDay)], at);
    }
    void Insert(string text) { int at = _box.CaretIndex; var t = _box.Text ?? ""; if (at > 0 && !char.IsWhiteSpace(t[at - 1]) && t[at - 1] != '(') text = " " + text; _box.Focus(); _box.SelectedText = text; }

    NoteValue? _sum;
    void ShowTotal()
    {
        int a = Math.Min(_box.SelectionStart, _box.SelectionEnd), b = Math.Max(_box.SelectionStart, _box.SelectionEnd); int from = 0, to = _r.Count - 1; bool some = b > a; if (some) { from = _box.LineAt(a); to = _box.LineAt(b); some = to > from; if (!some) { from = 0; to = _r.Count - 1; } }
        var l = new List<NoteValue>(); for (int i = Math.Max(0, from); i <= Math.Min(to, _r.Count - 1); i++) if (!_r[i].IsTotal && _r[i].Value is { Kind: NoteKind.Number } v) l.Add(v); _sum = null; var head = some ? "Selected: " : "Everything: ";
        if (l.Count == 0) { _total.Text = "The sum of the sheet appears here"; return; }
        try { _sum = NoteMath.Combine(new NoteOps(_w.Rates), l, "sum"); _total.Text = head + NoteFormat.Text(_sum, Places, _w.Settings.Separators) + (some ? $"   ·   average {NoteFormat.Text(NoteMath.Combine(new NoteOps(_w.Rates), l, "average"), Places, _w.Settings.Separators)}" : "") + $"   ·   {l.Count} answer{(l.Count == 1 ? "" : "s")}"; }
        catch (Exception e) when (e is NoteException or CalcException or OverflowException) { _total.Text = $"{l.Count} answers of different kinds"; }
    }

    // ───────── sheets ─────────

    void Titles() { _title.Text = _now.Title; if (_names.Children.OfType<Border>().FirstOrDefault(b => (string?)b.Tag == _now.Id) is { Child: DockPanel d }) { var t = d.Children.OfType<StackPanel>().First(); ((TextBlock)t.Children[0]).Text = _now.Title; ((TextBlock)t.Children[1]).Text = When(_now); } }
    static string When(SheetFile s) => s.Changed.Date == DateTime.Today ? s.Changed.ToString("HH:mm", CultureInfo.CurrentCulture) : s.Changed.ToString("d MMM yyyy", CultureInfo.CurrentCulture);
    void FillNames()
    {
        _names.Children.Clear(); var show = _sheets.Where(s => _filter.Length == 0 || s.Title.Contains(_filter, StringComparison.CurrentCultureIgnoreCase) || s.Text.Contains(_filter, StringComparison.CurrentCultureIgnoreCase)).OrderByDescending(s => s.Pinned).ThenByDescending(s => s.Changed).ToList();
        if (show.Count == 0) { var n = _w.Text($"No sheet has “{_filter}”", 13, sub: true, wrap: true); n.Margin = new Thickness(10); _names.Children.Add(n); }
        foreach (var s in show)
        {
            bool on = s == _now; var t = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; var a = _w.Text(s.Title, 14, weight: on ? FontWeight.SemiBold : FontWeight.Normal); var w = _w.Text(When(s), 11, sub: true); t.Children.Add(a); t.Children.Add(w); var d = new DockPanel(); var more = _w.IconButton(s.Pinned ? "sf:pin.fill" : Glyph.More, "More for " + s.Title, () => { }); more.Click += () => SheetMenu(s, more); DockPanel.SetDock(more, Dock.Right); d.Children.Add(more); d.Children.Add(t);
            var row = new Border { Tag = s.Id, Child = d, CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 4, 0, 4), MinHeight = 46, Background = on ? P.CardHover : Brushes.Transparent }; AutomationProperties.SetName(row, s.Title); Music.Kit.Pressable(row, () => { Open(s); if (!Wide) { _sideOpen = false; Arrange(); } }, () => SheetMenu(s, row), P.CardHover); _names.Children.Add(row);
        }
    }
    void Open(SheetFile s) { if (s == _now) return; Save(); Load(s); FillNames(); _box.Focus(); }
    public void New(string text = "") { if (_now.Text.Length == 0 && _now.Name.Length == 0) { if (text.Length > 0) Set(text); _box.Focus(); return; } var s = new SheetFile { Text = text }; _sheets.Insert(0, s); Load(s); Save(); FillNames(); _box.Focus(); }
    void Save() { _save.Cancel(); AppHost.Save(CalculatorApp.Info, _sheets, FileName); _w.SaveSettings(); }
    /// <summary>Writes something where the cursor is.</summary>
    internal void Put(string text) { _box.SelectedText = text; _box.Focus(); }
    public override void Leave() { _sheets.RemoveAll(s => s != _now && s.Text.Length == 0 && s.Name.Length == 0); Save(); }
    void SheetMenu(SheetFile s, Control at) => _w.ShowMenu([new(Glyph.Rename, "Rename…", () => _ = Rename(s)), new(s.Pinned ? "sf:pin.slash" : "sf:pin", s.Pinned ? "Don't keep at the top" : "Keep at the top", () => { s.Pinned = !s.Pinned; Save(); FillNames(); }), new(Glyph.Copy, "Duplicate", () => { var c = new SheetFile { Name = s.Title + " copy", Text = s.Text }; _sheets.Insert(0, c); Load(c); Save(); FillNames(); }), new(Glyph.Delete, "Delete", () => Delete(s), Danger: true)], at);
    async Task Rename(SheetFile s) { if (await _w.Ask("Rename the sheet", "Name", s.Title) is not { } n) return; s.Name = n.Trim(); Save(); Titles(); FillNames(); }
    void Delete(SheetFile s)
    {
        int at = _sheets.IndexOf(s); if (at < 0) return; _sheets.RemoveAt(at); if (_sheets.Count == 0) _sheets.Add(new()); if (s == _now) Load(_sheets[Math.Min(at, _sheets.Count - 1)]); Save(); FillNames();
        _w.Toast($"“{s.Title}” deleted", "Undo", () => { if (_sheets is [{ Text: "", Name: "" } only]) _sheets.Remove(only); _sheets.Insert(Math.Min(at, _sheets.Count), s); Load(s); Save(); FillNames(); });
    }
    string WithAnswers => NoteSheet.WithAnswers(_box.Text ?? "", _r, Places);
    byte[] AsPdf() { var lines = (_box.Text ?? "").Split('\n'); return TextPdf.Make(_now.Title, lines.Select((l, i) => l.TrimStart().StartsWith('#') ? new TextPdf.Line(l.TrimStart().TrimStart('#').Trim(), Bold: true, Size: 14) : new TextPdf.Line(l, i < _r.Count && _r[i].Value is { } v ? NoteFormat.Text(v, Places) : null, i < _r.Count && _r[i].IsTotal))); }
    void Share() { if (Blank()) return; if (!ShareMenu.Text(this, WithAnswers)) { _w.CopyText(WithAnswers, "Copied the sheet with its answers"); } }
    bool Blank() { if (!string.IsNullOrWhiteSpace(_box.Text)) return false; _w.Toast("This sheet is empty"); return true; }
    public override void Print() { if (!Blank() && !Pdf.Print(AsPdf(), _now.Title, _w)) _w.Toast("Printing isn't possible right now"); }
    async Task SaveAs(bool pdf)
    {
        if (Blank()) return; var name = string.Concat(_now.Title.Where(c => c is not ('/' or ':'))); if (await Pick.Save(_w, pdf ? "Save as PDF" : "Save as text", name + (pdf ? ".pdf" : ".txt"), pdf ? "pdf" : "txt") is not { } at) return;
        try { await File.WriteAllBytesAsync(at, pdf ? AsPdf() : Encoding.UTF8.GetBytes(WithAnswers)); _w.Toast("Saved", "Show in Finder", () => Mac.Reveal(at)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _w.Toast("It couldn't be saved there: " + e.Message); }
    }
    async Task OpenFile()
    {
        if (await Pick.Files(_w, "Open a text file as a sheet", "Text", false, "txt", "md") is not [var at, ..]) return;
        try { if (new FileInfo(at).Length > 400_000) { _w.Toast("That file is too long for a sheet"); return; } New(await File.ReadAllTextAsync(at)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _w.Toast("It couldn't be opened: " + e.Message); }
    }
    void MoreMenu() => _w.ShowMenu(
    [
        new(Glyph.Info, "What can I write?", () => _ = Help()), new("sf:number", Places is { } p ? $"Decimals: {p}" : "Decimals: as many as needed", () => Dispatcher.UIThread.Post(PlacesMenu)), new("-", "-", null), new(Glyph.Rename, "Rename…", () => _ = Rename(_now)), new(Glyph.Copy, "Copy with the answers", () => { if (!Blank()) _w.CopyText(WithAnswers, "Copied the sheet with its answers"); }),
        new("\uE749", "Print…", Print, Hint: "⌘P"), new(Glyph.Document, "Save as PDF…", () => _ = SaveAs(true)), new(Glyph.Download, "Save as text…", () => _ = SaveAs(false)), new("sf:folder", "Open a text file…", () => _ = OpenFile()), new("-", "-", null), new(Glyph.Delete, "Delete this sheet", () => Delete(_now), Danger: true),
    ], _more);
    void PlacesMenu() => _w.ShowMenu(new int?[] { null, 0, 1, 2, 3, 4, 6 }.Select(n => new MenuItemSpec(n == Places ? Glyph.Check : "", n is null ? "As many as needed" : n == 0 ? "Whole numbers" : $"{n} decimal{(n == 1 ? "" : "s")}", () => { _w.Settings.NotePlaces = n; _w.SaveSettings(); Work(); })).ToList(), _more, "Decimals in this notepad");
    public Task Help() => _w.InfoSheet("What can I write?", "Ordinary words are left out, so a line can say what it's for. Click a line to try it.",
    [
        ("Sums", ["12 + 8 × 3", "(5 + 3)^2", "√81", "20k / 12", "17 mod 5"]), ("Percentages", ["200 + 10%", "20% off $50", "8% of 1,200", "15 as % of 60", "50 to 75 as %"]), ("Names and totals", ["Rent = 1,200 €", "Rent × 12", "sum", "average", "line 1 × 2", "prev / 3"]),
        ("Units", ["5 km in miles", "3 m × 4 m", "5 ft 10 in in cm", "100 km / 2 h", "20 °C in °F", "8 L/100km in mpg"]), ("Money", ["$30 per hour × 6 hours", "20 € in USD", "0.30 €/kWh × 2 kW × 3 h"]), ("Dates and times", ["today + 3 weeks", "days until 24 Dec", "workdays between 1 Mar 2027 and 1 Apr 2027", "17:00 - 9:30", "1 h 45 min + 50 min"]), ("Show it another way", ["255 in hex", "0.375 as fraction", "10 / 3 to 2 decimals", "17 to nearest 5"]), ("Around the sums", ["# A heading", "// a remark", "Lunch: 2 × 12.50"]),
    ], line => { var t = _box.Text ?? ""; _box.CaretIndex = t.Length; _box.SelectedText = (t.Length > 0 && !t.EndsWith('\n') ? "\n" : "") + line; _box.Focus(); });
    public override string? CopyText => _box.SelectionStart != _box.SelectionEnd ? null : WithAnswers;
    public override bool Press(KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.Meta) return false; if (e.Key == Key.N) { New(); return true; } if (e.Key == Key.P) { Print(); return true; } if (e.Key == Key.F) { _sideOpen = true; Arrange(); _find.Box.Focus(); return true; } return false;
    }
    internal NoteEditor Box => _box; internal string Answers => string.Join('\n', _r.Select(r => r.Value is { } v ? NoteFormat.Text(v, Places, _w.Settings.Separators) : r.Error is { } e ? "! " + e : ""));
}
