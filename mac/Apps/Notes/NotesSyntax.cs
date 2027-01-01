using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using AvaloniaEdit.Highlighting;
using AvaloniaEdit.Highlighting.Xshd;

namespace Arctolite.UI.Apps.Notes;

/// <summary>
/// The editor's colours: Monokai-like syntax colours on a neutral near-black (Dark) or pure black (OLED) page, and a
/// GitHub-like light one. (Until 3.1 Dark used Monokai's own olive #272822 page, which read as a muddy yellow beside
/// every other app's near-black.)
/// </summary>
public sealed class EditorTheme
{
    public bool IsLight { get; init; }
    public Color Background { get; init; }
    public Color Foreground { get; init; }
    public Color Selection { get; init; }
    public Color LineHighlight { get; init; }
    public Color LineNumbers { get; init; }
    public Color Caret { get; init; }
    public Color Guide { get; init; }
    public Color FindMatch { get; init; }
    public Color Bracket { get; init; }
    public Color Comment { get; init; }
    public Color String { get; init; }
    public Color Number { get; init; }
    public Color Keyword { get; init; }
    public Color Type { get; init; }
    public Color Function { get; init; }
    public Color Variable { get; init; }
    public Color Added { get; init; }
    public Color Removed { get; init; }

    static Color C(uint argb) => Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);

    public static readonly EditorTheme Monokai = new()
    {
        Background = C(0xFF272822), Foreground = C(0xFFF8F8F2), Selection = C(0xFF49483E), LineHighlight = C(0xFF3E3D32),
        LineNumbers = C(0xFF90908A), Caret = C(0xFFF8F8F0), Guide = C(0xFF464741), FindMatch = C(0x66FFE792), Bracket = C(0xAAF8F8F2),
        Comment = C(0xFF75715E), String = C(0xFFE6DB74), Number = C(0xFFAE81FF), Keyword = C(0xFFF92672), Type = C(0xFF66D9EF),
        Function = C(0xFFA6E22E), Variable = C(0xFFFD971F), Added = C(0xFFA6E22E), Removed = C(0xFFF92672),
    };

    public static readonly EditorTheme MonokaiBlack = new()
    {
        Background = C(0xFF000000), Foreground = C(0xFFF2F2F0), Selection = C(0xFF2E3038), LineHighlight = C(0xFF111113),
        LineNumbers = C(0xFF707078), Caret = C(0xFFF8F8F0), Guide = C(0xFF26262A), FindMatch = C(0x66FFE792), Bracket = C(0xAAF8F8F2),
        Comment = Monokai.Comment, String = Monokai.String, Number = Monokai.Number, Keyword = Monokai.Keyword, Type = Monokai.Type,
        Function = Monokai.Function, Variable = Monokai.Variable, Added = Monokai.Added, Removed = Monokai.Removed,
    };

    /// <summary>The Dark look: Monokai's syntax colours on a neutral near-black page (no olive/yellow cast).</summary>
    public static readonly EditorTheme Dark = new()
    {
        Background = C(0xFF121214), Foreground = C(0xFFF2F2F0), Selection = C(0xFF34363E), LineHighlight = C(0xFF1C1C20),
        LineNumbers = C(0xFF7A7A82), Caret = C(0xFFF8F8F0), Guide = C(0xFF2C2C31), FindMatch = C(0x66FFE792), Bracket = C(0xAAF2F2F0),
        Comment = C(0xFF8A8A84), String = Monokai.String, Number = Monokai.Number, Keyword = Monokai.Keyword, Type = Monokai.Type,
        Function = Monokai.Function, Variable = Monokai.Variable, Added = Monokai.Added, Removed = Monokai.Removed,
    };

    public static readonly EditorTheme Light = new()
    {
        IsLight = true,
        Background = C(0xFFFFFFFF), Foreground = C(0xFF24292E), Selection = C(0xFFC8E1FF), LineHighlight = C(0xFFF3F5F8),
        LineNumbers = C(0xFF9AA0A6), Caret = C(0xFF24292E), Guide = C(0xFFE3E6EA), FindMatch = C(0x80FFD33D), Bracket = C(0xAA24292E),
        Comment = C(0xFF6A737D), String = C(0xFF032F62), Number = C(0xFF005CC5), Keyword = C(0xFFD73A49), Type = C(0xFF6F42C1),
        Function = C(0xFF22863A), Variable = C(0xFFE36209), Added = C(0xFF22863A), Removed = C(0xFFB31D28),
    };

    /// <summary>The editor colours for a look (<paramref name="light"/>: "match macOS" while macOS is light).</summary>
    public static EditorTheme For(AppLook look, bool light = false) => Looks.Resolve(look, light) switch
    {
        AppLook.Light => Light,
        AppLook.Oled => MonokaiBlack,
        _ => Dark,
    };
}

