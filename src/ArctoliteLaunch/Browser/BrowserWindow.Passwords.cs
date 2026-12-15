using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Arctolite.Core.Apps.Browser;
using Arctolite.Services;
using Arctolite.Services.Browser;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Arctolite.UI.Browser;

/// <summary>
/// Password managers and the extension plumbing they need: extensions in private tabs, the native messaging bridge
/// (iCloud Passwords), extension keyboard shortcuts (Bitwarden's Ctrl+Shift+L), the key button (iCloud Passwords app)
/// and pop-out panel windows. Arctolite never reads, keeps or types anyone's passwords: the extensions and apps do.
/// </summary>
public sealed partial class BrowserWindow
{
    /// <summary>One bridge per profile across windows (two would start every host twice), owned by the window that made it.</summary>
    static readonly Dictionary<string, (NativeBridge bridge, BrowserWindow owner)> Bridges = new();
    static bool _bridgeStarting;
    List<string> _nativeIds = new();
    /// <summary>Extension shortcuts Arctolite runs itself (WebView2 has no browser UI to run extension commands).</summary>
    List<(ExtensionShortcut key, BrowserEngine.ExtensionInfo info)> _extKeys = new();
    GlassButton? _pwBtn;
    BrowserEngine.ExtensionInfo? _icloud;

    const string NormalProfileKey = "";

    void BuildPasswordButton()
    {
        // The key: iCloud Passwords' panel, and its Windows app (copy a login from there). Shown when the extension is in.
        _pwBtn = Round("", "Passwords", () => _ = PasswordsMenu(), 46);
        _pwBtn.Visibility = Visibility.Collapsed;
        _right.Children.Insert(_right.Children.IndexOf(_extBar) + 1, _pwBtn);
        BrowserEngine.PrivateSessionEnded += OnPrivateSessionEnded;
        Closed += (_, _) =>
        {
            BrowserEngine.PrivateSessionEnded -= OnPrivateSessionEnded;
            foreach (var key in Bridges.Where(b => b.Value.owner == this).Select(b => b.Key).ToList()) { Bridges[key].bridge.Dispose(); Bridges.Remove(key); }
        };
    }

    void OnPrivateSessionEnded()
    {
        foreach (var key in Bridges.Keys.Where(k => k != NormalProfileKey).ToList()) { Bridges[key].bridge.Dispose(); Bridges.Remove(key); }
    }

    /// <summary>After the extension list is read: shortcuts, the key button, and the bridge for extensions that talk to Windows apps.</summary>
    async Task RefreshPasswordHelpers(List<(CoreWebView2BrowserExtension ext, BrowserEngine.ExtensionInfo info)> list)
    {
        var on = list.Where(x => x.ext.IsEnabled && x.info.Folder.Length > 0).Select(x => x.info).ToList();
        var read = await Task.Run(() => on.Select(i =>
        {
            string json = "";
            try { json = File.ReadAllText(Path.Combine(i.Folder, "manifest.json")); } catch { }
            return (info: i, keys: ExtensionManifest.Shortcuts(json), native: ExtensionManifest.DeclaresNativeMessaging(json));
        }).ToList());
        _extKeys = read.SelectMany(r => r.keys.Where(k => ExtensionManifest.OpensPanel(k.Command, KnownExtensions.PasswordManager(r.info.Id, r.info.Name, r.info.StoreId))).Select(k => (k, r.info))).ToList();
        _nativeIds = read.Where(r => r.native).Select(r => r.info.Id).ToList();
        _icloud = on.FirstOrDefault(i => KnownExtensions.PasswordManager(i.Id, i.Name, i.StoreId) == PasswordManagerKind.ICloudPasswords);
        if (_pwBtn is not null) _pwBtn.Visibility = _icloud is not null ? Visibility.Visible : Visibility.Collapsed;
        await EnsureBridge(NormalProfileKey, null, _nativeIds);
        if (_tabs.Any(t => t.Private && t.Core is not null)) await EnsurePrivateBridge();
    }

