<p align="center"><img src="../../docs/github/svg/music-hero.svg" alt="Arctolite Music" width="100%"></p>

<div align="center">

<img src="../../assets/apps/png/ArctoliteMusic.png" alt="Arctolite Music icon" width="128">

# Arctolite Music

**Your own music library, like Apple Music on an iPad: albums, artists, playlists and synced lyrics.**

<p>
  <img alt="Windows 11" src="https://img.shields.io/badge/Windows-11-0078D4?logo=windows11&logoColor=white">
  <img alt="Touch first" src="https://img.shields.io/badge/Touch-first-FF7A59">
  <img alt="Built into Arctolite" src="https://img.shields.io/badge/built%20into-Arctolite.exe-15CEEB">
  <img alt="version 3.1.0" src="https://img.shields.io/badge/version-3.1.0-8A63D2">
  <img alt="license MIT" src="https://img.shields.io/badge/license-MIT-F0B400">
</p>

</div>

---

**Arctolite Music** is the music app Windows never had: your own songs, laid out like Apple Music on an iPad. Big album artwork, artists, songs, genres and playlists, a full-screen **Now Playing** that washes the screen in the colours of the cover, **synced lyrics** that light up line by line, an **Up Next** queue you can shape, and **gapless playback** on Windows' own media engine. It reads your tags and cover art, remembers exactly where you were, and works with the keyboard's media keys and the lock screen. No account, no streaming, no ads: just your music.

---

## ✨ Features

### 📚 Your library
- **Albums**, **Artists**, **Songs**, **Genres** and **Playlists** in a segmented control; albums as a grid of artwork, sorted by title, artist, recently added or year (*The Beatles* sorts under B)
- **Album pages** with big artwork, Play and Shuffle, track numbers, *Disc 2* headers and the running time; compilations stay together under their album artist
- **Artist and genre pages** with their albums and songs
- Watches your **Music folder** and any folders you add; rescans only what's new or changed
- Cover art from the file's tags or a `cover.jpg` / `folder.jpg` beside it

### 🔎 Search
- One box for **artists, albums and songs** (and genres), with results as you type

### ▶️ Now Playing
- Full-screen artwork over a soft blur of its colours (the cover shrinks a little when paused), a scrubber with elapsed and remaining time, big Previous / Play / Next, and a volume slider; the scrubber and volume are drawn in the accent colour (3.1)
- **Swipe down** to close it, or tap the mini player (or swipe it up) to open it
- On a wide window, **lyrics or Up Next sit beside the artwork**

### 🎤 Synced lyrics
- Reads a `.lrc` file with the same name as the song (beside it or in a `Lyrics` folder), a `.txt`, or lyrics stored in the song's tags
- Synced lines **highlight and scroll** as the song plays; **tap a line to jump there**
- Optional: **Open Now Playing with lyrics**

### 📃 Up Next and playlists
- **Play Next** and **Add to Queue** on any song, album or artist; reorder or remove songs in **Up Next**
- **Shuffle** (the song you tapped plays first) and **Repeat** off / all / one
- **Playlists:** make them, add songs from any menu, reorder, rename, **import and export `.m3u8`**
- Opening a single song queues its whole folder in album order

### 🎧 Playback that just works
- **Gapless:** the next song is always preloaded
- Your queue, position, volume, shuffle and repeat are **saved**, so the next start picks up paused right where you stopped
- **Windows media controls:** media keys, the volume flyout and the lock screen; Arctolite's Now Playing widget shows it too
- Looks: **Light**, **Dark** or **OLED black**; until you pick one it matches Windows' light or dark setting (*Match Windows* goes back)

### ✨ Arctolite AI
- 🆕 Ask Arctolite AI "what's playing?" while Music is open


### 🆕 New in Arctolite 3.1
- Now Playing's **seek bar and volume slider use the accent colour** instead of white

### New in Arctolite 3.0
- **Built into Arctolite:** one exe, `Arctolite.exe`, with every app inside; open Music from its tile on Home or with `Arctolite.exe --music`. There's no separate download any more, and your data and settings carry over
- **Looks:** Light, Dark or OLED black, matching Windows' light or dark setting until you pick one (*Match Windows* goes back). Frosted and Gray are gone; bars, menus and sheets are solid
- Per-app version numbers are retired: Music shares Arctolite's version

