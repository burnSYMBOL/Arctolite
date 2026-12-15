using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Arctolite.Core.Apps.Notes;
using Arctolite.Services;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;

namespace Arctolite.UI.Apps.Notes;

/// <summary>A command for the Command Palette (and the More menu).</summary>
sealed record NotesCommand(string Name, string? Keys, string Glyph, Action Run);

/// <summary>
/// An Arctolite Notes window: a Sublime Text-like editor with tabs, a side bar (quick notes and a folder), a minimap,
/// Goto Anything, the Command Palette, find/replace, multiple selections and a status bar. Unsaved and untitled text
/// survives closing the app (hot exit). Big touch targets, and touch works in the editor (scroll, tap, hold to
/// select, pinch to zoom).
/// </summary>
public sealed partial class NotesWindow : AppWindow
{
    static NotesSettings S => NotesApp.Settings;

    readonly List<NotesTab> _tabs = new();
    NotesTab? _active;
    readonly TextEditor _ed;
    readonly IndentGuides _guides = new();
    readonly BracketHighlighter _brackets;
    readonly SearchHighlighter _marks = new();
    readonly MultiCaret _multi;
    readonly SpellingUnderliner _spell = new();
    readonly Minimap _map;
    readonly FindBar _find;
    readonly QuickPanel _quick;
    readonly SideBar _side;
    readonly Border _sideSplitter;
    readonly Grid _layout = new();
    readonly Grid _main = new();
    readonly Grid _editorArea = new();
    readonly Border _editorFrame;
    readonly Border _tabBar;
    readonly StackPanel _tabStrip = new() { Orientation = Orientation.Horizontal };
    readonly ScrollViewer _tabScroll;
    readonly Border _status;
    readonly StackPanel _statusLeft = new() { Orientation = Orientation.Horizontal }, _statusRight = new() { Orientation = Orientation.Horizontal };
    readonly DispatcherTimer _sessionTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    // Autosave (3.13): checked a few times a second while there's typing to save (see AutoSaveDebounce: ~1 s after
    // typing stops, or every 10 s during a long stretch of typing).
    readonly DispatcherTimer _autoSaveTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    readonly AutoSaveDebounce _debounce = new();
    readonly HashSet<NotesTab> _bufferDirty = new();
    readonly Stack<string> _closed = new();
    EditorTheme _theme;
    bool _distraction;
    bool _sessionDirty;
    DateTime _chordK;
    List<string> _folderFiles = new();
    int _untitledCounter;
    (string title, bool dirty) _lastTabState;
    List<NotesCommand>? _commands;
    GlassButton _undo = null!, _redo = null!, _floatUndo = null!, _floatRedo = null!;
    Border _floatEdit = null!;
    ICSharpCode.AvalonEdit.Document.UndoStack? _watchedUndo;

