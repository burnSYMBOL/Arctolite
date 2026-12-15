using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Arctolite.Core.Apps.AI;

/// <summary>
/// A sentence to read aloud: <see cref="Text"/> is what the voice says (Markdown, citations, links and code removed);
/// <see cref="Start"/> and <see cref="Length"/> are where it came from in the answer's raw Markdown, so the chat can
/// highlight it while it's read.
/// </summary>
public sealed record SpokenSentence(int Index, string Text, int Start, int Length);

/// <summary>Turns Markdown answers into text a voice can read.</summary>
public static partial class SpeechText
{
    /// <summary>What a code block becomes when read aloud.</summary>
    public const string CodePlaceholder = "Code shown on screen.";

    [GeneratedRegex(@"!\[([^\]]*)\]\([^)]*\)")] private static partial Regex ImageRx();
    [GeneratedRegex(@"\[([^\]\[]+)\]\((?:[^()\s]|\([^)]*\))+\)")] private static partial Regex LinkRx();
    [GeneratedRegex(@"\s?\[\^?\d{1,3}(?:\s*[,;–-]\s*\d{1,3})*\]")] private static partial Regex CitationRx();
    [GeneratedRegex(@"\s?【\d{1,3}(?:[^】]{0,40})】")] private static partial Regex WideCitationRx();
    [GeneratedRegex(@"<https?://[^>\s]+>|\bhttps?://[^\s<>()\[\]]+|\bwww\.[^\s<>()\[\]]+", RegexOptions.IgnoreCase)] private static partial Regex UrlRx();
    [GeneratedRegex(@"`([^`\n]*)`")] private static partial Regex InlineCodeRx();
    [GeneratedRegex(@"</?[a-zA-Z][a-zA-Z0-9]*(?:\s[^<>]*)?/?>")] private static partial Regex HtmlTagRx();
    [GeneratedRegex(@"(\*\*\*|\*\*|__|~~)")] private static partial Regex StrongRx();
    // Emphasis spans are short; the bound keeps a long line of unpaired * or _ linear (an unbounded .+? is quadratic).
    [GeneratedRegex(@"(?<![\p{L}\p{N}*])[*_](?=\S)(.{1,300}?)(?<=\S)[*_](?![\p{L}\p{N}*])")] private static partial Regex EmRx();
    [GeneratedRegex(@"^\s{0,3}#{1,6}\s+(.*?)\s*#*\s*$")] private static partial Regex HeadingRx();
    [GeneratedRegex(@"^\s*(?:[-*+•]|\d{1,3}[.)])\s+(?:\[[ xX]\]\s+)?")] private static partial Regex ListMarkRx();
    [GeneratedRegex(@"^\s*\|?\s*:?-{2,}:?\s*(\|\s*:?-{2,}:?\s*)*\|?\s*$")] private static partial Regex TableSepRx();
    [GeneratedRegex(@"^\s{0,3}([-*_])(\s*\1){2,}\s*$")] private static partial Regex RuleRx();
    [GeneratedRegex(@"^\s{0,3}(`{3,}|~{3,})")] private static partial Regex FenceRx();
    [GeneratedRegex(@"\s+")] private static partial Regex SpaceRx();
    [GeneratedRegex(@"\s+([,.;:!?])")] private static partial Regex SpaceBeforePunctRx();
    [GeneratedRegex(@"([,;:])(?:\s*[,;:])+")] private static partial Regex RepeatedPunctRx();

    /// <summary>A whole answer as plain spoken text (code blocks become <see cref="CodePlaceholder"/>).</summary>
    public static string Clean(string markdown)
    {
        var s = new SentenceStream();
        var all = s.Append(markdown).Concat(s.Complete());
        return string.Join(" ", all.Select(x => x.Text));
    }

    /// <summary>One line (or a piece of one) of Markdown as spoken text. Empty when nothing is worth saying.</summary>
    public static string CleanFragment(string fragment)
    {
        var lines = fragment.Replace("\r", "").Split('\n');
        var sb = new StringBuilder();
        foreach (var raw in lines)
        {
            var line = raw;
            if (string.IsNullOrWhiteSpace(line) || TableSepRx().IsMatch(line) && line.Contains('-') || RuleRx().IsMatch(line)) continue;
            if (FenceRx().IsMatch(line)) continue;
            var h = HeadingRx().Match(line);
            if (h.Success) line = h.Groups[1].Value;
            line = line.TrimStart();
            while (line.StartsWith('>')) line = line[1..].TrimStart();
            line = ListMarkRx().Replace(line, "");
            if (line.Contains('|'))
            {
                var t = line.Trim().Trim('|');
                var cells = Regex.Split(t, @"(?<!\\)\|").Select(c => c.Trim()).Where(c => c.Length > 0);
                line = string.Join(", ", cells);
            }
            line = Inline(line);
            if (line.Length == 0) continue;
            if (sb.Length > 0) sb.Append(' ');
            sb.Append(line);
        }
        return Tidy(sb.ToString());
    }

