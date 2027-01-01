using System.Globalization;
using Arctolite.Core.Apps.Bible;
using Arctolite.Services;
using Arctolite.UI.Apps.Calendar;
using Arctolite.UI.Apps.Music;

namespace Arctolite.UI.Apps.Bible;

/// <summary>Footnotes, related passages, verses by heart, prayers and plans of one's own.</summary>
public sealed partial class BibleWindow
{
    static BibleExtras X => BibleApp.Extras;
    static DateOnly Today => DateOnly.FromDateTime(DateTime.Now);

    // ───────── the Bible that's inside ─────────

    /// <summary>The first start: the app's own Bible is written out while the window is there already.</summary>
    async Task Prepare(bool show)
    {
        try { await BibleApp.AddBuiltIn(); if (show) ShowTab(_tab); Reminders.Sync(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException) { Log.Warn("Built-in Bible: " + ex.Message); if (show) ShowTab(_tab); Toast("The Bible inside the app couldn't be saved: " + ex.Message); }
    }

    // ───────── footnotes ─────────

    ILookup<int, VerseFootnote> _footnotes = Array.Empty<VerseFootnote>().ToLookup(_ => 0); readonly Dictionary<(int Verse, int Index), char> _letters = new();

    void ReadFootnotes(BibleText text) { _letters.Clear(); _footnotes = text.Footnotes(S.Book, S.Chapter); int n = 0; foreach (var v in _verses) for (int i = 0, c = _footnotes[v.Number].Count(); i < c; i++) _letters[(v.Number, i)] = (char)('a' + n++ % 26); }
    IEnumerable<(int, char, int)> NotesOf(Verse v) => !S.Footnotes || !_verses.Contains(v) ? [] : _footnotes[v.Number].Select((f, i) => (f.At, _letters.GetValueOrDefault((v.Number, i), 'a'), i));

    void ShowFootnote(Verse v, int index)
    {
        var f = _footnotes[v.Number].ElementAtOrDefault(index); if (f is null) return;
        Do(Sheets.Show<bool>(done => { var s = new StackPanel(); s.Children.Add(SheetHost.Header($"Footnote {_letters.GetValueOrDefault((v.Number, index), 'a')}", v.Reference.ToString())); var t = new SelectableTextBlock { Text = f.Text, TextWrapping = TextWrapping.Wrap, FontSize = 17, LineHeight = 26, Foreground = Skin.Text }; Scripture(t); s.Children.Add(t); var more = new GlassButton(G.Link, "Related passages"); more.Click += () => { done(true); Do(ShowRelated([v.Number])); }; var ok = new GlassButton(null, "Done", accent: true); ok.Click += () => done(true); s.Children.Add(SheetHost.Buttons(more, ok)); return s; }, 480));
    }

    // ───────── related passages ─────────

    /// <summary>What else the Bible says about a verse: its footnotes, then the passages that belong to it, best first.</summary>
    async Task ShowRelated(IReadOnlyList<int> verses)
    {
        if (verses.Count == 0) return; int book = S.Book, chapter = S.Chapter; var refs = await Task.Run(() => verses.SelectMany(v => CrossReferences.For(book, chapter, v).Select((r, i) => (r, i))).OrderBy(x => x.i).Select(x => x.r).Distinct().Take(120).ToList());
        var text = BibleApp.Text(BibleApp.Current?.Id); var label = new BibleReference(book, chapter, verses[0], null, verses.Count > 1 ? verses[^1] : null);
        var to = await Sheets.Show<BibleReference?>(done =>
        {
            var s = new StackPanel(); s.Children.Add(SheetHost.Header("Related passages", refs.Count == 0 ? label.ToString() : $"{label} · {refs.Count} passage{(refs.Count == 1 ? "" : "s")}, the most helpful first")); var list = new StackPanel { Margin = new Thickness(0, 0, 14, 0) };
            foreach (var v in verses) foreach (var f in _footnotes[v]) { var t = Ui.Text($"{chapter}:{v} · {f.Text}", 14, Skin.SubText, wrap: true); t.Margin = new Thickness(4, 0, 0, 10); list.Children.Add(t); }
            if (refs.Count == 0) list.Children.Add(Ui.Text("No other passages are listed for this verse.", 15, Skin.SubText, wrap: true));
            var rows = refs.Select(r => (Func<Control>)(() =>
            {
                var words = text?.Passage(r) is { Count: > 0 } p ? string.Join(" ", p.Select(v => v.Text)) : "(not in this translation)"; var c = new StackPanel(); c.Children.Add(Ui.Text(r.ToString(), 14, Skin.AccentInk, FontWeights.SemiBold)); var t = Ui.Text(words.Length > 320 ? words[..320].TrimEnd() + "…" : words, 15, Skin.Text, wrap: true); Scripture(t); t.LineHeight = 22; t.Margin = new Thickness(0, 3, 0, 0); c.Children.Add(t);
                var b = new Border { Child = c, Padding = new Thickness(12, 9), CornerRadius = new CornerRadius(12), Background = Skin.Hover, Margin = new Thickness(0, 0, 0, 8) }; AutomationProperties.SetName(b, r + ": " + words); Kit.Pressable(b, () => done(r)); return b;
            })).ToList();
            var sv = (ScrollViewer)TimeKit.Scroll(list, Room(480, 200)); Lazy(sv, list, rows, 12); s.Children.Add(sv); if (refs.Count > 0) { var by = Ui.Text(CrossReferences.Credit, 12, Skin.SubText); by.Margin = new Thickness(0, 8, 0, 0); s.Children.Add(by); } var ok = new GlassButton(null, "Done", accent: true); ok.Click += () => done(null); s.Children.Add(SheetHost.Buttons(ok)); return s;
        }, 620);
        if (to is null) return; GoTo(to); Toast($"{to}. ⌘[ goes back to {label}.");
    }

    // ───────── by heart ─────────

    void LearnSelection()
    {
        if (SelectedReference() is not { } r) return; if (r.LastVerse - r.FirstVerse > 9) { Toast("Choose up to ten verses to learn at a time."); return; }
        if (X.Memory.Any(m => m.Reference == r)) Toast($"{r} is on your list already", "Practise", () => Do(Practise(X.Memory.First(m => m.Reference == r))));
        else { var m = new MemoryVerse { Book = r.Book, Chapter = r.Chapter, Verse = r.FirstVerse, EndVerse = r.EndVerse }; X.Memory.Add(m); BibleApp.SaveExtras(); Toast($"{r}: on your list to learn by heart", "Practise", () => Do(Practise(m))); }
        ClearSelection();
    }

    /// <summary>Practising a verse: more and more of its words are hidden, then the reader says whether they knew it.</summary>
    async Task Practise(MemoryVerse m)
    {
        if (Sheets.IsOpen) return; var words = BibleApp.Text(BibleApp.Current?.Id)?.Passage(m.Reference) is { Count: > 0 } p ? string.Join(" ", p.Select(v => v.Text)) : ""; if (words.Length == 0) { Toast($"This translation doesn't have {m.Reference}."); return; }
        bool? knew = await Sheets.Show<bool?>(done =>
        {
            int step = m.Known == 0 ? 0 : 4; bool peek = false; var s = new StackPanel(); s.Children.Add(SheetHost.Header(m.Reference.ToString(), "Say it aloud. Hide more and more of it until you don't need the words.")); var t = Ui.Text("", 20, Skin.Text, wrap: true); Scripture(t); t.LineHeight = 32; AutomationProperties.SetName(t, "The verse"); var hold = new Border { Child = t, MinHeight = 90, Padding = new Thickness(14, 10), CornerRadius = new CornerRadius(14), Background = Skin.Hover }; var scroll = TimeKit.Scroll(hold, Room(360, 250)); s.Children.Add(scroll);
            var less = new GlassButton(null, "Show more"); var more = new GlassButton(null, "Hide more"); var look = new GlassButton(null, "Look"); void Set() { t.Text = ByHeart.Hide(words, peek ? 0 : step); less.IsEnabled = step > 0 && !peek; more.IsEnabled = step < 4 && !peek; look.IsEnabled = step > 0; if (look.Child is Panel k && k.Children.OfType<TextBlock>().LastOrDefault() is { } l) l.Text = peek ? "Hide again" : "Look"; }
            less.Click += () => { step--; Set(); }; more.Click += () => { step++; Set(); }; look.Click += () => { peek = !peek; Set(); }; var row = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) }; foreach (var b in new[] { more, less, look }) { b.Margin = new Thickness(0, 0, 8, 8); row.Children.Add(b); } s.Children.Add(row); Set();
            var close = new GlassButton(null, "Close"); close.Click += () => done(null); var no = new GlassButton(null, "Not yet"); no.Click += () => done(false); var yes = new GlassButton(Glyph.Check, "I knew it", accent: true); yes.Click += () => done(true); s.Children.Add(SheetHost.Buttons(close, no, yes)); return s;
        }, 600);
        if (knew is not { } k2) return; m.Answer(k2, Today); BibleApp.SaveExtras(); int days = m.Due.DayNumber - Today.DayNumber; Toast(k2 ? $"Well done. It comes up again in {(days == 1 ? "a day" : days + " days")}." : "It comes up again tomorrow.");
        if (X.Memory.Where(x => x != m && x.Due <= Today).OrderBy(x => x.Due).FirstOrDefault() is { } next && await Sheets.Confirm("The next one?", next.Reference.ToString(), "Practise")) await Practise(next);
    }

    IEnumerable<Func<Control>> MemoryRows(Func<BibleReference, string> verse, Func<string, bool> match)
    {
        var due = X.Memory.Where(m => m.Due <= Today).OrderBy(m => m.Due).ToList();
        if (due.Count > 0 && _notesFind.Length == 0) yield return () => { var b = new GlassButton("sf:brain", due.Count == 1 ? "Practise 1 verse" : $"Practise {due.Count} verses", accent: true) { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 14) }; b.Click += () => Do(Practise(due[0])); return b; };
        foreach (var m in X.Memory.OrderBy(m => m.Due).ThenBy(m => m.Added)) { var words = verse(m.Reference); if (!match(m.Reference + " " + words)) continue; int days = m.Due.DayNumber - Today.DayNumber; yield return () => LibraryRow(m.Reference, words, null, m.Added, () => { X.Memory.Remove(m); BibleApp.SaveExtras(); Toast("Taken off your list", "Undo", () => { X.Memory.Add(m); BibleApp.SaveExtras(); }); }, open: () => Do(Practise(m)), says: m.Known == 0 ? "new" : $"known {m.Known} time{(m.Known == 1 ? "" : "s")} in a row · {(days <= 0 ? "today" : days == 1 ? "tomorrow" : $"in {days} days")}"); }
    }

    // ───────── prayers ─────────

    async Task EditPrayer(Prayer? p)
    {
        var text = await Sheets.Show<string?>(done =>
        {
            var s = new StackPanel(); s.Children.Add(SheetHost.Header(p is null ? "Something to pray for" : "Prayer", "Only on this Mac.")); var box = new GlassTextBox("Who or what for", p?.Text ?? "", 16); box.Box.AcceptsReturn = true; box.Box.TextWrapping = TextWrapping.Wrap; box.Box.MinHeight = 90; box.Box.MaxHeight = Room(280, 220); box.Box.VerticalContentAlignment = VerticalAlignment.Top; s.Children.Add(box); var cancel = new GlassButton(null, "Cancel"); cancel.Click += () => done(null); var save = new GlassButton(null, "Save", accent: true); save.Click += () => done(box.Text); s.Children.Add(SheetHost.Buttons(cancel, save)); box.Loaded += (_, _) => { box.Box.Focus(); box.Box.CaretIndex = box.Text.Length; }; return s;
        }, 540);
        if (string.IsNullOrWhiteSpace(text)) return; if (p is null) X.Prayers.Add(new Prayer { Text = text.Trim() }); else p.Text = text.Trim(); BibleApp.SaveExtras();
    }

    IEnumerable<Func<Control>> PrayerRows(Func<string, bool> match)
    {
        if (_notesFind.Length == 0) yield return () => { var b = new GlassButton(Glyph.Add, "Add a prayer", accent: X.Prayers.Count == 0) { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 14) }; b.Click += () => Do(EditPrayer(null)); return b; };
        foreach (var p in X.Prayers.OrderBy(p => p.Answered is not null).ThenByDescending(p => p.Answered ?? p.Added)) if (match(p.Text)) yield return () => PrayerRow(p);
    }
    Border PrayerRow(Prayer p)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") }; bool done = p.Answered is not null; var tick = new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(13), Background = done ? P.AccentInk : Brushes.Transparent, BorderBrush = done ? P.AccentInk : P.SubText, BorderThickness = new Thickness(2), Child = done ? Ui.Icon(Glyph.Check, 12, P.Background) : null }; var hit = new Border { Child = tick, Padding = new Thickness(6), Background = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(-4, -4, 8, 0) }; AutomationProperties.SetName(hit, done ? "Answered: take the tick away" : "Mark as answered"); hit.ToolTip = AutomationProperties.GetName(hit); Kit.Pressable(hit, () => { p.Answered = done ? null : DateTime.Now; BibleApp.SaveExtras(); }); g.Children.Add(hit);
        var s = new StackPanel(); var t = Text(p.Text, 16, wrap: true, sub: done); s.Children.Add(t); s.Children.Add(Text((done ? "Answered " + p.Answered!.Value.ToString("d MMM yyyy", CultureInfo.CurrentCulture) : "Since " + p.Added.ToString("d MMM yyyy", CultureInfo.CurrentCulture)), 12.5, sub: true)); var open = new Border { Child = s, Background = Brushes.Transparent }; AutomationProperties.SetName(open, "Prayer: " + p.Text); Kit.Pressable(open, () => Do(EditPrayer(p))); Grid.SetColumn(open, 1); g.Children.Add(open);
        var del = IconButton(Glyph.Close, "Remove", () => { X.Prayers.Remove(p); BibleApp.SaveExtras(); Toast("Prayer removed", "Undo", () => { X.Prayers.Add(p); BibleApp.SaveExtras(); }); }, 40); del.VerticalAlignment = VerticalAlignment.Top; Grid.SetColumn(del, 2); g.Children.Add(del); var card = Card(g, 16, new Thickness(14, 12, 8, 12)); card.Margin = new Thickness(0, 0, 0, 8); return card;
    }

    // ───────── a plan of one's own ─────────

    async Task MakePlan()
    {
        var made = await Sheets.Show<OwnPlan?>(done =>
        {
            var s = new StackPanel(); s.Children.Add(SheetHost.Header("Your own plan", "Choose what to read and for how long; the days come out about equally long.")); var name = new GlassTextBox("Name", "", 16); var what = new GlassTextBox("Genesis, Psalms 1-50, John - Acts", "", 16); var days = new GlassTextBox("Days", "30", 16) { Width = 110, HorizontalAlignment = HorizontalAlignment.Left }; var says = Ui.Text("", 14, Skin.SubText, wrap: true); says.Margin = new Thickness(4, 10, 0, 0);
            var go = new GlassButton(Glyph.Add, "Make plan", accent: true); OwnPlan? Read() { var c = BiblePlans.Chapters(what.Text, out var wrong); go.IsEnabled = false; if (what.Text.Trim().Length == 0) { says.Text = "Books, chapters or both, with commas between them."; return null; } if (wrong is not null) { says.Text = $"“{wrong}” isn't a book or passage."; return null; } if (!int.TryParse(days.Text.Trim(), out int n) || n < 1) { says.Text = "How many days?"; return null; } if (n > c.Count) { says.Text = $"That's {c.Count} chapter{(c.Count == 1 ? "" : "s")}: choose {c.Count} days or fewer."; return null; } go.IsEnabled = true; says.Text = $"{c.Count} chapter{(c.Count == 1 ? "" : "s")}, about {Math.Max(1, (int)Math.Round(c.Count / (double)n))} a day. Day 1: {BiblePlans.Split(c, n)[0].Title}."; return new OwnPlan { Name = name.Text.Trim() is { Length: > 0 } t ? t : what.Text.Trim(), Passages = what.Text.Trim(), Days = n }; }
            what.Box.TextChanged += (_, _) => Read(); days.Box.TextChanged += (_, _) => Read(); s.Children.Add(TimeKit.Caption("Name")); s.Children.Add(name); s.Children.Add(TimeKit.Caption("What to read")); s.Children.Add(what); s.Children.Add(TimeKit.Caption("Days")); s.Children.Add(days); s.Children.Add(says); Read(); var cancel = new GlassButton(null, "Cancel"); cancel.Click += () => done(null); go.Click += () => { if (Read() is { } p) done(p); }; s.Children.Add(SheetHost.Buttons(cancel, go)); name.Loaded += (_, _) => name.Box.Focus(); return s;
        }, 560);
        if (made is null) return; X.Plans.Add(made); BibleApp.SaveExtras(); if (BiblePlans.Of(made) is { } plan) await StartPlan(plan);
    }

    async Task DeletePlan(string id)
    {
        if (X.Plans.FirstOrDefault(p => p.Id == id) is not { } own || !await Sheets.Confirm($"Delete “{own.Name}”?", "Your plan and its ticks are removed.", "Delete", danger: true)) return; X.Plans.Remove(own); L.Plans.RemoveAll(p => p.PlanId == id); if (_openPlan == id) _openPlan = null; BibleApp.SaveExtras(quietly: true); BibleApp.SaveLibrary(); Reminders.Sync();
    }
}
