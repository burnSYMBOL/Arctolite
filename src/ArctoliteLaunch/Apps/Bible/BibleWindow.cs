using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Arctolite.Core.Apps.Bible;
using Arctolite.Services;
using Arctolite.UI.Apps.Calendar;
using Arctolite.UI.Apps.Music;
using Arctolite.Core.Speech;
using Arctolite.UI.Apps.AI;
using Arctolite.UI.Voices;

namespace Arctolite.UI.Apps.Bible;

/// <summary>
/// An Arctolite Bible window: Today (Verse of the Day, continue reading, plans), Read, Plans, Search and Notes tabs
/// at the bottom like the YouVersion app. Keyboard: 1–5 switch tabs; in Read, ← → change chapter, Ctrl+F searches,
/// Ctrl+G goes to a passage, Esc clears the selection.
/// </summary>
public sealed partial class BibleWindow : AppWindow
{
    static BibleSettings S => BibleApp.Settings;
    static BibleLibrary L => BibleApp.Library;
    static readonly string[] TabNames = { "Today", "Read", "Plans", "Search", "Notes" };
    // Home, book, calendar check, search, edit.
    static readonly string[] TabGlyphs = { "", "", "", "", "" };
    // The shared Arctolite accent (light blue by default, or the user's choice).
    internal static Color AccentColor => Theme.Accent;
    internal static SolidColorBrush Accent => Theme.AccentBrush;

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
        Activated += (_, _) => BibleApp.Reload();
        PreviewKeyDown += OnKey;
        SetupReader();
        ShowTab(Math.Clamp(tab, 0, TabNames.Length - 1));
    }

    public void SelectTab(int tab) => ShowTab(Math.Clamp(tab, 0, TabNames.Length - 1));

    /// <summary>Opens the reader at a passage (selecting its verses when it's not a whole chapter).</summary>
    public void GoTo(BibleReference r, bool keepPlan = false)
    {
        if (!keepPlan) _planContext = null;
        S.Book = r.Book;
        S.Chapter = r.Chapter;
        BibleApp.Save();
        _selected.Clear();
        if (!r.WholeChapter) for (int v = r.FirstVerse; v <= (r.EndChapter is null ? r.LastVerse : r.FirstVerse); v++) _selected.Add(v);
        _scrollTo = r.WholeChapter ? null : r.FirstVerse;
        ShowTab(1);
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        if (Sheets.IsOpen || Menu.IsOpen) return;
        bool typing = e.OriginalSource is TextBox;
        var mods = Keyboard.Modifiers;
        if (mods == ModifierKeys.Control && e.Key == Key.F) { ShowTab(3); e.Handled = true; return; }
        if (mods == ModifierKeys.Control && e.Key == Key.G) { _ = PickPassage(); e.Handled = true; return; }
        if (typing) return;
        if (mods == ModifierKeys.None && e.Key is >= Key.D1 and <= Key.D5) { ShowTab(e.Key - Key.D1); e.Handled = true; }
        else if (_tab == 1 && mods == ModifierKeys.None && e.Key is Key.Left or Key.Right) { MoveChapter(e.Key == Key.Right ? 1 : -1); e.Handled = true; }
        else if (_tab == 1 && e.Key == Key.Escape && _selected.Count > 0) { ClearSelection(); e.Handled = true; }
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
            b.Height = 64;
            b.Margin = new Thickness(4, 4, 4, 6);
            Grid.SetColumn(b, i);
            _tabBar.Children.Add(b);
            _tabs.Add(b);
        }
    }

    void ShowTab(int tab)
    {
        if (_tab == 1 && tab != 1) Speech.StopIf(this);
        _tab = tab;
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
        if (_tab == 1) RefreshMarks();
        else if (_tab != 3) ShowTab(_tab);
    }

    void ShowSettingsMenu()
    {
        var items = LookMenuItems(S.Look, l => { S.Look = l; BibleApp.Save(); SetLook(l); });
        items.Add(new MenuItemSpec("", "-", null));
        items.Add(new MenuItemSpec(G.Book, "Translations…", () => _ = ManageTranslations()));
        items.Add(new MenuItemSpec(G.FontSize, "Text and reading…", () => _ = ShowTextSettings()));
        items.Add(new MenuItemSpec("", "Reading voice…", () => _ = PickVoice()));
        items.Add(new MenuItemSpec(G.Save, "Export notes as Markdown…", ExportNotes));
        ShowMenu(items, Actions.Children.OfType<FrameworkElement>().LastOrDefault(), "Bible");
    }

    // ───────── translations ─────────

    FrameworkElement TranslationRow(BibleTranslation t, Action rebuild, Action picked)
    {
        var g = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var title = Ui.Text($"{t.Abbreviation} · {t.Name}", 17, Theme.Text, FontWeights.SemiBold, wrap: true);
        info.Children.Add(title);
        var sub = Ui.Text($"{t.LanguageName} · {t.About}", 13, Theme.SubText, wrap: true);
        info.Children.Add(sub);
        var status = Ui.Text("", 13, Theme.SubText, wrap: true);
        info.Children.Add(status);
        g.Children.Add(info);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        Grid.SetColumn(buttons, 1);
        g.Children.Add(buttons);
        bool installed = BibleApp.IsInstalled(t);
        if (installed)
        {
            bool current = BibleApp.Current?.Id == t.Id;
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
            var remove = new GlassButton(Glyph.Delete, null, danger: true) { Margin = new Thickness(6, 0, 0, 0), Width = 48 };
            AutomationProperties.SetName(remove, "Remove " + t.Abbreviation);
            remove.Click += async () =>
            {
                if (!await Sheets.Confirm("Remove " + t.Abbreviation + "?", t.Imported
                    ? "Its text is deleted from this PC (your highlights and notes stay). Import the EPUB again to get it back."
                    : "Its text is deleted from this PC (your highlights and notes stay). You can download it again any time.", "Remove", danger: true)) return;
                BibleApp.Remove(t);
                picked();
                rebuild();
            };
            buttons.Children.Add(remove);
        }
        else
        {
            var get = new GlassButton(G.Import, $"Download {t.Bytes / 1_000_000.0:0} MB") { Margin = new Thickness(6, 0, 0, 0) };
            buttons.Children.Add(get);
            async void Start()
            {
                get.IsEnabled = false;
                var progress = new Progress<double>(p => status.Text = p < 0.8 ? $"Downloading… {p / 0.8 * 100:0}%" : "Preparing the text and search index…");
                status.Text = "Downloading…";
                try
                {
                    await BibleApp.InstallAsync(t, progress);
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

    /// <summary>Text size, spacing, font, red letters, verse numbers and layout, applied as they change.</summary>
    async Task ShowTextSettings()
    {
        await Sheets.Show<bool>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("Text"));
            var size = new GlassSlider(14, 40, S.FontSize, 1);
            size.ValueChanged += v => { S.FontSize = v; ApplyText(); };
            s.Children.Add(TimeKit.Group(TimeKit.Row("Size", size)));
            var spacing = new ChoiceChips(new[] { "Compact", "Normal", "Airy" }, S.LineSpacing < 1.45 ? 0 : S.LineSpacing < 1.75 ? 1 : 2);
            spacing.SelectionChanged += i => { S.LineSpacing = i switch { 0 => 1.35, 1 => 1.6, _ => 1.9 }; ApplyText(); };
            s.Children.Add(TimeKit.Caption("Line spacing"));
            s.Children.Add(spacing);
            var font = new ChoiceChips(new[] { "Serif", "Sans serif" }, S.Serif ? 0 : 1);
            font.SelectionChanged += i => { S.Serif = i == 0; ApplyText(); };
            s.Children.Add(TimeKit.Caption("Font"));
            s.Children.Add(font);
            var columns = new ChoiceChips(new[] { "Auto", "1", "2", "3" }, Math.Clamp(S.Columns, 0, 3));
            columns.SelectionChanged += i => { S.Columns = i; ApplyText(); };
            s.Children.Add(TimeKit.Caption("Columns"));
            s.Children.Add(columns);
            var colNote = Ui.Text("Auto reads in two columns when the window is landscape and wide enough; side by side translations need more room. Read down a column, then the next, then scroll on.", 13, Theme.SubText, wrap: true);
            colNote.Margin = new Thickness(0, 4, 0, 0);
            s.Children.Add(colNote);
            ToggleSwitch Switch(bool on, Action<bool> set) { var t = new ToggleSwitch(on); t.Toggled += v => { set(v); ApplyText(); }; return t; }
            s.Children.Add(new Border { Height = 12 });
            s.Children.Add(TimeKit.Group(
                TimeKit.Row("Words of Jesus in red", Switch(S.RedLetters, v => S.RedLetters = v)),
                TimeKit.Row("Verse numbers", Switch(S.VerseNumbers, v => S.VerseNumbers = v)),
                TimeKit.Row("One verse per line", Switch(S.VersePerLine, v => S.VersePerLine = v)),
                TimeKit.Row("Keep reading aloud into the next chapter", Switch(S.KeepReading, v => S.KeepReading = v))));
            var note = Ui.Text("Red letters need a translation that marks them (KJV and WEB do).", 13, Theme.SubText, wrap: true);
            s.Children.Add(note);
            var ok = new GlassButton(null, "Done", accent: true);
            ok.Click += () => done(true);
            s.Children.Add(SheetHost.Buttons(ok));
            return TimeKit.Scroll(s, 640);
        }, 560);
        BibleApp.Save();
    }

    void ApplyText()
    {
        BibleApp.Save();
        if (_tab == 1) RenderChapter(keepScroll: true);
    }

    /// <summary>The shared voice chooser for the translation's language (natural voices to download, Windows voices, speed).</summary>
    internal async Task PickVoice()
    {
        var lang = BibleApp.Current?.Language ?? "en";
        Speech.StopIf(this);
        if (S.Voice.Length > 0)
        {
            // The old single Windows voice becomes the choice for its own language.
            var legacy = WindowsVoices.All.FirstOrDefault(v => v.Id == S.Voice);
            // (Not when a natural voice is downloaded for it: that one, shared by every app, is used instead.)
            if (legacy is not null && VoiceLibrary.SharedFor(legacy.Language) is null) S.Voices.TryAdd(VoiceLibrary.LanguageKey(legacy.Language), VoiceOption.WindowsId(S.Voice));
            S.Voice = "";
        }
        await VoicePicker.ShowAsync(Sheets, lang, S.Voices, S.VoiceRate, r => S.VoiceRate = r, BibleApp.Save, m => Toast(m));
        BibleApp.Save();
    }

    async void ExportNotes()
    {
        var dlg = new Arctolite.UI.ArctolitePicker.SaveFileDialog { FileName = $"Bible notes {DateTime.Now:yyyy-MM-dd}.md", Filter = "Markdown|*.md|Text|*.txt", DefaultExt = ".md" };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            await System.IO.File.WriteAllTextAsync(dlg.FileName, L.NotesMarkdown());
            Toast("Notes exported");
        }
        catch (Exception ex) { Toast("Couldn't save: " + ex.Message); }
    }

    // ───────── shared bits ─────────

    static T Frozen<T>(T f) where T : Freezable { f.Freeze(); return f; }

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

    Border Pill(string glyph, string text, Action act, bool filled = false)
    {
        var p = Kit.Pill(P, glyph, text, AccentColor, act, filled);
        p.Margin = new Thickness(0, 0, 10, 10);
        return p;
    }

    /// <summary>A text button in the top bar ("John 3", "KJV").</summary>
    GlassButton BarButton(string text, string name, Action act)
    {
        var b = new GlassButton(null, text) { Height = 44, MinHeight = 44, Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(14, 0, 14, 0) };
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
    FrameworkElement NeedTranslation() => Empty(G.Book, "Choose a Bible",
        "Download a translation to start reading: the King James Version, the World English Bible, the Berean Standard Bible and more, all free and public domain.",
        "Choose a Translation", () => _ = ManageTranslations(firstRun: true));
}