    static string Inline(string s)
    {
        s = ImageRx().Replace(s, "$1");
        s = LinkRx().Replace(s, m => UrlRx().IsMatch(m.Groups[1].Value) ? "" : m.Groups[1].Value);
        s = CitationRx().Replace(s, "");
        s = WideCitationRx().Replace(s, "");
        s = UrlRx().Replace(s, "");
        s = InlineCodeRx().Replace(s, m => m.Groups[1].Value.Length > 40 ? "code shown on screen" : m.Groups[1].Value);
        s = HtmlTagRx().Replace(s, " ");
        s = s.Replace("&nbsp;", " ").Replace("&amp;", "&").Replace("&lt;", "<").Replace("&gt;", ">").Replace("&quot;", "\"");
        s = StrongRx().Replace(s, "");
        s = EmRx().Replace(s, "$1");
        s = s.Replace("`", "").Replace("\\", "");
        return RemoveEmoji(s).Trim();
    }

    static string Tidy(string s)
    {
        s = SpaceRx().Replace(s, " ").Trim();
        s = SpaceBeforePunctRx().Replace(s, "$1");
        s = RepeatedPunctRx().Replace(s, "$1");
        s = s.Trim(' ', ',', ';');
        return s.Any(char.IsLetterOrDigit) ? s : "";
    }

    /// <summary>Emoji and pictographs (voices read them out as "grinning face"), variation selectors and joiners.</summary>
    static string RemoveEmoji(string s)
    {
        if (s.All(c => c < 0x2000)) return s;
        var sb = new StringBuilder(s.Length);
        var e = StringInfo.GetTextElementEnumerator(s);
        while (e.MoveNext())
        {
            var el = (string)e.Current;
            int cp = char.ConvertToUtf32(el, 0);
            bool pictograph = cp is >= 0x1F000 and <= 0x1FAFF or >= 0x2600 and <= 0x27BF or >= 0x2B00 and <= 0x2BFF or 0xFE0F or 0x200D;
            if (!pictograph) sb.Append(el);
        }
        return sb.ToString();
    }
}

/// <summary>
/// Cuts an answer into sentences while it's still being written, so the first one can be read aloud while the rest
/// streams in. Feed it every token with <see cref="Append"/>; it returns the sentences that are finished (a sentence
/// is finished once the character after its full stop has arrived). <see cref="Complete"/> returns the rest.
/// Code blocks are held back until they close and become one <see cref="SpeechText.CodePlaceholder"/>.
/// </summary>
public sealed class SentenceStream
{
    readonly StringBuilder _raw = new();
    int _start;   // where the next sentence starts in _raw
    int _scan;    // how far _raw has been looked at for the current sentence
    int _index;
    bool _inFence;
    string _fence = "";
    int _fenceStart;

    /// <summary>Sentences longer than this are cut at a comma (or similar) so reading never waits too long.</summary>
    public int SoftLimit { get; init; } = 260;

    /// <summary>Everything appended so far (the raw Markdown).</summary>
    public string Text => _raw.ToString();

    public IReadOnlyList<SpokenSentence> Append(string text)
    {
        if (string.IsNullOrEmpty(text)) return Array.Empty<SpokenSentence>();
        _raw.Append(text.Replace("\r", ""));
        return Cut(final: false);
    }

    /// <summary>The answer is finished: everything not yet returned.</summary>
    public IReadOnlyList<SpokenSentence> Complete() => Cut(final: true);

    static readonly HashSet<string> Abbreviations = new(StringComparer.OrdinalIgnoreCase)
    {
        "mr", "mrs", "ms", "dr", "prof", "sr", "jr", "st", "vs", "etc", "e.g", "i.e", "eg", "ie", "no", "fig", "approx", "inc",
        "ltd", "co", "corp", "dept", "est", "min", "max", "mt", "ft", "u.s", "u.k", "a.m", "p.m", "cf", "al", "vol", "ca",
    };

