namespace Arctolite.UI;

// NO WPF in this file: it's linked into the tests.
// The interactive tutorial's rules (see CoachTutorial): which steps there are, which are skipped on this PC, what the
// user does to finish each one, when it waits for something to close, and where its bubble goes.

/// <summary>The tutorial's steps, in order.</summary>
public enum TutorialStepId
{
    Welcome, SwipePages, AppLibrary, MakeFolder, OpenFolder, AppMenu, ChangeIcon, WidgetHold, AddWidget,
    ControlCenter, Search, Edges, AIIsland, Settings, Done,
}

/// <summary>Something the user did on the real home screen; a step is finished by one of these (or by Next).</summary>
public enum TutorialSignal
{
    PageChanged, LibraryShown, FolderOpened, FolderMade, AppMenuOpened, IconSheetOpened, WidgetCustomizeOpened,
    AddOpened, CenterOpened, SearchOpened, EdgeActionRan, AIIslandOpened, SettingsOpened,
}

/// <summary>The part of the home screen a step points at (spotlit, with a pulsing ring).</summary>
public enum TutorialTarget { None, HomePages, FolderTile, AppTile, AppMenu, Widget, AddButton, StatusArea, SearchBar, SettingsButton }

/// <summary>Where Home should be when a step starts (only changed when it's somewhere the step can't be done).</summary>
public enum TutorialStart
{
    /// <summary>Wherever it is.</summary>
    Stay,
    /// <summary>A Home page (from the App Library: the first page), where the apps, folders and widgets are.</summary>
    HomePage,
    /// <summary>From the App Library: the last Home page, one swipe away from it.</summary>
    LastHomePage,
}

/// <summary>Things open over Home. While one is open that the current step doesn't use, the tutorial waits.</summary>
[Flags]
public enum TutorialOverlay
{
    None = 0, Menu = 1, Sheet = 2, Settings = 4, Folder = 8, Search = 16, Center = 32, Flyout = 64, Editing = 128,
}

/// <summary>One step: its words, what it points at, and what finishes it (null: only Next).</summary>
public sealed record TutorialStep(
    TutorialStepId Id, string Title, string Body, TutorialTarget Target, TutorialSignal? CompletedBy,
    TutorialStart Start = TutorialStart.Stay, TutorialOverlay Allows = TutorialOverlay.None);

/// <summary>What this PC's Home has, so steps for things that aren't there are skipped.</summary>
public sealed record TutorialFeatures
{
    /// <summary>More than one place to swipe to (two Home pages, or a page and the App Library).</summary>
    public bool MorePages { get; init; } = true;
    public bool AppLibrary { get; init; } = true;
    public bool HasFolder { get; init; }
    /// <summary>Apps on Home (at least one; two to make a folder).</summary>
    public int Apps { get; init; } = 2;
    public bool HasWidgets { get; init; } = true;
    public bool AddButton { get; init; } = true;
    /// <summary>The Wi-Fi, Bluetooth and battery area (it opens Arctolite Center) is in the top bar.</summary>
    public bool StatusArea { get; init; } = true;
    public bool Edges { get; init; } = true;
    public bool AI { get; init; } = true;
    public bool SettingsButton { get; init; } = true;
}

