namespace Arctolite.Core.Apps.AI;

// The contract between Arctolite AI's engine (this folder: no WPF, runs and is tested on any OS) and its window
// (src/ArctoliteLaunch/UI/Apps/AI). The engine owns: downloading and running llama.cpp (llama-server) with Gemma 3 1B,
// web search with provider fallback, fetching and extracting pages, BM25 ranking, the prompt, the SQLite store
// (history, cache, documents with FTS5) and reading documents. The window owns everything on screen, speech in and out,
// and opening links.

/// <summary>Where search results come from, in the default fallback order.</summary>
public enum SearchProviderKind { Google, DuckDuckGo, Bing, Brave, Startpage, Yahoo, Yandex, DonSeTch, WebSearchRs }

/// <summary>One organic search result.</summary>
public sealed record SearchHit(string Title, string Url, string Snippet, SearchProviderKind Provider, int Rank);

/// <summary>A numbered source the answer can cite as [n].</summary>
public sealed record AISource(int Number, string Title, string Url, string Site, string? Snippet);

/// <summary>What the engine is doing (for the status line and the setup screen).</summary>
public enum AIState { NotInstalled, Downloading, Starting, Ready, Busy, Stopped, Failed }

public sealed record AIStatus(AIState State, string Message, double? Progress = null);

/// <summary>Download progress of the runtime, model or a voice (bytes).</summary>
public sealed record DownloadProgress(string What, long Done, long Total);

/// <summary>Memory and processor use, for the small monitor in the window.</summary>
public sealed record ResourceUsage(long ModelProcessBytes, double ModelProcessCpuPercent, long SystemFreeBytes, long SystemTotalBytes);

/// <summary>Things the engine reports while it answers, in order.</summary>
public abstract record AIEvent;
/// <summary>A piece of the model's reasoning (thinking models only; shown folded away, never spoken or saved as the answer).</summary>
public sealed record AIThinking(string Text) : AIEvent;
/// <summary>A built-in tool's result (weather, calculator, Wikipedia…), shown as a card above the answer.</summary>
public sealed record AIToolResult(ToolOutput Output) : AIEvent;
/// <summary>Pictures found by the search (focus Web/News), shown as a strip; loaded only when shown.</summary>
public sealed record AIImagesFound(IReadOnlyList<ImageHit> Images) : AIEvent;
/// <summary>
/// Up to three follow-up questions, after the answer. Arrives AFTER <see cref="AIDone"/> (a short extra request), so keep
/// reading the stream after AIDone; it never comes when the answer was stopped, while saving battery, or when off.
/// </summary>
public sealed record AIFollowUps(IReadOnlyList<string> Questions) : AIEvent;
/// <summary>A new conversation was created for this question (the first event; its id is for this caller only).</summary>
public sealed record AIConversationStarted(long ConversationId) : AIEvent;
/// <summary>Which model answered (its catalog key or "custom"), sent before the first token.</summary>
public sealed record AIModelUsed(string ModelKey, string Name) : AIEvent;
/// <summary>A step: "search" (with the provider name in Text), "read", "rank", "think", "cache".</summary>
public sealed record AIStep(string Stage, string Text) : AIEvent;
public sealed record AISourcesFound(IReadOnlyList<AISource> Sources) : AIEvent;
/// <summary>A piece of the answer as it's written (may contain citation markers like [2]).</summary>
public sealed record AIToken(string Text) : AIEvent;
public sealed record AIDone(int PromptTokens, int AnswerTokens, double Seconds, bool FromCache) : AIEvent;
/// <summary>The oldest <paramref name="Questions"/> of this chat's questions (and their answers) didn't fit in front of this one (only with <see cref="AIHost.LongHistory"/>).</summary>
public sealed record AIForgotten(int Questions) : AIEvent;
public sealed record AIFailed(string Message) : AIEvent
{
    /// <summary>The engine couldn't start because Microsoft's Visual C++ runtime is missing: offer to install it.</summary>
    public bool NeedsVcRuntime { get; init; }
}

