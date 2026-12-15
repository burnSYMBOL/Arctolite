using System.IO;
using System.Windows;
using System.Windows.Interop;
using Arctolite.Core.Apps.Translate;
using Arctolite.Services;
using Microsoft.Web.WebView2.Core;

namespace Arctolite.UI.Apps.Translate;

/// <summary>
/// Firefox Translations' engine (Mozilla's Bergamot, compiled to WebAssembly) running on this PC inside a hidden
/// WebView2: a page that's never shown hosts a Web Worker, so translating never blocks the window. The page and the
/// worker are Arctolite's own (below); the engine and the models are the pinned, hash-checked downloads in
/// <see cref="ModelStore"/>, served to the page from disk through a virtual host. Nothing is sent anywhere: the page
/// may only fetch from that host. One engine per window, closed with it (models stay loaded while it's open).
/// </summary>
public sealed class BergamotEngine : IDisposable
{
    const string Host = EngineProtocol.Host;
    static readonly string Base = EngineProtocol.Base;
    static Task<CoreWebView2Environment>? _env;

    readonly Window _owner;
    readonly ModelStore _store;
    CoreWebView2Controller? _ctl;
    Task? _starting;
    bool _inited, _disposed;
    int _next;
    readonly Dictionary<int, TaskCompletionSource<EngineReply>> _pending = new();
    readonly SemaphoreSlim _gate = new(1, 1);

    public BergamotEngine(Window owner, ModelStore store) { _owner = owner; _store = store; }

    static Task<CoreWebView2Environment> Env()
    {
        if (_env is { IsFaulted: true } or { IsCanceled: true }) _env = null;
        return _env ??= CoreWebView2Environment.CreateAsync(null, Path.Combine(AppHost.DataDir(TranslateApp.Info), "WebView2"));
    }

    internal static bool AllowedUri(string uri) => EngineProtocol.AllowedUri(uri);

    Task StartAsync() => _starting is { IsFaulted: false, IsCanceled: false } s ? s : _starting = StartOrReset();

    async Task StartOrReset()
    {
        // A failed start mustn't leave its hidden web view behind (the next try makes a new one).
        try { await Start(); }
        catch { _pending.Remove(0); try { _ctl?.Close(); } catch { } _ctl = null; throw; }
    }

    async Task Start()
    {
        WriteHostFiles();
        CoreWebView2Environment env;
        try { env = await Env(); }
        catch (Exception ex) { throw new TranslateEngineException("Translating needs Microsoft Edge WebView2 (part of Windows 11; on Windows 10 install the free WebView2 Runtime). " + ex.Message, ex); }
        var hwnd = new WindowInteropHelper(_owner).EnsureHandle();
        _ctl = await env.CreateCoreWebView2ControllerAsync(hwnd);
        _ctl.IsVisible = false;
        _ctl.Bounds = new System.Drawing.Rectangle(0, 0, 0, 0);
        var core = _ctl.CoreWebView2;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.AreBrowserAcceleratorKeysEnabled = false;
        core.Settings.IsGeneralAutofillEnabled = false;
        core.Settings.IsPasswordAutosaveEnabled = false;
        core.SetVirtualHostNameToFolderMapping(Host, _store.Root, CoreWebView2HostResourceAccessKind.DenyCors);
        // The page may load its own files and nothing else (no network, no other sites).
        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += (_, e) =>
        {
            // The host maps the whole Translate folder (its WebView2 profile and the model list too): only the engine
            // and the models may be read.
            if (!AllowedUri(e.Request.Uri))
                e.Response = core.Environment.CreateWebResourceResponse(null, 403, "Blocked", "");
        };
        core.NavigationStarting += (_, e) => { if (!e.Uri.StartsWith(Base, StringComparison.OrdinalIgnoreCase)) e.Cancel = true; };
        core.NewWindowRequested += (_, e) => e.Handled = true;
        core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
        core.ProcessFailed += (_, e) => { Log.Warn("Translate engine process: " + e.ProcessFailedKind); FailAll("The translation engine stopped. Try again."); Reset(); };
        core.WebMessageReceived += OnMessage;
        var ready = new TaskCompletionSource<EngineReply>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[0] = ready;
        core.Navigate(Base + "engine/host.html");
        var done = await Task.WhenAny(ready.Task, Task.Delay(TimeSpan.FromSeconds(30)));
        if (done != ready.Task) throw new TranslateEngineException("The translation engine didn't start within 30 seconds (WebView2 didn't load its page).");
        await ready.Task; // rethrows when the page reported a failure
    }

    /// <summary>Our page and worker, written next to the engine (refreshed when this version's differ).</summary>
    void WriteHostFiles()
    {
        Directory.CreateDirectory(_store.EngineDir);
        foreach (var (name, text) in new[] { ("host.html", EngineScripts.HostHtml), ("engine-worker.js", EngineScripts.Worker) })
        {
            var path = Path.Combine(_store.EngineDir, name);
            try { if (File.Exists(path) && File.ReadAllText(path) == text) continue; } catch (IOException) { }
            File.WriteAllText(path, text);
        }
    }

    void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        string json;
        try { json = e.WebMessageAsJson; } catch (Exception ex) { Log.Warn("Translate engine message: " + ex.Message); return; }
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

    void Reset()
    {
        _inited = false;
        _starting = null;
        try { _ctl?.Close(); } catch { }
        _ctl = null;
    }

    /// <summary>Sends one request (built by <see cref="EngineProtocol"/> for the id given) and waits for its reply.</summary>
    async Task<EngineReply> Call(Func<int, string> request)
    {
        if (_ctl is null) throw new TranslateEngineException("The translation engine isn't running.");
        int id = ++_next;
        var tcs = new TaskCompletionSource<EngineReply>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = tcs;
        _ctl.CoreWebView2.PostWebMessageAsJson(request(id));
        // A hung worker mustn't block every later translation: give up after two minutes and restart the engine next time.
        var done = await Task.WhenAny(tcs.Task, Task.Delay(TimeSpan.FromMinutes(2)));
        if (done != tcs.Task)
        {
            _pending.Remove(id);
            FailAll("The translation engine stopped responding.");
            Reset();
            throw new TranslateEngineException("The translation engine stopped responding. Try again.");
        }
        var r = await tcs.Task;
        if (r.Ok) return r;
        throw new TranslateEngineException(string.IsNullOrWhiteSpace(r.Error) ? "The translation engine failed without saying why." : r.Error!);
    }

    /// <summary>
    /// Translates <paramref name="text"/> through one or two downloaded models (two: through English). Line breaks and
    /// blank lines are kept. Runs in the engine's worker; call from the UI thread.
    /// </summary>
    public async Task<string> TranslateAsync(IReadOnlyList<InstalledPair> legs, string text)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(BergamotEngine));
        if (legs.Count is < 1 or > 2) throw new ArgumentException("One or two models.", nameof(legs));
        await _gate.WaitAsync();
        try
        {
            await StartAsync();
            if (!_inited)
            {
                await Call(id => EngineProtocol.InitRequest(id));
                _inited = true;
            }
            var r = await Call(id => EngineProtocol.TranslateRequest(id, legs, text));
            // Throws (with what failed) on an answer without a translation: an empty box is never shown as a result.
            return EngineProtocol.TranslationFrom(r, text);
        }
        finally { _gate.Release(); }
    }

    /// <summary>Lets go of the loaded models (after languages are deleted, or to free memory). The engine stays ready.</summary>
    public async Task ForgetModelsAsync()
    {
        if (_ctl is null || !_inited) return;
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
