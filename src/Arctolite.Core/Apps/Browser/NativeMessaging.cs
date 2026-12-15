using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Arctolite.Core.Apps.Browser;

/// <summary>
/// Chrome's native messaging (an extension talking to a Windows app over stdin/stdout), re-implemented by Arctolite for
/// extensions in its WebView2 browser: WebView2 has no documented support for it, so Arctolite finds the host the same
/// way Chrome does (the registry), checks the same rule (the host's allowed_origins must list the extension) and speaks
/// the same protocol (4-byte length + UTF-8 JSON). The rules are here, without Windows APIs, so they're unit-tested.
/// </summary>
public static class NativeMessaging
{
    /// <summary>Chrome's limit for one message from the host to the extension.</summary>
    public const int MaxFromHost = 1024 * 1024;
    /// <summary>Our limit for one message to the host (Chrome allows more; nothing sensible needs it).</summary>
    public const int MaxToHost = 64 * 1024 * 1024;

    /// <summary>Host names: lowercase letters, digits, underscores and dots (Chrome's rule), not starting or ending with a dot.</summary>
    public static bool IsValidHostName(string? name) =>
        name is { Length: > 0 and <= 256 } && Regex.IsMatch(name, @"^[a-z0-9_]+(\.[a-z0-9_]+)*$");

    /// <summary>
    /// Registry keys (under HKCU first, then HKLM) whose default value is the host's manifest path: Chrome's own, then
    /// Edge's and Chromium's, so a host registered for any of them is found.
    /// </summary>
    public static IReadOnlyList<string> RegistryKeys(string host) => new[]
    {
        $@"SOFTWARE\Google\Chrome\NativeMessagingHosts\{host}",
        $@"SOFTWARE\Microsoft\Edge\NativeMessagingHosts\{host}",
        $@"SOFTWARE\Chromium\NativeMessagingHosts\{host}",
    };

    /// <summary>A native messaging host's manifest.</summary>
    public sealed record HostManifest(string Name, string Path, string Type, IReadOnlyList<string> AllowedOrigins);

