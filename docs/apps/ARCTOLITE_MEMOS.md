<div align="center">

<img src="../../assets/apps/png/ArctoliteMemos.png" alt="Arctolite Voice Memos icon" width="128">

# Arctolite Voice Memos

**Record from your microphone in one tap, laid out like Voice Memos on an iPhone: a live waveform, trim, speed, skip silence and enhance.**

<p>
  <img alt="Windows 11" src="https://img.shields.io/badge/Windows-11-0078D4?logo=windows11&logoColor=white">
  <img alt="Touch first" src="https://img.shields.io/badge/Touch-first-FF7A59">
  <img alt="Built into Arctolite" src="https://img.shields.io/badge/built%20into-Arctolite.exe-15CEEB">
  <img alt="version 3.1.0" src="https://img.shields.io/badge/version-3.1.0-8A63D2">
  <img alt="license MIT" src="https://img.shields.io/badge/license-MIT-F0B400">
</p>

</div>

---

**Arctolite Voice Memos** is the recorder Windows never had: a list of your recordings and a **big red button** at the bottom. Tap it and a **live waveform** scrolls past while you talk, with a timer, an input level meter, **pause** and **Done**. Tap a recording to open it: a **waveform you can scrub** with your finger, skip 15 seconds either way, change the **speed**, **skip the silences**, **enhance** a noisy recording, **trim** it with two yellow handles, rename, duplicate or share it. Deleted recordings wait in **Recently Deleted** for 30 days. Everything stays on your PC.

---

## ✨ Features

