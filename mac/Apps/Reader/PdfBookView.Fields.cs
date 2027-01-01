using Avalonia.Styling;
namespace Arctolite.UI.Apps.Reader;

/// <summary>Filling in a PDF's form right on the page, and reading the words of scanned pages.</summary>
public sealed partial class PdfBookView
{
    readonly Dictionary<int, List<PdfField>> _fields = new(); Control? _typing; PdfField? _typingAt; TextBox? _typingBox; bool _fieldsTold; ScanText? _scans; Debouncer? _scanSave;
    static readonly IBrush FieldInk = new SolidColorBrush(Color.FromArgb(0x24, 0x0A, 0x84, 0xFF)).ToImmutable();
    /// <summary>The first field came into sight: something can be filled in here.</summary>
    public event Action? FormFound;
    internal IReadOnlyList<PdfField> FieldsNow(int page) => _fields.GetValueOrDefault(page) ?? []; public bool HasFields => _fields.Values.Any(f => f.Count > 0); internal PdfField? Typing => _typingAt;

    /// <summary>What was filled in before goes back into the pages.</summary>
    static void Refill(Pdf pdf, BookEntry book) { foreach (var (k, v) in book.Fields.ToList()) if (k.Split(':') is [var p, var i] && int.TryParse(p, out int page) && int.TryParse(i, out int index)) pdf.Fill(page, index, v); }
    void NeedFields(int page)
    {
        if (_fields.ContainsKey(page) || _pdf is not { } pdf) return; _fields[page] = []; int turned = _turned; Task.Run(() => pdf.FieldsOf(page)).ContinueWith(t => { if (_closed || turned != _turned || !t.IsCompletedSuccessfully || t.Result.Count == 0) return; _fields[page] = t.Result; _face.InvalidateVisual(); if (!_fieldsTold) { _fieldsTold = true; FormFound?.Invoke(); } }, TaskScheduler.FromCurrentSynchronizationContext());
    }
    PdfField? FieldAt(Point p) => PageAt(p) is { } at && _fields.TryGetValue(at.Page, out var l) ? l.LastOrDefault(f => f.Box.Inflate(new Thickness(0.004)).Contains(at.F)) : null;
    Rect? OnScreen(PdfField f) { foreach (var (p, r) in _map.Visible(_at)) if (p == f.Page) return new Rect(r.X + f.Box.X * r.Width, r.Y + f.Box.Y * r.Height, f.Box.Width * r.Width, f.Box.Height * r.Height); return null; }

