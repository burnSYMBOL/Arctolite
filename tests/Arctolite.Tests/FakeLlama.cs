using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Arctolite.Core.Apps.AI;

namespace Arctolite.Tests;

/// <summary>
/// A stand-in for llama-server, so the engine's answer path (gates, status, saving, cancellation) runs in tests: the
/// "llama-server" the engine starts is a script that just sleeps, and this class answers its HTTP API on the fixed
/// local-API port the settings give it (/health, /tokenize, /v1/chat/completions as an SSE stream). Unix only.
/// </summary>
sealed class FakeLlama : IAsyncDisposable
{
    public static bool Supported => !OperatingSystem.IsWindows();

    readonly TcpListener _listener;
    readonly CancellationTokenSource _stop = new();
    public string DataDir { get; }
    public int Port { get; }
    /// <summary>Each chat request's JSON body, in order.</summary>
    public List<string> ChatRequests { get; } = new();
    /// <summary>What a chat request streams back: SSE data payloads (see <see cref="Text"/>, <see cref="Thinking"/>, <see cref="Finish"/>).</summary>
    public Func<string, CancellationToken, IAsyncEnumerable<string>> Chat { get; set; } = (_, _) => Lines(Text("Hello there, this is a fine answer."), Finish("stop", 10, 8));

    /// <summary>The engine's warm-up requests (system prompt + empty question, one token), in order.</summary>
    public List<string> WarmUps { get; } = new();
    /// <summary>Slot actions asked for ("save prefix-….bin", "restore …"); answered 404 unless <see cref="SlotFiles"/> is on.</summary>
    public List<string> SlotActions { get; } = new();
    /// <summary>Answer slot save/restore like llama-server with --slot-save-path (files remembered in memory).</summary>
    public bool SlotFiles { get; set; }
    readonly HashSet<string> _saved = new();

    static bool IsWarmUp(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var r = doc.RootElement;
        if (!r.TryGetProperty("max_tokens", out var mt) || mt.GetInt32() != 1) return false;
        var msgs = r.GetProperty("messages");
        return msgs.GetArrayLength() == 2 && msgs[1].GetProperty("content").ValueKind == JsonValueKind.String && msgs[1].GetProperty("content").GetString() == "";
    }

    /// <summary>While true, /health answers 503 ("loading model"), as llama-server does while it loads.</summary>
    public volatile bool Loading;

    /// <summary>When set, a chat request whose messages measure more tokens than this is refused with HTTP 400 (as llama-server does when the prompt overflows the context).</summary>
    public int? ContextLimit { get; set; }

