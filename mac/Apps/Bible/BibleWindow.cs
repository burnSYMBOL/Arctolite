using System.Globalization;
using Arctolite.Core.Apps.Bible;
using Arctolite.Services;
using Arctolite.UI.Apps.Calendar;
using Arctolite.UI.Apps.Music;

namespace Arctolite.UI.Apps.Bible;

/// <summary>
/// An Arctolite Bible window: Today (Verse of the Day, continue reading, plans), Read, Plans, Search and Notes tabs
/// at the bottom like the YouVersion app. Keyboard: 1–5 switch tabs; in Read, ← → change chapter, ⌘F searches, ⌘G goes to
/// a passage, ⌘[ and ⌘] go back and forward, ⌘C copies with the reference, ⌘+ and ⌘− change the text size, Esc lets go.
/// </summary>
public sealed partial class BibleWindow : AppWindow
{
    static BibleSettings S => BibleApp.Settings;
    static BibleLibrary L => BibleApp.Library;
    static readonly string[] TabNames = { "Today", "Read", "Plans", "Search", "Notes" };
    // Home, book, calendar check, search, edit.
    static readonly string[] TabGlyphs = { "", "", "", "", "" };
    // The shared Arctolite accent (light blue by default, or the user's choice).
    internal static Color AccentColor => Skin.Accent;
    /// <summary>The accent as text and icons need it: always readable on the page.</summary>
    IBrush Accent => P.AccentInk;

    readonly Grid _page = new();
    readonly Grid _tabBar = new();
    readonly List<GlassButton> _tabs = new();
    int _tab;
    bool _dirty;

    public BibleWindow(int tab) : base(BibleApp.Info, BibleApp.Settings.Look, 1120, 820)
    {
        Body.RowDefinitions.Add(new RowDefinition());
        Body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Body.Children.Add(_page);
        Grid.SetRow(_tabBar, 1);
        Body.Children.Add(_tabBar);
        BuildTabBar();
        LookChanged += () => { BuildTabBar(); ShowTab(_tab); };
        Action changed = () => { if (Sheets.IsOpen) _dirty = true; else LibraryChangedOnPage(); };
        BibleApp.LibraryChanged += changed;
        Sheets.AllClosed += () => { if (_dirty) { _dirty = false; LibraryChangedOnPage(); } };
        Closed += (_, _) => BibleApp.LibraryChanged -= changed;
        // Back in front after days: a new Verse of the Day, and reminders for the two weeks from now.
        Activated += (_, _) => { if (_shown == DateOnly.FromDateTime(DateTime.Now)) return; _shown = DateOnly.FromDateTime(DateTime.Now); Reminders.Sync(); if (_tab == 0 && !Sheets.IsOpen) ShowTab(0); };
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        Closed += (_, _) => Speech.StopIf(this);
        SetupReader();
        if (!S.BuiltInAdded && BibleApp.Installed().Count == 0) Do(Prepare(true));
        ShowTab(Math.Clamp(tab, 0, TabNames.Length - 1));
        Reminders.Sync();
    }
    DateOnly _shown = DateOnly.FromDateTime(DateTime.Now);

    public void SelectTab(int tab) => ShowTab(Math.Clamp(tab, 0, TabNames.Length - 1));

    /// <summary>Opens the reader at a passage (selecting its verses when it's not a whole chapter).</summary>
    public void GoTo(BibleReference r, bool keepPlan = false, int? at = null)
    {
        if (!keepPlan) _planContext = null;
        Remember();
        S.Book = r.Book;
        S.Chapter = r.Chapter;
        BibleApp.Save();
        _selected.Clear();
        if (!r.WholeChapter) for (int v = r.FirstVerse; v <= (r.EndChapter is null ? r.LastVerse : r.FirstVerse); v++) _selected.Add(v);
        _scrollTo = r.WholeChapter ? at is > 1 ? at : null : r.FirstVerse;
        ShowTab(1);
    }

    /// <summary>Files dropped on the app or opened with it: EPUB Bibles and exported highlights and notes.</summary>
    public async void OpenFiles(IReadOnlyList<string> files)
    {
        if (Sheets.IsOpen) return;
        if (files.FirstOrDefault(f => f.EndsWith(".epub", StringComparison.OrdinalIgnoreCase)) is { } epub) { if (await ImportEpub(epub)) ShowTab(1); }
        else if (files.FirstOrDefault(f => f.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) is { } json) ImportLibrary(json);
    }

