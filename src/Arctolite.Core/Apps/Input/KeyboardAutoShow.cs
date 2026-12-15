namespace Arctolite.Core.Apps.Input;

/// <summary>Where the latest input came from.</summary>
public enum InputSource { Mouse, Touch, Pen, Keyboard }

/// <summary>What the on-screen keyboard should do now.</summary>
public enum KeyboardCommand { None, Show, Hide }

/// <summary>Who opened the keyboard that's showing (only an automatically opened one is ever closed automatically).</summary>
public enum KeyboardOwner { None, Auto, Manual }

/// <summary>
/// Decides when the on-screen keyboard opens and closes by itself, like a tablet's: it opens only when a text field
/// gets focus because it was tapped with a finger or pen (the last input was touch/pen, within
/// <see cref="TouchWindowMs"/> of the focus change), or when the already-focused field is tapped. Never for focus an
/// app sets by itself (a search box focused when a page opens), for Tab on a keyboard, or for a mouse click. For
/// Arctolite's own windows the tap's exact point is known, so it must also land on the field (a tap that opened a
/// page doesn't count for the search box that page then focuses).
/// A keyboard it opened is closed when focus leaves text fields for <see cref="HideDelayMs"/> (debounced, so focus
/// churn doesn't flicker it), when a single-line field is submitted with Enter, when the field disappears, or on
/// hardware typing. A keyboard the user opened is never closed by it. Times are milliseconds from any one clock.
/// </summary>
public sealed class KeyboardAutoShow
{
    /// <summary>The setting "Open the keyboard when I tap a text field".</summary>
    public bool Enabled { get; set; } = true;
    public int TouchWindowMs { get; init; } = 500;
    public int ShowDelayMs { get; init; } = 100;
    public int HideDelayMs { get; init; } = 400;
    /// <summary>How far outside a field a tap may land and still count (fingers are imprecise).</summary>
    public double HitSlopPx { get; init; } = 12;
    /// <summary>Longer contacts (scrolling, holding) aren't taps.</summary>
    public int MaxTapMs { get; init; } = 900;

    InputSource? _last;
    long _lastAt;
    (double X, double Y)? _ownTouch;   // where the latest touch/pen press in our own windows landed (screen px)
    long _ownTouchAt;

    string? _field;
    Box _bounds;
    bool _singleLine;
    long _fieldSince;
    long _leftAt;
    long? _showAt;

    public KeyboardOwner Owner { get; private set; }
    public string? Field => _field;
    public bool ShowPending => _showAt is not null;

    /// <summary>Any pointer press or physical key, from any app (only the latest one matters).</summary>
    public void Input(InputSource source, long now)
    {
        _last = source;
        _lastAt = now;
        if (source is InputSource.Mouse or InputSource.Keyboard) _ownTouch = null;
    }

    /// <summary>A touch or pen press in one of our own windows, at a screen point (pixels).</summary>
    public void OwnPress(InputSource source, double x, double y, long now)
    {
        Input(source, now);
        if (source is InputSource.Touch or InputSource.Pen) { _ownTouch = (x, y); _ownTouchAt = now; }
    }

    bool RecentTouch(long now) => _last is InputSource.Touch or InputSource.Pen && now - _lastAt <= TouchWindowMs;

    bool Inside(Box b, double x, double y) =>
        !b.IsEmpty && x >= b.X - HitSlopPx && x < b.Right + HitSlopPx && y >= b.Y - HitSlopPx && y < b.Bottom + HitSlopPx;

    /// <summary>Whether focus arriving now on a field at <paramref name="bounds"/> came from a tap.</summary>
    /// <param name="pointer">For <paramref name="ownWindow"/> fields: where the pointer is, when our own input
    /// tracking can't see the press (an Arctolite window in another process); the cursor follows touch there.</param>
    public bool FocusFromTouch(Box bounds, bool ownWindow, long now, (double X, double Y)? pointer = null)
    {
        if (!RecentTouch(now)) return false;
        if (!ownWindow) return true;
        if (_ownTouch is { } p && now - _ownTouchAt <= TouchWindowMs) return Inside(bounds, p.X, p.Y);
        return pointer is { } q && Inside(bounds, q.X, q.Y);
    }

