using System.Globalization;
using Arctolite.Core.Apps.AI;
using Arctolite.Core.Speech;

namespace Arctolite.UI.Apps.AI;

/// <summary>
/// A voice on this Mac. Quality: 1 the small one that comes with macOS, 2 Enhanced, 3 Premium or a downloaded natural one,
/// 4 an HD one, or Siri's when that's the Mac's own voice. <see cref="Rank"/>: the better one first among equals.
/// </summary>
internal sealed record MacVoice(string Id, string Name, string Language, int Quality, int Rank = 0)
{
    /// <summary>The voice chosen in System Settings, whichever that is (the only way to Siri's voices).</summary>
    public const string Own = "system";
    public bool Natural => Id.StartsWith(VoiceOption.KokoroPrefix, StringComparison.Ordinal) || Id.StartsWith(VoiceOption.PiperPrefix, StringComparison.Ordinal);
}
/// <summary>A language Apple's recognition knows; <see cref="Here"/>: its model is on this Mac, so it works without sending anything.</summary>
internal sealed record HeardLanguage(string Id, bool Here);
internal enum Access { NotAsked, No, Yes }
/// <summary>What was recognised so far. PartEnds: a pause; what comes next may start anew.</summary>
internal sealed record EarWords(string Text, bool Final, bool PartEnds);
/// <summary>How far the voice is: a sentence began, a word in it, it's said.</summary>
internal enum Spoken { Began, Word, Done }

/// <summary>Something about speech that didn't work, in words for the user, and where in System Settings it can be put right.</summary>
internal sealed class SpeechTrouble(string title, string message, string? page = null, bool passes = false) : Exception(message)
{
    public string Title { get; } = title;
    /// <summary>The page of System Settings that helps.</summary>
    public string? Page { get; } = page;
    /// <summary>Nothing was said, or the recogniser gave up for a moment: simply listen again.</summary>
    public bool Passes { get; } = passes;

    public const string Microphone = "x-apple.systempreferences:com.apple.preference.security?Privacy_Microphone", Recognition = "x-apple.systempreferences:com.apple.preference.security?Privacy_SpeechRecognition",
        Dictation = "x-apple.systempreferences:com.apple.Keyboard-Settings.extension?Dictation", Voices = "x-apple.systempreferences:com.apple.Accessibility-Settings.extension?SpokenContent";

    public static SpeechTrouble NoMicrophone => new("The microphone is off for Arctolite AI", "macOS asks each app once. To speak your questions, switch Arctolite AI on under Privacy & Security › Microphone. It only listens while you dictate or talk with it.", Microphone);
    public static SpeechTrouble NoRecognition => new("Speech recognition is off for Arctolite AI", "Your words are recognised on this Mac and never sent anywhere. Switch Arctolite AI on under Privacy & Security › Speech Recognition.", Recognition);
    public static SpeechTrouble NoLanguage(string language) => new($"{SpeechNames.Language(language)} isn't on this Mac yet", $"Arctolite AI only recognises speech on this Mac, and macOS hasn't downloaded {SpeechNames.Language(language)} for that. Turn on Dictation in System Settings › Keyboard and add the language there; macOS then downloads it. Or choose another language in Settings › Speech.", Dictation);

    /// <summary>Apple's error ("kAFAssistantErrorDomain 1110⇥No speech detected") as one of ours.</summary>
    public static SpeechTrouble From(string error)
    {
        var parts = error.Split('\t'); var what = parts[0]; var said = parts.Length > 1 ? parts[1] : "";
        return what switch
        {
            "kLSRErrorDomain 201" => new("Dictation is switched off", "macOS only recognises speech while Dictation is on. Switch it on in System Settings › Keyboard. With it on, your words are still recognised on this Mac only.", Dictation),
            "kLSRErrorDomain 102" or "kLSRErrorDomain 300" => new("The language isn't ready yet", "macOS is still downloading this language, or something is missing. Look under Dictation in System Settings › Keyboard, or try again in a few minutes.", Dictation),
            "kAFAssistantErrorDomain 1700" or "SFSpeechErrorDomain 4" => NoRecognition,
            _ when what.StartsWith("kAFAssistantErrorDomain", StringComparison.Ordinal) || what is "kLSRErrorDomain 301" => new("Didn't catch that", said, passes: true),
            _ => new("The speech recognition stopped", said.Length > 0 ? said : what),
        };
    }
}

