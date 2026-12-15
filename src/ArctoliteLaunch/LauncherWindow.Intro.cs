using System.Windows.Threading;
using Arctolite.Services;
using Arctolite.UI;

namespace Arctolite;

/// <summary>The paged intro: first run (before setup), replayed from Settings, and offered once to people who set up before it existed.</summary>
public sealed partial class LauncherWindow
{
    bool _introShowing, _whatsNewAsked;

    /// <summary>
    /// First run: the intro, then the setup sheet (without what the intro's pages already set), then "Choose your
    /// apps" (unless the intro's apps page answered it).
    /// </summary>
    async Task FirstRunFlow()
    {
        IntroResult? intro = null;
        BeginSetupMode();
        try
        {
            if (IntroPolicy.ShowOnFirstRun(S.General.FirstRunDone, S.General.IntroSeen))
            {
                _introShowing = true;
                try { intro = await IntroTour.Show(this, firstRun: true); }
                catch (Exception ex) { Log.Error("Intro", ex); }
                finally { _introShowing = false; }
            }
            else if (IntroResume.ResumeSetupOnly(S.General.FirstRunDone, S.General.IntroSeen))
            {
                // Closed after the intro, before setup was done: setup again, without what the intro already covered.
                intro = new IntroResult(IntroEnd.Done, IntroResume.ParseSeen(S.General.IntroResumeSeen));
            }
            await UI.Sheets.Welcome(this, intro);
        }
        finally { EndSetupMode(); }
        await ShowAppPickerIfDue();
        // Setup's done: the hands-on tutorial on the real home screen (LauncherWindow.Tutorial.cs).
        if (TutorialRules.ShowAfterSetup(S.General.FirstRunDone, SafeMode)) _ = StartTutorialAfterSetup();
    }

    // ───────── the launcher while the intro or setup is open ─────────

    int _setupMode;

    /// <summary>
    /// The intro or the setup sheet is open. Then the launcher behaves like an ordinary window, so you can go and do
    /// something else (allow Arctolite in a firewall such as simplewall, read a page) and come back:
    /// <list type="bullet">
    /// <item>not topmost: other windows come in front of it;</item>
    /// <item>never put away on focus loss, and it keeps a taskbar button (Alt+Tab and the taskbar bring it back);</item>
    /// <item>minimizing or hiding it (taskbar button, Win+D, the hotkey) leaves the intro/setup exactly as it was —
    ///   same page, same inputs, downloads carrying on — and showing it again (taskbar, Alt+Tab, hotkey, tray) is
    ///   there again. Only Skip or Done ends it.</item>
    /// </list>
    /// </summary>
    bool InSetupMode => _setupMode > 0;

    void BeginSetupMode()
    {
        if (_setupMode++ > 0) return;
        Log.Note("Setup mode: the launcher is an ordinary window until the intro and setup are done");
        ShowInTaskbar = true;
        Topmost = false;
    }

    void EndSetupMode()
    {
        if (_setupMode == 0 || --_setupMode > 0) return;
        Log.Note("Setup mode ended");
        ShowInTaskbar = S.General.TaskbarButton;
        // Tucked away on the taskbar meanwhile, with the taskbar button off: hidden, as it would have been (no stub).
        if (_minimizedToTaskbar && !S.General.TaskbarButton) { _minimizedToTaskbar = false; SetState(System.Windows.WindowState.Normal); Hide(); }
        if (!_behindApp) Topmost = true;
        if (Shown && !_hiding && !_behindApp) PositionOnTargetScreen();
    }

    /// <summary>Topmost again after a hide or when back in front: not while the intro or setup is open.</summary>
    bool WantsTopmost => !InSetupMode;

    /// <summary>Settings › General › Show the intro again.</summary>
    public async Task ShowIntro()
    {
        if (_introShowing) return;
        _settings?.Close();
        if (!IsLauncherVisible) ShowLauncher();
        _introShowing = true;
        IntroResult result;
        BeginSetupMode();
        try { result = await IntroTour.Show(this, firstRun: false); }
        catch (Exception ex) { Log.Error("Intro", ex); return; }
        finally { _introShowing = false; EndSetupMode(); }
        if (result.Apps is { } apps)
        {
            try { UI.AppManager.ArctoliteAppChoice.Apply(this, apps.Shown, apps.Ticked); }
            catch (Exception ex) { Log.Error("Intro apps", ex); }
        }
    }

    /// <summary>Set up before the intro existed: ask once, gently, whether to see it. Never forced.</summary>
    bool OfferWhatsNewIfDue(bool justUpdated)
    {
        if (SafeMode || _whatsNewAsked || !IntroPolicy.OfferWhatsNew(S.General.FirstRunDone, S.General.IntroSeen, S.General.IntroOffered)) return false;
        _whatsNewAsked = true;
        Dispatcher.BeginInvoke(async () =>
        {
            await Task.Delay(justUpdated ? 2500 : 900);
            if (!IsLauncherVisible || _sheets.IsOpen || _settings.IsOpen) { _whatsNewAsked = false; return; } // busy: ask next time
            S.General.IntroOffered = true;
            _data.SettingsUpdated();
            if (await _sheets.Confirm("See what's new?", $"{Brand.Name} has a short illustrated tour: your home screen, widgets (touch and hold to customize), edges, Arctolite Center and looks. Go through it page by page or jump to a topic.", "Show me"))
                await ShowIntro();
        }, DispatcherPriority.Background);
        return true;
    }
}
