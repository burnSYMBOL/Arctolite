<p align="center"><img src="../../docs/github/svg/mail-hero.svg" alt="Arctolite Mail" width="100%"></p>

<div align="center">

<img src="../../assets/apps/png/ArctoliteMail.png" alt="Arctolite Mail icon" width="128">

# Arctolite Mail

**A simple, iOS-style inbox for Gmail, Outlook.com, Yahoo, iCloud and any IMAP account.**

<p>
  <img alt="Windows 11" src="https://img.shields.io/badge/Windows-11-0078D4?logo=windows11&logoColor=white">
  <img alt="Touch first" src="https://img.shields.io/badge/Touch-first-FF7A59">
  <img alt="Built into Arctolite" src="https://img.shields.io/badge/built%20into-Arctolite.exe-15CEEB">
  <img alt="version 3.1.0" src="https://img.shields.io/badge/version-3.1.0-8A63D2">
  <img alt="license MIT" src="https://img.shields.io/badge/license-MIT-F0B400">
</p>

</div>

---

**Arctolite Mail** is a simple, iOS-style inbox for **Gmail, Outlook.com, Yahoo, iCloud and any IMAP account**. Add an account with an app password (or sign in with Google or Microsoft), and you get **All Inboxes**, **conversations**, **swipe to archive**, a live inbox that updates the moment mail arrives, and a message view that **blocks tracking pictures** and never runs a script. Write with bold, lists and links, attach files by dropping them on the window, and keep drafts on the server so they're everywhere you read mail. Your passwords are encrypted by Windows and never leave your PC except to sign in to your mail server.

---

## ✨ Features

### 👤 Accounts
- Presets for **Gmail**, **Outlook.com / Hotmail**, **Yahoo Mail** and **iCloud Mail**, plus **Other (IMAP)** with full server settings; the provider is picked from your address
- Sign in with an **app password** (a *Make an app password* button opens the right page), or **Sign in with Google / Microsoft** in your browser (see *Good to know*)
- Settings are checked with the server before the account is saved; no name needed to set up (mail goes out from your address); an optional **display name**, sidebar name and **signature** per account in its settings

### 📥 Inbox
- **All Inboxes** and **Flagged** across accounts, then every account's folders (Inbox, Drafts, Sent, Junk, Trash, Archive…)
- **Conversations:** replies grouped with the message they answer (or one by one, your choice)
- A **live inbox** (IMAP IDLE) while Mail is open, plus pull down or `F5` to check
- **Push (instant), with less battery** (3.19): each account keeps one quiet connection waiting in IMAP IDLE on the inbox, so
  new mail, deletions and read/flag changes made elsewhere show up at once, and only what changed is fetched (new UIDs
  since the last one seen; with CONDSTORE only the flags that changed). IDLE is renewed every 20 minutes (9 on Gmail).
  A dropped connection retries after 1 s, 2 s, 4 s … up to 5 minutes, and straight away when the network comes back or
  the PC wakes from sleep. On a metered connection or battery saver, new mail isn't downloaded ahead (on other
  connections, small new messages are, so they open instantly). Account settings › **Push (instant)** (on by default):
  off, or a server without IDLE, checks every 5 minutes instead. Other folders refresh when opened and every 15 minutes
  while shown.
- One to three lines of preview, unread dots, flags and paper clips
- The open message's row and the open mailbox (All Inboxes, Inbox, Sent, Spam…) have the **accent glow** (Settings › Appearance › Accent glow); Mail settings › *Selected email and mailbox highlight* switches both to an accent or white outline or none, in the accent or a colour you pick
- **Dark email backgrounds:** in the Dark and OLED black looks, HTML emails are shown on the theme's background (pure black for OLED) with light text; pictures keep their colours. Each email has an *Original colours* / *Dark colours* button for messages that look wrong; Mail settings › *Dark email backgrounds* › *Always original* keeps senders' colours
- Slim **modern scroll bars** everywhere (list, message, compose, settings), matched to Light, Dark and OLED black
- Three layouts that follow the window: mailboxes | list | message on a wide screen, down to one pane at a time on a narrow one
- Older mail loads as you scroll; recent mail and opened messages are kept on the PC for speed

### 👆 Swipe and act
- **Swipe right** and **swipe left** for *Read / unread*, *Flag*, *Archive* or *Trash* (you choose; right = read/unread, left = archive to start)
- Touch and hold (or right-click) for Reply, Reply all, Forward, Archive, Move to…, Delete
- After archiving or deleting, the next message opens

### 🛡 A safe message view
- HTML mail is cleaned and shown with **scripts off**, nothing loaded from inside the page, and links opening in your browser
- **Pictures from the internet are blocked** until you tap *Load images* (or *Always from this sender*), because senders use them to see when you open mail
- Risky attachments (programs, scripts, shortcuts) ask before opening; *Save all attachments*, *Save as .eml file*, *Print*

### ✉️ Writing
- Formatted text (**bold**, *italic*, underline, lists, links) or plain text, with spell check
- **Address suggestions** from the people you write to and hear from
- Reply, Reply all (without yourself or duplicates) and Forward (with the original attachments), properly quoted
- **Attach** files or drop them on the window; **drafts** saved to the server's Drafts folder; *Send without a subject?* and bad-address checks

### 🔎 Search
- Type to filter the loaded mail instantly; press **Enter** to search the server too

