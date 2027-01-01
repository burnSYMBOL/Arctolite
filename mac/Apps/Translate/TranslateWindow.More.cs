using Arctolite.Core.Apps.Translate;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Translate;

// The glossary, what the dictionaries say, and translating from other apps.
public sealed partial class TranslateWindow
{
    readonly LongText _long = new(); readonly Border _meaning = new() { IsVisible = false, Margin = new Thickness(0, 10, 10, 0), CornerRadius = new CornerRadius(14), Padding = new Thickness(14, 8, 8, 12) }; readonly StackPanel _meanings = new(); int _asked;
    internal Task<string> Translate(IReadOnlyList<InstalledPair> legs, string text) => TranslateWithEngine(legs, text);
    internal void SayQuick(string text, string lang) { if (_voice.IsSpeaking) _voice.Stop(); else if (text.Trim().Length > 0) _ = Say(text, lang, "quick"); } internal void HushQuick() { if (_voice.IsSpeaking && Equals(_voice.Owner, "quick")) _voice.Stop(); }
    /// <summary>The window goes to the menu bar: nothing of it listens, speaks or looks.</summary>
    internal void Resting() { StopListening(); _inputDictation?.Stop(); _voice.Stop(); CommitHistory(); CloseOthers(); }
    void OnGlossary() { _shown = null; if (_tab == 0) TranslateSoon(immediately: true); }
    async Task SaveText()
    {
        var t = Out; if (t.Length == 0) return; if (await Pick.Save(this, "Save the translation", "Translation (" + TranslateLanguages.Name(S.To) + ").txt", "txt") is not { } to) return; try { await File.WriteAllTextAsync(to, t); Toast("Saved " + Path.GetFileName(to), "Show in Finder", () => Mac.Reveal(to)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Toast("Couldn't save it: " + e.Message); }
    }

    // ───────── the dictionaries of macOS ─────────
    ScrollViewer _meaningView = null!; GlassButton _meaningTool = null!; bool _hasMeaning;
    void BuildMeaning() { _meaningView = new ScrollViewer { Content = _meanings, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }; _meaning.Child = _meaningView; _meaningTool = Tool("sf:character.book.closed", "What the dictionaries say", () => _ = MeaningSheet()); _meaningTool.IsVisible = false; _outTools.Children.Add(_meaningTool); }
    /// <summary>Under the translation where there's room; in a small window behind a button.</summary>
    void PlaceMeaning() { double room = _outCard.Bounds.Height - 76 - (_latinOut.IsVisible ? _latinOut.DesiredSize.Height : 0) - Math.Max(70, _output.FontSize * 2.4); bool fits = room >= 90; _meaning.IsVisible = _hasMeaning && fits; _meaningTool.IsVisible = _hasMeaning && !fits; if (fits) _meaningView.MaxHeight = Math.Min(190, room - 30); }
    Task MeaningSheet() => Sheets.Show<bool?>(done => { var s = new DockPanel(); var ok = new GlassButton(null, "Done", accent: true); var b = SheetHost.Buttons(ok); DockPanel.SetDock(b, Dock.Bottom); s.Children.Add(b); _meaningView.Content = null; var v = new ScrollViewer { Content = _meanings, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, MaxHeight = Math.Max(160, Bounds.Height - 200) }; s.Children.Add(v); s.DetachedFromVisualTree += (_, _) => { v.Content = null; _meaningView.Content ??= _meanings; }; ok.Click += () => done(true); return s; }, 520);
    /// <summary>One or two words: what macOS' dictionaries say about them and about their translation.</summary>
    void NoMeaning() { NoLatin(); _asked++; _hasMeaning = false; _meaning.IsVisible = _meaningTool.IsVisible = false; }
    void HideMeaning() { _asked++; _hasMeaning = false; _meaning.IsVisible = _meaningTool.IsVisible = false; }

    // ───────── how it sounds, in Latin letters ─────────
    readonly ScrollViewer _latinIn = new(), _latinOut = new(); int _sounds;
    void BuildLatin(Border card, ScrollViewer v, string name)
    {
        var t = new SelectableTextBlock { TextWrapping = TextWrapping.Wrap, FontFamily = Skin.UiFont, Foreground = P.SubText }; AutomationProperties.SetName(t, name); v.Content = t; v.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled; v.IsVisible = false; v.Margin = new Thickness(4, 6, 10, 0); var g = ((Grid)card.Child!).Children.OfType<Grid>().First(); if (g.RowDefinitions.Count == 0) g.RowDefinitions = new RowDefinitions("*,Auto"); Grid.SetRow(v, 1); g.Children.Add(v);
        card.SizeChanged += (_, e) => v.MaxHeight = Math.Max(24, (e.NewSize.Height - 90) * 0.35);
    }
    void NoLatin() { _sounds++; _latinIn.IsVisible = _latinOut.IsVisible = false; }
    async Task ShowLatin(string text, string from, string to, string result)
    {
        int n = ++_sounds; if (!S.Latin || !Latin.Has(from) && !Latin.Has(to)) { NoLatin(); return; } var (a, b) = await Task.Run(() => (Latin.Of(text, from), Latin.Of(result, to))); if (n != _sounds || _closed) return;
        foreach (var (v, says) in new[] { (_latinIn, a), (_latinOut, from == to ? null : b) }) { var t = (SelectableTextBlock)v.Content!; t.Text = says; t.FontSize = Skin.Fs(Math.Max(14, S.TextSize * 0.62)); t.Foreground = P.SubText; v.IsVisible = says is not null; v.Offset = default; } Dispatcher.UIThread.Post(PlaceMeaning, DispatcherPriority.Background);
    }
    async Task ShowMeaning(string text, string result)
    {
        int n = ++_asked; if (!S.Dictionary || !Lookup.Fits(text)) { HideMeaning(); return; } var found = new List<(string Word, string Says)>(); foreach (var w in new[] { text.Trim(), result.Trim() }.Distinct(StringComparer.CurrentCultureIgnoreCase)) if (Lookup.Fits(w)) try { if (await Lookup.Find(w) is { } d) found.Add((w, d)); } catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return; }
        if (n != _asked || _closed) return; _meanings.Children.Clear(); _hasMeaning = found.Count > 0; PlaceMeaning(); _meaning.Background = P.IsLight ? new SolidColorBrush(Color.FromArgb(0x0C, 0, 0, 0)) : new SolidColorBrush(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF));
        foreach (var (w, says) in found) { var head = new DockPanel(); var open = Tool("sf:arrow.up.forward.app", "Open “" + w + "” in Dictionary", () => Lookup.Open(w), 36); DockPanel.SetDock(open, Dock.Right); head.Children.Add(open); var t = Ui.Text(w, 14, P.Text, FontWeights.SemiBold); t.VerticalAlignment = VerticalAlignment.Center; head.Children.Add(t); _meanings.Children.Add(head); var d = new SelectableTextBlock { Text = says.Length > 700 ? says[..700].TrimEnd() + "…" : says, TextWrapping = TextWrapping.Wrap, FontSize = Skin.Fs(13), Foreground = P.SubText, FontFamily = Skin.UiFont, FlowDirection = TextFlow.Of(says), Margin = new Thickness(0, 0, 8, 6) }; _meanings.Children.Add(d); }
        if (found.Count > 0) { var note = Ui.Text("From the dictionaries of macOS", 12, P.SubText); _meanings.Children.Add(note); }
    }

    // ───────── the glossary ─────────
    internal Task GlossarySheet() => Sheets.IsOpen ? Task.CompletedTask : Sheets.Show<bool?>(done =>
    {
        var s = new DockPanel { Height = Math.Max(300, Math.Min(620, Bounds.Height - 120)) }; var head = SheetHost.Header("Glossary", "Names and words that are always translated your way, in texts, documents and everywhere else in Translate."); DockPanel.SetDock(head, Dock.Top); s.Children.Add(head);
        var from = S.From == TranslateApp.Detect ? _detected ?? (S.To == "en" ? "es" : "en") : S.From; var to = S.To; if (from == to) from = to == "en" ? "es" : "en"; var langs = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) }; DockPanel.SetDock(langs, Dock.Top); s.Children.Add(langs); var a = new GlassTextBox("") { MinHeight = 40 }; var b = new GlassTextBox("") { MinHeight = 40, Margin = new Thickness(8, 0) };
        List<string> Languages() => TranslateApp.Store.InstalledLanguages().Append("en").Append(from).Append(to).Distinct().OrderBy(TranslateLanguages.Name).ToList();
        void Langs() { langs.Children.Clear(); GlassButton L(string code, bool first) { var g = new GlassButton("sf:chevron.down", TranslateLanguages.Name(code), glyphSize: 10) { MinHeight = 36, Margin = new Thickness(0, 0, 8, 0) }; g.Click += () => ShowMenu(Languages().Where(c => c != (first ? to : from)).Select(c => new MenuItemSpec(c == code ? Glyph.Check : "", TranslateLanguages.Name(c), () => { if (first) from = c; else to = c; Langs(); Fill(); })).ToArray(), g, null); return g; } langs.Children.Add(L(from, true)); var arrow = Ui.Text("↔", 16, Skin.SubText); arrow.VerticalAlignment = VerticalAlignment.Center; arrow.Margin = new Thickness(0, 0, 8, 0); langs.Children.Add(arrow); langs.Children.Add(L(to, false)); a.Box.PlaceholderText = "Word in " + TranslateLanguages.Name(from); b.Box.PlaceholderText = "Always in " + TranslateLanguages.Name(to); }
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,Auto"), Margin = new Thickness(0, 0, 0, 10) }; DockPanel.SetDock(row, Dock.Top); s.Children.Add(row); row.Children.Add(a); Grid.SetColumn(b, 1); row.Children.Add(b); var add = new GlassButton(Glyph.Add, "Add", accent: true) { MinHeight = 40 }; Grid.SetColumn(add, 2); row.Children.Add(add); var note = Ui.Text("", 13, Skin.SubText, wrap: true); note.IsVisible = false; note.Margin = new Thickness(0, 0, 0, 8); DockPanel.SetDock(note, Dock.Top); s.Children.Add(note);
        var close = new GlassButton(null, "Done", accent: true); close.Click += () => done(true); var import = new GlassButton(Glyph.Folder, "Import…"); var export = new GlassButton("sf:square.and.arrow.up", "Export…"); var buttons = SheetHost.Buttons(import, export, close); DockPanel.SetDock(buttons, Dock.Bottom); s.Children.Add(buttons); var list = new StackPanel { Margin = new Thickness(0, 0, 10, 0) }; s.Children.Add(new ScrollViewer { Content = list, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        void Note(string t) { note.Text = t; note.IsVisible = t.Length > 0; } bool Pair(GlossaryTerm t) => t.From == from && t.To == to || t.From == to && t.To == from;
        void Fill()
        {
            list.Children.Clear(); var mine = Glossary.Terms.Where(Pair).OrderBy(t => t.From == from ? t.Word : t.Means, StringComparer.CurrentCultureIgnoreCase).ToList(); if (mine.Count == 0) { var e = Ui.Text(Glossary.Terms.Count == 0 ? "Nothing here yet. For example a product's name that must stay as it is, or a title your company writes in one certain way." : $"No words for these two languages. ({Glossary.Terms.Count} for others.)", 14, Skin.SubText, wrap: true); e.Margin = new Thickness(0, 12); list.Children.Add(e); } export.IsEnabled = Glossary.Terms.Count > 0;
            foreach (var t in mine.Take(500)) { var g = new DockPanel { MinHeight = 44 }; var del = Tool(Glyph.Delete, "Delete " + t.Word, () => { Glossary.Terms.Remove(t); Glossary.Save(); Fill(); }, 36); DockPanel.SetDock(del, Dock.Right); g.Children.Add(del); var sw = new ToggleSwitch(!t.Off) { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0) }; AutomationProperties.SetName(sw, "Use " + t.Word); sw.Toggled += on => { t.Off = !on; Glossary.Save(); }; DockPanel.SetDock(sw, Dock.Right); g.Children.Add(sw); var w = Ui.Text(t.From == from ? $"{t.Word}  →  {t.Means}" : $"{t.Means}  →  {t.Word}", 15, Skin.Text); w.TextTrimming = TextTrimming.CharacterEllipsis; w.VerticalAlignment = VerticalAlignment.Center; g.Children.Add(w); list.Children.Add(g); } if (mine.Count > 500) list.Children.Add(Ui.Text($"and {mine.Count - 500:N0} more", 13, Skin.SubText));
        }
        void Add() { string x = a.Text.Trim(), y = b.Text.Trim(); if (x.Length == 0 || y.Length == 0) { Note("Fill in both words."); return; } if (x.Length > 200 || y.Length > 200) { Note("That's too long for a word or a name."); return; } Glossary.Terms.RemoveAll(t => t.From == from && t.To == to && t.Word.Equals(x, StringComparison.CurrentCultureIgnoreCase) || t.From == to && t.To == from && t.Means.Equals(x, StringComparison.CurrentCultureIgnoreCase)); Glossary.Terms.Add(new() { From = from, To = to, Word = x, Means = y }); Glossary.Save(); a.Text = b.Text = ""; Note(""); Fill(); a.Box.Focus(); }
        add.Click += Add; foreach (var f in new[] { a, b }) f.Box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Add(); } };
        import.Click += async () => { if ((await Pick.Files(this, "Import a glossary", "Tables", false, "csv", "tsv", "txt")).FirstOrDefault() is not { } p) return; try { int n = GlossaryFile.Import(FilesWork.Read(await File.ReadAllBytesAsync(p)).Text, from, to); Note(n == 0 ? "No pairs of words in this file. It needs two columns: the word and its translation." : n == 1 ? "1 pair was added." : $"{n:N0} pairs were added."); } catch (Exception e) when (e is IOException or UnauthorizedAccessException or TranslateEngineException) { Note("Couldn't read it: " + e.Message); } Fill(); };
        export.Click += async () => { if (await Pick.Save(this, "Save the glossary", "Glossary.csv", "csv") is not { } p) return; try { await File.WriteAllTextAsync(p, GlossaryFile.Export()); Note("Saved " + Path.GetFileName(p) + "."); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Note("Couldn't save it: " + e.Message); } };
        Langs(); Fill(); return s;
    }, 600);

    // ───────── settings ─────────
    void MoreSettings(StackPanel s)
    {
        s.Children.Add(SwitchRow("Pronunciation in Latin letters", "For Japanese, Chinese, Korean, Russian, Greek, Hindi and others, made on this Mac.", S.Latin, v => { S.Latin = v; TranslateApp.SaveSettings(); if (_shown is { } x) _ = ShowLatin(x.text, x.from, x.to, x.result); }));
        s.Children.Add(SwitchRow("Dictionary for single words", "What macOS' own dictionaries say, under the translation.", S.Dictionary, v => { S.Dictionary = v; TranslateApp.SaveSettings(); if (_shown is { } x) _ = ShowMeaning(x.text, x.result); }));
        s.Children.Add(SettingsCaption("From other apps")); var trouble = Ui.Text("", 12, Skin.SubText, wrap: true); trouble.IsVisible = false; void Again() { TranslateApp.SaveSettings(); QuickTranslate.Apply(); trouble.Text = QuickTranslate.Trouble ?? ""; trouble.IsVisible = QuickTranslate.Trouble is not null; }
        s.Children.Add(SwitchRow("A shortcut in every app", "Opens a small window with what's on the clipboard, translated.", S.QuickKeys, v => { S.QuickKeys = v; Again(); }));
        var k = new DockPanel { Margin = new Thickness(0, 10, 0, 0) }; var keys = new GlassButton(null, QuickTranslate.KeyLabel) { MinHeight = 36 }; AutomationProperties.SetName(keys, "Change the shortcut, now " + QuickTranslate.KeyLabel); DockPanel.SetDock(keys, Dock.Right); k.Children.Add(keys); var kt = Ui.Text("Its keys", 14); kt.VerticalAlignment = VerticalAlignment.Center; k.Children.Add(kt); s.Children.Add(k); s.Children.Add(trouble); keys.Click += async () => { QuickKeys.Release(); if (await KeySheet.Ask(Sheets, QuickTranslate.KeyLabel, QuickTranslate.Usual, QuickTranslate.UsualName) is { } n) { S.QuickKey = n.Keys == QuickTranslate.Usual ? -1 : n.Keys.Code; S.QuickMods = n.Keys.Mods; S.QuickKeyName = n.Name; } Again(); keys.Text = QuickTranslate.KeyLabel; };
        var note = Ui.Text("", 12, Skin.SubText, wrap: true); var open = new GlassButton("sf:gearshape", "Open System Settings") { MinHeight = 36, Margin = new Thickness(0, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Left }; open.Click += () => Mac.OpenUrl("x-apple.systempreferences:com.apple.preference.security?Privacy_Accessibility"); void Leave() { bool need = S.ReadSelection && !Selection.Allowed(); note.IsVisible = open.IsVisible = need; note.Text = "macOS has to allow it: switch Arctolite Translate on under Privacy & Security › Accessibility. After an update of Translate, macOS may ask for this again."; }
        s.Children.Add(SwitchRow("The shortcut takes the selection", "And can put the translation in its place. macOS calls this “Accessibility” and asks you first. It's only used at the moment you press the shortcut or Replace.", S.ReadSelection, v => { S.ReadSelection = v; TranslateApp.SaveSettings(); if (v && !Selection.Allowed()) Selection.Allowed(ask: true); Leave(); })); s.Children.Add(note); s.Children.Add(open); Leave();
        s.Children.Add(SwitchRow("Stay in the menu bar", "Closing the window leaves a small icon, and the shortcut goes on working.", S.StayInMenuBar, v => { S.StayInMenuBar = v; Again(); })); s.Children.Add(SwitchRow("Keep these translations in Saved", "", S.KeepQuick, v => { S.KeepQuick = v; TranslateApp.SaveSettings(); }));
        var sv = Ui.Text("Without any permission: select a text in another app, then click the app's menu › Services › Translate with Arctolite (also in the menu of a right-click).", 12, Skin.SubText, wrap: true); sv.Margin = new Thickness(0, 10, 0, 0); s.Children.Add(sv);
    }
}

