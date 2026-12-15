using System.Globalization;
using Arctolite.Core.Speech;
using Arctolite.UI.Voices;

namespace Arctolite.UI.Apps.AI;

/// <summary>
/// The voice Arctolite AI reads with (the window and the quick-ask bar). Chosen in AI's settings
/// (<see cref="AIWindowPrefs.VoiceChosen"/>): its engine and voice. Automatic (the default, also for settings saved
/// before 3.2): the natural voice shared by every app (<see cref="VoiceLibrary.SharedFor"/>: the one last picked or
/// downloaded in AI, Bible, Translate…) for Windows' display language, else English; a Windows voice when no natural
/// voice is downloaded.
/// </summary>
internal static class AIVoice
{
    static (VoiceKind Kind, string Key) _last;
    static DateTime _at;

    /// <summary>The engine to read with (Windows, Piper or Kokoro) and its voice. Cached for a few seconds (it looks at files).</summary>
    public static (VoiceKind Kind, string Key) Effective(AIWindowPrefs p)
    {
        if (p.VoiceChosen)
        {
            if (string.Equals(p.VoiceEngine, "Kokoro", StringComparison.OrdinalIgnoreCase))
                return (VoiceKind.Kokoro, (Arctolite.Core.Speech.KokoroCatalog.Find(p.KokoroVoice) ?? Arctolite.Core.Speech.KokoroCatalog.All[0]).Key);
            return (string.Equals(p.VoiceEngine, "Piper", StringComparison.OrdinalIgnoreCase) ? VoiceKind.Piper : VoiceKind.Windows, SpeechAssets.FindVoice(p.Voice).Key);
        }
        if (DateTime.UtcNow - _at < TimeSpan.FromSeconds(3)) return _last;
        (VoiceKind Kind, string Key)? shared = null;
        try { shared = VoiceLibrary.SharedNatural(CultureInfo.CurrentUICulture.Name) ?? VoiceLibrary.SharedNatural("en"); }
        catch (Exception ex) { Arctolite.Services.Log.Warn("AI voice: " + ex.Message); }
        _last = shared ?? (VoiceKind.Windows, SpeechAssets.FindVoice(p.Voice).Key);
        _at = DateTime.UtcNow;
        return _last;
    }

    /// <summary>The voice to read with, as a voice option (for <see cref="VoicePlayer"/>-style code and labels).</summary>
    public static string Name(AIWindowPrefs p) => Effective(p) switch
    {
        (VoiceKind.Kokoro, var k) => (Arctolite.Core.Speech.KokoroCatalog.Find(k)?.Name ?? k) + " (HD)",
        (VoiceKind.Piper, var k) => SpeechAssets.FindVoice(k).Name,
        _ => "your Windows voice",
    };

    /// <summary>Forgets the cached answer (after a voice is picked, downloaded or deleted).</summary>
    public static void Forget() => _at = DateTime.MinValue;
}
