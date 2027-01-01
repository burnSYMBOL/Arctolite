using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using Arctolite.Core.Notifications;
using Arctolite.Services;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace Arctolite.UI.Notifications;

/// <summary>
/// "Show Windows notifications in Arctolite" (opt-in, Settings › Notifications): other apps' notifications — Phone
/// Link's texts and calls, Teams, Outlook… — appear as Arctolite banners and in Notification Center.
/// <para>
/// Windows only lets an app read other apps' notifications through <see cref="UserNotificationListener"/>, which needs
/// (1) package identity with the <c>userNotificationListener</c> capability — for an unpackaged exe like Arctolite that
/// means a "package with external location" (sparse package, <see cref="IdentityPackage"/>), and (2) the user's yes in
/// Windows' own permission prompt (revocable in Windows Settings › Privacy &amp; security › Notifications). Nothing is
/// read until both are given and the user switched this on. Without identity, Arctolite's own sources still work:
/// Arctolite Messages reads Phone Link's texts and raises its own banners.
/// </para>
/// </summary>
internal static class WindowsNotificationMirror
{
    const int AppModelErrorNoPackage = 15700;
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern int GetCurrentPackageFullName(ref int length, StringBuilder? name);

    /// <summary>Arctolite.exe is running with package identity (the identity package is registered and matches).</summary>
    public static bool HasIdentity
    {
        get
        {
            try
            {
                int len = 0;
                return GetCurrentPackageFullName(ref len, null) != AppModelErrorNoPackage;
            }
            catch { return false; }
        }
    }

    static DispatcherTimer? _poll;
    static readonly HashSet<uint> Seen = new();
    static bool _seeded, _busy, _eventHooked;

    /// <summary>The listener's access status: 0 unspecified, 1 allowed, 2 denied (-1 when it can't be asked: no identity).</summary>
    public static int Access
    {
        get
        {
            if (!HasIdentity) return -1;
            try { return (int)UserNotificationListener.Current.GetAccessStatus(); }
            catch (Exception ex) { Log.Warn("Notification listener status: " + ex.Message); return -1; }
        }
    }

    public static MirrorStage Stage => MirrorRules.Stage(NotificationHub.Settings.MirrorWindows, HasIdentity, Math.Max(0, Access));

    /// <summary>At start-up: only when the user switched it on and Windows already allowed it (never prompts by itself).</summary>
    public static void StartIfOptedIn()
    {
        // The opt-in and identity first: Windows' listener isn't touched otherwise.
        if (!NotificationHub.Settings.MirrorWindows || !HasIdentity) return;
        if (Stage == MirrorStage.Running) Run();
    }

    /// <summary>The user switched it on in Settings: ask Windows (its own prompt, UI thread), then start. Returns the stage.</summary>
    public static async Task<MirrorStage> EnableAsync()
    {
        NotificationHub.UpdateSettings(s => s.MirrorWindows = true);
        if (!HasIdentity) return MirrorStage.NeedsIdentity;
        try
        {
            var status = await UserNotificationListener.Current.RequestAccessAsync();
            Log.Note("Windows notifications: access " + status);
            if (status == UserNotificationListenerAccessStatus.Allowed) Run();
        }
        catch (Exception ex) { Log.Warn("Notification listener request: " + ex.Message); }
        return Stage;
    }

    public static void Disable()
    {
        NotificationHub.UpdateSettings(s => s.MirrorWindows = false);
        _poll?.Stop();
        Seen.Clear();
        _seeded = false;
    }