    public void AskPassage() { if (!Sheets.IsOpen) Do(PickPassage()); }

    // ───────── back and forward ─────────

    readonly List<(int Book, int Chapter)> _back = new(), _forward = new();

    /// <summary>Leaving the chapter on screen for a far one: ⌘[ comes back to it.</summary>
    void Remember() { if (_back.Count > 0 && _back[^1] == (S.Book, S.Chapter)) return; _back.Add((S.Book, S.Chapter)); if (_back.Count > 100) _back.RemoveAt(0); _forward.Clear(); }

    public void History(int dir)
    {
        if (Sheets.IsOpen) return; var (from, to) = dir < 0 ? (_back, _forward) : (_forward, _back);
        while (from.Count > 0 && from[^1] == (S.Book, S.Chapter)) from.RemoveAt(from.Count - 1);
        if (from.Count == 0) return; to.Add((S.Book, S.Chapter)); (S.Book, S.Chapter) = from[^1]; from.RemoveAt(from.Count - 1); _planContext = null; _selected.Clear(); ShowTab(1);
    }

    void OnKey(object? sender, KeyEventArgs e)
    {
        if (Sheets.IsOpen || Menu.IsOpen) return;
        bool typing = e.Source is TextBox; var mods = e.KeyModifiers; bool cmd = mods == KeyModifiers.Meta, reading = _tab == 1;
        if (cmd) switch (e.Key)
        {
            case Key.F: ShowTab(3); break;
            case Key.G or Key.L: Do(PickPassage()); break;
            case Key.P: Do(PrintPassage()); break;
            case Key.OemOpenBrackets: History(-1); break;
            case Key.OemCloseBrackets: History(1); break;
            case Key.OemPlus or Key.Add when reading: S.FontSize = Math.Min(40, S.FontSize + 1); ApplyText(); break;
            case Key.OemMinus or Key.Subtract when reading: S.FontSize = Math.Max(14, S.FontSize - 1); ApplyText(); break;
            case Key.C when reading && !typing && _selected.Count > 0: Do(CopySelection(keep: true)); break;
            case Key.A when reading && !typing: ClearSelection(); foreach (var v in _verses) _selected.Add(v.Number); _sheet.Repaint(); UpdateActionBar(); break;
            default: return;
        }
        else if (typing) return;
        else if (mods == KeyModifiers.None && e.Key is >= Key.D1 and <= Key.D5) ShowTab(e.Key - Key.D1);
        else if (reading && mods == KeyModifiers.None && e.Key is Key.Left or Key.Right) MoveChapter(e.Key == Key.Right ? 1 : -1);
        else if (reading && e.Key == Key.Escape && _selected.Count > 0) ClearSelection();
        else if (reading && e.Key == Key.Space && Speech.IsSpeaking(this) && e.Source is not GlassButton) TogglePause();
        // The page scrolls from the keyboard wherever the focus is.
        else if (reading && mods is KeyModifiers.None or KeyModifiers.Shift && e.Key is Key.Down or Key.Up or Key.Space or Key.PageDown or Key.PageUp or Key.Home or Key.End && e.Source is not GlassButton)
        {
            double page = Math.Max(80, _scroll.Viewport.Height - S.FontSize * S.LineSpacing * 2), line = S.FontSize * S.LineSpacing * 2;
            _scroll.ScrollToVerticalOffset(e.Key switch { Key.Home => 0, Key.End => _scroll.Extent.Height, Key.Down => _scroll.Offset.Y + line, Key.Up => _scroll.Offset.Y - line, Key.PageUp => _scroll.Offset.Y - page, Key.Space when mods == KeyModifiers.Shift => _scroll.Offset.Y - page, _ => _scroll.Offset.Y + page });
        }
        else return;
        e.Handled = true;
    }

    void BuildTabBar()
    {
        _tabBar.Children.Clear();
        _tabBar.ColumnDefinitions.Clear();
        _tabs.Clear();
        _tabBar.Background = P.Bar;
        for (int i = 0; i < TabNames.Length; i++)
        {
            int idx = i;
            _tabBar.ColumnDefinitions.Add(new ColumnDefinition());
            var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            stack.Children.Add(Ui.Icon(TabGlyphs[i], 22, P.SubText));
            var label = Ui.Text(TabNames[i], 12, P.SubText, FontWeights.SemiBold);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            label.Margin = new Thickness(0, 4, 0, 0);
            stack.Children.Add(label);
            var b = TimeKit.Pressable(stack, () => ShowTab(idx), TabNames[i]);
            b.Height = 52;
            b.Margin = new Thickness(4, 4, 4, 6);
            Grid.SetColumn(b, i);
            _tabBar.Children.Add(b);
            _tabs.Add(b);
        }
    }

