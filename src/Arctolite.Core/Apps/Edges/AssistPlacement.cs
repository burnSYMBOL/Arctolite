namespace Arctolite.Core.Apps.Edges;

/// <summary>Where the floating Assist button rests: an edge of the work area and how far along it (0–1).</summary>
public sealed class AssistSpot
{
    public EdgeSide Side { get; set; } = EdgeSide.Right;
    public double Along { get; set; } = 0.62;
}

/// <summary>
/// The floating Assist button's movement rules (pure, DIPs): it snaps to the nearest side after a drag (like
/// AssistiveTouch), remembers its spot as edge + fraction so it survives resolution and scaling changes, and steps out
/// of the way of the text caret.
/// </summary>
public static class AssistPlacement
{
    /// <summary>The edge nearest to a button centred at (cx, cy). Left/right win unless top/bottom is much closer.</summary>
    public static AssistSpot Snap(double cx, double cy, double size, DRect work)
    {
        double l = cx - work.X, r = work.Right - cx, t = cy - work.Y, b = work.Bottom - cy;
        double side = Math.Min(l, r), vert = Math.Min(t, b);
        var spot = new AssistSpot();
        // Like iOS: it prefers the sides; it only parks at the top or bottom when dropped right next to them.
        if (vert < size * 0.75 && vert < side)
        {
            spot.Side = t <= b ? EdgeSide.Top : EdgeSide.Bottom;
            spot.Along = Fraction(cx, work.X, work.Width, size);
        }
        else
        {
            spot.Side = l <= r ? EdgeSide.Left : EdgeSide.Right;
            spot.Along = Fraction(cy, work.Y, work.Height, size);
        }
        return spot;
    }

    /// <summary>The button's top-left corner for a spot, <paramref name="margin"/> in from the edge.</summary>
    public static (double X, double Y) Position(AssistSpot spot, double size, DRect work, double margin)
    {
        double along = Math.Clamp(double.IsFinite(spot.Along) ? spot.Along : 0.5, 0, 1);
        double x, y;
        switch (spot.Side)
        {
            case EdgeSide.Left: x = work.X + margin; y = work.Y + margin + along * Math.Max(0, work.Height - size - 2 * margin); break;
            case EdgeSide.Top: y = work.Y + margin; x = work.X + margin + along * Math.Max(0, work.Width - size - 2 * margin); break;
            case EdgeSide.Bottom: y = work.Bottom - margin - size; x = work.X + margin + along * Math.Max(0, work.Width - size - 2 * margin); break;
            default: x = work.Right - margin - size; y = work.Y + margin + along * Math.Max(0, work.Height - size - 2 * margin); break;
        }
        return (x, y);
    }

    /// <summary>
    /// When the button (at its spot) would cover the caret (inflated by <paramref name="clearance"/>), the spot moved
    /// along its edge to the nearest place clear of it; otherwise the same spot. Null caret = no change.
    /// </summary>
    public static AssistSpot AvoidCaret(AssistSpot spot, double size, DRect work, double margin, DRect? caret, double clearance = 36)
    {
        if (caret is not { } c) return spot;
        var zone = c.Inflate(clearance);
        var (x, y) = Position(spot, size, work, margin);
        if (!new DRect(x, y, size, size).Intersects(zone)) return spot;
        bool vertical = spot.Side is EdgeSide.Left or EdgeSide.Right;
        double travel = vertical ? Math.Max(1, work.Height - size - 2 * margin) : Math.Max(1, work.Width - size - 2 * margin);
        double origin = vertical ? work.Y + margin : work.X + margin;
        // Two candidates: just before the caret zone and just after it.
        double before = ((vertical ? zone.Y : zone.X) - size - origin) / travel;
        double after = ((vertical ? zone.Bottom : zone.Right) - origin) / travel;
        var options = new List<double>();
        if (before >= 0) options.Add(before);
        if (after <= 1) options.Add(after);
        if (options.Count == 0) return spot; // the caret zone covers the whole edge: nowhere better
        double best = options.OrderBy(o => Math.Abs(o - spot.Along)).First();
        return new AssistSpot { Side = spot.Side, Along = Math.Clamp(best, 0, 1) };
    }

    static double Fraction(double centre, double start, double length, double size)
    {
        double travel = length - size;
        return travel <= 0 ? 0.5 : Math.Clamp((centre - size / 2 - start) / travel, 0, 1);
    }
}

