using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Arctolite.Core.Apps.AI;

// Catalog models on this machine, one after another:
//   AI_MODELS=catalog AI_CATALOG=smollm2-1.7b,granite3.3-2b,… dotnet run --project tools/AIHarness -c Release -- <data folder>
// For each: (1) a plain question (the chat template), (2) a follow-up in the same conversation (history in the
// template), (3) a question answered from a built-in tool's result (the date tool's countdown isn't used: it's instant;
// the country tool feeds the model a source), (4) native function calling through llama-server's OpenAI API
// (tools=[…] → tool_calls), which is what the catalog's ToolCalling says. Prints a PASS/FAIL table at the end.
static class CatalogChecks
{
    sealed record Result(string Key, string Check, bool Ok, string Note);

    public static async Task RunAsync(string dataDir, IEnumerable<string> keys)
    {
        var results = new List<Result>();
        foreach (var key in keys)
        {
            var m = ModelCatalog.Find(key);
            if (m is null) { Console.WriteLine($"  unknown model {key}"); continue; }
            Console.WriteLine($"\n################ {m.Name} ({key}) — {m.File.Size / 1e9:F2} GB, needs {m.RamBytes / 1e9:F1} GB, tools {m.Tools}{(m.ChatOnly ? ", chat only" : "")}");
            var s = new AISettings { ModelKey = key, SuggestFollowUps = false, BatterySaver = BatteryMode.Off, PreloadOnOpen = false, LocalApi = true, LocalApiPort = 8791, WebSearchByDefault = false };
            await using var e = new AIEngine(dataDir, s);
            if (!e.IsModelInstalled(key))
            {
                Console.WriteLine("  downloading…");
                await e.DownloadModelAsync(key, false, null, CancellationToken.None);
            }
            if (!e.IsInstalled) await e.InstallAndStartAsync(null, CancellationToken.None);
            var load = Stopwatch.StartNew();
            try { await e.StartAsync(CancellationToken.None); }
            catch (Exception ex) { results.Add(new(key, "load", false, ex.Message)); Console.WriteLine("  LOAD FAILED: " + ex.Message); continue; }
            Console.WriteLine($"  loaded in {load.Elapsed.TotalSeconds:F1} s");

            // 1. Plain question.
            var (conv, a1, tps) = await Ask(e, 0, "In one or two sentences: why is the sky blue?", new AskOptions(false));
            results.Add(new(key, "chat", Has(a1, "scatter", "Rayleigh", "wavelength", "blue light"), $"{tps:F1} tok/s"));
            // 2. Follow-up (the template must carry the history).
            var (_, a2, _) = await Ask(e, conv, "Say that again in exactly five words.", new AskOptions(false));
            results.Add(new(key, "follow-up", a2.Trim().Length is > 0 and < 200 && !a2.Contains("<|") && !a2.Contains("[INST]"), Clip(a2)));
            // 3. A built-in tool's result as a source (country facts, offline data).
            var (_, a3, _) = await Ask(e, 0, "What is the capital of Australia and what currency does it use?", new AskOptions(false));
            results.Add(new(key, "tool source", Has(a3, "Canberra") && Has(a3, "dollar", "AUD") && !a3.Contains("BEGIN SOURCE", StringComparison.Ordinal) && !a3.Contains("END SOURCE", StringComparison.Ordinal), Clip(a3)));
            // 4. Native function calling.
            var (ok4, note4) = await FunctionCall(e);
            results.Add(new(key, "function call", ok4, note4));
        }
        Console.WriteLine("\n==== Catalog summary");
        foreach (var r in results) Console.WriteLine($"{(r.Ok ? "PASS" : "FAIL")} {r.Key,-22} {r.Check,-14} {r.Note}");
    }

    static bool Has(string text, params string[] any) => any.Any(a => text.Contains(a, StringComparison.OrdinalIgnoreCase));
    static string Clip(string s) { s = s.Replace("\n", " ").Trim(); return s.Length > 110 ? s[..110] + "…" : s; }

    static async Task<(long Conv, string Answer, double Tps)> Ask(AIEngine e, long conversation, string question, AskOptions options)
    {
        Console.WriteLine($"\n  === Q: {question}");
        long id = conversation;
        void Created(long c) => id = c;
        e.ConversationCreated += Created;
        var sb = new StringBuilder();
        var t = Stopwatch.StartNew();
        await foreach (var ev in e.AskAsync(conversation, question, options, CancellationToken.None))
        {
            switch (ev)
            {
                case AIToolResult tr: Console.WriteLine($"  [tool {tr.Output.ToolKey}{(tr.Output.Instant ? ", instant" : "")}] {tr.Output.Text.Replace("\n", " ⏎ ")[..Math.Min(160, tr.Output.Text.Length)]}"); if (tr.Output.Instant) sb.Append(tr.Output.Markdown ?? tr.Output.Text); break;
                case AIThinking: break;
                case AIToken tok: sb.Append(tok.Text); Console.Write(tok.Text); break;
                case AIDone d: Console.WriteLine($"\n  [{t.Elapsed.TotalSeconds,5:F2}s] done: prompt {d.PromptTokens}, answer {d.AnswerTokens} tokens"); break;
                case AIFailed f: Console.WriteLine($"\n  FAILED: {f.Message}"); break;
            }
        }
        e.ConversationCreated -= Created;
        return (id, sb.ToString(), e.LastAnswerStats?.TokensPerSecond ?? 0);
    }

    /// <summary>One OpenAI-style request with a weather function; passes when the model calls it with a city.</summary>
    static async Task<(bool, string)> FunctionCall(AIEngine e)
    {
        if (e.LocalApiAddress is not { } api) return (false, "no local API");
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
        var body = new
        {
            model = "local",
            messages = new object[] { new { role = "user", content = "What's the weather like in Paris right now? Use the tool." } },
            tools = new object[]
            {
                new
                {
                    type = "function",
                    function = new
                    {
                        name = "get_weather", description = "Current weather for a city",
                        parameters = new { type = "object", properties = new { city = new { type = "string", description = "City name" } }, required = new[] { "city" } },
                    },
                },
            },
            max_tokens = 400, temperature = 0,
        };
        using var req = new HttpRequestMessage(HttpMethod.Post, api + "/chat/completions") { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", e.LocalApiKey);
        try
        {
            using var resp = await http.SendAsync(req);
            var json = await resp.Content.ReadAsStringAsync();
            if (!resp.IsSuccessStatusCode) return (false, $"HTTP {(int)resp.StatusCode}: {Clip(json)}");
            using var doc = JsonDocument.Parse(json);
            var msg = doc.RootElement.GetProperty("choices")[0].GetProperty("message");
            if (msg.TryGetProperty("tool_calls", out var calls) && calls.ValueKind == JsonValueKind.Array && calls.GetArrayLength() > 0)
            {
                var f = calls[0].GetProperty("function");
                var args = f.GetProperty("arguments").GetString() ?? "";
                return (f.GetProperty("name").GetString() == "get_weather" && args.Contains("Paris", StringComparison.OrdinalIgnoreCase), $"{f.GetProperty("name").GetString()}({args})");
            }
            return (false, "no tool call: " + Clip(msg.TryGetProperty("content", out var c) ? c.GetString() ?? "" : ""));
        }
        catch (Exception ex) { return (false, ex.GetType().Name + ": " + ex.Message); }
    }
}
