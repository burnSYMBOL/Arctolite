using Arctolite.Core.Speech;

namespace Arctolite.Core.Apps.Center;

/// <summary>What the AI island is doing: its glow follows this.</summary>
public enum IslandState { Idle, Listening, Thinking, Answering, Done }

/// <summary>The AI island's settings (in Arctolite Center's settings file).</summary>
public sealed class IslandSettings
{
    /// <summary>Stay open when you click or tap somewhere else (Esc or × still closes it).</summary>
    public bool StayOpen { get; set; }
    /// <summary>Start listening as soon as it opens from a tile, an edge or a gesture (not from the keyboard shortcut).</summary>
    public bool ListenOnOpen { get; set; } = true;
    /// <summary>3.7's one-time switch: listening when it opens became the default, so it's turned on once. A later choice sticks.</summary>
    public bool ListenOnOpenMigrated { get; set; }
    /// <summary>Speaking uses Windows' speech recognition instead of downloading the offline one (chosen on the island's card).</summary>
    public bool UseWindowsSpeech { get; set; }
    /// <summary>Read each answer aloud as it arrives, with the voice shared by every app (the speaker button on the card).</summary>
    public bool ReadAloud { get; set; } = true;
    /// <summary>
    /// 3.9: the voice the island reads with, when picked for it ("kokoro:af_heart", "piper:en_US-joe-medium",
    /// "windows:" or "windows:&lt;id&gt;"). Null: automatic — Heart (HD) when it's on this PC (<see cref="IslandVoice"/>).
    /// </summary>
    public string? Voice { get; set; }
    /// <summary>3.9: the island's one-time "read with Heart?" question was answered with Not now (it isn't asked again).</summary>
    public bool HeartOffered { get; set; }
    /// <summary>
    /// 3.13: questions asked in the island may search the web and use online tools (the globe on the card). Off by
    /// default — and off for everyone upgrading, since older settings files don't have it — so answers are fast and
    /// come from this PC (the model, offline tools and offline packs).
    /// </summary>
    public bool WebSearch { get; set; }
    public bool HotkeyEnabled { get; set; } = true;
    /// <summary>RegisterHotKey modifiers (1 Alt, 2 Ctrl, 4 Shift, 8 Win) and virtual key: Ctrl+Alt+I.</summary>
    public int HotkeyModifiers { get; set; } = IslandLogic.DefaultModifiers;
    public int HotkeyKey { get; set; } = IslandLogic.DefaultKey;
}

/// <summary>How the island gets ready to listen when you tap its microphone (or it opens listening).</summary>
public enum IslandSpeechPlan
{
    /// <summary>The microphone is off in Settings: say so on the card.</summary>
    MicrophoneOff,
    /// <summary>Offline speech recognition is ready: listen now.</summary>
    Offline,
    /// <summary>Windows' speech recognition (no offline engine on this PC, or chosen instead of the download).</summary>
    Windows,
    /// <summary>The offline engine needs its one-time download: start it on the card (you tapped the microphone).</summary>
    Download,
    /// <summary>The offline engine needs its download but nobody asked yet (it opened listening): offer it on the card.</summary>
    Offer,
}

/// <summary>Arctolite Center's own settings beyond its tiles (center-extras.json).</summary>
public sealed class CenterExtras
{
    public IslandSettings Island { get; set; } = new();
    public ShareSettings Share { get; set; } = new();
}

/// <summary>The glow around the island: whether it moves, how bright it is, and how fast it turns.</summary>
public readonly record struct IslandGlow(bool Moving, double Opacity, double DegreesPerSecond);

/// <summary>Sizes, placement, glow and the shortcut of the AI island (pure).</summary>
public static class IslandLogic
{
    public const int DefaultModifiers = 3; // Ctrl+Alt
    public const int DefaultKey = 0x49;    // I

    /// <summary>
    /// Arctolite's other global shortcuts (modifiers, key) as shipped: the launcher (Ctrl+Alt+Space), window switcher
    /// (Ctrl+Alt+W), Arctolite Center (Ctrl+Alt+C), Arctolite AI's quick-ask (Ctrl+Alt+A) and clipboard (Ctrl+Alt+V),
    /// Edges' Orbit (Ctrl+Alt+O) and screen recording (Ctrl+Alt+R). The island's default must not be one of them.
    /// </summary>
    public static readonly IReadOnlyList<(int Modifiers, int Key)> OtherShortcuts = new[]
    {
        (3, 0x20), (3, 0x57), (3, 0x43), (3, 0x41), (3, 0x56), (3, 0x4F), (3, 0x52),
    };

    /// <summary>Whether an answer should be read aloud: the setting is on and AI features are allowed.</summary>
    public static bool ShouldReadAloud(IslandSettings s, bool aiEnabled) => s.ReadAloud && aiEnabled;

