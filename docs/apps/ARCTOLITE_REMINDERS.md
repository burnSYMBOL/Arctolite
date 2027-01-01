<p align="center"><img src="../../docs/github/svg/reminders-hero.svg" alt="Arctolite Reminders" width="100%"></p>

<div align="center">

<img src="../../assets/apps/png/ArctoliteReminders.png" alt="Arctolite Reminders icon" width="128">

# Arctolite Reminders

**Lists, due dates and repeats typed in plain English, with Windows notifications.**

<p>
  <img alt="Windows 11" src="https://img.shields.io/badge/Windows-11-0078D4?logo=windows11&logoColor=white">
  <img alt="Touch first" src="https://img.shields.io/badge/Touch-first-FF7A59">
  <img alt="Built into Arctolite" src="https://img.shields.io/badge/built%20into-Arctolite.exe-15CEEB">
  <img alt="version 3.1.0" src="https://img.shields.io/badge/version-3.1.0-8A63D2">
  <img alt="license MIT" src="https://img.shields.io/badge/license-MIT-F0B400">
</p>

</div>

---

**Arctolite Reminders** is Apple's Reminders for Windows: colourful lists, the **Today**, **Scheduled**, **All**, **Flagged** and **Completed** smart lists, and a quick-add box that understands plain English. Type *Call mom tomorrow at 5pm every week !!* and it sets the date, the time, the repeat and the priority for you. Tick things off with a tap or a swipe, add subtasks, and get **Windows notifications** with *Mark as completed* right on them, even when the app is closed.

---

## ✨ Features

### ✍️ Quick add in plain English
- Dates: *today*, *tonight*, *tomorrow*, *next week*, *this weekend*, *on friday*, *dec 25*, *25/12*, *2026-12-25*, *in 3 days*, *in half an hour*
- Times: *at 5*, *5:30pm*, *17:00*, *noon*, *morning*, *evening*
- Repeats: *every day*, *every other week*, *every weekday*, *every monday and thursday*, *monthly*, *yearly*
- Priority and flags: *!*, *!!*, *!!!*, *urgent*, *flagged*
- A live hint shows what was understood before you press Enter

### 📋 Lists and smart lists
- **My Lists** with a colour and one of 24 icons (starting with *Reminders* and *Shopping*)
- **Today** (including overdue), **Scheduled** (grouped by Overdue, Today, Tomorrow, the days ahead…), **All**, **Flagged** and **Completed**
- **Search** titles and notes

### ✅ Reminders
- Tick the circle to complete (with **Undo**); a repeating reminder moves on to its next date instead
- **Swipe right** for Done, **swipe left** for Flag and Delete; a long swipe does it straight away
- **Details:** notes, URL, date and time, repeat (the same picker as Arctolite Calendar), flag, priority, list and **subtasks**
- **Drag to reorder** inside a list, with mouse or touch

### 🔔 Notifications
- Every reminder with a due time becomes a **Windows notification**, even when the app is closed (date-only reminders at 9:00)
- Snooze (5 min to 1 day), **Mark as completed** without opening anything, or tap to jump straight to the reminder

### 📤 Import, export, back up
- Import to-dos from an `.ics` file, or a JSON backup
- **Export** everything or one list as `.ics`, or **back up as JSON**
- Looks: **Light**, **Dark** or **OLED black**; until you pick one it matches Windows' light or dark setting (*Match Windows* goes back)

### ✨ Arctolite AI
- 🆕 Ask Arctolite AI "what's due today?", or say "remind me to call mum at 6": the reminder is added only after you tap **Confirm**, and its notification opens Reminders


### 🆕 New in Arctolite 3.0
- **Built into Arctolite:** one exe, `Arctolite.exe`, has every Arctolite app; open Reminders from its tile on Home or with `Arctolite.exe --reminders`. There's no separate Reminders download any more, and your data and settings carry over
- **Looks:** Light, Dark or OLED black; until you pick one it matches Windows' light or dark setting (*Match Windows* goes back). Frosted and Gray are gone, and bars, menus and sheets are solid
- Per-app version numbers are retired: Reminders shares Arctolite's version

### New in Arctolite 2.5
- **Arctolite blue** (#15CEEB) is the default accent (Windows' accent or your own colour in Arctolite's *Settings › Appearance*)
- **Opens full screen**, covering the taskbar, with **full screen**, **minimize**, **maximize** and **close** buttons always at the top right; leave full screen once and it opens as a maximized window next time. **F11** toggles; **Esc** no longer leaves full screen
- A new bright 3D **icon** with the Arctolite A badge, and modern slim **scroll bars**

---

## ⌨️ Keyboard shortcuts

| Keys | Action |
|---|---|
| `Ctrl+N` | New reminder (focuses quick add) |
| `Ctrl+Shift+N` | New list |
| `Ctrl+F` | Search |
| `Enter` (quick add) | Add the reminder |
| `Enter` (subtask box) | Add the subtask |
| `F11` | Full screen |
| `Esc` | Close the sheet or menu |

---

## ⬇️ Open it

Arctolite Reminders is built into **Arctolite**: get `Arctolite-x64.exe` (Intel / AMD) or `Arctolite-ARM64.exe` (Snapdragon / Surface Pro X) from [**Releases**](../../releases), open it, and tap Reminders's tile on Home, or run `Arctolite.exe --reminders`. **No installer needed, no admin rights.**

- Import to-dos: `Arctolite.exe --reminders "todo.ics"` (or a JSON backup)
- Lists and settings live in `%LOCALAPPDATA%\Arctolite\Reminders`

> Windows 11 recommended (Windows 10 version 2004 or later works). Windows SmartScreen may warn about an unsigned app the first time: **More info › Run anyway**.

---

## 🛠 Build from source

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download). It builds on **Windows, macOS or Linux** (cross-targeting Windows):

```bash
./build.sh
```

It runs the unit tests and builds `Arctolite.exe` for x64 and ARM64 into `dist/arctolite-win-x64/` and `dist/arctolite-win-arm64/`. The code is `src/ArctoliteLaunch/UI/Apps/Reminders/` and `src/Arctolite.Core/Apps/Reminders/`.

---

## 💡 Good to know

- 🆕 Arctolite 3.1 was built and tested on a Mac and hasn't been run on Windows yet (3.0.1 has been confirmed working on Windows). If something doesn't work as described here, please [open an issue](../../issues)
- Notifications are handed to Windows ahead of time (the nearest 400); opening Reminders or starting Arctolite tops them up. Windows can't wake a sleeping PC for a notification
- Date-only reminders notify at 9:00; that time can't be changed in the app yet
- Subtasks are one level deep, and reordering works inside a list (not in smart lists)
- No cloud sync: your reminders stay on this PC (`%LOCALAPPDATA%\Arctolite\Reminders`). Use the `.ics` export to move them elsewhere

---

## 📜 License

Arctolite's own code is released under the [**MIT License**](../../LICENSE): free to use, change and share. Third-party libraries, fonts and web services keep their own licenses and terms; see [**THIRD-PARTY-NOTICES.md**](../../THIRD-PARTY-NOTICES.md).

<div align="center"><sub>Made with 🧊 for touchscreens · Arctolite isn't affiliated with Microsoft or Apple.</sub></div>
