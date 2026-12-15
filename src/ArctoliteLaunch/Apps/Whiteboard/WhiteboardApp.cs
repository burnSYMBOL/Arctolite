using System.IO;
using Arctolite.Core.Apps.Whiteboard;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Whiteboard;

/// <summary>Arctolite Whiteboard's settings (settings.json in its data folder), shared by all its windows.</summary>
public sealed class WhiteboardSettings : IAppLookSettings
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
    /// <summary>Web links get a picture of the page (taken by opening it once, off screen).</summary>
    public bool WebSnippetPicture { get; set; } = true;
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
    /// <summary>Colours picked with the custom colour picker (newest first, at most 6).</summary>
    public List<string> CustomColors { get; set; } = new();
}

/// <summary>
/// Arctolite Whiteboard: an endless board for pen and touch (like Freeform / Microsoft Whiteboard) with a gallery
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

    /// <summary>The window that has this board open, if any.</summary>
    internal static WhiteboardWindow? WindowFor(string path) =>
        Windows.FirstOrDefault(w => w.BoardPath is { } p && string.Equals(Path.GetFullPath(p), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Opens a window (inside Arctolite). An .arcboard file opens that
    /// board, a picture starts a new board with it, nothing shows the gallery.
    /// </summary>
    public static void Open(string? arg)
    {
        if (arg is not null && File.Exists(arg) && string.Equals(Path.GetExtension(arg), BoardStore.Extension, StringComparison.OrdinalIgnoreCase))
        {
            if (WindowFor(arg) is { } open) { open.Activate(); return; }
            var w = new WhiteboardWindow();
            w.Show();
            w.OpenBoard(arg);
            w.Activate();
            return;
        }
        var win = new WhiteboardWindow();
        win.Show();
        if (arg is not null && File.Exists(arg) && BoardCanvas.IsImageFile(arg)) win.NewBoard(arg);
        else
        {
            win.ShowGallery();
            if (!string.IsNullOrEmpty(arg)) win.Toast("Whiteboard can't open that file");
        }
        win.Activate();
    }
}