    async Task EnsureBridge(string key, Func<CoreWebView2Environment, CoreWebView2ControllerOptions>? options, List<string> ids)
    {
        if (!_s.NativeAppBridge) { foreach (var k in Bridges.Keys.ToList()) { Bridges[k].bridge.Dispose(); Bridges.Remove(k); } return; }
        if (ids.Count == 0) return;
        if (Bridges.TryGetValue(key, out var have)) { foreach (var id in ids) have.bridge.Want(id); return; }
        if (_bridgeStarting) return;
        _bridgeStarting = true;
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;
            var env = await BrowserEngine.Environment();
            var b = await NativeBridge.StartAsync(env, hwnd, options?.Invoke(env), ids);
            if (b is not null) Bridges[key] = (b, this);
        }
        catch (Exception ex) { Log.Info("Native bridge: " + ex.Message); }
        finally { _bridgeStarting = false; }
    }

    /// <summary>The private session's throwaway profile has its own copies of the extensions, so its own bridge.</summary>
    Task EnsurePrivateBridge()
    {
        if (!BrowserEngine.PrivateUsesProfile) return Task.CompletedTask;
        var ids = _nativeIds.Where(BrowserEngine.AllowsPrivate).ToList();
        return EnsureBridge("private", env => BrowserEngine.PrivateOptions(env, tab: false), ids);
    }

    /// <summary>An extension's shortcut pressed (Bitwarden: Ctrl+Shift+L, Ctrl+Shift+Y): its panel opens on this page.</summary>
    bool TryExtensionShortcut(KeyEventArgs e)
    {
        if (_extKeys.Count == 0) return false;
        var mods = Keyboard.Modifiers;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        string name = key switch
        {
            >= Key.A and <= Key.Z => key.ToString(),
            >= Key.D0 and <= Key.D9 => ((int)(key - Key.D0)).ToString(),
            Key.OemComma => "Comma", Key.OemPeriod => "Period", Key.Space => "Space", Key.Home => "Home", Key.End => "End",
            Key.PageUp => "PageUp", Key.PageDown => "PageDown", Key.Insert => "Insert", Key.Delete => "Delete",
            Key.Up => "Up", Key.Down => "Down", Key.Left => "Left", Key.Right => "Right",
            _ => "",
        };
        if (name.Length == 0) return false;
        foreach (var (k, info) in _extKeys)
        {
            if (!string.Equals(k.Key, name, StringComparison.OrdinalIgnoreCase) || k.Ctrl != mods.HasFlag(ModifierKeys.Control) || k.Shift != mods.HasFlag(ModifierKeys.Shift) || k.Alt != mods.HasFlag(ModifierKeys.Alt)) continue;
            _ = OpenExtensionPage(info, popup: true, anchor: _extBar.Children.OfType<GlassButton>().FirstOrDefault(b => Equals(b.Tag, info.Id)));
            return true;
        }
        return false;
    }

    /// <summary>The key button: iCloud Passwords' panel, and its Windows app with this site's name ready to paste into its search.</summary>
    async Task PasswordsMenu()
    {
        var items = new List<MenuItemSpec>();
        var site = _cur is { } c && Uri.TryCreate(c.Url, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" ? u.Host : null;
        if (_icloud is { } ic && ic.Popup is not null) items.Add(new("", "iCloud Passwords (fill on this page)", () => OpenExtensionPage(ic, popup: true, anchor: _pwBtn)));
        items.Add(new("", site is null ? "Open the iCloud Passwords app" : "Open the iCloud Passwords app (copies “" + site + "” to search)", () => _ = OpenICloudApp(site)));
        await Menu("Passwords", items, _pwBtn ?? _extMore);
    }

    async Task OpenICloudApp(string? site)
    {
        if (site is not null) { try { Clipboard.SetText(site); } catch { } }
        if (await ICloudPasswordsApp.OpenAsync())
            Toast(site is null ? "Copy a login there, then paste it into the page." : "Paste (Ctrl+V) into its search, then copy the login into the page.");
        else Toast("iCloud Passwords comes with iCloud for Windows: its Microsoft Store page is opening.");
    }

    /// <summary>After iCloud Passwords is added: it only works with iCloud for Windows (its helper app) installed.</summary>
    async Task CheckICloudForWindows()
    {
        if (await ICloudPasswordsApp.InstalledAsync()) { Toast("iCloud Passwords: open it from the key button and enter the code iCloud for Windows shows."); return; }
        if (await Sheet(() => Sheets.Confirm("iCloud for Windows needed", "iCloud Passwords gets your passwords from the iCloud for Windows app (free, from Apple). Install it, sign in, turn on Passwords, then open iCloud Passwords here.", "Get iCloud for Windows")))
            _ = ICloudPasswordsApp.OpenAsync();
    }

    /// <summary>Where a panel's "new window" goes: a pop-out panel window of ours, or a tab.</summary>
    void OpenFromPanel(string extensionId, string url, bool popupType, double width, double height, bool forPrivate)
    {
        if (ExtensionPageShims.RouteWindow(url, popupType, extensionId) is not { } r) return;
        if (r.kind == "tab") { NewTab(r.url, isPrivate: forPrivate); Activate(); return; }
        var w = NewPanel(r.url, PanelName(extensionId), extensionId, popout: true, forPrivate);
        w.Width = width >= 200 ? Math.Min(width, 900) : 380;
        w.Height = height >= 200 ? Math.Min(height, 900) : 630;
        w.Left = Left + Math.Max(8, ActualWidth - w.Width - 24);
        w.Top = Top + 90;
        w.Show();
    }

    readonly Dictionary<string, string> _extNames = new();
    string PanelName(string id) => _extNames.TryGetValue(id, out var n) ? n : "Extension";

    ExtensionPopup NewPanel(string url, string name, string extensionId, bool popout, bool forPrivate)
    {
        _extNames[extensionId] = name;
        var target = _cur is { Core: { } core } ? core.Source : null;
        if (target is not null && !target.StartsWith("http", StringComparison.OrdinalIgnoreCase)) target = null;
        return new ExtensionPopup(url, name, extensionId, target, forPrivate, popout, new Rect(Left, Top, ActualWidth, ActualHeight),
            (u, popupType, w, h) => OpenFromPanel(extensionId, u, popupType, w, h, forPrivate))
        { Owner = this, Topmost = Topmost }; // owned: stays above a full-screen (topmost) browser
    }
}

