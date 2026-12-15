using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Arctolite.UI.Apps.AI;

// The chat screen's pure logic (no WPF): picture sizing, slash commands, answer versions, maths text, citation
// tidying, page links and a few small decisions. Linked into Arctolite.Tests, so keep it free of UI types.

/// <summary>How big an attached picture is sent: its longest side at most <see cref="MaxSide"/> pixels.</summary>
public static class ImageFit
{
    public const int MaxSide = 1280;
    public const int JpegQuality = 85;

    /// <summary>The size to scale (w × h) to so the longest side is at most <paramref name="max"/> (never enlarged; at least 1 px).</summary>
    public static (int Width, int Height, bool Scaled) Size(int width, int height, int max = MaxSide)
    {
        if (width <= 0 || height <= 0) return (Math.Max(0, width), Math.Max(0, height), false);
        int longest = Math.Max(width, height);
        if (longest <= max) return (width, height, false);
        double k = max / (double)longest;
        int w = Math.Max(1, (int)Math.Round(width * k));
        int h = Math.Max(1, (int)Math.Round(height * k));
        if (width >= height) w = max; else h = max;
        return (w, h, true);
    }

    /// <summary>EXIF orientation (1–8) as a clockwise rotation in degrees and whether it's mirrored first.</summary>
    public static (int Degrees, bool Mirror) Orientation(int exif) => exif switch
    {
        2 => (0, true), 3 => (180, false), 4 => (180, true), 5 => (90, true), 6 => (90, false), 7 => (270, true), 8 => (270, false),
        _ => (0, false),
    };
}

/// <summary>"/" commands in the composer: "/wea" shows the tools list filtered to "wea"; "/weather Paris" forces that tool.</summary>
public static class SlashCommands
{
    /// <summary>What's typed after "/" while the tools list should show ("/" alone gives ""), or null when it shouldn't.</summary>
    public static string? Query(string? text)
    {
        if (string.IsNullOrEmpty(text) || text[0] != '/') return null;
        var rest = text[1..];
        if (rest.Length > 24 || rest.Any(char.IsWhiteSpace) || rest.Contains('/')) return null;
        return rest;
    }

    /// <summary>The items matching the query, best first: key starts with it, then name starts with it, then contains.</summary>
    public static List<T> Filter<T>(IEnumerable<T> items, Func<T, string> key, Func<T, string> name, string query, int max = 8)
    {
        var q = query.Trim().ToLowerInvariant();
        var ranked = new List<(T Item, int Rank, int Order)>();
        int order = 0;
        foreach (var it in items)
        {
            var k = key(it).ToLowerInvariant();
            var n = name(it).ToLowerInvariant();
            int rank = q.Length == 0 ? 0
                : k.StartsWith(q, StringComparison.Ordinal) ? 0
                : n.StartsWith(q, StringComparison.Ordinal) ? 1
                : n.Split(' ', '-', '/').Any(w => w.StartsWith(q, StringComparison.Ordinal)) ? 2
                : k.Contains(q, StringComparison.Ordinal) || n.Contains(q, StringComparison.Ordinal) ? 3
                : -1;
            if (rank >= 0) ranked.Add((it, rank, order));
            order++;
        }
        return ranked.OrderBy(r => r.Rank).ThenBy(r => r.Order).Take(max).Select(r => r.Item).ToList();
    }

    /// <summary>"/weather Paris" → ("weather", "Paris") when <paramref name="isKey"/> knows the key; otherwise (null, text).</summary>
    public static (string? Key, string Text) Parse(string text, Func<string, bool> isKey)
    {
        var t = text.TrimStart();
        if (t.Length < 2 || t[0] != '/') return (null, text);
        int end = 1;
        while (end < t.Length && !char.IsWhiteSpace(t[end])) end++;
        var key = t[1..end];
        if (key.Length == 0 || key.Contains('/') || !isKey(key)) return (null, text);
        return (key, t[end..].Trim());
    }
}

