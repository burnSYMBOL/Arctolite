using System.IO;
using System.Net.Http;
using System.Windows;
using Arctolite.Core.Apps.Whiteboard;
using Arctolite.Services;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Arctolite.UI.Apps.Whiteboard;

/// <summary>
/// Web snippets: a page's title and a picture of it, taken by the Edge engine that's part of Windows (WebView2) in a
/// small window kept off screen, or, when that can't run, just the title read from the page's HTML. Only ever for an
/// address the person typed, pasted or dropped; nothing else is fetched.
/// </summary>
public static class WebCapture
{
    static Task<CoreWebView2Environment>? _env;

    static Task<CoreWebView2Environment> Env()
    {
        if (_env is { IsFaulted: true } or { IsCanceled: true }) _env = null;
        return _env ??= Create();
        static async Task<CoreWebView2Environment> Create()
        {
            var dir = Path.Combine(AppHost.DataDir(WhiteboardApp.Info), "WebView2");
            // An off-screen window counts as hidden to Chromium, which then stops painting it: keep it painting.
            var options = new CoreWebView2EnvironmentOptions("--disable-features=CalculateNativeWinOcclusion --disable-backgrounding-occluded-windows --disable-renderer-backgrounding");
            try { return await CoreWebView2Environment.CreateAsync(null, dir, options); }
            catch { _env = null; throw; }
        }
    }

    public sealed record Snippet(string? Title, byte[]? Png);

    /// <summary>Title and (when <paramref name="picture"/>) a PNG of the page's first screen, about 1280 × 800. Call on the UI thread.</summary>
    public static async Task<Snippet> CaptureAsync(string url, bool picture, TimeSpan timeout)
    {
        string? title = null;
        byte[]? png = null;
        if (picture)
        {
            Window? host = null;
            WebView2? view = null;
            try
            {
                var env = await Env();
                view = new WebView2();
                host = new Window
                {
                    WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false, Focusable = false,
                    Left = -32000, Top = -32000, Width = 1280, Height = 800, Content = view, Title = "Arctolite Whiteboard web snippet",
                };
                host.Show();
                await view.EnsureCoreWebView2Async(env);
                var core = view.CoreWebView2;
                core.IsMuted = true;
                core.Settings.AreDevToolsEnabled = false;
                core.Settings.AreDefaultScriptDialogsEnabled = false;
                core.Settings.IsStatusBarEnabled = false;
                core.NewWindowRequested += (_, e) => e.Handled = true;
                core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
                core.DownloadStarting += (_, e) => e.Cancel = true;
                var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                core.NavigationCompleted += (_, e) => done.TrySetResult(e.IsSuccess);
                core.Navigate(url);
                await Task.WhenAny(done.Task, Task.Delay(timeout));
                // Let the page paint (and lazy pictures arrive) before the picture is taken.
                await Task.Delay(1200);
                title = string.IsNullOrWhiteSpace(core.DocumentTitle) ? null : core.DocumentTitle.Trim();
                using var ms = new MemoryStream();
                await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, ms);
                if (ms.Length > 0) png = Shrink(ms.ToArray(), 960);
            }
            catch (Exception ex) { Log.Warn("Whiteboard web snippet: " + ex.Message); }
            finally
            {
                try { view?.Dispose(); } catch { }
                try { host?.Close(); } catch { }
            }
        }
        title ??= await FetchTitle(url);
        return new Snippet(title, png);
    }

    static byte[]? Shrink(byte[] png, int maxWidth)
    {
        var bmp = BoardStore.Decode(png, maxWidth);
        return bmp is null ? null : BoardStore.EncodePng(bmp);
    }

    static readonly HttpClient Http = CreateHttp();

    static HttpClient CreateHttp()
    {
        var h = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = true, MaxAutomaticRedirections = 5, AutomaticDecompression = System.Net.DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(10) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) Arctolite-Whiteboard/3.5");
        return h;
    }

    /// <summary>The page's title from its HTML (the first 512 KB), off the UI thread; null when it can't be read.</summary>
    public static Task<string?> FetchTitle(string url) => Task.Run(async () =>
    {
        try
        {
            using var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return null;
            if (resp.Content.Headers.ContentType?.MediaType is { } mt && !mt.Contains("html", StringComparison.OrdinalIgnoreCase)) return null;
            await using var s = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false);
            var buf = new byte[512 * 1024];
            int total = 0, n;
            while (total < buf.Length && (n = await s.ReadAsync(buf.AsMemory(total, buf.Length - total)).ConfigureAwait(false)) > 0) total += n;
            return WebSnippet.ParseTitle(System.Text.Encoding.UTF8.GetString(buf, 0, total));
        }
        catch (Exception ex) { Log.Info("Whiteboard page title: " + ex.Message); return null; }
    });
}
