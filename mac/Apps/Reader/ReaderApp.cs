using System.Globalization;

namespace Arctolite.UI.Apps.Reader;

/// <summary>Arctolite Reader: PDFs, ePub, Kindle (MOBI/AZW3, no DRM) and FB2 books, comics, text and Markdown, like Apple Books.</summary>
public static class ReaderApp
{
    public static ArctoliteAppInfo Info => ArctoliteApps.Get("reader"); static ReaderSettings? _s;
    /// <summary>One for all windows, so two of them never write over each other's choices.</summary>
    public static ReaderSettings Settings { get { if (_s is null) { _s = AppHost.Load<ReaderSettings>(Info); if (_s.Migrate()) AppHost.Save(Info, _s); } return _s; } }
    internal static void Forget() { _s = null; ReaderLibrary.Forget(); ReadingLog.Forget(); }
    public static ReaderWindow? Front { get; internal set; }
    /// <summary>"book.pdf#page=4" from the command line (Arctolite AI's page links): opened with the first window.</summary>
    internal static string? Asked { get; set; }

    /// <summary>A path with a page after it, taken apart; only when the whole isn't itself a file.</summary>
    internal static (string Path, int? Page) Split(string arg, Func<string, bool> exists)
    {
        if (exists(arg)) return (arg, null); int hash = arg.LastIndexOf("#page=", StringComparison.OrdinalIgnoreCase);
        return hash > 0 && int.TryParse(arg.AsSpan(hash + 6), NumberStyles.None, CultureInfo.InvariantCulture, out int p) && p > 0 ? (arg[..hash], p) : (arg, null);
    }

    /// <summary>Files from Finder or the Dock: the first in a window that shows the shelf (or a new one), the others in windows of their own; many just go on the shelf.</summary>
    internal static async void OpenFiles(IReadOnlyList<string> files)
    {
        var books = files.Where(f => ReaderLibrary.KindOf(Split(f, File.Exists).Path) is not null).ToList(); foreach (var other in files.Except(books)) Front?.OpenPath(other);
        if (books.Count > 4) { int n = 0; foreach (var b in books) if (await ReaderLibrary.Shared.AddAsync(b) is not null) n++; Front?.Toast($"{n} books are on the shelf"); return; } foreach (var b in books) Open(b);
    }
    public static void Open(string path)
    {
        var w = ReaderWindow.All.FirstOrDefault(w => w.Reading is { } b && b.Path == Path.GetFullPath(Split(path, File.Exists).Path)) ?? ReaderWindow.All.FirstOrDefault(w => !w.IsReading && !w.Opening) ?? NewWindow(); w.BringForward(); w.OpenPath(path);
    }
    public static ReaderWindow NewWindow() { var before = Front; var w = (ReaderWindow)MacApp.Another(); if (before is not null && !MacApp.Headless) w.Position = before.Position + new PixelVector(32, 32); w.Activate(); return Front = w; }

    static MenuBar? _bar;
    /// <summary>The menu bar: what the buttons do, for the window in front.</summary>
    internal static MenuBar Bar => _bar ??= Make(); static MenuBar Make()
    {
        const KeyModifiers C = KeyModifiers.Meta, S = KeyModifiers.Shift, O = KeyModifiers.Alt, T = KeyModifiers.Control; // (With a sheet in front nothing behind it may happen; copying goes to a text that's being typed first.)
        Action W(Action<ReaderWindow> act) => () => { if (Front is { } w && !w.SheetOpen) act(w); }; Action E(Action<TextBox> box, Action<ReaderWindow> act) => () => { if (Front is not { } w) return; if (w.FocusManager?.GetFocusedElement() is TextBox t) box(t); else if (!w.SheetOpen) act(w); }; BarItem Line() => new("-", null); BarItem I(string text, Action<ReaderWindow> act, Key k = Key.None, KeyModifiers m = default) => new(text, W(act), k, m);
        return new MenuBar()
            .Add("File", new BarItem("New Window", () => NewWindow(), Key.N, C), I("Add Books…", w => w.AddBooks(), Key.O, C), I("Add a Folder…", w => w.AddFolder(), Key.O, C | S), Line(), I("Show in Finder", w => w.Reveal(), Key.R, C | S), I("Print…", w => w.Print(), Key.P, C), Line(), I("Back to the Library", w => w.CloseBook(), Key.L, C | S), I("Close Window", w => w.Close(), Key.W, C))
            .Add("Edit", new BarItem("Copy", E(t => t.Copy(), w => w.CopySelection()), Key.C, C), new BarItem("Select Page", E(t => t.SelectAll(), w => w.SelectAll()), Key.A, C), Line(), I("Look Up", w => w.LookUp(), Key.D, C | T), I("Highlight", w => w.HighlightNow(), Key.H, C | T), I("Highlight with a Note…", w => w.NoteNow(), Key.N, C | T), Line(), I("Find…", w => w.FindOnShelf(), Key.F, C), I("Find Next", w => w.NextHit(1), Key.G, C), I("Find Previous", w => w.NextHit(-1), Key.G, C | S))
            .Add("View", I("Appearance…", w => w.ShowAppearance(), Key.T, C | O), I("Contents, Bookmarks and Highlights", w => w.ShowContents(), Key.T, C), Line(), I("Bigger", w => w.Bigger(1), Key.OemPlus, C), I("Smaller", w => w.Bigger(-1), Key.OemMinus, C), I("Actual Size", w => w.SizeBack(), Key.D0, C), Line(), I("Scrolling", w => w.SetLayout(0), Key.D1, C), I("Single Page", w => w.SetLayout(1), Key.D2, C), I("Two Pages", w => w.SetLayout(2), Key.D3, C), Line(), I("Guided View (Comics)", w => w.ToggleGuided()), I("Start or Stop Auto-scroll", w => w.ToggleAuto()), Line(), I("Full Screen", w => w.ToggleFullScreen(), Key.F, C | T))
            .Add("Go", I("Next Page", w => w.Turn(1)), I("Previous Page", w => w.Turn(-1)), I("Beginning", w => w.GoToEnd(0)), I("End", w => w.GoToEnd(1)), I("Go to Page…", w => w.AskPage(), Key.G, C | O), Line(), I("Back to Where You Were", w => w.GoBack(), Key.OemOpenBrackets, C), Line(), I("Bookmark This Page", w => w.ToggleBookmark(), Key.D, C))
            .Add("Speech", I("Read Aloud", w => w.ReadAloudNow(), Key.S, C | O), I("Pause or Go On", w => w.Aloud?.Toggle()), I("Next Sentence", w => w.Aloud?.Skip(1)), I("Previous Sentence", w => w.Aloud?.Skip(-1)), I("Stop Reading", w => w.Aloud?.Stop()));
    }
}
