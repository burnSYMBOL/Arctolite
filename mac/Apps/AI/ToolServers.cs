using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Arctolite.Core.Apps.AI;
using Arctolite.Services;

namespace Arctolite.UI.Apps.AI;

/// <summary>One tool server the person added: a web address, or the command of a program on this Mac.</summary>
public sealed class ToolServer
{
    public string Id { get; set; } = Guid.NewGuid().ToString("n")[..12];
    public string Name { get; set; } = "";
    public string Address { get; set; } = "";
    public string Command { get; set; } = "";
    public bool On { get; set; } = true;
    /// <summary>There's a token for it in the Keychain.</summary>
    public bool Token { get; set; }
    /// <summary>Tools that needn't ask any more, each with a fingerprint of what it said it does: one that changes asks again.</summary>
    public Dictionary<string, string> Allowed { get; set; } = [];
    /// <summary>Tools the person switched off.</summary>
    public List<string> Off { get; set; } = [];
    public bool Local => Command.Length > 0;
}

public sealed class ToolServerList
{
    /// <summary>The main switch. Off until the person turns it on.</summary>
    public bool On { get; set; }
    public List<ToolServer> Servers { get; set; } = [];
}

internal enum ToolAnswer { No, Once, Always }

/// <summary>
/// The tool servers (MCP) for the whole app: started only when a question may need them, ended after ten quiet minutes,
/// when they're switched off and with the window. Each use is asked about unless the person allowed that very tool.
/// </summary>
internal static class ToolServers
{
    const string Service = "Arctolite AI tool servers";
    static ToolServerList? _now; static readonly Dictionary<string, McpClient> Open = []; static readonly Dictionary<string, IReadOnlyList<OutsideTool>> Known = []; static readonly SemaphoreSlim One = new(1, 1); static DispatcherTimer? _rest;
    /// <summary>What went wrong with a server the last time, for its card.</summary>
    internal static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> Trouble = new();
    internal static ToolServerList Now => _now ??= Load();
    static ToolServerList Load() { var l = AppHost.Load<ToolServerList>(AIApp.Info, "servers.json"); l.Servers = (l.Servers ?? []).Where(s => s is not null && (s.Address?.Length > 0 || s.Command?.Length > 0)).ToList(); foreach (var s in l.Servers) { s.Allowed ??= []; s.Off ??= []; s.Name ??= ""; s.Address ??= ""; s.Command ??= ""; } return l; }
    internal static void Save() => AppHost.Save(AIApp.Info, Now, "servers.json");
    internal static void Forget() { CloseAll(); _now = null; Trouble.Clear(); }
    internal static bool Usable => Now.On && Now.Servers.Any(s => s.On);

    internal static string? Token(ToolServer s) => s.Token && Keychain.Get(Service, s.Id) is { } b ? Encoding.UTF8.GetString(b) : null;
    internal static bool SetToken(ToolServer s, string token) { if (token.Trim().Length == 0) { if (s.Token) Keychain.Delete(Service, s.Id); s.Token = false; return true; } return s.Token = Keychain.Set(Service, s.Id, Encoding.UTF8.GetBytes(token.Trim()), "Arctolite AI: " + s.Name); }
    internal static void Remove(ToolServer s) { SetToken(s, ""); Close(s.Id); Now.Servers.Remove(s); Trouble.TryRemove(s.Id, out _); Save(); }

