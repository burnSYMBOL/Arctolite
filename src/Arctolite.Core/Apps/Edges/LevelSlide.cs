namespace Arctolite.Core.Apps.Edges;

/// <summary>What a slide along a handle controls continuously.</summary>
public enum LevelKind { None = 0, Volume, Brightness }

/// <summary>
/// One continuous slide along an edge handle setting volume or brightness (pure: positions in, a 0–100 level out).
/// <para>
/// The level is a function of where the finger is along the edge, anchored three ways: where the finger came down is
/// the level it started at, the far end in the "up" direction is 100 % and the other end 0 %. So one slide all the way
/// to the end reaches 100 % (or 0 %) from wherever it started, sliding back returns to the starting level, and the
/// whole length of the edge maps onto 0–100 % without lifting the finger. A finger that came down right at one end
/// still gets at least <see cref="MinRoomShare"/> of the edge to work with (it reaches the end level a little sooner).
/// </para>
/// </summary>
public sealed class LevelSlide
{
    /// <summary>The shortest stretch of edge (share of its length) that a full 0→start or start→100 change needs.</summary>
    public const double MinRoomShare = 0.2;

    readonly double _start, _upRoom, _downRoom, _startLevel, _edgeStart, _edgeEnd;
    readonly bool _upIsLess;

    /// <param name="edgeStart">The edge's start along the slide axis (top of a side edge, left of a top/bottom edge), DIPs.</param>
    /// <param name="edgeEnd">The edge's end along the slide axis, DIPs.</param>
    /// <param name="startAlong">Where the finger came down, along the same axis.</param>
    /// <param name="startLevel">The level (0–100) when the slide began.</param>
    /// <param name="increaseTowardsStart">True when moving towards <paramref name="edgeStart"/> (up, or left) raises the level.</param>
    public LevelSlide(double edgeStart, double edgeEnd, double startAlong, double startLevel, bool increaseTowardsStart = true)
    {
        if (edgeEnd < edgeStart) (edgeStart, edgeEnd) = (edgeEnd, edgeStart);
        double len = Math.Max(1, edgeEnd - edgeStart);
        _edgeStart = edgeStart;
        _edgeEnd = edgeEnd;
        _start = Math.Clamp(startAlong, edgeStart, edgeEnd);
        _startLevel = Math.Clamp(double.IsFinite(startLevel) ? startLevel : 50, 0, 100);
        _upIsLess = increaseTowardsStart;
        double min = len * MinRoomShare;
        double towardsStart = Math.Max(min, _start - edgeStart), towardsEnd = Math.Max(min, edgeEnd - _start);
        _upRoom = increaseTowardsStart ? towardsStart : towardsEnd;
        _downRoom = increaseTowardsStart ? towardsEnd : towardsStart;
    }

    public double StartLevel => _startLevel;

    /// <summary>The level (0–100, rounded to whole per cent) for the finger at <paramref name="along"/>.</summary>
    public int LevelAt(double along)
    {
        if (!double.IsFinite(along)) return (int)Math.Round(_startLevel);
        double d = Math.Clamp(along, _edgeStart, _edgeEnd) - _start; // (a finger past the end of the edge counts as at the end)
        double up = _upIsLess ? -d : d; // distance moved in the "raise" direction
        double level = up >= 0
            ? _startLevel + (100 - _startLevel) * Math.Min(1, up / _upRoom)
            : _startLevel - _startLevel * Math.Min(1, -up / _downRoom);
        return (int)Math.Round(Math.Clamp(level, 0, 100));
    }

    /// <summary>3.21: what a slider action controls (None for any other action).</summary>
    public static LevelKind SliderKind(string? action) => action switch
    {
        EdgeActions.VolumeSlider => LevelKind.Volume,
        EdgeActions.BrightnessSlider => LevelKind.Brightness,
        _ => LevelKind.None,
    };

    /// <summary>
    /// 3.21: whether a gesture recognised while the finger is still down starts a live level slide, and of what. A
    /// slider action on any swipe or slide does; volume or brightness steps on the slides do when continuous slides are
    /// on (the older behaviour). Taps and holds never do (their slider opens as a card instead).
    /// </summary>
    public static (LevelKind Kind, bool Inverted) LiveFor(EdgeGesture g, string? action, string? slideUp, string? slideDown, bool continuousSlides)
    {
        if (g is EdgeGesture.None or EdgeGesture.Tap or EdgeGesture.DoubleTap or EdgeGesture.Hold or EdgeGesture.Draw) return (LevelKind.None, false);
        var k = SliderKind(action);
        if (k != LevelKind.None) return (k, false);
        if (continuousSlides && g is EdgeGesture.SlideUp or EdgeGesture.SlideDown) return KindFor(slideUp, slideDown);
        return (LevelKind.None, false);
    }

    /// <summary>
    /// What a handle's slides control continuously, from the actions set for sliding up and down along it (null when
    /// they aren't volume or brightness actions, or continuous slides are off). <c>Inverted</c>: up lowers the level.
    /// </summary>
    public static (LevelKind Kind, bool Inverted) KindFor(string? slideUp, string? slideDown)
    {
        static (LevelKind, int) Of(string? a) => a switch
        {
            EdgeActions.VolumeUp => (LevelKind.Volume, +1),
            EdgeActions.VolumeDown => (LevelKind.Volume, -1),
            EdgeActions.Brighter => (LevelKind.Brightness, +1),
            EdgeActions.Dimmer => (LevelKind.Brightness, -1),
            _ => (LevelKind.None, 0),
        };
        var (ku, du) = Of(slideUp);
        var (kd, dd) = Of(slideDown);
        if (ku != LevelKind.None && kd != LevelKind.None && ku != kd) return (LevelKind.None, false); // volume one way, brightness the other: steps
        var kind = ku != LevelKind.None ? ku : kd;
        if (kind == LevelKind.None) return (LevelKind.None, false);
        // Up raises unless up is set to the lowering action (or only down is set, to the raising one).
        bool inverted = du != 0 ? du < 0 : dd > 0;
        return (kind, inverted);
    }
}
