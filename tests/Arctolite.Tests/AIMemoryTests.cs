using System.Text;
using Arctolite.Core.Apps.AI;

namespace Arctolite.Tests;

/// <summary>Sets a switch of the whole engine (<see cref="AIHost.LongHistory"/>), so nothing else runs beside it.</summary>
[CollectionDefinition("AI host", DisableParallelization = true)] public class AIHostCollection;

/// <summary>What of a long chat goes to the model, with the pictures in it (Arctolite AI for Mac; off for Windows).</summary>
[Collection("AI host")]
public class AIMemoryTests : IDisposable
{
    public AIMemoryTests() => AIHost.LongHistory = true;
    public void Dispose() => AIHost.LongHistory = false;
    static AIMessage M(string role, string text) => new(0, role, text, [], DateTimeOffset.Now);
    static string Text(int words, string end = "") => string.Join(' ', Enumerable.Range(0, words).Select(i => i % 9 == 8 ? "word." : "letters")) + end;
    static AISettings At(int context) => new() { ContextSize = context, MaxAnswerTokens = 1536, HistoryTokens = 3000 };
    static BuiltPrompt Build(string q, List<AIMessage> before, int context, IReadOnlyList<SourceText>? sources = null, bool documents = false, IReadOnlyDictionary<int, IReadOnlyList<AIImage>>? pictures = null) => PromptBuilder.Build(q, sources ?? [], before, At(context), DateTimeOffset.Now, documents, pictures: pictures);

    [Fact]
    public void A_fact_at_the_end_of_three_pages_is_still_there_ten_turns_later()
    {
        var chat = new List<AIMessage> { M("user", Text(1500, " The spare key is under the blue pot.")), M("assistant", "A text about letters.") };
        for (int turn = 0; turn < 11; turn++)
        {
            var p = Build("And where is the key?", chat, 16384); Assert.Contains(p.Messages, m => m.Role == "user" && m.Content.EndsWith("under the blue pot.")); Assert.Equal(0, p.Forgotten); Assert.Equal(chat.Count + 2, p.Messages.Count);
            chat.Add(M("user", $"Question {turn}")); chat.Add(M("assistant", Text(250)));
        }
        AIHost.LongHistory = false; Assert.DoesNotContain(Build("?", chat, 16384).Messages, m => m.Content.Contains("blue pot")); // as it was, and as it stays on Windows
    }

    [Theory, InlineData(4096), InlineData(8192), InlineData(16384), InlineData(32768)]
    public void The_memory_grows_with_the_context_and_whole_turns_go_oldest_first(int context)
    {
        var chat = new List<AIMessage>(); for (int i = 0; i < 120; i++) { chat.Add(M("user", $"Question {i}: " + Text(30))); chat.Add(M("assistant", $"Answer {i}: " + Text(220))); }
        var p = Build("And now?", chat, context); var history = p.Messages.Skip(1).SkipLast(1).ToList(); int kept = history.Count / 2; Assert.Equal(120 - kept, p.Forgotten); Assert.Equal(chat.TakeLast(kept * 2).Select(m => m.Text), history.Select(m => m.Content));
        Assert.True(p.EstimatedTokens <= context - PromptBuilder.AnswerReserve(context, 1536)); Assert.True(p.EstimatedTokens > context / 3, $"{p.EstimatedTokens} of {context}"); // (up to a quarter is let go at a time)
    }

    [Fact]
    public void The_start_stays_the_same_for_several_questions()
    {
        var chat = new List<AIMessage>(); var starts = new List<string>(); for (int i = 0; i < 60; i++) { chat.Add(M("user", $"Question {i}")); chat.Add(M("assistant", Text(300))); starts.Add(Build("Next", chat, 8192).Messages[1].Content); }
        int changes = starts.Zip(starts.Skip(1)).Count(x => x.First != x.Second); Assert.InRange(changes, 5, 30); // not with every question: the server keeps what it has read
    }

    [Fact]
    public void One_very_long_turn_keeps_its_end()
    {
        var p = Build("Where?", [M("user", "FIRST " + Text(9000) + " The code is 4711."), M("assistant", "Noted.")], 8192); Assert.StartsWith("FIRST", p.Messages[1].Content); Assert.EndsWith("The code is 4711.", p.Messages[1].Content); Assert.Contains("left out", p.Messages[1].Content); Assert.Equal("Noted.", p.Messages[2].Content); Assert.True(p.EstimatedTokens < 8192 - 1536);
    }

    [Fact]
    public void Sources_get_their_room_and_the_chat_what_is_left()
    {
        var chat = new List<AIMessage>(); for (int i = 0; i < 60; i++) { chat.Add(M("user", $"Question {i}")); chat.Add(M("assistant", Text(300))); }
        var document = new SourceText(1, "Report", "/r.pdf", "", null, Text(2000, " The total is 88 euros."), null); AIHost.PlansQuestions = true; try
        {
            var p = Build("What is the total?", chat, 16384, [document], documents: true); Assert.Contains("88 euros", p.Messages[0].Content); Assert.True(p.Messages.Count > 10); Assert.True(p.Forgotten > 0); Assert.True(p.EstimatedTokens <= 16384 - 1536);
        }
        finally { AIHost.PlansQuestions = false; }
        var web = Build("What is the total?", chat, 8192, [document with { Url = "https://x.com" }]); Assert.True(web.SourceTokens > 300, web.SourceTokens.ToString()); Assert.True(web.EstimatedTokens <= 8192);
    }