/// <summary>
/// An extension's toolbar panel in a small window above the browser (closes when you tap elsewhere), or — popped out —
/// a small window of its own. WebView2 shows extension pages as tabs, so a shim tells the page which site you're on
/// (<see cref="ExtensionPageShims"/>), and the window sizes itself to the page like Chrome's popups.
/// </summary>
sealed class ExtensionPopup : Window
{
    readonly WebView2 _view = new();
    readonly bool _popout;

    /// <param name="openWindow">The page asked for a window (url, popup type, width, height).</param>
    public ExtensionPopup(string url, string name, string extensionId, string? targetUrl, bool forPrivate, bool popout, Rect browser, Action<string, bool, double, double> openWindow)
    {
        _popout = popout;
        Title = name;
        WindowStyle = WindowStyle.ToolWindow;
        ResizeMode = ResizeMode.CanResize;
        ShowInTaskbar = popout;
        Background = new SolidColorBrush(Theme.IsDark ? Color.FromRgb(0x1C, 0x1C, 0x1E) : Colors.White);
        Content = _view;
        if (!popout) Deactivated += (_, _) => { try { Close(); } catch { } };
        Closed += (_, _) => { try { _view.Dispose(); } catch { } };
        Loaded += async (_, _) =>
        {
            try
            {
                var env = await BrowserEngine.Environment();
                if (forPrivate) await _view.EnsureCoreWebView2Async(env, BrowserEngine.PrivateOptions(env, tab: false));
                else await _view.EnsureCoreWebView2Async(env);
                var core = _view.CoreWebView2;
                if (forPrivate) await BrowserEngine.PrivateReady(core.Profile);
                try { await core.AddScriptToExecuteOnDocumentCreatedAsync(ExtensionPageShims.PopupShim(targetUrl, popout, browser.Left, browser.Top, browser.Width, browser.Height)); }
                catch (Exception ex) { Log.Info("Extension panel shim: " + ex.Message); }
                core.WindowCloseRequested += (_, _) => Close();
                core.DocumentTitleChanged += (_, _) => { if (!string.IsNullOrWhiteSpace(core.DocumentTitle) && !core.DocumentTitle.StartsWith("chrome-extension:", StringComparison.OrdinalIgnoreCase)) Title = core.DocumentTitle; };
                core.NewWindowRequested += (_, e) =>
                {
                    e.Handled = true; // never a bare engine window: ours, or a tab
                    var f = e.WindowFeatures;
                    openWindow(e.Uri, f.HasSize, f.HasSize ? f.Width : 0, f.HasSize ? f.Height : 0);
                };
                core.WebMessageReceived += (_, e) =>
                {
                    try
                    {
                        if (!e.Source.StartsWith("chrome-extension://" + extensionId + "/", StringComparison.OrdinalIgnoreCase)) return;
                        using var d = JsonDocument.Parse(e.WebMessageAsJson);
                        var m = d.RootElement;
                        if (m.ValueKind != JsonValueKind.Object || !m.TryGetProperty("t", out var t) || t.GetString() != "arctolite-window") return;
                        openWindow(m.GetProperty("url").GetString() ?? "", m.TryGetProperty("popup", out var p) && p.ValueKind == JsonValueKind.True,
                            m.TryGetProperty("width", out var w) && w.TryGetDouble(out var wd) ? wd : 0, m.TryGetProperty("height", out var h) && h.TryGetDouble(out var hd) ? hd : 0);
                    }
                    catch (Exception ex) { Log.Info("Extension panel message: " + ex.Message); }
                };
                core.NavigationCompleted += (_, _) =>
                {
                    try { _view.Focus(); } catch { }
                    if (!_popout) _ = FitToPage(core);
                };
                core.Navigate(url);
            }
            catch (Exception ex) { Log.Info("Extension panel: " + ex.Message); Close(); }
        };
    }

