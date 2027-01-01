<div align="center">

<img src="../../assets/apps/png/ArctoliteBible.png" alt="Arctolite Bible icon" width="128">

# Arctolite Bible

**Read, search and highlight the Bible, with reading plans and a Verse of the Day. Like YouVersion, made for touch.**

<p>
  <img alt="Windows 11" src="https://img.shields.io/badge/Windows-11-0078D4?logo=windows11&logoColor=white">
  <img alt="Touch first" src="https://img.shields.io/badge/Touch-first-FF7A59">
  <img alt="Built into Arctolite" src="https://img.shields.io/badge/built%20into-Arctolite.exe-15CEEB">
  <img alt="version 3.1.0" src="https://img.shields.io/badge/version-3.1.0-8A63D2">
  <img alt="license MIT" src="https://img.shields.io/badge/license-MIT-F0B400">
</p>

</div>

---

**Arctolite Bible** is the Bible app from bible.com and the YouVersion app, for Windows: a clean reader you swipe through chapter by chapter, highlights in five colours, notes, bookmarks, a **Verse of the Day** you can share as a picture, fast full-text search, **reading plans with daily reminders**, translations side by side, and reading aloud with natural or Windows voices. Import your own Bible as an **EPUB** too. The texts are **public-domain translations** downloaded the first time you use them (about 10 MB each, checked before use), then everything works offline.

---

## ✨ Features

### 📖 Read
- **Big book and chapter grid** (Old / New Testament), or type a passage: *John 3:16*, *1 Cor 13:4-7*, *Ps 23*
- **Swipe left and right** to change chapter (the page follows your finger), or the round ‹ › buttons, or ← →
- Paragraphs like a printed Bible (or one verse per line), verse numbers, **words of Jesus in red** (KJV, WEB)
- **Text settings:** size, line spacing, serif or sans-serif
- **Side by side:** two translations verse by verse

### ✍️ Select verses and words
- **Tap** one or more verses, or **select words and lines**: drag with the mouse or pen (double-click a word), or on a touch screen **press and hold a word, then drag**; round **handles** at both ends adjust the selection with any pointer
- A bar appears with:
- **Highlight** in yellow, green, blue, pink or orange (or remove it) — on the verses the selection covers
- **Note**: write about the verses (a ✎ mark shows in the text; selected words become the note's quote)
- **Bookmark**, **Copy** and **Share** (the selected words with the reference, e.g. *John 3:16 (KJV)*; Ctrl+C does the same), **Picture** (see below)
- **Compare**: the same verses in every translation you've downloaded
- **Listen**: read aloud from there

### 🌅 Today
- **Verse of the Day**: the same verse for everyone on a date (a rotation through 120 well-loved passages)
- **Share as a picture**: a 1080 × 1080 card in five styles, copied to the clipboard or saved as PNG
- *Continue reading* where you left off, and today's reading in each plan

### 🔎 Search
- Every verse in an instant (SQLite full-text index): all the words must appear; *"quotes"* for a phrase; accents don't matter
- Search the **whole Bible, Old Testament, New Testament or one book**; matches in bold
- Type a reference and jump straight to it

### 📅 Reading plans
- **The Bible in a Year** (365 days, balanced by length), **New Testament in 90 Days**, **Psalms & Proverbs in 31 Days**
- Tick days off, see how far along (and how far behind) you are, read straight from the plan: a banner in the reader takes you to the day's next passage and marks the day read
- **Daily reminder** at your time, as a Windows notification that arrives even when the app is closed

### 🗂 Notes
- Your **highlights**, **notes** and **bookmarks** in one place; tap to go to the verse
- **Export notes as Markdown**: by book, each with its verse quoted

### 🔊 Read aloud
- **Natural voices** (3.1): 63 Piper voices in 29 languages, shared with Arctolite AI and Translate. **Reading voice…** in the menu opens the voice picker: play a sample, download a voice (the engine is 22 MB the first time, a voice about 63 MB), choose one per language and set the **speed**. Each voice shows its licence (most are for personal use only)
- Or Windows' own voices (the one for the translation's language is picked automatically). Windows 11's *Natural* Narrator voices can't be used by apps: Windows keeps them for Narrator
- The verse being read is tinted and kept on screen; it can carry on into the next chapter