    List<SpokenSentence> Cut(bool final)
    {
        var output = new List<SpokenSentence>();
        int n = _raw.Length;
        int i = Math.Max(_scan, _start);
        while (i < n || final && _start < n)
        {
            if (_inFence)
            {
                // Look for the closing fence on its own line.
                int lineStart = i;
                int nl = IndexOf('\n', lineStart);
                if (nl < 0 && !final) { i = lineStart; break; }
                int lineEnd = nl < 0 ? n : nl;
                var line = _raw.ToString(lineStart, lineEnd - lineStart);
                bool closes = line.TrimStart().StartsWith(_fence, StringComparison.Ordinal) && line.Trim().Trim(_fence[0]).Length == 0;
                if (closes || nl < 0)
                {
                    int end = nl < 0 ? n : nl + 1;
                    output.Add(new SpokenSentence(_index++, SpeechText.CodePlaceholder, _fenceStart, end - _fenceStart));
                    _inFence = false;
                    _start = i = end;
                    continue;
                }
                i = nl + 1;
                continue;
            }

            if (i >= n)
            {
                // Final: whatever is left is the last sentence.
                Emit(output, _start, n);
                _start = i = n;
                break;
            }

            char c = _raw[i];
            // A code fence at the start of a line.
            if ((i == 0 || _raw[i - 1] == '\n') && (c is '`' or '~' || c == ' ' && i + 3 < n))
            {
                int nl = IndexOf('\n', i);
                if (nl < 0 && !final && n - i < 8) break; // not sure yet whether it's a fence
                var lineText = _raw.ToString(i, (nl < 0 ? n : nl) - i);
                var fm = Regex.Match(lineText, @"^\s{0,3}(`{3,}|~{3,})");
                if (fm.Success)
                {
                    Emit(output, _start, i);
                    _inFence = true;
                    _fence = fm.Groups[1].Value;
                    _fenceStart = i;
                    if (nl < 0) { _start = i; _scan = n; i = n; if (!final) break; continue; }
                    _start = i;
                    i = nl + 1;
                    continue;
                }
            }

            if (c == '\n')
            {
                Emit(output, _start, i + 1);
                _start = i + 1;
                i++;
                continue;
            }

            if (c is '.' or '!' or '?' or '…' or '。' or '！' or '？')
            {
                // Skip what may follow the mark: closing quotes, brackets, emphasis, a citation, more marks.
                int j = i + 1;
                while (j < n)
                {
                    char d = _raw[j];
                    if (d is '"' or '\'' or '”' or '’' or ')' or ']' or '*' or '_' or '.' or '!' or '?' or '…') { j++; continue; }
                    if (d == '[')
                    {
                        var m = Regex.Match(_raw.ToString(j, Math.Min(16, n - j)), @"^\[\^?\d{1,3}(?:\s*[,;]\s*\d{1,3})*\]");
                        if (m.Success) { j += m.Length; continue; }
                        if (!final && n - j < 12 && Regex.IsMatch(_raw.ToString(j, n - j), @"^\[\^?[\d,; ]*$")) { j = -1; break; }
                    }
                    break;
                }
                if (j < 0) break; // a citation may still be arriving
                if (j >= n && !final) break; // need to see what comes next
                bool boundary = j >= n || char.IsWhiteSpace(_raw[j]);
                if (boundary && c == '.' && IsAbbreviationOrNumber(i)) boundary = false;
                if (boundary)
                {
                    Emit(output, _start, j);
                    _start = j;
                    i = j;
                    continue;
                }
                i = j > i + 1 ? j : i + 1;
                continue;
            }

            // A very long sentence: cut at a comma so the voice isn't kept waiting.
            if (i - _start > SoftLimit && c == ' ' && i > 0 && _raw[i - 1] is ',' or ';' or ':' or '—')
            {
                Emit(output, _start, i);
                _start = i;
            }
            i++;
        }
        _scan = Math.Max(i, _start);
        return output;
    }

    int IndexOf(char ch, int from)
    {
        for (int k = from; k < _raw.Length; k++) if (_raw[k] == ch) return k;
        return -1;
    }