    void ShowTab(int tab)
    {
        if (_tab == 1 && tab != 1) Speech.StopIf(this);
        _tab = tab; Toasts.Margin = new Thickness(0, 0, 0, tab == 1 ? 124 : 70);
        if (S.Tab != tab) { S.Tab = tab; BibleApp.Save(); }
        for (int i = 0; i < _tabs.Count; i++)
        {
            var fg = i == tab ? Accent : P.SubText;
            if (_tabs[i].Child is StackPanel s) foreach (var c in s.Children.OfType<TextBlock>()) c.Foreground = fg;
            AutomationProperties.SetItemStatus(_tabs[i], i == tab ? "Selected" : "");
        }
        Actions.Children.Clear();
        Leading.Children.Clear();
        _page.Children.Clear();
        TitleText.Text = TabNames[tab];
        SetSubtitle(null);
        switch (tab)
        {
            case 0: _page.Children.Add(TodayPage()); break;
            case 1: _page.Children.Add(ReaderPage()); break;
            case 2: _page.Children.Add(PlansPage()); break;
            case 3: _page.Children.Add(SearchPage()); break;
            default: _page.Children.Add(NotesPage()); break;
        }
        AddAction(Glyph.More, "Bible settings", ShowSettingsMenu);
    }

    /// <summary>Highlights, notes, bookmarks or plans changed (here or in the other process).</summary>
    void LibraryChangedOnPage()
    {
        if (_tab == 1) { RefreshMarks(); return; }
        if (_tab == 3) return;
        // Stays where it was: a day ticked off far down a plan, a note removed from a long list.
        double at = _page.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault()?.Offset.Y ?? 0; _again = true; ShowTab(_tab); _again = false;
        if (at > 0 && _page.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault() is { } sv) { sv.UpdateLayout(); sv.ScrollToVerticalOffset(at); }
    }
    bool _again; int _lazyCount;

    /// <summary>Fills a long list as it's scrolled, so thousands of rows open at once.</summary>
    void Lazy(ScrollViewer sv, Panel into, IReadOnlyList<Func<Control>> rows, int first = 40)
    {
        int n = 0; void More(int upTo) { for (; n < Math.Min(upTo, rows.Count); n++) into.Children.Add(rows[n]()); _lazyCount = n; } More(_again ? Math.Max(first, _lazyCount) : first);
        sv.ScrollChanged += (_, _) => { if (n < rows.Count && sv.Offset.Y + sv.Viewport.Height * 2 > sv.Extent.Height) More(n + 40); };
    }

    public void ShowSettings() => Do(SettingsSheet(S.Look, l => { S.Look = l; BibleApp.Save(); }, s =>
    {
        TextOptions(s); s.Children.Add(SettingsCaption("Every day"));
        var row = new StackPanel(); var time = new GlassTextBox("Time (7:30)", TimeKit.Time((S.DailyVerse ?? new TimeOnly(7, 30)).ToTimeSpan())) { Width = 120, HorizontalAlignment = HorizontalAlignment.Left, IsVisible = S.DailyVerse is not null, Margin = new Thickness(0, 8, 0, 0) };
        s.Children.Add(SwitchRow("Verse of the Day notification", "Off unless you turn it on. macOS keeps and shows it, so nothing of Arctolite runs in the background; opening the app now and then keeps it going.", S.DailyVerse is not null, on =>
        {
            time.IsVisible = on; S.DailyVerse = on ? ReadTime(time.Text) ?? new TimeOnly(7, 30) : null; BibleApp.Save(); if (on) AllowReminders(); Reminders.Sync();
        }));
        time.Box.LostFocus += (_, _) => { if (S.DailyVerse is null) return; S.DailyVerse = ReadTime(time.Text) ?? S.DailyVerse; time.Text = TimeKit.Time(S.DailyVerse.Value.ToTimeSpan()); BibleApp.Save(); Reminders.Sync(); }; row.Children.Add(time); s.Children.Add(row);
    }));

