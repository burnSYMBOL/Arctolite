using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Arctolite.Core.Apps.AI;

/// <summary>
/// What a message needs, decided by the model itself in one short step before it answers (<see cref="AIHost.PlansQuestions"/>):
/// whether the web is any help ("make it shorter" isn't searched for), and the message in words that stand on their own
/// ("and in Rome?" → "What is the weather in Rome tomorrow?") for the tools, the search and the ranking.
/// </summary>
public sealed partial class AIEngine
{
    /// <param name="Web">A web search helps.</param>
    /// <param name="Question">The question on its own.</param>
    /// <param name="Query">Key words for the search ("" when none is needed).</param>
    public sealed record QuestionPlan(bool Web, string Question, string Query);

    // A grammar rather than a JSON schema: it leaves the model no room for endless blanks.
    const string PlanGrammar = """
        root ::= "{\"question\": \"" ch{1,300} "\", \"web\": " ("true, \"query\": \"" ch{3,100} "\"}" | "false}")
        ch ::= [^"\\\x00-\x1f] | "\\\""
        """;

    /// <summary>The last plan (diagnostics and checks; null when the last question had none).</summary>
    public QuestionPlan? LastPlan { get; private set; }

    [GeneratedRegex(@"\b(web|online|internet|search|google|look (it|this|that) up|latest|news|today|currently|right now)\b", RegexOptions.IgnoreCase)] private static partial Regex AsksWebRx();

    /// <summary>Whether planning can change anything for this question (it costs about a second).</summary>
    internal static bool WorthPlanning(string question, AskOptions o, IReadOnlyList<AIMessage> previous, bool online)
    {
        if (question.Length > 2000 || o.ForcedTool is not null || !string.IsNullOrWhiteSpace(o.Url) || UrlQuestion(question) is not null || o.Continue) return false;
        bool followUp = previous.Count >= 2 && AIText.CountWords(question) <= 14 && FollowUpRx().IsMatch(question);
        if (o.Documents is { Count: > 0 }) return followUp || o.WebSearch && online && AsksWebRx().IsMatch(question);
        if (o.WebSearch && online) return true;
        // With the web off only a follow-up a tool could answer needs other words ("And in Rome?", "and of 300?").
        return followUp && (FollowUpLeadRx().IsMatch(question) || previous[^1].Extras.Tools is { Count: > 0 });
    }

    static readonly string PlanExamples = """
        Chat:
        User: How tall is the Eiffel Tower?
        Assistant: 330 metres.
        Last message: and when was it built?
        {"question": "When was the Eiffel Tower built?", "web": true, "query": "Eiffel Tower built year"}

        Chat:
        User: What is 20% of 50?
        Assistant: 10
        Last message: and of 70?
        {"question": "What is 20% of 70?", "web": false}

        Chat:
        User: What's the weather in Madrid today?
        Assistant: Madrid is sunny, 21 °C.
        Last message: What about Porto on Sunday?
        {"question": "What's the weather in Porto on Sunday?", "web": true, "query": "Porto weather Sunday"}

        Chat:
        User: Tell me about bees.
        Assistant: Bees are flying insects that pollinate plants…
        Last message: Make it shorter
        {"question": "Make the text about bees shorter", "web": false}

        Chat:
        (empty)
        Last message: How do I ask my boss for a day off?
        {"question": "How do I ask my boss for a day off?", "web": false}

        Chat:
        User: Quelle est la capitale du Canada ?
        Assistant: Ottawa.
        Last message: Et combien d'habitants ?
        {"question": "Combien d'habitants a Ottawa ?", "web": true, "query": "Ottawa population"}
        """.Replace("\r", "");

    public static IReadOnlyList<ChatMessage> PlanPrompt(string question, IReadOnlyList<AIMessage> previous, DateTimeOffset now, string? document = null)
    {
        var chat = new StringBuilder();
        foreach (var m in previous.Where(m => m.Role is "user" or "assistant").TakeLast(4))
            chat.Append(m.Role == "user" ? "User: " : "Assistant: ").Append(AIText.TruncateTokens(m.Text, m.Role == "user" ? 100 : 160).Replace("\n\n", "\n")).Append('\n');
        return new ChatMessage[]
        {
            new("system", "You get a chat and its last message. Rewrite the last message, in its own language, so that somebody who hasn't seen the chat understands it: replace \"it\", \"that\", \"there\", \"and in …?\", \"what about …?\", \"the winner\" with the names they stand for in the most recent exchange. Never answer it. Then decide if a web search is needed.\n\n"
                + "web is true for any question about facts in the world (people, places, products, events, news, prices, versions, travel, health, laws, numbers).\n"
                + "web is false only when the message changes or explains the previous answer (shorter, translate, simpler), is a greeting or thanks, is maths or a unit conversion, asks for ideas or personal advice, or asks to write or fix text or code.\n"
                + "query (only when web is true): two to eight search words, with the names from the chat. For the newest or most recent of something, write \"latest\" or the current year; never put in a year from memory.\n\n" + PlanExamples + PromptBuilder.DatePart(now)),
            new("user", "Chat:\n" + (chat.Length > 0 ? chat.ToString() : "(empty)\n") + "Last message: " + AIText.TruncateTokens(question, 400) + (document is null ? "" : "\n(The user is asking about the attached document \"" + document.Replace('"', '\'') + "\": when \"it\" could be the document or what the document is about, keep the message as it is.)")),
        };
    }

    public static QuestionPlan? ParsePlan(string json, string question, bool web)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            string Get(string k) => doc.RootElement.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()!.Trim() : "";
            bool search = web && doc.RootElement.TryGetProperty("web", out var w) && w.ValueKind == JsonValueKind.True;
            var own = Get("question"); var query = Get("query");
            if (own.Length == 0 || question.Length > 600) own = question; // a long text stays exactly as it was typed
            return new QuestionPlan(search, own, !search ? "" : query.Length > 2 ? query : own);
        }
        catch (JsonException) { return null; }
    }

    /// <summary>Asks the model for the plan. Null when it couldn't say (the question is then handled as without planning).</summary>
    async Task<QuestionPlan?> PlanQuestionAsync(string question, AskOptions options, IReadOnlyList<AIMessage> previous, AnswerPlan answer, bool online, Task ready, Action<AIEvent> emit, CancellationToken ct)
    {
        LastPlan = null;
        if (!AIHost.PlansQuestions || answer.Model.Info?.Steady != true || !WorthPlanning(question, options, previous, online)) return null;
        if (!ready.IsCompleted) emit(new AIStep("think", "Loading the model…"));
        await ready.ConfigureAwait(false);
        emit(new AIStep("think", "Reading your question…"));
        var sb = new StringBuilder();
        await _answerGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!_server.IsRunning) return null;
            var cs = new ChatSettings(200, 0) { Dry = false, Slot = 0, Grammar = PlanGrammar, EnableThinking = answer.Model.Info.Thinking == ThinkingSupport.Optional ? false : null };
            await foreach (var c in _server.ChatAsync(PlanPrompt(question, previous, DateTimeOffset.Now, options.Documents?.FirstOrDefault()?.Title), cs, ct).ConfigureAwait(false))
            {
                if (c.Error is not null) { LlamaStartup.Note("AI: planning a question: " + FirstLine(c.Error)); return null; }
                if (c.Text is { } t) sb.Append(t);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException) { return null; }
        finally { _answerGate.Release(); }
        return LastPlan = ParsePlan(sb.ToString(), question, options.WebSearch && online);
    }
}
