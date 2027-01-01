using System.Text.Json;
using Arctolite.Core.Apps.Translate;
using Arctolite.Core.Apps.Browser;
using Arctolite.Services.Browser;

namespace Arctolite.UI.Browser;

/// <summary>Pages and selections in the user's language: on this Mac when the languages are here; through Google only after a yes that says what goes there.</summary>
public sealed partial class BrowserWindow
{
    readonly Border _wordsBar = new() { IsVisible = false, Padding = new Thickness(12, 2, 8, 6) };
    string Language => Translator.Target(S.TranslateTo); string HomeLanguage => TranslateLanguages.FromTag(Language);
    static string LanguageName(string code) => TranslateLanguages.Name(code);

    internal void TranslatePage()
    {
        if (_cur is not { } t || !t.IsWeb || t.Problem is not null) { Toast("Open a page first."); return; } if (t.Words is { } w) { if (w.On) ShowOriginal(t); else _ = Words(t, w.From, w.To); return; }
        if (Translator.IsTranslated(t.Url)) { if (Translator.OriginalUrl(t.Url) is { } o) Load(t, o); else GoBack(); return; } if (t.Reader is not null) CloseReader(t); _ = TranslateHere(t);
    }
    bool PageTranslated(Tab? t) => t is not null && (t.Words is { On: true } || Translator.IsTranslated(t.Url));

