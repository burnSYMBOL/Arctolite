using Arctolite.Core.Settings;

namespace Arctolite.UI;

// NO WPF in this file: it's linked into the tests.
// The interactive tutorial's demos (see CoachTutorial): each step first shows itself on the real Home — a finger moves
// to the thing, the app does it for real (swipes the pages, makes a folder, opens a widget's sheet and changes its
// colour…) — then the user can try it. Everything a demo changes is put back when the tour ends (TutorialRestore).

/// <summary>A real thing a demo does (the launcher performs it, see LauncherWindow.Tutorial.cs).</summary>
public enum DemoAction
{
    /// <summary>Just points at the step's target for a moment.</summary>
    Look,
    GoToPage2, GoToLibrary, GoToFirstPage,
    /// <summary>Drags the second app on the page onto the first: a folder of the two (the real drop code path).</summary>
    MakeFolder, OpenFolder, CloseFolder,
    OpenAppMenu, CloseMenu,
    /// <summary>"Change icon…" in the app menu: the real sheet, in demo mode (no download; a cached or bundled preview only).</summary>
    OpenChangeIcon, PointIosIcon,
    OpenWidgetCustomize,
    /// <summary>Changes the widget's own look in its sheet: <see cref="DemoOp.Arg"/> "own" (clock face or note colour) or "style".</summary>
    ChangeWidget,
    OpenAddChooser, ChooseAddWidget, PreviewWidget,
    CloseSheet,
    OpenCenter, CloseCenter,
    OpenSearch, TypeQuery, ClearSearch,
    ShowEdgeHandle, HideEdgeHandle,
    OpenIsland, CloseIsland,
    OpenSettings, ShowSettingsCategory, CloseSettings,
}

/// <summary>What the pretend finger does before the action (Point: moves there and rests, no press).</summary>
public enum DemoGesture { None, Point, Tap, Hold, SwipeLeft, SwipeRight, SwipeInFromEdge, Drag }

/// <summary>One step of a demo: a gesture, then the real action, then a pause to look at the result.</summary>
public sealed record DemoOp(DemoAction Action, DemoGesture Gesture = DemoGesture.None, string? Arg = null, int HoldMs = 700);

/// <summary>What the demos can use on this PC.</summary>
public sealed record DemoContext
{
    public int HomePages { get; init; } = 1;
    public bool Library { get; init; }
    /// <summary>The widget the widget step uses is a clock or a note (it changes its face or colour, not only its style).</summary>
    public bool WidgetHasOwnLook { get; init; }
    /// <summary>The AI island can open (AI features on and Arctolite's companions built in).</summary>
    public bool Island { get; init; } = true;
}

public static class TutorialDemos
{
    /// <summary>The sample search: a quick answer that needs nothing online.</summary>
    public const string SampleQuery = "12 mi in km";
    public const string SettingsCategory = "Appearance";

