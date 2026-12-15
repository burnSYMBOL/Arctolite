using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using Arctolite.Core.Apps.Bible;
using Arctolite.Services;
using Arctolite.UI.Apps.Calendar;
using Arctolite.UI.Apps.Music;

namespace Arctolite.UI.Apps.Bible;

/// <summary>
/// The reader's own ESV API key, encrypted with Windows (DPAPI, current user) in the Bible's data folder: never in
/// settings.json, never shared (Crossway's terms: "You may not sell, share, or publish your access key").
/// </summary>
internal static class EsvKey
{
    static readonly byte[] Entropy = Encoding.UTF8.GetBytes("Arctolite.Bible.Esv.v1");
    static string FilePath => Path.Combine(AppHost.DataDir(BibleApp.Info), "esv-key.bin");
    static string? _cached;

    public static string? Get()
    {
        if (_cached is not null) return _cached.Length == 0 ? null : _cached;
        try
        {
            if (!File.Exists(FilePath)) { _cached = ""; return null; }
            _cached = Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(FilePath), Entropy, DataProtectionScope.CurrentUser));
        }
        catch (Exception ex) { Log.Warn("ESV key: " + ex.Message); _cached = ""; }
        return _cached.Length == 0 ? null : _cached;
    }

    public static void Set(string? key)
    {
        key = key?.Trim() ?? "";
        _cached = key;
        try
        {
            if (key.Length == 0) { if (File.Exists(FilePath)) File.Delete(FilePath); return; }
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllBytes(FilePath + ".tmp", ProtectedData.Protect(Encoding.UTF8.GetBytes(key), Entropy, DataProtectionScope.CurrentUser));
            File.Move(FilePath + ".tmp", FilePath, true);
        }
        catch (Exception ex) { Log.Warn("ESV key save: " + ex.Message); }
    }
}

public sealed partial class BibleWindow
{
    static readonly EsvCache Esv = new();
    static readonly HttpClient EsvHttp = new() { Timeout = TimeSpan.FromSeconds(20) };
    int _translationGroup = -1;

