<p align="center"><img src="../../docs/github/svg/notes-hero.svg" alt="Arctolite Notes" width="100%"></p>

<div align="center">

<img src="../../assets/apps/png/ArctoliteNotes.png" alt="Arctolite Notes icon" width="128">

# Arctolite Notes

**Quick notes and a Sublime Text-style editor in one touch-friendly window.**

<p>
  <img alt="Windows 11" src="https://img.shields.io/badge/Windows-11-0078D4?logo=windows11&logoColor=white">
  <img alt="Touch first" src="https://img.shields.io/badge/Touch-first-FF7A59">
  <img alt="Built into Arctolite" src="https://img.shields.io/badge/built%20into-Arctolite.exe-15CEEB">
  <img alt="version 3.1.0" src="https://img.shields.io/badge/version-3.1.0-8A63D2">
  <img alt="license MIT" src="https://img.shields.io/badge/license-MIT-F0B400">
</p>

</div>

---

**Arctolite Notes** is two apps in one window. Tap **+** for a quick note that saves itself, like Apple Notes; or open a file or a whole folder and you're in a fast, **Sublime Text-style editor** with tabs, **Goto Anything**, a **Command Palette**, **multiple carets**, syntax colours for 28 languages, a **minimap**, and **hot exit**, so unsaved work is simply there again next time. Big touch targets, drag-to-scroll with momentum and pinch-to-zoom make it the rare code editor that's pleasant on a tablet, and every shortcut Sublime users know is where they expect it.

---

## ✨ Features

### 🗒 Quick notes
- **New note** (`Ctrl+Alt+N`) creates a Markdown note that **saves itself**; it's titled by its first line
- The side bar's **NOTES** list shows them with dates; delete sends a note to the Recycle Bin

### 🗂 Tabs, windows and folders
- **Tabs** with an unsaved dot, middle-click to close, drag to reorder, **Move to a new window**, *Close other tabs* / *to the right* / *saved tabs*
- **Open a folder** for a file tree in the side bar (skips `.git`, `node_modules`, `bin`, `obj` and friends) with New file, New folder, Rename, Delete, Copy path
- Opening a file that's already open in any window just switches to it

### ⚡ Goto Anything and the Command Palette
- **Goto Anything** (`Ctrl+P`): fuzzy-find open tabs, notes, recent files and every file in the folder; add `:120` or `:120:8` to land on a line
- **Go to line** (`Ctrl+G`) and **matching bracket** (`Ctrl+M`)
- **Command Palette** (`Ctrl+Shift+P`): every command by name, with its shortcut

### ✍️ Editing like Sublime
- **Multiple carets:** `Ctrl+D` adds the next occurrence, `Alt+F3` selects them all, `Ctrl+Shift+L` splits into lines, `Ctrl+Alt+↑/↓` adds carets, `Ctrl`+click adds one; `Alt`+drag for a column selection
- Move, duplicate, delete and join lines; toggle line and block comments; indent / unindent; sort lines; upper and lower case; trim trailing white space
- **Auto-close** brackets and quotes (and wrap a selection in them), smart indent, bracket highlight
- Big **Undo** and **Redo** buttons in the top bar (3.1), and a floating pair in distraction-free mode
- **Find and replace** with regular expressions, match case and whole word, every match highlighted, *Replace All*

### 🎨 Easy on the eyes
- Syntax colours for **C#, C, C++, Python, JavaScript, TypeScript, JSON, HTML, CSS, Markdown, PowerShell, Rust, Go, Java, Kotlin, Swift, SQL, YAML, XML** and more (picked from the file name or a `#!` line)
- **Minimap**, line numbers, indent guides, white space, current-line highlight, word wrap
- Looks: **Dark** (Monokai colours on a neutral near-black page since 3.1, no more olive), **Light** or **OLED black**; until you pick one it matches Windows' light or dark setting (*Match Windows* goes back); **distraction-free mode** (`Shift+F11`)

