# AGENTS.md — working on Arctolite

Onboarding for AI coding agents (and people). Read this first, then [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) for
the component map. `CLAUDE.md` points here.

## What Arctolite is

A touch-first, iOS-style app suite for Windows 10/11: a full-screen launcher ("Home") with ~25 apps built in (Files,
Player, Photos, Browser, Music, Notes, Reader, Calendar, Calculator, Weather, Camera, Clock, Mail, News, Reminders,
Whiteboard, AI, Maps, Messages, Podcasts, Translate, Voice Memos, Bible, Almanac, Edges) plus Arctolite Center
(quick settings), widgets and edge gestures. It ships as **one exe, `Arctolite.exe`**, for x64 and ARM64:
self-contained .NET 10, WPF, **code-only UI (no XAML)**. Each app opens in-process: `Arctolite.exe --music`.
Local by default: no account, no telemetry.

Names you'll meet: the internal id is still **`ArctoliteLaunch`** (project folder `src/ArctoliteLaunch`, data folder
`%LOCALAPPDATA%\ArctoliteLaunch`, single-instance lock, AppUserModelID, registry keys) so 2.x settings carry over. Older
names: LaunchGlass, Glass Files/Player/…, Arctolite Launch, Arctolite Home, "A-Player" tile labels. Code that
mentions them is upgrade/migration code — keep it.

## Repository layout

```
src/Arctolite.Core/        Pure .NET 10 (no WPF, no Windows APIs): logic, parsers, models, settings, migrations.
  Apps/<App>/              Each app's testable logic (Calendar ICS/RRULE, Mail threading, Weather, AI engine…)
  Settings/                AppSettings (launcher settings), SettingsSanitizer, FeatureGates (AIGate, MicrophoneGate)
  Persistence/             JsonStore (atomic writes + .bak recovery), Migrations, BackupBundle
  Install/                 ExeNames, LegacyInstalls, DefaultApps, ArctoliteFootprint (uninstall/reset), PortableMode
  Layout/ Search/ Discovery/ Files/ Tints/ Speech/ Rainmeter/ Models/
src/Arctolite.Media/       Packs libVLC (Arctolite Player's engine) as a zip resource; unpacked on first play.
src/ArctoliteLaunch/       Arctolite.exe (WPF, net10.0-windows). Namespace root `Arctolite`.
  Program.cs, App.cs       Entry point: args, single instance, installer/updater hand-over, app start.
  LauncherWindow*.cs       The full-screen Home (partial class split by area); implements ILauncherHost.
  ViewModels/              LauncherViewModel (Home state, layout engine, undo).
  Services/                Non-UI services: Storage/Log/StaWorker (Infrastructure.cs), DataService, ArctoliteApps
                           (+ AppHost), SystemActions + FeatureHub, InstallerService, Updater, PinService,
                           DefaultAppRegistration, AppAssociations, Discovery/, Browser/, AppManager/ …
  Platform/                P/Invoke and COM interop (shell links, Core Audio, DWM, brightness, devices).
  UI/                      Launcher UI: Theme, Anim, Controls (GlassButton, ToggleSwitch…), Sheets, SettingsPanel,
                           LiquidGlass, widgets, GlassCenterWindow (Arctolite Center), Files/, Player/, Photos/, Browser/
  UI/Apps/                 Shared app framework (AppWindow + AppPalette, Looks, AppCommands, AppContext, SendTo)
  UI/Apps/<App>/           One folder per app: <App>App.cs (static Open), <App>Window.cs (an AppWindow), views.
tests/Arctolite.Tests/     xUnit tests for Core, plus a few no-WPF UI-logic files linked in (see the .csproj).
tools/                     IconGen (icons + GitHub banners), Release/make_release.py, AIHarness, AIToolsSmoke, SkyPreview
assets/                    App icons (.ico embedded in the exe, .png for docs), Moon maps, MapLibre.
installer/                 Optional Inno Setup script; portable/ (portable.txt + README.txt for the portable zips).
docs/                      USER_GUIDE.md, apps/ARCTOLITE_<APP>.md (one per app), RELEASING.md, ARCHITECTURE.md
build.sh                   Tests, then publishes x64 + ARM64 exes and the portable folders/zips into dist/.
```

