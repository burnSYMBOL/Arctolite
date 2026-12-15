using Arctolite.UI;

namespace Arctolite;

/// <summary>The App Library page, after the last Home page (Settings › Layout › Home › App Library).</summary>
public sealed partial class LauncherWindow
{
    AppLibraryView? _appLibrary;

    void SetUpAppLibrary()
    {
        var lib = _appLibrary = new AppLibraryView(_vm);
        lib.AppActivated += id => LaunchApp(id, null);
        lib.AppContextRequested += (id, el) => ShowAppMenu(id, null, BoundsInRoot(el), null);
        lib.HiddenRequested += async () => { if (await Lock.UnlockHiddenAsync()) lib.ShowHidden(); };
        // Hiding, renaming or a new icon changes what the library shows.
        _vm.LayoutChanged += _ => lib.Invalidate();
        _home.Library = lib;
    }
}