    /// <summary>
    /// The translations, in three groups: English, other languages (both downloaded once, checked, then offline), and
    /// online and copyrighted ones (the ESV through the reader's own free API key; the rest listed with why they
    /// can't be downloaded and a link to read the current passage on BibleGateway or YouVersion).
    /// </summary>
    async Task ManageTranslations(bool firstRun = false)
    {
        bool changed = false;
        if (_translationGroup < 0) _translationGroup = BibleApp.Current is { Language: not "en" } ? 1 : 0;
        await Sheets.Show<bool>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header(firstRun ? "Choose a Bible" : "Translations",
                $"{BibleCatalog.All.Count} public-domain and openly licensed translations, downloaded once (checked before use) and then read offline, or your own EPUB."));
            var list = new StackPanel();
            var host = new ContentControl();
            void Build()
            {
                list.Children.Clear();
                void Header(string text)
                {
                    var h = Ui.Text(text, 13, Theme.SubText, FontWeights.SemiBold);
                    h.Margin = new Thickness(0, list.Children.Count == 0 ? 0 : 14, 0, 8);
                    list.Children.Add(h);
                }
                Action pickedAct = () => { changed = true; if (firstRun) done(true); };
                if (_translationGroup == 2)
                {
                    list.Children.Add(ImportRow("Bought one of these as an EPUB? If it has no DRM, import it and read it here like any other translation.", Build, pickedAct));
                    Header("READ ONLINE");
                    list.Children.Add(EsvRow(Build, () => done(true)));
                    Header("NOT AVAILABLE TO DOWNLOAD");
                    var note = Ui.Text("These translations are copyrighted, so Arctolite can't download or store them. Open the passage you're reading on the publishers' licensed sites instead.", 13, Theme.SubText, wrap: true);
                    note.Margin = new Thickness(0, 0, 0, 10);
                    list.Children.Add(note);
                    foreach (var e in BibleElsewhere.All) list.Children.Add(ElsewhereRow(e));
                    return;
                }
                var mine = BibleApp.Installed().Where(t => t.Imported && (t.Language == "en") == (_translationGroup == 0)).ToList();
                list.Children.Add(ImportRow("Have a Bible as an EPUB (the NKJV, ESV or NIV you bought, for example)? Import it: chapters, search, notes, highlights and reading aloud all work with it.", Build, pickedAct));
                if (mine.Count > 0)
                {
                    Header("YOUR IMPORTED BIBLES");
                    foreach (var t in mine) list.Children.Add(TranslationRow(t, Build, pickedAct));
                }
                var group = BibleCatalog.All.Where(t => (t.Language == "en") == (_translationGroup == 0)).ToList();
                var installed = group.Where(BibleApp.IsInstalled).ToList();
                if (installed.Count > 0)
                {
                    Header("DOWNLOADED");
                    foreach (var t in installed) list.Children.Add(TranslationRow(t, Build, pickedAct));
                }
                foreach (var lang in group.Where(t => !BibleApp.IsInstalled(t)).GroupBy(t => t.LanguageName))
                {
                    Header(_translationGroup == 0 ? "TO DOWNLOAD" : lang.Key.ToUpperInvariant());
                    foreach (var t in lang) list.Children.Add(TranslationRow(t, Build, pickedAct));
                }
            }
            var seg = Kit.Segmented(P, new[] { "English", "Other languages", "Online & others" }, _translationGroup, i => { _translationGroup = i; Build(); });
            seg.Margin = new Thickness(0, 0, 0, 12);
            s.Children.Add(seg);
            Build();
            s.Children.Add(TimeKit.Scroll(list, 480));
            var close = new GlassButton(null, "Done", accent: true);
            close.Click += () => done(true);
            s.Children.Add(SheetHost.Buttons(close));
            return s;
        }, 680);
        if (changed || firstRun) ShowTab(_tab);
    }

    FrameworkElement ImportRow(string text, Action rebuild, Action picked)
    {
        var g = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.Children.Add(Ui.Text(text, 13, Theme.SubText, wrap: true));
        var b = new GlassButton(G.Import, "Import EPUB…") { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        b.Click += async () => { if (await ImportEpub()) { picked(); rebuild(); } };
        Grid.SetColumn(b, 1);
        g.Children.Add(b);
        return g;
    }

    /// <summary>
    /// Imports a Bible from the reader's own EPUB: reads it (off the UI thread), shows what was found (books,
    /// chapters, verses, a sample and any problems) and lets them name it, then saves it in the Bible's data folder.
    /// A DRM-protected book is explained, not imported. True when a translation was added.
    /// </summary>
    internal async Task<bool> ImportEpub()
    {
        var dlg = new Arctolite.UI.ArctolitePicker.OpenFileDialog { Filter = "EPUB books (*.epub)|*.epub|All files|*.*", Title = "Import a Bible from an EPUB" };
        if (dlg.ShowDialog(this) != true) return false;
        var path = dlg.FileName;
        Toast("Reading " + Path.GetFileName(path) + "…");
        EpubBible book;
        string sha;
        try { (book, sha) = await Task.Run(() => (BibleEpub.Read(path), BibleCatalog.Sha256Of(path))); }
        catch (Exception ex) { Log.Warn("Bible EPUB: " + ex); await Sheets.Confirm("Couldn't read that file", ex.Message, "OK"); return false; }
        if (!book.Usable)
        {
            var why = book.Problem ?? "No Bible text was found in it: the book's headings and contents didn't name any books of the Bible, or its verses aren't numbered." +
                (book.Issues.Count > 0 ? "\n\n" + string.Join("\n", book.Issues.Take(6)) : "");
            await Sheets.Confirm(book.Drm ? "This book is DRM-protected" : "Can't import this book", why, "OK");
            return false;
        }
        var choice = await Sheets.Show<(string Abbr, string Name, string Lang)?>(done =>
        {
            var s = new StackPanel();
            int books = book.Books.Count, ot = book.Books.Count(b => b.Book < 40), nt = books - ot;
            s.Children.Add(SheetHost.Header("Import " + (book.Title.Length > 0 ? book.Title : Path.GetFileName(path)),
                $"{books} of 66 books · {book.ChapterCount:N0} chapters · {book.Verses.Count:N0} verses" + (book.RedLetters ? " · words of Jesus in red" : "")));
            var stats = Ui.Text($"Old Testament: {ot} of 39 books. New Testament: {nt} of 27 books.", 14, Theme.Text, wrap: true);
            s.Children.Add(stats);
            var sampleVerse = book.Verses.FirstOrDefault(v => v.Book == 43 && v.Chapter == 3 && v.Verse == 16) ?? book.Verses[0];
            var sample = Ui.Text($"{new BibleReference(sampleVerse.Book, sampleVerse.Chapter, sampleVerse.Verse)} — {sampleVerse.Text}", 14, Theme.SubText, wrap: true);
            sample.FontStyle = FontStyles.Italic;
            sample.Margin = new Thickness(0, 8, 0, 8);
            s.Children.Add(sample);
            if (book.Issues.Count > 0)
            {
                s.Children.Add(Ui.Text("WORTH CHECKING", 12.5, Theme.SubText, FontWeights.SemiBold));
                var issues = new StackPanel();
                foreach (var i in book.Issues.Take(60)) issues.Children.Add(Ui.Text("• " + i, 13, Theme.SubText, wrap: true));
                if (book.Issues.Count > 60) issues.Children.Add(Ui.Text($"…and {book.Issues.Count - 60} more.", 13, Theme.SubText));
                s.Children.Add(new ScrollViewer { Content = issues, MaxHeight = 150, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly, Margin = new Thickness(0, 4, 0, 10) });
            }
            var abbr = new GlassTextBox("Short name (NKJV)", book.Abbreviation, 16);
            var name = new GlassTextBox("Name", book.Title.Length > 0 ? book.Title : Path.GetFileNameWithoutExtension(path), 16);
            var lang = new GlassTextBox("Language code (en, es, de…)", book.Language, 16);
            s.Children.Add(TimeKit.Caption("Short name"));
            s.Children.Add(abbr);
            s.Children.Add(TimeKit.Caption("Name"));
            s.Children.Add(name);
            s.Children.Add(TimeKit.Caption("Language"));
            s.Children.Add(lang);
            var note = Ui.Text("It's kept only on this PC, for you: Arctolite never uploads or shares it.", 12.5, Theme.SubText, wrap: true);
            note.Margin = new Thickness(0, 10, 0, 0);
            s.Children.Add(note);
            var cancel = new GlassButton(null, "Cancel");
            cancel.Click += () => done(null);
            var go = new GlassButton(G.Import, "Import", accent: true);
            go.Click += () =>
            {
                var a = abbr.Text.Trim();
                if (a.Length == 0) { abbr.Box.Focus(); return; }
                var l = lang.Text.Trim().ToLowerInvariant();
                done((a.Length > 12 ? a[..12] : a, name.Text.Trim().Length > 0 ? name.Text.Trim() : a, l.Length is >= 2 and <= 8 ? l : "en"));
            };
            s.Children.Add(SheetHost.Buttons(cancel, go));
            return TimeKit.Scroll(s, 680);
        }, 620);
        if (choice is not { } c) return false;
        try
        {
            var t = await Task.Run(() => BibleUserTranslations.Save(book, BibleApp.TextsDir, c.Abbr, c.Name, c.Lang, path, sha));
            S.Translation = t.Id;
            BibleApp.Save();
            Toast($"{t.Abbreviation} imported: {book.Books.Count} books, {book.Verses.Count:N0} verses");
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn("Bible import: " + ex);
            Toast("Couldn't import: " + ex.Message);
            return false;
        }
    }

    BibleReference CurrentPassage() => SelectedReference() ?? new BibleReference(S.Book, S.Chapter);

    FrameworkElement ElsewhereRow(BibleElsewhereEntry e)
    {
        var g = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        info.Children.Add(Ui.Text($"{e.Abbreviation} · {e.Name}", 17, Theme.Text, FontWeights.SemiBold, wrap: true));
        info.Children.Add(Ui.Text($"{e.Publisher} · {e.Why}", 13, Theme.SubText, wrap: true));
        g.Children.Add(info);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        var r = CurrentPassage();
        var gw = new GlassButton(null, "BibleGateway") { Margin = new Thickness(6, 0, 0, 0) };
        AutomationProperties.SetName(gw, $"Open {r} in the {e.Abbreviation} on BibleGateway");
        gw.Click += () => AppNotifier.OpenLink(BibleElsewhere.GatewayUrl(e, r));
        buttons.Children.Add(gw);
        if (BibleElsewhere.YouVersionUrl(e, r) is { } yv)
        {
            var b = new GlassButton(null, "YouVersion") { Margin = new Thickness(6, 0, 0, 0) };
            AutomationProperties.SetName(b, $"Open {r} in the {e.Abbreviation} on YouVersion");
            b.Click += () => AppNotifier.OpenLink(yv);
            buttons.Children.Add(b);
        }
        Grid.SetColumn(buttons, 1);
        g.Children.Add(buttons);
        return g;
    }

    FrameworkElement EsvRow(Action rebuild, Action closeSheet)
    {
        var g = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        info.Children.Add(Ui.Text("ESV · English Standard Version (online)", 17, Theme.Text, FontWeights.SemiBold, wrap: true));
        bool hasKey = EsvKey.Get() is not null;
        info.Children.Add(Ui.Text(hasKey
            ? "Read a chapter at a time through Crossway's ESV API with your key. Nothing is stored on disk (at most 500 verses are kept while the app runs). Non-commercial use only."
            : "Crossway lets you read the ESV through its free API for non-commercial use with your own key. Create a free API application at api.esv.org, then paste its key here.", 13, Theme.SubText, wrap: true));
        g.Children.Add(info);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        if (hasKey)
        {
            var read = new GlassButton(null, "Read " + new BibleReference(S.Book, S.Chapter), accent: true) { Margin = new Thickness(6, 0, 0, 0) };
            read.Click += () => { closeSheet(); _ = ShowEsv(new BibleReference(S.Book, S.Chapter)); };
            buttons.Children.Add(read);
        }
        else
        {
            var signUp = new GlassButton(null, "Get a free key") { Margin = new Thickness(6, 0, 0, 0) };
            signUp.Click += () => AppNotifier.OpenLink(EsvApi.SignUpUrl);
            buttons.Children.Add(signUp);
        }
        var key = new GlassButton(null, hasKey ? "Key…" : "Add key", accent: !hasKey) { Margin = new Thickness(6, 0, 0, 0) };
        key.Click += async () => { if (await EditEsvKey()) rebuild(); };
        buttons.Children.Add(key);
        Grid.SetColumn(buttons, 1);
        g.Children.Add(buttons);
        return g;
    }

    /// <summary>Paste, change or remove the ESV API key. True when it changed.</summary>
    async Task<bool> EditEsvKey()
    {
        var result = await Sheets.Show<string?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("ESV API key", "Your own key from api.esv.org (Account › API applications). It's kept encrypted on this PC and only sent to api.esv.org."));
            var box = new GlassTextBox("Paste your key", EsvKey.Get() ?? "", 16);
            s.Children.Add(box);
            var link = new GlassButton(null, "Create a free key at api.esv.org") { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 0) };
            link.Click += () => AppNotifier.OpenLink(EsvApi.SignUpUrl);
            s.Children.Add(link);
            var terms = Ui.Text("The ESV API is for non-commercial use: 5,000 requests a day, one chapter at a time here, and no more than 500 verses kept.", 13, Theme.SubText, wrap: true);
            terms.Margin = new Thickness(0, 10, 0, 0);
            s.Children.Add(terms);
            var buttons = new List<GlassButton>();
            if (EsvKey.Get() is not null)
            {
                var remove = new GlassButton(Glyph.Delete, "Remove", danger: true);
                remove.Click += () => done("");
                buttons.Add(remove);
            }
            var cancel = new GlassButton(null, "Cancel");
            cancel.Click += () => done(null);
            var save = new GlassButton(null, "Save", accent: true);
            save.Click += () => done(box.Text);
            buttons.Add(cancel);
            buttons.Add(save);
            s.Children.Add(SheetHost.Buttons(buttons.ToArray()));
            box.Loaded += (_, _) => box.Box.Focus();
            return s;
        }, 560);
        if (result is null) return false;
        EsvKey.Set(result);
        Esv.Clear();
        return true;
    }

    /// <summary>Fetches a chapter of the ESV (from the in-memory cache when it was read lately).</summary>
    static async Task<List<Verse>> EsvChapter(int book, int chapter, string key)
    {
        if (Esv.Get(book, chapter) is { } cached) return cached;
        using var req = EsvApi.Request(new BibleReference(book, chapter), key);
        HttpResponseMessage resp;
        try { resp = await EsvHttp.SendAsync(req); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { throw new BibleOnlineException("Couldn't reach api.esv.org: " + ex.Message, ex); }
        using (resp)
        {
            if (!resp.IsSuccessStatusCode) throw new BibleOnlineException(EsvApi.Problem((int)resp.StatusCode));
            var verses = EsvApi.Parse(await resp.Content.ReadAsStringAsync());
            Esv.Put(book, chapter, verses);
            return verses;
        }
    }

    /// <summary>
    /// A chapter of the ESV in a sheet: selectable text, the copyright notice and a link to www.esv.org (both required
    /// by Crossway), ‹ › to move chapter, and Copy with the reference.
    /// </summary>
    async Task ShowEsv(BibleReference start)
    {
        var key = EsvKey.Get();
        if (key is null) { await EditEsvKey(); key = EsvKey.Get(); if (key is null) return; }
        int book = start.Book, chapter = start.Chapter;
        await Sheets.Show<bool>(done =>
        {
            var s = new StackPanel();
            var title = Ui.Text("", 22, Theme.Text, FontWeights.SemiBold);
            var status = Ui.Text("Loading…", 14, Theme.SubText, wrap: true);
            var doc = new FlowDocument { PagePadding = new Thickness(0), FontFamily = ScriptureFont, FontSize = Math.Min(S.FontSize, 22), Foreground = Theme.Text };
            var box = new RichTextBox
            {
                Document = doc, IsReadOnly = true, IsDocumentEnabled = true, BorderThickness = new Thickness(0), Background = System.Windows.Media.Brushes.Transparent,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 440, MinHeight = 200, SelectionBrush = Accent,
            };
            AutomationProperties.SetName(box, "ESV text");
            List<Verse> shown = new();
            int loads = 0;
            async void Load()
            {
                // ‹ › pressed again before the last chapter arrived: only the newest load may fill the page.
                int mine = ++loads;
                title.Text = $"{BibleBooks.Get(book).Name} {chapter} · ESV";
                status.Text = "Loading…";
                doc.Blocks.Clear();
                shown = new();
                try
                {
                    var got = await EsvChapter(book, chapter, key);
                    if (mine != loads) return;
                    shown = got;
                    var para = new Paragraph();
                    foreach (var v in shown)
                    {
                        if (v.Paragraph && para.Inlines.Count > 0) { doc.Blocks.Add(para); para = new Paragraph(); }
                        para.Inlines.Add(new Run(v.Number + " ") { FontSize = doc.FontSize * 0.6, Foreground = Theme.SubText, BaselineAlignment = BaselineAlignment.Superscript });
                        para.Inlines.Add(new Run(v.Text + " "));
                    }
                    doc.Blocks.Add(para);
                    status.Text = "";
                }
                catch (Exception ex) { if (mine == loads) status.Text = ex is BibleOnlineException ? ex.Message : "Couldn't load the ESV: " + ex.Message; Log.Info("ESV: " + ex.Message); }
            }
            void Move(int dir)
            {
                int c = chapter + dir, b = book;
                if (c < 1) { if (b == 1) return; b--; c = BibleBooks.Get(b).Chapters; }
                else if (c > BibleBooks.Get(b).Chapters) { if (b == 66) return; b++; c = 1; }
                (book, chapter) = (b, c);
                Load();
            }
            var top = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            top.ColumnDefinitions.Add(new ColumnDefinition());
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            top.Children.Add(title);
            var nav = new StackPanel { Orientation = Orientation.Horizontal };
            var prev = new GlassButton(Glyph.ChevronLeft, null) { Width = 48 };
            AutomationProperties.SetName(prev, "Previous chapter");
            prev.Click += () => Move(-1);
            var next = new GlassButton(Glyph.ChevronRight, null) { Width = 48, Margin = new Thickness(6, 0, 0, 0) };
            AutomationProperties.SetName(next, "Next chapter");
            next.Click += () => Move(1);
            nav.Children.Add(prev);
            nav.Children.Add(next);
            Grid.SetColumn(nav, 1);
            top.Children.Add(nav);
            s.Children.Add(top);
            s.Children.Add(status);
            s.Children.Add(box);
            var notice = Ui.Text(EsvApi.Copyright, 11, Theme.SubText, wrap: true);
            notice.Margin = new Thickness(0, 10, 0, 4);
            s.Children.Add(notice);
            var site = new GlassButton(null, "www.esv.org") { HorizontalAlignment = HorizontalAlignment.Left, Height = 36 };
            site.Click += () => AppNotifier.OpenLink(EsvApi.SiteUrl);
            s.Children.Add(site);
            var copy = new GlassButton(Glyph.Copy, "Copy");
            copy.Click += () =>
            {
                var selected = box.Selection.Text.Trim();
                var text = selected.Length > 0 ? selected : string.Join(" ", shown.Select(v => v.Text));
                if (text.Length == 0) return;
                var r = new BibleReference(book, chapter);
                try { Clipboard.SetText($"{text}\n— {r} (ESV)"); Toast("Copied"); } catch (Exception ex) { Toast("Couldn't copy: " + ex.Message); }
            };
            var ok = new GlassButton(null, "Done", accent: true);
            ok.Click += () => done(true);
            s.Children.Add(SheetHost.Buttons(copy, ok));
            Load();
            return s;
        }, 720);
    }

    /// <summary>Windows' Share sheet for some text (falls back to copying).</summary>
    void ShareText(string title, string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        try
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            var dtm = Windows.ApplicationModel.DataTransfer.DataTransferManagerInterop.GetForWindow(hwnd);
            void Handler(Windows.ApplicationModel.DataTransfer.DataTransferManager sender, Windows.ApplicationModel.DataTransfer.DataRequestedEventArgs e)
            {
                e.Request.Data.Properties.Title = title;
                e.Request.Data.SetText(text);
                sender.DataRequested -= Handler;
            }
            dtm.DataRequested += Handler;
            Windows.ApplicationModel.DataTransfer.DataTransferManagerInterop.ShowShareUIForWindow(hwnd);
        }
        catch (Exception ex)
        {
            Log.Info("Bible share: " + ex.Message);
            try { Clipboard.SetText(text); Toast("Sharing isn't available here: copied instead"); } catch { }
        }
    }
}
