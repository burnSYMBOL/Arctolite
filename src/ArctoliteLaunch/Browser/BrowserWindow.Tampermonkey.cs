using System.Text.Json;
using System.Windows;
using Arctolite.Services;
using Arctolite.Services.Browser;
using Microsoft.Web.WebView2.Core;
using TM = Arctolite.Core.Apps.Browser.TampermonkeyScripts;

namespace Arctolite.UI.Browser;

/// <summary>
/// One-tap AdGuard userscripts for Tampermonkey (Extensions sheet). Arctolite adds and switches on Tampermonkey if
/// needed, then opens the official .user.js link in a normal tab and lets Tampermonkey take it over: Tampermonkey's own
/// install page asks the user. Arctolite's built-in .user.js handling steps aside for exactly that one navigation. If
/// Tampermonkey doesn't take the link (WebView2 may not give it the tab APIs it uses), its Utilities page opens with the
/// link on the clipboard for "Import from URL".
/// </summary>
public sealed partial class BrowserWindow
{
    /// <summary>
    /// The one official script link the tab we opened for it may carry through to Tampermonkey (not Arctolite's own
    /// installer): bound to that tab and used up by its first navigation to exactly that URL, so no page in another tab
    /// (or a later navigation) can ride on it.
    /// </summary>
    string? _tmPassUrl;
    Tab? _tmPassTab;
    TaskCompletionSource<Tab>? _tmWatch;
    string _tmWatchId = "";
    bool _tmHintShown;

    /// <summary>Called from every tab's NavigationStarting: true when a .user.js navigation should go through untouched.</summary>
    bool PassToTampermonkey(Tab t, string? uri)
    {
        if (uri is null || _tmPassTab is null || !ReferenceEquals(t, _tmPassTab) || !string.Equals(uri, _tmPassUrl, StringComparison.Ordinal) || !TM.IsOfficial(uri))
            return false;
        _tmPassTab = null; // exactly one navigation
        _tmPassUrl = null;
        return true;
    }

    /// <summary>Called from every tab's NavigationStarting: Tampermonkey opened its install page.</summary>
    void WatchTampermonkey(Tab t, string? uri)
    {
        if (_tmWatch is { } w && TM.IsInstallPage(uri, _tmWatchId)) w.TrySetResult(t);
    }

    async Task InstallWithTampermonkey(CoreWebView2Profile profile, TM.OfficialScript script)
    {
        var url = script.InstallUrl;
        if (!TM.IsOfficial(url)) return;
        try
        {
            var installed = await BrowserEngine.ListAsync(profile);
            int i = TM.Find(installed.Select(x => (x.info.Id, x.info.Name, x.info.StoreId)).ToList());
            var step = TM.NextStep(i >= 0, i >= 0 && installed[i].ext.IsEnabled);
            if (step == TM.Step.InstallTampermonkey)
            {
                Toast("Adding Tampermonkey first…");
                CoreWebView2BrowserExtension ext;
                try { ext = await BrowserEngine.InstallFromStoreAsync(profile, TM.TampermonkeyStoreId, edge: false); }
                catch (Exception ex) { Toast("Couldn't add Tampermonkey: " + ex.Message); return; }
                if (BrowserEngine.AllowsPrivate(ext.Id)) await BrowserEngine.ApplyPrivateAllowAsync(ext.Id, true);
                await RefreshExtensionBar();
            }
            else if (step == TM.Step.EnableTampermonkey)
            {
                await installed[i].ext.EnableAsync(true);
                await BrowserEngine.RememberEnabledAsync(installed[i].ext.Id, true);
                await RefreshExtensionBar();
                Toast("Tampermonkey switched back on");
            }
            if (step != TM.Step.OpenScript)
            {
                installed = await BrowserEngine.ListAsync(profile);
                i = TM.Find(installed.Select(x => (x.info.Id, x.info.Name, x.info.StoreId)).ToList());
                if (i < 0 || !installed[i].ext.IsEnabled) { Toast("Tampermonkey isn't ready. Try again in a moment."); return; }
                // No engine event says an extension's service worker is listening yet: give it a moment to start.
                await Task.Delay(1500);
            }
            var engineId = installed[i].info.Id;
            await HandToTampermonkey(engineId, script);
        }
        catch (Exception ex) { Log.Warn("Tampermonkey install: " + ex.Message); Toast("Couldn't hand the script to Tampermonkey: " + ex.Message); }
    }