/// <summary>One language the editor knows: how to colour it, which files it's for and how it comments lines.</summary>
public sealed record NotesLanguage(string Name, string XshdName, string[] Extensions, string? LineComment, string? BlockOpen = null, string? BlockClose = null);

/// <summary>
/// Syntax colouring. AvalonEdit's own definitions (C#, JavaScript, HTML, XML, CSS, C++, Java, Python, PowerShell, PHP,
/// SQL, VB, Markdown, JSON, diff, TeX) plus small built-in ones for Go, Rust, TypeScript, Kotlin, Swift, Lua, Ruby,
/// shell scripts, batch files, YAML and INI/TOML. Every definition is loaded fresh per colour scheme and recoloured
/// to it, so a dark and a light window can be open at the same time.
/// </summary>
public static class NotesSyntax
{
    public const string PlainText = "Plain Text";

    public static readonly IReadOnlyList<NotesLanguage> Languages = new NotesLanguage[]
    {
        new(PlainText, "", Array.Empty<string>(), null),
        new("Batch File", "Batch", new[] { ".bat", ".cmd" }, "REM"),
        new("C", "C++", new[] { ".c", ".h" }, "//", "/*", "*/"),
        new("C#", "C#", new[] { ".cs", ".csx" }, "//", "/*", "*/"),
        new("C++", "C++", new[] { ".cpp", ".cc", ".cxx", ".hpp", ".hh", ".hxx", ".ino", ".m", ".mm" }, "//", "/*", "*/"),
        new("CSS", "CSS", new[] { ".css", ".scss", ".less" }, null, "/*", "*/"),
        new("Diff", "Patch", new[] { ".diff", ".patch" }, null),
        new("Go", "Go", new[] { ".go" }, "//", "/*", "*/"),
        new("HTML", "HTML", new[] { ".html", ".htm", ".xhtml", ".vue", ".svelte" }, null, "<!--", "-->"),
        new("INI / TOML", "Ini", new[] { ".ini", ".toml", ".cfg", ".conf", ".editorconfig", ".gitconfig", ".properties", ".env", ".reg" }, "#"),
        new("Java", "Java", new[] { ".java" }, "//", "/*", "*/"),
        new("JavaScript", "JavaScript", new[] { ".js", ".mjs", ".cjs", ".jsx" }, "//", "/*", "*/"),
        new("JSON", "Json", new[] { ".json", ".jsonc", ".json5", ".har", ".webmanifest", ".babelrc", ".eslintrc" }, "//", "/*", "*/"),
        new("Kotlin", "Kotlin", new[] { ".kt", ".kts" }, "//", "/*", "*/"),
        new("Lua", "Lua", new[] { ".lua" }, "--", "--[[", "]]"),
        new("Markdown", "MarkDown", new[] { ".md", ".markdown", ".mdown", ".mkd" }, null, "<!--", "-->"),
        new("PHP", "PHP", new[] { ".php" }, "//", "/*", "*/"),
        new("PowerShell", "PowerShell", new[] { ".ps1", ".psm1", ".psd1" }, "#", "<#", "#>"),
        new("Python", "Python", new[] { ".py", ".pyw", ".pyi" }, "#"),
        new("Ruby", "Ruby", new[] { ".rb", ".rake", ".gemspec" }, "#"),
        new("Rust", "Rust", new[] { ".rs" }, "//", "/*", "*/"),
        new("Shell Script", "Shell", new[] { ".sh", ".bash", ".zsh", ".fish", ".bashrc", ".zshrc", ".profile" }, "#"),
        new("SQL", "TSQL", new[] { ".sql" }, "--", "/*", "*/"),
        new("Swift", "Swift", new[] { ".swift" }, "//", "/*", "*/"),
        new("TeX", "TeX", new[] { ".tex", ".sty", ".cls" }, "%"),
        new("TypeScript", "TypeScript", new[] { ".ts", ".tsx", ".mts", ".cts" }, "//", "/*", "*/"),
        new("Visual Basic", "VB", new[] { ".vb", ".vbs" }, "'"),
        new("XML", "XML", new[] { ".xml", ".xaml", ".csproj", ".vbproj", ".fsproj", ".props", ".targets", ".config", ".svg", ".xsd", ".xsl", ".xslt", ".nuspec", ".resx", ".manifest", ".plist", ".slnx", ".xshd", ".axaml" }, null, "<!--", "-->"),
        new("YAML", "Yaml", new[] { ".yml", ".yaml" }, "#"),
    };

