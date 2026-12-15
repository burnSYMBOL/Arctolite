using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using System.Windows.Threading;
using Arctolite.Core.Apps.Browser;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;

namespace Arctolite.Services.Browser;

/// <summary>
/// Native messaging for Arctolite Browser's extensions (iCloud Passwords talks to iCloud for Windows this way).
/// WebView2 doesn't document chrome.runtime.connectNative, and it doesn't look for hosts where Chrome does, so Arctolite
/// bridges it: a hidden web view in the same profile attaches the DevTools protocol to the extension's service worker
/// (Target.attachToTarget), adds a binding only that worker can call, and installs a polyfill (Core
/// <see cref="NativeMessaging.Polyfill"/>) that tries the engine's own native messaging first and falls back to us. We
/// then do what Chrome does: find the host in the registry, check its allowed_origins lists the extension, start it, and
/// pass 4-byte-length-prefixed JSON both ways. Arctolite never reads or keeps what's in the messages.
/// Experimental: it depends on WebView2 letting a host app attach to extension service workers, which it does today but
/// doesn't promise. Off with Settings › "Let extensions talk to Windows apps".
/// </summary>
public sealed class NativeBridge : IDisposable
{
    readonly CoreWebView2Controller _ctl;
    readonly IntPtr _hwnd;
    readonly Dispatcher _ui;
    readonly HashSet<string> _wanted;
    readonly Dictionary<string, (string ext, string target)> _sessions = new();
    readonly Dictionary<(string session, int port), HostProcess> _ports = new();
    readonly HashSet<string> _attaching = new();
    bool _disposed;

    CoreWebView2 Core => _ctl.CoreWebView2;