/// <summary>
/// The versions of one answer (Regenerate, "Answer with another model", Compare): a list and which one is shown.
/// Adding one shows it; switching never goes past either end.
/// </summary>
public sealed class AnswerVersions<T>
{
    readonly List<T> _items = new();
    public int Index { get; private set; } = -1;
    public int Count => _items.Count;
    public T Current => _items[Index];
    public IReadOnlyList<T> All => _items;
    public bool CanPrev => Index > 0;
    public bool CanNext => Index >= 0 && Index < _items.Count - 1;
    /// <summary>"2/3" (1-based).</summary>
    public string Label => Count == 0 ? "" : $"{Index + 1}/{Count}";

    public AnswerVersions(T first) { _items.Add(first); Index = 0; }

    /// <summary>Adds a version and shows it; returns its index.</summary>
    public int Add(T item) { _items.Add(item); Index = _items.Count - 1; return Index; }

    /// <summary>Saves the shown version (after it changed: streamed, continued).</summary>
    public void ReplaceCurrent(T item) { if (Index >= 0) _items[Index] = item; }

    public T this[int i] => _items[i];

    /// <summary>Shows the version <paramref name="delta"/> away (−1 = previous); false when there's none.</summary>
    public bool Move(int delta)
    {
        int to = Index + delta;
        if (delta == 0 || to < 0 || to >= _items.Count) return false;
        Index = to;
        return true;
    }

    public bool Select(int index)
    {
        if (index < 0 || index >= _items.Count || index == Index) return false;
        Index = index;
        return true;
    }
}

/// <summary>
/// LaTeX maths as readable text (no renderer: Greek letters, operators, super/subscripts in Unicode, \frac as a/b,
/// \sqrt as √). Good enough for the formulas small models write; shown in a maths font.
/// </summary>
public static partial class MathText
{
    static readonly Dictionary<string, string> Symbols = new(StringComparer.Ordinal)
    {
        ["alpha"] = "α", ["beta"] = "β", ["gamma"] = "γ", ["delta"] = "δ", ["epsilon"] = "ε", ["varepsilon"] = "ε", ["zeta"] = "ζ", ["eta"] = "η",
        ["theta"] = "θ", ["vartheta"] = "ϑ", ["iota"] = "ι", ["kappa"] = "κ", ["lambda"] = "λ", ["mu"] = "μ", ["nu"] = "ν", ["xi"] = "ξ", ["pi"] = "π",
        ["rho"] = "ρ", ["sigma"] = "σ", ["tau"] = "τ", ["upsilon"] = "υ", ["phi"] = "φ", ["varphi"] = "φ", ["chi"] = "χ", ["psi"] = "ψ", ["omega"] = "ω",
        ["Gamma"] = "Γ", ["Delta"] = "Δ", ["Theta"] = "Θ", ["Lambda"] = "Λ", ["Xi"] = "Ξ", ["Pi"] = "Π", ["Sigma"] = "Σ", ["Phi"] = "Φ", ["Psi"] = "Ψ", ["Omega"] = "Ω",
        ["times"] = "×", ["cdot"] = "·", ["div"] = "÷", ["pm"] = "±", ["mp"] = "∓", ["le"] = "≤", ["leq"] = "≤", ["ge"] = "≥", ["geq"] = "≥", ["neq"] = "≠", ["ne"] = "≠",
        ["approx"] = "≈", ["equiv"] = "≡", ["sim"] = "∼", ["propto"] = "∝", ["infty"] = "∞", ["sum"] = "∑", ["prod"] = "∏", ["int"] = "∫", ["oint"] = "∮",
        ["partial"] = "∂", ["nabla"] = "∇", ["in"] = "∈", ["notin"] = "∉", ["subset"] = "⊂", ["subseteq"] = "⊆", ["supset"] = "⊃", ["cup"] = "∪", ["cap"] = "∩",
        ["emptyset"] = "∅", ["forall"] = "∀", ["exists"] = "∃", ["neg"] = "¬", ["land"] = "∧", ["lor"] = "∨", ["to"] = "→", ["rightarrow"] = "→", ["leftarrow"] = "←",
        ["Rightarrow"] = "⇒", ["Leftarrow"] = "⇐", ["leftrightarrow"] = "↔", ["Leftrightarrow"] = "⇔", ["implies"] = "⇒", ["iff"] = "⇔", ["mapsto"] = "↦",
        ["ldots"] = "…", ["cdots"] = "⋯", ["dots"] = "…", ["circ"] = "∘", ["degree"] = "°", ["angle"] = "∠", ["perp"] = "⊥", ["parallel"] = "∥",
        ["langle"] = "⟨", ["rangle"] = "⟩", ["lfloor"] = "⌊", ["rfloor"] = "⌋", ["lceil"] = "⌈", ["rceil"] = "⌉", ["hbar"] = "ℏ", ["ell"] = "ℓ",
        ["Re"] = "ℜ", ["Im"] = "ℑ", ["aleph"] = "ℵ", ["star"] = "⋆", ["ast"] = "∗", ["bullet"] = "•", ["prime"] = "′", ["therefore"] = "∴",
        ["quad"] = "  ", ["qquad"] = "    ", [","] = " ", [";"] = " ", [":"] = " ", ["!"] = "", [" "] = " ", ["{"] = "{", ["}"] = "}", ["%"] = "%", ["$"] = "$", ["&"] = "&", ["#"] = "#", ["_"] = "_",
        ["sin"] = "sin", ["cos"] = "cos", ["tan"] = "tan", ["log"] = "log", ["ln"] = "ln", ["exp"] = "exp", ["lim"] = "lim", ["max"] = "max", ["min"] = "min", ["det"] = "det",
        ["left"] = "", ["right"] = "", ["big"] = "", ["Big"] = "", ["bigg"] = "", ["Bigg"] = "", ["displaystyle"] = "", ["limits"] = "", ["nolimits"] = "",
    };

