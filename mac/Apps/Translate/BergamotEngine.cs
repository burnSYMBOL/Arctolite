using Arctolite.Core.Apps.Translate;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Translate;

/// <summary>
/// Firefox Translations' engine (Mozilla's Bergamot, compiled to WebAssembly) running on this Mac inside a web page
/// that's never shown (Apple's WebKit): the page hosts a Web Worker, so translating never blocks the window. The page and
/// the worker are Arctolite's own (Core's <see cref="EngineScripts"/>, the same as on Windows); the engine and the models
/// are the pinned, hash-checked downloads in <see cref="ModelStore"/>, given to the page as arctolite:// addresses.
/// Nothing is sent anywhere: the page may only read from that address, and only the engine's and the models' folders.
/// One engine per window, closed with it (models stay loaded while it's open). Arctolite Browser shares this file for its pages.
/// </summary>
public sealed class BergamotEngine : IDisposable
{
    internal const string Base = "arctolite://" + EngineProtocol.Host + "/";

    readonly ModelStore _store;
    WebPane? _page;
    Task? _starting;
    bool _inited, _disposed;
    int _next;
    readonly Dictionary<int, TaskCompletionSource<EngineReply>> _pending = new();
    readonly SemaphoreSlim _gate = new(1, 1);

    public BergamotEngine(ModelStore store) { _store = store; }

    /// <summary>How long one request may take, and the start (the checks make them short).</summary>
    internal static TimeSpan Patience = TimeSpan.FromMinutes(2), StartPatience = TimeSpan.FromSeconds(30);
    /// <summary>Engines running now (the checks count them).</summary>
    internal static int Running { get; private set; }

    internal static bool AllowedUri(string uri) => uri.StartsWith(Base, StringComparison.OrdinalIgnoreCase) && EngineProtocol.AllowedUri(EngineProtocol.Base + uri[Base.Length..]);

    /// <summary>What the page may read: Arctolite's page and worker, the engine, the models. Any thread.</summary>
    internal static (byte[], string)? Serve(ModelStore store, string url)
    {
        if (!AllowedUri(url)) return null;
        var path = Uri.UnescapeDataString(new Uri(url).AbsolutePath);
        if (path == "/engine/host.html") return (System.Text.Encoding.UTF8.GetBytes(EngineScripts.HostHtml), "text/html; charset=utf-8");
        if (path == "/engine/engine-worker.js") return (System.Text.Encoding.UTF8.GetBytes(EngineScripts.Worker), "text/javascript; charset=utf-8");
        var file = Path.Combine(store.Root, path.TrimStart('/'));
        if (!File.Exists(file)) return null;
        return (File.ReadAllBytes(file), Path.GetExtension(file) switch { ".js" => "text/javascript; charset=utf-8", ".wasm" => "application/wasm", _ => "application/octet-stream" });
    }

    Task StartAsync() => _starting is { IsFaulted: false, IsCanceled: false } s ? s : _starting = StartOrReset();

    async Task StartOrReset()
    {
        // A failed start mustn't leave its hidden page behind (the next try makes a new one).
        try { await Start(); }
        catch { _pending.Remove(0); ClosePage(); throw; }
    }

    async Task Start()
    {
        if (!WebPane.Available) throw new TranslateEngineException("A part of Arctolite Translate is missing. Put a fresh copy of the app in your Applications folder.");
        var store = _store;
        WebPane.Pages = url => Serve(store, url);
        var p = _page = new WebPane(WebPane.Kind.Private) { ReadsOwnPages = true };
        Running++;
        KeepRunning(p);
        p.LikeWebView2();
        p.Going += g => { if (!g.Url.StartsWith(Base, StringComparison.OrdinalIgnoreCase)) g.Cancel = true; };
        p.Message += (json, _, main) => { if (_page == p && main && p.Url.StartsWith(Base, StringComparison.OrdinalIgnoreCase)) OnMessage(json); };
        p.Failed += (_, why, _) => { if (_page == p) FailAll("The translation engine's page didn't open: " + why); };
        p.Gone += () => { if (_page != p) return; Log.Warn("Translate engine: its process ended"); FailAll("The translation engine stopped (the Mac may be short of memory). Try again."); Reset(); };
        var ready = new TaskCompletionSource<EngineReply>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[0] = ready;
        p.Go(Base + "engine/host.html");
        var done = await Task.WhenAny(ready.Task, Task.Delay(StartPatience));
        if (done != ready.Task) throw new TranslateEngineException("The translation engine didn't start within 30 seconds.");
        await ready.Task; // rethrows when the page reported a failure
    }