    /// <summary>A step's demo (empty: nothing to show, e.g. Welcome and Done).</summary>
    public static IReadOnlyList<DemoOp> For(TutorialStepId id, DemoContext c)
    {
        var ops = new List<DemoOp>();
        switch (id)
        {
            case TutorialStepId.SwipePages:
                if (c.HomePages > 1) ops.Add(new(DemoAction.GoToPage2, DemoGesture.SwipeLeft, HoldMs: 1100));
                else if (c.Library) ops.Add(new(DemoAction.GoToLibrary, DemoGesture.SwipeLeft, HoldMs: 1100));
                if (ops.Count > 0) ops.Add(new(DemoAction.GoToFirstPage, DemoGesture.SwipeRight, HoldMs: 400));
                break;
            case TutorialStepId.AppLibrary:
                if (!c.Library) break;
                ops.Add(new(DemoAction.GoToLibrary, DemoGesture.SwipeLeft, HoldMs: 2000));
                ops.Add(new(DemoAction.GoToFirstPage, DemoGesture.SwipeRight, HoldMs: 400));
                break;
            case TutorialStepId.MakeFolder:
                ops.Add(new(DemoAction.MakeFolder, DemoGesture.Drag, HoldMs: 1400));
                break;
            case TutorialStepId.OpenFolder:
                ops.Add(new(DemoAction.OpenFolder, DemoGesture.Tap, HoldMs: 1900));
                ops.Add(new(DemoAction.CloseFolder, HoldMs: 300));
                break;
            case TutorialStepId.AppMenu:
                ops.Add(new(DemoAction.OpenAppMenu, DemoGesture.Hold, HoldMs: 2000));
                ops.Add(new(DemoAction.CloseMenu, HoldMs: 300));
                break;
            case TutorialStepId.ChangeIcon:
                ops.Add(new(DemoAction.OpenAppMenu, DemoGesture.Hold, HoldMs: 900));
                ops.Add(new(DemoAction.OpenChangeIcon, DemoGesture.Tap, HoldMs: 900));
                ops.Add(new(DemoAction.PointIosIcon, DemoGesture.Point, HoldMs: 1900));
                ops.Add(new(DemoAction.CloseSheet, HoldMs: 300));
                break;
            case TutorialStepId.WidgetHold:
                ops.Add(new(DemoAction.OpenWidgetCustomize, DemoGesture.Hold, HoldMs: 900));
                if (c.WidgetHasOwnLook) ops.Add(new(DemoAction.ChangeWidget, DemoGesture.Tap, "own", 1500));
                ops.Add(new(DemoAction.ChangeWidget, DemoGesture.Tap, "style", 1500));
                ops.Add(new(DemoAction.CloseSheet, HoldMs: 900)); // the changed widget, back on Home
                break;
            case TutorialStepId.AddWidget:
                ops.Add(new(DemoAction.OpenAddChooser, DemoGesture.Tap, HoldMs: 900));
                ops.Add(new(DemoAction.ChooseAddWidget, DemoGesture.Tap, HoldMs: 1000));
                ops.Add(new(DemoAction.PreviewWidget, DemoGesture.Tap, HoldMs: 1900));
                ops.Add(new(DemoAction.CloseSheet, HoldMs: 300));
                break;
            case TutorialStepId.ControlCenter:
                ops.Add(new(DemoAction.OpenCenter, DemoGesture.Tap, HoldMs: 2800));
                ops.Add(new(DemoAction.CloseCenter, HoldMs: 400));
                break;
            case TutorialStepId.Search:
                ops.Add(new(DemoAction.OpenSearch, DemoGesture.Tap, HoldMs: 300));
                ops.Add(new(DemoAction.TypeQuery, Arg: SampleQuery, HoldMs: 2400));
                ops.Add(new(DemoAction.ClearSearch, HoldMs: 300));
                break;
            case TutorialStepId.Edges:
                ops.Add(new(DemoAction.ShowEdgeHandle, DemoGesture.SwipeInFromEdge, HoldMs: 1600));
                ops.Add(new(DemoAction.HideEdgeHandle, HoldMs: 200));
                break;
            case TutorialStepId.AIIsland:
                if (!c.Island) break;
                ops.Add(new(DemoAction.OpenIsland, HoldMs: 2400));
                ops.Add(new(DemoAction.CloseIsland, HoldMs: 400));
                break;
            case TutorialStepId.Settings:
                ops.Add(new(DemoAction.OpenSettings, DemoGesture.Tap, HoldMs: 900));
                ops.Add(new(DemoAction.ShowSettingsCategory, DemoGesture.Tap, SettingsCategory, 1900));
                ops.Add(new(DemoAction.CloseSettings, HoldMs: 400));
                break;
        }
        return ops;
    }

    /// <summary>Whether an action leaves something open over Home (the tutorial doesn't wait for it while the demo plays).</summary>
    public static bool Opens(DemoAction a) => a is DemoAction.OpenFolder or DemoAction.OpenAppMenu or DemoAction.OpenChangeIcon
        or DemoAction.OpenWidgetCustomize or DemoAction.OpenAddChooser or DemoAction.OpenCenter or DemoAction.OpenSearch
        or DemoAction.OpenIsland or DemoAction.OpenSettings;

    // ───────── what the widget demo picks (always something different from now, so a change shows) ─────────

    /// <summary>The OLED black face, or the classic one when it's already OLED black.</summary>
    public static ClockFace ClockFaceFor(ClockFace current) => current == ClockFace.OledBlack ? ClockFace.Classic : ClockFace.OledBlack;

    /// <summary>Solid, or see-through when it's already solid.</summary>
    public static WidgetLook LookFor(WidgetLook current) => current == WidgetLook.Solid ? WidgetLook.Clear : WidgetLook.Solid;

    /// <summary>A note colour by name: pink, or blue when it's already pink (the first other one if neither exists).</summary>
    public static string? NoteColourFor(string? current, IReadOnlyList<(string name, string color)> colours)
    {
        foreach (var want in new[] { "Pink", "Blue" })
        {
            var c = colours.FirstOrDefault(x => x.name == want);
            if (c.name is not null && !string.Equals(c.color, current, StringComparison.OrdinalIgnoreCase)) return c.name;
        }
        return colours.FirstOrDefault(x => !string.Equals(x.color, current, StringComparison.OrdinalIgnoreCase)).name;
    }
}