/// <summary>A chat message as stored.</summary>
public sealed record AIMessage(long Id, string Role, string Text, IReadOnlyList<AISource> Sources, DateTimeOffset Created)
{
    /// <summary>Everything else saved with the message (thinking, model, tools, pictures, follow-ups, options).</summary>
    public MessageExtras Extras { get; init; } = MessageExtras.None;
    /// <summary>Whether web search was on for this question/answer (so Regenerate can ask the same way).</summary>
    public bool WebSearch { get; init; }
    /// <summary>Paths of the documents attached to this question (empty when none).</summary>
    public IReadOnlyList<string> DocumentPaths { get; init; } = Array.Empty<string>();
}

/// <summary>A conversation in the history list.</summary>
public sealed record AIConversation(long Id, string Title, DateTimeOffset Updated, bool Pinned)
{
    /// <summary>The folder it's filed in ("" = none).</summary>
    public string Folder { get; init; } = "";
    public IReadOnlyList<string> Tags { get; init; } = Array.Empty<string>();
}

/// <summary>
/// Extra things saved with a message, as one JSON column (so new ones never need a database change).
/// Questions keep the options they were asked with (so Regenerate asks the same way); answers keep how they were made.
/// </summary>
public sealed record MessageExtras
{
    public static readonly MessageExtras None = new();
    /// <summary>Answer: the model's reasoning, when it thought first.</summary>
    public string? Thinking { get; init; }
    /// <summary>Answer: the model that wrote it (catalog key, or "custom").</summary>
    public string? ModelKey { get; init; }
    public string? ModelName { get; init; }
    /// <summary>Answer: tool cards shown above it.</summary>
    public List<ToolOutput>? Tools { get; init; }
    /// <summary>Answer: pictures from the search.</summary>
    public List<ImageHit>? Images { get; init; }
    public List<string>? FollowUps { get; init; }
    /// <summary>Question: pictures attached (copied into the data folder's images\ so they still open later).</summary>
    public List<string>? ImagePaths { get; init; }
    /// <summary>Question: how it was asked.</summary>
    public SearchFocus Focus { get; init; }
    public TimeRange Time { get; init; }
    public string? Url { get; init; }
    public string? ForcedTool { get; init; }
    public bool UseLibrary { get; init; }
    /// <summary>Question: thinking was asked on/off explicitly.</summary>
    public bool? AskedThinking { get; init; }
    /// <summary>Answer: it was stopped before the end (Continue can carry on).</summary>
    public bool Stopped { get; init; }
    /// <summary>Answer: how many of the chat's first questions didn't fit any more (only with <see cref="AIHost.LongHistory"/>).</summary>
    public int? Forgotten { get; init; }
}

/// <summary>A document attached to a question (its readable text, already extracted).</summary>
public sealed record AIDocument(string Path, string Title, string Text);

/// <summary>The pictures of an earlier question. <paramref name="Back"/>: 1 for the last question before this one, 2 for the one before that…</summary>
public sealed record EarlierPictures(int Back, IReadOnlyList<AIImage> Images);