    const string SupFrom = "0123456789+-=()niaeoxhklmnpstuvr";
    const string SupTo = "⁰¹²³⁴⁵⁶⁷⁸⁹⁺⁻⁼⁽⁾ⁿⁱᵃᵉᵒˣʰᵏˡᵐⁿᵖˢᵗᵘᵛʳ";
    const string SubFrom = "0123456789+-=()aeoxhklmnpstijruv";
    const string SubTo = "₀₁₂₃₄₅₆₇₈₉₊₋₌₍₎ₐₑₒₓₕₖₗₘₙₚₛₜᵢⱼᵣᵤᵥ";

    /// <summary>The formula as Unicode text.</summary>
    public static string ToUnicode(string latex)
    {
        if (string.IsNullOrWhiteSpace(latex)) return "";
        int i = 0;
        var s = Expr(latex.Trim(), ref i, '\0');
        return SpaceRx().Replace(s, " ").Trim();
    }

    static string Expr(string s, ref int i, char until)
    {
        var sb = new StringBuilder();
        while (i < s.Length)
        {
            char c = s[i];
            if (c == until) { i++; return sb.ToString(); }
            if (c == '\\')
            {
                i++;
                if (i >= s.Length) break;
                if (s[i] == '\\') { i++; sb.Append("; "); continue; } // a line break in an aligned block
                int start = i;
                if (char.IsLetter(s[i])) while (i < s.Length && char.IsLetter(s[i])) i++;
                else i++;
                var name = s[start..i];
                sb.Append(Command(name, s, ref i));
                continue;
            }
            if (c == '{') { i++; sb.Append(Expr(s, ref i, '}')); continue; }
            if (c == '^' || c == '_')
            {
                i++;
                var arg = Argument(s, ref i);
                sb.Append(c == '^' ? Script(arg, SupFrom, SupTo, "^") : Script(arg, SubFrom, SubTo, "_"));
                continue;
            }
            if (c == '&') { i++; sb.Append(' '); continue; }
            if (c == '~') { i++; sb.Append(' '); continue; }
            sb.Append(c);
            i++;
        }
        return sb.ToString();
    }

    /// <summary>One argument: a {group}, a \command or a single character.</summary>
    static string Argument(string s, ref int i)
    {
        while (i < s.Length && s[i] == ' ') i++;
        if (i >= s.Length) return "";
        if (s[i] == '{') { i++; return Expr(s, ref i, '}'); }
        if (s[i] == '\\')
        {
            i++;
            int start = i;
            if (i < s.Length && char.IsLetter(s[i])) while (i < s.Length && char.IsLetter(s[i])) i++;
            else if (i < s.Length) i++;
            return Command(s[start..i], s, ref i);
        }
        return s[i++].ToString();
    }

