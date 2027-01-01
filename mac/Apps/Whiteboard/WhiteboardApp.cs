using Arctolite.Core.Apps.Whiteboard;
using Arctolite.Services;

namespace Arctolite.UI.Whiteboard;

/// <summary>Arctolite Whiteboard's settings (settings.json in its data folder), shared by all its windows.</summary>
public sealed class WhiteboardSettings 
{
    public AppLook Look { get; set; } = AppLook.Auto;
    /// <summary>"auto" = black on a light board, white on a dark one; otherwise "#AARRGGBB".</summary>
    public string PenColor { get; set; } = "auto";
    public double PenWidth { get; set; } = 4;
    public string HighlighterColor { get; set; } = "#FFFFD60A";
    public double HighlighterWidth { get; set; } = 22;
    public string StickyColor { get; set; } = "#FFFFE066";
    /// <summary>True: the eraser removes only what it touches; false: whole strokes.</summary>
    public bool EraserPartial { get; set; } = true;
    public double EraserSize { get; set; } = 30;
    /// <summary>One finger draws. Turned off by itself (once) the first time a pen is used, like on an iPad.</summary>
    public bool DrawWithFinger { get; set; } = true;
    public bool PenAutoSwitched { get; set; }
    /// <summary>Draw a shape and hold still: it snaps to a clean line, arrow, box, circle or triangle.</summary>
    public bool HoldToSnap { get; set; } = true;
    /// <summary>Every pen stroke that looks like a shape snaps to it when it's finished (no need to hold).</summary>
    public bool SnapOnLift { get; set; }
    /// <summary>Web links get a picture of the page (taken by opening it once, off screen); off until you turn it on.</summary>
    public bool WebSnippetPicture { get; set; }
    /// <summary>New boards start blank; dots, grid or lines are a choice in the board menu.</summary>
    public BoardBackground NewBoardBackground { get; set; } = BoardBackground.Plain;
    /// <summary>The one-time move of people still on the old default (dots) to a blank background has been done.</summary>
    public bool PlainBackgroundMigrated { get; set; }
    /// <summary>You picked a background yourself (so the old default isn't "never changed").</summary>
    public bool BackgroundChosen { get; set; }
    /// <summary>Pen pressure changes the line's width.</summary>
    public bool PenPressure { get; set; } = true;
    /// <summary>The pressure curve: 0 = press hard for thick lines, 50 = linear, 100 = a light touch is enough.</summary>
    public double PressureSensitivity { get; set; } = PenDynamics.DefaultSensitivity;
    /// <summary>Tilting the pen widens and shades its line (and broadens the highlighter), when the pen reports tilt.</summary>
    public bool PenTilt { get; set; } = true;
    /// <summary>Holding the pen's barrel (side) button erases, like the eraser end.</summary>
    public bool BarrelButtonErases { get; set; } = true;
    /// <summary>Palm rejection: touches are ignored while the pen is near the screen.</summary>
    public bool PalmRejection { get; set; } = true;
    /// <summary>The minimap card (top right of a board) is shown.</summary>
    public bool ShowMinimap { get; set; }
    /// <summary>What the shape tool puts on the board: "box", "rounded", "ellipse", "diamond", "line", "pointer" (a line with an arrow) or one of the shape list; null: it tidies what you draw.</summary>
    public string? ShapeToPlace { get; set; }
    /// <summary>Things snap to each other while they're moved.</summary>
    public bool Snap { get; set; } = true;
    /// <summary>The gallery's folders, and which boards (by file name) are in one or are favourites.</summary>
    public List<string> Folders { get; set; } = new();
    public Dictionary<string, BoardPlace> Places { get; set; } = new();
    public bool SortByName { get; set; }
    /// <summary>Colours picked with the custom colour picker (newest first, at most 6).</summary>
    public List<string> CustomColors { get; set; } = new();
}