    public NotesWindow() : base(NotesApp.Info, S.Look, 1180, 800)
    {
        // Locked notes are never handed to Ask AI / Send to (nor the quick-ask bar, which offers the last active context).
        RegisterContext(() => _active is null || _active.IsLocked ? null : new AppContextInfo { SelectedText = _ed.TextArea.Selection.IsEmpty ? _ed.Text : _ed.SelectedText, Description = _active?.Path is { } np ? "“" + System.IO.Path.GetFileNameWithoutExtension(np) + "”" : "this note" }); // Ask AI / Send to
        _theme = EditorTheme.For(S.Look, P.IsLight);
        MinWidth = 420;
        ScrollBars.Apply(this);
        TitleText.FontSize = 17;
        TitleText.FontFamily = Theme.UiFont;
        TitleText.FontWeight = FontWeights.SemiBold;
        TopBar.Padding = new Thickness(10, 6, 10, 4);

        // ── editor ──
        _ed = new TextEditor
        {
            FontFamily = new FontFamily(S.FontFamily), FontSize = S.FontSize, ShowLineNumbers = S.LineNumbers, WordWrap = S.WordWrap,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(4, 0, 0, 0),
        };
        var o = _ed.Options;
        o.EnableHyperlinks = false;
        o.EnableEmailHyperlinks = false;
        o.EnableRectangularSelection = true;
        o.EnableTextDragDrop = true;
        o.CutCopyWholeLine = true;
        o.AllowScrollBelowDocument = true;
        o.HighlightCurrentLine = S.HighlightLine;
        o.ConvertTabsToSpaces = S.UseSpaces;
        o.IndentationSize = S.TabSize;
        o.ShowSpaces = o.ShowTabs = S.ShowWhitespace;
        o.InheritWordWrapIndentation = true;
        _ed.TextArea.IndentationStrategy = new SmartIndent(() => IndentUnit);
        _ed.TextArea.SelectionCornerRadius = 2;
        _ed.TextArea.SelectionBorder = null;
        _brackets = new BracketHighlighter(_ed.TextArea);
        _multi = new MultiCaret(_ed.TextArea) { IndentUnit = () => IndentUnit };
        var tv = _ed.TextArea.TextView;
        tv.BackgroundRenderers.Add(_guides);
        tv.BackgroundRenderers.Add(_marks);
        tv.BackgroundRenderers.Add(_brackets);
        tv.BackgroundRenderers.Add(_multi);
        tv.BackgroundRenderers.Add(_spell);
        _spell.Enabled = S.SpellCheck;
        WindowsSpelling.LanguageChanged += RedrawSpelling;
        Closed += (_, _) => WindowsSpelling.LanguageChanged -= RedrawSpelling;
        _guides.Enabled = S.IndentGuides;
        _guides.TabSize = S.TabSize;
        _ed.TextArea.TextEntering += OnTextEntering;
        _ed.TextArea.TextEntered += OnTextEntered;
        _ed.TextArea.Caret.PositionChanged += (_, _) => UpdateStatus();
        _ed.TextArea.SelectionChanged += (_, _) => UpdateStatus();
        _multi.Changed += UpdateStatus;
        _ed.TextChanged += (_, _) => OnTextChanged();
        _ed.PreviewMouseWheel += (_, e) =>
        {
            if (Keyboard.Modifiers != ModifierKeys.Control) return;
            e.Handled = true;
            Zoom(e.Delta > 0 ? 1 : -1);
        };
        Stylus.SetIsPressAndHoldEnabled(_ed, false);
        // A tap on an underlined word offers the spelling suggestions (like a phone).
        new EditorTouch(_ed, f => SetFontSize(S.FontSize * f)).Tapped = off => { if (_spell.ErrorAt(Doc, off) is { } err) ShowSpellingMenu(err.Start, err.Length); };

        _map = new Minimap(_ed) { Visibility = S.Minimap ? Visibility.Visible : Visibility.Collapsed };
        _find = new FindBar(this, _ed, _marks, _multi);
        _find.Message += m => Toast(m);
        _quick = new QuickPanel(P);

        // Editor + minimap.
        _editorArea.ColumnDefinitions.Add(new ColumnDefinition());
        _editorArea.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _editorArea.Children.Add(_ed);
        Grid.SetColumn(_map, 1);
        _editorArea.Children.Add(_map);
        _editorFrame = new Border { Child = _editorArea };

        // Tabs.
        _tabScroll = new ScrollViewer
        {
            Content = _tabStrip, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            PanningMode = PanningMode.HorizontalOnly,
        };
        _tabScroll.PreviewMouseWheel += (_, e) => { e.Handled = true; _tabScroll.ScrollToHorizontalOffset(_tabScroll.HorizontalOffset - e.Delta); };
        HorizontalScroll.Enable(_tabScroll); // touch, touchpad swipes (also hooks the editor's sideways scrolling)
        var newTab = IconButton(Glyph.Add, "New tab (Ctrl+N)", () => NewTab(), 40);
        newTab.Margin = new Thickness(4, 0, 6, 0);
        var tabRow = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(newTab, Dock.Right);
        tabRow.Children.Add(newTab);
        tabRow.Children.Add(_tabScroll);
        _tabBar = new Border { Child = tabRow, Padding = new Thickness(6, 2, 0, 0), MinHeight = 46 };

        // Status bar.
        var statusDock = new DockPanel { LastChildFill = false };
        DockPanel.SetDock(_statusRight, Dock.Right);
        statusDock.Children.Add(_statusLeft);
        statusDock.Children.Add(_statusRight);
        _status = new Border { Child = statusDock, MinHeight = 36, Padding = new Thickness(8, 0, 8, 0) };

        _main.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _main.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _main.RowDefinitions.Add(new RowDefinition());
        _main.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _main.Children.Add(_tabBar);
        Grid.SetRow(_find, 1);
        _main.Children.Add(_find);
        Grid.SetRow(_editorFrame, 2);
        _main.Children.Add(_editorFrame);
        Grid.SetRow(_status, 3);
        _main.Children.Add(_status);

        // Side bar with a draggable edge.
        _side = new SideBar(this)
        {
            OpenFile = p => OpenPath(p),
            NewNote = NewNote,
            OpenFolderRequested = () => OpenFolderDialog(),
            CloseFolderRequested = () => SetFolder(null),
            ShowMenu = (title, items, anchor) => ShowMenu(items, anchor, title),
            DeleteNote = DeleteNote,
            Prompt = (t, l, i) => Sheets.Prompt(t, l, i, "OK"),
            Confirm = (t, m) => Sheets.Confirm(t, m, "Delete", danger: true),
            Toast = m => Toast(m),
            Renamed = OnRenamed,
        };
        _sideSplitter = new Border { Width = 8, Background = Brushes.Transparent, Cursor = Cursors.SizeWE, Margin = new Thickness(-4, 0, -4, 0) };
        Panel.SetZIndex(_sideSplitter, 5);
        WireSplitter();
        _layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(S.SideBarWidth) });
        _layout.ColumnDefinitions.Add(new ColumnDefinition());
        _layout.Children.Add(_side);
        Grid.SetColumn(_sideSplitter, 0);
        _sideSplitter.HorizontalAlignment = HorizontalAlignment.Right;
        _layout.Children.Add(_sideSplitter);
        Grid.SetColumn(_main, 1);
        _layout.Children.Add(_main);
        Body.Children.Add(_layout);
        Body.Children.Add(_quick);

        // Top bar.
        Leading.Children.Add(IconButton("", "Side bar (Ctrl+K, Ctrl+B)", ToggleSideBar, 42));
        BuildUndoButtons(); // before ApplyLook / distraction-free, which recolour and show the floating pair
        AddAction(Glyph.Search, "Goto Anything (Ctrl+P)", GotoAnything);
        AddAction("", "Command Palette (Ctrl+Shift+P)", CommandPalette);
        var more = AddAction(Glyph.More, "More", () => { });
        more.Click += () => ShowMenu(MoreMenu(), more);

        AllowDrop = true;
        PreviewDragOver += (_, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop)) { e.Effects = DragDropEffects.Copy; e.Handled = true; } };
        PreviewDrop += (_, e) =>
        {
            if (e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
            e.Handled = true;
            foreach (var f in files) OpenPath(f);
        };

        AddHandler(PreviewKeyDownEvent, new KeyEventHandler(OnKey), true);
        LookChanged += ApplyLook;
        _sessionTimer.Tick += (_, _) => { if (_sessionDirty) NotesApp.SaveSession(); };
        _sessionTimer.Start();
        _autoSaveTimer.Tick += (_, _) =>
        {
            if (!_debounce.IsDue(DateTime.UtcNow)) return;
            _autoSaveTimer.Stop();
            AutoSave(nameUntitled: false); // (untitled notes are named when you leave them, once the first line is written)
        };
        Activated += (_, _) => { NotesApp.LastActive = this; CheckDiskChanges(); };
        Deactivated += (_, _) => { AutoSave(nameUntitled: true); if (_sessionDirty) NotesApp.SaveSession(); };
        Closing += OnClosing;
        Loaded += (_, _) => { ApplyLook(); ApplySideBar(); _ed.TextArea.Focus(); };
        // Right-click on selected text: Arctolite AI (ask, improve writing, translate).
        // Right-click on an underlined word: spelling suggestions.
        _ed.TextArea.MouseRightButtonUp += (_, e) =>
        {
            if (_spell.Enabled && _ed.GetPositionFromPoint(e.GetPosition(_ed)) is { } pos && _spell.ErrorAt(Doc, Doc.GetOffset(pos.Location)) is { } err)
            {
                e.Handled = true;
                ShowSpellingMenu(err.Start, err.Length);
                return;
            }
            if (_ed.TextArea.Selection.IsEmpty || !Arctolite.UI.Apps.AI.Suite.SuiteLink.Available) return;
            e.Handled = true;
            ShowMenu(SelectionMenu(), _ed);
        };
        ApplyLook();
    }

    // ───────── look ─────────

    static SolidColorBrush B(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    void ApplyLook()
    {
        _theme = EditorTheme.For(P.Look, P.IsLight);
        var t = _theme;
        _ed.Background = B(t.Background);
        _ed.Foreground = B(t.Foreground);
        _ed.LineNumbersForeground = B(t.LineNumbers);
        _ed.TextArea.SelectionBrush = B(t.Selection);
        _ed.TextArea.SelectionForeground = null;
        _ed.TextArea.Caret.CaretBrush = B(t.Caret);
        _ed.TextArea.TextView.CurrentLineBackground = B(t.LineHighlight);
        _ed.TextArea.TextView.CurrentLineBorder = new Pen(B(t.LineHighlight), 1);
        _ed.TextArea.TextView.NonPrintableCharacterBrush = B(t.Guide);
        _guides.Pen = new Pen(B(t.Guide), 1);
        _brackets.Pen = new Pen(B(t.Bracket), 1);
        _marks.Fill = B(t.FindMatch);
        _multi.SelectionFill = B(t.Selection);
        _multi.CaretBrush = B(t.Caret);
        _editorFrame.Background = B(t.Background);
        _map.SetTheme(t);
        _tabBar.Background = P.Pane;
        _status.Background = P.Card;
        _status.BorderBrush = P.Line;
        _status.BorderThickness = new Thickness(0, 1, 0, 0);
        _find.Recolor(P);
        _quick.Recolor(P);
        _side.Recolor();
        foreach (var b in Actions.Children.OfType<GlassButton>().Concat(Leading.Children.OfType<GlassButton>())) b.SetForeground(P.Text);
        _floatEdit.Background = P.Card;
        _floatEdit.BorderBrush = P.Line;
        _floatUndo.SetForeground(P.Text);
        _floatRedo.SetForeground(P.Text);
        if (_active is not null) _ed.SyntaxHighlighting = NotesSyntax.Definition(_active.Language, t);
        _ed.TextArea.TextView.Redraw();
        RebuildTabs();
        UpdateStatus();
    }

    /// <summary>Applies changed settings (from this or another window).</summary>
    public void ApplySettings()
    {
        _ed.FontFamily = new FontFamily(S.FontFamily);
        _ed.FontSize = S.FontSize;
        _ed.ShowLineNumbers = S.LineNumbers;
        _ed.WordWrap = S.WordWrap;
        _ed.Options.HighlightCurrentLine = S.HighlightLine;
        _ed.Options.ConvertTabsToSpaces = S.UseSpaces;
        _ed.Options.IndentationSize = S.TabSize;
        _ed.Options.ShowSpaces = _ed.Options.ShowTabs = S.ShowWhitespace;
        _guides.Enabled = S.IndentGuides;
        _guides.TabSize = S.TabSize;
        _spell.Enabled = S.SpellCheck;
        _map.Visibility = S.Minimap && !_distraction ? Visibility.Visible : Visibility.Collapsed;
        // (AppPalette turns an unknown saved look into Auto: compare with that, or this would call itself forever.)
        if (P.Chosen != Looks.Normalize(S.Look)) SetLook(S.Look);
        _ed.TextArea.TextView.Redraw();
        UpdateStatus();
    }

    static void SettingsChanged()
    {
        AppHost.Save(NotesApp.Info, S);
        foreach (var w in NotesApp.Windows.ToList()) w.ApplySettings();
    }

    string IndentUnit => S.UseSpaces ? new string(' ', S.TabSize) : "\t";

    // ───────── tabs ─────────

    public IReadOnlyList<NotesTab> Tabs => _tabs;
    public NotesTab? ActiveTab => _active;

    /// <summary>Adds a tab (after the current one) and shows it.</summary>
    public void AddTab(NotesTab tab, bool activate = true)
    {
        int at = _active is null ? _tabs.Count : _tabs.IndexOf(_active) + 1;
        _tabs.Insert(Math.Clamp(at, 0, _tabs.Count), tab);
        tab.DirtyChanged += () => { if (tab == _active) UpdateTitle(); RebuildTabs(); };
        if (tab.Path is null && tab.UntitledName is null) tab.UntitledName = NextUntitled();
        if (activate) Activate(tab);
        else RebuildTabs();
        _sessionDirty = true;
    }

    string NextUntitled()
    {
        _untitledCounter++;
        return _untitledCounter == 1 ? "untitled" : $"untitled {_untitledCounter}";
    }

    public NotesTab NewTab(string text = "")
    {
        var t = new NotesTab(text) { Eol = LineEnding.CrLf };
        AddTab(t);
        _ed.TextArea.Focus();
        return t;
    }

    public void Activate(NotesTab tab)
    {
        if (_active == tab && _ed.Document == tab.Document) { RebuildTabs(); return; }
        Remember();
        // Leaving a tab saves it (autosave), untitled notes included.
        if (_active is { IsDirty: true } leaving && _tabs.Contains(leaving)) AutoSaveTab(leaving, nameUntitled: true);
        _active = tab;
        _multi.Clear();
        _ed.Document = tab.Document;
        _ed.SyntaxHighlighting = NotesSyntax.Definition(tab.Language, _theme);
        _ed.CaretOffset = Math.Clamp(tab.CaretOffset, 0, tab.Document.TextLength);
        var y = tab.ScrollY;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { if (_active == tab) _ed.ScrollToVerticalOffset(y); });
        _side.ActivePath = tab.Path;
        _side.Rebuild();
        _lastTabState = (tab.Title, tab.IsDirty);
        RebuildTabs();
        UpdateTitle();
        UpdateStatus();
        _map.Schedule();
        _sessionDirty = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            int i = _tabs.IndexOf(tab);
            if (i >= 0 && i < _tabStrip.Children.Count) ((FrameworkElement)_tabStrip.Children[i]).BringIntoView();
        });
    }

    /// <summary>Stores the caret and scroll position of the shown tab.</summary>
    void Remember()
    {
        if (_active is null || _ed.Document != _active.Document) return;
        _active.CaretOffset = _ed.CaretOffset;
        _active.ScrollY = _ed.VerticalOffset;
    }

    void RebuildTabs()
    {
        _tabStrip.Children.Clear();
        for (int i = 0; i < _tabs.Count; i++) _tabStrip.Children.Add(TabView(_tabs[i]));
    }

    FrameworkElement TabView(NotesTab tab)
    {
        bool active = tab == _active;
        var title = Ui.Text(tab.Title, 14, active ? P.Text : P.SubText, active ? FontWeights.SemiBold : FontWeights.Normal);
        title.MaxWidth = 220;
        title.Margin = new Thickness(14, 0, 2, 0);
        if (tab.IsQuickNote) title.Margin = new Thickness(10, 0, 2, 0);
        // The close button shows a dot while there are unsaved changes (an × when the pointer is over it).
        bool dirty = tab.IsDirty && !tab.IsQuickNote;
        var mark = Ui.Icon(Glyph.Close, 11, P.SubText);
        if (dirty) { mark.Text = "●"; mark.FontFamily = Theme.UiFont; mark.FontSize = 13; }
        var close = new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(17), Child = mark, Background = Brushes.Transparent, Cursor = Cursors.Hand, Margin = new Thickness(0, 0, 4, 0) };
        close.Opacity = dirty || active ? 1 : 0.55;
        AutomationProperties.SetName(close, "Close " + tab.Title);
        close.MouseEnter += (_, e) => { if (Ui.FromTouch(e)) return; close.Background = P.CardHover; if (dirty) { mark.Text = Glyph.Close; mark.FontFamily = Theme.IconFont; mark.FontSize = 11; } };
        close.MouseLeave += (_, _) => { close.Background = Brushes.Transparent; if (dirty) { mark.Text = "●"; mark.FontFamily = Theme.UiFont; mark.FontSize = 13; } };
        close.MouseLeftButtonDown += (_, e) => e.Handled = true;
        close.MouseLeftButtonUp += (_, e) => { e.Handled = true; _ = CloseTab(tab); };
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (tab.IsQuickNote) { var icon = Ui.Icon("", 12, P.SubText); icon.Margin = new Thickness(12, 0, -6, 0); row.Children.Add(icon); }
        row.Children.Add(title);
        row.Children.Add(close);
        var border = new Border
        {
            Child = row, Height = 42, Margin = new Thickness(0, 0, 2, 0), CornerRadius = new CornerRadius(10, 10, 0, 0),
            Background = active ? B(_theme.Background) : Brushes.Transparent, Cursor = Cursors.Hand,
            ToolTip = tab.Path ?? (tab.IsDirty ? "Not saved yet" : null),
        };
        AutomationProperties.SetName(border, tab.Title + (dirty ? ", unsaved" : ""));
        AutomationProperties.SetItemStatus(border, active ? "Selected" : "");
        border.MouseEnter += (_, e) => { if (!active && !Ui.FromTouch(e)) border.Background = P.CardHover; };
        border.MouseLeave += (_, _) => { if (!active) border.Background = Brushes.Transparent; };
        border.MouseDown += (_, e) => { if (e.ChangedButton == MouseButton.Middle) { e.Handled = true; _ = CloseTab(tab); } };
        WireTabDrag(border, tab);
        NotesUi.OnHold(border, () => ShowMenu(TabMenu(tab), border, tab.Title));
        return border;
    }

    /// <summary>Click a tab to show it; drag it sideways (mouse or pen) to reorder.</summary>
    void WireTabDrag(Border border, NotesTab tab)
    {
        Point start = default;
        bool down = false, dragging = false;
        border.MouseLeftButtonDown += (_, e) =>
        {
            if (Ui.FromTouch(e)) return;
            down = true; dragging = false;
            start = e.GetPosition(_tabStrip);
            border.CaptureMouse();
            e.Handled = true;
        };
        border.MouseMove += (_, e) =>
        {
            if (!down || !border.IsMouseCaptured) return;
            var p = e.GetPosition(_tabStrip);
            if (!dragging && Math.Abs(p.X - start.X) < 12) return;
            dragging = true;
            // Find the slot under the pointer and move the tab there.
            int from = _tabs.IndexOf(tab), to = from;
            double x = 0;
            for (int i = 0; i < _tabStrip.Children.Count; i++)
            {
                var c = (FrameworkElement)_tabStrip.Children[i];
                double w = c.ActualWidth + 2;
                if (p.X < x + w / 2) { to = i; break; }
                x += w;
                to = i;
            }
            if (to != from && to >= 0 && to < _tabs.Count)
            {
                _tabs.RemoveAt(from);
                _tabs.Insert(to, tab);
                var view = _tabStrip.Children[from];
                _tabStrip.Children.RemoveAt(from);
                _tabStrip.Children.Insert(to, view);
                _sessionDirty = true;
            }
        };
        border.MouseLeftButtonUp += (_, e) =>
        {
            if (!down) { if (Ui.FromTouch(e)) { e.Handled = true; Activate(tab); } return; }
            down = false;
            border.ReleaseMouseCapture();
            e.Handled = true;
            if (!dragging) Activate(tab);
            else RebuildTabs();
            _ed.TextArea.Focus();
        };
    }

    IReadOnlyList<MenuItemSpec> TabMenu(NotesTab tab)
    {
        int i = _tabs.IndexOf(tab);
        return new MenuItemSpec[]
        {
            new(Glyph.Close, "Close", () => _ = CloseTab(tab), Hint: "Ctrl+W"),
            new(Glyph.Close, "Close other tabs", () => _ = CloseMany(_tabs.Where(t => t != tab).ToList()), _tabs.Count > 1),
            new(Glyph.Close, "Close tabs to the right", () => _ = CloseMany(_tabs.Skip(i + 1).ToList()), i < _tabs.Count - 1),
            new(Glyph.Check, "Close saved tabs", () => _ = CloseMany(_tabs.Where(t => !t.IsDirty).ToList())),
            new(Glyph.ChevronLeft, "Move left", () => MoveTab(tab, -1), i > 0),
            new(Glyph.ChevronRight, "Move right", () => MoveTab(tab, +1), i < _tabs.Count - 1),
            new(Glyph.Copy, "Copy file path", () => { try { Clipboard.SetText(tab.Path!); } catch { } }, tab.Path is not null),
            new(Glyph.FolderOpen, "Show in File Explorer", () => Reveal(tab.Path!), tab.Path is not null),
            new(Glyph.NewWindow, "Move to a new window", () => MoveToNewWindow(tab)),
        };
    }

    void MoveTab(NotesTab tab, int dir)
    {
        int i = _tabs.IndexOf(tab), j = i + dir;
        if (i < 0 || j < 0 || j >= _tabs.Count) return;
        _tabs.RemoveAt(i);
        _tabs.Insert(j, tab);
        RebuildTabs();
        _sessionDirty = true;
    }

    void MoveToNewWindow(NotesTab tab)
    {
        if (_tabs.Count == 1 && !tab.IsDirty && tab.Path is null) return;
        Remember();
        DetachTab(tab);
        var w = NotesApp.NewWindow(empty: true);
        w.AddTab(tab);
        w.RemoveEmptyUntitled(tab);
    }

    /// <summary>Removes a tab from this window without asking (it's moving elsewhere).</summary>
    void DetachTab(NotesTab tab)
    {
        int i = _tabs.IndexOf(tab);
        if (i < 0) return;
        _tabs.RemoveAt(i);
        _bufferDirty.Remove(tab);
        if (_active == tab)
        {
            _active = null;
            if (_tabs.Count == 0) NewTab();
            else Activate(_tabs[Math.Min(i, _tabs.Count - 1)]);
        }
        else RebuildTabs();
        _sessionDirty = true;
    }

    /// <summary>Drops the empty untitled tab a fresh window starts with once a real tab has arrived.</summary>
    internal void RemoveEmptyUntitled(NotesTab keep)
    {
        foreach (var t in _tabs.Where(t => t != keep && t.Path is null && t.Document.TextLength == 0).ToList()) _tabs.Remove(t);
        if (!_tabs.Contains(_active!)) { _active = null; Activate(keep); }
        RebuildTabs();
    }

    void NextTab(int dir)
    {
        if (_tabs.Count < 2 || _active is null) return;
        int i = (_tabs.IndexOf(_active) + dir + _tabs.Count) % _tabs.Count;
        Activate(_tabs[i]);
    }

    async Task<bool> CloseTab(NotesTab tab)
    {
        bool autoSaved = tab.IsDirty && AutoSaveTab(tab, nameUntitled: true);
        if (NoteAutoSave.AskOnClose(tab.IsDirty, tab.Path is null && tab.Document.TextLength == 0, autoSaved))
        {
            if (_active != tab) Activate(tab);
            int pick = await Sheets.Pick($"Save changes to {tab.Title}?", new[] { (Glyph.Document, "Save"), (Glyph.Delete, "Don't save") },
                "Your changes will be lost if you don't save them.");
            if (pick < 0) return false;
            if (pick == 0 && !await Save(tab)) return false;
        }
        int i = _tabs.IndexOf(tab);
        if (i < 0) return true;
        if (tab.Path is not null) { _closed.Push(tab.Path); }
        _tabs.RemoveAt(i);
        _bufferDirty.Remove(tab);
        NotesApp.DeleteBuffer(tab);
        if (tab.IsLocked) ForgetKeyIfNoneOpen();
        if (_active == tab)
        {
            _active = null;
            if (_tabs.Count == 0) NewTab();
            else Activate(_tabs[Math.Min(i, _tabs.Count - 1)]);
        }
        else RebuildTabs();
        _sessionDirty = true;
        return true;
    }

    async Task CloseMany(List<NotesTab> tabs)
    {
        foreach (var t in tabs) if (!await CloseTab(t)) break;
    }

    void ReopenClosed()
    {
        while (_closed.Count > 0)
        {
            var p = _closed.Pop();
            if (File.Exists(p)) { OpenPath(p); return; }
        }
        Toast("No closed tabs to reopen");
    }

    // ───────── files ─────────

    /// <summary>Redraws the side bar's list of quick notes (a note was added from elsewhere, e.g. Arctolite AI).</summary>
    internal void RefreshNotesList() => _side.Rebuild();

    NotesTab? FindTab(string path) => _tabs.FirstOrDefault(t => t.Path is not null && string.Equals(t.Path, path, StringComparison.OrdinalIgnoreCase));

    /// <summary>Opens a file in a tab (or shows it if it's already open, in any window); a folder becomes the side bar's folder.</summary>
    public void OpenPath(string path, int line = 0, int column = 1)
    {
        try { path = Path.GetFullPath(path); } catch { }
        if (Directory.Exists(path)) { SetFolder(path); return; }
        foreach (var w in NotesApp.Windows)
            if (w.FindTab(path) is { } open)
            {
                w.Activate(open);
                if (w != this) w.Activate();
                if (line > 0) w.GoToLine(line, column);
                return;
            }
        if (!File.Exists(path)) { Toast($"Couldn't find {Path.GetFileName(path)}"); return; }
        if (NotesLock.IsLockedFile(path)) { _ = OpenLocked(path); return; }
        var tab = NotesTab.Load(path, out var error);
        if (tab is null) { Toast($"Couldn't open {Path.GetFileName(path)}: {error}"); return; }
        // An empty untitled tab is replaced, like in Sublime.
        var replace = _active is { Path: null } a && a.Document.TextLength == 0 && !a.IsDirty ? a : null;
        AddTab(tab);
        if (replace is not null) { _tabs.Remove(replace); RebuildTabs(); }
        if (!tab.IsQuickNote) { S.AddRecent(path); AppHost.Save(NotesApp.Info, S); }
        if (line > 0) GoToLine(line, column);
        _ed.TextArea.Focus();
    }

    void OpenFileDialog()
    {
        var d = new Arctolite.UI.ArctolitePicker.OpenFileDialog { Multiselect = true, Title = "Open", Filter = "All files|*.*|Text files|*.txt;*.md;*.log|Code|*.cs;*.js;*.ts;*.py;*.json;*.xml;*.html;*.css;*.cpp;*.h;*.java;*.go;*.rs" };
        if (_active?.Path is { } p) try { d.InitialDirectory = Path.GetDirectoryName(p); } catch { }
        if (d.ShowDialog(this) != true) return;
        foreach (var f in d.FileNames) OpenPath(f);
    }

    void OpenFolderDialog()
    {
        var d = new Arctolite.UI.ArctolitePicker.OpenFolderDialog { Title = "Open folder" };
        if (d.ShowDialog(this) == true) SetFolder(d.FolderName);
    }

    public string? Folder => _side.Folder;

    /// <summary>Shows a folder in the side bar (and indexes its files for Goto Anything).</summary>
    public void SetFolder(string? path)
    {
        _side.SetFolder(path);
        _folderFiles = new List<string>();
        if (path is not null)
        {
            if (!S.SideBar) { S.SideBar = true; AppHost.Save(NotesApp.Info, S); ApplySideBar(); }
            var root = path;
            Task.Run(() => IndexFolder(root)).ContinueWith(t =>
            {
                if (t.IsCompletedSuccessfully && _side.Folder == root) _folderFiles = t.Result;
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }
        _sessionDirty = true;
    }

    static readonly HashSet<string> SkipDirs = new(StringComparer.OrdinalIgnoreCase) { ".git", ".hg", ".svn", "node_modules", "bin", "obj", ".vs", ".idea", "__pycache__", "dist", "build", "packages" };

    static List<string> IndexFolder(string root)
    {
        var list = new List<string>();
        var stack = new Stack<string>();
        stack.Push(root);
        while (stack.Count > 0 && list.Count < 20000)
        {
            var dir = stack.Pop();
            try
            {
                foreach (var f in Directory.EnumerateFiles(dir)) { list.Add(f); if (list.Count >= 20000) break; }
                foreach (var d in Directory.EnumerateDirectories(dir))
                    if (!SkipDirs.Contains(Path.GetFileName(d)) && !new DirectoryInfo(d).Attributes.HasFlag(FileAttributes.Hidden)) stack.Push(d);
            }
            catch { }
        }
        return list;
    }

    void OnRenamed(string from, string to)
    {
        _ = Task.Run(() => { lock (HistoryGate) History.Move(from, to); });
        foreach (var t in _tabs.ToList())
        {
            if (t.Path is null) continue;
            if (string.Equals(t.Path, from, StringComparison.OrdinalIgnoreCase)) t.SetPath(to);
            else if (t.Path.StartsWith(from + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) t.SetPath(to + t.Path[from.Length..]);
        }
        RebuildTabs();
        UpdateTitle();
        if (Folder is { } f) SetFolder(f);
    }

    /// <summary>Saves a tab (asking for a name when it has none, or always with <paramref name="saveAs"/>).</summary>
    async Task<bool> Save(NotesTab tab, bool saveAs = false)
    {
        await Task.Yield();
        var path = tab.Path;
        if (tab.IsLocked && saveAs) { Toast("A locked note stays in the Notes list. To make a copy anyone can read, use More › Export."); return false; }
        if (path is null || saveAs)
        {
            var d = new Arctolite.UI.ArctolitePicker.SaveFileDialog
            {
                Title = saveAs ? "Save as" : "Save", FileName = tab.Path is null ? SuggestName(tab) : Path.GetFileName(tab.Path),
                Filter = "All files|*.*|Text|*.txt|Markdown|*.md", AddExtension = false, OverwritePrompt = true,
            };
            if (tab.Path is not null) try { d.InitialDirectory = Path.GetDirectoryName(tab.Path); } catch { }
            else if (Folder is { } f) d.InitialDirectory = f;
            bool? ok;
            _inSaveDialog = true; // the picker takes focus: autosave mustn't make a note of this tab meanwhile
            try { ok = d.ShowDialog(this); }
            finally { _inSaveDialog = false; }
            if (ok != true) return false;
            path = d.FileName;
        }
        SeedHistory(tab, path);
        if (!tab.Save(path, out var error)) { Toast("Couldn't save: " + error); return false; }
        RecordHistory(tab, manual: true);
        NotesApp.DeleteBuffer(tab);
        _bufferDirty.Remove(tab);
        if (!tab.IsQuickNote) S.AddRecent(path);
        AppHost.Save(NotesApp.Info, S);
        _ed.SyntaxHighlighting = tab == _active ? NotesSyntax.Definition(tab.Language, _theme) : _ed.SyntaxHighlighting;
        RebuildTabs();
        UpdateTitle();
        UpdateStatus();
        if (Folder is not null && path.StartsWith(Folder, StringComparison.OrdinalIgnoreCase)) _side.Refresh();
        _sessionDirty = true;
        return true;
    }

    static string SuggestName(NotesTab tab)
    {
        var t = tab.Title;
        foreach (var c in Path.GetInvalidFileNameChars()) t = t.Replace(c, ' ');
        t = t.Trim().TrimEnd('…').Trim();
        if (t.Length == 0 || t.StartsWith("untitled")) t = "untitled";
        return t.Length > 40 ? t[..40] : t;
    }

    /// <summary>Saves a tab that has a file without asking (autosave, quick notes). Locked notes are written encrypted.</summary>
    bool SaveQuiet(NotesTab tab)
    {
        if (tab.Path is null) return false;
        if (!tab.IsDirty) return true;
        if (tab.ChangedOnDisk || ChangedElsewhere(tab))
        {
            // Changed by something else since we loaded or saved it: don't overwrite it silently. The tab stays
            // unsaved (hot exit keeps the text; closing it asks).
            if (!tab.ChangedOnDisk) { tab.ChangedOnDisk = true; Toast($"{tab.Title} changed on disk — not saved automatically", "Reload", () => Reload(tab)); }
            return false;
        }
        SeedHistory(tab, tab.Path);
        if (tab.Save(tab.Path, out var error))
        {
            RecordHistory(tab, manual: false); // (versions are throttled by NoteHistory)
            NotesApp.DeleteBuffer(tab);
            _bufferDirty.Remove(tab);
            RebuildTabs();
            UpdateTitle();
            if (tab.IsQuickNote) _side.Rebuild();
            return true;
        }
        Log.Warn("Notes autosave: " + error);
        return false;
    }

    /// <summary>The tab's file was written by something else since the tab loaded or saved it.</summary>
    static bool ChangedElsewhere(NotesTab tab)
    {
        if (tab.Path is null || tab.Stamp == 0) return false;
        try { return File.Exists(tab.Path) && File.GetLastWriteTimeUtc(tab.Path).Ticks != tab.Stamp; }
        catch { return false; }
    }

    /// <summary>
    /// An untitled tab becomes a note: a file in the Notes folder named after its first line ("Shopping list.md"),
    /// so it's in the side bar and closing never asks to save it.
    /// </summary>
    bool SaveUntitledAsNote(NotesTab tab)
    {
        var text = tab.Document.Text;
        if (!NoteAutoSave.ShouldAutoName(tab.Path is not null, tab.IsLocked, text)) return false;
        var lang = tab.Language;
        string path;
        try
        {
            // Never another file: skip names on disk or open in any tab, then claim the name (CreateNew fails rather
            // than overwrite if something took it meanwhile).
            var open = NotesApp.Windows.SelectMany(w => w._tabs).Select(t => t.Path).Where(p => p is not null).ToHashSet(StringComparer.OrdinalIgnoreCase);
            path = NoteAutoSave.UniquePath(NotesStore.NotesDir, NoteAutoSave.BaseName(text, DateTime.Now), ".md", p => open.Contains(p) || File.Exists(p));
            using (new FileStream(path, FileMode.CreateNew, FileAccess.Write)) { }
        }
        catch (Exception ex) { Log.Warn("Notes autosave name: " + ex.Message); return false; }
        if (!tab.Save(path, out var error))
        {
            Log.Warn("Notes autosave (new note): " + error);
            try { if (tab.Path is null && new FileInfo(path).Length == 0) File.Delete(path); } catch { } // the empty claimed file
            return false;
        }
        if (lang.Name != NotesSyntax.PlainText) tab.Language = lang; // a language chosen for the untitled tab stays
        Log.Note("Notes: untitled tab saved as " + Path.GetFileName(path));
        RecordHistory(tab, manual: false);
        NotesApp.DeleteBuffer(tab);
        _bufferDirty.Remove(tab);
        if (tab == _active) { _ed.SyntaxHighlighting = NotesSyntax.Definition(tab.Language, _theme); _side.ActivePath = path; }
        _side.Rebuild();
        RebuildTabs();
        UpdateTitle();
        UpdateStatus();
        _sessionDirty = true;
        return true;
    }

    /// <summary>Whether a tab saves itself: quick notes always; other files and untitled notes with "Save automatically" (on by default).</summary>
    bool AutoSaves(NotesTab tab) => tab.IsQuickNote || S.AutoSave;

    /// <summary>Autosaves one tab now (true when it's saved, or had nothing to save).</summary>
    bool AutoSaveTab(NotesTab tab, bool nameUntitled)
    {
        if (!tab.IsDirty) return true;
        if (_inSaveDialog) return false;
        if (!AutoSaves(tab)) return false;
        if (tab.Path is not null) return SaveQuiet(tab);
        return nameUntitled && SaveUntitledAsNote(tab);
    }

    /// <summary>
    /// Saves every tab that saves itself. <paramref name="nameUntitled"/>: untitled tabs with text become notes too
    /// (on tab switch, leaving the window, closing, signing out — not mid-typing, so the name is the whole first line).
    /// </summary>
    bool _inSaveDialog;

    void AutoSave(bool nameUntitled)
    {
        if (_inSaveDialog) return;
        _debounce.Saved();
        foreach (var t in _tabs.ToList())
            if (t.IsDirty) AutoSaveTab(t, nameUntitled);
    }

    /// <summary>Notes is closing with the app (exit, signing out, shutting down): save everything that saves itself, now.</summary>
    internal void SaveForExit()
    {
        try { AutoSave(nameUntitled: true); }
        catch (Exception ex) { Log.Warn("Notes save on exit: " + ex.Message); }
    }

    async Task SaveAll()
    {
        foreach (var t in _tabs.ToList()) if (t.IsDirty && !await Save(t)) return;
    }

    /// <summary>Picks up changes made to open files by other programs (when the window comes back to the front).</summary>
    void CheckDiskChanges()
    {
        foreach (var t in _tabs.ToList())
        {
            if (t.Path is null || t.IsLocked) continue;
            long stamp;
            try
            {
                if (!File.Exists(t.Path)) { if (!t.IsDirty) t.MarkDirty(); continue; }
                stamp = File.GetLastWriteTimeUtc(t.Path).Ticks;
            }
            catch { continue; }
            if (stamp == t.Stamp) continue;
            t.Stamp = stamp;
            if (!t.IsDirty) Reload(t);
            else
            {
                t.ChangedOnDisk = true; // autosave mustn't overwrite the other change: you choose (Reload, or Save)
                Toast($"{t.Title} changed on disk", "Reload", () => Reload(t));
            }
        }
    }

    void Reload(NotesTab t)
    {
        if (t.Path is null || t.IsLocked) return;
        try
        {
            var d = TextCodec.Decode(File.ReadAllBytes(t.Path));
            int caret = t == _active ? _ed.CaretOffset : t.CaretOffset;
            t.Document.Text = d.Text;
            t.EncodingName = d.EncodingName;
            t.Eol = d.Eol;
            t.Stamp = File.GetLastWriteTimeUtc(t.Path).Ticks;
            t.MarkClean();
            if (t == _active) _ed.CaretOffset = Math.Min(caret, t.Document.TextLength);
            UpdateStatus();
        }
        catch (Exception ex) { Toast("Couldn't reload: " + ex.Message); }
    }

    // ───────── quick notes ─────────

    public void NewNote()
    {
        var path = NotesStore.NewNotePath();
        try { File.WriteAllText(path, ""); } catch (Exception ex) { Toast("Couldn't create the note: " + ex.Message); return; }
        OpenPath(path);
        _active!.Language = NotesSyntax.Get("Markdown");
        _ed.SyntaxHighlighting = NotesSyntax.Definition(_active.Language, _theme);
        _side.Rebuild();
        _ed.TextArea.Focus();
    }

    async Task DeleteNote(string path)
    {
        if (!await Sheets.Confirm("Delete this note?", "It goes to the Recycle Bin, so you can get it back.", "Delete", danger: true)) return;
        foreach (var w in NotesApp.Windows) if (w.FindTab(path) is { } t) { t.MarkClean(); await w.CloseTab(t); }
        if (!await FileOps.RecycleAsync(new[] { path }, IntPtr.Zero) && File.Exists(path)) Toast("Couldn't delete the note.");
        else _ = Task.Run(() => { lock (HistoryGate) History.Delete(path); });
        _side.Rebuild();
    }

    // ───────── typing helpers ─────────

    void OnTextChanged()
    {
        if (_active is null) return;
        _bufferDirty.Add(_active);
        _sessionDirty = true;
        var state = (_active.Title, _active.IsDirty);
        if (state != _lastTabState) { _lastTabState = state; RebuildTabs(); UpdateTitle(); }
        if (AutoSaves(_active)) { _debounce.Changed(DateTime.UtcNow); if (!_autoSaveTimer.IsEnabled) _autoSaveTimer.Start(); }
        _map.Schedule();
    }

    static readonly Dictionary<char, char> Pairs = new() { ['('] = ')', ['['] = ']', ['{'] = '}', ['"'] = '"', ['\''] = '\'', ['`'] = '`' };

    /// <summary>Auto-closing brackets and quotes, typing over a closing bracket, and wrapping a selection in brackets.</summary>
    void OnTextEntering(object? sender, TextCompositionEventArgs e)
    {
        if (!S.AutoClose || _multi.Active || e.Text.Length != 1 || _ed.TextArea.Selection is ICSharpCode.AvalonEdit.Editing.RectangleSelection) return;
        char c = e.Text[0];
        var doc = _ed.Document;
        int caret = _ed.CaretOffset;
        char next = caret < doc.TextLength ? doc.GetCharAt(caret) : '\0';
        char prev = caret > 0 ? doc.GetCharAt(caret - 1) : '\0';
        var sel = _ed.TextArea.Selection;
        if (Pairs.TryGetValue(c, out var close) && !sel.IsEmpty && !sel.IsMultiline)
        {
            var seg = sel.SurroundingSegment;
            var inner = doc.GetText(seg);
            doc.Replace(seg.Offset, seg.Length, c + inner + close);
            _ed.Select(seg.Offset + 1, inner.Length);
            e.Handled = true;
            return;
        }
        if (!sel.IsEmpty) return;
        if ((c is ')' or ']' or '}' or '"' or '\'' or '`') && next == c)
        {
            // Type over the closing character that was inserted automatically.
            _ed.CaretOffset = caret + 1;
            e.Handled = true;
            return;
        }
        if (Pairs.TryGetValue(c, out close))
        {
            bool quote = c is '"' or '\'' or '`';
            if (quote && (char.IsLetterOrDigit(prev) || prev == c)) return;
            if (!(next == '\0' || char.IsWhiteSpace(next) || ")]},;:".Contains(next))) return;
            if (quote && _active?.Language.Name is "Plain Text" or "Markdown" && c == '\'') return;
            doc.Insert(caret, c.ToString() + close);
            _ed.CaretOffset = caret + 1;
            e.Handled = true;
        }
    }

    void OnTextEntered(object? sender, TextCompositionEventArgs e)
    {
        if (e.Text.Length != 1 || _multi.Active) return;
        char c = e.Text[0];
        if (c is not ('}' or ']' or ')')) return;
        // A closing bracket typed on an otherwise blank line moves back one level.
        var doc = _ed.Document;
        var line = doc.GetLineByOffset(_ed.CaretOffset);
        var before = doc.GetText(line.Offset, _ed.CaretOffset - 1 - line.Offset);
        if (before.Length == 0 || before.Trim().Length > 0) return;
        int remove = before.EndsWith('\t') ? 1 : Math.Min(S.TabSize, before.Length - before.TrimEnd(' ').Length);
        if (remove > 0) doc.Remove(_ed.CaretOffset - 1 - remove, remove);
    }

    // ───────── status bar and title ─────────

    void UpdateTitle()
    {
        var t = _active?.Title ?? "Arctolite Notes";
        bool dirty = _active is { IsDirty: true, IsQuickNote: false };
        TitleText.Text = dirty ? t + "  ●" : t;
        Title = t + " — Arctolite Notes";
        SetSubtitle(null);
    }

    void UpdateStatus()
    {
        if (_active is null) return;
        _statusLeft.Children.Clear();
        _statusRight.Children.Clear();
        var caret = _ed.TextArea.Caret;
        var sel = _ed.TextArea.Selection;
        string pos = $"Line {caret.Line}, Column {caret.Column}";
        if (_multi.Active) pos += $"  ·  {_multi.Count} selections";
        else if (!sel.IsEmpty) { int n = sel.Length; pos += $"  ·  {n:N0} selected"; }
        _statusLeft.Children.Add(StatusItem(pos, "Go to line (Ctrl+G)", () => GotoLine()));
        if (_active.IsQuickNote) _statusLeft.Children.Add(StatusItem("Saved automatically", null, null));

        _statusRight.Children.Add(StatusItem(S.UseSpaces ? $"Spaces: {S.TabSize}" : $"Tab size: {S.TabSize}", "Indentation", () => ShowMenu(IndentMenu(), _statusRight)));
        _statusRight.Children.Add(StatusItem(_active.EncodingName, "Encoding", () => ShowMenu(EncodingMenu(), _statusRight)));
        _statusRight.Children.Add(StatusItem(TextCodec.EolName(_active.Eol), "Line endings", () => ShowMenu(EolMenu(), _statusRight)));
        _statusRight.Children.Add(StatusItem(_active.Language.Name, "Syntax (language)", PickLanguage));
    }

    FrameworkElement StatusItem(string text, string? name, Action? act)
    {
        var t = Ui.Text(text, 13, P.SubText);
        var b = new Border { Child = t, Padding = new Thickness(10, 0, 10, 0), MinHeight = 36, CornerRadius = new CornerRadius(8), Background = Brushes.Transparent };
        if (act is null) return b;
        b.Cursor = Cursors.Hand;
        b.ToolTip = name;
        AutomationProperties.SetName(b, $"{name}: {text}");
        b.MouseEnter += (_, e) => { if (!Ui.FromTouch(e)) b.Background = P.CardHover; };
        b.MouseLeave += (_, _) => b.Background = Brushes.Transparent;
        b.MouseLeftButtonUp += (_, e) => { e.Handled = true; act(); };
        return b;
    }

    IReadOnlyList<MenuItemSpec> IndentMenu() => new MenuItemSpec[]
    {
        new(S.UseSpaces ? Glyph.Check : "", "Indent using spaces", () => { S.UseSpaces = true; SettingsChanged(); }),
        new(!S.UseSpaces ? Glyph.Check : "", "Indent using tabs", () => { S.UseSpaces = false; SettingsChanged(); }),
        new(S.TabSize == 2 ? Glyph.Check : "", "Tab width: 2", () => { S.TabSize = 2; SettingsChanged(); }),
        new(S.TabSize == 4 ? Glyph.Check : "", "Tab width: 4", () => { S.TabSize = 4; SettingsChanged(); }),
        new(S.TabSize == 8 ? Glyph.Check : "", "Tab width: 8", () => { S.TabSize = 8; SettingsChanged(); }),
        new(Glyph.Refresh, "Convert indentation to spaces", () => ConvertIndentation(true)),
        new(Glyph.Refresh, "Convert indentation to tabs", () => ConvertIndentation(false)),
    };

    IReadOnlyList<MenuItemSpec> EncodingMenu()
    {
        var list = new List<MenuItemSpec>();
        foreach (var name in TextCodec.EncodingNames)
        {
            var n = name;
            list.Add(new(_active?.EncodingName == n ? Glyph.Check : "", "Save with " + n, () => { if (_active is null) return; _active.EncodingName = n; _active.MarkDirty(); UpdateStatus(); }));
        }
        foreach (var name in TextCodec.EncodingNames)
        {
            var n = name;
            list.Add(new(Glyph.Refresh, "Reopen with " + n, () => ReopenWithEncoding(n), _active?.Path is not null));
        }
        return list;
    }

    void ReopenWithEncoding(string name)
    {
        if (_active?.Path is not { } path) return;
        try
        {
            var bytes = File.ReadAllBytes(path);
            var enc = TextCodec.Get(name, out bool bom);
            int skip = 0;
            if (bom && bytes.Length >= 2 && (bytes[0] is 0xFF or 0xFE)) skip = 2;
            if (bom && bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) skip = 3;
            _active.Document.Text = enc.GetString(bytes, skip, bytes.Length - skip);
            _active.EncodingName = name;
            _active.MarkClean();
            UpdateStatus();
        }
        catch (Exception ex) { Toast("Couldn't reopen: " + ex.Message); }
    }

    IReadOnlyList<MenuItemSpec> EolMenu() => new[] { LineEnding.CrLf, LineEnding.Lf, LineEnding.Cr }.Select(e => new MenuItemSpec(
        _active?.Eol == e ? Glyph.Check : "", e switch { LineEnding.Lf => "Unix (LF)", LineEnding.Cr => "Classic Mac (CR)", _ => "Windows (CRLF)" },
        () => { if (_active is null || _active.Eol == e) return; _active.Eol = e; _active.MarkDirty(); UpdateStatus(); })).ToList();

    void PickLanguage()
    {
        _quick.Show("Set syntax", q => NotesSyntax.Languages.Select(l => new QuickItem(_active?.Language == l ? Glyph.Check : Glyph.Code, l.Name,
            l.Extensions.Length > 0 ? string.Join(" ", l.Extensions.Take(6)) : null, null, _ => SetLanguage(l))).ToList());
    }

    void SetLanguage(NotesLanguage l)
    {
        if (_active is null) return;
        _active.Language = l;
        _ed.SyntaxHighlighting = NotesSyntax.Definition(l, _theme);
        UpdateStatus();
        _map.Schedule();
        _sessionDirty = true;
    }

    // ───────── side bar, distraction free, zoom ─────────

    void ToggleSideBar()
    {
        S.SideBar = !S.SideBar;
        AppHost.Save(NotesApp.Info, S);
        ApplySideBar();
    }

    void ApplySideBar()
    {
        bool show = S.SideBar && !_distraction && ActualWidth > 640;
        _side.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        _sideSplitter.Visibility = _side.Visibility;
        _layout.ColumnDefinitions[0].Width = show ? new GridLength(Math.Clamp(S.SideBarWidth, 160, 520)) : new GridLength(0);
    }

    void WireSplitter()
    {
        bool drag = false;
        _sideSplitter.MouseLeftButtonDown += (_, e) => { drag = _sideSplitter.CaptureMouse(); e.Handled = true; };
        _sideSplitter.MouseMove += (_, e) =>
        {
            if (!drag) return;
            var x = e.GetPosition(_layout).X;
            S.SideBarWidth = Math.Clamp(x, 160, Math.Min(520, ActualWidth - 300));
            _layout.ColumnDefinitions[0].Width = new GridLength(S.SideBarWidth);
        };
        _sideSplitter.MouseLeftButtonUp += (_, _) => { if (!drag) return; drag = false; _sideSplitter.ReleaseMouseCapture(); AppHost.Save(NotesApp.Info, S); };
        SizeChanged += (_, _) => ApplySideBar();
    }

    // ───────── undo / redo buttons (for touch: no keyboard for Ctrl+Z) ─────────

    /// <summary>
    /// Big Undo and Redo buttons in the top bar, and a floating pair for distraction-free mode (where the top bar is
    /// hidden). They're dimmed and inert while there's nothing to undo or redo in the current tab.
    /// </summary>
    void BuildUndoButtons()
    {
        double size = Math.Max(48, Theme.MinTarget);
        _undo = IconButton(Glyph.Undo, "Undo (Ctrl+Z)", DoUndo, size);
        _redo = IconButton(Glyph.Redo, "Redo (Ctrl+Y)", DoRedo, size);
        _undo.Margin = new Thickness(8, 0, 0, 0);
        _redo.Margin = new Thickness(4, 0, 0, 0);
        Leading.Children.Add(_undo);
        Leading.Children.Add(_redo);

        _floatUndo = IconButton(Glyph.Undo, "Undo (Ctrl+Z)", DoUndo, 56);
        _floatRedo = IconButton(Glyph.Redo, "Redo (Ctrl+Y)", DoRedo, 56);
        _floatUndo.Margin = new Thickness(0);
        _floatRedo.Margin = new Thickness(6, 0, 0, 0);
        _floatUndo.CornerRadius = _floatRedo.CornerRadius = new CornerRadius(28);
        var pair = new StackPanel { Orientation = Orientation.Horizontal };
        pair.Children.Add(_floatUndo);
        pair.Children.Add(_floatRedo);
        _floatEdit = new Border
        {
            Child = pair, Padding = new Thickness(6), CornerRadius = new CornerRadius(34), BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 24, 24),
            Visibility = Visibility.Collapsed, Background = P.Card, BorderBrush = P.Line,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, ShadowDepth = 3, Opacity = 0.35, RenderingBias = System.Windows.Media.Effects.RenderingBias.Performance },
        };
        Grid.SetColumnSpan(_floatEdit, 2);
        Panel.SetZIndex(_floatEdit, 10);
        _editorArea.Children.Add(_floatEdit);

        _ed.DocumentChanged += (_, _) => WatchUndo();
        WatchUndo();
    }

    void DoUndo()
    {
        if (_ed.CanUndo) _ed.Undo();
        _ed.TextArea.Focus();
        UpdateUndoButtons();
    }

    void DoRedo()
    {
        if (_ed.CanRedo) _ed.Redo();
        _ed.TextArea.Focus();
        UpdateUndoButtons();
    }

    /// <summary>Follows the current tab's undo history (each tab's document has its own).</summary>
    void WatchUndo()
    {
        if (_watchedUndo is not null) _watchedUndo.PropertyChanged -= OnUndoStackChanged;
        _watchedUndo = _ed.Document?.UndoStack;
        if (_watchedUndo is not null) _watchedUndo.PropertyChanged += OnUndoStackChanged;
        UpdateUndoButtons();
    }

    void OnUndoStackChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is null or nameof(ICSharpCode.AvalonEdit.Document.UndoStack.CanUndo) or nameof(ICSharpCode.AvalonEdit.Document.UndoStack.CanRedo)) UpdateUndoButtons();
    }

    void UpdateUndoButtons()
    {
        bool canUndo = _watchedUndo?.CanUndo == true, canRedo = _watchedUndo?.CanRedo == true;
        foreach (var (b, on) in new[] { (_undo, canUndo), (_floatUndo, canUndo), (_redo, canRedo), (_floatRedo, canRedo) })
        {
            if (b is null) continue;
            b.IsEnabled = on;
            b.Opacity = on ? 1 : 0.35;
        }
    }

    bool _fullBeforeDistraction = true;

    /// <summary>Distraction-free writing: full screen, nothing but the text in a centred column (Shift+F11).</summary>
    void SetDistractionFree(bool on)
    {
        // Full screen while writing; afterwards back to how the window was (not remembered as the user's choice).
        if (on && !_distraction) _fullBeforeDistraction = IsFullScreen;
        _distraction = on;
        SetFullScreen(on || _fullBeforeDistraction, remember: false);
        var hide = on ? Visibility.Collapsed : Visibility.Visible;
        TopBar.Visibility = hide;
        _tabBar.Visibility = hide;
        _status.Visibility = hide;
        _map.Visibility = S.Minimap && !on ? Visibility.Visible : Visibility.Collapsed;
        _ed.MaxWidth = on ? 860 : double.PositiveInfinity;
        _ed.ShowLineNumbers = !on && S.LineNumbers;
        _ed.WordWrap = on || S.WordWrap;
        _ed.Margin = on ? new Thickness(0, 48, 0, 48) : new Thickness(0);
        _floatEdit.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        ApplySideBar();
        if (on) Toast("Distraction free: Shift+F11 or Esc to leave");
        _ed.TextArea.Focus();
    }

    void Zoom(int dir)
    {
        if (dir == 0) SetFontSize(15);
        else SetFontSize(S.FontSize + dir * (S.FontSize >= 20 ? 2 : 1));
    }

    void SetFontSize(double size)
    {
        S.FontSize = Math.Round(Math.Clamp(size, 8, 48));
        foreach (var w in NotesApp.Windows) w._ed.FontSize = S.FontSize;
        AppHost.Save(NotesApp.Info, S);
    }

    // ───────── closing and hot exit ─────────

    bool _closingDone;

    void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_closingDone) return;
        _closingDone = true;
        Remember();
        AutoSave(nameUntitled: true); // closing never asks: notes save themselves (untitled ones get a name)
        var others = NotesApp.Windows.Where(w => w != this && !w._closingDone).ToList();
        if (others.Count > 0)
        {
            // Not the last window: unsaved tabs move to another window instead of being lost.
            var keep = _tabs.Where(t => t.IsDirty && !t.IsQuickNote && !(t.Path is null && t.Document.TextLength == 0)).ToList();
            var target = NotesApp.LastActive is { } la && la != this && others.Contains(la) ? la : others[0];
            foreach (var t in keep) target.AddTab(t, activate: false);
            foreach (var t in keep) target._bufferDirty.Add(t);
            if (keep.Count > 0) target.Toast(keep.Count == 1 ? "1 unsaved tab moved here" : $"{keep.Count} unsaved tabs moved here");
            foreach (var t in _tabs.Except(keep)) NotesApp.DeleteBuffer(t);
            _tabs.Clear();
            _active = null;
            _ed.Document = new TextDocument();
            NotesApp.Windows.Remove(this);
            NotesApp.SaveSession();
        }
        else
        {
            NotesApp.SaveSession();
            NotesApp.Windows.Remove(this);
        }
        _sessionTimer.Stop();
        _autoSaveTimer.Stop();
        // The last locked note in any window closed with this one: its key leaves memory.
        ForgetKeyIfNoneOpen();
    }

    /// <summary>This window's part of the hot-exit session; writes the text of unsaved and untitled tabs as it goes.</summary>
    internal SessionWindow ToSession()
    {
        Remember();
        var sw = new SessionWindow { Folder = Folder, Active = _active is null ? 0 : Math.Max(0, _tabs.IndexOf(_active)) };
        if (WindowState == WindowState.Normal && !IsFullScreen) { sw.Left = Left; sw.Top = Top; sw.Width = Width; sw.Height = Height; }
        foreach (var t in _tabs)
        {
            if (t.Path is null && t.Document.TextLength == 0) continue;
            // Locked notes never go into the hot-exit buffers (they'd be plain text) and don't come back unlocked.
            if (t.IsLocked) { NotesApp.DeleteBuffer(t); continue; }
            var st = t.ToSession();
            if (st.Buffered && (_bufferDirty.Contains(t) || !File.Exists(NotesApp.BufferPath(t.Id)))) NotesApp.WriteBuffer(t);
            else if (!st.Buffered) NotesApp.DeleteBuffer(t);
            sw.Tabs.Add(st);
        }
        _bufferDirty.Clear();
        _sessionDirty = false;
        return sw;
    }

    internal void MarkBuffered(NotesTab t) => _bufferDirty.Add(t);

    // ───────── navigation ─────────

    public void GoToLine(int line, int column = 1)
    {
        var doc = _ed.Document;
        line = Math.Clamp(line, 1, doc.LineCount);
        var l = doc.GetLineByNumber(line);
        _ed.CaretOffset = l.Offset + Math.Clamp(column - 1, 0, l.Length);
        _ed.TextArea.ClearSelection();
        _ed.ScrollTo(line, column);
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            double top = _ed.TextArea.TextView.GetVisualTopByDocumentLine(line);
            _ed.ScrollToVerticalOffset(Math.Max(0, top - _ed.ViewportHeight / 3));
        });
        _ed.TextArea.Focus();
    }

    void GotoLine() => _quick.Show("Go to line (type a number, or line:column)", GotoItems, ":", lineSuffix: true);

    void GotoAnything() => _quick.Show("Goto Anything: type a file name, or :line", GotoItems, lineSuffix: true);

    void CommandPalette() => _quick.Show("Command Palette", q => Commands().Select(c => new QuickItem(c.Glyph, c.Name, null, c.Keys, _ => c.Run())).ToList());

    IReadOnlyList<QuickItem> GotoItems(string query)
    {
        var list = new List<QuickItem>();
        int colon = query.LastIndexOf(':');
        (int line, int col)? lc = colon >= 0 ? LineTools.ParseLineColumn(query[colon..]) : null;
        void Run(Action open) { open(); if (lc is { } x) GoToLine(x.line, x.col); }
        if (query.TrimStart().StartsWith(':'))
        {
            var target = lc is { } x ? $"Go to line {x.line}" + (x.col > 1 ? $", column {x.col}" : "") : "Go to line…";
            list.Add(new QuickItem("", target, _active is null ? null : $"{_active.Title} has {_ed.Document.LineCount:N0} lines", "Enter", _ => { if (lc is { } y) GoToLine(y.line, y.col); }));
            return list;
        }
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var w in NotesApp.Windows)
            foreach (var t in w._tabs)
            {
                var tab = t; var win = w;
                if (t.Path is not null) seen.Add(t.Path);
                list.Add(new QuickItem(t.IsQuickNote ? "" : "", t.IsLocked ? "Locked note" : t.Title, t.Path is null ? (t.IsDirty ? "Unsaved" : "Untitled") : Shorten(t.Path), "open",
                    _ => Run(() => { if (win != this) win.Activate(); win.Activate(tab); }), t.Path is null ? null : Rel(t.Path)));
            }
        foreach (var n in NotesStore.AllNotes())
        {
            if (!seen.Add(n)) continue;
            var path = n;
            list.Add(new QuickItem("", NotesStore.NoteTitle(n), "Note", null, _ => Run(() => OpenPath(path))));
        }
        foreach (var r in S.Recent)
        {
            if (!seen.Add(r) || !File.Exists(r)) continue;
            var path = r;
            list.Add(new QuickItem(Glyph.History, Path.GetFileName(r), Shorten(r), "recent", _ => Run(() => OpenPath(path)), Rel(r)));
        }
        foreach (var f in _folderFiles)
        {
            if (!seen.Add(f)) continue;
            var path = f;
            list.Add(new QuickItem(Glyph.Document, Path.GetFileName(f), Rel(Path.GetDirectoryName(f) ?? ""), null, _ => Run(() => OpenPath(path)), Rel(f)));
        }
        return list;
    }

    string Rel(string path)
    {
        if (Folder is { } f && path.StartsWith(f, StringComparison.OrdinalIgnoreCase)) return path[f.Length..].TrimStart('\\', '/');
        return path;
    }

    static string Shorten(string path)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return path.StartsWith(home, StringComparison.OrdinalIgnoreCase) ? "~" + path[home.Length..] : path;
    }

    static void Reveal(string path)
    {
        try { System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{path}\""); } catch { }
    }
}