/// <summary>The microphone with Apple's recognition behind it. Everything is reported on the UI thread.</summary>
internal interface IEar
{
    /// <summary>Opens the microphone (throws a <see cref="SpeechTrouble"/>). With <paramref name="cancelEcho"/>, what the Mac plays is taken out where that's possible.</summary>
    Task OpenAsync(string language, bool cancelEcho);
    bool CancelsEcho { get; }
    /// <summary>Recognises from now on, starting with the second just heard. Forgets what was being recognised.</summary>
    void Listen();
    /// <summary>That was all: the last words come as final.</summary>
    void Finish();
    /// <summary>Forgets what's being recognised (the microphone stays open).</summary>
    void Drop();
    /// <summary>Closes the microphone.</summary>
    Task CloseAsync();
    /// <summary>How loud it is (16-bit RMS) and for how many milliseconds.</summary>
    event Action<double, int>? Level;
    event Action<EarWords>? Words;
    /// <summary>The recognition ended without words, with Apple's error.</summary>
    event Action<string>? Nothing;
    /// <summary>The microphone went away.</summary>
    event Action<string>? Broken;
}

/// <summary>What macOS does for speech. The checks have their own, so nothing is heard or said there.</summary>
internal interface ISpeechSystem
{
    Access Microphone { get; }
    Access Recognition { get; }
    Task<Access> AskAsync(bool microphone);
    Task<IReadOnlyList<HeardLanguage>> LanguagesAsync();
    bool OnThisMac(string language);
    IEar Ear { get; }

    /// <summary>The voices as last read (<see cref="ReadVoicesAsync"/>: takes a moment, and finds ones downloaded since).</summary>
    IReadOnlyList<MacVoice> Voices { get; }
    Task<IReadOnlyList<MacVoice>> ReadVoicesAsync();
    /// <summary>The voice macOS uses for a language by itself ("" when none).</summary>
    string UsualVoice(string language);
    /// <summary>The language a text is written in ("en"), "" when unclear.</summary>
    string LanguageOf(string text);
    /// <summary>Says a sentence after those already waiting.</summary>
    void Say(long number, string text, string voice, double speed, double pitch);
    void Hush();
    /// <summary>Plays a recording (a voice's sample) like a sentence.</summary>
    void Play(long number, byte[] sound);
    /// <summary>What, which sentence, and for a word where it is in it.</summary>
    event Action<Spoken, long, int, int>? Told;
}

internal static class SpeechIO
{
    static ISpeechSystem? _system; static Speaker? _speaker;
    internal static ISpeechSystem System { get => _system ??= new MacSpeech(); set { _system = value; _speaker = null; } }
    /// <summary>One voice for the whole app: the window and the quick-ask bar never talk at the same time.</summary>
    internal static Speaker Speaker => _speaker ??= new Speaker(System);
    internal static bool Speaks => _speaker is not null;

    /// <summary>The language questions are spoken in: the chosen one, else the Mac's (in its usual form, "de-DE" for "de").</summary>
    internal static string Language => AIApp.Prefs.SpeakLanguage is { Length: > 0 } chosen ? chosen : SpeechNames.Mine;

    /// <summary>Asks for what listening needs (macOS shows its own windows, once). Throws a <see cref="SpeechTrouble"/> when something is missing.</summary>
    internal static async Task ReadyToListenAsync()
    {
        var s = System; var language = Language;
        if (!await Task.Run(() => s.OnThisMac(language))) throw SpeechTrouble.NoLanguage(language);
        if ((s.Recognition is Access.NotAsked ? await s.AskAsync(false) : s.Recognition) != Access.Yes) throw SpeechTrouble.NoRecognition;
        if ((s.Microphone is Access.NotAsked ? await s.AskAsync(true) : s.Microphone) != Access.Yes) throw SpeechTrouble.NoMicrophone;
    }
}