    /// <summary>"7:30", "7:30 AM", "19.30", "8 pm".</summary>
    internal static TimeOnly? ReadTime(string text)
    {
        var m = System.Text.RegularExpressions.Regex.Match(text.Trim().ToLowerInvariant().Replace('\u202f', ' '), @"^(\d{1,2})(?:[:.h ]?(\d{2}))?\s*([ap])?\.?m?\.?$"); if (!m.Success) return null; int h = int.Parse(m.Groups[1].Value), n = m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : 0;
        if (m.Groups[3].Success) { if (h is < 1 or > 12) return null; h = h % 12 + (m.Groups[3].Value == "p" ? 12 : 0); } return h < 24 && n < 60 ? new TimeOnly(h, n) : null;
    }

    /// <summary>Asks macOS for permission to notify; says so kindly when it's refused.</summary>
    void AllowReminders() => Reminders.Ask(ok => { if (ok) Reminders.Sync(); else Toast("macOS doesn't let Arctolite Bible send notifications.", "Open Settings", () => Mac.OpenUrl("x-apple.systempreferences:com.apple.Notifications-Settings.extension")); });

    void ShowSettingsMenu()
    {
        var items = LookMenuItems(S.Look, l => { S.Look = l; BibleApp.Save(); SetLook(l); });
        items.Add(new MenuItemSpec("", "-", null));
        items.Add(new MenuItemSpec(G.Book, "Translations…", () => Do(ManageTranslations())));
        items.Add(new MenuItemSpec(G.FontSize, "Text and reading…", () => Do(ShowTextSettings())));
        items.Add(new MenuItemSpec("\uE767", "Reading voice…", () => Do(PickVoice())));
        items.Add(new MenuItemSpec("sf:printer", "Print a passage…", () => Do(PrintPassage()), Hint: "⌘P"));
        items.Add(new MenuItemSpec("", "-", null));
        items.Add(new MenuItemSpec("sf:square.and.arrow.up", "Export highlights and notes…", ExportLibrary));
        items.Add(new MenuItemSpec("sf:square.and.arrow.down", "Import highlights and notes…", () => ImportLibrary(null)));
        items.Add(new MenuItemSpec("sf:doc.plaintext", "Export notes as Markdown…", ExportNotes));
        items.Add(new MenuItemSpec("", "-", null));
        items.Add(new MenuItemSpec(Glyph.Settings, "Settings…", ShowSettings, Hint: "⌘,"));
        ShowMenu(items, Actions.Children.OfType<FrameworkElement>().LastOrDefault(), "Bible");
    }

    // ───────── translations ─────────

