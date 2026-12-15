using System.Globalization;

namespace Arctolite.Core.Apps.Input;

/// <summary>
/// Press-and-hold alternatives (accents and related symbols), like the iPad: hold "e" for è é ê ë…
/// </summary>
public static class AccentMap
{
    static readonly Dictionary<string, string[]> Map = new()
    {
        ["a"] = new[] { "à", "á", "â", "ä", "æ", "ã", "å", "ā", "ą" },
        ["c"] = new[] { "ç", "ć", "č" },
        ["d"] = new[] { "ð", "ď" },
        ["e"] = new[] { "è", "é", "ê", "ë", "ē", "ė", "ę", "ě" },
        ["g"] = new[] { "ğ" },
        ["i"] = new[] { "ì", "í", "î", "ï", "ī", "į", "ı" },
        ["l"] = new[] { "ł", "ľ" },
        ["n"] = new[] { "ñ", "ń", "ň" },
        ["o"] = new[] { "ò", "ó", "ô", "ö", "õ", "ø", "ō", "œ", "ő" },
        ["r"] = new[] { "ř" },
        ["s"] = new[] { "ß", "ś", "š", "ş" },
        ["t"] = new[] { "ť", "þ" },
        ["u"] = new[] { "ù", "ú", "û", "ü", "ū", "ů", "ű" },
        ["y"] = new[] { "ý", "ÿ" },
        ["z"] = new[] { "ž", "ź", "ż" },
        ["е"] = new[] { "ё" },
        ["ь"] = new[] { "ъ" },
        ["."] = new[] { "…", "·" },
        [","] = new[] { ";", "„" },
        ["-"] = new[] { "–", "—", "•" },
        ["$"] = new[] { "€", "£", "¥", "₩", "₹", "¢" },
        ["\""] = new[] { "“", "”", "„", "«", "»" },
        ["'"] = new[] { "‘", "’", "‚", "‹", "›" },
        ["?"] = new[] { "¿" },
        ["!"] = new[] { "¡" },
        ["0"] = new[] { "°" },
        ["&"] = new[] { "§" },
        ["%"] = new[] { "‰" },
        ["/"] = new[] { "\\" },
        ["="] = new[] { "≠", "≈" },
        ["<"] = new[] { "≤", "«" },
        [">"] = new[] { "≥", "»" },
        ["*"] = new[] { "×", "•" },
        ["+"] = new[] { "±" },
        ["1"] = new[] { "¹", "½", "⅓", "¼" },
        ["2"] = new[] { "²", "⅔" },
        ["3"] = new[] { "³", "¾" },
    };

    /// <summary>The alternatives for a key's text (upper-case when <paramref name="upper"/>); empty when it has none.</summary>
    public static IReadOnlyList<string> For(string text, bool upper = false, CultureInfo? culture = null)
    {
        if (string.IsNullOrEmpty(text)) return Array.Empty<string>();
        var c = culture ?? CultureInfo.InvariantCulture;
        if (!Map.TryGetValue(text.ToLower(c), out var list)) return Array.Empty<string>();
        // ß and ı have no upper-case partner worth typing; the rest follow the shift state.
        return upper ? list.Select(s => s is "ß" or "ı" ? s : s.ToUpper(c)).Distinct().ToArray() : list;
    }

    public static bool Has(string text) => For(text).Count > 0;

    /// <summary>Which alternative the finger is over: <paramref name="dx"/> from the popup's left edge.</summary>
    public static int IndexAt(double dx, double cellWidth, int count)
    {
        if (count <= 0) return -1;
        if (cellWidth <= 0) return 0;
        return Math.Clamp((int)Math.Floor(dx / cellWidth), 0, count - 1);
    }

    /// <summary>
    /// Where the popup goes: centred on the key, kept inside the keyboard ([0, <paramref name="containerWidth"/>]).
    /// Returns its left edge.
    /// </summary>
    public static double PopupLeft(double keyCenterX, double cellWidth, int count, double containerWidth)
    {
        double w = cellWidth * Math.Max(1, count);
        double left = keyCenterX - w / 2;
        return Math.Clamp(left, 0, Math.Max(0, containerWidth - w));
    }
}

/// <summary>Off, on for the next character, or locked (caps lock / a locked modifier).</summary>
public enum StickyState { Off, Once, Locked }

/// <summary>
/// Shift (and Ctrl, Alt, Win) on a touch keyboard: tap for the next key, double-tap to lock, tap again to release.
/// Holding it while pressing other keys works like a hardware modifier (it lets go when released).
/// </summary>
public sealed class StickyKey
{
    public int DoubleTapMs { get; init; } = 350;
    public StickyState State { get; private set; }
    long _lastTap = long.MinValue / 2;
    bool _down, _usedWhileDown;

    public bool Active => State != StickyState.Off || _down;

    /// <summary>The key went down (times in milliseconds).</summary>
    public void Press(long nowMs)
    {
        _down = true;
        _usedWhileDown = false;
        bool doubleTap = nowMs - _lastTap <= DoubleTapMs;
        State = State switch
        {
            StickyState.Off => StickyState.Once,
            StickyState.Once => doubleTap ? StickyState.Locked : StickyState.Off,
            _ => StickyState.Off,
        };
        _lastTap = nowMs;
    }

    /// <summary>The key came up; if other keys were typed while it was held, it lets go.</summary>
    public void Release()
    {
        if (_down && _usedWhileDown && State == StickyState.Once) State = StickyState.Off;
        _down = false;
    }