    /// <summary>
    /// What's new in a streaming answer for the reader: the text after the <paramref name="fed"/> characters already
    /// given to it. <c>Restart</c>: the answer no longer starts with what was read (it was replaced), so the reading
    /// should start over with the whole text (only when nothing has been fed yet is that the same as appending).
    /// </summary>
    public static (string Add, bool Restart) ReadAloudDelta(string fedText, string answer)
    {
        if (answer.StartsWith(fedText, StringComparison.Ordinal)) return (answer[fedText.Length..], false);
        return (answer, true);
    }

    /// <summary>The pill: closed (just the glow and a spark) and open (the question row).</summary>
    public const double PillClosedWidth = 150, PillClosedHeight = 36, PillOpenWidth = 420, PillOpenHeight = 52;
    /// <summary>The answer card under the pill, at most this big (it scrolls inside).</summary>
    public const double CardMaxWidth = 420, CardMaxHeight = 360;
    /// <summary>Room around the pill and card for the glow and the shadow.</summary>
    public const double GlowRoom = 24;
    public const double WindowWidth = CardMaxWidth + 2 * GlowRoom;
    public const double WindowHeight = PillOpenHeight + 10 + CardMaxHeight + 2 * GlowRoom;

    /// <summary>The window's top-left (DIPs) so the pill sits at the top centre of the work area, just under its edge.</summary>
    public static (double Left, double Top) Place(double areaLeft, double areaTop, double areaWidth, double gap = 6) =>
        (Math.Round(areaLeft + (areaWidth - WindowWidth) / 2), Math.Round(areaTop + gap - GlowRoom + 8));

    /// <summary>
    /// The glow for a state. <paramref name="animate"/> false (animations off or reduced motion): it doesn't turn,
    /// just shows still while busy. <paramref name="level"/> (0–1, the microphone's loudness) brightens it while listening.
    /// </summary>
    public static IslandGlow Glow(IslandState state, bool animate, double level = 0)
    {
        level = Math.Clamp(double.IsFinite(level) ? level : 0, 0, 1);
        var g = state switch
        {
            IslandState.Listening => new IslandGlow(true, 0.75 + 0.25 * level, 90 + 160 * level),
            IslandState.Thinking => new IslandGlow(true, 0.9, 140),
            IslandState.Answering => new IslandGlow(true, 0.7, 70),
            IslandState.Done => new IslandGlow(false, 0.35, 0),
            _ => new IslandGlow(false, 0.45, 0),
        };
        return animate ? g : g with { Moving = false, DegreesPerSecond = 0 };
    }

    /// <summary>The glow's angle after <paramref name="dt"/> seconds (kept within 0–360).</summary>
    public static double Turn(double angle, IslandGlow glow, double dt)
    {
        if (!glow.Moving || !double.IsFinite(dt) || dt <= 0) return angle;
        var a = (angle + glow.DegreesPerSecond * Math.Min(dt, 0.25)) % 360;
        return a < 0 ? a + 360 : a;
    }

    /// <summary>A gentle breathing scale for the glow (1 ± 3 %), from the time in seconds.</summary>
    public static double Breathe(double seconds, IslandGlow glow) =>
        glow.Moving ? 1 + 0.03 * Math.Sin(seconds * 2 * Math.PI / 2.4) : 1;

    /// <summary>The Siri-like colours the glow cycles through (ARGB, opaque): pink, violet, blue, cyan, orange.</summary>
    public static readonly IReadOnlyList<uint> GlowColors = new uint[] { 0xFFFF2D95, 0xFFA050FF, 0xFF3C8CFF, 0xFF3CE0FF, 0xFFFF9A3C };

    /// <summary>The card's height for its content: at least a line, at most <see cref="CardMaxHeight"/>.</summary>
    public static double CardHeight(double content) => Math.Clamp(double.IsFinite(content) ? content : 0, 48, CardMaxHeight);

    /// <summary>Whether a click elsewhere should close the island now.</summary>
    public static bool CloseOnClickAway(IslandSettings s, bool busy) => !s.StayOpen && !busy;

    /// <summary>Turns listening-when-it-opens on once for settings saved before 3.7; true when it changed something.</summary>
    public static bool Migrate(IslandSettings s)
    {
        if (s.ListenOnOpenMigrated) return false;
        s.ListenOnOpenMigrated = true;
        s.ListenOnOpen = true;
        return true;
    }

    /// <summary>
    /// What the microphone button does. The island never hands speaking over to Arctolite AI: it listens, prepares
    /// the offline engine on its own card, or uses Windows' speech recognition.
    /// </summary>
    /// <param name="offlineSupported">Vosk exists for this PC (x64).</param>
    /// <param name="offlineReady">Its runtime and model are downloaded.</param>
    /// <param name="tapped">You tapped the microphone (false: it opened listening by itself).</param>
    public static IslandSpeechPlan SpeechPlan(bool micEnabled, bool offlineSupported, bool offlineReady, bool preferWindows, bool tapped)
    {
        if (!micEnabled) return IslandSpeechPlan.MicrophoneOff;
        if (!offlineSupported || preferWindows) return IslandSpeechPlan.Windows;
        if (offlineReady) return IslandSpeechPlan.Offline;
        return tapped ? IslandSpeechPlan.Download : IslandSpeechPlan.Offer;
    }

