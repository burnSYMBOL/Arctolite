using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Arctolite.Services;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Arctolite.UI.Apps.News;

/// <summary>
/// Shows untrusted HTML (a mail message, a feed story) safely in Edge's engine: scripts are off, nothing can open
/// windows or navigate the view (links are handed to <see cref="LinkClicked"/>), and pictures, fonts and styles from
/// the internet are blocked unless <see cref="AllowRemote"/> is on (they're how senders track that you opened their
/// mail). The page is served from a private address, so it never touches the network itself.
/// WPF can't draw over Edge's window, so <see cref="FreezeAsync"/> swaps the live page for a picture of it while a
/// menu or sheet is open.
/// </summary>
public sealed class HtmlView : Grid
{
    const string Host = "https://arctolite-content.local/";
    const string PagePath = Host + "page.html";
    const string PartPath = Host + "part/";


    readonly string _dataDir;
    readonly Image _frozen = new() { Stretch = Stretch.None, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Collapsed };
    WebView2? _view;
    Task<bool>? _init;
    string _html = "";
    bool _frozenNow;
    int _freezeGen;
    bool _disposed;

    /// <summary>Load pictures and styles from the internet.</summary>
    public bool AllowRemote { get; set; }
    /// <summary>Serves embedded parts (cid: pictures in mail): the id after "cid:", or null when there's no such part.</summary>
    public Func<string, (byte[] data, string type)?>? PartProvider { get; set; }
    /// <summary>A link was tapped (web, mailto: and so on). The view never follows it itself.</summary>
    public event Action<string>? LinkClicked;
    /// <summary>Something from the internet was blocked (once per page).</summary>
    public event Action? RemoteBlocked;
    /// <summary>The page finished loading.</summary>
    public event Action? PageLoaded;
    /// <summary>Edge's engine couldn't start (the reason is shown in the view).</summary>
    public bool Failed { get; private set; }

    bool _blockedReported;
    Color _background = Colors.White;

    /// <param name="dataDir">Where the engine keeps its profile (the app's data folder).</param>
    public HtmlView(string dataDir)
    {
        _dataDir = dataDir;
        ClipToBounds = true;
        Children.Add(_frozen);
    }

    /// <summary>The colour shown while a page loads (so dark pages don't flash white).</summary>
    public void SetBackground(Color c)
    {
        _background = c;
        Background = new SolidColorBrush(c);
        if (_view is not null) try { _view.DefaultBackgroundColor = System.Drawing.Color.FromArgb(255, c.R, c.G, c.B); } catch { }
    }

    /// <summary>Starts Edge's engine (once). False when it isn't available.</summary>
    Task<bool> EnsureAsync() => _init ??= InitAsync();

