using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Arctolite.Core.Apps.AI;

/// <summary>What a tool server said was wrong, in words for people.</summary>
public sealed class McpException(string message) : IOException(message);

/// <summary>
/// Talks to one tool server (Model Context Protocol): a web address, or a local program over its input and output. It only
/// asks for the list of tools and uses them; what a server asks of us (files, the model, questions) is always refused.
/// </summary>
public sealed class McpClient : IAsyncDisposable
{
    public const string Protocol = "2025-06-18"; const int MostText = 4 << 20;
    readonly HttpClient? _http; readonly Uri? _url; readonly string? _token; string? _session, _version; readonly Process? _p; readonly SemaphoreSlim _one = new(1, 1); int _id; readonly StringBuilder _said = new(); bool _off;
    /// <summary>The name it gives itself.</summary>
    public string Name { get; private set; } = "";
    public string Server { get; }
    public bool Alive => !_off && (_p is null || !_p.HasExited);

    McpClient(string server, HttpClient http, Uri url, string? token) { Server = server; _http = http; _url = url; _token = token; }
    McpClient(string server, Process p) { Server = server; _p = p; }

    /// <summary>A server on the web or in the home network. Unencrypted addresses only in one's own network.</summary>
    public static async Task<McpClient> OpenAsync(string server, HttpClient http, string address, string? token, CancellationToken ct)
    {
        if (AddressProblem(address) is { } bad) throw new McpException(bad); var c = new McpClient(server, http, new Uri(address.Trim()), string.IsNullOrWhiteSpace(token) ? null : token.Trim());
        try { await c.HelloAsync(ct).ConfigureAwait(false); return c; } catch { await c.DisposeAsync().ConfigureAwait(false); throw; }
    }

    public static string? AddressProblem(string address)
    {
        if (!Uri.TryCreate(address.Trim(), UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https") || u.Host.Length == 0) return "Enter an address that starts with https:// or http://."; if (u.UserInfo.Length > 0) return "Leave the name and password out of the address.";
        bool near = u.IsLoopback || u.Host.EndsWith(".local", StringComparison.OrdinalIgnoreCase) || !u.Host.Contains('.') || System.Net.IPAddress.TryParse(u.Host.Trim('[', ']'), out var ip) && ip.GetAddressBytes() is [10, ..] or [192, 168, ..] or [172, >= 16 and <= 31, ..] or [169, 254, ..];
        return u.Scheme == "http" && !near ? "Outside your own network the address must start with https://, so nobody can read along." : null;
    }

    /// <summary>The words of a command as typed: quotes and \ keep blanks together. Nothing else is special, and no shell reads it.</summary>
    public static IReadOnlyList<string> Words(string line)
    {
        var l = new List<string>(); var w = new StringBuilder(); char q = '\0'; bool any = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i]; if (q == '\0' && c is '"' or '\'' && q == '\0') { q = c; any = true; } else if (q != '\0' && c == q) q = '\0'; else if (c == '\\' && q != '\'' && i + 1 < line.Length && line[i + 1] is '"' or '\'' or '\\' or ' ' && q != '\'') { w.Append(line[++i]); any = true; }
            else if (q == '\0' && char.IsWhiteSpace(c)) { if (any || w.Length > 0) l.Add(w.ToString()); w.Clear(); any = false; } else w.Append(c);
        }
        if (any || w.Length > 0) l.Add(w.ToString()); return l;
    }

    static readonly string[] Places = ["/opt/homebrew/bin", "/usr/local/bin", "/usr/bin", "/bin", "/usr/sbin", "/sbin"];
    /// <summary>Where the program is; null when there's none.</summary>
    public static string? Find(string program) => program.StartsWith('~') ? Find(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + program[1..]) : program.Contains('/') ? File.Exists(program) ? Path.GetFullPath(program) : null : Places.Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local/bin")).Select(d => Path.Combine(d, program)).FirstOrDefault(File.Exists);