    /// <summary>
    /// Focus moved: <paramref name="fieldId"/> is the focused text field (null: focus isn't in one, or it went away).
    /// <paramref name="ownWindow"/>: the field is in one of Arctolite's own windows.
    /// </summary>
    public void Focus(string? fieldId, Box bounds, bool singleLine, bool ownWindow, long now, (double X, double Y)? pointer = null)
    {
        if (fieldId == _field)
        {
            if (fieldId is not null) { _bounds = bounds; _singleLine = singleLine; }
            return;
        }
        _field = fieldId;
        if (fieldId is null)
        {
            _leftAt = now;
            _showAt = null;
            return;
        }
        _bounds = bounds;
        _singleLine = singleLine;
        _fieldSince = now;
        if (Owner != KeyboardOwner.None) { _showAt = null; return; } // already up: it follows focus to this field
        _showAt = Enabled && FocusFromTouch(bounds, ownWindow, now, pointer) ? now + ShowDelayMs : null;
    }

    /// <summary>The focused field moved (scrolling, window moves).</summary>
    public void Moved(Box bounds) { if (_field is not null) _bounds = bounds; }

    /// <summary>
    /// A touch or pen tap ended at a screen point (null: unknown). Tapping the field that already has focus opens
    /// the keyboard too (no focus change happens then), as long as the field had focus before the tap began.
    /// </summary>
    public void TapEnded(double? x, double? y, long startedAt, long now)
    {
        if (!Enabled || Owner != KeyboardOwner.None || _field is null || x is null || y is null) return;
        if (_fieldSince > startedAt) return; // focus came with this tap: Focus() already decided
        if (now - startedAt > MaxTapMs) return; // a press-and-hold or a scroll, not a tap
        if (_last is not (InputSource.Touch or InputSource.Pen)) return;
        if (Inside(_bounds, x.Value, y.Value)) _showAt = now;
    }

    /// <summary>Re-evaluates; call on every event and on a short timer.</summary>
    public KeyboardCommand Tick(long now)
    {
        if (_showAt is { } at && now >= at)
        {
            _showAt = null;
            if (Enabled && _field is not null && Owner == KeyboardOwner.None)
            {
                Owner = KeyboardOwner.Auto;
                return KeyboardCommand.Show;
            }
        }
        if (Owner == KeyboardOwner.Auto && _field is null && now - _leftAt >= HideDelayMs)
        {
            Owner = KeyboardOwner.None;
            return KeyboardCommand.Hide;
        }
        return KeyboardCommand.None;
    }

    /// <summary>Enter (or Search/Go) was pressed on the on-screen keyboard: a finished single-line field closes it.</summary>
    public KeyboardCommand Submitted()
    {
        _showAt = null;
        if (Owner != KeyboardOwner.Auto || _field is null || !_singleLine) return KeyboardCommand.None;
        Owner = KeyboardOwner.None;
        return KeyboardCommand.Hide;
    }

    /// <summary>A key was typed on a physical keyboard: the automatic keyboard gets out of the way.</summary>
    public KeyboardCommand HardwareKey(long now)
    {
        Input(InputSource.Keyboard, now);
        _showAt = null;
        if (Owner != KeyboardOwner.Auto) return KeyboardCommand.None;
        Owner = KeyboardOwner.None;
        return KeyboardCommand.Hide;
    }

    /// <summary>The keyboard was opened by the user (a button, gesture or action): it's theirs to close.</summary>
    public void ShownByUser() { Owner = KeyboardOwner.Manual; _showAt = null; }

    /// <summary>The keyboard was hidden, by anyone (the user closing it, or us).</summary>
    public void Hidden() { Owner = KeyboardOwner.None; _showAt = null; }
}

/// <summary>Shapes of focused fields.</summary>
public static class FieldShape
{
    /// <summary>
    /// Whether Enter most likely submits the field (a search box, an address bar, a one-line form field) rather than
    /// adding a line: edit boxes and editable combo boxes no taller than about two lines of text. Documents (rich
    /// text, editors) never are.
    /// </summary>
    public static bool IsSingleLine(string? controlType, double heightPx, double scale)
    {
        var ct = (controlType ?? "").Replace("ControlType.", "", StringComparison.Ordinal);
        if (ct is not ("Edit" or "ComboBox")) return false;
        if (heightPx <= 0) return true;
        return heightPx / (scale > 0 ? scale : 1) <= 56;
    }
}