    internal static string Print(OutsideTool t) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(t.Description + "\n" + t.Schema)))[..24];
    internal static bool IsAllowed(ToolServer s, OutsideTool t) => s.Allowed.TryGetValue(t.Name, out var p) && p == Print(t);

    /// <summary>The server's tools, starting it if need be.</summary>
    internal static async Task<IReadOnlyList<OutsideTool>> ToolsAsync(ToolServer s, CancellationToken ct)
    {
        await One.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            Rest(); lock (Open) if (Open.TryGetValue(s.Id, out var up) && up.Alive && Known.TryGetValue(s.Id, out var had)) return had; Close(s.Id);
            try { var c = await StartAsync(s, ct).ConfigureAwait(false); lock (Open) Open[s.Id] = c; var l = await c.ToolsAsync(ct).ConfigureAwait(false); lock (Open) Known[s.Id] = l; Trouble.TryRemove(s.Id, out _); return l; }
            catch (McpException e) { Trouble[s.Id] = e.Message; Close(s.Id); throw; } catch (OperationCanceledException) { Close(s.Id); throw; }
        }
        finally { One.Release(); }
    }
    static Task<McpClient> StartAsync(ToolServer s, CancellationToken ct)
    {
        if (s.Local) return McpClient.StartAsync(s.Name, s.Command, Path.Combine(AppHost.DataDir(AIApp.Info), "tool servers"), ct);
        if (AIApp.Settings.Offline) throw new McpException("Offline is on, so servers with an address aren't asked."); return AIApp.Engine.ToolServers is { } http ? McpClient.OpenAsync(s.Name, http, s.Address, Token(s), ct) : throw new McpException("This needs the real engine.");
    }

    internal static async Task<OutsideResult> CallAsync(ToolServer s, OutsideTool t, string args, CancellationToken ct)
    {
        await ToolsAsync(s, ct).ConfigureAwait(false); McpClient? c; lock (Open) Open.TryGetValue(s.Id, out c); if (c is null) throw new McpException(s.Name + " has stopped."); Rest();
        try { return await c.CallAsync(t.Name, args, ct).ConfigureAwait(false); } catch (McpException e) { if (!c.Alive) Trouble[s.Id] = e.Message; throw; }
    }

    static void Close(string id) { McpClient? c; lock (Open) { if (!Open.Remove(id, out c)) c = null; Known.Remove(id); } if (c is not null) _ = Task.Run(async () => await c.DisposeAsync()); }
    /// <summary>Ends every server (their programs too).</summary>
    internal static void CloseAll() { List<McpClient> l; lock (Open) { l = [.. Open.Values]; Open.Clear(); Known.Clear(); } if (l.Count > 0) try { Task.Run(() => Task.WhenAll(l.Select(c => c.DisposeAsync().AsTask()))).Wait(3000); } catch (AggregateException) { } }
    static void Rest() => Dispatcher.UIThread.Post(() => { if (_rest is null) { _rest = new DispatcherTimer { Interval = TimeSpan.FromMinutes(10) }; _rest.Tick += (_, _) => { _rest!.Stop(); _ = Task.Run(CloseAll); }; } _rest.Stop(); _rest.Start(); });
}

/// <summary>For one question: the tools of every server that's on, and the person's word before each use.</summary>
internal sealed class OutsideTools(Func<ToolServer, OutsideTool, string, CancellationToken, Task<ToolAnswer>> ask, Action<string> tell) : IOutsideTools
{
    readonly Dictionary<string, ToolServer> _by = [];
    public async Task<IReadOnlyList<OutsideTool>> ListAsync(CancellationToken ct)
    {
        var l = new List<OutsideTool>(); foreach (var s in ToolServers.Now.Servers.Where(s => s.On).ToList()) { try { l.AddRange((await ToolServers.ToolsAsync(s, ct).ConfigureAwait(false)).Where(t => !s.Off.Contains(t.Name)).Select(t => t with { Server = s.Name })); _by[s.Name] = s; } catch (McpException e) { tell(e.Message); } } return l;
    }
    public async Task<OutsideResult> CallAsync(OutsideTool t, string args, CancellationToken ct)
    {
        if (!_by.TryGetValue(t.Server, out var s)) return new("", Refused: true);
        if (!ToolServers.IsAllowed(s, t)) { var a = await ask(s, t, args, ct).ConfigureAwait(false); if (a == ToolAnswer.No) return new("", Refused: true); if (a == ToolAnswer.Always) { s.Allowed[t.Name] = ToolServers.Print(t); ToolServers.Save(); } }
        return await ToolServers.CallAsync(s, t, args, ct).ConfigureAwait(false);
    }

    /// <summary>The arguments as lines people can read.</summary>
    internal static string Readable(string args)
    {
        try { using var d = JsonDocument.Parse(args); var sb = new StringBuilder(); foreach (var p in d.RootElement.EnumerateObject()) sb.Append(p.Name).Append(": ").Append(p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString() : p.Value.GetRawText()).Append('\n'); return sb.Length == 0 ? "Nothing" : sb.ToString().TrimEnd(); } catch (JsonException) { return args; }
    }
}
