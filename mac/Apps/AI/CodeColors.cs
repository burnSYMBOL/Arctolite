using Avalonia.Media.TextFormatting;
using Avalonia.Utilities;

namespace Arctolite.UI.Apps.AI;

/// <summary>What a piece of code is, for its colour.</summary>
public enum CodePart : byte { Plain, Keyword, Type, Text, Comment, Number, Name, Mark, Added, Gone }

/// <summary>
/// Code coloured by its language: no parser, just what colours need (words, texts, comments, numbers, tags), line by line.
/// What a line leaves open for the next (a comment, a long text) is one small number, so while an answer is being written only
/// its last lines are read again.
/// </summary>
public sealed class CodeColors
{
    /// <summary>Longer than this isn't coloured: it's hardly read here, and every new word would cost more.</summary>
    internal const int Most = 60_000;
    public readonly record struct Span(int At, int Length, CodePart Part);

    sealed record Lang(string Words, string Types = "", string Line = "//", string? Open = "/*", string? Close = "*/", string Quotes = "\"'", string Long = "", char Before = '\0', bool AnyCase = false, bool UpperTypes = true, string Kind = "")
    { public readonly HashSet<string> W = new(Words.Split(' ', StringSplitOptions.RemoveEmptyEntries), AnyCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal), T = new(Types.Split(' ', StringSplitOptions.RemoveEmptyEntries), AnyCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal); public readonly string[] Lines = Line.Split(' ', StringSplitOptions.RemoveEmptyEntries), Longs = Long.Split(' ', StringSplitOptions.RemoveEmptyEntries); }

    const string C = "if else for while do switch case default break continue return goto sizeof typedef struct union enum static extern const volatile inline register void auto", Oo = " class public private protected new this try catch throw finally true false null import package interface extends implements abstract final super instanceof";
    static readonly Lang
        Cpp = new(C + " class public private protected new delete this try catch throw template typename namespace using virtual override final constexpr noexcept operator friend explicit true false nullptr static_cast dynamic_cast co_await concept requires #include #define #if #ifdef #ifndef #endif #else #pragma", "int long short char float double bool unsigned signed size_t wchar_t", Before: '#'),
        Cs = new(C + Oo + " namespace using var string object record sealed partial readonly override virtual internal async await yield get set init out ref in is as where select from orderby group into let join on equals by lock params base event delegate operator checked unchecked unsafe fixed stackalloc when with required not and or nameof typeof", "int long short byte sbyte char float double decimal bool uint ulong ushort nint nuint dynamic", Long: "\"\"\""),
        Java = new(C + Oo + " throws synchronized transient native assert record sealed permits var yield fun val when object companion data override open lateinit by in is as suspend internal inline reified def trait match given with implicit lazy", "int long short byte char float double boolean Int Long String Boolean Unit Any", Long: "\"\"\""),
        Js = new("if else for while do switch case default break continue return var let const function class extends new this super try catch finally throw typeof instanceof in of delete void async await yield import export from as true false null undefined interface type enum implements declare namespace readonly public private protected static abstract satisfies keyof infer is get set", "string number boolean any unknown never object symbol bigint", Quotes: "\"'", Long: "`"),
        Go = new("break case chan const continue default defer else fallthrough for func go goto if import interface map package range return select struct switch type var true false nil iota", "int int8 int16 int32 int64 uint uint8 uint16 uint32 uint64 uintptr float32 float64 string bool byte rune error any", Long: "`"),
        Rust = new("as async await break const continue crate dyn else enum extern fn for if impl in let loop match mod move mut pub ref return self Self static struct super trait type unsafe use where while true false", "i8 i16 i32 i64 i128 isize u8 u16 u32 u64 u128 usize f32 f64 bool char str String Vec Option Result", Quotes: "\""),
        Swift = new("associatedtype class deinit enum extension fileprivate func import init inout internal let open operator private protocol public rethrows static struct subscript typealias var break case continue default defer do else fallthrough for guard if in repeat return switch where while as catch false is nil super self Self throw throws true try async await actor some any weak lazy final override mutating @State @Binding @Published @main @MainActor", "Int Double Float String Bool Character Array Dictionary Set Optional Void Any", Quotes: "\"", Long: "\"\"\"", Before: '@'),
        Php = new(C + Oo + " function echo print require require_once include include_once namespace use as foreach elseif endif endforeach fn match trait global isset unset empty array readonly and or", "int float string bool array mixed void iterable callable", Line: "// #", Before: '$'),
        Python = new("and as assert async await break class continue def del elif else except finally for from global if import in is lambda nonlocal not or pass raise return try while with yield match case True False None self", "int float str bool list dict set tuple bytes object range print len", Line: "#", Open: null, Close: null, Long: "\"\"\" '''", Before: '@'),
        Ruby = new("alias and begin break case class def defined? do else elsif end ensure false for if in module next nil not or redo rescue retry return self super then true undef unless until when while yield require require_relative attr_accessor attr_reader attr_writer puts private public", Line: "#", Open: "=begin", Close: "=end", Before: '@'),
        Shell = new("if then else elif fi for while until do done case esac in function select time return exit break continue local export readonly declare set unset shift source alias echo cd sudo", Line: "#", Open: null, Close: null, Before: '$', UpperTypes: false),
        Power = new("if else elseif foreach for while do until switch function param return break continue try catch finally throw begin process end in filter class enum using", Line: "#", Open: "<#", Close: "#>", Before: '$', AnyCase: true, UpperTypes: false),
        Sql = new("select from where and or not insert into values update set delete create table view index drop alter add column primary key foreign references unique default null is in like between exists join inner left right full outer cross on as order by group having limit offset distinct union all case when then else end begin commit rollback transaction with returning if replace trigger procedure function over partition asc desc constraint check cascade true false", "int integer bigint smallint text varchar char boolean bool date time timestamp timestamptz decimal numeric real float double serial uuid json jsonb blob count sum avg min max coalesce", Line: "--", AnyCase: true, UpperTypes: false),
        Lua = new("and break do else elseif end false for function goto if in local nil not or repeat return then true until while", "string table math io os print pairs ipairs", Line: "--", Open: "--[[", Close: "]]", UpperTypes: false),
        R = new("if else repeat while function for in next break TRUE FALSE NULL Inf NaN NA library require return", Line: "#", Open: null, Close: null, UpperTypes: false),
        Css = new("@media @import @keyframes @font-face @supports @layer @container !important and not only from to", Line: "", UpperTypes: false, Before: '@', Kind: "css"),
        Json = new("true false null", Line: "//", UpperTypes: false, Kind: "json"),
        Yaml = new("true false null yes no on off", Line: "#", Open: null, Close: null, UpperTypes: false, Kind: "key"),
        Ini = new("true false null", Line: "# ;", Open: null, Close: null, Long: "\"\"\"", UpperTypes: false, Kind: "key"),
        Docker = new("FROM RUN CMD LABEL EXPOSE ENV ADD COPY ENTRYPOINT VOLUME USER WORKDIR ARG ONBUILD HEALTHCHECK SHELL AS", Line: "#", Open: null, Close: null, Before: '$', UpperTypes: false),
        Html = new("", Line: "", Open: "<!--", Close: "-->", Kind: "html"), Diff = new("", Kind: "diff");