    static void Run()
    {
        if (_poll is null)
        {
            // Polling is the reliable way for a desktop app; the event (when Windows raises it) just checks sooner.
            _poll = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(3) };
            _poll.Tick += async (_, _) => await Scan();
        }
        _poll.Start();
        if (!_eventHooked)
        {
            try
            {
                UserNotificationListener.Current.NotificationChanged += (_, e) =>
                {
                    if (e.ChangeKind == UserNotificationChangedKind.Added) Application.Current?.Dispatcher.BeginInvoke(async () => await Scan());
                };
                _eventHooked = true;
            }
            catch (Exception ex) { Log.Info("Notification listener event unavailable (polling instead): " + ex.Message); _eventHooked = true; }
        }
        _ = Scan();
    }

    static async Task Scan()
    {
        if (_busy || !NotificationHub.Settings.MirrorWindows) return;
        _busy = true;
        try
        {
            var listener = UserNotificationListener.Current;
            if (listener.GetAccessStatus() != UserNotificationListenerAccessStatus.Allowed) { _poll?.Stop(); return; }
            var list = await listener.GetNotificationsAsync(NotificationKinds.Toast);
            var fresh = new List<HubNotification>();
            foreach (var un in list)
            {
                try
                {
                    if (!Seen.Add(un.Id) || !_seeded) continue; // the first scan only learns what's already there
                    var aumid = un.AppInfo?.AppUserModelId ?? "";
                    if (aumid.Length == 0 || MirrorRules.IsOwn(aumid)) continue;
                    var binding = un.Notification?.Visual?.GetBinding(KnownNotificationBindings.ToastGeneric);
                    var texts = binding?.GetTextElements().Select(t => t.Text).Where(t => !string.IsNullOrWhiteSpace(t)).ToList() ?? new();
                    if (texts.Count == 0) continue;
                    string name = "";
                    try { name = un.AppInfo?.DisplayInfo?.DisplayName ?? ""; } catch { }
                    fresh.Add(new HubNotification
                    {
                        App = "win:" + aumid, AppName = name.Length > 0 ? name : MirrorRules.IsPhoneLink(aumid) ? "Phone Link" : "Windows",
                        Title = texts[0], Body = string.Join("\n", texts.Skip(1)), Tag = "win:" + un.Id, Kind = "windows",
                        TimeUtc = un.CreationTime.UtcDateTime, Source = NotificationSource.Windows,
                    });
                }
                catch (Exception ex) { Log.Info("A Windows notification couldn't be read: " + ex.Message); }
            }
            // Forget ids Windows no longer has (dismissed there).
            Seen.IntersectWith(list.Select(u => u.Id));
            _seeded = true;
            foreach (var n in fresh) NotificationHub.FromWindows(n);
        }
        catch (Exception ex) { Log.Warn("Windows notifications: " + ex.Message); }
        finally { _busy = false; }
    }

    /// <summary>Opens a Windows app by its AppUserModelID (shell:AppsFolder), e.g. Phone Link from its notification.</summary>
    public static void OpenApp(string aumid)
    {
        if (aumid.Length == 0 || aumid.IndexOfAny(new[] { '"', ' ', '&', '|' }) >= 0) return; // an AppUserModelID, nothing else
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "shell:AppsFolder\\" + aumid) { UseShellExecute = false }); }
        catch (Exception ex) { Log.Warn("Open " + aumid + ": " + ex.Message); }
    }

    // ───────── the identity package ─────────

    /// <summary>The folder with the generated AppxManifest.xml and how-to (for building the identity package).</summary>
    public static string IdentityFolder => Path.Combine(Storage.DataDir, "identity");

    /// <summary>The signed identity package beside Arctolite.exe, if one was put there.</summary>
    public static string? PackageBesideExe
    {
        get { var p = Path.Combine(Storage.ExeDir, IdentityPackage.MsixFileName); return File.Exists(p) ? p : null; }
    }

    /// <summary>Writes AppxManifest.xml (signed and unsigned variants) and a README into <see cref="IdentityFolder"/> (background thread).</summary>
    public static Task<string> WriteManifestsAsync() => Task.Run(() =>
    {
        var dir = IdentityFolder;
        Directory.CreateDirectory(Path.Combine(dir, "signed"));
        Directory.CreateDirectory(Path.Combine(dir, "unsigned"));
        var exe = Path.GetFileName(Storage.ExePath);
        File.WriteAllText(Path.Combine(dir, "signed", "AppxManifest.xml"), IdentityPackage.Manifest(Storage.Version, exe));
        File.WriteAllText(Path.Combine(dir, "unsigned", "AppxManifest.xml"), IdentityPackage.Manifest(Storage.Version, exe, unsigned: true));
        File.WriteAllText(Path.Combine(dir, "README.txt"), $"""
Arctolite — reading Windows notifications (optional)

Windows lets an app read other apps' notifications only if the app has package identity with the
userNotificationListener capability, and you allow it in Windows' prompt. Arctolite.exe is a plain exe, so it
needs an identity package ("package with external location"):

1. Build:   MakeAppx.exe pack /o /nv /d signed /p {IdentityPackage.MsixFileName}
2. Sign:    SignTool.exe sign /fd SHA256 /f <your certificate>.pfx /p <password> {IdentityPackage.MsixFileName}
            (the certificate's subject must be "{IdentityPackage.SignedPublisher}" or edit Publisher in the manifest;
            a self-signed certificate must be in Cert:\CurrentUser\TrustedPeople).
            Windows 11 test alternative: pack the "unsigned" folder and install it with
            Add-AppxPackage -Path {IdentityPackage.MsixFileName} -ExternalLocation "<Arctolite folder>" -AllowUnsigned (admin).
3. Put {IdentityPackage.MsixFileName} beside Arctolite.exe and press "Register" in Settings › Notifications
   (or: Add-AppxPackage -Path {IdentityPackage.MsixFileName} -ExternalLocation "<Arctolite folder>").
4. Arctolite.exe must be built with the identity manifest (dotnet publish -p:ArctoliteIdentity=true), whose
   <msix> element is:
   {IdentityPackage.AppManifestElement()}

Remove it any time: Get-AppxPackage {IdentityPackage.PackageName} | Remove-AppxPackage
""");
        return dir;
    });

    /// <summary>
    /// Registers the signed identity package beside Arctolite.exe for this user, with Arctolite's folder as its external
    /// location (no admin). Null when it worked, else what went wrong. Never in a portable copy.
    /// </summary>
    public static async Task<string?> RegisterAsync()
    {
        if (Storage.IsPortable) return "A portable copy doesn't register anything with Windows.";
        if (PackageBesideExe is not { } msix) return $"Put {IdentityPackage.MsixFileName} beside {Path.GetFileName(Storage.ExePath)} first.";
        try
        {
            var pm = new Windows.Management.Deployment.PackageManager();
            var options = new Windows.Management.Deployment.AddPackageOptions { ExternalLocationUri = new Uri(Storage.ExeDir + Path.DirectorySeparatorChar) };
            var result = await pm.AddPackageByUriAsync(new Uri(msix), options);
            if (result.ExtendedErrorCode is { } err && err.HResult != 0)
                return $"{result.ErrorText} (0x{err.HResult:X8})";
            Log.Note("Identity package registered; restart Arctolite to use it");
            return null;
        }
        catch (Exception ex) { Log.Warn("Identity package: " + ex.Message); return ex.Message; }
    }
}