    void Tapped(PdfField f)
    {
        switch (f.Kind)
        {
            case PdfFieldKind.Check: Put(f, f.Value == "1" ? "0" : "1"); break; case PdfFieldKind.Radio: Put(f, "1"); break;
            case PdfFieldKind.Choice when f.Options.Length > 0: Choices(f); break; default: Type(f); break;
        }
    }
    void Choices(PdfField f)
    {
        if (OnScreen(f) is not { } r) return; var items = f.Options.Select(o => new MenuItemSpec(o == f.Value ? Glyph.Check : " ", o, () => Put(f, o))).ToList(); if (f.Typed) { items.Add(new("-", "-", null)); items.Add(new(G.Rename, "Something Else…", () => Type(f))); } if (f.Value.Length > 0) items.Add(new(G.Close, "Leave Empty", () => Put(f, ""))); _w.ShowMenuAt(items, _face, r);
    }
    /// <summary>A text box right over the field, as big as it is.</summary>
    void Type(PdfField f)
    {
        EndTyping(); if (OnScreen(f) is not { } r) return; _typingAt = f; double line = f.Lines ? Math.Min(15, r.Height * 0.4) : Math.Clamp(r.Height * 0.6, 11, 24);
        var box = _typingBox = new TextBox { Text = f.Value, FontSize = line, AcceptsReturn = f.Lines, TextWrapping = f.Lines ? TextWrapping.Wrap : TextWrapping.NoWrap, Padding = new Thickness(4, f.Lines ? 3 : 0), MinHeight = 0, MinWidth = 0, VerticalContentAlignment = f.Lines ? VerticalAlignment.Top : VerticalAlignment.Center, Background = Brushes.White, Foreground = Brushes.Black, CaretBrush = Brushes.Black, BorderThickness = new Thickness(0), MaxLength = f.Most, PasswordChar = f.Secret ? '•' : '\0' };
        AutomationProperties.SetName(box, f.Name.Length > 0 ? f.Name : "Field"); foreach (var state in new[] { "", ":pointerover", ":focus" }) box.Styles.Add(new Style(x => (state == "" ? x.OfType<TextBox>() : x.OfType<TextBox>().Class(state)).Template().Name("PART_BorderElement")) { Setters = { new Setter(Border.BackgroundProperty, Brushes.White), new Setter(Border.BorderThicknessProperty, new Thickness(0)), new Setter(Border.BoxShadowProperty, default(BoxShadows)) } });
        foreach (var state in new[] { ":pointerover", ":focus" }) box.Styles.Add(new Style(x => x.OfType<TextBox>().Class(state)) { Setters = { new Setter(TextBox.ForegroundProperty, Brushes.Black) } });
        _typing = new Border { Child = box, BorderBrush = new SolidColorBrush(Color.FromRgb(0x0A, 0x84, 0xFF)), BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(4), ClipToBounds = true, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top }; PlaceTyping(); Children.Add(_typing);
        box.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; var keep = _typingAt; _typingAt = null; EndTyping(); _face.Focus(); } else if (e.Key == Key.Tab) { e.Handled = true; Step(f, e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? -1 : 1); } else if (e.Key == Key.Enter && (!f.Lines || e.KeyModifiers.HasFlag(KeyModifiers.Meta))) { e.Handled = true; EndTyping(); _face.Focus(); }
        }, RoutingStrategies.Tunnel); box.LostFocus += (_, _) => { if (_typingBox == box) Dispatcher.UIThread.Post(() => { if (_typingBox == box && !box.IsFocused && _w.IsActive) EndTyping(); }); }; Dispatcher.UIThread.Post(() => { box.Focus(); box.SelectAll(); }, DispatcherPriority.Input);
    }
    void PlaceTyping() { if (_typing is not { } t || _typingAt is not { } f) return; if (OnScreen(f) is not { } r) { EndTyping(); return; } t.Margin = new Thickness(r.X - 2, r.Y - 2, 0, 0); t.Width = Math.Max(60, r.Width + 4); t.Height = Math.Max(26, r.Height + 4); }
    /// <summary>What was typed is kept (Esc takes it back before it gets here).</summary>
    internal void EndTyping() { var (box, f, t) = (_typingBox, _typingAt, _typing); _typingBox = null; _typingAt = null; _typing = null; if (t is not null) Children.Remove(t); if (box is not null && f is not null && (box.Text ?? "") != f.Value) Put(f, box.Text ?? ""); }
    /// <summary>Tab: on to the next field to type in, on this page or a later one.</summary>
    async void Step(PdfField from, int dir)
    {
        EndTyping(); if (_pdf is not { } pdf) return; for (int p = from.Page, n = 0; p >= 0 && p < _sizes.Count && n < 12; p += dir, n++)
        {
            if (!_fields.TryGetValue(p, out var l) || l.Count == 0) { int q = p; l = await Task.Run(() => pdf.FieldsOf(q)); if (_closed) return; _fields[p] = l; } var typed = l.Where(f => f.Kind == PdfFieldKind.Text).ToList(); int at = p == from.Page ? typed.FindIndex(f => f.Index == from.Index) : dir > 0 ? -1 : typed.Count; if (at + dir < 0 || at + dir >= typed.Count) continue; var to = typed[at + dir];
            if (OnScreen(to) is not { } r || r.Y < 70 || r.Bottom > _face.Bounds.Height - 60) { ShowPage(to.Page, Math.Max(0, to.Box.Y - 0.25), false); await Task.Delay(60); if (_closed) return; } Type(_fields[p].FirstOrDefault(f => f.Index == to.Index) ?? to); return;
        }
        _face.Focus();
    }
    async void Put(PdfField f, string value)
    {
        if (_pdf is not { } pdf) return; if (f.Most > 0 && value.Length > f.Most) value = value[..f.Most]; var changed = await Task.Run(() => pdf.Fill(f.Page, f.Index, value)); if (_closed) return; if (changed.Count == 0) { Failed?.Invoke("This field can't be filled in."); return; }
        // (A password is laid over the page while it's open, never kept.)
        if (!f.Secret) { _book.Fields[f.Key] = value; if (f.Kind == PdfFieldKind.Radio) foreach (var o in _fields.Values.SelectMany(l => l).Where(o => o.Kind == PdfFieldKind.Radio && o.Name == f.Name && o.Key != f.Key)) _book.Fields.Remove(o.Key); } foreach (int p in changed) { var l = await Task.Run(() => pdf.FieldsOf(p)); if (_closed) return; _fields[p] = l; _pics?.Again(p); } Ask(); _face.InvalidateVisual(); FieldsChanged?.Invoke();
    }
    public event Action? FieldsChanged;
    /// <summary>The book is being closed while something is typed: kept as it stands.</summary>
    void KeepTyping() { if (_typingBox is { } box && _typingAt is { Secret: false } f && (box.Text ?? "") != f.Value) _book.Fields[f.Key] = box.Text ?? ""; }
    public Task<bool> SaveFilled(string to) { EndTyping(); var pdf = _pdf; return pdf is null ? Task.FromResult(false) : Task.Run(() => pdf.SaveCopy(to)); }

    // ───────── scans ─────────

    ScanText Scans { get { if (_scans is null) { _scans = ScanText.Load(_book.Id); } return _scans; } }
    void KeepScans() => Dispatcher.UIThread.Post(() => (_scanSave ??= new Debouncer(TimeSpan.FromSeconds(2))).Run(SaveScans)); void SaveScans() { if (_scans is { } s && _book.Id is { Length: > 0 } id) Task.Run(() => s.Save(id)); }
    /// <summary>Pages that are only pictures, not read yet.</summary>
    public Task<List<int>> UnreadScans(CancellationToken stop) => _words is { } w ? w.Unread(_sizes.Count, stop) : Task.FromResult(new List<int>());
    /// <summary>Reads them all, one after the other; <paramref name="done"/> hears how many are.</summary>
    public async Task ReadScans(List<int> pages, Action<int> done, CancellationToken stop) { for (int i = 0; i < pages.Count && !_closed; i++) { stop.ThrowIfCancellationRequested(); await _words!.ReadScan(pages[i]); done(i + 1); } SaveScans(); }
    public bool SearchMissedScans => _words is { Missed: true };
}