    static string Command(string name, string s, ref int i)
    {
        switch (name)
        {
            case "frac": case "dfrac": case "tfrac":
            {
                var a = Argument(s, ref i);
                var b = Argument(s, ref i);
                return Wrap(a) + "/" + Wrap(b);
            }
            case "sqrt":
            {
                string? n = null;
                if (i < s.Length && s[i] == '[') { int close = s.IndexOf(']', i); if (close > i) { n = s[(i + 1)..close]; i = close + 1; } }
                var a = Argument(s, ref i);
                var root = n switch { "3" => "∛", "4" => "∜", null => "√", _ => Script(n, SupFrom, SupTo, "") + "√" };
                return root + (a.Length == 1 ? a : "(" + a + ")");
            }
            case "text": case "mathrm": case "mathbf": case "mathit": case "mathsf": case "mathtt": case "operatorname": case "textbf": case "textit": case "mbox": case "boldsymbol": case "mathcal": case "mathbb":
            {
                var a = Argument(s, ref i);
                if (name == "mathbb") a = a switch { "R" => "ℝ", "N" => "ℕ", "Z" => "ℤ", "Q" => "ℚ", "C" => "ℂ", _ => a };
                return a;
            }
            case "vec": return Argument(s, ref i) + "\u20D7";
            case "hat": return Argument(s, ref i) + "\u0302";
            case "bar": case "overline": return Argument(s, ref i) + "\u0305";
            case "dot": return Argument(s, ref i) + "\u0307";
            case "binom": { var a = Argument(s, ref i); var b = Argument(s, ref i); return "C(" + a + ", " + b + ")"; }
            case "begin": case "end": Argument(s, ref i); return name == "begin" ? "" : "";
        }
        return Symbols.TryGetValue(name, out var sym) ? sym : name;
    }

    static string Wrap(string x)
    {
        x = x.Trim();
        if (x.Length <= 1 || x.All(ch => char.IsLetterOrDigit(ch) || ch == '.')) return x;
        if (x.StartsWith('(') && x.EndsWith(')')) return x;
        return "(" + x + ")";
    }

    static string Script(string arg, string from, string to, string fallback)
    {
        arg = arg.Trim();
        if (arg.Length == 0) return "";
        var sb = new StringBuilder();
        foreach (var ch in arg)
        {
            int k = from.IndexOf(ch);
            if (k < 0) return fallback.Length == 0 ? arg : fallback + (arg.Length == 1 ? arg : "(" + arg + ")");
            sb.Append(to[k]);
        }
        return sb.ToString();
    }

    [GeneratedRegex(@"[ \t]{2,}")] private static partial Regex SpaceRx();

    /// <summary>
    /// Inline maths starting at <paramref name="i"/>: "$x^2$" or "\(x^2\)" (and "$$…$$" inside a line). Money stays
    /// text: the opening $ must not be followed by a space, the closing one not preceded by a space or followed by a digit.
    /// </summary>
    public static bool TryInline(string s, int i, out int length, out string latex)
    {
        length = 0;
        latex = "";
        if (i >= s.Length) return false;
        if (s[i] == '\\' && i + 1 < s.Length && s[i + 1] == '(')
        {
            int j = s.IndexOf("\\)", i + 2, StringComparison.Ordinal);
            if (j < 0) return false;
            latex = s[(i + 2)..j];
            length = j + 2 - i;
            return latex.Trim().Length > 0;
        }
        if (s[i] != '$' || i > 0 && s[i - 1] == '\\') return false;
        if (i + 1 < s.Length && s[i + 1] == '$')
        {
            int j = s.IndexOf("$$", i + 2, StringComparison.Ordinal);
            if (j < 0) return false;
            latex = s[(i + 2)..j];
            length = j + 2 - i;
            return latex.Trim().Length > 0;
        }
        if (i + 1 >= s.Length || char.IsWhiteSpace(s[i + 1])) return false;
        for (int j = i + 1; j < s.Length; j++)
        {
            if (s[j] == '\n') return false;
            if (s[j] == '\\') { j++; continue; }
            if (s[j] != '$') continue;
            if (char.IsWhiteSpace(s[j - 1])) return false;
            if (j + 1 < s.Length && char.IsDigit(s[j + 1])) return false;
            latex = s[(i + 1)..j];
            // "$5 and $" never gets here (space before the closing $); "$5$" alone would: a lone number is still maths.
            length = j + 1 - i;
            return true;
        }
        return false;
    }