### 🌐 Translations
**44 public-domain and openly licensed translations** to download, in three groups:
- **English (20):** KJV, WEB, WEBBE (British), BSB, ASV, YLT, Darby, Webster, Douay-Rheims (1899), Geneva 1599, Bible in Basic English, Literal Standard Version (CC BY-SA 4.0), New Heart English Bible, Rotherham, JPS Tanakh 1917, Tyndale NT, Noyes, Twentieth Century NT, Open English Bible (US and Commonwealth)
- **Other languages (24):** Reina-Valera 1909, Louis Segond 1910, Lutherbibel 1912, Elberfelder 1905, Almeida 1911, Riveduta, Statenvertaling, Russian Synodal, Chinese Union (simplified and traditional), Korean, Japanese Kougo, Clementine Vulgate, Polish Gdańska, Czech Kralická, Hungarian Károli, Romanian Cornilescu, Finnish 1776, Swedish, Danish, Norwegian, Vietnamese, Tagalog, Swahili
- **Online & others:** the **ESV** through Crossway's free ESV API with **your own key** (non-commercial; a chapter at a time, at most 500 verses kept in memory and nothing on disk, with Crossway's copyright notice and a link to esv.org). **NKJV, NIV, NLT, NASB, CSB, NET, NRSVue, AMP and The Message** are copyrighted and can't be downloaded: each is listed with the reason and opens the passage you're reading on **BibleGateway** or **YouVersion**. (Tyndale's NLT API closes on 1 January 2027, so it isn't offered.)

**Your own EPUB** (3.1): **Import EPUB…** in *Translations* reads a Bible you own as an EPUB, for example an **NKJV, ESV or NIV you bought**. A **preview** shows what was found before importing (how many books, chapters and verses, a sample verse, anything worth checking) and lets you set its short name, name and language; then chapters, search, notes, highlights, red letters, side by side and reading aloud all work with it. Footnotes and cross-references are left out. The text stays on this PC only. **EPUBs with DRM can't be read** (Arctolite says so). Remove an imported Bible from *Translations* (your highlights and notes stay).

