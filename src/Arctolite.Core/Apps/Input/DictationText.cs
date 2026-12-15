using System.Text;

namespace Arctolite.Core.Apps.Input;

/// <summary>Something dictation does to the focused field.</summary>
public abstract record DictationOp
{
    public sealed record Type(string Text) : DictationOp;
    public sealed record Enter : DictationOp;
    public sealed record Tab : DictationOp;
    public sealed record Backspace(int Count) : DictationOp;
    /// <summary>"Stop listening".</summary>
    public sealed record Stop : DictationOp;
}

/// <summary>
/// Turns what the recogniser heard into text for a text field: spoken punctuation ("comma", "period", "question
/// mark", "new line", "new paragraph", "open quote"…), editing commands ("delete that", "backspace", "press enter",
/// "stop listening"), spacing (no space before a comma, one after it) and capitals at the start of sentences. It keeps
/// state between utterances, so "hello" then "comma how are you" types "Hello, how are you".
/// Vosk hears lower-case words without punctuation; Windows dictation already adds some — both work.
/// </summary>
public sealed class DictationComposer
{
    public bool VoiceCommands { get; set; } = true;
    public bool CapitalizeSentences { get; set; } = true;

    char _last;           // last character typed ('\0' = nothing yet)
    bool _capNext;        // the next word starts a sentence
    bool _noSpaceNext;    // after an opening bracket or quote
    bool _quoteOpen;
    readonly Stack<(int Length, char LastBefore, bool CapBefore)> _chunks = new(); // per utterance, for "delete that"

    /// <summary>
    /// Starts a dictation into a field. <paramref name="before"/> is the text before the cursor when it's known
    /// (null when it isn't): an empty field or one ending a sentence starts with a capital, and a space is added
    /// after a word that's already there.
    /// </summary>
    public void Begin(string? before)
    {
        _chunks.Clear();
        _quoteOpen = false;
        _noSpaceNext = false;
        if (before is null) { _last = '\0'; _capNext = false; return; }
        var trimmed = before.TrimEnd(' ');
        _last = before.Length == 0 ? '\0' : before[^1];
        _capNext = trimmed.Length == 0 || trimmed[^1] is '.' or '!' or '?' or '\n' or '\r';
    }

    static readonly (string[] Words, string Text, bool Attach, bool EndsSentence)[] Punctuation =
    {
        (new[] { "comma" }, ",", true, false),
        (new[] { "period" }, ".", true, true),
        (new[] { "full", "stop" }, ".", true, true),
        (new[] { "question", "mark" }, "?", true, true),
        (new[] { "exclamation", "mark" }, "!", true, true),
        (new[] { "exclamation", "point" }, "!", true, true),
        (new[] { "colon" }, ":", true, false),
        (new[] { "semicolon" }, ";", true, false),
        (new[] { "semi", "colon" }, ";", true, false),
        (new[] { "ellipsis" }, "…", true, false),
        (new[] { "dot", "dot", "dot" }, "…", true, false),
        (new[] { "hyphen" }, "-", true, false),
        (new[] { "dash" }, "–", false, false),
        (new[] { "apostrophe" }, "'", true, false),
        (new[] { "at", "sign" }, "@", false, false),
        (new[] { "ampersand" }, "&", false, false),
        (new[] { "percent", "sign" }, "%", true, false),
        (new[] { "hashtag" }, "#", false, false),
        (new[] { "slash" }, "/", true, false),
        (new[] { "smiley", "face" }, ":)", false, false),
    };

