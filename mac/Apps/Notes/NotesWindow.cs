using Avalonia.LogicalTree;
using Arctolite.Core.Apps.Notes;
using Arctolite.Services;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Highlighting;

namespace Arctolite.UI.Apps.Notes;

/// <summary>A command for the Command Palette (and the More menu).</summary>
sealed record NotesCommand(string Name, string? Keys, string Glyph, Action Run);

/// <summary>
/// An Arctolite Notes window: a Sublime Text-like editor with tabs, a side bar (quick notes and a folder), a minimap,
/// Goto Anything, the Command Palette, find and replace, several cursors, folding, a Markdown preview and a status bar.
/// Unsaved and untitled text survives quitting and crashing (hot exit).
/// </summary>
public sealed partial class NotesWindow : AppWindow
{
    static NotesSettings S => NotesApp.Settings;
    readonly List<NotesTab> _tabs = new(); NotesTab? _active;
    readonly TextEditor _ed; readonly TextArea _area; readonly IndentGuides _guides = new(); readonly BracketHighlighter _brackets; readonly SearchHighlighter _marks = new(); readonly MultiCaret _multi; readonly EditorCaret _caret; readonly SpellingUnderliner _spell; readonly LongLines _long; readonly Folder _folds;
    readonly Minimap _map; readonly FindBar _find; readonly QuickPanel _quick; readonly SideBar _side; readonly Preview _preview; readonly Border _sideEdge, _previewEdge, _tabBar, _status, _waiting; readonly TextBlock _waitingText;
    readonly Grid _layout = new(), _main = new(), _editorArea = new(); readonly StackPanel _tabStrip = new() { Orientation = Orientation.Horizontal }; readonly ScrollViewer _tabScroll; readonly StackPanel _statusLeft = new() { Orientation = Orientation.Horizontal }, _statusRight = new() { Orientation = Orientation.Horizontal };
    /// <summary>Runs once, a moment after something changed: an idle window has no timer.</summary>
    readonly DispatcherTimer _sessionTimer = new() { Interval = TimeSpan.FromSeconds(2) }, _autoSaveTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    readonly AutoSaveDebounce _quickSave = new(), _slowSave = new(TimeSpan.FromSeconds(8), TimeSpan.FromSeconds(60)); readonly Stack<string> _closed = new();
    EditorTheme _theme; HighlightingColorizer? _nearby; bool _distraction, _inSaveDialog, _closingDone; DateTime _chordK; List<string> _folderFiles = new(); int _untitled; (string title, bool dirty) _lastTab; List<NotesCommand>? _commands;
    GlassButton _undo = null!, _redo = null!, _floatUndo = null!, _floatRedo = null!; Border _floatEdit = null!; UndoStack? _watched;

    public NotesWindow() : base(NotesApp.Info, S.Look, 1180, 800)
    {
        EditorLook.Ensure(); TransparencyLevelHint = [WindowTransparencyLevel.Transparent]; // (the preview is a web page under the window's drawing)
        _theme = EditorTheme.For(S.Look, P.IsLight); MinWidth = 480; TitleText.FontSize = 15; TitleText.FontWeight = FontWeight.SemiBold;
        _ed = new TextEditor { FontFamily = new FontFamily(S.FontFamily), FontSize = S.FontSize, ShowLineNumbers = S.LineNumbers, WordWrap = S.WordWrap, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(4, 0, 0, 0) }; _area = _ed.TextArea; _area.Template = EditorLook.Template; AutomationProperties.SetName(_area, "Text");
        var o = _ed.Options; o.EnableHyperlinks = o.EnableEmailHyperlinks = false; o.EnableRectangularSelection = o.EnableTextDragDrop = o.CutCopyWholeLine = o.AllowScrollBelowDocument = o.InheritWordWrapIndentation = true; _area.IndentationStrategy = new SmartIndent(() => IndentUnit); _area.SelectionCornerRadius = 2; _area.SelectionBorder = null;
        _brackets = new(_area); _multi = new(_area) { IndentUnit = () => IndentUnit, CopyText = Copy }; _caret = new(_area, _multi) { Face = () => new Typeface(_ed.FontFamily), Size = () => _ed.FontSize }; var tv = _area.TextView; _spell = new(tv, () => _area.IsFocused ? _ed.CaretOffset : -1); _long = new(_area); _folds = new(_area);
        tv.LineTransformers.Insert(0, _long); foreach (var r in new AvaloniaEdit.Rendering.IBackgroundRenderer[] { _guides, _marks, _brackets, _multi, _spell }) tv.BackgroundRenderers.Add(r);
        _area.TextEntering += OnTextEntering; _area.TextEntered += OnTextEntered; _area.Caret.PositionChanged += (_, _) => StatusSoon(); _area.SelectionChanged += (_, _) => StatusSoon(); _multi.Changed += StatusSoon; _ed.TextChanged += (_, _) => OnTextChanged();
        _ed.AddHandler(PointerWheelChangedEvent, (_, e) => { if (e.KeyModifiers == KeyModifiers.Control) { e.Handled = true; Zoom(e.Delta.Y > 0 ? 1 : -1); } }, RoutingStrategies.Tunnel);
        double pinch = 1; _ed.AddHandler(PointerTouchPadGestureMagnifyEvent, (_, e) => { e.Handled = true; pinch *= 1 + (e.Delta.X != 0 ? e.Delta.X : e.Delta.Y); if (Math.Abs(pinch - 1) > 0.06) { SetFontSize(S.FontSize * pinch); pinch = 1; } }, RoutingStrategies.Tunnel);
        _area.AddHandler(PointerPressedEvent, OnEditorPressed, RoutingStrategies.Tunnel); _area.AddHandler(PointerMovedEvent, (_, e) => ColumnTo(e), RoutingStrategies.Tunnel); _area.AddHandler(PointerReleasedEvent, (_, e) => { if (_column is not null) { _column = null; e.Pointer.Capture(null); e.Handled = true; return; } if (e.InitialPressMouseButton == MouseButton.Right) { e.Handled = true; EditorMenu(); } }, RoutingStrategies.Tunnel);
        _map = new Minimap(_ed); Touch.SetDrags(_map, true); _find = new FindBar(this, _ed, _marks, _multi); _find.Message += m => Toast(m); _quick = new QuickPanel(P);

        // The editor, the minimap and the preview.
        _waitingText = Ui.Text("", 14, P.SubText, wrap: true); _waitingText.TextAlignment = TextAlignment.Center; _waiting = new Border { Child = _waitingText, IsVisible = false, Padding = new Thickness(40), IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _preview = new Preview(this); _previewEdge = Edge("Preview width", x => { S.PreviewWidth = Math.Clamp(_editorArea.Bounds.Width - x, 220, Math.Max(220, _editorArea.Bounds.Width - 260)); ApplyPreview(); }, () => _editorArea);
        foreach (var w in new[] { GridLength.Star, GridLength.Auto, GridLength.Auto }) _editorArea.ColumnDefinitions.Add(new ColumnDefinition(w)); void In(Control c, int col) { Grid.SetColumn(c, col); _editorArea.Children.Add(c); } _panes.Children.Add(_ed); _panes.Children.Add(_waiting); BuildOffers(); In(_panes, 0); In(_map, 1); In(_preview, 2); In(_previewEdge, 2); _previewEdge.HorizontalAlignment = HorizontalAlignment.Left;
        // Tabs.
        _tabScroll = new ScrollViewer { Content = _tabStrip, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled }; _tabScroll.AddHandler(PointerWheelChangedEvent, (_, e) => { e.Handled = true; _tabScroll.ScrollToHorizontalOffset(_tabScroll.HorizontalOffset - (Math.Abs(e.Delta.X) > Math.Abs(e.Delta.Y) ? e.Delta.X : e.Delta.Y) * 50); }, RoutingStrategies.Tunnel);
        var add = IconButton(Glyph.Add, "New tab (⌘N)", () => NewTab(), 36); add.Margin = new Thickness(4, 0, 6, 0); var tabRow = new DockPanel(); DockPanel.SetDock(add, Dock.Right); tabRow.Children.Add(add); tabRow.Children.Add(_tabScroll); _tabBar = new Border { Child = tabRow, Padding = new Thickness(6, 0, 0, 0), MinHeight = 38 };
        var dock = new DockPanel { LastChildFill = false }; DockPanel.SetDock(_statusRight, Dock.Right); dock.Children.Add(_statusRight); dock.Children.Add(_statusLeft); _status = new Border { Child = dock, MinHeight = 36, Padding = new Thickness(6, 0), BorderThickness = new Thickness(0, 1, 0, 0), ClipToBounds = true };
        BuildNotes(); int row = 0; foreach (var c in new Control[] { _tabBar, _formatBar, _find, _editorArea, _status }) { _main.RowDefinitions.Add(new RowDefinition(c == _editorArea ? GridLength.Star : GridLength.Auto)); Grid.SetRow(c, row++); _main.Children.Add(c); }
        // The side bar with an edge to drag.
        _side = new SideBar(this); _sideEdge = Edge("Side bar width", x => { S.SideBarWidth = Math.Clamp(x, 160, Math.Clamp(Bounds.Width - 300, 160, 520)); _layout.ColumnDefinitions[0].Width = new GridLength(S.SideBarWidth); }, () => _layout); _sideEdge.HorizontalAlignment = HorizontalAlignment.Right;
        _layout.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(S.SideBarWidth))); _layout.ColumnDefinitions.Add(new ColumnDefinition()); Grid.SetColumn(_main, 1); _layout.Children.Add(_main); _layout.Children.Add(_side); _layout.Children.Add(_sideEdge); Body.Children.Add(_layout); Body.Children.Add(_quick); SizeChanged += (_, _) => { ApplySideBar(); ApplyPreview(); }; bool wide = true; _panes.SizeChanged += (_, e) => { bool now = e.NewSize.Width >= 520; if (now != wide && _otherTab is not null) Arrange(); wide = now; };

