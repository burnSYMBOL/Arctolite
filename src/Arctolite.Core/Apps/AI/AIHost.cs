namespace Arctolite.Core.Apps.AI;

/// <summary>
/// What the app around the engine may set before the engine is made. Everything here is off by default, and then the
/// engine behaves exactly as Arctolite for Windows does. Arctolite AI for Mac sets it: its llama.cpp is part of the app
/// (nothing to download, always on Metal), it has one more model, and that model is good enough to plan its searches.
/// </summary>
public static class AIHost
{
    static string? _runtime;
    /// <summary>A folder with llama-server and its libraries that comes with the app: used as it is, counted as installed, never repaired or replaced.</summary>
    public static string? BundledRuntime
    {
        get => _runtime;
        set
        {
            if (string.IsNullOrEmpty(value)) { _runtime = null; return; }
            var full = Path.GetFullPath(value);
            // The real folder behind a link: a running process is found by its real path.
            try { full = Directory.ResolveLinkTarget(full, returnFinalTarget: true)?.FullName ?? full; } catch (IOException) { }
            _runtime = full.TrimEnd(Path.DirectorySeparatorChar);
        }
    }

    /// <summary>Where the running servers are written down (an app's own folder can't be written to). Null: beside the runtimes.</summary>
    public static string? ServerLedger { get; set; }

    /// <summary>Models of this app only, listed first. A file whose <see cref="AIAsset.Folder"/> is a full path stays there (shared with other apps).</summary>
    public static IReadOnlyList<AIModelInfo> ExtraModels { get; set; } = Array.Empty<AIModelInfo>();
    /// <summary>The model for new settings (null: <see cref="ModelCatalog.DefaultKey"/>).</summary>
    public static string? DefaultModel { get; set; }

    /// <summary>What the model is told it runs on ("PC", "Mac").</summary>
    public static string Device { get; set; } = "PC";

    /// <summary>A sentence or two added to every system prompt (null: none).</summary>
    public static string? Instructions { get; set; }

    /// <summary>
    /// The model first decides what a message is about (the chat, an attached document, the web) and puts a follow-up into
    /// words that stand on their own ("and in Rome?"), so tools and searches get the right question. Needs a good model.
    /// </summary>
    public static bool PlansQuestions { get; set; }

    /// <summary>
    /// The chat's memory follows the context (<see cref="PromptBuilder.LongHistory"/>) instead of <see cref="AISettings.HistoryTokens"/>:
    /// whole turns, as many as fit, and the app is told when the oldest no longer do (<see cref="AIForgotten"/>).
    /// </summary>
    public static bool LongHistory { get; set; }

    /// <summary>Removes a downloaded model's file (null: deletes it). For files other apps use too. False: it's still there.</summary>
    public static Func<string, bool>? RemoveFile { get; set; }
}