Each download comes from a pinned source — the [open-bibles](https://github.com/seven1m/open-bibles) collection or [scrollmapper/bible_databases](https://github.com/scrollmapper/bible_databases) at fixed commits, or an Internet Archive snapshot of eBible.org's package (Louis Segond, LSV) — and is refused unless its **SHA-256** matches the one built into the app, then converted into a local SQLite file with a full-text index. Nothing large is inside the exe. Only the 66 books are shown (the Apocrypha / deuterocanon in some sources is left out for now).

### 🎨 Looks
- **Light**, **Dark** or **OLED black**; until you pick one it matches Windows' light or dark setting (*Match Windows* goes back)


### 🆕 New in Arctolite 3.1
- **Import a Bible from an EPUB** (an NKJV you bought, for example), with a preview; EPUBs with DRM can't be read
- **Natural voices** for reading aloud: 63 voices in 29 languages with samples, downloads and speed (**Reading voice…**)

### New in Arctolite 3.0
- **Built into Arctolite:** Arctolite Bible is part of the one exe, `Arctolite.exe` (open it from Home or with `Arctolite.exe --bible`). There's no separate download any more; your data and settings carry over
- **Looks:** Light, Dark and OLED black, matching Windows' light or dark setting until you pick one (*Match Windows* goes back). Frosted and Gray are gone; bars, menus and sheets are solid
- The app no longer has a version of its own: it shares Arctolite's (3.0.0)

### New in Arctolite 2.5
- **44 translations** (20 English, 24 other languages), the **ESV online** with your own key, and links to the copyrighted versions (see *Translations*)
- **Select words and lines** to copy, share, highlight or note (see *Select verses and words*)
- Uses the shared Arctolite accent
- **Arctolite blue** (#15CEEB) is the default accent (Windows' accent or your own colour are in Arctolite's *Settings › Appearance*)
- **Opens full screen**, covering the taskbar, with **full screen**, **minimize**, **maximize** and **close** buttons always at the top right; leave full screen once and it opens as a maximized window next time. **F11** toggles; **Esc** no longer leaves full screen
- A new bright 3D **icon** with the Arctolite A badge, and modern slim **scroll bars**

---

## ⌨️ Keyboard shortcuts

| Keys | Action |
|---|---|
| `1` – `5` | Today / Read / Plans / Search / Notes |
| `←` / `→` | Previous / next chapter (Read) |
| `Ctrl+G` | Go to a book, chapter or passage |
| `Ctrl+F` | Search |
| `Esc` | Clear the selected verses, close a sheet or menu |
| `F11` | Full screen |

---

## ⬇️ Open it

Arctolite Bible is built into **Arctolite**: get **`Arctolite-x64.exe`** (Intel / AMD) or **`Arctolite-ARM64.exe`** (Snapdragon / Surface Pro X) from [**Releases**](../../releases), open it, and tap its tile on Home, or run `Arctolite.exe --bible`. **No admin rights needed.**

- Settings, highlights, notes, bookmarks and plans live in `%LOCALAPPDATA%\Arctolite\Bible` (`settings.json`, `library.json`); downloaded texts in its `texts` folder
- `Arctolite.exe --bible "John 3:16"` opens at a passage

> Windows 11 recommended (Windows 10 version 2004 or later works). Windows SmartScreen may warn about an unsigned app the first time: **More info › Run anyway**.

---

## 🛠 Build from source

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download). It builds on **Windows, macOS or Linux** (cross-targeting Windows):

```bash
./build.sh
```

It runs the unit tests, then builds `Arctolite.exe` (every app built in) for x64 and ARM64 into `dist/arctolite-win-x64/` and `dist/arctolite-win-arm64/`. The window is `src/ArctoliteLaunch/UI/Apps/Bible/`; the text import (OSIS, USFX and Zefania XML), search, references, plans and notes are in `src/Arctolite.Core/Apps/Bible/` and covered by unit tests that run on any OS.

---

## 💡 Good to know

- 🆕 Arctolite 3.1 was built and tested on a Mac and **hasn't been run on Windows yet** (3.0.1 has been confirmed working on Windows). If something doesn't work as described here, please [open an issue](../../issues)
- Downloading a translation needs the internet once (raw.githubusercontent.com, or web.archive.org for Louis Segond and the LSV); after that, reading, searching and plans are offline. The ESV always needs the internet and your own free key from [api.esv.org](https://api.esv.org/)
- Book names are in English for every translation; references (and plans) use the King James versification. A few translations number some chapters differently (the Luther Bible's Malachi has 3 chapters), so side by side lines up verses by number
- Red letters need a translation that marks the words of Jesus (KJV and WEB do)
- Reading-plan reminders are scheduled two weeks ahead; opening the app tops them up. Notifications must be allowed for Arctolite Bible in Windows Settings › System › Notifications
- Reading aloud uses natural voices you download in Arctolite, or the voices installed in Windows (Settings › Time & language › Speech adds more)
- An imported EPUB is kept only on this PC, for you: Arctolite never uploads or shares it

---

## 📜 License

Arctolite's own code is released under the [**MIT License**](../../LICENSE): free to use, change and share. The Bible texts are in the public domain, except the Literal Standard Version (CC BY-SA 4.0) and the ESV (© Crossway, read online with your own key, never stored) (the KJV is under Crown letters patent in the United Kingdom only; "World English Bible" is a trademark of eBible.org); see [**THIRD-PARTY-NOTICES.md**](../../THIRD-PARTY-NOTICES.md).

<div align="center"><sub>Made with 🧊 for touchscreens · Arctolite isn't affiliated with Microsoft, Apple, YouVersion or Life.Church.</sub></div>
