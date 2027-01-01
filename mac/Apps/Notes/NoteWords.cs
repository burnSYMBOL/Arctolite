using Arctolite.Core.Apps.Notes;
using Arctolite.Services;
using AvaloniaEdit.Document;
using SkiaSharp;

namespace Arctolite.UI.Apps.Notes;

/// <summary>A word or a note's name that can be put in at the cursor.</summary>
sealed record Offer(string Title, string? Detail, string Icon, Action Take);

/// <summary>
/// The small list at the cursor. It never takes the keyboard: the text goes on being typed, and the window asks it about
/// the few keys it understands.
/// </summary>
sealed class WordList : Border
{
    const int Rows = 6, High = 36; readonly StackPanel _rows = new(); IReadOnlyList<Offer> _all = []; int _first, _at; AppPalette _p;
    public WordList(AppPalette p) { _p = p; Child = _rows; IsVisible = false; BorderThickness = new Thickness(1); CornerRadius = new CornerRadius(10); Padding = new Thickness(4); MinWidth = 180; MaxWidth = 380; HorizontalAlignment = HorizontalAlignment.Left; VerticalAlignment = VerticalAlignment.Top; BoxShadow = BoxShadows.Parse("0 6 22 0 #59000000"); AutomationProperties.SetName(this, "Suggestions"); Recolor(p); }
    public void Recolor(AppPalette p) { _p = p; Background = p.Card; BorderBrush = p.Line; if (IsVisible) Draw(); }
    public bool IsOpen => IsVisible; public IReadOnlyList<Offer> Offers => _all; public Offer? Chosen => IsVisible && _at < _all.Count ? _all[_at] : null;
    /// <summary>An arrow key was used, so Return means the chosen row.</summary>
    public bool Moved { get; private set; }
    public void Show(IReadOnlyList<Offer> all, bool same) { if (all.Count == 0) { Close(); return; } if (!same) Moved = false; var was = same && Moved ? Chosen?.Title : null; _all = all; _at = was is null ? 0 : Math.Max(0, all.ToList().FindIndex(o => o.Title == was)); if (_at == 0) Moved = Moved && was is not null; _first = 0; IsVisible = true; Draw(); }
    public void Close() { if (!IsVisible) return; IsVisible = false; _all = []; _rows.Children.Clear(); Moved = false; }
    public void Move(int by) { if (_all.Count == 0) return; Moved = true; _at = (_at + by + _all.Count) % _all.Count; Draw(); }
    void Draw()
    {
        _first = Math.Clamp(_first, Math.Max(0, _at - Rows + 1), _at); _rows.Children.Clear(); for (int i = _first; i < Math.Min(_all.Count, _first + Rows); i++)
        {
            int n = i; var o = _all[i]; var dock = new DockPanel(); var icon = Ui.Icon(o.Icon, 13, _p.SubText); icon.Width = 26; icon.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(icon, Dock.Left); dock.Children.Add(icon); if (o.Detail is not null) { var d = Ui.Text(o.Detail, 11.5, _p.SubText); d.Margin = new Thickness(12, 0, 2, 0); d.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(d, Dock.Right); dock.Children.Add(d); }
            var t = Ui.Text(o.Title, 13.5, _p.Text); t.TextTrimming = TextTrimming.CharacterEllipsis; t.VerticalAlignment = VerticalAlignment.Center; dock.Children.Add(t); var row = new Border { Child = dock, MinHeight = High, Padding = new Thickness(6, 2, 8, 2), CornerRadius = new CornerRadius(7), Background = i == _at ? _p.CardHover : Brushes.Transparent, Cursor = Cursors.Hand }; AutomationProperties.SetName(row, o.Title); if (i == _at) AutomationProperties.SetItemStatus(row, "Selected");
            row.PointerPressed += (_, e) => { e.Handled = true; if (e.GetCurrentPoint(row).Properties.IsLeftButtonPressed) { _at = n; var take = o.Take; Close(); take(); } }; _rows.Children.Add(row);
        }
    }
    /// <summary>Below the cursor, or above it when there's no room.</summary>
    public void Place(Rect caret, Size room) { Measure(Size.Infinity); double w = Math.Max(DesiredSize.Width, MinWidth), h = DesiredSize.Height, x = Math.Clamp(caret.X - 30, 4, Math.Max(4, room.Width - w - 4)), y = caret.Bottom + 4; if (y + h > room.Height && caret.Y - h - 4 >= 0) y = caret.Y - h - 4; Margin = new Thickness(x, y, 0, 0); }
}

