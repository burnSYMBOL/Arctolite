# Notifications and Live Activities

Every Arctolite notification goes through one hub, so they all look and behave the same: an iOS-style banner,
a history in Notification Center beside Arctolite Center, per-app switches and Do not disturb.

## Pieces

| What | Where |
| --- | --- |
| Rules (who may notify, banner or Windows toast, Do not disturb, history, grouping, dedupe, banner stack, Live Activities, Almanac plan) | `src/Arctolite.Core/Notifications/` — tests in `tests/Arctolite.Tests/NotificationHubTests.cs` |
| The hub (history `notifications.json`, settings `notification-settings.json`, posting, opening deep links) | `UI/Notifications/NotificationHub.cs` |
| Banners (top centre, topmost, never takes focus; tap opens, swipe up or × puts away, pointer holds) | `UI/Notifications/BannerWindow.cs` |
| Notification Center (a column beside Arctolite Center, left or right) | `UI/Notifications/NotificationColumn.cs` |
| Live Activities API, the pill by the AI island, the Home strip | `UI/Notifications/LiveActivities.cs`, `LivePill.cs` |
| Per-app helpers (digests, Clock's timers, Almanac) | `UI/Notifications/AppAlerts.cs`, `NowPlayingLive.cs` |
| Windows / Phone Link notifications (opt-in) | `UI/Notifications/WindowsNotificationMirror.cs`, `Core/Notifications/IdentityPackage.cs` |
| Settings › Notifications | `UI/SettingsPanel.Notifications.cs` |

## For app code

```csharp
// A notification (the per-app switch, Do not disturb and the user's toast choice apply):
NotificationHub.PostSimple("mail", "Ann", "Lunch?", link: "arctolite-mail:…", tag: "inbox");
// Existing toast XML still works: AppNotifier.Show(info, group, tag, xml) now goes through the hub.
// Toasts scheduled with Windows (AppNotifier.Sync/Schedule) are mirrored: when one comes due while Arctolite runs it
// lands in the history with a banner (and a non-alarm one is taken off Windows' schedule if the banner is enough).

// A Live Activity:
LiveActivities.Start("clock.timer.1", "clock", "Pasta", countdownTo: endsUtc,
    actions: new[] { new LiveAction("stop", "Cancel") }, onAction: a => …);
LiveActivities.Update("clock.timer.1", a => a.Paused = true);
LiveActivities.End("clock.timer.1");
using var job = LiveActivities.Job("ai.model.x", "ai", "Downloading", "Model");  job.Report(0.4);
```

Links: `arctolite-<app>:…` opens that app with the address; a full file path opens the file; `action:<key>` runs a
`SystemActions` action (e.g. `action:ai.island`); Windows apps open through `shell:AppsFolder`.

## Windows' quiet times

`SHQueryUserNotificationState` tells Arctolite about presentation mode, full-screen games, quiet time and a locked
PC; banners wait then (setting). Windows' Focus / Do not disturb has no public API to read — Windows still holds
back its own toasts, and Arctolite has its own Do not disturb (Settings, and Notification Center's header).

## Windows and Phone Link notifications

Windows lets an app read other apps' notifications only through `UserNotificationListener`, which needs
**package identity** with the `userNotificationListener` capability and the user's **yes in Windows' own prompt**.
Arctolite.exe is unpackaged, so it needs an identity package ("package with external location"):

1. Settings › Notifications › Identity package → "Show files…" writes `AppxManifest.xml` (signed and unsigned
   variants) and a README to `%LOCALAPPDATA%\ArctoliteLaunch\identity`.
2. `MakeAppx pack /o /nv /d signed /p Arctolite.Identity.msix`, then sign it with a certificate whose subject is
   `CN=Arctolite` and that the PC trusts (a self-signed one must be in `Cert:\CurrentUser\TrustedPeople`). Windows 11
   test alternative: the unsigned variant (special OID publisher) with `Add-AppxPackage -AllowUnsigned` as admin.
3. Build Arctolite with the identity manifest: `dotnet publish … -p:ArctoliteIdentity=true` (adds the `<msix>`
   element; `app.identity.manifest`). Without registration that exe runs exactly like the normal one.
4. Put `Arctolite.Identity.msix` beside Arctolite.exe and press **Register** (per user, no admin; never in a portable
   copy), restart Arctolite, switch on "Show Windows notifications in Arctolite" and allow it in Windows' prompt.

Then new Windows notifications (Phone Link texts and calls, Teams, Outlook…) are mirrored every few seconds into
banners and Notification Center; Arctolite's own are skipped; Windows apps can be muted. Without identity, Arctolite
Messages still turns new Phone Link texts into banners (it reads Phone Link itself).

Caveat: with identity, Windows may refuse Arctolite's per-app notification identities (`Arctolite.Clock`…); the
notifier then falls back to the package's own identity, so those toasts show as "Arctolite". Test alarms after
registering.
