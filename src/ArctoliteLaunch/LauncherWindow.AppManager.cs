using System.Windows.Threading;
using Arctolite.Services;
using Arctolite.Services.AppManager;
using Arctolite.UI.AppManager;

namespace Arctolite;

/// <summary>
/// "Choose your apps" (first run, "New apps" after an update, Settings and the "Arctolite Apps" tile) and, once after
/// upgrading to 3.0, the offer to remove the separate app copies and Arctolite Home that earlier versions installed.
/// </summary>
public sealed partial class LauncherWindow
{
    bool _pickerShowing;
    /// <summary>Earlier separate copies found at start-up, waiting for the one-time offer (null: none, or not looked yet).</summary>
    List<FoundLegacy>? _legacyFound;

    /// <summary>Runs once the launcher is up: looks for earlier separate copies (in the background) for the one-time offer.</summary>
    void InitAppManager()
    {
        if (LegacyApps.Offered || Storage.IsPortable) return;
        var t = new Thread(() =>
        {
            List<FoundLegacy> found;
            try { found = LegacyApps.Detect(); }
            catch (Exception ex) { Log.Warn("Earlier app copies: " + ex.Message); return; }
            if (found.Count == 0) { LegacyApps.MarkOffered(); return; }
            Dispatcher.BeginInvoke(() =>
            {
                _legacyFound = found;
                if (S.General.FirstRunDone && !_pickerShowing && !_sheets.IsOpen && IsLauncherVisible) _ = ShowAppPickerIfDue();
            }, DispatcherPriority.Background);
        }) { IsBackground = true, Name = "Earlier app copies", Priority = ThreadPriority.BelowNormal };
        t.SetApartmentState(ApartmentState.STA); // reads shortcuts (shell COM)
        t.Start();
    }

    /// <summary>Opens "Choose your apps" ("--apps", the "Arctolite Apps" tile older versions put on Home).</summary>
    public void OpenArctoliteApps()
    {
        if (!IsLauncherVisible) ShowLauncher();
        Dispatcher.BeginInvoke(async () => { try { await ChooseArctoliteApps(); } catch (Exception ex) { Log.Error("Choose your apps", ex); } }, DispatcherPriority.Background);
    }

    /// <summary>A picker is waiting: "Choose your apps" / "New apps", or the one-time offer to remove earlier copies.</summary>
    bool AppPickerDue()
    {
        try
        {
            if (_legacyFound is { Count: > 0 }) return true;
            return _vm.ArctolitePickerPending().kind != PickerKind.None;
        }
        catch (Exception ex) { Log.Warn("App picker: " + ex.Message); return false; }
    }

    /// <summary>Shows whichever picker is due (after the welcome sheet), then carries on with any taskbar pin guide.</summary>
    async Task ShowAppPickerIfDue()
    {
        if (_pickerShowing || _app.IsExiting || !S.General.FirstRunDone || !AppPickerDue()) return;
        _pickerShowing = true;
        try
        {
            await Task.Delay(350);
            if (!IsLauncherVisible) return;
            var (kind, keys) = _vm.ArctolitePickerPending();
            if (kind != PickerKind.None) await ArctoliteAppChoice.ShowLaunchPicker(this, kind, keys);
            if (_legacyFound is { Count: > 0 } found)
            {
                _legacyFound = null;
                LegacyApps.MarkOffered(); // once, whatever the answer
                await LegacyAppsSheet.Offer(this, found);
            }
        }
        catch (Exception ex) { Log.Error("App picker", ex); }
        finally { _pickerShowing = false; }
        ContinuePinning();
    }

    /// <summary>Settings › Application management › Choose Arctolite apps.</summary>
    public async Task ChooseArctoliteApps()
    {
        _settings?.Close();
        await ArctoliteAppChoice.ShowLaunchPicker(this, PickerKind.None, ArctoliteApps.All.Select(a => a.Key).ToList());
    }
}