static class NoteWords
{
    public static bool IsWord(char c) => char.IsLetterOrDigit(c) || c is '_' or '$';
    /// <summary>Words of the text that go on from what's typed: the nearest first, the same capitals before others.</summary>
    public static List<string> Like(string text, int from, int length, int most = 30)
    {
        var start = text.AsSpan(from, length); var near = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < text.Length;)
        {
            if (!IsWord(text[i])) { i++; continue; } int a = i; while (i < text.Length && IsWord(text[i])) i++; int n = i - a; if (a == from || n <= length || n > 80 || !text.AsSpan(a, length).Equals(start, StringComparison.OrdinalIgnoreCase)) continue;
            var w = text.Substring(a, n); int far = Math.Abs(a - from); if (!near.TryGetValue(w, out int old) || far < old) near[w] = far;
        }
        var typed = start.ToString(); return near.OrderByDescending(k => k.Key.StartsWith(typed, StringComparison.Ordinal)).ThenBy(k => k.Value).Take(most).Select(k => k.Key).ToList();
    }
    static Task<IReadOnlyList<string>>? _fonts;
    /// <summary>The Mac's fonts whose letters are all equally wide. Looked for once, in the background.</summary>
    public static Task<IReadOnlyList<string>> CodeFonts() => _fonts ??= Task.Run<IReadOnlyList<string>>(() =>
    {
        var all = new List<string>(); foreach (var name in SKFontManager.Default.FontFamilies) { if (name.Length == 0 || name[0] == '.' || name.Contains("Emoji", StringComparison.Ordinal) || name.Contains("Braille", StringComparison.Ordinal) || name == "LastResort") continue; using var t = SKTypeface.FromFamilyName(name); if (t is null || t.FamilyName != name || !t.ContainsGlyphs("iWm0{.")) continue; using var f = new SKFont(t, 100); float w = f.MeasureText("i"); if (w > 20 && "Wm0{.".All(c => Math.Abs(f.MeasureText(c.ToString()) - w) < .5f)) all.Add(name); }
        return all.Distinct().OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToList();
    });
}

public sealed partial class NotesWindow
{
    // ───────── suggestions while typing ─────────

    WordList _offers = null!; int _offerTurn, _offerFrom = -1; bool _offerLinks, _offerAsked; internal WordList Offers => _offers;
    void BuildOffers()
    {
        _offers = new WordList(P); _panes.Children.Add(_offers); _area.LostFocus += (_, _) => CloseOffers(); _area.TextView.ScrollOffsetChanged += (_, _) => { if (_offers.IsOpen) PlaceOffers(); };
        _area.Caret.PositionChanged += (_, _) => { if (_offers.IsOpen) Dispatcher.UIThread.Post(() => { if (_offers.IsOpen) Suggest(goingOn: true); }, DispatcherPriority.Input); };
    }
    void CloseOffers() { _offerTurn++; _offerFrom = -1; _offerAsked = false; _offers.Close(); }
    void PlaceOffers() { var c = _caret.Main(); var tv = _area.TextView; if (c == default || c.Bottom < 0 || c.Y > tv.Bounds.Height || tv.TranslatePoint(c.Position, _panes) is not { } p) { CloseOffers(); return; } _offers.Place(new Rect(p, c.Size), _panes.Bounds.Size); }

