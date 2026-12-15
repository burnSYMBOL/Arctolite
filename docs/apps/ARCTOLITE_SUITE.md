<p align="center"><img src="../github/svg/arctolite-hero.svg" alt="Arctolite: a touch-first, iOS-style app suite for Windows 11" width="100%"></p>

<div align="center">

# Arctolite

**A touch-first, iOS-style app suite for Windows 11: a liquid-glass launcher with 25 apps built in, in one exe, made to feel at home on a touchscreen.**

<p>
  <img alt="Windows 11" src="https://img.shields.io/badge/Windows-11-0078D4?style=for-the-badge&logo=windows11&logoColor=white">
  <img alt=".NET 10" src="https://img.shields.io/badge/.NET-10-512BD4?style=for-the-badge&logo=dotnet&logoColor=white">
  <img alt="WPF" src="https://img.shields.io/badge/UI-WPF-5C2D91?style=for-the-badge">
  <img alt="x64 and ARM64" src="https://img.shields.io/badge/x64%20%7C%20ARM64-supported-2ea043?style=for-the-badge">
  <img alt="License MIT" src="https://img.shields.io/badge/license-MIT-f0b400?style=for-the-badge">
</p>

[**📦 The apps**](#apps) · [**⬇️ Download**](#which) · [**🆕 What's new**](#new) · [**👆 Gestures**](#gestures) · [**🛠 Build**](#build) · [**🧭 Architecture**](#architecture) · [**📖 User guide**](../USER_GUIDE.md)

</div>

---

## 💡 Why Arctolite?

Windows 11 runs on wonderful touchscreen laptops and tablets, but most of its apps are still made for a mouse. **Arctolite** is a family of apps made for fingers first, in the spirit of iPadOS: big targets, swipes and pinches, sheets instead of tiny dialogs, and a glass look that lets your wallpaper shine through. They work just as well with a mouse, keyboard and pen.

- 👆 **Touch-first** everything: swipe, hold, drag, pinch, with full mouse and keyboard support
- 🧊 **Liquid glass** on the launcher that blurs and bends your wallpaper, and **Light, Dark and OLED-black** looks that follow Windows' light or dark mode
- 📦 **One exe, `Arctolite.exe`**, x64 and ARM64, with every app inside: no installer needed, no admin rights, no codec packs
- 🔒 **Local by default:** no account, no telemetry. Apps only go online for what you ask of them (your mail, your feeds, the weather)

Formerly **LaunchGlass**, and **Arctolite Launch** up to 2.5. See [*Upgrading from 2.x*](#upgrading) below.

---

<a id="apps"></a>

## 📦 The apps

| | App | What it is | Open it |
|---|---|---|---|
| <img src="../../assets/apps/png/ArctoliteLaunch.png" alt="" width="48"> | [**Arctolite**](ARCTOLITE_LAUNCH.md) | The full-screen touch launcher with **every Arctolite app built in**; choose which ones go on Home | `Arctolite.exe` |
| <img src="../../assets/apps/png/ArctoliteFiles.png" alt="" width="48"> | [**Arctolite Files**](ARCTOLITE_FILES.md) | Touch file manager: tabs, columns, colour tags, instant search, two panes | `--files` |
| <img src="../../assets/apps/png/ArctolitePlayer.png" alt="" width="48"> | [**Arctolite Player**](ARCTOLITE_PLAYER.md) | Plays every video and song (VLC's engine), with phone-style gestures | `--player` |
| <img src="../../assets/apps/png/ArctolitePhotos.png" alt="" width="48"> | [**Arctolite Photos**](ARCTOLITE_PHOTOS.md) | Your photos like on an iPhone, with HEIC, RAW, Live Photos and compare | `--photos` |
| <img src="../../assets/apps/png/ArctoliteBrowser.png" alt="" width="48"> | [**Arctolite Browser**](ARCTOLITE_BROWSER.md) | The web like Safari, with extensions, an ad blocker and tab groups | `--browser` |
| <img src="../../assets/apps/png/ArctoliteMusic.png" alt="" width="48"> | [**Arctolite Music**](ARCTOLITE_MUSIC.md) | Your music library: albums, artists, playlists and synced lyrics | `--music` |
| <img src="../../assets/apps/png/ArctoliteNotes.png" alt="" width="48"> | [**Arctolite Notes**](ARCTOLITE_NOTES.md) | Quick notes and a Sublime-style editor with Goto Anything and a minimap | `--notes` |
| <img src="../../assets/apps/png/ArctoliteReader.png" alt="" width="48"> | [**Arctolite Reader**](ARCTOLITE_READER.md) | PDFs, ePub, text and Markdown, like Apple Books | `--reader` |
| <img src="../../assets/apps/png/ArctoliteCalendar.png" alt="" width="48"> | [**Arctolite Calendar**](ARCTOLITE_CALENDAR.md) | Day to year views, ICS subscriptions, holidays and alerts | `--calendar` |
| <img src="../../assets/apps/png/ArctoliteCalculator.png" alt="" width="48"> | [**Arctolite Calculator**](ARCTOLITE_CALCULATOR.md) | The iPhone calculator, scientific keys, history and a converter | `--calculator` |
| <img src="../../assets/apps/png/ArctoliteWeather.png" alt="" width="48"> | [**Arctolite Weather**](ARCTOLITE_WEATHER.md) | Hourly and 10-day forecasts, radar and air quality under moving skies | `--weather` |
| <img src="../../assets/apps/png/ArctoliteCamera.png" alt="" width="48"> | [**Arctolite Camera**](ARCTOLITE_CAMERA.md) | Photos, videos and a QR and barcode scanner for your webcam | `--camera` |
| <img src="../../assets/apps/png/ArctoliteClock.png" alt="" width="48"> | [**Arctolite Clock**](ARCTOLITE_CLOCK.md) | World clock, alarms that ring with the app closed, stopwatch, timers | `--clock` |
| <img src="../../assets/apps/png/ArctoliteMail.png" alt="" width="48"> | [**Arctolite Mail**](ARCTOLITE_MAIL.md) | A simple inbox for Gmail, Outlook.com, Yahoo, iCloud and any IMAP | `--mail` |
| <img src="../../assets/apps/png/ArctoliteNews.png" alt="" width="48"> | [**Arctolite News**](ARCTOLITE_NEWS.md) | Follow sites and feeds, starter packs, OPML and a calm reader | `--news` |
| <img src="../../assets/apps/png/ArctoliteReminders.png" alt="" width="48"> | [**Arctolite Reminders**](ARCTOLITE_REMINDERS.md) | Lists, due dates and repeats typed in plain English | `--reminders` |
| <img src="../../assets/apps/png/ArctoliteWhiteboard.png" alt="" width="48"> | [**Arctolite Whiteboard**](ARCTOLITE_WHITEBOARD.md) | An endless board for your pen and fingers | `--whiteboard` |
| <img src="../../assets/apps/png/ArctoliteAI.png" alt="" width="48"> | [**Arctolite AI**](ARCTOLITE_AI.md) | A private AI on your PC: cited web answers, 45 tools, pictures, voice chat, your files | `--ai` |
| <img src="../../assets/apps/png/ArctoliteMaps.png" alt="" width="48"> | [**Arctolite Maps**](ARCTOLITE_MAPS.md) | Google Maps with big touch controls: search, directions, layers and Street View | `--maps` |
| <img src="../../assets/apps/png/ArctoliteMessages.png" alt="" width="48"> | [**Arctolite Messages**](ARCTOLITE_MESSAGES.md) | Your phone's texts (Android or iPhone) as iPhone-style bubbles, through Microsoft Phone Link (unofficial) | `--messages` |
| <img src="../../assets/apps/png/ArctolitePodcasts.png" alt="" width="48"> | [**Arctolite Podcasts**](ARCTOLITE_PODCASTS.md) | Discover, follow and play podcasts, with downloads, speeds, chapters and a sleep timer | `--podcasts` |
| <img src="../../assets/apps/png/ArctoliteTranslate.png" alt="" width="48"> | [**Arctolite Translate**](ARCTOLITE_TRANSLATE.md) | Offline translation with Firefox's engine, a face-to-face conversation mode and photos | `--translate` |
| <img src="../../assets/apps/png/ArctoliteMemos.png" alt="" width="48"> | [**Arctolite Voice Memos**](ARCTOLITE_MEMOS.md) | Record, trim and play back voice memos, with a live waveform and Recently Deleted | `--memos` |
| <img src="../../assets/apps/png/ArctoliteBible.png" alt="" width="48"> | [**Arctolite Bible**](ARCTOLITE_BIBLE.md) | 44 public-domain and open Bibles (and the ESV online) to read, select, search and highlight, with reading plans and a Verse of the Day | `--bible` |
| <img src="../../assets/apps/png/ArctoliteAlmanac.png" alt="" width="48"> | [**Arctolite Almanac**](ARCTOLITE_ALMANAC.md) | The Moon's phase, sunrise and twilight, 20 years of eclipses, seasons and the planets tonight | `--almanac` |
| <img src="../../assets/apps/png/ArctoliteEdges.png" alt="" width="48"> | [**Arctolite Edges**](ARCTOLITE_EDGES.md) | Edge handles, drawn gestures, Assist, Orbit, a keyboard, dictation and screen recording over every app | `--edges` |

**One download, everything in it:** `Arctolite-x64.exe` (Intel / AMD) or `Arctolite-ARM64.exe` (Snapdragon / Surface Pro X) from [**Releases**](../../releases), version **3.0.0**. Each app opens from its tile on Home, or with `Arctolite.exe --<app>` (for example `Arctolite.exe --music`).

---

<a id="which"></a>

## ⬇️ Download and start

| Your PC | Download |
|---|---|
| Intel or AMD processor (most PCs) | `Arctolite-x64.exe` |
| Snapdragon / ARM (Surface Pro X, Copilot+ PCs with Snapdragon) | `Arctolite-ARM64.exe` |

Open it: the first start installs Arctolite for you (per user, no admin rights), shows a short intro and then **Choose your apps**: every built-in app as a big tile, all ticked. Untick the ones you don't want on Home; change it later in *Settings › Application management › Choose Arctolite apps*. Unticked apps stay inside `Arctolite.exe` and still open with `Arctolite.exe --<app>`.

If the launcher doesn't appear within about 10 seconds, **open `Arctolite.exe` again**: it ends a stuck copy and starts fresh. `Arctolite.exe --safe` starts in safe mode, and every start writes its steps to `%LOCALAPPDATA%\ArctoliteLaunch\Logs\arctolite.log` (please attach it to an [issue](../../issues)).

---

<a id="new"></a>

## 🆕 What's new in 3.0

- **One exe, one name:** Arctolite Launch is now **Arctolite**, a single `Arctolite.exe` (x64 and ARM64) with all 25 apps built in. Each app opens from Home or with `Arctolite.exe --<app>`. The separate app exes and Arctolite Home are retired, and "Arctolite Apps" is now simply **Choose your apps**
- **Looks:** **Light**, **Dark** and **OLED black**, matching Windows' light or dark setting until you pick one (*Match Windows* goes back). Arctolite blue (#15CEEB) stays the accent
- **Start-up safety:** a start-up failure can't leave a windowless copy behind; a frozen copy is ended when you open Arctolite again; a hang while starting restarts in safe mode; a launcher that isn't on screen is brought back; `Arctolite.exe --safe`; and start-up steps go to the log
- Everything from 2.5 stays: smart folders, the new icons, full screen in every app, the intro, widgets' customize sheet and every app's features
- It was built and tested on a Mac and **hasn't been run on Windows yet**: please [open an issue](../../issues), with the log, if something doesn't work

### Earlier releases

- **2.5:** every Arctolite app on page 1 in smart folders, A-Center and A-Assist tiles, Arctolite blue as the accent, every app full screen with the window buttons, new 3D icons and slim scroll bars, a new intro; Bible's 44 translations, iPhone support in Messages, Popular feeds in News, pen pressure and tilt in Whiteboard
- **2.4:** 8 new apps (Maps, Messages, Podcasts, Translate, Voice Memos, Bible, Almanac and Edges, with edge handles, drawn gestures, Assist, Orbit, a keyboard, dictation and screen recording) and *Choose your apps*
- **2.2 / 2.1:** Arctolite AI, a private AI on your PC with cited web answers, 45 tools, voice chat and **Ask Arctolite AI** in the other apps and in search
- **2.0:** the Arctolite name and 12 new apps (Music, Notes, Reader, Calendar, Calculator, Weather, Camera, Clock, Mail, News, Reminders, Whiteboard), Spotlight-style search, the App Library, custom icons and locked apps

All the details are in the [**changelog**](../../CHANGELOG.md).

<a id="upgrading"></a>

### ↪️ Upgrading from 2.x

- **Just open `Arctolite.exe`.** If Arctolite Launch 2.x is installed, Arctolite closes it, installs itself in the same folder and moves the start-at-sign-in entry, shortcuts, taskbar pins, Open-with file types and the apps' links over, then removes the old exe. Your layout, settings and every app's data stay as they are (`%LOCALAPPDATA%\ArctoliteLaunch`, `%LOCALAPPDATA%\Arctolite\<App>`)
- If you installed **single apps** (2.4/2.5) or **Arctolite Home**, Arctolite offers once to remove them: their install folders, shortcuts and Apps & features entries go, their data stays (the built-in apps use the same data)
- A **Frosted** or **Gray** look you had picked becomes *Match Windows*; the *See-through blur* home background becomes the blurred Windows wallpaper
- Coming from **LaunchGlass**? Arctolite still moves its settings, layout and icons over on first start

---

## ✨ Launcher highlights

- 🏠 **iPad-style Home:** pages, folders, smart folders, edit mode for everything, all your apps (Start menu, Store, Steam, Epic) found automatically
- 🔎 **Spotlight search:** `12*(3+4)`, `5 km in miles`, `100 usd to eur`, *bluetooth*, files and the web; Enter runs the top result
- 📚 **App Library**, 🎨 **custom icons and icon packs**, 🔒 **hide and lock apps** (Windows Hello or PIN)
- 🧩 **iOS widgets:** Calendar, Weather, Now Playing, Sticky Note, System Monitor, Bluetooth Batteries, Countdown, Rainmeter skins and more
- ⚓ **macOS-style dock** with stacks, and a 🪟 **touch window bar** with snap layouts, a window switcher and a slide-to-switch home pill
- 🎛 **Arctolite Center:** pull down over any app for brightness, volume, Wi-Fi, Bluetooth, rotation lock and media

<div align="center"><img src="../snap.svg" alt="Drag a window up from the window bar and drop it on a snap layout" width="640"></div>

See the [**user guide**](../USER_GUIDE.md) for every feature.

---

<a id="gestures"></a>

## 👆 Gestures cheat sheet

| Where | Gesture | Does |
|---|---|---|
| 🏠 Home | **Tap** / **Hold** | Open an app / app menu (keep moving to drag) |
| 🏠 Home | **Swipe ← →** | Change page (past the last one: App Library, if on) |
| 🏠 Home | **Drag onto an app** | Make a folder |
| 🏠 Home | **Pinch** | Resize icons |
| 🏠 Home | **Swipe or scroll ↓ / ↑** | Arctolite Center / open windows |
| ⚓ Dock | **Drag an icon up & away** | Remove it |
| 🪟 Window bar | **Drag a window up** | Snap layouts (or drop on *Close*) |
| 🔝 Top edge | **Swipe ↓ over any app** | Arctolite Center |
| 🔻 Bottom pill | **Swipe ↑ / slide → ←** | Open windows / previous app |
| 🖐 Touchpad | **Two fingers ← →** / **three fingers ↑** | Change page / window switcher |
| 📏 Screen edges | **Swipe in** / **hold** / **draw** on an edge handle | Your actions: keyboard, Back, Orbit, apps… (Arctolite Edges) |
| ⌨️ Anywhere | `Ctrl+Alt+Space` / `Ctrl+Alt+W` / `Ctrl+Alt+C` | Launcher / window switcher / Arctolite Center |
| ⌨️ Anywhere | `Ctrl+Alt+O` / `Ctrl+Alt+R` | Orbit / start or stop a screen recording (Arctolite Edges) |

---

<a id="build"></a>

## 🛠 Build from source

Arctolite is **WPF on .NET 10**. Everything builds on **Windows, macOS or Linux** (cross-targeting Windows) with the [.NET 10 SDK](https://dotnet.microsoft.com/download):

```bash
git clone https://github.com/<you>/Arctolite.git
cd Arctolite
./build.sh          # runs the tests, then builds Arctolite.exe for x64 and ARM64
```

`build.sh` publishes `src/ArctoliteLaunch` as a self-contained single-file exe: `dist/arctolite-win-x64/Arctolite.exe` and `dist/arctolite-win-arm64/Arctolite.exe`. Every app is inside it. By hand:

```bash
dotnet publish src/ArctoliteLaunch -c Release -r win-x64 --self-contained true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true \
  -p:EnableCompressionInSingleFile=true -p:DebugType=none -o dist/arctolite-win-x64
```

<details>
<summary><b>🪟 Building on Windows (PowerShell)</b></summary>

```powershell
dotnet test tests/Arctolite.Tests
foreach ($rid in "win-x64","win-arm64") {
  dotnet publish src/ArctoliteLaunch -c Release -r $rid --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true -p:DebugType=none -o dist/arctolite-$rid
}
```

Builds made on Windows also get the Windows icon and version stamped into the exe.
</details>

<details>
<summary><b>🎨 Icons and banners</b></summary>

`dotnet run --project tools/IconGen` regenerates every app's icon (a bright 3D symbol on a vivid tile with the Arctolite A badge) (`assets/apps/Arctolite<App>.ico`, every size from 16 to 256 px drawn for that size, and `assets/apps/png/Arctolite<App>.png`), the launcher icon (`assets/Arctolite.ico`) and the animated GitHub banners in `docs/github/svg/`; add `-- --preview <folder>` for a contact sheet like `docs/design/icons-sheet.png`. The apps embed the .ico files and show the size drawn for each place (`UI/AppIcons.cs`).
</details>

<details>
<summary><b>🤖 Continuous integration</b></summary>

`.github/workflows/build.yml` builds and tests every push on `windows-latest`. Releases are made with `tools/Release/make_release.py` (see below), which produces `Arctolite-x64.exe`, `Arctolite-ARM64.exe` and their checksums.
</details>

> 🔢 **Releasing:** bump `<Version>` in `Directory.Build.props` (one version for Arctolite and every app), plus `installer/Arctolite.iss` if you use it. The update check compares versions, so an unbumped build won't replace an installed copy. [**docs/RELEASING.md**](../RELEASING.md) shows how to make the release folder.

---

<a id="architecture"></a>

## 🧭 Architecture

```mermaid
flowchart LR
    subgraph Core["Arctolite.Core (pure .NET, unit-tested)"]
        L[LayoutEngine · LayoutHistory]
        S[SearchIndex · MathExpression<br/>QuickConvert · SettingsPages]
        P[JsonStore + Migrations<br/>AppSettings + Sanitizer]
        AL[App logic<br/>ICS · RRULE · quick add · feeds<br/>mail threading · forecasts · Rainmeter]
    end
    subgraph App["Arctolite.exe (src/ArctoliteLaunch, WPF)"]
        W[LauncherWindow] --> V[LauncherViewModel]
        W --> UI[Home · Dock · Window bar · Switcher<br/>Spotlight · App Library · Widgets]
        W --> GC[Arctolite Center · edge panels]
        APPS[UI/Apps/* · Files · Player<br/>Photos · Browser]
        D[Discovery<br/>Start menu · Store · Steam · Epic] --> V
        PL[Platform<br/>Shell COM · Core Audio · DWM · DDC/CI]
        UI --> PL
    end
    V --> L & P
    D --> S
    APPS --> AL
```

<details>
<summary><b>📁 Project layout</b></summary>

```
Arctolite/
├─ src/
│  ├─ Arctolite.Core/        # layout, search, settings, persistence and app logic (no Windows APIs)
│  ├─ Arctolite.Media/       # packs libVLC for Arctolite Player
│  └─ ArctoliteLaunch/       # Arctolite.exe: the WPF launcher, with every app built in
│     ├─ Platform/           # P/Invoke + COM: shell, audio, windows, brightness
│     ├─ Services/           # discovery, icons, launching, app lock, icon packs, updater, installer, 2.x takeover…
│     ├─ UI/                 # home, dock, window bar, widgets, glass material, sheets
│     │  ├─ Apps/<App>/      # Music, Notes, … AI, Maps, Messages, Podcasts, Translate, Memos, Bible, Almanac, Edges
│     │  └─ Files/ Player/ Photos/ Browser/
│     └─ ViewModels/
├─ tests/Arctolite.Tests/    # xUnit tests for Core
├─ tools/IconGen/            # regenerates the app icons and GitHub banners
├─ assets/                   # app icons (.ico and 512 px .png)
├─ docs/                     # user guide, per-app READMEs (docs/apps), banners
├─ installer/                # optional Inno Setup script for Arctolite
├─ tools/Release/            # makes the release folder (exes, checksums, notes)
└─ build.sh                  # test + publish Arctolite.exe for x64 and ARM64
```
</details>

**Design notes**
- 🧪 Everything platform-independent lives in **Core** and is **unit-tested** on any OS.
- 🧩 Every app lives in `src/ArctoliteLaunch` and opens inside Arctolite (`Arctolite.exe --<app>`); the newer apps keep their data in `%LOCALAPPDATA%\Arctolite\<App>`. The internal id stays `ArctoliteLaunch` (data folder, single-instance lock, taskbar identity), so 2.x settings carry over.
- 🧊 The liquid glass is a real material: WPF has no backdrop-filter, so the launcher renders a blurred, saturated copy of its own wallpaper and each panel samples its slice through a lens.
- 🔐 Data is saved with **atomic writes, backups and schema migrations**. A corrupt file is recovered, never crashed on.
- 🔋 Nothing runs while the launcher is tucked away: no timers, no polling, no animations.

---

## 🤝 Contributing

Issues and pull requests are welcome! Please:
- run `dotnet test tests/Arctolite.Tests` before opening a PR
- keep new logic in **Core** when it doesn't need Windows APIs, and add tests
- test touch, mouse **and** keyboard paths for UI changes

See [**CHANGELOG.md**](../../CHANGELOG.md) for what's new.

---

## 📜 License

Released under the [**MIT License**](../../LICENSE). Free to use, modify and share. Third-party libraries, fonts and web services keep their own licenses and terms: see [**THIRD-PARTY-NOTICES.md**](../../THIRD-PARTY-NOTICES.md) (libVLC and TagLib# are LGPL-licensed and stay separate, dynamically linked libraries).

<div align="center">
<sub>Made with 🧊 for touchscreens · Arctolite isn't affiliated with Microsoft or Apple.</sub>
</div>
