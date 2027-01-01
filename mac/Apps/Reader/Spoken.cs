using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace Arctolite.UI.Apps.Reader;

/// <summary>A book view whose words can be read aloud. Offsets count the characters of the passage it gave last.</summary>
public interface ISpoken
{
    /// <summary>The page's (or chapter's) text and where to begin: at what's selected, or the top of the page.</summary>
    Task<(string Text, int From)?> SpokenHere();
    /// <summary>Turns to the next page or chapter that has words, and gives them (null: the book is over).</summary>
    Task<(string Text, int From)?> SpokenNext();
    /// <summary>These words are being said now: marked, and on screen. A length of 0 takes the mark away.</summary>
    void SpokenAt(int offset, int length);
}

/// <summary>What reads aloud: the Mac's voices, or a stand-in in the off-screen checks.</summary>
interface ISpeaker { void Say(string text, string voice, double rate); bool Speaking { get; } void Stop(); }

public sealed record ReaderVoice(string Id, string Name, string Language, int Quality) { public string Kind => Quality switch { 3 => "Premium", 2 => "Enhanced", _ => "Standard" }; }

/// <summary>macOS' own voices (AVSpeechSynthesizer). Everything is spoken on this Mac; no text leaves it.</summary>
static partial class MacVoice
{
    static nint _speaker; static byte Yes(nint v) => (byte)v;
    public sealed class Speaker : ISpeaker
    {
        public void Say(string text, string voice, double rate)
        {
            if (Mac.Quiet) return; Mac.Pool(() =>
            {
                Mac.Load("AVFAudio"); Mac.Load("AVFoundation"); if (_speaker == 0) _speaker = Mac.Send(Mac.Send(Mac.C("AVSpeechSynthesizer"), Mac.S("alloc")), Mac.S("init"));
                var u = Mac.Send(Mac.C("AVSpeechUtterance"), Mac.S("speechUtteranceWithString:"), Mac.Str(text)); if (voice.Length > 0 && Mac.Send(Mac.C("AVSpeechSynthesisVoice"), Mac.S("voiceWithIdentifier:"), Mac.Str(voice)) is var v && v != 0) Mac.Send(u, Mac.S("setVoice:"), v);
                // (0.5 is macOS' ordinary speed; it gets quicker much faster above that.)
                Mac.SendF(u, Mac.S("setRate:"), (float)(rate <= 1 ? 0.5 * Math.Clamp(rate, 0.5, 1) : 0.5 + (Math.Min(rate, 2) - 1) * 0.13)); Mac.Send(_speaker, Mac.S("speakUtterance:"), u); return 0;
            });
        }
        public bool Speaking => _speaker != 0 && Yes(Mac.Send(_speaker, Mac.S("isSpeaking"))) != 0;
        public void Stop() { if (_speaker != 0) Mac.Send(_speaker, Mac.S("stopSpeakingAtBoundary:"), 0); }
    }
    /// <summary>The voices on this Mac, without the ones made for fun.</summary>
    public static List<ReaderVoice> All() => Mac.Pool(() =>
    {
        Mac.Load("AVFAudio"); Mac.Load("AVFoundation"); var traits = Mac.S("voiceTraits");
        return Mac.Each(Mac.Send(Mac.C("AVSpeechSynthesisVoice"), Mac.S("speechVoices"))).Where(v => Yes(Mac.Send(v, Mac.S("respondsToSelector:"), traits)) == 0 || (Mac.Send(v, traits) & 1) == 0)
            .Select(v => new ReaderVoice(Mac.Text(Mac.Send(v, Mac.S("identifier"))), Mac.Text(Mac.Send(v, Mac.S("name"))), Mac.Text(Mac.Send(v, Mac.S("language"))), (int)Mac.Send(v, Mac.S("quality")))).Where(v => !v.Id.Contains("eloquence")).OrderByDescending(v => v.Quality).ThenBy(v => v.Name, StringComparer.CurrentCulture).ToList();
    });
    /// <summary>What language a text is in ("en"), worked out on this Mac; "" when it can't tell.</summary>
    public static string LanguageOf(string text) => Mac.Pool(() => { Mac.Load("NaturalLanguage"); var c = Mac.C("NLLanguageRecognizer"); return c == 0 ? "" : Mac.Text(Mac.Send(c, Mac.S("dominantLanguageForString:"), Mac.Str(text.Length > 3000 ? text[..3000] : text))); });
}