    /// <summary>
    /// Whether tapping New (a fresh chat) should start listening right away: the auto-listen setting is on, AI features and
    /// the microphone are allowed, and it isn't already listening or downloading speech recognition (which carry on).
    /// When speech recognition isn't downloaded, listening shows the card's download offer as usual.
    /// </summary>
    public static bool ListenAfterNew(IslandSettings s, bool aiEnabled, bool micEnabled, bool listening, bool speechDownloading) =>
        s.ListenOnOpen && aiEnabled && micEnabled && !listening && !speechDownloading;

    /// <summary>The globe's tooltip and the line shown when it's switched.</summary>
    public static string WebSearchText(bool on) => on ? "Searching the web is on (tap to turn off)" : "Search the web";
    public static string WebSearchFlash(bool on) => on ? "Questions can search the web" : "Answers come from this PC (no web search)";

    /// <summary>"Downloading speech recognition… 42 %" for the card.</summary>
    public static string DownloadStatus(long done, long total)
    {
        if (total <= 0) return "Downloading speech recognition…";
        var pct = (int)Math.Clamp(done * 100 / total, 0, 100);
        return $"Downloading speech recognition… {pct}%";
    }

    /// <summary>"52 MB" for the offer.</summary>
    public static string SizeText(long bytes) => $"{Math.Max(1, (bytes + 500_000) / 1_000_000)} MB";
}

/// <summary>Which voice the AI island reads an answer with (see <see cref="IslandVoice.Plan"/>).</summary>
public enum IslandVoicePlan
{
    /// <summary>The voice picked for the island (<see cref="IslandSettings.Voice"/>).</summary>
    IslandChoice,
    /// <summary>The voice picked in Arctolite AI's settings (the island shares it).</summary>
    AIChoice,
    /// <summary>Kokoro's Heart (HD): the island's default and recommended voice, downloaded.</summary>
    Heart,
    /// <summary>Heart isn't downloaded: ask first (Heart recommended, with Joe and Windows' voice as the alternatives).</summary>
    OfferHeart,
    /// <summary>The voice shared by every app (a natural voice if one is downloaded, else Windows'), as before 3.9.</summary>
    Shared,
}

/// <summary>The AI island's text-to-speech voice: Heart (HD) by default and recommended; explicit choices are kept (pure).</summary>
public static class IslandVoice
{
    public const string HeartKey = "af_heart";
    public static string HeartId => VoiceOption.KokoroId(HeartKey);
    /// <summary>Piper's Joe (the natural voice recommended for English before 3.9): the alternative offered with Heart.</summary>
    public const string JoeKey = "en_US-joe-medium";

    /// <summary>
    /// The island's own choice first, then Arctolite AI's explicit one. Otherwise, for English: Heart when the HD voices
    /// are on this PC; else, where they can run, ask once with Heart first. Anything else (another language, a PC the HD
    /// voices don't run on, or "Not now"): the voice shared by every app.
    /// </summary>
    /// <param name="heartDownloading">Heart's download is under way (this answer is read with the shared voice meanwhile, without asking again).</param>
    public static IslandVoicePlan Plan(IslandSettings s, bool aiVoiceChosen, string language, bool kokoroReady, bool kokoroSupported, bool heartDownloading = false)
    {
        if (Parse(s.Voice) is not null) return IslandVoicePlan.IslandChoice;
        if (aiVoiceChosen) return IslandVoicePlan.AIChoice;
        var lang = VoiceCatalog.Split(language ?? "").Language;
        if (lang.Length > 0 && lang != "en") return IslandVoicePlan.Shared; // Heart reads English only
        if (kokoroReady) return IslandVoicePlan.Heart;
        if (kokoroSupported && !s.HeartOffered && !heartDownloading) return IslandVoicePlan.OfferHeart;
        return IslandVoicePlan.Shared;
    }

    /// <summary>A saved island voice: its engine and key (Windows: the voice's id, or "" for Windows' default). Null when unset or unknown.</summary>
    public static (VoiceKind Kind, string Key)? Parse(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        if (KokoroCatalog.FromId(id) is { } k) return (VoiceKind.Kokoro, k.Key);
        if (id.StartsWith(VoiceOption.PiperPrefix, StringComparison.Ordinal) && VoiceCatalog.Find(id[VoiceOption.PiperPrefix.Length..]) is { } v)
            return (VoiceKind.Piper, v.Key);
        if (id.StartsWith(VoiceOption.WindowsPrefix, StringComparison.Ordinal)) return (VoiceKind.Windows, id[VoiceOption.WindowsPrefix.Length..]);
        return null;
    }

    /// <summary>Marked "Recommended" in the island's voice choices: Heart.</summary>
    public static bool IsRecommended(string? id) => id == HeartId;
}