    /// <summary>The operations for one finished utterance.</summary>
    public List<DictationOp> Utterance(string heard)
    {
        var ops = new List<DictationOp>();
        var typed = new StringBuilder();
        void Flush()
        {
            if (typed.Length == 0) return;
            ops.Add(new DictationOp.Type(typed.ToString()));
            typed.Clear();
        }
        int start = ops.Count;
        int chunk = 0;
        char lastBefore = _last;
        bool capBefore = _capNext;

        var words = Tokenize(heard);
        for (int i = 0; i < words.Count; i++)
        {
            var w = words[i];
            var lw = w.ToLowerInvariant();
            if (VoiceCommands)
            {
                // "literal comma" types the word itself.
                if (lw == "literal" && i + 1 < words.Count) { AddWord(typed, words[++i], ref chunk); continue; }
                if (Match(words, i, "new", "paragraph")) { Flush(); ops.Add(new DictationOp.Enter()); ops.Add(new DictationOp.Enter()); chunk += 2; AfterBreak(); i += 1; continue; }
                if (Match(words, i, "new", "line") || Match(words, i, "press", "enter")) { Flush(); ops.Add(new DictationOp.Enter()); chunk += 1; AfterBreak(); i += 1; continue; }
                if (Match(words, i, "press", "tab") || Match(words, i, "tab", "key")) { Flush(); ops.Add(new DictationOp.Tab()); i += 1; continue; }
                if (Match(words, i, "delete", "that") || Match(words, i, "scratch", "that") || Match(words, i, "undo", "that"))
                {
                    Flush();
                    // What this utterance typed so far, or else the previous utterance.
                    if (chunk > 0) { ops.RemoveRange(start, ops.Count - start); chunk = 0; _last = lastBefore; _capNext = capBefore; }
                    else if (_chunks.Count > 0)
                    {
                        var prev = _chunks.Pop();
                        ops.Add(new DictationOp.Backspace(prev.Length));
                        _last = prev.LastBefore;
                        _capNext = prev.CapBefore;
                        lastBefore = _last;
                        capBefore = _capNext;
                        start = ops.Count;
                    }
                    i += 1;
                    continue;
                }
                if (lw == "backspace") { Flush(); ops.Add(new DictationOp.Backspace(1)); if (chunk > 0) chunk--; _last = '\0'; continue; }
                if (Match(words, i, "stop", "listening") || Match(words, i, "stop", "dictation") || Match(words, i, "stop", "dictating"))
                {
                    Flush(); ops.Add(new DictationOp.Stop()); i += 1; continue;
                }
                if (Match(words, i, "open", "quote") || (lw == "quote" && !_quoteOpen)) { OpenPair(typed, "\"", ref chunk); _quoteOpen = true; i += lw == "quote" ? 0 : 1; continue; }
                if (Match(words, i, "close", "quote") || Match(words, i, "end", "quote") || (lw == "unquote") || (lw == "quote" && _quoteOpen)) { ClosePair(typed, "\"", ref chunk); _quoteOpen = false; i += lw is "quote" or "unquote" ? 0 : 1; continue; }
                if (Match(words, i, "open", "paren") || Match(words, i, "open", "bracket") || Match(words, i, "open", "parenthesis")) { OpenPair(typed, "(", ref chunk); i += 1; continue; }
                if (Match(words, i, "close", "paren") || Match(words, i, "close", "bracket") || Match(words, i, "close", "parenthesis")) { ClosePair(typed, ")", ref chunk); i += 1; continue; }
                bool matched = false;
                foreach (var p in Punctuation)
                {
                    if (!Match(words, i, p.Words)) continue;
                    if (p.Attach) Attach(typed, p.Text, ref chunk); else AddWord(typed, p.Text, ref chunk, keepCase: true);
                    if (p.EndsSentence) _capNext = true;
                    i += p.Words.Length - 1;
                    matched = true;
                    break;
                }
                if (matched) continue;
            }
            // Punctuation the recogniser already put on the word ("Hello," from Windows).
            if (w.Length == 1 && IsClosingPunct(w[0])) { Attach(typed, w, ref chunk); if (w[0] is '.' or '!' or '?') _capNext = true; continue; }
            AddWord(typed, w, ref chunk);
        }
        Flush();
        if (chunk > 0) _chunks.Push((chunk, lastBefore, capBefore));
        return ops;
    }

    /// <summary>How the live (partial) words would come out, for the dictation pill; doesn't change the state.</summary>
    public string Preview(string partial)
    {
        var copy = new DictationComposer { VoiceCommands = VoiceCommands, CapitalizeSentences = CapitalizeSentences, _last = _last, _capNext = _capNext, _noSpaceNext = _noSpaceNext, _quoteOpen = _quoteOpen };
        var sb = new StringBuilder();
        foreach (var op in copy.Utterance(partial))
        {
            sb.Append(op switch
            {
                DictationOp.Type t => t.Text,
                DictationOp.Enter => " ↵ ",
                DictationOp.Tab => " ⇥ ",
                DictationOp.Backspace => " ⌫ ",
                _ => "",
            });
        }
        return sb.ToString().Trim();
    }

    void AfterBreak() { _last = '\n'; _capNext = true; _noSpaceNext = false; }

    static bool IsClosingPunct(char c) => c is ',' or '.' or '!' or '?' or ':' or ';' or ')' or '…';

    static List<string> Tokenize(string heard)
    {
        var list = new List<string>();
        foreach (var raw in heard.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            // Split trailing punctuation off a word: "Hello," → "Hello" ","
            int end = raw.Length;
            while (end > 0 && IsClosingPunct(raw[end - 1])) end--;
            if (end > 0) list.Add(raw[..end]);
            for (int k = end; k < raw.Length; k++) list.Add(raw[k].ToString());
        }
        return list;
    }

    static bool Match(List<string> words, int i, params string[] phrase)
    {
        if (i + phrase.Length > words.Count) return false;
        for (int k = 0; k < phrase.Length; k++) if (!string.Equals(words[i + k], phrase[k], StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }

    bool NeedsSpace => _last != '\0' && _last != ' ' && _last != '\n' && _last != '\r' && !_noSpaceNext;

    void AddWord(StringBuilder sb, string word, ref int chunk, bool keepCase = false)
    {
        if (word.Length == 0) return;
        if (NeedsSpace) { sb.Append(' '); chunk++; }
        if (!keepCase && CapitalizeSentences && _capNext && char.IsLetter(word[0])) word = char.ToUpper(word[0]) + word[1..];
        // Vosk says "i" for the pronoun.
        if (!keepCase && (word == "i" || word.StartsWith("i'", StringComparison.Ordinal))) word = "I" + word[1..];
        sb.Append(word);
        chunk += word.Length;
        _last = word[^1];
        _noSpaceNext = false;
        if (char.IsLetterOrDigit(word[0])) _capNext = false;
    }

    void Attach(StringBuilder sb, string text, ref int chunk)
    {
        // Straight after the previous word (drop a space we added ourselves in this utterance).
        if (sb.Length > 0 && sb[^1] == ' ') { sb.Length--; chunk--; }
        sb.Append(text);
        chunk += text.Length;
        _last = text[^1];
        _noSpaceNext = false;
    }

    void OpenPair(StringBuilder sb, string text, ref int chunk)
    {
        if (NeedsSpace) { sb.Append(' '); chunk++; }
        sb.Append(text);
        chunk += text.Length;
        _last = text[^1];
        _noSpaceNext = true;
    }

    void ClosePair(StringBuilder sb, string text, ref int chunk) => Attach(sb, text, ref chunk);
}
