using System.Net.Http;
using Arctolite.Core.Apps.Whiteboard;
using Arctolite.Services;

namespace Arctolite.UI.Whiteboard;

/// <summary>Takes a picture of a web page: its title and a PNG of its first screen (about 1280 × 800, saved 960 wide).</summary>
public interface IPageCamera { Task<(string? Title, byte[]? Png)> Take(string url, TimeSpan timeout, CancellationToken stop = default); }

/// <summary>Takes it with the Kit's web panel, never shown: a page without cookies or sound, closed again right after.</summary>
public sealed class PageCamera : IPageCamera
{
    public async Task<(string? Title, byte[]? Png)> Take(string url, TimeSpan timeout, CancellationToken stop = default)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https")) return (null, null);
        var p = new WebPane(WebPane.Kind.Private); var t = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            p.Muted = true; p.NewWindow = (_, _) => false; p.Going += g => { if (g.Main && !g.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) g.Cancel = true; }; p.Dialog += a => a.No(); p.Permission += a => a.No(); p.Login += a => a.No(); p.Download += d => d.Cancel();
            p.Size(1280, 800); p.Shown += (_, _) => t.TrySetResult(true); p.Failed += (_, _, _) => t.TrySetResult(false); p.Go(url);
            bool there = await Task.WhenAny(t.Task, Task.Delay(timeout, stop)) != t.Task || t.Task.Result; if (!there || stop.IsCancellationRequested) return (null, null); // a slow page: what is there by now
            await Task.Delay(400, stop); return (p.Title is { Length: > 0 } n ? n : null, await p.Picture(960));
        }
        finally { p.Close(); }
    }
}

/// <summary>
/// Web links: a page's title read from its HTML and, once a web view is plugged in (<see cref="Camera"/>), a picture of
/// the page. Only ever for an address the person typed, pasted or dropped; nothing else is fetched.
/// </summary>
public static class WebCapture
{
    /// <summary>The web view that takes the pictures. Without one, links have no picture and nobody is offered one.</summary>
    public static IPageCamera? Camera { get; set; } = WebPane.Available ? new PageCamera() : null;
    public sealed record Snippet(string? Title, byte[]? Png);

    public static async Task<Snippet> CaptureAsync(string url, bool picture, TimeSpan timeout)
    {
        string? title = null; byte[]? png = null;
        if (picture && Camera is { } c)
            try { (title, png) = await c.Take(url, timeout); } catch (Exception ex) { Log.Warn("Whiteboard page picture: " + ex.GetType().Name); }
        return new Snippet(string.IsNullOrWhiteSpace(title) ? await FetchTitle(url) : title.Trim(), png);
    }

    static readonly Lazy<HttpClient> Http = new(() =>
    {
        var h = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = true, MaxAutomaticRedirections = 5, UseCookies = false, AutomaticDecompression = System.Net.DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(10) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) Arctolite-Whiteboard");
        return h;
    });

    /// <summary>The page's title from its HTML (the first 512 KB), off the UI thread; null when it can't be read.</summary>
    public static Task<string?> FetchTitle(string url) => Task.Run(async () =>
    {
        try
        {
            using var resp = await Http.Value.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return null;
            if (resp.Content.Headers.ContentType?.MediaType is { } mt && !mt.Contains("html", StringComparison.OrdinalIgnoreCase)) return null;
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await using var s = await resp.Content.ReadAsStreamAsync(stop.Token).ConfigureAwait(false);
            var buf = new byte[512 * 1024];
            int total = 0, n;
            while (total < buf.Length && (n = await s.ReadAsync(buf.AsMemory(total), stop.Token).ConfigureAwait(false)) > 0) total += n;
            return WebSnippet.ParseTitle(System.Text.Encoding.UTF8.GetString(buf, 0, total));
        }
        catch (Exception ex) { Log.Info("Whiteboard page title: " + ex.GetType().Name); return null; }
    });
}