    FrameworkElement TranslationRow(BibleTranslation t, Action rebuild, Action picked)
    {
        var g = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var title = Ui.Text($"{t.Abbreviation} · {t.Name}", 17, Skin.Text, FontWeights.SemiBold, wrap: true);
        info.Children.Add(title);
        var sub = Ui.Text($"{t.LanguageName} · {t.About}", 13, Skin.SubText, wrap: true);
        info.Children.Add(sub);
        // Before a download: its licence and where it comes from (the size is on the button).
        if (!t.Imported) info.Children.Add(Ui.Text(t.Id == BuiltIn.Id ? $"{t.License} · comes with Arctolite Bible" : $"{t.License} · from {SourceOf(t)}", 12, Skin.SubText, wrap: true));
        var status = Ui.Text("", 13, Skin.Text, wrap: true); status.IsVisible = false; status.PropertyChanged += (_, e) => { if (e.Property == TextBlock.TextProperty) status.IsVisible = status.Text?.Length > 0; };
        info.Children.Add(status);
        g.Children.Add(info);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        Grid.SetColumn(buttons, 1);
        g.Children.Add(buttons);
        bool installed = BibleApp.IsInstalled(t);
        if (installed)
        {
            bool current = BibleApp.Current?.Id == t.Id;
            if (!t.Imported && t.Format is BibleFormat.Usfx or BibleFormat.Osis && BibleApp.Text(t.Id) is { HasFootnotes: false } have && have.Meta("notes") is null && t.Id is "web" or "webbe" or "bsb" or "kjv" or "lsv" && t.Id != BuiltIn.Id)
            {
                var again = new GlassButton(Glyph.Refresh, "Get footnotes") { Margin = new Thickness(6, 0, 0, 0), ToolTip = $"Downloads the {t.Abbreviation} again, now with its footnotes ({t.Bytes / 1_000_000.0:0} MB)" };
                again.Click += async () => { again.IsEnabled = false; status.Text = "Downloading…"; try { await BibleApp.Again(t, new Progress<double>(p => status.Text = $"Downloading… {p * 100:0}%")); NoFootnotes.Add(t.Id); picked(); rebuild(); } catch (Exception ex) { Log.Warn("Bible download: " + ex.Message); status.Text = ex is BibleDownloadException ? ex.Message : "Couldn't download: " + ex.Message; again.IsEnabled = true; } };
                if (!NoFootnotes.Contains(t.Id)) buttons.Children.Add(again);
            }
            status.Text = current ? "Reading now" : S.Parallel == t.Id && S.ParallelOn ? "Side by side" : "Downloaded";
            if (!current)
            {
                var read = new GlassButton(null, "Read", accent: true) { Margin = new Thickness(6, 0, 0, 0) };
                read.Click += () => { S.Translation = t.Id; BibleApp.Save(); picked(); rebuild(); };
                buttons.Children.Add(read);
                var side = new GlassButton(null, "Side by side") { Margin = new Thickness(6, 0, 0, 0) };
                side.Click += () => { S.Parallel = t.Id; S.ParallelOn = true; BibleApp.Save(); picked(); rebuild(); };
                buttons.Children.Add(side);
            }
            var remove = new GlassButton(Glyph.Delete, null, danger: true) { Margin = new Thickness(6, 0, 0, 0), Width = 40 };
            AutomationProperties.SetName(remove, "Remove " + t.Abbreviation);
            remove.Click += async () =>
            {
                if (!await Sheets.Confirm("Remove " + t.Abbreviation + "?", t.Imported
                    ? "Its text goes to the Trash (your highlights and notes stay). Import the EPUB again to get it back."
                    : "Its text goes to the Trash (your highlights and notes stay). You can get it back any time.", "Remove", danger: true)) return;
                if (!BibleApp.Remove(t)) { Toast("macOS couldn't move it to the Trash."); return; }
                picked();
                rebuild();
            };
            buttons.Children.Add(remove);
        }
        else
        {
            bool inside = t.Id == BuiltIn.Id; var get = new GlassButton(G.Import, inside ? "Add" : $"Download {t.Bytes / 1_000_000.0:0} MB") { Margin = new Thickness(6, 0, 0, 0) };
            buttons.Children.Add(get);
            async void Start()
            {
                get.IsEnabled = false;
                var progress = new Progress<double>(p => status.Text = p < 0.8 ? $"Downloading… {p / 0.8 * 100:0}%" : "Preparing the text and search index…");
                status.Text = inside ? "Getting it ready…" : "Downloading…";
                try
                {
                    if (inside) await BibleApp.AddBuiltIn(); else await BibleApp.InstallAsync(t, progress);
                    status.Text = "Downloaded";
                    if (BibleApp.Installed().Count == 1) { S.Translation = t.Id; BibleApp.Save(); }
                    picked();
                    rebuild();
                }
                catch (Exception ex)
                {
                    Log.Warn("Bible download: " + ex.Message);
                    status.Text = ex is BibleDownloadException ? ex.Message : "Couldn't download: " + ex.Message;
                    get.IsEnabled = true;
                }
            }
            get.Click += Start;
            if (BibleApp.IsInstalling(t)) Start();
        }
        return g;
    }

    /// <summary>Downloaded again and still without footnotes: not offered twice.</summary>
    static readonly HashSet<string> NoFootnotes = new();
    static string SourceOf(BibleTranslation t) => t.Url.StartsWith("https://web.archive.org") ? "eBible.org (Internet Archive)" : t.Url.Contains("seven1m/open-bibles") ? "github.com/seven1m/open-bibles" : "github.com/scrollmapper/bible_databases";

    /// <summary>Text size, spacing, font, red letters, verse numbers and layout, applied as they change.</summary>
    async Task ShowTextSettings()
    {
        await Sheets.Show<bool>(done =>
        {
            var root = new DockPanel(); var h = SheetHost.Header("Text"); DockPanel.SetDock(h, Dock.Top); root.Children.Add(h); var s = new StackPanel { Margin = new Thickness(2, 0, 18, 6) }; TextOptions(s);
            var ok = new GlassButton(null, "Done", accent: true); ok.Click += () => done(true); var b = SheetHost.Buttons(ok); DockPanel.SetDock(b, Dock.Bottom); root.Children.Add(b); root.Children.Add(TimeKit.Scroll(s, 640)); return root;
        }, 560);
        BibleApp.Save();
    }

