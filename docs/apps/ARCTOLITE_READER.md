<p align="center"><img src="../../docs/github/svg/reader-hero.svg" alt="Arctolite Reader" width="100%"></p>

<div align="center">

<img src="../../assets/apps/png/ArctoliteReader.png" alt="Arctolite Reader icon" width="128">

# Arctolite Reader

**PDFs, ePub books, text and Markdown, like Apple Books, on Windows touchscreens.**

<p>
  <img alt="Windows 11" src="https://img.shields.io/badge/Windows-11-0078D4?logo=windows11&logoColor=white">
  <img alt="Touch first" src="https://img.shields.io/badge/Touch-first-FF7A59">
  <img alt="Built into Arctolite" src="https://img.shields.io/badge/built%20into-Arctolite.exe-15CEEB">
  <img alt="version 3.1.0" src="https://img.shields.io/badge/version-3.1.0-8A63D2">
  <img alt="license MIT" src="https://img.shields.io/badge/license-MIT-F0B400">
</p>

</div>

---

**Arctolite Reader** is a calm place to read on a Windows tablet, in the spirit of Apple Books. Your **PDFs, ePub books, text and Markdown** files sit on a shelf of covers with your progress on each; open one and the page fills the screen, the bars fade away, and a tap on the edge turns the page. Choose **Light, Sepia, Dark or OLED**, your font, size, spacing and margins, read in **pages or one long scroll**, and every book opens exactly where you left it. PDFs get **pinch zoom**, their **own table of contents** and **search**, with the matches highlighted right on the page.

---

## ✨ Features

### 📚 Your shelf
- A grid of **covers** (the book's own cover, a PDF's first page, or a handsome made-up one), sorted by **Recent**, **Title** or **Author**
- Each book shows **NEW**, its **percentage**, or **Finished**
- **Add Books…** or **Add a Folder…** (every PDF and ePub inside, rescanned when you like); books you open from File Explorer join the shelf too
- Drag and drop: one book opens, several are added

### 📖 Reading
- **Tap the left or right edge**, swipe, scroll or use the arrow keys to turn pages; tap the middle to show or hide the bars
- A **position slider** and *Page 12 of 300* or *Chapter 3 · 4 pages left in chapter*
- **Bookmarks** (`Ctrl+D`) and a **Contents** sheet (`Ctrl+T`) with the book's chapters and your bookmarks
- **Search** (`Ctrl+F`) with snippets; tap a result to jump there with the match highlighted
- Your place in every book is saved automatically; open two books side by side in two windows