    NativeBridge(CoreWebView2Controller ctl, IntPtr hwnd, IEnumerable<string> extensionIds)
    {
        _ctl = ctl; _hwnd = hwnd; _ui = Dispatcher.CurrentDispatcher;
        _wanted = new HashSet<string>(extensionIds, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Starts a bridge for these extensions in the profile <paramref name="options"/> names (null: the normal one).</summary>
    public static async Task<NativeBridge?> StartAsync(CoreWebView2Environment env, IntPtr hwnd, CoreWebView2ControllerOptions? options, IEnumerable<string> extensionIds)
    {
        var ids = extensionIds.ToList();
        if (ids.Count == 0) return null;
        try
        {
            var ctl = options is null ? await env.CreateCoreWebView2ControllerAsync(hwnd) : await env.CreateCoreWebView2ControllerAsync(hwnd, options);
            ctl.IsVisible = false;
            ctl.Bounds = new System.Drawing.Rectangle(0, 0, 1, 1);
            var b = new NativeBridge(ctl, hwnd, ids);
            await b.Begin();
            return b;
        }
        catch (Exception ex) { Log.Info("Native bridge: " + ex.Message); return null; }
    }

    /// <summary>Adds an extension to watch (installed or allowed after the bridge started).</summary>
    public void Want(string extensionId)
    {
        if (_disposed || !_wanted.Add(extensionId)) return;
        _ = Scan();
    }

    async Task Begin()
    {
        Core.GetDevToolsProtocolEventReceiver("Target.targetCreated").DevToolsProtocolEventReceived += (_, e) => OnTargetEvent(e.ParameterObjectAsJson);
        Core.GetDevToolsProtocolEventReceiver("Target.targetInfoChanged").DevToolsProtocolEventReceived += (_, e) => OnTargetEvent(e.ParameterObjectAsJson);
        Core.GetDevToolsProtocolEventReceiver("Target.detachedFromTarget").DevToolsProtocolEventReceived += (_, e) =>
        {
            try { using var d = JsonDocument.Parse(e.ParameterObjectAsJson); if (d.RootElement.TryGetProperty("sessionId", out var s)) DropSession(s.GetString() ?? ""); } catch { }
        };
        Core.GetDevToolsProtocolEventReceiver("Runtime.bindingCalled").DevToolsProtocolEventReceived += (_, e) => OnBinding(e.SessionId, e.ParameterObjectAsJson);
        await Core.CallDevToolsProtocolMethodAsync("Target.setDiscoverTargets", """{"discover":true}""");
        await Scan();
    }

    async Task Scan()
    {
        try
        {
            using var doc = JsonDocument.Parse(await Core.CallDevToolsProtocolMethodAsync("Target.getTargets", "{}"));
            int n = 0;
            foreach (var t in doc.RootElement.GetProperty("targetInfos").EnumerateArray()) { n++; await Consider(t); }
            Log.Info($"Native bridge: {n} targets seen");
        }
        catch (Exception ex) { Log.Info("Native bridge targets: " + ex.Message); }
    }

    void OnTargetEvent(string json)
    {
        try
        {
            using var d = JsonDocument.Parse(json);
            if (d.RootElement.TryGetProperty("targetInfo", out var info)) _ = Consider(info.Clone());
        }
        catch { }
    }

    async Task Consider(JsonElement info)
    {
        if (_disposed) return;
        var type = info.TryGetProperty("type", out var ty) ? ty.GetString() : null;
        var url = info.TryGetProperty("url", out var u) ? u.GetString() ?? "" : "";
        var target = info.TryGetProperty("targetId", out var ti) ? ti.GetString() ?? "" : "";
        if (type != "service_worker" || !url.StartsWith("chrome-extension://", StringComparison.OrdinalIgnoreCase) || target.Length == 0) return;
        var ext = url["chrome-extension://".Length..].Split('/')[0];
        if (!_wanted.Contains(ext) || _sessions.Values.Any(s => s.target == target) || !_attaching.Add(target)) return;
        try { await Attach(ext, target); }
        catch (Exception ex) { Log.Info("Native bridge attach: " + ex.Message); }
        finally { _attaching.Remove(target); }
    }

    async Task Attach(string ext, string target)
    {
        using var res = JsonDocument.Parse(await Core.CallDevToolsProtocolMethodAsync("Target.attachToTarget", JsonSerializer.Serialize(new { targetId = target, flatten = true })));
        var sid = res.RootElement.GetProperty("sessionId").GetString() ?? "";
        if (sid.Length == 0) return;
        _sessions[sid] = (ext, target);
        await Session(sid, "Runtime.enable", new { });
        await Session(sid, "Runtime.addBinding", new { name = NativeMessaging.BindingName });
        var r = await Session(sid, "Runtime.evaluate", new { expression = NativeMessaging.Polyfill, returnByValue = true });
        Log.Info("Native bridge for " + ext + ": " + Short(r));
        if (KnownExtensions.PasswordManager(ext, null, null) == PasswordManagerKind.ICloudPasswords)
            Log.Info("iCloud Passwords: " + Short(await Session(sid, "Runtime.evaluate", new { expression = NativeMessaging.ICloudReconnect, returnByValue = true })));
        try { await Session(sid, "Runtime.runIfWaitingForDebugger", new { }); } catch { }
    }

    static string Short(string s) => s.Length > 160 ? s[..160] : s;

    Task<string> Session(string sid, string method, object args) => Core.CallDevToolsProtocolMethodForSessionAsync(sid, method, JsonSerializer.Serialize(args));

    void DropSession(string sid)
    {
        if (!_sessions.Remove(sid)) return;
        foreach (var key in _ports.Keys.Where(k => k.session == sid).ToList()) { _ports[key].Dispose(); _ports.Remove(key); }
    }

    void OnBinding(string? sid, string json)
    {
        try
        {
            if (sid is null || !_sessions.TryGetValue(sid, out var s)) return; // only the service workers we attached
            using var d = JsonDocument.Parse(json);
            if (d.RootElement.GetProperty("name").GetString() != NativeMessaging.BindingName) return;
            if (NativeMessaging.ParseBridgeCall(d.RootElement.GetProperty("payload").GetString()) is not { } call) return;
            var key = (sid, call.Port);
            switch (call.Op)
            {
                case "connect":
                    if (_ports.ContainsKey(key)) return;
                    _ = Connect(sid, s.ext, call.Port, call.Host!);
                    break;
                case "send":
                    if (_ports.TryGetValue(key, out var hp)) hp.Send(call.MessageJson!);
                    break;
                case "close":
                    if (_ports.Remove(key, out var gone)) gone.Dispose();
                    break;
            }
        }
        catch (Exception ex) { Log.Info("Native bridge message: " + ex.Message); }
    }

    async Task Connect(string sid, string ext, int port, string host)
    {
        var key = (sid, port);
        var placeholder = new HostProcess(); // messages posted while the host starts are queued in it
        _ports[key] = placeholder;
        var (manifest, error) = await Task.Run(() => Find(host, ext));
        if (_disposed || !_ports.TryGetValue(key, out var still) || still != placeholder) return;
        if (manifest is null) { _ports.Remove(key); Closed(sid, port, error!); return; }
        var (file, args) = NativeMessaging.LaunchCommand(manifest.Path, ext, _hwnd.ToInt64());
        bool ok = await Task.Run(() => placeholder.Start(file, args, Path.GetDirectoryName(manifest.Path),
            msg => _ui.BeginInvoke(() => { if (_sessions.ContainsKey(sid)) _ = Session(sid, "Runtime.evaluate", new { expression = NativeMessaging.DeliverExpression(port, msg) }); }),
            () => _ui.BeginInvoke(() => { if (_ports.Remove(key)) Closed(sid, port, NativeMessaging.HostExited); })));
        if (!ok && _ports.Remove(key)) Closed(sid, port, NativeMessaging.HostNotFound);
        else if (ok) Log.Info("Native host started for " + ext + ": " + host);
    }

    void Closed(string sid, int port, string error)
    {
        if (_disposed || !_sessions.ContainsKey(sid)) return;
        _ = Session(sid, "Runtime.evaluate", new { expression = NativeMessaging.ClosedExpression(port, error) });
    }

    /// <summary>The host's manifest via the registry (Chrome's keys, then Edge's and Chromium's), if it lets this extension in.</summary>
    static (NativeMessaging.HostManifest? manifest, string? error) Find(string host, string ext)
    {
        var m = FindManifest(host);
        if (m is null) return (null, NativeMessaging.HostNotFound);
        if (!NativeMessaging.Allows(m, ext)) return (null, NativeMessaging.HostForbidden);
        if (!File.Exists(m.Path)) return (null, NativeMessaging.HostNotFound);
        return (m, null);
    }

    static NativeMessaging.HostManifest? FindManifest(string host)
    {
        if (!NativeMessaging.IsValidHostName(host)) return null;
        var places = new (RegistryHive hive, RegistryView view)[] { (RegistryHive.CurrentUser, RegistryView.Default), (RegistryHive.LocalMachine, RegistryView.Registry64), (RegistryHive.LocalMachine, RegistryView.Registry32) };
        foreach (var (hive, view) in places)
            foreach (var keyPath in NativeMessaging.RegistryKeys(host))
            {
                try
                {
                    using var root = RegistryKey.OpenBaseKey(hive, view);
                    using var key = root.OpenSubKey(keyPath);
                    if (key?.GetValue(null) is not string manifestPath || !File.Exists(manifestPath)) continue;
                    if (NativeMessaging.ParseManifest(File.ReadAllText(manifestPath), manifestPath) is { } m && m.Name == host) return m;
                }
                catch (Exception ex) { Log.Info("Native host lookup: " + ex.Message); }
            }
        return null;
    }

    /// <summary>A native messaging host is registered (e.g. iCloud for Windows' com.apple.passwordmanager). Does registry I/O: call off the UI thread.</summary>
    public static bool HostInstalled(string host) => FindManifest(host) is not null;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var p in _ports.Values) p.Dispose();
        _ports.Clear();
        _sessions.Clear();
        try { _ctl.Close(); } catch { }
    }