public static class TutorialSteps
{
    /// <summary>Every step, in order (<see cref="For"/> leaves out what this PC hasn't got).</summary>
    public static IReadOnlyList<TutorialStep> All(string name) => new List<TutorialStep>
    {
        new(TutorialStepId.Welcome, $"Let's try {name}",
            "A quick hands-on tour of your real home screen. Each step shows itself first, then you can try it, or tap Next. Anything the tour changes is put back when it ends. Skip ends it any time.",
            TutorialTarget.None, null),
        new(TutorialStepId.SwipePages, "Swipe between pages",
            "Swipe left on the apps (or drag them with the mouse, or swipe sideways with two fingers on the touchpad) to go to the next page.",
            TutorialTarget.HomePages, TutorialSignal.PageChanged),
        new(TutorialStepId.AppLibrary, "The App Library",
            "Keep swiping to the last page: the App Library sorts every app into groups and has its own search.",
            TutorialTarget.HomePages, TutorialSignal.LibraryShown, TutorialStart.LastHomePage),
        new(TutorialStepId.MakeFolder, "Make a folder",
            "Touch and hold an app (or press and drag it with the mouse), then drop it on another app: the two go in a new folder.",
            TutorialTarget.HomePages, TutorialSignal.FolderMade, TutorialStart.HomePage, TutorialOverlay.Editing),
        new(TutorialStepId.OpenFolder, "Open a folder",
            "Tap a folder to open it (the one you just made, or any other). Tap outside it, or press Esc, to close it again.",
            TutorialTarget.FolderTile, TutorialSignal.FolderOpened, TutorialStart.HomePage),
        new(TutorialStepId.AppMenu, "Your app's menu",
            "Right-click an app, or touch and hold it, for its menu: rename it, add it to the dock, open recent files and more.",
            TutorialTarget.AppTile, TutorialSignal.AppMenuOpened, TutorialStart.HomePage),
        new(TutorialStepId.ChangeIcon, "Change its icon",
            "Choose Change icon… in that menu: pick a picture of your own, an icon pack, or the matching iOS-style icon (or switch every app to iOS icons at once).",
            TutorialTarget.AppMenu, TutorialSignal.IconSheetOpened, TutorialStart.HomePage, TutorialOverlay.Menu),
        new(TutorialStepId.WidgetHold, "Customize a widget",
            "Touch and hold a widget, or right-click it, to change its size, colour and look, move it or remove it.",
            TutorialTarget.Widget, TutorialSignal.WidgetCustomizeOpened, TutorialStart.HomePage),
        new(TutorialStepId.AddWidget, "Add a widget",
            "Tap + in the top bar to add widgets (notes, clocks, a timer, photos…) or more apps.",
            TutorialTarget.AddButton, TutorialSignal.AddOpened),
        new(TutorialStepId.ControlCenter, "Arctolite Center",
            "Tap the Wi-Fi, Bluetooth and battery icons to open Arctolite Center: Wi-Fi, Bluetooth, sound, brightness, screenshots and more. Your notifications open beside it.",
            TutorialTarget.StatusArea, TutorialSignal.CenterOpened),
        new(TutorialStepId.Search, "Search everything",
            "Tap the search bar, swipe down on the apps, or just start typing: apps, files, settings and quick answers (sums, units, the weather) in one place.",
            TutorialTarget.SearchBar, TutorialSignal.SearchOpened),
        new(TutorialStepId.Edges, "Edges",
            "Over any app, swipe in from the slim handles on the screen's edges for your shortcuts: Arctolite Center, the app switcher, Assist and more. Set them up in Arctolite Edges.",
            TutorialTarget.None, TutorialSignal.EdgeActionRan),
        new(TutorialStepId.AIIsland, "Ask AI from anywhere",
            "Press Ctrl+Alt+I to open the AI island at the top of the screen: ask a question without leaving what you're doing. It runs on this PC.",
            TutorialTarget.None, TutorialSignal.AIIslandOpened),
        new(TutorialStepId.Settings, "Settings",
            "Tap the gear for Settings: looks, layout, gestures, privacy and more. This tutorial is in Settings › General if you want it again.",
            TutorialTarget.SettingsButton, TutorialSignal.SettingsOpened),
        new(TutorialStepId.Done, "You're all set",
            "That's the tour. You can take it again any time from Settings › General › Interactive tutorial.",
            TutorialTarget.None, null),
    };

    /// <summary>Whether a step is offered on this PC (it isn't when what it shows is switched off or missing).</summary>
    public static bool Available(TutorialStepId id, TutorialFeatures f) => id switch
    {
        TutorialStepId.SwipePages => f.MorePages && f.Apps > 0,
        TutorialStepId.AppLibrary => f.AppLibrary,
        TutorialStepId.OpenFolder => f.HasFolder || f.Apps >= 2, // one made in the step before counts
        TutorialStepId.MakeFolder => f.Apps >= 2,
        TutorialStepId.AppMenu or TutorialStepId.ChangeIcon => f.Apps > 0,
        TutorialStepId.WidgetHold => f.HasWidgets,
        TutorialStepId.AddWidget => f.AddButton,
        TutorialStepId.ControlCenter => f.StatusArea,
        TutorialStepId.Edges => f.Edges,
        TutorialStepId.AIIsland => f.AI,
        TutorialStepId.Settings => f.SettingsButton,
        _ => true,
    };

