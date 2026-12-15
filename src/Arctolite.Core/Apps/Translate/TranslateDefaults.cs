namespace Arctolite.Core.Apps.Translate;

/// <summary>
/// Translate's starting languages: Detect language → English (3.15). Before 3.15 the target was "es" when Windows'
/// language is English, else "en"; that first choice was saved like a picked one, so <see cref="MoveToEnglish"/> tells
/// an untouched 3.14 default (Spanish, never picked) from a real choice.
/// </summary>
public static class TranslateDefaults
{
    /// <summary>The "Detect language" source choice (same as TranslateApp.Detect).</summary>
    public const string Detect = "auto";
    /// <summary>The default target language.</summary>
    public const string Target = "en";

    /// <summary>The target to start with when none is saved: English.</summary>
    public static string NewTarget() => Target;

    /// <summary>
    /// True when a pre-3.15 settings file still has the old automatic target, so it should become English: the target
    /// is Spanish, Windows is in English (the only case where the old default wasn't already English), Spanish was
    /// never picked (pickers record every choice in <paramref name="recent"/>), and the source isn't English (that
    /// would leave nothing to translate).
    /// </summary>
    public static bool MoveToEnglish(string? from, string? to, IEnumerable<string>? recent, string home) =>
        to == "es" && home == "en" && from != Target && !(recent ?? Array.Empty<string>()).Contains("es");
}
