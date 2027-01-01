using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Arctolite.Core.Apps.Translate;
using Arctolite.UI.Apps.Calendar;

namespace Arctolite.UI.Apps.Translate;

/// <summary>How a word or name of yours is always translated (glossary.json).</summary>
public sealed class GlossaryTerm { public string From { get; set; } = ""; public string To { get; set; } = ""; public string Word { get; set; } = ""; public string Means { get; set; } = ""; public bool Off { get; set; } }
public sealed class GlossaryBook { public List<GlossaryTerm> Terms { get; set; } = new(); }

/// <summary>Your own words. The engine is given the text as HTML with each of them in a tag; it keeps the tags where their words go, and there your word is put in.</summary>
static class Glossary
{
    static readonly SharedFile<GlossaryBook> File_ = new(TranslateApp.Info, "glossary.json", b => { b.Terms ??= new(); b.Terms.RemoveAll(t => t is null || string.IsNullOrWhiteSpace(t.Word) || string.IsNullOrWhiteSpace(t.Means)); });
    public static List<GlossaryTerm> Terms => File_.Value.Terms;
    /// <summary>Changes with every change: what was translated before no longer counts.</summary>
    public static int Version { get; private set; }
    public static void Save() { Version++; File_.Save(); Changed?.Invoke(); }
    public static event Action? Changed;

    /// <summary>The terms that count from one language to another, the longest first. A pair counts in both directions.</summary>
    public static List<(string Word, string Means)> For(string from, string to) => Terms.Where(t => !t.Off).Select(t => t.From == from && t.To == to ? (t.Word.Trim(), t.Means.Trim()) : t.From == to && t.To == from ? (t.Means.Trim(), t.Word.Trim()) : default).Where(t => t.Item1 is { Length: > 0 }).DistinctBy(t => t.Item1.ToLowerInvariant()).OrderByDescending(t => t.Item1.Length).ToList();