    /// <summary>The typefaces to read in: Apple's New York first, Georgia, two other book faces, and San Francisco.</summary>
    static readonly (string Key, string Name, string Family)[] Faces = [("newyork", "New York", ".New York, Georgia"), ("georgia", "Georgia", "Georgia"), ("charter", "Charter", "Charter, Georgia"), ("iowan", "Iowan", "Iowan Old Style, Georgia"), ("sans", "Sans serif", "")];

    /// <summary>
    /// A typeface at a size. New York is one font for every size: small text needs its wider, sturdier letters, large
    /// text its finer ones, and only the "optical size" says which.
    /// </summary>
    Typeface FaceAt(double size, FontWeight weight = FontWeight.Normal) => new(ScriptureFont, FontStyle.Normal, weight, FontStretch.Normal, S.Face == "newyork" ? Optical(size) : null);
    static FontVariationSettings Optical(double size) => FontVariationSettings.Parse(FormattableString.Invariant($"opsz={Math.Clamp(size, 12, 256):0}"));
    /// <summary>Sets a text in the reader's typeface.</summary>
    T Scripture<T>(T t) where T : TextBlock { t.FontFamily = ScriptureFont; if (S.Face == "newyork") TextElement.SetFontVariations(t, Optical(t.FontSize)); return t; }

    void TextOptions(StackPanel s)
    {
        void Cap(string t) => s.Children.Add(SettingsCaption(t));
        Cap("Text size"); var row = new DockPanel(); var shown = Ui.Text($"{S.FontSize:0}", 14); shown.Width = 30; shown.TextAlignment = TextAlignment.Right; DockPanel.SetDock(shown, Dock.Right); row.Children.Add(shown); var size = new GlassSlider(14, 40, S.FontSize, 1); AutomationProperties.SetName(size, "Text size"); size.ValueChanged += v => { S.FontSize = v; shown.Text = $"{v:0}"; ApplyText(); }; row.Children.Add(size); s.Children.Add(row);
        Cap("Font"); var font = new ChoiceChips(Faces.Select(f => f.Name).ToList(), Math.Max(0, Array.FindIndex(Faces, f => f.Key == S.Face))); foreach (var (b, f) in font.Children.OfType<GlassButton>().Zip(Faces)) if (f.Family.Length > 0 && b.Child is Panel c) foreach (var t in c.Children.OfType<TextBlock>()) { t.FontFamily = new FontFamily(f.Family); if (f.Key == "newyork") TextElement.SetFontVariations(t, Optical(14)); } font.SelectionChanged += i => { S.Face = Faces[i].Key; ApplyText(); }; s.Children.Add(font);
        Cap("Line spacing"); var spacing = new ChoiceChips(["Compact", "Normal", "Airy"], S.LineSpacing < 1.45 ? 0 : S.LineSpacing < 1.75 ? 1 : 2); spacing.SelectionChanged += i => { S.LineSpacing = i switch { 0 => 1.35, 1 => 1.6, _ => 1.9 }; ApplyText(); }; s.Children.Add(spacing);
        Cap("Columns"); var columns = new ChoiceChips(["Auto", "1", "2", "3"], Math.Clamp(S.Columns, 0, 3)); columns.SelectionChanged += i => { S.Columns = i; ApplyText(); }; s.Children.Add(columns); s.Children.Add(Ui.Text("Auto reads in two columns when the window is wide enough. Read down a column, then the next, then scroll on.", 12, Skin.SubText, wrap: true));
        void Sw(string t, string d, bool on, Action<bool> set) => s.Children.Add(SwitchRow(t, d, on, v => { set(v); ApplyText(); }));
        Sw("Words of Jesus in red", "In translations that mark them (KJV and WEB do).", S.RedLetters, v => S.RedLetters = v); Sw("Verse numbers", "", S.VerseNumbers, v => S.VerseNumbers = v); Sw("Footnotes", "The translators' notes, as small letters in the text. A click shows one.", S.Footnotes, v => S.Footnotes = v); Sw("One verse per line", "Instead of paragraphs like a printed Bible.", S.VersePerLine, v => S.VersePerLine = v); Sw("Keep reading aloud", "Goes on into the next chapter.", S.KeepReading, v => S.KeepReading = v);
    }

    void ApplyText()
    {
        BibleApp.Save();
        if (_tab == 1) RenderChapter(keepScroll: true);
    }

