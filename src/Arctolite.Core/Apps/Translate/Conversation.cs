namespace Arctolite.Core.Apps.Translate;

/// <summary>A small Vosk speech model for one language, pinned by size and SHA-256 (downloaded from alphacephei.com).</summary>
public sealed record VoskLanguageModel(string Code, string Name, long Size, string Sha256, string License)
{
    public string Url => "https://alphacephei.com/vosk/models/" + Name + ".zip";
}

/// <summary>
/// Vosk's small models for conversation mode when Windows has no speech recognition for a language. Each was
/// downloaded and hashed in December 2026; licences as the Vosk models page lists them. English uses Arctolite AI's
/// own English model (already pinned there).
/// </summary>
public static class VoskModels
{
    public static readonly IReadOnlyList<VoskLanguageModel> All = new VoskLanguageModel[]
    {
        new("ca", "vosk-model-small-ca-0.4", 43_405_881, "99f90bfff5c2b187c705ddbc20aaa2600eddc359466f404404f1db6029fba5d4", "Apache-2.0"),
        new("zh-Hans", "vosk-model-small-cn-0.22", 43_898_754, "3af8b0e7e0f835ae9d414ce5df580237a3cfb08d586c9fbbb0f7ff29ad5b14ba", "Apache-2.0"),
        new("cs", "vosk-model-small-cs-0.4-rhasspy", 46_088_666, "287c3bbefc8ad67b4ab9636eecef3d62acc3719990777d03e226db5a7f19fbda", "MIT"),
        new("de", "vosk-model-small-de-0.15", 46_499_967, "b7e53c90b1f0a38456f4cd62b366ecd58803cd97cd42b06438e2c131713d5e43", "Apache-2.0"),
        new("es", "vosk-model-small-es-0.42", 39_817_833, "09b239888f633ef2f0b4e09736e3d9936acfd810bc65d53fad45261762c6511f", "Apache-2.0"),
        new("fa", "vosk-model-small-fa-0.42", 53_431_220, "977cb5faa538f3a835ccfd35f5f6d8284b5c450b89c700b9bd4736b66536ad46", "Apache-2.0"),
        new("fr", "vosk-model-small-fr-0.22", 42_233_323, "cabf6180e177eb9b3a9a9d43a437bd5e549f3a7d09525e5d69a3fed787be12ad", "Apache-2.0"),
        new("hi", "vosk-model-small-hi-0.22", 44_458_845, "7c50a10866889f0ac21d912c20537a055a597ed09fc1d3e5bcd798f9f0017e48", "Apache-2.0"),
        new("it", "vosk-model-small-it-0.22", 49_665_141, "9ec65e75861d1c6c2e457cccd932705340dcdf233f5b239f00733b4de0bf3267", "Apache-2.0"),
        new("ja", "vosk-model-small-ja-0.22", 49_704_573, "efa092d280153a77615e9e0c7d7283e93e600de3d19d3bec686c57ef19d52eac", "Apache-2.0"),
        new("ko", "vosk-model-small-ko-0.22", 86_914_329, "eea36124087fed26c59996a4761519458e3bd185e8ea9d9865ad8760c4a1d989", "Apache-2.0"),
        new("nl", "vosk-model-small-nl-0.22", 40_441_176, "039811c3b829de64e4f123a9f684a53784005b212a346ac0b899dc7efce2ed0a", "Apache-2.0"),
        new("pl", "vosk-model-small-pl-0.22", 52_979_372, "c4cd16498ea544f446f9e9a55cbd602b71cfe5a2b6f2b0834d81e1b6fce15f0d", "Apache-2.0"),
        new("pt", "vosk-model-small-pt-0.3", 32_453_112, "6e1ce909032e1afa7a88e68a3d628ecafff302bdf195befab308826c395e93b7", "Apache-2.0"),
        new("ru", "vosk-model-small-ru-0.22", 46_236_750, "961d5ff98a17f4aa6de69864d0aa71fa5bac682301d2b5d17a3f24c5c99a46d4", "Apache-2.0"),
        new("tr", "vosk-model-small-tr-0.3", 36_855_784, "8c8d07cec1bce31add14967c16891c84152cdf76d391e33c08278119b9ea96e5", "Apache-2.0"),
        new("uk", "vosk-model-small-uk-v3-small", 143_914_407, "ee05b6a8c796c53c61cd1c821d38e897e5bd67b4d691d8797ec8f9e5100d4247", "Apache-2.0"),
        new("vi", "vosk-model-small-vn-0.4", 33_656_337, "efe5c8494212110471a79befc48c79da679e5b1fc52a4ffb500222ff86d622e5", "Apache-2.0"),
    };

    public static VoskLanguageModel? For(string code) => All.FirstOrDefault(m => m.Code.Equals(code, StringComparison.OrdinalIgnoreCase));
}

/// <summary>How a side of the conversation listens.</summary>
public enum ListenEngine { None, Windows, Vosk, VoskNeedsDownload }

/// <summary>The user's choice in settings.</summary>
public enum ListenPreference { Automatic = 0, Windows = 1, Vosk = 2 }

/// <summary>Picks how to hear one language, and which side of the conversation spoke.</summary>
public static class ConversationLogic
{
    /// <param name="windowsHasLanguage">Windows speech recognition is installed for this language.</param>
    /// <param name="voskSupported">This PC can run Vosk (x64).</param>
    /// <param name="voskReady">Vosk and this language's model are downloaded.</param>
    /// <param name="voskOffered">There's a Vosk model for this language at all.</param>
    public static ListenEngine ChooseListener(ListenPreference pref, bool windowsHasLanguage, bool voskSupported, bool voskReady, bool voskOffered)
    {
        bool vosk = voskSupported && voskOffered;
        switch (pref)
        {
            case ListenPreference.Windows:
                return windowsHasLanguage ? ListenEngine.Windows : vosk ? (voskReady ? ListenEngine.Vosk : ListenEngine.VoskNeedsDownload) : ListenEngine.None;
            case ListenPreference.Vosk:
                return vosk ? (voskReady ? ListenEngine.Vosk : ListenEngine.VoskNeedsDownload) : windowsHasLanguage ? ListenEngine.Windows : ListenEngine.None;
            default:
                // Fully offline first: a downloaded Vosk model; then Windows (its dictation may need Online speech
                // recognition switched on); then offer the Vosk download.
                if (vosk && voskReady) return ListenEngine.Vosk;
                if (windowsHasLanguage) return ListenEngine.Windows;
                return vosk ? ListenEngine.VoskNeedsDownload : ListenEngine.None;
        }
    }

    /// <summary>How many quiet turns in a row end automatic mode (nobody's talking any more).</summary>
    public const int MaxQuietTurns = 3;

    /// <summary>
    /// Automatic turns (hands-free, face to face): after one side is heard and its translation spoken, the other side
    /// listens; when nothing is said the same side listens again, and after <see cref="MaxQuietTurns"/> quiet tries in
    /// a row it stops. Returns the side to listen for next, or -1 to stop.
    /// </summary>
    public static int NextTurn(int side, bool heard, ref int quiet)
    {
        if (heard) { quiet = 0; return side == 0 ? 1 : 0; }
        return ++quiet >= MaxQuietTurns ? -1 : side;
    }
}