    public static NotesLanguage Get(string? name) => Languages.FirstOrDefault(l => l.Name == name) ?? Languages[0];

    /// <summary>Picks the language for a file from its name (and a "#!" first line for scripts without an extension).</summary>
    public static NotesLanguage Detect(string? path, string? firstLine = null)
    {
        if (!string.IsNullOrEmpty(path))
        {
            var name = Path.GetFileName(path).ToLowerInvariant();
            if (name is "makefile" or "dockerfile" or "gnumakefile" or ".gitignore" or ".dockerignore" or ".npmrc") return Get(name.Contains("ignore") || name == ".npmrc" ? "INI / TOML" : "Shell Script");
            var ext = Path.GetExtension(name);
            if (ext.Length == 0 && name.StartsWith('.')) ext = name;
            foreach (var l in Languages) if (l.Extensions.Contains(ext)) return l;
        }
        if (firstLine is not null && firstLine.StartsWith("#!"))
        {
            if (firstLine.Contains("python")) return Get("Python");
            if (firstLine.Contains("node")) return Get("JavaScript");
            if (firstLine.Contains("ruby")) return Get("Ruby");
            if (firstLine.Contains("pwsh") || firstLine.Contains("powershell")) return Get("PowerShell");
            return Get("Shell Script");
        }
        if (firstLine is not null && firstLine.TrimStart().StartsWith("<?xml")) return Get("XML");
        return Languages[0];
    }

    static readonly Dictionary<EditorTheme, ThemeSet> Sets = new();

    /// <summary>The colouring for a language in a scheme (null for plain text or when a definition can't load).</summary>
    public static IHighlightingDefinition? Definition(NotesLanguage lang, EditorTheme theme)
    {
        if (lang.XshdName.Length == 0) return null;
        if (!Sets.TryGetValue(theme, out var set)) Sets[theme] = set = new ThemeSet(theme);
        try { return set.GetDefinition(lang.XshdName); }
        catch (Exception ex) { Arctolite.Services.Log.Warn($"Notes syntax {lang.Name}: " + ex.Message); return null; }
    }

    /// <summary>All definitions for one scheme; also resolves the imports between them (HTML uses JavaScript and CSS).</summary>
    sealed class ThemeSet : IHighlightingDefinitionReferenceResolver
    {
        readonly EditorTheme _t;
        readonly Dictionary<string, IHighlightingDefinition?> _defs = new();
        public ThemeSet(EditorTheme t) => _t = t;

        public IHighlightingDefinition GetDefinition(string name)
        {
            if (_defs.TryGetValue(name, out var d)) return d!;
            _defs[name] = null; // guards against an import cycle
            var xshd = LoadXshd(name);
            if (xshd is null) { _defs.Remove(name); return null!; }
            new Recolor(_t).Apply(xshd);
            d = HighlightingLoader.Load(xshd, this);
            _defs[name] = d;
            return d;
        }

        static XshdSyntaxDefinition? LoadXshd(string name)
        {
            string? text = Generated(name);
            if (text is not null)
            {
                using var r = XmlReader.Create(new StringReader(text));
                return HighlightingLoader.LoadXshd(r);
            }
            var file = name switch
            {
                "C#" => "CSharp-Mode", "JavaScript" => "JavaScript-Mode", "HTML" => "HTML-Mode", "XML" => "XML-Mode", "CSS" => "CSS-Mode",
                "C++" => "CPP-Mode", "Java" => "Java-Mode", "Python" => "Python-Mode", "PowerShell" => "PowerShell", "PHP" => "PHP-Mode",
                "TSQL" => "TSQL-Mode", "VB" => "VB-Mode", "MarkDown" => "MarkDown-Mode", "Json" => "Json", "Patch" => "Patch-Mode",
                "TeX" => "Tex-Mode", "XmlDoc" => "XmlDoc", "Boo" => "Boo", "Coco" => "Coco-Mode", "ASP/XHTML" => "ASPX",
                _ => null,
            };
            if (file is null) return null;
            var asm = typeof(HighlightingManager).Assembly;
            using var s = asm.GetManifestResourceStream("AvaloniaEdit.Highlighting.Resources." + file + ".xshd");
            if (s is null) return null;
            using var reader = XmlReader.Create(s);
            return HighlightingLoader.LoadXshd(reader);
        }
    }