/// <summary>A keyboard shortcut as text ("Ctrl+Alt+Space") and as Win32 RegisterHotKey values.</summary>
public readonly record struct Hotkey(uint Modifiers, uint Key)
{
    public const uint Alt = 1, Ctrl = 2, Shift = 4, Win = 8;

    /// <summary>Parses "Ctrl+Alt+O", "win+shift+f5", "Ctrl+Alt+Space"… Null for empty, "Off" or anything without a modifier.</summary>
    public static Hotkey? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Trim().Equals("off", StringComparison.OrdinalIgnoreCase)) return null;
        uint mods = 0, key = 0;
        foreach (var raw in text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var p = raw.ToLowerInvariant();
            switch (p)
            {
                case "ctrl" or "control": mods |= Ctrl; continue;
                case "alt": mods |= Alt; continue;
                case "shift": mods |= Shift; continue;
                case "win" or "windows": mods |= Win; continue;
            }
            if (key != 0) return null;
            key = KeyCode(p);
            if (key == 0) return null;
        }
        if (key == 0 || mods == 0) return null;
        return new Hotkey(mods, key);
    }

    static uint KeyCode(string p)
    {
        if (p.Length == 1 && p[0] is >= 'a' and <= 'z') return (uint)char.ToUpperInvariant(p[0]);
        if (p.Length == 1 && p[0] is >= '0' and <= '9') return p[0];
        if (p.Length >= 2 && p[0] == 'f' && int.TryParse(p[1..], out var f) && f is >= 1 and <= 24) return (uint)(0x70 + f - 1);
        return p switch
        {
            "space" => 0x20, "tab" => 0x09, "enter" or "return" => 0x0D, "esc" or "escape" => 0x1B,
            "home" => 0x24, "end" => 0x23, "pageup" => 0x21, "pagedown" => 0x22, "insert" => 0x2D, "delete" or "del" => 0x2E,
            "left" => 0x25, "up" => 0x26, "right" => 0x27, "down" => 0x28,
            "`" or "backtick" => 0xC0, "," => 0xBC, "." => 0xBE, "/" => 0xBF, ";" => 0xBA, "-" => 0xBD, "=" => 0xBB,
            _ => 0,
        };
    }

    public override string ToString()
    {
        var parts = new List<string>();
        if ((Modifiers & Ctrl) != 0) parts.Add("Ctrl");
        if ((Modifiers & Alt) != 0) parts.Add("Alt");
        if ((Modifiers & Shift) != 0) parts.Add("Shift");
        if ((Modifiers & Win) != 0) parts.Add("Win");
        parts.Add(Key switch
        {
            0x20 => "Space", 0x09 => "Tab", 0x0D => "Enter", 0x1B => "Esc", 0x24 => "Home", 0x23 => "End", 0x21 => "PageUp", 0x22 => "PageDown",
            0x2D => "Insert", 0x2E => "Delete", 0x25 => "Left", 0x26 => "Up", 0x27 => "Right", 0x28 => "Down", 0xC0 => "`",
            0xBC => ",", 0xBE => ".", 0xBF => "/", 0xBA => ";", 0xBD => "-", 0xBB => "=",
            >= 0x70 and <= 0x87 => "F" + (Key - 0x70 + 1),
            _ => ((char)Key).ToString(),
        });
        return string.Join("+", parts);
    }
}

/// <summary>Search over the action list ("vol" finds "Volume up"; every word must match a name, category or key).</summary>
public static class ActionSearch
{
    /// <summary>A match score (higher is better), or -1 when the item doesn't match.</summary>
    public static int Score(string query, string name, string category, string key)
    {
        if (string.IsNullOrWhiteSpace(query)) return 0;
        int score = 0;
        foreach (var word in query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int w = -1;
            if (name.StartsWith(word, StringComparison.OrdinalIgnoreCase)) w = 30;
            else if (name.Split(' ', '-', '(', ')').Any(p => p.StartsWith(word, StringComparison.OrdinalIgnoreCase))) w = 20;
            else if (name.Contains(word, StringComparison.OrdinalIgnoreCase)) w = 10;
            else if (category.StartsWith(word, StringComparison.OrdinalIgnoreCase) || key.Contains(word, StringComparison.OrdinalIgnoreCase)) w = 5;
            if (w < 0) return -1;
            score += w;
        }
        return score;
    }
}