    /// <summary>The voices this Mac has for the translation's language: hear one, choose one, set the speed.</summary>
    internal async Task PickVoice()
    {
        var lang = BibleApp.Current?.Language ?? "en"; Speech.StopIf(this); Speech.ForgetVoices(); var key = Speech.Key(lang); var name = System.Globalization.CultureInfo.GetCultureInfo(key).EnglishName; var trial = BibleApp.Text(BibleApp.Current?.Id)?.Passage(BibleReference.Parse("John 1:5")!).FirstOrDefault()?.Text ?? "The light shineth in darkness.";
        await Sheets.Show<bool>(done =>
        {
            var s = new StackPanel(); s.Children.Add(SheetHost.Header("Reading voice", $"The {name} voices on this Mac.")); var list = new StackPanel(); var voices = Speech.For(lang);
            void Build()
            {
                list.Children.Clear(); var now = Speech.VoiceFor(lang)?.Id;
                foreach (var v in voices)
                {
                    var g = new DockPanel { Margin = new Thickness(0, 0, 8, 4) }; var play = IconButton(G.Play, "Hear " + v.Name, () => { Speech.Engine.Stop(); Speech.Engine.Say(trial, v.Id, S.VoiceRate); }); play.SetForeground(Skin.Text); DockPanel.SetDock(play, Dock.Right); g.Children.Add(play);
                    var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; info.Children.Add(Ui.Text(v.Name, 14, weight: v.Id == now ? FontWeight.SemiBold : FontWeight.Normal)); info.Children.Add(Ui.Text($"{Region(v.Language)} · {v.Kind}", 12, Skin.SubText));
                    var r = new DockPanel(); var tick = Ui.Icon(v.Id == now ? Glyph.Check : "", 13); tick.Width = 28; DockPanel.SetDock(tick, Dock.Left); r.Children.Add(tick); r.Children.Add(info); var b = new Border { Child = r, Padding = new Thickness(6), CornerRadius = new CornerRadius(9), Background = Brushes.Transparent }; AutomationProperties.SetName(b, v.Name + ", " + Region(v.Language)); Kit.Pressable(b, () => { S.Voices[key] = v.Id; BibleApp.Save(); Build(); }, pressed: Skin.Hover); g.Children.Add(b); list.Children.Add(g);
                }
                if (voices.Count == 0) list.Children.Add(Ui.Text($"This Mac has no {name} voice yet. macOS can download one for free: System Settings › Accessibility › Spoken Content › System voice › Manage Voices.", 14, wrap: true));
            }
            Build(); s.Children.Add(TimeKit.Scroll(list, Room(340, 310))); s.Children.Add(SettingsCaption("Speed")); var row = new DockPanel(); var shown = Ui.Text($"{S.VoiceRate:0.0}×", 14); shown.Width = 44; shown.TextAlignment = TextAlignment.Right; DockPanel.SetDock(shown, Dock.Right); row.Children.Add(shown); var speed = new GlassSlider(0.5, 2, S.VoiceRate, 0.1); AutomationProperties.SetName(speed, "Speed"); speed.ValueChanged += v => { S.VoiceRate = v; shown.Text = $"{v:0.0}×"; }; row.Children.Add(speed); s.Children.Add(row);
            s.Children.Add(Ui.Text("Voices marked Premium or Enhanced sound the most natural. macOS downloads them for free in Accessibility › Spoken Content.", 12, Skin.SubText, wrap: true));
            var more = new GlassButton(null, "Get more voices…"); more.Click += () => Mac.OpenUrl("x-apple.systempreferences:com.apple.Accessibility-Settings.extension?SpokenContent"); var ok = new GlassButton(null, "Done", accent: true); ok.Click += () => done(true); s.Children.Add(SheetHost.Buttons(more, ok)); return s;
        }, 540);
        Speech.Engine.Stop(); BibleApp.Save();
        static string Region(string l) { try { return System.Globalization.CultureInfo.GetCultureInfo(l).EnglishName; } catch (System.Globalization.CultureNotFoundException) { return l; } }
    }

