# Arctolite architecture

A component map for people and AI agents changing the code. Conventions and rules are in
[../AGENTS.md](../AGENTS.md); this page says **where things are** and **how they connect**. Paths are relative to the
repository root.

## The big picture

```
                    Arctolite.exe  (src/ArctoliteLaunch, WPF, net10.0-windows, code-only UI)
 ┌──────────────────────────────────────────────────────────────────────────────────────────────┐
 │ Program.Main ─► single instance / hand-over to installed copy ─► App (tray, hotkey, StaWorker)│
 │      │                                                                                        │
 │      ├─► LauncherWindow (Home) ◄─► LauncherViewModel ─► DataService ─► JsonStore (settings,   │
 │      │        │   Dock · Widgets · Search · App Library · Switcher · Settings · Sheets   layout)│
 │      │        └─► GlassCenterWindow (Arctolite Center)                                        │
 │      ├─► "--<app>" ─► ArctoliteApps.Openers[key] ─► <App>Window : AppWindow                   │
 │      │                       Files / Player / Photos / Browser windows (launcher-owned)       │
 │      └─► Edges (handles, gestures, Assist, Orbit, keyboard, dictation, recording)             │
 │                                                                                               │
 │ Shared: SystemActions · FeatureHub · AppCommands · AppContexts/SendTo · Theme/Anim · Looks    │
 │ Services (non-UI) · Platform (P/Invoke + COM)                                                 │
 └──────────────────────────────────────────────────────────────────────────────────────────────┘
          │ uses                                   │ packs
          ▼                                        ▼
 src/Arctolite.Core (pure .NET, unit-tested)   src/Arctolite.Media (libVLC zip for Player)
          ▲
 tests/Arctolite.Tests (xUnit; also links a few WPF-free UI-logic files)
```

## Start-up and process model

