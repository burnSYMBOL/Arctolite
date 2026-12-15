using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Arctolite.Core.Apps.Whiteboard;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Whiteboard;

/// <summary>
/// One Whiteboard window: the gallery of boards, or one board with its floating tool bar, tool options, zoom
/// button and the action bar over a selection. Boards save themselves a moment after every change (and when the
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
    const string FitGlyph = "\uE9A6", MinimapGlyph = "\uE8A1";
    readonly Dictionary<BoardTool, (GlassButton button, Shape? vector)> _toolButtons = new();
    GlassButton? _colorButton;
    Ellipse? _colorDot;
    GlassButton? _undoButton, _redoButton, _toTextButton;
    readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromSeconds(1.5) };
    Task _saveChain = Task.CompletedTask;
    bool _dirty, _everEdited, _inBoard, _hadSelection;

    /// <summary>The open board's file (null in the gallery). A new board has its path before the file exists.</summary>
    public string? BoardPath { get; private set; }

    public WhiteboardWindow() : base(WhiteboardApp.Info, WhiteboardApp.Settings.Look, 1200, 800)
    {
        WhiteboardApp.Windows.Add(this);
        _canvas = new BoardCanvas(this, _s);
        _canvas.Changed += () => { _dirty = true; _everEdited = true; RestartSave(); UpdateUndo(); };
        _canvas.ViewChanged += () => { UpdateZoom(); PlaceSelectionBar(); RestartSave(); };
        _canvas.SelectionChanged += () =>
        {
            PlaceSelectionBar();
            if (_options.Visibility == Visibility.Visible) BuildOptions();
            if (_layersCard.Visibility == Visibility.Visible && _hadSelection != _canvas.HasSelection) BuildLayers();
            _hadSelection = _canvas.HasSelection;
        };
        _canvas.ToolChanged += () => { UpdateTools(); PlaceSelectionBar(); if (_options.Visibility == Visibility.Visible) BuildOptions(); };
        _canvas.PenDetected += OnPenDetected;
        _canvas.ContextMenuRequested += p => ShowCanvasMenu();
        _saveTimer.Tick += (_, _) => SaveNow();

        // Board view: the canvas, then the chrome above it (the chrome's empty space lets touches through).
        _boardView.Children.Add(_canvas);
        _boardView.Children.Add(_chrome);
        _chrome.Children.Add(_selLayer);
        _selLayer.Children.Add(_selBar);

        _toolScroll = new ScrollViewer
        {
            Content = _tools, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            PanningMode = PanningMode.HorizontalOnly,
        };
        HorizontalScroll.Enable(_toolScroll);
        _toolbar.Child = _toolScroll;
        _toolbar.CornerRadius = new CornerRadius(32);
        _toolbar.Padding = new Thickness(6);
        _toolbar.BorderThickness = new Thickness(1);
        _toolbar.HorizontalAlignment = HorizontalAlignment.Center;
        _toolbar.VerticalAlignment = VerticalAlignment.Bottom;
        _toolbar.Margin = new Thickness(16, 0, 16, 18);
        _toolbar.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 24, ShadowDepth = 4, Direction = 270, Opacity = 0.25, RenderingBias = System.Windows.Media.Effects.RenderingBias.Performance };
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
        _zoomButton.ToolTip = "Zoom (Ctrl+0: 100%, Ctrl+1: fit all)";
        _zoomButton.Click += () => ShowMenu(new[]
        {
            new MenuItemSpec(Glyph.Add, "Zoom in", () => _canvas.ZoomBy(1.25), Hint: "Ctrl +"),
            new MenuItemSpec(Glyph.Minus, "Zoom out", () => _canvas.ZoomBy(0.8), Hint: "Ctrl −"),
            new MenuItemSpec("", "Actual size (100%)", () => _canvas.ZoomTo(1), Hint: "Ctrl+0"),
            new MenuItemSpec(FitGlyph, "Fit all", _canvas.FitToContent, Hint: "Ctrl+1"),
            new MenuItemSpec(_s.ShowMinimap ? Glyph.Check : "", "Minimap", ToggleMinimap, Hint: "M"),
        }, _zoomButton);
        _fitButton = new GlassButton(FitGlyph, null, circle: true, glyphSize: 17) { Width = 48, Height = 48, MinWidth = 48, MinHeight = 48, Margin = new Thickness(6, 0, 0, 0) };
        _fitButton.ToolTip = "Fit all (Ctrl+1)";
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

        // Gallery view.
        _galleryView.Children.Add(new ScrollViewer { Content = _cards, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly });

        Body.Children.Add(_galleryView);
        Body.Children.Add(_boardView);
        _boardView.Visibility = Visibility.Collapsed;
        BuildChrome();

        LookChanged += () => { _canvas.ApplyLook(); BuildChrome(); SetActions(); _minimap.Render(); if (!_inBoard) _ = RefreshGallery(); };
        PreviewKeyDown += OnKey;
        PreviewKeyUp += (_, e) => { if (e.Key == Key.Space) _canvas.SetSpace(false); };
        Deactivated += (_, _) => _canvas.SetSpace(false);
        TitleText.Cursor = Cursors.Hand;
        TitleText.MouseLeftButtonUp += (_, _) => { if (_inBoard) _ = RenameCurrent(); };
        Closing += OnClosingWindow;
        SourceInitialized += (_, _) => HwndSource.FromHwnd(Hwnd)?.AddHook(SidewaysWheel);
        Closed += (_, _) => { _saveTimer.Stop(); WhiteboardApp.Windows.Remove(this); };
        // Starting to draw tucks the options card away.
        _canvas.AddHandler(PreviewStylusDownEvent, new StylusDownEventHandler((_, _) => HideOptions()), true);
        _canvas.AddHandler(PreviewTouchDownEvent, new EventHandler<TouchEventArgs>((_, _) => HideOptions()), true);
        _canvas.AddHandler(PreviewMouseDownEvent, new MouseButtonEventHandler((_, _) => HideOptions()), true);
        SetActions();
    }

    // ───────── modes ─────────

    /// <summary>Shows the gallery of boards (saving the open board first).</summary>
    public void ShowGallery()
    {
        LeaveBoard();
        _inBoard = false;
        _boardView.Visibility = Visibility.Collapsed;
        _galleryView.Visibility = Visibility.Visible;
        TitleText.Text = "Whiteboard";
        TitleText.FontSize = 30;
        Title = App.Name;
        SetActions();
        _ = RefreshGallery();
    }

    void ShowBoard()
    {
        _inBoard = true;
        _galleryView.Visibility = Visibility.Collapsed;
        _boardView.Visibility = Visibility.Visible;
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
    public void NewBoard(string? picture = null, BoardTemplate template = BoardTemplate.Blank)
    {
        LeaveBoard();
        var content = BoardTemplates.Build(template, DateTime.Today);
        var name = template == BoardTemplate.Blank ? "Untitled board" : BoardTemplates.All.First(t => t.Kind == template).Name;
        var doc = new BoardDoc { Name = name, Background = content.Background ?? _s.NewBoardBackground };
        BoardFormat.Upgrade(doc);
        var auto = Theme.ToHex(P.IsLight ? Colors.Black : Colors.White);
        foreach (var d in content.Items) { d.Layer = doc.Layers[0].Id; if (d.Color == "auto") d.Color = auto; }
        // Connectors under everything else.
        doc.Items = content.Items.Where(d => d.Kind == BoardItemKind.Connector).Concat(content.Items.Where(d => d.Kind != BoardItemKind.Connector)).ToList();
        _canvas.Load(doc, new StrokeCollection(), new Dictionary<string, byte[]>());
        _minimap.Render();
        BoardPath = BoardStore.NewPath();
        _dirty = _everEdited = content.Items.Count > 0;
        _canvas.Tool = content.Items.Count > 0 ? BoardTool.Select : BoardTool.Pen;
        ShowBoard();
        if (content.Items.Count > 0) RestartSave();
        if (picture is not null) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => _canvas.InsertImageFile(picture));
    }

    /// <summary>Opens a board file (in this window; another window that has it open is brought forward instead).</summary>
    public void OpenBoard(string path)
    {
        if (WhiteboardApp.WindowFor(path) is { } other && other != this) { other.Activate(); return; }
        LeaveBoard();
        LoadedBoard board;
        try { board = BoardStore.Load(path); }
        catch (Exception ex)
        {
            Log.Warn("Whiteboard open: " + ex.Message);
            Toast("That board couldn't be opened");
            ShowGallery();
            return;
        }
        _canvas.Load(board.Doc, board.Strokes, board.Images);
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, _minimap.Render);
        BoardPath = path;
        _dirty = _everEdited = false;
        _canvas.Tool = BoardTool.Pen;
        ShowBoard();
    }

    /// <summary>Saves and closes the open board; a new board that was never touched is simply dropped.</summary>
    void LeaveBoard()
    {
        if (BoardPath is null) return;
        _canvas.EndEdit();
        if (_canvas.IsEmpty && !_everEdited && !File.Exists(BoardPath)) { BoardPath = null; return; }
        if (_dirty || _everEdited) SaveNow();
        BoardPath = null;
        _options.Visibility = Visibility.Collapsed;
        if (_layersCard.Visibility == Visibility.Visible) ToggleLayers();
    }

    // ───────── saving ─────────

    void RestartSave()
    {
        if (BoardPath is null) return;
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    /// <summary>Saves the board in the background (writes are queued, never overlapping); <paramref name="wait"/> blocks until written.</summary>
    void SaveNow(bool wait = false)
    {
        _saveTimer.Stop();
        if (BoardPath is null) return;
        bool viewMoved = _canvas.TakeViewDirty();
        if (!_dirty && !(viewMoved && File.Exists(BoardPath))) return;
        if (_canvas.IsEmpty && !File.Exists(BoardPath) && !_everEdited) return;
        BoardSnapshot snap;
        try { snap = _canvas.Snapshot(BoardPath); }
        catch (Exception ex) { Log.Error("Whiteboard snapshot", ex); return; }
        _dirty = false;
        _saveChain = _saveChain.ContinueWith(_ => BoardStore.Write(snap), TaskScheduler.Default);
        if (wait) { try { _saveChain.Wait(TimeSpan.FromSeconds(10)); } catch { } }
    }

    /// <summary>Writes any pending changes now (before another window copies or renames this board's file).</summary>
    internal void Flush() => SaveNow(wait: true);

    void OnClosingWindow(object? sender, CancelEventArgs e)
    {
        _canvas.EndEdit();
        if (BoardPath is not null && (_dirty || _everEdited || File.Exists(BoardPath))) { _dirty |= _everEdited; SaveNow(wait: true); }
        else { try { _saveChain.Wait(TimeSpan.FromSeconds(10)); } catch { } }
    }

    // ───────── top bar ─────────

    void SetActions()
    {
        Actions.Children.Clear();
        Leading.Children.Clear();
        if (_inBoard)
        {
            var back = IconButton(Glyph.Back, "All boards", ShowGallery);
            back.Margin = new Thickness(0, 0, 10, 0);
            Leading.Children.Add(back);
            _undoButton = AddAction(Glyph.Undo, "Undo (Ctrl+Z)", () => _canvas.Undo.Undo());
            _redoButton = AddAction(Glyph.Redo, "Redo (Ctrl+Y)", () => _canvas.Undo.Redo());
            GlassButton? insert = null;
            insert = AddAction(Glyph.Add, "Insert", () => ShowInsertMenu(insert));
            _layersButton = AddAction(LayersGlyph, "Layers (L)", ToggleLayers);
            if (_layersCard.Visibility == Visibility.Visible) _layersButton.SetAccent(true);
            GlassButton? share = null;
            share = AddAction("", "Export and print", () => ShowMenu(new[]
            {
                new MenuItemSpec(Glyph.Document, "Export as PDF…", () => _ = ExportSheet(true), !_canvas.IsEmpty, Hint: "All, on screen or selection; one page or several"),
                new MenuItemSpec(Glyph.Picture, "Export as PNG…", () => _ = ExportSheet(false), !_canvas.IsEmpty, Hint: "Ctrl+E"),
                new MenuItemSpec(Glyph.Picture, "Export selection as PNG…", () => ExportPng(true), _canvas.HasSelection),
                new MenuItemSpec("\uE749", "Print…", Print, !_canvas.IsEmpty, Hint: "Ctrl+P"),
            }, share));
            GlassButton? more = null;
            more = AddAction(Glyph.More, "More", () => ShowMenu(BoardMenu(), more));
            UpdateUndo();
        }
        else
        {
            AddAction(Glyph.Add, "New board (Ctrl+N: blank)", () => _ = ChooseTemplate(insert: false));
            GlassButton? more = null;
            more = AddAction(Glyph.More, "More", () => ShowMenu(new[]
            {
                new MenuItemSpec(Glyph.FolderOpen, "Open a board file…", OpenFile),
                new MenuItemSpec(Glyph.NewWindow, "New window", () => WhiteboardApp.Open(null)),
                new MenuItemSpec(Glyph.FolderOpen, "Show boards folder", () => { try { System.Diagnostics.Process.Start("explorer.exe", BoardStore.Dir); } catch { } }),
            }.Concat(LookItems()).ToList(), more));
        }
    }

    List<MenuItemSpec> LookItems() =>
        LookMenuItems(_s.Look, look => { _s.Look = look; WhiteboardApp.SaveSettings(); foreach (var w in WhiteboardApp.Windows) w.SetLook(look); }, "Look: ");

    List<MenuItemSpec> BoardMenu()
    {
        var bg = _canvas.Doc.Background;
        MenuItemSpec Bg(BoardBackground b, string name) => new(bg == b ? Glyph.Check : "", "Background: " + name, () => SetBackground(b));
        return new List<MenuItemSpec>
        {
            new(Glyph.Rename, "Rename board…", () => _ = RenameCurrent()),
            new(Glyph.Add, "New board…", () => _ = ChooseTemplate(insert: false), Hint: "Ctrl+N: blank"),
            new(TemplateGlyph, "Insert template…", () => _ = ChooseTemplate(insert: true), Hint: "Planner, Kanban, mind map, flowchart"),
            Bg(BoardBackground.Plain, "Blank"), Bg(BoardBackground.Dots, "Dots"), Bg(BoardBackground.Grid, "Grid"), Bg(BoardBackground.Lines, "Lines"),
            new(_s.DrawWithFinger ? Glyph.Check : Glyph.Touch, "Draw with finger", ToggleFinger, Hint: _s.DrawWithFinger ? "On" : "Off: one finger pans"),
            new(Glyph.Settings, "Pen settings…", () => _ = PenSettingsSheet(), Hint: "Pressure, tilt, buttons"),
            new(_s.HoldToSnap ? Glyph.Check : "", "Hold to snap shapes", () => { _s.HoldToSnap = !_s.HoldToSnap; WhiteboardApp.SaveSettings(); }, Hint: _s.HoldToSnap ? "On" : "Off"),
            new(_s.SnapOnLift ? Glyph.Check : "", "Snap shapes when I lift the pen", () => { _s.SnapOnLift = !_s.SnapOnLift; WhiteboardApp.SaveSettings(); }, Hint: _s.SnapOnLift ? "On" : "Off"),
            new(Glyph.NewWindow, "New window", () => WhiteboardApp.Open(null)),
        }.Concat(LookItems()).ToList();
    }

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
        Toast(_s.DrawWithFinger ? "One finger draws, two fingers pan and zoom" : "One finger pans, the pen draws");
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

    // ───────── sideways touchpad swipes (WM_MOUSEHWHEEL, which WPF doesn't surface) ─────────

    const int WM_MOUSEHWHEEL = 0x020E;

    IntPtr SidewaysWheel(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WM_MOUSEHWHEEL || !_inBoard || Sheets.IsOpen || Menu.IsOpen) return IntPtr.Zero;
        try
        {
            var (x, y) = WheelScroll.PointFromLParam(lParam.ToInt64());
            var p = _canvas.PointFromScreen(new Point(x, y));
            if (!new Rect(_canvas.RenderSize).Contains(p) || _canvas.IsEditing) return IntPtr.Zero;
            // Positive: the fingers moved left, so show what's to the right.
            _canvas.PanBy(-WheelScroll.DeltaFromWParam(wParam.ToInt64()) * 0.8, 0);
            handled = true;
        }
        catch (InvalidOperationException) { }
        return IntPtr.Zero;
    }

    void UpdateZoom() => _zoomButton.Text = $"{Math.Round(_canvas.Zoom * 100)}%";

    // ───────── keyboard ─────────

    void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Handled || Sheets.IsOpen || Menu.IsOpen) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        bool ctrl = Keyboard.Modifiers == ModifierKeys.Control;
        if (ctrl && key == Key.N) { NewBoard(); e.Handled = true; return; }
        if (ctrl && key == Key.O) { OpenFile(); e.Handled = true; return; }
        if (!_inBoard) return;
        if (ctrl && key == Key.S) { _dirty = true; SaveNow(); Toast("Saved"); e.Handled = true; return; }
        if (ctrl && key == Key.P) { Print(); e.Handled = true; return; }
        if (ctrl && key == Key.E) { _ = ExportSheet(false); e.Handled = true; return; }
        if (key == Key.L && Keyboard.Modifiers == ModifierKeys.None && !_canvas.IsEditing && Keyboard.FocusedElement is not TextBox) { ToggleLayers(); e.Handled = true; return; }
        if (key == Key.M && Keyboard.Modifiers == ModifierKeys.None && !_canvas.IsEditing && Keyboard.FocusedElement is not TextBox) { ToggleMinimap(); e.Handled = true; return; }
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
                path = new System.Windows.Shapes.Path { Data = Geometry.Parse(vector), StrokeThickness = 1.7, Width = 22, Height = 22, Stretch = Stretch.Uniform, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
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
        Tool(BoardTool.Pen, "", null, "Pen (P)");
        Tool(BoardTool.Highlighter, "", null, "Highlighter (H)");
        Tool(BoardTool.Eraser, "", null, "Eraser (E)");
        Tool(BoardTool.Shape, null, Icons.Shapes, "Shapes (S)");
        Tool(BoardTool.Text, null, Icons.Text, "Text (T)");
        Tool(BoardTool.Sticky, "", null, "Sticky note (N)");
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
            if (path is not null) path.Stroke = on ? Theme.OnAccent : P.Text;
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
        if (setting != "auto") return new SolidColorBrush(Theme.Parse(setting, Colors.Black));
        // "Auto" is half black, half white.
        var g = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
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
                    BorderBrush = c == current ? Theme.AccentBrush : P.Line, BorderThickness = new Thickness(c == current ? 3 : 1),
                };
                var hit = new Border { Width = 48, Height = 48, Background = Brushes.Transparent, Child = dot, Cursor = Cursors.Hand, Focusable = true };
                AutomationProperties.SetName(hit, c == "auto" ? "Black or white (follows the look)" : "Colour " + c);
                var value = c;
                hit.MouseLeftButtonUp += (_, e) => { e.Handled = true; PickColor(value); };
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

        void SizeSlider(string label, double min, double max, double value, Action<double> set)
        {
            var row = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
            var t = Text($"{label}  {value:0}", 13, sub: true, FontWeights.SemiBold);
            t.Width = 120;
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
                SizeSlider("Size", 1, 40, _s.PenWidth, v => _s.PenWidth = v);
                if (tool == BoardTool.Pen)
                {
                    // Shape recognition: hold at the end of a stroke, snap every stroke when it's lifted, or off.
                    panel.Children.Add(Label("Snap to shapes"));
                    int mode = _s.SnapOnLift ? 1 : _s.HoldToSnap ? 0 : 2;
                    var snap = new ChoiceChips(new[] { "Hold at the end", "When I lift", "Off" }, mode);
                    snap.SelectionChanged += i => { _s.HoldToSnap = i == 0; _s.SnapOnLift = i == 1; WhiteboardApp.SaveSettings(); };
                    panel.Children.Add(snap);
                }
                else panel.Children.Add(Text("Draw a rough line, arrow, box, circle, ellipse, triangle or diamond: it becomes a clean one.", 13, sub: true, wrap: true));
                panel.Children.Add(PenSettingsButton());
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
                panel.Children.Add(Text("Draw a loop around things to select them, or tap one. Drag to move; drag the round handle to resize. Double-tap a note to type.", 14, sub: true, wrap: true));
                break;
            case BoardTool.Hand:
                panel.Children.Add(Text("Drag to move around. Pinch or Ctrl + scroll to zoom.", 14, sub: true, wrap: true));
                break;
        }
        _options.Child = panel;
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
            s.Children.Add(SheetHost.Header("Pen settings", "For pens with pressure and tilt (Surface Pen, Wacom and other Windows Ink pens). The mouse and fingers always draw at the chosen size."));
            void Label(string t) { var l = Ui.Text(t, 13, Theme.SubText, FontWeights.SemiBold); l.Margin = new Thickness(0, 14, 0, 4); s.Children.Add(l); }
            void Toggle(string title, string? detail, bool on, Action<bool> set)
            {
                var g = new DockPanel { Margin = new Thickness(0, 6, 0, 6), MinHeight = 44 };
                var sw = new ToggleSwitch(on);
                sw.Toggled += v => { set(v); WhiteboardApp.SaveSettings(); };
                AutomationProperties.SetName(sw, title);
                DockPanel.SetDock(sw, Dock.Right);
                g.Children.Add(sw);
                var st = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
                st.Children.Add(Ui.Text(title, 15, Theme.Text));
                if (detail is not null) st.Children.Add(Ui.Text(detail, 12, Theme.SubText, wrap: true));
                g.Children.Add(st);
                s.Children.Add(g);
            }
            Label("PRESSURE");
            Toggle("Pressure changes the line width", "Press harder for a thicker line.", _s.PenPressure, v => _s.PenPressure = v);
            var curveLabel = Ui.Text("", 13, Theme.SubText);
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
            var firm = Ui.Text("Firm", 12, Theme.SubText);
            DockPanel.SetDock(firm, Dock.Left);
            ends.Children.Add(firm);
            var light = Ui.Text("Light", 12, Theme.SubText);
            light.HorizontalAlignment = HorizontalAlignment.Right;
            ends.Children.Add(light);
            s.Children.Add(ends);
            Label("TILT");
            Toggle("Tilt effects", "Tilt the pen like a pencil: the line gets wider and, laid well over, lighter for shading. Tilting the highlighter lays a broader band. Only pens that report tilt.", _s.PenTilt, v => _s.PenTilt = v);
            Label("BUTTONS AND TOUCH");
            Toggle("Barrel button erases", "Hold the side button while drawing to erase (the eraser end of the pen always erases).", _s.BarrelButtonErases, v => _s.BarrelButtonErases = v);
            Toggle("Palm rejection", "Ignore touches while the pen is near the screen, so your hand can rest on it.", _s.PalmRejection, v => _s.PalmRejection = v);
            Toggle("Draw with finger", "Off: one finger pans and only the pen draws.", _s.DrawWithFinger, v => _s.DrawWithFinger = v);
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
            return new ScrollViewer { Content = s, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly };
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
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        GlassButton B(string glyph, string text, Action act, bool danger = false)
        {
            var b = new GlassButton(glyph, text, danger: danger, glyphSize: 16) { MinHeight = 48, Margin = new Thickness(2, 0, 2, 0), BorderThickness = new Thickness(0) };
            b.Padding = new Thickness(12, 0, 14, 0);
            b.SetRest(Brushes.Transparent);
            if (!danger) b.SetForeground(P.Text);
            b.Click += act;
            row.Children.Add(b);
            return b;
        }
        _toTextButton = B("\uE8D2", "To text", () => _ = _canvas.ConvertInkToText());
        _toTextButton.ToolTip = "Turn the selected handwriting into text";
        AddSelectionExtras((g, t, a, d) => B(g, t, a, d));
        _openLinkButton = B(Glyph.Globe, "Open", () => { if (_canvas.SelectedLink?.Data.Url is { } u) OpenLink(u); });
        _openLinkButton.ToolTip = "Open the link";
        B(Glyph.Copy, "Copy", () => _canvas.CopySelection());
        B(Glyph.Add, "Duplicate", _canvas.DuplicateSelection);
        B(Glyph.Delete, "Delete", _canvas.DeleteSelection, danger: true);
        GlassButton? more = null;
        more = B(Glyph.More, "", () => ShowMenu(new[]
        {
            new MenuItemSpec("", "Cut", () => _canvas.CopySelection(cut: true), Hint: "Ctrl+X"),
            new MenuItemSpec("", "Colour…", () => { _canvas.Tool = BoardTool.Select; if (_options.Visibility != Visibility.Visible) ToggleOptions(); }),
            new MenuItemSpec("", "Bring to front", () => _canvas.Arrange(true), _canvas.SelectedItems.Count > 0),
            new MenuItemSpec("", "Send to back", () => _canvas.Arrange(false), _canvas.SelectedItems.Count > 0),
            new MenuItemSpec(ConnectGlyph, "Connect the two", () => _canvas.ConnectSelection(), _canvas.SelectedItems.Count(i => !i.IsConnector) == 2),
            new MenuItemSpec(BranchGlyph, "Add a branch", _canvas.AddBranch, _canvas.SelectedItems.Count(i => !i.IsConnector) == 1),
            new MenuItemSpec(LayersGlyph, "Move to layer…", () => MoveToLayerMenu(more)),
            new MenuItemSpec(Glyph.Picture, "Export selection as PNG…", () => ExportPng(true)),
        }, more));
        more.Text = null;
        more.Padding = new Thickness(0);
        more.Width = 48;
        _selBar.Child = row;
        _selBar.CornerRadius = new CornerRadius(26);
        _selBar.Padding = new Thickness(4);
        _selBar.BorderThickness = new Thickness(1);
    }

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
        _selBar.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = _selBar.DesiredSize;
        double w = _chrome.ActualWidth, h = _chrome.ActualHeight;
        double x = Math.Clamp(r.X + r.Width / 2 - size.Width / 2, 8, Math.Max(8, w - size.Width - 8));
        double y = r.Top - size.Height - 18;
        if (y < 56) y = r.Bottom + 28;
        y = Math.Clamp(y, 56, Math.Max(56, h - size.Height - 100));
        Canvas.SetLeft(_selBar, x);
        Canvas.SetTop(_selBar, y);
    }

    void ShowCanvasMenu()
    {
        ShowMenu(new[]
        {
            new MenuItemSpec("", "Paste", _canvas.Paste, Hint: "Ctrl+V"),
            new MenuItemSpec("", "Select all", _canvas.SelectAll, !_canvas.IsEmpty, Hint: "Ctrl+A"),
            new MenuItemSpec(Glyph.Picture, "Insert picture…", InsertPicture),
            new MenuItemSpec("", "Fit to content", _canvas.FitToContent, Hint: "Ctrl+1"),
        }, null);
    }

    // ───────── files ─────────

    IntPtr Hwnd => new WindowInteropHelper(this).Handle;

    void InsertPicture()
    {
        var dlg = new Arctolite.UI.ArctolitePicker.OpenFileDialog { Filter = "Pictures|*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.tif;*.tiff;*.webp|All files|*.*", Multiselect = true, Title = "Insert picture" };
        if (dlg.ShowDialog(this) != true) return;
        foreach (var f in dlg.FileNames) _canvas.InsertImageFile(f);
    }

    void OpenFile()
    {
        var dlg = new Arctolite.UI.ArctolitePicker.OpenFileDialog { Filter = "Whiteboards (*.arcboard)|*.arcboard", Title = "Open a board", InitialDirectory = BoardStore.Dir };
        if (dlg.ShowDialog(this) != true) return;
        OpenBoard(dlg.FileName);
    }

    static string SafeName(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        return string.IsNullOrWhiteSpace(name) ? "Board" : name.Trim();
    }

    void ExportPng(bool selection)
    {
        _canvas.EndEdit();
        var area = selection ? _canvas.SelectionBounds() : _canvas.ContentBounds();
        if (area.IsEmpty) { Toast(selection ? "Select something first" : "This board is empty"); return; }
        area.Inflate(selection ? 16 : 40, selection ? 16 : 40);
        var items = selection ? _canvas.SelectedItems.ToList() : _canvas.Items.ToList();
        var strokes = selection ? _canvas.SelectedStrokes : _canvas.Strokes;
        var dlg = new Arctolite.UI.ArctolitePicker.SaveFileDialog { Filter = "PNG picture (*.png)|*.png", FileName = SafeName(_canvas.Doc.Name) + ".png", AddExtension = true };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            var bmp = BoardRenderer.Render(area, 2, _canvas.BoardColor, items, strokes, false, _canvas.Doc.Layers);
            if (bmp is null) { Toast("Nothing to export"); return; }
            File.WriteAllBytes(dlg.FileName, BoardStore.EncodePng(bmp));
            Toast("Exported " + Path.GetFileName(dlg.FileName));
        }
        catch (Exception ex) { Log.Warn("Whiteboard export: " + ex.Message); Toast("Couldn't export: " + ex.Message); }
    }

    /// <summary>Prints the whole board on one page, on white (pick "Microsoft Print to PDF" for a PDF).</summary>
    void Print()
    {
        _canvas.EndEdit();
        var area = _canvas.ContentBounds();
        if (area.IsEmpty) { Toast("This board is empty"); return; }
        area.Inflate(20, 20);
        try
        {
            var dlg = new PrintDialog();
            if (dlg.ShowDialog() != true) return;
            double pw = dlg.PrintableAreaWidth, ph = dlg.PrintableAreaHeight, margin = 36;
            if (pw <= margin * 2 || ph <= margin * 2) return;
            double scale = Math.Min((pw - 2 * margin) / area.Width, (ph - 2 * margin) / area.Height);
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, pw, ph));
                double ox = (pw - area.Width * scale) / 2 - area.X * scale, oy = (ph - area.Height * scale) / 2 - area.Y * scale;
                dc.PushTransform(new MatrixTransform(scale, 0, 0, scale, ox, oy));
                BoardRenderer.Draw(dc, _canvas.Items, _canvas.Strokes, true, _canvas.Doc.Layers);
                dc.Pop();
            }
            dlg.PrintVisual(dv, _canvas.Doc.Name);
        }
        catch (Exception ex) { Log.Warn("Whiteboard print: " + ex.Message); Toast("Couldn't print: " + ex.Message); }
    }

    // ───────── gallery ─────────

    int _galleryVersion;

    async Task RefreshGallery()
    {
        int version = ++_galleryVersion;
        // Let a save that's still being written finish first, so its thumbnail is fresh.
        try { await _saveChain; } catch { }
        var boards = await BoardStore.ListAsync();
        if (version != _galleryVersion || _inBoard) return;
        _cards.Children.Clear();
        _cards.Children.Add(NewCard());
        foreach (var b in boards) _cards.Children.Add(BoardCard(b));
        if (boards.Count == 0)
        {
            var hint = Text("No boards yet. Tap New board to start drawing — with a pen, your finger or the mouse.", 16, sub: true, wrap: true);
            hint.Width = 300;
            hint.Margin = new Thickness(16, 60, 0, 0);
            hint.VerticalAlignment = VerticalAlignment.Top;
            _cards.Children.Add(hint);
        }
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
        card.MouseLeftButtonUp += (_, e) => { e.Handled = true; _ = ChooseTemplate(insert: false); };
        card.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space) { e.Handled = true; _ = ChooseTemplate(insert: false); } };
        card.Margin = new Thickness(0);
        return new GlowFrame(card, 18) { Margin = new Thickness(8) };
    }

    Border BoardCard(BoardListing b)
    {
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(ThumbH) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var thumb = new Border { CornerRadius = new CornerRadius(18, 18, 0, 0), Background = P.CardHover, ClipToBounds = true };
        if (b.Thumb is not null) thumb.Background = new ImageBrush(b.Thumb) { Stretch = Stretch.UniformToFill };
        else thumb.Child = Ui.Icon("", 34, P.SubText);
        grid.Children.Add(thumb);
        var info = new DockPanel { Margin = new Thickness(14, 8, 6, 8) };
        GlassButton? more = null;
        more = IconButton(Glyph.More, "Options for " + b.Name, () => ShowMenu(CardMenu(b), more), 44);
        DockPanel.SetDock(more, Dock.Right);
        info.Children.Add(more);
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
        card.MouseLeftButtonUp += (_, e) => { e.Handled = true; OpenBoard(b.Path); };
        card.MouseRightButtonUp += (_, e) => { e.Handled = true; ShowMenu(CardMenu(b), null, b.Name); };
        card.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space) { e.Handled = true; OpenBoard(b.Path); } };
        return card;
    }

    List<MenuItemSpec> CardMenu(BoardListing b) => new()
    {
        new(Glyph.Open, "Open", () => OpenBoard(b.Path)),
        new(Glyph.NewWindow, "Open in new window", () => WhiteboardApp.Open(b.Path)),
        new(Glyph.Rename, "Rename…", () => _ = RenameCard(b)),
        new(Glyph.Copy, "Duplicate", () => DuplicateCard(b)),
        new(Glyph.Delete, "Delete…", () => _ = DeleteCard(b), Danger: true),
    };

    async Task RenameCard(BoardListing b)
    {
        var name = await Sheets.Prompt("Rename board", "Board name", b.Name);
        if (string.IsNullOrWhiteSpace(name)) return;
        try
        {
            if (WhiteboardApp.WindowFor(b.Path) is { } w) w.RenameOpen(name.Trim());
            else BoardStore.Rename(b.Path, name.Trim());
        }
        catch (Exception ex) { Toast("Couldn't rename: " + ex.Message); }
        await Task.Delay(150);
        await RefreshGallery();
    }

    void DuplicateCard(BoardListing b)
    {
        try
        {
            WhiteboardApp.WindowFor(b.Path)?.Flush();
            BoardStore.Duplicate(b.Path, b.Name + " copy");
        }
        catch (Exception ex) { Toast("Couldn't duplicate: " + ex.Message); }
        _ = RefreshGallery();
    }

    async Task DeleteCard(BoardListing b)
    {
        if (WhiteboardApp.WindowFor(b.Path) is not null) { Toast("That board is open in another window"); return; }
        if (!await Sheets.Confirm($"Delete “{b.Name}”?", "The board goes to the Recycle Bin.", "Delete", danger: true)) return;
        await FileOps.RecycleAsync(new[] { b.Path }, Hwnd);
        await RefreshGallery();
    }
}