/// <summary>The glossary as a table: from, to, word, translation. Two columns alone are taken as the word and its translation.</summary>
static class GlossaryFile
{
    static string Q(string s) => s.IndexOfAny([',', '"', '\n']) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
    public static string Export() => "from,to,word,translation\n" + string.Concat(Glossary.Terms.Select(t => $"{Q(t.From)},{Q(t.To)},{Q(t.Word)},{Q(t.Means)}\n"));
    public static int Import(string text, string from, string to)
    {
        char sep = text.Split('\n')[0].Contains('\t') ? '\t' : text.Split('\n')[0].Contains(';') ? ';' : ','; int n = 0; var had = Glossary.Terms.ToDictionary2(t => (t.From, t.To, t.Word.ToLowerInvariant()));
        foreach (var r in Rows(text, sep).Take(50_000)) { var c = r.Select(x => x.Trim()).ToArray(); if (c.Length < 2) continue; bool four = c.Length >= 4 && TranslateLanguages.Find(c[0]) is not null && TranslateLanguages.Find(c[1]) is not null; if (c is ["from", "to", ..] or ["word", ..] or ["source", ..]) continue; var t = four ? new GlossaryTerm { From = c[0], To = c[1], Word = c[2], Means = c[3] } : new GlossaryTerm { From = from, To = to, Word = c[0], Means = c[1] }; if (t.Word.Length is 0 or > 200 || t.Means.Length is 0 or > 200) continue; if (had.TryGetValue((t.From, t.To, t.Word.ToLowerInvariant()), out var old)) { old.Means = t.Means; } else { Glossary.Terms.Add(t); had[(t.From, t.To, t.Word.ToLowerInvariant())] = t; } n++; }
        if (n > 0) Glossary.Save(); return n;
    }
    static Dictionary<K, V> ToDictionary2<K, V>(this IEnumerable<V> l, Func<V, K> key) where K : notnull { var d = new Dictionary<K, V>(); foreach (var v in l) d.TryAdd(key(v), v); return d; }
    static IEnumerable<List<string>> Rows(string s, char sep)
    {
        var row = new List<string>(); var c = new System.Text.StringBuilder(); bool q = false; for (int i = 0; i < s.Length; i++) { char x = s[i]; if (q) { if (x == '"') { if (i + 1 < s.Length && s[i + 1] == '"') { c.Append('"'); i++; } else q = false; } else c.Append(x); } else if (x == '"' && c.Length == 0) q = true; else if (x == sep) { row.Add(c.ToString()); c.Clear(); } else if (x == '\n') { row.Add(c.ToString().TrimEnd('\r')); c.Clear(); yield return row; row = new(); } else c.Append(x); } if (c.Length > 0 || row.Count > 0) { row.Add(c.ToString()); yield return row; }
    }
}