    /// <summary>Starts the program exactly as typed, without a shell.</summary>
    public static async Task<McpClient> StartAsync(string server, string command, string folder, CancellationToken ct)
    {
        var w = Words(command); if (w.Count == 0) throw new McpException("Enter the program to start."); if (Find(w[0]) is not { } exe) throw new McpException($"There's no program “{w[0]}” on this Mac.");
        Directory.CreateDirectory(folder); var i = new ProcessStartInfo(exe) { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, WorkingDirectory = folder, StandardOutputEncoding = Encoding.UTF8, StandardInputEncoding = new UTF8Encoding(false) }; foreach (var a in w.Skip(1)) i.ArgumentList.Add(a);
        i.Environment["PATH"] = string.Join(':', Places.Append(Path.GetDirectoryName(exe)!).Distinct()); foreach (var k in i.Environment.Keys.Where(k => k.StartsWith("ARCTOLITE", StringComparison.Ordinal) || k.StartsWith("DYLD_", StringComparison.Ordinal) || k.StartsWith("DOTNET_", StringComparison.Ordinal)).ToList()) i.Environment.Remove(k);
        Process p; try { p = Process.Start(i)!; } catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { throw new McpException($"“{w[0]}” can't be started: {e.Message}"); }
        var c = new McpClient(server, p); p.ErrorDataReceived += (_, e) => { lock (c._said) if (e.Data is { } t && c._said.Length < 2000) c._said.AppendLine(t); }; p.BeginErrorReadLine();
        try { await c.HelloAsync(ct).ConfigureAwait(false); return c; } catch { await c.DisposeAsync().ConfigureAwait(false); throw; }
    }

    async Task HelloAsync(CancellationToken ct)
    {
        var r = await AskAsync("initialize", new() { ["protocolVersion"] = Protocol, ["capabilities"] = new JsonObject(), ["clientInfo"] = new JsonObject { ["name"] = "Arctolite AI", ["version"] = "1.2" } }, TimeSpan.FromSeconds(_p is null ? 20 : 60), ct).ConfigureAwait(false);
        _version = Text(r, "protocolVersion") is { Length: > 0 and < 30 } v ? v : Protocol; Name = r.TryGetProperty("serverInfo", out var i) ? Text(i, "title") is { Length: > 0 } t ? t : Text(i, "name") : ""; await SendAsync(new() { ["jsonrpc"] = "2.0", ["method"] = "notifications/initialized" }, null, TimeSpan.FromSeconds(15), ct).ConfigureAwait(false);
    }

    static string Text(JsonElement e, string n) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";

    public async Task<IReadOnlyList<OutsideTool>> ToolsAsync(CancellationToken ct)
    {
        var l = new List<OutsideTool>(); string? next = null;
        for (int page = 0; page < 10 && l.Count < 300; page++)
        {
            var r = await AskAsync("tools/list", next is null ? [] : new() { ["cursor"] = next }, TimeSpan.FromSeconds(25), ct).ConfigureAwait(false);
            if (r.TryGetProperty("tools", out var a) && a.ValueKind == JsonValueKind.Array) foreach (var t in a.EnumerateArray()) if (Text(t, "name") is { Length: > 0 and <= 128 } n && !n.Any(char.IsControl)) l.Add(new(Server, n, Text(t, "description") is { Length: > 0 } d ? d.Length > 4000 ? d[..4000] : d : Text(t, "title"), t.TryGetProperty("inputSchema", out var s) && s.ValueKind == JsonValueKind.Object ? s.GetRawText() : "{\"type\":\"object\"}") { ReadsOnly = t.TryGetProperty("annotations", out var h) && h.ValueKind == JsonValueKind.Object && h.TryGetProperty("readOnlyHint", out var o) && o.ValueKind == JsonValueKind.True });
            next = Text(r, "nextCursor"); if (next.Length == 0) break;
        }
        return l;
    }

    public async Task<OutsideResult> CallAsync(string tool, string arguments, CancellationToken ct)
    {
        var r = await AskAsync("tools/call", new() { ["name"] = tool, ["arguments"] = JsonNode.Parse(arguments) as JsonObject ?? [] }, TimeSpan.FromMinutes(3), ct).ConfigureAwait(false); var sb = new StringBuilder();
        if (r.TryGetProperty("content", out var a) && a.ValueKind == JsonValueKind.Array) foreach (var c in a.EnumerateArray())
        {
            var kind = Text(c, "type"); if (sb.Length > 0) sb.Append('\n');
            sb.Append(kind switch { "text" => Text(c, "text"), "resource" when c.TryGetProperty("resource", out var x) => Text(x, "text") is { Length: > 0 } t ? t : "[a file: " + Text(x, "uri") + "]", "resource_link" => "[a link: " + Text(c, "name") + " " + Text(c, "uri") + "]", "image" => "[a picture]", "audio" => "[a sound]", _ => "" });
        }
        if (sb.Length == 0 && r.TryGetProperty("structuredContent", out var sc)) sb.Append(sc.GetRawText()); return new(sb.Length > 200_000 ? sb.ToString(0, 200_000) : sb.ToString(), r.TryGetProperty("isError", out var e) && e.ValueKind == JsonValueKind.True);
    }