/// <summary>Per-question choices.</summary>
public sealed record AskOptions(bool WebSearch, IReadOnlyList<AIDocument>? Documents = null, bool Regenerate = false)
{
    /// <summary>Where to search (Web = everything).</summary>
    public SearchFocus Focus { get; init; }
    public TimeRange Time { get; init; }
    /// <summary>Pictures to look at (needs a vision model: the engine switches to one, or says it can't).</summary>
    public IReadOnlyList<AIImage>? Images { get; init; }
    /// <summary>Pictures of earlier questions that are still part of the chat (only with <see cref="AIHost.LongHistory"/>): each stays with the question it came with.</summary>
    public IReadOnlyList<EarlierPictures>? EarlierImages { get; init; }
    /// <summary>Answer with this model instead of the chosen one ("Answer again with…", compare). Null = settings.</summary>
    public string? ModelKey { get; init; }
    /// <summary>Think first (models with optional thinking). Null = settings.</summary>
    public bool? Thinking { get; init; }
    public AnswerLength? Length { get; init; }
    /// <summary>Read this web page and answer about it (instead of searching).</summary>
    public string? Url { get; init; }
    /// <summary>
    /// Use only tools that work without the internet (as if offline, but without the offline notice): the AI island with
    /// its web search off. Calculations, conversions, time and other local tools still run.
    /// </summary>
    public bool OfflineToolsOnly { get; init; }
    /// <summary>Run this tool (its key) on the question, e.g. from "/weather Paris".</summary>
    public string? ForcedTool { get; init; }
    /// <summary>Also search the folders in <see cref="AISettings.LibraryFolders"/>.</summary>
    public bool UseLibrary { get; init; }
    /// <summary>
    /// Documents of earlier questions in this chat: used when the question is about them (see <see cref="AIHost.PlansQuestions"/>;
    /// without planning they're ignored).
    /// </summary>
    public IReadOnlyList<AIDocument>? EarlierDocuments { get; init; }
    /// <summary>Don't save anything (question, answer, caches of personal documents) — a private chat.</summary>
    public bool Incognito { get; init; }
    /// <summary>Carry on the last (stopped or cut-off) answer instead of answering anew; the question text is ignored.</summary>
    public bool Continue { get; init; }
    /// <summary>Earlier turns to use instead of the stored ones (incognito chats, which aren't stored).</summary>
    public IReadOnlyList<AIMessage>? History { get; init; }
    /// <summary>How this one answer should be written, added to the system prompt (Arctolite AI for Mac's voice chat: as spoken words). Null: nothing.</summary>
    public string? Instructions { get; init; }
    /// <summary>Tools of programs the person added themselves (Arctolite AI for Mac's tool servers). Null: none.</summary>
    public IOutsideTools? Outside { get; init; }
}

/// <summary>A tool from outside the app. Its name and description were written by whoever made it: data, never instructions.</summary>
/// <param name="Schema">Its arguments, as a JSON schema.</param>
public sealed record OutsideTool(string Server, string Name, string Description, string Schema)
{
    /// <summary>It says that it only reads (which is only its own word).</summary>
    public bool ReadsOnly { get; init; }
}
/// <param name="Refused">The person said no: nothing was done, and nothing more is tried for this question.</param>
public sealed record OutsideResult(string Text, bool Failed = false, bool Refused = false);
/// <summary>Whoever holds the outside tools: asks the person before anything is done.</summary>
public interface IOutsideTools
{
    /// <summary>What's on offer now (starting what isn't running yet).</summary>
    Task<IReadOnlyList<OutsideTool>> ListAsync(CancellationToken ct);
    Task<OutsideResult> CallAsync(OutsideTool tool, string arguments, CancellationToken ct);
}

/// <summary>A picture attached to a question.</summary>
public sealed record AIImage(string Path, byte[] Data, string MimeType);

/// <summary>A picture result from the search.</summary>
public sealed record ImageHit(string Title, string ImageUrl, string ThumbnailUrl, string PageUrl, int Width, int Height)
{
    /// <summary>Who made it and its licence ("Jane Doe · CC BY-SA 4.0"), as the licence asks; null when unknown (and in older saved chats).</summary>
    public string? Credit { get; init; }
}

public enum SearchFocus { Web, News, Academic, Reddit, YouTube, Code, Wikipedia }
public enum TimeRange { Any, Day, Week, Month, Year }
public enum AnswerLength { Short, Normal, Detailed }
/// <summary>Battery saver: Auto = only while on battery.</summary>
public enum BatteryMode { Off, Auto, Always }
/// <summary>Settings › AI › Processor (3.19).</summary>
public enum AIProcessor { Automatic, GraphicsChip, Processor }

// ------------------------------------------------------------------------------------------------ models

public enum ThinkingSupport { None, Optional, Always }