    async void ExportLibrary()
    {
        if (await Pick.Save(this, "Export highlights and notes", $"Arctolite Bible {DateTime.Now:yyyy-MM-dd}.json", "json") is not { } p) return;
        try { await File.WriteAllBytesAsync(p, BibleApp.ExportLibrary()); Toast($"Exported {L.Highlights.Count} highlights, {L.Notes.Count} notes and {L.Bookmarks.Count} bookmarks"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Toast("Couldn't save: " + ex.Message); }
    }

    async void ImportLibrary(string? path)
    {
        path ??= (await Pick.Files(this, "Import highlights and notes", "Arctolite Bible export", false, "json")).FirstOrDefault(); if (path is null) return;
        try { var (h, n, m, p) = BibleApp.ImportLibrary(await File.ReadAllBytesAsync(path)); Toast(h + n + m + p == 0 ? "Everything in that file is here already" : $"Added {h} highlights, {n} notes and {m} bookmarks" + (p > 0 ? $", and progress in {p} plan{(p == 1 ? "" : "s")}" : "")); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { Toast("Couldn't import: " + ex.Message); }
    }

    async void ExportNotes()
    {
        if (await Pick.Save(this, "Export notes", $"Bible notes {DateTime.Now:yyyy-MM-dd}.md", "md", "txt") is not { } p) return;
        try
        {
            await File.WriteAllTextAsync(p, L.NotesMarkdown());
            Toast("Notes exported");
        }
        catch (Exception ex) { Toast("Couldn't save: " + ex.Message); }
    }

    // ───────── shared bits ─────────

    static T Frozen<T>(T f) => f;

    /// <summary>How high a list in a sheet may be: <paramref name="most"/>, less in a small window so the sheet's buttons (<paramref name="rest"/> for all but the list) stay in it.</summary>
    double Room(double most, double rest) => Math.Clamp(Root.Bounds.Height - 48 - rest, 90, most);

    /// <summary>Lets something run on its own; if it fails, says so instead of nothing happening.</summary>
    async void Do(Task work) { try { await work; } catch (Exception ex) { Log.Error("Bible", ex); LastError = ex; Toast("Something went wrong: " + ex.Message); } }
    internal Exception? LastError { get; private set; }

    ScrollViewer Scroller(UIElement content, Thickness? pad = null)
    {
        var sv = Kit.Scroller(content);
        sv.Padding = pad ?? new Thickness(20, 4, 20, 24);
        return sv;
    }

    Border Section(string caption, UIElement content)
    {
        var s = new StackPanel();
        var head = Text(caption.ToUpper(CultureInfo.CurrentCulture), 12, sub: true, weight: FontWeights.SemiBold);
        head.Margin = new Thickness(0, 0, 0, 10);
        s.Children.Add(head);
        s.Children.Add(content);
        var card = Card(s, 20, new Thickness(18, 16, 18, 16));
        card.Margin = new Thickness(0, 0, 0, 14);
        return card;
    }

    GlassButton Pill(string glyph, string text, Action act, bool filled = false)
    {
        var p = Kit.Pill(P, glyph, text, AccentColor, act, filled);
        p.Margin = new Thickness(0, 0, 10, 10);
        return p;
    }

    /// <summary>A text button in the top bar ("John 3", "KJV").</summary>
    GlassButton BarButton(string text, string name, Action act)
    {
        var b = new GlassButton(null, text) { Height = 36, Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(12, 0) };
        b.SetForeground(P.Text);
        AutomationProperties.SetName(b, name);
        b.Click += act;
        return b;
    }

    FrameworkElement Empty(string glyph, string title, string hint, string? button = null, Action? act = null)
    {
        var s = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 480, Margin = new Thickness(24) };
        s.Children.Add(Ui.Icon(glyph, 54, Accent));
        var t = Text(title, 24, weight: FontWeights.Bold);
        t.HorizontalAlignment = HorizontalAlignment.Center;
        t.Margin = new Thickness(0, 16, 0, 6);
        s.Children.Add(t);
        var h = Text(hint, 15, sub: true, wrap: true);
        h.TextAlignment = TextAlignment.Center;
        s.Children.Add(h);
        if (button is not null && act is not null)
        {
            var b = Kit.Pill(P, G.Import, button, AccentColor, act, filled: true);
            b.HorizontalAlignment = HorizontalAlignment.Center;
            b.Margin = new Thickness(0, 20, 0, 0);
            s.Children.Add(b);
        }
        return s;
    }

    /// <summary>What to show when nothing is downloaded yet.</summary>
    FrameworkElement NeedTranslation() => BibleApp.Preparing is not null ? Empty(G.Book, "Getting the Bible ready…", "The World English Bible comes with the app. This happens once and takes a few seconds.") : Empty(G.Book, "Choose a Bible",
        "Download a translation to start reading: the King James Version, the World English Bible, the Berean Standard Bible and more, all free and public domain.",
        "Choose a Translation", () => Do(ManageTranslations(firstRun: true)));
}