/// <summary>Where a board is in the gallery.</summary>
public sealed class BoardPlace { public string? Folder { get; set; } public bool Favorite { get; set; } }

/// <summary>
/// Arctolite Whiteboard: an endless board for pen and touch (with ink, notes, shapes and pictures) with a gallery
/// of boards. Each window shows the gallery or one board; a board is only ever open in one window.
/// </summary>
public static class WhiteboardApp
{
    public static ArctoliteAppInfo Info => ArctoliteApps.Get("whiteboard");

    static WhiteboardSettings? _settings;
    public static WhiteboardSettings Settings => _settings ??= Migrate(AppHost.Load<WhiteboardSettings>(Info));

    /// <summary>
    /// Dots used to be the default background for new boards. Anyone who never picked a background moves to the new
    /// blank default, once (boards already made keep the background they were saved with).
    /// </summary>
    static WhiteboardSettings Migrate(WhiteboardSettings s)
    {
        if (s.PlainBackgroundMigrated) return s;
        if (!s.BackgroundChosen && s.NewBoardBackground == BoardBackground.Dots) s.NewBoardBackground = BoardBackground.Plain;
        s.PlainBackgroundMigrated = true;
        try { AppHost.Save(Info, s); } catch { }
        return s;
    }
    public static void SaveSettings() => AppHost.Save(Info, Settings);

    internal static readonly List<WhiteboardWindow> Windows = new();
    /// <summary>The window in front (the menu bar works on it).</summary>
    internal static WhiteboardWindow? Front { get; set; }

    /// <summary>The window that has this board open, if any.</summary>
    internal static WhiteboardWindow? WindowFor(string path) =>
        Windows.FirstOrDefault(w => w.BoardPath is { } p && string.Equals(Path.GetFullPath(p), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase));

    /// <summary>The app's first window: the gallery.</summary>
    internal static WhiteboardWindow First() { var w = Front = new WhiteboardWindow(); w.ShowGallery(); return w; }

    /// <summary>Files opened with the app: a board opens in the front window (or its own, when that one has a board), pictures start a new board.</summary>
    internal static void OpenFiles(IReadOnlyList<string> files)
    {
        foreach (var b in files.Where(f => Path.GetExtension(f).Equals(BoardStore.Extension, StringComparison.OrdinalIgnoreCase)).Take(8)) Open(b);
        var pictures = files.Where(BoardCanvas.IsImageFile).ToList();
        if (pictures.Count > 0) { if (Front is { BoardPath: null } w) w.NewBoard(pictures); else Open(null)?.NewBoard(pictures); }
        else if (files.Count > 0 && !files.Any(f => Path.GetExtension(f).Equals(BoardStore.Extension, StringComparison.OrdinalIgnoreCase))) Front?.Toast("Whiteboard can't open that file");
    }

    /// <summary>Opens a board in a window of its own (or the one that has it, or an empty front window); null: a new window with the gallery.</summary>
    internal static WhiteboardWindow? Open(string? board)
    {
        if (board is not null && WindowFor(board) is { } open) { open.Activate(); return open; }
        if (board is not null && Front is { BoardPath: null } free) { _ = free.OpenBoard(board); free.Activate(); return free; }
        return NewWindow(board);
    }

    internal static WhiteboardWindow NewWindow(string? board)
    {
        var w = new WhiteboardWindow();
        if (!MacApp.Headless)
        {
            var m = new NativeMenu(); FillMenus(m); NativeMenu.SetMenu(w, m);
            // A little below and to the right of the one in front, not exactly on it.
            if (Front is { } f) w.Opened += (_, _) => w.Position = f.Position + new PixelVector(32, 32);
        }
        w.ShowGallery();
        w.Show();
        Front = w;
        if (board is not null) _ = w.OpenBoard(board);
        w.Activate();
        return w;
    }