    /// <summary>Repaints every colour in a definition with the scheme's colours, guessing each colour's role from its name.</summary>
    sealed class Recolor : IXshdVisitor
    {
        readonly EditorTheme _t;
        public Recolor(EditorTheme t) => _t = t;
        public void Apply(XshdSyntaxDefinition d) => d.AcceptElements(this);

        public object? VisitRuleSet(XshdRuleSet ruleSet) { ruleSet.AcceptElements(this); return null; }
        public object? VisitColor(XshdColor color) { Paint(color); return null; }
        public object? VisitKeywords(XshdKeywords keywords) { keywords.ColorReference.AcceptVisitor(this); return null; }
        public object? VisitSpan(XshdSpan span)
        {
            span.SpanColorReference.AcceptVisitor(this);
            span.BeginColorReference.AcceptVisitor(this);
            span.EndColorReference.AcceptVisitor(this);
            span.RuleSetReference.AcceptVisitor(this);
            return null;
        }
        public object? VisitImport(XshdImport import) => null;
        public object? VisitRule(XshdRule rule) { rule.ColorReference.AcceptVisitor(this); return null; }

        void Paint(XshdColor c)
        {
            var n = (c.Name ?? "").ToLowerInvariant();
            Color? old = null;
            try { old = c.Foreground?.GetColor(null); } catch { }
            c.Background = null;
            c.FontSize = null;
            Color pick;
            bool italic = false;
            if (n.Contains("added")) pick = _t.Added;
            else if (n.Contains("removed") || n.Contains("deleted")) pick = _t.Removed;
            else if (n.Contains("comment") || n.Contains("doc")) pick = _t.Comment;
            else if (n.Contains("string") || n.Contains("char") || n.Contains("attributevalue") || n.Contains("cdata") || n.Contains("verbatim") || n.Contains("value")) pick = _t.String;
            else if (n.Contains("number") || n.Contains("digit") || n.Contains("truefalse") || n.Contains("null") || n.Contains("constant") || n.Contains("bool") || n.Contains("entit") || n.Contains("literal")) pick = _t.Number;
            else if (n.Contains("type") || n.Contains("class") || n.Contains("struct") || n.Contains("interface") || n.Contains("namespace") || n.Contains("link") || n.Contains("code") || n.Contains("property")) { pick = _t.Type; italic = n.Contains("type"); }
            else if (n.Contains("method") || n.Contains("function") || n.Contains("call") || n.Contains("attribute") || n.Contains("selector") || n.Contains("section")) pick = _t.Function;
            else if (n.Contains("variable") || n.Contains("param") || n.Contains("this") || n.Contains("base") || n.Contains("key")) pick = n.Contains("key") && n.Contains("word") ? _t.Keyword : _t.Variable;
            else if (n.Contains("keyword") || n.Contains("modifier") || n.Contains("visibility") || n.Contains("operator") || n.Contains("tag") || n.Contains("heading") || n.Contains("header")
                     || n.Contains("preprocessor") || n.Contains("directive") || n.Contains("doctype") || n.Contains("declaration") || n.Contains("goto") || n.Contains("exception")
                     || n.Contains("checked") || n.Contains("unsafe") || n.Contains("context") || n.Contains("semantic") || n.Contains("getset") || n.Contains("command") || n.Contains("punctuation")) pick = _t.Keyword;
            else if (n.Contains("emphasis") || n.Contains("strong") || n.Contains("blockquote")) pick = _t.Foreground;
            else pick = ByHue(old);
            c.Foreground = new SimpleHighlightingBrush(pick);
            if (italic && !_t.IsLight) c.FontStyle = FontStyles.Italic;
        }

        /// <summary>For a colour with no telling name: map the original (light-background) colour's hue to a role.</summary>
        Color ByHue(Color? old)
        {
            if (old is not { } o) return _t.Foreground;
            double r = o.R / 255.0, g = o.G / 255.0, b = o.B / 255.0;
            double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
            if (d < 0.12) return max < 0.6 ? _t.Comment : _t.Foreground;
            double h = max == r ? 60 * (((g - b) / d) % 6) : max == g ? 60 * ((b - r) / d + 2) : 60 * ((r - g) / d + 4);
            if (h < 0) h += 360;
            return h switch { < 20 => _t.Keyword, < 50 => _t.String, < 75 => _t.Variable, < 165 => _t.Comment, < 200 => _t.Type, < 260 => _t.Keyword, < 300 => _t.Number, _ => _t.Keyword };
        }
    }

