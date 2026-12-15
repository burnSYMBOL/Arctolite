using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Arctolite.Core.Apps.Translate;
using Arctolite.Services;
using Arctolite.UI.Apps.Calendar;

namespace Arctolite.UI.Apps.Translate;

/// <summary>The Saved tab (history and favourites), the Languages tab (offline languages) and the language picker.</summary>
public sealed partial class TranslateWindow
{
    // ───────── Saved ─────────

    bool _favouritesOnly;
    string _savedQuery = "";

    void BuildSaved()
    {
        _page.Children.Clear();
        var root = new Grid { Margin = new Thickness(20, 0, 20, 8) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition());
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var chips = new ChoiceChips(new[] { "Recent", "Favourites" }, _favouritesOnly ? 1 : 0);
        chips.SelectionChanged += i => { _favouritesOnly = i == 1; BuildSaved(); };
        DockPanel.SetDock(chips, Dock.Left);
        top.Children.Add(chips);
        var clear = new GlassButton(Glyph.Delete, "Clear history") { Margin = new Thickness(8, 4, 0, 4) };
        clear.Click += async () =>
        {
            if (!await Sheets.Confirm("Clear history?", "Your recent translations are removed. Favourites stay.", "Clear", danger: true)) return;
            TranslateApp.History.Clear();
            TranslateApp.SaveHistory();
        };
        clear.Visibility = _favouritesOnly || TranslateApp.History.Entries.All(e => e.Favourite) ? Visibility.Collapsed : Visibility.Visible;
        DockPanel.SetDock(clear, Dock.Right);
        top.Children.Add(clear);
        var search = new GlassTextBox("Search", _savedQuery, 16) { Margin = new Thickness(8, 4, 0, 4), MaxWidth = 420, HorizontalAlignment = HorizontalAlignment.Right };
        top.Children.Add(search);
        root.Children.Add(top);

        var list = new StackPanel();
        var scroll = new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        Grid.SetRow(scroll, 1);
        root.Children.Add(scroll);
        void Fill()
        {
            list.Children.Clear();
            var items = TranslateApp.History.Search(_savedQuery, _favouritesOnly).Take(200).ToList();
            if (items.Count == 0)
            {
                var empty = Text(_savedQuery.Length > 0 ? "Nothing matches." : _favouritesOnly ? "Tap the star under a translation to keep it here." : "Your translations appear here.", 17, sub: true, wrap: true);
                empty.HorizontalAlignment = HorizontalAlignment.Center;
                empty.Margin = new Thickness(0, 60, 0, 0);
                list.Children.Add(empty);
                return;
            }
            foreach (var e in items) list.Children.Add(SavedRow(e));
        }
        search.Box.TextChanged += (_, _) => { _savedQuery = search.Text; Fill(); };
        Fill();
        _page.Children.Add(root);
    }

