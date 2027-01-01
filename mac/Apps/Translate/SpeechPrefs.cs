namespace Arctolite.UI.Apps.AI;

/// <summary>What Arctolite AI's speech files (linked into this app) ask their app for. Which language and voice, Translate says each time itself.</summary>
static class AIApp { internal static class Prefs { public static string SpeakLanguage => ""; public static string Voice => ""; public static double SpeechSpeed { get; set; } = 1; public static double SpeechPitch => 1; } }
