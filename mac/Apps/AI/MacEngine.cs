using System.Runtime.InteropServices;
using Arctolite.Core.Apps.AI;
using Arctolite.Services;

namespace Arctolite.UI.Apps.AI;

/// <summary>
/// The engine on the Mac: llama.cpp comes with the app (Contents/Resources/llama) and always runs on Metal, and Gemma 4
/// E4B is the model, in the folder it shares with DiskBloom and Leafwright. Nothing is downloaded without a click.
/// </summary>
internal static class MacEngine
{
    public const string ModelKey = "gemma4-e4b";
    const string Google = "https://huggingface.co/google/gemma-4-E4B-it-qat-q4_0-gguf/resolve/4b4a2c1d584be7264f87aac328a1bc739ce81b6c/";

    /// <summary>The checks make their own engine here, so nothing is loaded or downloaded.</summary>
    internal static Func<string, AISettings, IAIEngine>? Create { get; set; }

    /// <summary>The folder with the model that the user's other apps use too.</summary>
    internal static string SharedModels { get; } = Environment.GetEnvironmentVariable("ARCTOLITE_MODELS") is { Length: > 0 } m ? m
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DiskBloom", "models");
    internal static bool IsShared(string path) => Path.GetFullPath(path).StartsWith(Path.GetFullPath(SharedModels) + "/", StringComparison.Ordinal);
    internal static bool IsShared(AIModelInfo m) => m.File.Folder == SharedModels;

    static bool _ready;
    /// <summary>Tells the engine how things are on a Mac. Once, before anything else of it is used.</summary>
    public static void Prepare()
    {
        if (_ready) return; _ready = true;
        foreach (var (c, name) in new[] { ('\uE718', "pin"), ('\uE771', "paintbrush"), ('\uE838', "folder"), ('\uE968', "network"), ('\uEC4A', "gauge.with.dots.needle.67percent"), ('\uECA5', "square.grid.2x2") }) Symbols.Map.TryAdd(c, name);
        AIHost.BundledRuntime = Runtime();
        AIHost.ServerLedger = Path.Combine(AppHost.DataDir(AIApp.Info), "servers.txt");
        AIHost.Device = "Mac";
        AIHost.Instructions = "Write maths as plain text (x², √2, 3 × 4), never as LaTeX.";
        AIHost.PlansQuestions = true;
        AIHost.LongHistory = true;
        AIHost.DefaultModel = ModelKey;
        AIHost.RemoveFile = path => { if (IsShared(path)) return Mac.Trash(path); File.Delete(path); return true; };
        AIHost.ExtraModels =
        [
            new AIModelInfo(ModelKey, "Gemma 4 E4B", "The best all-rounder here: quick on Apple Silicon, writes well, handles long documents and code, and can think first.",
                new AIAsset("gemma-4-E4B_q4_0-it.gguf", Google + "gemma-4-E4B_q4_0-it.gguf", 5_154_941_280, "676c35070db6dbe52f93e9c864ee0fba4eddea94b9c875d9cb10daff453fbaee", SharedModels),
                new AIAsset("gemma-4-E4B-it-mmproj.gguf", Google + "gemma-4-E4B-it-mmproj.gguf", 991_552_256, "7498a37cb619e55f2fcf87eb931f56e99389ed6d432e4c5c66110694c0d65578", SharedModels),
                6_000_000_000, ThinkingSupport.Optional, "Apache 2.0", "https://ai.google.dev/gemma/docs/gemma_4_license", 131072)
            { Family = "Gemma", ParamsB = 4, Tools = ToolCalling.Good, Pick = true, Steady = true },
        ];
        LlamaStartup.Log ??= m => Log.Info(m);
        // A server left behind by a crash holds gigabytes: it goes now, not at the next question.
        _ = Task.Run(() => LlamaProcessLedger.KillStale(AIHost.ServerLedger));
        AppDomain.CurrentDomain.ProcessExit += (_, _) => AIApp.ShutDownEngine();
        foreach (var s in new[] { PosixSignal.SIGTERM, PosixSignal.SIGHUP, PosixSignal.SIGINT })
            Signals.Add(PosixSignalRegistration.Create(s, _ => AIApp.ShutDownEngine()));
    }
    static readonly List<PosixSignalRegistration> Signals = [];

    /// <summary>In the app's bundle; while developing, the repository's vendor folder.</summary>
    /// <summary>The engine inside the app is still where it was at the start.</summary>
    internal static bool EngineThere => AIHost.BundledRuntime is not { } r || File.Exists(Path.Combine(r, "llama-server"));
    static string? Runtime()
    {
        if (Environment.GetEnvironmentVariable("ARCTOLITE_LLAMA") is { Length: > 0 } e) return e;
        var own = Path.Combine(Storage.Resources, "llama");
        if (File.Exists(Path.Combine(own, "llama-server"))) return own;
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (Path.Combine(d.FullName, "mac", "vendor", "llama") is var v && File.Exists(Path.Combine(v, "llama-server"))) return v;
        return own;
    }

    /// <summary>What new settings start with here: a longer memory for the chat (Metal makes it cheap), and the web only when switched on.</summary>
    public static AISettings Defaults() => new()
    {
        ModelKey = ModelKey, ContextSize = 16384, HistoryTokens = 3000, MaxAnswerTokens = 1536, CompactMemory = false, WebSearchByDefault = false, Processor = AIProcessor.GraphicsChip,
    };

    internal static IAIEngine Make(string dataDir, AISettings s)
    {
        if (Create is { } make) return make(dataDir, s);
        Prepare(); return new AIEngine(dataDir, s);
    }

    /// <summary>A document's text, or null when it can't be read. Call off the UI thread.</summary>
    internal static AIDocument? Read(string path) => DocumentReader.Read(path);

    /// <summary>The engine's words, for a Mac.</summary>
    public static string Say(string s) => s.Replace("this PC's", "this Mac's").Replace("this PC", "this Mac").Replace(" PCs", " Macs").Replace("on a PC", "on a Mac").Replace("Tap Try again", "Click Try again").Replace("tap Try again", "click Try again")
        .Replace("Tap ", "Click ").Replace(" and has no graphics card strong enough to run it quickly", "").Replace(" Close some apps or", " Quit some apps or");
}