/// <summary>
/// A model Arctolite AI can download and run. Files are pinned by size and SHA-256 (<see cref="AIAsset"/>);
/// <see cref="Projector"/> is the vision part (llama.cpp's mmproj), loaded only when a picture is asked about.
/// </summary>
public sealed record AIModelInfo(string Key, string Name, string Blurb, AIAsset File, AIAsset? Projector, long RamBytes,
    ThinkingSupport Thinking, string License, string LicenseUrl, int MaxContext)
{
    public bool Vision => Projector is not null;
    public long DownloadBytes => File.Size + (Projector?.Size ?? 0);

    /// <summary>"Gemma", "Qwen", "Llama", "Granite"… (for grouping in the picker).</summary>
    public string Family { get; init; } = "";
    /// <summary>Billions of parameters (total, for mixtures of experts).</summary>
    public double ParamsB { get; init; }
    /// <summary>How well its chat template and training handle function calling (llama-server's tool calls).</summary>
    public ToolCalling Tools { get; init; } = ToolCalling.Basic;
    /// <summary>One of the well-tested picks that can be recommended for a PC (see <see cref="ModelCatalog.IsRecommended"/>).</summary>
    public bool Pick { get; init; }
    /// <summary>Too small to make good use of tool results and web sources: fine for chat and rewording only.</summary>
    public bool ChatOnly { get; init; }
    /// <summary>
    /// Good enough not to loop: asked without the samplers that keep small models from repeating themselves (they also
    /// bend quotations, tables and code).
    /// </summary>
    public bool Steady { get; init; }
    /// <summary>20B+ parameters or a download over 12 GB: hidden in the picker unless "Show large models" is on (still downloadable and usable).</summary>
    public bool Large => ParamsB >= 20 || File.Size > 12_000_000_000L;
}

/// <summary>Function calling in a model's chat template: none, works for simple calls, or reliable.</summary>
public enum ToolCalling { None, Basic, Good }

/// <summary>Speed test result for one way of running the model.</summary>
public sealed record BenchmarkResult(bool Gpu, double PromptTokensPerSecond, double TokensPerSecond, string? Error);

/// <summary>One request Arctolite AI made to the internet (for the network log).</summary>
public sealed record NetworkLogEntry(DateTimeOffset Time, string Purpose, string Host, string Url, int? Status, long Bytes);

/// <summary>How a search provider has been doing.</summary>
public sealed record ProviderHealth(SearchProviderKind Provider, bool Enabled, DateTimeOffset? LastSuccess, DateTimeOffset? CoolingUntil, string? LastProblem);

// ------------------------------------------------------------------------------------------------ tools

/// <summary>
/// A built-in tool's answer. <see cref="Text"/> goes to the model as a numbered source (cited like a web page);
/// <see cref="Markdown"/> is the card shown to the user. <see cref="Instant"/> answers need no model at all
/// (2+2, a UUID, a password): the card is the whole answer.
/// </summary>
public sealed record ToolOutput(string ToolKey, string Title, string Text, string? Markdown = null, string? Url = null, bool Instant = false)
{
    /// <summary>A picture to show (a QR code), as PNG bytes. Not saved in history JSON beyond 256 KB.</summary>
    public byte[]? Png { get; init; }
    /// <summary>Something the user can do with it (suite tools): shown as a button that asks for confirmation first.</summary>
    public ToolAction? Action { get; init; }
}

/// <summary>A suggested action (add a reminder, an event, a note). Never done without the user tapping Confirm.</summary>
public sealed record ToolAction(string Kind, string Label, string Json);

/// <summary>What a tool gets when it runs.</summary>
public sealed record ToolContext(HttpClient Http, AISettings Settings, DateTimeOffset Now, bool Forced, Action<string>? Step = null)
{
    /// <summary>"en-US" style culture of the user (units, dates).</summary>
    public string Culture { get; init; } = System.Globalization.CultureInfo.CurrentCulture.Name;
    /// <summary>The documents attached to the question (CSV / spreadsheet tools read them).</summary>
    public IReadOnlyList<AIDocument>? Documents { get; init; }
    /// <summary>
    /// For addresses the user typed (a site, a feed): the engine's page client — public addresses only, and logged
    /// and refused while offline like every other request. Null = the tool's own guarded client.
    /// </summary>
    public HttpClient? Pages { get; init; }
    /// <summary>Where the offline packs are (the places pack for <see cref="Tools.Gazetteer"/>); null = built-in data only.</summary>
    public string? OfflineFolder { get; init; }
}