    /// <summary>Whether a line opens a display formula ("$$", "\[") and, when it closes on the same line, its content.</summary>
    public static bool IsBlockStart(string line, out string? sameLine, out string close)
    {
        var t = line.Trim();
        sameLine = null;
        close = "";
        string open;
        if (t.StartsWith("$$", StringComparison.Ordinal)) { open = "$$"; close = "$$"; }
        else if (t.StartsWith("\\[", StringComparison.Ordinal)) { open = "\\["; close = "\\]"; }
        else return false;
        var rest = t[open.Length..];
        int end = rest.IndexOf(close, StringComparison.Ordinal);
        if (end >= 0)
        {
            // Text after the closing marker means it isn't a display block ("$$x$$ is…" stays a paragraph).
            if (rest[(end + close.Length)..].Trim().Length > 0) return false;
            sameLine = rest[..end];
        }
        return true;
    }
}

/// <summary>Citation markers the answer can't back up.</summary>
public static partial class CitationTidy
{
    [GeneratedRegex(@"(?<space>[ \t]?)\[(?<nums>\d{1,3}(?:\s*[,;]\s*\d{1,3})*)\](?!\()")] private static partial Regex CiteRx();

    /// <summary>
    /// Drops citation numbers that aren't sources ("[7]" with 5 sources; "[2, 7]" becomes "[2]"), outside code. Only
    /// when there are sources: without any, "[1]" may be ordinary text.
    /// </summary>
    public static string DropUnknown(string markdown, int sourceCount)
    {
        if (sourceCount <= 0 || string.IsNullOrEmpty(markdown) || markdown.IndexOf('[') < 0) return markdown;
        var lines = markdown.Split('\n');
        bool inCode = false;
        for (int k = 0; k < lines.Length; k++)
        {
            var line = lines[k];
            if (line.TrimStart().StartsWith("```", StringComparison.Ordinal) || line.TrimStart().StartsWith("~~~", StringComparison.Ordinal)) { inCode = !inCode; continue; }
            if (inCode || line.IndexOf('[') < 0) continue;
            // Leave `inline code` alone: tidy only the parts between backticks.
            var parts = line.Split('`');
            for (int p = 0; p < parts.Length; p += 2)
                parts[p] = CiteRx().Replace(parts[p], m =>
                {
                    var keep = m.Groups["nums"].Value.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        .Where(x => int.TryParse(x, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n >= 1 && n <= sourceCount).ToList();
                    if (keep.Count == 0) return "";
                    return m.Groups["space"].Value + "[" + string.Join(", ", keep) + "]";
                });
            lines[k] = string.Join('`', parts);
        }
        return string.Join('\n', lines);
    }
}

/// <summary>A document source's address: "file:///C:/Docs/a.pdf#page=4" → its path and page.</summary>
public static class PageLink
{
    public static (string Path, int? Page)? Parse(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        int? page = null;
        var main = url;
        int hash = url.LastIndexOf('#');
        if (hash > 0)
        {
            var frag = url[(hash + 1)..];
            if (frag.StartsWith("page=", StringComparison.OrdinalIgnoreCase) && int.TryParse(frag.AsSpan(5), NumberStyles.None, CultureInfo.InvariantCulture, out var p) && p > 0)
            {
                page = p;
                main = url[..hash];
            }
        }
        if (Uri.TryCreate(main, UriKind.Absolute, out var u))
        {
            if (u.IsFile) return (u.LocalPath, page);
            if (u.Scheme is "http" or "https") return null;
        }
        // A plain Windows path ("C:\Docs\a.pdf#page=3").
        if (main.Length > 2 && (main[1] == ':' || main.StartsWith(@"\\", StringComparison.Ordinal))) return (main, page);
        return null;
    }

    /// <summary>The argument Arctolite Reader opens at a page ("C:\a.pdf#page=4").</summary>
    public static string ReaderArgument(string path, int? page) => page is int p ? $"{path}#page={p}" : path;

