using System.Globalization;

namespace Arctolite.Core.Apps.Input;

/// <summary>What a key on the on-screen keyboard does.</summary>
public enum KeyKind
{
    /// <summary>Types <see cref="KeyDef.Text"/> (or its shifted form).</summary>
    Char,
    Shift, Backspace, Enter, Space, Tab, Esc,
    /// <summary>Switches to <see cref="KeyDef.Target"/>.</summary>
    Layer,
    /// <summary>Cycles the letter layout (the user's Windows input languages).</summary>
    Globe,
    /// <summary>Hides the keyboard.</summary>
    Hide,
    Ctrl, Alt, Win,
    Left, Right, Up, Down,
    /// <summary>Shows the clipboard row.</summary>
    Clipboard,
}

/// <summary>The keyboard's pages.</summary>
public enum KeyLayer { Letters, Numbers, Symbols, Emoji, NumPad }

/// <summary>
/// One key. <see cref="Width"/> is in key units (a letter key is 1). For <see cref="KeyKind.Char"/> keys,
/// <see cref="Text"/> is typed; with Shift, <see cref="ShiftText"/> (or the upper-case text); a downward swipe on the
/// key types <see cref="Secondary"/> (the small character drawn on the key, like the iPad's flick keys).
/// </summary>
public sealed record KeyDef(KeyKind Kind, string Label, double Width = 1)
{
    public string Text { get; init; } = "";
    public string? ShiftText { get; init; }
    public string? Secondary { get; init; }
    public KeyLayer? Target { get; init; }

    /// <summary>What the key types with or without shift (letters follow <paramref name="culture"/>'s casing: Turkish i/İ).</summary>
    public string Output(bool shifted, CultureInfo? culture = null)
    {
        if (!shifted) return Text;
        return ShiftText ?? Text.ToUpper(culture ?? CultureInfo.InvariantCulture);
    }

    /// <summary>What's drawn on the key in this shift state.</summary>
    public string Face(bool shifted, CultureInfo? culture = null) => Kind == KeyKind.Char ? Output(shifted, culture) : Label;

    public bool IsModifier => Kind is KeyKind.Shift or KeyKind.Ctrl or KeyKind.Alt or KeyKind.Win;

    public static KeyDef Char(string text, string? secondary = null, string? shift = null, double width = 1) =>
        new(KeyKind.Char, text, width) { Text = text, Secondary = secondary, ShiftText = shift };
}

/// <summary>A keyboard page: rows of keys, top to bottom.</summary>
public sealed record KeyboardLayout(string Id, string Name, KeyLayer Layer, IReadOnlyList<IReadOnlyList<KeyDef>> Rows)
{
    /// <summary>The widest row in key units (rows are stretched to the same width).</summary>
    public double Units => Rows.Count == 0 ? 0 : Rows.Max(r => r.Sum(k => k.Width));

    public IEnumerable<KeyDef> AllKeys => Rows.SelectMany(r => r);
}

/// <summary>
/// The keyboard's layouts: letters for the user's input language (QWERTY, AZERTY, QWERTZ, Spanish, Nordic, Danish /
/// Norwegian, Russian), numbers, symbols and a number pad. Keys type Unicode, so the layout shown never has to match
/// the Windows keyboard layout of the app being typed into.
/// </summary>
public static class KeyboardLayouts
{
    public const string Qwerty = "qwerty", Azerty = "azerty", Qwertz = "qwertz", Spanish = "es", Nordic = "nordic", DanishNorwegian = "da-no", Russian = "ru";

    public static readonly IReadOnlyList<(string Id, string Name)> LetterLayouts = new[]
    {
        (Qwerty, "English (QWERTY)"), (Azerty, "Français (AZERTY)"), (Qwertz, "Deutsch (QWERTZ)"), (Spanish, "Español"),
        (Nordic, "Svenska / Suomi"), (DanishNorwegian, "Dansk / Norsk"), (Russian, "Русский"),
    };

    /// <summary>The letter layout for a culture name ("fr-FR", "de-CH", "sv", …); QWERTY when there's no better match.</summary>
    public static string ForCulture(string? culture)
    {
        if (string.IsNullOrWhiteSpace(culture)) return Qwerty;
        var c = culture.Trim().ToLowerInvariant();
        var lang = c.Split('-', '_')[0];
        return lang switch
        {
            "fr" when c is "fr-ca" => Qwerty, // Canadian French typists use QWERTY
            "fr" => Azerty,
            "de" or "cs" or "sk" or "hu" or "sl" or "hr" => Qwertz,
            "es" or "ca" or "gl" or "eu" => Spanish,
            "sv" or "fi" => Nordic,
            "da" or "nb" or "nn" or "no" => DanishNorwegian,
            "ru" => Russian,
            _ => Qwerty,
        };
    }

