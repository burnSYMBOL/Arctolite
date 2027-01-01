<div align="center">

<img src="../../assets/apps/png/ArctoliteMessages.png" alt="Arctolite Messages icon" width="128">

# Arctolite Messages

**Your phone's texts (Android or iPhone) as Apple Messages-style bubbles, through Microsoft Phone Link.**

<p>
  <img alt="Windows 11" src="https://img.shields.io/badge/Windows-11-0078D4?logo=windows11&logoColor=white">
  <img alt="Touch first" src="https://img.shields.io/badge/Touch-first-FF7A59">
  <img alt="Built into Arctolite" src="https://img.shields.io/badge/built%20into-Arctolite.exe-15CEEB">
  <img alt="version 3.1.0" src="https://img.shields.io/badge/version-3.1.0-8A63D2">
  <img alt="license MIT" src="https://img.shields.io/badge/license-MIT-F0B400">
</p>

</div>

---

**Arctolite Messages** puts the texts from your phone (Android, or an iPhone within Phone Link's limits) on your Windows touchscreen the way an iPhone shows them: a conversation list with avatars and unread dots, pinned conversations as big circles at the top, and chats with **blue and grey bubbles with tails**, time headings and photos inline. It reads the messages **Microsoft Phone Link** already syncs to your PC (for an iPhone, from Phone Link's window), and sends replies **through Phone Link**.

> ⚠️ **Unofficial.** Phone Link has no public API. Messages reads Phone Link's local message store (a copy of it, never the original) and sends by operating Phone Link's window for you. **Phone Link must be set up, paired and running**, and a Phone Link update could break reading or sending until Messages is updated. **iPhone:** Phone Link only has messages from while the iPhone was connected, no group conversations and no media (see below).

---

## ✨ Features