    /// <summary>Which language the page says it's in, and what its text looks like. The text wins when they disagree clearly.</summary>
    static async Task<(string From, bool No)> PageLanguage(WebPane p, IReadOnlyCollection<string> here, string to)
    {
        await p.Run(PageWords.Script, inside: true); try { using var d = JsonDocument.Parse(await p.Run("window.__arcWords.sample()", inside: true)); var r = d.RootElement; if (r.ValueKind != JsonValueKind.Object) return ("", false); var said = r.GetProperty("lang").GetString() is { Length: > 0 } l ? TranslateLanguages.FromTag(l.Split(',')[0]) : ""; var text = r.GetProperty("text").GetString() ?? ""; bool no = r.GetProperty("no").GetBoolean(); if (TranslateLanguages.Find(said) is null) said = "";
            var seen = await Task.Run(() => HomeTranslator.Guess(text, here, to)); return (said.Length == 0 || said == to && seen.Length > 0 && text.Length > 200 ? seen : said, no); }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException) { return ("", false); }
    }
    async Task TranslateHere(Tab t)
    {
        if (t.Pane is not { } p) return; var url = t.Committed; var to = HomeLanguage; var here = await Task.Run(HomeTranslator.Languages); var (from, _) = await PageLanguage(p, here, to); if (t.Committed != url || t.Pane != p) return;
        if (from == to) { Toast("This page is already in " + LanguageName(to) + ".", here.Count > 0 ? "It's in another language" : null, () => _ = Other()); return; } async Task Other() { if (await PickLanguage("Which language is the page in?", here.Where(c => c != to)) is { } c) await Words(t, c, to); }
        if (from.Length > 0 && await Task.Run(() => HomeTranslator.Way(from, to)) is not null) { await Words(t, from, to); return; }
        if (await AskGoogle(t.Private, from, to, page: true) && t.Committed == url) Load(t, Translator.PageUrl(t.Url, Language));
    }

    /// <summary>The languages aren't here: get them, or let Google do it. True: Google, with the user's yes.</summary>
    async Task<bool> AskGoogle(bool isPrivate, string from, string to, bool page)
    {
        if (Prefs.GoogleTranslates && !isPrivate) return true; if (Sheets.IsOpen) return false; bool app = ArctoliteApps.Installed("translate"); GlassCheckBox? always = null; var names = string.Join(" and ", new[] { from, to }.Where(c => c.Length > 0 && c != TranslateLanguages.Pivot).Select(LanguageName)); int r = await Sheets.Show<int?>(done =>
        {
            var s = new StackPanel(); s.Children.Add(SheetHost.Header(page ? "Translate this page?" : "Translate this text?", (from.Length > 0 ? $"It's in {LanguageName(from)}. " : "") + $"To translate on this Mac, without the internet, download {(names.Length > 0 ? names : "the language")} once in Arctolite Translate{(app ? "" : " (it isn't on this Mac)")}."));
            void Add(string icon, string text, string sub, int n, bool accent = false) { var b = new GlassButton(icon, text, accent) { MinHeight = 44, HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 6, 0, 0) }; b.Click += () => done(n); s.Children.Add(b); if (sub.Length == 0) return; var x = Ui.Text(sub, 12.5, Skin.SubText, wrap: true); x.Margin = new Thickness(6, 5, 6, 4); s.Children.Add(x); }
            if (app) Add("sf:arrow.down.circle", "Get it in Arctolite Translate", "", 1, true); Add("sf:globe", "Use Google Translate", page ? "The page's address goes to Google. Google fetches the page itself, signed out, sees which links you follow there, and shows it to you translated." : "The text you selected goes to Google.", 2, !app);
            if (!isPrivate) { always = new GlassCheckBox("Don't ask again before using Google", null, false) { Margin = new Thickness(-4, 6, 0, 0) }; s.Children.Add(always); } var no = new GlassButton(null, "Cancel"); no.Click += () => done(0); s.Children.Add(SheetHost.Buttons(no)); return s;
        }, 480) ?? 0; if (r == 2 && always?.IsChecked == true) { Prefs.GoogleTranslates = true; BrowserEngine.Save(); } if (r == 1) ArctoliteApps.Open("translate"); return r == 2;
    }
    async Task<string?> PickLanguage(string title, IEnumerable<string> codes) { var l = codes.OrderBy(LanguageName, StringComparer.CurrentCulture).ToList(); if (l.Count == 0) { Toast("No languages are downloaded yet. Get them in Arctolite Translate."); return null; } int i = await Sheets.Pick(title, l.Select(c => ("sf:character.bubble", LanguageName(c))).ToList()); return i < 0 || i >= l.Count ? null : l[i]; }

    // ───────── on this Mac ─────────

    async Task Words(Tab t, string from, string to)
    {
        if (t.Pane is not { } p) return; if (await Task.Run(() => HomeTranslator.Way(from, to)) is not { } way) { Toast($"{LanguageName(from)} isn't downloaded in Arctolite Translate."); return; } if (t.Pane != p) return;
        if (t.Words is { } old && (old.From != from || old.To != to)) { old.Stopped = true; await p.Run("window.__arcWords?.forget()", inside: true); t.Words = null; } var w = t.Words ??= new() { From = from, To = to }; w.On = true; w.Way = way; w.Trouble = null; if (t == _cur) FillWordsBar();
        await p.Run(PageWords.Script, inside: true); await p.Run("window.__arcWords.start()", inside: true); await Go(t, p, w);
    }
    /// <summary>Piece by piece until nothing is left; more words from the page start it again.</summary>
    async Task Go(Tab t, WebPane p, PageTranslation w)
    {
        if (w.Busy) return; w.Busy = true; if (t == _cur) FillWordsBar(); try
        {
            while (w.On && !w.Stopped && t.Words == w && !p.Closed && !_closing)
            {
                var l = JsonSerializer.Deserialize<List<PageWords.Piece>>(await p.Run($"window.__arcWords ? window.__arcWords.next({(w.Done == 0 ? 1500 : 5000)}) : []", inside: true)) ?? []; if (l.Count == 0) break;
                List<string>? got = null; try { got = [.. (await HomeTranslator.Translate(w.Way, string.Join('\n', l.Select(x => x.h)), html: true)).Split('\n')]; } catch (TranslateEngineException e) { Log.Info("Page translation, as HTML: " + e.Message[..Math.Min(80, e.Message.Length)]); }
                if (!w.On || t.Words != w) break; var rest = l.Select(x => x.i).ToHashSet(); if (got is not null && got.Count == l.Count) rest = [.. JsonSerializer.Deserialize<List<int>>(await p.Run($"window.__arcWords.all([{string.Join(',', l.Select((x, n) => $"[{x.i},{WebPane.Quote(got[n])}]"))}])", inside: true)) ?? []];
                foreach (var x in l.Where(x => rest.Contains(x.i))) { if (!w.On || t.Words != w) break; await Singly(x); } w.Done += l.Count;
            }
        }
        catch (TranslateEngineException e) { w.Trouble = e.Message; } catch (JsonException) { } finally { w.Busy = false; } if (t == _cur && !_closing) FillWordsBar();
        async Task Singly(PageWords.Piece x)
        {
            var words = x.p ?? [System.Net.WebUtility.HtmlDecode(x.h)]; var outs = (await HomeTranslator.Translate(w.Way, string.Join('\n', words))).Split('\n'); if (outs.Length == words.Count) await p.Run($"window.__arcWords.pieces({x.i}, [{string.Join(',', outs.Select(WebPane.Quote))}])", inside: true); else await p.Run($"window.__arcWords.skip({x.i})", inside: true);
        }
    }
    void MoreWords(Tab t, WebPane p) { if (t.Words is { On: true } w && t.Pane == p) _ = Go(t, p, w); }
    void ShowOriginal(Tab t) { if (t.Words is not { } w) return; w.On = false; _ = t.Pane?.Run("window.__arcWords?.back()", inside: true); if (t == _cur) FillWordsBar(); RefreshBar(); }

    /// <summary>A page is there: goes on translating when the user follows links in the same language, or offers to (nothing is sent for that).</summary>
    async Task OfferWords(Tab t, WebPane p, PageTranslation? before)
    {
        if (t.Special || !t.IsWeb || Translator.IsTranslated(t.Url) || before is null && !Prefs.OfferTranslation) return; var url = t.Committed; var to = HomeLanguage; var here = await Task.Run(HomeTranslator.Languages); if (here.Count == 0 || p.Closed || t.Committed != url) return; var (from, no) = await PageLanguage(p, here, before?.To ?? to); if (from.Length == 0 || t.Committed != url || t.Pane != p || t.Words is not null) return;
        if (before is { On: true } && before.From == from) { await Words(t, from, before.To); return; } if (no || from == to || Prefs.NeverTranslate.Contains(from) || await Task.Run(() => HomeTranslator.Way(from, to)) is null || t.Committed != url || t.Words is not null) return; if (Prefs.AlwaysTranslate.Contains(from)) { await Words(t, from, to); return; } t.WordsOffer = from; if (t == _cur) FillWordsBar();
    }

    void FillWordsBar()
    {
        var t = _cur; bool show = t is { Problem: null, Reader: null } && !_gridOpen && (t.Words is not null || t.WordsOffer.Length > 0); _wordsBar.IsVisible = show; if (!show) { _wordsBar.Child = null; return; } var w = t!.Words; var from = w?.From ?? t.WordsOffer; bool narrow = Bounds.Width is > 0 and < 820;
        var row = new DockPanel(); var close = Small(Glyph.Close, "Close the translation bar", () => { t.WordsOffer = ""; if (w is not null) { ShowOriginal(t); w.Stopped = true; t.Words = null; } FillWordsBar(); RefreshBar(); }); DockPanel.SetDock(close, Dock.Right); row.Children.Add(close); GlassButton more = null!; more = Small(Glyph.More, "Translation choices", () => WordsMenu(more, t, from)); DockPanel.SetDock(more, Dock.Right); row.Children.Add(more);
        var go = new GlassButton(null, w is null ? "Translate" : w.On ? narrow ? "Original" : "Show original" : "Translate", accent: w is not { On: true }) { MinHeight = 36, Margin = new Thickness(8, 0, 6, 0) }; go.Click += () => { if (w is { On: true }) ShowOriginal(t); else { t.WordsOffer = ""; _ = Words(t, from, w?.To ?? HomeLanguage); } RefreshBar(); }; DockPanel.SetDock(go, Dock.Right); row.Children.Add(go);
        var icon = Ui.Icon("sf:character.bubble", 16, P.AccentInk); icon.Margin = new Thickness(4, 0, 10, 0); DockPanel.SetDock(icon, Dock.Left); row.Children.Add(icon); var say = w is null ? $"This page is in {LanguageName(from)}." : w.Trouble is { } bad ? bad : !w.On ? $"The page as it is, in {LanguageName(from)}." : w.Busy ? $"Translating from {LanguageName(from)}…" : $"Translated from {LanguageName(from)}" + (narrow ? "" : ", on this Mac"); var x = Ui.Text(say, 13.5, w?.Trouble is null ? P.Text : Skin.Danger); ToolTip.SetTip(x, say); row.Children.Add(x); _wordsBar.Child = row;
    }
    void WordsMenu(Control at, Tab t, string from)
    {
        bool always = Prefs.AlwaysTranslate.Contains(from), never = Prefs.NeverTranslate.Contains(from); var name = LanguageName(from); void Set(List<string> on, List<string> off, bool was) { off.Remove(from); on.Remove(from); if (!was) on.Add(from); BrowserEngine.Save(); }
        ShowMenu([new(always ? Glyph.Check : "", $"Always translate {name}", () => { Set(Prefs.AlwaysTranslate, Prefs.NeverTranslate, always); if (!always && t.Words is null) { t.WordsOffer = ""; _ = Words(t, from, HomeLanguage); } }), new(never ? Glyph.Check : "", $"Never offer it for {name}", () => { Set(Prefs.NeverTranslate, Prefs.AlwaysTranslate, never); if (!never && t.Words is null) { t.WordsOffer = ""; FillWordsBar(); } }), new("-", "-", null),
            new("sf:character.bubble", "The page is in another language…", () => Dispatcher.UIThread.Post(() => _ = Other(false))), new("sf:globe", "Translate into another language…", () => Dispatcher.UIThread.Post(() => _ = Other(true))), new("sf:arrow.down.circle", "More languages in Arctolite Translate", ArctoliteApps.Installed("translate") ? () => ArctoliteApps.Open("translate") : null)], at);
        async Task Other(bool into) { var here = (await Task.Run(HomeTranslator.Languages)).Append(TranslateLanguages.Pivot).Distinct(); var to = t.Words?.To ?? HomeLanguage; if (await PickLanguage(into ? "Translate into" : "Which language is the page in?", here.Where(c => c != (into ? from : to))) is not { } c) return; t.WordsOffer = ""; await Words(t, into ? from : c, into ? c : to); }
    }

    // ───────── a selection ─────────

    internal void TranslateNow(string text) => _ = TranslateText(text);
    async Task TranslateText(string text)
    {
        text = text.Trim(); if (text.Length == 0) { Toast("There's no text to translate."); return; } if (text.Length > 20_000) text = text[..20_000]; var to = HomeLanguage; var here = await Task.Run(HomeTranslator.Languages); var from = await Task.Run(() => HomeTranslator.Guess(text, here, to)); string? result = null, problem = null, by = null, was = from; if (from == to && here.Count > 1 && Shorter(text)) from = "";
        if (from.Length > 0 && from != to && await Task.Run(() => HomeTranslator.Way(from, to)) is { } way) { by = "on this Mac"; try { result = await HomeTranslator.Translate(way, text); } catch (TranslateEngineException e) { problem = e.Message; } }
        else { if (!await AskGoogle(_cur?.Private == true, from, to, page: false)) return; by = "by Google Translate"; (result, was, problem) = await Translator.TextAsync(text, Language); }
        if (_closing) return; var head = problem is null ? $"{(was is { Length: > 0 } ? (by == "on this Mac" ? LanguageName(was) : Translator.NameOf(was)) + " → " : "")}{Translator.NameOf(Language)}, {by}" : null;
        await Sheets.Show<bool?>(done => { var s = new StackPanel(); s.Children.Add(SheetHost.Header("Translation", head)); s.Children.Add(new ScrollViewer { MaxHeight = 360, Content = new SelectableTextBlock { Text = problem ?? result, TextWrapping = TextWrapping.Wrap, FontSize = Skin.Fs(15), Foreground = Skin.Text } }); var ok = new GlassButton(null, "Done", accent: true); ok.Click += () => done(true); var copy = new GlassButton(Glyph.Copy, "Copy"); copy.Click += () => { _ = Ui.Copy(this, result ?? ""); done(true); }; s.Children.Add(result is null ? SheetHost.Buttons(ok) : SheetHost.Buttons(copy, ok)); return s; }, 540);
        static bool Shorter(string t) => t.Split(' ').Length < 3;
    }
}
