using System.Diagnostics;
using Arctolite.Core.Apps.Whiteboard;
using Arctolite.Services;

namespace Arctolite.UI.Whiteboard;

/// <summary>
/// One Whiteboard window: the gallery of boards, or one board with its floating tool bar, tool options, zoom
/// button and the action bar over a selection. Boards save themselves within a second of every change (and when the
/// window closes); a new board that was never touched leaves no file behind.
/// </summary>
public sealed partial class WhiteboardWindow : AppWindow
{
    readonly WhiteboardSettings _s = WhiteboardApp.Settings;
    readonly BoardCanvas _canvas;
    readonly Grid _boardView = new();
    readonly Grid _galleryView = new();
    readonly WrapPanel _cards = new() { Margin = new Thickness(18, 4, 18, 40) };
    readonly Grid _chrome = new();
    readonly Border _toolbar = new();
    readonly ScrollViewer _toolScroll;
    readonly StackPanel _tools = new() { Orientation = Orientation.Horizontal };
    readonly Border _options = new() { Visibility = Visibility.Collapsed };
    readonly Canvas _selLayer = new();
    readonly Border _selBar = new() { Visibility = Visibility.Collapsed };
    readonly GlassButton _zoomButton, _fitButton, _mapButton;
    readonly MinimapView _minimap;
    const string FitGlyph = "sf:arrow.up.left.and.down.right.magnifyingglass", MinimapGlyph = "sf:map";
    readonly Dictionary<BoardTool, (GlassButton button, Shape? vector)> _toolButtons = new();
    GlassButton? _colorButton;
    Ellipse? _colorDot;
    GlassButton? _undoButton, _redoButton, _toTextButton;
    readonly DispatcherTimer _saveTimer = new();
    Task<string?> _saveChain = Task.FromResult<string?>(null);
    bool _dirty, _everEdited, _inBoard, _hadSelection;

    /// <summary>The open board's file (null in the gallery). A new board has its path before the file exists.</summary>
    public string? BoardPath { get; private set; }

    public WhiteboardWindow() : base(WhiteboardApp.Info, WhiteboardApp.Settings.Look, 1200, 800)
    {
        WhiteboardApp.Windows.Add(this);
        _canvas = new BoardCanvas(this, _s);
        _canvas.Changed += () => { _dirty = _everEdited = true; _lastEdit = Stopwatch.GetTimestamp(); RestartSave(); UpdateUndo(); };
        _canvas.ViewChanged += () => { UpdateZoom(); PlaceSelectionBar(); RestartSave(viewOnly: true); };
        _canvas.SelectionChanged += () =>
        {
            PlaceSelectionBar();
            if (_options.Visibility == Visibility.Visible) BuildOptions();
            if (_layersCard.Visibility == Visibility.Visible && _hadSelection != _canvas.HasSelection) BuildLayers();
            _hadSelection = _canvas.HasSelection;
        };
        _canvas.ToolChanged += () => { UpdateTools(); PlaceSelectionBar(); if (_options.Visibility == Visibility.Visible) BuildOptions(); };
        _canvas.PenDetected += OnPenDetected;
        _canvas.Pressed += HideOptions;
        _canvas.BoardDropped += f => _ = OpenBoard(f);
        _canvas.ContextMenuRequested += p => ShowCanvasMenu();
        _saveTimer.Tick += (_, _) => SaveNow(pausing: true);

        // Board view: the canvas, then the chrome above it (the chrome's empty space lets touches through).
        _boardView.Children.Add(_canvas);
        _boardView.Children.Add(_chrome);
        _chrome.Children.Add(_selLayer);
        _selLayer.Children.Add(_selBar);

        _toolScroll = new ScrollViewer
        {
            Content = _tools, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        // A wheel or two fingers, up and down too, move a tool bar that is wider than the window.
        _toolScroll.AddHandler(PointerWheelChangedEvent, (_, e) => { e.Handled = true; _toolScroll.ScrollToHorizontalOffset(_toolScroll.HorizontalOffset - (e.Delta.X != 0 ? e.Delta.X : e.Delta.Y) * 50); }, RoutingStrategies.Tunnel);
        _toolbar.Child = _toolScroll;
        _toolbar.CornerRadius = new CornerRadius(32);
        _toolbar.Padding = new Thickness(6);
        _toolbar.BorderThickness = new Thickness(1);
        _toolbar.HorizontalAlignment = HorizontalAlignment.Center;
        _toolbar.VerticalAlignment = VerticalAlignment.Bottom;
        _toolbar.Margin = new Thickness(16, 0, 16, 18);
        _toolbar.BoxShadow = Ui.Shadow(24, 4, 0x40);
        _chrome.Children.Add(_toolbar);

        _options.CornerRadius = new CornerRadius(24);
        _options.Padding = new Thickness(16, 12, 16, 12);
        _options.BorderThickness = new Thickness(1);
        _options.HorizontalAlignment = HorizontalAlignment.Center;
        _options.VerticalAlignment = VerticalAlignment.Bottom;
        _options.Margin = new Thickness(16, 0, 16, 96);
        _options.MaxWidth = 640;
        _chrome.Children.Add(_options);

        _zoomButton = new GlassButton(null, "100%") { MinWidth = 76, MinHeight = 48 };
        _zoomButton.ToolTip = "Zoom (⌘0: 100%, ⌘1: fit all)";
        _zoomButton.Click += () => ShowMenu(new[]
        {
            new MenuItemSpec(Glyph.Add, "Zoom in", () => _canvas.ZoomBy(1.25), Hint: "⌘+"),
            new MenuItemSpec(Glyph.Minus, "Zoom out", () => _canvas.ZoomBy(0.8), Hint: "⌘−"),
            new MenuItemSpec("", "Actual size (100%)", () => _canvas.ZoomTo(1), Hint: "⌘0"),
            new MenuItemSpec(FitGlyph, "Fit all", _canvas.FitToContent, Hint: "⌘1"),
            new MenuItemSpec(_s.ShowMinimap ? Glyph.Check : "", "Minimap", ToggleMinimap, Hint: "M"),
        }, _zoomButton);
        _fitButton = new GlassButton(FitGlyph, null, circle: true, glyphSize: 17) { Width = 48, Height = 48, MinWidth = 48, MinHeight = 48, Margin = new Thickness(6, 0, 0, 0) };
        _fitButton.ToolTip = "Fit all (⌘1)";
        AutomationProperties.SetName(_fitButton, "Fit all");
        _fitButton.Click += _canvas.FitToContent;
        _mapButton = new GlassButton(MinimapGlyph, null, circle: true, glyphSize: 17) { Width = 48, Height = 48, MinWidth = 48, MinHeight = 48, Margin = new Thickness(6, 0, 0, 0) };
        _mapButton.ToolTip = "Minimap (M)";
        AutomationProperties.SetName(_mapButton, "Minimap");
        _mapButton.Click += ToggleMinimap;
        var viewRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(16, 8, 0, 0) };
        viewRow.Children.Add(_zoomButton);
        viewRow.Children.Add(_fitButton);
        viewRow.Children.Add(_mapButton);
        _chrome.Children.Add(viewRow);
        _minimap = new MinimapView(_canvas) { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 8, 16, 0) };
        _minimap.Visibility = _s.ShowMinimap ? Visibility.Visible : Visibility.Collapsed;
        _chrome.Children.Add(_minimap);
        _chrome.SizeChanged += (_, _) => { _toolScroll.MaxWidth = Math.Max(120, _chrome.ActualWidth - 48); PlaceSelectionBar(); };

        InitLayers();
        InitContent();
        InitScenes();
        InitGallery();

        // Gallery view.

        Body.Children.Add(_galleryView);
        Body.Children.Add(_boardView);
        _boardView.Visibility = Visibility.Collapsed;
        BuildChrome();