    static AIImage Pic(byte b) => new($"/p{b}.png", [b, 1, 2], "image/png");

    [Fact]
    public void Pictures_stay_with_their_question_and_outlive_it()
    {
        var chat = new List<AIMessage> { M("user", "What's this?"), M("assistant", "A cat."), M("user", "And its colour?"), M("assistant", "Black.") };
        var map = AIEngine.EarlierPicturesOf(chat, new AskOptions(false) { EarlierImages = [new(2, [Pic(1)]), new(9, [Pic(2)])] })!; Assert.Equal([0], map.Keys);
        var p = Build("How old is it?", chat, 16384, pictures: map); Assert.Equal(1, p.Messages[1].Images!.Single().Data[0]); Assert.True(p.Messages.Skip(2).All(m => m.Images is null));
        for (int i = 0; i < 80; i++) { chat.Add(M("user", $"Question {i}")); chat.Add(M("assistant", Text(300))); } p = Build("And the picture?", chat, 8192, pictures: map); Assert.True(p.Forgotten > 1); Assert.Equal(1, p.Messages[1].Images!.Single().Data[0]);
        AIHost.LongHistory = false; Assert.Null(AIEngine.EarlierPicturesOf(chat, new AskOptions(false) { EarlierImages = [new(2, [Pic(1)])] }));
    }

    [Fact]
    public async Task The_engine_sends_the_whole_chat_and_tells_what_is_lost()
    {
        if (!FakeLlama.Supported) return; await using var f = new FakeLlama(); var set = f.Settings(); set.ContextSize = 4096; set.MaxAnswerTokens = 512; await using var engine = new AIEngine(f.DataDir, set); long conv = 0; int lost = 0;
        async Task Ask(string q, AskOptions? o = null) { await foreach (var e in engine.AskAsync(conv, q, o ?? new AskOptions(false), default)) { if (e is AIConversationStarted c) conv = c.ConversationId; if (e is AIForgotten x) lost = x.Questions; Assert.False(e is AIFailed, (e as AIFailed)?.Message); } }
        await Ask(Text(700, " The spare key is under the blue pot.")); await Ask("Where is the key?"); Assert.Contains("under the blue pot", f.ChatRequests[^1]); Assert.Equal(0, lost);
        for (int i = 0; i < 4; i++) await Ask($"Number {i}: " + Text(600)); Assert.True(lost > 0); Assert.DoesNotContain("blue pot", f.ChatRequests[^1]); Assert.Equal(lost, engine.Store.Messages(conv)[^1].Extras.Forgotten); Assert.Contains("Number 2", f.ChatRequests[^1]);
        // A branch: what came before is told by the app, and saved as a chat of its own.
        conv = 0; await Ask("And in the branch?", new AskOptions(false) { History = [M("user", "My cat is called Mimi."), M("assistant", "Nice.")] }); Assert.Contains("Mimi", f.ChatRequests[^1]); Assert.Equal(2, engine.Store.Messages(conv).Count);
        await Ask("And in the branch?", new AskOptions(false, Regenerate: true) { History = [M("user", "My cat is called Mimi."), M("assistant", "Nice."), M("user", "And in the branch?")] }); Assert.Contains("Mimi", f.ChatRequests[^1]); Assert.Equal(["user", "assistant"], engine.Store.Messages(conv).Select(m => m.Role));
    }

    [Fact]
    public void One_question_leaves_with_its_answer()
    {
        var file = Path.Combine(Path.GetTempPath(), "arct-" + Guid.NewGuid().ToString("N") + ".db"); try
        {
            using var store = new AIStore(file); var c = store.CreateConversation("x"); foreach (var (r, t) in new[] { ("user", "one"), ("assistant", "a1"), ("user", "two"), ("user", "three"), ("assistant", "a3") }) store.AddMessage(c, r, t);
            Assert.True(store.DeleteExchange(c, 3)); Assert.Equal(["two", "three", "a3"], store.Messages(c).Select(m => m.Text)); Assert.True(store.DeleteExchange(c, 1)); Assert.Equal(["two"], store.Messages(c).Select(m => m.Text)); Assert.False(store.DeleteExchange(c, 2)); Assert.False(store.DeleteExchange(c, 0)); Assert.Empty(store.Search("three"));
        }
        finally { foreach (var f in Directory.GetFiles(Path.GetTempPath(), Path.GetFileName(file) + "*")) File.Delete(f); }
    }

    [Theory]
    [InlineData("Café au lait", "cafe", 0, 0, 4), InlineData("It’s here", "it's", 0, 0, 4), InlineData("one One", "ONE", 1, 4, 3), InlineData("none", "x", 0, -1, 0), InlineData("a", "a", 5, -1, 0)]
    public void Words_are_found_in_a_chat(string text, string words, int from, int at, int length) { Assert.Equal(at, ChatFind.Next(text, words, from, out int n)); Assert.Equal(length, n); }
}
