<p align="center"><img src="../../docs/github/svg/clock-hero.svg" alt="Arctolite Clock" width="100%"></p>

<div align="center">

<img src="../../assets/apps/png/ArctoliteClock.png" alt="Arctolite Clock icon" width="128">

# Arctolite Clock

**World clock, alarms that ring with the app closed, stopwatch and timers.**

<p>
  <img alt="Windows 11" src="https://img.shields.io/badge/Windows-11-0078D4?logo=windows11&logoColor=white">
  <img alt="Touch first" src="https://img.shields.io/badge/Touch-first-FF7A59">
  <img alt="Built into Arctolite" src="https://img.shields.io/badge/built%20into-Arctolite.exe-15CEEB">
  <img alt="version 3.1.0" src="https://img.shields.io/badge/version-3.1.0-8A63D2">
  <img alt="license MIT" src="https://img.shields.io/badge/license-MIT-F0B400">
</p>

</div>

---

**Arctolite Clock** is the iOS Clock app for Windows: **World Clock**, **Alarms**, **Stopwatch** and **Timers** behind four big tabs. The part that matters most: **alarms and timers ring even when Clock is closed**, because they're handed to Windows as alarm notifications with a looping sound and Snooze and Dismiss buttons. Keep Clock open and it rings full-window instead, with your own sound. Several timers at once, laps with the fastest and slowest highlighted, and analog faces for your world clocks.

---

## ✨ Features

### 🌍 World Clock
- Add cities from about 400 (search by name, country or time zone); each row says *Today, +3 h* or *Tomorrow, +5 h 30 min*, with a sun or moon
- Digital times, or **analog faces** (light by day, dark by night)
- Reorder or remove them in **Edit**

### ⏰ Alarms
- Big times with on/off switches and *Next alarm in 7 h 20 min*
- **Repeat** on any weekdays (or once), a **label**, a **sound** and **snooze** (5, 9, 10 or 15 minutes)
- Sounds: Windows' **Alarm 1–10** and **Ring 1–10**, or **your own file** (WAV, MP3, WMA, M4A, AAC, FLAC)
- **Rings with Clock closed:** Windows shows an alarm notification with a looping sound, Snooze and Dismiss
- **With Clock open:** a full-window ringing screen with **Snooze** and **Stop**, on top of everything
- One-time alarms switch themselves off after ringing

### ⏱ Stopwatch
- Hundredths of a second, **Lap** and **Reset**; the fastest lap green, the slowest red
- Keeps running while Clock is closed

### ⏲ Timers
- **Several timers at once**, each with a progress ring, *Ends 14:35*, Pause / Resume and Cancel
- One-tap chips for your last lengths and presets (1 min to 2 h), or **Custom** hours, minutes and seconds
- An optional label and a *When done* sound; **Repeat** restarts the same timer
- Timers keep running when Clock is closed, and Windows rings when one is done

### ⚙️ Settings
- **24-hour clock** (follows your region by default), **Analog world clocks**
- **Keep the PC awake while timing** (while a timer or the stopwatch runs and Clock is open)
- Looks: **Light**, **Dark** or **OLED black**; until you pick one it matches Windows' light or dark setting (*Match Windows* goes back)


### 🆕 New in Arctolite 3.0
- **Built into Arctolite:** Arctolite Clock is part of the one exe, `Arctolite.exe` (open it from Home or with `Arctolite.exe --clock`). There's no separate download any more; your data and settings carry over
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
| `1` / `2` / `3` / `4` | World Clock / Alarms / Stopwatch / Timers |
| `Space` | Start / stop the stopwatch |
| `L` | Lap (or reset when stopped) |
| `Ctrl+N` | Add a city, a new alarm or a custom timer (on that tab) |
| `Enter` (city search) | Pick the first city |
| `F11` | Full screen |
| `Esc` | Close the sheet or menu |

---

## ⬇️ Open it

Arctolite Clock is built into **Arctolite**: get **`Arctolite-x64.exe`** (Intel / AMD) or **`Arctolite-ARM64.exe`** (Snapdragon / Surface Pro X) from [**Releases**](../../releases), open it, and tap its tile on Home, or run `Arctolite.exe --clock`. **No admin rights needed.**

- Alarms, timers and settings live in `%LOCALAPPDATA%\Arctolite\Clock`

> Windows 11 recommended (Windows 10 version 2004 or later works). Windows SmartScreen may warn about an unsigned app the first time: **More info › Run anyway**.

---

## 🛠 Build from source

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download). It builds on **Windows, macOS or Linux** (cross-targeting Windows):

```bash
./build.sh
```

It runs the unit tests, then builds `Arctolite.exe` (every app built in) for x64 and ARM64 into `dist/arctolite-win-x64/` and `dist/arctolite-win-arm64/`. The code is `src/ArctoliteLaunch/UI/Apps/Clock/` and `src/Arctolite.Core/Apps/Clock/`.

---

## 💡 Good to know

- 🆕 Arctolite 3.1 was built and tested on a Mac and **hasn't been run on Windows yet** (3.0.1 has been confirmed working on Windows). If something doesn't work as described here, please [open an issue](../../issues)
- Alarms ring through **Windows notifications** when Clock is closed, but Windows **can't wake a sleeping PC** to show one: the alarm rings as soon as the PC wakes. Keep the PC awake (or plugged in with sleep off) for alarms you can't miss
- **Your own alarm sound plays only while Clock is open**; with Clock closed, Windows plays its alarm sound
- Alarms are handed to Windows up to 4 weeks ahead; opening Clock, or starting Arctolite, tops them up
- Notifications must be allowed for Arctolite Clock in Windows Settings › System › Notifications; Do Not Disturb may hold them back unless alarms are allowed through
- Everything stays on this PC (`%LOCALAPPDATA%\Arctolite\Clock`); nothing goes online

---

## 📜 License

Arctolite's own code is released under the [**MIT License**](../../LICENSE): free to use, change and share. Third-party libraries, fonts and web services keep their own licenses and terms; see [**THIRD-PARTY-NOTICES.md**](../../THIRD-PARTY-NOTICES.md).

<div align="center"><sub>Made with 🧊 for touchscreens · Arctolite isn't affiliated with Microsoft or Apple.</sub></div>