    async Task<bool> InitAsync()
    {
        try
        {
            // 3.18: one environment shared with the other content views (falls back to this app's own folder).
            var env = await Arctolite.UI.WebViewEnvironments.ContentAsync(Path.Combine(_dataDir, "WebView2"));
            if (_disposed) return false;
            _view = new WebView2 { DefaultBackgroundColor = System.Drawing.Color.FromArgb(255, _background.R, _background.G, _background.B) };
            if (_frozenNow) _view.Visibility = Visibility.Hidden; // a sheet is open: don't appear over it
            Children.Insert(0, _view);
            await _view.EnsureCoreWebView2Async(env);
            if (_disposed) return false;
            var core = _view.CoreWebView2;
            var s = core.Settings;
            s.IsScriptEnabled = false;
            s.IsWebMessageEnabled = false;
            s.AreHostObjectsAllowed = false;
            s.AreDevToolsEnabled = false;
            s.IsStatusBarEnabled = false;
            s.IsZoomControlEnabled = true;
            s.IsBuiltInErrorPageEnabled = false;
            s.AreDefaultScriptDialogsEnabled = false;
            s.IsGeneralAutofillEnabled = false;
            s.IsPasswordAutosaveEnabled = false;
            s.AreBrowserAcceleratorKeysEnabled = false;
            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += (_, e) => OnRequest(env, e);
            core.NavigationStarting += (_, e) =>
            {
                if (e.Uri.StartsWith(Host, StringComparison.OrdinalIgnoreCase) || e.Uri == "about:blank") return;
                e.Cancel = true;
                if (e.IsUserInitiated || e.Uri.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)) LinkClicked?.Invoke(e.Uri);
            };
            core.FrameNavigationStarting += (_, e) => { if (!e.Uri.StartsWith(Host, StringComparison.OrdinalIgnoreCase)) e.Cancel = true; };
            core.NewWindowRequested += (_, e) => { e.Handled = true; LinkClicked?.Invoke(e.Uri); };
            core.DownloadStarting += (_, e) => e.Cancel = true;
            core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
            core.NavigationCompleted += (_, _) => PageLoaded?.Invoke();
            // 3.18: unseen for 30 s (window minimised or covered, another message/tab shown): suspended until seen.
            Arctolite.UI.WebViewSleep.Attach(this, _view, keepHidden: () => _frozenNow || _disposed);
            return true;
        }
        catch (Exception ex)
        {
            Failed = true;
            Log.Warn("HTML view: " + ex.Message);
            Children.Add(new TextBlock
            {
                Text = "This needs Microsoft Edge WebView2, which isn't working on this PC (" + ex.Message + ").",
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(24), Foreground = Brushes.Gray, FontSize = 15,
            });
            return false;
        }
    }

    void OnRequest(CoreWebView2Environment env, CoreWebView2WebResourceRequestedEventArgs e)
    {
        var uri = e.Request.Uri;
        try
        {
            if (uri.StartsWith(Host, StringComparison.OrdinalIgnoreCase))
            {
                if (uri.StartsWith(PagePath, StringComparison.OrdinalIgnoreCase))
                {
                    var bytes = Encoding.UTF8.GetBytes(_html);
                    e.Response = env.CreateWebResourceResponse(new MemoryStream(bytes), 200, "OK",
                        "Content-Type: text/html; charset=utf-8\r\nContent-Security-Policy: script-src 'none'; object-src 'none'; frame-src 'none'; form-action 'none'; base-uri 'none'");
                    return;
                }
                if (uri.StartsWith(PartPath, StringComparison.OrdinalIgnoreCase) && PartProvider is { } parts)
                {
                    var id = Uri.UnescapeDataString(uri[PartPath.Length..]);
                    if (parts(id) is { } part)
                    {
                        e.Response = env.CreateWebResourceResponse(new MemoryStream(part.data), 200, "OK", "Content-Type: " + part.type);
                        return;
                    }
                }
                e.Response = env.CreateWebResourceResponse(null, 404, "Not Found", "");
                return;
            }
            if (uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) return;
            if (!AllowRemote)
            {
                e.Response = env.CreateWebResourceResponse(null, 403, "Blocked", "");
                if (!_blockedReported) { _blockedReported = true; RemoteBlocked?.Invoke(); }
            }
        }
        catch (Exception ex) { Log.Warn("HTML view request: " + ex.Message); }
    }

    /// <summary>Rewrites "cid:part" pictures to the private address the view serves them from.</summary>
    public static string MapCid(string html) =>
        System.Text.RegularExpressions.Regex.Replace(html, @"(?i)(src|background)\s*=\s*([""'])cid:([^""']+)\2", m => $"{m.Groups[1].Value}={m.Groups[2].Value}{PartPath}{Uri.EscapeDataString(m.Groups[3].Value)}{m.Groups[2].Value}");

    /// <summary>Shows a complete HTML document (already cleaned).</summary>
    public async Task ShowAsync(string document)
    {
        _html = document;
        _blockedReported = false;
        if (!await EnsureAsync() || _view?.CoreWebView2 is not { } core) return;
        // A new query string each time so the engine doesn't reuse the previous page.
        core.Navigate(PagePath + "?v=" + Environment64());
    }

    static long _counter;
    static string Environment64() => Interlocked.Increment(ref _counter).ToString();

    /// <summary>Reloads the page (after <see cref="AllowRemote"/> changes).</summary>
    public void Reload() { if (_view?.CoreWebView2 is { } core) { _blockedReported = false; core.Navigate(PagePath + "?v=" + Environment64()); } }

    public void Clear()
    {
        _html = "";
        if (_view?.CoreWebView2 is { } core) core.Navigate("about:blank");
    }

    public void ZoomBy(double factor)
    {
        if (_view is not null) _view.ZoomFactor = Math.Clamp(_view.ZoomFactor * factor, 0.5, 3);
    }

    public void ResetZoom() { if (_view is not null) _view.ZoomFactor = 1; }

    /// <summary>Prints (Windows' print dialog).</summary>
    public void Print() { try { _view?.CoreWebView2?.ShowPrintUI(CoreWebView2PrintDialogKind.System); } catch (Exception ex) { Log.Warn("Print: " + ex.Message); } }

    /// <summary>Swaps the live page for a picture of it (so menus and sheets can draw on top).</summary>
    public async Task FreezeAsync()
    {
        if (_frozenNow || _view?.CoreWebView2 is not { } core || !IsVisible) { _frozenNow = true; if (_view is not null) _view.Visibility = Visibility.Hidden; return; }
        _frozenNow = true;
        int gen = ++_freezeGen;
        try
        {
            using var ms = new MemoryStream();
            await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, ms);
            if (gen != _freezeGen || !_frozenNow) return;
            ms.Position = 0;
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            var dpi = VisualTreeHelper.GetDpi(this);
            _frozen.Source = bmp;
            _frozen.Width = bmp.PixelWidth / dpi.DpiScaleX;
            _frozen.Height = bmp.PixelHeight / dpi.DpiScaleY;
            _frozen.Visibility = Visibility.Visible;
        }
        catch { }
        if (gen == _freezeGen && _frozenNow) _view.Visibility = Visibility.Hidden;
    }

    /// <summary>Back to the live page.</summary>
    public void Thaw()
    {
        if (!_frozenNow) return;
        _frozenNow = false;
        _freezeGen++;
        _frozen.Visibility = Visibility.Collapsed;
        _frozen.Source = null;
        if (_view is not null) _view.Visibility = Visibility.Visible;
    }

    public void DisposeView()
    {
        _disposed = true;
        try { _view?.Dispose(); } catch { }
        _view = null;
    }

    /// <summary>
    /// Wraps body HTML in a page with readable typography in the app's colours. <paramref name="paper"/> keeps a white
    /// page (for mail that brings its own colours).
    /// </summary>
    public static string Document(string bodyHtml, AppPalette p, double fontSize = 17, bool paper = false, string? extraCss = null)
    {
        static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
        static string Rgba(Color c) => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"rgba({c.R},{c.G},{c.B},{c.A / 255.0:0.##})");
        var bg = paper ? "#FFFFFF" : Hex(p.Solid.Color);
        var fg = paper ? "#1C1C1E" : Hex(p.Text.Color);
        var sub = paper ? "#6C6C70" : Rgba(p.SubText.Color);
        var line = paper ? "rgba(0,0,0,.13)" : Rgba(p.Line.Color);
        var card = paper ? "#F2F2F7" : Hex(p.Card.Color);
        var accent = Hex(Theme.Accent);
        var css = $$"""
            :root { color-scheme: {{(paper || p.IsLight ? "light" : "dark")}}; }
            html { -webkit-text-size-adjust: 100%; }
            body { margin: 0; padding: 20px 24px 60px; background: {{bg}}; color: {{fg}}; font: {{fontSize.ToString(System.Globalization.CultureInfo.InvariantCulture)}}px/1.55 "SF Pro Text", "Inter", "Segoe UI Variable Text", "Segoe UI", sans-serif; word-wrap: break-word; overflow-wrap: anywhere; }
            a { color: {{accent}}; }
            img, video { max-width: 100%; height: auto; border-radius: 6px; }
            figure { margin: 1em 0; } figcaption { color: {{sub}}; font-size: .85em; margin-top: .4em; }
            pre, code { font-family: "Cascadia Code", Consolas, monospace; font-size: .9em; }
            pre { background: {{card}}; padding: 12px 14px; border-radius: 10px; overflow-x: auto; white-space: pre-wrap; }
            blockquote { margin: 1em 0; padding: 0 0 0 14px; border-left: 3px solid {{line}}; color: {{sub}}; }
            table { border-collapse: collapse; max-width: 100%; }
            hr { border: 0; border-top: 1px solid {{line}}; }
            h1, h2, h3 { line-height: 1.25; }
            .meta { color: {{sub}}; font-size: .85em; }
            """;
        var sb = new StringBuilder();
        sb.Append("<!doctype html><html><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">");
        sb.Append("<style>").Append(css).Append(extraCss ?? "").Append("</style></head><body>");
        sb.Append(bodyHtml);
        sb.Append("</body></html>");
        return sb.ToString();
    }
}