        Leading.Children.Add(IconButton("sf:sidebar.left", "Side bar (⌃⌘S)", ToggleSideBar, 36)); BuildUndoButtons(); AddAction(Glyph.Search, "Goto Anything (⌘P)", GotoAnything); AddAction("sf:command", "Command Palette (⇧⌘P)", CommandPalette); AddAction("sf:doc.richtext", "Markdown preview (⇧⌘M)", TogglePreview); var more = AddAction(Glyph.More, "More", () => { }); more.Click += () => ShowMenu(MoreMenu(), more);
        foreach (var b in Actions.Children.OfType<GlassButton>()) b.Width = b.Height = b.MinWidth = b.MinHeight = 36;
        DragDrop.SetAllowDrop(this, true); AddHandler(DragDrop.DragOverEvent, (_, e) => { if (Files(e).Count > 0) { e.DragEffects = DragDropEffects.Copy; e.Handled = true; } }, RoutingStrategies.Tunnel); AddHandler(DragDrop.DropEvent, (_, e) => { var f = Files(e); if (f.Count == 0) return; e.Handled = true; Go(Dropped(f, e)); }, RoutingStrategies.Tunnel);
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel); LookChanged += ApplyLook;
        _sessionTimer.Tick += (_, _) => { _sessionTimer.Stop(); NotesApp.SaveSession(); };
        _autoSaveTimer.Tick += (_, _) => { if (!_quickSave.IsDue(DateTime.UtcNow) && !_slowSave.IsDue(DateTime.UtcNow)) return; _autoSaveTimer.Stop(); Go(AutoSave(nameUntitled: false)); }; // (untitled notes are named when you leave them, once the first line is written)
        Activated += (_, _) => { NotesApp.LastActive = this; _caret.Wake(); if (NotesStore.Gone is { } g && Directory.Exists(g)) NotesStore.Settle(); Go(CheckDisk()); Go(_side.Refresh()); }; Deactivated += (_, _) => { _caret.Still(); if (NotesApp.Quitting || _closingDone) return; Go(AutoSave(nameUntitled: true)); if (_sessionTimer.IsEnabled) { _sessionTimer.Stop(); NotesApp.SaveSession(); } };
        Closing += OnClosing; Closed += (_, _) => { _preview.Close(); if (Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime d && d.MainWindow == this && NotesApp.Windows.LastOrDefault() is { } next) d.MainWindow = next; };
        Loaded += (_, _) => { ApplySideBar(); _area.Focus(); }; ApplySettings(); ApplyLook();
    }

    /// <summary>Pictures and other files dropped on a note go into it, where they were dropped; everything else opens.</summary>
    async Task Dropped(List<string> files, DragEventArgs e)
    {
        var tv = _area.TextView; var p = e.GetPosition(tv); bool on = Prose && !_ed.IsReadOnly && p.X >= 0 && p.Y >= 0 && p.X <= tv.Bounds.Width && p.Y <= tv.Bounds.Height; var into = on ? files.Where(NotePictures.Attaches).ToList() : []; foreach (var f in files.Except(into)) await OpenPath(f); if (into.Count == 0) return;
        if (tv.GetPositionFloor(p + tv.ScrollOffset) is { } at) { _area.ClearSelection(); _ed.CaretOffset = Doc.GetOffset(at.Location); } await AttachFiles(into);
    }
    static List<string> Files(DragEventArgs e) => e.DataTransfer.TryGetFiles()?.Select(f => Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath(f)).OfType<string>().ToList() ?? [];
    /// <summary>Starts something that finishes later; what goes wrong is said and logged, never swallowed.</summary>
    internal async void Go(Task t) { try { await t; } catch (OperationCanceledException) { } catch (Exception e) { Log.Error("Notes", e); if (MacApp.Headless) throw; Toast("That didn't work: " + e.Message); } }
    internal async void Copy(string text) { try { await Ui.Copy(this, text); } catch (Exception e) when (e is InvalidOperationException or TimeoutException) { Toast("It couldn't be copied."); } }
    internal async Task CopyFile(string path) { try { Copy((await Task.Run(() => NoteFiles.Read(path))).Text); Toast("Text copied"); } catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { Toast("It couldn't be read: " + NoteFiles.Say(e)); } }
    internal Task<string?> AskName(string title, string label, string now) => Sheets.Prompt(title, label, now, "OK"); internal Task<bool> AskSure(string title, string text, string ok) => Sheets.Confirm(title, text, ok, danger: true);

    // ───────── look ─────────

    static SolidColorBrush B(Color c) => new(c);
    void ApplyLook()
    {
        _theme = EditorTheme.For(P.Look, P.IsLight); var t = _theme; _ed.Background = _editorArea.Background = B(t.Background); _ed.Foreground = B(t.Foreground); _ed.LineNumbersForeground = B(t.LineNumbers); _area.SelectionBrush = B(t.Selection); _area.SelectionForeground = null; var tv = _area.TextView; tv.CurrentLineBackground = B(t.LineHighlight); tv.CurrentLineBorder = new Pen(B(t.LineHighlight), 1); tv.NonPrintableCharacterBrush = B(t.Guide);
        foreach (var part in new Control[] { _tabBar, _floatEdit }) foreach (var b in part.GetLogicalDescendants().OfType<GlassButton>()) b.SetForeground(P.Text);
        EditorLook.Folds(_area, t); _guides.Pen = new Pen(B(t.Guide), 1); _brackets.Pen = new Pen(B(t.Bracket), 1); _marks.Fill = B(t.FindMatch); _multi.SelectionFill = B(t.Selection); _caret.Fill = B(t.Caret); _caret.Page = B(t.Background); _caret.Ink = B(t.Foreground); _offers.Recolor(P); _map.SetTheme(t); _tabBar.Background = P.Pane; _status.Background = P.Card; _status.BorderBrush = P.Line; _waitingText.Foreground = P.SubText;
        _find.Recolor(P); _quick.Recolor(P); _side.Recolor(); _preview.Recolor(P, t); foreach (var b in Actions.Children.OfType<GlassButton>().Concat(Leading.Children.OfType<GlassButton>())) b.SetForeground(P.Text); _floatEdit.Background = P.Card; _floatEdit.BorderBrush = P.Line; _floatUndo.SetForeground(P.Text); _floatRedo.SetForeground(P.Text); Colour(); DressNote(); DressOther(_other?.VerticalOffset); tv.Redraw(); RebuildTabs(); UpdateStatus();
    }
    /// <summary>Syntax colours for the tab on show: read from the top as usual, or only near what's on screen for big files.</summary>
    /// <summary>Spelling is for writing, not for code (where every second name would be underlined).</summary>
    void Spelling() { bool on = S.SpellCheck && _active?.Language.Name is (null or NotesSyntax.PlainText or "Markdown" or "TeX"); if (_spell.Enabled != on) _spell.Enabled = on; }
    void Colour()
    {
        Spelling();
        var tv = _area.TextView; if (_nearby is not null) { tv.LineTransformers.Remove(_nearby); _nearby = null; } _long.Limit = _active?.Language.Name is null or NotesSyntax.PlainText or "Markdown" ? LongLines.Prose : LongLines.Code; if (_active is not { } t || NotesSyntax.Definition(t.Language, _theme) is not { } how) { _ed.SyntaxHighlighting = null; return; }
        if (t.Document.TextLength <= 300_000 && !HasLongLine(t.Document, _long.Limit)) { _ed.SyntaxHighlighting = how; return; } _ed.SyntaxHighlighting = null; tv.LineTransformers.Insert(tv.LineTransformers.IndexOf(_long) + 1, _nearby = new HighlightingColorizer(new NearbyHighlighter(t.Document, how, _long)));
    }
    static bool HasLongLine(TextDocument d, int limit) { if (d.TextLength <= limit) return false; foreach (var l in d.Lines) if (l.Length > limit) return true; return false; }

    /// <summary>Applies changed settings (from this or another window).</summary>
    public void ApplySettings()
    {
        _ed.FontSize = S.FontSize;  DressNote(); var o = _ed.Options; o.HighlightCurrentLine = S.HighlightLine; o.ConvertTabsToSpaces = S.UseSpaces; o.IndentationSize = S.TabSize; o.ShowSpaces = o.ShowTabs = S.ShowWhitespace;
        _guides.Enabled = S.IndentGuides; _guides.TabSize = S.TabSize; Spelling(); _map.IsVisible = HasMap; Fold(); ApplyPreview(); if (P.Chosen != Looks.Normalize(S.Look)) SetLook(S.Look); _area.TextView.Redraw(); UpdateStatus(); DressOther(_other?.VerticalOffset);
    }
    (NotesTab?, NotesLanguage?, bool, int) _foldsFor;
    void Fold() { var now = (_active, _active?.Language, S.Folding && !_distraction && Tools(_active), S.TabSize); if (now == _foldsFor) return; _foldsFor = now; if (_active is { } t) { _folds.Show(now.Item3, t.Language, S.TabSize); EditorLook.Folds(_area, _theme); } }
    static void SettingsChanged() { AppHost.Save(NotesApp.Info, S); foreach (var w in NotesApp.Windows.ToList()) w.ApplySettings(); }
    string IndentUnit => S.UseSpaces ? new string(' ', S.TabSize) : "\t";

    // ───────── tabs ─────────

    public IReadOnlyList<NotesTab> Tabs => _tabs; public NotesTab? ActiveTab => _active;
    void Changed() { if (!_sessionTimer.IsEnabled && !_closingDone) { _sessionTimer.Interval = TimeSpan.FromSeconds(_active?.Document.TextLength > 5_000_000 ? 15 : 2); _sessionTimer.Start(); } }

    /// <summary>Adds a tab (after the current one, or at the end) and shows it.</summary>
    public void AddTab(NotesTab tab, bool activate = true, bool atEnd = false)
    {
        int at = _active is null || atEnd ? _tabs.Count : _tabs.IndexOf(_active) + 1; _tabs.Insert(Math.Clamp(at, 0, _tabs.Count), tab); tab.DirtyChanged += OnDirty; tab.Replaced += OnReplaced;
        if (tab.Path is null && tab.UntitledName is null) tab.UntitledName = ++_untitled == 1 ? "untitled" : $"untitled {_untitled}"; if (activate) Activate(tab); else RebuildTabs(); Changed();
    }
    void OnDirty() { UpdateTitle(); if (_active is { } t && (t.Title, t.IsDirty) != _lastTab) { _lastTab = (t.Title, t.IsDirty); RebuildTab(t); } }
    void OnReplaced(NotesTab t) { if (t == _active) ShowDocument(t); if (t == _otherTab) DressOther(null); RebuildTabs(); }
    public NotesTab NewTab(string text = "") { var t = new NotesTab(text); AddTab(t); _area.Focus(); return t; }

    public void Activate(NotesTab tab)
    {
        if (_active == tab && _ed.Document == tab.Document) { RebuildTabs(); return; } if (_otherTab == tab && !_swapping) { Swap(null); return; } Remember(); if (_active is { } left && _tabs.Contains(left)) Go(TitleLeft(left)); if (_active is { IsDirty: true } leaving && _tabs.Contains(leaving)) Go(AutoSaveTab(leaving, nameUntitled: true)); // leaving a tab saves it
        _active = tab; ShowDocument(tab); if (tab.Waiting is not null && tab.Reading is null) Go(Read(tab)); else if (tab.Waiting is null) Go(CheckDisk(tab)); Changed(); Dispatcher.UIThread.Post(() => { int i = _tabs.IndexOf(tab); if (i >= 0 && i < _tabStrip.Children.Count) _tabStrip.Children[i].BringIntoView(); }, DispatcherPriority.Loaded);
    }
    void ShowDocument(NotesTab tab)
    {
        bool reading = tab.Waiting is not null; CloseOffers(); Calls(tab); _multi.Clear(); _ed.IsReadOnly = reading; _waiting.IsVisible = reading; if (reading) _waitingText.Text = $"Opening {tab.Title}…\n\nIf macOS asks whether Notes may use this folder, allow it."; _folds.Leave(); _foldsFor = default; _ed.Document = tab.Document; Colour(); DressNote(); Fold(); int at = Math.Clamp(tab.CaretOffset, 0, tab.Document.TextLength); _ed.CaretOffset = at; var y = tab.ScrollY;
        if (!reading) Dispatcher.UIThread.Post(() => { if (_active == tab && _ed.Document == tab.Document) _ed.ScrollToY(y); }, DispatcherPriority.Loaded); _side.ActivePath = tab.Path; _side.Rebuild(); _lastTab = (tab.Title, tab.IsDirty); RebuildTabs(); UpdateTitle(); UpdateStatus(); Go(CountLinks()); _map.Schedule(); _preview.Soon(); if (_otherTab is not null) Heads(_panes.Bounds.Width is 0 or >= 520);
    }
    /// <summary>Keeps the cursor and scroll position of the shown tab.</summary>
    void Remember() { if (_active is null || _ed.Document != _active.Document || _active.Waiting is not null) return; _active.CaretOffset = _ed.CaretOffset; _active.ScrollY = _ed.VerticalOffset; }

    bool _tabsLater;
    /// <summary>Only this tab's title or mark changed (with hundreds of tabs that's a difference with every key).</summary>
    void RebuildTab(NotesTab t) { int i = _tabs.IndexOf(t); if (_tabDrag || _tabsLater || i < 0) return; if (_tabStrip.Children.Count == _tabs.Count) _tabStrip.Children[i] = TabView(t); else RebuildTabs(); }
    void RebuildTabs() { if (_tabDrag || _tabsLater) return; _tabsLater = true; Dispatcher.UIThread.Post(() => { _tabsLater = false; if (_tabDrag) return; _tabStrip.Children.Clear(); foreach (var t in _tabs) _tabStrip.Children.Add(TabView(t)); }, DispatcherPriority.Render); }

    Control TabView(NotesTab tab)
    {
        bool active = tab == _active, dirty = tab.IsDirty && !tab.IsQuickNote; var title = Ui.Text(tab.Title, 13, active ? P.Text : P.SubText, active ? FontWeight.SemiBold : FontWeight.Normal); title.MaxWidth = 210; title.Margin = new Thickness(tab.IsQuickNote ? 8 : 14, 0, 0, 0);
        // The close button shows a dot while there are unsaved changes (a cross when the pointer is over it).
        var dot = new Ellipse { Width = 8, Height = 8, Fill = P.SubText, IsVisible = dirty, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; var cross = Ui.Icon(Glyph.Close, 10, P.SubText); cross.IsVisible = !dirty; var both = new Panel(); both.Children.Add(dot); both.Children.Add(cross); var disc = new Border { Child = both, Margin = new Thickness(6), CornerRadius = new CornerRadius(12) };
        var close = new Border { Width = 36, Height = 36, Child = disc, Background = Brushes.Transparent, Cursor = Cursors.Hand, Opacity = dirty || active ? 1 : 0.6 }; AutomationProperties.SetName(close, "Close " + tab.Title); close.PointerEntered += (_, _) => { disc.Background = P.CardHover; dot.IsVisible = false; cross.IsVisible = true; }; close.PointerExited += (_, _) => { disc.Background = null; dot.IsVisible = dirty; cross.IsVisible = !dirty; }; close.PointerPressed += (_, e) => e.Handled = true; close.OnClick(() => Go(CloseTab(tab)));
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center }; if (tab.IsQuickNote) { var i = Ui.Icon(tab.IsLocked ? Glyph.Lock : "sf:note.text", 11, P.SubText); i.Margin = new Thickness(12, 0, 0, 0); row.Children.Add(i); } row.Children.Add(title); row.Children.Add(close);
        var b = new Border { Child = row, Height = 38, Margin = new Thickness(0, 0, 2, 0), CornerRadius = new CornerRadius(9, 9, 0, 0), Background = active ? B(_theme.Background) : Brushes.Transparent }; b.ToolTip = tab.IsLocked ? null : tab.Path is { } p ? Shorten(p) : tab.IsDirty ? "Not saved yet" : null;
        Touch.SetDrags(b, true); AutomationProperties.SetName(b, tab.Title + (dirty ? ", unsaved" : "")); AutomationProperties.SetItemStatus(b, active ? "Selected" : ""); b.PointerEntered += (_, _) => { if (!active) b.Background = P.CardHover; }; b.PointerExited += (_, _) => { if (!active) b.Background = Brushes.Transparent; }; WireTab(b, tab); Touch.SetDrags(b, _tabScroll.Extent.Width <= _tabScroll.Viewport.Width + 1); return b; // (when there are more tabs than fit, a finger scrolls them; the tab's menu moves them)
    }

    bool _tabDrag;
    /// <summary>Click a tab to show it (middle click closes it); drag it sideways to reorder.</summary>
    void WireTab(Border b, NotesTab tab)
    {
        Point start = default; bool down = false;
        b.PointerPressed += (_, e) => { var p = e.GetCurrentPoint(b).Properties; if (p.IsMiddleButtonPressed) { e.Handled = true; Go(CloseTab(tab)); return; } if (!p.IsLeftButtonPressed) return; down = true; start = e.GetPosition(_tabStrip); e.Pointer.Capture(b); e.Handled = true; };
        b.PointerMoved += (_, e) =>
        {
            if (!down) return; var p = e.GetPosition(_tabStrip); if (!_tabDrag && Math.Abs(p.X - start.X) < 12) return; _tabDrag = true; int from = _tabs.IndexOf(tab), to = 0; double x = 0; if (from < 0 || _tabStrip.Children.Count != _tabs.Count) return;
            foreach (var c in _tabStrip.Children) { double w = c.Bounds.Width + 2; if (p.X < x + w || to == _tabs.Count - 1) break; x += w; to++; } if (to == from) return; double mine = b.Bounds.Width; if (to > from ? p.X < x + _tabStrip.Children[to].Bounds.Width - mine : p.X > x + mine) return; // (wide and narrow tabs would swap back and forth)
            _tabs.RemoveAt(from); _tabs.Insert(to, tab); _tabStrip.Children.Move(from, to); Changed();
        };
        void End(bool click) { if (!down) return; down = false; bool dragged = _tabDrag; _tabDrag = false; if (dragged) RebuildTabs(); else if (click) Activate(tab); _area.Focus(); }
        b.PointerReleased += (_, e) => { if (e.InitialPressMouseButton == MouseButton.Right) { e.Handled = true; ShowMenu(TabMenu(tab), b, tab.Title); return; } if (e.InitialPressMouseButton == MouseButton.Left && down) { e.Handled = true; End(true); e.Pointer.Capture(null); } }; b.PointerCaptureLost += (_, _) => End(false);
    }
    IReadOnlyList<MenuItemSpec> TabMenu(NotesTab tab)
    {
        int i = _tabs.IndexOf(tab); return
        [
            new(Glyph.Close, "Close", () => Go(CloseTab(tab)), Hint: "⌘W"), new(Glyph.Close, "Close other tabs", () => Go(CloseMany(_tabs.Where(t => t != tab).ToList())), _tabs.Count > 1), new(Glyph.Close, "Close tabs to the right", () => Go(CloseMany(_tabs.Skip(i + 1).ToList())), i < _tabs.Count - 1), new(Glyph.Check, "Close saved tabs", () => Go(CloseMany(_tabs.Where(t => !t.IsDirty).ToList()))),
            new(Glyph.ChevronLeft, "Move left", () => MoveTab(tab, -1), i > 0), new(Glyph.ChevronRight, "Move right", () => MoveTab(tab, +1), i < _tabs.Count - 1), new(Glyph.Copy, "Copy file path", () => Copy(tab.Path!), tab.Path is not null), new("sf:folder", "Show in Finder", () => Mac.Reveal(tab.Path!), tab.Path is not null), new("sf:macwindow.badge.plus", "Move to a new window", () => MoveToNewWindow(tab), _tabs.Count > 1),
        ];
    }
    void MoveTab(NotesTab tab, int dir) { int i = _tabs.IndexOf(tab), j = i + dir; if (i < 0 || j < 0 || j >= _tabs.Count) return; _tabs.RemoveAt(i); _tabs.Insert(j, tab); RebuildTabs(); Changed(); }
    internal void MoveToNewWindow(NotesTab tab) { if (_tabs.Count < 2) return; Remember(); Detach(tab); var w = NotesApp.NewWindow(); w.AddTab(tab); w.DropEmpty(tab); }

    /// <summary>Takes a tab out of this window (closed, or moving elsewhere).</summary>
    void Detach(NotesTab tab)
    {
        int i = _tabs.IndexOf(tab); if (i < 0) return; _tabs.RemoveAt(i); tab.DirtyChanged -= OnDirty; tab.Replaced -= OnReplaced; if (_otherTab == tab) CloseBeside(); else if (_active == tab && _otherTab is { } beside) { int now = _tabs.IndexOf(beside); if (now >= 0) i = now; CloseBeside(); } Changed(); if (_active != tab) { RebuildTabs(); return; }
        _active = null; if (_tabs.Count == 0) NewTab(); else Activate(_tabs[Math.Min(i, _tabs.Count - 1)]);
    }
    /// <summary>Drops the empty untitled tab a fresh window starts with once a real one has arrived.</summary>
    internal void DropEmpty(NotesTab keep) { foreach (var t in _tabs.Where(t => t != keep && t.Path is null && t.Document.TextLength == 0).ToList()) Detach(t); if (_active != keep) Activate(keep); }
    void NextTab(int dir) { if (_tabs.Count > 1 && _active is not null) Activate(_tabs[(_tabs.IndexOf(_active) + dir + _tabs.Count) % _tabs.Count]); }

    readonly HashSet<NotesTab> _closingTabs = new();
    internal async Task<bool> CloseTab(NotesTab tab)
    {
        if (!_tabs.Contains(tab) || !_closingTabs.Add(tab)) return false;
        try
        {
            bool saved = tab.IsDirty && await AutoSaveTab(tab, nameUntitled: true);
            if (NoteAutoSave.AskOnClose(tab.IsDirty, tab.Path is null && tab.Document.TextLength == 0, saved && !tab.IsDirty))
            {
                if (_active != tab) Activate(tab); int pick = await Sheets.Pick($"Save changes to {tab.Title}?", [("sf:square.and.arrow.down", "Save"), (Glyph.Delete, "Don't save")], "Your changes will be lost if you don't save them."); if (pick < 0 || (pick == 0 && !await Save(tab))) return false;
            }
            if (!_tabs.Contains(tab)) return true; if (tab.Path is not null) _closed.Push(tab.Path); NotesApp.DeleteBuffer(tab); Detach(tab); if (tab.IsLocked) ForgetKeyIfNoneOpen(); return true;
        }
        finally { _closingTabs.Remove(tab); }
    }
    async Task CloseMany(List<NotesTab> tabs) { foreach (var t in tabs) if (!await CloseTab(t)) break; }
    protected override bool CloseTab() { if (Menu.IsOpen) Menu.Close(); else if (_quick.IsOpen) _quick.Close(); else if (!Sheets.IsOpen && _active is { } t) { if (_tabs.Count == 1 && t.Path is null && t.Document.TextLength == 0) return false; Go(CloseTab(t)); } return true; }
    void ReopenClosed() { while (_closed.Count > 0) { var p = _closed.Pop(); if (File.Exists(p)) { Go(OpenPath(p)); return; } } Toast("No closed tabs to reopen"); }

    // ───────── typing helpers ─────────

    void OnTextChanged()
    {
        if (_active is not { Waiting: null } t || _ed.Document != t.Document) return; Changed(); var state = (t.Title, t.IsDirty); if (state != _lastTab) { _lastTab = state; RebuildTab(t); UpdateTitle(); }
        // (The first change of an edit arrives before the tab counts as changed; saving looks again.)
        if (AutoSaves(t)) { (t.Document.TextLength > 5_000_000 ? _slowSave : _quickSave).Changed(DateTime.UtcNow); if (!_autoSaveTimer.IsEnabled) _autoSaveTimer.Start(); } _folds.Soon(); _preview.Soon();
    }
    static readonly Dictionary<char, char> Pairs = new() { ['('] = ')', ['['] = ']', ['{'] = '}', ['"'] = '"', ['\''] = '\'', ['`'] = '`' };

    /// <summary>Auto-closing brackets and quotes, typing over a closing bracket, and wrapping a selection in brackets.</summary>
    void OnTextEntering(object? sender, TextInputEventArgs e)
    {
        if (e.Text is { Length: 1 } && !_multi.Active && !_ed.IsReadOnly) Dispatcher.UIThread.Post(() => Suggest(), DispatcherPriority.Input); // (when the letter is in)
        if (e.Handled || !S.AutoClose || _multi.Active || e.Text is not { Length: 1 } || _area.Selection is RectangleSelection || _ed.IsReadOnly) return; char c = e.Text[0]; int caret = _ed.CaretOffset; char next = caret < Doc.TextLength ? Doc.GetCharAt(caret) : '\0', prev = caret > 0 ? Doc.GetCharAt(caret - 1) : '\0'; var sel = _area.Selection;
        if (Pairs.TryGetValue(c, out var close) && !sel.IsEmpty && !sel.IsMultiline) { var g = sel.SurroundingSegment; int s = g.Offset; var inner = Doc.GetText(s, g.Length); Doc.Replace(s, inner.Length, c + inner + close); _ed.Select(s + 1, inner.Length); e.Handled = true; return; }
        if (!sel.IsEmpty) return; if (c is ')' or ']' or '}' or '"' or '\'' or '`' && next == c) { _ed.CaretOffset = caret + 1; e.Handled = true; return; } // over the one that was put in automatically
        if (!Pairs.TryGetValue(c, out close)) return; bool quote = c is '"' or '\'' or '`'; if (quote && (char.IsLetterOrDigit(prev) || prev == c)) return; if (!(next == '\0' || char.IsWhiteSpace(next) || ")]},;:".Contains(next))) return; if (c == '\'' && _active?.Language.Name is NotesSyntax.PlainText or "Markdown") return;
        Doc.Insert(caret, c.ToString() + close); _ed.CaretOffset = caret + 1; e.Handled = true;
    }
    void OnTextEntered(object? sender, TextInputEventArgs e)
    {
        if (e.Text is not { Length: 1 } || _multi.Active || e.Text[0] is not ('}' or ']' or ')')) return; int at = _ed.CaretOffset; var line = Doc.GetLineByOffset(at); if (at - line.Offset is < 2 or > 2000) return; // a closing bracket on an otherwise blank line moves back one level
        var before = Doc.GetText(line.Offset, at - 1 - line.Offset); if (before.Trim().Length > 0) return; int remove = before.EndsWith('\t') ? 1 : Math.Min(S.TabSize, before.Length - before.TrimEnd(' ').Length); if (remove > 0) Doc.Remove(at - 1 - remove, remove);
    }

    /// <summary>⌘-click adds a cursor, ⌥-drag selects a rectangle; a right click puts the cursor there first.</summary>
    void OnEditorPressed(object? sender, PointerPressedEventArgs e)
    {
        if (NoteLook.Holds(e.Source) && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && e.KeyModifiers == KeyModifiers.None) { _multi.Clear(); return; } var p = e.GetCurrentPoint(_area.TextView); _caret.Wake(); var m = e.KeyModifiers; int? At() => _area.TextView.GetPositionFloor(p.Position + _area.TextView.ScrollOffset) is { } v ? Doc.GetOffset(v.Location) : null;
        if (p.Properties.IsRightButtonPressed || (p.Properties.IsLeftButtonPressed && m == KeyModifiers.Control)) { e.Handled = true; _area.Focus(); if (At() is { } o && !_multi.Active && (_area.Selection.IsEmpty || !_area.Selection.Contains(o))) { _area.ClearSelection(); _ed.CaretOffset = o; } if (!p.Properties.IsRightButtonPressed) EditorMenu(); return; }
        if (!p.Properties.IsLeftButtonPressed) return;
        if (m == KeyModifiers.Alt && p.Position.X >= 0 && _area.TextView.GetPosition(p.Position + _area.TextView.ScrollOffset) is { } from) { e.Handled = true; _multi.Clear(); _area.Focus(); _area.ClearSelection(); _area.Caret.Position = from; _column = from; e.Pointer.Capture(_area.TextView); return; } if (m == KeyModifiers.Meta && e.ClickCount == 1 && p.Position.X >= 0) { if (At() is { } o) { e.Handled = true; _area.Focus(); _multi.Toggle(o); } return; } _multi.Clear();
    }
    TextViewPosition? _column;
    /// <summary>⌥-drag: the rectangle from where it began to the pointer.</summary>
    void ColumnTo(PointerEventArgs e)
    {
        if (_column is not { } from) return; if (!e.GetCurrentPoint(_area.TextView).Properties.IsLeftButtonPressed) { _column = null; return; } e.Handled = true; var tv = _area.TextView; var p = e.GetPosition(tv); p = new Point(Math.Clamp(p.X, 0, tv.Bounds.Width), Math.Clamp(p.Y, 0, Math.Max(0, tv.Bounds.Height - 1))) + tv.ScrollOffset;
        if (tv.GetPosition(p) is not { } to) return; _area.Selection = new RectangleSelection(_area, from, to); _area.Caret.Position = to; _area.Caret.BringCaretToView();
    }
    void EditorMenu()
    {
        var m = new List<MenuItemSpec>(); bool sel = !_area.Selection.IsEmpty || _multi.Active, write = !_ed.IsReadOnly; if (!sel && _spell.ErrorAt(Doc, _ed.CaretOffset) is { } err) { m.AddRange(SpellingItems(err.Start, err.Length)); m.Add(new("-", "-", null)); }
        if (LinkHere() is { } link) { m.Add(new("sf:link", "Open link", () => OpenLink(link), Hint: link.Length > 34 ? link[..33] + "…" : link)); m.Add(new("-", "-", null)); }
        m.AddRange([new("sf:scissors", "Cut", () => CopyOrCut(true), sel && write, Hint: "⌘X"), new(Glyph.Copy, "Copy", () => CopyOrCut(false), sel, Hint: "⌘C"), new("sf:doc.on.clipboard", "Paste", () => Go(Paste()), write, Hint: "⌘V"), new("sf:selection.pin.in.out", "Select all", SelectAll, Hint: "⌘A")]);
        if (AskAI.Available && _active is { IsLocked: false }) { m.Add(new("-", "-", null)); m.AddRange([new(Glyph.Smart, sel ? "Ask Arctolite AI about this" : "Ask Arctolite AI about this note", () => AskArctolite("What should I know about this? Explain it briefly.")), new(Glyph.Smart, "Improve writing", Improve), new(Glyph.Smart, "Translate", Translate)]); }
        if (_folds.Manager?.AllFoldings.Any() == true) { m.Add(new("-", "-", null)); m.AddRange([new("sf:chevron.right", "Fold here", () => _folds.Fold(true, _ed.CaretOffset), Hint: "⌥⌘["), new("sf:chevron.down", "Unfold here", () => _folds.Fold(false, _ed.CaretOffset), Hint: "⌥⌘]")]); } ShowMenu(m, null);
    }

    // ───────── status bar and title ─────────

    void UpdateTitle() { var t = _active?.Title ?? "Arctolite Notes"; TitleText.Text = _active is { IsDirty: true, IsQuickNote: false } ? t + " — edited" : t; Title = t + " — Arctolite Notes"; }
    bool _statusLater;
    void StatusSoon() { if (_statusLater) return; _statusLater = true; Dispatcher.UIThread.Post(() => { _statusLater = false; UpdateStatus(); }, DispatcherPriority.Background); }
    (string, string, bool, AppPalette)? _statusNow;
    void UpdateStatus()
    {
        if (_active is not { } t || _ed.Document is null) return; var c = _area.Caret; var sel = _area.Selection; var pos = $"Line {c.Line:N0}, column {c.Column:N0}"; if (_multi.Active) pos += $"  ·  {_multi.Count:N0} selections"; else if (!sel.IsEmpty) pos += $"  ·  {sel.Length:N0} selected";
        var state = t.Waiting is not null ? "Opening…" : t.IsLocked ? "Locked note" : t.ReadOnly ? "Read-only" : t.Missing ? "The file is gone: save to keep it" : t.ChangedOnDisk ? "Changed by something else" : t.IsQuickNote ? "Saves itself" : ""; bool narrow = _main.Bounds.Width is > 0 and < 620; var words = WordCount(); var now = (pos + state + words + LinkCount, t.EncodingName + t.Eol + t.Mixed + t.Language.Name + S.UseSpaces + S.TabSize, narrow, P); if (_statusNow == now) return; _statusNow = now;
        _statusLeft.Children.Clear(); _statusRight.Children.Clear(); _statusLeft.Children.Add(StatusItem(pos, "Go to line (⌃G)", GotoLine)); if (words is not null) _statusLeft.Children.Add(StatusItem(words, "Words, characters and time to read", () => Go(ShowCounts()))); if (LinkCount is { } links) _statusLeft.Children.Add(StatusItem(links, "Notes that link here", () => Go(ShowLinks()))); if (state.Length > 0) _statusLeft.Children.Add(StatusItem(state, null, null));
        if (!narrow && !t.IsQuickNote) _statusRight.Children.Add(StatusItem(S.UseSpaces ? $"Spaces: {S.TabSize}" : $"Tab size: {S.TabSize}", "Indentation", () => ShowMenu(IndentMenu(), _statusRight))); if (!narrow && !t.IsQuickNote) _statusRight.Children.Add(StatusItem(t.EncodingName, "Encoding", () => ShowMenu(EncodingMenu(), _statusRight)));
        if (!narrow) if (!t.IsQuickNote) _statusRight.Children.Add(StatusItem(t.Mixed ? "Mixed line endings" : TextCodec.EolName(t.Eol), "Line endings", () => ShowMenu(EolMenu(), _statusRight))); _statusRight.Children.Add(StatusItem(t.Language.Name, "Syntax (language)", PickLanguage));
    }
    Control StatusItem(string text, string? name, Action? act)
    {
        var b = new Border { Child = Ui.Text(text, 12, P.SubText), Padding = new Thickness(9, 0), MinHeight = 36, CornerRadius = new CornerRadius(7), Background = Brushes.Transparent }; if (act is null) return b; b.Cursor = Cursors.Hand; b.ToolTip = name; AutomationProperties.SetName(b, name!); AutomationProperties.SetHelpText(b, text); b.PointerEntered += (_, _) => b.Background = P.CardHover; b.PointerExited += (_, _) => b.Background = Brushes.Transparent; b.OnClick(act); return b;
    }
    static string Tick(bool on) => on ? Glyph.Check : "";
    IReadOnlyList<MenuItemSpec> IndentMenu() => [new(Tick(S.UseSpaces), "Indent using spaces", () => { S.UseSpaces = true; SettingsChanged(); }), new(Tick(!S.UseSpaces), "Indent using tabs", () => { S.UseSpaces = false; SettingsChanged(); }), new("-", "-", null), .. new[] { 2, 4, 8 }.Select(n => new MenuItemSpec(Tick(S.TabSize == n), $"Tab width: {n}", () => { S.TabSize = n; SettingsChanged(); })), new("-", "-", null), new(Glyph.Refresh, "Convert indentation to spaces", () => ConvertIndentation(true)), new(Glyph.Refresh, "Convert indentation to tabs", () => ConvertIndentation(false))];
    IReadOnlyList<MenuItemSpec> EncodingMenu() => [.. TextCodec.EncodingNames.Select(n => new MenuItemSpec(Tick(_active?.EncodingName == n), "Save with " + n, () => { if (_active is not { Waiting: null } t) return; t.EncodingName = n; t.MarkDirty(); UpdateStatus(); }, _active?.IsLocked == false)), new("-", "-", null), .. TextCodec.EncodingNames.Select(n => new MenuItemSpec(Glyph.Refresh, "Reopen with " + n, () => Go(ReopenWith(n)), _active is { Path: not null, IsLocked: false }))];
    IReadOnlyList<MenuItemSpec> EolMenu() => new[] { LineEnding.Lf, LineEnding.CrLf, LineEnding.Cr }.Select(e => new MenuItemSpec(Tick(_active is { Mixed: false } t && t.Eol == e), EolSay(e), () => SetEol(e), _active?.IsLocked == false)).ToList();
    static string EolSay(LineEnding e) => e switch { LineEnding.Lf => "Mac and Unix (LF)", LineEnding.Cr => "Classic Mac (CR)", _ => "Windows (CRLF)" };
    void SetEol(LineEnding e) { if (_active is not { Waiting: null } t || (t.Eol == e && !t.Mixed)) return; if (t.Mixed) { t.Mixed = false; Doc.Replace(0, Doc.TextLength, TextCodec.NormalizeEol(Doc.Text, LineEnding.Lf)); } t.Eol = e; t.MarkDirty(); UpdateStatus(); }
    void PickLanguage() => _quick.Show("Set syntax", _ => NotesSyntax.Languages.Select(l => new QuickItem(_active?.Language == l ? Glyph.Check : Glyph.Code, l.Name, l.Extensions.Length > 0 ? string.Join(" ", l.Extensions.Take(6)) : null, null, _ => SetLanguage(l))).ToList());
    void SetLanguage(NotesLanguage l) { if (_active is null) return; _active.Language = l; Colour(); DressNote(); Fold(); UpdateStatus(); _map.Schedule(); _preview.Soon(); Changed(); }

    // ───────── side bar, preview, distraction free, zoom ─────────

    void ToggleSideBar() { S.SideBar = !S.SideBar; AppHost.Save(NotesApp.Info, S); ApplySideBar(); if (S.SideBar && !_side.IsVisible) Toast("The window is too narrow for the side bar."); }
    void ApplySideBar() { bool show = S.SideBar && !_distraction && Bounds.Width is 0 or > 640; _side.IsVisible = _sideEdge.IsVisible = show; _layout.ColumnDefinitions[0].Width = new GridLength(show ? Math.Clamp(S.SideBarWidth, 160, 520) : 0); _map.IsVisible = HasMap; StatusSoon(); }
    void TogglePreview() { S.Preview = !S.Preview; AppHost.Save(NotesApp.Info, S); foreach (var w in NotesApp.Windows) w.ApplyPreview(); if (S.Preview && _active is { } t && !Preview.Suits(t)) Toast("The preview shows for notes and Markdown files."); }
    internal void ApplyPreview() { bool show = S.Preview && !_distraction && _active is { } t && Preview.Suits(t) && _editorArea.Bounds.Width is 0 or > 480; _preview.IsVisible = _previewEdge.IsVisible = show; _preview.Width = Math.Clamp(S.PreviewWidth, 220, Math.Max(220, _editorArea.Bounds.Width - 260)); if (show) _preview.Soon(); }
    /// <summary>An edge to drag: 8 points to see, 16 to catch.</summary>
    static Border Edge(string name, Action<double> to, Func<Control> within)
    {
        var b = new Border { Width = 16, Background = Brushes.Transparent, Cursor = Cursors.SizeWE, Margin = new Thickness(-8, 0), ZIndex = 5 }; Touch.SetDrags(b, true); AutomationProperties.SetName(b, name); bool drag = false; b.PointerPressed += (_, e) => { if (!e.GetCurrentPoint(b).Properties.IsLeftButtonPressed) return; drag = true; e.Pointer.Capture(b); e.Handled = true; };
        b.PointerMoved += (_, e) => { if (drag) to(e.GetPosition(within()).X); }; void End() { if (drag) { drag = false; AppHost.Save(NotesApp.Info, S); } } b.PointerReleased += (_, e) => { e.Pointer.Capture(null); End(); }; b.PointerCaptureLost += (_, _) => End(); return b;
    }

    /// <summary>Undo and Redo in the top bar, and a floating pair for distraction-free mode (where the top bar is hidden): on a touchscreen there's no ⌘Z.</summary>
    void BuildUndoButtons()
    {
        _undo = IconButton(Glyph.Undo, "Undo (⌘Z)", () => Undo(false), 36); _redo = IconButton(Glyph.Redo, "Redo (⇧⌘Z)", () => Undo(true), 36); _undo.Margin = new Thickness(6, 0, 0, 0); _redo.Margin = new Thickness(2, 0, 8, 0); Leading.Children.Add(_undo); Leading.Children.Add(_redo);
        _floatUndo = IconButton(Glyph.Undo, "Undo (⌘Z)", () => Undo(false), 44); _floatRedo = IconButton(Glyph.Redo, "Redo (⇧⌘Z)", () => Undo(true), 44); var pair = new StackPanel { Orientation = Orientation.Horizontal }; pair.Children.Add(_floatUndo); pair.Children.Add(_floatRedo); pair.Children.Add(IconButton("sf:arrow.down.right.and.arrow.up.left", "Leave distraction free (Esc)", () => SetDistractionFree(false), 44));
        _floatEdit = new Border { Child = pair, Padding = new Thickness(5), CornerRadius = new CornerRadius(30), BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 24, 24), IsVisible = false, ZIndex = 10, BoxShadow = BoxShadows.Parse("0 3 18 0 #59000000") }; Grid.SetColumnSpan(_floatEdit, 3); _editorArea.Children.Add(_floatEdit); _ed.DocumentChanged += (_, _) => WatchUndo(); WatchUndo();
    }
    void Undo(bool redo) { _multi.Clear(); if (_ed.IsReadOnly) return; if (redo) { if (_ed.CanRedo) _ed.Redo(); } else if (_ed.CanUndo) _ed.Undo(); _area.Focus(); UpdateUndo(); }
    void WatchUndo() { if (_watched is not null) _watched.PropertyChanged -= OnUndoStack; _watched = _ed.Document?.UndoStack; if (_watched is not null) _watched.PropertyChanged += OnUndoStack; UpdateUndo(); }
    void OnUndoStack(object? s, System.ComponentModel.PropertyChangedEventArgs e) { if (e.PropertyName is null or nameof(UndoStack.CanUndo) or nameof(UndoStack.CanRedo)) UpdateUndo(); }
    void UpdateUndo() { bool u = _watched?.CanUndo == true, r = _watched?.CanRedo == true; foreach (var (b, on) in new[] { (_undo, u), (_floatUndo, u), (_redo, r), (_floatRedo, r) }) { b.IsEnabled = on; b.Opacity = on ? 1 : 0.35; } }

    bool _fullBefore;
    /// <summary>Distraction-free writing: full screen, nothing but the text in a centred column (⌃⇧⌘F).</summary>
    void SetDistractionFree(bool on)
    {
        if (on == _distraction) return; if (on) _fullBefore = IsFullScreen; _distraction = on; if (!MacApp.Headless) WindowState = on || _fullBefore ? WindowState.FullScreen : WindowState.Normal; TopBar.IsVisible = _tabBar.IsVisible = _status.IsVisible = !on; _ed.MaxWidth = on ? 860 : double.PositiveInfinity; _ed.Margin = on ? new Thickness(0, 44) : default; _floatEdit.IsVisible = on; if (on) CloseBeside(); if (on && _find.IsOpen) _find.Close(); ApplySideBar(); ApplySettings(); if (on) Toast("Distraction free: Esc to leave"); _area.Focus();
    }
    void Zoom(int dir) => SetFontSize(dir == 0 ? 15 : S.FontSize + dir * (S.FontSize >= 20 ? 2 : 1));
    void SetFontSize(double size) { S.FontSize = Math.Round(Math.Clamp(size, 8, 48)); foreach (var w in NotesApp.Windows) { w._ed.FontSize = S.FontSize; if (w._other is { } o) o.FontSize = S.FontSize; } AppHost.Save(NotesApp.Info, S); }

    // ───────── closing and hot exit ─────────

    /// <summary>A locked note with changes that couldn't be written: the only text that isn't kept for next time (it would be readable on the disk).</summary>
    internal bool HasUnsafeText => _tabs.Any(t => t is { IsLocked: true, IsDirty: true });
    internal void SayUnsafe() { Activate(); if (_tabs.FirstOrDefault(t => t is { IsLocked: true, IsDirty: true }) is { } l) { Activate(l); Toast("This locked note couldn't be saved, so Notes stays open. Save it (⌘S), or close its tab to drop the changes."); } else Toast("Your unsaved text couldn't be kept for next time (is the disk full?), so Notes stays open. Save it somewhere else first."); }

    void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (NotesApp.Stays(this, e)) return; if (_closingDone || NotesApp.Quitting) { _closingDone = true; NotesApp.Windows.Remove(this); return; } Remember(); var others = NotesApp.Windows.Where(w => w != this && !w._closingDone).ToList(); if (others.Count == 0) { if (!NotesApp.ReadyToQuit(out var stop)) { e.Cancel = true; stop!.SayUnsafe(); return; } }
        else
        {
            SaveForExit(); if (HasUnsafeText) { e.Cancel = true; SayUnsafe(); return; } // Not the last window: unsaved tabs move to another one instead of being lost.
            var keep = _tabs.Where(t => t.IsDirty && !(t.Path is null && t.Document.TextLength == 0)).ToList(); var to = NotesApp.LastActive is { } la && la != this && others.Contains(la) ? la : others[0]; foreach (var t in keep) { t.DirtyChanged -= OnDirty; t.Replaced -= OnReplaced; to.AddTab(t, activate: false); } if (keep.Count > 0) to.Toast(keep.Count == 1 ? "1 unsaved tab moved here" : $"{keep.Count} unsaved tabs moved here");
            foreach (var t in _tabs.Except(keep)) NotesApp.DeleteBuffer(t); _tabs.Clear(); _active = null; _folds.Leave(); _ed.Document = new TextDocument(); _closingDone = true; NotesApp.Windows.Remove(this); if (NotesApp.LastActive == this) NotesApp.LastActive = to; NotesApp.SaveSession(now: true);
        }
        _closingDone = true; NotesApp.Windows.Remove(this); _sessionTimer.Stop(); _autoSaveTimer.Stop(); ForgetKeyIfNoneOpen(); // the last locked note closed with this window: its key leaves memory
    }

    /// <summary>This window's part of the session; <paramref name="buffer"/> gets each tab whose text must be kept.</summary>
    internal SessionWindow ToSession(Action<NotesTab> buffer, HashSet<string> keep)
    {
        Remember(); _sessionTimer.Stop(); var sw = new SessionWindow { Folder = Folder }; if (WindowState == WindowState.Normal && !MacApp.Headless) { sw.Left = Position.X; sw.Top = Position.Y; sw.Width = Width; sw.Height = Height; }
        // Locked notes never go into the hot-exit buffers (they'd be plain text) and don't come back unlocked.
        foreach (var t in _tabs) { if (t.IsLocked || (t.Path is null && t.Document.TextLength == 0)) continue; var st = t.ToSession(); if (st.Buffered) { buffer(t); keep.Add(t.Id); } if (t == _active) sw.Active = sw.Tabs.Count; if (t == _otherTab) sw.Beside = sw.Tabs.Count; sw.Tabs.Add(st); } return sw;
    }
    internal void Place(SessionWindow s) { if (s.Width < 200 || MacApp.Headless || NotesApp.Windows.Count == 1) return; Width = s.Width; Height = s.Height; Opened += (_, _) => { var p = new PixelPoint((int)s.Left, (int)s.Top); if (Screens.All.Any(x => x.WorkingArea.Contains(p))) Position = p; }; }

    // ───────── navigation ─────────

    public void GoToLine(int line, int column = 1)
    {
        if (_active?.Waiting is not null) return; line = Math.Clamp(line, 1, Doc.LineCount); var l = Doc.GetLineByNumber(line); _multi.Clear(); _area.ClearSelection(); _ed.CaretOffset = l.Offset + Math.Clamp(column - 1, 0, l.Length); _ed.ScrollTo(line, column); _area.Caret.BringCaretToView(); Dispatcher.UIThread.Post(() => _ed.ScrollToY(Math.Max(0, _area.TextView.GetVisualTopByDocumentLine(line) - _ed.ViewportHeight / 3)), DispatcherPriority.Loaded); _area.Focus();
    }
    void GotoLine() => _quick.Show("Go to line (type a number, or line:column)", GotoItems, ":", lineSuffix: true); void GotoAnything() => _quick.Show("Goto Anything: type a file name, or :line", GotoItems, lineSuffix: true);
    void CommandPalette() => _quick.Show("Command Palette", _ => Commands().Select(c => new QuickItem(c.Glyph, c.Name, null, c.Keys, _ => c.Run())).ToList());

    IReadOnlyList<QuickItem> GotoItems(string query)
    {
        var list = new List<QuickItem>(); int colon = query.LastIndexOf(':'); (int line, int col)? lc = colon >= 0 ? LineTools.ParseLineColumn(query[colon..]) : null; async Task Then(Task open) { await open; if (lc is { } x) (NotesApp.LastActive ?? this).GoToLine(x.line, x.col); }
        if (query.TrimStart().StartsWith(':')) { list.Add(new("sf:number", lc is { } x ? $"Go to line {x.line}" + (x.col > 1 ? $", column {x.col}" : "") : "Go to line…", _active is null ? null : $"{_active.Title} has {Doc.LineCount:N0} lines", "Return", _ => { if (lc is { } y) GoToLine(y.line, y.col); })); return list; }
        var seen = new HashSet<string>(); foreach (var w in NotesApp.Windows) foreach (var t in w._tabs) { if (t.Path is not null) seen.Add(t.Path); list.Add(new(t.IsQuickNote ? "sf:note.text" : Glyph.Document, t.Title, t.Path is null ? t.IsDirty ? "Unsaved" : "Untitled" : t.IsLocked ? null : Shorten(t.Path), "open", _ => { if (w != this) { NotesApp.LastActive = w; w.Activate(); } w.Activate(t); Go(Then(t.Reading ?? Task.CompletedTask)); }, t.Path is null || t.IsLocked || t.IsQuickNote ? null : Rel(t.Path))); }
        foreach (var n in NoteLibrary.Notes.Where(n => !n.Locked).OrderByDescending(n => n.Edited)) if (seen.Add(n.Path)) list.Add(new("sf:note.text", n.Title, n.Folder.Length > 0 ? "Note in " + n.Folder.Replace("/", " › ") : "Note", null, _ => Go(Then(OpenPath(n.Path))))); foreach (var r in S.Recent) if (seen.Add(r)) list.Add(new("sf:clock.arrow.circlepath", Path.GetFileName(r), Shorten(r), "recent", _ => Go(Then(OpenPath(r))), Rel(r))); foreach (var f in _folderFiles) if (seen.Add(f)) list.Add(new(Glyph.Document, Path.GetFileName(f), Rel(Path.GetDirectoryName(f) ?? ""), null, _ => Go(Then(OpenPath(f))), Rel(f))); return list;
    }
    string Rel(string path) => Folder is { } f && path.StartsWith(f, StringComparison.Ordinal) ? path[f.Length..].TrimStart('/') : Shorten(path);
    internal static string Shorten(string path) { var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile); return home.Length > 1 && path.StartsWith(home + "/", StringComparison.Ordinal) ? "~" + path[home.Length..] : path; }
}
