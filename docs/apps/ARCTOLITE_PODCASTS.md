<div align="center">

<img src="../../assets/apps/png/ArctolitePodcasts.png" alt="Arctolite Podcasts icon" width="128">

# Arctolite Podcasts

**Find, follow and play podcasts with big touch controls: charts and search, downloads, speeds, a sleep timer, chapters and Up Next.**

<p>
  <img alt="Windows 11" src="https://img.shields.io/badge/Windows-11-0078D4?logo=windows11&logoColor=white">
  <img alt="Touch first" src="https://img.shields.io/badge/Touch-first-FF7A59">
  <img alt="Built into Arctolite" src="https://img.shields.io/badge/built%20into-Arctolite.exe-15CEEB">
  <img alt="version 3.1.0" src="https://img.shields.io/badge/version-3.1.0-8A63D2">
  <img alt="license MIT" src="https://img.shields.io/badge/license-MIT-F0B400">
</p>

</div>

---

**Arctolite Podcasts** is a podcast app in the spirit of Podbean and Apple Podcasts, made for a touchscreen PC. **Discover** shows from Apple's top charts or search the whole directory, **follow** them (or any show by its RSS address), and new episodes arrive on their own, with a **badge** on the show. Listen with **resume**, **0.5× to 3×** speed, **back 15 / forward 30**, a **sleep timer**, **chapters** and an **Up Next** queue; **download** episodes for offline listening (automatically on Wi-Fi if you like) within a storage limit. No account, no sign-up, no ads of its own.

---

## ✨ Features

### 🧭 Discover
- **Top shows** for your country (Apple's charts) as a grid of artwork
- **Search** the Apple Podcasts directory as you type; no key, no account
- Paste a **feed address** (http, `feed://`, `podcast://`) to open any show, even ones that aren't in a directory
- Open a show to **preview** its episodes before you follow it

### 📚 Library
- The shows you follow, with **new-episode badges**
- **Refreshes on its own** (when the app opens and every hour), only downloading feeds that changed (conditional GET); feeds that moved (`itunes:new-feed-url`) are followed to their new address
- Show pages: artwork, description, **Follow / Following**, **Latest Episode**, episode **search**, newest or oldest first (serial shows start oldest first), a **speed for this show**, **Mark All as Played**, automatic downloads on or off
- **Import and export OPML** (from Apple Podcasts, Pocket Casts, Overcast, Podbean, AntennaPod…), or paste a list of feed addresses

### 🏠 Listen Now
- What's playing, **Up Next**, **Continue Listening** (started episodes) and **New Episodes** from every show

### ▶️ Player
- **Resumes** where you stopped (a few seconds back, so you catch the end of the sentence); finished episodes are marked **played**
- **Speed 0.5× to 3×**, for everything or per show
- **Back 15 s / forward 30 s**, a big **scrubber** and the time left at your speed
- **Sleep timer:** 5, 10, 15, 30, 45 or 60 minutes (the sound fades out over the last ten seconds) or **end of episode**
- **Chapters:** Podcasting 2.0 chapter files and the chapters inside MP3s (ID3 CHAP); jump between them, tap one in the list, open its link
- **Up Next:** Play Next, Add to Up Next, reorder and remove; the next episode starts when one ends
- A **mini player** above the tabs and a full **Now Playing** sheet (swipe down to close) washed in the colours of the artwork
- **Windows media controls:** media keys, the volume flyout and the lock screen (Next / Previous skip forward 30 / back 15)

### 📝 Show notes
- The show's notes as **clean, readable text** (cleaned with Arctolite News' HTML sanitiser, no web view, nothing loads from the internet); links open in your browser
- **Timestamps** like `12:34` in the notes are **tappable**: playback jumps there

### ⬇️ Downloads
- Download any episode; it plays offline and the stream is used otherwise
- **Download the newest 1, 2, 3 or 5 episodes** of each show automatically, **only on Wi-Fi** or wired networks (not metered or mobile data) if you like
- A **storage limit** (1 to 25 GB, or none): played downloads go first, then the oldest; what's playing and Up Next are never removed
- **Remove played downloads** right away, after a day, after a week or never
- The Downloads tab shows progress, space used, and every downloaded episode

### 🎨 And
- Looks: **Light**, **Dark** or **OLED black**; until you pick one it matches Windows' light or dark setting (*Match Windows* goes back)
- Everything is big enough for a finger: tap for the obvious thing, long-press or the **…** button for the rest


