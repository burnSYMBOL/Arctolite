namespace Arctolite.UI;

// Pure touch logic (no WPF), so it can be unit-tested on any machine: the press-and-hold state machine behind
// TouchHold and the wheel rules behind HorizontalScroll.

public enum PressHoldState { Idle, Pressed, Held, Cancelled }

/// <summary>How a press ended.</summary>
public enum PressHoldEnd
{
    /// <summary>No press was going on.</summary>
    None,
    /// <summary>Lifted before the hold time without moving: an ordinary tap.</summary>
    Tap,
    /// <summary>The hold fired (the menu opened): the lift must not count as a tap.</summary>
    Held,
    /// <summary>The finger moved (a scroll or drag), so neither a tap nor a hold.</summary>
    Cancelled,
}

/// <summary>
/// Press-and-hold: down starts it, moving further than <see cref="Slop"/> cancels it, and <see cref="Tick"/> says
/// once the finger has been still for <see cref="HoldMs"/>. Times are in milliseconds from any clock.
/// </summary>
public sealed class PressHoldTracker
{
    public const double DefaultHoldMs = 500;
    public const double DefaultSlop = 10;

    public double HoldMs { get; }
    public double Slop { get; }
    public PressHoldState State { get; private set; } = PressHoldState.Idle;
    double _x, _y, _downAt;

    public PressHoldTracker(double holdMs = DefaultHoldMs, double slop = DefaultSlop)
    {
        HoldMs = holdMs;
        Slop = slop;
    }

    /// <summary>A finger or pen went down (a second one while pressed is ignored).</summary>
    public void Down(double x, double y, double nowMs)
    {
        if (State == PressHoldState.Pressed) return;
        _x = x;
        _y = y;
        _downAt = nowMs;
        State = PressHoldState.Pressed;
    }

    /// <summary>The finger moved; true when this move cancelled the hold.</summary>
    public bool Move(double x, double y)
    {
        if (State != PressHoldState.Pressed) return false;
        double dx = x - _x, dy = y - _y;
        if (dx * dx + dy * dy <= Slop * Slop) return false;
        State = PressHoldState.Cancelled;
        return true;
    }

    /// <summary>True exactly once: when the press has lasted <see cref="HoldMs"/> without moving.</summary>
    public bool Tick(double nowMs)
    {
        if (State != PressHoldState.Pressed || nowMs - _downAt < HoldMs) return false;
        State = PressHoldState.Held;
        return true;
    }

    /// <summary>The finger lifted: what the press was. The tracker is ready for the next press.</summary>
    public PressHoldEnd Up()
    {
        var end = State switch
        {
            PressHoldState.Pressed => PressHoldEnd.Tap,
            PressHoldState.Held => PressHoldEnd.Held,
            PressHoldState.Cancelled => PressHoldEnd.Cancelled,
            _ => PressHoldEnd.None,
        };
        State = PressHoldState.Idle;
        return end;
    }

    /// <summary>Something else took the press over (a scroll started, capture was lost).</summary>
    public void Cancel()
    {
        if (State == PressHoldState.Pressed) State = PressHoldState.Cancelled;
    }
}

/// <summary>What a mouse wheel turn (or a two-finger touchpad swipe) over a scroll area should do.</summary>
public enum WheelAction
{
    /// <summary>Leave it to WPF (ordinary vertical scrolling).</summary>
    Default,
    /// <summary>Scroll this area sideways to <see cref="WheelDecision.Offset"/>.</summary>
    Sideways,
    /// <summary>Scroll the vertical list around this sideways strip instead.</summary>
    Outer,
}

public readonly record struct WheelDecision(WheelAction Action, double Offset = 0);

public static class WheelScroll
{
    /// <summary>
    /// A vertical wheel turn (WM_MOUSEWHEEL; <paramref name="delta"/> &gt; 0 is up / away) over a scroll area.
    /// Shift+wheel always goes sideways. A strip that only scrolls sideways takes the wheel sideways, unless it sits
    /// inside a vertical list (the chat): there the wheel keeps scrolling the list, and touch panning, Shift+wheel and
    /// touchpad sideways swipes move the strip. At either end the turn goes to the list around it.
    /// <paramref name="overInnerVerticalList"/>: the pointer is over a list inside the area that scrolls up and down
    /// itself (a column in Arctolite Files' column view): the wheel is that list's (only Shift+wheel goes sideways).
    /// </summary>
    public static WheelDecision Vertical(int delta, bool shift, double offset, double scrollableWidth, double scrollableHeight, bool insideVerticalList, bool overInnerVerticalList = false)
    {
        if (delta == 0) return new(WheelAction.Default);
        bool sideways = scrollableWidth > 0.5;
        if (shift && sideways) return new(WheelAction.Sideways, Clamp(offset - delta, scrollableWidth));
        if (overInnerVerticalList || scrollableHeight > 0.5) return new(WheelAction.Default);
        if (insideVerticalList) return new(WheelAction.Outer);
        if (!sideways) return new(WheelAction.Default);
        double target = Clamp(offset - delta, scrollableWidth);
        return Math.Abs(target - offset) < 0.5 ? new(WheelAction.Default) : new(WheelAction.Sideways, target);
    }

    /// <summary>
    /// A sideways wheel turn (WM_MOUSEHWHEEL: a tilted wheel or a two-finger touchpad swipe; <paramref name="delta"/>
    /// &gt; 0 means "show what's to the right"). Null when the area can't move that way (let a parent have it).
    /// </summary>
    public static double? Horizontal(int delta, double offset, double scrollableWidth)
    {
        if (delta == 0 || scrollableWidth <= 0.5) return null;
        double target = Clamp(offset + delta, scrollableWidth);
        return Math.Abs(target - offset) < 0.5 ? null : target;
    }

    /// <summary>The wheel delta in WM_MOUSEWHEEL / WM_MOUSEHWHEEL's wParam (the signed high word).</summary>
    public static int DeltaFromWParam(long wParam) => (short)((wParam >> 16) & 0xFFFF);

    /// <summary>The screen point packed in a mouse message's lParam (signed: monitors left of or above the main one are negative).</summary>
    public static (int X, int Y) PointFromLParam(long lParam) => ((short)(lParam & 0xFFFF), (short)((lParam >> 16) & 0xFFFF));

    static double Clamp(double v, double max) => Math.Clamp(v, 0, Math.Max(0, max));
}

/// <summary>Which option chips the composer shows in its row (narrow windows fold the rest into "More").</summary>
public static class ComposerChipLayout
{
    /// <summary>Below this width (px) the composer shows Focus, Time and More only.</summary>
    public const double CompactWidth = 600;

    public static bool Compact(double width) => width > 0 && width < CompactWidth;
}