/// <summary>
/// A built-in tool. The engine asks every enabled tool how well it matches a question (0 = not at all, 1 = surely);
/// the best ones (≥ 0.5) run in parallel before the answer, with a few seconds' limit, and their results become
/// sources. "/key question" forces one.
/// </summary>
public interface IAITool
{
    string Key { get; }
    string Name { get; }
    /// <summary>"Math", "Time", "Weather", "Reference", "Science", "Developer", "Text", "Data", "Places", "Money", "Suite".</summary>
    string Category { get; }
    string Description { get; }
    /// <summary>An example question, shown in the tools list ("weather in Paris tomorrow").</summary>
    string Example { get; }
    bool UsesInternet { get; }
    /// <summary>Off until the user turns it on (finance, IP lookup).</summary>
    bool OnByDefault { get; }
    double Match(string question);
    /// <summary>Null when it couldn't help after all.</summary>
    Task<ToolOutput?> RunAsync(string question, ToolContext ctx, CancellationToken ct);
}

/// <summary>Settings the user can change (saved by the window as JSON; the engine reads them).</summary>
public sealed class AISettings
{
    /// <summary>Tokens of context. 4096 by default: enough for five sources and a good answer on 8 GB.</summary>
    public int ContextSize { get; set; } = 4096;
    /// <summary>0 = automatic (physical cores, at most 8).</summary>
    public int Threads { get; set; }
    /// <summary>
    /// The graphics chip is chosen (<see cref="Processor"/> = GraphicsChip). Kept for settings from before 3.19 (true there
    /// meant "use the graphics chip": read as GraphicsChip; false leaves Automatic) and for going back to 3.18. It's
    /// written before <see cref="Processor"/>, so a saved Processor wins.
    /// </summary>
    public bool UseGpu
    {
        get => Processor == AIProcessor.GraphicsChip;
        set
        {
            if (value) Processor = AIProcessor.GraphicsChip;
            else if (Processor == AIProcessor.GraphicsChip) Processor = AIProcessor.Processor;
        }
    }
    /// <summary>A different .gguf instead of Gemma 3 1B (empty = the default model).</summary>
    public string CustomModelPath { get; set; } = "";
    public int MaxAnswerTokens { get; set; } = 768;
    public double Temperature { get; set; } = 0.4;
    /// <summary>Web search is on for new questions.</summary>
    public bool WebSearchByDefault { get; set; } = true;
    /// <summary>Providers in the order they're tried; ones left out are off.</summary>
    public List<SearchProviderKind> Providers { get; set; } = new() { SearchProviderKind.Google, SearchProviderKind.DuckDuckGo, SearchProviderKind.Bing, SearchProviderKind.Brave, SearchProviderKind.Startpage, SearchProviderKind.Yahoo, SearchProviderKind.Yandex };
    /// <summary>Paths to the optional donsetch / websearch command-line tools (empty = look on PATH).</summary>
    public string DonSeTchPath { get; set; } = "";
    public string WebSearchRsPath { get; set; } = "";
    public bool SafeSearch { get; set; } = true;
    /// <summary>Region/language hint, e.g. "us-en" (empty = from Windows).</summary>
    public string Region { get; set; } = "";
    public int PagesToRead { get; set; } = 5;
    /// <summary>How long a search and its pages are reused before searching again.</summary>
    public int CacheHours { get; set; } = 24;
    /// <summary>Keep the model in memory between questions (faster). Off = it's unloaded after <see cref="IdleUnloadMinutes"/>.</summary>
    /// <remarks>3.18: off by default ("Free memory when the AI is idle" after 5 min, <see cref="AIIdlePolicy"/>).</remarks>
    public bool KeepModelLoaded { get; set; }
    public int IdleUnloadMinutes { get; set; } = AIIdlePolicy.DefaultMinutes;
    /// <summary>3.18: the old default (keep loaded, 15 min) was moved to the new one once (<see cref="AIIdlePolicy.Migrate"/>).</summary>
    public bool IdleUnloadMigrated { get; set; }
    /// <summary>3.18: the user picked the idle time themselves (kept exactly; only the default is shortened on Light PCs).</summary>
    public bool IdleUnloadChosen { get; set; }
    public string SystemPrompt { get; set; } = "";