| Piece | File | What it does |
|---|---|---|
| Entry point | [src/ArctoliteLaunch/Program.cs](../src/ArctoliteLaunch/Program.cs) | Normalises args (links, default-app opens), uninstall commands, 2.x rename, single instance; hands the command line to a running copy, or to a newer installed copy ([Services/Updater.cs](../src/ArctoliteLaunch/Services/Updater.cs)); kills a frozen copy; starts `App`. |
| Application | [src/ArctoliteLaunch/App.cs](../src/ArctoliteLaunch/App.cs) | Owns the tray, global hotkey, `StaWorker`, data service; routes `--<app>` and other switches; creates the launcher window once and keeps it hidden. |
| Identity | [Services/Brand.cs](../src/ArctoliteLaunch/Services/Brand.cs), [Services/AppIdentity.cs](../src/ArctoliteLaunch/Services/AppIdentity.cs) | Names and ids (`Arctolite`, id `ArctoliteLaunch`), taskbar AppUserModelIDs. |
| Storage paths | [Services/Infrastructure.cs](../src/ArctoliteLaunch/Services/Infrastructure.cs) | `Storage` (data dir, apps root, install dir, portable), `Log`, `StaWorker`. Single instance and hotkey: [Services/ActivationServices.cs](../src/ArctoliteLaunch/Services/ActivationServices.cs). |
| Power (3.18) | [Platform/Eco.cs](../src/ArctoliteLaunch/Platform/Eco.cs), [UI/Ticker.cs](../src/ArctoliteLaunch/UI/Ticker.cs), [UI/RefreshGate.cs](../src/ArctoliteLaunch/UI/RefreshGate.cs), [Services/PowerWatch.cs](../src/ArctoliteLaunch/Services/PowerWatch.cs) | EcoQoS + below-normal priority for background work (`using (Eco.Background(...))`, `Eco.Run`, llama-server idle, low-priority download writes); one shared, boundary-aligned ticker per UI thread for periodic timers (×2/×4 on battery/saver for refresh-type work, never for clocks/alarms); network refresh rules (metered, saver, hidden windows catch up when seen). Pure rules and tests: [Core/Power/](../src/Arctolite.Core/Power). |
| Power (3.19) | [Platform/Efficiency.cs](../src/ArctoliteLaunch/Platform/Efficiency.cs), [Platform/AudioIdle.cs](../src/ArctoliteLaunch/Platform/AudioIdle.cs), [Core/Power/Busy.cs](../src/Arctolite.Core/Power/Busy.cs) | Whole-app efficiency mode: no window seen + nothing `Busy` + no own audio stream for 10 s → process EcoQoS (timer requests ignored), below-normal class, low memory priority; synchronous exit on `Efficiency.Wake` (Edges touch, hotkeys, notifications, alarms, busy). `Busy.Enter("reason")` / `Busy.Set(owner, reason, on)` for work that must not be slowed. Players let go of their audio output after 5 s paused (`AudioIdle`, streams 2 min) and reopen at the exact spot; `TimerResolution` pairs timeBeginPeriod/EndPeriod (LibVLC's 5 ms only while playing). `Eco.MarkCritical` opts hook/input threads out of process EcoQoS. Rules and tests: `EfficiencyMachine`, `AudioIdleTracker`. |
| Portable mode | [Core/Install/PortableMode.cs](../src/Arctolite.Core/Install/PortableMode.cs) | Detects portable (`portable.txt`, data folder, exe name), picks data folders, restricts settings. |
| Install / update | [Services/InstallerService.cs](../src/ArctoliteLaunch/Services/InstallerService.cs), [Services/Updater.cs](../src/ArctoliteLaunch/Services/Updater.cs), [Services/LaunchUpgrade.cs](../src/ArctoliteLaunch/Services/LaunchUpgrade.cs), [Services/LegacyRename.cs](../src/ArctoliteLaunch/Services/LegacyRename.cs), [Services/LegacyApps.cs](../src/ArctoliteLaunch/Services/LegacyApps.cs) | Per-user install to `%LOCALAPPDATA%\Programs\ArctoliteLaunch`, update by opening a newer exe, 2.x takeover. Pure rules: [Core/Install/LegacyInstalls.cs](../src/Arctolite.Core/Install/LegacyInstalls.cs). |
| Uninstall / reset | [Services/DataReset.cs](../src/ArctoliteLaunch/Services/DataReset.cs), [Core/Install/ArctoliteFootprint.cs](../src/Arctolite.Core/Install/ArctoliteFootprint.cs) | Everything Arctolite stores, in one list; safe-folder guard; cleanup script after exit. |
| Windows integration | [Services/DefaultAppRegistration.cs](../src/ArctoliteLaunch/Services/DefaultAppRegistration.cs) (+ [Core/Install/DefaultApps.cs](../src/Arctolite.Core/Install/DefaultApps.cs)), [Services/AppAssociations.cs](../src/ArctoliteLaunch/Services/AppAssociations.cs), [Services/PinService.cs](../src/ArctoliteLaunch/Services/PinService.cs), [Services/CenterShortcuts.cs](../src/ArctoliteLaunch/Services/CenterShortcuts.cs), `StartupService` in [Services/SystemServices.cs](../src/ArctoliteLaunch/Services/SystemServices.cs) | Default apps, Open with, Start/taskbar, startup entry — all skipped by portable copies. |

## The launcher (Home)

| Piece | File(s) |
|---|---|
| Window and host interface | [LauncherWindow.cs](../src/ArctoliteLaunch/LauncherWindow.cs) and partials `LauncherWindow.*.cs` (Intro, Tutorial, Library, Spotlight, Privacy, SafeStart, AppManager, Icons); implements `ILauncherHost` |
| State | [ViewModels/LauncherViewModel.cs](../src/ArctoliteLaunch/ViewModels/LauncherViewModel.cs) → [Core/Layout/LayoutEngine.cs](../src/Arctolite.Core/Layout/LayoutEngine.cs), `LayoutHistory`, `HomeDrop` |
| Persistence | [Services/DataService.cs](../src/ArctoliteLaunch/Services/DataService.cs) → [Core/Persistence/JsonStore.cs](../src/Arctolite.Core/Persistence/JsonStore.cs), [Migrations.cs](../src/Arctolite.Core/Persistence/Migrations.cs), [BackupBundle.cs](../src/Arctolite.Core/Persistence/BackupBundle.cs) |
| Settings model | [Core/Settings/AppSettings.cs](../src/Arctolite.Core/Settings/AppSettings.cs), [SettingsSanitizer.cs](../src/Arctolite.Core/Settings/SettingsSanitizer.cs) (clamps + one-time migrations), [FeatureGates.cs](../src/Arctolite.Core/Settings/FeatureGates.cs) (`AIGate`, `MicrophoneGate`) |
| Settings UI | [UI/SettingsPanel.cs](../src/ArctoliteLaunch/UI/SettingsPanel.cs), [SettingsPanel.Privacy.cs](../src/ArctoliteLaunch/UI/SettingsPanel.Privacy.cs), first-run/intro: [UI/Sheets.cs](../src/ArctoliteLaunch/UI/Sheets.cs), `UI/Intro*.cs`; interactive tutorial after setup: `UI/CoachTutorial.cs` (coach marks, demo player) + `UI/TutorialLogic.cs` (steps, rules, layout; tested) + `UI/TutorialDemoLogic.cs` (each step's demo script, timing, pause/replay; tested), `LauncherWindow.Tutorial.cs` (performs the demos), Core `Tutorial/TutorialSnapshot.cs` (snapshot and restore; tested) + `Services/TutorialRecovery.cs` (the in-progress file) |
| App discovery | [Services/Discovery/AppLibrary.cs](../src/ArctoliteLaunch/Services/Discovery/AppLibrary.cs), [Scanners.cs](../src/ArctoliteLaunch/Services/Discovery/Scanners.cs) (Start menu, Store, desktop, Steam, Epic, App Paths, portable folders); rules in [Core/Discovery/](../src/Arctolite.Core/Discovery) |
| Launching | [Services/LaunchService.cs](../src/ArctoliteLaunch/Services/LaunchService.cs) |
| Icons | [Services/IconService.cs](../src/ArctoliteLaunch/Services/IconService.cs), `IconStyler`, `IconUpscaler`, `IconPacks`; Arctolite app icons [UI/AppIcons.cs](../src/ArctoliteLaunch/UI/AppIcons.cs) (embedded `assets/apps/*.ico`) |
| Search | Universal search [Core/Search/Universal/](../src/Arctolite.Core/Search/Universal), [SearchIndex.cs](../src/Arctolite.Core/Search/SearchIndex.cs), instant answers and maths (`InstantAnswers`, `MathExpression`, `QuickConvert`), Windows Settings pages (`SettingsPages`); app data providers [Services/AppContentSearch.cs](../src/ArctoliteLaunch/Services/AppContentSearch.cs); files [Services/SpotlightSearch.cs](../src/ArctoliteLaunch/Services/SpotlightSearch.cs) |
| Look and glass | [UI/Theme.cs](../src/ArctoliteLaunch/UI/Theme.cs) (shared live brushes), [UI/LiquidGlass.cs](../src/ArctoliteLaunch/UI/LiquidGlass.cs), [UI/BackgroundHost.cs](../src/ArctoliteLaunch/UI/BackgroundHost.cs), [Services/ImageProcessor.cs](../src/ArctoliteLaunch/Services/ImageProcessor.cs); accent animation [UI/AccentFx.cs](../src/ArctoliteLaunch/UI/AccentFx.cs) + [Core/Tints/](../src/Arctolite.Core/Tints) (`AccentRunPolicy` decides when it runs) |
| Motion | [UI/Anim.cs](../src/ArctoliteLaunch/UI/Anim.cs) (every animation; speed, reduced motion, off) |
| Controls | [UI/Controls.cs](../src/ArctoliteLaunch/UI/Controls.cs) (`Ui`, `GlassButton`, `ToggleSwitch`, `GlassSlider`, `ChoiceChips`, `ColorPicker`, `GlassTextBox`, `ScrollBars`), [UI/TouchInput.cs](../src/ArctoliteLaunch/UI/TouchInput.cs) + [TouchLogic.cs](../src/ArctoliteLaunch/UI/TouchLogic.cs) |
| Widgets | `UI/Widgets*.cs`, [UI/RainmeterView.cs](../src/ArctoliteLaunch/UI/RainmeterView.cs) + [Core/Rainmeter/](../src/Arctolite.Core/Rainmeter), [Services/SystemSampler.cs](../src/ArctoliteLaunch/Services/SystemSampler.cs) |
| Arctolite Center | `UI/GlassCenterWindow*.cs`, [Services/QuickToggles.cs](../src/ArctoliteLaunch/Services/QuickToggles.cs), [CenterWireless.cs](../src/ArctoliteLaunch/Services/CenterWireless.cs), [BluetoothBatteries.cs](../src/ArctoliteLaunch/Services/BluetoothBatteries.cs), [Platform/](../src/ArctoliteLaunch/Platform) (audio, brightness, devices); live updates are event-driven while open ([GlassCenterWindow.Live.cs](../src/ArctoliteLaunch/UI/GlassCenterWindow.Live.cs), [Services/CenterEvents.cs](../src/ArctoliteLaunch/Services/CenterEvents.cs), [Platform/AudioSessions.Events.cs](../src/ArctoliteLaunch/Platform/AudioSessions.Events.cs), decisions in Core `Apps/Center/CenterLive.cs`); AI island [UI/AIIsland.cs](../src/ArctoliteLaunch/UI/AIIsland.cs) |
| Window switching | [UI/WindowSwitcher.cs](../src/ArctoliteLaunch/UI/WindowSwitcher.cs), [UI/TaskStrip.cs](../src/ArctoliteLaunch/UI/TaskStrip.cs), [Platform/WindowInterop.cs](../src/ArctoliteLaunch/Platform/WindowInterop.cs); the open-windows list follows window events ([Platform/WindowTracker.cs](../src/ArctoliteLaunch/Platform/WindowTracker.cs), model and coalescing in Core `Visibility/WindowListModel.cs`, `BurstCoalescer.cs`) from the app's one set of WinEvent hooks ([Platform/WinEventHub.cs](../src/ArctoliteLaunch/Platform/WinEventHub.cs), also used by Presence, the glow watch, Edges and [Platform/ProcessWatch.cs](../src/ArctoliteLaunch/Platform/ProcessWatch.cs)) |
| App lock / hide | [Services/AppLock.cs](../src/ArctoliteLaunch/Services/AppLock.cs) (Windows Hello / PIN, [Core/Settings/PinHasher.cs](../src/Arctolite.Core/Settings/PinHasher.cs)) |
| "Choose your apps" | [UI/AppManager/](../src/ArctoliteLaunch/UI/AppManager), rules [Services/AppManager/AppPickerRules.cs](../src/ArctoliteLaunch/Services/AppManager/AppPickerRules.cs), Home admission [Core/Settings/HomeAdmission.cs](../src/Arctolite.Core/Settings/HomeAdmission.cs) |

## The apps

Every app is registered in [Services/ArctoliteApps.cs](../src/ArctoliteLaunch/Services/ArctoliteApps.cs):
`ArctoliteApps.All` (key, name, category, blurb, icon symbol) and `ArctoliteApps.Openers` (key → `Open(string? arg)`).
`AppHost` in the same file gives each app its data folder and JSON settings (`Storage.AppsRoot\<Pascal>`).

| App framework piece | File | Role |
|---|---|---|
| `AppWindow`, `AppPalette` | [UI/Apps/AppWindow.cs](../src/ArctoliteLaunch/UI/Apps/AppWindow.cs) | Base window: top bar, title, actions, window buttons, sheets, menus, toasts, full screen, look palette `P`. |
| Looks | [UI/Apps/Looks.cs](../src/ArctoliteLaunch/UI/Apps/Looks.cs), [LookChooser.cs](../src/ArctoliteLaunch/UI/Apps/LookChooser.cs), [LookForAll.cs](../src/ArctoliteLaunch/UI/Apps/LookForAll.cs), [Services/AllAppLooks.cs](../src/ArctoliteLaunch/Services/AllAppLooks.cs) | `AppLook` (Light, Dark, OLED, Auto), full-screen prefs, one look for every app. |
| Shared accent | [UI/SharedAccent.cs](../src/ArctoliteLaunch/UI/SharedAccent.cs) | The accent choice file shared with every app. |
| Ask AI / Send to | [UI/Apps/AppContext.cs](../src/ArctoliteLaunch/UI/Apps/AppContext.cs), [SendTo.cs](../src/ArctoliteLaunch/UI/Apps/SendTo.cs), [SendToLogic.cs](../src/ArctoliteLaunch/UI/Apps/SendToLogic.cs) | What an app shows right now → AI or another app. |
| Gesture commands | [UI/Apps/AppCommands.cs](../src/ArctoliteLaunch/UI/Apps/AppCommands.cs), ids in [Core/Apps/Edges/AppGestures.cs](../src/Arctolite.Core/Apps/Edges/AppGestures.cs) | Per-window commands for edge gestures. |
| Actions and features | [Services/SystemActions.cs](../src/ArctoliteLaunch/Services/SystemActions.cs) | `SystemActions` (one list of actions for every trigger), `FeatureHub` (Edges hub pages, resident features). |
| App symbols | [UI/Apps/AppSymbols.cs](../src/ArctoliteLaunch/UI/Apps/AppSymbols.cs) | Vector symbols for tiles; full icons from `tools/IconGen`. |

Per app (UI in `src/ArctoliteLaunch/UI/Apps/<App>/`, logic in `src/Arctolite.Core/Apps/<App>/`, user docs in
`docs/apps/ARCTOLITE_<APP>.md`):

| App | UI | Notes |
|---|---|---|
| Files | [UI/FilesWindow.cs](../src/ArctoliteLaunch/UI/FilesWindow.cs), [UI/FilePane.cs](../src/ArctoliteLaunch/UI/FilePane.cs), [UI/Files/](../src/ArctoliteLaunch/UI/Files) | Launcher-owned. `Services/File*.cs`, `CloudSync`, Core [Files/](../src/Arctolite.Core/Files). Also the shared file picker (`ArctolitePicker`). |
| Player | [UI/Player/](../src/ArctoliteLaunch/UI/Player) | libVLC via [Services/PlayerEngine.cs](../src/ArctoliteLaunch/Services/PlayerEngine.cs) + `src/Arctolite.Media`; `PlayerMediaSession`. |
| Photos | [UI/Photos/](../src/ArctoliteLaunch/UI/Photos) | `PhotoLibrary`, `PhotoDecoders`, `MotionPhoto`, `WebPFrames`. |
| Browser | [UI/Browser/](../src/ArctoliteLaunch/UI/Browser) | WebView2; [Services/Browser/](../src/ArctoliteLaunch/Services/Browser) (engine, ad blocker, user scripts, downloads, tabs, translation). |
| AI | [UI/Apps/AI/](../src/ArctoliteLaunch/UI/Apps/AI) | Local models, tools and web answers; engine in [Core/Apps/AI/](../src/Arctolite.Core/Apps/AI); suite tools that read other apps' files: [UI/Apps/AI/Suite/](../src/ArctoliteLaunch/UI/Apps/AI/Suite) (`SuiteData`). |
| Edges | [UI/Apps/Edges/](../src/ArctoliteLaunch/UI/Apps/Edges) | Edge handles, gestures, Assist, Orbit, keyboard, dictation, recording; registers SystemActions and FeatureHub pages. |
| Others | `UI/Apps/{Music,Notes,Reader,Calendar,Calculator,Weather,Camera,Clock,Mail,News,Reminders,Whiteboard,Maps,Messages,Podcasts,Translate,Memos,Bible,Almanac}` | Each: `<App>App.cs` (settings class + `Open`), `<App>Window.cs`, views. |

## Notifications

`UI/Notifications/NotificationHub` — every notification (history, banners, Windows toasts via `AppNotifier`), the
Notification Center column beside Arctolite Center, Live Activities (pill, column, Home strip) and the opt-in Windows
notification mirror. Rules in `Core/Notifications`. See [NOTIFICATIONS.md](NOTIFICATIONS.md).

## Core (`src/Arctolite.Core`)

Pure .NET with no WPF or Windows APIs, so all of it is unit-tested on any OS:
`Apps/<App>/` (per-app logic), `Layout/`, `Search/`, `Settings/`, `Persistence/`, `Install/`, `Discovery/`, `Files/`,
`Tints/`, `Speech/` (voice catalogs), `Rainmeter/`, `Models/` (`AppEntry`, layout models).

## Tests and tools

- [tests/Arctolite.Tests](../tests/Arctolite.Tests): one `<Area>Tests.cs` per feature; the
  [.csproj](../tests/Arctolite.Tests/Arctolite.Tests.csproj) links WPF-free files from the exe project
  (Looks, SendToLogic, TouchLogic, IntroLogic, TutorialLogic, AI suite logic…). Fixtures in `Fixtures/`.
- [tools/IconGen](../tools/IconGen): app icons, launcher icon, GitHub banners.
- [tools/Release/make_release.py](../tools/Release/make_release.py): release folder (exes, portable zips, source zip,
  checksums, notes) — see [RELEASING.md](RELEASING.md).
- `tools/AIHarness`, `tools/AIToolsSmoke`: AI engine checks; `tools/SkyPreview`: Weather sky renderer preview.

## Data on disk

| What | Installed / normal | Portable |
|---|---|---|
| Launcher settings, layout, library, icon cache, logs, backups, media engine | `%LOCALAPPDATA%\ArctoliteLaunch` | `<exe folder>\ArctoliteLaunchData` |
| Apps' data (`AppHost.DataDir`, the look for every app, file tags) | `%LOCALAPPDATA%\Arctolite\<App>` | `<exe folder>\ArctoliteLaunchData\Apps\<App>` (pre-3.8 portable copies keep `%LOCALAPPDATA%\Arctolite`) |
| Shared accent (`accent.json`) and full-screen prefs (`windows.json`) | `%LOCALAPPDATA%\Arctolite` | still `%LOCALAPPDATA%\Arctolite` (UI/SharedAccent.cs, UI/WindowButtons.cs don't use `Storage.AppsRoot` yet) |
| Program | `%LOCALAPPDATA%\Programs\ArctoliteLaunch\Arctolite.exe` | wherever the exe is |
| Windows integration | HKCU Run, Uninstall, Default apps, Open with, `arctolite-…:` links, notifications | none (notifications may still register their names) |