    static Lang? Of(string? info) => (info ?? "").Trim().Split(' ', '{', ',')[0].ToLowerInvariant() switch
    {
        "c" or "h" or "cpp" or "c++" or "cc" or "hpp" or "objc" or "objective-c" or "objectivec" or "arduino" or "glsl" or "hlsl" or "metal" => Cpp, "cs" or "csharp" or "c#" => Cs, "java" or "kotlin" or "kt" or "scala" or "groovy" or "gradle" => Java, "js" or "javascript" or "jsx" or "ts" or "typescript" or "tsx" or "mjs" or "node" or "dart" => Js,
        "go" or "golang" => Go, "rust" or "rs" => Rust, "swift" => Swift, "php" => Php, "py" or "python" or "python3" or "gdscript" => Python, "rb" or "ruby" => Ruby, "sh" or "bash" or "zsh" or "shell" or "console" or "terminal" or "fish" or "makefile" or "make" => Shell, "ps1" or "powershell" or "pwsh" => Power,
        "sql" or "sqlite" or "postgres" or "postgresql" or "mysql" or "plsql" => Sql, "lua" => Lua, "r" => R, "css" or "scss" or "less" => Css, "json" or "jsonc" or "json5" => Json, "yaml" or "yml" => Yaml, "toml" or "ini" or "conf" or "properties" or "env" => Ini, "dockerfile" or "docker" => Docker,
        "html" or "xml" or "svg" or "xhtml" or "vue" or "plist" or "xaml" or "axaml" => Html, "diff" or "patch" => Diff, _ => null,
    };
    public static bool Knows(string? info) => Of(info) is not null;

    readonly Lang? _l; readonly List<(int At, int State, int Spans)> _lines = []; readonly List<Span> _spans = []; string _was = "";
    public CodeColors(string? language) => _l = Of(language);
    /// <summary>How many lines were read for the last answer (for the checks: a longer text costs only its new lines).</summary>
    internal int LinesRead { get; private set; }