    public FakeLlama(params string[] models)
    {
        DataDir = Path.Combine(Path.GetTempPath(), "arct-fake-" + Guid.NewGuid().ToString("N"));
        var rt = AIDownloads.RuntimeFor(false)!;
        var dir = AIDownloads.RuntimeDir(DataDir, rt);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, ".complete"), "");
        var exe = AIDownloads.ServerExe(dir);
        File.WriteAllText(exe, "#!/bin/sh\nexec sleep 600\n");
        File.SetUnixFileMode(exe, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        foreach (var key in models.Length == 0 ? new[] { "gemma3-1b" } : models)
        {
            var path = AIEngine.ModelFile(DataDir, ModelCatalog.Find(key)!);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "gguf");
        }
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _ = Task.Run(AcceptLoop);
    }

    /// <summary>Settings that make the engine use this server (and nothing that needs a real one).</summary>
    public AISettings Settings(string model = "gemma3-1b") => new()
    {
        ModelKey = model, LocalApi = true, LocalApiPort = Port, SuggestFollowUps = false, BatterySaver = BatteryMode.Off, PreloadOnOpen = false,
    };

    public static string Text(string t) => JsonSerializer.Serialize(new { choices = new[] { new { delta = new { content = t } } } });
    public static string Thinking(string t) => JsonSerializer.Serialize(new { choices = new[] { new { delta = new { reasoning_content = t } } } });
    public static string Finish(string reason, int prompt, int answer) =>
        JsonSerializer.Serialize(new { choices = new[] { new { delta = new { }, finish_reason = reason } }, usage = new { prompt_tokens = prompt, completion_tokens = answer } });

    public static async IAsyncEnumerable<string> Lines(params string[] lines)
    {
        foreach (var l in lines) { await Task.Yield(); yield return l; }
    }

    /// <summary>Streams <paramref name="count"/> words, one every <paramref name="delayMs"/> ms (for stopping mid-answer).</summary>
    public static async IAsyncEnumerable<string> Slow(int count, int delayMs, [EnumeratorCancellation] CancellationToken ct = default)
    {
        for (int i = 0; i < count; i++)
        {
            await Task.Delay(delayMs, ct);
            yield return Text($"word{i} ");
        }
        yield return Finish("stop", 10, count);
    }

    async Task AcceptLoop()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await _listener.AcceptTcpClientAsync(_stop.Token); }
            catch (Exception) { return; }
            _ = Task.Run(() => Serve(client));
        }
    }

    async Task Serve(TcpClient client)
    {
        using var owned = client;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        try
        {
            var stream = client.GetStream();
            var head = new StringBuilder();
            var one = new byte[1];
            while (!head.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal))
            {
                if (await stream.ReadAsync(one, cts.Token) == 0) return;
                head.Append((char)one[0]);
            }
            var lines = head.ToString().Split("\r\n");
            var path = lines[0].Split(' ')[1];
            int length = lines.Where(l => l.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)).Select(l => int.Parse(l[15..].Trim())).FirstOrDefault();
            var body = new byte[length];
            int read = 0;
            while (read < length) { int n = await stream.ReadAsync(body.AsMemory(read), cts.Token); if (n == 0) return; read += n; }
            var json = Encoding.UTF8.GetString(body);
            async Task Write(string s) => await stream.WriteAsync(Encoding.UTF8.GetBytes(s), cts.Token);
            if (path.StartsWith("/health") && Loading)
                await Write("HTTP/1.1 503 Service Unavailable\r\nContent-Type: application/json\r\nContent-Length: 2\r\nConnection: close\r\n\r\n{}");
            else if (path.StartsWith("/health"))
                await Write("HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: 15\r\nConnection: close\r\n\r\n{\"status\":\"ok\"}");
            else if (path.StartsWith("/tokenize"))
            {
                using var doc = JsonDocument.Parse(json);
                int n = Math.Max(1, AIText.EstimateTokens(doc.RootElement.GetProperty("content").GetString()));
                var resp = "{\"tokens\":[" + string.Join(",", Enumerable.Repeat("1", n)) + "]}";
                await Write($"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {Encoding.UTF8.GetByteCount(resp)}\r\nConnection: close\r\n\r\n{resp}");
            }
            else if (path.StartsWith("/v1/chat/completions"))
            {
                // 3.19: the engine's one-token warm-up of the fixed system prompt is kept apart from the real requests.
                if (IsWarmUp(json)) lock (WarmUps) WarmUps.Add(json);
                else lock (ChatRequests) ChatRequests.Add(json);
                if (ContextLimit is int max)
                {
                    using var doc = JsonDocument.Parse(json);
                    int tokens = doc.RootElement.GetProperty("messages").EnumerateArray().Sum(m => m.GetProperty("content").ValueKind == JsonValueKind.String ? AIText.EstimateTokens(m.GetProperty("content").GetString()) : 0);
                    if (tokens > max)
                    {
                        var err = "{\"error\":{\"code\":400,\"message\":\"the request exceeds the available context size\",\"type\":\"exceed_context_size_error\"}}";
                        await Write($"HTTP/1.1 400 Bad Request\r\nContent-Type: application/json\r\nContent-Length: {Encoding.UTF8.GetByteCount(err)}\r\nConnection: close\r\n\r\n{err}");
                        return;
                    }
                }
                await Write("HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nConnection: close\r\n\r\n");
                // The client going away (Stop) ends the stream.
                _ = Task.Run(async () => { try { while (await stream.ReadAsync(one, cts.Token) > 0) { } } catch (Exception) { } cts.Cancel(); });
                await foreach (var data in Chat(json, cts.Token).WithCancellation(cts.Token))
                    await Write("data: " + data + "\n\n");
                await Write("data: [DONE]\n\n");
            }
            else if (path.StartsWith("/slots/0?action="))
            {
                var action = path["/slots/0?action=".Length..];
                using var doc = JsonDocument.Parse(json);
                var file = doc.RootElement.GetProperty("filename").GetString()!;
                lock (SlotActions) SlotActions.Add(action + " " + file);
                bool ok = SlotFiles && (action == "save" || _saved.Contains(file));
                if (ok && action == "save")
                {
                    _saved.Add(file);
                    // llama-server writes the file into its --slot-save-path folder (the engine's prompt-cache).
                    var folder = Path.Combine(DataDir, "prompt-cache");
                    Directory.CreateDirectory(folder);
                    File.WriteAllText(Path.Combine(folder, file), "slot");
                }
                var resp = action == "save" ? "{\"id_slot\":0,\"filename\":\"" + file + "\",\"n_saved\":120,\"n_written\":1000,\"timings\":{\"save_ms\":3.5}}"
                    : "{\"id_slot\":0,\"filename\":\"" + file + "\",\"n_restored\":120,\"n_read\":1000,\"timings\":{\"restore_ms\":2.5}}";
                if (ok) await Write($"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {Encoding.UTF8.GetByteCount(resp)}\r\nConnection: close\r\n\r\n{resp}");
                else await Write("HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
            }
            else await Write("HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
        }
        catch (Exception) { }
    }

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        _listener.Stop();
        await Task.Yield();
        try { Directory.Delete(DataDir, true); } catch (Exception) { }
    }
}