### 🎙️ Recording
- **One tap to record**, one tap to stop: the recording is saved and opens, named with the date and time (never your location)
- **Live waveform** that scrolls as you speak, a big **timer** and a green / yellow / red **level meter**
- **Pause and resume** in the same recording, or **discard** it
- **AAC (.m4a)** by default (small, plays everywhere) or **lossless WAV**
- **Pick your microphone** in Settings (or follow Windows' default)
- Closing the window while recording **finishes and keeps** the recording
- No microphone, or microphone access turned off in Windows' privacy settings? It says so plainly, with a button that opens **Settings › Privacy › Microphone**

### ▶️ Playing
- Tap a recording to expand it: **waveform scrubber** (drag anywhere on it), elapsed and remaining time, **back 15 s / play / forward 15 s**
- **Options** (the sliders button): **speed 0.5× to 2×**, **Skip Silence** (jumps over quiet stretches) and **Enhance Recording** (turns the background down between words and evens out the volume; your original isn't touched)
- Speed, Skip Silence and Enhance are remembered for each recording

### ✂️ Editing
- **Trim:** drag the yellow handles on a big waveform, **Play Selection** to check, then **Trim** (keep the middle) or **Delete** (cut it out and join the rest)
- The original is kept in **Recently Deleted** as "… (before edit)", and the toast has **Undo**
- **Rename** (tap the title), **Duplicate**, **Favourite**

### 📤 Sharing
- **Copy the File** (paste it into an email, a chat or a folder), **Save a Copy As…**, **Show in File Explorer**
- Drag audio files onto the window, or **Import Audio…**, to add them as memos

### 🗑️ Recently Deleted
- Deleted recordings stay **30 days**, with the days left on each; **Recover** or **Delete Forever**, one at a time or all at once

### 📝 Transcripts (optional)
- With **Arctolite AI's offline speech engine** installed (Vosk, x64 PCs: turn on voice input in Arctolite AI's settings), **Transcribe** turns a recording into text on your PC. The transcript shows under the player and is searchable
- Without it, the menu item explains where to get it; nothing is downloaded by Voice Memos itself

### 🔎 And
- **Search** titles and transcripts
- Looks: **Light**, **Dark** or **OLED black**; until you pick one it matches Windows' light or dark setting (*Match Windows* goes back)
- Recordings are ordinary files in **Documents\Arctolite Voice Memos** (change the folder in Settings and they move with it). Audio files you put in that folder yourself appear in the list


### 🆕 New in Arctolite 3.0
- **Built into Arctolite:** one exe, `Arctolite.exe`, with every app inside; open Voice Memos from its tile on Home or with `Arctolite.exe --memos`. There's no separate download any more, and your data and settings carry over
- **Looks:** Light, Dark or OLED black, matching Windows' light or dark setting until you pick one (*Match Windows* goes back). Frosted and Gray are gone; bars, menus and sheets are solid
- Per-app version numbers are retired: Voice Memos shares Arctolite's version

### New in Arctolite 2.5
- **Arctolite blue** (#15CEEB) is the default accent (Windows' accent or your own colour in Arctolite's *Settings › Appearance*)
- **Opens full screen**, covering the taskbar, with **full screen**, **minimize**, **maximize** and **close** buttons always at the top right; leave full screen once and it opens as a maximized window next time. **F11** toggles; **Esc** no longer leaves full screen
- A new bright 3D **icon** with the Arctolite A badge, and modern slim **scroll bars**

---

## ⌨️ Keyboard shortcuts

| Keys | Action |
|---|---|
| `Ctrl+R` | Start / stop recording |
| `Space` | Play / pause the open recording (pause / resume while recording) |
| `←` / `→` | Back / forward 15 seconds |
| `F2` | Rename |
| `Del` | Delete (to Recently Deleted) |
| `Esc` | Close the open recording |
| `Ctrl+F` | Search |
| `F11` | Full screen |

On the waveform: arrow keys move the playhead 5 seconds; in Trim, `Ctrl+←/→` moves the start handle and `Shift+←/→` the end handle.

---

## ⬇️ Open it

Arctolite Voice Memos is built into **Arctolite**: get **`Arctolite-x64.exe`** (Intel / AMD) or **`Arctolite-ARM64.exe`** (Snapdragon / Surface Pro X) from [**Releases**](../../releases) and open it. **No admin rights.** Then tap the Voice Memos tile on Home, or run `Arctolite.exe --memos`.

- Open an audio file with it to add it as a memo: `Arctolite.exe --memos "interview.m4a"`
- Recordings: `Documents\Arctolite Voice Memos`; the list, titles, transcripts, waveform cache and Recently Deleted: `%LOCALAPPDATA%\Arctolite\Memos`

> Windows 11 recommended (Windows 10 version 2004 or later works). Windows SmartScreen may warn about an unsigned app the first time: **More info › Run anyway**.

---

## 🛠 Build from source

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download). It builds on **Windows, macOS or Linux** (cross-targeting Windows): `./build.sh` runs the unit tests and builds `Arctolite.exe` for x64 and ARM64 into `dist/arctolite-win-x64/` and `dist/arctolite-win-arm64/`.

The app is `src/ArctoliteLaunch/UI/Apps/Memos/`; the waveform, WAV, silence, enhance, trim and Recently Deleted logic is in `src/Arctolite.Core/Apps/Memos/` and unit-tested (`tests/Arctolite.Tests/MemosTests.cs`).

---

## 💡 Good to know

- 🆕 Arctolite Voice Memos is new and hasn't had much time on real Windows PCs yet. If something doesn't work as described here, please [open an issue](../../issues)
- Recording uses Windows' **AudioGraph** (Windows.Media.Audio); waveforms, trimming and enhance use Windows' **media transcoder**. Nothing extra is installed
- Enhance and "Delete" (cutting out the middle) decode the whole recording, so they're offered for recordings up to 45 minutes; Trim works at any length
- Nothing is sent online. Transcription, when available, runs on your PC

---

## 📜 License

Arctolite's own code is released under the [**MIT License**](../../LICENSE): free to use, change and share. Third-party libraries, fonts and web services keep their own licenses and terms; see [**THIRD-PARTY-NOTICES.md**](../../THIRD-PARTY-NOTICES.md).

<div align="center"><sub>Made with 🧊 for touchscreens · Arctolite isn't affiliated with Microsoft or Apple.</sub></div>