    /// <summary>Grows to the page's own size (Bitwarden is 480 wide) — never shrinks below what it opened at, and keeps its right edge.</summary>
    async Task FitToPage(CoreWebView2 core)
    {
        foreach (var delay in new[] { 150, 600, 1500 })
        {
            await Task.Delay(delay);
            if (!IsLoaded) return;
            try
            {
                using var d = JsonDocument.Parse(await core.ExecuteScriptAsync(ExtensionPageShims.MeasureScript));
                if (d.RootElement.ValueKind != JsonValueKind.Array || d.RootElement.GetArrayLength() < 2) continue;
                double cw = d.RootElement[0].GetDouble(), ch = d.RootElement[1].GetDouble();
                if (cw <= 0 || ch <= 0) continue;
                double frameW = ActualWidth - _view.ActualWidth, frameH = ActualHeight - _view.ActualHeight;
                var area = SystemParameters.WorkArea;
                var (w, h) = PopupSizing.Fit(Math.Max(cw, _view.ActualWidth), Math.Max(ch, _view.ActualHeight), area.Width, area.Height);
                double right = Left + ActualWidth;
                if (w + frameW > ActualWidth + 1) { Width = w + frameW; Left = Math.Max(area.Left + 8, right - Width); }
                if (h + frameH > ActualHeight + 1) Height = Math.Min(h + frameH, area.Bottom - Top - 8);
            }
            catch { }
        }
    }
}
