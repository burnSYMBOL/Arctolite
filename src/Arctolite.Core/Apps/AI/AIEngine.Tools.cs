using Arctolite.Core.Apps.AI.Tools;

namespace Arctolite.Core.Apps.AI;

/// <summary>Built-in tools: matched against each question and run before the answer (see <see cref="IAITool"/>).</summary>
public sealed partial class AIEngine
{
    /// <summary>What the tools produced for a question.</summary>
    internal sealed record ToolStage(IReadOnlyList<ToolOutput> Outputs)
    {
        public static readonly ToolStage Empty = new(Array.Empty<ToolOutput>());
        /// <summary>An instant answer: shown as the whole answer, no model needed.</summary>
        public ToolOutput? Instant => Outputs.Count == 1 && Outputs[0].Instant ? Outputs[0] : null;
        /// <summary>The question without a leading "/key" command (null = unchanged).</summary>
        public string? Question { get; init; }
    }

    ToolRouter? _router;

    /// <summary>Picks and runs the tools (built-in ones plus any added with <see cref="AddTool"/>).</summary>
    public ToolRouter ToolRouter => LazyInitializer.EnsureInitialized(ref _router, () => new ToolRouter { Log = m => System.Diagnostics.Debug.WriteLine("AI tool " + m) });

    public IReadOnlyList<IAITool> Tools => ToolRouter.Tools;
    public void AddTool(IAITool tool) => ToolRouter.Add(tool);
    public bool IsToolEnabled(IAITool tool) => ToolRouter.IsEnabled(tool, _settings);

    /// <summary>The settings the tools see for a question: offline when the question asks for offline tools only.</summary>
    public static AISettings ToolSettings(AISettings effective, AskOptions options)
    {
        if (!options.OfflineToolsOnly || effective.Offline) return effective;
        var c = Clone(effective);
        c.Offline = true;
        return c;
    }

    /// <summary>Runs the tools that match <paramref name="question"/> (or the forced one). Never throws (a tool that fails is skipped).</summary>
    internal async Task<ToolStage> RunToolsAsync(string question, AskOptions options, Action<AIEvent> emit, CancellationToken ct)
    {
        try
        {
            var s = _settings;
            var ctx = new ToolContext(_web, ToolSettings(EffectiveSettings(s), options), _time.GetLocalNow(), Forced: false) { Documents = options.Documents, Pages = _pagesHttp, OfflineFolder = OfflineFolder };
            var run = await ToolRouter.RunAsync(question, options.ForcedTool, ctx, emit, ct).ConfigureAwait(false);
            return new ToolStage(run.Outputs) { Question = run.Question == question ? null : run.Question };
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            System.Diagnostics.Debug.WriteLine("AI tools: " + ex.Message);
            return ToolStage.Empty;
        }
    }
}