    /// <summary>The steps for this PC, in order.</summary>
    public static IReadOnlyList<TutorialStep> For(string name, TutorialFeatures f) => All(name).Where(s => Available(s.Id, f)).ToList();
}

/// <summary>Which step is showing, and moving through them.</summary>
public sealed class TutorialRun
{
    readonly List<TutorialStep> _steps;
    readonly HashSet<TutorialStepId> _done = new();

    public TutorialRun(IEnumerable<TutorialStep> steps)
    {
        _steps = steps.ToList();
        if (_steps.Count == 0) Finished = true;
    }

    public IReadOnlyList<TutorialStep> Steps => _steps;
    public int Index { get; private set; }
    public TutorialStep? Current => Finished || _steps.Count == 0 ? null : _steps[Index];
    public bool IsFirst => Index == 0;
    public bool IsLast => Index >= _steps.Count - 1;
    /// <summary>Over: past the last step, or ended with Skip.</summary>
    public bool Finished { get; private set; }
    /// <summary>Ended with Skip before the last step.</summary>
    public bool Skipped { get; private set; }
    /// <summary>Steps the user actually did (not just tapped Next on).</summary>
    public IReadOnlySet<TutorialStepId> Done => _done;

    /// <summary>On to the next step; past the last one the tutorial is finished. False when it was already over.</summary>
    public bool Next()
    {
        if (Finished) return false;
        if (IsLast) { Finished = true; return true; }
        Index++;
        return true;
    }

    public bool Back()
    {
        if (Finished || IsFirst) return false;
        Index--;
        return true;
    }

    /// <summary>Skip: ends the tutorial now.</summary>
    public void End()
    {
        if (Finished) return;
        Skipped = !IsLast;
        Finished = true;
    }

    /// <summary>
    /// Something the user did. True when it finishes the current step (the caller says so, then calls <see cref="Next"/>);
    /// anything else is ignored, so doing things out of order never jumps ahead.
    /// </summary>
    public bool Signal(TutorialSignal s)
    {
        if (Current is not { } step || step.CompletedBy != s || _done.Contains(step.Id)) return false;
        _done.Add(step.Id);
        return true;
    }

    /// <summary>Whether the current step was done (its signal came) — it then waits a moment and moves on.</summary>
    public bool CurrentDone => Current is { } c && _done.Contains(c.Id);

    /// <summary>Leaves out a step that can't be shown now (its target went away): forward, never past the end.</summary>
    public bool SkipCurrent() => Next();
}

public static class TutorialRules
{
    /// <summary>
    /// The tutorial waits (just a small "paused" pill) while something is open over Home that the current step doesn't
    /// use: a sheet, Settings, a folder, search, Arctolite Center… The app menu stays open for "Change its icon".
    /// </summary>
    public static bool ShouldWait(TutorialStep step, TutorialOverlay open) => (open & ~step.Allows) != TutorialOverlay.None;

    /// <summary>When the target isn't on screen: what to point at instead (the app itself before its menu is open).</summary>
    public static TutorialTarget Fallback(TutorialTarget t) => t switch
    {
        TutorialTarget.AppMenu => TutorialTarget.AppTile,
        _ => TutorialTarget.None,
    };

    /// <summary>After setup: shown once, right after the first-run setup (never on later starts).</summary>
    public static bool ShowAfterSetup(bool firstRunJustDone, bool safeMode) => firstRunJustDone && !safeMode;

    /// <summary>
    /// Already set up (an existing user who updated): offered once, "Take a quick tour of what's new?". The 3.12
    /// tutorial only ran after first-run setup, so people who updated never saw it.
    /// </summary>
    public static bool OfferToExisting(bool firstRunDone, bool tutorialOffered, bool safeMode) => firstRunDone && !tutorialOffered && !safeMode;

    /// <summary>
    /// A step whose target isn't on screen is shown centred (never silently skipped): the bubble still explains it and
    /// Next moves on. Logged once per step.
    /// </summary>
    public static bool ShowCentred(TutorialStep step, bool targetFound) => step.Target != TutorialTarget.None && !targetFound;

    /// <summary>"3 of 12".</summary>
    public static string Progress(TutorialRun run) => $"{run.Index + 1} of {run.Steps.Count}";
}