    /// <summary>The colours of this code. When it goes on from the last one (an answer being written), only what's new is read.</summary>
    public IReadOnlyList<Span> Read(string code)
    {
        LinesRead = 0; if (_l is null || code.Length > Most) { _spans.Clear(); _lines.Clear(); _was = ""; return _spans; }
        int same = code.AsSpan().CommonPrefixLength(_was); int from = _lines.Count - 1; while (from >= 0 && _lines[from].At > same) from--; int at = 0, state = 0;
        if (from >= 0) { (at, state, var n) = _lines[from]; _spans.RemoveRange(n, _spans.Count - n); _lines.RemoveRange(from, _lines.Count - from); } else { _spans.Clear(); _lines.Clear(); }
        while (at <= code.Length) { int end = code.IndexOf('\n', at); if (end < 0) end = code.Length; _lines.Add((at, state, _spans.Count)); state = Line(code, at, end, state); LinesRead++; at = end + 1; } _was = code; return _spans;
    }

    void Put(int at, int length, CodePart p) { if (length <= 0 || p == CodePart.Plain) return; if (_spans.Count > 0 && _spans[^1] is var l && l.Part == p && l.At + l.Length == at) _spans[^1] = l with { Length = l.Length + length }; else _spans.Add(new(at, length, p)); }
    static bool Word(char c) => char.IsLetterOrDigit(c) || c == '_'; static bool At(string s, int i, int end, string what) => what.Length > 0 && i + what.Length <= end && string.CompareOrdinal(s, i, what, 0, what.Length) == 0;

    // State: 0 nothing open, 1 a comment, 2… a long text (which one), 100 inside a tag.
    int Line(string s, int i, int end, int state)
    {
        var l = _l!; if (l.Kind == "diff") { if (i < end) Put(i, end - i, At(s, i, end, "+++") || At(s, i, end, "---") || At(s, i, end, "diff ") || At(s, i, end, "index ") ? CodePart.Comment : s[i] == '+' ? CodePart.Added : s[i] == '-' ? CodePart.Gone : s[i] == '@' ? CodePart.Keyword : CodePart.Plain); return 0; }
        int start = i; bool first = true; // (only blanks before this)
        while (i < end)
        {
            if (state == 1) { int c = s.IndexOf(l.Close!, i, end - i, StringComparison.Ordinal); if (c < 0) { Put(i, end - i, CodePart.Comment); return 1; } c += l.Close!.Length; Put(i, c - i, CodePart.Comment); i = c; state = 0; continue; }
            if (state is >= 2 and < 100) { var q = l.Longs[state - 2]; int c = i; while (c < end && !At(s, c, end, q)) c += s[c] == '\\' && c + 1 < end ? 2 : 1; if (c >= end) { Put(i, end - i, CodePart.Text); return state; } Put(i, c + q.Length - i, CodePart.Text); i = c + q.Length; state = 0; continue; }
            char ch = s[i]; if (char.IsWhiteSpace(ch)) { i++; continue; }
            if (l.Open is { } o && state == 0 && At(s, i, end, o)) { Put(i, o.Length, CodePart.Comment); i += o.Length; state = 1; continue; }
            if (l.Kind == "html") { (i, state) = Tag(s, i, end, state); continue; }
            if (l.Lines.Any(c => At(s, i, end, c)) && (l != Shell && l != Yaml && l != Php || i == start || char.IsWhiteSpace(s[i - 1]))) { Put(i, end - i, CodePart.Comment); return 0; }
            int n = Array.FindIndex(l.Longs, q => At(s, i, end, q)); if (n >= 0) { Put(i, l.Longs[n].Length, CodePart.Text); i += l.Longs[n].Length; state = n + 2; continue; }
            if (l.Quotes.Contains(ch)) { int j = i + 1; while (j < end && s[j] != ch) j += s[j] == '\\' ? 2 : 1; j = Math.Min(end, j + 1); int after = j; while (after < end && s[after] == ' ') after++; Put(i, j - i, l.Kind is "json" or "key" && after < end && s[after] == ':' ? CodePart.Name : CodePart.Text); i = j; first = false; continue; }
            if (char.IsAsciiDigit(ch) || ch == '#' && l.Kind == "css" && i + 1 < end && char.IsAsciiHexDigit(s[i + 1]) && s.IndexOf(':', start, i - start) >= 0) { int j = i + 1; while (j < end && (char.IsLetterOrDigit(s[j]) || s[j] is '.' or '_' or '%')) j++; Put(i, j - i, CodePart.Number); i = j; first = false; continue; }
            if (Word(ch) || ch == l.Before && ch != 0 && i + 1 < end && (Word(s[i + 1]) || s[i + 1] == '{') || l.Kind == "css" && ch is '.' or '#' or '!')
            {
                int j = i + 1; while (j < end && (Word(s[j]) || s[j] == '-' && l.Kind is "css" or "key" || s[j] == '?' && l == Ruby)) j++; var w = s[i..j]; int after = j; while (after < end && s[after] == ' ') after++; char next = after < end ? s[after] : '\0';
                var part = l.W.Contains(w) ? CodePart.Keyword : l.T.Contains(w) ? CodePart.Type : ch == l.Before || l.Kind == "css" && (next is ':' && s.IndexOf('{', i, end - i) < 0 || ch is '.' or '#') || l.Kind == "key" && first && next is ':' or '=' ? CodePart.Name : next == '(' && after == j && l != Sql ? CodePart.Mark : l.UpperTypes && char.IsUpper(ch) && w.Length > 1 && w.Any(char.IsLower) ? CodePart.Type : CodePart.Plain;
                Put(i, j - i, part); i = j; first = false; continue;
            }
            if (!(l.Kind == "key" && ch == '-')) first = false; i++;
        }
        return state;
    }
    (int, int) Tag(string s, int i, int end, int state)
    {
        if (state != 100) { int t = s.IndexOf('<', i, end - i); if (t < 0) return (end, 0); if (t > i) return (t, 0); int j = t + 1; while (j < end && (Word(s[j]) || s[j] is '/' or '!' or '?' or '-' or ':' or '.')) j++; if (j == t + 1) return (j, 0); Put(t, j - t, CodePart.Keyword); return (j, 100); }
        char c = s[i]; if (c is '>' or '/' or '?') { Put(i, 1, CodePart.Keyword); return (i + 1, c == '>' ? 0 : 100); } if (c is '"' or '\'') { int j = s.IndexOf(c, i + 1, end - i - 1); j = j < 0 ? end : j + 1; Put(i, j - i, CodePart.Text); return (j, 100); }
        if (Word(c) || c is '@' or ':') { int j = i + 1; while (j < end && (Word(s[j]) || s[j] is '-' or ':' or '.')) j++; Put(i, j - i, CodePart.Name); return (j, 100); } return (i + 1, 100);
    }