    /// <summary>Another key was typed with this one active: a one-shot press is used up.</summary>
    public void Consume()
    {
        if (_down) _usedWhileDown = true;
        else if (State == StickyState.Once) State = StickyState.Off;
    }

    public void Set(StickyState s) { State = s; _down = false; }
}

/// <summary>
/// The space bar as a trackpad: drag on it (or hold it) to move the text cursor. Feeds finger movement and returns
/// how many arrow-key presses to send, keeping the remainder so slow drags still move.
/// </summary>
public sealed class CursorTrackpad
{
    public double StepX { get; init; } = 14;
    public double StepY { get; init; } = 26;
    /// <summary>A horizontal drag this long (DIPs) on the space bar starts the trackpad.</summary>
    public const double StartDistance = 18;
    /// <summary>Or holding the space bar this long.</summary>
    public const int HoldMs = 450;

    double _rx, _ry;

    public static bool ShouldStart(double dx, double dy, long heldMs) =>
        Math.Abs(dx) >= StartDistance && Math.Abs(dx) > Math.Abs(dy) || heldMs >= HoldMs && Math.Abs(dx) < StartDistance && Math.Abs(dy) < StartDistance;

    public void Reset() { _rx = 0; _ry = 0; }

    /// <summary>Movement since the last call → (right presses (negative: left), down presses (negative: up)).</summary>
    public (int X, int Y) Feed(double dx, double dy)
    {
        _rx += dx;
        _ry += dy;
        int x = (int)(_rx / StepX), y = (int)(_ry / StepY);
        _rx -= x * StepX;
        _ry -= y * StepY;
        return (x, y);
    }
}

/// <summary>What the typing assistant wants done after a key.</summary>
public enum AssistAction { None, PeriodForDoubleSpace }

/// <summary>
/// iPad typing niceties for keys typed on our keyboard: two spaces quickly after a word become ". ", and the next
/// letter after a sentence end (or at the start) is capitalised. It only knows what was typed on the keyboard, so
/// moving the cursor, switching fields or using the hardware keyboard resets it.
/// </summary>
public sealed class TypingAssist
{
    public bool DoubleSpacePeriod { get; set; } = true;
    public bool AutoCapitalize { get; set; } = true;
    public int DoubleSpaceMs { get; init; } = 650;

    readonly List<char> _recent = new();
    long _lastSpace = long.MinValue / 2;

    /// <summary>The field changed or the cursor moved: forget what was typed (no automatic capital).</summary>
    public void Reset(bool startOfField = false)
    {
        _recent.Clear();
        if (startOfField) _recent.Add('\n');
    }

    public void Typed(string text)
    {
        foreach (var ch in text) _recent.Add(ch);
        if (_recent.Count > 8) _recent.RemoveRange(0, _recent.Count - 8);
    }

    public void Backspace() { if (_recent.Count > 0) _recent.RemoveAt(_recent.Count - 1); }

    /// <summary>A space is about to be typed. Returns <see cref="AssistAction.PeriodForDoubleSpace"/> when the previous
    /// space (typed just now after a letter or digit) should become ". " instead.</summary>
    public AssistAction Space(long nowMs)
    {
        var act = AssistAction.None;
        if (DoubleSpacePeriod && nowMs - _lastSpace <= DoubleSpaceMs && _recent.Count >= 2
            && _recent[^1] == ' ' && char.IsLetterOrDigit(_recent[^2]))
        {
            act = AssistAction.PeriodForDoubleSpace;
            _recent.RemoveAt(_recent.Count - 1);
            _recent.Add('.');
            _recent.Add(' ');
            _lastSpace = long.MinValue / 2;
            return act;
        }
        _recent.Add(' ');
        _lastSpace = nowMs;
        return act;
    }

    /// <summary>Whether the next letter should be a capital.</summary>
    public bool WantsCapital
    {
        get
        {
            if (!AutoCapitalize || _recent.Count == 0) return false;
            int i = _recent.Count - 1;
            if (_recent[i] == '\n') return true;
            if (_recent[i] != ' ') return false;
            while (i >= 0 && _recent[i] == ' ') i--;
            return i >= 0 && _recent[i] is '.' or '!' or '?' or '\n';
        }
    }
}

/// <summary>A short "tick" for key presses, made here so there's no sound file to ship.</summary>
public static class ClickSound
{
    /// <summary>A mono 16-bit WAV: a few milliseconds of a decaying 1.6 kHz tone with a soft noise attack.</summary>
    public static byte[] Wav(int sampleRate = 44100, int ms = 22, double volume = 0.35)
    {
        int n = sampleRate * ms / 1000;
        var data = new short[n];
        var rnd = new Random(7);
        for (int i = 0; i < n; i++)
        {
            double t = (double)i / sampleRate;
            double env = Math.Exp(-t * 260);
            double s = Math.Sin(2 * Math.PI * 1600 * t) * 0.7 + (rnd.NextDouble() * 2 - 1) * 0.3 * Math.Exp(-t * 900);
            data[i] = (short)Math.Clamp(s * env * volume * short.MaxValue, short.MinValue, short.MaxValue);
        }
        using var ms_ = new MemoryStream();
        using var w = new BinaryWriter(ms_);
        int bytes = n * 2;
        w.Write("RIFF"u8.ToArray()); w.Write(36 + bytes); w.Write("WAVE"u8.ToArray());
        w.Write("fmt "u8.ToArray()); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(sampleRate); w.Write(sampleRate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8.ToArray()); w.Write(bytes);
        foreach (var s in data) w.Write(s);
        w.Flush();
        return ms_.ToArray();
    }
}