internal static class SpeechNames
{
    /// <summary>"German (Germany)".</summary>
    public static string Language(string id) { try { return CultureInfo.GetCultureInfo(id).EnglishName; } catch (CultureNotFoundException) { return id; } }
    /// <summary>"German" for "de".</summary>
    public static string Tongue(string code) => Language(code == "no" ? "nb" : code);
    /// <summary>This Mac's own language with a region.</summary>
    public static string Mine { get { var c = CultureInfo.CurrentUICulture; if (c.Name.Length == 0) return "en-US"; try { return c.IsNeutralCulture ? CultureInfo.CreateSpecificCulture(c.Name).Name : c.Name; } catch (CultureNotFoundException) { return "en-US"; } } }
    public static string Quality(int q) => q switch { 3 => "Premium", 2 => "Enhanced", _ => "" };
    public static string Quality(MacVoice v) => v.Id == MacVoice.Own ? "" : v.Id.StartsWith(VoiceOption.KokoroPrefix, StringComparison.Ordinal) ? "HD" : v.Natural ? "Natural" : Quality(v.Quality);
}

/// <summary>Chooses the voice that reads a text.</summary>
internal static class VoicePick
{
    static string Base(string language) => language.Split('-', '_')[0].ToLowerInvariant();
    /// <summary>The old robot voices and the ones made for speed: understandable, but never by themselves.</summary>
    static bool Plain(MacVoice v) => v.Id.Contains(".eloquence.", StringComparison.Ordinal) || v.Id.Contains("speech.synthesis.voice", StringComparison.Ordinal);

    /// <summary>
    /// The chosen voice for texts in its language, else the best one for the text's language: Premium before Enhanced before
    /// the small ones, in the Mac's region if there is one, and macOS' own choice among equals. Null: macOS decides.
    /// </summary>
    public static MacVoice? For(string language, string chosen, string mine, IReadOnlyList<MacVoice> all, Func<string, string> usual)
    {
        var mineBase = Base(mine); var want = language.Length == 0 ? mineBase : Base(language);
        if (all.FirstOrDefault(v => v.Id == chosen) is { } c && Base(c.Language) == want) return c;
        var region = want == mineBase ? mine : ""; var own = usual(region.Length > 0 ? region : want);
        return all.Where(v => Base(v.Language) == want).OrderByDescending(v => v.Quality).ThenBy(Plain).ThenByDescending(v => region.Length > 0 && v.Language.Equals(region, StringComparison.OrdinalIgnoreCase)).ThenByDescending(v => v.Id == own).ThenBy(v => v.Rank).ThenBy(v => v.Name, StringComparer.Ordinal).FirstOrDefault();
    }
}

/// <summary>
/// The words of one question. Apple's recognition gives the whole text again each time, but after a pause it may start
/// over with only what came since: what was said before is kept.
/// </summary>
internal sealed class HeardText
{
    string _kept = "", _part = ""; bool _ended;
    public string Text => _kept.Length == 0 ? _part : _part.Length == 0 ? _kept : _kept + " " + _part;

    static string[] Words(string s) => VoiceCommands.Normalize(s).Split(' ', StringSplitOptions.RemoveEmptyEntries);
    static bool StartsAlike(string[] a, string[] b) { int n = Math.Min(3, Math.Min(a.Length, b.Length)), same = 0; for (int i = 0; i < n; i++) if (a[i] == b[i]) same++; return same >= (n + 1) / 2; } // a word may still be corrected

    public string Feed(string text, bool partEnds)
    {
        text = text.Trim(); if (text.Length == 0) { _ended |= partEnds; return Text; }
        var now = Words(text); var before = Words(_part);
        if (_kept.Length > 0 && now.Length > before.Length && now.Length >= Words(_kept).Length && StartsAlike(now, Words(_kept))) _kept = ""; // all of it at once after all
        else if (before.Length > 0 && !StartsAlike(now, before) && (_ended || before.Length >= 4 && now.Length * 2 <= before.Length)) _kept = Text;
        _part = text; _ended = partEnds; return Text;
    }
}

/// <summary>The Mac hearing itself: whether recognised words are the answer being read, or somebody talking over it.</summary>
internal static class Echo
{
    public static bool SomeoneElse(string heard, string saying)
    {
        var words = VoiceCommands.Normalize(heard).Split(' ', StringSplitOptions.RemoveEmptyEntries); if (words.Length == 0) return false;
        var said = VoiceCommands.Normalize(saying).Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        if (said.Count == 0) return words.Any(w => w.Length > 1);
        int other = words.Count(w => w.Length > 1 && !said.Contains(w) && !said.Any(s => w.Length >= 4 && s.Length >= 4 && s[..4] == w[..4]));
        return other >= 2 && other * 2 >= words.Length || other == 1 && words.Length <= 2;
    }
}
