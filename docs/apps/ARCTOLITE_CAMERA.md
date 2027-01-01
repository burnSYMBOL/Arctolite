<p align="center"><img src="../../docs/github/svg/camera-hero.svg" alt="Arctolite Camera" width="100%"></p>

<div align="center">

<img src="../../assets/apps/png/ArctoliteCamera.png" alt="Arctolite Camera icon" width="128">

# Arctolite Camera

**Photos, videos and a QR and barcode scanner for your Windows webcam, the iPhone way.**

<p>
  <img alt="Windows 11" src="https://img.shields.io/badge/Windows-11-0078D4?logo=windows11&logoColor=white">
  <img alt="Touch first" src="https://img.shields.io/badge/Touch-first-FF7A59">
  <img alt="Built into Arctolite" src="https://img.shields.io/badge/built%20into-Arctolite.exe-15CEEB">
  <img alt="version 3.1.0" src="https://img.shields.io/badge/version-3.1.0-8A63D2">
  <img alt="license MIT" src="https://img.shields.io/badge/license-MIT-F0B400">
</p>

</div>

---

**Arctolite Camera** is the iPhone camera for your laptop or tablet's webcam: the live picture fills the window, a big white shutter sits under your thumb, and you swipe between **VIDEO**, **PHOTO** and **QR CODE**. Self-timer with a big countdown, a rule-of-thirds grid, the torch as a flash where your camera has one, mirrored selfies, one-tap camera switching, and a **QR and barcode scanner** that knows what it found: open the link, copy the Wi-Fi password, call the number, show the place on a map.

---

## ✨ Features

### 📸 Photo
- Tap the shutter (or press `Space`) for a photo, with a white flash on screen
- **Self-timer** 3 or 10 seconds with a big 3-2-1 countdown (tap again to cancel)
- **Grid** that splits the picture into thirds
- **Flash** uses the camera's torch, where it has one
- **Mirror front camera:** selfies are saved the way the preview shows them (or not, if you prefer)

### 🎥 Video
- MP4 recording with sound, a red recording timer, and the torch kept on while you film if you turn it on
- The microphone is only opened in video mode, so its light stays off for photos and QR codes; without microphone access, videos record silently

### 🔳 QR codes and barcodes
- Point and it finds the code, draws a box around it and shows a card:
  - **Website** › *Open Link* · **Email** › *Write Email* · **Phone** › *Call* · **Text message** › *Send Text*
  - **Wi-Fi network** › *Wi-Fi Settings* and *Copy Password*
  - **Location** › *Show on Map* · **Product barcode** › *Search the Web* · **Contact**, text and other codes
- Reads **QR, Data Matrix, Aztec, PDF417, EAN-13, EAN-8, UPC-A, UPC-E, Code 128, Code 39 and ITF**; every card has *Copy*

### 🧭 Easy to use
- Swipe sideways or tap a mode to switch; **Switch camera** when you have more than one (front, back, or a USB webcam)
- The **last shot** sits at the bottom left: tap it to open it in Arctolite Photos (or Arctolite Player for videos)
- Saves to your **Camera Roll** (`Pictures\Camera Roll`) as `IMG_20261204_093000.jpg` and `VID_….mp4`
- Clear help when there's **no camera**, **camera access is off** (with a button to the right Windows Settings page) or the camera is **busy** in another app
- The camera is let go while the window is minimized, so its light goes off
- Looks: **Light**, **Dark** or **OLED black**; until you pick one it matches Windows' light or dark setting (*Match Windows* goes back)

### ✨ Arctolite AI
- 🆕 **Ask AI about this picture** on the *Photo saved* message, or right-click the last shot. Pictures need Arctolite AI's Gemma 3 4B model, which runs on your PC


### 🆕 New in Arctolite 3.0
- **Built into Arctolite:** Arctolite Camera is part of the one exe, `Arctolite.exe` (open it from Home or with `Arctolite.exe --camera`). There's no separate download any more; your data and settings carry over
- **Looks:** Light, Dark and OLED black, matching Windows' light or dark setting until you pick one (*Match Windows* goes back). Frosted and Gray are gone; bars, menus and sheets are solid
- The app no longer has a version of its own: it shares Arctolite's (3.0.0)

### New in Arctolite 2.5
- **Arctolite blue** (#15CEEB) is the default accent (Windows' accent or your own colour are in Arctolite's *Settings › Appearance*)
- **Opens full screen**, covering the taskbar, with **full screen**, **minimize**, **maximize** and **close** buttons always at the top right; leave full screen once and it opens as a maximized window next time. **F11** toggles; **Esc** no longer leaves full screen
- A new bright 3D **icon** with the Arctolite A badge, and modern slim **scroll bars**

---

## ⌨️ Keyboard shortcuts

| Keys | Action |
|---|---|
| `Space` / `Enter` | Shutter: take a photo, start or stop a video, cancel the timer |
| `←` / `→` | Previous / next mode |
| `C` | Switch camera |
| `T` | Timer: off → 3 s → 10 s (photo mode) |
| `G` | Grid on / off |
| `F` | Flash (torch) on / off |
| `F11` | Full screen |
| `Esc` | Close a sheet |

---

## ⬇️ Open it

Arctolite Camera is built into **Arctolite**: get **`Arctolite-x64.exe`** (Intel / AMD) or **`Arctolite-ARM64.exe`** (Snapdragon / Surface Pro X) from [**Releases**](../../releases), open it, and tap its tile on Home, or run `Arctolite.exe --camera`. **No admin rights needed.**

- Photos and videos are saved to `Pictures\Camera Roll`; settings live in `%LOCALAPPDATA%\Arctolite\Camera`

> Windows 11 recommended (Windows 10 version 2004 or later works). Windows SmartScreen may warn about an unsigned app the first time: **More info › Run anyway**.

---

## 🛠 Build from source

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download). It builds on **Windows, macOS or Linux** (cross-targeting Windows):

```bash
./build.sh
```

It runs the unit tests, then builds `Arctolite.exe` (every app built in) for x64 and ARM64 into `dist/arctolite-win-x64/` and `dist/arctolite-win-arm64/`. The code is `src/ArctoliteLaunch/UI/Apps/Camera/`.

---

## 💡 Good to know

- 🆕 Arctolite 3.1 was built and tested on a Mac and **hasn't been run on Windows yet** (3.0.1 has been confirmed working on Windows). If something doesn't work as described here, please [open an issue](../../issues)
- **Photos come from the live video stream**, not a separate still capture, so they're at most about **1920 px wide** (for example 1920×1080), whatever your camera's still resolution
- **Flash is the torch** (video light), and only on cameras that have one; most laptop webcams don't, so the button stays hidden
- Needs Windows camera access: **Settings › Privacy & security › Camera** › *Camera access* and *Let desktop apps access your camera*. The microphone is optional
- The camera is used exclusively while the app is open, so a video call can't share it at the same time
- Scanned codes never act on their own: links, maps (Bing Maps) and product searches (Bing) only open when you tap them. Wi-Fi codes don't join the network for you; they open Wi-Fi settings and copy the password

---

## 📜 License

Arctolite's own code is released under the [**MIT License**](../../LICENSE): free to use, change and share. Third-party libraries, fonts and web services keep their own licenses and terms; see [**THIRD-PARTY-NOTICES.md**](../../THIRD-PARTY-NOTICES.md).

QR and barcode reading uses **ZXing.Net** (Apache-2.0).

<div align="center"><sub>Made with 🧊 for touchscreens · Arctolite isn't affiliated with Microsoft or Apple.</sub></div>
