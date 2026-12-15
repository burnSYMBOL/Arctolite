using Arctolite.Services;
using Arctolite.UI;

namespace Arctolite;

/// <summary>Hiding apps and locking them behind Windows Hello or a PIN.</summary>
public sealed partial class LauncherWindow
{
    AppLock? _appLock;

    /// <summary>Locked and hidden apps (created on first use).</summary>
    public AppLock Lock => _appLock ??= new AppLock(() => S, _data.SaveSettingsQuietly, _sheets, () => _hwnd?.Handle ?? IntPtr.Zero, m => _toast.Show(m), HoldOpenForDialog);

    /// <summary>While a system dialog (Windows Hello) is up: don't hide on focus loss, and don't sit on top of it.</summary>
    IDisposable HoldOpenForDialog()
    {
        _suppressHide++;
        bool wasTopmost = Topmost;
        Topmost = false;
        return new Release(() =>
        {
            if (wasTopmost) Topmost = true;
            if (IsLauncherVisible) Activate();
            Dispatcher.BeginInvoke(() => _suppressHide--, System.Windows.Threading.DispatcherPriority.Background);
        });
    }

    sealed class Release(Action done) : IDisposable
    {
        Action? _done = done;
        public void Dispose() { _done?.Invoke(); _done = null; }
    }

    /// <summary>Tucked away: hidden apps need unlocking again, and the App Library goes back to its folders.</summary>
    void OnLauncherHiding()
    {
        _appLock?.Relock();
        _appLibrary?.Reset();
    }

    async Task LaunchLockedApp(string appId, TileView? from)
    {
        if (await Lock.UnlockAsync("Unlock " + _lib.DisplayName(appId))) LaunchApp(appId, from, unlocked: true);
    }

    async Task SetAppLocked(string appId, bool locked)
    {
        var name = _lib.DisplayName(appId);
        var list = S.Privacy.LockedApps;
        if (locked)
        {
            if (!await Lock.CanLockAsync())
            {
                // Nothing to unlock with yet: set a PIN now (Windows Hello isn't set up or is switched off).
                if (!await _sheets.Confirm("Set a PIN first", $"To lock {name}, choose an app-lock PIN. (Windows Hello is used instead when it's set up on this PC and switched on in Settings › Privacy.)", "Set PIN")) return;
                if (!await Lock.SetPinAsync()) return;
            }
            if (!list.Contains(appId, StringComparer.OrdinalIgnoreCase)) list.Add(appId);
            _data.SaveSettingsQuietly();
            _toast.Show($"{name} is locked. Opening it asks for Windows Hello or your PIN.");
        }
        else
        {
            if (!await Lock.UnlockAsync("Remove the lock from " + name)) return;
            list.RemoveAll(x => string.Equals(x, appId, StringComparison.OrdinalIgnoreCase));
            _data.SaveSettingsQuietly();
            _toast.Show($"{name} isn't locked any more");
        }
    }

    /// <summary>Hide: off Home and out of search. It's listed under Hidden in the App Library and Settings › Privacy.</summary>
    Task HideApp(string appId)
    {
        _vm.Hide(appId); // its toast has Undo
        return Task.CompletedTask;
    }
}