### 💾 Never lose a word
- **Hot exit:** unsaved and untitled text, tabs, carets and window positions come back after a restart or sign-out
- **Saves automatically** (on by default): a second after you stop typing, when you switch tabs or apps, when you close Notes and when Windows signs out — closing never asks "Save changes?". Untitled notes get a file in the Notes folder named after their first line. (Turn it off in Preferences.)
- Files changed on disk reload by themselves, or offer *Reload* if you have unsaved changes
- Encodings (UTF-8, UTF-8 with BOM, UTF-16, Windows-1252) and line endings (CRLF, LF, CR) are detected and kept; switch them from the status bar

### 👆 Touch
- Drag to scroll with momentum, tap to place the caret, double-tap to select a word, hold then drag to select, **pinch to zoom** the text

### ✨ Arctolite AI
- 🆕 Select text and right-click (or use the Command Palette) for **Ask Arctolite AI**, **Improve Writing** and **Translate**; a quick note's menu has **Ask Arctolite AI about this note**
- 🆕 Arctolite AI can find things in your notes and save an answer as a new note, after you confirm


### 🆕 New in Arctolite 3.1
- **Dark editor** is a neutral near-black (no more olive / yellow page); OLED stays black
- **Spell check on by default** (older settings switched on once)
- Big **Undo** and **Redo** buttons in the top bar, and a floating pair in distraction-free mode

### New in Arctolite 3.0
- **Built into Arctolite:** one exe, `Arctolite.exe`, has every Arctolite app; open Notes from its tile on Home or with `Arctolite.exe --notes`. There's no separate Notes download any more, and your data and settings carry over
- **Looks:** Light, Dark or OLED black; until you pick one it matches Windows' light or dark setting (*Match Windows* goes back). Frosted and Gray are gone, and bars, menus and sheets are solid
- Per-app version numbers are retired: Notes shares Arctolite's version