## Build and test

Needs only the **.NET 10 SDK**. Works on Windows, macOS and Linux: `src/ArctoliteLaunch` sets
`<EnableWindowsTargeting>true</EnableWindowsTargeting>`, so WPF cross-compiles anywhere (it only *runs* on Windows).

```bash
dotnet test tests/Arctolite.Tests                    # the unit tests (any OS) — must pass
dotnet build src/ArctoliteLaunch -c Release          # compiles the WPF exe (any OS) — must have 0 errors
./build.sh                                           # tests + dist/arctolite-win-{x64,arm64}/Arctolite.exe + portable zips
```

On Windows without bash, see the PowerShell loop in README.md (Build from source). Windows-built exes also get the
icon/version resource stamped. CI: `.github/workflows/build.yml`. On macOS/Linux you **cannot run or screenshot the
UI**: reason carefully about WPF behaviour, put logic in Core and test it there.

## Conventions

- **Logic in Core, with tests.** Anything that doesn't need WPF or Windows APIs (parsing, rules, layout maths,
  migrations, decisions like "should this animate now?") goes in `src/Arctolite.Core` with xUnit tests in
  `tests/Arctolite.Tests/<Area>Tests.cs`. If a UI-side file is pure logic, keep it WPF-free and link it into the test
  project (`<Compile Include=… Link=…>`, marked `// NO WPF in this file`).
- **Code-only WPF.** No XAML, no ResourceDictionaries of our own. Build visuals in C# (see `UI/Controls.cs` `Ui.*`
  helpers, `GlassButton`, `ToggleSwitch`, `GlassSlider`, `ChoiceChips`, `GlassTextBox`).
- **App windows** derive from `AppWindow` (`UI/Apps/AppWindow.cs`): put content in `Body`, buttons via
  `AddAction`/`IconButton`, menus via `ShowMenu`, `Sheets`, `Toast`. Colours come from the palette **`P`**
  (`AppPalette`: Background, Card, Text, SubText, Line, Bar, Accent) — never hard-coded. Handle `LookChanged`.
- **Looks:** Light, Dark, OLED black, Auto (match Windows) — `AppLook` in `UI/Apps/Looks.cs`. Enum numbers are saved:
  only append. App settings implement `IAppLookSettings`; the look menu is `LookMenuItems`.
- **Accent:** use `Theme.AccentBrush` / `P.Accent` (live, animated by the accent clock). Don't invent app colours for
  highlights.
- **`Theme`** (`UI/Theme.cs`) holds shared, mutable brushes recoloured in place when the theme changes (see hard rules).
- **Animations** only through `Anim` (`UI/Anim.cs`: `Anim.To`, `Anim.D`), which applies the user's speed,
  reduced-motion and "animations off".
- **SystemActions** (`Services/SystemActions.cs`): one registry of actions ("app:music", "keyboard.show",
  "record.toggle") offered by edge handles, gestures, Assist, the radial menu and Center. Register yours at start-up.
- **FeatureHub** (same file): settings pages features add to the Edges hub, and resident features started once idle.
- **AppCommands** (`UI/Apps/AppCommands.cs`): commands an app window offers to edge gestures
  (`AppCommands.Register(this, AppCommandIds.PageNext, …)`), ids in Core `Apps/Edges`.
- **Ask AI / Send to:** `RegisterContext(() => new AppContextInfo { SelectedText = …, CurrentFile = … })` in an
  AppWindow shows both top-bar buttons (`UI/Apps/AppContext.cs`, `SendTo.cs`, rules in `SendToLogic.cs`). Keep the
  provider cheap (no disk/network); return nothing for locked/private content.
- **App data:** `AppHost.DataDir(info)` / `AppHost.Load<T>` / `AppHost.Save` (`Services/ArctoliteApps.cs`) →
  `%LOCALAPPDATA%\Arctolite\<App>` (portable: beside the exe). Never build that path yourself; use `Storage.AppsRoot`.
  Launcher files use `Storage` (`Services/Infrastructure.cs`) and `JsonStore`.
