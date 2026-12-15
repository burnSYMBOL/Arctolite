namespace Arctolite.Core.Apps.Input;

/// <summary>A rectangle in screen pixels (or DIPs: the maths doesn't care, as long as it's all the same).</summary>
public readonly record struct Box(double X, double Y, double W, double H)
{
    public double Right => X + W;
    public double Bottom => Y + H;
    public bool IsEmpty => W <= 0 || H <= 0;
    public bool Intersects(Box o) => X < o.Right && o.X < Right && Y < o.Bottom && o.Y < Bottom;
    public bool Contains(double x, double y) => x >= X && x < Right && y >= Y && y < Bottom;
}

public enum TextFieldKind { None, Text, Password }

/// <summary>Which focused UI Automation elements are text fields.</summary>
public static class TextFieldRules
{
    /// <summary>
    /// Decides from UI Automation properties. <paramref name="controlType"/> is the programmatic name without the
    /// "ControlType." prefix ("Edit", "Document", "ComboBox"). Edit boxes count unless they say they're read-only;
    /// documents (rich text, Notepad, contenteditable) only when they say they're editable (a browser's whole page is
    /// a read-only document), and combo boxes only when they're editable.
    /// </summary>
    public static TextFieldKind Classify(string? controlType, bool enabled, bool keyboardFocusable, bool isPassword,
        bool? valueReadOnly, bool hasTextPattern)
    {
        if (!enabled) return TextFieldKind.None;
        var ct = (controlType ?? "").Replace("ControlType.", "", StringComparison.Ordinal);
        bool text = ct switch
        {
            "Edit" => valueReadOnly != true,
            "Document" => valueReadOnly == false,
            "ComboBox" => valueReadOnly == false,
            _ => false,
        };
        if (!text) return TextFieldKind.None;
        if (!keyboardFocusable && ct != "Document") return TextFieldKind.None;
        return isPassword ? TextFieldKind.Password : TextFieldKind.Text;
    }
}

/// <summary>Where the text-field chip (🎤 ✍️) goes next to a focused field.</summary>
public static class ChipPlacement
{
    /// <summary>
    /// Outside the field's right edge, level with its first line; if there's no room on the right, inside the field
    /// against its right edge (wide fields), else above it, else below it. Always kept inside
    /// <paramref name="workArea"/>. Null when the field isn't on screen.
    /// </summary>
    public static Box? Place(Box field, Box workArea, double chipW, double chipH, double gap = 6)
    {
        if (field.IsEmpty || !field.Intersects(workArea)) return null;
        // Tall fields (a document, a comment box): line up with the first line, not the middle.
        double lineTop = field.H > chipH * 2.2 ? field.Y + Math.Min(8, field.H / 4) : field.Y + (field.H - chipH) / 2;
        Box pick;
        if (field.Right + gap + chipW <= workArea.Right)
            pick = new Box(field.Right + gap, lineTop, chipW, chipH);
        else if (field.W >= chipW * 4)
            pick = new Box(field.Right - chipW - gap, lineTop, chipW, chipH);
        else if (field.Y - gap - chipH >= workArea.Y)
            pick = new Box(field.Right - chipW, field.Y - gap - chipH, chipW, chipH);
        else
            pick = new Box(field.Right - chipW, field.Bottom + gap, chipW, chipH);
        double x = Math.Clamp(pick.X, workArea.X, Math.Max(workArea.X, workArea.Right - chipW));
        double y = Math.Clamp(pick.Y, workArea.Y, Math.Max(workArea.Y, workArea.Bottom - chipH));
        return new Box(x, y, chipW, chipH);
    }

    /// <summary>Whether a move is big enough to bother (small layout jitter doesn't move the chip: no shimmer).</summary>
    public static bool ShouldMove(Box from, Box to, double tolerance = 3) =>
        Math.Abs(from.X - to.X) > tolerance || Math.Abs(from.Y - to.Y) > tolerance;
}

/// <summary>
/// Decides when something that follows the focused text field (the chip, the auto-showing keyboard) is shown, so it
/// never flickers: it appears once focus has rested on a field for <see cref="ShowDelayMs"/>, moves (rather than
/// hiding and showing) when focus goes from one field to another, and hides only after focus has been away from text
/// fields for <see cref="HideDelayMs"/>. Typing on a hardware keyboard, or the user closing it, hides it for that
/// field until focus moves to another one. Times are milliseconds from any clock.
/// </summary>
public sealed class FieldPresence
{
    public int ShowDelayMs { get; init; } = 120;
    public int HideDelayMs { get; init; } = 350;
    public bool HideOnHardwareTyping { get; set; } = true;

    string? _field;          // the focused field (null: not a text field)
    long _since;             // when focus moved there
    string? _suppressedFor;  // hidden for this field (typing on hardware keyboard / closed by the user)
    bool _visible;
    string? _shownFor;

    public bool Visible => _visible;
    public string? ShownFor => _visible ? _shownFor : null;

    /// <summary>Focus moved: <paramref name="fieldId"/> is the text field's id, or null when it isn't a text field.</summary>
    public void Focus(string? fieldId, long now)
    {
        if (fieldId == _field) return;
        _field = fieldId;
        _since = now;
        if (fieldId is not null && fieldId != _suppressedFor) _suppressedFor = null; // a different field
    }

    /// <summary>A key was typed on a physical keyboard.</summary>
    public void HardwareKey()
    {
        if (!HideOnHardwareTyping || _field is null) return;
        _suppressedFor = _field;
        _visible = false;
    }

    /// <summary>The user closed it: stay hidden until another field gets focus.</summary>
    public void Dismiss()
    {
        _suppressedFor = _field;
        _visible = false;
    }

    /// <summary>
    /// 3.19: when <see cref="Tick"/> could next change something on its own (a show or hide delay running out), or null
    /// when only a new event can — so the caller arms a one-shot timer instead of ticking all the time.
    /// </summary>
    public long? NextChangeAt
    {
        get
        {
            if (_field is null) return _visible ? _since + HideDelayMs : null;
            if (_field == _suppressedFor || _visible) return null;
            return _since + ShowDelayMs;
        }
    }

    /// <summary>Re-evaluates; returns true when <see cref="Visible"/> or <see cref="ShownFor"/> changed.</summary>
    public bool Tick(long now)
    {
        bool was = _visible;
        var wasFor = _shownFor;
        if (_field is null)
        {
            if (_visible && now - _since >= HideDelayMs) _visible = false;
        }
        else if (_field == _suppressedFor)
        {
            _visible = false;
        }
        else if (_visible)
        {
            _shownFor = _field; // moved to another field: follow it at once
        }
        else if (now - _since >= ShowDelayMs)
        {
            _visible = true;
            _shownFor = _field;
        }
        return was != _visible || (_visible && wasFor != _shownFor);
    }
}