### New in Arctolite 2.5
- **Check spelling**, on by default since 3.1 (Notes' settings, or *View: Toggle Spell Check* in the Command Palette): Windows' spelling checker in your keyboard language underlines misspelt words in red; right-click or tap one for suggestions, *Add to dictionary* or *Ignore*. Code-like words are skipped
- **Arctolite blue** (#15CEEB) is the default accent (Windows' accent or your own colour in Arctolite's *Settings › Appearance*)
- **Opens full screen**, covering the taskbar, with **full screen**, **minimize**, **maximize** and **close** buttons always at the top right; leave full screen once and it opens as a maximized window next time. **F11** toggles; **Esc** no longer leaves full screen
- A new bright 3D **icon** with the Arctolite A badge, and modern slim **scroll bars**

---

## ⌨️ Keyboard shortcuts

| Keys | Action |
|---|---|
| `Ctrl+N` / `Ctrl+Alt+N` / `Ctrl+Shift+N` | New tab / new note / new window |
| `Ctrl+O` / `Ctrl+Shift+O` | Open file / open folder |
| `Ctrl+S` / `Ctrl+Shift+S` / `Ctrl+Alt+S` | Save / save as / save all |
| `Ctrl+W` / `Ctrl+K, Ctrl+W` | Close tab / close all tabs |
| `Ctrl+Shift+T` | Reopen closed tab |
| `Ctrl+Tab` / `Ctrl+Shift+Tab` | Next / previous tab |
| `Alt+1`…`Alt+9` | Go to tab 1–8 / last tab |
| `Ctrl+P` | Goto Anything |
| `Ctrl+Shift+P` | Command Palette |
| `Ctrl+G` / `Ctrl+M` | Go to line / matching bracket |
| `Ctrl+F` / `Ctrl+H` | Find / replace |
| `F3` / `Shift+F3` | Next / previous match |
| `Ctrl+D` / `Alt+F3` | Add next occurrence / select all occurrences |
| `Ctrl+Shift+L` | Split selection into lines |
| `Ctrl+Alt+↑` / `Ctrl+Alt+↓` | Add caret above / below |
| `Ctrl+L` | Select line |
| `Ctrl+/` / `Ctrl+Shift+/` | Toggle line / block comment |
| `Ctrl+Shift+D` / `Ctrl+Shift+K` | Duplicate / delete line |
| `Alt+↑` / `Alt+↓` | Move line up / down |
| `Ctrl+J` | Join lines |
| `Ctrl+Enter` / `Ctrl+Shift+Enter` | Insert line after / before |
| `Ctrl+]` / `Ctrl+[` | Indent / unindent |
| `F9` | Sort lines |
| `Ctrl+K, Ctrl+U` / `Ctrl+K, Ctrl+L` | Upper / lower case |
| `Ctrl+K, Ctrl+B` | Toggle side bar |
| `Alt+Z` | Word wrap |
| `Ctrl+=` / `Ctrl+-` / `Ctrl+0` | Zoom in / out / reset |
| `Ctrl+,` | Settings |
| `F11` / `Shift+F11` | Full screen / distraction free |
| `Esc` | Close find, drop extra carets, leave distraction-free mode |

In the find bar: `Enter` / `Shift+Enter` next / previous, `Alt+Enter` select all matches, `Ctrl+Alt+Enter` replace all, `Alt+R` / `Alt+C` / `Alt+W` regex / case / whole word.

---

## ⬇️ Open it

Arctolite Notes is built into **Arctolite**: get `Arctolite-x64.exe` (Intel / AMD) or `Arctolite-ARM64.exe` (Snapdragon / Surface Pro X) from [**Releases**](../../releases), open it, and tap Notes's tile on Home, or run `Arctolite.exe --notes`. **No installer needed, no admin rights.**

- Open a file or folder: `Arctolite.exe --notes "C:\code\app.py"` or `Arctolite.exe --notes "C:\code"`
- Notes and settings live in `%LOCALAPPDATA%\Arctolite\Notes`

> Windows 11 recommended (Windows 10 version 2004 or later works). Windows SmartScreen may warn about an unsigned app the first time: **More info › Run anyway**.

---

## 🛠 Build from source

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download). It builds on **Windows, macOS or Linux** (cross-targeting Windows):

```bash
./build.sh
```

It runs the unit tests and builds `Arctolite.exe` for x64 and ARM64 into `dist/arctolite-win-x64/` and `dist/arctolite-win-arm64/`. The code is `src/ArctoliteLaunch/UI/Apps/Notes/` and `src/Arctolite.Core/Apps/Notes/`.

---

## 💡 Good to know

- 🆕 Arctolite 3.1 was built and tested on a Mac and hasn't been run on Windows yet (3.0.1 has been confirmed working on Windows). If something doesn't work as described here, please [open an issue](../../issues)
- **No code folding and no Goto Symbol** (`@`) yet; Goto Anything covers files, tabs, notes and lines. There's no find-in-files across a folder either
- The **touch keyboard may not pop up** by itself when you tap into the editor: open it from the taskbar's keyboard button (or Arctolite Center)
- Files over 64 MB and binary files aren't opened. Links in text aren't clickable
- Quick notes, sessions and unsaved text live in `%LOCALAPPDATA%\Arctolite\Notes`. Nothing goes online

---

## 📜 License

Arctolite's own code is released under the [**MIT License**](../../LICENSE): free to use, change and share. Third-party libraries, fonts and web services keep their own licenses and terms; see [**THIRD-PARTY-NOTICES.md**](../../THIRD-PARTY-NOTICES.md).

The editor is built on **AvalonEdit** © AvalonEdit contributors, MIT License.

<div align="center"><sub>Made with 🧊 for touchscreens · Arctolite isn't affiliated with Microsoft or Apple.</sub></div>