- **Feature gates:** `AIGate.Enabled` (Settings › General › AI) hides every AI feature; `MicrophoneGate` blocks the mic.
  Check them in anything new that uses AI or the microphone.
- **Touch-first:** targets ≥ 44–48 px (`Theme.MinTarget`), everything reachable without right-click (always a
  visible button too), works with mouse, touch, pen and keyboard (`UI/TouchInput.cs`, `TouchLogic.cs`).
- **Logging:** `Log.Note/Error/Warn/Info` → local file only. Errors never crash the app: catch, log, carry on.
- Style: C# latest, nullable on, file-scoped namespaces, `///` docs on public types explaining *why*. Comments and UI
  text in plain English (UK/US mix exists; match the surrounding file).

## Hard-won rules (each one broke a release)

1. **Never put shared `Theme` brushes** (`Theme.Text`, `SubText`, `AccentBrush`, `AccentSoft`, `OnAccent`, `Surface`,
   `GlassFill`…) **into ResourceDictionaries, Style/Trigger setters, templates, frozen Pens/Drawings**, and never
   `Freeze()` or WPF-animate them. They are mutated in place from the accent clock; a frozen or style-sealed copy
   throws or goes stale. This **caused start-up failures on Windows twice**. Assign them as plain property values, or
   make your own brush (`new SolidColorBrush(Theme.Accent)`) if you need to freeze/animate.
2. **No blocking work on the UI thread:** disk, network, decoding, indexing, registry scans → `Task.Run`/async, then
   marshal back with `Dispatcher`. A frozen launcher gets killed by the next start (Program.cs).
3. **Animation gating:** don't stop animations just because the PC is on battery or Windows' "Animation effects" is
   off — that froze the Weather sky and the accent animation for everyone on laptops. Only Arctolite's own settings
   (Animations off, Reduce motion), Battery saver (`Settings › Performance`, via `AccentRunPolicy` / `Anim.LowPower`)
   or "nothing on screen" may pause or slow them. Put the decision in Core (see `Tints/AccentRunPolicy.cs`) and test it.
4. **COM / shell interop off the UI thread on an STA thread:** use `StaWorker` (`Services/Infrastructure.cs`;
   `App` owns one) for shell links, icons, known folders. Never call shell COM from thread-pool (MTA) threads, and
   never block the UI thread waiting for it.
5. **Privacy:** nothing is sent anywhere unless the user asked for it (their mail, their feeds, a web search they
   enabled). No telemetry, no analytics, no keyed/paid cloud APIs. Optional free online services need a clear opt-in,
   caching and respect for their terms/rate limits. Logs and diagnostics stay local and are privacy-safe. Locked
   notes/apps never reach Ask AI or Send to. Respect `AIGate` and `MicrophoneGate`.
6. **Dependencies:** no Docker, WSL, Ollama, Electron, Node.js, LangChain or vector databases. Downloads are pinned
   (URL + size + SHA-256). Respect licences and add every third-party component to `THIRD-PARTY-NOTICES.md`.
7. **Portable copies** (`Storage.IsPortable`) must never install, add startup entries, shortcuts, pins, default-app or
   Open-with registrations, and never touch an installed copy's data. Guard new Windows integration with it.
8. **Saved formats are forever:** enum numbers, JSON property names and shortcut ids (`custom:glassbrowser`) are on
   users' disks. Add, don't rename; migrate when a default must change.

## Add a new app (step by step)

Use a small existing app as the template — Calculator (`UI/Apps/Calculator/`) or Almanac.

1. **Core logic:** `src/Arctolite.Core/Apps/<App>/…` + `tests/Arctolite.Tests/<App>Tests.cs`.
2. **Register it:** add an `ArctoliteAppInfo` to `ArctoliteApps.All` and its opener to `ArctoliteApps.Openers`
   (`Services/ArctoliteApps.cs`). The key gives the switch (`--<key>`), data folder (`<Pascal>`), AppUserModelID
   (`Arctolite.<Pascal>`) and Home shortcut id. `SystemActions` (`app:<key>`), the command line, search, "Choose your
   apps" and the new-apps picker pick it up from there.