    /// <summary>"Dr.", "e.g.", "J." (an initial), "3." at the start of a line (a numbered list) aren't ends.</summary>
    bool IsAbbreviationOrNumber(int dot)
    {
        int k = dot - 1;
        while (k >= 0 && (char.IsLetterOrDigit(_raw[k]) || _raw[k] == '.')) k--;
        var word = _raw.ToString(k + 1, dot - k - 1);
        if (word.Length == 0) return false;
        if (Abbreviations.Contains(word)) return true;
        if (word.Length == 1 && char.IsUpper(word[0])) return true;
        if (word.All(char.IsDigit))
        {
            // "1." at the start of a line is a list number.
            int b = k;
            while (b >= 0 && _raw[b] is ' ' or '\t') b--;
            return b < 0 || _raw[b] == '\n';
        }
        return false;
    }

    void Emit(List<SpokenSentence> output, int from, int to)
    {
        if (to <= from) return;
        var raw = _raw.ToString(from, to - from);
        var text = SpeechText.CleanFragment(raw);
        if (text.Length == 0) return;
        // Leading and trailing blanks aren't part of the highlight.
        int lead = raw.Length - raw.TrimStart().Length;
        int len = raw.Trim().Length;
        output.Add(new SpokenSentence(_index++, text, from + lead, len));
    }
}

/// <summary>Words that control voice chat.</summary>
public enum VoiceCommand { None, End }

public static partial class VoiceCommands
{
    [GeneratedRegex(@"[^\p{L}\p{N}' ]+")] private static partial Regex PunctRx();
    [GeneratedRegex(@"\s+")] private static partial Regex SpaceRx();

    static readonly string[] Leading = { "ok", "okay", "hey", "please", "um", "uhm", "uh", "erm", "so", "well", "arctolite", "arc to light", "alright", "all right", "now", "and", "oh" };
    static readonly string[] Trailing = { "please", "now", "thanks", "thank you", "arctolite", "arc to light", "then", "for now", "right now" };

    static readonly HashSet<string> End = new(StringComparer.Ordinal)
    {
        "stop", "cancel", "goodbye", "good bye", "bye", "bye bye", "stop listening", "stop talking", "end", "end chat",
        "end voice chat", "end the chat", "exit", "quit", "that's all", "that is all", "that's it", "never mind", "nevermind",
        "i'm done", "we're done", "i am done", "we are done", "stop voice chat", "goodbye arctolite", "see you", "see you later",
    };

    /// <summary>
    /// What a whole utterance asks for. Only the whole utterance counts: "stop" ends voice chat, "how do I stop
    /// a leak" is a question.
    /// </summary>
    public static VoiceCommand Parse(string? utterance)
    {
        var t = Normalize(utterance);
        if (t.Length == 0) return VoiceCommand.None;
        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach (var w in Leading)
                if (t.StartsWith(w + " ", StringComparison.Ordinal)) { t = t[(w.Length + 1)..]; changed = true; }
            foreach (var w in Trailing)
                if (t.EndsWith(" " + w, StringComparison.Ordinal)) { t = t[..^(w.Length + 1)]; changed = true; }
        }
        // "stop stop", "bye bye bye"
        var words = t.Split(' ');
        if (words.Length > 1 && words.All(w => w == words[0])) t = words[0];
        return End.Contains(t) ? VoiceCommand.End : VoiceCommand.None;
    }

    /// <summary>Lower case, no punctuation, single spaces; curly apostrophes made straight.</summary>
    public static string Normalize(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        var t = s.ToLowerInvariant().Replace('’', '\'').Replace('‘', '\'');
        t = PunctRx().Replace(t, " ");
        return SpaceRx().Replace(t, " ").Trim().Trim('\'').Trim();
    }
}

/// <summary>
/// The hands-free wake phrase "Hey Arctolite". "Arctolite" isn't in the speech model's vocabulary, so Vosk listens
/// for the words that sound the same ("hey arc to light") with a grammar of just that phrase and "[unk]".
/// </summary>
public static class WakePhrase
{
    public const string Display = "Hey Arctolite";

    /// <summary>The grammar for Vosk (JSON array of phrases).</summary>
    public const string VoskGrammar = "[\"hey arc to light\", \"hey arc too light\", \"[unk]\"]";

    /// <summary>The phrases for Windows' own recognizer (on-device list constraint).</summary>
    public static readonly string[] WindowsPhrases = { "hey arctolite", "hey arc to light" };

    public static bool Matches(string? text)
    {
        var t = VoiceCommands.Normalize(text).Replace("[unk]", " ").Trim();
        t = string.Join(' ', t.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => w != "unk"));
        return t is "hey arc to light" or "hey arc too light" or "hey arctolite" or "hey arctic light" or "hey arc light";
    }
}