/// <summary>macOS' own dictionaries (those switched on in the Dictionary app).</summary>
public static partial class Dictionary
{
    const string CS = "/System/Library/Frameworks/CoreServices.framework/CoreServices", CF = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    [StructLayout(LayoutKind.Sequential)] struct Range { public nint At, Length; }
    [LibraryImport(CS)] private static partial nint DCSCopyTextDefinition(nint dictionary, nint text, Range range);
    [LibraryImport(CS)] private static partial Range DCSGetTermRangeInString(nint dictionary, nint text, nint at);
    [LibraryImport(CF)] private static partial void CFRelease(nint o);
    /// <summary>The word (or the term it belongs to) and what it means; null when it isn't in any dictionary.</summary>
    public static (string Term, string Meaning)? Look(string text)
    {
        text = text.Trim().Trim('.', ',', ';', ':', '!', '?', '“', '”', '"', '(', ')', '’', '‘'); if (text.Length is 0 or > 120) return null;
        return Mac.Pool<(string, string)?>(() =>
        {
            var s = Mac.Str(text); var r = DCSGetTermRangeInString(0, s, 0); if (r.At < 0 || r.Length <= 0 || r.At + r.Length > text.Length) r = new Range { At = 0, Length = text.Length }; var d = DCSCopyTextDefinition(0, s, r); if (d == 0) return null; var words = Mac.Text(d); CFRelease(d); return (text.Substring((int)r.At, (int)r.Length), Tidy(words));
        });
    }
    /// <summary>The dictionary gives one long line: a new line before each numbered or lettered meaning, part of speech and section.</summary>
    static string Tidy(string s) => Regex.Replace(Regex.Replace(s.Trim(), @"\s+(?=(PHRASES|PHRASAL VERBS|DERIVATIVES|ORIGIN|USAGE|SYNONYMS?|ANTONYMS)\b)", "\n\n"), @"\s+(?=(?:[2-9]|1\d) (?:\[|\(|[a-z])|▸|• |[B-H]\. [a-z])", "\n");
}

/// <summary>
/// Reading aloud, a sentence at a time, so the page can follow along. A small timer asks whether the sentence is
/// finished; it runs only while something is being read.
/// </summary>
sealed class ReadAloud
{
    internal static ISpeaker Engine { get; set; } = new MacVoice.Speaker(); static ReadAloud? _now; static List<ReaderVoice>? _voices;
    public static List<ReaderVoice> Voices { get => _voices ??= MacVoice.All(); internal set => _voices = value; }
    public static void ForgetVoices() { if (Engine is MacVoice.Speaker) _voices = null; }
    static string Key(string language) => language.Split('-', '_')[0].ToLowerInvariant();
    /// <summary>The voice for a language: the chosen one when it speaks it, else the best this Mac has. Null: none does.</summary>
    public static ReaderVoice? For(string language, string chosen)
    {
        var all = Voices; var k = Key(language); if (all.FirstOrDefault(v => v.Id == chosen) is { } c && (k.Length == 0 || Key(c.Language) == k)) return c; var here = System.Globalization.CultureInfo.CurrentCulture.Name;
        return all.Where(v => k.Length == 0 || Key(v.Language) == k).OrderByDescending(v => v.Quality).ThenByDescending(v => v.Language.Equals(here, StringComparison.OrdinalIgnoreCase)).ThenByDescending(v => v.Name is "Samantha" or "Daniel").FirstOrDefault();
    }

    readonly ISpoken _book; readonly ReaderSettings _s; readonly Action _changed; readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    List<(int At, int Length)> _parts = []; string _text = "", _voice = ""; int _i; bool _heard, _turning; long _said;
    public bool On { get; private set; } public bool Paused { get; private set; } public string? Problem { get; private set; } internal bool Ticking => _timer.IsEnabled; internal string Saying => _i < _parts.Count ? _text.Substring(_parts[_i].At, _parts[_i].Length) : "";
    public ReadAloud(ISpoken book, ReaderSettings s, Action changed) { _book = book; _s = s; _changed = changed; _timer.Tick += (_, _) => Tick(); }