### New in Arctolite 2.5
- **Now Playing** always fits its bottom row (lyrics, shuffle, repeat, Up Next), shrinking or hiding the artwork on short windows; the shared accent instead of Apple red
- **Arctolite blue** (#15CEEB) is the default accent (Windows' accent or your own colour in Arctolite's *Settings › Appearance*)
- **Opens full screen**, covering the taskbar, with **full screen**, **minimize**, **maximize** and **close** buttons always at the top right; leave full screen once and it opens as a maximized window next time. **F11** toggles; **Esc** no longer leaves full screen
- A new bright 3D **icon** with the Arctolite A badge, and modern slim **scroll bars**

---

## ⌨️ Keyboard shortcuts

| Keys | Action |
|---|---|
| `Space` | Play / pause |
| `Ctrl+→` / `Ctrl+←` | Next / previous song (or back to the start of this one) |
| `Ctrl+↑` / `Ctrl+↓` | Volume up / down |
| `Ctrl+F` | Search |
| `Ctrl+O` | Open songs |
| `Ctrl+S` | Shuffle on / off |
| `Ctrl+R` | Repeat: all → one → off |
| `Ctrl+P` | Open / close Now Playing |
| `Ctrl+L` | Now Playing with lyrics |
| `Ctrl+U` | Now Playing with Up Next |
| `Backspace` / `Alt+←` | Back |
| `Esc` | Close Now Playing |
| `F11` | Full screen |
| Media keys | Play/pause, next, previous |

---

## ⬇️ Open it

Arctolite Music is built into **Arctolite**: get **`Arctolite-x64.exe`** (Intel / AMD) or **`Arctolite-ARM64.exe`** (Snapdragon / Surface Pro X) from [**Releases**](../../releases) and open it. **No admin rights.** Then tap the Music tile on Home, or run `Arctolite.exe --music`.

- Play a song: `Arctolite.exe --music "song.flac"` queues its whole folder; a `.m3u8` is imported as a playlist
- Your library and settings live in `%LOCALAPPDATA%\Arctolite\Music`

> Windows 11 recommended (Windows 10 version 2004 or later works). Windows SmartScreen may warn about an unsigned app the first time: **More info › Run anyway**.

---

## 🛠 Build from source

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download). It builds on **Windows, macOS or Linux** (cross-targeting Windows): `./build.sh` runs the unit tests and builds `Arctolite.exe` for x64 and ARM64 into `dist/arctolite-win-x64/` and `dist/arctolite-win-arm64/`.

The code is `src/ArctoliteLaunch/UI/Apps/Music/`.

---

## 💡 Good to know

- 🆕 Arctolite 3.1 was built and tested on a Mac and hasn't been run on Windows yet (3.0.1 has been confirmed working on Windows). If something doesn't work as described here, please [open an issue](../../issues)
- Playback uses **Windows' own media engine** (MediaPlayer): MP3, AAC/M4A, ALAC, FLAC, WAV, WMA, plus **Ogg Vorbis and Opus with the Web Media Extensions** (normally preinstalled with Windows; get them from the Microsoft Store if those songs don't play). AIFF, APE and WavPack files are listed but only play if Windows has a codec for them. For everything else there's Arctolite Player
- Tags and artwork are read with TagLib#. Nothing is sent online: no streaming, no lyrics download, no account
- Your library index, playlists and cached covers live in `%LOCALAPPDATA%\Arctolite\Music`

---

## 📜 License

Arctolite's own code is released under the [**MIT License**](../../LICENSE): free to use, change and share. Third-party libraries, fonts and web services keep their own licenses and terms; see [**THIRD-PARTY-NOTICES.md**](../../THIRD-PARTY-NOTICES.md).

It reads tags with **TagLib#** © the TagLib# authors, under the **GNU LGPL 2.1**; it's dynamically linked as a separate DLL inside the single-file bundle, so it can be replaced.

<div align="center"><sub>Made with 🧊 for touchscreens · Arctolite isn't affiliated with Microsoft or Apple.</sub></div>