    /// <summary>One running host: messages in through stdin, out through stdout, in order.</summary>
    sealed class HostProcess : IDisposable
    {
        Process? _p;
        readonly Channel<string> _out = Channel.CreateUnbounded<string>(new UnboundedChannelOptions { SingleReader = true });
        volatile bool _done;
        int _exitNoted;

        /// <summary>The host went away (exited, broke the protocol, or a message was too big): end it, tell the port once.</summary>
        void Fail(Action onExit)
        {
            if (_done) return; // closed by us: the port already knows
            Dispose();
            if (Interlocked.Exchange(ref _exitNoted, 1) == 0) onExit();
        }

        public void Send(string json) { if (!_done) _out.Writer.TryWrite(json); }

        public bool Start(string file, string args, string? dir, Action<string> onMessage, Action onExit)
        {
            try
            {
                var psi = new ProcessStartInfo(file, args)
                {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                    WorkingDirectory = dir ?? "",
                };
                var p = Process.Start(psi);
                if (p is null) return false;
                _p = p;
                // The port was closed (or the bridge disposed) while the host was being found and started: never leave it running.
                if (_done) { Dispose(); return true; }
                p.ErrorDataReceived += (_, _) => { }; // drained, never kept
                p.BeginErrorReadLine();
                var stdin = p.StandardInput.BaseStream;
                var stdout = p.StandardOutput.BaseStream;
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await foreach (var json in _out.Reader.ReadAllAsync())
                        {
                            var frame = NativeMessaging.Frame(json); // over the limit: throws, and the port is closed
                            await stdin.WriteAsync(frame);
                            await stdin.FlushAsync();
                        }
                    }
                    catch { Fail(onExit); }
                });
                _ = Task.Run(async () =>
                {
                    var head = new byte[4];
                    try
                    {
                        while (!_done)
                        {
                            await stdout.ReadExactlyAsync(head);
                            if (NativeMessaging.ReadLength(head) is not { } n) break; // over Chrome's limit: cut off, like Chrome
                            var body = new byte[n];
                            await stdout.ReadExactlyAsync(body);
                            onMessage(Encoding.UTF8.GetString(body));
                        }
                    }
                    catch { }
                    Fail(onExit);
                });
                return true;
            }
            catch (Exception ex) { Log.Info("Native host: " + ex.Message); return false; }
        }

        public void Dispose()
        {
            _done = true;
            _out.Writer.TryComplete();
            try { if (_p is { HasExited: false }) _p.Kill(entireProcessTree: true); } catch { }
            try { _p?.Dispose(); } catch { }
        }
    }
}