    /// <summary>The layout name shown on the globe key's menu.</summary>
    public static string NameOf(string id) => LetterLayouts.FirstOrDefault(l => l.Id == id).Name ?? "English (QWERTY)";

    // The iPad's flick characters: swipe down on a letter for these (same places whatever the letters are).
    static readonly string[] TopFlick = { "1", "2", "3", "4", "5", "6", "7", "8", "9", "0", "-", "=" };
    static readonly string[] MidFlick = { "@", "#", "$", "&", "*", "(", ")", "'", "\"", "+", "%" };
    static readonly string[] LowFlick = { "%", "-", "+", "=", "/", ";", ":", "_", "~" };

    static List<KeyDef> Letters(string letters, string[] flick)
    {
        var row = new List<KeyDef>();
        var parts = letters.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < parts.Length; i++) row.Add(KeyDef.Char(parts[i], i < flick.Length ? flick[i] : null));
        return row;
    }

    static KeyDef L(KeyKind kind, string label, double width = 1, KeyLayer? target = null) => new(kind, label, width) { Target = target };

    /// <summary>The bottom row shared by the letter, number and symbol pages.</summary>
    static List<KeyDef> BottomRow(KeyLayer current)
    {
        var other = current == KeyLayer.Letters ? KeyLayer.Numbers : KeyLayer.Letters;
        string otherLabel = other == KeyLayer.Letters ? "ABC" : ".?123";
        return new List<KeyDef>
        {
            L(KeyKind.Layer, otherLabel, 1.5, other),
            L(KeyKind.Layer, "☺", 1, KeyLayer.Emoji),
            L(KeyKind.Ctrl, "ctrl", 1),
            L(KeyKind.Win, "⊞", 1),
            L(KeyKind.Alt, "alt", 1),
            L(KeyKind.Space, "", 5),
            L(KeyKind.Left, "◀", 1),
            L(KeyKind.Right, "▶", 1),
            L(KeyKind.Hide, "⌨", 1.5),
        };
    }

    /// <summary>A letter page.</summary>
    public static KeyboardLayout Letters(string id)
    {
        (string r0, string r1, string r2) = id switch
        {
            Azerty => ("a z e r t y u i o p", "q s d f g h j k l m", "w x c v b n"),
            Qwertz => ("q w e r t z u i o p ü", "a s d f g h j k l ö ä", "y x c v b n m"),
            Spanish => ("q w e r t y u i o p", "a s d f g h j k l ñ", "z x c v b n m"),
            Nordic => ("q w e r t y u i o p å", "a s d f g h j k l ö ä", "z x c v b n m"),
            DanishNorwegian => ("q w e r t y u i o p å", "a s d f g h j k l æ ø", "z x c v b n m"),
            Russian => ("й ц у к е н г ш щ з х", "ф ы в а п р о л д ж э", "я ч с м и т ь б ю"),
            _ => ("q w e r t y u i o p", "a s d f g h j k l", "z x c v b n m"),
        };
        var row0 = new List<KeyDef> { L(KeyKind.Tab, "tab", 1.5) };
        row0.AddRange(Letters(r0, TopFlick));
        row0.Add(L(KeyKind.Backspace, "⌫", 1.5));
        var row1 = new List<KeyDef> { L(KeyKind.Clipboard, "📋", 1.75) };
        row1.AddRange(Letters(r1, MidFlick));
        row1.Add(L(KeyKind.Enter, "return", 2));
        var row2 = new List<KeyDef> { L(KeyKind.Shift, "⇧", 2.25) };
        row2.AddRange(Letters(r2, LowFlick));
        if (id == Azerty) row2.Add(KeyDef.Char("'", "\"", "\""));
        row2.Add(KeyDef.Char(",", "!", "!"));
        row2.Add(KeyDef.Char(".", "?", "?"));
        row2.Add(L(KeyKind.Shift, "⇧", 1.75));
        return new KeyboardLayout(id, NameOf(id), KeyLayer.Letters, new[] { row0, row1, row2, BottomRow(KeyLayer.Letters) });
    }

    /// <summary>Numbers and common punctuation (the "123" page).</summary>
    public static KeyboardLayout Numbers()
    {
        var row0 = new List<KeyDef> { L(KeyKind.Esc, "esc", 1.5) };
        foreach (var d in "1234567890") row0.Add(KeyDef.Char(d.ToString()));
        row0.Add(L(KeyKind.Backspace, "⌫", 1.5));
        var row1 = new List<KeyDef> { L(KeyKind.Clipboard, "📋", 1.75) };
        foreach (var s in new[] { "-", "/", ":", ";", "(", ")", "$", "&", "@" }) row1.Add(KeyDef.Char(s));
        row1.Add(L(KeyKind.Enter, "return", 2));
        var row2 = new List<KeyDef> { L(KeyKind.Layer, "#+=", 2.25, KeyLayer.Symbols) };
        foreach (var s in new[] { "\"", "'", "!", "?", ",", ".", "*", "#" }) row2.Add(KeyDef.Char(s));
        row2.Add(L(KeyKind.Up, "▲", 1));
        row2.Add(L(KeyKind.Layer, "123⌗", 1.75, KeyLayer.NumPad));
        return new KeyboardLayout("numbers", "Numbers", KeyLayer.Numbers, new[] { row0, row1, row2, BottomRow(KeyLayer.Numbers) });
    }

    /// <summary>Less common symbols (the "#+=" page).</summary>
    public static KeyboardLayout Symbols()
    {
        var row0 = new List<KeyDef> { L(KeyKind.Esc, "esc", 1.5) };
        foreach (var s in new[] { "[", "]", "{", "}", "#", "%", "^", "*", "+", "=" }) row0.Add(KeyDef.Char(s));
        row0.Add(L(KeyKind.Backspace, "⌫", 1.5));
        var row1 = new List<KeyDef> { L(KeyKind.Clipboard, "📋", 1.75) };
        foreach (var s in new[] { "_", "\\", "|", "~", "<", ">", "€", "£", "•" }) row1.Add(KeyDef.Char(s));
        row1.Add(L(KeyKind.Enter, "return", 2));
        var row2 = new List<KeyDef> { L(KeyKind.Layer, "123", 2.25, KeyLayer.Numbers) };
        foreach (var s in new[] { "`", "¥", "°", "…", "©", "§", "¶", "™" }) row2.Add(KeyDef.Char(s));
        row2.Add(L(KeyKind.Down, "▼", 1));
        row2.Add(L(KeyKind.Layer, "123⌗", 1.75, KeyLayer.NumPad));
        return new KeyboardLayout("symbols", "Symbols", KeyLayer.Symbols, new[] { row0, row1, row2, BottomRow(KeyLayer.Symbols) });
    }

    /// <summary>A calculator-style number pad with the four operators.</summary>
    public static KeyboardLayout NumPad()
    {
        KeyDef C(string s) => KeyDef.Char(s);
        var rows = new List<IReadOnlyList<KeyDef>>
        {
            new[] { C("+"), C("7"), C("8"), C("9"), L(KeyKind.Backspace, "⌫", 1.5) },
            new[] { C("-"), C("4"), C("5"), C("6"), L(KeyKind.Tab, "tab", 1.5) },
            new[] { C("*"), C("1"), C("2"), C("3"), L(KeyKind.Enter, "return", 1.5) },
            new[] { C("/"), L(KeyKind.Layer, "ABC", 1, KeyLayer.Letters), C("0"), C("."), L(KeyKind.Hide, "⌨", 1.5) },
        };
        return new KeyboardLayout("numpad", "Number pad", KeyLayer.NumPad, rows);
    }

    public static KeyboardLayout For(KeyLayer layer, string letters) => layer switch
    {
        KeyLayer.Numbers => Numbers(),
        KeyLayer.Symbols => Symbols(),
        KeyLayer.NumPad => NumPad(),
        _ => Letters(letters),
    };

    /// <summary>
    /// Splits a row into a left and a right half at the middle of its width (the split keyboard). A space bar that
    /// straddles the middle becomes a space bar on each side (each half as wide).
    /// </summary>
    public static (List<KeyDef> Left, List<KeyDef> Right) SplitRow(IReadOnlyList<KeyDef> row)
    {
        double total = row.Sum(k => k.Width), half = total / 2, x = 0;
        var left = new List<KeyDef>();
        var right = new List<KeyDef>();
        foreach (var k in row)
        {
            double start = x, end = x + k.Width, mid = (start + end) / 2;
            x = end;
            if (start < half - 1e-9 && end > half + 1e-9 && k.Kind == KeyKind.Space)
            {
                left.Add(k with { Width = half - start });
                right.Add(k with { Width = end - half });
                continue;
            }
            if (mid <= half) left.Add(k); else right.Add(k);
        }
        return (left, right);
    }
}
