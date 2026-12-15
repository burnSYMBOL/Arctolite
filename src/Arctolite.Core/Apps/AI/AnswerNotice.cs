namespace Arctolite.Core.Apps.AI;

// NO UI here: compiled into the tests.

/// <summary>"Tell me when an answer is ready": when it took a while or I'm elsewhere (the default), every answer, or never.</summary>
public enum AnswerNoticeMode { Auto, Always, Off }

/// <summary>What to do when an answer is finished: show a Windows notification and/or play a sound.</summary>
public readonly record struct AnswerNoticeAction(bool Toast, bool Sound)
{
    public bool Any => Toast || Sound;
}

/// <summary>
/// Whether to tell the user an answer is ready (big models can take minutes). Automatic: a notification when the
/// window isn't in front (the answer took more than a moment), a sound when it is in front but the answer took
/// <see cref="LongSeconds"/> or more. Always: a notification for every answer. Nothing for an answer the user stopped,
/// or in voice chat (it's read aloud anyway).
/// </summary>
public static class AnswerNotice
{
    /// <summary>An answer this slow is worth a sound even while the window is in front.</summary>
    public const double LongSeconds = 15;
    /// <summary>In the background, answers quicker than this (a saved search, a tool) aren't announced.</summary>
    public const double BackgroundSeconds = 3;

    public static AnswerNoticeMode Parse(string? s) =>
        Enum.TryParse<AnswerNoticeMode>(s, ignoreCase: true, out var m) && Enum.IsDefined(m) ? m : AnswerNoticeMode.Auto;

    /// <param name="seconds">From asking to the end of the answer (loading the model included).</param>
    /// <param name="inFront">The window is active and not minimised.</param>
    /// <param name="sound">The user wants a sound with the notice.</param>
    /// <param name="stopped">The user stopped the answer.</param>
    /// <param name="voiceChat">The answer was spoken in voice chat.</param>
    public static AnswerNoticeAction Decide(AnswerNoticeMode mode, double seconds, bool inFront, bool sound, bool stopped = false, bool voiceChat = false)
    {
        if (mode == AnswerNoticeMode.Off || stopped || voiceChat) return default;
        if (mode == AnswerNoticeMode.Always) return new(true, sound);
        if (!inFront) return seconds >= BackgroundSeconds ? new(true, sound) : default;
        return seconds >= LongSeconds && sound ? new(false, true) : default;
    }

    /// <summary>The notification's two lines. A private chat, or a locked Arctolite AI, never shows what was asked.</summary>
    public static (string Title, string Body) Text(string question, string answer, double seconds, bool hidden)
    {
        string took = seconds >= 90 ? $"{seconds / 60:0} min" : $"{seconds:0} s";
        if (hidden) return ("Your answer is ready", $"Arctolite AI finished answering ({took}).");
        static string Cut(string s, int n)
        {
            var one = string.Join(' ', (s ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            return one.Length <= n ? one : one[..(n - 1)].TrimEnd() + "…";
        }
        var q = Cut(question, 80);
        var a = Cut(System.Text.RegularExpressions.Regex.Replace(answer ?? "", @"\s*\[\d+\]|[*_#`>|]", ""), 140); // no Markdown or citation marks
        return (q.Length > 0 ? "Answered: " + q : "Your answer is ready", a.Length > 0 ? a : $"Finished in {took}.");
    }
}