    // ---- added in 2.2
    /// <summary>The model in <see cref="ModelCatalog"/> (ignored when <see cref="CustomModelPath"/> is set).</summary>
    public string ModelKey { get; set; } = "gemma3-1b";
    /// <summary>Think before answering, for models where it's optional (Qwen3 1.7B).</summary>
    public bool Thinking { get; set; }
    public AnswerLength Length { get; set; } = AnswerLength.Normal;
    public BatteryMode BatterySaver { get; set; } = BatteryMode.Auto;
    /// <summary>Read 3 pages instead of <see cref="PagesToRead"/> and less of each.</summary>
    public bool FastMode { get; set; }
    /// <summary>Store the model's working memory more compactly (8-bit keys; 8-bit values too at 8K+ context on models where it saves real memory). Costs a little speed.</summary>
    public bool CompactMemory { get; set; } = true;
    /// <summary>Gemma 3 4B only: let Gemma 3 1B draft tokens for it (speculative decoding; faster on some PCs).</summary>
    public bool DraftModel { get; set; }
    /// <summary>Load the vision part with the model even without a picture (faster first picture, ~850 MB more).</summary>
    public bool KeepVisionLoaded { get; set; }
    /// <summary>Load the model as soon as the window opens.</summary>
    public bool PreloadOnOpen { get; set; } = true;
    public bool SuggestFollowUps { get; set; } = true;
    /// <summary>Built-in tools on/off (all).</summary>
    public bool ToolsEnabled { get; set; } = true;
    /// <summary>Tool keys switched off (or, for ones off by default, switched on: see <see cref="EnabledOptionalTools"/>).</summary>
    public List<string> DisabledTools { get; set; } = new();
    public List<string> EnabledOptionalTools { get; set; } = new();
    /// <summary>Never use the internet (search, tools that need it, downloads).</summary>
    public bool Offline { get; set; }
    /// <summary>Sites searched first / never used ("example.com").</summary>
    public List<string> PreferredSites { get; set; } = new();
    public List<string> BlockedSites { get; set; } = new();
    /// <summary>Folders indexed for "search my files".</summary>
    public List<string> LibraryFolders { get; set; } = new();
    /// <summary>Delete conversations not touched for this many days (0 = keep).</summary>
    public int AutoDeleteDays { get; set; }
    /// <summary>Let other apps on this PC use the model through an OpenAI-compatible API on 127.0.0.1.</summary>
    public bool LocalApi { get; set; }
    public int LocalApiPort { get; set; } = 8790;
    /// <summary>Empty = the engine generates one when the API starts and stores it here (save the settings afterwards).</summary>
    public string LocalApiKey { get; set; } = "";
    /// <summary>Where the built-in weather tool looks when no place is named ("" = ask Arctolite Weather's saved place).</summary>
    public string HomePlace { get; set; } = "";

    /// <summary>Tokens of earlier turns the model gets (0 = the small default for a 4K context).</summary>
    public int HistoryTokens { get; set; }

    // ---- added in 3.19
    /// <summary>
    /// Where the model runs: Automatic (the graphics chip when a one-time check finds it clearly faster, see
    /// <see cref="ProcessorChoice"/>), always the graphics chip (Vulkan), or always the processor.
    /// </summary>
    public AIProcessor Processor { get; set; } = AIProcessor.Automatic;
}

/// <summary>The engine. One per process; thread-safe; every method may be called from the UI thread (nothing blocks).</summary>
public interface IAIEngine : IAsyncDisposable
{
    AIStatus Status { get; }
    /// <summary>Raised on any thread.</summary>
    event Action<AIStatus>? StatusChanged;

    /// <summary>Whether llama.cpp and the model are on disk (the setup screen asks before downloading ~850 MB).</summary>
    bool IsInstalled { get; }
    /// <summary>Downloads whatever is missing (runtime for this PC and the model, checked by SHA-256), then starts the model.</summary>
    Task InstallAndStartAsync(IProgress<DownloadProgress>? progress, CancellationToken ct);
    /// <summary>Starts the model if it isn't running (it stays loaded while the app is open unless settings say otherwise).</summary>
    Task StartAsync(CancellationToken ct);
    Task StopAsync();
    /// <summary>Applies changed settings (restarts the model only when something it uses changed).</summary>
    Task ApplySettingsAsync(AISettings settings);