### 🎨 Make it yours (the **Aa** button)
- Themes **Match app** (3.1, the default: follows the app's look, which follows Windows until you pick one), **Light**, **Sepia**, **Dark** and **OLED**
- For ePub, text and Markdown: **text size**, fonts (*Original*, *Georgia*, *Palatino*, *Charter*, *Segoe UI*, *Verdana*), **line spacing**, **margins** and **justified text**
- **Pages** or **Scroll** layout; paged ePubs show **two columns** on a wide window

### 📄 PDFs
- Drawn by Windows' own PDF engine: **pinch**, double-tap or `Ctrl` + wheel to zoom up to 6×, drag to pan, page by page or as one scrolling column
- **Contents** from the PDF's own outline, or **page thumbnails** when it has none
- **Search inside PDFs**, with each match highlighted over the page
- **Dark pages** in the Dark and OLED themes (optional)
- Password-protected PDFs ask for their password

### 📝 ePub, text and Markdown
- ePub 2 and 3 with their table of contents; plain text split into chapters by its headings; Markdown with headings, lists, code, quotes, links and pictures

### ✨ Arctolite AI
- 🆕 **Ask Arctolite AI** in the reading bar: explain or ask about the selected text, or ask about or summarise the whole book or document. Also in a book's menu on the shelf
- 🆕 When Arctolite AI cites a PDF, its citation opens the PDF here **at that page**


### 🆕 New in Arctolite 3.1
- **Match app**, a new reading theme and the default: the page follows the app's look. Books on the old Light default move to it; Sepia, Dark and OLED stay as you chose

### New in Arctolite 3.0
- **Built into Arctolite:** one exe, `Arctolite.exe`, has every Arctolite app; open Reader from its tile on Home or with `Arctolite.exe --reader`. There's no separate Reader download any more, and your data and settings carry over
- **Looks:** Light, Dark or OLED black; until you pick one it matches Windows' light or dark setting (*Match Windows* goes back). Frosted and Gray are gone, and bars, menus and sheets are solid
- Per-app version numbers are retired: Reader shares Arctolite's version

### New in Arctolite 2.5
- The **Aa** Appearance panel, menus, sheets and toasts sit above the reading bar, so nothing overlaps them
- **Arctolite blue** (#15CEEB) is the default accent (Windows' accent or your own colour in Arctolite's *Settings › Appearance*)
- **Opens full screen**, covering the taskbar, with **full screen**, **minimize**, **maximize** and **close** buttons always at the top right; leave full screen once and it opens as a maximized window next time. **F11** toggles; **Esc** no longer leaves full screen
- A new bright 3D **icon** with the Arctolite A badge, and modern slim **scroll bars**

---

## ⌨️ Keyboard shortcuts

| Keys | Action |
|---|---|
| `→` / `Page Down` / `↓` / `Space` | Next page |
| `←` / `Page Up` / `↑` / `Shift+Space` | Previous page |
| `Home` / `End` | Start / end of the book (in an ePub: of the chapter) |
| `Ctrl+F` | Search in the book |
| `Ctrl+T` | Contents and bookmarks |
| `Ctrl+D` | Bookmark this page |
| `Ctrl+=` / `Ctrl+-` / `Ctrl+0` | Zoom (PDF) or text size (other books) |
| `Esc` | Hide the bars, then close the book |
| `Backspace` / `Alt+←` | Back to the shelf |
| `Ctrl+O` | Add books (on the shelf) |
| `F11` | Full screen |

---

## ⬇️ Open it

Arctolite Reader is built into **Arctolite**: get `Arctolite-x64.exe` (Intel / AMD) or `Arctolite-ARM64.exe` (Snapdragon / Surface Pro X) from [**Releases**](../../releases), open it, and tap Reader's tile on Home, or run `Arctolite.exe --reader`. **No installer needed, no admin rights.**

- Open a book: `Arctolite.exe --reader "book.epub"`, or Open with › Arctolite Reader
- Your shelf, places and bookmarks live in `%LOCALAPPDATA%\Arctolite\Reader`

> Windows 11 recommended (Windows 10 version 2004 or later works). Windows SmartScreen may warn about an unsigned app the first time: **More info › Run anyway**.

---

## 🛠 Build from source

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download). It builds on **Windows, macOS or Linux** (cross-targeting Windows):

```bash
./build.sh
```

It runs the unit tests and builds `Arctolite.exe` for x64 and ARM64 into `dist/arctolite-win-x64/` and `dist/arctolite-win-arm64/`. The code is `src/ArctoliteLaunch/UI/Apps/Reader/`.

---

## 💡 Good to know

- 🆕 Arctolite 3.1 was built and tested on a Mac and hasn't been run on Windows yet (3.0.1 has been confirmed working on Windows). If something doesn't work as described here, please [open an issue](../../issues)
- **Scanned PDFs** without a text layer can't be searched (there's no text to find); damaged or protected PDFs still open, and search says why it can't run. A PDF's text and outline are read in the background with PdfPig, so search and Contents may take a moment on a big file
- ePub, text and Markdown need **Microsoft Edge WebView2** (part of Windows 11; on Windows 10 install the free WebView2 Runtime)
- Markdown tables and footnotes aren't supported, and right-to-left page order in ePubs isn't applied yet
- Books are never uploaded; links in a book open in your browser

---

## 📜 License

Arctolite's own code is released under the [**MIT License**](../../LICENSE): free to use, change and share. Third-party libraries, fonts and web services keep their own licenses and terms; see [**THIRD-PARTY-NOTICES.md**](../../THIRD-PARTY-NOTICES.md).

It uses **PdfPig** (Apache-2.0) to read PDF text and outlines, and **Microsoft Edge WebView2** for ePub, text and Markdown.

<div align="center"><sub>Made with 🧊 for touchscreens · Arctolite isn't affiliated with Microsoft or Apple.</sub></div>