### 💬 Conversations
- Avatars from your phone's contacts (photos when Phone Link synced them, otherwise initials), names, the last message and its time (*9:41 AM*, *Yesterday*, *Tuesday*, *11/28/26*)
- **Unread dots**, **search** by name, number (however it's written) or text
- **Pinned conversations** at the top as big avatars
- **Swipe right** to mark read or unread; **swipe left** for **Pin** and **Hide** (a long swipe hides); press and hold for the same
- **Hide, not delete:** Phone Link can't delete messages on the phone, so hiding only takes a conversation off this list, and it comes back with its next message (Undo, *Show hidden conversations*, *Unhide all*)
- Group conversations with two faces and "Anna, Ben & 2 more"

### 🫧 Chats
- **iPhone-blue bubbles** for theirs, **grey** for yours (change either in *Bubble colours*: iPhone blue, SMS green, grey, accent or any colour), with **tails** on the last bubble of each run, grouped by sender and time, like iOS
- **Time headings** (*Today 9:41 AM*, *Sat, Nov 28 at 8:00 AM*); **tap a bubble** for its exact time
- **Photos inline** (tap to view, pinch to zoom, save); videos, audio and contact cards as attachments you can save
- **Big emoji** when a message is just one to three emoji
- Links are tappable; **link previews are off by default** (privacy: fetching a preview tells the site you got the link)
- *Sent* under your last message, **Not Delivered** with a red **!** when the phone couldn't send it
- In groups, the sender's name and avatar beside their messages

### ✍️ Writing
- A big compose box made for the on-screen keyboard, spelling check, a round **send** button
- **Emoji** panel (recent, smileys, gestures, hearts, things, symbols) plus Windows' own emoji panel
- **Enter sends** (Shift+Enter for a new line), or switch to Ctrl+Enter
- **New message** to anyone in your phone's contacts or any number

### 📤 Sending through Phone Link
- Messages opens Phone Link in the background, finds the conversation, types your text, presses Send, and puts Phone Link away again
- It then **checks the message reached Phone Link** from the phone; until it does, the bubble says so
- If Phone Link can't be driven, you get **"Couldn't send through Phone Link"** with your text already on the clipboard and an **Open in Phone Link** button
- *Copy send log* (⋯ menu) records each step for fixing things after a Phone Link update

### 🔔 Notifications
- Windows notifications for new messages while Arctolite runs; tap one to open the conversation
- Optional, and the message text can be hidden from them

### 📱 Several phones, Android and iPhone
- Every phone paired with Phone Link on this PC is found, Android or iPhone (from Phone Link's device information, its databases or its name); pick one from the ⋯ menu
- 🆕 **iPhone:** Phone Link for iPhone doesn't keep messages in a file Messages can read, so Messages reads Phone Link's **conversation list and open conversation from its window**: read-only and without bringing Phone Link forward. New messages show up within a second or two: Messages listens for changes in Phone Link's window and re-reads it every few seconds while a Messages window is on screen. With no Messages window on screen (and notifications on), it still checks Phone Link's conversation list every ~10 s, without selecting anything, so new messages get a notification and an unread badge. Keep Phone Link open on its Messages page. Sending works as for Android
- 🆕 **About iPhone messages:** Phone Link for iPhone works over Bluetooth and only has messages sent and received while the iPhone was connected to this PC (no older history), no group conversations, and no pictures, videos or other media; iMessage reactions and effects don't come through. Messages says so in the app

### 🧭 Setup
- A setup screen checks whether Phone Link is **installed**, **paired** and has **messages synced**, and whether it's **running**, with a button for each step, and the steps for Android (allow SMS in Link to Windows) and iPhone (Bluetooth: *Show Notifications* and *Sync Contacts*)
- 🆕 **Diagnostics…** (settings menu and setup screen): what Messages can see of Phone Link (the package, phone kinds, database files and their tables, which source is used, the window reader's status, the last error) with **Copy diagnostics**. It holds **no message text, phone numbers or names**: attach it to an issue if a phone still doesn't show

### 🎨 Looks
- **Light**, **Dark** or **OLED black**; until you pick one it matches Windows' light or dark setting (*Match Windows* goes back)


### 🆕 New in Arctolite 3.0
- **Built into Arctolite:** one exe, `Arctolite.exe`, with every app inside; open Messages from its tile on Home or with `Arctolite.exe --messages`. There's no separate download any more, and your data and settings carry over
- **Looks:** Light, Dark or OLED black, matching Windows' light or dark setting until you pick one (*Match Windows* goes back). Frosted and Gray are gone; bars, menus and sheets are solid
- Per-app version numbers are retired: Messages shares Arctolite's version

### New in Arctolite 2.5
- **iPhone** support through Phone Link, a **Diagnostics…** sheet with *Copy diagnostics*, and the iPhone's limits said plainly (see above)
- **Arctolite blue** (#15CEEB) is the default accent (Windows' accent or your own colour in Arctolite's *Settings › Appearance*)
- **Opens full screen**, covering the taskbar, with **full screen**, **minimize**, **maximize** and **close** buttons always at the top right; leave full screen once and it opens as a maximized window next time. **F11** toggles; **Esc** no longer leaves full screen
- A new bright 3D **icon** with the Arctolite A badge, and modern slim **scroll bars**

---

## ⌨️ Keyboard shortcuts

| Keys | Action |
|---|---|
| `Ctrl+N` | New message |
| `Ctrl+F` | Search conversations |
| `Enter` | Send (Shift+Enter: new line; or Ctrl+Enter when *Enter sends* is off) |
| `F5` / `Ctrl+R` | Read Phone Link's messages again |
| `Esc` | Back to the list (narrow window), clear the search, close a sheet |
| `F11` | Full screen |

---

## ⬇️ Open it

Arctolite Messages is built into **Arctolite**: get **`Arctolite-x64.exe`** (Intel / AMD) or **`Arctolite-ARM64.exe`** (Snapdragon / Surface Pro X) from [**Releases**](../../releases) and open it. **No admin rights.** Then tap the Messages tile on Home, or run `Arctolite.exe --messages`.

- Settings live in `%LOCALAPPDATA%\Arctolite\Messages` (pins, hidden conversations and read marks; never your messages, except a temporary copy while it runs)

> Needs [Microsoft Phone Link](https://apps.microsoft.com/detail/9NMPJ99VJBWV) paired with an Android phone or an iPhone. Windows 11 recommended. Windows SmartScreen may warn about an unsigned app the first time: **More info › Run anyway**.

---

## 🛠 Build from source

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download). It builds on **Windows, macOS or Linux** (cross-targeting Windows): `./build.sh` runs the unit tests and builds `Arctolite.exe` for x64 and ARM64 into `dist/arctolite-win-x64/` and `dist/arctolite-win-arm64/`.

The code is `src/ArctoliteLaunch/UI/Apps/Messages/` (the window, and `PhoneLinkSender.cs`, the only code that touches Phone Link's window) and `src/Arctolite.Core/Apps/Messages/` (reading Phone Link's store, the layout rules; tested without Windows).

---

## 🔧 How it works (and what to fix when Phone Link changes)

- **Where:** `%LOCALAPPDATA%\Packages\Microsoft.YourPhone_8wekyb3d8bbwe\LocalCache\Indexed\<device id>\System\Database\` holds `phone.db` (messages) and `contacts.db` for each paired phone (an iPhone may have no `phone.db`). Every such folder is found; the phone's kind comes from Phone Link's device metadata, Android texts in `phone.db`, the phone's name or the table names. If that folder moves, any `phone.db` deeper in the package's `LocalCache` or `LocalState` is used.
- **Reading:** both files (with their `-wal` logs) are copied to `%LOCALAPPDATA%\Arctolite\Messages\cache` and read there, so Phone Link's locks don't matter and its files are never written. A file watcher reads again a moment after Phone Link writes.
- **Other databases:** if `phone.db` holds no messages, every other database in the phone's folder is tried with the same discovery (iOS-style column names and Apple-epoch nanosecond times included).
- **Window reader (iPhone):** when no database holds messages, `PhoneLinkWindowReader` reads Phone Link's conversation list and open thread through UI Automation, read-only and never at the same time as sending. UI Automation events on Phone Link's window (structure, name/value and notification events, on a background MTA thread, debounced) trigger a light re-read of just the two lists (`PhoneLinkEvents`); polling is the fallback (2.5 s for an open conversation, 5 s for the list, backing off when quiet; the list alone every 10 s with no window on screen when notifications are on). Fresh reads are merged into the open thread and list changes raise notifications (`PhoneLinkLive`, unit-tested). The parsing (`PhoneLinkUiParse`) is pure and unit-tested.
- **Schema:** tables and columns are discovered at runtime (`PRAGMA table_info`). Expected: `message` (SMS: `message_id`, `thread_id`, `address`, `type`, `timestamp`, `status`, `body`, `read`), `mms` (`msg_box`, …), `mms_part` (`content_type`, `text`, `blob`), `mms_address` (`address`, `type` 137 from / 151 to), `conversation` (`recipient_list`), and in contacts.db `contact` (`display_name`, `thumbnail`) and `phonenumber` (`contact_id`, `phone_number`). Each field has fallbacks; a missing column is read as empty instead of failing. Timestamps may be FILETIME, Unix seconds/ms/µs or .NET ticks.
- **Sending:** UI Automation on Phone Link's window (process `PhoneExperienceHost`): Messages page → conversation (or New message + the number) → message box → Send. The names it looks for (iPhone compose names included) are in `messages.json` under `"Automation"` and can be edited; new defaults are merged into saved ones. Each step is logged as `[PhoneLinkSender]` in Arctolite's log and in *Copy send log*.

---

## 💡 Good to know

- 🆕 Arctolite Messages was built without a Windows PC with Phone Link to try it on (1.1's iPhone support included). If something doesn't work as described here, please [open an issue](../../issues) with *Copy send log* and *Copy diagnostics*
- **Read** and **unread** are kept by Messages: opening a conversation here doesn't mark it read on the phone
- Sending pictures isn't supported (text only); open Phone Link for that
- Phone Link sometimes keeps only a thumbnail of a photo, or none: those show *Open it in Phone Link*
- Colour emoji: Windows' classic desktop apps draw emoji in outline
- Everything stays on this PC; nothing goes online except link previews, and only if you turn them on

---

## 📜 License

Arctolite's own code is released under the [**MIT License**](../../LICENSE): free to use, change and share. Third-party libraries, fonts and web services keep their own licenses and terms; see [**THIRD-PARTY-NOTICES.md**](../../THIRD-PARTY-NOTICES.md).

<div align="center"><sub>Made with 🧊 for touchscreens · Arctolite isn't affiliated with Microsoft or Apple. Phone Link is a trademark of Microsoft.</sub></div>