### ✨ Arctolite AI
- 🆕 In a message's ⋯ menu: **Summarise this email** and **Draft a reply with Arctolite AI**. The message goes to Arctolite AI on your PC; nothing is sent anywhere
- 🆕 Arctolite AI can answer "summarise my unread mail" from what Mail has already downloaded (it never signs in itself)


### 🆕 New in Arctolite 3.0
- **Built into Arctolite:** one exe, `Arctolite.exe`, with every app inside; open Mail from its tile on Home or with `Arctolite.exe --mail`. There's no separate download any more, and your data and settings carry over
- **Looks:** Light, Dark or OLED black, matching Windows' light or dark setting until you pick one (*Match Windows* goes back). Frosted and Gray are gone; bars, menus and sheets are solid
- Per-app version numbers are retired: Mail shares Arctolite's version

### New in Arctolite 2.5
- **Arctolite blue** (#15CEEB) is the default accent (Windows' accent or your own colour in Arctolite's *Settings › Appearance*)
- **Opens full screen**, covering the taskbar, with **full screen**, **minimize**, **maximize** and **close** buttons always at the top right; leave full screen once and it opens as a maximized window next time. **F11** toggles; **Esc** no longer leaves full screen
- A new bright 3D **icon** with the Arctolite A badge, and modern slim **scroll bars**

---

## ⌨️ Keyboard shortcuts

| Keys | Action |
|---|---|
| `Ctrl+N` | New message |
| `Ctrl+F` | Search (`Enter` searches the server, `Esc` clears) |
| `Ctrl+R` / `Ctrl+Shift+R` | Reply / reply all |
| `Ctrl+Shift+F` | Forward |
| `Ctrl+U` | Mark read / unread |
| `Ctrl+P` | Print |
| `F5` | Check for mail |
| `↓` / `J` | Next conversation |
| `↑` / `K` | Previous conversation |
| `E` | Archive |
| `S` | Flag / unflag |
| `Delete` | Delete |
| `Esc` | Close the message |
| `Ctrl` + mouse wheel | Zoom the message |

**While writing:** `Ctrl+Enter` send · `Ctrl+S` save draft · `Ctrl+B` / `Ctrl+I` / `Ctrl+U` bold / italic / underline.

---

## ⬇️ Open it

Arctolite Mail is built into **Arctolite**: get **`Arctolite-x64.exe`** (Intel / AMD) or **`Arctolite-ARM64.exe`** (Snapdragon / Surface Pro X) from [**Releases**](../../releases) and open it. **No admin rights.** Then tap the Mail tile on Home, or run `Arctolite.exe --mail`.

- Write to someone: `Arctolite.exe --mail "mailto:hello@example.com"`; an `.eml` file opens read-only
- Settings and the mail cache live in `%LOCALAPPDATA%\Arctolite\Mail`

> Windows 11 recommended (Windows 10 version 2004 or later works). Windows SmartScreen may warn about an unsigned app the first time: **More info › Run anyway**.

---

## 🛠 Build from source

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download). It builds on **Windows, macOS or Linux** (cross-targeting Windows): `./build.sh` runs the unit tests and builds `Arctolite.exe` for x64 and ARM64 into `dist/arctolite-win-x64/` and `dist/arctolite-win-arm64/`.

The code is `src/ArctoliteLaunch/UI/Apps/Mail/` and `src/Arctolite.Core/Apps/Mail/`.

---

## 💡 Good to know

- 🆕 Arctolite 3.1 was built and tested on a Mac and hasn't been run on Windows yet (3.0.1 has been confirmed working on Windows). If something doesn't work as described here, please [open an issue](../../issues)
- **Sign in with Google or Microsoft needs your own OAuth client ID** (Mail settings › *Sign in with Google or Microsoft*): a Google Cloud *Desktop app* client with the Gmail scope, or a Microsoft Entra app registration with the *Mobile and desktop* redirect `http://localhost` and IMAP.AccessAsUser.All + SMTP.Send. Without one, use **app passwords** (Gmail, Yahoo and iCloud need them; personal Outlook.com accounts may refuse passwords and need the Microsoft sign-in)
- **No Windows notifications for new mail:** new mail shows inside Mail (and flashes its taskbar button) while a Mail window is open; nothing checks in the background when it's closed
- **Drafts reopen as plain text:** formatting in a saved draft is lost when you open it again; replies quote the original as plain text
- Drafts are saved to the server, so saving one needs a connection. Attachments over 35 MB are refused
- Passwords and sign-in tokens are encrypted with Windows (DPAPI) for your Windows account in `%LOCALAPPDATA%\Arctolite\Mail\Secrets`, never in the settings file. Viewing mail needs Microsoft Edge WebView2

---

## 📜 License

Arctolite's own code is released under the [**MIT License**](../../LICENSE): free to use, change and share. Third-party libraries, fonts and web services keep their own licenses and terms; see [**THIRD-PARTY-NOTICES.md**](../../THIRD-PARTY-NOTICES.md).

It uses **MailKit** and **MimeKit** © .NET Foundation and contributors (MIT), **BouncyCastle** (MIT), **System.Security.Cryptography.ProtectedData** (MIT) and **Microsoft Edge WebView2**.

<div align="center"><sub>Made with 🧊 for touchscreens · Arctolite isn't affiliated with Microsoft or Apple.</sub></div>