/// <summary>Timings: with reduced motion (or animations off) there's no finger and nothing glides — states just change.</summary>
public static class DemoTiming
{
    public static bool ShowFinger(bool reduced, bool animationsOn) => animationsOn && !reduced;
    /// <summary>The finger moving to a target.</summary>
    public static int MoveMs(bool reduced, bool animationsOn) => ShowFinger(reduced, animationsOn) ? 650 : 0;
    /// <summary>A tap, a hold, a swipe or a drag before the action happens.</summary>
    public static int GestureMs(DemoGesture g, bool reduced, bool animationsOn) => !ShowFinger(reduced, animationsOn) ? 0 : g switch
    {
        DemoGesture.Tap => 260,
        DemoGesture.Hold => 750,
        DemoGesture.SwipeLeft or DemoGesture.SwipeRight or DemoGesture.SwipeInFromEdge => 520,
        DemoGesture.Drag => 1100,
        _ => 0,
    };
    /// <summary>Each character of the sample search (all at once with reduced motion).</summary>
    public static int TypeMs(bool reduced, bool animationsOn) => ShowFinger(reduced, animationsOn) ? 85 : 0;
    /// <summary>How long a result stays to be seen: the same either way (it's reading time, not motion).</summary>
    public static int HoldMs(DemoOp op) => Math.Clamp(op.HoldMs, 0, 5000);
}

public enum DemoState { Ready, Playing, Paused, Finished }

/// <summary>
/// One step's demo being played: it plays when the step shows, stops for good if the user touches anything (they're
/// trying it), and "Replay this step" plays it again from the start. Each play has its own generation, so the async
/// player notices it was stopped or replaced and does nothing more.
/// </summary>
public sealed class TutorialDemoRun
{
    public TutorialDemoRun(IReadOnlyList<DemoOp> ops) { Ops = ops; State = ops.Count == 0 ? DemoState.Finished : DemoState.Ready; }

    public IReadOnlyList<DemoOp> Ops { get; }
    public DemoState State { get; private set; }
    public int Index { get; private set; }
    public int Generation { get; private set; }
    public bool Playing => State == DemoState.Playing;
    public bool CanReplay => Ops.Count > 0 && State is DemoState.Paused or DemoState.Finished;

    /// <summary>Starts (or replays) from the first op. Returns the generation to check against, or -1 when there's nothing to play.</summary>
    public int Start()
    {
        if (Ops.Count == 0) return -1;
        State = DemoState.Playing;
        Index = 0;
        return ++Generation;
    }

    /// <summary>The next op to perform for that play, or null when it's over or was stopped.</summary>
    public DemoOp? Next(int generation)
    {
        if (generation != Generation || State != DemoState.Playing) return null;
        if (Index >= Ops.Count) { State = DemoState.Finished; return null; }
        return Ops[Index++];
    }

    public bool IsCurrent(int generation) => generation == Generation && State == DemoState.Playing;

    /// <summary>The user touched, clicked or typed: the demo stops where it is. True when one was playing.</summary>
    public bool Interrupt()
    {
        if (State != DemoState.Playing) return false;
        State = DemoState.Paused;
        Generation++;
        return true;
    }

    /// <summary>The step is left (Next, Back, Skip, the end): whatever plays stops.</summary>
    public void Stop()
    {
        if (State == DemoState.Playing) State = DemoState.Paused;
        Generation++;
    }
}

public static class TutorialDemoRules
{
    /// <summary>While a demo plays, the things it does don't count as the user doing the step (no "Nice, that's it!").</summary>
    public static bool AcceptSignal(TutorialDemoRun? demo) => demo is not { Playing: true };

    /// <summary>The paused pill isn't shown for what a demo opened itself while it plays.</summary>
    public static bool MayWait(TutorialDemoRun? demo) => demo is not { Playing: true };

    /// <summary>Input stops a demo unless it was on the tutorial's own bubble (Next, Skip, Replay…).</summary>
    public static bool StopsDemo(bool onTutorialUi) => !onTutorialUi;

    /// <summary>The line under the step's words.</summary>
    public static string Hint(DemoState state, bool hasAction, bool done) => done ? "Nice, that's it!" : state switch
    {
        DemoState.Playing => "Watch: it shows itself first.",
        DemoState.Paused => hasAction ? "Demo paused. Try it yourself, replay it, or tap Next." : "Demo paused. Replay it, or tap Next.",
        _ => hasAction ? "Now you try, or tap Next." : "",
    };
}