    // Each at least 4.5 : 1 on the panel behind the code, in every look.
    static readonly uint[] Day = [0, 0xA626A4, 0x0B6E99, 0x22702A, 0x59626C, 0xA34300, 0x1F5FBF, 0x6A4BC4, 0x18702D, 0xC0262D], Night = [0, 0xD79BF0, 0x6CC7E0, 0x9BD08A, 0xA3ADB7, 0xF0A868, 0x8AB8FF, 0xB9A7FF, 0x86D993, 0xFF9A98];
    static readonly IBrush[] DayB = Day.Select(Brush).ToArray(), NightB = Night.Select(Brush).ToArray(); static IBrush Brush(uint c) => new Avalonia.Media.Immutable.ImmutableSolidColorBrush(0xFF000000 | c);
    public static IBrush Colour(CodePart p, bool light) => (light ? DayB : NightB)[(int)p];
}

/// <summary>Code on screen: selectable and copied like any text, drawn in the colours of its language.</summary>
internal sealed class CodeText(string? language, bool light) : SelectableTextBlock
{
    protected override Type StyleKeyOverride => typeof(SelectableTextBlock); readonly CodeColors _colors = new(language); internal CodeColors Colors => _colors;
    protected override TextLayout CreateTextLayout(string? text)
    {
        var spans = _colors.Read(text ?? ""); if (spans.Count == 0 || TextDecorations is not null) return base.CreateTextLayout(text); var face = new Typeface(FontFamily, FontStyle, FontWeight, FontStretch);
        return new TextLayout(new Source(text!, spans, p => new GenericTextRunProperties(face, FontSize, foregroundBrush: p == CodePart.Plain ? Foreground : CodeColors.Colour(p, light))), new GenericTextParagraphProperties(FlowDirection, TextAlignment, true, false, new GenericTextRunProperties(face, FontSize, foregroundBrush: Foreground), TextWrapping, LineHeight, 0, LetterSpacing), TextTrimming, double.PositiveInfinity, double.PositiveInfinity, MaxLines);
    }

    /// <summary>Hands the text out piece by piece. (A list of overrides would be gone through from its start for every piece: too slow for long code.)</summary>
    sealed class Source(string text, IReadOnlyList<CodeColors.Span> spans, Func<CodePart, TextRunProperties> look) : ITextSource
    {
        readonly TextRunProperties?[] _looks = new TextRunProperties?[10];
        public TextRun GetTextRun(int at)
        {
            if (at >= text.Length) return new TextEndOfParagraph(); int lo = 0, hi = spans.Count; while (lo < hi) { int m = (lo + hi) / 2; if (spans[m].At + spans[m].Length <= at) lo = m + 1; else hi = m; } // the first piece that ends after this place
            bool inside = lo < spans.Count && spans[lo].At <= at; int end = lo == spans.Count ? text.Length : inside ? spans[lo].At + spans[lo].Length : spans[lo].At; var part = inside ? spans[lo].Part : CodePart.Plain; return new TextCharacters(text.AsMemory(at, end - at), _looks[(int)part] ??= look(part));
        }
    }
}