    async Task HandToTampermonkey(string engineId, TM.OfficialScript script)
    {
        var url = script.InstallUrl;
        var watch = new TaskCompletionSource<Tab>(TaskCreationOptions.RunContinuationsAsynchronously);
        _tmWatch = watch;
        _tmWatchId = engineId;
        Tab? page = null;
        Tab opened;
        try
        {
            opened = NewTab(url);
            // Bound to the new tab before it can navigate (its engine starts asynchronously).
            _tmPassTab = opened;
            _tmPassUrl = url;
            if (await Task.WhenAny(watch.Task, Task.Delay(TimeSpan.FromSeconds(8))) == watch.Task) page = await watch.Task;
        }
        finally
        {
            if (_tmWatch == watch) _tmWatch = null;
            _tmPassTab = null;
            _tmPassUrl = null;
        }
        if (page is not null)
        {
            Toast($"Tampermonkey is showing {script.Name}: tap Install there.");
            await CheckUserScriptsApi(page, url);
            return;
        }
        // Tampermonkey didn't take the link over: its Utilities page, with the link ready to paste.
        try { Clipboard.SetText(url); } catch { }
        var utils = TM.UtilitiesPage(engineId);
        if (_tabs.Contains(opened) && opened.Core is { } c) c.Navigate(utils);
        else opened = NewTab(utils);
        bool builtIn = await Sheet(() => Sheets.Confirm("Finish in Tampermonkey",
            $"Tampermonkey didn't pick up the link by itself here. Its Utilities page is open and the {script.Name} link is copied: paste it into “Import from URL”, tap Import, then Install.\n\n" +
            "Or let Arctolite's own user scripts (Page menu › User scripts) install it instead. Don't use both for the same script.",
            "Use Arctolite's user scripts", cancel: "OK"));
        if (builtIn) { await InstallScriptFromUrl(url); return; }
        await CheckUserScriptsApi(opened, url);
    }

    /// <summary>
    /// Asks one of Tampermonkey's pages whether chrome.userScripts works. Chromium hides it until "Allow User Scripts"
    /// (or Developer mode) is on, and WebView2 has no extensions page with that switch, so a script can install in
    /// Tampermonkey and still not run. Tampermonkey also says so on its own dashboard; this just makes it plain.
    /// </summary>
    async Task CheckUserScriptsApi(Tab t, string url)
    {
        if (_tmHintShown || t.Core is not { } core) return;
        try
        {
            if (t.Loading)
            {
                var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                void Done(object? s, CoreWebView2NavigationCompletedEventArgs e) => loaded.TrySetResult();
                core.NavigationCompleted += Done;
                try { await Task.WhenAny(loaded.Task, Task.Delay(TimeSpan.FromSeconds(6))); }
                finally { core.NavigationCompleted -= Done; }
            }
            if (!TM.IsInstallPage(core.Source, _tmWatchId) && !(core.Source ?? "").StartsWith("chrome-extension://" + _tmWatchId + "/", StringComparison.OrdinalIgnoreCase)) return;
            var args = JsonSerializer.Serialize(new { expression = TM.ProbeExpression, awaitPromise = true, returnByValue = true });
            var reply = await core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", args);
            var api = TM.ParseProbe(reply);
            Log.Info("Tampermonkey userScripts API: " + api);
            if (api != TM.UserScriptsApi.Unavailable) return;
            _tmHintShown = true;
            bool builtIn = await Sheet(() => Sheets.Confirm("Tampermonkey may not run scripts here",
                "Chromium only lets Tampermonkey run user scripts once its “Allow User Scripts” switch (or Developer mode) is on, and the browser engine Arctolite uses has no extensions page with that switch. " +
                "The script can still install in Tampermonkey, but it may not run.\n\nArctolite's own user scripts (Page menu › User scripts) can run it instead. Don't use both for the same script.",
                "Use Arctolite's user scripts", cancel: "Keep Tampermonkey"));
            if (builtIn) await InstallScriptFromUrl(url);
        }
        catch (Exception ex) { Log.Info("Tampermonkey userScripts check: " + ex.Message); }
    }
}