    /// <summary>A window closes: when it was the app's main one and others are open, the app goes on with one of those.</summary>
    internal static void HandOver(WhiteboardWindow closing)
    {
        if (Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime d && d.MainWindow == closing && Windows.FirstOrDefault(w => w != closing) is { } next) d.MainWindow = next;
    }

    /// <summary>The menu bar: what the app's buttons do, for whichever window is in front.</summary>
    internal static void FillMenus(NativeMenu bar)
    {
        static KeyGesture K(Key k, KeyModifiers m = KeyModifiers.Meta) => new(k, m);
        void Add(string title, params (string Text, Action<WhiteboardWindow> Act, KeyGesture? Key)[] items)
        {
            var m = new NativeMenu();
            foreach (var (text, act, key) in items)
            {
                if (text == "-") { m.Items.Add(new NativeMenuItemSeparator()); continue; }
                var i = new NativeMenuItem(text) { Gesture = key };
                i.Click += (_, _) => { if (Front is { } w) act(w); };
                m.Items.Add(i);
            }
            bar.Items.Add(new NativeMenuItem(title) { Menu = m });
        }
        Action<WhiteboardWindow> B(Action<WhiteboardWindow> act) => w => w.MenuInBoard(act);
        // (Undo, copy and paste have no keys here: they would be taken from a text that's being typed.)
        Add("File", ("New Board", w => w.MenuNew(), K(Key.N)), ("New Window", _ => NewWindow(null), K(Key.N, KeyModifiers.Meta | KeyModifiers.Shift)), ("Open…", w => w.MenuOpen(), K(Key.O)), ("All Boards", B(w => w.ShowGallery()), null), ("-", _ => { }, null),
            ("Save", B(w => w.MenuSave()), K(Key.S)), ("Export…", B(w => w.MenuExport()), K(Key.E)), ("Print…", B(w => w.MenuPrint()), K(Key.P)), ("-", _ => { }, null), ("Close", w => w.Close(), K(Key.W)));
        Add("Edit", ("Undo", B(w => w.Board.Undo.Undo()), null), ("Redo", B(w => w.Board.Undo.Redo()), null), ("-", _ => { }, null), ("Cut", B(w => w.Board.CopySelection(cut: true)), null), ("Copy", B(w => w.Board.CopySelection()), null), ("Paste", B(w => _ = w.Board.Paste()), null), ("Duplicate", B(w => w.Board.DuplicateSelection()), null), ("Select All", B(w => w.Board.SelectAll()), null), ("-", _ => { }, null), ("Find…", w => w.MenuFind(), K(Key.F)), ("-", _ => { }, null), ("Group", B(w => w.Board.GroupSelection()), null), ("Ungroup", B(w => w.Board.Ungroup()), null), ("Lock or Unlock", B(w => w.Board.LockSelection(!w.Board.Frozen)), null), ("Copy Look", B(w => w.Board.CopyStyle()), null), ("Paste Look", B(w => w.Board.PasteStyle()), null));
        Add("Insert", ("Picture…", B(w => w.MenuInsertPicture()), null), ("PDF Pages…", B(w => w.MenuInsertPdf()), null), ("Web Link…", B(w => w.MenuInsertLink()), null), ("Table…", B(w => w.MenuTable()), null), ("My Things…", B(w => w.MenuThings()), null), ("Template…", B(w => w.MenuTemplate()), null));
        Add("View", ("Actual Size", B(w => w.Board.ZoomTo(1)), null), ("Fit All", B(w => w.Board.FitToContent()), null), ("Zoom In", B(w => w.Board.ZoomBy(1.25)), null), ("Zoom Out", B(w => w.Board.ZoomBy(0.8)), null), ("-", _ => { }, null), ("Scenes", B(w => w.MenuScenes()), null), ("Present", B(w => w.Present(0)), K(Key.Enter, KeyModifiers.Meta | KeyModifiers.Alt)), ("Full Screen", w => w.ToggleFullScreen(), K(Key.F, KeyModifiers.Meta | KeyModifiers.Control)));
    }
}