    /// <summary>Looks what could go on from here: notes after [[, and in code words that are already in the file. In ordinary writing words come only when asked for (⌥Esc).</summary>
    void Suggest(bool asked = false, bool goingOn = false)
    {
        if (_active is not { Waiting: null } t || _multi.Active || _ed.IsReadOnly || !_area.Selection.IsEmpty || Busy || _ed.Document != t.Document) { CloseOffers(); return; }
        int at = _ed.CaretOffset; var line = Doc.GetLineByOffset(at); if (at - line.Offset > 5000) { CloseOffers(); return; } var before = Doc.GetText(line.Offset, at - line.Offset); int open = Prose ? before.LastIndexOf("[[", StringComparison.Ordinal) : -1;
        if (open >= 0 && before.IndexOfAny([']', '|', '#', '`'], open) < 0 && !_look.InCode(Doc, line.LineNumber)) { int from = line.Offset + open + 2; if (goingOn && (!_offerLinks || from != _offerFrom)) { CloseOffers(); return; } Notes(from, before[(open + 2)..]); return; }
        int a = at; while (a > line.Offset && NoteWords.IsWord(Doc.GetCharAt(a - 1))) a--; if (goingOn && (_offerLinks || a != _offerFrom)) { CloseOffers(); return; } if (asked) _offerAsked = true; bool go = _offerAsked || S.Complete && !Prose && t.Language.Name is not (NotesSyntax.PlainText or "Markdown") && at - a >= 3;
        if (!go || at == a || char.IsDigit(Doc.GetCharAt(a)) || at < Doc.TextLength && NoteWords.IsWord(Doc.GetCharAt(at))) { CloseOffers(); return; } Go(Words(t, a, at - a));
    }
    async Task Words(NotesTab t, int from, int length)
    {
        int turn = ++_offerTurn; bool same = _offers.IsOpen && !_offerLinks && _offerFrom == from, asked = _offerAsked; int start = Math.Max(0, from - 500_000); var part = Doc.CreateSnapshot(start, Math.Min(Doc.TextLength - start, 1_000_000)); var words = await Task.Run(() => NoteWords.Like(part.Text, from - start, length)); if (turn != _offerTurn || _active != t || _ed.CaretOffset != from + length) return;
        if (words.Count == 0) { CloseOffers(); if (asked) Toast("No word here starts like that."); return; } _offerFrom = from; _offerLinks = false; _offers.Show(words.Select(w => new Offer(w, null, "sf:textformat.abc", () => Take(from, w))).ToList(), same); PlaceOffers();
    }
    void Notes(int from, string typed)
    {
        ++_offerTurn; bool same = _offers.IsOpen && _offerLinks && _offerFrom == from; if (!NoteLibrary.Read) Go(NoteLibrary.Refresh()); var all = NoteLibrary.Notes.Where(n => !n.Locked && n.Path != _active?.Path && n.Title.Length > 0).OrderByDescending(n => n.Edited); var fit = typed.Trim().Length == 0 ? all.Take(30).ToList() : FuzzyMatcher.Filter(all, typed.Trim(), n => n.Title, 30).Select(x => x.item).ToList();
        if (fit.Count == 0) { CloseOffers(); return; } _offerFrom = from; _offerLinks = true; _offers.Show(fit.Select(n => new Offer(n.Title, n.Folder.Length > 0 ? n.Folder.Replace("/", " › ") : null, "sf:note.text", () => Take(from, NoteLinks.NameOf(n), link: true))).ToList(), same); PlaceOffers();
    }
    void Take(int from, string text, bool link = false)
    {
        CloseOffers(); int to = _ed.CaretOffset; if (to < from || _ed.IsReadOnly) return; int after = link && to + 2 <= Doc.TextLength && Doc.GetText(to, 2) == "]]" ? 2 : 0; var put = link ? text + "]]" : text; Doc.Replace(from, to - from + after, put); _ed.CaretOffset = from + put.Length; _area.Caret.BringCaretToView(); _area.Focus();
    }
    /// <summary>The keys the list understands. Return is a new line unless an arrow chose a row (or it's a link); Tab takes the word.</summary>
    bool OfferKey(Key k, KeyModifiers m)
    {
        if (!_offers.IsOpen) return false; if (m != KeyModifiers.None) { if (k is not (Key.LeftShift or Key.RightShift)) CloseOffers(); return false; }
        switch (k)
        {
            case Key.Escape: CloseOffers(); return true; case Key.Down: _offers.Move(1); return true; case Key.Up: _offers.Move(-1); return true;
            case Key.Tab: case Key.Enter when _offerLinks || _offers.Moved: if (_offers.Chosen is not { } o) return false; o.Take(); return true; case Key.Enter: CloseOffers(); return false; default: return false;
        }
    }

    // ───────── the letters of code ─────────

    const string UsualFont = "SF Mono, Menlo, Monaco"; internal static string FontName => S.FontFamily == UsualFont ? "Usual" : S.FontFamily.Split(',')[0].Trim();
    async Task ChooseCodeFont()
    {
        var fonts = await NoteWords.CodeFonts(); var got = await Sheets.Show<string?>(done =>
        {
            var list = new StackPanel(); void Add(string name, string family, string say)
            {
                bool on = S.FontFamily == family; var tick = Ui.Icon(on ? Glyph.Check : "", 14, Skin.AccentInk); tick.Width = 28; tick.VerticalAlignment = VerticalAlignment.Center; var t = Ui.Text(name, 14, Skin.Text, FontWeight.SemiBold); var sample = Ui.Text("if (a[0] != 'O') return 1lI; // {}", 14, Skin.SubText); sample.FontFamily = new FontFamily(family); sample.TextTrimming = TextTrimming.CharacterEllipsis; DockPanel.SetDock(tick, Dock.Left);
                var b = Calendar.TimeKit.Pressable(new DockPanel { Children = { tick, new StackPanel { Children = { t, sample } } } }, () => done(family), on ? say + ", chosen" : say); b.MinHeight = 52; b.Padding = new Thickness(8, 6); b.Margin = new Thickness(0, 0, 8, 2); list.Children.Add(b);
            }
            Add("Usual (SF Mono or Menlo)", UsualFont, "Usual letters"); foreach (var f in fonts) Add(f, f + ", " + UsualFont, f); var no = new GlassButton(null, "Cancel"); no.Click += () => done(null);
            return new StackPanel { Children = { SheetHost.Header("Letters for code", "The fonts on this Mac whose letters are all equally wide. More can be added with Font Book."), new ScrollViewer { Content = list, MaxHeight = Math.Max(180, Bounds.Height - 260) }, SheetHost.Buttons(no) } };
        }, 520);
        if (got is null) return; S.FontFamily = got; SettingsChanged();
    }
}
