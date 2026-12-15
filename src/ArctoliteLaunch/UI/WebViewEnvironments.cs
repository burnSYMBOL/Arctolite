using Arctolite.Services;
using Microsoft.Web.WebView2.Core;

namespace Arctolite.UI;

/// <summary>
/// 3.18 memory: one CoreWebView2Environment (one set of Edge browser, GPU and network processes, ~100–150 MB) shared by
/// the content views that don't need their own profile — Mail's message body, News articles, Reader's ePub pages,
/// Notes' PDF view and Weather's map — instead of one per app. Same default options for all (WebView2 refuses a second
/// environment with other options on one folder). Browser (its profile, extensions, ad blocker), Maps (sets the
/// profile's colour scheme), Translate's hidden engine and Whiteboard's capture keep their own.
///
/// Fallback: if the shared one can't be made, or Settings › Advanced › Compatibility rendering is on, each app gets its
/// own folder as in 3.17 (<paramref name="ownDir"/>).
/// </summary>
internal static class WebViewEnvironments
{
    static readonly Dictionary<(string Dir, int Thread), Task<CoreWebView2Environment>> Cache = new();

    public static string SharedDir => Path.Combine(Storage.DataDir, "WebView2-Content");

    /// <summary>The shared content environment (or <paramref name="ownDir"/>'s, see above). Call on the UI thread.</summary>
    public static async Task<CoreWebView2Environment> ContentAsync(string ownDir)
    {
        if (!Seen.Presence.Compatibility)
        {
            try { return await Get(SharedDir); }
            catch (Exception ex) { Log.Warn("Shared WebView2 environment: " + ex.Message + " — using the app's own"); }
        }
        return await Get(ownDir);
    }

    /// <summary>One environment per folder (and UI thread), made once; a failed one is made again next time.</summary>
    public static Task<CoreWebView2Environment> Get(string dir)
    {
        var key = (Path.GetFullPath(dir).ToLowerInvariant(), Environment.CurrentManagedThreadId);
        lock (Cache)
        {
            if (Cache.TryGetValue(key, out var t) && !t.IsFaulted && !t.IsCanceled) return t;
            try { Directory.CreateDirectory(dir); } catch (Exception) { }
            t = CoreWebView2Environment.CreateAsync(null, dir, null);
            Cache[key] = t;
            return t;
        }
    }
}