    /// <summary>Splits a Reader argument back ("…#page=4" → page 4) — only when the whole argument isn't itself a file.</summary>
    public static (string Path, int? Page) SplitReaderArgument(string arg, Func<string, bool> exists)
    {
        if (exists(arg)) return (arg, null);
        int hash = arg.LastIndexOf("#page=", StringComparison.OrdinalIgnoreCase);
        if (hash > 0 && int.TryParse(arg.AsSpan(hash + 6), NumberStyles.None, CultureInfo.InvariantCulture, out var p) && p > 0) return (arg[..hash], p);
        return (arg, null);
    }
}

/// <summary>Small decisions the chat screen makes.</summary>
public static partial class ChatRules
{
    [GeneratedRegex(@"^https?://[^\s<>""]+$", RegexOptions.IgnoreCase)] private static partial Regex LoneUrlRx();

    /// <summary>The address when the text is just one web address (pasted alone), else null.</summary>
    public static string? LoneUrl(string? text)
    {
        var t = text?.Trim();
        if (string.IsNullOrEmpty(t) || !LoneUrlRx().IsMatch(t)) return null;
        t = t.TrimEnd('.', ',', ';', ')');
        return Uri.TryCreate(t, UriKind.Absolute, out var u) && u.Host.Contains('.') ? t : null;
    }

    /// <summary>Whether an answer can be carried on: it was stopped, or it used (nearly) all the tokens it was allowed.</summary>
    public static bool CanContinue(bool stopped, int answerTokens, int maxAnswerTokens, bool hasText) =>
        hasText && (stopped || maxAnswerTokens > 0 && answerTokens >= maxAnswerTokens - 2);

    /// <summary>"Trip to Lisbon" → "Trip to Lisbon (branch)"; a branch of a branch stays "(branch)" once.</summary>
    public static string BranchTitle(string? title, string question)
    {
        var t = string.IsNullOrWhiteSpace(title) ? question : title.Trim();
        t = t.Replace("\n", " ").Trim();
        if (t.Length > 60) t = t[..57].TrimEnd() + "…";
        if (t.Length == 0) t = "Chat";
        return t.EndsWith("(branch)", StringComparison.OrdinalIgnoreCase) ? t : t + " (branch)";
    }

    /// <summary>What a prompt preset applies to: what's typed, or else the last answer (shortened); null when there's neither.</summary>
    public static string? PresetSubject(string? typed, string? lastAnswer)
    {
        if (!string.IsNullOrWhiteSpace(typed)) return typed.Trim();
        if (string.IsNullOrWhiteSpace(lastAnswer)) return null;
        var a = lastAnswer.Trim();
        return a.Length > 6000 ? a[..6000] + "…" : a;
    }

    /// <summary>"12 s", "1 min 5 s" — how long the model thought.</summary>
    public static string Duration(double seconds)
    {
        if (seconds < 1) return "a moment";
        if (seconds < 60) return $"{Math.Round(seconds):0} s";
        var m = (int)(seconds / 60);
        var s = (int)Math.Round(seconds - m * 60);
        return s == 0 ? $"{m} min" : $"{m} min {s} s";
    }

    /// <summary>
    /// How many device-independent pixels of the window's bottom the touch keyboard covers. All inputs in physical
    /// screen pixels; <paramref name="scale"/> = DPI / 96.
    /// </summary>
    public static double KeyboardInset(double windowBottomPx, double keyboardTopPx, double keyboardBottomPx, double scale)
    {
        if (scale <= 0) scale = 1;
        if (keyboardBottomPx <= keyboardTopPx) return 0;
        double covered = windowBottomPx - keyboardTopPx;
        return covered <= 0 ? 0 : covered / scale;
    }

    /// <summary>
    /// The input pane's rectangle may come in physical pixels or in DIPs: whichever puts its bottom nearer the bottom of
    /// the monitor is taken. Returns (top, bottom) in physical pixels.
    /// </summary>
    public static (double Top, double Bottom) KeyboardRectPx(double top, double bottom, double monitorBottomPx, double scale)
    {
        if (scale <= 0) scale = 1;
        double asPx = Math.Abs(bottom - monitorBottomPx);
        double asDip = Math.Abs(bottom * scale - monitorBottomPx);
        return asDip < asPx ? (top * scale, bottom * scale) : (top, bottom);
    }
}