    async Task<JsonElement> AskAsync(string method, JsonObject args, TimeSpan most, CancellationToken ct)
    {
        int id = Interlocked.Increment(ref _id); var m = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method, ["params"] = args };
        if (await SendAsync(m, id, most, ct).ConfigureAwait(false) is not { } r) throw new McpException($"{Server} gave no answer."); if (r.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.Object) throw new McpException($"{Server} said: {(Text(e, "message") is { Length: > 0 } t ? t.Length > 300 ? t[..300] + "…" : t : "that didn't work")}"); return r.TryGetProperty("result", out var o) ? o : default;
    }

    async Task<JsonElement?> SendAsync(JsonObject m, int? id, TimeSpan most, CancellationToken ct)
    {
        await _one.WaitAsync(ct).ConfigureAwait(false); using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct); limit.CancelAfter(most);
        try { return _p is null ? await PostAsync(m.ToJsonString(), id, limit.Token).ConfigureAwait(false) : await PipeAsync(m.ToJsonString(), id, limit.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { _off = _p is not null; throw new McpException($"{Server} didn't answer in time."); }
        catch (OperationCanceledException) { if (_p is not null) _off = true; throw; } // half an answer may still come: a new start is cleaner
        catch (HttpRequestException e) { throw new McpException(e.Message.Contains("offline") ? e.Message : $"{Server} can't be reached."); }
        catch (Exception e) when (e is JsonException) { throw new McpException($"{Server} answered with something that isn't a tool server's answer."); }
        catch (Exception e) when (e is IOException and not McpException or ObjectDisposedException or InvalidOperationException) { _off = _p is not null; throw new McpException(Gone()); }
        finally { _one.Release(); }
    }

    string Gone() { string s; lock (_said) s = _said.ToString().Trim(); s = s.Split('\n').LastOrDefault()?.Trim() ?? ""; return _p is null ? $"{Server} broke off." : $"{Server} has stopped{(s.Length > 0 ? ": " + (s.Length > 200 ? s[..200] + "…" : s) : ".")}"; }

    /// <summary>The answer to our question, if this is it. A question of theirs is refused.</summary>
    static JsonElement? Mine(string json, int? id, out string? refuse)
    {
        refuse = null; using var d = JsonDocument.Parse(json); var r = d.RootElement; if (r.ValueKind != JsonValueKind.Object) return null; bool has = r.TryGetProperty("id", out var i);
        if (r.TryGetProperty("method", out var q)) { if (has) refuse = q.GetString() == "ping" ? $"{{\"jsonrpc\":\"2.0\",\"id\":{i.GetRawText()},\"result\":{{}}}}" : $"{{\"jsonrpc\":\"2.0\",\"id\":{i.GetRawText()},\"error\":{{\"code\":-32601,\"message\":\"Not offered\"}}}}"; return null; }
        return has && id is { } n && (i.ValueKind == JsonValueKind.Number && i.TryGetInt32(out var x) && x == n || i.ValueKind == JsonValueKind.String && i.GetString() == n.ToString()) ? r.Clone() : null;
    }

    async Task<JsonElement?> PipeAsync(string json, int? id, CancellationToken ct)
    {
        if (_p!.HasExited) throw new McpException(Gone()); await _p.StandardInput.WriteLineAsync(json.AsMemory(), ct).ConfigureAwait(false); await _p.StandardInput.FlushAsync(ct).ConfigureAwait(false); if (id is null) return null;
        for (; ; )
        {
            var l = await LineAsync(_p.StandardOutput, ct).ConfigureAwait(false); if (l is null) { _off = true; throw new McpException(Gone()); } if (l.Length == 0 || l[0] != '{') continue; // programs also chat on their output
            JsonElement? r; string? no; try { r = Mine(l, id, out no); } catch (JsonException) { continue; }
            if (no is not null) { await _p.StandardInput.WriteLineAsync(no.AsMemory(), ct).ConfigureAwait(false); await _p.StandardInput.FlushAsync(ct).ConfigureAwait(false); } if (r is not null) return r;
        }
    }
    static async Task<string?> LineAsync(StreamReader r, CancellationToken ct) { var l = await r.ReadLineAsync(ct).ConfigureAwait(false); return l is { Length: > MostText } ? throw new McpException("The answer is too long.") : l; }

    async Task<JsonElement?> PostAsync(string json, int? id, CancellationToken ct)
    {
        var at = _url!; for (int hop = 0; ; hop++) { using var r = await SendAsync(json, at, ct).ConfigureAwait(false); if (Leads(r, at, hop) is not { } next) return await ReadAsync(r, id, ct).ConfigureAwait(false); at = next; }
    }
    /// <summary>For tool servers: never goes where an answer points to by itself (a question and its token would go along), and keeps no cookies.</summary>
    public static SocketsHttpHandler Handler() => new() { AllowAutoRedirect = false, UseCookies = false, ConnectTimeout = TimeSpan.FromSeconds(15) };
    /// <summary>Where an answer points to, when that is the same server (scheme, host and port) and asks for the same question again ("/mcp" → "/mcp/"). Anywhere else isn't asked: it's told.</summary>
    Uri? Leads(HttpResponseMessage r, Uri at, int hop)
    {
        bool Same(Uri u) => u.Scheme == _url!.Scheme && u.Host == _url.Host && u.Port == _url.Port; McpException Away(string to) => new($"{Server} leads to another address ({to}). Nothing was sent there. Enter that one if you trust it.");
        if (r.RequestMessage?.RequestUri is { } went && !Same(went)) throw new McpException($"{Server} leads to another address ({went.Host}). Enter that one if you trust it."); if ((int)r.StatusCode is < 300 or > 399) return null; if (r.Headers.Location is not { } l) throw new McpException($"{Server} didn't answer as expected ({(int)r.StatusCode}).");
        var to = l.IsAbsoluteUri ? l : new Uri(at, l); if (!Same(to)) throw Away(to.Scheme + "://" + to.Authority); if ((int)r.StatusCode is not (307 or 308) || hop > 2) throw Away(to.AbsolutePath); return new UriBuilder(to) { UserName = "", Password = "" }.Uri;
    }
    async Task<HttpResponseMessage> SendAsync(string json, Uri at, CancellationToken ct)
    {
        using var q = NetworkLogHandler.Tag(new HttpRequestMessage(HttpMethod.Post, at) { Content = new StringContent(json, Encoding.UTF8, "application/json") }, "tool server"); q.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json")); q.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream")); q.Headers.TryAddWithoutValidation("User-Agent", "ArctoliteAI/1.2");
        if (_token is not null) q.Headers.TryAddWithoutValidation("Authorization", "Bearer " + _token); if (_session is not null) q.Headers.TryAddWithoutValidation("Mcp-Session-Id", _session); if (_version is not null) q.Headers.TryAddWithoutValidation("MCP-Protocol-Version", _version);
        return await _http!.SendAsync(q, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
    }
    async Task<JsonElement?> ReadAsync(HttpResponseMessage r, int? id, CancellationToken ct)
    {
        if (r.Headers.TryGetValues("Mcp-Session-Id", out var s)) _session = s.First(); int code = (int)r.StatusCode;
        if (code is 401 or 403) throw new McpException($"{Server} wants a token, or doesn't accept this one."); if (code == 404 && _session is not null) { _off = true; throw new McpException($"{Server} has forgotten this connection. Try again."); } if (!r.IsSuccessStatusCode) throw new McpException($"{Server} didn't answer as expected ({code})."); if (id is null) return null;
        using var read = new StreamReader(await r.Content.ReadAsStreamAsync(ct).ConfigureAwait(false), Encoding.UTF8);
        if (r.Content.Headers.ContentType?.MediaType != "text/event-stream") { var b = new char[1 << 14]; var all = new StringBuilder(); int n; while ((n = await read.ReadAsync(b, ct).ConfigureAwait(false)) > 0) { all.Append(b, 0, n); if (all.Length > MostText) throw new McpException("The answer is too long."); } return Mine(all.ToString(), id, out _); }
        var data = new StringBuilder(); for (; ; )
        {
            var l = await LineAsync(read, ct).ConfigureAwait(false); if (l is { Length: > 0 }) { if (l.StartsWith("data:", StringComparison.Ordinal)) { if (data.Length > 0) data.Append('\n'); data.Append(l.AsSpan(5).TrimStart()); if (data.Length > MostText) throw new McpException("The answer is too long."); } continue; }
            if (data.Length > 0) { var mine = Mine(data.ToString(), id, out _); data.Clear(); if (mine is not null) return mine; } if (l is null) return null;
        }
    }

    public async ValueTask DisposeAsync()
    {
        _off = true; if (_p is null) return;
        try { _p.StandardInput.Close(); } catch (Exception e) when (e is IOException or InvalidOperationException) { } try { using var c = new CancellationTokenSource(1500); await _p.WaitForExitAsync(c.Token).ConfigureAwait(false); } catch (OperationCanceledException) { try { _p.Kill(entireProcessTree: true); } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { } } _p.Dispose();
    }
}