    /// <summary>WebKit pauses pages that aren't in a window (macOS 14 and newer): this one works out of sight.</summary>
    static void KeepRunning(WebPane p)
    {
        var prefs = Mac.Send(Mac.Send(p.Handle, Mac.S("configuration")), Mac.S("preferences")); var set = Mac.S("setInactiveSchedulingPolicy:");
        if (prefs != 0 && ((byte)Mac.Send(prefs, Mac.S("respondsToSelector:"), set)) != 0) Mac.Send(prefs, set, 2);
    }

    void OnMessage(string json)
    {
        if (EngineProtocol.ParseReply(json) is not { } m) { Log.Warn("Translate engine: unreadable message"); return; }
        if (m.Id == 0 && !m.Ok)
        {
            // The worker itself failed: everything waiting fails.
            FailAll(m.Error ?? "The translation engine failed.");
            _inited = false;
            return;
        }
        if (_pending.Remove(m.Id, out var tcs)) tcs.TrySetResult(m);
    }

    void FailAll(string message)
    {
        foreach (var t in _pending.Values.ToList()) t.TrySetException(new TranslateEngineException(message));
        _pending.Clear();
    }

    void ClosePage() { if (_page is not { } p) return; _page = null; Running--; p.Close(); }
    void Reset() { _inited = false; _starting = null; ClosePage(); }

    /// <summary>Sends one request (built by <see cref="EngineProtocol"/> for the id given) and waits for its reply.</summary>
    async Task<EngineReply> Call(Func<int, string> request)
    {
        if (_page is not { } page) throw new TranslateEngineException("The translation engine isn't running.");
        int id = ++_next;
        var json = request(id);
        var tcs = new TaskCompletionSource<EngineReply>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = tcs;
        page.Post(json);
        // A hung worker mustn't block every later translation: give up after two minutes and restart the engine next time.
        using var late = new CancellationTokenSource();
        var done = await Task.WhenAny(tcs.Task, Task.Delay(Patience, late.Token));
        late.Cancel();
        if (done != tcs.Task)
        {
            _pending.Remove(id);
            FailAll("The translation engine stopped responding.");
            Reset();
            throw new TranslateEngineException("The translation engine stopped responding. Try again.");
        }
        var r = await tcs.Task;
        if (r.Ok) return r;
        throw new TranslateEngineException(Kindly(r.Error));
    }

    /// <summary>An error of the engine's in words that help. Old versions of WebKit can't run it at all.</summary>
    internal static string Kindly(string? error)
    {
        if (string.IsNullOrWhiteSpace(error)) return "The translation engine failed without saying why.";
        if (error.Contains("WebAssembly", StringComparison.Ordinal) || error.Contains("CompileError", StringComparison.Ordinal))
            return "This Mac's WebKit can't run the translation engine. It needs macOS 13.3 or newer (with its updates). (" + error + ")";
        return error;
    }

    /// <summary>
    /// Translates <paramref name="text"/> through one or two downloaded models (two: through English). Line breaks and
    /// blank lines are kept. Runs in the engine's worker; call from the UI thread.
    /// </summary>
    public async Task<string> TranslateAsync(IReadOnlyList<InstalledPair> legs, string text, bool html = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (legs.Count is < 1 or > 2) throw new ArgumentException("One or two models.", nameof(legs));
        await _gate.WaitAsync();
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            await StartAsync();
            if (!_inited)
            {
                await Call(id => EngineProtocol.InitRequest(id, Base));
                _inited = true;
            }
            var r = await Call(id => EngineProtocol.TranslateRequest(id, legs, text, Base, html));
            // Throws (with what failed) on an answer without a translation: an empty box is never shown as a result.
            return EngineProtocol.TranslationFrom(r, text);
        }
        finally { _gate.Release(); }
    }

    /// <summary>Lets go of the loaded models (after languages are deleted, or to free memory). The engine stays ready.</summary>
    public async Task ForgetModelsAsync()
    {
        if (_page is null || !_inited) return;
        await _gate.WaitAsync();
        try { await Call(EngineProtocol.ForgetRequest); } catch (Exception ex) { Log.Info("Translate forget: " + ex.Message); }
        finally { _gate.Release(); }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        FailAll("Closed.");
        Reset();
    }
}