    public async Task Start()
    {
        _now?.Stop(); Problem = null; if (await _book.SpokenHere() is not { } p) { Problem = "This page has no words to read."; return; }
        if (string.IsNullOrWhiteSpace(p.Text[Math.Min(p.From, p.Text.Length)..])) { if (await _book.SpokenNext() is not { } n) { Problem = "There are no words to read from here on."; return; } p = n; }
        if (Pick(p.Text) is not { } v) { Problem = "This Mac has no voice for the language of this book. You can add one in System Settings › Accessibility › Spoken Content."; return; }
        _now = this; On = true; Paused = false; _voice = v.Id; Take(p); Say(); _changed();
    }
    ReaderVoice? Pick(string text) => For(MacVoice.LanguageOf(text), _s.Voice) ?? For("", _s.Voice);
    void Take((string Text, int From) p) { _text = p.Text; _parts = Sentences(p.Text, p.From); _i = 0; }

    /// <summary>Sentences from a place on, as places in the text; a very long one is cut at a pause.</summary>
    internal static List<(int At, int Length)> Sentences(string text, int from)
    {
        var list = new List<(int, int)>(); int a = Math.Clamp(from, 0, text.Length);
        while (a < text.Length)
        {
            while (a < text.Length && char.IsWhiteSpace(text[a])) a++; if (a >= text.Length) break; int b = a, pause = -1;
            for (; b < text.Length; b++)
            {
                char c = text[b]; if (c is ',' or ';' or ':' or '—' && b - a > 120) pause = b + 1; if (b - a >= 420) { b = pause > 0 ? pause : text.LastIndexOf(' ', b, b - a) is var sp && sp > a ? sp : b; break; }
                if (c == '\n' && b + 1 < text.Length && text[b + 1] is '\n' or '\r') break;
                if (c is '.' or '!' or '?' or '…' or '。' or '！' or '？') { int e = b + 1; while (e < text.Length && text[e] is '"' or '\'' or '”' or '’' or ')' or '»' or '.' or '!' or '?') e++; if (e >= text.Length || char.IsWhiteSpace(text[e]) && !Abbreviation(text, a, b) || c is '。' or '！' or '？') { b = e; break; } }
            }
            b = Math.Min(b, text.Length); int end = b; while (end > a && char.IsWhiteSpace(text[end - 1])) end--; if (end > a && text.AsSpan(a, end - a).ContainsAnyInRange('0', '\uFFFD')) list.Add((a, end - a)); a = Math.Max(b, a + 1);
        }
        return list;
    }
    static bool Abbreviation(string t, int from, int dot) { int s = dot; while (s > from && char.IsLetter(t[s - 1])) s--; var w = t[s..dot]; return w.Length == 1 && char.IsUpper(w[0]) || w is "Mr" or "Mrs" or "Ms" or "Dr" or "St" or "Prof" or "vs" or "etc" or "No"; }

    async void Say()
    {
        if (!On) return;
        if (_i >= _parts.Count)
        {
            _turning = true; _timer.Stop(); (string, int)? next; try { next = await _book.SpokenNext(); } finally { _turning = false; } if (!On) return; if (next is not { } n) { Stop(); return; } Take(n); if (_parts.Count == 0) { Say(); return; } if (Paused) return;
        }
        var (at, length) = _parts[_i]; _heard = false; _said = Environment.TickCount64; _book.SpokenAt(at, length); Engine.Say(_text.Substring(at, length).Replace('\n', ' ').Replace("\u00AD", ""), _voice, _s.VoiceRate); _timer.Start();
    }
    void Tick() { if (!On || Paused || _turning) { _timer.Stop(); return; } if (Engine.Speaking) { _heard = true; return; } if (!_heard && Environment.TickCount64 - _said < 1500) return; _i++; Say(); }
    /// <summary>Pauses, or goes on from the start of the sentence it was at.</summary>
    public void Toggle() { if (!On) return; Paused = !Paused; if (Paused) { _timer.Stop(); Engine.Stop(); } else Say(); _changed(); }
    /// <summary>A sentence on or back.</summary>
    public void Skip(int by) { if (!On || _turning) return; Engine.Stop(); _i = Math.Clamp(_i + by, 0, _parts.Count); Paused = false; Say(); _changed(); }
    /// <summary>The voice or speed changed: the sentence again.</summary>
    public void Again() { if (!On) return; if (Pick(_text) is { } v) _voice = v.Id; if (Paused || _turning) return; Engine.Stop(); Say(); }
    public void Stop() { if (!On) return; On = false; Paused = false; _timer.Stop(); Engine.Stop(); if (_now == this) _now = null; _book.SpokenAt(0, 0); _changed(); }
}