/// <summary>A rectangle (no WPF here): x, y, width, height.</summary>
public readonly record struct TutorialBox(double X, double Y, double W, double H)
{
    public double Right => X + W;
    public double Bottom => Y + H;
    public bool IsEmpty => !(W > 0 && H > 0) || !double.IsFinite(X) || !double.IsFinite(Y);
    public double CenterX => X + W / 2;
    public double CenterY => Y + H / 2;
}

/// <summary>Where the spotlight and the bubble go.</summary>
public enum TutorialSide { Below, Above, Right, Left, Center }

public static class TutorialLayout
{
    /// <summary>The spotlight: the target with some room around it, kept within the window.</summary>
    public static TutorialBox Spotlight(TutorialBox target, double pad, TutorialBox area)
    {
        if (target.IsEmpty || area.IsEmpty) return default;
        double x = Math.Max(area.X, target.X - pad), y = Math.Max(area.Y, target.Y - pad);
        double r = Math.Min(area.Right, target.Right + pad), b = Math.Min(area.Bottom, target.Bottom + pad);
        return r > x && b > y ? new TutorialBox(x, y, r - x, b - y) : default;
    }

    /// <summary>
    /// The bubble's top-left: under the spotlight if it fits there, else above, else beside it (right, then left), else
    /// at the bottom centre over it. Centred on the target along that side, always fully inside the window
    /// (<paramref name="margin"/> from its edges). No target: the bottom centre. <paramref name="avoid"/> (an open menu)
    /// is treated as part of the target, so the bubble never covers it.
    /// </summary>
    public static (double X, double Y, TutorialSide Side) PlaceBubble(TutorialBox? target, double w, double h, TutorialBox area, double gap = 18, double margin = 16, TutorialBox? avoid = null)
    {
        double ClampX(double x) => Math.Clamp(x, area.X + margin, Math.Max(area.X + margin, area.Right - margin - w));
        double ClampY(double y) => Math.Clamp(y, area.Y + margin, Math.Max(area.Y + margin, area.Bottom - margin - h));
        var t = target is { IsEmpty: false } tt ? tt : (TutorialBox?)null;
        if (avoid is { IsEmpty: false } a) t = t is { } t0 ? Union(t0, a) : a;
        if (t is not { } box)
            return (ClampX(area.CenterX - w / 2), ClampY(area.Bottom - margin - h - 40), TutorialSide.Center);
        if (box.Bottom + gap + h <= area.Bottom - margin) return (ClampX(box.CenterX - w / 2), box.Bottom + gap, TutorialSide.Below);
        if (box.Y - gap - h >= area.Y + margin) return (ClampX(box.CenterX - w / 2), box.Y - gap - h, TutorialSide.Above);
        if (box.Right + gap + w <= area.Right - margin) return (box.Right + gap, ClampY(box.CenterY - h / 2), TutorialSide.Right);
        if (box.X - gap - w >= area.X + margin) return (box.X - gap - w, ClampY(box.CenterY - h / 2), TutorialSide.Left);
        return (ClampX(area.CenterX - w / 2), ClampY(area.Bottom - margin - h - 40), TutorialSide.Center);
    }

    public static TutorialBox Union(TutorialBox a, TutorialBox b)
    {
        double x = Math.Min(a.X, b.X), y = Math.Min(a.Y, b.Y);
        return new TutorialBox(x, y, Math.Max(a.Right, b.Right) - x, Math.Max(a.Bottom, b.Bottom) - y);
    }

    /// <summary>The spotlight eases towards a new target: a step of the way at <paramref name="t"/> (0..1).</summary>
    public static TutorialBox Lerp(TutorialBox from, TutorialBox to, double t)
    {
        if (from.IsEmpty) return to;
        if (to.IsEmpty) return to;
        t = Math.Clamp(double.IsFinite(t) ? t : 1, 0, 1);
        return new TutorialBox(from.X + (to.X - from.X) * t, from.Y + (to.Y - from.Y) * t, from.W + (to.W - from.W) * t, from.H + (to.H - from.H) * t);
    }

    /// <summary>Whether a box moved enough to redraw (half a pixel).</summary>
    public static bool Moved(TutorialBox a, TutorialBox b) =>
        Math.Abs(a.X - b.X) > 0.5 || Math.Abs(a.Y - b.Y) > 0.5 || Math.Abs(a.W - b.W) > 0.5 || Math.Abs(a.H - b.H) > 0.5 || a.IsEmpty != b.IsEmpty;
}