        LookChanged += () => { _canvas.ApplyLook(); BuildChrome(); SetActions(); _minimap.Render(); if (!_inBoard) _ = RefreshGallery(); };
        this.OnPreviewKeyDown(OnKey);
        KeyUp += (_, e) => { if (e.Key == Key.Space) _canvas.SetSpace(false); };
        Deactivated += (_, _) => _canvas.SetSpace(false);
        Activated += (_, _) => WhiteboardApp.Front = this;
        TitleText.Cursor = Cursors.Hand;
        TitleText.OnClick(() => { if (_inBoard) _ = RenameCurrent(); });
        TitleText.PointerPressed += (_, e) => { if (_inBoard) e.Handled = true; };
        Closing += OnClosingWindow;
        Closed += (_, _) => { _saveTimer.Stop(); WhiteboardApp.Windows.Remove(this); if (WhiteboardApp.Front == this) WhiteboardApp.Front = WhiteboardApp.Windows.LastOrDefault(); };
        SetActions();
    }

    // ───────── modes ─────────

    /// <summary>Shows the gallery of boards (saving the open board first).</summary>
    public void ShowGallery()
    {
        LeaveBoard();
        _opening++;
        _inBoard = false;
        _boardView.Visibility = Visibility.Collapsed;
        _galleryView.Visibility = Visibility.Visible;
        Toasts.Margin = default;
        TitleText.Text = "Whiteboard";
        TitleText.FontSize = 22;
        Title = App.Name;
        SetActions();
        _ = RefreshGallery();
    }

    void ShowBoard()
    {
        _inBoard = true;
        _galleryView.Visibility = Visibility.Collapsed;
        _boardView.Visibility = Visibility.Visible;
        // Messages appear above the tool bar, not on it.
        Toasts.Margin = new Thickness(0, 0, 0, 96);
        TitleText.Text = _canvas.Doc.Name;
        TitleText.FontSize = 22;
        Title = _canvas.Doc.Name + " – " + App.Name;
        SetActions();
        UpdateTools();
        UpdateZoom();
        UpdateUndo();
        PlaceSelectionBar();
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => _canvas.Focus());
    }

    /// <summary>Starts a new, empty board (optionally with a picture on it).</summary>
    public void NewBoard(IReadOnlyList<string>? pictures = null, BoardTemplate template = BoardTemplate.Blank)
    {
        LeaveBoard();
        _opening++;
        var content = BoardCanvas.Template(template);
        var name = template == BoardTemplate.Blank ? "Untitled board" : BoardTemplates.All.First(t => t.Kind == template).Name;
        var doc = new BoardDoc { Name = name, Background = content.Background ?? _s.NewBoardBackground };
        BoardFormat.Upgrade(doc);
        var auto = Skin.ToHex(P.IsLight ? Colors.Black : Colors.White);
        foreach (var d in content.Items) { d.Layer = doc.Layers[0].Id; if (d.Color == "auto") d.Color = auto; }
        // Connectors under everything else.
        doc.Items = content.Items.Where(d => d.Kind == BoardItemKind.Connector).Concat(content.Items.Where(d => d.Kind != BoardItemKind.Connector)).ToList();
        _canvas.Load(doc, new StrokeCollection(), new Dictionary<string, byte[]>());
        _minimap.Render();
        BoardPath = BoardStore.NewPath();
        // A board made in a folder belongs to it.
        if (_folder is not null and not "*") { _s.Places[Path.GetFileName(BoardPath)] = new BoardPlace { Folder = _folder }; WhiteboardApp.SaveSettings(); }
        ForgetSaves(null);
        _dirty = _everEdited = content.Items.Count > 0;
        _canvas.Tool = content.Items.Count > 0 ? BoardTool.Select : BoardTool.Pen;
        ShowBoard();
        if (content.Items.Count > 0) RestartSave();
        if (pictures is { Count: > 0 }) Dispatcher.BeginInvoke(DispatcherPriority.Background, () => _ = _canvas.InsertImageFiles(pictures));
    }

    int _opening;

    /// <summary>Opens a board file (in this window; another window that has it open is brought forward instead). Read off the UI thread.</summary>
    public async Task OpenBoard(string path)
    {
        if (WhiteboardApp.WindowFor(path) is { } other) { if (other != this) other.Activate(); return; }
        LeaveBoard();
        int mine = ++_opening;
        LoadedBoard board;
        try
        {
            // What's still being written (it may be this very board) is let through first.
            await _saveChain;
            board = await Task.Run(() => BoardStore.Load(path));
        }
        catch (Exception ex)
        {
            Log.Warn("Whiteboard open: " + ex.GetType().Name);
            if (mine != _opening) return;
            Toast(ex is UnauthorizedAccessException ? "macOS doesn't let Arctolite open that board" : "That board couldn't be opened");
            if (!_inBoard) return;
            ShowGallery();
            return;
        }
        if (mine != _opening) return;
        // (Another window may have opened it meanwhile.)
        if (WhiteboardApp.WindowFor(path) is { } late && late != this) { late.Activate(); return; }
        _canvas.Load(board.Doc, board.Strokes, board.Images, board.Pictures);
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, _minimap.Render);
        BoardPath = path;
        ForgetSaves(board);
        _dirty = _everEdited = false;
        _canvas.Tool = BoardTool.Pen;
        ShowBoard();
        if (board.ReadOnly is { } why) Toast(why);
        else if (board.Restored) Toast("This board's file was damaged: this is its last good copy");
        // Changes that hadn't reached the file yet do so now.
        if (board.Unsaved) { _dirty = true; RestartSave(); }
    }

    /// <summary>Saves and closes the open board; a new board that was never touched is simply dropped.</summary>
    void LeaveBoard()
    {
        if (BoardPath is null) return;
        StopPresenting(); HideFind(); if (_scenesCard.Visibility == Visibility.Visible) ToggleScenes();
        _canvas.EndEdit();
        if (_canvas.IsEmpty && !_everEdited && !File.Exists(BoardPath)) { BoardPath = null; return; }
        SaveNow(leaving: true);
        BoardPath = null;
        _saveTimer.Stop();
        _options.Visibility = Visibility.Collapsed;
        if (_layersCard.Visibility == Visibility.Visible) ToggleLayers();
    }

    // ───────── saving ─────────

    ThumbHolder _thumb = new();
    /// <summary>When the first change that isn't saved yet was made, when the thumbnail was last drawn, and the last whole save (ticks; 0: none).</summary>
    long _changedAt, _thumbAt, _wholeAt;
    /// <summary>The pictures in the file as it was last written whole.</summary>
    HashSet<string> _picturesSaved = new();
    string? _readOnly; bool _damaged, _saveFailed, _quickSaved;
    /// <summary>Boards with more picture bytes than this are written whole now and then; between, only the ink and texts are (a few ms).</summary>
    const long BigPictures = 6_000_000;

    void ForgetSaves(LoadedBoard? b)
    {
        _thumb = new ThumbHolder { Png = b?.Thumb };
        _changedAt = 0; _thumbAt = 0; _wholeAt = Stopwatch.GetTimestamp();
        _picturesSaved = b?.Images.Keys.ToHashSet() ?? new();
        _readOnly = b?.ReadOnly; _damaged = b?.Restored == true; _saveFailed = _quickSaved = false;
    }

    void RestartSave(bool viewOnly = false)
    {
        if (BoardPath is null || !viewOnly && _saveFailed && _saveTimer.IsEnabled) return;
        if (viewOnly && _dirty) return;
        if (!viewOnly && _changedAt == 0) _changedAt = Stopwatch.GetTimestamp();
        // Half a second after the last change, but never more than a second after the first; just looking around is written later.
        double wait = viewOnly ? 3000 : Math.Clamp(1000 - Stopwatch.GetElapsedTime(_changedAt).TotalMilliseconds, 20, 500);
        _saveTimer.Stop();
        _saveTimer.Interval = TimeSpan.FromMilliseconds(wait);
        _saveTimer.Start();
    }

    /// <summary>
    /// Saves the board: what's on it is noted down here (quick), and written on another thread, one save after another.
    /// </summary>
    /// <param name="pausing">By itself, while work goes on: waits its turn when the last save is still being written.</param>
    /// <param name="leaving">The board is being closed: everything is written, with a fresh thumbnail.</param>
    void SaveNow(bool pausing = false, bool leaving = false)
    {
        _saveTimer.Stop();
        if (BoardPath is null) return;
        if (pausing && !_saveChain.IsCompleted) { _saveTimer.Interval = TimeSpan.FromMilliseconds(250); _saveTimer.Start(); return; }
        bool viewMoved = _canvas.TakeViewDirty(), exists = File.Exists(BoardPath);
        bool staleThumb = leaving && _everEdited && _thumbAt < _lastEdit;
        if (!_dirty && !_quickSaved && !staleThumb && !(viewMoved && exists && _readOnly is null)) return;
        if (_canvas.IsEmpty && !exists && !_everEdited) return;
        if (_readOnly is not null)
        {
            // Never over a file that couldn't be read whole: from the first change on this is a copy.
            BoardPath = BoardStore.NewPath();
            _canvas.Doc.Name += " (copy)";
            TitleText.Text = _canvas.Doc.Name; Title = _canvas.Doc.Name + " – " + App.Name;
            _readOnly = null; exists = false;
            Toast("Your changes are kept in a copy of this board");
        }
        else if (_damaged) { BoardStore.SetAside(BoardPath); _damaged = false; exists = false; }
        long now = Stopwatch.GetTimestamp();
        var pictures = _canvas.Items.Where(i => i.ImageBytes is not null && i.Data.Image is not null).ToList();
        bool quick = pausing && _dirty && exists && Stopwatch.GetElapsedTime(_wholeAt).TotalSeconds < 30 && pictures.Sum(i => (long)i.ImageBytes!.Length) > BigPictures && pictures.All(i => _picturesSaved.Contains(i.Data.Image!));
        bool thumb = !quick && (leaving || _thumb.Png is null || _thumbAt < _lastEdit && Stopwatch.GetElapsedTime(_thumbAt).TotalSeconds > 20);
        BoardSnapshot snap;
        try { snap = _canvas.Snapshot(BoardPath, _thumb, thumb); }
        catch (Exception ex) { Log.Error("Whiteboard snapshot", ex); return; }
        _dirty = false; _changedAt = 0;
        if (thumb) _thumbAt = now;
        if (quick) { _quickSaved = true; _saveTimer.Interval = TimeSpan.FromSeconds(12); _saveTimer.Start(); }
        else { _quickSaved = false; _wholeAt = now; _picturesSaved = snap.Images.Keys.ToHashSet(); }
        var last = _saveChain;
        _saveChain = Task.Run(async () => { await last.ConfigureAwait(false); return BoardStore.Write(snap, quick); });
        _ = Watch(_saveChain, BoardPath);

        async Task Watch(Task<string?> save, string path)
        {
            var wrong = await save;
            if (wrong is null) { if (_saveFailed) { _saveFailed = false; Toast("Saved"); } return; }
            if (BoardPath != path) { Toast("The last changes to that board couldn't be saved: " + wrong); return; }
            // Tried again every few seconds (a disk that was full or gone may be back).
            if (!_saveFailed) Toast("Couldn't save: " + wrong);
            _saveFailed = true; _dirty = true; _wholeAt = 0;
            _saveTimer.Stop(); _saveTimer.Interval = TimeSpan.FromSeconds(6); _saveTimer.Start();
        }
    }
    long _lastEdit;

    /// <summary>Writes any pending changes now (before another window copies or renames this board's file).</summary>
    internal Task<string?> Flush() { SaveNow(leaving: true); return _saveChain; }
    /// <summary>Nothing is waiting to be written (for the checks).</summary>
    internal bool Saved => !_dirty && !_quickSaved && _saveChain.IsCompleted;
    internal BoardCanvas Board => _canvas;
    internal MinimapView Minimap => _minimap;

    bool _closeAnyway;
    void OnClosingWindow(object? sender, WindowClosingEventArgs e)
    {
        if (_closeAnyway) return;
        _canvas.EndEdit();
        if (BoardPath is not null) SaveNow(leaving: true);
        // The window is held only for the moment the file takes: the program may end right after it.
        string? wrong = null; bool done = false;
        try { done = _saveChain.Wait(TimeSpan.FromSeconds(10)); wrong = done ? _saveChain.Result : "the disk doesn't answer"; } catch (AggregateException ex) { wrong = ex.GetBaseException().Message; }
        if (wrong is null || BoardPath is null) { WhiteboardApp.HandOver(this); return; }
        e.Cancel = true;
        _ = Ask();
        async Task Ask()
        {
            if (Sheets.IsOpen || !await Sheets.Confirm("Close without saving?", "This board couldn't be saved: " + wrong + ". Closing now loses the last changes.", "Close anyway", danger: true)) return;
            _closeAnyway = true; WhiteboardApp.HandOver(this); Close();
        }
    }

    // ───────── top bar ─────────

    /// <summary>A button at the top right, large enough for a finger.</summary>
    new GlassButton AddAction(string glyph, string name, Action act) { var b = IconButton(glyph, name, act, 36); Actions.Children.Add(b); return b; }

    void SetActions()
    {
        Actions.Children.Clear();
        Leading.Children.Clear();
        if (_inBoard)
        {
            var back = IconButton(Glyph.Back, "All boards", ShowGallery, 36);
            back.Margin = new Thickness(0, 0, 10, 0);
            Leading.Children.Add(back);
            _undoButton = AddAction(Glyph.Undo, "Undo (⌘Z)", () => _canvas.Undo.Undo());
            _redoButton = AddAction(Glyph.Redo, "Redo (⇧⌘Z)", () => _canvas.Undo.Redo());
            GlassButton? insert = null;
            insert = AddAction(Glyph.Add, "Insert", () => ShowInsertMenu(insert));
            _layersButton = AddAction(LayersGlyph, "Layers (L)", ToggleLayers);
            if (_layersCard.Visibility == Visibility.Visible) _layersButton.SetAccent(true);
            AddAction(PresentGlyph, "Scenes and presenting", ToggleScenes);
            GlassButton? share = null;
            share = AddAction("sf:square.and.arrow.up", "Share, export and print", () => ShowMenu(new[]
            {
                new MenuItemSpec(Glyph.Document, "Export as PDF…", () => _ = ExportSheet(true), !_canvas.IsEmpty, Hint: "One page or several"),
                new MenuItemSpec(Glyph.Picture, "Export as PNG or SVG…", () => _ = ExportSheet(false), !_canvas.IsEmpty, Hint: "⌘E"),
                new MenuItemSpec(Glyph.Picture, "Export selection as PNG…", () => _ = ExportPng(), _canvas.HasSelection),
                new MenuItemSpec("sf:square.and.arrow.up", _canvas.HasSelection ? "Share the selection as a picture…" : "Share as a picture…", () => _ = Share(false, share!), !_canvas.IsEmpty),
                new MenuItemSpec("sf:square.and.arrow.up", _canvas.HasSelection ? "Share the selection as a PDF…" : "Share as a PDF…", () => _ = Share(true, share!), !_canvas.IsEmpty),
                new MenuItemSpec("sf:printer", "Print…", () => _ = Print(), !_canvas.IsEmpty, Hint: "⌘P"),
            }, share));
            GlassButton? more = null;
            more = AddAction(Glyph.More, "More", () => ShowMenu(BoardMenu(), more));
            UpdateUndo();
        }
        else
        {
            AddAction(Glyph.Add, "New board (⌘N: blank)", () => _ = ChooseTemplate(insert: false));
            GlassButton? more = null;
            more = AddAction(Glyph.More, "More", () => ShowMenu(new[]
            {
                new MenuItemSpec(Glyph.FolderOpen, "Open a board file…", () => _ = OpenFile(), Hint: "⌘O"),
                new MenuItemSpec("sf:macwindow.on.rectangle", "New window", () => WhiteboardApp.Open(null)),
                new MenuItemSpec(_s.SortByName ? Glyph.Check : "", "Sort by name", () => { _s.SortByName = !_s.SortByName; WhiteboardApp.SaveSettings(); ShowCards(); }, Hint: _s.SortByName ? null : "Now: newest first"),
                new MenuItemSpec(Glyph.FolderOpen, "Show boards in Finder", () => Mac.OpenFile(BoardStore.Dir)),
                new MenuItemSpec(Glyph.Settings, "Settings…", ShowSettings, Hint: "⌘,"),
            }.Concat(LookItems()).ToList(), more));
        }
    }

    List<MenuItemSpec> LookItems() =>
        LookMenuItems(_s.Look, SetLookEverywhere, "Look: ");

    List<MenuItemSpec> BoardMenu()
    {
        var bg = _canvas.Doc.Background;
        MenuItemSpec Bg(BoardBackground b, string name) => new(bg == b ? Glyph.Check : "sf:squareshape.split.3x3", "Background: " + name, () => SetBackground(b));
        return new List<MenuItemSpec>
        {
            new(Glyph.Rename, "Rename board…", () => _ = RenameCurrent()),
            new(Glyph.Add, "New board…", () => _ = ChooseTemplate(insert: false), Hint: "⌘N: blank"),
            new(TemplateGlyph, "Insert template…", () => _ = ChooseTemplate(insert: true), Hint: "Planner, Kanban, mind map, flowchart"),
            Bg(BoardBackground.Plain, "Blank"), Bg(BoardBackground.Dots, "Dots"), Bg(BoardBackground.Grid, "Grid"), Bg(BoardBackground.Lines, "Lines"),
            new(_s.DrawWithFinger ? Glyph.Check : Glyph.Touch, "Draw with finger", ToggleFinger, Hint: _s.DrawWithFinger ? "On" : "Off: one finger pans"),
            new(Glyph.Settings, "Pen settings…", () => _ = PenSettingsSheet(), Hint: "Pressure, tilt, buttons"),
            new(_s.HoldToSnap ? Glyph.Check : "sf:square", "Hold to snap shapes", () => { _s.HoldToSnap = !_s.HoldToSnap; WhiteboardApp.SaveSettings(); }, Hint: _s.HoldToSnap ? "On" : "Off"),
            new(_s.SnapOnLift ? Glyph.Check : "", "Snap shapes when I lift the pen", () => { _s.SnapOnLift = !_s.SnapOnLift; WhiteboardApp.SaveSettings(); }, Hint: _s.SnapOnLift ? "On" : "Off"),
            new(_s.Snap ? Glyph.Check : "", "Line things up as they move", ToggleSnap, Hint: _s.Snap ? "On (⌘ held: not)" : "Off"),
            new(FindGlyph, "Find on this board…", ShowFind, !_canvas.IsEmpty, Hint: "⌘F"),
            new("sf:doc.on.clipboard", "Paste", () => _ = _canvas.Paste(), Hint: "⌘V"),
            new("sf:checkmark.rectangle", "Select all", _canvas.SelectAll, !_canvas.IsEmpty, Hint: "⌘A"),
            new("sf:macwindow.on.rectangle", "New window", () => WhiteboardApp.Open(null)),
            new(Glyph.Settings, "Settings…", ShowSettings, Hint: "⌘,"),
        }.Concat(LookItems()).ToList();
    }

    /// <summary>The settings sheet (⌘, and the ⋯ menus).</summary>
    public void ShowSettings() => _ = SettingsSheet(_s.Look, SetLookEverywhere, s =>
    {
        s.Children.Add(SettingsCaption("Drawing"));
        Control Row(string title, string detail, bool on, Action<bool> set) => SwitchRow(title, detail, on, v => { set(v); WhiteboardApp.SaveSettings(); });
        s.Children.Add(Row("Draw with finger", "On a Mac with a touchscreen. Off: one finger pans; a pen, the mouse and the trackpad draw.", _s.DrawWithFinger, v => _s.DrawWithFinger = v));
        s.Children.Add(Row("Hold to snap shapes", "Draw a shape and hold still: it becomes a clean one.", _s.HoldToSnap, v => _s.HoldToSnap = v));
        s.Children.Add(Row("Snap shapes when I lift the pen", "Every stroke that looks like a shape becomes one.", _s.SnapOnLift, v => _s.SnapOnLift = v));
        s.Children.Add(Row("Minimap", "A small map of the whole board, to move around with.", _s.ShowMinimap, v => { if (v != _s.ShowMinimap) ToggleMinimap(); }));
        s.Children.Add(Row("Line things up as they move", "Edges, middles and gaps catch each other, with a line that shows it. Hold ⌘ to move freely.", _s.Snap, v => _s.Snap = v));
        var pen = new GlassButton(Glyph.Settings, "Pen settings…") { Margin = new Thickness(0, 14, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        pen.Click += () => _ = PenSettingsSheet();
        s.Children.Add(pen);
        s.Children.Add(SettingsCaption("New boards"));
        BoardBackground[] all = [BoardBackground.Plain, BoardBackground.Dots, BoardBackground.Grid, BoardBackground.Lines];
        var paper = new ChoiceChips(["Blank", "Dots", "Grid", "Lines"], Math.Max(0, Array.IndexOf(all, _s.NewBoardBackground)));
        paper.SelectionChanged += i => { _s.NewBoardBackground = all[i]; _s.BackgroundChosen = true; WhiteboardApp.SaveSettings(); };
        s.Children.Add(paper);
    });

    void SetLookEverywhere(AppLook look) { _s.Look = look; WhiteboardApp.SaveSettings(); foreach (var w in WhiteboardApp.Windows) w.SetLook(look); }

    // The menu bar's entries.
    internal void MenuNew() => NewBoard();
    internal void MenuOpen() => _ = OpenFile();
    internal void MenuInBoard(Action<WhiteboardWindow> act) { if (_inBoard && !Sheets.IsOpen) act(this); }
    internal void MenuSave() { _dirty = _everEdited = true; SaveNow(); Toast("Saved"); }
    internal void MenuExport() => _ = ExportSheet(false);
    internal void MenuPrint() => _ = Print();
    internal void MenuInsertPicture() => _ = InsertPicture();
    internal void MenuInsertPdf() => _ = InsertPdf();
    internal void MenuInsertLink() => _ = InsertWebSnippet();
    internal void MenuFind() => ShowFind();
    internal void MenuTable() => _ = InsertTable();
    internal void MenuThings() => _ = MyThings();
    internal void MenuScenes() => ToggleScenes();
    void ToggleSnap() { _s.Snap = !_s.Snap; WhiteboardApp.SaveSettings(); }
    internal void MenuTemplate() => _ = ChooseTemplate(insert: true);

    void SetBackground(BoardBackground b)
    {
        var old = _canvas.Doc.Background;
        if (old == b) return;
        _canvas.Doc.Background = b;
        _s.NewBoardBackground = b;
        _s.BackgroundChosen = true;
        WhiteboardApp.SaveSettings();
        _canvas.Undo.Push(() => { _canvas.Doc.Background = old; _canvas.ApplyLook(); }, () => { _canvas.Doc.Background = b; _canvas.ApplyLook(); });
        _canvas.ApplyLook();
    }

    void ToggleFinger()
    {
        _s.DrawWithFinger = !_s.DrawWithFinger;
        WhiteboardApp.SaveSettings();
        Toast(_s.DrawWithFinger ? "One finger draws, two fingers pan and zoom" : "One finger pans; the pen, mouse and trackpad draw");
    }

    void OnPenDetected()
    {
        if (!_s.DrawWithFinger || _s.PenAutoSwitched) return;
        _s.DrawWithFinger = false;
        _s.PenAutoSwitched = true;
        WhiteboardApp.SaveSettings();
        Toast("Pen found: now only the pen draws, your finger pans", "Draw with finger", () => { _s.DrawWithFinger = true; WhiteboardApp.SaveSettings(); });
    }

    async Task RenameCurrent()
    {
        if (!_inBoard) return;
        var name = await Sheets.Prompt("Rename board", "Board name", _canvas.Doc.Name);
        if (string.IsNullOrWhiteSpace(name)) return;
        RenameOpen(name.Trim());
    }

    /// <summary>Renames the board open in this window (saved with the next save).</summary>
    internal void RenameOpen(string name)
    {
        _canvas.Doc.Name = name;
        TitleText.Text = name;
        Title = name + " – " + App.Name;
        _dirty = _everEdited = true;
        SaveNow();
    }

    void UpdateUndo()
    {
        if (_undoButton is not null) _undoButton.IsEnabled = _canvas.Undo.CanUndo;
        if (_redoButton is not null) _redoButton.IsEnabled = _canvas.Undo.CanRedo;
    }

    void ToggleMinimap()
    {
        _s.ShowMinimap = !_s.ShowMinimap;
        WhiteboardApp.SaveSettings();
        _minimap.Visibility = _s.ShowMinimap ? Visibility.Visible : Visibility.Collapsed;
        _mapButton.SetAccent(_s.ShowMinimap);
        if (!_s.ShowMinimap) { _mapButton.SetRest(P.Bar); _mapButton.SetForeground(P.Text); }
        PlaceLayers();
    }

    void UpdateZoom() => _zoomButton.Text = $"{Math.Round(_canvas.Zoom * 100)}%";

    // ───────── keyboard ─────────

    void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.Handled || Sheets.IsOpen || Menu.IsOpen) return;
        if (_canvas.Presenting) { if (PresentKey(e)) e.Handled = true; return; }
        var key = e.Key;
        bool cmd = e.KeyModifiers == KeyModifiers.Meta, plain = e.KeyModifiers == KeyModifiers.None && !_canvas.IsEditing && FocusManager?.GetFocusedElement() is not TextBox;
        if (cmd && key == Key.N) { NewBoard(); e.Handled = true; return; }
        if (cmd && key == Key.O) { _ = OpenFile(); e.Handled = true; return; }
        if (cmd && key == Key.F) { ShowFind(); e.Handled = true; return; }
        if (!_inBoard) return;
        if (key == Key.Enter && e.KeyModifiers == (KeyModifiers.Meta | KeyModifiers.Alt)) { Present(0); e.Handled = true; return; }
        if (cmd && key == Key.S) { MenuSave(); e.Handled = true; return; }
        if (cmd && key == Key.P) { _ = Print(); e.Handled = true; return; }
        if (cmd && key == Key.E) { _ = ExportSheet(false); e.Handled = true; return; }
        if (key == Key.L && plain) { ToggleLayers(); e.Handled = true; return; }
        if (key == Key.M && plain) { ToggleMinimap(); e.Handled = true; return; }
        // A button that has the keyboard is pressed with Space, as everywhere.
        if (key == Key.Space && FocusManager?.GetFocusedElement() is GlassButton) return;
        if (_canvas.HandleKey(e)) e.Handled = true;
    }

    // ───────── tool bar ─────────

    static readonly string[] PenColors = { "auto", "#FFFF3B30", "#FFFF9500", "#FFFFCC00", "#FF34C759", "#FF00C7BE", "#FF007AFF", "#FF5856D6", "#FFAF52DE", "#FFFF2D55", "#FF8E8E93" };
    static readonly string[] HighlighterColors = { "#FFFFD60A", "#FF7CFC5C", "#FF5AC8FA", "#FFFF7EB6", "#FFFFA24C", "#FFC59BFF" };
    static readonly string[] StickyColors = { "#FFFFE066", "#FFFFB3C7", "#FFB5EAA5", "#FFA9D8FF", "#FFFFC98A", "#FFD7BCFF", "#FFFFFFFF" };

    /// <summary>Little line icons for the tools the icon font doesn't have.</summary>
    static class Icons
    {
        public const string Lasso = "M12,3 C17.5,3 21,5.6 21,8.8 C21,12 17.5,14.6 12,14.6 C6.5,14.6 3,12 3,8.8 C3,5.6 6.5,3 12,3 Z M7.5,13.6 C6.3,15.6 7,17.6 9.2,18.2 C9.6,20.2 8.4,21.4 6.4,21.4";
        public const string Shapes = "M2.5,12.5 L12.5,12.5 L12.5,21.5 L2.5,21.5 Z M11,7.5 A5.5,5.5 0 1 1 22,7.5 A5.5,5.5 0 1 1 11,7.5 Z";
        public const string Text = "M4,5 L20,5 M12,5 L12,20 M8.5,20 L15.5,20";
        public const string Hand = "M8,12 L8,5 A1.5,1.5 0 0 1 11,5 L11,11 M11,4 A1.5,1.5 0 0 1 14,4 L14,11 M14,5 A1.5,1.5 0 0 1 17,5 L17,12 M17,8 A1.5,1.5 0 0 1 20,8 L20,15 C20,19 17.5,22 13.5,22 C10.5,22 9,20.5 7.5,18.5 L4.2,13.8 A1.5,1.5 0 0 1 6.6,12 L8,13.5";
    }

    void BuildChrome()
    {
        _toolbar.Background = P.Bar;
        _toolbar.BorderBrush = P.Line;
        _options.Background = P.Bar;
        _options.BorderBrush = P.Line;
        _selBar.Background = P.Bar;
        _selBar.BorderBrush = P.Line;
        foreach (var b in new[] { _zoomButton, _fitButton, _mapButton }) { b.SetRest(P.Bar); b.SetForeground(P.Text); }
        _mapButton.SetAccent(_s.ShowMinimap);
        if (!_s.ShowMinimap) { _mapButton.SetRest(P.Bar); _mapButton.SetForeground(P.Text); }
        _minimap.InvalidateVisual();
        if (_layersCard.Visibility == Visibility.Visible) BuildLayers();

        _tools.Children.Clear();
        _toolButtons.Clear();
        void Tool(BoardTool t, string? glyph, string? vector, string name)
        {
            var b = new GlassButton(glyph, null, circle: true, glyphSize: 21) { Width = 52, Height = 52, MinWidth = 52, MinHeight = 52, Margin = new Thickness(2, 0, 2, 0), BorderThickness = new Thickness(0) };
            Shape? path = null;
            if (vector is not null)
            {
                path = new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse(vector), StrokeThickness = 1.7, Width = 22, Height = 22, Stretch = Stretch.Uniform, StrokeJoin = PenLineJoin.Round, StrokeLineCap = PenLineCap.Round };
                b.SetIcon(path);
            }
            AutomationProperties.SetName(b, name);
            b.ToolTip = name;
            b.Click += () =>
            {
                if (_canvas.Tool == t && t is not BoardTool.Hand) ToggleOptions();
                else _canvas.Tool = t;
            };
            _toolButtons[t] = (b, path);
            _tools.Children.Add(b);
        }
        Tool(BoardTool.Select, null, Icons.Lasso, "Select (V)");
        Tool(BoardTool.Pen, "sf:pencil.tip", null, "Pen (P)");
        Tool(BoardTool.Highlighter, "sf:highlighter", null, "Highlighter (H)");
        Tool(BoardTool.Eraser, "sf:eraser", null, "Eraser (E)");
        Tool(BoardTool.Shape, null, Icons.Shapes, "Shapes (S)");
        Tool(BoardTool.Text, null, Icons.Text, "Text (T)");
        Tool(BoardTool.Sticky, "sf:note.text", null, "Sticky note (N)");
        Tool(BoardTool.Hand, null, Icons.Hand, "Pan (hold Space)");
        _tools.Children.Add(new Border { Width = 1, Margin = new Thickness(6, 10, 6, 10), Background = P.Line });
        _colorDot = new Ellipse { Width = 28, Height = 28, StrokeThickness = 2 };
        _colorButton = new GlassButton(null, null, circle: true) { Width = 52, Height = 52, MinWidth = 52, MinHeight = 52, BorderThickness = new Thickness(0) };
        _colorButton.SetIcon(_colorDot);
        _colorButton.SetRest(Brushes.Transparent);
        AutomationProperties.SetName(_colorButton, "Colour and size");
        _colorButton.ToolTip = "Colour and size";
        _colorButton.Click += ToggleOptions;
        _tools.Children.Add(_colorButton);
        UpdateTools();
        if (_options.Visibility == Visibility.Visible) BuildOptions();
        BuildSelectionBar();
    }

    void UpdateTools()
    {
        foreach (var (t, (b, path)) in _toolButtons)
        {
            bool on = _canvas.Tool == t;
            b.SetAccent(on);
            if (!on) { b.SetRest(Brushes.Transparent); b.SetForeground(P.Text); }
            if (path is not null) path.Stroke = on ? Skin.OnAccent : P.Text;
            AutomationProperties.SetItemStatus(b, on ? "Selected" : "");
        }
        if (_colorDot is not null)
        {
            _colorDot.Stroke = P.Line;
            _colorDot.Fill = CurrentColorSetting() is { } c ? SwatchBrush(c) : Brushes.Transparent;
        }
    }

    /// <summary>The colour setting the colour button shows and the swatches change for the current tool.</summary>
    string? CurrentColorSetting() => _canvas.Tool switch
    {
        BoardTool.Highlighter => _s.HighlighterColor,
        BoardTool.Sticky => _s.StickyColor,
        BoardTool.Eraser or BoardTool.Hand => null,
        _ => _s.PenColor,
    };

    Brush SwatchBrush(string setting)
    {
        if (setting != "auto") return new SolidColorBrush(Skin.Parse(setting, Colors.Black));
        // "Auto" is half black, half white.
        var g = new LinearGradientBrush { StartPoint = RelativePoint.TopLeft, EndPoint = RelativePoint.BottomRight };
        g.GradientStops.Add(new GradientStop(Colors.Black, 0.5));
        g.GradientStops.Add(new GradientStop(Colors.White, 0.5));
        return g;
    }

    void HideOptions()
    {
        if (_options.Visibility == Visibility.Visible && !(_canvas.Tool == BoardTool.Select && _canvas.HasSelection)) _options.Visibility = Visibility.Collapsed;
    }

    void ToggleOptions()
    {
        if (_options.Visibility == Visibility.Visible) { _options.Visibility = Visibility.Collapsed; return; }
        BuildOptions();
        _options.Visibility = Visibility.Visible;
    }

    /// <summary>The options card above the tool bar: colours, size and (for the eraser) what it erases.</summary>
    void BuildOptions()
    {
        var panel = new StackPanel();
        var tool = _canvas.Tool;
        bool recolor = tool == BoardTool.Select && _canvas.HasSelection;
        TextBlock Label(string s) { var t = Text(s, 13, sub: true, FontWeights.SemiBold); t.Margin = new Thickness(4, 2, 0, 6); return t; }

        string[]? colors = tool switch
        {
            BoardTool.Highlighter => HighlighterColors,
            BoardTool.Sticky => StickyColors,
            BoardTool.Pen or BoardTool.Shape or BoardTool.Text => PenColors.Concat(_s.CustomColors).ToArray(),
            BoardTool.Select when recolor && _canvas.SelectedStrokes.Count == 0 && _canvas.SelectedItems.All(i => i.Data.Kind == BoardItemKind.Sticky) => StickyColors,
            BoardTool.Select when recolor => PenColors.Concat(_s.CustomColors).ToArray(),
            _ => null,
        };
        if (colors is not null)
        {
            panel.Children.Add(Label(recolor ? "Colour of the selection" : "Colour"));
            var wrap = new WrapPanel();
            string? current = recolor ? null : CurrentColorSetting();
            foreach (var c in colors.Distinct())
            {
                var dot = new Border
                {
                    Width = 40, Height = 40, CornerRadius = new CornerRadius(20), Background = SwatchBrush(c), Margin = new Thickness(3),
                    BorderBrush = c == current ? Skin.AccentBrush : P.Line, BorderThickness = new Thickness(c == current ? 3 : 1),
                };
                var hit = new Border { Width = 48, Height = 48, Background = Brushes.Transparent, Child = dot, Cursor = Cursors.Hand, Focusable = true };
                AutomationProperties.SetName(hit, c == "auto" ? "Black or white (follows the look)" : "Colour " + c);
                var value = c;
                hit.OnClick(() => { PickColor(value); });
                hit.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space) { e.Handled = true; PickColor(value); } };
                wrap.Children.Add(hit);
            }
            if (tool != BoardTool.Sticky)
            {
                var custom = new GlassButton(Glyph.Add, null, circle: true, glyphSize: 16) { Width = 44, Height = 44, MinWidth = 44, MinHeight = 44, Margin = new Thickness(5, 2, 2, 2) };
                custom.SetRest(Brushes.Transparent);
                custom.SetForeground(P.Text);
                custom.ToolTip = "Custom colour";
                AutomationProperties.SetName(custom, "Custom colour");
                custom.Click += () => _ = PickCustomColor();
                wrap.Children.Add(custom);
            }
            panel.Children.Add(wrap);
        }

        if (recolor && !_canvas.Frozen) BuildLook(panel);
        if (tool == BoardTool.Shape) { panel.Children.Add(Label("Shape")); panel.Children.Add(ShapeList(PickShape, _s.ShapeToPlace, free: true)); }

        void SizeSlider(string label, double min, double max, double value, Action<double> set)
        {
            var row = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
            var t = Text($"{label}  {value:0}", 13, sub: true, FontWeights.SemiBold);
            t.Width = 120;
            t.Margin = new Thickness(4, 0, 0, 0);
            DockPanel.SetDock(t, Dock.Left);
            row.Children.Add(t);
            var slider = new GlassSlider(min, max, value, 1) { MinWidth = 220 };
            slider.ValueChanged += v => { set(v); t.Text = $"{label}  {v:0}"; };
            slider.Committed += _ => WhiteboardApp.SaveSettings();
            row.Children.Add(slider);
            panel.Children.Add(row);
        }
        switch (tool)
        {
            case BoardTool.Pen:
            case BoardTool.Shape:
                if (tool == BoardTool.Pen || _s.ShapeToPlace is null) SizeSlider("Size", 1, 40, _s.PenWidth, v => _s.PenWidth = v);
                if (tool == BoardTool.Pen)
                {
                    // Shape recognition: hold at the end of a stroke, snap every stroke when it's lifted, or off.
                    panel.Children.Add(Label("Snap to shapes"));
                    int mode = _s.SnapOnLift ? 1 : _s.HoldToSnap ? 0 : 2;
                    var snap = new ChoiceChips(new[] { "Hold at the end", "When I lift", "Off" }, mode);
                    snap.SelectionChanged += i => { _s.HoldToSnap = i == 0; _s.SnapOnLift = i == 1; WhiteboardApp.SaveSettings(); };
                    panel.Children.Add(snap);
                }
                else if (_s.ShapeToPlace is null) panel.Children.Add(Text("Draw a rough line, arrow, box, circle, ellipse, triangle or diamond: it becomes a clean one.", 13, sub: true, wrap: true));
                if (tool == BoardTool.Pen || _s.ShapeToPlace is null) panel.Children.Add(PenSettingsButton());
                break;
            case BoardTool.Highlighter:
                SizeSlider("Size", 6, 80, _s.HighlighterWidth, v => _s.HighlighterWidth = v);
                panel.Children.Add(PenSettingsButton());
                break;
            case BoardTool.Eraser:
            {
                panel.Children.Add(Label("Erase"));
                var chips = new ChoiceChips(new[] { "Just what I touch", "Whole strokes" }, _s.EraserPartial ? 0 : 1);
                chips.SelectionChanged += i => { _s.EraserPartial = i == 0; WhiteboardApp.SaveSettings(); };
                panel.Children.Add(chips);
                SizeSlider("Size", 6, 160, _s.EraserSize, v => _s.EraserSize = v);
                var clear = new GlassButton(Glyph.Delete, "Erase everything", danger: true) { Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
                clear.Click += () => _ = EraseAll();
                panel.Children.Add(clear);
                break;
            }
            case BoardTool.Select when !recolor:
                panel.Children.Add(Text("Draw a loop around things to select them, or click one. Shift and a click adds more. Drag to move, the round handles to resize, the curved arrow to turn; pull a line from a dot beside it to another thing to join them. Double-click a note to type, or the empty board for new text.", 14, sub: true, wrap: true));
                break;
            case BoardTool.Hand:
                panel.Children.Add(Text("Drag to move around. Pinch or ⌘ + scroll to zoom.", 14, sub: true, wrap: true));
                break;
        }
        // (A long card scrolls in a small window.)
        // The look card stands beside what it changes, where there's room for that.
        bool beside = recolor && _chrome.Bounds.Width > 960 && _canvas.SelectionScreenRect is { } sel && !sel.IsEmpty; double middle = beside ? _canvas.SelectionScreenRect!.Value.Center.X : 0;
        _options.HorizontalAlignment = !beside ? HorizontalAlignment.Center : middle < _chrome.Bounds.Width / 2 ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        _options.Child = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = Math.Max(160, _chrome.Bounds.Height - 190) };
    }

    GlassButton PenSettingsButton()
    {
        var b = new GlassButton(Glyph.Settings, "Pen settings…") { Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        b.Click += () => { _options.Visibility = Visibility.Collapsed; _ = PenSettingsSheet(); };
        return b;
    }

    /// <summary>Pressure on/off and its curve, tilt effects, the barrel button and palm rejection.</summary>
    async Task PenSettingsSheet()
    {
        await Sheets.Show<bool?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("Pen settings", "For pens with pressure and tilt (Wacom and other pen tablets). The mouse, the trackpad and fingers always draw at the chosen size."));
            void Label(string t) { var l = Ui.Text(t, 13, Skin.SubText, FontWeights.SemiBold); l.Margin = new Thickness(0, 14, 0, 4); s.Children.Add(l); }
            void Toggle(string title, string? detail, bool on, Action<bool> set)
            {
                var g = new DockPanel { Margin = new Thickness(0, 6, 0, 6), MinHeight = 44 };
                var sw = new ToggleSwitch(on);
                sw.Toggled += v => { set(v); WhiteboardApp.SaveSettings(); };
                AutomationProperties.SetName(sw, title);
                DockPanel.SetDock(sw, Dock.Right);
                g.Children.Add(sw);
                var st = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
                st.Children.Add(Ui.Text(title, 15, Skin.Text));
                if (detail is not null) st.Children.Add(Ui.Text(detail, 12, Skin.SubText, wrap: true));
                g.Children.Add(st);
                s.Children.Add(g);
            }
            Label("PRESSURE");
            Toggle("Pressure changes the line width", "Press harder for a thicker line.", _s.PenPressure, v => _s.PenPressure = v);
            var curveLabel = Ui.Text("", 13, Skin.SubText);
            void ShowCurve(double v) => curveLabel.Text = "Sensitivity: " + (v < 35 ? "firm (press hard for thick lines)" : v > 65 ? "light (a gentle touch is enough)" : "normal");
            ShowCurve(_s.PressureSensitivity);
            curveLabel.Margin = new Thickness(0, 6, 0, 2);
            s.Children.Add(curveLabel);
            var curve = new GlassSlider(PenDynamics.MinSensitivity, PenDynamics.MaxSensitivity, _s.PressureSensitivity, 1);
            AutomationProperties.SetName(curve, "Pressure sensitivity");
            curve.ValueChanged += v => { _s.PressureSensitivity = v; ShowCurve(v); };
            curve.Committed += _ => WhiteboardApp.SaveSettings();
            s.Children.Add(curve);
            var ends = new DockPanel { Margin = new Thickness(0, 2, 0, 0) };
            var firm = Ui.Text("Firm", 12, Skin.SubText);
            DockPanel.SetDock(firm, Dock.Left);
            ends.Children.Add(firm);
            var light = Ui.Text("Light", 12, Skin.SubText);
            light.HorizontalAlignment = HorizontalAlignment.Right;
            ends.Children.Add(light);
            s.Children.Add(ends);
            Label("TILT");
            Toggle("Tilt effects", "Tilt the pen like a pencil: the line gets wider and, laid well over, lighter for shading. Tilting the highlighter lays a broader band. Only pens that report tilt.", _s.PenTilt, v => _s.PenTilt = v);
            Label("BUTTONS AND TOUCH");
            Toggle("Barrel button erases", "Hold the side button while drawing to erase (the eraser end of the pen always erases).", _s.BarrelButtonErases, v => _s.BarrelButtonErases = v);
            Toggle("Palm rejection", "Ignore touches while a pen is in use, so your hand can rest on the screen.", _s.PalmRejection, v => _s.PalmRejection = v);
            Toggle("Draw with finger", "Off: one finger pans; a pen, the mouse and the trackpad draw.", _s.DrawWithFinger, v => _s.DrawWithFinger = v);
            var reset = new GlassButton(null, "Reset");
            reset.Click += () =>
            {
                _s.PenPressure = true; _s.PressureSensitivity = PenDynamics.DefaultSensitivity; _s.PenTilt = true; _s.BarrelButtonErases = true; _s.PalmRejection = true;
                WhiteboardApp.SaveSettings();
                done(false);
                Toast("Pen settings reset");
            };
            var close = new GlassButton(null, "Done", accent: true);
            close.Click += () => done(true);
            s.Children.Add(SheetHost.Buttons(reset, close));
            return new ScrollViewer { Content = s, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        }, 560);
        WhiteboardApp.SaveSettings();
    }

    void PickColor(string value)
    {
        if (_canvas.Tool == BoardTool.Select)
        {
            _canvas.RecolorSelection(_canvas.Resolve(value));
            return;
        }
        switch (_canvas.Tool)
        {
            case BoardTool.Highlighter: _s.HighlighterColor = value; break;
            case BoardTool.Sticky: _s.StickyColor = value; break;
            default: _s.PenColor = value; break;
        }
        WhiteboardApp.SaveSettings();
        // A selection takes the new colour too (pen colour on selected ink and text).
        if (_canvas.HasSelection) _canvas.RecolorSelection(_canvas.Resolve(value));
        UpdateTools();
        BuildOptions();
    }

    async Task PickCustomColor()
    {
        var start = CurrentColorSetting() is { } c && c != "auto" ? c : "#FF4F8DFF";
        var picked = await Sheets.Show<string>(done =>
        {
            string value = start;
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("Custom colour"));
            var picker = new ColorPicker(start);
            picker.ColorChanged += v => value = v;
            s.Children.Add(picker);
            var cancel = new GlassButton(null, "Cancel");
            var ok = new GlassButton(null, "Use colour", accent: true);
            cancel.Click += () => done(null);
            ok.Click += () => done(value);
            s.Children.Add(SheetHost.Buttons(cancel, ok));
            return s;
        }, 460);
        if (string.IsNullOrEmpty(picked)) return;
        _s.CustomColors.Remove(picked);
        _s.CustomColors.Insert(0, picked);
        if (_s.CustomColors.Count > 6) _s.CustomColors.RemoveRange(6, _s.CustomColors.Count - 6);
        PickColor(picked);
    }

    async Task EraseAll()
    {
        if (_canvas.IsEmpty) return;
        if (!await Sheets.Confirm("Erase everything?", "All ink, notes, text and pictures on this board are removed. You can undo this.", "Erase", danger: true)) return;
        _canvas.SelectAll();
        _canvas.DeleteSelection();
        _canvas.Tool = BoardTool.Eraser;
    }

    // ───────── selection bar ─────────

    void BuildSelectionBar()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal }; _barButtons.Clear();
        GlassButton B(string glyph, string text, Action act, bool danger = false)
        {
            var b = new GlassButton(glyph, text, danger: danger, glyphSize: 16) { MinHeight = 48, Margin = new Thickness(2, 0, 2, 0), BorderThickness = new Thickness(0) };
            b.Padding = new Thickness(12, 0, 14, 0);
            b.SetRest(Brushes.Transparent);
            if (!danger) b.SetForeground(P.Text);
            b.Click += act; b.ToolTip = text; AutomationProperties.SetName(b, text); if (text.Length > 0) _barButtons.Add((b, text));
            row.Children.Add(b);
            return b;
        }
        _unlockButton = B(UnlockGlyph, "Unlock", () => _canvas.LockSelection(false));
        _styleButton = B(StyleGlyph, "Look", () => { _canvas.Tool = BoardTool.Select; ToggleOptions(); }); _styleButton.ToolTip = "Colours, text, outline and fill";
        _cropButton = B(CropGlyph, "Crop", () => _ = CropSheet());
        GlassButton? table = null; table = _tableButton = B(TableGlyph, "Table", () => TableMenu(table));
        GlassButton? line = null; line = _alignButton = B(AlignGlyph, "Line up", () => ArrangeMenu(line));
        _toTextButton = B("sf:text.viewfinder", "To text", () => _ = _canvas.ConvertInkToText());
        _toTextButton.ToolTip = "Turn the selected handwriting into text";
        AddSelectionExtras((g, t, a, d) => B(g, t, a, d));
        _openLinkButton = B(Glyph.Globe, "Open", () => { if (_canvas.SelectedLink?.Data.Url is { } u) OpenLink(u); });
        _openLinkButton.ToolTip = "Open the link or file";
        _always = [B(Glyph.Copy, "Copy", () => _canvas.CopySelection()), B("sf:plus.square.on.square", "Duplicate", _canvas.DuplicateSelection), B(Glyph.Delete, "Delete", _canvas.DeleteSelection, danger: true)];
        GlassButton? more = null;
        more = B(Glyph.More, "", () => ShowMenu(new[]
        {
            new MenuItemSpec("sf:scissors", "Cut", () => _canvas.CopySelection(cut: true), Hint: "⌘X"),
            new MenuItemSpec("sf:eyedropper", "Copy look", _canvas.CopyStyle, Hint: "⌥⌘C"),
            new MenuItemSpec("sf:paintbrush.fill", "Paste look", _canvas.PasteStyle, BoardCanvas.HasStyle, Hint: "⌥⌘V"),
            _canvas.CanGroup || !_canvas.CanUngroup ? new MenuItemSpec(GroupGlyph, "Group", _canvas.GroupSelection, _canvas.CanGroup, Hint: "⌘G") : new MenuItemSpec(GroupGlyph, "Ungroup", _canvas.Ungroup, Hint: "⇧⌘G"),
            new MenuItemSpec(LockGlyph, "Lock", () => _canvas.LockSelection(true), _canvas.SelectedItems.Count > 0, Hint: "⌘L"),
            new MenuItemSpec("sf:rotate.right", "Turn right", () => _canvas.Turn(90)),
            new MenuItemSpec("sf:rotate.left", "Turn left", () => _canvas.Turn(-90)),
            new MenuItemSpec("", "Set straight", () => _canvas.Turn(null), _canvas.SelectedItems.Any(i => i.Data.Turn != 0)),
            new MenuItemSpec(BoxGlyph, "Keep to use again…", () => _ = KeepThing(), Hint: "My things"),
            new MenuItemSpec("sf:arrow.up", "Bring to front", () => _canvas.Arrange(true), _canvas.SelectedItems.Count > 0, Hint: "⌘]"),
            new MenuItemSpec("sf:arrow.down", "Send to back", () => _canvas.Arrange(false), _canvas.SelectedItems.Count > 0, Hint: "⌘["),
            new MenuItemSpec(ConnectGlyph, "Connect the two", () => _canvas.ConnectSelection(), _canvas.SelectedItems.Count(i => !i.IsConnector) == 2),
            new MenuItemSpec(BranchGlyph, "Add a branch", _canvas.AddBranch, _canvas.SelectedItems.Count(i => !i.IsConnector) == 1),
            new MenuItemSpec(LayersGlyph, "Move to layer…", () => MoveToLayerMenu(more)),
            new MenuItemSpec(Glyph.Picture, "Export selection as PNG…", () => _ = ExportPng()),
        }, more));
        more.Text = null; AutomationProperties.SetName(more, "More for the selection");
        more.Padding = new Thickness(0);
        more.Width = 48;
        _selBar.Child = row;
        _selBar.CornerRadius = new CornerRadius(26);
        _selBar.Padding = new Thickness(4);
        _selBar.BorderThickness = new Thickness(1);
    }

    bool _barWords = true;
    GlassButton? _unlockButton, _styleButton, _cropButton, _tableButton, _alignButton; GlassButton[] _always = []; readonly List<(GlassButton B, string Text)> _barButtons = new();

    /// <summary>Floats the action bar just above the selection (or below it when there's no room), inside the window.</summary>
    void PlaceSelectionBar()
    {
        if (!_inBoard || _canvas.SelectionScreenRect is not { } r || r.IsEmpty || _canvas.IsEditing || _canvas.Tool != BoardTool.Select)
        {
            _selBar.Visibility = Visibility.Collapsed;
            return;
        }
        _selBar.Visibility = Visibility.Visible;
        UpdateSelectionExtras();
        if (_openLinkButton is not null) _openLinkButton.Visibility = _canvas.SelectedLink is not null ? Visibility.Visible : Visibility.Collapsed;
        if (_toTextButton is not null) _toTextButton.Visibility = _canvas.SelectedStrokes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        bool stuck = _canvas.Frozen; void Show(GlassButton? b, bool on) { if (b is not null) b.Visibility = on ? Visibility.Visible : Visibility.Collapsed; }
        Show(_unlockButton, stuck); Show(_styleButton, !stuck); Show(_cropButton, !stuck && _canvas.SelectedPicture is not null); Show(_tableButton, !stuck && _canvas.SelectedTable is not null); Show(_alignButton, !stuck && _canvas.CanAlign);
        foreach (var b in _always) Show(b, !stuck); if (stuck) { Show(_branchButton, false); Show(_lineButton, false); Show(_connectButton, false); }
        double w = _chrome.ActualWidth, h = _chrome.ActualHeight;
        // In a narrow window the bar keeps only its pictures.
        void Words(bool on) { if (_barWords == on) return; _barWords = on; foreach (var (b, text) in _barButtons) { b.Text = on ? text : null; b.Padding = on ? new Thickness(12, 0, 14, 0) : new Thickness(14, 0, 14, 0); } }
        Words(true); _selBar.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        if (_selBar.DesiredSize.Width > w - 16) { Words(false); _selBar.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); }
        var size = _selBar.DesiredSize;
        double x = Math.Clamp(r.X + r.Width / 2 - size.Width / 2, 8, Math.Max(8, w - size.Width - 8));
        // (Room for the dots that lines are pulled from.)
        double y = r.Top - size.Height - 40;
        if (y < 56) y = r.Bottom + 48;
        y = Math.Clamp(y, 56, Math.Max(56, h - size.Height - 100));
        Avalonia.Controls.Canvas.SetLeft(_selBar, x);
        Canvas.SetTop(_selBar, y);
    }

    void ShowCanvasMenu()
    {
        ShowMenu(new[]
        {
            new MenuItemSpec("sf:doc.on.clipboard", "Paste", () => _ = _canvas.Paste(), Hint: "⌘V"),
            new MenuItemSpec("sf:checkmark.rectangle", "Select all", _canvas.SelectAll, !_canvas.IsEmpty, Hint: "⌘A"),
            new MenuItemSpec(Glyph.Picture, "Insert picture…", () => _ = InsertPicture()),
            new MenuItemSpec("sf:arrow.up.left.and.arrow.down.right", "Fit to content", _canvas.FitToContent, Hint: "⌘1"),
        }, null);
    }

    // ───────── files ─────────

    async Task InsertPicture()
    {
        var files = await Pick.Files(this, "Insert picture", "Pictures", true, BoardCanvas.PictureKinds.Select(k => k[1..]).ToArray());
        if (files.Count > 0) await _canvas.InsertImageFiles(files);
    }

    async Task OpenFile()
    {
        if (await Pick.Files(this, "Open a board", "Whiteboards", false, "arcboard") is [{ } f, ..]) await OpenBoard(f);
    }

    static string SafeName(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars().Append(':')) name = name.Replace(c, '_');
        name = name.Trim().TrimStart('.');
        return name.Length == 0 ? "Board" : name.Length > 120 ? name[..120] : name;
    }

    /// <summary>The selection as a PNG, straight to a file.</summary>
    async Task ExportPng()
    {
        _canvas.EndEdit();
        var (area, items, strokes) = ExportArea(2);
        if (area.IsEmpty) { Toast("Select something first"); return; }
        await ExportPicture(area, items, strokes, svg: false);
    }

    /// <summary>Prints the whole board on one page, on white, with macOS' own print sheet (which can also make a PDF).</summary>
    async Task Print()
    {
        _canvas.EndEdit();
        var area = _canvas.ContentBounds();
        if (area.IsEmpty) { Toast("This board is empty"); return; }
        area = area.Inflate(20);
        try
        {
            var plan = ExportPaging.Make(new BoardRect(area.X, area.Y, area.Width, area.Height), 1);
            var pdf = await BoardRenderer.Pdf(plan, _canvas.Doc.Name, BoardRenderer.Plain(_canvas.Items), _canvas.Strokes.ToList(), _canvas.Doc.Layers);
            if (!Pdf.Print(pdf, _canvas.Doc.Name, this)) Toast("Printing isn't available right now");
        }
        catch (Exception ex) { Log.Warn("Whiteboard print: " + ex.GetType().Name); Toast("Couldn't print this board"); }
    }

    // ───────── gallery ─────────

    int _galleryVersion;

    async Task RefreshGallery()
    {
        int version = ++_galleryVersion;
        // Let a save that's still being written finish first, so its thumbnail is fresh.
        try { await _saveChain; } catch { }
        var boards = await BoardStore.ListAsync();
        if (version != _galleryVersion || _inBoard) { foreach (var b in boards) b.Thumb?.Dispose(); return; }
        _boards = boards; ShowCards();
    }

    const double CardW = 280, ThumbH = 170;

    /// <summary>The gallery's "New board" card, with the shared accent glow round it.</summary>
    FrameworkElement NewCard()
    {
        var s = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        s.Children.Add(Ui.Icon(Glyph.Add, 34, P.Text));
        var t = Text("New board", 16, weight: FontWeights.SemiBold);
        t.Margin = new Thickness(0, 10, 0, 0);
        t.HorizontalAlignment = HorizontalAlignment.Center;
        s.Children.Add(t);
        var card = new Border
        {
            Width = CardW, Height = ThumbH + 66, CornerRadius = new CornerRadius(18), Margin = new Thickness(8), Background = P.Card,
            BorderBrush = P.Line, BorderThickness = new Thickness(2), Child = s, Cursor = Cursors.Hand, Focusable = true,
        };
        AutomationProperties.SetName(card, "New board");
        card.OnClick(() => { _ = ChooseTemplate(insert: false); });
        card.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space) { e.Handled = true; _ = ChooseTemplate(insert: false); } };
        card.Margin = new Thickness(0);
        return new GlowFrame(card) { Margin = new Thickness(8) };
    }

    /// <summary>The shared accent glow behind a card.</summary>
    sealed class GlowFrame : Decorator
    {
        public GlowFrame(Control child) { Child = child; ClipToBounds = false; Skin.Changed += InvalidateVisual; DetachedFromVisualTree += (_, _) => Skin.Changed -= InvalidateVisual; }
        public override void Render(DrawingContext dc) => AccentGlow.Draw(dc, new Rect(Bounds.Size), 18);
    }

    Border BoardCard(BoardListing b)
    {
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(ThumbH) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var thumb = new Border { CornerRadius = new CornerRadius(18, 18, 0, 0), Background = P.CardHover, ClipToBounds = true };
        if (b.Thumb is not null) thumb.Background = new ImageBrush(b.Thumb) { Stretch = Stretch.UniformToFill };
        else thumb.Child = Ui.Icon("sf:scribble.variable", 34, P.SubText);
        grid.Children.Add(thumb);
        var info = new DockPanel { Margin = new Thickness(14, 8, 6, 8) };
        GlassButton? more = null;
        more = IconButton(Glyph.More, "Options for " + b.Name, () => ShowMenu(CardMenu(b), more), 44);
        DockPanel.SetDock(more, Dock.Right);
        info.Children.Add(more); bool loved = PlaceOf(b).Favorite;
        var star = IconButton(loved ? StarredGlyph : StarGlyph, (loved ? "Not a favourite any more: " : "Favourite: ") + b.Name, () => SetPlace(b, p => p.Favorite = !p.Favorite), 40); if (loved) star.SetForeground(new SolidColorBrush(Color.FromRgb(0xF5, 0xB3, 0x01))); DockPanel.SetDock(star, Dock.Right); info.Children.Add(star);
        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        names.Children.Add(Text(b.Name, 15, weight: FontWeights.SemiBold));
        names.Children.Add(Text(b.Modified.ToString("g"), 12, sub: true));
        info.Children.Add(names);
        Grid.SetRow(info, 1);
        grid.Children.Add(info);
        var card = new Border
        {
            Width = CardW, CornerRadius = new CornerRadius(18), Margin = new Thickness(8), Background = P.Card, BorderBrush = P.Line,
            BorderThickness = new Thickness(1), Child = grid, Cursor = Cursors.Hand, Focusable = true,
        };
        AutomationProperties.SetName(card, b.Name);
        card.OnClick(() => { _ = OpenBoard(b.Path); });
        card.OnRightClick(() => { ShowMenu(CardMenu(b), null, b.Name); });
        card.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space) { e.Handled = true; _ = OpenBoard(b.Path); } };
        return card;
    }

    List<MenuItemSpec> CardMenu(BoardListing b) => new()
    {
        new(Glyph.Open, "Open", () => _ = OpenBoard(b.Path)),
        new("sf:macwindow.on.rectangle", "Open in new window", () => WhiteboardApp.Open(b.Path)),
        new(Glyph.Rename, "Rename…", () => _ = RenameCard(b)),
        new(Glyph.Copy, "Duplicate", () => _ = DuplicateCard(b)),
        new(FolderGlyph, "Move to folder…", () => MoveMenu(b), Hint: PlaceOf(b).Folder),
        new(Glyph.Delete, "Delete…", () => _ = DeleteCard(b), Danger: true),
    };

    async Task RenameCard(BoardListing b)
    {
        var name = await Sheets.Prompt("Rename board", "Board name", b.Name);
        if (string.IsNullOrWhiteSpace(name)) return;
        try
        {
            if (WhiteboardApp.WindowFor(b.Path) is { } w) w.RenameOpen(name.Trim());
            else await Task.Run(() => BoardStore.Rename(b.Path, name.Trim()));
        }
        catch (Exception ex) { Toast("Couldn't rename: " + BoardStore.Why(ex)); }
        await RefreshGallery();
    }

    async Task DuplicateCard(BoardListing b)
    {
        try
        {
            if (WhiteboardApp.WindowFor(b.Path) is { } w) await w.Flush();
            var copy = await Task.Run(() => BoardStore.Duplicate(b.Path, b.Name + " copy")); if (PlaceOf(b).Folder is { } f) { _s.Places[Path.GetFileName(copy)] = new BoardPlace { Folder = f }; WhiteboardApp.SaveSettings(); }
        }
        catch (Exception ex) { Toast("Couldn't duplicate: " + BoardStore.Why(ex)); }
        await RefreshGallery();
    }

    async Task DeleteCard(BoardListing b)
    {
        if (WhiteboardApp.WindowFor(b.Path) is not null) { Toast("That board is open in another window"); return; }
        if (!await Sheets.Confirm($"Delete “{b.Name}”?", "The board goes to the Trash.", "Delete", danger: true)) return;
        if (!await Task.Run(() => Mac.Trash(b.Path, out _))) { Toast("That board couldn't be moved to the Trash"); return; }
        await Task.Run(() => BoardStore.Forget(b.Path)); if (_s.Places.Remove(Path.GetFileName(b.Path))) WhiteboardApp.SaveSettings();
        await RefreshGallery();
    }
}