3. **Window:** `UI/Apps/<App>/<App>App.cs` with `public static ArctoliteAppInfo Info => ArctoliteApps.Get("<key>")`,
   a settings class implementing `IAppLookSettings`, and `public static void Open(string? arg)`;
   `<App>Window : AppWindow` built in code, using `P` colours, `AppHost.Load/Save`, `RegisterContext` (Ask AI / Send
   to) and `AppCommands` where they make sense.
4. **Icon:** a symbol in `UI/Apps/AppSymbols.cs` (tile symbol) and in `tools/IconGen` (`Symbols.cs` app list and shape,
   `Palette.cs`, `Objects.cs`, `Svg.cs`), then `dotnet run --project tools/IconGen` to write
   `assets/apps/Arctolite<Pascal>.ico/.png` (embedded automatically by the `Arctolite*.ico` glob in the csproj).
5. **Docs:** `docs/apps/ARCTOLITE_<APP>.md`, a row in README.md's app table and `docs/USER_GUIDE.md`.
6. If it has data to wipe on uninstall/reset outside its `AppHost` folder, list it in `ArctoliteFootprint`.
7. `dotnet test tests/Arctolite.Tests` and `dotnet build src/ArctoliteLaunch -c Release`.

## Add a setting

- **Launcher setting:** add a property with a default to the right `*Settings` class in
  `src/Arctolite.Core/Settings/AppSettings.cs`; clamp/repair it in `SettingsSanitizer.Sanitize` (runs after every load
  and import); show it in `UI/SettingsPanel.cs` (or `SettingsPanel.Privacy.cs`); apply it where `LauncherWindow`
  applies settings. Test the sanitizer.
- **Changing a default for existing users:** add a one-time `bool <Thing>Migrated` flag next to it and a step in the
  sanitizer (pattern: `SettingsSanitizer.MigrateAccent`, `MigrateGlowAndTint`): if not migrated, move the *old default*
  to the new one, set the flag. Values the user picked on purpose stay.
- **Structural JSON changes** (renames, moves): bump `AppSettings.CurrentVersion` and add a step to
  `Persistence/Migrations.cs` (`SettingsSteps[oldVersion] = doc => …`); test with a saved JSON sample.
- **Per-app setting:** a property on that app's settings class (`AppHost.Load<T>`); validate on load; same migration
  flag pattern.

## Versions and releases

One version for everything: `<Version>` in `Directory.Build.props` (and `installer/Arctolite.iss`). `CHANGELOG.md`
has a section per version. The lead bumps versions — agents don't unless asked. Release steps:
[docs/RELEASING.md](docs/RELEASING.md) — `./build.sh`, then `python3 tools/Release/make_release.py --repo owner/name`
makes the exes, portable zips, a source zip (`git archive`, with this file at its root), checksums and notes.

## Portable mode

`portable.txt` beside the exe (or an `ArctoliteLaunchData` folder there, or "portable" in the exe's name) → all data
in `ArctoliteLaunchData\` beside the exe, no install, no Windows registration. Logic and tests:
`src/Arctolite.Core/Install/PortableMode.cs`, `tests/Arctolite.Tests/PortableModeTests.cs`; used by `Storage`.

## Where docs live

- `README.md` — overview, downloads, build, architecture summary.
- `docs/ARCHITECTURE.md` — component map with file paths.
- `docs/USER_GUIDE.md`, `docs/apps/ARCTOLITE_<APP>.md` — user-facing behaviour per app.
- `docs/RELEASING.md` — versions, build, release folder, portable zips.
- `CHANGELOG.md` — what changed per version (useful history of why things are the way they are).
- `THIRD-PARTY-NOTICES.md` — every bundled library, font, model and web service.

## Checklist before you finish

- [ ] `dotnet test tests/Arctolite.Tests` passes; `dotnet build src/ArctoliteLaunch -c Release` has 0 errors.
- [ ] New logic is in Core with tests; UI does no blocking I/O; no Theme brush frozen/styled/animated.
- [ ] Works by touch, mouse, pen and keyboard; Light, Dark and OLED looks; accent via `Theme.AccentBrush`.
- [ ] Privacy and portable rules respected; licences noted; docs updated.