    // ───────── extra languages ─────────

    static string W(string words) => string.Concat(words.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => $"<Word>{System.Security.SecurityElement.Escape(w)}</Word>"));

    static string Def(string name, string? line, string? blockOpen, string? blockClose, string strings, string keywords, string types, string constants, bool ignoreCase = false, string extraRules = "")
    {
        var sb = new StringBuilder();
        sb.Append($"<SyntaxDefinition name=\"{name}\" xmlns=\"http://icsharpcode.net/sharpdevelop/syntaxdefinition/2008\">");
        sb.Append("<Color name=\"Comment\" foreground=\"Green\"/><Color name=\"String\" foreground=\"Brown\"/><Color name=\"Keywords\" foreground=\"Blue\" fontWeight=\"bold\"/>");
        sb.Append("<Color name=\"Types\" foreground=\"Teal\"/><Color name=\"Constants\" foreground=\"Purple\"/><Color name=\"NumberLiteral\" foreground=\"Purple\"/><Color name=\"MethodCall\" foreground=\"DarkGreen\"/><Color name=\"Variable\" foreground=\"DarkOrange\"/><Color name=\"Section\" foreground=\"DarkGreen\"/><Color name=\"Key\" foreground=\"DarkOrange\"/>");
        sb.Append($"<RuleSet ignoreCase=\"{(ignoreCase ? "true" : "false")}\">");
        if (blockOpen is not null) sb.Append($"<Span color=\"Comment\" multiline=\"true\"><Begin>{X(Regex.Escape(blockOpen))}</Begin><End>{X(Regex.Escape(blockClose!))}</End></Span>");
        if (line is not null) sb.Append($"<Span color=\"Comment\"><Begin>{X(Regex.Escape(line))}</Begin></Span>");
        foreach (var q in strings)
        {
            var e = X(Regex.Escape(q.ToString()));
            sb.Append($"<Span color=\"String\" multiline=\"{(q == '`' ? "true" : "false")}\"><Begin>{e}</Begin><End>{e}</End><RuleSet><Span begin=\"\\\\\" end=\".\"/></RuleSet></Span>");
        }
        sb.Append(extraRules);
        if (keywords.Length > 0) sb.Append($"<Keywords color=\"Keywords\">{W(keywords)}</Keywords>");
        if (types.Length > 0) sb.Append($"<Keywords color=\"Types\">{W(types)}</Keywords>");
        if (constants.Length > 0) sb.Append($"<Keywords color=\"Constants\">{W(constants)}</Keywords>");
        sb.Append("<Rule color=\"MethodCall\">\\b[\\w]+(?=\\s*\\()</Rule>");
        sb.Append("<Rule color=\"NumberLiteral\">\\b0[xX][0-9a-fA-F_]+|\\b0[bB][01_]+|(\\b\\d[\\d_]*(\\.[0-9_]+)?|\\.[0-9]+)([eE][+-]?[0-9]+)?</Rule>");
        sb.Append("</RuleSet></SyntaxDefinition>");
        return sb.ToString();
    }

    static string X(string s) => System.Security.SecurityElement.Escape(s) ?? s;

    const string JsKeywords = "break case catch class const continue debugger default delete do else export extends finally for from function if import in instanceof let new of return static super switch this throw try typeof var void while with yield async await get set as";

    static string? Generated(string name) => name switch
    {
        "TeX" => """
            <SyntaxDefinition name="TeX" xmlns="http://icsharpcode.net/sharpdevelop/syntaxdefinition/2008">
              <Color name="Comment" /><Color name="Keyword" /><Color name="String" /><Color name="Number" />
              <RuleSet>
                <Rule color="Keyword">\\([A-Za-z@]+\*?|.)</Rule>
                <Span color="Comment" begin="%" />
                <Span color="String" begin="\$" end="\$"><RuleSet><Rule color="Keyword">\\([A-Za-z]+|.)</Rule></RuleSet></Span>
                <Rule color="Number">\b\d+(\.\d+)?\b</Rule>
              </RuleSet>
            </SyntaxDefinition>
            """.Trim(), // (the control's own has no main rule set and can't be loaded)
        "Go" => Def("Go", "//", "/*", "*/", "\"'`",
            "break case chan const continue default defer else fallthrough for func go goto if import interface map package range return select struct switch type var",
            "bool byte complex64 complex128 error float32 float64 int int8 int16 int32 int64 rune string uint uint8 uint16 uint32 uint64 uintptr any",
            "true false nil iota"),
        "Rust" => Def("Rust", "//", "/*", "*/", "\"",
            "as async await break const continue crate dyn else enum extern fn for if impl in let loop match mod move mut pub ref return self Self static struct super trait type unsafe use where while macro_rules",
            "bool char f32 f64 i8 i16 i32 i64 i128 isize str u8 u16 u32 u64 u128 usize String Vec Option Result Box",
            "true false None Some Ok Err", extraRules: "<Rule color=\"MethodCall\">\\b[\\w]+!</Rule>"),
        "TypeScript" => Def("TypeScript", "//", "/*", "*/", "\"'`",
            JsKeywords + " abstract declare enum implements interface keyof namespace private protected public readonly type satisfies is infer module",
            "any boolean never number object string symbol unknown bigint void undefined",
            "true false null undefined NaN Infinity"),
        "Kotlin" => Def("Kotlin", "//", "/*", "*/", "\"'",
            "as break class continue do else for fun if in interface is object package return super this throw try typealias typeof val var when while by catch constructor finally get import init set where abstract annotation companion const data enum external final inline inner internal lateinit open operator out override private protected public sealed suspend vararg",
            "Any Boolean Byte Char Double Float Int Long Nothing Short String Unit List Map Set Array",
            "true false null"),
        "Swift" => Def("Swift", "//", "/*", "*/", "\"",
            "associatedtype class deinit enum extension fileprivate func import init inout internal let open operator private protocol public static struct subscript typealias var break case continue default defer do else fallthrough for guard if in repeat return switch where while as catch is rethrows throw throws try async await some any self Self super",
            "Int Double Float Bool String Character Array Dictionary Set Optional Void",
            "true false nil"),
        "Lua" => Def("Lua", "--", "--[[", "]]", "\"'",
            "and break do else elseif end for function goto if in local not or repeat return then until while",
            "", "true false nil self"),
        "Ruby" => Def("Ruby", "#", "=begin", "=end", "\"'",
            "alias and begin break case class def defined? do else elsif end ensure for if in module next not or redo rescue retry return self super then undef unless until when while yield require attr_accessor attr_reader puts",
            "", "true false nil", extraRules: "<Rule color=\"Constants\">:[A-Za-z_]\\w*</Rule><Rule color=\"Variable\">@{1,2}[A-Za-z_]\\w*</Rule>"),
        "Shell" => Def("Shell", "#", null, null, "\"'",
            "if then else elif fi case esac for while until do done in function return exit break continue local export readonly declare unset shift source alias echo cd set eval exec trap test sudo",
            "", "true false",
            extraRules: "<Rule color=\"Variable\">\\$\\{[^}]*\\}|\\$[A-Za-z_0-9@#?$!*-]+</Rule>"),
        "Batch" => Def("Batch", null, null, null, "\"",
            "if else for in do goto call exit echo set setlocal endlocal pushd popd shift not exist defined errorlevel start cd rd md del copy move ren type cls pause title choice",
            "", "on off nul", ignoreCase: true,
            extraRules: "<Span color=\"Comment\"><Begin>(?i)^\\s*(rem\\b|::)</Begin></Span><Rule color=\"Variable\">%[^%\\s]+%|%~?[0-9a-z]|![^!\\s]+!</Rule><Rule color=\"Section\">^\\s*:[A-Za-z_]\\w*</Rule>"),
        "Yaml" => Def("Yaml", "#", null, null, "\"'",
            "", "", "true false null yes no on off ~",
            extraRules: "<Rule color=\"Key\">^\\s*-?\\s*[^\\s:#'\"][^:#]*(?=:(\\s|$))</Rule><Rule color=\"Keywords\">^---|^\\.\\.\\.|&amp;\\w+|\\*\\w+</Rule>"),
        "Ini" => Def("Ini", "#", null, null, "\"",
            "", "", "true false",
            extraRules: "<Span color=\"Comment\"><Begin>^\\s*;</Begin></Span><Rule color=\"Section\">^\\s*\\[[^\\]]*\\]</Rule><Rule color=\"Key\">^\\s*[^=:\\s\\[;#][^=:]*?(?=\\s*[=:])</Rule>"),
        _ => null,
    };
}