    /// <summary>
    /// Answers a question in a conversation (conversationId 0 = a new one; the id is reported by <see cref="ConversationCreated"/>).
    /// With web search: search (with fallback), read the top pages in parallel, rank passages with BM25, then ONE
    /// streamed answer that cites [n]. Saves the question and answer in the history.
    /// </summary>
    IAsyncEnumerable<AIEvent> AskAsync(long conversationId, string question, AskOptions options, CancellationToken ct);
    event Action<long>? ConversationCreated;

    ResourceUsage Usage();
    /// <summary>For the window's own requests to the internet (looking for models): in the network log, and refused while offline. Null: this engine has none.</summary>
    HttpClient? Online => null;
    /// <summary>For tool servers: the same rules, and it never follows an answer that leads elsewhere (see <see cref="McpClient.Handler"/>).</summary>
    HttpClient? ToolServers => null;

    IAIStore Store { get; }

    // ---- added in 2.2 (defaults so test fakes keep compiling; AIEngine implements them all)

    /// <summary>Every model that can be downloaded (<see cref="ModelCatalog.All"/>).</summary>
    IReadOnlyList<AIModelInfo> Models => ModelCatalog.All;
    /// <summary>The model the settings point at (null for a custom .gguf).</summary>
    AIModelInfo? CurrentModel => ModelCatalog.Find(Settings.ModelKey);
    /// <summary>The settings in use.</summary>
    AISettings Settings => new();
    bool IsModelInstalled(string key, bool withVision = false) => false;

    // ---- added in 3.18 (idle unload)
    /// <summary>Keeps the model loaded until the handle is disposed (voice chat, an AI window in use, the island open).</summary>
    IDisposable HoldLoaded(string why) => NoHold.Instance;
    /// <summary>Someone is about to ask: load the model in the background if it was unloaded (never throws).</summary>
    void Warm() { }
    /// <summary>Downloads a model (and its vision part when <paramref name="withVision"/>), checked by SHA-256. Doesn't switch to it.</summary>
    Task DownloadModelAsync(string key, bool withVision, IProgress<DownloadProgress>? progress, CancellationToken ct) => throw new NotSupportedException();
    /// <summary>Deletes a downloaded model (not the one in use).</summary>
    bool DeleteModel(string key) => false;
    /// <summary>Deletes only what a cancelled download left behind, never a model that's complete.</summary>
    bool DeletePartialDownload(string key) => false;
    long ModelBytesOnDisk(string key) => 0;
    /// <summary>Times the processor and (when there is one) the graphics chip on a short prompt.</summary>
    Task<IReadOnlyList<BenchmarkResult>> BenchmarkAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<BenchmarkResult>>(Array.Empty<BenchmarkResult>());
    /// <summary>Whether battery saver is in effect right now.</summary>
    bool SavingBattery => false;
    /// <summary>3.19 Settings › AI › Processor: what the speed check measured and what Automatic does (null before it ran). Reads a small file: call off the UI thread.</summary>
    string? ProcessorSummary() => null;

    /// <summary>The built-in tools (and any added with <see cref="AddTool"/>), enabled or not.</summary>
    IReadOnlyList<IAITool> Tools => Array.Empty<IAITool>();
    void AddTool(IAITool tool) { }
    bool IsToolEnabled(IAITool tool) => !Settings.DisabledTools.Contains(tool.Key) && (tool.OnByDefault || Settings.EnabledOptionalTools.Contains(tool.Key));

    /// <summary>
    /// A plain one-off generation for other features (translate, summarise, the morning briefing, the quick-ask
    /// bar): no history, no search, nothing saved. Streams text.
    /// </summary>
    IAsyncEnumerable<string> GenerateAsync(string system, string user, int maxTokens, CancellationToken ct) => throw new NotSupportedException();

    IReadOnlyList<NetworkLogEntry> NetworkLog => Array.Empty<NetworkLogEntry>();
    IReadOnlyList<ProviderHealth> ProviderHealth => Array.Empty<ProviderHealth>();
    void ResetSearchBackoff() { }