### 🆕 New in Arctolite 3.0
- **Built into Arctolite:** one exe, `Arctolite.exe`, has every Arctolite app; open Podcasts from its tile on Home or with `Arctolite.exe --podcasts`. There's no separate Podcasts download any more, and your data and settings carry over
- **Looks:** Light, Dark or OLED black; until you pick one it matches Windows' light or dark setting (*Match Windows* goes back). Frosted and Gray are gone, and bars, menus and sheets are solid
- Per-app version numbers are retired: Podcasts shares Arctolite's version

### New in Arctolite 2.5
- **Readable text** everywhere: the hard-coded purple is gone, the shared accent is used only for highlights (with readable text on filled buttons), and Now Playing no longer covers the window's top bar
- **Arctolite blue** (#15CEEB) is the default accent (Windows' accent or your own colour in Arctolite's *Settings › Appearance*)
- **Opens full screen**, covering the taskbar, with **full screen**, **minimize**, **maximize** and **close** buttons always at the top right; leave full screen once and it opens as a maximized window next time. **F11** toggles; **Esc** no longer leaves full screen
- A new bright 3D **icon** with the Arctolite A badge, and modern slim **scroll bars**

---

## ⌨️ Keyboard shortcuts

| Keys | Action |
|---|---|
| `Space` | Play / pause |
| `Ctrl+←` / `Ctrl+→` | Back 15 / forward 30 seconds |
| `Ctrl+.` | Next speed |
| `Ctrl+P` | Open / close Now Playing |
| `Ctrl+F` | Discover (search) |
| `F5` | Refresh all shows |
| `Backspace` / `Alt+←` | Back |
| `Esc` | Close Now Playing |
| `F11` | Full screen |
| Media keys | Play/pause, skip |

---

## ⬇️ Open it

Arctolite Podcasts is built into **Arctolite**: get `Arctolite-x64.exe` (Intel / AMD) or `Arctolite-ARM64.exe` (Snapdragon / Surface Pro X) from [**Releases**](../../releases), open it, and tap Podcasts's tile on Home, or run `Arctolite.exe --podcasts`. **No installer needed, no admin rights.**

- Open a show: `Arctolite.exe --podcasts https://feeds.example.com/show.xml`; import subscriptions: `Arctolite.exe --podcasts podcasts.opml`
- Your shows, episodes, places and downloads live in `%LOCALAPPDATA%\Arctolite\Podcasts` (downloads in its `Downloads` folder)

> Windows 11 recommended (Windows 10 version 2004 or later works). Windows SmartScreen may warn about an unsigned app the first time: **More info › Run anyway**.

---

## 🛠 Build from source

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download). It builds on **Windows, macOS or Linux** (cross-targeting Windows):

```bash
./build.sh
```

It runs the unit tests and builds `Arctolite.exe` for x64 and ARM64 into `dist/arctolite-win-x64/` and `dist/arctolite-win-arm64/`. The app is `src/ArctoliteLaunch/UI/Apps/Podcasts/`; feed parsing (RSS with iTunes and Podcasting 2.0 tags), the directory, chapters, resume / speed / sleep / Up Next rules, download planning, show notes and OPML are in `src/Arctolite.Core/Apps/Podcasts/` and unit-tested (`tests/Arctolite.Tests/PodcastsTests.cs`).

---

## 💡 Good to know

- 🆕 Arctolite 3.1 was built and tested on a Mac and hasn't been run on Windows yet (3.0.1 has been confirmed working on Windows). If something doesn't work as described here, please [open an issue](../../issues)
- Playback uses **Windows' own media engine**, like Arctolite Music: MP3, AAC/M4A and most video podcasts (as sound)
- **Online services:** search and lookups use Apple's public **iTunes Search API**; the charts use Apple's public **marketing-tools RSS feed** (with the older iTunes chart feed as a fallback). Both are keyless; only your search words and country are sent. Feeds, artwork, chapters and audio come from each show's own host, as in any podcast app
- Feeds over 40 MB aren't read; the newest 400 episodes of each show are kept (plus any you've started or downloaded)

---

## 📜 License

Arctolite's own code is released under the [**MIT License**](../../LICENSE): free to use, change and share. Third-party libraries, fonts and web services keep their own licenses and terms; see [**THIRD-PARTY-NOTICES.md**](../../THIRD-PARTY-NOTICES.md). Podcast names, artwork and episodes belong to their creators; chart and search data are provided by Apple.

<div align="center"><sub>Made with 🧊 for touchscreens · Arctolite isn't affiliated with Microsoft, Apple or Podbean.</sub></div>