    FrameworkElement SavedRow(HistoryEntry e)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var text = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
        text.Children.Add(Text($"{TranslateLanguages.Name(e.From)} → {TranslateLanguages.Name(e.To)} · {TranslateApp.When(e.When)}", 13, sub: true));
        var src = Text(e.Source, 16, wrap: true);
        src.Margin = new Thickness(0, 4, 0, 2);
        src.MaxHeight = 70;
        src.TextTrimming = TextTrimming.CharacterEllipsis;
        text.Children.Add(src);
        var res = Ui.Text(e.Result, 19, Accent /* the shared, live accent */, FontWeights.SemiBold, wrap: true);
        res.MaxHeight = 90;
        res.TextTrimming = TextTrimming.CharacterEllipsis;
        text.Children.Add(res);
        var open = TimeKit.Pressable(text, () =>
        {
            S.From = e.From;
            S.To = e.To;
            TranslateApp.SaveSettings();
            TranslateText(e.Source);
        }, "Open: " + e.Source);
        open.Padding = new Thickness(14, 10, 10, 10);
        g.Children.Add(open);
        var tools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var star = Tool(e.Favourite ? Glyph.StarFill : Glyph.Star, e.Favourite ? "Remove from favourites" : "Save to favourites", () => { TranslateApp.History.ToggleFavourite(e.Id); TranslateApp.SaveHistory(); });
        if (e.Favourite) star.SetForeground(TimeKit.Orange);
        tools.Children.Add(star);
        tools.Children.Add(Tool(Glyph.Volume, "Read the translation aloud", () => Say(e.Result, e.To, e)));
        tools.Children.Add(Tool(Glyph.Copy, "Copy the translation", () => Copy(e.Result)));
        tools.Children.Add(Tool(Glyph.Delete, "Delete", () =>
        {
            TranslateApp.History.Remove(e.Id);
            TranslateApp.SaveHistory();
        }));
        Grid.SetColumn(tools, 1);
        g.Children.Add(tools);
        return Card(g, 18, new Thickness(4, 2, 8, 2)).Also(c => c.Margin = new Thickness(0, 0, 0, 10));
    }

    // ───────── Languages ─────────

    StackPanel? _langList;
    TextBlock? _langSummary;
    readonly Dictionary<string, (TextBlock state, StackPanel buttons, Border bar, Border fill)> _langRows = new();
    string _langBuiltFor = "";

    /// <summary>What the page was built for: the languages offered and which are downloaded.</summary>
    static string LanguagesKey(LanguageCatalog c) => string.Join(",", c.Languages.Select(l => l + (TranslateApp.Store.LanguageInstalled(c, l) ? "+" : "")));

    void BuildLanguagesPage()
    {
        _page.Children.Clear();
        _langRows.Clear();
        var list = new StackPanel { Margin = new Thickness(20, 0, 20, 20), MaxWidth = 900 };
        _langList = list;
        _langSummary = Text("", 14, sub: true, wrap: true);
        _langSummary.Margin = new Thickness(4, 0, 0, 12);
        list.Children.Add(_langSummary);
        var catalog = TranslateApp.Catalog;
        var all = catalog.Languages.Where(c => c != TranslateLanguages.Pivot).ToList();
        var installed = all.Where(c => TranslateApp.Store.LanguageInstalled(catalog, c)).ToList();
        _langBuiltFor = LanguagesKey(catalog);
        list.Children.Add(Section("English", "Built in: every translation goes to or from English, or through it."));
        list.Children.Add(LanguageRow(TranslateLanguages.Pivot));
        if (installed.Count > 0)
        {
            list.Children.Add(Section("On this PC", null));
            foreach (var c in installed) list.Children.Add(LanguageRow(c));
        }
        var rest = all.Except(installed).ToList();
        if (rest.Count > 0)
        {
            list.Children.Add(Section("Download", "Each language works offline once it's downloaded."));
            foreach (var c in rest) list.Children.Add(LanguageRow(c));
        }
        if (all.Count == 0)
        {
            var t = Text("No languages yet. Connect to the internet and tap ⟳ to get the list.", 16, sub: true, wrap: true);
            t.Margin = new Thickness(4, 20, 0, 0);
            list.Children.Add(t);
        }
        _page.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        RefreshLanguagesPage();
    }

    StackPanel Section(string title, string? hint)
    {
        var s = new StackPanel { Margin = new Thickness(6, 18, 0, 6) };
        s.Children.Add(Ui.Text(title.ToUpperInvariant(), 13, P.SubText, FontWeights.SemiBold));
        if (hint is not null)
        {
            var h = Ui.Text(hint, 13, P.SubText, wrap: true);
            h.Margin = new Thickness(0, 2, 0, 0);
            s.Children.Add(h);
        }
        return s;
    }

    FrameworkElement LanguageRow(string code)
    {
        var lang = TranslateLanguages.Find(code);
        var g = new Grid { MinHeight = 64 };
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var name = Text(TranslateLanguages.Name(code), 17, weight: FontWeights.SemiBold);
        left.Children.Add(name);
        var state = Text("", 13, sub: true, wrap: true);
        state.Margin = new Thickness(0, 2, 0, 0);
        left.Children.Add(state);
        var track = new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = P.Line, Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Collapsed, MaxWidth = 320, HorizontalAlignment = HorizontalAlignment.Left, Width = 320 };
        var fill = new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = Accent, HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
        track.Child = fill;
        left.Children.Add(track);
        if (lang is not null && lang.Native != lang.Name) name.Inlines.Add(new System.Windows.Documents.Run("  " + lang.Native) { Foreground = P.SubText, FontWeight = FontWeights.Normal, FontSize = Theme.Fs(15) });
        g.Children.Add(left);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(buttons, 1);
        g.Children.Add(buttons);
        _langRows[code] = (state, buttons, track, fill);
        return Card(g, 16, new Thickness(16, 8, 10, 8)).Also(c => c.Margin = new Thickness(0, 0, 0, 8));
    }

    /// <summary>Updates every row's state and buttons in place (progress ticks don't rebuild the list).</summary>
    void RefreshLanguagesPage()
    {
        if (_langSummary is null) return;
        var catalog = TranslateApp.Catalog;
        var installedNow = catalog.Languages.Where(c => c != TranslateLanguages.Pivot && TranslateApp.Store.LanguageInstalled(catalog, c)).ToList();
        // A language finished or was deleted, or the list changed: rebuild so each sits in its section.
        if (_langList is not null && LanguagesKey(catalog) != _langBuiltFor) { BuildLanguagesPage(); return; }

        var summary = installedNow.Count == 0 ? "No languages downloaded yet." : $"{installedNow.Count} language{(installedNow.Count == 1 ? "" : "s")} on this PC · {TranslateApp.Size(TranslateApp.Store.BytesOnDisk())} used.";
        if (TranslateApp.Refreshing) summary += " Updating the list…";
        else if (TranslateApp.CatalogError is { } err) summary += " " + err;
        _langSummary.Text = summary;

        foreach (var (code, row) in _langRows)
        {
            row.buttons.Children.Clear();
            var notes = new List<string>();
            var running = TranslateApp.Downloading(code);
            var speechRun = TranslateApp.Downloading("speech:" + code);
            bool installed = TranslateApp.Store.LanguageInstalled(catalog, code);
            if (code == TranslateLanguages.Pivot) notes.Add("Built in");
            else if (running is not null) notes.Add($"Downloading… {running.Fraction:P0}");
            else if (installed)
            {
                notes.Add("Downloaded · " + TranslateApp.Size(catalog.PackFor(code).Sum(p => TranslateApp.Store.BytesOnDisk(p.Key))));
                if (TranslateApp.Store.UpdateAvailable(catalog, code)) notes.Add("Update available");
            }
            else notes.Add(TranslateApp.Size(catalog.PackSize(code)) + (catalog.Pair(TranslateLanguages.Pivot, code) is null ? " · into English only" : catalog.Pair(code, TranslateLanguages.Pivot) is null ? " · from English only" : ""));
            if (speechRun is not null) notes.Add($"Speech model {speechRun.Fraction:P0}");
            else notes.Add(SpeechNote(code));
            row.state.Text = string.Join(" · ", notes);
            var fr = running?.Fraction ?? speechRun?.Fraction;
            row.bar.Visibility = fr is null ? Visibility.Collapsed : Visibility.Visible;
            row.fill.Width = 320 * (fr ?? 0);

            var c = code;
            if (running is not null) row.buttons.Children.Add(Small("Cancel", Glyph.Close, () => TranslateApp.CancelDownload(c)));
            else if (code != TranslateLanguages.Pivot && !installed) row.buttons.Children.Add(Small("Download", Glyph.Download, () => _ = DownloadLanguages(new[] { c }), accent: true));
            else if (code != TranslateLanguages.Pivot)
            {
                if (TranslateApp.Store.UpdateAvailable(catalog, code)) row.buttons.Children.Add(Small("Update", Glyph.Refresh, () => _ = DownloadLanguages(new[] { c }), accent: true));
                row.buttons.Children.Add(Small("Delete", Glyph.Delete, () => _ = DeleteLanguage(c)));
            }
            // Speech model for listening (Vosk), where Windows can't listen.
            if (speechRun is not null) row.buttons.Children.Add(Small("Cancel", Glyph.Mic, () => TranslateApp.CancelDownload("speech:" + c)));
            else if (TranslateVoice.ListenerFor(code) == ListenEngine.VoskNeedsDownload && (installed || code == TranslateLanguages.Pivot))
                row.buttons.Children.Add(Small("Speech", Glyph.Mic, () => _ = DownloadSpeech(c)));
            else if (code != TranslateLanguages.Pivot && TranslateApp.Store.VoskReady(code))
                row.buttons.Children.Add(Small("Speech", Glyph.Delete, () => { TranslateApp.DeleteSpeech(c); Toast(TranslateLanguages.Name(c) + " speech model deleted."); }));
            // Reading voice: natural voices to sample and download, Windows voices.
            if (installed || code == TranslateLanguages.Pivot) row.buttons.Children.Add(Small("Voice", Glyph.Volume, () => _ = PickVoices(c)));
        }
    }

    static string SpeechNote(string code)
    {
        var listen = TranslateVoice.ListenerFor(code) switch
        {
            ListenEngine.Vosk => "listens offline",
            ListenEngine.Windows => "listens with Windows",
            ListenEngine.VoskNeedsDownload => "speech model " + TranslateApp.Size(TranslateVoice.SpeechDownloadSize(code)),
            _ => "no listening",
        };
        var voice = TranslateVoice.VoiceFor(code);
        return (voice is null ? "no voice" : voice.Downloadable ? "natural voice " + voice.Name : "voice " + voice.Name) + ", " + listen;
    }

    GlassButton Small(string text, string glyph, Action act, bool accent = false)
    {
        var b = new GlassButton(glyph, text, accent: accent) { Height = 44, Margin = new Thickness(6, 0, 0, 0) };
        if (!accent) b.SetForeground(P.Text);
        AutomationProperties.SetName(b, text);
        b.Click += act;
        return b;
    }

    async Task DeleteLanguage(string code)
    {
        if (!await Sheets.Confirm("Delete " + TranslateLanguages.Name(code) + "?", "Its translation models are removed from this PC. You can download it again any time.", "Delete", danger: true)) return;
        if (_engine is not null) await _engine.ForgetModelsAsync();
        TranslateApp.DeleteLanguage(code);
        _shown = null;
        Toast(TranslateLanguages.Name(code) + " deleted.");
    }

    async Task DownloadSpeech(string code)
    {
        try
        {
            if (await TranslateApp.DownloadSpeech(code)) Toast(TranslateLanguages.Name(code) + " speech recognition is ready.");
        }
        catch (Exception ex) { Log.Warn("Translate speech download: " + ex.Message); Toast("Couldn't download the speech model: " + ex.Message); }
    }

    // ───────── the language picker ─────────

    /// <summary>
    /// A sheet listing every language (searchable), with Detect first for the source, then recent ones, then the
    /// downloaded ones and the rest. Each shows whether it's downloaded or its size.
    /// </summary>
    Task<string?> PickLanguage(string title, string current, bool allowDetect, bool source)
    {
        return Sheets.Show<string?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header(title));
            var box = new GlassTextBox("Search languages", "", 17);
            s.Children.Add(box);
            var results = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
            var scroll = TimeKit.Scroll(results, 460);
            scroll.Height = 460;
            s.Children.Add(scroll);
            var catalog = TranslateApp.Catalog;
            var offered = catalog.IsEmpty ? TranslateLanguages.All.Select(l => l.Code).ToList() : (source ? catalog.Sources.Union(catalog.Targets) : catalog.Targets).ToList();
            void Fill()
            {
                results.Children.Clear();
                var q = box.Text.Trim();
                bool Match(string c) => q.Length == 0 || TranslateLanguages.Name(c).Contains(q, StringComparison.CurrentCultureIgnoreCase)
                    || (TranslateLanguages.Find(c)?.Native.Contains(q, StringComparison.CurrentCultureIgnoreCase) ?? false) || c.Equals(q, StringComparison.OrdinalIgnoreCase);
                if (allowDetect && q.Length == 0) results.Children.Add(PickRow(TranslateApp.Detect, current, done, "Works out the language as you type"));
                if (q.Length == 0)
                {
                    var recent = S.Recent.Where(offered.Contains).Take(5).ToList();
                    if (recent.Count > 0)
                    {
                        results.Children.Add(TimeKit.Caption("Recent"));
                        foreach (var c in recent) results.Children.Add(PickRow(c, current, done, null));
                    }
                    results.Children.Add(TimeKit.Caption("All languages"));
                }
                var list = offered.Where(Match).OrderBy(c => c == TranslateLanguages.Pivot ? 0 : TranslateApp.Store.LanguageInstalled(catalog, c) ? 1 : 2)
                    .ThenBy(TranslateLanguages.Name, StringComparer.CurrentCulture).ToList();
                foreach (var c in list) results.Children.Add(PickRow(c, current, done, null));
                if (list.Count == 0) results.Children.Add(Ui.Text("No language matches.", 15, Theme.SubText));
            }
            box.Box.TextChanged += (_, _) => Fill();
            box.Box.KeyDown += (_, e) =>
            {
                if (e.Key != System.Windows.Input.Key.Enter) return;
                var first = offered.FirstOrDefault(c => TranslateLanguages.Name(c).StartsWith(box.Text.Trim(), StringComparison.CurrentCultureIgnoreCase));
                if (first is not null) done(first);
            };
            Fill();
            var cancel = new GlassButton(null, "Cancel");
            cancel.Click += () => done(null);
            s.Children.Add(SheetHost.Buttons(cancel));
            return s;
        }, 540);
    }

    FrameworkElement PickRow(string code, string current, Action<string?> done, string? hint)
    {
        var catalog = TranslateApp.Catalog;
        var row = new DockPanel { Margin = new Thickness(12, 0, 12, 0), MinHeight = 52 };
        string right = code == TranslateApp.Detect || code == TranslateLanguages.Pivot ? ""
            : TranslateApp.Store.LanguageInstalled(catalog, code) ? "Downloaded"
            : catalog.PackSize(code) is > 0 and var size ? TranslateApp.Size(size) : "";
        var r = Ui.Text(right, 14, Theme.SubText);
        r.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(r, Dock.Right);
        row.Children.Add(r);
        if (code == current)
        {
            var check = Ui.Icon(Glyph.Check, 16, P.AccentInk);
            check.Margin = new Thickness(0, 0, 10, 0);
            DockPanel.SetDock(check, Dock.Left);
            row.Children.Add(check);
        }
        var label = new TextBlock { VerticalAlignment = VerticalAlignment.Center, FontFamily = Theme.UiFont, FontSize = Theme.Fs(16), Foreground = Theme.Text, TextTrimming = TextTrimming.CharacterEllipsis };
        label.Inlines.Add(new System.Windows.Documents.Run(code == TranslateApp.Detect ? "Detect language" : TranslateLanguages.Name(code)));
        var extra = hint ?? (TranslateLanguages.Find(code) is { } l && l.Native != l.Name ? l.Native : null);
        if (extra is not null) label.Inlines.Add(new System.Windows.Documents.Run("  " + extra) { Foreground = Theme.SubText, FontSize = Theme.Fs(14) });
        row.Children.Add(label);
        return TimeKit.Pressable(row, () => done(code), code == TranslateApp.Detect ? "Detect language" : TranslateLanguages.Name(code));
    }
}

static class TranslateUiExtensions
{
    /// <summary>Runs a tweak on an element and returns it (for building in one expression).</summary>
    public static T Also<T>(this T x, Action<T> act) { act(x); return x; }
}