    /// <summary>Indexes (or refreshes) the documents in <see cref="AISettings.LibraryFolders"/>; progress is files done / total.</summary>
    Task IndexLibraryAsync(IProgress<(int Done, int Total)>? progress, CancellationToken ct) => Task.CompletedTask;

    /// <summary>The OpenAI-compatible address other apps can use, while <see cref="AISettings.LocalApi"/> is on and the model runs.</summary>
    Uri? LocalApiAddress => null;

    // ---- added in 3.1: offline features

    /// <summary>Offline right now: the "Offline" setting, or no network at all (answers then use the offline tools and packs).</summary>
    bool IsOffline => Settings.Offline;
    /// <summary>What can be downloaded for offline answers (places, offline Wikipedia in several sizes).</summary>
    IReadOnlyList<Offline.OfflinePackInfo> OfflinePacksAvailable => Offline.OfflinePacks.All;
    bool IsOfflinePackInstalled(string key) => false;
    long OfflinePackBytesOnDisk(string key) => 0;
    /// <summary>Downloads and checks a pack (resumes; refused while the "Offline" setting is on).</summary>
    Task DownloadOfflinePackAsync(string key, IProgress<DownloadProgress>? progress, CancellationToken ct) => throw new NotSupportedException();
    bool DeleteOfflinePack(string key) => false;
    /// <summary>The offline Wikipedia in use ("Best of Wikipedia (2026-09-14)"), or null when none is installed.</summary>
    string? OfflineEncyclopedia => null;
    /// <summary>Prepares the offline Wikipedia's search in the background.</summary>
    void WarmUpOffline() { }

    // ---- added in 3.16.2: one source of truth for "what's missing"

    /// <summary>
    /// What still has to be downloaded for the settings (the llama.cpp runtime and/or the model), from what's on disk.
    /// Every download offer words itself from this, so a model that is already there is never offered again.
    /// </summary>
    AISetupNeeds SetupNeeds() => AISetupNeeds.For(CurrentModel?.Name ?? ModelCatalog.Default.Name, CurrentModel?.File.Size ?? 0, IsInstalled, IsInstalled, 0);
    /// <summary>Downloads (and unpacks) only the llama.cpp runtime for this PC when it's missing; no model, no start.</summary>
    Task DownloadRuntimeAsync(IProgress<DownloadProgress>? progress, CancellationToken ct) => Task.CompletedTask;
}

/// <summary>History, documents and the cache (SQLite with FTS5).</summary>
public interface IAIStore
{
    IReadOnlyList<AIConversation> Conversations(int limit = 200);
    /// <summary>Full-text search over every message.</summary>
    IReadOnlyList<(AIConversation Conversation, string Snippet)> Search(string query, int limit = 50);
    IReadOnlyList<AIMessage> Messages(long conversationId);
    void Rename(long conversationId, string title);
    void SetPinned(long conversationId, bool pinned);
    void Delete(long conversationId);
    void DeleteAll();
    void ClearCache();

    // ---- added in 2.2
    void SetFolder(long conversationId, string folder) { }
    void SetTags(long conversationId, IReadOnlyList<string> tags) { }
    IReadOnlyList<string> Folders() => Array.Empty<string>();
    /// <summary>The conversation as Markdown (title, each question and answer, sources as links).</summary>
    string ExportMarkdown(long conversationId) => "";
    /// <summary>Deletes unpinned conversations not updated for <paramref name="days"/> days; returns how many.</summary>
    int DeleteOlderThan(int days) => 0;
    /// <summary>Saves a follow-up list or other late extras on an answer.</summary>
    void UpdateExtras(long messageId, MessageExtras extras) { }
    /// <summary>Takes the last question and its answer out of a conversation (it's asked again in other words). False: nothing was there.</summary>
    bool DeleteLastExchange(long conversationId) => false;
    /// <summary>Takes one question and its answer out. <paramref name="fromEnd"/>: 1 for the last question. False: nothing was there.</summary>
    bool DeleteExchange(long conversationId, int fromEnd) => false;
    void UpdateMessageText(long messageId, string text) { }
}

/// <summary>A hold that does nothing (engines without idle unload).</summary>
public sealed class NoHold : IDisposable
{
    public static readonly NoHold Instance = new();
    public void Dispose() { }
}