    /// <summary>
    /// Reads a host manifest. A relative "path" is relative to the manifest's folder (Chrome's rule on Windows). Null when
    /// it isn't a valid stdio host manifest.
    /// </summary>
    public static HostManifest? ParseManifest(string json, string manifestPath)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            string Str(string k) => r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
            var name = Str("name");
            var path = Str("path");
            var type = Str("type");
            if (!IsValidHostName(name) || path.Length == 0 || type != "stdio") return null;
            var origins = r.TryGetProperty("allowed_origins", out var ao) && ao.ValueKind == JsonValueKind.Array
                ? ao.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToList()
                : new List<string>();
            if (!IsAbsoluteWindowsPath(path))
            {
                var dir = DirectoryOf(manifestPath);
                path = dir.Length > 0 ? dir.TrimEnd('\\', '/') + "\\" + path.TrimStart('\\', '/') : path;
            }
            return new HostManifest(name, path, type, origins);
        }
        catch (JsonException) { return null; }
    }

    static bool IsAbsoluteWindowsPath(string p) => (p.Length > 2 && char.IsLetter(p[0]) && p[1] == ':' && (p[2] == '\\' || p[2] == '/')) || p.StartsWith(@"\\");

    static string DirectoryOf(string path)
    {
        int i = Math.Max(path.LastIndexOf('\\'), path.LastIndexOf('/'));
        return i > 0 ? path[..i] : "";
    }

    /// <summary>The origin Chrome gives an extension ("chrome-extension://id/").</summary>
    public static string Origin(string extensionId) => $"chrome-extension://{extensionId}/";

    /// <summary>The host lets this extension in (its allowed_origins lists it exactly; no wildcards, like Chrome).</summary>
    public static bool Allows(HostManifest m, string extensionId) =>
        m.AllowedOrigins.Any(o => string.Equals(o.Trim(), Origin(extensionId), StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// How to start the host: like Chrome, the extension's origin and --parent-window are its arguments. Batch files run
    /// through cmd.exe; anything else directly.
    /// </summary>
    public static (string file, string args) LaunchCommand(string hostPath, string extensionId, long parentWindow)
    {
        var args = $"{Origin(extensionId)} --parent-window={parentWindow}";
        if (hostPath.EndsWith(".bat", StringComparison.OrdinalIgnoreCase) || hostPath.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase))
            return ("cmd.exe", $"/d /s /c \"\"{hostPath}\" {args}\"");
        return (hostPath, args);
    }

    /// <summary>One message as the host reads it: its length (4 bytes, little-endian, as on Windows) then UTF-8 JSON.</summary>
    public static byte[] Frame(string json)
    {
        var body = Encoding.UTF8.GetBytes(json);
        if (body.Length > MaxToHost) throw new InvalidOperationException("Message too long for a native host.");
        var buf = new byte[4 + body.Length];
        BinaryPrimitives.WriteInt32LittleEndian(buf, body.Length);
        body.CopyTo(buf, 4);
        return buf;
    }

    /// <summary>The length prefix of a message from the host; null when it's over Chrome's limit (the host is cut off).</summary>
    public static int? ReadLength(ReadOnlySpan<byte> prefix)
    {
        if (prefix.Length < 4) return null;
        uint n = BinaryPrimitives.ReadUInt32LittleEndian(prefix);
        return n <= MaxFromHost ? (int)n : null;
    }

    /// <summary>A message from the extension's side of the bridge.</summary>
    public sealed record BridgeCall(string Op, int Port, string? Host, string? MessageJson);

    /// <summary>Parses what the polyfill sends: {op: connect|send|close, port, host?, msg?}. Null for anything else.</summary>
    public static BridgeCall? ParseBridgeCall(string? payload)
    {
        if (string.IsNullOrEmpty(payload)) return null;
        try
        {
            using var doc = JsonDocument.Parse(payload);
            var r = doc.RootElement;
            if (r.ValueKind != JsonValueKind.Object) return null;
            var op = r.TryGetProperty("op", out var o) && o.ValueKind == JsonValueKind.String ? o.GetString() : null;
            if (op is not ("connect" or "send" or "close")) return null;
            if (!r.TryGetProperty("port", out var p) || p.ValueKind != JsonValueKind.Number || !p.TryGetInt32(out var port) || port <= 0) return null;
            var host = r.TryGetProperty("host", out var h) && h.ValueKind == JsonValueKind.String ? h.GetString() : null;
            if (op == "connect" && !IsValidHostName(host)) return null;
            var msg = op == "send" && r.TryGetProperty("msg", out var m) ? m.GetRawText() : null;
            if (op == "send" && msg is null) return null;
            return new BridgeCall(op!, port, host, msg);
        }
        catch (JsonException) { return null; }
    }

    /// <summary>The binding the polyfill calls (only exists inside that extension's service worker).</summary>
    public const string BindingName = "__arctoliteNative";

    /// <summary>JavaScript that hands a host's message to a port (the JSON goes in as a string literal, parsed there).</summary>
    public static string DeliverExpression(int port, string messageJson) =>
        $"globalThis.__arctoliteNM && globalThis.__arctoliteNM.deliver({port}, {JsonSerializer.Serialize(messageJson)})";

    /// <summary>JavaScript that tells a port its host has gone (or never started), with Chrome's error text.</summary>
    public static string ClosedExpression(int port, string error) =>
        $"globalThis.__arctoliteNM && globalThis.__arctoliteNM.closed({port}, {JsonSerializer.Serialize(error)})";

    public const string HostNotFound = "Specified native messaging host not found.";
    public const string HostForbidden = "Access to the specified native messaging host is forbidden.";
    public const string HostExited = "Native host has exited.";

    /// <summary>
    /// The polyfill for chrome.runtime.connectNative / sendNativeMessage, run inside the extension's service worker.
    /// The engine's own is tried first; when it's missing or the host "isn't found" (WebView2 doesn't look where Chrome
    /// does), the port quietly switches to Arctolite's bridge and replays what was posted.
    /// </summary>
    public const string Polyfill = """
        (() => {
          if (globalThis.__arctoliteNM) return 'already';
          const send = globalThis.__arctoliteNative;
          const rt = globalThis.chrome && chrome.runtime;
          if (typeof send !== 'function' || !rt) return 'unavailable';
          const native = typeof rt.connectNative === 'function' ? rt.connectNative.bind(rt) : null;
          const ports = new Map();
          let next = 1;
          const ev = () => { const ls = new Set(); return {
            addListener: f => ls.add(f), removeListener: f => ls.delete(f), hasListener: f => ls.has(f), hasListeners: () => ls.size > 0,
            fire: (...a) => { for (const f of [...ls]) { try { f(...a); } catch (e) { console.error(e); } } } }; };
          function connectNative(host) {
            host = String(host);
            const onMessage = ev(), onDisconnect = ev();
            let open = true, mode = 'probe', inner = null, id = 0;
            const sent = [];
            const port = {
              name: '', onMessage, onDisconnect,
              postMessage(m) {
                if (!open) throw new Error('Attempting to use a disconnected port object');
                if (mode === 'bridge') send(JSON.stringify({ op: 'send', port: id, msg: m }));
                else { sent.push(m); try { inner.postMessage(m); } catch (e) {} }
              },
              disconnect() {
                if (!open) return; open = false;
                if (mode === 'bridge') { ports.delete(id); send(JSON.stringify({ op: 'close', port: id })); }
                else { try { inner.disconnect(); } catch (e) {} }
              }
            };
            const toBridge = () => {
              if (!open || mode === 'bridge') return;
              mode = 'bridge'; id = next++;
              ports.set(id, { port, onMessage, onDisconnect, gone: () => { open = false; } });
              send(JSON.stringify({ op: 'connect', port: id, host }));
              for (const m of sent.splice(0)) send(JSON.stringify({ op: 'send', port: id, msg: m }));
            };
            const commit = () => { if (mode === 'probe') { mode = 'native'; sent.length = 0; } };
            if (!native) { toBridge(); return port; }
            try { inner = native(host); } catch (e) { inner = null; }
            if (!inner) { toBridge(); return port; }
            inner.onMessage.addListener(m => { commit(); onMessage.fire(m, port); });
            inner.onDisconnect.addListener(() => {
              const err = (rt.lastError && rt.lastError.message) || '';
              if (mode === 'probe' && /not found|forbidden|not supported|not allowed|unknown|invalid/i.test(err)) { toBridge(); return; }
              if (!open) return; open = false;
              globalThis.__arctoliteNMError = err;
              onDisconnect.fire(port);
            });
            setTimeout(commit, 2000);
            return port;
          }
          function sendNativeMessage(host, msg, cb) {
            const p = new Promise((resolve, reject) => {
              const port = connectNative(host);
              let done = false;
              port.onMessage.addListener(r => { if (done) return; done = true; try { port.disconnect(); } catch (e) {} resolve(r); });
              port.onDisconnect.addListener(() => { if (done) return; done = true; reject(new Error(globalThis.__arctoliteNMError || 'Native host has exited.')); });
              port.postMessage(msg);
            });
            if (typeof cb === 'function') { p.then(r => cb(r), () => cb(undefined)); return; }
            return p;
          }
          globalThis.__arctoliteNM = {
            deliver(id, json) { const p = ports.get(id); if (p) p.onMessage.fire(JSON.parse(json), p.port); },
            closed(id, err) { const p = ports.get(id); if (!p) return; ports.delete(id); p.gone(); globalThis.__arctoliteNMError = err; p.onDisconnect.fire(p.port); }
          };
          const def = (k, v) => { try { Object.defineProperty(rt, k, { value: v, configurable: true, writable: true }); } catch (e) { try { rt[k] = v; } catch (e2) {} } };
          def('connectNative', connectNative);
          def('sendNativeMessage', sendNativeMessage);
          return 'ok';
        })()
        """;

    /// <summary>
    /// After the polyfill goes in: asks iCloud Passwords to connect again (its startup attempt ran before the bridge
    /// existed). Its own retry function; harmless when it isn't there.
    /// </summary>
    public const string ICloudReconnect =
        "typeof connectToBackgroundNativeAppAndSetUpListeners === 'function' ? (connectToBackgroundNativeAppAndSetUpListeners(), 'reconnected') : 'none'";
}