    static bool Spaceless(string s) => s.Any(c => c is >= '\u3040' and <= '\u30FF' or >= '\u3400' and <= '\u9FFF' or >= '\u0E00' and <= '\u0E7F');
    static Regex Find(List<(string Word, string Means)> terms) => new(string.Join('|', terms.Select(t => Spaceless(t.Word) ? Regex.Escape(t.Word) : @"(?<![\p{L}\p{N}])" + Regex.Escape(t.Word) + @"(?![\p{L}\p{N}])")), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>One piece of text as HTML, its terms in tags. <paramref name="put"/> collects what belongs into them.</summary>
    internal static string Mark(string text, List<(string Word, string Means)> terms, List<string> put)
    {
        if (terms.Count == 0) return Html(text); var b = new StringBuilder(); int at = 0;
        foreach (Match m in Find(terms).Matches(text))
        {
            var means = terms.First(t => t.Word.Equals(m.Value, StringComparison.OrdinalIgnoreCase)).Means; var word = terms.First(t => t.Word.Equals(m.Value, StringComparison.OrdinalIgnoreCase)).Word;
            if (char.IsUpper(m.Value[0]) && char.IsLower(word[0]) && char.IsLower(means[0])) means = char.ToUpper(means[0]) + means[1..];
            b.Append(Html(text[at..m.Index])).Append("<i id=\"g").Append(put.Count).Append("\">").Append(Html(m.Value)).Append("</i>"); put.Add(means); at = m.Index + m.Length;
        }
        return b.Append(Html(text[at..])).ToString();
    }
    internal static string Html(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
    static readonly Regex Tagged = new("<i id=\"g(\\d+)\">(.*?)</i>", RegexOptions.Singleline);
    /// <summary>Puts the terms' own translations in. A tag that came back in two halves counts once.</summary>
    internal static string Fill(string html, List<string> put) { if (put.Count == 0) return html; var had = new HashSet<int>(); return Tagged.Replace(html, m => int.TryParse(m.Groups[1].Value, out int n) && n < put.Count && had.Add(n) ? Html(put[n]) : ""); }
    internal static string Plain(string html) => WebUtility.HtmlDecode(Regex.Replace(html, "</?[a-zA-Z][^<>]*>", ""));

    /// <summary>A plain text through the engine, with your words in it. Without any of them it goes as it always did.</summary>
    public static async Task<string> Run(string text, string from, string to, Func<string, bool, Task<string>> engine)
    {
        var terms = For(from, to); if (terms.Count == 0 || !Find(terms).IsMatch(text)) return await engine(text, false); var put = new List<string>(); var html = Mark(text, terms, put); return Plain(Fill(await engine(html, true), put));
    }
}

/// <summary>Text made of several pieces that look different (a bold word, a link): translated as one sentence, with each piece's words found again afterwards.</summary>
static class Pieces
{
    /// <summary>One paragraph for the engine. Pieces with <paramref name="keep"/> (code, addresses) come back as they are.</summary>
    public static string Join(IReadOnlyList<string> runs, List<(string Word, string Means)> terms, List<string> put, Func<int, bool>? keep = null)
    {
        if (runs.Count == 1) return Glossary.Mark(runs[0], terms, put); var b = new StringBuilder();
        for (int i = 0; i < runs.Count; i++) { if (runs[i].Length == 0) continue; b.Append("<b id=\"r").Append(i).Append("\">"); if (keep?.Invoke(i) == true) b.Append("<i id=\"g").Append(put.Count).Append("\">").Append(Glossary.Html(runs[i])).Append("</i>"); else b.Append(Glossary.Mark(runs[i], terms, put)); if (keep?.Invoke(i) == true) put.Add(runs[i]); b.Append("</b>"); }
        return b.ToString();
    }
    /// <summary>The pieces in the order the translation has them.</summary>
    public static List<(int Run, string Text)> Split(string html, int runs)
    {
        var l = new List<(int Run, string Text)>(); int cur = runs == 1 ? 0 : -1, at = 0; void Put(string t) { t = WebUtility.HtmlDecode(t); if (t.Length == 0) return; int r = cur >= 0 ? cur : l.Count > 0 ? l[^1].Run : 0; if (l.Count > 0 && l[^1].Run == r) l[^1] = (r, l[^1].Text + t); else l.Add((r, t)); }
        foreach (Match m in Regex.Matches(html, "<(/?)([a-zA-Z]+)(?: id=\"([rg])(\\d+)\")?[^<>]*>")) { Put(html[at..m.Index]); at = m.Index + m.Length; if (m.Groups[2].Value == "b") cur = m.Groups[1].Length > 0 ? runs == 1 ? 0 : -1 : m.Groups[3].Value == "r" && int.TryParse(m.Groups[4].Value, out int n) && n < runs ? n : cur; }
        Put(html[at..]); return l;
    }
    /// <summary>One text for each piece, in the document's order. When the translation has them in another order, the words are shared out by length instead: the text is always right, a bold word may sit beside its place.</summary>
    public static string[] InOrder(List<(int Run, string Text)> parts, IReadOnlyList<string> runs)
    {
        for (int i = 1; i < parts.Count; i++) if (parts[i].Run < parts[i - 1].Run) return DocxTranslate.Distribute(string.Concat(parts.Select(p => p.Text)), runs.Select(r => r.Length).ToArray());
        var o = new string[runs.Count]; Array.Fill(o, ""); foreach (var (r, t) in parts) o[r] += t; return o;
    }
}

/// <summary>Long texts, a few lines at a time: what was translated is shown at once, and lines that didn't change aren't done again.</summary>
sealed class LongText
{
    /// <summary>The most the text box takes (a novel is a document: it can be opened as a file).</summary>
    public const int Most = 100_000; const int Piece = 1800;
    readonly Dictionary<string, string> _done = new(); string _for = "";
    public static bool Is(string text) => text.Length > 2500;
    /// <param name="so">What there is so far, and how far it is (0…1). False: stop, something else is wanted.</param>
    public async Task<string?> Translate(string text, string pair, Func<string, Task<string>> engine, Func<string, double, bool> so)
    {
        if (_for != pair || _done.Count > 8000) { _done.Clear(); _for = pair; } var parts = Cut(text); var o = new string?[parts.Count]; for (int i = 0; i < parts.Count; i++) o[i] = parts[i].Words.Trim().Length == 0 ? "" : _done.GetValueOrDefault(parts[i].Words);
        while (true)
        {
            var now = new List<int>(); int size = 0; for (int i = 0; i < o.Length && size < Piece; i++) if (o[i] is null) { now.Add(i); size += parts[i].Words.Length; } if (now.Count == 0) break;
            var back = TextBatch.Split(await engine(string.Join("\n", now.Select(i => parts[i].Words))), now.Count); for (int k = 0; k < now.Count; k++) { int i = now[k]; o[i] = _done[parts[i].Words] = back is not null ? back[k] : (await engine(parts[i].Words)).Trim(); }
            int first = Array.IndexOf(o, null); if (!so(Put(first < 0 ? o.Length : first), (double)o.Count(x => x is not null) / o.Length)) return null;
        }
        return Put(o.Length); string Put(int n) { var b = new StringBuilder(); for (int i = 0; i < n; i++) b.Append(parts[i].Before).Append(o[i]).Append(parts[i].After); return b.ToString(); }
    }
    /// <summary>Lines, and the sentences of very long ones, with the blanks around them.</summary>
    internal static List<(string Before, string Words, string After)> Cut(string text)
    {
        var l = new List<(string, string, string)>(); int at = 0; while (at < text.Length)
        {
            int end = text.IndexOf('\n', at); int stop = end < 0 ? text.Length : end + 1; if (stop - at > Piece) { int s = -1; for (int i = at + Piece / 2; i < at + Piece; i++) if (text[i] is '。' or '！' or '？' || text[i] == ' ' && text[i - 1] is '.' or '!' or '?' or ';' or ':' && text[i] == ' ') s = i + 1; if (s < 0) { s = text.LastIndexOf(' ', at + Piece, Piece / 2) + 1; if (s <= at) s = at + Piece; } stop = s; }
            var line = text[at..stop]; var w = line.Trim(); int lead = w.Length == 0 ? line.Length : line.IndexOf(w, StringComparison.Ordinal); l.Add((line[..lead], w, line[(lead + w.Length)..])); at = stop;
        }
        return l;
    }
}
